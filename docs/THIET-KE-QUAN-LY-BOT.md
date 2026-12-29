# Thiết kế trang "Bot & bàn ảo" — quản lý bot cho mọi game
Ngày: 2026-11-18 · Trạng thái: 🟢 HIỆN HÀNH — làn `game/bot-admin` (`H:\game-bot-admin`); chủ dự án chọn Q1–Q4 theo đề xuất và duyệt viết mã (2026-11-18). **Đã làm xong B1–B6 + bước compose + e2e trang (chưa deploy)**; lead gộp và xin deploy. Công tắc top ảo là núm hành vi, áp ngay ở mốc hiệu lực mọi game (§3.3); chỉ mức tiền người dẫn và đường cân ngày theo bản đầu ngày.

Mục lục: §1 Mục tiêu · §2 Hiện trạng đã kiểm · §3 Ba lớp núm · §4 Dữ liệu · §5 Host đọc và áp · §6 Lõi thuần dùng chung ·
§7 Chat mọi game · §8 Bot ví · §9 API · §10 Trang · §11 Danh sách game và núm · §12 Kiểm thử + đột biến · §13 Thứ tự làm, thời gian ·
§14 Câu cần chủ chọn · §15 Bản mẫu trang · §16 Thêm một game mới

Chính sách: bot, bàn ảo, top ảo, can thiệp là tính năng hợp lệ — `TINH-NANG-CHO-PHEP.md`. Trang này **chỉ đổi cài đặt**; không mở đường
tiền mới nào trừ khi chủ duyệt riêng (§14 Q3).

---

## 1. Mục tiêu

Lời chủ (17/11): một trang quản lý bot cho **mọi game** — tăng giảm số bot từng game "khoảng bao nhiêu", "khung giờ nào nhiều nào ít",
xem kho bot còn bao nhiêu; chat bot ít icon, nói liên tục dù không ai xem, mọi người thấy như nhau, người vào sau thấy chat cũ. Chủ chọn
**làm trọn một lần** (một lần deploy).

Ràng buộc nền:
1. Đổi số bot **không cần deploy**, có hiệu lực trên mọi host **cùng một lúc**.
2. Đổi số bot một game **không xáo tên** game khác.
3. **Không** đụng đường giờ chung `BotAudience.OfDay` — nhịp bot slot, Trên Dưới, Poker AOF, bể bot game bài vẫn đi theo nó.
4. Đọc cài đặt lỗi: bot hiển thị giữ bản hợp lệ cuối, **không** dừng game, **không** làm host không khởi động được. Bot ví giữ cách hiện
   nay (đọc lỗi ⇒ đóng).

## 2. Hiện trạng đã kiểm (17/11, xác minh lại khảo sát của lead)

### 2.1 Chỗ khảo sát đúng
- Mọi `*BotOptions` / `CrowdUses` là singleton đọc **một lần** lúc host khởi động; GameHost không có `IOptionsMonitor`
  (vd `SicboBotHosting.cs:18-20`, 17 chỗ `TryAddSingleton(CrowdUses.From(...))`).
- Tỉ lệ cược, nhịp chat, số người đua, mức người dẫn, đỉnh khán giả `BotAudience.Peak` đều là **hằng số trong mã**.
- `CrowdNames` (`GameHost/Games/Bots/CrowdNames.cs`) là hàm thuần; độ đầy khách lấy **tĩnh** từ `BotAudience.Fullness`
  (`CrowdNames.cs:221`) — mọi game cùng một đường ngày.
- Σ phần tên của ghế + khách = **0,4710** (bài `CrowdComposeTests.cs:36` cho tới 0,5); `Placeable` = 0,97761 (560 người đua). Bảng
  từng game ở phụ lục A.
- Hai màu gamehost: bình thường một màu (`THIET-KE-P4.md:846`), mỗi màu **một** container.

### 2.2 Chỗ khảo sát sai hoặc thiếu (đã sửa)
| Khảo sát nói | Thật ra | Nguồn |
|---|---|---|
| Phần góp hũ của bot slot nhân theo `OfDay` | Phần góp **mỗi lượt cố định**; chỉ **xác suất quay** nhân `OfDay` ⇒ tăng hũ 3 %/ngày vẫn đúng, chỉ dàn theo giờ | `SlotBotPlan.cs:33-44`, `SlotBotDriver.cs:177-187` |
| Khách Bắn Cá là bot ví | Là **tên đám đông** (kind 3), chỉ hiện ở bàn có người thật | `BanCaGuests.cs:13, 28-36, 84-85` |
| Tài Xỉu cần tên trống ≥ 1,3 × người cược | 1,3 là **hệ số rút**: `presence = min(1, 1,3 × người cược ÷ tên trống)`; thiếu tên thì hiện ít hơn, không lỗi | `TaiXiuCrowdDirector.cs:63, 187`; `CrowdSplit.cs:201-216` |
| Mọi top ảo 20 người đua | Xóc Đĩa 14: **120** (20 × 4 phòng + dư); 9, 12, 400 **không** có top | `XocDiaTuLinhVirtualTop.cs:34, 40` |
| Bầu Cua người dẫn 15–40 tr | Chỉ 16; **323** là 200–800 tr | `BauCuaLiveVirtualTop.cs:34, 37` |
| 305 khách quen nằm ngoài `Crowd__Uses` | Có trong `Crowd__Uses__305__Seats` (150 / 20 phút) | `compose.yml:273-274` |
| Đổi màu chỉ vài giây | Có slot bàn bài ⇒ **hai màu cùng phục vụ socket và cùng chạy mọi chatter tới ~10 phút** | `gamehost.sh:160-172, 414-417`; `Caddyfile:135-158` |
| `CardBotSettings.cs` ở GameHost | Ở `Platform.Infrastructure/Tables/` | |
| `BotReportQuery.cs:121-127` đếm bot ví | Đó là truy vấn tên đám đông (kind 3); bot ví ở `:77-93` | |
| Bầu Cua 12/16 icon 25/50/30 | **20/40/30**; Aviator, Kỳ Lân, Xì Dách không có núm icon | `BauCuaBotChatter.cs:57-59` |
| Chưa có truy vấn bot ví "rảnh" | Đúng — chưa có; cần viết (§8) | |

Thêm: số khách đứng ở bàn cc30 (404/407/415/420/427) = đúng `InUse`; `Audience ÷ 1000` chỉ nhân **tiền và chip bay** của đám đông, không
nhân số người (`SicboVirtualTable.cs:147`). Tỉ lệ cược 90–92 ở bàn cc30 và Xóc Đĩa 9/14 chỉ áp cho **7 khách ngồi ghế**.

## 3. Ba lớp núm

Chia núm theo **cái giá khi đổi** — đây là lõi của thiết kế.

### 3.1 Sức chứa (hiếm khi đổi — đổi thì dời tên)
`Crowd:Reserve` và từng chỗ của game: ghế `{Size, StayMinutes}`, khách `{Size, StayMinutes}`, người đua `Racers`. Đổi chỗ của game g ⇒
tên của g và **mọi game gid lớn hơn** đổi một phần (≈ phần đã đổi); đổi người đua hay `Reserve` ⇒ mọi game.
- **Áp dần theo ca của từng tên**: mỗi tên dùng bản cài đặt có hiệu lực **lúc ca 20 phút của nó bắt đầu** ⇒ trong một ca tên không bao giờ
  đổi chỗ (giữ nguyên bất biến `CrowdNames.cs:41-42`); sau 20 phút mọi tên đã sang bản mới. Một tên lúc nào cũng chỉ được xét theo
  **một** bản ⇒ vẫn chỉ ở một chỗ.
- **Người đua và top ảo áp từ ngày nghiệp vụ sau** (bộ nhớ ngày `_today` dựng một lần mỗi ngày mỗi host — §4.10 của đề bài).
- Trang **xem trước** trước khi lưu: "tên khách ở Bầu Cua 16, Rồng Hổ 507, Aviator 506… sẽ đổi ~3–4 %, một lần, trong 20 phút".
- Luật kiểm (cả đường ghi lẫn host): như `CrowdUses.From` — Size ≤ Reserve, Stay 1–20, chỉ game có chỗ khách mới có khách, Σ phần ≤
  `Placeable` — **cộng** giữ luật 0,5 của `CrowdComposeTests` (để nửa tên cho Tài Xỉu).

