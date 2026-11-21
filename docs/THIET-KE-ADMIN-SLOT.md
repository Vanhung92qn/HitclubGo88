# Thiết kế: Mục admin "Slot"
Ngày: 2026-11-21 · Trạng thái: 🟢 HIỆN HÀNH — mục riêng trên trang admin cho cả 17 game slot: yêu cầu, quyết định của chủ dự án, nguồn dữ liệu, plan từng bước

## Mục lục
1 Yêu cầu và quyết định · 2 Hiện trạng · 3 Nguyên tắc · 4 Mười bảy game · 5 Các trang · 6 Bảng tổng hợp ngày · 7 Phần rút sẵn ·
8 Ảnh ký hiệu · 9 Plan · 10 Số của làn · 11 Ngoài phạm vi

---

## 1. Yêu cầu và quyết định

Yêu cầu của chủ dự án (2026-11-21): "đa số game slot đã xong rồi, nhưng phần admin thì chưa có, chưa thấy admin về game slot để
admin nắm mọi thông tin về game … cần thiết kế trang admin quản lý slot".

Chủ dự án chốt (2026-11-21, qua câu hỏi của lead):

| # | Câu hỏi | Chốt |
|---|---|---|
| S1 | Mục riêng gồm những trang nào? | **Cả bốn nhóm**: Tổng quan + Đang chơi · Lịch sử lượt + xem lại · Thống kê + Người chơi · Hũ + Vận hành. Phần chỉnh cầu đang có được gom vào mục này |
| S2 | Xem lại một lượt/phiên: lưới hiện thế nào? | **Ảnh thật của client** (như 7 game trên trang Mini Slot hiện nay) |
| S3 | Phần server đã rút sẵn mà người chơi chưa thấy (bảng hũ Thiên Kiếp, phong bao Lì Xì, quả đào…) | **Hiện cho admin** (như game bài hiện bài úp). Người chơi không bao giờ nhận |
| S4 | Thống kê quá 30 ngày (lượt chi tiết bị nén sau 30 ngày) | **Thêm bảng tổng hợp ngày** game × mức cược, giữ mãi. Lượt chi tiết vẫn chỉ giữ 30 ngày |

Không đổi (đã chốt trước): auto thua của mọi game vẫn đặt ở trang **Auto thua** (`AutoLose.tsx`), trang chỉnh cầu không có ô auto thua
(chủ dự án 2026-11-08). Giao diện theo mẫu chủ dự án khen: `SunRong.tsx` + `sunrong.css` (hiệu ứng, hiện đại).

## 2. Hiện trạng (2026-11-21, `d489a2c2`)

- Menu "Chỉnh cầu" có một mục **"Mini Slot"** (`backend/src/Platform.Admin/web/src/App.tsx:291`) — một trang cho mọi slot, xem từng game một.
- **7 game của `SlotAdmin`** (`MiniSlot.tsx:47-76`): lãi lỗ theo ngày, người đang quay (kèm lượt), người chơi trong kỳ (`WatchView`);
  hũ, bot, lịch sử hũ ảo, X2 thua %, lệnh lượt kế (`ControlView`). Đường: `AdminSlotEndpoints.cs:31-38`; hàm đọc `game.admin_slot_board`,
  `admin_slot_live`, `admin_slot_period`, `admin_slot_games`.
- **10 game cc30** chỉ là một khối dán ở cuối trang đó (`MiniSlot.tsx:1715`, `Cc30SlotPanel.tsx`): hũ, nguồn kết quả, ngày, người chơi
  của kỳ, lệnh, 30 phiên gần nhất (`Cc30SlotBoard`, `api.ts:3033`). Thiếu: tiền của người đang chơi (`Cc30SlotLive` chỉ có tên + giờ),
  lưới và từng bước của phiên, tần suất tính năng, RTP thực tế, tìm kiếm, theo mức cược.
- Không có trang nào gộp cả 17 game: muốn biết "hôm nay slot lãi lỗ bao nhiêu" phải bấm từng game.
- Nén P7b: lượt slot (`game.slot_spin`, V171) và phiên cc30 (`game.cc30_slot_session` + `cc30_slot_step`, V281) quá 30 ngày đi cùng giao
  dịch của chúng. Ngày đã nén chỉ còn lãi lỗ ròng (`SlotPeriodDay.bet`/`paid` là `null`, `api.ts:2254`).

