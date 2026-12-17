# Thiết kế — RỒNG HỔ (Dragon Tiger, gid 507), đi hết đường tiền
Ngày: 2026-10-28 · Trạng thái: 🟢 HIỆN HÀNH — thiết kế server Rồng Hổ; chủ dự án duyệt plan + Q1–Q4 ngày 2026-10-28 (§12). Chưa dựng.

> **Host 507 đã gỡ ở 2E** (gói dọn 2E, V734, 2026-12-17): host, dây Dual (`Platform.Protocol/RongHo`), bàn ảo + bot chat + Vinh danh
> ảo, trang admin (chỉnh cầu, nổ hũ), lệnh `jackpot-pop 507` của worker và công tắc compose — §2 hàng Giao thức và Host, §6, §7, §8
> phần admin và lệnh nổ. Còn: luật `Games.RongHo` (§3), kho ván `game.rongho_*` (V100–V105, §4), đường tiền (§5), đối soát và nén
> (§9), tham chiếu sổ cái RK 12 / ký quỹ AK 25. Bản cổng sau này dùng gid 2507 (`KE-HOACH-DON-SUNWIN.md` mục 10).

Hợp đồng dây: `docs/HOP-DONG-RONG-HO.md`. Khuôn: Bầu Cua Lộc Thú (`docs/THIET-KE-BAU-CUA.md`, gid 16 — cùng cổng Dual, cùng hình
khung 202/900/901/904/907/908). Chính sách can thiệp: `docs/TINH-NANG-CHO-PHEP.md`. Bot: `docs/THIET-KE-BOT-CHUNG.md` §3.1 (loại 1).

Mục lục: 0 Tóm tắt · 1 Phạm vi · 2 Kiến trúc · 3 Luật thuần · 4 Lược đồ · 5 Đường tiền · 6 Người lái / kể / cổng · 7 Bàn ảo ·
8 Giai đoạn 2 (set kết quả, auto-lose, hũ) · 9 Kiểm chứng · 10 Lộ trình · 11 Đụng tệp dùng chung · 12 Quyết định

## 0. Tóm tắt
Game nhà cái: mỗi ván chia **một lá Rồng, một lá Hổ** (8 bộ bài, xáo mới mỗi ván, RNG mật mã lúc MỞ ván); lá cao hơn thắng, A nhỏ
nhất, K lớn nhất, cùng hạng = Hòa. 7 cửa: Rồng, Hổ (2× gồm vốn), Hòa (10×), Rồng/Hổ Đen/Đỏ (4×, thắng khi bên đó thắng VÀ lá bên đó
đúng màu); **Hòa ⇒ hoàn vốn sáu cửa còn lại**. Client nói đúng giao thức cổng Dual (zone `"ShakeDisk"`, plugin `"DragonTigerPlugin"`)
trên socket riêng ⇒ cắm vào `/ws/dual` như một `IDualGame`, vá client một chỗ để trỏ socket về đó. Tiền đi sổ cái như Bầu Cua (ký
quỹ theo ván, quyết toán một giao dịch). Bàn ảo loại 1 + bot chat + Vinh danh ảo như Lộc Thú. Giai đoạn 2 cùng nhánh: set kết quả,
auto-lose, hũ Mô hình A.

## 1. Phạm vi
- **Làm:** bundle `rongho`, gid **507** (`HOP-DONG-RONG-HO.md` §1.1). Một bản ⇒ mã ở **tầng họ** `RongHo` (luật CLAUDE.md "họ/bản":
  bản thứ hai đến thì tách ngay). Bảng có cột `game_id`, tầng họ không ghi cứng gid (bộ lưu ván nhận gid).
- **Không làm:** `c5-rongho-livestream` (gid 320, họ C5 — `HOP-DONG-RONG-HO.md` §1.2).

## 2. Kiến trúc (chép khuôn Bầu Cua, viết bên cạnh — không tách lõi chung)

| Tầng | Chỗ | Nội dung |
|---|---|---|
| Luật thuần | `backend/src/Games.RongHo` (mới) | `Card`, `Shoe`, `Coup`, `Gate`, `Paytable`, `RoundRules`, `BetAdmission`, `RoundSchedule`, `AutoLose` — không I/O, không đồng hồ, RNG tiêm (`IRandomSource`) |
| Giao thức (đã gỡ ở 2E) | `Platform.Protocol/RongHo/` | `RongHoWire` (plugin, số lệnh, coins), `RongHoFrames` (mọi khung qua `DualFrames.Extension(507, …)`) + khung vàng |
| Lưu ván + sổ cái | `Platform.Infrastructure/Games/RongHo/` | `IRongHoRoundStore`/`RongHoRoundStore` (mở/khoá/quyết toán/huỷ-hoàn, cược theo lô), `RongHoHistoryStore`, `RongHoRecords` |
| Host (đã gỡ ở 2E) | `Platform.GameHost/Games/RongHo/` | `RongHoDriver` (lease), `RongHoRoundView`, `RongHoBetWriter`, `RongHoNarrator` + `RongHoWatcher`, `RongHoCommands` (`RongHoDualGame : IDualGame`), bàn ảo, bot chat, Vinh danh ảo, `RongHoHosting` |
| Đối soát | `LedgerReconciler.RongHo.cs` + nhánh enum `ReconciliationReport` | §9 |

