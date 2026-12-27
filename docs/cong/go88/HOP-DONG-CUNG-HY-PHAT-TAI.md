# Hợp đồng dây: Cung Hỷ Phát Tài (`kts_9968`, mã chuẩn 629)

Ngày: 2026-12-27 · Trạng thái: ĐANG DỰNG (phiếu 45 đợt 4 — gói B xong: luật thuần và bài đo 94,99 %). Công tắc
`game.game_switch` 629 vào **ĐÓNG**; mở khi chơi thử trên prod xong.

Mục lục: 1 Phạm vi và nguồn · 2 Vào bàn · 3 Lệnh lên · 4 Khung xuống (4.1 vào lại giữa phiên) · 5 Bản ghi thật của server cũ ·
6 Thanh thưởng · 7 Dây Wild và Chiêng · 8 Hũ: 24 quỹ · 9 Thang cược · 10 Câu đã chốt · 11 Chỗ cắm trong nền

Thiết kế (luật, tỉ lệ trả, bảng DB, quản trị): [`THIET-KE-SLOT-CUNG-HY-PHAT-TAI.md`](THIET-KE-SLOT-CUNG-HY-PHAT-TAI.md).
Nền chung của nhóm Ktek: [`KHAO-SAT-KTEK.md`](KHAO-SAT-KTEK.md) · [`THEM-SLOT-KTEK.md`](THEM-SLOT-KTEK.md).
Bản đi trước cùng dây (biến thể A): [`HOP-DONG-WITCHER.md`](HOP-DONG-WITCHER.md) · [`HOP-DONG-SON-TINH-THUY-TINH.md`](HOP-DONG-SON-TINH-THUY-TINH.md).

## 1. Phạm vi và nguồn

Một ô sảnh `kts_9968` "Cung Hỷ Phát Tài" (sảnh gọi là `FortuneGong`), bundle `ktek_slot_9968`, cảnh `g9968`, service
`"9968"`, **biến thể A** của dây slot Ktek ([`KHAO-SAT-KTEK.md`](KHAO-SAT-KTEK.md) §3.2: tên ô dài, thân lồng dưới
`data["9968"].data`) — `T531/Config9968.js` **không** khai `USE_SHORT_PARAM`.

Nguồn (chỉ đọc). Thư mục `scripts/` của hai cổng **trùng từng byte** (`diff -rq --exclude='*.meta'`, 2026-12-27), hai
tệp `_frompack/*.json` cũng trùng băm; chỉ `.meta` (uuid) khác nhau.

| Viết tắt | Tệp (tính từ `assets/`) |
|---|---|
| S | `subgames/ktek_slot_9968/scripts` — mã của bundle |
| TDATA | `subgames/ktek_slot_9968/_frompack/TutorialData9968.json` — **bản ghi khung THẬT của server Ktek**, sha256 `e72b9d3f…be027fe8` |
| TTEXT | `subgames/ktek_slot_9968/_frompack/TutorialText9968.json` — lời của hướng dẫn, sha256 `0dfbe55e…796775cd` |
| GSS | `scripts/T321/gameStateSlot.js` — máy trạng thái mạng slot đời cũ |
| DIR | `scripts/T310/Director.js` — đạo diễn chung slot đời cũ |
| UTIL | `scripts/T249/utils.js` — `convertSlotMatrixTBLR`, `convertPayLine` |
| LOBBY | `backend/src/Platform.Api/Dialects/SimmsJson/Lobby/{go88,hitclub}.capturedLobby.json` |

Ảnh luật: `subgames/ktek_slot_9968/Sprites/_3/Info_1.png` (50 dòng và cách tính tổng cược), `_3/Info_2.png` (bảng trả),
`_2/Info_3.png` (thanh thưởng đặc biệt), `_3/Info_4.png` (Chiêng + FREE GAMES, Chiêng + JACKPOT), `Sprites/Info_5.png`
(sơ đồ 50 dòng).

## 2. Vào bàn

Như cả họ cc30 (xem [`HOP-DONG-WITCHER.md`](HOP-DONG-WITCHER.md) §2): socket.io v2, XOR, phong bì `q52`.

## 3. Lệnh lên

| Lệnh | Khi nào | Tham số |
|---|---|---|
| `ng` | vòng tính tiền | `betId` (hai ký tự, `"11"`…`"61"`), `l` (số dòng = 50) |
| `fg` | một lượt miễn phí | — |
| `mg` | **một vòng quay hũ** | `openCell` — **luôn 1** |

