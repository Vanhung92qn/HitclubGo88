# Hợp đồng dây: Sắc Xuân Chợ Tết (`kts_9906`, mã chuẩn 622)

Ngày: 2026-12-28 · Trạng thái: **ĐỦ cho gói C** — mọi ô đọc từ nguồn, bài vàng phát lại trọn 17 khung của bản ghi và khớp
từng khoá. Đọc cùng [`KHAO-SAT-KTEK.md`](KHAO-SAT-KTEK.md) (dây chung của họ Ktek) và [`THEM-SLOT-KTEK.md`](THEM-SLOT-KTEK.md)
(những chỗ một bản mới phải chạm). Luật và phép đo: [`THIET-KE-SLOT-SAC-XUAN-CHO-TET.md`](THIET-KE-SLOT-SAC-XUAN-CHO-TET.md).
Bản cùng biến thể để so: [`HOP-DONG-NGO-KHONG.md`](HOP-DONG-NGO-KHONG.md).

Mục lục: 1 Phạm vi và nguồn · 2 Vào bàn · 3 Lệnh lên · 4 Khung xuống · 5 Bản ghi thật của server cũ · 6 Nối lại phiên ·
7 Lịch sử · 8 Hũ · 9 Câu đã chốt

## 1. Phạm vi và nguồn

| | |
|---|---|
| Ô sảnh | `kts_9906` (`T589/LobbyConstants.ts:55` `MEOU`), cảnh `g9906`, biểu tượng `meou` |
| Bundle | `assets/subgames/ktek_slot_9906` |
| Dịch vụ | `"9906"` (`scripts/T544/Config9906.js:85` `GAME_ID`) |
| Mã chuẩn | **622** (lead cấp, phiếu 38) |
| Biến thể dây | **B** — `USE_SHORT_PARAM: true` (`Config9906.js:146`) ⇒ tên ô ngắn, thân **phẳng** (`Cc30SlotDialect.Short`) |
| Bản ghi thật | `_frompack/TutorialData9906.json` — một phiên 17 bước ở mức cược `"70"` (tổng cược 1.000.000), gọi tắt **TDATA** |
| Ảnh luật | `Sprites/_2/Info_1.png` … `Info_5.png` |
| Lưới | **sáu cuộn** `[2, 3, 4, 4, 3, 2]` = 18 ô (`Config9906.js:114` `TABLE_FORMAT`) |

TDATA lồng một tầng `{"9906": {"data": …}}` — đó là **vỏ của tệp hướng dẫn**, không phải của dây. Bản ghi của các bản dùng tên
ô DÀI cũng có đúng vỏ ấy (`ktek_slot_9987/_frompack/TutorialData9987.json`, khoá `serviceId`, `commandId`), nên vỏ không nói gì
về biến thể; tên ô mới nói: 9906 ghi `cId`, `sId`, `isF` ⇒ biến thể B.

## 2. Vào bàn

Như mọi bản cc30 (`KHAO-SAT-KTEK.md` §2). `exD` của khung vào bàn mang đúng hai ô:

| Ô | Giá trị | Vì sao |
|---|---|---|
| `mb` | bảy tổng cược `1.000 · 5.000 · 10.000 · 50.000 · 100.000 · 500.000 · 1.000.000` | `Director.js:325-330` khoá theo **ký tự đầu** mỗi mục ⇒ khoá mức là `1`…`7`. Cái cuối đúng bằng `MAX_BET: 1e6` (`Config9906.js:113`) |
| `ed` | `"bw:20;50;80"` | `Director.js:308-317` tách `eData` theo "#" rồi lấy đoạn có "bw" và đặt `gSlotDataStore.bigWinConfig`. Bản này **không** đọc `bigWinConfig` ở đâu nữa (khác 9831, nơi `UIManager9831.js:36` đọc không chắn), nhưng gửi vẫn đúng và không tốn gì |

🔴 `Config9906.js:91-96` có `STEPS` năm mức `100 · 200 · 300 · 500 · 1000` — **không dùng**: `MoneyDataStore.js:11-38` bỏ `STEPS`
khi server gửi `mb`. Thang thật là bảy mức trên, đọc từ `DEFAULT_TRIAL_JACKPOT` (`:103-112`, bảy khoá `1_GRAND`…`7_GRAND`) và
từ `trialJpl` của TDATA.

