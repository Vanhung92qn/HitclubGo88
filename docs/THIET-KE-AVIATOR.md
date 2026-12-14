# Thiết kế — AVIATOR / Sun Phụng (gid 506)
Ngày: 2026-11-01 · Trạng thái: 🟢 HIỆN HÀNH — thiết kế server và plan của làn `game/aviator`; chủ dự án duyệt §11, §12 ngày 2026-11-01, đang làm theo §11.

Hợp đồng dây: `HOP-DONG-AVIATOR.md`. Khuôn: Rồng Hổ (`THIET-KE-RONG-HO.md`), cổng Dual (`HOP-DONG-DUAL.md`), người lái Tài Xỉu (`THIET-KE-P5.md`).
Chính sách can thiệp: `TINH-NANG-CHO-PHEP.md`.

Mục lục: 0 Tóm tắt · 1 Phạm vi · 2 Kiến trúc · 3 Luật thuần · 4 Cổng XGame · 5 Lược đồ · 6 Đường tiền · 7 Trọng tài chốt lời ·
8 Người lái, người kể · 9 Host chết · 10 Bảng trả lời các điểm khó · 11 Plan · 12 Câu hỏi và quyết định · 13 Đụng tệp dùng chung

## 0. Tóm tắt

Game nhà cái: phượng bay, hệ số tăng theo đúng công thức của client. Người chơi có hai ô cược độc lập, chốt lời bằng tay hoặc tự chốt trên server, trước khi thiên thạch làm nổ.

Năm điều định hình thiết kế, đều rút từ mã client:

1. **Khung 914 không phải nhịp đếm.** Client tự tính hệ số bằng đồng hồ cục bộ. Server gửi 914 theo sự kiện, khoảng 1 khung mỗi 1–2,5 s, không phải tick 100 ms như brief giả định.
2. **Trọng tài nằm trong PostgreSQL.** Điểm nổ và mốc nổ `crash_at` chốt trong dòng ván lúc bắt đầu bay. Mọi host so đồng hồ DB với mốc đó dưới khoá dòng ván, nên hai host không thể cho hai đáp án.
3. **Sự kiện bay rút từ hạt giống độc lập với điểm nổ** (`SunPhungFlightScript`), hàm này không nhận điểm nổ làm tham số. Khung trước lúc nổ không thể mang thông tin về điểm nổ.
4. **Host chết không làm ván treo:** kết cục đã nằm trong DB. Bàn giao êm thì bay tiếp; mất người lái thì hoàn mọi lệnh còn mở, lệnh đã chốt giữ nguyên.
5. **Cổng XGame là một dòng ở `SocketSession`:** zone `"XGame"` đi chung chỗ với zone Dual, không có zone thứ tư chép 26 chỗ.

## 1. Phạm vi

- **Làm:** bundle `aviator`, gid 506. Một bản ⇒ mã ở tầng họ `Aviator`, không ghi cứng gid trong tầng họ.
  (2026-12-14: bản thứ hai Classic, mã chuẩn 2506, tới ⇒ phần riêng của Sun Phụng đã tách vào `SunPhung/`, xem §2.)
- **Làm sau lõi:** đám đông ảo, chat bot, top ảo (bước 8); cần gạt điểm nổ và auto thua (bước 9); hũ (bước 10).
- **Không làm:** Sun Rồng (501), gộp `main`, deploy, mở công tắc, phát hành client.

## 2. Kiến trúc

| Tầng | Chỗ | Nội dung |
|---|---|---|
| Luật thuần | `backend/src/Games.Aviator` (mới) | Họ, dùng chung: `RateCurve`, `CrashPoint`, `Payout`, `BetAdmission`, `RoundSchedule`, `RoundRules`, `CrashLevers`, không ghi gid. Bản Sun Phụng (`SunPhung/`, 2026-12-13): `SunPhungRules` (đường cong), `SunPhungFlightScript`, `SunPhungJackpotFlight`. Không I/O, không đồng hồ, RNG tiêm (`IRandomSource`) |
| Giao thức (bản Sun Phụng) | `Platform.Protocol/Aviator/SunPhung/` | `AviatorSunPhungWire`, `AviatorSunPhungFrames` (qua `DualFrames.Extension(506, …)`), khung vàng |
| Lưu ván + sổ | `Platform.Infrastructure/Games/Aviator/` | `IAviatorRoundStore`, `AviatorRoundStore`, `AviatorHistoryStore`, `AviatorRecords` |
| Host, họ | `Platform.GameHost/Games/Aviator/` | `AviatorDriver`, `AviatorOptions` (`Of(gid)`), `AviatorInstruments` + `AviatorMetrics` (tag `game`), `IAviatorJackpotClose`, `AviatorHosting` (`AddAviator`, `AddAviatorVersion`) |
| Host, bản Sun Phụng | `Platform.GameHost/Games/Aviator/SunPhung/` | `AviatorSunPhungGame` (gid, `PaceOf`), `AviatorSunPhungMessages`, `AviatorSunPhungNarrator`, `AviatorSunPhungWatcher`, `AviatorSunPhungCommands` (`AviatorSunPhungXGame`: `IDualGame`), `AviatorSunPhungJackpot`, đám đông ảo (§14), `AviatorSunPhungHosting` |
| Đối soát | `LedgerReconciler.Aviator.cs` | §6.5 |

Họ và bản (bước 1 tách Sun Phụng, bước 2a nối luật của bản vào store, 2026-12-13):
- Store tầng họ nhận luật của bản qua một record `AviatorVersion(Curve, Jackpot)`, do options của bản cấp (`AviatorOptions.Version`).
- Luật hũ của bản là `AviatorJackpotRule(Crash, Rest)`:
  - `Crash` là điểm nổ của ván nổ hũ, tính từ điểm sẽ bay và seed bầu trời;
  - `Rest` là thời gian nghỉ thêm sau ván nổ, cũng là `tfjp` của bàn;
  - Sun Phụng: `SunPhungRules.Version` (sàn lông vũ `SunPhungJackpotFlight`, nghỉ 7 s `SunPhungRules.JackpotRest`).
- `Jackpot` null là bản không có hũ: store không nạp hũ, không quyết lệnh, không nổ, không ném lỗi. Ván bay theo cần gạt hoặc điểm rút;
  bàn không gửi `tfjp`.
- 🔴 `Platform.Infrastructure` không nhắc tên gì của Sun Phụng, kể cả trong `cref`. Chốt: `AviatorVersionSeamTests` (Platform.Architecture.Tests).
- Host (2026-12-14, chỉ đổi tên, không đổi hành vi): phần dây và hiển thị của Sun Phụng mang tên bản, ở `SunPhung/`. Người lái và options
  (tầng họ) không nhắc kiểu nào của bản; chỉ tệp đăng ký dịch vụ nối hai tầng:
  - seed bầu trời của một ván do họ rút (`Games.Aviator.RoundSeed.Draw`, cùng thân hàm cũ `DrawSeed`, cùng số lần rút RNG); bản đọc bầu trời từ seed;
  - người lái chỉ thấy hũ của bản qua `IAviatorJackpotClose` (`On`, `ShownToTheClose`). Bản không có hũ đưa null;
  - nhịp của bàn (`AviatorSunPhungPace`: tốc độ, nghỉ, cược, `tfjp`) là của dây Sun Phụng: `AviatorSunPhungGame.PaceOf(options)`.
- Bản Classic (2026-12-14, mã chuẩn 2506, `docs/cong/SO-LUAT-NHOM-A.md` §23):
  - `Games.Aviator/AviatorVersions.cs` là chỗ DUY NHẤT gid chọn luật: 506 → `SunPhungRules.Version`, 2506 → `ClassicRules.Version`, mã lạ
    ném lỗi. Options của host (`AviatorOptions.Of(gid)`) hỏi ở đó.
  - `AviatorHosting.AddAviator` gọi `AddAviatorVersion` cho mỗi gid của `AviatorVersions.All`, rồi `AddAviatorSunPhung` cho dây Sunwin.
    Phần họ của một bản đăng ký theo khoá gid, không phần nào thiếu khoá: options, nguồn rút, số đo, store, lịch sử, người lái.
  - 🔴 Người lái đăng ký là `IHostedService` bằng `AddSingleton`, không `AddHostedService` (hàm đó giữ một dịch vụ cho mỗi kiểu, nên
    người lái thứ hai không chạy). `IDrainParticipant` KHÔNG có khoá: lúc dừng, host hỏi mọi người tham gia không khoá. Chốt:
    `AviatorHostingTests` (đột biến D1, D1b đỏ).
  - Bản mà luật có hũ phải đăng ký `IAviatorJackpotClose` theo gid; thiếu thì host không khởi động. Bản không hũ đưa null.
  - Mọi host chạy người lái 2506. Công tắc đóng (V573) thì nó chỉ giữ và gia hạn lease, vì câu mở ván hỏi công tắc ngay trong câu đó.
  - Dây Sunwin chỉ nối 506; chưa có dây đời B. Chốt: `Aviator_the_sunwin_wire_never_tells_a_classic_round` (gateway, hai mã hoá) và
    `Sun_phungs_wire_holds_only_its_own_games_parts`.
  - Store lọc theo `GameId` ở mọi câu đọc và ghi của ván: `ReadLatestRound`, `ReadLatestView`, `ReadBettingRound`, `FindNewestBet`, `Open`;
    lệnh điểm nổ (áp và huỷ lệnh cũ ở `ApplyOrderAsync`), `result_control` (auto thua), `JackpotStore`. Chốt riêng cho lệnh điểm nổ:
    `AviatorClassicTests.An_order_for_sun_phung_waits_through_a_classic_take_off`.

## 3. Luật thuần (`Games.Aviator`)

Đơn vị hệ số: **phần trăm nguyên** (`1,05` = 105). Client hiện hai chữ số, tự chốt có hai chữ số nên phần trăm là đủ. Tiền: `long`.

### 3.1 `RateCurve`

