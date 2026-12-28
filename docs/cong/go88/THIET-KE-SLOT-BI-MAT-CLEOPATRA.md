# Thiết kế: Bí Mật Cleopatra (630) trên ngăn xếp slot cc30

Ngày: 2026-12-28 · Trạng thái: **XONG cả ba gói** (luật + bài đo tỉ lệ trả · dây, sảnh, lịch sử, V1056 · trang quản trị, V1057, chơi thử). Ngăn xếp dùng chung:
[`../../THIET-KE-SLOT-CC30.md`](../../THIET-KE-SLOT-CC30.md). Danh mục chỗ phải chạm: [`THEM-SLOT-KTEK.md`](THEM-SLOT-KTEK.md).
Khảo sát nhóm Ktek: [`KHAO-SAT-KTEK.md`](KHAO-SAT-KTEK.md).

Mục lục: 1 Quyết định · 2 Luật thuần · 3 Phiên và bước · 4 Cược, hũ, tỉ lệ trả · 5 Gamble · 6 Bảng DB · 7 Can thiệp của admin ·
8 Danh sách hũ công khai · 9 Trang quản trị · 10 Lịch sử · 11 Kiểm thử · 12 Còn lại

## 1. Quyết định

| Chỗ | Chọn gì | Vì sao |
|---|---|---|
| Tầng | Bản tiếp của họ cc30, **không** tầng mới | `THEM-SLOT-KTEK.md` §1: luật + khung + một nhúm dòng khai báo |
| Biến thể dây | `Cc30SlotDialect.Long` (A) | `Config9988.js` **không** có `USE_SHORT_PARAM` (`KHAO-SAT-KTEK.md` §3.2) |
| Ký quỹ / tham chiếu | `AccountKind.Cc30SlotJackpot = 67`, `LedgerReferenceKind.Cc30SlotSession = 25` | của cả họ, có cột `game_id`; bản mới **không** xin mã mới |
| Mức cược | **năm** (`1`…`5`), một bậc cược thêm khoá `"0"` | `Config9988.js:85,88-94`: `EXTRA_BET_STEPS: [0]`, `STEPS` năm bậc |
| Quỹ hũ | một GRAND **mỗi mức cược** | khoá sảnh mang mức: `AICAP_JP_<mức>_GRAND` |
| Gamble (`gg`) | **mỗi lượt là một phiên trọn vẹn**, mở và xong trong cùng một giao dịch | lead chốt 27/12 — xem §5 |
| Migration | `V1055` (tầng họ) + `V1056` (bản này) | dải của phiếu 46: V1055–V1059 |

🔴 **Phiếu nói sai hai chỗ, mã client nói đúng:**

- Phiếu ghi "50 paylines". Game này trả **243 cách**, không theo dòng: `Sprites/_2/Info_Page1.png` ghi "Game 243";
  `T517/BetCellHistory9988.js:52` để nhãn mặc định của mỗi dòng lịch sử là `"243"`; và bảy bàn trong bản ghi TDATA đều có
  trường `combination` đúng bằng **tích số ô của từng cuộn** (bàn nổ hũ: ký hiệu `7` → 1×1×3×3×3 = 27 ✓, `6` → 1×3×2×3×2 = 36 ✓).
  `PAY_LINE_MATRIX` và `PAY_LINE_LENGTH: 50` trong `Config9988.js` là mã chết.
- Phiếu ghi "cược tới 80" (từ `BET_IDS: "10-20-30-40-50-60-70-80"`). Chỉ có **năm** mức: `STEPS` có năm bậc,
  `DEFAULT_TRIAL_JACKPOT` có năm quỹ, và `trialJpl` của bản ghi có đúng năm khoá. `BET_IDS` là mã chết trừ một chỗ —
  `T244/JackpotHistory.js:36` dùng nó để dán nhãn bảng lịch sử hũ.

## 2. Luật thuần (`backend/src/Games.Slots/Cleopatra/**`, không I/O)

Năm tệp, không đồng hồ, không RNG tự tạo (`CLAUDE.md` §8):

- `CleopatraSymbols.cs` — mã ký hiệu, bảng trả, 243 cách (`WaysTable`), tên trên dây;
- `CleopatraReels.cs` — trọng số rút: mười ký hiệu trả thưởng, Scatter, con Bọ, Wild của vòng miễn phí, giá trị con Bọ, tỉ lệ
  rơi và tỉ lệ ra Thần RA của bàn bonus;