## 3. Nguyên tắc

- **Trang đọc, không ghi** — trừ các nút chỉnh cầu đã có (lệnh lượt kế, X2 thua %, bot, bảng ảo), giữ nguyên hàm ghi và `audit.event`
  của chúng. Mỗi lần đọc đi qua một hàm `SECURITY DEFINER` chủ là `admin_board_reader` (như mọi trang admin game), hoặc quyền cột cho
  `backoffice_app`; ghi đúng tập quyền vào `BackofficeSchemaTests.Column_privileges_are_the_current_set`.
- **Không chạm đường tiền.** Số trên trang đọc từ cột đã ghi (`slot_spin.bet/won/jackpot_won`, `cc30_slot_step.won/jackpot_won/boost`,
  `ledger.account.balance` của hũ); trang không tính lại tiền. Bảng tổng hợp ngày (§6) là báo cáo, không phải sổ.
- **Người và bot tách riêng** (V174): số của người không bao giờ lẫn bot; bot (Mini Slot, slot lớn) có cột riêng.
- **"Hôm nay" từ 00:00 giờ Việt Nam** qua `BusinessCalendar` (quy tắc 14).
- **Một ảnh chụp cho một trang** khi trang ghép nhiều bảng (`REPEATABLE READ`), như "Bàn & ván dở" của game bài.
- **Không lộ thứ không cần**: IP, thiết bị của người chơi không đọc. Phần rút sẵn (§7) chỉ đi tới trang admin.
- **Tầng họ không ghi cứng gid** ở backend: hàm đọc nhận gid hoặc trả mọi gid; danh sách 17 game và cách vẽ từng game nằm ở trang.

## 4. Mười bảy game

| Khung | Game (gid) | Bảng | Ghi chú |
|---|---|---|---|
| Mini Slot | Mini Poker (199), Kim Cương (202), Dragon Ball (219) | `game.slot_*` | bot quay hũ; lịch sử hũ ảo |
| Slot lớn | Thần Tài (204), Thủy Cung (205), Hải Tặc (217), Avenger (218) | `game.slot_*` + `slot_free_spin`, `slot_gamble*` | lượt miễn phí, vòng thưởng, X2 (204, 217), chuỗi ×2 (217) |
| cc30 mitek | Na Tra (421), Ông Đồ (418) | `game.cc30_slot_*` | Thiên Kiếp, Đại Chiến, Luyện Công; dải thưởng theo mức |
| cc30 respin | Bí Ngô Ma Quái (429), Frankenstein (433), Momotaro (432) | `game.cc30_slot_*` | respin; trăng / thanh quỷ theo mức |
| cc30 ways | Lân Sinh Phú Quý (330), Tây Du (412) | `game.cc30_slot_*` | Lì Xì, Tiệc Bàn Đào (rút sẵn) |
| cc30 cascade | Tứ Thần Thú (411), Santa Hậu Đậu (431) | `game.cc30_slot_*` | mỗi lần rơi một bước; mua vòng miễn phí (431) |
| cc30 slotlib | Lộc Mã Như Ý (333) | `game.cc30_slot_*` | Mã đi bộ, thanh hũ 8 điểm |

RTP thiết kế của từng bản nằm ở `THIET-KE-MINI-SLOT.md`, `THIET-KE-SLOT-LON.md`, `THIET-KE-SLOT-CC30*.md`, `THIET-KE-LOC-MA-NHU-Y.md`;
trang Thống kê so RTP thực tế với số đó (làn gom vào một bảng, dẫn `file:dòng`).

## 5. Các trang

Nhóm menu mới **"Slot"** (như "Game bài", "Bắn Cá"); mục "Mini Slot" rời nhóm "Chỉnh cầu". Mỗi trang lọc được theo game (một, một khung,
hoặc cả 17).

