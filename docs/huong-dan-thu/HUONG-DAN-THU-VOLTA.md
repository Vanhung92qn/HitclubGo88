# Thử Volta (Bóng Đá Ảo, gid 313) như người chơi

Ngày: 2026-11-18 · Trạng thái: 🟡 CHỜ GỘP — chủ dự án thử Volta (gid 313, bundle `volta_game`) trên prod sau khi lead gộp, deploy, phát hành
client và mở công tắc. Trận và kết quả là của nhà cung cấp (bóng đá ảo, mỗi trận một bàn thắng vàng); cược, tiền và ván là của ta, quyết toán qua
lớp tiền Live của lõi. Bàn ảo, chat của khách ảo và top ảo chỉ hiển thị. Thiết kế: `THIET-KE-VOLTA.md` Phần B; hợp đồng client:
`HOP-DONG-VOLTA.md`. Volta S (325) đã gỡ khỏi dòng này (gói 2G, V736).

## Trước khi thử

1. Lead gộp nhánh `game/volta` và deploy (làn không tự gộp, không tự deploy).
   - **Caddy:** đường `/volta/*` (REST và trang video của trang 313) về game host; hai socket `/ws/volta`, `/ws/sport` đã nằm dưới `/ws/*`.
   - **compose (worker):** `Live__Volta__Classic__Enabled=true` — feed trận của 313 (chạy dưới `Live:Enabled`, dùng chung seed đăng nhập của
     Sunwin; mở thêm một socket Volta không đá socket của dashboard).
   - **compose (game host):** `Volta__Classic__Bots__Enabled=true` — bàn ảo, chat khách ảo, top ảo. Các núm còn lại (số khách, nhịp chat, top)
     ở trang admin **Hệ thống › Bot & bàn ảo**, dòng "Volta".
   - Khi V458 áp lần đầu, tên khách ảo / người đua ở các trang C5 (320–329, 435) **dời một lượt** (khoảng 20 phút): 313 đứng trước chúng trong
     kho tên. Chỉ là hiển thị.
   - Bản cài đặt của V458 có hiệu lực 90 giây sau khi migrator chạy. Khách đứng và chat khách ảo có từ đó; **top ảo (người đua) chỉ có từ ngày
     nghiệp vụ kế tiếp** (00:00 giờ Việt Nam): người đua của một ngày lấy theo bản cài đặt đang có hiệu lực lúc ngày bắt đầu. Hôm deploy, bảng
     xếp hạng chỉ có người thật.
2. Lead phát hành bản client có **vá #54** (`VA-CLIENT.md`, nhánh client `volta/client`). Không có #54 thì trang không lấy được cấu hình
   ("Nhận cấu hình thất bại! (401)") và **không vào được**.
3. Feed đang chạy: trận 313 có trong `game.volta_match` và ván Dealer trong `game.live_round` (trận mới khoảng 86 giây một lần).
4. Mở công tắc: `game-switch 313 open`.

## Luật để đối chiếu

- Mỗi trận chỉ có **hai cửa: Đội nhà, Đội khách**. Trận ảo luôn kết thúc **1-0 hoặc 0-1** (bàn thắng vàng), không có hoà.
- Trả **×1,98, gồm vốn** (cược 50.000 thắng về 99.000, lãi 49.000), mọi trận như nhau — số của nhà cung cấp. Phế 0.
- Mức cược: tối thiểu 1.000, bội 1.000, tối đa 50.000.000 một cửa và một trận. Phỉnh của trang: 1K, 10K, 50K, 100K, 500K, 5M, 20M.
- **Không** được cược cả hai đội trong một trận: lần cược đội thứ hai báo "Đặt cược thất bại!".
- Ta khoá cược **3 giây trước giờ bắt đầu** của trận; nút cược của trang tắt **trước đó tối đa 1 giây** (trang chỉ xét đồng hồ mỗi giây một lần).

## Thử

