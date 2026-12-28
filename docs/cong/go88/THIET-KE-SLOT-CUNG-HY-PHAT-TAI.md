# Thiết kế: Cung Hỷ Phát Tài (629) trên ngăn xếp slot cc30

Ngày: 2026-12-27 · Trạng thái: ĐANG LÀM (gói B xong — luật thuần + bài đo tỉ lệ trả; phiếu 45 đợt 4).
Dây: [`HOP-DONG-CUNG-HY-PHAT-TAI.md`](HOP-DONG-CUNG-HY-PHAT-TAI.md).
Khuôn chung của họ: [`THEM-SLOT-KTEK.md`](THEM-SLOT-KTEK.md) · [`KHAO-SAT-KTEK.md`](KHAO-SAT-KTEK.md) §3.2 (biến thể A), §6.1.

Mục lục: 1 Quyết định · 2 Luật thuần · 3 Phiên và bước · 4 Cược, hũ, tỉ lệ trả · 5 Bảng DB · 6 Can thiệp của admin ·
7 Danh sách hũ công khai · 8 Trang quản trị · 9 Lịch sử · 10 Đối soát và nén · 11 Kiểm thử · 12 Còn lại

## 1. Quyết định

Bản thứ bảy của họ slot cc30 (sau 620, 621, 624, 625, 627, 631). Dùng lại nguyên ngăn xếp đó: bảng phiên
`game.cc30_slot_*`, loại tài khoản AK 67, loại tham chiếu RK 25, khoá chống trùng `cc30slot:<phiên>:<bước>` —
**không xin số mới nào**. Biến thể dây **A** (khoá dài, thân lồng dưới mã dịch vụ): `T531/Config9968.js` **không** khai
`USE_SHORT_PARAM`.

Bốn điều riêng của bản này:

1. 🔴 **Thanh thưởng (`bRoll`) thay cho mini pick.** Trên mỗi guồng có một ô thưởng; con **Chiêng** rơi vào guồng `i` thì
   **thu ô thứ `i`** của thanh ấy. Ô thu được là tiền thưởng, là vòng miễn phí, hoặc là **vòng quay hũ**. Không có bước
   chọn: lệnh `mg` của bản này là **quay hũ**, không phải bốc ô (`T321/gameStateSlot.js triggerMiniGame(1)` luôn gửi
   `openCell: 1`).
2. 🔴 **Ô 1 và ô 3 (đếm từ 0) của thanh thưởng LUÔN là hũ, và vòng thường không với tới được.** Client khoá đúng hai ô ấy
   (`T534/MiniReel9968.js`: `n = 1 === e || 3 === e`) và **chỉ** `T531/FreeGameDirector9968.js` gửi `UNBLOCK_JACKPOT`.
   Cả 35 thanh trong bản ghi đều "JP" ở hai ô ấy. Hệ quả thiết kế: **hũ là tính năng của riêng vòng miễn phí** — guồng 1
   và 3 không bao giờ có dây Wild ở vòng thường, và túi ba ô mở của thanh vòng thường **không chứa hũ**.
3. **Wild và Chiêng chỉ rơi theo DÂY TRỌN BA Ô một guồng**, không bao giờ một ô lẻ. Mọi bản ghi đều vậy: `swf` là `"9;0"`
   cho guồng không có dây, `"0;C"` cho dây có Chiêng, `"0;A1"` cho dây thuần Wild
   (`T535/SlotReel9968.js setUpStackWild` đọc cặp ấy là độ lệch và hình dạng của dây cao ba ô). Vòng thường chỉ dây ở
   guồng 1-3-5 (0-based 0, 2, 4 — `SYMBOL_NAME_LIST` của `Config9968.js:21-26` không có `"L"`/`"K"` ở guồng 1 và 3); vòng
   miễn phí dây được cả năm (`SYMBOL_NAME_LIST_FREE` có cả hai ở mọi guồng).
4. 🔴 **`MINI_SYMBOL_NAME_LIST` (`Config9968.js:30`) là dải CHẠY khi quay, không phải tập giá trị dừng.** Bản ghi có 250,
   300, 400, 750, 1 250 — không số nào nằm trên dải ấy. Server tự chọn giá trị; lựa chọn ở §2.2.

## 2. Luật thuần (`backend/src/Games.Slots/CungHyPhatTai/**`, không I/O)

