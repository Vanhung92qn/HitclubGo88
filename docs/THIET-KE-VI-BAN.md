# Thiết kế ví bàn — mô hình tiền thứ hai của khung bàn bài (mua chip vào bàn)

Ngày: 2026-10-26 · Trạng thái: 🟢 HIỆN HÀNH — **ĐÃ DUYỆT 2026-10-26** (lead/chủ dự án, mọi câu §11): đường tiền "mua chip vào bàn"
của khung bàn bài — món 4 của gói khung, ra cùng tag `p6-framework-2`. Game đầu tiên dùng: **Liêng** (gid 5); sau này Poker (6),
Xì Tố (7). Đang viết mã.

**Mục lục.** 1 Đã chốt · 2 Mô hình · 3 Năm thao tác tiền · 4 Vì sao đúng · 5 Khởi động lại, quét, ván còn ngờ · 6 Lược đồ `V050`
· 7 Mối nối · 8 Phần không chạm tiền Liêng cần · 9 Đối soát · 10 Kiểm và đột biến · 11 Câu hỏi cho chủ dự án · 12 Thứ tự làm.

Nguồn: đề xuất của làn Liêng (`THIET-KE-LIENG.md` §5, §7 — nhánh `game/lieng`), hợp đồng dây `HOP-DONG-LIENG.md`, khung P6
(`THIET-KE-P6.md` §5.1 hàng "Liêng, Poker, Xì Tố"), mã đường tiền hiện có (`CardTableStore.Money.cs`, `V013_card_tables.sql`).

---

## 1. Đã chốt (chủ dự án / lead, 2026-10-26)

| # | Chốt |
|---|---|
| C1 | Phương án A: chip là **tiền thật trong ví bàn** `player_table_stack` (loại tài khoản 3 — đã có từ P1, không âm, mỗi người một ví cho mọi bàn: `V002_ledger_foundation.sql:102, 150`). |
| C2 | `rM` = **ví chính + chip trên bàn** của người đó. |
| C3 | Hết đếm ngược đủ người ⇒ tự chia (đã làm ở món 3). |
| C4 | Nạp làm chip vượt mức mua tối đa (`MMBI`) ⇒ **TỪ CHỐI cả lệnh**, không cắt ngầm. |
| C5 | Thời gian: kết quả `tfeg` 7 s · popup đặt phòng `315.tfb` 15 s · đếm ngược `708.T` 15 s. Mua chip `mMBI` = 10 × cược, `MMBI` = 100 × cược. |

## 2. Mô hình

- Chip vào ví bàn khi **mua** (T1), nằm đó qua nhiều ván, về ví chính khi **ghế kết thúc** (T4). Một người chỉ ngồi một ghế trên
  mọi bàn (`uq_card_seat_player`, `V013:214`) ⇒ một ví bàn là đủ, và tại một thời điểm ví bàn thuộc **một** mô hình.
- **Trong ván không có bút toán nào**: tiền sàn và cược của Liêng nằm trong RAM của actor bàn (luật `Games.Lieng`), trần mỗi ghế =
  chip lúc chia. Kết ván là **một** giao dịch giữa các ví bàn (+ phế).
- Ba bất biến:
  - **B1** Ví bàn > 0 ⇔ (một ghế mở ở bàn mua-chip và đó là chip của lần ngồi ấy) **hoặc** (tiền giữ của ván sống/cách ly kiểu
    Tiến Lên — như hôm nay) **hoặc** (tạm thời: chip của lần ngồi vừa kết thúc mà một ván sống/cách ly còn giữ).
  - **B2** Khi người chơi có trong một ván `status` 1 hoặc 4, **không giao dịch nào** chạm ví bàn của họ ngoài T3 của chính ván đó
    (T1, T4 bị từ chối **dưới khoá**).
  - **B3** Lúc kết ván, ví bàn của mỗi ghế được chia **bằng đúng** chip lúc chia (kiểm dưới khoá) — rồi cộng ròng.

## 3. Năm thao tác tiền

Mỗi dòng là **một giao dịch DB**. Khoá dòng tài khoản theo id tăng dần (`ledger.lock_accounts`, `V002:323-336`). Mọi trả lời ra
client chỉ gửi **sau `COMMIT`** và mang số **đọc trong** giao dịch (quy tắc 12, 19).

