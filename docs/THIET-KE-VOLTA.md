# Thiết kế & bàn giao: Volta (Bóng Đá Ảo MD5) — phân tích video + harvester

Ngày: 2026-11-11 · Trạng thái: 🟡 PHÂN TÍCH XONG — code harvester đã dựng (build sạch, TẮT mặc định); bước tải clip bị chặn vì nội dung được nhà cung cấp bảo vệ (xem §7, là điểm quyết định của team).

Tài liệu này để **dev tiếp tục** làn Volta. Đọc kèm: `docs/NHIEM-VU-GAME-LIVESTREAM.md` (khung Live lane), `docs/KE-HOACH-NEN-TANG.md` (6 bảo đảm đường tiền), `CLAUDE.md`.

---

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
