# RC1 — adversarial review of chop money in the pure rules of Tiến Lên (`p6/chop-money`, HEAD `412dcbb`, vs `main` `861d4f4`)

Read-only. Nothing was edited, built or run in any repository. Four throw-away Python scripts in
`…\scratchpad\p6\rc1\` (`walk.py`, `engine.py` + `rounds.py`, `fuzz.py`, `chopdef.py`) — my own code, sharing nothing with
the repo. Tags: **READ** (read in the file cited), **COMPUTED** (by my script — what it enumerated is said), **INFERRED**.
I ran no test and no mutation of the C#; the lead's run on this tree (`…\scratchpad\p6\lead-chop.txt`: 2,150 tests, 0 failed)
is the only execution of it I rely on, and only where I say so.

## Verdict

1. **I could not break it.** No reachable round makes a seat owe more than 100 cards; no legal round throws at settlement;
   no chop is paid to or by the wrong seat; `Σ nets + rake = 0` holds; a round without chops is settled as before. No
   CRITICAL, no HIGH, no MEDIUM.
2. The hold proof is sound and I reproduced every number of it independently: 12,737,207 shapes, 49,149,194 families,
   90,376,636 removals, 0 counterexamples, 48 / 66 / 48 (penalties / chopped loser / chopped winner).
3. Four LOW findings: one number the author under-claims (the winner's 48 **is** reached by play), one guard that is
   narrower than its comment (`RequireChops`), two tests that say more than they assert. One hand-over note for the store
   (P6.2), outside this diff.

## Findings

| Id | Severity | Where | What |
|---|---|---|---|
| CM-1 | LOW | `MaximumLossTests.cs:26-31, 378-379, 398-401`; `Settlement.cs:224-226`; `docs/NHAT-KY.md` P6.1b | "The winner owes 48 at most — a bound of the model, not a number reached by play" is too modest: a legal four-seat opening round ends with the winner owing exactly 48 (net −24,160 at a 1,000 table). The bound is tight; no played round pins it. |
| CM-2 | LOW | `Settlement.cs:384-417` (`RequireChops`), `:279-285` | Outcomes no round can produce are settled and paid, up to the 100-card guard: more cards chopped out of a seat than it was dealt; the winner's last card inside a "chopped" bomb. The repo's own test settles one (`ChopMoneyTests.cs:327-341`: 20 cards out of a 13-card hand, 92 owed). Forged input only; conservation and the 100 hold stand. |
| CM-3 | LOW | `ChopPropertyTests.cs:155-164` | "The run must have met every kind of chop to mean anything" — the assertions require four of the five things that can be chopped (not four pair-straights), never four twos (the 28), and no chop BY four pair-straights. |
| CM-4 | LOW | `TableGameFitTests.cs:117-161, 347-357`; `Round.cs:175-179` | No test takes a chop that ENDS the round through seam 2 (no 251, no `mX` anywhere, the chop in the nets only); and `MoveResult.Chop`'s comment says such a chop "is what the client is told on THAT play's frame" — that frame is the 252, which has no field for it and must not get one. |
| N-1 | note, outside the diff | `docs/THIET-KE-P6.md:863, 875, 963-966`; `TableStoreContract.cs:525-539` | For the store (P6.2): with chop money the winner's `net + rake` can be negative and `Σ(−net)` of the losing seats is no longer the rake base. `card_round.collected` + `CHECK (rake BETWEEN 0 AND collected)` must not be derived from either. Test vector below. |

---

### CM-1 (LOW) — the winner's 48 is reached by legal play

**Claim attacked.** `MaximumLossTests.cs:26-31`: "A BOUND of the search's model …, not a number reached by play";
`Settlement.cs:224-226`: "(the winner, which owes its chops alone, 48 at most - a bound of the proof's model, not a number
reached by play)"; journal P6.1b: "🔴 đây là cận trên của mô hình, không phải con số một ván đã đạt tới".

**The round** (COMPUTED: played move by move on my own transcription of `Combination.cs` / `Round.cs` / `Settlement.cs`,
`rounds.py` case 3; every move accepted; no hand is an opening-round instant win). Four seats, opening round
(`InstantWins.OpeningRound`, where four twos are no instant win), seat 0 plays first:

- seat 0: `2♠ 2♣ 2♦ 2♥ 4♠ 4♣ 4♦ 4♥ 5♠ 5♣ 5♦ 5♥ A♥`
- seat 1: `6♠ 6♣ 7♠ 7♣ 8♠ 8♣ 9♠ 9♣ 3♠ 3♣ 10♠ 10♣ A♠`
- seat 2: `J♠ J♣ J♦ J♥ K♠ K♣ K♦ K♥ 3♦ 9♦ 10♦ A♣ A♦`
- seat 3: `Q♠ Q♣ Q♦ Q♥ 6♦ 6♥ 7♦ 7♥ 8♦ 8♥ 3♥ 9♥ 10♥`

| Trick | Moves | Chop |
|---|---|---|
| 1 | 0: `4444` · 1: pass · 2: `JJJJ` · 3: pass · 0: pass | 2 chops 0 — 10 |
| 2 | 2: `3♦` · 3: `9♥` · 0: pass · 1: pass · 2: pass | — |
| 3 | 3: `QQQQ` · 0: `2222` · 1: `66 77 88 99` · 2: pass · 3: pass · 0: pass | 0 chops 3 — 10; **1 chops 0 — 28** |
| 4 | 1: `3♠` · 2: pass · 3: `10♥` · 0: pass · 1: pass | — |
| 5 | 3: `66 77 88` (♦♥) · 0: `5555` · 1: pass · 2: `KKKK` · 3: pass · 0: pass | 0 chops 3 — 6; 2 chops 0 — 10 |
| 6 | 2: `9♦` · 3: pass · 0: `A♥` — seat 0 is out and wins | — |

Seat 0 owes 10 + 28 + 10 = **48 cards**, receives 16 for its own chops and collects 4 + 3 + 1 = 8 cards. At 1,000 with 2%:
seat 0 **−24,160**, seat 1 +24,000, seat 2 +17,000, seat 3 −17,000, rake 160, sum 0.

**Why it matters.** Nothing is wrong with the money: 48 < 100. But the number is exact, not a loose model bound, and the
note for P6.5 ("net of the seat that went out ≥ −48 stakes") is tight — the e2e money oracle, the load generator's money
model and any dashboard that assumes "the winner is positive" will meet this row. It needs the four twos, so an opening
round (elsewhere they win at the deal), and I built it with four seats; with two seats the one opponent needs four
pair-straights for the twos and has room for one more bomb, 38 by my count — INFERRED, not searched.

**Why the tests miss it.** No played round has a chopped winner near the bound; `ChopPropertyTests.cs:143` only asserts
`≤ 66` for any chopped seat; `MaximumLossTests.cs:398-401` checks the search's own arithmetic on a forged outcome.

**Test in words** (green today — it is the missing "reached" half; what is wrong is the sentence): play the round above
through `Round.Apply` from `DealOf(firstSeat: 0, …)` with `InstantWins.OpeningRound`; assert `outcome.WinnerSeat == 0`,
`outcome.Chops` = the five chops above in order, `Seats[0].Owes == [ChopPaid, 3, 48]`, `Seats[0].Net == −24_160`,
`OwedInCards == MostAWinnerCanOwe`. Then drop "not reached by play" from the three places.

### CM-2 (LOW) — `RequireChops` refuses less than its comment says; the 100 guard is the only limit on a forged chop list

**Comment** (`Settlement.cs:384-386`): "A chop the round cannot have made is an error of the caller, never a debt".
**What is checked** (READ, `:387-417`): no instant win; two different seats of the round, neither holding thirteen; a thing
that can be chopped, at its own price; chopped cards in no hand and in no earlier chop. **What a round also guarantees and
is not checked:**

- (a) *thirteen cards a seat.* `ChopMoneyTests.cs:327-341` settles — and asserts as paid ("within") — seat 1 holding twelve
  cards `2222 KKKK AAAA` **and** chopped of `4444` and `5555`: 20 cards out of a 13-card hand, **92 cards owed**, above the
  72 that any seat which has played can owe. It is refused only at 102.
- (b) *the play that ends the round is never chopped.* `Played(winner: 0, "9h", ["", "4s"], new Chop(1, 0, Combo("9s 9c 9d
  9h"), 10))` passes every check (INFERRED by reading `:398-413`: two hands, none of thirteen; price 10; the cards are in no
  hand): the winner pays 10,000 for a four of a kind that contains the very card it went out on. Nets −9,020 / +9,000,
  rake 20.
- (c) *a chopper played a bomb for each chop*: its hand plus four cards a chop cannot exceed thirteen — not checked.
- (d) `outcome with { Chops = default }` is a `NullReferenceException` out of the `foreach` at `:390`, not an
  `ArgumentException` (INFERRED: enumerating a default `ImmutableArray`).

**Severity.** LOW: only the server's own game layer builds a `RoundOutcome`; whatever passes is conserved to the coin
(`RoundSettlement`'s constructor) and no seat can be made to owe more than 100 (`:279`). But the guard that the journal
describes as "hoá đơn cuối ván + nợ chặt ≤ 100" is a guard at the hold, not at what a round can produce: a wrong chop list
from P6.5a (a chop recorded twice under two card sets, a chop kept from a voided position) moves real money between two
seats without tripping anything.

**Red test in words:** (1) the "within" outcome of `ChopMoneyTests.cs:333` must throw `ArgumentException` — a seat's cards
in hand plus the cards chopped out of it are thirteen at most (twelve for the winner, whose last play was not chopped);
(2) the outcome of (b) must throw — the finishing play's cards are in no chop. Both pass money today. The exhaustive bound
then becomes enforceable: with (a) the guard could sit at 72 / 48 for a seat that was chopped instead of 100.

### CM-3 (LOW) — the property run does not require every kind of chop

`ChopPropertyTests.cs:155` says "The run must have met every kind of chop to mean anything"; `:159-162` require a single
two, a pair of twos, three pair-straights and a four of a kind **chopped** — not four pair-straights chopped, not the four
twos (the only price that is not on the owner's list: 28), and nothing about which bomb chopped. On my own engine with the
same style of loaded deal (COMPUTED, `fuzz.py`, 3,000 rounds, 6,268 chops) four pair-straights were chopped 5 times — so
the run probably meets them, by luck and unasserted. No mutation survives the whole suite because of this (the unit rows
`ChopTests.cs:131-132` pin both); it is the sentence that is wider than the assertions.
**Test in words:** add `chopsOf[FourPairStraight] > 0` and a counter of chops priced 28, or narrow the sentence.

### CM-4 (LOW) — the chop that ends the round is not played through the seam, and one comment points at the wrong frame

`TableGameFitTests.cs:117-161` proves "one 251 of nineteen carries `fP.mX`" for a chop in mid-round; the round there ends
on a plain card. The sketch reads `result.Chop` only in the `CardsPlayed` arm (`:347-352`); in the `RoundFinished` arm
(`:356-357`) it is — correctly — ignored and the chop reaches the client only inside the 252 nets. That case is pinned in
the pure rules (`ChopTests.cs:196-221`, `ChopMoneyTests.cs:204-222`) and stated in the wire contract
(`docs/HOP-DONG-TIEN-LEN.md:768`), the journal ("Người viết lớp game (P6.5) cần biết") and `TienLenFrames.cs:80`, but not
at the seam; and `Round.cs:175-179` reads: "set for a play that was a chop — the play that ends the round included … It is
what the client is told on THAT play's frame and on no other (`251.fP.mX` …)". For the play that ends the round "that
play's frame" is the 252 — an invitation to send `sm` / `fP.mX`-as-chop on it, which the contract forbids
(`TienLenFrames.cs:25-28`). Also: a chop is not a `RoundEvent`; a game layer that narrates from `Events` alone (as
`Round.cs:136-140` invites) sends no `mX` and nothing fails — money unaffected.
**Test in words** (green today): in the sketch, the position of `ChopTests.cs:200-212`; seat 1 plays its four kings on the
led 2♥ as its last cards; assert the step is `Finished`, `Tell` is empty, no frame of the round carries `mX`, and the nets
are −4,000 / +13,000 − rake / −9,000. And reword the comment: "on a play that does not end the round its price goes on that
play's 251; the play that ends the round has no 251 and its chop is told by the 252 nets alone".

### N-1 (note, outside the diff) — for whoever writes the settlement statement (P6.2)

READ: `card_round.collected` is "settled: what the losers paid" with `CHECK (collected IS NULL OR (rake BETWEEN 0 AND
collected))` (`docs/THIET-KE-P6.md:863, 875`); §5.6 still says the winner's `Net = +(Collected − Rake)` (`:963-966`);
`SettleRequest` carries nets and rake but no `collected` (`TableStoreContract.cs:525-539`), so the store has to derive it.
INFERRED: with chop money (i) `winner.net + winner.rake` can be negative — the round of CM-1 gives −24,000 — and a
`collected` derived that way fails the CHECK, the store answers `Invalid`, and the table voids a round that was legally won;
(ii) `Σ(−net)` over the seats below zero (41,160 there) passes the CHECK but is not the rake base (8,000). Vector for P6.2's
tests: nets `[−24160, +24000, +17000, −17000]`, rake 160 paid by seat 0. `TableActor.CheckEnd` (`TableActor.Round.cs:392-417`)
already takes it (READ: only `net ≥ −hold`, `rake ≥ 0`, sum zero).

---

## What I tried and could not break

**1. The hold.** *I could not find a round, nor a flaw in the proof.*
- What the walk enumerates (READ, `MaximumLossTests.cs:597-694, 1097-1289`): every shape H = 0–4 cards of each rank 3…A,
  0–2 red twos, 0–2 black twos, 1–13 cards; H stands for "what a seat still holds plus what was chopped out of its hand";
  out of each H every multiset of the 37 choppable shapes that fits by rank counts and two colours (single twos one by one,
  the three pairs of twos, the four twos, 12 fours of a kind, 10 three and 9 four pair-straights — the same shape twice
  when the cards are there). For each: (A) penalties(left) + prices ≤ penalties(H); what the seat owes, counting the cards
  left twice unless H holds four threes; and the winner (nothing left, H ≤ 12 cards). (M): one card fewer never costs more.
- "A superset of what play can produce" is **TRUE** (INFERRED from `Round.cs:322-346`): a thing is chopped only after its
  seat played it; a play is on the table once and is replaced by the bomb that chops it, so no card is chopped twice and no
  bomb is "re-formed"; chopped things are disjoint subsets of the seat's own thirteen; what was played and not chopped is
  simply not in H; the 3♠ doubling is assumed whenever H lacks the 3♠, which is at least as often as it can happen.
- My own walk (COMPUTED, `walk.py`, independent code, same model): **12,737,207** shapes (also by generating function),
  **49,149,194** (shape, family) pairs, **90,376,636** (shape, card) removals, **0** counterexamples to (A) or (M); most
  penalties **48**; most owed by a chopped loser **66**; by a chopped winner **48**; by a seat that played and was *not*
  chopped **72**. All equal to the author's.
- The two hands for 66, played on my own engine (COMPUTED, `rounds.py`): (a) seat 1 `4444 KKKK 2222 9♦` leads the fours,
  seat 0 chops with `5555` and goes out on the 3♠ — legal for 2, 3 and 4 seats, seat 1 owes 9 + 9 + 12 + 6 + 20 + 10 = 66;
  (b) seat 1 leads `2222`, seat 0 chops with `55 66 77 88`: 9 + 9 + 20 + 28 = 66. Both legal, both opening rounds.
- Beating 66 by construction: every chopped card costs the count part 2 (it is no longer held, and its price equals its
  penalty); the cheapest chop is one two, which breaks the four twos (−10): 24 + 15 + 20 + 3 = 62; a four of a kind
  chopped: 18 + 38 + 10 = 66; a pair of twos: 60; two fours of a kind: 58; three pair-straights: 48. Nothing above 66.
- **72 or 66?** Both are true of different seats. 72 = 2 × 12 + 48 is the bound for *any seat that has played a card*, and
  it is **reached** by a seat that was never chopped (COMPUTED, `rounds.py` case 4: `2222 KKKK AAAA 9♦`, plays the 9♦ once,
  loses to a 3♠ finish: 24 + 48). 66 is the exact maximum for a seat that *was* chopped. They differ because the bound adds
  two maxima that cannot meet: twelve cards left **and** all 48 of penalty still split between hand and chops — a chop takes
  at least one two (and the four-twos bonus with it) or four cards out of the hand. For the hold neither matters: 100
  belongs to the seat that never played, which is in no chop (`Settlement.cs:399`, `MaximumLossTests.cs:517-546`).
- Looked for and not found: a seat chopped while holding thirteen; a chopper that is the chopped seat; the count part
  depending on the number of seats; a chop doubled by the 3♠; a debt other than end lines + `ChopPaid`.

**2. The price.** *I could not find a combination priced other than its held penalty.*
- COMPUTED (`rounds.py` case 5): all **13,847** choppable combinations (4 + 6 + 13 + 2,160 + 11,664), every suit choice:
  price = bill of a loser holding exactly those cards − their count. Prices met: two 3 / 6; pair 6 / 9 / 12; three
  pair-straights 6; four of a kind 10, four twos 28; four pair-straights 10.
- (A) is the right inequality and is in fact a theorem: `CostliestBombs` is a maximum over disjoint splits
  (`Settlement.cs:482-501`, compared on `Cards` first, `:521-522`), so it is super-additive on disjoint parts, and twos are
  additive — holding can only cost **more** than the sum of the parts (four twos held 28; two black twos chopped singly 6
  + the two red left 12 = 18), never less. The exhaustive check is therefore a check that the implementation *is* that
  maximum on every shape; mine agrees. One thing is proved less than exhaustively: that a *bill* does not depend on suits
  below the two rests on 20,000 random hands (`MaximumLossTests.cs:190-217`) plus the code reading only `CountOfRank`
  (`Settlement.cs:342-346`); prices are suit-checked exhaustively. I accept it.

**3. What is a chop.** *I could not find a play recorded wrongly or missed.*
- COMPUTED (`chopdef.py`): 13,837 bombs × every other combination disjoint from them (107,448,904 pairs): `Beats` by a
  bomb never holds on something that cannot be chopped; `IsChopOf` = `Beats` = the three sentences of the sheet's "Chặt
  hàng" paragraph (which I read in the image itself, `…\img\lc_tlmn_2.png`), "nhỏ hơn" by the highest card; 9,130,616
  (non-bomb, other) pairs: none a chop. So `ChopPriceInCards` cannot throw inside `TakePlay` (`Round.cs:331`).
- No order among twos for bombs (any bomb that chops a two chops any two; the price is by colour). A bomb on a non-two
  single or pair: never accepted. Four twos are a four of a kind: they chop three pair-straights and smaller fours, and
  only four pair-straights chop them.
- `OnTableSeat` (READ `Round.cs:322-368`; COMPUTED on 6,268 chops of `fuzz.py`): always set with `OnTable`; never the
  chopper (the turn returns to the seat on the table only through a reset, which clears the table); never a seat that
  passed (a passed seat is skipped until the reset); never a seat that went out (the round ends at the first empty hand,
  `:335-339`).

**4. The settlement.** *I could not create or lose a coin, nor make a legal round throw.*
- `Σ Net + Rake = 0` by construction (`Settlement.cs:265-290`) and again in the constructor (`:120-132`). `collected` is
  the end lines only (`:253-266`); chop lines are added after it (`:275-277`). No end-bill money is outside it.
- Largest stake (INFERRED): every `cards × stake` is below 2^63 (at most 148 cards of chops exist; the stake is at most
  (2^53 − 1) / 100); every amount stays ≤ 2^53 − 1 because what a seat receives is owed by the others, each ≤ 100 cards;
  `RakeOf` is `Int128`. Not exercised by a test with chops (stakes there are below 10^6) — one code path with the end
  lines, which are.
- `Collected` with 0 cards: cannot be — a loser holds at least one card (`:436`) or pays 26. A net of exactly 0, a winner
  below zero, a loser above: handled and pinned (`ChopMoneyTests.cs:131-159`).
- A legal round refused? Each condition of `RequireChops` holds for every outcome of `Round` (both seats of a chop have
  played; the price is the same function; chopped cards left the hand and are on the table once). The guard at `:279` is
  not reachable by play (66 / 48 / 72 / 100). Forged outcomes: CM-2.

**5. The seam.** *Holds, with the one known display gap.*
- READ in the client (`C:\SourceCode\Client\…\TienLenFullScreenGameView.ts:758, 1099-1114`): `danhBai` paints "−mX" on
  `lastPlayingUserId`, which is then set to the actor on every play frame and on no other. A chop needs a play on the
  table, so that id is `OnTableSeat`'s player — always `ChoppedSeat` — for every client that saw that play. A client that
  resumed or began watching after it has `null` and shows only the "+" (stated: `docs/HOP-DONG-TIEN-LEN.md:765-767`).
- The 252 path shows a chop effect only when a top-level `sm` is sent (TLFS:773-781) — never sent — so the round-ending
  chop is in the nets alone; `MoveResult.Chop` **is** set on that play (`Round.cs:338`). Where it is written: CM-4.

**6. The tests.**
- The digest: READ in git — `c3cec71` (12:31:43, author and committer time) adds only `SettlementWithoutChopsTests.cs`
  on top of `14ee8de`, which is on `main`; `Games.TienLen` is untouched between them; the first rule change is `9ebd8c5`
  (12:50:23); the constant and the hashing method are byte-identical at HEAD. The generator (`SettlementTests.cs:508-548`)
  builds outcomes positionally and cannot make a chop. I did not recompute the digest; the lead's run passes it on
  `412dcbb`, which a constant committed before the change can only do if the old code printed it. Its blind spot — it reads
  through `EndOfRoundView`, which removes `ChopPaid` lines — is closed by the second test (`:55-82`).
- `EndOfRoundView`: the old assertions that now read end-of-round money only on rounds that can contain chops are
  `RoundPropertyTests.cs:138-140`; lines `:144-145` put the chop money back. No other old test reads `Losers` /
  `WinnerNet` on an outcome with chops; nothing in `backend/src` or `tools` reads them (grep).
- Mutations: I could not run any. By reading, each line I tried has an assertion that turns red — rake base
  (`ChopMoneyTests.cs:166-180`, `ChopPropertyTests.cs:112`), chopped seat (`ChopTests.cs:196-221` where the seat before in
  turn order is not the chopped seat; `ChopPropertyTests.cs:82` — in the property run the check at `:77` reads the code's
  own `OnTableSeat`, the one at `:82`, "the chopped cards were dealt to the chopped seat", does not), each arm of `RequireChops` (`ChopMoneyTests.cs:255-256, 273-279, 294-303, 317-318`), the guard read
  on `owes` not on the end bill (`:334`). What I found are tests wider in words than in assertions: CM-2 (a), CM-3, CM-4.

## What the proof covers, in my own words

A seat owes three things: a count for the cards it still holds (once, twice after a 3♠ finish, 26 or 52 if it never
played), the penalties of those cards (twos by colour, plus the costliest split into bombs), and the price of each thing
chopped out of its hand. The proof fixes the price of a chopped thing to be exactly the penalty of those same cards — shown
on all 13,847 combinations — and then shows, on every one of 12.7 million hand shapes and every way of taking choppable
things out of it, that splitting a hand into "still held" and "chopped" never raises the total penalty above that of the
hand, which is 48 at most. So chop money moves penalty out of the end bill into chop lines and adds nothing; the only new
exposure is that a chopped card is no longer counted, which lowers the bill. A seat that was chopped has played, holds
twelve cards at most and owes ≤ 72 by that argument and ≤ 66 by direct maximisation; the winner holds nothing and owes ≤ 48;
the seat that owes 100 never put a card on the table and therefore is in no chop. The proof says nothing about who could
have held the bombs that chop — it is an upper bound over more than play allows — and then shows 100 and 66 by rounds played
through the state machine. What it does not show, and I add: 48 for the winner and 72 for an unchopped seat that played are
reached by play too.
