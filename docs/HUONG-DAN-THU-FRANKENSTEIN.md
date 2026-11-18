# Thử Frankenstein như người chơi

Viết cho: chủ dự án. Làn `game/cc30-respin`, bản Frankenstein (gid 433) đủ bước B–I của `THIET-KE-SLOT-CC30-RESPIN.md` §10.2:
- lượt thường 20 dòng, **Tiền Thưởng** ("Hồi Sinh Frankenstein") khi có từ 6 ô Pin, **15 ô Pin nổ GRAND**;
- **Pin Mega đủ ⇒ 10 lượt miễn phí**; trong miễn phí từ 5 Pin Mini ⇒ **respin "Tiếp Năng Lượng"** (Pin dính, quay lại phần còn lại);
- một GRAND mỗi mức (10 hũ tiền thật, mức thứ 10 khoá `a`);
- chơi thử, lịch sử, trang admin (lệnh lượt kế + auto thua).

Bước J chạy client thật trên Chrome cục bộ (`e2e/frankenstein-local.mjs` + `e2e/frankenstein-flow.mjs`): vào game, lượt rút, Tiền Thưởng 8 Pin, vòng miễn phí
với chuỗi respin, mạng chết giữa respin, GRAND nổ trong respin rồi vòng chơi tiếp, về sảnh **giữa chuỗi respin** rồi vào lại — **đều đã thấy chạy đúng
trên client thật** (bản có vá #56: 78/78, 7 material vẽ được, 0 lỗi trang).
Dòng đánh ✅ là agent đã thấy chạy đúng (bài test server hoặc client thật); chủ dự án thử lại trên production.

## Trước khi thử

1. Lead gộp nhánh `game/cc30-respin` và deploy. Làn này không tự gộp, không tự deploy.
2. Mở công tắc: `game-switch 433 open`. Migration V393 đưa game vào ở trạng thái **đóng**.
3. **Vá client #56** (nhánh client `cc30-respin/client`, đánh dấu "CHỜ GÓI"): dựng lại 2 effect thiếu (7 material: nền, màn tải, chuyển cảnh, tổng thắng,
   thắng lớn, nhân vật hũ, đèn pin) và sửa bảng chọn cược chia cho 20 dòng (FK5). **Chưa có vá này** thì game vẫn chơi được, tiền đúng, nhưng 7 phần đó
   không vẽ và engine báo lỗi mỗi khung (đã đo: 48 renderer, 0 pass). Lead phát hành vá này cùng đợt client kế tiếp.

## Luật để đối chiếu

