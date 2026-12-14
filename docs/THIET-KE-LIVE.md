# Lõi Live — luồng dữ liệu 24/7, lớp tiền chung, vỏ giao thức cho 9 game livestream

Ngày: 2026-11-13 · Trạng thái: 🟢 HIỆN HÀNH — **chủ dự án duyệt 2026-11-12** (Q1–Q12 ở §9); **C1, C2, C3a.3–C3a.4, C3b, C4 xong —
tag `live-core-1`; phần đọc các làn hỏi thêm — tag `live-core-2`; tip tiền thật + chat của ta — tag `live-core-3`** (§7); còn vé video (C3a.2, chờ đo của game-live). Thiết kế làn lõi Live (`game/live-core`): luồng Dealer trên prod,
một đường tiền chung cho 9 game Live, vỏ giao thức Sunwin type-1 và C5, vé video, công tắc, công cụ ván giả. Tám làn game dựng từng
game TRÊN lõi này: `docs/HUONG-DAN-VIET-GAME-LIVE.md`.

## Mục lục
0. Tóm tắt · 1. Phạm vi và quyết định đã chốt · 2. Hiện trạng đã kiểm · 3. Kiến trúc · 4. C1 luồng dữ liệu ·
5. C2 đường tiền · 6. C3 vỏ giao thức, video, công tắc, ván giả · 7. C4 bàn giao · 8. Kế hoạch và tiêu chí kiểm ·
9. Câu hỏi cho chủ dự án · 10. Tài nguyên và tệp dùng chung · 11. Thuật ngữ mới

---

## 0. Tóm tắt

- **Kết quả đến từ Dealer, tiền là của ta.** Worker chạy feed (Sunwin 305/306 + 7 bàn C5) ghi gương ván `game.live_round`
  (ghi kết quả MỘT lần). GameHost giữ quyền lái mỗi gid: mở **ván của ta** (`game.live_bet_round`) khi upstream mở cược,
  khoá trước giờ khoá upstream một biên, quyết toán MỘT giao dịch theo `result_raw` đã lưu, huỷ-hoàn khi quá hạn không có kết quả.
  Không RNG, không cần gạt kết quả.
- **Một lớp tiền cho 9 game:** `AccountKind 73 LiveRoundEscrow`, `LedgerReferenceKind 32 LiveRound`, bảng `game.live_bet_*`. Không
  đụng bảng/ký quỹ/kho ván của 6 họ đang chạy prod. Mỗi game chỉ cài **luật thuần** `ILiveRules` (cửa, tỷ lệ trả theo phần vạn,
  đọc `result_raw`) và **khung dây** của bản mình.
- **Token tươi 24/7 không cần relogin thứ hai:** worker đọc CÙNG `seed.json` mà relogin của live-monitor làm mới mỗi 15 phút (mount
  chỉ-đọc), ra upstream qua `live-gost` (`socks5://live-gost:1080`, cùng mạng `platform_backend`). Không bí mật nào vào `.env`.
- **Vỏ giao thức:** zone `Livestream` thứ tư trong `SocketSession` (khuôn cổng Dual) cho `/ws/tx-live`, `/ws/xd-live`; cổng C5
  (`?token=&tableId=&gameId=`, JSON phẳng `{code}`) khuôn admission của cc30 + transport kiểu `LoDeChatSocket`; REST C5 ở Api.
- **Video zero-bandwidth:** worker giữ vé của 9 gid trong `game.live_video_token`; Api trả vé theo đúng hình upstream; client
  kéo thẳng CDN. Việc vé có ràng tên miền trang player hay không được **chứng minh bằng client thật trước** khi chốt (§6.3).

## 1. Phạm vi và quyết định đã chốt

| # | Đã chốt | Nguồn |
|---|---|---|
| D1 | Lớp tiền Live CHUNG cho 9 game; không dùng bảng/ký quỹ/kho ván của 6 họ | chủ dự án 2026-11-12 (memory `lane-dot-live-2026-11-12`) |
| D2 | Kết quả từ `game.live_round` (Dealer): không RNG, không người lái ván kiểu RNG, không cần gạt kết quả | như trên |
| D3 | Mã riêng mỗi bản: 305 `TaiXiu/Live` · 327 `TaiXiu/C5Jackpot` · 306 `XocDia/Live` · 321 `XocDia/C5Live` · 329 `XocDia/C5Jackpot` · 323 `BauCua/Live` · 322 `Sicbo/Live` · 320 `RongHo/Live` · 324 `Baccarat/Live` — làn game viết | như trên |
| D4 | Lõi: `Platform.Infrastructure/Games/Live/**`, `Platform.GameHost/Games/Live/**` (+ interface thuần ở `Platform.Core/Live/`, §5.12) | như trên |
| D5 | AK 73 `LiveRoundEscrow`, RK 32 `LiveRound`; AK 74 `LiveTips` / RK 33 `LiveTip` cho tip (chủ duyệt 2026-11-13, §5.13); 75 / 34 dự phòng | như trên |
| D6 | Không proxy chat upstream | `NHIEM-VU-GAME-LIVESTREAM.md` §5.2 |
| D7 | Slot hũ phụ trong game Live chỉ là trang trí (không tiền) | `NHIEM-VU-GAME-LIVESTREAM.md` §5.2 |

**Ngoài phạm vi:** Baccarat 316 (upstream tắt), Xóc Đĩa TT, Sicbo 311, Roulette C5, Baccarat Long Bảo, Sicbo War, Volta 313, các cổng
789/HIT/B52/SXX/HK79 (thẻ dashboard chỉ-xem). Không sửa `backend/tools/live-monitor`, `deploy/live-monitor` (của phiên "game-live").

## 2. Hiện trạng đã kiểm (2026-11-12, `origin/main` 9974c20b)

| Điểm | Bằng chứng | Hệ quả |
|---|---|---|
| `game.live_round` chỉ nhận 3 gid | `V352_live_round.sql:39` `CHECK (game_id IN (305, 306, 323))` | 6 bàn C5 không ghi được ⇒ nới (C1) |
| `game_id integer`; mọi bảng tiền dùng `smallint` | V352:15; `game.game_switch`, `game.lease`, `report.round_positions` là `smallint` | căn kiểu khi nới (C1) |
| Kết quả "ghi một lần" chỉ nằm trong `WHERE` của feed | `LiveRoundStore.cs:84`; `platform_app` có `UPDATE` (V352:53) | thêm trigger khẳng định (C1) |
| Worker chỉ cắm feed Sunwin bằng khung auth tĩnh | `SunwinFeed.cs:46` (`StaticFeedSeedSource`, thế hệ 0) | wsToken ~30 phút ⇒ chết sau nửa giờ |
| Bật `Live:Enabled` là worker chết lúc khởi động | `LiveOptions.cs:90-98` đòi `RefreshToken`/`DeviceId` của đường refresh trả 400 từ 05/2026 | tách broker khỏi cờ chung (C1) |
| Feed C5 gán khung 104 vào "ván đang cược gần nhất" | `C5FeedClient.cs:180` (`?? state.CurrentRound`) | 104 tới trễ có thể chốt NHẦM ván sau ⇒ khớp theo `roundId` (C1) |
| URL cấu hình tên miền mặc định đã cũ | `LiveConfigRefresher.cs:10` (`dev-yon/...`); repo hiện hành `code-ngay-code-dem` | đặt qua cấu hình (C1) |
| Một bài đối soát đỏ sẵn trên main | chạy thật 2026-11-12: `RoundReconciliationTests.The_notice_of_a_closed_game_knows_every_table_that_holds_rounds` — "Collections differ at index 8, Expected qilin_round, Actual live_round" | **lead đã vá** (`80a172f6`): `live_round` vào danh sách của bài, cố ý KHÔNG vào `ClosedSwitchSql` (gương, không phải ván tiền). C2: `live_bet_round` vào cả hai + một bài "notice" của game Live |
| `game_id` của bảng ván | cả 17 bảng ván tiền (`game.round` V006 … `game.coup_round` V330) là `smallint`; chỉ `game.live_round` (V352:15) là `integer` | giữ `live_round` nguyên `integer` (gương, không đổi kiểu); `live_bet_round` theo chuẩn bảng ván tiền `smallint` (`round_positions`, `game_switch`, `lease` đều `smallint`); FK chéo kiểu `smallint → integer` hợp lệ (cùng họ toán tử) |
| get-bid không trả URL socket live nào | `BootWireModels.cs:39-41` ("left out on purpose"); client đọc `livestreamConfigs.tx_/xd_livestream_ws_url` (`BEConfigLoaderView.ts:359-367`); chuỗi rỗng làm hỏng đăng nhập (`LobbyViewController.ts:1458`) | thêm khoá ở get-bid (C3) |
| Bản build client không có trang player | không có `internal/livestream_page/` trong `build-templates` lẫn bản build | vá client (C3, §6.3) |
| `/id` không có `loginAccessToken` (bundle C5 gọi) | `IdentityEndpoints.cs:62-78`; `HOP-DONG-DANG-NHAP.md:293`; Qilin đã vá client thay vì thêm lệnh (`THIET-KE-QILIN.md` §4.2) | câu hỏi Q10 |
| VPS: mạng, proxy, seed | `docker ps`: mọi container ở `platform_backend`; `live-gost` chạy `-L=socks5://:1080` (không auth) `-F=<proxy VN có auth>`; `/opt/live-monitor/seed/seed.json` 644 root, khoá `accessToken, authFrame, txUrl, xdUrl`; `live-refresh.timer` mỗi 15 phút | worker (uid 1654) đọc được seed; dùng `socks5://live-gost:1080` |

## 3. Kiến trúc

```
 upstream Sunwin (WS ws-*-ls) · C5 (WS *.streamingtp.com) ─────────────┐        CDN video (Nanocosmos)
          ▲ qua live-gost (proxy VN)                                    │              ▲  client kéo thẳng
 ┌────────┴──────────── WORKER (một tiến trình) ───────────────┐        │              │
 │ LiveSeedFile ← /live-seed/seed.json (ro, relogin của monitor)│        │              │
 │ LiveIngestionEngine: SunwinLiveProvider │ C5LiveProvider      │        │              │
 │   (mỗi provider một task, supervisor + backoff riêng)        │        │              │
 │ LiveTokenBroker (C3): vé 9 gid → game.live_video_token       │        │              │
 └────────┬─────────────────────────────────────────────────────┘        │              │
          │ ghi gương ván (phase 1 → 2, kết quả ghi một lần)             │              │
          ▼                                                              │              │
   game.live_round ──── FK ──── game.live_bet_round (ván của ta) ── game.live_bet / live_bet_player
          ▲ đọc                         ▲ chuyển trạng thái có điều kiện, cùng giao dịch với tiền (sổ cái: AK 73, RK 32)
 ┌────────┴──────────── GAMEHOST (mọi màu; một host giữ lease mỗi gid) ─────────────────────────────┐
 │ LiveRoundDriver[gid] (lease): mở · khoá · quyết toán · huỷ-hoàn                                     │
 │ LiveBetWriter: gom lệnh cược thành lô, một giao dịch mỗi lô                                          │
 │ LiveRoundWatch: đọc DB 250 ms → sự kiện cho khung dây của làn game (chỉ sau COMMIT)                  │
 │ Vỏ Sunwin: zone "Livestream" /ws/tx-live, /ws/xd-live  │  Vỏ C5: /ws/c5-live?token=&tableId=&gameId= │
 └──────────────────────────────────────────────────────────────────────────────────────────────────────┘
 API: get-bid (khoá socket live) · POST /api100/gameapi/public/livestream/auth-stream · REST C5 (get-token, số dư, vé)
```

Ba ranh giới: **worker không đụng tiền** (feed chết không làm hỏng quyết toán, lỗi quyết toán không giết feed); **GameHost không gọi
upstream** (chỉ đọc DB); **monitor không phải đường tiền** — lõi chỉ dùng chung `seed.json` (sản phẩm của relogin), không dùng tiến
trình monitor.

## 4. C1 — Luồng dữ liệu 24/7 trên prod (không đụng tiền)

### 4.1 Nguồn token: A — đọc cùng `seed.json` (đề xuất; Q1)

- `LiveSeedFile` (Infrastructure, chuyển thể `MonitorSeedStore`): `IFeedSeedSource` + `IAccessTokenSource`, đọc lại
  `<Live:SeedDirectory>/seed.json` mỗi 8 s; thế hệ tăng khi `authFrame`/`txUrl`/`xdUrl` đổi ⇒ feed Sunwin nối lại tại chỗ
  (`SunwinFeedClient.ReconnectWhenStaleAsync`, đã có); C5 lấy `accessToken` mới ở lần mint `get-token` kế tiếp (đã có).
- Đọc hỏng/dở (đang ghi) ⇒ giữ bản tốt gần nhất. Trạng thái có tên: `Missing` (không có tệp) · `Invalid` (không hợp hình) ·
  `Fresh` · `Stale` (tệp không đổi quá 45 phút — relogin có thể đã chết câm như sự cố 2026-11-11). `Missing`/`Invalid` ⇒ feed **không
  nối** (log mỗi phút một dòng nêu đường dẫn và lý do); `Stale` ⇒ feed vẫn chạy (305/306 sống được với token cũ hàng giờ) nhưng log
  cảnh báo mỗi 10 phút.
- Vì sao không B (worker tự relogin): cần trình duyệt (Playwright) trong image chiseled, và **tài khoản một-phiên**: hai relogin
  cùng tài khoản đá nhau (memory `lane-live`) ⇒ cần tài khoản Sunwin thứ hai + nhân đôi bộ relogin đã ổn định.
- Rủi ro của A: dính vào relogin của monitor (phiên "game-live" giữ) — nhưng dashboard đã phụ thuộc đúng thứ đó; lõi chỉ đọc tệp.
  **Kiểm trước khi bật:** worker mở thêm 2 socket Sunwin + 7 socket C5 cùng tài khoản ⇒ phải chứng minh không đá socket của monitor
  (§4.6 bước 1).

### 4.2 Engine trong worker

- `AddLiveIngestion(configuration)` thay `AddSunwinFeed` ở `Platform.Worker/Program.cs`: `LiveRoundStore`, `LiveSeedFile` (+ dịch vụ
  đọc lại), `SunwinLiveProvider` (305/306; URL WS lấy từ seed — `txUrl`/`xdUrl` mang `?token=`), `C5LiveProvider`
  (`C5GameOptions.All`, 7 bàn), `LiveIngestionEngine` chạy trong một `BackgroundService` — mỗi provider một task, supervisor +
  backoff riêng (`LiveIngestionEngine.cs:37-79`, đã có): một feed chết không kéo feed khác.
- Cờ: `Live:Enabled` (mặc định tắt) bật engine và **đòi** `Live:SeedDirectory` (thiếu ⇒ chết lúc khởi động, thông điệp nêu khoá).
  **Bỏ hẳn đường refresh token** (trả 400 từ 05/2026): `RefreshToken`/`DeviceId`/`RefreshInterval` ra khỏi `LiveOptions`; broker lấy
  access token của seed (`IAccessTokenSource`) và chỉ chạy khi `Live:Video:Enabled` (mặc định tắt, bật ở C3a sau khi chứng minh vé).
- Proxy `Live:ProxyUrl = socks5://live-gost:1080` (không auth, chỉ trong mạng docker). Cấu hình tên miền `Live:Sunwin:ConfigUrl` đặt
  repo hiện hành (công khai).

### 4.3 Gia cố feed C5 (dữ liệu mà tiền sẽ quyết toán theo)

- `C5FeedClient`: nhớ `roundId → roundNumber` từ các khung 101; khung 104 chỉ chốt ván có `roundId` đã biết; `roundId` lạ ⇒ bỏ qua
  (khung 100 của lần nối sau mang `history[].roundNumber + result` sẽ bù). Không còn `?? state.CurrentRound`.
- Phải kiểm trên khung thật (bắt gói đã có ở phiên "game-live") trước khi chốt tên ô `roundId` của 101/104.
- **Một dạng kết quả mỗi game (`C5Results`, V354; sự cố 2026-11-12):** một ván được hai đường thấy — khung 104 trực tiếp và lịch sử
  của khung 100 lúc nối — mà kết quả chỉ ghi một lần, nên hai đường PHẢI cho cùng chuỗi, không thì ván cả hai thấy đọc thành "kết quả
  thứ hai" (40 conflict ở 320, cùng bên thắng). Đo trên prod theo từng dòng, phân theo đường đã ghi: chỉ Rồng Hổ lệch. **Đây là hợp đồng
  `result_raw` các làn game đọc (`ILiveRules.Returns`)**; nguyên văn upstream luôn nằm ở cột `result` (`{"result": "<chuỗi upstream>"}`):

  | gid | `result_raw` (hai đường như nhau) | Ví dụ |
  |---|---|---|
  | 305 Tài Xỉu Live | ba chữ số xúc xắc | `345` |
  | 306 Xóc Đĩa Live | số mặt đỏ `0`–`4` | `3` |
  | 320 Rồng Hổ | **cửa thắng**: `dragon` \| `tiger` \| `tie` \| `suited_tie` (khung 104 chỉ nói vậy; lịch sử nói kèm hai lá `dragon-s1v10:s1v9` — lá Rồng:lá Hổ, `s` chất `v` giá trị — feed bỏ phần lá, lá còn trong `result` cho popup lịch sử cược `C5_RHLHistoryBetItemViewController.ts:97-98`). Chuỗi không nêu cửa nào ⇒ không ghi | `tiger` |
  | 321 Xóc Đĩa, 329 Xóc Đĩa JP | số mặt đỏ `0`–`4` | `0` |
  | 322 Sicbo | ba chữ số xúc xắc | `111` |
  | 323 Bầu Cua | ba con, gạch nối | `chicken-chicken-crab` |
  | 324 Baccarat | `N-N-<lá Con>-<lá Cái>-` (2 hoặc 3 lá mỗi bên, `sXvY` cách nhau `:`) | `1-0-s1v7:s4v6:s3v5-s3v11:s4v1:s2v5-` |
  | 327 Tài Xỉu JP | ba xúc xắc, dấu phẩy | `1,1,3` |
  | 313 Volta, 325 Volta S | `<Nhà>\t<Khách>\t<bàn Nhà>\t<bàn Khách>`, chỉ `1\t0` / `0\t1` (bàn thắng vàng): feed suy từ ô `25` của trận (1 Nhà, 2 Khách) qua `VoltaFeedFrames.ResultRawOf` = `Games.Volta.VoltaResult` mà luật đọc; `session_id` = số trận (ô `8`); tên có tab hay trống ⇒ không ghi (`THIET-KE-VOLTA.md` §B.5.3) | `Napoli\tTottenham\t0\t1` |
  | 328 Baccarat Long Bảo | nguyên văn upstream `<lá Con>\|<lá Cái>\|<cửa>:<loại>:<số>-…` (lá `sXvY` nối `-`, 2 hoặc 3 mỗi bên; mục đầu là bên thắng; số trả đã nhân lightning — luật KHÔNG đọc số, chỉ đọc lá + tập cửa; `HOP-DONG-BACCARAT-LONG-BAO.md` §9) | `s4v12-s3v5-s1v12\|s4v8-s2v8\|banker::1.95-banker_pair::12-either_pair::6` |
  | 435 Roulette C5 (bàn có hệ số) | `<số 0–36>\|<hệ số>` (live-core-11, dưới đây) | `19\|straight:15=40,straight:5=200` · `19\|` |

  Dòng 320 cũ dạng dài được V354 ghi lại về cửa thắng (bảng chưa có tiền), conflict chỉ khác dạng bị xoá; trigger ghi-một-lần tắt
  đúng một câu `UPDATE` trong giao dịch migration. Sau deploy: `SELECT count(*) FROM game.live_round WHERE game_id = 320 AND result_raw
  LIKE '%-%'` = 0 và conflict 320 = 0 (worker cũ chạy trong lúc migrate có thể để lại vài dòng nếu 320 nối lại đúng lúc đó).

- **Hệ số lightning của ván C5 (live-core-11, V451; chủ dự án 18/11: Roulette C5 435 trả số đơn theo hệ số Dealer):** Dealer của
  một số bàn C5 KHOÁ ván rồi mới nêu hệ số (`multipliers`, vd. `{"straight:5":200}`): có ở khung 101 từ `locked`, ở từng dòng lịch sử
  100, KHÔNG có ở 104. Hệ số có thể tới trễ một khung (bản bắt 17/11 của Long Bảo 328: `{}` ở khung `locked` đầu, `{"either_pair":20}`
  một giây sau; `{}` ở MỌI khung `betting`) ⇒ hệ số chỉ là cuối cùng khi đi cùng kết quả. 328 còn khác 435: dòng lịch sử 100 của nó
  KHÔNG có hệ số, và chỉ MỘT khung 101 `result` mang kết quả (không có `starting` mang lại) ⇒ NẾU bật hệ số, mất khung đó thì ván
  huỷ-hoàn theo VoidAfter (lịch sử không bù được).
  - **328 KHÔNG bật hệ số** (chủ dự án chốt Q2 18/11: "Siêu thắng lớn" không trả, không hiện): `HasLightning` mặc định `false`, kết quả
    lấy từ 104 + lịch sử 100 như mọi bàn không hệ số; số lightning nằm sẵn trong chuỗi kết quả upstream (vd. `tie::20`), luật 328 bỏ qua.
    Hiện chỉ 435 bật.
  - Bật theo bàn: `C5GameOptions.HasLightning` (làn đặt ở dòng của mình). Tắt ⇒ feed không đọc `multipliers` (mọi bàn khác như cũ).
    Bàn có hệ số không được có hũ (feed bỏ qua 104 của nó, nơi lần nổ được nói) — `LiveRegistrationTests` kiểm điều này trên
    `C5GameOptions.All`.
  - Một dạng (`Platform.Core.Live.LiveLightning`): `khoá=giá trị,…`, khoá nguyên văn upstream, xếp theo byte (`CompareOrdinal`), giá trị
    nguyên 1…10.000 (trần trả của luật), tối đa 16 mục, 400 ký tự; không số nào ⇒ chuỗi rỗng. Không đọc được ⇒ không ghi, không đoán.
  - Khoá: `game.live_round.locked_at`, ghi MỘT lần (đồng hồ DB) ở khung 101 đầu tiên có trạng thái KHÁC `betting`
    (`C5FeedClient.IsLocked`: `locked`, `waiting`, `result`, `showResults`, `starting` — và mọi trạng thái chưa biết: chốt chặn không
    biết thì ĐÓNG, quy tắc 16; khung không có trạng thái không nói gì). Từ đó: không mở ván ta (`OpenNextAsync`), không nhận lô cược
    (`ReadBettingAsync` ⇒ `RoundClosed`), trigger ghi cược của V356 (thay ở V451) từ chối GAM03 phía sau.
  - Mốc khoá sau MỌI cược đã vào: lô cược giữ dòng gương `FOR SHARE`; `RecordLockAsync` giữ dòng `FOR NO KEY UPDATE` TRƯỚC (chờ mọi lô
    đang giữ, kể cả lô tới trong lúc nó chờ — khoá chia sẻ không chờ nhau), rồi mới lấy đồng hồ trong cùng giao dịch ⇒ `placed_at` của
    mọi cược < `locked_at`. Một `UPDATE` đơn lấy đồng hồ TRƯỚC khi chờ (soát vòng 2; đột biến làm bài
    `A_bet_that_comes_while_the_lock_waits_goes_in_before_the_locks_instant` đỏ).
  - `game.live_round.lightning`: lúc ván còn mở là bản cho trang xem (đổi được, không bao giờ bị xoá); ghi CUỐI CÙNG cùng kết quả, lấy
    từ CHÍNH khung mang kết quả (101 `result`/`starting`, dòng lịch sử), rồi đóng băng (trigger ghi-một-lần gồm cả hai cột).
  - Kết quả bàn có hệ số = `<kết quả>|<hệ số>`, tách theo dấu `|` CUỐI (kết quả của 328 tự có `|`). 104 không dùng; khung kết quả
    không có hệ số đọc được ⇒ không ghi (lịch sử bù, không thì ván huỷ-hoàn theo VoidAfter). Kết quả khác tới sau ⇒
    `live_round_conflict`, không áp.
  - CHECK `ck_live_round_result_carries_lightning`: kết quả ghi cạnh một hệ số phải kết thúc bằng `|<hệ số đó>`.
  - Bàn: `LiveDealerRound.Lightning` (bản xem, rồi bản cuối) và `LockedAt`; `LiveResult.ResultRaw` đã mang hệ số.
  - Luật làn đọc bằng `LiveLightning.TryRead` (sai dạng ⇒ `null` ⇒ lõi hoàn); số trả là của luật.

