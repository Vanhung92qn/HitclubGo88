# Thiết kế — SUN RỒNG (gid 501, bánh xe Long Nguyên)
Ngày: 2026-11-05 · Trạng thái: 🟢 HIỆN HÀNH — thiết kế server và plan của làn `game/sunrong`; chủ dự án duyệt theo đề xuất 2026-11-05 (plan §12, Q1–Q8 §13), đang làm theo §12.

Hợp đồng dây: `HOP-DONG-SUN-RONG.md`. Khuôn: Aviator (`THIET-KE-AVIATOR.md`: zone `XGame`, `IDualGame`), Rồng Hổ
(`THIET-KE-RONG-HO.md`: ván cược nhiều cửa, ký quỹ ván, cần gạt phiên đang chạy, bàn ảo, chat), hũ `THIET-KE-HU.md` (Mô hình A bản 2),
can thiệp `THIET-KE-ADMIN-CAN-THIEP.md`, bot `THIET-KE-BOT-CHUNG.md` §3.1. Chính sách can thiệp: `TINH-NANG-CHO-PHEP.md`.

Mục lục: 0 Tóm tắt · 1 Phạm vi · 2 Kiến trúc · 3 Luật thuần · 4 Cổng XGame và địa chỉ · 5 Lược đồ · 6 Đường tiền · 7 Người lái,
người kể · 8 Host chết · 9 Can thiệp · 10 Hũ · 11 Bàn ảo, chat, top ảo · 12 Plan · 13 Câu hỏi · 14 Đụng tệp dùng chung

## 0. Tóm tắt

Game nhà cái: bánh xe 38 ô, 7 màu ngọc. Người chơi cược màu trong lúc đếm ngược; bánh xe quay ~28 s; màu dừng trả theo bảng của ảnh
hướng dẫn (Vàng, Hồng 1:36 … Trắng 1:2, gồm vốn). Một slot 3 viên quay cùng bánh xe: 3 viên cùng màu bánh xe là nổ hũ.

Năm điều định hình thiết kế, đều rút từ mã client:

1. **Cắm như Aviator, không đụng `Realtime/**`, không vá socket client.** Zone `XGame` đã về chỗ Dual (`SocketSession.cs:318-323`);
   Sun Rồng thêm một `IDualGame` (`DragonWheelPlugin`, gid 501). Client đọc URL từ get-bid `dragon_ball_ws_url` và sảnh đã gắn token:
   chỉ đổi một dòng server từ `/ws/dragonball` (không ai phục vụ) sang `/ws/dual`.
2. **Kết quả chốt lúc đóng cược, trong DB.** Cột kết quả `NULL` tới bước đóng (CHECK), ghi đúng một lần trong giao dịch đóng (RNG mật
   mã, rồi cần gạt). `1962` (ô kết quả, khung đầu tiên client biết) chỉ gửi sau `COMMIT` đóng; viên hũ chỉ đi trong `1956`.
3. **Tiền khuôn Rồng Hổ:** ký quỹ theo ván, quyết toán MỘT giao dịch lúc bánh xe dừng, huỷ-hoàn ván chưa đóng.
4. **Mỗi lệnh cược một giao dịch (khuôn Aviator)**, lô "Đặt lại / X2" là một giao dịch tất cả hoặc không.
5. **Hũ Mô hình A bản 2**: ảnh hướng dẫn in đúng công thức chia của nó ("Cược của bạn ở cửa nổ / TỔNG CƯỢC của cửa nổ × Số tiền hũ").

## 1. Phạm vi

- **Làm:** bundle `superdragonball`, gid 501. Một bản ⇒ mã ở tầng họ `SunRong` (CLAUDE.md "họ game và bản game"); bảng có
  `game_id`, tầng họ không ghi cứng gid.
- **Làm sau lõi, theo thứ tự:** chỉnh cầu + auto thua (bước 7) → hũ (bước 8) → bàn ảo + chat + top ảo nếu chủ dự án duyệt (bước 9).
- **Không làm:** Dragon Ball 219 (Mini Slot, đã live); gộp `main`, deploy, mở công tắc, phát hành client (việc của lead).

## 2. Kiến trúc

| Tầng | Chỗ | Nội dung |
|---|---|---|
| Luật thuần | `backend/src/Games.SunRong` (mới) | `Gem`, `Wheel`, `Paytable`, `StopStyle`, `JackpotGems`, `Spin`, `RoundRules`, `BetAdmission`, `RoundSchedule`, `AutoLose`. Không I/O, không đồng hồ, RNG tiêm (`IRandomSource`) |
| Giao thức | `Platform.Protocol/SunRong/` | `SunRongWire` (plugin, lệnh, chip, bảng tỷ lệ), `SunRongFrames` (mọi khung qua `DualFrames.Extension(501, …)`) |
| Lưu ván + sổ | `Platform.Infrastructure/Games/SunRong/` | `ISunRongRoundStore`, `SunRongRoundStore`, `SunRongHistoryStore`, `SunRongRecords` |
| Host | `Platform.GameHost/Games/SunRong/` | `SunRongXGame : IDualGame`, các lệnh, `SunRongDriver`, `SunRongNarrator`, `SunRongWatcher`, `SunRongHosting`, `SunRongServiceCollectionExtensions` |
| Đối soát | `LedgerReconciler.SunRong.cs` | §6.6 |
| Admin (bước 7) | `Backoffice/SunRongResultAdmin.cs`, `Platform.Admin` | Endpoint + trang `SunRong.tsx` |

## 3. Luật thuần (`Games.SunRong`)

Tiền `long`. Tỷ lệ là số nguyên "trả N lần cược, gồm vốn".

### 3.1 `Gem` — cửa cược

Tên trên dây (`eid`, `result`, `odds.name`, viên hũ) chép đúng chữ client: `YELLOW, PINK, RED, PURPLE, BLUE, GREEN, WHITE`
(prefab `entry_name`; VC:996-1013). Mã trong DB theo thứ tự bảng ảnh hướng dẫn: Vàng 1 · Hồng 2 · Đỏ 3 · Tím 4 · Lam 5 · Lục 6 · Trắng 7.

### 3.2 `Wheel` và `Paytable`

- 38 ô, bảng ô → màu ở `HOP-DONG-SUN-RONG.md` §6.1 (đo từ `wheel.png` + prefab). `Wheel.GemAt(segment)`, `Wheel.SegmentsOf(gem)`.
- `Paytable.ReturnMultiple`: Vàng 36 · Hồng 36 · Đỏ 18 · Tím 12 · Lam 9 · Lục 4 · Trắng 2 (Q1).
- RTP mọi màu = số ô × tỷ lệ / 38 = **36/38 ≈ 94,74 %**, kiểm bằng phân số, không số thực.

### 3.3 `Spin` — một lần quay

- Ô rút đều trong 38 bằng `IRandomSource` (production: `RandomNumberGenerator`).
- `StopStyle` (dây `anim`) rút đều trong **1–13, 16–19**: chỉ là hình (hợp đồng §6.2). 14 dừng đúng trên chốt, 15 dừng ở ô bên cạnh
  với kim bị chốt đẩy sang: chỉ thêm sau khi xem trên client thật.
