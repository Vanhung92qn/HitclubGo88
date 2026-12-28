# Hợp đồng dây: Bí Mật Cleopatra (`kts_9988`, mã chuẩn 630)

Ngày: 2026-12-28 · Trạng thái: **XONG** (phiếu 46 đợt 4, cả ba gói: luật, dây, trang quản trị + chơi thử).
Công tắc `game.game_switch` 630 vào **ĐÓNG**; mở khi chơi thử trên prod xong.

Mục lục: 1 Phạm vi và nguồn · 2 Vào bàn · 3 Lệnh lên · 4 Khung xuống · 5 Bản ghi thật của server cũ · 6 Chiều ma trận ·
7 Hũ: một quỹ mỗi mức cược · 8 Thang cược · 9 Gamble · 10 Câu đã chốt · 11 Chỗ cắm trong nền · 12 Chơi thử

Thiết kế (luật, tỉ lệ trả, bảng DB, quản trị): [`THIET-KE-SLOT-BI-MAT-CLEOPATRA.md`](THIET-KE-SLOT-BI-MAT-CLEOPATRA.md).
Nền chung của nhóm Ktek: [`KHAO-SAT-KTEK.md`](KHAO-SAT-KTEK.md) · [`THEM-SLOT-KTEK.md`](THEM-SLOT-KTEK.md).
Bản đi trước cùng biến thể A: [`HOP-DONG-WITCHER.md`](HOP-DONG-WITCHER.md) · [`HOP-DONG-SON-TINH-THUY-TINH.md`](HOP-DONG-SON-TINH-THUY-TINH.md).

## 1. Phạm vi và nguồn

Một ô sảnh `kts_9988` "Bí mật Cleopatra", bundle `ktek_slot_9988`, cảnh `g9988`, service `"9988"`, **biến thể A** của dây slot
Ktek ([`KHAO-SAT-KTEK.md`](KHAO-SAT-KTEK.md) §3.2: tên ô dài, thân lồng dưới `data["9988"].data`) — `Config9988.js` không có
`USE_SHORT_PARAM`.

Nguồn (chỉ đọc). Hai cổng: mọi tệp `.js` của bundle **trùng từng byte**; chỉ năm tệp `.meta` của thư mục script khác nhau
(uuid), và `TutorialData9988_VND.json` trùng băm.

| Viết tắt | Tệp (tính từ `assets/`) |
|---|---|
| S | `subgames/ktek_slot_9988/scripts` — mã của bundle |
| TDATA | `subgames/ktek_slot_9988/_frompack/TutorialData9988_VND.json` — **bản ghi khung của server Ktek**, sha256 `edab6b75ec2a4cc09fc7d96d57f23ccbe02498111cae1e0bdc5b7d1852c5d743` |
| CSV | `subgames/ktek_slot_9988/_frompack/infoPage2Left.csv`, `infoPage2Right.csv` — lời của hai ảnh luật |
| GSS | `scripts/T321/gameStateSlot.js` — máy trạng thái mạng slot đời cũ |
| UTIL | `scripts/T249/utils.js` — `convertSlotMatrixTBLR`, chiều của `matrix` |
| LOBBY | `backend/src/Platform.Api/Dialects/SimmsJson/Lobby/{go88,hitclub}.capturedLobby.json` |

Ảnh luật: `Sprites/_2/Info_Page1.png` (243 cách + thang cược), `Sprites/Info_Page2.png` (bảng trả), `Sprites/_2/Info_Page3.png`
(gamble), `Sprites/Info_Page4.png` (Scatter và Wild), `Info_Page5.png` (nổ hũ), `Info_Page6.png` (Bonus và Thần RA).

## 2. Vào bàn

Như cả họ cc30 (xem [`HOP-DONG-WITCHER.md`](HOP-DONG-WITCHER.md) §2): socket.io v2, XOR, phong bì `q52`.

## 3. Lệnh lên

