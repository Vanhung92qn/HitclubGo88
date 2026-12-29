# Trang chi tiết người chơi (admin): xem mọi thứ, khoá tài khoản, cấm chơi từng game, cấm chat
Ngày: 2026-11-27 · Trạng thái: 🟢 HIỆN HÀNH — kế hoạch đã duyệt, chủ chốt 11 câu + chữ §8 (27/11, §9.0). Đợt A (xem, V540) và bản 2 giao diện LIVE; đợt B1 (tài khoản, V541) XONG, chờ lead gộp; B2, B3 chưa làm.

Chủ giao (qua lead, 27/11): trang admin chi tiết một người chơi "siêu đầy đủ". Trang cho xem mọi thứ về người đó, và cho sửa, khoá tài khoản,
cấm, cấm chơi từng game. Đây là tính năng sandbox được phép (`TINH-NANG-CHO-PHEP.md`).

Quy ước đường dẫn: `GH` = `backend/src/Platform.GameHost`, `INF` = `backend/src/Platform.Infrastructure`, `SQL` = `INF/Persistence/Sql`,
`ADM` = `backend/src/Platform.Admin`.

**Mục lục**
- §0 Tóm tắt
- §1 Hiện có
- §2 Đợt A: xem
- §3 Đợt B1: tài khoản
- §4 Đợt B2: cấm chơi từng game
- §5 Đợt B3: cấm chat
- §6 Lược đồ dùng chung
- §7 Đường tiền
- §8 Chữ người chơi thấy
- §9 Câu hỏi cho chủ
- §10 Các bước và cách kiểm
- §11 Ngoài phạm vi

---

## 0. Tóm tắt

- **Đợt A — Xem.** Trang chi tiết mở từ danh sách Người chơi và chỉ đọc:
  - danh tính, phiên và thiết bị;
  - tiền: ví, két, ví bàn, phiên đang giữ tiền, nạp/rút, giftcode;
  - lãi lỗ trọn đời và hôm nay theo game, ván gần đây;
  - ghế/phiên đang mở, thư đã nhận, nhật ký admin.

  Mọi lần đọc đi qua hàm definer của `admin_board_reader`. Không chạm đường tiền.
- **Đợt B1 — Tài khoản:**
  - khoá có hạn hoặc vô hạn, mở khoá;
  - đăng xuất cưỡng bức;
  - đặt lại mật khẩu;
  - đổi tên hiển thị, nếu chủ cho (Q3).

  Khoá dùng lại cơ chế P4 đã có sẵn phía nhận. Phía phát hiện chưa ai dùng (§1.2); B1 nối nó và bịt hai lỗ.
- **Đợt B2 — Cấm chơi từng game, có hạn.** Không có chỗ chặn chung sẵn: công tắc game chỉ chặn lúc **mở ván**, không chặn cược (§1.3).
  Đề xuất chặn ở **7 cổng C#** mà mọi lệnh của người chơi đều đi qua (§4.2). Thêm **một điều kiện SQL** trong lần giữ tiền / chia bài của
  bàn bài, để người đang ngồi bị loại ở ván kế (§4.3). Một sự kiện bus báo mọi host (§4.4).
- **Đợt B3 — Cấm chat.** 6 chỗ chặn phủ mọi dòng chat của người thật (§5).
- **Một bảng** `identity.player_restriction` giữ cả khoá, cấm game và cấm chat, kèm lịch sử (§6). Ghi qua hàm SECURITY DEFINER của vai
  NOLOGIN mới `player_admin`, kiểm hai chiều (khuôn V491).
- **Đường tiền:**
  - không thao tác nào ghi số dư;
  - ván đang mở quyết toán bình thường; tiền trả về ví (ví bàn, phiên Bắn Cá, rút chip) không bao giờ bị chặn;
  - lệnh cấm đọc hỏng ⇒ từ chối (§7).

---

## 1. Hiện có (đã đọc mã)

### 1.1 Trang Người chơi

- **API** `ADM/AdminPlayerEndpoints.cs`:
  - danh sách có lọc;
  - đổi nhãn (`/label`), cộng/trừ tiền (`/adjust`, làn Nạp/Rút);
  - xem / gỡ SĐT (`/phone`, `/phone/unlink`);
  - lịch sử lệnh tiền theo người (`/api/admin/money-adjustments?player=`).
- **Ghi:** cần superadmin + CSRF + kiểm toán (`ADM/AdminPlayerEndpoints.cs:51-67`). Đọc chỉ cần phiên đăng nhập.
- **Kiểm toán:** `audit.event` (`SQL/V030…:158-174`), ghi qua `INF/Backoffice/BackofficeAudit.cs:12-33` trong cùng giao dịch với thay đổi.
  `backoffice_app` được INSERT + SELECT bảng này.
- **Giftcode theo người** đã có: `GET /api/admin/giftcodes/{id}/uses?player=` (`ADM/AdminGiftcodeEndpoints.cs`), chỉ superadmin đọc.
- **SPA:** `ADM/web/src/Players.tsx`, với `PlayerPhone.tsx` (ngăn SĐT) và `MoneyAdjust.tsx`. Trang chọn view bằng state (`App.tsx:365`),
  không có URL. Nhảy từ trang này sang trang khác theo khuôn `SlotJump` (`App.tsx:371, 658`).
- **Lịch sử chơi** của người chơi đã có ở lõi: `INF/Lobby/GameHistory.cs`.
  - `ReadPageAsync` (:94): các dòng popup hồ sơ.
  - `ReadRoundsAsync` (:133): ván đã kết trong một khoảng, có loại tham chiếu + id ván.
  - Cả hai đọc bằng `platform_app`.
- **Lãi lỗ trọn đời theo game:** `report.player_lifetime(p)` (`SQL/V016…:290`).

### 1.2 Khoá tài khoản và đá phiên (P4, `docs/THIET-KE-P4.md` §1, V5)

- `identity.player.status` có `CHECK (1, 2)`; 2 là khoá (`SQL/V003_identity.sql:42-43, 60`). **Không mã nào ghi giá trị 2**: chỉ vai
  owner ghi được, và chỉ e2e/test dùng (`e2e/run.sh:195-200`).
- **Một luật cho cả hệ:** `INF/Identity/LoginStateSql.cs:42-46`.
  - `status <> 1` thì là Locked, và xét trước cả thu hồi, hết hạn, rảnh.
  - Luật chạy ở mọi lần xác thực (`PostgresIdentityService.cs:598, 621, 637, 664, 733`).
  - Luật chạy **trong giao dịch tiền** của gần như mọi game, qua `IsLive`: các kho cược theo lô, Aviator, Sun Rồng, Kỳ Lân, Lô Đề, slot,
    X2, slot cc30, Trên Dưới, tip Live, giữ tiền / chia bài của bàn bài.
- **Khoá không thu hồi phiên.** Mở khoá thì phiên cũ chưa hết hạn sống lại.
- **Sự kiện bus `player.locked {p}`** (`Platform.Core/Cluster/IClusterBus.cs:47-48`) đã có bên nhận: `LoginSweep.cs:78-82`, `Cc30Bus.cs:50`,
  `BanCaSockets.cs:181`, `C5LiveSockets.cs:164`, `LoDeChatRoom.cs:144`. **Chưa ai phát**: `grep "new PlayerLocked"` chỉ ra bộ giải mã
  (`INF/Cluster/ClusterEventCodec.cs:133`).
- Host admin đã chạy bus (`ADM/Program.cs:10`, qua `AddPlatformDefaults`), nên phát được.
- **Lượt quét 30 s** (`GH/Realtime/LoginSweep.cs`) chỉ phủ socket sảnh / minigame / dual. Bốn sổ socket riêng (Bắn Cá, cc30, C5/Volta,
  Lô Đề) không có lượt quét: mất sự kiện thì socket còn mở.
- 🔴 **Lỗ có sẵn:** lô bắn Bắn Cá **không kiểm phiên sống**. `EnsureLiveAsync` chỉ được gọi lúc mở phiên
  (`INF/Games/BanCa/BanCaSessionStore.cs:538, 2344`), không gọi trong `WriteAsync` (:582).
  - Hệ quả: người bị khoá mà đang ngồi bàn cá, nếu mất sự kiện, vẫn bắn tiếp tới khi socket rớt.
  - Hôm nay chưa ai khoá được, nên lỗ chưa chạm tới.
- **Một phiên sống mỗi người:** `uq_login_one_live` (`SQL/V005…`). Mã thu hồi chỉ cho 1, 2, 3. Mã mới phải ≥ 8
  (`Platform.Core/Identity/IdentityContracts.cs:107-109`); bản build không biết mã đó đọc nó là "đã hết" (`LoginStateSql.cs:24-31`).

### 1.3 Công tắc game — vì sao không dùng làm chỗ cấm

- `game.game_switch` (`SQL/V012_game_switch.sql:18-28`); mảnh SQL dùng chung `GameSwitchStore.IsOpen` (`INF/Games/GameSwitches.cs:134`).
  Chính mã ghi rõ: "the RULE is not here: it is a condition of each game's own statement" (:118-122).
- Với game theo ván (Tài Xỉu, Sicbo, Baccarat, Roulette, Xèng, Keno, Bầu Cua, Xóc Đĩa, Rồng Hổ, Sun Rồng, Kỳ Lân, Aviator, Blackjack,
  Lô Đề, 13 game Live), công tắc chỉ nằm **trong câu mở ván**.
  - Ví dụ: Tài Xỉu mở ván `TaiXiuRoundStore.cs:258`, còn câu cược chỉ kiểm phiên đăng nhập (:921).
  - Live: mở ván `LiveBetStore.cs:127`, cược :1013.

  Vì vậy đặt lệnh cấm cạnh mọi chỗ kiểm công tắc thì sót gần hết các lần cược.
- Tầng đăng nhập không biết game: một socket `/ws/minigame` phục vụ Tài Xỉu, slot và Trên Dưới; `/socket.io/` phục vụ mọi game cc30.
- Sổ cái không mang gid (`LedgerReference(Kind, Id)`). Cược Tài Xỉu đi theo lô tới 256 lần, nên một lần bị cấm làm hỏng cả lô.
- **Không có khái niệm cấm, khoá chat hay hạn chế người chơi nào** trong mã.
  - Tiền lệ dữ liệu theo (game, người): `game.slot_force (game_id, player_id)` (`SQL/V170_minislot.sql:118-134`).