| Trang | Nội dung |
|---|---|
| **Tổng quan** | Lưới 17 ô: logo, mở/đóng, lãi lỗ của nhà cái hôm nay (người thật), lượt/phiên, người đang chơi, hũ lớn nhất, auto thua %, lệnh đang chờ, bot bật/tắt. Dải tổng cả họ hôm nay. Cảnh báo: phiên cc30 chờ lâu, X2 đang chơi lâu, game có lượt nhưng công tắc đóng, hũ dưới mầm, đối soát slot gần nhất có vi phạm |
| **Đang chơi** | Người quay trong 5 phút qua ở cả 17 game: tiền cược / trả / ròng hôm nay, lượt gần nhất (lưới thu nhỏ), phiên cc30 đang dở (đang ở vòng nào). Bấm vào ⇒ Lịch sử của người đó |
| **Lịch sử lượt/phiên** | Tìm theo người, game, ngày (≤ 30 ngày), mức cược, nguồn (rút / lệnh admin / auto thua / bot), nổ hũ, thắng ≥ X. Mở một dòng ⇒ **xem lại**: lưới bằng ảnh client (§8), các dòng trả, vòng thưởng, lượt miễn phí, X2; phiên cc30 thì từng bước (`cc30_slot_step.shown`) theo thứ tự, tiền mỗi bước |
| **Thống kê** | Ngày / tuần / tháng / khoảng tuỳ chọn (cả quá 30 ngày nhờ §6): cược, trả, nhà cái giữ, **RTP thực tế so với thiết kế**, theo game và theo mức cược; tần suất vòng miễn phí / vòng thưởng / respin; hũ: phần góp, lần nổ, nhà cái bù; nguồn kết quả (rút / lệnh / auto thua) |
| **Người chơi** | Mỗi người trên cả 17 game trong kỳ: lượt, cược, trả, ròng, thắng lớn nhất, lần nổ hũ, lượt miễn phí đang giữ, X2 đang chơi, phiên cc30 đang dở, lần cuối. Mở ⇒ từng game của người đó |
| **Hũ** | Mọi hũ mọi mức (17 game, thật): số đang giữ, mầm, phần góp %, lần nổ gần nhất, lịch sử nổ (thật; ảo hiện riêng có nhãn "ảo"), nhà cái bù hũ |
| **Vận hành** | Phiên cc30 đang chờ (quá 1 giờ, quá 7 ngày), X2 đang chơi, lượt miễn phí người chơi giữ, lệnh admin chờ quá lâu, lần đối soát gần nhất của các phép kiểm slot (đọc `report.reconcile_run`, V212), lịch sử công tắc của 17 game |
| **Chỉnh cầu & cài đặt** | Gom phần đang có: lệnh lượt kế (7 game `SlotAdmin` + 10 cc30), X2 thua %, bot quay hũ, bảng ảo. Không có ô auto thua (ở trang Auto thua) |

## 6. Bảng tổng hợp ngày (S4)

- Bảng mới `report.slot_day` (tên làn chốt): một dòng mỗi **ngày nghiệp vụ × game × mức cược × người/bot × nguồn kết quả**: số lượt
  (phiên với cc30), số người, cược, trả (gồm hũ, gồm Thưởng Thêm), phần góp hũ, lần nổ, tiền nổ, nhà cái bù, lượt miễn phí, vòng thưởng.
  Số người cả ngày của một game không cộng được từ các dòng ⇒ thêm dòng tổng ngày × game (hoặc cột riêng) — làn chọn, ghi lý do.
- Ghi bằng một việc của **worker** (không sửa hàm nén P7b): sau mỗi ngày nghiệp vụ kết thúc, dựng lại các ngày còn lượt thô
  (UPSERT, idempotent); ngày đã nén không bao giờ bị viết lại. Khi khởi động, bù mọi ngày còn thô chưa có dòng.
- Đối soát thêm một phép kiểm: với mọi ngày còn thô, dòng tổng hợp khớp đúng lượt thô (đột biến: sửa một số trong bảng ⇒ đỏ).
  Ngày đã nén mà thiếu dòng ⇒ **thông báo** (không phải vi phạm), như phiên chờ quá 7 ngày.
- Ngày trước khi bảng có (đã nén trước khi làn chạy): Thống kê hiện lãi lỗ ròng như hôm nay, ghi rõ "không có số cược/trả".

## 7. Phần rút sẵn (S3)

- Phiên cc30 đang dở giữ trong `cc30_slot_session.state` thứ server đã rút mà người chơi chưa thấy (vd. hũ trúng và thứ tự lật
  Thiên Kiếp của Na Tra; phong bao Lì Xì của Lân Sinh; quả đào của Tây Du; …). Hiện `admin_board_reader` **không bao giờ đọc `state`**
  (`THIET-KE-SLOT-CC30.md` §10, V281). S3 đổi điều đó **chỉ cho phiên đang dở** (`status = 1`), qua một hàm đọc riêng; tiền lệ: thế xếp
  Cờ Úp (Q18, V335), bài úp game bài (V211).
