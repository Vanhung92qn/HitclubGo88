# Thiết kế: Sicbo Super (3407) — "Tụ Phú Quý"

Ngày: 2026-12-27 · Trạng thái: ĐANG LÀM (phiếu 37 đợt 4, bản thứ hai của họ Sicbo trên dòng này).
Bản thứ nhất: [`HOP-DONG-SICBO-DRAGON.md`](HOP-DONG-SICBO-DRAGON.md). Luật họ: [`../../THIET-KE-SICBO.md`](../../THIET-KE-SICBO.md).
Nhóm Ktek: [`KHAO-SAT-KTEK.md`](KHAO-SAT-KTEK.md) §4, §8.3.

Mục lục: 1 Quyết định · 2 Lấy từ đâu · 3 Phần dùng lại của họ · 4 Tụ Phú Quý · 5 MD5 · 6 Pha bóp ·
7 Những ô dây mới · 8 Kiểm thử · 9 Còn lại

## 1. Quyết định

Bundle `ktek_rng_3932`, ô sảnh `ktrng_3932`, cảnh `R3932` (và `R3932L`), mã chuẩn **3407** = 3000 + 407
([`../README.md`](../README.md) §5). Chạy trên **cửa cc30** như Sicbo Dragon, dùng lại lớp bàn đông người
`Platform.GameHost/Games/Cc30/Cc30Table.cs` (phiếu 37, đã lên main).

Ba điều riêng của bản này so với Dragon:

1. 🔴 **Tụ Phú Quý** — mỗi ván có một số cửa được nâng tỉ lệ trả. Dragon không có gì tương tự. Mục 4.
2. **Khoá dây NGẮN.** 3998 là bundle Ktek duy nhất nói khoá dài; 3932, 3997 và 3919 đều nói khoá ngắn
   ([`KHAO-SAT-KTEK.md`](KHAO-SAT-KTEK.md) §4), nên bản này đi trên `Cc30Wire`, không `KtekTableWire`.
3. **Bố cục MD5 khác** — mục 5.

**Không có sảnh bàn.** `T418/BTGameState3932.js:419-422` `isLobbyMode()` trả `false`: vào game là ngồi thẳng vào bàn,
thoát bàn là trả khung **rời game** (`lg`), không phải khung rời bàn — hệt như Dragon sau bản sửa của lead ngày 27/12.

## 2. Lấy từ đâu

| Điều | Nguồn |
|---|---|
| 52 cửa, thứ tự id | `scripts/T439/GameDefine3932.js:98-152` `MAP_BET_BOX`, `COUNT_RELEASE_BET: 52` — khớp `Games.Sicbo/Gate.cs:76-110` từng cửa một |
| Bảng tỉ lệ trả | Nhãn trong `_frompack/PopupHelp3932.prefab`: bốn nhãn thật (`one-oneDice x11`, `anyThree x31`, `six-six-sixDice x181`, `five-sixDice x6`) khớp `Paytable.cs`; 48 nhãn còn lại là chỗ giữ `"x2"` |
| Trần cược | Mọi nhãn trần trong cùng prefab là chỗ giữ `"200M"` ⇒ **không có số thật**, lấy `GateLimits.Dragon` |
| Ảnh luật | Ba ảnh: `Sprites/content_helpinfo.png` (905×3016, cột tỉ lệ và cột trần để TRỐNG, client điền lúc chạy qua `PopupHelp3932.js:160-187`), `Sprites/content_maxbet.png` (412×478, mọi ô giá trị trống), `Sprites/content_bonus.png` (905×279, trang Tụ Phú Quý — mục 4) |
| Trạng thái ván | `GameDefine3932.js:8-15` `MAP_GAME_STATE`: 0 INIT · 1 BETTING · 2 END_BETTING · 3 RESULT · 4 FINISH · **5 SQUEEZE** |
| Huy hiệu bonus | `GameDefine3932.js:236-240` `BONUS_TYPES {SINGLE: 1, DOUBLE: 2, TRIPLE: 3}`; `AssetsManager3932.js:95-111` chọn sprite, SINGLE không có sprite |
| Bậc mỹ thuật của tỉ lệ nâng | `GameDefine3932.js:482-494` `getRateValueBonus`: `lv1` ≤ 20 · `lv2` ≤ 100 · `lv3` > 100 |
| Ô `gb`, `gbw` | `GameWriter3932.js:298-317` `_parseGateBonus`, đọc ở `:721` (vào bàn) và `:1437` (khung người chơi) |

