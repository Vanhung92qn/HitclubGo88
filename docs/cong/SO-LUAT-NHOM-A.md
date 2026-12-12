# So luật nhóm A — cổng Hitclub và Go88

Ngày: 2026-12-13 · Trạng thái: HIỆN HÀNH — so luật từng game nhóm A của client đời B (Hitclub, Go88) với họ game của ta
(`backend/src/Games.*`, `docs/THIET-KE-*.md`): khớp hay khác, việc phải làm, và luật thuần đã viết cho mỗi chỗ khác. Kế hoạch:
[`KE-HOACH-HITCLUB-GO88.md`](KE-HOACH-HITCLUB-GO88.md) §5, Pha 3.

Mục lục: 1 Tóm tắt · 2 Tài Xỉu (100) · 3 Tài Xỉu MD5 (101) · 4 Mini Poker (199) · 5 Kim Cương (202) · 6 Trên Dưới (206) ·
7 Việc nối dây (ngoài làn này) · 8 Câu hỏi cho chủ dự án · 9 Các game chưa so · 10 Tiến Lên Đếm Lá (1)

Nhãn của từng khẳng định:
- **[MÃ]** — đọc mã client hoặc mã của ta, kèm `file:dòng`;
- **[ĐO]** — so trên tệp, đếm hoặc chạy;
- **[SUY]** — rút từ hai loại trên, chưa kiểm;
- **[CHỦ]** — chủ dự án quyết, có ngày.

