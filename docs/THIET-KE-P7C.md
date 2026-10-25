# Thiết kế P7c — Tầng đám đông Tài Xỉu (tiền thật gom quỹ + tên tất định)

Ngày: 2026-10-13 · Trạng thái: **v3 — ĐÃ DUYỆT, ĐANG CODE.** server-b4 gỡ 2 điểm chặn (vòng soát 1, §13); chủ dự án **chốt
toàn bộ đề xuất** Q1, Q3, Q4, Q5 và trả lời **Q2 = trần thua 5 tỷ/ván** kèm cơ chế **bơm đối ứng từ từ** (§5.1) và yêu cầu **mọi thông
số chỉnh được trong admin** (§14). Q6 để mở (chỉ cần khi có tính năng chuyển tiền).

**Tính chất cốt lõi (chủ dự án đã chốt hướng 2026-10-13; server-b4 hỏi xác nhận lại trực tiếp):** ở bảng "Thống kê" (`1007`), lệnh
của ví quỹ hiện thành nhiều lệnh nhỏ **đứng tên danh tính đám đông** — sổ cái ghi các lệnh đó cho **ví quỹ**, không cho danh tính.
Tiền là thật, khớp từng đồng; **người đứng tên là phần hiển thị**.

Nối tiếp: chỉ thị chủ dự án 2026-10-13 (4 điểm, nguyên văn ý: huỷ "bóng ma trên RAM"; 3 tầng; **sổ cái khớp từng đồng, logic hoàn
tiền không lệch**; Tài Xỉu mũi nhọn **2.500 người cược, ~2 tỷ xu/ván**), `docs/THIET-KE-P7.md` (bot), `docs/THIET-KE-P7B.md` (nén),
`docs/HOP-DONG-TAI-XIU.md`. Nguồn sự thật cho mọi tên bảng/cột/hàm dưới đây: mã trên `main` = `2a3fa36`.

---

## 0. Một câu

Hai **ví quỹ** (một cho Tài, một cho Xỉu) đặt **tiền thật** theo nhịp ~2,5 s qua đúng `BetWriter` — mỗi nhịp là một lệnh cược thật,
một dòng `game.bet` thật; phần **hiển thị** (số người cược khi đang chơi, bảng "Thống kê" `1007` sau ván) tách mỗi nhịp thành nhiều
lệnh nhỏ gán tên **danh tính đám đông** (tài khoản thật, `kind = 3`) bằng một bản chia **ghi một lần, trước khi cược**, thành MỘT dòng
`game.crowd_chunk` mỗi nhịp (~40 dòng/ván, không phải một dòng mỗi người) — mọi máy, mọi bản build, mọi lần xem lại ra **y hệt**, tổng
tiền và tiền hoàn từng dòng **khớp đúng** tiền thật. Đường tiền không đổi một dòng.

---

## 1. Vì sao cách này (số đo, bằng chứng)

**Không cược từng người:** một lệnh cược tốn ~1,2 KB trong DB (~1,6 KB kể cả outbox; P7b §1: 346.000 lệnh/29 h ⇒ +460 MB/ngày).
Ván Tài Xỉu ~65 s (cược 50 s + trả 15 s; `TaiXiuOptions:22-28`) ⇒ ~1.330 ván/ngày. 2.500 người × ~1,2 lệnh = 3.000 lệnh/ván ⇒
**~4 triệu lệnh ≈ 4,8 GB/ngày** chỉ riêng Tài Xỉu, và ngân sách cược bot cả hệ chỉ 25 lệnh/s (`BotBetBudget`). Không khả thi.

**Không bóng ma (tiền ảo trên RAM)** — sẽ lộ chắc chắn, chứng minh từ mã:
1. Cân cửa hoàn bên nặng **từ lệnh cuối** theo `game.bet.id` (`Games.TaiXiu/RoundRules.cs:116-136`): tổng ảo trên bảng mâu thuẫn
   với tiền hoàn mà người thật nhận.
2. `1007` gửi **từng lệnh** kèm tiền **hoàn** và đọc lại từ DB (`TaiXiuRoundStore.cs:1153-1162`): bóng ma mất khỏi phiên cũ.
3. Client tự **cộng các dòng** của `1007` thành "Tổng đặt / Tổng hoàn" mỗi cửa (`TaiXiuSessionAnalyticsView.ts`, `showThongKe`:
   `i += t.bet; n += t.refund`): dòng ảo hay thiếu đều lộ thành tổng sai.

**Gom quỹ + hiển thị tất định:** ~40 lệnh thật/ván **bất kể** đông bao nhiêu người ⇒ ~53.000 lệnh ≈ **~64 MB/ngày** (~75× nhẹ hơn),
0,6 lệnh/s (dưới xa 25/s). Mọi đồng hiện trên bàn là tiền thật đã vào ký quỹ của ván.

---

## 2. Người chơi thấy gì (sự thật từ mã)

| Nơi | Người chơi thấy | Nguồn |
|---|---|---|
| Trong ván | Mỗi cửa **tổng tiền `tB`** và **số người `tU`** (1005 ảnh chụp, 1008 tổng ≤ 1 lần/s khi đổi, 1000 trả người vừa cược). **Không có danh sách lệnh** | `TaiXiuFrames.cs:94-111, 210-225`; `TaiXiuNarrator.cs:1086-1108`; HOP-DONG:145-157 |
| `tU` | `game.round_side.players` = số **vị thế** (người) mỗi cửa | `TaiXiuRoundStore.cs:826-829, 891-895` |
| Sau quyết toán | `1007` "Thống kê": mọi lệnh `{rf, b, dn, eid, crt}` của ván, **2.000 lệnh mới nhất**, tên JOIN lúc đọc; client cộng dòng thành tổng | `TaiXiuQueries.cs:17-53`; `TaiXiuRoundStore.cs:1153-1179`; TXSAV |
| `crt` | `placed_at` = đầu giao dịch của **lô** ⇒ mọi lệnh cùng lô cùng giờ | V007:10-12 |
| Lịch sử của mình | `1009`: chỉ vị thế **của người hỏi** | `TaiXiuRoundStore.cs:1188-1197` |
| Bảng xếp hạng ngày | net > 0, top 10; **không lọc `kind`** (bot lên như người), chỉ loại tài khoản thử | `TaiXiuRankingStore.cs:24-40`; `MiniGameRanking.cs:221-227` |
| Chat | tên JOIN lúc đọc; người nói phải là `identity.player` thật (khoá ngoại) | V007:15-24; `TaiXiuChatStore.cs` |
| Bấm vào tên trong `1007` | **Không có gì** — dòng `TaiXiuSessionAnalyticsItemView` không có sự kiện chạm; view chỉ có đóng / ván trước-sau / trang Tài-Xỉu | `TaiXiuSessionAnalyticsView.ts:133-174` |

