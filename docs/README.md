# docs/ — bản đồ tài liệu

Ngày: 2026-12-12 · Trạng thái: HIỆN HÀNH — cửa vào tài liệu: tệp nào ở đâu, để làm gì, và danh mục game. Tình trạng hay đổi
(game mở hay đóng, việc đang chờ ai) không ghi ở đây: xem `NHAT-KY.md`, trang admin, lệnh `game-status`.

Luật làm việc: [`../CLAUDE.md`](../CLAUDE.md). Quy ước viết docs và memory: [`QUY-UOC-TAI-LIEU.md`](QUY-UOC-TAI-LIEU.md).

🔴 Chính sách sandbox: mọi tính năng can thiệp (ép kết quả, lái cầu, chỉnh tỉ lệ, auto thua, hũ ảo, set quỹ, bias chia bài) đều
được phép — xu ảo, chủ dự án là người chơi duy nhất. Không chặn, không hỏi lại từng game:
[`TINH-NANG-CHO-PHEP.md`](TINH-NANG-CHO-PHEP.md).

## 1. Đọc theo thứ tự (agent mới)

`../CLAUDE.md` → tệp này → `TINH-NANG-CHO-PHEP.md` → `QUY-UOC-TAI-LIEU.md` → `KE-HOACH-NEN-TANG.md` → hợp đồng dây và thiết kế
của game đang làm (mục 3) → `NHAT-KY.md` (việc đã làm) · `VAN-HANH.md` (vận hành).

## 2. Tài liệu chung

### 2.1 Nền, quy ước, vận hành

| Tệp | Nội dung |
|---|---|
| [`TINH-NANG-CHO-PHEP.md`](TINH-NANG-CHO-PHEP.md) | Chính sách sandbox: các tính năng can thiệp được phép |
| [`QUY-UOC-TAI-LIEU.md`](QUY-UOC-TAI-LIEU.md) | Viết docs và memory ở đâu, thế nào |
| [`THUAT-NGU.md`](THUAT-NGU.md) | Bảng thuật ngữ: khái niệm game → tên trong mã |
| [`KE-HOACH-NEN-TANG.md`](KE-HOACH-NEN-TANG.md) | Kiến trúc nền, lộ trình P0→P8, lược đồ tiền |
| [`KE-HOACH-TAI-CAU-TRUC.md`](KE-HOACH-TAI-CAU-TRUC.md) | LỊCH SỬ: tái cấu trúc gom chung (bỏ 16/12, mỗi dòng một repo riêng); bước A, B1–B4 đã làm vẫn là thiết kế khối cắm của mã |
| [`KE-HOACH-DON-SUNWIN.md`](KE-HOACH-DON-SUNWIN.md) | ĐÃ DUYỆT 17/12 (DB phương án A): bỏ 46 game chỉ Sunwin, chỉ còn một dây Simms JSON, DB phương án A/B; kiểm kê đầu vào ở `soat/` |
| [`BAI-HOC-TU-HE-CU.md`](BAI-HOC-TU-HE-CU.md) · [`KIEM-CHUNG-HE-CU.md`](KIEM-CHUNG-HE-CU.md) | Sáu bảo đảm đường tiền và bài học hệ cũ: bản tóm tắt, bản kiểm chứng có `file:dòng` |
| [`NHAT-KY.md`](NHAT-KY.md) | Nhật ký tháng hiện tại: việc đã làm, quyết định đã chốt. Các tháng trước ở `nhat-ky/` |
| [`VAN-HANH.md`](VAN-HANH.md) | Sổ tay vận hành: VPS, triển khai, chạy test, lệnh worker |
| [`HUONG-DAN-DEPLOY.md`](HUONG-DAN-DEPLOY.md) | Dựng và chạy hệ thống trên một VPS mới |
| [`VA-CLIENT.md`](VA-CLIENT.md) | Nhật ký vá client của cổng Sunwin |
| [`cong/README.md`](cong/README.md) | Nhiều cổng: cổng là gì, các cổng, họ client, khuôn tài liệu khi thêm một cổng |
| [`cong/KE-HOACH-HITCLUB-GO88.md`](cong/KE-HOACH-HITCLUB-GO88.md) | Kế hoạch dựng hai cổng Hitclub và Go88: hai client đo được gì, kiến trúc ba tầng, các pha, câu hỏi cho chủ dự án |
| [`cong/SO-LUAT-NHOM-A.md`](cong/SO-LUAT-NHOM-A.md) | So luật nhóm A của Hitclub/Go88 với họ game của ta: khớp hay khác từng game, luật thuần đã viết, việc nối dây, câu hỏi cho chủ |
| [`cong/DOI-CHIEU-NHA-CUNG-CAP.md`](cong/DOI-CHIEU-NHA-CUNG-CAP.md) | Đối chiếu game nhà cung cấp của Hitclub/Go88 (Bắn Cá gf, C5, Volta, Live TX/XĐ) với phần đã làm cho Sunwin: giống/khác, dùng lại · sửa · làm mới, việc nối dây, câu hỏi cho chủ |
| [`cong/THIET-KE-LIVE-DOI-B.md`](cong/THIET-KE-LIVE-DOI-B.md) | Live Tài Xỉu / Xóc Đĩa đời B từ nguồn live HITCLUB: container, socket, migration; các bước L1–L4; A/B; câu hỏi cho chủ; yêu cầu đo |
| [`cong/THIET-KE-C5-DOI-B.md`](cong/THIET-KE-C5-DOI-B.md) | C5 8 bàn đời B trên lõi Live chung: dây Go88 / Hitclub, luật trên bàn so với ta, chỗ rẽ phương ngữ, các bước C1–C8, câu lead chốt (HIỆN HÀNH, lead duyệt 15/12) |
| [`cong/THIET-KE-SANH-DOI-B.md`](cong/THIET-KE-SANH-DOI-B.md) | Sảnh đời B giống trang thật: chủ đề mùa, ô và tab chép từ trang thật (luật chọn ô, kiểm ảnh bằng `tools/lobby_art_check.py`), `gameremove`, banner và ảnh tự phục vụ ở `/banner/` |
| [`cong/THIET-KE-VOLTA-DOI-B.md`](cong/THIET-KE-VOLTA-DOI-B.md) | Volta đời B trên bản 313 `Classic`: dây Go88 / Hitclub, chỗ rẽ phương ngữ (Sunwin không đổi byte), trả lời cược sau `COMMIT`, chat trên socket mini, các bước V1–V7, câu lead chốt (HIỆN HÀNH, lead duyệt 15/12) |
| [`cong/THIET-KE-XI-DACH-DOI-B.md`](cong/THIET-KE-XI-DACH-DOI-B.md) | Xì Dách 7994 đời B, bản thứ hai của họ `XiDach`: dây Ktek trên cửa cc30, tách họ / bản khỏi Xì Hoàng Gia 422, đường tiền, admin, bài vàng Sunwin, các bước X0–X6, A/B |

