# Thiết kế: Sắc Xuân Chợ Tết (622) trên ngăn xếp slot cc30

Ngày: 2026-12-28 · Trạng thái: **đang làm** (phiếu 38 — gói B: luật thuần + tỉ lệ trả; gói C dây, D migration, E trang quản trị,
F chơi thử còn lại). Dây: [`HOP-DONG-SAC-XUAN-CHO-TET.md`](HOP-DONG-SAC-XUAN-CHO-TET.md). Ngăn xếp dùng chung:
[`../../THIET-KE-SLOT-CC30.md`](../../THIET-KE-SLOT-CC30.md). Danh mục chỗ phải chạm: [`THEM-SLOT-KTEK.md`](THEM-SLOT-KTEK.md).

Mục lục: 1 Quyết định · 2 Luật thuần · 3 Phiên và bước · 4 Cược, hũ, tỉ lệ trả · 5 Chỗ ảnh luật không nói ·
6 Can thiệp của admin · 7 Danh sách hũ công khai · 8 Trang quản trị · 9 Lịch sử · 10 Đối soát và nén · 11 Kiểm thử · 12 Còn lại

## 1. Quyết định

| Chỗ | Chọn gì | Vì sao |
|---|---|---|
| Tầng | Bản thứ bảy của họ cc30, **không** tầng mới | `THEM-SLOT-KTEK.md` §1: luật + khung + một nhúm dòng khai báo |
| Biến thể dây | `Cc30SlotDialect.Short` (B) | `Config9906.js:146` `USE_SHORT_PARAM: true` |
| Ký quỹ / tham chiếu | `AccountKind.Cc30SlotJackpot = 67`, `LedgerReferenceKind.Cc30SlotSession = 25` | của cả họ, có cột `game_id` — không xin mã mới |
| Mức cược | **bảy** (`1`…`7`), một bậc cược thêm khoá `"0"` | `Config9906.js:140-152` `DEFAULT_TRIAL_JACKPOT` có bảy khoá; `MoneyDataStore.js:11-38` bỏ `STEPS` khi server gửi `mb` |
| Quỹ hũ | một GRAND **mỗi mức cược** (bảy quỹ) | khoá sảnh mang mức (`9906_<mức>_GRAND`), và client đọc cả bảy (§7) |
| Lưới | hình thoi **sáu cuộn** `[2, 3, 4, 4, 3, 2]` | `Config9906.js:114` `TABLE_FORMAT` |
| Giữ lưới trong luật | hình **chữ nhật 6 × 4**, `Cc30SlotGrid.NoCell` ở **chân** cuộn thấp | như vòng miễn phí của Ngũ Long; một chỉ số là một ô ở mọi nơi |
| Migration | `V1015_sacxuanchotet.sql`, mốc EF trong dải `[20261228220000, 20261228230000)` | dải của phiếu 38 |

Bậc trả thứ **sáu** và lưới sáu cuộn là thứ tầng họ chưa có: thêm ở `Games.Slots/Cc30/Ways.cs` trong một commit riêng
`feat(cc30)` (gói A, `7e8912670`), không rẽ nhánh theo gid.

## 2. Luật thuần (`backend/src/Games.Slots/SacXuanChoTet/**`, không I/O)

Bốn tệp, không đồng hồ, không RNG tự tạo (`CLAUDE.md` §8):

- `SacXuanChoTetSymbols.cs` — mã ký hiệu, tên trên dây, hình lưới, bảng trả sáu bậc (`WaysTable`), gương trái–phải, đóng/mở gói
  18 ô của dây;
- `SacXuanChoTetReels.cs` — trọng số rút: mười ký hiệu trả thưởng, Wild, Scatter, ký hiệu hũ, và phép rơi sau khi thắng;
- `SacXuanChoTetSpin.cs` — một bàn: các cách thắng hai đầu, hai hệ số nhân, ô bị phá, số Scatter, số ký hiệu hũ; thuần hàm.
  Cùng tệp: `SacXuanChoTetPlay`, các con số **là luật** (ngưỡng Scatter, 10 lượt, ×5 / ×20, 3 ô hũ);
- `SacXuanChoTetGame.cs` — `ICc30Slot`: phiên, các pha (`Finished` / `FreeSpin` / `Respin`), lệnh admin, `ReadGrid` cho trang
  quản trị.

Luật, theo ảnh luật trong bundle:

