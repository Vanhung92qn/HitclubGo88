# Thiết kế: Mục admin "Slot"
Ngày: 2026-11-21 · Trạng thái: 🟢 HIỆN HÀNH — mục riêng trên trang admin cho cả 17 game slot: yêu cầu, quyết định của chủ dự án, nguồn dữ liệu, plan từng bước (làn `admin/slot`: bước A–F xong, chờ lead gộp)

> **Gói dọn 2C (V732, 2026-12-17):** trên dòng Hitclub + Go88 mục Slot còn ba game: Mini Poker (199), Kim Cương AnyTwo (2202), Thần Tài
> WildPops (2204). Mười sáu game của các bảng dưới (Kim Cương 202, Dragon Ball 219, Thần Tài 204, Thủy Cung 205, Hải Tặc 217, Avenger 218 và mười
> bản cc30) đã bỏ: không công tắc, không dây; trang không còn phần riêng của họ cc30 (phiên, Rút sẵn, lệnh và bảng cc30) hay của slot lớn Sunwin.
> Các hàm V470–V474 vẫn đọc bảng của chúng (chờ bước 4), nên ô của các gid đó còn hiện, đóng. Các bảng "17 game" dưới đây là thiết kế lúc làm.

> **Thêm Tây Du Ký (606) 27/12:** mục Slot nay có **bốn** game — thêm Tây Du Ký (606, V870), slot lớn như 2204 nhưng **không có X2**. Trang
> "Chỉnh cầu & cài đặt" dựng khung X2 theo cờ `Game.gamble` của `MiniSlot.tsx`, nên 606 không hiện ô X2, ba số X2, hay câu ghi chú X2. Lưới ép
> của 606 có bộ kiểm riêng (`REEL_SYMBOLS`, `COVERS`, `painted`, `gridOk`): mỗi ô chỉ nhận ký hiệu cuộn đó có, Wild phủ cả cuộn — đúng điều
> `TayDuKyMachine.Accepts` đòi, nên lệnh của trang không bao giờ bị server từ chối. Ký hiệu cắt từ atlas client (`SOURCES.md` mục 7). Đo đầu–cuối:
> pha `minislot-admin` của `e2e/genb-local.mjs`.

> **Thêm Mèo Tài Lộc (605) 27/12:** mục Slot nay có **năm** game. 605 là lưới **6×5 = 30 ô**, không dòng, không X2 và **không có vòng thưởng**,
> nên `Game` của `MiniSlot.tsx` thêm `rows` (3 ở mọi game, 5 ở 605) và `bonus`; `screenOrder` đọc `rows` thay vì cứng 3 hàng, CSS có `.ms-grid.r6`
> và hai cỡ nhỏ `.ms-mini-grid.r6`. Ký hiệu cắt từ **Spine** của client (`SOURCES.md` mục 8), không phải atlas plist.
>
> 🔴 **Lưới ép của 605 là lưới MỞ ĐẦU, không phải cả lượt.** Một lượt của 605 là `[lưới | lưới lấp mỗi tầng | hệ số]`, mà lưới lấp phải khớp
> **đúng** số ô tầng đó xoá — người vận hành không viết được, và trang không được phép tự rải (đó là ngẫu nhiên quyết định tiền). Nên:
> `ISlotMachine` thêm hai thành viên mặc định — `AcceptsOrder(laid)` (mặc định `Accepts`) và `Complete(random, laid, free)` (mặc định trả
> nguyên) —, `SlotAdmin.OrderAsync` nhận lệnh bằng `AcceptsOrder` và `SpinChooser.Choose` gọi `Complete` **ngay trong giao dịch của lượt
> quay** rồi vẫn kiểm `Accepts` như cũ. 605 cài đè cả hai: nhận đúng 30 ô, rồi tumble và hệ số lượt miễn phí được rút lúc quay. Mọi game khác
> không đổi hành vi một dòng nào. Đo đầu–cuối: pha `minislot-admin-meo` (cùng kịch bản, `E2E_MINISLOT_GAME=605`).
>
> **Mỗi game một khối màu.** `.ms` mang `game.key` làm lớp, và chỉ lớp đó đặt `--ms-bg-1/2`, `--ms-glow`, `--ms-edge`. Thiếu khối
> thì `linear-gradient(160deg, var(--ms-bg-1), var(--ms-bg-2))` không có màu nào ⇒ nền sân về **trắng** của trang, và chữ kem trên
> đó không đọc được. 605 có `.ms.meotailoc`, màu lấy từ chính cảnh của nó (`subgames/slotcandy/Sprites/_2/background.jpg`: mận
> trên, xanh hồ dưới, hồng sakura cho quầng). 🔴 **606 chưa có khối của nó** — đã báo lead; sửa là một dòng cùng chỗ.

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

RTP thiết kế của từng bản nằm ở `THIET-KE-MINI-SLOT.md`, `THIET-KE-SLOT-LON.md`, `THIET-KE-SLOT-CC30.md` (thiết kế respin, ways, cascade và Lộc Mã Như Ý đã xoá ở gói dọn 2C);
trang Thống kê so RTP thực tế với số đó (làn gom vào một bảng, dẫn `file:dòng`).

### 4.1 Bảng 17 game (khảo sát bước A, 2026-11-21)