### 2.2 Giao thức client dùng chung (cổng Sunwin)

| Tệp | Nội dung |
|---|---|
| [`HOP-DONG-CLIENT-TONG-QUAN.md`](HOP-DONG-CLIENT-TONG-QUAN.md) | Bản đồ giao thức client |
| [`HOP-DONG-DANG-NHAP.md`](HOP-DONG-DANG-NHAP.md) | Đăng nhập (REST `/id`), sảnh sau đăng nhập, hai WebSocket |
| [`HOP-DONG-TAI-KHOAN-SANH.md`](HOP-DONG-TAI-KHOAN-SANH.md) | Tài khoản ở sảnh: két, lịch sử chơi, hộp thư, tin tức, chữ chạy, xác minh SĐT, banner, CSKH |
| [`HOP-DONG-DUAL.md`](HOP-DONG-DUAL.md) | Socket Dual (`ws_dual`, zone `ShakeDisk`): đường cắm `IDualGame` |
| [`HOP-DONG-PHONG-NHA.md`](HOP-DONG-PHONG-NHA.md) | Phòng nhà cái trên zone `Simms`: đường cắm `IHouseRoomGame` |

### 2.3 Thiết kế nền theo pha

| Tệp | Nội dung |
|---|---|
| [`THIET-KE-P4.md`](THIET-KE-P4.md) | P4: real-time và sảnh |
| [`THIET-KE-P5.md`](THIET-KE-P5.md) | P5: Tài Xỉu, game đầu tiên đi hết đường tiền |
| [`THIET-KE-P6.md`](THIET-KE-P6.md) | P6: khung bàn bài và Tiến Lên |
| [`THIET-KE-VI-BAN.md`](THIET-KE-VI-BAN.md) | Ví bàn (mua chip vào bàn): mô hình tiền thứ hai của khung bàn bài — Liêng, Poker, Xì Tố |
| [`THIET-KE-P7.md`](THIET-KE-P7.md) | P7a: bot Tài Xỉu. Mô hình bot đã được thay (`THIET-KE-BOT-CHUNG.md`); tệp giữ vì là nguồn của quyết định giữ sổ 30 ngày (§5) |
| [`THIET-KE-P7B.md`](THIET-KE-P7B.md) · [`THIET-KE-P7B-BAN-BAI.md`](THIET-KE-P7B-BAN-BAI.md) | P7b: nén sổ cái (giữ 30 ngày chi tiết); phần mở rộng nén bàn bài theo bàn đã đóng |
| [`THIET-KE-P7C.md`](THIET-KE-P7C.md) | P7c: tầng đám đông Tài Xỉu |

### 2.4 Mục dùng chung nhiều game, trang quản trị

