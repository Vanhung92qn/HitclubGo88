# Thiết kế: Thỏ Ngố (632) trên ngăn xếp slot cc30

"Bánh Vàng Của Thỏ Ngố" — slot Ktek **bản v3 thứ hai** của dòng Hitclub + Go88, sau Nhịp Điệu Sân Cỏ (631).
Khảo sát họ: [`KHAO-SAT-KTEK.md`](KHAO-SAT-KTEK.md). Danh mục việc phải chạm khi thêm một slot cc30:
[`THEM-SLOT-KTEK.md`](THEM-SLOT-KTEK.md). Mẫu đi trước cùng biến thể dây:
[`THIET-KE-SLOT-NHIP-DIEU-SAN-CO.md`](THIET-KE-SLOT-NHIP-DIEU-SAN-CO.md). Dây: [`HOP-DONG-THO-NGO.md`](HOP-DONG-THO-NGO.md).

| Mục | Nội dung | Gói |
|---|---|---|
| 1 | Quyết định | 1–3 |
| 2 | Luật thuần | 1 |
| 3 | Hộp Quà — bộ phận đắt nhất của game | 1 |
| 4 | Phiên và bước | 1 |
| 5 | Cược, hũ, tỉ lệ trả | 1 |
| 6 | Bảng DB | 2 |
| 7 | Can thiệp của admin | 1 (luật) · 3 (trang) |
| 8 | Sảnh, lịch sử, trang quản trị | 2–3 |
| 9 | Kiểm thử | 1–3 |

---

## 1. Quyết định

| Thứ | Giá trị | Nguồn |
|---|---|---|
| Mã chuẩn (gid) | **632** | phiếu 48 |
| Dịch vụ (`sId`) | `9697` | `GameConfig9697.ts` `GAME_ID` |
| Gói client | `ktek_slotv3_9697` | — |
| Ô sảnh | `kts_9697` | `go88.capturedLobby.json`, `hitclub.capturedLobby.json` |
| Cảnh | `g9697-VI` | `capturedLobby` `sceneName` |
| Tên hiển thị | **Thỏ Ngố** | `capturedLobby` `gameName` |
| Biến thể dây | **C** — slot v3, khoá ngắn, sự kiện hũ tên `jud` | [`KHAO-SAT-KTEK.md`](KHAO-SAT-KTEK.md) §3.4 |
| Bàn | 5 cuộn × 4 hàng, **25 đường cố định** | `GameConfig9697.ts` `TABLE_FORMAT`, `LINE_NUMBER` |
| Mệnh giá | 1 xu một đường ⇒ **25 xu một lượt** | `9697_Info_7.png` "Tổng cược = 25 x Mức cược" |
| Mức cược | **10**, khoá `1`…`9`, `a`; mức phụ một, khoá `0` | `bId` "70" của bản ghi; 10 khoá hũ |
| Hũ | **một GRAND mỗi mức cược**, khoá `9697_<mức>_GRAND` | `GameConfig9697.ts` `DEFAULT_TRIAL_JACKPOT.VND` |

Như 9710, phiếu không nói mấy bậc hũ và client nói **một**: `DEFAULT_TRIAL_JACKPOT.VND` chỉ liệt kê
`9697_1_GRAND` … `9697_a_GRAND`. Mười pool, một bậc.

**Tên trong mã: `ThoNgo`.** Tên riêng của game, đúng ngoại lệ CLAUDE.md §2, cùng lối với `NguLong`, `NgoKhong`.

---

## 2. Luật thuần (`backend/src/Games.Slots/ThoNgo/**`, không I/O)

**Ký hiệu** (`ThoNgoSymbols`). Tám ký hiệu trả — mã client `"2"`…`"9"` theo thứ tự giá giảm dần — Scatter `"A"`,
Cột WILD `"K"`, và bốn **Bánh Trung Thu WILD**: `"K1"` Thập Cẩm, `"K2"` Khoai Môn, `"K3"` Matcha, `"K4"` Tuyết.