---

## 2. Đợt A — Xem (chỉ đọc)

### 2.1 Mở trang
- Bấm một dòng ở Quản lý › Người chơi ⇒ view `player` mang id (state, khuôn `SlotJump`). Có nút quay lại danh sách, giữ bộ lọc.
- Về sau các bảng người chơi của trang game (Game bài, Slot, Bắn Cá…) cũng nhảy tới đây: một hàm `openPlayer(id)` dùng chung.
- Phong cách: khuôn trang admin bản 2 (Sun Rồng, `SunRong.tsx` + `sunrong.css`); tiền tố CSS riêng `pd-`.

### 2.2 Nội dung (mỗi khối một hàm đọc, tải song song)

| Khối | Hiện gì | Nguồn |
|---|---|---|
| Đầu trang | ảnh đại diện; tên đăng nhập; tên hiển thị; id; loại; nhãn (sửa tại chỗ như danh sách); tài khoản thử; **trạng thái**; ngày tạo + IP lúc tạo; SĐT, email và Telegram; các hạn chế đang có kèm hạn; các nút thao tác (B1–B3) | `identity.player` (V003, V034, V432), `identity.phone_link` (V490), `identity.player_email` (V492), `identity.player_restriction` (§6) |
| Tiền | ví chính; két; ví bàn (AK 3); ví bàn Poker (AK 69); phiên Bắn Cá đang mở (ký quỹ AK 72); phiên Trên Dưới đang mở (AK 29); phiên Đào Vàng đang mở (AK 79, từ V1133); yêu cầu rút đang giữ (AK 91) | `ledger.account` theo chủ; `game.banca_session`, `game.trenduoi_session`, `game.daovang_session`, `game.admin_money_adjust` |
| Nạp / rút / cộng-trừ | lịch sử lệnh của người này (đã có) + tổng nạp, tổng rút trọn đời | `game.admin_money_adjust_list` (đã có), thêm tổng |
| Giftcode | các lần dùng mã của người này (đã có, chỉ superadmin) | V520–V521 |
| Lãi lỗ | hôm nay và 7 ngày (ngày nghiệp vụ VN): ròng trên ví chính theo game, mọi game; trọn đời theo game: mọi ván đã kết, mọi game | `game.admin_player_nets` (bút toán ví chính từ mốc, theo game); `game.admin_player_lifetime`: `report.player_lifetime(p)` của thống kê, cộng chín game thống kê chưa biết, đọc từ bảng ván của chúng (§2.3) |
| Sao kê ví chính | mọi bút toán ví chính, mới nhất trước: lúc, game hoặc nguồn, loại giao dịch, số tiền, số dư sau. Đúng từng đồng, đọc theo chỉ mục `(account_id, account_seq)` | `game.admin_player_statement` + `game.admin_reference_game` (game của một tham chiếu) |
| Đang ở đâu | phiên đăng nhập còn sống không; ghế đang ngồi (bàn bài, Poker AOF, Chắn, Cờ Úp, Xì Dách, Blackjack: game, bàn, từ lúc); phiên Bắn Cá / Trên Dưới / Đào Vàng đang mở; lượt slot gần nhất | `identity.login`; các bảng ghế `left_at IS NULL`; khuôn CTE "busy" của `game.admin_bot_wallets` (V442:64-78) |
| Phiên & thiết bị | các lần đăng nhập: lúc tạo, dùng gần nhất, hết hạn, thu hồi + lý do, IP, user agent, device id, nền tảng. Giữ 180 ngày sau khi hết | `identity.login` (V003:109-134) |
| Thư | thư còn trong hộp (thư người chơi đã xoá không hiện: chỉ mục của hộp chỉ phủ thư chưa xoá); đã đọc chưa | `game.admin_player_mail` (đọc `lobby.mail`) |
| Nhật ký | mọi thao tác admin lên người này | `audit.event WHERE target = 'player:<id>'`; `identity.phone_event`; lịch sử `player_restriction` |

- **"Đang ở đâu" chỉ đúng tới mức DB biết.**
  - Socket nào đang mở ở host nào thì nằm trong RAM từng game host (`GH/Realtime/SocketRegistry.cs:18-19`; hai host xanh/lục). Host admin
    không đọc được và bus không có hỏi–đáp.
  - Ghế, phiên đang mở và phiên đăng nhập còn sống thì DB biết.
  - Biết chính xác "đang xem game X" cần mỗi host ghi presence lên DB (Q11).
- **Không tách được "đang cược bao nhiêu ở ván chưa kết"** theo người một cách rẻ: ký quỹ là theo ván, không theo người. v1 bỏ, ghi
  ở §11.
- **Quyền xem.** Mọi admin có phiên đều xem được. SĐT, email, IP và thiết bị đầy đủ chỉ superadmin thấy (chủ chốt Q9). Admin khác thấy
  SĐT và email đã che, không thấy IP / thiết bị. Tab giftcode chỉ superadmin.

### 2.3 Cách đọc (đã làm, V540)
- **Hàm** (SECURITY DEFINER, `search_path` ghim, chủ `admin_board_reader`, EXECUTE chỉ cho `backoffice_app`):
  `identity.admin_player_profile`, `game.admin_player_money`, `game.admin_player_seats`, `identity.admin_player_logins`,
  `game.admin_player_statement`, `game.admin_player_nets`, `game.admin_player_lifetime`, `game.admin_player_mail`, `game.admin_player_giftcodes`.
  - Thư đọc qua schema `game`, không phải `lobby`: `backoffice_app` không có USAGE trên `lobby`, và không nới thêm.
  - `game.admin_reference_game(kind, id)` trả game của một tham chiếu sổ cái (đọc theo khoá chính bảng ván). Chỉ hai hàm sao kê / ròng gọi
    nó; `backoffice_app` không gọi được.
  - 🔴 **Loại tham chiếu mới của sổ cái phải có một dòng ở đây**: trong hàm này (tiền của ván), hoặc trong `REFERENCE_NAMES`
    (`web/src/gameNames.ts`, tiền không thuộc game nào). Chín game thêm sau V540 không có (Keno 2415, Bát Môn, Tam Hoa, Đào Vàng, Plinko,
    Number Game, Hắc Hồng, Cò Quay Nga, Long Tu) nên trang ghi "Loại 39", cho tới V1133 (2026-12-29). `LobbyGameNamesTests` so hai
    danh sách với `LedgerReferenceKind`: thiếu là đỏ.
  - **Trọn đời**: thống kê của P7b (`report.round_positions`) không biết chín game ấy, và cũng không nén, không xoá ván của chúng, nên
    `game.admin_player_lifetime` đọc thẳng bảng ván. 🔴 Khi P7b nhận một game trong số đó thì bỏ nó khỏi hàm này trong cùng migration, nếu
    không nó bị đếm hai lần; cùng bài kiểm trên giữ điều đó.
- **Quyền thêm cho `admin_board_reader`:** đúng các cột cần (`identity.login` đủ cột trừ `handle`; `ledger.entry`, `ledger.transaction`
  phần đọc; `lobby.mail` trừ nội dung; `(id, game_id)` của mọi bảng ván). `backoffice_app` vẫn không đọc được `password_hash`.
- **Chỉ mục mới:** `audit.event (target, id DESC) WHERE target IS NOT NULL` cho nhật ký admin theo người.
- **Không dùng `GameHistory.ReadPageAsync`:** phép đó là góc nhìn của người chơi (cửa sổ "thời gian lưu", "xoá lịch sử"). Trang admin cần
  mọi thứ, nên dùng sao kê ví chính.
- **Che / bỏ trường:** ở C# (`PlayerDetailAdmin`), một chỗ, bằng đúng hàm của lõi (`PhoneNumbers.Masked`, `EmailAddresses.Masked`).
  "Phiên còn sống" tính bằng luật `LoginStateSql.IsActive` + hạn + `LoginPolicy.IdleLimit`, đồng hồ của ứng dụng.
- **Một ảnh chụp:** `GET /detail` đọc mọi khối trong một giao dịch REPEATABLE READ. Các tab phân trang theo con trỏ `before=`, ≤ 200 dòng.
- **Endpoint:** `ADM/AdminPlayerDetailEndpoints.cs` (`/detail`, `/statement`, `/logins`, `/mail`, `/giftcodes`, `/audit`).
  SPA: `PlayerDetail.tsx` (`playerdetail.css`, tiền tố `pd-`), mở từ danh sách Người chơi.

---

## 3. Đợt B1 — Tài khoản

Mọi thao tác dưới đây:
- cần superadmin + CSRF;
- có lý do 1–500 ký tự;
- ghi `audit.event` trong cùng giao dịch, không bao giờ kèm bí mật;
- ghi qua hàm của vai NOLOGIN mới **`player_admin`**. Vai này chỉ có đúng quyền cần, và kiểm hai chiều thành viên như V491:17-36.

### 3.1 Khoá / mở khoá
- **Khoá** (một giao dịch READ COMMITTED):
  1. Câu đầu tiên là `UPDATE identity.player SET status = 2 WHERE id = $1 AND kind = 1`, kiểm đúng 1 dòng. Câu này khoá dòng người chơi,
     xung đột với `FOR NO KEY UPDATE` của lần đăng nhập (`PostgresIdentityService.cs:873-893`). Nhờ vậy không lần đăng nhập nào lọt qua
     giữa chừng.
  2. Thêm dòng `player_restriction` loại 1, có hạn (`until`) hoặc NULL là vô hạn.
  3. Thu hồi mọi phiên chưa thu hồi, mã mới **8 = admin** (migration mở CHECK `revoke_reason`).
  4. Ghi kiểm toán, rồi COMMIT.
- **Sau COMMIT** (không làm trong giao dịch): host admin `PublishAsync` hai sự kiện `player.locked {p}` và `login.ended {ids, r: 8}`.
  - Phát lỗi thì chỉ ghi cảnh báo, vì lượt quét bắt lại được (§3.5).
  - Người bị khoá thấy chữ ở §8.
- **Mở khoá:** đánh dấu dòng khoá đã gỡ, rồi `UPDATE … SET status = 1 WHERE id = $1 AND status = 2 AND NOT EXISTS (khoá khác còn hiệu lực)`.
  Phiên cũ đã bị thu hồi, nên người chơi phải đăng nhập lại.