- Lớp nhận hai tham số `RateCurve(speed, damping)` (từ 2026-12-13). Tầng họ không có đường cong mặc định; mỗi bản khai đường cong của mình.
  - Sun Phụng: `SunPhungRules.Curve` = (0,058; 0,0001).
  - Classic (đời B): `ClassicRules.Curve` = (0,06; 0), `calHeSo` của client Go88 (T651/AviatorController.ts:645-647), ghi cứng trong client,
    không có `gsr`. Tới trần lúc 76.753 ms.
- `AtMs(ms)` = `floor(100 × exp(speed × (1 − damping·t) × t))`, `t = ms/1000`, chặn trên 10.000 (`HOP-DONG-AVIATOR.md` §7).
- `MsOf(rate)`: mili giây **nhỏ nhất** có `AtMs ≥ rate`, tìm nhị phân; đơn điệu trong dải bay (Sun Phụng ≤ 80,04 s). Đường cong quay đầu trước trần, hoặc quá 10 phút chưa tới trần, bị từ chối ngay lúc dựng.
- Dùng `Math.Exp` duy nhất ở đây, để dựng bảng một lần cho mỗi đường cong. Đầu ra là số nguyên, cái đi vào DB và sổ cái là số nguyên đã lưu, không ai tính lại từ `double`.
- Tốc độ của bản gửi xuống qua `gsr` (`AviatorOptions.Version.Curve.Speed`) cho chắc khớp.

### 3.2 `CrashPoint`

Rút `U` đều trong `[0, 2^52)` bằng `IRandomSource` (production: RNG mật mã), rồi bằng số nguyên `Int128`:

```
c = floor( 100 × (10000 − edgeBp) × 2^52 / (10000 × (2^52 − U)) )    chặn trong [100, 10000]
```

- `Draw` / `FromDraw` nhận `edgeBp` bắt buộc (từ 2026-12-13); `DefaultEdgeBp` = 300 là giá trị có tên mà `AviatorOptions` của bản truyền vào.
- Với mọi mục tiêu `m` ≤ 100,00: `P(c ≥ m) = (1 − e)/m`, nên **RTP = 1 − e cho mọi cách chốt**, không có mục tiêu nào lời hơn.
- `c = 10000` nghĩa là phượng tới ×100 thì chết; mọi lệnh còn mở thua.
- Số phân phối với `e` = 3 %: nổ ngay ×1,00 khoảng 3,95 % · qua ×2 48,5 % · qua ×10 9,7 % · chạm ×100 0,97 % · bay trung bình 16,6 s.

### 3.3 `Payout`

`Won(stake, rate) = floor(stake × rate / 100)` bằng `Int128`, kiểm ≤ 2^53 − 1.

**Luật thắng:** tự chốt `M` thắng khi `M ≤ c`. Chốt tay ở thời điểm `ms` thắng khi `ms < MsOf(c)` (nên hệ số trả luôn `< c`).

**Phần dư:** ký quỹ giữ đúng vốn, nhà cái bù `Won − stake`. Phần lẻ bị làm tròn xuống **không bao giờ rời `house_capital`**, tài khoản có tên; không có dòng nào bốc hơi (§6.2).

### 3.4 `BetAdmission`, `RoundSchedule`

- `BetAdmission`: `eid` ∈ {1,2}; mức cược §12 Q3; `mul` = 0 hoặc 101..9999; số ≤ 2^53 − 1.
- `RoundSchedule` (§12 Q2), lịch chép vào dòng ván lúc mở:

| Bước | Sau bước trước | Khung |
|---|---|---|
| Mở ván, nhận cược | — | 904 |
| Đóng cược | 8 s | 912 |
| Bắt đầu bay, chốt điểm nổ | 3 s | 914 đầu tiên, `aM` 1 |
| Nổ | theo điểm nổ, 0–80 s | 914 `bId` 3 hoặc 5 |
| Kết ván | 1 s | 907 |
| Ván kế | 3 s | 904 |

Một ván trung bình ≈ 15 s + 16,6 s ≈ 32 s.

### 3.5 `SunPhungFlightScript`

`SunPhungFlightScript.Of(seed)` → dãy sự kiện `(ms, cL, aL, bId, aId)` đến 80 s. Hàm **chỉ nhận hạt giống**.

- Hạt giống rút mật mã, độc lập với điểm nổ, lưu ở dòng ván để mọi host kể giống nhau.
- Tối đa 4 khung `bId 1` một ván (hũ cần 5). `cL−1+aId` luôn trong 0..2.
- Khung nổ chọn `bId` 3 hoặc 5 từ hạt giống, chỉ phát sau khi ván đã nổ.

## 4. Cổng XGame

**Quyết định đề xuất (Q7):** `SocketSession.OnFrame` đổi zone `"XGame"` về `DualZone` ngay đầu hàm. Một dòng, ở `OnFrame` (`Platform.GameHost/Realtime/SocketSession.cs:316`), cộng hằng số.

Hệ quả:

- LogIn, kick, watch, ngân sách, xả đi nguyên đường Dual. `AviatorCommands : IDualGame` với plugin `"SunPhungPlugin"`, gác gid như mọi game Dual.
- Sun Rồng đợt sau chỉ thêm một `IDualGame` với plugin của nó. Không thêm trừu tượng nào hôm nay.
- `/ws/dual` phục vụ cả XGame, nên không đổi Caddy, get-bid, `endpoints.json`. Vá client một chỗ (`HOP-DONG-AVIATOR.md` §11).
- `Realtime/**` là đường được canh (`tools/protected_paths.py`): lead đọc diff trước khi gộp, như `HOP-DONG-DUAL.md` §4.

| Phương án | Sửa `Realtime` | Sửa client | Đánh đổi |
|---|---|---|---|
| **A. XGame đi chung chỗ Dual (đề xuất)** | 1 dòng | URL + token | Giữ đúng tên zone của client. Tên `IDualGame` hơi rộng nghĩa |
| B. Client đổi `zoneType` sang `"ShakeDisk"` | Không | URL + token + zone | Không chạm đường canh, nhưng đổi tên trên dây và Sun Rồng phải vá lại y hệt |
| C. Zone thứ tư, cổng và đường `/ws/xgame` riêng | ~26 chỗ + Served + selftest | URL + token | Tách bạch nhất, nhưng chép cả khối cho đúng một lợi ích tên gọi |

`[1,"XGame",…]` trả `[1,true]`, không `USER_INFO`. Xin lead một ngoại lệ L7 như Xóc Đĩa: **một khung `100` ngay sau `202`** để làm mới `gold` khi nối lại. Socket này chỉ chạy Aviator nên không có rủi ro `lr`/`lg`, và khung không mang hai ô đó.

## 5. Lược đồ (V200, V201; dấu EF từ `20261101050000`)

**`game.aviator_round`** — khoá chính `id`, `UNIQUE(game_id, gn)`, một ván sống mỗi game.

| Cột | Ghi chú |
|---|---|
| `status` | 1 Open · 2 Closed · 3 Settled · 4 Voided · 5 Voiding, cùng mã với mọi game. **Đang bay là status 2 có `flying_at`**, không có status riêng: hàm báo cáo P7b và game-probe đọc như mọi game |
| `opens_at`, `closes_at`, `flies_at`, `ends_at`… | Lịch chép lúc mở |
| `script_seed` | Hạt giống `SunPhungFlightScript`, ghi lúc mở, an toàn với client |
| `crash_rate`, `crash_ms`, `flying_at`, `crash_at` | **NULL tới lúc bay.** `crash_at = flying_at + crash_ms` |
| `settled_at`, `voided_at` | Chỉ mục xoá nén |

Trigger chỉ khẳng định (không tác dụng phụ): bước trạng thái hợp lệ `1→2→3`, `1→5→4`, `2→5→4`, và bước cất cánh thành bay (`flying_at` từ NULL sang có, status giữ 2); cụm điểm nổ chỉ ghi một lần ở bước đó.

**`game.aviator_bet`** — khoá chính `id`, `UNIQUE(round_id, player_id, eid)`, `eid IN (1,2)`.

| Cột | Ghi chú |
|---|---|
| `stake` | `> 0` |
| `auto_rate` | NULL hoặc 101..9999 |
| `status` | 1 Open · 2 CashedOut · 3 Lost · 4 Refunded |
| `cash_rate`, `won` | `CHECK`: chỉ có khi status 2; `won = floor(stake×cash_rate/100)` kiểm bằng `CHECK` |
| `cashed_at`, `auto` | Mốc DB; chốt bởi tự chốt hay bằng tay |

**Sổ cái:** `AccountKind.AviatorRoundEscrow = 61` (mã `aviator_round_escrow`, không âm), `LedgerReferenceKind.AviatorRound = 18`. Dùng lại giao dịch `Bet 20 / Settle 21 / VoidRefund 22`.

**Khác:** `game.lease(506)`, `game.game_switch(506, ĐÓNG)`; bản Classic `game.lease(2506)`, `game.game_switch(2506, ĐÓNG)` ở V573 (`20261214001000_AviatorClassic`). V201: nén P7b thêm tham chiếu 18, khuôn V101. Quyền `platform_app` theo cột; `crash_rate` đọc được bởi host, nhưng câu đọc của người kể không chọn cột này khi còn bay (§8.3).

## 6. Đường tiền (CLAUDE.md §3)

### 6.1 Cược

Một giao dịch mỗi lệnh, không gộp lô: tối đa hai lệnh một người một ván, nên không có bài toán lũ chip như Rồng Hổ.

1. `SELECT … FOR SHARE` dòng ván; ván phải Open và `clock_timestamp() < closes_at`.
2. Khoá `player_main` và ký quỹ tăng dần qua `PostWithinLockedAsync`, số dư đọc trong giao dịch.
3. `INSERT aviator_bet … ON CONFLICT DO NOTHING`. Không chèn được: cùng `v` thì trả lại kết quả đã có; khác `v` thì từ chối.
4. `−stake player_main / +stake escrow`. Khoá `av:bet:{round}:{player}:{eid}`, intent chứa `stake`, `auto_rate`.

