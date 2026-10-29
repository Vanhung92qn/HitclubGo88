# Thiết kế — Poker Texas Hold'em (gid 6)

Ngày: 2026-10-28 · Trạng thái: 🟢 HIỆN HÀNH — thiết kế server + plan của Poker trên khung bàn bài, mô hình ví bàn.
**Chủ dự án DUYỆT §3 và §8 "theo đề xuất" (2026-10-28); chờ lead trả lời §6** (làn `game/poker`, worktree `C:\game-poker`). Hợp đồng dây:
`HOP-DONG-POKER.md`. Khung nền: `THIET-KE-P6.md`, `THIET-KE-VI-BAN.md`; mẫu gần nhất: Liêng (`THIET-KE-LIENG.md`).

**Mục lục.** 1 Phạm vi · 2 Sự thật nền · 3 Luật đề xuất · 4 Cắm vào khung · 5 Đường tiền · 6 Đề xuất cho lead · 7 Plan ·
8 Câu hỏi cho chủ dự án · 9 Thuật ngữ đề xuất · 10 Rủi ro.

---

## 1. Phạm vi

| Phần | Bản đầu? |
|---|---|
| Poker Texas Hold'em **gid 6**, bundle `poker` (màn bàn `AlonePokerFullScreenGameView` ⊂ `BaseBettingGame`), mua chip vào bàn | ✅ |
| Luật thuần `Games.Poker`: chấm 7 lá, máy cược 4 vòng, nồi phụ, chia nồi, phế, máy đánh hộ, bản chép ván | ✅ |
| Can thiệp admin (bias chia theo nhãn, set bài một ván) qua `ISteerableDeal` có sẵn | ✅ đề xuất (Q8) |
| Bot Poker (não chơi) | ❌ — thuộc làn bot game bài (`THIET-KE-BOT-GAME-BAI.md`) |
| Lịch sử chơi (popup hồ sơ), nén sổ cái ván mô hình 2 | ❌ — như Liêng, làm sau gói khung (`THIET-KE-VI-BAN.md` §11 Q-F) |
| **Poker AOF gid 426** (`cc30-poker-aof-7985`) | ❌ — game khác: họ cc30, chỉ tất tay / úp, sảnh và cash-out riêng (`HOP-DONG-POKER.md` §14). Đề xuất làn riêng sau, dùng lại cổng cc30 của Sicbo (Q1) |

## 2. Sự thật nền

- Client **không** có lệnh rút chip, **không** so bài, **không** tính tiền — trừ việc tự trừ mù lúc chia (`HOP-DONG-POKER.md` §7.1);
  nó chỉ tự chấm nhãn bài của chính mình (§12 của hợp đồng).
- Mọi thứ Poker cần từ khung **đã có** nhờ Liêng: ví bàn T1–T4 (`699`), `204/5/754/698` (`StartPolicy.ReadyThenCountdown`),
  sảnh từng bàn (`TableListing.EveryTable`, `315/316`), `Narration.Undealt` (`750 cs []`), đồng hồ ghế / cả bàn, nối lại
  (`ITableRound.ViewOf`), bộ soi lá úp, can thiệp (`ISteerableDeal`, `DealSteering.cs`).
- **Nồi phụ và chia nồi không cần mở rộng mối nối**: kết ván chỉ đưa cho khung **số ròng từng ghế** + phế từng ghế + gốc phế
  (`RoundEnd`, `TableGame.cs:399-406`) — Liêng đã quyết toán nồi phụ nhiều mức đúng cách này (`Games.Lieng/Settlement.cs`). Phanh của
  khung vẫn đúng với Poker: Σ ròng + phế = 0; ròng ≥ −chip lúc chia; phế ≤ ⌊gốc × tỉ lệ / 10.000⌋; gốc ≤ Σ chip − chip nhỏ nhất (gốc =
  phần người thua góp vào nồi ≤ Σ chip − chip của một người thắng).