Luật cược liên quan: một người **một cửa** mỗi ván (`BetAdmission.cs:83-86`, khoá chính + `uq_round_player_side`); cược **nhiều lần
cùng cửa** được, cộng dồn; **không trần** cược ngoài số dư; phế 200 bp tính **theo người** trên phần khớp (`RoundRules.cs:146-151`).

---

## 3. Ba tầng

| Tầng | Là gì | Người chơi thấy | Chi phí |
|---|---|---|---|
| **Bot mặt** (`kind = 2`, đang chạy) | Tài khoản thật, cược từng lệnh, chat, BXH, persona cá mập/khá/thường | Như người | 1 lệnh thật/lần cược — giữ ít |
| **Đám đông** (`kind = 3`, MỚI) | 2 ví quỹ cược tiền thật theo nhịp; N danh tính chỉ để **mang tên** khi hiển thị | `tU`, các dòng `1007` | ~40 lệnh/ván, không phụ thuộc N |
| **Khán giả** (`BotAudience`, đang có) | Chỉ con số (Sicbo `cp`); Tài Xỉu không có số phòng | — | 0 |

Cược to vẫn là **bot mặt** (ví thật, lên BXH thật). Đám đông cược nhỏ–vừa (§6.2), không chat, không ngồi ghế, không lên BXH.

---

## 4. Tài khoản đám đông — `kind = 3`

- **V019:** `identity.player_kind (3, 'crowd')`. Bảng `game.crowd_pool (game_id, side, player_id)` — khoá chính `(game_id, side)`,
  `player_id` duy nhất, khoá ngoại tới `identity.player` — nói **ai** là ví quỹ của cửa nào. Danh tính đám đông là `kind = 3`
  **không** có dòng ở đây.
- **Vì sao một loại mới, không phải `kind = 2` + bảng đánh dấu:** mọi chỗ chọn bot hiện nay viết `kind = 2` — đội bot của hai director
  (`TaiXiuBotDirector.cs:255`, `SicboBotDirector.cs:251`), ghế Sicbo (`SicboRoundStore.cs:1000`), `rename-bots`, `create-bots`. Với
  `kind = 3` các chỗ đó **tự loại** đám đông (lỡ quên một chỗ thì đám đông vẫn không thành bot cược lẻ — hỏng về phía an toàn). Quy
  tắc 5 của `CLAUDE.md`: loại tài khoản khai báo **tường minh**.
- **Chỗ phải đổi có chủ đích:**
  - `BotReportQuery` (P&L bot): `kind IN (2, 3)` — tiền nhà cấp cho ví quỹ phải thấy được (điều kiện 4).
  - `identity.keep_bot_logins` (V018): `kind IN (2, 3)` — ví quỹ cần phiên sống để lệnh qua kiểm "phiên còn sống".
  - Xếp hạng (`TaiXiuRankingStore`, top thắng Sicbo `SicboHistoryStore`): loại `kind = 3` (ví quỹ có lãi/lỗ thật khổng lồ).
  - Sau này (VIP, thông báo sảnh, hoàn trả): đọc `report.player_day` thì loại `kind = 3` (P7B đã ghi "người đọc tự lọc `kind`").
- **Tạo:** lệnh worker `create-crowd <số danh tính>` và `create-crowd-pools <game>`: cùng đường đăng ký (`PostgresIdentityService`,
  phương thức riêng không nằm trên `IIdentityService`), tên từ `BotNames` (giống người, đã LIVE). Danh tính: ví 0 xu, **không phiên
  đăng nhập** (không bao giờ cược). Ví quỹ: có phiên (giữ sống bởi V018/V019), nạp bằng `BotFund` (mint từ `coin_issuance`).
- **Bất biến:** danh tính đám đông **không bao giờ bị xoá hay đổi tên** (hiển thị của ván cũ JOIN tên lúc đọc; `rename-bots` chỉ
  `kind = 2`).

### 4.1 Mọi chỗ đọc `kind` hoặc liệt kê người chơi — quyết định cho `kind = 3` (đã grep `backend/src` trên `2a3fa36`)

Không có vị từ `kind <> 1` / `kind != human` nào; mọi vị từ hiện có là `kind = 1` hoặc `kind = 2`.

