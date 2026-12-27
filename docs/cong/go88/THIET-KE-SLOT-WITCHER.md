# Thiết kế: The Witcher (620) trên ngăn xếp slot cc30

Ngày: 2026-12-27 · Trạng thái: ĐÃ LÀM (gói 1 chat 35 đợt 4). Dây: [`HOP-DONG-WITCHER.md`](HOP-DONG-WITCHER.md).

Mục lục: 1 Quyết định · 2 Luật thuần · 3 Phiên và bước · 4 Cược, hũ, tỉ lệ trả · 5 Bảng DB · 6 Can thiệp của admin ·
7 Danh sách hũ công khai · 8 Trang quản trị · 9 Lịch sử · 10 Đối soát và nén · 11 Kiểm thử · 12 Còn lại

## 1. Quyết định

Game Ktek đầu tiên của dòng Hitclub + Go88 ([`KHAO-SAT-KTEK.md`](KHAO-SAT-KTEK.md) §8). Nó dựng lại **ngăn xếp slot cc30**
mà gói dọn 2C đã bỏ (`17a58ee9b`, V732): lấy nguyên khối từ `17a58ee9b~1` rồi sửa cho đủ 9985 — chỉ phần 9985 cần.

Hai thay đổi so với bản cũ:

1. 🔴 **Phương ngữ khung nằm ở một chỗ của tầng khung**, không rẽ nhánh trong game: `Cc30SlotDialect` (`Short` / `Long`)
   giữ tên ô (`cId`/`commandId`, `cd`/`code`, `exD`/`extendData`, `jp`/`jackpot`, `gCN`/`groupChannelName`) và việc có lồng
   `data[serviceId].data` hay không. `ICc30SlotFrames.Dialect` chọn một lần cho mỗi bản; The Witcher là `Long` (biến thể A).
2. **Khoá quỹ mang tiền tố của bản** (`ICc30SlotFrames.PoolPrefix`, `Cc30SlotFrame.PoolKey(prefix, …)`) thay vì ghép từ
   `ServiceId`: 9985 dùng `TWITCHER_JP_`, không phải `9985_`.

Bảng DB, loại tài khoản (AK 67) và loại tham chiếu (RK 25) của họ slot cc30 **vẫn còn trên production** (V732 chỉ xoá công
tắc, lease và hàng cấu hình của 16 game) ⇒ không cần bảng mới. V960 chỉ thêm hàng của 620.

## 2. Luật thuần (`backend/src/Games.Slots/Witcher/**`, không I/O)

Lưới 5 × 3, **243 cách thắng**, trái sang phải từ guồng 1, mỗi cách chỉ trả chuỗi **dài nhất** (`Info_1.png`).

| Ký hiệu | id | 3 ô | 4 ô | 5 ô |
|---|---|---|---|---|
| Ciri | 1 | 88 | 218 | 688 |
| Renfri | 2 | 68 | 168 | 388 |
| Sabrina | 3 | 38 | 80 | 188 |
| Jaskier | 4 | 30 | 40 | 88 |
| Đá quý | 5 | 16 | 32 | 60 |
| Túi tiền | 6 | 12 | 24 | 50 |
| Cuộn giấy | 7 | 10 | 20 | 40 |
| Sách | 8 | 8 | 16 | 32 |
| Sói | 9 | 6 | 12 | 24 |
| Vuốt | 10 | 4 | 8 | 16 |
| Đinh ba chạc | 11 | 2 | 4 | 8 |

Số là **xu**, nhân với số cách; tiền = số cách × xu/cách × xu của mức cược.

- **Scatter** (ô `"A"`, id 12): chỉ guồng 2-3-4; 3 ô mở **8 vòng miễn phí** (`Info_3.png`).
- **Geralt** (ô `"K"`, id 13): hoang dã, thay mọi ký hiệu trừ Scatter. Trong vòng miễn phí, Geralt **luôn phủ kín guồng 3**
  suốt cả 8 lượt.
- **Phép / Triss–Yennefer** (ô `"K1"`, id 14): hoang dã **chỉ ở vòng miễn phí**, chỉ guồng 1 và 5. 🔴 Mỗi lá K1 **đếm thành
  `fwm` bản sao** của ký hiệu trên guồng đó (chốt từ bản ghi, HOP-DONG-WITCHER.md §5) — cài bằng
  `Ways.Read(cells, rows, wilds)` với `WildCount(Geralt, 1)` và `WildCount(Magic, multiplier)`.
