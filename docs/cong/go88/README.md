# Cổng Go88

Ngày: 2026-12-12 · Trạng thái: ĐANG LÀM — giai đoạn 1 cùng Hitclub (kế hoạch: [`../KE-HOACH-HITCLUB-GO88.md`](../KE-HOACH-HITCLUB-GO88.md)).

Thư mục này giữ phần **dùng chung của đời B** cho cả Go88 lẫn Hitclub: phương ngữ dây, bảng game, hợp đồng dây. Hitclub chỉ ghi phần
khác Go88: [`../hitclub/README.md`](../hitclub/README.md).

## 1. Client

- Nguồn đang đọc: `H:\out\go88_moi_PROJECT` (HEAD `b05687e35fddc69ff6a86c8788be65fc4729b432`, cây sạch). Phiên dịch ngược HITCLUB + GO88
  đang làm xong bản này; khi bàn giao, client về repo `C:\Hitclubgo88\Client\go88` (`../KE-HOACH-HITCLUB-GO88.md` mục 7, câu 5).
- Cocos Creator 2.4.15, dựng lại từ bản 2.1.3; họ client đời B ([`../README.md`](../README.md) §3).
- Mã: 5.434 tệp `*.ts` / `*.js` dưới `assets/` (3.347 `scripts/`, 2.080 `subgames/`); 160 scene `.fire`.
- Thư mục `T###` là số do bản dịch ngược đặt, không ổn định giữa hai client: tệp cùng tên có thể lệch số (Hitclub mục 3). Dẫn
  `file:dòng` luôn kèm tên tệp.
- Bí mật trong mã client chỉ ghi vị trí, không chép giá trị: [`HOP-DONG-DANG-NHAP.md`](HOP-DONG-DANG-NHAP.md) mục 1.
- Vá client của cổng (repo `C:\Hitclubgo88\Client\go88`, nhánh `portal/go88-m1`): [`VA-CLIENT.md`](VA-CLIENT.md).

## 2. Tên miền và stack

- Game: `go88.varder4.online`; admin: `admingo88.varder4.online` (chủ chốt 12/12).
- Stack riêng trên VPS chung: dự án compose `go88`, thư mục `/home/deploy/portals/go88`, database riêng, Live nhận qua relay từ Sunwin
  (`../KE-HOACH-HITCLUB-GO88.md` mục 3.4, 3.5; bước 1.2, 1.4).

## 3. Phương ngữ đời B (ghi một lần, Hitclub dùng chung)

