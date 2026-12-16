# Thiết kế Volta (Bóng Đá Ảo, 313) và Volta S (325): luồng dữ liệu, video, trò chơi có tiền

Ngày: 2026-11-18 · Trạng thái: 🟢 HIỆN HÀNH — Phần A: luồng dữ liệu và video (bắt sống 2026-11-11, thẻ dashboard chỉ-xem); Phần B: trò
chơi có tiền trên lớp tiền Live, plan G0 của làn `game/volta` **đã duyệt 2026-11-18**; G1 (luật 313) xong. Hợp đồng dây: `HOP-DONG-VOLTA.md`.

## Mục lục

- **Phần A — luồng dữ liệu và video (2026-11-11):** 1. Mục tiêu · 2. Video · 3. Giao thức REST · 4. Mô hình clip · 5. Mã đã dựng ·
  6. Ba hướng · 7. Clip được bảo vệ · 8. Hạ tầng · 9. Việc còn lại · Phụ lục
- **Phần B — trò chơi có tiền (2026-11-18):** B.0 Tóm tắt · B.1 Đã chốt · B.2 Kiến trúc · B.3 Chín điểm khó · B.4 Câu hỏi ·
  B.5 Thiết kế chi tiết · B.6 Plan G1–G5

> **Phần A là hồ sơ của làn game-live.** Hướng B (tải kho clip) và C (tự dựng clip) đã **đóng**: chủ dự án chốt 2026-11-11 chỉ xem qua
> player của nhà cung cấp, không tải, không lưu (memory `lane-volta`); mã harvester đã gỡ. Mã feed hiện có ở `main` là `VoltaLiveProvider`
> qua WebSocket push (không phải REST poller như §5 tả); feed 325 nằm ở `3084d33e`. Phần B dùng luồng đó cho tiền.

---

# Phần A — luồng dữ liệu và video (2026-11-11)

## 1. Mục tiêu & bối cảnh

- **Volta** = game cá cược **bóng đá ảo MD5** trên Sunwin (`https://web.sunwin.amsterdam/`). Hai bản:
  - **gid 313** `ico_volta` → bundle `Client/assets/volta_game` (sportsbook, mã client đỡ markets/kèo/parlay).
  - **gid 325** `ico_volta-balance` → bundle `Client/assets/volta_balance` (bản H/A + hũ slot "VOLTA").
- 🔴 **Sunwin chỉ chạy bản Home/Away "bàn thắng vàng"**: mỗi trận quyết **1-0** cho đội thắng. Không hoà, không phạt góc, không hiệp phụ (dù client code đỡ full sportsbook — Sunwin cấu hình bản đơn). Đã kiểm chứng bằng dữ liệu sống.
- **Mục tiêu chủ dự án**: không phụ thuộc video dựng-sẵn của nhà cung cấp; muốn tự chủ phần trình diễn trận.
- **Kết luận chiến lược** (xem §6): có 3 hướng; hướng "cào kho clip của nhà cung cấp về để standalone" vướng **bảo vệ nội dung** của họ (§7) → hướng tự chủ bền vững là **tự dựng clip** hoặc giữ **passthrough hợp lệ**.

---

## 2. Video đến từ đâu & cơ chế (đã xác minh sống 11/11)

Volta **không phải** dealer trực tiếp. "Video trận" là **clip VOD dựng sẵn**, mỗi trận một clip.

- **Nhà cung cấp**: họ domain **`sb21.net`** (cùng nhà SBDaga đá gà). Trang player webview: **`https://iuvtr.sb21.net/?link=<m3u8>&skip=<giây>`** (sau Cloudflare, nhúng trong `WebView`/iframe của client).
- **Stream thật**: **HLS trên AWS CloudFront `dnlip1cre71kt.cloudfront.net`** (`.m3u8` + `.ts` + `.aac`). Mỗi trận = **một asset `1-<32 hex>`** (vd `1-260fad5b98044271a08f1e403afea5bd`).
- **Dựng sẵn (VOD), KHÔNG live**: header của m3u8 có `server: AmazonS3`, `via: CloudFront`, **`x-amz-meta-mediaconvert-jobid`** (AWS Elemental MediaConvert = chuyển mã VOD theo file), `last-modified` cũ ~1 tháng. Edge phục vụ `SGN50` (Sài Gòn).
- **Đồng bộ "trực tiếp" giả lập**: client đặt `skip = |now − startTime| + 2` (giây) → mọi người xem tua tới đúng giây hiện tại của clip đã định sẵn. Xem `JVoltaLiveStreamView.loadWebView()` (`Client/assets/volta_balance/_restored_scripts/r006/JVoltaLiveStreamView.ts:150`).
- **Logo đội**: CloudFront khác `d39mzzwe2ijlir.cloudfront.net/logo-team-*.png`.
- **So với dealer thật** (Tài Xỉu/Baccarat live): dealer dùng `livecast.azhkthg1.net` (JStream, có token) / nanocosmos — **khác hẳn** Volta.

Hệ quả: kết quả trận (ai thắng, tỉ số 1-0, MD5) là **dữ liệu**, tách khỏi **video** (chỉ là lớp nhìn). Video = clip trong thư viện dựng sẵn, chọn theo kết quả MD5 đã định.

---

## 3. Giao thức REST của Volta (đã bắt sống 11/11, agent 32)

Mọi dữ liệu trận lấy qua **REST JSON thuần** — không cần WebSocket/MessagePack. (Client còn một WS `wss://novoga.sb21.net` cho đẩy real-time, nhưng REST đủ cho harvest.)

### 3.1 Setting → domain động
`GET https://gali.sb21.net/volta/setting?agentId=32` (không cần auth) →
```json
{ "domains": {
    "expose":  "https://volui.sb21.net/volta-be-ui",
    "betting": "https://volui.sb21.net/volta-be-ui",
    "oAuth":   "https://oauth.sb21.net",
    "socket":  "wss://novoga.sb21.net",
    "urlVideoJS": "https://iuvtr.sb21.net" } }
```
→ lấy `domains.expose` làm base cho mọi call dưới đây. **sb21.net có thể xoay domain** → luôn đọc expose từ setting lúc chạy, đừng ghi cứng.

### 3.2 Token Volta
`GET https://sport.azhkthg1.com/?command=get-token` với header `Authorization: <Sunwin accessToken>` (không scheme) →
```json
{ "data": { "token": "32-<hex>" }, "status": 0 }
```
→ `Sunwin accessToken` là token phiên Sunwin (Live token broker đã giữ trong vault `game.live_token_vault` key `sunwin`). Token Volta `32-<hex>` dùng cho các call dưới (query `?token=` hoặc header `token`).

### 3.3 Trận LIVE (có link video)
`GET {expose}/volta?agentId=32&token={voltaToken}&days=1&isLive=true` → mảng league; mỗi league `["2"]` = events; mỗi event là **object khóa chuỗi-số**:

| Khóa | Nghĩa |
|---|---|
| `0` | startTime (ISO) |
| `2` / `3` | home / away |
| `8` | eventId |
| `19` / `20` | logo home / away |
| **`22`** | **video m3u8 (CloudFront)** |
| `29` | hash |
| `7`,`24`,`31` | market/odds, tổng cược, danh sách cược live |

### 3.4 Trận ĐÃ XONG (kết quả)
`GET {expose}/volta/history?fromDate={ISO}&timezoneOffset=-420&matchType=4&size=N` (header `token`). **Thân là JSON-string lồng** (parse 2 lớp). `["1"]` = rows; mỗi row:

| Khóa | Nghĩa |
|---|---|
| `0` | startTime |
| `2` / `3` | home / away |
| `10` | eventId |
| `11` | **winner** (tên đội) |
| `13.h` | **MD5** (cam kết provably-fair) |
| `13.r` | kết quả mã hoá — **chứa tỉ số** dạng `_{home,away}_` (vd `_{0,1}_` = nhà 0, khách 1) |
| `14` / `15` | logo |

🔴 **KHÔNG có video ở history** → link video chỉ có ở feed LIVE (`volta?isLive`, field 22) hoặc getLiveLink. Harvest phải lấy link lúc trận còn live, dùng eventId để ghép kết quả từ history.

### 3.5 Link video theo yêu cầu
`GET {expose}/streaming/get-live-link/{eventId}/?brand=sun` →
```json
{ "h5Link": "https://dnlip1cre71kt.cloudfront.net/1-<hex>/Default/HLS/1-<hex>.m3u8",
  "startTime": 1794360152000, "type": 4, "src": "volta" }
```

### 3.6 Mã nguồn client đối chiếu (volta_game / r006)
`VoltaHttp` (`Client/assets/volta_game/_restored_scripts/r006/VoltaHttp.ts`): `volta()` (dòng 414), `voltaHistory()` (442, map ở `mapHistoryList` 471), `voltaStatisticsEvent()` (422), `placeBet()` (438). Endpoint thật bị để trống trong repo (`endpoints.json`, C2 Tier-2 `__EP`) — chỉ lộ ở site sống (đã ghi §3 trên).

---

## 4. Mô hình dữ liệu clip (metadata cần lưu)

Vì là bản H/A golden-goal, metadata một clip gọn:
```json
{
  "eventId": 398286,
  "assetId": "1-260fad5b98044271a08f1e403afea5bd",   // = khóa dedup (xem §5)
  "home": "Atletico Madrid",
  "away": "Bayern Munchen",
  "videoUrl": "https://dnlip1cre71kt.cloudfront.net/1-.../....m3u8",
  "startAt": "2026-11-11T01:22:32Z",
  "result": {                       // điền khi trận lên history
    "winner": "Away",               // Home | Away (so winner-name với home/away)
    "homeScore": 0, "awayScore": 1, // parse từ _{h,a}_ trong 13.r
    "md5": "f3d3cc4a...",           // provably-fair
    "resultRaw": "...."             // 13.r nguyên văn
  }
}
```
**Khóa dedup = CloudFront asset id** `1-<32hex>`, tách từ path m3u8 (`AssetIdOf`, §5). Mỗi trận một asset; **asset đã có thì bỏ tải** → chống trùng, chặn phình ổ cứng (đúng yêu cầu chủ dự án).

---

## 5. Code đã dựng (build sạch, TẮT mặc định)

Worktree **`H:\game-live`** nhánh **`game/live`**, thư mục `backend/src/Platform.Infrastructure/Games/Live/Volta/`. Build Infrastructure + Worker **PASS 0 lỗi 0 cảnh báo**. Harvester **OFF** trừ khi `Volta:Enabled=true`.