| | |
|---|---|
| Ma trận | **6 cuộn** cao `2-3-4-4-3-2` = 18 ô, **All Ways**, trả từ **cả hai đầu**: chuỗi bắt đầu ở cuộn 1 (`pl`) và chuỗi bắt đầu ở cuộn 6 (`rpl`), tối thiểu 3 cuộn (`Info_5.png`) |
| Bảng trả (3/4/5/6 cuộn, xu) | Bao lì xì & Túi vàng 15/20/25/30 · Bánh tét & Bánh chưng 10/12/18/20 · Quýt & Cúc 6/10/12/15 · Chữ A & Chữ K 5/8/10/12 · Chữ Q & Chữ J 4/6/8/10 (`Info_4.png`) |
| Wild | quạt đỏ "喜" (`K`), thay **mọi** ký hiệu trừ Scatter và Jackpot, **chỉ cuộn 2-3-4-5** (`Info_4.png`) |
| Hai hệ số nhân | Rắn Rộn Ràng nuốt **bao lì xì** `2` (bên trái), Ngựa Nghịch Ngợm nuốt **túi vàng** `3` (bên phải); ván thường mỗi bên tối đa **×5** (cộng lại ×10), vòng miễn phí tối đa **×20** (cộng lại ×40) (`Info_1.png`) |
| 🔴 Công thức trả | `thắng = (gốc trái + gốc phải) × (hệ số của BÊN NÀO CÓ THẮNG, cộng lại)`. Thắng cả hai đầu ⇒ nhân bằng **tổng hai hệ số**, nên ở hệ số nhỏ nhất vẫn **gấp đôi**. Đây là số học của chính bản này: client chỉ chạy hiệu ứng nhân khi `winAmount === normalWinAmount * totalMultiply` (`MultiplyResult9906.js:75-84`, `:258-299`), và bốn khung trả tiền của bản ghi đúng bằng tổng ấy |
| Nổ dây chuyền | mọi ô một chuỗi thắng phủ lên đều biến mất, ô còn lại **rơi xuống chân cuộn**, ký hiệu mới vào từ trên; còn thắng thì còn rơi |
| Vòng miễn phí | **3 Scatter `A` trở lên ⇒ 10 lượt**; mỗi Scatter rơi **trong** vòng miễn phí **+1 lượt** (`Info_2.png`) |
| Hệ số của vòng miễn phí | khởi đầu **×2** mỗi bên, mỗi ký hiệu **+2**, **"duy trì mãi"** đến hết vòng (`Info_2.png`) |
| Hũ | ký hiệu `JP` **chỉ có trong vòng miễn phí** (`Config9906.js:70-77`); **3 ô `JP` ⇒ nổ GRAND** (`Info_3.png` "Khai Lộc Đầu Xuân") |
| Cược | **25 xu** một lượt ở mọi mức (`Config9906.js:113` `TOTAL_BET_CREDIT`) |

Bảy trong bốn mươi ô của bảng trả được **đối chiếu đến từng xu** với bản ghi (`TutorialData9906.json`): `5` ba cuộn 10 và bốn
cuộn 12, `6` năm cuộn 12, `7` ba cuộn 6, `9` ba cuộn 5, `Q` ba cuộn 4 và **sáu cuộn 10**. Phần còn lại đọc từ `Info_4.png`.

## 3. Phiên và bước

Một **phiên** = một lượt quay tính tiền + mọi lượt nó mở (nổ dây chuyền, vòng miễn phí, nổ dây chuyền trong vòng miễn phí). Mỗi
bước là một dòng `game.cc30_slot_step`. Pha đổi bằng `Advance(state, command, …)`:

- `Respin` (lệnh 5) khi bàn vừa thắng, tức vừa phá ô nào;
- `FreeSpin` (lệnh 3) khi còn lượt miễn phí;
- hết cả hai thì phiên `Finished`.

Bốn điều của phiên, đọc thẳng từ bản ghi 17 khung:

- **Nổ dây chuyền chạy TRƯỚC vòng miễn phí.** Lượt tính tiền vừa thắng vừa có 3 Scatter thì chuỗi rơi chạy hết ở **ván thường**
  (`ss` 81), xong mới vào 10 lượt miễn phí. Lượt miễn phí thắng thì chuỗi rơi của nó là `ss` 82.