- `JackpotGems`: ván thường rút đều trong 7³ − 7 = 336 bộ **không có 3 viên giống nhau** (kể cả khác màu bánh xe, cho khỏi lẫn với
  ván nổ); ván nổ = 3 viên màu nổ.

### 3.4 `RoundRules`, `BetAdmission`, `AutoLose`

- `RoundRules.Settle(lines, gem)`: mỗi người `returned = Σ cược màu gem × ReturnMultiple(gem)`; `HouseNet = Σ cược − Σ returned`.
- `BetAdmission` (Q3): màu hợp lệ; số nguyên ≥ 1.000; tổng của người đó ở màu đó trong ván ≤ trần; ≤ 2^53 − 1. Lô: mọi dòng hợp lệ.
- `AutoLose.Worst(lines, random)`: màu có `HouseNet` lớn nhất trên 7 màu; bằng nhau thì rút một ô trong các ô của những màu đó (giữ
  tần suất tự nhiên); rồi một ô của màu được chọn.

### 3.5 `RoundSchedule` (Q2)

| Bước | Sau bước trước | Khung |
|---|---|---|
| Mở ván, nhận cược | — | `1955` |
| Đóng cược, chốt kết quả | 25 s | `1962` sau `COMMIT` |
| Bánh xe dừng, quyết toán | 1 s + 27 s (kiểu 1–9) hoặc 24,5 s (kiểu 10–19) + 0,5 s | `1956` sau `COMMIT` |
| Ván kế | 7 s (ván nổ hũ thêm 10 s) | `1955` |

≈ 60 s một ván. Lịch chép vào dòng ván lúc mở; `settles_at`, `ends_at` được ghi lại **một lần** ở bước đóng (kiểu dừng và hũ đã biết
lúc đó), trigger giới hạn khoảng.

## 4. Cổng XGame và địa chỉ

- `SunRongXGame : IDualGame`: `GameId = 501`, `Plugins = ["DragonWheelPlugin"]`; `DualGateway` từ chối khởi động nếu trùng gid/plugin
  với Aviator (506) hay game Dual khác. Mọi lệnh `RequiresLogin`.

| Lệnh | Hàng đợi | Ngân sách |
|---|---|---|
| 1950 vào phòng | Ordered | 3, rồi 1 / 2 s mỗi socket |
| 1951 rời | Ordered | — |
| 1952 cược, 1953 lô | Ordered | 10, rồi 1 / 100 ms mỗi **người**; vượt ⇒ "Thao tác quá nhanh, vui lòng thử lại." |
| 1954, 1959, 1960, 1963, 1968 | Ordered | 5, rồi 1 / 250 ms mỗi người |
| 1958 chat | Droppable | 3, rồi 1 / 2 s mỗi người; vượt ⇒ "Bạn không thể spam chat" |

- **get-bid:** `ClientConfigEndpoints.cs:212` `"/ws/dragonball"` → `"/ws/dual"`, sửa `BootRouteGoldenTests.cs:56`. Không đổi Caddy
  (`/ws/*` đã về gamehost), `endpoints.json`, `Realtime/**`. Không khung `100` ⇒ không cần ngoại lệ L7 như Aviator.
- **Công tắc đóng:** client không có màn bảo trì ⇒ `1950` trả ảnh chụp ván cuối (không đếm ngược) + `1` "Sun Rồng đang bảo trì, vui
  lòng quay lại sau"; cược bị từ chối vì không có ván mở. Đóng giữa ván: ván chạy hết, sau `1956` người kể gửi dòng bảo trì một lần.

## 5. Lược đồ (V230–V235; dấu EF `20261106090000`–`093000`, rồi `20261108010000`–`011000`; đổi lúc gộp `origin/main` 2026-11-06: phải sau mọi migration đã lên prod (`20261106080000_BigSlotThuyCung`), tiền tố riêng của làn, ngoài dải `0605xxxx` của Xì Hoàng Gia)

### 5.1 V230 `sunrong` (`20261106090000_SunRong`) — khuôn V100 Rồng Hổ

**`game.sunrong_round`** — khoá chính `id`, `UNIQUE(game_id, gn)`, một ván sống mỗi game (chỉ mục từng phần `status IN (1, 2, 5)`).

| Cột | Ghi chú |
|---|---|
| `status` | 1 Open · 2 Closed (đang quay) · 3 Settled · 4 Voided · 5 Voiding — cùng mã mọi game, nên P7b và game-probe đọc như thường |
| `min_stake`, `max_stake` | Chép lúc mở (Q3) |
| `opens_at`, `closes_at`, `settles_at`, `ends_at` | Lịch §3.5 |
| `closed_at`, `settled_at`, `voided_at` | Mốc DB |
| `segment`, `gem`, `stop_style`, `gems`, `jackpot`, `source` | **Kết quả: `NULL` khi status 1, 5, 4.** Ghi một lần ở bước 1→2. `source`: 1 RNG · 2 chỉnh cầu · 3 auto thua · 4 nổ hũ |

CHECK: `gem` là màu của `segment` (hàm SQL bất biến từ bảng §3.2); `jackpot` ⇔ 3 viên bằng `gem`; ván thường không có 3 viên giống;
`stop_style` trong tập §3.3. Trigger **chỉ khẳng định** (không tác dụng phụ): bước hợp lệ 1→2→3, 1→5→4; kết quả, `settles_at`, `ends_at`
chỉ đổi ở bước 1→2 và trong khoảng; sau đó không đổi.

**`game.sunrong_round_player`** (`round_id`, `player_id`): `stake` (chỉ tăng khi ván mở), `returned` (ghi một lần ở 2→3), `first_bet_at`.
**`game.sunrong_round_gate`** (`round_id`, `gate`): tổng tiền **thật** mỗi màu. **`game.sunrong_bet`**: `request_id`, `round_id`,
`player_id`, `login_id`, `gate`, `amount`, `placed_at`; `UNIQUE(request_id, gate)`; trigger: ván phải còn mở.

**Sổ cái:** `AccountKind.SunRongRoundEscrow = 63` (`sun_rong_round_escrow`, không âm), `LedgerReferenceKind.SunRongRound = 20`. Dùng lại
giao dịch `Bet 20 / Settle 21 / VoidRefund 22`.

**Khác:** `game.lease (501)`, `game.game_switch (501, ĐÓNG)`, quyền `platform_app` theo cột, dòng `game.jackpot_pool (501)` (Q4; có từ
lõi vì `1956` luôn phải mang số hũ, hợp đồng §8).

### 5.2 Các migration sau

| Số | Tên | Nội dung |
|---|---|---|
| V231 | `sunrong_compaction` (`…091000`) | Năm hàm nén P7b dựng lại từ định nghĩa mới nhất trên `origin/main` (V251 của Xèng, mang X2 và lượt quay của V221, Keno của V241) + tham chiếu 20; nhánh `report.round_positions` |
| V232 | `sunrong_levers` (`…092000`) | `game.sunrong_result_override`, `game.admin_set_sunrong_result` (thuộc `result_setter`), `game.sunrong_admin_table` (thuộc `admin_board_reader`) |
| V233 | `sunrong_jackpot` (`…093000`) | `game.admin_ask_sunrong_jackpot` (thuộc `jackpot_asker`), trigger GAM02 khẳng định lần nổ 501 ở cửa 1–7 |
| V234 | `sunrong_admin_board` (`20261108010000`) | Trang admin bản 2 (§9.2): `game.sunrong_admin_table` thay, `game.sunrong_admin_day`, `game.sunrong_admin_round` (thuộc `admin_board_reader`), `game.sunrong_admin_players` (quyền người gọi) |
| V235 | `sunrong_pool` (`20261108011000`) | Số của hũ 501 (chủ dự án 2026-11-08): mầm 10 tr, 100 phần vạn, không trần, hũ về mầm mới |