### 3.2 Số bot theo giờ (đổi thoải mái — không dời tên giữa game)
Mỗi game có **đường đông riêng**: 24 giá trị phần nghìn (‰) theo giờ địa phương, nội suy trong giờ như `OfDay`. Số khách hiện lúc t =
`Size khách × ‰(t) ÷ 1000`; chỉ đổi **bao nhiêu tên trong phần của game được hiện** (`reach = threshold × ‰`) ⇒ không tên nào nhảy sang
game khác; tên bị ẩn tính là **trống** cho Tài Xỉu.
- Bản gieo: mọi game ‰ = đường hiện nay ×1000 (0,62 → 620 …) ⇒ **đúng từng tên** như trước deploy (phép chia IEEE làm tròn đúng:
  `620 / 1000.0` = hằng `0.62`).
- Trên trang: chủ đặt **thấp nhất – cao nhất** (số người) + **hình đường** (mẫu sẵn: "Tối đông" = hiện nay, "Đều cả ngày", "Trưa + tối",
  "Đêm khuya", hoặc kéo từng cột giờ). Cao nhất > sức chứa ⇒ trang đề nghị tăng sức chứa (lớp 3.1, có xem trước).
- **Khán giả ảo** (số cộng vào số người ở 14 và bàn cc30): `đỉnh × ‰(t) ÷ 1000 × nhiễu` — đỉnh thành núm của game (gieo = hằng số hiện nay
  1.000 / 100). Tiền đám đông bàn cc30 chia cho đúng **đỉnh đã đặt** thay vì hằng 1.000 ⇒ như cũ ở bản gieo.
- Bắn Cá (400), Xì Hoàng Gia (422): không có chỗ khách; số khách mỗi bàn đang theo `OfDay` ⇒ đổi sang đường ‰ riêng của game, giữ nguyên
  công thức (`BanCaGuests.cs:84-85`, `XiDachGuestPlanner.cs:40`). `MostPerDesk` của Bắn Cá chuyển từ `banca_bot_settings` vào bản cài đặt
  (một nguồn).
- Ngày của top ảo (`DayShare`) cân theo đường ‰ của bản **có hiệu lực lúc đầu ngày** ⇒ không nhảy giữa ngày.

### 3.3 Hành vi (đổi thoải mái)
- **Hiện bot** (bật/tắt sống từng game): tắt ⇒ ghế + khách hiện 0, khán giả 0, chat im, top ẩn; tên trả về trống. Công tắc compose
  `<Game>__Bots__Enabled` vẫn là **công tắc chủ** (lắp bàn ảo vào host) — giữ nguyên, hiếm khi đổi.
- **Khách cược %** (BetChance), **chat** (bật, câu/giờ, % icon, nói khi không ai xem, số dòng cũ cho người mới, tip ảo cho Live/C5),
  **top ảo** (bật, mức người dẫn thấp nhất – cao nhất).
- Áp ngay ở mốc hiệu lực (§5).

## 4. Dữ liệu (migration V440–V444, dấu EF từ `20261118100000`)

### 4.1 Bản cài đặt có phiên bản — chỉ chèn, không sửa
```
game.bot_settings_version            -- V440
  version       bigint PRIMARY KEY CHECK (version >= 1)
  base_version  bigint UNIQUE REFERENCES game.bot_settings_version   -- mỗi bản có tối đa MỘT bản kế ⇒ chuỗi thẳng,
                                                                      -- hai người lưu cùng lúc ⇒ một người bị từ chối
  effective_at  timestamptz NOT NULL
  reserve       integer NOT NULL CHECK (reserve >= 1)
  created_at    timestamptz NOT NULL DEFAULT now()
  created_by    bigint NULL REFERENCES backoffice.admin_user          -- NULL chỉ ở bản gieo
  note          text NULL CHECK (char_length(note) <= 200)
  -- trigger BEFORE INSERT chỉ khẳng định (CLAUDE.md §3.3): version = base_version + 1; bản ≥ 2: effective_at ≥ now() + 60 s

game.bot_game_settings               -- một dòng mỗi game mỗi bản (~36 dòng/bản)
  version, game_id smallint, PRIMARY KEY (version, game_id)
  visible            boolean  NOT NULL
  seats_size         integer  NOT NULL CHECK (>= 0)     seats_stay   numeric(3,1) CHECK (1..20)
  guests_size        integer  NOT NULL CHECK (>= 0)     guests_stay  numeric(3,1) CHECK (1..20)
  day_permille       smallint[] NOT NULL CHECK (array_length = 24, mọi phần tử 0..1000)
  racers             integer  NOT NULL CHECK (>= 0)
  per_desk_most      smallint NULL CHECK (0..3)          -- chỉ 400 (khách mỗi bàn)
  bet_percent        smallint NULL CHECK (0..100)
  audience_peak      integer  NULL CHECK (>= 0)
  chat_on            boolean  NULL   chat_per_hour  integer NULL CHECK (0..3600)
  icon_permille      smallint NULL CHECK (0..1000)       -- câu icon: gọi cửa = vu vơ = p, phản ứng = 2p
  talk_unwatched     boolean  NULL   history_lines  smallint NULL CHECK (0..50)
  tip_every_seconds  smallint NULL CHECK (5..600)   tips_per_minute smallint NULL CHECK (1..120)   -- chỉ Live/C5
  top_on             boolean  NULL   leader_least bigint NULL   leader_most bigint NULL CHECK (least <= most)

game.bot_settings_cancel             -- huỷ bản đang chờ; chỉ chèn
  version PRIMARY KEY REFERENCES game.bot_settings_version, cancelled_at, cancelled_by
  -- trigger khẳng định: now() <= effective_at - 60 s và bản là bản mới nhất

game.bot_settings_host               -- nhịp báo của từng host (thấy bằng mắt mọi host đã nhận chưa)
  host text PRIMARY KEY, colour text, applied_version bigint, newest_seen bigint, refused text NULL, seen_at timestamptz
```
NULL = game không có núm đó (vd tip chỉ ở Live/C5). Luật "núm nào hợp game nào" nằm trong `BotSettingsRules` (§6), kiểm ở đường ghi và ở host.

### 4.2 Gieo (V441)
Bản 1 = **compose hiện nay + hằng số trong mã**, viết thành giá trị cụ thể trong migration — sau khi gộp `game/live-polish-3` (C5 khách
200, icon 2/4/2). Trong cùng lần deploy: xoá các dòng compose `Crowd__Reserve`, `Crowd__Uses__*`, `*__ChatEnabled`, `*__ChatPerMinute`,
`*__VirtualTopEnabled`, `*__TipEverySeconds`, `*__TipsPerMinute`, `BanCa__Bots__MostPerDesk` (một nguồn sự thật). **Còn ở compose**:
`<Game>__Bots__Enabled` (công tắc chủ), `Bots__ActiveGames`, `TaiXiu__Bots__*`, `Chan__Bots__Enabled`, cấu hình nguồn Live.
Trước khi xoá compose, một bài so bản gieo với `CrowdUses.From(compose)` + hằng số (ghi kết quả vào `NHAT-KY.md`); sau đó bài
`CrowdComposeTests` đổi sang đọc **bản cài đặt trong DB** (cùng các luật: Σ ≤ 0,5, top bật ⇒ có người đua…).

### 4.3 Quyền
- `backoffice_app`: SELECT bốn bảng; INSERT `bot_settings_version`, `bot_game_settings`, `bot_settings_cancel` — **không** UPDATE/DELETE
  (chỉ chèn ⇒ lịch sử là nhật ký). Mỗi lần lưu: chèn bản + chèn `audit.event` (`bots.settings.publish`) **trong cùng giao dịch**.
- `platform_app` (GameHost): SELECT ba bảng cài đặt; INSERT/UPDATE `bot_settings_host` (chỉ nhịp báo).
- Hàm đọc số liệu trang (kho bot ví, ai đang ngồi…) thuộc `admin_board_reader` như các trang khác.

