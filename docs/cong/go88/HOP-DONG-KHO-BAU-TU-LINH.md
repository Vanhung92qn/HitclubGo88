# Hợp đồng dây: Kho Báu Tứ Linh (`kts_9991`, mã chuẩn 628)

Ngày: 2026-12-27 · Trạng thái: **ĐỦ** — mọi mục đọc từ nguồn (chat 44 đợt 4). Luật và tỉ lệ trả:
[`THIET-KE-SLOT-KHO-BAU-TU-LINH.md`](THIET-KE-SLOT-KHO-BAU-TU-LINH.md). Dây chung của nhóm:
[`KHAO-SAT-KTEK.md`](KHAO-SAT-KTEK.md) §2, §3. Danh mục chỗ phải cắm: [`THEM-SLOT-KTEK.md`](THEM-SLOT-KTEK.md).

Mục lục: 1 Phạm vi và nguồn · 2 Vào bàn · 3 Lệnh lên · 4 Khung xuống · 5 Bản ghi thật của server cũ ·
6 Bàn phụ (bát vàng) · 7 Hũ: 32 quỹ theo bậc cược · 8 Từ chối · 9 Câu đã chốt

## 1. Phạm vi và nguồn

Bundle `ktek_slot_9991`, service `9991`, ô sảnh `kts_9991`, cảnh `g9991`, mã chuẩn **628**. Biến thể dây **A** của
nhóm Ktek: tên ô **dài**, thân lồng `data[serviceId].data` ([`KHAO-SAT-KTEK.md`](KHAO-SAT-KTEK.md) §3.2 — bundle
không có `USE_SHORT_PARAM`).

| Nguồn | Đường dẫn (gốc `Client/hitclub/assets/subgames/ktek_slot_9991/`) |
|---|---|
| Cấu hình client | `scripts/T557/Config9991.js` |
| Ô hũ trong bàn | `scripts/T557/Jackpot9991.js` (+ `scripts/T322/Jackpot.js` lớp cha) |
| Kho trạng thái | `scripts/T557/DataStore9991.js` |
| Khung chính | `scripts/T561/SlotGameWriter9991.js` |
| Khung vòng miễn phí | `scripts/T558/SlotFreeGameWriter9991.js`, `scripts/T558/FreeGameDirector9991.js` |
| Top Up | `scripts/T562/TopUpDirector9991.js`, `scripts/T562/TopUpTablePayline9991.js` |
| Bàn phụ bát vàng | `scripts/T559/MiniGameDirector9991.js`, `…/TableMiniGame9991.js`, `…/MiniGameWriter9991.js` |
| Bát vàng (hoạt ảnh) | `scripts/T557/JackpotBox9991.js` |
| Cược và ví nháp | `scripts/T557/Bet9991.js`, `scripts/T557/MoneyDataStore9991.js` |
| Bảng mua vàng | `scripts/T561/ExtraBetDetailDialog9991.js` |
| **Bản ghi thật** | `_frompack/TutorialData9991.json` — 5 phiên, 28 khung |
| Ảnh luật | `Sprites/page_0.png` … `page_6.png` (1000×480) |
| Ô sảnh đã chụp | `backend/src/Platform.Api/Dialects/SimmsJson/Lobby/{hitclub,go88}.capturedLobby.json` |

Hai cổng đọc **cùng một bundle**, không khác byte nào ở phần Ktek — dẫn một đường dẫn là đủ.

## 2. Vào bàn

Cửa **cc30** (`Platform.GameHost/Games/Cc30/**`): socket.io v2 ở `/socket.io/`, phong bì XOR, uplink `q52`.
`ICc30Game.ServiceId` = `"9991"`.

- `extendData` mang **hai thang**:
  - `mBet` = `"1;25,2;125,3;250,4;1250,5;2500,6;12500,7;25000,8;62500"` — tám bậc cược, đúng `Config9991.js:90-99`
    `STEPS`. Client lấy **ký tự đầu** mỗi khoá (`scripts/T310/Director.js:326-332`), nên khoá `1`…`8` ra tám bậc.
  - `eBet` = `"1;8,2;18,3;38,4;68,5;88"` — năm bậc mua vàng, đúng `Config9991.js:82-88` `EXTRA_BET_STEPS`.
    🔴 **Bắt buộc**: thiếu nó client không dựng được `extraBetList` và ném lỗi trước khi lệnh `ng` rời trang
    (cùng bẫy đã gặp ở Ngũ Long 627).
