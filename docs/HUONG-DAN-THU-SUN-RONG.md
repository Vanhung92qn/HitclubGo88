# Thử Sun Rồng như người chơi

Viết cho: chủ dự án. Làn `game/sunrong`, đủ 10 bước của `THIET-KE-SUN-RONG.md` §12: cược, quay, trả tiền, lịch sử; chỉnh cầu theo
màu và auto thua trên trang admin (bước 7); hũ nổ theo lệnh admin (bước 8); bàn ảo + bot chat + top ảo (bước 9); vá client cho lịch
sử ngắn (bước 10 — lead build và phát hành cùng đợt gộp).

## Trước khi thử

1. Lead gộp nhánh `game/sunrong` và deploy (làn này không tự gộp, không tự deploy).
2. Mở công tắc: `game-switch 501 open` (migration mang game vào ở trạng thái **đóng**).
3. Bản client đã phát hành có vá lịch sử ngắn (bước 10, `VA-CLIENT.md`: nhánh `sunrong/client`) thì vào ngay: soi cầu đầy dần theo
   từng ván. Chưa có vá thì **đợi khoảng 12 phút** sau khi mở công tắc (12 ván, ~60 s một ván) rồi mới vào game; vào sớm hơn: màn game
   lỗi một phần (bánh xe không về ô cũ, màn đôi mất chip) — tiền vẫn đúng. Lý do: hợp đồng §8.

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
| 10 | Mở Lịch sử cược, Xếp hạng, Người chơi, Chat, Lịch sử hũ | Lịch sử: mỗi ván một dòng, tiền ròng (thua có dấu trừ); Xếp hạng: "Tiền Thắng" trong ngày, có cả tên ảo (top ảo); Người chơi: mình trước, rồi khách với số tiền; Chat: dòng mình gõ hiện lại, khách nói chuyện; Lịch sử hũ: trống cho tới lần nổ đầu |
| 10b | Xem tổng cược mỗi trứng và số người khi chưa đặt gì | Tổng mỗi màu và số người đã có (khách ảo); khách gọi màu mình cược trong chat; chỉ sau kết quả mới có câu "ăn rồi / toang"; tiền mình không đổi |
| 11 | Về sảnh, mở hồ sơ → lịch sử chơi | Có dòng `#SR… - Đặt Đỏ(10,000), … Kết quả : Đỏ, Thắng …` |
| 12 | Tắt công tắc (`game-switch 501 close`) giữa ván | Ván đang chạy chạy hết; sau kết quả hiện "Sun Rồng đang bảo trì, vui lòng quay lại sau"; không mở ván mới |

Thấy sai ở bước nào: gửi **số phiên** (`#…`) và ảnh màn hình — làn tra ván đó trong DB theo số phiên.

## Thử trang admin: chỉnh cầu, auto thua, nổ hũ

Mở hai cửa sổ: game (như trên) và trang admin → **Chỉnh cầu → Sun Rồng** (cần Super Admin; chỉ chạy khi đăng ký đóng).

| # | Làm gì | Phải thấy |
|---|---|---|
| 13 | Trong lúc phiên đang cược, bấm một màu ở "Tiền thật mỗi màu" (vd. Tím) | Báo "Đã đặt màu Tím cho ván #…"; ở game bánh xe dừng ô Tím; tiền trả theo Tím (1:12); "Nhật ký cần gạt" có dòng "Chỉnh cầu: … thành Tím, Đã áp" |
| 14 | Bấm màu khi đồng hồ game còn dưới 1 giây | Bị từ chối ("còn dưới 1 giây"); ván đó chạy ngẫu nhiên |
| 15 | Đặt Auto thua 100 %, cược một màu | Bánh xe dừng ở màu khác màu mình cược (màu nhà cái giữ nhiều nhất); nhật ký có dòng "Auto thua"; đặt lại 0 % sau khi thử |
| 16 | Cược Đỏ 10K, rồi ở thẻ "Hũ" bấm **Đỏ** | Báo "Đã hẹn nổ hũ màu Đỏ ở ván #…"; hết giờ: bánh xe dừng ô Đỏ, 3 viên Đỏ, hoạt cảnh nổ hũ; số dư = trước − 10K + 180K + cả hũ (mình là người duy nhất cược Đỏ); số hũ về 50.000.000; thẻ "Hũ" ghi "Đã nổ … người thật 1" |
| 17 | Bấm nổ hũ một màu **không ai cược** | Ván chạy bình thường; thẻ "Hũ" ghi "Đã huỷ · … không có ai cược cửa nổ" |
| 18 | Đặt màu (bước 13) rồi bấm nổ hũ cùng ván | Nổ hũ bị từ chối ("đã đặt màu"); hẹn nổ trước rồi mới đặt màu thì lúc đóng lệnh nổ bị huỷ, bánh xe theo màu đã đặt |
| 19 | Mở Lịch sử hũ trong game sau bước 16 | Một dòng: số phiên, số hũ, 3 viên Đỏ, tên mình với tiền cược Đỏ và tiền hũ |

## Kiểm tiền (lead hoặc agent chạy, chủ dự án không cần)

- `reconcile` sạch: 8 phép kiểm của Sun Rồng (ký quỹ ván xong = 0, tiền về đúng màu đã lưu × tỷ lệ, không cược nào sau giờ đóng, mỗi
  ví cược màu nổ có đúng một suất …) và 2 phép chung của hũ (suất người thật trả đúng, không suất nào treo quá 10 phút).
- Log gamehost không có dòng `Error` của `Sun Rong`.
- Số dư người thử = số trong `ledger.account` (loại 1) sau mỗi ván.
