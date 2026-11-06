# Thiết kế — Chỉnh cầu Sicbo (gid 407): set kết quả, auto thua, trang admin
Ngày: 2026-11-06 · Trạng thái: 🟢 HIỆN HÀNH — chủ dự án **duyệt theo đề xuất** Q1–Q5 (2026-11-06); bước 1–3 đã làm, kiểm bằng client thật và trang admin thật (§8) (làn `game/sicbo-admin`, worktree `H:\game-sicbo-admin`; chưa gộp, chưa deploy).
Hợp đồng (API admin, điều client thấy): `HOP-DONG-SICBO-ADMIN.md`.

> Can thiệp kết quả là mục tiêu hợp lệ của sandbox — `TINH-NANG-CHO-PHEP.md`; móng chung: `THIET-KE-ADMIN-CAN-THIEP.md`. Tệp này chỉ
> bàn kỹ thuật. Sicbo gốc: `THIET-KE-SICBO.md` (dòng 21 và 433 đã để chỗ cho đúng việc này).

## Mục lục
1. Mục tiêu, phạm vi, không làm
2. Sự thật nền (đọc từ mã)
3. Thiết kế
   3.1 Lược đồ (V300) · 3.2 Luật thuần · 3.3 Lần khoá · 3.4 Kể và REST · 3.5 Hàm admin (V300, V301) · 3.6 Admin C# + endpoint · 3.7 Trang · 3.8 Đối soát
4. An toàn đường tiền
5. Plan từng bước (verify + đột biến)
6. Câu hỏi cho chủ dự án (kèm đề xuất) — đã duyệt theo đề xuất
7. Tệp dùng chung sẽ chạm · migration và dấu
8. Đã làm: khác thiết kế ở đâu, kiểm thế nào
9. Hướng dẫn chủ dự án thử (chơi như người thật)

---

## 1. Mục tiêu, phạm vi, không làm

**Làm** (thứ tự: set kết quả → auto thua → bảng và giao diện):
1. **Set kết quả một ván**: 3 xúc xắc (có thứ tự, như client vẽ) + thưởng Thiềm Thừ tuỳ chọn (cửa × 2/5/10/88). Áp **một lần**, ở lần khoá của ván
   nó gắn vào, huỷ được, audit.
2. **Auto thua**: thanh % 0–100 (`game.result_control`, có sẵn), 407 vào trang "Auto thua". Trúng ⇒ bộ xúc xắc có `HouseNet` lớn nhất trên
   216 bộ, chỉ trên tiền thật.
3. **Trang "Chỉnh cầu → Sicbo"** kiểu hệ thống (như Trên Dưới, Rồng Hổ, Keno, Xèng): ván đang chạy, 52 cửa, người chơi thật, xem trước, "Nhà lời
   nhất", lịch sử, lãi lỗ ngày/tuần/tháng.

**Không làm / không đổi:** cách rút lúc mở và MD5 công bố; dây cc30 (không ô mới); bàn ảo; hũ (Sicbo không có hũ — `HOP-DONG-SICBO.md` §10,
nên KHÔNG chạm `HistoryWords.JackpotGate`); tiền mới (không `AccountKind`, không `LedgerReferenceKind`); các hàm nén P7b (bảng mới không có
dòng sổ, không khoá ngoại tới ván). **Không có cần gạt nào bật ⇒ Sicbo chạy y như hôm nay** (RNG lúc mở, MD5 khớp) — chứng minh bằng test (§5).

## 2. Sự thật nền (đọc từ mã, 2026-11-06, `origin/main` `f53b06f`)

| # | Sự thật | Nguồn |
|---|---|---|
| F1 | Kết quả (xúc xắc, thưởng, khoá) rút lúc **MỞ**, MD5 lưu cùng dòng | `SicboDriver.cs:603-619` (rút ở `:605`); `SicboRoundStore.cs:171-243` |
| F2 | CHECK: `md5 = md5(die1-die2-die3 \| key)`; thưởng ∈ Đôi 5–10 / Cặp 18–32 / Tổng 39–52, × {2,5,10,88} | `V014_sicbo.sql:69-73`, `:77-78` |
| F3 | Trigger cấm đổi kết quả và lịch của ván sau khi mở; `platform_app` chỉ được `UPDATE (status, closed_at, settled_at, voided_at)` | `V014_sicbo.sql:86-118`, `:293` |
| F4 | Khoá = một `UPDATE` có điều kiện, không đọc gì | `SicboRoundStore.cs:251-264` |
| F5 | Quyết toán tính tiền từ xúc xắc + thưởng **đã lưu** + cược đã đóng băng, một giao dịch | `SicboRoundStore.cs:317-486` |
| F6 | `md5` gửi đi (bàn, REST) là **tính lại** (`RoundDraw.Md5`), không đọc cột; dòng ván không đọc cột `md5` | `RoundDraw.cs:33`; `SicboNarration.cs:28`; `SicboRest.cs:266`, `:298`; `SicboRoundStore.cs:1084-1120` |
| F7 | Người kể đọc ván mỗi bước; giữ pha 2 khi ván còn `Open` dù quá giờ lộ; chỉ gửi `pse` khi ván đã `Closed`/`Settled` | `SicboNarrator.cs:175`; `SicboNarration.cs:25`, `:67-88` |
| F8 | Pha 3: 10 s, 22 s khi có thưởng (mốc tính lúc mở). Pha 2 khai `closes + 8 s` | `RoundSchedule.cs` (`Measured`, `TimesFrom`, `PhaseAt`) |
| F9 | Client giữ MD5 đầu tiên của ván, chỉ hiện + cho chép khoá, không tự kiểm | `GameWriter3979.ts:73`, `:241`, `:421`; `MD53979.ts:96-139`; `BTMD5.ts:140-166` |
| F10 | Bàn ảo không ghi DB: mọi dòng `sicbo_bet` là tiền thật | `THIET-KE-SICBO.md` §4.12 |
| F11 | Mẫu đã chạy trên prod cho đúng bài toán này: **Baccarat Kim Tài** (cc30, MD5 rút lúc mở, lái lúc khoá, cột `steered`, savepoint) | `BaccaratRoundStore.cs:248-415`; `V150_baccarat.sql:62-93`, `:123-131` |
| F12 | Cần gạt gắn ván đang nhận cược (hàm ghi của `result_setter`) | `V104_rongho_running_round.sql:97-143` |
| F13 | Nén P7b xoá dòng `game.sicbo_round` ⇒ bảng mới không được có khoá ngoại tới ván | `V251_xeng_compaction.sql:929` |