Hai dạng dữ liệu:
- **Lượt** (7 game `game.slot_spin`): một dòng một lượt (lượt miễn phí là dòng riêng, `free_spin`), vòng thưởng nằm trong dòng
  (`bonus_items`), X2 ở `game.slot_gamble` + `slot_gamble_step`. Tiền người chơi bỏ ra = `CASE WHEN free_spin THEN 0 ELSE total_bet END`,
  trả = `won + bonus_won + jackpot_won` (`V222_bigslot_admin.sql:262-263`). Lưới là `symbols` **theo hàng**, hàng 0 ở **dưới**
  (`MiniSlot.tsx:24-25`; client `KimCuong_SlotMachineCmp.ts:74`, `DragonBall_SlotMachineCmp.ts:58`).
- **Phiên** (10 game cc30, `game.cc30_slot_session` + `cc30_slot_step`): một lượt trả tiền mở phiên, mỗi lệnh sau là một bước
  (`PlayCommand`: 1 `ng` lượt trả tiền · 2 `fo` chọn kiểu miễn phí · 3 `fg` lượt miễn phí / rơi tầng · 4 `mg` mở ô · 5 `rg` quay lại;
  `Games.Slots/Cc30/Cc30Slot.cs:7-27`). Tiền: `total_bet` lúc mở, `won` cộng mọi thứ phiên đã trả (thắng, hũ, Thưởng Thêm).
  `shown` của bước và `state` của phiên là JSON của bản: `System.Text.Json` không chính sách đặt tên ⇒ tên ô là tên C# PascalCase, enum là
  số, thuộc tính chỉ-đọc không ghi (vd. `NaTraGame.cs:87`). **`state` = `shown.After` của bước mới nhất** (`NaTraGame.cs:264-265`; mỗi bản một
  `Step(...)` như vậy). Lưới trong `shown` là mảng phẳng **theo cuộn** (`ô = cuộn × số hàng + hàng`), hàng 0 ở **trên**
  (`Games.Slots/Cc30/Ways.cs:32-33`, `Tumble.cs:4-6`), ký hiệu là **mã số** của bản (trang đổi ra ảnh, §8).