Đăng ký trong `Program.cs` sau `AddRealtimeEndpoints` (như Bầu Cua). `DependencyRulesTests.GameRuleProjects` thêm `Games.RongHo`.

## 3. Luật thuần (`Games.RongHo`)

### 3.1 Lá, bộ bài, ván
- `Card(Rank 1..13, Suit Spades|Clubs|Diamonds|Hearts)`; `IsBlack` = Spades/Clubs. Dây: `Wire()` → `"as"…"kh"` (hợp đồng §3.2).
- `Shoe`: 8 bộ = 416 lá; rút **cặp có thứ tự không hoàn lại** (lá Rồng chỉ số `i ∈ [0,416)`, lá Hổ `j ∈ [0,415)` bỏ qua `i`) bằng
  `IRandomSource` (production: `CryptoRandomSource`). Không giữ shoe giữa các ván (client không có sự kiện "đổi shoe"; ván độc lập).
- `Coup(DragonCard, TigerCard)`: `Winner` ∈ {Dragon, Tiger, Tie}; `ResultCode` 1/2/3 (dây `gr`); `WinningGates` (vd. `{Dragon,
  DragonBlack}`; Hòa `{Tie}`) — dây `rs` của lịch sử.

### 3.2 Cửa và bảng trả (Q1, chủ dự án chốt 2026-10-28)
`Gate`: `Dragon=1, Tiger=2, Tie=3, DragonBlack=4, TigerBlack=5, DragonRed=6, TigerRed=7` (= `eid`).
`Paytable.ReturnMultiple(gate, coup)` (số lần cược trả về, gồm vốn):

| Kết cục | Rồng | Hổ | Hòa | Rồng Đen | Hổ Đen | Rồng Đỏ | Hổ Đỏ |
|---|---|---|---|---|---|---|---|
| Rồng thắng, lá Rồng đen | 2 | 0 | 0 | 4 | 0 | 0 | 0 |
| Rồng thắng, lá Rồng đỏ | 2 | 0 | 0 | 0 | 0 | 4 | 0 |
| Hổ thắng, lá Hổ đen | 0 | 2 | 0 | 0 | 4 | 0 | 0 |
| Hổ thắng, lá Hổ đỏ | 0 | 2 | 0 | 0 | 0 | 0 | 4 |
| Hòa | **1** | **1** | 10 | **1** | **1** | **1** | **1** |

### 3.3 Xác suất và RTP chính xác (8 bộ, cặp có thứ tự: 416 × 415 = 172.640)
- Hòa: 416 × 31 = 12.896 ⇒ **31/415 ≈ 7,470 %**. Rồng thắng = Hổ thắng = 79.872 ⇒ 46,265 %; trong đó lá bên thắng đen = đỏ = 39.936.
- RTP: Rồng = Hổ = (2·79.872 + 12.896)/172.640 = **1 (100 %)**; mỗi cửa màu = (4·39.936 + 12.896)/172.640 = **1 (100 %)**; Hòa =
  10·12.896/172.640 = **62/83 ≈ 74,70 %**. ⇒ Nhà cái chỉ có biên ở cửa Hòa; cửa chính hoà vốn kỳ vọng (ý chủ dự án: theo đúng ảnh client).
- Test vét cạn 52 × 52 lá khác nhau theo trọng số (8·8 khi khác lá, 8·7 khi trùng lá) ⇒ tổng 172.640, RTP từng cửa bằng **phân số**
  trên — kiểm bằng số nguyên, không số thực.

### 3.4 Quyết toán, nhận cược, lịch
- `RoundRules.Settle(bets, coup)` → mỗi người: Σ `stake × ReturnMultiple`; `HouseNet` = Σ stake − Σ trả. Số nguyên `long`; không chia.
- `BetAdmission` (Q2 = như Bầu Cua): tối thiểu **1.000** mỗi lần; trần **100.000.000 mỗi (người, cửa, ván)**; chỉ khi ván đang mở
  cược; `eid` ∈ 1..7; số ≤ 2^53 − 1. Lô 1953: nhận từng cửa theo thứ tự, cửa vượt trần/thiếu tiền ⇒ lỗi `{cmd:1,mgs}` cho cửa đó (như
  Bầu Cua — xác nhận lại `BauCuaBets` khi dựng).
- `RoundSchedule.Default` (hợp đồng §6): mở 0 s (904) → nhận cược 2,5 → **20 s** → lộ bài 907 ở **20,5 s** → quyết toán + 908 ở
  **24,5 s** → ván kế **32 s**. Lịch chép vào dòng ván lúc mở. Chưa có số đo live (Rồng Hổ Sunwin chưa bắt gói) — chỉnh khi thử với
  client thật.