- **Vạch phép**: nhân bắt đầu ×2; mỗi lá K1 rơi lấp một trong **4** vạch; đầy vạch thì nhân +1 và vạch về 0.
- **Song kiếm** (ký hiệu phụ, `Info_4.png`): **5 ô** trên cả 5 guồng thì nổ hũ. Rơi độc lập với lưới, 1/12 mỗi guồng.

## 3. Phiên và bước

Một phiên = một vòng tính tiền + (nếu mở) 8 vòng miễn phí.

- Vòng tính tiền nổ hũ ⇒ **phiên kết thúc ngay ở bước đó** (không có bước nào sau).
- Vòng tính tiền ra 3 Scatter ⇒ phiên mở, chờ 8 lệnh `fg`.
- 🔴 **Một bước = một giao dịch sổ cái** (`Cc30SlotSessionStore`): tiền cược ra, tiền trả vào, phần góp hũ, phần hũ nổ, bù
  quỹ về mức gieo — tất cả trong một giao dịch, khoá chống trùng `cc30slot:<phiên>:<bước>`. Mất mạng giữa chừng thì vòng
  miễn phí còn dở **sống nguyên** trong `game.cc30_slot_session`; client vào lại đọc nó ở khoá `<userId>` của khung vào bàn.

## 4. Cược, hũ, tỉ lệ trả

| Bậc | Khoá | Tổng cược | Xu | Góp quỹ 1 % |
|---|---|---|---|---|
| 1 | `10` | 1.000 | 50 | 10 |
| 2 | `20` | 5.000 | 250 | 50 |
| 3 | `30` | 10.000 | 500 | 100 |
| 4 | `40` | 30.000 | 1.500 | 300 |
| 5 | `50` | 100.000 | 5.000 | 1.000 |

🔴 **MỘT quỹ cho cả 5 bậc** (không phải một quỹ mỗi bậc như họ cc30): quỹ của **bậc 1**, gieo 10.000 xu của bậc đó =
**500.000**, vì client chỉ đọc được một khoá `TWITCHER_JP_GRAND` (HOP-DONG-WITCHER.md §2, §7; `WitcherGame.PoolLevel`,
V961 — V960 từng gieo cả 5 bậc). Góp quỹ **100 phần vạn = 1 % của tổng cược chính vòng đó**, bậc nào cũng vào quỹ ấy.
Một bậc hũ (GRAND).

**Tỉ lệ trả** (`WitcherRtpTests`, hai cách khớp nhau). Hạt giống là số xu cố định của bậc 1 nên phần hũ **nhỏ dần khi cược
lên**; hai đầu thang đều trong dải:

| Phần | Bậc 1 (cược 1.000) | Bậc 5 (cược 100.000) |
|---|---|---|
| Cách thắng vòng tính tiền | 0,640301 | 0,640301 |
| Vòng miễn phí | 0,299121 (1 trên 364,4 vòng; một lượt mở đáng 109,01 × cược) | 0,299121 |
| Hũ (1 trên 284.379 = (7/8) × (1/12)^5, cộng 1 % góp quỹ) | 0,011758 | 0,010018 |
| **Tổng** | **0,951180** | **0,949440** |

Mô phỏng 2.000.000 vòng (hạt `Xoshiro(9_985_620)`): cách thắng 63,8877 % ± 0,1081 %, cùng vòng miễn phí 94,3197 % ± 0,5465 %
— nằm trong dải **94–96 %** lead chốt.

## 5. Bảng DB

Dùng lại nguyên bảng của họ slot cc30 (đã có trên production): `game.cc30_slot_session`, `…_step`, `…_pool`, `…_force`,
`…_lever` (V280–V283).

**V960** (EF `20261228160000_Witcher`) chỉ thêm hàng của 620: 5 quỹ GRAND (một mỗi bậc cược, mức gieo 10.000 xu, góp 100
phần vạn), một hàng `game.game_switch` **ĐÓNG**, một hàng `game.session_game`. Không backfill, không `ALTER TABLE`.

**V961** (EF `20261228161000_WitcherOnePool`) sửa chỗ V960 đoán sai (xem §4 và HOP-DONG-WITCHER.md §7):