Biến thể A gửi **tên sự kiện đầy đủ**: bảng rút gọn `y` của GSS:302-316 chỉ áp khi `useShortParam` (GSS:947-950).

| Sự kiện | Mã họ | Khi nào | Tham số | Nguồn |
|---|---|---|---|---|
| `client-normal-spin-request` | `ng` | mỗi lượt quay tính tiền | `betId`, `totalBet`, `l` | GSS:447, 470 |
| `client-free-spin-request` | `fg` | mỗi lượt miễn phí | — | GSS:520-533 |
| `client-mini-game-request` | `mg` | **mỗi lượt quay lại của bàn bonus** | `openCell: 0` | GSS:604-619; `T511/BonusGameDirector9988.js` `_sendSpinToNetwork` gọi `triggerMiniGame(0)` |
| `client-gamble-spin-request` | (không có mã rút gọn) | một lượt gamble, hoặc **lấy tiền** | `openCell` (1 trái / 2 phải), `totalBet` | GSS:669-693 |
| `client-get-last-transaction` | `glt` | vào lại / mất khung | — | họ |

🔴 **Bản này KHÔNG gửi `rg`.** "Quay lại" của bàn bonus là `mg` với `openCell: 0`, không phải `client-respin-request`.

🔴 **`totalBet: 0` nghĩa là LẤY TIỀN**, không phải cược 0: `GambleGameDirector9988.js` `takeWinClick()` gọi
`triggerGambleSpinRequest(LEFT, 0)`. Server không chuyển đồng nào và trả lại khung của lượt gamble mới nhất, mang `cId` của
chính lệnh này.

`client-gamble-spin-request` khai `resendCount: 100`, `shouldWaitForACK: true`, `canBeDuplicated: false`,
`timeWaitForEvent: 5000`, `recoverEvent: "PANIC"` (GSS:153-159) ⇒ client **gửi lại cùng `cId`**; server phải trả lời từ bước đã
ghi, không chơi lại.

## 4. Khung xuống

Thân lồng dưới `data["9988"].data` (biến thể A). Các ô TDATA thật sự mang, đếm trên 33 khung ghi được:

| Ô | Có ở | Nghĩa |
|---|---:|---|
| `id` · `serviceId` · `commandId` · `version` | 33 | phiên chơi, service, `cId` của lệnh, số thứ tự bước |
| `lastEvent` | 33 | đúng **một** trong `normalGameResult` / `freeGameResult` / `bonusGameResult` / `gambleResult`, kèm `commandId` |
| `isFinished` | 33 | phiên đã xong chưa — `makeScriptCheckGambleAvailable` đòi `isFinished && winAmount > 0` mới mời gamble |
| `betId` · `normalGameMatrix` · `normalGameTableFormat` | 27 | bàn của lượt tính tiền, giữ tới khung cuối của phiên |
| `extend` | 27 | xem dưới |
| `winAmount` | 18 | **tổng** phiên đã trả, kể cả hũ |
| `bonusGameTotal` · `bonusPlayRemain` · `bonusGameRemain` | 13/13/12 | 3 · 1 · số lượt quay lại còn |
| `freeGameTotal` · `freeGameRemain` · `freeGameTableFormat` · `freeGameWinAmount` | 11/10/10/10 | 10 · còn mấy lượt · `[3,3,3,3,3]` · tiền các lượt miễn phí trả, **không** kể hũ |
| `winJackpotAmount` | 5 | tiền hũ của phiên — **dính**, từ khung nổ tới khung cuối (bước 10→14), không chỉ ở bước nổ |
| `normalGamePayLines` · `normalGameWinAmount` | 2 | các cách của lượt tính tiền |
| `expiredTime` · `savedTimeOfPlaySession` | 6 | đếm ngược của gamble (cũng có trong `extend`) |
| `isTrialMode` · `trialWallet` · `trialJpl` | 33 | chỉ của chế độ chơi thử |