### 4.4 Migration V353 (`20261112170000_LiveFeedForNineGames`)

- `game.live_round` (giữ `game_id integer`): `CHECK (game_id IN (305, 306, 320, 321, 322, 323, 324, 327, 329))`; thêm
  `result_recorded_at timestamptz` (đồng hồ DB lúc kết quả được ghi; CHECK cùng điều kiện với `result_raw`); trigger khẳng định
  (chỉ `RAISE`, không tác dụng phụ — CLAUDE.md §3.3): khi `OLD.phase = 2` thì `phase`, `result_raw`, `result`, `result_at`,
  `result_recorded_at` không đổi; không lùi 2 → 1.
- `round_key text` (mã ván trên dây của C5, vd. `77784-<ms>`): feed ghi lúc mở; khung 104 tìm ván theo nó (§4.3) — bền qua lần nối lại.
- `game.live_round_conflict` (game_id, session_id, stored_raw, incoming_raw, first_seen_at, last_seen_at, seen; PK
  `(game_id, session_id, incoming_raw)`): **ghi bất thường** khi upstream gửi kết quả khác cho ván đã chốt — không động tiền.
- `game.live_video_token`: `CHECK` → 9 gid (cho C3).
- Bảng rỗng trên prod lúc áp (V351/V352 chưa áp, `Live:Enabled` chưa bật) ⇒ `ALTER` tức thì.

### 4.5 Triển khai (lead làm, chủ dự án duyệt bật)

- `deploy/compose.yml`, dịch vụ `worker`: volume `/opt/live-monitor/seed:/live-seed:ro`; env `Live__Enabled: "${LIVE_ENABLED:-false}"`,
  `Live__Sunwin__Enabled: "${LIVE_SUNWIN_ENABLED:-false}"` (§4.7), `Live__SeedDirectory: "/live-seed"`,
  `Live__ProxyUrl: "socks5://live-gost:1080"`, `Live__Sunwin__ConfigUrl: "<repo hiện hành>"`.
- **`.env` VPS: hai khoá, không khoá nào là bí mật.** `LIVE_ENABLED` bật luồng dữ liệu (một mình nó: 7 bàn C5);
  `LIVE_SUNWIN_ENABLED` thêm 305/306 — chỉ bật ở bước (c) của §4.7. Tài khoản, mật khẩu, token nằm ở `/opt/live-monitor` (relogin.env,
  seed.json) như hôm nay.

### 4.6 Kiểm bằng hiện vật

1. **Trước khi để chạy dài:** bật 30 phút, `docker exec live-monitor curl -s 127.0.0.1:8899/api/live/state` mỗi phút — đo
   **`lastFrameAt` của TỪNG thẻ** (tuổi khung game gần nhất, mọi thẻ < 180 s: chu kỳ ván của 305 đo được ~148 s, các bàn khác
   57–72 s), **không** đếm `feed=True` hay số lần rớt: socket bị câm (§4.7) vẫn mở, vẫn `feed=True`, không rớt lần nào. Có thẻ đứng
   (mà bàn đó không nghỉ ở nguồn — thẻ của bên kia cùng đứng là bàn nghỉ) ⇒ tắt `LIVE_ENABLED`, báo chủ dự án.
2. **10 phút đầu:** `SELECT game_id, count(*) FILTER (WHERE phase=1), count(*) FILTER (WHERE phase=2 AND result_recorded_at > now()-'10 min'),
   now() - max(first_seen_at) FROM game.live_round GROUP BY 1` — mỗi gid đang chạy có ván mở, ván có kết quả mới, và ván mới nhất trẻ
   hơn 3 phút (đây là `lastFrameAt` của phía worker, đo bằng DB). Chưa tới §4.7 (c): đúng 7 gid C5; sau (c): đủ 9.
3. **Khớp dashboard:** kịch bản so `result_raw` 10 ván gần nhất mỗi gid với `/api/live/state` của monitor (khớp 100%).
4. **≥ 2 giờ qua ít nhất một lần relogin:** `stat seed.json` đổi mtime trong khoảng đó; không gid nào có khoảng trống > 3 phút giữa
   hai ván liên tiếp quanh mốc đổi; `game.live_round_conflict` = 0 dòng.

### 4.7 Một bên duy nhất giữ socket Sunwin (sự cố prod 2026-11-12; chủ dự án chọn A)

- **Sự thật đã đo:** zone `Livestream` của Sunwin chỉ đẩy khung game cho socket **mới nhất** của một token; socket cũ vẫn mở, không
  bị đóng, không lỗi nhận — chỉ hết khung game. Prod 2026-11-12: worker nối Sunwin ~07:32:58 ⇒ thẻ 305/306 của monitor đứng ở khung
  cuối 07:32:37 / 07:32:56, không một lần rớt hay nối lại, và không hồi khi worker tắt (07:35:07). C5 thì sống chung được (mỗi kết nối
  một agent token riêng): 7 thẻ C5 chạy suốt. Phép thử "18 socket một token" trước đó chỉ đếm số lần rớt nên không thấy.
- **C5 cùng chạy được, với một cái chớp:** lần bật chỉ-C5 (08:02:49 UTC) — lúc worker nối, upstream ĐÓNG hẳn 7 socket C5 của monitor
  ("remote party closed … without completing the close handshake"); monitor tự nối lại sau 4–7 s, rồi hai bên cùng chạy, và lần monitor
  nối lại / khởi động lại (08:07) không đóng socket worker. Giả thuyết: lần lấy agent token của worker vô hiệu token cũ của monitor. Là
  ĐÓNG chứ không câm ⇒ client tự lành.
- **Cái chớp đó là 415 "Token conflict" (đo 2026-11-18, làn game-live):** upstream gửi `{"code":415,"message":"Token conflict"}` →
  `{"code":199,"message":"Good bye"}` rồi đóng không bắt tay (1006), cùng một giây cho MỌI socket C5 của tài khoản (monitor 4–9 bàn,
  worker 4–7, bản bắt). Sáu lần trong ngày, lần nào cũng 7 s – 3 phút sau một lần đổi `seed.json` (relogin Sunwin); vài lần đổi seed
  không kéo theo. Cách hiểu: nhiều socket trên một phiên thì an toàn, nhưng mỗi tài khoản chỉ MỘT phiên sống — lần get-token đầu tiên
  trên seed mới (của bất kỳ tiến trình nào) mở phiên mới và đá phiên cũ. Không mất kết quả: feed nối lại token mới, khung 100 bù các
  ván đã qua; mất tối đa ~5 s pha cược nếu rơi giữa pha. `C5FeedClient` ghi lần rớt này bằng tên riêng, MỘT lần
  ("token conflict (415) …"), không ghi "receive failed" — đếm dòng đó cạnh giờ promote seed để tách khỏi lỗi mạng thật (live-core-14).
- **C5 cũng câm được:** monitor, 2026-11-12 07:47 — bàn 327 sau một lần nối lại thoáng qua: socket mở, 0 khung game trong hơn 4 phút,
  0 lỗi, khi worker đang tắt (không phải giành socket).
- **Chốt im lặng cũ không bắt được câm:** cả `SunwinFeedClient` (`DataSilenceLimit` 50 s) lẫn `C5FeedClient` (`SilenceLimit` 20 s) đóng
  dấu khi nhận BẤT KỲ khung nào. Đã đo: monitor chạy chính hai lớp này mà không tự nối lại ⇒ socket câm vẫn nhận khung không phải game
  (Sunwin: suy luận, chưa bắt gói, là khung trả lời keep-alive opcode 7; C5: 102/103/106/114).
- **Chốt mới (b), nhánh `fix/live-feed-silence`:** giữ nguyên đồng hồ cũ (bắt nhanh socket chết); thêm đồng hồ thứ hai chỉ đóng dấu
  bằng khung mà gương ván dựng từ đó — Sunwin 1950/1955/1956, C5 100/101/104 (không 1957, 1967, keep-alive, 102/103/106/114). Hạn
  (`GameSilence`): **180 s** (dài hơn cả một ván của mọi bàn), **nhân đôi** sau mỗi kết nối liên tiếp bị bỏ vì câm mà không có ván nào
  chảy, trần **15 phút**, về lại 180 s ngay khi một ván chảy (1955/1956; 101/104 — khung trạng thái đầu 1950/100 đến ở mọi lần nối nên
  không tính). Vì sao giãn dần: từ trong một socket, "bàn nghỉ ở nguồn" và "socket câm" trông y hệt (bàn 321 nghỉ ~3 phút lúc
  08:03:25–08:06, cả hai bên cùng đứng) — mỗi bàn C5 một socket riêng nên không so được với bàn khác; giãn dần để một lần nghỉ dài chỉ
  tốn vài lần nối lại (mỗi lần một get-token, bị upstream giới hạn tần suất), không phải một lần mỗi 3 phút.
- **Quyết định (Q13 = A):** worker là bên **duy nhất** giữ socket Sunwin 305/306 của seed; thẻ 305/306 trên dashboard đọc lại
  `game.live_round`. Không thêm tài khoản thứ hai.
- **Ràng buộc vận hành:** không ai được mở live tài khoản Sunwin của seed ở chỗ khác (trình duyệt, công cụ) — làm vậy là câm worker. Khi
  chuyện đó vẫn xảy ra, chốt (b) phải tự nối lại (và bên kia bị câm — chấp nhận).
- **Công tắc:** `Live:Sunwin:Enabled` (env `Live__Sunwin__Enabled` ← `.env` `LIVE_SUNWIN_ENABLED`), mặc định **tắt** cả trong mã lẫn
  compose; tắt ⇒ worker không đăng ký `SunwinFeedClient`, không mở được socket Sunwin nào (`LiveRegistrationTests`,
  `DeployConsistencyTests`). `Live:Enabled` một mình ⇒ chỉ 7 bàn C5.
- **Thứ tự an toàn (không lúc nào hai bên cùng giữ):** (a) monitor thôi mở socket Sunwin, thẻ 305/306 đọc `game.live_round` qua một vai
  trò DB chỉ-đọc riêng — chuỗi kết nối chỉ nằm trong env VPS, không vào repo hay log (làn game-live làm phía monitor, lõi làm vai trò và
  hợp đồng đọc); (b) chốt im lặng của `SunwinFeedClient` chỉ đóng dấu khi có khung game, kèm đột biến chứng minh nó bắt được socket câm
  và tự nối lại; (c) chỉ sau (a) + (b) mới bật `LIVE_SUNWIN_ENABLED` — monitor chuyển sang đọc DB **trước** (cờ riêng của monitor
  `--sunwin-from-db`, nghĩa thuận, mặc định tắt), worker bật **sau** (thẻ 305/306 đứng vài giây, không bao giờ giành nhau).
- **Trạng thái 2026-11-12:**
  - (b) **LIVE và đã chứng minh trên prod**: `365fad2a` (chủ duyệt, lead deploy). Monitor (game-live) rebuild từ mốc đó. Lúc 11:40:21Z
    `SunwinFeedClient` của monitor (gid 1306) tự nối lại sau 180 s không khung game, rồi feed chảy lại. Cron watchdog tạm của game-live
    không nổ và đã được gỡ (giữ ở `/opt/live-monitor/watchdog-retired/`). Nhánh C5 cùng đồng hồ, chưa gặp lần câm nào trên prod.
  - (a) phía monitor XONG 2026-11-13 (nhánh `game-live/monitor-sunwin-from-db`: `LiveRoundSnapshotReader` + `SunwinDatabaseProvider`;
    một núm `/opt/live-monitor/monitor-db.env` ⇒ `refresh.sh` thêm `--env-file` + `--sunwin-from-db`; runbook ở
    `deploy/live-monitor/README.md`). Còn chờ: lead đặt `LIVE_MONITOR_DB_PASSWORD` (deploy migrator) khi chủ duyệt chuyển, rồi
    game-live ghi `monitor-db.env` và tạo lại monitor.
  - (c) chờ (a).
- **Hợp đồng đọc cho monitor (a), đã thống nhất với làn game-live:** vai trò `live_monitor_reader` (LOGIN, hạ quyền tường minh,
  `CONNECTION LIMIT 3`, chỉ-đọc mặc định, hạn câu lệnh; CHỈ `SELECT game.live_round`); mật khẩu ở `.env` VPS `LIVE_MONITOR_DB_PASSWORD`,
  migrator đặt verifier SCRAM mỗi lần deploy (vắng ⇒ `PASSWORD NULL`, không đăng nhập được); chuỗi kết nối phía monitor trong env
  `LIVE_MONITOR_DB` (tệp mode 600 ở `/opt/live-monitor`). Thẻ = 40 ván mới nhất mỗi gid, MỘT truy vấn `LATERAL … ORDER BY session_id
  DESC LIMIT 40` theo chỉ mục `(game_id, session_id)` (prod: quét lùi khoá chính, 0,12 ms; gương chỉ lớn lên — nén P7b giữ ván
  Dealer — nên không quét cả bảng): ván mới nhất là
  thẻ, 20 ván phase 2 mới nhất là lịch sử, `lastFrameAt` = `max(updated_at)` của lát đó; thẻ đọc DB chết sau 180 s im (không 90 s:
  gương chỉ động lúc mở và lúc có kết quả).
- **Vai trò đã làm (V355 `20261112170200_LiveMonitorReader`, nhánh `fix/live-monitor-reader`):** `LOGIN NOSUPERUSER NOCREATEDB
  NOCREATEROLE NOREPLICATION NOBYPASSRLS NOINHERIT CONNECTION LIMIT 3`; `RESET ALL` rồi `default_transaction_read_only = on`,
  `statement_timeout 2s`, `lock_timeout 1s`, `idle_in_transaction_session_timeout 5s`; không thành viên hai chiều (migration từ chối
  to tiếng); `USAGE ON SCHEMA game` + `SELECT ON game.live_round`, không gì khác. Hàm của `game` mà PUBLIC gọi được đều là hàm
  invoker (chạy bằng quyền của chính vai trò); không hàm `SECURITY DEFINER` nào cấp cho PUBLIC (đo trên prod 12/11: 225 hàm, 0 definer
  cho PUBLIC; `LiveMonitorReaderTests` giữ điều đó). Compose: migrator `Database__LiveMonitorRolePassword: "${LIVE_MONITOR_DB_PASSWORD:-}"`.
  **Cấp mật khẩu (lead, chủ duyệt):** trên VPS `openssl rand -hex 24` (hex: không có `$` để Compose nội suy), ghi
  `LIVE_MONITOR_DB_PASSWORD=<giá trị>` vào `/opt/platform-env/.env` và cùng giá trị vào chuỗi `LIVE_MONITOR_DB` của monitor, rồi chạy
  migrator (deploy) — không in giá trị ra màn hình hay log.

## 5. C2 — Đường tiền chung (CLAUDE.md §3 đủ 21 quy tắc, §3.3)

### 5.1 Bảng (V356 `20261112171000_LiveMoney`)

| Bảng | Cột chính | Ràng buộc |
|---|---|---|
| `game.live_bet_round` (ván của ta) | `id bigint identity`, `game_id smallint`, `session_id bigint`, `status smallint`, `opens_at`, `closes_at` (giờ khoá của ta, đồng hồ DB, cố định từ lúc mở), `closed_at`, `settled_at`, `voided_at`, `void_reason smallint`, `result_raw` (chép lúc quyết toán), `rake_bp` (phế lúc quyết toán, C2.6) | `UNIQUE (game_id, session_id)`; FK `(game_id, session_id)` → `game.live_round`; CHECK thời điểm theo trạng thái; `result_raw IS NOT NULL ⇔ status = 3`; chỉ mục duy nhất từng phần "một ván `status = 1` mỗi game" |
| `game.live_bet_player` (vị thế một người trong ván) | `round_id`, `player_id`, `stake`, `returned` (NULL tới lúc quyết toán), `rake` | PK `(round_id, player_id)`; `returned`/`rake` ghi đúng một lần lúc quyết toán (trigger khẳng định) |
| `game.live_bet` (một dòng mỗi cửa của một lệnh) | `id`, `round_id`, `player_id`, `request_id uuid` (host sinh), `gate smallint`, `amount bigint > 0`, `placed_at` (giờ bắt đầu giao dịch của lô, `now()`) | `UNIQUE (request_id, gate)`; FK tới vị thế; trigger mức câu lệnh: ván phải đang mở (đọc lại `FOR SHARE`, kiểu Keno GAM03) |

Quyền: `platform_app` INSERT/UPDATE theo cột, SELECT; không DELETE (nén P7b xoá qua hàm definer). 9 dòng `game.lease` và 9 công
tắc ĐÓNG (`game.game_switch`) chèn ở đây (mẫu `V240_keno.sql:368`, `V340_banca.sql:321-322`).

### 5.2 Trạng thái và chuyển trạng thái

`1 mở → 2 khoá → 3 đã quyết toán` · `2 khoá → 5 đóng băng chờ hoàn → 4 đã huỷ-hoàn`. Trigger khẳng định chỉ cho đúng bốn bước đó;
`closes_at` không đổi sau khi mở; `result_raw` chỉ ghi ở 2 → 3. Mọi bước là `UPDATE … WHERE id = … AND status = <cũ> AND
<lease còn giữ>` trong cùng giao dịch với tiền, kiểm số dòng = 1 (CLAUDE.md §3 quy tắc 18).

### 5.3 Cửa sổ nhận cược (Q2)

- Người lái tạo ván của ta khi thấy `live_round.phase = 1` và tính một lần, trên đồng hồ DB:
  `closes_at = LEAST(bet_close_at, first_seen_at + time_bet giây) − biên khoá`. `LEAST` chống lệch đồng hồ upstream (Sunwin gửi epoch
  của họ) lẫn feed thấy ván muộn.
- Ván mở muộn: còn dưới **cửa sổ tối thiểu** lúc tạo ⇒ không tạo ván của ta (ván chỉ để xem). Ván chỉ có phase 2 (lịch sử bù) không
  bao giờ có ván của ta.
- **Hạn Dealer hỏng thì đóng** (2026-12-14, `docs/cong/THIET-KE-LIVE-DOI-B.md` §4 L2e): `LEAST` bỏ qua NULL, nên ván có `bet_close_at`
  null từng được cược tới `first_seen_at + time_bet` dù `time_bet` ghi đơn vị gì (ms ⇒ ~13 giờ). Không tạo ván của ta, và không nhận
  cược trên ván của ta, khi ván Dealer có `bet_close_at` null hoặc `time_bet` > `LiveBetStore.MostTimeBetSeconds` (600 s: cửa dài nhất
  một bên ghi của ta ghi được, `LiveFakeFeed.MostTime`; nguồn thật đo được ≤ 35 s; cửa ≥ 1 s ghi bằng ms là ≥ 1000). `time_bet` null
  (Volta: hạn là giờ đá) vẫn được.
- **Khoá cấu hình, không ghi cứng (chủ dự án 2026-11-12):** `Live:Betting:CloseMargin` (mặc định 3 s), `Live:Betting:LeastWindow`
  (5 s), `Live:Betting:VoidAfter` (10 phút), đè theo gid ở `Live:Betting:Games:<gid>:*`. Đổi bằng `.env` + tạo lại container, không
  deploy mã. Mỗi ván chép giờ khoá của nó lúc tạo ⇒ hai host khác cấu hình (lúc đổi màu) không làm lệch ván nào. Đọc cấu hình hỏng
  (biên âm, cửa sổ ≤ biên…) ⇒ host chết lúc khởi động (phanh hỏng thì đóng).
- Lệnh cược được nhận khi, trong giao dịch của lô: ván của ta `status = 1 AND clock_timestamp() < closes_at` (`FOR SHARE`) **và**
  `live_round.phase = 1` với hạn Dealer lành (ý trên) (`FOR SHARE`) ⇒ không bao giờ nhận khi đã có phase 2; bước khoá (`FOR UPDATE`) chờ mọi lô đang giữ khoá chia sẻ.
- Client: `timeBetCountdown` = giờ khoá upstream − bây giờ (khớp đồng hồ trên video), `stopBetSecond` = biên ⇒ "Ngưng đặt cược" hiện
  đúng lúc ta khoá (TX đọc `stopBetSecond`, mặc định 3: `TaiXiuLiveStreamController.ts:260`).

### 5.4 Lô cược

- `LiveBetWriter` (GameHost, mỗi host một cái, khuôn `KenoBetWriter`): một lô đang bay, ≤ 256 lệnh/lô, chỉ lệnh cùng ván chung lô;
  mã lô `{Guid tiến trình}:{n}`; khoá sổ cái **`live:bet:{round_id}:{lô}`**, loại `Bet`, tham chiếu `(32, round_id)`; ý định liệt kê
  mọi dòng sẽ ghi (`request_id:login:player:gate=amount…`).
- Lệnh không có mã yêu cầu của client (Sunwin `1952 {b,eid,sid}`, `1953 {bs[],sid}` — `TaiXiuLiveStreamNetwordHandler.ts:210-243`) ⇒
  host sinh `request_id` mỗi khung nhận; một lệnh nhiều cửa (cược lại) nhận trọn hoặc từ chối trọn. Gửi lại do client nối lại = lệnh
  mới (đúng hành vi gốc). Lô gửi lại do lỗi đường truyền dùng **cùng khoá** (writer giữ khoá, hỏi số phận lô trước mỗi lần gửi lại).
- Trong giao dịch: khoá tài khoản chính của người cược + ký quỹ ván (tăng dần); xét nhận thuần `LiveBetAdmission` (số dư chạy dưới
  khoá, giới hạn của luật, cửa loại trừ); không lệnh nào được nhận ⇒ cuộn lại, sổ cái không ghi gì.
- Trả lời client **chỉ sau COMMIT**: nhận (tổng của người đó trên từng cửa + số dư sau, đọc dưới khoá) · đã nhận · từ chối (lý do) ·
  bận · không rõ (không gửi gì; client hỏi lại trạng thái, trả từ DB).

