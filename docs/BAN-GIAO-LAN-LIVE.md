# Bàn giao làn Live cho agent main — dùng luồng Video + Data để xây game & sổ cái (Pha C)

> **Viết cho:** agent main (người xây phần game + sổ cái của các game Live trên `main`).
> **Người bàn giao:** agent làn Live. Ở phiên đó tôi **chỉ làm luồng live** (lấy data + video từ nhà cái, giữ nó chạy 24/7). Phần **xây game host + sổ cái (Pha C) là của bạn.**
> **Trạng thái:** đã merge vào `main` (commit merge `0b9a0659`, nhánh nguồn `game/live`). Build sạch (solution + live-monitor + live-bringup, 0 lỗi). **Chưa deploy từ merge này** — dashboard live chạy ở container riêng, không đụng.
> **Spec gốc (đọc kèm):** `docs/NHIEM-VU-GAME-LIVESTREAM.md` (kiến trúc 4 pha, giao thức upstream, ma trận rủi ro). Tài liệu này là **hướng dẫn TIÊU THỤ** luồng đã dựng, bổ sung cho spec đó, không lặp lại nó.

---

## 0. 60 giây

- Nhà cái (Sunwin + C5) phát **video Dealer** và **kết quả ván** cho các game Live: **Tài Xỉu 305, Xóc Đĩa 306** (Sunwin type-1) và **7 game C5** (320–329, type-2). Ta **mượn hình ảnh Dealer + kết quả**, còn **tiền/ván/cược/quyết toán do backend ta làm chủ 100%** bằng sổ kép PostgreSQL.
- Làn Live đã dựng **hai tầng**:
  1. **Live Monitor** (`backend/tools/live-monitor` + `deploy/live-monitor/*`) — dashboard **CHỈ-XEM**, đang chạy 24/7 trên VPS (`livestream.varder4.online`). Đây là **bản tham chiếu sống** của việc giải mã feed + dựng video. **Không DB, không sổ cái, không tiền.**
  2. **Scaffolding Pha A/B** (`backend/src/Platform.Infrastructure/Games/Live/*`) — **token broker** (`game.live_token_vault`, `game.live_video_token`) + **Sunwin feed** ghi gương ván (`game.live_round`). Đã cắm vào Worker nhưng **TẮT** trừ khi `Live:Enabled`. **Đây là lớp DATA bạn đọc để mở cược + quyết toán.**
- **Việc của bạn = Pha C:** dựng **LiveGame zone + plugin** trong GameHost, nhận cược xu ảo của người chơi ta, **khớp với kết quả Dealer** trong `game.live_round`, quyết toán bằng **sổ cái** (ký quỹ, 6 bảo đảm đường tiền). Cấp **vé video** cho client (client kéo thẳng CDN — băng thông VPS = 0).
- **Bạn KHÔNG phải làm lại** feed/video/relogin/resolver domain — đã xong và đang chạy. Bạn **tiêu thụ** chúng.

---

## 1. Hai tầng — cái gì đang chạy, cái gì chờ bạn

```
          NHÀ CÁI (Sunwin ws-*-ls.azhkthg1.com / C5 streamingtp.com) + CDN video (Nanocosmos …)
                        │  WS kết quả ván                         │  video (client kéo thẳng)
     ┌──────────────────┼─────────────────────────────┐          │
     │  TẦNG 1: Live Monitor (tools/live-monitor)      │          │
     │  — CHỈ-XEM, đang chạy 24/7, container riêng     │          │
     │  — mirror ván vào BỘ NHỚ (MonitorStore)         │          │
     │  — dựng URL video (VideoBroker + /live-player)  │          │
     │  → dashboard livestream.varder4.online          │          │
     └─────────────────────────────────────────────────┘          │
                        │                                          │
     ┌──────────────────┼─────────────────────────────┐          │
     │  TẦNG 2: Scaffolding Pha A/B (Infrastructure)   │          │
     │  — LiveTokenBroker  → game.live_token_vault     │          │
     │                     → game.live_video_token     │          │
     │  — SunwinFeed       → game.live_round (gương ván)│          │
     │  — Worker đã cắm, TẮT trừ khi Live:Enabled      │◄─────────┤  (bạn cấp vé video
     └──────────────────┬─────────────────────────────┘          │   cho client từ vault)
                        │  bạn ĐỌC game.live_round                │
     ┌──────────────────▼─────────────────────────────┐          │
     │  PHA C — VIỆC CỦA BẠN (GameHost + Sổ cái)       │          │
     │  — LiveGame zone + plugin (giữ cmd client cần)  │──────────┘
     │  — nhận cược ta, mở cược theo phase 1,          │
     │    quyết toán theo result ở phase 2             │
     │  — sổ cái: ký quỹ, 6 bảo đảm đường tiền         │
     │  — endpoint cấp vé video cho client             │
     └─────────────────────────────────────────────────┘
```