| File | Việc |
|---|---|
| `VoltaOptions.cs` | section config `Volta`: `Enabled`, `AgentId=32`, `SettingUrl`, `GetTokenUrl`, `ClipDir`, `FfmpegPath`, `ProxyRest`, nhịp poll, `DownloadTimeout`, `HistorySize`. |
| `VoltaFeedClient.cs` | tầng REST (dùng `IHttpClientFactory`, client `volta-harvester`): `GetExposeBaseAsync`, `GetVoltaTokenAsync`, `GetLiveMatchesAsync`, `GetHistoryAsync`; `AssetIdOf()` tách `1-<hex>`; `Unwrap()` xử JSON-string lồng; regex score `_\{(\d+),(\d+)\}_`. DTO `VoltaLiveMatch`, `VoltaFinishedMatch`. |
| `VoltaHarvester.cs` | `BackgroundService`: vòng poll live → tải clip mới → sidecar; poll history → gắn kết quả. Dedup theo asset id (file `.mp4` tồn tại + in-flight set). `RebuildFromDisk()` dựng lại map eventId→asset lúc khởi động. Đọc accessToken từ `LiveTokenVault("sunwin")`; không có token thì idle. DTO `VoltaClipSidecar`, `VoltaClipResult`. |
| `VoltaServiceCollectionExtensions.cs` | `AddVoltaHarvester(config)` (OFF unless `Volta:Enabled`; TryAdd `SunwinProxy`/`LiveTokenVault`; named HttpClient qua proxy). |
| (sửa) `Platform.Worker/Program.cs` | thêm `builder.Services.AddVoltaHarvester(builder.Configuration)` cạnh `AddSunwinFeed`. |

Khung Live lane tái dùng: `ILiveStreamProvider`, `LiveIngestionEngine`, `LiveRoundStore`, `LiveTokenVault`, `SunwinProxy`, `LiveConfigResolver` — xem `docs/NHIEM-VU-GAME-LIVESTREAM.md` §4 và `C5LiveProvider` làm mẫu.

**Remux HLS → mp4** (lệnh chuẩn, stream-copy không re-encode):
```
ffmpeg -hide_banner -loglevel error -y -i <m3u8> -c copy -bsf:a aac_adtstoasc <asset>.mp4
```
(`-bsf:a aac_adtstoasc`: sửa AAC từ MPEG-TS sang mp4. Video+audio của clip là 2 track rời `_540.m3u8` + `_audio.m3u8` → cần muxer, ffmpeg làm.)

---

## 6. Ba hướng đi tiếp

### A. Passthrough (Pha 1) — HỢP LỆ, chạy ngay, 0 art
Client Volta của nền tảng phát clip **qua chính trang player của nhà cung cấp** (`iuvtr.sb21.net`), đúng cách họ phục vụ. Backend chỉ cần:
- `VoltaLiveProvider : ILiveStreamProvider` (REST poller, như `C5LiveProvider`) đọc feed → đẩy lên dashboard view-only (như 305/306/323) **hoặc** phục vụ client Volta.
- Video: client tự nạp iframe player như bản gốc (Zero-Bandwidth — không kéo video về VPS).
- Nếu muốn **cược xu ảo trên nền tảng** (Pha C): dựng zone Volta + sổ cái (lớn, chưa làm cho game live nào — xem `NHIEM-VU-GAME-LIVESTREAM.md` §4.4). Bản H/A đơn giản (325) nhẹ hơn 313.
→ **Ưu**: hợp lệ, nhanh. **Nhược**: vẫn phụ thuộc nhà cung cấp.

### B. Harvest → standalone (code đã dựng, §5) — VƯỚNG BẢO VỆ NỘI DUNG (xem §7)
Ý tưởng: tải kho clip về, gắn nhãn kết quả, rồi chạy standalone **clip-driven** (rút clip → nhãn của clip LÀ kết quả → MD5 commit clipId → quyết toán). Mọi phần **trừ bước tải** đã có trong code (dedup, metadata, remux, lịch). **Bước tải bị chặn** — xem §7; đây là **quyết định của team**, tài liệu này không cung cấp cách vượt khoá.

### C. Tự dựng clip riêng — ĐỘC LẬP THẬT
Vì clip của nhà cung cấp họ khoá không cho lấy (§7), đường tự chủ **bền vững** là **sản xuất clip của chính mình**: render trận bóng đá ảo (engine 2D/3D hoặc công cụ dựng) xuất mp4 theo từng kết cục, transcode HLS (ffmpeg/MediaConvert) đặt trên CDN **của mình**, rồi dùng đúng cơ chế client đã hiểu (`getWebviewLink` + `?link=&skip=`) trỏ vào m3u8 của mình. Phần nặng là **sản xuất video**, không phải kỹ thuật phát. Chủ dự án từng xem đây là scope lớn — nhưng là hướng duy nhất **không đụng tài sản được bảo vệ của bên khác**.

---

## 7. 🔴 Điểm chặn: clip được nhà cung cấp BẢO VỆ — quyết định của team

**Phát hiện (đã kiểm chứng 11/11):** CloudFront trả **403 Forbidden** cho mọi yêu cầu lấy clip **ngoài ngữ cảnh trang player `iuvtr.sb21.net`** — kể cả **trình duyệt đã đăng nhập của chính chủ** (IP VN thật, phiên hợp lệ) khi `fetch` cross-origin cũng **403**. Nghĩa là nhà cung cấp **cố tình chỉ phục vụ clip bên trong player của họ** (chống hotlink/chống tải), và clip có thể **sống ngắn** sau trận.

**Vì sao harvester (§5) để TẮT phần tải:** để tải tự động, phải **giả danh trang player của nhà cung cấp** để vượt lớp chặn 403 đó. Đây là **vượt biện pháp bảo vệ nội dung của bên thứ ba** — đồng thời là vấn đề **điều khoản dịch vụ / pháp lý** (rút và tái-host thư viện VOD của họ). **Tài liệu này không cung cấp cách vượt khoá, và agent đã không hiện thực bước đó.**

**Team cần quyết** (với hiểu biết về ToS/pháp lý/rủi ro của chính mình): có theo hướng B hay không. Nếu **không**, dùng **A** (passthrough hợp lệ) và/hoặc **C** (tự dựng clip) — cả hai không đụng lớp bảo vệ của bên khác. Khuyến nghị kỹ thuật: **C** cho độc lập thật, **A** cho chạy nhanh hợp lệ.

---

## 8. Hạ tầng & deploy (khi chạy harvester/provider)

- **ffmpeg**: runtime worker là image **chiseled** (`aspnet:…-noble-chiseled-extra`, không shell/apt) → **không cài ffmpeg kiểu `apt-get`**. Nếu chạy phần tải, đặt harvester trong **container riêng có ffmpeg** (base Ubuntu thường + apt, như mẫu tool `backend/tools/live-monitor`) hoặc COPY static ffmpeg — **đừng phá chiseled của worker** (bảo mật). Container này đọc vault (DB) để lấy accessToken + dùng proxy Live (`live-gost`).
- **Volume**: mount `ClipDir` (vd `/opt/volta-clips`) cho container để clip bền qua recreate + lấy ra được.
- **Config** (section `Volta`): `Enabled`, `ClipDir`, (nếu khác) `SettingUrl`/`GetTokenUrl`/`FfmpegPath`. Phụ thuộc **Live lane bật + seed** trên cùng host (để có accessToken trong vault — đã có cho 305/306).
- **Proxy**: REST/token đi qua `SunwinProxy` (Live:ProxyUrl, `live-gost` VN) vì host datacenter có thể bị từ chối. Tải video (CloudFront) nên đi đường phù hợp theo kết quả §7 (team quyết).
- **Deploy**: nhánh `game/live` lên VPS theo `docs/VAN-HANH.md`; verify bằng hiện vật (log + thư mục clip), không bằng dòng "đã xong".
- **Đĩa**: dedup theo asset id chặn trùng; nếu thư viện provider hữu hạn thì đĩa ổn định sau vài ngày; **theo dõi dung lượng** phòng thư viện lớn.

---

## 9. Việc còn lại (checklist cho dev)

1. **Quyết §7** (A/B/C). Nếu B: team tự chịu trách nhiệm phần truy cập clip; agent không cung cấp.
2. Nếu **A**: dựng `VoltaLiveProvider` (REST poller) + bật Volta lên dashboard; (tùy chọn) zone Volta + sổ cái cho cược xu ảo (Pha C — lớn).
3. Nếu **B** (team tự quyết phần truy cập): bật `Volta:Enabled`, dựng container ffmpeg + volume, deploy, verify kho clip chảy + dedup chạy (chạy lại thấy "already have it").
4. Nếu **C**: khảo sát engine/pipeline dựng clip riêng; tái dùng `getWebviewLink`+`skip` của client trỏ CDN của mình.
5. Bổ sung `docs/NHAT-KY.md` khi làm; giữ tài liệu khớp mã nguồn (mã thắng nếu lệch).

---

## Phụ lục — tóm tắt field (tham chiếu nhanh)

- **Live event** (`volta?isLive`, object): `0`start · `2`home · `3`away · `8`eventId · `19/20`logo · **`22`video** · `29`hash.
- **History row** (`volta/history`, JSON-string lồng, `["1"]`): `0`start · `2`home · `3`away · `10`eventId · `11`winner · `13.h`MD5 · `13.r`result(`_{h,a}_`) · `14/15`logo.
- **get-live-link**: `{h5Link, startTime, type:4, src}`.
- **Score**: `_{0,1}_`→ nhà 0 khách 1 (khách thắng); so `winner`(tên) với `home`/`away` ra Home/Away.
- **Dedup key**: asset id `1-<32hex>` ở path m3u8.

---

# Phần B — trò chơi có tiền: Volta 313 + Volta S 325 trên lớp tiền Live (làn `game/volta`, 2026-11-18)

**Trạng thái: chủ dự án duyệt G0 2026-11-18** (qua lead: Q-V1 = A tỷ lệ cố định theo nhà cung cấp — 313 **1,98**, 325 **1,96** theo bản bắt khung; Q-V2–Q-V10 theo đề xuất); **313 gộp main `866b1b9a` (lead, chưa deploy); 325: G1–G4 xong** — feed sau công tắc tắt sẵn, chờ lead bật lúc deploy. Đọc kèm: `HOP-DONG-VOLTA.md` (dây client, có `file:dòng`),
`HUONG-DAN-VIET-GAME-LIVE.md` (lõi cấp gì), `THIET-KE-LIVE.md` §5 (đường tiền), `THIET-KE-QUAN-LY-BOT.md` §16.