Hàm SECURITY DEFINER thuộc vai trò NOLOGIN có sẵn (V140, V104), không thuộc chủ DB.

## 6. Đường tiền (CLAUDE.md §3)

### 6.1 Cược `1952`

Một giao dịch mỗi lệnh:

1. `SELECT … FROM game.sunrong_round WHERE id = $1 FOR SHARE`: status 1 và `gn = sid`; rồi câu **riêng** `SELECT clock_timestamp()`
   sau khi có khoá, phải `< closes_at`.
2. Sổ cái `PostWithinLockedAsync`: khoá `player_main` và ký quỹ theo `account_id` tăng dần; số dư đọc trong giao dịch.
3. Tổng của người đó ở màu đó (đọc dưới khoá `player_main`, nên các lệnh của một người xếp hàng) + lệnh ≤ trần.
4. `INSERT sunrong_bet`, cộng `round_player`, `round_gate`.
5. `−amount player_main / +amount escrow`; khoá `sr:bet:{round}:{player}:{request}`, `request` là `uuid` ngẫu nhiên host sinh khi lệnh tới (cột `request_id`, như Rồng Hổ), giữ
   nguyên khi thử lại; intent = (màu, số tiền).
6. `COMMIT` ⇒ `1952 {bs, m}` (tổng của mình ở màu đó, số dư đọc trong giao dịch).

Kết quả không rõ ⇒ thử lại cùng khoá (khuôn `AviatorSunPhungRetry`), hết lượt thì "Hệ thống bận, vui lòng thử lại". Cùng khoá khác nội dung ⇒
sổ cái ném lỗi to.

### 6.2 Lô `1953` ("Đặt lại", "X2")

Như §6.1, mọi dòng trong **một** giao dịch, tất cả hoặc không; cùng dạng khoá `sr:bet:{round}:{player}:{request}` (mỗi lệnh một `request`
riêng, nên chip và lô không bao giờ trùng khoá; intent liệt kê mọi màu). Trả lời một `1952` với mọi màu
vừa cược (client bỏ qua thân `1953`, VC:728).

### 6.3 Đóng (lúc `closes_at`)

Một giao dịch, **không tiền**: `UPDATE … SET status = 2 … WHERE id = $1 AND status = 1` kèm đồng hồ DB ≥ `closes_at`, kiểm số dòng = 1,
rào epoch. Câu này chờ mọi lệnh cược đang giữ `FOR SHARE`. Sau đó đọc vị thế thật, chọn kết quả theo thứ tự **chỉnh cầu > nổ hũ > auto
thua > RNG** (§9, §10), ghi kết quả + `settles_at`/`ends_at`, cộng phần góp hũ (`JackpotStore`). `COMMIT` ⇒ gợi ý bus ⇒ người kể gửi
`1962`.

### 6.4 Quyết toán (lúc `settles_at`, bánh xe đã dừng)

0. Ván nổ hũ có suất người thật: `JackpotStore.PayWalletSharesAsync` trước (giao dịch riêng, khoá `jackpot:pop:<id>`) — §10.
1. Một giao dịch, khoá `sr:settle:{round}`: `UPDATE … SET status = 3 WHERE id AND status = 2` + đồng hồ DB ≥ `settles_at`, kiểm 1 dòng.
2. `returned` từng người tính từ **màu đã lưu** qua `Paytable`; bút toán `−Σ stake escrow`, `+returned` từng `player_main`, phần còn
   lại vào/ra `house_capital` (= `HouseNet`). Ký quỹ về 0, tổng bút toán = 0 (ràng buộc hoãn tới `COMMIT`).
3. `COMMIT` ⇒ người kể gửi `1956`, số dư đọc sau đó.

Quyết toán lúc dừng chứ không lúc đóng: số dư sảnh đẩy về (`REFRESH_MONEY`, VC:892-907) không được nhảy khi bánh xe còn quay.

### 6.5 Huỷ-hoàn

Chỉ ván **chưa đóng** quá `closes_at` mà không có người lái (khuôn E7): 1→5→4, hoàn đúng `stake` từng người, khoá `sr:void:{round}`;
người có cược nhận `1964 {msg:"Phiên bị huỷ, đã hoàn cược", m}`. Ván đã đóng **không bao giờ** huỷ: kết quả đã ở DB, người lái nào
cũng quyết toán được.

### 6.6 Đối soát (`LedgerReconciler.SunRong.cs`)

1. Ván đã kết: ký quỹ = 0. Ván sống (1, 2): ký quỹ = Σ `round_player.stake`.
2. Ván đã quyết toán: mỗi người nhận đúng `returned`, `returned` tính lại từ `sunrong_bet` + màu đã lưu + `Paytable` khớp.
3. Ván huỷ: hoàn đúng `stake`. Không dòng cược nào sau `closed_at`.
4. `round_player.stake`, `round_gate.stake` khớp Σ `sunrong_bet`.
5. Có công tắc; giữ lịch. Thêm vào `GameSwitches.StatusSql`, `HistoryRounds`, `GameHistory`, `report.round_positions`.

## 7. Người lái, người kể

### 7.1 Người lái `SunRongDriver` (khuôn `RongHoDriver`)

Lease `game.lease(501)`, rào epoch, tự rào 6 s, trao lease khi xả (`IDrainParticipant`, L5). Mỗi lượt làm một bước đến hạn: mở (khi
công tắc mở) → đóng → quyết toán → ván kế. Lỗi DB tạm (`DatabaseWork.IsTransient`) ghi Warning, không Error.

### 7.2 Người kể `SunRongNarrator` (mọi host, L4)

Đọc DB mỗi 250 ms, mỗi 100 ms trong giây trước lúc đóng và lúc quyết toán (bản làm: **không** dùng gợi ý bus — 100 ms đủ cho nhịp
60 s, bớt một đường phải giữ); phát cho watch trên host đó. Thấy ván mới mà ván trước chưa kể xong (hoàn tiền xong là ván kế mở ngay)
thì đọc lại ván trước và kể nốt `1956` / `1964` trước:

| Khung | Khi |
|---|---|
| `1955` | Thấy ván mới mở; `timeBetCountdown` = giây còn tới `closes_at` |
| `1957` | Tổng cửa đổi, tối đa 1 lần / giây; `uC` = số người có cược ván này |
| `1962` | Thấy status 2 (sau `COMMIT` đóng) |
| `1956` | Thấy status 3; **riêng từng người**: dòng `wns` của chính họ (nếu có cược) + số dư đọc sau `COMMIT`; không lộ số dư người khác |
| `1967` | Số người trong phòng đổi, tối đa 1 lần / 5 s |
| `1964` | Ván huỷ, cho người có cược |