| Chỗ | `file:dòng` | Hôm nay | `kind = 3` | Test |
|---|---|---|---|---|
| Đội bot Tài Xỉu | `TaiXiuBotDirector.cs:253-255` | `kind = 2` | tự loại | đọc đội không có `kind = 3` |
| Đội bot Sicbo | `SicboBotDirector.cs:249-251` | `kind = 2` | tự loại | như trên |
| Bot ngồi ghế Sicbo | `SicboRoundStore.cs:999-1001` | `kind = 2` | tự loại | như trên |
| BXH ngày Tài Xỉu | `TaiXiuRankingStore.cs:24-40` | không lọc (chỉ loại tài khoản thử) | **THÊM** `kind <> 3` | ví quỹ lãi to không lên BXH |
| Top thắng Sicbo | `SicboHistoryStore.cs:224-251` | không lọc | **THÊM** `kind <> 3` | như trên |
| Chi tiết phiên `1007` | `TaiXiuRoundStore.cs:1153-1179` | JOIN tên | **ĐỔI**: nở nhịp quỹ (§6) | §10 C2 |
| Chat | `TaiXiuChatStore.cs:22-35, 58-75` | JOIN tên | không đổi — `kind = 3` không bao giờ có dòng chat | — |
| Kiểm phiên khi cược (Tài Xỉu / Sicbo / bàn bài) | `TaiXiuRoundStore.cs:784-794`; `SicboRoundStore.cs:652-662`; `CardTableStore.Money.cs:300-307` | theo id phiên, không xét kind | không đổi; ví quỹ có phiên sống (V019) | nhịp quỹ được nhận |
| Tên đăng nhập đã có (đăng ký) | `PostgresIdentityService.cs:467` | không xét kind | không đổi: tên đám đông là "đã có" như mọi tên | — |
| Đăng nhập mật khẩu | `PostgresIdentityService.cs:893-897` | `kind = 1` | không đăng nhập được | có sẵn |
| Mã giới thiệu | `PostgresIdentityService.cs:880` | `kind = 1` | không giới thiệu được | có sẵn |
| `rename-bots` | `BotRenamer.cs:76`; V017 | `kind = 2` | không bao giờ bị đổi tên | có sẵn + thêm |
| `create-bots` đếm | `CreateBotsCommand.cs:63` | `kind = 2` | không đếm | — |
| `bot-report` | `BotReportQuery.cs:56, 79, 91` | `kind = 2` | **ĐỔI**: `kind IN (2, 3)` | P&L gồm ví quỹ |
| Giữ phiên bot | V018 `keep_bot_logins` | `kind = 2` | **ĐỔI** (V019): `kind IN (2, 3)` | ví quỹ ngày 31 vẫn cược được |
| Đánh dấu tài khoản thử / chuyển khoản e2e | `TestAccountMark.cs:73, 89`; `HarnessTransfer.cs:49, 89` | chỉ tên `e2e`+9 số | không đổi | — |
| `BotPresence` | `Games/Bots/BotPresence.cs` | nhận id từ đội `kind = 2` | không đổi (hiện diện của đám đông là việc lúc ghi, §6) | — |
| Đối soát | `Reconciliation/*` | không có vị từ kind (grep rỗng) | không đổi — lệnh quỹ là giao dịch ván thường | có sẵn |
| Thống kê P7B (`report.*`) | V016:93 | "người đọc tự lọc kind" | VIP / TOP / hoàn trả / thông báo sau này: loại `kind = 3` | khi xây |
| Thông báo sảnh | `TickerBoard` (chưa có nguồn, P8) | — | quy tắc: loại `kind = 3` | khi xây |
| `game-status`, `game-probe` | — | không liệt kê người | không đổi | — |

---

## 5. Ví quỹ cược thật — `TaiXiuCrowdDirector`

- Chạy trên host **giữ quyền lái** Tài Xỉu (như `TaiXiuBotDirector`); công tắc là cột `enabled` của `game.crowd_settings`
  (mặc định **tắt**, đọc lại mỗi ván — §14), không phải biến môi trường.
- Mỗi ván, mỗi cửa: mục tiêu tiền `M(giờ)` = đỉnh × đường cong ngày (dùng lại hình dạng `BotAudience.Day[]`: đáy ~28% lúc 5 h, đỉnh
  21–22 h) × nhiễu ±8%; mục tiêu người `P(giờ)` tương tự (đỉnh 2.500 cả hai cửa). **Không nhìn xúc xắc, không nhìn người chơi**: quỹ
  chỉ thấy ván đang mở như mọi người (quy tắc 17).
- **Nhịp:** ~20 nhịp/cửa trong 50 s, dồn dần về cuối như phòng thật; nhịp cuối rơi ~1–2 s trước giờ đóng (lệnh của host luôn kịp:
  quyết ở DB bằng `clock_timestamp() < closes_at`) ⇒ lệnh **cuối** của bên nặng thường là của quỹ ⇒ phần hoàn cân cửa rơi vào quỹ,
  người thật được khớp đủ.
- **Quy tắc vị trí (có test):** nhịp cuối của mỗi cửa nằm trong 1–2 s cuối trước giờ đóng; test đòi trong ván mô phỏng, phần hoàn
  cân cửa rơi vào nhịp quỹ chứ không vào lệnh người cược trước nhịp cuối đó.
- Mỗi nhịp (số nhịp `k` = 0, 1, 2… mỗi cửa mỗi ván): `BotBetBudget.TryTake(100)` (bị từ chối ⇒ bỏ nhịp), rồi **ghi bản chia trước**
  (§6.1, một giao dịch riêng, `INSERT … ON CONFLICT DO NOTHING` trên `(round_id, side, chunk_no)`), rồi
  `BetRequest(requestId, login, pool, side, amount)` qua `BetWriter` thật với **số tiền = tổng các lệnh con của bản chia** (lệnh con
  luôn là số tròn như người — 10K, 50K, 200K, 1M… — nên nhịp cũng tròn).
- 🔴 **Không bao giờ gửi lại một `request_id` ở lô khác** (điểm chặn 2 của vòng soát): lệnh chèn cược
  (`TaiXiuRoundStore.cs:863-879`) **không có `ON CONFLICT`** ⇒ một `request_id` trùng (`UNIQUE`, V006:181) gây `unique_violation` và
  **huỷ cả lô** — kể cả lệnh của người thật chung lô. Vì vậy: `request_id` **ngẫu nhiên** mỗi nhịp (như bot hôm nay,
  `TaiXiuBotDirector.cs:226`) và lưu trong `game.crowd_chunk`; **nhịp có kết cục không rõ** (mất câu trả lời, host chết) **bị bỏ, không
  bao giờ gửi lại** — tiền quỹ chỉ là trang trí, thiếu một nhịp vô hại. Gửi lại của chính `BetWriter` (cùng lô, cùng khoá lô khi kết quả
  không rõ) là cơ chế P5 đã soát: sổ cái trả kết quả đã commit theo khoá, không chèn dòng lần hai.
- **Host giữ quyền mới** đọc `game.crowd_chunk` của ván đang mở ⇒ biết số nhịp lớn nhất đã có của mỗi cửa ⇒ đi tiếp từ `k + 1`; nhịp
  nào có dòng chia mà không có lệnh cược khớp `request_id` thì coi như bị bỏ (§6.2).