## B.0 Tóm tắt

- **Trận và kết quả mượn của sb21** (Sunwin agent 32). Feed chạy trong worker và ghi hai bảng. `game.live_round` là gương ván cho tiền:
  `session_id` = eventId, giờ khoá = giờ bắt đầu trận, `result_raw` theo §B.5.3. `game.volta_match` (mới, V457) giữ chi tiết để hiển thị:
  đội, logo, giờ kết thúc, link clip, đối đầu, hũ của 325.
- **Cược, ván, tiền là của ta 100 %**, đều do lõi lo:
  - ván của ta, lô cược, quyết toán một giao dịch, huỷ-hoàn khi trận không có kết quả: người lái của lõi (`LiveRoundDriver`, `LiveBetStore`);
  - tài khoản AK 73, tham chiếu RK 32; đối soát `Livestream*`, nén P7b.
  - Làn không viết đường tiền.
- **Vỏ Volta** đặt trên GameHost, vì client Volta không nói C5 cũng không nói Dual:
  - REST: 313 `/volta/*`, 325 `/volta-s/*`;
  - socket trận: 313 khung văn bản `{t:"current"}`; 325 khung `{"1","3"}`;
  - socket cược riêng của 325;
  - socket chat `/ws/sport` dùng chung hai bản (đường get-bid đã trỏ sẵn tới đây mà chưa ai phục vụ, `HOP-DONG-VOLTA.md` §12).
  - Mọi lệnh cược đi `ILiveBetDesk`. Lời trả lời về tiền chỉ gửi sau COMMIT.
- **Đã chốt:** tỷ lệ **cố định, gồm vốn**, như nhà cung cấp đang dùng — 313 **1,98**, 325 **1,96** (Q-V1; bản bắt khung 18/11, §B.3.1). Như
  vậy luật chỉ là một `ILiveRules` như mọi game, lõi không đổi gì. Không làm "cân cửa": 325 không bao giờ nhận khung type 2 (Q-V2).

## B.1 Đã chốt (không bàn lại)

| Điều | Nguồn |
|---|---|
| Lớp tiền Live chung, mở rộng cho 313, 325 (AK 73, RK 32, `game.live_bet_*`); không RNG, không người lái trận, không tự dựng trận, không cần gạt kết quả; làn không viết đường tiền, không thêm AK/RK, không đụng `ledger.*` hay 5 hàm nén, không thêm công tắc | chủ dự án 2026-11-12 + đợt Live 2 (2026-11-18); CLAUDE.md §2 "Ngoại lệ — bản Live" |
| Video chỉ qua trang player của nhà cung cấp; KHÔNG tải, KHÔNG lưu, KHÔNG giả Referer, KHÔNG vượt bảo vệ | chủ dự án 2026-11-11 |
| Hũ 325 chỉ hiển thị: không `ILiveJackpotRules`, có bài canh | đợt Live 2 |
| Số tiền, người hiển thị = người ta + khách ảo (0 dòng DB, 0 sổ cái); không đưa thẳng số upstream (STAKE_CHANGE, ALL_STATISTIC, ô 24) | chuẩn 3 vòng góp ý Live |
| Núm bot trong cài đặt bot DB (bản mới bằng migration của làn); compose chỉ công tắc chính | `THIET-KE-QUAN-LY-BOT.md` §16 |
| 313 trước, 325 sau | chủ dự án 2026-11-11 |
| Số của làn: V457–V460, dấu EF từ `20261119130000`; mã lịch sử VT (313), VS (325) — `HistoryRounds.cs:1065-1077` chưa dùng; vá client #54 (313), #55 (325) | lead |
| `live-core-10` (V450: 313/325 vào bốn bảng Live, công tắc ĐÓNG, lease) | `origin/main` `b0ed1dd9` |

## B.2 Kiến trúc

```
 sb21 (agent 32) — WS novoga (313) · WS novoba (325) · get-token, setting ── qua live-gost (proxy VN)
        ▲
 WORKER  LiveIngestionEngine: VoltaLiveProvider (313) │ VoltaBalanceLiveProvider (325)   [Live:Volta:*:Enabled, mặc định tắt]
        │  ghi: game.live_round (trận kế tiếp mở cược + kết quả) · game.volta_match (mọi trận thấy: hiển thị)
        ▼
 GAMEHOST  lõi: LiveRoundDriver[313|325] (lease) · LiveBetWriter · LiveTables · ILivestreamChat
           làn: Games/Volta/Classic  — REST /volta/*, WS /ws/volta (current mỗi 1 s), place-bet → ILiveBetDesk
                Games/Volta/Balance  — REST /volta-s/*, WS /ws/volta-s (type 1 mỗi 1 s, 3, 4, 99), WS /ws/volta-s-bet → ILiveBetDesk
                Games/Volta (họ)     — chat /ws/sport (phòng "volta" → 313, "volta_balanced" → 325), trang player /volta/player
 API       lõi: /gw/live/sport/?command=get-token (vé agent) — client đọc data.token
 CLIENT    iframe trang player nhà cung cấp (redirect /volta/player → urlVideoJS thật) — clip CloudFront phát trong trang đó
```

- **Ba ranh giới của lõi giữ nguyên:**
  - worker không đụng tiền;
  - GameHost không gọi upstream, chỉ đọc DB;
  - monitor không phải đường tiền.
- **Worker là bên duy nhất nói với sb21.** Trang player trong iframe của người chơi do trình duyệt người chơi tải.
- `game.volta_match` tách khỏi `game.live_round` vì hai lý do:
  - gương ván của lõi chỉ có ô cho một nhà cái và một kết quả;
  - lõi mở ván ta trên ván Dealer **mới nhất** đang phase 1 (`LiveBetStore.cs:106-118`). Vậy feed chỉ được đưa vào `live_round` đúng trận
    đang mở cược, không phải mọi trận sắp tới. Các trận sắp tới nằm ở bảng hiển thị.

## B.3 Chín điểm khó

### B.3.1 Tỷ lệ trả (điểm số một)

- **313**:
  - Client hiện tỷ lệ của chuỗi `event[7][16][0]`; thiếu chuỗi thì hiện 1.98.
  - Client gửi lại `displayOdds` và `winnings` khi cược, nhưng không xử lý đổi kèo.
  - Số "+thắng" client tự tính = tiền đã cược × tỷ lệ trên nhãn (`HOP-DONG-VOLTA.md` §5, §13.2).
- **325**: client không hiện, không gửi, không dùng tỷ lệ. Tiền thắng là `PAYOUT "0"` do server tính.
- ⇒ Ở cả hai bản, chuỗi tỷ lệ là thứ **server của ta gửi**: tỷ lệ cố định làm được trọn vẹn, client hiện đúng, và số "+thắng" của 313 khớp
  tiền trả thật.
- **Upstream dùng tỷ lệ cố định, mỗi bản một số** (bản bắt chỉ-đọc 18/11 03:11–03:31 UTC — `HOP-DONG-VOLTA.md` §13.2): 313
  `1.98*<id>h 1.98*<id>a` ở 8.291/8.291 khung; 325 `1.96*Home 1.96*Away` ở 2.112/2.112 khung.
- **Chốt A** (Q-V1): một tỷ lệ cố định cho mọi trận, lấy số của nhà cung cấp khi bản bắt cho thấy nó cố định ⇒ 313 **1,98**, 325 **1,96**
  (lead 18/11). Hai bản khác nhau đúng một hằng số (`VoltaClassicRules.WinBp`, sau này `VoltaBalanceRules.WinBp`).
- **B (không đề xuất):** chép tỷ lệ theo trận của upstream. Khi đó lõi phải lưu tỷ lệ đã nhận vào từng cược và quyết toán theo nó — đổi đường
  tiền chung ⇒ **dừng, báo lead + Lõi Live trước khi viết**.

### B.3.2 Cửa sổ cược

- Chỉ cược **trước giờ bắt đầu**; không cược trong trận ở cả hai bản.
  - 313 khoá khi đếm ngược ≤ 2 s, theo đồng hồ máy khách.
  - 325 khoá ở `start − 4 s`, theo `[36]` của server — tính bằng **giây chẵn** (`[36]` làm tròn xuống) và chỉ trên một khung `"Active"`
    (§B.5.7: ta báo giờ bắt đầu để khoá rơi trên giây chẵn ≥ 2 s trước giờ khoá của ta).
- Feed ghi `bet_close_at` = giờ bắt đầu (ô `0`). Lõi tính `closes_at = bet_close_at − CloseMargin` (mặc định 3 s, `LiveBettingOptions`).
  Đề xuất giữ mặc định (Q-V5).
- 🔴 **Feed hiện có không mở được ván nào:** nó gọi `OpenAsync` với `bet_close_at` và `time_bet` đều null (`VoltaFeedWebSocket.cs:260`), mà
  `LEAST(NULL, NULL)` là NULL ⇒ lõi không bao giờ mở ván. Sửa ở G2a.
- **Số đo (bản bắt 18/11, `HOP-DONG-VOLTA.md` §13.4):**
  - trận kế hiện ra trước giờ bắt đầu 34–35 s (313), 24–25 s (325) ⇒ cửa sổ của ta ≈ 31 s / 21 s sau biên 3 s;
  - 325 tự đóng cược ~3 s trước giờ bắt đầu (`Finished`) — trùng giờ khoá của ta;
  - bắt đầu → kết quả 12–97 s (313), 14–48 s (325).
- ⇒ `LeastWindow` 5 s đủ; `VoidAfter` 10 phút (mặc định) chỉ chạm khi upstream bỏ trận — giữ mặc định, đo lại trên gương sau khi feed lên
  worker.

### B.3.3 Vỏ — mọi đường client gọi

- Danh sách đủ có ở `HOP-DONG-VOLTA.md` §3 (313: 17 REST + 1 WS + chat) và §7–§9 (325: 13 REST + 2 WS + chat).
- **Bắt buộc để vào game:**
  - 313: `sbConfigUrl` (trả `{"team":{},"league":{},"volta":{}}`), `getSetting`, get-token, `user/getUserByToken`, `/volta`, socket trận.
  - 325: `agents/123/settings`, get-token, `user/?token=`, cả bốn lời gọi của `Promise.all` (`statistics`, `user?token=`, `jackpot`,
    `statistics/player`), `/events`, socket nhà, socket cược.
- **Trả rỗng được** (luôn HTTP 200): thống kê, lịch sử kết quả, lịch sử cược, xếp hạng (`message:"Success"`, `data` rỗng), lịch sử hũ,
  `getStatusByTicketId`, `get-live-link`.
