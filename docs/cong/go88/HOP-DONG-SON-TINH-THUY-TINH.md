# Hợp đồng dây: Sơn Tinh Thuỷ Tinh (`kts_9999`, mã chuẩn 625)

Ngày: 2026-12-27 · Trạng thái: ĐANG DỰNG (gói 1 và gói 2 chat 41 đợt 4 — luật, khung dây, V1030, sảnh, lịch sử và trang
admin đã xong và xanh). Công tắc `game.game_switch` 625 vào **ĐÓNG**; mở khi chơi thử trên prod xong.

Mục lục: 1 Phạm vi và nguồn · 2 Vào bàn · 3 Lệnh lên · 4 Khung xuống (4.1 vào lại giữa phiên) · 5 Bản ghi thật của server cũ · 6 Hai chiều ma trận ·
7 Hũ: một quỹ mỗi mức cược · 8 Thang cược · 9 Câu đã chốt · 10 Chỗ cắm trong nền

Thiết kế (luật, tỉ lệ trả, bảng DB, quản trị): [`THIET-KE-SLOT-SON-TINH-THUY-TINH.md`](THIET-KE-SLOT-SON-TINH-THUY-TINH.md).
Nền chung của nhóm Ktek: [`KHAO-SAT-KTEK.md`](KHAO-SAT-KTEK.md) · [`THEM-SLOT-KTEK.md`](THEM-SLOT-KTEK.md).
Bản đi trước cùng dây: [`HOP-DONG-WITCHER.md`](HOP-DONG-WITCHER.md) · [`HOP-DONG-AN-KHE-TRA-VANG.md`](HOP-DONG-AN-KHE-TRA-VANG.md).

## 1. Phạm vi và nguồn

Một ô sảnh `kts_9999` "Sơn tinh thuỷ tinh", bundle `ktek_slot_9999`, cảnh `g9999b`, service `"9999"`, **biến thể A** của
dây slot Ktek ([`KHAO-SAT-KTEK.md`](KHAO-SAT-KTEK.md) §3.2: tên ô dài, thân lồng dưới `data["9999"].data`).

Nguồn (chỉ đọc, hai cổng trùng từng byte — `cmp` 2026-12-27):

| Viết tắt | Tệp (tính từ `assets/`) |
|---|---|
| S | `subgames/ktek_slot_9999/scripts` — mã của bundle |
| TDATA | `subgames/ktek_slot_9999/_frompack/TutorialData9999b.json` — **bản ghi khung THẬT của server Ktek**, sha256 `1f82c2c…c8d15da` |
| TTEXT | `subgames/ktek_slot_9999/_frompack/TutorialText9999b.json` — lời của hướng dẫn, trong đó có luật hũ |
| GSS | `scripts/T321/gameStateSlot.js` — máy trạng thái mạng slot đời cũ |
| DIR | `scripts/T310/Director.js` — đạo diễn chung slot đời cũ |
| UTIL | `scripts/T249/utils.js` — `convertSlotMatrixBatch1ToBase`, chiều của `matrix` |
| LOBBY | `backend/src/Platform.Api/Dialects/SimmsJson/Lobby/{go88,hitclub}.capturedLobby.json` |

Ảnh luật: `subgames/ktek_slot_9999/Sprites/info1.png` … `info6.png` (20 dòng, bảng trả, Wild và hũ, Scatter, Bonus,
sơ đồ 20 dòng).

## 2. Vào bàn

Như cả họ cc30 (xem [`HOP-DONG-WITCHER.md`](HOP-DONG-WITCHER.md) §2): socket.io v2, XOR, phong bì `q52`.

## 3. Lệnh lên

| Lệnh | Khi nào | Tham số |
|---|---|---|
| `ng` | vòng tính tiền | `betId`, `l` (số dòng), `betLines` |
| `fg` | một vòng miễn phí | — |
| `mg` | một lượt mở rương | `openCell` (0–14) |

`GSS:426-450 triggerSpinRequest` gửi `{betId, l, betLines?}`; `GSS:604-621 triggerMiniGame` gửi `openCell`. Không có `fo`
(bản này không cho chọn giữa các gói vòng miễn phí) và không có `rg`.

## 4. Khung xuống

Thân một bước nằm ở `data["9999"].data`. Các ô bản ghi có (khung nào không dùng thì **vắng mặt**, không gửi 0):