**Hai tầng dùng CÙNG mã feed/video (trong `Platform.Infrastructure/Games/Live`)**, chỉ khác điểm ghi:
- Monitor ghi vào **bộ nhớ** (`MonitorStore`) để vẽ dashboard.
- Worker (Pha A/B) ghi vào **DB** (`game.live_round`, `game.live_video_token`) — đây là nguồn Pha C đọc.

> 🔴 Vì sao có monitor "chỉ-xem" song song: nó là bản tham chiếu chạy thật để bạn thấy feed + video **đã giải mã đúng** trước khi đụng tiền. Khi bạn bật Pha C, monitor vẫn cứ chạy độc lập (nó là công cụ quan sát, không phải đường tiền).

---

## 2. NGUỒN DATA — `game.live_round` (thứ bạn đọc để mở cược & quyết toán)

**Bảng** `game.live_round` (SQL: `Persistence/Sql/V352_live_round.sql`; migration `20261112161000_LiveRound`). Khoá `(game_id, session_id)`. Nguồn sự thật về **kết quả Dealer**.

**API đọc/ghi**: `ILiveRoundStore` — `backend/src/Platform.Infrastructure/Games/Live/LiveRoundStore.cs`.

```csharp
// Mở ván (phase 1) — feed gọi khi upstream báo ván mới (cmd 1955). Idempotent trong khi còn mở.
Task OpenAsync(int gameId, long sessionId, DateTimeOffset? betOpenAt, DateTimeOffset? betCloseAt,
               int? timeBet, bool isJackpot, string? dealerName, CancellationToken ct);

// Chốt kết quả (phase 2) — feed gọi khi upstream báo kết quả (cmd 1956). GHI MỘT LẦN (first-write-wins).
Task<LiveSettleOutcome> SettleAsync(int gameId, long sessionId, string resultRaw, string? resultJson,
               string? betTypeResult, string? jackpotRaw, bool isJackpot, DateTimeOffset resultAt, CancellationToken ct);
```

**Vòng đời ván** (bạn dựa vào `phase`):
- `phase = 1` — ván **đang mở cược**. Cột `bet_open_at` / `bet_close_at` / `time_bet` = cửa sổ cược upstream công bố. → Pha C **mở cửa nhận cược** của người chơi ta cho `session_id` này.
- `phase = 2` + `result_raw != NULL` — **đã có kết quả Dealer**. → Pha C **quyết toán** cược của người chơi ta với `result_raw` này.

**Định dạng kết quả** (`result_raw`, nguyên văn upstream; `result` jsonb là bản tiện dụng):
- **Tài Xỉu (305)**: `result_raw = "345"` → ba xúc xắc `[3,4,5]`, tổng 12. `result = {"dice":[3,4,5],"sum":12}`.
- **Xóc Đĩa (306)**: `result_raw = "3"` → 3 đồng đỏ (trên 4). `result = {"reds":3}`.
- **C5 (320–329)**: mỗi game một hình (parser ở `C5ResultParser.cs` — hiện ở mức cơ bản; xem §8 "còn thiếu").