`extend` (27 khung): `expiredTime`, `savedTimeOfPlaySession` (27 mỗi ô), `bonusListInNormal` (24), `totalBonusCredit` (24),
`bonus` (23), `bonus1` (12), `bonusMatrix` (12).

`lastEvent`:

| Kết quả | Ô |
|---|---|
| `normalGameResult` | `matrix`, `winAmount`, `payLines`, `freeGame` (số lượt mở), `bonusGame` (số lượt quay lại), `bonus`, `gambleGame` (số lượt gamble được mời) |
| `freeGameResult` | `matrix`, `winAmount`, `payLines`, `jackpotInfo` (`"AICAP_JP_5_GRAND;50002000.00"`) |
| `bonusGameResult` | `matrix`, `matrixTransform`, `bonus`, `bonusTransform`, `bonus1`, `bonus1Transform`, `totalBonusCredit`, `winAmount` (chỉ ở bước cuối) |
| `gambleResult` | `gambleSpin` (số lượt còn) — **rỗng `{}`** khi thua |

**Chuỗi `payLines`**: `symbolId;amount;winReelCount;combination;payableSymbol[;multiplier]` —
`T511/DataStore9988.js` `convertPayLine`. Lượt tính tiền có **5** trường, lượt miễn phí có **6** (trường thứ sáu là hệ số nhân).
`amount` = `payableSymbol × combination × multiplier × xu`. Không có chỉ số dòng trên dây: `T519/SlotTablePayline9988.js`
`showNormalPayline(symbolId, winReelCount)` tự tô mọi ô mang ký hiệu đó (hoặc `"K"`) trên các cuộn `0…winReelCount-1`.

**Chuỗi `bonus` / `bonus1`**: `"index;value"` (`convertBonus`). `bonusTransform` là bàn **như lúc rơi** (mọi con Bọ trên bàn
trước khi gom), `bonus` là bàn **còn lại sau khi Thần RA gom**. `T519/InterlacedTable9988.js` `stopSpinWithEffect` vẽ cái
trước, `changeMatrix` (vào lại) vẽ cái sau.

🔴 `bonus1Transform` thì **không** theo lối đó: nó luôn **bằng** `bonus1`. Bước 16 của TDATA — lượt duy nhất có Thần RA rơi —
ghi `"0;424"`, `"10;424"` ở **cả hai** ô, tuy lúc rơi hai con RA còn trắng tay. Server ta ghi y vậy: cả hai ô lấy từ bàn
**sau** khi gom.

🔴 Thứ tự trong `bonusTransform` **không** phải lúc nào cũng tăng dần: bước 19 ghi `"9;88"`, `"4;38"`, `"13;18"`. Client đọc
từng mục một và tự xếp lại theo ô, nên thứ tự không phải một phần của hợp đồng — tập hợp mới là.

## 5. Bản ghi thật của server cũ

TDATA giữ 33 khung của bốn phiên nối nhau (xem bảng dưới). Nó là dữ liệu **hướng dẫn**: vài bước có 2–3 khung trùng
`version`/`commandId` cho các trạng thái hoạt ảnh, nên con số `trialWallet` không phải mô hình tiền đáng tin. Những gì nó
chứng minh chắc chắn: hình dạng ô, chuỗi `payLines`, thứ tự bước, và các số của hũ.

| Phiên | Bước | Nội dung |
|---|---|---|
| `1facb595` | 1 | lượt tính tiền trả `"5;32000.00;4;2;32"` ở `betId "40"`, mời gamble (`gambleGame: 5`) |
| `86e59787` · `af0f0e39` | 2–3 | một lượt trắng, một lượt trả `"2;1880000.00;4;2;188"` |
| `cb3471d1` | 4–14 | 3 Scatter ⇒ 10 lượt miễn phí; bước 10 (hệ số nhân 6) Wild đủ 5 cuộn ⇒ `jackpotInfo "AICAP_JP_5_GRAND;50002000.00"` |
| `f60ac860` | 15–27 | 5 con Bọ ⇒ bàn bonus; 12 lượt quay lại; `bonusGameRemain` 3,3,3,3,3,3,3,3,**2**,3,**2**,**1**; bước cuối trả `winAmount` 6.500.000 = `totalBonusCredit` 1.300 × xu 5.000 |
| `66a6a02a` | 28–30 | **gamble**: `gambleSpin` 4 → 3 → (rỗng). `winAmount` 6.500.000 → 13.000.000 → 26.000.000 → (không có). `isFinished` false, false, **true** |