Đo tên băm: `do-ten-bam.py hitclub ktek_rng_3932` → **337 khung, 0 khung có băm** (bundle sạch, không phải vá như AK1).

## 3. Phần dùng lại của họ

Dùng **trọn vẹn**, không chép, không rẽ nhánh: `Games.Sicbo/Gate.cs` (52 cửa), `Paytable.cs` (tỉ lệ),
`Dice.cs`, `RoundSchedule.cs`, `Levers.cs` (can thiệp của admin), `Commitment` (cam kết MD5),
`GateLimits.Dragon` (trần cược — **không giãn thành bảy bậc**: `GateLimits` vốn đã là 52 số, `mxa` gửi đủ 52,
bảy dòng của bảng client tự điền từ đó).

`RoundRules.Settle` nhận thêm một tham số `raised`; mọi thứ khác của quyết toán giữ nguyên.

## 4. Tụ Phú Quý

### 4.1 Nhà vận hành cũ nói gì

`Sprites/content_bonus.png` (thẻ thứ hai của popup trợ giúp, `PopupHelp3932.js:13-30` `btnRule` / `btnBonus`):

> - Sau khi kết thúc cược, mỗi tụ sẽ có cơ hội biến thành **Tụ Phú Quý**.
> - **Tụ Phú Quý** sẽ thay đổi tỷ lệ trả thưởng trên tụ thành tỷ lệ trả thưởng mới một cách ngẫu nhiên.
> - Tỷ lệ trả thưởng mới sẽ **luôn cao hơn** tỷ lệ trả thưởng gốc.
> - Tỷ lệ trả thưởng trên **Tụ Phú Quý** sẽ trở về tỷ lệ trả thưởng gốc vào cuối ván.

Bốn câu đó là hợp đồng: rút **sau khi đóng cược**, **mỗi cửa** có cơ hội, **luôn nâng**, **hết ván là hết**.

### 4.2 Không phải Thiềm Thừ

| | Thiềm Thừ (407, `Bonus.cs`) | Tụ Phú Quý (3407, `GateBonus.cs`) |
|---|---|---|
| Rút lúc nào | Mở ván, cùng lúc với xúc xắc | **Đóng cược**, trước khi lật |
| Rơi vào đâu | Một cửa mà xúc xắc THẮNG | Cửa bất kỳ — lúc rút chưa ai biết cửa nào thắng |
| Bao nhiêu cửa | Một, và 97 % số ván không có | Trung bình 5,66; 99,78 % số ván có ít nhất một |
| Làm gì | Nhân tiền thắng lên ×2/×5/×10/×88 | Thay tỉ lệ của cửa bằng tỉ lệ cao hơn |

Một ván mang bonus này **hoặc** bonus kia, không bao giờ cả hai — `RoundRules.Settle` từ chối ván mang cả hai thay vì tự
chọn thứ tự áp dụng mà không ai quyết.

### 4.3 Ba nấc, hai huy hiệu

Client có ba `bonusType`, chỉ hai cái có hình (`AssetsManager3932.js:95-111`). Huy hiệu là trang trí, nên **không được
nói dối**: bậc nâng đặt đúng theo nghĩa của huy hiệu.

| Nấc | `bonusType` | Tỉ lệ mới | Huy hiệu |
|---|---|---|---|
| nhỏ | 1 `SINGLE` | `⌈3r/2⌉` | không có |
| vừa | 2 `DOUBLE` | `2r` | "×2" |
| lớn | 3 `TRIPLE` | `3r` | "×3" |

Trọng số **40 / 35 / 25**. `RaisedGate` từ chối `bonusType 2` mà không đúng gấp đôi và `bonusType 3` mà không đúng gấp ba.

### 4.4 Cơ hội của từng cửa, và vì sao mỗi cửa một khác

Cơ hội **không đều**. Nó được giải ngược từ mục tiêu: *mỗi cửa có thể nâng đều trả về đúng 95 %* trên 216 cách gieo,
đã tính Tụ Phú Quý. Cửa nào tỉ lệ gốc trả thấp thì được nâng thường xuyên hơn — không cửa nào thiệt hơn cửa nào.

