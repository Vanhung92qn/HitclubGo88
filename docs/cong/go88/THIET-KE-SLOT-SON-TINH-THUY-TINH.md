# Thiết kế: Sơn Tinh Thuỷ Tinh (625) trên ngăn xếp slot cc30

Ngày: 2026-12-27 · Trạng thái: ĐANG LÀM (gói 1 và gói 2 chat 41 đợt 4 — luật, bài đo, khung dây, V1030, sảnh, lịch sử,
trang admin).
Dây: [`HOP-DONG-SON-TINH-THUY-TINH.md`](HOP-DONG-SON-TINH-THUY-TINH.md).
Khuôn chung của họ: [`THEM-SLOT-KTEK.md`](THEM-SLOT-KTEK.md) · [`KHAO-SAT-KTEK.md`](KHAO-SAT-KTEK.md) §3.2 (biến thể A).

Mục lục: 1 Quyết định · 2 Luật thuần · 3 Phiên và bước · 4 Cược, hũ, tỉ lệ trả · 5 Bảng DB · 6 Can thiệp của admin ·
7 Danh sách hũ công khai · 8 Trang quản trị · 9 Lịch sử · 10 Đối soát và nén · 11 Kiểm thử (11.1 chạy thử bằng trình duyệt) · 12 Còn lại

## 1. Quyết định

Bản thứ ba của họ slot cc30, sau The Witcher 620 và Ăn Khế Trả Vàng 624 ([`THIET-KE-SLOT-WITCHER.md`](THIET-KE-SLOT-WITCHER.md)). Dùng lại nguyên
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

XONG (gói 2). Dùng nguyên bảng của họ, **không một câu DDL**: `V1030_sontinhthuytinh.sql`, mốc EF
`20261229010000_SonTinhThuyTinh` (trong dải được cấp `[20261229010000, 20261229020000)`; V1031–V1034 còn trống). Sáu hàng
`game.cc30_slot_pool` (bậc 4, mầm 10 000 × xu ⇒ 250 000 … 250 000 000, góp 100 bp), `game.game_switch` 625 **đóng**,
`game.session_game` 625. Bài đọc lại trên PostgreSQL thật: `Platform.Ledger.Tests/Cc30Slot/SonTinhThuyTinhMigrationTests`
— so **thẳng với luật** (`SonTinhThuyTinhGame.Pools` và thang cược), nên bảng và mã không trôi khỏi nhau.
Dòng của game trong danh mục [`../../README.md`](../../README.md) đi cùng gói đó: `tools/doc_refs.py` đòi mỗi game trong danh mục có một công tắc trong migration.

## 6. Can thiệp của admin

Bốn lệnh (`SonTinhThuyTinhOrders`), tất cả vừa với mọi mức cược: **nổ hũ GRAND** (1) · **mở vòng miễn phí** (2) ·
**mở mini pick** (3) · **không trúng gì** (4). Auto thua dùng cơ chế chung của họ (`Cc30SlotLevers.AutoLoseBp`).

## 7. Danh sách hũ công khai

`jackpotConfig.json:57` đã có sẵn `kts_9999` với ba khoá `STTT_JACKPOT_500`, `_2500`, `_25000` và `indexKey "0"`;
`BannerTaps.cs:125` đã liệt kê `kts_9999`; `SimmsJsonLobby` đã vá hàng hũ ghi nhầm `sceneName "g9999"` thành `g9999b`
(gói 0 chat 35) ⇒ **không cần vá client**. Ô sảnh là **một dòng** ở `Cc30LobbyTiles.All`
(`new(SonTinhThuyTinhGame.Gid, "kts_9999", _ => true, SonTinhThuyTinhFrames.KeyOf)`): đẩy **cả sáu** quỹ, mỗi quỹ một
khoá `STTT_JACKPOT_<xu>`; client tra ba khoá ô của nó và bỏ qua phần còn lại. Game đóng thì không có quỹ nào ra
(`Cc30SlotPoolReader.ReadIconPoolsAsync` chỉ đọc game đang mở), nên không có số 0 bịa.