- **Một chỗ khung chưa khớp** (F1, §6): khung chỉ chia cho ghế có **chip ≥ mức cược** (`TableActor.Stack.cs:19`,
  `CardTableStore.Stack.cs:170`), còn mù lớn của Poker là **2 × mức cược** (PFS:2090) và client mở popup nạp khi chip < `2b` (BBG:1384).
- `_ke-thua/CardGame-rules/` **không có** mã Poker (chỉ `BaCay/`, `Cards/`, `Lieng/`, `MauBinh/`, `TienLen/`; `Cards/Card.cs:6` chỉ nhắc tên
  Poker trong chú thích) ⇒ bộ chấm 7 lá viết mới; đối chứng bằng **số tổ hợp sách giáo khoa** (§7 B1) + một bản đọc JS độc lập (B2) +
  nhãn của client (B3).

## 3. Luật đã chốt (No-Limit Texas Hold'em) — chủ dự án 2026-10-28: "theo đề xuất"

| # | Luật | Đề xuất | Nguồn / lý do |
|---|---|---|---|
| R1 | Số người, bàn | 2–9 người; bàn **5 và 9** ghế | client có bố cục 5 và 9 (BBG:730-731); như Liêng |
| R2 | Mức cược | **15 mức** 100 … 10 tr, `b` = **mù nhỏ** | như Liêng; `b` là bước thanh tố (RP:161) |
| R3 | Mù | SB = `b`, BB = `2b`, không ante | client tự trừ đúng vậy (PFS:2086-2093) |
| R4 | Người chia | ván đầu của bàn: rút ngẫu nhiên; ván sau: ghế được chia kế tiếp (chiều ghế tăng, vòng lại) sau người chia ván trước (bộ nhớ bàn) — nút đơn giản, không luật "nút chết" | `DealRequest.Memory` |
| R5 | Vị trí mù | SB = ghế được chia sau người chia, BB = ghế sau SB; **hai người: người chia là SB** | luật Hold'em |
| R6 | Thứ tự hành động | trước flop: ghế sau BB (hai người: SB); sau flop: ghế còn bài đầu tiên sau người chia | luật Hold'em |
| R7 | Kết một vòng | mọi ghế còn cược được đã hành động kể từ lần tố đủ cuối và bằng mức bàn; trước flop BB được lượt dù mọi người chỉ theo (option) | client hỗ trợ (BBG:916) |
| R8 | Trần tố | tố nhiều nhất = chip mình sau khi theo, không vượt chip-sau-khi-theo lớn nhất của ghế còn bài khác — **trùng trần client** | RP:151-164; như Liêng |
| R9 | Tố ít nhất | **Q2** — đề xuất theo client: `b` (hoặc cả trần khi trần < `b`) | RP:82-101 |
| R10 | Quyền tố | **theo client** (chủ dự án chốt Q10, 2026-10-29: "làm theo luật dân gian hoặc bám theo client"): ghế tới lượt được tố đúng khi client hiện TỐ — còn hơn mức theo, và còn ghế khác đủ chip đáp lại — dù trước đó có lần tất tay nhỏ hơn `b` hay không; không có quy tắc "tất tay nhỏ không mở lại" của TDA | BBG:915-925; RP:151-164 |
| R11 | Theo không đủ | thành tất tay (`pS 5`) | client "tất tay" (BBG:926) |
| R12 | Hết giờ / rớt mạng | máy đánh hộ: **Xem** nếu được, không thì **Úp**; ghế giữ tới hết ván | như Liêng L5 |
| R13 | Rời giữa ván | ghế được chia không rời giữa ván (`MayLeave` false) | như Liêng L6 |
| R14 | Chấm bài | 5 lá tốt nhất trong 7; TPS (10-J-Q-K-A cùng chất có nhãn riêng 9 "TPS Thượng") > Tứ quý > Cù lũ > Thùng > Sảnh > Xám > Thú > Đôi > Mậu thầu; A đứng hai đầu sảnh (A-2-3-4-5 thấp nhất, K-A-2 không); so tiếp lá phụ; **chất không xếp hạng** ⇒ hoà | luật Hold'em; nhãn PFS:2116-2120 |
| R15 | Nồi phụ | như Liêng: cắt ở mỗi mức một ghế còn bài dừng; tiền ghế úp ở lại; nồi trên cùng lấy mọi thứ trên mức cuối; phần không ai theo nổi là nồi chỉ ghế đó tranh, về lại ghế đó, không phế | `Games.Lieng/Settlement.cs` |
| R16 | Chia nồi | hoà ⇒ chia đều; **chip lẻ** cho người hoà đầu tiên tính từ sau người chia (mỗi người một chip tới hết phần dư) — dư có chủ, không bốc hơi | `CLAUDE.md` §3.8 |
| R17 | Phế | **Q4** — đề xuất như Liêng: **2 %** (200 phần vạn) từng nồi, trên phần mỗi người thắng lấy **từ người khác** (phần chia − phần mình góp vào nồi đó), làm tròn xuống, dư ở lại người thắng | Liêng M3 |
| R18 | So bài | ≥ 2 ghế còn bài sau river (hoặc sau chạy bài) ⇒ lật mọi ghế còn bài; còn 1 ghế ⇒ lấy hết, **không lật**, không lật thêm lá chung | như Liêng |
| R19 | Chạy bài | không ai cược được nữa ⇒ lật nốt lá chung từng vòng (**Q7**) rồi so | |
| R20 | Mua chip | **Q3** — đề xuất `mMBI` = 40 × `b` (20 BB), `MMBI` = 200 × `b` (100 BB); vượt `MMBI` ⇒ từ chối cả lệnh (khung) | |
| R21 | Chip tối thiểu để được chia | **2 × `b`** (đủ mù lớn) — cần khung (F1) | PFS:2090; BBG:1384 |
| R22 | Thời gian | lượt 20 s (client) + biên; `754` 15 s; `tfeg` 7 s; chi tiết §4 | như Liêng; probe đo |
| R23 | Can thiệp | **Q8** | `TINH-NANG-CHO-PHEP.md` |