```
q = (0,95 / trả_gốc − 1) / (E[nấc] − 1),  làm tròn tới phần vạn
E[nấc] = (40·⌈3r/2⌉ + 35·2r + 25·3r) / (100·r)
```

### 4.5 Bảng đủ 52 cửa

`r` = tỉ lệ gốc · `s1/s2/s3` = ba nấc · `q` = cơ hội của **mỗi** cửa đó, phần vạn · "trả" = tổng trả về của cửa.

| id | cửa | r | s1 | s2 | s3 | bậc mỹ thuật | gốc | q (bp) | trả |
|---|---|---:|---:|---:|---:|---|---:|---:|---:|
| 1–4 | Chẵn, Lẻ, Tài, Xỉu | 2 | — | — | — | — | 97,2222 % | 0 | **97,2222 %** |
| 5–10 | Đôi 1…6 | 11 | 17 | 22 | 33 | lv1/lv2/lv2 | 76,3889 % | 2281 | **95,0012 %** |
| 11 | Bão bất kỳ | 31 | 47 | 62 | 93 | lv2/lv2/lv2 | 86,1111 % | 977 | **94,9991 %** |
| 12–17 | Bộ ba 1…6 | 181 | 272 | 362 | 543 | lv3/lv3/lv3 | 83,7963 % | 1272 | **94,9999 %** |
| 18–32 | Cặp số (15 cửa) | 6 | 9 | 12 | 18 | lv1/lv1/lv1 | 83,3333 % | 1333 | **94,9971 %** |
| 33–38 | Cược một mặt 1…6 | 2 | — | — | — | — | 92,1296 % | 0 | **92,1296 %** |
| 39, 52 | Tổng 4, 17 | 61 | 92 | 122 | 183 | lv2/lv3/lv3 | 84,7222 % | 1152 | **95,0022 %** |
| 40, 51 | Tổng 5, 16 | 31 | 47 | 62 | 93 | lv2/lv2/lv2 | 86,1111 % | 977 | **94,9991 %** |
| 41, 50 | Tổng 6, 15 | 18 | 27 | 36 | 54 | lv2/lv2/lv2 | 83,3333 % | 1333 | **94,9971 %** |
| 42, 49 | Tổng 7, 14 | 13 | 20 | 26 | 39 | lv1/lv2/lv2 | 90,2778 % | 491 | **95,0002 %** |
| 43, 48 | Tổng 8, 13 | 9 | 14 | 18 | 27 | lv1/lv1/lv2 | 87,5000 % | 799 | **94,9962 %** |
| 44, 47 | Tổng 9, 12 | 7 | 11 | 14 | 21 | lv1/lv1/lv2 | 81,0185 % | 1600 | **95,0000 %** |
| 45, 46 | Tổng 10, 11 | 7 | 11 | 14 | 21 | lv1/lv1/lv2 | 87,5000 % | 795 | **95,0028 %** |

Mọi con số tính bằng phân số chính xác trên 216 cách gieo, không dấu phẩy động; `GateBonusReturnTests` ghim đúng từng
phân số. Cả ba bậc mỹ thuật đều dùng: `lv1` ở Cặp số và các tổng giữa · `lv2` ở Đôi, Bão, Tổng 5/16 và 6/15 ·
`lv3` ở Bộ ba và Tổng 4/17.

### 4.6 Mười cửa không bao giờ được nâng

- **Chẵn, Lẻ, Tài, Xỉu (1–4)** đã ở đúng **97,2222 %** = 210/216, tức trần của cả bàn. Nâng một chút là vượt. Đây
  **không phải ngoại lệ ghi cứng** — số học loại chúng ra: không `q > 0` nào giữ được chúng dưới trần.