🔴 **Bảo đảm tiền quan trọng (tôn trọng khi quyết toán):** `SettleAsync` **ghi kết quả một lần** (`WHERE result_raw IS NULL`). Nếu upstream gửi kết quả **khác** cho ván đã chốt, feed **không ghi đè** (trả `LiveSettleOutcome` báo "đã chốt, kết quả khác" + kết quả đã lưu, và log bất thường). ⇒ Pha C **chỉ được quyết toán theo `result_raw` đã lưu**, không bao giờ quyết toán hai lần, không đổi kết quả sau khi đã trả thưởng. Đây là chốt chặn chống "ván trả thưởng rồi bị sửa kết quả".

**Feed nào ghi bảng này:** `SunwinFeed` (background service, `backend/src/Platform.Infrastructure/Games/Live/SunwinFeed.cs`), cắm bằng `AddSunwinFeed` ở `Platform.Worker/Program.cs`. **TẮT** trừ khi `Live:Enabled`. Nó đọc WS Sunwin (`SunwinFeedClient`), parse (`SunwinResultParser`), gọi `OpenAsync`/`SettleAsync`.

> ⚠️ **Đường DB `game.live_round` CHƯA chạy thật trên prod** (migration chưa áp, `Live:Enabled` chưa bật — xem §4). Monitor mirror vào bộ nhớ nên đã kiểm chứng việc *giải mã* feed; còn đường *ghi DB* là code đã viết + build sạch nhưng bạn là người bật + kiểm đầu-cuối đầu tiên.

---

## 3. NGUỒN VIDEO — token broker (zero-bandwidth)

**Nguyên tắc cứng (spec §1.2):** VPS **không bao giờ** kéo video. Client kéo **thẳng CDN** của nhà cái; backend ta chỉ **cấp vé** (JWT vài trăm byte).

**Broker**: `LiveTokenBroker` (`backend/src/Platform.Infrastructure/Games/Live/LiveTokenBroker.cs`), cắm bằng `AddLiveTokenBroker` ở Worker. **TẮT** trừ khi `Live:Enabled`. Mỗi ~25 phút:
1. Làm mới **access token** của tài khoản mồi (`game.live_token_vault`, key `'sunwin'`/`'c5'`).
2. Với mỗi game cấu hình: gọi `auth-stream` lấy **vé video** `{Provider, StreamName, Token}` → ghi `game.live_video_token` (record `LiveVideoToken(gameId, provider, streamName, token, obtainedAt, expiresAt)`).

**Pha C làm gì với video:**
- Dựng endpoint (vd. `GET /api/live/video-token?gid=305`) ở GameHost/Api → đọc `game.live_video_token` của game đó → trả `{streamName, token}` (và provider nếu cần) cho client.
- Client Cocos nạp iframe `internal/livestream_page/*_withautoplay_*.html?stream-name=…&jwtoken=…` → **kéo video thẳng từ CDN Nanocosmos** (băng thông VPS = 0).
- Token sống ~30 phút; broker gối đầu. Client **hot-swap** token (không reload iframe → không chớp trắng) — xem spec §4.5 / §3.3.

**Bản tham chiếu đã chạy (dùng để bắt chước, KHÔNG phải đường tiền):**
- `backend/tools/live-monitor/VideoBroker.cs` — `ResolvePlayerUrlAsync(gid)`: biến một vé thành URL phát được; biết phân biệt Nanocosmos (phát qua trang `/live-player` tự host — `nanoplayer.4.min.js`) vs trang player của nhà cái (iframe) vs popup (một số operator khoá domain).
- `Program.cs:/api/live/video/{gid}` — route mint-on-load trả URL player; `/live-player` — trang tự host phát Nanocosmos H5Live.
- `deploy/live-monitor/index.html` — client dashboard: nhúng iframe/FLV, đẩy overlay `setDealerName/setSessionId/setCountDown` qua `messagetogame://`.

> Nanocosmos **không khoá theo origin** cho vé auth-stream ⇒ phát được trong trang của ta. Vài operator khác (HITCLUB…) khoá domain+IP ⇒ phải mở popup của chính họ. Sunwin/C5 (việc của bạn) dùng Nanocosmos nhúng được — thuận lợi. *(Sai với 305/306 — đo 13/11: vé khoá theo tên miền operator, đóng 4903; xem `THIET-KE-LIVE.md` §6.3.)*

---

## 4. Bật luồng lên (hiện TẮT)