## 4. Cắm vào khung

**Dự định viết** (theo khuôn Liêng — không đụng `TableGame.cs`, `RoomGateway.cs`, `TableStoreContract.cs`):

| Nơi | Gì |
|---|---|
| `backend/src/Games.Poker/` (chỉ tham chiếu `Platform.Core`) | `Card`, `HandValue` + `HandEvaluator` (5 tốt nhất trong 7, giá trị so được một số `long`, nhãn 0–9, `BestFive`), `Deal` (xáo 52 lá qua `IShuffleSource`: 2 lá mỗi ghế + 5 lá chung; người chia, mù), `Round` (bất biến; `Start`, `Apply`, `Elapsed`-friendly `TimeoutMove`, `RaiseRange`, `RunOut`), `Settlement` (nồi phụ, chia nồi, chip lẻ, phế), `RoundView` (góc nhìn một ghế: bài mình + lá chung đã lật), `PokerRoundTranscript` |
| `backend/src/Platform.Protocol/Poker/` | `PokerWire` (gid 6, mã lệnh, hằng client), `PokerFrames` (`750`, `751`, `753`, `752`, `202` chờ / xem / nối lại) |
| `backend/src/Platform.GameHost/Games/Poker/` | `PokerGame` (`ITableGame` + `ISteerableDeal`: gid 6, `Rules` = ghế {5, 9}, 15 mức, ≥ 2 người, `ReadyThenCountdown(754, 15 s)`, phế, `tfeg`, `EveryTable`, `BuyInRules`; `RoomCommands` = {757, 758, 759, 760}; `HoldFor` ném như Liêng; `ParametersOf` = `{"previousButton":n|null}`), `PokerRound` (`ITableRound`), `PokerFrameTypes` (khung ghế chỉ dựng từ `RoundView`; khung cả bàn chỉ dựng từ sự kiện luật — `750` của người xem lấy SỐ GHẾ của ván chia, `DealMarks`, vì sự kiện chia giữ mọi lá úp), `PokerClock`, `PokerWords`, `PokerMemory` (ghế người chia ván trước) |
| Đăng ký | một dòng `CardTableHosting`; `COPY` Dockerfile; `Platform.slnx`; migration **V110** (`game_switch(6)` **đóng**, `card_game(6, money_model 2)`) |

