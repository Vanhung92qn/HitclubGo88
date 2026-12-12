# Thử Volta S (Bóng Đá Ảo, gid 325) như người chơi

Ngày: 2026-11-18 · Trạng thái: 🟡 CHỜ GỘP — chủ dự án thử Volta S (gid 325, bundle `volta_balance`) trên prod sau khi lead gộp, deploy, phát
hành client và mở công tắc. Như Volta (313): trận và kết quả là của nhà cung cấp (mỗi trận một bàn thắng vàng); cược, tiền và ván là của ta,
quyết toán qua lớp tiền Live của lõi. Hũ "VOLTA" của trang là hũ của nhà cung cấp — **chỉ hiển thị, không ai được trả**. Bàn ảo, chat của khách
ảo và top ảo chỉ hiển thị. Thiết kế: `THIET-KE-VOLTA.md` Phần B (§B.3.7, §B.5.7); hợp đồng client: `HOP-DONG-VOLTA.md` §7–§9. Volta 313:
`HUONG-DAN-THU-VOLTA.md`.

## Trước khi thử

1. Lead gộp nhánh `game/volta` và deploy (làn không tự gộp, không tự deploy).
   - **Caddy:** đường `/volta-s/*` (REST và trang video của trang 325) về game host; hai socket `/ws/volta-s`, `/ws/volta-s-bet` và chat
     `/ws/sport` đã nằm dưới `/ws/*`.
   - **compose (worker):** `Live__Volta__Balance__Enabled=true` — feed trận của 325 (dưới `Live:Enabled`, như feed 313).
   - **compose (game host):** `Volta__Balance__Bots__Enabled=true` — bàn ảo, chat khách ảo, top ảo. Các núm còn lại ở trang admin **Hệ thống ›
     Bot & bàn ảo**, dòng "Volta S".
   - Khi V459 áp lần đầu, tên khách ảo / người đua ở các trang C5 (327–329, 435) **dời một lượt** (khoảng 20 phút): 325 đứng trước chúng trong
     kho tên. Chỉ là hiển thị.
   - Bản cài đặt của V459 có hiệu lực 90 giây sau khi migrator chạy; **top ảo chỉ có từ ngày nghiệp vụ kế tiếp** (00:00 giờ Việt Nam), như 313.
2. Lead phát hành bản client có **vá #55** (`VA-CLIENT.md`, nhánh client `volta/client`). Không có #55 thì trang không gọi được REST của ta
   (`apiDomain` rỗng) và **không vào được**.
3. Feed đang chạy: trận 325 có trong `game.volta_match` và ván Dealer trong `game.live_round` (trận kế hiện ra ~24 giây trước giờ bắt đầu).
4. Mở công tắc: `game-switch 325 open`.

## Luật để đối chiếu

- Mỗi trận **hai cửa: Đội nhà, Đội khách**; trận ảo luôn kết thúc **1-0 hoặc 0-1**, không hoà.
- Trả **×1,96, gồm vốn** (cược 50.000 thắng về 98.000, lãi 48.000) — số của nhà cung cấp. Trang không in tỷ lệ; tiền thắng trên bảng là của
  server. Phế 0.
- Mức cược: tối thiểu 1.000, bội 1.000, tối đa 50.000.000 một cửa và một trận. Phỉnh: 1K, 10K, 50K, 100K, 500K, 5M, 20M.
- **Không** được cược cả hai đội trong một trận: lần cược đội thứ hai hiện hộp "thất bại", số dư không đổi.
- Nút cược của trang **tắt 2–3 giây trước giờ khoá của ta** (ta khoá 3 giây trước giờ bắt đầu): "Đã hết thời gian đặt cược!". Sớm hơn 313 một
  chút vì trang 325 chỉ đếm theo giây chẵn của đồng hồ server (`THIET-KE-VOLTA.md` §B.5.7).

## Thử

