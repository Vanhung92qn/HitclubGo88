# Thử Tài Xỉu Jackpot như người chơi

Viết cho: chủ dự án. Làn `game/live-c5taixiu` (gid 327, trang C5 `c5_taixiujackpot`, bàn Dealer 77782): cược bằng xu của ta trên kết quả
Dealer, quyết toán qua lớp tiền Live của lõi; chat của ta + bot chat ảo; tip bằng tiền thật về nhà cái; bàn ảo và top ảo chỉ hiển thị.
Thiết kế: `THIET-KE-TAI-XIU-JACKPOT.md`; hợp đồng dây: `HOP-DONG-TAI-XIU-JACKPOT.md`.

## 0. Trước khi thử

1. Lead gộp nhánh `game/live-c5taixiu` và deploy (làn không tự gộp, không tự deploy). Bàn ảo thêm `Crowd__Uses__327__*` vào compose: tên khách
   ảo của các game gid > 327 dời một lần ở lượt deploy đó.
2. Lead phát hành bản client có **vá #45** (`VA-CLIENT.md`, nhánh client `live-c5taixiu/client`). Không có vá thì trang gọi đăng nhập của nhà
   vận hành cũ và **không vào được**; có vá mà bản cũ ⇒ socket game rớt sau 2 giây (khung kiểm `expireIn`).
3. Feed C5 của lõi đang chạy: bàn 77782 có ván Dealer trong `game.live_round` (prod 16/11: 6 392 ván, đều đọc được).
4. Mở công tắc: `game-switch 327 open` (migration của lõi mang 9 game Live vào ở trạng thái **đóng**).
5. Video: vé video của lõi (`/gw/live/c5/stream-token`) như Bầu Cua Live 323. Ô video đen thì báo lead; phần còn lại vẫn chạy.
6. **Hũ:** đồng hồ hũ hiện số hũ của bàn Dealer, hai cuộn slot dừng đúng mặt của ván — chỉ hiển thị. **Chưa ai được chia hũ** và chưa có hoạt
   cảnh nổ cho tới khi lõi làm bước B của hũ C5 (lead điều phối); lịch sử hũ rỗng tới lúc đó.

## 1. Luật để đối chiếu

- Kết quả là **ba xúc xắc của Dealer**. Tổng 4–10 ⇒ **Xỉu**, 11–17 ⇒ **Tài**; tổng chẵn ⇒ **Chẵn**, lẻ ⇒ **Lẻ**. Bộ ba (vd 3-3-3) **không**
  ngoại lệ: 3-3-3 = 9 là Xỉu + Lẻ.
- Cửa thắng nhận về **1,95 × tiền cược, gồm vốn** (trang in "1:1.95"); cửa thua mất cược. Ví dụ 2-5-6 = 13: Tài 10K ⇒ về 19.500, Lẻ 20K ⇒ về
  39.000, Xỉu 10K ⇒ mất.
- Được cược cả hai phía một cặp (Tài và Xỉu, Chẵn và Lẻ) trong một ván (chủ duyệt Q3). Mỗi cửa tối đa 500 triệu, cả ván 2 tỷ, phỉnh nhỏ nhất 10K.
- Không phế.

## 2. Các bước