| Khung | Game (gid) | Lưới | Bước / tính năng (`shown`) | RTP thiết kế |
|---|---|---|---|---|
| Mini Slot | Mini Poker (199) | 5 lá (mã 4 × hạng + chất) | một lượt | **~98,0%** gồm mầm hũ (93,94% không hũ) — `THIET-KE-MINI-SLOT.md:42` |
| Mini Slot | Kim Cương (202) | 3 × 3 | một lượt | **~93,5%** — `THIET-KE-MINI-SLOT.md:44` |
| Mini Slot | Dragon Ball (219) | 5 × 3 | một lượt (cuộn 4–5 hệ số) | **~93,5%** — `THIET-KE-MINI-SLOT.md:45` |
| Slot lớn | Thần Tài (204) | 5 × 3 | lượt, miễn phí, vòng thưởng nhặt vật, X2 | **93,566%** — `THIET-KE-SLOT-LON.md:91` |
| Slot lớn | Thủy Cung (205) | 5 × 3 | lượt, miễn phí, "Kho báu" | **93,50%** — `ThuyCungRtpTests.cs:27` |
| Slot lớn | Hải Tặc (217) | 5 × 3 | lượt, chuỗi miễn phí Wild dính ×2, "Tìm Báu Vật", X2 | **93,498%** — `THIET-KE-SLOT-LON.md:624` |
| Slot lớn | Avenger (218) | 5 × 3 | lượt (phủ cột Wild), miễn phí, sáu viên đá | **93,50%** — `AvengerRtpTests.cs:31` |
| cc30 mitek | Na Tra (421) | 5 × 3 (`NaTraSpin.cs:9`) | `ng` `Spin{Matrix,Wins,Scatters,Pick}` · `fo` `Option` · `fg` Đại Chiến `Free{Matrix,…}` hoặc Luyện Công `TopUp{Greens,Blues,Pluses}` (không ma trận: khung dựng lại, `NaTraFrames.cs:464-488`) · `mg` Thiên Kiếp `Pick{Cell,Value}` (`NaTraGame.cs:43`) | **93,50%** mọi mức — `THIET-KE-SLOT-CC30.md:116-120` |
| cc30 mitek | Ông Đồ (418) | 5 × 3 + dải 7 ô (`OngDoSpin.cs:14,20`) | `ng`, `fg`: `Spin{Matrix,Roll,Wins,Taken,Jackpot}`, `NextRoll` (`OngDoGame.cs:42`) | **93,502%** — `THIET-KE-SLOT-CC30.md:573` |
| cc30 respin | Bí Ngô Ma Quái (429) | 5 × 3, ô = `{Symbol,Mark}` (`BiNgoSymbols.cs:74-75`) | `ng`, `rg`, `fg`: `Spin{Matrix,Before,Spreads,Lines,NewWilds,Pushes}` (`BiNgoGame.cs:51`) | **92,99%** — thiết kế cc30 respin:148 (đã xoá ở gói dọn 2C) |
| cc30 respin | Frankenstein (433) | 5 × 3 + khối Pin Mega `Megas` (`FrankensteinSymbols.cs:27-28`) | `ng`, `fg`, `rg`: `{Matrix,Megas,Respun,LineCoins,CashCoins,Jackpot}` (`FrankensteinGame.cs:47-56`) | **93,57%** — thiết kế cc30 respin:206 (đã xoá ở gói dọn 2C) |
| cc30 respin | Momotaro (432) | **6 × 4** (`MomotaroSymbols.cs:35-42`) | `ng`, `rg`, `fg`: `Deeds{Drawn,Grid,Slashed,Monkeys,Pheasants,Multipliers,…}`, `KingMultiplier` (`MomotaroGame.cs:64-65`) | **93,61%** — thiết kế cc30 respin:252 (đã xoá ở gói dọn 2C) |
| cc30 ways | Lân Sinh Phú Quý (330) | **5 × 4** (`LanSinhSpin.cs:15`) | `ng`, `fg`: `Spin{Stopped,Matrix,Stack,Turns,Wins,Envelopes}` · `mg` Lì Xì `Pick{Cell,Tier}` (`LanSinhGame.cs:59`) | **93,51%** — thiết kế cc30 ways:53 (đã xoá ở gói dọn 2C) |
| cc30 ways | Tây Du (412) | lượt trả tiền: 5 × 6 dừng (`Stopped`), hiện `Rows` hàng dưới (tính, không lưu: `TayDuSpin.cs:32-35,59-80`); miễn phí 5 × 3 | `ng` `Spin{Stopped,Wins}` · `fg` `FreeSpin{Matrix,NewWild,Wins}` · `mg` Tiệc Bàn Đào `Pick{Cell,Tier}` (`TayDuGame.cs:51`) | **93,41%** — thiết kế cc30 ways:91 (đã xoá ở gói dọn 2C) |
| cc30 cascade | Tứ Thần Thú (411) | **5 × 5** (`TuThanThuSymbols.cs:10-14`) | `ng`, rồi mỗi lần rơi / thần thú một `fg`: `{Before,Grid,Lines,Feature,Next,Remaining,Jackpot}` (`TuThanThuGame.cs:27-36`) | **93,73%** — thiết kế cc30 cascade:192 (đã xoá ở gói dọn 2C) |
| cc30 cascade | Santa Hậu Đậu (431) | **5 × 4**, ô = `{Symbol,Value}` (`SantaSymbols.cs:18-22`) | `ng`, `rg` (rơi tầng), `fg`: `{Before,Grid,Lines,Taken,Elves,Sleigh,GiftCoins,…}` (`SantaGame.cs:70-84`) | **93,27%** lượt thường, 92,91% lượt mua — thiết kế cc30 cascade:276 (đã xoá ở gói dọn 2C) |
| cc30 slotlib | Lộc Mã Như Ý (333) | 5 × 3 + 2 ô Bonus (trên cuộn 1, trên cuộn 5) (`LocMaNhuYSymbols.cs:43-51`) | `ng`, `fg`: `Play{Matrix,Before,Left,Right,Gone,Drop,LineCoins,Prize}` (`LocMaNhuYGame.cs:79`) | **93,45%** — thiết kế Lộc Mã Như Ý:50 (đã xoá ở gói dọn 2C) |

RTP thiết kế tính **cả hũ** (mầm + phần góp), trên lượt trả tiền; X2 (99% mỗi lần lật) không nằm trong đó (`THIET-KE-SLOT-LON.md:34`). Trang
Thống kê so RTP thực tế của lượt **rút** (nguồn 1, không lệnh, không auto thua, không bot) với cột này.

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

### 5.1 Đã làm (bước B–E, 2026-11-21)

| Trang (menu "Slot") | Tệp trang | Đường API (`AdminSlotSectionEndpoints`) | Hàm đọc (chủ `admin_board_reader`) |
|---|---|---|---|
| Tổng quan | `SlotOverview.tsx` | `GET /api/admin/slot/overview` (+ lượt đối soát mới nhất, đọc thẳng `report.reconcile_run`) | `game.slot_admin_overview` (V470) |
| Đang chơi | `SlotLive.tsx` | `GET /api/admin/slot/live`, `GET /api/admin/slot/ahead?ids` | `game.slot_admin_live` (V470), `game.slot_admin_ahead` (V474) |
| Lịch sử lượt / phiên + xem lại | `SlotHistory.tsx`, `SlotReplay.tsx` | `GET /api/admin/slot/plays`, `…/spins/{id}`, `…/sessions/{id}` | `game.slot_admin_plays`, `slot_admin_spin`, `slot_admin_session` (V471) |
| Thống kê | `SlotStats.tsx` | `GET /api/admin/slot/stats` (≤ 367 ngày) | `game.slot_admin_stats` (V473) trên `report.slot_day*` (V472) |
| Người chơi | `SlotPlayers.tsx` | `GET /api/admin/slot/players`, `…/players/{id}` (≤ 31 ngày) | `game.slot_admin_players`, `slot_admin_player` (V473) |
| Hũ | `SlotJackpots.tsx` | `GET /api/admin/slot/jackpots` | `game.slot_admin_jackpots` (V474) |
| Vận hành | `SlotOps.tsx`, `SlotAhead.tsx` | `GET /api/admin/slot/operations`, `…/ahead` | `game.slot_admin_operations`, `slot_admin_ahead` (V474) (+ `audit.event`, `report.reconcile_run` đọc thẳng) |
| Chỉnh cầu & cài đặt | `MiniSlot.tsx` (chuyển nguyên) | không đổi (`/api/admin/slots/*`, `/api/admin/cc30-slots/*`) | không đổi |