Trên prod hiện tại: **migration live CHƯA áp**, **không có biến `Live:*`**, **không có bảng `game.live_*`**. Nghĩa là broker/feed trong Worker đang ngủ hoàn toàn. Để Pha C chạy:

1. **Migration**: deploy nào chạy migrator sẽ tự áp `V351_live_token_vault` + `V352_live_round` (tạo bảng rỗng + grant). An toàn, không khoá gì.
2. **Seed bí mật** (CHỈ trên VPS `.env`, không bao giờ vào repo — `CLAUDE.md §1`): `refreshToken`, `deviceId`, `wsToken`, `signature`, tài khoản mồi. Cấu hình namespace `Live:*` (`Live:Enabled=true`, `Live:Sunwin:*`, `Live:C5:*`). Gate ở `LiveServiceCollectionExtensions.cs` (`AddLiveTokenBroker`/`AddSunwinFeed` — có `Live:Enabled` mới đăng ký; thiếu seed thì **chết lúc khởi động**, không chạy nửa vời).
3. **Verify** (hiện vật, không log): bật → `game.live_round` có dòng phase 1 → tới giờ có phase 2 + `result_raw` đúng mặt Dealer đang quay (đối chiếu dashboard `livestream.varder4.online`).

> Resolver domain (`LiveConfigResolver`/`LiveConfigRefresher`) đã lo việc nhà cái **xoay domain** — đọc config công khai trên GitHub mỗi 3 phút, feed/video tự theo, **không sửa code, không restart**. Bạn không phải đụng.

---

## 5. Việc Pha C phải làm (checklist cho agent main)

1. **LiveGame zone + plugin** trong GameHost: đăng ký zone `"Livestream"`, plugin `TaiXiuLivestreamPlugin` / `ShakeDiskLivestreamPlugin` (305/306) + plugin C5 (323…). **Giữ nguyên mã lệnh client mong đợi** (1950–1967 cho TX/XD; 100–216 cho C5) ⇒ client không sửa cmd. (Giao thức chi tiết: `docs/NHIEM-VU-GAME-LIVESTREAM.md` §2.2, §3.)
2. **Vòng cược theo `game.live_round`**: watcher đọc bảng → `phase 1` mở cửa nhận cược cho `session_id`; `phase 2` khoá + quyết toán.
3. **Sổ cái (tuân thủ `CLAUDE.md §3` — 6 bảo đảm):**
   - Ký quỹ mỗi ván: `AccountKind.LiveRoundEscrow` (**đặt chỗ 73–75** — còn trống, xem §7).
   - Tham chiếu: `LedgerReferenceKind.LiveRound` (**đặt chỗ 32–34** — còn trống).
   - Idempotency key gợi ý: `live:<game>:<sessionId>:<playerId>:<betId>`.
   - Quyết toán **nguyên tử**: thu người thua + trả người thắng + phế = MỘT giao dịch DB.
   - 🔴 **RNG KHÔNG áp dụng**: kết quả đến TỪ `game.live_round` (Dealer), ta chỉ **khớp** cược người chơi ta với nó. Không tự sinh kết quả.
   - 🔴 Quyết toán **theo `result_raw` đã lưu**; không quyết toán lại; tôn trọng chốt first-write-wins ở §2.
4. **Cấp vé video** cho client (§3): endpoint đọc `game.live_video_token`.
5. **Client wiring** (`Client/build-templates/web-mobile/endpoints.json` — các khoá đang `""`, chỉ ĐIỀN, không thêm khoá lạ): `ws_tx_live`, `ws_xd_live` → WS GameHost ta; `c5-baucua-livestream.WSURL` + các `c5-*.STREAM_TOKEN_API_URL` → backend ta; `api100` → API ta. (Mỗi dòng có ghi chú `_ghi_chu_c2` trong file.)
6. **Test đường tiền trên PostgreSQL THẬT** (`CLAUDE.md §4`): giao lại cùng khoá, chết giữa chừng, kết quả upstream đổi sau khi đã trả thưởng (phải KHÔNG trả hai lần).

---

## 6. Ranh giới & cạm bẫy