## 4. Lược đồ (migration `V0xx_rongho.sql` — số thật đánh lúc gộp, sau mọi migration trên `main`)
- Bảng (khuôn V021 Bầu Cua, có `game_id`): `game.rongho_round` (máy trạng thái `open→closed→settled`, `open→voiding→voided`, trigger
  cấm bước sai, chỉ mục "một ván sống mỗi game", `UNIQUE(game_id, gn)`; **lá Rồng/Hổ lưu lúc MỞ**, mốc `opens_at/locks_at/reveals_at/
  settles_at`), `game.rongho_round_player`, `game.rongho_round_gate` (tổng thật mỗi cửa), `game.rongho_bet`.
- Sổ cái: `AccountKind.RongHoRoundEscrow` = **25** (`rong_ho_round_escrow`), `LedgerReferenceKind.RongHoRound` = **12**. Dùng lại giao
  dịch `Bet 20 / Settle 21 / VoidRefund 22` (nén P7b từ chối loại lạ). 🔴 Số 25/12 chứ không 24/11: làn Baccarat (`game/baccarat`, chưa
  gộp) đã đề xuất 24/11 — ai gộp sau đánh lại số lúc gộp.
- `game.lease (507)`; `game.game_switch (507, ĐÓNG)` — chủ dự án mở bằng `worker game-switch 507 open`.
- Nén P7b (khuôn V022): thêm tham chiếu 12 vào `ck_compaction_batch_kind` + các hàm nén "giữ ván mới nhất theo game".
- `GameSwitchStore.StatusSql` thêm `rongho_round` (`GameStatusCoverageTests` bắt buộc); quyền `platform_app` theo cột.

## 5. Đường tiền (CLAUDE.md §3 — không thương lượng; khuôn `BauCuaRoundStore`)
- **Cược:** host gom lô; mỗi lô một giao dịch qua `PostWithinLockedAsync`: khoá `account_id` tăng dần, số dư đọc **trong** giao dịch có
  khoá, −stake `player_main` / +Σ `rong_ho_round_escrow(round)`, dòng `rongho_bet` + vị thế + tổng cửa, khoá chống trùng
  của lô `rh:bet:{round}:{batch key}` với intent ghi đủ nội dung lô (khuôn Bầu Cua); một yêu cầu gửi lại gặp (ván, người, idx)
  đã có (`UNIQUE`), idx 62 bit ngẫu nhiên do server sinh — bài học Bầu Cua. Ván phải còn `open` (UPDATE có điều kiện).
- **Khoá** (20 s): `open → closed` có điều kiện, KHÔNG tiền. **Quyết toán** (cuối pha kết quả, 24,5 s): `closed → settled` + MỘT giao
  dịch nhiều bút toán: escrow → `player_main` từng người theo `RoundRules.Settle`; phần dư escrow ↔ `house_capital` theo `HouseNet`
  (âm thì nhà cái bù vào escrow); escrow về 0; tổng bút toán = 0 (ràng buộc hoãn tới COMMIT). Khoá `rh:settle:{round}`.
- **Huỷ-hoàn:** lỡ giờ khoá / mất lease quá hạn ⇒ `open → voiding → voided`, hoàn đủ từng cược, khoá `rh:void:{round}`; client nhận 310.
- Chỉ báo 908 / số dư ra client **SAU COMMIT**. Lỗi không rõ ⇒ gửi lại cùng khoá (hợp đồng lỗi ba loại của P1).
- Không lộ kết quả sớm: `dra/tig/gr/rs` chỉ trong khung sau `reveals_at`; bài không bao giờ vào log.

## 6. Người lái, người kể, cổng (đã gỡ ở 2E)
- **Người lái** `RongHoDriver` (khuôn `BauCuaDriver`): lease `game.lease(507)` (rào epoch), vòng bước + keepalive; khôi phục ván dở khi
  khởi động; `IDrainParticipant` trao lease, không void (L5 cổng Dual).
- **Người kể** ở MỌI gamehost (khuôn `BauCuaLocThuNarrator`): đọc DB theo nhịp (~250 ms + gợi ý bus), phát 202/200/904/901 (nhịp 400 ms)
  /907/908 cho watch trên host đó; nhớ theo socket kết quả soi cầu đã giao (hợp đồng §7); ảnh chụp khi tụt.
- **Cổng:** `RongHoDualGame : IDualGame` — `GameId = 507`, `Plugins = ["DragonTigerPlugin"]`, lệnh 1950/1951/900/1953/102/1969/1954/
  1960/1963 (hợp đồng §4). Ngân sách theo người chơi như Lộc Thú (900 + 1953: 10 rồi 1/200 ms, Ordered, vượt ⇒ "Thao tác quá nhanh, vui
  lòng thử lại."; 102 Droppable 3 rồi 1/2 s; 1960 Foldable — client tự gửi dồn dập). Công tắc game đọc lúc 1950: đóng ⇒ 369 (màn bảo
  trì của client, tự nối lại 6 s/lần tới khi có 904).