Phần dùng chung: `SlotParts.tsx` (danh mục 17 game, RTP thiết kế, vẽ lưới hai họ, bộ lọc game / khoảng ngày), `slotAtlas.ts` (khung atlas
của 3 bản, sinh từ `.plist`), `slot.css` (tiền tố `sl-`). Lớp đọc: `Platform.Infrastructure/Backoffice/SlotSectionAdmin.cs` (mọi mốc ngày tính
bằng `BusinessCalendar`, SQL không đổi múi giờ). `MiniSlot.tsx` chỉ thêm `export` cho lưới 7 game; `Cc30SlotPanel.tsx` chỉ thêm `export` cho
`VERSIONS` — hàm ghi, `audit.event` của các nút chỉnh cầu không đổi.

## 6. Bảng tổng hợp ngày (S4)

- Bảng mới `report.slot_day` (tên làn chốt): một dòng mỗi **ngày nghiệp vụ × game × mức cược × người/bot × nguồn kết quả**: số lượt
  (phiên với cc30), số người, cược, trả (gồm hũ, gồm Thưởng Thêm), phần góp hũ, lần nổ, tiền nổ, nhà cái bù, lượt miễn phí, vòng thưởng.
  Số người cả ngày của một game không cộng được từ các dòng ⇒ thêm dòng tổng ngày × game (hoặc cột riêng) — làn chọn, ghi lý do.
- Ghi bằng một việc của **worker** (không sửa hàm nén P7b): sau mỗi ngày nghiệp vụ kết thúc, dựng lại các ngày còn lượt thô
  (UPSERT, idempotent); ngày đã nén không bao giờ bị viết lại. Khi khởi động, bù mọi ngày còn thô chưa có dòng.
- Đối soát thêm một phép kiểm: với mọi ngày còn thô, dòng tổng hợp khớp đúng lượt thô (đột biến: sửa một số trong bảng ⇒ đỏ).
  Ngày đã nén mà thiếu dòng ⇒ **thông báo** (không phải vi phạm), như phiên chờ quá 7 ngày.
- Ngày trước khi bảng có (đã nén trước khi làn chạy): Thống kê hiện lãi lỗ ròng như hôm nay, ghi rõ "không có số cược/trả".

### 6.1 Đã làm (bước D, V472–V473)

- **Ba bảng** (`report`): `slot_day` — khoá (ngày, game, mức, mức phụ, người/bot, nguồn); `slot_day_game` — (ngày, game, người/bot): **số người
  cả ngày** và **X2**; `slot_day_build` — mỗi ngày đã dựng: mốc `[day_from, day_until)` (lịch nghiệp vụ đưa vào) và lúc dựng. Chọn bảng riêng
  cho số người (không thêm cột hay "dòng tổng" vào `slot_day`): một dòng có khoá khác hẳn thì không ai cộng nhầm nó với các dòng mức; X2 cũng
  không thuộc mức nào (phiên X2 kết thúc khác ngày với lượt của nó).
- **Mức** = `stake` của lượt; `bet_level` của phiên cc30 (`extra_level` cột riêng). **Ngày** của lượt = lúc quay; của phiên = `business_day`
  (ngày lượt trả tiền); của X2 = lúc kết thúc. Tính năng cc30 ghi theo lệnh (`fo`/`fg`/`mg`/`rg`: số bước + số phiên có), trang gọi tên theo bản.
- **Người dựng**: `report.build_slot_day` (`SECURITY DEFINER`, chủ `ledger_compactor` như `report.roll_up_day`; `platform_app` chỉ được
  `EXECUTE`, không ghi bảng): xoá rồi ghi lại cả ngày trong một giao dịch (idempotent), khoá tư vấn một người dựng; từ chối ngày chưa qua
  +15 phút; ngày có `day_from` < `compacted_until` thì trả `NULL`, **không bao giờ ghi lại**. Việc nền `SlotDayBuilder` (worker, lúc khởi
  động và mỗi giờ): xét 29 ngày trước hôm nay (không lượt nén nào của hôm nay hay ngày mai chạm tới), dựng ngày chưa có bản dựng hoặc có
  phiên cc30 / X2 của ngày đổi sau lần dựng.
- **Đối soát** `SlotDayMatchesItsRawRows` (`LedgerReconciler.SlotDay.cs`): SQL **riêng** (không gọi hàm của người dựng) đếm lại từ lượt
  thô mọi ngày đã dựng còn thô mà không có gì đổi sau lần dựng (biên 5 phút): lượt, cược, trả, nổ từng khoá; X2 từng game. Thông báo
  `SlotDayMissingNoticeSql`: quãng ngày nằm giữa hai bản dựng mà đã bị nén — không phải vi phạm.
- **Thống kê** đọc mỗi ngày từ: bản dựng (nếu có) · lượt thô (chưa dựng, chưa nén: hôm nay) · `report.player_day` (đã nén mà không có bản
  dựng: chỉ ròng). Người chơi đọc lượt thô (≤ 31 ngày).

