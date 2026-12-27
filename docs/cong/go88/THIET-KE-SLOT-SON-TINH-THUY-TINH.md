# Thiết kế: Sơn Tinh Thuỷ Tinh (625) trên ngăn xếp slot cc30

Ngày: 2026-12-27 · Trạng thái: ĐANG LÀM (gói 1 chat 41 đợt 4 — luật thuần và bài đo).
Dây: [`HOP-DONG-SON-TINH-THUY-TINH.md`](HOP-DONG-SON-TINH-THUY-TINH.md).
Khuôn chung của họ: [`THEM-SLOT-KTEK.md`](THEM-SLOT-KTEK.md) · [`KHAO-SAT-KTEK.md`](KHAO-SAT-KTEK.md) §3.2 (biến thể A).

Mục lục: 1 Quyết định · 2 Luật thuần · 3 Phiên và bước · 4 Cược, hũ, tỉ lệ trả · 5 Bảng DB · 6 Can thiệp của admin ·
7 Danh sách hũ công khai · 8 Trang quản trị · 9 Lịch sử · 10 Đối soát và nén · 11 Kiểm thử · 12 Còn lại

## 1. Quyết định

Bản thứ hai của họ slot cc30, sau The Witcher 620 ([`THIET-KE-SLOT-WITCHER.md`](THIET-KE-SLOT-WITCHER.md)). Dùng lại nguyên
ngăn xếp đó: bảng phiên `game.cc30_slot_*`, loại tài khoản AK 67, loại tham chiếu RK 25, khoá chống trùng
`cc30slot:<phiên>:<bước>` — **không xin số mới nào**.

Ba điều riêng của bản này:

1. 🔴 **Bản đầu tiên của họ trả theo DÒNG cố định**, không theo "cách thắng". Phần đọc 20 dòng nằm ở tầng họ
   (`Games.Slots/Cc30/Lines.cs`: `LineTable`, `PayLineWin`), do chat 47 viết và bốn bản Ktek còn lại (9710, 9848, 9968,
   9988) dùng chung. Bản 9999 chỉ góp **bảng dòng của nó** (`SonTinhThuyTinhSymbols.LineRows`).
2. **Wild lớn**: trên guồng 2 và guồng 4, Wild phủ **cả cột hoặc không ô nào**. Client dựng Wild cao ba ô từ một ô `"K"` ở
   hàng trên cùng của guồng ấy (`T312/SlotTableMergeSymbol9000.js:13-32`) rồi **xoá trắng** hai ô dưới
   (`T543/SlotReelTransformSymbol9999b.js:16-29`) ⇒ một ô `"K"` lẻ ở guồng 2 hoặc 4 sẽ che mất ô khác mà không ai thấy.
3. **Một quỹ hũ cho MỖI mức cược** (khác The Witcher, vốn chỉ có một quỹ). Khoá quỹ là
   `STTT_JACKPOT_<xu mỗi dòng>`, **không có đuôi bậc**: `T537/Jackpot9999b.js:25` đè lớp cha và tra
   `jackpotData[String(currentBetData / PAY_LINE_LENGTH).replace(".", "")]`. Khoá do bản tự đặt trong
   `ICc30SlotFrames.PoolKeyOf`, tầng họ không đổi.

## 2. Luật thuần (`backend/src/Games.Slots/SonTinhThuyTinh/**`, không I/O)

Lưới 5 × 3, **20 dòng cố định** (`Sprites/info6.png`, `T537/Config9999b.js:103-124 PAY_LINE_MATRIX`), trả trái sang phải
**từ guồng 1**, các ô phải liên tiếp; mỗi dòng chỉ trả **một** cách đọc, cách tốt nhất.

| Ký hiệu | mã | ô dây | 2 ô | 3 ô | 4 ô | 5 ô |
|---|---|---|---|---|---|---|
| Vua Hùng | 1 | `"2"` | 2 | 60 | 200 | 1000 |
| Voi | 2 | `"3"` | — | 40 | 100 | 300 |
| Ngựa | 3 | `"4"` | — | 40 | 100 | 300 |
| Gà | 4 | `"5"` | — | 30 | 80 | 200 |
| Hổ | 5 | `"6"` | — | 20 | 60 | 140 |
| Gấu | 6 | `"7"` | — | 15 | 40 | 120 |
| Bánh chưng | 7 | `"8"` | — | 10 | 20 | 40 |
| Mâm xôi | 8 | `"9"` | — | 12 | 35 | 80 |
| Cá | 9 | `"10"` | — | 5 | 10 | 20 |
| Cua | 10 | `"J"` | — | 5 | 10 | 20 |