### 4.4 Nhật ký "ai đổi gì, từ giá trị nào sang giá trị nào"
Bản là ảnh chụp trọn ⇒ nhật ký = so hai bản liền nhau (theo núm) + `created_by` + `note`. Bot ví (bảng riêng) lấy từ `audit.event`
(`card.bots.set`, `pokeraof.bots.set`, `coup.bots.set`, `slot.bots.set`, `trenduoi.bots.set`, `banca.*`).

## 5. Host đọc và áp

- `BotSettingsCache` (singleton + `BackgroundService`, mẫu `GameSwitchCache.cs`): **mỗi 10 s** đọc các bản có hiệu lực trong 26 giờ qua
  + bản trước đó + mọi bản chờ, trừ bản bị huỷ; ghi nhịp báo `bot_settings_host`.
- **Mốc hiệu lực = lúc lưu + 90 s** (≥ 9 lần đọc) ⇒ mọi host (cả hai màu) đổi **cùng một khoảnh khắc**. Trang hiện đếm ngược và "2/2 host
  đã nhận bản 18"; host trễ hiện đỏ.
- Mỗi lần dùng: `Settings.At(now)` cho lớp 3.2–3.3; `CrowdNames` dùng thêm bản lúc **đầu ca của từng tên** (3.1) và bản lúc **đầu ngày
  nghiệp vụ** (người đua, top).
- **Lỗi**: đọc lỗi ⇒ giữ những gì đã biết (bản chờ đã đọc vẫn áp đúng giờ). Bản không qua `BotSettingsRules` ⇒ bỏ qua, ghi lý do vào nhịp
  báo, giữ bản trước — mọi host chạy cùng mã nên cùng bỏ qua một bản. Host mới khởi động chưa đọc được ⇒ bàn ảo **chưa hiện ai**, chat im,
  đám đông Tài Xỉu chưa rút tên mới (an toàn: đám đông là tuỳ chọn) — thử lại mỗi 10 s; **không** chặn khởi động, **không** dừng game.
- Bot ví (`card_bot_settings`…) giữ nguyên cách đọc hiện nay (2–30 s, lỗi ⇒ đóng).

## 6. Lõi thuần dùng chung

Admin không tham chiếu GameHost (`Platform.Admin.csproj:10-18`) nhưng **đường ghi phải chạy đúng luật kiểm của host** và trang phải đếm
"đang hiện / trống" **đúng như host** ⇒ chuyển phần thuần sang `Platform.Infrastructure/Games/Crowd/` (public; `CrowdIdentity` đã ở đó):
- `CrowdNames`, `CrowdUses` (+ `CrowdPlace`, `CrowdUse`, `CrowdUseKind`), phần thuần của `BotAudience`, `CrowdSplit.IsBigName` /
  `BigNamesPerMille`, `BotPresence.Mix`, phần thuần của `CardBotPresence` (để tính nhu cầu bot ví, §8).
- Mới: `BotSettings` (một bản), `BotSettingsHistory` (chuỗi bản — `At`, `AtStintStartOf(id)`, `AtDayStartOf`), `BotSettingsRules.Check`.
- `CrowdNames` nhận `BotSettingsHistory` thay `CrowdUses` + đường tĩnh: 51 chỗ gọi trong 37 tệp GameHost, 17 tệp test — đổi cơ học.
- Chọn cách này thay vì "GameHost ghi ảnh chụp định kỳ": không thêm ghi DB, trang tính được **mọi thời điểm** (đường 24 giờ đúng từng tên),
  và xem trước được tác động trước khi lưu.

## 7. Chat mọi game