🔴 Phiên gamble `66a6a02a` có **id riêng**, khác phiên bonus `f60ac860` trả tiền cho nó — nhưng `version` của nó chạy tiếp
14, 15, 16 chứ không về 1. Đó là đánh số của dữ liệu hướng dẫn, không phải ràng buộc của client: `_checkMismatchData`
(GSS:838-868) chỉ kiểm số thứ tự khi `t.id` **bằng** phiên đang nhớ, và `requestingNewPS` chỉ bật ở `ng` (GSS:445, 468). Một
phiên gamble mang id mới và `version: 1` đi qua phép kiểm ấy không một lời nào. Xem §9.

## 6. Chiều ma trận

`T511/DataStore9988.js` gọi `convertSlotMatrixTBLR` (UTIL:413) ⇒ `matrix[reel * 3 + row]`, hàng 0 ở **trên**: **đúng** cách
server xếp trong (`Cc30SlotGrid`). Không phải xoay như 9999.

## 7. Hũ: một quỹ mỗi mức cược

Khoá `AICAP_JP_<mức>_GRAND` (`JP_PREFIX_EVENT: "AICAP_JP_"`, `JP_NAMES: ["GRAND"]` — `Config9988.js:83-84`). Năm quỹ, mầm
10.000 xu của mức, góp 1 % — đọc ra từ `trialJpl` và `DEFAULT_TRIAL_JACKPOT` (xem thiết kế §4).

🔴 Hai nguồn trong repo kể hai danh sách khác nhau: `jackpotConfig.json:62` khai mức 1, 3, 5; `*.capturedLobby.json` có bốn
hàng cho mức 2, 3, 4, 5. Cả hai là lát cắt; ô sảnh khai **cả năm**.

## 8. Thang cược

Một lượt = 20 xu (`TOTAL_BET_CREDIT`). Năm mức: xu 25 · 50 · 250 · 500 · 5.000 ⇒ lượt 500 · 1.000 · 5.000 · 10.000 · 100.000
(`STEPS`). Một bậc cược thêm, khoá `"0"` (`EXTRA_BET_STEPS: [0]`) ⇒ `betId` "10" … "50".

🔴 `BET_IDS: "10-20-30-40-50-60-70-80"` (`Config9988.js:40`) là **mã chết** trừ `T244/JackpotHistory.js:36`, nơi nó dán nhãn
bảng lịch sử hũ. Thang thật về từ server trong `extendData.mBet`; client dựng lại thang của nó
(`T245/MoneyDataStore.js:11` `createDefaultBet`).

## 9. Gamble

Client: `GambleGameDirector9988.js`. `selectHand(t)` → `triggerGambleSpinRequest(t, winAmount)`; `takeWinClick()` →
`triggerGambleSpinRequest(LEFT, 0)`. Kết quả nó đọc là **hai ô**: `gambleResult.gambleSpin` (số lượt còn, `SlotGameWriter9988.js:190`
đọc `t.gambleSpin`) và `playSession.winAmount` (tổng mới). Thắng/thua suy ra từ `winAmount > 0` (`showCellResult`), và lớp da của
Cleopatra lấy theo `playTimes` (`setCleoSkin`). Đếm ngược lấy `extend.expiredTime` trừ 3 giây so với
`extend.savedTimeOfPlaySession`; hết giờ client **chỉ thoát tại chỗ**, không gửi gì.