## 3. Thiết kế

### 3.1 Lược đồ — V300 `sicbo_steering` (dấu EF `20261106130000_SicboSteering`)

**`game.sicbo_round` thêm cột** (mặc định cho mọi dòng cũ: không bị chỉnh):
- `steered boolean NOT NULL DEFAULT false` — lần khoá đã đặt kết quả khác kết quả rút lúc mở.
- `drawn_die1..3 smallint`, `drawn_bonus_gate smallint`, `drawn_bonus_multiplier smallint` — kết quả RNG lúc mở của ván bị chỉnh (chỉ ván
  `steered`). Giữ để audit ("rút ra 2-3-5, chỉnh thành 6-6-6") và để **MD5 công bố vẫn kiểm được**.

**Ràng buộc** (thay CHECK cũ; `NOT VALID` rồi `VALIDATE` để không khoá lâu):
- `ck_sicbo_round_commitment`: `md5 = md5(coalesce(drawn_die1, die1) - coalesce(drawn_die2, die2) - coalesce(drawn_die3, die3) | result_key)`
  ⇒ MD5 công bố **luôn** mở được bằng kết quả rút lúc mở — ván RNG như cũ, ván bị chỉnh bằng `drawn_*`.
- `ck_sicbo_round_drawn`: `steered = (drawn_die1 IS NOT NULL)`, ba `drawn_die` cùng có / cùng vắng, 1..6; `drawn_bonus` theo đúng luật của
  `ck_sicbo_round_bonus`.
- `ck_sicbo_round_steered`: `NOT steered OR status IN (2, 3)` (chỉ ván đã khoá mới có thể bị chỉnh).

**Trigger `game.sicbo_round_assert_transition`** (chỉ của Sicbo, chỉ V014 định nghĩa — đã grep): giữ mọi điều cũ; nhóm "kết quả + đuôi lịch"
(`die1..3`, `bonus_*`, `settles_at`, `ends_at`, `steered`, `drawn_*`) **chỉ được đổi ở lần khoá 1 → 2 với `NEW.steered`**, khi `OLD.steered`
còn false, và `drawn_*` phải đúng bằng `OLD.die*`/`OLD.bonus_*` (không ghi bừa "kết quả rút"). Nhóm còn lại (`gn`, `min_stake`, `opens_at`,
`betting_at`, `closes_at`, `reveals_at`, `result_key`, `md5`) bất biến như cũ. Không bao giờ bỏ dấu `steered`. Chỉ khẳng định, không quyết gì.

**Quyền:** `platform_app` thêm `UPDATE (die1, die2, die3, bonus_gate, bonus_multiplier, settles_at, ends_at, steered, drawn_die1, drawn_die2,
drawn_die3, drawn_bonus_gate, drawn_bonus_multiplier)` — trigger là chốt.