| # | Làm | Phải thấy |
|---|---|---|
| 1 | Đăng nhập, mở **Tài Xỉu Jackpot** từ sảnh | Không màn đăng nhập riêng (trang dùng phiên của sảnh); bàn hiện: Tài, Xỉu, Chẵn, Lẻ "1:1.95", phỉnh 10K → 50M, cầu, tên và số dư đúng ví |
| 2 | Chờ phiên mới | "Xin mời đặt cược", nhãn `#<số phiên Dealer>`, đếm ngược; hai cuộn slot hũ bắt đầu quay |
| 3 | Phỉnh 10K, bấm **Tài**, rồi **Lẻ** hai lần | Nút Tài 10,000, nút Lẻ 20,000 của mình; số dư giảm đúng 30.000 |
| 4 | Bấm **Xỉu** cùng ván | Nhận (hai phía được phép): nút Xỉu 10,000, số dư giảm thêm 10.000 |
| 5 | Xem tổng trên bàn | Tổng tiền và số người mỗi cửa có cả khách ảo; đông nhất ở Tài/Xỉu |
| 6 | Chờ đếm ngược hết | "Ngưng cược" — **trước** khi Dealer khoá (đếm ngược của ta ngắn hơn đồng hồ trên video ~3 s); bấm nữa không gửi |
| 7 | Chờ kết quả | Hai cuộn slot dừng ở mặt của ván; xúc xắc ra, cửa thắng sáng; thắng ⇒ "+<tiền về>" (gồm vốn), số dư cộng đúng; cầu thêm một hạt |
| 8 | Ván sau: **Đặt lại** và **X2** | Lặp đúng các cửa ván trước (×1, ×2) |
| 9 | Mở **Lịch sử cược** | Mỗi cửa một dòng: phiên, cửa, cược, Thắng / Thua / Hoàn, tiền về |
| 10 | Đang giữa ván, tải lại trang rồi vào lại | Đúng phiên, đếm ngược còn lại, cược của mình trên từng nút |
| 11 | Đổi sang tab khác < 2 phút rồi quay lại (vá #45) | Video **chạy tiếp, không đen, không vòng tải**; cầu vẽ đủ các ván ra lúc vắng. Vắng > 2 phút ⇒ trang nạp lại như gốc (vòng tải ngắn, video tải lại). Khung chat **không nhân đôi dòng** sau khi quay lại (vá #45 K5) — dễ thấy nhất ở phòng ít dòng: gõ một dòng, tip, chuyển tab > 2 phút rồi quay lại |
| 12 | Gõ một dòng chat | Dòng hiện ở mình và người khác cùng phòng; ví dưới 20.000 ⇒ trang tự chặn |
| 13 | Bấm **Tip** ⇒ quà 10K | Số dư giảm đúng 10.000 (tiền thật về nhà cái); khung chat "<tên> đã tip <DEALER>" (tên dealer của ván, trang viết hoa và cắt còn 6 ký tự; ván không có tên dealer thì "10K") — người khác cũng thấy |
| 14 | Mở xếp hạng ⇒ **Đại gia tip** | Mình có tên với tổng tip trong ngày (giờ Việt Nam) |
| 15 | Mở **xếp hạng** thắng | 10 dòng thắng ròng trong ngày: người thật xen tên đua ảo (dẫn đầu cuối ngày 200–800 triệu) |
| 16 | Ngồi xem vài ván | Khách ảo nói như người: gọi cửa vừa cược, phản ứng sau kết quả, đọc cầu khi bệt / vừa gãy, câu theo giờ, gọi Dealer bằng tên ("em Fiona", "chị Fiona") — không bao giờ chữ "dealer", không trả lời nhau; tip ảo dày (12–18 s, có tràng 2–8 lần cùng một quà nhỏ) |
| 17 | Nhìn đồng hồ hũ | Đúng số hũ của bàn Dealer (khớp số trên video) |
| 18 | Mở **lịch sử hũ** | "Không có dữ liệu" (tới bước B của lõi) |

Ván bị huỷ-hoàn (Dealer không ra kết quả kịp, hoặc kết quả tới trước giờ khoá của ta): tiền cược về đủ; lịch sử ghi Hoàn; ván đó không ai
thắng.

## 3. Đã kiểm trên máy viết code

`e2e/c5taixiujackpot-local.mjs` (2026-11-17; client thật build từ nhánh `live-c5taixiu/client` `d65dd1d2`, hệ cục bộ, ván Dealer giả
`live-fake-round 327`): **36/36** — vào từ sảnh bằng phiên sảnh (vá #45), 100 có tên và cầu, socket game còn mở qua kỳ kiểm `expireIn`, một vé video;
ván 2-5-6: Tài 10K + Lẻ 2 × 10K + Xỉu 10K, mỗi bước số dư = sổ cái; chat về phòng; tip 10K (108, `DEALER_TIPS`, sổ cái); xếp hạng tip 114; cắt
socket game giữa ván ⇒ trang tự nối lại sau ≤ 5 s, 100 mang đủ cược, chat nạp lại lịch sử mà dòng + tip vẫn hiện một lần (K5; bản trước vá: hai
lần); "Ngưng cược" 11 ms trước giờ khoá của ta (khung `locked` tới ở nhịp 1 s đầu
tiên khi còn dưới 1 s); 101 `starting` "2,5,6", 104 `{big: 19 500, odd: 39 000}`, trang "+58,500", số dư = sổ cái; lịch sử cược 3 dòng; xếp hạng
thắng của game host có người chơi +18.500; lịch sử hũ rỗng; chuyển tab ngắn giữ video, dài tải lại như gốc; ván bị huỷ bằng `live-void` hoàn đủ,
104 không thắng gì; 148 khung đều JSON, 0 lỗi trang, 0 yêu cầu ra ngoài site. Bàn ảo bật (`E2E_VIRTUAL=1`): **35/35** — ván chính có 36 khách
lúc hết cược (Tài 1,07 tr · Xỉu 3,89 tr · Chẵn 0,63 tr · Lẻ 0,47 tr), tip ảo của khách ~13 s một lần kèm một tràng 6 × 1K; trong ~100 s đêm khuya
không có câu chat của khách (nhịp chuẩn 323: gọi cửa 12‰, phản ứng 12‰, câu vu vơ 2 phút — ban ngày đông khách thì nhiều hơn).

Chạy lại: `E2E_ADMIN_PG=… E2E_APP_PASSWORD=… E2E_BACKOFFICE_PASSWORD=… E2E_ARTIFACTS_DIR=<ngoài repo> [E2E_VIRTUAL=1] [E2E_PORT_BASE=18440]
node e2e/c5taixiujackpot-local.mjs` (client đã build có vá #45 ở `E2E_CLIENT_ROOT`, mặc định `H:/client-live-c5taixiu/build/web-mobile`).