`GSS triggerSpinRequest` gửi `{betId, l}`; `GSS triggerMiniGame(t)` gửi `{openCell: t}`, và `MiniGameDirector9968` chỉ
bao giờ gọi `triggerMiniGame(1)` ⇒ **vòng quay hũ không có lựa chọn nào**, `openCell` là ô chết. Không có `fo` (bản này
không cho chọn gói vòng miễn phí) và không có `rg`. Bản chơi thử: `ngt` / `fgt` / `mgt` / `lgt`.

🔴 `betId` là **hai ký tự**: khoá mức cược nối khoá bậc cược thêm (`S/T531/MainGameWriter9968.js makeScriptSpinClick`:
`g + "" + m`). Bậc thêm bị ghim cứng ×1 (`S/T531/Bet9968.js updateExtraBet` gọi `updateCurrentExtraBet(1)` và viết "x1"),
nên client luôn gửi `"<mức>1"`. (TDATA ghi `"40"` / `"50"` vì server Ktek cũ đánh khoá bậc thêm là `"0"`; người viết của
chính client mới là nguồn cho cái **ta** sẽ nhận.)

## 4. Khung xuống

Thân một bước nằm ở `data["9968"].data`. Các ô bản ghi có (khung nào không dùng thì **vắng mặt**, không gửi 0):

| Ô | Nghĩa |
|---|---|
| `id`, `userId`, `serviceId`, `commandId`, `version`, `stateType`, `bt`, `rt` | khung chung của họ (`version` đếm bước 1, 2, 3…) |
| `betId` | mức cược của phiên, hai ký tự |
| `winAmount` | tổng phiên đã trả, **có cả tiền hũ** |
| `winJackpotAmount` | tiền hũ phiên đã trả |
| `normalGameMatrix`, `normalGameTableFormat`, `normalGamePayLines`, `normalGameWinAmount` | vòng tính tiền |
| `freeGameMatrix`, `freeGameTableFormat`, `freeGamePayLines`, `freeGameWinAmount` | lượt miễn phí **vừa quay** |
| `freeGameRemain`, `freeGameTotal` | lượt miễn phí còn lại / tổng đã cho (nổ lại cộng dồn) |
| `bonusGameRemain`, `bonusGameTotal`, `bonusPlayRemain` | vòng quay hũ còn nợ / tổng đã nợ — **chỉ gửi khi vòng miễn phí đã hết** (ô dưới) |
| `isFinished` | phiên đã xong |
| `extend` | `{bRoll, nbRoll, mul, nswf, fswf, crAmt}` — §6, §7 |
| `lastEvent` | bước vừa rồi: `normalGameResult` / `freeGameResult` / `bonusGameResult`, cộng `commandId` |

`lastEvent.normalGameResult` và `lastEvent.freeGameResult` mang `matrix`, `swf`, `nudge`, `bRoll`, `mul`, và khi có thì
`wAmt`, `crAmt`, `pLines`, `fg` (số lượt miễn phí mở ra), `bg` (số vòng quay hũ nợ thêm), `feature` (1 khi có Chiêng thu
được gì đó). `lastEvent.bonusGameResult` mang `jpInfo` = `"<khoá quỹ>;<tiền>"`.

🔴 **Bốn ô của bánh xe — `bonusGameRemain`, `bonusPlayRemain`, `bonusGameTotal` và `bg` của `lastEvent` — chỉ xuất hiện khi vòng miễn phí đã quay hết**, dù Chiêng khoá hũ từ lượt đầu. Bản ghi
`TutorialData9968.json` trúng hũ ở lượt miễn phí CUỐI nên tự nó không nói ra thứ tự này: `version` 1–10 không mang ô `bonus*` nào,
cả bốn hiện cùng lúc ở `version` 11 — bước không còn `freeGameRemain` — và `version` 12 (bánh xe đã quay) chỉ còn
`bonusGameTotal`. Client dựa hẳn vào đó: `S/T531/FreeGameWriter9968.js:255-288` thấy `bg > 0` là đẩy `_newGameMode "bonusGame"`, còn
`S/T531/MiniGameWriter9968.js:49-83` lấy `bonusGameRemain` để quay tiếp hay thoát — thấy một trong hai là mở bàn bánh xe và
**thôi xin lượt miễn phí**, rồi gửi `client-mini-game-request` — server từ chối (lỗi `9999`) vì thứ nó đang nợ là một lượt quay
miễn phí, và ván đứng lại trên một bàn không quay được. Bài chơi thử trên client thật đã bắt đúng cảnh này
(`docs/NHAT-KY.md` 2026-12-28); chốt kiểm:
`CungHyPhatTaiFramesTests.A_wheel_won_early_in_the_free_round_is_not_told_until_the_round_is_over`.