Kết quả không rõ ⇒ gửi lại cùng khoá. Cùng khoá khác nội dung ⇒ ledger ném lỗi to.

### 6.2 Chốt lời

Một giao dịch mỗi lệnh, khoá `av:cash:{betId}`:

```
−stake escrow    −(won − stake) house_capital    +won player_main
```

Tổng 0. Ký quỹ luôn bằng tổng vốn lệnh còn mở.

🔴 Bẫy khoá: rate tính lại theo thời gian nên lần thử lại có `won` khác, trong khi cùng khoá khác nội dung là lỗi. Giải: bước đầu giao dịch là `UPDATE … status 1→2 WHERE status = 1`; số dòng 0 thì trả **kết quả đã lưu** và không gọi ledger. Có bài đỏ giết phiên giữa `COMMIT` rồi gửi lại.

### 6.3 Nổ (quyết toán)

Một giao dịch, khoá `av:settle:{round}`: `UPDATE round SET status = 3 WHERE id AND status = 2 AND crash_at <= clock_timestamp()` và kiểm số dòng = 1, kèm rào epoch và điều kiện người lái còn giữ từ lúc bay (`acquired_at <= flying_at`). Nếu mọi lệnh đã chốt giữa lúc đọc danh sách khoá và lúc vào giao dịch thì rollback, đọc lại rồi đi đường không có tiền (bài đua bắt được, xem `NHAT-KY.md`). Trong cùng giao dịch:

- Lệnh Open có `auto_rate ≤ crash_rate` ⇒ CashedOut ở đúng `auto_rate` (người lái có thể đã trễ tick, tiền vẫn đúng).
- Lệnh Open còn lại ⇒ Lost.
- Bút toán: `−escrow`, `+player_main` từng người thắng, phần còn lại `house_capital` (âm hay dương). Ký quỹ về 0.

### 6.4 Huỷ-hoàn

`→5→4`, khoá `av:void:{round}`: mọi lệnh Open ⇒ Refunded, `−escrow +player_main` đúng vốn. Lệnh đã chốt không đổi. Ván kế chờ cùng quãng nghỉ như sau khi nổ, để người kể kịp báo.

### 6.5 Đối soát (`LedgerReconciler.Aviator.cs`)

1. Ván đã kết: ký quỹ = 0.
2. Ván sống: ký quỹ = Σ `stake` lệnh Open.
3. Mỗi lệnh CashedOut: ledger ghi `+won` đúng; `cash_rate ≤ crash_rate`; `auto_rate` khớp nếu `auto`.
4. Lệnh Lost: không có khoản nào về ví. Lệnh Refunded: về đúng vốn.
5. Ván đã kết không còn lệnh Open; có công tắc; giữ lịch.

Thêm vào `GameSwitches.StatusSql`, `HistoryRounds`, `report.round_positions`.

## 7. Trọng tài chốt lời

```
BEGIN
  (sổ cái đã khoá ví, ký quỹ, house_capital tăng dần)
  SELECT status, flying_at, crash_ms … FROM aviator_round WHERE id = $1 FOR SHARE;
  SELECT clock_timestamp();              -- câu RIÊNG, sau khi đã có khoá
  chưa bay ⇒ "Phụng chưa bay"; status ≠ 2 hoặc flown ≥ crash_ms ⇒ "Phụng đã chết"
  rate = RateCurve.AtMs(floor(clock − flying_at))
  UPDATE aviator_bet SET status = 2, cash_rate = rate, won = … WHERE id AND status = 1;  -- kiểm số dòng
  ledger post
COMMIT → 1952
```

Vì sao đúng:

- **Khoá:** mọi đường tiền của ván khoá ký quỹ trước, nên chốt lời và nổ xếp hàng ngay ở đó; nổ là `UPDATE` dòng ván, `FOR SHARE` là lớp thứ hai. Chốt đến sau đọc được status 3 và bị từ chối. Đột biến bỏ `FOR SHARE` vẫn xanh vì lý do này. Các chốt cùng ván xếp hàng trên ký quỹ: đó là phần lớn độ trễ khi chốt đồng loạt (§8.4).
- **Đồng hồ:** chỉ một đồng hồ, của DB. Người lái chết hoặc trễ thì `clock ≥ crash_at` vẫn chặn, nên chốt lời không thể thành công sau điểm nổ dù ván chưa kịp đóng.
- 🔴 **Câu đọc đồng hồ phải tách riêng và đi sau mọi khoá:** nếu không, thời gian có thể tính trước khi chờ khoá xong.
- **Tự chốt:** `1953` đi cùng đường khoá và cùng kiểm `clock < crash_at`; không thế thì đặt `auto = 1,01` lúc người lái đang trễ sau mốc nổ sẽ được trả ở bước quyết toán. Trigger đọc đồng hồ một lần nữa: sát mốc nổ thì trả `TooLate`, không đóng socket. Đặt `M` ≤ hệ số hiện tại ⇒ chốt ngay theo hệ số hiện tại (client gửi đôi `1953` + `1952`, BD:605); `1952` thứ hai không được trả lời, nếu không client vẽ thắng hai lần.
- **Hệ số là của server:** client gửi `{eid}`, không gửi hệ số.

## 8. Người lái, người kể

### 8.1 Người lái `AviatorDriver`

Khuôn `RongHoDriver`: lease `game.lease(506)`, rào epoch, tự rào 6 s, trao lease khi xả. Mỗi lượt làm một bước đến hạn. Trong bay thêm nhịp 100 ms: `AutoCashOutAsync` trả các lệnh `auto_rate ≤ AtMs(now)`, mỗi lệnh một giao dịch `av:cash:{betId}`, hệ số đúng bằng `auto_rate`. Không có lệnh đến hạn thì chỉ tốn một câu đọc. Tự chốt chạy ở server nên không phụ thuộc socket của người chơi.

### 8.2 Người kể `AviatorSunPhungNarrator`

Chạy ở **mọi** host, phát cho watch trên host đó (L4 của cổng):

- Đọc DB mỗi 50 ms khi bay (`FlightLook`), 250 ms pha khác, thêm gợi ý bus sau `COMMIT`.
- Tự kể `914` từ `SunPhungFlightScript` + `flying_at` (đo lệch đồng hồ DB lúc đọc). `aM = AtMs(now)`.
- 🔴 Mỗi lần nhìn kể `912` và trời bay (tới bây giờ; ván đã quyết toán thì tới `crashMs − 1`) **trước** khi đọc cược. Client chỉ nhận `1952` khi đang `FLYING` (`912` rồi một `914`), nên lần nhìn muộn cũng không kể `1952` trước chúng (vá 2026-12-14, `NHAT-KY.md`).
- `1955` và `902` từ các lệnh chốt mới, gộp mỗi 400 ms.
- 907 sau `914` nổ 1 s; 902 cuối; `gr` thêm hệ số.

### 8.3 🔴 Không lộ điểm nổ

- Bản ghi người kể có `CrashRate = null` khi status ≠ 3 (`CASE` trong SQL, kiểm trên PG thật).
- Khung nổ chỉ phát khi đọc thấy status 3 trong DB.
- Câu trả lời từ chối không mang hệ số nổ. Không log `crash_rate`, `crash_at` trước khi nổ. Không gửi `666`.
- Đám đông ảo chốt theo mục tiêu rút độc lập; không dùng `crash_rate` (§11 bước 8).
- Bài kiểm: cùng hạt giống, hai điểm nổ khác nhau ⇒ các khung trước nổ giống nhau từng byte; quét mọi khung trước nổ của ván thật không chứa `crash_rate`.

### 8.4 Nhịp bay không làm trễ chốt lời

Mỗi socket có một vòng việc. Khung kể đi bằng **một lượt gộp** (`_queued` của watch, khuôn `RongHoWatcher`), `1952` là `Ordered`. 914 khoảng 1 khung mỗi 1–2,5 s, 902/1955 gộp 400 ms, nên hàng việc gần như rỗng khi lệnh chốt tới. Khung không bàn nào hiện (chốt lời tự động `1952`, nổ hũ `908`, chữ hoàn cược) là kept: đi sau bàn `202` đầu tiên được đọc SAU lúc kể nó, không bao giờ sau một bàn đọc trước đó (NHAT-KY 2026-12-13, khe "bàn cũ").

Đo thật (2026-11-01, máy viết mã dùng chung, PostgreSQL cục bộ `fsync=on`): histogram `aviator.cashout.latency` (đọc khung → `COMMIT`) và bài `Aviator_latency_of_a_cash_out_through_the_socket_is_measured` (gửi `1952` → nhận trả lời, 30 socket đang xem):

| Tình huống | p50 | tối đa |
|---|---|---|
| Chốt từng người | 7,2 ms | 25,7 ms |
| 15 người chốt cùng lúc | 41,5 ms | 75,3 ms |
| 40 người cùng lúc, gọi thẳng bộ lưu | 161–221 ms | 342–385 ms |

Khung bay không làm trễ chốt lời; khi chốt đồng loạt, các lệnh xếp hàng trên ký quỹ và `house_capital`, mỗi `COMMIT` vài ms. Đủ cho sandbox một người chơi, nên chưa tối ưu. **Khác plan:** không viết `probe-aviator` trong LoadGen, bài đo qua socket thật đã trả lời câu hỏi; số trên VPS đo khi lead deploy.

## 9. Host chết

| Lúc người lái mới nhận lease | Làm gì | Tiền |
|---|---|---|
| Open, chưa quá `closes_at` | Chạy tiếp | — |
| Open, quá `closes_at`, không có người lái lúc đóng | Huỷ-hoàn cả ván (E7) | Hoàn đủ |
| Closed (cất cánh) | Huỷ-hoàn cả ván | Hoàn đủ |
| Flying, lease **được trao** (xả) | Bay tiếp tới `crash_at`, kể cả đã qua: quyết toán như thường | §6.3 |
| Flying, lease **hết hạn** (người lái chết) | **Huỷ-hoàn lệnh còn mở** kể cả có auto (Q8) | Đã chốt giữ nguyên |
| Flying, chính người lái đứng quá hạn lease rồi gia hạn lại | Bay tiếp; nếu quyết toán bị từ chối thì hỏi lại lượt giữ, không treo | §6.3 hoặc hoàn |