- **Chat:** 102 ≤ 65 ký tự (ô nhập client), phát cho mọi watch trên host; 1969 trả ≤ 25 dòng host đã kể (bộ nhớ, không DB).
- **Lịch sử 1954** từ `rongho_bet`/vị thế (ròng có dấu, `rs` chuỗi mã cửa thắng); **Vinh danh 1960**: ngày kinh doanh
  (`Asia/Ho_Chi_Minh`), 10 dòng theo tiền thắng ròng, đọc từ bộ đệm làm mới theo nhịp (client hỏi mỗi 202/200/907).

## 7. Bàn ảo loại 1 + bot chat + Vinh danh ảo (Q3, chủ dự án chốt 2026-10-28: "đủ như Lộc Thú") — đã gỡ ở 2E
- Mẫu `THIET-KE-BOT-CHUNG.md` §3.1 nguồn ghế (b): **tên kind 3** từ `CrowdNames` (không ví, không đăng nhập), tiền ẢO trong bộ nhớ host,
  **0 dòng DB/sổ cái** cho khách (bất biến, có test + e2e).
- 202 liệt kê HẾT (`ruc` 0); client tự xếp **6** người giàu nhất vào ghế. Ứng viên ghế `Crowd__Uses__507__Seats` (đề xuất 11 tên × ~14
  phút, tiền đều theo log 20–200 tr — dải `BotSeats` chung), khách đứng `…__Guests` (~90 × độ đầy `BotAudience` 507, ~6,4 phút, chặn
  dưới ứng viên ghế nghèo nhất), người đua `…__Racers` 20. Số cụ thể chốt bằng **mô phỏng** trước khi ship (đích đổi ghế ~0,6/ván như
  Lộc Thú).
- Cược ảo của khách (khách đứng cũng cược, như Lộc Thú): tỉ lệ cửa đề xuất Rồng 38 % · Hổ 38 % · Hòa 6 % · mỗi cửa màu 4,5 % (không có số
  đo live — chỉnh sau); mệnh giá theo bảng Lộc Thú; tiền thắng ảo tính bằng **kết cục thật** qua `Paytable`; sàn cược ghế như Lộc Thú.
- Bot chat (`RongHoChatVoice`: ≤ 65 ký tự, `emo_1..16`). Ban đầu thưa như Lộc Thú (Q3). **Từ 2026-10-29 sôi như Xóc Đĩa / Sicbo
  (Q11)**: gọi cửa 30 %, phản ứng 40 %, câu vu vơ mỗi 3–6 s, trần `ChatPerMinute` 20 dòng/phút, dồn tối đa 5. Vinh danh ảo khuôn
  `BauCuaLocThuVirtualTop` — số bịa CHỈ trong 1960.
- Công tắc `RongHo:Bots:Enabled / ChatEnabled / ChatPerMinute / VirtualTopEnabled` mặc định TẮT trong mã; production bật trong
  `deploy/compose.yml` cùng commit với các dòng `Crowd__Uses__507__*`.

## 8. Giai đoạn 2 — cùng nhánh, sau khi lõi lên production (Q4, chủ dự án chốt 2026-10-28)

Phần host, trang admin và lệnh nổ của worker đã gỡ ở 2E; bảng (`rongho_result_override`, quỹ hũ 507) và đối soát còn.

- **Set kết quả một ván** (khuôn V046–V048 Bầu Cua): bảng `game.rongho_result_override` (tối đa một lệnh chờ mỗi game); admin chọn **lớp
  kết cục** (Rồng/Hổ thắng + màu lá bên thắng, hoặc Hòa) hoặc hai lá đích danh; áp **lúc khoá** (bài chưa lộ): rút cặp ứng viên bằng RNG
  mật mã tới khi khớp lớp, thay bài đã lưu lúc mở — trong cùng giao dịch khoá. Ép kết quả chỉ đổi kết cục, không đổi cách ghi sổ.