🔴 Bốn ký hiệu rẻ nhất **vẽ là A, K, Q, J nhưng mã là `"6"`, `"7"`, `"8"`, `"9"`** — chữ trên hình không khớp chữ của mã,
đúng cái bẫy của 9710. Ở đây **có khác tiền**: bốn con trả khác nhau (8/20/60 … 2/5/10), nên ghép sai hình là ghép sai giá
trên trang quản trị. Tên trong mã đi theo **mã**, không theo hình.

**Bảng trả** (`9697_Info_5.png`), xu cho chuỗi 3 / 4 / 5:

| `"2"` lân | `"3"` lồng đèn | `"4"` trống | `"5"` ấm trà | `"6"` (vẽ A) | `"7"` (vẽ K) | `"8"` (vẽ Q) | `"9"` (vẽ J) | `"K"` Cột WILD |
|---|---|---|---|---|---|---|---|---|
| 20/80/300 | 15/60/200 | 12/40/120 | 10/30/80 | 8/20/60 | 6/15/40 | 4/10/25 | 2/5/10 | 30/150/600 |

**Đọc đường.** Mọi wild — Cột WILD và bốn bánh — gộp về **một mã wild** trước khi đọc (`ThoNgoSymbols.Fold`), nên
`LinePays` của họ đọc được nguyên xi: chuỗi wild thuần trả theo hàng `"K"`. Khi chuỗi thắng là wild thuần, `pl` khai **mã
thật của ô đầu tiên** (`K1` nếu Thập Cẩm mở chuỗi), không khai `K`.

🔴 **Hệ số của một đường = tổng hệ số của các ô wild trong chuỗi, tối thiểu 1.** Matcha luôn ×2; Cột WILD mang hệ số của
cột. Bản ghi chứng minh: đường 1 đi qua `K-3`, `K-3`, `K3-2`, `K-10`, `K-2` khai hệ số `20` = 3+3+2+10+2.

**Bảng trả và cách đọc đường đã được chứng minh đến từng đồng** trên cả chín khung của bản ghi
`_frompack/9697_TutorialData_VND.json` (`ThoNgoRecordedTests`).

---

## 3. Hộp Quà — bộ phận đắt nhất của game

Đây là chỗ hầu hết tiền trả nằm, nên ghi kỹ (`9697_Info_1.png`, `_Info_2.png`).

1. **Thỏ ném bánh.** Sau mỗi lượt quay, thỏ ném **tối đa 6** bánh WILD vào ma trận. Mỗi bánh đè lên một ô trả, không bao
   giờ đè lên Scatter, lên một Khoai Môn đang giữ, hay lên một cuộn đang có Cột WILD.
2. **Bốn loại.** Thập Cẩm `K1` trả nóng **0,5 × tổng cược**; Khoai Môn `K2` **ở lại thêm 1 lượt**; Matcha `K3` **×2** cho
   mọi đường thắng đi qua nó; Tuyết `K4` là wild thường.
3. **Bánh rời ma trận thì trượt vào Hộp Quà** của cuộn mình. Thứ tự vào hộp: **Khoai Môn hết hạn trước, rồi bánh mới**,
   mỗi nhóm theo ô tăng dần. (Bản ghi: hộp cuộn 4 đi từ `K1` thành `K1;K2;K1` khi một Thập Cẩm ở ô 12 và một Khoai Môn
   hết hạn ở ô 14 cùng trượt vào.)
4. **Hộp sống hay chết.** Hộp thu được ≥ 1 bánh thì **ở lại đến khi đầy**; hộp rỗng mà không thu được gì thì **biến mất ở
   lượt sau**. Trong Free Game hộp **không bao giờ biến mất**, và cuộn nào cũng có một hộp.
5. **Bốn bánh là đầy** ⇒ cả cuộn thành **Cột WILD**: hệ số `1 + số Matcha`, đứng thêm `số Khoai Môn` lượt, trả nóng
   `số Thập Cẩm × 0,5 × tổng cược`, và trong Free Game **+1 lượt quay miễn phí**. Hộp của ván tính tiền mất theo cột;
   hộp của Free Game về rỗng và nạp lại.