Hình dạng server (lead chốt 27/12/2026): **mỗi lượt `gg` là một phiên trọn vẹn** — mở và xong trong cùng một giao dịch, một
bước `command = 6`, `version = 1`, `total_bet` = tiền đem nhân, `won` = 0 hoặc 2×. Lý do và các điều kiện kiểm:
[`THIET-KE-SLOT-BI-MAT-CLEOPATRA.md`](THIET-KE-SLOT-BI-MAT-CLEOPATRA.md) §5.

🔴 `isFinished` của khung gamble là của **lượt**, không phải của hàng phiên: `false` khi còn lượt (TDATA `gambleSpin` 4 rồi
3), `true` ở lượt kết thúc cuộc gamble — thua, hoặc thắng lượt thứ năm. Hàng phiên thì xong ngay khi ghi, vì tiền đã vào ví
sau mỗi lượt; nếu khung cũng nói "xong" thì `_checkGambleAvailable` (`SlotGameWriter9988.js:928-935`, đòi `isFinished` và
một khoản thắng) sẽ mời gamble lần nữa đè lên lượt đang chơi. Bỏ ngang giữa chừng không mất gì: `join` chỉ nối lại phiên
**chưa** xong (GSS:1129) và kho không giữ phiên nào mở.

Lấy tiền về (`totalBet` = 0) trả một khung `gambleResult: {}` với `winAmount` là khoản giữ lại, `isFinished: true`, và **id
riêng của lệnh** — không phải id phiên vừa lấy tiền: gửi lại id cũ ở `version` cũ sẽ bị `_checkMismatchData` đọc ra là bước
lộn thứ tự.

`extend.expiredTime` / `extend.savedTimeOfPlaySession` server ta luôn gửi **0 / 0**, như 27 trong 33 khung ghi được. Client
đọc 0 là "không có hạn nào" và tự đếm 58 giây theo đồng hồ của nó (`SlotGameDirector9988.js:347`,
`GambleGameDirector9988.js:87`; `expiredTime` qua `getGambleExpireData` thành −3.000, vẫn truthy, nên `getTimeRemain` ra
≈55 giây). Nhờ vậy khung không cần đồng hồ nào — `Cc30SlotHosting.Version` dựng khung không có dịch vụ.

Dòng lịch sử của một lượt gamble mang `metaData.prevPlaySessionId` và `metaData.gambleUserBet`; client tự dán nhãn
`"GameX2"` thay cho `"243"`: `T517/BetCellHistory9988.js:52-57` viết `isDefault ? "GameX2" : "GambleX2"`, và prefab
`_frompack/*/BetCellHistory9988.prefab` của bundle mang `isDefault = true` ở **cả hai** client (đã đọc prefab; lượt chạy
e2e 28/12 đọc được đúng chữ `GameX2` trên màn).

## 10. Câu đã chốt

| Câu | Trả lời | Bằng chứng |
|---|---|---|
| 50 dòng hay 243 cách? | **243 cách** | `Info_Page1.png` "Game 243"; `combination` của bảy bàn TDATA đúng bằng tích số ô từng cuộn; `BetCellHistory9988.js:52` |
| Mấy mức cược? | **năm** | `STEPS`, `DEFAULT_TRIAL_JACKPOT`, `trialJpl` đều năm |
| `J` hay `10` cao hơn? | **`J`** (12/8/6) hơn `10` (8/6/3) | `Info_Page2.png` trả theo bậc bài; TDATA `"J;300000.00;3;1;6;10"` |
| Vòng miễn phí mở thêm được không? | **không** | không bàn miễn phí nào trong TDATA có Scatter; nhánh `freeGame` của writer không đọc `freeGame` |
| Hũ nổ ở lượt tính tiền được không? | **không** | Wild chỉ có trong vòng miễn phí (`Info_Page4.png`, `Info_Page5.png`) |
| Bàn bonus trả từng bước hay một lần? | **một lần, ở bước cuối** | chỉ khung bước 27 có `winAmount` |
| Thần RA cũ có gom lại không? | **không** | `bonus1` đứng im `"0;424"`, `"10;424"` suốt bước 17→27 |

