# TLMN — does a chop pay money? ("tiền chặt")

Date: 2026-10-10. Read-only research. Nothing was edited, built or run in any repository and no server was touched. Two
throw-away scripts in the scratchpad (`…\scratchpad\p6\tools\chat\`) parsed one frame file; their outputs were deleted.

Tags: **[DATA]** proven by recorded games · **[CODE]** read in code, never seen on the wire · **[IMG]** read in a shipped
image · **[KNOWLEDGE]** my own knowledge, not evidence · **[UNKNOWN]** could not determine.

## 0. The answer in six lines

1. **Go88: yes by code, unproven by data.** Go88's TLMN client is built to show money at the moment of a chop (`fP.mX` to
   the chopper, `fP.lm` to the chopped player `fP.puid`, and a refund field `rfu`). But **not one
   of the 13 recorded Go88 games contains a chop** (0 bombs in 111 plays), so no price, no chain amount and no rake rule
   of Go88 can be read from anywhere. Go88's rule sheets and its "đếm lá" controller are no longer on this machine.
2. The old .NET 10 server that was calibrated on Go88 has **no chop money at all**.
3. Found on the way, and more useful than Go88: **the owner's own older TLMN** (the .NET Framework game in `C:\Server`)
   did pay chops, and published the rule: black 2 = 2×, red 2 or ba đôi thông = 4×, tứ quý or tứ đôi thông = 8× the
   stake — the same list as its "thối" list — and "chặt đè": only the last chopped player pays the last chopper.
4. The new (Sunwin) client can show exactly one thing at a chop: "+N" on the chopper and "−N" on the player who played
   just before, for 3 s, without touching the seat balances. It cannot show a refund.
5. **Recommended rule:** every chop is its own bill at the sheet's own prices (black 2 = 3 cards, red 2 = 6, ba đôi
   thông = 6, tứ quý = 10, tứ đôi thông = 10), owed at once, never cancelled, paid inside the one end-of-game settlement.
   The 100 × stake hold stays sufficient (a chopped seat can lose at most 72).
6. The traditional chain rule ("chặt chồng": the last chopped pays for the whole chain) is the main alternative. It breaks
   the 100 × hold (I can construct 117) and shows amounts on the table that are later cancelled.

## Sources actually available (deviations from the brief)

- `C:\Reverse\go88`, `C:\Reverse\go88_reverse` and `C:\Go88Capture` **do not exist on this machine any more** (searched the
  disk outside the Windows and program folders; only a "recent files" shortcut to `go88_reverse.rar` is left).
- Go88's client was therefore read in its transplanted copy: `assets/tienlenMN/scripts/` on branch `feat/caorua-go88` of
  the Client repo (tip `1ba0f13e`), read from the archive checkout `C:\SumClub-LuuTru\client` (same commit, same md5).
  The branch checked out in `C:\Server\Client` (`reskin-taixiu`) holds a different, older TLMN (§1.5). Fidelity:
  `TLMNRemakeConstant.js` and `TienLenUtil.js` are byte-identical to the originals (md5 list made on 2026-09-24,
  `…\7dfcb026-…\scratchpad\go88_md5.txt`); the controller is not byte-identical (the port rewrote the module wrapper),
  but its chop lines are the same in the first import commit (`7551af3e`) and in the tip. Cited below as **GO-TL** =
  `C:\SumClub-LuuTru\client\assets\tienlenMN\scripts\TLMNRemakeController.js`.
- Recorded games: (a) `C:\Server\CardGame\tests\CardGame.Tests\du-lieu\tlmn-van-that.json` (11 games, end state only);
  (b) a frame extract left by the previous project,
  `C:\Users\Administrator\AppData\Local\Temp\2\claude\c--Server\7dfcb026-2be1-4b17-b6c1-77656d30f6e6\scratchpad\tlmn\khung.json`
  — 300 frames = every `202` / `250`–`254` frame of the TLMN capture. It holds user ids and display names (no token);
  I read it only through a filter that replaces ids by labels and drops names. "Frame #n" = n-th entry of that file;
  "game index" = order of the `252` frames in it, from 0.
- Gone with the reverse, known only from a file listing (`…\7dfcb026-…\scratchpad\go88files.txt`): Go88's count-the-cards
  controller `scripts/L00/TLDLController.js` (gid 1) and Go88's rule sheets `resources/Help/PopupHelpTLMN.prefab`,
  `PopupHelpTLDL.prefab`, `luatCHoiTldl.png`.

---

## 1. Facts — Go88

### 1.1 Client code (TLMN, gid 11) [CODE]

| What | Evidence (GO-TL unless said) |
|---|---|
| `251` → `changeTurn`; `252` → `finishGame` | :444-450 |
| The play frame is read for chop money: `fP.puid` (the player charged), `fP.mX` (amount for the actor), `fP.lm` (amount for `puid`) | :644-648 |
| Both amounts are shown as a floating money label for 3 s, each at its own seat, whenever they are non-zero (not on anonymous tables): `mX` at the actor, `lm` at `puid`. The label prints the number it is given; "win" frame if > 0, "lose" frame otherwise | :772-782, :1027-1036; `cardroom/scripts/MoneyUI.js:68-77` |
| Refund: top-level `rfu:{uid, m, mX}` on the same frame → `refundMoney` shows the label `rfu.mX` at seat `rfu.uid` (`rfu.m` is read and not used) | :660-665, :1037-1039 |
| The same three things are read on the finishing frame `252` (`fP.mX`, `fP.lm`, `fP.sm`, `rfu`) | :1107-1132 |
| Seat balances are set only in the result (`fP.m`, `ps[].m`); `205` only refreshes my own wallet header | :1137-1139, :1236-1238; `cardroom/scripts/GameController.js:330-333, 997-1010` |
| End frame per player: `mX` (or `sm`), `m`, `wI` (rank), `lT` (1 = CONG, 2 = THOI), `whR` (instant win 1–11), `cs` (cards left), `dCs`, `wT` | :79-82, :1149-1250 |
| "Thối" / "cóng" banners are decided by the client from the leftover cards when `lT` is absent: any 2, a four of a kind or 3 consecutive pairs ⇒ THOI; 13 cards ⇒ CONG. No link to chops | :1117-1124, :1242-1249, :1443-1453 |
| Five "chặt heo" sounds that escalate while bombs follow bombs — played for any tứ quý / ba / tứ đôi thông on the table, money or not | :839-884 |
| A command `AN_CHAT = 256` is declared for the TLDL family and handled nowhere in the ported scripts | `TLMNRemakeConstant.js:54`; GO-TL:438-451 |
| No price, multiplier or rule text anywhere: the client computes no money | grep over `tienlenMN/scripts`, `cardroom/scripts`; no "chặt", "thối" or "cóng" text in the ported card-game scripts, prefabs or json |

The sister game Sâm has the identical fields (`samloc/scripts/SamLocRemakeController.js:667-684, 966-967, 1023-1028`).

Reading: the server that Go88's client was written for **announced money at the chop, to both players**. The refund
goes to whoever `rfu.uid` names; by the function's name and its place on a play frame it is the release of an earlier
victim when a chop is itself chopped ("chặt chồng") — an inference, the code does not say who. Two separate fields
(`mX`, `lm`) allow the winner's and the loser's amounts to differ (e.g. a fee) — whether they did is [UNKNOWN].

### 1.2 The old .NET 10 server calibrated on Go88 [CODE]

- `C:\Server\CardGame\src\CardGame.Server\Games\TienLen\Rules\TienLenQuyetToan.cs:145-182`: a loser pays 1× the stake
  (2× if "cóng") plus "thối"; the winner collects, minus 2 %. **No chop term.** Its header (:29-45) lists what was
  measured — no chop line; the three bomb coefficients come from "bảng luật chủ dự án cung cấp", never measured.
- `…\Simms\SimmsTienLenTable.cs:451-463`: its `251` is `{uid, dn, pS, dCs?}` + `tP` — never `mX`, `lm`, `puid`, `rfu`.
  `:476-526`: its `252` comes from that settlement only.
- The old notes say the same: `C:\Server\CardGame\docs\GO88-SAMLOC-HOP-DONG.md:206-210` lists `rfu`, `sm`, `fP.puid`,
  `fP.lm` under "chưa có một byte dữ liệu nào".

### 1.3 Recorded games [DATA]

Population: 13 result frames. Eleven are the two-seat games of the test file (`van1`…`van8` = game index 0–7,
`van9`…`van11` = index 10–12). Two more (index 8 and 9) are three-player games at a four-seat table that the test file
left out.

- 170 `251` frames = 111 plays + 59 passes. Shapes played: singles, pairs, triples, straights, single 2s, pairs of 2s.
  **Four of a kind: 0. Pair-straights: 0. ⇒ no chop exists in the recorded data.**
- All 170 `251` frames carry exactly `fP.uid`, `fP.dn`, `fP.pS`, `fP.dCs` (plays only) and `tP.uid` — nothing else.
- In all 12 dealt games, for every player, balance in `252` − balance in that game's `250` = `mX` exactly ⇒ no money
  moved between the deal and the result.

I cannot give "two games with a chop": there is none. The four games that say the most:

| Game (file) | Seat | What happened | Cards left | End-of-game bill explains | Unexplained |
|---|---|---|---|---|---|
| index 0 (`van1`; frames #3–#22), 2 seats, stake 2,000 | 0 | its 2♦ was beaten by seat 1's 2♥ (#12 → #13) | 10, incl. 2♠ 2♣ | −4,000 = 2,000 base + 2 × 1,000 (two black 2s held); balance 49,490 → 45,490 | 0 — the beaten 2♦ cost nothing |
| | 1 | winner | 0 | +3,920 = 4,000 − 2 %; 6,860 → 10,780 | 0 |
| index 3 (`van4`; #70–#94), 2 seats, 2,000 | 1 | its 2♠ was beaten by seat 0's 2♦ (#86 → #88) | 8, no 2 | −2,000 = base; 10,827 → 8,827 | 0 |
| | 0 | winner | 0 | +1,960; 45,450 → 47,410 | 0 |
| index 9 (#194–#228), 3 players at a 4-seat table, 2,000 (seats = order in the deal frame) | 0 | — | 6 (4♣ 6♣ 6♦ 8♥ 10♠ A♠) | −12,000 = 6 cards × 2,000 | 0 |
| | 1 | played 2♠2♥ (#216), nobody chopped | 4 (7♣ 8♣ 8♦ 10♥) | −8,000 = 4 cards × 2,000 | 0 |
| | 2 | winner (went out first; the game stopped there; no rank field) | 0 | +19,600 = 20,000 − 2 % | 0 |
| index 8 (#193), same table, instant win (`whR` 10, "Sảnh Rồng") | 1 | winner; balance before 40,370 (#192) | 13 | +39,563 = 40,370 − ⌊2 %⌋ | — |
| | 0, 2 | — | 13 each (one holds 2♦2♥, the other 2♠2♣) | −20,185 each = half of the **winner's own balance** | the uncapped price is hidden by the cap |

### 1.4 What is proven, what is code only, what is unknown

| Statement | Status |
|---|---|
| A 2 beaten by a higher 2 costs nothing (2 games) | [DATA] |
| No money moved mid-game in any recorded game | [DATA] — but none had a chop |
| Rake 2 % on the winner's take, rounded down (every game, both table sizes) | [DATA] |
| Go88 ran **two money models**: two-seat tables flat (1× base, "cóng" 2×, red 2 held 1×, black 2 held 0.5×); the one four-seat game recorded was count-the-cards at **exactly 1 card = 1 stake** — our unit. (The recon's "flat base per loser" is true for the two-seat games only.) | [DATA]; one four-seat game, one stake, two data points |
| Go88 capped a win at the winner's own balance (index 8) | [DATA], one game |
| Go88's client shows chop money at the chop, to both players, and can show a refund | [CODE] |
| Chop prices (black 2, red 2, pair of 2s, bombs), the chain amount, whether the ledger moved at the chop or at the end, rake on chop money, what happens when the chopped player cannot cover it | [UNKNOWN] — no chop on the wire, no number in the client. (Nearest facts: the win cap above; the table snapshot shows `guaranteedGold: 0` while waiting, frames #1, #192) |
| Whether the four-seat games were gid 11 (TLMN) or gid 1 (TLDL) | [UNKNOWN] — the join frames are not in the extract |
| "Thối" and "cóng" vs a chop | nothing links them in the code; a chopped 2 is no longer in the hand, so it cannot also be "thối" (logic, not data) |

How Go88's prices translate to ours: **there is no Go88 chop price to translate.** What settles it: one live Go88 game
with a chop (a funded account, a Vietnamese exit, and luck — a bomb must meet a 2), or the two rule sheets inside
`go88_reverse.rar`.

### 1.5 Not Go88, but the owner's own older TLMN — it paid chops [CODE] [IMG]

`C:\Server\Server.BettingGame\BettingGame.TienLenMienNam` (only `.cs` files read; configuration not opened):

- Prices, in stakes, compiled defaults (`Models\PenaltyMoney.cs:10-20`): chop ("Chan") black 2 = 2, red 2 = 4, ba đôi
  thông = 4, tứ quý = 8, bốn đôi thông = 8 — **identical to its "Thoi" list**. They can be overridden by two app settings
  (`:25-26, 47-62`); the live values are [UNKNOWN] (I was told not to open configuration).
- Count-the-cards mode: a loser pays `MinBet × cards left` + thối (`GameLoops\GameLoopDemLa.cs:58-67`); hold 30 × stake
  at the deal (`:197-200`; `AbstractTienLenGameLoop.cs:159-165`); the end bill is **capped at what is left of the hold**
  (`GameLoopDemLa.cs:81-90`).
- A chop is: a bomb on a single 2, a pair of 2s or any bomb — also a bomb that was led (`AbstractTienLenGameLoop.cs:997-1071`).
- It is paid **when the trick closes or the game ends on that play** (`:603-605`, `:759-761` → `ProcessChatDe` `:677-714`):
  the last bomb's player receives, the player just under it pays, nobody else (`:1132-1141`). The in-memory balances
  change and the table is told at once (`:1143-1164`); the ledger is written once, at the end of the game (`:470-477`).
- Chain amount: the 2s in the trick add their prices; **each bomb-over-bomb doubles the sum** (`GameLoopDemLa.cs:148-195`).
- Fee: taken from every account whose total for the game is positive, chop money included
  (`AbstractTienLenGameLoop.cs:1190-1226`).
- Its published rule sheet, `C:\Server\Client\assets\tienlenMN\images\sprites\HuongDan_TLMN.png` (white text on a
  transparent background; read after compositing it on a dark one), section "Luật chặt/ chặt đè": "Người bị chặt sẽ mất 2x tiền cược cho heo đen, 4x tiền cược cho heo đỏ hoặc ba đôi thông, 8x tiền cược cho
  tứ quý hoặc 4 đôi thông. Trong trường hợp đôi heo bị chặt sẽ dựa vào màu của lá heo để cộng dồn tiền thua." — "người
  chặt đè cuối cùng sẽ ăn tiền … Vd: B chặt A, nhưng C lại chặt B và kết thúc vòng, thì chỉ B phải trả tiền cho C." —
  "Thúi heo hàng: số tiền người chơi mất tương tự như số tiền khi bị chặt" — "Hệ thống thu phí 2%".

---

## 2. Facts — the new (Sunwin) client

TLFS = `C:\SourceCode\Client\assets\tlmn\_restored_scripts\r000\TienLenFullScreenGameView.ts`; BGPV =
`…\base-card-game\_restored_scripts\r000\BaseGameBaiPlayerView.ts`. The recon (`recon-tlmn-client.md` §5.6, §5.7, §10.2)
is correct; verified line by line and extended:

| Point | Evidence |
|---|---|
| `mX` is read only on a **play** frame (`fP.pS == 1`); a pass frame carries no amount | TLFS:751-770 |
| Shown only if `mX > 0`: actor gets "+mX" (`showWinFx(0, 3)`), the **previous player who played** (`lastPlayingUserId`) gets "−mX" (`showLoseFx(0, 3)`). **One number for both sides** — two different amounts cannot be shown | TLFS:1099-1114; BGPV:281-293 |
| The seat balances do **not** change: the effect re-prints the unchanged `info.gold`; `setMoney` runs only in `252` | BGPV:269-275, 317-391; TLFS:901-902 |
| `fP.lm` is read and never used | TLFS:758, 1099-1172 |
| Refund: the code tests `fP.rfu`, reads top-level `rfu`, and calls `refundMoney`, which is **empty** — in the original bundle too (`_reference_original_js/tlmn.js`: `refundMoney=function(e,n,t){}`). `fP.rfu` without a top-level `rfu` is a TypeError | TLFS:758-763, 1174-1176 |
| Chain ("chặt chồng"): nothing special. Each chop frame paints its own +/−; a new effect on a seat replaces the one running there. An earlier victim's "−" can never be visibly taken back | BGPV:320, 349; TLFS:1100-1114 |
| `lastPlayingUserId` is set after every play, never cleared at a new trick, cleared by `initUI`, **not restored on resume** ⇒ an `mX` on a non-chop play would paint "−" on whoever played last (possibly the actor); the first chop after a reconnect shows only the "+" | TLFS:116, 509, 758, 805-883, 1021-1032 |
| `252`: one signed number per row (`mX`, or row-level `sm`), `m` = new balance, sign alone picks the win / lose effect — a non-winner may be positive, the `fP` row may be negative; "Cóng" only for a row ≤ 0 still holding 13 cards. No per-chop breakdown exists | TLFS:889-904, 1006-1010 |
| A chop that **ends the game** has no `251`; top-level `sm` would pass `fP.mX` to the chop effect but the result effect replaces it at once ⇒ visible only inside the `252` totals | TLFS:773-781, 894-904 |
| No other frame can carry a chop amount (`202` has no such field; `310` only sets my wallet variable) | TLFS:574-579, 658-714 |
| Rule sheet `lc_tlmn.png`: the "Chặt hàng" paragraph says what chops what and **nothing about money**; "LUẬT TÍNH TIỀN" lists "Heo Đỏ: phạt 6 lá", "Heo Đen: phạt 3 lá" (without the word "Thối"), then "Thối Ba Đôi Thông 6", "Thối Tứ quý 10", "Thối Tứ Đôi Thông 10" | looked at the image (crops `…\scratchpad\p6\img\lc_tlmn_2/4/5.png`) |

Bound for any design: without a patch the client shows **"+N / −N between the chopper and the player just chopped, at
the chop, same N for both, balances untouched"**, and one net number per seat at the end. It cannot show: a refund, a
payment at the close of a trick, a fee on the chop, or a breakdown.

---

## 3. Common practice [KNOWLEDGE — not evidence]

- In money games of TLMN a chop pays: the chopped player pays the chopper, on the spot at a real table; online games
  flash it at the chop and fold it into the game result.
- The price list is normally **the same as the "thối" list**: black 2 = half a red 2; each kind of "hàng" has a fixed
  price. The numbers differ from house to house.
- "Chặt chồng" / "chặt đè": the usual rule is that **the last player chopped pays for everything chopped in that trick
  and the earlier victims pay nothing** — which is what a "refund" field is for. Variants exist.
- A 2 beaten by a higher 2 is not a chop. A pair of 2s is priced as its two 2s. Three 2s cannot be chopped. A chop that
  ends the game still pays.
- Whether the house fee applies to chop money varies; I have no reliable general rule.

§1.5 shows the owner's older game followed exactly this tradition.

---

## 4. Proposed rule for the new platform (1 card = 1 stake)

### 4.1 Recommended — Option A: "chặt nào tính chặt đó"

**Price of what is chopped** — the sheet's own numbers, so players learn one list:

| Chopped | Cards | At a 1,000 table |
|---|---|---|
| black 2 (2♠, 2♣) | 3 | 3,000 |
| red 2 (2♦, 2♥) | 6 | 6,000 |
| pair of 2s | its two 2s added: 6 / 9 / 12 | 6,000 / 9,000 / 12,000 |
| ba đôi thông | 6 | 6,000 |
| tứ quý | 10 | 10,000 |
| tứ đôi thông | 10 | 10,000 |

**Rules.**
1. A chop is a "hàng" played on a single 2, a pair of 2s or another "hàng" — every line of the sheet's "Chặt hàng"
   paragraph, the "… nhỏ hơn" halves included, also when the smaller hàng was led. The chopped player owes the chopper
   the price of what was chopped. A 2 beaten by a higher 2 is not a chop and costs nothing.
2. **Chain: each chop is its own bill.** If C chops B's hàng, B owes C the price of B's hàng; what A owes B stands.
   Nothing is ever cancelled or refunded.
3. A chop is owed whoever wins the game. The play that ends the game can be a chop. "Đút 3 bích" does not double it. A
   chopped 2 or hàng has left the hand, so it is not charged again as "thối". A "cóng" player never played, so is never
   in a chop. An instant win has no chop.
4. No rake on chop money (open point 3).

This is deliberately **not** the traditional chain rule (§4.2). It is the one chain rule under which the client's
"+N / −N" is always true and the hold needs no change.

**Ledger and screen.**
- At the chop: nothing moves in the ledger. `251.fP.mX = price × stake` ⇒ "+N" at the chopper, "−N" at the chopped
  player, 3 s; seat balances unchanged.
- At the end: the one settlement transaction, as today. Each seat's `net` = its end-of-game part ± its chop lines;
  `Σ net + rake = 0`. `252` shows that one number per seat and the new balance.
- Why the number at the chop is honest: it is **final the moment it appears** (no later play can change it), it is
  **covered by the hold** (below), the balances do not move before the commit, and the help page says "tiền chặt được
  ghi nhận ngay và thanh toán khi hết ván". What remains: a game that is voided pays no chop, like every other amount of
  that game — the void notice covers it. The client cannot print the word "owed"; if the lead finds the bare "+N" too
  close to "paid", the fallback is to send no `mX` and let the chop appear only in the `252` totals — same rule, no
  code difference in the money path.
- A player can be **positive without winning** (chop income above their bill), and the **winner can be negative** (chop
  debts above what they collect); a row can be exactly 0 (the client prints "-0").

Draft sentence for the help page: "Chặt heo, chặt hàng: người bị chặt trả cho người chặt — heo đen 3 lá, heo đỏ 6 lá
(đôi heo tính từng con), ba đôi thông 6 lá, tứ quý 10 lá, tứ đôi thông 10 lá. Mỗi lần chặt tính riêng: bị chặt đè thì
trả giá bộ hàng của mình cho người chặt đè. Tiền chặt hiện ngay trên bàn và được thanh toán khi hết ván."

**What it changes.**

*Worst case for one seat — the hold stays 100 × stake.* A seat X that was chopped pays
`Σ price(X's chopped things) + (cards left, doubled at most) + penalties(cards left)`.
- Each price equals the penalty the same thing would cost if still held, and the "costliest split" of a hand is at least
  the sum over disjoint parts ⇒ `penalties(left) + Σ price(chopped) ≤ penalties(all 13 cards) ≤ 48`
  (= 12 + 6 + 30, the three penalty terms of `Settlement.cs:121-124`).
- A chopped seat has played, so it holds ≤ 12 cards and is not "cóng" ⇒ count part ≤ 2 × 12 = 24.
- Total ≤ 24 + 48 = **72** (the worst I can construct is 66: a led tứ quý chopped = 10, nine cards left = four 2s + a
  tứ quý + one card: 18 + 18 + 10 + 10). The existing maximum, 100, belongs to a seat that never played and therefore
  has no chop. ⇒ `MaximumLoss` unchanged; no cap; the proof needs one more exhaustive test, not a new constant.
  - *Correction, 2026-10-10 (after the rules were built, P6.1b, and reviewed — `rc1-chop.md`):* "the worst I can construct
    is 66" is not a construction any more: **66 is the exhaustive maximum** of what a chopped seat owes, over all 12,737,207
    hand shapes, and a played round reaches it; 72 remains the bound of this argument. The winner, which owes its chops
    alone, owes 48 at most — and the review built a legal four-seat round that reaches exactly 48. A seat that never
    played owes 100 and is in no chop.

*`Settlement` / `Round`.* The settlement needs the move history, reduced to a list of chops (chopper seat, chopped seat,
what was chopped): `RoundOutcome` (`Round.cs:65`) and `RoundState` carry it; `CardsPlayed` (`Round.cs:134`) says when a
play is a chop (the table's combination and its seat are already in the state: `Round.cs:298-316`). `Settlement` gets
chop reasons next to the nine it has (`Settlement.cs:7-35`), a result per seat instead of "losers pay the winner"
(`:48-63`), and its guard (`:155-160`) becomes "bill + chop debts ≤ maximum". Rake base unchanged.
- *Correction, 2026-10-10 (as built):* it is not `CardsPlayed` that says when a play is a chop — it is
  **`MoveResult.Chop`** (null unless the play was a chop; set on the play that ENDS the round too, which has no
  `CardsPlayed` and no `251`). `RoundState.Chops` / `RoundOutcome.Chops` hold every chop. The reasons are twelve
  (`ChopPaid`, `ChopReceived`, `Collected` beside the nine); the line numbers above are those of the rules before chop
  money. And one price this note did not list: four twos chopped cost 28 (they are a four of a kind AND four twos — the
  price of what is chopped is the penalty the same cards cost held, with no exception).

*Frames.* `251`: `fP.mX` (integer > 0) on a chop and **only** on a chop; still never `fP.rfu`. `252`: same shape; `mX`
is the seat's net including chops, so the `fP` row may be ≤ 0 and a `ps` row may be > 0. `202`: unchanged.

*Around it.* THIET-KE-P6 §5.6, §5.14 rows `251` / `252`, §12 question 1; the wire contract and golden frames; the game
record and its replay check; the e2e money oracle; the load generator's money model; the help page; one money-path
review of the change. The legality machine (`tools/tlmn-diff`) is not affected.

### 4.2 Alternative B — the traditional "chặt chồng"

Same prices. In one trick the final chopper collects from the **last chopped player** the price of everything chopped
along the chain; earlier victims owe nothing. This is the owner's older rule (with adding instead of doubling) and what
Go88's refund field implies.

- **It breaks the hold.** Worst chain I can construct (first game of a table, where only "tứ quý 3" and "ba đôi thông
  có 3♠" are instant wins; turn order seat 0 → 3):
  seat 0: 2♥2♦ · 7777 · JJJJ · 3♣3♦3♥ — seat 1: 4444 · 8888 · QQQQ · 2♣ — seat 2: 5555 · 9999 · KKKK · 2♠ —
  seat 3: 6666 · 10-10-10-10 · AAAA · 3♠.
  Seat 0 leads 2♥2♦ (12); then eleven tứ quý in rising order 4, 5, 6, … A, each chopping the one before: after AAAA the
  pile is 12 + 10 × 10 = **112**, owed by seat 2 (its KKKK was the last one chopped). All pass; seat 3 leads its last
  card, 3♠, and wins ("đút 3 bích"). Seat 2 still holds 2♠: 1 + 1 + 3 = 5. **Seat 2 loses 117 cards > 100.** (In later
  games a hand with three tứ quý is "sáu đôi" under default G12, chains stop at 8 bombs and my worst is 98.) 117 is
  constructed, not machine-proven as the maximum.
  ⇒ either the hold — and the minimum to sit — rises from 100 × to a newly proven figure (≥ 117; realistically
  120–130 ×), or a cap is written into the settlement (decision G8 "không trần" reversed, with a branch that almost
  never runs and must still be proven).
- **The table shows what does not happen.** At B's chop A sees "−6,000"; when C chops B, A is released and the client
  cannot show it. Only `252` is right. To stay honest B must send no `mX` at all.
- The settlement must also follow trick boundaries.

### 4.3 Alternative C — no chop money (the design as approved)

A chop only wins the lead. Nothing changes in the code. It differs from the owner's older game (§1.5) and from common
practice (§3).

### 4.4 One worked example, three options — table 1,000, four seats

An plays 2♥. Bình chops with ba đôi thông. Chi chops Bình with tứ quý. Later Dũng goes out first; An holds 3 cards,
Bình 2, Chi 4 (no 2, no hàng left). End bills: 3,000 + 2,000 + 4,000 = 9,000 to Dũng, rake 180.

| | A (recommended) | B (traditional) | C (none) |
|---|---|---|---|
| Chop money | An → Bình 6,000 (red 2); Bình → Chi 6,000 (ba đôi thông) | Bình → Chi 12,000 (6,000 + 6,000); An released | — |
| On the table | Bình +6,000 / An −6,000; then Chi +6,000 / Bình −6,000 — all final | Bình +6,000 / An −6,000; then Chi +12,000 / Bình −12,000 — An's minus silently void | nothing |
| An | −9,000 | −3,000 | −3,000 |
| Bình | −2,000 | −14,000 | −2,000 |
| Chi | **+2,000** (not the winner) | +8,000 | −4,000 |
| Dũng (winner) | +8,820 | +8,820 | +8,820 |
| House | 180 | 180 | 180 |
| Sum | 0 | 0 | 0 |

With the fee variants of open point 3, option A: fee on each positive result ⇒ Chi +1,960, house 220; fee on every
amount received ⇒ Bình −2,120, Chi +1,880, house 420.

The simple case of the owner's question (An's 2♥ chopped by Bình's tứ quý; Chi wins; An 3 cards, Bình 5, Dũng 7),
option A: An −9,000 · Bình +1,000 · Dũng −7,000 · Chi +14,700 · house 300.

---

## 5. Open points for the owner

1. **A chain of chops.** (a) Recommended: every chop is paid on its own — what flashes on the table is always what is
   paid, and the 100 × minimum stays. (b) The old way, as in your earlier game: only the last player chopped pays, for
   the whole chain — then the minimum to sit must rise above 100 × the stake (at least 117 ×, realistically
   120–130 ×; or a cap is added), and the first victim sees a minus on the table that is later not charged.
2. **The prices.** Same as the sheet's leftover list — black 2 = 3 cards, red 2 = 6, ba đôi thông = 6, tứ quý = 10,
   tứ đôi thông = 10, a pair of 2s = its two 2s, and a hàng beaten by a bigger hàng pays even if it was led? (Your
   earlier game: 2 / 4 / 4 / 8 / 8.)
3. **Fee on chop money.** (a) Recommended: none — the 2 % stays on what the winner collects at the end, and the number
   on the table is exactly what changes hands. (b) 2 % on money received from chops, or on each player's positive result
   as in your earlier game (a red-2 chop at a 1,000 table = 120 to the house); the "+N" on the table is then before fee.