## 7. Phần rút sẵn (S3)

- Phiên cc30 đang dở giữ trong `cc30_slot_session.state` thứ server đã rút mà người chơi chưa thấy (vd. hũ trúng và thứ tự lật
  Thiên Kiếp của Na Tra; phong bao Lì Xì của Lân Sinh; quả đào của Tây Du; …). Hiện `admin_board_reader` **không bao giờ đọc `state`**
  (`THIET-KE-SLOT-CC30.md` §10, V281). S3 đổi điều đó **chỉ cho phiên đang dở** (`status = 1`), qua một hàm đọc riêng; tiền lệ: thế xếp
  Cờ Úp (Q18, V335), bài úp game bài (V211).
- Làn liệt kê, từng bản, phần nào trong `state` là "rút sẵn chưa lộ", và trang hiện nó cạnh phiên ở **Đang chơi** và **Vận hành**
  ("sắp tới"). Phần đã lộ thì đã có ở `shown` của bước.
- Kiểm: bài quyền đổi đúng một chỗ (hàm mới đọc được `state`); `backoffice_app` vẫn không đọc thẳng cột `state`.

### 7.1 Phần rút sẵn của từng bản (khảo sát bước A)

| Bản | Rút sẵn, chưa lộ (trong `state`) | Rút ở · lộ ở | Không bí mật |
|---|---|---|---|
| Na Tra (421) | Thiên Kiếp: `Pick.Board.Winner` (hũ trúng) và `Pick.Board.Reveals[Opened..]` — giá trị các lần mở **theo thứ tự mở**, ô nào được chọn cũng vậy (không phải "ô X chứa gì"); dừng ở giá trị thứ ba của hũ trúng. Mã: 1–4 MINI…GRAND, 33/44 khoá, 5/6/7 = +25/50/100 %, 55/66/77 thưởng khoá (`NaTraLevel.cs:87-107,183-194`) | rút: `JackpotPick.cs:48-74` (từ `NaTraSpin.cs:87-90`, lệnh `:114`), vào state `NaTraGame.cs:169` · lộ: `JackpotPick.cs:102` (qua `NaTraGame.cs:210`), nổ `:216` | `Pick.Cells` (bMx), `Opened`, `BonusPercent`, `Matrix`, `Scatters`, bộ đếm Đại Chiến / Luyện Công (không rút trước: `FreeGame.cs:47-66`, `TopUp.cs:92-107`) |
| Ông Đồ (418) | (a) `Free.Plan` — hũ của lệnh admin: lượt, cuộn, các ô sẽ vào dải (`FreeGame.cs:6,17,26`); (b) **ô 6** của mỗi dải (`Rolls[*]`, `Free.Roll`): ô trượt lên cuộn 5 ở lượt kế — client chỉ vẽ ô 1–5 (`BonusRoll.cs:169-171`) dù khung `bro`/`abro` mang đủ 7 ô (`OngDoFrames.cs:267-268`) | (a) `FreeGame.cs:53-80` (gọi từ `OngDoGame.cs:220`), dùng `:95-99`, bỏ khi nổ `:124-127` · (b) `OngDoSpin.cs:83`, `BonusRoll.cs:203` | ô 1–5 của dải, `Matrix`, lượt còn, tiền vòng |
| Bí Ngô (429) | `JackpotOrdered` (lệnh GRAND) và `Free.JackpotAt` — lượt miễn phí (1–8) sẽ phủ Wild và nổ GRAND | đặt `BiNgoGame.cs:182`, rút `:238` · lộ `:321-322` (`BiNgoSpin.cs:200-221`) | `Moon`, `Matrix`, `FullReels`, bộ đếm |
| Frankenstein (433) | `Free.JackpotAt` (lượt miễn phí đặt 5–8 Pin) và `JackpotChain` (mỗi respin thêm 1–4 Pin tới kín lưới) | rút `FrankensteinGame.cs:190` (→ `:224`), `:252` · dùng `:312-313`, `:396-408`, `:414-425` | `Matrix`, `Megas`, bộ đếm |
| Momotaro (432) | `JackpotOrdered` → `Free.Jackpot`: cờ lệnh (mỗi lượt miễn phí đặt Momotaro + Khỉ WILD cạnh Quỷ Vương tới khi nó gục). **Không rút trước**: bước nhảy của Quỷ Vương rút ngay lượt đó (`MomotaroGame.cs:391`) | đặt `:207` → `:224/:275` · dùng `:392`, `:509-513` | `Progress`, `King`, `Hearts`, bộ đếm |
| Lân Sinh (330) | Lì Xì: `Envelopes.Board.Winner` (tầng hũ trúng) và `Envelopes.Board.Reveals[Opened.Count..]` — theo thứ tự mở, dừng ở phong bao thứ ba của tầng trúng | rút `LanSinhGame.cs:215` (lượt trả tiền; lệnh `:172`) hoặc `:254` (miễn phí), qua `LuckyEnvelopes.cs:95-123` · lộ `LuckyEnvelopes.cs:141` (qua `LanSinhGame.cs:230`), nổ + thưởng kèm `:285-288` | `Opened`, `Lion.Wilds`, `Free`, `Stack` |
| Tây Du (412) | Tiệc Bàn Đào: `Peaches.Board.Winner` và `Peaches.Board.Reveals[Opened..]` (tầng 2–4) | rút `TayDuGame.cs:182` (lệnh `:148`), qua `PeachBanquet.cs:55-83` · lộ `PeachBanquet.cs:101` (qua `TayDuGame.cs:198`), nổ `:239-242` | `Free` (Wild dính, hệ số: không rút trước, `TayDuSpin.cs:192-213`) |
| Tứ Thần Thú (411) | **Không rút trước**: ô rơi và việc của thần thú rút ngay bước đó (`TuThanThuGame.cs:229-233,244-246`). Chỉ có `Target` — đích thanh của lệnh admin (10/30/50/70/350) | đặt `:186/:209/:300`, lái `Choose` `:389-409` | `Grid`, `Collected`, `Ran`, `Steps` |
| Santa (431) | `JackpotOrdered` (lệnh GRAND) và `Free.JackpotAt` — lượt miễn phí có xe trượt nổ GRAND. Quà rút ngay bước hiện nó (`:493-511`) | đặt `SantaGame.cs:222/:398`, rút `:487` (hoặc `:276`), lưu `:368` · lộ `:287-288`, `:513-517` | `Grid`, `Elf`, `Sleigh`, bộ đếm |
| Lộc Mã Như Ý (333) | `Free.JackpotOrdered`: cờ lệnh (mỗi lượt miễn phí đặt Trống + Đồng Mã tới điểm thứ 8). **Không rút trước**: `Board.Left` (quyết bước đi kế) đã hiện (`sSm`) | đặt `LocMaNhuYGame.cs:196/:237` · dùng `:222` | `Paid`, `Free.Points`, `Free.Board` |