- **Auto-lose** qua `game.result_control(507)` dùng chung: `AutoLose.Worst` chọn trong K cặp ứng viên cặp có `HouseNet` lớn nhất.
- Trang admin (khuôn `BauCuaResultAdmin` + `baucua_admin_table`): bảng ván hiện tại, tổng cửa, đặt lệnh.
- **2a — đã làm (2026-10-29, deploy `74dfa7e` cùng ngày; chỗ khác thiết kế ghi rõ):**
  - **Migration V102** (`20261029110000_RongHoResultOverride`, đóng dấu sau V140 và V130 / V131 của Lô Đề lúc gộp `main`). Gồm hai phần:
    - Bảng `game.rongho_result_override`: `coup_kind` 0..4 (`CoupKind`) **hoặc** `dragon_card` + `tiger_card` 0..51.
      `CHECK` bắt đúng một trong hai. Mỗi game chỉ một lệnh chờ. `backoffice_app` ghi lệnh, `platform_app` chỉ đóng dấu đã áp.
    - Hàm `game.rongho_admin_table` (SECURITY DEFINER, chỉ đọc). Lá bài chỉ hiện khi ván đã khoá (status 2).
  - **Bước khoá** (`RongHoRoundStore.CloseAsync` → `ApplyPendingResultAsync`): lệnh chờ đi **trước** auto-lose, trong cùng savepoint
    `result_control`. Lệnh được đóng dấu `applied` cho đúng ván đó trong cùng giao dịch khoá.
    - Áp cả khi **không ai cược** (như Bầu Cua / Xóc Đĩa). Auto-lose thì vẫn chỉ áp khi có cược.
    - Đọc lệnh lỗi ⇒ quay về savepoint, khoá ván bằng bài của shoe, lệnh vẫn chờ.
  - **Khác thiết kế**: không "rút tới khi khớp lớp" mà dùng `Shoe.DealOf(kind)`: một lần rút đều trên mọi cặp của lớp, không vòng
    thử. Phân phối như nhau, giống cách auto-lose rút.
  - **Admin**:
    - API: `GET/POST/DELETE /api/admin/games/507/rongho-result` và `GET …/rongho-table`. Id khác 507 trả 404. Superadmin + CSRF
      + audit `rongho.result.set` / `.set.refused` / `.clear`.
    - SPA: trang "Rồng Hổ" trong nhóm Chỉnh cầu (chọn theo kết cục hoặc hai lá đích danh). 507 có thêm ở trang "Auto thua".
  - **Chưa làm**: hũ (2b) — màu viên đã chốt (Q5).
- **Hũ Mô hình A** (`THIET-KE-HU.md`): quỹ hũ ảo 507, chỉ nổ khi admin set; khung 207/206/1963 (hợp đồng §8). Ghép màu viên ↔ cửa
  (**chủ dự án chốt 2026-10-29, Q5**): vàng ↔ Rồng, tím ↔ Hổ, xanh ↔ Hòa (màu tranh của ba ô cược); ván nổ hiện 5 viên cùng màu cửa thắng, ván
  thường không bao giờ 5 viên cùng màu.

- **2b — hũ Mô hình A: đã làm 2026-10-29, deploy `74dfa7e` cùng ngày (chủ dự án DUYỆT plan, Q7–Q8). Chỗ khác plan:**
  - Ván có lệnh set kết quả cũng huỷ lệnh nổ, với lý do riêng: thêm overload `JackpotStore.CloseRoundWithinAsync(…, forced, …)` +
    `Reasons.ForcedAtClose`. Chữ ký cũ cho Bầu Cua / Xóc Đĩa giữ nguyên.
  - `Shoe.DealOfAny` gom phép rút đều trên nhiều lớp (auto-lose dùng chung).
  - Plan ban đầu: Chép đúng lõi chung `JackpotStore` / `JackpotShares` / `JackpotSwitch`
  (Bầu Cua 16 / 12, Tứ Linh 14). Hũ là con số trong `game.jackpot_pool`: không sổ cái, không đồng nào đi. Chỉ nổ khi admin đặt lệnh, và
  chỉ ở ván **không có cược ví** và **không bị ép kết quả**. Chia cho tên khách ảo đã hiện cược đúng cửa nổ.
  1. **V103** (số xin lead): thêm dòng quỹ 507 (mầm / góp / trần theo chủ dự án chốt) và hàm `game.admin_ask_rongho_jackpot`
     (SECURITY DEFINER, khuôn V091). → kiểm trên PG: có dòng quỹ; vai trò runtime không đổi được mầm / góp / trần; không có ván mở
     ⇒ NULL.
  2. **Luật thuần** `RongHoJackpotPattern`: cửa nổ 1 Rồng / 2 Hổ / 3 Hòa ↔ viên 4 vàng / 3 tím / 5 xanh (Q5).
     - Ván nổ: một cặp lá bên đó thắng, rút đều trên mọi cặp của Rồng (đen ∪ đỏ), của Hổ, hoặc của Hòa; năm viên cùng màu.
     - Ván thường: vẫn không bao giờ ra 5 viên cùng màu (`SlotGems.Draw` đã đảm bảo).
     - → kiểm vét cạn: bên thắng của mọi cặp rút ra = cửa nổ. Đột biến: đổi màu ↔ cửa ⇒ đỏ.
  3. **Bước khoá**: `CloseAsync` nhận `JackpotClose?` và đọc vị thế ví sau câu khoá, gọi `JackpotStore.CloseRoundWithinAsync`
     (`anyWallet || forced`). Nếu nổ thì đặt bài + 5 viên lên dòng ván. Phần hũ nằm trong savepoint riêng: lỗi ⇒ ván khoá thường,
     lệnh bị huỷ ở ván sau.
     - → kiểm trên PG: ván trống nổ đúng mẫu, tổng suất = hũ, hũ về mầm, 0 giao dịch sổ cái; cược ví hoặc set kết quả ⇒ huỷ lệnh, bài
       giữ nguyên; góp đúng một lần mỗi ván. Đột biến: bỏ cổng ví ⇒ đỏ.
  4. **Host**:
     - `RongHoVirtualTable.ShownToTheClose`: tổng cược của bàn ảo và tên theo cửa, phát lại phần kế hoạch còn lại, không ghi gì.
     - `RongHoJackpot`: đọc hũ / lần nổ / lịch sử, mỗi lần tối đa 1 s.
     - Người lái truyền nó vào bước khoá; lỗi thì khoá thường.
     - Hosting đọc `Jackpot:Games:507:Enabled` + đăng ký đóng, log cảnh báo "LAB ONLY" như Tứ Linh.
  5. **Dây** (hợp đồng §8):
     - `207 {ba}` trong ảnh chụp bàn và mỗi START_GAME.
     - `206 {ba, wns}` ngay sau khung trả tiền của ván nổ.
     - `1963`: `blacks` = cửa nổ, `results:[màu]`; bỏ dòng `jackpotWin == 0`; tối đa 25 người.
     - Không gửi 10000.
     - → kiểm: test vàng JSON + MessagePack; một bài đầu–cuối qua cổng (vào bàn ⇒ 207, nổ ⇒ 206, trang 1963).
  6. **Lệnh nổ**:
     - Worker: `RongHoJackpotAsker` trong `jackpot-pop`.
     - Admin: `JackpotPopAdmin` thêm đường cho 507; endpoint nhận cửa 1..3 cho 507.
     - SPA: đồng hồ hũ + nút "Nổ hũ Rồng / Hổ / Hòa" trên trang Rồng Hổ.
     - Compose: `Jackpot__Games__507__Enabled: "true"`.
     - → kiểm: bài admin trên PG (`backoffice_app`); test compose liệt kê `[12, 14, 16, 507]`.
  7. Nhật ký + docs. Deploy cùng 2a sau khi chủ dự án thử xong lõi (Q6).
  - **Không làm** trigger chặn ở DB cho lần nổ: V100 đã cho đổi bài ở bước khoá, và Bầu Cua hiện cũng không có chốt này (V046 thay V032).