| | Khi | Tiền | Khoá chống trùng | Điều kiện — đọc trong giao dịch, dưới khoá |
|---|---|---|---|---|
| **T1 Mua / nạp chip** | `699 {m}` (vào bàn, sau ván, nút nạp) — actor gửi trong lượt của nó | ví chính → ví bàn: `m` | `tx:card-buyin:{seatRowId}:{n}` — `n` = số lần mua của **dòng ghế trong DB**, tăng bằng `UPDATE … SET buy_ins = n+1 WHERE … AND buy_ins = n` cùng giao dịch | dòng ghế mở, đúng người, bàn mở, host không bị rào; **không ván `status` 1/4 nào có người này**; `m ≥ 1`; chip 0 ⇒ `m ≥ mMBI`; chip sau ≤ `MMBI` (vượt ⇒ từ chối, C4); ví chính ≥ `m` |
| **T2 Chia** (không tiền) | bàn chia | — | mã ván, qua `card_hold_answer` như lần giữ hôm nay (lời từ chối được nhớ theo khoá) | khoá **ví bàn** các ghế; chip ≥ mức cược (tiền sàn) — thiếu ⇒ ghế bị từ chối như `CannotCover`; công tắc game, bàn mở, rào slot, ghế mở, login sống (như `HoldCheckSql`, `CardTableStore.Money.cs:282-308`); ghi `card_round` (mô hình 2) + `card_round_seat.hold` = **chip lúc chia** từng ghế. `COMMIT` trước khi có lá |
| **T3 Kết ván** | ván xong | giữa các ví bàn: ± ròng từng ghế; phế → tài khoản phế chờ gom (như hôm nay) | `tx:card-settle:{roundId}` | `UPDATE card_round SET status = 2 … WHERE id = … AND status = 1` dưới rào ⇒ đúng 1 dòng; phanh: **ví bàn = chip lúc chia** (B3); ròng ≥ −chip lúc chia; Σ ròng + phế = 0; 0 ≤ phế ≤ ⌊gốc × tỉ lệ / 10.000⌋; gốc ≤ Σ chip − chip nhỏ nhất. Dòng kết quả từng ghế + biên bản ván cùng giao dịch. `702` mang `m` = chip sau, `rM` = ví chính (đọc trong giao dịch) + chip sau |
| **Huỷ ván** | host chết, sự cố, nâng cấp, chưa kịp chia | **không tiền** (chip vẫn nằm nguyên ở ví bàn) | — | `UPDATE … SET status = 3 WHERE id = … AND status = 1` ⇒ loại trừ T3 bằng cấu trúc |
| **T4 Trả chip** | ghế kết thúc: rời lúc chờ, bị mời ra, bàn đóng, host nghỉ, quét | ví bàn → ví chính: **toàn bộ** số dư đọc dưới khoá | `tx:card-cashout:{seatRowId}` | kết thúc dòng ghế trong **cùng** giao dịch; **không ván `status` 1/4 nào có người này** — có ⇒ chỉ kết thúc dòng, chip chờ ván được gỡ rồi bộ quét trả (§5); số dư 0 ⇒ không giao dịch tiền |

- T4 chạy ở **mọi** đường kết thúc dòng ghế của bàn mua-chip — `EndSeatAsync` của kho làm nó trong cùng giao dịch, nên bộ ghi sổ ghế
  (`RegistryWriter.cs:228`), phép "nhìn" dòng rác (`:269`) và đường vào bàn (`TableRooms.cs:187`) không phải đổi gì; chúng đã gửi lại
  tới khi `Done`, và khoá theo dòng ghế làm lần gửi lại vô hại.
- `699` giữa ván từ ghế **đã có chip** (client tự gửi khi nhận `202 gS 4` không `re` — probe L7): trả `699 {uid, m}` với chip **không
  đổi**, không toast. Ghế chip 0 (vào giữa ván, không được chia) mua được — nó không ở trong ván nào (§11 Q-C).

## 4. Vì sao đúng — các cuộc đua

- **T1 đua T2** (nạp đúng lúc chia): cả hai khoá dòng ví bàn. T1 trước ⇒ T2 đọc số dư mới (chip lúc chia gồm phần nạp). T2 trước ⇒
  T1 thấy ván `status` 1 có người này ⇒ từ chối, chưa ghi gì. Không có trạng thái giữa.