### 7.1 Hiện nay
| Game | Không ai xem | Người mới nhận dòng cũ | Lưu |
|---|---|---|---|
| Sicbo, Baccarat, Roulette, Keno 407/420/427/415 | im (`SicboBotChatter.cs:100,139,188`) | 40 dòng (`SicboRoom.cs:38`) | RAM host |
| Xèng 404 | im (`XengBotChatter.cs:95,134,183`) | 40 dòng | RAM host |
| Xóc Đĩa 9, 14 | im (`XocDiaBotChatter.cs:211-216`) | **không** | bot: RAM; người: `game.xocdia_chat` |
| Bầu Cua 12, 16 | im (`BauCuaBotChatter.cs:233-238`), 15 câu/**giờ** | **không** (`BauCuaClassicNarrator.cs:209-214`) | không giữ |
| Rồng Hổ 507 · Aviator 506 · Kỳ Lân 508 | im | 25 · 50 · 30 dòng | RAM host |
| Xì Hoàng Gia 422 | chỉ bàn có người (khách chỉ ngồi bàn có người) | 40 dòng/bàn | RAM host |
| Sun Rồng 501 · Lô Đề 302/303 | **nói liên tục** | 50 · 30 dòng | RAM host |
| 9 game Live | `live-polish-3` sửa thành nói liên tục, 50 dòng | 50 | bot: RAM; người: `game.live_chat` 7 ngày |
| Tài Xỉu 100 | nói liên tục (host giữ lease) | 15 dòng | `game.chat_message` (không xoá) |

### 7.2 Thay đổi
- Bỏ cổng "không ai xem" ở 14 chatter (núm `talk_unwatched`, mặc định bật). Chatter chạy theo nhịp người kể vốn chạy mọi lúc — chi phí
  là vài dòng vào hàng đợi RAM khi không có socket. 🔴 Game mới để `talk_unwatched` bật: Keno 2415 và Number Game 609 từng gieo tắt nên chủ dự
  án mở ra thấy phòng chat trống (29/12); V1128 bật lại.
- Người mới nhận **N dòng gần nhất** (núm `history_lines`, mặc định theo bộ đệm hiện có). Xóc Đĩa 9/14 và Bầu Cua 12/16 chưa có lịch sử:
  đọc mã client — có lệnh lịch sử thì trả theo lệnh, không thì **kể lại N dòng như khung chat thường** ngay sau khi vào bàn (bài e2e cả
  MessagePack và JSON, CLAUDE.md §4).
- Núm % icon: từ một số `p` ⇒ câu gọi cửa và câu vu vơ có icon với tỉ lệ p, câu phản ứng 2p (khớp 2/4/2 của `live-polish-3`).
- Bầu Cua 12/16: núm câu/giờ (15 hiện nay) để chủ tăng.
- Xì Hoàng Gia 422: giữ "bàn có người" — bàn không người không có khách nào để nói.
- Mười game bài đời B (V1132, 29/12): người nói là bot đang ngồi bàn, chỉ ở bàn có người; câu/giờ là của **một bàn**. Không có núm icon, dòng cũ hay
  "nói khi không ai xem" (`THIET-KE-BOT-GAME-BAI.md` §13).
- **Giữ chat qua deploy** — chủ chọn (§14 Q1). Đề xuất: bảng `game.bot_chat_tail (game_id, room, lines jsonb, written_at)`, **một dòng
  mỗi phòng**, host ghi đè 30 s/lần khi có dòng mới; host mới khởi động nạp lại. ~40 phòng ⇒ ~115 nghìn lần ghi đè/ngày, số dòng bảng
  không tăng.
- **Live (`LivestreamChat`, chủ: Lõi Live — điểm họ nêu 18/11):** `_told` khoá theo gid (không theo phòng C5), mỗi host giữ 50 dòng bot + tip ảo; `RecentAsync` = dòng người trong DB (`LivestreamChatStore.ReadRecentAsync`) + `_told`, trộn, cắt 50. Chốt: chụp **đúng `_told`** (không chép dòng người — chúng đã ở `game.live_chat`) thành một dòng `bot_chat_tail` mỗi gid; host khởi động **nạp lại vào `_told`** trước khi chatter nói câu đầu ⇒ `RecentAsync` giữ nguyên, không đường trộn mới, không trùng. Các game ngoài Live cũng nạp vào đúng bộ đệm phòng của chúng.
- **Chi tiết `LivestreamChat` (Lõi Live xác nhận từ mã 18/11, `15738f63`):** `_told` = `Dictionary<gid, Queue<LivestreamChatLine>>` (`LivestreamChat.cs:122`, giữ 50 ở `Keep` `:251-260`, dưới `_gate`). Dòng bot/tip có `Id = null` (`:229`, `:243`); `Id` là con trỏ DB của luồng đọc dòng người (`:379`) ⇒ **không** dùng `Id` làm mã gộp — thêm trường riêng `Origin` (host + số thứ tự đơn điệu, gán trong `Keep` dưới `_gate`). Nạp lại **không** qua `Tell`/`TellTip` (chúng đóng `At = now`, mất thứ tự) — thêm điểm cắm nhận danh sách giữ `At` gốc, đẩy vào `_told` dưới `_gate`, gọi lúc khởi động trước câu đầu của chatter và trước khi người nghe gắn. **Bỏ dòng cũ hơn 1 giờ khi nạp lại** (`RecentAsync` không lọc dòng cũ của `_told`; deploy cách quãng dài thì không hồi sinh chat cũ). Cùng quy tắc cho bộ đệm phòng của các game ngoài Live.
- **Hai màu cùng ghi (≤ 10 phút lúc đổi màu):** GỘP — ghi trong giao dịch, khoá dòng (`SELECT … FOR UPDATE`), trộn dòng của mình với dòng đang có theo (giờ, mã dòng), bỏ trùng, giữ N mới nhất. Mã dòng = (host, số thứ tự trong host), gắn lúc dòng sinh ra. Không host nào làm mất dòng của host kia.
- Lúc đổi màu (tới ~10 phút) hai màu nói **khác nhau** cho người của mình; muốn giống hệt phải để một host nói và chia dòng qua DB (= cách
  "ghi từng dòng", đắt) — đề xuất chấp nhận khoảng này.

## 8. Bot ví (kind 2, tiền thật trong sổ)

- **Không** chuyển vào bản cài đặt: các bảng `card_bot_settings`, `poker_bot_settings`, `coup_bot_settings`, `chan_settings.bots`,
  `slot_bots`, `trenduoi_bots`, `slot_virtual_board`, `banca_virtual_board` giữ nguyên, đọc sống như nay. Trang mới **hiện tất cả** và cho
  sửa nhanh núm chính (bật, `list_peak`, `bots_per_table`, `waiting_per_group`) **qua đúng endpoint hiện có** (cùng nhật ký, cùng cổng lab);
  núm chi tiết (sức chơi, mức cược, gỡ lỗ, nhả…) vẫn ở trang riêng, có nút dẫn sang.
- **Kho** (hàm đọc mới, `admin_board_reader`): tổng kind 2 · có đăng nhập sống (`LoginStateSql.IsLive`) · đang bận theo game (ghế bài
  `card_seat`, `poker_seat`, ghế Chắn, Cờ Úp, phiên Trên Dưới mở, bot slot quay trong 5 phút) · **rảnh** = sống − bận · theo dải số dư · Σ xu ·
  lần nạp bot slot gần nhất.
- **Chặn vượt kho**: nhu cầu lúc cao điểm = Σ bể game bài `min(AtPeak, MostInPool)` (công thức `CardBotPresence`, chuyển sang lõi thuần)
  + Poker AOF `waiting_per_group × số nhóm` + dự phòng cho bot ngồi cạnh người. Lưu một núm làm nhu cầu > kho − max(10, 10 %) ⇒ **từ chối**
  kèm con số (kiểm cả trong `CardBotAdmin.SetAsync` và lưu Poker AOF — trang cũ cũng được che).
- Tạo thêm bot ví (cấp xu = đường tiền) hay tên đám đông từ trang: §14 Q3. Đề xuất: **không** — trang hiện đúng lệnh worker
  (`create-bots`, `create-crowd`) để lead chạy, và nhắc phải tăng `Reserve` cùng lúc khi thêm tên.
- Đám đông quỹ Tài Xỉu 100 (`game.crowd_settings`, quỹ tiền thật): hiện số dư quỹ + cài đặt; cho chỉnh hay không: §14 Q4.

## 9. API (Platform.Admin; ghi = superadmin + CSRF + `audit.event` cùng giao dịch)

| Lệnh | Việc |
|---|---|
| `GET /api/admin/bots/overview` | Mọi game: loại bot, đang hiện bây giờ, đường 24 giờ hôm nay (đặt + đo đúng từng tên mỗi 15 phút), bật/tắt, chat, top; nhịp báo host; cảnh báo |
| `GET /api/admin/bots/inventory` | Tên đám đông: tổng · đang hiện theo game · giữ mà không hiện · đua top hôm nay · đại gia · trống; bot ví (§8); quỹ Tài Xỉu |
| `GET /api/admin/bots/settings` | Bản đang áp, bản chờ (đếm ngược), núm từng game, giới hạn (Σ phần, phần còn trống) |
| `POST /api/admin/bots/settings/preview` | `{baseVersion, changes[]}` ⇒ kết quả kiểm + tác động (tên game nào đổi bao nhiêu %, số bot mới theo giờ, cảnh báo) — không lưu |
| `POST /api/admin/bots/settings` | Lưu bản mới (`baseVersion` khớp, không thì 409 "có người vừa đổi"); trả `version`, `effectiveAt` |
| `POST /api/admin/bots/settings/{version}/cancel` | Huỷ bản chờ (≥ 60 s trước giờ hiệu lực) |
| `GET /api/admin/bots/log` | Nhật ký: các bản + chênh lệch từng núm + sự kiện bot ví từ `audit.event` |
| bot ví | dùng lại `POST /api/admin/card-bots/{id}`, `/slots/{id}/bots`, `/tren-duoi/bots`, `/games/{id}/poker-bots`, `/coup-bots`, `/chan-settings`, `/ban-ca/virtual`, `/slots/{id}/virtual` |

## 10. Trang "Bot & bàn ảo"

Mục nav có sẵn (`App.tsx:324`, chỗ trống `:597`, `Placeholder` `:679-698`). Kiểu Sun Rồng bản 2 (`SunRong.tsx` + `sunrong.css`): nền
hệ thống sáng/tối, CSS + SVG, CSP an toàn (CSSOM), số có dấu chấm nghìn, tắt chuyển động khi máy xin, 390 px. Tiền tố CSS `bm-`.
Bốn thẻ:
1. **Tổng quan** — 4 ô số (bot đang hiện, tên đám đông trống, bot ví rảnh, game có bot); đường chồng 24 giờ của hôm nay (vạch "bây giờ");
   bảng mọi game: tên, các loại bot (chip màu), số đang hiện (số chạy), đường nhỏ 24 giờ, mức đặt (thấp–cao), công tắc hiện bot / chat /
   top, chấm công tắc game. Dải trên cùng: "Bản 18 · áp từ 14:02 · 2/2 host đã nhận" hoặc "Bản 19 chờ — còn 01:12 · Huỷ".
2. **Kho bot** — vòng tên đám đông (theo game, giữ không hiện, đua top, đại gia, trống) + thanh theo game; bot ví: rảnh / bận theo game,
   dải số dư, Σ xu; quỹ Tài Xỉu; cảnh báo sắp cạn (tên trống lúc cao điểm < 1,3 × người cược Tài Xỉu lúc cao điểm; bot ví rảnh < nhu cầu).
3. **Điều chỉnh** — trái: danh sách game (lọc). Phải: *Số bot* (thấp nhất, cao nhất, mẫu hình, 24 cột kéo được, đường "bây giờ"), *Sức chứa*
   (ghế, khách, người đua — khoá, mở bằng nút "Đổi sức chứa" kèm cảnh báo dời tên), *Khách cược %*, *Khán giả ảo*, *Chat* (bật, câu/giờ,
   % icon, nói khi không ai xem, dòng cũ, tip ảo), *Top ảo* (bật, người dẫn thấp–cao), *Bot ví* (game có bot ví). Thanh lưu dưới: "Xem trước"
   ⇒ chênh lệch + tác động ⇒ "Áp dụng sau 90 s" + ô ghi chú.
4. **Nhật ký** — dòng thời gian các bản: ai, lúc nào, núm nào từ → tới; lọc theo game.

Bản mẫu (HTML tĩnh, số liệu giả): §15.

## 11. Danh sách game và núm

Ký hiệu: G ghế, K khách đứng, Q khách quen, N người đua, A khán giả ảo, C chat, T tip ảo, ★ top ảo, % khách cược. "→ sống" = chuyển sang
bản cài đặt; "giữ" = bảng hiện có.

| gid | Game | Bot hiển thị (kind 3) → sống | Bot ví / khác (giữ) |
|---|---|---|---|
| 9 | Xóc Đĩa thường | G 120/5 · K 63/4 · % 92 (ghế) · C 20/phút — từ V802 (18/12): G 0 · K 0, repo này không chạy gid 9 | |
| 12 · 16 | Bầu Cua thường · Lộc Thú | G 14/14 · K 90/6,4 · % 57 · C 15/giờ · ★ (16: 20, 15–40 tr) | |
| 14 | Xóc Đĩa Tứ Linh | G 74/5 · K 91/4 · A 1.000 · % 92 · C · ★ 120 (200–500 tr; Hoàng Kim Long 3–8 tỷ) — từ V802 (18/12): G 0 · K 0, repo này không chạy gid 14 | |
| 100 | Tài Xỉu | — (dùng tên trống) | đám đông quỹ `crowd_settings` (§14 Q4) |
| 302 · 303 | Lô Đề · Lô Đề Nhanh | K 40/15 · 60/15 (người trong phòng chat) · C 10/phút · ★ 20 (300 tr–1 tỷ) | |
| 305 | Tài Xỉu Live | Q 150/20 · K 500/15 · % 90 · C + T · ★ 20 (200–800 tr) | |
| 306 | Xóc Đĩa Live | K 700/20 · % 90 · C + T · ★ | |
| 320 321 322 323 324 327 329 | 7 bàn C5 | K 200/15 (sau `live-polish-3`) · % 90 · C + T · ★ (200–800 tr) | |
| 400 | Bắn Cá | G 24/14 · khách mỗi bàn ≤ 3 theo giờ | lịch sử hũ ảo `banca_virtual_board` |
| 404 407 415 420 427 | Xèng · Sicbo · Keno · Kim Tài · Roulette | G 13/5,5 · K 90/5 · A 1.000 · % 90–92 (ghế) · C · ★ (300 tr–1 tỷ) | |
| 422 | Xì Hoàng Gia | G 12/10 · khách mỗi bàn 1–3 theo giờ · % 85 · C (bàn có người) · ★ | |
| 501 · 506 · 508 | Sun Rồng · Aviator · Kỳ Lân | Q 12/15 · 14/14 · 12/15 · K 70/6 · 90/6,4 · 70/6 · % 55/60/55 · C · ★ (20–80 tr) | |
| 507 | Rồng Hổ | G 11/14 · K 90/6,4 · % 57 · C · ★ (15–40 tr) | |
| 2100 | Tài Xỉu MD5 (đời B; V771, Phiếu B M2 17/12; V773, Phiếu B M4 18/12) | K 2.000/20 (V771: 150/15) · N 20 · % 90 · C 900/giờ · ★ (200–800 tr; trên Api, từ ngày sau V773) (khách chỉ hiển thị, không tiền; `HOP-DONG-TAI-XIU-MD5.md` §8, §13) | |
| 2009 | Xóc Đĩa đời B (bốn phòng nhà cái; V802, phiếu 18/12 bước D) | Q 32/10 (8 mỗi phòng) · K 575/15 · A 100 · % 92 · C 600/giờ, 20 ‰ biểu cảm · không tip, không ★ (chỉ hiển thị, 0 dòng DB; `cong/go88/HOP-DONG-XOC-DIA.md` §4.2) | |
| 2012 | Bầu Cua đời B (V981, chủ yêu cầu 26/12) | Q 14/14 · K 120/10 · A 100 · N 20 · % 57 · C 300/giờ, 20 ‰ biểu cảm, giữ 30 câu, nói cả khi vắng · ★ (15–40 tr) (chỉ hiển thị, 0 dòng DB; `cong/go88/HOP-DONG-BAU-CUA.md` §4). Cùng bản: 12, 16, 422, 427 về G 0 · K 0, repo này không chạy | |
| 2506 | Aviator đời B (V990, chủ 26/12) | Q 40/15 · K 160/10 · A 100 · % 60 · C 900/giờ · ★ (20–80 tr) (chỉ hiển thị, 0 dòng DB, góp hũ; `cong/go88/HOP-DONG-AVIATOR.md` §5.8). Cùng bản đó, 303 · 506 · 507 · 508 về G/Q 0 · K 0: repo này không chạy | |
| 1 2 4 5 6 7 8 | Game bài | | `card_bot_settings` (`list_peak`, `bots_per_table`…) |
| 6 603 604 2001 2002 2004 2005 2007 2008 3001 | Mười game bài đời B (V995; V1132, chủ 29/12) | N 20 (chỉ bảng xếp hạng) · C 90 câu/giờ của **một bàn có người** (`THIET-KE-BOT-GAME-BAI.md` §13) | ghế thật, có ví: `card_bot_settings` |
| 426 · 402 · 408 | Poker AOF · Cờ Úp · Chắn | | `poker_bot_settings` · `coup_bot_settings` · `chan_settings.bots` |
| 199 202 219 204 205 217 218 | Slot | | bot quay hũ `slot_bots` · bảng ảo `slot_virtual_board` |
| 206 | Trên Dưới | | bot giữ hũ `trenduoi_bots` |
| 13 · 418 · 421 | Blackjack · Ông Đồ · Na Tra | không có bot | |

Sicbo 407 có công tắc chủ `${SICBO_BOTS_ENABLED:-false}` (prod `.env` = true) — trang hiện đúng trạng thái công tắc chủ của từng game.

## 12. Kiểm thử + đột biến (PostgreSQL thật, pg-test 55433)

| Chốt kiểm | Bài | Đột biến phải làm ĐỎ |
|---|---|---|
| Một tên chỉ ở một chỗ qua mọi lần đổi bản | thuần: 25.000 tên, chuỗi bản đổi Size/‰/người đua, quét mỗi 30 s trong 2 ngày | xét tên theo bản `now` thay vì bản đầu ca |
| Trong một ca tên không đổi chỗ | như trên | như trên |
| Đổi ‰ không dời tên giữa game | so `HeldBy`/ngưỡng trước–sau | để ‰ nhân vào ngưỡng thay vì `reach` |
| Bản gieo = trước deploy, từng tên | so `InUse`/`Free` cũ (compose) với mới (DB) ở 200 thời điểm | sửa một số trong V441 |
| Luật kiểm ở đường ghi và host | `BotSettingsRules` + lưu thật qua API | bỏ luật Σ ≤ Placeable / Σ ≤ 0,5 |
| Chỉ chèn, lưu đồng thời | hai lần lưu cùng `baseVersion` ⇒ một 409; `UPDATE` bị từ chối | bỏ `UNIQUE(base_version)`; cấp UPDATE |
| Mốc hiệu lực ≥ 60 s | chèn bản `effective_at = now()` ⇒ lỗi | bỏ trigger |
| Nhật ký cùng giao dịch | lỗi giữa chừng ⇒ không có bản lẫn dòng audit | ghi audit ngoài giao dịch |
| Host: lỗi đọc giữ bản cũ, bản sai bị bỏ | `BotSettingsCache.ReadAsync` với DB tắt / bản sai | nuốt lỗi kiểu trả bản rỗng |
| Chặn vượt kho bot ví | `CardBotAdmin.SetAsync` với `list_peak` quá kho ⇒ từ chối | bỏ chặn |
| Chat nói khi không ai xem + dòng cũ | đơn vị từng chatter; e2e vào bàn nhận N dòng (MessagePack + JSON) | đặt lại cổng `PlayerCount == 0` |
| Trang | `e2e/bot-admin.mjs` (Playwright): đổi cao nhất một game ⇒ lưu ⇒ chờ hiệu lực ⇒ số hiện đổi; nhật ký có dòng | |

**Chốt đang đọc compose phải chuyển sang kiểm bản gieo / bản DB (có đột biến)** — lead nhắc 18/11: `CrowdComposeTests` (Σ ≤ 0,5, Reserve, top bật ⇒ có người đua), `BauCuaLocThuComposeTests` (+ `.Jackpot`), `XocDiaTuLinhComposeTests`, `XocDiaTuLinhGuestsTests`, `XocDiaTuLinhHostingTests`, `XocDiaClassicHostingTests`, `SicboVirtualTableTests`, `BotAudienceTests` (danh sách `git grep compose.yml` trên origin/main 53bfb026); `DeployConsistencyTests` (Architecture) hôm nay không đọc khoá bot nào, giữ nguyên nhưng soát lại khi xoá dòng compose. Các bài cổng (`SocketGatewayTests.*`) đặt khoá bot bằng cấu hình trong bộ nhớ ⇒ chuyển sang nạp bản cài đặt thử.

Theo `feedback-code-first-owner-tests`: chỉ build + lớp test liên quan; chủ tự thử. Không có đường tiền mới ⇒ soát đối kháng 1 vòng cho
phần chạm bot ví (chặn kho) và cách áp bản theo ca.

## 13. Thứ tự làm, thời gian (ước, ngày làm việc của phiên)

| Bước | Việc | Ước |
|---|---|---|
| B1 | Lõi thuần sang Infrastructure; `BotSettingsHistory`, `BotSettingsRules`; V440 + V441 gieo; `BotSettingsCache` + nhịp báo; bài một-tên-một-chỗ + bài gieo-bằng-trước | 2 |
| B2 | Nối từng game vào cài đặt sống: 37 tệp `CrowdNames`, tỉ lệ cược, khán giả, top, Bắn Cá/Xì Dách theo giờ; nhịp chat + tip đọc núm từ bản đang áp **mỗi lượt** (không còn `*BotOptions.From` một lần rồi giữ `*ChatPace`; xô thẻ `_tokens`/`_tipTokens` chịu đổi nhịp giữa chừng — `Refill` dùng giá trị hiện tại, đã chặn bởi `MostBurst`/`TipBurstMost`, Lõi Live xác nhận; giới hạn 1–60 / 1–3600 / 1–120 giữ trong pace và kiểm thêm ở đường ghi); xoá compose; các bài đọc compose đọc bản gieo | 2 |
| B3 | Tổng quan + Kho: hàm đọc (V442), tính trong Admin, hai thẻ đầu | 1,5 |
| B4 | Điều chỉnh + Nhật ký: xem trước, lưu, huỷ, hai thẻ sau | 1,5 |
| B5 | Chat mọi game: bỏ cổng, dòng cũ, núm, giữ qua deploy (V443 nếu chủ chọn) | 1,5 |
| B6 | Bot ví: kho, chặn vượt kho, sửa nhanh; `crowd_settings` (V444 nếu chủ chọn) | 1 |
| B7 | e2e trang + chạy thử cục bộ + soát 1 vòng + `NHAT-KY.md` + bàn giao MỘT sha | 1 |
| | **Tổng** | **~10 ngày (±2)** |

Phụ thuộc (lead trả lời 18/11): `live-polish-3` đã vào main cục bộ `15738f63`, lead đẩy origin khi 14 bài cổng C5 xanh ⇒ gộp vào nhánh trước B1, bản gieo lấy số sau gộp. Dải V440–V444 + dấu EF từ `20261118100000` đã xác nhận. B5 chạm `LivestreamChat` (chủ: Lõi Live) và B2 chuyển `ChatPerMinute`/`TipEverySeconds`/`TipsPerMinute` của 9 game Live sang DB ⇒ thống nhất thẳng với Lõi Live (ai ghi dòng chat cuối khi hai màu cùng chạy — đã chốt ở §7.2). Báo Lõi Live **trước** mỗi lần sửa `LivestreamChat.cs`, `*BotOptions`, `*BotChatter`, `*ChatPace` của Live để khỏi đè nhau. Xoá dòng compose **cùng một lần deploy** với bản gieo + host đọc DB (nguyên tử); lead xin chủ duyệt deploy.

## 14. Câu cần chủ chọn

**Chủ dự án chọn 2026-11-18 — cả bốn theo đề xuất:** Q1 (B) giữ N dòng cuối mỗi phòng (`game.bot_chat_tail`, V443) · Q2 sức chứa áp dần theo ca 20 phút, người đua + top từ ngày sau · Q3 không tạo bot / tên từ trang, trang hiện lệnh worker · Q4 cho chỉnh số người cược lúc cao điểm, đường giờ, số lượt đại gia của đám đông quỹ Tài Xỉu (V444, hàm `result_setter` + nhật ký), núm tiền vẫn ở lệnh worker.

- **Q1. Giữ chat qua deploy.** (A) Không giữ: deploy xong phòng trống chat. (B) **Đề xuất**: giữ N dòng cuối mỗi phòng — một dòng DB mỗi
  phòng, ghi đè 30 s/lần (~40 dòng bảng, ~115 nghìn lần ghi/ngày). (C) Ghi từng dòng như chat người (~150–440 nghìn dòng/ngày chỉ riêng 7 C5;
  cho phép mọi host thấy y hệt cả lúc đổi màu).
- **Q2. Đổi sức chứa / người đua áp khi nào.** **Đề xuất**: sức chứa áp dần trong 20 phút theo ca từng tên; người đua + top từ ngày mai.
  Hoặc: áp ngay (tên nhảy game giữa ca, số tiền người đua top nhảy giữa ngày).
- **Q3. Tạo thêm bot ví / tên đám đông từ trang.** **Đề xuất**: không — trang hiện lệnh worker. Hoặc: nút thêm tên đám đông (không tiền,
  kèm tăng `Reserve` ⇒ dời tên mọi game một lần). Hoặc: thêm cả bot ví (cấp xu = đường tiền mới: sổ cái + khoá chống trùng + test PG +
  đột biến + soát; thêm ~1,5 ngày).
- **Q4. Đám đông quỹ Tài Xỉu 100 (tiền thật).** **Đề xuất**: cho chỉnh số người cược lúc cao điểm, đường giờ, số lượt đại gia (hàm
  `result_setter` + nhật ký, V444); núm tiền (mức cược, cân kèo) vẫn ở lệnh worker. Hoặc: chỉ xem.

Mặc định đề xuất, chủ muốn khác thì nói:
- Mốc hiệu lực 90 s sau khi lưu; huỷ được tới 60 s trước mốc.
- `MostPerDesk` Bắn Cá chuyển vào bản cài đặt; ô "khách ảo" trên trang Bắn Cá thành nút dẫn sang trang mới.
- Công tắc compose `<Game>__Bots__Enabled` giữ là công tắc chủ; trang có công tắc "Hiện bot" sống.
- Một núm % icon mỗi game (gọi cửa = vu vơ = p, phản ứng = 2p).
- Hai màu lúc đổi (≤ 10 phút) nói khác nhau — chấp nhận.
- Xì Hoàng Gia chỉ nói ở bàn có người.
- Bot ví: sửa nhanh núm chính trên trang mới, núm chi tiết ở trang riêng.

## 15. Bản mẫu trang

Bản HTML tĩnh (số giả, đúng token màu sáng/tối của admin, bốn thẻ bấm được, kéo được cột giờ, thử được đếm ngược 90 s):
https://claude.ai/artifact/97nZmqkQRQtcz8y57mpE7x (riêng tư — chủ dự án mở được).

## 16. Thêm một game mới (sau khi trang lên prod, main `7f3c42c6`)

Đọc mục này nếu làn của bạn thêm một game có bàn ảo, khách, khán giả, chat, tip ảo hay top ảo. Từ nay **mọi núm bot nằm trong DB**
(`game.bot_settings_version` + `game.bot_game_settings`), không bao giờ nằm trong compose.

### 16.1 Dòng của game mới = MỘT BẢN MỚI, do migration của làn chèn
- Trang admin **không** tự sinh dòng cho game chưa có: lưu chỉ trộn các game đã có trong bản (`BotAdmin.cs:351-363`). Game chưa có dòng ⇒
  không có tên đám đông ⇒ bàn ảo trống, top trống.
- **Cấm chèn dòng vào bản đang áp.** DB không chặn (trigger chỉ chặn UPDATE/DELETE, `V440_bot_settings.sql:117-119`), nhưng host chỉ đọc
  các bản MỚI hơn bản đã biết (`BotSettingsStore.cs:63`) ⇒ host đang chạy không bao giờ thấy dòng đó, host khởi động sau thì thấy ⇒ tên
  lệch giữa các host.
- Làm: migration chèn một **bản mới**: base = bản mới nhất; nội dung = mọi dòng của bản mới nhất **chưa huỷ** (cùng luật với trang,
  `BotAdmin.cs:219-221`) + dòng game mới; `created_by` NULL (trigger chỉ đòi ≥ 60 s khi có người lưu, `V440_bot_settings.sql:91`);
  `effective_at = now() + 90 s` như trang. **Không ghi số bản** — tính lúc chạy. Migrator chạy bằng vai trò chủ: không cần definer mới.
- **Mẫu: `e2e/bot-admin-new-game.sql`** (e2e chạy đúng tệp này với `E2E_EXTRA_VERSION=1`; đã chạy thử trên PostgreSQL thật). Chép nó, thay
  dòng cuối bằng dòng của game mình (22 cột như V441; game không có tip/top để NULL các cột đó):
  ```sql
  WITH newest AS (SELECT max(version) AS v FROM game.bot_settings_version),
       standing AS (SELECT max(s.version) AS v FROM game.bot_settings_version s
                     WHERE NOT EXISTS (SELECT 1 FROM game.bot_settings_cancel c WHERE c.version = s.version)),
       made AS (INSERT INTO game.bot_settings_version (version, base_version, effective_at, reserve, created_by, note)
                SELECT newest.v + 1, newest.v, now() + interval '90 seconds',
                       (SELECT reserve FROM game.bot_settings_version WHERE version = standing.v), NULL, 'gid 328: Baccarat Long Bảo (V4xx)'
                  FROM newest, standing
                RETURNING version)
  INSERT INTO game.bot_game_settings (version, game_id, visible, seats_size, seats_stay, guests_size, guests_stay, day_permille, racers,
                                      per_desk_most, bet_percent, audience_peak, chat_on, chat_per_hour, icon_permille, talk_unwatched,
                                      history_lines, tip_every_seconds, tips_per_minute, top_on, leader_least, leader_most)
  SELECT made.version, g.game_id, g.visible, g.seats_size, g.seats_stay, g.guests_size, g.guests_stay, g.day_permille, g.racers,
         g.per_desk_most, g.bet_percent, g.audience_peak, g.chat_on, g.chat_per_hour, g.icon_permille, g.talk_unwatched,
         g.history_lines, g.tip_every_seconds, g.tips_per_minute, g.top_on, g.leader_least, g.leader_most
    FROM made, standing, game.bot_game_settings g
   WHERE g.version = standing.v
  UNION ALL
  -- Dòng của game mới. Ví dụ: một trang C5 như 324 trong V441 (khách 200 lúc đông, ở 15 phút, 20 người đua, chat 1.200 câu/giờ,
  -- tip mỗi 12 s tối đa 24/phút, top 200–800 triệu).
  SELECT made.version, 328, true, 0, 20, 200, 15,
         ARRAY[620, 520, 420, 330, 290, 280, 300, 370, 450, 530, 600, 650, 680, 680, 700, 730, 770, 820, 880, 940, 980, 1000, 1000, 820]::smallint[], 20,
         NULL, 90, 100, true, 1200, 20, true, 50, 12, 24, true, 200000000, 800000000
    FROM made;
  ```

### 16.2 Những chỗ game mới phải đụng
- **`CrowdDay.SeedPeak` (`CrowdDay.cs:57-66`): BẮT BUỘC** thêm gid nếu game có khách đứng/khán giả. Thiếu ⇒ cả bản phạm luật
  (`CrowdUses.cs:210-213`) ⇒ mọi host **từ chối cả bản** (`BotSettingsCache.cs:210`), trang cũng không lưu được.
- **Mã game:** đăng ký `services.AddCrowdTimeline()` (`CrowdHosting.cs:12-16`); đọc núm **lúc dùng**: `knobs?.Now(gid)?.X ?? giá trị cũ`
  (`IBotKnobs`). Live/C5 dùng sẵn `LiveBotKnobs.cs:15-77`: `Shown`, `Chats`, `Talks`, `LinesPerMinute`, `TipEvery`, `TipsPerMinute`,
  `Emotes`, `BetChance` — `TopOn` = công tắc theo bản đang áp; `DayShape` + `Leader` = theo bản đầu ngày nghiệp vụ (tiền người đua không
  nhảy). Khán giả, độ đầy: `BotAudience.Count` / `DayOf` / `PeakOf` (`BotAudience.cs:31, 78, 82`).
- **Compose:** chỉ công tắc chính `<Game>__Bots__Enabled`. Không `Crowd__*`, `*ChatEnabled`, `*ChatPerMinute`, `*VirtualTopEnabled`,
  `*Tip*`, `*MostPerDesk` — `DeployConsistencyTests` chặn; gamehost ném lỗi khi gặp `Crowd:Uses` ở chế độ DB (`BotSettingsCache.cs:72-77`).
  Mặc định trong mã của `ChatEnabled`/`VirtualTopEnabled` là **false** khi thiếu dòng ⇒ chỗ nào đọc công tắc phải hỏi núm DB trước.
- **Log khởi động "không có tên"** phải chờ `uses.IsKnown` (mẫu `XiDachGuests.cs:30-34`, `XocDiaTuLinhHosting.cs:75`): kiểm lúc dựng
  dịch vụ chạy TRƯỚC lần đọc cài đặt đầu ⇒ Error giả ở mỗi lần deploy.
- **Chat giữ qua deploy:** `KeptChat<T>` (`Games/Bots/KeptChat.cs`) + `BotChatTails` (`Track`, đọc lại lúc người kể khởi động).
- **Trang `Bots.tsx`:** `NAMES` (thiếu thì hiện "Game 328"), `LIVE` và `BY_THE_MINUTE` (câu/giờ bước 60), `CARD_TABLES` (câu/giờ của một bàn),
  `REGULARS` (nếu chỗ "Ghế" là khách quen), `familyOf` (nhóm cc30 / lode / desk).
- **Test:** KHÔNG thêm vào `SeedBotSettings` (chỉ là gương của V441). `BotSettingsDatabaseTests` đọc mọi bản sau migrate: mỗi bản phải qua
  mọi luật và giữ đủ game của bản trước — migration quên `SeedPeak` hay chép nhầm bản sẽ đỏ ở đó. Làn viết thêm bài DB riêng kiểm dòng
  của game mình nằm trong bản mới nhất.

### 16.3 Bẫy khi nhiều làn thêm game song song
- Số bản tính `max + 1` lúc chạy ⇒ các migration nối nhau theo thứ tự số V, bất kể làn nào được gộp trước; mỗi bản chép bản trước nên game
  của làn trước không mất. Bài test và e2e đã không phụ thuộc số bản (đọc bản đang áp).
- Tệp nóng (cùng dòng, gộp tay): `CrowdDay.cs:57-66`, `Bots.tsx:10-28`.
- `CrowdNames` xếp chỗ theo gid ⇒ mỗi game mới làm tên của **mọi gid lớn hơn** dời một lần (dần trong 20 phút): 313/325 đứng trước
  320–329; 328 trước 329; 435 trước 501–508. Bình thường — báo chủ.
- Luật Σ ghế + khách ≤ 0,5 (`CrowdUses.cs:235`): bản gieo 0,358; một trang C5 200 khách / 15 phút = +0,0108; bốn game mới ≈ 0,401.
  Sau V773 (Tài Xỉu MD5 2.000 khách): 0,4818. V802 (Xóc Đĩa 2009, 18/12) cần 0,0336 ⇒ 0,5153 nếu giữ nguyên ⇒ cách A của lead: dòng 9 và
  14 (Sunwin, repo này không chạy) về 0 ghế 0 khách (−0,0625) ⇒ 0,4528. V802 tự tính tổng này và DỪNG migrator (không tạo bản) nếu vượt
  0,5; kiểm trước deploy: `deploy/scripts/xocdia2009-bots-before.sql`. V981 (Bầu Cua 2012, 26/12): +0,0105, và 12, 16, 422,
  427 về 0 (−0,0418) ⇒ ~0,42; cũng tự tính và DỪNG nếu vượt 0,5.
  V990 (Aviator 2506, 26/12) cần 0,0151, lấy từ chỗ của 303, 506, 507, 508 (về 0 ghế 0 khách) ⇒ tổng giảm; cũng tự tính và DỪNG nếu vượt.
  V985 (Bát Môn 601, 26/12, 600 khách / 15 phút) cần 0,0323; đưa ghế và khách của 404, 415, 501 về 0 (−0,0430) ⇒ tổng giảm; cũng tự tính
  và DỪNG nếu vượt; kiểm trước deploy: `deploy/scripts/batmon601-bots-before.sql`.
  V1130 (Tam Hoa 602, 29/12, 300 khách / 15 phút) cần 0,0162, không lấy chỗ của game nào: trên hai cổng tổng từ 0,4606 lên 0,4768. Chỗ
  trống còn khoảng 0,023 ⇒ game kế tiếp có khách ảo phải lấy chỗ của game khác, hoặc tăng `reserve`.
  V1132 (chat của mười game bài, 29/12): không đổi phần tên nào.
- Lúc đổi màu gamehost: màu cũ (chưa có gid trong `SeedPeak`) từ chối bản mới, giữ bản cũ tới khi nghỉ; tên giữa hai màu lệch trong lúc
  đó — chỉ hiển thị, chấp nhận.

### 16.4 Bảng xếp hạng có người ảo: một khuôn cho mọi game (chat 13, 26/12, V995)

`CrowdTop` (Infrastructure `Games/Crowd/`, thuần) dựng top ảo của **mọi** game từ đúng dòng của game trong cài đặt: `racers` người mỗi ngày
(bảng hiện tối đa 20), `top_on` (NULL = bật), `leader_least`–`leader_most` là tổng cuối ngày của người dẫn đầu, `day_permille` là nhịp lên.
Game mới chỉ cần dòng có bốn núm đó, thêm một dòng ở `SimmsJsonRest.RankingGames.cs` nếu client hỏi gid mới. Không có dòng ⇒ chỉ người thật.
- **Luôn đủ `racers` tên** (tối đa 20), kể cả 0 giờ: chỗ chia tên rút thiếu thì bù bằng tên khác của đám đông.
- **Số không bao giờ lùi**: mỗi người nhích lên theo nhịp riêng 3–12 phút; ngày đã qua đứng yên; tuần = tổng các ngày từ thứ Hai.
- **Đổi núm đợi ngày sau**. Riêng game trước đó chưa có người đua thì bảng đủ người ngay khi bản cài đặt có hiệu lực, cả các ngày trước.
- Người thật giữ số thật, xếp chung trước khi cắt 20. 🔴 Số ảo chỉ có trong câu trả lời: không DB, không báo cáo, không sổ cái, không số hũ.
- V995 cho 20 người và khoảng dẫn đầu: Tài Xỉu 200–800 triệu; Xóc Đĩa 2009 150–600; Bầu Cua Bonus, Tam Hoa 50–200; Mini Poker, Kim Cương
  20–80; Trên Dưới 20–60; mười game bài 10–50. Game đã có người đua hay top thì giữ nguyên. V847 cho Plinko 608 dòng của nó: 20–80.
  V1127 cho Tài Xỉu Live 2305: 200–800, như các bàn Live khác (Xóc Đĩa Live 2306 không có nút xếp hạng nên vẫn 0 người).
- Tab "Săn hũ" (Tài Xỉu 100, Xóc Đĩa 2009, Bầu Cua 2012, Tài Xỉu Live 2305, Baccarat Live 324, Tài Xỉu Jackpot 327) có người ảo riêng, khác
  người của "Tổng thắng": tổng bằng một phần tư, mỗi 2–6 giờ nhích một lần, không gắn với lần nổ thật (`CrowdTopBoard.Jackpots`).
- Dòng của người thật đọc tối đa 10 giây một lần mỗi bảng (`RankingReads`).
- Game có lịch sử nổ hũ ảo (199, 2202, 206, 608): người nổ hũ hôm nay thay chỗ một người cuối bảng từ đầu ngày, và tiền hũ cộng vào đúng lúc
  nổ (`CrowdTopDay.With`). Vì vậy tên trong lịch sử nổ hũ luôn có trên bảng cùng ngày, với số không nhỏ hơn. Hai game có hũ theo mức cược mà
  không phải slot (Trên Dưới 206, Plinko 608) chung lớp `CrowdPops`.
- 🔴 Bảng đi đường riêng thì không tự có người ảo: Bầu Cua Mini 4012 hỏi `action/5998/getTopWinnersInfo` ở gamehost nên trống tới 29/12, nay
  trộn bằng `BauCuaMiniVirtualTop`. Game mới có popup top của riêng nó thì phải trộn ở chính chỗ trả lời ấy.

---

## 17. Trang quản trị đọc bàn ảo (26/12, V975)

Bàn ảo chỉ sống trong RAM của gamehost, tiến trình admin không đọc được. Gamehost ghi những gì bàn đang hiện vào `game.virtual_table_shown`:
một dòng mỗi `(game_id, room)`, gồm ván, số khách trong phòng và `gates` = `[{gate, stake, people}]` (chỉ cửa có tiền).

Thêm một game:

1. Trong Hosting của game: `services.AddVirtualTablesShown();`.
2. Chỗ tạo người kể: `provider.GetRequiredService<VirtualTablesShown>().Track(gameId, phòng, () => narrator.VirtualShown(...));`. Phòng là chuỗi khoá của game, `""` nếu game một phòng.
3. Người kể trả `VirtualTableShown(round.Id, khách, cửa)` dưới khoá của nó, `null` khi chưa có ván. Không chờ gì trong hàm này.
4. Hàm bảng admin của game đọc bảng này (`admin_board_reader` đã có quyền). **Chỉ lấy `gates` khi `round_id` trùng ván đang chạy**: mẫu ở `game.xocdia_admin_table` (V975).

- Ghi 2 giây một lần, chỉ phòng có đổi; chỉ khi bản cài đặt bot đọc từ DB (production). Lỗi ghi thì báo log và thử lại, game không chờ.
- Dòng của ván cũ không đè ván mới (`round_id` chỉ tăng), nên hai màu chạy cùng lúc khi deploy vẫn đúng.
- Bảng UNLOGGED: mất khi PostgreSQL sập, 2 giây sau có lại. Không phải tiền: không cộng vào số nào của sổ.
- `people` của một cửa là khách **có tên** đang giữ cửa đó. Tiền đám đông đứng có trong `stake` nhưng không có người.

## Phụ lục A. Phần tên từng game hôm nay (Reserve 25.000 ⇒ 24.750 rút được)

Share = Size × 20 ÷ Stay ÷ 24.750.

| gid | Ghế | Khách | Σ |
|---|---|---|---|
| 9 | 0,01939 | 0,01273 | 0,03212 |
| 12 · 16 | 0,00081 | 0,01136 | 0,01217 mỗi game |
| 14 | 0,01196 | 0,01838 | 0,03034 |
| 302 · 303 | 0 | 0,00215 · 0,00323 | |
| 305 | 0,00606 | 0,02694 | 0,03300 |
| 306 | 0 | 0,02828 | 0,02828 |
| 320 321 322 323 324 327 329 | 0 | 0,02694 mỗi game | 0,18859 (sau `live-polish-3`, 200 khách: 0,07544) |
| 400 · 422 | 0,00139 · 0,00097 | 0 | |
| 404 407 415 420 427 | 0,00191 | 0,01455 | 0,01646 mỗi game |
| 501 · 508 | 0,00065 | 0,00943 | 0,01007 mỗi game |
| 506 · 507 | 0,00081 · 0,00063 | 0,01136 | 0,01217 · 0,01200 |
| **Tổng** | | | **0,4710** (sau `live-polish-3`: ≈ 0,358) |