- **Bậc mua vàng người chơi chọn** không nằm trong `mBet`: client giữ riêng và gửi làm **ký tự thứ hai** của
  `betId` (`scripts/T329/SlotGameWriter.js:247-290` dựng `betId` = `findKeyByValue(STEPS, bet) + findKeyByValue(extraSteps, extra)`).
  ⇒ `betId` luôn **hai ký tự**, ví dụ `"55"` = bậc cược 5 (xu 2.500) + bậc mua 5 (88 xu).
- Tổng cược = `STEPS[bậc cược] × EXTRA_BET_STEPS[bậc mua]` (`scripts/T557/MoneyDataStore9991.js`), từ **200 đ**
  (`25 × 8`) tới **5.500.000 đ** (`62.500 × 88`). Ảnh luật `page_0.png` nói đúng vậy: "tổng cược là 200đ, 1.000đ,
  2.000đ…" và "giá trị 1 xu = 25đ".
- Game **không mang gì** từ phiên trước ⇒ `TrialCarries.None`, `extendData` không có ô nào khác.
- Hũ trong khung vào bàn: ô `jackpot` mang **32 quỹ** (§7); kênh đẩy `presence-9991-jackpot`.
- Phiên đang mở gửi kèm dưới khoá `<userId>` (§4.4).

## 3. Lệnh lên

| `cmd` | Nghĩa | Thân |
|---|---|---|
| `jg` | vào bàn | `commandId` |
| `ng` | vòng tính tiền | `betId` (hai ký tự), `commandId` |
| `fo` | chọn kiểu vòng miễn phí | `option` 1 (FREE GAME) hoặc 2 (TOP UP), `commandId` |
| `fg` | một vòng miễn phí (cả hai kiểu) | `commandId` |
| `mg` | một lượt mở bát vàng | `index` 0–11, `commandId` |
| `glt` | xin khung mới nhất | `commandId` |
| `ngt`, `fot`, `fgt`, `mgt`, `lgt` | bốn lệnh chơi thử | như trên, không chạm tiền |

Game này **không có** `rg` — `Cc30SlotRefusal.OutOfTurn` là câu trả lời nếu nó tới.

Ô bát vàng: client đổi (hàng, cột) thành một số `4 × (hàng − 1) + cột − 1`, hàng 1–3, cột 1–4
(`scripts/T559/MiniGameDirector9991.js:363`) ⇒ **0…11**. Hết 25 s client tự bấm một ô chưa mở
(`…:341-356`, `randomTreasueValue`).

## 4. Khung xuống

Một khung = `{"9991": {"data": { … }}}` (biến thể A). Dưới đây là mọi ô bản ghi thật dùng; ô nào bản ghi không có
thì **không gửi**.

### 4.1 Đầu khung và tổng

| Ô | Nghĩa |
|---|---|
| `id`, `userId`, `serviceId`, `commandId`, `version`, `betId`, `isFinished`, `isTrialMode`, `stateType` | đầu khung chung (xem `NguLongFrames.Head`); `stateType` = `"9991"` |
| `winAmount` | tổng tiền phiên trả tới lúc này (chỉ gửi khi > 0) |
| `winJackpotAmount` | phần hũ trong đó (chỉ khi phiên đã nổ hũ) |
| `updateTrialBet` | chỉ chơi thử |

### 4.2 Ba lưới của phiên

| Ô | Nghĩa |
|---|---|
| `normalGameMatrix` | 15 tên ô của vòng tính tiền, **theo cột** (`reel·3 + row`) |
| `normalGameTableFormat` | `[3,3,3,3,3]` |
| `normalGamePayLines`, `normalGameWinAmount` | chỉ khi vòng tính tiền có thắng |
| `freeGameMatrix`, `freeGameTableFormat` | lưới vòng miễn phí gần nhất; với TOP UP là **bàn dính** |
| `freeGamePayLines` | chỉ khi vòng miễn phí vừa rồi có dòng thắng |
| `freeGameTotal`, `freeGameRemain`, `freeGameWinAmount` | số vòng miễn phí đã cấp / còn lại / tiền chúng đã trả |
| `bonusGameMatrix` | 12 giá trị của bát vàng, **theo ô** (0 = chưa mở) |
| `bonusGameTableFormat` | `[3,3,3,3]` |
| `bonusGameTotal`, `bonusGameRemain`, `bonusPlayRemain` | 1 / 1 / số lượt mở còn lại (12 → 6); khi xong thì bỏ `bonusPlayRemain` |