- **Cược:** 5 cuộn × 3 hàng, **20 dòng cố định**. 10 mức tổng cược: 1K · 2K · 5K · 10K · 20K · 50K · 100K · 200K · 500K · 1M. Cược một dòng = tổng / 20
  (giá xu ở bảng chọn cược, sau vá #56).
- **Bảng trả** (lần cược dòng, 3 / 4 / 5 ô): Wild (K) 20/40/100 · Frankenstein (2) 20/40/100 · nhà khoa học (3) 15/30/60 · bộ não (4) 12/25/50 ·
  bình thuốc (5) 10/20/40 · ống DNA (6) 8/15/30 · A (7), K (8) 5/10/20 · Q (9), J 3/5/10. Wild thay mọi ký hiệu **trừ Pin**; Pin cắt dòng. Mỗi dòng
  trả một tổ hợp, tổ hợp có tiền cao nhất.
- **Tiền Thưởng** (tổng cược × hệ số, theo số **ô** Pin, Pin Mega đủ là 4 ô, Pin Mega bị cắt là 2 ô): 6 ×5 · 7 ×10 · 8 ×20 · 9 ×30 · 10 ×50 ·
  11 ×100 · 12 ×200 · 13 ×300 · 14 ×500 · **15 ⇒ GRAND**. Lượt thường trả ngay; trong miễn phí trả ở cuối chuỗi respin.
- **Pin Mega đủ (2×2) ⇒ 10 lượt miễn phí** (Mega bị cắt không mở). Lượt có cả Tiền Thưởng và Mega đủ thì trả cả hai.
- **Vòng miễn phí:** không có Pin Mega, không trúng thêm lượt. Lượt có **từ 5 Pin Mini** ⇒ chữ "Tiếp Năng Lượng", Pin dính, quay lại mọi ô khác;
  có Pin mới ⇒ thêm một respin; không có ⇒ hết chuỗi, trả Tiền Thưởng theo số Pin cuối (5 Pin: không có gì). Respin **không trả dòng**, **không tốn
  lượt miễn phí**. Đủ 15 ô Pin ⇒ GRAND, **vòng miễn phí chơi tiếp**.
- **Hũ GRAND:** mầm 750 lần tổng cược (mức 1K: 750.000; mức 1M: 750.000.000); mỗi lượt trả tiền góp 1%. Nổ xong về đúng mầm.
- **Tỷ lệ** (20 triệu lượt mô phỏng): RTP **93,57% ± 0,15%** gồm hũ — dòng lượt thường 56,77%, Tiền Thưởng lượt thường 5,33% (1 trong ~121 lượt),
  vòng miễn phí 30,25% (1 trong ~147 lượt, trung bình 1,9 chuỗi respin mỗi vòng), GRAND 1,21% (rất hiếm). Muốn thấy nhanh thì dùng lệnh admin.

## Thử

| # | Làm gì | Phải thấy |
|---|---|---|
| 1 | Bấm biểu tượng Frankenstein ở sảnh | ✅ Vào game; 10 mức cược, mức cuối 1M; hũ của mức đúng mầm (lần đầu) |
| 2 | Mở bảng chọn cược | Giá xu = tổng / 20 (mức 10K: **500**). Chưa có vá #56 thì hiện 400 |
| 3 | Bấm quay | ✅ Số dư trừ đúng tổng cược; dòng thắng nháy, tiền cộng đúng; hết lượt số dư đúng |
| 4 | Lệnh admin "Tiền Thưởng 8 Pin (×20)", quay | ✅ Lưới có đúng 8 Pin Mini, nấc ×20 của thanh pin sáng, nhận 20 × tổng cược (+ dòng nếu có) ngay ở lượt đó |
| 5 | Lệnh admin "Vòng miễn phí (Pin Mega đủ)", quay | ✅ Pin Mega 2×2 hiện đủ ⇒ 10 lượt miễn phí, client tự quay; lượt có ≥ 5 Pin Mini ⇒ "Tiếp Năng Lượng", Pin dính, client tự respin; hết chuỗi trả Tiền Thưởng; số lượt miễn phí không giảm trong respin |
| 6 | Tắt Wi-Fi 5–10 s ngay lúc client đang respin rồi bật lại | ✅ Client tự nối lại, chơi tiếp chuỗi; không bước nào chơi hai lần |
| 7 | Lệnh admin "Vòng miễn phí + GRAND", quay | ✅ Một lượt miễn phí có 5–8 Pin, mỗi respin thêm Pin tới kín 15 ô ⇒ cảnh JACKPOT (đèn pin), hũ về mầm, **vòng miễn phí chơi tiếp** tới hết 10 lượt |
| 8 | Về sảnh giữa vòng miễn phí (hoặc giữa chuỗi respin), mở lại | ✅ Vòng dở chạy tiếp (respin dở: Pin dính hiện lại, client quay tiếp); tiền đúng |
| 9 | Thắng lớn (vd. chuỗi respin kết thúc ở 10 Pin trở lên) | Chữ BIG từ 20 lần tổng cược, MEGA từ 50, SUPER từ 80 (tính trên cả lượt miễn phí gồm respin của nó) |
| 10 | Lịch sử cược → "Chi tiết" | Tổng kết; tab Normal, "Free n", "Respin n"; lưới, dòng, Tiền Thưởng, Pin Mega đúng lúc đó |
| 11 | Lịch sử hũ | Lần nổ GRAND, tên mình, tiền cược, tiền hũ |
| 12 | Chơi thử | Bài dạy client tự chạy (18 khung); ✅ sau đó server trả lời (`ngt`, `fgt`, `rgt`), số dư thật không đổi |
| 13 | Về sảnh, hồ sơ → lịch sử chơi | Dịch vụ "Frankenstein", dòng `#FK…` với cược, thắng, "n lượt respin", "Vòng miễn phí", "nổ hũ GRAND" |
| 14 | Tắt công tắc (`game-switch 433 close`) | ✅ Lượt quay trả tiền bị từ chối "bảo trì"; phiên đang dở vẫn chơi nốt khi vào lại |

Thấy sai ở bước nào: gửi **số phiên** (trong lịch sử cược) và ảnh màn hình. Làn tra phiên đó trong DB.

Danh sách lịch sử cược của client này không có chấm "Free", ô giá xu (nếu có trên màn) có thể hiện `NaN` (server dùng chung một dạng dòng
cho cả họ, không gửi `freeGameTotal`, `betDenom`); chi tiết từng phiên thì đủ. Báo nếu muốn có — sửa ở phần chung của họ.

## Trang admin: lệnh lượt kế, auto thua

Trang admin → **Chỉnh cầu → Mini Slot**, khối **"Slot cc30"**, nút **"Frankenstein"**. Cần Super Admin; lệnh chỉ chạy khi đăng ký đóng.

| # | Làm gì | Phải thấy |
|---|---|---|
| 15 | Xem khối → Frankenstein | ✅ Bảng 10 GRAND (1K … 1M) đúng số trong game |
| 16 | "Tiền Thưởng n Pin" (6–14) cho một người; người đó quay | ✅ Đúng n Pin Mini, không Pin Mega, trả hệ số × tổng cược; lệnh "Đã áp" |
| 17 | "Vòng miễn phí + GRAND"; quay | ✅ Như bước 7; lệnh "Đã áp" ngay lượt đó |
| 18 | "Không trúng gì"; quay | ✅ Lượt trắng: không dòng, dưới 6 Pin, không Pin Mega đủ |
| 19 | Mục **Auto thua**, dòng #433 "Slot cc30": 100%, Lưu; quay | ✅ Lượt trắng như trên; nguồn "Auto thua"; **đặt lại 0%** |

## Kiểm tiền (lead hoặc agent chạy)

- `reconcile` sạch: các phép kiểm Slot cc30 chạy chung cho Na Tra, Ông Đồ, Bí Ngô, Frankenstein (bước respin và lượt miễn phí là bước sau).
- Số dư người thử = số trong `ledger.account` (loại 1) sau mỗi phiên.