- `CleopatraSpin.cs` — một bàn: các cách thắng, Scatter, Bọ, hệ số nhân, nổ hũ; thuần hàm;
- `CleopatraBonus.cs` — bàn bonus giữ-và-quay: mở bàn, một lượt quay lại, Thần RA gom;
- `CleopatraGame.cs` — `ICc30Slot`: phiên, các pha (`Finished` / `BonusGame` / `FreeGame`), lệnh admin, gamble, `ReadGrid`.

Luật, theo ảnh luật trong bundle (`Sprites/_2/Info_Page1.png`, `Sprites/Info_Page2.png`, `Sprites/_2/Info_Page3.png`,
`Sprites/Info_Page4.png`, `Info_Page5.png`, `Info_Page6.png`):

| | |
|---|---|
| Ma trận | 5 cuộn × 3 hàng, **243 cách**, trả từ cuộn 1 sang phải, mỗi ký hiệu chỉ trả chuỗi dài nhất |
| Bảng trả (5/4/3 cuộn, xu) | Pharaoh `2` 388/188/88 · Horus `3` 188/80/48 · Anubis `4` 88/40/30 · Kim tự tháp `5` 68/32/18 · Ankh `6` 50/24/14 · bài A `7` 40/20/12 · bài K `8` 32/16/10 · bài Q `9` 24/14/8 · bài J `J` 12/8/6 · bài 10 `10` 8/6/3 |
| 🔴 Thứ tự `J` và `10` | `Info_Page2.png` trả theo bậc bài **A > K > Q > J > 10**, nên `J` (12/8/6) cao hơn `10` (8/6/3) — **ngược** với thứ tự `SYMBOL_SMALL_NAME_LIST` của `Config9988.js:74`, vốn chỉ là thứ tự ảnh nhỏ. Bản ghi xác nhận: `"J;300000.00;3;1;6;10"` |
| Scatter `A` | **chỉ cuộn 2-3-4** (`Config9988.js:61-65`); đủ **3** con ⇒ **10 lượt miễn phí** |
| Vòng miễn phí | hệ số nhân **tăng 1 mỗi lượt**: 1, 2, … 10 (`infoPage2Left.csv`; `SlotGameWriter9988.js:717-719` tính `freeGameTotal − freeGameRemain + 1`). **Không** mở thêm lượt: bản ghi không bàn miễn phí nào có Scatter, và nhánh `freeGame` của writer không đọc `freeGame` |
| Wild `K` | **chỉ trong vòng miễn phí**, thay mọi ký hiệu **trừ con Bọ** (`infoPage2Right.csv`, `Info_Page4.png`) |
| Nổ hũ | Wild hiện ở **cả 5 cuộn** của một lượt miễn phí (`Info_Page5.png`: "NỔ HŨ chỉ xuất hiện trong FREE GAME") |
| Bonus | **5 con Bọ `R`** bất kỳ trên một lượt tính tiền ⇒ bàn giữ-và-quay, **3 lượt quay lại** (`Info_Page6.png`) |
| Giá trị con Bọ | 8 · 18 · 38 · 68 · 88 xu (`CustomType9988.ts:3` `BONUS_VALUES`) — "giá trị ghi trên Bọ cũng là giá trị tiền thưởng" |
| Thần RA `R1` | khi hiện thì **gom hết giá trị các con Bọ đang trên bàn** và **tồn tại tới hết BONUS GAME** (`Info_Page6.png`) |
| Gamble | thắng một vòng quay ⇒ được chơi; mỗi lần thắng **nhân đôi** (`Info_Page3.png`) |

Chỗ ảnh luật **không** nói — tỉ lệ ra từng ký hiệu, tỉ lệ ra Scatter, tỉ lệ ra Bọ, mật độ Wild trong vòng miễn phí, tỉ lệ rơi
của bàn bonus, tỉ lệ ra Thần RA, trọng số các giá trị Bọ — chọn cho ra 95 %; số chọn ghi ở `CleopatraReels.cs` và tóm ở §4.

**Bốn luật đọc ra từ bản ghi, ảnh luật không nói:**

1. **Ba lượt quay lại đặt lại về 3** mỗi khi có ô mới rơi, và trừ 1 khi không ô nào rơi. Bản ghi TDATA bước 15→27:
   `bonusGameRemain` đi 3, 3, 3, 3, 3, 3, 3, 3, **2**, 3, **2**, **1** rồi hết — và đúng ba bước có `totalBonusCredit` đứng yên
   là ba bước bị trừ.