🔴 `freeGameMatrix` của khung **`fo` chọn TOP UP** là **lưới của vòng tính tiền** (bản ghi phiên 3 khung 1): client
cần nó để biết sáu ô `A` dính nằm đâu. Chọn FREE GAME thì khung `fo` **không có** `freeGameMatrix` (phiên 4 khung 1).

### 4.3 `extend`

| Ô | Nghĩa |
|---|---|
| `extraBetOption` | **chuỗi** khoá bậc mua vàng, ví dụ `"5"` |
| `scatter` | `["<ô>;<giá trị>", …]` — Scatter của vòng tính tiền, dính suốt phiên |
| `winScatterCredit`, `winScatterAmount` | tổng giá trị Scatter (xu) và quy ra tiền (`× xu`) |
| `freeSpinOption` | `[1, 2]` khi vòng tính tiền mở lựa chọn; biến mất sau khi chọn |
| `freeGameType` | 1 hoặc 2, sau khi chọn |
| `freeGameRealPlay` | số vòng miễn phí đã quay (1…) |
| `totalScatterCredit` | FREE GAME: tổng xu ngọc đã trả (chỉ xuất hiện từ viên ngọc đầu) |
| `scatter1`, `scatter2` | TOP UP: ngọc xanh / ngọc vàng, cùng dạng `"<ô>;<giá trị>"` |
| `sumScatterInfo` | TOP UP: `"<tổng xanh dương>;<tổng xanh lá>;<tổng vàng>"` |

### 4.4 `lastEvent` — đúng **một** khoá kết quả

| Lệnh | Khoá | Ô bên trong |
|---|---|---|
| `ng` | `normalGameResult` | `matrix`, `winAmount`, `payLines`, `scatter`, `winScatterCredit`, `winScatterAmount`, `freeSpinOption`, `bonusGame` (=1 khi mở bát vàng) |
| `fo` | `freeGameOptionResult` | `freeSpin`, `freeGameType`, `scatter` |
| `fg` kiểu 1 | `freeGameResult.freeGame` | `matrix`, `winAmount`, `payLines`, `totalScatterCredit`, `winScatterAmount`, `jackpotInfo`, `freeGameRealPlay` |
| `fg` kiểu 2 | `freeGameResult.topUp` | `matrix`, `winAmount`, `scatter`, `scatter1`, `scatter2`, `sumScatterInfo`, `jackpotInfo`, `freeGameRealPlay` |
| `mg` | `bonusGameResult` | `symbolMini` (1–4), và khi xong thêm `jackpotId`, `jackpot` |

Mọi `lastEvent` kèm `commandId` của chính lệnh đó.

🔴 **Khung tiếp phiên (`<userId>` trong khung vào bàn) phải mang `lastEvent` đúng một khoá kết quả** — bẫy chung của
nhóm (phiếu chung của nhóm Ktek, bài học 625; [`KHAO-SAT-KTEK.md`](KHAO-SAT-KTEK.md)): `normalSpinResult` khi chưa quay vòng miễn phí nào, ngược lại
kết quả vòng miễn phí cuối. Thứ tự nhánh tiếp phiên của client
(`scripts/T561/SlotGameWriter9991.js:14-230`): ① `bonusGameRemain > 0` **và** `extend.freeSpinOption` ·
② `bonusGameRemain > 0` · ③ `extend.freeSpinOption` · ④ `freeGameRemain > 0`.

### 4.5 Dòng thắng (`payLines`)

`"<symbol>;<tiền 2 số lẻ>;<số cột>;<số cách>;<xu mỗi cách>"` — `scripts/T249/utils.js` `convertPayLineAllways`.
Bản ghi: `"44;250000.00;4;2;50"` = 2 cách × 50 xu × 2.500 đ = 250.000 ✓, và `"33;10000000.00;5;16;250"` ✓.
Ở game này dòng thắng **chỉ có năm ô** (Ngũ Long có bảy).

### 4.6 `jackpotInfo`

`"15;<khoá quỹ>;<tiền>"` — ví dụ `"15;TL_JP_5_GRAND;500001760"`. Client bỏ ô thứ nhất và lấy bậc hũ từ
`key.split("_")[3]` qua `JP_NAMES_ID` (`Config9991.js:74-79`: MINI 1, MINOR 2, MAJOR 3, GRAND 4).

### 4.7 Tên ô trên lưới

`Config9991.js:21-70` (`SYMBOL_NAME_LIST`, `SYMBOL_NAME_FREE_GAME_LIST`):