- **Cược một mặt (33–38)** là cửa DUY NHẤT có tỉ lệ **bậc thang** (1 mặt x2 / 2 mặt x3 / 3 mặt x4), mà dây chỉ chở
  **một** số `payout` cho một cửa; ba nấc của nó (`single`, `double`, `triple` trong `PopupHelp3932.prefab`) đi trong
  `er`, là **danh sách chung cho cả sáu cửa một mặt, không có id** (`GameWriter3932.js:474-484` vứt nửa trái; `CompoBet3932.js:91-97` gán theo thứ tự). Nâng một cửa một mặt thì hai
  nhãn kia nói sai. Lý do là **của dây**, không phải của số học — cửa này đang ở 92,13 %, còn chỗ. Lead chốt để ngoài
  ngày 27/12. `RoundRules.Settle` từ chối thẳng một `RaisedGate` thuộc loại này, nên muốn bật phải quyết nghĩa của bậc
  thang ngay tại đường tiền.

### 4.7 Mỗi ván bao nhiêu cửa

Mỗi cửa rút riêng (Bernoulli độc lập), đúng chữ "mỗi tụ sẽ có cơ hội". Phân bố số cửa được nâng trong một ván:

| số cửa | 0 | 1 | 2 | 3 | 4 | 5 | 6 | 7 | 8 | ≥ 9 |
|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| % số ván | 0,22 | 1,44 | 4,69 | 9,86 | 15,11 | 17,99 | 17,30 | 13,83 | 9,37 | 10,19 |

Kỳ vọng **5,66** cửa mỗi ván; 99,78 % số ván có ít nhất một.

### 4.8 Đường tiền

1. **Rút lúc đóng cược**, bằng RNG mật mã (`IRandomSource`, CLAUDE.md quy tắc 15). `GateBonusDraw.Draw` **không nhận
   xúc xắc**: không kết quả nào — kể cả kết quả admin đặt — lái được bộ cửa này.
2. **Ghi vào ván trong CÙNG giao dịch với việc đóng cược.** Ghi `payout` **tuyệt đối**, không ghi hệ số: `s1` có làm
   tròn lên (181 → 272) nên tính lại là có đường trôi.
3. **Gửi `gb` SAU KHI COMMIT.** Không gửi gì về Tụ Phú Quý trước lúc đóng cược — kể cả cho khách ảo và bot.
4. **Quyết toán đọc số đã lưu**, không rút lại, không tra bảng. Ván chết giữa chừng rồi chạy lại dùng đúng bộ cửa đã ghi.
5. Cột mới trên bảng ván của họ phải cho **NULL** để ván 407 và 2407 không cần backfill.

### 4.9 Trần cược và khoảng an toàn JavaScript

Giữ nguyên `GateLimits.Dragon`. Tỉ lệ cao nhất của bản này là `3 × 181 = 543`; tích lớn nhất của trần với tỉ lệ cao nhất
là Bão bất kỳ `25.000.000 × 93 = 2,33e9`, dưới 9,007e15 rất xa.

`RoundRules.MostReturned` nhận **trần bội số của bản đang chơi** thay vì hằng số: 88 cho Thiềm Thừ (Tài Phú),
`GateBonusSteps.HighestMultiple` = 3 cho Tụ Phú Quý, 1 cho bản không có bonus nào. Bảng `GateLimits` là một bảng chứ
không thuộc bản nào, nên nó vẫn kiểm theo `RoundRules.HighestBonusMultiple` — trần của mọi bản (88).

## 5. MD5

Bố cục của 3932 **khác họ**: `md5 = MD5(key[0:keyI] + keyR + key[keyI:])` — `keyR` chèn vào giữa `key` ở vị trí `keyI`
(`scripts/T445/MD53932.js:131-146`). Ba ô `key`, `keyI`, `keyR` đi trên khung người chơi (`GameWriter3932.js:760-763`).

🔴 Bẫy: `scripts/T437/BTMD5_v23932.js` nối `keyR + key` không có dấu phân cách và **không được dùng** —
`GameDirector3932.js:16` đòi `T445/MD53932`.

Cam kết công bố trước khi nhận cược; ván bị lái thì hành xử đúng như Dragon (MD5 vẫn buộc vào xúc xắc rút lúc mở,
người chơi tính lại sẽ thấy không mở được — lái là **phát hiện được theo thiết kế**).

## 6. Pha bóp (SQUEEZE) — máy chủ KHÔNG phải làm gì

Lead dặn hoãn pha này ở bản đầu, với giả định máy chủ phải gửi trạng thái 5. Đọc mã thì **không phải**: trạng thái 5 là
của riêng client, không bao giờ đi trên dây.