`bg` mang số vòng quay **phiên đang nợ**, không phải số lượt quay ấy vừa thắng: Chiêng khoá hũ có thể ở chín lượt trước đó.
`feature` thì vẫn đi theo đúng lượt quay có Chiêng (hiệu ứng của chính nó); trên bản ghi hai thứ trùng nhau vì Chiêng ở đó rơi đúng lượt cuối.

🔴 **Ma trận đi THEO CỘT** (`guồng × 3 + hàng`, hàng 0 ở trên): `S/T531/DataStore9968.js` gọi
`convertSlotMatrixTBLR(matrix, format)` (`UTIL`), hàm này cắt tuần tự theo `TABLE_FORMAT [3,3,3,3,3]` ⇒ ba ô đầu là cả
guồng 1. **Khác 625 và 9999**, vốn gửi `matrix` theo hàng. Kiểm chứng: bản ghi `[1][3]` có lưới
`K K L | 2 Q 5 | Q 6 8 | 4 Q 7 | K K K` và `swf ["0;C","9;0","9;0","9;0","0;A1"]` — dây ở guồng 0 và 4 đúng ba ô đầu và
ba ô cuối của mảng.

`pLines` là `"<dòng>;<độ dài>;<tiền 2 số lẻ>;<ký hiệu>"`, dòng đếm **từ 1** (`UTIL convertPayLine`).

🔴 `crAmt` (tiền thanh thưởng) **đã nhân `mul`** và tính bằng **xu**: bản ghi `[1][4]` thu ô 500 với `mul` 4 ⇒
`crAmt` 2 000. `wAmt` của sự kiện là **tổng xu × xu của mức**, dòng cộng thanh: `[1][3]` ở mức 5 (xu 10 000) có 85 xu
dòng + 1 000 xu thanh ⇒ `wAmt` 10 850 000.

### 4.1 Vào lại giữa phiên (`client-join-game-result`)

Phiên đang mở đi kèm trả lời của lệnh vào bàn, **dưới khoá là id người chơi**, không phải dưới mã dịch vụ và không lồng
trong `data` (như cả họ).

🔴 **Khung vào lại VẪN phải có `lastEvent`, và trong đó phải có đúng MỘT kết quả** — `normalGameResult` hoặc
`freeGameResult`, **không bao giờ** `bonusGameResult`. Đường vào lại đi qua người viết dùng chung của họ trước
(`T310/Writer.js makeScriptResume` gọi `gSlotDataStore.formatData(t)`), và `formatData` của bản
(`S/T531/DataStore9968.js`) đọc `t.lastEvent` rồi lần lượt ba ô ấy; không ô nào có thì nó **ném lỗi** `undefined.type`
và cảnh game chết ngay khi vào lại. Hai bản đi trước (624, 625) đều sót chỗ này.

Khung vào lại cũng phải mang `extend` đủ năm ô mà `S/T531/MainGameWriter9968.js makeScriptResume` đọc:

| Ô của `extend` | Vào lại dùng làm gì |
|---|---|
| `nbRoll` | thanh thưởng vẽ lên bàn **vòng thường** (`_bonusRollResume`) |
| `bRoll` | thanh thưởng của **vòng miễn phí** (`_newGameMode freeGame`) |
| `mul` | hệ số đang hiển thị |
| `nswf` | dây Wild của lưới vòng thường (`_setupStackWild` + `_changeStackWild`) |
| `fswf` | dây Wild của lưới vòng miễn phí |

🔴 `nbRoll` là thanh của **lượt tính tiền TRƯỚC**, đóng băng suốt vòng miễn phí; `bRoll` là thanh của lượt vừa chơi. Cả 12
bước của phiên trong TDATA giữ `nbRoll` nguyên `["200","JP","FR","JP","100"]` trong khi `bRoll` đổi từng lượt. Ở lượt tính
tiền đầu tiên của một phiên hai ô bằng nhau.