| Phần | Ở đâu |
|---|---|
| Khởi động: profile `/<configName>` (bản gốc: LZString + AES; client vá: JSON rõ, mục 1.5), các khoá client đọc, `appConfig` (client vá: mục 1.6) | [`HOP-DONG-DANG-NHAP.md`](HOP-DONG-DANG-NHAP.md) mục 1 |
| Đăng nhập: khung `[1,"Simms","","",{agentId:"1",accessToken,reconnect:false}]`, REST đăng nhập, sảnh | [`HOP-DONG-DANG-NHAP.md`](HOP-DONG-DANG-NHAP.md) mục 2–4 |
| Tài Xỉu (100) trên socket mini | [`HOP-DONG-TAI-XIU.md`](HOP-DONG-TAI-XIU.md) |
| Tài Xỉu MD5 (101, mã chuẩn 2100) trên socket mini | [`HOP-DONG-TAI-XIU-MD5.md`](HOP-DONG-TAI-XIU-MD5.md) |
| Mini Poker (199), Kim Cương (202) trên socket mini | [`HOP-DONG-MINI-SLOT.md`](HOP-DONG-MINI-SLOT.md) |
| Plinko (270, mã chuẩn 608) trên socket mini — bàn đinh, vòng quay may mắn, mini game, "Thử Vận May", hũ mỗi mức cược | [`HOP-DONG-PLINKO.md`](HOP-DONG-PLINKO.md) |
| Slot lớn trên socket mini: Thần Tài (204, mã chuẩn 2204) đọc đủ; Tây Du Ký (218), Bóng Đá (205, không có ô sảnh), Mèo Tài Lộc (224, lưới rơi tầng) khảo sát dây; slot Ktek (giao thức riêng) chỉ điểm vào | [`HOP-DONG-SLOT-LON.md`](HOP-DONG-SLOT-LON.md) |
| Nhóm Ktek trên cửa cc30 — 14 slot và 4 game bàn chưa có server: dây chung, ba biến thể của dây slot, trùng Sunwin tới đâu, thứ tự dựng và mã chuẩn đề xuất | [`KHAO-SAT-KTEK.md`](KHAO-SAT-KTEK.md) |
| Thêm một slot Ktek vào cổng — mọi chỗ một bản slot cc30 mới phải chạm, theo thứ tự: đọc client, luật, khung, cắm vào host và sảnh, một dòng trang admin, migration, test, năm bẫy phép đo của e2e | [`THEM-SLOT-KTEK.md`](THEM-SLOT-KTEK.md) |
| Plan nối Thần Tài 2204 vào host đời B (lead cổng duyệt 15/12; bước 1 xong: 204 chơi trên máy 2204; bước 2–5 xong: 1310, 1309, REST, e2e Go88 + Hitclub; công tắc vẫn đóng) | [`THIET-KE-SLOT-LON.md`](THIET-KE-SLOT-LON.md) |
| Trên Dưới (206) trên socket mini | [`HOP-DONG-TREN-DUOI.md`](HOP-DONG-TREN-DUOI.md) |
| Poker (6) trên socket game bài — phần riêng Poker; mục 11: mức tố không kẹp (server từ chối như Sunwin) | [`HOP-DONG-POKER.md`](HOP-DONG-POKER.md) (lead soát ĐẠT mức nháp 14/12) |
| Xóc Đĩa (9) trên socket game bài — phòng nhà cái 7 cửa, bàn chung, `909` đặt lại, `915` danh sách người | [`HOP-DONG-XOC-DIA.md`](HOP-DONG-XOC-DIA.md) (lead soát ĐẠT mức nháp 14/12; mã chuẩn 2009; đã nối 16/12, §18 "Đã làm") |
| Bầu Cua (14) trên socket game bài — phòng nhà cái, tự vào một phòng, `eid` khác họ, hũ bốn ô slot (bản 2), `1409` đặt lại, `1415` lịch sử hũ | [`HOP-DONG-BAU-CUA.md`](HOP-DONG-BAU-CUA.md) (lead soát ĐẠT hướng 14/12; mã chuẩn 2012, bản `FourReels`) |
| Mậu Binh (4) trên socket game bài — luật bản 2004 đã có (M4), dây gần trùng Sunwin; Báo Binh bị từ chối, chế độ "xếp bài mới" (`608`, plugin `10` / `11`), ẩn danh | [`HOP-DONG-MAU-BINH.md`](HOP-DONG-MAU-BINH.md) (lead soát ĐẠT hướng 14/12; mã chuẩn 2004) |
| Liêng (5) trên socket game bài — luật bài khớp, ba vòng cược (bản mới chờ làn So luật A); `700` thêm `ps`, `702.fP` bắt buộc, lệnh trùng của client, danh sách Tố tính trần sai (vá VL-1) | [`HOP-DONG-LIENG.md`](HOP-DONG-LIENG.md) (lead duyệt 14/12, L-L1–L-L5 đã trả lời; mã chuẩn 2005, lead chung xác nhận 14/12) |
| Xì Tố (7) trên socket game bài — tố từ lá thứ ba, không trần 20 × (bản mới chờ làn So luật A): `802` không `tP` rồi `803` mở vòng cùng bước, `pots[].id` từ 1, `803` / `804` luôn có `fP`, `202` có `cs` mọi dòng và `fc:-1`; nút khoá sau lời từ chối (vá VXT-1) | [`HOP-DONG-XI-TO.md`](HOP-DONG-XI-TO.md) (lead duyệt 14/12, L-X1–L-X6 đã trả lời; mã chuẩn 2007, lead chung xác nhận 14/12) |
| Phỏm (8) trên socket game bài — bản mới `RisingEats` theo ảnh (giá ăn 1 / 2 / chốt 4, Ù gửi, đền theo ảnh 1, ù tròn 10; luật và host 2008 trên main, chưa có dây đời B): `851.fP.pS` 4, `853` thêm `fP.m` / `fP.lm`, `202` thêm `tft` và `sAMC` cấp ngoài, `855` không `ps[].mes`, Ù gửi do server tự kết; client tự báo ù khi `sMs` ≥ 9 lá | [`HOP-DONG-PHOM.md`](HOP-DONG-PHOM.md) (lead duyệt 14/12, L-P1–L-P6 đã trả lời; mã chuẩn 2008, lead chung xác nhận 14/12) |
| Lô Đề (`vgld_1005`) và Lô Đề Siêu Tốc MD5 (`mn_1005`): REST riêng, socket Siêu Tốc, Nuôi số, chat trên socket mini (nháp, chờ lead soát) | [`HOP-DONG-LO-DE.md`](HOP-DONG-LO-DE.md) |
| Keno (`vgkn_1003`, gid client 129873): REST và socket riêng ở vai nhà cung cấp, một bàn, chat trên socket mini (lead cổng duyệt 16/12; mã chuẩn 2415; đã làm 16/12, §13 "Đã làm"; công tắc đóng) | [`HOP-DONG-KENO.md`](HOP-DONG-KENO.md) |
| Number Game (`vgnb_1002`, gid client 129874, mã chuẩn 609): REST và socket riêng ở vai nhà cung cấp, 6 bàn / 3 bản (Normal, Supper, Mini), một ván 3 bóng chia 3 phân đoạn cược, chat chung plugin với Lô Đề MD5 (bản đầu 27/12, chờ lead trả lời §12) | [`HOP-DONG-NUMBER-GAME.md`](HOP-DONG-NUMBER-GAME.md) |
| Aviator (`vgmn_221`, gid client 221, mã chuẩn 2506): socket mini `aviatorPlugin`, nhịp `100009`, hũ ở mốc ×1.000 (lead chốt 14/12; dây đời B có từ gói 1, 16/12; sảnh, REST, admin chưa) | [`HOP-DONG-AVIATOR.md`](HOP-DONG-AVIATOR.md) |
| Bầu Cua Bonus (`vgmn_97`, gid client 97, mã chuẩn 3012): socket mini `bauCuaBonusPlugin`, ô thưởng công bố sau khi ngừng cược, bảng ô thưởng hai ô mỗi ván, RTP 97 % | [`HOP-DONG-BAU-CUA-BONUS.md`](HOP-DONG-BAU-CUA-BONUS.md) |
| The Witcher (`kts_9985`, mã chuẩn 620) trên cửa cc30 — slot Ktek đầu tiên của dòng, biến thể A (tên ô dài, thân lồng); 243 cách thắng, 8 vòng miễn phí, một hũ nổ bằng 5 song kiếm (đã dựng 27/12, công tắc còn đóng) | [`HOP-DONG-WITCHER.md`](HOP-DONG-WITCHER.md) · [`THIET-KE-SLOT-WITCHER.md`](THIET-KE-SLOT-WITCHER.md) |
| Hắc Thoại Ngộ Không (`kts_9831`, mã chuẩn 621) trên cửa cc30 — slot Ktek, bản **đầu tiên của biến thể B** (tên ô ngắn, thân phẳng); 1.024 cách thắng, nổ dây chuyền, vòng miễn phí diệt sáu Yêu Vương, một hũ mỗi mức cược (phiếu 36; mở trên cổng thật cùng bản client `*-2812c`) | [`HOP-DONG-NGO-KHONG.md`](HOP-DONG-NGO-KHONG.md) · [`THIET-KE-SLOT-NGO-KHONG.md`](THIET-KE-SLOT-NGO-KHONG.md) |
| Linh Châu Ất Tỵ (`kts_9848`, mã chuẩn 623) trên cửa cc30 — slot Ktek biến thể B (khoá ngắn, thân phẳng, như 621); bàn 5×3 trên **20 đường cố định**, viên Linh Châu ba bậc cho hệ số ×2/×5/×10 (cộng lại trong vòng miễn phí) và mở 8 lượt miễn phí, cuộn nâng cấp lên 4 hệ số, ba cây phát tài ở cuộn 2–4 nổ hũ GRAND của mức cược; trả 95,26 % (phiếu 39; mở trên cổng thật cùng bản client `*-2812c`) | [`HOP-DONG-LINH-CHAU.md`](HOP-DONG-LINH-CHAU.md) · [`THIET-KE-SLOT-LINH-CHAU.md`](THIET-KE-SLOT-LINH-CHAU.md) |
| Ăn Khế Trả Vàng (`kts_9998`, mã chuẩn 624) trên cửa cc30 — slot Ktek, biến thể A (như The Witcher 620); 243 cách thắng, vòng miễn phí **có chọn cửa** (37/20/12 lượt, hệ số ×2–×8), mini pick 12 đồng xu ăn một trong bốn hũ, khoá hũ theo **tổng cược / 250**; trả 95,32 % kể cả hũ, 20 quỹ hũ (V1025), chạy ở cả hai cổng (phiếu 40) | [`HOP-DONG-AN-KHE-TRA-VANG.md`](HOP-DONG-AN-KHE-TRA-VANG.md) · [`THIET-KE-SLOT-AN-KHE-TRA-VANG.md`](THIET-KE-SLOT-AN-KHE-TRA-VANG.md) |
| Nhịp Điệu Sân Cỏ (`kts_9710`, mã chuẩn 631) trên cửa cc30 — slot v3 đầu tiên của dòng, biến thể C (khoá ngắn, hũ tên `jud`); bàn 5×4, 20 đường cố định, ba Linh Vật phủ cuộn, thanh 5 điểm, 7 vòng miễn phí, một hũ mỗi mức cược (đang dựng: luật, phép đo 95 % và dây xong, công tắc còn đóng) | [`HOP-DONG-NHIP-DIEU-SAN-CO.md`](HOP-DONG-NHIP-DIEU-SAN-CO.md) · [`THIET-KE-SLOT-NHIP-DIEU-SAN-CO.md`](THIET-KE-SLOT-NHIP-DIEU-SAN-CO.md) |
| Khủng Long (`kts_9809`, mã chuẩn 633) trên cửa cc30 — slot v3, biến thể C; bàn **vuông 5×5 lớn dần tới 7×7**, bốn con khủng long ăn thức ăn cùng màu rồi ô trên rơi xuống (thác), thức ăn lên ba cấp, thanh hoa 30 điểm rải biểu tượng đặc biệt, 5 vòng miễn phí cho mỗi 3 Scatter; **bản đầu của họ KHÔNG có hũ** (đang dựng, phiếu 49; công tắc đóng) | [`HOP-DONG-KHUNG-LONG.md`](HOP-DONG-KHUNG-LONG.md) · [`THIET-KE-SLOT-KHUNG-LONG.md`](THIET-KE-SLOT-KHUNG-LONG.md) |
| Thỏ Ngố — "Bánh Vàng Của Thỏ Ngố" (`kts_9697`, mã chuẩn 632) trên cửa cc30 — slot Ktek, **bản v3 thứ hai** (biến thể C, như 631); bàn 5×4, 25 đường cố định, thỏ ném tối đa 6 bánh WILD mỗi lượt, Hộp Quà dưới cuộn đầy bốn bánh thì cả cuộn thành Cột WILD, 6 vòng miễn phí từ 3 Scatter, Hộp Quà May Mắn nổ hũ và để lại cột ×10; trả 95,09 % kể cả hũ (phiếu 48; mở trên cổng thật cùng bản client `*-2812c`) | [`HOP-DONG-THO-NGO.md`](HOP-DONG-THO-NGO.md) · [`THIET-KE-SLOT-THO-NGO.md`](THIET-KE-SLOT-THO-NGO.md) |
| Sư Tử Hộ Vệ (`kts_9775`, mã chuẩn 634) trên cửa cc30 — slot Ktek **bản v3**, biến thể C; bàn 6×8 trên dây nhưng người chơi thấy 4 hàng dưới, mỗi lượt quay lại thêm một hàng (40 → 100 đường), các cuộn kề nhau nhập thành khối GigaBlox một ký hiệu, Wild chỉ do sư tử biến đổi, 5 Scatter mở vòng miễn phí có hệ số bảng ×2–×10 theo Scatter đã gom, Scatter thứ 20 đổ GRAND; **13 mức cược** (`1`…`9`, `a`…`d`) mỗi mức một quỹ, và nút **mua vòng miễn phí** giá 9 lượt (đang dựng, phiếu 51: luật, phép đo 95 %, di trú và dây xong; công tắc còn đóng) | [`HOP-DONG-SU-TU-HO-VE.md`](HOP-DONG-SU-TU-HO-VE.md) · [`THIET-KE-SLOT-SU-TU-HO-VE.md`](THIET-KE-SLOT-SU-TU-HO-VE.md) |
| Sicbo Dragon (`ktek_rng_3998`, mã chuẩn 2407) trên cửa cc30 — **game bàn đông người đầu tiên** của nhóm Ktek, khoá dài (`state-updated` lồng, hai khung kia phẳng); không có sảnh bàn, vào game là ngồi bàn; 52 cửa của họ `Games.Sicbo`, MD5 ràng buộc, bảng trả do server đẩy | [`HOP-DONG-SICBO-DRAGON.md`](HOP-DONG-SICBO-DRAGON.md) |
| Baccarat (`ktek_rng_3997`, mã chuẩn 2420) trên cửa cc30 — game bàn đông người thứ hai của nhóm Ktek, **cũng khoá dài** (bảng đè tên của nó rỗng, `KHAO-SAT-KTEK.md` §4); một bàn 6 ghế, vào game là ngồi bàn; năm cửa punto banco đánh số `1 con đôi, 2 con, 3 hoà, 4 cái, 5 cái đôi`, bài và lượt rút của họ `Games.Baccarat`, bảng trả đọc từ ảnh luật của bundle | [`HOP-DONG-BACCARAT-3997.md`](HOP-DONG-BACCARAT-3997.md) |
| Sơn Tinh Thuỷ Tinh (`kts_9999`, mã chuẩn 625) trên cửa cc30 — slot Ktek, biến thể A; bản đầu của họ trả theo 20 dòng cố định, Wild lớn ở guồng 2 và 4, mini pick 15 rương, một quỹ hũ mỗi mức cược (gói 1 xong 27/12, công tắc vào đóng) | [`HOP-DONG-SON-TINH-THUY-TINH.md`](HOP-DONG-SON-TINH-THUY-TINH.md) · [`THIET-KE-SLOT-SON-TINH-THUY-TINH.md`](THIET-KE-SLOT-SON-TINH-THUY-TINH.md) |
| Ngũ Long — "5 Dragon" (`kts_9987`, mã chuẩn 627) trên cửa cc30 — slot Ktek, biến thể A; 243 cách thắng, wild mang chín bội số trên cuộn 2–4, vòng miễn phí `[3,4,4,4,3]` chọn một trong bảy con rồng, hai hũ KIM TÀI và NGÂN LỘC với **mười quỹ khoá theo bậc cược thêm** (mở 27/12 ở hai cổng) | [`HOP-DONG-NGU-LONG.md`](HOP-DONG-NGU-LONG.md) · [`THIET-KE-SLOT-NGU-LONG.md`](THIET-KE-SLOT-NGU-LONG.md) |
| Kho Báu Tứ Linh — "Tứ Linh" (`kts_9991`, mã chuẩn 628) trên cửa cc30 — slot Ktek, biến thể A; 243 cách thắng, cược thêm mua linh vật bản vàng (5 bậc), sáu Scatter mở lựa chọn FREE GAME 8 lượt / TOP UP 6 lượt, bát vàng 12 hũ do Wild mở, **32 quỹ hũ khoá theo bậc cược** (phiếu 44; mở trên cổng thật cùng bản client `*-2812c`) | [`HOP-DONG-KHO-BAU-TU-LINH.md`](HOP-DONG-KHO-BAU-TU-LINH.md) · [`THIET-KE-SLOT-KHO-BAU-TU-LINH.md`](THIET-KE-SLOT-KHO-BAU-TU-LINH.md) |
| Sắc Xuân Chợ Tết (`kts_9906`, mã chuẩn 622) trên cửa cc30 — slot Ktek, biến thể B (tên ô ngắn, thân phẳng); lưới hình thoi **sáu cuộn** `[2,3,4,4,3,2]`, All Ways trả từ **cả hai đầu**, hai linh vật nuốt bao lì xì và túi vàng thành hai hệ số nhân (×10 ván thường, ×40 vòng miễn phí), nổ dây chuyền, 10 vòng miễn phí, một hũ GRAND mỗi mức trong **bảy** mức cược; trả 94,72 % (phiếu 38; mở trên cổng thật cùng bản client `*-2812c`) | [`THIET-KE-SLOT-SAC-XUAN-CHO-TET.md`](THIET-KE-SLOT-SAC-XUAN-CHO-TET.md) |
| Cung Hỷ Phát Tài (`kts_9968`, mã chuẩn 629) trên cửa cc30 — slot Ktek, biến thể A; bàn 5×3 trả theo **50 dòng** cố định, Wild và Chiêng chỉ rơi theo dây trọn ba ô, **thanh thưởng năm ô** mà Chiêng thu (tiền, 10 lượt miễn phí, hoặc vòng quay hũ); **24 quỹ hũ** (4 bậc × 6 mức) mà chỉ vòng miễn phí với tới được, trả 94,99 % kể cả hũ (gói B xong 27/12, phiếu 45; công tắc vào đóng) | [`HOP-DONG-CUNG-HY-PHAT-TAI.md`](HOP-DONG-CUNG-HY-PHAT-TAI.md) · [`THIET-KE-SLOT-CUNG-HY-PHAT-TAI.md`](THIET-KE-SLOT-CUNG-HY-PHAT-TAI.md) |
| Kho Báu Aztec (`gps_aztec`, mã chuẩn 635) trên **cửa C6** — 🔴 game đầu tiên KHÔNG đi cửa cc30: REST JSON thường dưới `/c6/slots/*` cộng một socket giao thức Centrifuge ở `/c6/connection/ws`, cùng origin. Bàn 6×5 cộng hàng trên 4 ô, 2.025–32.400 cách thắng, hộp cao 2–4 ô đếm là một ký hiệu và thắng thì bạc→vàng→Wild→nổ, nổ dây chuyền với hệ số nhân +1 mỗi lần thắng (vòng miễn phí +2 và **giữ cả vòng**), 4 Scatter mở 10 lượt miễn phí, nút mua giá 50× cược; **không có hũ**, trả 95,14 % (phiếu 53; mở trên cổng thật cùng bản client `*-2812c`, bản đầu mang vá AZ1) | [`HOP-DONG-AZTEC.md`](HOP-DONG-AZTEC.md) · [`THIET-KE-SLOT-AZTEC.md`](THIET-KE-SLOT-AZTEC.md) |
| Bầu Cua Mini (`ktmn_5998`, mã chuẩn 4012) trên cửa cc30 — bàn game Ktek không bàn không ghế, một ván chung; sáu cửa `cellId` 1..6, bảng trả cổ điển 2×/3×/4× (RTP 199/216), hũ Đại Lộc một quỹ chỉ admin nổ, số may mắn sáu chữ số bốc mỗi ván (bản đầu 27/12, công tắc còn đóng) | [`HOP-DONG-BAU-CUA-MINI.md`](HOP-DONG-BAU-CUA-MINI.md) |
| Plan nối bốn game socket mini (Pha 3 đợt 1) | [`THIET-KE-SOCKET-MINI.md`](THIET-KE-SOCKET-MINI.md) |
| Bắn Cá đời B (2400, bản `HaiThan`, bundle `ktek_fish_1999`) trên socket gf riêng | [`HOP-DONG-BAN-CA.md`](HOP-DONG-BAN-CA.md) |
| Tài Xỉu Live (2305, `vgmn_110`) và Xóc Đĩa Live (2306, `vgmn_109`) trên socket Live (NHÁP, plan L4) | [`HOP-DONG-LIVE.md`](HOP-DONG-LIVE.md) |
| Khung bàn chơi chung trên socket card (300, 307, 311, 308, khung 3 / 4 / 8, 202, dòng ghế, vào lại giữa ván), Sâm 2, Tiến Lên 1 · 11 | [`HOP-DONG-BAN-CHOI.md`](HOP-DONG-BAN-CHOI.md) |
| Plan khung bàn chung đời B, Sâm 2002, Tiến Lên 2001 · 3001 (B1–B5) | [`THIET-KE-BAN-CHOI.md`](THIET-KE-BAN-CHOI.md) |
| Bảng gid: `enum GAME` (số) · `enum GAMEID` (chuỗi) | `assets/scripts/T642/MessageCardGameHandler.ts:80-125` · `:126-206` |