2. **Chỉ Thần RA vừa rơi mới gom.** Bước 16 có hai Thần RA rơi cùng lúc, **mỗi** con nhận trọn 424 (tổng của tám con Bọ lúc ấy),
   mọi con Bọ biến mất; các bước sau rơi thêm Bọ nhưng `bonus1` đứng im ở `"0;424"`, `"10;424"` tới hết.
3. **Bàn bonus trả một lần duy nhất, ở bước kết thúc**: chỉ khung của bước 27 mang `winAmount` = 6.500.000 =
   `totalBonusCredit` 1.300 × xu 5.000. Mọi bước trước trả 0.
4. 🔴 **Mọi lượt tính tiền đều đặt giá trị cho con Bọ nó rơi**, dù ít hơn năm con và không mở bonus nào. Bước 4 của bản ghi
   có **một** con Bọ và vẫn mang `extend.bonusListInNormal: ["8;68"]`, `extend.bonus` và `totalBonusCredit: 68` — client vẽ
   con số lên con Bọ của bàn thường. Vì thế `CleopatraSession` giữ **hai** bàn: `Laid` (con Bọ của lượt tính tiền, đứng yên
   tới khung cuối của phiên, là `bonusListInNormal`) và `Board` (bàn bonus như nó đang đứng). "Mở bonus hay chưa" đọc từ
   `Laid.Scarabs >= 5`, không từ "Board có hay không".

Máy chủ chọn thêm: **Thần RA chỉ rơi khi trên bàn đang có ít nhất một con Bọ để gom** — nếu không nó là ô chết. Bản ghi không
bác bỏ được điều này (mọi lượt rơi RA đều có Bọ trên bàn), và nó là cách đọc duy nhất khiến ký hiệu có nghĩa ở mọi lượt.

## 3. Phiên và bước

Một **phiên** = một lượt quay tính tiền + mọi bước nó mở. Mỗi bước là một dòng `game.cc30_slot_step`. Pha đổi bằng
`Advance(state, command, …)`:

- `MiniGame` (lệnh 4, `mg`) khi bàn bonus còn lượt quay lại. 🔴 Bản này **không** gửi `rg`: `BonusGameDirector9988.js`
  gọi `triggerMiniGame(0)` cho mỗi lượt quay lại, tức `client-mini-game-request` với `openCell: 0`;
- `FreeSpin` (lệnh 3, `fg`) khi còn lượt miễn phí;
- hết cả hai thì phiên `Finished`.

Một lượt tính tiền mở **cả hai** thì bonus chạy trước, vòng miễn phí sau — đúng thứ tự `SlotGameWriter9988.js:321-445` đẩy
`_newGameMode bonusGame` rồi `_newGameMode freeGame`.

`gg` (lệnh 6) **không** là bước sau của phiên nào: nó mở phiên của chính nó — xem §5.

## 4. Cược, hũ, tỉ lệ trả

- Một lượt = **20 xu** (`Config9988.js:87` `TOTAL_BET_CREDIT: 20`); giá xu `25 · 50 · 250 · 500 · 5.000` ⇒ một lượt cược
  `500 · 1.000 · 5.000 · 10.000 · 100.000`, đúng `STEPS`.
- Hũ: một GRAND mỗi mức, mầm **10.000 xu của mức** (= 500 lượt cược), góp **1 %** mỗi lượt tính tiền. Cả hai đọc ra từ bản ghi:
  `AICAP_JP_4_GRAND` đi 5.000.100 → 5.000.200 qua một lượt cược 10.000 (1 %), và cú nổ đưa `AICAP_JP_5_GRAND` về
  50.000.000 = 10.000 × 5.000. `DEFAULT_TRIAL_JACKPOT` ghi đúng năm mầm ấy.
- Vì mầm và góp đều tính theo xu của chính mức ấy, **tỉ lệ trả như nhau ở cả năm mức** — bài đo chạy ở mức rẻ nhất và đắt nhất
  để chứng minh điều đó.
- Tỉ lệ trả đo bằng mô phỏng (`CleopatraRtpTests`), không có công thức đóng: bàn bonus là chuỗi Markov (ba lượt quay lại đặt lại
  về 3, Thần RA dọn sạch bàn) mà không dạng đóng nào với tới. **Đo 30.000.000 lượt mỗi đầu thang, 27/12/2026:**