Trong lúc không có người lái (tối đa ~11 s: lease 10 s + xin 1 s), host còn lại vẫn nhận chốt lời tới `crash_at`, sau đó từ chối. Người có lệnh được hoàn nhận `202` + `100` (số dư đọc lại), rồi `1` "Phiên bị huỷ, đã hoàn cược"; không gửi `914` nổ vì ván không có điểm nổ để nói. Ván huỷ không vào `gr`.

Host xả (`SIGTERM`) mà không có người kế: huỷ-hoàn lệnh còn mở ngay trước khi thoát (CLAUDE.md §8). Không kịp thì lease hết hạn và lần khởi động sau xử theo dòng cuối. Bắt buộc có test giết host ở từng pha.

## 10. Bảng trả lời các điểm khó của brief

| Điểm khó | Trả lời | Test (PostgreSQL thật) |
|---|---|---|
| RNG mật mã, chốt lúc bay, không gửi trước khi nổ | §3.2, §5, §8.3 | Quét khung; cùng hạt giống khác điểm nổ ⇒ khung trùng byte; `crash_rate` NULL trước khi bay |
| Chốt lời đua với nổ | §7 | Đua N ván: chốt và nổ khởi động đồng thời ⇒ mỗi lệnh đúng một số phận; không có `cashed_at ≥ crash_at` |
| UPDATE có điều kiện | §6.2, §6.3 | Hai chốt song song cùng lệnh ⇒ đúng một giao dịch |
| Không chốt sau khi nổ | §7 | Không chạy quyết toán, đồng hồ qua `crash_at` ⇒ từ chối; `1953` cũng từ chối |
| Hệ số nguyên, làm tròn xuống, phần dư có tên | §3.1, §3.3 | Vét `stake × rate`; tổng bút toán = 0; cộng nhà cái khớp |
| Tự chốt ở server, cả khi mất mạng | §8.1, §6.3 | Đóng socket, lệnh vẫn được trả đúng `M`; người lái trễ ⇒ trả trong quyết toán |
| Hai ô độc lập, mỗi lệnh một khoá | §6.1–6.2 | Hai ô chốt song song; gửi lại `900` cùng/khác `v` |
| Host chết giữa ván | §9 | Giết ở từng pha; ký quỹ về 0; không ván treo; giết phiên giữa `COMMIT` rồi gửi lại cùng khoá |
| FLYING không làm trễ chốt lời | §8.4 | `probe-aviator`, ghi số p99 |

## 11. Plan — mỗi bước: test xanh → commit → `NHAT-KY.md`

Đột biến tổng ≤ 12, chỉ ở mã tiền và điểm nổ. Test chạy vùng của làn, `-parallel none`, PG `C:\pg-test` cổng 55433.

| # | Bước | Verify hiện vật | Đột biến (phải đỏ) |
|---|---|---|---|
| 1 | `Games.Aviator` + test | So `AtMs` với công thức JS của client trên lưới ms; vét `MsOf`; mô phỏng 1.000.000 ván: `P(c ≥ m)` và RTP trong sai số; script ≤ 4 lông, làn hợp lệ | M1 `floor`→`round` ở `Won` · M2 bỏ `edgeBp` |
| 2 | `Platform.Protocol/Aviator` | Khung vàng JSON + MessagePack cho mọi cmd | đổi `dN`→`dn`, `rs`→`Rs` (không tính vào ngân sách đột biến tiền) |
| 3 | V200, V201, EF, `LedgerPrimitives` | PG: bảng, kind 61, ref 18, công tắc 506 đóng, `LiveMigrationTests` | M3 bỏ `CHECK` của `won` |
| 4 | `AviatorRoundStore`, lịch sử, đối soát | §10 trên PG thật: đua, giết phiên, gửi lại; `LedgerReconciler` sạch + bắt đúng lỗi cố ý | M4 đọc đồng hồ cùng câu `FOR SHARE` · M5 bỏ kiểm `clock < crash_at` · M6 bỏ `WHERE status = 1` · M7 bỏ `FOR SHARE` · M8 quyết toán quên lệnh auto đến hạn · M9 `1953` không kiểm mốc nổ · M10 huỷ-hoàn đụng lệnh đã chốt |
| 5 | Một dòng `SocketSession`, `AviatorCommands`, người lái, người kể, watcher | Mỗi lệnh + mỗi khung đi thật qua socket (`[1,"XGame",…]` tới `907`), cả hai mã hoá; giết host từng pha; `probe-aviator` ghi p99; quét lộ | M11 người kể gửi `914` nổ trước `COMMIT` · M12 `crash_rate` có trong bản ghi người kể khi bay |
| 6 | `HistoryRounds`, `GameStatus`, `game-probe`, `GameSwitch` → 369 | `GameStatusCoverageTests`, `GameSwitchTests`; đọc dòng lịch sử sảnh | |
| 7 | Vá client trên `aviator/client` + `VA-CLIENT.md` | Trình duyệt thật chỉ kiểm được sau khi lead gộp, deploy (làn không deploy): phần này chuyển cho lead/chủ dự án theo danh sách kiểm viết sẵn | |
| — | **Soát đối kháng 1 vòng** đường tiền; vòng 2 chỉ khi có lỗi cao về tiền. Báo lead gộp lõi | | |
| 8 | Đám đông ảo + chat bot + top ảo (Q5) | Một ván có khách: 0 dòng khách ở mọi bảng tiền; khung trước nổ vẫn trùng byte | |
| 9 | Cần gạt: đặt điểm nổ phiên đang chạy, auto thua, trang admin | Hàm thuộc `result_setter` / `admin_board_reader` (V140), test PG, đặt `c` mới dưới hệ số hiện tại bị từ chối | Đợt riêng, kê số khi tới bước |
| 10 | Hũ (Q4) | Theo phương án chủ dự án chọn | |

Bước 8 và 9 làm chồng trên nhánh khi lõi chưa gộp (§14, §15). Bước 10 viết plan riêng.

**Danh sách kiểm trên client thật (bước 7, cho lead và chủ dự án sau khi gộp, deploy, phát hành, mở `game-switch 506 open`):**

1. Vào game từ sảnh: nhật ký mạng có `/ws/dual?token=…`, không có `khong-cau-hinh.invalid`; khung đầu tiên gửi đi là `[1,"XGame",…]`.
2. Số phiên `#sid`, bảng lịch sử hệ số, đếm ngược 8 s hiện đúng; số dư đúng với sổ cái.
3. Đặt cược ô 1, mở thêm ô 2: hai ô hiện tiền riêng. Thử "All in" trên 100 triệu: hiện "Mức cược không hợp lệ".
4. Xem một chuyến: phượng cất cánh rồi đổi làn, thiên thạch bay qua không trúng, lông vũ bay vào ô hũ, không ván nào quá 4 lông. Hệ số trên màn hình khớp đồng hồ (×2 ở khoảng 12 s).
5. Bấm "Rút tiền" giữa chuyến: bong bóng tiền, số dư tăng đúng `wm`; đối chiếu `game.aviator_bet`.
6. Đặt "Auto rút tiền" ở ×1,50 rồi đóng tab trước khi tới: vào lại thấy đã được trả đúng ×1,50.
7. Để thua một ván: nút báo thất bại, `#sid` kế tiếp hiện đúng, tab "Lịch sử" có dòng thua với tiền cược đúng.
8. Bấm "Khoe" sau khi thắng: khung chat hiện "khoe thắng x… …". Gõ tay ký tự `Ě`: dòng không xuất hiện.
9. Các tab: Xếp hạng, Lịch sử hũ (rỗng), Người trong phòng, Hướng dẫn; nút quay về sảnh hoạt động.
10. Đóng công tắc khi đang trong game: ván đang chạy bay nốt, sau đó màn bảo trì, tự nối lại 6 s một lần.
11. `reconcile` sạch; đo lại độ trễ qua `aviator.cashout.latency` trên VPS.

**Trạng thái 2026-11-01:** bước 1–7 và soát đối kháng xong trên nhánh, chờ lead gộp. Chi tiết và kết quả đột biến: `NHAT-KY.md`. Chỗ khác plan: không có `probe-aviator` (§8.4); đột biến M4 thực chất là bỏ `FOR SHARE`, còn xanh cùng M6 vì có lớp bảo vệ khác, các số khác đánh theo `NHAT-KY.md`.

## 12. Câu hỏi và quyết định

### Chủ dự án đã chốt (2026-11-01): "duyệt theo đề xuất", cả Q1–Q9 và plan §11