Các socket của client: game bài (`WSCardGameHandle`), mini (`WSMiniGamesHandle`), game live (`WSLiveGamesHandle`), techplay
(`WSTechPlayHandle`) — tệp ở `assets/scripts/T642/`. Hợp đồng từng game viết khi game đó vào Pha 3.

## 4. Bảng game

Viết tắt (đường dẫn tính từ `assets/`):

| Viết tắt | Tệp |
|---|---|
| MCGH | `scripts/T642/MessageCardGameHandler.ts` (bảng `GAME` 80–125, `GAMEID` 126–206) |
| GBC | `scripts/_bundle/GameBundleConfig.ts` (scene → bundle, sinh tự động) |
| GD | `scripts/T063/GameDefine.ts` (tên scene) |
| CL | `_frompack/configLobby_3b7c5b6e.json` (cấu hình sảnh đóng gói) |
| PIJR | `scripts/T641/PopupInveteJoinRoom.ts` (tên game trong lời mời) |
| C5A | `scripts/T067/C5GameAdapter.ts` |
| LGLH | `scripts/T589/LobbyGameLaunchHandler.ts` (bấm ô sảnh) |

Cột **Vào được**:
- **Có**: có scene `.fire` + bundle (game mini: prefab + handler) và có ô trong CL hoặc đường mở khác.
- **Có\***: có scene + bundle nhưng CL đóng gói của Go88 không có ô: chỉ mở được khi sảnh của server liệt kê
  (`scripts/T589/LobbyViewController.ts:328-331` đọc `configLobby.lobbyInfo` của server trước, CL sau) [SUY].