| Ô | Nghĩa |
|---|---|
| `id`, `userId`, `serviceId`, `commandId`, `version`, `stateType`, `rt` | khung chung của họ (`version` đếm bước 1, 2, 3…) |
| `betValuePerLine` | xu của mức cược — **một dòng cược một xu** |
| `betLines` | `[1..20]` |
| `winAmount` | tổng phiên đã trả, **có cả tiền hũ** |
| `matrix` | lưới của **vòng tính tiền**, 15 ô, **theo hàng** (§6) |
| `payLines` | dòng trúng của vòng tính tiền, `"<dòng>;<độ dài>;<tiền 2 số lẻ>;<ký hiệu>"` |
| `freeSpinRemain`, `freeSpinCount` | vòng miễn phí còn lại / tổng đã cho (nổ lại cộng dồn) |
| `matrixFreeSpin` | lưới của vòng miễn phí **vừa quay** |
| `miniGameRemain`, `miniGameCount` | lượt mở còn lại / số mini pick phiên đã mở |
| `miniGameMatrix` | 15 số, **0 cho rương chưa mở** |
| `jackpot` | tiền hũ đã nổ |
| `isFinished` | phiên đã xong |
| `lastEvent` | bước vừa rồi: `normalSpinResult` / `freeSpinResult` / `miniGameResult`, cộng `commandId` |

`lastEvent.normalSpinResult` và `lastEvent.freeSpinResult` mang `matrix`, và khi có thì `winAmount`, `payLines`,
`payLineJackPot`, `jackpot`, `freeSpin` (số vòng mở ra), `miniGame` (1 khi mở mini pick). `lastEvent.miniGameResult` là
**một số**: giá trị của rương vừa mở.

🔴 `winAmount` của **sự kiện** (`freeSpinResult.winAmount`) **không** tính tiền hũ; `winAmount` của **phiên** thì có.
Bản ghi: phiên 269 635 000 = 250 010 000 (hũ) + 19 625 000 (nhà trả).

🔴 Tiền Scatter chỉ vào `winAmount`, không vào `payLines`: client ném bỏ mọi mục ký hiệu `"A"`
(`S/T537/DataStore9999b.js convertPayLine`). Bản ghi xác nhận: 3 Scatter ⇒ `winAmount` 1 000 000 (40 xu × 25 000) và
`payLines` vắng mặt.

### 4.1 Vào lại giữa phiên (`client-join-game-result`)

Phiên đang mở đi kèm trả lời của lệnh vào bàn, **dưới khoá là id người chơi** (`Cc30SlotGame.JoinAsync`:
`result[socket.UserId]`), không phải dưới mã dịch vụ và không lồng trong `data`. Khung mang đúng các ô ở §4 mà
`MainGameWriter9999b.js:21-35` đọc để vẽ lại: `matrix`, `payLines`, `miniGameRemain`, `winAmount`, `betValuePerLine`,
`miniGameMatrix`, `freeSpinRemain`, `matrixFreeSpin`, `freeSpinCount`.

🔴 **Khung vào lại VẪN phải có `lastEvent`, và trong đó phải có một kết quả.** Đường vào lại đi qua người viết dùng
chung của họ trước: `T310/Writer.js:10-15` `makeScriptResume` gọi `gSlotDataStore.formatData(t)` rồi mới chạy người viết
của bản. `formatData` (`S/T537/DataStore9999b.js:42-68`) đọc `t.lastEvent` rồi lần lượt `miniGameResult`,
`freeSpinResult`, `normalSpinResult`; không có ô nào thì nó rơi vào nhánh cuối và **ném lỗi** `undefined.type`, cảnh
game chết ngay khi vào lại. Lượt chạy trình duyệt 27/12 bắt đúng lỗi này
(`Cannot read properties of undefined (reading 'normalSpinResult')`).

Máy chủ gửi kết quả của **vòng quay phiên đang đứng**: đã quay vòng miễn phí thì `freeSpinResult` với lưới
`matrixFreeSpin`, còn lại `normalSpinResult` với lưới `matrix` — kèm `winAmount` và `payLines` của vòng đó khi có, và
`miniGame: 1` khi còn rương chưa mở (đó là ô mà `FreeGameWriter9999b.js:10-30` đọc để quay lại bàn rương).
**Không bao giờ** gửi `miniGameResult` ở đây: nhánh ấy của `formatData` giữ mỗi con số và bỏ trống `lastEvent.matrix`,
mà `MainGameWriter9999b.js:559` có đọc. **Không bao giờ** gửi `freeSpin`: vòng quay đã mở số vòng đó một lần rồi, nói
lại là mở cutscene lần hai; còn lại bao nhiêu thì `freeSpinRemain` đã nói.

