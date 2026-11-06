# docs/ — Mục lục & bản đồ tài liệu

Nền tảng game **sandbox xu ảo** (nghiên cứu kỹ thuật), backend .NET 10 + PostgreSQL + Docker trên Ubuntu,
phục vụ client Cocos đã dịch ngược ở `Client/`. Luật làm việc: **`../CLAUDE.md`** (gốc repo). Quy ước viết docs/memory:
**`QUY-UOC-TAI-LIEU.md`**. Tệp này chỉ là **bản đồ**.

## 0. Trạng thái (2026-10-28)

- **Hậu bàn giao** (đóng băng 2026-10-24): team dev cũ giao mã nguồn cho chủ dự án trên máy mới này.
- **VPS**: `51.79.193.45` / `varder4.online` — bị reset rồi **dựng lại từ đầu 2026-10-25, đang chạy** (client `6bb84afdeadcbba9`,
  7 game mở, DB mới: tài khoản `admingame`..`admingame4` tạo lại). Chi tiết: `NHAT-KY.md` mục 2026-10-25. 🔴 Bí mật (mật khẩu/khoá)
  KHÔNG để trong repo/docs (`CLAUDE.md §1`).
- **Git** (cả hai PRIVATE): backend `origin` = `github.com/Vanhung92qn/SoucreCode.git`; **client repo riêng** `github.com/Vanhung92qn/SoucreCode_Client.git` (`Client/` gitignored khỏi repo backend). `main` cả hai đã push (2026-10-25/26).
- **Đã LIVE**: Tài Xỉu (100), Tiến Lên (1), Sicbo (407), Bầu Cua (16/12), Xóc Đĩa (14/9), bot + đám đông ảo, hũ Mô hình A,
  tài khoản sảnh; bốn game bài cắm khung bàn bài — Sâm Lốc (2), Mậu Binh (4), Liêng (5, ví bàn), Phỏm (8): chủ dự án mở công tắc
  2026-10-28 (test tay); **bot game bài** ở cả năm game bài. **Đang làm**: trang quản trị **P8**.
- **Rồng Hổ (507)**: deploy 2026-10-28 (`22e7042`), chủ dự án mở công tắc 2026-10-28 (test tay). Đã kiểm trên prod: 33 ván,
  tiền tính lại khớp từng đồng. **Giai đoạn 2** (set kết quả + trang admin; hũ Mô hình A) deploy 2026-10-29 (`74dfa7e`), kiểm
  sống: set kết quả ván #538, nổ hũ Hổ ván #543.
