# Thử Tây Du như người chơi

Ngày: 2026-11-19 · Trạng thái: 🟢 HIỆN HÀNH — các bước chủ dự án tự thử Tây Du (gid 412) trên production sau khi lead gộp và deploy.

Viết cho: chủ dự án. Làn `game/cc30-ways`, bản Tây Du đủ bước TW–TJ của [`THIET-KE-SLOT-CC30-WAYS.md`](../THIET-KE-SLOT-CC30-WAYS.md) §7.3:
- màn **dọc**, 5 cột, lưới **mở từ 3 lên 6 hàng** nhờ Kim Đan, all ways (243 … 7.776 cách);
- **Đại Náo Thiên Cung**: 8 lượt miễn phí, Wild dính, hệ số nhân một lần ở cuối;
- **Tiệc Bàn Đào**: 9 quả đào, nổ 1 trong 3 hũ của mức cược (18 hũ tiền thật);
- chơi thử, lịch sử (mã `TY`), trang admin (lệnh lượt kế + auto thua).

Dòng đánh ✅ là agent đã thấy chạy đúng (bài test server trên PostgreSQL thật, hoặc client thật ở `e2e/taydu-flow.mjs`); chủ dự án thử lại trên production.

## Trước khi thử

1. Lead gộp nhánh `game/cc30-ways` và deploy. Làn này không tự gộp, không tự deploy.
2. Mở công tắc: `game-switch 412 open`. Migration V401 đưa game vào ở trạng thái **đóng**.
3. Không cần vá client: bundle `cc30-tayduthankhi2-9947` và biểu tượng `ico_taydu` đã có trong bản client đang phát hành
   (`deploy/client/available-games.json:43`, bật, màn dọc).

## Luật để đối chiếu

- **Cược:** 6 mức tổng cược 2K · 5K · 10K · 50K · 100K · 500K. Giá xu = tổng / 100. Thắng = cách × xu bảng trả × giá xu.
- **Bảng trả** (xu mỗi cách, chuỗi 3 / 4 / 5 cột): Kim Cang Trát 100/120/150 · Quạt Ba Tiêu 50/90/120 · Ngọc Tịnh Bình 40/60/100 · Thừng Hoàng Kim
  25/50/80 · A 20/25/55 · K 10/15/50 · Q 8/10/30 · J 6/8/20.
- **Kim Đan** (chỉ cột 2–4, mỗi cột nhiều nhất một): là Wild, thay mọi ký hiệu trừ Hồ Lô. Kim Đan ở cột 2 trong 3 hàng đang thấy ⇒ mở thêm một hàng; rồi
  Kim Đan ở cột 3 trong vùng đã mở ⇒ thêm hàng nữa; rồi cột 4. Cột đầu tiên không có Kim Đan thấy được thì dừng. Hàng mới tính tiền cùng hàng cũ.
- **Đại Náo Thiên Cung:** lưới mở đủ **6 hàng** (Kim Đan ở cả 3 cột 2-3-4) ⇒ 8 lượt miễn phí, không thêm lượt. Ô giữa (cột 3, hàng 2) là Wild ngay từ đầu; mỗi
  lượt có thể thêm **một** Wild ở cột 2–4. Mọi Wild **giữ tới hết vòng**. Hệ số bắt đầu ×1; mỗi loại vũ khí có chuỗi 5 cột trong lượt thì +1. Hết vòng: **tổng
  thắng × hệ số, trả một lần ở lượt cuối**. Các lượt giữa chỉ cộng dồn, chưa vào ví.
- **Tiệc Bàn Đào:** 3 Bonus Hồ Lô thấy được ở cột 1, 3, 5 ⇒ 9 quả đào, 3 mỗi hũ MINOR / MAJOR / GRAND. Mở tới khi đủ 3 quả cùng hũ ⇒ **trả trọn hũ đó**, không
  thêm gì. 20 s không bấm thì client tự chọn. Một lượt mở được cả hai: đào trước, rồi miễn phí.
- **Hũ:** mầm MINOR 25 · MAJOR 100 · GRAND 500 lần tổng cược (mức 2K: 50.000 / 200.000 / 1.000.000; mức 500K: tới GRAND 250.000.000). Mỗi lượt trả tiền góp
  MINOR 0,2%, MAJOR 0,5%, GRAND 1%. Nổ xong về đúng mầm.
- **Thắng lớn** do client tự tính: lượt thường từ 15 lần tổng cược; miễn phí 15 / 30 / 60 lần.
- **Tỷ lệ** (20 triệu lượt mô phỏng): RTP **93,41% ± 0,13%** gồm hũ. Lưới mở 4 / 5 / 6 hàng ở 12% / 2,2% / 0,75% số lượt; miễn phí 1 trong ~133 lượt, trung
  bình 29 lần cược, hệ số trung bình ×1,33; Tiệc Bàn Đào 1 trong ~394 lượt, tầng thắng MINOR 80% · MAJOR 17% · GRAND 3%. Muốn thấy nhanh thì dùng lệnh admin.

## Thử