## 8. Trang quản trị

XONG (gói 2, gộp vào gói 2 theo lead 27/12): một mục trong `Platform.Admin/web/src/cc30Slots.ts` với ảnh huy hiệu
(Mị Nương) và 15 ảnh ký hiệu trong `web/public/cc30/625/` kèm `SOURCES.md`. Wild vẽ **cao ba ô** ở guồng 2 và 4 (`tall`),
và đổi hình theo guồng (`swapped`: KST ở guồng 2, KTT ở guồng 4).

🔴 **Ảnh là ảnh CẮT, không phải chép nguyên byte** như The Witcher: bundle này không có PNG riêng cho ký hiệu tĩnh, cả 15
frame mà mảng `symbols` của `_frompack/SlotSymbol9999b.prefab` trỏ tới đều nằm trong `_atlas/staticSymbols.png`. Mảng
`blurSymbols` của chính prefab ấy mới là 15 tệp `Sprites/*.png` rời — **ảnh nhoè lúc quay**, trùng tên y hệt, rất dễ chép
nhầm. Khung cắt, băm và lệnh cắt lại: `web/public/cc30/625/SOURCES.md`.

## 9. Lịch sử

Gói 2. 🔴 Hai chiều ma trận **khác nhau**: `matrix` của khung sống đi **theo hàng** (`chỉ số = hàng × 5 + guồng`,
`scripts/T249/utils.js:533-541`), còn `matrixResult` của lịch sử đi **theo cột** (`guồng × 3 + hàng`,
`T536/SlotTableHistory9999b.js:20-45`). Luật và `Shown` giữ **một chiều duy nhất, theo cột**, như cả họ; chỗ đổi sang theo
hàng là **một chỗ**: lúc viết ô `matrix` của khung. Ba kiểu bước của lịch sử: `"normal"`, `"free"`, `"bonus"`
(`T536/BetDetailHistory9999b.js`).

## 10. Đối soát và nén

XONG (gói 2). Theo họ: `HistoryRounds.NameOf` / `Cc30CodeOf` (mã `ST`) / `Cc30Result`, và
`SimmsJsonRest.AllGamesHistory` (`kts_9999` ⇄ `STTT:Son Tinh Thuy Tinh`). Ván kể một trong ba: "Vòng quay miễn phí",
"Bonus mở rương", "Nổ hũ GRAND".

## 11. Kiểm thử

Luật — `backend/tests/Games.Slots.Tests/SonTinhThuyTinh*`, 23 bài:

- **`SonTinhThuyTinhRecordedTests`** — ba phiên mà server của nhà cung cấp đã chạy cho hướng dẫn của client
  (`_frompack/TutorialData9999b.json`): từng lưới, từng dòng, từng số tiền. Bắt được bảng trả, bảng dòng, chiều ma trận,
  Scatter trả ngoài `payLines`, mini pick ba lượt, nổ lại, và cú nổ hũ ở vòng miễn phí thứ năm.
- **`SonTinhThuyTinhRulesTests`** — Wild lớn nguyên cột, hũ trên dòng gãy, dòng toàn Wild không trả, rương chưa mở không
  lộ, lệnh admin, auto thua, lưới cho trang quản trị.
- **`SonTinhThuyTinhRtpTests`** — tỉ lệ trả tính **chính xác** (dạng đóng) và **mô phỏng** 1 000 000 vòng tính tiền khớp
  nhau; thêm một bài chứng minh máy phiên trả đúng bằng vòng lặp mô phỏng, đồng xu một.

Khung và nền — gói 2:

- **`Platform.GameHost.Tests/Slots/SonTinhThuyTinhFramesTests`**, 9 bài: phát lại cả ba phiên của bản ghi qua luật rồi qua
  khung, so **từng khoá** với khung thật của server cũ (`TutorialData9999b.json` chép nguyên byte vào thư mục bài đo,
  sha256 `1f82c2c2…c8d15da`); thêm bài cho khoá quỹ thử, `extendData.mBet`, danh sách khoá của `Resume`, chỗ đổi chiều ma
  trận, và "không khung nào, không bước lịch sử nào lộ rương chưa mở".