## 5. Bản ghi thật của server cũ

TDATA có **ba phiên, 11 bước** — đã chạy lại trọn vẹn qua luật thuần
(`backend/tests/Games.Slots.Tests/SonTinhThuyTinhRecordedTests.cs`, xanh):

| Phiên | Bước | Cái gì |
|---|---|---|
| 1 | 1 | `betValuePerLine` 2 500; ba con Voi trên dòng 1 ⇒ `payLines ["1;3;100000.00;3"]`, xong |
| 2 | 1–4 | `betValuePerLine` 25 000; ba ô Bonus mở mini pick, ba lượt mở ra 100 / 100 / 100 |
| 3 | 1–6 | ba Scatter trả 40 xu và mở 5 vòng; vòng 5 có hai Wild lớn và Wild ở hàng trên của ba guồng kia ⇒ `payLineJackPot ["2;5;250010000.00;K"]` |

Từ bản ghi suy ra và đã ghim thành bài kiểm: bảng trả (`"3"` × 3 = 40, `"6"` × 3 = 20 và × 5 = 140, `"5"` × 4 = 80,
`"3"` × 4 = 100, `"9"` × 4 = 35, `"8"` × 5 = 40, `"7"` × 3 = 15), mầm hũ 10 000 xu, góp 1 %, và thứ tự mini pick trước
vòng miễn phí.

## 6. Hai chiều ma trận

🔴 Cạm bẫy lớn nhất của bản này:

| Ô | Chiều | Chỉ số | Nguồn |
|---|---|---|---|
| `matrix`, `matrixFreeSpin` (khung sống) | **theo hàng** | `hàng × 5 + guồng` | `UTIL:533-541 convertSlotMatrixBatch1ToBase` |
| `matrixResult` (chi tiết lịch sử) | **theo cột** | `guồng × 3 + hàng` | `S/T536/SlotTableHistory9999b.js:20-45`, và `showPaylinePerline` tra `symbolNode.children[guồng × 3 + hàng]` |

Luật thuần và `Cc30SlotStep.Shown` giữ **một chiều duy nhất: theo cột**, như cả họ (`Cc30SlotGrid.Cells`). Khung đổi sang
theo hàng **đúng một chỗ**, lúc viết `matrix`; lịch sử gửi thẳng.

## 7. Hũ: một quỹ mỗi mức cược

`S/T537/Jackpot9999b.js:25` đè lớp cha của họ và tra
`jackpotData[String(currentBetData / PAY_LINE_LENGTH).replace(".", "")]` ⇒ khoá quỹ là
**`STTT_JACKPOT_<xu mỗi dòng>`**, không có đuôi bậc, và **mỗi mức cược một quỹ** (khác The Witcher, một quỹ chung).
`JP_NAMES ["GRAND"]`, `JP_PREFIX_EVENT "STTT_JACKPOT_"` (`Config9999b.js:11-12`). `IS_SHOW_JACKPOT_EXPLOSION` không khai,
nên các nhánh "nổ hũ" của lớp cha là mã chết với bản này.

Sáu khoá, đúng sáu mức cược: `STTT_JACKPOT_25`, `_50`, `_250`, `_500`, `_2500`, `_25000` (TDATA `trialJpl`).

**Luật nổ**: năm Wild trên **một dòng thắng** — TTEXT `TEXT_WIN_JACKPOT`: *"Nổ Hũ ngay khi xuất hiện 5 biểu tượng Wild
trên cùng 1 dòng thắng"*. Bất kỳ dòng nào trong 20, không riêng ba hàng ngang. Nhiều dòng cùng đủ ⇒ khung báo **dòng nhỏ
nhất** (bản ghi: dòng 2, 8, 16 đều năm Wild, khung báo dòng 2 và không dòng nào vào `payLines`, vì Wild không có giá
riêng).

Sảnh: `jackpotConfig.json:57` đã có `kts_9999` với `jackpotKeys ["STTT_JACKPOT_500","STTT_JACKPOT_2500",
"STTT_JACKPOT_25000"]` và `indexKey "0"`; `BannerTaps.cs:125` đã liệt kê ô này; `SimmsJsonLobby` đã sửa `sceneName` sai
`"g9999"` thành `"g9999b"` (gói 0 chat 35) ⇒ **không cần vá client**.

## 8. Thang cược