- **Monitor ≠ đường tiền.** `tools/live-monitor` là quan sát/tham chiếu; đừng để Pha C phụ thuộc nó. Nguồn thật của Pha C là `game.live_round` + `game.live_video_token`.
- **Volta (313) KHÔNG phải game cược Pha C.** Nó là một thẻ dashboard chỉ-xem (Bóng Đá Ảo MD5), feed WS-push riêng (`Games/Live/Volta/*`), **không vào sổ cái**. Bỏ qua khi làm Pha C (trừ khi chủ dự án yêu cầu sau).
- **Các operator 789/HITCLUB/B52/SXXBet/HK79** (gid 1305/1310/1320/1330/1340…) là **cổng live song song cô lập**, chỉ-xem, **không liên quan Pha C Sunwin**. Để yên.
- **Relogin xoay domain:** nhà cái đổi login domain + endpoint auth định kỳ (gần nhất `web.sunwin.airforce`→`web.sunwin.amsterdam`, auth `/auth/token`→`/id`). Đã xử ở `deploy/live-monitor/refresh.sh` + `relogin-full.js` (matcher theo hình dạng token, không theo URL). Nếu feed sportsbook chết mà casino sống ⇒ token stale vì relogin lỗi: xem `journalctl -u live-refresh.service` + `/opt/live-monitor/refresh.log`. (Chi tiết: memory `lane-volta` / `lane-live`.)
- **6 bảo đảm đường tiền là KHÔNG thương lượng** ngay cả khi kết quả đến từ upstream (xu ảo vẫn phải cân sổ).

---

## 7. Tài nguyên — đã dùng / còn trống cho bạn

| Tài nguyên | Làn Live đã dùng | Còn cho Pha C |
|---|---|---|
| Migration V-number | **V351** (live_token_vault), **V352** (live_round) | Số tiếp theo trống (xem Sql/ mới nhất lúc bạn làm) |
| EF stamp | `20261112160000`, `20261112161000` | — |
| Bảng | `game.live_token_vault`, `game.live_video_token`, `game.live_round` (raw SQL, KHÔNG phải EF entity ⇒ ModelSnapshot không đổi) | thêm bảng cược/quyết toán của Pha C |
| `AccountKind` | *(chưa dùng)* | **73, 74, 75** đặt chỗ cho `LiveRoundEscrow` (hoặc gộp 1 kind — bạn chốt) |
| `LedgerReferenceKind` | *(chưa dùng)* | **32, 33, 34** đặt chỗ cho `LiveRound` |
| gid client | 305, 306, 323 (+ 320–329 C5) — của upstream | không cấp mới |
| Khoá cấu hình | `Live:*` | tiếp tục dùng namespace này |

> `AccountKind`/`RefKind` **chỉ thêm ở `Platform.Core/Ledger/LedgerPrimitives.cs`** khi bạn làm sổ cái — thêm ở cuối khối, kèm comment `(Live lane)`, giá trị cuối đã dùng toàn cục = AK 72, RK 31.

---

## 8. Bản đồ mã nguồn (điểm cắm cho Pha C)

**Lớp DATA/VIDEO bạn tiêu thụ** — `backend/src/Platform.Infrastructure/Games/Live/`:
- `ILiveRoundStore` / `LiveRoundStore.cs` — đọc/ghi `game.live_round` (§2). **Pha C đọc bảng này.**
- `LiveTokenBroker.cs` + `LiveTokenVault.cs` — vé video `game.live_video_token` (§3). **Pha C đọc vault này.**
- `SunwinFeed.cs` / `SunwinFeedClient.cs` / `SunwinResultParser.cs` / `SunwinAuthClient.cs` — feed Sunwin 305/306 (WS, parse, auth).
- `C5*.cs` (`C5LiveProvider`, `C5FeedClient`, `C5ResultParser`, `C5AuthClient`, `C5VideoClient`, `C5GameOptions`) — feed C5 323/320–329.
- `LiveIngestionEngine.cs` / `ILiveStreamProvider.cs` — khung chạy provider cô lập (lỗi một feed không lan).
- `LiveConfigResolver.cs` / `LiveConfigRefresher.cs` — theo domain upstream xoay.
- `LiveOptions.cs` / `LiveServiceCollectionExtensions.cs` — cấu hình `Live:*` + gate `AddLiveTokenBroker`/`AddSunwinFeed` (OFF unless `Live:Enabled`).
- `SunwinProxy.cs` — proxy VN tùy chọn (`Live:*:Proxy`).
- `Persistence/Sql/V351_live_token_vault.sql`, `V352_live_round.sql` + migration `20261112160000/161000`.