| # | Làm gì | Phải thấy |
|---|---|---|
| 1 | Bấm biểu tượng Tây Du ở sảnh | ✅ Vào game (màn dọc); 6 mức cược, mức cuối 500K; 3 hũ của mức đúng mầm (lần đầu) |
| 2 | Bấm quay | ✅ Số dư trừ đúng tổng cược; 3 hàng; dòng thắng nháy, tiền cộng đúng; hết lượt số dư đúng |
| 3 | Quay tới khi gặp Kim Đan ở cột 2 | ✅ (server) Lưới mở thêm hàng như luật; hàng mới có ký hiệu tính tiền |
| 4 | Lệnh admin "Tiệc Bàn Đào + hũ trúng" (chọn MAJOR), quay | ✅ 3 Hồ Lô ⇒ màn 9 quả đào; mở tới 3 quả MAJOR ⇒ bảng nổ hũ, **chạm để nhận**; tiền = đúng số hũ, không thêm; hũ MAJOR về mầm |
| 5 | Lại Tiệc Bàn Đào (MINOR), tắt Wi-Fi 5–10 s ngay sau khi bấm quả đầu rồi bật lại | ✅ Client tự nối lại, mở tiếp; không quả nào mở hai lần, tiền đúng một lần |
| 6 | Tiệc Bàn Đào đang mở, về sảnh, mở lại Tây Du | ✅ (server, socket mới) Màn đào hiện lại với các quả đã mở; mở tiếp tới khi nổ |
| 7 | Lệnh admin "Đại Náo Thiên Cung (8 lượt miễn phí)", quay | ✅ Kim Đan ở cột 2, 3, 4 ⇒ lưới 6 hàng, "phá lò"; 8 lượt client tự quay; ô giữa là Wild; Wild đã có giữ tới hết; hệ số tăng khi một vũ khí chạy 5 cột; lượt cuối tổng × hệ số vào ví |
| 8 | Về sảnh giữa vòng miễn phí, mở lại | ✅ (server, socket mới) Vòng dở chạy tiếp: đủ Wild đã giữ, hệ số, số lượt còn |
| 9 | Lịch sử cược → "Chi tiết" | ✅ (REST) Tổng kết (cược, thắng, phần thường / miễn phí / hũ); "Quay thường"; "Quay miễn phí" từng lượt "Lượt a/8", "Hệ số ×n"; "Chọn hũ" với bàn đào và tên hũ |
| 10 | Lịch sử hũ | ✅ (REST) Lần nổ MAJOR/GRAND, tên mình, tiền cược, tiền hũ |
| 11 | Chơi thử | ✅ (server) Client tự phát lại 3 phiên hướng dẫn; sau đó server trả lời (miễn phí, đào chạy được), số dư thật không đổi |
| 12 | Về sảnh, hồ sơ → lịch sử chơi | ✅ Dịch vụ "Tây Du", dòng `#TY…` với cược, thắng, "Tiệc Bàn Đào nổ hũ <tầng>", "Đại Náo Thiên Cung" |
| 13 | Tắt công tắc (`game-switch 412 close`) | ✅ Lượt quay trả tiền bị từ chối "bảo trì"; phiên đang dở vẫn chơi nốt khi vào lại |

Thấy sai ở bước nào: gửi **số phiên** (trong lịch sử cược) và ảnh màn hình. Làn tra phiên đó trong DB.

## Trang admin: lệnh lượt kế, auto thua

Trang admin → **Chỉnh cầu → Mini Slot**, khối **"Slot cc30"**, nút **"Tây Du"**. Cần Super Admin; lệnh chỉ chạy khi đăng ký đóng.

| # | Làm gì | Phải thấy |
|---|---|---|
| 14 | Xem khối → Tây Du | ✅ Bảng 18 hũ (2K … 500K × MINOR, MAJOR, GRAND) đúng số trong game |
| 15 | "Tiệc Bàn Đào + hũ trúng" (chọn GRAND); quay **một** lượt | ✅ Đào mở ở lượt đó, nổ GRAND; lệnh "Đã áp" |
| 16 | "Đại Náo Thiên Cung"; quay | ✅ Lưới 6 hàng, 8 lượt miễn phí |
| 17 | "Không trúng gì"; quay | ✅ Lượt trắng: không dòng, không miễn phí, không đào |
| 18 | Mục **Auto thua**, dòng #412 "Slot cc30": 100%, Lưu; quay | ✅ Lượt trắng như trên; nguồn "Auto thua"; **đặt lại 0%** |

Lệnh "Tiệc Bàn Đào + GRAND" không bao giờ chọn bừa: bàn rút sẵn kết thúc đúng ở quả GRAND thứ ba, quả nào người chơi bấm cũng nhận tầng kế của bàn.

## Kiểm tiền (lead hoặc agent chạy)

- `reconcile` sạch: các phép kiểm Slot cc30 chạy chung cho mọi bản của họ.
- Số dư người thử = số trong `ledger.account` (loại 1) sau mỗi phiên.
- Vòng miễn phí: 7 lượt giữa **không có giao dịch**; giao dịch của lượt cuối trả tổng × hệ số.
- Một lần nổ: giao dịch của lần mở quả cuối trả trọn hũ; nhà cái chỉ bù hũ về mầm.