Lưới 5 × 3, **50 dòng cố định** (`Sprites/Info_5.png`, `T531/Config9968.js:37-88 PAY_LINE_MATRIX`), trả trái sang phải
**từ guồng 1**, các ô phải liên tiếp; mỗi dòng chỉ trả **một** cách đọc, cách tốt nhất. Phần đọc dòng nằm ở tầng họ
(`Games.Slots/Cc30/Lines.cs`), bản này chỉ góp bảng dòng của nó (`CungHyPhatTaiSymbols.LineRows`).

| Ký hiệu | mã | ô dây | 3 ô | 4 ô | 5 ô |
|---|---|---|---|---|---|
| Trâu vàng | 1 | `"2"` | 15 | 75 | 500 |
| Cá vàng | 2 | `"3"` | 15 | 75 | 250 |
| Cóc ngọc | 3 | `"4"` | 10 | 35 | 150 |
| Ngọc Như Ý | 4 | `"5"` | 10 | 35 | 100 |
| Bao lì xì | 5 | `"6"` | 5 | 15 | 35 |
| Câu đối | 6 | `"7"` | 5 | 15 | 35 |
| A | 7 | `"8"` | 5 | 10 | 25 |
| K | 8 | `"9"` | 5 | 10 | 25 |
| Q | 10 | `"Q"` | 5 | 10 | 25 |
| Đồng tiền (Wild) | 11 | `"K"` | — | — | 1 000 |

Số là **xu**; một dòng cược **một xu**, nên tiền của một dòng = số trên × xu của mức cược.

- **Wild** (ô `"K"`): thay mọi ký hiệu trả tiền, **và** có giá riêng cho đúng năm ô (1 000 xu).
- **Chiêng** (ô `"L"`, mã 9): trên dòng thắng nó **đọc y như Wild** (một ô Wild duy nhất ở `LinePays`, nên luật gộp
  `"L" → "K"` trước khi đọc dòng rồi vẫn trả mã của mình ra khung); ngoài dòng thắng nó **thu ô thanh thưởng** trên
  chính guồng của nó.
- **Thanh thưởng**: ô `> 0` là tiền thưởng (xu) × hệ số `mul`; `"FR"` mở vòng miễn phí (10 lượt ở vòng thường, **+2** lượt
  khi đang ở vòng miễn phí — `Sprites/_3/Info_4.png`); `"JP"` nợ **một vòng quay hũ**.
- **Hệ số `mul`** (1…5, ảnh ×2…×5 ở `Sprites/_2/Info_3.png`) chỉ nhân **tiền thanh thưởng**, không bao giờ nhân dòng
  thắng. Bản ghi `[1][4]`: ô thu được là 500, `mul` 4, `crAmt` = 2 000, còn các dòng trả đúng giá gốc. Vòng thường
  `mul` luôn = 1 (cả ba bản ghi vòng thường đều vậy).
- **Vòng quay hũ**: mỗi vòng nợ nổ **một** hũ; bậc do server rút **lúc quay**, trong giao dịch của chính bước ấy (§3).

Năm bản ghi của client được **phát lại nguyên văn** trong `CungHyPhatTaiRulesTests`: lưới, thanh, `mul` vào — danh sách
`pLines` và số xu ra phải khớp từng ký tự và từng xu. Ví dụ `[1][3]` (mức 5, xu 10 000): lưới
`K K L | 2 Q 5 | Q 6 8 | 4 Q 7 | K K K` ra đúng `5;5;Q · 12;5;Q · 16;5;Q · 37;3;Q · 44;3;Q` = 85 xu, cộng ô thanh 1 000 xu
⇒ 10 850 000 — đúng `wAmt` của khung.

### 2.1 Cuộn (chọn của server — client không giữ dải cuộn nào)

Mọi xác suất tính theo **phần nghìn** (`CungHyPhatTaiReels.Per`).

| | dây Wild ở guồng 0/2/4 | dây Wild ở guồng 1/3 | dây ấy mang Chiêng |
|---|---|---|---|
| Vòng thường | 139 | **0** | 216 |
| Vòng miễn phí | 235 | **10** | 75 |

Ô nào không thuộc dây thì bốc từ túi (Wild và Chiêng **không** có trong túi — cả hai không bao giờ rơi lẻ):

| Trâu | Cá | Cóc | Như Ý | Lì xì | Câu đối | A | K | Q |
|---|---|---|---|---|---|---|---|---|
| 9 | 11 | 15 | 18 | 30 | 30 | 40 | 40 | 40 |

Tổng túi = 233.

### 2.2 Thanh thưởng (chọn của server)