Một lượt cược là **25 xu** (`TOTAL_BET_CREDIT: 25`), giá xu chạy `40 · 200 · 400 · 2.000 · 4.000 · 20.000 · 40.000`. Chỉ một
bậc cược thêm, khoá `"0"` (`EXTRA_BET_STEPS: [0]`, `EXTRA_STEPS: {0: 0}`), nên `bId` là hai ký tự: `"70"` = mức 7, bậc 0.

## 3. Lệnh lên

Của họ, không có lệnh riêng: quay tính tiền (`NormalSpin`), quay miễn phí (`FreeSpin`), quay lại sau khi ký hiệu nổ (`Respin`,
mã 5). Không có trò nhỏ chọn tay, không có tuỳ chọn vòng miễn phí ⇒ không có `mg`, không có `fo`.

## 4. Khung xuống

Một bước mang (ô nào không có giá trị thì **không gửi**, đúng như TDATA):

| Ô | Là gì |
|---|---|
| `id` `sId` `cId` `v` `bId` `isF` `isT` | đầu khung của họ |
| `s` | 1 quay tính tiền · 2 quay miễn phí · 8 quay lại sau khi nổ (`Config9906.js:164-170` `CURRENT_GAME_STATE`) |
| `ss` | 🔴 **chỉ có ở bước quay lại**: 81 nếu chuỗi nổ thuộc vòng tính tiền, 82 nếu thuộc vòng miễn phí. `MainGameWriter9906.js:140-147` đọc `isDropSymbols: subState >= 1`, nên một bước quay MỚI mà có `ss` sẽ thả ký hiệu xuống thay vì quay cuộn. (9831 gửi `ss` ở mọi bước; bản này thì không — khác nhau thật, đọc từ bản ghi) |
| `mx` | **18** ô, tên ký hiệu, theo CUỘN và từ trên xuống: `"2".."9"`, `"J"`, `"Q"`, `"K"` (quý), `"A"` (Scatter), `"JP"` |
| `lmul` `rmul` | hệ số của linh vật TRÁI và PHẢI sau khi bàn này nuốt xong (`DataStore9906.js:21-22` → `leftMultiply`, `rightMultiply`) |
| `flmul` `frmul` | hệ số vòng miễn phí lúc MỞ, ×2 mỗi bên — chỉ gửi cùng `fg` của lượt tính tiền (`FreeGameWriter9906.js:28-42` nối lại ở `freeLeftMultiply || 2`) |
| `pl` `rpl` | dòng trả từ đầu TRÁI và từ đầu PHẢI: `ký hiệu;tiền;số cuộn;số cách;xu bảng;hệ số` — **sáu** ô, họ chỉ có năm |
| `ltwa` `rtwa` | tiền gốc của mỗi bên TRƯỚC hệ số (`leftNormalGameWinAmountTotal`, `rightNormalGameWinAmountTotal`) |
| `wa` `wat` | thắng của bước · tổng đã vào ví |
| `fa` | cộng dồn các bước quay miễn phí, **không tính** bước quay lại (bước quay lại bỏ hẳn ô này) |
| `fra` `nra` | cộng dồn các bước QUAY LẠI, trong vòng miễn phí / trong vòng tính tiền (`DataStore9906.js:37-38`) |
| `cfa` | cả chuỗi nổ hiện tại (bước mở chuỗi + mọi bước quay lại) — chỉ gửi trên bước quay lại |
| `fg` `fRe` `fta` | lượt miễn phí vừa thưởng · còn lại · tổng. 🔴 Lượt tính tiền trúng vòng miễn phí mà còn nổ dây chuyền thì `fg` (kèm `flmul` `frmul`) đi **hai lần**: ở bước quay và ở bước quay lại **cuối cùng**. Client chỉ mở vòng từ khung kết thúc lượt (`MainGameWriter9906.js:189-262`: còn `rRe` thì chạy bước nổ rồi thoát) và không giữ gì của khung trước (`DataStore9906.js` `formatData`). Bản ghi không có ca này |
| `rRe` `rta` | 1 nếu còn nợ một lượt quay lại · tổng lượt quay lại của phiên |
| `wt` `bwc` `bwa` | tên cỡ thắng (`BIG`/`MEGA`/`SUPER`) · ba ngưỡng `"20,50,80"` · tiền cả chuỗi — gửi khi chuỗi nổ KẾT THÚC và đủ lớn |
| `jp` | `["9906_<mức>_GRAND;<tiền>"]` khi nổ hũ; **không** có `jpAmt`, và không có thưởng thêm của nhà cái |

Công thức tiền, client tự kiểm (`MultiplyResult9906.js:75-84` chỉ chạy hiệu ứng khi
`winAmount === normalWinAmount * totalMultiply`, `:258-299` dựng hai vế):