- Làn liệt kê, từng bản, phần nào trong `state` là "rút sẵn chưa lộ", và trang hiện nó cạnh phiên ở **Đang chơi** và **Vận hành**
  ("sắp tới"). Phần đã lộ thì đã có ở `shown` của bước.
- Kiểm: bài quyền đổi đúng một chỗ (hàm mới đọc được `state`); `backoffice_app` vẫn không đọc thẳng cột `state`.

## 8. Ảnh ký hiệu (S2)

- 7 game `SlotAdmin`: ảnh đã có ở `web/public/minislot/` (Thần Tài là chữ trên nền màu: client vẽ bằng Spine).
- 10 game cc30: chép **nguyên byte** ảnh ký hiệu từ client (`Client/assets/**`), mỗi bản một thư mục, kèm `SOURCES.md` (đường dẫn
  nguồn + sha256), như `public/coup/SOURCES.md`, `public/xidach/SOURCES.md`. Ký hiệu chỉ có dạng Spine/không có ảnh tĩnh ⇒ chữ trên
  nền màu như Thần Tài, ghi trong `SOURCES.md`.
- Lưới vẽ đúng chiều client vẽ (hàng 0 ở dưới với Mini Slot; cc30 theo khung của từng bản) — dẫn `file:dòng` client.

## 9. Plan

Mỗi bước: mã + test cơ bản; đột biến chỉ ở phép kiểm đối soát mới và bài quyền (`feedback-test-cost`). Chủ dự án tự thử trên prod.

| Bước | Nội dung | Kiểm |
|---|---|---|
| A | Khảo sát: bảng, `shown`, `state` (phần rút sẵn), ảnh, RTP thiết kế của 17 game ⇒ bổ sung §4, §7, §8 bằng bảng từng game có `file:dòng` | Bảng đủ 17 dòng; mỗi phần rút sẵn dẫn được về mã luật của bản |
| B | Nhóm menu "Slot" + **Tổng quan** + **Đang chơi** (hàm đọc mới) | Số hôm nay trên trang = truy vấn chỉ-đọc trên DB (pg-test; sau deploy, prod `default_transaction_read_only`); bài quyền có dòng mới — đột biến bỏ một `GRANT` ⇒ đỏ |
| C | **Lịch sử lượt/phiên + xem lại** (ảnh client, §8) | Client thật cục bộ: quay ở ít nhất một game mỗi khung (Mini Slot, slot lớn, mitek, respin, ways, cascade, slotlib), mở trên trang ⇒ lưới khớp đúng thứ client hiện |
| D | **Bảng tổng hợp ngày** (§6) + việc worker + phép kiểm đối soát + **Thống kê** + **Người chơi** | Dựng lại hai lần ra cùng dòng; đối soát mới đột biến ⇒ đỏ; tổng kỳ trên trang = Σ lượt thô cùng kỳ |
| E | **Hũ** + **Vận hành** + **Chỉnh cầu & cài đặt** (chuyển các khối đang có, không đổi hàm ghi) + phần rút sẵn (§7) | Lệnh lượt kế, X2 thua %, bot, bảng ảo vẫn chạy như trước (bài cũ xanh); phiên Na Tra đang ở Thiên Kiếp: trang hiện hũ sẽ trúng, client lật ra đúng hũ đó |
| F | `NHAT-KY.md`, `README.md`, bảng thuật ngữ `CLAUDE.md`, hướng dẫn thử cho chủ dự án | Lead gộp, deploy (chủ duyệt `--without-ci`), đọc trang trên prod |

## 10. Số của làn

| Thứ | Số |
|---|---|
| Migration SQL | **V470–V479** |
| Dấu EF | từ **`20261122000000`** |
| Tiền tố CSS | `sl-` (tệp `slot.css`) |
| Loại tài khoản / tham chiếu sổ cái | không cần (không có tiền mới) |

## 11. Ngoài phạm vi

- Tính năng can thiệp mới (kiểu lệnh mới, cần gạt mới) — mục này chỉ gom và hiện. Muốn thêm thì đề xuất riêng.
- Giữ lượt chi tiết quá 30 ngày (S4 chọn bảng tổng hợp, không đổi nén).
- Sửa client game.
