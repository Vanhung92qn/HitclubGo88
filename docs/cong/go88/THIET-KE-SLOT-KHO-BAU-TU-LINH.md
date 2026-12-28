# Thiết kế: Kho Báu Tứ Linh (628) — luật, cuộn và tỉ lệ trả

Ngày: 2026-12-27 · chat 44 đợt 4. Dây: [`HOP-DONG-KHO-BAU-TU-LINH.md`](HOP-DONG-KHO-BAU-TU-LINH.md).
Đích lead đã chốt cho cả nhóm Ktek: **trả 95 % kể cả hũ, ở MỌI bậc mua vàng, sai số ±0,5 điểm**
(phiếu chung của nhóm Ktek). Bảng trả lấy từ ảnh luật; chỗ ảnh không nói thì chọn để về 95 % và ghi ở đây.

Mục lục: 1 Khung game · 2 Bảng trả · 3 Mua vàng · 4 Cuộn vòng tính tiền · 5 Scatter và chọn vòng miễn phí ·
6 FREE GAME · 7 TOP UP · 8 Bát vàng · 9 Hũ · 10 Cộng lại 95 % · 11 Lệnh của trang quản trị

## 1. Khung game

5 cột × 3 hàng, **243 cách thắng** (`page_0.png`; `Config9991.js:103` `TABLE_FORMAT [3,3,3,3,3]`,
`:108` `PAY_LINE_ALLWAYS true`). Dãy phải bắt đầu từ cột 1, liên tiếp sang phải; mỗi biểu tượng chỉ trả
**dãy dài nhất**; dãy toàn WILD không trả (luật chung của `WaysTable`).

Một **xu** = `STEPS[bậc cược]` đồng (`page_1.png`: "1 xu = 25đ" ở bậc X1, và `STEPS` chia đúng 25).
Tổng cược = xu × `EXTRA_BET_STEPS[bậc mua]`. Tám bậc cược × năm bậc mua = 40 cặp `betId`.

## 2. Bảng trả (xu mỗi cách)

Từ `page_1.png` và `Config9991.js:157-176` `PAY_TABLE` — hai nguồn khớp nhau ở năm linh vật; chữ bài chỉ có ở ảnh.

| Biểu tượng | 3 cột | 4 cột | 5 cột |
|---|---|---|---|
| `2` cá vàng (luôn vàng) | 10 | 15 | 50 |
| `33` rồng vàng | 35 | 65 | 250 |
| `44` phụng vàng | 15 | 50 | 200 |
| `55` hổ vàng | 15 | 35 | 150 |
| `66` rùa vàng | 10 | 30 | 100 |
| `3`, `4`, `5`, `6` thường | 5 | 10 | 20 |
| `7`, `8`, `9` (A, K, Q) | 5 | 9 | 12 |

`K` (WILD) thay mọi biểu tượng trả tiền, không thay `A`. `A` (SCATTER) **không trả dòng** — nó mang một giá trị xu
dùng cho vòng miễn phí (bản ghi phiên 1: một Scatter, `winScatterAmount` có, `winAmount` không).

## 3. Mua vàng (bậc cược thêm)

`EXTRA_BET_STEPS` 8 · 18 · 38 · 68 · 88 xu. Mua càng nhiều thì càng nhiều linh vật lên **vàng**
(`Config9991.js:52-57` `EXTRA_BET_WITH_SYMBOL_VALUE`, `ExtraBetDetailDialog9991.js` `symbolIndex ["2","6","5","4","3"]`):

| Bậc mua | Xu | Vàng | Giá trị Scatter có thể rơi |
|---|---|---|---|
| 1 | 8 | `2` | 8 |
| 2 | 18 | + `66` | 8, 18 |
| 3 | 38 | + `55` | 8, 18, 38 |
| 4 | 68 | + `44` | 8, 18, 38, 68 |
| 5 | 88 | + `33` | 8, 18, 38, 68, 168 |

(`Config9991.js:149-156` `ACTIVE_SYMBOL` / `RANDOM_ACTIVE_SYMBOL`.) Mỗi giá trị **đều khả năng** trong danh sách
của bậc đó.

## 4. Cuộn vòng tính tiền

Mỗi ô rút **độc lập** theo trọng số của cột nó. Trọng số tính trên **1.000**.

**Cột 2, 3, 4** (giống nhau, mọi bậc mua — chỉ tên linh vật đổi thường ↔ vàng):

| `A` | `K` | `6`/`66` | `5`/`55` | `4`/`44` | `2` | `3`/`33` | `7` | `8` | `9` |
|---|---|---|---|---|---|---|---|---|---|
| 100 | 80 | 181 | 158 | 135 | 113 | 113 | 40 | 40 | 40 |

**Cột 5** — như trên nhưng **không có `K`**, phần đó chia cho linh vật: 201 · 176 · 151 · 126 · 126, `A` 100,
chữ bài 40 mỗi loại.

