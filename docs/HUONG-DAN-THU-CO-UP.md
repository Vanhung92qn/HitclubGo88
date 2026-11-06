# Thử Cờ Úp như người chơi

Viết cho: chủ dự án. Làn `game/coup`, Cờ Úp (gid 402, cc30 `"7993"`) đủ lõi A–B của `THIET-KE-CO-UP.md` §14: luật cờ tướng úp, bàn và sảnh,
ký quỹ + quyết toán, đồng hồ, cầu hoà / xin thua, chơi lại, bàn riêng, lịch sử + xem lại, đối soát, nén P7b. Bot (C) và trang admin (D) chưa có.
Bước B5 đã chạy client thật hai người trên Chrome cục bộ (`e2e/coup-flow.mjs`): các dòng đánh ✅ dưới đây agent đã thấy chạy đúng; chủ dự án
thử lại trên production.

## Trước khi thử

1. Lead gộp nhánh `game/coup` và deploy (làn này không tự gộp, không tự deploy).
2. Mở công tắc: `game-switch 402 open` (migration V330 mang game vào ở trạng thái **đóng**).
3. Không cần vá client: bundle `cc30-co-up-7993` đã có trong bản client đang phát hành, biểu tượng Cờ Úp đã có ở sảnh.
4. Cần **hai tài khoản** (hai trình duyệt, hoặc một cửa sổ ẩn danh): Cờ Úp là game hai người; chưa có bot.
5. 🔴 Cho lead: khi 402 đã mở mà không ai chơi, **probe triển khai báo BAD cho 402** (game có lease thì phải có ván mới trong 30 s; Cờ Úp chỉ
   có ván khi hai người ngồi). Cần quyết ở tầng chung trước lần deploy sau khi mở (xem `NHAT-KY.md`, mục B4).

## Luật để đối chiếu

- Quân úp (mặt trơn) đi theo **quân gốc của ô** nó đứng lúc đầu; đi xong thì lật ra quân thật (xếp ngẫu nhiên lúc mở ván). Sĩ úp chỉ đi trong
  cung; Sĩ, Tượng đã lật đi khắp bàn. Chiếu bí hay ép bí (hết nước) đều thua. Chiếu nháy lần 3, dọa bắt quá 6 lượt ⇒ nước bị từ chối.
  60 nước không ăn quân ⇒ hoà. Cầu hoà: mỗi người một lần, khi đã mất ít nhất 5 quân.
- Tiền: mỗi người bị giữ **10 lần tiền bàn** lúc mở ván. Thắng ăn tiền bàn + tiền ăn quân (≤ 4 lần) + tiền chiếu (≤ 5 lần), tối đa 10 lần;
  xin thua / hết giờ / bỏ đấu ⇒ mất đủ 10 lần; hoà ⇒ chỉ tiền ăn quân. Phế 2 % phần được. Luật bảo vệ người thắng như ảnh luật.
- Đồng hồ: bàn 5 phút (30 s một nước, quá 30 s thì quỹ giờ chạy ×2) hoặc 10 phút (60 s, ×3).

## Thử

| # | Làm gì | Phải thấy |
|---|---|---|
| 1 | Hai tài khoản bấm biểu tượng Cờ Úp ở sảnh | ✅ Vào game; sảnh 20 nhóm (10 mức × 5' / 10'), mỗi nhóm số người đang chơi |
| 2 | Cả hai bấm cùng một nhóm (vd. 1K · 5') | ✅ Ngồi cùng bàn; pha xác nhận tự qua (client tự gửi); bàn đếm 3 s rồi vào ván; người Đỏ đi trước; ví mỗi người bớt 10 lần tiền bàn |
| 3 | Đỏ bấm một quân úp, chấm gợi ý hiện; bấm chấm | ✅ Quân đi và **lật ra quân thật** ở cả hai màn; bàn khoá với Đỏ, mở với Đen |
| 4 | Nhìn bàn của mình suốt ván | ✅ Mọi quân chưa đi vẫn là mặt trơn (agent quét mọi bàn hai trình duyệt nhận được) |
| 5 | Ăn một quân úp của đối thủ | Người ăn thấy loại thật của quân bị ăn ở khay; **người bị ăn thấy mặt trơn** tới hết ván |
| 6 | Chiếu tướng | Chữ "Chiếu"; tiền chiếu cộng ở màn kết quả |
| 7 | Bấm "Xin thua" rồi xác nhận | ✅ Ván kết thúc "Xin thua"; người thắng +10 lần tiền bàn trừ phế 2 %, người thua −10 lần (ví khớp từng xu) |
| 8 | Màn kết quả | Tiền bàn, tiền ăn quân, tiền chiếu, phế; chi tiết quân ăn của mỗi bên; thế chiếu (PT, XPM…) khi thắng bằng chiếu bí |
| 9 | Hai bên bấm "Đồng ý" tái đấu | Ván mới, **người thua đi trước**; một người từ chối ⇒ người kia về sảnh |
| 10 | Để hết giờ một nước (không đi) | Quỹ giờ chạy nhanh ×2 sau 30 s; hết quỹ ⇒ thua "Hết giờ" mất 10 lần |
| 11 | Khi đã mất ≥ 5 quân, "Cầu hoà"; bên kia đồng ý / từ chối | Đồng ý ⇒ hoà, chỉ tiền ăn quân đổi chủ; từ chối ⇒ chơi tiếp, không cầu được lần nữa |
| 12 | Đi một nước chiếu lặp lại lần 3 | Toast "NƯỚC ĐI KHÔNG HỢP LỆ!", quân về chỗ cũ |
| 13 | "Tạo bàn" (bàn riêng) ⇒ đưa mã 4 số cho tài khoản kia nhập | Vào đúng bàn; chủ bàn bấm sẵn sàng / bắt đầu như client hiện |
| 14 | Tắt Wi-Fi 5–10 s giữa ván rồi bật lại | Client tự nối lại, bàn đúng thế cờ, đồng hồ đúng; không mất lượt |
| 15 | Menu → Lịch sử: mở một ván, bấm "Xem lại" | Danh sách 5 dòng một trang; chi tiết đúng tiền; xem lại chạy đủ nước, **quân chưa từng đi không bao giờ hiện loại** |
| 16 | Về sảnh, hồ sơ → lịch sử chơi | Dịch vụ "Cờ Úp", dòng `#CU…` với tiền và lý do (Chiếu bí, Xin thua…) |
| 17 | Tắt công tắc (`game-switch 402 close`) giữa ván | Ván đang chơi chơi nốt và quyết toán; không mở ván mới |

Thấy sai ở bước nào: gửi **số ván** (`#…` ở lịch sử) và ảnh màn hình — làn tra ván đó trong DB.

## Kiểm tiền (lead hoặc agent chạy, chủ dự án không cần)

- `reconcile` sạch: 7 phép kiểm Cờ Úp (ký quỹ ván đã kết = 0, ván sống = 20 lần tiền bàn, mỗi người được trả đúng phần của mình, nhà cái
  nhận đúng phế, giao dịch của ván chỉ chạm tài khoản của ván, ván không treo quá hai quỹ giờ, ván 2 ngày gần nhất đánh lại từ nước đi ra
  đúng kết quả đã ghi).
- Số dư người thử = số trong `ledger.account` (loại 1) sau mỗi ván.