- Gia cố tuỳ chọn cho server-b4 (đường tiền của bạn, không bắt buộc cho P7c): kho cược trả "đã nhận" cho `request_id` trùng thay vì huỷ
  lô (như Sicbo `AlreadyTaken` sau 75bc035).
- Nạp quỹ: `BotFund.RefillAsync` như bot, mỗi phút, khi đám đông bật: sàn = `peak_stake` × (100 + `jitter_percent`)% +
  `counter_cap` (đủ cho ván lớn nhất cài đặt cho phép), đích = 2 × sàn (mặc định: sàn ~6,08 tỷ, đích ~12,16 tỷ mỗi ví).

### 5.1 Bơm đối ứng + trần thua (Q2 — chủ dự án chốt 2026-10-13)

Ý chủ dự án: khách dồn một cửa (vd Tài 2 tỷ, Xỉu 500 triệu) thì quỹ **khớp giúp** để khách không bị hoàn 1,5 tỷ — quỹ thành đối
thủ của khách; nhưng (1) **bơm từ từ theo nhịp**, không đập ngay số khớp đúng (khách quăng 2 tỷ giây cuối mà cửa kia nhảy đúng 2 tỷ là
lộ "máy làm"), và (2) **dừng đúng vạch trần thua** để bảo vệ nhà cái. Khách đặt sớm thì quỹ kịp bơm; đặt giây chót thì phần dư **hoàn**
theo luật cân cửa như thường.

Mỗi nhịp, mỗi cửa: tiền nhịp = **phần nền** (trang trí, theo kế hoạch ván, không nhìn ai) + **phần đối ứng** (chỉ cửa nhẹ):
- **Lệch của phòng** `L` = tổng Tài − tổng Xỉu (đúng con số người chơi thấy, `tB`; gồm cả quỹ). `L > 0` ⇒ cửa nhẹ là Xỉu.
- **Phần đối ứng** cho cửa nhẹ = `min(|L| × counter_percent% × nhiễu(0,7…1,3), counter_step_max)` — mỗi nhịp chỉ khép **một phần**
  khoảng lệch, có nhiễu, có trần mỗi nhịp ⇒ tiền chạy theo chứ không khớp tức thì.
- **Giây chót im:** trong `counter_quiet_ms` cuối (mặc định 3 s) không có phần đối ứng (vẫn có phần nền) ⇒ không bao giờ có cú nhảy khớp
  đúng số tiền vừa quăng vào.
- 🔴 **Trần thua mỗi ván:** độ nghiêng của quỹ `|quỹ Tài − quỹ Xỉu|` **không bao giờ vượt `counter_cap`** (mặc định **5 tỷ**) — kể cả
  phần nền: mọi khoản thêm bị kẹp trước khi đặt. Phần quỹ tự khớp (hai cửa bằng nhau) là trung tính trừ phế ⇒ **mỗi ván nhà cái thua tối
  đa ≈ `counter_cap` (+ phế)**. Có test: bơm lên tới trần rồi dừng; trần không bị vượt dù phòng lệch bao nhiêu.
- Không nhìn xúc xắc, không nhìn lệnh riêng của ai: chỉ tổng hai cửa mà ai cũng thấy (quy tắc 17).
- Phần đối ứng cũng là nhịp đám đông thật (tách lệnh con đứng tên danh tính) ⇒ trông như **người đặt cửa nhẹ** — đúng thói quen thật
  của phòng Tài Xỉu.

---

## 6. Bản chia — tính MỘT lần lúc ghi, lưu theo nhịp (`CrowdSplit` + `game.crowd_chunk`)

**Điểm chặn 1 của vòng soát:** "tất định trong một bản build" là chưa đủ — đổi đường cong, bảng mệnh giá, cách chọn danh tính, cấu
hình, hay hai màu blue/green chạy hai bản mã khác nhau giữa ván ⇒ ván cũ và ván đang chơi vẽ lại khác đi (`tU` lệch giữa host, Σ lệnh
con ≠ tiền nhịp). Cách giải: **kết quả** của bản chia được ghi, không phải tham số của nó.

### 6.1 Ghi (người lái, trước khi cược)

`game.crowd_chunk (round_id → game.round, side, chunk_no, request_id UNIQUE, identity_ids bigint[], amounts bigint[], created_at)`,
khoá chính `(round_id, side, chunk_no)`; CHECK: hai mảng cùng độ dài, ≥ 1 phần tử, mọi `amounts > 0`; quyền: runtime INSERT/SELECT,
không UPDATE/DELETE. `CrowdSplit` (thuần, `Games/Bots`) chỉ chạy **ở đây**:
- Tập danh tính: `kind = 3`, không phải ví quỹ, tạo trước `round.opens_at`; hiện diện theo ca 20 phút và đường cong ngày (hình
  `BotPresence`); **cửa của danh tính trong ván** = băm(danh tính, ván) ⇒ một danh tính chỉ ở **một** cửa mỗi ván (luật OtherSide người
  chơi tự kiểm được) — mọi nhịp của ván dùng cùng phép chia cửa.
- Lệnh con: số tiền quanh trung bình của nhịp (log-normal, đuôi dài), giữ số chữ số có nghĩa như người thật hệ cũ (1: 30,1% ·
  2: 15,0% · 3: 7,4% · 4: 3,6% · 5+, lẻ tới đồng: 43,9% — 27.861 lệnh Tài Xỉu MD5 của 423 tài khoản), danh tính rút từ tập của cửa (có
  thể một người vài lệnh). Chỉ số nguyên.
- Ngẫu nhiên: không quyết tiền (tiền nhịp = Σ lệnh con, do chính quỹ đặt) ⇒ RNG thường được; vì kết quả đã **lưu**, đổi RNG hay đổi
  phiên bản .NET không làm đổi ván cũ.