- **Không**: thiếu scene hoặc bundle.

Ô có `comingSoon` trong CL bị chặn khi bấm (LGLH:112-114). Cột **Họ của ta**: họ game tương ứng trong backend (gid trong ngoặc là gid
**của Sunwin**; số của client không phải số của ta — mục 5). "Mới" = chưa có họ nào.

**Game bài và game bàn**

| # | Game | `GAME` · `GAMEID` | Bundle · scene | Vào được | Họ của ta |
|---|---|---|---|---|---|
| 1 | Cào Rùa (PIJR:73) | BACAY=15 (MCGH:81) · vgcg_15 (:127) | bacay (GBC:6) · BaCayScene | Có: ô thật là `comingSoon` (CL:680), server ta sửa có chủ đích từ 26/12 (R12); cũng mở được qua lời mời (PIJR:178-179) | CaoRua (604) — [`HOP-DONG-CAO-RUA.md`](HOP-DONG-CAO-RUA.md) |
| 2 | Catte (PIJR:79) | CATTE=18 (:82) · vgcg_18 (:128) | catte (GBC:22) · CatteScene | Có (CL:248) | Catte (603) — [`HOP-DONG-CATTE.md`](HOP-DONG-CATTE.md) |
| 3 | Xì Tố (PIJR:88) | XITO=7 (:83) · vgcg_7 (:129) | xito (GBC:43) · MainXiTo | Có (CL:638) | XiTo (7) — luật khác Sunwin: tố từ lá thứ ba, không trần 20 × (A14) ⇒ bản mới (SO-LUAT §16, chưa có trên main; mã chuẩn 2007, lead chung xác nhận 14/12); hợp đồng: [`HOP-DONG-XI-TO.md`](HOP-DONG-XI-TO.md) |
| 4 | Mậu Binh (PIJR:76) | BINH=4 (:84) · vgcg_4 (:130) | maubinh (GBC:41) · MainMauBinh | Có (CL:220) | MauBinh (4) — luật khác Sunwin ⇒ bản 2004 `ScaledScoops` (M4, SO-LUAT §13.4 trên main); hợp đồng: [`HOP-DONG-MAU-BINH.md`](HOP-DONG-MAU-BINH.md) |
| 5 | Tiến Lên Đếm Lá (PIJR:64) | TIENLEN=1 (:85) · vgcg_1 (:131) | tldl (GBC:77) · TLDLScene | Có (CL:206) | TienLen, bản Đếm Lá (2001) — [`HOP-DONG-BAN-CHOI.md`](HOP-DONG-BAN-CHOI.md) |
| 6 | Poker (PIJR:85) | POKER=6 (:86) · vgcg_6 (:132) | poker (GBC:42) · MainPoker | Có (CL:652) | Poker (6) — hợp đồng: [`HOP-DONG-POKER.md`](HOP-DONG-POKER.md) |
| 7 | Liêng (PIJR:82) | LIENG=5 (:87) · vgcg_5 (:133) | lieng (GBC:33) · LiengScene | Có (CL:596) | Lieng (5) — luật khác Sunwin ở số vòng cược ⇒ bản ba vòng (SO-LUAT §14.2, chưa có trên main; mã chuẩn 2005, lead chung xác nhận 14/12); hợp đồng: [`HOP-DONG-LIENG.md`](HOP-DONG-LIENG.md) |
| 8 | Sâm Lốc (PIJR:70) | SAM=2 (:88) · vgcg_2 (:134) | samlocremake (GBC:63) · SamLocRemake | Có (CL:666) | SamLoc, bản 2002 — [`HOP-DONG-BAN-CHOI.md`](HOP-DONG-BAN-CHOI.md) |
| 9 | Xóc Đĩa (PIJR:94) | XOCDIA=9 (:89) · vgcg_9 (:135) | xocdia (GBC:44) · MainXocDia | Có (CL:263) | XocDia `Classic` (9) — 7 cửa ⇒ bản mới 2009 `SevenGates` (lead chung xác nhận 14/12; dây đời B đã nối 16/12); hợp đồng: [`HOP-DONG-XOC-DIA.md`](HOP-DONG-XOC-DIA.md) |
| 10 | Phỏm (PIJR:91) | PHOM=8 (:90) · vgcg_8 (:136) | phom (GBC:48) · PhomScene | Có (CL:234) | Phom (8) — luật khác Sunwin: giá ăn, Ù gửi, đền, ù tròn / ù khan ⇒ bản `RisingEats` (SO-LUAT §17.1, trên main từ 15/12, V579 đóng; mã chuẩn 2008, lead chung xác nhận 14/12); hợp đồng: [`HOP-DONG-PHOM.md`](HOP-DONG-PHOM.md) |
| 11 | Tiến Lên MN (PIJR:67) | TLMN=11 (:91) · vgcg_11 (:137) | tlmnremake (GBC:78) · TLMNRemakeScene | Có (CL:192) | TienLen, bản Miền Nam (3001) — [`HOP-DONG-BAN-CHOI.md`](HOP-DONG-BAN-CHOI.md) |
| 12 | Bầu Cua (PIJR:97) | BAU_CUA=14 (:103) · vgcg_14 (:155) | baucua (GBC:40) · MainBauCua | Có (CL:371) | BauCua `Classic` (12) — hũ bốn ô slot ⇒ bản mới 2012 `FourReels` (lead chốt 14/12); hợp đồng: [`HOP-DONG-BAU-CUA.md`](HOP-DONG-BAU-CUA.md) |
| 13 | Sicbo | SICBO=12 (:92) · vgcg_12 (:138) | không có | Không | — |
| 14 | Chắn (PIJR:101) | CHAN_GTS=20 (:93) · vgcg_20 (:139) | không có trong GBC; ô `comingSoon` "ChanScene" (CL:817) không có `.fire` | Không | Chan (408) |
| 15 | Xì Dách nhà cái (nhãn analytics) | BLACK_JACK=10 (:94) · ktcg_100 (:140) | không có | Không | — |
| 16 | Xì Dách (PIJR:104) | XIDACH=7994 (:104) · ktc_7994 (:167) | ktek_rng_7994 (GBC:59-60) · R7994 | Có (ô id `xidealer`, CL:624) | XiDach `AutoDrawTo21` (2422) trên cửa cc30, dây Ktek: [`HOP-DONG-XI-DACH.md`](HOP-DONG-XI-DACH.md) (mẫu của cả nhóm Ktek: [`KHAO-SAT-KTEK.md`](KHAO-SAT-KTEK.md) §2) |

