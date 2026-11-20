# Thử Lộc Mã Như Ý như người chơi

Viết cho: chủ dự án. Làn `game/locmanhuy`, Lộc Mã Như Ý (gid 333; prompt gọi "Lộc Mãn Huy"), đủ bước B–I của `THIET-KE-LOC-MA-NHU-Y.md` §4:
- 5 cuộn × 3 hàng, 20 dòng, hai ô Bonus trên cột 1 và cột 5;
- **Wild Mã** (Đồng Mã, Ngọc Mã có hệ số) phủ cả cột, đi sang trái mỗi lượt và **ở lại bàn của mức cược sang lượt sau**;
- Trống, Pháo hoa (Phần Thưởng Nóng), Mã rời bàn thả ký hiệu trả cao;
- vòng miễn phí, thanh 8 điểm "Mã Đáo Thành Công" ⇒ GRAND (một hũ mỗi mức, 10 mức);
- chơi thử, lịch sử, trang admin (lệnh lượt kế + auto thua).

Bước J chạy client thật trên Chrome cục bộ (`e2e/locmanhuy-local.mjs` + `e2e/locmanhuy-flow.mjs`, bản có vá #59): **81/81**, đối soát sạch, 0 lỗi trang —
bàn mang sang đọc lúc vào game, Trống, Mã rời bàn thả ký hiệu, Mã Đáo Thành Công có mạng chết giữa vòng, vào lại giữa vòng.
Dòng đánh ✅ là agent đã thấy chạy đúng (bài test server hoặc client thật); chủ dự án thử lại trên production.

## Trước khi thử

1. Lead gộp nhánh `game/locmanhuy` và deploy. Làn này không tự gộp, không tự deploy.
2. Mở công tắc: `game-switch 333 open`. Migration V420 đưa game vào ở trạng thái **đóng**.
3. **Vá client #59** (nhánh client `locmanhuy/client`, đánh dấu "CHỜ GÓI"): dựng lại effect "JPG + mặt nạ" của 3 material (cảnh nổ hũ bản EN, popup
   thắng lớn, `JPG_Atlas`). Lead phát hành cùng đợt client kế tiếp.

## Luật để đối chiếu

- **Cược:** 10 mức tổng cược 1K · 2K · 5K · 10K · 20K · 50K · 100K · 200K · 500K · 1M. Cược một dòng = tổng / 20.
- **Bảng trả** (lần cược dòng, 3 / 4 / 5 ô): túi vàng 25/50/100 · cây tiền 20/40/80 · ngọc bội 15/30/60 · cuộn thư 10/20/40 · nén bạc 8/15/30 ·
  cóc 5/10/20 · A, K, Q 2/5/10 · 5 Wild 150. Mỗi dòng trả tổ hợp cao nhất.
- **Wild Mã:** ô Bonus trên cột 5 ra Đồng Mã (×1) hoặc Ngọc Mã (×2) ⇒ phủ cột 5. Mỗi lượt Mã đi sang trái 1 cột, Ngọc Mã +1 hệ số mỗi cột (ở cột c,
  đếm từ 1: hệ số 7 − c). Mã ở cột 1 thì lượt kế rời bàn và **thả 1–5 ký hiệu trả cao cùng loại**. Dòng đi qua nhiều Ngọc Mã: **nhân** các hệ số.
- **Trống** (ô Bonus trên cột 1): lượt kế mọi Mã đi **2 cột**, Ngọc Mã +2. **Pháo hoa:** trả ngay **tổng cược × hệ số** cho mỗi Mã trên bàn (Đồng
  ×1), rồi lượt kế mọi Mã **đứng yên**. Cột 5 đang có Mã đứng thì ô Bonus không ra Mã mới.
- **Bàn mang sang:** mỗi mức cược có bàn riêng; đổi mức thì thấy bàn của mức đó, quay lại mức cũ thấy Mã cũ ở đúng chỗ.
- **Vòng miễn phí:** 2 Scatter "Cổng trời" (cả hai ô Bonus) ⇒ **8 lượt**, bàn riêng không có Mã; lượt đầu luôn có Mã. Ngọc Mã rời bàn +2 lượt, Đồng
  Mã +1, mỗi Scatter +1. Bàn của mức đứng yên trong vòng, trở lại y nguyên sau vòng.