**Sự kiện luật → khung** (một đổi một, như Liêng):

| Sự kiện | Khung | Đồng hồ sau đó |
|---|---|---|
| Chia | `750` riêng từng ghế được chia (bài từ `RoundView`) + `750 cs []` cho ghế không được chia (`Narration.Undealt`) | ghế `tP`: hoạt cảnh chia(n) + 20 s + 1 s; không ai cược được ⇒ cả bàn 1,5 s rồi chạy bài |
| Một nước trong vòng | `751` công khai | ghế kế: 20 s + 1 s |
| Vòng đóng, sang vòng | `753` công khai (lá **của vòng mới** + nồi đã gom) | ghế `tP`: hoạt cảnh lật (≤ 0,7 s) + 20 s + 1 s |
| Chạy bài một vòng | `753` không `tP` | cả bàn ≈ 1,5 s |
| Ván kết | `RoundEnd` ⇒ khung quyết toán rồi kể `752` (`cs`/`rh`/`ph` chỉ ghế lúc so bài) | `tfeg` + 1,5 s |

Số "hoạt cảnh" lấy từ mã (`HOP-DONG-POKER.md` §10) và **đo bằng probe P3/P5** trước khi chốt — nguyên tắc như Liêng: đồng hồ server không
bao giờ chạy trước thanh 20 s của client. **Đã đo (B4, 2026-10-29), khớp mã trong 20 ms:** chia = 0,8 + 0,18 × (2n − 1) s (2 ghế 1.353 ms,
4 ghế 2.069 ms); lật lá tới lúc trao lượt: flop 669 ms, một lá ≈ 500 ms; `tfeg` 7 s: client xoá bài ở 6 s, chờ lại ở 7 s. ⇒ `PokerClock`:
`DealAnimation(n)` như công thức, `Flop` 0,7 s, `OneCard` 0,5 s, cộng biên 1 s sau thanh 20 s như Liêng.

**`ISteerableDeal`** (Q8): `Draw` = xáo cả bộ (gồm 5 lá chung) bằng nguồn của bàn; `Strength(drawn, ghế)` = **giá trị bài cuối** của ghế với
đủ 5 lá chung — **chính xác** (cùng hàm so bài lúc so); `Holds` = bài đích danh `four_of_a_kind`, `straight_flush`; `Deal = Round(Draw)`.

## 5. Đường tiền — không có đường mới

- Poker dùng **nguyên** ví bàn của khung (`THIET-KE-VI-BAN.md` §3): T1 mua / nạp (`699`), T2 chia (chip lúc chia, `COMMIT` trước khi có lá),
  T3 kết ván **một** giao dịch giữa các ví bàn + phế vào tài khoản phế, T4 trả chip khi ghế kết thúc; huỷ ván không di chuyển tiền.
  **Trong ván không có bút toán nào**: mù và cược nằm trong giá trị bất biến `PokerRound` trên RAM của actor bàn, trần = chip lúc chia.
- Lớp game chỉ trả `RoundEnd`: ròng + phế từng ghế + gốc phế, tính bằng số nguyên (`long`, nhân chia qua `Int128` như Liêng), làm
  tròn xuống, phần dư có chủ (R16, R17). Không chạm sổ cái, không SQL, không ví.
- **Bất biến luật thuần phải kiểm** (100.000 ván, 2–9 ghế, chip lệch nhau): ván luôn kết thúc; Σ nồi = Σ cược; mỗi nồi: Σ phần chia + phế =
  tiền nồi; Σ ròng + phế = 0; ròng ≥ −chip lúc chia; chip sau ≥ 0; người lấy nồi = mọi tay **bằng nhau và mạnh nhất** trong người tranh nồi
  đó; chip lẻ đúng người; phế mỗi người = ⌊phần lấy từ người khác × tỉ lệ / 10.000⌋; ghế úp không bao giờ lấy nồi, không bao giờ bị lật;
  mức bàn luôn thuộc một ghế còn bài; lời từ chối không đổi gì; bản chép phát lại ra đúng kết quả, mã hoá–giải mã đúng từng byte.