| Tệp | Nội dung |
|---|---|
| [`THIET-KE-HU.md`](THIET-KE-HU.md) | Khung hũ chung (Mô hình A bản 2): game có hũ làm theo tệp này |
| [`THIET-KE-BOT-CHUNG.md`](THIET-KE-BOT-CHUNG.md) | Danh mục kiểu bot theo loại game |
| [`THIET-KE-BOT-GAME-BAI.md`](THIET-KE-BOT-GAME-BAI.md) | Bot game bài (bot ví) |
| [`THIET-KE-QUAN-LY-BOT.md`](THIET-KE-QUAN-LY-BOT.md) | Trang "Bot & bàn ảo": núm bot của mọi game; game mới khai núm theo tệp này |
| [`THIET-KE-ADMIN-CAN-THIEP.md`](THIET-KE-ADMIN-CAN-THIEP.md) | Móng công cụ can thiệp của admin: set kết quả, auto thua, nổ hũ |
| [`THIET-KE-CAN-THIEP-GAME-BAI.md`](THIET-KE-CAN-THIEP-GAME-BAI.md) | Can thiệp game bài: bias chia bài theo nhãn, set bài một ván |
| [`THIET-KE-ADMIN-GAME-BAI.md`](THIET-KE-ADMIN-GAME-BAI.md) | Mục admin "Game bài" |
| [`THIET-KE-ADMIN-SLOT.md`](THIET-KE-ADMIN-SLOT.md) · [`huong-dan-thu/HUONG-DAN-THU-ADMIN-SLOT.md`](huong-dan-thu/HUONG-DAN-THU-ADMIN-SLOT.md) | Mục admin "Slot" (17 game slot) và hướng dẫn thử |
| [`THIET-KE-NAP-RUT.md`](THIET-KE-NAP-RUT.md) | Nạp, rút mô phỏng: admin cộng–trừ, yêu cầu của người chơi |
| [`THIET-KE-GIFTCODE.md`](THIET-KE-GIFTCODE.md) | Giftcode |
| [`THIET-KE-XAC-MINH-SDT.md`](THIET-KE-XAC-MINH-SDT.md) | Xác minh SĐT qua bot Telegram |
| [`THIET-KE-CHI-TIET-NGUOI-CHOI.md`](THIET-KE-CHI-TIET-NGUOI-CHOI.md) | Trang chi tiết người chơi: xem, khoá tài khoản, cấm game, cấm chat |
| [`THIET-KE-VONG-DOI-DU-LIEU.md`](THIET-KE-VONG-DOI-DU-LIEU.md) | Vòng đời dữ liệu, dọn rác, bảo trì tự động, soát hiệu năng |

### 2.5 Game Live: nguồn live và lõi Live

| Tệp | Nội dung |
|---|---|
| [`THIET-KE-LIVE.md`](THIET-KE-LIVE.md) | Lõi Live: luồng Dealer 24/7, lớp tiền Live chung, vỏ giao thức, vé video |
| [`HUONG-DAN-VIET-GAME-LIVE.md`](HUONG-DAN-VIET-GAME-LIVE.md) | Viết một game Live trên lõi: lõi cấp gì, làn viết gì, kiểm thế nào |
| [`NHIEM-VU-GAME-LIVESTREAM.md`](NHIEM-VU-GAME-LIVESTREAM.md) | Phân tích nguồn live: luồng dữ liệu của các nhà cung cấp, seed đăng nhập, video |
| [`THIET-KE-NGUON-LIVE-CHUNG.md`](THIET-KE-NGUON-LIVE-CHUNG.md) | Một nguồn live cho nhiều server (relay) |

## 3. Danh mục game

Mỗi dòng một họ game (`CLAUDE.md` §2: họ game và bản game), gid là của cổng Sunwin. Riêng bản chỉ có ở cổng khác mang mã chuẩn
([cong/README.md](cong/README.md) §5), không phải gid client. Chữ trong ô là đuôi tên tệp: `TAI-XIU` ở cột
hợp đồng là `HOP-DONG-TAI-XIU.md`. Game mới (một công tắc mới trong migration) ⇒ thêm một dòng ở đây; `tools/doc_refs.py` báo
game có công tắc mà thiếu dòng.

### 3.1 Game nhà cái (cược vào cửa của ván chung)