Số là **xu**; một dòng cược **một xu**, nên tiền của một dòng = số trên × xu của mức cược (= `betValuePerLine`).

🔴 **Mã ký hiệu là chỉ số của chính client cộng một** (`SYMBOL_NAME_LIST`, `Config9999b.js:70-76`), nên thứ tự mã **không**
là thứ tự giá: mã 7 (bánh chưng, `"8"`) trả **thấp hơn** mã 8 (mâm xôi, `"9"`). Bản ghi khung xác nhận cả hai:
`"13;5;1000000.00;8"` = 40 xu cho 5 ô `"8"`, và `"17;4;875000.00;9"` = 35 xu cho 4 ô `"9"`.

- **Wild** (ô `"K"`, mã 11): thay mọi ký hiệu trả tiền, **không có giá của riêng nó**. Một dòng toàn Wild **không trả gì**
  (bản ghi: vòng nổ hũ có dòng 2, 8, 16 đều năm Wild và không dòng nào vào `payLines`). Client vẽ ba hình khác nhau cho
  cùng ô `"K"`: Mỵ Nương (KMN) ở guồng 1, 3, 5; Sơn Tinh (KST) ở guồng 2; Thuỷ Tinh (KTT) ở guồng 4
  (`T537/DataStore9999b.js:32-37`) — dây chỉ có một ô `"K"`.
- **Scatter** (ô `"A"`, mã 12): 3 / 4 / 5 ô **ở bất cứ đâu** trả 40 / 100 / 200 xu **và** mở 5 / 10 / 20 vòng miễn phí
  (`Sprites/info4.png`). 🔴 Tiền Scatter chỉ nằm trong `winAmount`, **không bao giờ** trong `payLines` — client ném bỏ mọi
  mục có ký hiệu `"A"` (`T537/DataStore9999b.js convertPayLine`). Thứ tự 3 → 5 vòng lấy từ bản ghi (`freeSpinCount` 5 cho
  3 Scatter); ảnh luật xếp hai cột ngược chiều nhau.