| # | Làm gì | Phải thấy |
|---|---|---|
| 0 | Nhìn biểu tượng Volta S ở sảnh (tải lại trang sảnh) | Nhãn hũ ghi số hũ của nhà cung cấp — cùng số với hộp hũ trong game (sảnh chỉ đọc số này một lần lúc tải trang) |
| 1 | Bấm biểu tượng Volta S ở sảnh | Vào game, không bắt đăng nhập lại; tên và số dư của mình; trận hiện tại: hai đội, đồng hồ đếm; hũ "VOLTA" có số tiền và 5 ô chữ của nhà cung cấp |
| 2 | Chọn phỉnh 50K, bấm Đội nhà | Hộp "thành công"; nhãn tiền của mình dưới Đội nhà ghi 50,000; tổng và số người của Đội nhà tăng; số dư giảm đúng 50.000 |
| 3 | Bấm thêm Đội nhà vài lần | Nhãn của mình cộng dồn đúng; số dư khớp |
| 4 | Cùng trận đó, bấm Đội khách | Hộp "thất bại"; số dư không đổi |
| 5 | Nhìn tổng tiền và số người mỗi đội | Có cả tiền của khách ảo (đặt dần trong lúc cược); tiền của mình không đổi vì họ. Trận không có ván của ta không hiện khách |
| 6 | Chờ hết giờ | Nút cược tắt, "Đã hết thời gian đặt cược!"; trận sang phần xem |
| 7 | Xem video | Clip của trận phát trong khung TV từ lúc trận bắt đầu (trang player của nhà cung cấp trong khung, không tải về máy ta) |
| 8 | Chờ bàn thắng | Đội thắng sáng; thắng thì "+98,000" trên bảng; số dư cộng đúng |
| 9 | Mở Xếp hạng | Người thắng **hôm nay** (giờ Việt Nam): mình với tiền thắng ròng, xen khoảng 20 tên khách ảo (từ ngày sau hôm deploy) |
| 10 | Mở Lịch sử cược | Vé của mình: số trận, tiền cược, tiền về, "Thắng"/"Thua"/"Đã hoàn tiền", hai đội, giờ |
| 11 | Đang cược dở thì tải lại trang, vào lại Volta S | Trận vẫn đúng; nhãn dưới đội mình cược vẫn ghi tiền đã cược (vá #55 K5) |
| 12 | Gõ một câu trong chat | Câu hiện dưới tên mình; số dư dưới 20.000 thì "Số dư của bạn phải trên 20.000…" |
| 13 | Ngồi xem vài phút | Khách ảo nói như người (gọi đội vừa cược, đọc cầu thật, phản ứng sau bàn thắng, câu hợp giờ); không tip, không emoji |
| 14 | Hũ nổ ở nhà cung cấp (5 ô ra chữ VOLTA) | Hoạt cảnh hũ chạy; **không ai được cộng tiền** (hũ 325 chỉ hiển thị); lịch sử hũ rỗng |
| 15 | Mở Lịch sử ở hồ sơ (sảnh) | Dòng "Volta S", mã `#VS<số trận>`: đội đã chọn, tiền, kết quả, thắng/thua |
| 16 | Ở trong game hơn 15 phút rồi chơi tiếp | Vẫn cược được, không bị đẩy về sảnh (vá #55 làm mới token sảnh khi cần) |
| 17 | Tắt công tắc (`game-switch 325 close`) giữa trận | Ván đang chạy vẫn kết theo kết quả của nhà cung cấp; sau đó trang không nhận cược |

Thấy sai ở bước nào: gửi **số trận** và ảnh màn hình — làn tra ván đó trong DB theo số trận.

## Ván hoàn

- Nhà cung cấp không ra kết quả kịp (10 phút sau giờ khoá), ra kết quả trước giờ khoá của ta, hoặc kết quả không đọc được ⇒ lõi huỷ và hoàn cả
  ván. Trang hiện trận "đã kết" không đội thắng; số dư về đúng như trước khi cược; lịch sử cược ghi "Đã hoàn tiền".
- Người vận hành huỷ tay một ván kẹt: `live-void --round <id ván ta> --by <tên> --note <lý do>` (lệnh worker của lõi).
- Feed im quá 3 phút ⇒ trang báo bảo trì; feed chạy lại thì tự hết.

## Chưa có / khác bản gốc

- **Logo đội:** như 313 — trang tải logo từ CDN của nhà cung cấp, CSP của site chặn ⇒ hình mặc định. Muốn có logo: lead nới `connect-src` (chủ chọn).
- **Hũ:** chỉ hiển thị số và chữ của nhà cung cấp (trong game và ở icon sảnh); lịch sử hũ và danh sách người trúng rỗng (Q-V7).
- Cửa sổ cược trên trang ngắn hơn cửa sổ của ta 2–3 giây (xem Luật).

## Kiểm tiền (lead hoặc agent chạy, chủ dự án không cần)

- `reconcile` sạch, các phép kiểm `Livestream*` của lõi; luật 325 không phải luật hũ ⇒ không có lần nổ nào được trả.
- Số dư người thử = số trong `ledger.account` (loại 1) sau mỗi trận.
- Khách ảo không bao giờ có dòng `game.live_bet`, `game.live_chat` hay bút toán nào.
- Kiểm trên máy viết code: `E2E_GAME=325 node e2e/volta-local.mjs` + `e2e/volta-s-flow.mjs` (client thật, trận giả, DB riêng) — xem `NHAT-KY.md`
  "Volta S 325, G3 + G4".