| Phần | Mức rẻ nhất `"10"` (lượt 500) | Mức đắt nhất `"50"` (lượt 100.000) | Ghim trong `CleopatraRtpTests` |
|---|---:|---:|---:|
| Lượt tính tiền | 34,0180 % | 34,0175 % | 34,02 % |
| Vòng miễn phí | 45,3233 % | 45,3849 % | 45,35 % |
| Bàn bonus | 13,7799 % | 13,7220 % | 13,75 % |
| Hũ trả ra | 1,9597 % | 2,0004 % | 1,98 % |
| **Tổng** | **95,0809 % ± 0,1892 %** | **95,1248 % ± 0,1888 %** | **95,10 %** |
| Góp vào hũ | 1,0000 % | 1,0000 % | 1 % |
| Vòng miễn phí mở | 1 trong 204, chạy 10,00 lượt | 1 trong 204, chạy 10,00 lượt | |
| Bàn bonus mở | 1 trong 221, chạy 11,42 lượt quay lại | 1 trong 223, chạy 11,43 lượt quay lại | |
| Nổ hũ | 577 lần, 1 trong 51.993 | 601 lần, 1 trong 49.917 | 1 trong 51.000 |

Gamble không nằm trong tỉ lệ trên: nó trả lại đúng cái nó lấy (đo 400.000 lượt: 200.770 lần thắng, trả 100,3850 % —
sai số của 50/50). Bài `The_gamble_pays_back_all_it_takes` giữ điều đó.

🔴 Bài đo không đọc **tổng** từ lần chạy của chính nó khi lần chạy ngắn: hũ nổ một lần trong năm mươi nghìn lượt và trả
nghìn lần tiền cược, nên tổng của một lần chạy hai triệu lượt còn lắc. Nó đọc **từng phần** so với con số ghim ở trên, đọc số
lần nổ so với dải Poisson bốn độ lệch quanh tần suất ghim, và chỉ khi `CLEOPATRA_RTP_SPINS >= 30.000.000` mới đọc tổng của
chính nó.

## 5. Gamble (`gg`) — mỗi lượt một phiên trọn vẹn

Lead chốt 27/12/2026. Hình dạng:

- `gg` có `totalBet > 0`: **một** giao dịch sổ cái trừ tiền cược và (nếu thắng) trả 2× ngay trong đó. Phiên ghi `status = 2`
  luôn, đúng **một** bước `command = 6`, `version = 1`, `total_bet` = tiền đem nhân, `won` = 0 hoặc 2×.
- `gg` có `totalBet = 0` là **lấy tiền**: không chuyển tiền, không ghi dòng nào — client gửi nó khi bấm "NHẬN"
  (`GambleGameDirector9988.js` `takeWinClick` → `triggerGambleSpinRequest(LEFT, 0)`).
- **Vì sao không giữ phiên mở**: người chơi thoát ra sảnh giữa chừng thì tiền đang thắng không nằm trong ví, phải thêm bộ quét
  hết hạn. Làm từng lượt trọn vẹn thì ví luôn đúng — không gom, không quét, không khung vào lại. Client nhận được: `gg` không
  bật `requestingNewPS` (`T321/gameStateSlot.js:445,468`) và `_checkMismatchData` bỏ qua khi `id` khác phiên đang nhớ (`:838-868`);
  ví thử của client cũng cộng/trừ từng lượt đúng kiểu này (`_updateTrialWallet`, `GambleGameDirector9988.js:626-637`); nhãn
  `"GameX2"` mỗi dòng lịch sử (`BetCellHistory9988.js:56-57`, nhánh `isDefault = true` của prefab) cũng khớp.
- **Điều kiện server kiểm, dưới khoá tài khoản chính**: phiên MỚI NHẤT của người chơi ở game này đã xong, `won > 0`, và
  `totalBet` **đúng bằng** `won` ấy — nhờ vậy một khoản thắng không nhân được hai lần. Còn lượt (tối đa 5, số lượt còn lại ghi
  trong `state`), và chưa quá `expiredTime` 60 giây.
- **Tỉ lệ 50/50, ×2 đúng** ⇒ tỉ lệ trả của gamble là **100 %**, không cộng và không trừ gì vào tỉ lệ của máy. (Khác gamble của
  họ slot lớn, vốn giữ 198/100.) Tự động thua của game **áp cho cả** lượt gamble; lệnh admin đang chờ thì gamble **không** tiêu.