Chọn khung theo pha đang đứng: đã quay lượt miễn phí thì `freeGameResult` với `freeGameMatrix`, còn lại
`normalGameResult` với `normalGameMatrix`. **Không bao giờ** gửi lại `fg`: lượt miễn phí đã mở một lần rồi, nói lại là mở
cutscene lần hai; còn bao nhiêu thì `freeGameRemain` đã nói.

## 5. Bản ghi thật của server cũ

TDATA có **hai nhóm, 13 bước** (nhóm 1 có 1 bước, nhóm 2 có 12). Năm bước có dòng trúng đã được **phát lại nguyên văn**
qua luật thuần (`backend/tests/Games.Slots.Tests/CungHyPhatTaiRulesTests`, xanh):

| Bước | `betId` | Cái gì |
|---|---|---|
| `[0][0]` | `"40"` | ba Ngọc Như Ý trên dòng 1, 40, 41 ⇒ 30 xu, `wAmt` 60 000 (xu 2 000) |
| `[1][0]` | `"50"` | dây Chiêng ở guồng 2, thanh có `"FR"` ở ô 2 ⇒ `fg` 10, `feature` 1, không trả xu nào |
| `[1][3]` | `"50"` | dây ở guồng 0 (có Chiêng) và guồng 4; 85 xu dòng + ô thanh 1 000 ⇒ `wAmt` 10 850 000 |
| `[1][4]` | `"50"` | dây Chiêng ở guồng 4, ô thanh 500, `mul` 4 ⇒ `crAmt` 2 000; dòng 32 năm Ngọc Như Ý = 100 xu |
| `[1][7]` | `"50"` | dây Chiêng ở guồng 0, ô thanh 1 000, `mul` 2 ⇒ `crAmt` 2 000; 160 xu dòng |
| `[1][8]` | `"50"` | không Chiêng nào ⇒ `crAmt` vắng mặt, 45 xu dòng |
| `[1][10]` | `"50"` | dây Chiêng ở guồng 2, ô thanh ở đó là `"JP"` ⇒ `bg` 1 (lượt miễn phí cuối) |
| `[1][11]` | `"50"` | `bonusGameResult.jpInfo` `"FTGONG_JP_5_GRAND;1.0000025E9"`, `winJackpotAmount` 1 000 002 500 |

Từ bản ghi suy ra và đã ghim thành bài kiểm: cả bảng trả, chiều ma trận theo cột, `payLineID` đếm từ 1, `crAmt = ô × mul`,
mầm GRAND 100 000 xu, và thứ tự "vòng quay hũ chạy sau cùng".

## 6. Thanh thưởng (`bRoll` / `nbRoll`)

Năm ô, ô `i` nằm trên guồng `i`. Giá trị trên dây: một chuỗi số (tiền thưởng, tính bằng **xu**), `"FR"`, hoặc `"JP"`.