- **Bonus** (ô `"R"`, mã 13): 3 ô trở lên ở bất cứ đâu mở **mini pick** (`Sprites/info5.png`).
- **Hũ**: năm Wild **trên một dòng thắng** (TutorialText9999b.json `TEXT_WIN_JACKPOT`: "Nổ Hũ ngay khi xuất hiện 5 biểu
  tượng Wild trên cùng 1 dòng thắng"), bất kỳ dòng nào trong 20, không riêng ba hàng ngang. Nhiều dòng cùng đủ thì khung
  báo **dòng nhỏ nhất** (bản ghi: dòng 2, 8, 16 đều đủ, khung báo dòng 2).
- **Mini pick**: 15 rương, 100 × 8, 200 × 4, 400 × 3 (`Config9999b.js:87-95 TREASURE_VALUE`); người chơi mở **đúng 3**
  rương, mỗi rương trả `giá trị × xu` (`T541/MiniGameWriter9999b.js getBonusWinAmount = bet / 20 × sum`). Kỳ vọng
  3 × 2 800 / 15 = **560 xu** một lần mở.
- **Vòng miễn phí** dùng **đúng bộ cuộn của vòng tính tiền** (`SYMBOL_NAME_LIST_FREE` giống `SYMBOL_NAME_LIST` từng byte),
  nên nó cũng trả Scatter, cũng mở được mini pick, cũng nổ hũ, và **nổ lại thêm vòng** khi ra 3 Scatter.

### 2.1 Cuộn (chọn của server — client không giữ dải cuộn nào)

Guồng 1, 3, 5 bốc **từng ô** từ túi; guồng 2 và 4 **1/20** là Wild lớn phủ cả cột, còn lại bốc từng ô từ **cùng túi đó bỏ
Wild**.

| Vua | Voi | Ngựa | Gà | Hổ | Gấu | Xôi | Chưng | Cá | Cua | Scatter | Bonus | Wild |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| 20 | 40 | 40 | 60 | 90 | 120 | 180 | 260 | 340 | 340 | 52 | 46 | 134 |

Tổng guồng 1/3/5 = 1 722; tổng guồng 2/4 = 1 588.

## 3. Phiên và bước

Một phiên = một vòng tính tiền + (nếu mở) mini pick và/hoặc vòng miễn phí.

- Vòng tính tiền ra **cả** 3 Bonus và 3 Scatter ⇒ **mini pick chạy trước**, xong mới tới vòng miễn phí
  (`T541/MainGameWriter9999b.js`).
- Một **vòng miễn phí** cũng mở được mini pick; xong 3 lượt thì quay lại số vòng miễn phí còn nợ
  (`T541/FreeGameWriter9999b.js:160-215`, `makeScriptResume` dựng lại đúng cảnh ấy).
- **Nổ hũ không kết thúc phiên**: bản ghi nổ ở vòng miễn phí cuối, và `isFinished` chỉ bật vì hết vòng.
- `freeSpinCount` là **tổng số vòng miễn phí phiên đã cho**, nổ lại cộng dồn (client chỉ dùng nó cho màn "TotalWin" lúc
  đóng); `freeSpinRemain` là số còn lại, client đọc nó **tăng lên** để biết có nổ lại.
- 🔴 **Một bước = một giao dịch sổ cái** (`Cc30SlotSessionStore` của họ), khoá chống trùng `cc30slot:<phiên>:<bước>`.

### 3.1 15 rương bốc một lần, lộ dần

🔴 **Bốc đủ 15 rương và ghi xuống ngay lúc mini pick mở**, trong giao dịch của chính bước ấy, nên không ai lái được lượt
mở sau đó. Chúng nằm trong `Cc30SlotStep.State` (`SonTinhThuyTinhState.Boxes`), **không** nằm trong `Shown`:

- `Shown` chỉ mang `SonTinhThuyTinhSession.Revealed` — 15 số, 0 cho rương chưa mở.
- Khung, lịch sử và trang quản trị đều dựng từ `Shown`, nên **không chỗ nào lộ rương chưa mở**, kể cả sau khi phiên xong.
- Bài kiểm `What_a_step_shows_never_holds_a_chest_the_player_has_not_opened`; phép đột biến bỏ mặt nạ làm nó đỏ.

## 4. Cược, hũ, tỉ lệ trả

**Sáu mức cược**, một xu mỗi dòng × 20 dòng:

| Mức | 1 | 2 | 3 | 4 | 5 | 6 |
|---|---|---|---|---|---|---|
| Xu (`betValuePerLine`) | 25 | 50 | 250 | 500 | 2 500 | 25 000 |
| Tổng cược | 500 | 1 000 | 5 000 | 10 000 | 50 000 | 500 000 |

🔴 `BET_IDS "10-20-30-40-50"` và `STEPS` của `T537/Config9999b.js:14-30` là **chỗ chết**: server gửi thang trong
`extendData.mBet`, client dựng lại thang của mình từ đó (`T245/MoneyDataStore.js createDefaultBet`,
`T244/BaseHistory.js:82-87 setDynamicBet`, `T310/Director.js:325-332` đánh khoá theo **ký tự đầu** của id). Sáu mức là sáu
mức chính game biết: `DEFAULT_TRIAL_JACKPOT` (`Config9999b.js:127-134`) và `trialJpl` của bản ghi đều liệt kê đúng
25 / 50 / 250 / 500 / 2 500 / 25 000. Sảnh đọc ba khoá `STTT_JACKPOT_500`, `_2500`, `_25000` — đều nằm trong sáu.
(`Sprites/info1.png` chỉ cho một ví dụ: "DÒNG 20 · CƯỢC 50 · TỔNG 1K", tức xu × 20 = tổng.)

**Hũ**: một bậc GRAND, **một quỹ mỗi mức cược**; mầm **10 000 xu** của mức ấy, góp **1 %** tiền cược của mỗi vòng tính
tiền. Cả hai đọc thẳng từ bản ghi: `STTT_JACKPOT_2500` = 25 000 500 sau đúng một vòng 50 000 (mầm 10 000 × 2 500 cộng 1 %),
và cú nổ đưa `STTT_JACKPOT_25000` về 250 000 000 = 10 000 × 25 000.

**Tỉ lệ trả 95,10 %**, như nhau ở mọi mức cược (mầm hũ tính bằng xu nên co giãn theo mức). Phân rã mỗi vòng 20 xu:

| | xu | % tiền cược |
|---|---|---|
| Dòng | 13,258 | 66,29 % |
| Scatter | 0,459 | 2,29 % |
| Mini pick | 3,973 | 19,86 % |
| Hũ (mầm + 1 % góp) | 0,303 | 1,52 % |
| **Tổng** (đã nhân hệ số vòng miễn phí ×1,0580) | **19,020** | **95,10 %** |

Tần suất: vòng miễn phí 1/100,8 (5,53 vòng một lần mở, 5,85 kể cả nổ lại) · mini pick 1/141,0 · năm Wild trên một dòng
1/102 676.

## 5. Bảng DB

Gói 2. Dùng nguyên bảng của họ; migration trong dải **V1030–V1034**, mốc EF trong
`[20261229010000, 20261229020000)`: sáu hàng `game.cc30_slot_pool` (mầm 10 000 × xu, 100 bp), `game.game_switch` 625 **đóng**,
`game.session_game` 625.
Dòng của game trong danh mục [`../../README.md`](../../README.md) đi cùng gói đó: `tools/doc_refs.py` đòi mỗi game trong danh mục có một công tắc trong migration.

## 6. Can thiệp của admin

Bốn lệnh (`SonTinhThuyTinhOrders`), tất cả vừa với mọi mức cược: **nổ hũ GRAND** (1) · **mở vòng miễn phí** (2) ·
**mở mini pick** (3) · **không trúng gì** (4). Auto thua dùng cơ chế chung của họ (`Cc30SlotLevers.AutoLoseBp`).

## 7. Danh sách hũ công khai

`jackpotConfig.json:57` đã có sẵn `kts_9999` với ba khoá `STTT_JACKPOT_500`, `_2500`, `_25000` và `indexKey "0"`;
`BannerTaps.cs:125` đã liệt kê `kts_9999`; `SimmsJsonLobby` đã vá hàng hũ ghi nhầm `sceneName "g9999"` thành `g9999b`
(gói 0 chat 35) ⇒ **không cần vá client**. Ô sảnh là một dòng ở `Cc30LobbyTiles`.

## 8. Trang quản trị

Gói 3: một mục trong `Platform.Admin/web/src/cc30Slots.ts` với ảnh huy hiệu, ảnh ký hiệu của chính game trong
`web/public/cc30/625/` kèm `SOURCES.md`. Wild vẽ **cao ba ô** ở guồng 2 và 4 (`tall`), và đổi hình theo guồng (`swapped`:
KST ở guồng 2, KTT ở guồng 4).

## 9. Lịch sử

Gói 2. 🔴 Hai chiều ma trận **khác nhau**: `matrix` của khung sống đi **theo hàng** (`chỉ số = hàng × 5 + guồng`,
`scripts/T249/utils.js:533-541`), còn `matrixResult` của lịch sử đi **theo cột** (`guồng × 3 + hàng`,
`T536/SlotTableHistory9999b.js:20-45`). Luật và `Shown` giữ **một chiều duy nhất, theo cột**, như cả họ; chỗ đổi sang theo
hàng là **một chỗ**: lúc viết ô `matrix` của khung. Ba kiểu bước của lịch sử: `"normal"`, `"free"`, `"bonus"`
(`T536/BetDetailHistory9999b.js`).

## 10. Đối soát và nén

Gói 2. Theo họ: `HistoryRounds.Cc30SlotsAsync`, `HistoryWords.Cc30CodeOf`, `ServiceOf`, `SimmsJsonRest.AllGamesHistory`.

## 11. Kiểm thử

`backend/tests/Games.Slots.Tests/SonTinhThuyTinh*`, 23 bài:

- **`SonTinhThuyTinhRecordedTests`** — ba phiên mà server của nhà cung cấp đã chạy cho hướng dẫn của client
  (`_frompack/TutorialData9999b.json`): từng lưới, từng dòng, từng số tiền. Bắt được bảng trả, bảng dòng, chiều ma trận,
  Scatter trả ngoài `payLines`, mini pick ba lượt, nổ lại, và cú nổ hũ ở vòng miễn phí thứ năm.
- **`SonTinhThuyTinhRulesTests`** — Wild lớn nguyên cột, hũ trên dòng gãy, dòng toàn Wild không trả, rương chưa mở không
  lộ, lệnh admin, auto thua, lưới cho trang quản trị.
- **`SonTinhThuyTinhRtpTests`** — tỉ lệ trả tính **chính xác** (dạng đóng) và **mô phỏng** 1 000 000 vòng tính tiền khớp
  nhau; thêm một bài chứng minh máy phiên trả đúng bằng vòng lặp mô phỏng, đồng xu một.

Ba phép đột biến, đều đỏ (27/12):

| Đột biến | Bài đỏ |
|---|---|
| Bước mở mini pick ghi cả 15 rương vào `Shown` | `What_a_step_shows_never_holds_a_chest_the_player_has_not_opened` |
| Chỉ ba hàng ngang mới nổ hũ (bỏ 17 dòng gãy) | `Five_wilds_pop_on_a_crooked_line_too` |
| Wild nặng 135 thay vì 134 | `The_return_reckoned_exactly_is_the_approved_rate` |

## 12. Còn lại

- Gói 2: khung (`SonTinhThuyTinhFrames`, phương ngữ dài), migration V1030–V1034, nối sảnh / lịch sử / đối soát, host.
- Gói 3: trang quản trị, ảnh luật, e2e hai cổng.
- Công tắc 625 để **đóng** cho tới khi chủ dự án hoặc lead mở.