```
wa = (ltwa + rtwa) × ((ltwa > 0 ? lmul : 0) + (rtwa > 0 ? rmul : 0))
```

Tiền trong `pl`/`rpl` là tiền của dòng ấy **nhân cùng hệ số tổng** đó, nên bàn thắng một bên ghi số nhỏ hơn
(TDATA v7 ×6) so với bàn thắng hai bên (v4 ×12).

🔴 **Cách ghi số**: server cũ là Java, `Double.toString` ⇒ `"9600000.0"` dưới mười triệu và `"2.304E7"` từ đó lên, cả trong
`pl` lẫn trong `jp` (`"8.0001E8"`). Client đọc bằng `Number()` (`T249/utils.js:543-564` `convertPayLineAllways`;
`Jackpot.ts:117-120`), nên server mới ghi **một số lẻ** ở mọi cỡ. Bài vàng so **giá trị**, không so chữ.

🔴 `convertPayLineAllways` chỉ đọc năm ô đầu (`a[0]`…`a[4]`) và lấy hệ số từ đối số của chính nó; ô thứ sáu là để đọc, không
ai dùng. Vẫn gửi, vì bản ghi gửi.

🔴 Ô **không** gửi: `pro` (`MsgKeyMapping.js:221-223` → `promotion`). TDATA v1 có `"pro": "0;0"`, nhưng client đọc nó sau
`true === promotion && promotionRemain && promotionTotal && promotionRemain > 0` (`MainGameWriter9906.js:34-36`, `:122`) — một
chuỗi không bao giờ qua được. Dòng này không chạy khuyến mãi; các bản khác cũng không gửi.

## 5. Bản ghi thật của server cũ

TDATA là MỘT phiên: v1 là lượt tính tiền (3 Scatter ⇒ `fg` 10), v2…v17 là vòng miễn phí — 10 lượt quay và 6 bước quay lại.
v15 nổ GRAND. Bài vàng `SacXuanChoTetFramesTests` phát lại cả 17 khung qua luật thuần rồi dựng khung, và đòi **đúng tập khoá,
đúng giá trị** trên từng khung; các khoá chơi thử (`bt`, `rt`, `wallet`, `trialJpl`, `isTrialMode`, `isFinishedTutorial`) và
`pro` được loại ra có tên.

Hai con số của hũ chỉ đọc được ở đây: `trialJpl` đi từ `9906_1_GRAND;800000` (= 20.000 × 40) tới
`9906_7_GRAND;800010000` (= 20.000 × 40.000 **+ 1 % của một lượt 1.000.000**) ⇒ mầm **20.000 xu của mức**, góp **1 %**.
Trên khung v15 nó tụt về `800000000` đúng bằng mầm, và `wat` tăng đúng 800.010.000 ⇒ **không có thưởng thêm**.

`trialJpl` còn 7 khoá `9906_USD_*_GRAND` của một đồng tiền khác: dòng này không giữ, bài vàng bỏ qua có tên.

## 6. Nối lại phiên

Khung `<userId>` của lần vào bàn. Hai bộ ghi đọc khác nhau, phải chiều cả hai:

- `MainGameWriter9906.js:9-36` (`makeScriptResume`) vẽ `nMx`; nếu còn nợ một lượt quay lại thì vẽ `rMx` đè lên, và đọc dòng
  trả ở `rLn` / `rrLn` chứ không ở `pl` / `rpl`.
- `FreeGameWriter9906.js:10-42` vẽ `mx`, và nối lại hệ số ở `flmul` / `frmul`.

Nên khung nối lại mang: đầu khung (không `cId`), `s` (+`ss` khi đang nợ quay lại), `mx`, `nMx`, `lmul`, `rmul`,
`flmul`/`frmul` (khi đang trong vòng miễn phí), `rMx`+`rLn`+`rrLn`+`rRe` (khi đang nợ quay lại), rồi `wat`, `fta`, `fRe`,
`fa`, `fra`, `nra`, `rta` — mỗi ô chỉ khi khác 0.

## 7. Lịch sử

Như họ (`HOP-DONG-SLOT-CC30.md` §13), riêng bản này đọc **thẳng trong `result`**, không qua `metaDataDetail`:

| Ô | Ai đọc |
|---|---|
| `result.leftMul` `result.rightMul` | `SlotTableHistory9906.js:14-16`, `:31-33` → `UPDATE_MULTIPLE` cho hai linh vật |
| `result.subState` | `:25-30` và `BetDetailHistory9906.js:114-120`: 81 ⇒ trang tên "Normal Respin (n)", khác ⇒ "Free Respin (n)" |
| `result.payLineRight` | `:38` dòng trả từ đầu phải (dòng trái là `paylines` ở tầng ngoài) |
| `remainingFreeSpins` | `:95-99` `checkWinFree`: còn lượt miễn phí và chế độ là `normal`/`respin` ⇒ tô sáng các `"A"` |
| `latestWinJackpotInfo` | **mảng**: `BetDetailHistory9906.js:152` đọc `.length` rồi `[0].jackpotAmount` |

`matrixFormat` là `[2,3,4,4,3,2]`; `matrixResult` là 18 tên như trên dây. Dòng `scroll` là `"<v-1>:<chế độ>:0:0:0:<nổ hũ>"`,
chế độ `normal` / `free` / `respin`.

## 8. Hũ

MỘT tầng (`JP_NAMES: ["GRAND"]`), MỘT quỹ **mỗi mức cược** — bảy quỹ, khoá `9906_<mức>_GRAND`, tiền tố `9906_`
(`Config9906.js:86` `JP_PREFIX_EVENT`). Sảnh đọc cả bảy, chia hai nơi: bốn thẻ cược đọc mức 1, 2, 3 và **5**
(`go88.capturedLobby.json:403, 664, 865`; `hitclub.capturedLobby.json:162, 399` — thẻ bỏ qua mức 4), bảng hũ đọc ba mức còn
lại 4, 6, 7 (`jackpotConfig.json:63`).

Nổ khi bàn của **vòng miễn phí** có 3 ô `JP` (TDATA v15: `JP` ở cuộn 1, 3 và 6). `SYMBOL_NAME_LIST_FREE`
(`Config9906.js:70-77`) có `"JP"` ở cả sáu cuộn, còn `SYMBOL_NAME_LIST` (`:62-69`) không có — nên `JP` chỉ rơi trong vòng
miễn phí. Cùng hai danh sách ấy cho biết quý `"K"` chỉ nằm ở **cuộn 2 đến 5**, còn `"A"` nằm ở cả sáu.

## 9. Câu đã chốt

1. **`ss` chỉ ở bước quay lại** — đọc từ bản ghi và từ `isDropSymbols: subState >= 1` (§4).
2. **Linh vật trái ăn `"2"` (bao lì xì), phải ăn `"3"` (túi vàng)** — `SlotTablePayline9906.js:400-430` `setupMulSymbols`
   đẩy `"2"` vào danh sách trái (`isLastLeft`) và `"3"` vào danh sách phải (`isLastRight`); `MultiplyResult9906.js:265-290`
   gắn danh sách trái với `ProjectTile_Multiply_Cat_*` và phải với `*_Tiger_*`.
3. 🔴 **Một ký hiệu chỉ được ăn MỘT lần.** Client đánh dấu ký hiệu đã bay (`isPlayedParticle`) và chỉ xoá dấu khi ký hiệu bị
   phá (`SlotTablePayline9906.js:311, 334`) hoặc khi cuộn quay lại từ đầu (`SlotReel9906.js:78`). `setupProjectiles`
   (`MultiplyResult9906.js:370-390`) đếm từ giá trị đang mang (vòng miễn phí) hoặc từ 1 (vòng tính tiền), cộng một bậc cho mỗi
   ký hiệu MỚI, rồi vẽ `lmul` của SERVER lên ký hiệu cuối — nên con số của server phải rơi đúng vào đó. Vì vậy ở một bước quay
   lại, chỉ những `"2"`/`"3"` vừa RƠI XUỐNG mới nâng hệ số; cái sống sót thì không.
4. **Tên ô sai dễ nhầm**: `"A"` là Scatter và `"K"` là quý; `"8"` và `"9"` là hai ký hiệu số thường. Trong mã chúng là
   `Scatter`, `Wild`, `Eight`, `Nine`.
5. **Chữ hướng dẫn trong `INTRO_GAME_PLAY` (`Config9906.js:152-157`) là chữ thừa của bản khác**: nó nói "15 `[JP]`",
   "6 `[A]`", "6 `[R]`", trong khi bản ghi cho thấy **3** `A` mở 10 lượt miễn phí (v1) và **3** `JP` nổ hũ (v15), và game
   không có ký hiệu `R` nào. `PAY_LINE_MATRIX` ở cùng tệp cũng là của một lưới năm cuộn. Tin bản ghi.
