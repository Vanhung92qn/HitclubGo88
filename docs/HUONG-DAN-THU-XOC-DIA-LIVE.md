# Hướng dẫn thử Xóc Đĩa Live (gid 306) như người chơi

Ngày: 2026-11-13 · Trạng thái: 🟢 HIỆN HÀNH — các bước chủ dự án thử Xóc Đĩa Live trên prod sau khi lead gộp, deploy và mở công tắc 306;
điều phải thấy ở mỗi bước, và những phần còn chờ lõi. Thiết kế: `THIET-KE-XOC-DIA-LIVE.md`; hợp đồng dây: `HOP-DONG-XOC-DIA-LIVE.md`.

## 0. Trước khi thử

- **Ván Dealer thật chỉ có khi luồng Sunwin vào DB**: hiện socket Sunwin do monitor giữ (`THIET-KE-LIVE.md` §4.7). Tới khi lead "lật Sunwin
  sang worker", bảng `game.live_round` không có ván 306 nào ⇒ trong game đếm ngược đứng ở 00 và không cược được. Đó là đúng, không phải lỗi.
- **Còn chờ lõi** (trong game sẽ thấy đúng như sau):
  - video Dealer: khung video trống (vé video — lõi C3a.2);
  - hũ: đồng hồ hũ hiện số Sunwin cho ván đang mở khi feed Sunwin đã vào DB; trước đó hiện 0, lịch sử hũ rỗng (không bịa số).
- Bàn ảo (khách ảo cược trên bàn, không tiền) và chat của khách ảo bật sẵn trong compose; cần lead deploy cùng các làn Live khác.

## 1. Các bước