- **T4 đua T3** (rời đúng lúc kết ván): T4 chỉ trả khi không ván 1/4 nào có người này; T3 cần `status` 1. T3 "không rõ kết cục" ⇒ ván
  vẫn 1 (hoặc đã 2) ⇒ T4 chờ tới khi bộ gỡ ván còn ngờ quyết — nếu không, một lần gửi lại T3 cùng khoá sẽ thấy ví bàn thiếu.
- **T3 đua huỷ**: `AND status = 1` cùng giao dịch ⇒ đúng một bên thắng (như P6).
- **Host chết giữa ván**: không đồng nào đã đi ⇒ huỷ không hoàn gì; chip nằm nguyên. Lần khởi động sau quét và trả chip **trước khi
  mở cổng** (§5) — bài học hệ cũ "quét chip kẹt lúc khởi động; cuối cùng **so sánh**" (`THIET-KE-P6.md` §3.1).
- **Bấm `699` hai lần** = hai lần mua (`n`, `n+1`). Gửi lại cùng `n` ⇒ `AlreadyApplied`; cùng `n` khác số tiền ⇒
  `IdempotencyConflict` (ném to). Bộ đếm nằm trong **DB** và khoá chứa id dòng ghế (mỗi lần ngồi một dòng mới) ⇒ khởi động lại không
  thể tạo lại một khoá cũ (bài học hệ cũ: khoá chứa bộ đếm RAM về 1 sau khởi động).
- **T4 gửi lại muộn**: lần đầu chưa `COMMIT` ⇒ ví bàn còn tiền ⇒ người chơi không vào được bàn nào (cổng vào bàn từ chối ví bàn ≠ 0
  khi không có ghế — `TableRooms.cs:194-199`) ⇒ không thể có chip của lần ngồi khác bị trả nhầm; T4 còn kiểm "không ghế mở nào".

## 5. Khởi động lại, quét, ván còn ngờ

- **Quét epoch cũ** (`SweepEarlierEpochsAsync`, `CardTableStore.Slots.cs:45-146`): đóng bàn → huỷ ván sống (mô hình 2: không tiền) →
  kết thúc ghế → **thêm bước: T4 cho mọi ghế mua-chip vừa kết thúc** → đếm. Slot chỉ được đánh dấu đã quét khi **0 ván sống VÀ 0 ví
  bàn mắc kẹt** của các bàn đó (đếm bằng DB, không giả định).
- **Ván còn ngờ** (`SweepRoundsInDoubtAsync`, bộ chạy 15 s một lần): như hôm nay — huỷ sau hạn hoặc thấy đã quyết toán. Mô hình 2 huỷ
  không tiền.
- **Bộ trả chip mắc kẹt** (cùng nhịp 15 s): người có ví bàn > 0, không ghế mở, không ván 1/4 nào có họ, và **dòng ghế cuối cùng ở bàn
  mua-chip** ⇒ T4 theo khoá của dòng ghế đó. Ví bàn mắc kẹt của mô hình Tiến Lên **không** bị đụng (vẫn là lỗi để người vận hành xem).

## 6. Lược đồ `V050` (một migration, chạy được khi hệ đang sống)

- `game.card_round.money_model smallint NOT NULL DEFAULT 1 CHECK (money_model IN (1, 2))` — 1 giữ-theo-ván, 2 ví bàn. Mô hình 2:
  `card_round_seat.hold` = chip lúc chia **từng ghế**; `card_round.hold` = chip lúc chia lớn nhất (để `ck_card_round_money` và
  `ck_card_round_hold` vẫn đúng); trigger GAM14 nới cho mô hình 2: mỗi ghế `stake ≤ hold ≤ round.hold`, có ghế bằng `round.hold`.
- `game.card_seat.buy_ins integer NOT NULL DEFAULT 0 CHECK (buy_ins >= 0)`; trigger GAM15 cho thêm đúng một thay đổi: `buy_ins` tăng 1
  khi dòng còn mở. Quyền `UPDATE (buy_ins)` cho `platform_app`.