- **Hũ GRAND:** mỗi Mã rời bàn trong vòng miễn phí +1 điểm; **8 điểm** ⇒ "Mã Đáo Thành Công", lượt đó chỉ trả hũ, vòng kết thúc ngay. Mầm 500 lần tổng
  cược (mức 1K: 500.000; mức 1M: 500.000.000); mỗi lượt trả tiền góp 1%.
- **Tỷ lệ** (20 triệu lượt liên tục, bàn mang sang): RTP **93,45% ± 0,35%** gồm hũ — dòng lượt thường 58,57% · Phần Thưởng Nóng 3,64% · vòng miễn phí
  29,31% (1 trong ~156 lượt) · GRAND 1,94% (1 trong ~341 vòng). Muốn thấy nhanh thì dùng lệnh admin.

## Thử

| # | Làm gì | Phải thấy |
|---|---|---|
| 1 | Bấm biểu tượng Lộc Mã Như Ý ở sảnh | ✅ Vào game; 10 mức cược, mức cuối 1M; hũ của mức đúng mầm (lần đầu); lần đầu có cảnh chào |
| 2 | Quay vài lượt | ✅ Số dư trừ đúng tổng cược; dòng thắng nháy, tiền cộng đúng (kể cả hệ số Ngọc Mã) |
| 3 | Khi có Mã trên bàn: quay tiếp | ✅ Mã đi sang trái 1 cột (Trống: 2 cột; Pháo hoa: đứng yên); Ngọc Mã tăng hệ số; Mã rời cột 1 thả ký hiệu |
| 4 | Có Mã ở mức 1K, đổi sang mức khác, quay, rồi đổi về 1K | ✅ Mức 1K vẫn còn Mã đúng chỗ (bàn mỗi mức riêng) |
| 5 | Thoát game rồi vào lại | ✅ Bàn mỗi mức hiện lại như lúc rời (client thật đọc từ `#nmx`) |
| 6 | Pháo hoa khi có Mã trên bàn | ✅ Xu bay vào từng Mã, nhận tổng cược × hệ số mỗi Mã |
| 7 | Lệnh admin "Vòng miễn phí (2 Scatter)", quay | ✅ Hai Scatter ⇒ 8 lượt miễn phí, client tự quay; Mã rời bàn cộng lượt và điểm thanh |
| 8 | Lệnh admin "Mã Đáo Thành Công", quay | ✅ Mỗi lượt miễn phí có Đồng Mã + Trống; tới lượt ~11 thanh đủ 8/8 ⇒ cảnh nổ hũ, hũ về mầm, vòng kết thúc |
| 9 | Về sảnh giữa vòng miễn phí, mở lại | ✅ Vòng dở chạy tiếp trên bàn miễn phí, thanh điểm đúng; tiền đúng |
| 10 | Tắt Wi-Fi 5–10 s giữa vòng miễn phí rồi bật lại | ✅ Client tự nối lại, chơi tiếp; không lượt nào chơi hai lần |
| 11 | Thắng lớn | Chữ BIG từ 20 lần tổng cược, MEGA từ 50, SUPER từ 80 |
| 12 | Lịch sử cược → "Chi tiết" | ✅ Tổng kết; tab Normal, "Free n"; lưới, hai ô Bonus, hệ số Mã, Phần Thưởng Nóng, thanh điểm đúng lúc đó |
| 13 | Lịch sử hũ | ✅ Lần nổ GRAND, tên mình, tiền cược, tiền hũ |
| 14 | Chơi thử | Bài dạy client tự chạy (16 khung); ✅ sau đó server trả lời (`ngt`, `fgt`), Mã đi bộ trong chơi thử, số dư thật không đổi |
| 15 | Về sảnh, hồ sơ → lịch sử chơi | ✅ Dịch vụ "Lộc Mã Như Ý", dòng `#LM…` với cược, thắng, "Vòng miễn phí", "Mã Đáo Thành Công - nổ hũ GRAND" |
| 16 | Trang admin Mini Slot → khối Slot cc30 → Lộc Mã Như Ý; trang Auto thua | ✅ 10 GRAND, ba lệnh; auto thua: hai ô Bonus trống, lấy lưới trả ít nhất (Mã cũ vẫn có thể làm dòng thắng) |
| 17 | Tắt công tắc (`game-switch 333 close`) | ✅ Lượt quay trả tiền bị từ chối "bảo trì"; phiên đang dở vẫn chơi nốt khi vào lại |

Thấy sai ở bước nào: gửi **số phiên** (trong lịch sử cược) và ảnh màn hình. Làn tra phiên đó trong DB.