Sáu mức, xu 25 / 50 / 250 / 500 / 2 500 / 25 000, tổng 500 / 1 000 / 5 000 / 10 000 / 50 000 / 500 000 (lead chốt
27/12). 🔴 `BET_IDS "10-20-30-40-50"` và `STEPS` của `Config9999b.js:14-30` là **chỗ chết** — server gửi thang trong
`extendData.mBet` và client dựng lại từ đó (`scripts/T245/MoneyDataStore.js createDefaultBet`,
`scripts/T244/BaseHistory.js:82-87 setDynamicBet`, `DIR:325-332` đánh khoá theo **ký tự đầu** của id).

## 9. Câu đã chốt

| # | Câu | Trả lời |
|---|---|---|
| 1 | Thang cược mấy mức? | Sáu (lead 27/12), theo `trialJpl` và `DEFAULT_TRIAL_JACKPOT`, không theo `BET_IDS` |
| 2 | Năm Wild phải thẳng hàng? | Không — bất kỳ dòng nào trong 20 (TTEXT `TEXT_WIN_JACKPOT`) |
| 3 | Mấy quỹ hũ? | Một quỹ mỗi mức cược, khoá theo xu mỗi dòng (`Jackpot9999b.js:25`) |
| 4 | Rương chưa mở có lộ không? | Không, ở đâu cũng không: 15 rương chỉ nằm trong `State`, `Shown` chỉ có rương đã mở |
| 5 | Vòng miễn phí ra 3 Scatter có trả tiền Scatter? | **Có**, 40 xu như lượt tính tiền (lead 27/12). Bản ghi không có ca nào; cùng bộ cuộn, cùng cách đọc, đã tính vào tỉ lệ trả |
| 6 | Scatter 6 ô trở lên? | **Như 5 ô**: 200 xu, 20 vòng (lead 27/12). Ảnh luật chỉ ghi 3, 4, 5 |

## 10. Chỗ cắm trong nền (gói 2)

Bản này **không xin** loại tài khoản hay loại tham chiếu mới: nó dùng nguyên lớp tiền của họ cc30 — ký quỹ `AccountKind`
67 (`Cc30SlotJackpot`), tham chiếu `LedgerReferenceKind` 25 (`Cc30SlotSession`), khoá chống trùng
`cc30slot:<phiên>:<bước>`, bảng `game.cc30_slot_*`. V1030 **không có DDL**, chỉ ba bảng tham chiếu: sáu dòng
`game.cc30_slot_pool` (gid 625, bậc 4 GRAND, mầm 10 000 xu của mức, góp 1 %), `game.game_switch` 625 đóng,
`game.session_game` 625.

| Chỗ | Tệp | Dòng thêm |
|---|---|---|
| Host | `Platform.GameHost/Games/Slots/Cc30/Cc30SlotHosting.cs` | một dòng trong bảng `Version` (tầng họ của lead, `357b03d02`) |
| Mã hoá dây | `Platform.Infrastructure/Hosting/WireDialect.cs` | 625 vào `GamesOf(SimmsJson)` |
| Sảnh (hũ theo khoá) | `Platform.GameHost/Games/Slots/LobbyJackpotRows.cs` | ô `kts_9999`, **mỗi quỹ một khoá** |
| Lịch sử | `Platform.Infrastructure/Lobby/HistoryRounds.cs` | tên, mã `ST`, và ván kể gì |
| Lịch sử mọi game | `Platform.Api/Dialects/SimmsJson/SimmsJsonRest.AllGamesHistory.cs` | `kts_9999` ⇄ `STTT:Son Tinh Thuy Tinh` |
| Trang admin | `Platform.Admin/web/src/cc30Slots.ts` + `web/public/cc30/625/` | một mục và 15 ảnh |

Ba chỗ bản này **chứng minh được là không phải đụng**, khác với lo ban đầu:

- **`Cc30SlotTrial` của tầng họ giữ nguyên** dù khung chỉ gửi **một** mục `trialJplWin`: `S/T309/TutorialMgr.js:525-530
  getLatestJackpot` gộp mục ấy vào danh sách đầy đủ theo khoá, nên client vẫn thấy đủ sáu quỹ thử.
- **Ma trận rương trong lịch sử**: `BetHistory.prefab:3219 `isFormatMatrix: true`` ⇒ `renderBonusTable` **hoán vị** ma trận
  bonus trước khi vẽ. Chỉ đổi **ô nào sáng**, không đổi tiền; server gửi `Revealed` nguyên si.
- **Bundle không có ảnh chữ tựa game** (bảng hiệu ở sảnh nằm ngoài bundle) ⇒ khối `art` của trang admin không có `title`.