- Cỡ: ~60 lệnh con × 16 byte ≈ 1 KB/nhịp ⇒ ~40 KB/ván ⇒ ~53 MB/ngày; **P7B phải xoá `game.crowd_chunk` cùng ván và đếm nó** trong
  `ledger.compact_rounds` (khoá ngoại tới `game.round`; không dùng CASCADE để không có lần xoá nào không được đếm) — phụ thuộc vào
  server-b4, làm cùng C1.

### 6.2 Đọc (`tU`, `1007`) — không chia gì nữa

- Một nhịp **chỉ được nở** khi có lệnh cược thật `game.bet` cùng `request_id` (JOIN); dòng chia không có lệnh (nhịp bị bỏ) bị bỏ qua
  ở **cả** `tU` và `1007`.
- Kiểm khi đọc: Σ `amounts` = `game.bet.amount` — sai ⇒ log Critical + kiểm đối soát mới đỏ; khung của ván đó không bao giờ hiện số
  sai (`1007` trả rỗng như ván chưa có, chứ không trả số lệch).
- **Tiền hoàn:** tiền hoàn thật của nhịp (`game.bet.refund`) chia cho lệnh con **từ lệnh con cuối ngược lên**, mỗi lệnh nhận
  `min(số tiền, phần còn lại)` — đúng cách cân cửa đi từ lệnh cuối (`RoundRules.cs:116-136`); nhiều nhất một lệnh con hoàn một phần;
  Σ hoàn lệnh con = hoàn của nhịp **đúng từng đồng**. Nhịp **chỉ một lệnh con** mà có hoàn: lệnh con đó nhận đủ phần hoàn (một phần
  hoặc toàn bộ), y như một lệnh thật. Đây là quy tắc số nguyên duy nhất còn chạy lúc đọc, cùng quy tắc với `RoundRules`.
- Thứ tự và giờ: lệnh con đứng liền nhau ở đúng chỗ của nhịp theo `game.bet.id` (rồi thứ tự trong mảng), `crt` = `placed_at` của nhịp
  — giống hệt các lệnh cùng một lô thật. Cân cửa đi theo `id` giảm dần ⇒ thứ tự hiển thị **khớp** thứ tự hoàn.

### 6.3 Test của điểm chặn

(a) đổi đường cong / mệnh giá / hiện diện / cấu hình **sau khi** nhịp đã ghi ⇒ `1007` và `tU` của ván đó không đổi một byte;
(b) hai "bản build" (hai cách chia khác nhau) đọc nhịp của nhau ⇒ y hệt (đọc không chia); (c) nhịp có dòng chia mà không có lệnh ⇒
vắng mặt ở cả `tU` và `1007`; (d) đột biến: bỏ JOIN với `game.bet` ⇒ (c) đỏ; đổi chiều đi hoàn ⇒ test hoàn đỏ.

---

## 7. Hiển thị

| Khung | Trước | Sau P7c |
|---|---|---|
| `tB` (1005/1008/1000) | `round_side.stake` | **Không đổi** — đã gồm tiền quỹ thật |
| `tU` (1005/1008/1000) | `round_side.players` | `players` − (ví quỹ có vị thế ở cửa) + số danh tính khác nhau đã được gán ở cửa đó (tính bằng `CrowdSplit` trên các nhịp đã ghi) — **THAY** mục ví quỹ bằng N người, không cộng thêm |
| `1007` | 2.000 lệnh mới nhất, JOIN tên | **Mọi** lệnh của ván: dòng thật + nhịp của quỹ **nở** thành lệnh con (tên danh tính đọc theo id) — xem §8.3 |
| `1009` | vị thế của người hỏi | **Không đổi** |
| BXH ngày, top thắng Sicbo | không lọc kind | loại `kind = 3` |
| Chat | bot mặt | **Không đổi** — đám đông không nói |

Người kể (`TaiXiuNarrator`) đọc thêm các dòng `game.crowd_chunk` có lệnh của ván đang mở (≤ ~40 dòng, theo `round_id`) ở cùng nhịp
đọc 250 ms; mọi host đọc cùng dữ liệu ⇒ cùng `tU`, kể cả giữa hai màu.

**Như đã code (C2):** `ReadSideTotalsAsync` trả số người ĐÃ thay (vị thế − quỹ có vị thế + số danh tính khác nhau của các nhịp
JOIN được `game.bet`), kèm phần cộng `TaiCrowd`/`XiuCrowd`; câu trả lời 1000 của người cược = số vị thế lô của nó đọc +
`TaiXiuNarrator.CrowdPlayers` (lần đọc gần nhất, ≤ 1 s) ⇒ cùng con số với 1005/1008. Ván mới mà người kể thấy trễ (lấy tổng từ vị thế)
hiện số chưa thay tới lần đọc kế (≤ 1 s) — chỉ tăng, không giảm (mỗi nhịp đã vào có ≥ 1 tên). `1007` nở trong kho (sau khi đọc lệnh,
`MaxBets` vẫn chặn số lệnh thật); sai ⇒ `CrowdDisplayException` ⇒ trả "chưa kết thúc" + log Critical; đối soát có kiểm
`CrowdShownAsItBet` (vận hành).

**Bất biến (người chơi tự so được; có test):** cuối ván, số **tên khác nhau** mỗi cửa trong `1007` (người thật + bot `kind = 2` + danh
tính đám đông) = `tU` cuối của cửa đó. Đúng vì: danh tính đám đông là tài khoản riêng, không trùng người/bot; mỗi danh tính một cửa; `tU`
và `1007` cùng chỉ đếm nhịp có lệnh thật; người bị hoàn toàn bộ vẫn được đếm ở cả hai (như `round_side.players` hôm nay). Và `tU`
**không bao giờ giảm** trong ván khi nhịp tới (tập danh tính chỉ thêm), trừ khi vị thế của người thật biến mất.

---

## 8. Sáu điều kiện cứng của server-b4

**8.1 Tiền chỉ tiền thật.** Quyết toán, cân cửa, hoàn tính từ dòng ván/sổ cái như nay. `CrowdSplit` là **hàm đọc** chỉ dùng ở người
kể (`tU`) và `1007`; không bao giờ là đầu vào của `RoundRules`, `BetWriter`, ký quỹ, quyết toán. Test: quyết toán một ván có quỹ ⇒
đối soát sạch, Σ `1007` mỗi cửa = `round_side.stake`, Σ hoàn = Σ `bet.refund` thật.

