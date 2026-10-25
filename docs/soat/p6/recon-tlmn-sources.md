# TLMN — what we inherit and how it compares with this client

Date: 2026-10-09. Read-only. Companion of `recon-tlmn-client.md` (same abbreviations: TLFS, DLC, MBC, TLV, GPM, IMG…;
client paths are relative to `C:\SourceCode\Client\assets\`). Inherited paths are relative to `C:\SourceCode\_ke-thua\`.

Tags: no tag = read in the cited file · **[RUN]** = confirmed by executing code (the client's original module in Node)
· **[PORT]** = the inherited C# side of a run was my hand translation to JavaScript, not the C# itself
· **[MEMORY]** = the previous project's notes (secondary evidence) · **[INFER]** · **UNKNOWN**.

The inherited rules were calibrated against the **Go88** client of the old system. Whether they fit the **Sunwin**
client is the question of this document. Short answer: the *card rules* fit (one corner aside); the *game shape and the
money rules* do not.

---

## 1. Inventory of the inherited material

### 1.1 Rules (`CardGame-rules/`)

| File | Lines | What it implements | Depends on | Pure? |
|---|---|---|---|---|
| `Cards/Card.cs` | 93 | `Suit` (Bich 0, Tep 1, Ro 2, Co 3; :12-18); `Card(int Ordinal)` with `Rank = Ordinal/4 + 1`, `Suit = Ordinal % 4` (:27-34); Ba Cây leftovers `Value`, `IsAtRo`, `Compare` (:40-53); `Deck` — 52 cards, Fisher–Yates with `RandomNumberGenerator.GetInt32` (:70-92) | BCL only | yes |
| `TienLen/Rules/TienLenLuat.cs` | 244 | shape enum `TienLenBo` — 7 shapes (:18-36); `NuocDi(Bo, SoLa, KhoaCaoNhat)` (:39-43); `Bac` 3..15 (:91-96); `Khoa = Bac·4 + suit` (:102); `PhanLoai` classification (:130-146); `Doc` (:149-155); `ChatDuoc` "does A beat B" incl. the chop table (:213-243) | `Cards` | yes |
| `TienLen/Rules/TienLenMayVan.cs` | 213 | the turn machine: `DanhBai` (ownership check, classify, beat check, apply; :73-124), `BoLuot` (:127-146), `HetGioLuot` timeout (:154-163), `ChuyenLuot` next turn / new round / end (:173-200), refusal reasons and Vietnamese texts (:7-16, 203-212), result `TienLenKetQua` with `PlayedCards` (:46-60) | `Cards`, `State` | yes |
| `TienLen/Rules/TienLenMoveGenerator.cs` | 210 | `Generate(hand, onTable)` — legal moves built from hand structure, filtered through `Doc`/`ChatDuoc` (:44-80); `MinimumTurns` greedy estimate (:99-115) | `Cards`, `TienLenLuat` | yes |
| `TienLen/Rules/TienLenQuyetToan.cs` | 183 | settlement: flat base per loser, "cóng", "thối" penalties, 2 % rake on the winner (:56-182); `CoThoi` flag (:87-94) | `Cards`, `TienLenLuat` | yes — but uses `double` for the rake (`const double PheNhaCai = 0.02`, `Math.Floor(tongThu * PheNhaCai)`, :59, :179) |
| `TienLen/State/TienLenRoundState.cs` | 148 | per-player state (`Bai`, `ThuHang`, `DaBoLuot`, `LastPlayed`; :7-47) and round state (`TrenBan`, `LaTrenBan`, `DaDanhCaVan`, `LichSuBoLuot`, `GheRaBai`, `LuotCua`, `GheKeTiep`, `MoVongMoi`; :59-148) | `Cards`, `Rules` | yes |
| `TienLen/TienLenBotBrain.cs` | 256 | bot policy | `CardGame.Server.Bots` (`IBotBrain`, `BotPolicy`, `BotView`, `BotAction`), `Contracts.GameId` — **not in `_ke-thua`** | no (old framework) |
| `TienLen/TienLenBrainOptions.cs` | 162 | switches for bot abilities, with the arena numbers that justified each | none | yes |

Not inherited (only described in comments): dealing for TLMN, choosing the first player, instant wins, the table layer
(`SimmsTienLenTable`), the wire frames, the per-viewer projection. There is **no instant-win code and no chop-payment
code** anywhere in `CardGame-rules/TienLen` (grep `trắng|instant|3 bích`: only comments).

Quality notes:
- Identifiers and most comments are Vietnamese (`TienLenLuat`, `NuocDi`, `ChatDuoc`, `PhanLoai`, `BoLuot`, `HetGioLuot`,
  `MoVongMoi`, `GheKeTiep`, `KetQuaTien`…) — the new code must be 100 % English (`docs/KIEM-CHUNG-HE-CU.md:180-181`).
- The comments are the valuable part: they record measured facts and near-misses (§3).
- Namespaces `CardGame.Server.Games.*` belong to the old solution.
- `TienLenQuyetToan` mixes "measured on Go88" and "house rule, never measured" coefficients (it says so itself, :29-49)
  and computes the rake in floating point.
- `Card` carries Ba Cây semantics (`Value`, `IsAtRo`, `Compare`) that TLMN must not use (`TienLenLuat.cs:77-90` warns
  about exactly this).

### 1.2 Tests (`CardGame-tests/`)

`CardGame.Tests.csproj` references `..\..\src\CardGame.Server` and `CardGame.Contracts`, which are not in `_ke-thua`
— **nothing compiles as it stands**; the pure-rule tests need only the rule files above.

| File | Lines | Covers | Needs old framework? |
|---|---|---|---|
| `TienLenLuatTests.cs` | 209 | classification against `du-lieu/tlmn-phanloai.txt` (:51-123); the chop "anomalies" (:127-157); A and 2 strongest despite smallest ordinals (:159-172); straights need equal length (:174-184); no 2 in straights / pair-straights (:186-197); 5 and 6 pair-straights are not shapes (:199-208) | no |
| `TienLenMayVanTests.cs` | 184 | random games with 2/3/4 players always terminate (:70-128); no pass on a free lead (:130-140); timeout on a free lead plays the lowest card (:142-157); cannot play cards not held (:159-171); not your turn (:173-184) | no |
| `TienLenKetQuaTests.cs` | 177 | a pass that closes the round is reported as a pass, never as "played nothing" (:70-99); played cards reported exactly (:101-118); timeout variants (:120-162); a rejected move carries no cards (:164-177) | no |
| `TienLenMoveGeneratorTests.cs` | 190 | generator vs an uncapped subset scan: sound, never misses a playable turn (:80-130); suit corner cases (:132-162); free lead (:164-190) | no |
| `TienLenQuyetToanTests.cs` | 180 | replays 11 real **Go88** games from `du-lieu/tlmn-van-that.json` (:42-88); conservation "never mints money" (:91-124); thối flag ⇔ thối money (:126-150); the three unmeasured house coefficients (:152-180) | no — but it pins Go88's money rules |
| `TienLenKhungKetVanTests.cs` | 161 | shape of the old `252`/turn frames | **yes** (`CardGame.Server.Net`, `.Simms`) — keep as a scenario list only |
| `TienLenBotBrainTests.cs`, `TienLenAbilityTests.cs`, `TienLenArena.cs`, `TienLenArenaTests.cs` | 243 / 151 / 244 / 124 | bot legality, arena measurements | **yes** (`CardGame.Server.Bots`) — P7 material |

Test data:
- `du-lieu/tlmn-phanloai.txt` — 300,114 lines `codes|LABEL`, labels produced by running the **Go88** client's
  classifier in Node (`TienLenLuatTests.cs:8-22`: "node tools/sinh-luat-tlmn.js 300000"; the tool is not in `_ke-thua`).
  Label counts **[RUN]**: KHONG 258,614 · SINGLE 37,513 · PAIRS 2,224 · STRAIGHT 1,626 · THREE_OF_A_KIND 97 ·
  FOUR_OF_A_KIND 18 · THREE_PAIRS_STRAIGHT 12 · FOUR_PAIRS_STRAGHT 10. It tests **classification only** (no "beats"),
  and the bomb shapes are almost absent (40 cases in 300k).
- `du-lieu/tlmn-van-that.json` — 11 two-player Go88 games at stake 2,000: seats, rank `wI`, leftover cards, `mX`, `m`.

---

## 2. Rule by rule: inherited C# vs this client

"Client" = what the Sunwin client's code does (recon-tlmn-client.md §9) or, where the code is silent, what its rule
sheet IMG says (§10.3 there). Verdicts: **same** · **different** · **client silent** (the server is free).

| # | Topic | Inherited | This client | Verdict |
|---|---|---|---|---|
| 1 | Card code | `ordinal = (rank−1)·4 + suit`, rank 1 = A … 13 = K, suit 0 ♠ 1 ♣ 2 ♦ 3 ♥ (`Cards/Card.cs:23, 32-34, 12-18`) | `S = code%4 + 1`, `N = floor(code/4) + 1` (MBC:46-52), suits B/T/R/C (MBC:67-69) | **same** **[RUN]** |
| 2 | Rank order | `Bac`: 3…K, A = 14, 2 = 15 (`TienLenLuat.cs:91-96`) | `N` 1 → 14, 2 → 15 for TLMN (MBC:50-51); IMG "3 … K, A, 2" | **same** |
| 3 | Suit order | `Khoa = Bac·4 + suit` ⇒ ♠ < ♣ < ♦ < ♥ (`TienLenLuat.cs:102`) | `S` compared ascending (DLC:164, 298, 309); IMG "Bích < Chuồn < Rô < Cơ" | **same** |
| 4 | Playable shapes | single, pair, triple, four of a kind, straight, 3 pair-straights, 4 pair-straights (`TienLenLuat.cs:18-36, 130-146`) | the same seven (TLFS:461; DLC:195-265) | **same** — 300,114/300,114 labels of the inherited data file reproduced by the Sunwin classifier **[RUN]** |
| 5 | Straight | ≥ 3 consecutive ranks, no 2, A only on top (`TienLenLuat.cs:164-173`) | DLC:195-205; longest 3…A; IMG "K-A-2 không phải là sảnh" | **same** |
| 6 | Pair-straights | exactly 3 or 4 consecutive pairs, **no pair of 2s** (`TienLenLuat.cs:190-203`) | DLC:249-265 excludes 2s with a real flag; IMG "KK-AA-22 không phải là Ba Đôi Thông" | **same**. The inherited comment says this choice needs a *client patch* (`:179-188`) — true for Go88 (dead check), **not needed here** |
| 7 | 5 / 6 pair-straights | not shapes (`TienLenLuat.cs:8-16`; `TienLenLuatTests.cs:199-208`) | not shapes (no function in DLC); they exist only as instant-win codes 7/8 (TLFS:1009) | **same** |
| 8 | Same shape, who wins | equal card count and higher top key (`TienLenLuat.cs:219-220`) | pairs, triples, straights: same (DLC:292-312, 267-290). **Pair-straights of identical ranks**: the client compares the *lower* card of its top pair (DLC:331-333, 343-345) | **different in one corner** — client defect D2 **[RUN][PORT]** |
| 9 | Chop table | 3 pair-straights beat a single 2 only; four of a kind beats single 2, pair of 2s, 3 pair-straights; 4 pair-straights beat those and four of a kind; four of a kind does not beat 4 pair-straights (`TienLenLuat.cs:106-119, 213-243`) | identical (DLC:145-193); identical to IMG "Chặt hàng" | **same** **[RUN][PORT]** |
| 10 | Triple of 2s, four 2s | plain triple / plain four of a kind — nothing chops a triple | same (DLC:179) | **same** |
| 11 | Passing | allowed only when something is on the table (`TienLenMayVan.cs:132-135`); a passer is out until the round resets (`TienLenRoundState.cs:18-19, 45-46, 145`) | pass button hidden on a free lead (TLFS:1256); the pass counter assumes "out until reset" (TLFS:1013-1038) | **same model** |
| 12 | New round | when the turn would come back to the last player who played, or nobody is left to answer (`TienLenMayVan.cs:184-196`) | when `passes ≥ opponents holding cards` (TLFS:1017-1018) | **same count** as long as nobody leaves mid-game and every pass is one frame **[INFER]**; the inherited comment already says the two must count alike (`TienLenRoundState.cs:134-139`) |
| 13 | First player, first play | not in the rules: the caller passes the opening seat to `MoVongMoi` (`TienLenRoundState.cs:140-147`; tests use seat 0); no 3♠ rule | follows `250.tP.uid`, imposes nothing (TLFS:741, 1236-1238); IMG "Lượt đi trước sẽ là ngẫu nhiên" | **client silent** on the mechanism; the sheet promises random |
| 14 | End of the game | play continues until ≤ 1 player holds cards; finishers get ranks `ThuHang` 1, 2, 3… (`TienLenMayVan.cs:107-108, 173-182`) | IMG "Ván bài kết thúc khi 1 trong các người chơi đã đánh hết bài … Một người về nhất thì kết thúc ván chơi"; `252.fP` is that player (TLFS:773-781); no rank field is read | **different** — business decision (Q1) |
| 15 | Base payment | flat: a loser pays 1× the stake; the winner collects everything (`TienLenQuyetToan.cs:64-72, 145-182`) — measured on Go88 (`:29-39`) | IMG "Mỗi lá bài là 1 lần tiền cược": per card left. The code computes nothing | **different** (Q2) |
| 16 | "Cóng" (never played) | 2× the stake (`:67`) | IMG "phạt 26 lá" + penalties for 2s / bombs held; the client labels a loser holding 13 cards "Cóng" by itself (TLFS:1008) | different unit, same idea (2 × 13) |
| 17 | "Thối" penalties | red 2: 1×, black 2: 0.5×, four of a kind 3×, 3 pair-straights 1.5×, 4 pair-straights 3× — the last three never measured (`:41-45, 66-72`) | IMG: red 2 = 6 cards, black 2 = 3, 3 pair-straights = 6, four of a kind = 10, 4 pair-straights = 10. No thối effect or flag in the client | **different** (Q2). Same 2:1 red/black ratio |
| 18 | Instant wins | none | eleven `whR` codes (TLFS:1009), art for four; IMG lists eight and pays 26 cards each | **inherited has nothing** (Q6) |
| 19 | "Đút 3 bích" | none | IMG: losers pay double their cards left; no code | **inherited has nothing** (Q2) |
| 20 | Chop payments | none | `251.fP.mX` shown as +/− between chopper and chopped (TLFS:1100-1114); `rfu` parsed, ignored | **client silent** on amounts (Q12) |
| 21 | Rake | 2 % of the winner's take, `Math.Floor` on a `double` (`:59, 179`) | nothing shown anywhere | **client silent** (Q3) |
| 22 | Turn timeout | pass; on a free lead play the lowest card (`TienLenMayVan.cs:154-163`) | the client does nothing at zero; IMG "máy sẽ tự động 'Bỏ lượt'" (30 s); a server play for me is rendered (TLFS:1127-1129) | compatible; duration and the free-lead case are Q8 |
| 23 | Ownership check | every played code must be in the hand (`TienLenMayVan.cs:81-92`) | required: the client can send non-beating singles (D1) | keep |
| 24 | Players | 2–4 (tests 2/3/4; `TienLenQuyetToan.cs:147`) | seats 2 or 4 (TLV:285-292; CTP:177); IMG "tối đa 4, tối thiểu 2" | compatible |
| 25 | Shuffle | Fisher–Yates over a CSPRNG (`Cards/Card.cs:70-92`) | — | client silent |
| 26 | Order of `cs` / `dCs` on the wire | not in the rules | shown in wire order, never sorted (TLFS:1196-1198, 1123-1167) | new requirement |
| 27 | "Played or passed" result | `TienLenKetQua.PlayedCards` / `DidPlay` (`TienLenMayVan.cs:46-60`) | `251.fP.pS` 1 / 2 (TLFS:751-769) | maps one to one |
| 28 | Per-player last move for the end frame | `LastPlayed` (`TienLenRoundState.cs:21-41`) — needed by Go88's `252` | not read: only `fP.dCs` (TLFS:774-780) | not needed here |

Bottom line for a designer:
- **Reusable after renaming**: card model (without the Ba Cây members), `TienLenLuat` (classification, comparison, chop
  table), `TienLenMoveGenerator`, the play/pass half of `TienLenMayVan` and its result type, with their pure tests.
- **To be redone for this client**: end-of-game logic (row 14), settlement (rows 15–21), everything about instant wins.
- **Decide**: row 8 (follow the standard rule or mirror the client).

---

## 3. What the old documents and notes say about TLMN pitfalls

| Lesson | Source | Applies to this client? |
|---|---|---|
| The client locks moves, it does not merely hint: a server rule one branch off means the player **cannot press** and no error appears | `CardGame-tests/TienLenLuatTests.cs:8-17` | yes — same greying mechanism (TLFS:1315-1363) |
| A bot that plays a shape the client cannot classify freezes the whole table (5/6 pair-straights) | `CardGame-rules/TienLen/Rules/TienLenLuat.cs:8-16` | yes — `getRecommendCards` returns `[]` for an unknown shape on the table (DLC:187-192) |
| Three number scales (`Rank`, `Value`, `Bac`) and "never compare raw ordinals": A and 2 have the smallest codes | `TienLenLuat.cs:77-90`; `TienLenMoveGenerator.cs:22-31` | yes — same encoding |
| Go88's "no 2s in pair-straights" check was dead code; the owner chose to forbid and patch the client | `TienLenLuat.cs:179-188`; `TienLenLuatTests.cs:79-90` | **no** — Sunwin's check works (DLC:249-265) |
| A pass must be reported as a pass. "Played, zero cards" (`pS:1, dCs:[]`) blacked out the Go88 client's hand on every turn; measured on Go88: 59/59 pass frames had `pS:2` and no `dCs` | `TienLenMayVan.cs:21-44`; `CardGame-tests/TienLenKetQuaTests.cs:10-36` | the Sunwin client would not black out (an empty play just clears the table, TLFS:1115-1122), but the pass counter would be wrong ⇒ same rule |
| State a fact, do not infer it by diffing state ("the rules layer says whether cards were played") | `TienLenKetQuaTests.cs:33-36` | design rule |
| The client detects a new round by counting passes; server and client must count alike or the client thinks cards are still on the table | `TienLen/State/TienLenRoundState.cs:134-139` | yes (TLFS:1013-1019) |
| The client never ends or unblocks a game by itself: a stuck turn machine is a frozen table with money inside | `CardGame-tests/TienLenMayVanTests.cs:10-18` | yes — no timer in TLFS acts |
| The suit matters for singles and for the top card of a straight; a generator that offers only the lowest suit passes while holding a winner | `TienLenMoveGenerator.cs:117-129, 167-175` | relevant for bots / auto-play |
| Money: which coefficients were measured and which were house rules; rake only on the winner; conservation test | `TienLenQuyetToan.cs:29-55, 177-179`; `TienLenQuyetToanTests.cs:91-124` | the *method* yes; the numbers are Go88's |
| The "thối" flag had to match the Go88 client's own effect | `TienLenQuyetToan.cs:74-86` | **no** — no such effect here |
| Bots that never act burn every turn clock | `TienLen/TienLenBotBrain.cs:9-15` | P7 |
| Start deadlock: the host's start button appears only while handling a `cmd 5` from someone else and the snapshot's ready flag is not read; fixed by making the server re-send ready states to a newcomer | **[MEMORY]** `tlmn-loi-choi-2026-09-24` item C | **yes, same code shape** (TLFS:628-633, 1433, 1460-1468) plus one more: every `203` hides the ready button (TLFS:622) |
| "Ẩn danh" on 4-seat tables is a feature (anti-collusion), the server still sends real names | **[MEMORY]** same note, item B | yes (TLFS:1436, 1184) |
| Room target of every room frame comes from index 3 of the JoinRoom answer; Go88 answered `[3,true,0,-1,null]` | `tai-lieu-cu/GO88-SAMLOC-HOP-DONG.md` §3.1 | yes for the table-list path (TVC:499) |
| Go88: turn = 20 s exactly; on timeout the server leads the lowest card or passes; Go88's TLMN `202` carried `tft = 20000` | `GO88-SAMLOC-HOP-DONG.md` §4.2 | the Sunwin client hard-codes 20 and reads no `tft` (TLFS:1256, 1266) |
| Go88's client sent `cmd 5` twice in the same millisecond | `GO88-SAMLOC-HOP-DONG.md` §7.6 | not seen in TLFS (one `sendReady` per press), but auto-ready re-sends after every `202` (TLFS:1476) ⇒ `cmd 5` must be idempotent anyway |
| A lobby row on Go88 was a *pool* per stake, not one table (`uC` > `Mu`) | `GO88-SAMLOC-HOP-DONG.md` §9.1 | the Sunwin tile layout only ever shows per-stake sums (TLV:424-452) and joins through `313` — the same pool model |
| Rules were calibrated to Go88: re-verify per game; translate names with the rule tests as a net | `docs/KIEM-CHUNG-HE-CU.md:173-181` | this document |
| Keep the rule layer pure; nothing reaches a table unless the arena measured it | `docs/BAI-HOC-TU-HE-CU.md:123-130` | design rule |

`tai-lieu-cu/PROTOCOL.md` is the old internal v1.2 envelope, not Simms (`docs/HOP-DONG-CLIENT-TONG-QUAN.md` §5); there is
no old contract document for TLMN 250-254 at all (same section).

---

## 4. Open questions for the owner

Each: the decision, the options, and what the client supports. "Sheet" = the rule image the player reads.

**Q1 — Which game is it: "đếm lá" or ranked?**
(a) As the sheet says: the game ends when the first player is out, everyone else pays per card left.
(b) Classic ranked play (2nd/3rd/last), which is what the inherited turn machine does.
Client: built for (a) — one finisher in `252.fP`, one signed amount per player, no rank display. (b) would run on the wire
but shows no ranks and contradicts the sheet (the image would have to be replaced).

**Q2 — The payment table.** Confirm or change the sheet: 1 stake per card left · "cóng" 26 cards plus penalties ·
red 2 = 6, black 2 = 3, 3 pair-straights = 6, four of a kind = 10, 4 pair-straights = 10 · instant win 26 cards from
each · finishing on 3♠ doubles the cards left. Points the sheet leaves open: is a held 2 also counted as a card; does
"đút 3 bích" double penalties too; several bombs / overlapping shapes in one hand; what if the loser's balance is
smaller than the bill (cap? minimum balance to sit?). Client: shows whatever number arrives; nothing is computed locally.

**Q3 — Rake.** 2 % of the winner's take (inherited, measured on Go88) / another rate / none; rounding. Client: shows no
fee line anywhere; the sheet does not mention one.

**Q4 — Stakes and entry.** The list always draws 15 tiles (100 … 10M) and "create table" offers 12 (100 … 1M). Which are
live (a dead tile can only answer with a message)? Minimum balance per stake (old Go88 lobby: 10× the stake; with per-card
payment one game can cost far more)? Client: sends `313` for any tile without checking the balance.

**Q5 — Table sizes and private tables.** 2-seat "solo" (the default tab) and 4-seat; may a 4-seat table start with 2 or
3 players (sheet: 2–4)? Password tables and "join by number" on or off? Client: both sizes, password field and number
popup exist; join-by-number needs the server listed in the configuration and numeric room ids (≤ 6 digits).

**Q6 — Instant wins ("ăn trắng").** Which hands, and does the "first game / other games" split of the sheet apply?
The code knows 11 kinds (four of a kind 3s; four 2s; two fours; six pairs; 3 or 4 pair-straights with 3♠; 5 and 6
pair-straights; same colour; dragon; same-colour dragon); the sheet lists 8. Client: a banner exists only for six pairs,
same colour, dragon and same-colour dragon; the other seven end the game with amounts but no banner unless art is added.

**Q7 — Who starts.** Random every game (sheet) / previous winner / holder of the lowest card; any obligation on the
first play. Client: plays whoever the server names, no constraint.

**Q8 — Turn clock and timeout.** The bar is 20 s (fixed in code); the sheet says 30 s and "auto pass". Options: 20 s and
correct the sheet / keep 30 s with a bar that empties early. At timeout when the player must lead: lowest single
(inherited) or something else. Repeated timeouts: stay / removed after the game. Client: renders any server move for me.

**Q9 — Disconnection and leaving mid-game.** Keep the seat and let the clock act until the game ends (what the client
is built around: it resumes through `lr`), then how long may an absent player stay seated? Is leaving mid-game refused
(the client has the refusal text and then resumes) or allowed with a forfeit (which)? Note: merely switching tabs while
*waiting* makes this client leave the table by itself.

**Q10 — Players who are not ready when the host starts.** Sit out that game (they see timers but no cards) / the host
cannot start until all are ready / not-ready players are removed after a delay. And an idle host: wait forever / hand
the host role on / remove. Client: the host may start once one opponent is ready and is asked to confirm.

**Q11 — Bots.** None before P7 (decided) ⇒ TLMN needs two real players per table in the lab. Confirm.

**Q12 — Chop payments.** Settle only at the end / pay each chop at once (amounts? "chặt chồng" refunds?). Sheet: silent.
Client: can display an immediate +/− between the two players; ignores refunds.

**Q13 — "Báo quây" (collusion report).** The button exists on 4-seat tables and its confirm text — built in the client —
promises "tối thiểu 1× … đến 10× tiền cược nếu thông tin chính xác". Options: record the report for staff and answer a
neutral message (the promise stays on screen) / define a real reward / hide the button with a client patch.

**Q14 — Chat and invitations.** Free-text chat on (with filtering and rate limits) / quick lines and emoticons only.
Invitations to players in the lobby on / answer "nobody available". Client: chat needs 20,000 balance locally; both
features are wired.

**Q15 — Anonymous 4-seat tables.** The client hides names, avatars and balances until the deal but receives the real
ones. Accept this cosmetic anonymity / (anything stronger needs a client change).

**Q16 — Rule texts.** The image must say what the server does (Q1–Q3, Q6, Q8). The table's help button opens a web page
`<rules URL>1` that we have to provide. Who writes the text?

**Q17 — One table at a time?** The resume mechanism names a single room per account. Allow one seat per account
(recommended by the protocol shape) / more (second table cannot be resumed).

**Q18 — Equal-rank pair-straights.** Standard rule (higher top card wins; this client cannot *send* one such case, other
actors could) / mirror the client's comparison.

---

## 5. Proposed shape of the differential machine

### 5.1 What exists to run on the client side

Only two modules hold rule logic, both pure (recon-tlmn-client.md §9.6):

| Module | Exports used | Imports |
|---|---|---|
| `chunks:///_virtual/MauBinh_CardLib.ts` | `GameCard` (`decodeCard`, `N`, `S`, `serverCode`) | `cc` (`cclegacy._RF`, `_decorator.ccclass`), `./Define.ts` (`GameID`) |
| `chunks:///_virtual/DemLa_CardLib.ts` | default export, static functions `sortVector`, `isPairs`, `isThreeOfAKind`, `isFourOfAKind`, `isStraight`, `isThreePairsStraight`, `isFourPairsStraight`, `getRecommendCards`, `getCombination` (+ the `getHigher*` helpers behind them) | `cc`, `./Define.ts`, `./MauBinh_CardLib.ts` |

Not rule code but needed as glue (to be transcribed, ~30 lines, with the source lines quoted next to it): the PLAY
button's decision (TLFS:447-466) and the greying (TLFS:1315-1363). Optional, for the round-level check: the pass counter
(TLFS:1013-1038).

### 5.2 How to load it — demonstrated

Load the **shipped JavaScript**, not the restored TypeScript: it is what players run, and it needs no TypeScript
toolchain, no decorators, no path mapping. A bundle file is a sequence of `System.register("chunks:///_virtual/<name>",
[deps], factory)` calls. A 20-line shim is enough:

- cut the two modules out of the bundle text by name;
- evaluate each in a `vm` context whose only globals are `System.register`, `Math`, `console`;
- `System.register` calls `factory(exportFn)`, feeds each dependency to `setters[i]`, runs `execute()`;
- stubs: `cc` → `{ cclegacy: { _RF: { push(){}, pop(){} } }, _decorator: { ccclass: () => c => c, property: () => () => {} } }`;
  `./Define.ts` → `{ GameID: { TIENLEN: 1, BINH: 4, POKER: 6, BACAY: 3, BLACK_JACK: 13, … } }`.

Done in the scratchpad (`…\scratchpad\p6\tools\load_client_rules.js`, no npm dependency, Node 24): it loads both
`_reference_original_js/base.js` (the original Sunwin bundle) **and** `build/web-mobile/assets/base/index.6bf30.js`
(the bundle rebuilt from the restored TypeScript; module text differs by ~40 bytes). The two give **identical verdicts**
on the targeted cases and on 1,500 random hands = 12.3 M comparisons **[RUN]**.
Recommendation: the machine runs against the bundle that is released (and may keep the original as a second oracle);
pin a hash of the two module texts so that a client rebuild that changes them is noticed instead of silently re-baselined.

### 5.3 What to generate

| Layer | Inputs | Size |
|---|---|---|
| L1 classification | every set of 1–4 cards (52 + 1,326 + 22,100 + 270,725, exhaustive); every straight (all starts, lengths 3–12, sampled suits); every 3- and 4-pair-straight incl. the forbidden ones with 2s; 5- and 6-pair-straights; random junk of 5–13 cards | ~0.5 M |
| L2 "A beats B" | `B` drawn per shape (including a single 2, a pair of 2s, and empty = free lead); `A` = **every subset** of a 13-card hand dealt from the remaining cards; hands biased so that ties and bombs actually occur (same ranks as `B`, runs of pairs, a four of a kind) | 8,190 subsets per hand; 10⁴ hands ≈ 10⁸ comparisons |
| L3 hand level | same pairs: the *set* of moves the server accepts vs "client lets me select these cards **and** the PLAY button sends them"; plus the two aggregate facts "a legal move exists but PLAY is hidden" and "PLAY is shown but nothing is legal" | same run |
| L4 round level (optional) | whole random games on the C# turn machine (2, 3, 4 players, with timeouts): after every action feed the equivalent `251` to a transcription of the client's pass counter and assert that "client says new round" ⇔ "server opened a new round" | 10⁴–10⁵ games |

A coverage table must be part of the output and part of the pass condition (count of legal moves seen per
*(shape played, shape on table)* pair, trials per table shape): my first prototype used a weak random generator and
silently never produced one whole class — the kind of check that "only prints".

### 5.4 What to compare, and the expected-difference list

Compare verdicts, not suggestions (`getRecommendCards` returns *one* answer; which one is a UI matter).

- L1: C# shape == client shape for every input. Expected differences: none.
- L2/L3: C# "legal" == client "selectable ∧ sendable". Expected differences — each must be an explicit, counted class
  with an exact predicate, everything else is a failure:

| Class | Predicate | Seen in the prototype (12,000 hands, 98.3 M comparisons) |
|---|---|---|
| X1 — client sends a non-beating single | table = one 2; play = one card that does not beat it; the card is selectable because it belongs to a bomb the client offers | 5,279 + 42 (the 42: a lower 2 on a higher 2) |
| X2 — client cannot send a legal pair-straight | play and table are pair-straights of the same ranks and length; my top card is higher, the lower card of my top pair is lower than their top card | 105 (3 pairs) + 96 (4 pairs) |
| X2' — … and it was the only move | PLAY hidden although a legal move exists | 74 + 88 |
| X3 — client offers Q-Q-K-K-A-A-2-2 | PLAY stays visible, nothing is legal, nothing can be sent | 51 (separate targeted run, `chk_x3.js`: 2,151 of 2,151 such hands had exactly that run as the client's first recommendation) |
| anything else | — | **0** |

Prototype result in full: `…\scratchpad\p6\tools\diff_random_out.txt` (seed 20261009; 318 s single-threaded on this
machine). **[RUN][PORT]** — the "inherited" side was my JavaScript translation of `PhanLoai` / `ChatDuoc`
(`diff_proto.js`), so this is strong evidence that the inherited card rules fit this client, **not** the P6 verification:
that one has to run the real C#.

- Mutations that must turn the machine red (plan P6): let 3 pair-straights beat a pair of 2s; let a four of a kind beat
  4 pair-straights; allow a 2 in a straight; compare suits descending; accept a longer straight on a shorter one.

### 5.5 Plumbing options

| Option | How | Trade-off |
|---|---|---|
| A — data file (what the old project did) | Node writes `cards|label` lines once; a C# test reads the file | simple; but the file is a frozen snapshot of *a* client and covered classification only |
| B — generate at test time | a seeded C# generator writes cases; Node evaluates the client bundle and writes verdicts; C# compares, checks coverage, applies the expected-difference list | always tests the client that is about to ship; needs Node where the tests run (the e2e suite already uses Node `.mjs`) |
| C — Node drives, C# answers over stdin/stdout | one process each, streaming | fastest for 10⁸ cases; most plumbing |

### 5.6 What the machine cannot cover

The client has no code for: instant wins, scoring, "thối", "cóng" amounts, chop payments, first-player choice, timeouts.
Those rules have no client oracle — they need their own tests against the owner's table (Q2, Q6) and against the sheet's
worked examples (the five- and six-pair examples and the six-pairs example in IMG).

---

## 6. Not found / could not determine

- No capture of the original Sunwin TLMN traffic exists in the material given; every "what the server sent" is derived
  from what the client reads. Open items are listed as U1–U12 in recon-tlmn-client.md §13.
- The generator of `tlmn-phanloai.txt` (`tools/sinh-luat-tlmn.js`) and the Go88 capture
  (`C:\Go88Capture\captures\tlmn-vaban-20260923-204031.jsonl`) quoted by the inherited comments are not in `_ke-thua`;
  I did not look outside the allowed folders.
- The old table layer for TLMN (`SimmsTienLenTable`, dealing, first player, frames) is referenced in comments only.
- The inherited C# was read, not compiled or run (no build allowed); the comparison runs used a JavaScript translation
  of two functions.
- Remote content: the rules page behind the table's help button; texts the original server sent for errors, kicks and
  the "Báo quây" answer.