- **`Platform.Ledger.Tests/Cc30Slot/SonTinhThuyTinhMigrationTests`** trên PostgreSQL thật (§5).
- **`Platform.GameHost.Tests/Composition`**: hai tệp vàng `gamehost.hitclub*.txt` thêm **đúng hai dòng** cho 625, và
  **không** thêm dòng nào cho kho phiên, bơm hũ, đồng hồ hay dịch vụ của họ — bằng chứng rằng cổng phục vụ hai bản vẫn
  chỉ có **một** bộ dịch vụ họ.

Ba phép đột biến, đều đỏ (27/12):

| Đột biến | Bài đỏ |
|---|---|
| Bước mở mini pick ghi cả 15 rương vào `Shown` | `What_a_step_shows_never_holds_a_chest_the_player_has_not_opened` |
| Chỉ ba hàng ngang mới nổ hũ (bỏ 17 dòng gãy) | `Five_wilds_pop_on_a_crooked_line_too` |
| Wild nặng 135 thay vì 134 | `The_return_reckoned_exactly_is_the_approved_rate` |

### 11.1 Chạy thử bằng trình duyệt thật (`e2e/genb-sontinhthuytinh-flow.mjs`, pha `sontinhthuytinh-flow`)

Mười hai bước qua chính cảnh `g9999` của client đã phát hành: mở công tắc trên database của lượt chạy, đăng nhập, hũ có
khoá ở sảnh, vào ô `kts_9999`, `jud` sáu khoá, một vòng không trúng, hai vòng server tự quay, vòng miễn phí, mini
pick 15 rương **bỏ dở giữa chừng rồi vào lại**, nổ hũ, hai popup lịch sử, ra sảnh. Chạy cùng `cc30slot-admin`
(`E2E_CC30_GAME=625`) nên cùng một lượt vừa chơi vừa xem trang quản trị.

🔴 **Một lỗi thật của máy chủ** mà bài đơn lẻ không thấy — khung vào lại thiếu `lastEvent` ⇒ cảnh game **chết** khi vào lại
giữa mini pick: `formatData` của họ đọc `t.lastEvent` trước khi người viết của bản chạy. Đã sửa:
`SonTinhThuyTinhFrames.ResumeEvent` (hợp đồng §4.1), thêm hai bài khung.

🔴 **Hai điều về chính game, không phải về bài test** — ai viết bài cho bản này phải biết trước:

| Điều | Hậu quả cho bài chạy |
|---|---|
| **Mini pick tự chọn hộ người chơi.** `MiniGameDirector9999b` hẹn giờ ngay khi bàn rương mở (`setTriggerMiniGame`, dòng 335-338) và `timeoutTriggerMiniGame` (339-348) **bốc ngẫu nhiên** một rương chưa mở khi giờ tới; `waitingTimeForAutoTrigger: 15` (dòng 33, không chỗ nào đè), nhãn nói thẳng "Hệ thống sẽ tự chọn sau: Ns". Người chơi bốc thì hẹn lại (268-278) | Không bao giờ ghim "đúng một rương đang mở": lượt 9 thấy ta xin `openCell: 2`, rồi 3,6 giây sau có `openCell: 10` **không ai bấm**, và 20,8 giây sau khi vào lại có thêm `openCell: 12`. Bài nay khẳng định **số học của máy chủ** (đã lộ + còn nợ = 3 lượt), bàn vẽ lại **ít nhất** phần máy chủ đã lộ, và rương chưa mở **không mang giá trị nào** |
| **Số vòng miễn phí không phải hằng số.** Lệnh của admin chỉ nói "quay ra lưới mở vòng miễn phí"; số Scatter trên lưới quyết định: 3 ⇒ 5 vòng, 4 ⇒ 10, từ 5 ⇒ 20 (`SonTinhThuyTinhSymbols.ScatterFreeSpins`) | Ghim 5 là đỏ ngay hôm lưới ra 4 Scatter (đã xảy ra, lượt 10: `freeSpinCount: 10`). Bài đọc số từ step của máy chủ rồi đếm đúng từng ấy lệnh `client-free-spin-request` |