7 game `slot_spin` không có phần rút sẵn: lượt và vòng thưởng rút trọn trong một giao dịch rồi ghi một dòng; X2 rút từng lần lật.

### 7.2 `shown` cũng mang phần rút sẵn — quyết định của làn

Mỗi bước ghi `shown.After` vào `state` (§4.1), nên **mọi `shown`** của phiên đang dở cũng mang phần rút sẵn: trong `After`, và Na Tra còn có
cả bàn Thiên Kiếp ngay ở `Spin.Pick` (`PickBoard{Winner,Reveals}`, `NaTraSpin.cs:13`, `JackpotPick.cs:12`) của lượt trả tiền; bước mở ô
của Na Tra, Lân Sinh, Tây Du có `Pick.After.Board` (`JackpotPick.cs:32`, `LuckyEnvelopes.cs:48`, `PeachBanquet.cs:27`). Để "chỉ một hàm đọc
phần rút sẵn" đúng cả với `shown`:
- Hàm đọc lượt / phiên chung (Đang chơi, Lịch sử, xem lại) trả `shown` của **phiên đang dở** đã bỏ mọi khoá `After`, `Winner`, `Reveals`
  (ở mọi độ sâu; mọi bí mật của §7.1 nằm dưới ba khoá đó — đã soát mọi record `shown` của 10 bản). Phiên **đã xong** trả `shown` nguyên
  vẹn: không còn gì chưa lộ, và xem lại Thiên Kiếp / Lì Xì / Tiệc Bàn Đào cần cả bàn.
- Chỉ hàm riêng của §7 đọc `state` (phiên `status = 1`) và trả phần rút sẵn.

### 7.3 Đã làm (bước E, V474)

- `game.slot_admin_ahead(p_ids)`: trả `state` của các phiên **đang dở** trong `p_ids` (null: mọi phiên đang dở, tối đa 500); phiên đã xong
  không bao giờ được trả. Quyền: `admin_board_reader` được `SELECT (state)` trên `game.cc30_slot_session` (tiền lệ Cờ Úp V335) — bài quyền
  đổi đúng một chỗ (`Cc30SlotAdminTests`: `admin_board_reader` đọc được `state`; `backoffice_app` vẫn không, `BackofficeSchemaTests`).
- Hàm đọc chung bỏ `After`/`Winner`/`Reveals` của phiên đang dở bằng `game.slot_admin_seen` (V470, không definer, chỉ `admin_board_reader`
  chạy được).
- Trang đọc `state` theo từng bản (`SlotAhead.tsx`, bảng §7.1): khung vàng "server đã rút sẵn · người chơi chưa thấy" ở Đang chơi, Vận
  hành và khung xem lại phiên đang dở. Kiểm: phiên Na Tra ở Thiên Kiếp — hàm trả hũ sẽ trúng và thứ tự lật, lần mở kế lộ đúng giá trị đầu
  tiên (`SlotSectionAdminTests`).

## 8. Ảnh ký hiệu (S2)

- 7 game `SlotAdmin`: ảnh đã có ở `web/public/minislot/` (Thần Tài là chữ trên nền màu: client vẽ bằng Spine).
- 10 game cc30: chép **nguyên byte** ảnh ký hiệu từ client (`Client/assets/**`), mỗi bản một thư mục, kèm `SOURCES.md` (đường dẫn
  nguồn + sha256), như `public/xidach/SOURCES.md`. Ký hiệu chỉ có dạng Spine/không có ảnh tĩnh ⇒ chữ trên
  nền màu như Thần Tài, ghi trong `SOURCES.md`.