6. **Thập Cẩm trả hai lần**, và đó là đúng: một lần khi nằm trên ma trận, một lần nữa khi hộp chứa nó đầy. Bản ghi xác
   nhận (khung 6 trả hai ô `K1` trên lưới; khung 9 trả lại chúng từ hai hộp đầy).
7. **Hộp Quà May Mắn** (`9697_Info_4.png`). Khi Free Game mở, **một hộp** thành Hộp May Mắn (`grp`). Lấp đầy nó ⇒
   **nổ hũ ngay**; cột đó thành Cột WILD **hệ số ×10**, **đứng đến hết Free Game** (`sPF` "12-99"), vẫn **+1 lượt miễn
   phí**, và **không trả nóng** dù hộp có bao nhiêu Thập Cẩm (bản ghi: hộp `K1;K2;K1;K1` trả `0.0000`).

**Giới hạn đã chọn, không có trong ảnh luật:** một hộp nhận tối đa bốn bánh trong một lần thu; bánh thứ năm trở đi của
cùng lần thu bị bỏ, vì bốn cái đầu đã biến cuộn thành Cột WILD và hộp không còn ở đó để nhận. Hiếm (cần ≥ 5 bánh cùng
rơi vào một cuộn trong một lượt) và không ăn tiền của ai: tiền của Thập Cẩm trên lưới đã trả lúc nó rơi.

---

## 4. Phiên và bước

| Bước | Lệnh | Khi nào |
|---|---|---|
| Lượt tính tiền | `ng` | mở phiên |
| Lượt miễn phí | `fg` | 3 / 4 / 5 Scatter ⇒ **6 lượt**; mỗi Cột WILD đầy trong Free Game **+1** |

- **4 Scatter thưởng thêm 3 × tổng cược, 5 Scatter 10 ×** (`scWAmt`), nằm trong `wa` và trong `wat`; client tự trừ ra để
  vẽ riêng.
- **Scatter không bao giờ xuất hiện trong Free Game.**
- **Free Game kết thúc ngay khi đạt ×10.000 tổng cược, không tính tiền hũ.** Lượt chạm trần chỉ được trả **phần còn
  thiếu** (`lmW`), các lượt còn lại bị bỏ, nhưng **số lượt đã cộng thì vẫn tính vào `fta`** (bản ghi: khung cuối `fg` 3,
  `fta` 11, `fRe` 0).
- **Hai mặt bàn tách hẳn**: bàn của ván tính tiền (`cRPN`, `sPN`, `iCLN`, `nMx`) người chơi **mang theo giữa các phiên**
  (`Cc30SlotCarries`, theo từng mức cược); bàn của Free Game (`cRPF`, `sPF`, `iCLF`, `fMx`) sinh ra rỗng và chết theo vòng.

---

## 5. Cược, hũ, tỉ lệ trả

**Thang cược** (`ThoNgoGame.Ladder`): xu 40 · 80 · 200 · 400 · 800 · 2.000 · 4.000 · 8.000 · 20.000 · 40.000
⇒ tổng cược 1.000 … 1.000.000. Mọi xu đều **chẵn**, nên nửa tổng cược (phần thưởng nóng) luôn là số nguyên.

**Hũ**: một GRAND mỗi mức cược, mầm **12.500 xu = 500 tổng cược**, góp **1 %** mỗi lượt tính tiền. Bản ghi chứng minh cả
hai: chín pool nằm đúng mầm, riêng `9697_7_GRAND` đọc 50.001.000 = mầm 50.000.000 + 1 % của một lượt 100.000.

🔴 **Mầm 500 tổng cược ép nhịp nổ.** Phần trả về của hũ = `500 × (số lần nổ / số lượt) + 1 %`. Muốn hũ chiếm ~2 % thì
phải nổ khoảng **1 lần trong 50.000 lượt**. Đó là ràng buộc cứng, và nó quyết định hai con số dưới đây:

