# So luật nhóm A — cổng Hitclub và Go88

Ngày: 2026-12-12 · Trạng thái: HIỆN HÀNH — so luật từng game nhóm A của client đời B (Hitclub, Go88) với họ game của ta
(`backend/src/Games.*`, `docs/THIET-KE-*.md`): khớp hay khác, việc phải làm, và luật thuần đã viết cho mỗi chỗ khác. Kế hoạch:
[`KE-HOACH-HITCLUB-GO88.md`](KE-HOACH-HITCLUB-GO88.md) §5, Pha 3.

Mục lục: 1 Tóm tắt · 2 Tài Xỉu (100) · 3 Tài Xỉu MD5 (101) · 4 Mini Poker (199) · 5 Kim Cương (202) · 6 Trên Dưới (206) ·
7 Việc nối dây (ngoài làn này) · 8 Câu hỏi cho chủ dự án · 9 Các game chưa so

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
  - Host Sunwin đang gắn cứng `LightBombsRules`: `Platform.GameHost/Games/TienLen/TienLenGame.cs` (phế, mức giữ, danh sách ăn
    trắng), `TienLenRound.cs` (`Round.Start`), `Platform.Admin/CardReplays.cs` (`Replay`). Bàn của bản khác phải chọn luật
    theo gid chuẩn ở đó.
  - **Não bot tính giá như LightBombs ở mọi bàn**: `ExpertBrain` (`PlayedOutRules`) và `SightSearch` (`Prices`). Lý do:
    `SeatMemory` chưa mang luật của bàn. Trước khi bật bot ở bàn bản khác, phải đưa `TienLenRules` của bàn vào não bot.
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

## 9. Các game chưa so

Các game nhóm A còn lại, so theo từng đợt đã được lead duyệt:

- **Đợt 2**, game bài: Tiến Lên Miền Nam 11 (`tlmnremake`), Tiến Lên Đếm Lá 1 (`tldl`), Sâm 2, Mậu Binh 4, Liêng 5, Poker 6,
  Xì Tố 7, Phỏm 8. Đợt này sửa luôn dòng Tiến Lên ở bảng §2.3 của kế hoạch.
  - Đang làm: Tiến Lên.
    - Bước 1 xong 2026-12-12: tách luật Sunwin khỏi tầng họ thành bản `LightBombs`, không đổi hành vi.
    - Bước 2 là `HeavyBombs` (gid 1). Bước 3 là `StakeMultiples` (gid 11). Phần so luật và câu trả lời của chủ ghi ở mục
      riêng cùng bước 2.
- **Đợt 3**, game nhà cái: Bầu Cua 14, Bầu Cua Bonus 97, Xóc Đĩa 9, Sicbo 12. Sicbo 12 phải kiểm trên CẢ HAI client, ghi "chờ
  chủ quyết".
- **Đợt 4**: Thần Tài 204, Aviator 221, Lô Đề 1005, Keno 129873, Xì Dách 7994, Blackjack 10. Blackjack 10 phải kiểm trên cả
  hai client, ghi "chờ chủ quyết".