Ảnh chụp `1950` theo trạng thái (hợp đồng §5.1): `BETTING` / `RESULTING` (`second` = giây tới lúc dừng) / `ENDED`; `htr` ≤ 109 ván đã
quyết toán, **không bao giờ đúng 108**.
Zone còn nợ dòng `1956` của chính mình (khung giữ qua bàn, chưa đi) thì `htr` của bàn đọc lúc đó **chưa có** ván vừa kết: client tự thêm ván khi `1956` tới (VC:656) và bàn thay cả soi cầu (VC:551-561), nên ván hiện đúng một lần (`SunRongNarrator.ResultsFor`; NHAT-KY 2026-12-13, Sun Rồng S4 + S4b). Khung giữ qua bàn đi sau bàn đầu tiên đọc SAU lúc kể nó.

### 7.3 🔴 Không lộ kết quả

- Cột kết quả `NULL` tới bước đóng (CHECK); câu đọc của người kể chỉ chọn cột kết quả khi status ≥ 2.
- `1962` chỉ gửi khi đọc thấy status 2; viên hũ chỉ trong `1956` và ảnh chụp `ENDED` (status 3). Ảnh chụp `RESULTING` gửi
  `jackpotResultRaw: ""` (client chỉ cần khác null để slot quay, VC:575-579).
- Số hũ: chỉ đọc mới lúc mở ván và sau quyết toán; ảnh chụp `RESULTING` dùng số đã nói lần cuối (lệnh nổ đưa hũ về mầm ngay ở bước
  đóng, đọc mới là lộ ván nổ 28 s sớm — bài học Aviator, `NHAT-KY.md` 2026-11-05).
- Hai tuyến sảnh `jackpot/all`, `fetchCardGameJackpot` không liệt kê 501 (`PublicJackpots.ToldInTheGameAlone`, bước 8). `1963` chỉ
  lần nổ của ván đã quyết toán.
- Bài kiểm: quét mọi khung của ván thật — trước `COMMIT` đóng không có `resultIndex`; trước `COMMIT` quyết toán không có viên hũ.

## 8. Host chết

| Lúc người lái mới nhận lease | Làm gì | Tiền |
|---|---|---|
| Ván mở, chưa quá `closes_at` | Chạy tiếp | — |
| Ván mở, quá `closes_at`, chưa đóng | Huỷ-hoàn | Hoàn đủ |
| Ván đã đóng (đang quay) | Quyết toán lúc `settles_at` (hoặc ngay nếu đã quá) | §6.4 |
| Ván đã quyết toán | Mở ván kế lúc `ends_at` | — |

Bắt buộc có test giết host ở từng pha (ký quỹ về 0, không ván treo).

## 9. Can thiệp (bước 7)

Chính sách: `TINH-NANG-CHO-PHEP.md` (được phép, không hỏi lại). Khuôn Rồng Hổ 2c (cần gạt gắn phiên đang chạy).

### 9.1 Cần gạt và bản 1 của trang (bước 7)

| Cần gạt | Cách làm |
|---|---|
| **Chỉnh cầu** | Admin chọn **màu** cho phiên đang nhận cược (Q6); `game.admin_set_sunrong_result` ghi lệnh gắn `round_id`, từ chối khi không có phiên mở hoặc còn dưới 1 s. Bước đóng áp lệnh của đúng phiên đó: một ô của màu đó, rút RNG mật mã; lệnh của phiên khác bị huỷ kèm lý do |
| **Auto thua** | `game.result_control(501)` %, **chỉ** ở trang "Auto thua" chung (chủ dự án 2026-11-08: trang chỉnh cầu không có ô auto thua). Ở bước đóng, trúng % và có cược thật và không có chỉnh cầu, không có nổ hũ ⇒ `AutoLose.Worst` |
| **Nổ hũ** | §10 |

- Chỉ chạy khi đăng ký đóng (cửa lab). Câu của cần gạt bị DB từ chối ⇒ quay về savepoint, ván dùng RNG, lệnh vẫn chờ (phanh hỏng thì
  ĐÓNG, quy tắc 16). Cần gạt chỉ đổi kết cục, không đổi cách ghi sổ.
- Trang **Chỉnh cầu → Sun Rồng**: bánh xe và viên ngọc lấy từ ảnh client (`web/public/sunrong`), phiên đang chạy, tiền thật mỗi màu, 7 nút
  đặt màu, nút nổ hũ theo màu (bước 8), 60 phiên gần nhất (viền đậm là có can thiệp), nhật ký cần gạt. Bảng poll ≥ 2 s.
- **Bản làm (bước 7, V232):** `game.sunrong_result_override` — `kind` 1 admin đặt · 2 auto thua lúc đóng (kho ghi, cùng giao dịch đóng);
  `status` 1 chờ · 2 đã áp · 3 đã huỷ; `gem` màu đặt, `from_gem` màu bánh xe đã rút mà cần gạt thay (biết khi áp); một lệnh chờ mỗi game
  (chỉ mục từng phần); trigger chỉ khẳng định: 1→2, 1→3 một lần, không đổi điều lệnh nêu. Hàm `game.admin_set_sunrong_result` (của
  `result_setter`) trả `{"id","gn"}` hoặc `{"refused":"gem"|"closed"}`; `game.sunrong_admin_table` (của `admin_board_reader`): ván mới
  nhất (kết quả chỉ có từ lúc đóng), tiền thật mỗi màu, người cược, lệnh chờ, lệnh của ván, % auto thua, nhật ký 30 dòng, 60 ván. Kho:
  `SunRongRoundStore` nhận cấu hình cửa lab; lúc đóng, sau khoá ván, `LeversAtCloseAsync` sau savepoint `result_control`. Admin:
  `SunRongResultAdmin` + `/api/admin/games/501/sunrong-table|sunrong-result` (GET bảng; POST `{gem, note}`; DELETE huỷ), trang
  `SunRong.tsx`; trang Auto thua chung có thêm 501.

### 9.2 Trang admin bản 2 (2026-11-08)

Chủ dự án: trang "còn khá đơn sơ", cần "đẹp hiện đại hơn, nhiều animation, hiệu ứng hơn"; bỏ ô auto thua (chỉ chỉnh ở mục Auto thua);
chọn "đầy đủ như Aviator bản 2" (`THIET-KE-AVIATOR.md` §18) trên nền sáng/tối của hệ thống (như Rồng Hổ V105).

- **Sân khấu:** bánh xe của client quay đúng chiều client (từ chỗ đang đứng, vài vòng, dừng giữa ô của ván) trong đúng quãng client
  quay (tới `settles_at` − 0,5 s); 38 đèn viền theo màu từng ô (nhấp nháy lúc cược, chạy vòng lúc quay, sáng các ô của màu ra); vòng
  đếm ngược quanh bánh xe (đỏ 5 s cuối); kim của client rung khi quay, nảy khi dừng; giữa bánh xe: số giây còn lại / giây quay / viên
  ngọc ra; lúc dừng: chùm hạt màu ra; ván nổ hũ: hào quang vàng, hạt vàng rơi, bảng "NỔ HŨ" kèm số. Bên phải: số ván, pha, cần gạt
  đã áp (màu bánh xe → màu đặt), thanh đếm ngược, kết quả (admin thấy từ lúc đóng, trước khi bánh xe dừng — khi ván còn nhận cược
  thì không có gì để thấy, V230), máy ba viên, 4 ô số (người chơi, tổng cược thật, nhà cái tốt nhất / xấu nhất theo màu), lệnh chờ
  và lệnh hẹn nổ (sọc chạy).