- Không gọi mạng: avatar, nhạc, cài đặt.
- Tuyến chết (§15 của hợp đồng) không phục vụ.

### B.3.4 Đăng nhập

- **get-token:** dùng vé agent của lõi, không viết lại.
  - `GET /gw/live/sport/?command=get-token`, `Authorization` = token sảnh ⇒ `{status:0,data:{token}}` — đúng ô client đọc
    (`HOP-DONG-VOLTA.md` §12).
  - Vé ràng phiên đăng nhập, sống tới hết phiên (≤ 12 h) ⇒ socket nối lại bằng vé cũ vẫn mở được.
  - Client xin vé mới mỗi 300 s ⇒ mỗi trang mở có ~12 vé/giờ, dọn mỗi giờ (`LiveAgentTicketSweep`); không cần sửa lõi.
- **get-bid đang `sport_domain: ""`** (`ClientConfigEndpoints.cs:220`) nên get-token của Volta hỏng. Hai cách:
  - đặt `sport_domain` = `…/gw/live/sport/` — một dòng của Api dùng chung, chỉ Volta và `sportbook` (không chạy) đọc khoá này (Q-L3);
  - hoặc vá client đọc một khoá endpoints.json.
  Đề xuất cách thứ nhất: client không phải đổi.
- **`loginAccessToken`:** Api không có lệnh này ⇒ client đi nhánh `refreshToken` và ghi đè `localStorage.user_token` của sảnh. Vá client
  #54/#55 theo khuôn Q10 = B của lõi (Qilin, các bàn C5): dùng token của sảnh, không gọi hai lệnh đó.
- **Vé chết:**
  - REST trả **HTTP 401 có chủ đích**: nhánh "10 s sau đăng nhập lại" của client xin vé mới. Phiên sảnh còn ⇒ chơi tiếp; phiên sảnh hết ⇒
    get-token `status:500` ⇒ client báo "Xác thực tài khoản thất bại! (402)" rồi về sảnh. Lỗi nghiệp vụ thì luôn HTTP 200.
  - Socket: đóng 1008 ⇒ client nối lại toàn phần.

### B.3.5 Chat — zone "Simms" của 313

- Chat của 313 **không đi zone Simms**: "Simms" chỉ xuất hiện trong khung ping `[7,"Simms",N,0]`. Khung Simms 1958/1959/1966 là mã chết.
- Socket chat = get-bid `ws_sport_domain` (`/ws/sport`, **hôm nay chưa ai phục vụ** ⇒ client nối lại toàn phần mỗi ~5 s ngay khi vào
  game). Đó là lý do làn **phải** phục vụ `/ws/sport` hoặc đặt khoá đó rỗng.
- **Đề xuất (Q-V6):** phục vụ `/ws/sport` bằng giao thức `{command}` của Volta trên `ILivestreamChat` của lõi (một phòng mỗi game,
  `game.live_chat`):
  - phòng `"volta"` ⇒ 313, `"volta_balanced"` ⇒ 325;
  - luật: số dư ≥ 20.000, dài nhất 50 ký tự;
  - bot chat theo chuẩn: biết giờ, đọc kết quả thật, không rep nhau, không `@tên`, slang chủ duyệt, biểu tượng hiếm, 24/7;
  - Volta không có người dẫn ⇒ không có câu nói với dealer;
  - client không có giao diện tip ⇒ không tip;
  - `fetchChatBox` luôn có ≥ 1 dòng (bot hoặc lịch sử).

> **Socket chat — ✅ ĐÃ LÀM 2026-11-18 (313):** `VoltaChatRoutes : ILiveRoutes` gắn `/ws/sport` MỘT lần cho cả họ (đăng ký bằng
> `TryAddEnumerable`, mỗi bản thêm phòng của nó qua `VoltaChatRoutes.Add`); `VoltaChatSocket` (khuôn `LoDeChatSocket` + `C5ChatSocket`):
> - đăng nhập bằng `accessToken` của sảnh trong khung đầu (`AuthenticateAccessTokenAsync` qua cửa DB của host); `?token=` của URL không dùng;
>   vé không ai ⇒ `{"command":"error"}` rồi đóng; chưa đăng nhập sau 10 s ⇒ đóng;
> - phòng theo `roomName` (313 `"volta"`); phòng của lõi (`ILivestreamChat`, luật 313: ≥ 20.000, ≤ 50 ký tự); dòng nghe được trong lúc
>   đọc lịch sử được giữ rồi kể SAU hộp chat, không kể lại dòng đã có trong hộp;
> - dòng xuống `{command:"chat", roomName, fromUser, message: "{\"chatContent\":…}", top: 0}`; tip và dòng không tên không bao giờ kể;
> - trong sổ socket live của lõi (xả 1012, đóng khi hết phiên).
> - 🔴 Hộp chat rỗng (không bot, không ai chat 7 ngày) ⇒ trang không hiện dòng sống tới khi tải lại: bot chat 24/7 (G2c) là thứ giữ
>   hộp luôn có dòng. Bot không dùng emoji ngoài BMP (trang xoá cặp surrogate, `r002/VoltaChatItemView.ts:77-80`).

### B.3.6 Lịch sử, thống kê, đối đầu, top — dựng từ dữ liệu ta

- **Lịch sử cược của người chơi:** 313 `groupReporting`, 325 `user/bet-history` ⇐ `ILiveBetDesk.ReadPlayerRoundsAsync`.
- **Tiền mình trên trận:** 313 `statistics/player`, 325 `statistics/player` ⇐ `StandingAsync` / vị thế ván ta.
- **Dải kết quả, lịch sử kết quả, đối đầu và phong độ 10 trận:** từ gương ván + `volta_match` (theo tên đội).
- **Top thắng ngày:** `ReadTopWinnersAsync` + người đua ảo; 313 `{message:"Success", data:[{name, score}]}`, 325
  `{message:"Success", data:[{displayName, total}]}`. Đường C5 của lõi không có `message` nên không dùng lại được.
- **MD5 / "Mã Kết Quả" của 313** (Q-V8): hiện mã của upstream khi feed thấy nó (ô `29` của trận live là hash — §3.3), không thì để trống;
  không bịa.

### B.3.7 325 — hũ (type 4) và PAYOUT (99)

- **Type 4:** số hũ + 5 ô cuộn **của upstream** (feed ghi vào `volta_match`), chỉ hiển thị.
  - `isWin` = upstream nổ ⇒ chỉ hoạt cảnh, không tiền.
  - Feed chưa thấy type 4 nào cho trận đó ⇒ cuộn dừng ở mẫu cố định không phải `VOLTA`, tất định theo eventId (không RNG).
  - Lịch sử hũ (A.11/A.12) rỗng ở bản đầu (Q-V7). Bài canh: luật 325 không cài `ILiveJackpotRules`.
  - **Nhãn hũ ở icon sảnh** (sửa 18/11 sau khi chủ thấy "0" trên prod): sảnh đọc `/api100/gameapi/public/jackpot/all` một lần lúc khởi động
    và phát `update-jackpot-<gid>` cho `JackpotItemView` của icon (`BEConfigLoaderView.ts:462-471`). Danh sách game Live ở đó chỉ gồm game có
    hũ trả tiền (`LiveJackpotStore.Games`) ⇒ 325 không có dòng ⇒ nhãn đứng ở 0 của prefab. Nay `ClientConfigEndpoints.JackpotsAsync` thêm một
    dòng 325 = `volta_feed(325).jackpot_amount` (`VoltaMatchStore.ReadIconJackpotAsync`) — đúng số hộp hũ trong game đang hiện, chỉ hiển thị,
    KHÔNG vào cổng tiền hũ; không có khi công tắc đóng hay feed chưa thấy hũ (không bao giờ bịa 0).
- **Type 99:** gửi riêng cho người chơi có vị thế ở ván ta vừa quyết toán: `"0"` = `Returned` (đọc DB sau COMMIT của người lái). Ván hoàn
  không gửi 99; số dư làm mới cho thấy tiền về.
- **Socket cược** — mọi khung `c: 200`, vì mã khác thì client im:
  - `Taken` / `AlreadyTaken` ⇒ `status "Active"`, `stake`, `winning` = cược × 1,96 (tỷ lệ của 325);
  - `Refused`, `Busy`, `NoRound` ⇒ `"Declined"` (không gì được ghi);
  - **`MayBeTaken` ⇒ `"Pending"`**: client hiện "đang chờ", không khẳng định gì; số dư làm mới cho thấy sự thật. Không bao giờ nói thua
    hay bị từ chối, không tự gửi lại.
  - Bảo trì ⇒ `c: 418`.

### B.3.8 Trạng thái trận ↔ gương ván

| Thời điểm (đồng hồ DB) | Ván ta | 325 `[34]` / `[1]` | 313 (client tự tính bằng đồng hồ máy) |
|---|---|---|---|
| trước `start − 4 s`, ván ta mở | 1 | `"Active"` / `false`, type 1 mỗi giây | `bet` |
| `start − 4 s` … `start` | khoá ở `start − 3 s` | `"Finished"` / `false` (như upstream) | đếm ≤ 2 s ⇒ khoá |
| `start` … có kết quả | 2 | `"Finished"` / `true` (video) | `watch` |
| có kết quả (phase 2) | 3 | `"Settled"` / `false`, `[25]` | `result` tới `finish + 4 s` |
| không kết quả quá `VoidAfter` | 5 → 4 (lõi hoàn) | `"Settled"`, `[25] = 0` (hoạt cảnh idle) | `watch` tới khi trận rời danh sách (kiểm ở G4) |

- Trận bị huỷ upstream = không bao giờ có ô `25` ⇒ lõi huỷ-hoàn sau `VoidAfter`.
- Kết quả ghi trước giờ khoá của ta ⇒ lõi hoàn (`ResultBeforeClose`).
- Kết quả không đọc được ⇒ lõi hoàn (`UnreadableResult`).
- **Bảo trì:**
  - feed im quá 3 phút (`game.volta_feed.last_frame_at`) và không còn trận mở ⇒ setting/settings trả `{errorCode:418}` (client báo bảo
    trì, về sảnh);
  - socket cược 325 trả `c: 418`;
  - place-bet 313 trả 2xx không `ticketId`.

### B.3.9 Video

- **313:** `get-live-link/<eventId>/` ⇒ `{h5Link: <m3u8 của upstream, ô 22 feed đã ghi>, type: 4}`. `setting.domains.urlVideoJS` =
  `https://<ta>/volta/player`.