🔴 **Cột 1 và cột 5 không bao giờ có WILD** — `Config9991.js:45-51` `SYMBOL_NAME_LIST` cho hai cột đó không có `K`
(khung mẫu `TutorialData9991.json` có `K` ở cột 1 là bản ghi **chơi thử**; theo cấu hình client để lúc cuộn không
"nhảy" ra một hình mà dải cuộn không có). Hệ quả phụ: vì cột 1 không có WILD, **không dãy nào có thể toàn WILD**.

**Cột 1 là cái van chỉnh tỉ lệ**: mua càng nhiều vàng thì cột 1 càng ít chữ bài và càng nhiều linh vật — đúng câu
`INTRO_GAME_PLAY` "mua biểu tượng vàng để tăng tỉ lệ thắng". `A` luôn 100/1.000.

| Bậc mua | `7` | `8` | `9` | `A` | linh vật (6/5/4/2/3) |
|---|---|---|---|---|---|
| 1 | 220 | 220 | 219 | 100 | 62 · 54 · 47 · 39 · 39 |
| 2 | 196 | 196 | 195 | 100 | 81 · 71 · 61 · 50 · 50 |
| 3 | 139 | 138 | 138 | 100 | 125 · 110 · 94 · 78 · 78 |
| 4 | 63 | 62 | 62 | 100 | 184 · 161 · 138 · 115 · 115 |
| 5 | 37 | 37 | 37 | 100 | 204 · 178 · 153 · 127 · 127 |

(Thứ tự linh vật là rùa · hổ · phụng · cá · rồng; tên **vàng** thay tên thường đúng theo §3.)

## 5. Scatter và chọn vòng miễn phí

`A` 100/1.000 mỗi ô, cả năm cột ⇒ trung bình 1,5 Scatter một vòng (bản ghi: 1, 1, 3, 6, 6 — khớp).
**Sáu Scatter trở lên** mở lựa chọn (`extend.freeSpinOption [1,2]`): **1 trong 445 vòng**, trung bình 6,15 Scatter
lúc mở. Tổng giá trị của chúng là `winScatterCredit` = **S**, dùng cho cả hai nhánh.

S trung bình: 49 · 80 · 131 · 203 · 369 xu theo bậc mua 1…5.

## 6. FREE GAME (lựa chọn 1)

**8 vòng.** Cuộn chỉ có năm linh vật (vàng theo bậc mua) và ngọc `A1`
(`Config9991.js:58-70` `SYMBOL_NAME_FREE_GAME_LIST`). Trọng số mỗi cột, trên 1.000:
`A1` 20 · rùa 253 · hổ 221 · phụng 190 · cá 158 · rồng 158.

- `A1` **vừa là WILD vừa trả**: mỗi viên trả **S xu**; `extend.totalScatterCredit` cộng dồn (bản ghi phiên 4:
  418 → 836 → 1.254).
- **Ba viên `A1` trở lên** trong một vòng ⇒ **+3 vòng** (1 trong 333 vòng ⇒ trung bình 8,07 vòng một lượt).
- Hũ: xem §9.

## 7. TOP UP (lựa chọn 2)

**6 vòng**, bàn dính. Bàn mở ra là lưới của vòng tính tiền; sáu (hoặc hơn) ô `A` xanh dương **giữ nguyên vị trí và
giá trị**; mọi ô khác thành `10` (trống).

Mỗi vòng, **mỗi ô trống** rút độc lập:

| Kết quả | Trên 1.000 | Giá trị |
|---|---|---|
| `A1` ngọc xanh | theo bậc mua (bảng dưới) | **S** (tổng xanh dương), không đổi |
| `A2` ngọc vàng | 10 | tổng bàn **sau khi đặt xong ngọc xanh của chính vòng đó**; mọi ngọc vàng cùng vòng nhận cùng một số |
| `J` +1 vòng | 20 | ô trở lại trống |
| còn lại | phần dư | vẫn trống |

| Bậc mua | 1 | 2 | 3 | 4 | 5 |
|---|---|---|---|---|---|
| `A1` /1.000 | 88 | 155 | 134 | 97 | 56 |

Bảng này **không đơn điệu** vì nó được giải để **hai lựa chọn trả bằng nhau** ở mọi bậc mua (người chơi chọn thì
không nhánh nào trội): bội số tổng bàn / S cần đạt là 6,51 · 8,37 · 7,91 · 6,85 · 5,19.

Trả **một lần ở khung cuối**: tổng mọi giá trị trên bàn × xu (bản ghi: 288 + 6×288 + (576+576+1.728) = 4.896 xu).
Đầy 15 ô thì lượt dừng sớm — và **không** tự nổ hũ (xem §9, §10).

## 8. Bát vàng (bàn phụ)