- **Bảy màu:** trứng của client (`eggs.png`, một tấm bảy trứng — ô của từng màu đo trên kênh alpha), tỷ lệ "1 : N" và số ô / 38, tiền
  thật (số chạy), thanh phần trăm, số người, **nhà cái nếu ra màu đó** (tổng cược thật − cược màu đó × N; phần hũ của người thật
  tính riêng); nhãn "Nhà lời nhất"; màu đã đặt có viền xoay, màu hẹn nổ viền vàng, màu ra rực sáng. Bấm = đặt màu cho ván đang cược.
- **Hũ:** số hũ chạy, mầm · % góp · trần; 7 viên ngọc hẹn nổ (kèm tiền thật trên màu), 10 lần hẹn gần nhất (bấm số ván mở chi tiết).
- **Người cược:** hai thẻ "Ván này" / "Ván vừa kết thúc" — mỗi người: ảnh như game chọn (`avatar_` + |id mod 20| + 1, ảnh của
  client), tên, tài khoản, nhãn, IP, số dư ví + két, cược từng màu, tổng, nhận, phần hũ, lãi lỗ ván, lãi lỗ trọn đời; dòng tổng + nhà cái.
- **Hôm nay** (từ 00:00 giờ Việt Nam, lịch nghiệp vụ của admin): nhà cái lãi lỗ = cược − trả − hũ người thật; ván, ván có người cược,
  người chơi, cược, trả, hũ, ván can thiệp (đặt màu / auto thua — số đếm, không phải ô chỉnh); đường lãi lỗ cộng dồn qua từng ván có
  người cược (rê chuột / phím mũi tên); tần suất từng màu so với tỷ lệ của bánh xe (1, 1, 2, 3, 4, 9, 18 / 38); bảng người chơi hôm
  nay (huy hiệu hạng của client, bấm tiêu đề cột để sắp xếp).
- **Lịch sử ván:** 60 ván, lọc tất cả / có người cược / có can thiệp / nổ hũ; bấm một ván ⇒ ngăn chi tiết (lượt quay, ba viên, tiền
  thật mỗi màu, người cược, lần hẹn nổ, cần gạt). **Nhật ký cần gạt:** 30 lệnh.
- **Chuyển động** bằng CSS + SVG, không thư viện mới; máy đặt giảm chuyển động (`prefers-reduced-motion`) ⇒ tắt hết, bánh xe nhảy
  thẳng tới ô. Màu của 7 viên là biến CSS (`.g1`…`.g7`); không `style` trong HTML (CSP), chỉ CSSOM.
- **Dữ liệu (V234 `20261108010000_SunRongAdminBoard`, chỉ đọc):** `game.sunrong_admin_players(gid, round)` (quyền người gọi, thuộc
  `admin_board_reader`: chỉ chạy trong ba hàm dưới) — người thật của một ván như bảng Rồng Hổ / Xèng / Keno; `game.sunrong_admin_table`
  thay (cùng chữ ký): `players` của ván mới nhất, `last` = ván kết thúc gần nhất (kết quả + người chơi; Sun Rồng mở ván kế ngay khi ván
  trước kết), lịch sử thêm số người + hũ trả người thật, hũ thêm `cap`; bỏ `bets` và `autoLose`. `game.sunrong_admin_day(gid, since)`:
  ván kết thúc từ `since` (chỉ mục `ix_sunrong_round_ended`), tổng, màu đã ra, từng người (≤ 200), các ván có người cược (≤ 500); ván
  hoàn tính riêng. `game.sunrong_admin_round(gid, gn)`: một ván; không có ⇒ NULL ⇒ 404. EXECUTE chỉ `backoffice_app`; endpoint
  `sunrong-day`, `sunrong-round/{gn}` cần phiên (như bảng: không có kết quả nào trước lúc đóng). Trang đọc bảng 2 s/lần, ngày 15 s/lần
  và khi có ván mới kết (dưới trần yêu cầu/phút của host admin: 60 lúc đó, 1.200 từ 11/12/2026).
- **Đã kiểm:** PostgreSQL thật, chạy bằng vai `backoffice_app` (`SunRongJackpotTests.The_admin_board_day_and_round_show_who_bet_what_each_won_and_the_jackpot_share`:
  ván nổ hũ có hai người thật + ván kế đang cược; bảng, `last`, ngày, ván, ván đang cược không có lượt quay, ván không có ⇒ NULL);
  `AdminDefinerTests` (chủ hai hàm mới), `LiveMigrationTests`. Giao diện: `tsc` + `vite build`; Chrome thật (Playwright, Chrome riêng)
  trên máy chủ giả cục bộ chạy theo đồng hồ: hẹn nổ → quay → dừng đúng màu, đặt màu → dừng đúng màu, ngăn chi tiết, 1440 px, 390 px,
  sáng / tối, giảm chuyển động. Chưa xem trên production (cần đăng nhập admin + TOTP của chủ dự án).

## 10. Hũ (bước 8, Mô hình A bản 2 — Q4)

