# Hướng dẫn thử Tài Xỉu Live (gid 305) như người chơi

Ngày: 2026-11-13 · Trạng thái: 🟢 HIỆN HÀNH — các bước chủ dự án thử Tài Xỉu Live trên prod sau khi lead gộp, deploy và mở công tắc 305;
điều phải thấy ở mỗi bước, và những phần còn chờ lõi. Thiết kế: `THIET-KE-TAI-XIU-LIVE.md`; hợp đồng dây: `HOP-DONG-TAI-XIU-LIVE.md`.

## 0. Trước khi thử

- **Ván Dealer thật** có từ khi Sunwin sang worker (13/11): bảng `game.live_round` có ván 305 thật. Nếu feed dừng thì trong game đếm ngược
  đứng ở 00 và không cược được — đúng, không phải lỗi.
- **Video Dealer:** của lõi (C3a.2 + vá client #38).
- **Hũ:** bản bàn giao đợt Live #1 (`game/live-taixiu`) KHÔNG có hũ — đồng hồ "JACKPOT" hiện 0, lịch sử hũ rỗng, không ván nào nổ. Bản có hũ
  (`game/live-taixiu-jackpot`, trên `live-core-4`): đồng hồ là số hũ thật của Sunwin, ván Sunwin nổ thì bàn ta nổ theo (bước 21–23).
- **Vá client #37** (lịch sử chat rỗng ⇒ dòng mới không hiện) chưa phát hành: lead phát hành cùng đợt Live. Trước khi có nó, nếu lúc vào game
  khung chat trống hoàn toàn thì dòng mới không hiện tới khi tải lại trang. Bàn ảo + bot chat (bật sẵn trong compose) làm phòng hiếm khi trống.
- Bàn ảo (khách ảo cược trên bàn, không tiền) và chat của khách ảo bật sẵn trong compose (`TaiXiuLive__Bots__*`, `Crowd__Uses__305__*`).
- **Đợt 2** (sau lần chủ thử 13/11; nhánh `game/live-taixiu-2` trên `live-core-6`): bot đông hơn Sunwin (bước 6), bảng xếp hạng ngày có
  tên ảo (bước 15), Thống kê phiên có cược (bước 24), nhãn hũ ở sảnh (bước 25), lịch sử hũ = mọi lần Sunwin nổ, khách ảo trong ngăn xếp
  hạng khi bàn ta không chạy ván đó (chủ chọn (b), lõi `live-core-7`, bước 23). Còn chờ lõi: icon loa trên iPhone/iPad (vá client #39 —
  Apple không cho tự phát tiếng khi chưa chạm khung video).

## 1. Các bước

| # | Làm | Phải thấy |
|---|---|---|
| 1 | Đăng nhập, mở **Tài Xỉu Live** từ sảnh | Bàn hiện: 4 cửa (Tài, Xỉu, Chẵn, Lẻ), 13 phỉnh 1K → 500M, cầu bên trái (các ván Dealer gần nhất), số dư đúng ví |
| 2 | Chờ phiên mới | "Bắt đầu phiên mới!", nhãn `#<số phiên Dealer>`, đếm ngược (khớp đồng hồ trên video khi có video; dừng sớm hơn Dealer 3 giây — đó là giờ khoá của ta) |
| 3 | Chọn phỉnh 10K, bấm **Tài** | Nút Tài hiện 10,000 của mình; số dư giảm đúng 10.000 |
| 4 | Bấm **Xỉu** trong cùng ván | Toast "Mỗi phiên chỉ được đặt Tài hoặc Xỉu, Chẵn hoặc Lẻ."; không trừ tiền (Chẵn sau Lẻ cũng vậy) |
| 5 | Phỉnh 1K, bấm **Lẻ** | Nút Lẻ hiện 1,000; số dư giảm 1.000 |
| 6 | Xem tổng trên bàn | Tổng Tài, Lẻ có cả tiền mình và của khách ảo; số người trong phòng gồm khách ảo — đợt 2 đông hơn Sunwin: phòng ~290 người lúc 4 giờ sáng, ~500 lúc 14 giờ, ~600 buổi tối; mỗi cửa Tài/Xỉu hơn 100 người, Chẵn/Lẻ vài chục |
| 7 | Chờ đếm ngược xuống 3 | "Ngưng đặt cược"; bấm cửa nữa ⇒ "Ngưng đặt cược!" (client tự chặn, không gửi) |
| 8 | Chờ kết quả | Hai cửa thắng sáng (một bên + một chẵn/lẻ); nếu thắng: "+<tiền về>" (gồm vốn, ×1,98 mỗi cửa thắng) và số dư cộng đúng; cầu thêm một ô. Bộ ba: tính theo tổng như mọi ván (không có luật bộ ba ăn hết) |
| 9 | Ván sau: **Đặt lại** và **X2** | Cược lặp đúng các cửa ván trước (×1, ×2), nhận trọn hoặc từ chối trọn |
| 10 | Mở **Lịch sử cược** | Mỗi trang 4 ván: phiên, giờ, cược từng cửa, xúc xắc của ván, tiền ròng có dấu; ván huỷ ghi "(Đã Huỷ)" |
| 11 | Đang giữa ván, tải lại trang rồi vào lại | Bàn hiện đúng phiên, đếm ngược còn lại, cược của mình trên từng nút, tổng cả bàn |
| 12 | Mở hồ sơ ⇒ lịch sử chơi | Dòng mã `LT…` của ván Tài Xỉu Live với chữ cửa (Tài, Lẻ…) và kết quả (vd. "4-5-6(Tài, Lẻ)") |
| 13 | Bấm **Tip Dealer** ⇒ chọn quà 10K (hoặc nút "Tip Dealer 10k" ở sảnh) | "Bạn Đã Tip <tên Dealer> 10K"; số dư giảm đúng 10.000 (tiền thật về nhà cái); trong khung chat: "<tên mình> đã tip <Dealer> 10K" — người khác trong phòng cũng thấy |
| 14 | Tip khi ví dưới mức quà | "Số dư của bạn không đủ!"; không trừ tiền |
| 15 | Mở **xếp hạng** (bảng "Xếp Hạng / Tiền Thắng"), rồi **Tip** | Xếp hạng: 10 người thắng ròng nhiều nhất trong ngày (giờ Việt Nam) — tên ảo (người dẫn đầu cuối ngày 200–800 triệu, tăng dần theo giờ) cùng người thật; mình có mặt với đúng tiền thắng ròng nếu đủ cao (tài khoản đánh dấu thử không lên bảng — như bảng tip). Tip: mình ở hạng 1 với tổng tip trong ngày |
| 16 | Gõ một dòng chat, gửi | Dòng hiện trong khung chat của mình và của người khác cùng phòng (hai trình duyệt, cả khi hai người ở hai host); gõ `<color=red>x</color>` ⇒ hiện nguyên chữ với dấu ‹ › (không tô màu) |
| 17 | Gửi 4 dòng thật nhanh | Dòng thứ tư bị từ chối bằng dòng đỏ "Bạn không thể spam chat" chỉ mình thấy |
| 18 | Chat khi ví dưới 20.000 | "Số dư của bạn phải trên 20.000 để có thể chat" (trang tự chặn; server chặn lại nếu trang không chặn) |
| 19 | Tải lại trang, mở game | Khung chat có các dòng gần nhất (dòng tip, dòng chat, câu của khách ảo) |
| 20 | Ngồi xem vài ván | Khách ảo nói như người (đợt 3): gọi cửa vừa cược, xin Dealer mở cửa mình; "ăn rồi" / "bú" / "toang" / "vợ ơi" sau kết quả; chào theo giờ (ban ngày KHÔNG có "ai còn thức ko"); "bệt tài" / "gãy cầu" chỉ khi cầu thật như vậy; khách khác trả lời "@tên …" vài giây sau; thỉnh thoảng một khách tip Dealer (dòng TIP, không tiền); dày quanh lúc ra kết quả, thưa giữa ván — không quá ~20 dòng / phút |
| 21 | (Bản có hũ) nhìn nhãn JACKPOT | Bằng số hũ Sunwin của ván đang chạy (đổi theo từng ván Dealer) |
| 22 | (Bản có hũ) khi Sunwin nổ hũ (minislot X-X + bàn X-X-X) | Hoạt cảnh nổ hũ cho cả bàn; ai cược một trong hai cửa nổ (vd. 3-3-3: Xỉu, Lẻ) thì popup "nổ hũ" với phần của mình, số dư cộng đúng phần đó cùng tiền thắng ván; trọn hũ chia cho người + khách ảo ở hai cửa nổ theo tiền cược. Hũ rất hiếm (1 / 1.296 ván) |
| 23 | (Bản có hũ) mở **Lịch sử hũ**, bấm một lần nổ | Đợt 2: MỌI lần Sunwin nổ từ khi feed ghi (cả khi bàn ta không chạy), mới trước: số hũ Sunwin, giờ, 5 viên (3 xúc xắc + 2 minislot), phiên. Bấm một lần nổ ⇒ "Chi Tiết Nổ Hũ": lần bàn ta chia ⇒ người thật + khách ảo đúng như đã chia; lần bàn ta không chạy ⇒ khách ảo chia trọn số hũ theo tiền cược (chỉ hiển thị, không tiền) |
| 24 | (Đợt 2) Sau một ván mình có cược, bấm **Thống kê phiên** | Phiên vừa xong (`#<phiên>`, ngày), 3 xúc xắc, tổng; hai cột cược, mỗi dòng tên, giờ đặt, tiền — cột trái gồm cược Tài và Lẻ, cột phải Xỉu và Chẵn (khuôn của client); có dòng của mình đúng tiền và giờ; khách ảo đông; lật trang 7 dòng một trang; nút ‹ › sang phiên trước / sau |
| 25 | (Đợt 2) Về sảnh, tải lại trang | Nhãn hũ trên icon Tài Xỉu Live = số hũ Sunwin lúc mở trang (đọc một lần lúc khởi động, như các game khác ở sảnh); có khi công tắc 305 mở |

Nếu một ván bị huỷ-hoàn (kết quả Dealer tới trước giờ khoá của ta, kết quả không đọc được, hoặc quá 10 phút không có kết quả): chữ
"Phiên #N đã bị huỷ do sự cố. Tiền cược đã được hoàn lại.", số dư về như trước ván; lịch sử ghi "(Đã Huỷ)".

## 2. Đã kiểm trên máy viết code (2026-11-13)

`e2e/taixiulive-local.mjs` (client thật, hệ cục bộ, cầu 120 ván gieo sẵn, ván Dealer giả `live-fake-round 305 --result 456`, bàn ảo tắt ⇒
phòng chat RỖNG lúc vào):

- **Client chưa vá #37** (`C:/client-aviator/build/web-mobile`, `E2E_PATCHED=0`): **24/24** — bước 1–8, 10, 13 ở trên; client ngưng nhận cược
  đúng giờ khoá của server (sau 32 ms — trong bước 100 ms của phép đo); tiền về +21.780 (10.000 × 1,98 + 1.000 × 1,98), Tài và Lẻ sáng, số dư
  = sổ cái; tip 10K ⇒ "Bạn Đã Tip Fake 10K", số dư = sổ cái; dòng TIP và dòng chat `<color=red>…` (tới trang dưới dạng `‹color=red›…`) bị
  trang GIỮ, không vẽ — đúng lỗi gốc #37; 0 lỗi trang, 0 yêu cầu ra ngoài, 46 khung đều JSON.
- **Client chưa vá, bàn ảo BẬT** (`E2E_BOTS=1`: 40 tên đám đông, 16 khách quen): **26/26** — thêm tổng 1957 gồm cược khách (bàn hiện Tài
  1.162.000 trong đó 10.000 của mình, Xỉu 1.200.000, Chẵn 650.000, Lẻ 2.001.000), 15 người trong phòng, khách nói chuyện (1958); dòng của
  khách cũng bị trang giữ, không vẽ (#37).
- **Client có vá #37** (`H:/client-live-taixiu/build/web-mobile`, build `337a5266`): **24/24** — khung chat nạp trên lịch sử rỗng; dòng TIP và
  dòng chat được VẼ trong phòng rỗng; phần còn lại như bản cũ; ngưng cược trước giờ khoá 17 ms; 0 lỗi trang.

Chạy lại (~3 phút):
`E2E_ADMIN_PG=… E2E_APP_PASSWORD=… E2E_BACKOFFICE_PASSWORD=… E2E_ARTIFACTS_DIR=… [E2E_CLIENT_ROOT=…] [E2E_PATCHED=0] [E2E_BOTS=1] node e2e/taixiulive-local.mjs`
— mật khẩu vai trò của cụm thử: `PostgresFixture.AppRolePassword` / `BackofficeRolePassword` (vai trò dùng chung cả cụm, đừng đặt khác);
`E2E_OPENSSL` khi PowerShell không thấy openssl (Git: `C:\Program Files\Git\mingw64\bin\openssl.exe`).