- `GameDirector3932.js:143-144`: `r = cs`; chỉ khi **người chơi** bật bóp VÀ `cs` là RESULT hoặc FINISH thì client tự
  đổi `r = SQUEEZE_STATE`. Máy chủ vẫn chỉ gửi 0…4 như Dragon.
- Nút bóp do client tự bật tắt theo trạng thái (`GameDirector3932.js:277-278`: bật khi `cs` không phải END_BETTING và
  không phải RESULT), và công tắc là một ô cục bộ (`DataStore3932.js:8,15-19` `_isSqueeze`) — không có lệnh nào gửi lên.
- `DiceShaker3932.js:262` chỉ đọc ô cục bộ ấy để chạy kiểu lật chậm.

⇒ Không có việc gì để hoãn và không có việc gì để làm. Ghi lại ở đây để lần sau không ai tưởng là bỏ sót.

## 7. Những ô dây mới (so với Dragon)

| Ô | Ở đâu | Nghĩa |
|---|---|---|
| `gb` | khung người chơi, và lúc vào bàn | Danh sách `gateType:normalPayout:payout:bonusType`, ngăn bằng dấu phẩy |
| `gbw` | cùng chỗ | Danh sách id cửa thắng, để client biết Tụ Phú Quý nào ăn |
| `pdb` | khung FINISH | `type:bonus:money` cho popup nổ to của chính mình; `type` ∈ {1 BIG_WIN, 2 MEGA_WIN} (`GameWriter3932.js:1528-1540`) |
| `owb` | khung FINISH | Danh sách người khác trúng Tụ Phú Quý |
| `er` | khung trạng thái ván | Tỉ lệ phụ của Cược một mặt, danh sách chung không có id (mục 4.6) |

## 8. Kiểm thử

Đã có (gói luật thuần):

- `GateBonusReturnTests` — 7 bài: 42 cửa đều về 95 % (khoảng rộng nhất giữa chúng là 0,0001), không cửa nào quá
  210/216, mười cửa không nâng giữ đúng số của mình, huy hiệu không nói dối, cả ba bậc mỹ thuật đều tới, trần × tỉ lệ
  cao nhất vẫn an toàn JavaScript, thứ tự hỏi RNG cố định, bản không có Tụ Phú Quý không hỏi RNG lần nào.
- `RoundRulesTests` — 5 bài mới: cửa được nâng trả theo số ĐÃ LƯU (kể cả khi khác bảng hôm nay), cửa được nâng mà thua
  vẫn trả 0, ván mang cả hai bonus bị từ chối, một cửa nâng hai lần bị từ chối, nâng Cược một mặt bị từ chối,
  `MostReturned` theo trần của từng bản, và bộ cửa rút ra **giống hệt nhau trên cả 216 cách gieo**.

Phép đột biến đã chạy (CLAUDE.md §4):

1. Đổi cơ hội của Đôi 2281 → 9000 ⇒ `No_gate_returns_more_than_tai_xiu…` ĐỎ, in rõ "gate 5 returns 149.8264%".
2. Cho quyết toán bỏ qua tỉ lệ đã lưu (`if (false && raised is not null …)`) ⇒ hai bài tiền ĐỎ.

Cả hai lần khôi phục bằng cách ghi tệp mới (mtime mới) rồi dựng lại `--no-incremental`; sau khôi phục 154/154, 0 bỏ qua.

Còn phải có (gói sau, khi cắm vào kho ván và máy chủ):

- Ván chết giữa chừng sau khi đóng cược: lần chạy lại đọc đúng bộ cửa đã ghi, không rút lại.
- Admin đặt kết quả rồi mà bộ cửa vẫn là bộ đã ghi lúc đóng cược.
- Khung `gb` chỉ rời máy chủ sau COMMIT.

## 9. Còn lại

- Đăng ký `SicboVariants.Super` và cho `SicboVariant` mang `GateBonusOdds` (gói sau).
- Cột ván, bảng DB, đối soát, bốn chỗ đếm của một game mới.
- Trang chỉnh cầu của admin (mẫu Sun Rồng bản 2), ảnh chụp 390×844 và 1440×900, sáng và tối.
- Hợp đồng dây (sẽ đặt cạnh hợp đồng của Dragon) và một dòng trong [`README.md`](README.md).
