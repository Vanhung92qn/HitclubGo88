# So luật nhóm A — cổng Hitclub và Go88

Ngày: 2026-12-13 · Trạng thái: HIỆN HÀNH — so luật từng game nhóm A của client đời B (Hitclub, Go88) với họ game của ta
(`backend/src/Games.*`, `docs/THIET-KE-*.md`): khớp hay khác, việc phải làm, và luật thuần đã viết cho mỗi chỗ khác. Kế hoạch:
[`KE-HOACH-HITCLUB-GO88.md`](KE-HOACH-HITCLUB-GO88.md) §5, Pha 3.

Mục lục: 1 Tóm tắt · 2 Tài Xỉu (100) · 3 Tài Xỉu MD5 (101) · 4 Mini Poker (199) · 5 Kim Cương (202) · 6 Trên Dưới (206) ·
7 Việc nối dây (ngoài làn này) · 8 Câu hỏi cho chủ dự án · 9 Các game chưa so · 10 Tiến Lên Đếm Lá (1) ·
11 Tiến Lên Miền Nam (11) · 12 Sâm Lốc (2) · 13 Mậu Binh (4) · 14 Liêng (5) · 15 Poker (6) · 16 Xì Tố (7) ·
17 Phỏm (8) · 18 Bầu Cua (14) · 19 Bầu Cua Bonus (97) · 20 Xóc Đĩa (9) · 21 Sicbo (12) · 22 Thần Tài (204) ·
23 Aviator (221) · 24 Lô Đề (1005) · 25 Keno (129873) · 26 Xì Dách (7994) · 27 Blackjack (10)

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
| 101 | Tài Xỉu MD5 | **KHÁC** — bản mới: không cân cửa, thắng 1,98×, cam kết MD5 ràng buộc kết quả | Luật thuần `Games.TaiXiu/Md5/` | Nối dây (chặn cược hai cửa, không hũ: §3.2); tài khoản nhà cái |
| 199 | Mini Poker | **KHỚP** | — | — |
| 202 | Kim Cương | **KHÁC** — máy khác (biểu tượng, bảng trả, cách đếm cặp) | Máy `Games.Slots/KimCuong/AnyTwo/`; trọng số và cách đếm cặp chủ duyệt 2026-12-13 | Nối dây dưới mã chuẩn 2202 (§7) |
| 206 | Trên Dưới | **KHỚP** | — | — |
| 1 | Tiến Lên Đếm Lá | **KHÁC** — đếm lá như Sunwin, nhưng hàng phạt nặng (14 / 14 / 18), 11 loại ăn trắng cho mọi ván, chặt chồng dồn cho người chặt cuối | Bản `Games.TienLen/HeavyBombs/`; mức giữ 112 lá đã chứng minh | Nối dây (§7): mức giữ và quyết toán cùng một luật của bàn |
| 2 | Sâm Lốc | **KHÁC** — có đôi thông; đôi 2 không bị chặt; không có hai tứ quý; heo và tứ quý còn trên tay tính khác | Bước 1: luật Sunwin tách thành bản `Games.SamLoc/FoursOnly/`, luật đi theo ván (§12.4) | Bước 2: bản `PairStraights` (§12.6), mã chuẩn 2002, nối host ở 2d (§12.7); công tắc 2002 ĐÓNG; còn nợ Pha 3: ánh xạ gid 2 ↔ 2002 (§7) |
| 4 | Mậu Binh | **KHÁC** — bảng thưởng chi của Go88 (6 / 4 / 8 / 16 / 10 / 20); sập và lủng tính theo "tổng số chi đã thua"; client báo "Binh lủng" khác server khi hai chi bằng điểm. Bộ chấm chi và cách nhận Mậu Binh của client KHỚP server [ĐO] | — | Bản mới của họ `MauBinh` (§13.2); sập và lủng theo ảnh, chủ chốt 2026-12-13 (A11, A12) |
| 5 | Liêng | **KHỚP** luật bài: chỉ khác Q-K-A, chủ đã chốt như Sunwin, phải vá client. Số vòng cược: ba vòng trọn, chủ chốt 2026-12-13 (A13). Popup Tố của client chào rộng hơn luật | Máy đo nhãn `tools/lieng-diff/go88-labels.mjs` (§14.1) | Bản ba vòng `ThreeBettingRounds` (2005): luật thuần (L1) và host (L2, V604, công tắc đóng) xong (§14.5); dây đời B: làn Game bài 2; trần tố (§14.3, §14.5); vá client (§7) |
| 6 | Poker | **KHỚP** (No-Limit Hold'em, mù `b` / `2b`, nhãn `rh` 0–9), cả chiều người chia và mù theo ảnh [ĐO]. Hai chỗ ảnh mơ hồ (P1 "1/10 Tẩy", P2 bàn hai người): lead chốt 14/12 giữ như server | — | Dây: `id` nồi đánh từ 1 (§7). Trần tố: thanh tố tính trên đúng các ghế được chia chưa úp, trùng trần luật; không kẹp, server từ chối như Sunwin (đổi 2026-12-14; §7, §15) |
| 7 | Xì Tố | **KHÁC**: không có trần tố 20 × như Sunwin; ảnh đọc theo chữ thì chỉ tố từ lá thứ ba (ba vòng). Còn lại khớp, cả nhãn tự chấm của client trên mọi tay 2–5 lá [ĐO] | — | Bản mới của họ `XiTo`: không trần tố, tố từ lá thứ ba, chủ chốt 2026-12-13 (A14, §16). `UncappedThreeStreets` (2007): luật thuần (X1) trên main; host (X2, V607, công tắc đóng) xong, gửi soát (§16.1); dây đời B: làn Game bài 2 |
| 8 | Phỏm | **KHÁC** bảng tiền: ăn lá thứ hai 2 cược; ù tròn và ù khan (hai ảnh Go88 ghi ngược nhau); thêm Ù gửi; điều kiện đền khác. Luật đánh khớp. Client tự báo ù, không có nút | — | Ảnh buộc (luật chủ 14/12) ⇒ bản `Phom` mới; lead chốt F1–F4 và ù tròn 10 / ù khan 5 ngày 14/12 (§17.1); plan lead cổng duyệt 14/12, kèm định nghĩa vòng cuối và mức giữ (§17.1, §17.2). Bước 3: mã chuẩn 2008 trên mọi host, công tắc 2008 ĐÓNG (V579, §17.2). Khung ăn 853 thiếu `fP.m`, `fP.lm` (§7) |
| 11 | Tiến Lên Miền Nam | **KHÁC** — đánh tới khi đủ hạng; tiền theo hạng, tính bằng bội số cược (đơn vị nửa cược); cóng bị loại ngay; 4 đôi thông không mở vòng | Bản `Games.TienLen/StakeMultiples/`; thuật toán thứ hai của họ: ván `RoundEnding.AllPlaced`, quyết toán `PlaceSettlement`; mức giữ 16 cược đã chứng minh | Nối dây (§7): ván đánh tiếp sau người về, khung bỏ lượt cho ghế cóng; một câu hỏi (§8) |
| 9 | Xóc Đĩa | Luật ván **KHỚP** (kết cục, cửa, tỉ lệ 1%). Bản đời B: 7 cửa, không MD5, không hũ, chủ chốt 2026-12-13 (A17) | — | Nối dây bản 7 cửa (§20); nút trợ giúp hỏng (§7) |
| 12 | Sicbo | gid 12 là hằng còn sót: không bundle, không ô sảnh. Sicbo của sảnh là game Ktek `R3998` (Hitclub thêm `R3932`), có bundle ở cả hai client [ĐO] | — | Không mở gid 12; Sicbo Ktek thuộc mục 2.3 của kế hoạch (§21) |
| 14 | Bầu Cua | **KHỚP** (trả 1 / 2 / 3, không phế). Hũ chia như Mô hình A bản 2 | — | Bốn ô slot của hũ: lead duyệt, bốn điều kiện (§18) |
| 97 | Bầu Cua Bonus | **KHÁC** — bản mới: ô thưởng `{con, mc, pm}` công bố sau khi ngừng cược. Client không chứa luật tiền | — | A16 [CHỦ 2026-12-14] "Agent đề xuất, RTP 97 %": chủ duyệt bảng ô thưởng, rồi bản `Games.BauCua/Bonus/` |
| 204 | Thần Tài | **KHÁC** hai chỗ: giải 5 Wild 8.000 (Sunwin 5.000), chủ chốt 2026-12-13 (A19); Wild thay cả Jackpot theo ảnh (Sunwin Q5 không thay), lead chốt 14/12 | — | Bản 2204; trọng số phương án B, lead chốt 14/12 (§22); máy và quyết toán trên mọi host, V608 đóng (15/12); chưa có dây đời B |
| 221 | Aviator | **KHÁC** — cùng họ với Sun Phụng 506: đường cong khác, không có lông vũ; hũ sáng khi hệ số vượt `mOdd`, không có luật chia | — | `RateCurve` theo bản; tách tên bản; hũ theo A20 [CHỦ 2026-12-14]: nổ ở 1.000× (`mOdd`), chia như Sun Phụng |
| 1005 | Lô Đề · Lô Đề Siêu Tốc | Lô Đề **KHỚP** 302 (cùng mã loại cược, tỉ lệ là dữ liệu server). Siêu Tốc **KHÁC** 303: kỳ có MD5. Cả hai có **Nuôi số** (một lệnh, nhiều kỳ) | — | A21 [CHỦ 2026-12-14] "Làm cả hai": plan Nuôi số và Siêu Tốc MD5 |
| 129873 | Keno | **KHÁC** — game khác Keno 415: 20 bi trong 80, 19 cửa theo tổng, 8 bàn, không có vé. Client nói thẳng với nhà cung cấp ngoài | Xác suất chính xác và tỉ lệ ~96%, chủ duyệt 2026-12-14 (§25) | A22 [CHỦ 2026-12-14] "RNG, 1 bàn trước", rồi bản mới của họ `Keno` |
| 7994 | Xì Dách | **KHỚP** Xì Hoàng Gia R1–R13; chỉ khác mốc tự rút 16–21 (ta 16–18) | — | Tham số mốc tự rút theo bản; dây Ktek (§7) |
| 10 | Blackjack | gid 10 (`ktcg_100` → cảnh `g7001`) không bundle, không ô sảnh ở cả hai client. Xì Dách của sảnh là 7994 (`R7994`) [ĐO] | — | Không mở gid 10 (§27) |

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

### 2.3 Hũ — client có luật tự nổ; chủ chọn không dùng (2026-12-12), rồi dùng thêm (2026-12-17)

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
- **Soát theo ảnh 2026-12-14** (luật chủ 14/12: ảnh có ghi thì bắt buộc). Ảnh `luatCHoiTaiXiu.png` không bao giờ hiện cho người chơi
  [ĐO]:
  - nút trợ giúp chỉ gọi `showPopupFAQRemote("taixiuBalance")` (`T095/TXController.ts:511-517`);
  - không lời gọi nào mở `showPopupHelpImage(GAME.TAIXIU)` (§2.2).

  Lead cổng chốt 14/12: ảnh đó không buộc, giữ quyết định chủ 12/12 (hũ ảo, admin nổ). **Không bao giờ phục vụ ảnh đó cho Tài Xỉu
  qua FAQ từ xa (`popupFAQRemoteConfig`) khi luật hũ của nó còn khác luật đang chạy.**
- **Chủ 17/12, trả lời câu hỏi của lead ("Bật hết"), thay quyết định 12/12** [CHỦ, trực tiếp ở phiên lead; Phiếu B M3]. Lead hỏi:
  "Hũ giữ kiểu admin bấm nổ, hay làm tự nổ theo ảnh luật?"; chủ trả lời "Bật hết" ⇒ thêm **tự nổ theo ảnh luật của client**, giữ cả
  nút nổ của admin. Lead chốt cách đọc ảnh (Q1–Q6) ở [`THIET-KE-HU.md`](../THIET-KE-HU.md) §13.8:
  - "số lần cược của cửa" = số dòng `1007` liệt kê ở cửa đó;
  - chia vẫn theo phần **khớp**, không theo tiền đặt;
  - góp vẫn 100 phần vạn phần khớp.

  Ảnh FAQ từ xa của ta (`tools/faq-images/taixiu.json`) nói luật mới. Ảnh gốc `luatCHoiTaiXiu.png` vẫn không phục vụ: câu chia của nó ghi
  "Tổng tiền đặt".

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
- **Cược hai cửa** [CHỦ 2026-12-13] (A3): "Chặn hai cửa". Như Tài Xỉu thường: mỗi người một cửa mỗi ván, cổng cược của họ từ chối
  cửa kia (`BetRefusal.OtherSide`, `Games.TaiXiu/BetAdmission.cs:85`). Luật thuần MD5 không có cổng cược riêng nên không đổi; nối
  dây dùng cổng cược của họ. Client không tự chặn (§3.1, "Chọn cửa"), nên lời từ chối đi bằng mã lỗi của dây.
- **Hũ** [CHỦ 2026-12-13] (A4): "không hũ". Nối dây gửi các ô hũ của `END_GAME` (`tJpV`, `iJp`, `jpV`) sao cho client không
  hiện hũ; cách hiện đọc ở `TaiXiuMd5Controller.ts:780-804` lúc nối (làn Phương ngữ).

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

Soát theo ảnh 2026-12-14: mọi giải trong ảnh khớp. "Thùng Phá Sảnh J" chỉ có nhãn và một ví dụ, ảnh không định nghĩa ⇒ lead chốt 14/12:
giữ Q3 ([`../THIET-KE-MINI-SLOT.md`](../THIET-KE-MINI-SLOT.md)).

## 5. Kim Cương (gid 202) — KHÁC: máy khác

### 5.1 So hai máy

| | Sunwin: `Games.Slots/KimCuong/Classic/KimCuongClassicMachine.cs` | Hitclub/Go88 [MÃ] `Help/luatCHoiKimCuong.png` |
|---|---|---|
| Biểu tượng (mã) | 0 Wild, 1 Lam, 2 Đỏ (không trả), 3 Cam, 4 Lục, 5 Tím | 0 Wild, 1 Xu vàng, 2 Lam, 3 Lục, 4 Tím, 5 Đỏ [ĐO: khung `icDiamond0..5`, `icDiamondWild` của `kimcuong.plist`]. Client đổi mã 0 thành 6 = "Wild" để vẽ (`T089/KimCuongController.ts:248-252`) |
| Bộ ba | Lam 85, Cam 20, Lục 7, Tím 3 (`:28-37`) | Wild×3 nổ hũ, Xu 85, Lam 40, Lục 20, Tím 8, Đỏ 3 |
| Cặp | Lục 0,8, Tím 0,4; **chỉ hai ô đầu từ trái** (`:109-117`) | Tím 0,8, Đỏ 0,4; **hai ô bất kỳ của dòng** [CHỦ 2026-12-13], Wild được tính cho cả hai cặp (mục 5.2) |
| Wild | Thay mọi biểu tượng; dòng lấy mức tốt nhất | Thay mọi biểu tượng: "Xu–Wild–Xu = Xu–Wild–Wild = Xu–Xu–Xu = ×85". Có bộ ba thì chỉ trả bộ ba |
| 20 đường | `KimCuong_SlotMachineCmp.ts:162` | Cùng 20 đường, cùng thứ tự (mục 5.3) |
| Chọn đường | Người chơi chọn | Người chơi chọn 0..19 (`T089/KimCuongController.ts:97-99`, `:444`), gửi nguyên danh sách (`T075/SlotRequestHandle.ts:57-66`) |
| Mức cược | 100 / 1.000 / 10.000 | `betArray = [100, 1e3, 1e4]` (`T089/KimCuongController.ts:53`) |
| Trọng số cuộn | Wild 1, Lam 1, Đỏ 4, Cam 8, Lục 40, Tím 50; RTP 92,04% (chủ duyệt; THIET-KE-MINI-SLOT §3) | Bảng mục 5.4, chủ duyệt 2026-12-13 |

Soát theo ảnh 2026-12-14: bảng trả của máy `AnyTwo` khớp ảnh. Cách đếm cặp đọc từ ví dụ "Tím–Wild–Đỏ = x1.2" của ảnh, chủ duyệt
2026-12-13 (§5.2).

### 5.2 Cách đếm cặp — chủ duyệt 2026-12-13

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
- Chưa có mẫu ván thật để đối chiếu. Chủ duyệt cách đếm này 2026-12-13 (§8, "Theo đề xuất").
- Mã: `Games.Slots/KimCuong/AnyTwo/KimCuongAnyTwoMachine.cs:25-38` (bảng), `:119-135` (đọc một dòng).

### 5.3 Đường

- Hitclub và Go88 liệt kê 20 đường, hàng đếm từ TRÊN: `T089/LineBgControllerKimCuong.ts:8`.
- Client đặt biểu tượng đầu của mỗi cuộn ở DƯỚI cùng và đánh số hàng đó là 2 cho các đường: `T073/ColumnController.ts:93-100`.
- `sbs[i]` vào cuộn `i % 3`: `T075/RollerController.ts:259-270`.
- Vậy hàng `r` của client là hàng `2 − r` theo `symbols[row * 3 + reel]`. Đổi xong thì trùng đúng 20 đường của máy Sunwin, cùng
  thứ tự [ĐO: test `Its_lines_are_the_clients_lines_with_rows_counted_from_the_bottom`].
- Bảng đường chuyển về tầng họ để hai bản dùng chung: `Games.Slots/KimCuong/KimCuongLines.cs`.

### 5.4 Trọng số đề xuất — chủ duyệt 2026-12-13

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

Soát theo ảnh 2026-12-14: khớp. "Nhận 100% quỹ thưởng" là hũ thật H1, nổ thì trả cả quỹ
([`../THIET-KE-TREN-DUOI.md`](../THIET-KE-TREN-DUOI.md) §8). Hệ số trả: ảnh không ghi ⇒ giữ quyết định chủ [CHỦ 2026-11-01, Q2].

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
  - gid 202 của client trùng gid chuẩn 202 của máy Sunwin. Lead đã cấp mã chuẩn **2202** cho bản `KimCuongAnyTwo`
    ([`README.md`](README.md) §5). Phương ngữ ánh xạ 202 của client sang 2202, rồi đăng ký máy (`new KimCuongAnyTwoMachine(gid)`) trong
    `SlotMachines.All` (`Games.Slots/SlotMachine.cs`). Plan: [`go88/THIET-KE-SOCKET-MINI.md`](go88/THIET-KE-SOCKET-MINI.md);
  - popup lịch sử, lead cổng đo 2026-12-13 ([`go88/HOP-DONG-MINI-SLOT.md`](go88/HOP-DONG-MINI-SLOT.md) §5.2):
    - thứ tự 9 ô trùng `sbs`, hàng dưới trước [ĐO]: `listKc[0..2]` ở y = −75, `[3..5]` ở y = 0, `[6..8]` ở y = +75
      (`contentLscNew_cf38feb9.prefab`; `contentLshPortrait_f376d4af` cũng vậy). Nên `HistorySymbols` trả nguyên `symbols`, như
      đang làm (`Games.Slots/KimCuong/AnyTwo/KimCuongAnyTwoMachine.cs:115`), là đúng cho đời B;
    - đời B không đọc chữ "Loại" nào cho Mini Poker và Kim Cương: "Nổ hũ" là chữ tĩnh, `lbLoai` chỉ bật/tắt
      (`T074/TableCellLSH.ts:56-57`, `:79-80`). Nên `Describe` (`KimCuongAnyTwoMachine.cs:113`) không lên dây đời B;
  - việc dây, không phải luật: client đọc `"#" + sid.toString()` trước khi máy dừng (`T089/KimCuongController.ts:255`), nên khung
    1302 phải mang `sid`.
- **Tiến Lên (mọi bản)** [MÃ]:
  - Ván mang luật của nó từ đầu tới kết quả (`RoundState.Rules`, `RoundOutcome.Rules`). `TienLenSettlement.Settle` chọn thuật toán
    theo bảng giá của luật đó: đếm lá (`CardCountSettlement`) hay theo hạng (`PlaceSettlement`). Lớp nối dây chỉ chọn `TienLenRules`
    lúc mở ván (`Round.Start`) và lúc chơi lại biên bản (`RoundTranscript.Replay`). Mức giữ lúc chia lấy từ cùng luật
    (`TienLenRules.MaximumLoss`).
  - Tiền trong luật tính bằng **đơn vị** (lá ở bản đếm lá, nửa cược ở Miền Nam). Đổi ra tiền ở MỘT chỗ: `TienLenRules.AmountOf`
    (`TienLenPrices.cs:73-78`). Host nhân đơn vị với cược ở chỗ nào thì phải gọi hàm này (`TienLenRound.cs` đã đổi).
  - **Nợ — phải xử TRƯỚC khi một bàn bản khác (`HeavyBombs`, `StakeMultiples`) lên dây** (lead cổng dặn 2026-12-12). Host Sunwin
    đang gắn cứng `LightBombsRules` ở các chỗ:
    - `Platform.GameHost/Games/TienLen/TienLenGame.cs`: phế, mức giữ (`HoldFor` = `LightBombsRules.Prices.MaximumLoss`), danh sách
      ăn trắng;
    - `TienLenRound.cs`: `Round.Start`, và qua đó giá của quyết toán;
    - `Platform.Admin/CardReplays.cs`: `Replay`.
    Hôm nay đúng, vì chỉ có bàn Sunwin.
  - **Khi nối dây**: mức giữ (`HoldFor`) và quyết toán lấy CÙNG MỘT `TienLenRules` của bàn, chọn một lần theo gid chuẩn. Không để
    hai chỗ gắn cứng riêng. Host gọi `TienLenSettlement.Settle(outcome, stake, rake, heldPerSeat)` với đúng số đã giữ: giữ theo bản
    này mà ván chạy bản kia thì bị từ chối ở MỌI ván, trước khi tiền đi (`TienLenSettlement.cs:23-35`, test
    `A_settlement_refuses_a_hold_worked_out_from_another_variants_numbers`; Miền Nam: `The_stake_is_even_and_the_hold_is_the_rounds_own`).
  - **Số dư tối thiểu người chơi thấy khi vào bàn** đi theo mức giữ của bản: Đếm Lá 112 × cược, Miền Nam 16 × cược (Sunwin 100 ×
    cược). Ghi vào kế hoạch nối dây; không cần hỏi chủ.
  - **Cược Miền Nam phải chẵn** (đơn vị nửa cược). Cược lẻ là lỗi cấu hình: `MaximumLoss` và `Settle` đều từ chối. Bảng mức cược
    của bàn Miền Nam chỉ được có số chẵn.
  - **Kết thúc ván là của luật, không của host** (`TienLenRules.RoundEnding`). Bàn Miền Nam (`AllPlaced`) đánh tiếp sau người
    về. Host phải xử ba sự kiện mới của ván: `PlaceTaken` (một ghế hết bài, ván còn), `NeverPlayedOut` (ghế cóng bị loại lúc người
    đầu về), và `TrickReset` khi không còn ai đỡ được nước của người vừa về (`Round.cs:283-323`). Host Sunwin hôm nay coi ghế hết
    bài đầu tiên là hết ván.
  - **Não bot tính giá như LightBombs ở mọi bàn**, bằng luật của chính não (`BrainRules`, tầng họ, cùng số với LightBombs):
    `ExpertBrain` (`BrainRules.PlayedOut`) và `SightSearch` (`BrainRules.Prices`). Lý do:
    `SeatMemory` chưa mang luật của bàn. Trước khi bật bot ở bàn bản khác, phải đưa `TienLenRules` của bàn vào não bot. Riêng
    Miền Nam, não còn phải biết:
    - ván chơi tiếp tới khi đủ hạng (`BrainRules.PlayedOut` đang chơi tiếp theo kiểu người đầu về là hết);
    - lệnh cấm mở vòng bằng 4 đôi thông (`FourPairStraightMayLead`). Bộ sinh nước không hỏi luật thì có thể đề xuất nước đó và bị
      từ chối.
- **Tiến Lên Đếm Lá 1** (hợp đồng khung của làn Phương ngữ):
  - **`rfu` không bao giờ gửi.** Client có khung hoàn tiền `rfu {uid, m, mX}` ở lượt đánh (`TLDLController.ts:597-602`) và ở cuối
    ván (`:932-937`); Miền Nam cũng có (`TLMNRemakeController.ts:610-613`, `:1066-1069`). Theo luật đã chốt không có hoàn tiền
    (§10.2), nên server không phát khung này.
  - Mỗi lần chặt, khung lượt đánh mang `fP.mX` trên ghế chặt và `fP.lm` trên ghế bị chặt (`TLDLController.ts:586-597`). Số tiền
    = `TienLenSettlement.TransferInUnits(rules, chops, i)`, đổi ra tiền bằng `TienLenRules.AmountOf` (ở Đếm Lá một đơn vị là một cược). Khi chặt nối, ghế bị chặt chuyển mọi thứ chuỗi đã lấy, nên số
    hiện có thể lớn hơn mức giữ (ván 12 tứ quý: lần cuối 160 lá). Tiền thật chỉ đi ở quyết toán cuối ván; số ròng bằng nhau
    (test tính chất §10.4).
  - Lần chặt kết thúc ván không có khung lượt đánh riêng: chỉ hiện trong số ròng của khung cuối ván (như Sunwin, `Round.cs`,
    `MoveResult.Chop`).
- **Tiến Lên Miền Nam 11** (hợp đồng khung của làn Phương ngữ; client `subgames/tlmnremake/scripts/T738/TLMNRemakeController.ts`):
  - **Ván đánh tiếp sau người về**: client xử lá cuối của một ghế ở khung lượt đánh, hiện hạng (`getNextRankIndex`) và hiệu ứng đút
    mù khi nhất về bằng một lá mã 8, rồi đi tiếp (`:634-657`). Khớp `PlaceTaken` và `TrickReset` của ván.
  - **Đếm bỏ lượt — rủi ro với ghế cóng.** Client dọn bàn khi số ghế bỏ lượt ≥ số ghế còn bài − 1 (`addBoLuotPlayer`, `:984-989`).
    Nó đếm "còn bài" bằng `remainingCards > 0` (`getNumPlayersPlaying`, `:996-1002`). Ghế cóng bị loại vẫn cầm 13 lá, nên client
    vẫn đếm nó. Ván của ta thì bỏ qua ghế cóng (`Round.cs:669`, `Plays`). Nếu server không làm gì, client chờ thêm một lần bỏ lượt
    mà server không bao giờ gửi. Hai cách: gửi khung bỏ lượt thay cho ghế cóng ở mỗi vòng, hoặc gửi 13 lá của ghế cóng về 0 lúc loại
    (nếu client có khung đó). Làn Phương ngữ chọn, đo trên client.
  - **`findNextPlayer`** (`:683-708`) chọn ghế kế tiếp có `remainingCards != 0`, nên có thể chọn một ghế cóng mà server bỏ qua.
    Server phải luôn gửi ghế đến lượt; không để client tự suy.
  - **Cóng chỉ hiện ở khung cuối ván** (`finishGame`, `:1032`): hiệu ứng khi ghế còn 13 lá (`:1062-1064`, `:1186-1188`). Lúc loại
    giữa ván, client không có hiệu ứng riêng [SUY: chưa thấy chỗ nào khác đọc cóng].
  - **`rfu` không bao giờ gửi** (`:610-613`, `:1066-1069`), như Đếm Lá.
  - **Mở vòng bằng 4 đôi thông bị từ chối** với `MoveRefusal.FourPairStraightLead`. Host Sunwin ánh xạ nó sang `BadPlay`
    (`TienLenRound.cs`); bàn Sunwin không bao giờ gặp vì `LightBombs` cho phép. Dây đời B chọn mã lỗi của client cho trường hợp
    này.
  - **Số chặt trên bàn** (khung lượt đánh): `TienLenSettlement.TransferInUnits(rules, chops, i)`, đổi ra tiền bằng
    `TienLenRules.AmountOf`. Không nhân với cược trực tiếp: một đơn vị là nửa cược.
- **Sâm Lốc 2** (bước 1 tách bản Sunwin, §12.4; bước 2 thêm bản `PairStraights`, §12.6; bước 2d nối host, §12.7):
  - **Bản theo mã chuẩn: xong ở 2d.** `SamLocVariants` (`Games.SamLoc`) là chỗ duy nhất chọn luật theo mã chuẩn: 2 là `FoursOnlyRules`
    (Sunwin), 2002 là `PairStraightsRules` (Hitclub, Go88). `SamLocGame(gameId)` (mức giữ, phế, `Round`), `SamLocBotGame(gameId)` và
    `Platform.Admin/CardReplays.cs` đều lấy luật ở đó. Mã lạ thì ném lỗi, không mặc định bản nào. Mọi host đăng ký cả hai bàn
    (`CardTableHosting`): sảnh chỉ trả lời gid client hỏi, và client Sunwin không bao giờ hỏi 2002 (bài `SamLocVersionsWireTests`).
  - 🔴 **Nợ Pha 3 (Phương ngữ).** Client đời B gửi gid 2. Tới khi phương ngữ ánh xạ 2 ↔ 2002 (cùng tên ô đời B, cả `lm`), công tắc 2
    trên stack cổng Hitclub và Go88 phải giữ ĐÓNG: client đời B gửi gid 2 sẽ vào bàn `FoursOnly`. Công tắc 2002 vào ĐÓNG (V572), chủ
    duyệt mới mở.
  - **Số dư tối thiểu** vào bàn 2002 là mức giữ của bản đó (55 / 70 / 85 / 100 lá cho 2–5 người): 55/45 ≈ 1,22× Sunwin ở bàn 2 ghế,
    100/90 ≈ 1,11× ở bàn 5 ghế. Lead cổng báo chủ lúc xin mở 2002.
  - **Khung 703 và bot: xong ở 2d** (§12.7). `mX` là tiền nước chặt dời đi (dưới chặt chồng trả người cuối là giá cả chuỗi); bot đời B
    đọc chuỗi chặt chồng từ khung công khai.
  - Dây `rfu` và dấu `lt` (§12.2): A8 chốt không có hoàn tiền, server không bao giờ gửi `rfu`; A9 chốt Báo 1 như Sunwin S7 (§12.5).
- **Liêng 5** (§14):
  - **Vá nhãn Q-K-A ở client** (làn Client đời B). Chủ đã chốt Q-K-A là Liêng (§14.1), nhưng client chấm nó "1 điểm": người cầm
    Q-K-A thấy "1 điểm" lúc lật, rồi "Liêng" lúc kết ván. Vá khối chấm `LiengController.ts:737-768`: ba lá khác nhau `[1, 12, 13]` cũng
    là Liêng (11). Kiểm bằng `node tools/lieng-diff/go88-labels.mjs --assets <client> --expect 0`; hôm nay ra 64.
  - **Trần tố**: Đổi 2026-12-14: không kẹp (lead chọn theo định hướng chủ cùng ngày): server từ chối như Sunwin, vá client chỗ tính sai; khuôn ở [`go88/HOP-DONG-POKER.md`](go88/HOP-DONG-POKER.md) §11. Với Liêng: vá thanh tố client để không tính ghế đã úp (§14.3); hợp đồng
    Liêng ghi vá đó. Phương án kẹp (a) ngày 2026-12-13 đã bỏ.
  - **Lệnh trùng**: bật ô tự "Theo" mà người trước tố hoặc tất tay, client gửi THEO hai lần cho cùng một khung 701 (`:886`, rồi `:889`).
    Tầng bàn phải bỏ bản thứ hai mà không báo lỗi cho người chơi. Nếu chủ chọn cách 2 hoặc 3 (§14.2), bản thứ hai có thể tới đúng
    lúc lượt mới của chính ghế đó và được nhận như Xem. Hệ cũ đã đo được lỗi này (`LiengBetting.cs`, phần chú thích "chốt 2").
  - Có bản mới (cách 2 hoặc 3) thì bản ghi ván Liêng phải chọn luật theo gid, như Tiến Lên và Sâm.
- **Poker 6** (§15):
  - **`id` của nồi đánh từ 1.** Client lấy `id − 1` làm chỉ số ô nồi (`PokerController.ts:906`, `:951`). Bản Sunwin đánh từ 0
    (`Platform.Protocol/Poker/PokerFrames.cs:197`, `:425`; [`../HOP-DONG-POKER.md`](../HOP-DONG-POKER.md) §7.3). Gửi `id` 0 cho client đời B là `listPkPots[-1]`, hỏng khung nồi. Làn Phương
    ngữ đo trên client.
  - **Trần tố**: thanh tố tính trên đúng các ghế được chia chưa úp, trùng trần luật (§15, đọc lại 2026-12-14). Không kẹp (đổi 2026-12-14; kẹp
    đồng ý 2026-12-13 đã bỏ): server từ chối như Sunwin; [`go88/HOP-DONG-POKER.md`](go88/HOP-DONG-POKER.md) §11. Client Poker
    cũng vẽ lại từ khung server: `setBetStateForPlayer` gán `_money`, `_currentBet` từ khung lượt (`PokerController.ts:509-510`) [MÃ].
- **Xì Tố 7** (§16):
  - **Trần tố**: thanh tố đời B cùng công thức với Poker, tính trên đúng các ghế được chia chưa úp, trùng trần luật khi không có trần 20 ×
    (§16, đọc lại 2026-12-14 khi viết [`go88/HOP-DONG-XI-TO.md`](go88/HOP-DONG-XI-TO.md) §11.1). Đổi 2026-12-14: không kẹp (lead chọn theo định hướng chủ cùng ngày): server từ chối như Sunwin, vá client chỗ tính sai; khuôn ở [`go88/HOP-DONG-POKER.md`](go88/HOP-DONG-POKER.md) §11.
    Kẹp `808.b` đồng ý ngày 2026-12-13 đã bỏ.
    Client cũng vẽ lại từ khung server: `sendRaise` rồi thôi (`XiToController.ts:384`), chip và cược gán từ khung 803 (`:489-490`) [MÃ].
  - **Vòng cược đầu** theo A14: tố từ lá thứ ba thì `802` đi không `tP`, rồi `803` có `ps` mở vòng (client nhận cả hai,
    `XiToController.ts:313-326`, `:293-306`).
- **Phỏm 8** (§17):
  - **Khung ăn 853**: client đời B đọc `fP.m`, gán thẳng làm số dư của ghế ăn (`PhomController.ts:911`, `:923`), và `fP.lm`, hiện
    ở ghế bị ăn (`:913`, `:981`). Khung Sunwin chỉ có `fP.uid`, `fP.puid`, `fP.mX` (`Platform.Protocol/Phom/PhomFrames.cs:125-144`), vì
    tiền ăn chỉ ghi lúc quyết toán (giữ theo ván). Thiếu `fP.m` thì client gán `undefined` cho số dư ghế ăn.
    - `fP.m` chỉ được là số dư thật trên sổ. Số này không đổi giữa ván: Phỏm không có bút toán nào giữa ván, tiền ăn trả trong một
      quyết toán cuối ván ([`../HOP-DONG-PHOM.md`](../HOP-DONG-PHOM.md) §9). Không gửi số "dự tính" dựng trong RAM (CLAUDE.md quy tắc
      12). `fP.lm` chỉ là số hiện trên đầu ghế bị ăn, không chạm số dư [SUY].
    - Muốn số dư đổi ngay lúc ăn như bản gốc thì cần một plan đường tiền riêng, chủ duyệt (lead cổng, 2026-12-13).
  - **Tự báo ù**: client gửi 858 không cần người bấm, khi khung bốc, khung ăn hay khung nối lại có `sMs` từ 9 lá (`:287-289`,
    `:864`, `:967`), và 2 s sau khi chia nếu có `cfl` (`:541-545`). Luật Sunwin đã nhận 858 đúng các lúc đó
    ([`../HOP-DONG-PHOM.md`](../HOP-DONG-PHOM.md) §8.4). `sMs` phải là các lá trong phỏm của cách ù mỗi khi ù được, và không bao giờ
    đủ 9 lá khi không ù được; nếu không, client tự báo ù sai rồi nhận lỗi. Bản Sunwin lấy `sMs` từ cùng hàm kiểm ù
    (`Games.Phom/Round.cs:623-627`) [SUY].
  - **`cmc`** (chuyển bài): client dời lá `cmc` từ chiếu nào có nó sang chiếu của ghế bị ăn (`:915`, `:952-966`). Không gửi, như
    Sunwin, trừ khi chủ chọn khác ở A15.
  - Nếu chủ chọn có Ù gửi: client không có kiểu kết quả riêng (`EPhomRank`) và không tự báo ù sau khi gửi. Server tự kết ván và gửi
    `fT` của Ù thường (10) [SUY].
- **Bầu Cua 14** (§18): khung kết ván 1407 mang `jpl[0]` (`jpf`, `jpa`, `jpi`, `jpl`, `jpMS`); ảnh chụp mang `jSRs`; danh sách
  chip `coins`. Bốn ô slot theo bốn điều kiện lead duyệt (§18). Riêng điều kiện 2: `jpMS`, `jpf` chỉ đi trong 1407 sau khi khoá ván;
  `jSRs` chỉ mang ván đã xong, và chỉ gửi trong ảnh chụp ngoài pha cược. Không khung nào của pha cược mang ô slot.
- **Bầu Cua Bonus 97** (§19): đi socket mini, lệnh 23000–23026. Danh sách chip chọn theo `brandCode` trong hồ sơ
  (`BauCuaBonusConfig.ts:10-11`): muốn chip 1K … 50 tr thì hồ sơ cổng đặt một `brandCode` của nhóm Go88 [SUY].
- **Xóc Đĩa 9** (§20):
  - nút trợ giúp mở `Help/PopupHelpXocDia` (`T641/CommonPrefabsManager.ts:713`), prefab không có trong cả hai client. Việc của làn
    Client đời B: thêm prefab, hoặc trỏ nút sang một ảnh luật;
  - chủ chốt không MD5, không hũ (A17 b, c): bàn không gửi `md5`, `rsmd5`, `iJPG`, nên client ẩn ô MD5 và hũ (`:377`).
- **Sicbo** (§21): không mở gid 12. Sicbo của sảnh là game Ktek (`R3998`; Hitclub thêm `R3932`), nối theo mục 2.3 của kế hoạch
  ([`DOI-CHIEU-NHA-CUNG-CAP.md`](DOI-CHIEU-NHA-CUNG-CAP.md) §8).
- **Aviator 221** (§23):
  - socket mini, zone `MiniGame`, plugin `aviatorPlugin`, lệnh 100000–100016: khác hẳn khung XGame 904 / 912 / 914 của Sun Phụng;
  - hệ số trên dây là số thực (`odd`); client đổi ngược ra thời gian bay (`calTimeFly`, `AviatorController.ts:648-650`);
  - **nhịp hệ số**: client tự chạy hệ số từ `odd` của khung 100009. Quá `timeWaitMoveNextHeSo` mà không có khung mới thì hệ số đứng
    (`:598-617`). Mặc định 1 s; server đổi được bằng `iUC` (ms) nếu hồ sơ bật `allowSetTimeHeSoByBE` (`:221`, `:275`). Người kể phải
    gửi 100009 dày hơn mức đó, khác nhịp 1–2,5 s của Sun Phụng;
  - `eI.mOdd` = 1.000 (A20 [CHỦ 2026-12-14]), đúng mặc định của client (`T651/AviatorController.ts:140`).
- **Lô Đề 1005** (§24):
  - REST `/lotte/*` (Lô Đề) và REST ở `urlLodeSTMd5` (Siêu Tốc) khác hẳn REST của client Sunwin. Client chọn loại cược theo `code` (Lô
    Đề) và theo `id` số (Siêu Tốc), không theo vị trí như client Sunwin;
  - tiền nhập theo nghìn: client nhân 1.000 trước khi so số dư (`LodeController.ts:718`); `max_number` được dùng làm số con **tối
    thiểu** (`:721-722`);
  - `user.rows.rates` (tỉ lệ riêng từng người): gửi thì phải đủ mọi `category_id`, thiếu một id thì `find()` trả `undefined` và client
    hỏng (`:1318-1322`); không gửi thì client dùng `rate` của danh mục [SUY].
- **Keno 129873** (§25): client gọi thẳng `urlKeno` của nhà cung cấp, đăng nhập bằng `operator_id` cùng token sảnh, giữ `session_id`
  và **số dư riêng** (`KenoController.ts:301-330`, `:401-416`). Muốn dùng ví của ta thì server phải đứng ở vị trí nhà cung cấp, cùng
  các đường REST đó. Lệnh cược gửi kèm `rate` (`:436-449`): server so với tỉ lệ đang mở của ván, lệch thì từ chối; không bao giờ trả
  theo số client gửi.
- **Xì Dách 7994** (§26): dây Ktek, đối chiếu với cc30 khi nối ([`DOI-CHIEU-NHA-CUNG-CAP.md`](DOI-CHIEU-NHA-CUNG-CAP.md) §8);
  `maxScore` tới 21.
- **Blackjack 10** (§27): không mở gid 10. Xì Dách của sảnh là `R7994` (mục trên).
- **FAQ từ xa**: nút trợ giúp của TX 100 và MD5 chỉ mở FAQ từ xa (`"taixiuBalance"`, `"taiXiuMD5"`, `"taiXiuSHA256"`,
  `"taiXiuMD5GuideCheck"`). Hồ sơ cấu hình không có mục `popupFAQRemoteConfig` tương ứng thì client báo "Không thể kết nối đến
  máy chủ. Xin Thử lại!" (`T641/CommonPrefabsManager.ts:1973-2008`). Cần nội dung FAQ, hoặc trỏ về ảnh tại chỗ.

## 8. Câu hỏi cho chủ dự án

| # | Game | Câu hỏi | Bằng chứng | Mặc định đang dùng |
|---|---|---|---|---|
| A5 | Tiến Lên Miền Nam 11 | Bài còn **hai bộ 3 đôi thông rời nhau** (vd. 33 44 55 và 99 1010 JJ) thì thối cả hai (2 × 1,5 cược), hay chỉ bộ dài nhất như hệ cũ? Câu này không chặn việc | Hệ cũ lấy một chuỗi đôi dài nhất (`_ke-thua/CardGame-rules/TienLen/Rules/TienLenQuyetToan.cs:106-109`); ảnh không ghi | Thối cả hai: cách tách hàng của họ (`CostliestBombs`), như Sunwin và Đếm Lá; chứng minh mức giữ dựa trên cách này (§11.4) |
| A15 | Phỏm 8 | **Không còn hỏi chủ.** Luật chủ 14/12: ảnh có ghi thì bắt buộc ⇒ lead cổng chốt F1–F4 và ù tròn / ù khan ngày 14/12 (§17.1). Lead hỏi chủ riêng một việc: có cho vá ảnh 2 (ghi ù tròn / ù khan ngược ảnh 1) không | §17 | §17.1 |

Đã trả lời (chi tiết ở mục của từng game):

| Game | Câu hỏi | Trả lời [CHỦ] | Mục |
|---|---|---|---|
| Tài Xỉu 100 | Hũ tự nổ của client hay hũ ảo? | "Hũ ảo, admin nổ" (2026-12-12); chủ 17/12 trả lời lead "Bật hết", thay quyết định 12/12: thêm tự nổ theo ảnh, giữ nút admin (Phiếu B) | §2.3 |
| Tài Xỉu 100 | Phế | "hitclub go88 ghi bao nhiêu thì chọn bấy nhiêu" (2026-12-12) ⇒ 1% | §2.2 |
| Tài Xỉu MD5 101 | Cân cửa, tỉ lệ thắng | "Không cân cửa, 1,98×" (2026-12-12) | §3.2 |
| Kim Cương 202 | Luật nào | "Cứ theo luật hitclub mà làm" (2026-12-12) | §5 |
| Tiến Lên Đếm Lá 1 | Giá chặt | "Bằng giá thối" (2026-12-12) | §10.2 |
| Tiến Lên Đếm Lá 1 | Ăn trắng có 3♠ ở ván nào | "Mọi ván" (2026-12-12) | §10.2 |
| Tiến Lên Đếm Lá 1 | Đồng hoa, Sảnh rồng đồng hoa | "Cùng màu, như Sunwin" (2026-12-12) | §10.2 |
| Tiến Lên Đếm Lá 1 | Cóng gặp đút mù 3♠ | "52 lá + thối, như Sunwin" (2026-12-12) | §10.2 |
| Tiến Lên Đếm Lá 1 | Chặt chồng | "Đổi 'A không hoàn'": mỗi ghế trả lá của nó cho người chặt cuối, không hoàn (2026-12-12) | §10.2 |
| Kim Cương 202 | A1: cặp Tím / Đỏ ở hai ô bất kỳ hay chỉ hai ô kề nhau | "Theo đề xuất" ⇒ hai ô bất kỳ, như mặc định (2026-12-13, qua lead cổng) | §5.2 |
| Kim Cương 202 | A2: trọng số cuộn Wild 1, Xu 1, Lam 8, Lục 18, Tím 21, Đỏ 51 | "Theo đề xuất" ⇒ duyệt (2026-12-13, qua lead cổng). Chủ cũng duyệt cấp mã game chuẩn mới cho bản này; lead đăng ký 2202 | §5.4 |
| Tiến Lên Miền Nam 11 | Kết thúc ván | "Đánh tiếp đến khi đủ hạng" (2026-12-12) | §11.2 |
| Tiến Lên Miền Nam 11 | Giá chặt | "Bằng giá thối" (2026-12-12) | §11.2 |
| Tiến Lên Miền Nam 11 | Bảng tiền hạng | Duyệt bảng của agent, riêng điểm 4: "Thối trả người trên liền kề" (2026-12-12) | §11.2 |
| Tiến Lên Miền Nam 11 | Đút 3♠ | "Nhân đôi tiền thua" (2026-12-12); làm theo điểm 5 của bảng | §11.2 |
| Tiến Lên Miền Nam 11 | Chặt chồng | "A không hoàn, như Đếm Lá" (2026-12-13) | §11.2 |
| Tiến Lên Miền Nam 11 | Chặt nước cuối của người về | "Được chặt, người về vẫn trả" (2026-12-13) | §11.2 |
| Tiến Lên Miền Nam 11 | Bàn 4 có một ghế cóng: ai bét, ai ba | "D bét, C ba" (2026-12-13) | §11.2 |
| Tiến Lên Miền Nam 11 | Cóng: loại ngay hay đánh tiếp | "Loại ngay, như bảng 12/12" (2026-12-13) | §11.2 |
| Tài Xỉu MD5 101 | A3: cược cả hai cửa trong một ván | "Chặn hai cửa" (2026-12-13, trả lời trực tiếp agent làn) | §3.2 |
| Tài Xỉu MD5 101 | A4: MD5 có hũ không | "không hũ" (2026-12-13, trả lời trực tiếp agent làn) | §3.2 |
| Sâm Lốc 2 | A6: heo còn trên tay | "10 thay lá đó" (2026-12-13, trả lời trực tiếp agent làn) | §12.5 |
| Sâm Lốc 2 | A7: tứ quý còn trên tay | "10 lá thay 4 lá" (2026-12-13) | §12.5 |
| Sâm Lốc 2 | A8: hàng chặt hàng, chặt chồng | "Như Đếm Lá" (2026-12-13) | §12.5 |
| Sâm Lốc 2 | A9: Báo 1 | "Như Sunwin S7" (2026-12-13) | §12.5 |
| Sâm Lốc 2 | A10: đôi thông chứa đôi 2 | Lần đầu "Không, như Tiến Lên"; câu hỏi đó nói sai về client (bốn đôi thông có 2 CÓ được gợi ý). Hỏi lại, chủ chọn "Theo client: được chứa 2" (2026-12-13) | §12.5 |
| Sâm Lốc 2 | A24: cóng cầm heo, tứ quý (mức 15 cố định, không phải số lá) | "15 + 10 + 10 = 35": mỗi heo, mỗi tứ quý cộng 10 vào 15 (2026-12-13) | §12.5 |
| Mậu Binh 4 | A11: sập hầm, sập làng | "Theo ảnh": thêm 1 / 2 lần tổng số chi đã thua, kể cả thưởng chi (2026-12-13) | §13.2 |
| Mậu Binh 4 | A12: binh lủng x2 | "Nhân đôi kể cả thưởng" (2026-12-13) | §13.2 |
| Mậu Binh 4 | A11 hỏi rõ: sập làng cộng dồn với sập hầm hay thay sập hầm | "Cộng dồn: thêm 3 lần" (2026-12-14, trả lời trực tiếp agent làn): nhà bị sập làng trả số chi đã thua + 1 lần + 2 lần | §13.3 |
| Mậu Binh 4 | A12 hỏi rõ: nhà lủng có bị phạt sập thêm không | "Theo bạn chọn theo luật dân gian cho hợp lý" (2026-12-14) ⇒ agent chọn: không phạt sập thêm, nhà lủng không tính vào sập làng của ai | §13.3 |
| Liêng 5 | A13: "tối đa 3 vòng cược" | "Ba vòng trọn" (cách 2, 2026-12-13) | §14.2 |
| Xì Tố 7 | A14 (a): trần tố | "Không giới hạn" (2026-12-13) | §16 |
| Xì Tố 7 | A14 (b): tố từ lúc nào | "Từ lá thứ ba, ba vòng" (2026-12-13). Câu hỏi nêu bộ 32 lá như Sunwin; chủ không chọn khác | §16 |
| Xóc Đĩa 9 | A17 (a): 7 cửa hay 6 | "7 cửa, theo client" (2026-12-13) | §20 |
| Xóc Đĩa 9 | A17 (b), (c): MD5, hũ | "Cả hai tắt" (2026-12-13): không MD5, không hũ | §20 |
| Thần Tài 204 | A19: giải 5 Wild | "8.000, chỉnh trọng số" (2026-12-13): trọng số mới giữ RTP ~93,5%, trình chủ duyệt trước khi viết mã | §22 |
| Sicbo 12 | A18: gid 12 không scene | Chủ: "Hình như bản real có mà, hay dịch ngược thiếu … xem lại thử, hay nó là prefab?" (2026-12-13). Đọc lại [ĐO]: bản thật có Sicbo, là game Ktek `R3998` (Hitclub thêm `R3932`), đủ bundle ở cả hai client; gid 12 không bundle, không ô sảnh. Kết luận báo chủ: không mở gid 12 | §21 |
| Blackjack 10 | A23: gid 10 không scene | Cùng lời chủ ở dòng trên. Đọc lại [ĐO]: `ktcg_100` → cảnh `g7001`, không bundle, không ô sảnh; Xì Dách của sảnh là `R7994`. Kết luận báo chủ: không mở gid 10 | §27 |
| Bầu Cua Bonus 97 | A16: tiền của ô thưởng `{con, mc, pm}` | "Agent đề xuất, RTP 97 %" [CHỦ 2026-12-14] (trả lời trực tiếp lead cổng): agent đề xuất bảng ô thưởng theo RTP 97% (Bầu Cua thường 92,13%); "x`pm`" là tiền lời, thay mức thường đúng khi ra `mc` viên; trường hợp khác trả như Bầu Cua thường; chủ duyệt bảng trước khi viết mã | §19 |
| Aviator 221 | A20: ai được chia hũ, `mOdd` bao nhiêu | Chủ chọn "Như Sun Phụng, mOdd 100" [CHỦ 2026-12-14], rồi nói thêm (nguyên văn, 14/12): "nhưng mà aviator của go88 hitclub khác sunwin , của go88 hitclub là tàu bay 1,000X sẽ Nổ Hũ" ⇒ `mOdd` = 1.000, đúng mặc định của client (`T651/AviatorController.ts:140`). Còn lại như Sun Phụng 506: hũ chia cho mọi cược của phiên theo tổng cược; mầm 50 triệu, góp 650 phần vạn; admin nổ hũ. Còn mở: trần hệ số và ván thường có chạm 1.000× không (§23) | §23 |
| Lô Đề 1005 | A21: Nuôi số; MD5 của Siêu Tốc | "Làm cả hai" [CHỦ 2026-12-14]: Nuôi số Lô Đề tới 6 ngày như 302, Siêu Tốc 1–20 kỳ, mỗi vé trừ tiền ngay lúc đặt, mỗi vé một giao dịch; Siêu Tốc MD5 bật: kết quả rút lúc mở kỳ, cam kết ràng buộc kết quả, admin đặt kết quả cho kỳ kế như Tài Xỉu MD5 | §24 |
| Keno 129873 | A22: nguồn kết quả, số bàn, bảng tỉ lệ | "RNG, 1 bàn trước" [CHỦ 2026-12-14]: kết quả do server rút bằng RNG mật mã như Keno 415 (không phụ thuộc nguồn ngoài, admin can thiệp được); mở một bàn trước, nhịp như 415; bảng tỉ lệ §25 (~96% mọi cửa; Hòa thì Rồng / Hổ / Trên / Dưới thua) | §25 |

## 9. Các game chưa so

Các game nhóm A còn lại, so theo từng đợt đã được lead duyệt:

- **Đợt 2**, game bài: Tiến Lên Miền Nam 11 (`tlmnremake`), Tiến Lên Đếm Lá 1 (`tldl`), Sâm 2, Mậu Binh 4, Liêng 5, Poker 6,
  Xì Tố 7, Phỏm 8. Đợt này sửa luôn dòng Tiến Lên ở bảng §2.3 của kế hoạch.
  - Tiến Lên xong, ba bước:
    - Bước 1 xong 2026-12-12: tách luật Sunwin khỏi tầng họ thành bản `LightBombs`, không đổi hành vi.
    - Bước 2 xong 2026-12-13: `HeavyBombs` (gid 1), §10.
    - Bước 3 xong 2026-12-13: `StakeMultiples` (gid 11, Miền Nam), §11.
  - Sâm 2: đã so, §12. Bản mới, hai bước:
    - Bước 1 xong 2026-12-13: tách luật Sunwin khỏi tầng họ thành bản `FoursOnly`, không đổi hành vi (§12.4).
    - Bước 2 (`PairStraights`): chủ trả lời A6–A10, A24 ngày 2026-12-13 (§12.5); plan mã gửi lead cổng duyệt.
  - Mậu Binh 4: đã so, §13. Bản mới; A11, A12 chủ chốt theo ảnh (2026-12-13). Plan mã gửi lead cổng sau Sâm. Máy đối chứng nhãn chạy xong 2026-12-13 (§13.1).
  - Liêng 5: đã so 2026-12-13, §14. Luật bài khớp; ba vòng cược trọn (A13, 2026-12-13); trần tố chờ lead chọn.
  - Poker 6: đã so 2026-12-13, §15. KHỚP; hai việc dây ở §7. Soát theo ảnh 2026-12-14: khớp, P1 và P2 lead chốt.
  - Xì Tố 7: đã so 2026-12-13, §16. A14 (2026-12-13): không trần tố, tố từ lá thứ ba ⇒ bản mới.
  - Phỏm 8: đã so 2026-12-13, §17. Soát theo ảnh 2026-12-14: ảnh buộc, lead chốt F1–F4 (§17.1) ⇒ bản mới, plan gửi lead.
  - Đợt 2 đã so đủ tám game. Tiếp theo: đợt 3.
- **Đợt 3**, game nhà cái: Bầu Cua 14, Bầu Cua Bonus 97, Xóc Đĩa 9, Sicbo 12. Sicbo 12 phải kiểm trên CẢ HAI client, ghi "chờ
  chủ quyết".
  - Đã so 2026-12-13, §18–§21:
    - Bầu Cua 14 KHỚP;
    - Bầu Cua Bonus 97 là bản mới; A16 [CHỦ 2026-12-14]: agent đề xuất bảng ô thưởng theo RTP 97%, chủ duyệt bảng;
    - Xóc Đĩa 9 luật ván khớp; A17 (2026-12-13): 7 cửa, không MD5, không hũ;
    - Sicbo 12 là hằng còn sót; Sicbo của sảnh là game Ktek `R3998` / `R3932` (§21).
  - Tiếp theo: đợt 4.
- **Đợt 4**: Thần Tài 204, Aviator 221, Lô Đề 1005, Keno 129873, Xì Dách 7994, Blackjack 10. Blackjack 10 phải kiểm trên cả
  hai client, ghi "chờ chủ quyết".
  - Đã so 2026-12-13, §22–§27:
    - Thần Tài 204 khớp, trừ giải 5 Wild; A19 (2026-12-13): 8.000, chỉnh trọng số. Soát theo ảnh 2026-12-14: Wild thay cả Jackpot
      (lead chốt), trọng số tính lại;
    - Aviator 221 cùng họ, khác đường cong và hũ; A20 [CHỦ 2026-12-14]: hũ nổ ở 1.000×, chia như Sun Phụng;
    - Lô Đề 1005: Lô Đề khớp 302; Siêu Tốc có MD5; cả hai có Nuôi số; A21 [CHỦ 2026-12-14]: làm cả Nuôi số và Siêu Tốc MD5;
    - Keno 129873 là game khác Keno 415; A22 [CHỦ 2026-12-14]: RNG mật mã, một bàn trước, bảng §25;
    - Xì Dách 7994 khớp, chỉ khác mốc tự rút;
    - Blackjack 10 là hằng còn sót; Xì Dách của sảnh là 7994 (§27).
  - Đợt 4 là đợt cuối của nhóm A.

## 10. Tiến Lên Đếm Lá (gid 1) — KHÁC: bản `HeavyBombs`

Client: bundle `tldl` (`subgames/tldl/scripts/T736/`), ảnh luật `Help/luatCHoiTldl.png`. Bản Sunwin là `LightBombs`
(`Games.TienLen/LightBombs/LightBombsRules.cs`, tách ở bước 1). Đếm lá, chặt, kết thúc ván là thuật toán chung của họ
(`CardCountSettlement`); mỗi bản chỉ khác bảng số và vài lựa chọn luật (`TienLenRules`).

### 10.1 So với Sunwin

| Điều | Hitclub/Go88 [MÃ] `Help/luatCHoiTldl.png` (trừ chỗ ghi khác) | Sunwin (`LightBombs`) | Kết luận |
|---|---|---|---|
| Số người, số lá | 2–4 người, 13 lá | `Deal.cs:33-38` | KHỚP |
| Thứ tự lá, chất | 3 < 4 < … < A < 2; cơ > rô > chuồn > bích | `Card.cs` | KHỚP |
| Chiều lượt | "Lượt chơi sẽ tính theo ngược chiều kim đồng hồ." Client xếp người chơi theo `sit` tăng dần (`T606/GameController.ts:473-477`); người có `sit` kế tiếp mình ngồi ô 1, rồi ô 2, ô 3 (`T736/TLDLController.ts:135-146`, `:236-255`). Ô thứ k dựng tại `listBtnInvitePos[k]` (`T606/GameController.ts:157-159`); bốn nút `pos1`–`pos4` đó trong `subgames/tldl/_frompack/TLDLScene_a1048207.prefab` nằm dưới (y −240), phải (x 590), trên (y 260), trái (x −590) [ĐO]. Dưới → phải → trên → trái là ngược chiều kim đồng hồ | Lượt đi theo số ghế tăng dần (`Round.cs:674-689`, chung cả họ) | KHỚP, với điều kiện nối dây: `sit` gửi client là số ghế của ván, như khung ghế Sunwin (`Platform.Protocol/Tables/TableFrames.cs:357`) |
| Bảng chặt | Ba đôi thông chặt một cây 2 hoặc ba đôi thông nhỏ hơn. Tứ quý chặt 1 cây 2, đôi 2, ba đôi thông, tứ quý nhỏ hơn. Bốn đôi thông chặt một cây 2, đôi 2, ba đôi thông, tứ quý, bốn đôi thông nhỏ hơn | `Combination.cs:152` (`IsChopOf`) | KHỚP |
| Tiền mỗi lá | "Mỗi lá bài là 1 lần tiền cược" | như vậy | KHỚP |
| Heo đỏ / heo đen | 6 / 3 | 6 / 3 (`LightBombsRules.cs:33`, `:36`) | KHỚP |
| Ba đôi thông / tứ quý / bốn đôi thông | **14 / 14 / 18** | 6 / 10 / 10 (`:39-45`) | **KHÁC** |
| Cóng | "Phạt 26 lá + tính thối" | 26 thay cho 13 lá, cộng thối | KHỚP |
| Đút mù 3♠ | "Mỗi lá còn lại x2 + tính thối". Client nhận đút mù khi lá cuối là một lá mã 8: `TLDLController.ts:932` | Đếm lá lần nữa, thối không nhân (`CardCountSettlement`) | KHỚP |
| Cóng gặp đút mù | Ảnh không ghi | 26 + 26 + thối | KHỚP. Ảnh không ghi ⇒ giữ quyết định chủ [CHỦ 2026-12-12] (§10.2) |
| Tới trắng (ăn trắng) | "Mỗi người còn lại sẽ bị phạt 26 lá" | 26, không gì khác | KHỚP |
| Các loại ăn trắng | **11 loại, một danh sách cho mọi ván**: "Sảnh rồng đồng hoa > Sảnh rồng > Đồng hoa > 6 đôi thông > 5 đôi thông > 4 đôi thông có 3 bích > 3 đôi thông có 3 bích > 6 đôi > 2 tứ quý > tứ quý heo > tứ quý 3". Mã `whR` 1–11: `TLDLConstant.ts:89-114` | Hai danh sách: ván đầu bàn (tứ quý 3, ba đôi thông có 3♠), các ván khác (6 loại) (`LightBombsRules.cs:86-103`) | **KHÁC** |
| Đồng hoa | Ảnh không nói theo chất hay theo màu | Theo màu (13 lá đỏ hoặc 13 lá đen) | KHỚP. Ảnh không ghi ⇒ giữ quyết định chủ [CHỦ 2026-12-12]: theo màu (§10.2) |
| Giá chặt | Ảnh không ghi. Client chỉ hiện số server gửi: `fP.mX` trên ghế chặt, `fP.lm` trên ghế bị chặt (`TLDLController.ts:586-597`) | Bằng giá thối của đúng những lá bị chặt | KHỚP. Ảnh không ghi ⇒ giữ quyết định chủ [CHỦ 2026-12-12] (§10.2) |
| Chặt chồng | Ảnh không ghi. Client có khung hoàn tiền `rfu {uid, m, mX}` (`TLDLController.ts:597-602`, `:932-937`); `refundMoney` chỉ hiện số (`:861-863`) | Mỗi lần chặt trả cho người chặt lần đó | **KHÁC**. Ảnh không ghi ⇒ giữ quyết định chủ [CHỦ 2026-12-12]: "A không hoàn" (§10.2) |
| Hai đôi thông cùng bậc | Ảnh không ghi | Lá cao nhất quyết (`Combination.cs`, `Beats`) | Ảnh không ghi ⇒ giữ quyết định chủ [CHỦ 2026-10-09], chung cả họ |
| Phế | Client không ghi | 2% | Ảnh không ghi ⇒ lead chốt 14/12: 2% (theo backend sẵn có; Đếm Lá chưa có số đo riêng) [SUY] |
| Mức giữ | Ảnh không ghi | 100 lá (`LightBombsRules.cs:65-68`) | Hệ quả của các dòng trên: 112 × cược (§10.4) |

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
  - ván tự ghi mỗi lần chặt có phải chặt một lần chặt không: `Chop.ChopsAChop` (`Round.cs:76`), theo `RoundState.OnTableIsAChop`
    (`:189`, gán ở `:546`). Một lượt có tối đa một chuỗi, vì hàng đè hàng luôn là chặt;
  - quyết toán: người nhận mỗi lần chặt là người chặt cuối của chuỗi: `TienLenSettlement.cs:118` (`PayeesOf`, chung cho mọi bản từ
    bước 3). Phần nợ không đổi, mỗi ghế chỉ nợ lá của nó;
  - kết quả ván nói "chặt một lần chặt" thì phải đúng: ghế bị chặt là người chặt ngay trước, và hàng bị chặt chặt được thứ bị chặt
    trước đó. Sai là lỗi của bên gọi, không thành nợ: `TienLenSettlement.cs:204`;
  - số chuyển trên bàn lúc chặt (cho khung 251): `TransferInUnits` (`TienLenSettlement.cs:47`; tên cũ `TransferInCards`). Ghế bị
    chặt chuyển cho người chặt mọi thứ chuỗi đã lấy, kể cả lá của nó; sau mỗi lần chặt, mỗi ghế đang âm đúng giá lá của nó.
- **Chốt so với số đã giữ**: `TienLenSettlement.Settle(outcome, stake, rake, heldPerSeat)` (`TienLenSettlement.cs:23-35`; ở bước 2 là
  một quá tải của `CardCountSettlement.Settle`). Số đã giữ khác `MaximumLoss` của luật ván thì từ chối ở MỌI ván, trước khi tiền
  đi.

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

## 11. Tiến Lên Miền Nam (gid 11) — KHÁC: bản `StakeMultiples`

Client: bundle `tlmnremake` (`subgames/tlmnremake/scripts/T738/`), ảnh luật `Help/luatCHoiTlmn.png`. Khác Sunwin từ gốc:
- Sunwin đếm lá, và ván hết khi người đầu tiên về.
- Miền Nam đánh tới khi đủ hạng, rồi trả tiền theo hạng bằng bội số cược.

Họ Tiến Lên nhận thêm thuật toán thứ hai: kết thúc ván `RoundEnding.AllPlaced`, quyết toán `PlaceSettlement`. Phần chung giữ
nguyên: lá, bộ, bảng chặt, giá chặt bằng giá thối, chặt chồng. Bản chỉ mang bảng số và vài lựa chọn luật.

### 11.1 So với Sunwin

Một **h** là nửa cược, đơn vị tiền của bản này.

| Điều | Hitclub/Go88 [MÃ] `Help/luatCHoiTlmn.png` (trừ chỗ ghi khác) | Sunwin (`LightBombs`) | Kết luận |
|---|---|---|---|
| Số người, số lá, thứ tự lá, chiều lượt, bảng chặt | Như §10.1. Ô ghế và cách xếp giống hệt Đếm Lá (`T738/TLMNRemakeController.ts:144-155`, `:245-265`; `subgames/tlmnremake/_frompack/TLMNRemakeScene_5ed96a79.prefab`) [ĐO] | Như §10.1 | KHỚP |
| Kết thúc ván | Ảnh không ghi. Client chơi tiếp sau người về và hiện hạng (`TLMNRemakeController.ts:634-657`) | Người đầu tiên về là hết ván | **KHÁC**. Ảnh không ghi (ảnh Miền Nam không có câu "Ván bài kết thúc khi trong bàn có 1 người đánh hết bài" của ảnh Đếm Lá) ⇒ giữ quyết định chủ [CHỦ 2026-12-12]: đánh tới khi đủ hạng (§11.2) |
| Đơn vị tiền | "1 lần tiền cược", "1/2 lần tiền cược": bội số cược, nhỏ nhất nửa cược | Mỗi lá một cược | **KHÁC**: đơn vị là nửa cược, cược phải chẵn |
| Heo đỏ / heo đen | "Heo đỏ: 1 lần tiền cược. Heo đen: 1/2 lần tiền cược." = 2h / 1h | 6 / 3 lá | **KHÁC** |
| Ba đôi thông / tứ quý / bốn đôi thông | "Ba Đôi Thông: 3/2 lần tiền cược. Tứ Quý: 3 lần tiền cược. Bốn Đôi Thông: 3 lần tiền cược." = 3h / 6h / 6h | 6 / 10 / 10 lá | **KHÁC** |
| Tiền hạng | Ảnh không ghi | Không có hạng: người thua trả theo số lá còn lại | **KHÁC**. Ảnh không ghi ⇒ giữ quyết định chủ [CHỦ 2026-12-12, 2026-12-13]: bảng §11.2, thối của bét trả người về ngay trên nó |
| Cóng | "Cóng: Thua 2 lần tiền cược + tính thối heo, Tứ Quý, Đôi Thông (nếu có)." | 26 lá thay cho 13, cộng thối | **KHÁC**: 4h + thối, theo ảnh. Ai nhận, lúc nào: ảnh không ghi ⇒ giữ quyết định chủ [CHỦ 2026-12-13]: trả nhất, bị loại ngay lúc nhất về, khoản này thay khoản hạng |
| Đút 3♠ | Ảnh không ghi. Client hiện hiệu ứng đút mù khi `fP.wT == 1`, hoặc khi nhất về bằng một lá mã 8 (`:639`, `:1066`) | Đếm lá lần nữa, thối không nhân | **KHÁC**. Ảnh không ghi ⇒ giữ quyết định chủ [CHỦ 2026-12-12]: khoản trả nhất ×2, thối không nhân |
| Tới trắng | "Tới trắng: Mỗi người còn lại sẽ bị thua 2 lần tiền cược. Tính thối heo, Tứ quý, Đôi thông (nếu có)." | 26 lá, không thối | **KHÁC**: 4h + thối 13 lá |
| Các loại ăn trắng | 11 loại, một danh sách cho mọi ván, cùng thứ tự với Đếm Lá (§10.1) | Hai danh sách (ván đầu bàn, các ván khác) | **KHÁC**; dùng danh sách của `HeavyBombs` |
| 4 đôi thông mở vòng | "Lưu ý: 4 Đôi Thông không vô vòng tự do." Chỉ ảnh Miền Nam có câu này | Được | **KHÁC**: bị từ chối khi mở vòng, vẫn được dùng để chặt |
| Giá chặt | Ảnh không ghi | Bằng giá thối | KHỚP. Ảnh không ghi ⇒ giữ quyết định chủ [CHỦ 2026-12-12] |
| Chặt chồng | Ảnh không ghi; client có khung `rfu` (`:610-613`, `:1066-1069`) | Mỗi lần chặt trả người chặt lần đó | **KHÁC**. Ảnh không ghi ⇒ giữ quyết định chủ [CHỦ 2026-12-13]: "A không hoàn", như Đếm Lá (§10.2) |
| Chặt nước cuối của người về | Ảnh không ghi | Không xảy ra: nước về kết thúc ván | **KHÁC**. Ảnh không ghi ⇒ giữ quyết định chủ [CHỦ 2026-12-13]: được chặt, người về vẫn trả |
| Phế | Client không ghi | 2% | Ảnh không ghi ⇒ lead chốt 14/12: 2% (theo backend sẵn có; số đo hệ cũ ở bàn Miền Nam Go88, §10.1). Chỉ thu trên tiền cuối ván mỗi ghế được trả, làm tròn xuống từng ghế; tiền chặt không thu phế |
| Mức giữ | Ảnh không ghi | 100 lá (`LightBombsRules.cs:65-68`) | Hệ quả của các dòng trên: 16 × cược (§11.4) |

### 11.2 Câu trả lời của chủ dự án [CHỦ]

Bảng tiền hạng: Sunwin không có hạng, ảnh Go88 không ghi, số đo của hệ cũ chỉ có bàn 2 người. Chủ giao agent đề xuất theo luật
dân gian ("cần bạn quyết sao hợp lý đúng luật dân gian", 2026-12-12). Agent trình bảng dưới đây. Chủ chọn **"Thối trả người
trên liền kề"**, tức "Như bảng, riêng điểm 4: thối của bét trả cho người về ngay trên mình (ba, hoặc nhì ở bàn 3)".

Bảng, nguyên văn (1× = một lần tiền cược):

> 1. Đánh tiếp tới khi còn 1 người cầm bài. Hạng = thứ tự hết bài; người cuối = bét.
> 2. Tiền hạng: nhất ăn bét 1×. Bàn 4: thêm nhì ăn ba 1×. Bàn 3: nhì hòa. (Bàn 2: bét trả nhất 1× = đúng số đo cũ.)
> 3. Cóng: lúc nhất về, ai chưa ra lá nào là cóng, bị loại ngay, trả NHẤT 2× + thối (thay khoản hạng của mình). Người không
>    cóng đánh tiếp, xếp hạng với nhau.
> 4. Thối: chỉ người về bét (còn bài lúc hết ván), trả NHẤT: heo đỏ 1×, heo đen ½×, 3 đôi thông 1,5×, tứ quý 3×, 4 đôi thông 3×.
> 5. Đút 3♠ (nhất về bằng 3♠): mọi khoản trả NHẤT nhân đôi phần gốc (bét 2×, cóng 4×), thối không nhân; nhì ăn ba không đổi.
> 6. Tới trắng: ván dừng ngay, mỗi người còn lại trả 2× + thối; không xếp hạng.
> 7. Chặt: trả ngay, giá = giá thối. Chặt chồng: người bị chặt cuối gánh hết.
> 8. 4 đôi thông không được mở vòng mới.
> 9. Phế 2% trên phần thắng (đã đo).

Hai điểm đã đổi sau đó:
- **Điểm 4**: thối của bét trả cho người về ngay trên nó, không trả nhất (câu chọn ở trên).
- **Điểm 7**: chặt chồng theo "A không hoàn", như Đếm Lá (2026-12-13, bảng dưới).

Các câu trả lời khác:

| Ngày | Câu hỏi | Trả lời |
|---|---|---|
| 2026-12-12 | Miền Nam đánh tiếp sau người về hay dừng | "Đánh tiếp đến khi đủ hạng" |
| 2026-12-12 | Giá chặt ở Miền Nam | "Bằng giá thối" |
| 2026-12-12 | Đút 3♠ ở Miền Nam | "Nhân đôi tiền thua" |
| 2026-12-12 | Ăn trắng có 3♠ tính ở ván nào | "Mọi ván" |
| 2026-12-13 | Chặt chồng ở Miền Nam | "A không hoàn, như Đếm Lá" |
| 2026-12-13 | Nước cuối của người về có bị chặt không | "Được chặt, người về vẫn trả" |
| 2026-12-13 | Bàn 4: A nhất, B nhì, C còn bài, D cóng — ai bét, ai ba | "D bét, C ba" |
| 2026-12-13 | Cóng bị loại ngay lúc nhất về, hay đánh tiếp (client vẫn đếm ghế cóng là còn bài, §7) | "Loại ngay, như bảng 12/12" |
| 2026-12-13 | Qua lead cổng, cho hai câu luật Tiến Lên trên | "2 câu luật tiến lên chọn theo bạn đề xuất" |

Đút 3♠ có hai câu trả lời. Ta làm theo **điểm 5 của bảng**: chỉ khoản trả nhất nhân đôi, thối không nhân, ba trả nhì không đổi. Câu
"Nhân đôi tiền thua" rộng hơn, nhưng điểm 5 trả lời sau và nói rõ từng khoản.

Luật đã chốt, tính bằng h:
- **Ván có đánh**:
  - bét (không phải ghế cóng) trả nhất 2h, đút thì 4h. Thối của nó trả cho người về ngay trên nó;
  - mỗi ghế cóng trả nhất 4h + thối 13 lá, đút thì 8h + thối. Khoản này thay khoản hạng của nó. Ghế cóng nằm dưới mọi hạng, nên
    bàn có ghế cóng thì không có bét nào khác và không ai trả thối khác ("D bét, C ba");
  - bàn 4: ba trả nhì 2h, không nhân đút, trừ khi ba là ghế cóng. Bàn 3: nhì hoà.
- **Tới trắng**: mỗi ghế còn lại trả 4h + thối 13 lá; không xếp hạng.
- **Thối**: heo đỏ 2h, heo đen 1h, 3 đôi thông 3h, tứ quý 6h, 4 đôi thông 6h. Cách tách hàng là `CostliestBombs` của họ; câu A5
  ở §8.
- **Chặt**: giá = giá thối của đúng những lá bị chặt. Không nhân đút, không thu phế. Chặt chồng "A không hoàn". Nước cuối của
  người về vẫn bị chặt được.
- **Phế**: 2% trên tiền cuối ván mỗi ghế được trả (tiền hạng + thối), làm tròn xuống từng ghế.

Ví dụ, bàn 1.000, 4 người (test `A_round_of_four_is_played_until_every_place_is_taken`): ghế 0 nhất, ghế 3 nhì, ghế 1 ba, ghế 2 bét
còn 2♦.

| | Ghế 0 (nhất) | Ghế 3 (nhì) | Ghế 1 (ba) | Ghế 2 (bét) |
|---|---|---|---|---|
| Bét trả nhất 2h | +1.000 | | | −1.000 |
| Thối 2♦ (2h) của bét, trả người trên liền kề | | | +1.000 | −1.000 |
| Ba trả nhì 2h | | +1.000 | −1.000 | |
| Phế 2% trên tiền được trả | −20 | −20 | −20 | |
| Ròng | **+980** | **+980** | **−20** | **−2.000** |

Ở bàn 74, phế làm tròn xuống TỪNG ghế: mỗi ghế được trả 74 đóng 1, cả bàn 3; tính gộp thì 2% của 222 là 4.

### 11.3 Luật thuần đã viết [MÃ]

- **Bản**: `Games.TienLen/StakeMultiples/StakeMultiplesRules.cs`.
  - Giá, nguyên văn ảnh trong chú thích: `:23-48`. Phế: `:54`. Mức giữ: `:66-69`.
  - `Rules` (`:96-99`): 11 loại ăn trắng của `HeavyBombs`, chặt chồng `LastChopper`, `FourPairStraightMayLead = false`.
- **Đơn vị tiền của họ** (theo hướng A lead chung chọn):
  - `TienLenPrices` (mới, trừu tượng): giá tính bằng đơn vị, `UnitsPerStake` là 1 hoặc 2. Đổi đơn vị ra tiền ở MỘT chỗ:
    `AmountOf` (`TienLenPrices.cs:73-78`), qua `TienLenRules.AmountOf`;
  - `CardCountPrices` (một lá = một đơn vị = một cược) và `PlacePrices` (một đơn vị = nửa cược) kế thừa nó;
  - đổi tên theo đơn vị: `Chop.PriceInUnits`, `TienLenSettlement.TransferInUnits`, `SettlementLine.Units`,
    `SeatSettlement.OwedInUnits`.
- **Kết thúc ván**: `RoundEnding` (`TienLenRules.cs:26-41`): `FirstOut = 1` (Sunwin, Đếm Lá), `AllPlaced = 2` (Miền Nam).
  - Suy từ bảng giá (`TienLenPrices.cs:58`), nên không dựng được luật đếm lá mà đánh tới đủ hạng, hay ngược lại.
  - Không đặt tên `RoundEnd`: `Platform.GameHost.Tables.RoundEnd` đã có (`Tables/Abstractions/TableGame.cs:404`), và
    `TienLenRound.cs` dùng cả hai namespace.
- **Ván đánh tới đủ hạng** (`Round.cs`):
  - ghế hết bài lấy hạng kế tiếp và rời ván: `TakeLastCards` (`:590`), sự kiện `PlaceTaken` (`:302`);
  - lần về đầu tiên, các ghế còn 13 lá bị loại (cóng): `:595`, sự kiện `NeverPlayedOut` (`:317`);
  - ván hết khi còn tối đa một ghế đang chơi. `RoundOutcome.Places` (`:121`) là thứ tự về, người còn bài đứng cuối (`:603`);
    `RoundOutcome.NeverPlayed` (`:127`) là các ghế cóng;
  - `FinishingPlay` là nước về của NHẤT (`:593`): nó quyết đút 3♠;
  - lượt bỏ qua ghế đã bỏ lượt, đã về hay bị loại (`NextSeatInTrick`, `:675`; `Plays`, `:669`);
  - không ai còn đỡ được nước vừa đánh thì dọn bàn ngay: người đánh dẫn lại, hoặc ghế kế tiếp còn chơi nếu người đánh vừa về
    (`TrickReset`);
  - mọi người bỏ lượt: người thắng vòng dẫn, hoặc ghế kế tiếp còn chơi nếu nó đã về (`:654`, `NextPlayingSeat` `:690`).
- **4 đôi thông không mở vòng**: `TienLenRules.FourPairStraightMayLead` (`TienLenRules.cs:86`, mặc định `true`). Bị từ chối với
  `MoveRefusal.FourPairStraightLead = 11` (`Round.cs:42`, kiểm ở `:453`); dùng để chặt thì vẫn được.
- **Quyết toán theo hạng**: `Games.TienLen/PlaceSettlement.cs`.
  - Các khoản trả: `BillsOf` (`:90-145`). Phế từng ghế, chỉ trên tiền cuối ván: `:67-71`.
  - Chốt giữ: `:81`, không ghế nào nợ quá `MaximumBillInUnits`.
  - Kiểm hình dạng kết quả ván: `RequirePlaces` (`:147-202`).
  - Giá: `Games.TienLen/PlacePrices.cs`.
- **Phần chung của hai thuật toán**: `Games.TienLen/TienLenSettlement.cs`.
  - Quyết toán có chốt so số đã giữ: `Settle(outcome, stake, rake, heldPerSeat)` (`:23-35`).
  - Số chuyển trên bàn lúc chặt: `TransferInUnits` (`:47`).
  - Người nhận chuỗi chặt: `PayeesOf` (`:118`). Kiểm chặt: `RequireChops` (`:172`).
- **Hành vi đếm lá không đổi**: Sunwin và Đếm Lá vẫn `FirstOut`, đường cũ trong `Round.cs` giữ nguyên. Kiểm bằng bản ghi vàng
  (§11.5).

### 11.4 Chứng minh mức giữ 16 cược

- Mức giữ lúc chia = `MaximumBillInUnits` = **32h = 16 × cược**, cho 2, 3 và 4 người.
- Lập luận theo thứ một ghế có thể nợ (`StakeMultiplesMaximumLossTests`). T là thối lớn nhất của một tay 13 lá:
  - ghế cóng chưa đánh lá nào, nên chưa bị chặt: 4, thêm 4 nếu đút, cộng thối 13 lá ⇒ 8 + T;
  - bét đã đánh: 2, thêm 2 nếu đút, cộng thối và nợ chặt ⇒ tối đa 4 + T. Lá còn trên tay và lá đã bị chặt cộng lại không bao giờ
    đắt hơn cả tay (phép (A) của §10.4);
  - ba ở bàn 4: 2 cộng nợ chặt; ghế khác: nợ chặt ⇒ tối đa T + 2;
  - người thua khi có tới trắng: 4 cộng thối 13 lá, chưa bị chặt ⇒ 4 + T.
- **T = 24**: bốn heo (hai đỏ, hai đen, thành một tứ quý) và hai tứ quý nữa: 4 + 2 + 3 × 6.
  - Bộ duyệt `CardCountWalk` tính thối bằng thuật toán đếm lá, nên chạy trên một **bảng song sinh**: bảng đếm lá có đúng giá heo
    và hàng của Miền Nam (`ThoiTwin`). Kết quả về thối và chặt không phụ thuộc phần còn lại của bảng.
  - Kiểm bằng cách so từng giá: bảng song sinh trùng `StakeMultiplesRules.Prices`, và mọi bộ chặt được đều có giá đúng bằng thối
    của nó.
  - Đo trên 12.737.207 kiểu bài: T = 24, đạt ở tay bốn heo và ba tứ quý [ĐO].
  - Phép (A) đúng trên 49.149.194 cặp (kiểu bài, họ thứ bị chặt); phép (M) đúng trên 90.376.636 phép [ĐO].
- **Đạt đúng 32 bằng ván chơi từ lúc chia**, ở 2, 3 và 4 người (tắt ăn trắng):
  - ghế 0 đánh từng lá một, từ cao xuống; các ghế khác bỏ lượt; lá cuối của ghế 0 là 3♠ (đút);
  - ghế 1 cầm 2♠ 2♣ 2♦ 2♥ K K K K A A A A 9♦, cóng;
  - ghế 1 nợ: cóng 4 + đút 4 + hai heo đỏ 4 + hai heo đen 2 + ba tứ quý 18 = 32.
- **Với 11 loại ăn trắng** (luật thật):
  - Thối lớn nhất của một tay KHÔNG ăn trắng là T' = **11**: một heo đỏ, ba đôi thông, một tứ quý. Đó là năm đôi, thiếu một đôi
    để thành "6 đôi".
  - Nên ván có đánh tính tối đa 8 + 11 = **19h**; một ván theo luật thật đạt đúng 19.
  - Khoản lớn nhất khi đó là của người thua tới trắng, vì tay của nó có thể là gì cũng được: 4 + 24 = **28h**. Ví dụ: ghế 1 cầm
    2222 KKKK AAAA, tự nó cũng là một loại ăn trắng; ghế 0 có ba đôi thông chứa 3♠, xếp trên.
  - Mức giữ vẫn 32: không dựa vào danh sách ăn trắng.
- **Trần cược an toàn JavaScript**: cược phải chẵn và ≤ ⌊(2⁵³ − 1) / (16 × (số người − 1))⌋, làm tròn xuống số chẵn. Ở bàn 4 là
  1/48 của 2⁵³ − 1, vì người thắng nhận tối đa 3 × 16 cược. Quá trần hay cược lẻ thì `MaximumLoss` và `Settle` đều từ chối.

### 11.5 Kiểm chứng

- **Test mới** (`backend/tests/Games.TienLen.Tests/`):
  - `StakeMultiplesTests`, 15 test:
    - bảng số khớp ảnh; hai bản đếm lá vẫn `FirstOut` và được mở vòng bằng 4 đôi thông;
    - mở vòng bằng 4 đôi thông bị từ chối, chặt thì được;
    - ván 4 người tới đủ hạng (ví dụ §11.2), có phế làm tròn từng ghế;
    - đút; một ghế cóng; hai ghế cóng ở bàn 4; bàn 3; bàn 2;
    - tới trắng ở 2, 3, 4 người;
    - nước về bị chặt rồi chặt chồng: số chuyển 8h, người về vẫn trả;
    - cược chẵn, chốt so số đã giữ, từ chối kết quả của thuật toán kia;
    - chốt giữ: mức 9 thì qua, mức 8 thì "Seat 1 owes 9 units".
  - `StakeMultiplesMaximumLossTests`, 10 test: chứng minh §11.4.
  - `PlacePropertyTests`, test tính chất: 1.500 ván cho mỗi bàn 2, 3, 4 người.
    - Bài ngẫu nhiên hoặc có gài hàng. Một phần tư số ván chạy luật thật, còn lại tắt ăn trắng.
    - Ghế có nhiều kiểu chơi: hay bỏ lượt, giữ heo tới cuối, giữ hàng để chặt. Ghế nào chặt được nước về thì luôn chặt.
    - Phép kiểm tự dựng lại từ nước đi, không dùng mã của ván hay mã quyết toán: lượt, hạng, ghế cóng, tiền theo bảng của chủ
      (hằng số viết lại riêng).
    - Mỗi tình huống phải gặp đủ số lần tối thiểu, khoảng nửa số đếm được: cóng 0 / 1 / 2 / 3 ghế, đút, chặt chồng, 4 đôi thông bị
      từ chối, người về được dọn bàn, không ai đỡ được, nước về bị chặt, tới trắng.
  - `FirstOutGoldenTests`: **bản ghi vàng** của 1.350 ván đếm lá, mỗi ván một dòng băm (sự kiện, kết quả, quyết toán).
    - Tệp `TestData/first-out-golden.txt`, sha256 `afefdaa51240b54cf6242f6191b05f5df571f8aae86eb18c2430db0c1ce19bb8`.
    - Sinh ở `a249b448`, TRƯỚC mọi sửa mã của bước này. Qua đổi đơn vị và ván `AllPlaced`, tệp không đổi một byte và test vẫn xanh.
  - `TienLenMoneyCorpusTests` (GameHost): mọi khung 251 giờ đọc từ BYTE ở cả hai mã hoá, JSON và MessagePack. Số chặt `fP.mX` phải
    bằng nhau ở hai mã hoá. Đếm được 645 số chặt = 967 lần chặt − 322 lần chặt kết thúc ván (lần đó không có khung 251).
- **Test cũ**: chỉ đổi tên theo đơn vị (`Cards` → `Units`). Kỳ vọng duy nhất đổi là câu thông báo của `ChopMoneyTests`: "cards" →
  "units".
- **Bộ chạy**:
  - `dotnet build Platform.slnx --no-incremental`: 0 cảnh báo;
  - `Games.TienLen.Tests` 467/467;
  - `Platform.GameHost.Tests` namespace TienLen 80/80; TableGameFit + SteerableGames 20/20;
  - `Platform.Architecture.Tests` 85/85;
  - `tools/doc_refs.py` OK.
- **Đột biến**. Mỗi phép: ghi tệp đột biến, build `--no-incremental`, chạy các lớp liên quan. Khôi phục bằng ghi tệp MỚI, so khớp
  từng byte với bản sao trước đột biến, rồi chạy lại xanh trên build `--no-incremental`. Đều ĐỎ:

  | # | Đột biến | Đỏ |
  |---|---|---|
  | M-codec | `WireCodec.Write` đổi khoá `mX` thành `mx`, chỉ ở MessagePack | `TienLenMoneyCorpusTests` (Expected 6000, Actual null) |
  | M-fo1 | Mọi lần về đều đi đường `AllPlaced` | `FirstOutGoldenTests` |
  | M-fo2 | Mọi người bỏ lượt: luôn trao lượt dẫn cho ghế kế tiếp, không cho người thắng vòng | `FirstOutGoldenTests` (dòng 1: băm `0bf78dec354634ba` → `acb65dc3b714e397`) |
  | M1 | Mức giữ 32 → 31 | 8/25 |
  | M2 | Bỏ chốt giữ của `PlaceSettlement` | 1/15 |
  | M3 | Bỏ chốt so số đã giữ | 1/15 |
  | M4 | Bét trả 2h → 4h | 10/18 |
  | M5 | Đút không nhân đôi | 6/18 |
  | M6 | Ba trả nhì cả thối | 2/18 |
  | M7 | Thối của bét trả nhất thay vì người trên liền kề | 6/18 |
  | M8 | Ghế cóng không thay khoản hạng (bét vẫn trả) | 5/18 |
  | M9 | Bàn 3 cũng có ba trả nhì | 3/18 |
  | M10 | Chỉ thu phế của nhất | 7/18 |
  | M11 | Cho mở vòng bằng 4 đôi thông | 4/18 |
  | M12 | Đảo cờ `FourPairStraightMayLead` | 1/15 |
  | M13 | Không loại ghế cóng | 8/18 |
  | M14 | Người thắng vòng đã về vẫn giữ lượt dẫn | 4/18 |
  | M15 | Ghế cóng vẫn được đỡ | 2/18 |
  | M16 | Không ai đỡ được: ghế kế tiếp dẫn thay người vừa đánh | 2/3 (`PlacePropertyTests`) |
  | M17 | Tới trắng không tính thối | 6/18 |
  | M18 | Miền Nam trả chuỗi cho từng người chặt | 1/15 |
  | M19 | Đút đọc từ nước về của ghế về sau cùng | 3/18 |
  | M20 | Ghế còn bài không có hạng | 11/18 |

  Mẫu số: 15 = `StakeMultiplesTests`; 18 = thêm 3 ván tính chất; 25 = `StakeMultiplesTests` và `StakeMultiplesMaximumLossTests`.

## 12. Sâm Lốc (gid 2) — KHÁC: cần một bản mới

Nguồn:
- **Client**: bundle `samlocremake` (`subgames/samlocremake/scripts/T669/`, `T670/`), ảnh luật `Help/luatCHoiSam.png`.
- **Hitclub**: cùng ảnh, trùng từng byte. Mã giống hệt sau khi chuẩn hoá `T###`, trừ một dòng hiển thị: `this.isDealCard = true` ở
  `SamLocRemakeController.ts:516` của Hitclub [ĐO].
- **Bản Sunwin**: họ `Games.SamLoc`, luật S1–S13 ([`../THIET-KE-SAM-LOC.md`](../THIET-KE-SAM-LOC.md) §2), ảnh Sunwin
  `Client/assets/base-tableview/data/sprites/luatchoi/lc_sam.png`.
- **Bắt gói Sâm Go88 của hệ cũ** (2026-09-24, client đời trước `samloc`): `_ke-thua/tai-lieu-cu/GO88-SAMLOC-HOP-DONG.md`. Dùng nhãn
  của tệp đó. Bảng chặt §8.1 của nó đã được đọc lại trên mã client hiện tại.
- **Nguồn từng luật theo ảnh** (soát 2026-12-14): §12.8.

### 12.1 Luật đánh

| Điều | Hitclub/Go88 [MÃ] | Sunwin (`Games.SamLoc`) | Kết luận |
|---|---|---|---|
| Số người, số lá | Lưới phòng 5 ghế và 2 ghế (bắt gói cũ §9) | 2–5 người, 10 lá | KHỚP |
| Chất | Không bao giờ quyết định: đè phải hơn bậc (`T669/SamLocRemakeGetCardsHeigherHelper.ts:105`, `:127`; nhánh so chất là mã chết) | `Combination.cs:124-139` | KHỚP. Ảnh không ghi riêng cho Sâm ⇒ lead chốt 14/12 theo client (§12.8, L2) |
| Sảnh | A-2-3, 2-3-4 … Q-K-A; không có K-A-2; cùng độ dài, so lá thấp nhất (`T669/SamLocRemakeCardsTypeHelper.ts:17-35`, `GetCardsHeigherHelper.ts:34-97`) | Như vậy (`Combination.cs:28`, `:174`) | KHỚP |
| **Đôi thông** | Có ba đôi thông và bốn đôi thông (`T670/SamLocRemakeConstant.ts:128-136`, `CardsTypeHelper.ts:45-58`); client chạy hiệu ứng chặt khi đánh chúng (`T670/SamLocRemakeController.ts:776-800`). Ảnh: "Tương tự như Tiến lên đếm lá …" | Không có | **KHÁC** |
| **Bảng chặt** | `T669/SamLocRemakeRecommendCardsHelper.ts:6-62`: lá 2 lẻ chỉ bị tứ quý chặt; **đôi 2 không gì đè được**; tứ quý bị tứ quý lớn hơn hoặc **bốn đôi thông bất kỳ** chặt; ba đôi thông bị ba đôi thông lớn hơn, bốn đôi thông bất kỳ, tứ quý bất kỳ chặt; bốn đôi thông chỉ bị bốn đôi thông lớn hơn chặt. Ảnh: "Tứ quý chỉ có thể chặt 1 quân 2" | Tứ quý chặt lá 2; **hai tứ quý chặt đôi 2**; tứ quý lớn đè tứ quý nhỏ (`Combination.cs:124-148`) | **KHÁC**. Bản Go88 theo client; phần ảnh không ghi riêng cho Sâm ⇒ lead chốt 14/12 (§12.8, L1) |
| Nước client cho bấm | Client bôi đen mọi lá không nằm trong gợi ý và tắt nút Đánh (`Controller.ts:734-750`), nên server phải nhận MỌI nước client gợi ý | — | Ràng buộc cho bản mới |
| Hai tứ quý | Không phải một bộ: tám lá ấy không thành loại nào (`RecommendCardsHelper.ts:63-65`) | Một bộ, chặt đôi 2, không được mở vòng (S12) | **KHÁC** |
| Đôi thông có lá 2 | Lúc mở vòng, client nhận K-K-A-A-2-2 và Q-Q-K-K-A-A-2-2, vì `forEach … return false` không có tác dụng (`CardsTypeHelper.ts:45-58`). Ba đôi thông có đôi 2 trên cùng không bao giờ được gợi ý để đè (`GetCardsHeigherHelper.ts:169`). **Bốn đôi thông thì CÓ**: `getHigherFourPairs` không loại lá 2 (`:192-219`), nên Q-Q-K-K-A-A-2-2 được gợi ý để đè bốn đôi thông thấp hơn, chặt tứ quý, chặt ba đôi thông (bản trước của dòng này chỉ đọc `:169`, nói sai) | — | Đôi thông được chứa 2, 2 đứng sau A, không vòng qua 3: theo client [CHỦ 2026-12-13] (§12.5) |
| Ăn trắng | 6 loại `wcr` 1–6: Đồng Hoa, Tứ Quý 2, Ba Xám, Năm Đôi, Sảnh Rồng, Sảnh Rồng Đồng Hoa (`Constant.ts:103-111`). Client chỉ hiện, không tự tính | Cùng 6 loại, cùng mã (`InstantWin.cs:12-28`) | KHỚP theo tên và mã |
| Bốn đôi thông chặt tứ quý | Chặt được tứ quý BẤT KỲ. Hàm gợi ý truyền `{n: 3, s: 1}` chữ thường mà hàm nhận đọc `N`/`S` (`RecommendCardsHelper.ts:57-62`), nên phép so bậc luôn sai và bỏ qua. Bắt gói cũ gọi đây là lỗi client; nhưng nó trùng luật dân gian Tiến Lên "4 đôi thông chặt tứ quý" | — | Làm theo client: server phải nhận nước client cho bấm |

### 12.2 Luật tiền

| Điều | Hitclub/Go88: ảnh, nguyên văn | Sunwin (S#) | Kết luận |
|---|---|---|---|
| Đơn vị | "Mỗi lá bài được tính bằng 1 lần tiền cược" | lá × cược | KHỚP |
| Ăn trắng | "Ăn Trắng: Ăn mỗi người chơi còn lại 20 lần tiền cược." | S9: 20 | KHỚP |
| Báo Sâm | "Báo Sâm : Ăn mỗi người chơi 20 lần tiền cược (Không phạt thêm 2 và hàng)" | S1, S11 | KHỚP |
| Báo Sâm bị chặn | "Báo Sâm thất bại: Phạt 20 lần tiền cược x số người chơi." | S2: người báo trả người chặn 20 × (n − 1) | KHỚP. Bắt gói cũ trên máy chủ Go88, client `samloc`, bàn 2 người cược 1.000: người báo trả 20.000 = 20 × cược (§6.1 ván 2, §6.2 của tệp đó) [ĐO], nên "số người chơi" là số người còn lại. Lead chốt 14/12 (§12.8, L5) |
| Thắng thường | "Thắng bình thường: Số lá còn lại X Mức cược (Tính 2 và Tứ Quý nếu có)" | S3 + S4: số lá còn, mỗi lá 2 thêm 10. Không tính tứ quý | **KHÁC**: tứ quý tính 10 lá thay cho bốn lá; heo tính 10 thay cho lá đó [CHỦ 2026-12-13] (§12.5) |
| Heo còn trên tay | "Heo: Thua 10 lần tiền cược cho 1 con." | S4: 10 CỘNG THÊM vào lá đó (11 mỗi con) | **KHÁC**: 10 thay cho lá đó [CHỦ 2026-12-13] (§12.5). Bắt gói cũ: còn 9 lá có 2♣, bàn 100, trả 1.800 (§6.1 của tệp đó) [ĐO]. "10 thay cho lá đó" cho (8 + 10) × 100 = 1.800; S4 cho 1.900 |
| Cóng | "Cóng: Phạt 15 lần tiền cược (Tính 2 và Tứ Quý nếu có)." | S5: 15 + 10 mỗi lá 2 | **KHÁC**: thêm 10 mỗi tứ quý; mỗi heo cũng 10 cộng vào 15 [CHỦ 2026-12-13] (§12.5) |
| Tứ quý chặt 2 | "Tứ Quý chặt 2 : Thua 10 lần tiền cược." | S8: 10 mỗi lá 2, cả đôi 2 | KHỚP với lá 2 lẻ; ở Go88 đôi 2 không bị chặt |
| Về bằng 2 | "Thối 2 (Về bằng quân 2): thua 15 lần tiền cược." | S6: người về trả mỗi người khác 15 | KHỚP. Ảnh không ghi trả ai, mấy người ⇒ lead chốt 14/12: như S6 (§12.8, L3) |
| Báo 1 | "Khi người chơi còn 1 lá bài trên tay sẽ "Báo 1", những người còn lại không ra lá bài lớn nhất mình có để chặn người "Báo 1" về, sẽ bị phạt, đền tiền cho những người chơi khác." Không ghi số. Client có dấu `DEN` = 3 (`Constant.ts:186`) | S7: chỉ người giữ cửa (ghế liền trước), hai trường hợp, trả người về 15 × số người thua; ảnh Sunwin: "bị bắt đền 15 lá" | Như Sunwin S7 [CHỦ 2026-12-13] (§12.5). Ảnh không trái, lead chốt 14/12 (§12.8, L4) |
| Hàng chặt hàng, chặt chồng | Ảnh không ghi. Client có khung hoàn tiền `rfu` ở lượt đánh và cuối ván (`Controller.ts:625-628`, `:967-970`) | S8: tứ quý đè tứ quý không có tiền | Như Đếm Lá: giá chặt = giá thối, "A không hoàn", không `rfu` [CHỦ 2026-12-13] (§12.5) |
| Phế | Client không ghi. Bắt gói cũ: 2%, chỉ thu bên thắng, làm tròn xuống, khớp 4/4 mẫu (§6.2 của tệp đó) [ĐO] | S13: 2% | KHỚP |
| Mức giữ | Bắt gói cũ: `guaranteed_gold` = 45 × cược ở bàn 2 ghế (§6.5 của tệp đó) [ĐO] | 45 lá ở 2 người | KHỚP ở bàn 2 với Sunwin. Bản mới: 55 / 70 / 85 / 100 lá cho 2–5 người, vì heo và tứ quý tính 10 lá (§12.6); khác số đo cũ ở bàn 2 (số dư tối thiểu vào bàn 2002: §7) |

### 12.3 Việc phải làm

Sâm Go88 là một **bản mới** của họ `SamLoc`: khác bảng chặt (có đôi thông, đôi 2 không bị chặt, không có hai tứ quý) và khác tiền. Giống
Tiến Lên, chia hai bước (plan gửi lead cổng, chờ duyệt):
1. Tách luật Sunwin khỏi tầng họ thành một bản, không đổi hành vi. Luật của một ván (bảng chặt, bảng giá, mức giữ) đi theo ván, như
   `TienLenRules`. Chứng minh không đổi bằng một bản ghi vàng sinh TRƯỚC khi sửa mã.
2. Bản Go88: đôi thông, bảng chặt của client, tiền theo câu trả lời của chủ (§12.5); chứng minh lại mức giữ; test tính chất; đột biến ở chỗ tiền.

Lead cổng duyệt plan 2026-12-13, kèm 6 điều kiện. Tên bản: `FoursOnly` (Sunwin), `PairStraights` (Go88). Bước 2 còn ba điều kiện:
- test đối chứng: luật nhận MỌI nước client gợi ý;
- chiều ngược lại: nước client cho bấm mà luật từ chối (A10 sửa lại: đôi thông có 2 hợp lệ, nên chỗ này chỉ còn các nước khác nếu đối chứng tìm ra) có `MoveRefusal` riêng, ánh xạ ra
  mã lỗi như `FourPairStraightLead`;
- não bot (`BaselineBrain`, `HumanPlay`, `HandAnalysis`, `SightSearch`, `ExpertBrain`) nhận luật của ván (`state.Rules`) thay cho
  `FoursOnlyRules` ghi cứng, và trang xem lại (`CardReplays`) chọn luật theo gid (lead cổng, lúc soát bước 1, 2026-12-13).

### 12.4 Bước 1 — luật Sunwin thành bản `FoursOnly` [MÃ]

Xong 2026-12-13. Không đổi hành vi. Bước này đổi đường quyết toán Sâm của Sunwin, nên lead gộp và deploy riêng (điều kiện 6).

Mã (`backend/src/Games.SamLoc/`):
- `SamLocRules.cs` (mới):
  - `SamLocRules`: lớp trừu tượng. Bảng nước đánh (`Classify`, `CanLead`, `Beats`, `IsChopOf`), `Prices`, `MaximumLoss`. Chỉ assembly
    này tạo được một bản (`private protected`).
  - `SamLocPrices`: các số theo lá (cóng, thối heo, chặt heo, về bằng 2, giữ cửa, Sâm, ăn trắng), giá chặt, và mức giữ GHI RA cho
    2–5 người.
- `FoursOnly/FoursOnlyRules.cs` (mới): hằng giá Sunwin, phế 200, công thức mức giữ 45/60/75/90. `CanLead`, `Beats`, `IsChopOf`
  chuyển nguyên từ `Combination`.
- `Combination.cs`: chỉ còn hình bộ (`Kind`, `LowValue`, `IsSingleTwo`, `IsPairOfTwos`, `Classify` của họ).
- `Round.cs`: `Round.Start(deal, rules)`. `SamLocRoundState.Rules` và `RoundOutcome.Rules` mang luật tới hết ván. `Check` và
  `TakePlay` hỏi luật của ván.
- `Settlement.cs`: đọc số từ `outcome.Rules.Prices`. Chốt giữ ở `SeatSettlement` nhận bảng giá của ván.
- `SamLocRoundTranscript.Replay(rules)`: byte bản ghi không đổi.
- Não bot gọi thẳng `FoursOnlyRules` (điều kiện 4). Bước 2b–2c đổi sang luật của ván (§12.6).
- Host chỉ chọn bản: `SamLocGame` truyền `FoursOnlyRules.Rules` vào `SamLocRound.Dealt`; `Platform.Admin/CardReplays.cs` phát lại
  gid 2 bằng `FoursOnlyRules`. Bước 2d thay cả hai bằng `SamLocVariants` (§12.7).

Kiểm chứng:
- **Bản ghi vàng** `FoursOnlyGoldenTests` (điều kiện 2):
  - commit riêng `deae4d2e`, sinh từ mã của `c6367e98`, TRƯỚC mọi sửa mã của bước này;
  - 2.400 ván, 600 cho mỗi số người 2–5; cứ ba ván có một ván chia nạp sẵn tứ quý hoặc hai tứ quý cho một ghế, heo hoặc đôi heo cho
    ghế khác;
  - mỗi ván ghi: chia bài, câu trả lời Báo Sâm và lời từ chối, mở vòng; ở mỗi lượt, nước máy đánh khi hết giờ và lời luật chấm cho
    một lần bỏ lượt và một tập con ngẫu nhiên của tay; từng nước, lần chặt, sự kiện, trạng thái sau mỗi bước; kết cục, quyết toán,
    mức giữ. Băm mỗi ván một dòng;
  - sha256 `3e52b0fa429b128695bee1a87a8dedb30db5f4db8483bb6a0d72847e07bba895`, không đổi qua bước này;
  - đủ các loại lead đòi: ăn trắng 57, báo Sâm thành 120, báo Sâm bị chặn 467, tứ quý chặt heo 236, hai tứ quý chặt đôi heo 36, về
    bằng 2 32, báo 1 để lọt 483. Thêm: cóng 72, thối heo 136, nước hết giờ được đánh 8.273.
- **Dây có tiền chặt** (điều kiện 3): CÓ, `703 fP.mX` = giá chặt × cược (`SamLocRound.cs:274`). Bộ mới
  `SamLocChopAmountCorpusTests` (cùng commit `deae4d2e`):
  - 1.500 ván qua `SamLocGame` thật; đọc mọi khung 703 từ BYTE ở cả JSON lẫn MessagePack;
  - kỳ vọng tính độc lập từ ảnh luật ("Tứ Quý chém 2: Tính 10 lá" × số heo trên bàn × cược), không gọi hàm giá của luật;
  - đếm được 552 lần chặt heo, 60 lần chặt đôi heo, 41 ván về bằng cú chặt (không có 703, tiền chỉ ở khung cuối ván). 571 số đọc
    ở cả hai mã hoá = 612 − 41. Không khung 703 nào khác mang `mX`.
- `Games.SamLoc.Tests` 213/213, cả trước (đo ở `deae4d2e`) lẫn sau.
- Đột biến, đều ĐỎ:

  | Mã | Đột biến | Chốt bắt |
  |---|---|---|
  | G1 | Cho hai tứ quý mở vòng | `FoursOnlyGoldenTests` |
  | G2 | Hai tứ quý không còn chặt đôi heo | `FoursOnlyGoldenTests` |
  | G3 | Thối heo 10 → 11 | `FoursOnlyGoldenTests` (dòng 1: băm `b0a4bf42b41d5063` → `ea3274f1776658f3`) |
  | G4 | Mức giữ: người giữ cửa bị chặt hai heo thay vì ba | 8/11: `MaximumLossTests` 7 (60 → 50 …; chốt giữ ở `SeatSettlement` nổ: "Seat 0 owes 60 cards: above the maximum loss of 50 cards for 3 seats"), `FoursOnlyGoldenTests` |
  | G5 | Giá chặt + 1 lá | `FoursOnlyGoldenTests`: chốt giá chặt của quyết toán nổ, "2♦ chopped costs 10 cards, not 11" |
  | G5h | Như G5, đo ở dây | `SamLocChopAmountCorpusTests` (Expected 100000) |
  | C1 | Tiền chặt trên dây chia đôi | `SamLocChopAmountCorpusTests` (Expected 100000) |
  | C2 | Đổi khoá `mX` thành `mx`, chỉ ở MessagePack | `SamLocChopAmountCorpusTests` (Expected 100000, Actual null) |

  Một bản duy nhất không phân biệt được "ván dùng luật của chính nó" với "ván dùng `FoursOnly`". Chốt đó đột biến ở bước 2, khi có
  bản thứ hai. Đột biến đổi một số sang số bằng nó (vd. Sâm thắng trả `InstantWinCards` thay `SamCards`, cùng 20) không làm đỏ:
  hành vi không đổi.

Nợ nối dây (§7): dây `rfu`, dấu `lt`. Não bot Sâm gắn luật Sunwin ở bước này; bước 2b đã cho não bot nhận luật của bản.

### 12.5 Câu trả lời của chủ dự án [CHỦ]

Chủ trả lời trực tiếp agent làn ngày 2026-12-13. A6–A10 đều chọn phương án đề xuất. A24 là câu hỏi thêm: A6, A7 áp vào cóng có hai nghĩa,
vì mức 15 của cóng không phải số lá.

| Câu | Chủ chọn (nguyên văn) | Luật của bước 2 |
|---|---|---|
| A6 heo còn trên tay | "10 thay lá đó" | Thắng thường: mỗi heo tính 10 lá thay cho 1 lá. Còn 9 lá có một heo = 8 + 10 = 18 lá, khớp số đo 1.800 ở bàn 100 |
| A7 tứ quý còn trên tay | "10 lá thay 4 lá" | Thắng thường: bốn lá của tứ quý tính chung 10 lá |
| A24 cóng cầm heo, tứ quý | "15 + 10 + 10 = 35" | Cóng: 15, cộng 10 cho mỗi heo và 10 cho mỗi tứ quý. Vd. cóng cầm một heo và một tứ quý mất 35 lá |
| A8 hàng chặt hàng, chặt chồng | "Như Đếm Lá" | Giá chặt = giá thối: heo 10, tứ quý 10, đôi thông 0 (ảnh không tính thối đôi thông). Chặt chồng theo "A không hoàn" (§10.2): mỗi ghế trả giá lá của chính nó cho người chặt cuối của chuỗi. Không có hoàn tiền, server không bao giờ gửi `rfu` |
| A9 Báo 1 | "Như Sunwin S7" | Chỉ người giữ cửa (ghế liền trước người báo) bị bắt, hai trường hợp như S7, trả người về 15 × số người thua |
| A10 đôi thông chứa đôi 2 | Lần đầu "Không, như Tiến Lên". Câu hỏi đó nói client không bao giờ gợi ý đôi thông có 2 để đè: sai với bốn đôi thông (§12.1). Hỏi lại: "Theo client: được chứa 2" | Đôi thông là các đôi liên tiếp theo bậc 3…K, A, 2 (2 sau A, không vòng): K-K-A-A-2-2 và Q-Q-K-K-A-A-2-2 là đôi thông, đánh, đè, chặt như mọi đôi thông. A-A-2-2-3-3 không phải. Không cần `MoveRefusal` riêng cho đôi thông có 2 |

Ví dụ chặt chồng (A8), bàn 1.000: A đánh 2♥, B chặt bằng tứ quý, C chặt B bằng bốn đôi thông. A trả C 10.000 (heo), B trả C 10.000
(tứ quý); B không nhận gì từ A.

### 12.6 Bước 2c — luật bản `PairStraights` [MÃ]

Xong phần luật, tiền, mức giữ 2026-12-13. Não bot cho bản này làm tiếp trong 2c. Nối dây (gid, mã lỗi, `CardReplays`) ở §7. Luật Sunwin
không đổi: hai golden giữ nguyên băm (luật `3e52b0fa…`, bot `debad679…`).

Mã (`backend/src/Games.SamLoc/`):
- `Combination.cs`: thêm `CombinationKind.ThreePairStraight = 7` và `FourPairStraight = 8` (thêm vào cuối, số cũ giữ nguyên). Hàm dựng
  `Combination.PairStraight`: 6 hoặc 8 lá, hai lá mỗi bậc, các bậc liền nhau từ 3 tới 2, không vòng.
- `SamLocRules.cs`: `RefusalOn(play, onTable)` (ảo, mặc định `DoesNotBeat`) để một bản đặt tên cho nước không đè được. `HasRankAbove` và
  `HasStraightAbove` chuyển từ `FoursOnlyRules` lên lớp gốc, thân không đổi.
- `Round.cs`: `CheckPlay(rules, onTable, cards)`, hàm thuần mà `Check` gọi sau khi kiểm lượt và lá trên tay. Thêm ba `MoveRefusal` (bảng dưới).
- `PairStraights/PairStraightsRules.cs` (mới): bảng nước, bảng giá, mức giữ.

Luật đánh, theo client (`getRecommendCards`, `T669/SamLocRemakeRecommendCardsHelper.ts:6-62`; các hàm nó gọi ở
`T669/SamLocRemakeGetCardsHeigherHelper.ts`):

| Trên bàn | Đè được bằng | Chặt? | Giá chặt (lá) |
|---|---|---|---|
| Lá lẻ, đôi, sám | Cùng loại, bậc cao hơn | Không | — |
| Lá 2 lẻ | Chỉ tứ quý (`:39-42`) | Có | 10 |
| Đôi 2, sám 2 | Không gì | — | — |
| Sảnh | Sảnh cùng độ dài, lá thấp cao hơn | Không | — |
| Tứ quý | Tứ quý lớn hơn, bốn đôi thông BẤT KỲ (`:57-62`, lỗi `{n: 3, s: 1}`) | Có | 10 |
| Ba đôi thông | Ba đôi thông lớn hơn không có đôi 2 trên cùng (`GetCardsHeigherHelper.ts:169`), tứ quý bất kỳ, bốn đôi thông trừ hai loại 17, 18 | Có | 0 |
| Bốn đôi thông | Bốn đôi thông lớn hơn | Có | 0 |

Mọi bộ mở vòng được, kể cả đôi thông có 2 (A10). Hai tứ quý không phải một bộ. Chặt giá 0 vẫn nối chuỗi: người chặt cuối nhận tiền của cả
chuỗi trước nó (A8, "A không hoàn").

Nước client không cho gửi, luật từ chối có tên:

| `MoveRefusal` | Nước | Vì sao client không gửi |
|---|---|---|
| `ThreePairStraightWithTwos = 16` | K-K-A-A-2-2 trên ba đôi thông thấp hơn | Nút Đánh chỉ gửi 6 lá khi `getRecommendCards` trả lại đủ 6 (`T670/SamLocRemakeController.ts:1149-1151`); `getHigherThreePairs` bỏ đôi 2 trên cùng (`GetCardsHeigherHelper.ts:169`) |
| `FourPairStraightWithTwosOnLowerThreePairs = 17` | Q-Q-K-K-A-A-2-2 trên ba đôi thông có đôi thấp nhất dưới Q | Trên ba đôi thông, client tìm ba đôi thông lớn hơn trước, bốn đôi thông chỉ khi không có (`RecommendCardsHelper.ts:23-30`). Tập 8 lá này trả về Q-Q-K-K-A-A, nên đôi 2 tối; lá tối không chọn được (`T604/GameCardSprite.ts:413`) |
| `FourPairStraightFromTheTablesLowestPair = 18` | Bốn đôi thông có đôi thấp nhất p < Q, trên ba đôi thông cùng đôi thấp nhất p | Tập 8 lá trả về ba đôi thông từ p + 1 (`GetCardsHeigherHelper.ts:161-187`), nên đôi p tối |

Phát hiện và quyết định (17, 18):
- Máy đối chứng (dưới) tìm 118 nước luật nhận mà client không cho gửi (R \ B), đều là bốn đôi thông trên ba đôi thông: 113 ca loại 17,
  5 ca loại 18.
- Ba cách: A thêm hai lời từ chối có tên, luật vẫn chỉ hỏi (nước, bàn); B chép cách client làm sáng lá sang C#, luật phụ thuộc phần còn lại
  của tay; C luật nhận, vá client đời B cho sáng đủ, bot tránh các nước này tới khi bản vá phát hành.
- **Lead cổng chọn A, 2026-12-13. Chủ có thể đổi sang C.**
- Client vẫn gửi được hai nước này, nhưng chỉ từ một tay thắng trắng lúc chia, nên không tay nào như vậy tới bàn [ĐO, bảng B \ R dưới]:
  - 18: đôi p chỉ sáng khi tay có bốn đôi thông từ p − 1, và đôi p + 3 sáng nhờ ba đôi thông từ p + 1. Tay phải là năm đôi liền từ p − 1:
    ăn trắng Năm Đôi. Không thể có tứ quý p, vì bàn giữ hai lá p.
  - 17: đôi 2 chỉ sáng khi tay có tứ quý 2: ăn trắng Tứ Quý 2.

Tiền (§12.5), bàn × số lá:
- Thắng thường: mỗi lá còn 1; mỗi heo 10 thay lá đó (`CardsPerHeldTwo` = 9 cộng thêm); mỗi tứ quý 10 thay bốn lá (`CardsPerHeldFour` = 6).
- Cóng: 15, cộng 10 mỗi heo và 10 mỗi tứ quý.
- Chặt: heo 10, tứ quý 10, đôi thông 0. Chặt chồng trả người chặt cuối (`ChainedChopPayee.LastChopper`). Ghế chặt lại người vừa chặt mình và
  kết chuỗi thì không nợ chính mình (không ra dòng).
- Về bằng 2: 15 mỗi ghế khác. Giữ cửa: 15 × số người thua. Báo Sâm: 20. Ăn trắng: 20. Phế 2%.

Mức giữ 55 / 70 / 85 / 100 lá cho 2–5 người (`PairStraightsRules.MaximumBillInCards`):
- Một tay có nhiều nhất 3 heo và 1 tứ quý, hoặc 1 heo và 2 tứ quý, tính cả lá đã bị chặt. 4 heo là ăn trắng; 2 heo và 2 tứ quý là Năm Đôi
  (tứ quý tính hai đôi); 3 heo và 2 tứ quý là 11 lá. Heo và tứ quý đều 10 lá, giữ hay bị chặt, nên tối đa 3 × 10 + 10 = 40.
- Cóng: 15 + 40 = 55. Người thua đã đánh: tối đa 43 (9 lá còn có 2 heo và tứ quý, heo thứ ba bị chặt: 9 + 18 + 6 + 10).
- Giữ cửa: 15 (n − 1) + 40. Về bằng 2: 15 (n − 1) + 30 (lá về là heo, nên còn tối đa 2 heo bị chặt và tứ quý). Báo Sâm bị chặn: 20 (n − 1).
  Ghế khác: chỉ tiền bị chặt, tối đa 40.
- Lớn nhất: 55 ở 2 người (cóng hoặc giữ cửa), 15 (n − 1) + 40 từ 3 người (giữ cửa).
- `MaximumLossTests`: mọi đường nợ với 2–5 người, có cả chuỗi chặt; ván thật 2 người cóng mất 55; ván thật 5 người giữ cửa mất 100.

Đối chứng client [ĐO] (`tools/sam-diff/go88-recommend.mjs`, kho đóng băng `TestData/go88-recommend.txt`, test
`PairStraightsClientCorpusTests`):
- Máy chạy NGUYÊN mã client trong ngữ cảnh rỗng: 5 module helper của `samlocremake`, thân `checkRecommend` (`Controller.ts:734-749`) và
  `onBtnDanhBai` (`:1145-1168`), `decodeCard`. Tay hiện từ yếu tới mạnh: client không sắp tay, nó hiện thứ tự server gửi. Host gửi từ yếu tới mạnh; 2d ghim bằng bài (§12.7).
- Ba tập cho mỗi (bàn, tay): G client gợi ý; B nút Đánh gửi (mọi cách chọn trong các lá sáng); R luật nhận (`Round.CheckPlay` trên mọi
  tập con của tay).
- Kho: 8.000 bàn ngẫu nhiên đủ mọi loại, 17 bàn dựng (tay thắng trắng, loại 17 và 18), 1.200 tay mở vòng.
- Hitclub `check` cho đúng từng dòng (body sha256 `a1eb38f926c17bca`).
- Kết quả:
  - G ⊆ R: 0 lệch (11.291 nước gợi ý).
  - R ⊆ B: 0 lệch.
  - Mở vòng R = B: 0 lệch (43.983 nước).
  - Lời từ chối có tên đếm được: 16 = 574, 17 = 167, 18 = 13.
  - B \ R: đúng ba loại có tên:

    | Loại | Ca | Tới bàn được? |
    |---|---|---|
    | Một lá trên heo lẻ: client làm sáng các tứ quý, nút Đánh không kiểm một lá trên một lá (`Controller.ts:1162-1164`) | 1.104 | Có. Server từ chối `DoesNotBeat` |
    | 18 từ tay năm đôi liền | 8 (bàn dựng) | Không: ăn trắng Năm Đôi |
    | 17 từ tay có tứ quý 2 | 54 (bàn dựng) | Không: ăn trắng Tứ Quý 2 |

Đột biến, đều ĐỎ (khôi phục bằng ghi tệp mới, build `--no-incremental`):

| Mã | Đột biến | Chốt bắt |
|---|---|---|
| P1 | Heo của người thua đã đánh: 11 lá thay 10 | `PairStraightsTests` A6; `MaximumLossTests` (2–5 người) |
| P2 | Bỏ dòng thối tứ quý | A7, A24; `MaximumLossTests`, cả ván thật 2 người mất 55 |
| P3 | Heo của người cóng: 9 lá thay 10 | A24; `MaximumLossTests`, cả ván thật 2 người |
| P4 | Tứ quý bị chặt giá 0 | A8, ván chặt lại người vừa chặt mình, bảng giá chặt; `MaximumLossTests`, cả ván thật 5 người mất 100 |
| P5 | Chặt chồng trả từng người chặt (`EachChopper`) | A8; ván chặt lại người vừa chặt mình |
| P6 | Bốn đôi thông hết chặt tứ quý | `What_beats_what`; A8; ván chặt lại; đối chứng client |
| P7 | Đôi thông có 2 không còn là bộ | 11 bài: hình bộ, `What_beats_what`, ca biên 17, cả hai bài đối chứng client |
| P8 | Mức giữ thấp hơn 1 lá | `MaximumLossTests` 10 bài, cả hai ván thật |
| P9 | Quyết toán dùng bảng giá `FoursOnly` | A6, A7, A24; `MaximumLossTests` |
| P10 | `PayeesOf` trả từng người chặt (nhánh `LastChopper` của quyết toán) | A8; ván chặt lại người vừa chặt mình |
| P11 | Dòng thối tứ quý ra cả khi giá 0 | `FoursOnlyGoldenTests` (Sunwin giá 0) |
| P12 | Chặt giá 0 vẫn ra dòng | `Pairs_in_a_row_chopped_cost_nothing_and_make_no_line` |
| P13 | Ghế nợ chính mình tiền chặt | `A_seat_that_chops_back_the_seat_that_chopped_it_owes_its_own_chop_to_nobody` |
| P17 | Bỏ lời từ chối 17 | 2 ca biên 17; đối chứng client (R \ B khác 0) |
| P18 | Bỏ lời từ chối 18 | 3 ca biên 18; ván dựng 18; đối chứng client |

#### Não bot bản `PairStraights` [MÃ]

- **Chuỗi chặt chồng.** Chặt chồng trả người chặt cuối (A8), nên ai chặt tiếp lấy tiền của cả chuỗi. Bot phải thấy chuỗi còn trên bàn:
  - `TableSight.ChopChain` (`SeenChop`: ghế đã đánh, bộ đã đánh) và `SeatMemory.ChopChain` (`ChoppedPlay`: người đã đánh, `null` là chính
    ghế này; bộ đã đánh), đầu chuỗi trước. Chỉ gồm nước đánh công khai (CLAUDE.md §3.2 luật 17). Host đọc chuỗi từ khung 703 (bước
    2d, §12.7).
  - `SightSearch` giữ tiền của chuỗi theo phe người trả (`_chain`: phe bot ở 10 bit thấp, phe kia từ bit 10). Giá một nước chặt = giá bộ
    bị chặt + phần chuỗi người chặt nhận − phần người bị chặt mất. Bỏ lượt giữ chuỗi; vòng hết thì chuỗi về 0; nước không chặt cũng về 0.
    Chuỗi vào khoá bảng chuyển vị và được trả lại sau mỗi bước tìm.
  - `ExpertBrain.PlayedOutFrom` dựng ván chơi thử có sẵn các lần chặt của chuỗi, `OnTableIsAChop` bật: chặt tiếp trong ván thử dời tiền
    chuỗi như ván thật.
  - Bản `FoursOnly` (Sunwin) không trả người cuối: `_chain` luôn 0, bảng hình bộ không đổi bit nào (bốn đôi thông mã 0). Hai golden Sunwin
    giữ nguyên băm.
- **Bom.** `Combination.IsBomb`: tứ quý, ba đôi thông, bốn đôi thông. Bot giữ bom lại như giữ heo (`BaselineBrain`, điểm thế bài của
  `SightSearch`, `HumanPlay`). Hai tứ quý không phải bom: nó chỉ chặt đôi heo, có thì bot đánh.
- **Nước bị từ chối có tên.** Não bot chỉ hỏi `Beats` của bản luật: bốn đôi thông mà client giấu (17, 18) không vào danh sách nước của bot.
- **Bài test** (`PairStraightsBotTests`):
  - Tìm kiếm trả chuỗi như quyết toán: 750 ván 3–5 người, bài giàu bom, nước nào cũng ưu tiên chặt. Cộng tiền chặt từng nước theo
    `SightSearch` rồi so với dòng chặt của người chơi trong quyết toán; chuỗi sau mỗi nước khớp chuỗi đọc lại từ bàn; sau mỗi lần tìm chuỗi
    về như cũ.
  - Chuyên gia chơi thử từ chuỗi trên bàn (ván dựng heo bị tứ quý chặt, bốn đôi thông chặt lại).
  - Bot nền giữ ba đôi thông lại khi dẫn.
  - Mọi não chơi trọn ván: 108 ván 3–4 người, ghế 0 lần lượt Novice/Baseline/Expert, các ghế khác SuperExpert. Đòi: luật nhận mọi nước;
    tiền cân; không ghế nào nợ quá mức giữ. Ván lẻ chia sẵn ba đôi thông cho người dẫn và bốn đôi thông bị từ chối có tên (17 hoặc 18) cho
    ghế kế: bài đòi có ít nhất 6 lần ghế đến lượt cầm nước đó.

Đột biến phần bot (khôi phục bằng ghi tệp mới, build `--no-incremental`):

| Mã | Đột biến | Chốt bắt |
|---|---|---|
| B1 | Não bot nhận cả nước bị từ chối có tên (`HandAnalysis`, bảng hình bộ của `SightSearch`) | Mọi não chơi trọn ván (3 và 4 người): luật từ chối |
| B2 | Chuỗi không nợ ai | Tìm kiếm trả chuỗi như quyết toán (3, 4, 5 người) |
| B3 | Chuỗi không phân phe người trả | Như B2 |
| B4 | Vòng hết mà chuỗi còn | Như B2 |
| B5 | Bước đánh không trả chuỗi lại | Như B2 |
| B6 | Bước bỏ lượt không trả chuỗi lại | Như B2 |
| B7 | Ván chơi thử nhanh (`Rollout`) không trả chuỗi lại | XANH: đột biến tương đương. `Search` chỉ được gọi từ `Step`, và `Step` trả chuỗi lại ở cả hai nhánh |
| B8 | Chuyên gia chơi thử chuỗi như không phải chặt | Chuyên gia chơi thử từ chuỗi trên bàn |
| B9 | Đôi thông không là bom | Bot nền giữ ba đôi thông |

Bỏ `Hidden` khỏi `Beats` của bản luật thì `Round` cũng nhận nước đó, nên bài chơi trọn ván không thấy được. Đột biến đó do bài ca biên
và đối chứng client bắt (P17, P18 ở trên).

### 12.7 Bước 2d — nối host cho bản `PairStraights` [MÃ]

Lead cổng duyệt plan 2026-12-13 (bước 1 theo phương án A), cấp mã chuẩn 2002 (docs/cong/README.md §5) và V572. Bàn 2002 chơi được
trên mọi host, công tắc ĐÓNG; client đời B vào được khi Phương ngữ ánh xạ gid 2 ↔ 2002 (nợ Pha 3, §7).

- **Một chỗ chọn luật** (`Games.SamLoc/SamLocVariants.cs`, giống `SlotMachines.All` của Kim Cương 2202):
  - `SamLocVariant(GameId, Rules, RakeBasisPoints)`. `All`: 2 là `FoursOnlyRules`, 2002 là `PairStraightsRules`. `Of(gameId)` ném
    `ArgumentOutOfRangeException` với mã lạ; `Find` trả `null` (trang admin: không phát lại).
  - `SamLocGame(gameId)`: `GameId`, phế, `HoldFor` (`Rules.MaximumLoss`) và `Round` lấy cùng một bản. `SamLocBotGame(gameId)`: não bot
    của bàn đánh luật của bản. `CardReplays` phát lại theo `game_id` của ván.
  - `CardTableHosting`: mọi host đăng ký cả hai bàn và cả hai bot (vòng lặp trên `SamLocVariants.All`). Không thêm gì vào
    `ISocketDialect`.
- **Migration V572** (`20261212202000_SamLocPairStraights`): hai INSERT, `game.game_switch (2002, đóng)` rồi `game.card_game (2002)`
  (khoá ngoại của V013: công tắc trước, như V051).
  Không UPDATE, không tài khoản quỹ. Đã grep: không CHECK nào liệt kê game_id của bàn bài; bảng ván, bản ghi ván và cài đặt bot nối
  `game.card_game` bằng khoá ngoại. `card_bot_settings` không có dòng 2002, nên bot 2002 tắt tới khi admin lưu. Sáu danh sách
  migration của `LiveMigrationTests` có V572.
- **Khung 703** (`SamLocRound.ChopAmount`): `mX` là tiền nước chặt dời đi.
  - Dưới `LastChopper`: giá cả chuỗi (gồm bộ vừa bị chặt) × cược. Mỗi lần chặt chồng, mọi món của chuỗi chuyển từ người bị chặt sang
    người chặt; chủ các món cũ không đổi gì. Cộng theo ghế suốt ván thì ra đúng dòng chặt của quyết toán.
  - Tổng bằng 0 (đôi thông chặt đôi thông và chuỗi toàn giá 0) thì bỏ ô `mX`: client đời B chỉ hiện số khi ô có mặt và khác 0
    (`SamLocRemakeController.ts:691`). Số âm vẫn ném lỗi.
  - Dưới `EachChopper` (Sunwin) số không đổi, khung giữ từng byte (bài kho chặt `SamLocChopAmountCorpusTests`, hai golden).
  - Ca lead nêu (bốn đôi thông chặt ba đôi thông vừa chặt heo) không xảy ra được: ở bản này chỉ tứ quý chặt heo lẻ
    (`PairStraightsRules.Beats`). Ca ghim cùng hình: bốn đôi thông cao chặt bốn đôi thông vừa chặt tứ quý. Bộ bị chặt giá 0, `mX` =
    10 × cược và có mặt.
- **Lời từ chối có tên** 16 / 17 / 18 ra `SamLocWords.BadPlay`, như mọi nước không chặn được; mỗi lời một nhánh viết rõ.
- **Bộ đọc chuỗi của bot** (`SamLocBotPlayer`):
  - nhận nước chặt bằng luật (`rules.IsChopOf(nước, bộ trên bàn)`), không bằng ô `mX` (chặt giá 0 không có `mX`);
  - nước không chặt, hết vòng, ván mới, vào lại bàn: chuỗi trống;
  - chỉ đưa chuỗi cho não khi bản trả người chặt cuối, nên đầu vào bot Sunwin y nguyên;
  - chuỗi không khớp bàn (người đánh không trong ván, `IsChopOf` sai) thì trống: não ném lỗi với chuỗi sai, và ghế bot sẽ chết giữa ván
    (`CardBotSeat.cs:246`);
  - `spendsMuch` dùng `IsBomb`, giữ hai tứ quý.
- **Thứ tự lá** (bước 5, kiểm trước): client đời B không sắp tay chia (`setListGameCard` của lớp CardSet dùng chung đặt lá theo thứ tự
  nhận). Host đã gửi từ yếu tới mạnh (`CardSet` liệt kê theo `Card.Order`). Không đổi khung; thêm một bài ghim mã lá viết tay.

Bài test (không cần PostgreSQL):
- `SamLocGameTests`, phần `PairStraights`:
  - mức giữ của hai bản, mã lạ bị từ chối;
  - ván 2002 chơi, ghi, phát lại theo bản; bàn Sunwin từ chối nước của nó;
  - ba lời từ chối có tên ra `BadPlay`;
  - khung chia 2002 từ yếu tới mạnh; ca ghim chuỗi;
  - bot Sunwin không có chuỗi, bot 2002 có (bot lấy qua `SamLocBotGame`, như bàn ngồi nó);
  - 520 ván ngẫu nhiên giàu bom, 2–5 người: cộng `mX` theo ghế bằng dòng chặt của quyết toán; chuỗi bộ đọc dựng bằng chuỗi của `Round`
    sau MỌI nước.
- `SamLocVersionsWireTests`, cả JSON lẫn MessagePack: host có cả hai bàn mở. Client Sunwin hỏi 300, 313, 307, 308 cho gid 2 rồi vào
  bàn. Quét đệ quy mọi khung: có 2, không có 2002. Đối chứng: hỏi 313 cho 2002 thì thấy 2002.
- `CardReplaySamLocTests` (Admin): ván 2002 phát lại được theo 2002; cùng bản ghi dưới gid 2 báo nước bị từ chối.

Bài PostgreSQL do lead cổng chạy: OnPostgres, TableRun, CardBotTableTests, hai golden, Architecture, LiveMigrationTests.

Đột biến 2d (khôi phục bằng ghi tệp mới, build `--no-incremental`):

| Mã | Đột biến | Chốt bắt |
|---|---|---|
| V1 | `SamLocVariants` trả `FoursOnlyRules` cho 2002 | 11 bài host (mức giữ, ván 2002, ca ghim, bot, 4 cỡ bàn ngẫu nhiên, 3 lời từ chối) và bài phát lại Admin |
| V2 | `HoldFor` giữ theo `FoursOnlyRules` | Mức giữ của hai bản |
| V3 | `Round` chơi `FoursOnlyRules` | 10 bài host như V1 |
| V4 | Admin phát lại theo `FoursOnlyRules` | `CardReplaySamLocTests` |
| V5 | Bot game đánh `FoursOnlyRules` | Bot Sunwin / bot 2002 (bot lấy qua `SamLocBotGame`); bài mức giữ và mã (mã lạ không còn bị từ chối) |
| C1 | `mX` chỉ lấy giá bộ vừa bị chặt | Ca ghim chuỗi; 4 cỡ bàn ngẫu nhiên (cộng `mX` ≠ quyết toán) |
| C2 | Cộng chuỗi cả dưới `EachChopper` | XANH: đột biến tương đương. Bản Sunwin không có chặt chồng: tứ quý đè tứ quý không phải chặt (`FoursOnlyRules.IsChopOf`), nên `ChopsAChop` không bao giờ bật |
| C3 | Có `mX` cả khi không dời gì | 4 cỡ bàn ngẫu nhiên (khung ném lỗi với số 0) |
| R1–R3 | Lời từ chối 16 / 17 / 18 ra `NotYourTurn` | Ca tương ứng của bài ba lời từ chối |
| B1 | Bộ đọc không xoá chuỗi khi hết vòng | XANH: đột biến tương đương. Hết vòng thì bàn trống: `ChainSeen` trả trống, và nước dẫn kế tiếp không chặt nên xoá chuỗi |
| B2 | Bỏ cả hai chỗ xoá (hết vòng, nước không chặt) | 4 cỡ bàn ngẫu nhiên (chuỗi bộ đọc ≠ chuỗi `Round`) |
| B3 | Bộ đọc nhận chặt bằng ô `mX` | 4 cỡ bàn ngẫu nhiên (chặt giá 0 không nối chuỗi) |
| B4 | Đưa chuỗi cho não cả dưới `EachChopper` | Bot Sunwin / bot 2002 |
| W1 | Sảnh host Sunwin ánh xạ gid 2 sang bàn 2002 | `SamLocVersionsWireTests`, cả JSON lẫn MessagePack |

### 12.8 Nguồn từng luật theo ảnh [lead chốt 14/12]

Luật của chủ dự án (2026-12-14, qua lead cổng): ảnh luật của client Go88, Hitclub có ghi thì bắt buộc theo, không tự sửa; ảnh không
ghi thì lead chốt. Soát ngày 2026-12-14, không đổi mã:
- Ảnh duy nhất là `Help/luatCHoiSam.png`. Popup luật (`resources/Help/PopupHelpSam.prefab`) không có chữ nào (0 `_string`), chỉ có
  ảnh. Hai client có cùng ảnh, trùng từng byte [ĐO].
- Lead cổng đã tự xem ảnh và đồng ý cả năm đề xuất L1–L5 dưới đây.

**Ảnh ghi rõ, server đã khớp:**

| Luật | Ảnh `luatCHoiSam.png`, nguyên văn |
|---|---|
| Đơn vị | "Mỗi lá bài được tính bằng 1 lần tiền cược" |
| Ăn trắng | "Ăn Trắng: Ăn mỗi người chơi còn lại 20 lần tiền cược." |
| Báo Sâm | "Báo Sâm : Ăn mỗi người chơi 20 lần tiền cược (Không phạt thêm 2 và hàng)" |
| Thắng thường | "Thắng bình thường: Số lá còn lại X Mức cược (Tính 2 và Tứ Quý nếu có)" |
| Heo trên tay | "Heo: Thua 10 lần tiền cược cho 1 con." Đọc là 10 thay cho lá đó [CHỦ A6]; khớp số đo 1.800 (§12.2) |
| Cóng | "Cóng: Phạt 15 lần tiền cược (Tính 2 và Tứ Quý nếu có)." |
| Tứ quý chặt 2 | "Tứ quý chỉ có thể chặt 1 quân 2"; "Tứ Quý chặt 2 : Thua 10 lần tiền cược." |
| Về bằng 2 | "về bằng quân 2 sẽ bị tính là thối 2"; "Thối 2 (Về bằng quân 2): thua 15 lần tiền cược." |

**Ảnh ghi nhưng không đủ để đọc từng chữ ⇒ lead chốt 14/12:**

| | Ảnh | Lead chốt | Lý do |
|---|---|---|---|
| L1 | "Tương tự như Tiến lên đếm lá nhưng Tứ quý chỉ có thể chặt 1 quân 2". Ảnh Đếm Lá (`luatCHoiTldl.png`) cho ba đôi thông, bốn đôi thông chặt lá 2, và bốn đôi thông chặt đôi 2 | Bảng chặt của client (`T669/SamLocRemakeRecommendCardsHelper.ts:6-62`, §12.1): lá 2 lẻ chỉ tứ quý chặt, đôi 2 không gì chặt | "Tương tự như Tiến lên đếm lá" là câu tham chiếu chung, không đọc từng chữ được: ảnh Đếm Lá còn ghi 13 lá, 2–4 người, mà Sâm chia 10 lá, tới 5 người. Điều ảnh Sâm nói rõ ("Tứ quý chỉ có thể chặt 1 quân 2", "thối 2") đã khớp |
| L2 | Ảnh Sâm không nói chất. Ảnh Đếm Lá: "cơ > rô > chuồn > bích" | Không xét chất, như client (đè phải hơn bậc, §12.1) | Như L1 |
| L3 | "Thối 2 (Về bằng quân 2): thua 15 lần tiền cược." Không ghi trả ai, mấy người | Như S6: người về trả 15 cho mỗi ghế khác | Ảnh không ghi người nhận |
| L4 | "những người còn lại không ra lá bài lớn nhất mình có để chặn người "Báo 1" về, sẽ bị phạt, đền tiền cho những người chơi khác." Không có số | Như S7 [CHỦ A9 2026-12-13]: chỉ người giữ cửa (ghế liền trước người báo) bị bắt, trả người về 15 × số người thua | A9 là quyết định trực tiếp của chủ. Ảnh không có số. "Đền tiền cho những người chơi khác" khớp với việc người giữ cửa trả thay cả bàn. A9 chốt 13/12, ảnh soát 14/12 không trái |
| L5 | "Báo Sâm thất bại: Phạt 20 lần tiền cược x số người chơi." | 20 × (n − 1), trả người chặn | "Số người chơi" là số đối thủ, đối xứng với dòng "Báo Sâm: Ăn mỗi người chơi 20 lần" ngay trên. Đọc là n thì bàn 2 phạt 40 trong khi thắng chỉ ăn 20. Số đo [ĐO]: bắt gói trên máy chủ Go88 của nhà vận hành, client đời trước `samloc`, 2026-09-24, ván 2, bàn 2 người cược 1.000. Người báo trả 20.000 = 20 × cược, người chặn nhận 19.600 sau phế 2% (`GO88-SAMLOC-HOP-DONG.md` §6.1, §6.2) |

**Ảnh không ghi.** Mục chủ đã quyết thì giữ quyết định chủ; lead không chốt lại lời chủ. Các mục còn lại lead chốt 14/12, nguồn trong
ngoặc:
- lead chốt 14/12:
  - 2–5 người, 10 lá (lưới phòng 5 ghế và 2 ghế, bắt gói cũ §9 [ĐO]);
  - sảnh A-2-3, 2-3-4 … Q-K-A, không có K-A-2 ([MÃ], §12.1);
  - hai tứ quý không phải một bộ ([MÃ], §12.1);
  - bốn đôi thông chặt tứ quý bất kỳ ([MÃ], §12.1; ảnh Đếm Lá cũng ghi "… hoặc Tứ Quý");
  - 6 loại ăn trắng ([MÃ] `wcr` 1–6, §12.1);
  - phế 2%, chỉ thu bên thắng ([ĐO] 4/4 mẫu, §12.2);
- giữ quyết định chủ:
  - đôi thông được chứa 2 [CHỦ A10 2026-12-13] (§12.5);
  - tứ quý trên tay tính 10 thay cho 4 lá: ảnh ghi "Tính … Tứ Quý" nhưng không ghi số [CHỦ A7 2026-12-13];
  - cóng cộng 10 mỗi heo, 10 mỗi tứ quý: ảnh ghi "Tính 2 và Tứ Quý" nhưng không ghi số [CHỦ A24 2026-12-13];
  - hàng chặt hàng, chặt chồng: giá chặt = giá thối, "A không hoàn" [CHỦ A8 2026-12-13];
- mức giữ 55 / 70 / 85 / 100 lá cho 2–5 người: hệ quả của các dòng trên (§12.6).

## 13. Mậu Binh (gid 4) — KHÁC: cần một bản mới

Nguồn:
- **Client**: bundle `maubinh` (`subgames/maubinh/scripts/T598/`); bộ chấm chi và nhận Mậu Binh dùng chung ở `scripts/T071/MauBinhCheckCard.ts`;
  ảnh `Help/luatCHoiMauBinh.png`, `Help/luatCHoiMauBinh2.png`.
- **Hitclub**: hai ảnh trùng từng byte; `MauBinhCheckCard` giống hệt. `MauBinhController.ts` chỉ khác cách dịch ngược một câu gán
  (`:1319-1321`), cùng nghĩa [ĐO].
- **Bản Sunwin**: họ `Games.MauBinh`, luật L1–L8 ([`../THIET-KE-MAU-BINH.md`](../THIET-KE-MAU-BINH.md) §2). Bộ chấm chi là bản chép
  từng nhánh của client Sunwin (`ClientRules.cs`), đã đối chứng bằng `tools/maubinh-diff`.
- **Bắt gói Mậu Binh Go88 của hệ cũ**: `_ke-thua/tai-lieu-cu/GO88-MAUBINH-HOP-DONG.md` §5. L2, L3, L7 của bản Sunwin đã lấy từ đây.

### 13.1 So với Sunwin

| Điều | Hitclub/Go88: ảnh, nguyên văn (trừ chỗ ghi khác) | Sunwin (L#) | Kết luận |
|---|---|---|---|
| Số người, chia chi | "so với 3 người chơi còn lại"; "5 lá bài chi đầu (1,Dưới), 5 lá cho chi giữa (2) và 3 lá còn lại là chi cuối (3,Trên)" | Bàn 4 ghế, chi 5 / 5 / 3 | KHỚP |
| Thứ tự bộ | Mậu thầu < Đôi < Thú < Xám < Sảnh < Thùng < Cù lũ < Tứ quý < Thùng phá sảnh < "Thùng phá sảnh lớn: 10, J, Q, K, A đồng chất"; "Sảnh bắt đầu từ quân A là sảnh nhỏ nhất, sảnh kết thúc bởi quân A là sảnh lớn nhất" | Như vậy theo chữ. Nhưng bộ chấm chi (client Sunwin, cũng là client Go88) cho A-2-3-4-5 đồng chất 558, bằng thùng phá sảnh lớn | **KHÁC ở một chi**: A-2-3-4-5 đồng chất. Bản 2004 theo ảnh: thùng phá sảnh nhỏ nhất [lead chốt 14/12] (§13.5). Bản 4 giữ điểm client |
| Bộ chấm chi của client | `getMark` và các hàm nó gọi (`MauBinhCheckCard.ts:81-234`). Nhãn trên mỗi chi lúc xếp bài (`MauBinhController.ts:816-818`, chữ của `getTextOfListCard`, `MauBinhCheckCard.ts:250-252`) và hiệu ứng lúc so chi (`MauBinhController.ts:1348-1349`) đọc từ đây | `ClientRules.cs` (chép client Sunwin) | **KHỚP** [ĐO]: 0 chi lệch điểm trên mọi chi 5 lá và 3 lá, nên 0 chi lệch nhãn. Văn bản khác nhau (`checkThung` trả `340 + e[0].N`, `checkTPS` gọi `checkSanh` trên mảng chưa sắp) nhưng không đổi điểm nào. Số đo dưới bảng. Bản 2004 chấm khác client đúng 4 chi, theo ảnh (§13.5) |
| Đơn vị | "Mỗi chi là một lần tiền cược." | 1 chi = 1 cược | KHỚP |
| **Thưởng chi** | "Xám chi cuối: 6 chi. Cù Lũ chi giữa: 4 chi. Tứ Quý chi đầu: 8 chi. Tứ Quý chi giữa: 16 chi. Thùng Phá Sảnh chi giữa: 20 chi. Thùng Phá Sảnh chi đầu: 10 chi." Bắt gói cũ đo được Cù lũ chi giữa = 4. Client không giữ bảng nào: nó hiện số chi server gửi trong `gr[].sc` (`MauBinhController.ts:1117-1138`) | L1, bảng của client Sunwin: Xám chi 3 = 3, Cù lũ chi 2 = 2, Tứ quý chi 2 = 7, TPS chi 2 = 9, Tứ quý chi 1 = 4, TPS chi 1 = 5 | **KHÁC** |
| Mậu Binh (ăn trắng) | "6 Đôi: 8 chi. 3 Sảnh: 8 chi. 3 Thùng: 8 chi. 5 Đôi 1 Xám: 10 chi. Đồng Hoa: 30 chi. Sảnh Rồng: 50 chi. Sảnh Rồng Đồng Hoa: 100 chi." Client nhận theo `getMarkMauBinh` (`MauBinhCheckCard.ts:393-482`); như Sunwin, nó không bao giờ tự nhận Sảnh Rồng Đồng Hoa (`:423-425`) | L3: cùng bảng (lấy từ client Go88) | KHỚP theo bảng. Cách nhận cũng KHỚP [ĐO]: 0 tay lệch, số đo dưới bảng |
| **Sập hầm, sập làng** | "Sập Hầm: Bị phạt thêm 1 lần tổng số chi đã thua cho nhà thắng sập hầm." "Sập Làng: Bị phạt thêm 2 lần tổng số chi đã thua cho nhà thắng sập làng." | L2: cố định +3 và +6 mỗi nhà, cộng dồn. Số đo cũ chỉ có ván không có thưởng chi, nơi "tổng số chi đã thua" = 3 | **KHÁC theo chữ** khi có thưởng chi. Chủ chốt theo ảnh [CHỦ 2026-12-13] (A11) |
| **Báo "Binh lủng" khi hai chi bằng điểm** | Client so điểm `getMark`; bằng điểm thì so các lá từ cao xuống (`soSanhMauThau`, `MauBinhCheckCard.ts:235-249`), ở `MauBinhController.ts:811` | Server so bằng ba hàm của client Sunwin (`FlatScoopsRules.IsFouled`, `FlatScoopsRules.cs:50-57`) | **KHÁC** [ĐO] ở bốn nhóm, chỉ khi hai chi bằng điểm. Số đo dưới bảng; cách chọn ở §13.2. Bản Go88 theo client Go88: `ScaledScoopsRules.IsFouled` (M3) |
| **Binh lủng** | "Binh lủng: Mỗi chi thua đền x2." | L4: cố định 6 chi cho mỗi nhà so chi | **KHÁC theo chữ** khi nhà kia có thưởng chi. Chủ chốt nhân đôi kể cả thưởng [CHỦ 2026-12-13] (A12) |
| Phế | Ảnh và client không ghi. Bắt gói cũ: 2% trên tiền thắng, 7/7 mẫu [ĐO] | L7: 2% | KHỚP. Bản 2004: ảnh không ghi ⇒ lead chốt 14/12: 2% theo số đo này (§13.4) |
| Mức giữ | Ảnh không ghi | (số ghế − 1) × 100 cược: một nhà mất tối đa 100 chi cho một nhà khác | Bản 2004: ảnh không ghi ⇒ lead chốt 14/12: 144 × cược mỗi nhà khác (§13.4). Theo A11 (chủ chốt theo ảnh): 432 × ở bàn 4, chứng minh lại ở bước 2. Nếu sập nhân theo "tổng số chi đã thua", đường chi tối đa là TPS chi đầu 10 + TPS chi giữa 20 + Xám chi cuối 6 = 36, cộng sập hầm 36 và sập làng 72 = 144 > 100 ⇒ giữ 432 × cược ở bàn 4. Nếu cố định thì 36 + 3 + 6 = 45, vẫn giữ 300 × |

Đo nhãn [ĐO] (2026-12-13), `tools/maubinh-diff/go88-labels.mjs`:
- **Cách đo.**
  - Phía client: máy chạy trong ngữ cảnh rỗng nguyên lớp `MauBinhCheckCard.ts`, `decodeCard` (`T604/GameCardSprite.ts`) và khối nhãn
    Xì Tố, cắt từ mã khôi phục. Cách `updateTextBinh` gọi lớp đó (`MauBinhController.ts:781-828`) được viết lại trong máy.
  - Phía server: mã client Sunwin mà `ClientRules.cs` chép. Trước khi so, máy chứng minh đó đúng là bản đã đóng băng: băm module và băm
    điểm của mọi chi trùng `client-oracle.json`, tệp mà `ClientOracleTests` dùng để giữ mã C#.
  - Go88 và Hitclub cho cùng mọi số.
- **Điểm chi**: 2.598.960 chi 5 lá (hai thứ tự) và 22.100 chi 3 lá (sáu thứ tự). **0 chi lệch điểm.** Chỗ lạ của Sunwin cũng có ở Go88:
  A-2-3-4-5 cùng chất được 558, bằng sảnh rồng cùng chất.
- **Nhận Mậu Binh** (`getMarkMauBinh`, nút BÁO BINH): 33.600 tay của `client-naturals.txt` (Mậu Binh dựng sẵn, suýt Mậu Binh, ngẫu nhiên)
  và 600.000 tay ngẫu nhiên. **0 tay lệch.**
- **"Binh lủng"**: so trên mọi cặp dạng chi vừa một bộ bài (455 dạng 3 lá, 7.462 dạng 5 lá; dạng = các mặt, và có cùng chất hay không khi
  năm mặt khác nhau). Lệch đúng bốn nhóm, nhóm nào cũng là hai chi bằng điểm:

  | Chi | Nhóm (bằng điểm) | Số cặp dạng | Client | Server | Luật thường: so đôi, rồi lá lẻ |
  |---|---|---|---|---|---|
  | 3 / 2 | Đôi / Đôi, cùng đôi, cùng lá lẻ cao nhất, lá lẻ thứ hai của chi giữa nhỏ hơn đôi. Vd. 4-4-5 / 2-3-4-4-5 | 1.430 | không lủng | lủng: Sunwin so lá lẻ thứ hai của chi giữa với lá đôi của chi cuối | không lủng: client đúng |
  | 2 / 1 | Mậu Thầu / Mậu Thầu, hai lá cao nhất như nhau, lá thứ ba hoặc thứ tư khác. Vd. 7-6-5-3-2 / 7-6-4-3-2 | 46.740 | lủng | không lủng: lỗi Sunwin "K-Q-9 bằng K-Q-8" (`ClientRules.CompareFive`) | lủng: client đúng |
  | 2 / 1 | Thú / Thú, cùng đôi trên, khác đôi dưới. Vd. 5-4-4-2-2 / 4-4-3-3-2 | 10.439 mỗi chiều | so lá từ cao xuống, lá lẻ lẫn vào: ví dụ trên báo lủng, đảo hai chi thì không | so đôi dưới rồi lá lẻ | server đúng |
  | 2 / 1 | Thùng phá sảnh: sảnh rồng cùng chất ở chi giữa, A-2-3-4-5 cùng chất ở chi 1 | 1 | lủng | không lủng: cùng điểm 558 | lủng: client đúng. Bản 2004 từ §13.5: hai chi không còn bằng điểm (558 / 549), vẫn lủng |

  Tính theo cả tay, số tay client và server báo lủng khác nhau:
  - tệp Mậu Binh: 34 / 33.600 tay;
  - tay xếp ngẫu nhiên: 1.062 / 300.000 tay;
  - tay "gần như đã xếp" (mạnh trước, rồi 0–3 lần đổi chỗ): 19 / 300.000 tay.
- **Xì Tố**: §16.
- **Đột biến** (sửa bản chép trong thư mục nháp, không sửa client). Cả sáu đều đỏ:

  | Đột biến | Máy báo |
  |---|---|
  | `checkThung` lấy lá thấp nhất | 5.108 chi lệch điểm |
  | `soSanhMauThau` không bao giờ trả "lớn hơn" | 1.446.830 cặp lủng lệch |
  | `checkMauBinhDongHoa` luôn −1 | 3.937 tay lệch Mậu Binh |
  | `decodeCard` để A = 1 với Mậu Binh | tay biết trước báo sai |
  | nhãn Xì Tố "samco" thành "thu" | 11.680 tay lệch |
  | một ký tự trong `binh.js` Sunwin | "không phải bản đã đóng băng" |
- **Lệnh** (Go88; Hitclub thêm `--xito subgames/xito/scripts/T772/XiToController.ts`), khoảng 90 giây:
  `node tools/maubinh-diff/go88-labels.mjs --assets <assets> --sunwin C:/SourceCode/Client/_reference_original_js --expect-marks 0
  --expect-labels 0 --expect-fouls 69049 --expect-hands 1115 --expect-naturals 0 --expect-xito 0`.
- **Kho đóng băng** (M3): thêm `--freeze` vào lệnh trên (chạy từ Go88, khoảng 100 giây). Máy ghi
  `backend/tests/Games.MauBinh.Tests/TestData/go88-fouls.json`:
  - phán lủng của client Go88 trên mọi cặp dạng chi vừa một bộ bài: 3.363.100 cặp chi 3 / chi 2 và 54.144.376 cặp chi 2 / chi 1, mỗi cặp
    một byte, thành SHA-256 và bảng đếm; kèm số cặp lệch Sunwin theo nhóm (1.430 / 46.740 / 10.439 × 2 / 1, như bảng trên);
  - Mậu Binh và lủng client thấy trên 633.600 tay của mục "cả tay";
  - băm hai tệp client đã dùng (`MauBinhCheckCard.ts`, `MauBinhController.ts`). Máy cũng đòi phép thử ở `MauBinhController.ts:811` còn
    đúng từng chữ như bản đã chép.

  `Go88ClientOracleTests` dựng lại từng byte bằng `ScaledScoopsRules` và so với kho.

### 13.2 Việc phải làm

Mậu Binh Go88 là một **bản mới** của họ `MauBinh`: bảng thưởng chi khác, bộ chấm chi là của client Go88, có thể khác cả cách tính sập
và lủng. Mã hiện ở tầng họ (một bản); bản thứ hai đến thì tách ngay (`CLAUDE.md` §2). Dự kiến hai bước như Tiến Lên và Sâm (plan
gửi lead cổng sau khi xong Sâm):
1. Tách luật Sunwin thành một bản, bản ghi vàng sinh trước khi sửa mã. **Xong** (2026-12-14, M1 + M2):
   - M1 ghi vàng (`FlatScoopsGoldenTests`);
   - M2 tách: phần khác giữa các bản ở `IMauBinhRules` (thưởng chi, lủng, giá sập hầm / sập làng / lủng, mức mất tối đa với một
     nhà); bản Sunwin là `FlatScoops/FlatScoopsRules`. Bản ghi vàng không đổi một byte.
2. Bản Go88. **Xong** (2026-12-14): luật ở M3 (`ScaledScoops/ScaledScoopsRules`), cắm host ở M4 (mã chuẩn 2004, migration V580, §13.4).
   - bộ chấm chi (`ClientRules.Mark`, `RowMark`) và cách nhận Mậu Binh (`ClientRules.LocalNatural`) dùng lại nguyên: máy đối chứng
     không thấy chi nào, tay nào lệch (§13.1);
   - "Binh lủng" khi hai chi bằng điểm: xem cách chọn dưới đây;
   - bảng thưởng của ảnh; sập và lủng theo A11, A12;
   - chứng minh lại mức giữ.

**Client phải vá gì** [ĐO]: không có gì cho nhãn chi, nhãn Xì Tố hay nút BÁO BINH. Một vá cho điểm của A-2-3-4-5 đồng chất (§13.5), vì
server theo ảnh. Với "Binh lủng" khi hai chi bằng điểm có ba cách.
Lead cổng chọn (a) làm đề xuất của plan Mậu Binh (2026-12-13); chủ duyệt cùng plan. A11, A12 đã có trả lời [CHỦ 2026-12-13]: sập hầm,
sập làng phạt thêm 1 / 2 lần tổng số chi đã thua, kể cả thưởng chi ("Theo ảnh"); binh lủng nhân đôi đúng số chi mỗi chi thua, kể cả thưởng
("Nhân đôi kể cả thưởng"). Plan ghi rõ: nhóm Thú / Thú
(10.439 cặp dạng mỗi chiều) đi theo cách client đọc, khác luật thường.
- **(a) Đã chọn**: bản Go88 lấy đúng phép thử của client Go88: so điểm, bằng điểm thì `soSanhMauThau` (`MauBinhController.ts:811`).
  Bản Sunwin cũng đã lấy đúng phép thử của client Sunwin (`FlatScoopsRules.IsFouled`).
  - Không vá client. Chữ "Binh lủng" người chơi thấy lúc xếp luôn là điều server tính tiền.
  - Ba trong bốn nhóm lệch về đúng luật thường. Riêng nhóm Thú / Thú thì server theo cách client đọc sai luật thường; người chơi vẫn thấy
    chữ "Binh lủng" trước khi gửi bài.
  - Máy đối chứng giữ phép thử này: `go88-labels.mjs --freeze` ghi kho `go88-fouls.json`; `Go88ClientOracleTests` giữ
    `ScaledScoopsRules.IsFouled` đúng kho đó (M3, §13.1).
- (b) Giữ phép thử Sunwin, vá client theo. Không nên: phải chép vào client cả lỗi "K-Q-9 bằng K-Q-8".
- (c) Server so theo luật thường, vá `updateTextBinh` cho nhóm Thú / Thú. Đây là vá người chơi thấy, cần chủ duyệt; server thêm phép so
  mới.

### 13.3 Luật tiền bản Go88 và ma trận cặp [CHỦ 2026-12-14]

**Trả lời của chủ** (hỏi rõ A11, A12, 2026-12-14; bảng §8):
- **"Tổng số chi đã thua"** tính riêng cho từng nhà thắng sập. Đó là tổng chi ba hàng mà nhà bị sập thua đúng nhà ấy, gồm thưởng chi; gọi
  là R. Không lấy cả ván.
- **Sập hầm**: nhà bị sập trả thêm 1 × R.
- **Sập làng**: trả thêm 2 × R với mỗi nhà bị sập, cộng dồn với sập hầm ("Cộng dồn: thêm 3 lần"). Vậy nhà bị sập làng trả R + R + 2R = 4R.
  Điều kiện giữ như Sunwin: sập mọi nhà so chi với mình, ít nhất hai nhà.
- **Binh lủng**: chủ giao agent chọn theo luật dân gian. Agent chọn như sau:
  - nhà lủng trả mỗi nhà so chi 2 × tổng hệ số ba chi của nhà đó, gồm thưởng. Khi không có thưởng, số này là 6, bằng Sunwin;
  - không phạt sập thêm;
  - nhà lủng không tính vào sập làng của ai, như Sunwin.

  Lý do: lủng đã là "thua cả ba chi, đền gấp đôi"; phạt sập thêm nữa thì tính hai lần cùng một lỗi.

**Mức giữ ×1,44 (báo chủ).**
- Sunwin: một nhà mất tối đa 100 chi cho một nhà khác (Sảnh Rồng Đồng Hoa); giữ 300 × cược ở bàn 4.
- Go88: một nhà mất tối đa 144 chi cho một nhà khác, giữ 432 × cược ở bàn 4. Cách tính: hàng tối đa 36 (TPS chi đầu 10, TPS chi giữa 20,
  xám chi cuối 6), cộng sập hầm 36 và sập làng 72.
- Hệ quả: số dư tối thiểu để vào một bàn Mậu Binh Go88 cao gấp 1,44 lần bàn Sunwin cùng mức cược.
- Ván "mức giữ" ở bảng dưới chạm đúng 144 chi mỗi nhà, 432 cả bàn.

**Ma trận cặp.** Sunwin là luật đang chạy; Go88 là luật viết ở bước M3 (`ScaledScoopsRules`).

| Cặp | Sunwin hôm nay | Go88 (M3) |
|---|---|---|
| Mậu Binh × Mậu Binh | Mậu Binh ăn cao hơn ăn đúng mức ăn của nó; bằng nhau thì hoà | Như Sunwin |
| Mậu Binh × lủng | Chỉ mức ăn của Mậu Binh | Như Sunwin |
| Mậu Binh × so chi | Mức ăn của Mậu Binh | Như Sunwin |
| Lủng × lủng | 0 | Như Sunwin |
| Lủng × so chi | 6 | 2 × tổng hệ số ba chi của nhà so chi |
| So chi × so chi, không sập | Mỗi chi thắng ăn hệ số chi của mình: bảng L1 | Như vậy, bảng của ảnh |
| So chi × so chi, sập hầm | Hàng + 3 | R + R |
| Sập làng | Hàng + 3 + 6 với mỗi nhà | R + R + 2R với mỗi nhà |
| Lủng ở bàn có sập làng | Nhà lủng không tính vào sập làng; trả 6 cho mỗi nhà so chi | Không tính vào sập làng; trả 2 × tổng hệ số cho mỗi nhà so chi |

**Ván dựng tay.** Mỗi ô ghi `tp` của từng ghế, theo thứ tự ghế; số tính tay.
- Bài nằm ở `HandBuiltRounds`, dùng chung cho mọi bản. Sunwin được giữ bằng `FlatScoopsGoldenTests` từ bước M1; Go88 bằng
  `ScaledScoopsTests` từ bước M3: cột Go88 tính tay trước, khớp cả 29 ván ngay lần chạy đầu.
- Ván thưởng chi hai ghế: ghế 0 thắng chi có thưởng, thua hai chi kia, nên không ai bị sập.

| Ván | Sunwin | Go88 (M3) |
|---|---|---|
| Thưởng: tứ quý chi đầu | 2 / −2 | 6 / −6 |
| Thưởng: TPS chi đầu | 3 / −3 | 8 / −8 |
| Thưởng: cù lũ chi giữa | 0 / 0 | 2 / −2 |
| Thưởng: tứ quý chi giữa (thắng cả tứ quý chi đầu) | 10 / −10 | 23 / −23 |
| Thưởng: TPS chi giữa (TPS chi đầu thua một TPS lớn hơn) | 3 / −3 | 9 / −9 |
| Thưởng: xám chi cuối | 1 / −1 | 4 / −4 |
| Một chi hoà, không sập | −2 / 2 | −2 / 2 |
| Sập hầm | 6 / −6 | 6 / −6 |
| Sập hầm có thưởng chi (tứ quý, cù lũ, xám) | 12 / −12 | 36 / −36 |
| Sập làng | 24 / −13 / −11 | 24 / −13 / −11 |
| Sập làng có thưởng chi | 36 / −24 / −12 | 144 / −78 / −66 |
| Mức giữ: TPS, TPS, xám A, sập làng ba nhà | 78 / −12 / −26 / −40 | 432 / −120 / −144 / −168 |
| Sập một trong hai nhà | 7 / −7 / 0 | 7 / −7 / 0 |
| Sập làng, thêm một nhà lủng | 30 / −7 / −5 / −18 | 30 / −7 / −5 / −18 |
| Mỗi Mậu Binh × so chi | 8, 8, 8, 10, 30, 50, 100 | Như Sunwin |
| Sảnh Rồng × 6 đôi | 50 / −50 | 50 / −50 |
| 3 sảnh × 6 đôi (cùng 8) | 0 / 0 | 0 / 0 |
| Sảnh Rồng × lủng | 50 / −50 | 50 / −50 |
| Hai lủng | 0 / 0 | 0 / 0 |
| Lủng × so chi | −6 / 6 | −6 / 6 |
| Lủng × so chi có thưởng (tứ quý chi đầu, cù lũ chi giữa) | −6 / 6 | −26 / 26 |
| Sảnh Rồng, lủng, so chi | 100 / −56 / −44 | 100 / −56 / −44 |

### 13.4 Cắm host: mã chuẩn 2004 (M4, 2026-12-14)

- **Một chỗ chọn bản**: `MauBinhVariants` (`Games.MauBinh`). 4 → `FlatScoopsRules`, 2004 → `ScaledScoopsRules`; mã khác ném lỗi, không
  đoán bản. Theo khuôn Sâm 2d (`SamLocVariants`). Ba nơi hỏi ở đây:
  - `MauBinhGame(gameId)`: mức giữ, ván, quyết toán, phế;
  - `MauBinhBotGame(gameId)`: mọi bộ xếp của bot và phép kiểm lủng của bot;
  - trang xem lại ván của admin (`CardReplays`): bản chép ván 2004 đọc theo luật 2004. Đọc theo bản kia thì báo "không đọc được",
    vì máy chủ bản kia không xếp bài như thế.
- **Mọi host** đăng ký cả hai bản và bot của chúng, như Sâm 2 / 2002. Bàn giống hệt bàn Sunwin: bàn 4 ghế, 12 mức cược, đếm ngược 7 giây,
  cùng các lệnh 603–606, 698 của khung bàn. Khác nhau chỉ ở luật.
- **V580** (EF `20261214002000`): công tắc 2004 **đóng**, rồi dòng `game.card_game` 2004 (giữ mỗi ván, như Sunwin). Có trên mọi database,
  kể cả Sunwin. Không có cài đặt bot, không có thiên chia bài, không có tài khoản sổ cái mới.
  - Mở 2004 là việc của chủ, không thuộc M4: `game-switch 2004 open`.
  - Lượt dò game của deploy hỏi mọi game có công tắc: thêm 1 game.
- **Phế 2%** cho cả hai bản (`Settlement.DefaultRakeBasisPoints` = 200). Ảnh không ghi ⇒ lead chốt 14/12. Số dựa trên số đo: bắt gói
  Mậu Binh Go88 của hệ cũ, 7/7 ván có 2% trên tiền thắng [ĐO] (§13.1). Chủ chưa nói gì về phế bản Go88 ⇒ **báo chủ cùng lúc xin mở 2004**.
- **Mức giữ ×1,44** (§13.3): 144 × cược mỗi nhà khác, 432 × ở bàn 4 (Sunwin 100 và 300). Ảnh không ghi ⇒ lead chốt 14/12. Báo chủ cùng
  lúc xin mở 2004.
- **Dây.**
  - Dây Sunwin không bao giờ nói 2004: client Sunwin chỉ biết gid 4, sảnh chỉ trả lời game client hỏi.
  - Dây đời B (client gửi 4, dây ánh xạ 4 ↔ 2004) là việc của làn "Game bài 2 + nhà cái". M4 không chạm dây đời B.
  - `nArr` không gửi trong 202 (lead cổng duyệt). Client vẫn tự bật chế độ "xếp bài mới" ở cài đặt (`PopupSetting.ts:262`). Ở chế độ đó
    nó gửi 608 `{aCs, aiCs}` trong lúc xếp (`MauBinhController.ts:671-694`). Không bản nào nhận 608: socket bỏ khung, đếm
    `realtime.room.commands` loại `unlisted`, không trả lời, không đóng socket, không báo ai. Ván đi tiếp như bàn Sunwin.
  - 603 của client Go88 có thể kèm `nIM`, `nRM`, `nSM` (số lần bấm các nút sắp bài, `MauBinhRequest.ts:35-48`). Server bỏ qua các ô đó.
- **Test** (không cần PostgreSQL):
  - `MauBinhVariantsTests`;
  - `MauBinhGameTests` phần 2004: cùng bàn; mức giữ 144 / 288 / 432; cùng một ván, 602 theo giá mỗi bản; hết giờ thì xếp theo luật Go88;
  - `MauBinhVersionsWireTests`: client Sunwin không bao giờ thấy 2004; 608 ở bàn 4 và bàn 2004, cả hai mã hoá;
  - `MauBinhBotPlayerTests`: bot mỗi bản xếp theo luật bản đó;
  - `CardReplayMauBinhTests`;
  - `TableHostTests`: host có cả 2, 2002, 4, 2004 cho bàn và bot, mỗi mã một lần.

  Phần cần PostgreSQL (lead chạy): `GameSwitchTests` (64 công tắc; 2004 đóng, có dòng `card_game`, không lease), `LiveMigrationTests`.

### 13.5 Thùng phá sảnh A-2-3-4-5: nhỏ nhất, theo ảnh [lead chốt 14/12]

- **Nguồn**: ảnh `Help/luatCHoiMauBinh.png`, trùng từng byte ở Go88 và Hitclub: "Sảnh bắt đầu từ quân A là sảnh nhỏ nhất, sảnh kết thúc bởi
  quân A là sảnh lớn nhất"; "Thùng phá sảnh lớn: 10, J, Q, K, A đồng chất" đứng riêng, trên thùng phá sảnh. Luật chủ 14/12 (qua lead):
  ảnh có thì bắt buộc theo ảnh.
- **Client** (hai client cùng một tệp): `checkTPS` (`scripts/T071/MauBinhCheckCard.ts:223-230`) trả `544 + e[4].N`, quân A đọc 14 ⇒
  A-2-3-4-5 đồng chất được 558, bằng thùng phá sảnh lớn, trên K-high đồng chất (557).
- **Server, chỉ bản 2004**:
  - `ScaledScoopsRules.Mark` chấm A-2-3-4-5 đồng chất **549** (`AceLowStraightFlushMark` = 544 + 5), dưới 2-3-4-5-6 đồng chất (550);
    mọi chi khác như client. Vẫn ở dải thùng phá sảnh ⇒ thưởng 10 / 20 chi không đổi.
  - Thứ tự 2004: thùng phá sảnh lớn 558 > K-high 557 > … > 2-3-4-5-6 550 > A-2-3-4-5 549.
  - Điểm theo bản (`IMauBinhRules.Mark`) dùng ở mọi chỗ: so chi giữa hai người (`RowContest`), thưởng chi, lủng
    (`ScaledScoopsRules.IsFouled`: phép thử của client trên điểm theo ảnh), tự xếp khi hết giờ (`AutoArrange`), bot, chọn chi 1 khi báo
    Mậu Binh (`NaturalSearch`).
  - Bản 4 (Sunwin) không đổi dòng luật nào: `FlatScoopsRules.Mark` là điểm client. Bản ghi vàng M1 xanh nguyên.
  - Không đổi: `MauBinhStrength` của host (chỉ xếp hạng tay cho cần gạt chia bài, không quyết tiền; lead duyệt).
- **Chỗ server và client chưa vá nói khác nhau** (đến khi bản build có vá ra; số của máy đối chứng):
  - Trên mọi chi 5 lá và 3 lá: đúng 4 chi đổi điểm (A-2-3-4-5 đồng chất, mỗi chất một), 558 → 549.
  - Trên mọi cặp dạng chi của kho `go88-fouls.json`: đúng 16 cặp đổi phán lủng, đều ở chi giữa / chi 1. 8 cặp: A-2-3-4-5 đồng chất
    dưới thùng phá sảnh 6-high … K-high (client: lủng; server: không). 8 cặp: ngược lại (client: không; server: lủng).
  - 🔴 Ca có hại: **chi 1 = A-2-3-4-5 đồng chất, chi giữa = K-high đồng chất** (hay bất kỳ 6-high … K-high). Client chưa vá KHÔNG báo
    "Binh lủng", server tính LỦNG ⇒ người chơi thua 2 × số chi mà không được cảnh báo. Rất hiếm: cần hai thùng phá sảnh trong 13 lá.
  - Tự xếp của server không bao giờ đặt tay đó: hết giờ thì thùng phá sảnh kia ở chi 1, A-2-3-4-5 ở chi giữa.
  - 633.600 tay của kho (tệp Mậu Binh + hai luồng 300.000): **0 tay** đổi phán quyết (digest không đổi).
- **Vá client** (làn Client đời B, gói build kế, ưu tiên). Ghi ở `go88/VA-CLIENT.md` và `hitclub/VA-CLIENT.md`, mục "Chờ gói":
  - `checkTPS`: khi `checkSanh(t) === 277` (sảnh A-2-3-4-5) thì trả 549, còn lại giữ `544 + e[4].N`.
  - Dải `> 544` không đổi ⇒ nhãn "TPSảnh", hiệu ứng so chi, Mini Poker, Xì Tố không đổi gì thấy được. Poker chọn 5 lá đẹp nhất trong
    6–7 lá theo điểm này (`PokerController.ts:657-661`): sau vá chọn 2-3-4-5-6 đồng chất thay cho A-2-3-4-5, đúng luật Poker.
  - Sau khi bản build có vá ra: đóng băng lại kho bằng `go88-labels.mjs --freeze`, rồi bài "16 cặp" đổi thành 0. Không đóng băng trước.
- **Test**:
  - `ScaledScoopsTests`: A-2-3-4-5 đồng chất thua mọi thùng phá sảnh khác, hoà chính nó, vẫn là thùng phá sảnh; mọi chi 5 lá / 3 lá chỉ
    đổi đúng 4 chi; K-high ăn chi 1 của A-2-3-4-5 (2004: 10 chi; Sunwin: A-2-3-4-5 ăn 5); tự xếp 96 tay hai thùng phá sảnh không lủng.
  - `Go88ClientOracleTests`: hai ca lệch và ca thùng phá sảnh lớn; đúng 16 cặp dạng.
  - `MauBinhGameTests` (host): hết giờ ở bàn 2004 đặt K-high ở chi 1.

## 14. Liêng (gid 5) — KHỚP luật bài; ba vòng cược trọn (chủ chốt)

Nguồn:
- **Client**: bundle `lieng` (`subgames/lieng/scripts/T585/LiengController.ts`, `LiengScoreUI.ts`); giải mã lá ở
  `T604/GameCardSprite.ts`; ảnh `Help/luatCHoiBaiLieng.png`.
- **Hitclub**: ảnh trùng từng byte; năm tệp của bundle giống hệt sau khi chuẩn hoá `T###` [ĐO].
- **Bản Sunwin**: họ `Games.Lieng`, luật ở [`../THIET-KE-LIENG.md`](../THIET-KE-LIENG.md) §3; ảnh Sunwin
  `Client/assets/base-tableview/data/sprites/luatchoi/lc_lieng.png`.
- **Hệ cũ** (Go88, 2026-09-21/22): `_ke-thua/tai-lieu-cu/GO88-LIENG-HOP-DONG.md` (§10.7 ghi các quyết định của chủ) và máy cược
  `_ke-thua/CardGame-rules/Lieng/Rules/LiengBetting.cs`. Không có bắt gói nào mang tiền.

### 14.1 Luật bài — KHỚP

| Điều | Hitclub/Go88 | Sunwin (`Games.Lieng`) | Kết luận |
|---|---|---|---|
| Số người | Ảnh: "Tối thiểu 2 người chơi và tối đa 9 người chơi." | 2–9 (`Deal.cs:31-33`) | KHỚP |
| Tiền sàn | Ảnh: "Tất cả người chơi sẽ bỏ ra 1 số tiền bằng nhau trước khi ván chơi bắt đầu." | Mỗi ghế đặt đúng mức cược của bàn (`Round.Start`) | KHỚP |
| Điểm | Ảnh: "Quân A được tính 1 điểm. Các quân bài 10, J, Q, K đều được tính 0 điểm." Client cộng các lá `N < 10` rồi lấy dư 10 (`LiengController.ts:740-746`) | `Card.Points` | KHỚP |
| Thứ hạng bộ | Nhãn kết quả `rh`: 12 Sáp, 11 Liêng, 10 Ảnh, 0–9 điểm (`LiengScoreUI.ts:18-33`). Client không so hai tay; hệ cũ, chủ chốt: Sáp > Liêng > Ảnh > điểm | Sáp > Liêng > Ảnh > Điểm (`HandKind`) | KHỚP. Ảnh kể Sáp, Liêng, Ảnh nhưng không ghi bộ nào lớn hơn ⇒ giữ quyết định chủ [CHỦ 2026-09-22] |
| Ảnh | Ảnh: "3 lá bài đều là quân bài Tây (J, Q, K)". Client: có đôi và cả ba lá trên 10 (`:762-765`); J-Q-K rơi vào nhánh Liêng trước (`:749-760`) | Ba lá J/Q/K, không Sáp, không Liêng (L1) | KHỚP |
| **Q-K-A** | Với Liêng, client giữ A = 1 (`GameCardSprite.ts:131-141`), nên chỉ nhận ba mặt liên tiếp trong 1…13. A-2-3 là Liêng; Q-K-A là "1 điểm". Ảnh không nói tới Q-K-A | A đứng hai đầu: Q-K-A là Liêng cao nhất (`Hand.cs:143-151`) | Client KHÁC. **Chủ đã chốt như Sunwin** ở hệ cũ: "A đứng cả hai đầu", và vá client (`GO88-LIENG-HOP-DONG.md` §10.7, §10.8) [CHỦ 2026-09-22]. Vá client: §7. Ảnh ghi "3 lá bài liên tiếp nhau", "A > K > … > 2" và "Quân A được tính 1 điểm", không nói A-2-3 hay Q-K-A ⇒ giữ quyết định chủ |
| So cùng bộ | Ảnh: "Độ lớn các lá bài: A > K > Q > J > 10 > 9 > … > 2"; "Khi 2 đối thủ bằng điểm thì so sánh quân bài có chất cao nhất"; "rô > cơ > chuồn > bích"; "2 Lá lớn nhất cùng chất thì so độ lớn". Hệ cũ, chủ chốt: cùng bộ so theo thang A > K > … > 2; bằng điểm thì lấy lá có chất cao nhất, so chất trước rồi so độ lớn | L2, như vậy; chất ♦ > ♥ > ♣ > ♠ (`Card.cs:86-99`) | KHỚP. Phần ảnh ghi (bằng điểm, thứ tự chất) bắt buộc và đã khớp. So hai Sáp, hai Liêng, hai Ảnh: ảnh không ghi ⇒ giữ quyết định chủ [CHỦ 2026-09-22] |
| Mã lá | Mặt = mã / 4 + 1; chất `S = mã % 4 + 1`: 1 bích, 2 chuồn, 3 rô, 4 cơ (`GameCardSprite.ts:131-132`, `:159-161`) | `Card.cs`: mã % 4 = 0 ♠, 1 ♣, 2 ♦, 3 ♥ | KHỚP |
| Hoà | Không có: chất phân định | Không bao giờ | KHỚP |
| Lật bài | Tối đa 2 lá (`LiengController.ts:1249`); úp rồi thì tắt nút lật (`:836-839`) | `Round.MostShown` = 2; ghế đã úp bị từ chối | KHỚP. Ảnh không ghi ⇒ lead chốt 14/12: như client |
| Người đi đầu | Client không có luật: khung 700 chỉ mang `cs`, `lpi`; ghế đi đầu là `tP` của khung 701 đầu tiên. Hệ cũ xoay mỗi ván (`LiengRoundState.cs:112-113`) | L4: ghế ngay sau người thắng nồi chính ván trước | Ảnh không ghi ⇒ lead chốt 14/12: giữ L4 [SUY] |
| Hết giờ lượt | Đồng hồ 20 s cứng ở client (`:827`). Hệ cũ: còn thiếu tiền thì Úp, đủ thì Xem (`LiengBetting.HetGio`) | L5, như vậy; 20 s ([`../HOP-DONG-LIENG.md`](../HOP-DONG-LIENG.md) §7) | KHỚP. Ảnh không ghi ⇒ lead chốt 14/12: như client |

Đo nhãn [ĐO]: `tools/lieng-diff/go88-labels.mjs` cắt nguyên `decodeCard` và khối chấm của `flipAllCard`
(`LiengController.ts:737-768`) ra khỏi mã client và chạy trên mọi bộ ba lá. Kết quả được so với corpus nhãn của Sunwin
(`backend/tests/Games.Lieng.Tests/TestData/client-labels.txt`); `ClientLabelsTests` giữ server khớp corpus đó.
- Số đo: 22.100 bộ × 6 thứ tự = 132.600 tay. Không bộ nào đổi nhãn theo thứ tự lá.
- Chỉ 64 bộ khác, cả 64 là A-Q-K: client ra "1 điểm", server ra Liêng. Ví dụ A♠ Q♠ K♠ (mã 0 44 48).
- Hitclub cho đúng các con số đó.
- Đột biến, mỗi lần làm trên một bản chép của tệp client:
  - Ảnh tính cả lá 10 (`> 10` thành `> 9`): đỏ, 208 bộ khác. Thêm 144 bộ: sáu tay có đôi và một lá 10 trong ba lá 10/J/Q/K (10-10-J, 10-J-J …), mỗi tay 24 bộ.
  - A = 14 cả ở Liêng: đỏ ngay ở tay biết trước A♠ 2♠ 3♠.
  - Corpus sai một dòng: đỏ, 65 bộ.
  - Không tìm thấy khối chấm: đỏ.
  - Corpus thiếu dòng: đỏ.
  - Vá Q-K-A thử (thêm nhánh `[1, 12, 13]`): 0 bộ khác. Đây là cách kiểm bản vá client: `--expect 0`.

### 14.2 Số vòng cược — ba vòng trọn [CHỦ 2026-12-13]

**Chủ chốt cách 2, "Ba vòng trọn"** (A13, 2026-12-13): như hệ cũ và đúng chữ ảnh. Phần dưới giữ lại các cách đã trình.

Soát theo ảnh 2026-12-14: ảnh ghi "Có tối đa 3 vòng cược", chủ đã chọn cách đọc (A13). Luật thuần đã có bản ba vòng
`ThreeBettingRounds` (bước L1, 2026-12-15; §14.5), và host có bàn của bản đó, mã chuẩn 2005, công tắc đóng (bước L2, 2026-12-15). Bàn
của cổng chơi bản đó khi dây đời B nối 5 ↔ 2005 (làn Game bài 2); tới lúc đó bàn Liêng của cổng vẫn chơi một vòng như Sunwin, lệch với ảnh.

- Ảnh Go88: "Sau đó người chơi bắt đầu cược. Có tối đa 3 vòng cược." Ảnh Sunwin không nói số vòng. Sunwin L3: **một vòng**, tố lại
  không giới hạn (chip tự chặn); hết cược khi mọi ghế còn cược được đã hành động và bằng mức bàn (`Round.cs:620-637`).
- Client không đếm vòng. Nó chỉ chạy theo khung 701 (`tP` là người tới lượt). Nút Tố hiện theo chip, không theo vòng
  (`LiengController.ts:860-873`). Server quyết hết.
- Hệ cũ đọc thành **ba vòng trọn**:
  - hết một vòng (mọi người đã hành động và bằng mức), nó mở vòng mới từ ghế mở;
  - ai cũng hành động lại, tố được tiếp;
  - hết vòng 3 thì lật bài (`LiengBetting.cs`, `MoVongMoi`; `VongToiDa = 3`, `LiengRoundState.cs:120-129`).
  - Tài liệu cũ ghi cách đọc này chưa chốt (§9.1).

Ba cách hiểu. Ví dụ: bàn ba ghế, cược 100. A xem, B tố 100, C theo, A theo.

| # | Cách | Ví dụ đi tiếp thế nào |
|---|---|---|
| 1 | Như Sunwin: một vòng, tố lại không giới hạn | Mọi ghế đã hành động và bằng mức ⇒ lật bài |
| 2 | Như hệ cũ: ba vòng trọn | Vòng 2 mở từ A: cả ba lại Xem/Tố/Úp; rồi vòng 3; hết vòng 3 thì lật bài. Ván không ai tố cũng đi đủ ba vòng (cả bàn bấm Xem ba lần) |
| 3 | Tối đa ba vòng, dừng sớm khi một vòng không ai tố | Vòng 1 có tố ⇒ mở vòng 2; vòng 2 cả bàn xem ⇒ lật bài |

- Cách 1: luật thuần không phải sửa.
- Cách 2 và 3: một bản mới của máy cược trong họ `Lieng`. Làm hai bước như Tiến Lên và Sâm: tách luật Sunwin thành bản, với bản ghi vàng
  sinh trước khi sửa mã; rồi viết bản Go88. Plan gửi lead cổng sau khi chủ trả lời.
- Với cách 2 và 3, lượt quay về mỗi ghế ở đầu vòng mới. Lệnh trùng của client có thể rơi vào lượt mới đó (§7).

### 14.3 Trần tố — client Go88 chào rộng hơn luật (đề xuất cho lead cổng)

> 🔴 Đổi 2026-12-14: không kẹp (lead chọn theo định hướng chủ cùng ngày): server từ chối như Sunwin, vá client chỗ tính sai; khuôn ở [`go88/HOP-DONG-POKER.md`](go88/HOP-DONG-POKER.md) §11. Phần dưới (phương án (a) kẹp ở dây, sáu điều kiện) là lịch sử của quyết định ngày 2026-12-13, giữ để biết vì sao đổi.

Sunwin: tố từ min(mức cược, trần) tới trần. Trần = min(chip mình sau khi theo, chip-sau-khi-theo lớn nhất của các ghế khác **còn
lại**) (`Round.cs:613-619`), trùng popup của client Sunwin ([`../HOP-DONG-LIENG.md`](../HOP-DONG-LIENG.md) §7).

Popup Tố của Go88 (`LiengController.ts:1158-1199`) tính khác ba chỗ:
- Phần phải theo = `currentBet` − cược mình (`:1163`). `currentBet` là `cb` của hành động không-úp cuối cùng (`:847`), không phải mức bàn.
- Ghế khác tính bằng chip hiện có (`r._money`, `:1166`), không trừ phần ghế đó còn phải theo.
- Ghế khác lấy từ `playersPlaying`, dựng lúc chia (`:552`) và không bỏ ghế đã úp.

Các mức trong popup là bội của mức cược, cộng mức trần (`:1176-1188`). `704.b` là phần thêm trên mức theo, như Sunwin. Ba bàn cụ thể,
cược 100, tới lượt ghế in đậm [MÃ]:

| # | Bàn | Trần luật Sunwin | Trần popup Go88 |
|---|---|---|---|
| i | **A** chip 10.000, đặt 100. B chip 50.000, đã úp ở 100. C chip 2.000, vừa tố lên 200 | min(9.800, 1.800) = **1.800** | Tính cả B đã úp: min(9.800, 49.900) = **9.800** |
| ii | A chip 3.100, vừa tố lên 2.100. **B** chip 10.000, đặt 100. C chip 5.000, đặt 100, chưa tới lượt | min(7.900, max(1.000; 2.900)) = **2.900** | Lấy chip hiện có của C: min(7.900, 4.900) = **4.900** |
| iii | A chip 9.000, tố lên 1.100. B chip 600, vừa theo tất tay ở 600. **C** chip 5.000, đặt 100 | min(3.900, 7.900) = **3.900** | `currentBet` = 600 của B: 4.900 − 500 = **4.400**. Không ai có được: C cần 1.000 + 4.400 > 4.900 chip còn lại |

Nếu server giữ luật Sunwin mà không làm gì, ở cả ba bàn người chơi chọn mức trên cùng (mức "tất tay" trong mắt họ) sẽ bị từ chối.
Đề xuất, lead chọn:
- **(a) Dây đời B kẹp**: `704.b` lớn hơn trần thì dùng trần. Luật thuần không đổi.
  - Tiền như hệ cũ nhận cả mức đó: phần không ai theo được thành nồi chỉ ghế đó tranh, về lại ghế đó, không phế.
  - Nhỏ hơn mức tối thiểu thì vẫn từ chối. Client không bao giờ chào mức đó.
- **(b) Vá popup client** theo đúng công thức Sunwin: dùng `maxBet`, chip-sau-khi-theo, chỉ ghế còn lại. Như vậy popup và server khớp
  từng mức như bản Sunwin. Người chơi thấy mức trần đổi nên phải đề xuất trước (`CLAUDE.md` §7).

**Lead cổng chọn (a) 2026-12-13**, với các điều kiện:
- Kẹp là thuộc tính do phương ngữ đời B khai, không rẽ nhánh theo tên cổng. Dây Sunwin giữ nguyên: `704.b` vượt trần vẫn bị từ chối,
  và có test giữ điều đó.
- Kẹp dùng đúng hàm trần của luật thuần (`Round.RaiseRange`, `Round.cs:613-619`). Không viết công thức thứ hai ở tầng dây.
- Chỉ kẹp từ trên xuống. Dưới mức tối thiểu vẫn từ chối.
- Lúc nối dây, test trên PostgreSQL:
  - `704.b` vượt trần ⇒ nhận ở mức trần; tiền giữ và sổ cái đúng bằng trần; khung ra mang mức trần;
  - đột biến: bỏ kẹp ⇒ bị từ chối (đỏ); kẹp lọt sang dây Sunwin ⇒ đỏ.
- Đọc client trước [MÃ], đã đọc 2026-12-13: client không tự trừ tiền sau lệnh tố của chính mình.
  - Sau `requestRaise` (`LiengController.ts:1194`) nó không đổi gì. Khung 704 dội về bị bỏ qua (`:242-246`).
  - Chip lấy từ `fP.m` của 701 (`:851`), cược trên bàn từ `fP.cb` (`:881`), đều là số tuyệt đối.
  - Kẹp ở server vì thế hiện đúng mức trần. Nếu client tự trừ thì phải chuyển sang (b), và (b) cần chủ duyệt.
- **Điều kiện 6** (lead cổng, 2026-12-13; áp cho Liêng, Poker, Xì Tố): chỉ kẹp phần vượt **trần chip**, tức phần không ghế nào còn
  lại theo nổi. Chỉ phần đó tương đương tiền, vì nó vốn cũng quay về ghế đó. **Không bao giờ kẹp im lặng qua một trần do luật đặt.**
  Ví dụ: giữ trần 20 × của Sunwin ở Xì Tố mà hạ 50 × xuống 20 × là đổi mức người chơi đã chọn, trong khi các ghế khác vẫn theo được
  phần đó. Gặp trường hợp ấy thì phải vá thanh tố client (cần chủ duyệt), hoặc dùng bản luật không có trần đó.

Poker (`757.b`) và Xì Tố (`808.b`): lead cổng đồng ý kẹp như Liêng (2026-12-13), đủ các điều kiện trên. Đã bỏ 2026-12-14 (ghi chú đầu mục).

### 14.4 Tiền

| Điều | Hitclub/Go88 | Sunwin | Kết luận |
|---|---|---|---|
| Phế | Client không ghi. Hệ cũ không có số đo Liêng. Ba game bài Go88 có số đo đều 2% (§10.1, §12.2, §13.1) | M3: 2% từng nồi, trên phần lấy từ người khác | Ảnh không ghi ⇒ lead chốt 14/12: 2% (theo backend sẵn có; Liêng chưa có số đo riêng) [SUY] |
| Nồi phụ | Mỗi phần tử `pots` một chồng chip, mỗi nồi một `uid` người ăn (`LiengController.ts:989-1035`) | `Settlement`: mỗi nồi về tay mạnh nhất trong các ghế đã đặt tới nó | KHỚP. Ảnh không ghi ⇒ lead chốt 14/12: như client |
| Mua chip, mức cược | `mMBI`, `MMBI`, `b` do server gửi; client dựng bảng mua chip từ đó (`GO88-LIENG-HOP-DONG.md` §5) | M1, M2: 15 mức; 10 × và 100 × mức cược | Cấu hình bàn, lead đặt lúc nối dây |

### 14.5 Bản ba vòng `ThreeBettingRounds` (mã chuẩn 2005) [CHỦ 2026-12-13; lead chốt 15/12 (ảnh không ghi)]

Plan hai bước, lead cổng duyệt 2026-12-15: L1 luật thuần, L2 host (2005 ĐÓNG trên mọi host). Dây đời B, lệnh trùng (R1, R2) và e2e
hai cổng là việc của làn Game bài 2, theo [`go88/HOP-DONG-LIENG.md`](go88/HOP-DONG-LIENG.md) (§7, §10, §18). Làn đó đã soát hình
dạng sự kiện T6 2026-12-15: khớp.

Luật. Ảnh chỉ ghi "Có tối đa 3 vòng cược"; chủ đọc là ba vòng trọn (A13). Phần còn lại ảnh không ghi ⇒ **lead chốt 15/12**:
- **T1.** Một vòng cược đóng khi mọi ghế còn cược được đã hành động trong vòng đó và đã bằng mức bàn. Đây là điều kiện hết cược của
  Sunwin. Trong một vòng, tố lại không giới hạn. Mức tố như Sunwin (`Round.RaiseRange`).
- **T2.** Vòng 2 và 3 mở ở ghế đi đầu của ván (L4). Ghế đó đã úp hay tất tay thì mở ở ghế kế tiếp còn cược được. Mọi ghế phải hành
  động lại; cược và mức bàn giữ nguyên. Đây là cách của hệ cũ (`GheMoVong`).
- **T3.** Hết vòng 3 thì so bài. Ván dừng sớm, ở bất kỳ vòng nào, khi còn một ghế cược được hoặc không ghế nào: so bài, như Sunwin.
  Còn một ghế thì ghế đó lấy hết.
- **T4** [CHỦ 2026-12-13]. Cả bàn Xem vẫn đi đủ ba vòng.
- **T5.** Hết giờ: đủ mức thì Xem, thiếu thì Úp, ở mọi vòng (L5). Lật bài: tối đa 2 lá cho cả ván, không phải mỗi vòng.
- **T6.** Nước đóng vòng k < 3 được báo bằng MỘT `SeatActed`: nước đó, ghế mở vòng k + 1 (`NextSeat`), và số vòng `BettingRound` = k + 1.
  Không có loại sự kiện mới: dây vẽ thành một `701` (`fP` là nước đó, `tP` là ghế mở). `MaxBet` giữ qua các vòng, vì vá client VL-1
  lấy mức bàn từ `mb` của `701`. Bản một vòng luôn mang `BettingRound` = 1.
- Tiền: một ghế mất tối đa số chip nó mang lên bàn, ở cả hai bản; nồi phụ và phế 2% từng nồi như Sunwin (§14.4).

Mã [MÃ], bước L1 (2026-12-15):
- `LiengRuleSet` có một số: `BettingRounds`. Hai bản: `OneBettingRound/OneBettingRoundRules` (1, Sunwin 5) và
  `ThreeBettingRounds/ThreeBettingRoundsRules` (3, 2005).
- `LiengVariants` là chỗ duy nhất chọn luật theo mã chuẩn; phế 2% cả hai bản; mã lạ ném lỗi.
- `RoundSetup` mang bản luật, bắt buộc. `LiengRoundState.BettingRound` và `SeatActed.BettingRound` mới.
- Bản chép ván giữ dạng 1: bản luật không ghi trong byte, lấy theo mã game của ván (`LiengRoundTranscript.Decode(bytes, rules)`).
- Ở L1, host và trang admin vẫn chỉ có gid 5 (`LiengVariants.Of(5)`).

Mã [MÃ], bước L2 (2026-12-15):
- `LiengGame(gameId)` và `LiengBotGame(gameId)` theo bản: luật lấy từ `LiengVariants`; mọi host đăng ký cả 5 và 2005 (`CardTableHosting`),
  như Sâm Lốc, Mậu Binh, Phỏm. Bàn (cỡ, mức cược, mua chip, đồng hồ, lệnh) giống nhau ở hai bản.
- Bot đọc bàn theo luật bản của nó: biết vòng cược nào là vòng cuối. Một `701` trao lượt cho ghế đã hành động và đã bằng mức bàn
  nghĩa là vòng mới đã mở (T6). "Gần hết ván" (giữ ván dàn sẵn cho người, §4.7 phần E thiết kế bot) chỉ ở vòng cuối. Bot vào lại giữa
  ván bản ba vòng không biết đang ở vòng nào ⇒ không bao giờ coi là gần hết (biết ít hơn, không bao giờ biết nhiều hơn).
- Trang admin phát lại ván theo bản của mã game (`CardReplays`, `LiengVariants.Find`).
- V604 + EF `20261215105000_LiengThreeBettingRounds`: công tắc 2005 ĐÓNG và dòng `game.card_game` với mô hình tiền 2 (chồng chip bàn),
  như V060 của Sunwin. Chỉ thêm hai dòng, không sửa dòng nào, không cần backfill. Dây Sunwin không có 2005.

Kiểm chứng [ĐO], bước L1:
- **Bản ghi vàng Sunwin** (`SunwinGoldenRoundsTests`): 20.000 ván, hạt 20261215, băm SHA-256
  `68dc5395ce2f71caad656379c60ca11974fc79b5f9608fe5185adb5b9800f134`. Commit riêng, trước mọi sửa mã; sau L1 vẫn khớp từng byte.
  Bài đòi đủ mọi đường ván đi: tố, úp, tất tay, máy làm hộ, nồi phụ, phế, từng loại từ chối.
- `ThreeBettingRoundsTests`, có kịch bản:
  - cả bàn Xem đủ ba vòng;
  - tố ở vòng 2 buộc mọi ghế trả lời; mức bàn giữ sang vòng 3;
  - vòng sau mở qua ghế đầu đã úp hay tất tay;
  - so bài sớm khi còn một ghế cược được;
  - úp ở vòng 3 còn một ghế;
  - máy làm hộ ở vòng 2;
  - lật tối đa 2 lá cả ván;
  - bản chép ván chỉ phát lại được bằng luật của nó;
  - ván dựng sẵn cho ca d của hợp đồng dây (ghế đi đầu đóng vòng 1 bằng Theo sau một lần Tố rồi mở vòng 2: hai ghế, cược 100, 1.000 chip,
    "2♠ 3♣ 7♦" với "Q♠ K♠ A♠").
- `RoundPropertyTests`: 100.000 ván ngẫu nhiên mỗi bản.
  - Bản ba vòng đi đủ: vòng 2, vòng 3, mở qua ghế đầu, ghế đóng vòng cũng là ghế mở vòng sau, so bài sớm.
  - Mỗi lần mở vòng kiểm: mọi ghế chưa hành động; mọi ghế cược được đã bằng mức bàn; đúng ghế mở. So bài trước vòng cuối chỉ khi còn
    ≤ 1 ghế cược được.
  - Bản Sunwin không bao giờ có vòng 2.
- 8 đột biến, cả 8 đỏ (nhật ký 2026-12-15).

Kiểm chứng [ĐO], bước L2:
- **Bản ghi vàng bàn thật Sunwin** (`LiengTableRunTests`, commit riêng trước mọi sửa host): 120 bàn ngẫu nhiên, 429 ván, băm SHA-256
  của mọi khung mọi socket nhận và mọi lần quyết toán: `81b96bb797e941de0f7fc934faf32118878c4d76df0d13d93e67c3704799d5ad`. Sau L2 vẫn khớp.
- Chạy bàn ngẫu nhiên giờ chạy cả hai bản, cùng các phép kiểm lá ẩn và tiền. Bản 2005 phải có ván tới vòng 2 và vòng 3; bản 5 không bao giờ có.
- Một ván 2005 ở bàn thật, khung từng nước: nước đóng vòng là một `701` có `tP` là ghế mở vòng sau; máy làm hộ ở vòng 2; quyết toán.
- Dây Sunwin không bao giờ nói 2005, cả hai mã hoá, kể cả khi cả hai bản đều mở (`LiengVersionsWireTests`).
- Bot theo bản; phát lại admin theo bản; mọi host có 5 và 2005 đúng một lần.
- PG (lead chạy): một ván 2005 bốn ghế qua ba vòng, có tất tay và hai nồi phụ, sổ cân; V604 trên DB đã có bàn, chỗ ngồi, lần mua
  chip và ván Liêng Sunwin ở mọi trạng thái; `GameSwitchTests` 72 dòng; `LiveMigrationTests`.

Còn lại:
- Dây đời B, R1 / R2, e2e: làn Game bài 2.
- Vá nhãn Q-K-A của client (§7).
- Mức tố: không kẹp (đổi 2026-12-14, ghi chú đầu §14.3); vá client VL-1 ([`go88/HOP-DONG-LIENG.md`](go88/HOP-DONG-LIENG.md) §11).

## 15. Poker (gid 6) — KHỚP

Nguồn:
- **Client**: bundle `poker` (`subgames/poker/scripts/T650/PokerController.ts`); ảnh `Help/luatCHoiPoker.png`, `Help/luatCHoiPoker2.png`.
- **Hitclub**: hai ảnh trùng từng byte; bốn tệp của bundle giống hệt sau khi chuẩn hoá `T###` [ĐO].
- **Bản Sunwin**: họ `Games.Poker` (No-Limit Texas Hold'em), luật R1–R23 ([`../THIET-KE-POKER.md`](../THIET-KE-POKER.md) §3).
- Hệ cũ không có Poker (`THIET-KE-POKER.md` §2).
- **Soát theo ảnh** 2026-12-14: popup luật (`resources/Help/PopupHelpPoker.prefab`) không có chữ (0 `_string`), chỉ có hai ảnh. Lead
  cổng chốt P1, P2 và các dòng ảnh không ghi ngày 14/12.

| Điều | Hitclub/Go88 | Sunwin (R#) | Kết luận |
|---|---|---|---|
| Bộ bài, sảnh | Ảnh: 52 lá, "2 < 3 < … < K < A"; A làm lá thấp nhất cho sảnh "A,2,3,4,5" | R14 | KHỚP |
| Chia, vòng cược | Ảnh: 2 lá tẩy, rồi 3 / 1 / 1 lá chung; "tổng cộng sẽ có 4 vòng cược" | Hold'em | KHỚP |
| Mù | Client tự đặt mù nhỏ = `b`, mù lớn = `2b`, mức bàn lúc chia = `2b` (`PokerController.ts:709-721`, `:741`). Ảnh ghi "1/10 Tẩy" và "2/10 Tẩy" — chỉ khớp ở tỉ lệ 1 : 2; mã client là nguồn | R3: SB = `b`, BB = `2b`, không ante | KHỚP. P1: "Tẩy" mơ hồ (ảnh dùng "Bài tẩy" cho hai lá tẩy; mã client không có chữ này) ⇒ lead chốt 14/12: SB = `b`, BB = `2b` như client, không suy gì thêm từ "Tẩy" |
| Người chia, vị trí mù | Ảnh: người chia "luân phiên thay đổi theo chiều kim đồng hồ"; SB bên trái người chia, BB kế bên trái SB. Client không tự suy: ghế mù và người chia đến từ server (`setBlind`, `setDealer`, `:709-728`) | R4, R5 | KHỚP. P2: ảnh tả bàn từ 3 người; đọc theo chữ thì ở bàn hai người người không chia là SB ⇒ lead chốt 14/12: giữ R5 (Hold'em chuẩn: bàn hai người thì nút là SB) |
| Chiều | Ảnh: "Dealer (D) sẽ luân phiên thay đổi theo chiều kim đồng hồ"; "Small Blind (SB) người ngồi bên trái Dealer (Theo chiều kim đồng hồ)". `PokerController` ghi đè `sortVectorPlayers`, xếp `sit` giảm dần (`:1319-1323`); ô theo `POS3`/`POS5`/`POS7`/`POS9` của `T606/GameController.ts:176-200`; ô trong `subgames/poker/_frompack/PokerViewModel_c765e669.prefab` cùng bố cục 9 ô với Xì Tố (§16) [ĐO]. `sit` tăng dần đi theo chiều kim đồng hồ | Nút sang ghế kế tăng dần (`Deal.ChooseButton`, `Deal.cs:147-160`); SB là ghế sau nút (`Round.cs:364`) | KHỚP, cùng điều kiện nối dây như §10.1: `sit` là số ghế của ván |
| Kết một vòng | Ảnh: "Một vòng cược chỉ kết thúc khi tiền cược của tất cả mọi người đều ngang bằng nhau và không ai Tố tiếp." | R7 | KHỚP |
| Tố ít nhất, các nấc | Nấc `b`, `2b`, … dưới trần, rồi chính trần; trần ≤ `b` thì chỉ có trần (`:451-462`) | R9: ≥ `b`, hoặc cả trần khi trần < `b`. Client Sunwin nới bước để ≤ 100 nấc; server nhận mọi mức trong khoảng | KHỚP |
| **Trần tố** | Trần = chip mình sau khi theo; là ghế giàu nhất thì lấy chip-sau-khi-theo lớn thứ hai (`:435-450`). Danh sách là `this.players` chưa úp (`state != 1`). Trong ván, `this.players` chỉ gồm ghế được chia và chính mình: `locPlayingPlayer` dựng lại nó ở `750` và `202`, ghế không được chia vào hàng chờ (`T606/GameController.ts:885-907`) [MÃ, đọc lại 2026-12-14; bản trước ghi [SUY] rằng ghế ngồi chờ cũng được tính: sai] | R8: cùng công thức, chỉ trên các ghế còn bài | KHỚP khi hai bên cùng trạng thái. Không kẹp (lead chọn 2026-12-14, theo định hướng chủ cùng ngày): server từ chối như Sunwin; client cần một vá để nút không treo sau lời từ chối: [`go88/HOP-DONG-POKER.md`](go88/HOP-DONG-POKER.md) §11 |
| Quyền tố | Nút Tố ẩn khi không còn nấc nào, không đủ để theo, hoặc ví hay chip bằng 0 (`:853-871`) | R10: theo client | KHỚP |
| Tất tay, nồi phụ | Ảnh: người tất tay "chỉ có thể ăn được số tiền trong Pot tính đến thời điểm Tất tay". Client vẽ nhiều nồi (`setPots`, `updatePots`, `:903-1082`) | R11, R15 | KHỚP |
| Chia nồi khi hoà | Ảnh không nói. Client không đọc người ăn từng nồi; mỗi ghế tự hiện `mX` của nó (`finishThisGame`, `:1115-1131`), nên nhiều người thắng hiện được | R16: chia đều, chip lẻ cho người hoà đầu tiên sau người chia | KHỚP. Ảnh không ghi ⇒ lead chốt 14/12: R16 |
| Chấm bài | Client không tự chấm: `getCombination` rỗng (`:1317-1318`). Nhãn kết quả từ `rh` 0–9: Mậu thầu, Đôi, Thú, Xám, Sảnh, Thùng, Cù lũ, Tứ Quý, Thùng Phá Sảnh, TPS Thượng (`:1180-1232`); lá thắng sáng lên theo `ph` | R14: cùng 10 nhãn, cùng số | KHỚP |
| Đồng hồ lượt | 20 s (`:835`) | R22: 20 s | KHỚP. Ảnh không ghi ⇒ lead chốt 14/12: như client |
| Chip tối thiểu để được chia | Client tự mở popup nạp khi chip < `2b` (`:1306`) | R21: `2b` | KHỚP. Ảnh không ghi ⇒ lead chốt 14/12: như client |
| Phế | Client không ghi; không có số đo | R17: 2% từng nồi | Ảnh không ghi ⇒ lead chốt 14/12: 2% (theo backend sẵn có; Poker chưa có số đo riêng) [SUY] |
| Mua chip | `mMBI`, `MMBI` do server gửi (`withdrawMoney`, `:1373-1387`) | R20: 40 × / 200 × `b` | Cấu hình bàn, theo backend sẵn có (lead chốt 14/12) |

Việc phải làm: luật thuần không đổi. Hai việc dây ở §7.

## 16. Xì Tố (gid 7) — KHÁC: không trần tố, tố từ lá thứ ba (chủ chốt)

Nguồn:
- **Client**: bundle `xito` (`subgames/xito/scripts/T771/XiToController.ts`); ảnh `Help/luatCHoiXiTo.png`.
- **Hitclub**: ảnh trùng từng byte; ba tệp của bundle giống hệt sau khi chuẩn hoá `T###` [ĐO].
- **Bản Sunwin**: họ `Games.XiTo`, luật X1–X17 ([`../THIET-KE-XI-TO.md`](../THIET-KE-XI-TO.md) §3); ảnh Sunwin
  `Client/assets/base-tableview/data/sprites/luatchoi/lc_xito.png`.
- Hệ cũ không có Xì Tố.

| Điều | Hitclub/Go88 | Sunwin (X#) | Kết luận |
|---|---|---|---|
| **Bộ bài** | Ảnh không nói số lá. Client không tính tới lá 2: với Xì Tố, mã của lá 2 thành 15, lớn hơn A (`GameCardSprite.ts:139`) | X1: 32 lá 7…A. Ảnh Sunwin: "chỉ sử dụng 32 lá bài bao gồm các quân bài từ 7 đến A" | Ảnh không ghi ⇒ lead chốt 14/12: 32 lá như Sunwin (câu hỏi A14 nêu "như Sunwin", chủ không chọn khác, 2026-12-13) |
| Chất | Ảnh: "Chất gồm ♠ > ♥ > ♦ > ♣" | X2, như vậy | KHỚP |
| Thứ hạng bộ | Ảnh: Thùng phá sảnh > Tứ Quý > Cù lũ > Thùng > Sảnh > Xám chi > Thú > Đôi > Mậu thầu. Nhãn tự chấm cùng thứ tự (`XiToController.ts:640-676`) | X3 | KHỚP |
| Sảnh có A thấp | Ảnh không nói. Bộ chấm client chỉ nhận A thấp kiểu A-2-3-4-5 (`:1350-1375`), không có trong bộ 32 lá | X4: không | KHỚP. Ảnh không ghi ⇒ lead chốt 14/12: không có |
| So cùng bộ | Ảnh chỉ có thứ tự chất | X5 | Ngoài thứ tự chất, ảnh không ghi ⇒ lead chốt 14/12: như X5 [SUY] |
| Lật bài tẩy | Ảnh: chia 2 lá, "người chơi phải mở 1 lá (lá còn lại úp)". Client: đồng hồ chọn 10 s (`:815`); khung 802 như Sunwin (`:313-326`) | X6 | KHỚP |
| Ai tố trước | Ảnh: "người đầu tiên sẽ là người có độ lớn bài lớn nhất" | X7 | KHỚP |
| Chiều vòng tố | Ảnh: "vòng tố đi theo chiều kim đồng hồ". `XiToController` ghi đè `sortVectorPlayers`, xếp `sit` **giảm dần** (`:1453-1457`); lớp gốc `T606/GameController.ts:473-477`, và cả Tiến Lên, xếp tăng dần. Ghế đặt theo `POS3` = [0, 5, 4], `POS5` = [0, 7, 5, 4, 2] (`:117-124`, `:1478-1493`). Ô trong `subgames/xito/_frompack/XiToViewModel_238531d8.prefab`: 0 dưới (−21, −229), 2 trái (−600, −145), 4 trên trái (−430, 220), 5 trên phải (430, 220), 7 phải (600, −145) [ĐO]. Người có `sit` kế trên mình ngồi ô cuối của `POS`: dưới → trái → trên trái → trên phải → phải là chiều kim đồng hồ (đã thử tay bàn 3, 4, 5 người). Hitclub (`T772`) giống hệt | Lượt theo ghế tăng dần (`Round.cs:785`) | KHỚP, cùng điều kiện nối dây như §10.1: `sit` là số ghế của ván |
| **Vòng cược đầu** | Ảnh: "… người chơi phải mở 1 lá … Sau đó dùng cọc bài còn lại chia cho mỗi người 1 lá (lá bài này sẽ lật công khai). Người chơi có thể bắt đầu tố". Đọc theo chữ: chỉ tố từ lá thứ ba, ba vòng cược. Client nhận được cả hai luồng: 802 có `tP` thì mở cược ngay sau khi lật tẩy (`:320-325`); không có `tP` thì chờ 803 | X8: tiền sàn là cược vòng 1, vòng 1 mở ngay sau khi lật tẩy (Xem được); bốn vòng | **KHÁC**: tố từ lá thứ ba, ba vòng [CHỦ 2026-12-13] (A14 b) |
| **Trần tố** | Không có giới hạn 20 ×: ảnh không nói; thanh tố đi từ `b` tới trần, bước `b` (`setBetsListView`, `:418-453`). Trần cùng công thức với Poker (§15), chỉ trên các ghế được chia chưa úp: trong ván, `this.players` là các ghế trong `lpi` và chính mình (`:700-717`), ghế ngồi vào sau vào hàng chờ [MÃ, đọc lại 2026-12-14; bản trước ghi rằng ghế ngồi chờ cũng được tính: sai] | X9: phần tố thêm từ 1 × tới 20 × mức cược, hoặc đúng bằng trần (tố tất). `Round.MostRaiseStakes` = 20 (`Round.cs:413-414`, `:763`). Ảnh Sunwin: "Số tiền tố thêm giới hạn từ 1-20 lần tiền cược của bàn" | **KHÁC**: không giới hạn [CHỦ 2026-12-13] (A14 a) |
| Thao tác | Ảnh: Tố, Theo, All-in, Úp. Client có cả Xem (`onXemClick`, `:411-417`) | X8–X10 | KHỚP |
| Đồng hồ lượt | 20 s (`:826`) | X14, X15 | KHỚP. Ảnh không ghi ⇒ lead chốt 14/12: như client |
| Chip tối thiểu | Client mời nạp khi chip < `b` (`:1243`) | X8: tiền sàn = `b` | KHỚP |
| Phế | Client không ghi; không có số đo | X13: 2% từng nồi | Ảnh không ghi ⇒ lead chốt 14/12: 2% (theo backend sẵn có; Xì Tố chưa có số đo riêng) [SUY] |
| Mua chip | Server gửi | X14: 10 × / 100 × | Cấu hình bàn |

Nhãn bài tự chấm của client: mỗi vòng, client chấm các lá của chính mình bằng bộ chấm chung của Mậu Binh
(`MauBinhCheckCard.getMark`), rồi hiện nhãn (`XiToController.ts:640-677`). **KHỚP** [ĐO], `tools/maubinh-diff/go88-labels.mjs` (§13.1):
- máy chạy nguyên khối nhãn đó trên mọi tay của bộ 32 lá: 496 tay 2 lá, 4.960 tay 3 lá, 35.960 tay 4 lá, 201.376 tay 5 lá;
- tay 5 lá so với kho nhãn Sunwin mà `ClientLabelsTests` giữ `Hand.Label` theo; tay 2–4 lá so với cách `Hand.cs` gom bộ (`:135-150`);
- **0 tay lệch**, ở Go88 và Hitclub (Hitclub: `T772/XiToController.ts`).

Việc phải làm:
- Chủ chốt cả hai (A14, 2026-12-13): bỏ trần 20 × và tố từ lá thứ ba. Đó là đổi luật: một bản mới của họ `XiTo`. Làm hai bước như
  Tiến Lên và Sâm; plan lead cổng duyệt 2026-12-15 (§16.1).
- Trần tố: không kẹp (đổi 2026-12-14, §14.3). Không có trần 20 × nên thanh tố của client không chào quá trần luật [MÃ, đọc 2026-12-14:
  [`go88/HOP-DONG-XI-TO.md`](go88/HOP-DONG-XI-TO.md) §11.1]. Sau một lời từ chối client khoá mọi nút tới lượt sau: vá VXT-1 (§11.3 của
  hợp đồng đó).

### 16.1 Bản `UncappedThreeStreets` (mã chuẩn 2007) [CHỦ 2026-12-13; lead chốt 14/12 (ảnh không ghi); plan duyệt 15/12]

Plan hai bước, lead cổng duyệt 2026-12-15: X1 luật thuần, X2 host (2007 ĐÓNG trên mọi host, V607 + EF `20261215108000`–`108959`).
Dây đời B (D1–D6) và e2e hai cổng là việc của làn Game bài 2, theo [`go88/HOP-DONG-XI-TO.md`](go88/HOP-DONG-XI-TO.md) §7, §8, §13, §18.
Luồng sự kiện theo L-X1 của hợp đồng đó (lead duyệt 14/12).

Luật:
- **(a) Không trần tố 20 ×** [CHỦ 2026-12-13, A14 a]. Tố thêm từ 1 × mức cược tới trần = min(chip mình sau khi theo, chip-sau-khi-theo lớn
  nhất của ghế khác chưa úp); tố tất đúng bằng trần. Trần của thanh tố client bằng đúng trần này (hợp đồng dây §11.1).
- **(b) Tố từ lá thứ ba** [CHỦ 2026-12-13, A14 b]:
  - Lúc mọi ghế đã chọn, hay hết giờ chọn (máy lật lá thấp, X6): lật tẩy, không ai mở cược. Cùng bước, mỗi ghế nhận lá thứ ba ngửa, và
    vòng cược đầu (vòng 2 theo số lá ngửa) mở ở ghế có hai lá ngửa mạnh nhất trong các ghế cược được (X7).
  - Tiền sàn: trong pha chọn tẩy là cược của mọi ghế, mức = `b`, như Sunwin. Lúc mở vòng đầu thì gom vào nồi: cược vòng 0, mức 0.
  - Còn dưới hai ghế cược được sau tiền sàn ⇒ lật tẩy rồi kết ván ngay, chia nốt, như Sunwin.
  - Ba vòng cược (lá thứ 3, 4, 5); hết vòng 4 thì so bài, như Sunwin.
- Còn lại theo Sunwin, lead chốt 14/12 (ảnh không ghi): 32 lá, phế 2%, đồng hồ, máy làm hộ.

Mã [MÃ], bước X1 (2026-12-15):
- `XiToRuleSet` có `FirstBettingStreet` và `MostRaiseStakes`. Hai bản: `CappedFourStreets/CappedFourStreetsRules` (1, 20; Sunwin 7) và
  `UncappedThreeStreets/UncappedThreeStreetsRules` (2, không trần; 2007).
- `XiToVariants` là chỗ duy nhất chọn luật theo mã chuẩn; mã lạ ném lỗi.
- `RoundSetup` mang bản luật, bắt buộc.
- Lúc lật tẩy, bản 2007 phát `CardsRevealed` (`FirstSeat` null) rồi `StreetDealt`. `StreetDealt` có `Closing` null, `Street` 2, nồi là
  tiền sàn. `Closing` chỉ null ở đúng chỗ này.
- Bản chép giữ dạng 1: bản luật lấy theo mã game của ván (`XiToRoundTranscript.Decode(bytes, rules)`).
- `SeatMemory` mang bản luật. `SuperExpertBrain` giữ hằng 20 của não bot (`PersonPaysMostStakes`), không phải luật.
- Ở X1 host, bot và trang admin còn chỉ có gid 7. Khung `803` (`XiToFrameTypes.cs`) từ chối một vòng không có nước đóng; X2 thay bằng
  bỏ `fP` (Q3, cách A, lead duyệt 15/12).

Kiểm chứng [ĐO], bước X1:
- **Bản ghi vàng Sunwin** (`SunwinGoldenRoundsTests`): 20.000 ván, hạt 20261215, băm SHA-256
  `e60ef8ccf958c8ed46b1cfe3535f86974fa4958cbb86b1392c19f0554c5007f1`. Commit riêng, trước mọi sửa mã; sau X1 vẫn khớp từng byte. Mỗi
  `StreetDealt` của Sunwin phải có nước đóng, nếu không thì bài ném lỗi.
- `UncappedThreeStreetsTests`, 9 bài; `RoundPropertyTests`: 100.000 ván ngẫu nhiên mỗi bản.
- 7 đột biến, cả 7 đỏ (nhật ký 2026-12-15).

Mã [MÃ], bước X2 (2026-12-15):
- `XiToGame(gameId)` và `XiToBotGame(gameId)` lấy bản từ `XiToVariants`: luật, phế 200. Mọi host đăng ký 7 và 2007, bàn và bot
  (`CardTableHosting`), như Liêng 5/2005.
- `XiToBotPlayer` mang bản luật: trần tố bot đọc là trần của bản. Bot đọc vòng cược mở không cần sửa: `803` có `ps` mà không `fP` vẫn là
  "sang vòng mới", số vòng = số lá ngửa.
- `XiToFrames.StreetDealt` nhận `closing` null ⇒ không ghi `fP` (Q3, cách A). Quy ước `fP:{uid:""}` chỉ ở dây đời B (D3, làn Game bài 2),
  không bao giờ trên dây Sunwin.
- Trang admin phát lại ván theo `XiToVariants.Find(gameId)`.
- V607 + EF `20261215108000_XiToUncappedThreeStreets`: `game_switch(2007)` **đóng**, `card_game(2007, money_model 2)`. Chỉ chèn hai dòng,
  không backfill; không dòng bot, không cần gạt chia bài.

Kiểm chứng [ĐO], bước X2:
- **Bản ghi vàng bàn thật Sunwin** (`XiToTableRunTests`, 120 bàn × 4 ván, qua `TableActor`): SHA-256 mọi khung mọi socket nhận và mọi
  quyết toán, `ddc8e8569e7e6fe95a7ff5286f2f3dc74ee0fd8408b8f970d338acf8a8ff5daf` (441 ván). Commit riêng, trên mã sau X1; sau X2 vẫn khớp.
- Bàn thật chạy ngẫu nhiên theo từng bản (7, 2007). Ở 7 mọi `803` có `ps` đều có `fP`; ở 2007 chỉ `803` mở lá thứ ba không có `fP`.
  Thêm một ván 2007 viết tay từng khung tới `804` (hai nồi 3.000 / 2.400, phế 64), và tố 21 × được nhận.
- Dây Sunwin không bao giờ nói 2007 (hai bộ mã); mỗi bản có trên host đúng một lần; bot mỗi bản đọc trần của bản mình; phát lại admin
  theo bản.
- 6 đột biến, cả 6 đỏ (nhật ký 2026-12-15). Phần PostgreSQL (ván 2007 có hai nồi phụ, V607 trên bàn và ván Sunwin có sẵn, 73 công tắc):
  lead cổng chạy.

Còn lại:
- Dây đời B (D1–D6, `fP:{uid:""}` ở D3), e2e giao diện (vào bàn qua 315 ở gói P2): làn Game bài 2. Vá client VXT-1, VXT-2: làn Client.

## 17. Phỏm (gid 8) — KHÁC: bảng tiền, Ù gửi, điều kiện đền; theo ảnh, lead chốt 14/12

Nguồn:
- **Client**: bundle `phom` (`subgames/phom/scripts/T646/PhomController.ts`); kiểu kết quả `EPhomRank` (`T063/GameDefine.ts:195-209`).
  Hai ảnh luật: `Help/luatCHoiPhom.png` (gọi là **ảnh 1**: luật chơi, luật tính tiền) và `Help/luatCHoiPhom_2.png` (**ảnh 2**: tính
  cược).
- **Hitclub**:
  - hai ảnh trùng từng byte; `PhomMessageHandler.ts`, `PhomCardPack.ts`, `PhomRank.ts`, `PhomScene.ts` giống hệt sau khi chuẩn hoá
    `T###` [ĐO];
  - `PhomController.ts` là một bản dịch ngược khác: tên biến khác, vài chỗ vị trí ghế và nối lại khác. Các chỗ chạm luật dẫn dưới đây
    (khung ăn, `cmc`, tự báo ù, đồng hồ, khung kết ván) cùng hình [ĐO];
  - `GameDefine.ts` chỉ khác tên vài cảnh.
- **Bản Sunwin**: họ `Games.Phom`, luật chủ duyệt 2026-10-26 ([`../HOP-DONG-PHOM.md`](../HOP-DONG-PHOM.md) §8). Ảnh Sunwin:
  `Client/assets/base-tableview/data/sprites/luatchoi/lc_phom.png`. Bản Sunwin theo bộ luật Tá Lả phổ biến, không theo chữ ảnh Sunwin.
- Hệ cũ không có luật Phỏm (`_ke-thua/CardGame-rules/` chỉ có Ba Cây, Liêng, Mậu Binh, Tiến Lên).

Hai ảnh Go88 ghi ngược nhau ở hai dòng:
- ảnh 1: "Ù tròn: X10 lần tiền cược", "Ù khan: X5 lần tiền cược";
- ảnh 2: "Ù tròn: X5 lần tiền cược", "Ù khan: X10 lần tiền cược".

Ảnh Sunwin ghi như ảnh 1 ("ù tròn = ăn 10 lần tiền cược của mỗi người", "ù khan = ăn 5 lần"). Mã Sunwin tính cả hai bằng 5.

| Điều | Hitclub/Go88 | Sunwin | Kết luận |
|---|---|---|---|
| Bộ bài, điểm | Ảnh 1: 52 lá; A = 1, J / Q / K = 11 / 12 / 13 | §8.1, §8.5 | KHỚP |
| Nọc | Client đếm nọc `4 × số ghế − 1` (`PhomController.ts:583`) | `Deal.StockSize` (§8.1) | KHỚP |
| Lượt | Ảnh 1: ăn lá người trước vừa đánh hoặc bốc một lá từ nọc; gửi bài vào phỏm của người đã hạ | §8.1 | KHỚP |
| Đồng hồ lượt | 20 s (`startCountDown(20)`, `:585`, `:1082`); nối lại theo `rmT` / `tft` (`:277`) | 20 s (HOP-DONG-PHOM §10). Ảnh Sunwin ghi 30 s, client Sunwin vẽ 20 s | KHỚP. Ảnh Go88 không ghi ⇒ lead chốt 14/12: 20 s như client |
| Hạng, Móm | Ảnh 1: về nhì 1, ba 2, bét 3; móm 4. Ảnh 2 thêm "Cháy: X4" | §8.3: 1 / 2 / 3; móm 4 (`Settlement.cs:238-241`) | KHỚP. "Cháy" (ảnh 2) là móm (ảnh 1), cùng 4: lead chốt 14/12 |
| Bằng điểm | Ảnh không nói | Ai hạ trước thì hơn (§8.5). Ảnh Sunwin: "người hạ bài sau sẽ bị xử thua" | KHỚP. Ảnh không ghi ⇒ lead chốt 14/12: ai hạ trước thì hơn |
| Ăn chốt | 4, cả hai ảnh | 4 (`FlatEatsRules.FinalEatStakes`, `Games.Phom/FlatEats/FlatEatsRules.cs:21`) | KHỚP |
| **Ăn lá thường** | Ảnh 2: "Ăn bài lần 1: X1", "Ăn bài lần 2: X2". Ảnh Sunwin cũng ghi "ăn 2 lá = 2 lần cược của người bị ăn" | 1 mỗi lá (`FlatEatsRules.EatStakes`, `:18`) | **KHÁC** ⇒ theo ảnh: F1 (§17.1) |
| Ù thường | 5, cả hai ảnh | 5 (`FlatEatsRules.WinStakes`, `:15`) | KHỚP |
| **Ù tròn, Ù khan** | Ảnh 1: 10 / 5. Ảnh 2: 5 / 10 | 5 / 5 (§8.3) | **KHÁC** theo cả hai ảnh. Hai ảnh mâu thuẫn ⇒ lead chốt 14/12: 10 / 5 theo ảnh 1 (§17.1) |
| **Ù gửi** | Ảnh 2: "Ù Gửi: X5". Client không có kiểu kết quả riêng cho nó (`GameDefine.ts:195-209`) | Không có: hạ và gửi không được làm trống tay (§8.1, §8.7) | **KHÁC** ⇒ theo ảnh: F2 (§17.1) |
| **Đền** | Ảnh 2: "Ù đền: Trả toàn bộ tiền cho người Ù". Ảnh 1 ghi điều kiện: "Nếu ván bài kết thúc với ù và ù này xảy ra trong vòng cuối, người cuối cùng ăn bài trong vòng này (nếu có) sẽ đền". Không ảnh nào nói tới ăn 3 lá | Người ù đã ăn 3 lá của cùng một ghế thì ghế đó đền 5 × (n − 1) (`FlatEatsRules.EatsThatCover`, `:24`; `:70-77`) | Cách trả KHỚP; **điều kiện KHÁC** ⇒ theo ảnh 1: F3 (§17.1) |
| **Xào khan** | 4, cả hai ảnh; client có kiểu 13 `XAO_KHAN` (`GameDefine.ts:208`) | Chưa chốt nghĩa, không bao giờ gửi (`ResultPlace.Undecided`, `Round.cs:217-221`) | Không ảnh nào định nghĩa ⇒ lead chốt 14/12: không làm (F4, §17.1) |
| Chuyển bài | Ảnh không nói. Client nhận `cmc` ở khung ăn 853, dời lá đó sang chiếu của ghế bị ăn (`PhomController.ts:915`, `:952-966`) | Không chuyển bài, chủ chọn 2026-10-26 (§8.2). Client Sunwin cũng đọc `cmc` | Ảnh không ghi ⇒ lead chốt 14/12: không chuyển bài, như Sunwin |
| Báo ù | Client **tự gửi** 858, không có nút để bấm (§7). Nút `btnBaoU` chỉ bị tắt (`:420`, `:1197`) | Ù là quyền của ghế; client Sunwin hiện nút (`Client/assets/phom/_restored_scripts/r000/AlonePhomFullScreenGameView.ts:1589`) | Luật thuần không đổi: ghế đời B luôn dùng quyền đó. Người chơi đời B không giữ ù lại được, vd. để chờ ù tròn |
| Phế | Ảnh không ghi | 2% phần cuối ván, không phế tiền ăn (§8.3) | Ảnh không ghi ⇒ lead chốt 14/12: 2% (theo backend sẵn có; Phỏm chưa có số đo riêng) [SUY] |

Điều kiện đền của ảnh 1 có hai cách đọc chữ "người cuối cùng ăn bài":
1. người **ăn** lá cuối cùng trong vòng cuối thì đền. Lý lẽ dân gian: ăn ở vòng cuối làm lệch thứ tự bốc, nên người sau bốc được lá ù;
2. người **bị ăn** lá đó (người cho ăn) thì đền.

Ví dụ bàn 4 người, mức cược 100. Ở vòng cuối, B ăn chốt lá của A, sau đó D bốc và ù thường:
- cách 1: B đền 5 × 3 = 1.500 cho D; A và C không trả;
- cách 2: A đền 1.500;
- luật Sunwin: không ai đền, trừ khi D đã ăn 3 lá của cùng một ghế. Khi đó ghế ấy đền.

Hai cách đều chưa nói trường hợp người ù tự ăn lá cuối, tức ù bằng lá vừa ăn.

### 17.1 Chốt theo ảnh [lead chốt 14/12]

Luật chủ 14/12: ảnh luật của client Go88, Hitclub có ghi thì bắt buộc; ảnh không ghi thì lead chốt. Câu A15 vì vậy không còn hỏi chủ.
Lead cổng chốt ngày 2026-12-14:

| | Ảnh | Luật bản mới |
|---|---|---|
| F1 | Ảnh 2: "Ăn bài lần 1: X1 lần tiền cược." "Ăn bài lần 2: X2 lần tiền cược." "Ăn cây chốt: X4" | Đếm theo **người ăn**: cây thứ nhất mà ghế đó ăn trong ván ×1, cây thứ hai ×2, cây thứ ba không phải chốt ×2; cây chốt luôn ×4. Người bị ăn trả, như Sunwin |
| F2 | Ảnh 2: "Ù Gửi: X5 lần tiền cược." | Ở lượt hạ, hạ và gửi xong mà chỉ còn đúng lá phải đánh thì ù, ván dừng; trả như ù thường (×5 mỗi ghế) |
| F3 | Ảnh 1: "Nếu ván bài kết thúc với ù và ù này xảy ra trong vòng cuối, người cuối cùng ăn bài trong vòng này (nếu có) sẽ đền." Ảnh 2: "Ù đền: Trả toàn bộ tiền cho người Ù" | Đọc theo chữ: (i) "người cuối cùng ăn bài" là người **ăn** (cách 1 ở trên); (ii) bỏ luật "ăn 3 cây của cùng một ghế" của Sunwin, chỉ giữ điều kiện của ảnh; (iii) người ù chính là người ăn cuối thì không ai đền, trả như ù thường |
| F4 | "Xào khan: X4 lần tiền cược" (cả hai ảnh), không ảnh nào định nghĩa | Không làm. Server không gửi kiểu kết quả 13 `XAO_KHAN` |
| Ù tròn, ù khan | Ảnh 1: "Ù tròn: X10", "Ù khan: X5". Ảnh 2: "Ù tròn: X5", "Ù khan: X10" | Hai ảnh mâu thuẫn ⇒ 10 / 5 theo ảnh 1, cũng là ảnh Sunwin. Nghĩa ù tròn, ù khan như Sunwin ([`../HOP-DONG-PHOM.md`](../HOP-DONG-PHOM.md):248-249). **Biết, chưa vá ảnh**: không sửa ảnh 2; lead hỏi chủ có cho thay ảnh 2 không (VA-CLIENT của hai cổng) |

Server hiện trả ù tròn, ù khan 5 / 5: sai theo cả hai ảnh, sửa trong bản mới.

Ví dụ F3, bàn 4 người, mức cược 100: ở vòng cuối, B ăn chốt lá của A, rồi D bốc và ù thường. B đền 5 × 3 = 1.500 cho D; A và C không trả.
Nếu chính D là người ăn cuối của vòng đó thì không ai đền: A, B, C mỗi ghế trả D 500.

Định nghĩa "vòng cuối" [lead chốt 14/12]. Ảnh không định nghĩa "vòng". Mã đã định nghĩa cây chốt theo lượt hạ của từng ghế
(`Round.cs:732`; lượt hạ ở `:870`, theo luật không chuyển bài chủ chọn 26/10). Dùng một định nghĩa cho cả ×4 và đền:
- "Ù trong vòng cuối" là ù xảy ra trong lượt hạ của người ù, kể cả ù gửi và ù tròn.
- Người đền là ghế ăn cây chốt cuối cùng, tính theo thứ tự xảy ra trong ván.
- Không ai ăn chốt thì không ai đền. Người ù chính là người ăn chốt cuối thì không ai đền (F3 iii).
- Ù ngoài lượt hạ của người ù (vd. ù khan lúc chia) thì không đền.

Ví dụ, bàn 4: A, B đã vào lượt hạ. C bị ăn một lá trước đó nên còn ở lượt thường; C ăn lá của B (giá 1 hoặc 2, không phải cây chốt).
Rồi D, trong lượt hạ của D, bốc và ù. Theo định nghĩa trên, C không đền. Ghế ăn cây chốt cuối cùng trước đó (nếu có) đền; không ai ăn
chốt thì không ai đền. Cách đọc khác ("vòng cuối" bắt đầu khi ghế đầu tiên vào lượt hạ, người đền là ghế ăn cuối cùng từ đó) sẽ bắt C
đền vì một cây giá 1–2; không dùng.

Ù gửi và hạ còn một lá [lead chốt 14/12]:
- Hạ xong (không gửi) mà còn đúng 1 lá thì ù, trả 5, kiểu kết quả 10.
- Ù gửi chỉ có trong lượt hạ, theo chữ ảnh. Lượt thêm sau khi đã hạ (do bài bị ăn) mà gửi còn 1 lá thì không ù.
- Ù gửi nằm trong lượt hạ của người ù nên bị đền theo định nghĩa trên. Người đền trả 5 × (n − 1).
- Hạ hoặc gửi để lại 0 lá: mã hôm nay từ chối (hạ trọn tay, `Round.cs:776`; gửi hết tay, `:803`). Bản mới giữ từ chối.

### 17.2 Việc phải làm

- Bản mới của họ `Phom`, hai bước như Tiến Lên và Sâm:
  1. tách luật Sunwin thành một bản, có bản ghi vàng sinh trước khi sửa mã;
  2. viết bản Go88 theo §17.1.

  Bảng tiền và các lựa chọn luật đi theo ván (`state.Rules`); não bot và bản ghi ván chọn luật theo gid (§12.3).
- F2 đổi luồng ván: hạ và gửi được làm trống tay, ván kết bằng nước gửi. Phải sửa `Round` của bản mới, không chỉ bảng tiền.
- Mức giữ phải chứng minh lại. Hiện là 11 × (n − 1) cược (`FlatEatsRules.MostOwedPerOtherSeat`, `FlatEats/FlatEatsRules.cs:47`): mỗi ghế khác ăn
  của mình tối đa 1 + 1 + 4, rồi mình đền 5 × (n − 1). Theo §17.1, mỗi ghế khác ăn của mình tối đa 1 + 2 + 4 = 7 và người đền trả tới
  10 × (n − 1) (ù tròn). Chứng minh và đo lại trong bản mới, như §10.4 và §11.4.
- Mức giữ bản mới: 17 × (n − 1) cược. Đây là chặn bằng lập luận, không phải số tìm ra:
  - mỗi ghế khác ăn của mình tối đa 7;
  - cuối ván mình trả tối đa 10 × (n − 1).
  Đạt tới hay chỉ giữ dư:
  - Bàn 2: đạt đúng 17. Đối thủ ăn ba lá của mình (1, 2, rồi chốt 4), rồi ù tròn trong lượt hạ đó: 7 + 10.
  - Bàn 3, 4: không bao giờ đạt, chỉ là giữ dư an toàn, cùng dạng 11 × (n − 1) của Sunwin.
    - Khi mình đền, người ù không ăn chốt. Chốt chỉ ăn trong lượt hạ. Ăn chốt mà không ù thì phải hạ ngay trong lượt đó
      (`Round.cs:854`). Đã hạ thì không báo ù được nữa (`:747`), chỉ còn ù gửi trong chính lượt hạ ấy. Nên người ù có ăn chốt thì là
      trong chính lượt ù, và họ là người ăn chốt cuối ⇒ không ai đền (F3 iii).
    - Vì vậy người ù lấy của mình tối đa 1 + 2 + 2 = 5. Mình lỗ tối đa 7 × (n − 2) + 5 + 10 × (n − 1), tức 32 ở bàn 3 và 49 ở bàn 4, dưới
      34 và 51.
    - Không đền thì mình lỗ tối đa 7 × (n − 1) + 10, tức 24 và 31.
  - Nhiều ghế cùng ăn được lá của mình: chỉ ghế đi ngay sau mình ăn lá mình đánh (`Round.cs:717`). Ghế đó đã đi đủ lượt thì ghế kế tiếp
    ăn (`NextToPlay`, `:876`); ghế kế tiếp còn lượt khi chính nó bị ăn bài (không chuyển bài). Nên mức giữ phải tính mọi ghế khác, không
    chỉ một.
  - Tính tay bàn 4, một ghế ăn của mình: ăn 7 + đền ù tròn 30 = 37, so với 51.
  - Test: bàn 2 dựng ván chạm đúng 17; bàn 3 và 4 tìm ngẫu nhiên không bao giờ vượt, in ra mức lỗ lớn nhất đã thấy.
- Plan lead cổng duyệt 2026-12-14:
  - tên `FlatEats` (Sunwin), `RisingEats` (bản mới), lớp luật `PhomRuleSet`;
  - migration V579;
  - mã chuẩn 2008 = 2000 + 8, chờ lead chung xác nhận rồi mới ghi vào bảng §5.
  Thứ tự:
  - bước 1 tách luật Sunwin, bản ghi vàng đi trước; gộp và deploy riêng;
  - bước 2 luật bản mới;
  - bước 3 cắm host.
- Bước 2 làm xong 2026-12-14 (nhánh `portal/rules-a-3`, dựng trên main a0ef45e8, chờ lead cổng soát). Chỉ luật thuần, chưa cắm host:
  - `RisingEatsRules` (`Games.Phom/RisingEats/RisingEatsRules.cs`): F1, F3, ù tròn 10 / ù khác 5, giữ 17 × (n − 1).
  - F2 là `PhomRuleSet.WinsWithOneCardLeft`. Ở lượt hạ, hạ hoặc gửi còn đúng một lá thì ván dừng:
    - sự kiện hạ / gửi đi trước, rồi `RoundFinished` với kiểu kết riêng: `RoundEnding.LaidWin` (4, hạ còn một lá) hoặc
      `RoundEnding.SentWin` (5, ù gửi);
    - phỏm đã nằm trên bàn nên `WinningMelds` rỗng;
    - `fT` 10, hoặc 7 khi có đền; ghế đền 12;
    - sau đó không còn lượt (`TurnSeat` null), máy không đánh hộ.
  - 10.000 ván ngẫu nhiên mỗi bản: mức nợ lớn nhất thấy được là 12 ở bàn 3 và 18 ở bàn 4 (giữ 34, 51; chặn lập luận 32, 49, có bài
    kiểm). Bàn 2 chạm đúng 17 bằng ván dựng sẵn.
  - Mã chuẩn 2008: lead chung đã xác nhận 14/12. Ghi vào bảng mã chuẩn ([`README.md`](README.md) §5) ở bước 3, cùng V579.
- Bước 3 làm xong 2026-12-14 (cùng nhánh, chồng lên bước 2): cắm 2008 lên host.
  - `PhomVariants` (`Games.Phom/PhomVariants.cs`) là chỗ DUY NHẤT gid chọn luật: 8 → `FlatEatsRules`, 2008 → `RisingEatsRules`, phế
    2% cả hai (lead chốt 14/12); mã lạ ném lỗi. Bàn (`PhomGame`: giữ, chia, quyết toán, phế), bot (`PhomBotGame`: tầm nhìn bàn của
    người chơi và mọi não) và trang xem lại ván của admin (`CardReplays`) đều hỏi ở đó. Mọi host đăng ký cả hai bản.
  - V579 đưa 2008 vào ĐÓNG: công tắc và dòng `game.card_game`, không gì khác. Mốc EF 20261214055000.
  - Ở host, chỗ rẽ theo kiểu kết (`RoundEnding`) gọi tên `LaidWin` / `SentWin` tường minh; kiểu lạ ném lỗi:
    - khung 855 (`PhomFrameTypes.cs`, `ResultFrame.ToWire`): như ù báo, `fP.pS` 6, `lCs` rỗng vì phỏm đã nằm trên bàn; khung hạ (854) /
      gửi (856) đi trước, như hợp đồng dây đời B của làn Game bài 2;
    - pha kết quả (`PhomRound.cs`, `ResultPhaseOf`): pha dài của ván ù (`PhomClock.WinResultPhase`). Bot đọc `pS` 6 nên cũng chờ pha
      dài (`PhomBotPlayer.cs`, chỗ đọc 855).
  - Máy đánh hộ ở lượt hạ (`Round.TimeoutMove`), chốt ở bước 3:
    - máy không bao giờ ù bằng hạ: tay ù được thì máy báo ù (`Round.cs:575-578`), nên nước hạ của máy luôn để lại ít nhất 2 lá;
    - máy gửi từng lá một; lá gửi để lại đúng một lá ở lượt hạ thì là ù gửi, như của người chơi; dây giống hệt.
  - Sunwin (8) không đổi: bản ghi vàng của bàn thật (`PhomTableRunTests`: SHA-256 của mọi khung mọi socket và mọi quyết toán, ghim
    trước bước 3) vẫn khớp; đột biến cho host 8 dùng `RisingEats` thì đỏ.
  - Bài kiểm: ván ngẫu nhiên của cả hai bản qua bàn thật; ván dựng sẵn ù hạ / ù gửi / máy ù gửi / máy báo ù có ghế đền qua bàn thật;
    trên PostgreSQL một ván ù hạ và một ván ù gửi có ghế đền: bút toán từng giao dịch tổng 0, số dư đúng số tính tay, ký quỹ về 0.
- Việc dây vẫn còn (§7).

## 18. Bầu Cua (gid 14) — KHỚP; hũ theo Mô hình A bản 2

Nguồn:
- **Client**: bundle `baucua` (`subgames/baucua/scripts/T008/BauCuaController.ts`); ảnh `Help/luatCHoiBauCua.png`.
- **Hitclub**: ảnh trùng từng byte; bảy tệp của bundle giống hệt sau khi chuẩn hoá `T###` [ĐO].
- **Bản Sunwin**: họ `Games.BauCua`. Gần nhất là bản `Classic` (gid Sunwin 12, [`../THIET-KE-BAU-CUA.md`](../THIET-KE-BAU-CUA.md)
  §12): một bàn chung, nhà cái ăn thua. Hũ theo [`../THIET-KE-HU.md`](../THIET-KE-HU.md).
- gid 14 của đời B là Bầu Cua, còn gid 14 của Sunwin là Xóc Đĩa Tứ Linh (kế hoạch §2.3).

| Điều | Hitclub/Go88 | Sunwin | Kết luận |
|---|---|---|---|
| Cửa | Sáu con, `eid` 0 Bầu, 1 Cua, 2 Tôm, 3 Cá, 4 Gà, 5 Nai (`getSpriteBauCua`, `BauCuaController.ts:828-842`) | Sáu con (`Games.BauCua/Gate.cs`) | KHỚP; thứ tự `eid` làm ở dây |
| Trả thưởng | Ảnh: "Trúng 1 linh vật: x1 tiền cược", x2, x3 (tiền lời) | Trả 2 / 3 / 4 lần, gồm vốn (`Paytable.cs`) | KHỚP |
| Phế | Ảnh không ghi | 0%, lợi thế nằm trong tỉ lệ (`Paytable.cs`) | Ảnh không ghi ⇒ lead chốt 14/12: 0%, lợi thế nằm trong tỉ lệ |
| Người làm cái | Client còn tên lệnh làm cái, bán cửa (`SET_HOST`, `HOST_SELL_ENTRY`…), nhưng mọi nhánh đó chỉ rơi xuống xử lý mở ván / kết ván (`:342-366`) | Nhà cái là hệ thống | KHỚP: không có người làm cái |
| **Hũ** | Ảnh: "Hũ nổ khi 4 ô mini slot ra cùng 1 linh vật. Người chơi có đặt cược vào ô linh vật đó sẽ thắng hũ", chia "Tiền cược * Tiền hũ / Tổng tiền đặt trong ô nổ hũ". Server gửi bốn ô slot mỗi ván (`jpl[0].jpMS`, nối lại `jSRs`) và cờ nổ `jpf` (`:500-503`, `:907-935`) | Mô hình A bản 2: hũ ảo, chỉ nổ khi admin đặt lệnh, chia cho mọi người cược cửa nổ theo tiền cược (THIET-KE-HU §0, §5). Chủ chọn "Hũ ảo, admin nổ" cho Tài Xỉu 100 (§2.3; 17/12 Tài Xỉu thêm tự nổ theo ảnh của nó, Bầu Cua không đổi) | Cách chia KHỚP. Điều kiện nổ: theo Mô hình A, server không tự nổ. Tần suất nổ và ai quyết nổ: ảnh không ghi ⇒ giữ quyết định chủ (Mô hình A bản 2, THIET-KE-HU §14, dòng 2026-10-18) |
| Chip | Mặc định 100 … 5.000.000 (`:33`); server gửi `coins` thì dùng `coins` (`:430`) | `Classic`: 10 nút 1K → 50 tr | Cấu hình bàn |
| Đồng hồ | Đặt cược 20 s (`GameConfigManager.ts:341`, hồ sơ đổi được: `:1159`); kết ván 7 s (`BauCuaController.ts:137`) | Nhịp Lộc Thú 32 s | Dây và cấu hình |
| Đặt lại | Cược lại ×1 và ×2 (`onClickDatX2`, `reBet`, `:1366`, `:1399`) | Có ở `Classic` | Dây |

Việc phải làm:
- Luật thuần không đổi. Bản đời B dùng bảng trả và lõi ván của họ `BauCua`.
- **Bốn ô slot của hũ: lead cổng duyệt 2026-12-13**, kèm bốn điều kiện. Không cần hỏi chủ: đây là hệ quả của Mô hình A bản 2 mà
  chủ đã duyệt cho Bầu Cua (THIET-KE-HU §14, dòng 2026-10-18). Tiền lệ: hai cuộn minislot của Lộc Thú (THIET-KE-HU §13.1). Khác Lộc
  Thú: ở đây cửa nổ là con của bốn ô, không cần xí ngầu trùng theo.
  1. Bốn ô là một phần kết quả ván, như cuộn Lộc Thú. Chúng được rút bằng RNG mật mã lúc mở ván, trong cùng câu ghi với xí ngầu, và
     chỉ đổi được ở bước khoá ván (khuôn trigger GAM02). Ván admin nổ: bước khoá đặt bốn ô thành con của cửa nổ (THIET-KE-HU §4, §13).
  2. **Không bao giờ gửi ô trước khi đóng cược.** `jpMS` và `jpf` chỉ có trong khung sau khi khoá ván; `jSRs` khi nối lại chỉ mang
     ván đã xong. Gửi sớm thì ván admin nổ lộ cửa nổ (CLAUDE.md quy tắc 17).
  3. Ván thường không bao giờ ra bốn ô trùng nhau. Test: RNG tiêm vào cho bốn ô trùng ở lần rút đầu thì phải rút lại; cộng một test
     nhiều ván. Đột biến: bỏ bước rút lại thì test phải đỏ.
  4. Ván nổ: bốn ô bằng con của cửa nổ, tiền chia theo THIET-KE-HU §5, khung khớp sổ. Đột biến: ô lệch cửa nổ thì test phải đỏ.

  Đọc client cho điều kiện 2 [MÃ]: client không cần ô nào trong pha cược.
  - Mở ván 1404 (`startGame`) chỉ chạy hoạt cảnh rồi đặt lại bốn cột (`BauCuaController.ts:766-771`).
  - Ô chỉ đến ở khung kết ván 1407 (`FINISH_GAME`, `finishThisGame`), qua `jpl[0].jpMS` (`:907-935`). Khung này mang cả xí ngầu `rt`
    và tiền, nên đi sau khoá ván.
  - Ảnh chụp chỉ đọc `jSRs` khi ván không ở pha cược: `gS` ∈ {4, 5, 6} thì client đặt lại cột và bỏ qua `jSRs` (`:470-472`,
    `:492-499`); ngoài pha cược mới hiện `jSRs` (`:500-503`).
- Dây (làn Phương ngữ): khung `jpl[0]` với `jpf`, `jpa`, `jpi`, `jpl`, `jpMS`; `jSRs` khi nối lại; `coins`.

## 19. Bầu Cua Bonus (gid 97) — KHÁC: bản mới; client không chứa luật tiền; bảng ô thưởng agent đề xuất, RTP 97% (chủ chốt)

Nguồn:
- **Client**: bundle `baucuabonus` (`subgames/baucuabonus/scripts/T010/BauCuaBonusController.ts` và các tệp cùng thư mục); kiểu dữ liệu
  và hàm chấm ở `scripts/T010/BauCuaBonusData.ts`, `scripts/T010/BauCuaBonusUtils.ts`. Đi socket mini (`WSMiniGamesHandle`), lệnh
  23000–23026 (`BauCuaBonusMessage.ts`).
- **Hitclub**: 31 tệp của bundle và hai tệp `T010` giống hệt sau khi chuẩn hoá `T###` [ĐO].
- **Không có văn bản luật nào**: không ảnh `Help`, client không mang chữ luật. Có một nút FAQ tải nội dung từ xa theo khoá
  `bauCuaBonus` của `popupFAQRemoteConfig` (`subgames/baucuabonus/scripts/T016/BauCuaBonusMainMenu.ts:16-19`; đính chính 15/12,
  [`go88/HOP-DONG-BAU-CUA-BONUS.md`](go88/HOP-DONG-BAU-CUA-BONUS.md) mục 1). Tệp dịch `Localization_BauCuaBonus_*.csv` chỉ có lời nhắc
  pha ván ("Mời đặt cược", "Ngừng nhận cược", "Cùng xem Bonus nhé", "Mở bát!"). Dòng "Copy chuỗi SHA256" trong tệp đó không có mã
  nào dùng [ĐO: chỉ Dynasty Wheel, Hắc Hồng, Russian Roulette dùng khoá này].
- Hệ cũ và Sunwin không có game này.

Những gì client cho biết [MÃ]:
- Sáu cửa như Bầu Cua, `eid` 0 Bầu … 5 Nai (`BauCuaBonusData.ts`).
- Ván có ba pha:
  1. đặt cược (`23005`, đồng hồ `tFB`, mặc định 15 s, `BauCuaBonusController.ts:74`, `:234`);
  2. **pha thưởng**: sau khi ngừng nhận cược, server gửi `23026` với `bse = [{eid, mc, pm}, …]`, client hiện "Cùng xem Bonus nhé"
     (`:200-204`);
  3. mở bát (`23006`): `rs.d` là ba con xúc xắc, `eW` là các cửa thắng, `p.ews` và `p.wm` là tiền của mình.
- Một ô thưởng `{eid, mc, pm}`: cửa `eid` "thắng thưởng" khi **đúng `mc`** viên ra con đó (`CheckEntryWinBonus`,
  `BauCuaBonusUtils.ts:122-132`); lịch sử ghi "(x`pm`)" (`:199-204`).
  - Ô thưởng hiện `mc` hình xúc xắc và nhãn "x`pm`" (`BauCuaBonusItemInfoBonus.ts`, `BauCuaBonusFrameBonusUI.ts:29-38`).
  - `pm > 20` thì chạy hiệu ứng lớn (`BauCuaBonusController.ts:391`).
- Client không tính tiền: mọi khoản thắng do server gửi (`wm`).
- Chip theo thương hiệu trong hồ sơ: nhóm Go88 1K … 50 tr, nhóm khác 1 … 100K (`BauCuaBonusConfig.ts:10-11`).

Không biết, vì server quyết hết:
- mỗi ván có mấy ô thưởng, và `mc`, `pm` rút theo bảng nào;
- "x`pm`" là tiền lời hay gồm vốn, và có thay cho mức 1 / 2 / 3 thường không;
- cửa có ô thưởng mà ra khác `mc` viên thì trả thường hay trả kém hơn.

Đây là chỗ quyết lợi thế nhà cái. Thưởng cộng thêm mà không hạ mức trả thường thì RTP dễ vượt 100%. Ví dụ: mỗi ván một ô
`mc` = 2, `pm` = 10, rơi đều vào sáu con. Cửa nào cũng có 1/6 cơ hội mang ô đó; ra đúng hai viên với xác suất 15/216, khi ấy trả thêm
10 − 2 = 8 lần cược. RTP thành (199 + 15 × 8 / 6) / 216 = 219/216 ≈ 101,4%. Bầu Cua thường là 199/216 ≈ 92,13%.

Chủ trả lời A16 [CHỦ 2026-12-14], chọn "Agent đề xuất, RTP 97 %" (đúng phương án đề xuất ở §8):
- agent đề xuất bảng ô thưởng sao cho RTP 97%;
- "x`pm`" là tiền lời, thay mức thường đúng khi con đó ra `mc` viên; các trường hợp khác trả như Bầu Cua thường;
- chủ duyệt bảng trước khi viết mã.

Việc phải làm (giao làn mới trên Laptop B của chủ; làn này không viết mã):
- Đề xuất bảng ô thưởng theo RTP 97%, chủ duyệt; rồi viết bản `Bonus` của họ `BauCua` (thư mục `Games.BauCua/Bonus/`).
  - Luật thuần nhận RNG tiêm vào để rút ô thưởng.
  - Bảng trả nhận ô thưởng của ván.
  - Test vét cạn 216 kết cục × bảng ô thưởng: RTP tính đúng tới phân số, ghim bằng test. Mức giữ tính từ `pm` lớn nhất.
- Lead cổng cấp gid chuẩn cho bản này (như Kim Cương 2202), cùng loại tham chiếu và ký quỹ nếu cần.
- Hợp đồng dây và bảng ô thưởng đề xuất (RTP 97/100, chờ chủ duyệt): [`go88/HOP-DONG-BAU-CUA-BONUS.md`](go88/HOP-DONG-BAU-CUA-BONUS.md)
  mục 2 (làn Laptop B, 15/12).

## 20. Xóc Đĩa (gid 9) — luật ván KHỚP; 7 cửa, không MD5, không hũ (chủ chốt)

Nguồn:
- **Client**: bundle `xocdia` (`subgames/xocdia/scripts/T773/XocDiaController.ts`). Nút trợ giúp mở `Help/PopupHelpXocDia`
  (`T641/CommonPrefabsManager.ts:713`), nhưng prefab này **không có** trong cả hai client [ĐO]: nút trợ giúp hỏng (§7).
- **Hitclub**: sáu tệp của bundle giống hệt sau khi chuẩn hoá `T###` [ĐO].
- **Bản Sunwin**: họ `Games.XocDia`, bản `Classic` (gid Sunwin 9, [`../THIET-KE-XOC-DIA.md`](../THIET-KE-XOC-DIA.md) §12) và bản
  `TuLinh` (gid 14).

| Điều | Hitclub/Go88 | Sunwin | Kết luận |
|---|---|---|---|
| Kết cục | `rt` 0…4 = số xu trắng (0 = 4 Đỏ … 4 = 4 Trắng) (`showResult`, `XocDiaController.ts:1192-1209`) | Như vậy (`Games.XocDia/Coins.cs`) | KHỚP |
| **Cửa** | **7 cửa**: prefab có 7 nút cửa [ĐO: 7 thành phần `XocDiaEntryButton`]. Sáng cửa: `rt` chẵn ⇒ cửa 2, lẻ ⇒ cửa 5 (`:1211-1215`); rồi cửa `rt`, riêng `rt` = 2 ⇒ cửa 6 (`:1224-1228`). Tức 0 4 Đỏ, 1 3 Đỏ, 2 Chẵn, 3 3 Trắng, 4 4 Trắng, 5 Lẻ, 6 Sấp Đôi | Cùng bảng `eid` (THIET-KE-XOC-DIA §2). `TuLinh`: 7 cửa; `Classic`: 6 cửa, bỏ Sấp Đôi (§12.1) | Luật KHỚP. **7 cửa, theo client** [CHỦ 2026-12-13, A17 a] |
| Tỉ lệ | Mã client không có số nào. Nhãn tỉ lệ in trên ảnh cửa (atlas `_atlas/xd.png`): Chẵn / Lẻ "1:2", 3-1 "1:4", 4-0 "1:16", Sấp Đôi "1:2.65" [ĐO] | Lợi thế 1% mọi cửa: Chẵn/Lẻ 1,98, 3-1 3,96, Sấp Đôi 2,64, 4-0 15,84 gồm vốn (`Paytable.cs`). Nhãn "1:16", "1:4", "1:2.65" lấy từ ảnh Go88, chủ chốt giữ (THIET-KE-XOC-DIA §0) | Ảnh ghi nhãn ⇒ giữ quyết định chủ [CHỦ 2026-10-16]: tỉ lệ lợi thế 1%, không mở lại |
| **MD5** | Bàn có `md5` thì hiện ô MD5. Mở bát gửi `rsmd5`; client tìm một nhãn `[4T]`, `[4D]`, `[1D - 3T]` … `[3T - 1D]` trong chuỗi để cắt cho vừa ô (`updateMD5Result`, `:1646-1660`); nút chép (`:1614-1625`) | `TuLinh`: cam kết `md5(keyR + "|" + key)` ràng buộc kết quả ([`../HOP-DONG-XOC-DIA.md`](../HOP-DONG-XOC-DIA.md) §5.2). `Classic`: không hiện MD5 (§12.1) | **Tắt** [CHỦ 2026-12-13, A17 b]: không gửi `md5`, `rsmd5` |
| **Hũ** | Bàn có `iJPG` thì hiện hũ; ván nổ, mỗi người nhận phần `jpa` của mình (`:377`, `:605-640`). Luật nổ không có trong client | `Classic`: không hũ (THIET-KE-HU §1) | **Tắt** [CHỦ 2026-12-13, A17 c]: không gửi `iJPG` |
| Bàn chung | `Mu > 1000` ⇒ chế độ bàn chung: ô số người, nút xem thêm người (`:377`, `setIsBanChung`, `:1531-1546`; `md5` có truyền vào nhưng `setIsBanChung` không dùng) | `Classic`: sáu bàn cố định theo mức, 50 chỗ | Cấu hình bàn |
| Chip | Mặc định 100 … 1.000.000 (`:57`); server gửi `coins` thì dùng `coins` (`:1116`) | Theo bàn | Cấu hình bàn |
| Đồng hồ | Đặt cược 20 s (`GameConfigManager.ts:342`, hồ sơ đổi được: `:1162`) | 20 s | KHỚP |

Việc phải làm:
- Luật thuần không đổi: hai bố cục (7 và 6 cửa) đã có trong họ (`Gate`, `SixGateLayout`).
- Bản đời B theo A17: bố cục 7 cửa như `TuLinh`, không MD5 và không hũ như `Classic`. Không cần luật thuần mới; bàn chung chỉ còn
  theo `Mu > 1000` (`:377`), vì không có `md5`.

## 21. Sicbo (gid 12) — gid 12 không có client; Sicbo của sảnh là game Ktek

- Hai client đều có hằng số `SICBO = 12` và `"vgcg_12"` (`T642/MessageCardGameHandler.ts:92`, `:138`), có nhánh trong danh sách
  phòng (`T638/RoomController.ts:112`), tạo bàn (`T631/TaoBanViewController.ts:94`), bảng xếp hạng (`T611/PopupXepHangGame.ts:192`)
  và cấu hình hũ (`T588/JackpotConfigManager.ts:25`) [MÃ].
- Nhưng **không có bundle hay scene** cho gid 12 ở cả hai client [ĐO]; bảng game ([`go88/README.md`](go88/README.md) §4) ghi
  dòng gid 12 "Vào được: Không". Lần so đầu còn ghi "tên cảnh chỉ có `SicboLive` và `C5SicboBigWinBuild`": sai, vì sót hai cảnh
  tên số `R3998`, `R3932` (đọc lại ở dưới). Bộ mã `.js` của một bàn Sicbo (`T154`–`T156`: `GameTableSicbo.js`, `ConfigSicbo.js` …) không
  được scene hay prefab nào dùng [ĐO: tìm uuid của `GameTableSicbo.js`, cả dạng nén, trong mọi `.fire` / `.prefab`: 0 chỗ].
- **Đọc lại theo lời chủ** ("Hình như bản real có mà, hay dịch ngược thiếu … hay nó là prefab?", 2026-12-13) [ĐO]: bản thật CÓ
  Sicbo, nhưng là game của nhà cung cấp Ktek, không phải gid 12:
  - tên cảnh `SicBo = "R3998"`, `SicBoSuper = "R3932"` (`T063/GameDefine.ts:75-76`); bundle `ktek_rng_3998`, `ktek_rng_3932`
    có ở cả hai client (`scripts/_bundle/GameBundleConfig.ts:53-58`, hai client cùng dòng);
  - ô sảnh đóng gói (`_frompack/configLobby_3b7c5b6e.json`, tính từ `assets/`): Go88 có `ktrng_3998` "sicbo" → `R3998`
    (`:722-724`); Hitclub có `ktrng_3998` (`:768-770`), `ktrng_3932` "sicboSuper" → `R3932` (`:1033-1035`) và Sicbo Live
    (`:1203-1205`). Không cấu hình sảnh nào có `vgcg_12`;
  - bản dịch ngược không thiếu: client web nạp cảnh qua `GameBundleConfig`, không có mục nào cho gid 12. Danh sách tải từ xa của bản cài
    máy (`T070/BaseScene.ts:801-909` của Go88) chỉ có `SicBoSuper`, cảnh này đã có bundle;
  - không phải prefab: `T589/MiniGameNode.ts:199-206` (Go88) chỉ là toạ độ nút nổi theo tên cảnh `SicBo` / `SicBoSuper` (tức `R3998` /
    `R3932`).
- Kết luận: không mở gid 12. Sicbo Ktek (`R3998`, `R3932`) chưa đối chiếu luật: thuộc mục 2.3 của kế hoạch
  ([`DOI-CHIEU-NHA-CUNG-CAP.md`](DOI-CHIEU-NHA-CUNG-CAP.md) §8), ngoài nhóm A của làn này. Bảng game Go88 đã có hai dòng #37, #38
  ([`go88/README.md`](go88/README.md) §4).
- Họ `Games.Sicbo` của ta (gid Sunwin 407) không đổi.

## 22. Thần Tài (gid 204) — KHÁC hai điểm: giải 5 Wild 8.000 (chủ chốt), Wild thay cả Jackpot (theo ảnh)

Nguồn:
- **Client**: controller ở thư mục mã chính, `T750/ThanTaiController.ts` (bundle `thantai` không có tệp mã nào [ĐO]). Trợ giúp
  `Help/PopupHelpThanTai.prefab`, bốn trang; bảng trả là atlas `_atlas/slots_thantai_bangthuong.png` (tính từ `assets/`).
- **Hitclub**: controller giống hệt sau khi chuẩn hoá `T###`; atlas trùng từng byte [ĐO: sha256].
- **Bản Sunwin**: máy `Games.Slots/ThanTai/Classic/ThanTaiClassicMachine.cs` trên phần chung của họ `Games.Slots/ThanTai/ThanTaiGrid.cs`, luật ở [`../THIET-KE-SLOT-LON.md`](../THIET-KE-SLOT-LON.md) §2–§3
  (RTP 93,566%, đính chính 14/12: xem dưới mục trọng số).

| Điều | Hitclub/Go88 (atlas) | Sunwin | Kết luận |
|---|---|---|---|
| J · Q · K · A (3 / 4 / 5 ô) | 2/5/10 · 3/10/25 · 5/25/50 · 10/30/150 | như vậy | KHỚP |
| Ba ký hiệu cao | Đào 12/45/275 · Bao lì xì 16/60/375 · Thần Tài 20/75/500 | Pháo · Xu · Cóc, cùng số | KHỚP (khác hình) |
| Jackpot | 2 ×4 · 3 ×25 · 4 ×100 · 5 = hũ; mầm 500K / 5 tr / 50 tr | như vậy (Q3) | KHỚP |
| **Wild** | 2 / 3 / 4 / 5 Wild = 8 / 50 / 1.000 / **8.000** | 8 / 50 / 1.000 / **5.000** (`ThanTaiClassicMachine.cs:25`; ảnh Sunwin in "2 - 5000", Q4) | **KHÁC** → theo Go88 [CHỦ 2026-12-13, A19] |
| **Wild thay gì** | Ảnh (khung `thantai_bangthuong_2`): "Wild có thể thay thế cho tất cả các biểu tượng (trừ Scatter và Bonus)" ⇒ thay cả Jackpot. Khung `thantai_bangthuong_3`: "Tổ hợp trả thưởng chỉ tính giá trị cao nhất trên một dòng" | Không thay Jackpot (Q5): `LinePays` ném lỗi nếu Wild được thay ký hiệu hũ; ảnh Sunwin cùng chữ | **KHÁC** → bản 2204 theo ảnh [lead chốt 14/12]: Wild thay cả Jackpot; dòng đủ 5 ô Jackpot / Wild nổ hũ; dòng 5 Wild lấy giá cao hơn giữa 8.000 × cược dòng và hũ. Bản Sunwin 204 giữ Q5 |
| Scatter (bất kỳ ô) | 3 / 4 / 5 ⇒ 3 / 6 / 18 lượt miễn phí | như vậy (`ThanTaiGrid.FreeSpinsFor`, `ThanTaiGrid.cs:51-57`) | KHỚP |
| Bonus (bất kỳ ô) | ≥ 3 ⇒ vòng thưởng "Lì Xì Hải Lộc"; hệ số 1x-2x-3x / 2x-3x-4x / 3x-4x-5x | vòng "Dragon Treasure", cùng hệ số (`ThanTaiGrid.cs:39-45`) | KHỚP (khác tên) |
| Dòng · X2 | 25 dòng; X2 1.000 → 1.980; ảnh không ghi trần, client tự dừng sau 3 lần chọn (T750/X2Controller.ts:122-125) | 25; 1,98; trần 5 | KHỚP; trần: bản 2204 = 3 theo client [lead chốt 15/12], Sunwin giữ 5 |

Tác động của giải 5 Wild = 8.000 [SUY: tính tay theo trọng số ở THIET-KE-SLOT-LON §3, Wild 90/1.000 mọi cuộn; 5 Wild thắng mọi giải
khác của dòng nên phần tăng chỉ là 3.000 × xác suất 5 Wild]:
- phần dòng tăng 3.000 × 0,09⁵ ≈ 1,77 điểm;
- nhân với 1,0763 (lượt miễn phí) ⇒ RTP ≈ 95,5%, thay 93,58%.

Phép tính trên giữ Q5. Theo ảnh thì Wild còn góp vào hũ, nên phải tính lại (mục dưới).

Việc phải làm:
- Chủ trả lời A19 (2026-12-13): "8.000, chỉnh trọng số".
- Soát theo ảnh (2026-12-14): ảnh ghi Wild thay mọi ký hiệu trừ Scatter và Bonus ⇒ thay cả Jackpot; lead cổng chốt 14/12 cho bản 2204
  theo ảnh (bảng trên). Bản Sunwin 204 giữ Q5.
- Bảng trả Wild và luật đọc dòng của máy đang ghi cứng (`LinePays` cấm Wild thay ký hiệu hũ), nên cần một bản thứ hai của máy Thần Tài:
  5 Wild = 8.000, Wild thay cả Jackpot, trọng số mới giữ RTP ~93,5% (Q2).
- Tính lại bảng trọng số theo luật này: xong 2026-12-14, lead cổng chốt phương án B (mục dưới).
- Plan bản 2204 gửi lead cổng, rồi `ThanTaiRtpTests` cho bản mới. Bản Sunwin không đổi. Mã chuẩn của bản mới: 2204 (lead cổng cấp
  2026-12-14; dòng §5 vào cùng commit migration của bản đó). Xong 15/12: lead cổng duyệt plan (Q1–Q7), cấp V608; mã ở mục "Mã và phép
  kiểm bản 2204" dưới.

#### Trọng số bản 2204 theo ảnh [lead chốt 14/12: phương án B]

Luật đọc dòng của bản 2204 (theo ảnh và A19):
- Wild thay mọi ký hiệu trừ Scatter và Bonus, kể cả Jackpot.
- Dòng đủ 5 ô gồm Jackpot và Wild, có ít nhất một Jackpot: nổ hũ.
- Dòng 5 Wild lấy giá cao hơn giữa 8.000 × cược dòng và hũ. Nổ hũ chỉ khi hũ lớn hơn 8.000 cược dòng.
- Một lượt nổ tối đa một lần (Q3). Dòng nổ thứ hai trả theo giá đọc khi không nổ. Vd. W W W W J đọc 1.000 (4 Wild).

Hũ:
- Mầm 5.000 cược dòng (200 TB). Mỗi lượt góp 1% tổng cược, tức 0,25 cược dòng, kể cả lượt miễn phí (Q8).
- Sau một lần nổ, hũ vượt 8.000 cược dòng sau 12.000 lượt không nổ. Từ đó dòng 5 Wild cũng nổ.

Giữ bảng hôm nay mà đọc theo ảnh thì RTP 138,8% và nổ hũ 1/662 lượt. Phải đổi trọng số.

Trọng số, phần nghìn, năm cuộn như nhau. Chỉ ba loại đổi: Wild, Jackpot, J. Còn lại như hôm nay: Cóc 45 · Xu 54 · Pháo 63 · A 99 · K 138 ·
Q 176 · Scatter 40 · Bonus 22.

| | Hôm nay (204, Q5, 5 Wild 5.000) | A | **B (chốt)** | C |
|---|---|---|---|---|
| Wild · Jackpot · J | 90 · 56 · 217 | 85 · 4 · 274 | **83 · 19 · 261** | 80 · 33 · 250 |
| RTP | 93,566% | 93,559% | **93,582%** | 93,663% |
| Dòng · 5 Wild nhà trả · vòng thưởng · hũ (× chuỗi miễn phí 1,0763) | 79,352 · — · 6,319 · 1,264 | 75,952 · 2,392 · 6,319 · 2,266 | 73,282 · 2,883 · 6,319 · 4,467 | 70,166 · 2,592 · 6,319 · 7,949 |
| Nổ hũ | 1/75.627 lượt | 1/15.795 | **1/5.769** | 1/2.878 |
| Phần nổ do 5 Wild | — | 57% | 4,8% | 0,2% |
| Thời gian hũ dưới 8.000 cược dòng | — (5 Wild không nổ) | 64,8% | 90,6% | 98,7% |
| Hũ trung bình khi nổ (≈ 200 TB + 1% × số lượt giữa hai lần nổ) | 956 TB | 358 TB | 258 TB | 229 TB |
| 5 Wild (mọi dòng) | 1/6.774 lượt | 1/9.015 | 1/10.155 | 1/12.207 |
| Lượt có ít nhất một ô Jackpot trên màn | 57,9% | 5,8% | 25,0% | 39,5% |
| Trúng dòng · có tiền hoặc tính năng | 1/1,669 · 1/1,631 | 1/1,551 · 1/1,521 | 1/1,592 · 1/1,559 | 1/1,633 · 1/1,597 |
| Độ lệch chuẩn một lượt | 4,29 TB | 4,99 TB | 5,56 TB | 6,25 TB |
| Miễn phí · vòng thưởng | 1/49,3 · 1/251,7 | như hôm nay | như hôm nay | như hôm nay |

Hệ quả của từng phương án:
- A: hũ nổ chủ yếu do 5 Wild (57%), ô Jackpot gần như không hiện.
- C: hũ trả gần 8% tiền cược, độ dao động lớn nhất.
- B ở giữa: hũ nổ khoảng gấp 13 lần hôm nay, hầu hết do dòng có Jackpot.

Cách tính, không mô phỏng (công cụ nháp như mục Q5 dưới):
- Đọc dòng: bản sao `LinePays.Read` thêm "Wild thay Jackpot". Công cụ tự kiểm:
  - đọc theo Q5 trùng `LinePays.Read` trên đủ 11⁵ = 161.051 cách bày 5 ô;
  - các dòng tính tay đọc đúng.
- Tần suất nổ một lượt = xác suất có ÍT NHẤT MỘT trong 25 dòng nổ.
  - Không lấy 25 × xác suất nổ của một dòng: các dòng chung ô nên cách đó đếm trùng.
  - Tính bằng liệt kê mỗi ô trong 15 ô là {khác, Wild, Jackpot}, cột từng cột (27 trạng thái một cột), cắt nhánh khi không dòng nào còn
    nổ được.
- Hũ theo vòng làm mới. Gọi a là xác suất một lượt có dòng có Jackpot nổ, b là xác suất có dòng 5 Wild mà không có dòng nào như vậy,
  D = 12.000 lượt dưới giải:
  - số lượt trung bình dưới giải t1 = (1 − (1 − a)^D) / a;
  - trên giải t2 = (1 − a)^D / (a + b);
  - tần suất nổ = 1 / (t1 + t2);
  - phần hũ của RTP = 1% (góp) + tần suất nổ × 200 TB (mầm nhà bù).
- 5 Wild không nổ thì nhà trả 8.000 cược dòng.
- Chuỗi miễn phí và vòng thưởng như mục Q5 dưới.

Soát bằng mô phỏng (máy chạy hũ thật: mầm, góp, nổ về mầm; chỉ lượt trả tiền, hạt cố định). Mỗi ô ghi "tính · mô phỏng":

| | A, 60 triệu lượt | B, 30 triệu lượt | C, 30 triệu lượt |
|---|---|---|---|
| Dòng (% cược) | 75,952 · 75,911 | 73,282 · 73,252 | 70,166 · 70,117 |
| 5 Wild nhà trả | 2,392 · 2,424 | 2,883 · 2,875 | 2,592 · 2,608 |
| Nổ hũ | 1/15.795 · 1/15.773 | 1/5.769 · 1/5.739 | 1/2.878 · 1/2.879 |
| Phần nổ do 5 Wild | 57% · 58,7% | 4,8% · 5,3% | 0,2% · 0,2% |
| Thời gian hũ dưới giải | 64,8% · 64,7% | 90,6% · 90,2% | 98,7% · 98,7% |
| Hũ trả (% cược) | 2,266 · — | 4,467 · 4,485 | 7,949 · 7,948 |

Bản đầu của công cụ tính tần suất nổ bằng 25 × một dòng; mô phỏng lệch (1/15.231 so với 1/15.773 ở A) nên đã sửa sang "ít nhất một
dòng". Cũng cách đếm đó, bảng hôm nay ra 1/75.627 và RTP 93,566%; `ThanTaiRtpTests` của 204 từng ghim 1/72.631 và 93,577% (25 × một
dòng). Đính chính 14/12, lead cổng chọn sửa: mã trả hũ một lần mỗi lượt (`ThanTaiClassicMachine.cs:102-120`, `SlotSpinStore.cs:348`), nên
bài 204 giờ tính hũ theo lưới (`PopReckoning`) và ghim 1/75.627, 93,566%. Hành vi Sunwin không đổi.

#### Mã và phép kiểm bản 2204 [lead cổng duyệt plan 15/12, Q1–Q7; nhánh `portal/thantai-2204`]

Mã:
- Tách họ trước khi thêm bản (CLAUDE.md §2): tầng họ `ThanTaiGrid` (ký hiệu, 25 đường, lượt miễn phí, vòng thưởng, mức cược); bản
  Sunwin `Classic/ThanTaiClassicMachine` (204) và dây `ThanTaiClassicWire`; bản mới `WildPops/ThanTaiWildPopsMachine`.
- Số thứ tự dòng là của bản: mỗi bản đánh số 25 đường như client của nó vẽ. Client Hitclub/Go88 ghi cứng bảng dòng
  (T075/LinesBgController.ts:10; lịch sử T750/LSCView_ThanTai.ts:33), không nhận `ls` từ 1300, và hàng 0 của bảng là hàng TRÊN. Đọc
  ngược lại, đó là 25 đường của Sunwin với `lid` 3↔4 và 9↔10 đổi chỗ (cùng bảng Hải Tặc Sunwin, [`../HOP-DONG-SLOT-LON.md`](../HOP-DONG-SLOT-LON.md)
  §12). Bản 2204 giữ bảng đó: dòng trúng vẽ đúng ô, người chọn 4 hoặc 10 dòng được tính trên đúng đường client vẽ, và `lid` trong sổ
  lượt, lịch sử là `lid` của client. RTP không đổi (cùng 25 đường); làn TX MD5 phát hiện khi viết hợp đồng dây slot lớn đời B (15/12).
- Trần X2 cũng là của bản: Sunwin 5 (Q11); 2204 là 3, như client tự dừng sau lần chọn thứ ba (T750/X2Controller.ts:122-125), lead chốt
  15/12 vì ảnh không ghi trần. Server không nhận lần thứ tư mà client không bao giờ gửi.
- Trước khi tách: bài vàng `SlotMachinesGoldenTests` băm 3.000 lượt mỗi mức của cả 8 bản slot (199 … 2202). Tách và thêm bản xong, băm
  không đổi.
- Đọc dòng: `LinePays(…, wildStandsForJackpot: true)`. Chỉ bảng bật tường minh mới cho Wild thay ký hiệu hũ; bảng 204 vẫn bị chặn (Q5).
- Máy 2204 đọc mọi dòng theo id tăng dần. Dòng nổ đầu tiên nổ; dòng nổ sau trả giá đọc khi không nổ. Không dòng nào nổ thì dòng 5 Wild
  có id nhỏ nhất là `SpinOutcome.PoolOrPay`, trả 8.000; các dòng 5 Wild khác trả 8.000.
- Quyết toán trong `SlotSpinStore`, cùng giao dịch với bút toán: `AgainstPool(hũ + bù mầm + phần góp của lượt)` (`SlotSpinStore.cs:345`).
  - Hũ là số dư đọc DƯỚI KHOÁ trong giao dịch (quy tắc 11).
  - Nổ khi lớn hơn hẳn 8.000 × cược dòng; bằng thì dòng giữ 8.000.
  - Bot không gọi: dòng 5 Wild của bot nhận 8.000 từ nhà, hũ không bao giờ nổ cho bot.
- Gửi lại cùng lệnh: lượt đã quyết được đọc lại qua `AgainstPool(jackpot_won)` (`SlotSpinStore.cs:557`). Dòng đã nhận hũ vẫn hiện là
  dòng hũ, không phải dòng 8.000.
- V608 (EF `20261215109000_ThanTaiWildPops`): ba hũ (100 / 1.000 / 10.000; mầm 5.000 × cược dòng; góp 1%), công tắc ĐÓNG. Không tài khoản
  nào trước lượt đầu.
- Chưa có dây: `HistorySymbols` và dây đời B của 2204 là việc làn Phương ngữ cổng. Dây Sunwin không phục vụ 2204.
- Admin: trang Auto thua có 2202 và 2204 (nhãn "(Hitclub/Go88)"), chưa lọc theo cổng.

Phép kiểm:
- `ThanTaiWildPopsMachineTests` 24 bài: đọc dòng theo ảnh, một lần nổ, `PoolOrPay`, `AgainstPool` ở biên.
- `ThanTaiWildPopsRtpTests`: tính chính xác (liệt kê 11⁵ cách bày một dòng, đi lưới 27 trạng thái mỗi cột, vòng làm mới) ra đúng bảng
  trên: 93,582%, nổ 1/5.769, 4,8% do 5 Wild, 90,6% thời gian dưới giải. Mô phỏng 400.000 lượt nằm trong sai số.
- PostgreSQL (`ThanTaiWildPopsSpinStoreTests`):
  - hũ mới: 5 Wild trả 800.000 từ nhà;
  - hũ đúng biên (một lần nổ trả 800.000): trả 800.000;
  - hũ trên biên: nổ 800.001, hũ về mầm;
  - gửi lại cùng lệnh: cùng dòng, tiền đi một lần;
  - lệnh nổ của admin vẫn nổ;
  - bot: 5 Wild trả 800.000, không nổ;
  - hai lượt 5 Wild xếp hàng trên cùng khoá hũ: đúng một lượt nổ, lượt kia thấy hũ đã về mầm và trả 800.000. Sổ cân, đối soát sạch.
- `ThanTaiWildPopsSchemaTests`, `GameSwitchTests` (74), `LiveMigrationTests`. Auto thua 202 / 204 / 2204 qua đường của trang admin
  (`SlotAdminTests`).

#### Đề xuất trọng số cho 5 Wild = 8.000 [SUY: tính chính xác theo Q5 — ĐÃ THAY, lead cổng giữ, không chuyển chủ]

Bảng này tính khi Wild chưa thay Jackpot (Q5). Lead cổng chốt 14/12 cho bản 2204 theo ảnh: Wild thay cả Jackpot. Vì vậy bảng dưới không
còn dùng; bảng dùng là mục trên. Giữ lại để đối chiếu cách tính. Tần suất nổ ở bảng dưới đếm theo 25 × một dòng (1/72.631); cách "ít
nhất một dòng" ra 1/75.627 (mục trên).

Cách tính, không mô phỏng:
- Một công cụ nháp gọi đúng `LinePays.Read`. Dòng: đủ 11⁵ cách bày 5 ô. Scatter và Bonus: phân bố tam thức trên 15 ô. Vòng thưởng: trung
  bình và moment bậc hai từ bảng `PickBonus`. Chuỗi miễn phí: E[T] = E[R] / (1 − E[F]); E[T²] theo cây Galton–Watson, E[R·F] qua các ô
  chung. Phương sai dòng: E[L²] qua từng cặp dòng, điều kiện trên các ô chung.
- Tần suất trúng: dòng thắng hay không quyết định bởi 3 cuộn đầu (công cụ tự kiểm trên đủ 11⁵). Quy hoạch động 3 cột, gộp với Scatter
  và Bonus trên 15 ô.
- Kiểm công cụ: bảng hôm nay cho lại đúng các số ở THIET-KE-SLOT-LON §3. Mô phỏng 3 triệu lượt chỉ để soát hai số mới: độ lệch chuẩn
  4,286 (tính 4,29), trúng dòng 1/1,670 (tính 1/1,669).

Trọng số, phần nghìn, năm cuộn như nhau; thứ tự Wild · Jackpot · Cóc · Xu · Pháo · A · K · Q · J · Scatter · Bonus:
- Hôm nay (Sunwin, 5 Wild = 5.000): 90 · 56 · 45 · 54 · 63 · 99 · 138 · 176 · 217 · 40 · 22. Giữ bảng này mà đổi 5 Wild = 8.000 thì RTP
  95,484%.
- **P1, đề xuất**: 89 · 56 · 45 · **52** · 63 · 99 · 138 · 176 · **220** · 40 · 22 (Wild −1, Xu −2, J +3).
- P2: 90 · 56 · **39 · 48 · 57 · 93** · 138 · 176 · **241** · 40 · 22 (giữ Wild; Cóc, Xu, Pháo, A mỗi loại −6; J +24).

Mỗi lượt quay đủ 25 dòng; TB là tổng cược. Độ lệch chuẩn tính trên một lượt trả tiền kèm chuỗi miễn phí và vòng thưởng, hũ nổ tính ở mầm
200 TB.

| | Hôm nay | P1 | P2 |
|---|---|---|---|
| RTP | 93,577% | **93,574%** | 93,498% |
| Dòng · vòng thưởng · hũ (× chuỗi miễn phí 1,0763) | 79,352 · 6,319 · 1,275 | 79,348 · 6,319 · 1,275 | 79,278 · 6,319 · 1,275 |
| Trúng dòng | 1/1,669 lượt | 1/1,669 | 1/1,611 |
| Có tiền hoặc tính năng | 1/1,631 | 1/1,631 | 1/1,577 |
| Độ lệch chuẩn một lượt | 4,29 TB | 5,38 TB | 5,46 TB |
| 5 Wild (mọi dòng) | 1/6.774 lượt | 1/7.163 | 1/6.774 |
| Phần RTP của 5 Wild | 2,95 điểm | 4,47 điểm | 4,72 điểm |
| Miễn phí · vòng thưởng · nổ hũ | 1/49,3 · 1/251,7 · 1/72.631 | như hôm nay | như hôm nay |
| Giải lớn nhất một dòng | 5.000 cược dòng (200 TB) | 8.000 (320 TB) | 8.000 (320 TB) |
| Giải lớn nhất một lượt (15 ô Wild) | 5.000 TB | 8.000 TB | 8.000 TB |

Vì sao đề xuất P1:
- RTP gần như trùng hôm nay. Chỉ ba trọng số đổi. Tần suất trúng và mọi tính năng y như hôm nay: người chơi chỉ thấy 5 Wild trả to hơn
  và hiếm hơn một chút.
- Wild rất nhạy: 1 phần nghìn Wild ≈ 1,7 điểm RTP (88 cho 92,09%; 89 chưa bù cho 93,77%). Phần dư 0,2 điểm bù bằng 2 Xu.
- P2 giữ tần suất Wild, nhưng làm bốn ký hiệu cao hiếm đi và J dày lên.

Cả hai phương án: giải lớn hơn thì độ dao động một lượt tăng khoảng 25%. Quỹ nhà cái lên xuống mạnh hơn; RTP dài hạn không đổi.

## 23. Aviator (gid 221) — KHÁC: cùng họ, khác đường cong, không có lông vũ, hũ theo mốc hệ số; hũ nổ ở 1.000×, chia như Sun Phụng (chủ chốt)

Nguồn:
- **Client**: scene `subgames/r_aviator/R_Aviator/MainAviator.fire`. Mã ở thư mục mã chính: `T651/AviatorController.ts`,
  `AviatorBoxBet.ts`, `AviatorRequestHandle.ts`, `AviatorMessage.ts`; `T652/BoxBetClock.ts`; `T607/RMCAviatorConfig.ts`.
  - Đi socket mini, zone `MiniGame`, plugin `aviatorPlugin`, lệnh 100000–100016 (`AviatorMessage.ts`).
  - Không có ảnh luật [ĐO: nhãn của scene chỉ có chữ giao diện]. Có một nút FAQ tải nội dung từ xa theo khoá `aviator` của
    `popupFAQRemoteConfig` (`subgames/r_aviator/scripts/T655/PopupBackAviator.ts:59-65`; đính chính 14/12,
    [`go88/HOP-DONG-AVIATOR.md`](go88/HOP-DONG-AVIATOR.md) mục 1).
- **Hitclub**: các tệp mã trên giống hệt sau khi chuẩn hoá `T###`; scene trùng từng byte [ĐO].
- **Bản Sunwin**: Sun Phụng (gid Sunwin 506), họ `Games.Aviator` ([`../THIET-KE-AVIATOR.md`](../THIET-KE-AVIATOR.md) §3; hũ §17 và
  [`../THIET-KE-HU.md`](../THIET-KE-HU.md) §13.5).

| Điều | Hitclub/Go88 | Sun Phụng | Kết luận |
|---|---|---|---|
| Kiểu game | Máy bay, hệ số tăng tới khi nổ. Hai ô cược `eid` 1 / 2; chốt tay hoặc tự chốt (`odd`, `AviatorRequestHandle.ts:29-35`) | Phượng, như vậy | KHỚP |
| **Đường cong** | `e^(0,00006 × ms)` (`calHeSo`, `AviatorController.ts:645-650`): ×2 lúc 11,6 s, ×10 lúc 38,4 s, ×100 lúc 76,8 s | `100 × exp(0,058 × (1 − 0,0001 t) × t)` (THIET-KE-AVIATOR §3.1) | **KHÁC**: tham số của `RateCurve` |
| Tự chốt | 1,01–99,99: hai bánh xe 1–99 (`BoxBetClock.ts:25`), ghép thành `aa.bb` (`AviatorBoxBet.ts:500`). Phần lẻ không chọn được ,00 | `mul` 101..9999 | KHỚP |
| Mức cược | Phỉnh cộng dồn 5K / 50K / 500K / 5 tr [ĐO: `customEventData` của nút `onClickBtnBet` trong scene]; mặc định 10K (`AviatorController.ts:231`); số dư dưới 1.000 thì không cược (`AviatorBoxBet.ts:362-363`); thiếu tiền thì gửi trọn số dư | Tối thiểu 1.000, trần 100 tr mỗi ô mỗi ván (Q3) | KHỚP: trần là của server |
| Điểm nổ, RTP | Server quyết, client không có số nào | `CrashPoint`, e = 3%, chặn ×100 (Q1) | KHỚP [SUY] |
| Thời gian cược | `tFB` do server gửi; còn 0,4 s thì client thôi cho cược (`AviatorBoxBet.ts:358`) | 8 s, rồi 3 s cất cánh (Q2) | Cấu hình |
| Lông vũ | Không có | 5 lông = nổ hũ (`SunPhungFlightScript`) | Bản đời B không dùng `SunPhungFlightScript` |
| **Hũ** | `eI {jp, mOdd}`: số hũ và **mốc hệ số**; hệ số vượt `mOdd` thì hũ sáng (`:222`, `:608-610`). Kết ván có `iJp` ⇒ hoạt cảnh hũ; `etW.bM` là phần của mình, hiện "Thắng hũ: …" (`:494`, `:716-724`). Lịch sử `jpl` mang từng người `{dn, jpa}` (`T656/TableCellLSHAviator.ts:29-33`). Lệnh chưa chốt lúc nổ bị tô đỏ như thua, cả ở ván nổ hũ (`T655/ListUserBetv2.ts:177-182`). Không có chữ nào nói ai được chia | 5 lông ⇒ mọi cược của phiên chia theo cược; lệnh chưa chốt thắng ở điểm nổ (J6) | **KHÁC** (A20) |

Việc phải làm:
- **Luật thuần**: `RateCurve` nhận tham số (tốc độ, hệ số hãm; đời B: 0,06 / s, không hãm). `CrashPoint`, `Payout`, `BetAdmission`
  dùng lại. Bản đời B không có lông vũ.
- **Tên**: đây là bản thứ hai của họ `Aviator` ⇒ tách tên bản ngay trong cùng đợt (CLAUDE.md §2), kể cả Sun Phụng.
- **Hũ**: A20 [CHỦ 2026-12-14]. Chủ chọn "Như Sun Phụng, mOdd 100" (phương án đề xuất ở §8), rồi nói thêm (nguyên văn, 14/12): "nhưng
  mà aviator của go88 hitclub khác sunwin , của go88 hitclub là tàu bay 1,000X sẽ Nổ Hũ". Chốt:
  - `mOdd` = 1.000, đúng mặc định của client (`minOddToTriggerJackpot = 1e3`, `T651/AviatorController.ts:140`; server ghi đè qua
    `eI.mOdd`, `:222`);
  - còn lại như Sun Phụng 506: hũ chia cho mọi cược của phiên theo tổng cược; mầm 50 triệu, góp 650 phần vạn; admin nổ hũ (Mô hình A
    bản 2);
  - lệnh chưa chốt của ván nổ hũ thì thua như ván thường, vì client vẽ chúng thua. Khác Sun Phụng J6 [SUY].
  - Còn mở; làn Laptop B giải trong plan, chủ chọn:
    - trần ×100 của họ (`RateCurve.Most`) là của client Sun Phụng; bản Classic cần trần riêng, ít nhất 1.000×;
    - ván thường có được chạm 1.000× (hũ nổ tự nhiên) hay chỉ ván admin chọn mới nổ.
- Phần còn lại của 221 (hũ, dây đời B) giao làn mới trên Laptop B của chủ; làn này không viết mã.
- Lead cổng cấp gid chuẩn (đời B 221, Sunwin 506). Mã chuẩn của bản Classic: 2506, bảng `docs/cong/README.md` §5. Mã luật không ghi gid.

Bước 1, lead cổng duyệt 2026-12-13 (mã viết sau khi chuỗi Miền Nam, Sâm vào main; không đổi hành vi):
- **Bản ghi vàng trước**, commit riêng: đường cong, bầu trời lông vũ, sàn điểm nổ, điểm nổ, quyết toán, tiền trả của Sun Phụng.
- **Đường cong nhận tham số**: `RateCurve(speed, damping)`. Tầng họ không có đường cong mặc định; đối tượng của Sun Phụng ở bản.
- **Tên bản**: `SunPhung` (Sunwin 506) và `Classic` (đời B, để dành tới bước 2). Phần riêng Sun Phụng mang tên bản:
  `SunPhungRules`, `SunPhungFlightScript`, `SunPhungJackpotFlight`, thư mục `Games.Aviator/SunPhung/`.
- **Phế bắt buộc**: `CrashPoint.Draw` / `FromDraw` nhận `edgeBp` bắt buộc, bỏ mặc định 3%. `DefaultEdgeBp` giữ ở họ, gọi tên tường minh.
- **Không gid ở tầng họ**: `AviatorJackpotAsker` nhận gid bắt buộc. Hằng 506 ở tầng dây và dữ liệu thì lead nhận về bước 2, cùng làn
  Phương ngữ, khi có mã chuẩn.
- Phần hũ: A20 đã chốt [CHỦ 2026-12-14], xem dòng **Hũ** ở trên: `mOdd` 1.000, còn lại như Sun Phụng 506; hai điểm còn mở ghi ở đó.

Bước 1 đã viết 2026-12-13, nhánh `portal/rules-a`: bản ghi vàng giữ đúng băm. Còn lại cho các bước sau:
- `AviatorRoundStore` (tầng họ) vẫn gọi sàn điểm nổ lông vũ của Sun Phụng lúc nổ hũ. Chỗ này đổi khi A20 chốt hũ của đời B.
  Điều kiện lead cổng đặt cho bước 2: hết bước 2, `Platform.Infrastructure/Games/Aviator` không còn `using Games.Aviator.SunPhung`.
  Luật nổ hũ lấy từ bản, vd. một delegate truyền vào store cạnh đường cong (`docs/THIET-KE-AVIATOR.md` §2).
  - Bước 2a (2026-12-13) làm xong điều kiện này: store nhận `AviatorVersion(Curve, Jackpot)`, với `Jackpot` là
    `AviatorJackpotRule(Crash, Rest)` hoặc null. Nghỉ 7 s của hũ chuyển từ `RoundSchedule` về `SunPhungRules.JackpotRest`.
    Bản đời B tạm `Jackpot = null` cho tới khi A20 chốt.
  - Bước 2b (2026-12-13): `Games.Aviator/Classic/ClassicRules.cs`. `Curve` = (0,06; 0), tức `calHeSo` của client
    (T651/AviatorController.ts:645-647), tới trần lúc 76.753 ms; `Version` = đường cong, không hũ. Chưa nối dây.
- Đã làm ở bước 1 (lead cổng kiểm lại 2026-12-14):
  - `FlightEvent` / `FlightEventKind` (khung 914 của Sun Phụng) thành `SunPhungFlightEvent` / `SunPhungFlightEventKind`, trong
    `Games.Aviator.SunPhung`. Đời B không có khái niệm này.
  - `AviatorCrashAdmin.SetAsync` nhận đường cong của game được hỏi; trang admin truyền `SunPhungRules.Curve` cạnh hằng gid của nó.

Bước 3, đặt 2506 lên host (plan lead cổng duyệt 2026-12-14; nhánh `portal/rules-a`):
- C1, chỉ đổi tên: phần dây và hiển thị của Sun Phụng ở host mang tên bản, trong `Games/Aviator/SunPhung/` và
  `Platform.Protocol/Aviator/SunPhung/` (`AviatorSunPhung*`). Tầng họ của host không nhắc kiểu nào của bản: seed bầu trời là
  `RoundSeed.Draw` của họ, người lái thấy hũ qua `IAviatorJackpotClose`.
- C2: `Games.Aviator/AviatorVersions.cs` là chỗ DUY NHẤT gid chọn luật (506 → `SunPhungRules.Version`, 2506 → `ClassicRules.Version`,
  mã lạ ném lỗi). Mọi host đăng ký phần họ của cả hai bản theo khoá gid (`AviatorHosting.AddAviatorVersion`): options, nguồn rút,
  số đo (tag `game`), store, lịch sử, người lái. Dây Sunwin (`AviatorSunPhungHosting`) chỉ nối 506. V573 đưa 2506 vào ĐÓNG: dòng lease và
  công tắc, không gì khác. Đóng thì người lái 2506 chỉ giữ lease, không mở ván.
  - Chưa có: dây đời B của Aviator (zone `MiniGame`, `aviatorPlugin`, lệnh 100000–100016), cần gạt điểm nổ và trang admin cho 2506,
    hũ đời B (A20). Hằng 506 của trang admin và sảnh hũ trỏ `SunPhungRules.GameId`.

## 24. Lô Đề (gid 1005) — Lô Đề KHỚP, thêm Nuôi số; Siêu Tốc KHÁC: MD5

Hai game mang số 1005:
- **Lô Đề**: lối vào `vgld_1005` (`T589/LobbyConstants.ts:30`), bundle `lode`. Mã: `T590/LodeController.ts`,
  `T590/LodeRequestHander.ts`. Nuôi số ở `subgames/lode/scripts/T590/LDPopupNuoiSo.ts` và `LDPopupXacNhanNuoiSo.ts`. REST riêng
  `/lotte/*` (`LodeRequestHander.ts:37-52`).
- **Lô Đề Siêu Tốc**: lối vào `mn_1005`, gid `LODE_ST = 1005` (`T589/LobbyConstants.ts:56`, `T642/MessageCardGameHandler.ts:109`),
  bundle `lodest`. Mã: `T591/LodeSTController.ts`, `T591/LodeSTRequestHander.ts`. REST ở `urlLodeSTMd5`
  (`LodeSTRequestHander.ts:33-44`); socket gửi kỳ mới 200 và kết quả 201 (`LodeSTMessage.ts`).
- **Hitclub**: mọi tệp mã trên và các tệp của hai bundle giống hệt sau khi chuẩn hoá `T###` [ĐO].
- **Bản Sunwin**: họ `Games.LoDe`, bản `Classic` (302) và `SieuToc` (303) ([`../THIET-KE-LO-DE.md`](../THIET-KE-LO-DE.md)). Client
  Sunwin dùng REST khác hẳn ([`../HOP-DONG-LO-DE.md`](../HOP-DONG-LO-DE.md)) nhưng cùng bộ mã loại cược.

**Lô Đề** (so với 302):

| Điều | Hitclub/Go88 | Sunwin 302 | Kết luận |
|---|---|---|---|
| Loại cược | 20 mã `code` trong 8 nhóm `type`: `loto`, `loxien`, `lotruot`, `dauduoi`, `de`, `3cang`, `loda`, `xiuchu` (`LodeController.ts:1441-1659`); Trung chơi 3 càng bằng mã `xiuchu_*` trong nhóm `3cang` | Cùng mã, cùng nhóm theo miền (THIET-KE-LO-DE §4.2–§4.3) | KHỚP |
| Tỉ lệ, chữ hướng dẫn | Dữ liệu server: `rate`, `guide` có `{{ODDS}}`, `pay_number`, `max_number`, `min_amount`, `max_amount` (`:617-630`, `:721-726`) | Dữ liệu server (`game.lode_category`) | KHỚP |
| Miền, đài, giờ chốt | Ba miền `bac` / `trung` / `nam`; đài theo ngày (`/lotte/cities?date=`); giờ chốt `time_release` từng đài (`:736-740`, `:1064`) | Ba miền, lịch đài, chốt 15 phút trước giờ xổ | KHỚP (số liệu server) |
| Đặt hai bước | `betLodeAPI(…, false)` xem trước (`:1207`), `true` đặt thật (`:1203`) (đính chính 14/12, `go88/HOP-DONG-LO-DE.md` mục 1) | Hai bước | KHỚP |
| Kết quả | Xổ số thật theo ngày và đài (`/lotte/results?date=&city=`) | Xổ số thật, hai nguồn phải khớp | KHỚP |
| **Nuôi số** | Một lệnh cho nhiều đài × nhiều ngày; mỗi miền một yêu cầu `{from_date, to_date, city_ids, category_id, numbers, amount, region}` (`LDPopupNuoiSo.ts:886-894`). Server đặt một vé mỗi kỳ, trả `{total_tickets, succeeded_tickets, failed}`; client báo "Đặt được a/b vé" (`LDPopupXacNhanNuoiSo.ts:88-107`). Có mã lỗi "quá số kỳ" `032` (`LodeAutoBetTypes.ts`) | Không có: vé đặt từng kỳ, tới 6 ngày trước | **KHÁC** (A21 a) |

**Lô Đề Siêu Tốc** (so với 303):

| Điều | Hitclub/Go88 | Sunwin 303 | Kết luận |
|---|---|---|---|
| Bảng giải | ĐB và giải 1–7 (`special`, `prize1` … `prize7`, `LodeSTController.ts:949-957`): khuôn Bắc | Khuôn Bắc, 27 số | KHỚP |
| Dòng kỳ | `/games` trả danh sách; chu kỳ = 60 × `id` giây (`:3559`) | 60 / 180 / 300 s | KHỚP nếu `id` là 1 / 3 / 5 [SUY] |
| Loại cược | Danh mục theo tab, `betTypes` chọn bằng `id` số (`:3282-3290`) | 13 loại khuôn Bắc | Cùng bộ loại [SUY]; dây khác (§7) |
| **MD5** | Kỳ mới mang `md5` (`onNewRound`, `:3636-3643`); kết quả mang `md5` và `origin` (`:958-959`); nút chép hai chuỗi (`:3677-3690`). `md5` rỗng thì không hiện (`:3692`) | Không MD5; rút kết quả lúc đóng kỳ, nên admin đặt được kết quả lúc đó (THIET-KE-LO-DE §0, §20) | **KHÁC** (A21 b) |
| **Nuôi số** | `/user/pre-bets`: `{gameId, betTypeId, categoryId, selectedNumbers: [{number, amount}], sessionsAheadList: [1 … n]}`, đặt cho n kỳ tới, n chọn từ 1 tới 20 (`LDPopupNuoiSoST.ts:28`, `:370-394`) | Không có | **KHÁC** (A21 a) |

Việc phải làm:
- Luật vé và bảng giải không đổi.
- Chủ trả lời A21 [CHỦ 2026-12-14], chọn "Làm cả hai" (đúng phương án đề xuất ở §8). Giao làn mới trên Laptop A của chủ; làn này
  không viết mã.
- **Nuôi số** (cả hai bản), A21 a: Lô Đề tới 6 ngày như 302, Siêu Tốc 1–20 kỳ; mỗi vé trừ tiền ngay lúc đặt, mỗi vé một giao dịch.
  Cần plan đường tiền và dây, lead cổng duyệt.
  - Mỗi vé vẫn là một giao dịch `Bet` riêng; một lệnh nuôi số là nhiều vé, và có thể chỉ thành công một phần.
  - Khoá chống trùng của từng vé phải sinh từ lệnh. Client không gửi mã lệnh: bấm hai lần là hai lệnh [SUY].
  - Bản 303 phải nhận vé cho kỳ chưa mở. Hiện mỗi dòng kỳ chỉ có một kỳ mở (V130).
- **Siêu Tốc MD5**, chủ bật (A21 b):
  - kết quả rút lúc **mở** kỳ, cam kết ràng buộc kết quả (tiền lệ Tài Xỉu MD5, §3.2);
  - admin đặt kết quả cho kỳ kế, trước khi kỳ đó mở, như Tài Xỉu MD5; không còn đặt lúc đóng.

## 25. Keno (gid 129873) — KHÁC: game khác (20 bi trong 80, 19 cửa, 8 bàn, không có vé); RNG, một bàn trước (chủ chốt)

Nguồn:
- **Client**: lối vào `vgkn_1003`, `KENO = 129873` (`T589/LobbyConstants.ts:27`, `T642/MessageCardGameHandler.ts:105`), bundle `keno`.
  - Mã ở thư mục mã chính: `T126/KenoController.ts`, `PopupDanhKeno.ts`, `TableKenoUI.ts`, `OddsKeno.ts`.
  - Ảnh luật `Sprites/luatCHoiKeno.png`, `Sprites/luatCHoiKeno2.png` (tính từ `assets/`); popup `Help/PopupHelpKeno.prefab`.
- **Client nói thẳng với một nhà cung cấp Keno bên ngoài**, không qua server game. `user/auth` gửi `operator_id` cùng token sảnh, nhận
  `session_id` và số dư riêng; lệnh cược gửi kèm `rate` (`KenoController.ts:229-240`, `:301-330`, `:436-449`). Hàm
  `member/changeBalance` có nhưng không ai gọi [ĐO].
- **Hitclub**: các tệp mã trên giống hệt sau khi chuẩn hoá `T###` (riêng `KenoController.ts` khác hai chỗ do dịch ngược, không chạm
  luật); hai ảnh luật trùng từng byte [ĐO].
- **Bản Sunwin**: Keno cc30 (gid Sunwin 415, [`../lich-su/THIET-KE-KENO.md`](../lich-su/THIET-KE-KENO.md)): 10 bi trong 40, 20 cửa phụ, vé 2–8 số, một bàn.

Luật theo ảnh [MÃ: hai ảnh luật]:
- Rút 20 bi trong 80; tổng từ 210 tới 1.410.
- **Tài** ≥ 811, **Xỉu** ≤ 810; **Chẵn / Lẻ** theo tổng; **Tài Lẻ, Xỉu Lẻ, Tài Chẵn, Xỉu Chẵn**.
- **Rồng / Hòa / Hổ**: Rồng là chữ số hàng chục của tổng, Hổ là hàng đơn vị; số lớn hơn thắng, bằng nhau là Hòa. Ví dụ tổng 639:
  Rồng 3, Hổ 9 ⇒ Hổ.
- **Trên / Hòa / Dưới**: hơn 10 bi trong 1–40 ⇒ Trên; 10 và 10 ⇒ Hòa; hơn 10 bi trong 41–80 ⇒ Dưới.
- **Ngũ hành** theo tổng: Kim 210–695 · Mộc 696–763 · Thủy 764–855 · Hỏa 856–923 · Thổ 924–1.410.

Những gì client cho biết [MÃ]:
- 19 cửa, mã `bet_type`: `big small odd even dragon dt_tie tiger up tie down big_odd small_odd big_even small_even gold wood water
  fire earth` (`PopupDanhKeno.ts:78-186`).
- Tỉ lệ do server gửi theo từng ván (`odds` mang `round_id`, `KenoController.ts:975-998`); ảnh không in số nào.
- 8 bàn: Quick Keno 1 và 2, Max Keno 1 và 2, Xuân, Hạ, Thu, Đông (`KenoTabType`, `:25-34`). Lịch mỗi bàn do server gửi (`time_bet`,
  `time_stop_bet`, `time_create_result`, `time_display_ball`, `time_schedule`, `:958-963`).
- Không có vé tự chọn số.

Kết luận: Keno 415 khác số bi, ngưỡng và cửa, lại có vé. Chỉ dùng lại được khung: vòng đời ván, cược cửa theo tỉ lệ, quyết toán.
Luật 20 bi trong 80 là một bản mới của họ `Keno`.

Xác suất chính xác và tỉ lệ đề xuất. Xác suất tính bằng cách đếm hết mọi cách chọn 20 bi trong 80 theo (số bi, tổng, số bi thấp)
[ĐO]; tỉ lệ gồm vốn, nhắm ~96% như Keno 415:

| Cửa | P(thắng) | Tỉ lệ đề xuất | RTP |
|---|---|---|---|
| Tài / Xỉu | 49,78% / 50,22% | 1,92 | 95,58% / 96,42% |
| Chẵn / Lẻ | 50,00% | 1,92 | 96,00% |
| Tài Lẻ / Xỉu Lẻ | 25,00% | 3,84 | 96,00% |
| Tài Chẵn / Xỉu Chẵn | 24,78% / 25,22% | 3,87 / 3,80 | 95,90% / 95,84% |
| Rồng / Hổ | 45,00% | 2,13 | 95,85% |
| Hòa (Rồng Hổ) | 10,00% | 9,6 | 96,00% |
| Trên / Dưới | 39,84% | 2,41 | 96,01% |
| Hòa (Trên Dưới) | 20,32% | 4,72 | 95,93% |
| Kim · Mộc · Thủy · Hỏa · Thổ | 10,25% · 20,15% · 38,80% · 20,34% · 10,45% | 9,36 · 4,76 · 2,47 · 4,72 · 9,18 | 95,95% · 95,93% · 95,85% · 96,00% · 95,95% |

Ra Hòa thì Rồng, Hổ, Trên, Dưới đều thua, như Keno 415 (RTP ở bảng đã tính như vậy).

Chủ trả lời A22 [CHỦ 2026-12-14], chọn "RNG, 1 bàn trước" (đúng phương án đề xuất ở §8):
- kết quả do server rút bằng RNG mật mã như Keno 415: không phụ thuộc nguồn ngoài, admin can thiệp được;
- mở một bàn trước, nhịp như Keno 415;
- bảng tỉ lệ trên được duyệt (~96% mọi cửa; ra Hòa thì Rồng / Hổ / Trên / Dưới thua).

Việc phải làm (giao làn mới trên Laptop A của chủ; làn này không viết mã):
- Bản mới của họ `Keno`: luật thuần rút 20 trong 80 bằng RNG tiêm vào, xếp loại tổng, bảng tỉ lệ là dữ liệu. Test ghim các xác suất
  trên tới phân số.
- Lead cổng cấp gid chuẩn.
- Dây: client nói chuyện với nhà cung cấp ngoài (§7).

## 26. Xì Dách (gid 7994) — KHỚP Xì Hoàng Gia; chỉ khác mốc tự rút

Nguồn:
- **Client**: bundle Ktek `subgames/ktek_rng_7994` (74 tệp `.js`, scene `R7994.fire` và `R7994L.fire`), ảnh luật
  `subgames/ktek_rng_7994/Sprites/Info_XiDealer_Normal.png`. Sảnh mở `R7994` (`_frompack/configLobby_3b7c5b6e.json:624-626`;
  Hitclub cùng tệp, `:670-672`).
- **Hitclub**: 74 tệp giống hệt; ảnh luật trùng từng byte [ĐO].
- **Bản Sunwin**: Xì Hoàng Gia (gid Sunwin 422, socket cc30), họ `Games.XiDach`
  ([`../THIET-KE-XI-HOANG-GIA.md`](../THIET-KE-XI-HOANG-GIA.md) §4.1, R1–R13).

Luật theo ảnh, KHỚP R1–R13 [MÃ: ảnh luật]:
- Đặt cược 15 s. Cửa phụ Con Đôi và Cái Đôi thắng gấp 16 lần (nhãn X16). Có đánh biên.
- 52 lá; A tính 1, 10 hoặc 11. Người chơi phải đủ 16 điểm, nhà cái đủ 15. Quá 21 là quắc.
- Xì Bàng và Ngũ Linh thắng 2 lần, ở cả phía nhà cái lẫn người chơi. Thứ tự: Xì Bàng > Xì Dách > Ngũ Linh.
- Dưới 16 hoặc từ 28 trở lên thì thua bất kể bài kia. Ngũ Linh gặp Ngũ Linh: ít điểm hơn thắng, bằng nhau hòa.

**KHÁC — mốc tự rút**:
- Client cho chọn 16–21 (`subgames/ktek_rng_7994/scripts/T454/PopupSetting7994.js:44`); bật lên thì mặc định 18 (`:125`).
- Ta nhận 16–18, ngoài dải thì ném lỗi (`Games.XiDach/DealerPlan.cs:132-141`); server đọc `maxScore`
  (`Platform.GameHost/Games/XiDach/XiDachSession.cs:428`).

Việc phải làm:
- `AutoDraw.MostTarget` thành tham số của bản: Sunwin 18, Ktek 21. Không cần hỏi chủ: đây là lựa chọn của người chơi, đúng theo client.
- Dây Ktek khác cc30: việc nối dây ([`DOI-CHIEU-NHA-CUNG-CAP.md`](DOI-CHIEU-NHA-CUNG-CAP.md) §8).

## 27. Blackjack (gid 10) — gid 10 không có client; Xì Dách của sảnh là 7994

- Hai client có hằng số `BLACK_JACK = 10` và `"ktcg_100"` (`T642/MessageCardGameHandler.ts:94`, `:140`). Mã chỉ dùng chúng ở luật vẽ
  lá 2 (`T604/GameCardSprite.ts:139`, `T062/GameCard.ts:18`) [MÃ].
- `"ktcg_100"` cũng là `LobbyConstants.XIDACH` (`T589/LobbyConstants.ts:8`).
  - Bảng hũ ghép nó với gid 7994 (`T588/JackpotConfigManager.ts:37`).
  - Cảnh mang tên `XiDach` là `"g7001"` (`T063/GameDefine.ts:81`).
- Nhưng **không có bundle hay scene** `g7001` ở cả hai client, và cấu hình sảnh kèm client không có mục `ktcg_100` [ĐO]. Bảng game
  của Go88 ghi "Vào được: Không" ([`go88/README.md`](go88/README.md) §4, dòng 15).
- **Đọc lại theo lời chủ** (2026-12-13, như §21) [ĐO]: không cấu hình sảnh nào có `ktcg_100`; `g7001` không có trong
  `GameBundleConfig`, cũng không có trong danh sách tải từ xa (`T070/BaseScene.ts:801-909`). Ô Xì Dách của sảnh là game Ktek: Go88
  `xidealer` → `R7994` (`_frompack/configLobby_3b7c5b6e.json:624-626`), Hitclub `ktc_7994` → `R7994` (`:670-672`).
- Kết luận: không mở gid 10. Xì Dách nhà cái chơi được là 7994 (§26).