- **Nổ dây chuyền không tiêu lượt miễn phí**: `fRe` đứng yên suốt chuỗi (bản ghi v4 → v5, cùng `fRe` 7).
- 🔴 **Bước nổ dây chuyền KHÔNG cộng lượt miễn phí.** Scatter không phải ký hiệu trả thưởng nên **không chuỗi thắng nào phá nó**:
  nó đứng nguyên trên mọi bàn của chuỗi rơi. Đếm lại mỗi bước thì một Scatter được trả thành bằng ấy lượt. (Lỗi này đã có thật
  trong bản đầu của lane: vòng miễn phí dài 14,1 lượt thay vì 10,6.)
- **Hệ số của vòng miễn phí giữ qua cả chuỗi rơi**, còn hệ số của ván thường tính **lại từ 1 mỗi bước** —
  `MultiplyResult9906.js:370-390` `setupProjectiles` lấy mốc đầu là `currentMulValues` khi `mode == "freeGame"` và là
  `defaultMul` (= 1) khi không.
- 🔴 **Một bao lì xì hay túi vàng chỉ được ăn MỘT lần.** Ở bước nổ dây chuyền, chỉ những `"2"`/`"3"` **vừa rơi xuống** mới nâng
  hệ số; cái sống sót từ bàn trước thì không. Client đánh dấu ký hiệu đã bay (`isPlayedParticle`) và chỉ xoá dấu khi ký hiệu bị
  phá (`SlotTablePayline9906.js:311, 334`) hay khi cuộn quay lại từ đầu (`SlotReel9906.js:78`); `setupProjectiles` cộng một bậc
  cho mỗi ký hiệu mới rồi vẽ `lmul` của SERVER lên ký hiệu cuối cùng, nên con số của server phải rơi đúng vào đó. Đếm cả ký hiệu
  sống sót thì người chơi thấy số nhảy mà không có gì bay vào linh vật — và ảnh luật nói "tăng thêm 2", một lần, chứ không phải
  mỗi bàn của chuỗi. Bản ghi không phân xử được chuyện này (không bàn nổ dây chuyền nào của nó có `"2"` hay `"3"`); mã client
  thì có. Luật này nằm ở `SacXuanChoTetSymbols.Arrived`.

Bốn khoản tiền phiên giữ riêng, đúng như bốn ô của khung: `fa` (chỉ **lượt miễn phí**), `fra` (nổ dây chuyền **trong** vòng miễn
phí), `nra` (nổ dây chuyền của ván thường), `cfa` (chuỗi rơi hiện tại, tính cả lượt mở ra nó). `rta` đếm số lần nợ nổ dây chuyền.

## 4. Cược, hũ, tỉ lệ trả

- Một lượt = **25 xu**; giá xu `40 · 200 · 400 · 2.000 · 4.000 · 20.000 · 40.000` ⇒ lượt cược
  `1.000 · 5.000 · 10.000 · 50.000 · 100.000 · 500.000 · 1.000.000` (cái cuối đúng bằng `MAX_BET` của client). Một bậc cược
  thêm, khoá `"0"`.
- Hũ: một GRAND mỗi mức, mầm **20.000 xu của mức** (= 800 lượt cược), góp **1 %** mỗi lượt tính tiền. Hai con số ấy đọc được
  thẳng từ bản ghi: `trialJpl` có `9906_1_GRAND;800000` (= 20.000 × 40) cho tới `9906_7_GRAND;800010000`
  (= 20.000 × 40.000 **+ 1 % của một lượt 1.000.000**).
- Vì mầm và góp đều tính theo xu của chính mức ấy, **tỉ lệ trả như nhau ở cả bảy mức** — bài đo chạy ở mức rẻ nhất và đắt nhất
  để chứng minh điều đó.
- Nổ hũ **không có thưởng thêm của nhà cái** (`JackpotPop.Boost` = 0): bản ghi v15 làm `wat` tăng đúng 800.010.000, bằng đúng
  số quỹ đang giữ.
- Tỉ lệ trả đo bằng mô phỏng (`SacXuanChoTetRtpTests`), không có công thức đóng: nổ dây chuyền nối bàn này với bàn sau, và hệ số
  của vòng miễn phí phụ thuộc cả vòng.

### 4.1 Số đo

Hai lượt chạy **8 triệu vòng** mỗi lượt, ở hai đầu thang cược (mức 1 = 40 xu, mức 7 = 40.000 xu), RNG là
`RandomNumberGenerator`. Mỗi phần tính trên **tổng tiền cược**, cộng lại ra tỉ lệ trả:

| Phần | Mức 1 (40 xu) | Mức 7 (40.000 xu) | Ghim trong bài đo |
|---|---:|---:|---:|
| Bàn tính tiền (vòng trả tiền) | 54,8426 % | 54,8634 % | 54,853 % |
| Nổ dây chuyền của vòng ấy | 5,9392 % | 5,9686 % | 5,954 % |
| Vòng miễn phí | 26,9686 % | 26,9061 % | 26,937 % |
| Nổ dây chuyền trong vòng miễn phí | 4,9356 % | 5,0176 % | 4,977 % |
| Hũ (góp 1 % + tiền nổ) | 1,9275 % | 1,9888 % | 2,000 % |
| **Tổng** | **94,6136 %** ± 0,2937 % | **94,7444 %** ± 0,2955 % | **94,721 %** |

Phần hũ là con số duy nhất tính được bằng tay, nên bài đo **khẳng định** nó chứ không đo:
góp 1 % + mầm 20.000 xu × tần suất nổ 1/80.000 ÷ 25 xu một vòng = 1,000 % + 1,000 % = **2,000 %**
(`Assert.Equal(PinnedPool, (PinnedPopRate * SeedCoins / SpinCoins) + 0.01, 5)`). Tần suất nổ đo được: 193 lần nổ trên
16 triệu vòng của hai lượt này, và 493 lần trên 40 triệu vòng của mọi lượt lane đã chạy = **1/81.136**, cách con số tròn
1/80.000 nửa độ lệch. Sai lệch của riêng cột hũ giữa hai mức (1,93 % với 1,99 %) chỉ là nhiễu của 93 và 100 lần nổ.

Ba con số khác được ghim vì chúng chặn đường hồi quy:

- **1 vòng miễn phí mở ra mỗi 151 vòng** (mức 1 đo 1/152);
- mỗi lần mở ăn trung bình **10,62 vòng quay** — cao hơn 10 vì mỗi Scatter rơi trong một vòng QUAY miễn phí thêm một vòng.
  Chính chỗ này từng sai: đếm cả Scatter của các bàn nổ dây chuyền làm vòng miễn phí dài 14,1 vòng và tỉ lệ trả vọt lên 231 %
  (`SacXuanChoTetGame.Stepped`: `respin ? 0 : …`);
- một bàn của ván thường thắng, nên rơi tiếp, **0,433 lần một vòng**.

Hai trọng số được chọn để ra 95 %: bao lì xì và túi vàng cùng ở **37** phần (hai ký hiệu trả cao nhất, và cũng là thức ăn của
hai linh vật — nên đây là cần gạt mạnh nhất: 32 → 48 kéo tỉ lệ trả từ 88 % lên 112 %), và quý ở **103 phần vạn** mỗi ô của
cuộn 2 đến 5, cần gạt nhỏ hơn (≈ 0,2 điểm một phần) để chỉnh nốt.

### 4.4 Bảng DB (gói D, **đã làm**)

`V1015_sacxuanchotet.sql`, mốc EF `20261228220000`: bảy dòng `game.cc30_slot_pool` GRAND (tier 4), **một quỹ mỗi mức cược**,
hạt giống 20.000 xu **của chính mức đó** (800.000 ở mức 1 … 800.000.000 ở mức 7) và góp 100 phần vạn; `game.game_switch` 622
**đóng**; một dòng `game.session_game` (không có lease — mỗi lượt quay của chính người chơi phục vụ nó, máy dò sau deploy đọc ở
đó). Hai đầu của thang quỹ là số của chính bản ghi: `trialJpl` cho `9906_1_GRAND` 800.000 và `9906_7_GRAND` 800.010.000, tức
800.000.000 cộng 1 % của lượt quay 1.000.000 vừa trừ.

Không có bảng ván riêng: họ cc30 dùng kho phiên chung `game.cc30_slot_*`, ký quỹ `AccountKind.Cc30SlotJackpot` (67), tham chiếu
`LedgerReferenceKind.Cc30SlotSession` (25). Không thêm loại tài khoản hay bảng ván nào, nên `ClosedSwitchSql`,
`RoundReconciliationTests` và `CardTableSchemaTests` không phải sửa; `SlotSectionAdminTests` đếm `Cc30Slots.All` nên cũng không.
Hai danh sách đếm game thì phải thêm 622, cùng commit: `MaintenanceWordsTests.ProductionGames` và `WireDialectTests.GenerationB`.