Ba chỗ **bài đọc sai** (xanh giả nếu chỉ hỏi "có dòng"):

| Chỗ | Thật ra |
|---|---|
| Nhãn ví | Bản này đặt `isFormatWallet: false` trong cảnh, nên ví ghi bằng `formatMoney` ("5,000,000") chứ **không** rút gọn như The Witcher ("5M"): `T322/Wallet.js:9, 25-35` → `T251/animateNumberLabel.js:25-55` |
| Bước không có `betId` | Khung của bản này nói `betValuePerLine` (xu) và `betLines` (**danh sách** 20 dòng); `betId` không có ô nào trong cả 11 khung của bản ghi |
| Số tiền trên cutscene | Không đọc bằng đường con: cảnh **nối sẵn** nhãn vào script của cutscene (`winAmount`, `count`, `winReward`), có chỗ trỏ vào `cc.Node`, có chỗ trỏ thẳng vào `cc.Label`. Đọc bằng đường con ra `null` mà bài vẫn "thấy popup" |

Bốn chỗ nữa của riêng lượt chạy, mỗi chỗ từng làm một lượt đỏ oan:
- Popup tổng thưởng của vòng miễn phí **tự đóng** sau khi đếm xong (~4 giây: `TotalWinPanelv2.enter`) ⇒ phải đọc trang ở
  **từng nhịp của mọi vòng chờ**, giữ số lớn nhất đã hiện. Chỉ đọc trong một vòng chờ thôi là trượt (lượt 8).
- Phiên đang mở nằm trên trả lời vào bàn **dưới id người chơi** (`Cc30SlotGame.JoinAsync`), nhận ra bằng `stateType`.
- Cutscene nổ hũ **giữ màn hình tới khi chạm** (`hideTouch`) và ví chỉ được ghi sau đó — mà nút chạm **chưa bấm được** ngay
  lúc số hiện xong, nên phải chạm **lặp lại** tới khi ăn, dừng ngay khi ví khớp sổ cái.
- Popup lịch sử **vẽ trước khi câu trả lời REST được ghi nhận** ⇒ phải **chờ** câu trả lời, đừng đọc danh sách một lần:
  lượt 12 báo "không có `getHistoryUserSpinSummary`" trong khi hiện vật của chính lượt đó có, mã 200.

Một chỗ ở kịch bản dùng chung `e2e/cc30slot-admin.mjs`: bước mở một hàng đòi **mọi** bước có ô lưới, mà một lượt mở rương
thì không quay guồng nào (`ReadGrid` trả null) — nay so từng bước với lưới máy chủ gửi cho đúng bước đó.

**Lỗi của client được tha, có đếm (C1)**: một `cc.Button` có chuyển màu mà không có đích riêng ghi màu lúc cảnh đang bị gỡ
và ném lỗi **bên trong engine** (`_applyTransition` → `_updateColorTransition`, cả ngăn xếp là `cocos2d-js-min`, không có
script game nào). Xảy ra khi rời game lúc cutscene hoặc bàn rương còn mở; `g9999bL.fire` có ba nút `Overlay` không đặt
đích. Cảnh gỡ xong vẫn chạy tiếp bình thường tới hết lượt. Bài tha đúng chữ ký đó, **in ra số đã tha** (`NOTE C1`), và giữ
lại mọi lỗi có script game trong ngăn xếp. Đã báo lead để làn client (chat 04) xem.

## 12. Còn lại

- Gói 3: ảnh luật trong game, chơi thử trên prod, rồi mở công tắc.
- Công tắc 625 để **đóng** cho tới khi chủ dự án hoặc lead mở.