### 5.5 Quyết toán — một giao dịch mỗi ván

- Điều kiện: ván của ta `status = 2` và `live_round.phase = 2`; người lái đọc danh sách người chơi ngoài giao dịch để khoá, trong
  giao dịch đọc lại — thiếu người ⇒ dừng, lượt sau làm lại (khuôn Keno `LockListOutdated`).
- Khoá `live:settle:{round_id}`, loại `Settle`; ý định có `result_raw` (kết quả "khác" khi gửi lại ⇒ `IdempotencyConflict`, không
  im lặng). Khoá: ký quỹ, tài khoản chính của mọi người cược, `HouseCapital` (+ `HouseRake` nếu có phế).
- Trong giao dịch: (1) chuyển 2 → 3 có điều kiện, chép `result_raw` **từ dòng `live_round` đọc `FOR SHARE`**; (2) phanh: số dư ký
  quỹ = Σ `stake` ⇒ khác thì `LiveEscrowMismatchException`, ván đứng lại, đối soát kêu; (3) luật thuần
  `LiveSettlement.Settle(rules, result_raw, bets)`: mỗi dòng cược trả `⌊amount × returnBp / 10 000⌋`, phế (nếu có)
  `⌊(trả − cược) × rakeBp / 10 000⌋` trên phần thắng; (4) ghi `returned`, `rake` mỗi người; (5) bút toán: ký quỹ −Σ cược, người
  chơi +(trả − phế), `HouseRake` +phế, `HouseCapital` ± phần còn lại — tổng 0, không đồng nào bốc hơi (phần làm tròn ở lại nhà cái).
- Ván không ai cược: 2 → 3 không tiền (`NOT EXISTS` vị thế).

### 5.6 Huỷ-hoàn

| Khi | Bước |
|---|---|
| Khoá rồi mà quá **hạn huỷ-hoàn** (đề xuất 10 phút sau `closes_at`, Q3) không có phase 2 | 2 → 5 không tiền, cùng câu lệnh có `NOT EXISTS phase 2` |
| Phase 2 ghi nhận TRƯỚC giờ khoá của ta (`result_recorded_at < closes_at`: upstream khoá sớm, có thể đã lộ kết quả khi ta còn nhận) | 2 → 5 |
| `result_raw` mà luật của game không đọc được — **hoặc đọc được mà không định giá nổi cược ván đang giữ** (cửa không có tỷ lệ, tỷ lệ
  ngoài khoảng, tiền trả vượt 2^53 − 1, chuỗi dài hơn 512, luật ném lỗi — `LiveSettlement.TrySettle`, C2.6) | 2 → 5 (`UnreadableResult`) |

5 → 4: khoá `live:void:{round_id}`, loại `VoidRefund`, mỗi người +stake, cùng phanh ký quỹ. Kết quả tới sau khi đã đóng băng/hoàn ⇒
không trả (quyết toán đòi `status = 2`). Kết quả "khác" sau khi đã quyết toán ⇒ feed giữ bản đầu (V353), chỉ ghi
`game.live_round_conflict`. Công tắc đóng giữa ván không huỷ ván (giống mọi game: `V012` — công tắc chỉ chặn mở ván mới).

**Soi đối kháng C2.6:** trước đó một ván mà luật đọc được kết quả nhưng không định giá nổi cược nó giữ (vd. `Returns` quên một cửa)
không bao giờ rời trạng thái 2 — quyết toán ném lỗi mỗi lượt, đóng băng "không đọc được" thì từ chối vì kết quả đọc được — và **chặn cả
game** (lượt của người lái dừng ở ván đó, không ván nào khác khoá / quyết toán / hoàn, không ván mới nào mở). Nay: kho xét "quyết toán được
không" bằng `TrySettle` trên chính các cược đã lưu (bất biến từ lúc khoá) ở cả ba chỗ — phân loại (`ReadDueAsync`), trước quyết toán,
và lúc đóng băng `UnreadableResult` — nên ván đó được hoàn; người lái bắt lỗi **từng bước** (lỗi một ván không chặn các ván khác và lần mở
ván kế; bước hỏng được làm lại lượt sau, cùng khoá, cùng điều kiện trạng thái). Còn lại: một quyết toán hỏng ở lúc ghi sổ (vd. ví người
thắng vượt 2^53 − 1) giờ bị cô lập nhưng vẫn đứng — đối soát `LivestreamGameKeepsItsSchedule` gọi tên sau 1 giờ; **chưa có lệnh huỷ-hoàn
tay** cho ván Live (đề xuất `live-void <round>` như `chan-void`, việc sau).
**Đã làm (C3, chủ duyệt 2026-11-12):** lệnh worker `live-void --round <id> --by <ai> --note <vì sao>` →
`LiveBetStore.VoidByOperatorAsync`.
- Ván mở / khoá / đóng băng: đóng băng (1|2 → 5, lý do 4 = người vận hành; ván đã đóng băng giữ lý do cũ) và hoàn (5 → 4) trong MỘT
  giao dịch sổ cái khoá `live:operator-void:{round}`, có phanh ký quỹ.
- Không cần lease: điều kiện trạng thái quyết giữa người vận hành và người lái, ai đi trước người đó thắng.
- V358 (`20261112173000`) cho CHECK nhận lý do 4.
- Thoát 0 đã huỷ; 3 không trong ván hoặc ký quỹ lệch; 4 không chạy được hoặc người chơi đổi lúc đọc (chạy lại, cùng khoá).
- Gửi lại sau lần huỷ có kết quả không rõ ⇒ đọc là đã huỷ: lý do 4, hoặc giao dịch đã có dưới khoá `live:operator-void:{round}`. Lệnh in
  trạng thái và lý do thật. Đối soát sạch sau mọi loại huỷ (`LiveOperatorVoidTests`).

### 5.7 Người lái

- Một `LiveRoundDriver` mỗi gid trên mọi GameHost; một host giữ `game.lease` của gid đó (thời hạn 10 s, gia hạn 2 s, tự rào 6 s —
  khuôn `RoundDriver.cs:17-20`); mọi bước rào bằng epoch. Bước: tạo ván (công tắc mở) · khoá · quyết toán · đóng băng · hoàn.
- **Đánh thức (Q5):** feed ở worker ghi phase 1/2 xong (đã COMMIT) thì phát `live.round` lên bus cụm (`pg_notify` trong giao dịch
  riêng, kiểu `TransactionalNotify`; không bao giờ trong giao dịch tiền) ⇒ người lái giữ lease dậy ngay; host quyết toán xong (sau
  COMMIT) phát `live.settled` ⇒ người nhìn ván của mọi host dậy ngay. Bus "nhanh, không bao giờ đúng" (`IClusterBus.cs:6-28`) ⇒ vẫn
  **quét dự phòng** mỗi 1 s (người lái) và 250 ms (người nhìn ván): mất báo thức chỉ chậm, không sai.
- Khoá muộn vô hại (lệnh cược đã bị kiểm `clock_timestamp() < closes_at`) ⇒ không cần "lỡ giờ khoá thì huỷ" như Keno (Keno rút kết
  quả lúc khoá; ta thì không).
- SIGTERM: trao lease, không huỷ ván (DB là sự thật, host sau làm tiếp). `game-probe` đọc lease khi game mở (`game-probe.sh:64-108`).
- **C2.6:** mỗi bước của lượt nằm trong `try` riêng (`Log.StepFailed`, có tiết lưu) — một ván hỏng không giữ các ván khác của game.
- **Đã làm (C2.4):** `LiveRoundDrivers` dựng một `LiveRoundDriver` cho mỗi game ĐÃ có luật trong `ILiveRulesCatalog` (chưa làn nào
  thêm luật ⇒ không driver nào chạy; công tắc từng game vẫn chặn việc mở ván). Driver lấy `LeaseTiming.Production` của Tài Xỉu, chạy
  hai vòng (bước + giữ lease), có tự rào và `GiveUp`; lượt = `ReadDueAsync` rồi `OpenNextAsync`, có việc thì lượt kế chạy ngay, không
  thì quét lại sau 1 s. `Wake()` cắt ngắn lần chờ; khi đang chạy lượt thì đánh thức được giữ cho lần chờ sau, không bao giờ mất.
  **Chưa nối bus:** feed ở worker chưa phát `live.round`, nên hiện chỉ có đường quét 1 s, là đường luôn đúng; độ trễ ≤ 1 s, và
  `LeastWindow` lo ván mở muộn. Nối bus cùng `live.settled` và `LiveRoundWatch` ở C3, cùng bên dùng chúng (vỏ giao thức).

### 5.8 Sau COMMIT

Sổ cái ghi outbox trong giao dịch; `LedgerBalancePublisher` đẩy `player.balance` lên bus (`LedgerBalancePublisher.cs:33-55`).
`LiveRoundWatch` mỗi host đọc DB 250 ms và chỉ kể điều DB đã giữ; host quyết toán không mở kết nối thứ hai sau COMMIT, chỉ xếp khung.

### 5.9 Đối soát (tiền tố `Livestream`: `…LiveRound…` đã mang nghĩa "ván chưa kết" của Tài Xỉu, Sicbo… — `ReconciliationReport.cs:39, 136`)

| Kiểm | Loại |
|---|---|
| `LivestreamEndedRoundEscrowIsEmpty` — ván 3/4 có ký quỹ 0 | sổ |
| `LivestreamOpenRoundEscrowHoldsItsBets` — ván 1/2/5: ký quỹ = Σ cược = Σ `stake` vị thế | sổ |
| `LivestreamRoundPaidEachPlayerItsReturn` — (thêm khi làm, khuôn `KenoRoundPaidSql`) sổ cái trừ ví chính đúng `stake`, trả đúng `returned` (ván 3) / `stake` (ván 4) / chưa gì (ván chưa kết); và (C2.6) cược của mỗi người cộng lại đúng `stake` của vị thế ở **mọi** trạng thái — hoàn tiền trả theo vị thế, không theo cược | sổ |
| `LivestreamRoundPaidAsItsResultSays` — C#, gọi luật thuần trên `result_raw` đã lưu với **`rake_bp` đã lưu** (C2.6: đổi phế về sau không thành vi phạm — trước đó bật phế là đỏ mọi ván 2 ngày qua và chặn nén P7b) (cửa sổ 2 ngày, khuôn `CollectKenoResettledAsync`); game không có luật / kết quả không đọc được / cược không định giá nổi cũng là vi phạm, không bao giờ làm hỏng cả lượt đối soát | sổ |
| `LivestreamRoundSettledOnTheDealersResult` — `live_bet_round.result_raw` = `live_round.result_raw`, và (C2.6) kết quả đó ghi **lúc hoặc sau** giờ khoá của ta (ghi trước ⇒ phải huỷ-hoàn, không bao giờ trả) | sổ |
| `LivestreamRoundRakeIsBooked` — (C2.6) phế các vị thế ghi = tiền giao dịch của ván ghi CÓ vào tài khoản phế, và không giao dịch nào của ván ghi NỢ nó (phế vào vốn nhà cái, hay trả người thắng bằng tiền phế, đều bị gọi tên) | sổ |
| `LivestreamRoundMovesOnlyItsOwn` — giao dịch RK 32 chỉ chạm ký quỹ của ván, ví chính người cược ván đó, `HouseCapital`, `HouseRake`; loại 20/21/22 | sổ |
| `LivestreamBetsTakenWhileOpen` — mọi `opens_at ≤ placed_at < closes_at` và `< result_recorded_at`; `placed_at` = giờ BẮT ĐẦU giao dịch của lô (`now()`, V356), luôn trước lúc lô đọc thấy ván mở — giờ câu INSERT thì có thể qua giờ khoá với lô mà bước khoá đã chờ đúng | sổ |
| `LivestreamGameKeepsItsSchedule` — ván mở quá giờ khoá + 60 s; ván 2/5 chưa kết 1 giờ sau giờ khoá | vận hành |
| `LivestreamTipAccountMovesOnlyByTips` — (live-core-3) mọi bút toán trên AK 74 nằm trong một chuyển khoản RK 33 hai bút toán, ghi CÓ đúng số một ví chính trả | sổ |
| `LivestreamTipMovedWhatItsTipSays` — (live-core-3) mỗi giao dịch RK 33 đúng dòng `live_tip` của nó (ví chính người tip −x, AK 74 +x), và mỗi dòng tip có giao dịch | sổ |

Chỗ dùng chung phải vào: `RoundOrphansSql`, `OrphanEscrowNoticeSql`, `ClosedSwitchSql`, `IsOperational`, `ReconciliationTimingTests`.
`VoidAfter` có trần 30 phút (`LiveRoundTiming.MostVoidAfter`, C2.6): ván đóng chờ kết quả đúng hạn không bao giờ bị kiểm lịch (1 giờ) gọi
là kẹt.
**Đã làm (C2.5a):** cả 8 kiểm (`LedgerReconciler.Live.cs`) + các chỗ dùng chung (tên `'Live'` trong chi tiết, giao dịch RK 32 và ký
quỹ AK 73 mồ côi, thông báo ký quỹ rỗng). `ReconciliationTimingTests` tự suy từ enum nên không phải sửa. Luật để quyết toán lại đi vào
`LedgerReconciler` qua tham số cuối `ILiveRulesCatalog? liveRules` (vắng ⇒ sổ luật của các làn). `LivestreamReconciliationTests`: một
lượt sạch trên ván thật, rồi mỗi kiểm gọi đúng tập ván bị gieo lỗi theo cách của nó.

### 5.10 Nén P7b (V357 `LiveCompaction`)

Dựng lại cả năm hàm trên bản có dấu EF cao nhất lúc viết: `ledger.compact_rounds` từ **V345** (`20261107185000`), bốn hàm kia từ
**V341** (`20261107181000`) — so lại lúc gộp (CLAUDE.md quy tắc chuỗi: V341:15-21). Thêm nhánh RK 32 / AK 73 ở mọi chỗ (CASE ký quỹ,
hợp bảng ván, `game_rows`, thứ tự xoá con, `round_positions`, `compactable_rounds`, `overdue_rounds`, `sweep_orphan_escrows`,
`ck_compaction_batch_kind`), `LedgerCompactor.Kinds` thêm `(LiveRound, "live")`.

**Đã làm (C2.5b, V357 `20261112172000_LiveCompaction`):**
- Năm hàm chép nguyên từ V341 / V345 bằng một bộ sinh có mốc chèn (mỗi mốc phải gặp đúng một lần); so từng hàm với nguồn: chỉ khác
  ở các dòng nhánh Live. Trên nhánh gốc của làn (origin/main `4bead235`) không nhánh nào khác dựng lại chuỗi này.
- Vị thế của ván Live: ván 3 — `staked` = `stake`, ròng = `returned − stake` (`returned` đã trừ phế), `rake` = phế người chơi chịu; ván 4
  — `stake` về nguyên. Giữ ván mới nhất của mỗi game (`max(id)`, như Chắn). Xoá: cược → vị thế → ván. **Ván Dealer
  (`game.live_round`) ở lại**: không phải tiền, lịch sử bàn đọc nó.
- Chỉ mục mới `ix_live_bet_round_ended` (biểu thức `coalesce(settled_at, voided_at)`, như mọi bảng ván khác) cho thống kê theo ngày.
- Quyền: `ledger_compactor` đọc + xoá đúng các cột năm hàm đọc; `admin_board_reader` đọc cột tiền của ván và vị thế — các trang admin
  gọi `report.player_lifetime` (cả hợp của mọi game) dưới vai trò này, **thiếu một cột là mọi trang admin có cột lãi lỗ hỏng**.
  Không vai trò nào đọc `login_id`, `result_raw`, `live_round_conflict`.
- **Cạm bẫy của khuôn:** nhánh `ELSE` của `compact_rounds` là của game bài (đếm và xoá `game.card_round*` theo id). Quên một nhánh
  `ELSIF p_reference_kind = 32` là nó xoá ván bài trùng id. Cả hai chỗ (đếm dòng, xoá ván) đều có nhánh Live riêng.
- **Kiểm:** `LiveCompactionTests` 2/2 — 4 ván (quyết toán có phế, hoàn, quyết toán không ai cược, mới nhất) qua 40 ngày: nén 3 ván, 5
  giao dịch, đúng số bút toán đếm trước, 3 ván / 3 vị thế / 4 dòng cược; không số dư nào đổi, thống kê trọn đời giữ nguyên (và đúng
  từng cột: phế 475 và 200); ván mới nhất + ký quỹ của nó ở lại; 4 ván Dealer ở lại; sổ sạch sau nén. Vai trò: đúng cột, không thừa, và
  `report.round_positions` chạy được dưới từng vai trò. Cùng `LiveMigrationTests`, `CompactionGuardTests`, `LedgerCompactionTests`
  (danh sách loại thêm loại 32), `BanCaCompactionTests`, `XengCompactionTests`, `ChanCompactionTests`: 43/43.
- **Đột biến (ĐỎ, khôi phục, sha256 khớp):** M20 bỏ nhánh Live của `round_positions` ⇒ 2 bài đỏ; M21 bỏ quyền của
  `admin_board_reader` trên vị thế ⇒ bài vai trò đỏ; M22 bỏ AK 73 khỏi `compact_rounds` ⇒ ký quỹ ván đã nén còn sót, phép kiểm chung
  `NoRoundTransactionOutlivesItsRound` (C2.5a) gọi tên chúng, lượt nén không "xong".

### 5.11 Lịch sử hồ sơ

`RoundRef.IsRound` nhận 32; `HistoryRounds.LiveAsync` (khuôn Keno); mã theo gid: LT 305 · LX 306 · LB 323 · LD 321 · LJ 329 ·
LK 327 · LC 322 · LR 320 · LA 324 (không trùng mã nào đang có); chữ cửa/kết quả lấy từ luật của game (§5.12).

**Đã làm (C2.5c):** `RoundRef.IsRound` nhận 32; `HistoryRounds.LiveAsync` đọc ván đã quyết toán (3) — cược cộng theo cửa, kết quả
`result_raw` — rồi nói bằng `ILiveRules.GateWords` / `ResultWords` của game; số ván là **số ván Dealer** (`session_id`, số người chơi
thấy trên bàn); ván hoàn và ván chưa kết không thành dòng. Luật vào `GameHistory` qua tham số cuối `ILiveRulesCatalog? liveRules`
(vắng ⇒ sổ luật của các làn); game chưa có luật vẫn có dòng ("Cửa N", chuỗi kết quả lưu). Tên "Dịch Vụ" (`HistoryWords.ServiceOf`):
client chỉ đặt tên cho 306 (`available-games.json:20`, "Xóc Dĩa Livestream"). **Bộ tên chủ dự án chốt 2026-11-12** (đổi lại bộ
đề xuất đã duyệt trước đó cùng ngày): 305 Tài Xỉu Live · 306 Xóc Đĩa Live · 320 Rồng Hổ Live · 321 Xóc Đĩa Techplay · 322 Sicbo Live ·
323 Bầu Cua Live · 324 Baccarat Live · 327 Tài Xỉu Jackpot · 329 Xóc Đĩa Jackpot — "Live" thay mọi "Livestream", 321 (C5) là
"Techplay" để không đọc thành 306, cách viết "Xóc Đĩa" cho cả ba game Xóc Đĩa Live (lead đồng bộ 329). Chủ chốt thêm cùng ngày: hai game Xóc Đĩa không
phải Live cũng viết "Xóc Đĩa" (14 "Xóc Đĩa Tứ Linh", 9 "Xóc Đĩa"; trước là "Xóc Dĩa…"). Kiểm: `LiveHistoryTests` 1/1 (dòng đúng từng chữ, có phế; ván hoàn
và ván mở không thành dòng; không luật vẫn có dòng); cùng `GameHistoryTests`, `KenoHistoryTests`, `ChanHistoryTests`: 56/56. Đột biến
M23 bỏ 32 khỏi `RoundRef.IsRound` ⇒ đỏ (không dòng nào).

### 5.12 `ILiveRules` — giao diện làn game cài

Đặt ở **`Platform.Core/Live/`**: dự án luật thuần chỉ được tham chiếu `Platform.Core` (`DependencyRulesTests.cs:89-101`), mà luật bản
Live nằm trong họ (`Games.TaiXiu/Live/…`) ⇒ giao diện phải ở Core. Danh mục `LiveRulesCatalog.Of(gid)` ở Infrastructure (GameHost và
đối soát của worker cùng dùng; mỗi làn thêm một dòng).

```csharp
public interface ILiveRules
{
    short GameId { get; }
    IReadOnlyList<short> Gates { get; }                         // mã cửa lưu trong live_bet.gate
    LiveStakeLimits Limits { get; }                             // ít nhất / nhiều nhất mỗi cửa / mỗi ván
    IReadOnlyList<IReadOnlyList<short>> ExclusiveGates { get; }  // cửa một người không được cược cùng ván (rỗng: không có)
    IReadOnlyDictionary<short, int>? Returns(string resultRaw);  // phần vạn trả mỗi cửa (gồm vốn); null = không đọc được ⇒ huỷ-hoàn
    int RakeBp { get; }                                         // phế trên phần thắng, phần vạn (0: không phế)
    string GateWords(short gate);                               // chữ cho lịch sử hồ sơ
    string ResultWords(string resultRaw);
}
```

Lõi kèm `LiveSettlement` và `LiveBetAdmission` thuần ở cùng chỗ; một luật giả tối thiểu (`FakeLiveRules`, chỉ trong test) chứng
minh vỏ chạy.

### 5.13 Tip (live-core-3; chủ duyệt 2026-11-13)

- **Một giao dịch một tip** (`LiveTipStore.TipAsync`, V385; khuôn `SlotSpinStore`):
  - chuyển khoản ví chính người tip → AK 74 `LiveTips` (của nhà cái, singleton id 8000000000000074, không âm, một cho 9 game), tham
    chiếu RK 33 = id `game.live_tip`;
  - `PostWithinLockedAsync` khoá ví chính rồi AK 74 (id tăng dần: singleton luôn sau cùng);
  - trong giao dịch: login còn sống, công tắc game mở, số dư đọc dưới khoá ≥ tiền, rồi dòng `live_tip` và dòng tip của chat
    (`game.live_chat` kind 2).
- **Chống trùng:** khoá `live:tip:<request_id>`, request id do host sinh mỗi khung; ý định ghi đủ mọi giá trị. Gửi lại cùng lệnh ⇒ đọc
  lại đúng giao dịch cũ (bút toán gốc, số dư gốc); cùng khoá khác nội dung ⇒ `IdempotencyConflictException`.
- **Bàn tip** (`ILiveBetDesk.TipAsync`): 3 lần cùng lệnh khi kết quả không rõ hoặc DB không sẵn (khuôn `SlotCommands.SpinAsync`); một
  tip đang bay mỗi người trên host (lần thứ hai ⇒ Busy); sau COMMIT chỉ đánh thức bơm chat (không ném, không chờ, không xin kết nối
  thứ hai — bài học P1).