| # | Câu hỏi | Đề xuất | Vì sao |
|---|---|---|---|
| Q1 | Phân phối điểm nổ và house edge | Công thức §3.2, **e = 3 %** (RTP 97 %), chặn ×100 | Mọi cách chốt có cùng RTP; không có chiến thuật lời. Có thể đổi: 1 % nổ ngay 1,97 %; 5 % nổ ngay 5,93 % |
| Q2 | Nhịp ván | Giữ mặc định client: tốc độ 0,058 · nhận cược 8 s · cất cánh 3 s · sau `907` 3 s; thêm 1 s giữa nổ và `907`. Ván ≈ 32 s | Đúng hành vi gốc (CT:86-97, 106). Chỉ phần 1 s là đề xuất của tôi |
| Q3 | Mức cược | Tối thiểu 1.000, trần **100 triệu mỗi ô mỗi ván**, như Rồng Hổ | Client có chip từ 1K đến 50M; "All in" gửi trọn số dư nên cần trần ở server. ×100 trên 100 triệu vẫn dưới 2^53 |
| Q4 | Hũ 908 | **Lõi không hũ** (≤ 4 lông, không gửi `207`, `908`). Bước 10 theo Mô hình A: quỹ ảo, chỉ nổ khi admin đặt, chia cho tên ảo, chỉ ở ván không có lệnh ví | Đúng luật dự án "game hũ mới theo Mô hình A". Mâu thuẫn cần biết: ảnh hướng dẫn nói **mọi người cược** đều nhận, còn Mô hình A không trả ví. Muốn trả ví thật thì là phương án riêng qua sổ cái |
| Q5 | Đám đông ảo (1106, 1955, 902) | Khuôn Rồng Hổ / Sicbo: tên kind 3, **0 dòng DB, không sổ cái**, tiền ảo trong RAM; mỗi thứ một công tắc. Cỡ đề xuất chốt bằng mô phỏng ở bước 8 | Tài Xỉu dùng quỹ thật vì cân cửa; Aviator nhà cái ôm hết nên không cần |
| Q6 | Làm đám đông cùng đợt hay sau lõi | Sau lõi | Phòng trống vẫn chơi được, lõi tiền lên trước |
| Q7 | Cổng XGame | Phương án A (§4), chạm 1 dòng `Realtime/**`, lead đọc diff | Giữ đúng tên zone, gần như không có mã mới |
| Q8 | Mất người lái giữa chuyến bay | Hoàn **mọi lệnh còn mở, kể cả có auto** (§9) | Đơn giản, giống E7, người chơi không mất tiền vì lỗi hạ tầng. Cách khác: quyết toán theo `crash_at`, nhưng khi đó người mất socket thua mà không kịp chốt |
| Q9 | Chữ từ chối | Bảng `HOP-DONG-AVIATOR.md` §9 | Người chơi thấy |

### Đã có đáp án từ mã client, không cần hỏi

- `103` "khoe" là dòng chat `Ě <hệ số> <tiền>` do server dựng từ số đã lưu; `eid 3` là `Ř <tiền>` (`HOP-DONG-AVIATOR.md` §5.7).
- Không có khoá get-bid nào ghi đè `ws_aviator`, và URL này không có token (`HOP-DONG-AVIATOR.md` §2).
- Hai ô cược, tối đa x100, 5 lông vũ, công thức hệ số.

### Agent tự chọn (kỹ thuật)

- Phần trăm nguyên, không phần nghìn: client chỉ có hai chữ số.
- Trọng tài bằng đồng hồ DB dưới `FOR SHARE`, không dùng khoá trong bộ nhớ: đúng cả khi hai màu cùng chạy.
- Mỗi chốt lời một giao dịch riêng thay vì gom vào quyết toán: `1952` phải trả số dư ngay. Đây là "tách bước" quy tắc 4 cho phép; mỗi lệnh là một nghiệp vụ tiền độc lập.
- Chưa thêm tài khoản nóng hay gom lô cho `house_capital` khi chưa có số đo.

## 13. Đụng tệp dùng chung (chỉ thêm dòng của làn)

`Platform.Core/Ledger/LedgerPrimitives.cs` (61, 18), `Platform.slnx`, `backend/Dockerfile` (COPY `Games.Aviator`), `Platform.GameHost.csproj`, `Program.cs`, `Realtime/SocketSession.cs` (một dòng, Q7), `ReconciliationReport` + `LedgerReconciler.Aviator.cs`, `GameSwitches.cs`, `HistoryRounds.cs`, `LiveMigrationTests`, `GameSwitchTests`, `GameStatusCoverageTests`, `DependencyRulesTests`, `GameRulesPurityTests`, `CLAUDE.md`, `docs/README.md`, `docs/NHAT-KY.md`. `deploy/compose.yml`, `deploy/.env.example`, `Games/Bots/BotAudience.cs`, `CrowdComposeTests` từ bước 8. Admin (`Games.tsx`, `App.tsx`, `api.ts`, `AutoLose.tsx`, `AdminGameEndpoints.cs`), `BackofficeServiceCollectionExtensions.cs`, `AdminDefinerTests` từ bước 9.

Không cần: `Caddyfile`, `caddy-selftest.sh`, get-bid, `endpoints.json`, `deploy/client/available-games.json` (506 đã có, `isEnable: true`, dòng 7).

## 14. Đám đông ảo, chat bot, top ảo (bước 8, Q5)

Chỉ để hiển thị: tên kind 3, tiền trong RAM của host. **0 dòng ở mọi bảng tiền**, không ví, không sổ cái. Tắt mặc định trong mã; bật ở `deploy/compose.yml` cùng các dòng `Crowd__Uses__506__*`. Công tắc 506 vẫn đóng nên chưa ai thấy.

### 14.1 Thành phần

| Lớp | Việc |
|---|---|
| `AviatorSunPhungCrowd` | Tên đang ở bàn khi ván mở (`CrowdNames`). Bàn không có ghế: công dụng `Seats` là **khách quen** (số cố định mọi giờ), `Guests` co theo độ đầy |
| `AviatorSunPhungVirtualPlan` | Hàm thuần: từ số ván + tên ra các lệnh ảo (ô, tiền, lúc đặt, mục tiêu rút). Mọi host, mọi màu ra giống hệt |
| `AviatorSunPhungVirtualTable` | Trí nhớ một ván: tiền khách, dòng danh sách, tổng ảo. Người kể hỏi nó có gì đến hạn |
| `AviatorSunPhungBotChatter`, `AviatorSunPhungChatComposer` | Chat của khách: gọi mục tiêu, phản ứng, câu vu vơ, khoe thắng từ ×3. Mỗi host nói với người chơi của nó |
| `AviatorSunPhungVirtualTop` | Vinh danh ảo: 20 tên một ngày, chỉ xuất hiện trong câu trả lời `1960` |

### 14.2 🔴 Đám đông không biết điểm nổ

- Mục tiêu rút của khách rút từ `(số ván, id)`, không liên quan điểm nổ. Hàm và bảng không nhận tham số nào về điểm nổ.
- Bảng chỉ được cho biết đã bay bao lâu, và chỉ từ lần đọc nói "còn bay" (`round.IsFlying`). Hết bay thì không ai rút thêm.
- Khách rút được kể **trễ `TellGrace` = 500 ms** sau khi phượng qua mục tiêu. Lần đọc nói "còn bay" tại `mục tiêu + 500 ms` nghĩa là chưa nổ tại `mục tiêu`, nếu người lái ghi nổ trong vòng 500 ms. Nhờ vậy không khung nào hiện khách rút trên điểm nổ.
- Khách có mục tiêu sát điểm nổ thì coi như không kịp. Chỉ khác về hiển thị, không ai kiểm được.
- **Giới hạn đã biết:** DB chậm khiến lệnh ghi nổ trễ hơn 500 ms thì có thể hiện một khách rút trên điểm nổ. Chỉ sai hiển thị, không đụng tiền.

Khung `1952` và `900` ghi đè vàng không kiểm `uid`, nên khách chỉ dùng `902` và `1955`.

### 14.3 Số đã chốt (đề xuất, game chưa từng đo live)

| Mục | Giá trị |
|---|---|
| Khách quen | 14 tên, ở ~14 phút |
| Khách theo độ đầy | 90 tên lúc đỉnh, ở ~6,4 phút |
| Người đua top | 20 tên/ngày; người dẫn đầu cuối ngày 20–80 triệu |
| Tỉ lệ cược | 60 % khách cược một ván; 25 % trong số đó cược cả hai ô |
| Tiền cược | Theo chip 1K–5M, nhiều nhất 10K |
| Tiền mang vào | Đều theo log 1–200 triệu |
| Mục tiêu rút | 35 % số tròn (×1,1 … ×20), còn lại đuôi dài từ ×1,05; 60 % mục tiêu ≤ ×2 |
| Bong bóng `1955` | Tối đa 2 mỗi lần kể, danh sách vẫn đủ |
| Chat | Trần 20 dòng/phút mỗi host |

Mô phỏng trên 15.000 tên và mọi dòng `Crowd` của compose, 120 lượt cách nhau 20 s (`AviatorCrowdTests.The_sizes_hold_over_the_names_production_has`):

| | Ở bàn | Người cược | Tên mới mỗi 20 s | Tiền cược một ván | Khung danh sách lớn nhất |
|---|---|---|---|---|---|
| Đỉnh (21:30) | 98 | 58 | 5,6 | 9,8 triệu | 6,7 KB |
| Đêm (05:00) | 42 | 25 | 2,0 | 4,3 triệu | 4,1 KB |

**Chủ dự án chỉnh được** sau khi xem trên client: các số ở bảng trên nằm trong `AviatorSunPhungVirtualPlan`, `AviatorSunPhungVirtualTop` và `deploy/compose.yml`.

### 14.4 Khi gộp

- Dòng `Crowd__Uses__506__*` làm tên của Rồng Hổ (507) đổi khoảng phần của 506, **một lần**, lúc deploy mang chúng lên (`CrowdNames` xếp chỗ theo gid). Tên của gid nhỏ hơn không đổi.
- `CrowdComposeTests` đếm số công tắc top ảo (giờ là 7): làn khác cũng thêm top ảo thì cộng dồn số này khi gộp.

### 14.5 Thêm vào danh sách kiểm trên client thật

12. Bảng danh sách cược có tên khách, tổng và số người tăng dần trong lúc nhận cược; bong bóng tiền bay lên trong chuyến; không khách nào có hệ số cao hơn điểm nổ của ván.
13. Tab Người trong phòng có khách với số tiền; số trang khớp số người. Xếp hạng có tên ảo cùng người thật. Chat có khách nói, dòng khoe vẽ đúng.
14. `SELECT count(*) FROM game.aviator_bet b JOIN identity.player p ON p.id = b.player_id WHERE p.kind = 3` bằng 0.

## 15. Bước 9: cần gạt điểm nổ (xong trên nhánh 2026-11-02)

Chủ dự án bảo "làm tiếp" sau khi có plan; câu 1 và 2 của plan theo đề xuất, câu 3 là làm tiếp trên nhánh. Can thiệp kết quả là tính năng hợp lệ (`TINH-NANG-CHO-PHEP.md`). Migration V202, dấu `20261101052000_AviatorLevers`. Công tắc 506 vẫn đóng.

