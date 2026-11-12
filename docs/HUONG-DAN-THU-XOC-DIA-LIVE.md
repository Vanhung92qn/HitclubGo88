# Hướng dẫn thử Xóc Đĩa Live (gid 306) như người chơi

Ngày: 2026-11-13 · Trạng thái: 🟢 HIỆN HÀNH — các bước chủ dự án thử Xóc Đĩa Live trên prod sau khi lead gộp, deploy và mở công tắc 306;
điều phải thấy ở mỗi bước, và những phần còn chờ lõi. Thiết kế: `THIET-KE-XOC-DIA-LIVE.md`; hợp đồng dây: `HOP-DONG-XOC-DIA-LIVE.md`.

## 0. Trước khi thử

- **Ván Dealer thật chỉ có khi luồng Sunwin vào DB**: hiện socket Sunwin do monitor giữ (`THIET-KE-LIVE.md` §4.7). Tới khi lead "lật Sunwin
  sang worker", bảng `game.live_round` không có ván 306 nào ⇒ trong game đếm ngược đứng ở 00 và không cược được. Đó là đúng, không phải lỗi.
- **Còn chờ lõi** (trong game sẽ thấy đúng như sau):
  - video Dealer: khung video trống (vé video — lõi C3a.2);
  - hũ: đồng hồ hũ hiện 0, lịch sử hũ rỗng (`live-core-4`);
  - tip: bấm Tip ⇒ "Tính năng Tip Dealer đang tạm khoá!"; chat: gửi ⇒ "Chat đang tạm khoá!", lịch sử chat rỗng (`live-core-3`).
- Bàn ảo (khách ảo cược trên bàn, không tiền) bật sẵn trong compose; cần lead deploy cùng các làn Live khác.

## 1. Các bước

| # | Làm | Phải thấy |
|---|---|---|
| 1 | Đăng nhập, mở **Xóc Đĩa Live** từ sảnh | Bàn hiện: 6 cửa (Chẵn, Lẻ, 4 Đỏ, 4 Trắng, 3 Đỏ, 3 Trắng), 13 phỉnh 1K → 500M, cầu bên trái, số dư đúng ví |
| 2 | Chờ phiên mới | Chữ "Bắt đầu phiên mới!", nhãn `#<số phiên Dealer>`, đếm ngược (khớp đồng hồ trên video khi có video, lệch < 1 s) |
| 3 | Chọn phỉnh 10K, bấm **Chẵn** | Nút Chẵn hiện 10,000 của mình; số dư giảm đúng 10.000 |
| 4 | Bấm **Lẻ** trong cùng ván | Chữ "Không được cược cả Chẵn và Lẻ!"; không trừ tiền |
| 5 | Phỉnh 1K, bấm **4 Đỏ** | Nút 4 Đỏ hiện 1,000; số dư giảm 1.000 |
| 6 | Xem tổng trên bàn | Tổng Chẵn, 4 Đỏ có cả tiền mình (và khách ảo nếu bàn ảo bật); số người cạnh Chẵn/Lẻ ≥ 1 |
| 7 | Chờ đếm ngược xuống 3 | "Ngưng đặt cược"; bấm cửa nữa ⇒ "Ngưng đặt cược!" (client tự chặn, không gửi) |
| 8 | Chờ kết quả | Cửa thắng sáng; nếu thắng: "+<tiền về>" (gồm vốn) và số dư cộng đúng; cầu thêm một ô bên trái. Tỷ lệ: Chẵn/Lẻ ×1,98, 3 Đỏ/3 Trắng ×3,91, 4 Đỏ/4 Trắng ×15,4 |
| 9 | Ván sau: **Đặt lại** và **X2** | Cược lặp đúng các cửa ván trước (×1, ×2), nhận trọn hoặc từ chối trọn |
| 10 | Mở **Lịch sử cược** | Mỗi trang 4 ván: phiên, giờ, cược từng cửa, kết quả (vd. "Chẵn/4 Đỏ"), tiền ròng có dấu |
| 11 | Đang giữa ván, tải lại trang rồi vào lại | Bàn hiện đúng phiên, đếm ngược còn lại, cược của mình trên từng nút |
| 12 | Mở hồ sơ ⇒ lịch sử chơi | Dòng mã `LX…` của ván Xóc Đĩa Live với chữ cửa và kết quả |

Nếu một ván bị huỷ-hoàn (kết quả Dealer tới trước giờ khoá của ta, hoặc quá 10 phút không có kết quả): chữ "Phiên #N đã huỷ, hoàn tiền
cược", số dư về như trước ván; lịch sử ghi "(Đã Huỷ)".

## 2. Đã kiểm trên máy viết code (2026-11-13)

`e2e/xocdialive-local.mjs` (client thật, hệ cục bộ, ván Dealer giả `live-fake-round 306 --result 4`): 18/18 bước — bước 1–8 và 10 ở trên;
client ngưng nhận cược trước giờ khoá của server 0,908 s; tiền về +35.200 (10.000 × 1,98 + 1.000 × 15,4), số dư = sổ cái; không lỗi trang,
không yêu cầu ra ngoài.

Chạy lại: `E2E_ADMIN_PG=… E2E_APP_PASSWORD=… E2E_BACKOFFICE_PASSWORD=… E2E_ARTIFACTS_DIR=… node e2e/xocdialive-local.mjs` (~3 phút;
mật khẩu vai trò của cụm thử: `PostgresFixture.AppRolePassword` / `BackofficeRolePassword` — vai trò dùng chung cả cụm, đừng đặt khác).