Mở khi bàn vòng tính tiền có **ít nhất một WILD** (P = 0,528). Khi đó mở bát với xác suất theo bậc mua:

| Bậc mua | 1 | 2 | 3 | 4 | 5 |
|---|---|---|---|---|---|
| ppm (khi có WILD) | 963 | 1.881 | 1.574 | 1.816 | 2.350 |
| ~ mỗi bao nhiêu vòng | 1.967 | 1.007 | 1.204 | 1.043 | 806 |

Server **chọn bậc hũ trước**, rồi xếp 12 ô: **6 ô bậc đó + 2 ô mỗi bậc còn lại**. Vì mọi bậc khác chỉ có 2 ô, chỉ
bậc đã chọn mới đủ ba con — người chơi mở theo thứ tự nào cũng ra đúng nó, và bàn dừng ở ô thứ ba.

Bậc hũ mở khoá theo bậc mua — **mua 1–2 ⇒ MINI, MINOR; mua 3–5 ⇒ cả bốn** (ngoặc "Mở khoá hũ xu" của
`page_2.png` và mũi tên `page_3.png`, đọc cộng dồn; lead chốt 27/12, hợp đồng §9 câu 5). Trọng số:

| Bậc mua | MINI | MINOR | MAJOR | GRAND | E[hạt] (xu) |
|---|---|---|---|---|---|
| 1 | 980 | 20 | — | — | 236 |
| 2 | 960 | 40 | — | — | 272 |
| 3 | 930 | 60 | 9 | 1 | 686 |
| 4, 5 | 920 | 60 | 18 | 2 | 1.064 |

Bậc được rút **trước** rồi lưu trong phiên, nên vào lại giữa chừng vẫn ra đúng bậc đã rút.

## 9. Hũ

**32 quỹ** = 8 bậc cược × 4 bậc, khoá `TL_JP_<bậc cược>_<MINI|MINOR|MAJOR|GRAND>` (hợp đồng §7).
Hạt: **200 · 2.000 · 20.000 · 200.000 xu** của `bet.Coin`. Góp: **100 phần vạn (1 %)** của mọi vòng tính tiền,
chia MINI 15 % · MINOR 20 % · MAJOR 25 % · GRAND 40 %.

Hai đường trúng:

1. **Bát vàng** (§8) — mọi bậc, theo bảng trên. Chiếm **1,5 %** tiền cược.
2. **Vòng miễn phí** — một lần quay cho **cả lượt**, báo ở **khung cuối** của lượt (đúng như bản ghi, cả FREE GAME
   lẫn TOP UP đều nổ ở khung cuối). Bậc: **MINOR** khi mua 1–2, **GRAND** khi mua 3–5 — đúng nền mà
   `FreeGameDirector9991.ready` / `TopUpDirector9991.ready` chọn theo `khoá mua < 3`. Chiếm **0,5 %**.

| Bậc mua | 1 | 2 | 3 | 4 | 5 |
|---|---|---|---|---|---|
| bậc hũ của lượt | MINOR | MINOR | GRAND | GRAND | GRAND |
| ppm mỗi lượt miễn phí | 8.890 | 20.003 | 422 | 756 | 978 |

## 10. Cộng lại 95 %

| Phần | Tỉ lệ cược |
|---|---|
| Dòng thắng vòng tính tiền | 83,0 % → 87,1 % (tăng theo bậc mua) |
| Vòng miễn phí (dòng + ngọc), chưa kể hũ | 9,0 % → 4,9 % (giảm theo bậc mua) |
| Hạt hũ bát vàng | 1,5 % |
| Hạt hũ vòng miễn phí | 0,5 % |
| Góp quỹ (sẽ trả hết về người chơi) | 1,0 % |
| **Tổng** | **95,0 %** |

Tính đúng (công thức đóng cho dòng thắng và Scatter, Monte Carlo cho TOP UP), từng bậc mua:

| Bậc mua | 1 | 2 | 3 | 4 | 5 |
|---|---|---|---|---|---|
| tổng | 95,06 % | 94,96 % | 95,01 % | 94,97 % | 95,05 % |

`KhoBauTuLinhRtpTests` đo lại bằng mô phỏng có hạt giống, **cả năm bậc mua** và **cả hai lựa chọn** vòng miễn phí.

## 11. Lệnh của trang quản trị

`TuLinhOrders`: `Jackpot` (ép bát vàng mở và trả một bậc), `FreeGame` (ép đủ 6 Scatter), `Nothing` (vòng trắng).

**Auto thua** dùng `Nothing`: bàn không có dòng thắng, **không có WILD** (⇒ không mở bát vàng), và **dưới 6 Scatter**
(⇒ không mở FREE GAME lẫn TOP UP, và không có đường nào tới hũ). Công tắc game để **đóng** trong migration; lead mở.