**Mini game (socket mini)**

| # | Game | `GAME` · `GAMEID` | Bundle · prefab | Vào được | Họ của ta |
|---|---|---|---|---|---|
| 17 | Mini Poker | MINI_POKER=199 (:98) · vgmn_199 (:143) | prefab `MiniG/MiniPokerGame` (`scripts/T092/MiniPokerMinigameNode.ts:42`) | Có (CL:167) | Slots `MiniPoker` (199) — hợp đồng: [`HOP-DONG-MINI-SLOT.md`](HOP-DONG-MINI-SLOT.md) |
| 18 | Kim Cương | KIM_CUONG=202 (:99) · vgmn_202 (:144) | prefab `MiniG/KimCuongPopup` (`scripts/T089/KimCuongMinigameNode.ts:42`) | Có (CL:128) | Slots `KimCuong` (202) — hợp đồng: [`HOP-DONG-MINI-SLOT.md`](HOP-DONG-MINI-SLOT.md) |
| 19 | Tài Xỉu | TAIXIU=100 (:100) · vgmn_100 (:146) | prefab `MiniG/TxGame2` (`scripts/T095/TXMinigameNode.ts:87`) | Có (CL:313) | TaiXiu — hợp đồng: [`HOP-DONG-TAI-XIU.md`](HOP-DONG-TAI-XIU.md) |
| 20 | Tài Xỉu MD5 | TAIXIU_MD5=101 (:101) · vgmn_101 (:147) | prefab `MiniG/TaiXiuMD5` (`scripts/T103/TXMd5MinigameNode.ts:78`) | Có (CL:344); gid thay được qua `gameReplaceConfig.taiXiuMd5` (`scripts/T607/GameReplaceVariant.ts:8,62`) | TaiXiu, bản `Md5` (mã chuẩn 2100) — hợp đồng: [`HOP-DONG-TAI-XIU-MD5.md`](HOP-DONG-TAI-XIU-MD5.md) |
| 21 | Trên Dưới | UP_DOWN=206 (:102) · vgmn_206 (:154) | prefab `MiniG/CaoThapGame` (`scripts/T088/CaoThapMinigameNode.ts:42`) | Có (CL:103) | TrenDuoi (206) — hợp đồng: [`HOP-DONG-TREN-DUOI.md`](HOP-DONG-TREN-DUOI.md) |
| 22 | Bầu Cua Mini | — · ktmn_5998 (:145) | prefab `MiniG/BauCua/Landscape/game5998` (`scripts/T088/BauCuaMinigameNode.ts:32`) | Có (CL:394) | BauCua `Mini` (4012) trên cửa cc30, dây Ktek: [`HOP-DONG-BAU-CUA-MINI.md`](HOP-DONG-BAU-CUA-MINI.md) |
| 23 | Phúc Lộc Thọ | — · ktmn_5999 (:151) | prefab có nhưng không mã nào nạp | Không | — |