## 11. Chỗ cắm trong nền (gói 2 — xong)

Theo [`THEM-SLOT-KTEK.md`](THEM-SLOT-KTEK.md): `Cc30Slots.All`, `Cc30SlotHosting.Version` (`CleopatraFrames`),
`Cc30LobbyTiles.All`, `WireDialects.GamesOf`, `SimmsJsonRest.AllGamesHistory` (ô `Text`: `kts_9988` **có** trong
`allowShowGameYourBet`), `HistoryRounds` (tên, mã `CL`, dòng kết quả), migration V1056 — và cửa `gg` của họ
(`Cc30SlotWire`, `Cc30SlotGame.GambleAsync`/`CollectAsync`, `Cc30SlotTrial.Gamble`, `Cc30SlotSessionStore.GambleAsync`,
`Cc30SessionLine.GambleFollows`, `ICc30SlotFrames.Collected`), là phần tầng họ còn lại.

`jackpotConfig.json` và `BannerTaps` đã có sẵn ô `kts_9988` — không phải thêm.

## 12. Chơi thử (gói 3 — xong)

`e2e/genb-cleopatra-flow.mjs`, pha `cleopatra-flow` của [`../../../e2e/genb-local.mjs`](../../../e2e/genb-local.mjs): ô sảnh với
**năm** khoá hũ, vào bàn, một vòng quay không trúng gì (lưới trên màn đúng lưới khung gửi, mọi ô có ảnh), hai vòng server rút,
vòng miễn phí **bỏ ngang giữa chừng rồi vào lại**, bàn bonus (mọi lượt quay lại là `mg` `openCell: 0` — bài đếm và đòi
`client-respin-request` bằng **0** suốt cả lượt chạy), nổ hũ GRAND, một lượt nhân đôi rồi **lấy tiền về**, hai popup lịch sử,
ra sảnh, và tiền. Trang quản trị: pha `cc30slot-admin-cleopatra` (`E2E_CC30_GAME=630`) — chạy **cùng một ngăn xếp** với
`cleopatra-flow`, nếu không bước lưới chỉ nói "chưa ai chơi".

**Kết quả 28/12**: cả hai cổng xanh trọn pha trên cùng một bản mã — `PASS genb hitclub-cleopatra-flow` và
`PASS genb go88-cleopatra-flow`, mỗi lượt 14 bước cộng các phép kiểm chung (38 dòng `PASS`, 0 dòng `FAIL`), kèm
`PASS cc30slot-admin 21/21`. Bước tiền: 9 phiên mỗi cổng, `unbalanced: 0`, sổ khớp "mang vào − mọi khoản đặt + mọi khoản trả"
(Hitclub 5.088.200; Go88 5.116.900).

Hai chỗ của riêng popup lịch sử, mỗi chỗ trả giá bằng một lượt chạy đỏ:

- 🔴 **Popup chỉ xin đúng trang đầu, sáu dòng.** `BetHistory9988` gọi `getHistoryUserBetSlot` với `from = 0`, `size = 6` một lần
  rồi thôi — không cuộn, không xin thêm. Nên bài phải đọc lịch sử **trước** lượt nhân đôi: mấy lượt săn một vòng thắng đẩy vòng
  miễn phí, bàn bonus và cú nổ hũ khỏi trang một, và dòng cần soi biến mất dù sổ vẫn đủ.
- 🔴 **Nút đóng danh sách không phải nút prefab trỏ tới.** `BetHistory9988.prefab` nối **cả** `BetHistory.closeButton` lẫn
  `BetDetailHistory.closeButton` vào cùng một nút `Panel/Detail/Close` — nút ấy nằm trong thẻ chi tiết nên tắt theo thẻ, bấm vào
  không còn tác dụng. Nút đóng của chính danh sách là `Panel/History/ControlPanel/Close`; bài tìm nút tên `Close` bên trong
  `betHistoryNode` chứ không tin trường `closeButton`.