Ô 1 và ô 3 **luôn** là hũ. Ba ô còn lại bốc theo bảng dưới (trọng số).

| Vòng | 50 | 100 | 200 | 250 | 300 | 400 | 500 | 600 | 750 | 800 | 900 | 1000 | 1250 | FR | JP |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| Thường (tổng 82) | 26 | 26 | 16 | — | — | — | 5 | — | — | — | — | — | — | 9 | **0** |
| Miễn phí (tổng 100) | — | 10 | 10 | 10 | 10 | 9 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 6 | 3 |

Vòng thường tiền nhỏ, vòng miễn phí tiền lớn — đúng như bản ghi (vòng thường dừng ở 100/200, vòng miễn phí ở
250…1 250). Hệ số `mul` của vòng miễn phí: 1 (70) · 2 (14) · 3 (8) · 4 (5) · 5 (3), tổng 100.

Bậc hũ mỗi vòng quay: MINI 70 · MINOR 20 · MAJOR 7 · GRAND 3, tổng 100.

## 3. Phiên và bước

Một phiên = một vòng tính tiền + (nếu mở) vòng miễn phí + (nếu nợ) các vòng quay hũ.

- 🔴 **Vòng quay hũ chạy SAU CÙNG**, hết sạch vòng miễn phí mới quay. Bản ghi nói vậy (ô hũ thu được ở lượt miễn phí thứ
  mười, vòng quay nổ khi `freeGameRemain` đã về 0) và chính client đọc vậy: `makeScriptResume` của
  `T531/MainGameWriter9968.js` — còn lượt miễn phí mà đang nợ vòng quay thì nó **vào lại vòng miễn phí**, không vào vòng
  quay. Ba pha: `FreeRound` (chờ `fg`) → `Wheel` (chờ `mg`) → `Finished`.
- Vòng thường **không bao giờ** nợ vòng quay (§1.2), nên không có cảnh "vừa mở miễn phí vừa nợ hũ" từ lượt tính tiền.
- Một lượt miễn phí thu được `"FR"` thì **cộng 2 lượt**, client đọc `freeGameRemain` tăng lên để biết có nổ lại.
- 🔴 **Một bước = một giao dịch sổ cái** (`Cc30SlotSessionStore` của họ), khoá chống trùng `cc30slot:<phiên>:<bước>`.

### 3.1 Bậc hũ rút lúc quay, không rút trước

🔴 Bậc trúng được rút **trong bước `mg`** và ghi vào **cả** `Cc30SlotStep.State` (`CungHyPhatTaiSession.Popped`) **và**
`Shown` (`CungHyPhatTaiShown.Wheel`). Vào lại giữa chừng hay gửi lại lệnh đều đọc **đúng bậc đã ghi**, không rút lần hai
(host phát lại `Shown` của bước đã viết). Nếu rút sớm lúc *nợ* vòng quay thì bậc sẽ nằm trong phiên trước khi người chơi
bấm quay — vừa lộ, vừa đẻ ra hai nguồn sự thật. Bài kiểm: `The_wheel_keeps_the_tier_it_drew`.

Lệnh của admin thì ngược lại: bậc được đặt nằm ở `CungHyPhatTaiState.Forced`, **ngoài** `Session`, nên không vào `Shown`.
Quay xong thì xoá (`An_ordered_wheel_reads_its_tier_off_the_order_and_not_the_draw`).

## 4. Cược, hũ, tỉ lệ trả

**Sáu mức cược**, một xu mỗi dòng × 50 dòng:

| Mức | 1 | 2 | 3 | 4 | 5 | 6 |
|---|---|---|---|---|---|---|
| Xu một dòng | 20 | 100 | 500 | 2 000 | 10 000 | 20 000 |
| Tổng cược | 1 000 | 5 000 | 25 000 | 100 000 | 500 000 | 1 000 000 |

Bốn mức lớn khớp đúng `mucCuocKt` của bốn hàng hũ trong sảnh (25 000 · 100 000 · 500 000 · 1 000 000 cho
`FTGONG_JP_3` … `FTGONG_JP_6`).

🔴 `STEPS` của `T531/Config9968.js:16` là **chỗ chết**: server gửi thang trong `extendData.mBet`, client dựng lại thang của
mình từ đó (`T245/MoneyDataStore.js:11-38`, `T310/Director.js:325-332` đánh khoá theo **ký tự đầu** của id). Sáu mức là
sáu mức chính game biết: `DEFAULT_TRIAL_JACKPOT` (`Config9968.js:94-119`) liệt 24 quỹ cho khoá cược 1…6 của bốn bậc.
**Một** bậc cược thêm, khoá `"1"`: `T531/Bet9968.js updateExtraBet` ghim cứng ×1 và viết "x1" lên nút, còn
`makeScriptSpinClick` gửi khoá mức cược nối khoá bậc thêm ⇒ `betId` của client là `"11"`…`"61"`.