- Free Game mở **~1 lượt trong 500** (Scatter 1/16 mỗi cuộn, cần ≥ 3).
- Hộp May Mắn đầy **~1,2 % số vòng** (hộp rỗng, 6 lượt, thỏ ném ~0,79 bánh một lượt miễn phí trên 5 cuộn).

Nhân lại: **~1 lần nổ trong 60.000 lượt**, hũ ~1,8 %.

**Thỏ ném trong Free Game nhiều hơn trong ván tính tiền** (`9697_Info_3.png` bắt buộc thế): trung bình 0,79 so với 0,53
bánh một lượt, và thang số lượng bánh của Free Game nặng hơn ở mọi bậc từ 1 đến 6.

**Tỉ lệ trả đo được** (`ThoNgoRtpTests`, 10 triệu lượt, mức cược 7 — mọi mức đo như nhau vì không có gì đọc mức cược,
mầm hũ tính bằng xu của chính mức đó):

| Phần | Trả về | Ghi chú |
|---|---:|---|
| Đường của lượt tính tiền | **84,89 %** | gồm hệ số của Cột WILD; đường trần (không wild nào) chỉ đáng 17,8 % |
| Thưởng nóng Thập Cẩm | **7,45 %** | trên lưới và từ hộp đầy |
| Thưởng 4 / 5 Scatter | **0,02 %** | gần như không bao giờ |
| Lượt miễn phí (trừ hũ) | **0,90 %** | ~1 vòng / 502 lượt, 6 lượt một vòng |
| Hũ | **1,83 %** | 1 % góp + mầm: 167 lần nổ / 10 triệu lượt = 1 / 59.880 |
| **Tổng** | **95,09 %** | |

Nhịp của các bộ phận: một Cột WILD **mỗi 13,6 lượt**, một vòng Free Game **mỗi 502 lượt**, một lần nổ hũ
**mỗi 59.880 lượt**.

**Trần ×10.000 lấy đi bao nhiêu?** `maxed 0` — trong 10 triệu lượt **chưa một vòng nào chạm trần**, nên trần không lấy đi
phần trăm nào đo được của tỉ lệ trả. Lý do: một vòng 6 lượt miễn phí trả trung bình khoảng 4,5 tổng cược, còn trần là
10.000 tổng cược; chỉ một vòng có Cột WILD ×10 của Hộp May Mắn cộng thêm vài cột nữa mới tới gần. Trần là phanh an toàn,
không phải một phần của phép tính 95 %. Phép chỉnh về 95 % làm **sau** khi đã biết điều đó, và chỉ bằng một núm: tỉ lệ
Matcha trong bốn loại bánh.

🔴 **Nhiễu của phép đo lớn**: đuôi nặng (Cột WILD × hệ số, và pool 500 tổng cược) cho sai số chuẩn ~0,7 điểm ở 2 triệu
lượt, ~0,3 ở 10 triệu. Vì thế bài kiểm chốt ở 2 triệu lượt với khoảng **94–96 %**, còn việc chỉnh núm làm bằng một lần
chạy 10 triệu. Đổi trọng số mà **giữ nguyên tổng** (`CakeKinds` cộng lại vẫn 400) thì dòng ngẫu nhiên không lệch, nên hai
lần đo so được trực tiếp với nhau.

---

## 6. Bảng DB

Không có bảng mới. Dùng nguyên lớp tiền của họ cc30: `game.cc30_slot_session`, `game.cc30_slot_step`,
`game.cc30_slot_pool`, `game.cc30_slot_carry`, loại tài khoản **AK 67**, loại tham chiếu **RK 25**.
Một migration SQL (`V1065_thongo.sql`) chỉ làm ba việc: mười dòng `game.cc30_slot_pool` (mầm `12500 × xu`, góp 100 bp),
một dòng `game.game_switch` **đóng**, một dòng `game.session_game`.

## 7. Can thiệp của admin