- **325:** `volta_balance.getWebviewLink_4` = **`/volta-s/player`** (endpoints.json; trang của chính feed 325 — `volta_feed(325).video_base`;
  bản đầu ghi `/volta/player` là đọc nhầm feed của 313); `[22]` chỉ gửi khi `[1] = true`.
- **`/volta/player`** trả 302 tới `<urlVideoJS feed đọc từ setting upstream>/?<nguyên query>`, trừ tham số `token` (từ V1 đời B 15/12:
  trang đời B gửi chữ ký sảnh trong query, chữ ký đó không đi sang nhà cung cấp; trang Sunwin chỉ gửi `link` nên `Location` của Sunwin
  không đổi — [`cong/THIET-KE-VOLTA-DOI-B.md`](cong/THIET-KE-VOLTA-DOI-B.md) §7 V1). Iframe tải trang player của chính nhà cung cấp,
  y như cách Sunwin nhúng. Lợi:
  - tên miền nhà cung cấp không vào repo;
  - theo kịp khi sb21 xoay tên miền;
  - không chạm bảo vệ nào (không tải, không lưu, không đổi Referer).
- Chưa có link (trận chưa live) ⇒ `h5Link: ""`: 313 thử lại 5 × 2 s rồi báo "Không thể tải video…"; 325 không làm gì.
- **CSP:** lõi đã nới `frame-src 'self' https:` (13/11). **Phải chứng minh ở G3** rằng player phát trong client thật trên tên miền ta.
  Nhà cung cấp chặn nhúng từ tên miền ta ⇒ dừng, báo chủ, không vòng qua.

## B.4 Câu hỏi

### Cho chủ dự án (đề xuất đứng đầu)

| # | Câu | Đề xuất | Khác |
|---|---|---|---|
| Q-V1 | Tỷ lệ trả | **A: cố định, gồm vốn**, cả hai cửa — **chốt: 313 1,98, 325 1,96** (số của nhà cung cấp theo bản bắt 18/11; lead) | B: theo trận như upstream — đổi lõi, dừng chờ Lõi Live |
| Q-V2 | "Cân cửa" của 325 (type 2, hoàn phần dư) | không làm; không bao giờ gửi type 2 | làm ⇒ lõi phải có hoàn một phần lúc khoá |
| Q-V3 | Cược cả Nhà lẫn Khách cùng trận | **cấm** (tiền lệ 305/306); 313 báo "Đặt cược thất bại!", 325 `Declined` | cho phép |
| Q-V4 | Giới hạn | tối thiểu 1.000, bội 1.000, tối đa mỗi cửa = mỗi trận 50.000.000 (mặc định của 325; settings `"6"` = 50.001.000 vì client chặn khi `≥`) | số khác |
| Q-V5 | Giờ khoá | giờ bắt đầu − 3 s (biên mặc định của lõi; 313 khoá −2 s, 325 −4 s ở client) | đè theo gid |
| Q-V6 | Chat | phục vụ `/ws/sport` + bot chat theo chuẩn | tắt chat (get-bid `ws_sport_domain` rỗng) |
| Q-V7 | Hũ 325 | số hũ + cuộn của upstream, chỉ hiển thị; lịch sử hũ rỗng | lịch sử từ các lần upstream nổ (cần feed ghi) |
| Q-V8 | MD5 313 | mã upstream nếu feed thấy, không thì trống | — |
| Q-V9 | Bàn ảo | khách đứng 200 lúc đông, ở 15 phút, 20 người đua, chat 600 câu/giờ, không tip, top 200–800 tr (số đề xuất, chưa đo) | số khác |
| Q-V10 | Tên ở lịch sử hồ sơ | "Volta" (313, mã VT), "Volta S" (325, mã VS) | tên khác |
| Q-V11 | Logo đội (mở 18/11, G3) | để như hiện: feed ghi URL logo CloudFront của nhà cung cấp, trang `fetch()` nó, CSP `connect-src 'self'` chặn ⇒ ô logo hiện hình mặc định của prefab; không vòng qua | lead nới `connect-src` cho CDN logo của nhà cung cấp (trình duyệt người chơi tải thẳng từ CDN đó, tên miền có thể xoay) |

### Cho Lõi Live (thiếu ở lõi ⇒ làn dừng chờ, không tự vá)

> **Lõi Live trả lời 2026-11-18: cả ba là việc của lõi, làm ở `live-core-12`** (sau `live-core-11`), không migration; lõi báo tag khi đẩy.
> - **Q-L1:** lõi thêm `ILiveRoutes { void Map(WebApplication app); }`. Dòng `LiveGameCatalog` của làn đăng ký
>   `AddSingleton<ILiveRoutes, VoltaRoutes>()`; lõi gắn mọi `ILiveRoutes` một lần cạnh `MapC5Live` (Program.cs chỉ lõi đổi) và lộ tên chính
>   sách giới hạn tốc độ theo địa chỉ cho route của làn. Caddy: làn liệt kê đủ đường lúc bàn giao, lead sửa.
> - **Q-L2:** mọi `LiveDeskAnswer` mang `RequestId` (kể cả `MayBeTaken`); `ILiveBetDesk.ReadRequestAsync(roundId, requestId)` ⇒ `Taken` /
>   `NotTaken` / `Unknown`. `NotTaken` chỉ khi không có dòng VÀ ván ta không còn mở (trigger V356 cấm ghi sau khoá); còn mở mà chưa có dòng ⇒
>   `Unknown`. ⇒ `getStatusByTicketId` của 313: `Taken` ⇒ `Active`, `NotTaken` ⇒ `Declined`, `Unknown` ⇒ chờ (client hỏi lại sau 3 s).
> - **Q-L3:** lõi đặt get-bid `sport_domain` về get-token vé agent của lõi, kiểm đúng đường hai bundle ghép rồi báo giá trị cuối.

- **Q-L1 — chỗ gắn đường cho làn.** `LiveGameCatalog` chỉ đăng ký dịch vụ; vỏ Volta cần đường REST và WS riêng trên GameHost.
  - Đề xuất: một giao diện `ILiveRoutes { void Map(IEndpointRouteBuilder) }` mà dòng catalog của làn đăng ký, lõi gắn một lần cạnh
    `MapC5Live`.
  - Nếu không, lead cho làn thêm đúng một dòng `app.MapVolta()` ở `Platform.GameHost/Program.cs`.
- **Q-L2 — hỏi số phận một lệnh theo mã.** 313 hỏi `getStatusByTicketId` mỗi 3 s sau một lệnh "chờ"; muốn trả lời đúng cho
  `MayBeTaken` thì cần:
  - `BetAsync` trả mã yêu cầu nó sinh;
  - một lần đọc "lệnh này đã vào chưa" (nhận / không có / chưa biết).
  Chưa có thì 313 đành trả "Đặt cược thất bại!" cho một lệnh có thể đã vào — sai quy tắc 10, nên không làm.
- **Q-L3 — get-bid `sport_domain`.** Đặt `…/gw/live/sport/` (tệp chung `ClientConfigEndpoints.cs` + bài vàng get-bid).

### Cho game-live (feed Volta, tên miền sb21, token, video)

> **game-live trả lời 2026-11-18:**
> - **325 hiện không chạy trên prod** (từ 17/11 08:15 UTC): lần deploy monitor dựng từ main, mà main không có `3084d33e`. game-live xin chủ
>   đưa `3084d33e` lên main rồi deploy lại monitor (**Q-G3**: làn lấy `VoltaBalance*` từ main khi đã gộp; cần sớm thì cherry-pick, ghi nguồn).
> - **Q-G1, từ log của monitor** (4 mẫu 02:01–02:46 UTC 18/11): `"7":{"16":["1.98*406203h 1.98*406203a"]}`.
>   - Hai bên đều **1.98** — ủng hộ Q-V1 = 1,98; mới 4 mẫu, chưa đủ nói "cố định".
>   - Mã chọn = `<số trận>h` / `<số trận>a`, **không có offerId** ⇒ vỏ 313 dùng đúng dạng đó.
>   - Kết thúc → kết thúc ≈ **70 s** (8 trận). Phần còn lại (b, d, e, f, đo đủ c) cần khung nguyên văn.
>   - game-live đề xuất một socket riêng chỉ-đọc 20 phút, vừa bắt khung vừa là phép thử Q-G2 (theo dõi socket 313 của monitor, chớp ⇒ dừng).
> - **Q-G2:** đồng ý monitor đọc 313/325 từ DB, thứ tự §4.7 (monitor chuyển trước, worker bật sau). Hai điều kiện:
>   - DB mang đủ: nhãn cặp đấu, kết quả dạng tab, link video + giờ bắt đầu;
>   - vai trò `live_monitor_reader` (V355, hiện CHỈ `SELECT game.live_round`) được `SELECT` bảng `volta_match`. Đây là hợp đồng vai trò của
>     lõi (`LiveMonitorReaderTests`) ⇒ GRANT trong V457 làm cùng Lõi Live.
> - **Sửa feed:** làn sửa `Platform.Infrastructure/Games/Live/Volta`. Monitor dùng chung `VoltaFeedWebSocket` (313), nên phải giữ ba thứ:
>   nhãn dealer = cặp đấu, raw kết quả tab, `VoltaLiveState` (m3u8 + giờ bắt đầu); và build `backend/tools/live-monitor` trong nhánh làn.

- **Q-G1 — bắt khung chỉ-đọc.** ~20 phút khung `current` của 313 và khung type 1/2/3/4/99 của 325, từ socket monitor đang có (không mở
  socket mới), che vé. Để chốt:
  - tỷ lệ upstream ở `[7][16][0]`;
  - số trận trong một khung;
  - nhịp trận: bắt đầu → kết thúc, bắt đầu → bắt đầu, trận kế hiện trước bao lâu;
  - ô `29` (hash) có trong khung không;
  - chuỗi `[34]` thật của 325;
  - type 4 tới lúc nào.
- **Q-G2 — monitor và worker cùng giữ socket Volta.** Hai bên cùng mint vé Volta từ một access token Sunwin. Mint vé mới có làm câm hoặc đóng
  socket bên kia không (như cái "chớp" của C5, `THIET-KE-LIVE.md` §4.7)? Đề xuất: monitor đọc 313/325 từ DB như `--sunwin-from-db`, theo
  thứ tự an toàn của §4.7 — monitor chuyển trước, worker bật sau.
- **Q-G3 — mã feed 325.** Đưa `3084d33e` lên main, hoặc đồng ý cho làn cherry-pick bốn tệp `VoltaBalance*` (ghi nguồn trong commit).