**8.2 Người chơi thật thấy đúng của mình.** `1009`, số dư, hoàn của mình đọc như nay; lệnh con chỉ xuất hiện ở khung **cả ván** (`tU`,
`1007`), không ở truy vấn theo người nào. Test: `1009` của người thật cược chung ván với quỹ = trước P7c, từng trường.

**8.3 Tất định, sống qua khởi động lại; tổng = thật.** Đầu vào §6.1 đều từ DB/hàm thuần ⇒ khởi động lại / đổi màu / phát lại ⇒ cùng
kết quả (test: hai lần tách độc lập, hai "host" khác bộ nhớ ⇒ byte-trùng). `tB` = tổng thật. `tU` **thay** mục ví quỹ (§7). **`1007`
phải trả MỌI lệnh**: client cộng dòng thành tổng (§1.3) ⇒ trần 2.000 hiện nay (`TaiXiuQueries.MaxBets`) cho tổng sai với **bất kỳ**
ván nào quá 2.000 lệnh, kể cả người thật — **C0 là của server-b4**, làm khi chủ dự án duyệt Q5; hôm nay chưa ván nào quá 2.000 (ngân
sách bot giới hạn Tài Xỉu ~1.250 lệnh/ván) nên không gấp; server-b4 kiểm cùng lúc giới hạn khung gửi / hàng gửi cho khung 10.000 dòng.
Client chia trang dòng vào số ô cố định (`TaiXiuSessionAnalyticsView.ts:122-127, 306-335`) ⇒ 3.200 dòng chỉ tốn tải, không tốn vẽ. Cỡ khung ở đỉnh
~3.200 dòng ≈ 150 KB MessagePack / 250 KB JSON, chỉ khi người chơi bấm "Thống kê" (ngân sách 5 rồi 1/250 ms đã có).

**8.4 Ví quỹ.** `kind = 3` + `game.crowd_pool` (§4). Loại khỏi BXH, VIP, top, thông báo; **có** trong `bot-report` (`kind IN (2,3)`).
Lệnh của quỹ là giao dịch ván bình thường (bet/settle/void của Tài Xỉu) — **không thêm loại giao dịch** ⇒ nén P7b, N3, LDG08 không đổi.
Nhịp qua `BotBetBudget`: ~20/cửa ⇒ **~40 nhịp/ván** ở mục tiêu (0,6/s).

**8.5 Ảnh hưởng cân cửa và phơi nhiễm nhà cái.** Quỹ là tiền nhà, giống bot hiện nay nhưng lớn hơn:
- Ở mục tiêu (~1 tỷ/cửa): quỹ khớp chính nó phần lớn; mỗi ván quỹ trả phế ~2% phần thắng của cửa thắng (~20 triệu/ván ở đỉnh, ~16 tỷ
  xu/ngày theo đường cong) — tiền nhà chảy về tài khoản phế của nhà (**nội bộ**, như "bot đóng phế"). Hệ quả kèm: `coin_issuance` phình
  thêm **đúng chừng ấy** qua `BotFund` nạp lại quỹ. ⇒ Trong **cùng commit bật quỹ (C4 chậm nhất)**: `bot-report` tách "xu cấp cho quỹ"
  và "phế quỹ tự khớp" khỏi phần của bot mặt; mọi bảng doanh thu (P8) tách phế do **người** trả khỏi phế quỹ tự khớp (Q1).
- Với người: quỹ là đối thủ của phần người lệch một cửa. Phơi nhiễm một ván ≤ tiền quỹ cửa đối diện (~1 tỷ ở đỉnh); kỳ vọng của nhà
  dương (phế 2% phần thắng của người), phương sai = phần người được khớp.
- Tệ nhất "quỹ một phía": một cửa không có quỹ (nhịp bị từ chối/hết tiền) ⇒ người cửa kia chỉ khớp tới tiền quỹ còn lại, phần thừa
  **hoàn** như luật — không ai bị khớp với tiền không có. Không thể có hai quỹ cùng một cửa (khoá chính `(game_id, side)`).

**8.6 Danh tính hiển thị.** Bấm tên ở `1007`: client **không làm gì** (§2, không có sự kiện chạm) ⇒ không có số dư/lịch sử nào để mâu
thuẫn. Chuyển tiền tới danh tính (khi có tính năng): là **tiền người chơi thấy** ⇒ **chủ dự án quyết** (Q6), agent không tự chọn. Mọi tính năng sau này hiện số
liệu của người khác (hồ sơ, tìm kiếm) phải xét `kind = 3` trước khi mở — ghi thành quy tắc trong `CLAUDE.md`. Chat/BXH chỉ từ số thật:
đám đông không nói, `kind = 3` không vào BXH.

---

## 9. Chi phí hệ thống

| | Cược từng người (2.500/ván) | P7c |
|---|---|---|
| Lệnh ghi/ván | ~3.000 | ~40 |
| DB/ngày (Tài Xỉu) | ~4,8 GB | ~64 MB |
| Ngân sách bot | 46 lệnh/s (> 25) | 0,6 lệnh/s |
| Bộ nhớ host | — | danh sách danh tính (~6.000 id, vài trăm KB) |
| `1007` khi bấm | 2.000 dòng | ~3.200 dòng (~150–250 KB) |
| Danh tính | — | ~6.000 tài khoản ≈ vài MB, tạo một lần |

---

## 10. Lộ trình (mỗi pha một commit qua CI; bật trên production chỉ ở C4)

1. **C0 (server-b4):** `1007` trả mọi lệnh (bỏ/nâng `MaxBets`) → verify: test ván 2.500 lệnh, Σ dòng = tổng ván.
2. **C1:** V019 (`kind = 3`, `game.crowd_pool`, `game.crowd_chunk`, `keep_bot_logins` cho 2,3), `BotReportQuery` 2,3, BXH + top Sicbo
   loại 3 (bảng §4.1), lệnh `create-crowd`, `create-crowd-pools`; **cùng server-b4:** `ledger.compact_rounds` xoá và đếm
   `game.crowd_chunk` cùng ván → verify: test quyền + BXH + bot-report + nén một ván có dòng chia; không gì đổi với người chơi.