| Tên | Ý nghĩa |
|---|---|
| `2` | cá vàng (luôn vàng) |
| `3`/`33` · `4`/`44` · `5`/`55` · `6`/`66` | rồng · phụng · hổ · rùa, thường / vàng |
| `7`, `8`, `9` | chữ A, K, Q |
| `K` | **WILD** (quả cầu lửa) |
| `A` | **SCATTER** (cầu xanh, mang giá trị) |
| `A1` | ngọc xanh lá — vòng miễn phí kiểu 1 (vừa WILD vừa trả xu), và ngọc xanh của TOP UP |
| `A2` | ngọc vàng của TOP UP |
| `J` | +1 vòng, TOP UP |
| `10` | ô trống của TOP UP |

🔴 `DataStore9991.checkWrongDataTopUp` (`:174-183`) **ném lỗi** nếu một ô của `topUp.matrix` không thuộc
`["A","A1","A2","J","10"]`.

## 5. Bản ghi thật của server cũ

`_frompack/TutorialData9991.json`: 5 phiên (1, 1, 8, 8, 10 khung), tất cả `betId "55"` (xu 2.500, mua 88 xu,
tổng cược 220.000 = `updateTrialBet`). Đã soi từng ô; mọi phép cộng khớp:

| Phiên | Nội dung | Kiểm |
|---|---|---|
| 0 | một vòng thắng `44` ×2 cách ×50 | 250.000 ✓ |
| 1 | một vòng chỉ có 1 Scatter, **không trả** | `winScatterAmount 95.000` nhưng không có `winAmount` ✓ |
| 2 | 3 Scatter + 1 WILD ⇒ mở **bát vàng**; mở 7 ô `4,1,1,4,3,3,1` ⇒ ba con `1` ⇒ `TL_JP_5_MINI` 503.300 | hạt MINI 200 xu × 2.500 = 500.000 + góp 3.300 ✓ |
| 3 | 6 Scatter (tổng 288) ⇒ chọn **TOP UP** 6 vòng; đầy 15 ô ⇒ GRAND | 288 + 6×288 + (576+576+1728) = 4.896 xu × 2.500 = 12.240.000 ✓; tổng 75.000 + 12.240.000 + 500.001.760 = 512.316.760 ✓ |
| 4 | 6 Scatter (tổng 418) ⇒ chọn **FREE GAME** 8 vòng; mỗi `A1` trả 418 xu; vòng cuối nổ GRAND | 25.000 + 14.747.500 + 500.000.440 = 514.772.940 ✓ |

Ba điều chỉ bản ghi mới nói:

1. **Ngọc vàng `A2` của TOP UP** lấy **tổng bàn sau khi đặt xong ngọc xanh của chính vòng đó**, và **mọi** ngọc vàng
   của một vòng nhận cùng một giá trị. Phiên 3 khung 2: hai ngọc vàng cùng 576 = 288 (xanh dương) + 288 (một ngọc
   xanh vừa rơi). Khung 6: ngọc vàng thứ ba nhận 1.728 = 288 + 288 + 1.152.
2. **Ngọc xanh `A1` của TOP UP** luôn bằng **tổng xanh dương** (288 ở mọi khung của phiên 3), không đổi theo thời gian.
3. **TOP UP chỉ trả ở khung cuối**: `winAmount` của `topUp` chỉ có ở khung 7.

## 6. Bàn phụ (bát vàng)

Mở khi vòng tính tiền có **WILD** trên bàn (ảnh `page_0.png`/`INTRO_GAME_PLAY`: "`[K]` có cơ hội mở bát vàng"),
báo bằng `normalGameResult.bonusGame = 1` cùng `bonusGameRemain/Total = 1`, `bonusPlayRemain = 12`.
Lưới 3 hàng × 4 cột; mỗi lượt `mg` server ghi giá trị 1–4 vào `bonusGameMatrix[index]` và giảm `bonusPlayRemain`.
**Ba ô cùng giá trị** kết thúc bàn phụ, trả hũ bậc đó (`bonusGameResult.jackpotId`, `.jackpot`).

## 7. Hũ: 32 quỹ theo bậc cược

Khoá quỹ = `JP_PREFIX_EVENT + <khoá bậc CƯỢC> + "_" + <bậc hũ>` — `scripts/T322/Jackpot.js` lấy
`findKeyByValue(STEPS, currentBetData)`, `Jackpot9991.js` không ghi đè chỗ đó (khác Ngũ Long, nơi quỹ theo bậc MUA).
⇒ **8 bậc cược × 4 bậc hũ = 32 quỹ**, `TL_JP_1_MINI` … `TL_JP_8_GRAND`, đúng 32 khoá của
`Config9991.js DEFAULT_TRIAL_JACKPOT` và của `trialJpl` trong bản ghi.