- **Phanh:** 20.000.000 xu một tip (CHECK V385 + mã), quà lớn nhất mọi trang. Làn xét đúng giá trị quà của trang mình.
- **Không nén P7b:** giao dịch lẻ như chuyển két (THIET-KE-P7B, "không bao giờ nén"); `live_tip` giữ mãi; nén là dựng lại V357.
- **Top người tip:** `ReadTopTippersAsync` theo ngày nghiệp vụ (`BusinessCalendar`), bỏ tài khoản thử (chủ chốt 2026-11-13).
- **Đối soát:** §5.9 (hai kiểm sổ). AK 74 là một dòng nóng (mỗi tip giữ khoá tới COMMIT): lượng tip nhỏ, chấp nhận; bài 20 người × 3 tip
  cùng lúc chứng minh không deadlock.

### 5.14 Hũ Live 305/306 — live-core-4 (✅ ĐÃ LÀM trên `game/live-core`, chưa gộp, chưa deploy)

**Chủ trả lời 13/11** (qua hộp chọn của lead, nguyên văn): Q-J1 = **F1** "Nhà cái nạp đúng số cần" ("Không trần: mỗi lần nổ nhà cái nạp đúng
số phải trả, bao nhiêu cũng trả đủ"); Q-J2 "Trả theo tỉ lệ số quỹ có"; Q-J3..Q-J6 "Duyệt cả 4" (số hũ lúc mở; chia tổng đúng bằng hũ; ván
ta huỷ-hoàn ⇒ không trả; không ghi được cược khách ⇒ không trả tự động, ghi + báo).

**Đã làm — khác plan dưới ở các điểm in đậm:**
- **Không có AK 75.** `LedgerCommand.Create` gộp bút toán theo tài khoản và bỏ phần ròng 0 (`LedgerCommand.cs:5-6`): "nhà cái → AK 75 →
  ví" trong MỘT giao dịch tự thành "nhà cái → ví", AK 75 không bao giờ hiện ra. Nên: MỘT chuyển khoản `HouseCapital` (AK 31) −Σ → ví
  chính từng người thật +phần, RK 34 `LiveJackpotPop` (tham chiếu = id ván ta), khoá `live:jackpot:<ván ta>` — đúng khuôn hũ bản 2
  (`JackpotStore.PayWalletSharesAsync`). AK 75 trả về dự phòng. Lead đồng ý 13/11.
- **Q-J2 không có ca nào:** với F1 nhà cái nạp đúng số cần trong CÙNG giao dịch trả, quỹ không bao giờ thiếu; lệnh nạp lỗi thì cả giao dịch
  rollback và quyết lại cùng khoá. Không viết nhánh "trả theo tỉ lệ" (mã chết) — không phải sót. Cần lại khi chủ chuyển sang quỹ có mức (F2).
- **Feed** (V388, bước 1): `game.live_round` thêm `jackpot_amount` (1955), `jackpot_amount_at_result` + `jackpot_accumulation` (1956);
  `jackpot_raw` ghi sớm từ 1962. Mỗi ô ghi MỘT lần, chỉ khi ván Dealer còn mở; quyết toán giữ `jackpot_raw` của 1962 (`COALESCE`); trigger
  V353 thay bằng bản canh cả các ô hũ, ở cả hai pha. Ván chưa thấy mở thì không tạo dòng. `totalBetJackpotAmount` luôn 0 (của tài khoản
  mồi): **không lưu**. `ILiveRoundStore.RecordJackpotAsync` có thân mặc định (kho của live-monitor biên dịch nguyên).
- **Cược khách lúc khoá** (V389): làn đăng ký `ILiveShownStakes` (`AtClose(sessionId)`, trong bộ nhớ, không I/O); người lái gọi nó TRONG giao
  dịch khoá ván, trước khi ván thành "đã khoá": `game.live_guest_close` (`known`) + `game.live_guest_stake`. Trigger chỉ nhận khi ván còn mở và
  tới giờ khoá ⇒ sau khoá không thêm được. Làn nói `null`, ném lỗi, hay nói điều không hợp lệ (tên rỗng, cửa/tiền ngoài khoảng, id < 0, tổng >
  2^53−1, > 10 000 dòng) ⇒ "không biết" — khoá không bao giờ hỏng vì làn. **Các dòng khách xoá khi quyết lần nổ** (lần nổ giữ phần cần).
- **Quyết lần nổ** (`LiveJackpotStore.DecideAsync`) do người lái gọi TRƯỚC quyết toán và TRƯỚC hoàn tiền; lỗi ⇒ ván đứng tới lượt sau, quyết lại
  cùng khoá. Ván đã quyết toán mà chưa quyết hũ (trước live-core-4) **không bao giờ trả muộn**.
  - Không nổ / không đọc được (`PoppedGates` rỗng hay null, thiếu `jackpot_raw`, cửa không phải của game) ⇒ không ghi gì, thả khách.
  - Phanh, ghi lý do, không trả: ván ta huỷ-hoàn (1) · thiếu số hũ lúc mở hay lúc kết quả, hoặc bằng 0 (2) · hai số lệch (3) · không biết cược
    khách (4, **log cảnh báo** = "báo") · không ai ở cửa nổ (5).
  - Chia: `JackpotShares.Split` trên cược người thật (cộng mọi cửa nổ của một người) + cược khách; khách đánh số `long.MaxValue − id` để
    **hoà phần dư thì người thật được**, không rơi vào khách (đồng rơi vào khách là đồng không ai được trả).
  - Ghi lần nổ + các phần + xoá khách trong CHÍNH giao dịch sổ cái khi có người thật được trả; giao dịch thường khi không. Một lần nổ đã có (host
    khác quyết, lease chuyển giữa lượt) ⇒ giao dịch tự rollback, không bút toán nào đi (thêm vào khoá ổn định).