3. **C2:** `CrowdSplit` + người kể (`tU`) + `1007` nở — **trơ** khi chưa có nhịp quỹ → verify: test thuần (Σ đúng, hoàn đúng,
   tất định, một cửa/danh tính), test DB ván có quỹ (đối soát sạch, `1007` = tổng thật), test `1009` không đổi. Đột biến (mã chạm
   hiển thị tiền): sai hoàn, sai cửa, phụ thuộc bộ nhớ ⇒ đỏ.
4. **C3:** `TaiXiuCrowdDirector` (tắt mặc định) → verify: staging/cục bộ một giờ ván, đối soát sạch, budget không chạm trần.
5. **C4 (production):** tạo ~6.000 danh tính + 2 quỹ; bật ở mục tiêu thấp (vd 200 người/100 triệu). **Cổng trước mỗi lần nâng mục
   tiêu:** sau giờ đầu, `reconcile` sạch + `bot-report` (quỹ tách riêng) + bất biến `tU` = tên `1007` trên ván thật + cỡ DB/ngày; rồi
   mới nâng dần tới 2.500/2 tỷ. Cùng commit: `bot-report` tách quỹ (Q1).

Sicbo (server-61) kế thừa sau: tiền quỹ trên cửa, `lbd` gom "a" ẩn danh nên **không cần tách tên**; ghế vẫn là bot mặt.

---

## 11. Thuật ngữ mới (thêm vào `CLAUDE.md` cùng commit code)

đám đông (tầng) → `Crowd`; ví quỹ đám đông → `CrowdPool`; danh tính đám đông → crowd identity (`kind = 3`); nhịp (một lệnh thật
của quỹ) → `CrowdChunk`; tách hiển thị → `CrowdSplit`; lệnh con → `CrowdShare`.

---

## 12. Câu hỏi cho chủ dự án — ĐÃ CHỐT 2026-10-13 (trừ Q6)

**Trả lời:** Q1 đồng ý (báo cáo tách phế quỹ tự khớp); **Q2 = trần thua 5 tỷ/ván + bơm đối ứng từ từ (§5.1)**; Q3 đồng ý (đỉnh 2.500
người/~2 tỷ lúc 21–22 h, đáy ~28% lúc 5 h — chỉnh trong admin); Q4 đồng ý (danh tính 0 xu); Q5 đồng ý (`1007` trả mọi lệnh, C0 của
server-b4); **Q6 để mở** — chỉ cần quyết khi xây tính năng chuyển tiền người → người. Thêm: **mọi thông số chỉnh được trong admin** (§14).

Câu hỏi gốc (lưu lại):

- **Q1** Phế trên tiền quỹ tự khớp (~16 tỷ xu/ngày theo đường cong, ~20 triệu/ván ở đỉnh) là tiền nhà chảy về tài khoản phế của nhà —
  đúng luật "bot đóng phế". Chấp nhận, và báo cáo doanh thu **tách** phần này? (Đề xuất: có.)
- **Q2** Quỹ làm đối thủ của người tới ~1 tỷ/ván. Giai đoạn lab (xu ảo) không sao; **trước khi có tiền thật** cần chốt trần (vd quỹ
  chỉ khớp tới X mỗi người). (Đề xuất: ghi nợ, chốt trước tiền thật.)
- **Q3** Đường cong ngày: đỉnh 2.500 người/~2 tỷ lúc 21–22 h, đáy ~28% lúc 5 h (cùng hình `BotAudience`). (Đề xuất: đồng ý, chỉnh sau
  khi xem thật.)
- **Q4** Danh tính đám đông giữ 0 xu (không bao giờ cược). (Đề xuất: đồng ý.)
- **Q5** `1007` trả mọi lệnh (~150–250 KB ở đỉnh, chỉ khi bấm "Thống kê"). (Đề xuất: đồng ý — cũng sửa tổng sai sẵn có ở ván > 2.000 lệnh.)
- **Q6** (khi có tính năng chuyển tiền người → người) Người chơi chuyển xu tới một **tên thấy ở `1007`** mà là danh tính đám đông — xu
  vào một tài khoản không bao giờ dùng. Các cách: (a) nhận như mọi tài khoản (người gửi mất xu như gửi cho người không hoạt động — và nhà
  giữ xu đó); (b) từ chối như "tài khoản không tồn tại" (lộ: tên vừa thấy lại "không tồn tại"); (c) **luật chung cho mọi tài khoản**:
  chuyển tới tài khoản không đăng nhập quá N ngày thì tự hoàn sau M ngày (áp cho cả người thật ⇒ không lộ, không ai mất xu vào danh
  tính); (d) cách khác. **Agent không chọn** — đây là tiền người chơi thấy.

---

## 13. Vòng soát 1 (server-b4, 2026-10-13) — đã sửa

| Mục | Sửa ở |
|---|---|
| Chặn 1: bản chia phải ghim theo nhịp | §6 — **lưu kết quả** (`game.crowd_chunk`), đọc không chia; test §6.3 |
| Chặn 2: nhịp gửi lại không được hại lô | §5 — `request_id` ngẫu nhiên, nhịp không rõ bị bỏ, không gửi lại; dẫn `TaiXiuRoundStore.cs:863-879`; host mới đọc `game.crowd_chunk` |
| `tU` = danh sách tên `1007`, không giảm | §7 (bất biến + test) |
| Mọi vị từ kind / mọi chỗ liệt kê người | §4.1 (bảng có `file:dòng`) |
| Chuyển tiền tới danh tính | Q6 (chủ dự án quyết) |
| Phế quỹ phình `coin_issuance`; báo cáo tách | §8.5, §10 C4, Q1 |
| C0 là của server-b4, không gấp | §8.3 |
| Nhịp cuối 1–2 s trước đóng là quy tắc có test | §5 |
| Nhịp một lệnh con mà có hoàn | §6.2 |
| Cổng sau giờ đầu ở C4 | §10 |