**`game.sicbo_result_override`** (một lệnh set kết quả; khuôn `xeng_result_override` + `round_id` của Rồng Hổ V104):
`id` identity PK · `game_id` · `round_id bigint NOT NULL` (ván nó gắn; **không** khoá ngoại — F13) · `die1..3` · `bonus_gate`, `bonus_multiplier`
(cùng có / cùng vắng, luật như `ck_sicbo_round_bonus`) · `status` 1 chờ / 2 đã áp / 3 huỷ · `created_by` (`^(admin|worker):…`) · `note`
(≤ 500) · `created_at` · `applied_round_id`, `applied_at` (có ⇔ status 2, `applied_round_id = round_id`) · `reason` (chỉ status 3).
Mỗi game tối đa một lệnh chờ (chỉ mục duy nhất từng phần). Trigger: chỉ 1 → 2 hoặc 1 → 3. "Thưởng nằm trên cửa thắng của bộ này" **không**
viết lại bằng SQL (một bản luật — C#): admin kiểm trước khi ghi, lần khoá kiểm lại (§3.3).
Quyền: `backoffice_app` `SELECT` + `UPDATE (status, reason)` (huỷ); `platform_app` `SELECT` + `UPDATE (status, applied_round_id, applied_at,
reason)`; `result_setter` qua hàm ghi (§3.5).

Live-safe: thêm cột có mặc định hằng = chỉ sửa danh mục; CHECK `NOT VALID` + `VALIDATE` (khoá `SHARE UPDATE EXCLUSIVE`); thay hàm trigger;
bảng mới; quyền. `ALTER TABLE` vẫn xin `ACCESS EXCLUSIVE` trong chốc lát — bộ migrate nhường khi chờ quá `LiveMigration.LockTimeout` rồi thử
lại (`LiveMigrationTests`). `game.sicbo_round` nhỏ (ván cũ bị nén xoá).

### 3.2 Luật thuần — thêm vào `Games.Sicbo` (không I/O, RNG tiêm vào)

- **`AutoLose`**: `Strikes(percent, roll)` (như mọi game); `Worst(bets, IRandomSource) → Dice`: duyệt **216 bộ có thứ tự**, `HouseNet`
  không thưởng (`RoundRules.Settle`), lấy tập lớn nhất, chọn đều một bộ bằng nguồn mật mã ⇒ thứ tự xúc xắc cũng tự nhiên (Bầu Cua chỉ duyệt 56
  bộ đã sắp, nên bộ ép luôn tăng dần).
- **`ResultOrder`** (lệnh set): `Of(dice, bonus?)` ném lỗi khi thưởng không nằm trên một cửa thắng của `dice`, không thuộc họ được thưởng
  (`BonusOdds.Approved.EligibleKinds`: Đôi, Cặp số, Tổng), hay hệ số ngoài {2,5,10,88}.
- **`CloseLevers.Decide(drawn, order?, autoLose, bets, random) → CloseDecision(Lever, Dice, Bonus?, Steered)`** — thứ tự §3.3 của móng:
  1. có lệnh set ⇒ đặt đúng xúc xắc + thưởng của lệnh; `Steered` = khác kết quả đã rút (trùng hẳn ⇒ không đánh dấu, MD5 vẫn mở);
  2. không lệnh, auto thua trúng, **có cược** ⇒ `best` = max `HouseNet` không thưởng. Kết quả đã rút (kể cả thưởng) đã đạt `best` ⇒ **giữ**
     (không chỉnh). Xúc xắc đã rút đạt `best` nhưng thưởng làm nhà cái trả thêm ⇒ giữ xúc xắc, **bỏ thưởng** (chỉnh; MD5 vẫn mở vì MD5 chỉ
     cam kết xúc xắc). Còn lại ⇒ `Worst`, không thưởng (Q3);
  3. còn lại ⇒ kết quả đã rút.
- **`Preview.Of(stakesByGate, dice, bonus?)`** = `RoundRules.Settle` trên một cược tổng mỗi cửa. Đúng tới từng xu vì tiền trả của một cược là
  tuyến tính theo tiền cược (số nguyên, không chia) — test ghim: gộp theo cửa = từng cược, 10.000 bộ cược ngẫu nhiên.

### 3.3 Lần khoá — `SicboRoundStore.CloseAsync(lease, roundId, schedule)` (khuôn Baccarat, F11)

- **Đăng ký mở, hoặc không có cấu hình (test cũ)** ⇒ khoá như hôm nay: một `UPDATE` có điều kiện, không cần gạt (cổng lab, móng §5).
- **Đăng ký đóng (prod hiện nay):** một giao dịch:
  1. `SELECT … FOR UPDATE` dòng ván với đúng điều kiện của khoá cũ (mở, quá `closes_at`, giữ lease, có mặt lúc khoá) — chờ mọi lô cược đang bay
     (chúng giữ `FOR SHARE`), sau đó không lô nào vào được. Không khớp ⇒ trả "không khoá" như cũ.
  2. `SAVEPOINT levers`. Đọc **trong giao dịch**: lệnh chờ của game (`FOR UPDATE SKIP LOCKED`); lệnh gắn ván khác ⇒ huỷ, `reason` "ván #gn đã qua".
     Không có lệnh của ván này ⇒ đọc cược của ván; có cược ⇒ đọc `auto_lose_percent` (`coalesce(…, 0)`), cuộn 0–99 bằng nguồn mật mã.
     `CloseLevers.Decide`. Lỗi DB (`PostgresException`) hay lệnh không hợp luật (luật thuần ném) ⇒ `ROLLBACK TO SAVEPOINT`, khoá bằng kết quả đã
     rút, lệnh ở lại "chờ" và lần khoá sau huỷ nó — **phanh hỏng thì không ép** (rule 16).
  3. `UPDATE` khoá 1 → 2; nếu chỉnh: thêm `die1..3`, `bonus_*`, `steered = true`, `drawn_* = ` giá trị cũ, `settles_at = reveals_at + (thưởng ?
     22 s : 10 s)`, `ends_at = settles_at + 8 s` (từ `RoundSchedule` truyền vào). Phải chạm đúng 1 dòng.
  4. Lệnh đã áp ⇒ `status 2, applied_round_id, applied_at` (`WHERE status = 1`, phải 1 dòng). `COMMIT`.
- Trả `SicboClose(Closed, Steer?)` để người lái ghi log + số đo (`lever`, có chỉnh hay không). Không tiền nào đi ở đây; quyết toán **không đổi
  một dòng** (F5: đã trả theo kết quả đã lưu).
- Người lái: `CloseAsync` nhận thêm `_options.Schedule`; lỗi DB tạm (`DatabaseWork.IsTransient`) giữ mức Warning như hiện nay.

### 3.4 Kể và REST: MD5 là số đã công bố

- `SicboRoundRecord` thêm `Md5` (cột đã lưu) và `Steered`; câu `SELECT` của ván đọc thêm `md5`, `steered`.
- `SicboView.Md5` (`SicboNarration.cs:28`) và REST (`SicboRest.cs:266`, `:298` qua `SicboHistoryStore`) dùng **cột `md5`**. Ván RNG: giá trị
  trùng hệt hôm nay (CHECK). Ván bị chỉnh: MD5 không đổi giữa ván (dù người kể đọc ván trước hay sau khoá) — theo Q4.
- `pse`/`pfe`/`gbr`/bàn ảo/chat bot: không sửa — đã đọc ván mỗi bước (F7).

### 3.5 Hàm admin

- **Ghi — `game.admin_set_sicbo_result(gid, d1, d2, d3, bonus_gate, bonus_multiplier, by, note) → jsonb`** (V300; `SECURITY DEFINER`, chủ
  `result_setter` NOLOGIN, chỉ `backoffice_app` được chạy; khuôn V104): tìm ván `status = 1` của game còn nhận cược quá 1 s
  (`closes_at > clock_timestamp() + 1 s`) — không có ⇒ `{"refused":"closed"}`; huỷ lệnh chờ cũ (`reason` "Thay bằng lệnh mới."), chèn lệnh gắn
  ván đó ⇒ `{"id", "gn"}`. `result_setter` chỉ đọc `(id, gn, game_id, status, closes_at)` của `game.sicbo_round`.
- **Đọc — V301 `sicbo_admin_board` (dấu `20261106131000_SicboAdminBoard`)**, chủ `admin_board_reader`, chỉ `backoffice_app` chạy
  (`backoffice_app` vẫn không đọc thẳng bảng ván/cược — `BackofficeSchemaTests`):
  - `game.sicbo_admin_table(gid)`: ván mới nhất (xúc xắc/thưởng/`drawn` **chỉ khi `status` 2/3**), 52 cửa (tiền thật, số người), người chơi
    thật (`kind = 1`: username, nhãn, số dư chính + két, lãi lỗ đời `report.player_lifetime`, IP gần nhất, cược từng cửa, nhận về sau quyết
    toán — khuôn V252/V105), N ván đã quyết toán (Q5: đề xuất 60) với thu/trả/`steered`/lệnh đã áp, lệnh chờ, lệnh vừa bị huỷ, công tắc, %
    auto thua. 🔴 Không bao giờ `result_key` hay xúc xắc của ván chưa khoá.
  - `game.sicbo_admin_period(days, since, until)`: khuôn `trenduoi_admin_period` — ngày chưa cuộn đọc `sicbo_round_player` (+ đếm ván
    `steered`), ngày đã cuộn đọc `report.player_day` (`game_id = 407`; ván đã nén không còn cờ `steered` ⇒ `null`). Mốc ngày do C#
    (`BusinessCalendar`, rule 14).

### 3.6 Admin C# + endpoint

`Platform.Infrastructure/Backoffice/SicboResultAdmin.cs` (khuôn `XengResultAdmin` + `RongHoResultAdmin` + `KenoResultAdmin`):
`TableAsync` (gọi hàm đọc, rồi `Decorate`: tên cửa `HistoryWords.SicboGate`, tỷ lệ, 56 `combos` + `bestNet`, `houseNet` của ván đã khoá và
từng ván lịch sử — đều bằng `Preview.Of`), `PreviewAsync`, `BestAsync` (`AutoLose.Worst` trên cùng tiền), `SetAsync` (cổng lab →
`ResultOrder.Of` → hàm ghi → audit `sicbo.result.set` / `.refused`, một giao dịch), `ClearAsync` (`sicbo.result.clear`), `PeriodAsync`.
`AdminGameEndpoints.cs`: 6 đường của `HOP-DONG-SICBO-ADMIN.md` §3; `BackofficeServiceCollectionExtensions`: đăng ký.

### 3.7 Trang "Chỉnh cầu → Sicbo" (`Sicbo.tsx` + `sicbo.css`)

Giao diện hệ thống sáng/tối như Trên Dưới / Rồng Hổ V105 (chủ dự án đã chê nền kiểu game); ảnh client chỉ làm điểm nhấn (mặt xúc xắc).
Làm mới 2 s một lần. Bố cục (Q5):
- **Dải đầu:** ván `#gn`, pha + đồng hồ đếm (từ `now` của DB), tiền thật trên bàn, số người thật, công tắc, % auto thua (dẫn sang trang Auto thua),
  lệnh đang chờ (ván nào, bộ nào, ai đặt) + nút Huỷ.
- **Bàn 52 cửa** xếp như bàn client (Tài/Xỉu/Chẵn/Lẻ, Đôi, Bão + Bộ ba, Tổng 4–17, Cặp số, 1 mặt): mỗi ô tiền thật + số người; khi đang xem trước,
  tô cửa thắng và cửa thưởng.
- **Chọn kết quả:** 3 xúc xắc (bấm mặt), thưởng (Không / cửa thắng thuộc Đôi·Cặp·Tổng × 2/5/10/88), ô xem trước (tổng, Tài/Xỉu/Bão, số cửa
  thắng, trả / thu, **Nhà cái ±**), nút **"Nhà lời nhất"**, nút **"Đặt cho ván #gn"**; lưới 56 bộ tô theo lời/lỗ nhà cái, bấm để chọn.
- **Người chơi thật** của ván: tên, username, nhãn, số dư, lãi lỗ đời, IP, cược từng cửa, tổng, nhận về / lãi lỗ sau quyết toán.
- **Lịch sử N ván:** `#gn`, xúc xắc, tổng, loại, thưởng, thu / trả / nhà cái ±, nhãn **"đã chỉnh: set | auto"** + kết quả RNG gốc.
- **Lãi lỗ nhà cái:** tab Hôm nay · Hôm qua · 7 ngày · Tháng này · Tuỳ chọn (như Trên Dưới): nhà cái ±, tổng cược, tổng trả, số ván, số người,
  số ván bị chỉnh; theo ngày (biểu đồ cột) và theo người.
- `AutoLose.tsx`: thêm 407 vào `SUPPORTED`. `App.tsx`: thay `Placeholder`. `api.ts`: 6 hàm + kiểu.

### 3.8 Đối soát

Không thêm phép kiểm mới: đối soát Sicbo tính lại tiền trả bằng `RoundRules.Settle` trên xúc xắc + thưởng **đã lưu** (`LedgerReconciler.Sicbo.cs:200`)
⇒ ván bị chỉnh vẫn phải khớp từng xu. Cam kết MD5 của ván bị chỉnh do CHECK `ck_sicbo_round_commitment` giữ (§3.1).

## 4. An toàn đường tiền (đối chiếu `CLAUDE.md` §3, móng §5)

- Không đồng nào đi ở cần gạt: lần khoá chỉ đổi kết quả mà quyết toán sẽ trả; quyết toán, ký quỹ, sổ kép, khoá chống trùng **không đổi**.
- Cần gạt đọc **trong** giao dịch khoá, sau khi dòng ván đã bị khoá và mọi lô cược đã vào (rule 11, 18). Chuyển 1 → 2 vẫn có điều kiện, 1 dòng.
- Phanh hỏng thì không ép: lỗi đọc / lệnh hỏng ⇒ savepoint, kết quả RNG (rule 16). Cổng lab: chỉ khi đăng ký đóng.
- RNG mật mã cho cuộn % và hoà (rule 15). Lệnh áp đúng một lần (`status 1 → 2` có điều kiện + chỉ mục chờ duy nhất), đúng ván (`round_id`).
- Trigger + CHECK giữ: chỉ lần khoá được chỉnh; `drawn_*` thật; MD5 công bố luôn mở được bằng kết quả rút.
- Audit mọi lần đặt / từ chối / huỷ cùng giao dịch. Hàm `SECURITY DEFINER` thuộc vai trò NOLOGIN (V140, V104).

## 5. Plan từng bước

Test chỉ chạy lớp của phần mình đổi, tuần tự (`-parallel none`), PostgreSQL thật `C:\pg-test` cổng 55433. Đột biến ≤ 12, chỉ ở lần khoá + lược đồ.

1. **Set kết quả** (V300 + luật `ResultOrder`/`CloseLevers`/`Preview` + `CloseAsync` + người lái + MD5 đã lưu + hàm ghi + `SicboResultAdmin.SetAsync/ClearAsync` + endpoint `POST|DELETE`)
   → verify:
   - luật: `CloseLevers`/`ResultOrder` (thứ tự ưu tiên, lệnh trùng kết quả rút ⇒ không chỉnh, thưởng sai cửa ⇒ ném);
   - PG thật: đặt 6-6-5 + thưởng Đôi 6 ×88 ⇒ sau khoá `die/bonus` đúng, `steered`, `drawn_*` = cũ, `md5` không đổi, `settles_at − reveals_at = 22 s`;
     quyết toán trả đúng từng xu, ký quỹ 0, đối soát sạch; lệnh gắn ván khác bị huỷ có lý do; đăng ký mở ⇒ không chỉnh; lỗi đọc cần gạt ⇒
     khoá bằng kết quả rút; **không lệnh, không auto thua ⇒ xúc xắc + MD5 + mốc y như lúc mở** (hồi quy);
   - trigger/CHECK: đổi xúc xắc ngoài lần khoá, bỏ `steered`, `drawn_*` sai, `steered` ở ván mở ⇒ bị từ chối;
   - host: người kể gửi `md5` cột trong pha 0–2 và xúc xắc đã chỉnh trong `pse`; REST trả kết quả đã chỉnh;
   - **client thật** (cục bộ, khuôn `e2e/xeng-local.mjs`, bản web `C:\SourceCode\Client\build\web-mobile` chỉ đọc): đặt kết quả có thưởng ×88 lên
     cửa người chơi đã cược ⇒ client hiện đúng 3 xúc xắc, banner thưởng, khoá MD5 hiện ra, không Panic_Mode/`glt` ngoài dự kiến, `pfe wam` + DB +
     số dư khớp;
   - đột biến (6): trigger cho đổi xúc xắc không cần `steered`; khoá chỉnh mà không đánh dấu `steered`; bỏ CHECK cam kết; lệnh áp cho ván khác
     (bỏ `round_id`); không tính lại `settles_at` khi thêm thưởng; người kể dùng MD5 tính lại.
2. **Auto thua** (`AutoLose` + nhánh trong `CloseAsync` + 407 ở `AutoLose.tsx`)
   → verify: luật — `Worst` = vét cạn thủ công trên 10.000 bộ cược ngẫu nhiên, mọi bộ hoà đều được chọn, `Strikes`; PG — 100% với cược lệch ⇒
   `HouseNet` lớn nhất, 0% ⇒ kết quả rút, ván không cược ⇒ không chỉnh, kết quả rút đã tốt nhất ⇒ giữ (MD5 mở), lệnh set có mặt ⇒ set thắng;
   đột biến (4): chọn min thay max; bỏ cổng lab; auto thua đứng trước set; bỏ savepoint.
3. **Bảng + trang** (V301 + `TableAsync/PreviewAsync/BestAsync/PeriodAsync` + 4 endpoint đọc + `Sicbo.tsx`)
   → verify: PG chạy bằng `backoffice_app` qua cả đời một ván (xúc xắc ẩn tới khi khoá, cửa, người cược, lệnh chờ → áp, `steered`, lịch sử,
   lãi lỗ hôm nay khớp tổng `sicbo_round_player`); xem trước = `RoundRules.Settle` trên cùng tiền; `AdminDefinerTests` (3 hàm, đúng chủ);
   `LiveMigrationTests` (2 migration); `tsc --noEmit` + `vite build`; trang chạy trên admin host cục bộ nếu được (không thì gửi chủ cách thử).
   Không đột biến (không phải mã tiền).
4. **Soát đối kháng 1 vòng** (lần khoá + lược đồ); vòng 2 chỉ khi có lỗi cao về tiền.
5. **Bàn giao:** hướng dẫn thử ngắn cho chủ dự án (chơi như người thật), `NHAT-KY.md`, thuật ngữ `CLAUDE.md`, gộp `origin/main`, build cả solution,
   chạy lại test của làn, đẩy `origin game/sicbo-admin`, báo lead.

## 6. Câu hỏi cho chủ dự án (kèm đề xuất)

| # | Câu hỏi | Đề xuất |
|---|---|---|
| Q1 | Set kết quả áp cho ván **đang nhận cược** hay ván **kế tiếp**? | **Ván đang nhận cược** (gắn số ván, như Rồng Hổ "set trong phiên đang chạy"): đặt khi ván còn ≥ 1 s cược ⇒ áp ở lần khoá của chính ván đó; đặt lúc pha 2–4 ⇒ từ chối "chờ ván sau mở cược". (Cách khác: lúc pha 2–4 tự gắn sang ván kế tiếp.) |
| Q2 | Thưởng khi **set kết quả**? | Mặc định **không thưởng**; tuỳ chọn một cửa thưởng × 2/5/10/88, chỉ trong các cửa **thắng** thuộc Đôi / Cặp số / Tổng (đúng luật đã duyệt, CHECK DB đang giữ). (Cách khác: thêm "để máy rút thưởng như thường, 3%".) |
| Q3 | Thưởng khi **auto thua**? | Ván bị ép **không thưởng** (móng §7). Nếu kết quả máy rút sẵn đã là "nhà lời nhất" thì giữ nguyên cả thưởng (thưởng rơi cửa không ai cược thật thì không tốn đồng nào) — ván đó MD5 vẫn khớp. |
| Q4 | Popup Thống kê / Lịch sử của client hiện **MD5 nào** cho ván bị chỉnh? | **MD5 đã công bố lúc cược** (như Baccarat Kim Tài): một ván một MD5; ván bị chỉnh không mở được bằng khoá. (Cách khác: tính lại theo xúc xắc mới — lịch sử "khớp" nhưng khác số người chơi thấy lúc cược.) |
| Q5 | Những số cần thấy trên trang? | Như §3.7; lịch sử **60 ván**; lãi lỗ tab Hôm nay · Hôm qua · 7 ngày · Tháng này · Tuỳ chọn; thêm cột "đã chỉnh" + kết quả RNG gốc. Muốn thêm/bớt số nào thì nói. |

Ghi chú tài liệu: `QUY-UOC-TAI-LIEU.md` A.2 cho mỗi game hai tệp sống; hai tệp `*-SICBO-ADMIN.md` được tạo theo yêu cầu của lead (như
`THIET-KE-ADMIN-GAME-BAI.md` là tệp riêng của trang admin). Muốn gộp vào `HOP-DONG-SICBO.md` / `THIET-KE-SICBO.md` thì gộp ở bước bàn giao.

## 7. Tệp dùng chung sẽ chạm · migration và dấu

- **Migration:** V300 `20261106130000_SicboSteering`, V301 `20261106131000_SicboAdminBoard` (dải V300–V309; sau mọi dấu đang có trên `origin/main`,
  cao nhất `20261106080000_BigSlotThuyCung`). Không chạm 5 hàm nén P7b.
- **Chỉ THÊM dòng:** `CLAUDE.md` (thuật ngữ), `BackofficeServiceCollectionExtensions`, `AdminGameEndpoints`, `AdminDefinerTests`, `LiveMigrationTests`,
  `Platform.Admin/web/src/{App.tsx, AutoLose.tsx, api.ts}`, `docs/README.md`, `docs/NHAT-KY.md`.
- **Tệp Sicbo của làn (sửa):** `SicboRoundStore`, `ISicboRoundStore`, `SicboRecords`, `SicboHistoryStore`, `SicboDriver`, `SicboNarration`, `SicboRest`,
  test Sicbo hiện có dựng `SicboRoundRecord` / store giả.
- **Không chạm:** Dockerfile (không project mới), compose, Caddy, `GameSwitches`, `HistoryRounds`/`GameHistory` (không hũ), sổ cái, hàm nén.

## 8. Đã làm: khác thiết kế ở đâu, kiểm thế nào (2026-11-06)

**Khác so với §3 (có lý do):**
- Sáu đường API nằm ở tệp riêng `Platform.Admin/AdminSicboEndpoints.cs` (như `AdminTrenDuoiEndpoints.cs`), không thêm vào `AdminGameEndpoints.cs` —
  bớt chạm tệp dùng chung; `Program.cs` thêm một dòng `MapAdminSicboEndpoints()`.
- Lỗi theo quy ước chung của host admin `{error: "closed" | "disabled" | "bad_request"}` (hợp đồng §4.3 đã sửa theo).
- `lastCancelled` thay bằng `lastOrder` (lệnh mới nhất của game, dù đã áp hay đã huỷ, kèm lý do) — trang cần cả hai trạng thái.
- `round.lever = "set"` khi một lệnh set đã áp vào ván, KỂ CẢ khi trùng kết quả RNG (ván đó `steered = false`); `"auto"` khi bị chỉnh không do lệnh.
- Lãi lỗ theo kỳ có `plays` (lượt người-ván, cuộn được) bên cạnh `rounds`/`steered` (ván có tiền thật, chỉ ngày chưa cuộn).
- `SicboClose` mang thêm `LeverFault`: lần khoá lùi về savepoint thì người lái ghi Warning "levers were refused".
- `SicboRoundStore.CloseAsync(lease, id, ct)` (trả `bool`, lịch `Measured`) giữ lại cho các test có sẵn — không chạm `CompactionWorld` và các tệp dùng chung.
- Sau soát đối kháng (`dfe440e`): câu UPDATE chỉnh ván hoặc dấu "đã áp" bị DB từ chối ⇒ cũng lùi về savepoint, khoá thường (cần gạt không bao giờ chặn
  lần khoá); lệnh set giữ nguyên "đặt gì, ai đặt" với mọi vai trò và bất biến khi đã rời trạng thái chờ; bảng không trả `settlesAt`/`endsAt` của ván còn
  nhận cược (chúng lộ kết quả rút có thưởng hay không).
- **Chưa sửa (đã báo lead):** lệnh đặt đua với lần khoá trong biên 1 s (khuôn Rồng Hổ V104: phanh đóng, admin có thể đọc "ok" mà lệnh không áp —
  muốn chặt thì thêm khoá tư vấn theo game); lệnh sai luật (chỉ khi ghi thẳng DB, vượt kiểm của admin) làm ván đó bỏ qua auto thua; lúc deploy hai bản
  chạy chồng nhau, host cũ tính lại MD5 — cần gạt chỉ chạy khi admin đặt lệnh hoặc bật %, nên mở sau khi deploy xong.

**Kiểm (PostgreSQL thật, cụm `C:\pg-test`):**
- Luật thuần `LeversTests` 9/9 (auto thua = vét cạn trên 10.000 bộ cược; xem trước = quyết toán từng cược trên 10.000 ván); `Games.Sicbo.Tests` 88/88.
- `SicboSteeringTests` 14/14 (set + thưởng ×88 ⇒ 22 s, MD5 giữ, trả đúng, đối soát sạch; lệnh trùng RNG; đăng ký mở ⇒ chờ; lệnh ván khác bị huỷ có lý do;
  đọc cần gạt lỗi ⇒ RNG; lệnh sai luật ⇒ RNG rồi bị huỷ; hồi quy "không cần gạt ⇒ y hệt"; auto thua 100 % / giữ kết quả rút / bỏ riêng thưởng / không cược;
  set thắng auto thua; DB từ chối câu chỉnh ⇒ RNG; trigger + CHECK từ chối; lệnh đã xong bất biến).
- `SicboAdminBoardTests` 1/1 (bằng `backoffice_app` qua trọn ván: ẩn xúc xắc + khoá, 52 cửa, 56 bộ, xem trước, "Nhà lời nhất", lệnh chờ → áp, lịch sử,
  lãi lỗ ngày, ván auto). `SicboResultAdminTests` 4/4. `AdminDefinerTests` + `LiveMigrationTests` 21/21. Lớp Sicbo có sẵn: Ledger 66/66, GameHost 127/127.
- Đột biến 12/12 ĐỎ (6 bước 1, 4 bước 2, 2 sau soát): trigger không đòi `steered`; khoá không đánh dấu `steered`; bỏ CHECK cam kết; lệnh áp cho ván khác;
  không tính lại `settles_at`; người kể dùng MD5 tính lại; auto thua chọn min; bỏ cổng lab; auto thua trước set; bỏ savepoint; bỏ đường lùi khi câu chỉnh
  bị từ chối; bỏ chốt "lệnh đã xong bất biến".
- **Client thật** — `e2e/sicbo-local.mjs` → `e2e/sicbo-steer-flow.mjs` **60/60 PASS**: hai người chơi thật trên bản web của client, lệnh set qua hàm
  definer trong lúc nhận cược ⇒ cả hai trang nhận `dr 6,6,5:17:3`, `gb 10:88`, `keyR 6-6-5`; MD5 trước cược = MD5 công bố = cột DB, mở bằng xúc xắc RNG
  (6-3-3) + khoá; client giữ đúng MD5 đó (`GameWriter3979.getKeyMD5`), hộp MD5 hiện `keyR|key`; không `glt`/panic; banner Thiềm Thừ trên Đôi 6 và BigWin
  968.000 cho người cược; `pfe wam`, DB và số dư khớp từng xu; ký quỹ về 0.
- **Trang admin thật** — `e2e/sicbo-local.mjs` với `E2E_ADMIN=1 E2E_FLOW=0` → `e2e/sicbo-admin.mjs` **20/20 PASS**: đăng nhập TOTP, mở "Chỉnh cầu → Sicbo"
  (52 cửa, 56 bộ, mặt xúc xắc của client), bấm 6·6·5 + Đôi(6) ×88 ⇒ bàn tô đúng 7 cửa thắng + ô thưởng, xem trước "7 cửa thắng", "Đặt cho ván" ⇒ lệnh gắn
  đúng ván, lần khoá áp, ván `steered` giữ `drawn_*`, trang hiện "ĐÃ SET" + RNG lúc mở, lịch sử có SET; "Nhà lời nhất"; huỷ lệnh; audit
  `set,set,clear`; Sicbo trên trang Auto thua; 400 px không tràn; không lỗi trang, không 5xx. Bẫy: trần 60 yêu cầu/phút mỗi địa chỉ của host admin tính
  cả trang (~35/phút) — bộ kiểm đọc bảng thưa (3 s), không thì chính nó làm trang bị 429.

## 9. Hướng dẫn chủ dự án thử (chơi như người thật)

Sau khi lead gộp + deploy (đăng ký đang đóng nên cần gạt chạy). Dùng một tài khoản chơi (vd. `admingame`) và trang admin ở hai cửa sổ.

1. **Trang admin → Chỉnh cầu → Sicbo.** Thấy ván `#N`, pha + đếm ngược, công tắc "Mở", Auto thua %. Bàn 52 cửa trống.
2. **Client → Sicbo (Tài Phú).** Cược **1K Đôi 6** và **10K Tài**. Trang admin (≤ 2 s): hai ô đó có tiền + "1 người", dòng người chơi có tên bạn.
3. **Trang admin, khi ván còn nhận cược:** bấm xúc xắc **6 · 6 · 5**, chọn thưởng **Đôi(6)** rồi **×88** ⇒ bàn tô 7 cửa thắng + ô vàng Đôi 6, ô "Nhà cái"
   âm khoảng −977K. Bấm **"Đặt cho ván #N"** ⇒ dòng vàng "Đang chờ".
4. **Client:** ra **6-6-5**, Thiềm Thừ nhảy lên Đôi 6 ×88, banner thắng **968.000**; số dư tăng 977.000 (thắng 988.000 − cược 11.000).
   MD5 trên bàn không đổi so với lúc cược; mở popup MD5 thấy `6-6-5|…khoá` — đúng như đã duyệt (Q4: ván bị chỉnh không mở được MD5).
5. **Trang admin:** khung kết quả "ĐÃ SET" + "RNG lúc mở: …"; lịch sử có dòng `#N` nhãn SET.
6. **"Nhà lời nhất":** ván sau cược gì đó, bấm nút ⇒ trang chọn bộ nhà cái lời nhất ⇒ Đặt ⇒ client thua đúng như ô "Nhà cái" báo.
7. **Auto thua:** mục Auto thua → Sicbo **100 %** → cược Tài vài ván ⇒ không bao giờ ra Tài (trừ khi cả Tài và Xỉu đều có cược lớn); đặt lại **0 %**.
8. **Lãi lỗ:** tab Hôm nay / 7 ngày — "Nhà cái", "Ván bị chỉnh" khớp những ván vừa chơi.
9. **Huỷ:** đặt một lệnh rồi bấm "Huỷ lệnh chờ" ⇒ ván ra theo RNG.

Lệnh đặt lúc ván đã khoá cược (hoặc còn dưới 1 giây) bị từ chối "chờ ván sau mở cược" — đúng Q1.
