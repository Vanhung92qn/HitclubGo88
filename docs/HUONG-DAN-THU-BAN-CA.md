# Thử Bắn Cá (phòng 1) như người chơi

Viết cho: chủ dự án. Làn `game/banca`, lõi phòng 1 xong (bước A–F của `THIET-KE-BAN-CA.md` §15): vào phòng, bắn, bắt cá, tiền ký quỹ
của phiên, hoàn đạn, giữ ghế khi mất mạng, mời ra khi không bắn, rời phòng, lịch sử chơi, đối soát và nén. **Chưa có:** cá đặc biệt
(Mực Laser, Cá Bom, Vua Cá — đợt G), phòng 3 và 4 + hũ (đợt H), trang admin (đợt I), người bắn ảo (đợt J).

## Trước khi thử

1. Lead gộp nhánh `game/banca` và deploy (làn này không tự gộp, không tự deploy).
2. Không cần vá client: khoá `IPMaster88` mà Bắn Cá đọc nằm trong `/cc30/config.json` do server trả.
3. Mở công tắc: `game-switch 400 open` (migration mang game vào ở trạng thái **đóng**).
4. Đăng nhập lại sảnh ngay trước khi thử. Token sảnh sống 15 phút và client chỉ làm mới khi một lệnh HTTP hỏng: vào Bắn Cá bằng token
   đã hết hạn thì bị đá về sảnh chính ngay (rủi ro đã biết, đề xuất vá client ở `THIET-KE-BAN-CA.md` §18).

## Luật để đối chiếu

- **Vào phòng mang theo toàn bộ ví chính** (ký quỹ của phiên). Số dư trong phòng là số ký quỹ; **rời phòng thì trả hết về ví chính**.
- Mức đạn phòng 1: 100 · 200 · 500 · 1K · 2K · 5K · 10K · 20K · 50K · 100K. Vào phòng cần ví ≥ 100.
- Mỗi phát trừ đúng mức đạn. Bắt được cá ⇒ nhận **mức đạn × hệ số cá** (theo bảng hệ số trong game, `Info_HSC`).
- RTP 96 %: chơi lâu, mỗi 100 đặt về trung bình khoảng 96. Từng phát thì may rủi.
- Một con cá chỉ trả **một lần**: hai người cùng bắn trúng, người ghi trước được.
- Cá đặc biệt (Mực Laser, Cá Bom, Vua Cá) và boss chưa bắt được ở bản này: bắn trúng chúng tính là trượt.
- Ví trong phòng cạn ⇒ phát bị từ chối, server tự kéo thêm tiền mới vào ví chính (nếu có); không có gì ⇒ popup "Số dư trong ví không
  đủ, vui lòng nạp thêm."; bấm OK là rời phòng.
- Ẩn ứng dụng (đổi tab) rồi mở lại ⇒ client bỏ các đạn đang bay ⇒ **server hoàn tiền** những đạn đó.
- Mất mạng ⇒ ghế giữ 60 s. **5 phút không bắn** ⇒ mời ra, tiền về ví chính.

## Thử

| # | Làm gì | Phải thấy |
|---|---|---|
| 1 | Bấm biểu tượng Bắn Cá ở sảnh | Sảnh cá mở; số dư ví chính hiện đúng |
| 2 | Bấm phòng 3 hoặc 4 | "Không tìm thấy loại phòng (Lỗi: 103)"; vẫn ở sảnh cá |
| 3 | Bấm phòng 1 | Vào bàn: cá bơi kín màn, ghế mình có tên và số dư = **toàn bộ ví chính**; ví chính (ở sảnh chính) về 0 tới khi rời |
| 4 | Bắn vài phát mức 100 vào khoảng trống | Mỗi phát số dư giảm 100 (sau ~0,3 s server xác nhận) |
| 5 | Bắn vào cá nhỏ (×2, ×3…) tới khi bắt được | Cá chết, hiện "+tiền" = mức đạn × hệ số con đó; số dư cập nhật ngay sau đó |
| 6 | Đổi mức đạn (vd. 1K), bắn tiếp | Trừ đúng mức mới; bắt được thì trả theo mức của **chính viên đạn đó** |
| 7 | Mở cửa sổ thứ hai bằng tài khoản khác (admingame2…), vào phòng 1 | Cùng bàn nếu còn ghế: hai bên thấy nhau, thấy đạn của nhau, thấy cá người kia bắt chết biến mất |
| 8 | Bắn liên tục (giữ chuột / tự bắn) rồi đổi tab ngay, chờ vài giây, quay lại | Bàn vẽ lại đúng chỗ cá đang bơi; số dư = trước lúc ẩn trừ các phát đã trúng/trượt — đạn đang bay lúc ẩn được hoàn |
| 9 | Ngắt mạng (DevTools → Offline) dưới 60 s rồi bật lại | Vào lại đúng ghế, đúng số dư |
| 10 | Ngồi yên không bắn 5 phút | Popup mời ra do không thao tác, về sảnh sau vài giây; ví chính nhận lại đủ số dư trong phòng |
| 11 | Bắn tới khi số dư dưới 100 (có thể chọn mức cao cho nhanh) | Popup "Số dư trong ví không đủ, vui lòng nạp thêm."; OK ⇒ rời phòng, ví chính nhận phần còn lại |
| 12 | Vào phòng, bắn ít phát, bấm nút Thoát | Về sảnh cá; ví chính = số dư trong phòng lúc thoát |
| 13 | Về sảnh chính, mở hồ sơ → lịch sử chơi | Dịch vụ "Bắn Cá", mỗi lần ngồi một dòng: `#CA… - Bắn N phát, Đặt X, Thắng Y` (hoặc `Thua Y`); N không tính đạn được hoàn; Y = ròng cả lần ngồi |
| 14 | Đóng tab khi đang ngồi, không mở lại | Sau khoảng 1 phút server tự đóng phiên; ví chính nhận lại đủ |

Thấy sai ở bước nào: gửi **giờ**, **tài khoản** và ảnh màn hình (cả số `#CA…` nếu đã có trong lịch sử) — làn tra phiên đó trong DB.

## Kiểm tiền sau khi thử (lead hoặc làn chạy)

- Lệnh worker `reconcile` phải sạch: sáu kiểm Bắn Cá (`BanCaEscrowHoldsWhatTheSessionSays`, `BanCaBatchMovedAsItSays`,
  `BanCaMainMovedAsTheSessionSays`, `BanCaSessionHasOnlyItsTransactions`, `BanCaBulletGoesOneWay`, `BanCaBatchesLeadToTheSession`)
  không báo gì.
- Thông báo "phiên mở 30 phút không lô nào" không phải vi phạm, nhưng nghĩa là không host nào đang phục vụ phiên đó — báo lại.