- thêm cột `game.cc30_slot_session.pool_level` — bậc cược của **quỹ** ván chơi cho, viết lúc mở ván từ `ICc30Slot.PoolBet`;
  backfill `= bet_level` cho mọi dòng cũ (**tắt đúng trigger `trg_cc30_slot_session_guard` quanh `UPDATE`** vì nó từ chối
  mọi thay đổi trên ván đã kết thúc — CLAUDE.md §4, bài học V554), rồi `SET NOT NULL`, `CHECK 1..9`, `GRANT INSERT` cho vai
  runtime; cột vào bộ bất biến của trigger (`CREATE OR REPLACE`);
- thay `game.slot_admin_jackpots` của V474: hai mối nối đọc quỹ của một lần nổ theo `s.pool_level` thay vì `s.bet_level`
  (nếu không, nổ từ ván bậc 5 không tìm ra quỹ nào); `GRANT SELECT (pool_level)` cho `admin_board_reader`;
- xoá 4 dòng quỹ của bậc 2-5 cùng tài khoản sổ cái rỗng của chúng, sau khi **khẳng định** chưa cái nào được ghi
  (`RAISE EXCEPTION` nếu số dư ≠ 0 hoặc `entry_seq > 0` — tiền trong quỹ thì phải trả về bằng một giao dịch sổ cái, không
  xoá tài khoản; migration này không làm việc đó, nó dừng deploy).

Đột biến đã thử (CLAUDE.md §4): bỏ hai dòng `DISABLE/ENABLE TRIGGER` ⇒ `WitcherOnePoolMigrationTests` **đỏ** (migration chết
trên ván đã kết thúc); khôi phục rồi dựng lại `--no-incremental` ⇒ **xanh**.

## 6. Can thiệp của admin (sandbox, `docs/TINH-NANG-CHO-PHEP.md`)

`game.cc30_slot_force` — một lệnh đặt trước cho **đúng một** vòng tính tiền kế tiếp của người chơi, dùng xong là hết:

| `kind` | Nghĩa | `tier` |
|---|---|---|
| 1 `Jackpot` | song kiếm đủ 5 ô ⇒ nổ hũ | bắt buộc `Grand` |
| 2 `FreeGame` | 3 Scatter ⇒ mở 8 vòng miễn phí | phải rỗng |
| 3 `Nothing` | không trả gì, không mở gì | phải rỗng |

`game.cc30_slot_lever.auto_lose_bp`: tỉ lệ auto thua (phần vạn, 0…10.000) — trang **Auto thua** riêng, không nằm ở trang
chỉnh cầu (chủ chốt). `outcome_from` của phiên ghi nguồn kết quả (`Forced` / `Drawn`) để trang quản trị và đối soát đọc.

## 7. Danh sách hũ công khai

`GET /api100/gameapi/public/jackpot/all` kê GRAND của mỗi quỹ khi công tắc 620 mở, bậc nhỏ trước
(`Cc30SlotPoolReader.ReadIconPoolsAsync`); The Witcher có **một quỹ** nên đúng một dòng, của bậc 1. Game đóng thì không dòng
nào. Sảnh đời B đọc hũ ở khung 10000 keyed — cùng khoá, cùng số, xem HOP-DONG-WITCHER.md §7.

## 8. Trang quản trị

Năm tuyến `/api/admin/cc30-slots*` (`AdminCc30SlotEndpoints`) trên các hàm `SECURITY DEFINER` của V282, chủ sở hữu là vai
`result_setter` / `admin_board_reader` (không phải chủ DB): đặt lệnh, huỷ lệnh, đặt auto thua, bảng theo dõi, danh sách game.
Bảng theo dõi kể: công tắc, auto thua, quỹ (The Witcher: một), số phiên theo nguồn kết quả, theo ngày, theo người chơi, ai
đang chơi, lệnh đang chờ, phiên gần đây. Giao diện React của họ slot cc30 **chưa dựng lại** (gói 2).

## 9. Lịch sử

`HistoryRounds.Cc30SlotsAsync`: một dòng cho mỗi phiên đã kết thúc, mã **`#WT<số>`**, "Dịch Vụ" = **The Witcher** (tên của
chính client, LOBBY:106). Cột kết quả nói bằng lời của bản: `Vòng miễn phí`, `Săn Tiền Thưởng - nổ hũ GRAND`, hoặc rỗng khi
phiên không mở gì. Phiên còn mở **chưa có dòng nào**.

## 10. Đối soát và nén