| # | Làm | Phải thấy |
|---|---|---|
| 1 | Đăng nhập, mở **Xóc Đĩa Live** từ sảnh | Bàn hiện: 6 cửa (Chẵn, Lẻ, 4 Đỏ, 4 Trắng, 3 Đỏ, 3 Trắng), 13 phỉnh 1K → 500M, cầu bên trái, số dư đúng ví |
| 2 | Chờ phiên mới | Chữ "Bắt đầu phiên mới!", nhãn `#<số phiên Dealer>`, đếm ngược (khớp đồng hồ trên video khi có video, lệch < 1 s) |
| 3 | Chọn phỉnh 10K, bấm **Chẵn** | Nút Chẵn hiện 10,000 của mình; số dư giảm đúng 10.000 |
| 4 | Bấm **Lẻ** trong cùng ván | Được nhận (chủ chốt 03/12: được cược cả Chẵn lẫn Lẻ): nút Lẻ hiện 10,000; số dư giảm thêm 10.000. Lúc trả, chỉ bên thắng được trả |
| 5 | Phỉnh 1K, bấm **4 Đỏ** | Nút 4 Đỏ hiện 1,000; số dư giảm 1.000 |
| 6 | Xem tổng trên bàn | Tổng Chẵn, 4 Đỏ có cả tiền mình và tiền khách ảo; số người cược tăng dần trong ván — cỡ 250–300 lúc rạng sáng, 500–600 buổi tối (đông hơn Sunwin 306); phần lớn tiền ở Chẵn/Lẻ |
| 7 | Chờ đếm ngược xuống 3 | "Ngưng đặt cược"; bấm cửa nữa ⇒ "Ngưng đặt cược!" (client tự chặn, không gửi) |
| 8 | Chờ kết quả | Cửa thắng sáng; nếu thắng: "+<tiền về>" (gồm vốn) và số dư cộng đúng; cầu thêm một ô bên trái. Tỷ lệ: Chẵn/Lẻ ×1,98, 3 Đỏ/3 Trắng ×3,91, 4 Đỏ/4 Trắng ×15,4 |
| 9 | Ván sau: **Đặt lại** và **X2** | Cược lặp đúng các cửa ván trước (×1, ×2), nhận trọn hoặc từ chối trọn |
| 10 | Mở **Lịch sử cược** | Mỗi trang 4 ván: phiên, giờ, cược từng cửa, kết quả (vd. "Chẵn/4 Đỏ"), tiền ròng có dấu |
| 11 | Đang giữa ván, tải lại trang rồi vào lại | Bàn hiện đúng phiên, đếm ngược còn lại, cược của mình trên từng nút |
| 12 | Mở hồ sơ ⇒ lịch sử chơi | Dòng mã `LX…` của ván Xóc Đĩa Live với chữ cửa và kết quả |
| 13 | Bấm **Tip** ⇒ chọn quà 10K (hoặc nút "Tip Dealer 10k" ở sảnh) | "Bạn Đã Tip <tên Dealer> 10,000"; số dư giảm đúng 10.000 (tiền thật về nhà cái); trong khung chat: "<tên mình> đã tip <Dealer> 10,000" — người khác trong phòng cũng thấy |
| 14 | Tip khi ví dưới mức quà | "Số dư của bạn không đủ!"; không trừ tiền |
| 15 | Mở **xếp hạng Tip** | Mình ở hạng 1 với tổng tip trong ngày (tính theo giờ Việt Nam) |
| 16 | Gõ một dòng chat, gửi | Dòng hiện trong khung chat của mình và của người khác cùng phòng (hai trình duyệt); gõ `<color=red>x</color>` ⇒ hiện nguyên chữ với dấu ‹ › (không tô màu). Cả khi lúc vào game khung chat còn trống, dòng đầu tiên phải hiện ngay (vá client #36 — cần lead phát hành bản client có vá) |
| 17 | Chat khi ví dưới 20.000 | "Số dư của bạn phải trên 20.000 để có thể chat" (trang tự chặn) |
| 18 | Tải lại trang, mở game | Khung chat có các dòng gần nhất (dòng tip, dòng chat, câu của khách ảo) |
| 19 | Ngồi xem vài ván | Khách ảo thỉnh thoảng nói: gọi cửa vừa cược, "ăn rồi"/"toang" sau kết quả, câu vu vơ — không quá ~20 dòng / phút |
| 19b | Mở **xếp hạng** (bảng thắng, không phải bảng Tip) | 10 dòng thắng trong ngày: người thật thắng ròng (có cộng phần hũ) xen với tên đua ảo; người dẫn đầu cuối ngày cỡ 200–800 triệu; số tăng dần trong ngày, nhanh nhất buổi tối; mình có lãi ròng đủ lớn thì thấy mình đúng số thật |
| 20 | Nhìn đồng hồ hũ | Đúng số hũ Sunwin của ván đang mở (khớp đồng hồ trên video / trang Sunwin) |
| 21 | Khi Sunwin nổ hũ (máy slot 4 viên trùng mặt VÀ cửa của mặt đó thắng ván) mà mình có cược ở cửa nổ | Hoạt cảnh nổ hũ trên mọi trang; mình thấy popup "+<phần của mình>"; số dư cộng đúng phần đó (ngoài tiền thắng của cửa). Phần = số hũ × cược của mình ở cửa nổ / tổng cược ở cửa đó (người + khách ảo). Slot 4 mặt trùng mà cửa đó thua ⇒ không nổ (như Sunwin) |
| 22 | Mở **lịch sử hũ** | MỌI lần Sunwin nổ (cả trước khi mở công tắc): số phiên, số hũ, 4 mặt slot, người được chia — ván có bàn ta: đúng người thật + khách đã chia; ván không có bàn ta: khách ảo của phiên đó |

Nếu một ván bị huỷ-hoàn (kết quả Dealer tới trước giờ khoá của ta, hoặc quá 10 phút không có kết quả): chữ "Phiên #N đã huỷ, hoàn tiền
cược", số dư về như trước ván; lịch sử ghi "(Đã Huỷ)".

## 2. Đã kiểm trên máy viết code (2026-11-13)

`e2e/xocdialive-local.mjs` (client thật, hệ cục bộ, ván Dealer giả `live-fake-round 306 --result 4`): 18/18 bước — bước 1–8 và 10 ở trên;
client ngưng nhận cược trước giờ khoá của server 0,908 s; tiền về +35.200 (10.000 × 1,98 + 1.000 × 15,4), số dư = sổ cái; không lỗi trang,
không yêu cầu ra ngoài. Lần chạy G2c: 22/22 — thêm tip 10K (`1961`, trang hiện "Bạn Đã Tip Fake 10K", số dư = sổ cái), dòng TIP và dòng
chat `<color=red>…` (tới trang dưới dạng `‹color=red›…`) được trang đọc. Phòng rỗng lúc vào (bot tắt): bản client đang phục vụ không vẽ
chúng (22/23), bản vá #36 vẽ cả hai (23/23, `E2E_CLIENT_ROOT=H:/client-live-xocdia/build/web-mobile`).

Chạy lại: `E2E_ADMIN_PG=… E2E_APP_PASSWORD=… E2E_BACKOFFICE_PASSWORD=… E2E_ARTIFACTS_DIR=… node e2e/xocdialive-local.mjs` (~3 phút;
mật khẩu vai trò của cụm thử: `PostgresFixture.AppRolePassword` / `BackofficeRolePassword` — vai trò dùng chung cả cụm, đừng đặt khác).