**Hũ**: bốn bậc × sáu mức = **24 quỹ**, khoá `FTGONG_JP_<khoá mức>_<BẬC>` (`Config9968.js:8-10`). Mầm tính bằng xu của
mức: MINI 1 000 · MINOR 4 000 · MAJOR 20 000 · GRAND 100 000 — chia đúng `DEFAULT_TRIAL_JACKPOT` ở mức 1 (xu 20) ra
20 000 / 80 000 / 400 000 / 2 000 000. **Kiểm chứng bằng cú nổ trong bản ghi**: `jpInfo` =
`"FTGONG_JP_5_GRAND;1.0000025E9"` trả 1 000 002 500 = mầm 100 000 xu của mức 5 (xu 10 000) cộng 2 500 đã góp.

Góp (phần vạn tiền cược): MINI 30 · MINOR 20 · MAJOR 20 · GRAND 50, tổng **1,2 %**. Đều là **phần mười phần trăm** nên
mọi mức chia hết (mức nhỏ nhất cược 1 000: 1 000 × 30 / 10 000 = 3, không dư) ⇒ **không mức nào mất xu nào vào làm tròn**,
và phép đo lấy ở một mức là phép đo của cả sáu (`Every_bet_level_feeds_and_seeds_its_pools_in_the_same_proportion`).

**Tỉ lệ trả 94,99 %** (đo 2 000 000 lượt, `CungHyPhatTaiRtpTests`), như nhau ở mọi mức cược:

| | % tiền cược |
|---|---|
| 50 dòng của vòng tính tiền | 51,68 % |
| Thưởng thanh ở vòng tính tiền | 21,07 % |
| Vòng miễn phí (dòng + thanh, đã nhân `mul`) | 17,74 % |
| Hũ (mầm + 1,2 % góp) | 4,50 % |
| **Tổng** | **94,99 %** |

Tần suất: vòng miễn phí **1/101** lượt (0,100 lượt miễn phí cho mỗi lượt tính tiền) · nổ hũ **1/3 221** lượt
(trong 2 triệu lượt: MINI 450, MINOR ~124, MAJOR ~43, GRAND ~19 — GRAND cỡ **1/105 000** lượt).

## 5. Bảng DB

Gói D. Dùng nguyên bảng của họ, **không một câu DDL**: `V1050_cunghyphattai.sql`, mốc EF
`20261229050000_CungHyPhatTai` (dải được cấp `[20261229050000, 20261229060000)`; V1051–V1054 còn trống). 24 hàng
`game.cc30_slot_pool`, `game.game_switch` 629 **đóng**, `game.session_game` 629.

## 6. Can thiệp của admin

Bảy lệnh (`CungHyPhatTaiOrders`), tất cả vừa với mọi mức cược:

| Lệnh | mã | làm gì |
|---|---|---|
| Nổ hũ GRAND / MAJOR / MINOR / MINI | 1 (kèm bậc) | lượt tính tiền mở vòng miễn phí; lượt miễn phí **đầu tiên** của vòng ấy rơi Chiêng vào guồng 1 hoặc 3 (ô hũ bị khoá) ⇒ hết vòng là quay hũ và nổ **đúng bậc đã đặt** |
| Mở vòng miễn phí | 2 | Chiêng rơi vào một guồng mở, ô thanh ở đó là `"FR"` |
| Ăn thưởng lớn nhất | 3 | Chiêng rơi vào một guồng mở, ô thanh ở đó là ô tiền lớn nhất của thanh vòng thường (500 xu) |
| Không trúng gì | 4 | không dòng nào trả, không Chiêng nào rơi |

🔴 Lượt tính tiền **không thể** tự nổ hũ (vòng thường không với tới ô hũ), nên lệnh nổ hũ phải đi qua vòng miễn phí. Bậc
được đặt sống trong `CungHyPhatTaiState.Forced` cho tới khi vòng quay nổ nó, rồi bị xoá — một lệnh đặt **một** hũ.