## 5. Chỗ ảnh luật không nói

Ảnh luật ấn định bảng trả, hình lưới, trần hệ số, ngưỡng Scatter và ngưỡng hũ. Nó **không** nói: tỉ lệ ra từng ký hiệu, tỉ lệ ra
Wild, tỉ lệ ra Scatter (ván thường và vòng miễn phí), tỉ lệ ra `JP`. Những số ấy chọn cho ra 95 %, ghi ở `SacXuanChoTetReels.cs`.

Ba chỗ luật **tự chọn**, lead duyệt 27/12/2026:

1. **4, 5 hay 6 Scatter vẫn 10 lượt.** `Info_2.png` chỉ viết "Kích hoạt Vòng Quay Miễn Phí", không có thang; bản ghi có đúng 3
   Scatter và cho `fg` 10. Không có nguồn nào cho một thang, nên không bịa ra một cái.
2. **Nổ hũ từ 3 ô `JP`.** Bàn nổ hũ duy nhất của bản ghi (v15) có đúng ba, ảnh luật không nêu số khác.
3. **Ô mới rơi vào không bao giờ là Scatter hay `JP`.** Không một bước nào trong sáu lần rơi của bản ghi rút ra hai thứ đó, nên
   bản ghi không nói gì; chọn bên cẩn thận hơn — một chuỗi rơi không mở thêm được vòng miễn phí bên trong vòng nó đang chạy, và
   không nổ được hũ trên bàn mà người chơi chưa quay cho.

Một chỗ nữa, ghi lại để người sau không tưởng là lỗi: trong sáu lần rơi của bản ghi, **35 trên 36 cuộn** đúng y phép rơi
"ô sống tụt xuống chân, ô mới vào từ trên". Cuộn thứ 3 của v8 → v9 thì không: cuộn ấy là `6, J, Q, 6`, hai quả quýt đều nằm
trong chuỗi thắng nên J và Q phải tụt xuống chân, nhưng server của hãng gửi `8, J, Q, 6` — J và Q đứng nguyên và một quả quýt
nữa ở chân. **Cuộn thứ 5 của chính lần rơi ấy** có hình dạng y hệt (phá đầu và phá chân, một ô sống ở giữa) và **có** tụt, hai
cuộn của lần rơi ngay trước cũng vậy. Một ô trong một tệp tutorial đóng sẵn, không phải luật thứ hai; bài kiểm tra ghi tên cuộn
ấy và bỏ nó ra.

## 6. Can thiệp của admin (sandbox, `docs/TINH-NANG-CHO-PHEP.md`)

Ba lệnh, đúng thứ tự trang hiện (`SacXuanChoTetOrders`):

| Mã | Nghĩa |
|---|---|
| `1:4` | Nổ hũ GRAND — lượt tính tiền mở vòng miễn phí, lượt miễn phí đầu đặt đủ ba ô `JP` |
| `2` | Vòng quay miễn phí |
| `3` | Không trúng gì |

Mọi lệnh áp được lên **mọi** mức cược (`Fits`). Auto thua dùng của họ (`Cc30SlotLevers.AutoLoseBp`), chỉ hiện ở mục Auto thua.

## 7. Danh sách hũ công khai

Ô sảnh `kts_9906`: một hàng **mỗi mức cược**, khoá `9906_<mức>_GRAND` (`Cc30LobbyTiles`). Game đóng thì không có hàng nào — ô giữ
nhãn mặc định của client, không bịa số 0.

🔴 Client đọc **cả bảy** khoá, không phải bốn như phiếu ghi: bản chụp sảnh của hai cổng có hàng cho các mức `1`, `2`, `3`, `5`,
còn `Platform.Api/Dialects/SimmsJson/Lobby/jackpotConfig.json` đã có sẵn `9906_4_GRAND`, `9906_6_GRAND`, `9906_7_GRAND`.

## 8. Trang quản trị

Gói E, **đã làm**. Một mục ở `Platform.Admin/web/src/cc30Slots.ts` (gid 622) + **14 ảnh** chép nguyên byte ở
`web/public/cc30/622/` (13 ký hiệu + chữ tựa, 449.898 byte), nguồn và sha256 từng tệp ghi ở `SOURCES.md` của thư mục ấy.
Không endpoint mới, không sửa gì khác: trang, danh sách "Chỉnh cầu" và trang Auto thua đều đọc `CC30_SLOT_IDS`.