**Slot và game một người**

| # | Game | `GAME` · `GAMEID` | Bundle · scene | Vào được | Họ của ta |
|---|---|---|---|---|---|
| 24 | Thần Tài | THAN_TAI=204 (:95) · vgs_204 (:160) | thantai (GBC:84) · ThanTai | Có (CL:445) | Slots `WildPops` (2204) — [`HOP-DONG-SLOT-LON.md`](HOP-DONG-SLOT-LON.md) |
| 25 | Bóng Đá | FOOT_BALL=205 (:96) · vgs_205 (:141) | slotfootball (GBC:74) · SlotFootball | Có\* | Mới (205 của Sunwin là Thủy Cung) |
| 26 | Tây Du Ký | TAYDUKY=218 (:97) · vgs_218 (:142) | slottayduky (GBC:76) · SlotTayDuKy | Có (CL:286) | Tây Du Ký (606) — [`HOP-DONG-SLOT-LON.md`](HOP-DONG-SLOT-LON.md) |
| 27 | Cung Hỷ Phát Tài | FORTUNE_GONG=9968 (:107) · kts_9968 (:171) | ktek_slot_9968 (GBC:120) · g9968 | Có (CL:571) | Cung Hỷ Phát Tài (629) trên cửa cc30: [`HOP-DONG-CUNG-HY-PHAT-TAI.md`](HOP-DONG-CUNG-HY-PHAT-TAI.md) |
| 28 | Ăn Khế Trả Vàng | — · kts_9998 (:148, :152) | ktek_slot_9998 (GBC:142) · g9998b | Có (CL:471) | Ăn Khế Trả Vàng (624) trên cửa cc30: [`HOP-DONG-AN-KHE-TRA-VANG.md`](HOP-DONG-AN-KHE-TRA-VANG.md) |
| 29 | Sơn Tinh Thuỷ Tinh | — · kts_9999 (:150, :153) | ktek_slot_9999 (GBC:145) · g9999b | Có (CL:521) | Sơn Tinh Thuỷ Tinh (625) trên cửa cc30: [`HOP-DONG-SON-TINH-THUY-TINH.md`](HOP-DONG-SON-TINH-THUY-TINH.md) |
| 30 | Biệt Đội Mỹ Nữ | — · kts_9996 (:149) | không có | Không | — |
| 31 | Tứ Linh | — · kts_9991 (:156) | ktek_slot_9991 (GBC:138) · g9991 | Có (CL:4) | TuLinh `Cc30` (628) trên cửa cc30: [`HOP-DONG-KHO-BAU-TU-LINH.md`](HOP-DONG-KHO-BAU-TU-LINH.md) · [`THIET-KE-SLOT-KHO-BAU-TU-LINH.md`](THIET-KE-SLOT-KHO-BAU-TU-LINH.md) |
| 32 | 5 Dragon | — · kts_9987 (:157) | ktek_slot_9987 (GBC:126) · g9987 | Có (CL:546) | NguLong `Cc30` (627) trên cửa cc30: [`HOP-DONG-NGU-LONG.md`](HOP-DONG-NGU-LONG.md) · [`THIET-KE-SLOT-NGU-LONG.md`](THIET-KE-SLOT-NGU-LONG.md) |
| 33 | Frozen | — · kts_9990 (:158) | không có | Không | — |
| 34 | Ma Đao Lệ Ảnh | — · kts_9984 (:161) | không có | Không | — |
| 35 | The Witcher | — · kts_9985 (:162) | ktek_slot_9985 (GBC:123) · g9985 | Có (CL:56) | The Witcher (620) trên cửa cc30: [`HOP-DONG-WITCHER.md`](HOP-DONG-WITCHER.md) |
| 36 | Bắn Cá | — · ktf_1999 (:159) | ktek_fish_1999 (GBC:150) · ktf1999Loading | Có (CL:80) | BanCa, bản `HaiThan` (mã chuẩn 2400) — khác bản `ThiemThu` (400) của Sunwin ở lớp dây, danh mục cá và phòng 4 ([`HOP-DONG-BAN-CA.md`](HOP-DONG-BAN-CA.md); [`../DOI-CHIEU-NHA-CUNG-CAP.md`](../DOI-CHIEU-NHA-CUNG-CAP.md) §3) |
| 37 | Sicbo Dragon | — · ktrng_3998 (:163) | ktek_rng_3998 (GBC:57) · R3998 | Có (CL:722) | Sicbo `Dragon` (2407) trên cửa cc30: [`HOP-DONG-SICBO-DRAGON.md`](HOP-DONG-SICBO-DRAGON.md) |
| 38 | Sicbo Super | — · ktrng_3932 (:164) | ktek_rng_3932 (GBC:53) · R3932 | Có\* | như #37; mã chuẩn 3407, khoá NGẮN, có **Tụ Phú Quý** — [`HOP-DONG-SICBO-SUPER.md`](HOP-DONG-SICBO-SUPER.md) · [`THIET-KE-SICBO-SUPER.md`](THIET-KE-SICBO-SUPER.md) |
| 39 | Roulette | — · ktrng_3994 (:165) | không có | Không | — |
| 40 | Baccarat | — · ktrng_3997 (:166) | ktek_rng_3997 (GBC:55) · R3997 | Có (ô id `Baccarat`, CL:610) | Baccarat Ktek (mã chuẩn 2420) trên cửa cc30: [`HOP-DONG-BACCARAT-3997.md`](HOP-DONG-BACCARAT-3997.md) |
| 41 | Aviator | AVIATOR=221 (:108) · vgmn_221 (:175) | r_aviator (GBC:39) · MainAviator | Có (CL:831) | Aviator, bản 2506 — [`HOP-DONG-AVIATOR.md`](HOP-DONG-AVIATOR.md) |
| 42 | Mèo Tài Lộc | MEOTAILOC=224 (:110) · vgmn_224 (:176) | slotcandy (GBC:45) · MeoTaiLoc | Có (CL:908) | Mèo Tài Lộc (605) — [`HOP-DONG-SLOT-LON.md`](HOP-DONG-SLOT-LON.md) |
| 43 | Đào Vàng | DAO_VANG=230 (:113) · vgmn_230 (:177) | daovang (GBC:24) · DaoVang | Có\*: ô CL dùng id `vgmn_28389`, sceneName rỗng (CL:894) | Đào Vàng (607) — [`HOP-DONG-DAO-VANG.md`](HOP-DONG-DAO-VANG.md) |
| 44 | Plinko | PLINKO=270 (:116) · vgs_270 (:179) | plinko (GBC:49) · Plinko | Có\* | Plinko (608) — [`HOP-DONG-PLINKO.md`](HOP-DONG-PLINKO.md) |
| 45 | Hắc Hồng | HAC_HONG=88 (:117) · vgmn_88 (:180) | hachong (GBC:30) · HacHong | Có\* | Hắc Hồng (610) — [`HOP-DONG-HAC-HONG.md`](HOP-DONG-HAC-HONG.md) |
| 46 | Tam Hoa | TAM_HOA=89 (:124) · vgmn_89 (:197) | dynastywheel (GBC:82) · TamHoa | Có\* | Tam Hoa (602) — [`HOP-DONG-TAM-HOA.md`](HOP-DONG-TAM-HOA.md) |
| 47 | Bầu Cua Bonus | BAUCUA_BONUS=97 (:120) · vgmn_97 (:193) | baucuabonus (GBC:8) · BauCuaBonus | Có\* | BauCua `Bonus` (3012) — [`HOP-DONG-BAU-CUA-BONUS.md`](HOP-DONG-BAU-CUA-BONUS.md) |
| 48 | Russian Roulette | RUSSIAN_ROULETTE=98 (:123) · vgmn_98 (:196) | russianroulette (GBC:61) · RussianRoulette | Có\* | `RussianRoulette` — Cò Quay Nga 611, [hợp đồng](HOP-DONG-CO-QUAY-NGA.md) |
| 49 | Bát Môn | — · vgmn_99 (:174) | eightgates (GBC:26) · EightGate | Có\* | Bát Môn (601) — [`HOP-DONG-BAT-MON.md`](HOP-DONG-BAT-MON.md) |
| 50 | Long Tu | — · vgmn_203 (:195) | longtu (GBC:38) · LongTu | Có\* | `LongTu` 612, [hợp đồng](HOP-DONG-LONG-TU.md) |
| 51 | Lô Đề | — · vgld_1005 (:168) | lode (GBC:36) · Lode | Có (CL:708) | LoDe `Classic` (302) |
| 52 | Lô Đề Siêu Tốc | LODE_ST=1005 (:109) · không có | lodest (GBC:37) · LodeST | Có (CL:880) | LoDe, bản MD5 đời B (2303; rút và cam kết lúc mở kỳ, khác máy với `SieuToc` 303) |
| 53 | Keno | KENO=129873 (:105) · vgkn_1003 (:169) | keno (GBC:31) · Keno | Có (CL:153) | Keno `TwentyOfEighty` (2415; Keno của Sunwin là 415, cc30) — đã làm 16/12 |
| 54 | Number game | NUMBER_GAME=129874 (:106) · vgnb_1002 (:170) | numbergame (GBC:47) · NumberGame | Có (CL:694) | Number Game (609) — [`HOP-DONG-NUMBER-GAME.md`](HOP-DONG-NUMBER-GAME.md) |