- **2c — cần gạt cho phiên đang chạy + giao diện riêng (chủ dự án duyệt 2026-10-29, Q9–Q12; migration V104
  `20261029160000_RongHoRunningRound`, đóng dấu sau V152 của Baccarat mà production đã chạy):**
  - **Chỉnh cầu gắn phiên.** Lệnh có cột `round_id` (phiên đang nhận cược lúc đặt). Chỉ lần khoá của đúng phiên đó áp lệnh; lần
    khoá phiên khác huỷ lệnh, ghi lý do (cột `reason`). Admin không INSERT thẳng nữa mà gọi `game.admin_set_rongho_result`
    (SECURITY DEFINER, vai trò NOLOGIN mới `result_setter`). Hàm từ chối khi không có phiên nhận cược, khi phiên còn dưới 1 s,
    và khi phiên đã có lệnh nổ. Lệnh chờ từ trước V104 (không gắn phiên) bị huỷ lúc migrate.
  - **Nổ hũ theo cửa (Q9).** Chỉ cược ví **đúng cửa nổ** (1/2/3, không tính cửa màu cùng phe — Q10) mới chặn:
    - lúc hỏi: hàm admin (và worker) từ chối, kèm lý do;
    - lúc khoá: lệnh bị huỷ (`Reasons.WalletOnGateAtClose`).
    Cược ví ở cửa khác không chặn nữa: ván nổ, cặp lá của ván nổ quyết toán các cược đó như mọi kết quả (đường tiền không đổi,
    như chỉnh cầu). `JackpotStore` có thêm bản khoá theo cửa; Bầu Cua / Xóc Đĩa giữ cổng chặt.
  - **Thứ tự lúc khoá:** chỉnh cầu > nổ hũ > auto-lose. Store đọc trước điều hũ thấy (`SeeJackpotAsync`: tiền ví, các cửa ví
    cược, lệnh của phiên). Nếu lệnh sẽ nổ thì auto-lose không chạy.
  - **Chốt DB (GAM02, như V033 của Tứ Linh):** trigger chỉ khẳng định trên `game.jackpot_pop` của 507 — lần nổ chỉ ở cửa 1/2/3 mà
    không ví nào cược trong ván.
  - **Bảng admin:** mỗi cửa có tiền và số người thật, 5 viên khi đã khoá, hai cần gạt của phiên (`lever.result`, `lever.pop`,
    kèm kết cục / lý do), 60 phiên cho bảng soi cầu.
  - **Trang admin theo kiểu game (Q12):** ảnh của client (`Client/assets/rongho`, lá bài `Client/assets/base-card`, bỏ mặt sau vì
    in thương hiệu chủ cũ) trong `web/public/rongho`.
  - **Chat sôi (Q11)** — xem §7.