---

## 14. Thông số chỉnh được (chủ dự án: "chỉnh trong admin bao nhiêu tùy thích")

Một dòng mỗi game trong **`game.crowd_settings`**; người lái đọc lại **mỗi ván** (đổi là có hiệu lực từ ván sau, không khởi động lại).
Chưa có trang quản trị (P8) ⇒ hôm nay chỉnh bằng lệnh worker `crowd-settings show|set`; trang admin sau này sửa **đúng bảng này**. Mỗi
cột có CHECK giới hạn (sai giá trị ⇒ DB từ chối, không chạy với số điên).

| Cột | Mặc định | Ý nghĩa |
|---|---|---|
| `enabled` | false | Bật tầng đám đông của game |
| `peak_bettors` | 2.500 | Số tên đám đông một ván ở giờ đỉnh (hai cửa) |
| `peak_stake` | 1.000.000.000 | Tiền **nền** của quỹ mỗi cửa ở giờ đỉnh |
| `hourly_percent` | đường cong `BotAudience` ×100 | 24 số 0–100: phần trăm của đỉnh theo giờ địa phương |
| `jitter_percent` | 8 | Nhiễu ± của mục tiêu ván |
| `chunk_ms` | 2.500 | Một nhịp mỗi cửa mỗi chừng này |
| `share_max` | 10.000.000 | Lệnh con lớn nhất của đám đông (cược to là việc bot mặt) |
| `counter_cap` | **5.000.000.000** | **Trần thua mỗi ván**: độ nghiêng tối đa của quỹ |
| `counter_step_max` | 500.000.000 | Phần đối ứng tối đa mỗi nhịp |
| `counter_percent` | 40 | Phần trăm khoảng lệch khép tối đa mỗi nhịp |
| `counter_quiet_ms` | 3.000 | Không đối ứng trong chừng này cuối giờ cược |
| `changed_at`, `changed_by` | — | Ai đổi, lúc nào |

**Bot mặt dùng chung bảng này (chủ dự án 2026-10-13: "chỉnh gì thì áp dụng hết"):** `enabled` bật/tắt cả bot mặt lẫn đám đông
của Tài Xỉu; `peak_bettors` là **tổng** số người của phòng — bot mặt 5% (`CrowdPlan.FaceSharePercent`, tối đa số bot đang ở Tài
Xỉu), đám đông phần còn lại; `hourly_percent`/`jitter_percent` chung; `peak_stake` là mức tiền chung — bot thường cược bằng trung bình
một tên đám đông (`2 × peak_stake / (peak_bettors × 1,2)`), khá ×3, cá mập ×10, số tiền kiểu người thật. Biến môi trường
`TaiXiu:Bots:PeakBettors` và bảng mệnh giá cũ bỏ; còn lại ở môi trường: bật bot trên host, bù ví, chat. Sicbo vẫn cấu hình riêng.

### 14.1 Lược đồ C1 (đóng băng — các nhánh code song song dựa vào đây)

```sql
INSERT INTO identity.player_kind (code, name) VALUES (3, 'crowd');

CREATE TABLE game.crowd_settings (
    game_id          smallint    PRIMARY KEY REFERENCES game.game_switch (game_id),
    enabled          boolean     NOT NULL,
    peak_bettors     integer     NOT NULL CHECK (peak_bettors BETWEEN 0 AND 20000),
    peak_stake       bigint      NOT NULL CHECK (peak_stake BETWEEN 0 AND 100000000000),
    hourly_percent   smallint[]  NOT NULL CHECK (cardinality(hourly_percent) = 24 AND 0 <= ALL (hourly_percent) AND 100 >= ALL (hourly_percent)),
    jitter_percent   smallint    NOT NULL CHECK (jitter_percent BETWEEN 0 AND 50),
    chunk_ms         integer     NOT NULL CHECK (chunk_ms BETWEEN 500 AND 10000),
    share_max        bigint      NOT NULL CHECK (share_max BETWEEN 10000 AND 1000000000),
    counter_cap      bigint      NOT NULL CHECK (counter_cap BETWEEN 0 AND 100000000000),
    counter_step_max bigint      NOT NULL CHECK (counter_step_max BETWEEN 0 AND 100000000000),
    counter_percent  smallint    NOT NULL CHECK (counter_percent BETWEEN 0 AND 100),
    counter_quiet_ms integer     NOT NULL CHECK (counter_quiet_ms BETWEEN 0 AND 60000),
    changed_at       timestamptz NOT NULL,
    changed_by       text        NOT NULL CHECK (length(btrim(changed_by)) BETWEEN 1 AND 100)
);

CREATE TABLE game.crowd_pool (
    game_id   smallint NOT NULL REFERENCES game.game_switch (game_id),
    side      smallint NOT NULL CHECK (side IN (1, 2)),
    player_id bigint   NOT NULL UNIQUE REFERENCES identity.player (id),
    PRIMARY KEY (game_id, side)
);   -- + trigger chỉ khẳng định: player_id là kind = 3

CREATE TABLE game.crowd_chunk (
    round_id     bigint      NOT NULL REFERENCES game.round (id),   -- KHÔNG CASCADE: nén P7B xoá + đếm (V020, server-b4)
    side         smallint    NOT NULL CHECK (side IN (1, 2)),
    chunk_no     integer     NOT NULL CHECK (chunk_no >= 0),
    request_id   uuid        NOT NULL UNIQUE,
    identity_ids bigint[]    NOT NULL,
    amounts      bigint[]    NOT NULL,
    created_at   timestamptz NOT NULL,
    PRIMARY KEY (round_id, side, chunk_no),
    CHECK (cardinality(amounts) BETWEEN 1 AND 1000 AND cardinality(identity_ids) = cardinality(amounts) AND 0 < ALL (amounts))
);
-- runtime: SELECT trên ba bảng; INSERT crowd_chunk; INSERT crowd_pool; UPDATE các cột thông số của crowd_settings
-- identity.keep_bot_logins: kind IN (2, 3)
```