## 6. Đề xuất cho lead (`p6-framework`) — KHÔNG sửa 3 tệp đóng băng

| # | Việc | Đề xuất | Nếu không làm |
|---|---|---|---|
| **F1** | Chip tối thiểu để được chia = **2 × mức cược** (mù lớn) | Sửa đổi 5 của mối nối 2: `BuyInRules` thêm `DealtFromStakes` (mặc định 1; Poker 2) ⇒ `TableActor.Stack.Dealable` (`:19`), số `Hold` của yêu cầu chia T2 (`CardTableStore.Stack.cs:170` so `request.Hold`), giữ chỗ ghế thiếu chip K3 (cùng `Dealable`). Liêng, Xì Tố không đổi | Poker tự đặt mù lớn thiếu thành tất tay (luật chuẩn) ⇒ client đã tự trừ `2b` nên **hiện chip âm** ở ghế BB tới `752`; khung không mời ghế chip ∈ [`b`, `2b`) nạp thêm dù client đã mở popup |
| F2 | `202` cho người **chỉ xem** vào giữa ván | (tuỳ chọn, cùng HANDOFF của Liêng) cho game một "góc nhìn công khai" của ván khi dựng `202`: lá chung đã lật, D/SB/BB, nồi, cược vòng | bản đầu chấp nhận: `202` đó không có lá chung / nồi; `753` / `752` tự vẽ lại (`HOP-DONG-POKER.md` §4.3) |
| F3 | Số migration | dành **V110–V119**, mã thời gian từ `20261029100000` (V100–V109 làn Xì Tố đã xin) — lúc lên main mã EF thành `20261029140000_Poker` (Lô Đề đã giữ `20261029100000`), SQL vẫn V110 | — |
| F4 | Phần dùng chung lúc gộp | số công tắc + `card_game` "…,6:2" của test đếm; tên game 6 ở admin `Games.tsx` và lịch sử chơi; trang "Can thiệp game bài" nhận gid 6 + bài đích danh; `tools/test_service_tags.py` | — |
| — | Xác nhận | nồi phụ / chia nồi / 4 vòng / chạy bài nằm **trong game**, mối nối không đổi (§2) | — |

**Lead trả lời (2026-10-28, chủ dự án chuyển):** đồng ý cả bốn.
- **F1** — làm thành **sửa đổi 5 của mối nối 2** (mục `re` của Mậu Binh dời sang sửa đổi 6), chờ chủ dự án duyệt kế hoạch của lead:
  `BuyInRules.DealtFromStakes` mặc định 1, ngưỡng `b × DealtFromStakes` ở phép xét chia, xét sẵn sàng, giữ chỗ ghế thiếu chip và bước
  chia T2 (`TableActor.Round.cs:365`); **khung từ chối dựng bàn khi hệ số ngoài 1 … `LeastStakes`** (Poker 2 ≤ 40); không migration,
  không đổi số tiền nào (T2 chỉ dùng nó làm ngưỡng); tag **`p6-framework-3`**, tua nhanh `main`, rồi làn rebase. Luật Poker vẫn giữ
  đường mù lớn thiếu → tất tay làm phòng thủ (khung sẽ không bao giờ chia như vậy). **Chủ dự án duyệt kế hoạch F1 của lead nguyên văn
  (2026-10-29)**; lead làm và nhắn làn Poker khi có tag — B5 bắt đầu từ tag đó, gộp `main` mới (prod lúc đó: `main` `22e7042`).
- **F2** — chấp nhận cho bản đầu; gộp với mục `re` của Mậu Binh ở sửa đổi 6 khi chủ dự án muốn.
- **F3** — cấp **V110–V119**, mốc từ `20261029100000` (Xì Tố V100–V109; Lô Đề chưa giữ; Baccarat tạm V095); thứ tự áp theo mốc thời gian. Lúc lên main (2026-10-29) mã EF đổi thành `20261029140000_Poker`, sau `20261029130000_CardBotAdminPage`.
  (2026-10-29: Xì Tố lỡ đặt V110 — trùng dải này; lead cấp cho Xì Tố V120–V129, **V110–V119 vẫn của Poker**.)