- `ledger.transaction_kind`: `24 table_buy_in`, `25 table_cash_out`. Tham chiếu mới (C#): `TableStackRound = 9` (kết ván mô hình 2 —
  **tách khỏi** tham chiếu 3 để nén sổ cái `V024`, đối soát ván bài và lịch sử chơi của mô hình 1 không gặp dạng giao dịch lạ),
  `CardSeat = 10` (mua / trả chip của một lần ngồi).
- `game.card_game`: dòng của game mua-chip do migration của game (Liêng: `V060`) ghi, `money_model = 2`.
- Đăng ký `V050` vào cả bốn danh sách của `LiveMigrationTests` (main có `V090`–`V092` của Xóc Đĩa — giữ cả hai).

## 7. Mối nối (sửa đổi 4 — đóng băng lại cùng commit với bản liệt kê)

**Khung ↔ game** (`TableGame.cs`):
- `TableRules.Money`: `HoldPerRound` | `BuyIn(LeastStakes, MostStakes)` (Liêng 10, 100). Game mua-chip không dùng `HoldFor`.
- `DealtSeat` mang **chip mang vào ván** (mô hình 1: tiền giữ) ⇒ game đặt trần cược; khung kiểm `ròng ≥ −chip` và
  `gốc ≤ Σ chip − chip nhỏ nhất`.
- `SeatPayout` thêm chip sau ván; dòng ghế của `202`/`200` thêm chip và ví chính (game dựng `m`, `rM`, `As`, `mMBI`, `MMBI` qua móc
  `Snapshot` đã có).

**Khung ↔ kho** (`TableStoreContract.cs`): `BuyInAsync` mới (T1, `MoneyOutcome` sáu ca như mọi giao dịch tiền); T2 dùng lại cơ chế
mã ván của `HoldAsync`; lời hợp đồng của `EndSeatAsync` thêm T4; `SettleAsync`/`VoidAsync`/quét rẽ nhánh theo `money_model`.

## 8. Phần KHÔNG chạm tiền mà Liêng cần từ khung (đề xuất làm cùng món 4)

| # | Việc | Nguồn |
|---|---|---|
| K1 | `699` là lệnh của khung ở bàn mua-chip: T1 trong lượt actor; `699 {uid, m}` cho cả bàn sau `COMMIT`; lời từ chối cho người gửi; ca Q7 | `HOP-DONG-LIENG.md` §6 |
| K2 | Ai được chia: sẵn sàng, còn người đứng sau, **chip ≥ mức cược** | §7.1 |
| K3 | Ghế chip < mức cược ở bàn chờ: giữ chỗ **30 s** cho popup nạp (client tự mở), rồi mời ra + T4 | `THIET-KE-LIENG.md` §3 M4 |
| K4 | Sảnh: `300` **một dòng một bàn thật** (`rid` = id bàn, `mMBI`/`MMBI`); `315` đặt phòng (giữ chỗ — `Reservation` đã có) / `316` huỷ; `307`/`308`/`313` trả `ri` có `MMBI`/`mMBI` | `HOP-DONG-LIENG.md` §2 |
| K5 | Rời giữa ván: client **không gửi** `[4]` giữa ván (cờ "rời sau ván" nằm ở client, BBG:1307-1309) ⇒ khung không đổi | §3.2 |

## 9. Đối soát (thay luật "ví bàn ≠ 0 ⇒ có ván sống" cho mô hình 2)

| # | Bất biến | Kêu khi |
|---|---|---|
| R1 | Mỗi ví bàn > 0 được giải thích bởi B1 | không giải thích được quá 2 phút sau khi dòng ghế kết thúc ⇒ Error "ví bàn mắc kẹt" |
| R2 | Mỗi ván mô hình 2 đã quyết toán: Σ ròng + phế = 0; ròng ≥ −chip lúc chia; bút toán T3 = ròng từng ví bàn + phế; `balance_after` = chip lúc chia + ròng | lệch một đồng |
| R3 | Mỗi lần ngồi đã kết thúc (không còn ván giữ): Σ mua + Σ ròng các ván = số đã trả (T4) — **không đồng nào bốc hơi** | lệch một đồng |
| R4 | `TableStackMatchesLiveHold` hôm nay (ví bàn = Σ tiền giữ ván sống) chỉ áp cho người **không** có ghế/ván mô hình 2 | — |

## 10. Kiểm (PostgreSQL thật, `C:\pg-test`) và đột biến

