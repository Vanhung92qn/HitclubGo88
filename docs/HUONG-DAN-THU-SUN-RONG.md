# Thử Sun Rồng như người chơi

Viết cho: chủ dự án. Làn `game/sunrong`, bản lõi (bước 1–6 của `THIET-KE-SUN-RONG.md` §12): cược, quay, trả tiền, lịch sử.
**Chưa có** (các bước sau): chỉnh cầu và auto thua trên trang admin (bước 7), hũ nổ thật (bước 8), bàn ảo + bot chat + top ảo
(bước 9), vá client cho lịch sử ngắn (bước 10).

## Trước khi thử

1. Lead gộp nhánh `game/sunrong` và deploy (làn này không tự gộp, không tự deploy).
2. Mở công tắc: `game-switch 501 open` (migration mang game vào ở trạng thái **đóng**).
3. Client chưa có vá lịch sử ngắn (bước 10) thì **đợi khoảng 12 phút** sau khi mở công tắc (12 ván, ~60 s một ván) rồi mới vào
   game. Vào sớm hơn: màn game lỗi một phần (bánh xe không về ô cũ, màn đôi mất chip) — tiền vẫn đúng. Lý do: hợp đồng §8.

## Thử

| # | Làm gì | Phải thấy |
|---|---|---|
| 1 | Bấm biểu tượng Sun Rồng ở sảnh | Vào phòng; số phiên `#…`; đồng hồ đếm 25 s; dưới 7 trứng là tỷ lệ 1:36 · 1:36 · 1:18 · 1:12 · 1:9 · 1:4 · 1:2 |
| 2 | Chọn chip, bấm một trứng (vd. Đỏ 10K) | Số trên trứng = tổng mình đã đặt màu đó; số dư giảm đúng 10K |
| 3 | Đặt thêm vài màu, vài lần | Mỗi trứng cộng dồn đúng; số dư khớp |
| 4 | Chờ hết giờ | "Chờ kết quả", bánh xe quay ~25–27 s rồi dừng; kim nằm trong một ô; 3 viên slot dừng (ván thường không bao giờ 3 viên giống nhau) |
| 5 | Xem kết quả | Trứng thắng hiện "+tiền" = cược màu đó × tỷ lệ (**gồm vốn**: Đỏ 10K thắng nhận về 180K); số dư cập nhật ngay; màu thua mất cược |
| 6 | Ván sau bấm "Đặt lại", rồi "X2" | Đặt lại đúng các màu ván trước (×1 / ×2), một lần cho cả lô |
| 7 | Bấm cược khi đồng hồ đã về 0 | "Ngưng đặt cược"; số dư không đổi |
| 8 | Đặt chip lớn hơn số dư | "Không đủ tiền để cược!"; số dư không đổi |
| 9 | Ẩn tab trình duyệt giữa lúc quay, mở lại | Bánh xe quay nốt và dừng đúng ô của ván đó |
| 10 | Mở Lịch sử cược, Xếp hạng, Người chơi, Chat, Lịch sử hũ | Lịch sử: mỗi ván một dòng, tiền ròng (thua có dấu trừ); Xếp hạng: "Tiền Thắng" trong ngày; Người chơi: chính mình; Chat: dòng mình gõ hiện lại; Lịch sử hũ: trống (hũ là bước 8) |
| 11 | Về sảnh, mở hồ sơ → lịch sử chơi | Có dòng `#SR… - Đặt Đỏ(10,000), … Kết quả : Đỏ, Thắng …` |
| 12 | Tắt công tắc (`game-switch 501 close`) giữa ván | Ván đang chạy chạy hết; sau kết quả hiện "Sun Rồng đang bảo trì, vui lòng quay lại sau"; không mở ván mới |

Thấy sai ở bước nào: gửi **số phiên** (`#…`) và ảnh màn hình — làn tra ván đó trong DB theo số phiên.

## Kiểm tiền (lead hoặc agent chạy, chủ dự án không cần)

- `reconcile` sạch: 7 phép kiểm của Sun Rồng (ký quỹ ván xong = 0, tiền về đúng màu đã lưu × tỷ lệ, không cược nào sau giờ đóng …).
- Log gamehost không có dòng `Error` của `Sun Rong`.
- Số dư người thử = số trong `ledger.account` (loại 1) sau mỗi ván.