Đường dẫn:
- **Client**: của Go88 (`H:\out\go88_moi_PROJECT\assets\`). `T###/Tệp.ts` nằm trong `scripts/`; `Help/…png` nằm trong
  `resources/`. Hitclub có cùng tệp (chỉ khác số `T###`): các ảnh `Help/luatCHoi*.png` trùng từng byte, các controller ở đây
  giống hệt sau khi chuẩn hoá `T###` [ĐO]. Riêng `TXController` khác vài chỗ hiển thị, không chỗ nào chạm luật
  ([`hitclub/README.md`](hitclub/README.md)).
- **Backend**: tính từ `backend/src/`.
- **gid**: gid của client đời B (`T642/MessageCardGameHandler.ts:98-102`). gid chuẩn trên server do lead cổng cấp lúc nối dây.

## 1. Tóm tắt

| gid | Game | Kết luận | Đã làm trong làn này | Còn lại |
|---|---|---|---|---|
| 100 | Tài Xỉu | **KHỚP** luật ván (cân cửa, Tài > 10). **KHÁC** phế: 1% [SUY] so với 2% của Sunwin | — (phế là cấu hình) | Đặt phế 1% trong cấu hình stack; hũ ảo (§2.3) |
| 101 | Tài Xỉu MD5 | **KHÁC** — bản mới: không cân cửa, thắng 1,98×, cam kết MD5 ràng buộc kết quả | Luật thuần `Games.TaiXiu/Md5/` | Nối dây; tài khoản nhà cái; câu hỏi §8 |
| 199 | Mini Poker | **KHỚP** | — | — |
| 202 | Kim Cương | **KHÁC** — máy khác (biểu tượng, bảng trả, cách đếm cặp) | Máy `Games.Slots/KimCuongAnyTwo/` | Trọng số chờ chủ duyệt; cách đếm cặp [SUY] chờ chủ (§8) |
| 206 | Trên Dưới | **KHỚP** | — | — |
| 1 | Tiến Lên Đếm Lá | **KHÁC** — đếm lá như Sunwin, nhưng hàng phạt nặng (14 / 14 / 18), 11 loại ăn trắng cho mọi ván, chặt chồng dồn cho người chặt cuối | Bản `Games.TienLen/HeavyBombs/`; mức giữ 112 lá đã chứng minh | Nối dây (§7): mức giữ và quyết toán cùng một luật của bàn |

## 2. Tài Xỉu (gid 100)

### 2.1 Thắng thua — KHỚP

| | Client | Ta |
|---|---|---|
| Cửa thắng | Tài khi tổng > 10. Không có luật bộ ba [MÃ] `T095/TXController.ts:1451-1454` (cũng `:895`, `:1177`, `:1237`, `:1278`) | `Games.TaiXiu/Dice.cs:27` |
| Cân cửa | Có: ô `gR` "hoàn cân cửa", toast "Trả Tiền Cân Cửa." [MÃ] [`go88/HOP-DONG-TAI-XIU.md`](go88/HOP-DONG-TAI-XIU.md):145-150. Mục FAQ của nút trợ giúp cũng mang tên `"taixiuBalance"` (`T095/TXController.ts:511-517`) | Cửa nặng hơn được hoàn từ cược CUỐI trở về trước: `Games.TaiXiu/RoundRules.cs:117-136` |
| Trả thưởng | Phần đã khớp `m` trả `2m − phế` | `Games.TaiXiu/RoundRules.cs:149-150` |

### 2.2 Phế — KHÁC: 1% [SUY]

- Client không ghi tỉ lệ phế. Ảnh luật ghi: "Nhà cái có RTP cao nhất thị trường đến 99,5%" [MÃ] `Help/luatCHoiTaiXiu.png`.
- Suy ra phế = 1%:
  - không có luật bộ ba (§2.1), nên mỗi cửa thắng với xác suất đúng 1/2;
  - phần khớp `m` thắng thì nhận `2m − r·m`, thua thì mất `m`;
  - RTP = `(2 − r)/2 = 1 − r/2`. Đặt bằng 99,5% thì `r` = 1%.
- Chủ dự án chốt 2026-12-12 [CHỦ]: "hitclub go88 ghi bao nhiêu thì chọn bấy nhiêu" ⇒ 1%.
- Ảnh này là nguồn [SUY] cho cả game, vì client không có nút nào mở nó:
  - nút trợ giúp chỉ gọi FAQ từ xa (`T095/TXController.ts:511-517`);
  - không có lời gọi `showPopupHelpImage(GAME.TAIXIU…)` nào [ĐO: grep `scripts/`, 0 kết quả].
- **Không phải sửa mã.** Phế là cấu hình, không phải hằng số trong luật:
  - `Platform.GameHost/Games/TaiXiu/TaiXiuOptions.cs:18`: khoá `TaiXiu:RakeBasisPoints`, mặc định 200 (`:26`);
  - `:51` dựng `RoundParameters` từ khoá đó;
  - mỗi ván chép phế vào cột `game.round.rake_bp` (V006).
  Stack của cổng đặt `TaiXiu:RakeBasisPoints=100` trong cấu hình của nó. Nghiệp vụ không rẽ nhánh theo tên cổng (`CLAUDE.md` §9).

### 2.3 Hũ — client có luật tự nổ; chủ chọn không dùng (2026-12-12)

- Luật của client [MÃ] `Help/luatCHoiTaiXiu.png`:
  - "một phần lớn tiền phế sẽ cộng vào Hũ";
  - hũ chỉ nổ khi ra 1:1:1 và tổng số lần cược của cửa Xỉu chia hết cho 2, hoặc ra 6:6:6 và tổng số lần cược của cửa Tài
    chia hết cho 2;
  - tiền hũ chia theo tỉ lệ: `Tiền cược × Tiền hũ / Tổng tiền đặt`.
- Lịch sử hũ có tỉ lệ nổ bên Tài / bên Xỉu (`pBig`, `pSl`): `T097/PopupTaiXIuLSHu.ts`, `T097/ItemLSHuTaiXIu.ts`.
- **Chủ dự án chọn KHÔNG dùng luật tự nổ này** (2026-12-12) [CHỦ]: "Hũ ảo, admin nổ". Hũ đi theo khung chung
  [`THIET-KE-HU.md`](../THIET-KE-HU.md), Mô hình A bản 2:
  - hũ ảo, ngoài sổ cái;
  - không bao giờ tự nổ, chỉ nổ khi admin ra lệnh;
  - khi nổ, chia theo tiền cược cho mọi người cược cửa nổ (cả khách ảo lẫn người chơi thật).
- Các ô dây của hũ (`tJpV`, `iJp`, `jpV`, khung `1013`): [`go88/HOP-DONG-TAI-XIU.md`](go88/HOP-DONG-TAI-XIU.md). Đó là việc
  của làn Phương ngữ.

## 3. Tài Xỉu MD5 (gid 101) — KHÁC: bản mới

### 3.1 Client

| Điều | Client [MÃ] |
|---|---|
| Lệnh | 2000–2010: `T642/MessageCardGameHandler.ts:57-69` |
| Cam kết trước ván | `START_BETTING` (2005) mang `md5`: `T105/TaiXiuMd5Controller.ts:766-779`. Khi vào bàn (`SUBSCRIBE`), client đọc `rs` hoặc `md5`: `:750` |
| Mở sau ván | `END_GAME` (2006) mang `rs`, `wm`, `d1`..`d3`, `gBB`, `tUB`/`tUS`, `tJpV`, `iJp`, `jpV`: `:780-804` |
| Đọc lại xúc xắc từ `rs` | Mẫu `^(.+?){(\d+-\d+-\d+)}(.+)$`: `:1048-1050`. Nút sao chép lấy `rs` (hoặc `md5` khi ván chưa mở): `:1754-1758` |
| Thuật toán băm | Server chọn: `ets === "SHA256"` thì SHA-256 (`:742`, `:861`); thiếu `ets` thì MD5 |
| Cửa thắng | Tài khi tổng > 10, không có luật bộ ba: `:946`, `:1322` |
| Cân cửa | **Không có.** Hàm xử lý hoàn tiền `updateResultMoney` (`:1540`) không được gọi ở đâu [ĐO: grep, 0 lời gọi] |
| Cổng cược | Chặn khi `gold < 1000` (`:650`). **Không có mức tối đa**: cược tất tay gửi cờ `a` (`:589-630`) |
| Khung cược | `{cmd, b, sid, aid: 1, eid, sqe, a}`: `T104/TaiXiuMD5RequestHandle.ts:20-30`. `eid` 1 = Tài, 2 = Xỉu (`TaiXiuMd5Controller.ts:614-617`); `sqe` là chế độ nặn, chỉ hiển thị |
| Chọn cửa | Hai nút chỉ đổi cửa đang chọn (`:361-392`); client không chặn cược cửa kia sau khi đã cược một cửa |
| Ảnh luật | Không có ảnh tại chỗ: nút trợ giúp chỉ gọi FAQ từ xa `"taiXiuMD5"` / `"taiXiuSHA256"` (`:539-556`). Không client nào có `Help/PopupHelpTaiXiuMD5` mà `T641/CommonPrefabsManager.ts:685-686` trỏ tới [ĐO] |

### 3.2 Luật chốt và luật thuần đã viết

- **Trả thưởng** [CHỦ 2026-12-12]: "Không cân cửa, 1,98×".
  - Mỗi cược thắng nhận `⌊tiền cược × 19.800 / 10.000⌋`; cược thua nhận 0.
  - Phần lẻ do làm tròn xuống ở lại với nhà cái.
  - Mã: `Games.TaiXiu/Md5/Md5Settlement.cs:50-53` (`WinReturnBasisPoints`, `ReturnOf`), `:56` (`Resolve`).
  - RTP = 99% trên mỗi cửa, đúng tuyệt đối (liệt kê 216 bộ xúc xắc: 108 bộ thắng × 1,98).
- **Cam kết ràng buộc kết quả.** Theo tiền lệ Sicbo: V554 không ràng buộc đã bị lùi lại (`docs/NHAT-KY.md` 2026-12-08,
  2026-12-10; `Games.Sicbo/RoundDraw.cs:10`).
  - Chuỗi kết quả: `rs = "#<sid>{d1-d2-d3}<key>"`.
    - `key` gồm 32 ký tự lấy từ bảng `0-9A-Za-z`, không có `{` `}`, rút bằng RNG mật mã.
    - Tiền tố `#<sid>` là lựa chọn của ta: mẫu của client nhận mọi tiền tố khác rỗng [SUY].
  - `md5 = MD5(rs)`, chữ hex thường. Mã: `Games.TaiXiu/Md5/Md5Commitment.cs:41` (`ResultString`), `:73` (`Md5Of`).
  - **Kết quả nằm trong chuỗi được băm**, nên `md5` công bố trước ván chỉ mở được bằng đúng bộ xúc xắc đã rút:
    - test: 216 bộ xúc xắc cho 216 mã MD5 khác nhau;
    - test: kết quả bị đổi (`ResultStringFor`, `Md5RoundDraw.cs:40`) không khớp `md5` đã công bố.
  - Bộ xúc xắc và khoá rút cùng lúc lúc mở ván: `Md5RoundDraw.cs:43`.
  - Server đọc lại xúc xắc bằng chính mẫu của client: `Md5Commitment.cs:83-100`.
- **Can thiệp kết quả** (auto thua, set kết quả qua trang quản trị) vẫn làm được: phải chọn kết quả **trước** khi công bố `md5`,
  tức lúc rút ván, không phải lúc đóng cược. Nối dây phải giữ thứ tự này. Đổi kết quả sau khi đã công bố là tự lộ (test trên).
- Không gửi `ets` ⇒ client băm bằng MD5.

### 3.3 Kiểm chứng

- 19 test mới:
  - `Md5CommitmentTests`: 12 test. Có hai véc-tơ MD5 tính bằng Python; `rs` mẫu được kiểm bằng chính mẫu regex của client chạy
    trên Node.
  - `Md5SettlementTests`: 7 test. Có test liệt kê 216 bộ xúc xắc, và một mô phỏng 100.000 ván với hạt giống cố định, sai lệch
    cho phép 5 SE.
- Bộ `Games.TaiXiu.Tests`: 300/300 xanh.
- Đột biến thử (khôi phục bằng ghi lại tệp, build `--no-incremental`):
  - `ResultString` dùng "1-1-1" cố định thay xúc xắc: 5/19 đỏ;
  - 19.800 → 20.000: 5/19 đỏ, trong đó có test RTP liệt kê. Mô phỏng vẫn xanh, đúng như dự kiến: 1,00 nằm trong 5 SE của
    100.000 ván, nên mô phỏng chỉ là phép kiểm thứ hai.

## 4. Mini Poker (gid 199) — KHỚP

| | Client [MÃ] `Help/luatCHoiMiniPoker.png` (cột 100 / 1.000 / 10.000) | Ta: `Games.Slots/MiniPoker/MiniPokerMachine.cs:17-24` (phần vạn) |
|---|---|---|
| Đôi J trở lên | 250 / 2.500 / 25.000 | 25.000 |
| Thú | 500 / 5.000 / 50.000 | 50.000 |
| Xám Cô | 800 / 8.000 / 80.000 | 80.000 |
| Sảnh | 1.300 / 13.000 / 130.000 | 130.000 |
| Thùng | × 20 mức cược | 200.000 |
| Cù Lũ | × 50 | 500.000 |
| Tứ Quý | × 150 | 1.500.000 |
| Thùng Phá Sảnh | × 1000 | 10.000.000 |
| Thùng Phá Sảnh J | Nổ Hũ (ví dụ trong ảnh: 10-J-Q-K-A ♠) | Thùng phá sảnh có lá J: `Games.Slots/MiniPoker/HandRank.cs:75-78` (THIET-KE-MINI-SLOT Q3). Ví dụ của ảnh khớp |
| Mức cược | Lấy từ `Js[].b` của server (`T093/MinipokerController.ts:149`) | `MiniPokerMachine.cs:46`: 100 / 1.000 / 10.000 |

## 5. Kim Cương (gid 202) — KHÁC: máy khác

### 5.1 So hai máy

| | Sunwin: `Games.Slots/KimCuong/KimCuongMachine.cs` | Hitclub/Go88 [MÃ] `Help/luatCHoiKimCuong.png` |
|---|---|---|
| Biểu tượng (mã) | 0 Wild, 1 Lam, 2 Đỏ (không trả), 3 Cam, 4 Lục, 5 Tím | 0 Wild, 1 Xu vàng, 2 Lam, 3 Lục, 4 Tím, 5 Đỏ [ĐO: khung `icDiamond0..5`, `icDiamondWild` của `kimcuong.plist`]. Client đổi mã 0 thành 6 = "Wild" để vẽ (`T089/KimCuongController.ts:248-252`) |
| Bộ ba | Lam 85, Cam 20, Lục 7, Tím 3 (`:28-37`) | Wild×3 nổ hũ, Xu 85, Lam 40, Lục 20, Tím 8, Đỏ 3 |
| Cặp | Lục 0,8, Tím 0,4; **chỉ hai ô đầu từ trái** (`:109-117`) | Tím 0,8, Đỏ 0,4; **hai ô bất kỳ của dòng** [SUY], Wild được tính cho cả hai cặp (mục 5.2) |
| Wild | Thay mọi biểu tượng; dòng lấy mức tốt nhất | Thay mọi biểu tượng: "Xu–Wild–Xu = Xu–Wild–Wild = Xu–Xu–Xu = ×85". Có bộ ba thì chỉ trả bộ ba |
| 20 đường | `KimCuong_SlotMachineCmp.ts:162` | Cùng 20 đường, cùng thứ tự (mục 5.3) |
| Chọn đường | Người chơi chọn | Người chơi chọn 0..19 (`T089/KimCuongController.ts:97-99`, `:444`), gửi nguyên danh sách (`T075/SlotRequestHandle.ts:57-66`) |
| Mức cược | 100 / 1.000 / 10.000 | `betArray = [100, 1e3, 1e4]` (`T089/KimCuongController.ts:53`) |
| Trọng số cuộn | Wild 1, Lam 1, Đỏ 4, Cam 8, Lục 40, Tím 50; RTP 92,04% (chủ duyệt; THIET-KE-MINI-SLOT §3) | Đề xuất (mục 5.4), chờ chủ duyệt |

### 5.2 Cách đếm cặp [SUY]

- Ảnh ghi: "Lưu ý: Trường hợp xuất hiện tổ hợp Kim Cương sau (Vị trí có thể thay đổi): Tím–Wild–Đỏ = Đỏ Đỏ + Tím Tím =
  x0.4 + x0.8 = x1.2".
- {Tím, Wild, Đỏ} có sáu thứ tự. Chỉ cách đếm "hai ô bất kỳ của dòng" mới cho ×1,2 ở cả sáu:

  | Thứ tự | Đếm hai ô bất kỳ | Đếm cặp kề nhau (hai chiều) |
  |---|---|---|
  | Tím–Wild–Đỏ, Đỏ–Wild–Tím | 1,2 | 1,2 |
  | Wild–Tím–Đỏ, Tím–Đỏ–Wild | 1,2 | 0,8 / 0,4 |
  | Wild–Đỏ–Tím, Đỏ–Tím–Wild | 1,2 | 0,4 / 0,8 |

- Luật đã viết:
  1. Ba ô đọc được thành cùng một biểu tượng (Wild thay được) thì trả bộ ba cao nhất, và chỉ bộ ba đó.
  2. Nếu không có bộ ba, cộng mọi cặp Tím / Đỏ có ít nhất hai ô (tính cả Wild) ở bất kỳ vị trí nào trên dòng.
- Chưa có mẫu ván thật để đối chiếu. Câu hỏi cho chủ: §8. Nếu chủ trả lời khác thì đổi luật, và tên bản đổi theo.
- Mã: `Games.Slots/KimCuongAnyTwo/KimCuongAnyTwoMachine.cs:25-38` (bảng), `:119-135` (đọc một dòng).

### 5.3 Đường

- Hitclub và Go88 liệt kê 20 đường, hàng đếm từ TRÊN: `T089/LineBgControllerKimCuong.ts:8`.
- Client đặt biểu tượng đầu của mỗi cuộn ở DƯỚI cùng và đánh số hàng đó là 2 cho các đường: `T073/ColumnController.ts:93-100`.
- `sbs[i]` vào cuộn `i % 3`: `T075/RollerController.ts:259-270`.
- Vậy hàng `r` của client là hàng `2 − r` theo `symbols[row * 3 + reel]`. Đổi xong thì trùng đúng 20 đường của máy Sunwin, cùng
  thứ tự [ĐO: test `Its_lines_are_the_clients_lines_with_rows_counted_from_the_bottom`].
- Bảng đường chuyển về tầng họ để hai bản dùng chung: `Games.Slots/KimCuongLines.cs`.

### 5.4 Trọng số đề xuất — chờ chủ duyệt

- Một bảng cho cả ba cuộn: Wild 1, Xu 1, Lam 8, Lục 18, Tím 21, Đỏ 51 (tổng 100).
- RTP không tính hũ = **91,99824%**, đúng tuyệt đối: liệt kê 10⁶ cách đọc một dòng qua `Evaluate` thật.
- Wild×3 (nổ hũ) tính riêng: 1 lần trên 10⁶ dòng.
- Mô phỏng 1.000.000 lượt quay 20 dòng, hạt giống cố định: nằm trong 5 SE.
- Cách chọn: dò lưới các bộ tổng 100 có độ hiếm tăng dần theo mức trả, lấy bộ gần 92% nhất (cùng đích với máy Sunwin).

### 5.5 Kiểm chứng

- 39 test mới: `KimCuongAnyTwoMachineTests` (37, tính cả từng dòng `InlineData`) và `KimCuongAnyTwoRtpTests` (2).
- Bộ `Games.Slots.Tests`: 549/549 xanh. Bộ `Platform.Architecture.Tests`: 85/85 xanh.
- Đột biến thử:
  - **chỉ tính cặp kề nhau**: 11/39 đỏ, gồm 4/6 hoán vị Tím–Wild–Đỏ (đúng hai thứ tự kề vẫn xanh), 4 ca cặp tách rời, RTP liệt
    kê và mô phỏng;
  - **Lam ×3 từ 40 lên 50**: 3/39 đỏ (dòng bảng trả, RTP liệt kê, mô phỏng).
  - Khôi phục bằng ghi lại tệp (`cmp` khớp), build `--no-incremental`, chạy lại trọn bộ: xanh.

## 6. Trên Dưới (gid 206) — KHỚP

| | Client [MÃ] | Ta |
|---|---|---|
| Mức cược | 1K / 10K / 50K / 100K / 500K (`Help/luatCHoiTrenDuoi.png`) | `Games.TrenDuoi/SessionRules.cs:38` |
| Thời gian một lượt | 2 phút, hết giờ hệ thống chọn ngẫu nhiên (ảnh; `T088/CaoThapGame.ts:24`: `P = 120`) | 120 s: `Platform.Infrastructure/Games/TrenDuoi/TrenDuoiRecords.cs:26`; chọn ngẫu nhiên: `SessionRules.cs:93` |
| Lá bài | `floor(t/4)+1`, 1 đọc là Át (14): `CaoThapGame.ts:415-418` | `Games.TrenDuoi/Card.cs` |
| Khoá nút | Át không chọn Trên, 2 không chọn Dưới: `CaoThapGame.ts:444-445` | Hệ số dưới 1 ở `n = 12`: lượt không thể thua thì không có gì để trả (`Paytable.cs:14-17`) |
| Nổ hũ | "thắng liên tiếp trong cùng một phiên và sở hữu bất kỳ 3 trong 4 con Át … nhận 100% quỹ thưởng" (ảnh). Ba đèn Át `mVecAAA` (`CaoThapGame.ts:418`) | `SessionRules.cs:41`, `:74-75` (một lần mỗi phiên) |
| Hệ số trả | Client không ghi: số tiền của Trên / Dưới do server gửi (`CaoThapGame.ts:518`) | `9795 × 12 / n` phần vạn (`Paytable.cs:14-28`); giữ bảng Sunwin |

## 7. Việc nối dây (ngoài làn này)

Ghi để lead cổng chia việc. Làn này không đụng GameHost, Api, sổ cái, migration hay mã định danh chuẩn.

- **Tài Xỉu 100**:
  - stack cổng đặt `TaiXiu:RakeBasisPoints=100` (§2.2);
  - hũ theo khung THIET-KE-HU Mô hình A bản 2 (§2.3).
- **Tài Xỉu MD5 101**:
  - **Không cân cửa, nên nhà cái gánh phần chênh của mỗi ván.**
    - Tiền thắng phải trả từ một tài khoản nhà cái có thật trong cùng sổ, với loại tài khoản khai báo tường minh (`CLAUDE.md`
      §3, quy tắc 5).
    - Trần lỗ là ràng buộc số dư của tài khoản đó, không phải bộ đếm trong tiến trình.
    - Client không có mức cược tối đa (§3.1, `TaiXiuMd5Controller.ts:589-650`). Cổng cược của server phải tự đặt trần hoặc dựa
      vào ràng buộc số dư của quỹ. Cần lead quyết.
  - **Mã chuẩn do lead cấp**: gid chuẩn, `AccountKind` / `RefKind` cho ký quỹ ván và quỹ nhà cái. Làn này chỉ đề xuất: một ký
    quỹ ván riêng cho MD5 và một tài khoản quỹ nhà cái.
  - **Rút ván**: `Md5RoundDraw.Draw` gọi lúc mở ván. `md5` gửi ở 2005; `rs` gửi ở 2006 sau khi đóng cược. Set kết quả / auto thua
    phải chọn xúc xắc trước khi công bố `md5` (§3.2).
  - **Không gửi `ets`** (client băm MD5).
  - Hũ: các ô `tJpV`, `iJp`, `jpV` có ở 2006 (§3.1). Luật hũ của MD5 chưa có nguồn: xem §8.
- **Kim Cương 202**:
  - gid 202 của client trùng gid chuẩn 202 của máy Sunwin. Phương ngữ phải ánh xạ 202 của client sang gid chuẩn của bản
    `KimCuongAnyTwo`, rồi đăng ký máy (`new KimCuongAnyTwoMachine(gid)`) trong `SlotMachines.All` (`Games.Slots/SlotMachine.cs`);
  - chữ "Loại" (`Describe`) và thứ tự ô của chi tiết lịch sử (`HistorySymbols`) đang lấy như Sunwin. Làn Phương ngữ kiểm trên
    popup lịch sử của client đời B.
- **Tiến Lên (mọi bản)** [MÃ]:
  - Ván mang luật của nó từ đầu tới kết quả (`RoundState.Rules`, `RoundOutcome.Rules`), và `CardCountSettlement.Settle` tính
    theo bảng giá đó. Lớp nối dây chỉ chọn `TienLenRules` lúc mở ván (`Round.Start`) và lúc chơi lại biên bản
    (`RoundTranscript.Replay`). Mức giữ lúc chia lấy từ cùng bảng giá (`CardCountPrices.MaximumLoss`).
  - **Nợ — phải xử TRƯỚC khi một bàn bản khác (`HeavyBombs`, `StakeMultiples`) lên dây** (lead cổng dặn 2026-12-12). Host Sunwin
    đang gắn cứng `LightBombsRules` ở các chỗ:
    - `Platform.GameHost/Games/TienLen/TienLenGame.cs`: phế, mức giữ (`HoldFor` = `LightBombsRules.Prices.MaximumLoss`), danh sách
      ăn trắng;
    - `TienLenRound.cs`: `Round.Start`, và qua đó giá của quyết toán;
    - `Platform.Admin/CardReplays.cs`: `Replay`.
    Hôm nay đúng, vì chỉ có bàn Sunwin.
  - **Khi nối dây**: mức giữ (`HoldFor`) và quyết toán lấy CÙNG MỘT `TienLenRules` của bàn, chọn một lần theo gid chuẩn. Không để
    hai chỗ gắn cứng riêng. Host gọi `Settle(outcome, stake, rake, heldPerSeat)` với đúng số đã giữ: giữ theo bản này mà ván chạy
    bản kia thì bị từ chối ở MỌI ván, trước khi tiền đi (`CardCountSettlement.cs:266-275`, test
    `A_settlement_refuses_a_hold_worked_out_from_another_variants_numbers`).
  - **Số dư tối thiểu người chơi thấy khi vào bàn** đi theo mức giữ của bản: Đếm Lá 112 × cược (Sunwin 100 × cược). Ghi vào kế
    hoạch nối dây; không cần hỏi chủ.
  - **Não bot tính giá như LightBombs ở mọi bàn**: `ExpertBrain` (`PlayedOutRules`) và `SightSearch` (`Prices`). Lý do:
    `SeatMemory` chưa mang luật của bàn. Trước khi bật bot ở bàn bản khác, phải đưa `TienLenRules` của bàn vào não bot.
- **Tiến Lên Đếm Lá 1** (hợp đồng khung của làn Phương ngữ):
  - **`rfu` không bao giờ gửi.** Client có khung hoàn tiền `rfu {uid, m, mX}` ở lượt đánh (`TLDLController.ts:597-602`) và ở cuối
    ván (`:932-937`); Miền Nam cũng có (`TLMNRemakeController.ts:610-613`, `:1066-1069`). Theo luật đã chốt không có hoàn tiền
    (§10.2), nên server không phát khung này.
  - Mỗi lần chặt, khung lượt đánh mang `fP.mX` trên ghế chặt và `fP.lm` trên ghế bị chặt (`TLDLController.ts:586-597`). Số tiền
    = `CardCountSettlement.TransferInCards(rules, chops, i)` × cược. Khi chặt nối, ghế bị chặt chuyển mọi thứ chuỗi đã lấy, nên số
    hiện có thể lớn hơn mức giữ (ván 12 tứ quý: lần cuối 160 lá). Tiền thật chỉ đi ở quyết toán cuối ván; số ròng bằng nhau
    (test tính chất §10.4).
  - Lần chặt kết thúc ván không có khung lượt đánh riêng: chỉ hiện trong số ròng của khung cuối ván (như Sunwin, `Round.cs`,
    `MoveResult.Chop`).
- **FAQ từ xa**: nút trợ giúp của TX 100 và MD5 chỉ mở FAQ từ xa (`"taixiuBalance"`, `"taiXiuMD5"`, `"taiXiuSHA256"`,
  `"taiXiuMD5GuideCheck"`). Hồ sơ cấu hình không có mục `popupFAQRemoteConfig` tương ứng thì client báo "Không thể kết nối đến
  máy chủ. Xin Thử lại!" (`T641/CommonPrefabsManager.ts:1973-2008`). Cần nội dung FAQ, hoặc trỏ về ảnh tại chỗ.

## 8. Câu hỏi cho chủ dự án

| # | Game | Câu hỏi | Bằng chứng | Mặc định đang dùng |
|---|---|---|---|---|
| A1 | Kim Cương 202 | Cặp Tím / Đỏ tính ở **hai ô bất kỳ** của dòng (vd. Tím–Xu–Tím = ×0,8), hay chỉ hai ô **kề nhau**? | §5.2: "Vị trí có thể thay đổi" | Hai ô bất kỳ |
| A2 | Kim Cương 202 | Duyệt trọng số cuộn: Wild 1, Xu 1, Lam 8, Lục 18, Tím 21, Đỏ 51 (RTP 91,99824%, nổ 1/10⁶ dòng)? | §5.4 | Đề xuất, chưa dùng |
| A3 | Tài Xỉu MD5 101 | Một người được cược **cả hai cửa** trong một ván không? Client không chặn; họ Tài Xỉu của ta thì chặn (`Games.TaiXiu/BetAdmission.cs:85`) | §3.1 | Luật thuần nhận cả hai; cổng cược quyết lúc nối dây |
| A4 | Tài Xỉu MD5 101 | MD5 có hũ không? Nếu có, theo khung hũ ảo admin nổ như TX 100? | 2006 có `tJpV`, `iJp`, `jpV`; luật chỉ ở FAQ từ xa | Theo TX 100 [SUY] |

Đã trả lời (chi tiết ở mục của từng game):

| Game | Câu hỏi | Trả lời [CHỦ] | Mục |
|---|---|---|---|
| Tài Xỉu 100 | Hũ tự nổ của client hay hũ ảo? | "Hũ ảo, admin nổ" (2026-12-12) | §2.3 |
| Tài Xỉu 100 | Phế | "hitclub go88 ghi bao nhiêu thì chọn bấy nhiêu" (2026-12-12) ⇒ 1% | §2.2 |
| Tài Xỉu MD5 101 | Cân cửa, tỉ lệ thắng | "Không cân cửa, 1,98×" (2026-12-12) | §3.2 |
| Kim Cương 202 | Luật nào | "Cứ theo luật hitclub mà làm" (2026-12-12) | §5 |
| Tiến Lên Đếm Lá 1 | Giá chặt | "Bằng giá thối" (2026-12-12) | §10.2 |
| Tiến Lên Đếm Lá 1 | Ăn trắng có 3♠ ở ván nào | "Mọi ván" (2026-12-12) | §10.2 |
| Tiến Lên Đếm Lá 1 | Đồng hoa, Sảnh rồng đồng hoa | "Cùng màu, như Sunwin" (2026-12-12) | §10.2 |
| Tiến Lên Đếm Lá 1 | Cóng gặp đút mù 3♠ | "52 lá + thối, như Sunwin" (2026-12-12) | §10.2 |
| Tiến Lên Đếm Lá 1 | Chặt chồng | "Đổi 'A không hoàn'": mỗi ghế trả lá của nó cho người chặt cuối, không hoàn (2026-12-12) | §10.2 |

## 9. Các game chưa so

Các game nhóm A còn lại, so theo từng đợt đã được lead duyệt:

- **Đợt 2**, game bài: Tiến Lên Miền Nam 11 (`tlmnremake`), Tiến Lên Đếm Lá 1 (`tldl`), Sâm 2, Mậu Binh 4, Liêng 5, Poker 6,
  Xì Tố 7, Phỏm 8. Đợt này sửa luôn dòng Tiến Lên ở bảng §2.3 của kế hoạch.
  - Đang làm: Tiến Lên.
    - Bước 1 xong 2026-12-12: tách luật Sunwin khỏi tầng họ thành bản `LightBombs`, không đổi hành vi.
    - Bước 2 xong 2026-12-13: `HeavyBombs` (gid 1), §10.
    - Bước 3 là `StakeMultiples` (gid 11, Miền Nam): tiền theo hạng, bội số cược. Bảng luật chủ đã duyệt 2026-12-12; ghi vào
      tài liệu này cùng mã của bước 3.
- **Đợt 3**, game nhà cái: Bầu Cua 14, Bầu Cua Bonus 97, Xóc Đĩa 9, Sicbo 12. Sicbo 12 phải kiểm trên CẢ HAI client, ghi "chờ
  chủ quyết".
- **Đợt 4**: Thần Tài 204, Aviator 221, Lô Đề 1005, Keno 129873, Xì Dách 7994, Blackjack 10. Blackjack 10 phải kiểm trên cả
  hai client, ghi "chờ chủ quyết".

## 10. Tiến Lên Đếm Lá (gid 1) — KHÁC: bản `HeavyBombs`

Client: bundle `tldl` (`subgames/tldl/scripts/T736/`), ảnh luật `Help/luatCHoiTldl.png`. Bản Sunwin là `LightBombs`
(`Games.TienLen/LightBombs/LightBombsRules.cs`, tách ở bước 1). Đếm lá, chặt, kết thúc ván là thuật toán chung của họ
(`CardCountSettlement`); mỗi bản chỉ khác bảng số và vài lựa chọn luật (`TienLenRules`).

### 10.1 So với Sunwin

| Điều | Hitclub/Go88 [MÃ] `Help/luatCHoiTldl.png` (trừ chỗ ghi khác) | Sunwin (`LightBombs`) | Kết luận |
|---|---|---|---|
| Số người, số lá | 2–4 người, 13 lá | `Deal.cs:33-38` | KHỚP |
| Thứ tự lá, chất | 3 < 4 < … < A < 2; cơ > rô > chuồn > bích | `Card.cs` | KHỚP |
| Bảng chặt | Ba đôi thông chặt một cây 2 hoặc ba đôi thông nhỏ hơn. Tứ quý chặt 1 cây 2, đôi 2, ba đôi thông, tứ quý nhỏ hơn. Bốn đôi thông chặt một cây 2, đôi 2, ba đôi thông, tứ quý, bốn đôi thông nhỏ hơn | `Combination.cs:152` (`IsChopOf`) | KHỚP |
| Tiền mỗi lá | "Mỗi lá bài là 1 lần tiền cược" | như vậy | KHỚP |
| Heo đỏ / heo đen | 6 / 3 | 6 / 3 (`LightBombsRules.cs:33`, `:36`) | KHỚP |
| Ba đôi thông / tứ quý / bốn đôi thông | **14 / 14 / 18** | 6 / 10 / 10 (`:39-45`) | **KHÁC** |
| Cóng | "Phạt 26 lá + tính thối" | 26 thay cho 13 lá, cộng thối | KHỚP |
| Đút mù 3♠ | "Mỗi lá còn lại x2 + tính thối". Client nhận đút mù khi lá cuối là một lá mã 8: `TLDLController.ts:932` | Đếm lá lần nữa, thối không nhân (`CardCountSettlement`) | KHỚP |
| Cóng gặp đút mù | Ảnh không ghi | 26 + 26 + thối | KHỚP theo [CHỦ] (§10.2) |
| Tới trắng (ăn trắng) | "Mỗi người còn lại sẽ bị phạt 26 lá" | 26, không gì khác | KHỚP |
| Các loại ăn trắng | **11 loại, một danh sách cho mọi ván**: "Sảnh rồng đồng hoa > Sảnh rồng > Đồng hoa > 6 đôi thông > 5 đôi thông > 4 đôi thông có 3 bích > 3 đôi thông có 3 bích > 6 đôi > 2 tứ quý > tứ quý heo > tứ quý 3". Mã `whR` 1–11: `TLDLConstant.ts:89-114` | Hai danh sách: ván đầu bàn (tứ quý 3, ba đôi thông có 3♠), các ván khác (6 loại) (`LightBombsRules.cs:86-103`) | **KHÁC** |
| Đồng hoa | Ảnh không nói theo chất hay theo màu | Theo màu (13 lá đỏ hoặc 13 lá đen) | KHỚP theo [CHỦ] (§10.2) |
| Giá chặt | Ảnh không ghi. Client chỉ hiện số server gửi: `fP.mX` trên ghế chặt, `fP.lm` trên ghế bị chặt (`TLDLController.ts:586-597`) | Bằng giá thối của đúng những lá bị chặt | KHỚP theo [CHỦ] (§10.2) |
| Chặt chồng | Ảnh không ghi. Client có khung hoàn tiền `rfu {uid, m, mX}` (`TLDLController.ts:597-602`, `:932-937`); `refundMoney` chỉ hiện số (`:861-863`) | Mỗi lần chặt trả cho người chặt lần đó | **KHÁC** theo [CHỦ] (§10.2) |
| Phế | Client không ghi | 2% | 2% [SUY] |

Phế 2% [SUY]: hệ cũ đo 2% trên 5 mốc ở bàn Tiến Lên Miền Nam của Go88 (`_ke-thua/CardGame-rules/TienLen/Rules/TienLenQuyetToan.cs:30-39`,
`:58`). Đếm Lá chưa có số đo; lấy cùng tỉ lệ. Chủ đã dặn "hitclub go88 ghi bao nhiêu thì chọn bấy nhiêu" (đợt 1). Phế là
hằng `DefaultRakeBasisPoints` của bản, như Sunwin.

### 10.2 Câu trả lời của chủ dự án [CHỦ]

| Ngày | Câu hỏi | Trả lời |
|---|---|---|
| 2026-12-12 | Giá chặt ở Đếm Lá | "Bằng giá thối" |
| 2026-12-12 | Ăn trắng có 3♠ (ba / bốn đôi thông có 3♠) tính ở ván nào | "Mọi ván" |
| 2026-12-12 | Cóng và thối khi gặp nhau | Giao agent quyết theo luật dân gian; agent đề xuất như Sunwin, chủ duyệt ở câu dưới |
| 2026-12-12 | Đồng hoa và Sảnh rồng đồng hoa | "Cùng màu, như Sunwin" |
| 2026-12-12 | Cóng gặp đút mù 3♠ | "52 lá + thối, như Sunwin" |
| 2026-12-12 | Chặt chồng | Vòng đầu: "Dồn cho người chặt cuối". Vòng sau chủ giao agent chọn. Agent trình đánh đổi: nếu người bị chặt phải trả cả chuỗi ("gánh hết") thì một ghế nợ được tới 167 lá (§10.4 ván 12 tứ quý), vượt mọi mức giữ hợp lý. Chủ chốt **"Đổi 'A không hoàn'"** |

Luật chặt chồng đã chốt ("A không hoàn"): A đánh heo, B chặt, C chặt B.
- A mất giá con heo; B mất giá hàng của B; C thu cả hai.
- Mỗi ghế chỉ trả giá những lá CỦA CHÍNH NÓ bị chặt, cho người chặt cuối của chuỗi. Không ai trả thay lá của ghế khác.
- Không có hoàn tiền: server không bao giờ gửi `rfu`.

Ví dụ, bàn 1.000: A đánh 2♥, B chặt bằng ba đôi thông, C chặt B bằng tứ quý.

| | Đếm Lá (`HeavyBombs`) | Sunwin (`LightBombs`, giá Sunwin) |
|---|---|---|
| Lần chặt 1 (B chặt A) | A → B 6.000 | A → B 6.000 |
| Lần chặt 2 (C chặt B) | B → C 20.000 (6 + 14 lá) | B → C 6.000 |
| Ròng | A −6.000 · B −14.000 · C +20.000 | A −6.000 · B 0 · C +6.000 |

### 10.3 Luật thuần đã viết [MÃ]

- **Bản**: `Games.TienLen/HeavyBombs/HeavyBombsRules.cs`.
  - Giá: `:24-42`. Phế: `:48`. Mức giữ: `:59-62`.
  - `Rules`, gồm 11 loại ăn trắng theo thứ tự của ảnh và chặt chồng trả người chặt cuối: `:85-100`.
- **Ba loại ăn trắng mới** ở tầng họ, mã đúng `whR` của client (`InstantWin.cs`):
  - `TwoFoursOfAKind` = 3 (`:18`, luật `:75`): hai tứ quý bất kỳ, tứ quý heo cũng tính;
  - `FourPairStraightWithThreeOfSpades` = 6 (`:27`, `:79-80`): đôi 3, 4, 5, 6 và có 3♠;
  - `SameColorDragonStraight` = 11 (`:45`, `:85`): sảnh rồng 13 lá cùng màu.
- **Chặt chồng** ở tầng họ:
  - lựa chọn của bản: `ChainedChopPayee` (`TienLenRules.cs:10-23`). `LightBombs` dùng `EachChopper` (không đổi hành vi
    Sunwin), `HeavyBombs` dùng `LastChopper`;
  - ván tự ghi mỗi lần chặt có phải chặt một lần chặt không: `Chop.ChopsAChop` (`Round.cs:70`), theo `RoundState.OnTableIsAChop`
    (`:162`, gán ở `:460`). Một lượt có tối đa một chuỗi, vì hàng đè hàng luôn là chặt;
  - quyết toán: người nhận mỗi lần chặt là người chặt cuối của chuỗi: `CardCountSettlement.cs:328` (`PayeesOf`). Phần nợ không đổi,
    mỗi ghế chỉ nợ lá của nó;
  - kết quả ván nói "chặt một lần chặt" thì phải đúng: ghế bị chặt là người chặt ngay trước, và hàng bị chặt chặt được thứ bị chặt
    trước đó. Sai là lỗi của bên gọi, không thành nợ: `:408`;
  - số chuyển trên bàn lúc chặt (cho khung 251): `TransferInCards` (`:289`). Ghế bị chặt chuyển cho người chặt mọi thứ chuỗi đã lấy,
    kể cả lá của nó; sau mỗi lần chặt, mỗi ghế đang âm đúng giá lá của nó.
- **Chốt so với số đã giữ**: `Settle(outcome, stake, rake, heldPerSeat)` (`CardCountSettlement.cs:266-275`). Số đã giữ khác
  `MaximumLoss` của luật ván thì từ chối ở MỌI ván, trước khi tiền đi.

### 10.4 Chứng minh mức giữ 112 lá

- Mức giữ lúc chia = `MaximumBillInCards` × cược = **112 × cược**, cho 2, 3 và 4 người.
- 112 = cóng 26 + đút mù 26 + hai heo đỏ 12 + hai heo đen 6 + ba tứ quý 42 (tứ quý heo là một trong ba).
- Bộ duyệt vét cạn của Sunwin được tách thành `CardCountWalk` (chung, nhận luật làm tham số) và chạy lại trên giá nặng:
  `HeavyBombsMaximumLossTests`. Các phần:
  1. Duyệt 12.737.207 kiểu bài (số lá mỗi hạng, màu của heo), hai cách kết thúc ván: không bài nào quá 112, có bài đúng 112 [ĐO].
  2. "Chỉ trả cho lá của mình": theo luật chủ chốt, mỗi ghế chỉ nợ giá những lá của chính nó bị chặt, kể cả trong chuỗi. Nên lập
     luận của Sunwin dùng lại nguyên văn. Trên giá nặng [ĐO]:
     - (A) thối(phần còn lại) + Σ giá bị chặt ≤ thối(cả tay), trên 49.149.194 cặp (kiểu bài, họ thứ bị chặt);
     - (M) bớt một lá không bao giờ làm thối tăng, 90.376.636 phép;
     - thối của một tay tối đa 60 lá. Ghế bị chặt đã đánh bài, còn tối đa 12 lá ⇒ nợ ≤ 2 × 12 + 60 = 84 < 112.
  3. Tối đa thật, tìm bằng vét cạn và đạt bằng ván chơi từ lúc chia (giá nặng, tắt ăn trắng) [ĐO]:
     - ghế thua không bị chặt: 112;
     - ghế bị chặt: **78** (bị chặt một tứ quý 14; còn 9 lá: 9 + 9, bốn heo 18, tứ quý heo 14, một tứ quý 14);
     - người thắng: **60** (bị chặt bốn heo thành tứ quý 32 và hai tứ quý 28). Cùng ván 30 nước của Sunwin; ván này cũng cho thấy
       chặt chồng: cả hai lần người thắng chặt đều bị chặt lại, nên nó không nhận đồng tiền chặt nào.
  4. Với 11 loại ăn trắng, bài đắt nhất còn lại là **86 lá**: cóng + đút 52, một heo đỏ 6, ba đôi thông 14, một tứ quý 14 (năm
     đôi, thiếu một đôi để thành "6 đôi"). Một ván chơi theo luật thật đạt đúng 86 [ĐO]. Mức giữ vẫn 112: không dựa vào danh sách
     ăn trắng.
  5. **Ván 12 tứ quý chặt nối** (4 người, mỗi người ba tứ quý và một heo; giá nặng, tắt ăn trắng vì tay nào cũng là "6 đôi"):
     - ghế 0 đánh 2♦, rồi tứ quý 3 → A chặt nối nhau, tứ quý A của ghế 0 kết thúc ván;
     - nợ: ghế 1 nợ 49 (1 lá, heo đỏ 6, ba tứ quý 42), ghế 2 và 3 nợ 46. Ghế 0 nợ 34 (2♦ và hai tứ quý của nó) cho chính nó;
     - ghế 0 nhận 160 lá tiền chặt và 15 lá cuối ván. Ròng ở bàn 1.000: +140.700 / −49.000 / −46.000 / −46.000, phế 300;
     - nếu "gánh hết", ghế 3 sẽ nợ 167 lá.
  6. **Test tính chất**: 1.600 ván ngẫu nhiên (2, 3, 4 người), nhiều hàng, ghế chặt mỗi khi được. Phép kiểm tự tính lại từ nước đi
     (không dùng mã quyết toán): lần chặt nào chặt một lần chặt, giá theo ảnh, người nhận mỗi chuỗi. Kết quả:
     - tiền bảo toàn tới từng đồng;
     - mỗi ghế chỉ trả lá của mình, nhận đúng các chuỗi nó kết thúc;
     - số chuyển trên bàn cộng lại đúng bằng số ròng;
     - không ai nợ quá 112 (ghế bị chặt: quá 78).
  7. **Trần cược an toàn JavaScript**: cược ≤ ⌊(2⁵³ − 1) / (112 × (số người − 1))⌋. Quá thì `MaximumLoss` và `Settle` đều từ chối.

### 10.5 Kiểm chứng

- Test mới (`backend/tests/Games.TienLen.Tests/`):
  - `HeavyBombsMaximumLossTests`: 15 test, chứng minh §10.4 (bộ duyệt `CardCountWalk.cs`);
  - `HeavyBombsTests`: 13 test, gồm bảng số, thứ tự 11 loại ăn trắng, ba loại mới, ván chặt chồng theo luật thật, ván 12 tứ
    quý, kiểm mắt xích chuỗi, chốt so số đã giữ, chốt giữ ở đúng 112, và test tính chất 1.600 ván;
  - `InstantWinTests`: mã `whR` 3, 6, 11.
- Test cũ của Sunwin giữ nguyên số liệu. Chỉ thêm cờ `ChopsAChop = true` vào các lần chặt đúng là chặt chồng trong kỳ vọng.
  `ChopPropertyTests` kiểm thêm cờ này bằng phép tính riêng.
- `MaximumLossTests` (Sunwin) dùng chung `CardCountWalk`, vẫn ra đúng 100 / 66 / 48 / 87.
- Bộ chạy:
  - `dotnet build Platform.slnx --no-incremental`: 0 cảnh báo;
  - `Games.TienLen.Tests` 438/438;
  - `Platform.GameHost.Tests` namespace TienLen 80/80; TableGameFit + SteerableGames 20/20;
  - `Platform.Architecture.Tests` 85/85;
  - `tools/doc_refs.py` OK.
- Đột biến (mỗi phép: ghi tệp đột biến, build `--no-incremental`, chạy các lớp liên quan; khôi phục bằng ghi tệp MỚI, băm khớp
  bản sao lưu, build lại `--no-incremental`, chạy lại xanh). Đều ĐỎ:

  | # | Đột biến | Đỏ |
  |---|---|---|
  | M1 | Cận 112 → 111 | 12/15 `HeavyBombsMaximumLossTests`. Ván xấu nhất bị chốt giữ chặn: "Seat 1 owes 112 cards … above the maximum loss of 111 cards" |
  | M2 | Bỏ chốt giữ (`OwedInCards > maximum`) | `A_seat_that_owes_more_than_112_cards_cannot_be_built` |
  | M3 | Bỏ chốt so số đã giữ | `A_settlement_refuses_a_hold_worked_out_from_another_variants_numbers` |
  | M4 | Chuỗi trả cho từng người chặt | 6/13 `HeavyBombsTests`, 1/15 `HeavyBombsMaximumLossTests` |
  | M5 | Không bao giờ gán `ChopsAChop` | 5/13 `HeavyBombsTests`, 3/4 `ChopPropertyTests` |
  | M6 | Bỏ kiểm mắt xích chuỗi | `A_chop_said_to_chop_a_chop_must_have_chopped_the_bomb_just_before` |
  | M7 | Một tứ quý đã tính "2 tứ quý" | 2/13 |
  | M8 | 4 đôi thông không cần 3♠ | 1/13 |
  | M9 | Sảnh rồng đồng hoa không cần cùng màu | 1/13 |
  | M10 | Tứ quý 14 → 13 | 8/13 |
  | M11 | Số chuyển trên bàn chỉ là giá lần chặt | 6/13 |