| Kiểm | Đột biến phải làm đỏ |
|---|---|
| 1.000 lệnh T1 cùng khoá song song ⇒ đúng 1 giao dịch (`COUNT(*)`) | bỏ `UNIQUE` khoá / bỏ điều kiện `buy_ins = n` |
| T1 khi ghế đang trong ván ⇒ từ chối, 0 dòng mới | bỏ "không ván 1/4" của T1 |
| T1 đua T2 1.000 lần ⇒ chip lúc chia luôn = số dư thật lúc chia | T2 đọc số dư ngoài khoá |
| T3 đua huỷ 1.000 ván ⇒ mỗi ván đúng một kết cục | bỏ `AND status = 1` |
| T3 nửa chừng chết ⇒ không bút toán nào | **tách quyết toán thành 2 giao dịch** |
| T3 với ròng < −chip lúc chia ⇒ phanh từ chối | bỏ phanh |
| T4 khi ván còn ngờ ⇒ chỉ kết thúc dòng, chip giữ nguyên; gỡ xong mới trả | bỏ "không ván 1/4" của T4 |
| `kill -9` giữa ván ⇒ khởi động lại: ván huỷ, chip nguyên; sau quét: ví bàn = 0, ví chính đủ, R1–R3 xanh | **bỏ bước T4 của bộ quét** |
| Đối soát R1/R3 kêu khi cố ý bỏ T4 một ghế | — |

Soát đối kháng đường tiền 1–2 vòng sau khi xanh (`CLAUDE.md` §3.3), soi lại cả bản vá.

## 11. Câu hỏi đã chốt (lead / chủ dự án, 2026-10-26)

| # | Câu hỏi | Chốt |
|---|---|---|
| Q-A | Đường tiền §2–§6 (năm thao tác, khoá, điều kiện; trong ván không bút toán; kết ván mô hình 2 dưới tham chiếu mới) | **DUYỆT.** Khi code giữ đúng §3: RÀNG BUỘC số dư ví bàn ≥ 0 (`CHECK`); không ghế nào dưới −chip lúc chia; T3 là MỘT giao dịch sổ kép tổng 0, phế vào tài khoản có tên; huỷ = không di chuyển tiền; T1/T4 bị từ chối dưới khoá khi ván sống / còn ngờ |
| Q-B | Mức nạp: lần mua đầu (chip 0) ≥ `mMBI` (như thanh trượt client); các lần nạp sau ≥ 1, tổng ≤ `MMBI` | đồng ý |
| Q-C | `699` giữa ván từ ghế đã có chip: bỏ qua im lặng, trả lại số chip hiện tại | đồng ý |
| Q-D | Ghế không đủ chip cho ván kế: giữ chỗ 30 s rồi mời ra với câu **"Bạn đã rời bàn vì không đủ chip cho ván tiếp theo."** | duyệt câu chữ |
| Q-E | Câu khi ván Liêng bị huỷ (không đồng nào đã đi): **"Ván vừa rồi đã bị huỷ do sự cố máy chủ. Chip của bạn được giữ nguyên."** | duyệt câu chữ |
| Q-F | Lịch sử chơi (popup hồ sơ) cho ván Liêng và nén sổ cái (P7b) ván mô hình 2 | làm **sau** gói này |
| Q-G | Thời điểm tag | `p6-framework` gắn NGAY với món 1–3 + `300` (Phỏm, Sâm, Mậu Binh rebase); món 4 + §8 ⇒ `p6-framework-2` (chỉ Liêng chờ) |

## 12. Thứ tự làm

1. `V050` + kho: T2, T3, huỷ, T1, T4 + quét + bộ trả chip mắc kẹt → test PG + đột biến từng giao dịch (lead nêu đích danh: bỏ
   `CHECK` ví bàn ≥ 0, tách T3 thành hai giao dịch, bỏ bước quét trả chip, ròng < −chip lúc chia không bị chặn).
2. Mối nối sửa đổi 4 + actor (K1–K3) → test khung.
3. Sảnh K4 → test sảnh.
4. Đối soát R1–R4 → test có dữ liệu biết trước.
5. Soát đối kháng 1–2 vòng (`CLAUDE.md` §3.3) → `NHAT-KY` → tag `p6-framework-2` → báo làn Liêng.