**Auto thua** dùng cơ chế chung của họ (`Cc30SlotLevers.AutoLoseBp`). Một lượt trắng **không thu Chiêng nào**, nên nó
không mở vòng miễn phí và không nợ vòng quay: phiên **kết thúc ngay tại đó**, cả thanh thưởng lẫn vòng quay hũ
(`The_auto_lose_leaves_no_free_round_and_no_wheel` kiểm 500 lượt).

## 7. Danh sách hũ công khai

`jackpotConfig.json` **đã có sẵn** `kts_9968` (`gameIdMapping` 9968, ba khoá `FTGONG_JP_4_GRAND`, `_5_`, `_6_`,
`indexKey "0"`) và `capturedLobby` của **cả hai cổng** đã có bốn hàng `mucCuocJackpots` cho các mức 3, 4, 5, 6 ⇒
**không cần vá client**. Ô sảnh là **một dòng** ở `Cc30LobbyTiles.All`: đẩy quỹ GRAND của các mức 3…6, khoá
`FTGONG_JP_<mức>_GRAND`.

## 8. Trang quản trị

Gói E: một mục trong `Platform.Admin/web/src/cc30Slots.ts` + 11 ảnh ký hiệu trong `web/public/cc30/629/` kèm
`SOURCES.md`. Ảnh là **ảnh cắt** từ `_atlas/Symbols_Winline.plist` (prefab `_frompack/SlotSymbol9968.prefab` trỏ cả 11
frame vào atlas ấy; mỗi frame còn có bản `*_blur` dùng lúc quay — **đừng chép nhầm**).

## 9. Lịch sử

Gói C. `T529/MiniTableBetHistory9968.js`: ở chế độ `"normal"` ô 1 và 3 **luôn vẽ "JP"** dù server gửi gì (đúng với luật),
và `luckyMultiplier` nhân với `betDenom`.

## 10. Đối soát và nén

Dùng nguyên của họ: không thêm gì.

## 11. Kiểm thử

- `Games.Slots.Tests/CungHyPhatTaiRulesTests` (24 phép): năm bản ghi thật của client phát lại nguyên văn, hai ô hũ bị
  khoá, **vòng thường không bao giờ trả hũ** (quét 250 000 lượt, có đếm số Chiêng đã nhìn thấy để chứng minh không quét
  nhầm chỗ), auto thua kết thúc phiên, lệnh nổ hũ ra đúng bậc, `betId` `"11"`…`"61"`, mọi mức cược góp và gieo mầm cùng
  tỉ lệ.
- `Platform.GameHost.Tests/Slots/CungHyPhatTaiFramesTests`: phát lại **cả vòng miễn phí 12 bước** của bản ghi thật qua
  luật rồi dựng khung, so **từng khoá** với bản ghi; cộng bài vào lại giữa vòng miễn phí, vào lại khi đang nợ vòng quay
  hũ, và lịch sử (lưới theo guồng, thanh thưởng trong `extraData`, khoá quỹ của cú nổ).
- `Games.Slots.Tests/CungHyPhatTaiRtpTests`: 94,99 % trên 2 000 000 lượt, kèm biên cho từng thành phần, và
  `The_game_itself_plays_what_this_measure_plays` — 20 000 phiên chạy qua chính `CungHyPhatTaiGame.Spin`/`Advance` phải ra
  **đúng cùng số xu và cùng số cú nổ** như vòng lặp đo, nên phép đo không thể trôi khỏi luật.

## 12. Trang quản trị

Một mục `629` ở `backend/src/Platform.Admin/web/src/cc30Slots.ts` là đủ — trang riêng dưới **Chỉnh cầu**, hàng ở **Auto
thua**, tên và huy hiệu trên mọi trang mục Slot đều tự có từ đó (`docs/cong/go88/THEM-SLOT-KTEK.md` §6). Bảy lệnh: bốn
bậc hũ, vòng quay miễn phí, thu xu thanh thưởng, không trúng gì.

Ảnh: 11 ký hiệu **cắt từ atlas** `_atlas/Symbols_Winline.png` (bản này không có tệp PNG rời cho ký hiệu), bằng
`tools/cc30_slot_art_9968.py` — chỉ thư viện chuẩn, không cần Pillow. Nguồn, khung, `offset` và sha256 từng tệp ở
`backend/src/Platform.Admin/web/public/cc30/629/SOURCES.md`.

`CungHyPhatTaiGame.ReadGrid` trả `Marks` rỗng (bản này không có ký hiệu phụ) và gửi lưới của lượt miễn phí khi bước là
lượt miễn phí.

## 13. Còn lại

e2e trên client thật hai cổng.