- `game.jackpot_pool(501)`: mầm 10.000.000 · góp 100 phần vạn (1 %) tổng cược ván (gồm bàn ảo đang hiện) · không trần — V235, chủ dự
  án chốt 2026-11-08 (trước: mầm 50 tr · 650 phần vạn ⇒ ~1,79 tr / ván, lần nổ đầu #2645 là 4,79 tỷ). Góp ở bước đóng.
- **Lệnh nổ:** admin chọn màu (cửa 1–7) cho phiên đang cược (nút trang admin, worker `jackpot-pop 501 --gate <1..7>`).
- **Ở bước đóng** (sau chỉnh cầu: có chỉnh cầu ⇒ lệnh nổ huỷ, `Reasons.ForcedAtClose`): có người — khách ảo hoặc ví — cược màu đó ⇒
  nổ: một ô của màu đó, 3 viên màu đó, `jackpot = true`, nghỉ sau ván thêm 10 s; chia theo `JackpotStore.CloseRoundWithinAsync` (bản
  nhận `wallets`). Không ai cược màu đó ⇒ huỷ, có lý do. Lệnh sắp nổ ⇒ auto thua không chạy.
- **Ở bước quyết toán:** `PayWalletSharesAsync` trước giao dịch quyết toán; `1956` có `jackpot: true`, dòng `wns` của người thật có
  `jW` và `wm` gồm `jW`, `m` đã gồm tiền hũ; số hũ về mầm.
- **Đóng khi hỏng:** bàn ảo trên host lái chưa kể hết lượt nhận cược ⇒ không quyết lệnh nổ ván đó (bài học Aviator, người thật không
  nhận phần của khách ảo). Câu của hũ lỗi ⇒ log Error, ván chạy không có hũ.
- **Đối soát:** ba phép chung của `LedgerReconciler.Jackpot.cs` + "mọi ví cược màu nổ có đúng một suất, `stake` = tổng cược màu đó".
- Bật bằng `Jackpot__Games__501__Enabled` ở `deploy/compose.yml` (chốt an toàn `THIET-KE-HU.md` §11). Tắt ⇒ số hũ đứng ở mầm.
- **Bản làm (bước 8, V233 `20261106093000_SunRongJackpot`):**
  - Lệnh nổ: hàm `game.admin_ask_sunrong_jackpot` (thuộc `jackpot_asker`, `backoffice_app` được gọi) trả `{"id","gn"}` hoặc
    `{"refused":"gate"|"no_pool"|"closed"|"forced"|"standing"}`; worker `jackpot-pop 501 --gate 1..7` qua `SunRongJackpotAsker` (giữ ván
    `FOR SHARE` như một lần cược). Trang admin: thẻ "Hũ" trên trang Sun Rồng (7 nút màu, 10 lệnh gần nhất); `JackpotPopAdmin` +
    endpoint `jackpot-pop` nhận cửa 1–7 cho 501.
  - Kho: `CloseAsync(…, JackpotClose? jackpot, …)` — sau khoá ván: điều hũ thấy (savepoint `jackpot`; cược ví theo màu đọc lại sau
    khoá) → cần gạt (`LeversAtCloseAsync(autoLose: !WillPop)`, báo `Failed` khi DB từ chối) → `JackpotStore.CloseRoundWithinAsync`
    (bản nhận `wallets`, `forced` = ván được đặt màu) → nổ thì lượt quay là `Spin.Jackpot(màu)` (nguồn 4) → ghi lượt quay một lần.
    Câu của hũ bị DB từ chối ⇒ quay về savepoint, ván đóng không có hũ; cần gạt bị từ chối ⇒ không quyết lệnh nổ (lệnh chờ, lần đóng
    sau huỷ).
  - DB khẳng định (GAM02): lần nổ của 501 chỉ ở màu 1–7, `results` = ba viên của màu, chỉ lúc ván đóng (ván còn trạng thái 1, đã quá
    giờ đóng); ván rời trạng thái 1 có `jackpot` ⇔ có lần nổ của ván, và nổ thì đúng màu ván đặt — kể cả 1 → 5 (không đóng băng để hoàn
    một ván đã nổ).
  - Host: `SunRongJackpot` (công tắc `JackpotSwitch`; `ShownToTheClose` = `JackpotClose.Nothing` tới bước 9, `null` khi tắt; suất ví
    của ván nổ cho dòng `1956` của từng người; lịch sử `1963`). Người kể: `wm` = tiền về + `jW`, `jW` = suất hũ, `m` đã gồm suất (trả
    trước quyết toán). `1963`: `SunRongHistoryStore.ReadJackpotPopsAsync` — chỉ lần nổ của ván **đã quyết toán** (ván đang quay chưa
    hiện ba viên), 25 suất lớn nhất mỗi lần.
  - Sảnh: `jackpot/all` và `fetchCardGameJackpot` không liệt kê 501 (`PublicJackpots.ToldInTheGameAlone`, như 506); lịch sử chơi của
    người thật nhận suất: dòng `#SR… - Nổ hũ <màu>`.
  - Đối soát: thêm `SunRongPopSharedEveryWalletOnItsColour` (mọi ví cược màu nổ có đúng một suất, `stake` = tổng cược màu đó); ba phép
    chung của `LedgerReconciler.Jackpot.cs` vốn đã phủ 501.

## 11. Bàn ảo, chat, top ảo (bước 9 — chỉ khi chủ dự án duyệt Q5)

Khuôn Aviator (`THIET-KE-AVIATOR.md` §14: bàn không ghế), loại 1 của `THIET-KE-BOT-CHUNG.md`:

- `SunRongCrowd` (tên kind 3 qua `CrowdNames(501, …)`: khách quen + khách theo độ đầy), `SunRongVirtualPlan` (hàm thuần: số ván + tên
  ⇒ cược ảo theo màu, chip, lúc đặt; **không nhận kết quả**, mọi cược ảo trước lúc đóng), `SunRongVirtualTable` (tiền ảo trong RAM; thắng
  ảo tính bằng kết quả thật sau `1956`).
- Hiện ở tổng cửa `1957`, số người `1967`, danh sách `1968`, lịch sử hũ `1963`. Chat `SunRongBotChatter` (trần 20 dòng / phút như Rồng
  Hổ). Vinh danh ảo `SunRongVirtualTop`, chỉ trong `1960`.
- **Chat nói cả khi phòng trống (2026-11-10):** lịch sử chat `1959` là 50 câu host đã nói, chỉ trong RAM. Bản đầu cho khách im khi không ai xem
  ⇒ người vào phòng trống thấy chat rỗng, ra vào lại chỉ thấy câu từ lần vào trước (chủ dự án báo). Nay `SunRongBotChatter` luôn nói trong
  trần 20 câu / phút ⇒ lịch sử luôn có ~2,5 phút chat gần nhất. Cùng kiểu "im khi không ai xem" còn ở Aviator, Bầu Cua, Kỳ Lân, Rồng Hổ,
  Baccarat, Xèng, Keno (chưa sửa).
- **0 dòng DB, 0 sổ cái** cho khách; mỗi thứ một công tắc, tắt trong mã, bật ở compose cùng dòng `Crowd__Uses__501__*`. Số khách, tỷ lệ
  màu, mức chip đề xuất bằng mô phỏng lúc làm (chưa có số đo live).
- **Bản làm (bước 9):**
  - Công tắc `SunRong:Bots:Enabled` · `ChatEnabled` · `ChatPerMinute` (mặc định 20) · `VirtualTopEnabled` (chat và top chỉ chạy khi bàn bật).
    Compose: khách quen (`Seats`) 12 × 15 phút, khách (`Guests`) 70 lúc cao điểm × 6 phút, người đua top 20 / ngày; `BotAudience` 501 = 100
    (khuôn Aviator). Tên 506, 507 dịch một lần ở lần deploy mang các dòng này (501 đứng trước trong thứ tự `CrowdNames`).
  - Kế hoạch (`SunRongVirtualPlan`, thuần, hạt giống từ số ván + id): 55 % khách cược một ván; 1 màu 70 % · 2 màu 25 % · 3 màu 5 %; màu
    theo trọng số Trắng 30 · Lục 22 · Lam 14 · Tím 11 · Đỏ 10 · Hồng 7 · Vàng 6; chip của client 1K–10M × 1–3 lần bấm; mọi cược trong 90 % đầu
    thời gian cược (muộn nhiều hơn sớm); tiền mang vào 1 tr–200 tr (rải log).
  - Bàn (`SunRongVirtualTable`): tiền khách trong RAM của từng host; khách vào tổng màu `1957`/`1950`, số người `1967`, danh sách `1968` (người
    thật trước), chat `1958`/`1959`, top `1960` (chỉ câu trả lời này). Khách chỉ được trả **sau** `1956` theo màu đã kể; huỷ ván thì hoàn.
  - Hũ: `SunRongJackpot.ShownToTheClose` hỏi bàn — **trả lời chỉ khi bàn đã được kể tới lần cược cuối của kế hoạch** (khác Aviator: Sun Rồng
    quyết lệnh nổ ngay lúc đóng, không có 3 s tới lúc cất cánh); chưa tới ⇒ `null` ⇒ lúc đóng không quyết lệnh nổ, không góp quỹ (lần đóng
    sau huỷ lệnh), không bao giờ trao phần của khách cho ví người thật. Tên khách trên màu nổ có suất (chỉ hiện, `wallet = false`).
  - **Số đo** (`SunRongCrowdTests`, 15.000 tên của production, mọi dòng `Crowd__Uses` khác): cao điểm ~78 người ở bàn, ~41 khách cược / ván,
    ~13 tên mới / ván, ~36 tr cược ảo / ván; ban đêm ~29 người, ~15 khách cược. Một trang `1968` ~1,1 KB.
  - **Hũ tăng nhanh:** 06/11 chủ dự án chốt giữ 650 phần vạn (qua lead); 08/11 chốt lại sau lần nổ đầu (4,79 tỷ; tài khoản thật cược
    600 nghìn nhận 1,75 tỷ): mầm 10 tr, 1 %, không trần (V235) ⇒ trung bình ~275 nghìn / ván (~16 tr / giờ, ~400 tr / ngày theo số đo
    hai ngày đầu: ~27,5 tr tổng cược mỗi ván).

## 12. Plan — mỗi bước: test xanh → commit → `NHAT-KY.md`

Test chỉ lớp của làn, tuần tự, PG `C:\pg-test` cổng 55433 (chuỗi kết nối chỉ trong biến môi trường). Đột biến tổng ≤ 12, chỉ ở mã
tiền và kết quả ẩn. Không chạy trọn bộ, không chạy CI VPS.

| # | Bước | Verify hiện vật | Đột biến (phải đỏ) |
|---|---|---|---|
| 1 | `Games.SunRong` + test | Bảng ô→màu khớp hợp đồng §6.1, đếm 1/1/2/3/4/9/18; RTP mỗi màu đúng 36/38 bằng phân số; 1.000.000 lượt quay: tần suất trong sai số; 100.000 ván thường không có 3 viên giống; ván nổ đúng 3 viên màu nổ; `AutoLose.Worst` = argmax `HouseNet` (vét mọi tổ hợp nhỏ); kiểu dừng không có 14, 15 | M1 đổi tỷ lệ Lục 4→5 · M2 ván thường ra 3 viên giống |
| 2 | `Platform.Protocol/SunRong` + khung vàng | Mọi khung hợp đồng §5, JSON + MessagePack; `htr` không bao giờ 108; `RESULTING` có `jackpotResultRaw: ""` | Đổi tên ô (`timeBetCountdown`, `wns`): ngoài ngân sách |
| 3 | V230, V231 + EF + `LedgerPrimitives` | PG: bảng, kind 63, ref 20, công tắc 501 ĐÓNG, lease, dòng hũ; trigger chặn ghi kết quả ngoài bước 1→2; `LiveMigrationTests`, `LedgerCompactionTests` | M3 bỏ CHECK "ván mở không có kết quả" |
| 4 | `SunRongRoundStore`, lịch sử, đối soát | PG thật: cược đua với đóng (không dòng nào sau `closed_at`); gửi lại cùng khoá ⇒ một lần; cùng khoá khác nội dung ⇒ lỗi to; lô tất cả hoặc không; quyết toán tổng 0, ký quỹ về 0; giết phiên giữa `COMMIT` rồi gửi lại; huỷ-hoàn; đối soát sạch và bắt đúng sổ hỏng cố ý | M4 đóng thiếu `WHERE status = 1` · M5 cược không kiểm đồng hồ DB · M6 trần theo màu không kiểm · M7 quyết toán theo màu rút lại thay vì màu đã lưu · M8 huỷ-hoàn ván đã đóng |
| 5 | Host: `SunRongXGame`, người lái, người kể, watcher; get-bid `/ws/dual` | Socket thật, cả hai mã hoá: `[1,"XGame",…]` → `1950` → `1952` → `1953` → `1962` → `1956`, tiền khớp sổ; mỗi lệnh lên và mỗi khung xuống đi thật; giết host từng pha; quét khung không lộ (§7.3); log không có dòng Error | M9 người kể gửi `1962` trước `COMMIT` đóng · M10 bản ghi người kể mang kết quả khi ván còn mở |
| 6 | Sảnh: `HistoryRounds`, `GameHistory`, `GameStatus`, `GameSwitch`, game-probe, `tools/test_service_tags.py` | `GameStatusCoverageTests`, `GameSwitchTests`, `GameHistoryTests`; Dockerfile có `Games.SunRong` | |
| — | **Soát đối kháng 1 vòng** đường tiền bước 3–5 (vòng 2 chỉ khi lỗi cao về tiền); hướng dẫn thử cho chủ dự án; push `origin game/sunrong`, báo lead gộp lõi | | |
| 7 | Chỉnh cầu + auto thua + trang admin (V232) | PG: hàm thuộc đúng vai trò NOLOGIN, áp đúng phiên, huỷ lệnh phiên khác; auto thua chọn `HouseNet` lớn nhất, chỉ khi có cược thật và đăng ký đóng; bấm thật cục bộ | M11 auto thua đè lệnh chỉnh cầu |
| 8 | Hũ Mô hình A bản 2 (V233) | PG: nổ có cược ví (suất trả trước quyết toán; gửi lại cùng khoá; chết giữa đóng và quyết toán vẫn trả đúng một lần); socket: `1956 jackpot`, `1963` chỉ ván đã kết; `jackpot/all` không có 501 | M12 quyết toán ván nổ không trả suất ví |
| 9 | Bàn ảo + chat + top ảo (nếu duyệt Q5) | 0 dòng DB cho khách; cược ảo chỉ trước lúc đóng; mô phỏng số khách | |
| 10 | Vá client lịch sử ngắn (nếu Q8 chọn vá) | Nhánh client `sunrong/client` từ `origin/main` repo client, worktree `H:\client-sunrong`, `VA-CLIENT.md`; lead build + phát hành | |

**Kiểm trên client thật (cho lead và chủ dự án sau khi gộp, deploy, `game-switch 501 open`):**

1. Vào Sun Rồng từ sảnh: nhật ký mạng có `/ws/dual?token=…`, khung đầu `[1,"XGame",…]`; không có `/ws/dragonball`.
2. `#phiên`, đếm ngược, nhãn tỷ lệ 1:36…1:2 trên 7 trứng, số dư đúng sổ cái.
3. Cược từng màu bằng chip, "Đặt lại", "X2": tiền trên trứng và số dư khớp `game.sunrong_bet`.
4. Bánh xe dừng đúng màu `1956` báo, kim nằm trong ô; slot hũ ván thường không có 3 viên giống.
5. Thắng: "+tiền" trên trứng thắng = cược × tỷ lệ; số dư khớp sổ; thua: số dư không đổi lúc kết quả.
6. Soi cầu nhỏ và bảng phiên thêm kết quả mới; thống kê màu đúng.
7. Lịch sử cược (ròng có dấu), Bảng xếp hạng, Lịch sử hũ, Người chơi, chat, Hướng dẫn, thoát về sảnh.
8. Ẩn tab rồi hiện lại giữa lúc quay: bánh xe quay nốt tới đúng ô.
9. Chỉnh cầu từng màu (bước 7): bánh xe dừng đúng màu; auto thua 100 % rồi trả về 0 %.
10. Nổ hũ một màu có cược (bước 8): 3 viên cùng màu, chữ tiền hũ, số dư gồm suất; lịch sử hũ có dòng.
11. `reconcile` sạch; log gamehost 0 dòng Error.

## 13. Câu hỏi và quyết định

### Chủ dự án đã chốt (2026-11-05): "duyệt theo đề xuất", cả Q1–Q8 và plan §12


| # | Câu hỏi | Đề xuất | Vì sao / bằng chứng |
|---|---|---|---|
| Q1 | Luật trả | **Theo ảnh hướng dẫn**: Vàng, Hồng 1:36 · Đỏ 1:18 · Tím 1:12 · Lam 1:9 · Lục 1:4 · Trắng 1:2, gồm vốn; 38 ô rút đều bằng RNG mật mã | Ảnh `hd_sdb.png` + bánh xe đo được khớp nhau từng ô. RTP mọi màu 94,74 % (nhà cái giữ 5,26 %) |
| Q2 | Nhịp ván | Cược **25 s**; quay theo client (~28,5 s, cứng); xem kết quả 7 s ⇒ **~60 s / ván**; ván nổ hũ nghỉ thêm 10 s | Ảnh hướng dẫn chụp đồng hồ ở 22 ⇒ bản gốc cược ≥ 22 s; `testDragon.ts:41-48` (công cụ thử hoạt cảnh) để cược 20 s, kết quả 7,6 s. Muốn 20 s hoặc 30 s thì chỉ đổi một số |
| Q3 | Mức cược | Tối thiểu **1.000**; trần **100 triệu mỗi (người, màu, ván)** như Rồng Hổ, Aviator | Chip client 1K–50M (VC:958); "X2" nhân đôi nên cần trần ở server. Trả lớn nhất 3,6 tỷ (Vàng), dưới 2^53 |
| Q4 | Hũ | **Mô hình A bản 2** (§10): mầm 50 tr · góp 650 phần vạn · không trần; admin chọn màu nổ cho phiên đang cược; người thật cược màu đó nhận xu thật qua sổ cái | Ảnh in đúng công thức chia của bản 2. Cách khác: hũ thật nổ tự nhiên theo RNG như Mini Slot |
| Q5 | Bàn ảo, chat, top ảo | **Có, sau lõi + admin + hũ**, khuôn Aviator (không ghế): khách vào tổng cửa, số người, danh sách; chat sôi 20 dòng / phút; Vinh danh ảo 20 tên / ngày; mỗi thứ một công tắc | Không làm thì phòng chỉ có người thật: tổng cửa = cược của chính chủ dự án, danh sách người chơi một dòng |
| Q6 | Chỉnh cầu chọn gì | Chọn **màu** (server chọn một ô của màu đó); trang "Chỉnh cầu → Sun Rồng" dùng ảnh client như Rồng Hổ | Tiền chỉ phụ thuộc màu; chọn ô (0–37) thêm việc mà không đổi gì |
| Q7 | Chữ người chơi thấy | Bảng `HOP-DONG-SUN-RONG.md` §9 | "Cược không hợp lệ" bị client giấu: dùng cho lệnh lạc phiên, đúng hành vi gốc |
| Q8 | Game mới chưa có 12 ván lịch sử (client ném lỗi, hợp đồng §8) | **Vá client 2 chỗ** (ẩn ô chưa có kết quả): bền cả khi DB làm lại, lead build + phát hành cùng đợt | Cách khác, không vá: mở công tắc rồi đợi ~12 phút mới vào; trước đó giao diện lỗi một phần (tiền vẫn đúng). Không đệm được lịch sử: ô trống hiện thành kết quả Trắng / Lam giả |

### Đã có đáp án từ mã client, không cần hỏi

- **Socket không vá**: get-bid `dragon_ball_ws_url` + token của sảnh (hợp đồng §2, §11).
- **Không có đặt cược tự động**: `SDBAutoOrderCmp` là thành phần xếp lớp vẽ; "Đặt lại"/"X2" là client gửi lô `1953`.
- **Soi cầu** do client tự vẽ và tự đếm từ `htr` + kết quả mới; server chỉ gửi lịch sử.
- Kết quả xuống lúc **bắt đầu quay** (`1962`), viên hũ lúc **dừng** (`1956`); bánh xe quay 1 s + 27 s (hoặc 24,5 s).
- 7 tên cửa, 38 ô và thứ tự màu, 3 viên hũ, 10 dòng xếp hạng, 6 dòng lịch sử một trang.

### Agent tự chọn (kỹ thuật)

- Rút kết quả lúc đóng (client không có MD5 để khoe lúc mở): lúc đang cược không có gì để lộ, cần gạt nhìn được cược.
- Mỗi lệnh cược một giao dịch (khuôn Aviator) thay vì gom lô như Rồng Hổ: một người chơi thật, mỗi cú bấm chip vài ms.
- Lô "Đặt lại / X2" tất cả hoặc không: một lệnh của người chơi là một nghiệp vụ tiền.
- Quyết toán lúc bánh xe dừng, lịch theo kiểu dừng; `1956` riêng từng người.
- Kiểu dừng 1–13, 16–19 (hợp đồng §6.2).

## 14. Đụng tệp dùng chung (chỉ thêm dòng của làn)

`CLAUDE.md` (thuật ngữ), `backend/Dockerfile` (COPY `Games.SunRong`), `Platform.slnx`, `Platform.GameHost.csproj`, `Program.cs`,
`Platform.GameHost.Tests.csproj`, `Platform.Core/Ledger/LedgerPrimitives.cs` (63, 20), `LedgerCompactor`, `LedgerReconciler*`,
`ReconciliationReport`, `GameSwitches`, `HistoryRounds`, `GameHistory`, `DependencyRulesTests`, `GameRulesPurityTests`,
`LiveMigrationTests`, `GameSwitchTests`, `GameStatusCoverageTests`, `CardTableSchemaTests` (danh sách `account_kind`),
`LedgerCompactionTests`, `CompactionWorld`, `docs/README.md`, `docs/NHAT-KY.md`. Bước 7–8: `Platform.Admin/web/src` (`Games.tsx`,
`App.tsx`, `AutoLose.tsx`, `api.ts`), `AdminGameEndpoints.cs`, `BackofficeServiceCollectionExtensions.cs`, `JackpotPopAdmin.cs`,
worker `JackpotPopCommand.cs`, `PublicJackpots.cs` (501 vào `ToldInTheGameAlone`), `AdminDefinerTests`, `deploy/compose.yml`. Bước 9:
`BotAudience.cs`, `CrowdComposeTests`, `deploy/compose.yml` (`Crowd__Uses__501__*`).

**Ngoài danh sách lead đưa, báo trước:** `Platform.Api/ClientConfig/ClientConfigEndpoints.cs:212` (một dòng URL) + bài vàng
`BootRouteGoldenTests.cs:56`.

Không cần: `Realtime/**`, `Caddyfile`, `caddy-selftest.sh`, `endpoints.json`, `deploy/client/available-games.json` (501 đã có, dòng 11).