**Cắm vào hệ thống** (file dùng chung — chỉ THÊM):
- `Platform.Worker/Program.cs` — đã thêm `AddLiveTokenBroker` + `AddSunwinFeed` (có comment `(Live lane)`).
- `Platform.GameHost` — **bạn thêm** LiveGame zone + plugin (Pha C).
- `Platform.Core/Ledger/LedgerPrimitives.cs` — **bạn thêm** AccountKind/RefKind (Pha C).
- `tests/Platform.Ledger.Tests/Operations/LiveMigrationTests.cs` — đã thêm `LiveTokenVault`/`LiveRound` vào danh sách migration kỳ vọng (cuối danh sách).

**Bản tham chiếu (chỉ-xem, đừng phụ thuộc)** — `backend/tools/live-monitor/` + `deploy/live-monitor/`:
- `Program.cs` (routes, wiring mọi operator), `VideoBroker.cs` (dựng URL video), `MonitorStore.cs` (mirror bộ nhớ), `index.html` (dashboard client), `/live-player` + `nanoplayer.4.min.js` (tự host Nanocosmos).
- `refresh.sh` / `relogin-full.js` / `relogin-hit.js` / `live-refresh.{service,timer}` — relogin 24/7 + xoay domain.

---

## 9. Vận hành live-monitor (để bạn biết — nó TỰ CHẠY, đừng đụng khi làm Pha C)

- **VPS**: `ssh varder4`. Container `live-monitor` (ảnh `dotnet/sdk:10.0`, mount `/opt/live-monitor`), proxy VN `live-gost`, keeper `hit-keeper`/`sxx-collector`/`b52-vnc`. Caddy site `livestream.varder4.online` → `live-monitor:8899`.
- **Relogin**: systemd `live-refresh.timer` (mỗi 15') chạy `refresh.sh` → container Playwright login Sunwin (+789/HIT/B52), ghi `seed.json`, monitor hot-reload (không chớp).
- **Trạng thái sống (kiểm 2026-11-12):** 305/306, 7 C5 (320–329), Volta 313, 789 (1305), SXX (1330), HK79 (1340) đều `feed=True`. HITCLUB (1310)/B52 (1320) hiện chết — giới hạn Cocos-app (token không xoay headless được, cần chủ dự án login tay + nạp token; **ngoài phạm vi 305/306+C5**).
- **Bẫy vận hành:** khối Caddy của site này bị **platform deploy ghi đè/xoá** → phải nối lại nếu dashboard rớt (memory `lane-aesexy`/`lane-live`). `/opt/live-monitor` **không phải git repo** — đẩy bằng scp/rsync; nguồn chuẩn là `deploy/live-monitor/*` trong repo này.

---

## 10. Tham chiếu

- `docs/NHIEM-VU-GAME-LIVESTREAM.md` — spec gốc (kiến trúc 4 pha, giao thức, ma trận rủi ro, §7 đặt chỗ).
- `docs/BAI-HOC-TU-HE-CU.md` + `docs/KIEM-CHUNG-HE-CU.md` — 6 bảo đảm đường tiền (bắt buộc cho Pha C).
- Memory làn: `lane-live` (305/306/323/C5 + relogin xoay domain), `lane-volta` (313 + sự cố domain đã sửa), `lane-789club`/`lane-hitclub`/`lane-b52`/`lane-sxxbet`/`lane-hk79` (các cổng cô lập).

---

*Bàn giao bởi agent làn Live, 2026-11-12. Phạm vi phiên đó: chỉ luồng live (data+video), giữ chạy 24/7. Pha C (game host + sổ cái) là của agent main.*