- Luật thuần: `CleopatraGame.Gamble(bet, stake, previous, levers, option, random)` — trả `null` cho lượt không mời được (hết
  lượt, bàn tay không phải 1/2, tiền nhân đôi vượt dải an toàn của JavaScript).

## 6. Bảng DB

Không bảng mới.

- `V1055` (**tầng họ**, commit riêng): nới `ck_cc30_slot_step_command` lên `1..6` với `(version = 1) = (command IN (1, 6))`;
  siết `ck_cc30_slot_step_paid_spin` thành `command = 1 OR contribution = 0`; thêm `ck_cc30_slot_step_gamble` — bước gamble
  không góp quỹ, không nổ hũ, không thưởng thêm. `ck_cc30_slot_session_next` **giữ nguyên** vì gamble không bao giờ chờ.
- `V1056` (bản này): 5 dòng GRAND của gid 630 vào `game.cc30_slot_pool` (`seed = 10000 × xu của mức`,
  `contribution_bp = 100`); `game.game_switch` gid 630 **đóng**; `game.session_game` gid 630.

## 7. Can thiệp của admin (sandbox, `docs/TINH-NANG-CHO-PHEP.md`)

Bốn lệnh, đúng thứ tự trang hiện (`CleopatraOrders`):

| Mã | Nghĩa |
|---|---|
| `1:4` | Nổ hũ GRAND — lượt tính tiền mở vòng miễn phí, **lượt miễn phí đầu** có Wild ở cả 5 cuộn |
| `2` | Vòng quay miễn phí |
| `3` | Bonus (5 con Bọ) |
| `4` | Không trúng gì |

Wild chỉ có trong vòng miễn phí nên lệnh nổ hũ **không thể** nổ ngay ở lượt tính tiền: nó cưỡi theo phiên (`PopsNext` trong
`state`) tới lượt miễn phí đầu tiên, và lượt ấy tiêu nó. Mọi lệnh áp được lên **mọi** mức cược (`Fits`). Auto thua dùng của họ
(`Cc30SlotLevers.AutoLoseBp`), chỉ hiện ở mục Auto thua.

## 8. Danh sách hũ công khai

Ô sảnh `kts_9988`: một hàng **mỗi mức cược**, khoá `AICAP_JP_<mức>_GRAND` (`Cc30LobbyTiles`). Game đóng thì không có hàng nào.

🔴 Hai nguồn trong repo kể hai danh sách khác nhau: `jackpotConfig.json:62` khai `["AICAP_JP_1_GRAND", "AICAP_JP_3_GRAND",
"AICAP_JP_5_GRAND"]`, còn `hitclub.capturedLobby.json` / `go88.capturedLobby.json` có bốn hàng `mucCuocJackpots` cho mức 2, 3, 4
và 5. Cả hai đều là **lát cắt** mà bản ghi bắt được; ô sảnh khai **cả năm** mức, vì cả năm đều có quỹ thật.

## 9. Trang quản trị

Một mục ở `Platform.Admin/web/src/cc30Slots.ts` (gid 630) + ảnh ký hiệu ở `web/public/cc30/630/`, nguồn ghi ở `SOURCES.md` của
thư mục ấy. Lưới của một bước bonus vẽ **bàn như lúc rơi**: ô sáng là ô vừa rơi, `mark` là các ô Thần RA. Không endpoint mới.

🔴 Tiền gamble phải **tách khỏi** tỉ lệ trả của máy trên trang, nếu không số đo RTP lệch về 100 % (lead, 27/12).

## 10. Lịch sử

- Lịch sử của họ: `getHistoryUserSpins` / `…Summary` / `…Details`, khung ở `CleopatraFrames` (gói 2).
- Dòng của một lượt gamble mang `metaData.prevPlaySessionId` và `metaData.gambleUserBet`; client tự dán nhãn `"GameX2"`
  (`BetCellHistory9988.js:56-57`). Dòng thường để nhãn mặc định `"243"`.

## 11. Kiểm thử