> **game-live, bản bắt khung 2026-11-18 03:11–03:31 UTC** (socket riêng chỉ-đọc; `H:\game-live\capture\volta-capture-2026-11-18T0311.jsonl`
> sha256 `b5be4863…`, `.analysis.txt` `0e6311ce…`; 313: 8.291 khung trận + 7.873 khung top; 325: 2.112 type 1, 21 type 3, 41 type 4):
> - **Q-G1:** tỷ lệ cố định (313 1,98, 325 1,96); một trận mỗi khung; nhịp trận ở §B.3.2; ô `29` có ở mọi lượt trận 313; `[34]` của 325 là
>   `Active` / `Finished` / `Settled`; type 4 mỗi lần trận hiện ra và bắt đầu; clip `22` chỉ có từ giờ bắt đầu.
> - **Q-G2:** mint vé mới và giữ socket riêng 20 phút KHÔNG đá socket của monitor, cả hai chiều (0 lần đóng; monitor chỉ nối lại đúng trần
>   15 phút của nó) ⇒ worker và monitor cùng giữ socket Volta được (một mẫu 20 phút).
> - 🔴 **Dữ liệu cá nhân:** ô `"31"` (danh sách cược) và khung `{t:"top"}` của 313 mang tên người chơi thật ⇒ feed không lưu, không log chúng
>   (gỡ cả dòng log "first frame" của hai feed).

### Cho lead (lúc gộp / deploy)

- Caddy: `/volta/*`, `/volta-s/*` → gamehost (như `/lode/*`). Các socket nằm dưới `/ws/*`, đã tới gamehost sẵn.
- Compose:
  - worker `Live__Volta__Classic__Enabled`, `Live__Volta__Balance__Enabled` (mặc định tắt);
  - gamehost `Volta__Classic__Bots__Enabled`, `Volta__Balance__Bots__Enabled`.
- Tên đám đông của 320–329 dời một lần khi 313/325 vào `CrowdNames` (ghi khi bàn giao).

## B.5 Thiết kế chi tiết

### B.5.1 Họ và bản

| Phần | Chỗ | Nội dung |
|---|---|---|
| Họ (luật thuần) | `Games.Volta` | đọc `result_raw` (`VoltaResult`), cửa (`VoltaGate`: 1 Nhà, 2 Khách), bảng trả, chữ lịch sử; dựng chuỗi kèo + mã selection 313 |
| Bản 313 | `Games.Volta/Classic` (`VoltaClassicRules`) | gid 313, giới hạn |
| Bản 325 | `Games.Volta/Balance` (`VoltaBalanceRules`) | gid 325, giới hạn |
| Vỏ họ | `Platform.GameHost/Games/Volta/` | chat `/ws/sport`, `/volta/player`, kho đọc `volta_match`, bàn ảo + chat bot + top ảo dùng chung |
| Vỏ bản | `Platform.GameHost/Games/Volta/Classic`, `/Balance` | REST, socket, người kể của từng bản |
| Feed | `Platform.Infrastructure/Games/Live/Volta/` (của lõi / game-live) | làn sửa theo §B.5.4 sau khi game-live đồng ý; ghi nguồn |

### B.5.2 Luật (`ILiveRules`)

- `Gates` = {1, 2}. `Returns(raw)` theo tỷ lệ của bản (`WinBp`: 313 19 800, 325 19 600):
  - Nhà thắng ⇒ {1: `WinBp`, 2: 0};
  - Khách thắng ⇒ {1: 0, 2: `WinBp`};
  - bằng nhau, không đọc được ⇒ `null` (lõi hoàn).
- `ExclusiveGates` = {{1, 2}} (Q-V3).
- `Limits` = (1.000, 1.000, 50.000.000, 50.000.000) (Q-V4).
- `RakeBp` 0.
- `GateWords`: "Đội nhà" / "Đội khách". `ResultWords`: "`<Nhà>` 1-0 `<Khách>`".
- Không `ILiveJackpotRules` (bài canh cho 325).

### B.5.3 Hợp đồng `result_raw`

`<tên Nhà>\t<tên Khách>\t<bàn Nhà>\t<bàn Khách>` — giữ dạng feed đang ghi (`HOP-DONG-VOLTA.md` §13.3).

- Feed suy bàn từ ô `25`: 1 ⇒ `1\t0`, 2 ⇒ `0\t1`.
- Ô 25 khác 1/2 ⇒ không ghi.
- Tên đội có ký tự tab ⇒ không ghi (luật sẽ đọc ra 5 phần).
- Ghi vào `THIET-KE-LIVE.md` §4.3 (bảng `result_raw` các gid) ở G2a.

### B.5.4 Feed vào worker (G2a; cùng game-live) — ✅ ĐÃ LÀM 2026-11-18

> **Đã làm:** đọc khung thuần `VoltaFeedFrames` (không bao giờ đọc ô `31`), việc của một kết nối `VoltaFeedCourse` (dùng chung hai bản),
> hai socket dùng nó (gỡ log "first frame"; đồng hồ im lặng chỉ tính khung có trận), `VoltaMatchStore` (V457), công tắc
> `Live:Volta:Classic:Enabled` / `Live:Volta:Balance:Enabled` trong `AddLiveIngestion` (một khối `AddVolta`). Monitor vẫn build, chạy feed không
> có kho hiển thị. Bản bắt khung cho thấy hai bên cùng giữ socket không câm nhau, nên monitor giữ socket của nó được; chuyển sang đọc DB là
> lựa chọn của game-live (đã có quyền đọc `volta_match`).


1. Mã 325: cherry-pick `3084d33e` (bốn tệp `VoltaBalance*`, ghi nguồn), hoặc gộp khi game-live đưa lên main (Q-G3).
2. Công tắc cấu hình trong `AddLiveIngestion`, đúng một khối: `Live:Volta:Classic:Enabled`, `Live:Volta:Balance:Enabled`.
   - Mặc định tắt cả trong mã lẫn compose.
   - Mỗi provider một task, backoff riêng (engine có sẵn).
   - Đi qua `live-gost`; token từ seed (`IAccessTokenSource`).
3. Sửa feed (cả hai bản):
   - (a) mở ván trong `live_round` **chỉ cho trận kế tiếp sẽ bắt đầu** (trận chưa có kết quả, giờ bắt đầu sớm nhất còn ở tương lai), kèm
     `bet_open_at` = lúc feed thấy nó, `bet_close_at` = giờ bắt đầu, `dealer_name` = "`<Nhà>` – `<Khách>`";
   - (b) ghi mọi trận thấy vào `game.volta_match`: đội, logo, bắt đầu, kết thúc, link clip, hash, đối đầu 325, hũ 325, cập nhật khi đổi;
   - (c) kết quả như hiện có, chỉ khi ô 25 là 1/2;
   - (d) 325 đọc type 4 (hũ) vào `volta_match`;
   - (e) ghi `urlVideoJS` của setting upstream và giờ khung game gần nhất vào `game.volta_feed` (cho `/volta/player` và bảo trì).
4. Monitor: Q-G2.
5. Bài:
   - feed thuần trên khung vàng (từ Q-G1) ⇒ đúng lời gọi store;
   - DB thật: mở / ghi kết quả / hai lần thấy;
   - `LiveRegistrationTests` kiểu cờ tắt ⇒ không provider Volta nào;
   - đột biến: mở trận mới nhất thay vì kế tiếp ⇒ đỏ; ghi kết quả khi ô 25 = 0 ⇒ đỏ; cờ tắt vẫn đăng ký ⇒ đỏ.

### B.5.5 Bảng `game.volta_match` (V457, dấu EF `20261119130000`)

- Một dòng mỗi `(game_id, event_id)`. Ô:
  - `home`, `away`, `home_logo`, `away_logo`;
  - `starts_at`, `finishes_at`, `video_link`, `hash`;
  - `head_to_head jsonb`, `jackpot_amount`, `jackpot_slots`, `jackpot_won`;
  - `first_seen_at`, `updated_at`.
- Bảng nhỏ `game.volta_feed`, khoá `game_id`: `video_base` (urlVideoJS của setting upstream, đọc mỗi lần nối) và `last_frame_at` (khung
  game gần nhất — dùng cho bảo trì §B.3.8).
- Cả hai bảng có khoá chính và `CHECK (game_id IN (313, 325))`.
- Quyền: `platform_app` chèn / sửa / đọc.
- **Không tiền**, không vào đối soát. Dọn dòng quá 7 ngày (worker, mỗi giờ).

### B.5.6 Vỏ 313 (`Games/Volta/Classic`)