- **Khoá có hạn:** `status` vẫn là nguồn sự thật duy nhất. Không đổi `LoginStateSql`, vì luật đó nằm trong hàng chục câu tiền.
  - Worker có việc "mở khoá tới hạn" (30 s một lần): gỡ dòng đã quá `until`, rồi `status = 1` bằng cùng câu có điều kiện.
  - Worker chết thì khoá kéo dài hơn hạn, tức là hỏng thì ĐÓNG.
  - Đồng hồ: `until` so bằng `now()` của DB **trong câu SQL**. Không trộn với `TimeProvider`.

### 3.2 Đăng xuất cưỡng bức
- Thu hồi mọi phiên (mã 8) + `login.ended` sau COMMIT. Không đổi `status`: người chơi đăng nhập lại được ngay.
- Thêm `LoginEnd.AdminEnded = 8`, đọc trước khi có ai ghi. Socket bị đá với lý do 1, chữ ở §8. Hôm nay mã lạ đá im lặng với lý do 0
  (`GH/Realtime/SocketSession.cs:1069-1074`).

### 3.3 Đặt lại mật khẩu (đề xuất; chủ chọn ở Q2)
- Server sinh mật khẩu ngẫu nhiên bằng RNG mật mã, 12 ký tự, đúng luật `IdentityRules` (có chữ và số).
- Tính băm **ngoài** giao dịch bằng `PasswordHashing`, đã đăng ký ở host admin (`INF/Backoffice/BackofficeServiceCollectionExtensions.cs:17`).
- Giao dịch: câu đầu `UPDATE identity.player SET password_hash` (khoá dòng, như luật P4 `THIET-KE-P4.md:697-706`), rồi thu hồi phiên (mã 8),
  rồi kiểm toán **không có mật khẩu**.
- Mật khẩu chỉ nằm trong thân câu trả lời HTTP, hiện **một lần** trên trang để admin đọc cho người chơi.
  - Host admin không log thân request/response. Bài quét log chứng minh điều này.
- Client web không đổi mật khẩu được: popup có sẵn nhưng hỏng sau vá #1, và hồ sơ hiện "Vui lòng đổi mật khẩu qua app"
  (`ProfilesPopup.ts:344-347`). Việc mở đổi mật khẩu cho người chơi là việc riêng (Q2).
- Bài đua: đặt lại vs đăng nhập, cả hai thứ tự, không thử lại (`KE-HOACH-NEN-TANG.md:552`).

### 3.4 Đổi tên hiển thị (chỉ khi chủ cho, Q3)
- V017:8-9 ghi nguyên tắc: "a person's names are theirs and never change behind them". Đổi tên người thật là bỏ nguyên tắc đó, nên phải chủ chốt.
- Nếu làm:
  - luật giống lúc đăng ký: `^[a-z0-9]{6,15}$`, duy nhất, khác tên đăng nhập;
  - hàm definer báo "đã có người dùng";
  - socket đang mở giữ tên cũ tới lần LogIn kế (đề xuất kèm đăng xuất cưỡng bức);
  - bản chép tên trong `game.blackjack_seat`, `game.jackpot_share` và các dòng chat cũ giữ tên cũ (là lịch sử).

### 3.5 Bịt lỗ để "khoá thì đá mọi phiên" đúng thật
- **Lượt quét cho bốn sổ socket riêng** (Bắn Cá, cc30, C5/Volta, Lô Đề), 30 s một lần, như `LoginSweep`.
  - Mỗi sổ đưa ra các cặp (người, phiên) đang mở.
  - Một lần đọc DB theo lô.
  - Phiên đã hết thì đóng socket bằng đúng khung của sổ đó.

  Như vậy mất sự kiện cũng chỉ chậm ≤ 30 s.
- **Lô bắn Bắn Cá kiểm phiên sống** trong giao dịch của lô, giống mọi game khác. Đây là sửa đường tiền: có bài, có đột biến, soát đối kháng.
  - Phương án nhẹ hơn: chỉ dựa vào lượt quét ở ý trên. Đổi lại, người bị khoá còn bắn được tối đa 30 s. Lead chọn.

---

### 3.6 Đã làm (đợt B1, V541)

- **Bảng** `identity.player_restriction` như §6, thêm `what = 4` (đóng vĩnh viễn, không bao giờ gỡ) và cấm chat có thể có `game_id`
  hoặc không (Q6a). Một dòng chưa gỡ mỗi (người, loại, game) bằng chỉ mục duy nhất có điều kiện.
- **Trạng thái 3 = đóng vĩnh viễn** (`ck_player_status` thay bằng một câu `DROP …, ADD …`: giữ ACCESS EXCLUSIVE tới khi migration commit, quét
  bảng nhỏ vài ms). `LoginStateSql` coi mọi trạng thái khác 1 là khoá, nên đăng nhập, socket và REST (token được xét theo login mỗi lần gọi)
  đều từ chối sẵn; trong giao dịch tiền thì chỉ các đường hỏi `LoginStateSql` mới xét lại — Blackjack, Xì Dách, Poker AOF, Chắn, Cờ Úp, nạp
  thêm Bắn Cá, két, giftcode, cashier không hỏi (chạy trên socket bus/quét đóng, hoặc REST vừa xác thực) — ghi ở §3.5. Bảng xếp hạng / top / bảng vàng ẩn nó như ẩn tài khoản thử
  (18 truy vấn `… OR x.status = 3`). Danh sách admin ẩn nó, trừ khi lọc theo trạng thái "Đã đóng".
- **Mã thu hồi 8** (`LoginEnd.AdminEnded`): khoá, đăng xuất cưỡng bức, mật khẩu mới, tên mới. Socket bị đá với lý do 1, câu
  "Phiên đăng nhập đã kết thúc. Vui lòng đăng nhập lại." Đăng nhập khi đang khoá có hạn: "Tài khoản của bạn đã bị khoá tới HH:mm ngày
  dd/MM. Vui lòng liên hệ CSKH." (giờ VN qua `BusinessCalendar`).
- **Vai `player_admin`** (NOLOGIN, không là thành viên của ai, không ai là thành viên của nó) giữ các hàm ghi:
  `identity.admin_lock_player`, `admin_unlock_player`, `admin_end_logins`, `admin_set_password`, `admin_rename_player`, `admin_close_player`,
  `lift_expired_locks`. Câu đầu mỗi hàm khoá dòng người chơi (xung đột với `FOR NO KEY UPDATE` của đăng nhập), rồi mới thu hồi phiên.
- **Host admin** (`PlayerAccountAdmin`, `AdminPlayerAccountEndpoints`): superadmin + CSRF + lý do. Kiểm toán trong cùng giao dịch, báo
  `player.locked` / `login.ended` SAU COMMIT; báo hỏng không làm hỏng lần ghi. Mật khẩu do host sinh (12 ký tự, RNG mật mã, bỏ ký tự dễ
  nhầm), băm ngoài giao dịch, chỉ nằm trong câu trả lời `no-store`, không vào log hay kiểm toán.
- **Worker** `PlayerLockExpiry` (30 s): gỡ khoá tới hạn, trả trạng thái 1 khi không còn khoá nào.
- **Lượt quét 30 s** của game host kiểm thêm các sổ socket (`ISweptSocketBook`: Bắn Cá, cc30, trang C5/Volta, chat Lô Đề, trang Lô Đề Siêu Tốc MD5). Không gửi
  phiên 0 (socket chat chưa đăng nhập).
- **Bắn Cá:** lô bắn kiểm phiên sống trong chính giao dịch của nó (bước 1b của `ApplyAsync`). Câu riêng, sau khoá dòng phiên và sau
  bước đọc lại lô đã ghi. Phiên hết thì lô bị từ chối trọn (`BanCaWriteFailure.LoginEnded`), ghế bị đá mã 2, và lượt quét đóng phiên
  trả ký quỹ về ví như mọi lần đóng.
- **Trang:** các nút Khoá / Mở khoá / Đăng xuất / Đặt lại mật khẩu / Đổi tên / Đóng vĩnh viễn (`PlayerActions.tsx`, chỉ superadmin),
  chip hạn chế trên đầu trang, tab "Hạn chế".
- **Còn biết** (vòng soát 2, báo lead; ngoài phạm vi B1):
  - nạp chip Bắn Cá (`TopUpAsync`) chưa kiểm phiên — vô hại vì lần đóng trả lại; Trên Dưới chỉ kiểm phiên lúc mở;
  - giao dịch tiền của Blackjack, Xì Dách, Poker AOF, Chắn, Cờ Úp không hỏi `LoginStateSql` — chạy trên socket mà bus + lượt quét 30 s đóng;
  - két (`PlayerSafe`), giftcode, cashier (`MoneyRequestStore`) cũng không hỏi trong giao dịch — đi qua REST, mỗi lần gọi xét token theo
    login (`AuthenticateAccessTokenAsync`), nên chỉ lọt một yêu cầu đã xác thực ngay trước lúc khoá;
  - một sổ socket mà `LoginIds()` hỏng mãi thì socket của nó không được quét: một dòng log Error mỗi lượt + bộ đếm
    `realtime.sweep.book_faults` (theo sổ, bước `list` / `end`).

## 4. Đợt B2 — Cấm chơi từng game, có hạn

### 4.1 Nghĩa (đề xuất; chủ chốt ở Q4, Q5)
- Cấm theo **bản game (gid)**, vì bàn, phòng và tiền đều theo gid. Trang có ô "cả họ": Bầu Cua 12/16/323, Xóc Đĩa 9/14/306/321/329…
  Ô này đặt nhiều dòng một lần.
- **Bị cấm** nghĩa là host từ chối mọi lệnh của người đó cho gid đó: vào bàn/phòng, đăng ký xem, cược, quay, mua chip, ngồi, tip.
- **Đang ở trong lúc bị cấm:**
  - ván đang chơi kết thúc bình thường; lượt của người đó máy đánh hộ khi hết giờ, như khi rớt mạng;
  - từ ván kế người đó bị loại;
  - tiền ở ví bàn hay phiên trả về ví chính qua đường đã có.
- Bot (kind 2) và đám đông (kind 3) không bao giờ bị cấm. Khoá ngoại `(player_id, kind = 1)` chặn ngay từ lúc ghi.

### 4.2 Bảy cổng C# (mọi lệnh mới của người chơi)