| Bộ | Bài |
|---|---|
| `Games.Slots.Tests` | `CleopatraRulesTests` (bảng trả theo ảnh luật, 243 cách đối chiếu **từng bàn** của bản ghi, Wild chỉ vòng miễn phí, Scatter chỉ cuộn 2-3-4, hệ số nhân 1…10, bàn bonus đặt lại/trừ dần và trả một lần, Thần RA gom trọn, bốn lệnh admin, gamble), `CleopatraRtpTests` (tỉ lệ trả hai đầu thang + gamble trả lại đúng 100 %) |
| `Platform.Ledger.Tests` | `Cc30SlotGambleStepTests` (một lượt gamble thua đối soát sạch dưới cả sáu phép kiểm của họ; và những gì DB từ chối dù mã có làm gì: góp vào hũ, nổ hũ, được bù, bước thứ hai là gamble, bước đầu là lệnh khác) |
| `Platform.GameHost.Tests` | `CleopatraFramesTests` — **khung vàng**: cả 33 khung của bản ghi dựng lại từ lưới của chính nó và so **từng khoá** (ba phiên một lượt, vòng miễn phí 11 khung kể cả cú nổ, bàn bonus 13 khung, ba lượt gamble), cộng khung `join`, khung vào lại, khung lấy tiền về, năm khoá quỹ và lịch sử (hàng, cuộn, một bước, thẻ gamble) |
| `Platform.Ledger.Tests` (bản này) | `CleopatraSchemaTests` — V1056 trên PostgreSQL thật: công tắc đóng, `session_game`, năm quỹ bằng đúng `CleopatraGame.Pools`/`.Ladder`, không dòng nào trong `game.slot_pool` |
| `Platform.Ledger.Tests` (gói 3) | `Cc30SlotGambleStoreTests` — `Cc30SlotSessionStore.GambleAsync` trên PostgreSQL thật: thắng và thua (ví ±tiền đem nhân, quỹ GRAND đứng yên, phiên + bước + giao dịch khớp), gửi lại cùng lệnh và cùng mã lệnh trên socket mới, hai lượt song song trên một khoản thắng, phiên cũ hơn bị từ chối `Busy`, và bảy cửa từ chối không ghi gì — mỗi bài kết thúc bằng một vòng đối soát sạch của cả sáu phép kiểm họ |
| `Platform.Identity.Tests` (gói 3) | `Cc30SlotAdminTests.The_board_leaves_a_gamble_round_out_of_the_machine_and_counts_it_in_a_block_of_its_own` — V1057 trên PostgreSQL thật: một lượt quay (lệnh nổ hũ, để chắc chắn có tiền đem nhân) rồi một lượt nhân đôi, và bảng chỉ đếm lượt quay ở `bySource`/`days`/`players` trong khi khối `gamble` đếm đúng lượt nhân đôi; hai dòng `recent` nói đúng cái nào là cái gì. Cùng lớp: bảng của Witcher (không có gamble) vẫn đọc y như cũ. Thêm `*SlotSectionAdminTests*` |
| e2e (gói 3) | `genb-cleopatra-flow.mjs` (pha `cleopatra-flow`) và `cc30slot-admin.mjs` qua pha `cc30slot-admin-cleopatra` (`E2E_CC30_GAME=630`) |

**Phép đột biến (27/12/2026, CLAUDE.md §4).** Chốt kiểm được chứng minh là kêu, không phải đồ trang trí:

| Chốt kiểm | Đột biến | Kết quả |
|---|---|---|
| `Cc30SlotPoolMovedByItsTier` đọc theo **lệnh** | lật câu truy vấn về `t.version = 1` (`LedgerReconciler.Cc30Slot.cs:152`), dựng lại | **ĐỎ**: `cc30 slot session 1 step 1: pool 161 (tier 4, seed 500000) has no entry, the step paying 0 from its pool` — một lượt gamble sạch bị đòi phần góp của một lượt tính tiền |
| cũng chốt kiểm ấy, đọc đúng phiên | ngay trong bài: `UPDATE game.cc30_slot_step SET command = 1` trên lượt gamble | **ĐỎ** đúng một vi phạm, đúng phiên ấy — chứng minh phép kiểm có nhìn thấy dòng dữ liệu, không phải quét trượt |

Khôi phục bằng **ghi tệp mới** (`os.replace`, mtime mới — không `cp -p`), rồi dựng `--no-incremental` và chạy lại: **xanh 2/2**.
Đây đúng cái bẫy "khôi phục giữ mtime cũ ⇒ MSBuild bỏ biên dịch ⇒ các lần sau âm thầm chạy bản đột biến" ở CLAUDE.md §4.

🔴 Trong `LedgerReconciler.Cc30Slot.cs` có **hai** chỗ `CASE WHEN t.version = 1`. Chỗ ở dòng 49
(`main = won + jackpot_won + boost − total_bet`) **giữ nguyên `version`**: lượt gamble mang version 1 và đúng là bị trừ tiền
đem nhân, nên nó tính đúng. Chỉ chỗ góp hũ ở dòng 152 mới phải đọc theo lệnh.

