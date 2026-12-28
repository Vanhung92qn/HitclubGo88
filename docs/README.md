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
| Tài Xỉu MD5 — bản Hitclub/Go88 (nhà cái trả từ vốn nhà cái, không quỹ từ V770; trả 1,98, md5 công bố trước cược), **chỉ cho cổng đời B**: client gửi gid 101. Có trên mọi database, đóng; tiền xong (M1), dây đời B chưa làm (M3). | 2100 | [go88/TAI-XIU-MD5](cong/go88/HOP-DONG-TAI-XIU-MD5.md) (bản nháp M2) | V581 (`TaiXiuMd5RoundStore`; `HouseFundStore` tới V770), V770 | |
| Bầu Cua Bonus — bản Hitclub/Go88 (mỗi ván rút ô thưởng lúc đóng cược, trả 1 + `pm` khi con ra đúng `mc` viên), **chỉ cho cổng đời B**: client gửi gid 97 (`vgmn_97`). Có trên mọi database, đóng (V710), mở ở hai cổng 27/12/2026; mỗi ván hai ô, RTP 97 %. | 3012 | [go88/BAU-CUA-BONUS](cong/go88/HOP-DONG-BAU-CUA-BONUS.md) (bản nháp) | [BAU-CUA](THIET-KE-BAU-CUA.md) (họ) · V710 (`BauCuaRoundStore.Bonus`) | |
| Bầu Cua Mini — bản Hitclub/Go88 trên dây **cc30 Ktek** (`ktmn_5998`), một ván chung không bàn không ghế; sáu cửa 1..6, bảng trả cổ điển 2×/3×/4× (RTP 199/216), hũ Đại Lộc một quỹ chỉ admin nổ, số may mắn sáu chữ số bốc mỗi ván. Đóng (V910 + V911). | 4012 | [go88/BAU-CUA-MINI](cong/go88/HOP-DONG-BAU-CUA-MINI.md) | [BAU-CUA](THIET-KE-BAU-CUA.md) (họ) · [HU](THIET-KE-HU.md) | |
| Bầu Cua FourReels — bản Hitclub/Go88 (mini-slot bốn ô; hũ nổ khi bốn ô trùng một con, chia suất với người thật cược cửa đó), **chỉ cho cổng đời B**: client gửi gid 14. Có trên mọi database, đóng (V640 + V641); host, dây đời B và admin xong 16/12 (làn #3 đợt 3), chưa e2e qua dây; mở công tắc và khoá hũ: chủ duyệt. | 2012 | [BAU-CUA](HOP-DONG-BAU-CUA.md) (dây Sunwin) · [go88/BAU-CUA](cong/go88/HOP-DONG-BAU-CUA.md) | [BAU-CUA](THIET-KE-BAU-CUA.md) · [HU](THIET-KE-HU.md) | |
| Xóc Đĩa SevenGates — bản Hitclub/Go88 (bàn cố định của bản thường, 7 cửa có Sấp Đôi; không MD5, không hũ), **chỉ cho cổng đời B**: client gửi 9. Có trên mọi database, đóng (V585); host và dây đời B đã nối 16/12 (e2e qua dây PASS hai cổng), lead mở sau deploy; dây Sunwin không phát. | 2009 | [XOC-DIA](HOP-DONG-XOC-DIA.md) (dây Sunwin) · [go88/XOC-DIA](cong/go88/HOP-DONG-XOC-DIA.md) | [XOC-DIA](THIET-KE-XOC-DIA.md) | |
| Sicbo | 407 | [SICBO](HOP-DONG-SICBO.md) · [SICBO-ADMIN](HOP-DONG-SICBO-ADMIN.md) | [SICBO](THIET-KE-SICBO.md) · [SICBO-ADMIN](THIET-KE-SICBO-ADMIN.md) | |
| Sicbo Dragon — bản Hitclub/Go88 của họ Sicbo (52 cửa, bảng trả và trần của bundle: trần bằng 1/5 của 407; một bàn đông người, vào game là ngồi bàn; MD5 ràng buộc, `key_r` là `[d1-d2-d3]`; không hũ, không cược thưởng cửa), **chỉ cho cổng đời B**: client gửi 3998 (`ktek_rng_3998`, cảnh R3998) trên cửa cc30. Có trên mọi database, đóng (V1005). | 2407 | [go88/SICBO-DRAGON](cong/go88/HOP-DONG-SICBO-DRAGON.md) | [SICBO](THIET-KE-SICBO.md) (họ) · V1005 | |
| Sicbo Super — bản Hitclub/Go88 thứ hai của họ Sicbo (52 cửa, bảng trả và trần của Dragon; **Tụ Phú Quý**: lúc đóng cược mỗi cửa có cơ hội được nâng tỉ lệ, ghi vào `game.sicbo_round_rich_gate` trong giao dịch đóng; không Thiềm Thừ, không hũ; MD5 không ngoặc), **chỉ cho cổng đời B**: client gửi 3932 (`ktek_rng_3932`, cảnh R3932) trên socket cc30. Có trên mọi database, đóng (V1009); luật thuần và kho ván xong 28/12 (phiếu 37), dây và trang chỉnh cầu chưa. | 3407 | [go88/SICBO-SUPER](cong/go88/HOP-DONG-SICBO-SUPER.md) | [SICBO](THIET-KE-SICBO.md) (họ) · [go88/SICBO-SUPER](cong/go88/THIET-KE-SICBO-SUPER.md) · V1009 | |
| Baccarat Kim Tài | 420 | [BACCARAT](HOP-DONG-BACCARAT.md) | [BACCARAT](THIET-KE-BACCARAT.md) | |
| Baccarat Classic — bản Hitclub/Go88 của họ Baccarat (5 cửa đánh số theo dây 3997; tỉ lệ lấy từ ảnh luật của bundle: Con 2 · Cái 1,95 · Hoà 10 · mỗi Đôi 16, nên chia **1 bộ bài** mỗi ván; trần 200M/60M; một bàn đông người 6 ghế, vào game là ngồi bàn; không hũ), **chỉ cho cổng đời B**: client gửi 3997 (`ktek_rng_3997`, cảnh R3997) trên cửa cc30. Có trên mọi database, đóng (V1040). | 2420 | [go88/BACCARAT-3997](cong/go88/HOP-DONG-BACCARAT-3997.md) | [BACCARAT](THIET-KE-BACCARAT.md) (họ) · V1040 | |
| Rồng Hổ Ktek — bản Hitclub/Go88 của họ Rồng Hổ trên dây **cc30 tên ngắn** (một bàn công khai 5 ghế, 19 cửa: Rồng/Hổ/Hoà, màu, lớn nhỏ, bốn chất; một bộ 52 lá, 2.652 thế; hoà hoàn nửa cược ở Rồng và Hổ; MD5 ràng buộc, chìa chèn `keyR` vào `key` tại `keyI`; không hũ; mọi số tiền trên dây là xu nguyên), **chỉ cho cổng đời B**: client gửi 3919 (`ktek_rng_3919`, cảnh R3919). Có trên mọi database, đóng (V1075). | 2507 | [go88/RONG-HO-3919](cong/go88/HOP-DONG-RONG-HO-3919.md) · [RONG-HO](HOP-DONG-RONG-HO.md) (dây Dual 507) | [RONG-HO](THIET-KE-RONG-HO.md) (họ) · V1075 | |
| Keno 2415 — bản Hitclub/Go88 (20 bi trong 80, 19 cửa theo tổng, không vé), **chỉ cho cổng đời B**: client gửi 129873 (`vgkn_1003`), REST `/keno/` + socket `/ws/keno`. Có trên mọi database, đóng (V690); host, dây, chat, trang admin, đối soát xong 16/12 (nhánh `game/keno2415`); lead giữ đóng tới khi vá client K2 phát hành; dây Sunwin không phát. | 2415 | [go88/KENO](cong/go88/HOP-DONG-KENO.md) | [go88/KENO](cong/go88/HOP-DONG-KENO.md) §13 | |
| Aviator Classic — bản Hitclub/Go88 (máy bay trơn, không lông vũ; hũ mô hình A ở mốc ×1.000, Tắt), **chỉ cho cổng đời B**: client gửi 221; dây đời B `MiniGame/aviatorPlugin` có (gói 1, 2026-12-16), sảnh `10000` + REST `vgmn_221` và admin chưa. Có trên mọi database, đóng; dây Sunwin không phát. | 2506 | [AVIATOR đời B](cong/go88/HOP-DONG-AVIATOR.md) · [AVIATOR](HOP-DONG-AVIATOR.md) (dây Sunwin) | [AVIATOR](THIET-KE-AVIATOR.md) §2 · [SO-LUAT-NHOM-A §23](cong/SO-LUAT-NHOM-A.md) | |
| Lô Đề | 302 | [LO-DE](HOP-DONG-LO-DE.md) | [LO-DE](THIET-KE-LO-DE.md) | |
| Lô Đề Siêu Tốc MD5 — bản Hitclub/Go88, bản `Md5` của họ Lô Đề (rút bảng giải và công bố md5 lúc mở kỳ; Nuôi số mua trước kỳ chưa mở), **chỉ cho cổng đời B**: client 1005 (`mn_1005`), REST `/lodestmd5`, socket `/ws/lodestmd5`. Công tắc tạo đóng (V680). | 2303 | [go88/LO-DE](cong/go88/HOP-DONG-LO-DE.md) | [LO-DE](THIET-KE-LO-DE.md) · V680 (`LoDeMd5Store`) | |
| Bát Môn — họ mới, bản Hitclub/Go88 (4 bánh × 8 cửa; trả 1 + số bánh ra cửa, ô X2 đếm 2, rút lúc đóng cược; hũ mô hình A bản 2 nổ khi 4 bánh cùng cửa), **chỉ cho cổng đời B**: client gửi `vgmn_99` (bundle `eightgates`, plugin `eightGatesPlugin`). Có trên mọi database, đóng (V750); hũ tắt. | 601 | [go88/BAT-MON](cong/go88/HOP-DONG-BAT-MON.md) | [go88/BAT-MON](cong/go88/HOP-DONG-BAT-MON.md) §8 · V750 | |
| Tam Hoa — họ mới, bản Hitclub/Go88 (một bánh 3 cửa; cửa thắng trả 2,94 lần gồm vốn; kết quả rút và cam kết SHA-256 lúc mở ván, ô dây vẫn tên `md5`; ván bị lái mang dấu `result_source`; hũ mô hình A bản 2 nổ khi admin ra lệnh), **chỉ cho cổng đời B**: client gửi `vgmn_89` (bundle `dynastywheel`, plugin `dynastyWheelPlugin`). Có trên mọi database, đóng (V790); hũ bật ở hai cổng, chỉ nổ khi admin bấm; chưa vào được từ sảnh (ô `vgmn_89` bị bỏ, chờ gói client). | 602 | [go88/TAM-HOA](cong/go88/HOP-DONG-TAM-HOA.md) | [go88/TAM-HOA](cong/go88/HOP-DONG-TAM-HOA.md) §7–§8 · V790 | |
| Plinko — họ mới, bản Hitclub/Go88 (bi rơi qua bàn đinh 8 bậc, 15 ô, hệ số 0 · 0,2 · 0,5 · 2 · 6 · 25 · 150 · 1000; bi vào ô giữa nạp thanh Lượt Quay, đầy thì quay vòng may mắn; ô BONUS mở mini game nhiều cấp có bi thưởng và hũ; "Thử Vận May" tiêu điểm đổi lấy một mini game; hũ một cái mỗi mức cược, góp 1 %, trả 95 %), **chỉ cho cổng đời B**: client gửi `vgs_270` (bundle `subgames/plinko`, plugin `plinkoPlugin`). Có trên mọi database, đóng (V890). | 608 | [go88/PLINKO](cong/go88/HOP-DONG-PLINKO.md) | [go88/PLINKO](cong/go88/HOP-DONG-PLINKO.md) §4–§9 · V890 | |
| Hắc Hồng — họ mới, bản Hitclub/Go88 (ba lá một bộ 52, chín cửa đỏ/đen/sảnh/đôi/thùng/bốn chất; hệ số theo ảnh luật in trên bàn: 2,00 · 2,00 · 28 · 5,5 · 19 · 1,68 gồm vốn; ba lá rút và cam kết SHA-256 lúc mở ván, ô dây vẫn tên `md5`; ván bị lái mang dấu `result_source`; hũ mô hình A bản 2 nổ bằng sảnh đồng chất của chất admin chọn, chỉ ở bốn cửa chất), **chỉ cho cổng đời B**: client gửi `vgmn_88` (bundle `hachong`, plugin `redBlackPlugin`). Có trên mọi database, đóng (V920); hũ bật ở hai cổng, chỉ nổ khi admin bấm. | 610 | [go88/HAC-HONG](cong/go88/HOP-DONG-HAC-HONG.md) | [go88/HAC-HONG](cong/go88/HOP-DONG-HAC-HONG.md) §7–§8 · V920 | |
| Number Game — họ mới, bản Hitclub/Go88 (3 bóng rút trong 75, mỗi bóng một cửa sổ cược riêng với bảng tỉ lệ riêng tính từ kho bóng còn lại, RTP 97 %; 6 bàn ba bản: Turbo và Live 75 bóng, Supper 1–2 75 bóng có Blue/Red, Mini 1–2 35 bóng; cửa Warrior đặt ở phân đoạn 1 và quyết toán ở phân đoạn 3), **chỉ cho cổng đời B**: client gửi 129874 (`vgnb_1002`, bundle `subgames/numbergame`), REST `/numbergame/` + socket `/ws/numbergame`. Có trên mọi database, đóng (V900). | 609 | [go88/NUMBER-GAME](cong/go88/HOP-DONG-NUMBER-GAME.md) | [go88/NUMBER-GAME](cong/go88/HOP-DONG-NUMBER-GAME.md) §8 · V900 | |
| Cò Quay Nga — họ mới, bản Hitclub/Go88 (ổ 6 buồng một viên thật, hai tay bắn đổi phiên, ai bắn trúng buồng thật thì thua; 8 cửa: màu 1:2, buồng 1:6, gồm vốn, phế 0; kết quả rút và cam kết SHA-256 lúc mở ván; hũ mô hình A bản 2 nổ khi admin ra lệnh, ba cuộn 12 hình), **chỉ cho cổng đời B**: client gửi `vgmn_98` (bundle `russianroulette`, plugin `roulettePlugin`). Có trên mọi database, đóng (V930); hũ bật ở hai cổng, chỉ nổ khi admin bấm. | 611 | [go88/CO-QUAY-NGA](cong/go88/HOP-DONG-CO-QUAY-NGA.md) | [go88/CO-QUAY-NGA](cong/go88/HOP-DONG-CO-QUAY-NGA.md) §7–§8 · V930 | |
| Long Tu — họ mới, bản Hitclub/Go88 (Xanh đấu Đỏ, mỗi bên bốn lá của một bộ 52, tổng điểm cao hơn thì thắng, bằng điểm thì hoàn cược; ba vòng cược, mỗi vòng lật thêm một lá mỗi bên và báo giá hai ô theo thế bài, trả 97 % mọi cách chơi; bài rút và cam kết SHA-256 lúc mở ván; không có hũ), **chỉ cho cổng đời B**: client gửi `vgmn_203` (bundle `longtu`, plugin `longTuPlugin`). Có trên mọi database, đóng (V940). | 612 | [go88/LONG-TU](cong/go88/HOP-DONG-LONG-TU.md) | [go88/LONG-TU](cong/go88/HOP-DONG-LONG-TU.md) §7–§8 · V940 | |

Rồng Hổ **Dual 507** không còn trong danh mục: host, dây Dual và trang admin của nó gỡ ở gói dọn 2E (V734). Luật
`Games.RongHo`, kho ván `game.rongho_*` và đường tiền của họ còn và nay nuôi bản Ktek 2507 ở trên (V1075 nới cửa lên 19 và
thêm ba ô cam kết): hợp đồng dây Dual [RONG-HO](HOP-DONG-RONG-HO.md), thiết kế [RONG-HO](THIET-KE-RONG-HO.md).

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
| Xì Dách AutoDrawTo21 — bản đời B (chống non tới 21, không bàn solo), **chỉ cho cổng đời B**: client 7994 (`ktek_rng_7994`) trên cửa cc30. Có trên mọi database, đóng (V721); dây 7994 đã nối (X4), chạy ở cả Hitclub và Go88; khách ảo ngồi cùng người chơi, chat và top ảo (V1125, §12 của thiết kế). | 2422 | [cong/go88/HOP-DONG-XI-DACH](cong/go88/HOP-DONG-XI-DACH.md) | [cong/THIET-KE-XI-DACH-DOI-B](cong/THIET-KE-XI-DACH-DOI-B.md) · [XI-HOANG-GIA](THIET-KE-XI-HOANG-GIA.md) (luật chung của họ) | |
| Catte — họ mới, không có ở Sunwin (2–6 người, 6 lá: bốn vòng tùng, vòng 5 trưng, vòng 6 xổ; ăn trắng), **chỉ cho cổng đời B**: client gửi 18 (`vgcg_18`), dây đời B ánh xạ sang 603. Có trên mọi database, đóng (V760); dây Sunwin không phát. | 603 | [go88/CATTE](cong/go88/HOP-DONG-CATTE.md) | [go88/CATTE](cong/go88/HOP-DONG-CATTE.md) §16 | |
| Cào Rùa — họ mới, không có ở Sunwin (2–9 người, 3 lá: Ba Tây > 9 > … > 0, hoà thì rút thêm; người thắng ăn tiền sàn của mọi người; J♥Q♥K♥ được nhà cái trả 3 lần cược trong chính quyết toán ván), **chỉ cho cổng đời B**: client gửi 15 (`vgcg_15`, bundle `bacay`), dây đời B ánh xạ sang 604. Có trên mọi database, đóng (V763; `card_game.house_bonus_stakes` 3); dây Sunwin không phát. | 604 | [go88/CAO-RUA](cong/go88/HOP-DONG-CAO-RUA.md) | [go88/CAO-RUA](cong/go88/HOP-DONG-CAO-RUA.md) §16, §18 | |

### 3.3 Slot, game một người, Bắn Cá

| Game | gid | Hợp đồng dây | Thiết kế | Hướng dẫn thử |
|---|---|---|---|---|
| Mini Slot — Mini Poker | 199 | [MINI-SLOT](HOP-DONG-MINI-SLOT.md) | [MINI-SLOT](THIET-KE-MINI-SLOT.md) | |
| Kim Cương AnyTwo — bản Hitclub/Go88, **chỉ cho cổng đời B**: client gửi 202, dây đời B ánh xạ sang 2202. Có trên mọi database, đóng; dây Sunwin không phát. | 2202 | [go88/MINI-SLOT](cong/go88/HOP-DONG-MINI-SLOT.md) | [go88/SOCKET-MINI](cong/go88/THIET-KE-SOCKET-MINI.md) | |
| Thần Tài WildPops — bản Hitclub/Go88 (Wild thay cả Jackpot; 5 Wild 8.000 hoặc hũ), **chỉ cho cổng đời B**: client gửi 204, dây đời B ánh xạ sang 2204. Có trên mọi database, mở ở hai cổng Hitclub và Go88; dây Sunwin không phát. | 2204 | [SLOT-LON](HOP-DONG-SLOT-LON.md) (dây Sunwin) | [SO-LUAT-NHOM-A §22](cong/SO-LUAT-NHOM-A.md) | |
| Tây Du Ký — bản Hitclub/Go88 (5×3, 20 dòng cố định, hai cuộn Wild phủ cả cuộn, FREE cũng trả dòng, vòng thưởng ba vật, không X2), **chỉ cho cổng đời B**: client gửi 218, dây đời B ánh xạ sang 606. Có trên mọi database, vào đóng (V870), mở ở hai cổng 27/12; dây Sunwin không phát. | 606 | [go88/SLOT-LON §4](cong/go88/HOP-DONG-SLOT-LON.md) | [go88/SLOT-LON §4.1](cong/go88/HOP-DONG-SLOT-LON.md) | |
| Mèo Tài Lộc — họ máy mới, không có ở Sunwin (lưới 6×5 rơi tầng/tumble, trả theo **số lượng** ký hiệu giống nhau ≥ 8, không có dòng; 4 SCATTER ⇒ 10 lượt miễn phí có hệ số ×2–×4, 4 JACKPOT ⇒ nổ hũ), **chỉ cho cổng đời B**: client gửi 224 (`vgmn_224`, bundle `subgames/slotcandy`), dây đời B ánh xạ sang 605. Có trên mọi database, đóng (V860); dây Sunwin không phát. | 605 | [SLOT-LON §6](cong/go88/HOP-DONG-SLOT-LON.md) | [SLOT-LON §6.9](cong/go88/HOP-DONG-SLOT-LON.md) (trọng số, trần tumble, RTP đo được) | |
| The Witcher — slot Ktek đầu tiên của dòng (`kts_9985` trên cửa cc30, biến thể A: tên ô dài), **chỉ cho cổng đời B**. 243 cách thắng, 8 vòng miễn phí với vạch phép, một hũ "Săn Tiền Thưởng" nổ bằng 5 song kiếm; RTP 95,12 %. Có trên mọi database, đóng (V960); dựng lại ngăn xếp slot cc30 mà gói dọn 2C đã bỏ. | 620 | [go88/WITCHER](cong/go88/HOP-DONG-WITCHER.md) | [go88/SLOT-WITCHER](cong/go88/THIET-KE-SLOT-WITCHER.md) · [go88/KHAO-SAT-KTEK](cong/go88/KHAO-SAT-KTEK.md) | |
| Hắc Thoại Ngộ Không — slot Ktek thứ hai của dòng (`kts_9831` trên cửa cc30, biến thể B: tên ô ngắn, thân phẳng), **chỉ cho cổng đời B**. 1.024 cách thắng trên 5×4, nổ dây chuyền, vòng miễn phí diệt lần lượt sáu Yêu Vương, nhiệm vụ ẩn Nhị Lang Thần, một hũ GRAND **mỗi mức cược** nổ khi đủ sáu. Có trên mọi database, tạo đóng (V1001); mở trên cổng thật cùng bản client `*-2812c`. | 621 | [go88/NGO-KHONG](cong/go88/HOP-DONG-NGO-KHONG.md) | [go88/SLOT-NGO-KHONG](cong/go88/THIET-KE-SLOT-NGO-KHONG.md) · [go88/KHAO-SAT-KTEK](cong/go88/KHAO-SAT-KTEK.md) | |
| Linh Châu Ất Tỵ — slot Ktek biến thể B của dòng (`kts_9848` trên cửa cc30: tên ô ngắn, thân phẳng, như 621), **chỉ cho cổng đời B**. 5×3 trên 20 đường cố định, viên Linh Châu ba bậc cho mỗi lượt quay trả tiền một hệ số ×2/×5/×10 và mở 8 lượt miễn phí (trong vòng, hai–ba hệ số **cộng lại**, nâng cấp lên bốn sau lượt có Wild mà không thắng), ba cây phát tài ở cuộn 2–4 nổ hũ GRAND **của mức cược**; RTP 95,26 %. Có trên mọi database, tạo đóng (V1020); mở trên cổng thật cùng bản client `*-2812c`. | 623 | [go88/LINH-CHAU](cong/go88/HOP-DONG-LINH-CHAU.md) | [go88/SLOT-LINH-CHAU](cong/go88/THIET-KE-SLOT-LINH-CHAU.md) · [go88/KHAO-SAT-KTEK](cong/go88/KHAO-SAT-KTEK.md) | |
| Sắc Xuân Chợ Tết — slot Ktek của dòng (`kts_9906` trên cửa cc30, biến thể B: tên ô ngắn, thân phẳng), **chỉ cho cổng đời B**. Lưới hình thoi **sáu cuộn** `[2,3,4,4,3,2]` (18 ô), All Ways trả từ **cả hai đầu** và cộng lại; hai linh vật (mèo nuốt bao lì xì bên trái, hổ nuốt túi vàng bên phải) nâng hai hệ số nhân riêng — ván thường mỗi bên tới ×5, vòng miễn phí mở ở ×2 và lên tới ×20 — chỉ đếm ký hiệu **vừa rơi**; nổ dây chuyền, 10 vòng miễn phí (mỗi Scatter trong vòng thêm 1 lượt), một hũ GRAND **mỗi mức** trong **bảy** mức cược, nổ bằng 3 ký hiệu hũ trong vòng miễn phí; RTP 94,72 %. Có trên mọi database, tạo đóng (V1015); mở trên cổng thật cùng bản client `*-2812c`. | 622 | [go88/SAC-XUAN-CHO-TET](cong/go88/HOP-DONG-SAC-XUAN-CHO-TET.md) | [go88/SLOT-SAC-XUAN-CHO-TET](cong/go88/THIET-KE-SLOT-SAC-XUAN-CHO-TET.md) · [go88/KHAO-SAT-KTEK](cong/go88/KHAO-SAT-KTEK.md) | |
| Ăn Khế Trả Vàng — slot Ktek thứ hai của dòng (`kts_9998` trên cửa cc30, biến thể A), **chỉ cho cổng đời B**. 243 cách thắng, vòng miễn phí **có chọn cửa** (trắng 37 lượt ×2–×4, vàng 20 ×4–×6, đỏ 12 ×6–×8, ba cửa ngang giá), mini pick 12 đồng xu ăn một trong bốn hũ Mini/Minor/Major/Grand; khoá hũ theo **tổng cược / 250** nên mỗi mức cược có bốn quỹ riêng (20 quỹ). RTP 95,32 % ở mọi mức cược. Có trên mọi database, tạo đóng (V1025); mở trên cổng thật cùng bản client `*-2812c`. | 624 | [go88/AN-KHE-TRA-VANG](cong/go88/HOP-DONG-AN-KHE-TRA-VANG.md) | [go88/SLOT-AN-KHE-TRA-VANG](cong/go88/THIET-KE-SLOT-AN-KHE-TRA-VANG.md) · [go88/KHAO-SAT-KTEK](cong/go88/KHAO-SAT-KTEK.md) | |
| Sơn Tinh Thuỷ Tinh — slot Ktek thứ ba của dòng (`kts_9999` trên cửa cc30, biến thể A: tên ô dài, cảnh `g9999b`), **chỉ cho cổng đời B**. 5×3 trên 20 dòng cố định, Wild lớn phủ cả cuộn 2 và 4, vòng quay miễn phí do Scatter mở (nổ lại được), mini game 15 rương do Bonus mở, một hũ nổ bằng 5 Wild trên một dòng thắng; RTP 95,10 %. Có trên mọi database, đóng (V1030). | 625 | [go88/SON-TINH-THUY-TINH](cong/go88/HOP-DONG-SON-TINH-THUY-TINH.md) | [go88/SLOT-SON-TINH-THUY-TINH](cong/go88/THIET-KE-SLOT-SON-TINH-THUY-TINH.md) · [go88/KHAO-SAT-KTEK](cong/go88/KHAO-SAT-KTEK.md) | |
| Ngũ Long — slot Ktek thứ hai của dòng (`kts_9987` trên cửa cc30, biến thể A), **chỉ cho cổng đời B**. 243 cách thắng (576 ở vòng miễn phí, lưới 3-4-4-4-3), bảy con rồng người chơi tự chọn cho vòng miễn phí (6–25 lượt, hệ số tới ×40), **mười** quỹ hũ khoá theo bậc cược **thêm**; RTP 95,06 %. Có trên mọi database, đóng (V1035). | 627 | [go88/NGU-LONG](cong/go88/HOP-DONG-NGU-LONG.md) | [go88/SLOT-NGU-LONG](cong/go88/THIET-KE-SLOT-NGU-LONG.md) · [go88/KHAO-SAT-KTEK](cong/go88/KHAO-SAT-KTEK.md) | |
| Kho Báu Tứ Linh — slot Ktek của phiếu 44 (`kts_9991` trên cửa cc30, biến thể A), **chỉ cho cổng đời B**. 243 cách thắng trên 5×3, cược thêm **mua linh vật bản vàng** (8/18/38/68/88 xu một vòng), sáu Scatter mở **lựa chọn** giữa FREE GAME 8 lượt (ngọc xanh vừa là Wild vừa trả cả phần Scatter) và TOP UP 6 lượt (bàn dính, ngọc vàng lấy cả bàn), bát vàng 12 hũ do Wild mở, **32 quỹ** hũ khoá theo bậc cược; RTP 95 % ở cả năm bậc mua. Có trên mọi database, tạo đóng (V1045); mở trên cổng thật cùng bản client `*-2812c`. | 628 | [go88/KHO-BAU-TU-LINH](cong/go88/HOP-DONG-KHO-BAU-TU-LINH.md) | [go88/SLOT-KHO-BAU-TU-LINH](cong/go88/THIET-KE-SLOT-KHO-BAU-TU-LINH.md) · [go88/KHAO-SAT-KTEK](cong/go88/KHAO-SAT-KTEK.md) | |
| Cung Hỷ Phát Tài — slot Ktek của phiếu 45 (`kts_9968` trên cửa cc30, biến thể A: tên ô dài, cảnh `g9968`), **chỉ cho cổng đời B**. Bàn 5×3 trên **50 dòng** cố định; Wild và Chiêng chỉ rơi theo dây trọn ba ô (vòng thường chỉ cuộn 1-3-5, vòng miễn phí cả năm); **thanh thưởng năm ô** mà Chiêng thu được — tiền (×1–×5 ở vòng miễn phí), 10 lượt miễn phí, hoặc một vòng quay hũ. Hai ô hũ của thanh bị khoá ở vòng thường nên **chỉ vòng miễn phí mới nổ hũ được**; **24 quỹ** (4 bậc × 6 mức cược). RTP 94,99 % kể cả hũ, như nhau ở mọi mức. Có trên mọi database, đóng (V1050). | 629 | [go88/CUNG-HY-PHAT-TAI](cong/go88/HOP-DONG-CUNG-HY-PHAT-TAI.md) | [go88/SLOT-CUNG-HY-PHAT-TAI](cong/go88/THIET-KE-SLOT-CUNG-HY-PHAT-TAI.md) · [go88/KHAO-SAT-KTEK](cong/go88/KHAO-SAT-KTEK.md) | |
| Bí Mật Cleopatra — slot Ktek của dòng (`kts_9988` trên cửa cc30, biến thể A), **chỉ cho cổng đời B**. Bàn 5×3, **243 cách**, năm mức cược; 10 vòng miễn phí với hệ số nhân tăng 1 mỗi lượt và Wild chỉ ở đó, bàn bonus giữ-và-quay của con Bọ với Thần RA gom, một hũ GRAND mỗi mức nổ khi Wild đủ 5 cuộn trong vòng miễn phí, và **gamble 5 lượt** — mỗi lượt một phiên trọn vẹn, trả 100 %; RTP 95,12 %. Có trên mọi database, đóng (V1056). | 630 | [go88/BI-MAT-CLEOPATRA](cong/go88/HOP-DONG-BI-MAT-CLEOPATRA.md) | [go88/SLOT-BI-MAT-CLEOPATRA](cong/go88/THIET-KE-SLOT-BI-MAT-CLEOPATRA.md) · [go88/KHAO-SAT-KTEK](cong/go88/KHAO-SAT-KTEK.md) | |
| Nhịp Điệu Sân Cỏ — slot Ktek v3 của dòng (`kts_9710` trên cửa cc30, biến thể C: tên ô ngắn, thân phẳng), **chỉ cho cổng đời B**. Bàn 5×4, 20 đường cố định, ba Linh Vật phủ cả cuộn (hệ số ×2–×7 · cược thưởng ×1–×7 · 1–5 Wild phụ), thanh 5 điểm góp bằng Scatter, 7 vòng miễn phí, một hũ GRAND mỗi mức cược nổ khi ba Linh Vật cùng đứng bậc 3; RTP 95,13 %. Có trên mọi database, đóng (V1060). | 631 | [go88/NHIP-DIEU-SAN-CO](cong/go88/HOP-DONG-NHIP-DIEU-SAN-CO.md) | [go88/SLOT-NHIP-DIEU-SAN-CO](cong/go88/THIET-KE-SLOT-NHIP-DIEU-SAN-CO.md) · [go88/KHAO-SAT-KTEK](cong/go88/KHAO-SAT-KTEK.md) | |
| Thỏ Ngố ("Bánh Vàng Của Thỏ Ngố") — slot Ktek v3 thứ hai của dòng (`kts_9697` trên cửa cc30, biến thể C), **chỉ cho cổng đời B**. Bàn 5×4, 25 đường, bốn loại bánh trung thu rơi xuống làm wild (Thập Cẩm thưởng nóng 0,5× tổng cược · Khoai Môn +1 lượt giữ · Matcha hệ số ×2 · Tuyết không hiệu ứng); đủ bốn bánh một hộp quà thì cuộn thành Cột WILD, 6 lượt miễn phí từ 3 Scatter, một hũ GRAND mỗi mức cược nổ qua Hộp May Mắn trong vòng miễn phí (cột đó ×10); trần ván ×10.000 tổng cược, không tính hũ; RTP 95,09 %. Có trên mọi database, tạo đóng (V1065); mở trên cổng thật cùng bản client `*-2812c`. | 632 | [go88/THO-NGO](cong/go88/HOP-DONG-THO-NGO.md) | [go88/SLOT-THO-NGO](cong/go88/THIET-KE-SLOT-THO-NGO.md) · [go88/KHAO-SAT-KTEK](cong/go88/KHAO-SAT-KTEK.md) | |
| Khủng Long — slot Ktek v3 của dòng (`kts_9809` trên cửa cc30, biến thể C), **chỉ cho cổng đời B**. Bàn vuông 5×5 lớn dần tới 7×7, bốn con khủng long ăn thức ăn cùng màu rồi ô trên rơi xuống (thác), thức ăn lên ba cấp, thanh hoa 30 điểm rải ba biểu tượng đặc biệt, 5 vòng miễn phí cho mỗi 3 Scatter, hệ số nhân `M-<n>` trả theo tổng cược; **bản đầu của họ cc30 KHÔNG có hũ**; RTP 95 %. Có trên mọi database, đóng (V1070). | 633 | [go88/KHUNG-LONG](cong/go88/HOP-DONG-KHUNG-LONG.md) | [go88/SLOT-KHUNG-LONG](cong/go88/THIET-KE-SLOT-KHUNG-LONG.md) · [go88/KHAO-SAT-KTEK](cong/go88/KHAO-SAT-KTEK.md) | |
| Sư Tử Hộ Vệ — slot Ktek v3 của dòng (`kts_9775` trên cửa cc30, biến thể C: tên ô ngắn, thân phẳng), **chỉ cho cổng đời B**. Dây luôn 6 cuộn × 8 hàng nhưng người chơi thấy 4 hàng dưới ở lượt trả tiền; lượt nào trả tiền thì được một lượt quay lại, bàn cao thêm một hàng và thêm 15 đường (40 → 100). Các cuộn kề nhau nhập thành khối GigaBlox mang một ký hiệu; Wild chỉ do sư tử biến đổi, không có trên vòng quay. 5 Scatter mở vòng miễn phí dài bằng số Scatter đã gom, hệ số bảng ×2 ×3 ×5 ×10 theo số gom được và nhân theo TỪNG đường; Scatter thứ 20 đổ GRAND. 13 mức cược, mỗi mức một quỹ GRAND mầm 1.000 lần tiền cược. Nút **mua vòng miễn phí** giá 9 lượt thường (bậc phụ `1`, `bId` "41"), mua đúng vòng game vẫn tự mở. RTP 95,16 %, lượt mua 95,0 %. Có trên mọi database, đóng (V1081). | 634 | [go88/SU-TU-HO-VE](cong/go88/HOP-DONG-SU-TU-HO-VE.md) | [go88/SLOT-SU-TU-HO-VE](cong/go88/THIET-KE-SLOT-SU-TU-HO-VE.md) · [go88/KHAO-SAT-KTEK](cong/go88/KHAO-SAT-KTEK.md) | |
| Kho Báu Aztec — slot **cửa C6** đầu tiên của dòng (`gps_aztec`: REST `/c6/slots/*` + socket Centrifuge `/c6/connection/ws`, KHÔNG phải cc30), **chỉ cho cổng đời B**. Bàn 6 cuộn × 5 hàng cộng hàng trên 4 ô trên cuộn 2–5, ăn theo **cách** (2.025 → 32.400 cách), ký hiệu thắng nổ rồi ô trên rơi xuống (tầng rơi) tới khi hết thắng. Hộp bạc cao 2–4 ô tham gia một lần thắng thì thành hộp vàng mang ký hiệu ngẫu nhiên, hộp vàng thì thành Wild, Wild trong hộp vàng mà thắng thì **vỡ**. Hệ số nhân +1 mỗi lần thắng ở vòng thường (về ×1 mỗi vòng quay), +2 và **giữ cả vòng** ở vòng miễn phí; 4 Scatter = 10 vòng miễn phí, +2 mỗi Scatter thừa, nổ lại được. Nút **mua vòng miễn phí** giá đúng 50 lần cược. Không có hũ. RTP 95,1 % (thường) và 95,3 % (mua). Có trên mọi database, tạo đóng (V1105); mở trên cổng thật cùng bản client `*-2812c`. | 635 | [go88/AZTEC](cong/go88/HOP-DONG-AZTEC.md) | [go88/SLOT-AZTEC](cong/go88/THIET-KE-SLOT-AZTEC.md) | |
| Trên Dưới (Cao Thấp) | 206 | [TREN-DUOI](HOP-DONG-TREN-DUOI.md) | [TREN-DUOI](THIET-KE-TREN-DUOI.md) | |
| Đào Vàng — bản Hitclub/Go88 (20 hòn đá, người chơi chọn 1–15 bom; phiên một người, ký quỹ giữ đúng tiền cược tới khi nhận hoặc nổ bom), **chỉ cho cổng đời B**: client gửi 230 (`MINE_SWEEPER` trong `GameDefine.ts`), dây đời B `MiniGame/goalMachinePlugin`. Có trên mọi database, đóng; dây Sunwin không phát. | 607 | [go88/DAO-VANG](cong/go88/HOP-DONG-DAO-VANG.md) | bảng trả `Games.DaoVang/Paytable.cs` (hợp đồng §3), V880 | |
| Bắn Cá | 400 | [BAN-CA](HOP-DONG-BAN-CA.md) | [BAN-CA](THIET-KE-BAN-CA.md) | [BAN-CA](huong-dan-thu/HUONG-DAN-THU-BAN-CA.md) |
| Bắn Cá Hải Thần — bản đời B (`ktek_fish_1999`), **chỉ cho cổng đời B**. Có trên mọi database, đóng; phòng 1 và 3 (bản sao của 400), phòng 4 chưa có; tiền dùng chung lõi Bắn Cá (B2a), dây đời B chưa làm (B3). | 2400 | [go88/BAN-CA](cong/go88/HOP-DONG-BAN-CA.md) | V590 (`BanCaVersions`, `BanCaSessionStore`) | |

Luật thuần giữ lại mà không còn game (gói dọn 2C, V732; kế hoạch dọn mục 10): Na Tra (`Games.Slots/NaTra`, Jackpot Pick) và Avenger (`Games.Slots/Avenger`, Sáu viên đá) — chỉ còn luật và bài test luật, không công tắc, không dây. Thiết kế: [SLOT-CC30](THIET-KE-SLOT-CC30.md) (hợp đồng dây cũ: [SLOT-CC30](HOP-DONG-SLOT-CC30.md)) · [SLOT-LON](THIET-KE-SLOT-LON.md) (cũng là nền của Thần Tài WildPops).

### 3.4 Game Live (kết quả lấy từ nguồn live; lớp tiền chung — mục 2.5)

| Game | gid | Hợp đồng dây | Thiết kế | Hướng dẫn thử |
|---|---|---|---|---|
| Bầu Cua Live | 323 | [BAU-CUA-LIVE](HOP-DONG-BAU-CUA-LIVE.md) | [BAU-CUA-LIVE](THIET-KE-BAU-CUA-LIVE.md) | [BAU-CUA-LIVE](huong-dan-thu/HUONG-DAN-THU-BAU-CUA-LIVE.md) |
| Rồng Hổ Live | 320 | [RONG-HO-LIVE](HOP-DONG-RONG-HO-LIVE.md) | [RONG-HO-LIVE](THIET-KE-RONG-HO-LIVE.md) | [RONG-HO-LIVE](huong-dan-thu/HUONG-DAN-THU-RONG-HO-LIVE.md) |
| Sicbo Live | 322 | [SICBO-LIVE](HOP-DONG-SICBO-LIVE.md) | [SICBO-LIVE](THIET-KE-SICBO-LIVE.md) | [SICBO-LIVE](huong-dan-thu/HUONG-DAN-THU-SICBO-LIVE.md) |
| Baccarat Live | 324 | [BACCARAT-LIVE](HOP-DONG-BACCARAT-LIVE.md) | [BACCARAT-LIVE](THIET-KE-BACCARAT-LIVE.md) | [BACCARAT-LIVE](huong-dan-thu/HUONG-DAN-THU-BACCARAT-LIVE.md) |
| Baccarat Long Bảo | 328 | [BACCARAT-LONG-BAO](HOP-DONG-BACCARAT-LONG-BAO.md) | [BACCARAT-LONG-BAO](THIET-KE-BACCARAT-LONG-BAO.md) | [BACCARAT-LONG-BAO](huong-dan-thu/HUONG-DAN-THU-BACCARAT-LONG-BAO.md) |
| Tài Xỉu Jackpot | 327 | [TAI-XIU-JACKPOT](HOP-DONG-TAI-XIU-JACKPOT.md) | [TAI-XIU-JACKPOT](THIET-KE-TAI-XIU-JACKPOT.md) | [TAI-XIU-JACKPOT](huong-dan-thu/HUONG-DAN-THU-TAI-XIU-JACKPOT.md) |
| Xóc Đĩa C5 — Techplay | 321 | [XOC-DIA-C5](HOP-DONG-XOC-DIA-C5.md) | [XOC-DIA-C5](THIET-KE-XOC-DIA-C5.md) | [XOC-DIA-C5](huong-dan-thu/HUONG-DAN-THU-XOC-DIA-C5.md) |
| Roulette C5 | 435 | [ROULETTE-C5](HOP-DONG-ROULETTE-C5.md) | [ROULETTE-C5](THIET-KE-ROULETTE-C5.md) | [ROULETTE-C5](huong-dan-thu/HUONG-DAN-THU-ROULETTE-C5.md) |
| Volta — Bóng Đá Ảo | 313 | [VOLTA](HOP-DONG-VOLTA.md) | [VOLTA](THIET-KE-VOLTA.md) | [VOLTA](huong-dan-thu/HUONG-DAN-THU-VOLTA.md) |
| Tài Xỉu Live · Xóc Đĩa Live — bản Hitclub/Go88 (ván từ nguồn live HITCLUB), **chỉ cho cổng đời B**: client 10110 / 10109 (`vgmn_110` / `vgmn_109`). Mở ở hai cổng từ 26/12/2026; hũ của cổng (V811); chưa có hình dealer. | 2305 · 2306 | [HOP-DONG-LIVE](cong/go88/HOP-DONG-LIVE.md) | [THIET-KE-LIVE-DOI-B](cong/THIET-KE-LIVE-DOI-B.md) | |

Không có trong danh mục: Ba Cây — client Sunwin không có game này; luật còn ở `../_ke-thua/CardGame-rules/`.

## 4. Thư mục con

| Thư mục | Nội dung |
|---|---|
| [`cong/`](cong/README.md) | Nhiều cổng: tài liệu chung, mỗi cổng một thư mục |
| `huong-dan-thu/` | Hướng dẫn chủ dự án thử từng game (cột "Hướng dẫn thử" ở mục 3) |
| `nhat-ky/` | Nhật ký các tháng đã qua, mỗi tháng một tệp |
| `soat/` | Biên bản soát đối kháng của P5, P6 |
| `lich-su/` | Tệp hết vai trò: bàn giao cũ, trinh sát socket Dual, thiết kế đám đông Sicbo cũ, tài liệu của game đã bỏ mà game còn chạy dẫn về (Keno 415, hợp đồng dây Xì Hoàng Gia 422, Roulette 3D 427); `BACKUPMEMORY/` là bản chụp memory của agent đời trước |