| # | Làm gì | Phải thấy |
|---|---|---|
| 1 | Bấm biểu tượng Volta ở sảnh | Vào game, không bắt đăng nhập lại; tên và số dư của mình; trận hiện tại: hai đội, `#<số trận>`, 1.98 ở cả hai bên, đồng hồ đếm |
| 2 | Chọn phỉnh 50K, bấm Đội nhà | Hộp "đặt cược thành công": cược 50.000, thắng 99.000; nhãn dưới Đội nhà ghi 50,000; số dư giảm đúng 50.000 |
| 3 | Bấm thêm Đội nhà vài lần | Nhãn của mình cộng dồn đúng; số dư khớp |
| 4 | Ở trận khác, bấm Đội khách sau khi đã cược Đội nhà | "Đặt cược thất bại!"; số dư không đổi |
| 5 | Nhìn tổng tiền và số người mỗi đội | Có cả tiền của khách ảo (đặt dần trong lúc cược, phỉnh như người bấm); tiền của mình không đổi vì họ. Trận không có ván của ta (feed thấy trận khi đã quá giờ) không hiện khách |
| 6 | Chờ hết giờ | Nút cược tắt; "Đã hết thời gian đặt cược!" nếu bấm; trận chuyển sang phần xem |
| 7 | Xem video | Clip của trận phát trong khung TV từ lúc trận bắt đầu (trang player của nhà cung cấp trong khung, không tải về máy ta) |
| 8 | Chờ bàn thắng | Đội thắng sáng; thắng thì "+99,000" trên bảng; số dư cộng đúng; "Mã Kết Quả" của nhà cung cấp hiện khi feed thấy nó |
| 9 | Mở Xếp hạng | Người thắng **hôm nay** (giờ Việt Nam): mình với tiền thắng ròng, xen khoảng 20 tên khách ảo (từ ngày sau hôm deploy) |
| 10 | Mở Lịch sử cược | Vé của mình: `#<số trận>`, tiền cược, `+tiền về` hoặc `-tiền cược`, hai đội, giờ |
| 11 | Đang cược dở thì tải lại trang, vào lại Volta | Trận vẫn đúng; nhãn dưới đội mình cược vẫn ghi tiền đã cược |
| 12 | Gõ một câu trong chat | Câu hiện dưới tên mình, người khác cũng thấy; quá 50 ký tự bị từ chối; số dư dưới 20.000 thì "Số dư của bạn phải trên 20.000…" |
| 13 | Ngồi xem vài phút | Khách ảo nói như người: gọi đội vừa cược, đọc cầu thật (Nhà/Khách về liền từ 4 trận, vừa gãy, xen kẽ), phản ứng sau bàn thắng, câu vu vơ hợp giờ ("ai còn thức" chỉ khuya); không emoji (trang không vẽ được); không tip (trang không có tip) |
| 14 | Mở Lịch sử ở hồ sơ (sảnh) | Dòng "Volta", mã `#VT<số trận>`: đội đã chọn, tiền, kết quả trận, thắng/thua |
| 15 | Ở trong game hơn 15 phút rồi chơi tiếp | Vẫn cược được, không bị đẩy về sảnh (vá #54 làm mới token sảnh khi cần) |
| 16 | Tắt công tắc (`game-switch 313 close`) giữa trận | Ván đang chạy vẫn kết theo kết quả của nhà cung cấp; sau đó trang không nhận cược |

Thấy sai ở bước nào: gửi **số trận** (`#…`) và ảnh màn hình — làn tra ván đó trong DB theo số trận.

## Ván hoàn

- Nhà cung cấp không ra kết quả kịp (10 phút sau giờ khoá), ra kết quả trước giờ khoá của ta, hoặc kết quả không đọc được ⇒ lõi huỷ và hoàn cả
  ván. Trang không có thông báo riêng: không có "+tiền", số dư về đúng như trước khi cược.
- Người vận hành huỷ tay một ván kẹt: `live-void --round <id ván ta> --by <tên> --note <lý do>` (lệnh worker của lõi).
- Feed im quá 3 phút ⇒ trang báo bảo trì; feed chạy lại thì tự hết.

## Chưa có / khác bản gốc

- **Logo đội:** trang tải logo từ CDN của nhà cung cấp; chính sách bảo mật (CSP) của site chặn ⇒ ô logo hiện hình mặc định. Muốn có logo: lead nới
  `connect-src` cho CDN đó (chủ chọn).
- Video chỉ có khi trận đã bắt đầu (nhà cung cấp chỉ gửi link từ lúc đó); trận đầu tiên sau khi vào có thể chưa có video.

## Kiểm tiền (lead hoặc agent chạy, chủ dự án không cần)

- `reconcile` sạch, các phép kiểm `Livestream*` của lõi (ký quỹ ván đã kết = 0; ván chưa kết giữ đủ cược; mỗi người được trả đúng như kết quả
  nói; cược chỉ nhận lúc mở).
- Số dư người thử = số trong `ledger.account` (loại 1) sau mỗi trận.
- Khách ảo không bao giờ có dòng `game.live_bet`, `game.live_chat` hay bút toán nào.
- Kiểm trên máy viết code: `e2e/volta-local.mjs` (client thật, trận giả, DB riêng) — xem `NHAT-KY.md` "Volta 313, G3 + G4".