🔴 **Ô 1 và ô 3 (đếm từ 0) LUÔN là `"JP"`** — 35/38 thanh trong TDATA; ba thanh còn lại đều là **một bước duy nhất**,
bước demo đầu của nhóm 0 (`["FR","0","100","0","100"]`), nơi hướng dẫn chưa mở khoá hai ô ("Bảng thưởng khi vào vòng quay
miễn phí sẽ kích hoạt ở cột 2 và 4", `TutorialText9968.json` `UN_LOCK_JACKPOT`). Server của ta gửi `"JP"` ở cả hai ô, mọi
lúc. Client khoá đúng hai ô ấy
(`S/T534/MiniReel9968.js`: `n = 1 === e || 3 === e`), và **chỉ** `S/T531/FreeGameDirector9968.js` gửi `UNBLOCK_JACKPOT`
⇒ vòng thường không với tới hũ. `S/T529/MiniTableBetHistory9968.js` ở chế độ `"normal"` cũng **tự vẽ "JP"** vào hai ô ấy
bất kể server gửi gì.

🔴 `MINI_SYMBOL_NAME_LIST` (`Config9968.js:30`, 20 mục) là **dải CHẠY khi quay**, không phải tập giá trị dừng: TDATA có
250, 300, 400, 750 và 1 250, không mục nào trên dải ấy. Server tự chọn
([`THIET-KE-SLOT-CUNG-HY-PHAT-TAI.md`](THIET-KE-SLOT-CUNG-HY-PHAT-TAI.md) §2.2).

`mul` (`S/T534/MiniTable9968.js upgradeCredit`) chỉ nhân **giá trị số**, bỏ qua `"JP"` và `"FR"`.

## 7. Dây Wild và Chiêng (`swf` / `nswf` / `fswf`, `nudge`)

Mỗi guồng một chuỗi `"<độ lệch>;<hình>"` (`S/T535/SlotReel9968.js setUpStackWild`):

| Giá trị | Nghĩa |
|---|---|
| `"9;0"` | guồng không có dây |
| `"0;C"` | dây ba ô, **có Chiêng** |
| `"0;A1"` … `"0;A3"`, `"0;B1"` … `"0;B3"` | dây ba ô thuần Wild, hình khác nhau |

`nudge` là năm số (`setUpStackWildNudge`): **6 = không dịch guồng**. Server của ta gửi `[6,6,6,6,6]` — nudge chỉ là hoạt
ảnh, không đổi kết quả.

Wild (`"K"`) và Chiêng (`"L"`) **không bao giờ** rơi một ô lẻ: mọi bản ghi đều là dây trọn ba ô. Vòng thường chỉ dây ở
guồng 0, 2, 4 (`SYMBOL_NAME_LIST` của `Config9968.js:21-26` không có `"L"`/`"K"` ở guồng 1 và 3); vòng miễn phí dây được
cả năm (`SYMBOL_NAME_LIST_FREE`).

## 8. Hũ: 24 quỹ

`JP_PREFIX_EVENT "FTGONG_JP_"`, `JP_NAMES ["GRAND","MINI","MINOR","MAJOR"]`, `JP_NAMES_ID {MINI:1,MINOR:2,MAJOR:3,GRAND:4}`
(`Config9968.js:8-10`). Client tra `jackpotData[<khoá mức> + "_" + <TÊN>]` (`S/T531/Jackpot9968.js` trên
`scripts/T322/Jackpot.js`, cắt 12 ký tự đầu của `jpId`) ⇒ khoá quỹ là **`FTGONG_JP_<khoá mức>_<BẬC>`**, tức
**bốn bậc × sáu mức = 24 quỹ**. `DEFAULT_TRIAL_JACKPOT` (`Config9968.js:94-119`) và `trialJpl` của TDATA đều liệt đủ 24.

Mầm (xu của mức): MINI 1 000 · MINOR 4 000 · MAJOR 20 000 · GRAND 100 000. Ở mức 1 (xu 20) ra đúng
20 000 / 80 000 / 400 000 / 2 000 000 của `DEFAULT_TRIAL_JACKPOT`; và cú nổ trong TDATA trả 1 000 002 500 cho
`FTGONG_JP_5_GRAND` = 100 000 × 10 000 + 2 500.

**Luật nổ**: Chiêng rơi vào một guồng mà ô thanh thưởng ở đó là `"JP"` ⇒ nợ một **vòng quay hũ**; vòng quay nổ một bậc.
Vì hai ô `"JP"` bị khoá ở vòng thường, **chỉ vòng miễn phí mới với tới hũ** (`Sprites/_3/Info_4.png`: "Chiêng + JACKPOT ⇒
vào vòng quay Jackpot ⇒ trúng GRAND / MAJOR / MINOR / MINI").

Sảnh: `jackpotConfig.json` **đã có sẵn** `kts_9968` (`gameIdMapping` 9968; `jackpotKeys ["FTGONG_JP_4_GRAND",
"FTGONG_JP_5_GRAND","FTGONG_JP_6_GRAND"]`, `indexKey "0"`), và `capturedLobby` của cả hai cổng đã có bốn hàng
`mucCuocJackpots` (`FTGONG_JP_3_GRAND` ở `mucCuocKt` 25 000, `_4_` 100 000, `_5_` 500 000, `_6_` 1 000 000) ⇒
**không cần vá client**.

## 9. Thang cược

Sáu mức, xu 20 / 100 / 500 / 2 000 / 10 000 / 20 000, tổng cược 1 000 / 5 000 / 25 000 / 100 000 / 500 000 / 1 000 000
(bốn mức lớn khớp đúng `mucCuocKt` của bốn hàng hũ trong sảnh). 🔴 `STEPS` của `Config9968.js:16` là **chỗ chết** —
server gửi thang trong `extendData.mBet` và client dựng lại từ đó (`scripts/T245/MoneyDataStore.js:11-38`, `DIR:325-332`
đánh khoá theo **ký tự đầu** của id). Một bậc cược thêm, khoá `"1"` (§3).

## 10. Câu đã chốt

| # | Câu | Trả lời |
|---|---|---|
| 1 | Thang cược mấy mức? | Sáu, theo `DEFAULT_TRIAL_JACKPOT` và `trialJpl` (24 quỹ = 4 × 6), không theo `STEPS` |
| 2 | Mấy quỹ hũ? | 24: bốn bậc × sáu mức, khoá `FTGONG_JP_<mức>_<BẬC>` |
| 3 | Vòng thường nổ hũ được không? | **Không**: hai ô `"JP"` của thanh bị khoá, và vòng thường không bao giờ có dây ở guồng 1 hay 3 (lead duyệt 27/12, có bài kiểm quét 250 000 lượt) |
| 4 | `MINI_SYMBOL_NAME_LIST` có phải tập giá trị? | Không, là dải chạy khi quay; server tự chọn giá trị dừng |
| 5 | `mul` nhân cả dòng thắng? | Không, chỉ nhân tiền thanh thưởng; vòng thường `mul` luôn 1 |
| 6 | Vòng quay hũ chạy trước hay sau vòng miễn phí? | **Sau cùng**, hết lượt miễn phí mới quay (bản ghi, và chính `makeScriptResume` đọc vậy) |
| 7 | Bậc hũ rút lúc nào? | Lúc quay, trong giao dịch của bước `mg`; vào lại hay gửi lại đều đọc đúng bậc đã ghi, không rút lại (lead 27/12) |
| 8 | `openCell` của `mg` có ý nghĩa gì? | Không: client luôn gửi 1, vòng quay hũ không có lựa chọn |

## 11. Chỗ cắm trong nền

Bản này **không xin** loại tài khoản hay loại tham chiếu mới: nó dùng nguyên lớp tiền của họ cc30 — ký quỹ `AccountKind`
67 (`Cc30SlotJackpot`), tham chiếu `LedgerReferenceKind` 25 (`Cc30SlotSession`), khoá chống trùng
`cc30slot:<phiên>:<bước>`, bảng `game.cc30_slot_*`. V1050 **không có DDL**, chỉ ba bảng tham chiếu: 24 dòng
`game.cc30_slot_pool` (gid 629), `game.game_switch` 629 đóng, `game.session_game` 629.

Khung dây (gói C) nằm ở `Platform.GameHost/Games/Slots/CungHyPhatTai/CungHyPhatTaiFrames.cs`, cắm vào nền ở đúng sáu chỗ:

| Tệp | Dòng thêm |
|---|---|
| `Platform.GameHost/Games/Slots/Cc30/Cc30SlotHosting.cs` | `CungHyPhatTaiGame.Gid => (new CungHyPhatTaiGame(), new CungHyPhatTaiFrames())` |
| `Platform.GameHost/Games/Slots/Cc30/Cc30LobbyTiles.cs` | ô sảnh `kts_9968`, mức 3–6, khoá `FTGONG_JP_<mức>_GRAND` |
| `Platform.Infrastructure/Hosting/WireDialect.cs` | 629 vào `PortalGames` của `SimmsJson` |
| `Platform.Api/.../SimmsJsonRest.AllGamesHistory.cs` | `[629] = new("kts_9968", "FortuneGong:FortuneGong")` |
| `Platform.Infrastructure/Lobby/HistoryRounds.cs` | tên "Cung Hỷ Phát Tài", mã ván `CH`, câu kết quả |
| `Platform.Identity.Tests/GenBAllGamesGuardTests.cs` | `[629] = LedgerReferenceKind.Cc30SlotSession` |

Ba ô của khung khác bản ghi cũ, mỗi ô một lý do, và đều có bài kiểm riêng
(`Platform.GameHost.Tests/Slots/CungHyPhatTaiFramesTests`): `betId` `"51"` chứ không `"50"` (§3), `nudge` luôn
`[6,6,6,6,6]` (§7), và `jpInfo` ghi số nguyên chứ không phải `1.0000025E9` của Java — client đọc bằng `Number()` nên là
cùng một số.