Mỗi host có một bộ đọc `PlayerRestrictions` (khuôn `GameSwitchCache`, `GH/Tables/GameSwitchCache.cs`):
- đọc **mọi hạn chế đang hiệu lực** của người thật, mỗi 2 s, và đọc ngay khi có sự kiện §4.4;
- câu đọc lấy lệnh cấm còn hiệu lực theo `clock_timestamp()` của DB; giữa hai lần đọc, host so `until` bằng đồng hồ của nó;
- mọi câu tiền (`PlayerRestrictionSql.MayPlay`) so `until` bằng `clock_timestamp()` của DB, không bao giờ bằng giờ host (soát B2: hai câu
  bàn bài từng truyền giờ host; nay mảnh SQL không nhận tham số giờ);
- **hỏng thì ĐÓNG:** quá 10 s chưa đọc được ⇒ mọi lệnh có cổng bị từ chối với "Hệ thống bận" (CLAUDE.md quy tắc 16). `GameSwitchCache`
  cũng thế từ 2026-12-15 (cùng hạn 10 s, nhưng câu là của game đóng: `docs/THIET-KE-P6.md` §5.16).

| # | Cổng | Phủ | Cần thêm |
|---|---|---|---|
| G1 | `SocketSession.ZonePluginAsync` (`GH/Realtime/SocketSession.cs:774-815`) | Tài Xỉu; slot nhỏ + lớn; Trên Dưới; 8 game Dual (Tứ Linh 14, Lộc Thú 16, Rồng Hổ 507, Aviator 506, Sun Rồng 501, Kỳ Lân 508, Tài Xỉu Live 305, Xóc Đĩa Live 306); lệnh ô sảnh 307/308/313/315 | `ZoneCommand` (`ZoneCommands.cs:74-81`) mang cách đọc gid: hằng của game, hoặc gid trong thân lệnh (slot, ô sảnh). Game Dual lấy gid từ `DualGateway` |
| G2 | `TableRooms.ReadToSitAsync` (`GH/…/TableRooms.cs:419`), qua `JoinAsync` / `BookAsync` | ngồi bàn bài (gid 1, 2, 4, 5, 6, 7, 8) | — |
| G3 | `SocketSession.HouseJoinAsync` + `HouseCommandInTurnAsync` (`SocketSession.Houses.cs:111-156, 216-231`) | Xóc Đĩa 9, Bầu Cua 12, Blackjack 13 | — |
| G4 | `Cc30Session.HandleAcceptedAsync` / `SeatFor` (`GH/Games/Cc30/Cc30Session.cs:306-348`) | Sicbo, Baccarat, Roulette, Xèng, Keno, Xì Dách 422, Chắn 408, Cờ Úp 402, Poker AOF 426, 10 slot cc30 | `ICc30Game` thêm `GameId` (hôm nay chỉ có `ServiceId`, `ICc30Game.cs:11-21`) |
| G5 | `ILiveBetDesk.BetAsync` / `TipAsync` (`GH/Games/Live/Shell/LiveBetDesk.cs:157, 186`) + lúc mở socket C5 (`C5LiveHosting.cs:112-139`) + tuyến Volta | tiền của 13 game Live ở mọi đường (trang Sunwin, C5, Volta REST và socket) | — |
| G6 | `BanCaLobby.EnterAsync` (`GH/Games/BanCa/BanCaLobby.cs:195-205`) + nhánh bàn của `BanCaHosting.AdmitAsync` (:177-185) | Bắn Cá 400 | — |
| G7 | cửa riêng của từng game, không cổng chung nào đứng trước: REST Lô Đề (`LoDeClassicRest`, `LoDeMd5Rest`), REST Keno 2415 (`KenoTwentyOfEightyRoutes`), socket Number Game (`NumberGameSocketSession`), REST C6 (`AztecC6Game`) | Lô Đề 302, 2303; Keno 2415; Number Game 609; Kho Báu Aztec 635 | — |

- Lệnh bị từ chối trả đúng khung "từ chối" có sẵn của từng đường, chữ ở §8. Đường nào không có khung thì im lặng.

### 4.3 Người đang ngồi: một điều kiện SQL trong bàn bài
- Bàn bài không đi qua cổng nào ở ván kế: bàn tự giữ tiền hoặc chia bài cho ghế đang ngồi.
- Thêm một mảnh SQL dùng chung `PlayerRestrictionSql.MayPlay(player, game)` (khuôn `GameSwitchStore.IsOpen`). Mảnh này đặt **cạnh** luật
  phiên sống đã có, ở hai chỗ:
  - giữ tiền ván: `HoldCheckSql`, `INF/Tables/CardTableStore.Money.cs:288-315`;
  - chia bài ví bàn: `INF/Tables/CardTableStore.Stack.cs:328-348`.
- Ghế bị cấm được đối xử như ghế có phiên đã hết, theo đường bàn đã có: không được chia, ghế được trả, chip về ví qua lần trả chip.
- Hai chỗ này phủ cả 7 game bàn bài. Mảnh SQL đọc trong giao dịch, nên đọc hỏng thì giao dịch hỏng, tức là ĐÓNG.

### 4.4 Sự kiện bus `player.restricted {p}`
- Phát sau COMMIT mỗi lần đặt hoặc gỡ hạn chế. Mọi host đọc lại bộ `PlayerRestrictions` ngay.
- Sổ socket một game đóng socket của người đó nếu game của socket bị cấm — chỉ ở game mà ván tự quyết toán, không cần người chơi: bàn Bắn
  Cá, và game cc30 không khai `Stakes` (Sicbo, Baccarat, Roulette, Xèng, Keno).
- Game cc30 có phần nối tiếp cần người chơi (slot cc30, Cờ Úp, Chắn, Poker AOF, Xì Dách) KHÔNG bị đóng socket: đóng thì phiên slot dở treo
  tiền tới khi gỡ cấm, ván Cờ Úp thua vì hết giờ (soát B2 của lead, trái Q5). Ở đó lệnh mở tiền bị chặn từng lệnh (§4.6).
- Mất sự kiện thì ≤ 2 s sau bộ đọc vẫn thấy lệnh cấm, nên lệnh mới bị chặn.

### 4.5 Còn sót (đã biết) và cách xử
- **Tự động trong ván đang chơi** (Xì Dách tự rút, Aviator tự chốt, Poker tự rút chip): là phần còn lại của ván đã nhận, nên cho chạy hết.
  Đúng nghĩa §4.1.
- **Cờ Úp tự sẵn sàng / chơi lại:** ván mới bắt đầu ở `CoUpStore` mà không có lệnh người. Cần mảnh `MayPlay` ở câu mở ván Cờ Úp
  (`CoUpStore.cs:497-501`). Kiểm lúc code: Poker AOF, Chắn, Xì Dách có tự vào ván mới không; có thì thêm đúng chỗ đó.
- **Độ trễ của cổng C#:** cổng xét mỗi lệnh trên ảnh chụp của host, đọc 2 s một lần và đọc ngay khi có `player.restricted`. Ở game cc30 khai
  `Stakes`, xét mỗi lệnh bỏ được cửa sổ "socket đã ngồi trước lệnh cấm". Nhưng vẫn còn độ trễ ≤ 2 s của ảnh chụp host khi mất sự kiện.
  Chỗ nào đọc lại trong giao dịch tiền (bàn bài, Poker AOF, Cờ Úp, Chắn) thì không có độ trễ đó.

### 4.6 Đã làm (đợt B2, V542)

**Ghi và đọc lệnh cấm**
- **V542** (`20261127122000_PlayerGameBan`): hai hàm của `player_admin` — `identity.admin_ban_games` (1–64 game một lần: cả họ một lần bấm,
  thời hạn hoặc vĩnh viễn) và `identity.admin_lift_game_bans`. Mỗi game một dòng `what = 2`; cấm lại một game thì dòng cũ được gỡ, lịch sử giữ.
  Cấm quá hạn không bị gỡ, chỉ hết hiệu lực. Tài khoản đã đóng không nhận lệnh cấm mới, nhưng vẫn gỡ được. Bot và đám đông không bao giờ bị
  cấm (khoá ngoại của V541).
- **Host admin:** `BanGamesAsync` / `LiftGameBansAsync`, `POST …/game-bans` và `…/game-bans/lift` (superadmin + CSRF + lý do). Kiểm toán
  `player.game.ban` / `player.game.lift` trong cùng giao dịch; báo `player.restricted {p}` SAU COMMIT.
- **Bộ đọc ở mỗi game host** (`PlayerRestrictions`): đọc mọi lệnh cấm đang hiệu lực 2 s một lần, đọc ngay khi nhận `player.restricted` hoặc
  khi bus nối lại. Lần đọc đầu nằm trong `StartAsync`, trước khi host nhận kết nối.
  - **Hỏng thì ĐÓNG:** chưa đọc được lần nào, hoặc đang đọc hỏng mà lần đọc được gần nhất đã cũ hơn 10 s ⇒ mọi cổng từ chối "Hệ thống đang
    bận, vui lòng thử lại.".
  - Đồng hồ nhảy mà DB vẫn trả lời thì không đóng (bộ test ổ cắm nhảy đồng hồ giả 50 s: nếu đóng theo thời gian, mọi lệnh cược đều đỏ).

**Bảy cổng** — chặn lệnh **mở tiền mới**; cho qua lệnh **nối tiếp phần đã vào ván** (Q5); vẫn cho xem bàn.