- **Tag `p6-framework-3` = `0b0b4a5`** (con của `main` `326e4f1`, 2026-10-29): `BuyInRules(LeastStakes: 40, MostStakes: 200,
  DealtFromStakes: 2)`; khung dùng một số `TableEntry.LeastDealt` = `b × DealtFromStakes` cho chọn ghế chia, đếm sẵn sàng / đếm ngược,
  ghế thiếu chip K3 và `Hold` của T2; dựng bàn ném `ArgumentException` khi hệ số ngoài 1 … `LeastStakes`; `TableGame.frozen.txt`
  REVISION 5. F2 ghi vào sửa đổi 6 (cùng `re` của Mậu Binh). F4 thêm: lịch sử chơi `HistoryWords.ServiceOf` (`HistoryRounds.cs`) —
  làn thêm `6` ⇒ tên client dùng (tra `textclient.ts`, dẫn `tệp:dòng`); số đếm trên `main`: 12 công tắc, Xì Tố +1, Poker +1, `card_game`
  thêm "6:2"; bot Poker mua chip theo `LeastDealt` (2b), không theo 1 mức như `LiengBotPlayer`.
- **F4** — đúng danh sách, thêm: bài đích danh ở `CardDealAdmin.NamedHands` (có test giữ khớp) + nhãn ở `CardDeal.tsx`; khi Poker có bot,
  ngưỡng tự nạp của bot là **2b**. Lead soát mã luật Poker lúc gộp.

## 7. Plan — mỗi bước một tiêu chí kiểm bằng hiện vật + đột biến

Test chạy **vùng của làn** (`Games.Poker.Tests`, lớp Poker trong `Platform.GameHost.Tests`), PostgreSQL thật ở `C:\pg-test` (cổng
55433, chuỗi kết nối qua `ConnectionStrings__PlatformTest`). Đột biến chỉ ở mã tiền / lá úp mới, ≤ ~12 phép, làm tay khi viết.