> **Dựng khung — ✅ ĐÃ LÀM 2026-11-18** (hàm thuần, chưa gắn đường: chờ `ILiveRoutes` của `live-core-12`):
> - `VoltaMatches` (họ): trận đang hiện = dòng mới nhất của `volta_match` (nhà cung cấp gửi đúng một trận mỗi khung); người thắng lấy từ
>   gương ván (thứ tiền quyết toán theo); tiền và số người mỗi cửa = của ta (chỉ khi ván ta nằm trên trận đó) + khách ảo.
> - **Giờ bắt đầu hiển thị** (`VoltaMatches.ShownStart`): trận có ván ta thì trang được báo `giờ khoá của ta − 1 s + độ khoá của trang`
>   (313: 2 s). Trang chỉ xét đếm ngược khi có khung (`updateEventList` ⇒ `setCountdown`, `r006/VoltaPopup.ts:299, 1347-1353`), một khung mỗi
>   giây ⇒ nhắm khoá đúng giờ khoá của ta thì nút tắt ở khung đầu tiên SAU giờ đó, muộn tới 1 s (e2e 313 lần chạy lại ở G4 của 325: 656 ms,
>   bấm lúc đó bị từ chối). Lùi một nhịp khung (`VoltaSocket.Every`) ⇒ một khung khoá trang trước giờ khoá của ta, pha nào cũng vậy (bài
>   `VoltaClassicFramesTests.The_pages_lock_falls_on_a_frame_before_our_close…`, đột biến M35 ⇒ ĐỎ; e2e: tắt 825 ms trước giờ khoá). Lệch giờ
>   clip 1–2 s, chỉ ảnh hưởng `skip` của video. **325 khác** (đếm theo giây chẵn, `VoltaBalanceMatches.ShownStartOf`): xem §B.5.7.
> - `VoltaClassicFrames`: `{t:"current",d:"<chuỗi>"}` đúng hình nhà cung cấp, `25`/`28` chỉ khi có kết quả, không bao giờ có `31`;
>   ping `ping_N` ⇒ `{"pong":N}`.
> - `VoltaClassicBodies`: setting, sbConfig, user, thống kê, thống kê trận (`r` chỉ khi đã có kết quả), tiền mình trên trận, lịch sử
>   kết quả, lịch sử cược (33 ô, giờ Việt Nam, chỉ ván đã quyết toán), place-bet (nhận / chờ / từ chối), trạng thái vé, link clip, xếp
>   hạng. Bốn tuyến bọc JSON hai lớp (`Twice`). Mã vé `<ván ta>-<request id>`.
> - URL dựng từ `Host` của yêu cầu, như các REST khác của game host.
>
> **Gắn đường — ✅ ĐÃ LÀM 2026-11-18** (trên `live-core-12`): `VoltaClassicRoutes : ILiveRoutes` (một dòng `LiveGameCatalog`; lõi gắn,
> không sửa `Program.cs`), mọi đường dưới `LiveRoutes.AddressPolicy`:
> - REST `/volta/…`: `setting`, `sbconfig`, `user/getUserByToken`, `user/getBalanceUser`, `volta`, `volta/statistics`,
>   `volta/statistics/player`, `volta/statistics/{league}/{event}`, `volta/history`, `volta/bet/groupReporting`, `volta/place-bet` (POST),
>   `bet/getStatusByTicketId`, `streaming/get-live-link/{event}/`, `ranking`, `player` (302 tới trang player của nhà cung cấp).
> - Socket `/ws/volta?token=`: một khung `current` mỗi giây, `ping_N` ⇒ `{"pong":N}`; trong sổ socket live của lõi (xả 1012, đóng khi hết phiên).
> - `VoltaBoard`: đọc bảng hiển thị mỗi giây cho mọi trang của host; bàn của tiền thì lấy tươi từ `ILiveBetDesk.TableOf` mỗi lần dùng (giữ
>   bản đọc của bàn trong bảng làm trang trễ thêm 1 s — bài host bắt được).
> - Cược: kiểm trận của `selectionId` = trận của ván ta đang mở, rồi `BetAsync`; trả lời sau COMMIT (nhận ⇒ vé + `Active`; từ chối ⇒ không vé;
>   không rõ ⇒ vé + `Pending`). `getStatusByTicketId` hỏi `ReadRequestAsync(313, người chơi của phiên, ván, lệnh)`; `Unknown` hay đọc hỏng
>   ⇒ `Pending`, không bao giờ `Declined`.
> - Vé chết ⇒ 401 (trang đăng nhập lại; hết phiên thì về sảnh); feed im 3 phút ⇒ setting `503 {errorCode:418}` (bảo trì).
> - **Caddy (lead):** thêm `/volta/*` → gamehost. `/ws/volta` đã nằm dưới `/ws/*`.

- **REST trên GameHost (`/volta/*`), luôn HTTP 200 trừ vé chết:**
  - `setting?agentId=` — `domains` trỏ về ta, `updateBalance` = `{timeRefeshBalance: 5, refeshWithAPI: true}`: trang tự hỏi
    `user/getBalanceUser` 5 s một lần. ⚠️ Bản đầu đặt `false` (tin lệnh 310 của sảnh) — **sai**, e2e client thật 18/11: sảnh có lobby thì
    `update-money` mang **nguyên khung** (`lobby r000/GamePlayManager.ts:720-721`), trang đọc một con số ⇒ nhãn số dư đứng yên sau cược.
    Lệnh 310 vẫn đặt lại bộ đếm của trang (`refreshInfo(true)`) ⇒ trang hỏi ngay giây kế;
  - `sbconfig`;
  - `user/getUserByToken`, `user/getBalanceUser` — `balance` nguyên xu;
  - `volta` (mảng thường);
  - bốn tuyến lồng hai lớp;
  - `volta/bet/groupReporting` (vé 33 ô, `eventName` có `"vs"`);
  - `volta/place-bet`;
  - `bet/getStatusByTicketId`;
  - `streaming/get-live-link/{id}/`;
  - `ranking`.
- **`place-bet`:**
  - `[7]` = `{"16":["1.98*<eventId>h 1.98*<eventId>a"]}` — đúng dạng upstream (game-live, Q-G1). `selectionId` = `"<eventId>h"` /
    `"<eventId>a"`. eventId phải là trận của ván ta đang mở ⇒ không thì "Đặt cược thất bại!".
  - `displayOdds`, `winnings` của client bị bỏ qua (tiền theo luật).
  - Nhận ⇒ `{ticketId: <mã>, status:"Active", selections:[{stake, winnings}]}`.
  - Không rõ ⇒ `{ticketId, status:"Pending"}` + `getStatusByTicketId` (Q-L2).
- **Socket `/ws/volta?token=`:**
  - đẩy `{t:"current", d:"<chuỗi>"}` **mỗi 1 s**; giải đấu `[2008, "Volta League", [trận…]]`;
  - trận đủ ô `0, 2, 3, 7, 8, 19, 20, 24, 25, 28`;
  - `[24]` = tổng ta + khách ảo;
  - pong `{"pong":N}`.

### B.5.7 Vỏ 325 (`Games/Volta/Balance`)

- **REST `/volta-s/*`:**
  - `agents/123/settings` — `"4"`: [`wss://<ta>/ws/volta-s`], `"6"`, `"7"`: `wss://<ta>/ws/volta-s-bet`;
  - `user/`, `user`, `user/balance` — số dư `"1234.567"`;
  - `jackpot`, `statistics`, `statistics/player`, `events`;
  - `volta-balance-bet` (dự phòng HTTP);
  - `user/bet-history`, hai tuyến lịch sử hũ (rỗng), `ranking`.
- **Socket nhà `/ws/volta-s?token=&playerId=`** (riêng từng người):
  - type 1 mỗi 1 s;
  - type 3 khi có kết quả mới;
  - type 4 khi hũ đổi;
  - type 99 cho người có vị thế sau quyết toán;
  - không bao giờ type 2.
- **Socket cược `/ws/volta-s-bet`:** nhận cả hai dạng URL (§9 của hợp đồng); trả lời theo §B.3.7.

✅ ĐÃ LÀM 2026-11-18 (G2b 325; `Games/Volta/Balance/`): `VoltaBalanceMatches`, `VoltaBalanceFrames`, `VoltaBalanceBodies`, `VoltaBalanceNarration`,
`VoltaBalanceRoutes`, `VoltaBalanceHosting`; phần họ dùng chung `VoltaPages` (vé của trang), `VoltaSocket` (khung bất đồng bộ, nhiều khung một nhịp,
trả lời bất đồng bộ). Khác dòng trên, do mã client cho thấy:
- **`/user/`, `/user`, `/user/balance` là MỘT thân:** ASP.NET định tuyến `/user/` và `/user` như nhau; số dư là **chuỗi nghìn, đúng 3 chữ số thập
  phân** (`"10049.000"`) — đọc đúng cả cách "bỏ mọi `.` rồi chia 1000" (`JVoltaHttpManager.getInfo`) lẫn `Number(...)` (`JVoltaHttp`); số nguyên
  thì cách đầu ra nhỏ 1000 lần.
- **Nhịp type 1 như upstream** (bản bắt: `Active` 2.051, `Finished` 40, `Settled` 21 khung cho 21 trận): mỗi giây khi `"Active"`, ngoài ra chỉ khi
  trận / trạng thái / `isLive` đổi — mỗi `"Settled"` làm trang hỏi số dư (A.4) và chạy hoạt cảnh kết quả. Type 4 khi đổi trận, lúc bắt đầu, khi
  feed thấy hũ mới (upstream: hai lần một trận). Type 3 khi có kết quả mới. Type 99 một lần cho ván ta vừa quyết toán, chỉ người có cược.
- **Trang video riêng `/volta-s/player`** (feed 325 ghi trang player gốc vào `volta_feed(325)`).

✅ Sửa ở G4 của 325 (2026-11-18) — **giờ khoá của trang 325**. Trang đếm bằng **giây chẵn** của đồng hồ server (`[36]` làm tròn xuống,
`r001/JVoltaController.ts:443-446`) và chỉ khoá nút khi nhận một khung `"Active"` có số đếm ≤ 0 (`r001:313-324`); `"Finished"` theo sau không
khoá gì (`r001:375-376`). Báo `giờ khoá của ta + 4 s` thì khoá rơi đúng giờ khoá của ta — mà `"Active"` dừng ở chính lúc đó ⇒ không khung
`"Active"` nào đếm ≤ 0, nút còn bật tới lúc trận bắt đầu (3 s sau), bấm lúc đó bị `"Declined"` (không ghi gì, nhưng trang không khoá như thiết
kế ghi). Nay `VoltaBalanceMatches.ShownStartOf`: khoá của trang đặt trên **giây chẵn cuối cùng cách giờ khoá của ta ≥ `LockLead` (2 s)**, cộng
4 s của trang ⇒ còn ≥ 2 s khung `"Active"` (một khung mỗi giây, `PeriodicTimer`) sau giờ khoá của trang ⇒ một khung khoá được trang, dù nhịp
lệch pha bao nhiêu. Giá: cửa sổ cược trên trang ngắn đi 2–3 s; `skip` video thêm 1–2 s. Bài `VoltaBalanceFramesTests.The_pages_countdown_…`
chạy chính phép tính của trang trên 6 giờ khoá × 40 pha nhịp (đột biến M33: công thức cũ ⇒ ĐỎ, không lần nào khoá). Kiểm trên client thật:
e2e 325 đo lúc nút tắt so với giờ khoá của ta.

### B.5.8 Người kể

- Mỗi bản một `BackgroundService` đọc:
  - `LiveTables.WaitForChangeAsync` — ván ta, tổng, số người;
  - kho `volta_match` — 1 s một lần, một câu đọc cho mọi socket của host.
- Từ đó dựng khung bằng phép thuần (`…Narration`, test vàng); mọi socket của host nhận cùng khung, trừ khung riêng (99, vị thế).
- Lời về tiền chỉ từ DB đã COMMIT.

### B.5.9 Bàn ảo, chat bot, top ảo, núm bot

- **Khuôn C5:** `Games/Sicbo/Live`, `Games/Baccarat/Live`; dùng `CrowdNames`, `LiveBotKnobs`.
- **Bàn ảo:** khách đứng cược ảo hai cửa ⇒ `[24]` (tiền + người) và `[24]` của 325. Chỉ hiển thị.
- **Núm bot:**
  - V458 (313) và V459 (325): mỗi migration một bản cài đặt mới theo mẫu `e2e/bot-admin-new-game.sql`;
  - `CrowdDay.SeedPeak` thêm 313, 325; `AddCrowdTimeline`; đọc núm lúc dùng;
  - log "không có tên" chờ `uses.IsKnown`;
  - `Bots.tsx`: `NAMES`, `LIVE`, `familyOf`;
  - chạy `BotSettingsDatabaseTests` sau migration.