### 15.1 Ba cần gạt

| Cần gạt | Lúc nào | Cách làm |
|---|---|---|
| Đặt điểm nổ | Ván đang nhận cược hoặc đang cất cánh | `game.admin_set_aviator_crash` ghi lệnh chờ gắn với ván, lệnh mới thay lệnh cũ. `FlyAsync` khoá dòng ván rồi đọc lệnh, nên lệnh hoặc vào kịp, hoặc thấy máy bay đã bay và đi theo nhánh đổi giữa chuyến. Lệnh của ván khác bị huỷ kèm lý do |
| Đổi giữa chuyến | Đang bay, chưa quá mốc nổ | Cùng hàm: khoá dòng `FOR UPDATE` (loại trừ với `FOR SHARE` của chốt lời và với quyết toán), đọc đồng hồ DB **sau** khi có khoá, từ chối nếu mốc mới cách hiện tại dưới 1 s. Hai chiều đều được |
| Auto thua | Lúc cất cánh, ván có người cược, trúng % của `game.result_control` | Mọi lệnh có tự chốt: nổ ngay dưới mức thấp nhất. Có lệnh bấm tay: nổ ở ×1.01. Không bao giờ cao hơn số đã rút, không dưới ×1.01 (`CrashLevers.AutoLose`). Chỉ ghi nhật ký khi thực sự đổi số |

Thứ tự ưu tiên: lệnh đặt, rồi auto thua, rồi số rút. Mọi cần gạt chỉ chạy khi đăng ký đóng (cửa lab, `IdentityOptions.RegistrationClosed`). Câu lệnh của cần gạt bị DB từ chối thì lùi về savepoint: ván bay theo số rút, ghi một dòng log lỗi, lệnh vẫn chờ.

### 15.2 🔴 Vì sao tiền vẫn đúng

- **Không ai đứng trên điểm nổ cuối:** chốt lời giữ dòng ván `FOR SHARE` và đọc điểm nổ cùng đồng hồ sau khi có khoá; hàm đổi giữ `FOR UPDATE`. Mốc mới cách hiện tại ít nhất 1 s nên cao hơn mọi hệ số đã trả. Trigger kiểm lại lần nữa (GAM02).
- **Ván đã nổ không sống lại:** quá `crash_at`, dù chưa quyết toán, hàm trả `closed` và trigger cũng chặn (GAM01). Nếu không, người vừa bị từ chối chốt lời lại chốt được.
- **Vai trò runtime không đổi được điểm nổ:** trigger chỉ mở cho `current_user = 'result_setter'`, vai trò `NOLOGIN` chủ hàm. `platform_app` vẫn chỉ ghi điểm nổ một lần lúc cất cánh.
- **Người lái không tin bộ nhớ:** mỗi nhịp 100 ms nó đọc lại ván, nên không cần thêm cơ chế đọc lại 250 ms như plan cũ. Quyết toán do câu lệnh quyết bằng đồng hồ DB, đọc đúng điểm nổ mới.
- **Người chơi không thấy gì trước khi nổ:** người kể vẫn chỉ đọc `AviatorRoundView`. Điểm nổ của ván đang bay chỉ đi qua `game.aviator_admin_table`, endpoint đó đòi Super Admin.

Không có tiền đi trong các lệnh này: đổi điểm nổ chỉ đổi lúc nào quyết toán được và ở hệ số nào.

### 15.3 Trang admin

Mục **Chỉnh cầu → Aviator** (`Aviator.tsx`): ván đang chạy, hệ số sống, điểm nổ, lệnh ví, ô đặt hoặc đổi, ô % auto thua, 60 ván gần nhất (viền đậm là có can thiệp), nhật ký cần gạt. Không dùng ảnh của client. Trang **Auto thua** chung cũng có dòng Aviator. Bảng poll 2 s: host cho 1.200 yêu cầu một phút mỗi địa chỉ (60 tới 11/12/2026), bị từ chối là bảng đứng im.

### 15.4 Giới hạn đã biết

- **Người chơi vẫn thoát được khi auto thua trúng:** bấm tay trước điểm nổ, hoặc tự hạ mức tự chốt giữa chuyến (`1953`). Đó là nước đi của chính họ, không hơn gì bấm tay. Muốn chặn hẳn thì phải nổ ở ×1.00, là cách đã không chọn.
- **Mức tự chốt ×1.01 vẫn ăn** khi auto thua trúng, vì điểm nổ không xuống dưới ×1.01.
- **SQL không ràng `crash_rate` với `crash_ms`:** đường cong nằm trong C#. Endpoint luôn tính bằng `RateCurve.MsOf`, muốn lệch phải gọi thẳng hàm bằng tài khoản `backoffice_app`.
- **Lệnh bị huỷ vì cần gạt lỗi** mang lý do "đã qua khi lệnh chưa áp" ở lần cất cánh sau; nguyên nhân thật nằm trong log của host.

### 15.5 Thêm vào danh sách kiểm trên client thật

15. Đặt điểm nổ lúc đang nhận cược: máy bay nổ đúng số đó, client không thấy gì trước khi nổ.
16. Đổi điểm nổ giữa chuyến, cả rút ngắn và kéo dài: hệ số trên client chạy liền, nổ đúng số mới; lệnh tự chốt trên mốc mới thua, dưới mốc mới ăn; đối soát sạch.
17. Auto thua 100 % với một lệnh tự chốt, rồi với một lệnh bấm tay: nổ đúng như §15.1. Trả về 0 % sau khi kiểm.

Bước 10 (hũ) viết plan riêng. Q4 vẫn có mâu thuẫn đã ghi: ảnh hướng dẫn nói mọi người cược đều nhận, còn Mô hình A không trả ví.

## 16. Kiểm trên client thật, production (2026-11-03)