Lưới vẽ bằng `Cc30SlotGrid` 6 × 4 với `NoCell` ở chân cuộn thấp — trang không vẽ gì ở ô ấy và căn giữa phần cuộn thật có.
Khối `art` **không có** trường hình dạng: số cuộn và số hàng lấy từ lưới server gửi.

🔴 Hai cái bẫy khi chép ảnh, đã ghi lại trong `SOURCES.md`:
- **Chữ trên ảnh không phải mã.** Mã `8` vẽ chữ **A**, mã `9` vẽ chữ **K** — mà Scatter của bản này mới là `A` (mã 13) và Wild
  mới là `K` (mã 12). Chính chỗ này buộc đổi tên `LetterA`/`LetterK` → `Eight`/`Nine` trong mã nguồn.
- **Cùng tên tệp ở hai nhánh.** `_autoatlas/trang_18b14f4c5/` có cả `2.png` ở gốc lẫn `2/2.png` trong thư mục con, và chúng là
  hai ảnh khác nhau. Lấy đúng nhánh bằng `__uuid__` trong `_frompack/SlotSymbol9906.prefab`, không đoán theo tên.

## 9. Lịch sử

- Lịch sử của họ: `getHistoryUserSpins` / `…Summary` / `…Details`, khung ở `SacXuanChoTetFrames` (gói C).
- Lịch sử sảnh: mã ván và lời kể ở `HistoryWords` (gói C).
- Lịch sử chung: `[622] = new("kts_9906")` (gói C).

## 10. Đối soát và nén

Của họ, không thêm câu nào: `Cc30SlotReconciliation` đọc theo `game_id`; nén 30 ngày giữ các lần nổ.

## 11. Kiểm thử

| Bộ | Bài |
|---|---|
| `Games.Slots.Tests` | `Cc30WaysTests` (gói A: bậc trả thứ sáu, lưới cuộn không đều) · `SacXuanChoTetRulesTests` (hình lưới và ô trống, All Ways hai đầu, Wild chỉ cuộn 2-5, công thức nhân, phép rơi, vòng miễn phí và hũ, bảy mức cược và bảy quỹ, ba lệnh admin) · `SacXuanChoTetRecordedTests` (đánh lại **cả 17 khung** của bản ghi, và sáu lần rơi) · `SacXuanChoTetRtpTests` (tỉ lệ trả) |
| `Platform.GameHost.Tests` | `SacXuanChoTetFramesTests` — so từng ô với TDATA (gói C) |
| `Platform.Ledger.Tests` | `SacXuanChoTetSchemaTests` — đọc lại bảy dòng quỹ từ PostgreSQL thật và so từng mức với `SacXuanChoTetGame.Pools` và `.Ladder`, công tắc đóng, có dòng `game.session_game` (gói D) · `WireDialectTests` (622 trong danh sách đời B) |
| `Platform.Identity.Tests` | `*Cc30Slot*`, `GenBAllGamesGuardTests`, `SlotSectionAdminTests` (gói C, D) |
| `e2e` | `cc30slot-admin.mjs` với `E2E_CC30_GAME=622` và `genb-reenter-flow.mjs` (gói E đã khai 622 ở cả hai) · `genb-sacxuanchotet-flow.mjs` — pha `sacxuanchotet-flow` của `genb-local.mjs`, một lượt mỗi cổng trên bản client `*-2712b` (gói F) |

## 12. Còn lại

- **Xong cả sáu gói A–F.** Công tắc 622 vẫn **đóng** trong V1015.
- Công tắc mở trên cổng thật cùng bản client `*-2812c`: gói `ktek_slot_9906` nằm trong danh sách AK1 (13 khung ký hiệu đổi tên ở bản cũ) — đo được ghi ở [`SOURCES.md`](../../../backend/src/Platform.Admin/web/public/cc30/622/SOURCES.md).
- Lượt chơi thử đầu (28/12, bản `*-2712b`): Hitclub **32 PASS / 0 FAIL**, Go88 **32 PASS / 0 FAIL**; mỗi cổng 6 phiên trong sổ, 0 giao dịch lệch, mọi ký hiệu đứng trên lưới vẽ đúng ảnh của nó (12 ký hiệu trên 3.090 ô ở Hitclub, 3.120 ô ở Go88).