> **✅ ĐÃ LÀM 2026-11-18 (313; các phần họ dùng lại cho 325):**
> - Họ `Games/Volta`: `VoltaBotOptions` (mỗi bản một bộ, compose chỉ `Volta__Classic__Bots__Enabled`), `VoltaCrowd` + `VoltaCrowdRoster`
>   (`CrowdNames`, đọc tên 5 phút một lần; log "không có tên" chỉ sau khi `uses.IsKnown`), `VoltaVirtualPlan`/`VoltaVirtualTable` (khách
>   một cửa, phỉnh của trang, mọi phỉnh trước 90 % thời gian cược, chỉ trên trận có ván ta), `VoltaVirtualTop` (20 người đua, 200–800 tr,
>   ghép người thật bằng `Ranked`), `VoltaChatPace`/`VoltaBotChatter` (gọi đội vừa đặt, phản ứng theo kết quả thật, câu theo buổi, đọc cầu
>   Nhà/Khách; không tip, không dealer, không emoji vì trang xoá ký tự ngoài BMP), `VoltaHosting.AddBots` (một lần cho cả họ).
> - `[24]` = ta + khách chỉ trên trận có ván ta (trận không có ván ta: không ai cược được ⇒ không hiện khách cược).
> - V458: bản cài đặt bot mới, dòng 313 (khách 200/15 phút, 80 % cược, 20 người đua, 600 câu/giờ, icon 0, nói cả khi không ai nghe,
>   50 dòng lịch sử, không tip, top 200–800 tr). `CrowdDay.SeedPeak` có 313; `Bots.tsx` có "Volta" trong nhóm Live.
> - 🔴 Báo chủ (§16.3 của THIET-KE-QUAN-LY-BOT): `CrowdNames` xếp chỗ theo gid ⇒ 313 đứng trước 320–329 ⇒ tên của các trang C5 dời một
>   lần (dần trong 20 phút) khi bản V458 có hiệu lực. Bình thường, chỉ hiển thị.

### B.5.10 Lịch sử hồ sơ

`HistoryWords.LiveCodeOf`: 313 ⇒ VT, 325 ⇒ VS; `ServiceOf`: "Volta", "Volta S" (Q-V10). Phần còn lại lõi lo (`HistoryRounds.LiveAsync`).
✅ ĐÃ LÀM 2026-11-18 (cả hai bản một lần; tệp chung `HistoryRounds.cs`, cạnh dòng 328/435 của hai làn kia — gộp có thể chạm nhau). Dòng
313: `#VT<eventId> - Đặt Đội khách(50,000), Kết quả : Portugal 0-1 England, Thắng 49,000` (`VoltaFeedMoneyTests`).

### B.5.11 Vá client (#54 313, #55 325; nhánh `volta/client` từ `6b2a149b`, worktree `H:\client-volta`)

- **Kỹ thuật, người chơi không thấy khác** — được sửa thẳng (CLAUDE.md §7):
  - bỏ `loginAccessToken` / `refreshToken`, dùng token của sảnh (khuôn Qilin / C5);
  - khoá endpoints.json:
    - 313 `sbConfigUrl`, `getSetting` (`/volta/setting?agentId=`), `voltaStaticsTopPerfomance`;
    - 325 `apiDomain` (`/volta-s`), `getTopWinning` (`/volta-s/ranking?gameId=325`), `getWebviewLink_4` (`/volta-s/player`).
- Ghi `VA-CLIENT.md` dấu **CHỜ GÓI**, không xin phát hành. Băm bundle ghi kèm nguyên lệnh của lead.

✅ ĐÃ LÀM 2026-11-18 (313; `VA-CLIENT.md` "Volta (313) — vá client #54"): nhánh `volta/client` `f3bc2caa` + `6fd1be0c` + `8a217f15`.
Khác dòng đầu của mục này ở hai chỗ, đều do client thật cho thấy:
- **Không bỏ hẳn việc làm mới token:** token sảnh sống 15 phút, get-token chạy mỗi 300 s ⇒ bỏ hẳn thì quá 15 phút trang mất vé và nối lại cả game.
  K1 bỏ `loginAccessToken` (vào game bằng token sảnh); K2 làm mới bằng refresh token của sảnh **chỉ khi get-token trả 500**, rồi hỏi lại một lần.
- **Chat cần hai vá** (K4, K5): lịch sử rỗng không được nạp, và khung chờ cả 30 ô ẩn hết "bẩn" — phòng dưới 30 dòng không bao giờ vẽ dòng mới.
- Backend kèm theo: `setting` bật `refeshWithAPI` (5 s) — lệnh 310 của sảnh không tới được nhãn số dư của trang (§B.5.6).
- **Thứ người chơi thấy khác bản gốc** (vd. chuỗi tỷ lệ cố định) ⇒ đã nêu ở Q-V1.

## B.6 Plan (313 trước; 325 lặp G1–G5 sau khi bàn giao 313)

Mỗi bước: tiêu chí verify bằng hiện vật + đột biến cho chốt mới (≤ ~12, chỉ mã tiền / chốt mới); một vòng soát đối kháng cho feed và
trả lời cược.

1. **G1 — luật thuần** `Games.Volta` + `Volta/Classic`; dòng `LiveRulesCatalog` (`new global::Games.Volta.Classic.VoltaClassicRules()`).
   - Verify:
     - bài thuần mọi cửa × {Nhà thắng, Khách thắng, hoà, 3 phần, 5 phần, chữ thay số, số âm, rỗng, tab thừa} — mỗi kết quả lạ ⇒ `null`;
     - `Limits.AreSound`; dựng / đọc lại mã selection;
     - `DependencyRulesTests`, `GameRulesPurityTests` xanh.
   - Đột biến: đảo cửa, hoà ⇒ Nhà, sai tỷ lệ ⇒ đỏ.
2. **G2a — feed vào worker** (cần Q-G2, Q-G3).
   - Việc: §B.5.4; V457; hợp đồng `result_raw` vào `THIET-KE-LIVE.md`.
   - Verify:
     - bài feed trên khung vàng;
     - bài DB mở / ghi;
     - cờ tắt ⇒ 0 provider;
     - trận giả `live-fake-round 313 --result "A\tB\t1\t0"` chạy hết vòng của lõi trên PG thật (mở → khoá → quyết toán).
3. **G2b — vỏ 313** (cần Q-L1; Q-L2 cho nhánh "không rõ").
   - Việc: REST, socket trận, chat `/ws/sport`, `/volta/player`, người kể, lịch sử VT.
   - Verify — host thật + PG thật + `LiveFakeFeed`:
     - **mỗi REST và mỗi loại khung có ít nhất một bài đi thật**: vào game → `current` → cược → khoá → kết quả → quyết toán;
     - số dư đúng từng xu, đối soát `Livestream*` sạch;
     - chat: login → fetchChatBox ≥ 1 dòng → chat phát lại cho người gửi.
   - Đột biến: trả lời trước COMMIT; selection trận khác vẫn nhận; `"Active"` cho lệnh không rõ ⇒ đỏ.
4. **G2c — bàn ảo + chat bot + top ảo + V458.**
   - Verify:
     - `BotSettingsDatabaseTests` xanh;
     - bài riêng: dòng 313 ở bản mới nhất;
     - tổng hiển thị = ta + khách, 0 dòng DB của khách.
5. **G3 — vá client #54** (CHỜ GÓI) + endpoints.json + video. ✅ 2026-11-18 (§B.5.11). Video trên tên miền ta chỉ chứng minh được sau
   deploy: trang player của nhà cung cấp không gửi `X-Frame-Options` / `frame-ancestors` (một GET 18/11), e2e chứng minh chuỗi iframe →
   `/volta/player` (302) → trang khác origin dưới CSP thật, 0 vi phạm.
   - Verify:
     - build Cocos cục bộ;
     - client thật vào game, thấy trận, thấy tỷ lệ;
     - **video phát trong iframe trên tên miền ta** (bắt `securitypolicyviolation`, ảnh chụp khung hình chạy).
6. **G4 — e2e client thật cục bộ** (khuôn `e2e/*live-local.mjs`, trận giả). ✅ 2026-11-18: `e2e/volta-local.mjs` + `e2e/volta-flow.mjs`
   (`NHAT-KY.md` "Volta 313, G3 + G4"); `HUONG-DAN-THU-VOLTA.md`.
   - Kịch bản: vào game, xem trận, cược, khoá, kết quả, trả thưởng, số dư khớp sổ, vào lại giữa trận, trận huỷ-hoàn.
   - Thêm `docs/huong-dan-thu/HUONG-DAN-THU-VOLTA.md`.
7. **G5 — bàn giao 313.**
   - Gộp `origin/main`, build cả solution, chạy lại lớp test của làn, đẩy `game/volta`.
   - Báo "Prompt Game": commit, số test, đột biến, tệp chung, nhánh / băm client kèm lệnh, đường Caddy / compose.
8. **325:** G1 (`Volta/Balance`) → G2a (feed 325 đã cắm ở bước 2, chỉ bật) → G2b (REST, hai socket, type 4/99, V459) → G3 #55 → G4 → G5.
   - ✅ G2b + G2c 325 2026-11-18: vỏ `/volta-s/*`, socket nhà + socket cược, type 1/3/4/99, bàn ảo / chat khách / top ảo theo gid, V459
     (§B.5.7; `NHAT-KY.md`).
   - ✅ G3 + G4 325 2026-11-18: vá #55 (K1–K5, CHỜ GÓI, `VA-CLIENT.md`); e2e client thật `E2E_GAME=325 e2e/volta-local.mjs` +
     `e2e/volta-s-flow.mjs` 36/36 và 37/37 (bàn ảo); giờ khoá trang 325 (§B.5.7), giờ khoá trang 313 lùi một nhịp khung (§B.5.6), `"Settled"`
     sau tiền; hướng dẫn thử Volta S (gỡ cùng 325 ở gói 2G). Còn G5.
   - ✅ G1 325 2026-11-18: `Games.Volta/Balance/VoltaBalanceRules` (1,96 = 19.600 bp, luật họ), dòng `[325]` của `LiveRulesCatalog`;
     bài canh hũ chỉ hiển thị (không `ILiveJackpotRules`). Đột biến M28 (tỷ lệ 313 trên 325) 4 bài đỏ, M29 (cho luật thành luật hũ) bài canh đỏ.