- **Bảng** (V389, giữ mãi, RK 34 không bao giờ nén): `game.live_jackpot_pop` (khoá (game, Dealer #), `round_id` UNIQUE, cửa, chuỗi kết quả,
  hũ, `staked`, `paid`, `reason`) và `game.live_jackpot_share` (người thật / khách, tên, cược ở cửa nổ, phần). KHÔNG khoá ngoại tới
  `game.live_bet_round` (P7b xoá nó), treo vào `game.live_round` (không bao giờ nén).
- **Đối soát:** `LivestreamJackpotPopPaidItsShares` (mỗi giao dịch RK 34 là chuyển khoản duy nhất của một lần nổ đã trả: HouseCapital −paid,
  đúng ví từng người +phần, không gì khác; lần nổ đã trả phải có nó), `LivestreamJackpotSharedAsItsAmountSays` (Σ phần = hũ, Σ cược =
  `staked`, phần người thật = `paid`, mỗi phần = sàn hoặc sàn + 1; lần nổ không chia thì không có phần), `LivestreamJackpotPoppedAsItsRulesSay`
  (C#: ván kết thúc trong 2 ngày, số hũ đã biết ⇒ có lần nổ đúng khi luật nói, đúng cửa).
- **Đọc cho làn** (bước 6): `LiveDealerRound.JackpotAmount` (thuộc tính init; 1950/1955), `LiveJackpotStore.ReadPopAsync(gid, Dealer #)`,
  `ReadPopsAsync(gid, bỏ qua, số, số phần mỗi lần)` + tổng số (1963). Khung là của làn: `HUONG-DAN-VIET-GAME-LIVE.md` §2.11.
- Ván giả: `LiveFakeFeed` nhận `LiveFakeJackpot(Amount, Raw, AmountAtResult?, Accumulation)`.

**Sau soát đối kháng (một vòng, agent độc lập đọc commit `78a3ac39`) — đã sửa trong `fef133db`:**
- **H1 — lần nổ đã trả rồi ván bị huỷ** (lệnh `live-void`, freeze). Giờ giao dịch trả hũ đánh dấu `live_bet_round.jackpot_paid` bằng MỘT UPDATE có
  điều kiện (đang khoá, chưa trả, lease còn; quy tắc 18), và V389 thay trigger chuyển trạng thái V356 để cho đúng bước đó. Mọi freeze (người lái,
  người vận hành) đòi `NOT jackpot_paid` ⇒ ván đã trả hũ trên tiền cược của nó thì quyết toán, không bao giờ huỷ. (Kẹt nếu quyết toán hỏng mãi —
  đóng khi hỏng, người vận hành xét.)
- **M1 — lease hết giữa lúc khoá:** khách đã ghi mà ván không khoá ⇒ lần khoá sau vấp khoá chính mãi. Khoá giờ rollback nếu không khoá đủ mọi
  ván đã đọc.
- **M2 — quyết không rào lease, đọc ngoài giao dịch:** giờ rào lease + trạng thái, đọc lại đầu vào (trạng thái, khách đã biết, ký quỹ / vị thế,
  cược) DƯỚI khoá trong chính giao dịch; khác thì quyết lại (tối đa 3 lần).
- **M3 — đối soát không so phần với cược:** thêm `LivestreamJackpotSharesAreItsRoundsBets` (lần nổ đã chia nằm trên ván đang khoá / đã quyết
  toán, `jackpot_paid` khớp `paid`; ván đánh dấu trả phải có lần nổ đã trả; khi cược còn — trước P7b — phần người thật = cược của họ ở cửa nổ).
  Phần khách KHÔNG kiểm được (dòng khách thả khi quyết) — chấp nhận, ghi ở đây.
- **Phanh thêm:** ký quỹ ván không giữ đủ cược (lý do 6) — cùng phanh của quyết toán.
- **L1–L5:** tên khách có ký tự điều khiển / id khách > 2^53−1 ⇒ "không biết"; cắt tên đúng biên surrogate; tổng cược > 2^53−1 ⇒ "không biết";
  luật làn ném lỗi ⇒ không ghi gì; feed bỏ số hũ ngoài khoảng, chuỗi hũ rỗng = không có, ghi hũ lỗi không chặn bảng gương; chỉ 305/306 quyết
  hũ và giữ khách dù làn đăng ký gì; khoá muộn (Dealer đã có hũ / kết quả) ⇒ khách "không biết" (V389 cũng từ chối); lệnh `live-void` và ván đã
  quyết toán / huỷ chưa quyết thì thả khách; kiểm theo luật chỉ đòi lần nổ ở ván ĐÃ QUYẾT TOÁN (ván huỷ chỉ khi đã có lần nổ).
- **Chưa đo, ghi để biết:** "1956 cùng số với 1955" lấy từ các ván KHÔNG nổ. Nếu Sunwin đổi số ở ván nổ, mọi lần nổ thật sẽ rơi vào lý do 3 (đóng khi
  hỏng: không trả) — xem log / bảng `live_jackpot_pop` sau lần nổ thật đầu tiên rồi chỉnh.
- **Trộn phiên bản lúc deploy:** host cũ (chưa có live-core-4) quyết toán ván mà không quyết hũ ⇒ lần nổ đó mất (không trả muộn). Kiểm theo luật
  sẽ gọi tên nếu Sunwin nổ đúng ván ấy.

**Plan đã duyệt** (giữ nguyên để đối chiếu):


Chủ chốt 13/11 ("dùng của riêng ta"): ván nổ đúng lúc Sunwin nổ; chia TRỌN số hũ Sunwin của ván cho người ở cửa nổ của bàn ta. Người ở
cửa nổ là người thật và khách ảo đã hiện. Phần người thật trả qua sổ cái; phần khách chỉ hiện. Cửa nổ THUA ván vẫn được chia.

**Điều đã biết** (đọc client, bản bắt gói cũ, mã của hai làn):
- **Số hũ:** 1955 mang `jackpotAmount`. 1956 cùng ván mang đúng số đó, cộng `jackpotAccumulation` (phần góp của ván) và `jackpotResultRaw`.
  1955 ván sau = số ván trước + phần góp.
  - Số đã thấy từ khoảng 0,4 tới 6,4 tỷ; một lần nổ có thể trả hàng tỷ cho người thật.
  - Chưa bắt được ván nổ nào: chưa biết `isJackpot` nghĩa gì, chưa biết số lúc nổ có khác số lúc mở không.
- **`jackpot_raw`:** khung `1962 {jackpotResultRaw}` tới sau giờ khoá của ta khoảng 5 s, trước 1956 khoảng 14 s.
  - Feed hôm nay chỉ ghi `jackpot_raw` lúc 1956, và bỏ 1962 (`SunwinFeedClient.cs:349`).
  - Lỡ 1956 thì htr nạp lại ghi NULL, và trigger ghi-một-lần (V353) giữ luôn NULL đó.
- **Luật nổ (của làn, thuần):**
  - 305: `PoppingGates(resultRaw, jackpotRaw)` — minislot "X,X" + bàn "XXX" cùng X ⇒ HAI cửa (Tài/Xỉu theo tổng + Chẵn/Lẻ). Hai cửa đó luôn
    thắng ván.
  - 306: `PoppedGate(jackpotRaw)` — 4 viên slot trùng mặt ⇒ MỘT cửa theo mặt; chỉ đọc `jackpot_raw`.
- **Không trả được trong giao dịch quyết toán RK 32:** sẽ đỏ `LivestreamRoundPaidEachPlayerItsReturn` và `LivestreamRoundMovesOnlyItsOwn`;
  nén P7b (`compact_rounds` chỉ nhận loại 20/21/22) và `report.round_positions` cũng phải sửa.
  - ⇒ Trả bằng giao dịch RIÊNG, TRƯỚC quyết toán, như hũ bản 2 (`JackpotStore.PayWalletSharesAsync`, THIET-KE-HU §6).
  - `jackpot_pop` / `jackpot_share` của hũ bản 2 không vừa: khoá ngoại tới `jackpot_pool`, một cửa, cột lệnh admin; kiểm RK 24 đòi
    HouseCapital.

**Plan** (mỗi bước có bài PG thật + đột biến; số: V388–V389, dấu EF tiếp sau `20261113181000`):
1. **Feed lưu số hũ** (V388, `SunwinFeedClient`, `ILiveRoundStore` thêm phương thức có mặc định — kho của live-monitor biên dịch nguyên):
   - `game.live_round` thêm `jackpot_amount` (từ 1955; lỡ thì từ 1956 cùng ván), `jackpot_accumulation`, `total_bet_jackpot_amount`.
   - GHI-MỘT-LẦN: ô đã có thì không đổi. Trigger V353 được thay bằng bản bảo vệ thêm `jackpot_amount`.
   - 1962 ⇒ `jackpot_raw` ghi sớm lúc ván còn pha 1. Quyết toán giữ nó (`COALESCE`), không bao giờ đè bằng NULL.
   - `LiveDealerRound.JackpotAmount` cho 1950/1955 của làn. Ván giả (`LiveFakeFeed`) nhận số hũ + `jackpot_raw` để thử ván nổ.
   - → Kiểm: 1955/1962/1956 ghi đúng; ghi lần hai không đổi (trigger đỏ nếu đổi); htr NULL không đè 1962. Đột biến: bỏ `COALESCE`.
2. **Cược khách đã hiện, lưu lúc khoá** (chỗ cắm cho làn):
   - Làn đăng ký `ILiveShownStakes` trong dòng catalog: `AtClose(round)` ⇒ danh sách (khách, tên, cửa, tiền), hoặc null khi host không biết
     (người kể tụt lại — `TaiXiuLiveVirtualTable.ShownToTheClose`).
   - Host giữ lease gọi nó; lõi lưu `game.live_shown_stake` trong CÙNG giao dịch khoá ván. Đã khoá thì không sửa; null ⇒ ghi dấu "không biết".
   - Lưu trước khi kết quả có, nên không ai chỉnh được sau kết quả.
   - → Kiểm: ván khoá có đúng các dòng; sửa sau khoá bị trigger từ chối; null ⇒ dấu. Đột biến: lưu sau khoá.
3. **Luật nổ (giao diện tuỳ chọn, Core):** `ILiveJackpotRules.PoppedGates(resultRaw, jackpotRaw)` ⇒ các cửa nổ. 305 trả hai, 306 trả một;
   không cài ⇒ game không có hũ.
4. **Chia và trả** (`LiveJackpotStore`, trước giao dịch quyết toán, cùng bước của người lái):
   - **Hũ** = `jackpot_amount` của ván.
   - **Mẫu số** = Σ cược người thật + Σ cược khách đã lưu, trên các cửa nổ. Một người ở cả hai cửa nổ (305) là MỘT phần, gồm cả hai tiền.
   - **Một giao dịch** chuyển khoản AK 75 → ví chính từng người thật, RK 34 `LiveJackpotPop`, khoá `live:jackpot:<round>`.
     - Gửi lại cùng khoá thì đọc lại. Không ai thật ở cửa nổ ⇒ không giao dịch, vẫn ghi lần nổ.
     - Người lái chỉ quyết toán ván khi lần nổ đã trả (hoặc đã ghi "không trả" kèm lý do).
   - **Ghi lại:** `game.live_jackpot_pop` (ván, gid, số ván Dealer, cửa, hũ, mẫu số, tổng đã trả, lý do) và `game.live_jackpot_share`
     (người thật và khách: tên, tiền ở cửa nổ, phần).
     - Đủ cho 1956 (dòng của chính người nhận, `totalBetJackpotAmount`) và 1963 (5 dòng một trang, kèm số đếm, ≤ 25 người).
     - Giữ mãi: RK 34 không bao giờ nén, như RK 24.
   - **Phanh (đóng khi hỏng):** không trả, chỉ ghi lý do, khi:
     - ván bị huỷ-hoàn;
     - thiếu `jackpot_amount` hoặc `jackpot_raw`;
     - cược khách "không biết" — làn không muốn phần của khách về ví;
     - quỹ không đủ — trần lỗ chính là số dư AK 75 (§3.1 quy tắc 5); theo Q-J2.
   - → Kiểm: ván nổ có người thật + khách ⇒ đúng từng xu theo công thức; gửi lại cùng khoá không trả hai lần; giết kết nối ở mọi điểm lỗi
     rồi cùng lệnh thì xong; ván hoàn / thiếu số / khách không biết ⇒ không giao dịch; quỹ thiếu ⇒ theo Q-J2. Đột biến: mẫu số bỏ khách;
     trả cả ván hoàn; khoá mới mỗi lần thử.
5. **Đối soát:**
   - mỗi lần nổ có giao dịch RK 34 đúng các phần đã ghi (AK 75 −Σ, ví +phần);
   - các phần tính lại được từ số đã lưu (hũ + cược thật + cược khách), trong cửa sổ trước khi nén xoá cược;
   - AK 75 chỉ chạy theo lần nổ và lần nạp của nó;
   - ván có cửa nổ (theo luật) mà không có lần nổ ⇒ vi phạm.
6. **Đọc cho làn:** `LiveDealerRound.JackpotAmount`; lần nổ của một ván (cửa, hũ, mẫu số, phần của một người); lịch sử nổ một game (5 / trang
   + số đếm). Khung (`wm` của TX, `wM` của XD; `totalBetJackpotAmount` mỗi bên hiểu một kiểu) là của làn.

**Hỏi chủ:**
- **Q-J1 — nguồn quỹ AK 75** (singleton, không âm; số dư là trần lỗ):
  - **(F1)** nhà cái nạp ĐÚNG số cần, trong lúc trả. Không trần: hũ Sunwin bao nhiêu chia bấy nhiêu. Đơn giản; mỗi lần nổ có thể hàng tỷ.
  - **(F2) — ĐỀ XUẤT:** quỹ giữ ở một mức cố định (chủ chọn, vd. 20 tỷ), worker nạp lại theo giờ từ phát xu (khuôn
    `BotFund.TopUpSystemAsync`). Một lần nổ trả tối đa số quỹ đang có.
  - **(F3)** quỹ góp từ cược Live (x phần vạn mỗi lô). Đổi kinh tế ván; ghép được với F2.
- **Q-J2 — quỹ không đủ một lần nổ:** (a) trả theo tỉ lệ đúng số quỹ đang có — ĐỀ XUẤT; (b) không trả, giữ lại cho người vận hành xét.
- **Q-J3 — số hũ lấy lúc nào:** lúc mở (1955; 305 đề xuất) — ĐỀ XUẤT; hay lúc có kết quả (1956).
- **Q-J4 — làm tròn:** `JackpotShares.Split` (sàn + dư lớn nhất: tổng các phần đúng bằng hũ, kể cả khách) — ĐỀ XUẤT, như hũ bản 2 và 305;
  hay chỉ sàn (306).
- **Q-J5 — ván bị huỷ-hoàn mà Sunwin nổ:** không trả (cược đã hoàn, không ai "đứng" ở cửa nổ) — ĐỀ XUẤT.
- **Q-J6 — cược khách "không biết" lúc khoá:** không trả tự động, ghi + báo — ĐỀ XUẤT; hay trả như không có khách (phần của khách về ví).

### 5.15 Lịch sử hũ = nổ thật Sunwin (live-core-7; chủ chọn (b) 13/11 cho 305 + 306)

- **Nhận ra lần nổ bằng luật của làn:** bản capture Sunwin cũ không có lần nổ nào (`isJackpot` false mọi khung, `Jws`/`wns` của 1956 rỗng) ⇒
  không có khung "nổ" để bám. Lần nổ = ván Dealer có kết quả + chuỗi hũ (1962) mà `ILiveJackpotRules.PoppedGates` nói có cửa — cùng phép đọc
  lõi dùng để trả hũ (`LiveJackpotStore.GatesOf`).
- **V430 `game.live_sunwin_pop`** (EF `20261113202000_LiveSunwinPop`): PK (game, Dealer #), khoá ngoại tới `live_round`; `popped_at` = lúc DB
  ghi kết quả; `opens_at` = `bet_open_at` của ván Dealer (các làn dựng khách ảo của đúng phiên); `jackpot` = số 1956, không có thì 1955,
  không có cả hai thì null; `result_raw`, `jackpot_raw`, `gates`. Ghi-một-lần: runtime chỉ SELECT/INSERT (`ON CONFLICT DO NOTHING`). Không tiền.
- **Người ghi** `LiveSunwinPopRecorder` (worker, chỉ khi `Live:Enabled`): mỗi 15 s đọc ván 305/306 có kết quả + chuỗi hũ sau con trỏ, trang
  500 ván, tối đa 20 trang một lượt (mỗi trang một câu lệnh ngắn — lead dặn: lần quét đầu không giữ câu dài); đọc lùi 100 ván mỗi lượt (kết
  quả về muộn từ lịch sử upstream); khởi động lại thì bắt đầu từ lần nổ cuối − 100, chưa có lần nổ nào thì từ đầu gương (lấp mọi lần nổ đã có).
  Chuỗi dài quá cột (kết quả > 512, chuỗi hũ > 64) ⇒ bỏ qua.
- **Đọc:** `LiveJackpotStore.ReadSunwinPopsAsync(gid, skip, count ≤ 100, sharesEach ≤ 100)` ⇒ `LiveSunwinPops(Total, Pops)`, mới trước theo
  Dealer #; mỗi `LiveSunwinPop` kèm `Ours` = `LiveJackpotPop` của bàn ta nếu có (như `ReadPopsAsync`). Làn: `Ours` có ⇒ đúng suất lõi đã ghi (kể
  cả rỗng khi phanh); `Ours` null ⇒ khách ảo tất định của phiên đó (phía làn, chỉ hiển thị).
- **Kiểm:** `LiveSunwinPopTests` 3 (luật thật của 305/306: nổ / không nổ / chưa có kết quả / không chuỗi hũ / đọc được; ghi một lần, đọc lại,
  kết quả muộn, khởi động lại; runtime không sửa/xoá được; tồn đọng dài đọc qua hai lượt; trang + phần của bàn ta). Đột biến M119–M124.

### 5.16 Bảng "Xếp hạng" thắng của trang C5 (live-core-7; chủ: "giống 305/306")

- **Đường:** `GET /api100/gameapi/public/ranking?gameId=<gid>` (`C5Paths.Ranking`) giờ do GAME HOST phục vụ (`C5Ranking`), vì người đua ảo của
  làn sống ở host. Caddy: một `handle` đúng đường đó → gamehost (cụ thể hơn `/api100/*` nên thắng); mọi đường `/api100` khác vẫn của Api. Api
  bỏ route rỗng cũ, chỉ còn dựng URL cho CONFIG. `caddy-selftest.sh` +3 phép (160).
- **Thân trả:** `{"status":0,"code":0,"data":[{"displayName","total"}]}` — một thân cả 7 trang đọc được (rà mã client, 13/11): Bầu Cua + hai
  Xóc Đĩa xét `status`; Rồng Hổ + Tài Xỉu JP xét `code` và chỉ có 10 dòng (dòng 11 ném lỗi); Sicbo + Baccarat không xét gì, 10 dòng cố định.
  Tối đa 10 dòng, `total` dương, nhiều nhất trước (bằng nhau theo tên). Không phải bàn C5, không có gid ⇒ danh sách rỗng. Lỗi DB ⇒ 503.
- **Người thật:** `ReadTopWinnersAsync` (live-core-6) của ngày nghiệp vụ. **Ảo:** `IC5VirtualRacers` (đăng ký trong dòng `LiveGameCatalog` của
  làn, một mỗi game): `RacersOf(ngày nghiệp vụ, bây giờ)` ⇒ `C5Racer(DisplayName, Amount)`; lõi trộn, lọc (tên trống, ≤ 0, > 2^53 − 1), cắt
  tên 100, xếp, cắt 10. Làn ném lỗi ⇒ chỉ người thật.
- **Trang nào gọi tới:** hôm nay chỉ Bầu Cua (`endpoints.json` của vá #35 có `RANKING_URL`). Rồng Hổ, Tài Xỉu JP, hai Xóc Đĩa, Baccarat có khoá
  rỗng trong `endpoints.json` ⇒ làn của chúng điền khoá (vá client); Sicbo dựng URL từ `sub_api_domain` + `api_domain` ⇒ cần vá mã.
- **Kiểm:** 2 bài host thật (trộn, cắt 10, thân, rỗng) + `LiveEndpointContractTests` (Api trả 404). Đột biến M125–M128. Caddy: lead chạy
  `caddy-selftest.sh` trên VPS — 160/160; M129 (Caddyfile không khối ranking) ⇒ đúng 1 FAIL "routed to gamehost".

### 5.17 Lần nổ phải là lời của Sunwin (`is_jackpot`) — live-core-8 (sửa GẤP, đường tiền, 13/11)

- **Lỗi:** luật làn 306 coi "4 mặt slot trùng" là nổ, bất kể kết quả; Sunwin chỉ nổ khi cửa của mặt đó THẮNG ván. Bằng chứng prod: 2586621
  (slot 3,3,3,3, kết quả 3) `is_jackpot = f`, hũ tăng tiếp; 2586636 (slot 1,1,1,1, kết quả 1) `is_jackpot = t`, hũ ván sau về mầm 10 tr. Hai lần
  nổ sai trên bàn ta (2586621, 2587020) chia cho khách ảo, `paid = 0` — CHƯA trả sai đồng nào; có người thật ở cửa đó thì nhà cái đã trả ~2,78 tỷ.
- **Sửa:** `LiveJackpotStore.GatesOf(…, sunwinPopped)` — cờ `is_jackpot` của chính Sunwin (1956, ghi một lần cùng kết quả, V388) là điều kiện
  CẦN cho mọi lần nổ: lúc quyết trả (`DecideAsync`), người ghi lịch sử (`LiveSunwinPopRecorder`) và đối soát theo luật. Luật làn chỉ còn nói
  CỬA NÀO. Cờ chưa có (lỡ 1956, kết quả đọc từ lịch sử) ⇒ không nổ (đóng khi hỏng).
- **Đối soát mới** `LivestreamJackpotOnSunwinsWord`: lần nổ của bàn ta hoặc lần nổ ghi cho lịch sử trên ván Dealer mà `is_jackpot` không đúng ⇒
  vi phạm. `LivestreamJackpotPoppedAsItsRulesSay` chỉ đòi lần nổ khi Sunwin nói nổ.
- **V431** (`20261113203000_LiveJackpotSunwinsWord`, dữ liệu): lần nổ của bàn ta trên ván Sunwin không nổ mà `paid > 0` ⇒ DỪNG cả migration
  (deploy hỏng, lead xét); `paid = 0` ⇒ xoá cùng suất (không đồng nào đã đi); lần nổ ghi cho lịch sử trên ván đó ⇒ xoá. Prod lúc viết: xoá lần
  nổ 2586621 + 2587020 (bàn ta) và 2586315, 2586621, 2587020 (lịch sử); giữ 2586636.
- **Ván giả:** `LiveFakeJackpot.Popped` (mặc định có) là lời Sunwin của Dealer giả; `Popped: false` diễn lại ván 13/11.
- **live-core-9 — thông báo đối soát (KHÔNG phải vi phạm) khi lời Sunwin và luật làn lệch, cả hai chiều** (lead + làn 305 đề nghị): sau
  live-core-8 cả hai chiều đóng im lặng. (1) Sunwin nổ (`is_jackpot`) mà luật không ra cửa, hoặc chuỗi hũ 1962 không được ghi ⇒ luật HẸP hơn
  Sunwin: không trả, không có trong lịch sử, đúng lần nổ người chơi thấy ở lịch sử Sunwin. (2) Luật ra cửa mà Sunwin không nổ ⇒ luật RỘNG hơn
  (306 ngày 13/11). Cửa sổ 7 ngày (`SunwinApartWindow`), chủ thể là Dealer #, tối đa như mọi kiểm. `LiveJackpotTests` +1; đột biến M137–M139.
- **Kiểm:** `LiveJackpotTests` 25 (+2: luật nói nổ mà Sunwin không ⇒ không quyết, không trả, không ghi, đối soát sạch, lần nổ cài vào thì bị gọi
  tên; V431 xoá đúng, dừng khi có lần đã trả), `LiveSunwinPopTests` 3 (ván prod 306), `LiveMigrationTests` 12, `LiveJackpotFeedTests` 4,
  `LiveRoundDriverTests` 11, bài hũ của làn 305 (2) + 306 (1). Đột biến M130–M136 đỏ hết.

### 5.18 Hũ C5 324 / 327 / 329 — bước A (hiển thị) và bước B (tiền)

Chủ chốt: "game Live có hũ đều là hũ THẬT" (17/11, thay Q11); cách chia **như 305/306** (18/11). Cả pool chia theo cược cho người chơi
thật và khách ảo ĐANG HIỆN của bàn ta, ở cửa nổ; nhà cái chỉ trả phần người thật. KHÔNG chia kiểu upstream, tức theo
Σ tableBets của cả bàn upstream.

- **Bước A** (main `34795fb2`, không tiền): V433 thêm `jackpot_amount_minor`.
  - Feed ghi meter (`jackpotAmounts`, một lần, khung đầu của ván), slot `jackpot[]`, và cờ `isJackpot` của 104.
  - `LiveJackpotStore.Games` += {324, 327, 329}: người ghi lịch sử nổ (1963), nhãn sảnh, đối soát.
  - Mô tả hũ mỗi bàn: `C5JackpotShape(GrandKey, MinorKey?, HasSlot)` trên `C5GameOptions`.
- **Hình tiền upstream** (đo trên 4 lần nổ sống: 327 ngày 17/11; 329 MINOR và 324 ngày 18/11; `H:\game-live\capture\c5-*-POP-*.json`):
  - Pool = ô số `jackpotAmount` của khung 104 ván nổ = meter lúc `locked` = `117.jackpotProgressiveAmounts[tầng]`.
  - Meter lúc `betting` thấp hơn pool. Meter của tầng nổ về mầm ở `showResults` (324) hoặc `starting` (327, 329).
  - `jackpotResultAmounts` KHÔNG tin được: 324 luôn 0, 329 đảo tầng.
  - `isJackpot` chỉ có ở 104.
- **Bước B1** (324, 327; nhánh `game/live-c5-jackpot-money`):
  - `ILiveJackpotRules.PoolSource = ResultAmount` ⇒ pool = `jackpot_amount_at_result`, ghi từ 104 trước quyết toán. Không so với meter lúc mở.
  - Lần nổ ghi đúng pool đã chia (`Decided.Pool`).
  - V434 nới `ck_live_jackpot_pop_game` / `ck_live_guest_close_game`.
- **Bước B2** (329):
  - Feed ghi ô số của 104 cho cả bàn hai tầng. Đó là pool của tầng nổ (nổ sống 18/11: 45.473.620 = minorJP lúc locked).
  - Luật 329 khai `ILiveJackpotRules`: cửa thưởng khi 3 cuộn cùng khoá tầng VÀ bát thắng cửa đó.
  - V435 nới hai CHECK tới 329.
  - 🔴 329 bật `isJackpot` cả khi 3 cuộn là CÙNG MỘT SỐ và bát thắng cửa thưởng (`5,5,5,1_red` ra "1"). Gương prod 17–18/11: 7 ván có
    cờ, cửa thưởng đều thắng; 8 ván không cờ, cửa thưởng đều thua; không ván nào trong 117.
    - Số trên cuộn là ảnh hệ số X2…X9. Upstream trả cửa thưởng `cược × (1 + (tỷ lệ − 1) × X)` (118 `jackpot.multiplier`,
      `winJpAmount` 0; làn 329 đo 3 ván 18/11, ~1 ván / 290).
    - Đó là chênh lệch tiền THƯỜNG, không phải hũ: bàn ta trả giá gốc. Làn đã báo lead + chủ. Muốn trả thì lõi phải đưa X vào
      `result_raw` (kiểu lightning 435) hoặc cho luật đọc slot. Chờ chủ.
    - Với hũ: luật không nêu cửa ⇒ không nổ, không tiền. `ILiveJackpotRules.FlagIsNotAPop` báo cho thông báo đối soát biết đó KHÔNG
      phải luật hẹp. Cờ trên slot tầng mà bát thua cửa thưởng, hay ba số mà bát thua, VẪN được báo.
- **Còn thiếu để trả** (làn cài): `ILiveShownStakes` của 324 / 327 / 329.
  - Thiếu ⇒ `GuestsUnknown`: ghi lần nổ, không trả ai.
  - Hỏi trên host GIỮ LEASE ⇒ kế hoạch bàn ảo phải vẽ ở mọi host lúc ván ta mở, không đợi trang.
- **Chốt chặn:** bộ ba (luật khai interface · CHECK nới · guard) lật CÙNG một thay đổi.
  - `LiveJackpotRulesGuardTests` đòi 5 game trả và không game nào khác có luật hũ.
  - `LiveGameListTests` đòi hai CHECK chứa đúng các game có luật hũ.
- **Mốc bắt đầu tiền hũ** (`game.live_jackpot_start`, V434/V435; lead soát B 18/11): phép `LivestreamJackpotPoppedAsItsRulesSay` chỉ xét
  ván ta kết từ mốc của game. 305/306 `-infinity`; 324/327/329 `infinity` cho tới lần quyết hũ đầu tiên của host trả hũ (đặt một lần, đồng hồ
  DB, trigger khẳng định). Ván host cũ quyết toán (không quyết pop) nằm trước mốc ⇒ không phải vi phạm giả. Game không có dòng ⇒ xét cả cửa sổ.
  Thông báo (live-core-15, lead xin): game có luật hũ mà mốc vẫn `infinity` trong khi ván ta quyết toán trong 1 giờ qua ⇒ phép trên đang mù.
- **Deploy:** riêng, KHÔNG đi lượt Đợt Live 2; lead gộp và xin chủ duyệt.
### 5.19 Hệ số slot ba số trùng của 329 — live-core-15 (chủ chốt (A) 18/11: trả NHƯ UPSTREAM)

- **Upstream làm gì:** slot 329 có ba cuộn + ô cửa thưởng. Ba cuộn cùng một SỐ X (2–9, ảnh X2…X9 của trang) mà đĩa ăn cửa thưởng ⇒ người
  thắng cửa thưởng nhận `cược × (1 + (tỷ lệ − 1) × X)`; nhà cái trả phần thêm, không phải hũ (`winJpAmount` 0). Bản bắt 118 đủ người, 3 ván:
  thắng/cược 9,7 (X=3, 1_red), 4,2 (X=2, 2_red), 15,5 (X=5, 1_red). Prod chưa có ván 329 nào có cược người thật ⇒ không trả bù.
- **Dạng (chốt với làn 329):** dùng nguyên `LiveLightning` của 435 (V451). Lightning của ván 329 = `<cửa thưởng>=<X>` (vd. `1_red=3`) khi ba
  cuộn là cùng một số 2–9, `""` khi không; slot không đọc được hoặc cùng số ngoài 2–9 ⇒ null. `result_raw` mọi ván mới = `<số đỏ>|<lightning>`:
  `"1|1_red=3"`, `"4|"`. Hai CHECK của V451 khẳng định cột lightning và đuôi `result_raw`. Luật (`Returns`) chỉ đọc `result_raw`.
- **Lõi (cơ chế, `C5GameOptions.SlotLightning`, mặc định tắt):** hàm của làn đọc lightning từ slot.
  - Khung 101 đầu tiên qua 'betting' (`IsLocked`) ⇒ `RecordLockAsync`: `locked_at` + lightning của slot ⇒ DB từ chối cược từ lúc khoá (slot,
    tức X, lộ từ 'locked'; bản bắt 16/11: locked → waiting → result → 104 → starting, slot không đổi trong ván).
  - Kết quả vẫn ghi ở 104 (chỉ 104 mang cờ nổ và pool của gói B), ghép với lightning của slot mà CHÍNH kết nối đó thấy ở 'locked'. Dòng lịch
    sử 100 ghép từ `minislot` (mảng 4 chuỗi như `jackpot`). Không thấy slot, hoặc hàm của làn trả null / thứ không phải dạng một ⇒ không ghi
    gì ⇒ ván huỷ-hoàn khi quá hạn (đóng khi hỏng).
  - 🔴 `LiveRoundStore.SettleAsync` (đường trơn) ném lỗi, không ghi gì, với mọi bàn `CarriesLightning` (HasLightning hoặc SlotLightning). Vì vậy
    luật 329 được đọc dạng trơn như ván CŨ (giá gốc) mà không mở đường trả thiếu: ván mới không thể ghi trơn.
  - `LiveFakeFeed.RevealWithLightningAsync(…, LiveFakeJackpot?)`: ván giả có cả lightning lẫn hũ (ván nổ 329). `live-fake-round` cho bàn có
    lightning phải kèm `--lightning`.
- **Làn 329 (`game/live-c5xocdia-multiplier`):** `XocDiaC5JackpotSlot.LightningOf`, bật `SlotLightning` trên dòng 329; `Returns` đọc cả hai
  dạng, cửa thưởng có X trả `10 000 + (tỷ lệ − 10 000) × X` phần vạn khi đĩa ăn; `PoppedGates` / `FlagIsNotAPop` / `ResultWords` / khung đọc
  số đỏ qua một bộ đọc nhận cả hai dạng (ván cũ còn trong cửa sổ đối soát 2 ngày và thông báo 7 ngày).
- **Lúc chuyển dạng (deploy 19/11, `86aece6b`):**
  - Worker mới ghi `N|` trong ~1 phút host CŨ còn giữ lease. Luật cũ không đọc được dạng mới ⇒ ván ta 862988, 862989 huỷ-hoàn void_reason 3
    (0 lệnh cược; đóng khi hỏng, đúng thiết kế). Đổi dạng `result_raw` lần sau: luật mới ra host TRƯỚC feed, hoặc chấp nhận vài ván hoàn.
  - Backfill lịch sử kể lại các ván đã lưu trơn `N` dưới dạng `N|` ⇒ xung đột giả. live-core-16: dòng lưu trơn (lightning NULL) cùng kết quả,
    lightning `""` ⇒ cùng kết quả (`IsItsPlainForm`). Cùng kết quả mà CÓ lightning thì vẫn là xung đột.
- **Không làm:** phép đối soát riêng "lightning == LightningOf(jackpot_raw)" — lightning và slot cùng đi từ khung 101 của một kết nối; chỉ đường
  lịch sử (`minislot`) có thể lệch, rất hiếm. Đề xuất nếu cần.

## 6. C3 — Vỏ giao thức, video, công tắc, ván giả

### 6.1 Vỏ Sunwin type-1 (305, 306)

- **Đường:** `/ws/tx-live`, `/ws/xd-live` (như `mock_p7.py:243-247`); admission có sẵn (`?token=<wsToken>` do client gắn,
  `LoginPopup.ts:464-465`). get-bid thêm `livestreamConfigs.tx_livestream_ws_url` / `xd_livestream_ws_url` = `wss://<origin>/ws/…`
  (sửa `BootWireModels` + bài vàng `BootRouteGoldenTests`). Không bao giờ gửi `""`.
- **Zone `Livestream`** thứ tư trong `SocketSession` (zone đang ghi cứng: `SocketSession.cs:103-108, 508-511`), khuôn cổng Dual
  (`IDualGame`: GameId, Plugins, Commands — `IDualGame.cs:10-35`). Định tuyến theo bộ ba (zone, plugin → gid, cmd)
  (`ZoneCommands.cs:74-81`): `TaiXiuLivestreamPlugin` → 305, `ShakeDiskLivestreamPlugin` → 306.
- **Đăng nhập:** `[1,"Livestream",username,"",{info,signature,pid:4,subi:true}]` — xác thực bằng `signature` như sảnh
  (`SocketSession.cs:1200-1201`); trả `[1,true]`. Client không có nhánh thất bại (`[1,false]` bị bỏ qua) ⇒ từ chối = khung đăng xuất
  `[2,true,<lý do>]` (lý do 4 ⇒ "đăng nhập trên máy khác"). Nhịp tim `[7,"Livestream",n,0]` ⇒ `[6,n]` trong 3 s (đã có cho mọi zone).
- JSON văn bản là thứ client gửi; MessagePack vẫn được phục vụ theo khung (bài đầu–cuối chạy cả hai bộ mã — CLAUDE.md §4).
- Làn game viết lệnh và khung của plugin mình (1950 phải có `coins`, `bs`, `b`, `htr` ≥ 101 dòng — KHÔNG BAO GIỜ đúng 100 — cho TX…); lõi cấp: phiên, đăng nhập,
  đường cược (`ILiveBetDesk`), trạng thái bàn và lịch sử kết quả, số dư.

**Chốt khi làm C3a.3 (đọc mã 2026-11-12):**
- **Zone `Livestream` chạy trên máy của zone Dual**, như `XGame` của Aviator (`SocketSession.cs:318-323`, "served where the Dual zone
  is, its plugin naming its game"). Phiên đổi `Livestream` → `ShakeDisk` ngay lúc nhận khung (`OnFrame`), nên được đủ cách của zone
  Dual mà không chép ~15 nhánh của phiên:
  - đăng nhập bằng chữ ký, trả `[1,true]`;
  - bị đá ⇒ `[2,true,R]`;
  - mã của mỗi khung là mã khung tới;
  - mỗi plugin một watch;
  - đếm trong số đo;
  - xả 1012.
  Hai game Live đăng ký là **`IDualGame`** (plugin → gid, `DualGateway` kiểm lúc khởi động và chặn gid lạ):
  `TaiXiuLivestreamPlugin` → 305 (`tai_xiu_livestream/_restored_scripts/r001/TaiXiuLiveStreamNetwordHandler.ts:64`),
  `ShakeDiskLivestreamPlugin` → 306 (bundle `xocdia_livestream`).
  Không game nào khác dùng hai plugin này. `ShakeDiskGlassLivestreamPlugin` là của `xoc_dia_tt_livestream`, `BaccaratLivestreamPlugin`
  của `baccarat-livestream`/`sbdaga`, đều ngoài 9 game.
- **Điểm riêng duy nhất trong phiên: lời từ chối đăng nhập.** Client Live không có nhánh `[1,false]`: `handleMessage` chỉ làm gì
  khi `i[1]` truthy, `TaiXiuLiveStreamNetwordHandler.ts:144-147`. Vậy một LogIn bị từ chối trên socket đã nói `Livestream` được trả
  `ServerFrames.LoggedOut(LogOutReasonOf(end))` = `[2,true,R]`. R theo bảng của sảnh: 4 thiết bị khác, 1 bị khoá/gỡ, 0 còn lại. Client
  phát `ON_TXLIVE_LOGGED_OUT` với R, `TaiXiuLiveStreamNetwordHandler.ts:148-152`. Ping `[7,"Livestream",n,0]` ⇒ `[6,n]`, vòng đọc
  trả cho mọi zone.
- **Đường socket:** `tx-live`, `xd-live` thêm vào `RealtimeEndpoints.Served`. get-bid `livestreamConfigs` thêm `tx_livestream_ws_url`,
  `xd_livestream_ws_url`, client đọc ở `base/_restored_scripts/r002/NetworkStandaloneBrigde.ts:284-288`. `livestreamConfigs` đã luôn
  có mặt (client đọc không kiểm null); bài vàng `BootRouteGoldenTests` sửa theo. Công tắc 305/306 đóng thì không vào được game, nên
  quảng bá URL sớm vô hại.
- **Lõi cấp cho các làn (đặt ở `Platform.GameHost/Games/Live/Shell`), làn chỉ viết lệnh và khung:**
  - `LiveTableView`: thứ host đọc gần nhất về một game — ván Dealer hiện tại (số, pha, giờ khoá, người chia), ván của ta (id, trạng
    thái, giờ khoá), tổng cược người chơi ta theo cửa, N kết quả Dealer gần nhất. Do `LiveRoundWatch` làm mới: quét 250 ms, dậy theo
    bus `live.round` / `live.settled`.
  - `ILiveBetDesk.BetAsync(gid, người chơi, login, các dòng (cửa, tiền))` → `LiveBetPlacement`, đi qua `LiveBetWriter` trên ván đang
    mở.
  - Đọc vị thế một người trên ván hiện tại + số dư.
  - Sự kiện cho người kể của làn: ván mở / khoá / quyết toán / hoàn.
- **Thứ tự làm:**
  1. khung zone + get-bid + game giả trong bài (đăng nhập, từ chối, ping, plugin tới đúng game, cả hai mã hoá) — **ĐÃ LÀM**
     (`LiveWire`, đổi zone trong `SocketSession.OnFrame`, `RefusedLogIn`, `Served` + `tx-live`/`xd-live`, get-bid hai khoá;
     `SocketProtocolTests.Live.cs` 10 trường hợp, đột biến M34–M35 đỏ);
  2. `ILiveBetDesk` + `LiveTableView` + `LiveRoundWatch` — **ĐÃ LÀM** dưới tên `LiveTables`:
     - mỗi game có luật, mỗi 500 ms một câu lệnh (`LiveBetStore.ReadTableAsync`: ván Dealer mới nhất, ván ta mới nhất, tổng theo cửa);
     - 100 kết quả gần nhất, chỉ đọc lại khi có kết quả mới;
     - `WaitForChangeAsync` theo phiên bản;
     - `LiveBetDesk` đi qua `LiveBetWriter`, không có ván mở thì không gửi gì.
     Bus `live.round` chưa nối: quét 500 ms là đường luôn đúng;
  3. bài đầu–cuối mở → cược → khoá → quyết toán bằng `LiveFakeFeed` — **ĐÃ LÀM**: `SocketGatewayTests.Live.cs`, host thật + DB thật,
     cả JSON lẫn MessagePack. Game giả của bài (`DeskGame`, plugin 305) gọi bàn cược; người lái của host mở, khoá, quyết toán; số dư
     đúng từng xu. **C3a.3 xong.**

### 6.2 Vỏ C5 (7 bàn)

Ba họ client, khác tên khoá, mã khung và tên trạng thái (đọc 2026-11-12, mọi khoá `<bundle>.<FIELD>` của endpoints.json đang `""`):

| Họ | Bundle (gid) | Khoá socket | Cấu hình đọc từ | Ghi chú |
|---|---|---|---|---|
| A | Bầu Cua (323), Xóc Đĩa (321), Xóc Đĩa JP (329) | `WSURL`, `CHAT_WSURL` | Bầu Cua: get-bid `c5_config` + `S_GAME_CONFIG` (`C5BCLGameController.ts:66-83`); Xóc Đĩa: CONFIG_URL bắt buộc; JP: `c5_config` nếu có, không thì CONFIG_URL | khung 100/101/103/104/106/114; chat không bắt buộc |
| B | Sicbo (322), Baccarat (324) | `WEBSOCKET_URL`, `CHAT_WEBSOCKET_URL` | CONFIG_URL bắt buộc (`C5SBL_Initor.ts:36-57`) | lỗi 406; Sicbo lịch sử 218 → 116; URL REST dựng từ `api_domain` |
| C | Rồng Hổ (320), Tài Xỉu JP (327) | `WEBSOCKET_GAME_URL`, `WEBSOCKET_CHAT_URL` | CONFIG_URL bắt buộc (`C5_RHLInitor.ts:76-105`) | **socket chat phải luôn mở**, không thì cả hai socket nối lại mỗi 5 s (`C5_RHLViewController.ts:772-778`); 3 s im lặng là đóng socket game |

Khởi động của mọi bundle: cấu hình → `id?command=loginAccessToken` (bắt buộc; ta chưa có — Q10) → `SPORT?command=get-token` → socket
game + socket chat; sau đó REST `refresh-money` là **nguồn số dư duy nhất** (họ A gọi sau 100/103/104, họ C mỗi 3 s), ranking, vé video.

**Lõi làm (dùng chung 7 bàn):**
- **REST ở Api** (hợp đồng `status:500` ⇒ client làm mới token rồi gửi lại, `C5BCLHttpNetworkHandler.ts:57-60, 140-152`):
  - `GET /gw/live/c5/config/<bundle>` → base64(JSON) — mỗi bundle một URL (khoá chung như `table_id`, `stream_name` va nhau), dựng từ
    `Platform:PublicOrigin` + bảng khoá làn game khai cho bundle mình; client tự gắn `?t=`.
  - `GET /gw/live/sport[/]?command=get-token` → `{status:0,data:{token}}`. **agentToken = vé ngẫu nhiên 256 bit**, DB chỉ giữ SHA-256,
    ràng phiên đăng nhập, sống tới khi phiên kết thúc (tối đa 12 h) — vì họ B nối lại **cùng URL** (cùng vé) sau ~6 s im lặng
    (`C5SBL_GameController.ts:851-869`), access token 15 phút không đủ.
  - `GET /api100/gameapi/public/user/refresh-money` → `{status:0,data:{balance:<số>}}` (đọc sổ cái, chỉ hiển thị).
  - `GET /api100/gameapi/public/ranking?gameId=` → `{status:0,code:0,data:[]}` (họ C đòi `code:0`).
  - `POST /gw/live/c5/stream-token {groupId,streamId,site}` → `{success:true,data:{token}}` từ kho vé; không đòi xác thực (client gửi
    lẫn refresh token lẫn access token tuỳ họ; mint của upstream cũng không đòi).
- **Socket game** GameHost `/ws/c5-live?token=&tableId=&gameId=` (thứ tự tham số khác nhau theo họ — đọc theo tên): vé kiểm trước nâng
  cấp (đọc không được ⇒ 503; vé không còn ai ⇒ khung `{"code":400,"user":"Anonymous"}` rồi đóng, KHÔNG 401 — xem bước 3 bên dưới),
  giới hạn mở, đang xả ⇒ 503 (khuôn `Cc30Hosting.ServeAsync`); transport JSON văn bản, một người ghi, hàng gửi có trần
  (khuôn `LoDeChatSocket`/`BanCaConnection`); sổ socket, xả 1012, đá khi phiên kết thúc qua bus (khuôn `Cc30Sockets`/`Cc30Bus`);
  định tuyến `gameId` dây (`bc_77784`…) → gid → (gid, `code`) → lệnh của làn game; **nhịp:** không khung nào trong 1 s ⇒ lõi gửi khung
  "trạng thái hiện tại" do làn dựng.
- **Socket chat tối thiểu** `/ws/c5-chat?access_token=&room_id=`: nhận, trả `BACK_ROOM_DATA{body:{messages:[]}}` cho `FRONT_ROOM_DATA`,
  giữ mở; tin nhắn người chơi theo Q7. Không proxy chat upstream (D6).
- get-bid `c5_config`: khoá socket/chat/vé của Bầu Cua và Xóc Đĩa JP (sửa bài vàng `BootRouteGoldenTests.cs:58`).

**🔴 Ràng buộc cho mọi bước sau (lead, 2026-11-12): vé nằm trong query của URL socket** (`?token=`, `?access_token=`) — KHÔNG ai được
bật log URL đầy đủ khi chưa lọc query:
- Dòng "Request starting" (`Microsoft.AspNetCore.Hosting.Diagnostics`, chở cả URL) bị giữ ở Warning bằng mã, cả quy tắc chung LẪN quy tắc
  riêng của Console (`AddPlatformLogging`).
  - Phải có cả hai vì quy tắc gắn tên nhà cung cấp thắng mọi quy tắc không gắn: trước 2026-11-12, chỉ một
    `Logging__Console__LogLevel__Default=Information` là đủ mở lại mọi URL.
  - Canh bởi `PlatformLoggingTests` (7 cấu hình cố hạ mức).
- Caddy không có access log; không host nào dùng `UseHttpLogging` / `UseW3CLogging`. Canh bởi
  `DeployConsistencyTests.No_request_url_reaches_a_log_neither_caddys_access_log_nor_a_request_logging_middleware`.
- Mã C5 không log vé hay URL có vé; dòng log của cổng chỉ ghi `Path`.
- Muốn thêm log truy cập ⇒ phải xoá hoặc che query trước, và sửa các bài canh trên trong cùng commit.

**Làn game làm:** khung 100/101/103/104/106/114… và mã lỗi của họ mình (khung bắt buộc đánh dấu "(R)" trong bản đọc: `players` là số,
`history` không rỗng, `tableBets`, `win_options`…), bảng khoá CONFIG của bundle, giá trị endpoints.json của bundle, vá client của bundle
(`loginAccessToken` nếu Q10 = B), chuyển `result_raw` sang hình client đọc (vd. Bầu Cua 101 cần **mảng** ba cửa, 104 chuỗi `a-b-c`;
Sicbo đọc `"335"` từng ký tự).

**Kế hoạch làm C3b (chốt 2026-11-12, mỗi bước một commit, bài kèm):**
1. **Vé agent** — V359 (số cuối của dải làn): bảng `game.live_agent_ticket` (băm SHA-256 của vé 256 bit, `login_id`, hạn ≤ 12 h,
   khoá chính, chỉ chèn/đọc/xoá-hết-hạn). Kho `LiveAgentTickets`:
   - phát vé;
   - giải vé → login còn sống, hết phiên ⇒ không còn;
   - đột biến: vé của phiên đã kết thúc vẫn nhận ⇒ đỏ.

   **ĐÃ LÀM:**
   - V359 `20261112174000_LiveAgentTicket` (FK tới `identity.login` ON DELETE CASCADE).
   - `IssueAsync` (chỉ cho login còn sống, hạn = MIN(12 h, hạn login)), `ResolveAsync` (vé chưa hết hạn VÀ login còn sống theo
     `LoginStateSql`), `SweepExpiredAsync`.
   - `LiveAgentTicketsTests` 2/2; đột biến M41 (giải không kiểm login) và M42 (phát cho login đã kết thúc) đỏ.
2. **REST ở Api**, hợp đồng `status:500` ⇒ client làm mới token rồi gửi lại:
   - `sport?command=get-token`;
   - `c5/config/<bundle>` (base64 JSON; khoá do làn khai cho bundle);
   - `refresh-money`;
   - `ranking` (rỗng, `code:0`);
   - `c5/stream-token` (từ kho vé video).
   Mỗi đường một bài hình trả lời; cách xác thực từng đường lấy từ mã client lúc làm, không đoán.

   **ĐÃ LÀM** (`Platform.Api/Live/LiveEndpoints.cs`):
   - **Xác thực đọc từ mã client:**
     - CONFIG: không token — client hỏi trước khi có token, không gửi `Authorization` (`C5SBL_BaseHttpNetwork.ts:32-49`).
     - get-token, refresh-money: access token TRẦN của sảnh trong `Authorization` (`C5BCLHttpNetworkHandler.ts:75`,
       `C5SBL_BaseHttpNetwork.ts:77`, `C5_RHLBaseHttpNetwork.ts:75`; vá bundle theo Q10 = B). Đi qua `LobbyEndpoints.AuthenticatedAsync`:
       token lạ / phiên hết ⇒ HTTP 200 `status:500` (client làm mới token rồi gửi lại); DB lỗi ⇒ HTTP 503.
     - ranking: không token, như `/api100/gameapi/public/jackpot/all`.
   - **Hình trả lời:**
     - `GET /gw/live/sport[/]?command=get-token` ⇒ `{status:0,data:{token}}`; lệnh khác ⇒ `status:1`, không phát gì.
     - `GET /api100/gameapi/public/user/refresh-money` ⇒ `{status:0,data:{balance}}`, đọc `FindBalanceAsync(PlayerMain)` (chỉ hiển
       thị). Thiếu tài khoản chính ⇒ HTTP 503, không bao giờ `0` (quy tắc 20).
     - `GET /api100/gameapi/public/ranking?gameId=` ⇒ `{status:0,code:0,data:[]}`. Cả ba họ đọc `data` là mảng `{displayName,total}`,
       rỗng ⇒ "không có dữ liệu" (`C5_RHLRankViewController.ts:153-178`, `C5SBL_RankView.ts:53-58`, `C5BCLRankPopup.ts:141-154`).
     - `GET /gw/live/c5/config/<bundle>` ⇒ base64 của JSON; bundle không có ⇒ 404 thân rỗng (client chỉ giải khi thân khác rỗng).
   - **Sổ CONFIG:** `C5BundleCatalog` (`Platform.Infrastructure/Games/Live/Shell/`).
     - Mỗi làn game thêm MỘT dòng `new("<bundle>", Keys)`, với `Keys: Func<C5Urls, JsonObject>` (khuôn `LiveRulesCatalog`).
     - `C5Urls` do `LiveEndpoints.UrlsOn` dựng từ `Platform:PublicOrigin`: `api_domain` = `https://host/`, sport = `…/gw/live/sport/`,
       refresh-money, ranking `…?gameId=`, `wss://host/ws/c5-live`, `wss://host/ws/c5-chat`, stream-token.
     - Dựng một lần lúc khởi động. JSON viết bằng bộ mã hoá mặc định (mọi ký tự ngoài ASCII thành `\uXXXX`), vì `atob` trả mỗi byte
       một ký tự: byte UTF-8 của chữ Việt sẽ vỡ. Không phải ASCII hoặc hai bundle trùng tên ⇒ host không khởi động.
   - **Vé:** `LiveAgentTickets.IssueAsync` nay trả `null` khi login đã kết thúc (giữa lúc kiểm token và lúc phát) ⇒ Api trả `status:500`.
     `LiveAgentTicketSweep` (worker, mỗi giờ, bất kể `Live:Enabled`) xoá vé hết hạn — module Live tự dọn bảng của mình, không chạm
     `IdentityHousekeeping` (ranh giới schema). Không giới hạn số lần gọi: mỗi lần tải trang một vé, sống tối đa 12 h rồi bị dọn.
   - **Chưa làm:** stream-token (C3a.2; URL đã có trong `C5Urls`, đường trả 404 tới lúc đó).
   - **Cho làn game (họ B):** Sicbo và Baccarat dựng URL refresh-money / ranking bằng `sub_api_domain + <tên miền cắt từ api_domain> +
     đường` (`C5SBL_Define.ts:212-238`). Với `api_domain` của ta, phần cắt ra hỏng (`"example/.undefined"`), nên làn phải vá client
     để trỏ thẳng `C5Urls.RefreshMoney` / `C5Urls.Ranking`.
   - **Kiểm:** `LiveEndpointContractTests` (Api thật trên PG thật) 5/5 — vé của đúng login người gọi ở cả hai cách viết đường, đăng xuất xong thì token và vé đều hết; số dư đúng của người gọi (người kia vừa gửi két 1 tr); ranking; CONFIG qua `atob` nguyên vẹn, bundle lạ 404 rỗng; hai bundle trùng tên không khởi động. `LiveAgentTicketsTests` 2/2.
   - **Đột biến (ĐỎ, khôi phục sha256 khớp):** M43 ghi CONFIG bằng UTF-8 thô (bộ mã hoá nới, bỏ chốt ASCII) ⇒ bài CONFIG đỏ (12/307 byte ngoài ASCII); M44 phát vé theo `PlayerId` thay vì `LoginId` ⇒ bài get-token đỏ (vé ra tên người kia — bài sắp thứ tự đăng ký/đăng nhập để hai số này khác nhau, và tự khẳng định điều đó).
3. **Socket game `/ws/c5-live`** ở GameHost:
   - vé kiểm trước khi nâng cấp; JSON văn bản; một người ghi, hàng gửi có trần;
   - sổ socket; xả 1012; đá khi phiên kết thúc;
   - giao diện cho làn `IC5LiveGame` (gid, các `gameId` trên dây, lệnh theo `code`, khung "trạng thái hiện tại" cho nhịp 1 s);
   - bài host với game giả: nối bằng vé, `code` tới đúng gid, im 1 s ⇒ có khung.

   **ĐÃ LÀM** (`Platform.GameHost/Games/Live/C5/`):
   - **Giao diện cho làn** (`IC5LiveGame`):
     - `GameId` (323…), `WireGameId` = `gameId` trong URL của trang, đúng từng ký tự (`bc_77784`; Rồng Hổ là `dt_314`, `C5_RHLDefine.ts:113, 208`).
     - `Seat(socket)` ⇒ `IC5LiveSeat` với hai lời gọi, chạy trên MỘT vòng việc, mỗi lần một lời gọi:
       - `TellAsync(view, heartbeat)`: bàn như host đọc. Lần đầu là lúc mở. Không phải nhịp tim ⇒ kể phần đổi; nhịp tim ⇒ khung "bàn lúc này".
       - `HandleAsync(code, json)`: lệnh của trang. `gameId` trong lệnh do seat xét: họ không luôn gửi đúng `gameId` của URL.
     - Seat gửi bằng `socket.Send(JsonNode)`. Seat ném lỗi ⇒ đóng 1011 (không phục vụ tiếp một game ở trạng thái không ai biết).
   - **Vào cổng** `/ws/c5-live` (Caddy `/ws/*`), tham số đọc theo tên:
     - `gameId` không phải game nào ở host ⇒ 404; host đầy hoặc đang xả ⇒ 503.
     - `token` = vé agent, đọc qua cửa DB của host TRƯỚC nâng cấp; đọc không được ⇒ 503 (vé có thể tốt, trang mở lại cùng URL).
     - Hai game trùng `WireGameId`, hoặc game mà host không đọc bàn (chưa có luật) ⇒ host không khởi động.
   - **ĐỔI so với kế hoạch: vé không còn ai đứng sau KHÔNG trả 401.**
     - Lý do (đọc mã client):
       - Họ B (Sicbo, Baccarat) và họ C (Rồng Hổ, Tài Xỉu JP) nối lại bằng CÙNG URL, tức cùng vé
         (`C5SBL_GameController.ts:864-869`, `C5_RHLViewController.ts:772-778`) ⇒ với 401, hai họ này thử lại mãi.
       - Hai họ có nhánh riêng cho trường hợp này: B đọc `"Anonymous" == user || 400 == code` ⇒ xin vé mới
         (`C5SBL_WebSocketHandler.ts:16-20`); C có `ANONYMOUS_NETWORK = 400` và đọc `user == "Anonymous"` ⇒ đóng game
         (`C5_RHLDefine.ts:48`, `C5_RHLViewController.ts:569, 748`).
     - Vì thế: nhận nâng cấp, gửi `{"code":400,"user":"Anonymous"}`, đóng 1008 "login ended".
     - Họ A (Bầu Cua, hai Xóc Đĩa) không có nhánh này: khung bị bỏ qua, và lần nối lại sau đó tự xin vé mới
       (`C5BCLGameController.ts:95-106`).
   - **Khi login kết thúc lúc đang mở** (bus `login.ended`, `player.locked`, `C5LiveBus`): cùng khung 400, rồi đóng 1008.
     - Login hết âm thầm (quá hạn, không dùng) ⇒ socket còn xem bàn, nhưng không cược được: lô cược xét login trong giao dịch sổ cái
       (`LiveBetRefusal.SessionEnded`, khuôn cc30).
   - **Nhịp tim** (`C5LiveSocket.Heartbeat` = 1 s): không gửi gì trong 1 s ⇒ seat được hỏi "bàn lúc này".
     - Mỗi họ tự đóng socket im lặng: C sau 3 s (`C5_RHLNetworkController.ts:66-75`), B sau khoảng 6 s
       (`C5SBL_GameController.ts:851-858`), A sau 10 s (`C5BCLNetWorkHandler.ts:223-226`).
     - Hẹn giờ tính từ khung cuối HOẶC nhịp tim cuối, nên seat không có gì để nói chỉ bị hỏi mỗi giây một lần, không lặp vòng.
   - **Truyền tải** (khuôn `LoDeChatSocket`): JSON văn bản, một người ghi, hàng gửi 256, tối đa 16 KB một tin, 20 tin rồi 1 tin mỗi 250 ms. (live-core-13: socket GAME C5 lấy ngân sách theo game — `IC5LiveGame.MessageBudget`, mặc định 20 + 4/s — và vượt mức thì GIỮ LẠI tin thay vì đóng; socket chat vẫn như cũ.)
     Lệnh = đối tượng JSON có `code` nguyên; còn lại bỏ qua. Sổ socket `C5LiveSockets`: xả 1012 rải trong `SocketDrain.Window`, đứng
     sau các người lái ván Live.
   - **Cho làn game (khi vá `loginAccessToken`, Q10 = B):**
     - Họ B tự hỏi vé mới khi `tokenExpireTime` (mốc ms) đã qua (`C5SBL_GameController.ts:286, 759`).
     - Họ C tự đóng game khi `expireIn` đã qua (kiểm mỗi 2 s, `C5_RHLViewController.ts:554-560`).
     - Vá phải đặt hai mốc này không sớm hơn hạn vé (tối đa 12 h, theo login). Đặt sai thì trang tự thoát hoặc xin vé liên tục.
   - **Kiểm (host thật + PG thật, game giả của bài `EchoGame`):** `SocketGatewayTests.C5Live.cs` 3/3:
     - mở bằng vé, lệnh tới đúng game với đúng login, hai giây im lặng ⇒ hai nhịp tim, Dealer mở ván ⇒ kể phần đổi, seat ném lỗi ⇒ 1011;
     - game lạ 404; vé rỗng, vé rác, vé của login đã đăng xuất ⇒ khung 400 rồi 1008;
     - đăng xuất nơi khác ⇒ chỉ socket của login đó bị đóng; xả ⇒ 1012.
     - Kèm bài đầu–cuối Live của C3a.3 (2 ca) vẫn xanh.
   - **Đột biến (ĐỎ, khôi phục sha256 khớp):**
     - M46 bỏ nhịp tim ⇒ bài mở trang đỏ (chờ khung nhịp tim quá hạn).
     - M47 bus bỏ qua `login.ended` ⇒ bài login kết thúc đỏ.
     - M48 vé chết trả 401 trước nâng cấp ⇒ bài vé đỏ ("Incomplete handshake, status code: 401").
4. **Socket chat `/ws/c5-chat`** tối thiểu, giữ mở: `FRONT_ROOM_DATA` ⇒ `BACK_ROOM_DATA{body:{messages:[]}}` (Q7: không proxy chat).

   **ĐÃ LÀM** (`C5ChatSocket`, `C5LiveHosting.ChatPath`):
   - `/ws/c5-chat?access_token=&room_id=`: cả ba họ gắn **vé agent** vào `access_token` (`C5BCLConfig.ts:65-67`,
     `C5SBL_ChatController.ts:62-64, 87`, `C5_RHLDefine.ts:211-213`).
     - Vé đọc như ở socket game; đọc không được ⇒ 503.
     - Vé không còn ai ⇒ **401** trước nâng cấp: không họ nào có nhánh cho chat từ chối, socket game đã báo trang (khung 400), và
       lần nối lại sau mở cả hai socket bằng vé mới. `room_id` bị bỏ qua (không chở phòng nào).
   - `FRONT_ROOM_DATA` ⇒ `{"type":"BACK_ROOM_DATA","body":{"messages":[]}}`: cả ba họ đọc `body.messages`
     (`C5BCLChatController.ts`, `C5SBL_ChatController.ts`, `C5_RHLChatViewController.ts:78-84`). Tin của người chơi (`FRONT_MESSAGE`)
     bị bỏ (Q7).
   - Cứ `KeepAlive` = 30 s gửi `{"type":"PONG"}`, loại có sẵn trong chat họ B (`C5SBL_Define.ts:35`); họ A và C bỏ qua nó.
     - Lý do: Bầu Cua và hai Xóc Đĩa nối lại chat im lặng sau 60 s, và mỗi lần đó **hiện màn chờ**
       (`C5BCLChatNetworkHandler.ts:51, 83, 159-162`), người chơi thấy được.
   - Login kết thúc (bus) ⇒ đóng 1008; chung sổ `C5LiveSockets` với socket game (giao diện `IC5Socket`), nên xả 1012 như nó.
   - **Kiểm:**
     - `C5ChatSocketTests` 1/1 (đơn vị, `SocketPair` + `FakeTimeProvider`): phòng rỗng; tin bị bỏ; tua 30 s ⇒ `PONG`, hai lần;
       login kết thúc ⇒ 1008.
     - Bài host về vé: chat mở bằng vé tốt và được phòng rỗng; vé của login đã đăng xuất ⇒ 401.
   - **Đột biến (ĐỎ, khôi phục sha256 khớp):** M49 bỏ `PONG` ⇒ đỏ; M50 bỏ câu trả lời phòng ⇒ đỏ.
5. **get-bid `c5_config`** (khoá socket / chat / vé của Bầu Cua và Xóc Đĩa JP), bài vàng sửa theo.

   **ĐÃ LÀM** (`C5BootConfig` trong `BootWireModels.cs`, dựng ở `ClientConfigEndpoints.BuildGetBid`):
   - `c5_config` của get-bid (đi vào `GameConfigManager.c5Config`, `BEConfigLoaderView.ts:458`) có ba khoá Bầu Cua live đọc trước giá trị
     mặc định endpoints.json của nó (`C5BCLGameController.ts:66-78`):
     - `c5_baucualive_ws_url` = `wss://host/ws/c5-live`;
     - `c5_chat_ws_url` = `wss://host/ws/c5-chat`;
     - `c5_stream_token_api_url` = `https://host/gw/live/c5/stream-token` (phục vụ từ C3a.2).
   - Lợi: URL dựng từ `Platform:PublicOrigin` lúc chạy, làn không phải ghi cứng URL vào endpoints.json theo từng bản phát hành. Đường
     socket khai MỘT lần cho cả Api lẫn GameHost (`C5Paths`, `Platform.Infrastructure/Games/Live/Shell/`).
   - **Không thêm khoá cho Xóc Đĩa JP:** nó chỉ đi đường `c5_config` khi `S_GAME_CONFIG` có `api_domain`
     (`C5XDLJPGameController.ts:67`), mà `swebv363` của ta không có ⇒ nó luôn đọc CONFIG_URL (bước 2). Không đụng `swebv363`.
   - **Cho làn Bầu Cua:** `parseBrandConfig` lấy `api_domain`, `sport_domain` từ `S_GAME_CONFIG` (không có) ⇒ lùi về endpoints.json
     `c5-baucua-livestream.ID_DOMAIN_URL` / `.SPORT_DOMAIN_URL`; làn điền hai giá trị đó (`C5Urls.ApiDomain`, `C5Urls.SportDomain`).
   - **Kiểm:** `BootRouteGoldenTests` 5/5 (bài vàng có ba khoá); `Platform.Api.Tests` 94/94; `LiveEndpointContractTests` 5/5.
   - **Đột biến (ĐỎ, khôi phục sha256 khớp):** M54 đổi tên khoá `c5_baucualive_ws_url` ⇒ bài vàng đỏ.

### 6.3 Vé video — C3a.2: V-B cho cả 9 game (✅ ĐÃ LÀM, LIVE prod 13/11 trong đợt Live #1 — main `030f1fb5`, `LIVE_VIDEO_ENABLED=true`; vá client #38 `7dabbaeb` trong release `2cc518698b16e1ee`)

**Chủ duyệt 13/11** (qua lead): CSP (c) `frame-src 'self' https:`, chỉ `frame-src` nới; vé chỉ trả khi công tắc game mở; V0 đo trước
(P1 bị chặn thì dừng); V387; bài canh CSP Playwright.

**V0 — kết quả** (game-live, 13/11, chỉ đọc):
- P1: cả 8 trang player operator KHÔNG có `X-Frame-Options` / `frame-ancestors`, phát được dưới CSP (c); dưới CSP cũ bị chặn (đối chứng).
- P2: vé mint với pid 4 phát trên web-mobile ⇒ broker không mint theo platform.
- P3: vé Sunwin sống 1800 s, C5 300 s. Kết nối đang mở sống qua `exp`; kết nối MỚI với vé hết hạn ⇒ 4903. Upstream có thể trả lại vé cũ
  còn sống (một vé 433 s tuổi) ⇒ hạn lấy từ claim `exp` của chính JWT.
- P4: thiếu `allow="autoplay; fullscreen; encrypted-media"` thì trang 305 câm ⇒ K3 bắt buộc.
- Vé không khoá IP: CDN phát thẳng từ IP VPS.

**Đã làm** (khác plan dưới đây ở các điểm in đậm):
- **V387** (`20261113190000_LiveVideoPages`): `game.live_video_token` thêm `player_page` (NOT NULL), `player_page_nosound`, `expires_at`
  (NOT NULL); CHECK trang = `https://host/đường` (không query, không fragment, không thông tin đăng nhập); `obtained_at ≤ renew_at ≤
  expires_at`. Xoá các dòng cũ (cache, prod chưa từng ghi).
- **Resolver** đọc 8 đường trang của operator như client chọn (`GameConfigManager.ts:494-524`): `streamUrls.stream` / `j_stream` khi có
  `streamUrls`, không có thì tầng trên; khoá thiếu ⇒ mặc định của client; đường không phải đường tương đối thuần (scheme, query, `..`,
  `//`) bị bỏ. `LiveConfig.Stream` / `JStream` (`LivePlayerPaths`), `SunwinPageOf(gid, provider, sound)`, `C5PageOf(game)`.
  `TaiXiuPlayerPath` / `XocDiaPlayerPath` của monitor không đổi.
- **Broker** (`LiveTokenBroker`, worker): mỗi **15 s** (`Live:Video:CheckEvery`) gia hạn vé đến hạn của 305/306 (auth-stream) và 7 bàn C5
  (`C5VideoClient`, `site` = tên miền operator). Đến hạn = chưa có, đã qua **2/3 tuổi còn lại lúc lưu**, hoặc trang đã lưu khác trang
  tên miền hiện hành cho (xoay tên miền ⇒ cả 9 gia hạn). Hạn = `exp` của JWT (`LiveVideoTickets.ExpiryOf`); vé không đọc được `exp`, hoặc
  đã hết hạn lúc về ⇒ không lưu, vé cũ giữ tới hạn. Một game lỗi không chặn game khác; không log vé. `VideoTokenLifetime` bỏ.
- **live-core-5 — broker chờ lần đọc cấu hình đầu** (lead thấy trên prod 13/11, lead duyệt): khởi động lại, resolver còn là
  `LiveConfig.Default` (`web.sunwin.airforce`) ⇒ mọi vé đã lưu (trang `.report`) trông như "xoay tên miền" ⇒ broker mint lại cả 9 trên
  tên miền mặc định, rồi khoảng 1 phút sau mint lại lần nữa trên tên miền thật; nếu tên miền mặc định đã chết thì video câm giữa hai lần.
  Giờ resolver có `HasResolved` (đọc được ít nhất một lần, hoặc `Seed`), broker KHÔNG mint gì khi chưa đọc, trong tối đa
  `FirstConfigWait` = 5 phút tính từ lượt đầu (lần đọc lúc khởi động + một lần thử lại sau 3 phút); vé đã lưu phát tiếp trong lúc chờ.
  Quá hạn mà vẫn chưa đọc được (nguồn cấu hình chết) ⇒ mint trên tên miền mặc định như trước, báo một dòng cảnh báo.
- **B1** `POST /api100/gameapi/public/livestream/auth-stream` (Api): access token của sảnh (như mọi api100; không có ⇒ 500); chỉ 305/306;
  trả `{status:0, data:{streamName, token, provider, url, urlNoSound}}` khi vé còn mở kết nối thêm **30 s** (`OpeningTime`) VÀ công tắc
  game mở (một câu lệnh: `ReadPlayableVideoTokenAsync`); ngoài ra `{status:1}`. `Cache-Control: no-store`.
- **B2** `POST /gw/live/c5/stream-token`: tìm bàn theo `groupId` VÀ `streamId`; **không đòi token** — trang gửi REFRESH token ở đó
  (`C5BCLHttpNetworkHandler.ts:101`), và mint của upstream cũng không đòi gì; vé vẫn chỉ trả khi game mở. `site` không đọc. Trả
  `{success:1, data:{token, url}}` hoặc `{success:0}`.
- **B4:** compose `Live__Video__Enabled: "${LIVE_VIDEO_ENABLED:-false}"` (worker), `.env.example`. Lead bật khi chủ duyệt.
- **CSP** (c) trong `deploy/caddy/Caddyfile` và hai bản chép (`deploy/scripts/caddy-selftest.sh`, `e2e/stub/client-front.mjs`).
- **Site dashboard vào repo** (lead 13/11): khối `livestream.varder4.online` chỉ có trên VPS (deploy `checkout --force` từng xoá nó, 10/11)
  giờ là `livestream.{$PLATFORM_SITE_HOST}` trong Caddyfile, nội dung y bản đang chạy (`git diff` của `/opt/platform`): HSTS, nosniff,
  Referrer-Policy, `header -Server`, `reverse_proxy live-monitor:8899` + hai `header_down Location`. Site riêng ⇒ KHÔNG nhận CSP của client
  (Caddy không dùng chung header giữa các site); không tự đặt CSP mới cho dashboard (của game-live). Khối aesexy không đưa vào.
  Cron `resolve-domains.py` (game-live) sửa đích của hai `header_down` khi operator xoay: giữ đúng định dạng dòng (hai TAB) — NHAT-KY.
- **Vá client #38** (`live-core/client` = `7dabbaeb`, `VA-CLIENT.md`): K1 + K2 + K3 như plan.
- **Kiểm:** `LiveVideoTests` 13, `LiveVideoEndpointTests` 2, `LiveRegistrationTests` +1, `DeployConsistencyTests` +2, bài canh
  `e2e/live-video-csp.mjs` 10 phép; đột biến M78–M87 đỏ hết (NHAT-KY).
- **Chưa làm:** e2e client thật cục bộ (trang 305/306 / một bàn C5 tạo iframe) — thay bằng bài canh CSP + kiểm cú pháp; chủ thử phát thật
  trên prod sau deploy.

**Plan đã duyệt** (giữ nguyên để đối chiếu):


**Đo C3a.1** (game-live, 13/11; ở tầng WebSocket H5Live, không giả Origin):
- **305/306:** vé `auth-stream` khoá theo tên miền operator. Phát từ origin khác ⇒ đóng 4903 "Security error", 0 khung; chỉ chảy khi
  trang player phục vụ từ tên miền operator.
  - Vé không khoá IP, không khoá người.
  - Mint vé mới không giết vé đang phát ⇒ một vé mỗi game dùng chung cho mọi người xem.
- **C5:** API mint (`POST …/api/v1/stream/`) chỉ nhận `site` trong danh sách của operator. `site` = tên miền operator ⇒ 200 và phát;
  `varder4.online` / `livestream.varder4.online` ⇒ 400. Chú thích "site tự do" trong `C5VideoClient` là sai.
- ⇒ **V-A bất khả thi cho cả 9 game. V-B:** trang player của chính operator, trên tên miền operator hiện hành (resolver), nạp trong
  webview của client (trên web là một `<iframe>`).
  - Video đi thẳng từ Nanocosmos tới trình duyệt người chơi: VPS không tốn băng thông (§0).
  - `BAN-GIAO-LAN-LIVE.md:111` ("Nanocosmos không khoá theo origin") sai với 305/306.

**V0 — đo thêm trước khi làm** (game-live, chỉ đọc):
- **P1 — nhúng được không:** trang player operator có cho nhúng từ origin khác không (`X-Frame-Options`, CSP `frame-ancestors` trong câu
  trả lời của trang). Bị chặn ⇒ bản web KHÔNG làm V-B bằng iframe được, chỉ app native: dừng, báo chủ.
- **P2 — platformId:** broker hôm nay mint với `platformId` 4; client web-mobile gửi 5 (`GamePlatformManager.ts:61-63`). Vé mint với 4
  có phát trên web-mobile không? Không ⇒ broker mint cả hai.
- **P3 — tuổi thọ vé thật:** các nguồn nói từ 1 tới 30 phút. Broker phải làm mới trước hạn, vì client chỉ nạp lại video ở mỗi 1950, không
  theo giờ.
- **P4 — có tiếng tự chạy:** video có tiếng có tự chạy trong iframe khác origin không. Iframe của `cc.WebView` không có thuộc tính `allow`
  (engine tạo), nên có thể cần `allow="autoplay; fullscreen; encrypted-media"` như dashboard.

**Lõi (backend):**
- **B1 — Api `POST /api100/gameapi/public/livestream/auth-stream {gameId, platformId}`** (đúng đường client gọi:
  `GameConfigManager.ts:623-625`; hôm nay 404).
  - Xác thực bằng access token của người chơi, như mọi lệnh api100. Chỉ 305 và 306 đi đường này.
  - Trả `{status:0, data:{streamName, token, provider, url}}` từ `game.live_video_token`. `url` là trang player operator TUYỆT ĐỐI (ô mới,
    client vá đọc; client cũ bỏ qua ô lạ).
  - Vé chưa có hoặc quá hạn ⇒ `{status:1}`: client im, không video (`TaiXiuLiveStreamController.ts:999-1012`).
  - 🔴 Không log vé, token hay URL có vé (vé nằm trong query).
- **B2 — C5 `POST /gw/live/c5/stream-token {groupId, streamId, site}`** (đường `c5_config` đã khai, hôm nay 404): bỏ qua `site` của client
  (là tên miền ta, sẽ bị 400). Trả vé đã mint cho `site` operator, kèm `url` trang player tuyệt đối.
- **B3 — broker (worker):**
  - mint thêm vé C5 cho 7 bàn (`C5VideoClient` có sẵn, chưa đăng ký), khoảng mỗi 2 phút (vé C5 sống ~5 phút);
  - vé 305/306 làm mới theo P3;
  - mỗi vé lưu kèm nơi phát: tên miền + đường trang, cả bản `nosound` và `j_stream`. Hôm nay resolver chưa đọc các khoá `_nosound`,
    `j_stream`; chỉ worker biết tên miền hiện hành, Api đọc nó qua kho.
  - Migration V387: thêm cột trang player vào `game.live_video_token`.
- **B4 — bật:** `Live:Video:Enabled` trong compose (hôm nay tắt), lead bật khi chủ duyệt. Video chỉ trả khi công tắc game Live mở (đề xuất).
- Mã chết không xoá, chỉ báo: `game.live_token_vault` (V351) không còn ai ghi; `LiveTokenVault.ReadVideoToken*` chưa ai gọi (B1 sẽ gọi).

**Client** (vá client mới, Q10 = B: sửa ở nguồn, build lại, ghi `VA-CLIENT.md`):
- **K1 — 305/306:** bốn hàm dựng URL (`GameConfigManager.ts:494-524`; trên trình duyệt hôm nay luôn ghép `location.href` của ta). Có
  `data.url` thì dùng nó, cộng các tham số sẵn có (`platform=browser`, `isMuted`, `putButtonSoundInLeft`); không có thì như cũ.
- **K2 — C5 (7 bundle):** URL trang (`location.href` + `VIDEO_WEB_URL`, vd. `C5BCLConfig.ts:39, 61-62`) đổi thành URL tuyệt đối từ câu
  trả lời stream-token. `site` client gửi không còn ý nghĩa.
- **K3 — iframe (nếu P4 cần):** đặt `allow="autoplay; fullscreen; encrypted-media"` trước khi gán URL. Không đổi tên thuộc tính prefab
  (`webView`, `webViewPrefab`, `parent_webview`).
- Lớp phủ (`setDealerName`… qua `postMessage(…, "*")`) chạy được khác origin: không đổi.

**CSP — chủ chọn.** Sự thật trước:
- CSP là MỘT header cho mọi câu trả lời (`deploy/caddy/Caddyfile:49`). Client là MỘT tài liệu (`index.html`; mọi game là một bundle trong
  nó). ⇒ Nới là nới cho cả app client, không thể chỉ cho trang Live, trừ khi tách trang Live ra tài liệu riêng (đổi lớn, không đề xuất).
- **Chỉ `frame-src` cần nới.** Trang operator chạy trong origin của nó: mọi kết nối của nó (WS, media, script Nanocosmos) theo CSP của
  chính nó. `connect-src` / `media-src` của ta chỉ quản yêu cầu của tài liệu ta, mà client không tự kéo video. Kiểm bằng e2e (dưới).
- 302 cùng origin không lách được: CSP xét cả đích chuyển hướng.
- Caddyfile bị deploy ghi đè ⇒ mọi thay đổi đi qua repo.

| | `frame-src` | Phần chạy thêm | Đánh đổi bảo mật |
|---|---|---|---|
| **(a)** chặt nhất | `'self'` + đúng các host operator hiện hành | resolver ghi danh sách host ra tệp hoặc env; Caddy đọc và reload khi tên miền xoay (một tiến trình + quyền reload Caddy trên VPS) | chỉ host operator nhúng được; xoay mà chưa reload ⇒ video tối tới khi reload |
| **(b)** giữa | `'self'` + mẫu đuôi ổn định `https://*.<đuôi>` | không | CSP chỉ cho `*` ở nhãn trái nhất; các lần xoay đã thấy đổi cả đuôi (`web.sunwin.airforce` → `web.sunwin.report`) ⇒ hôm nay KHÔNG có đuôi ổn định; chỉ dùng được nếu operator giữ đuôi |
| **(c)** lỏng nhất | `'self' https:` | không | tài liệu ta nhúng được mọi trang https; không mở thêm script, kết nối hay media cho tài liệu ta; rủi ro chỉ khi một URL người chơi nhập lọt vào webview (hôm nay không thấy đường nào — bài canh giữ) |

Đề xuất **(c)**: đơn giản, chịu xoay tên miền, không mở script/kết nối, kèm hai bài canh — iframe `http:` vẫn bị chặn; không đường client
nào nạp URL người chơi nhập vào webview. Chọn (a) nếu chủ muốn chặt nhất và chấp nhận phần chạy thêm trên VPS.

Bài canh CSP hiện có (Playwright `securitypolicyviolation` + phiên CDP riêng) giữ nguyên: nó kiểm tài liệu ta; khung operator đã được
phép nên không làm nó đỏ, còn mọi vi phạm khác vẫn đỏ.

**Kiểm:**
- **Api:** bài hợp đồng auth-stream và stream-token: đúng từng ô; `{status:1}` khi chưa có vé; cần đăng nhập; gid lạ bị từ chối. Bài canh
  log: không vé, không URL có vé.
- **Worker:** broker C5 ghi đủ 7 hàng kèm trang player; vé quá hạn không được trả.
- **e2e client thật cục bộ:** trang 305/306 và một bàn C5 tạo iframe với URL tuyệt đối của operator; 0 vi phạm CSP ở tài liệu ta. Với CSP
  cũ thì đỏ (đột biến).
- **Phát thật:** chủ thử trên prod sau deploy (CI không phát được).
- **Đột biến:** trả vé không cần đăng nhập; trả vé quá hạn; CSP về `'self'`.

**Bước:** V0 đo → B1–B3 (+ V387) → K1–K3 (repo client) → CSP theo lựa chọn → e2e → lead deploy, bật `Live:Video:Enabled` → chủ thử.

**Hỏi chủ:**
1. CSP: (a), (b) hay (c)?
2. Video chỉ trả khi công tắc game Live mở? Đề xuất: có.

### 6.4 Công tắc

9 công tắc ĐÓNG ở V356 (§5.1); sửa `GameSwitchTests` (39 → 48), `GameStatusCoverageTests` (bảng ván của ta có `status`, `opens_at`,
`closes_at` ⇒ vào `GameSwitches.StatusSql`). Làn game không thêm công tắc.

### 6.5 Công cụ ván giả

- Lệnh worker `live-fake-round <gid> --result <raw> --bet-seconds N --reveal-after M` ghi phase 1 rồi phase 2 qua `LiveRoundStore`;
  **chỉ chạy khi** `Live:Fake:Allowed=true` (compose không bao giờ đặt) và `Live:Enabled=false`; `session_id` trong dải dành riêng
  (≥ 9·10¹⁵) để không bao giờ đụng mã upstream.
- Bản thư viện `LiveFakeFeed` cho bài host và e2e client thật cục bộ.
- **Đã làm (C3a.4):**
  - `LiveFakeFeed` (`Platform.Infrastructure/Games/Live`) ghi qua `ILiveRoundStore` như feed: `OpenAsync`, `RevealAsync` (`result`
    = `{"result": raw, "fake": true}`), `PlayAsync`. Số ván giả = 9·10¹⁵ + mili-giây của đồng hồ, vẫn dưới 2^53 − 1 cho client.
  - `Refusal(cấu hình)`: chỉ cho khi có `Live:Fake:Allowed` và KHÔNG có `Live:Enabled`.
  - Lệnh worker `live-fake-round <gid> --result <raw> [--bet-seconds 1-600] [--reveal-after 0-600]` (mặc định 30 s / 5 s) in một
    dòng JSON. Thoát 0 xong, 3 bị từ chối, 4 không chạy được.
  - Bài canh `DeployConsistencyTests`: compose và `.env.example` không bao giờ có `Live__Fake*` / `LIVE_FAKE*`.
  - Kèm theo, ở kho: `OpenNextAsync` chỉ chọn ván Dealer pha 1 **còn hạn cược**. Trước đó một ván pha 1 mang số cao mà hết hạn (ván
    upstream không bao giờ kết, ván giả mà người ghi bị dừng) chặn mọi ván sau nó: kho chọn ván số cao nhất rồi thấy hết cửa sổ.

### 6.6 Chat của ta (live-core-3; chủ duyệt 2026-11-13)

- **Không chép chat upstream.** Phòng một game ở `game.live_chat` (V386): dòng người chơi + dòng tip (tip chỉ trỏ `live_tip`, không có
  tiền); giữ 7 ngày, worker quét mỗi giờ (`LivestreamChatSweep`).
- **Mỗi host một `LivestreamChat`** (tên `LiveChat` đã là chat kể của Tài Xỉu / Xóc Đĩa thường):
  - phòng do làn đăng ký (`LivestreamChatRoom`: gid, `room_id` C5, luật của trang);
  - lõi cố định: cắt khoảng trắng, dòng phải hiện được (`TaiXiuChatCommand.Line`), 3 dòng rồi 1 / 2 s mỗi người, số dư đọc từ sổ cái;
  - bơm đọc dòng mới mỗi 500 ms, được đánh thức ngay khi chính host ghi;
  - đọc theo con trỏ `(after, seen)` như `LiveChat.LateCommits` của Tài Xỉu: dòng commit sau một dòng mới hơn (dòng tip commit cùng tip)
    vẫn được kể; dòng đọc trễ hơn 60 s là lịch sử, không kể trực tiếp;
  - bot của làn: `Tell`, trong bộ nhớ host, không DB.
- **Socket chat C5:** `room_id` ⇒ phòng; khung theo client cả 7 bàn — dòng `BACK_MESSAGE`, tip `BACK_USER_EVENT DEALER_TIPS`, lỗi
  `BACK_ERROR` chỉ người gửi, lịch sử `BACK_ROOM_DATA` cũ trước. Phòng không ai đăng ký ⇒ câm như C3b bước 4.

### 6.7 Vỏ thứ ba — làn không nói Dual cũng không nói C5 (live-core-12; Volta 313/325)

- **Đường riêng:** `ILiveRoutes { void Map(WebApplication app); }` (`Platform.GameHost.Games.Live`), dòng `LiveGameCatalog` của làn đăng ký;
  `LiveRoutes.MapLiveRoutes` gắn mọi cái MỘT lần sau `MapC5Live` (Program.cs đổi một lần, ở lõi); một lớp đăng ký hai lần ⇒ host không
  khởi động. Đường từ ngoài dưới `LiveRoutes.AddressPolicy` (giới hạn theo địa chỉ của trang live, đăng ký ở `AddLiveAddressLimit`).
  Caddy chuyển đường của làn tới gamehost — lead sửa theo danh sách làn đưa.
- **Số phận một lệnh (Q-L2):** `LiveDeskAnswer.RequestId` ở MỌI câu trả lời (huỷ chờ sau khi giao lệnh ⇒ `LiveBetCanceledException`
  mang ván + mã); `ILiveBetDesk.ReadRequestAsync(gid, người chơi, ván, lệnh)` ⇒ `LiveBetStore.ReadRequestFateAsync`, MỘT câu lệnh (trạng
  thái ván của game + dòng `live_bet` của lệnh, cùng một ảnh chụp): dòng của người đó trong ván đó ⇒ `Taken`; dòng ở ván/người khác hay
  ván không có/khác game ⇒ `Unknown` (hỏi sai — soát vòng 1); không có dòng nào mà ván ta không còn `Open` ⇒ `NotTaken` (mọi lô giữ ván `FOR SHARE`, việc đưa ván ra khỏi `Open` chờ chúng, trigger V356
  cấm ghi cược khi ván không mở ⇒ không lô nào vào được nữa); còn lại ⇒ `Unknown` (ván còn mở: bộ ghi có thể gửi lại cùng khoá; ván không
  còn: P7b nén cược cùng ván). Quy tắc 10: không bao giờ "thất bại" cho một lệnh có thể đã vào.
- **get-bid `sport_domain`** = `…/gw/live/sport/` (get-token vé agent của lõi): Volta đọc `getSportDomainURL() + "?command=get-token"`
  (`volta_game/…/VoltaConfig.ts:70`, `volta_balance/…/JVoltaConfig.ts:71`); trước đó `""` ⇒ get-token hỏng. Bài vàng `BootRouteGoldenTests` sửa theo.
- **Chẩn đoán kết quả (tuỳ chọn):** `ILiveResultDiagnosis` trên lớp luật (như `ILiveJackpotRules`); người lái ghi log cảnh báo kèm mã khi
  đóng băng ván vì `UnreadableResult`, sau COMMIT, không bao giờ ném. Không bảng mới. Volta tỷ lệ cố định 1,98 (chủ chốt) ⇒ lõi không lưu
  tỷ lệ theo cược.

## 7. C4 — Bàn giao khung

`docs/THIET-KE-LIVE.md` (tệp này, bản chốt) + `docs/HUONG-DAN-VIET-GAME-LIVE.md`: cài `ILiveRules`, thêm dòng vào `LiveRulesCatalog`,
đăng ký plugin Sunwin / lệnh C5, khoá get-bid/endpoints, vé video, ván giả, bài test mẫu, tệp dùng chung được chạm. Tag `live-core-1`.

**ĐÃ LÀM (2026-11-12):**
- `docs/HUONG-DAN-VIET-GAME-LIVE.md`: lõi cấp gì; làn viết gì (luật, game Sunwin, game C5, trả lời lệnh cược, cấu hình trang, vá
  client); ván giả; kiểm; ràng buộc; tệp dùng chung; bảng tra 9 bàn. Phần video ghi rõ "chưa có, sẽ đến" (lead: không làn nào tự
  chế vé video).
- Chỗ cắm thêm cho các làn: `LiveGameCatalog` (`Platform.GameHost/Games/Live/`). Mỗi game Sunwin (`IDualGame`) hoặc C5
  (`IC5LiveGame`) là MỘT dòng, đăng ký trong `AddLiveMoney`, nên không làn nào phải sửa `Program.cs`.
- Tag `live-core-1` gắn trên commit C4 (lead chốt: không chờ video).

**live-core-2 (2026-11-13; các làn 305, 306, 323 hỏi qua lead):**
- **Số người:** `LiveTableRead.Players`, `PlayersByGate`, trong cùng câu đọc bàn.
- **Lịch sử cược trong game:** `LiveBetStore.ReadPlayerRoundsAsync(gid, người, skip, limit, inPlayToo)`.
  - Chỉ vị thế của chính người đó; đi theo chỉ mục `ix_live_bet_player_player`; không cần migration, vì P7b đã giới hạn bảng còn 30 ngày.
  - Ván đã nén thì không còn.
- **Lỗi thật sửa:** `htr` đúng 100 dòng làm client Tài Xỉu chết (`TaiXiuLiveStreamController.ts:1199`). `LiveTables` giữ 200 kết quả và
  không bao giờ đưa đúng 100.
- **Giờ mở ván Dealer:** `LiveDealerRound.OpensAt`, `LiveResult.OpensAt`.
  - Feed Sunwin ghi `st` của từng dòng `htr` vào `bet_open_at`, chỉ khi ô đó còn trống (`ILiveRoundStore.SettleFromHistoryAsync`).
  - Phương thức có cài đặt mặc định, nên kho của live-monitor không phải sửa.
  - `bet_open_at` không thuộc phần kết quả "ghi một lần" (V353), và đường tiền không đọc nó.
- **Đăng ký người kể:** mỗi dòng `LiveGameCatalog` là một `Action<IServiceCollection>`, nên làn `AddHostedService` người kể của nó.

**live-core-3 (2026-11-13; chủ duyệt qua lead; 323, 306, 305 cần):**
- **C0:** bài host của lõi gỡ phần các dòng catalog thêm (`LiveLaneGames.WithoutTheLanesGames`); bài đối soát dùng catalog rỗng tường
  minh; `C5FeedClient.RoundState` → `ConnectionState` (bài kiến trúc đỏ từ C1).
- **Tip tiền thật:** §5.13. **Chat của ta:** §6.6. Quyết định 2026-11-13 thay Q6, Q7, Q8 (§9).
- **`LiveTables`:** đọc lại kết quả theo kết quả Dealer mới nhất (`LiveTableRead.NewestResult`), bất kể ván mới nhất ở pha nào — ván
  giả mở ngay sau kết quả không còn giấu kết quả đó (làn 323).

## 8. Kế hoạch và tiêu chí kiểm

Thứ tự: **C1 ∥ C2** → **C3a** (vỏ Sunwin, video, ván giả) → **C3b** (vỏ C5) → **C4**. Mỗi bước bàn giao riêng cho lead; C1 lên prod trước.
Test: chỉ lớp của phần mình đổi, tuần tự (`-parallelMode none`), PostgreSQL thật cổng 55433; không chạy trọn bộ, không CI VPS.

| Bước | Việc | Kiểm bằng hiện vật | Đột biến (chốt kiểm phải kêu) |
|---|---|---|---|
| C1.1 | V353: nới 9 gid (giữ `integer`), `result_recorded_at`, `round_key` (mã ván dây của C5), trigger "kết quả ghi một lần", `live_round_conflict`, vé video 9 gid | bài PG thật: 9 gid chèn được, 316 bị CHECK từ chối; `UPDATE` ghi đè kết quả bằng `platform_app` ném lỗi; mâu thuẫn ghi một dòng conflict | bỏ 329 khỏi CHECK ⇒ đỏ; tắt trigger ⇒ đỏ |
| C1.2 | `LiveSeedFile` (A) + trạng thái có tên | bài: thay tệp nguyên tử ⇒ thế hệ tăng; tệp dở ⇒ giữ bản cũ; thiếu ⇒ `Missing`, feed không nối | nhận tệp dở ⇒ đỏ |
| C1.3 | C5: 104 khớp theo `roundId` (`round_key`) | bài khung giả: 101 N, 101 N+1, 104 trễ của N ⇒ N được chốt, N+1 không | trả về `CurrentRound` ⇒ đỏ |
| C1.4 | `AddLiveIngestion` trong worker, tách broker ra `Live:Video:Enabled`, compose (mount ro, env), cấu hình tên miền hiện hành | bài host worker: `Live:Enabled` thiếu `SeedDirectory` ⇒ chết lúc khởi động có tên khoá; tắt ⇒ không dịch vụ Live nào chạy; một provider ném lỗi không dừng provider kia | — |
| C1.5 | Prod (lead deploy, chủ duyệt `LIVE_ENABLED=true`) | §4.6: `lastFrameAt` từng thẻ < 90 s suốt 30 phút; SELECT 7 gid C5 (9 sau §4.7 c) có phase 1/2 mới trong 10 phút; `result_raw` khớp dashboard 100%; ≥ 2 giờ qua một lần relogin, 0 conflict | — |
| C1.6 | §4.7: `Live:Sunwin:Enabled` (mặc định tắt) — bản vá `fix/live-sunwin-switch` | bài đăng ký: bật Live, tắt Sunwin ⇒ provider phục vụ đúng 7 gid C5, không `SunwinFeedClient`; bật Sunwin ⇒ 9 gid; compose mặc định `false` | bỏ chặn `if (options.Sunwin.Enabled)` ⇒ đỏ; compose `:-true` ⇒ đỏ |
| C1.7 | §4.7 (b) chốt im lặng theo khung game, cả Sunwin lẫn C5, hạn giãn dần (`GameSilence`) — nhánh `fix/live-feed-silence` | `FeedSilenceTests` (upstream giả Kestrel, đồng hồ giả): keep-alive / khung khác chảy đều nhưng 0 khung game ⇒ bỏ kết nối sau ≥ 180 s và kết nối kế KHÔNG bị bỏ ở 180 s; khung game đều ⇒ giữ 200 s; bài thuần nhân đôi / trần / về lại | đóng dấu mọi khung (Sunwin) ⇒ đỏ; (C5) ⇒ đỏ; bỏ giãn dần ⇒ đỏ 3 bài |
| C1.8 | §4.7 (a) vai trò `live_monitor_reader` V355 + hợp đồng đọc (lõi, nhánh `fix/live-monitor-reader`); monitor đọc DB sau cờ `--sunwin-from-db` (làn game-live) | `LiveMonitorReaderTests` 4/4: thuộc tính + tham số + không thành viên; quét MỌI quan hệ: chỉ `SELECT game.live_round`, 0 quyền ghi, 0 sequence, 0 hàm definer chạy được (đã thấy > 10 hàm definer); đăng nhập thật: đọc thẻ + lịch sử, ghi bị 25006 mặc định và 42501 khi tự xin `READ WRITE`, bảng khác 42501; mật khẩu bị xoá ⇒ 28P01 | cấp thêm `live_round_conflict` ⇒ 2 bài đỏ; bỏ `default_transaction_read_only` ⇒ 2 bài đỏ |
| C2.1 | `LedgerPrimitives` AK 73, RK 32; V356: `account_kind` 73, `live_bet_round`/`live_bet_player`/`live_bet` + trigger khẳng định, 9 lease, 9 công tắc đóng; `live_bet_round` vào `ClosedSwitchSql` + danh sách bảng của `RoundReconciliationTests` + một bài "notice" của game Live | `LedgerSmokeTests` (tên snake_case), `DatabaseInvariantTests` (ký quỹ không âm), `GameSwitchTests` 48, `GameStatusCoverageTests`, `CardTableSchemaTests`, `RoundReconciliationTests` | trigger cho 5 → 3 ⇒ bài "kết quả tới sau đóng băng không trả" đỏ |
| C2.2 | Thuần `Platform.Core/Live`: `ILiveRules`, `LiveSettlement`, `LiveBetAdmission` + `FakeLiveRules` | bài thuần: tổng bút toán 0 với mọi bộ cược/phế; làm tròn xuống; phần dư ở nhà cái | `Math.Round` thay chia nguyên ⇒ đỏ; bỏ phần dư ⇒ đỏ |
| C2.3 | Kho tiền: tạo/khoá/lô/quyết toán/đóng băng/hoàn, rào lease | bài PG thật: giao lại cùng khoá (đọc lại, không trừ hai lần); chết giữa chừng ở 4 điểm lỗi của sổ cái; đua lô sát giờ khoá (ở trong ván hoặc bị từ chối, không có thứ ba); lệnh khi đã phase 2 bị từ chối; kết quả đổi sau khi đã trả (không trả hai lần, ghi conflict); ván treo → đóng băng → hoàn → kết quả muộn (không trả); hai người quyết toán cùng lúc (một bên chuyển được, bên kia 0 dòng, không tiền); phanh ký quỹ | bỏ `AND status = 2` ⇒ đỏ; bỏ `FOR SHARE` phase 1 ⇒ đỏ; bỏ `clock_timestamp() < closes_at` ⇒ đỏ; bỏ phanh ký quỹ ⇒ đỏ; đóng băng thiếu `NOT EXISTS phase 2` ⇒ đỏ; bỏ kiểm danh sách khoá ⇒ đỏ |
| C2.4 | GameHost: `LiveBetWriter`, `LiveRoundDriver` (lease mỗi gid, `LiveRoundDrivers`), `Live:Betting:*` (`LiveBettingOptions`). `LiveRoundWatch` + bus `live.round`/`live.settled` dời sang C3 cùng vỏ dùng chúng | `LiveBetWriterTests` 5/5: COMMIT không câu trả lời ⇒ gửi lại CÙNG khoá, nhận đúng một lần; ván đã khoá ⇒ đọc số phận, không gửi lại; lỗi không qua ⇒ bận; lô chỉ một ván; dừng khi có thể đã áp ⇒ "không rõ". `LiveRoundDriverTests` 7/7 (PG thật): driver tự mở → khoá → quyết toán; drain chào lease; host thứ hai tiếp quản; cấu hình theo gid; cấu hình hỏng ⇒ host chết. Client Live không đánh số lệnh ⇒ không có "người theo" như Keno | gửi lại bằng khoá mới ⇒ 2 bài đỏ (áp 2 lần); drain không chào lease ⇒ bài trao lease đỏ |
| C2.5 | Đối soát 7 kiểm + chỗ dùng chung; V357 nén P7b (dựng trên V345/V341); lịch sử RK 32 | mỗi kiểm có bài gieo đúng vi phạm nó bắt (và đếm ≥ 1 dòng đã xem); nén một ván Live trên DB nháp rồi số dư khớp trước/sau; dòng lịch sử mã LT… | — (vi phạm gieo trong bài là phép thử) |
| C2.6 | Soát đối kháng 1 vòng đường tiền (vòng 2 chỉ khi có lỗi cao) | biên bản trong `NHAT-KY.md` | — |
| C3a.1 | **Chứng minh vé video trên tên miền ta** (V-A hay V-B) | trình duyệt thật: vé 305 + một vé C5 phát Dealer trong trang đặt trên origin ta | — |
| C3a.2 | Broker: seed token, 9 gid vào kho; Api `auth-stream`; vá client trang player (nếu V-A) | bài Api: hình `{status,data:{streamName,token,provider}}`; client thật cục bộ phát video | — |
| C3a.3 | Zone `Livestream`, `/ws/tx-live` `/ws/xd-live`, get-bid khoá socket, cổng kiểu Dual, game giả | bài host cả MessagePack lẫn JSON: đăng nhập bằng chữ ký, từ chối = `[2,…]`, ping, mở ván → cược → khoá → quyết toán → khung sau COMMIT | định tuyến theo `cmd` trần (hai plugin cùng 1952) ⇒ đỏ |
| C3a.4 | Ván giả `live-fake-round` + `LiveFakeFeed` | bài: bị từ chối khi `Live:Enabled` hoặc thiếu `Live:Fake:Allowed`; mã ván trong dải dành riêng | — |
| C3b.1 | REST C5 ở Api, vé agent, `c5_config` get-bid | bài Api theo từng hình trả lời; vé hết phiên ⇒ 401 | vé của phiên đã kết thúc vẫn nhận ⇒ đỏ |
| C3b.2 | Socket game + chat C5, nhịp 1 s, bàn giả | bài host: nối bằng vé, `{code}` vào đúng gid, im 1 s ⇒ có khung, chat giữ mở | — |
| C4 | `THIET-KE-LIVE.md` chốt, `HUONG-DAN-VIET-GAME-LIVE.md`, NHAT-KY, README, memory, tag `live-core-1` | lead gộp được, làn game đọc là cắm được | — |

## 9. Quyết định của chủ dự án (2026-11-12, qua lead)

Client là bản dịch ngược của ta ⇒ **vá client là đường chính** cho ống nước kỹ thuật (đăng nhập, get-bid, trang player): sửa ở nguồn,
build tái lập, ghi `docs/VA-CLIENT.md`; cấm chạm tên thuộc tính / hàm prefab gọi, uuid `.meta`, tên sự kiện, tên lớp tra bằng chuỗi.

| # | Chốt |
|---|---|
| Q1 | **A** — worker đọc chung `seed.json`, mount chỉ-đọc; bỏ hẳn đường refresh token |
| Q2 | Biên khoá −3 s, phanh đóng — là **khoá cấu hình `LiveOptions`** đè được theo gid, không ghi cứng (§5.3) |
| Q3 | 10 phút không có kết quả ⇒ huỷ-hoàn |
| Q4 | Phế 0, giữ `RakeBp`; phế (nếu có) vào tài khoản có tên `HouseRake` |
| Q5 | GameHost giữ lease (không phải worker); đánh thức bằng NOTIFY sau COMMIT + quét dự phòng (§5.7) |
| Q6 | Tip trả lỗi, không chuyển tiền, không nuốt lỗi |
| Q7 | Không proxy chat; socket chat C5 **mở nhưng câm** (bắt buộc với họ C) |
| Q8 | Xếp hạng rỗng ở v1 (top ảo sau) |
| 2026-11-13 (qua lead) | **Thay Q6, Q7, Q8:** tip là tiền thật, ví chính → nhà cái (AK 74 / RK 33, §5.13); chat của ta, không chép chat upstream (§6.6); top người tip theo ngày nghiệp vụ, bỏ tài khoản thử; phanh 20.000.000 xu một tip; giữ chat 7 ngày |
| Q9 | **(a)** chỉ tiền người chơi ta ở v1 → (c) bàn ảo sau. **Không** (b): phải bắt thêm luồng feed đang bỏ (`C5FeedClient.cs:156`) cho một con số trang trí |
| Q10 | **B** — vá client như Qilin |
| Q11 | Hũ 327 / 329 / 324 chỉ hiển thị, không tiền — **thay 2026-11-17/18:** hũ thật, chia như 305/306 (§5.18) |
| Q12 | Lõi: trang player + SDK + zone dùng chung; mỗi làn game: endpoints.json + vá bundle của mình |
| Q13 | (2026-11-12, sau sự cố câm socket) **A** — worker là bên duy nhất giữ socket Sunwin 305/306; dashboard đọc `game.live_round`; không thêm tài khoản; trước mắt bật riêng 7 bàn C5 (§4.7) |
| Sổ | AK 73 / RK 32 — một ký quỹ + một tham chiếu cho cả 9 gid; AK 74 / RK 33 tip (live-core-3); 75 / 34 dự phòng (hũ Live, live-core-4) |

## 10. Tài nguyên và tệp dùng chung

- Migration V353–V359, dấu EF từ `20261112170000`; live-core-3: V385 (tip), V386 (chat), dấu EF `20261113180000`, `20261113181000`; AK 73 (+74–75), RK 32 (+33–34); mã lịch sử LT LX LB LD LJ LK LC LR LA.
- **Gói polish dùng chung `live-shared-1`** (2026-11-16, tag `99ce85b4`): V432 = EF `20261116120000_PlayerAvatar` (`identity.player.avatar_id`). Hạ tầng
  cho 3 làn: cmd 100 trên socket Live (gated `_speaksLivestream`, chỉ 305/306), `AvatarUrls` (Core), `Session.AvatarId`, `/id getAvatars`/`updateAvatar`,
  `ILivestreamChat.TellTip` (tip ảo chat-only), `ILiveChatClock.NowPart()` → `DayPart`, `LiveBanter.ReplyAfter`/`Pick`. Làn chỉ đổi 3 chỗ (DayPart,
  rep, +TellTip) + verify cmd 100; 323 (C5) không đụng cmd 100.
- Tệp dùng chung (chỉ THÊM, thứ tự của main trước): `CLAUDE.md`, `LedgerPrimitives.cs`, `Platform.Worker/Program.cs`, GameHost
  `Program.cs`, `deploy/compose.yml`, `SocketSession.cs` + `RealtimeEndpoints.cs` (zone/đường mới — báo lead), `BootWireModels.cs` +
  `ClientConfigEndpoints.cs` (get-bid), `IdentityContracts.cs` + `PostgresIdentityService.cs` + `IdentityEndpoints.cs` (avatar — báo lead),
  `LiveMigrationTests`, `AdminDefinerTests` (nếu có hàm definer), `GameSwitchTests`,
  `GameStatusCoverageTests`, `RoundReconciliationTests`, `ReconciliationReport` + `LedgerReconciler`, `HistoryRounds`/`GameHistory`,
  `LedgerCompactor`, `docs/README.md`, `docs/NHAT-KY.md`.

## 11. Thuật ngữ mới (cho bảng cuối `CLAUDE.md`)

| Tiếng Việt | Trong mã |
|---|---|
| ván của ta trên một ván Dealer / vị thế / dòng cược | `LiveBetRound` (`game.live_bet_round`) / `LiveBetPlayer` / `LiveBet` |
| gương ván Dealer / kết quả Dealer ghi một lần / bất thường kết quả | `game.live_round` / `result_recorded_at` / `game.live_round_conflict` |
| luật thuần của một bản Live / danh mục luật / quyết toán thuần / xét nhận cược | `ILiveRules` / `LiveRulesCatalog` / `LiveSettlement` / `LiveBetAdmission` |
| biên khoá cược / cửa sổ tối thiểu lúc mở / hạn huỷ-hoàn | `CloseMargin` / `LeastWindow` / `VoidAfter` |
| nguồn seed dùng chung với relogin / trạng thái seed | `LiveSeedFile` / `LiveSeedState` (`Missing` · `Invalid` · `Fresh` · `Stale`) |
| người lái ván Live / bộ ghi lô / người nhìn ván cho khung dây | `LiveRoundDriver` / `LiveBetWriter` / `LiveRoundWatch` |
| zone Livestream / cổng C5 | `LivestreamZone` / `C5Gateway` |
| đường dẫn avatar theo hợp đồng client (một nguồn, chung Api+GameHost) / avatar của người chơi (cưỡi theo session) | `AvatarUrls` (`Count`, `Of`, `UrlFor`, `DefaultIdFor`, `All`) / `Session.AvatarId` (`identity.player.avatar_id`, V432) |
| danh mục avatar / đổi avatar (xác thực bằng Authorization) | `/id getAvatars` (`AvatarsReply`, `AvatarItem`) / `/id updateAvatar` (`IIdentityService.SetAvatarAsync`) |
| tip ảo của bot (chat-only, không sổ cái, không `LiveTipStore`) | `ILivestreamChat.TellTip(short gameId, string name, long amount)` (dòng `Kind=Tip` qua `_told`) |
| phần của ngày các bot chat Live đọc (giờ VN qua `BusinessCalendar` + `TimeProvider`) | `ILiveChatClock.NowPart()` → `DayPart` (`LateNight` · `Morning` · `Noon` · `Afternoon` · `Evening`) |
| trợ thủ chat Live dùng chung (có rep không + trễ bao lâu; chọn một câu) | `LiveBanter.ReplyAfter(rng, replyPercent, min, max)` / `LiveBanter.Pick(rng, options)` |