**Ba chỗ bản ghi sửa lại thiết kế (gói 2).** Khung vàng bắt được ba điều mà đọc mã client không ra:

1. `winJackpotAmount` **dính** từ khung nổ tới khung cuối của phiên (bước 10→14), không chỉ ở khung nổ. Không phải trường của
   phiên: khung tính nó bằng `SessionWon − bet.Pay(session.WonCoins)` — luật đếm xu, quỹ trả tiền, phần chênh **là** quỹ.
2. `bonus1Transform` luôn **bằng** `bonus1`, dù "transform" ở mọi ô khác nghĩa là "như lúc rơi" (xem hợp đồng §4).
3. `isFinished` của khung gamble là của **lượt** (`false` khi còn lượt), không phải của hàng phiên (xong ngay khi ghi).

## 12. Gói 3 — trang quản trị và chơi thử

- **Bài DB của lượt nhân đôi** (`Cc30SlotGambleStoreTests`, lead đòi trước khi mở công tắc): §11. Phép đột biến — bỏ chỗ so
  `order.SessionId <= previous.SessionId` trong `Cc30SlotSessionStore.OpenGambleAsync`, dựng lại, chạy lại ⇒ **ĐỎ** đúng bài
  "phiên cũ hơn bị từ chối `Busy`". Khôi phục bằng **ghi tệp mới** rồi dựng `--no-incremental`: xanh 6/6.
- **Tiền nhân đôi tách khỏi tỉ lệ trả của máy** (`V1057`, lead chốt 27/12): `game.admin_cc30_slot_board` thêm hai CTE —
  `gambles` (phiên nào có bước `command = 6`) và `spins` (phần còn lại) — rồi `bySource`, `days`, `players` đọc `spins`, nên KPI
  tỉ lệ trả không bao giờ thấy một lượt nhân đôi. Khối `gamble` mới (`rounds`, `bet`, `won`) là thẻ KPI riêng "Nhân đôi (tính
  riêng)", chỉ hiện khi có lượt; mỗi dòng của bảng phiên mang cờ `gamble`, và dòng ấy ghi "Nhân đôi" thay cho "mức n".
  Làm trong SQL chứ không trong trang: trang tính RTP từ `bySource`, lọc ở trang thì số vẫn lệch.
- **Mục trang quản trị** (`cc30Slots.ts` dòng 630) + **14 ảnh ký hiệu** chép **nguyên byte** từ atlas của bundle
  (`_autoatlas/trang_1d6bc5c6b/`), nguồn và băm ở `web/public/cc30/630/SOURCES.md`; ảnh của hai cổng trùng từng byte (đã so
  `sha256` từng tệp). 🔴 Mã 15 (ô trống của bàn bonus) **không có ảnh**: `Cc30SlotArt` thêm trường `blank`, và `cc30Symbol`
  trả `src: ''` cho mã nằm trong đó, nếu không trang gọi `symbol-15.png` và ăn 404. Không khai `mark`: ô Thần RA đã có ảnh của
  chính nó (`symbol-14.png`), vẽ thêm dấu góc là vẽ lại cùng tấm ảnh.
- 🔴 **Mã `1` là Pharaoh, không phải Cleopatra.** Mười bốn tấm ảnh đã mở ra xem: mã 1 là khuôn mặt vàng dưới khăn nemes
  xanh-vàng có rắn hổ mang, còn Cleopatra là **Wild** (mã 13, tấm có chữ WILD). Hằng số đổi tên `CleopatraSymbols.Pharaoh`.
  **Phép đột biến**: đổi `t.command = 6` thành `= 7` trong CTE `gambles`, dựng lại `--no-incremental`, chạy lại ⇒ bài
  `The_board_leaves_a_gamble_round_out_of_the_machine…` **ĐỎ** (`(0, 0, 0)` thay cho `(1, 316705, 633410)`), sáu bài kia của lớp
  vẫn xanh. Khôi phục bằng **ghi tệp mới** rồi dựng `--no-incremental`: **xanh 7/7**.