**Live, thể thao, nhà cung cấp ngoài**

| # | Game | `GAME` · `GAMEID` | Bundle · scene | Vào được | Họ của ta |
|---|---|---|---|---|---|
| 55 | Tài Xỉu Live | TAIXIU_LIVESTREAM=10110 (:112) · vgmn_110 (:172) | prefab `MiniG/TxGameLive` (`scripts/T099/TXLiveMinigameNode.ts:42,75`) | Có (ô `qs_txgo-101`, CL:751) | Live — nguồn: kế hoạch mục 7, câu 4; dây, luật, việc nối: [`../DOI-CHIEU-NHA-CUNG-CAP.md`](../DOI-CHIEU-NHA-CUNG-CAP.md) §6 |
| 56 | Xóc Đĩa Live | XOCDIA_LIVESTREAM=10109 (:111) · vgmn_109 (:173) | xocdialive (GBC:87) · XDLive | Có (CL:779) | Live — như #55 |
| 57 | Xóc Đĩa Live V2 | XDLIVE_V2=10111 (:114) · vgmn_111 (:178) | xdlivev2 (GBC:88) · XDLiveV2 | Có\* | Live |
| 58 | Tài Xỉu ST Live | TXSTLIVE=10112 (:115) · vgmn_112 (:181) | txstlive (GBC:79) · TXSTLive | Có\* | Live |
| 59 | Sicbo Live | SICBOLIVE=113 (:118) · vgmn_113 (:182) | sicbolive (GBC:73) · SicboLive | Có\* | Live |
| 60 | Baccarat Live | BACCARAT_LIVE=888 (:119) · vgmn_888 (:184) | baccaratlive (GBC:7) · BaccaratLive | Có\* | Live |
| 61 | Rồng Hổ Live | DRAGONTIGER_LIVE=889 (:121) · vgmn_889 (:187) | dragontigerlive (GBC:25) · DragonTigerLive | Có\* | Live |
| 62 | Bầu Cua Live | BAUCUA_LIVE=108 (:122) · vgmn_108 (:188) | baucualive (GBC:9) · BauCuaLive | Có\* | Live |
| 63 | Baccarat Long Bảo (C5) | — · lctp_baccarat_77779 (:200) | c5_baccarat (GBC:12) · C5BaccaratBuild | Có\* | Live C5 bàn 77779 = 328 |
| 64 | Baccarat Bigwin (C5) | — · lctp_baccarat_77778 (:201) | c5_baccarat2 (GBC:11) · C5Baccarat2Build [SUY] | Có\* | Live C5 bàn 77778 = 324 (xác minh: [`../DOI-CHIEU-NHA-CUNG-CAP.md`](../DOI-CHIEU-NHA-CUNG-CAP.md) §4) |
| 65 | Rồng Hổ (C5) | — · lctp_dragontiger_314 (:202) | c5_rongho (GBC:14) · C5RongHoBuild | Có\* | Live C5 bàn 314 = 320 (`backend/src/Platform.GameHost/Games/RongHo/Live/RongHoLiveWire.cs`) |
| 66 | Bầu Cua (C5) | — · lctp_baucua_77784 (:198) | c5_baucua103 (GBC:13) · C5BauCua103Build | Có\* | Live C5 bàn 77784 = 323 |
| 67 | Xóc Đĩa Bigwin (C5) | — · lctp_xocdia_77786 (:199) | c5_xocdialivebigwin (GBC:18) · C5XocDiaLiveBigWinBuild | Có\* | Live C5 bàn 77786 = 321 |
| 68 | Sicbo (C5) | — · lctp_sicbo_77783 (:203) | c5_sicbobigwin (GBC:16) · C5SicboBigWinBuild | Có\* | Live C5 bàn 77783 = 322 |
| 69 | Tài Xỉu Jackpot (C5) | — · lctp_sicbo_77782 (:204) | c5_taixiujackpot (GBC:17); scene không có trong `C5_SCENES` (C5A:38) | [SUY] | Live C5 bàn 77782 = 327 — client thiếu scene, vá adapter ([`../DOI-CHIEU-NHA-CUNG-CAP.md`](../DOI-CHIEU-NHA-CUNG-CAP.md) §4) |
| 70 | Roulette (C5) | — · lctp_roulette_77886 (:205) | c5_roulette (GBC:15) · C5RouletteBuild; adapter dùng `roulette_77886` (C5A:124) | [SUY] | Live C5 bàn 77886 = 435 — id `lctp_roulette_77886` ([`../DOI-CHIEU-NHA-CUNG-CAP.md`](../DOI-CHIEU-NHA-CUNG-CAP.md) §4) |
| 71 | Volta | — · sb_volta (:185) | vo (GBC:86) · VoMainScene | Có\* | Volta (313 `Classic`) — [`../DOI-CHIEU-NHA-CUNG-CAP.md`](../DOI-CHIEU-NHA-CUNG-CAP.md) §5 |
| 72 | Sportsbook | — · sbt_1004 (:183) | sportsbook (GBC:66) · SbLogin | Có (CL:803) | — (nhà cung cấp thể thao) |
| 73 | Đá Gà Live | — · sb_cockfight (:186) | dagalive (GBC:23) · DaGaLive | Có\* | — |
| 74 | Live Casino | — · lcvv_10011 (:194) | livestream (GBC:34) · LiveStream | Có (CL:736) | Mười bàn Live của cổng ([`../THIET-KE-SANH-DOI-B.md`](../THIET-KE-SANH-DOI-B.md) §6) |
| 75 | Live Casino Evo · Vivo | — · lcvv_10011_evo (:191) · lcvv_10011_vivo (:192) | livestream [SUY] | Có\* [SUY] | — |
| 76 | Cảnh báo lừa đảo | — · vgmn_115 (:189) | popup (`scripts/T630/PopupWarningPhishing.ts:90`) | Không phải game | — |
| 77 | Idol Live | — · vgmn_890 (:190) | popup (`scripts/T618/PopupIdolLive.ts:66`) | Không phải game | — |