- Lưới vẽ đúng chiều client vẽ (hàng 0 ở dưới với Mini Slot; cc30 theo khung của từng bản) — dẫn `file:dòng` client.

### 8.1 Ảnh và chiều lưới của 10 bản cc30 (khảo sát bước A; client `main` `f94415a8`)

**Chiều lưới, cả 10 bản**: server gửi mảng phẳng; client cắt thành từng cuộn `matrix[cuộn][hàng]` (`cc-common/_restored_scripts/r020/SlotUtils.ts:110-117`,
gọi từ `r011/DataStore.ts:161,170-173`; khung module mới `r084/SlotTableData.ts:34-37`), cuộn trái → phải (`r020/SlotTable.ts:80-87`),
**hàng 0 vẽ ở trên** (`r020/SlotReel.ts:83-93` dựng ô từ dưới bằng `unshift`, `:298-308`; module mới `r084/SlotReelModule.ts:144-151,397-411`).
Khớp với backend (§4.1). **Cách tra ảnh**: khung cũ dựng bảng tên khung ảnh → ảnh từ `listSymbols` của prefab (`r020/SlotSymbol.ts:71-72`,
`r001/utils2.ts:38-45`), tra bằng mã dây (`SlotSymbol.ts:86-88`); khung module mới (Frankenstein, Lộc Mã) tra `symbolSfList` theo mã
(`r083/SlotSymbolResourceManager.ts:73-90`, `r083/SlotSymbolModule.ts:169-178`). Mã dây là chuỗi; `shown` giữ mã số — trang đổi mã số ra
mã dây đúng như hàm `Name`/`Code` của bản (§4.1), rồi ra ảnh.

| Bản | Ảnh trong client (`Client/assets/…`) | Dạng | Lưới · ô (client) | Chiều vẽ (client) |
|---|---|---|---|---|
| Na Tra 421 | `cc30-natra-9929/data/sprites/staticSymbols/normal/<mã>.png` (15: 2–9, 33/44/55/66, A, A1, K) + `…/staticSymbols/topup/J.png`; mã vàng 33…66 là 3…6 ở mức nâng cấp (`r004/SlotReel9929.ts:122-127`) | PNG rời, tên = mã | 5 × 3 (`r000/Config9929.ts:167-168`) | `r004/SlotTable9929.ts:90-96,130-132`, `SlotReel9929.ts:63-75` |
| Ông Đồ 418 | `cc30-ongdo-9932/data/UI/AtlastFiles/StaticSymbols.png` + `.plist` (12 khung: 2–9, A, B, C, K) | atlas, không cắt, không xoay | 5 × 3 (`r001/Config9932.ts:126-127`) | `r005/SlotTable9932.ts:126-127,164-165` |
| Bí Ngô 429 | `cc30-haunted-pumpkins-9801/data/sprites/9801_Symbols/9801_<mã>.png` (12); hệ số Wild "K-2"/"K-3" là lớp phủ (`r004/SlotSymbol9801.ts:42-49`) | PNG rời | 5 × 3 (`r000/Config9801.ts:99-100`) | `r004/SlotTable9801.ts:116-127,191-194` |
| Frankenstein 433 | `cc30-frankenstein-9765/data/Sprites/9765_StaticSymbols/9765_<mã>.png` (12; `A` là khối 2 × 2) | PNG rời | 5 × 3 (`r008/TableModuleConfig9765.ts:21-25`); khối Mega theo chỉ số phẳng, cuộn = ⌊i/3⌋ (`r008/SlotTableData9765.ts:50-87`) | module mới (trên) |
| Momotaro 432 | `cc30-momotaro-9812/data/9812-UI/9812_StaticSymbols/9812_<mã>.png` (17) | PNG rời | **6 × 4**, hàng y = [171, 57, −57, −171] (`r004/SlotTable9812.ts:60-83`) | `SlotTable9812.ts:165-179` |
| Lân Sinh 330 | `cc30-lan-sinhphu-quy-9738/data/sprite/9738_StaticSymbols/9738_<mã>.png` (15) | PNG rời | 5 × 4 (`r001/Config9738.ts:148-149`) | `r005/SlotTable9738.ts:120-130,147-148` |
| Tây Du 412 | `cc30-tayduthankhi2-9947/data/Sprites/StaticSymbols.png` + `.plist` (15 khung; miễn phí đổi 2→B, 3→C, 4→D, 5→E, K→K_FG: `r007/SlotSymbol9947.ts:72-92`) | atlas **có cắt và xoay** | 5 × (3…6) lượt thường, 5 × 3 miễn phí (`r004/Config9947.ts:133-134`, `r004/DataStore9947.ts:58-65`) | `r007/SlotTable9947.ts:241-248,367-373` |
| Tứ Thần Thú 411 | `cc30-tuthanthu-9948/data/Sprites/ManualAtlas/StaticSymbols.png` + `.plist` (9 khung: 2–5, K, T, X, Y, Z) | atlas **có cắt và xoay** | 5 × 5 (`r004/Config9948.ts:122-124`) | `r007/SlotTable9948.ts:106-115` |
| Santa 431 | `cc30-the-xmas-bag-9780/data/sprites/9780_StaticSymbols/9780_<mã>.png` (20; `R4_Red`, `R2_Lost` là biến thể theo sự kiện: `r006/SlotSymbol9780.ts:75-81,152-153`) | PNG rời | 5 × 4 (`r001/Config9780.ts:120-121`) | `r006/SlotTable9780.ts:163-183` |
| Lộc Mã Như Ý 333 | `cc30-gallop-of-prosperity-9756/data/sprites/9756_StacticSymbol/9756_<mã>.png` (17 + 2 ảnh lịch sử; K1/K2 là Wild cả cột 260 × 506: `r011/ExpandWildModule9756.ts:37-39,72`) | PNG rời | 5 × 3 + 2 ô phụ (`r009/TableModuleConfig9756.ts:24-28`; ô phụ: `r010/SlotTableData9756.ts:29-33`, `r011/SlotTableModule9756.ts:83-98`) | module mới (trên) |