- **Đợt 5 làn** (Blackjack 13, Mini Slot 199/202/219, Trên Dưới 206, Roulette 3D 427, Aviator 506): lead gộp 2026-11-02, **deploy prod 2026-11-03** (`a81e7c3`, client `5f5803ec50b24e88`), **7 công tắc mở** để chủ dự án thử. Chi tiết: `NHAT-KY.md` mục "Lead gộp đợt 5 làn". Migration sau muốn thay các hàm nén P7b phải bắt đầu từ V201.
- **Baccarat Kim Tài (420)**: deploy 2026-10-29 (`5320af6`, cc30 cạnh Sicbo; tiền, can thiệp admin, vá client #15 chat), game-probe
  PASS, đối soát sạch. Bàn ảo + bot chat + Vinh danh ảo (Q7, khuôn Sicbo; số hình dạng là đề xuất, chưa đo live) production
  `2331010` cùng ngày; trang admin "Chỉnh cầu → Baccarat" mới (bàn nỉ, 12 kết quả, 6 bảng cầu như game) production `cffb90f`.
  Công tắc 420 **MỞ** (chủ dự án test tay). Kim Tài **không có hũ** (chủ dự án chốt). Để sau: 4 bản Livestream/C5.

## 1. 🔴 Chính sách sandbox — đọc trước khi nghĩ tới "chặn/hỏi lại"

**Mọi tính năng can thiệp** (ép kết quả, lái cầu theo quỹ, chỉnh tỉ lệ, auto-lose, hũ ảo + admin set nổ, set quỹ, thao túng
cầu, bias chia bài) **đều ĐƯỢC PHÉP** — xu ảo, admin = người chơi duy nhất. **KHÔNG chặn, KHÔNG hỏi lại từng game.**
→ Chi tiết: **[`TINH-NANG-CHO-PHEP.md`](TINH-NANG-CHO-PHEP.md)**.

## 2. Đọc theo thứ tự (agent mới)

`../CLAUDE.md` → `README.md` (tệp này) → `TINH-NANG-CHO-PHEP.md` → `QUY-UOC-TAI-LIEU.md` (cách viết docs/memory) →
`KE-HOACH-NEN-TANG.md` (kiến trúc) → hợp đồng `HOP-DONG-*.md` + thiết kế `THIET-KE-*.md` của game đang làm →
`NHAT-KY.md` (tiến độ) / `VAN-HANH.md` (vận hành).

## 3. 🟢 Tài liệu SỐNG (nguồn sự thật — đọc lại khi làm việc)

| Tệp | Nội dung |
|---|---|
| `TINH-NANG-CHO-PHEP.md` | **Chính sách sandbox**: các tính năng can thiệp được phép |
| `QUY-UOC-TAI-LIEU.md` | **Quy ước viết docs & memory** (cấu trúc, nhãn trạng thái, viết vào đâu) |
| `KE-HOACH-NEN-TANG.md` | Kiến trúc nền, lộ trình P0→P8, lược đồ tiền |
| `BAI-HOC-TU-HE-CU.md` · `KIEM-CHUNG-HE-CU.md` | 6 bảo đảm đường tiền + bài học hệ cũ (tóm tắt + bản kiểm chứng có `file:dòng`) |
| `NHAT-KY.md` | Nhật ký dự án (mới nhất trên cùng) — nguồn tiến độ |
| `VAN-HANH.md` | Sổ tay vận hành: VPS, deploy, test, bot, hũ |
| `VA-CLIENT.md` | Nhật ký vá client (sửa ở nguồn `Client/`, build lại) |
| `HOP-DONG-*.md` (×10) | **Hợp đồng giao thức client**: TONG-QUAN (bản đồ), DANG-NHAP, DUAL, PHONG-NHA, TAI-KHOAN-SANH, TAI-XIU, SICBO, BAU-CUA, XOC-DIA, TIEN-LEN |
| `HOP-DONG-SAM-LOC.md` | Hợp đồng dây **Sâm Lốc** (gid 2): phần riêng của Sâm; khung bàn bài dùng chung ở `HOP-DONG-TIEN-LEN.md` |
| `THIET-KE-SAM-LOC.md` | Thiết kế server **Sâm Lốc**: luật tiền đã chốt (S1–S13), tiền giữ 45/60/75/90 lá, đồng hồ báo sâm, máy đánh hộ, lớp cắm |
| `HOP-DONG-RONG-HO.md` · `THIET-KE-RONG-HO.md` | **Rồng Hổ (gid 507)**, làn `game/rongho`: hợp đồng dây (cắm cổng Dual `/ws/dual`, plugin `DragonTigerPlugin`) + thiết kế (luật trả theo ảnh client, chủ dự án duyệt 2026-10-28). Đã deploy prod 2026-10-28 (`22e7042`), chủ dự án đã mở; giai đoạn 2 (set kết quả, admin, hũ) deploy 2026-10-29 (`74dfa7e`) |
| `HOP-DONG-AVIATOR.md` · `THIET-KE-AVIATOR.md` | **Aviator / Sun Phụng (gid 506)**, làn `game/aviator`: hợp đồng dây (zone `XGame`, plugin `SunPhungPlugin`, đi chung chỗ Dual) + thiết kế và plan (trọng tài chốt lời bằng đồng hồ DB, sự kiện bay độc lập điểm nổ). LIVE prod từ đợt 5 (2026-11-03), công tắc 506 mở; kiểm client thật §16. Hũ (bước 10, §17, V203) LIVE prod `10bd17d` 2026-11-05; vá client #23, #24 đã phát hành (`6e93948c71adde36`). Trang admin bản 2 (§18, V204) + nhãn hũ ở sảnh (§17.4) trên nhánh, chờ lead gộp. |
| `HOP-DONG-SUN-RONG.md` · `THIET-KE-SUN-RONG.md` · `HUONG-DAN-THU-SUN-RONG.md` | **Sun Rồng (gid 501, bánh xe Long Nguyên)**, làn `game/sunrong`: hợp đồng dây đọc từ client (zone `XGame`, plugin `DragonWheelPlugin`, 38 ô 7 màu, tỷ lệ theo ảnh hướng dẫn; socket không cần vá: get-bid `dragon_ball_ws_url` → `/ws/dual`) + thiết kế và plan (kết quả chốt lúc đóng cược, quyết toán lúc bánh xe dừng, hũ Mô hình A bản 2). Chủ dự án **duyệt theo đề xuất** plan + Q1–Q8 (2026-11-05); lõi (bước 1–6: luật, dây, lược đồ, đường tiền, host, sảnh), chỉnh cầu theo màu + auto thua (bước 7, V232), hũ bản 2 (bước 8, V233) và bàn ảo + chat + top ảo (bước 9) xong, chưa gộp; hướng dẫn chủ dự án thử như người chơi: `HUONG-DAN-THU-SUN-RONG.md` |
| `HOP-DONG-PHOM.md` | Hợp đồng client **Phỏm** (gid 8) + luật chủ dự án chốt 2026-10-26 — luật thuần `Games.Phom`, lớp cắm khung + V070; đã gộp `main` 2026-10-28, LIVE (công tắc mở 2026-10-28) |
| `THIET-KE-BAU-CUA / -SICBO / -XOC-DIA.md` | Thiết kế 3 game nhà cái đang chạy |
| `HOP-DONG-MAU-BINH.md` · `THIET-KE-MAU-BINH.md` | Mậu Binh (gid 4): hợp đồng dây + thiết kế (luật đã chốt, yêu cầu gói khung `p6-framework`) — đã gộp `main` 2026-10-28, LIVE (công tắc mở 2026-10-28) |
| `HOP-DONG-LIENG.md` · `THIET-KE-LIENG.md` | **Liêng (gid 5)**, làn `game/lieng`: hợp đồng dây (probe stub L1–L7) + thiết kế (luật đã chốt, cắm khung trên tag `p6-framework-2`, migration V060 — game đóng sẵn); đã gộp `main` 2026-10-28, LIVE (công tắc mở 2026-10-28) |
| `HOP-DONG-LO-DE.md` · `THIET-KE-LO-DE.md` | **Lô Đề (302) + Lô Đề Nhanh / Siêu Tốc (303)**, làn `game/lode`: hợp đồng dây (REST + WS riêng, đọc từ mã client) + thiết kế (kỳ quay, vé, đường tiền, tỷ lệ). **Đã duyệt 2026-10-28**; bước 1–2 (luật thuần, V130, kho tiền, đối soát) và 3a (người lái 303, REST `/lodesieutoc/*`, chat, `lodeConfigs`, Caddy) và 3b (nén P7b, V131) xong; **lên production 2026-10-29** (main `519aa6d`; 303 được lái; vá client #14 phát hành `076c8f98a29f0cbe`; **công tắc 303 MỞ** 2026-10-29 04:10 UTC); agent chơi thử bằng client thật (16 vé, 13 mã, khớp 16/16) ⇒ vá client #16 (`6187ee2b9ee53a91`); **bot chat + Vinh danh ảo 303** (§18, main `edd3f91`); bước 5 (302, kết quả xổ số thật): 5a bộ đọc hai nguồn + 5b server (người lái, REST `/lode/*`, chat, live, V132) xong; **302 lên production 2026-10-29** (main `e3966ea`, vá client #17 `ba0efdbd37bc97dd`, **công tắc 302 MỞ** 10:26 UTC); kỳ thật đầu tiên (Bắc 29/10): bảng hai nguồn khớp và trùng 27/27 với hai trang thứ ba, 5 vé thử khớp 5/5, đối soát sạch — còn bước 6 (can thiệp P8) |
| `HOP-DONG-BACCARAT.md` · `THIET-KE-BACCARAT.md` | **Baccarat** (họ game), bản đầu **Kim Tài** (gid 420, cc30 — cùng khung Sicbo), làn `game/baccarat`: hợp đồng dây (+ bản đồ 4 bản khác 316/504/324/328) + thiết kế (đường cắm cc30, luật, tiền, can thiệp). **Đã duyệt 2026-10-28**; game Livestream (316/504/324/328) để sau. **Lên production 2026-10-29** (`5320af6`, D–I xong, vá client #15), công tắc 420 còn ĐÓNG chờ chủ dự án mở |
| `HOP-DONG-POKER.md` · `THIET-KE-POKER.md` | **Poker Texas Hold'em (gid 6)**, làn `game/poker`: hợp đồng dây (750/751/753/752/202, lá chung, mù, chia nồi `wns`) + thiết kế và plan (luật đề xuất, cắm khung ví bàn, đề xuất F1–F4 cho lead). **Chủ dự án duyệt theo đề xuất 2026-10-28**; luật thuần + bản đọc tiền JS + đối chiếu nhãn client (B1–B3), probe client thật P1–P8 (B4, §15), cắm khung + V110 (B5), PostgreSQL thật (B6), soát đối kháng (B7: không lỗi cao / vừa); Q10 chủ dự án chốt "theo client" (`f10403a`). **Lead đã gộp** (merge `d53ac65` + F4 `6f27c97`, soát độc lập đường tiền + lá úp: không lỗi cao / vừa); **lên `main` 2026-10-29** (gộp main `9caaf5c` ở `cd52ba6`, migration đổi mã thành `20261029140000_Poker`); **lên production 2026-10-29** cùng `cffb90f` (chủ dự án: "deploy cả gói, kèm Poker"); công tắc 6 **mở để thử** 2026-10-29 (chủ dự án: "mở Poker và Xì Tố để test"); **thử hai + ba ghế bằng client thật 2026-10-31**: 19 ván khớp sổ, nồi phụ + chia nồi, rớt mạng (`NHAT-KY.md`); chưa có bot. **Bot Poker** (`THIET-KE-BOT-GAME-BAI.md` §5.6): **lên production 2026-11-05** (`943c84a`), kho bot 450; bot Poker tắt chờ chủ dự án bật |
| `HOP-DONG-XI-TO.md` · `THIET-KE-XI-TO.md` | **Xì Tố (gid 7)**, làn `game/xito`: hợp đồng dây đọc từ client (32 lá, 5 lá/người, lật bài tẩy `805/802`, 4 vòng cược `803`, `804`) + thiết kế (luật X1–X17, cắm khung ví bàn như Liêng, kế hoạch 7 bước). **Đã duyệt 2026-10-28** (bám ảnh luật client, còn lại luật dân gian); luật thuần + khung dây + đối chiếu nhãn client (`tools/xito-diff`), cắm khung + V120 (dải lead cấp), PostgreSQL thật, soát đối kháng (không lỗi cao); vá client #13 thanh trượt (phát hành 2026-10-29, `VA-CLIENT.md`). **Lead đã gộp** (`1dfaf7c` + dòng dùng chung `4ed883e`; soát độc lập đường tiền + lá úp: không lỗi); **lên `main` và production 2026-10-29** (`d0e6c2e`); công tắc 7 **mở để thử** (chủ dự án: "mở Poker và Xì Tố để test"); **thử hai ghế bằng client thật 2026-10-31**: 7 ván khớp sổ, lật tẩy, thanh trượt 20 mức, rớt mạng (`NHAT-KY.md`); bot: `THIET-KE-BOT-GAME-BAI.md` §5.7 (2026-11-05) |
| `HOP-DONG-MINI-SLOT.md` · `THIET-KE-MINI-SLOT.md` | **Họ Mini Slot: Mini Poker (199), Kim Cương (202), Dragon Ball (219)**, làn `game/minislot`: hợp đồng dây đọc từ client + thiết kế và plan. Chủ dự án duyệt 2026-11-01; mã xong trên nhánh, gồm trang admin; **chờ lead gộp**, chưa deploy, 3 công tắc đóng; chưa thử bằng client thật |
| `HOP-DONG-SLOT-LON.md` · `THIET-KE-SLOT-LON.md` | **Họ Slot lớn: Thần Tài (204), Thủy Cung (205), Hải Tặc (217), Avenger (218)** — bốn bản mới của họ Mini Slot, làn `game/bigslot` (`H:\game-bigslot`): hợp đồng dây đọc từ client (Thần Tài đủ, ba bản kia khảo sát) + thiết kế và plan (quay miễn phí, vòng thưởng, X2 có ký quỹ, 15 câu hỏi). **Chủ dự án duyệt theo đề xuất 2026-11-05**; Thần Tài **xong B1–B9 (2026-11-06)**: luật + RTP 93,58%, V220–V222, khung dây, REST, đối soát, nén, trang admin, soát đối kháng hai vòng, hướng dẫn thử §15; **đã gộp + deploy prod `31986e6`, công tắc 204 mở (2026-11-06)**; Thủy Cung: client đọc đủ (hợp đồng §11, **20 dòng có hình trong client**), TC1–TC10 **duyệt 2026-11-06** (thiết kế §16), **C1–C9 xong** (luật RTP 93,50% chính xác, V223, dây, REST, đối soát, nén, trang admin, soát đối kháng 1 vòng, hướng dẫn thử §16.3), chờ lead gộp; công tắc 205 đóng; vá client #26 (bảng tổng "Kho báu", §16.4 A); **Avenger**: client đọc đủ (hợp đồng §13), AV1–AV16 **duyệt 2026-11-06** (thiết kế §17), plan D1–D9 §17.1; Hải Tặc chưa làm |
| `HOP-DONG-TREN-DUOI.md` · `THIET-KE-TREN-DUOI.md` | **Trên Dưới / Cao Thấp (gid 206)**, làn `game/trenduoi`: hợp đồng dây đọc từ client (socket MiniGame, `updownPlugin`, 1500–1504, hai lệnh REST) + thiết kế và plan (phiên nhiều bước, ký quỹ phiên, các kịch bản hỏng, hũ). **Chủ dự án duyệt theo đề xuất 2026-11-01**; đã làm đủ mã, test và soát trên nhánh, chờ lead gộp (công tắc 206 đóng sẵn; vá client ở `trenduoi/client` chưa phát hành) |
| `HOP-DONG-ROULETTE.md` · `THIET-KE-ROULETTE.md` | **Roulette (họ game)**, bản đầu **3D** (gid 427, cc30 dịch vụ `"3959"`), làn `game/roulette`: hợp đồng dây đọc từ client (37 ô một số 0, 157 cửa, 4 pha không pha 3, tiền bàn xu/1.000, huỷ cược `cancel-bet`/`cbs`/`0049`, thống kê 3 khối, hũ Thần Tài) + thiết kế và lộ trình. **Đã duyệt 2026-11-01** (`THIET-KE-ROULETTE.md` §10) |
| `HOP-DONG-XENG.md` · `THIET-KE-XENG.md` | **Xèng (họ game)**, bản đầu **Xèng Tài Xỉu** (gid 404, cc30 dịch vụ `"3985"`), làn `game/xeng` (đợt 6): hợp đồng dây đọc từ client (không lá bài: máy xèng hoa quả 24 ô + Tài/Xỉu 1–13, LUCKY, JACKPOT ×10; lệnh cược không `idx`; kết quả trong `tsu` pha 3) + thiết kế và lộ trình. **Đã duyệt 2026-11-05** (`THIET-KE-XENG.md` §10). Xong: luật thuần, lõi tiền (V250, V251, kho ván, đối soát, lịch sử chơi), khung dây + REST, host, client thật cục bộ đi hết luồng (`e2e/xeng-local.mjs`), hướng dẫn chủ dự án tự thử (§6.1), trang admin "Chỉnh cầu → Xèng" + auto thua (V252, bấm thật trên admin host cục bộ), bàn ảo + chat khách + Vinh danh ảo (§4.12), vá client chat mọi số dư (nhánh client `xeng/client`, chờ lead cấp số + phát hành); chưa gộp main, công tắc đóng |
| `HOP-DONG-BLACKJACK.md` · `THIET-KE-BLACKJACK.md` | **Blackjack (gid 13)**, làn `game/blackjack`: hợp đồng dây đọc từ client + thiết kế và plan (đề xuất cắm `IHouseRoomGame`, tiền qua ký quỹ ván). **Chủ dự án duyệt theo đề xuất 2026-11-02**; lõi xong và đã đo trên client thật, chờ lead gộp, công tắc 13 đóng |
| `HOP-DONG-KENO.md` · `THIET-KE-KENO.md` | **Keno (gid 415, cc30 dịch vụ `"3995"`)**, làn `game/keno` (đợt 6): hợp đồng dây đọc từ client (40 bi rút 10, 20 cửa phụ, vé 2–8 số qua `bet-number-request`, hai hũ JP6/JP8, `remains` và `cbr` khác ba game cc30 kia, hai đường REST trùng Roulette) + thiết kế và plan. **Chủ dự án duyệt theo đề xuất 2026-11-05** (`THIET-KE-KENO.md` §10); B–H trên prod `31986e6`, công tắc 415 MỞ (06/11); bước I hũ JP6/JP8 (duyệt I-1) trên nhánh, hũ TẮT trong compose |
| `HOP-DONG-QILIN.md` · `THIET-KE-QILIN.md` · `HUONG-DAN-THU-QILIN.md` | **Kỳ Lân / Sun Lân (gid 508)**, làn `game/qilin` (`H:\game-qilin`, đợt 7): họ game mới `Qilin` cắm cổng Dual (zone `ShakeDisk`, plugin `QilinPlugin`); 3 xúc xắc ⇒ kỳ lân đi 3–18 ô trên bàn cờ 32 ô từ ô ván trước, ô dừng cho màu + chẵn/lẻ; hợp đồng dây đọc từ client + luật đọc từ ảnh hướng dẫn + thiết kế và plan. **Chủ dự án duyệt theo đề xuất 2026-11-06** (Q1–Q11; Q12 lead duyệt); đủ 9 bước (lõi, chỉnh cầu + auto thua V292, hũ bản 2 V293, bàn ảo + chat + top ảo) xong, chưa gộp; hướng dẫn chủ dự án thử như người chơi: `HUONG-DAN-THU-QILIN.md`. Cần vá client (socket + đăng nhập, nhánh `qilin/client`, `VA-CLIENT.md`) |
| `HOP-DONG-XI-HOANG-GIA.md` · `THIET-KE-XI-HOANG-GIA.md` | **Xì Hoàng Gia (gid 422, cc30 dịch vụ `"3966"`)**, làn `game/xihoanggia` (đợt 6, `H:\game-xihoanggia`): hợp đồng dây đọc từ client (chế độ sảnh `BTBonusGameState`, khung `state-updated` riêng từng người, bàn chung 5 ghế rút cùng lúc + đánh biên, bàn solo 3 tay, lá úp, client thiếu `cards.png` — vá bắt buộc) + thiết kế và plan (họ `XiDach`, kiến trúc Blackjack trên đường cắm cc30, quyết toán một lần mỗi ván, 22 câu hỏi). **Chủ dự án duyệt theo đề xuất 2026-11-06** (`THIET-KE-XI-HOANG-GIA.md` §13); đang làm, công tắc 422 sẽ đóng sẵn |
| `HOP-DONG-SLOT-CC30.md` · `THIET-KE-SLOT-CC30.md` · `HUONG-DAN-THU-NATRA.md` | **Họ slot trên cổng cc30 ("mitek")**, chín bản: Na Tra (421), Ông Đồ (418), Tây Du (412, dịch vụ `"9956"`), Tứ Thần Thú (411, `"9966"`), Lân Sinh Phú Quý (330), Frankenstein (433), Santa Hậu Đậu (431), Momotaro (432), Bí Ngô Ma Quái (429); làn `game/cc30slot` (`H:\game-cc30slot`, đợt 7). Hợp đồng dây đọc từ khung slot của `cc-common` + bản ghi khung thật có trong bundle; thiết kế và plan (phiên chơi nhiều lệnh, mỗi bước một giao dịch, 28 hũ tiền thật). Chủ dự án duyệt Q1–Q14 (2026-11-06). **Na Tra xong B–K** (V280–V282, dấu EF `15xxxx`; client thật cục bộ 129/129, đối soát sạch; một vòng soát đường tiền), chờ lead gộp + deploy + mở công tắc 421; tám bản sau chưa làm |
| `THIET-KE-BOT-CHUNG.md` | **Nguồn sự thật về bot** (v3: bot ví chỉ game bài; Tài Xỉu/ghế toàn ảo) |
| `THIET-KE-BOT-GAME-BAI.md` | **Bot game bài** — bot ví ngồi bàn qua mối nối 3 như socket, một não "Siêu cao thủ" nhìn bài và biết nhả (§4.9; số đo đầu–cuối), đánh như người và số bot có vào có ra (§4.10), trang admin "Bot game bài", chọn "ai được bài đẹp", trần lỗ + gỡ lỗ. Chủ dự án duyệt 2026-10-28; **bước 1 xong + kiểm sống** (bot Tiến Lên, V094, prod `679f2c3`); **danh sách bàn thấy bot** (§4.6, V095, prod `0fb1db2`); **bot Sâm mức Mốc** (§5.2, prod `832775d`, bật); **bot Mậu Binh cả ba mức** (§5.3, prod `b1b7a9d`, bật); **bot Liêng mức Mốc** (§5.4, prod `4ff355d`, bật); **bot Phỏm mức Mốc** (§5.5, prod `57b240a` trong lượt deploy `22e7042`, bật + kiểm sống); **bước 2: trần lỗ ngày + gỡ lỗ Nhẹ/Mạnh, VIP về hạng 0** (§12.5, V096, prod `6ee5257`, kiểm sống); **bước 3: Cao thủ Tiến Lên** (§5.1, prod `14176bf`, kiểm sống); **bước 4: Cao thủ Sâm** (§5.2, prod `605f505`, kiểm sống); **bước 6: Cao thủ Liêng** (§5.4, prod `be548af`, kiểm sống); **bước 7: Cao thủ Phỏm** (§5.5, prod `367d02c`, kiểm sống) + **bàn chỉ còn bot ⇒ bot tự rời, không mở ván** (§4.2, prod `fd41f16`, kiểm sống); **bước 8: admin đầy đủ** — thứ tự nhãn theo game V097, bot đang ngồi, lãi/lỗ hôm nay, kho theo dải, "Gọi bot rời hết"; bàn mồi bỏ (§7, prod `3869425`); **bot ngồi chờ thật (hướng D)** — số ở sảnh là bot ngồi thật, lõi bàn không chia ván không có người, bot đặt chỗ đúng bàn, chủ bàn đợi 4–9 s (§4.6, §4.7, 2026-10-29; prod `467fd24`, kiểm sống); **ván dàn sẵn chờ người (phần E)** — mỗi bể từ 3 ghế một ván bot đánh tới gần cuối rồi đứng chờ, khoảng 30% lần vào gặp ván đó (§4.8, 2026-10-30) |
| `THIET-KE-HU.md` | **Khung hũ chung — Mô hình A bản 2** (chủ dự án duyệt 2026-11-05): hũ ảo, chỉ nổ khi admin đặt, chia cho mọi người cược cửa nổ — khách ảo chỉ hiển thị, người thật nhận xu qua sổ cái (nhà cái trả, trước quyết toán ván nổ). Game hũ mới (Aviator…) làm theo tệp này. **Lõi bản 2 + Rồng Hổ LIVE** prod `0a78507` (2026-11-05, V270); Bầu Cua, Xóc Đĩa, Roulette vẫn chạy bản 1 tới khi chuyển (bước 4–6 của plan) |
| `THIET-KE-ADMIN-CAN-THIEP.md` | **Móng can thiệp admin** (set-cầu/auto/nổ hũ/bonus dùng chung mọi game) — đọc trước khi thêm lever cho game mới |
| `HOP-DONG-SICBO-ADMIN.md` · `THIET-KE-SICBO-ADMIN.md` | **Chỉnh cầu Sicbo (407)**, làn `game/sicbo-admin` (`H:\game-sicbo-admin`): API trang admin + điều client thấy ở ván bị chỉnh (MD5 công bố giữ nguyên) · thiết kế + plan (set kết quả lúc khoá kèm thưởng, auto thua 216 bộ, bảng ván, lãi lỗ ngày/tuần/tháng). chủ duyệt Q1–Q5 (06/11); làm xong + client thật 60/60, trang admin thật 20/20 (`e2e/sicbo-local.mjs`); **chờ lead gộp** |
| `THIET-KE-ADMIN-GAME-BAI.md` | **Mục admin "Game bài"** — plan 6 bước chủ dự án duyệt 2026-11-03 (vào giữa ván thấy bài; Tổng quan + Bàn & ván dở; lịch sử ván + phát lại; thống kê; xem bàn trực tiếp + đóng bàn / huỷ ván kẹt / công tắc; vận hành). Bước 1 LIVE 2026-11-05; bước 2–6 LIVE 2026-11-05 `5b76025` (V210 đọc; V211 xem bàn trực tiếp có bài úp + đóng bàn / lệnh huỷ ván / mở-đóng game; V212 lưu lượt đối soát cho trang Vận hành) |
| `THIET-KE-CAN-THIEP-GAME-BAI.md` | **Can thiệp game bài** — bias chia bài theo nhãn TEST > BOT > VIP > USER + set bài một ván (chọn trong K bộ chia ứng viên), trang admin "Can thiệp game bài". **Đã làm** 2026-10-28 (V093; chỗ khác thiết kế: §12) |
| `THIET-KE-VI-BAN.md` | **Ví bàn** — mô hình tiền thứ hai của khung bàn bài (mua chip vào bàn: Liêng, sau là Poker/Xì Tố). Đã duyệt 2026-10-26; **đã làm** (tag `p6-framework-2`; chỗ khác thiết kế: §13) |

## 4. 📐 Hồ sơ kiến trúc nền (vẫn ở top-level — lịch sử của hệ ĐANG chạy, đọc khi cần hiểu "vì sao")

| Tệp | Ghi chú |
|---|---|
| `THIET-KE-P4.md` | Cổng real-time + sảnh — đã triển khai |
| `THIET-KE-P5.md` | Tài Xỉu, đi hết đường tiền — đã triển khai |
| `THIET-KE-P6.md` | Khung bàn bài + Tiến Lên — nền cho các game sau |
| `THIET-KE-P7.md` | Bot P7a — ⚠️ mô hình bot Tài Xỉu đã bị `THIET-KE-BOT-CHUNG.md` THAY (giữ làm nguồn gốc quyết định) |
| `THIET-KE-P7B.md` | Nén sổ cái (vẫn đang mở rộng khi thêm game) |
| `THIET-KE-P7C.md` | Tầng đám đông ảo Tài Xỉu (cơ chế `crowd_*` còn dùng) |

## 5. 🗄️ Lưu-trữ (hết vai trò — chỉ tra khi cần, KHÔNG phải nguồn hiện hành)

| Nơi | Nội dung |
|---|---|
| `lich-su/BAN-GIAO-CHO-AGENT-MOI.md` | Bàn giao khởi nguồn; 3 dòng kiến trúc cũ (SignalR/Redis) đã đánh dấu SAI — kiến trúc thật ở `CLAUDE.md §8` |
| `lich-su/BAN-GIAO-{BAU-CUA,SICBO,XOC-DIA,P7-BOT-TAI-XIU}.md` | Ảnh chụp bàn giao team cũ, đã bị tiến độ vượt qua |
| `lich-su/THIET-KE-SICBO-DAM-DONG.md` | Nháp đã bỏ (thay bằng bàn ảo); chỉ giữ số đo live |
| `lich-su/DUAL-GATEWAY-RECON.md` | Đã chốt vào `HOP-DONG-DUAL.md` |
| `lich-su/BACKUPMEMORY/` | Bản sao trí nhớ agent máy cũ (bản đã lọc nằm ở hệ memory máy mới) |
| `soat/p5/` · `soat/p6/` | Hồ sơ soát pha đã xong (read-only; `findings.md` còn là sổ backlog). `NHAT-KY` trỏ vào ⇒ đừng xoá |

> 📍 *Lịch sử (`NHAT-KY.md`, `soat/`) có thể trỏ đường dẫn CŨ của tệp đã dời vào `lich-su/` — tra vị trí hiện tại ở mục 5 này.*

---
*Mục lục tạo 2026-10-25 khi dựng lại docs cho máy/VPS mới. Mâu thuẫn giữa docs và mã nguồn ⇒ **mã nguồn thắng** (`CLAUDE.md §5`). Cách viết docs/memory: `QUY-UOC-TAI-LIEU.md`.*