Ngoài bảng: id có trong CL hoặc `scripts/T589/LobbyConstants.ts` (LC) mà không có trong `GAMEID`:
- có ô trong CL: `bop_1` (CL:417), `sbt_1000` (CL:431), `kts_9967` → g9967 (CL:30; không có `.fire`, không có trong GBC),
  `kts_9906` → g9906 (CL:496; GBC:117; game 622), `kts_9988` → g9988 (CL:855; GBC:129; game 630), `mn_1005` (CL:880, ô của Lô Đề
  Siêu Tốc);
- chỉ có trong LC: `vgcg_3` (LC:11), `kts_9994` (LC:24), `kts_9982` · `kts_9983` · `kts_9986` (LC:37, 42, 43), `ktrng_3999` (LC:45),
  `kts_9975` (LC:48), `sb_gs` (LC:59), `kts_9831` · `kts_9848` · `kts_9710` (LC:61-63) (game 621, 623, 631);
- chỉ sảnh của server có ô: `gp-slot-aztec` (Kho Báu Aztec, nhóm C6, phiếu 53).

## 5. Số của client không phải số của ta

Cùng một con số chỉ game khác nhau ở Sunwin và Go88. Bộ chuyển `gid client ↔ gid của ta` là của tầng cổng
(`../KE-HOACH-HITCLUB-GO88.md` mục 3.2); nghiệp vụ không bao giờ đọc gid của client.

| Số | Go88 | Sunwin |
|---|---|---|
| 1 | Tiến Lên Đếm Lá | Tiến Lên Miền Nam |
| 11 | Tiến Lên Miền Nam | — |
| 12 | Sicbo (không có scene) | Bầu Cua `Classic` |
| 14 | Bầu Cua | Xóc Đĩa `TuLinh` |
| 205 | Bóng Đá | Thủy Cung |
| 218 | Tây Du Ký | Avenger |
| 221 | Aviator | — (Aviator của Sunwin là 506) |

Trong chính client Go88 cũng có hằng số xung đột: `scripts/T063/GameDefine.ts:38` `BAUCUA_BONUS = 19` trong khi MCGH:120 là 97;
`GameDefine.ts:41` `MINE_SWEEPER = 230` trùng Đào Vàng; `GameDefine.ts:34` `CAOTHAP = 206` trùng Trên Dưới. Gid trên dây theo MCGH.

## 6. Câu hỏi mở từ đọc mã

1. Gộp brand là mã chết: `showPopupMergeBrand` rỗng (`scripts/T641/CommonPrefabsManager.ts:1819`) dù cờ `show_popup_migrate` gọi nó
   (`scripts/T592/LoadingScene.ts:456, 992`); `scripts/T622/PopupNewUserName.ts:60-61` gọi `showPopupFAQMergeBrand`, hàm không tồn tại
   [SUY: lỗi lúc chạy]. Thuộc phần dọn client (kế hoạch mục 4).
2. ~~Mapping C5 chưa chắc~~ Đã xác minh 13/12 ([`../DOI-CHIEU-NHA-CUNG-CAP.md`](../DOI-CHIEU-NHA-CUNG-CAP.md) §4.3): #64 = 324, #69 = 327 (client thiếu scene ⇒ vá adapter),
   #70 = 435 (id `lctp_roulette_77886`).
3. Lỗi xử lý socket của client: `scripts/T642/WSLiveGamesHandle.ts:110-116` không chạy callback `onclose`; `scripts/T642/WSCardGameHandle.ts:546-553`
   (CODPAY2 thiếu `break`, phát 2 sự kiện). Hitclub đã sửa cả hai ([`../hitclub/README.md`](../hitclub/README.md) mục 4.2).
4. `scripts/T024/ProfilerService.ts:23` đặt `configName = "ahit"` — tên profile của Hitclub nằm trong bản Go88.
5. Mọi dòng "Có\*" và tên game thật phụ thuộc sảnh của server — kiểm khi client chạy (bản build sạch, bước 0.1).

## 7. Nguồn

Bảng ở mục 4 và mục 5–6 lập ngày 12/12 bằng một agent chỉ đọc trên HEAD ở mục 1 (`python -I`, không mạng, không giải mã gì); trích dẫn
đã được kiểm ngẫu nhiên lại (MCGH, GBC, CL). Cách tính "vào được": scene từ `.fire`, scene → bundle từ GBC, đường mở từ LGLH:82-106 và
`scripts/T589/MiniGameNode.ts:461-470`.