`ThoNgoOrders`: **Nổ hũ** (mở Free Game, rồi mỗi lượt miễn phí ném bánh thẳng vào Hộp May Mắn ⇒ lượt thứ hai nổ) ·
**Mở Free Game** (3 Scatter) · **Không gì cả**.

🔴 **"Không gì cả" và auto-thua: cột vẫn đứng, nhưng lượt đó vẫn phải thua** (lead chốt 28/12).

- Cột WILD mà người chơi đã nhìn thấy hộp đầy thì **vẫn đứng và vẫn trả thưởng nóng của nó**. Giấu đi là nói dối trên màn
  hình: hộp đầy là trạng thái người chơi đã thấy từ các lượt trước.
- Nhưng **không đường nào được trả**: `DrawNothing` rút lại bốn cuộn còn lại cho tới khi cả 25 đường đều trắng.
- Một đường trả khi chuỗi dài 3, nên "không đường nào trả" ⇔ **ba ô đầu của mọi đường có hai ký hiệu khác nhau không phải
  wild**. Làm được khi **ít nhất hai trong ba cuộn 1, 2, 3 không bị Cột WILD phủ**; không làm được khi hai trong ba cuộn
  đó bị phủ — lúc ấy mỗi đường chỉ còn một ô của riêng nó, chuỗi chạm 3 dù ô đó là gì.
- Trường hợp không làm được thì lấy **lưới trả ít nhất**: `ThoNgoSpin.Losing` thử tám ký hiệu trên từng cuộn (mỗi cuộn
  một ký hiệu) và lấy tổ hợp rẻ nhất. Mọi đường nhìn thấy cùng một bộ cột, nên giữ được mọi đường ở cùng mức rẻ nhất
  cùng lúc — tức là **rẻ nhất trong MỌI lưới**, không chỉ trong các lưới "một cuộn một ký hiệu". Lưới đó trông phẳng, và
  chỉ bày ra đúng ở chỗ không có lưới nào trả 0.
- Ví dụ hai cột WILD ở cuộn 1 và 2: mọi đường thành `wild, wild, "9"` ⇒ chuỗi 3 của `"9"` = 2 xu, nhân hệ số của hai cột.
  Đó là đáy, và `ThoNgoRulesTests.An_ordered_loss_under_two_columns_on_the_first_reels_pays_the_least_a_grid_can` ghim nó.
- `ThoNgoSpin.IsBlank` nghĩa là **không đường nào trả và không Scatter nào rơi** — thưởng nóng của hộp đã đầy từ trước
  không tính vào đó.

**Đột biến đã làm** (28/12): bỏ vòng rút lại trong `DrawNothing` (`return spin;` ngay sau lần rút đầu) ⇒
`An_ordered_loss_pays_no_line_however_a_wild_column_stands` ĐỎ ở cả năm vị trí cuộn. Khôi phục, xanh lại.

## 8. Sảnh, lịch sử, trang quản trị

Ô sảnh `kts_9697` đã có sẵn trong cả hai `capturedLobby`: ba thẻ mức cược đọc `9697_1_GRAND`, `9697_3_GRAND`,
`9697_5_GRAND`, và `lobbyInfo` kiểu `SingleMini` đọc khoá cuối của `jackpotConfig.json`. Theo tiền lệ 9710, dòng thêm vào
`jackpotConfig.json` là `{"jackpotKeys": ["9697_a_GRAND"], "indexKey": "0"}` (lead duyệt 27/12).

## 9. Kiểm thử

| Bài | Chứng minh |
|---|---|
| `ThoNgoRecordedTests` | Cả chín khung của bản ghi, từng ô lưới, từng hộp, từng dòng `pl`, trần và `lmW` |
| `ThoNgoRulesTests` | Mỗi luật một bài, và **vòng đo chính là game** (`Spin`/`Advance` cùng hạt cho cùng số tiền) |
| `ThoNgoRtpTests` | 2 triệu lượt: tổng 94–96 %, và từng phần (đường, nóng, Scatter, Free Game, hũ) có khoảng riêng |