`ICc30Slot.PoolBet` giữ mặc định (chính bet đó) ⇒ hạt nhân theo `bet.Coin`:
**MINI 200 · MINOR 2.000 · MAJOR 20.000 · GRAND 200.000 xu**. Kiểm: `TL_JP_5_MINI` 200 × 2.500 = 500.000 (bản ghi
503.300, chênh là phần góp) ✓; `TL_JP_8_GRAND` của `trialJpl` = 200.000 × 62.500 = 12.500.000.000 ✓.

Sảnh đọc những bậc nào:

- Bảng `mucCuocJackpots` của cả hai cổng có bốn dòng `kts_9991`: `TL_JP_1_GRAND`, `TL_JP_2_GRAND`,
  `TL_JP_3_GRAND`, `TL_JP_5_GRAND`.
- `jackpotConfig.json:58` (đã có sẵn, khớp từng byte với `scripts/T588/JackpotConfigManager.ts:111` ở cả hai client):
  `{"jackpotKeys": ["TL_JP_2_GRAND","TL_JP_5_GRAND","TL_JP_6_GRAND"], "indexKey": "0"}` — nhãn trên ô sảnh lấy
  khoá **cuối**, tức bậc **6**.

⇒ hợp của hai nguồn là **bậc 1, 2, 3, 5, 6** (phiếu ghi "1, 2, 5, 6" — **thiếu bậc 3**; đã báo lead).

## 8. Từ chối

Theo họ cc30 (`Cc30SlotRefusal`): sai lượt ⇒ `OutOfTurn`; `betId` không thuộc thang ⇒ `BadBet`; game đóng công tắc
⇒ `Closed`; thiếu tiền ⇒ `NoFunds`. `rg` luôn `OutOfTurn`.

## 9. Câu đã chốt

| # | Câu | Chốt |
|---|---|---|
| 1 | Quỹ theo bậc cược hay bậc mua? | **Bậc cược** — `T322/Jackpot.js`, `Jackpot9991.js` không ghi đè |
| 2 | Cá vàng có bản thường không? | Không. `ExtraBetDetailDialog9991.js` cho sprite `22` dùng chung sprite `2`, và `PAY_TABLE` cho hai tên cùng một hàng ⇒ trên dây chỉ có `2` |
| 3 | Chữ A/K/Q có trả không? | **Có**, 5/9/12 xu — `page_1.png`. `Config9991.PAY_TABLE` không có chúng vì bảng đó chỉ vẽ popup năm linh vật |
| 4 | WILD rơi cột 1 và cột 5 không? | **Không** — `Config9991.js:45-51` `SYMBOL_NAME_LIST` cho cột 1 và cột 5 không có `K`. Khung mẫu có `K` ở ô 0 là bản ghi **chơi thử**; theo cấu hình client để không "nhảy hình" lúc cuộn |
| 5 | Bát vàng trả bậc hũ nào? | **Mua 1–2 ⇒ MINI, MINOR. Mua 3–5 ⇒ cả bốn bậc.** Ba nguồn **không** mâu thuẫn: ngoặc "Mở khoá hũ xu" của `page_2.png` và mũi tên của `page_3.png` ghi bậc mua 1–2 cạnh MINI/MINOR và bậc 3–5 cạnh MAJOR/GRAND, mà chữ "mở khoá" là **cộng dồn** — bậc 3 trở lên mở thêm MAJOR và GRAND chứ không bỏ hai bậc dưới; `ExtraBetDetailDialog9991.js:121-127` chỉ chọn **ảnh nền** nên không nói gì về bậc trúng; và bản ghi (mua bậc 5 trúng MINI) khớp đúng cách đọc cộng dồn. Lead chốt 27/12 |
| 6 | Hũ của vòng miễn phí? | MINOR (mua 1–2) / GRAND (mua 3–5) — đúng `FreeGameDirector9991.js:23-30` và `TopUpDirector9991.js:50-58` chọn nền theo `khoá mua < 3` |
| 7 | Đầy 15 ô TOP UP có tự nổ hũ không? | Không: hũ của vòng miễn phí là một lần quay **mỗi lượt**, báo ở khung cuối. Để cả hai thì vượt 95 % (xem [`THIET-KE-SLOT-KHO-BAU-TU-LINH.md`](THIET-KE-SLOT-KHO-BAU-TU-LINH.md) §7) |