```
B0. Duyệt hợp đồng + §3/§8 (chủ dự án), §6 (lead)
    → verify: câu trả lời ghi vào hai tệp này; F1 có tag khung hoặc quyết "tất tay mù".
B1. Luật thuần Games.Poker + Games.Poker.Tests
    → verify: (a) duyệt HẾT 2.598.960 bộ 5 lá: số mỗi loại = sách (TPS 40 gồm 4 TPS Thượng · tứ quý 624 · cù lũ 3.744 · thùng 5.108 ·
      sảnh 10.200 · xám 54.912 · thú 123.552 · đôi 1.098.240 · mậu thầu 1.302.540) và đúng 7.462 giá trị khác nhau;
      (b) duyệt HẾT 133.784.560 bộ 7 lá một lần bằng công cụ, ghi NHAT-KY (TPS 41.584 · tứ quý 224.848 · cù lũ 3.473.184 · thùng
      4.047.644 · sảnh 6.180.020 · xám 6.461.620 · thú 31.433.400 · đôi 58.627.800 · mậu thầu 23.294.460); test thường lấy mẫu 7 lá
      so với "tốt nhất trong 21 tổ hợp";
      (c) 100.000 ván ngẫu nhiên — mọi bất biến §5; (d) ca viết tay: hai người (mù, thứ tự), BB option, tố ít nhất / mở lại, tất tay
      từ mù, nồi phụ 3 mức, chia nồi có chip lẻ, phần không ai theo, chạy bài; (e) bản chép phát lại đúng từng byte.
    + đột biến phải đỏ: bỏ chip lẻ · phế trên cả nồi · chia nồi cho một người · nồi phụ bỏ qua mức tất tay · bỏ lá phụ · thiếu sảnh
      A-2-3-4-5 · ghế úp được lấy nồi · nhận tố vượt trần · tất tay nhỏ mở lại quyền tố (trước Q10; nay luật mở theo client — đột biến ngược: gài lại quy tắc khép) · bỏ BB option.
B2. Bản đọc tiền thứ hai: e2e/poker-rules.mjs (JS, bộ chấm + bóc nồi viết độc lập) phát lại e2e/testdata/poker-money.jsonl
    (≥ 1.500 ván từ B1) → verify: khớp từng đồng; + đột biến JS: chip lẻ, gốc phế.
B3. tools/poker-diff: getMark của client (ACL) vs loại bài của server trên cả 2.598.960 bộ 5 lá
    → verify: đếm đủ 2.598.960 bộ đã so; danh sách lệch ghi vào HOP-DONG-POKER §13.
B4. Probe client thật + máy chủ giả (e2e/probes-poker P1–P8, e2e/stub/poker-world.mjs), cả hai bộ mã
    → verify: mỗi probe ghi hành vi; đo hoạt cảnh chia / lật lá / tfeg; chốt cách chạy bài (P8); đột biến tự kiểm phải CHANGED — chỉ ở
      các probe tiền / lá úp (P1 mua chip, P3 trừ mù, P4 trần tố, P6 ngưỡng nạp 2b, P7 lá chung khi nối lại), theo quy tắc chi phí test.
B5. Khung dây + cắm khung (Platform.Protocol/Poker, Platform.GameHost/Games/Poker, CardTableHosting, Dockerfile, slnx, V110)
    → verify: khung vàng viết tay từng chữ, cả hai bộ mã (750, 751, 753, 752, 202 chờ / xem / nối lại); quét ~120 bàn qua TableActor
      thật: bất-can-thiệp lá úp — đổi lá ghế khác và lá chung CHƯA lật ⇒ khung tới X giống từng byte; PokerPlugInTests (kiến trúc);
      python -B tools/test_service_tags.py.
    + đột biến phải đỏ: 753 gửi lá của vòng sau · bài ghế khác vào 750 / 202 · sb dạng chuỗi ở 750 · cb cộng dồn cả ván.
B6. PostgreSQL thật: PokerOnPostgresTests (≥ 24 ván qua CardTableStore: mua / nạp, nồi phụ, chia nồi, rời bàn trả chip)
    → verify: đối soát sổ cái 0 lệch, COUNT giao dịch đúng số, không đồng nào sinh / mất; LiveMigrationTests có V110.
B7. Soát đối kháng 1 vòng (tiền + lá úp); vòng 2 chỉ khi vòng 1 có lỗi cao trên đường tiền, chỉ đọc bản sửa.
B8. NHAT-KY, bảng thuật ngữ CLAUDE.md, README; commit; push nhánh; HANDOFF cho lead (gộp, F4); deploy lab, công tắc ĐÓNG;
    chủ dự án mở game ở admin, thử bằng client thật (buồng lái e2e/cockpit).
```

## 8. Câu hỏi cho chủ dự án — ĐÃ CHỐT 2026-10-28: cả 9 câu "theo đề xuất" (cột Đề xuất là câu chốt)