| # | Chặn | Cho qua | Người chơi thấy |
|---|---|---|---|
| G1 | Tài Xỉu cược (1000); slot quay (1302) và quay thử (1307); Trên Dưới mở phiên; ô sảnh 307 / 308 / 313; cược của 6 game Dual (Tứ Linh, Lộc Thú, Rồng Hổ, Aviator, Sun Rồng, Kỳ Lân) | X2 và dừng X2; Trên Dưới đoán / dừng; Aviator chốt lời / tự chốt | câu §8 trong khung lỗi của lệnh đó (`ZoneStake`) |
| G2 | ngồi / đặt chỗ bàn bài | — | câu §8 (`JoinRefused`, toast) |
| G3 | vào phòng nhà cái; cược trong phòng (`HouseRoomCommand.Stakes`) | Blackjack rút / dằn / gấp đôi / bảo hiểm | câu §8 |
| G4 | game cc30 không khai `Stakes` (Sicbo, Baccarat, Roulette, Xèng, Keno): lần yêu cầu đầu của socket (không tạo ghế). Game khai `Stakes` (slot cc30, Cờ Úp, Chắn, Poker AOF, Xì Dách): chỉ những lệnh đó, xét mỗi lần tới — ghế vẫn tạo | mọi lệnh nối tiếp: bước sau của phiên slot (fo/fg/mg/rg/glt), nước đi / cầu hoà / xin thua Cờ Úp, nước đi / ù / xướng Chắn, tất tay / bỏ / rút / ngồi ngoài AOF, rút / dằn / xác nhận cược Xì Dách; xem sảnh, xem bàn | mã "bảo trì" của chính game (slot 0029, Cờ Úp 0099; Xì Dách: câu §8, mã 2021) |
| G5 | cược và tip ở bàn cược Live (13 game, mọi trang) | — | câu §8 ở cược trang C5 và Sunwin; tip Rồng Hổ Live, Tài Xỉu Jackpot, cược Volta: mã có sẵn |
| G6 | Bắn Cá vào phòng; vé bàn của phiên mở trước lệnh cấm | — | popup bảo trì 503 (khung chỉ có mã); đang ngồi bị đá 3000 / 503 |
| G7 | Lô Đề 302 đặt vé và đặt nhiều ngày; Lô Đề Siêu Tốc 2303 đặt vé và Nuôi số; Keno 2415 và Number Game 609 đặt cược; Kho Báu Aztec 635 mở phiên quay mới | Aztec: các bước còn lại của phiên đang mở, và lần gửi lại một `spin_id` đã quay | 302, 2303 đặt vé: 403 `{msg: câu §8}`. 2303 Nuôi số: mã `MAINTENANCE` cho từng kỳ (trang đó chỉ có câu cho các mã của nó). 2415: 403 `{status, message: câu §8}`. 609: khung `responeBet` mang câu §8. 635: mã `82555`, popup bảo trì đưa về sảnh |

- 🔴 **Game có cửa tiền riêng thì phải tự hỏi lệnh cấm.** Bốn game của G7 (2303, 2415, 609, 635) mở ra sau đợt B2 mà không hỏi: người bị cấm
  vẫn cược được, không bài nào đỏ, tới 29/12/2026. Từ đó `GameBanDoorTests` đòi mọi game của `game.game_switch` hoặc đứng sau một cổng chung
  (đọc từ host dựng thật), hoặc có tên trong danh sách cửa riêng kèm bài dắt một người bị cấm đi qua cửa đó.

- **Socket một game** (`IGameBanBook`): mỗi lần đọc, socket của người bị cấm game đó bị đóng — ở bàn Bắn Cá và game cc30 không khai `Stakes`.
  Ván dở của các game đó tự quyết toán (Q5). Game cc30 khai `Stakes` giữ socket: phiên / ván đã vào chơi tiếp tới hết (sau soát của lead).
- **Lệnh mở tiền của game cc30** (`ICc30Game.Stakes`, mỗi game một `StakeRequests`): mọi lệnh chuyển tiền ví chính vào ván / bàn.
  - Slot cc30 (mọi bản): `ng`, `ngt`.
  - Cờ Úp: vào nhóm, chơi ngay, tạo bàn, vào bằng mã, chơi lại.
  - Chắn: vào nhóm, chơi ngay, tạo bàn, vào bằng mã, chơi lại, vào theo lời mời.
  - Poker AOF: vào nhóm, chơi ngay, vào bàn theo id, ngồi xuống (bốn lệnh mua chip).
  - Xì Dách: vào bàn solo / chung / chơi nhanh / chơi lại, bốn lệnh cược (cửa phụ, đánh biên đi trong `SideBet`), ván mới solo.
  - Bài vét cạn `Cc30StakeDeclarationTests`: mọi lệnh ghế phục vụ (đọc từ `switch` của `HandleAsync`) nằm đúng một trong hai: `Stakes`, hoặc
    danh sách "nối tiếp" có tên trong bài. Lệnh mới chưa phân loại làm bài đỏ.
  - Poker AOF nạp thêm không phải lệnh: driver nạp giữa hai ván (`PokerAofDriver.cs:310`), ngay sau lượt kết thúc ghế bị cấm (:298) trong cùng
    nhịp. Lệnh cấm tới giữa hai câu đó thì chip vào bàn rồi về ví ở nhịp kế (vòng tròn, không mất đồng nào).
  - Ván mới của bàn đang ngồi (Cờ Úp tự chơi lại, Chắn sẵn sàng, Poker AOF ván kế) không cần lệnh: SQL lúc mở ván chặn (mục dưới).

**Đường tiền** — `PlayerRestrictionSql.MayPlay`, đọc trong chính giao dịch lấy tiền:
- **Bàn bài:** câu giữ tiền ván và câu chia bài ví bàn có thêm một cột ⇒ `SeatHoldFault.GameBanned`. Ghế đứng dậy như ghế có phiên đã hết:
  không được chia, chip về ví theo đường trả chip.
- **Poker AOF** (tự chia ván kế): ghế bị cấm nằm trong lượt "kết thúc giữa hai ván" (như rời bàn). Giao dịch chia ván cũng bỏ người bị cấm,
  phòng khi lượt đọc của driver cũ hơn lệnh cấm.
- **Cờ Úp** (mở ván khi cả hai xác nhận, hoặc tự chơi lại): người bị cấm bị mời khỏi bàn (`CoUpLeave.Banned`, client thấy mã bảo trì), không
  trừ của ai, người kia chờ lại.
- **Chắn** (chủ bàn bắt đầu thì chia cho mọi ghế đã sẵn sàng): dấu sẵn sàng của người bị cấm bị thu lại, lần bắt đầu bị từ chối; luật "không
  sẵn sàng" của bàn mời người đó ra. Giao dịch giữ tiền kiểm lại lần nữa.
- Xì Dách, Blackjack không tự cược: mọi cược đi qua lệnh, đã có cổng.

**Trang:** nút "Cấm game" (chọn từng game hoặc bấm tên nhóm để chọn cả nhóm, thời hạn như khoá) và "Gỡ cấm game" (các game đang bị cấm, chọn
sẵn). Danh sách nhóm ở `gameNames.ts` (`GAME_FAMILIES`), dùng chung với "Khoá chat": đủ mọi game hai cổng chơi, mỗi game một lần, có
`LobbyGameNamesTests` giữ. V542 nhận tối đa 64 game một lần, nên trang gửi lựa chọn dài hơn thành nhiều lượt (`playerDetailApi.ts`).
Chip ghi tên game ("Cấm Bầu Cua 4 ô tới …"); quá sáu hạn chế thì nêu sáu và đếm phần còn lại, thẻ "Hạn chế" có đủ. Hộp thoại vẽ trên `document.body`: nằm trong khung hero (có `transform`) thì hộp
`fixed` bị neo vào khung và bị cắt.

**Còn biết / đánh đổi**
- Mất sự kiện bus thì có cửa sổ ≤ 2 s (tới lần đọc kế): lệnh mới qua được cổng C#. Riêng bàn bài, Poker AOF, Cờ Úp, Chắn thì đọc lại trong
  giao dịch tiền.
- Socket cc30 mở trước lệnh cấm ở game không khai `Stakes` (Sicbo, Baccarat, Roulette, Xèng, Keno) còn cược được tới khi sổ đóng nó
  (≤ 2 s). Game khai `Stakes` không có cửa sổ này, chỉ còn độ trễ của ảnh chụp host (§4.5).
- Người bị cấm vẫn vào được sảnh của 5 game khai `Stakes` và xem bàn; tới lệnh ngồi / quay / cược mới bị "bảo trì" (client rời game, như
  G4 cũ).
- Bắn Cá, cc30 (trừ Xì Dách), Volta và tip của hai trang C5 chỉ có khung mã: người chơi thấy "bảo trì" / "không thành công" thay vì câu §8.
- Quyền quay miễn phí đã có không mất: bị chặn cùng lệnh quay, còn nguyên khi gỡ cấm.
- Khi bộ đọc đóng (DB hỏng > 10 s), bot cũng bị từ chối như mọi người.

---

## 5. Đợt B3 — Cấm chat

### 5.1 Nghĩa (đề xuất; chủ chốt ở Q6)
- Cấm chat là cấm mọi game (dòng `player_restriction` loại 3, `game_id` NULL), có hạn.
- Chặn dòng chữ, biểu cảm và "khoe" Aviator, vì biểu cảm đi như dòng chat: `emo_`, `Emotion_`, `e_`.
- **Không** chặn tip: tip là tiền và không có chữ tự do. Dòng tip `game.live_chat` loại 2 không đi qua đường chat (`LiveTipStore.cs:222-231`).
- Dòng đã gửi trước lúc cấm vẫn ở lại trong lịch sử.

### 5.2 Sáu chỗ chặn (phủ mọi dòng chat của người thật; không ai chặn bot vì bot không đi qua các chỗ này)

| # | Chỗ | Phủ | Trả lời khi bị chặn |
|---|---|---|---|
| C1 | `LivestreamChat.SayAsync` (`GH/Games/Live/Chat/LivestreamChat.cs:198-246`): thêm `LivestreamChatRefusal.Banned`, xét trước ngân sách và số dư | 305, 306, 9 phòng C5, Volta 313/325 | 305: dòng đỏ 1958; 306: toast; C5: `BACK_ERROR`; Volta: im lặng. Mỗi chỗ gọi phải ánh xạ giá trị mới: hôm nay giá trị lạ thì im (305, C5) hoặc báo "bận" (306) |
| C2 | `Cc30Session.HandleAcceptedAsync`: bỏ `chat-message` của người bị cấm trước `SeatFor` | Sicbo, Baccarat, Keno, Roulette, Xèng, Cờ Úp, Poker AOF, Xì Dách | im lặng: đường cc30 không có khung từ chối chat |
| C3 | bàn bài: `SocketSession.RoomCommandInTurn` cmd 102 (`SocketSession.Rooms.cs:355`) | 7 game bàn bài | toast `TableFrames.Error` có sẵn |
| C4 | phòng nhà: `SocketSession.HouseCommandInTurnAsync` cmd 102 (`SocketSession.Houses.cs:216`) | Xóc Đĩa 9, Bầu Cua 12, Blackjack 13 | Xóc Đĩa 9: toast; còn lại im lặng |
| C5 | lệnh zone: cờ "là chat" trên `ZoneCommand` / `DualCommand` (`SocketSession.cs:774-815`) | Tài Xỉu 1011, Tứ Linh 102, Aviator 102 + 103, Kỳ Lân, Sun Rồng 1958, Rồng Hổ, Lộc Thú | Tài Xỉu: toast `[5,{cmd:1,mgs}]`; Dual: chỉ khi game có khung riêng. ERROR_MESSAGE của Dual hiện ở mọi game đang mở trên socket (`DualFrames.cs:33-35`), nên tránh |
| C6 | `LoDeChatSocket.ChatAsync` (`GH/Games/LoDe/LoDeChatSocket.cs:333`) | Lô Đề 302, 303 | im lặng |
| C6 (từ 27/12) | cổng C1: `LoDeClassicChat.SayCommand` gọi `LivestreamChat.SayAsync` | Lô Đề 302 (2303 có chat riêng, `LoDeMd5Chat`) | popup lỗi của host `[5,{cmd:1,c:1111,mgs}]`, chỉ người gửi |