`Cc30SlotReconciliation` (6 phép kiểm + 1 thông báo) đã về lại `ReconciliationCatalog`; RK 25 và AK 67 rời `RetiredKinds`
(`ReconciliationClaimsTests`). 🔴 Ba câu của nó nối ván với quỹ theo `s.pool_level`, **không** `s.bet_level` (V961): ván bậc 5
đụng quỹ bậc 1 là chuyện bình thường của bản này. `Cc30SlotReconciliationTests` có bài riêng cho đúng ca đó — chạy sạch khi
đúng, và cả hai phép kiểm kêu tên khi ván bị sửa thành "chơi cho quỹ bậc 5".

Nén (V281, loại tham chiếu `cc30slot`): phiên đã kết thúc quá 30 ngày đi trọn — bước, lệnh admin, giao dịch sổ cái —, phiên
mới nhất của game được giữ, phiên đang mở không bao giờ bị đụng; không một số dư nào chuyển, không một đời người chơi nào
lệch một xu.

## 11. Kiểm thử

| Bộ | Kết quả |
|---|---|
| `Games.Slots.Tests` lọc `*Witcher*` | 74/74 (luật, bảng trả ghim theo ảnh, 5 phiên bản ghi, RTP) |
| `Platform.Ledger.Tests` lọc `*Cc30Slot*` (PostgreSQL thật) | 36/36 (lược đồ, đường tiền, lịch sử, đối soát, nén) |
| `Platform.Identity.Tests` lọc `*Cc30Slot*` | 5/5 (trang quản trị, danh sách hũ công khai) |
| `Platform.Architecture.Tests` | 120/120 (tên đã nghỉ hưu, cửa Caddy) |
| `Platform.Admin.Tests` lọc `*AdminHostListing*` | 2/2 (đã chép lại 2 tệp frozen) |
| `Platform.GameHost.Tests` lọc `*Composition*` | 4/4 (đã ghi lại 2 golden `hitclub`; `sunwin` **không đổi**) |
| `Platform.GameHost.Tests` lọc `*Witcher*` | 10/10 (khung golden + **đầu–cuối qua socket thật**: `WitcherGatewayTests`) |
| `Platform.GameHost.Tests` lọc `*Cc30*` | 89/89 (cửa cc30, khung họ slot, khai báo cược của ghế) |
| `Platform.GameHost.Tests` lọc `*MaintenanceWords*` | 3/3 (620 vào danh sách game production chạy) |
| `Platform.Api.Tests` trọn bộ | 193/193 (đã ghi lại 2 golden `worker.*`: bộ đối soát thêm `Cc30SlotReconciliation`) |

`WitcherGatewayTests` là bài **đầu–cuối** mà CLAUDE.md §4 đòi cho từng tuyến client: host game thật trên cổng đời B, DB thật,
socket cc30 thật. Nó đi qua kênh hũ (`jud`), khung vào bàn, vòng tính tiền thường, vòng miễn phí mở bằng lệnh rồi chơi trọn 8
lượt, socket mở lại (phiên được nối từ khung vào bàn), `glt`, hũ nổ bằng lệnh kèm `wallet-updated`, bốn tuyến REST lịch sử, và
ba mã từ chối `0029` / `0001` / `0007` — tất cả bằng **tên ô dài** của biến thể A, mỗi bước kiểm sổ cái cân bằng tới từng xu.

**Đột biến** (CLAUDE.md §4): đổi bảng trả `Ciri` 688 → 680 ⇒ 2 bài đỏ; đổi `Túi tiền` 12 → 11 ⇒ 6 bài đỏ (gồm RTP, bản ghi
phiên 0 và 4, và bài "cách thắng không có K1 thì nhân 1.0"). Khôi phục bằng **ghi tệp mới** (mtime = bây giờ) rồi chạy lại
trên bản dựng `--no-incremental`: 74/74 xanh.

## 12. Còn lại

- Gói 2: trang React của họ slot cc30 (`Cc30SlotPanel.tsx` và các mảnh ở `AutoLose.tsx`, `MiniSlot.tsx`, `SlotAhead.tsx`,
  `SlotParts.tsx`, `api.ts`, `gameNames.ts`) + tài liệu hai trang "thêm một slot Ktek vào cổng" kèm dải V và mốc EF đề xuất
  cho 12 game còn lại.
- Chơi thử trên client thật (gói chạy thử của lead, `f5b0991e5`).