Sau đợt 5 (`5fda1fb`, client `5f5803ec50b24e88` = client `main` `a2ba68c3`, vá #20), công tắc 506 do chủ dự án mở. Client thật
`https://varder4.online/` trong một Chrome riêng lái qua giao thức DevTools, chạm thật vào canvas bằng tay của `e2e/cockpit`; tài khoản
thử `e2e367364189` (player 19009, 50 triệu, đã đánh dấu thử; mật khẩu đã xoá). Đối chiếu bằng `game.aviator_bet`, sổ cái, `reconcile`.

| # | Kết quả |
|---|---|
| 1 | Đạt: `/ws/dual?token=…`, khung đầu `[1,"XGame",…]`, không có `khong-cau-hinh.invalid` |
| 2 | Đạt một phần: `#sid`, dải lịch sử hệ số, số dư khớp sổ. Đồng hồ đếm ngược 8 s chưa đọc được trên màn hình |
| 3 | Đạt hai ô, tiền riêng (`900` hai lần). "All in" trên 100 triệu **chưa thử**: tài khoản có 50 triệu |
| 4 | Đạt: thiên thạch bay qua, làn đổi (`cL`/`aL` 1–3), hệ số khớp đường cong (×2,40 ở 15,15 s; ×2,77 ở 17,60 s). Số lông vũ mỗi ván chưa đếm |
| 5 | Đạt: rút tay ×2,40 và ×1,10, `wm` và số dư khớp `game.aviator_bet` và sổ cái |
| 6 | Đạt: tự chốt ×1,50, đóng trang lúc cất cánh, ván #24 nổ ×2,03, trả đúng 15.000; mở lại, tab Lịch sử có dòng |
| 7 | Đạt: ván #13 nổ ×1,04, hai ô thua, tab Lịch sử có hai dòng ×0 |
| 8 | Đạt: Khoe gửi `103`, server phát `Ě 1.10 5500`; gõ tay `Ě 9.99 99000` không được phát lại |
| 9 | Đạt: Người trong phòng (`1106`), Xếp hạng (`1960`), Lịch sử hũ rỗng (`1963`), Hướng dẫn mở, Thoát gửi `1951` và về sảnh |
| 10 | **Chưa chạy**: đóng công tắc đang có người chơi là việc của chủ dự án |
| 11 | `reconcile` sạch; 0 dòng Error trong 40 phút. `aviator.cashout.latency` là histogram, không nằm trong dòng `Realtime metrics` nên không đọc được từ log |
| 12 | Đạt: danh sách cược, bong bóng tiền; 5 ván đo được, khách rút cao nhất luôn dưới điểm nổ |
| 13 | Đạt: Người trong phòng có khách và tiền, số trang tính từ `ruc` (112 người, 13 trang), xếp hạng có tên ảo, dòng khoe của khách vẽ đúng |
| 14 | Đạt: 0 |
| 15 | Đạt: ván #42 rút ×1,25, đặt ×2,77, nổ ×2,77; không khung nào trước lúc nổ chứa điểm nổ; tự chốt ×2 ăn, ×4 thua |
| 16 | Đạt hai chiều: #45 ×9 → ×2,20 giữa chuyến (×1,80 ăn, ×2,50 thua); #47 ×1,50 → ×3 (cả hai ăn); hệ số trên màn hình chạy liền, không lùi |
| 17 | Đạt với lệnh bấm tay: #57 rút ×1,82, auto thua hạ ×1,01, nhật ký `kind 3`. Với lệnh có tự chốt chưa thấy trên production: ba ván rút sẵn dưới mức (×1,23, ×1,00, ×1,20), không có gì để hạ. Trường hợp này có test PostgreSQL. Auto thua trả về 0 % |

**Điều thấy được, không phải lỗi tiền:** khi nhận khung nổ, client phóng thiên thạch vào phượng và chỉ dừng hệ số khi thiên thạch tới
(`AviatorGamePlay.ts:217-222` → `endFlying` → `stopRate`), nên số trên màn hình còn leo một lúc sau điểm nổ (ván ×46,59: thấy ×47,4 rồi
×48,01). Server gửi khung nổ sau `COMMIT` (§8.3) nên không thể gửi sớm hơn mà không lộ điểm nổ. Dải lịch sử và tiền dùng điểm nổ thật. Muốn
số dừng đúng điểm nổ thì phải vá client cho nhãn nhảy về `aM` của khung nổ: việc người chơi thấy, cần chủ dự án quyết.

**2026-11-05:** chủ dự án: "nếu là điều đáng sửa thì nên sửa" ⇒ vá client #24 (`VA-CLIENT.md`): khung nổ chốt nhãn ở `aM` của nó và
ngừng đếm; phượng và thiên thạch diễn như cũ.

## 17. Bước 10: hũ (Mô hình A bản 2, `THIET-KE-HU.md`)

Chủ dự án (2026-11-05): "đọc [THIẾT KẾ HŨ] và làm hũ". Khung chung: `THIET-KE-HU.md` (hũ ảo, chỉ nổ khi admin đặt, chia cho mọi người
cược theo tiền cược, người thật nhận xu thật qua sổ cái). Mục này là phần riêng của Aviator. Migration V203, dấu
`20261105160000_AviatorJackpot`.

### 17.1 Luật, rút từ client

| Điều | Nguồn |
|---|---|
| Đủ 5 lông vũ (`914 bId 1`; `bId 4`, `5` không tính) trong một phiên ⇒ client tự chạy hoạt cảnh hũ ở lông thứ 5 | GP:229-240, JO:193-221 |
| Lúc `907`, phiên có đủ 5 lông: lệnh **chưa chốt** hiện thắng `round(cược × hệ số cuối)`; nghỉ thêm `tfjp` (mặc định 7 s); ô lịch sử có nền hũ | GP:163-173, BD:562-582, DM:254-259 |
| `908 {Jws:[{uid, jW}], ps:[{uid, m}]}` sau `907`, trước ván kế: `jW` của mình hiện "+…" và nút "Khoe JP"; `m` của mình là số dư (đặt thẳng, không cộng) | CT:253-261, JO:138-155, DM:168-181 |
| `207 {ba}`: số hũ, client không hỏi; mỗi lần nhận chạy số 3 s (8 s sau một lần nổ) nên gửi thưa | DM:227-231, GPP:378-386 |
| `1963 {limit, skip}` → `{count, items:[{jackpotValue, T, jackpotResult, sid, wns:[{wm, dn, bA}]}]}`, trang 5 dòng | JH:145-188, JHI:96, JHD:103 |
| Chia: "Thưởng Hũ = Cược của bạn / Tổng cược × Số tiền hũ"; "tất cả người chơi tham gia đặt cược phiên đó" | `HOP-DONG-AVIATOR.md` §8 |

### 17.2 Quyết định (đề xuất của làn, chủ dự án đổi được)

| # | Điều | Đề xuất | Vì sao |
|---|---|---|---|
| J1 | Mầm · góp · trần | 50.000.000 · 650 phần vạn · không trần | Số chủ dự án chốt cho Rồng Hổ (Q7, 2026-10-29) và Bầu Cua Lộc Thú. Đổi bằng một câu `UPDATE game.jackpot_pool` |
| J2 | Cửa nổ | Một cửa, `gate 0` = mọi cược của phiên, cả hai ô; một người một suất theo tổng cược | Luật client (`THIET-KE-HU.md` §5) |
| J3 | Lúc quyết | Lúc cất cánh (`FlyAsync`, dòng ván `FOR UPDATE`, cược đã đóng): chỉnh cầu > nổ hũ > auto thua (`THIET-KE-HU.md` §7). Lệnh đặt điểm nổ áp ở ván đó ⇒ lệnh nổ huỷ; lệnh sắp nổ ⇒ auto thua không chạy | Cất cánh là nơi cần gạt chạy và điểm nổ được ghi |
| J4 | Bầu trời ván nổ | `SunPhungFlightScript.Of(seed, jackpot: true)`: đúng 5 lông trong 7 khoảnh khắc đầu (lông thứ 5 trước giây ~17,5), không hơn. Ván thường giữ nguyên, tối đa 4 | Hàm vẫn không nhận điểm nổ |
| J5 | Điểm nổ ván nổ | `max(số rút, sàn)`, sàn = hệ số tại lông thứ 5 + 3 s, cộng 0,01 | Hoạt cảnh hũ (lông bay 1,5 s, vào ô 0,3 s) luôn chạy khi phượng còn sống |
| J6 | Lệnh chưa chốt lúc nổ, ván nổ | **Thắng ở đúng điểm nổ**, trả trong giao dịch quyết toán ván (cột `aviator_bet.jackpot`) | Client vẽ chúng thắng (BD:562-582); không trả thì màn hình hiện tiền không có thật |
| J7 | Nghỉ sau ván nổ | `rest_ms` + 7.000, ghi lúc cất cánh; `202` gửi `tfjp` 7.000 | Client đếm `tFS + tfjp` sau `907` (GP:165); `904` tới sớm thì cắt mất hoạt cảnh và nhãn hũ (JO:173-177) |
| J8 | Đổi điểm nổ giữa chuyến, ván nổ | Từ chối (`jackpot`) | Rút ngắn qua lông thứ 5 thì client không thấy hũ mà tiền đã chia |
| J9 | Lộ thông tin | Ván nổ chỉ lộ qua khung ai cũng thấy: đủ 5 lông (hay 4 lông rất sớm) là ván nổ, lệnh chưa chốt sẽ thắng ở điểm nổ, phượng còn bay ít nhất 3 s. Người thấy thế sẽ giữ lệnh, kể cả bỏ tự chốt, tới điểm nổ: đó là luật client, không phải lỗ hổng. Không lộ sớm hơn: hai tuyến sảnh chung không liệt kê Aviator (§17.4). Không lộ điểm nổ | §8.3; soát 2026-11-05 |

### 17.3 Tiền

- **Phần người thật:** `JackpotStore.PayWalletSharesAsync` (giao dịch riêng, tham chiếu `JackpotPop` 24, khoá `jackpot:pop:<id>`),
  gọi **trước** giao dịch quyết toán ván (`SettleAsync`) và trước giao dịch huỷ-hoàn của ván đã bay (`VoidAsync`): ván đã khoá luôn trả
  phần này đúng một lần, kể cả khi người lái chết giữa chuyến.
- **Lệnh chưa chốt của ván nổ:** trong cùng giao dịch quyết toán, như lệnh tự chốt: `−stake escrow`, `+won` ví, phần còn lại từ
  `house_capital`; `cash_rate = crash_rate`, `won = floor(stake × crash_rate / 100)`, `auto = false`, `jackpot = true`. Ván nổ không có
  lệnh thua.
- **Trigger (chỉ khẳng định):** `jackpot` của ván chỉ ghi ở bước cất cánh, cùng `rest_ms` dài thêm (tối đa 1 phút), và **đúng khi lần
  nổ của chính ván đó đã ghi trạng thái nổ trong cùng giao dịch**; lệnh `jackpot = true` chỉ ở ván `jackpot`, đã quyết toán, đúng điểm
  nổ. Vai trò runtime không bật được `jackpot` cho một lệnh ở ván thường, cũng không cho một ván mà không ai hẹn nổ.
- **Đóng khi hỏng:** bàn ảo trên host đang lái chưa hiện hết lượt nhận cược của ván (người kể bị trễ) ⇒ cất cánh không quyết lệnh nổ, hũ
  không cộng ván đó, lệnh bị huỷ ở lần cất cánh sau — không chia phần của khách ảo cho người thật. Cần gạt bị DB từ chối ⇒ cũng không
  quyết (có thể đã che một điểm nổ admin đặt). Câu lệnh của hũ bị từ chối, hay phép kiểm của lõi ném lỗi ⇒ ghi log Error, ván bay không
  có hũ (không ném lỗi, nếu không người lái thử lại mãi).
- **Đối soát:** sửa `AviatorCashOutIsWithinTheFlight` theo luật mới; thêm "ván nổ không có lệnh thua" và "mọi người thật cược ván nổ có
  đúng một suất, `stake` = tổng cược" (khuôn Rồng Hổ). Ba phép chung của `LedgerReconciler.Jackpot.cs` đã có.

### 17.4 Khung dây (chỉ sau khi đã xảy ra)

- `207`: người kể đọc hũ ở đầu mỗi ván (lúc nhận cược, trước khi cất cánh cộng phần góp) và sau mỗi `907`; vào bàn nhận số người kể đã
  nói lần cuối, không đọc mới, nên người vào giữa chuyến của ván nổ không thấy hũ về mầm sớm.
- `908` sau `907` của ván nổ: `Jws` mọi suất (khách ảo và người thật); `ps` chỉ gửi đúng người, số dư đọc sau quyết toán.
- `1963`: chỉ lần nổ của ván đã kết (quyết toán hoặc huỷ-hoàn): lần nổ của ván đang bay **không** hiện, vì nó đã có từ lúc cất cánh.
- 🔴 Hai tuyến sảnh chung của API (`PublicJackpots.PoppedBeforeTheResult`):
  - `jackpot/all` (không cần đăng nhập; client đọc **một lần lúc khởi động** cho nhãn số dưới biểu tượng game,
    `BEConfigLoaderView.ts:462-473` → `FullScreenGameItemView.ts:180-186`) liệt kê Aviator với **số hũ như game đã kể**
    (`AviatorHistoryStore.ReadShownPoolAsync`, một câu lệnh): khi một ván nổ hũ còn bay, nó trả số tiền ván đó đã nổ — đúng số hũ lúc
    cất cánh nếu ván không nổ — chứ không phải mầm; ván kết thúc rồi mới hiện số thật.
  - `fetchCardGameJackpot` (lịch sử chung của lõi, không lọc ván đã kết, mang điểm nổ trong `results`) **không** liệt kê Aviator;
    client Aviator đọc lịch sử hũ qua `1963`.
  - Lịch sử: soát đối kháng 2026-11-05 bắt chỗ lộ ⇒ lúc đầu bỏ Aviator khỏi cả hai tuyến; chủ dự án báo nhãn sảnh hiện 0 ⇒ tối
    2026-11-05 đổi `jackpot/all` sang "số đã kể".
- Lệnh trả vì ván nổ không gửi `1952`/`1955` (client tự vẽ lúc `907`); danh sách `902` hiện chúng thắng ở điểm nổ. Khách ảo chưa rút
  của ván nổ cũng hiện thắng ở điểm nổ (chỉ hiển thị).

### 17.5 Admin và vận hành

- Worker `jackpot-pop 506 --gate 0`, `jackpot-status 506`; trang **Chỉnh cầu → Aviator** (bản 2, §18): số hũ, nút "Nổ hũ ván này" (ván
  đang nhận cược), lệnh đang chờ và kết cục (lý do khi huỷ), các lần nổ gần nhất.
- Hũ bật bằng `Jackpot__Games__506__Enabled` ở `deploy/compose.yml` (chốt an toàn `THIET-KE-HU.md` §11: cần cả đăng ký đóng).
- Chưa làm: biểu tượng hũ ở sảnh (`317`), như mọi game hũ khác.

### 17.6 Plan

| # | Bước | Verify | Đột biến (phải đỏ) |
|---|---|---|---|
| 1 | Luật thuần: `SunPhungFlightScript` ván nổ, `SunPhungJackpotFlight` (sàn), `RoundRules.Crash` ván nổ | Vét seed: ván nổ đúng 5 lông trước ~17,5 s; ván thường như cũ từng khoảnh khắc; sàn ≥ lông 5 + 3 s | J-M1 ván thường có lông thứ 5 |
| 2 | V203 + EF | `LiveMigrationTests`; PG: trigger chặn `jackpot` ở ván thường | J-M2 trigger cho lệnh `jackpot` ở ván thường |
| 3 | Kho ván: cất cánh, quyết toán, huỷ-hoàn, lịch sử hũ; asker; admin; đối soát | PG thật: nổ có cược ví (suất trả, lệnh mở thắng), gửi lại cùng khoá, chết giữa cất cánh và quyết toán, huỷ-hoàn sau khi bay vẫn trả suất; đối soát sạch | J-M3 quyết toán không trả suất · J-M4 huỷ-hoàn không trả suất · J-M5 lịch sử hiện lần nổ của ván đang bay |
| 4 | Host: người lái, người kể, bàn ảo, `1963` | Socket thật cả hai mã hoá: `207` lúc vào, 5 lông, `907`, `908` có `ps` đúng người, `1963` | J-M6 người kể gửi `908` trước `COMMIT` quyết toán |
| 5 | Trang admin | Bấm thật cục bộ | |

**Trạng thái 2026-11-05:** bước 1–5 xong trên nhánh, chờ lead gộp + deploy (migration V203). Kết quả test và đột biến: `NHAT-KY.md`.
Bước 5 chỉ kiểm kiểu (`tsc`), chưa bấm thật: trang gọi đúng endpoint `jackpot-pop` có sẵn (gate 0), hàm SQL có test PostgreSQL.

### 17.7 Thêm vào danh sách kiểm trên client thật

18. Bấm "Nổ hũ ván này" lúc đang nhận cược, đặt một lệnh không tự chốt: đúng 5 lông bay vào ô hũ, hoạt cảnh hũ chạy khi phượng còn bay;
    nổ không sớm hơn lông thứ 5 + 3 s; lúc kết ván lệnh hiện thắng ở điểm nổ; `+…` hũ và nút "Khoe JP" hiện; số dư khớp sổ (suất +
    tiền thắng); ô lịch sử có nền hũ; số hũ về mầm; tab Lịch sử hũ có dòng với tên mình và tiền cược.
19. Ván sau ván nổ mở trễ thêm 7 s (hoạt cảnh hũ không bị cắt).
20. `reconcile` sạch; `SELECT count(*) FROM ledger.transaction WHERE reference_kind = 24` tăng đúng 1.
21. Tải lại sảnh: nhãn dưới biểu tượng Sun Phụng hiện số hũ (không còn 0); tải lại giữa chuyến của ván nổ: vẫn hiện số trước khi nổ.

## 18. Trang admin bản 2 (2026-11-05)

Chủ dự án: trang chỉnh cầu "đơn sơ quá", cần hiện đại, đầy đủ, dùng ảnh client; người cược phải hiện rõ ai, tiền, lãi lỗ.

### 18.1 Trang có gì (từ trên xuống)

- **Sân khấu** theo kiểu game: trời đỏ, núi, núi lửa, mây của client (trôi chậm; tắt khi máy đặt giảm chuyển động); số ván, trạng thái,
  hệ số lớn tô theo **màu của client** (`AviatorHelper.getColorByRate`: trắng < 1,5 · xanh lá < 3 · xanh dương < 7 · tím < 10 · đỏ < 20
  · hồng < 35 · vàng); đồ thị đường bay của ván (lông lửa ở đầu đường) với **vạch điểm nổ admin thấy, người chơi không**; lúc nhận cược
  thì đếm ngược tới cất cánh; 6 ô số (người chơi, tổng cược, còn trên máy bay, đã trả, nhà cái ván này hoặc "nếu nổ ngay", tự chốt thấp
  nhất); dải cầu 24 ván, bấm một ván để mở chi tiết.
- **Ba cần gạt**: điểm nổ (nút chọn nhanh ×1,01…×50, mốc thấp hơn mức đặt được giữa chuyến thì mờ), auto thua (thanh kéo + nút
  0/10/25/50/100 %), hũ (số hũ, dòng chữ "Phụng lấy đủ 5 lông thì nổ hũ" của client, 5 ô lông sáng khi ván đang chạy là ván nổ, nút
  "Nổ hũ ván này").
- **Người cược ván này**: một dòng một người (avatar như game chọn theo id, tên, tài khoản, nhãn USER/TEST/VIP/BOT…); từng ô cược (tiền,
  tự chốt hay tay, đã đặt / đang bay "chốt lúc này được …" / tự chốt / chốt tay / thắng nhờ hũ / thua / hoàn); tổng cược, nhận, phần hũ,
  **lãi lỗ** (≈ khi còn lệnh trên máy bay, tính ở hệ số đang bay); dòng tổng.
- **Hôm nay** (từ 00:00 giờ Việt Nam, do admin tính bằng lịch nghiệp vụ, CLAUDE.md quy tắc 14): **nhà cái lãi lỗ** = cược − trả − hũ
  người thật; ván đã chạy, ván có người cược, người chơi, thắng/thua, tổng cược (hoàn tính riêng), trả thưởng, hũ, can thiệp, auto thua;
  **đường lãi lỗ cộng dồn của nhà cái** qua từng ván có người cược (một đường, mốc 0, rê chuột/phím mũi tên xem từng ván, có "Xem dạng
  bảng"); **bảng người chơi hôm nay** (huy hiệu hạng 1–3 của client, ván, thắng/thua, cược, nhận, hũ, lãi lỗ, chốt cao nhất, lần cuối;
  bấm tiêu đề cột để sắp xếp).
- **Lịch sử ván** (60 ván, lọc: tất cả / có người cược / có can thiệp / nổ hũ): điểm nổ, người, cược, trả, hũ, nhà cái, dấu; bấm một
  ván ⇒ **ngăn chi tiết** bên phải: số tiền, từng người cược và lãi lỗ, cần gạt của ván, lần nổ hũ.
- **Nhật ký cần gạt** và **các lần hẹn nổ hũ** (bấm số ván để mở chi tiết).

Lãi lỗ hai phía, ghi rõ trên nhãn: "Lãi / lỗ" của người chơi = nhận + hũ − cược; "Nhà cái" = cược − nhận − hũ người thật. Khách ảo
không có dòng DB nên không có trên trang (chỉ hiển thị trong game).

### 18.2 Dữ liệu (V204, `20261105200000_AviatorAdminBoard`, chỉ đọc)

- `game.aviator_admin_table` thay (cùng chữ ký): mỗi lệnh thêm `playerId`, nhãn hiệu lực `coalesce(label, kind)`, giờ đặt/chốt; `shares`
  của ván (phần người thật); lịch sử thêm số người, hũ đã trả, giờ kết.
- `game.aviator_admin_day(gid, since)`: ván đã kết từ `since` (chỉ mục `ix_aviator_round_ended`): tổng, từng người (tối đa 200), các ván có
  người cược (tối đa 500, cho đường cộng dồn). Lệnh hoàn không vào cược hay trả, đếm riêng.
- `game.aviator_admin_round(gid, gn)`: một ván: lệnh + người, phần hũ, cần gạt, lần nổ; không có ván ⇒ NULL ⇒ 404.
- Cả ba `SECURITY DEFINER` của `admin_board_reader`, EXECUTE chỉ cho `backoffice_app`; endpoint `aviator-day`, `aviator-round/{gn}` chỉ
  superadmin (như bảng: thấy điểm nổ trước khi nổ). Trang đọc bảng 2 s/lần, ngày 15 s/lần và khi có ván mới kết (dưới trần 60 yêu
  cầu/phút).

### 18.3 Ảnh và màu

- 40 ảnh chép nguyên byte từ client vào `Platform.Admin/web/public/aviator/` (nguồn, cỡ, sha256: `SOURCES.md` ở đó); không ảnh nào in
  thương hiệu nhà vận hành cũ.
- Đường cộng dồn: một màu vàng `#c4831f`, qua bộ kiểm bảng màu (dải sáng, độ bão hoà, tương phản ≥ 3:1 trên nền `#160a0e`); lãi xanh /
  lỗ đỏ luôn kèm dấu +/−.

### 18.4 Đã kiểm

- PostgreSQL thật: bài `The_admin_board_day_and_round_show_who_bet_what_each_won_and_the_jackpot_share` (ván nổ hũ có người thật: bảng,
  ngày, ván, ván không có ⇒ NULL) chạy bằng vai `backoffice_app` nên thiếu quyền là đỏ; `AdminDefinerTests` (chủ hàm), `LiveMigrationTests`.
- Giao diện: `tsc` + `vite build` sạch; xem bằng Chrome trên dữ liệu giả cục bộ ở 1440 px và 390 px (khung 390 px), ngăn chi tiết ván.
  Chưa xem trên production.