| # | Câu hỏi | Đề xuất |
|---|---|---|
| Q1 | Phạm vi | Làm **Hold'em gid 6** trước; Poker AOF gid 426 là làn riêng sau |
| Q2 | Tố ít nhất | **(A)** theo client: ≥ `b` (mù nhỏ), hoặc cả trần khi trần < `b` — mọi nấc thanh trượt đều hợp lệ. (B) chuẩn NL: ≥ mức tố trước và ≥ `2b` — phải sửa thanh trượt client (người chơi thấy khác ⇒ duyệt riêng); không sửa thì nấc thấp bị từ chối |
| Q3 | Mua chip | **(A)** `mMBI` 40 × `b` (20 BB), `MMBI` 200 × `b` (100 BB). (B) như Liêng 10 × / 100 × (5–50 BB — ngắn cho Hold'em) |
| Q4 | Phế | **2 %** từng nồi trên phần lấy từ người khác, như Liêng |
| Q5 | Bàn, mức, thời gian | bàn 5 và 9 ghế; 15 mức 100 … 10 tr (`b` = mù nhỏ); `754` 15 s; `tfeg` 7 s (probe P6 xác nhận) |
| Q6 | So bài, chip lẻ | lật mọi ghế còn bài; thắng vì người khác úp thì không lật; chip lẻ cho người hoà đầu tiên sau người chia |
| Q7 | Chạy bài khi mọi người tất tay | mỗi vòng còn lại một `753` không `tP`, cách ~1,5 s, rồi `752` (P8 xác nhận); dự phòng: một `752` đủ 5 lá |
| Q8 | Can thiệp bản đầu | **Có** `ISteerableDeal`: bias theo nhãn chính xác (5 lá chung rút lúc chia), set bài mạnh / yếu nhất, đích danh "tứ quý", "thùng phá sảnh" |
| Q9 | Câu từ chối | 6 câu ở `HOP-DONG-POKER.md` §11 |

**Câu hỏi mới (soát B7) — ĐÃ CHỐT 2026-10-29:**

| # | Câu hỏi | Lựa chọn |
|---|---|---|
| Q10 | Nhiều lần tất tay nhỏ **cộng lại** đủ một lần tố (≥ `b`) có mở lại quyền tố cho người đã hành động không? Ví dụ mức 100: A cược 100, B theo, C tất tay lên 150 (+50), D tất tay lên 210 (+60) — tới lượt A lại, A phải theo thêm 110. | **(A) Không** — đúng câu chữ R10 đã duyệt, mã hiện tại: A chỉ Theo hoặc Úp. **(B) Có** — luật TDA mà R10 dẫn: người đã hành động được tố lại khi mức bàn đã tăng ≥ một lần tố đầy kể từ lúc họ hành động (A được Tố). Không đổi đồng nào ở cả hai; (B) sửa `Round.RaiseRangeOf` + test luật + bản đọc JS + corpus. Client không biết quy tắc này: ở (A) nó vẫn hiện nút TỐ và server trả "Mức tố không hợp lệ." **Chốt: theo client** (rộng hơn cả B: không còn quy tắc nào khép quyền tố — R10). |

## 9. Thuật ngữ đề xuất (thêm vào bảng `CLAUDE.md` cùng commit mã đầu tiên)

| Tiếng Việt | Trong mã | | Tiếng Việt | Trong mã |
|---|---|---|---|---|
| Poker (gid 6; họ game, một bản) | `Poker` (`Games.Poker`) | | người chia (nút) | `Button` |
| mù nhỏ / mù lớn | `SmallBlind` / `BigBlind` (`Blinds`) | | quyền của mù lớn trước flop | `BigBlindOption` |
| lá chung | `Board` | | vòng: trước flop / flop / turn / river | `Street` (`Preflop` / `Flop` / `Turn` / `River`) |
| người hành động đầu vòng | `FirstToAct` | | mở lại quyền tố | `Reopen` |
| chạy bài (lật nốt lá chung, không ai cược được) | `RunOut` | | chia nồi / chip lẻ | `SplitPot` / `OddChip` |
| giá trị bài so được / loại bài Poker | `HandValue` / `HandCategory` | | 5 lá tạo bài / lá phụ | `BestFive` / `Kicker` |
| mậu thầu / đôi / thú / xám / sảnh / thùng / cù lũ / tứ quý / thùng phá sảnh / TPS Thượng | `HighCard` / `Pair` / `TwoPair` / `Triple` / `Straight` / `Flush` / `FullHouse` / `FourOfAKind` / `StraightFlush` / `RoyalFlush` | | người lấy nồi (`wns`) | `Pot.Winners` |

## 10. Rủi ro

- Máy cược Hold'em (tố ít nhất, mở lại quyền tố, BB option, tất tay ngắn) nhiều ca biên ⇒ ca viết tay B1(d) + bất biến 100.000 ván.
- Đồng hồ phụ thuộc hoạt cảnh của client (chia: theo số ghế) ⇒ đo bằng probe trước khi chốt; biên +1 s như Liêng.
- `202` người xem giữa ván thiếu lá chung (F2) — tự lành ở `753` / `752`.
- Bộ chấm 7 lá viết mới, không có bản cũ để so ⇒ ba đối chứng độc lập (số tổ hợp, JS, nhãn client).