Mọi ký hiệu của 10 bản đều có **ảnh tĩnh** (Spine chỉ dùng cho hoạt cảnh thắng) — không bản nào phải dùng chữ trên nền màu như Thần Tài.
**Cách chép**: PNG rời chép nguyên byte vào `web/public/slot/<bản>/`. Ba bản atlas không có ảnh rời ⇒ chép **nguyên byte tệp atlas** (`.png` +
`.plist`) và trang vẽ từng khung bằng CSS (vùng của khung trong `.plist`; khung xoay được xoay lại, khung cắt được đặt lại đúng chỗ trong ô
200 × 200 gốc), không cắt ảnh ra tệp mới. Mỗi thư mục có `SOURCES.md` (đường dẫn nguồn + sha256), như `public/xidach/SOURCES.md`.

## 9. Plan

Mỗi bước: mã + test cơ bản; đột biến chỉ ở phép kiểm đối soát mới và bài quyền (`feedback-test-cost`). Chủ dự án tự thử trên prod.

| Bước | Nội dung | Kiểm |
|---|---|---|
| A ✅ 2026-11-21 | Khảo sát: bảng, `shown`, `state` (phần rút sẵn), ảnh, RTP thiết kế của 17 game ⇒ bổ sung §4, §7, §8 bằng bảng từng game có `file:dòng` | Bảng đủ 17 dòng; mỗi phần rút sẵn dẫn được về mã luật của bản |
| B ✅ 2026-11-21 | Nhóm menu "Slot" + **Tổng quan** + **Đang chơi** (hàm đọc mới) | Số hôm nay trên trang = truy vấn chỉ-đọc trên DB (pg-test; sau deploy, prod `default_transaction_read_only`); bài quyền có dòng mới — đột biến bỏ một `GRANT` ⇒ đỏ |
| C ✅ 2026-11-22 (dòng thật) | **Lịch sử lượt/phiên + xem lại** (ảnh client, §8) | Client thật cục bộ: quay ở ít nhất một game mỗi khung (Mini Slot, slot lớn, mitek, respin, ways, cascade, slotlib), mở trên trang ⇒ lưới khớp đúng thứ client hiện. **Đã làm** (lead duyệt 2026-11-21): `SlotAdminGridTests` (GameHost.Tests) chơi dòng thật của **cả 17 game** bằng kho của game trên pg-test, đọc lại như trang đọc (`SlotSectionAdmin`) và như client nghe (`sbs` / `mx`); `node --experimental-strip-types e2e/slot-admin-grid-rows.mjs` xếp lưới bằng chính mã của trang (`slotGrid.ts`) và so từng ô với cách client xếp (dẫn `file:dòng` trong script) — 355 dòng, 0 lệch. Mini Slot, slot lớn, cascade **chỉ kiểm theo cách này**. Bốn khung cc30 có runner (Na Tra, Bí Ngô, Lân Sinh, Lộc Mã Như Ý) có thêm đường client thật + trang admin thật (`E2E_SLOT_ADMIN=1 node e2e/<bản>-local.mjs` ⇒ `e2e/slot-admin-grid.mjs`), chưa chạy xong trên máy dùng chung (quá tải, `NHAT-KY.md` 2026-11-22) |
| D ✅ 2026-11-21 | **Bảng tổng hợp ngày** (§6) + việc worker + phép kiểm đối soát + **Thống kê** + **Người chơi** | Dựng lại hai lần ra cùng dòng; đối soát mới đột biến ⇒ đỏ; tổng kỳ trên trang = Σ lượt thô cùng kỳ |
| E ✅ 2026-11-21 | **Hũ** + **Vận hành** + **Chỉnh cầu & cài đặt** (chuyển các khối đang có, không đổi hàm ghi) + phần rút sẵn (§7) | Lệnh lượt kế, X2 thua %, bot, bảng ảo vẫn chạy như trước (bài cũ xanh); phiên Na Tra đang ở Thiên Kiếp: trang hiện hũ sẽ trúng, client lật ra đúng hũ đó |
| F ✅ 2026-11-22 | `NHAT-KY.md`, `README.md`, bảng thuật ngữ `CLAUDE.md`, hướng dẫn thử cho chủ dự án (`HUONG-DAN-THU-ADMIN-SLOT.md`) | Lead gộp, deploy (chủ duyệt `--without-ci`), đọc trang trên prod |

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