| Game | gid | Hợp đồng dây | Thiết kế | Hướng dẫn thử |
|---|---|---|---|---|
| Tài Xỉu | 100 | [TAI-XIU](HOP-DONG-TAI-XIU.md) | [P5](THIET-KE-P5.md) · [P7C](THIET-KE-P7C.md) | |
| Tài Xỉu MD5 — bản Hitclub/Go88 (nhà cái có quỹ, trả 1,98, md5 công bố trước cược), **chỉ cho cổng đời B**: client gửi gid 101. Có trên mọi database, đóng; tiền xong (M1), dây đời B chưa làm (M3). | 2100 | [go88/TAI-XIU-MD5](cong/go88/HOP-DONG-TAI-XIU-MD5.md) (bản nháp M2) | V581 (`TaiXiuMd5RoundStore`, `HouseFundStore`) | |
| Bầu Cua — Lộc Thú · thường | 16 · 12 | [BAU-CUA](HOP-DONG-BAU-CUA.md) | [BAU-CUA](THIET-KE-BAU-CUA.md) | |
| Bầu Cua Bonus — bản Hitclub/Go88 (mỗi ván rút ô thưởng lúc đóng cược, trả 1 + `pm` khi con ra đúng `mc` viên), **chỉ cho cổng đời B**: client gửi gid 97 (`vgmn_97`). Có trên mọi database, đóng (V710); bảng ô thưởng chờ chủ chốt — chưa có bảng thì không mở ván. | 3012 | [go88/BAU-CUA-BONUS](cong/go88/HOP-DONG-BAU-CUA-BONUS.md) (bản nháp) | [BAU-CUA](THIET-KE-BAU-CUA.md) (họ) · V710 (`BauCuaRoundStore.Bonus`) | |
| Bầu Cua FourReels — bản Hitclub/Go88 (mini-slot bốn ô; hũ nổ khi bốn ô trùng một con, chia suất với người thật cược cửa đó), **chỉ cho cổng đời B**: client gửi gid 14. Có trên mọi database, đóng (V640 + V641); host, dây đời B và admin xong 16/12 (làn #3 đợt 3), chưa e2e qua dây; mở công tắc và khoá hũ: chủ duyệt. | 2012 | [go88/BAU-CUA](cong/go88/HOP-DONG-BAU-CUA.md) | [BAU-CUA](THIET-KE-BAU-CUA.md) · [HU](THIET-KE-HU.md) | |
| Xóc Đĩa — Tứ Linh · thường | 14 · 9 | [XOC-DIA](HOP-DONG-XOC-DIA.md) | [XOC-DIA](THIET-KE-XOC-DIA.md) | |
| Xóc Đĩa SevenGates — bản Hitclub/Go88 (bàn cố định của bản thường, 7 cửa có Sấp Đôi; không MD5, không hũ), **chỉ cho cổng đời B**: client gửi 9. Có trên mọi database, đóng (V585); host và dây đời B đã nối 16/12 (e2e qua dây PASS hai cổng), lead mở sau deploy; dây Sunwin không phát. | 2009 | [XOC-DIA](HOP-DONG-XOC-DIA.md) (dây Sunwin) · [go88/XOC-DIA](cong/go88/HOP-DONG-XOC-DIA.md) | [XOC-DIA](THIET-KE-XOC-DIA.md) | |
| Sicbo | 407 | [SICBO](HOP-DONG-SICBO.md) · [SICBO-ADMIN](HOP-DONG-SICBO-ADMIN.md) | [SICBO](THIET-KE-SICBO.md) · [SICBO-ADMIN](THIET-KE-SICBO-ADMIN.md) | |
| Rồng Hổ | 507 | [RONG-HO](HOP-DONG-RONG-HO.md) | [RONG-HO](THIET-KE-RONG-HO.md) | |
| Baccarat Kim Tài | 420 | [BACCARAT](HOP-DONG-BACCARAT.md) | [BACCARAT](THIET-KE-BACCARAT.md) | |
| Roulette 3D | 427 | [ROULETTE](HOP-DONG-ROULETTE.md) | [ROULETTE](THIET-KE-ROULETTE.md) | |
| Xèng | 404 | [XENG](HOP-DONG-XENG.md) | [XENG](THIET-KE-XENG.md) | |
| Keno | 415 | [KENO](HOP-DONG-KENO.md) | [KENO](THIET-KE-KENO.md) | |
| Keno 2415 — bản Hitclub/Go88 (20 bi trong 80, 19 cửa theo tổng, không vé), **chỉ cho cổng đời B**: client gửi 129873 (`vgkn_1003`), REST `/keno/` + socket `/ws/keno`. Có trên mọi database, đóng (V690); host, dây, chat, trang admin, đối soát xong 16/12 (nhánh `game/keno2415`); lead giữ đóng tới khi vá client K2 phát hành; dây Sunwin không phát. | 2415 | [go88/KENO](cong/go88/HOP-DONG-KENO.md) | [go88/KENO](cong/go88/HOP-DONG-KENO.md) §13 | |
| Sun Rồng | 501 | [SUN-RONG](HOP-DONG-SUN-RONG.md) | [SUN-RONG](THIET-KE-SUN-RONG.md) | [SUN-RONG](huong-dan-thu/HUONG-DAN-THU-SUN-RONG.md) |
| Kỳ Lân (Sun Lân) | 508 | [QILIN](HOP-DONG-QILIN.md) | [QILIN](THIET-KE-QILIN.md) | [QILIN](huong-dan-thu/HUONG-DAN-THU-QILIN.md) |
| Aviator (Sun Phụng) | 506 | [AVIATOR](HOP-DONG-AVIATOR.md) | [AVIATOR](THIET-KE-AVIATOR.md) | |
| Aviator Classic — bản Hitclub/Go88 (máy bay trơn, không lông vũ; hũ mô hình A ở mốc ×1.000, Tắt), **chỉ cho cổng đời B**: client gửi 221; dây đời B `MiniGame/aviatorPlugin` có (gói 1, 2026-12-16), sảnh `10000` + REST `vgmn_221` và admin chưa. Có trên mọi database, đóng; dây Sunwin không phát. | 2506 | [AVIATOR đời B](cong/go88/HOP-DONG-AVIATOR.md) · [AVIATOR](HOP-DONG-AVIATOR.md) (dây Sunwin) | [AVIATOR](THIET-KE-AVIATOR.md) §2 · [SO-LUAT-NHOM-A §23](cong/SO-LUAT-NHOM-A.md) | |
| Lô Đề · Lô Đề Nhanh | 302 · 303 | [LO-DE](HOP-DONG-LO-DE.md) | [LO-DE](THIET-KE-LO-DE.md) | |
| Lô Đề Siêu Tốc MD5 — bản Hitclub/Go88, bản `Md5` của họ Lô Đề (rút bảng giải và công bố md5 lúc mở kỳ; Nuôi số mua trước kỳ chưa mở), **chỉ cho cổng đời B**: client 1005 (`mn_1005`), REST `/lodestmd5`, socket `/ws/lodestmd5`. Công tắc tạo đóng (V680). | 2303 | [go88/LO-DE](cong/go88/HOP-DONG-LO-DE.md) | [LO-DE](THIET-KE-LO-DE.md) · V680 (`LoDeMd5Store`) | |

### 3.2 Game bài và cờ

| Game | gid | Hợp đồng dây | Thiết kế | Hướng dẫn thử |
|---|---|---|---|---|
| Tiến Lên Miền Nam | 1 | [TIEN-LEN](HOP-DONG-TIEN-LEN.md) | [P6](THIET-KE-P6.md) | |
| Tiến Lên Đếm Lá (HeavyBombs) — bản Hitclub/Go88, **chỉ cho cổng đời B**: client gửi 1, dây đời B ánh xạ sang 2001. Có trên mọi database, đóng; dây Sunwin không phát. | 2001 | [TIEN-LEN](HOP-DONG-TIEN-LEN.md) (dây Sunwin) · [go88/HOP-DONG-BAN-CHOI §9.2](cong/go88/HOP-DONG-BAN-CHOI.md) | [SO-LUAT-NHOM-A §10](cong/SO-LUAT-NHOM-A.md) · [go88/THIET-KE-BAN-CHOI](cong/go88/THIET-KE-BAN-CHOI.md) | |
| Tiến Lên Miền Nam (StakeMultiples) — bản Hitclub/Go88 (đánh tới khi đủ hạng, tiền theo hạng bằng bội số cược), **chỉ cho cổng đời B**: client gửi 11, dây đời B ánh xạ sang 3001. Có trên mọi database, đóng; dây Sunwin không phát. | 3001 | [TIEN-LEN](HOP-DONG-TIEN-LEN.md) (dây Sunwin) · [go88/HOP-DONG-BAN-CHOI §9.3](cong/go88/HOP-DONG-BAN-CHOI.md) | [SO-LUAT-NHOM-A §11](cong/SO-LUAT-NHOM-A.md) · [go88/THIET-KE-BAN-CHOI](cong/go88/THIET-KE-BAN-CHOI.md) | |
| Sâm Lốc | 2 | [SAM-LOC](HOP-DONG-SAM-LOC.md) | [SAM-LOC](THIET-KE-SAM-LOC.md) | |
| Sâm Lốc PairStraights — bản Hitclub/Go88, **chỉ cho cổng đời B**: client gửi 2, dây đời B ánh xạ sang 2002. Có trên mọi database, đóng; dây Sunwin không phát. | 2002 | [SAM-LOC](HOP-DONG-SAM-LOC.md) (dây Sunwin; dây đời B: Phương ngữ) | [SO-LUAT-NHOM-A §12.6–12.7](cong/SO-LUAT-NHOM-A.md) | |
| Mậu Binh | 4 | [MAU-BINH](HOP-DONG-MAU-BINH.md) | [MAU-BINH](THIET-KE-MAU-BINH.md) | |
| Mậu Binh ScaledScoops — bản Hitclub/Go88, **chỉ cho cổng đời B**: client gửi 4; dây đời B chưa làm. Có trên mọi database, đóng; dây Sunwin không phát. | 2004 | [MAU-BINH](HOP-DONG-MAU-BINH.md) (dây Sunwin) | [MAU-BINH](THIET-KE-MAU-BINH.md) §1 · [SO-LUAT-NHOM-A §13](cong/SO-LUAT-NHOM-A.md) | |
| Liêng | 5 | [LIENG](HOP-DONG-LIENG.md) | [LIENG](THIET-KE-LIENG.md) | |
| Liêng ThreeBettingRounds — bản Hitclub/Go88 (ba vòng cược trọn), **chỉ cho cổng đời B**: client gửi 5; dây đời B chưa nối (làn Game bài 2). Có trên mọi database, đóng; dây Sunwin không phát. | 2005 | [LIENG](HOP-DONG-LIENG.md) (dây Sunwin) · [go88/HOP-DONG-LIENG](cong/go88/HOP-DONG-LIENG.md) | [SO-LUAT-NHOM-A §14.5](cong/SO-LUAT-NHOM-A.md) | |
| Phỏm | 8 | [PHOM](HOP-DONG-PHOM.md) (kèm luật) | | |
| Phỏm RisingEats — bản Hitclub/Go88, **chỉ cho cổng đời B**: client gửi 8; dây đời B chưa nối (làn Game bài 2). Có trên mọi database, đóng; dây Sunwin không phát. | 2008 | [PHOM](HOP-DONG-PHOM.md) (dây Sunwin) | [SO-LUAT-NHOM-A §17](cong/SO-LUAT-NHOM-A.md) | |
| Poker Texas Hold'em | 6 | [POKER](HOP-DONG-POKER.md) | [POKER](THIET-KE-POKER.md) | |
| Xì Tố | 7 | [XI-TO](HOP-DONG-XI-TO.md) | [XI-TO](THIET-KE-XI-TO.md) | |
| Xì Tố UncappedThreeStreets — bản Hitclub/Go88 (không trần tố, tố từ lá thứ ba), **chỉ cho cổng đời B**: client gửi 7; dây đời B chưa nối (làn Game bài 2). Có trên mọi database, đóng; dây Sunwin không phát. | 2007 | [XI-TO](HOP-DONG-XI-TO.md) (dây Sunwin) · [go88/HOP-DONG-XI-TO](cong/go88/HOP-DONG-XI-TO.md) | [SO-LUAT-NHOM-A §16.1](cong/SO-LUAT-NHOM-A.md) | |
| Poker AOF | 426 | [POKER-AOF](HOP-DONG-POKER-AOF.md) | [POKER-AOF](THIET-KE-POKER-AOF.md) | |
| Chắn | 408 | [CHAN](HOP-DONG-CHAN.md) | [CHAN](THIET-KE-CHAN.md) | [CHAN](huong-dan-thu/HUONG-DAN-THU-CHAN.md) |
| Cờ Úp | 402 | [CO-UP](HOP-DONG-CO-UP.md) | [CO-UP](THIET-KE-CO-UP.md) | [CO-UP](huong-dan-thu/HUONG-DAN-THU-CO-UP.md) |
| Blackjack | 13 | [BLACKJACK](HOP-DONG-BLACKJACK.md) | [BLACKJACK](THIET-KE-BLACKJACK.md) | |
| Xì Dách — Hoàng Gia | 422 | [XI-HOANG-GIA](HOP-DONG-XI-HOANG-GIA.md) | [XI-HOANG-GIA](THIET-KE-XI-HOANG-GIA.md) | |
| Xì Dách AutoDrawTo21 — bản đời B (chống non tới 21, không bàn solo), **chỉ cho cổng đời B**: client 7994 (`ktek_rng_7994`) trên cửa cc30. Có trên mọi database, đóng (V721); dây 7994 đã nối (X4), chạy ở cả Hitclub và Go88; khách/bot tắt (nợ). | 2422 | [cong/go88/HOP-DONG-XI-DACH](cong/go88/HOP-DONG-XI-DACH.md) | [cong/THIET-KE-XI-DACH-DOI-B](cong/THIET-KE-XI-DACH-DOI-B.md) · [XI-HOANG-GIA](THIET-KE-XI-HOANG-GIA.md) (luật chung của họ) | |

### 3.3 Slot, game một người, Bắn Cá

| Game | gid | Hợp đồng dây | Thiết kế | Hướng dẫn thử |
|---|---|---|---|---|
| Mini Slot — Mini Poker · Kim Cương · Dragon Ball | 199 · 202 · 219 | [MINI-SLOT](HOP-DONG-MINI-SLOT.md) | [MINI-SLOT](THIET-KE-MINI-SLOT.md) | |
| Kim Cương AnyTwo — bản Hitclub/Go88, **chỉ cho cổng đời B**: client gửi 202, dây đời B ánh xạ sang 2202. Có trên mọi database, đóng; dây Sunwin không phát. | 2202 | [go88/MINI-SLOT](cong/go88/HOP-DONG-MINI-SLOT.md) | [go88/SOCKET-MINI](cong/go88/THIET-KE-SOCKET-MINI.md) | |
| Slot lớn — Thần Tài · Thủy Cung · Hải Tặc · Avenger | 204 · 205 · 217 · 218 | [SLOT-LON](HOP-DONG-SLOT-LON.md) | [SLOT-LON](THIET-KE-SLOT-LON.md) | |
| Thần Tài WildPops — bản Hitclub/Go88 (Wild thay cả Jackpot; 5 Wild 8.000 hoặc hũ), **chỉ cho cổng đời B**: client gửi 204; dây đời B chưa nối (làn Phương ngữ cổng). Có trên mọi database, đóng; dây Sunwin không phát. | 2204 | [SLOT-LON](HOP-DONG-SLOT-LON.md) (dây Sunwin) | [SO-LUAT-NHOM-A §22](cong/SO-LUAT-NHOM-A.md) | |
| Slot cc30 — Na Tra · Ông Đồ | 421 · 418 | [SLOT-CC30](HOP-DONG-SLOT-CC30.md) | [SLOT-CC30](THIET-KE-SLOT-CC30.md) | [NATRA](huong-dan-thu/HUONG-DAN-THU-NATRA.md) · [ONGDO](huong-dan-thu/HUONG-DAN-THU-ONGDO.md) |
| Slot cc30 respin — Bí Ngô Ma Quái · Frankenstein · Momotaro | 429 · 433 · 432 | [SLOT-CC30-RESPIN](HOP-DONG-SLOT-CC30-RESPIN.md) | [SLOT-CC30-RESPIN](THIET-KE-SLOT-CC30-RESPIN.md) | [BI-NGO](huong-dan-thu/HUONG-DAN-THU-BI-NGO.md) · [FRANKENSTEIN](huong-dan-thu/HUONG-DAN-THU-FRANKENSTEIN.md) · [MOMOTARO](huong-dan-thu/HUONG-DAN-THU-MOMOTARO.md) |
| Slot cc30 ways — Lân Sinh Phú Quý · Tây Du | 330 · 412 | [SLOT-CC30-WAYS](HOP-DONG-SLOT-CC30-WAYS.md) | [SLOT-CC30-WAYS](THIET-KE-SLOT-CC30-WAYS.md) | [LAN-SINH](huong-dan-thu/HUONG-DAN-THU-LAN-SINH.md) · [TAY-DU](huong-dan-thu/HUONG-DAN-THU-TAY-DU.md) |
| Slot cc30 cascade — Tứ Thần Thú · Santa Hậu Đậu | 411 · 431 | [SLOT-CC30-CASCADE](HOP-DONG-SLOT-CC30-CASCADE.md) | [SLOT-CC30-CASCADE](THIET-KE-SLOT-CC30-CASCADE.md) | [TU-THAN-THU](huong-dan-thu/HUONG-DAN-THU-TU-THAN-THU.md) · [SANTA](huong-dan-thu/HUONG-DAN-THU-SANTA.md) |
| Lộc Mã Như Ý | 333 | [LOC-MA-NHU-Y](HOP-DONG-LOC-MA-NHU-Y.md) | [LOC-MA-NHU-Y](THIET-KE-LOC-MA-NHU-Y.md) | [LOC-MA-NHU-Y](huong-dan-thu/HUONG-DAN-THU-LOC-MA-NHU-Y.md) |
| Trên Dưới (Cao Thấp) | 206 | [TREN-DUOI](HOP-DONG-TREN-DUOI.md) | [TREN-DUOI](THIET-KE-TREN-DUOI.md) | |
| Bắn Cá | 400 | [BAN-CA](HOP-DONG-BAN-CA.md) | [BAN-CA](THIET-KE-BAN-CA.md) | [BAN-CA](huong-dan-thu/HUONG-DAN-THU-BAN-CA.md) |
| Bắn Cá Hải Thần — bản đời B (`ktek_fish_1999`), **chỉ cho cổng đời B**. Có trên mọi database, đóng; phòng 1 và 3 (bản sao của 400), phòng 4 chưa có; tiền dùng chung lõi Bắn Cá (B2a), dây đời B chưa làm (B3). | 2400 | [go88/BAN-CA](cong/go88/HOP-DONG-BAN-CA.md) | V590 (`BanCaVersions`, `BanCaSessionStore`) | |

### 3.4 Game Live (kết quả lấy từ nguồn live; lớp tiền chung — mục 2.5)

| Game | gid | Hợp đồng dây | Thiết kế | Hướng dẫn thử |
|---|---|---|---|---|
| Tài Xỉu Live | 305 | [TAI-XIU-LIVE](HOP-DONG-TAI-XIU-LIVE.md) | [TAI-XIU-LIVE](THIET-KE-TAI-XIU-LIVE.md) | [TAI-XIU-LIVE](huong-dan-thu/HUONG-DAN-THU-TAI-XIU-LIVE.md) |
| Xóc Đĩa Live | 306 | [XOC-DIA-LIVE](HOP-DONG-XOC-DIA-LIVE.md) | [XOC-DIA-LIVE](THIET-KE-XOC-DIA-LIVE.md) | [XOC-DIA-LIVE](huong-dan-thu/HUONG-DAN-THU-XOC-DIA-LIVE.md) |
| Bầu Cua Live | 323 | [BAU-CUA-LIVE](HOP-DONG-BAU-CUA-LIVE.md) | [BAU-CUA-LIVE](THIET-KE-BAU-CUA-LIVE.md) | [BAU-CUA-LIVE](huong-dan-thu/HUONG-DAN-THU-BAU-CUA-LIVE.md) |
| Rồng Hổ Live | 320 | [RONG-HO-LIVE](HOP-DONG-RONG-HO-LIVE.md) | [RONG-HO-LIVE](THIET-KE-RONG-HO-LIVE.md) | [RONG-HO-LIVE](huong-dan-thu/HUONG-DAN-THU-RONG-HO-LIVE.md) |
| Sicbo Live | 322 | [SICBO-LIVE](HOP-DONG-SICBO-LIVE.md) | [SICBO-LIVE](THIET-KE-SICBO-LIVE.md) | [SICBO-LIVE](huong-dan-thu/HUONG-DAN-THU-SICBO-LIVE.md) |
| Baccarat Live | 324 | [BACCARAT-LIVE](HOP-DONG-BACCARAT-LIVE.md) | [BACCARAT-LIVE](THIET-KE-BACCARAT-LIVE.md) | [BACCARAT-LIVE](huong-dan-thu/HUONG-DAN-THU-BACCARAT-LIVE.md) |
| Baccarat Long Bảo | 328 | [BACCARAT-LONG-BAO](HOP-DONG-BACCARAT-LONG-BAO.md) | [BACCARAT-LONG-BAO](THIET-KE-BACCARAT-LONG-BAO.md) | [BACCARAT-LONG-BAO](huong-dan-thu/HUONG-DAN-THU-BACCARAT-LONG-BAO.md) |
| Tài Xỉu Jackpot | 327 | [TAI-XIU-JACKPOT](HOP-DONG-TAI-XIU-JACKPOT.md) | [TAI-XIU-JACKPOT](THIET-KE-TAI-XIU-JACKPOT.md) | [TAI-XIU-JACKPOT](huong-dan-thu/HUONG-DAN-THU-TAI-XIU-JACKPOT.md) |
| Xóc Đĩa C5 — Techplay · Jackpot | 321 · 329 | [XOC-DIA-C5](HOP-DONG-XOC-DIA-C5.md) | [XOC-DIA-C5](THIET-KE-XOC-DIA-C5.md) | [XOC-DIA-C5](huong-dan-thu/HUONG-DAN-THU-XOC-DIA-C5.md) |
| Roulette C5 | 435 | [ROULETTE-C5](HOP-DONG-ROULETTE-C5.md) | [ROULETTE-C5](THIET-KE-ROULETTE-C5.md) | [ROULETTE-C5](huong-dan-thu/HUONG-DAN-THU-ROULETTE-C5.md) |
| Volta — Bóng Đá Ảo · Volta S | 313 · 325 | [VOLTA](HOP-DONG-VOLTA.md) | [VOLTA](THIET-KE-VOLTA.md) | [VOLTA](huong-dan-thu/HUONG-DAN-THU-VOLTA.md) · [VOLTA-S](huong-dan-thu/HUONG-DAN-THU-VOLTA-S.md) |
| Tài Xỉu Live · Xóc Đĩa Live — bản Hitclub/Go88 (ván từ nguồn live HITCLUB), **chỉ cho cổng đời B**: client 10110 / 10109 (`vgmn_110` / `vgmn_109`). Có trên mọi database, đóng (V587); luật, nguồn, dây, hũ chưa làm. | 2305 · 2306 | (chưa có) | [THIET-KE-LIVE-DOI-B](cong/THIET-KE-LIVE-DOI-B.md) | |

Không có trong danh mục: Ba Cây — client Sunwin không có game này; luật còn ở `../_ke-thua/CardGame-rules/`.

## 4. Thư mục con

| Thư mục | Nội dung |
|---|---|
| [`cong/`](cong/README.md) | Nhiều cổng: tài liệu chung, mỗi cổng một thư mục |
| `huong-dan-thu/` | Hướng dẫn chủ dự án thử từng game (cột "Hướng dẫn thử" ở mục 3) |
| `nhat-ky/` | Nhật ký các tháng đã qua, mỗi tháng một tệp |
| `soat/` | Biên bản soát đối kháng của P5, P6 |
| `lich-su/` | Tệp hết vai trò: bàn giao cũ, trinh sát socket Dual, thiết kế đám đông Sicbo cũ; `BACKUPMEMORY/` là bản chụp memory của agent đời trước |