- **2d — hũ bản 2: người thật cũng được chia (chủ dự án duyệt 2026-11-05; `THIET-KE-HU.md` bản 2; migration V270
  `20261105120000_JackpotWalletShares`; Rồng Hổ là game làm mẫu). Thay cổng theo cửa của 2c:**
  - Cược ví không còn chặn lệnh nổ, cả lúc hỏi lẫn lúc khoá. Hàm admin và worker bỏ lời từ chối `wallet`; trigger GAM02 chỉ còn
    khẳng định cửa 1/2/3.
  - Lúc khoá, sau câu khoá, store đọc cược ví theo (cửa, người) cùng tên hiển thị (`SeeJackpotAsync`). Lệnh sẽ nổ khi trên cửa
    có bất kỳ ai: tên bàn ảo hoặc ví.
  - Hũ chia chung một luật cho tên bàn ảo và ví cược đúng cửa nổ (Q10 giữ nguyên: không tính cửa màu cùng phe). Suất của ví ghi
    `jackpot_share.wallet = true`.
  - Bước quyết toán (`SettleAsync`) trả phần của ví TRƯỚC giao dịch quyết toán ván (`JackpotStore.PayWalletSharesAsync`): một
    giao dịch `Transfer`, `HouseCapital` → ví chính, tham chiếu `JackpotPop` (24), khoá `jackpot:pop:<id>`. PAY_MONEY đọc số dư
    sau đó nên đã gồm tiền hũ; 206 liệt kê cả người thật, `uid` là mình thì client hiện popup nổ hũ của mình.
  - Trang admin không khoá nút nổ khi có người thật cược cửa; ô cửa ghi "Người thật cược X — được chia".
  - Đối soát: `JackpotPopPaidItsRealPlayers`, `JackpotRealPlayersPaidInTime`, `RongHoPopSharedEveryWalletOnItsGate`.
  - Kiểm:
    - test trên PG thật: RongHo* 62 + RongHoResultAdmin 7 + LiveMigration 11 + host 39 + chat 3 + kiến trúc 52;
    - đột biến đỏ: bỏ kiểm theo cửa lúc khoá, bỏ quét lệnh cũ, auto-lose đè lệnh nổ, bỏ kiểm ví của hàm admin, đặt cầu khi đã
      hẹn nổ, bỏ kiểm ví của trigger;
    - 1 vòng soát đối kháng.

## 9. Kiểm chứng
- **Luật thuần:** vét cạn §3.3 (phân số chính xác), quyết toán từng kết cục, `Shoe` không trùng chỉ số; đột biến: đổi bảng trả, bỏ hoàn khi
  Hòa, đảo màu chất, A lớn nhất ⇒ test phải đỏ.
- **Khung:** test vàng mọi khung (JSON + MessagePack); đột biến `dN→dn`, `ets` 6 phần tử, `gr` 4 ⇒ đỏ.
- **Lưu ván / quyết toán trên PostgreSQL THẬT:** đua song song, chết giữa chừng, gửi lại cùng khoá, khác nội dung cùng khoá ⇒ lỗi to;
  đột biến ≤ 12 trên mã tiền mới; **1 vòng soát đối kháng** đường tiền (sổ cái, cược, quyết toán, huỷ-hoàn).
- **Đối soát** (khuôn 5 kiểm Bầu Cua): Σ bút toán = 0 mỗi ván, escrow rỗng sau quyết toán/huỷ, vị thế khớp ví, ván giữ lịch, có công tắc.
  `LiveMigrationTests`, `LedgerSmokeTests`, `GameStatusCoverageTests`.
- **Bàn ảo:** một ván có khách ⇒ 0 dòng khách ở mọi bảng tiền.
- **Đầu–cuối:** client thật (buồng lái Chrome `e2e/cockpit/`), mỗi lệnh lên và mỗi khung xuống đi thật; hai người lệch tiền tới từng đồng.

## 10. Lộ trình (mỗi bước: test xanh → commit → ghi `NHAT-KY.md`)
| # | Bước | Kiểm |
|---|---|---|
| 1 | `Games.RongHo` + test | vét cạn, đột biến |
| 2 | `Platform.Protocol/RongHo` + test vàng | đột biến tên ô |
| 3 | Migration + EF + test ghim | PG thật: bảng, kind 25, ref 12, công tắc 507 ĐÓNG |
| 4 | `RongHoRoundStore` + lịch sử + đối soát | PG thật, đột biến ≤ 12, soát đối kháng 1 vòng |
| 5 | Người lái + người kể + bộ ghi cược + `RongHoDualGame` | host thật, từng lệnh/khung đầu–cuối |
| 6 | Bàn ảo + chat + Vinh danh ảo + compose | mô phỏng, 0 dòng khách |
| 7 | Vá client (socket → `/ws/dual`) + danh mục 507 | client thật vào bàn, cược, 908 khớp sổ cái |
| 8 | Deploy production (`tools/vps.sh`, luật lab), chủ dự án mở 507 | `/health/version`, game-probe, đối soát |
| 9 | Giai đoạn 2: set kết quả + auto-lose + admin, rồi hũ | PG thật, kiểm sống trên production |