- Không có chat: Bắn Cá (client bỏ 2027), sảnh, slot, Trên Dưới. Chắn không có lệnh gửi chat (`ChanSession.cs:91`).
- Phương án khác Q6b, "chặn kín": người bị cấm vẫn thấy dòng của mình, người khác không thấy. Muốn vậy phải sửa từng phòng, vì dòng phải đi
  riêng cho đúng một socket. Không đề xuất cho v1.

### 5.3 Đã làm (đợt B3, V543)

**Ghi và đọc lệnh khoá chat**
- **V543** (`20261127123000_PlayerChatBan`): hai hàm của `player_admin`.
  - `identity.admin_ban_chat`: mọi game (một dòng `what = 3`, `game_id` NULL), hoặc 1–64 game (chọn cả họ); có hạn hoặc vĩnh viễn. Khoá
    lại cùng phạm vi thì dòng cũ được gỡ, lịch sử giữ.
  - `identity.admin_lift_chat_bans`: gỡ dòng mọi game và/hoặc dòng của từng game.
  - V541 đã cho `what = 3` có hoặc không `game_id` (`ck_player_restriction_game`): không đổi ràng buộc nào. Tài khoản đã đóng không nhận
    lệnh khoá mới, vẫn gỡ được. Bot và đám đông không bao giờ bị khoá (khoá ngoại của V541).
- **Host admin:** `BanChatAsync` / `LiftChatBansAsync` (`ChatScope`), `POST …/chat-bans` và `…/chat-bans/lift` (superadmin + CSRF + lý
  do). Kiểm toán `player.chat.ban` / `player.chat.lift` trong cùng giao dịch; báo `player.restricted {p}` SAU COMMIT.