- **Chơi thử**: `e2e/genb-cleopatra-flow.mjs`, pha `cleopatra-flow` của `e2e/genb-local.mjs` — xem §11 và
  [`HOP-DONG-BI-MAT-CLEOPATRA.md`](HOP-DONG-BI-MAT-CLEOPATRA.md) §9. Mười bốn bước, và tám cạm bẫy — mỗi cái trả giá bằng
  một lượt chạy đỏ:
  - 🔴 **Ví của cảnh 9988 ghi số nguyên vẹn, không rút gọn.** `WalletPrefab` của `g9988L.fire` mang `isFormatWallet = false`,
    nên nhãn **chạy** tới số đầy đủ (`UPDATE_ANIMATE_STYLE`, `scripts/T322/Wallet.js:25`) chứ không viết `5M` như sảnh và như
    cảnh 9998. Bài đọc nhãn theo chữ số và chờ nó chạy xong.
  - 🔴 **Cutscene nổ hũ tắt trước khi phiên đóng sổ.** `JackpotWin9988.js` chạy số trong `totalDuration = 10` giây, giữ
    `delayShowTime = 1,5` giây rồi mờ đi và **xoá nhãn**; mà hũ nổ ở lượt miễn phí **đầu tiên**, còn hàng phiên chỉ `status = 2`
    sau cả mười lượt. Đọc sau khi sổ xong là đọc vào nhãn rỗng: bài canh màn hình từ lúc bấm quay.
  - 🔴 **Nút "nhân đôi" và nút "lấy tiền" không bao giờ bị ẩn**, client chỉ tắt `cc.Button.interactable`
    (`SlotButton9988.js` `disableGamble`/`enableGamble`; `GambleGameDirector9988.js:192` tắt khi vừa chọn tay, `:372` bật lại khi
    về nhàn). Chờ "nút hiện ra" là chờ nhầm — phải chờ nút **bấm được**.
  - **Một lượt nhân đôi là phiên không có bàn.** `e2e/cc30slot-admin.mjs` đòi mọi phiên của bảng vẽ được lưới và đỏ oan ở ba
    hàng nhân đôi; nay nó đọc `data-gamble` của hàng (trang đánh dấu) và đòi hàng ấy **không** vẽ lưới nào, còn các hàng khác
    vẫn như cũ. Bản nào không có gamble thì không có dấu, nên không đổi gì.
  - 🔴 **Cutscene thắng lớn khoá nút quay cho tới khi có người tắt nó.** Hết vòng miễn phí, `FreeGameResult` phủ cả màn và nút
    quay tối suốt — hai lượt chạy chờ hết 90 giây mà bàn bonus không mở ra (ảnh chụp cuối bước cho thấy bàn sạch và khoản thắng
    24.900). Vòng chờ của bài nay cứ ~2 giây lại bấm tắt các lớp phủ (`FreeGameResult/ExitBtn`, `WinEffect/gradiant`,
    `JackpotWin/gradiant`) và chờ tới 150 giây.
  - 🔴 **Popup lịch sử chỉ xin trang đầu, sáu dòng** (`from = 0`, `size = 6`, không cuộn): thứ tự các bước phải đọc lịch sử
    **trước** lượt nhân đôi, vì mấy lượt săn một vòng thắng đẩy vòng miễn phí, bàn bonus và cú nổ khỏi trang một. Lượt nhân đôi
    có bước riêng sau đó, soi đúng dòng của nó.
  - 🔴 **Nút đóng danh sách lịch sử không phải nút prefab trỏ tới**: `BetHistory9988.prefab` nối cả hai `closeButton` vào
    `Panel/Detail/Close`, nút nằm trong thẻ chi tiết và tắt theo thẻ. Bài tìm nút tên `Close` trong `betHistoryNode`.
  - Lượt nhân đôi là tung đồng xu và không lệnh admin nào với tới (§5), nên bài chơi tới khi thắng một lượt mới lấy tiền về.
    Tám lượt là chưa đủ: một lượt chạy thua cả tám (1/256) và bài đỏ vì xui; nay mười sáu (1/65.536).
  - 🔴 **Khung đã gửi tới chậm hơn bút toán đã commit.** Bài nghe khung qua kênh gỡ lỗi của trình duyệt, còn phiên đóng thì đọc
    thẳng DB — máy bận thì sổ đã `status = 2` trong khi hai khung xin lượt cuối còn đang trên đường về tiến trình bài. Một lượt
    chạy đếm **8** mã lệnh trong khi `game.cc30_slot_step` của phiên ấy có đủ **10** mã khác nhau (version 2→11), tiền và sổ
    đều đúng. Bài nay chờ bộ ghi khung đuổi kịp sổ (`commandsSent(…) >= FREE_SPINS`) rồi mới đếm. Lượt 3 từng đếm 9/10 cùng
    một nguyên do.