## 11. Đụng tệp dùng chung (giữ cả hai phía lúc gộp)
`Platform.Core/Ledger/LedgerPrimitives.cs` (thêm 25/12), `Platform.slnx`, `backend/Dockerfile` (COPY `Games.RongHo`), `Program.cs`,
`deploy/compose.yml`, `deploy/client/available-games.json`, `ReconciliationReport` + `LedgerReconciler.RongHo.cs`, `GameSwitches.cs`
(`StatusSql`), `LiveMigrationTests`, `LedgerSmokeTests`, `DependencyRulesTests`, `CLAUDE.md` thuật ngữ, `docs/README.md`, `NHAT-KY.md`.
Không đụng `Realtime/**` (đường cấm).

## 12. Quyết định

### Chủ dự án đã chốt (2026-10-28)
- **Plan + hợp đồng dây** (trình trong phiên): DUYỆT.
- **Q1 — Luật trả:** theo ảnh client `Ig_hd.png`: Rồng/Hổ 1:2, Hòa 1:10, cửa màu 1:4 (gồm vốn), Hòa ⇒ hoàn sáu cửa khác (§3.2–3.3).
- **Q2 — Mức cược:** như Bầu Cua — tối thiểu 1.000, 11 chip `1K 5K 10K 50K 100K 500K 1tr 5tr 10tr 20tr 50tr`, trần 100 tr mỗi cửa/người/ván.
- **Q3 — Bàn ảo:** đủ như Lộc Thú — bàn ảo + bot chat + Vinh danh ảo, mỗi thứ một công tắc (§7).
- **Q4 — Can thiệp + hũ:** cùng đợt, sau lõi: set kết quả + auto-lose, rồi hũ Mô hình A (§8).

### Chủ dự án đã chốt (2026-10-29)
- **Q5 — Ghép màu viên ↔ cửa của hũ:** theo màu tranh ô cược — **vàng ↔ Rồng, tím ↔ Hổ, xanh ↔ Hòa**. Ván nổ hiện 5 viên cùng
  màu bên thắng; đen / đỏ không bao giờ thành ván nổ (§8).
- **Q6 — Deploy giai đoạn 2a:** chờ chủ dự án thử xong lõi rồi mới gộp `main` + deploy.
- **Q7 — Số hũ:** như Lộc Thú hiện tại (V049): mầm 50.000.000, góp 650 phần vạn tổng cược ván (gồm bàn ảo), không trần.
- **Q8 — Ai được chia:** chỉ khách ảo cược đúng cửa nổ (1 Rồng / 2 Hổ / 3 Hòa), chia theo tỉ lệ cược (Phần 3 `THIET-KE-HU.md`).
- **Plan 2b:** DUYỆT (2026-10-29).

### Chủ dự án đã chốt (2026-10-29, lượt 2)
- **Q9 — Nổ hũ khi có người thật:** "Nếu có người thật đang đặt cược cửa set nổ hũ thì không cho set; nếu đã set trước mới có
  người đặt thì lệnh bị huỷ" — chỉ cửa đó; cược ở cửa khác không chặn. Chỉnh cầu và nổ hũ đều cho **phiên đang chạy**.
- **Q10 — "Cửa đó":** chỉ đúng cửa Rồng / Hổ / Hòa, không tính cửa màu cùng phe (khớp Q8).
- **Q11 — Chat:** sôi như Xóc Đĩa / Baccarat.
- **Q12 — Giao diện + deploy:** trang chỉnh cầu theo kiểu riêng của game, dùng ảnh client; deploy cả gói từ `main` (kéo theo
  Poker, công tắc 6 vẫn đóng).

### Agent tự chọn (kỹ thuật)
- Cắm cổng Dual có sẵn + vá client một chỗ, thay vì đường socket riêng (đường riêng phải sửa `Realtime/**` — đường cấm).
- 8 bộ bài xáo mới mỗi ván (ván độc lập, RTP tính chính xác, không trạng thái shoe).
- Bài rút lúc MỞ ván bằng RNG mật mã; set kết quả/auto-lose thay bài lúc KHOÁ (chưa lộ).
- Bảng ván + ký quỹ riêng (đối soát quét theo bảng, tách là sạch nhất — như Sicbo/Bầu Cua/Xóc Đĩa).
- gid 507 (gid client), sửa danh mục 15 → 507.