- **Bộ đọc ở host:** một câu đọc cả cấm game lẫn khoá chat (`ReadInForceAsync`). `CheckChat` / `ChatRefusal`: bị chặn khi có dòng mọi game,
  hoặc dòng của đúng game đó, còn hiệu lực. Câu báo lấy hạn xa nhất, có dòng vô hạn thì vô hạn. Hỏng thì ĐÓNG như B2 ("Hệ thống đang bận,
  vui lòng thử lại.").
- **Giờ trong câu §8:** đổi múi giờ ở MỘT chỗ, `BusinessCalendar.LocalTimeOf` (quy tắc 14). Câu chữ nhận lịch, không nhận múi giờ (cả câu
  cấm game của B2). Bài `RestrictionWordsTests` đọc §8 của tài liệu này, đòi mọi câu mã nói có mặt nguyên văn; một hạn qua nửa đêm UTC ra
  đúng ngày VN.

**Sáu cổng** — quy tắc: trả đúng khung lỗi có chữ của chính game đó, kèm câu §8; đường không có khung thì im lặng.

| # | Chỗ | Phủ | Người chơi thấy |
|---|---|---|---|
| C1 | `LivestreamChat.SayAsync`: `LivestreamChatRefusal.Banned`, xét trước mọi luật, ngân sách, số dư | 305, 306, 9 phòng C5, Volta 313/325 (socket chat Volta cũng đi qua đây) | 305: dòng đỏ hệ thống; 306: toast; C5 và Volta: im lặng |
| C2 | `Cc30Session.HandleAcceptedAsync`: `chat-message` (cả `Emotion_`) trước ghế | Sicbo, Baccarat, Keno, Roulette, Xèng, Cờ Úp, Poker AOF, Xì Dách | Xì Dách: mã 2021 với câu §8; còn lại im lặng |
| C3 | `TableActor.OnChat` (`TableServices.ChatRefusal`) | 7 game bàn bài; ghế đang chơi và ghế ngồi xem (vào giữa ván), cả `emo_` | toast `TableFrames.Error` |
| C4 | `HouseRoomCommand.Chat` | Xóc Đĩa 9, Bầu Cua 12, Blackjack 13 | lỗi riêng của game (`XocDiaClassicFrames.Error`, `BauCuaClassicFrames.Error`, `BlackjackFrames.Error`) |
| C5 | `ZoneCommand.Chat` (`DualCommand.Chats`) | Tài Xỉu; Tứ Linh, Lộc Thú, Rồng Hổ, Aviator (chat + khoe), Sun Rồng, Kỳ Lân | Tài Xỉu: toast; Dual: `ERROR_MESSAGE` |
| C6 | `LoDeChatSocket.ChatAsync` | Lô Đề 302, 303 (mỗi game một phòng) | dòng cảnh báo của chính trang, chỉ người gửi nhận (đợt B3b, dưới đây) |
| C6 (từ 27/12) | cổng C1 (`ILivestreamChat.BannedWords`) qua `LoDeClassicChat.SayCommand` | Lô Đề 302 trên socket mini đời B | popup lỗi của host, chỉ người gửi |

- Bài vét cạn: mọi lệnh zone và lệnh phòng nhà tiêu ngân sách "… chat" phải khai cổng chat. Chat Live xét ở C1.
- Không có đường gửi chat: Bắn Cá, slot, Trên Dưới, sảnh, Chắn. Tip đi lệnh tip: không bị chặn (Q6d).

**Trang:** nút "Khoá chat" (ô "Mọi game" hoặc "Chọn game" / cả họ; thời hạn như khoá) và "Gỡ khoá chat" (mọi mục đang khoá, chọn sẵn).
Chip: "Khoá chat mọi game tới …" / "Khoá chat {game} tới …".

**Còn biết / đánh đổi**
- **Đường im lặng không thành "chặn kín":** không client nào tự hiện dòng của chính người gửi trước khi server gửi về. Người bị khoá thấy
  dòng mình không hiện, không có câu báo.
  - cc30: hộp chat chỉ bắn sự kiện gửi (`BTDirector.ts:103`); dòng chỉ hiện khi server gửi `chat-message` (`BTDirector.ts:256`). Xem
    các hộp chat cc30: `ChatPopup3979.ts:418-429`, `ChatPopup3971.ts:496-507`, `ChatPopup3995.ts:446-457`, `ChatPopup3959.ts:509-526`,
    `PopupChat7985.ts:238-251`, `BTChatDialog.ts:361-369`.
  - Volta: chỉ tự hiện khi không có socket chat (`VoltaChatController.ts:70`, `JVoltaChatController.ts:64`). Ở ta `chatWs()` trả tên miền
    socket sport (`VoltaConfig.ts:53-55`, `JVoltaConfig.ts:54-56`).
  - C5: khung lỗi chỉ hiện chữ của chính client cho hai mã có sẵn (`C5BCLChatController.ts:202-208`, `C5_RHLChatViewController.ts:110-111`).
- **Lô Đề:** từ đợt B3b không còn im lặng (dưới đây).
- **Dual:** `ERROR_MESSAGE` hiện ở mọi game Dual đang mở trên cùng socket (`DualFrames.cs:33-35`), như mọi lời từ chối Dual hôm nay. Plan
  định tránh khung này, nhưng mọi khung lỗi có chữ của sáu game Dual đều là nó (`RongHoFrames.cs:382`, `AviatorSunPhungFrames.cs:302`…), nên chọn
  báo (Q6b) thay vì im lặng.
- Cổng xét trên ảnh chụp của host: độ trễ ≤ 2 s khi mất sự kiện (như B2). Bot không đi qua sáu chỗ này.

**Đợt B3b — Lô Đề báo bằng dòng cảnh báo của trang (chủ duyệt 28/11; không migration)**
> 🔴 **Hết hiệu lực cho 302 từ 27/12** (chat 27 gói 3): dây chat Sunwin của 302 (`/lode/ws`, `LoDeChatSocket`, `LoDeChatRoom`) đã xoá;
> 302 chat trên socket mini đời B, trong phòng của chat live lõi, nên câu §8 đi bằng **popup lỗi của host** (`cmd` 1, `c` 1111), chỉ
> người gửi nhận — cùng cổng với C1. Phần dưới giữ lại làm lịch sử của dây cũ; 303 không còn ở dòng này (dọn 2F).
- **Việc:** người bị khoá gửi một dòng ở 302 hoặc 303 thì dòng không được kể cho ai (như C6), và chỉ socket vừa gửi nhận câu §8 (hoặc
  "Hệ thống đang bận, vui lòng thử lại." khi host chưa đọc được lệnh khoá). Câu đi bằng khung `chat` thường của phòng
  (`LoDeChatRoom.WarningFrame`), dưới tên mà trang tự vẽ thành cảnh báo. Người khác trong phòng không nhận gì. Câu không vào lịch sử
  `fetchChatBox`, không vào đuôi chat giữ qua deploy. Không vá client.
- **Tên cảnh báo của từng bản** (`WarningName` ở hosting của bản; tầng họ không ghi cứng gid):

  | Bản | `fromUser` | Client vẽ | Vì sao không tên kia |
  |---|---|---|---|
  | 302 | `""` | chữ đỏ, không tên (`LoDeChatItem.ts:66-69`); cảnh báo số dư của trang cũng dùng nó (`ChatController.ts:116`; nút gửi scene nối là `onChatBtnClick`, `LoDe.scene:521228`) | `"SystemWarning"` ra chữ xanh lá (`LoDeChatItem.ts:58`) |
  | 303 | `"SystemWarning"` | chữ đỏ, không tên (`LDSTChatItemView.ts:58`; `LDSTChatController.ts:91`, dùng ở `LDSTChatView.ts:148, 157`) | `""` ra ": câu" (`LDSTChatItemView.ts:58-64`) |

  Cả hai trang nhận khung `chat` khi `roomName` đúng phòng (302: `WebSocketHandler.ts:105-107`; 303: `LDSTWebSocketHandler.ts:81-83`).
- **Không ai khác mang được hai tên đó:** phòng chỉ kể dòng từ ba chỗ, và cả ba lấy `identity.player.display_name`.
  - `LoDeChatSocket` kể `session.DisplayName` (đọc lúc kiểm token: `PostgresIdentityService.cs:598`, `:620`).
  - Hai bot chat (`LoDeClassicBotChatter.cs:184`, `LoDeSieuTocBotChatter.cs:185`) kể tên đám đông đọc ở
    `LoDeHistoryStore.ReadCrowdNamesAsync` (`LoDeHistoryStore.cs:364-380`, kind 3).
  - Dòng kết quả hay đọc bảng giải đều là dòng bot. Phòng không tự kể dòng nào.
  - Cột đó `NOT NULL` (`V003_identity.sql:40`) và có `CHECK (display_name ~ '^[a-z0-9]{6,15}$')` ở bảng (`V003_identity.sql:57`). Ràng buộc
    giữ cho mọi kind và mọi đường ghi (đăng ký, `identity.rename_bot` V017:57, `identity.admin_rename_player` V541:248, tạo đám đông), chưa
    bao giờ bị bỏ. Vì vậy `""` và `"SystemWarning"` (có chữ hoa) không ra khỏi DB được.
- **Hàng gửi:** khung cảnh báo đi chung hàng gửi của socket (`LoDeChatSocket.Offer`), sau những gì đã xếp. Hàng đầy thì bỏ khung (log),
  không chờ, không cắt socket; dòng phòng kế tiếp mới cắt socket không đọc (như mọi socket).
- **Nhịp:** mỗi dòng gửi lên đổi lấy một khung. 303 tự giới hạn 1 dòng/s; 302 không giới hạn, nhưng socket vẫn có ngân sách 20 khung +
  4 khung/s.

---

## 6. Lược đồ dùng chung (V541)

```
identity.player_restriction
  id           bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY
  player_id    bigint   NOT NULL
  player_kind  smallint NOT NULL DEFAULT 1 CHECK (player_kind = 1)       -- chỉ người thật
  FOREIGN KEY (player_id, player_kind) REFERENCES identity.player (id, kind)   -- uq_player_id_kind (V490)
  what         smallint NOT NULL CHECK (what IN (1, 2, 3))               -- 1 khoá tài khoản · 2 cấm game · 3 cấm chat
  game_id      smallint NULL REFERENCES game.game_switch (game_id)       -- danh sách game đóng
  CHECK (CASE what WHEN 2 THEN game_id IS NOT NULL WHEN 3 THEN true ELSE game_id IS NULL END)   -- cấm chat: một game hoặc mọi game
  until        timestamptz NULL                                          -- NULL = vô hạn
  reason       text NOT NULL CHECK (length(btrim(reason)) BETWEEN 1 AND 500)
  set_at       timestamptz NOT NULL DEFAULT now()
  set_by       bigint NOT NULL                                           -- backoffice.admin_user.id
  lifted_at    timestamptz NULL
  lifted_by    bigint NULL                                               -- NULL + lifted_at = máy gỡ lúc tới hạn
  lift_reason  text NULL
  CHECK (until IS NULL OR until > set_at)

CREATE UNIQUE INDEX … ON identity.player_restriction (player_id, what, coalesce(game_id, 0)) WHERE lifted_at IS NULL
                                                                         -- một dòng chưa gỡ mỗi loại/game
```

- Khoá ngoại `game_id → game.game_switch`: kiểm lúc code xem mọi gid người chơi vào được (kể cả các cổng live 13xx) đều có dòng công tắc.
  Có gid nào thiếu thì dùng danh sách đóng riêng.

- **Hiệu lực** = `lifted_at IS NULL AND (until IS NULL OR until > now())`.
  - Đổi hạn = gỡ dòng cũ + thêm dòng mới trong một giao dịch. Lịch sử giữ đủ.
  - Không xoá dòng; dọn theo §11.
- **Quyền:**
  - `player_admin` (NOLOGIN) được INSERT và UPDATE các cột gỡ.
  - `platform_app` được SELECT các cột cần cho bộ đọc host và mảnh SQL.
  - `admin_board_reader` được SELECT để trang đọc.
  - Hàm ghi: `identity.admin_lock_player`, `admin_unlock_player`, `admin_end_logins`, `admin_reset_password`, `admin_rename_player` (nếu
    Q3 cho), `admin_restrict_player`, `admin_lift_restriction`. Tất cả: `search_path` ghim, đối số kiểm (22023), EXECUTE chỉ cho
    `backoffice_app`.
- **Migration mở `CHECK (revoke_reason IN (1,2,3))`** thành `(1,2,3,8)`. `LoginEnd` thêm 8, dạy người đọc trước.

---

## 7. Đường tiền — điều kiện

- **Không thao tác nào của trang ghi số dư.** Cộng/trừ tiền vẫn đi qua lệnh của làn Nạp/Rút (worker thực hiện).
  - Khoá, cấm và đặt mật khẩu chỉ đổi `identity` và bảng hạn chế.
- **Ván đang mở quyết toán bình thường:**
  - quyết toán, hoàn ván, trả chip, đóng phiên Bắn Cá / Trên Dưới **không** đọc bảng hạn chế;
  - chỉ lần **nhận tiền mới** (cược, mua chip, ngồi, giữ tiền ván kế) bị chặn.
- **Bài bắt buộc:**
  - khoá / cấm giữa ván bàn bài ⇒ ván đó quyết toán đúng, ván kế không chia cho ghế đó, chip về ví chính, đối soát sạch;
  - khoá khi đang có phiên Bắn Cá ⇒ phiên kết thúc, ký quỹ về ví;
  - khoá khi có cược Tài Xỉu trong ván mở ⇒ ván quyết toán, tiền thắng vào ví;
  - khoá khi có yêu cầu rút đang giữ ⇒ admin vẫn duyệt / từ chối được, tiền giữ đi đúng một ngả.
- **Hỏng thì ĐÓNG:**
  - bộ đọc quá 10 s chưa đọc được ⇒ từ chối;
  - mảnh SQL đọc hỏng ⇒ giao dịch hỏng ⇒ từ chối;
  - worker mở khoá chết ⇒ khoá kéo dài.
- **Mọi bảng có khoá chính.** Ghi qua hàm definer của vai NOLOGIN, kiểm hai chiều thành viên. Đọc qua `admin_board_reader`.
  - Không vai SECURITY DEFINER nào thuộc superuser (`LedgerBypassTests.cs:242`).
- **Không `NOTIFY` trong giao dịch.** Sự kiện phát sau COMMIT; mất thì có lượt quét / bộ đọc 2 s bắt lại.
- **Soát:** đối kháng 2 vòng cho B1 (khoá + lô bắn Bắn Cá) và B2 (cổng + mảnh SQL bàn bài). Đột biến cho từng chốt (§10).

---

## 8. Chữ người chơi thấy (NHÁP — chờ chủ duyệt nguyên văn)

| Lúc | Hôm nay | Đề xuất |
|---|---|---|
| Đăng nhập khi bị khoá (modal, `IdentityRules.Locked`) | "Tài khoản của bạn đã bị khoá. Vui lòng liên hệ CSKH." | Vô hạn: giữ nguyên. Có hạn: "Tài khoản của bạn đã bị khoá tới HH:mm ngày dd/MM. Vui lòng liên hệ CSKH." |
| Socket đang mở bị đá vì khoá (`[2,true,1]` + LogIn bị từ chối, `AccountLocked`) | "Tài khoản đã bị khoá." | giữ nguyên |
| Bị đăng xuất cưỡng bức (mã 8) | (mã lạ ⇒ đá im lặng) | "Phiên đăng nhập đã kết thúc. Vui lòng đăng nhập lại." |
| Sau khi admin đặt lại mật khẩu (LogIn bị từ chối) | — | cùng câu trên |
| Bị cấm game, đường có khung từ chối | — | "Bạn đang bị tạm ngưng chơi game này tới HH:mm ngày dd/MM." · vô hạn: "Bạn đang bị tạm ngưng chơi game này." |
| Bị cấm chat, đường có khung từ chối | — | "Bạn đang bị khoá chat tới HH:mm ngày dd/MM." · vô hạn: "Bạn đang bị khoá chat." |

- Giờ theo `Asia/Ho_Chi_Minh` qua `BusinessCalendar`.
- Lý do admin ghi **không** hiện cho người chơi (Q7).

---

## 9. Câu hỏi cho chủ (lead chuyển)

### 9.0 Chủ đã chốt (27/11, lead chuyển; chữ §8 duyệt NGUYÊN VĂN)

| Câu | Chủ chốt |
|---|---|
| Q1 | Khoá có hạn + vô hạn; khoá thì thu hồi phiên (mở khoá phải đăng nhập lại); có hạn thì máy tự mở. |
| Q2 | (a) Server sinh mật khẩu ngẫu nhiên, hiện MỘT lần trên trang, đăng xuất mọi phiên. Mật khẩu sinh ra không bao giờ vào log, kiểm toán hay câu trả lời lần sau. Người chơi tự đổi mật khẩu trên web: để sau. |
| Q3 | CHO admin đổi tên hiển thị người thật, kèm đăng xuất + kiểm toán. Ghi cạnh nguyên tắc V017 rằng chủ đã đổi (27/11). |
| Q4 | Cấm theo gid, có nút chọn cả họ. |
| Q5 | Như đề xuất: ván đang chơi kết thúc bình thường (máy đánh hộ nếu cần); từ ván sau bị loại; ví bàn / phiên trả về ví. |
| Q6 | (a) Chọn được mọi game hoặc từng game; (b) có báo, không chặn kín; (c) chặn cả biểu cảm và "khoe" Aviator; (d) KHÔNG chặn tip. |
| Q7 | Không hiện lý do cho người chơi. |
| Q8 | "Xoá" = (a) đóng vĩnh viễn: khoá vô hạn + ẩn khỏi bảng xếp hạng / danh sách. Tiền trong ví giữ nguyên. |
| Q9 | Mọi thao tác ghi chỉ superadmin. IP + thiết bị chỉ superadmin thấy. |
| Q10 | Có nút đăng xuất cưỡng bức. |
| Q11 | v1 dùng thứ DB biết; presence chính xác để sau. |
| §3.5 (lead) | (a) thêm lượt quét 30 s cho bốn sổ socket; (b) Bắn Cá kiểm phiên sống TRONG giao dịch lô bắn: lô bị từ chối không trừ gì, ký quỹ về ví qua đường đóng phiên có sẵn, chữ client giữ nguyên; bài đua "khoá đúng lúc một lô đang ghi ⇒ lô trọn hoặc bị từ chối", đối soát Bắn Cá sạch; soát đối kháng 2 vòng, đột biến bỏ kiểm ⇒ ĐỎ. |

Hệ quả cho các đợt:
- Q6a: dòng cấm chat có `game_id` NULL (mọi game) hoặc một gid. V541 đã cho điều đó (`ck_player_restriction_game`), B3 không đổi ràng buộc.
- Q8: cờ "đóng vĩnh viễn" để các bảng xếp hạng / danh sách lọc. Làm trong B1, theo đúng cách mỗi bảng đang lọc tài khoản thử.
- Bài quét chữ người chơi thấy khớp đúng §8, kiểu `CashierWordsTests`.

### 9.1 Câu đã hỏi

- **Q1 — Khoá.**
  - Có hạn + vô hạn.
  - Khoá thì thu hồi luôn phiên: sau khi mở khoá, người chơi phải đăng nhập lại.
  - Có hạn thì máy tự mở khi tới giờ.

  Đồng ý?
- **Q2 — Đặt lại mật khẩu.**
  - (a, đề xuất) Server sinh ngẫu nhiên, hiện một lần trên trang, mọi phiên bị đăng xuất.
  - (b) Admin tự gõ mật khẩu mới.

  Có muốn mở cho người chơi tự đổi mật khẩu trên web (vá client, việc riêng)?
- **Q3 — Đổi tên hiển thị người thật.** Hôm nay nguyên tắc là "không đổi tên người sau lưng họ" (V017). Cho admin đổi không? Nếu cho thì
  kèm đăng xuất để tên mới hiện ngay.
- **Q4 — Cấm game theo bản (gid) hay theo họ?** Đề xuất: theo gid, có nút chọn cả họ.
- **Q5 — Đang chơi mà bị cấm game.** Ván đang chơi kết thúc bình thường (máy đánh hộ lượt nếu cần); từ ván sau bị loại; ví bàn / phiên trả
  về ví. Đúng ý?
- **Q6 — Cấm chat.**
  - (a) Cấm mọi game hay chọn game?
  - (b) Từ chối có báo, hay "chặn kín" (người bị cấm vẫn thấy dòng của mình)?
  - (c) Có chặn biểu cảm và "khoe" Aviator không?
  - (d) Có chặn tip không? Đề xuất: không.
- **Q7 — Chữ ở §8.** Duyệt nguyên văn. Có hiện lý do cho người chơi không? Đề xuất: không.
- **Q8 — "Xoá" tài khoản.** Không xoá dòng được: sổ cái có khoá ngoại tới người chơi. Chọn:
  - (a) đóng vĩnh viễn: khoá vô hạn + ẩn khỏi bảng xếp hạng / danh sách;
  - (b) ẩn danh: thêm (a), đổi tên đăng nhập / tên hiển thị thành `xoa<id>`, gỡ SĐT + email.

  Tiền còn trong ví: giữ nguyên, hay thu hồi qua lệnh trừ tiền có lý do?
- **Q9 — Quyền.** Mọi thao tác ghi chỉ superadmin (như hôm nay). IP và thiết bị: mọi admin thấy, hay chỉ superadmin?
- **Q10 — Đăng xuất cưỡng bức** (không khoá) có cần không, hay chỉ cần khoá?
- **Q11 — "Đang online ở đâu" chính xác tới socket / game đang xem** cần mỗi game host ghi presence lên DB mỗi ~30 s: hạ tầng mới, ghi
  thường xuyên. v1 đề xuất chỉ dùng thứ DB biết (§2.2). Có cần bản chính xác không?

---

## 10. Các bước và cách kiểm

Số cấp: **V540–V549**, mốc EF **20261127120000 … 20261127129000** (bước 1000). Mỗi migration mới vào danh sách của `LiveMigrationTests`,
và bài trọn phải xanh. Mỗi đợt xong: ghi NHAT-KY, commit, báo lead gộp + deploy riêng.

**Đợt A — xem (V540):**

1. Hàm đọc V540 + quyền, mỗi khối một hàm.
   - verify: bài PG thật đọc ra từng khối cho một người dựng sẵn (ví, ghế mở, phiên, thư, kiểm toán); `backoffice_app` vẫn không đọc
     `password_hash`; vai chủ hàm kiểm hai chiều.
   - đột biến: bỏ một quyền ⇒ bài đọc đỏ; đổi chủ hàm thành vai có `password_hash` ⇒ bài quyền đỏ.
2. Lịch sử ván + lãi lỗ hôm nay dùng chung phép của `GameHistory`.
   - verify: bài so dòng hàm admin với `GameHistory.ReadPageAsync` cho cùng người, khớp từng dòng.
   - đột biến: lệch một điều kiện ⇒ đỏ.
3. Endpoint `GET /api/admin/players/{id}/…` + trang `PlayerDetail.tsx` (`pd-`).
   - verify: `Platform.Admin.Tests` qua host admin thật (`AdminOverDatabase`); e2e admin thật mở trang một người có đủ dữ liệu, đòi có mặt
     từng khối (đếm mục, có một mục biết trước).
   - đột biến: trả khối rỗng ⇒ e2e đỏ.

**Đợt B1 — tài khoản (V541, V542):**

4. Bảng `player_restriction` + vai `player_admin` + hàm khoá / mở / đăng xuất / đặt mật khẩu (+ đổi tên nếu Q3) + mã thu hồi 8.
   - verify: bài PG thật; khoá ⇒ đăng nhập bị từ chối; đua khoá vs đăng nhập cả hai thứ tự; mở khoá ⇒ phiên cũ không sống lại; mã 8 đọc
     đúng.
   - đột biến: bỏ thu hồi phiên ⇒ đỏ; bỏ `AND status = 2` ở mở khoá ⇒ đỏ; khoá ngoại bot bỏ ⇒ đỏ.
5. Phát sự kiện sau COMMIT + lượt quét bốn sổ socket (+ lô bắn Bắn Cá kiểm phiên, nếu lead chọn).
   - verify: socket sảnh, minigame, cc30, C5, Bắn Cá, Lô Đề đều bị đá ≤ 1 s khi có sự kiện; ≤ 30 s khi bỏ sự kiện (bus giả nuốt); Bắn Cá
     bắn sau khoá bị từ chối.
   - đột biến: bỏ lượt quét ⇒ bài "mất sự kiện" đỏ; bỏ kiểm phiên ở lô bắn ⇒ đỏ.
6. Worker mở khoá tới hạn.
   - verify: khoá 1 phút ⇒ tự mở; worker không chạy ⇒ vẫn khoá.
   - đột biến: mở vô điều kiện (khi còn khoá khác) ⇒ đỏ.
7. Endpoint ghi + nút trên trang + kiểm toán.
   - verify: bài HTTP 401/403/CSRF; e2e admin khoá một tài khoản thử, client thật bị đá, đăng nhập thấy chữ §8; quét log 4 host không có
     mật khẩu vừa đặt.
   - đột biến: đưa mật khẩu vào kiểm toán ⇒ bài quét đỏ.
   - **Đường tiền:** bài khoá giữa ván bàn bài + khi có phiên Bắn Cá + khi có cược Tài Xỉu ⇒ quyết toán đúng, đối soát sạch.

**Đợt B2 — cấm game (V542; đã làm, §4.6):**

8. Bộ đọc `PlayerRestrictions` (đọc lại mỗi 2 s, sự kiện, hỏng thì ĐÓNG) + `MayPlay` cho 7 cổng.
   - verify: mỗi cổng G1–G7 có ít nhất một bài đi thật đầu–cuối bị từ chối, ở cả MessagePack và JSON nếu đường có cả hai; người khác
     cùng bàn và bot không bị ảnh hưởng.
   - đột biến (từng cổng): bỏ kiểm ⇒ bài cổng đó đỏ; bộ đọc hỏng mà mở ⇒ bài "hỏng thì ĐÓNG" đỏ.
9. Mảnh SQL `MayPlay` ở giữ tiền + chia bài ví bàn (+ mở ván Cờ Úp, và chỗ tự vào ván khác nếu có).
   - verify: cấm giữa ván ⇒ ván đó quyết toán, ván kế không chia cho ghế, chip về ví, đối soát sạch.
   - đột biến: bỏ mảnh ⇒ đỏ.
10. Sự kiện `player.restricted` + đóng socket một-game.
    - verify: cấm Poker AOF khi đang ngồi ⇒ socket đóng, ghế ra, chip về ví.
    - đột biến: bỏ tiêu thụ sự kiện ⇒ đỏ (với bài chờ ngắn hơn 2 s).

**Đợt B3 — cấm chat (V543; đã làm, §5.3):**

11. Sáu chỗ chặn C1–C6 + khung trả lời.
    - verify: mỗi chỗ một bài đi thật; bot vẫn chat; tip vẫn chạy (nếu Q6d "không").
    - đột biến: bỏ từng chỗ ⇒ bài chỗ đó đỏ.

Chữ §8 gửi lead nguyên văn trước bước 7 (B1) và bước 8 (B2). Thuật ngữ mới (`PlayerRestriction`, `MayPlay`, `player_admin`,
`AdminEnded`…) vào bảng thuật ngữ `CLAUDE.md` cùng commit code.

---

## 11. Ngoài phạm vi / để sau

- **Tiền đang cược ở ván chưa kết, tách theo người:** ký quỹ là theo ván. Muốn có thì mỗi họ game phải có phép đọc vị thế mở.
- **Presence chính xác** (Q11).
- **Người chơi tự đổi mật khẩu trên web** (vá client, Q2).
- **Dọn `player_restriction`:** bảng nhỏ, chưa cần. Khi cần thì thêm vào `DataRetention` (vòng đời dữ liệu bước 9).
- **Nhảy từ trang game sang trang chi tiết** (Game bài, Slot, Bắn Cá…): sau đợt A, mỗi trang một dòng `openPlayer(id)`.
