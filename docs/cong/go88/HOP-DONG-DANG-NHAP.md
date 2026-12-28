# Hợp đồng dây — khởi động, đăng nhập, sảnh đời B (Go88, Hitclub)

Ngày: 2026-12-12 · Trạng thái: HIỆN HÀNH — thứ backend phải phục vụ để client đời B (Go88, Hitclub) đi từ màn tải tới sảnh: cấu hình
khởi động (profile), đăng nhập REST, socket card, sảnh. Bước 0.5 của `../KE-HOACH-HITCLUB-GO88.md`.

Mục lục: 1 Cấu hình khởi động · 2 Đăng nhập REST · 3 Socket card · 4 Sảnh sau đăng nhập · 5 Các socket khác · 6 So với Sunwin ·
7 Hitclub khác gì · 8 Câu hỏi mở

**Nguồn:** mã client Go88 `H:\out\go88_moi_PROJECT`, nhánh `cocos-2.4`, HEAD `8b2a3558f`, gốc `assets/scripts/`. Hitclub
(`H:\out\hitclub_PROJECT`, HEAD `5cde3ad30`) dùng cùng mã. Thư mục module từ `T625` trở lên mang số lớn hơn 1 ở Hitclub (vd. `T642/` thành
`T643/`, `T636/` thành `T637/`); phần khác thật ở mục 7. HEAD sau đó (Go88 `b05687e35`, Hitclub `2652deced`) chỉ thêm tài liệu bàn giao,
mã không đổi, nên số dòng vẫn đúng. Ký hiệu như `HOP-DONG-TAI-XIU.md`:
- **[TỰ ĐỌC]** — người lập đã mở dòng đó ngày 2026-12-12;
- **[AGENT]** — lượt trinh sát chỉ-đọc cùng ngày đọc và dẫn dòng;
- **[SUY]** — rút từ hai loại trên, chưa kiểm.

🔴 **Bí mật của chủ cũ** — passphrase của profile, muối của `sign`, site key reCAPTCHA, giá trị trong appConfig: tài liệu này chỉ ghi VỊ TRÍ,
không chép giá trị. Không giải mã `config-enc-v2.json`.

Viết tắt (dưới `assets/scripts/`):

| Viết tắt | Tệp | Viết tắt | Tệp |
|---|---|---|---|
| PS | `T024/ProfilerService.ts` | WHB | `T642/WSHandlerBase.ts` |
| MID | `T024/MIDIService.ts` | WCH | `T642/WSCardGameHandle.ts` |
| CAP | `T024/CaptchaManager.ts` | WMH | `T642/WSMiniGamesHandle.ts` |
| GCM | `T606/GameConfigManager.ts` | CGR | `T642/CardGameCommonRequest.ts` |
| GPM | `T606/GamePlayManager.ts` | WSC | `T020/WebSocketConnecter.ts` |
| GHM | `T606/GameHTTPManager.ts` | BS | `T070/BaseScene.ts` |
| FGM | `T606/FgIDConfigManager.ts` | VC | `T070/VersionController.ts` |
| LS | `T592/LoadingScene.ts` | LVC | `T589/LobbyViewController.ts` |
| PDN | `T619/PopupDangNhap.ts` | MGN | `T589/MiniGameNode.ts` |
| PD | `T636/PaymentDefine.ts` | LYS | `T626/LoyaltyService.ts` |
| LCA | `T256/loadConfigAsync.js` | GD | `T063/GameDefine.ts` |
| BC | `T602/BroadCast.ts` | MCH | `T642/MessageCardGameHandler.ts` |

Cờ `isLoginWebcc` / `isLoginWebccNoWallet` (chế độ nhúng cho đối tác) chỉ được khai `false` (GCM:310-311) và không chỗ nào gán `true`
[AGENT] ⇒ mọi nhánh "webcc" là mã chết, tài liệu bỏ qua.

## 1. Cấu hình khởi động (profile)

Client có HAI cấu hình độc lập [AGENT]:
- **Profile** (cấu hình máy chủ): PS nạp, `GameConfigManager.loadServerConfig` (GCM:740) đọc. Mọi URL đăng nhập, sảnh, socket nằm ở đây
  ⇒ **backend phải phục vụ tệp này**.
- **appConfig / `config-enc-v2.json`** (LCA): chỉ các framework game nhúng đọc. Đăng nhập và sảnh không dùng (mục 1.4).

Mục 1.1–1.4 tả client GỐC. Client đã vá của cổng (câu 8 = (b) của `../KE-HOACH-HITCLUB-GO88.md` mục 7) đọc profile JSON thường ở mục
1.5 và appConfig JSON thường ở mục 1.6.

### 1.1 Tải (`getUrlProfiler`, PS:49-101 [TỰ ĐỌC])

| Lần | Điều kiện | URL |
|---|---|---|
| 0 | localStorage `<env>_pro5_url` có giá trị | URL đó |
| 0 | trình duyệt, path không chứa `/preprod`, `/demo`, `/pre`, `/ToolLiveGames` | `location.origin + "/" + configName`; nếu URL chứa `localhost` ⇒ sang lần 1 |
| 0 | native | `_profileUrl` |
| 1 | chỉ trình duyệt | `_profileUrl` (= `GameConfigManager.profileUrl`) |
| 2 | — | tệp văn bản trên GitHub của chủ cũ (PS:81-87) |

- `configName` là đoạn cuối của `profileUrl`. Go88: `"8go88"`, `enviromentName` `"go88"` (GCM:90-91); Hitclub: `"ahit"` / `"hit"`
  (GCM:91-92) [TỰ ĐỌC].
  ⇒ Trên trang thật, profile nằm ở **`https://<tên miền>/8go88`** (Hitclub `/ahit`), cùng origin với trang.
- Lấy bằng GET dạng nhị phân (`arraybuffer`, timeout 30 s, GHM:378-404) [TỰ ĐỌC]. Client nối `?key=<Date.now()>` để phá cache; URL đã có
  `?` thì `&key=`, đã có `?key=` thì `&keyp=` (PS:118-127) [TỰ ĐỌC] ⇒ đường phục vụ profile bỏ qua chuỗi truy vấn.
- Thành công ⇒ client lưu URL vào `<env>_pro5_url` và lần sau thử nó TRƯỚC tiên (PS:228 [TỰ ĐỌC]).
- Hết các lần ⇒ popup "Không tải được dữ liệu, vui lòng thử lại sau" (PS:97-99 [TỰ ĐỌC]).
- Lần 2 lấy tệp trên GitHub của chủ cũ [SUY: nên vá client bỏ lần này — việc của bên client, câu 9 của plan].

### 1.2 Định dạng (PS:214-246 [TỰ ĐỌC]; thuật toán [AGENT])

1. Thân dưới 100 byte ⇒ client thử URL kế.
2. `MIDIService.readConfig(new Uint8Array(body), ref)` (MID:55-62). Passphrase `ref` đặt ở PS:88, đổi sang giá trị ở PS:90 khi URL khớp
   điều kiện ở PS:89. Hitclub cùng dòng, khác giá trị. Tài liệu không chép giá trị.
3. Thân là LZString `compressToUint8Array` (cặp byte big-endian ⇒ mã 16 bit) của một chuỗi.
4. Chuỗi đó là ciphertext CryptoJS dạng OpenSSL: base64 của `"Salted__"` + 8 byte muối + dữ liệu. Khoá 32 byte + IV 16 byte sinh bằng
   EvpKDF (MD5, 1 vòng) từ passphrase và muối; AES-256-CBC, PKCS7.
5. Bản rõ là UTF-8 JSON (MID:60-61).
6. Giải mã ném lỗi ⇒ thử URL kế. Nhưng `readConfig` trả `null` ⇒ không callback nào chạy (`if (i)` không có `else`, PS:219) ⇒ **màn tải
   treo** [TỰ ĐỌC].

⇒ Backend dựng profile bằng đúng phép ngược: JSON → AES-256-CBC (EvpKDF-MD5, muối ngẫu nhiên) → base64 dạng OpenSSL → LZString
`compressToUint8Array`. Cần passphrase mà client dùng (câu hỏi mở 3).

### 1.3 Khoá client đọc

Toàn bộ profile còn được giữ thô ở `_serverConfig` (GCM:754) và đọc qua `getConfig` / `getConfigByPath` (GCM:442-447) [TỰ ĐỌC].

`loadServerConfig` (GCM:740-1309) đọc 177 khoá cấp một (bước 0.2 đếm bằng script). Thiếu một khoá cấp một thì client giữ mặc định của
lớp: mọi lần đọc sâu đều đứng sau phép kiểm `null`/`undefined` của khoá cha. Script tìm ra điều đó; các khoá đường đăng nhập đã đọc tay:
`user` GCM:769, `app_info` 786, `server_vg` 808, `pay` 870 [TỰ ĐỌC]. **Bắt buộc**, thiếu thì client ném TypeError:
- `pay` và `pay.urls` (mục 2.5): thiếu `pay` thì ném lúc đăng nhập; có `pay` mà thiếu `urls` thì ném ở `parsePaymentUrl` (GCM:871, PD:115).
- có `server_vg` thì phải có cả `server_vg.card_game` và `server_vg.mini_game`: GCM:809-812 đọc thẳng `.uri` của cả hai; phép `if (M)` ở
  817 đứng sau lần đọc đó nên không chặn [TỰ ĐỌC].

`splitCf` (GCM:743-753) cho profile tự sửa chính nó theo hệ máy khớp điều kiện; profile của ta không có khoá này [TỰ ĐỌC].

| Khoá | Dòng | Dùng | Nguồn |
|---|---|---|---|
| `user.login_url` | GCM:770 | POST đăng nhập (mục 2) | [TỰ ĐỌC] |
| `user.verify_token_url` | GCM:775 | GET xác thực phiên (mục 2.6); origin của nó còn dùng cho VIP (mục 4.3) | [TỰ ĐỌC]; LYS [AGENT] |
| `user.auth_url` | GCM:770, 786 | captcha ảnh; gọi NGAY khi nạp profile nếu cần làm mới captcha | [TỰ ĐỌC] |
| `user.logout_url` | GCM:775 | POST khi bị đăng xuất | [TỰ ĐỌC] |
| `user.collect_url` | GCM:775-785 | POST một lần lúc nạp profile (localStorage `localCallZya23`) và một lần lúc đăng nhập (`localCallZya`, LS:630-636) — dấu vết của nhà vận hành cũ | [TỰ ĐỌC] |
| `user.register_url`, `login_wurl`, `verify_wr`, `auth_changepw_url`, `fb_login_url`, `update_info_url`, `isEnableCaptchaForApp` | GCM:770-786 | đăng ký, rút tiền, đổi mật khẩu… (`isEnableCaptchaForApp`: chuỗi độ dài lẻ ⇒ `false`) | [TỰ ĐỌC] |
| `server_vg.card_game.uri`, `.isSubProtocol`, `.isNeedVerifyTokenFirst`, `.isSkipVerifyWhenLogin` | GCM:809-821 | socket card (mục 3) | [TỰ ĐỌC] |
| `server_vg.mini_game.uri`, `.isSubProtocol` | GCM:810-811, 826-828 | socket mini (`HOP-DONG-TAI-XIU.md` mục 1) | [TỰ ĐỌC] |
| `pay` có `pay.urls` | GCM:870-893; PD:65-140 | `pay.urls.postSafeLoad` gọi ngay khi đăng nhập | [TỰ ĐỌC] |
| `app_info.app_id` | GCM:786-787 | ô `app_id` của thân đăng nhập | [TỰ ĐỌC] dòng đọc khoá; dùng ở thân: [AGENT] |
| `app_info.brandCode` + `app_info.env` | `T607/RMCAppInfoConfig.ts:11-14` | `bid` của cmd 20 (mục 4.1) | [AGENT] |
| `jackpot_url` | GCM:894-899 | GET một lần lúc nạp profile | [TỰ ĐỌC] |
| `top_user_url`, `inbox.*`, `quest.count`, `logDeviceURL` | GCM:754, 921 | mục 4 | [AGENT] |
| `gameStatusConfig.{urlAPIMaintenance, lsBaoTri, lsCommingSoon, lsHot, lsNew}` | GCM:769 | bảo trì từng game (mục 4.5) | [AGENT] |
| `configLivestream.*`, `lodeConfig.*`, `kenoSocket`, `numbergame.*` | GCM:921-1239 | socket riêng (mục 5) | [AGENT] |
| `reCaptchaInfo.{siteK, actLogin}`, `isEnableRecaptcha` | GCM:921; `T024/ReCaptchaManager2.ts:19-31` | reCAPTCHA (mục 2.1) | [AGENT] |
| `cfWeb.{isEnabled, isEnabledForRegister, isEnabledForLogin, isEnabledForVerifyToken}` | GCM:169-174, 808; PDK:221; PDN:474 | mặc định của client là BẬT: `isEnabled` và `isEnabledForRegister` true, hai ô kia false (GCM:169-174). Bật thì thân đăng ký (PDK:221) và thân đăng nhập (PDN:474) thêm ô `d` = `getSignedInUser(...)` của wasm. Profile có `cfWeb` thì client thay CẢ đối tượng (GCM:808), ô thiếu thành `undefined`; chỉ trong nhánh đó nó mới tự tắt `isEnabled` trên app native và trên `localhost`, `127.0.0.1` (cùng dòng). Không gửi `cfWeb` ⇒ đăng ký gọi `getSignedInUser` ở MỌI tên máy (mục 2.7) | [TỰ ĐỌC] |
| `fgIDConfig.pathInternals` | FGM:15 | header `X-FG-ID` | [AGENT] |
| `broadcast` | GCM:764-766 | chữ chạy mặc định, tách theo `\n` | [TỰ ĐỌC] |

Khoá chỉ phục vụ giao diện hay nội dung (đọc trong GCM:743-1309) [AGENT]: `versionInfo`, `wccGames`, `misc`, `publicLobbyConfig`,
`popup1111`, `banks`, `newBrand`, `bannerInfo`, `comingsoon`, `remoteconfig`, `naprutData`, `downloadapp`, `listMaintenance`,
`configEvents`, `roomConfig`, `configLobby`, `rankingConfig`, `c5Config`, `voltaConfig`, `themeConfig`, `aviatorConfig`, `otp.*`,
`eAuthenticator`, `forceUpdateVersion`, `firebaseConfig`…

**Profile của ta quyết dấu vết bên thứ ba** [SUY từ các dòng [TỰ ĐỌC] trên]: client chỉ POST `collect_url`, chỉ GET `jackpot_url`
khi khoá có giá trị ⇒ bỏ khoá khỏi profile là đủ, không phải vá client. `firebaseConfig` cũng thế [AGENT].

**`logDeviceURL` trên Go88: bỏ khoá KHÔNG đủ** [TỰ ĐỌC 14/12, e2e Bàn game bài thấy; dòng cũ ở đây viết "đủ" là sai]:
- `LoadingScene.onUserInfoRespone` (`T592/LoadingScene.ts:645-650`; bản build `b29a73f3` của `C:\Hitclubgo88\Client\go88-m1`: `:640-645`) gọi GET
  `logDeviceURL + "?fg=" + fingerprint` sau mỗi USER_INFO, khi khoá khác `null` / `undefined`.
- Giá trị mặc định là `""` (GCM:57). Client chỉ ghi đè khi profile có khoá không rỗng (GCM:921; bản `b29a73f3`: `:916`).
- Hệ quả: profile không có khoá thì trang gọi `/?fg=…` trên chính origin của nó, nhận về `index.html`, rồi `GameHTTPManager` ném
  `SyntaxError` ở `JSON.parse` trong `onreadystatechange` (lỗi không ai bắt).
- Đường gọi thứ hai (GPM:988, sau đăng nhập) kiểm `"" !=` nên đúng. Hitclub kiểm `"" !=` ở `T592/LoadingScene.ts:648`, nhưng
  `getDeviceInfo` (`T606/GamePlayManager.ts:881-884`, gọi ở `T619/PopupDangNhap.ts:678` sau khi đăng nhập ở popup) không kiểm URL nên cũng
  gọi (bản `7c84fc633`; dòng cũ ở đây viết "Hitclub kiểm đúng ở cả hai chỗ" là sai).
- Sửa (17/12, lead chọn): hồ sơ gửi `comingsoon: "logdevice"` cho cả hai client — công tắc của chính client, bỏ qua cả bốn chỗ gọi
  (`SimmsJsonProfile`; `../THIET-KE-SANH-DOI-B.md` §2.5). Vá client "Vá LD1" (`VA-CLIENT.md`) vì vậy đề xuất bỏ. Không đặt khoá thành một
  URL của ta: client sẽ gọi nó sau mỗi USER_INFO mà không được gì.
- e2e tha lỗi này chỉ ở bản đã soát, ràng bằng bảng băm (`e2e/genb-flow.mjs`, `LOG_DEVICE_DEFECT`). Mục tha chỉ tha, không đòi (0 lỗi vẫn
  qua) ⇒ gỡ được sau lần deploy có công tắc `comingsoon`.

**`eAuthenticator` không gửi** (lead cổng chốt 14/12, bước B6) [TỰ ĐỌC]:
- Lý do: gửi `{}` thì client gọi GET `/undefined`; gửi URL thật thì nó trỏ vào xác thực hai lớp mà không ai phục vụ.
- Hệ quả trên Hitclub a4589828e: client đọc khoá này mà không kiểm. Mở popup người dùng thì `PopupUserInfo.onLoad` →
  `LayerUserSecurityEAuthen.getQRCode` ném `TypeError` (`T627/PopupUserInfo.ts:98`, `T627/LayerUserSecurityEAuthen.ts:126-128`).
- Mỗi client có bảy chỗ đọc như vậy; làn Client vá dưới tên C4. Trước khi có bản build mang vá, e2e miễn đúng lỗi này (NHAT-KY, B6).

### 1.4 appConfig / `config-enc-v2.json` — ngoài đường đăng nhập

Bước 0.2 đã tự đọc LCA (183 dòng) và `T583/appConfig.js:18-20` [TỰ ĐỌC], trừ hai dòng ghi [AGENT].
- LCA chạy ở lần `require` đầu [AGENT]. Bản ship đặt `IS_DECODE: true`, `REMOTE_CONFIG_URL: "/config-enc-v2.json"`, và
  `REMOTE_CONFIG_URL_FULL` là một tệp trên `raw.githubusercontent.com` của chủ cũ (`T583/appConfig.js:18-20`).
- Nhánh tải (LCA:32-99):
  - trình duyệt, host khác `localhost`, có FULL ⇒ GET FULL (LCA:34-41). Trên trang thật nhánh này thắng: `/config-enc-v2.json` KHÔNG
    được tải;
  - trình duyệt, host khác `localhost`, FULL rỗng ⇒ trang có `window.dataConfigM` thì lấy nguyên nó, không tải gì (LCA:43-48); không
    có thì GET `(globalDomainSupport || location.origin) + REMOTE_CONFIG_URL` kèm `t=<buildTime>` (LCA:49-62);
  - host `localhost`, hoặc app native không FULL ⇒ dùng `appConfig` đóng gói (`appConfig-debug` khi localStorage `enviroment` chứa
    `test`), xong ngay (LCA:64-89);
  - app native có FULL ⇒ GET FULL (LCA:90-98).
- Trả lời (LCA:100-113): JSON hợp lệ thì dùng. Không phải JSON ⇒ `d` gọi `XOCypher.decode_config` (LCA:129), mà `T255/XOCypher.js` chỉ có
  `decode` (dòng 11) ⇒ TypeError ngay trong callback của XHR ⇒ cờ `IS_FINISHED_REMOTE` không bao giờ bật, nhánh lỗi `p` cũng không chạy;
  các framework chờ cờ đó đứng.
- Lỗi tải ⇒ `p` (LCA:114-127): lấy localStorage `appConfigLocalStore`, không có thì `appConfig` đóng gói, rồi bật cờ. [SUY] CSP chỉ cho
  cùng origin sẽ chặn GET FULL ⇒ client rơi vào `p` ⇒ framework nhúng chạy với URL đóng gói của chủ cũ.
- `IS_DECODE` bật ⇒ giá trị `API_URL`, `SOCKET_URL`, `IPMaster*` được giải bằng một khoá cố định trong mã (LCA:12-27; khoá ở LCA:18, 21 —
  chỉ ghi vị trí).
- `setUpSentry` (LCA:141-159, gọi từ `T241/globalNetworkV3.js:43`) chỉ làm gì khi trang có biến `Sentry`; không tệp nào trong
  `build-templates/` nhắc tới Sentry.
- Khoá đọc: `SOCKET_URL`, `API_URL` (framework nhúng V3), `URL_TOKEN`, `USER_TOKEN` (tên khoá localStorage chứa `token`), `URL_CODE`,
  `LOBBY_SCENE_NAME`, `LOGIN_IFRAME` [AGENT].

⇒ Đăng nhập và sảnh không cần tệp này. Game nhúng (Ktek) cần — ngoài phạm vi bước 0.5.

### 1.5 Profile JSON do cổng phát (client đã vá) — đã duyệt (lead cổng, 12/12)

Đọc mã ngày 12/12 trên Go88 `943b859c0` (mã giống `8b2a3558f`) [TỰ ĐỌC]. Hitclub: cùng mã, khác `configName` (mục 7).

**Tải** — thay cho mục 1.1:
- URL: `location.origin + "/" + configName`. Go88 `/8go88`, Hitclub `/ahit`. Cùng origin với trang, kể cả trên `localhost` (bản gốc
  bỏ qua `localhost`, PS:59).
- Client vá bỏ:
  - lần 1, URL của chủ cũ: `profileUrl` mặc định ở GCM:90, dùng ở PS:70-80;
  - lần 2, tệp trên GitHub: PS:81-87;
  - việc đọc URL đã lưu ở localStorage `<env>_pro5_url` (PS:53-55). Một bản build chưa vá chạy trên cùng origin có thể đã lưu URL lạ ở đó.
- `configName` vẫn rút từ đoạn cuối của `profileUrl` (PS:38-41). Vì vậy GCM:90 đổi thành đường cùng origin `"/8go88"` (Hitclub `"/ahit"`),
  không để rỗng.
- `GET`; client nối `?key=<Date.now()>` (PS:118-127) ⇒ server bỏ qua chuỗi truy vấn.
- Lỗi mạng hay thân hỏng ⇒ client thử lại cùng URL, tối đa 3 lần (bộ đếm PS:98), rồi hiện popup "Không tải được dữ liệu, vui lòng thử lại
  sau" (PS:99). Bản gốc treo màn tải khi `readConfig` trả `null` (mục 1.2, bước 6).
- HTTP ≥ 400 ⇒ như thân hỏng (vá GHM:307-314); bản gốc treo.

**Trả lời của server**:
- `200`, `Content-Type: application/json; charset=utf-8`, `Cache-Control: no-store`.
- Thân: một object JSON, UTF-8, không BOM. Không mã hoá, không nén, không passphrase ⇒ câu hỏi mở 1 (passphrase) hết hiệu lực với profile.
- Client vá đọc thân (`arraybuffer`, GHM:378-404) bằng `TextDecoder("utf-8")` rồi `JSON.parse`. Kết quả không phải object (mảng, `null`,
  số) ⇒ coi như thân hỏng. Object đó đi thẳng vào `loadServerConfig` (GCM:740), như bản rõ của bản gốc (MID:60-61).
- Đường `/demo` (PS:191-212) đọc `<URL profile>demo` (Go88 `/8go88demo`) cũng theo định dạng này. Server của cổng phát cả hai ở REST 2.1.

**Quy tắc nội dung**:
1. Mọi URL là URL tuyệt đối trên chính origin của cổng: `https://<tên miền cổng>/…` cho REST, `wss://<tên miền cổng>/…` cho socket.
   - Socket mở bằng `new WebSocket(uri)` (WSC:29-38): URL tương đối không chạy trên trình duyệt cũ.
   - VIP lấy origin của `user.verify_token_url` (mục 4.3).
   - Đường (path) do làn Phương ngữ chọn.
2. Client gọi đúng URL ghi trong profile, không lọc host [TỰ ĐỌC: GCM:769-1309 chỉ gán]. ⇒ Khoá nào trỏ ra ngoài origin cổng là một đường
   tới bên thứ ba: không bao giờ gửi.
3. Chỉ gửi khoá mà backend của cổng phục vụ. Thiếu khoá cấp một thì client giữ mặc định của lớp (mục 1.3); ngoại lệ là các khoá **bắt
   buộc** ở mục 1.3 (`pay.urls`; `server_vg` phải có cả `card_game` lẫn `mini_game`).
4. Profile không chứa bí mật: chỉ URL, cờ và nội dung hiển thị.

**Khoá cho Pha 2** (đăng nhập và sảnh; ý nghĩa ở mục 1.3, 2, 4):
- `user.{login_url, verify_token_url, logout_url, auth_url}`;
- `server_vg.card_game.{uri, isSubProtocol, isNeedVerifyTokenFirst, isSkipVerifyWhenLogin}`, `server_vg.mini_game.{uri, isSubProtocol}`;
- `pay.urls` (có `postSafeLoad`);
- `app_info.{app_id, brandCode, env}`;
- `gameStatusConfig.{urlAPIMaintenance, lsBaoTri, lsCommingSoon, lsHot, lsNew}`;
- `jackpot_url`, `top_user_url`, `inbox.count`, `quest.count`;
- `isEnableRecaptcha: 0`.

**Khoá KHÔNG gửi** — chúng chỉ phục vụ theo dõi, dịch vụ bên thứ ba hoặc thương hiệu khác:

| Khoá | Dòng | Nếu có giá trị |
|---|---|---|
| `user.collect_url` | GCM:775-785; LS:630-636 | POST lúc nạp profile và lúc đăng nhập. Client vá cũng bỏ hai lời gọi này |
| `logDeviceURL` | GCM:921; LS:646-650 | GET kèm vân tay thiết bị sau mỗi USER_INFO |
| `firebaseConfig`, `firebaseWebConfig` | GCM:1285, 921; `T024/FirebaseAnalytics.ts:25` | Firebase Analytics. Client vá không khởi tạo Firebase nữa |
| `analyticConfig` (`enable`, `endpoints`) | GCM:754; `T000/AnalyticService.ts:58-75`; LS:809 | gửi sự kiện tới `endpoints` |
| `cfTestCon` | GCM:754 (mặc định GCM:402-411) | đo kết nối tới URL trong khoá |
| `reCaptchaInfo`; `isEnableRecaptcha` = 1 | GCM:921; PDN:385; `T024/ReCaptchaManager2.ts:19-31` | reCAPTCHA của Google. Vỏ trang vá bỏ script reCAPTCHA ⇒ bật lên là hỏng đăng nhập |
| `cfWeb` có `isEnabled`, hoặc KHÔNG có `cfWeb` (mặc định bật, GCM:169-174) | GCM:808; PDK:221; PDN:474-480 | thêm ô `d` từ `wasm/main.wasm` của chủ cũ. Client vá gỡ tệp wasm này (lead cổng 12/12) ⇒ `getSignedInUser` không tồn tại: đăng ký ném `ReferenceError`, không gửi gì. Profile 2.1 gửi `cfWeb` tắt cả bốn ô |
| `splitCf` | GCM:743-753 | profile tự sửa theo hệ máy |
| `newBrand.*` | GCM:786; PDN:502-514 | trỏ người chơi sang tên miền của thương hiệu khác |
| `botTelgramURL`, `messenger_url`, `liveChatOriginalUrl`, `isUseLiveChatInhouse` | GCM:870, 900, 921 | mở trang hay iframe của bên thứ ba. `live_chat_url`, `hotlines`, `support_telegram_url`, `facebook_url` chỉ gửi khi admin đặt (V830, `../THIET-KE-SANH-DOI-B.md` mục 1) |

**Profile của bước 2.1** (plan 2.1 + 2.2 của làn Phương ngữ, lead cổng duyệt 13/12; quyết định của chủ: `../KE-HOACH-HITCLUB-GO88.md`
mục 2.1):
- Api phát, thay profile tĩnh mà cửa cổng phát tạm từ 13/12 (`deploy/portal/Caddyfile`, commit c168b0b9). Cùng bốn đường `/8go88`,
  `/8go88demo`, `/ahit`, `/ahitdemo` ở mọi cổng đời B; URL dựng từ `Platform:PublicOrigin`; không rẽ nhánh theo tên cổng.
- Cửa cổng (B5, `deploy/portal/Caddyfile`): bốn đường profile, `/api/user/*`, `/api/pay/safe-load` + `/api/pay/safe-transfer` + `/api/pay/verify-device-withdraw` (chat 03 đợt 4; mục 2.9), (Pha 3 C7a) `/api/history/*`, (TX MD5 M6) `/faq/*` và (mục 4.3) `/loyalty/ext/v1/profile` tới api; `/ws/card`, `/ws/mini` tới
  màu gamehost đang chạy (như `/ws/*` của Sunwin). Không đường nào khác của api ra ngoài (relay Live, `/health/ready` ở trong). Không
  access log: `verify?token=` mang `session_id`, `Sec-WebSocket-Protocol` mang `token2`. `DeployConsistencyTests` đối chiếu các đường
  này với hằng số trong mã (mọi tệp `SimmsJsonRest*.cs` từ C7a: hằng ở tệp partial trước đó lọt khỏi bài). `/api/history/*` có dấu sao
  vì client gọi `…/bets/?from=…` (có gạch chéo cuối), mà matcher `path` của Caddy so đúng từng ký tự.
- So từng khoá với profile tạm, CHỈ khác mười một chỗ — sáu của 2.1, thêm `bet_history_url` từ Pha 3 C7a, `jackpot_history_url` và `dua_top_tx` từ C7b, `rankingConfig.urlRanking` từ C7c, `deleteLSCConfig.url` từ phiếu 06 mục 5 (bài test so cây JSON, đòi đúng tập khác biệt này, và ghim nguyên byte `cfWeb`,
  `configLobby`; profile chỉ đi bằng JSON nên chỉ có một mã hoá). Hai chỗ `cfWeb`, `configLobby` thêm ở B6 (lead cổng duyệt S2, S3 ngày
  14/12) sau khi e2e trên bản build Hitclub a4589828e bắt được lỗi; dòng client dẫn theo nguồn đã vá của bản build đó (Hitclub `C:\Hitclubgo88\Client\hitclub`
  a4589828e, Go88 `C:\Hitclubgo88\Client\go88-m1` 41bdc9a8):

| Khoá | Profile tạm | Profile 2.1 | Vì sao |
|---|---|---|---|
| `server_vg.card_game.isSubProtocol` | `false` | `true` | tắt thì bản web mở socket không kèm `["jwt", token2]` (WSC:29-38) ⇒ handle rỗng, socket 401 |
| `server_vg.mini_game.isSubProtocol` | `false` | `true` | như trên |
| `user.register_url` | không có | `https://<host>/api/user/register` | đăng ký chạy thật (mục 2.7). Thiếu thì client POST vào chính trang |
| `profileSource` | `"portal-door-temporary"` | không có | khoá đánh dấu profile tạm, client không đọc |
| `cfWeb` | không có | `{"isEnabled": false, "isEnabledForRegister": false, "isEnabledForLogin": false, "isEnabledForVerifyToken": false}` | không gửi thì mặc định của client bật (Hitclub GCM:151-156, Go88 GCM:170-175) ⇒ đăng ký ném `ReferenceError: getSignedInUser` (PDK:221). Client thay cả đối tượng (Hitclub GCM:815, Go88 GCM:803) ⇒ gửi đủ bốn ô, đúng tên |
| `configLobby` | không có | `{}` | không gửi thì client giữ `null` (Hitclub GCM:366, Go88 GCM:357) và nút hũ của sảnh đọc `configLobby.configJackpotsNode` không kiểm (`T588/JackpotsNode.ts`:40-41) ⇒ `TypeError`. Mọi chỗ đọc khác có kiểm và rơi về JSON đóng gói trong bản build (`T589/LobbyViewController.ts`:379-381 Hitclub, :328-330 Go88) |
| `bet_history_url` | không có | `https://<host>/api/history/bets` | nút lịch sử cược của Tài Xỉu, Mini Poker, Kim Cương, Trên Dưới (Pha 3 C7a; `HOP-DONG-MINI-SLOT.md` §7.1). Client đọc thành `getSlotsTransactionURL` (GCM:754) rồi nối `/?from=…&size=…&game_id=vgmn_N`; tab "Lịch sử cược" của popup tài khoản gọi không `game_id` ⇒ mọi game (phiếu C2a, mục 4.9) |
| `jackpot_history_url` | không có | `https://<host>/api/history/jackpots` | nút lịch sử nổ hũ của Mini Poker, Kim Cương, Trên Dưới (Pha 3 C7b; `HOP-DONG-MINI-SLOT.md` §7.2). Client (GCM:754) nối `?game_id=<số>&offset=…&limit=…`, không token |
| `dua_top_tx` | không có | `https://<host>/api/history/top` | nút xếp hạng của Mini Poker, Kim Cương, Trên Dưới (Pha 3 C7b; `HOP-DONG-MINI-SLOT.md` §7.3). Client đọc thành `duatopTxURL` (GCM:754), POST `?type=turnover&from=0&size=20&gid=vgmn_N` kèm `X-TOKEN` |
| `rankingConfig` | không có | `{urlRanking: "https://<host>/api/history/ranking/"}` | nút xếp hạng Tài Xỉu (Pha 3 C7c; `HOP-DONG-TAI-XIU.md` §6). Client (GCM:1283-1284) nối `top/vgmn_100/{daily\|weekly}/win` hoặc `top-jp/vgmn_100/{daily\|weekly}`, GET kèm `X-TOKEN`. Chỉ khoá `urlRanking`: tab mặc định theo client |
| `deleteLSCConfig` | không có | `{url: "https://<host>/api/history/settings"}` | nút "tự xoá lịch sử cược" và hai ô chọn thời gian của popup cài đặt (phiếu 06 mục 5; mục 4.10). Chỉ khoá `url`: client gộp đối tượng này lên mặc định của nó (`T607/RMCDeleteLSCConfig.ts`:11-13), vốn có đủ mười mốc nhưng không có địa chỉ nào |
| `nativeMapping` | không có | `{}` | tên hàm cầu nối của bản app, trang web không có. Thiếu khoá thì màn đăng nhập in lỗi "SKIPPED Trying to set empty mapping" ra F12 (`T592/LoadingScene.ts` Hitclub :823, Go88 :799 → `T024/GameUtils.ts` Hitclub :71, Go88 :133; chủ báo 27/12). Đối tượng rỗng thì `getFunctionName` trả nguyên tên, như khi không có khoá |
| `inbox` | không có | `{list, system, read, delete, count}` → `https://<host>/api/inbox/{user,system,read,delete,count}` | hộp thư + chuông (phiếu C, C1; mục 4.7). Client (Go88 GCM:918, Hitclub GCM:932) lấy từng khoá làm URL một lời gọi POST. Thiếu thì URL `""` = chính trang ⇒ chuông không đếm, thư không hiện |
| `quest` | không có | `{list, reward, count}` → `https://<host>/api/quest/{list,reward,count}` | nhiệm vụ (phiếu C, C3a; mục 4.8). Client đọc như `inbox` (cùng dòng GCM). Thiếu thì popup "Nhiệm vụ" POST vào chính trang ⇒ "Không thể kết nối đến máy chủ !" (`T586/EventController.ts`:182-186) |
| `popupEventConfig` | không có | `{lsEvents: []}` | tab "Sự kiện" của cùng popup (phiếu C, C3a; mục 4.8): `getEventPopupConfig` chép khoá này (`T607/RMCPopupEventConfig.ts`:14-16), `TabEventController.initData` đọc `lsEvents.length` không chặn (`T587/TabEventController.ts`:42-52) ⇒ thiếu khoá là tab ném lỗi; mảng rỗng hiện nút "không có sự kiện" |
| `user.update_info_url` | không có | `https://<host>/api/user/update-info` | hộp thông tin tài khoản: đổi avatar, đổi mật khẩu (chat 03 đợt 4; mục 2.8). Thiếu thì bốn tên của client (`changePassURL`, `changeUserName`, `activatePhoneURL`, `updateUserIDURL`) POST vào chính trang |
| `user.auth_changepw_url2` | không có | `https://<host>/api/user/auth` | ảnh captcha của popup đổi mật khẩu (mục 2.8). Thiếu thì popup xin captcha ở chính trang ⇒ không bao giờ có ảnh |
| `pay.urls.postSafeTransfer` | không có | `https://<host>/api/pay/safe-transfer` | két sắt: nạp vào két, rút khỏi két (chat 03 đợt 4; mục 2.9). Thiếu thì nút Chuyển POST vào chính trang |
| `pay.urls.postVerifyDeviceWithdraw` | không có | `https://<host>/api/pay/verify-device-withdraw` | kiểm thiết bị trước khi rút khỏi két, chỉ gọi khi người chơi đã có số điện thoại (mục 2.9) |
| `eAuthenticator` | không có | `{info, register, unbind, androidURL, iosURL, webURL}` → `https://<host>/api/user/totp`, `…/totp/register`, `…/totp/unbind` + ba trang tải app | tab bảo mật: mã QR, kích hoạt, hủy (chat 03 đợt 4, gói 1b; mục 2.10). Client lấy nguyên đối tượng (GCM:764 Hitclub, :772 Go88) rồi gọi từng khoá theo tên. Thiếu cả khoá: bản client đã vá bỏ qua êm (`null == eAuthenticator` ⇒ không gọi gì), chưa vá thì ném `TypeError` |
| `otp` | không có | `{register, unbind, setting}` → `…/totp/register`, `…/totp/unbind`, `https://<host>/api/user/otp/setting` | ba nút radio + hai công tắc của tab bảo mật (mục 2.10). **Cố tình không gửi** `get-otp` (client hỏi bằng `hasOwnProperty`: đó là mã Telegram/SMS server này không gửi) và `info` (`requestGetOTPInfo` không có chỗ gọi nào trong cả hai client — công tắc đi theo trả lời đăng nhập và xác thực phiên) |

- Giữ nguyên: `user.{login_url, verify_token_url, logout_url, auth_url}`, `server_vg.card_game.{uri, isNeedVerifyTokenFirst: false,
  isSkipVerifyWhenLogin: false}`, `server_vg.mini_game.uri`, `pay.urls.postSafeLoad`, `isEnableRecaptcha: 0`.
  `popupFAQRemoteConfig` trỏ các nút trợ giúp vào ảnh luật của ta ở `/faq/<ảnh>-<sha8>.png` (chỉ tên băm; tên lạ 404) từ gói X 26/12
  (`SimmsJsonFaq`). Trước đó là `{}`: bản client chưa có vá FAQ-1 không vẽ được ảnh FAQ từ xa nào (`HOP-DONG-TAI-XIU-MD5.md` §11 mục 3). Ảnh luật
  có sẵn trong client không phục vụ: bị cắt ở popup màn dọc (`HOP-DONG-MINI-SLOT.md` §7.4).
- Không gửi `activePublicLobbyWeb` (chủ chốt không bật sảnh công khai), cũng không gửi các khoá REST sảnh `jackpot_url`, `top_user_url`,
  `gameStatusConfig` (chưa phục vụ). `inbox` gửi từ phiếu C (C1, 18/12; mục 4.7); `quest` và `popupEventConfig` từ C3a (mục 4.8). Lead cổng chốt 14/12 (C7): `top_user_url` (Tài Xỉu tô màu chat theo top)
  giữ như hôm nay, không gửi. `deleteLSCConfig` cũng từng để trống như thế — thiếu nó thì mặc định của client
  (`T607/RMCDeleteLSCConfig.ts:4-11`) không có `url`, và cả hai cổng gọi `GET /undefined` ở lần vào sảnh đầu
  (`T589/LobbyViewController.ts:974`) ⇒ 404, nhánh lỗi; vá U-1 (26/12, gói Y) làm client không gửi gì khi địa chỉ thiếu. Từ phiếu 06 mục 5
  (lead chốt 27/12) cổng gửi `deleteLSCConfig.url` và phục vụ thật (mục 4.10). REST VIP (mục 4.3) trả 404 ⇒ nhánh lỗi, vô hại.

Khoá của game và nhà cung cấp — `configLivestream`, `kenoSocket`, `numbergame`, `lodeConfig`, `sbConfig`, `SportsbookConfig`, `c5Config`,
`voltaConfig`, `urlTXLive*`, `urlXDLive*`, `socketTechPlay`, `urlSocketXD`, `urlKeno`, `urlApiAuthLive`… — chỉ thêm khi game đó có
backend của ta (Pha 3), và trỏ về origin cổng (quy tắc 1). Đã thêm `voltaConfig` (Volta V6, 15/12): chỉ hai khoá tương đối, `urlGetLivestream` và
`urlWebSocket`, trang nối sau tên miền mà `/volta/setting` của game host trả (`T768/VoConfigManager.ts`:106-120); [`../THIET-KE-VOLTA-DOI-B.md`](../THIET-KE-VOLTA-DOI-B.md) §7 V6.

**Danh mục khoá cấp một client đọc** [TỰ ĐỌC + script, 12/12]. Đây là danh sách để tra; mục trên mới là phần bắt buộc.
- `loadServerConfig` đọc 176 khoá. Script tìm `e.<khoá>` trong GCM:740-1309 (lần đọc đầu tiên của mỗi khoá):
  - 743: `splitCf`
  - 754: `versionInfo` `demoVersionInfo` `wccGames` `brandNameByEnvironment` `analyticConfig` `misc` `affIdByBundle` `cfTestCon`
    `publicLobbyConfig` `allowShowRemindOTP` `maxNumberInDisplayName` `maxLengthDisplayName` `bet_history_url` `top_user_url` `dua_top_tx`
    `ls_dua_top_tx` `jackpot_history_url` `reloadTime` `popup1111`
  - 764: `broadcast` · 769: `banks` `otp` `eAuthenticator` `gameStatusConfig` `user` · 786: `newBrand` `app_info` · 804: `checkDevice`
  - 808: `botTeleName` `isShowTaiAppLobby` `cfWeb` `server_vg` · 870: `botTelgramURL` `facebook_url` `pay` · 894: `kycConfig` `urlHuBauCua`
    `jackpot_url`
  - 900: `isUseLiveChatInhouse` `live_chat_url` `liveChatOriginalUrl` `hotlines` `hotlinesInNapRut` `viber` `facebook_info` `linkgiftcode`
    `comingsoon` · 914: `listBundleID`
  - 921: `favoriteGameConfig` `warningDomainInputConfig` `logDeviceURL` `getDeviceInfo` `listBundleIDSupportSB` `bannerInfo`
    `configHideSpamChat` `reCaptchaInfo` `isEnableRecaptcha` `urlSettingSportbook` `faqUrl` `urlKeno` `kenoSocket` `numbergame` `isAnDanh`
    `isActiveMomoAuto` `quest` `inbox` `isLoginNeedCheckError` `ishtml` `isNapRutNeedCheckError` `textThongBaoTheCao` `sendChagleDisplayName`
    `startTabTheCaoViettelVinaMoBi` `phiBaoQuay` `thuongBaoQuayMin` `thuongBaoQuayMax` `textBaoQuay` `isBaoQuay` `defauleTabPopupNap`
    `isAnNganHang` `isAnOnePay` `isAnTheCao` `isAnVidienTu` `minGoldToChat` `minGoldToChatText` `messenger_url` `support_telegram_url`
    `firebaseWebConfig` `gameremove`
  - 928: `gameremoveios` · 934: `isChatTxIdOk` · 937: `isChatTxMd5IdOk` · 940: `isMaintainTxNormal` · 943: `isMaintainTxMD5` ·
    946: `isNeedCheckMaintainTxLiveFromServer` · 949: `notifyTaiXiuUrl` · 952: `notifyTaiXiuMd5Url` · 955: `activePublicLobbyWeb` ·
    958: `activePublicLobbyApp` · 961: `activePhoneNumberData` · 964: `isCheckChangeIconRealOneMoreTimes` · 968: `listImageXDBanChung2`
  - 978: `banVipMinBet` `hanMucRutTienAoBangNH` `listCSKHLoDe` · 987: `listLiveStream` · 996: `remoteconfig` · 1030: `naprutData` ·
    1039: `downloadapp`
  - 1073: `isUpdateHostName` `isCodePayCodeToCode` `timeChangeBroadCast` `urlTXLive` `urlXDLive` `socketTechPlay` `urlTXLivestream`
    `urlXDLivestream` `isActiveSTheThaoNew` `broadCastKeno` · 1078: `broadCastKenoXuan` · 1083: `broadCastKenoHa` · 1088: `broadCastKenoThu` ·
    1093: `broadCastKenoDong` · 1098: `broadCastNumbergame` · 1103: `sbConfig` · 1112: `agid` `SportsbookConfig`
  - 1124: `listMaintenance` · 1131: `listMaintenancePortrait` · 1138: `textMaintenance` `downloadAppStoreTittle` `downloadAppStoreMess`
    `listUserTXLive`
  - 1145: `timeReloadPage` `pheXDLive` `timeForBettingTXLive` `timeForBettingXDLive` `timeNgungCuocTXLive` `timeNgungCuocXDLive` `urlQRCode`
    `isHideActiveSDT` `textMaintenanceLSH` `urlTime`
  - 1152: `configEvents` · 1155: `eventInfo` · 1158: `timeForBettingBC` · 1161: `timeForBettingXD` · 1164: `urlApiAuthLive` ·
    1168: `configLivestream` · 1223: `listRoomConfig` · 1235: `listIconNganHang` · 1238: `lodeConfig`
  - 1239: `broadCastConfig` `urlSocketXD` `isCardGameSaveReadyLocal` `roomConfig` · 1247: `useCmdGetListPlayerBC` ·
    1250: `useCmdGetListPlayerXD` · 1253: `lsGameIDAllowShowBtnNapPopupUserInfo` · 1256: `configLobby` · 1259: `popupFAQRemoteConfig` ·
    1262: `popupNotificationLobbyConfig` · 1265: `configDomainChinhHang` · 1268: `forceUpdateVersion` ·
    1280: `popupNotiDomainChinhHangConfig` · 1283: `rankingConfig`
  - 1284: `listLobbyBgMusic` `warningJoinRoomGameConfig` `resetAcceptInvitaionCardGameType` `isGiftCodeAllowClaimOnlyApp`
    `isShowMoneyEntryBetTaiXiuLive` `isNewXepBaiMauBinh` `fontSizeLSCDetail` · 1285: `firebaseConfig` · 1305: `c5Config` ·
    1308: `downloadAppUrl`
- Đọc qua `getConfig` / `getConfigByPath` (GCM:442-447), dưới `assets/scripts/` trừ chỗ ghi khác:
  `app_info` `T607/RMCAppInfoConfig.ts:3` · `autoSavePassWordConfig` `T607/RMCAutoSavePassword.ts:7` · `aviatorConfig` `T607/RMCAviatorConfig.ts:15` ·
  `baccaratLiveReplaceConfig` `T003/BaccaratLiveVariantConfig.ts:5` · `blockLoginWebConfig` `T607/RMCBlockLoginWebConfig.ts:7` ·
  `configLivestream` `T606/LivestreamConfigManager.ts:34` · `dagaLiveConfig` `T607/RMCDagaLiveConfig.ts:4` · `daoVangConfig` `T607/RMCDaoVangConfig.ts:7` ·
  `deleteLSCConfig` `T607/RMCDeleteLSCConfig.ts:13` · `fgIDConfig` `T606/FgIDConfigManager.ts:15` · `gameReplaceConfig.*` `T607/GameReplaceVariant.ts:8` ·
  `gameyourbetokConfig` `T607/RMCGameYourBetOK.ts:36` · `hacHongConfig` `assets/subgames/hachong/scripts/T607/RMCHacHongConfig.ts:7` ·
  `idolLive` `T618/IdolLiveConfigManager.ts:16` · `images_url` `T607/RMCPopupEventConfig.ts:19` · `jackpotConfig` `T588/JackpotConfigManager.ts:170` ·
  `loadingGameOverlayConfig` `T607/RMCLoadingGameOverlayConfig.ts:9` · `localizationConfig` `T607/RMCLocalizeConfig.ts:7` · `loyalty` `T626/LoyaltyConfigManager.ts:13` ·
  `naprutData.fakeNicePayProvider` `T636/FakeProviderController.ts:14` · `nativeMapping` `T607/RMCNativeMapping.ts:3` · `passCodeConfig` `T607/RMCPasscodeConfig2.ts:8` ·
  `pay` `T607/RMCPayment.ts:6` · `plinkoConfig` `T607/RMCPlinkoConfig.ts:9` · `popupEventConfig` `T607/RMCPopupEventConfig.ts:15` ·
  `themeConfig` `T607/RMCThemeConfig.ts:17` · `tradingApp` `T607/RMCTradingAppConfig.ts:72` · `voltaConfig` `T607/RMCVoltaConfig.ts:19` ·
  `warningPhishing` `T630/WarningPhishingConfigManager.ts:28`.
- Đọc thẳng `profilerData`: `remoteconfig` (`T095/TXController.ts:227-232`, `T105/TaiXiuMd5Controller.ts:242-266`).

### 1.6 appConfig JSON do cổng phát (client đã vá) — đã duyệt (lead cổng, 12/12)

Hai trình nạp cùng đọc `T583/appConfig.js`: LCA (mục 1.4) và `T287/loadModuleConfigAsync.ts` (`globalThis.loadModuleConfigAsync` của
`T215/slotlib.js`, `sharelib.js`, `cc-wrap-func.js`). Khi `globalThis.eno` đã có (`:23`), trình nạp thứ hai tải URL GitHub kể cả trên
`localhost` (`:26-34`) [TỰ ĐỌC].

**Client vá**:
- `REMOTE_CONFIG_URL_FULL` thành `""` (`T583/appConfig.js:19`). Bỏ nhánh FULL ở LCA:33-41, LCA:90-98, `T287/loadModuleConfigAsync.ts:26-34`
  và `:68-77`.
- `REMOTE_CONFIG_URL` thành `"/app-config.json"` (`T583/appConfig.js:20`): tệp JSON thường, cùng origin.
- Bỏ khỏi vỏ trang tệp `config-enc-v2.json` mã hoá của chủ cũ, kể cả trong `packages/giu-vo-goc/vo-goc.json`. Không giải mã nó.
- Giá trị đóng gói `API_URL`, `SOCKET_URL`, `IPMaster1/3/6/7` (`T583/appConfig.js:6-11`) là địa chỉ của chủ cũ, mã hoá XOR (LCA:12-27). Thay
  bằng `""` và đặt `IS_DECODE: false` (`:18`). `T583/appConfig-debug.js` (chỉ dùng khi localStorage `enviroment` chứa `test`) cũng thế.
  Không đọc giá trị gốc.
- Đường tải giữ như bản gốc: ngoài `localhost` GET `location.origin + "/app-config.json?t=…"`; trên `localhost` dùng giá trị đóng gói
  (LCA:64-89).

**Tệp `/app-config.json`**:
- Tệp tĩnh trong vỏ trang (`build-templates/web-mobile/app-config.json`), giữ tên nhờ `giu-vo-goc`, `Cache-Control: no-cache`.
  Không phải việc của REST 2.1: tệp không chứa gì riêng của cổng cho tới khi có game Ktek (Pha 3).
- Không chứa URL tuyệt đối nào (lead cổng 12/12).
- Nội dung: các khoá của `T583/appConfig.js`, với `API_URL: ""`, `SOCKET_URL: []`, `IS_DECODE: false`, không có khoá `IPMaster*`.
- Khoá mà mã đọc:
  - `LOGIN_IFRAME`: 130 chỗ trong 82 tệp (`assets/scripts/` và `assets/subgames/`), ví dụ `T187/BTDirector.js:599`;
  - `URL_TOKEN`, `USER_TOKEN`, `URL_REFRESH_TOKEN`, `USER_REFRESH_TOKEN`: `T241/connectNetworkV3.js:15-19, 40-45`;
  - `DEV_ENV`: `T241/connectNetworkV3.js:65`;
  - `SOCKET_URL`, `API_URL`: `T241/globalNetworkV3.js:20-23`;
  - `HOT_UPDATE_URL`: `T242/MonoUpdate.js:88`;
  - `IS_PRODUCTION`: `T230/gfRefreshButton.js:11`, LCA:143;
  - `LOBBY_SCENE_NAME`: `T230/gfRefreshButton.js:21`;
  - `LOGIN_SCENE_NAME`: `T249/gameCommonUtils.js:98`;
  - `URL_CODE`: `T215/slotlib.js:8565`;
  - `IS_SHOW_STATS`: LCA:144.
  - `IPMaster1`: Bắn Cá đọc qua khoá tính — `assets/subgames/ktek_fish_1999/scripts/T217/gfMainController.js:91`, tên khoá ở
    `T231/gfBaseConfig.js:25`. Tệp chưa có khoá này ⇒ Bắn Cá chưa vào được; khoá thêm khi nối dây Bắn Cá
    ([`../DOI-CHIEU-NHA-CUNG-CAP.md`](../DOI-CHIEU-NHA-CUNG-CAP.md) §3, §7.2). Ngoài ra `IPMaster*` chỉ có ở phép giải LCA:15.
- Client nhận JSON hợp lệ thì dùng (LCA:103). Thân không phải JSON thì gọi `XOCypher.decode_config`, hàm không tồn tại (mục 1.4) ⇒ luôn phát
  JSON hợp lệ.

## 2. Đăng nhập REST (PDN, giống hệt Hitclub)

### 2.1 Yêu cầu

- POST tới `user.login_url`, thân `JSON.stringify(O)` (PDN:481-482, 702-704) [AGENT].
- Header trên web: `Content-Type: application/json`; `X-FG-ID: <fg>` chỉ khi URL chứa một phần tử của `fgIDConfig.pathInternals`
  (FGM:22-31; mặc định mảng rỗng). Lớp attest chỉ chạy trên native [AGENT].
- reCAPTCHA Enterprise chạy trước khi gửi nếu là trình duyệt, không phải localhost, và `isEnableRecaptcha == 1` (PDN:372-387) [AGENT].

| Ô | Giá trị | Dòng | Nguồn |
|---|---|---|---|
| `username`, `password` | chuỗi | PDN:419-420 | [TỰ ĐỌC] |
| `app_id` | `app_info.app_id` | PDN:421 | [TỰ ĐỌC] |
| `os` | `cc.sys.os` (`"Windows"`, `"Android"`, `"iOS"`…) | PDN:422 | [TỰ ĐỌC] |
| `device` | `"Phone"` / `"Tablet"` / `"Computer"` / `"UnknowPlatform"` | PDN:423; LS:208-220 | [TỰ ĐỌC]; giá trị [AGENT] |
| `browser` | `cc.sys.browserType`; `"App"` trên native | PDN:410-411, 424 | [AGENT] |
| `fg` | dấu vân tay 32 ký tự hex: localStorage `fingerprint`, hoặc `fingerprint2.x64hash128(…)`, dự phòng `getFakeFingerPrint()` (GPM:1037-1074) | PDN:425 | [TỰ ĐỌC]; cách tính [AGENT] |
| `time`, `sign` | mục 2.2 | PDN:426-427 | [TỰ ĐỌC] |
| `version` | localStorage `currversion`; trên trình duyệt LS:188 đặt `"3.26.0"` | PDN:428 | [TỰ ĐỌC] |
| `bunleid` | `""` trên web | PDN:429-436 | [TỰ ĐỌC] |
| `csrf` | biến toàn cục `dkm`, chỉ trên trình duyệt; `index.html:117` khởi tạo `""`, wasm có thể gán [SUY] | PDN:437-441 | [TỰ ĐỌC] |
| `otp_code` (+ `otp_type` `"TELEGRAM"` / `"TOTP"`) | khi nhập OTP | PDN:442-444, 471-473 | [TỰ ĐỌC] / [AGENT] |
| `r_token` | token reCAPTCHA | PDN:445-447 | [TỰ ĐỌC] |
| `token`, `captcha` | khi khung captcha ảnh đang hiện | PDN:448-460 | [AGENT] |
| `os_version`, `model` | chỉ ngoài trình duyệt | PDN:461-464 | [AGENT] |
| `aff_id` | query `?a=` của trang | PDN:465-467 | [AGENT] |
| `str` | trả lời xác minh thiết bị mới (mã 270 / 264) | PDN:468-470 | [AGENT] |
| `d` | `getSignedInUser(username, password, fg)` của `wasm/main.wasm`; chỉ khi `cfWeb.isEnabled && isEnabledForLogin` | PDN:474-480 | [AGENT] |

### 2.2 `time` và `sign` [AGENT]

- `time` = `floor(convertUTCDateToLocalDate(now) / 1000)`: đổi về UTC rồi cộng 7 giờ (PDN:394-399). Chỉ bằng Unix-giây thật khi máy ở
  UTC+7; máy ở múi khác lệch `(timezoneOffset + 420)` phút.
- `sign` = md5 hex của `time + fingerprint + cc.sys.os + username + <muối ở GCM:1410-1411>` (`checkAbcXyz`, GCM:1409-1416). Tài liệu
  không chép muối.
- Mọi thành phần trừ muối đều có trong thân ⇒ server tính lại được. Kiểm độ tươi của `time` thì phải chịu độ lệch múi giờ nói trên [SUY].

### 2.3 Trả lời

- Client chỉ đọc thân khi HTTP 200–399 (PDN:491 [TỰ ĐỌC]). Với 4xx/5xx nó chỉ bật lại nút, không chữ nào (PDN:679-685) [AGENT].
  ⇒ **Lỗi nghiệp vụ trả HTTP 200** với JSON `{status, code, message, data}`.
- Thành công khi có `data` VÀ (`status == "OK"`, hoặc `code` 410/411 kèm `data[0]`) (PDN:494-496 [TỰ ĐỌC]). 410/411 ép popup đổi mật khẩu.
- `data` là MẢNG; client đọc `data[0]`.

| Ô trong `data[0]` | Dòng | Dùng | Nguồn |
|---|---|---|---|
| `session_id` | PDN:595 | header `X-TOKEN` của mọi REST sau đăng nhập; `?token=` khi xác thực phiên; localStorage `<env>session_id` | [TỰ ĐỌC] |
| `token2` | PDN:595 | `jwToken` — subprotocol `["jwt", token2]` của socket | [TỰ ĐỌC] |
| `username_tmp` + `changed_username == 0` (kèm `password_tmp`) | PDN:595-604 | ép popup đổi tên (và mật khẩu), dừng đăng nhập ⇒ **đừng gửi** | [TỰ ĐỌC] |
| `force_up` | PDN:606 | ép đổi mật khẩu | [AGENT] |
| `token` | PDN:607, 668 | `accessToken` của khung đăng nhập socket; localStorage `token`, `user_token` | [AGENT]; LS:611-624 [TỰ ĐỌC] |
| `deny_game_ids` | PDN:608, 624-628 | danh sách gid bị khoá | [AGENT] |
| `otps[] {type, enable}` | PDN:609-621 | `type` ∈ `"SMS"`, `"TELEGRAM"`, `"TOTP"` | [AGENT] |
| `p`, `allow_login`, `allow_login_other_device`, `allow_withdraw`, `allow_withdraw_safe` | PDN:624; GCM:512-528 | quyền | [AGENT] |
| `username`, `phone`, `is_newdevice`, `block_login_from_web`, `username2`, `fullname`, `level`, `avatar`, `fb_id`, `password_level` | PDN:624, 637-666 | hồ sơ | [AGENT] |

Mã lỗi (`message` là chữ hiện cho người chơi) [AGENT trừ 511]:

| `code` | Dòng | Client làm gì |
|---|---|---|
| 511 | PDN:497-501 [TỰ ĐỌC] | đọc `data[0].username_tmp` / `password_tmp`, hiện popup tên mới rồi đăng nhập lại — phải có `data` |
| 538, 504 | PDN:502-514 | Go88: popup "Vui lòng đăng nhập tài khoản này tại: " + `newBrand.lp`; Hitclub: toast `message` |
| 209; 400 kèm `auth: 1` | PDN:523-533 | hiện captcha ảnh |
| 270 / 264 | PDN:534-550 | hỏi "5 số cuối số điện thoại" / "3 ký tự cuối tên hiển thị", gửi lại kèm `str` |
| 203 | PDN:552-559 | xin captcha mới, toast |
| 271–274 | PDN:561-583 | `data` = các loại OTP; `"TELEGRAM"` ⇒ popup OTP, `"TOTP"` ⇒ ô 6 số; gửi lại kèm `otp_code` + `otp_type`. 272/274 không toast |
| 552 | PDN:584-588 | popup xác minh ngân hàng rồi đăng nhập lại |
| mã khác | PDN:515 | toast `message` |

Lỗi mạng ⇒ "Đăng nhập thất bại, xin hãy thử lại."; timeout ⇒ "Không thể kết nối đến máy chủ, xin hãy thử lại." (PDN:687-700) [AGENT].

### 2.4 Captcha ảnh (CAP:94-143) [AGENT]

- POST `user.auth_url`, thân `{fg_id}`, hoặc `{token: <session_id>, fg_id}` khi đã có phiên.
- Trước đăng nhập, POST không kèm `X-TOKEN` hay `Content-Type` (GHM:231-238) ⇒ JSON đi dưới dạng `text/plain` [SUY]: server phải đọc
  JSON bất kể Content-Type. (Khác `/id` của Sunwin, nơi `POST` không mang kiểu JSON bị từ chối — xem mục 6.)
- Trả `{auth: 1, c: {color, token, b64, message}}` ⇒ hiện captcha; `auth` khác 1 ⇒ không cần.
- Được gọi ngay khi nạp profile (GCM:786 [TỰ ĐỌC]), một nhánh khởi động chờ nó xong (LS:371-381) ⇒ phải trả lời nhanh.

### 2.5 Ngay sau đăng nhập REST (`loginWithToken`, LS:592-644 [TỰ ĐỌC])

1. POST `pay.urls.postSafeLoad` kèm `X-TOKEN`; client đọc `status == "OK"` và `data[0].extra_balance`. Lỗi cũng đi tiếp.
   - Profile thiếu `pay` ⇒ `paymentURLs` vẫn `null` ⇒ TypeError ⇒ **socket không bao giờ mở**.
   - Có `pay` mà thiếu `pay.urls` ⇒ TypeError trong `parsePaymentUrl` (PD:115).
2. Mở socket card (mục 3) bằng `token`.
3. Lưu localStorage `token`, `user_token`, `<env>session_id`.
4. POST `collect_url` một lần (nếu khoá có), rồi `fetchMaintenanceStatus` (mục 4.5).

### 2.6 Xác thực phiên (`urlLoginVerifySession`) [AGENT]

GET `<verify_token_url>?token=<session_id>&fg=<fg>`, không header.
- **Lúc mở trang**: `session_id` lấy từ query `sessionid` hoặc localStorage `<env>session_id` (LS:165-186), rồi `checkLoginWithSession_id`
  (LS:412-474). Cần `data[0].token` và `data[0].session_id`; đọc thêm các ô như mục 2.3. `data` rỗng hay lỗi ⇒ màn đăng nhập.
- **Mỗi lần socket card kết nối** (WCH:143-191, chính sách WCH:219-242): mặc định gọi song song với việc mở socket; gọi trước rồi mới mở
  nếu `isNeedVerifyTokenFirst`; bỏ qua nếu `isSkipVerifyWhenLogin` và không phải nối lại. `data` rỗng ⇒ đăng xuất với "Phiên đăng nhập hết
  hạn, vui lòng đăng nhập lại!". Có `data[0].session_id`, `token2`, `phone` ⇒ client ghi đè giá trị đang giữ.

### 2.7 Cổng phục vụ — bước 2.1 (plan làn Phương ngữ, lead cổng duyệt 13/12)

Dòng ghi **[H]** ở mục này là client Hitclub ĐÃ VÁ (`C:\Hitclubgo88\Client\hitclub`, HEAD `cde6348d4`), không phải Go88 gốc như phần còn lại; Go88 đã
vá (`C:\Hitclubgo88\Client\go88-m1`) cùng mã. PDK = `T619/PopupDangKy.ts`. Quyết định của chủ (captcha luôn hiện, đăng ký đóng trên production):
`../KE-HOACH-HITCLUB-GO88.md` mục 2.1.

**Ba token sau đăng nhập**:

| Ô | Client dùng | Server ánh xạ |
|---|---|---|
| `token` | `accessToken` của khung đăng nhập socket (mục 3) | signature của login (host xác thực như `signature` của Sunwin) |
| `token2` | subprotocol `["jwt", token2]` | handle của socket (`WsToken`) |
| `session_id` | `X-TOKEN` của REST sau đăng nhập; `?token=` của xác thực phiên; `?xtoken=` của bảo trì | refresh token của login, **không bao giờ xoay vòng trên dây đời B** |

- Vì sao không xoay vòng: client không có đường làm mới token, giữ `session_id` tới khi đăng xuất và gọi xác thực phiên mỗi lần socket card
  kết nối (mục 2.6). Xoay vòng thì các lời gọi song song (vd. `postSafeLoad` cùng lúc với xác thực phiên) cầm token cũ; quá 60 s ân hạn,
  phép phát hiện tái dùng thu hồi cả login (đăng xuất oan). Tuổi và thời gian nhàn rỗi của login vẫn do server quyết (30 ngày, 7 ngày).
- Xác thực phiên (`IIdentityService.VerifySessionAsync`):
  - đọc login bằng `session_id`, cùng phép đọc với `ResumeAsync` của Sunwin;
  - login đã kết thúc ⇒ thất bại; bị khoá ⇒ thất bại kèm câu chữ khoá;
  - dòng refresh token phải chưa dùng (`used_at IS NULL`). Refresh token đã xoay vòng (đường Sunwin) không còn là phiên đời B ⇒ thất bại,
    không thu hồi gì;
  - phát MỘT signature mới và cập nhật `last_used_at` trong MỘT giao dịch; không phát refresh token hay access token mới;
  - trả lại đúng `session_id` đã nhận, `token2` = handle không đổi.
- `X-TOKEN` (`IIdentityService.AuthenticateSessionAsync`) kiểm y như trên, không ghi gì.
- Signature không có hạn riêng, sống cùng login: xác thực socket chỉ hỏi login còn sống không. Mỗi lần xác thực phiên thêm một dòng
  signature; `IdentityHousekeeping` xoá chúng sau khi login kết thúc (quá thời gian giữ của nó). Nhờ vậy socket mini đang giữ signature cũ
  vẫn nối lại được.
- Thân của `auth_url` có thể mang `session_id` ở ô `token` hoặc `"x-token"` (CAP:99-108): server bỏ qua, không đọc, không log.

**Các đường** (đặt theo profile tạm của cửa; mục 1.5):

| Đường | Client gọi | Server làm | Trả |
|---|---|---|---|
| `POST /api/user/auth` (cả `?register=get-captcha`) | nạp profile, mở popup đăng nhập / đăng ký, bấm làm mới | cấp một captcha; không đọc thân | `{auth: 1, c: {color: 0, token, b64, message}}` — `message` là nhãn của ảnh (xem mục Captcha) |
| `POST /api/user/login` | [H] PDN | captcha trước, rồi đăng nhập | `data: [{session_id, token, token2, username, fullname}]` |
| `POST /api/user/register` | [H] PDK | công tắc đăng ký, captcha, rồi `SignUpAsync` | như đăng nhập |
| `GET /api/user/verify?token=&fg=` | mục 2.6 | `VerifySessionAsync` | sống: như đăng nhập; hết hay bị khoá: `{status: "FAIL", code: 401, message, data: []}`; không rõ: HTTP 503 (dưới đây) |
| `POST /api/user/logout` (`X-TOKEN`) | đăng xuất | `SignOutAsync` với `session_id` | `{status: "OK", code: 200, message: ""}` |
| `POST /api/pay/safe-load` (`X-TOKEN`) | mục 2.5 | ĐỌC số dư chính và số dư két trong sổ cái, không ghi gì | `{status: "OK", code: 200, message: "", data: [{main_balance, extra_balance}]}`; phiên hết: `{status: "FAIL", code: 401, message}` (mục 2.9) |

- Mọi trả lời là HTTP 200 kèm `{status, code, message, …}`, kể cả khi vượt giới hạn tần suất (KHÔNG 429): client chỉ đọc thân và bật lại
  nút khi HTTP 200–399 ([H] PDN:492-493, PDK:159). `code` trong thân: 200 thành công; 400 kèm `auth: 1` thiếu captcha; 203 captcha sai;
  1 lỗi nghiệp vụ (câu chữ trong `message`); 401 phiên hết; 403 `Origin` lạ; 429 vượt giới hạn.
- Ngoại lệ duy nhất: xác thực phiên mà server không trả lời được (DB lỗi, vượt giới hạn) ⇒ **HTTP 503**, thân `{status: "FAIL", code,
  message}`. Lý do: ở hai chỗ client đăng xuất nếu thân không có `data` hoặc `data` rỗng, nhưng KHÔNG làm gì nếu HTTP lỗi — khi socket card
  kết nối ([H] `T643/WSCardGameHandle.ts`:156-181) và mỗi lần trang lấy lại focus khi chưa có lệnh đăng xuất ([H] `T070/BaseScene.ts`:229-231
  gọi `verifyToken`, :108-142: `data` thiếu ⇒ `onTokenExpired`, HTTP lỗi ⇒ `onVerifyTokenError`, :145 rỗng). Trả HTTP 200 thì một lúc trục
  trặc sẽ đăng xuất oan. Lúc mở trang, hai trường hợp như nhau: về màn đăng nhập ([H] LS:476-483).
- Điều kiện của ngoại lệ trên: profile để `server_vg.card_game.isNeedVerifyTokenFirst = false` (mục 1.5) — socket mở song song, không chờ
  xác thực (WCH:219-241). Bật nó thì lỗi xác thực chặn việc mở socket và mã 503 phải xét lại.
- 🔴 Trả lời LỖI của `login` và `register` không bao giờ có khoá `data`: PDK coi mọi `data` là thành công (PDK:162-163) rồi đọc
  `data[0].token`.
- Không gửi trong trả lời đăng nhập: `username_tmp` / `changed_username` (ép đổi tên), `force_up`, `deny_game_ids`, `p`.
- **Có gửi từ gói 1b** (mục 2.10), chỉ khi người chơi ĐÃ kích hoạt Authenticator: `otps: [{"type":"TOTP","enable":true}]` và bốn công tắc
  `allow_login`, `allow_login_other_device`, `allow_withdraw`, `allow_withdraw_safe` — cùng `data[0]` của **đăng nhập và xác thực phiên**.
  Chưa kích hoạt thì bỏ hẳn năm khoá: client xóa cờ của chính nó trước khi đọc ([H] LS:429-444, PDN:610-623), nên im lặng đọc là "chưa có".
- `fullname` = tên hiển thị, `username` = tên đăng nhập.
- Không kiểm `sign` / `time` (mục 2.2): muối nằm trong mã client, ai cũng đọc được. `fg` / `fg_id`: server không cần, không lưu, không log.
- Chống CSRF (câu hỏi mở 9): mọi POST của `/api/*` bị từ chối khi `Origin` có mặt mà khác origin của cổng (so đúng từng ký tự với
  `Platform:PublicOrigin`) ⇒ `{status: "FAIL", code: 403, message}`, không chạy gì (không cấp captcha, không tiêu captcha, không đăng
  xuất). Đăng nhập đòi thêm Content-Type JSON (như `/id` của Sunwin); thân tối đa 16 KiB. Captcha và đăng ký đi không Content-Type
  (simple request, không preflight) ⇒ server đọc JSON bất kể Content-Type.
- Giới hạn theo địa chỉ: cấp captcha 30 lần/phút (client tự giãn 2 s mỗi lần); đăng nhập, xác thực phiên, đăng xuất, safe-load chung một
  nhóm; đăng ký thêm giới hạn đăng ký có sẵn. Giới hạn đoán mật khẩu theo tài khoản giữ nguyên (`SignInThrottle`): quá 10 lần không đúng
  mật khẩu trong 15 phút kể từ lần đầu thì mọi lần đăng nhập vào tài khoản đó bị từ chối tới hết khung 15 phút, kể cả khi đúng mật khẩu.
  Tài khoản không bị khoá.
- Không log: mật khẩu, đáp án captcha, token captcha, `session_id`, signature, `token2` / handle, `fg` / `fg_id`, `Sec-WebSocket-Protocol`.

**Captcha** (luôn hiện khi đăng nhập):
- Chủ duyệt Q7 + Q8 (13/12, lead cổng chuyển): *"đồng ý duyệt"*. Nghĩa là:
  - ảnh kiểu A2: chữ đặc lấy từ đường viền DejaVu Sans, như bảng mẫu đã gửi chủ;
  - 4 ký tự (loại thường), gõ chữ hoa hay chữ thường đều được;
  - bỏ các ký tự dễ nhầm `0 O o 1 l I i`;
  - bảng gập: loại một chữ cái là loại cả hai dạng ⇒ 23 chữ (a–z trừ i, l, o; mỗi chữ hiện ra dạng hoa hoặc thường) cộng các số 2–9,
    tức 31 ký hiệu (`CaptchaAlphabet.Symbols`).
- 🔴 **Hai loại ảnh** (chat 03 đợt 4, gói 3a, 27/12 — chủ báo site thật có loại "gõ các ký tự một màu"):

  | Loại | Vẽ | Phải gõ | Nhãn (`c.message`) |
  |---|---|---|---|
  | thường | 4 ký hiệu, mỗi ký hiệu một màu | cả 4 | `Nhập các ký tự bên dưới` |
  | màu | 6 ký hiệu đúng HAI màu | 2–3 ký hiệu của màu được gọi tên, theo đúng thứ tự trái→phải | `Hãy nhập các ký tự màu <đỏ\|xanh lá\|xanh dương\|tím>` |

  - **Nhãn là chữ của server**: client chỉ hiển thị (`T024/CaptchaManager.ts`:111-124 đọc `c.message`; `T024/Captcha.ts`:42-46
    `showMessage` đặt vào `lbMessage`). Ba popup đều nối `lbMessage` trong prefab: đăng nhập (`PopupDangNhapPublic.prefab` — popup mà
    `showPopupDangNhap` dựng, `T642/CommonPrefabsManager.ts`:1162-1164 [H] / :1093-1095 [G]; `PopupDangNhap.prefab` không được dựng ở đâu),
    đăng ký, đổi mật khẩu. `c.color` **không chỗ nào đọc** (chỉ gán ở CaptchaManager:116) ⇒ server vẫn gửi `0`.
  - **Cặp màu không bao giờ đọc nhầm nhau**: (đỏ, xanh lá), (đỏ, xanh dương), (tím, xanh lá). Không có cặp xanh lá–xanh dương hay
    đỏ–tím. Sóng và chấm nhiễu của loại màu vẽ bằng **xám**, không bao giờ bằng màu của ký hiệu.
  - **Tỉ lệ**: khoá `Identity:CaptchaColourShare` (0–100, phần trăm số ảnh ra loại màu). Chỉ `IdentityOptions` đọc khoá; mã của captcha
    nhận một con số qua DI (`CaptchaKinds`) — giá trị ngoài 0–100 hay không phải số ⇒ **host không khởi động**. Mặc định trong mã (không
    có khoá) = 0; `deploy/compose.portal.yml` đặt `"50"` cho api của cả hai cổng ("khoảng nửa nửa", chủ 18/12).
- Ảnh (`CaptchaPainter`): PNG RGBA 200×50 nền trong suốt. Mỗi ký tự một màu đậm, cỡ 40–56 px (loại màu 30–42 px, 6 ký hiệu chia đều
  khung), độ cao và độ nghiêng lệch nhau, dời vào trong khung nếu chạm mép; thêm 1–2 đường sóng mảnh và 170 chấm. Client ghép
  `"data:image/jpg;base64," + b64` (`T024/Captcha.ts`) và trình duyệt tự nhận PNG.
  - Bộ ghi PNG tự viết (`PngEncoder`: `ZLibStream` của .NET, CRC-32 tự viết); không `System.Drawing`, không gói NuGet.
  - Vẽ chỉ bằng phép tính IEEE (hàm sin tự viết, không `Math.Sin`) và nguồn ngẫu nhiên tiêm vào (`ICaptchaRandom`; production dùng
    `RandomNumberGenerator`) ⇒ cùng nguồn thì cùng điểm ảnh trên mọi máy. Bài golden băm điểm ảnh RGBA, không băm byte PNG (byte nén có
    thể khác giữa các runtime). Đã chạy cùng golden trên Windows và Linux x86_64.
  - Phông: đường viền của DejaVu Sans "Version 2.35", trích từ `DejaVuSans.ttf` (sha256
    `3fdf69cabf06049ea70a00b5919340e2ce1e6d02b0cc3c4b44fb6801bd1e0d22`, bản matplotlib 3.11.2 mang theo) bằng
    `tools/captcha/extract_glyphs.py` (fontTools 4.69.1; tệp phông khác sha256 bị từ chối). Mỗi đường cong thành 8 đoạn thẳng, điểm làm
    tròn về đơn vị phông; hình chữ không sửa. Dữ liệu ở `backend/src/Platform.Core/Identity/CaptchaGlyphs.g.cs`.
  - Giấy phép phông (Bitstream Vera, kèm ghi chú DejaVu và Arev) giữ NGUYÊN VĂN cạnh dữ liệu:
    `backend/src/Platform.Core/Identity/CaptchaGlyphs.LICENSE-DejaVu.txt`, đúng từng byte tệp `LICENSE_DEJAVU` của bản đó (sha256
    `d75938dec098f06f0ac3c00853065d94f020be1c3c62ef1dc2975ba15b4d9b0e`). Ta không phát tệp phông nào, và tên dữ liệu không chứa "Bitstream"
    hay "Vera".
- Kho `identity.captcha` (V575): khoá chính là SHA-256 của token (token `cp_` + 32 byte ngẫu nhiên); đáp án lưu dạng rõ đã gập chữ
  thường — với loại màu là 2–3 ký hiệu của màu được gọi tên, KHÔNG phải cả 6 ký hiệu vẽ ra. Khoảng 31⁴ ≈ 0,92 triệu đáp án: băm cũng dò
  lại được ngay, nên băm không che gì; dòng sống 4 phút và chỉ dùng một lần. Ràng buộc cột `ck_captcha_answer` và bộ sinh dùng chung MỘT
  bảng ký hiệu (bài test thử đủ 94 ký tự in được); ảnh chỉ vẽ dạng hoa hay thường của nó. **V822** nới ràng buộc từ đúng 4 ký hiệu thành
  2–4 (chỉ nới, không backfill, chạy được trên DB đang sống).
- Hạn 240 s (client tự báo hết hạn sau 180 s, CAP `timeCaptchaExpired`); một lần dùng bằng cập nhật có điều kiện (kiểm số dòng = 1); so
  bằng phép so thời gian hằng; sai đáp án thì captcha VẪN đã bị tiêu. `IdentityHousekeeping` xoá dòng 1 giờ sau khi hết hạn.
- Một đường cấp ảnh cho cả đăng nhập lẫn đăng ký: PDK:53 chỉ chạy `start()` một lần mỗi vòng đời node, và đóng popup đăng ký thì client
  chuyển loại về Login (PDK:282). `?register=get-captcha` được nhận và bỏ qua — không chọn được loại ảnh theo đường gọi, vì cả ba popup
  dùng chung một `CaptchaManager.data`; loại ảnh rút ngẫu nhiên từng lần cấp.
- e2e `captcha-colour` (`e2e/genb-captcha-colour.mjs`, chạy bằng `e2e/genb-local.mjs` với `Identity__CaptchaColourShare=100`): popup đăng
  nhập có nhãn gọi tên màu, nhãn đúng bằng `c.message`, nằm TRÊN ảnh 200×50; đáp án trong DB là 2–3 ký hiệu; sáu lần bấm làm mới đều ra
  loại màu và không cùng một màu; popup đăng ký hiện cùng kiểu nhãn; gõ sai bị từ chối ("Mã xác thực không đúng") và client nhận ảnh mới;
  gõ đúng các ký hiệu của màu được gọi thì vào sảnh. Xanh ở cả hai cổng 27/12.
- Không cửa sau: không cờ bỏ captcha, không đáp án cố định, không đường test trong mã production. Bài test đọc đáp án trong DB thử.

**Đăng nhập**, server xét theo thứ tự:
1. Thân không có `token` (token captcha) hay `captcha` ⇒ `code: 400, auth: 1, message: "Vui lòng nhập mã xác thực"`. Client toast rồi
   hiện ô captcha ([H] PDN:527-533). Ngoại lệ: lúc tự đăng nhập bằng mật khẩu đã lưu (`isAutoLogin` = `"true"`, đặt sau một lần đăng ký
   có lưu mật khẩu, PDK:200-202, hoặc đăng nhập có bật tự đăng nhập, PDN:633-637), PDN:516 bỏ qua khối đó nên client chỉ toast. e2e đòi
   người chơi kết thúc ở popup đăng nhập có ảnh captcha, không kẹt ở màn tải (`e2e/genb-flow.mjs` bước 8, chạy bằng `e2e/genb-local.mjs`).
   Phiên đã lưu mà hết (Hitclub đã vá, B6 đo thật):
   - xác thực phiên trả 401 ⇒ client xoá phiên đã lưu (`resettoken`), hết phiên thì không tự đăng nhập, đi `loadPublicLobby`, không có sảnh
     công khai ⇒ `showUiLogin`: tắt thanh tải, hiện các nút đăng nhập ([H] LS:476-482, 1069, 542-555);
   - người chơi bấm "Đăng nhập": captcha luôn bị đòi (`needAuth`) nên `onClickDangNhap` tắt `isAutoLogin` và hiện popup như thường, có
     ảnh ([H] LS:584);
   - lần đăng nhập ẩn bằng mật khẩu đã lưu chỉ xảy ra nếu bấm trước khi trả lời `auth` về; khi đó server trả 400 `auth: 1`. e2e bấm như
     người chơi chờ trang tải xong: chỉ khi `CaptchaManager.data.auth > 0` (giá trị đầu là -1), nên không đi nhánh này; mỗi lần bấm ghi
     `auth` lúc bấm (lead gốc, 17/12).
   Client chỉ lưu mật khẩu khi profile có `autoSavePassWordConfig.allowSave` và máy không phải trình duyệt máy tính
   (`T607/RMCAutoSavePassword.ts`); profile của ta không gửi khoá đó, nên bước 8 tự đặt sẵn localStorage như một bản build từng lưu mật khẩu.
2. Tiêu captcha thất bại (lạ, hết hạn, đã dùng) hoặc đáp án sai ⇒ `code: 203, message: "Mã xác thực không đúng"`. Client xin captcha mới,
   xoá ô, toast ([H] PDN:553-560).
3. Đăng nhập lỗi (sai mật khẩu, khoá, bảo trì…) ⇒ `code: 1` kèm câu chữ. Client toast và, vì ô captcha đang hiện, tự xin captcha mới
   ([H] PDN:516-521). Captcha đã tiêu ở bước 2 nên một ảnh không dò được nhiều mật khẩu.

Mở lại trang bằng `session_id` đã lưu: đi qua xác thực phiên, không qua captcha.

**Đăng ký** (chạy thật; production ĐÓNG):
- Công tắc `Identity:RegistrationOpen` (cùng công tắc với `/id` của Sunwin). Trong mã, không đặt nghĩa là mở; production đóng vì
  `deploy/compose.yml` ghi `"false"` và stack cổng thừa hưởng giá trị đó. Đóng ⇒ VẪN tiêu captcha trước: đúng đáp án thì trả câu chữ
  "đăng ký đã đóng", sai thì 203; không tạo dòng nào.
- Mở ⇒ `SignUpAsync`, cùng đường với `create-account`: người chơi, tài khoản sổ cái và khoản thưởng đăng ký trong một giao dịch.
- Luật client (PDK:82-131): tên không dấu, không ký tự đặc biệt, 6–15; mật khẩu ≥ 6 và nhập lại khớp; `fullname` = tên đăng nhập. Luật
  server giữ nguyên (tên 6–20 chữ thường/số; mật khẩu 6–30, có chữ và số).
- Tên hiển thị do server sinh (Q5(b), lead cổng 13/12; hoãn tới ngày mở đăng ký): `player` + 8 chữ số ngẫu nhiên, không lấy từ bộ sinh tên
  của bot và đám đông. Bị chiếm thì rút tên khác, tối đa 4 lần, rồi trả câu chữ "hệ thống bận" và không tạo dòng nào. Client nhận tên đó ở
  `fullname`. Không đọc `fullname` và `avatar` client gửi.
- `aff_id` (query `?a=` của trang) là mã giới thiệu, như `affId` của Sunwin; mã lạ thì đăng ký không có người giới thiệu.
- Cùng bộ giới hạn đăng ký theo địa chỉ với `/id` của Sunwin (`SignupLimiter`, 30 lần/giờ mỗi địa chỉ), cộng giới hạn chung 120 lần/phút.
- Lỗi ⇒ client toast `message` và tự xin captcha mới.

### 2.8 Hộp thông tin tài khoản — avatar và đổi mật khẩu (chat 03 đợt 4, 27/12)

Một lệnh duy nhất phục vụ cả hai: `user.update_info_url` = `POST /api/user/update-info`. Client trỏ bốn tên của nó vào đó cùng lúc
(`changePassURL`, `changeUserName`, `activatePhoneURL`, `updateUserIDURL` — [H] `T606/GameConfigManager.ts:775-779`), nên phần thân gửi
lên nói rõ việc nào: có `avatar` ⇒ đổi ảnh; có `password` ⇒ đổi mật khẩu. Phiên đi ở header `X-TOKEN`.

| Mã | Client làm gì | Server dùng khi nào |
|---|---|---|
| 200 | thành công; đọc `data[0]` **không chắn** | đổi xong |
| 400 | toast `message` (mã DUY NHẤT hai popup toast: IconAvarta:30, PCP:166, 194-196) | mọi từ chối: phiên hết, sai mật khẩu hiện tại, mật khẩu mới yếu/trùng, ảnh lạ, chưa nhập captcha (kèm `auth: 1`) |
| 203 | xin ảnh captcha mới, xoá ô, toast `message` | captcha sai / đã tiêu / hết hạn |

Mã nào khác 400/500/200/203 ⇒ popup đổi mật khẩu **không làm gì cả** (PCP:166-193), nên không bao giờ gửi. Phiên hết hạn ở lệnh này đi
bằng 400 chứ không phải 401 như các lệnh khác: 401 sẽ để người chơi nhìn một popup không trả lời gì.

**Đổi avatar** ([H] `T627/PopupUserAvarta.ts:16-23`, `T626/IconAvarta.ts:23-34`):
- Bảng ảnh của client có **60** khung, `"Avatar0"`..`"Avatar59"`; popup dựng đúng 60 ô và gửi lại **tên khung**.
- Thân: `{"avatar":"AvatarN"}`. Trả lời: `{status:"OK", code:200, message:"", data:[{avatar:"AvatarN"}]}`.
- Lưu thành id 1..60 ở `identity.player.avatar_id` (V820 nới `ck_player_avatar` từ 1..20 của V432 — 20 là bảng URL của Sunwin,
  `AvatarUrls`). Tên khung ↔ id: `AvatarNames` (`Platform.Core/Identity/AvatarNames.cs`), id = số khung + 1.
- Hiện ngay: popup tự vẽ lại theo `data[0].avatar`; trang tải lại thì đọc `avatar` của trả lời đăng nhập / kiểm phiên, và `a` của cmd 100.
  Người chưa chọn ⇒ cả hai mang ảnh suy từ id, đúng ảnh các bàn vẽ (lượt 44; trước đó không gửi khoá `avatar` và `a` = `""`, nên sảnh vẽ
  `"Avatar0"` còn bàn vẽ ảnh khác). Phải có ở trả lời đăng nhập: trang đặt sẵn `"Avatar0"` (LS:1034), `a` của cmd 100 chỉ được nhận khi
  trang chưa có ảnh nào (BS:319-328). localStorage `<uid>UserAvarta` không chỗ nào của client ghi.
- **Ghế bàn game đời B** (Bát Môn 6016, Tam Hoa 11016, Bầu Cua Bonus 23016, Bắn Cá 1001/1006; từ lượt 43 cả ô `a` của mọi bàn bài; từ
  lượt 44 cả Hắc Hồng 5000/5016/5020, Cò Quay Nga 8000/8016, Long Tu 15000/15016, Xóc Đĩa 2009 và Bầu Cua 2012 (202, 200, 915), Xì Dách
  2422 (dòng người chơi, `av` của chat), bảng thắng lớn trong ngày của Baccarat và Sicbo (`avt`)) cũng vẽ ảnh đã chọn: mọi bảng ghế dùng
  chung một bảng khung 60 ô, lấy id qua `AvatarNames.IdFor(playerId, avatarId)` — chọn rồi thì ảnh đó, chưa chọn thì ảnh suy từ id, trải cả
  60 khung (`|id % 60| + 1`; tới lượt 43 còn là `% 20`, gần nửa số bàn năm người có hai người trùng mặt). Giá trị đi theo **phiên socket**
  (`Session.AvatarId`, đọc lúc socket đăng nhập), nên đổi ảnh giữa chừng thì bàn nhận ảnh mới ở lần mở socket sau; popup, sảnh và các bảng
  đọc từ DB thì đổi ngay. Khách ảo vẫn lấy ảnh suy từ id của chúng.

**Đổi mật khẩu** ([H] `T615/PopupChangePassword.ts`):
- Captcha lấy ở `user.auth_changepw_url2` — chính là `auth_url`: một loại ảnh phục vụ cả đăng nhập, đăng ký và đổi mật khẩu (PCP:115 gửi
  phiên trong `"x-token"`, phần thân server không đọc).
- Thân: `{fullname, password, old_password, token, captcha}`. `fullname` là tên hiển thị sẵn có, **không đọc**. Captcha bị tiêu TRƯỚC khi
  thử mật khẩu, như ở đăng nhập.
- Trả lời thành công: `{status:"OK", code:200, message:"", data:[{password_level:2}]}`. `password_level` = 1 là giá trị duy nhất khiến
  popup không cho đóng (PCP:216-220), nên luôn gửi 2 — luật mật khẩu của server (6–30, có chữ và số) đã mạnh hơn luật client (≥ 6).
- Câu chữ từ chối: "Mật khẩu hiện tại không đúng." · "Mật khẩu mới phải khác mật khẩu hiện tại." · câu của `IdentityRules.CheckPassword`
  cho mật khẩu mới yếu · "Tài khoản của bạn đã bị khoá…" (V541) · "Bạn đã nhập sai quá nhiều lần…" (cùng bộ đếm với đăng nhập:
  `SignInThrottle`, để một phiên bị lấy cắp không thành máy dò mật khẩu).
- **Trang vừa đổi vẫn sống; mọi login KHÁC của người đó bị thu hồi** với `revoke_reason = 10` (`LoginEnd.PasswordChanged`, V820).
  Lý do giữ lại: đổi xong popup toạt "Cập nhật mật khẩu thành công!", tự lưu mật khẩu mới, đóng lại và cho chơi tiếp (PCP:181-193) —
  không có bước đăng nhập lại, đá trang đó là khác hành vi gốc (lead cổng chốt 27/12).
  ⚠ Trên thực tế danh sách thu hồi luôn RỖNG: `uq_login_one_live` (V005) chỉ cho MỘT login sống mỗi người, mà login đó chính là
  trang đang gọi. Câu lệnh và mã 10 là lưới đỡ cho ngày luật một-login-một-người đổi.
- Một giao dịch dưới khoá dòng người chơi (`FOR NO KEY UPDATE`, như `CreateLoginAsync`): mật khẩu hiện tại được đối chiếu với **đúng** mã
  băm mà mật khẩu mới ghi đè; băm chậm (~66 ms) tính ngoài khoá. Băm đổi giữa chừng (admin đặt lại, hoặc một lần đăng nhập khác làm mới
  băm) ⇒ đọc và thử lại một lần, rồi mới trả "hệ thống bận" — y như `SignInAsync`.

**Chưa phục vụ ở lệnh này** (trả 400 "Chức năng này chưa được hỗ trợ."): đổi tên hiển thị (`{fullname}` một mình), kích hoạt số điện
thoại. Xoá lịch sử giao dịch (`deleteLSCConfig`) là việc của chat 06.

### 2.9 Két sắt — nạp vào két, rút khỏi két (chat 03 đợt 4, 27/12)

Hai đường mới, cùng `pay.urls` với `postSafeLoad` ([H] `T606/GameConfigManager.ts:894-897`), phiên đi ở header `X-TOKEN`:
`POST /api/pay/safe-transfer` và `POST /api/pay/verify-device-withdraw`. Popup: [H] `T609/PopUpKetSat.ts` (PKS).

**Chuyển** (PKS:208-255):
- Thân client gửi: `{amount, type, otp_code, isverifydevicewithdraw, os, device, fg, browser}`. Server **chỉ đọc** `amount` (số JSON
  nguyên, client đã làm tròn ở PKS:56, 73) và `type` (`"DEPOSIT"` nạp vào két, `"WITHDRAW"` rút ra). `fg` không lưu, không log (mục 2.7).
- Thành công: `{status:"OK", code:200, message:"", data:[{main_balance, extra_balance}]}` — hai số dư SAU khi chuyển, popup hiện thẳng.
- Từ chối: `{status:"FAIL", code, message}` **và KHÔNG có `data`** — client coi `status == "OK"` **và** `data[0]` có mặt là xong
  (PKS:226-230), nên một `data` kèm lời từ chối sẽ thành "đã chuyển". Mã: 1 lỗi nghiệp vụ, 401 phiên hết, 403 Origin lạ, 429 quá nhanh.
- Câu chữ (dùng lại của cổng Sunwin, `SafeMessages`): "Vui lòng nhập số tiền hợp lệ." (thiếu/0/âm/lẻ/chuỗi/quá 2^53−1) · "Vượt quá số
  tiền bạn có." · "Vượt quá số tiền bạn có trong két." · `type` lạ ⇒ "Chức năng này chưa được hỗ trợ."
- Tiền: **một giao dịch sổ cái hai bút toán** qua `PlayerSafe` — cùng lớp, cùng loại tham chiếu (`LedgerReferenceKind.SafeTransfer`) và
  cùng hai tài khoản (`AccountKind.PlayerMain` ↔ `AccountKind.PlayerSafe`) mà cổng Sunwin dùng (`docs/HOP-DONG-TAI-KHOAN-SANH.md` mục 1).
  Không đọc số dư rồi mới quyết: ràng buộc không âm của sổ cái phân xử mọi cuộc đua, nên hai lần bấm rút cùng lúc chỉ một lần đi qua.
- Kết quả **không rõ** (sổ cái có thể đã ghi) không bao giờ là "thất bại" (CLAUDE.md §3 luật 10): trả câu riêng mời người chơi xem lại số
  dư, không tự bù trừ bằng khoá mới.
- Giới hạn: 30 lượt chuyển một người một phút (`PaygateEndpoints.MoveLimiter`, dùng chung với cổng Sunwin) ⇒ 429 "Thao tác quá nhanh…".

**Kiểm thiết bị trước khi rút** (PKS:102-133): popup chỉ gọi khi người chơi ĐÃ có số điện thoại. Thân `{fg}`. Trả
`{status:"OK", code:1, message:""}` = thiết bị quen, rút thẳng không cần OTP; `code:0` = phải nhập OTP. Phiên hết ⇒ 401 kèm câu chữ
(popup toast `message`, PKS:123-125). Chừng nào sandbox chưa gửi được OTP (gói 3) thì luôn là 1.

**Chưa đọc**: `otp_code` — popup chỉ điền khi `OTPInfo.allow_withdraw_safe` bật. Từ gói 1b người chơi bật được công tắc đó (mục 2.10);
két sắt vẫn **chưa** đòi mã, việc đó đi cùng chốt chặn đăng nhập ở gói 1b-2.

### 2.10 Tab bảo mật — Authenticator OTP (chat 03 đợt 4, gói 1b, 27/12)

Bốn đường, phiên ở header `X-TOKEN`. Tab: [H] `T627/LayerUserSecurityEAuthen.ts` (LUSE) + `T628/UserSecurityOTPActive.ts` (USOA);
[G] `T626/LayerUserSecurityEAuthen.ts` + `T627/UserSecurityOTPActive.ts` — **cùng số dòng**.

| Khoá profile | Đường | Phương thức | Thân client gửi | Server đọc |
|---|---|---|---|---|
| `eAuthenticator.info` | `/api/user/totp` | GET | — | — |
| `eAuthenticator.register` | `/api/user/totp/register` | POST | `{type, otp_code, fg_id}` | `type` (phải là `"TOTP"`), `otp_code` |
| `eAuthenticator.unbind` | `/api/user/totp/unbind` | POST | `{otp_code}` | `otp_code` |
| `otp.setting` | `/api/user/otp/setting` | POST | `{login_action, otp_type, otp_code, withdraw_actions, fg_id, browser}` | `login_action`, `otp_code`, `withdraw_actions` |

**Mã QR** (LUSE:141-160): trả `{status:"OK", code:200, message:"", data:["data:image/png;base64,…"]}` — MỘT chuỗi, client đưa thẳng cho
`new Image()` (`i.src = data[0].replace("\n","")`); CSP của cổng có `img-src 'self' data:` nên trình duyệt vẽ được. Client đọc `data[0]`
**không chắn** khi `code == 200` ⇒ trả lời 200 luôn phải có `data`. Mỗi lần mở tab là một bí mật MỚI đè lên bí mật đang chờ; đã kích hoạt
rồi thì **không** vẽ đè (phải hủy trước) ⇒ `{code:400, message:"Bạn đã kích hoạt Authenticator OTP."}`.

**Kích hoạt** (LUSE:92-128): mã 200 ⇒ client đặt `OTPInfo = data[0]`, lật tab sang trạng thái đã bật, gọi lại xác thực phiên. `message`
**luôn** được toast (LUSE:117) ⇒ mọi trả lời, kể cả thành công, phải có câu chữ. Kích hoạt xong **mọi công tắc đều tắt**; tab hiện ra để
người chơi tự bật.

**Hủy** (LUSE:60-79): mã 200 ⇒ lật về trạng thái chưa bật và xin mã QR mới. `data` rỗng: không công tắc nào còn đứng.

**Ba nút radio + hai công tắc** (USOA:141-171 `generateData`): `login_action` ∈ `"ALLOW_LOGIN"` (mọi lần đăng nhập) ·
`"ALLOW_LOGIN_OTHER_DEVICE"` (thiết bị lạ) · `"DISABLE_LOGIN_OTP"` (không hỏi lúc đăng nhập); `withdraw_actions` =
`[{type:99,is_enable},{type:101,is_enable}]` — 99 rút ví, 101 rút két. Client xét `status == "OK"` rồi đọc `data[0]` (USOA:84-89) ⇒
thành công trả `{status:"OK", code:200, message:"Đã lưu thiết lập bảo mật.", data:[{allow_login, allow_login_other_device,
allow_withdraw, allow_withdraw_safe}]}`. Một `login_action` lạ ⇒ 400 "Chức năng này chưa được hỗ trợ.", không ghi gì.

**Lưu** (V821 `identity.player_totp`, một hàng một người):
- Bí mật **niêm phong AES-256-GCM** dưới `IDENTITY_TOTP_KEY` (`TotpSecretProtector`, cùng lớp với authenticator của trang admin) — khoá ở
  môi trường tiến trình, **không bao giờ** trong database: ai đọc được bảng này cũng không suy ra mã của ai.
- `confirmed_at` phân biệt bí mật đang chờ với authenticator đã kích hoạt; `login_action` 0/1/2 là ba nút radio.
- 🔴 **Mỗi mã tiêu đúng một lần**: bước (step, RFC 6238 §5.2) mà mã khớp được ghi bằng **chính câu lệnh làm việc đó**, với điều kiện
  `last_step IS NULL OR last_step < $step` (CLAUDE.md §3 luật 18) ⇒ mã bị nhìn trộm chết ngay khi người chơi dùng nó, và hai lời gọi mang
  một mã thì đúng một lời gọi đi qua. Cửa sổ lệch đồng hồ ±1 bước, như trang admin.
- Thuật toán đúng mặc định của mọi app xác thực: HMAC-SHA1, 6 số, 30 giây (`Totp`, dùng chung với trang admin).

🔴 **`IDENTITY_TOTP_KEY` là khoá TUỲ CHỌN** (khác `ADMIN_TOTP_KEY`): thiếu khoá thì cổng khởi động bình thường, mọi thứ khác chạy như cũ,
và bốn đường trên trả `{code:400, message:"Tính năng Authenticator chưa được mở."}` — không bí mật nào được tạo, nên không ai bị kẹt với
một QR mà không mã nào xác nhận được. Khoá có mặt nhưng sai định dạng (không phải 64 chữ hex) thì cổng **dừng** lúc khởi động: gõ nhầm
không được phép âm thầm tắt một tính năng bảo mật.

Đăng nhập hỏi mã: mục 2.11 (gói 1b-2).

### 2.11 Đăng nhập hỏi mã Authenticator — mã 271 (chat 03 đợt 4, gói 1b-2, 27/12)

Client: [H] + [G] `T619/PopupDangNhap.ts` (PDN) — **cùng số dòng cả hai cổng**.

**Client làm gì** (PDN:562-583): bốn mã `271 · 272 · 273 · 274` đều là "còn thiếu một bước", `272` và `274` **không** toast (`message`
của hai mã đó không bao giờ được thấy); `o.data` đọc có chắn (`void 0 != o.data`), nên trả lời **không cần** `data`; rẽ nhánh theo ô
`type` **ở cấp trên cùng**: `"TOTP"` (`OTP.E_AUTHENTICATOR`, [H] `T642/GetOTPButton.ts:13`, [G] `T641/…:14`) mở ô nhập 6 số
(`processLoginWithEAuthenticator`, PDN:721-730), mặc định rơi về Telegram. Gửi lại là **cả lời đăng nhập**: cùng tên, cùng mật khẩu,
thêm `otp_code` (PDN `requestLogin2`:442-444) và `otp_type` (:471-473), **cùng `token` và `captcha` cũ** (:448-459) — không chỗ nào gọi
`requestNewCaptcha()` trên đường này.

**Cổng trả lời**: `{status:"FAIL", code:271, message:…, type:"TOTP"}` — `271` vì ba mã kia là của Telegram/đường khác, và vì nó là mã
duy nhất trong bốn mã **có toast** ⇒ "Vui lòng nhập mã Authenticator OTP." (lần đầu) và "Mã OTP không đúng." (mã sai) đến được mắt người
chơi. Mã đúng ⇒ trả lời đăng nhập bình thường của mục 2.3.

**Hỏi lúc nào**: ngay sau khi mật khẩu đã đúng, **trước khi** một phiên nào được mở (`PostgresIdentityService.SignInAsync`, cửa
`LoginOtpGate`). Mật khẩu sai vẫn là mã 1 như cũ: mã 271 không bao giờ nói hộ rằng mật khẩu đúng hay sai cho một tài khoản chưa qua cửa
mật khẩu. Vì cửa đứng trước `CreateLoginAsync`, một lần đăng nhập còn nợ mã **không** đẩy phiên đang đăng nhập ở máy khác ra
(`uq_login_one_live`, V005) — người chơi không mất phiên vì một lời đăng nhập dở dang.

🔴 **Captcha** (đo trên client thật, e2e `totp-flow` bắt được — khác với điều tôi đoán lúc đầu): mã **271 KHÔNG nằm trong danh sách
miễn** ở PDN:516-523, nên ngay khi nhận 271 client **vứt ảnh captcha đi, xin ảnh mới (`requestNewCaptcha`) và XOÁ câu trả lời người chơi
đã gõ**. Vậy mọi lần gửi lại đều mang **một ảnh chưa ai trả lời** ⇒ không cửa captcha nào cho qua được. Cổng mở một *challenge* trong bộ
nhớ (`LoginOtpChallenges`) khi trả 271 và **khoá theo TÊN TÀI KHOẢN, không theo ảnh** — ảnh của lần gửi lại là ảnh khác, chẳng còn gì
của lần đầu để nhận ra ngoài cái tên. Lời gọi **mang `otp_code`** mà tài khoản đó đang nợ mã thì **không bị đòi ảnh**; mật khẩu vẫn kiểm
lại như mọi lần đăng nhập. Challenge **đóng** khi đăng nhập mở được **và cả khi bị từ chối vì bất cứ lý do nào khác** (mật khẩu sai,
khoá, bảo trì) ⇒ **một ảnh vẫn chỉ đáng một lần đoán mật khẩu**, đúng như trước: muốn mở được challenge thì phải gõ đúng mật khẩu trước
đã, và một mật khẩu sai trên đường gửi lại là đóng ngay. Challenge sống đúng bằng tuổi ảnh (`CaptchaPolicy.Lifetime`, 4 phút); cổng khởi
động lại thì người chơi quay về một ảnh mới — popup tự xử. Mang mã mà **không** có challenge nào đứng (hết hạn, đã đóng) ⇒ `400` +
`auth: 1` như mọi lời gọi thiếu captcha, và popup bật lại ô captcha (PDN:528-531).

Đánh đổi đã cân nhắc: vì challenge khoá theo tên, một người biết tên tài khoản có thể **đóng** challenge của người khác bằng một lời gọi
mang mã + mật khẩu sai trong 4 phút đó — người chơi phải trả lời lại một ảnh captcha, không hơn. Chiều ngược lại (không đóng khi mật khẩu
sai) thì challenge thành giấy phép đoán mật khẩu không cần captcha: chọn phía chặt (CLAUDE.md §3 luật 16).

⚠️ **Vết của client** (chưa vá, không chặn): vì ô captcha vẫn bật mà câu trả lời đã bị xoá, mỗi lần bấm OK ở ô 6 số client tự toast
"Mã xác thực không được để trống!" (`requestLogin2`:452-456) rồi vẫn gửi đi bình thường. Muốn sạch thì phải vá client (thêm 271 vào danh
sách miễn ở PDN:516 mà **vẫn** giữ toast `message` — hai việc đang nằm chung một điều kiện) — việc của làn client, không đổi phía cổng.

🔴 **Trần mã sai**: 6 số với cửa sổ ±1 bước là không gian nhỏ khi mật khẩu đã biết ⇒ đếm **theo người chơi**, 10 mã sai trong 15 phút
(`LoginOtpChallenges.WrongCodesAllowed`), đếm **trước** khi đọc mã (sai hay đúng đều là một lần bắn). Hết trần ⇒ mã 1 với câu chữ của
`SignInThrottle`, hình dạng giống hệt trần mật khẩu sai.

🔴 **Mã tiêu đúng một lần** cũng ở đường này (`SpendLoginCodeAsync`): bước khớp được ghi bằng chính câu lệnh cho qua, điều kiện
`last_step IS NULL OR last_step < $step` ⇒ bắt được mã rồi thì không dùng lại được.

`ALLOW_LOGIN_OTHER_DEVICE` xử như **"hỏi mọi lần"** (fail-closed): dây này không lưu dấu vân thiết bị nào (mục 2.7), nên "thiết bị đã
thấy" là điều server không biết được; một công tắc bảo mật không giữ được lời hứa thì giữ theo lối chặt. `DISABLE_LOGIN_OTP` (và tài
khoản chưa kích hoạt) đi thẳng như cũ — hai công tắc rút vẫn do mã canh.

**Thiếu `IDENTITY_TOTP_KEY`**: `ReadAsync` đọc được công tắc mà không cần khoá, nhưng không ai kích hoạt được khi khoá vắng (mục 2.10)
⇒ không tài khoản nào ở trạng thái "hỏi mã mà không xác nhận được mã".

**Đi thật đầu–cuối**: `e2e/genb-totp-flow.mjs` (pha `totp-flow` của `e2e/genb-local.mjs`) chạy cả mục 2.10 và 2.11 qua chính client của
cổng — mã QR vẽ được dưới CSP của cửa, kích hoạt, lưu thiết lập, đăng xuất, 271, mã sai, mã đúng, và đếm đúng **một** ảnh captcha được
trả lời cho cả lần đăng nhập. PASS ở **cả hai cổng** (27/12).

🔴 **Chạy `totp-flow` MỘT MÌNH, không chung lượt với `phone-flow`** (lead gặp 27/12): `phone-flow` mở hộp tài khoản, tab bảo mật của nó
xin mã QR, mà `GET /api/user/totp` **ghi một bí mật chờ** (`SimmsJsonRest.Totp.cs:70-88`) ⇒ chốt kiểm "no row of the player's
authenticator yet" của `totp-flow` đỏ oan. Hai pha dùng chung một người chơi và một database, nên tách thành hai lượt chạy.

### 2.12 Kích hoạt số điện thoại — bot Telegram, dự phòng Hộp thư (chat 03 đợt 4, gói 3b + gói 4, 27/12)

Client: [H] `T613/PopupActivePhone.ts` (PAP) + [H] `T627/PopupUserInfo.ts` (PUI); [G] `T613/PopupActivePhone.ts` (**cùng số dòng**) +
[G] `T626/PopupUserInfo.ts` (**cùng số dòng**). Hai đường mới, phiên ở header `X-TOKEN`, nằm cùng `pay.urls` với két sắt (mục 2.9):

| Khoá profile | Đường | Thân client gửi | Server đọc |
|---|---|---|---|
| `pay.urls.postSendOtp` | `POST /api/pay/phone/send-otp` | `{phone, app_id, fg_id}` (PAP:211-215) | `phone` |
| `pay.urls.postVerifyOtp` | `POST /api/pay/phone/verify-otp` | `{phone, code, app_id, fg_id}` (PAP:238-243) | `phone`, `code` |

Khoá rỗng thì client gửi tới chuỗi rỗng ([H] `T637/PaymentDefine.ts:165,168`; [G] `T636/PaymentDefine.ts:165,168`) ⇒ phải có trong profile.

🔴 **Hình dạng trả lời khác mọi đường khác của đời B**: popup chỉ đọc `{success, msg}` — `success` boolean, `msg` câu chữ. Nó **không**
đọc `status`/`code`/`data`. Thành công, popup tự viết câu của nó ("Cập nhật số điện thoại thành công!", PAP:248) và **không** hiện `msg`;
mọi lần từ chối thì `msg` là thứ duy nhất người chơi thấy (PAP:219-231, 249-260). Nên cả lúc host bận (`ReplyAsync(busyReply:)`) cũng trả
đúng hình dạng đó, không phải `{status, code, message}` — nếu không popup toast ra `undefined`.

🔴 **Ô thứ ba, chỉ của `send-otp`: `url`** (gói 4). Bot đang mở ⇒ trả lời mang thêm `url` =
`https://t.me/<tên bot>?start=<mã 32 ký tự>`; popup hiện thêm nút **"MỞ TELEGRAM"** bên cạnh "XÁC NHẬN" và chỉ mở liên kết khi người chơi
bấm (vá P2 của chat 04: PAP:227 gọi `showTelegramButton`, thân hàm PAP:241-258, `onBtnTelegram` PAP:260-264 — **cùng số dòng ở cả hai
cổng**). Bot đóng ⇒ **không** gửi ô `url` (`JsonIgnore` khi null) và popup không dựng nút nào. Ô `url` chỉ có trong bản phát hành kể từ
gói Z của chat 04; bản `*-2612` đang chạy chưa có nút, nên bot mở thì người chơi phải tự mở bot — vẫn nhận được mã.

**`activePhoneNumberData` — client thay NGUYÊN khối** ([H] `T606/GameConfigManager.ts:973-974`, [G] `:958-959`, đè lên mặc định có sẵn
[H] `:257` / [G] `:271`) ⇒ khoá nào không gửi là khoá popup đọc ra `undefined`. Profile gửi đúng năm khoá:

```json
"activePhoneNumberData": { "needShowPopupActiveWithSwitchboard": false, "isActiveWithOTP": true, "isActiveSms": false,
                           "textKichHoat": "Kích hoạt SĐT", "textKichHoatPopup": "Mã xác thực sẽ gửi vào Hộp thư của bạn" }
```

`textKichHoatPopup` **đổi theo bot** (gói 4): bot mở thì dòng này là "Mã xác thực sẽ gửi qua bot Telegram", bot đóng thì như trên
(`PhoneActivationMessages.PopupHintByBot` / `PopupHintByInbox`). Nó đi cùng hồ sơ đã dựng sẵn trong bộ nhớ (`SimmsJsonProfiles`), nên mỗi
lần mở trang không tốn thêm một lượt đọc DB; cổng đọc không được trạng thái bot thì coi như **đóng** (câu Hộp thư).

- `needShowPopupActiveWithSwitchboard` **false** ⇒ popup mở thẳng tab 1 (nhập số), không mở tab 3 tổng đài (PAP:111-129). Tab tổng đài
  nhắn SMS tới đầu số của nhà vận hành cũ — sandbox không có.
- `textKichHoat` là chữ trên nút ở hộp tài khoản (PUI:147-149, đọc **không chắn**: thiếu khoá là nút trống);
  `textKichHoatPopup` là dòng nhắc trong popup.
- Không gửi `moneyToShowOTP`, `phone1/2`, `reward1/2`, `nativeSupportFillSMS`: những khoá ấy chỉ dùng cho tab tổng đài và khuyến mãi
  của nhà vận hành cũ.

**Luồng**: hộp tài khoản chỉ hiện nút "Kích hoạt SĐT" khi `GamePlayManager.phoneNumber` rỗng (PUI:130-137); có số rồi thì hiện số đã che
và **không** còn nút. Che: giữ 5 ký tự đầu, phần còn lại thành `*` (PUI:122-129) ⇒ `09012*****`. Số đi về client ở ô `phone` của
`data[0]`, **cả** lúc đăng nhập (PDN:628) **lẫn** lúc xác thực phiên ([H] `T606/GamePlayManager.ts:484-495`; [G] `T606/GamePlayManager.ts:538-549`) — nên tải lại trang vẫn
thấy số. Mọi chỗ đọc `data[0].phone` đều có chắn, nên tài khoản chưa kích hoạt thì bỏ ô này.

**Hai đường lấy mã, cùng một ô nhập.** Công tắc là `TelegramBotGate` (trang quản trị *Hệ thống › Bot Telegram*; thiết kế:
`../../THIET-KE-XAC-MINH-SDT.md`): bot bật,
token hợp lệ, worker đã kiểm, và host mở được token bằng `TELEGRAM_BOT_KEY` — bản sao của cổng tươi trong 10 giây.

- **Bot mở** (gói 4): `send-otp` gọi `PhoneStore.RequestLinkAsync` (dây Telegram, V490/V491) ⇒ trả `{success, msg, url}`. Người chơi bấm
  **MỞ TELEGRAM**, bấm *Chia sẻ số điện thoại* trong bot; bot nhắn lại **6 chữ số**; người chơi gõ vào chính ô mã của tab 2 và bấm
  **XÁC NHẬN** ⇒ `verify-otp` gọi `PhoneStore.LinkAsync`. Bot **không bao giờ** nói số đó đang thuộc tài khoản nào (quyết định cũ của chủ
  dự án): chỉ chủ số nhận được tin.
- **Bot đóng — sandbox không có SMS**: `send-otp` ghi 6 chữ số vào `identity.player_phone` **và** gửi một thư vào Hộp thư của chính người
  chơi (`lobby.mail`, tiêu đề "Mã kích hoạt số điện thoại", `sent_by = phone-activation`) — **một giao dịch DB** với dòng mã, nên không
  bao giờ có mã mà không có thư. Trang quản trị cũng đọc được mã đang chờ (mục dưới).
- **Mã rút trước khi bot mở vẫn dùng được**: bot mở mà `LinkAsync` trả `NoRequest` (không có yêu cầu nào bên dây Telegram) thì đường Hộp
  thư được thử tiếp. `NoRequest` không tính một lần nhập sai, nên không ai bị trừ hai lần.

**Số hợp lệ**: di động Việt Nam, chuẩn hoá bằng `PhoneNumbers.Normalize` (dùng lại của Sunwin) rồi ép bằng ràng buộc DB
`^84[35789][0-9]{8}$`. Client tự chặn chuỗi ≤ 9 ký tự trước khi gọi (PAP:290-293).

**Giới hạn** (`PhoneActivationPolicy`, đếm trong DB nên khởi động lại không cấp thêm): mã sống **5 phút** · chết ở lần nhập sai **thứ 5**
· **5 mã** một tài khoản mỗi **1 giờ** · hai lần bấm cách nhau dưới **30 giây** thì giữ mã cũ. Câu chữ: `PhoneActivationMessages`.

**Lưu — MỘT nhà cho số: `identity.phone_link`** (V824, gói 4). Cả hai đường đều ghi bảng ấy, nên "một số thuộc **một** tài khoản" là
`uq_phone_link_phone` + khoá chính `player_id`, do **chính câu INSERT** phân xử, không bao giờ do đọc trước rồi ghi. Đăng nhập, xác thực
phiên, trang quản trị và lệnh gỡ của admin đều đọc đúng hàng đó.

- Kích hoạt qua Hộp thư thì `telegram_user_id` / `telegram_chat_id` **null** (hai cột cùng null hoặc cùng có — `ck_phone_link_telegram`);
  sự kiện kind 1 cũng không mang người dùng Telegram nào.
- Admin gỡ một số không có `chat_id` ⇒ sự kiện ghi `notice = 2` ("không gửi được") ngay lúc viết, vì bot không có chỗ để báo
  (`identity.admin_unlink_phone` được REPLACE ở V824).
- `identity.player_phone` (V823) từ nay **chỉ giữ mã đang chờ** của đường Hộp thư. Hai cột `phone`, `activated_at` và chỉ mục
  `ux_player_phone_number` còn **nằm lại** cho một lượt deploy cuộn (api đời trước còn đọc `phone` ở mỗi lần đăng nhập); mã mới không đọc
  cũng không ghi chúng, và phiếu 26 của đợt sẽ xoá.

**Mã đang chờ của đường Hộp thư** (V823 `identity.player_phone`, một hàng một người, khoá chính `player_id`):
- 🔴 **Mã lưu dạng trần, có chủ ý**: phiếu đòi mã hiện trong Hộp thư và trong trang quản trị, nên niêm phong nó chẳng giấu được ai. Bù
  lại: mã chết sau 5 phút, chết ở lần sai thứ 5, chết ngay khi dùng; so bằng `CryptographicOperations.FixedTimeEquals`; không bao giờ
  vào log. (Khác hẳn bí mật TOTP ở mục 2.10 — cái đó niêm phong.)
- Cuộc đua hai tài khoản trên một số do **chỉ mục** `uq_phone_link_phone` phân xử (bắt `23505` ⇒ "Số điện thoại này đã được dùng cho tài
  khoản khác."), không do đọc trước rồi ghi — kể cả khi hai đường khác nhau cùng về đích.
- Kích hoạt là **một giao dịch**: chèn hàng `phone_link`, ghi sự kiện kind 1, rồi xoá mã bằng **cập nhật có điều kiện**
  `WHERE player_id = $1 AND code = $2` và đếm số dòng (CLAUDE.md §3 luật 18); `23505` ⇒ rollback, trả "số đã có chủ".
- Mã vẫn so bằng `CryptographicOperations.FixedTimeEquals`, vẫn không bao giờ vào log.

**Trang quản trị**: hồ sơ người chơi (`identity.admin_player_profile`) trả số ở khối `phone` `{phone, telegramUserId, linkedAt}` —
`telegramUserId` **null** khi số kích hoạt qua Hộp thư — và khối `phoneGenB` chỉ còn `{code, codePhone, codeUntil}` (mã đang chờ; V824 bỏ
hai khoá cũ, vì số đã có một nhà). Số bị che với người không phải superadmin; **mã đang chờ chỉ superadmin thấy**
(`PlayerDetailAdmin.ShapeProfile`). Ngăn *SĐT* của hộp người chơi nói thẳng "kích hoạt qua Hộp thư" thay cho Telegram ID, và lệnh gỡ hộ
không hứa báo Telegram khi không có chỗ để báo.

**Đi thật đầu–cuối**: `e2e/genb-phone-flow.mjs` (pha `phone-flow` của `e2e/genb-local.mjs`) chạy cả luồng qua chính client của cổng —
nút ở hộp tài khoản, popup mở tab 1, số sai bị từ chối, số đúng ⇒ thư vào Hộp thư mang đúng mã, mã sai bị từ chối, mã đúng kích hoạt,
số hiện ra đã che, và còn nguyên sau khi tải lại trang. PASS 28/28 ở **cả hai cổng** (27/12, bản phát hành `hitclub-2612` / `go88-2612`).
Gói 4 đổi các chốt đọc DB của pha ấy sang `identity.phone_link` (số, `telegram_user_id IS NULL`, sự kiện kind 1) và giữ nguyên phần client:
bot đóng là đường mặc định của sandbox. Chốt "không có lỗi chưa bắt trên trang" nay **miễn trừ đúng hai lỗi client đã biết** của **đúng
bản build** đang chạy (`e2e/genb-phone-defects.mjs`: LY1 ở tab tích luỹ, và HT1 — hai trả lời của hộp tài khoản rơi sau khi popup SĐT huỷ
nó); bản build được nhận bằng **cả commit lẫn bảng sha256** của các tệp site phục vụ, nên một bản mới là đỏ cho tới khi có người soát và
ghi tên vào đó. Bài thuần `node --test e2e/genb-phone-defects.test.mjs` giữ cho chữ ký không bị nới.

## 3. Socket card

**Kết nối** [AGENT trừ chỗ ghi]:
- URL `server_vg.card_game.uri`. WebSocket văn bản, mọi khung là JSON (`JSON.parse(e.data)`, WHB:419 [TỰ ĐỌC]); không MessagePack.
- `isSubProtocol` bật và `token2` không rỗng ⇒ `new WebSocket(url, ["jwt", token2])` (WSC:29-38) ⇒ server phải trả
  `Sec-WebSocket-Protocol: jwt` [SUY, theo chuẩn trình duyệt]. Android native dùng `?token=` thay subprotocol.

**Khung đăng nhập** (LS:615-620 [TỰ ĐỌC]):
```
[1, "Simms", "", "", {"agentId": "1", "accessToken": "<token>", "reconnect": false}]
```
`reconnect` thành `true` sau lần đăng nhập thành công đầu tiên và sau mỗi lần socket đóng (WHB:174, 183, 352, 440) ⇒ server nhận cả hai.

**Trả lời đăng nhập** (WHB:423-449 [TỰ ĐỌC]) — client xét theo thứ tự:

| Khung server gửi | Client làm gì |
|---|---|
| độ dài ≤ 1 | thất bại |
| `[1, *, 105, …]` | token hết hạn ⇒ `BaseScene.onTokenExpired` |
| `[1, *, 104, *, *, "<msg>"]` | popup bảo trì (`msg`, mặc định "Máy chủ đang trong chế độ bảo trì. Mời bạn quay lại sau."), đóng socket, không nối lại |
| `[1, true, …]` | thành công; client không đọc ô nào khác |
| `[1, false, <code>, …]` | thất bại (dưới) |

Thất bại [AGENT]: client lưu `t[5]` vào localStorage `message`; popup hiện PHẦN TỬ CUỐI nếu là chuỗi không rỗng, nếu không là "Đăng nhập thất
bại" (WCH:271-313); xoá phiên, ngừng nối lại. Dạng nên dùng: `[1, false, <code>, null, null, "<msg>"]` — chuỗi vừa ở `[5]` vừa là phần tử
cuối [SUY]. Mã `4003` chỉ có nghĩa với lớp attest của native (WHB:442) [TỰ ĐỌC].

**Ping / pong** (WHB:481-499 [TỰ ĐỌC]; nhịp [AGENT]):
- Mỗi 5 s client gửi CHUỖI `["7","Simms","1",<n>]`, `<n>` tăng dần — loại và zone là chuỗi, không phải số.
- Pong: `[6, <bất kỳ>, <n>]`; client đọc `t[2]` nhưng không so sánh.
- 10 s không pong và không khung nào khác ⇒ client tự đóng socket (WCH:51, 88-101). Mọi khung loại 1–6 đặt lại đồng hồ này.

**Nối lại** [AGENT]: đóng bất thường ⇒ nối lại ngay, rồi cách 5 s, mỗi lần +2 s, tối đa 15 s (WHB:345-370); popup "Bị mất kết nối tới máy
chủ \nĐang kết nối lại".

**Đăng xuất / bị đá** (loại 2):
- Server gửi `[2, <bất kỳ>, <code>]` ⇒ client xoá phiên, POST `logout_url`, popup theo `code` (MGN:537-560 [TỰ ĐỌC]): 1 popup trống ·
  2 "Bạn bị mời ra khỏi hệ thống!" · 4 "Tài khoản đã đăng nhập ở thiết bị khác" · mã khác "Tài khoản đã bị đăng xuất". Bấm OK ⇒ về
  `currDomain` (trình duyệt).
- Client tự gửi `[2, "Simms"]` (CGR:55-58) [AGENT].

**Khung đẩy loại 5**: `[5, {"cmd": <số>, …}]`, payload ở chỉ số 1 (WHB:463-465) [AGENT]. Socket card xử lý [AGENT]:

| `cmd` | Ô client đọc | Xử lý |
|---|---|---|
| 1 ERROR_MESSAGE | `mgs` | popup ở sảnh |
| 7 SERVER_MESSAGE | `t`, `message`, `mms` | theo `t` (GD:260-290; WCH:416-592): 2 bảo trì (OK ⇒ gửi `[2,"Simms"]`, xoá token) · 12 bảo trì socket · 3 có thư mới (gọi lại `inbox.count`) · 4 / 11 kích hoạt SĐT · mã khác popup "THÔNG BÁO" + `message` |
| 10 BROADCAST_MESSAGE | `mgs`, `params[]` | chữ chạy thắng lớn |
| 20 FORCE_UPDATE_NEW_VERSION | `params[]` khớp theo `bid` | ép cập nhật (VC:15-28, 280-307) |
| 100 USER_INFO | mục 4.2 | |
| 104 MESSAGES_AND_NEWS | `bcm` (`na`, `ur` đọc rồi bỏ) | danh sách chữ chạy |
| 300, 305, 307/313, 308, 311, 315 | | bàn, mời, chơi nhanh, đặt phòng |
| 310 / 317 REFRESH_MONEY | `As.{vip, gold, chip, safe}` | số dư (BS:287-299; 317 cả ở MGN:873-884); BaseScene của Hitclub không đọc `chip`, MGN của nó có |

## 4. Sảnh sau đăng nhập

### 4.1 Trình tự

1. Nhận `[1, true]` ⇒ `loginSuccess` (WCH:252-270 [TỰ ĐỌC]): mở socket mini với `[1, "MiniGame", "", "", {agentId: "1", accessToken: token,
   reconnect: false}]`; gửi `[6, "Simms", "channelPlugin", {"cmd": 20, "bid": "<brandCode+env>"}]` (WCH:77-80) [AGENT].
2. **Màn tải chỉ chuyển sang sảnh khi nhận USER_INFO `[5, {cmd: 100, …}]` không có `lr`** (LS:651-706 [TỰ ĐỌC]). Không chỗ nào client
   xin cmd 100 (grep `USER_INFO` / `cmd: 100` chỉ thấy chỗ nhận, BS:258 [TỰ ĐỌC]) ⇒ **server tự đẩy USER_INFO sau `[1, true]`**.
3. Sảnh `start` (LVC:813-930) [AGENT]: REST VIP; `[6, "MiniGame", "lobbyPlugin", {"cmd": 10001}]`; REST top Tài Xỉu, chuông thư,
   nhiệm vụ. Chưa đăng nhập thì sảnh polling REST thay vào.
4. Trên mobile, mỗi lần lấy lại focus: `[6, "Simms", "channelPlugin", {"cmd": 310}]` (CGR:146-154) [AGENT]. Sảnh không xin số dư cách khác.

### 4.2 USER_INFO (cmd 100; BS:305-346 [TỰ ĐỌC])

| Ô | Dùng |
|---|---|
| `As.gold`, `As.chip`, `As.vip` | số dư (Hitclub bỏ `chip`) |
| `id` | `customerID` |
| `uid` | `userID`; cũng là khoá localStorage `<uid>UserAvarta` |
| `u` | `uid` |
| `a` | avatar (rỗng ⇒ localStorage `<uid>UserAvarta`, hoặc `"Avatar0"`) |
| `pvr` | cờ đã xác minh |
| `bcm` (mảng chuỗi) | chữ chạy |
| `lr` `{rid, pwd, gid}` | có ⇒ vào lại phòng thay vì vào sảnh |
| `gC.sXD` | `true` ⇒ Bầu Cua / Xóc Đĩa đi socket XD (mục 5) — **để `false` hoặc không gửi** |

Cả đối tượng được giữ ở `loginDict`. Sau đó LS GET `logDeviceURL?fg=<fg>` kèm `X-TOKEN` (LS:646-650 [TỰ ĐỌC]).

**Cổng gửi** (bước 2.2, làm ở B4; lead cổng trả lời Q1–Q3 ngày 13/12, `../KE-HOACH-HITCLUB-GO88.md` mục 2.2; mã:
`SimmsJsonSocketDialect`):
- Sau `[1, true]` của zone `Simms`, cùng một lần: `[5, {cmd: 100, As: {vip: 0, gold, chip: 0, safe}, id, uid, u, a, pvr, bcm}]`,
  `[5, {cmd: 104, ur: 0, bcm, na: 0}]`, rồi `[5, {cmd: 317, As}]` cùng số dư với cmd 100 (từ C2, xem dòng 317 dưới đây). Không `lr` (cổng chưa có bàn), không `gC`, không thông báo người chơi (chúng đi cùng bàn bài —
  host đời B chưa có bàn). `bcm` luôn là mảng, kể cả rỗng: chữ chạy chọn dòng theo `.length` (BC:94-96). Socket mini: chỉ `[1, true]`.
  - `vip`, `chip` = 0: cả hai client chỉ ghi, không chỗ nào đọc; cấp VIP ở sảnh lấy từ mục 4.3.
  - `id` = id người chơi (số); `uid` = `u` = id dạng chữ, như Sunwin (khung chat, bàn của Pha 3 phải dùng đúng giá trị này); `pvr` = có số
    điện thoại đã xác minh; `a` = tên khung avatar của người chơi (`AvatarNames`, mục 2.8): đã chọn, không thì suy từ id.
  - `gold` / `safe` = số dư sổ cái đọc lúc đăng nhập.
- 104 đẩy lại mỗi khi chữ chạy đổi, và thêm một lần sau đăng nhập nếu có thư chưa đọc hay tin mới; `ur` / `na` mang đúng số như Sunwin
  (client đọc rồi bỏ, mục 4.6).
- 317 REFRESH_MONEY_SYN `[5, {cmd: 317, As}]`: đẩy khi sổ cái đổi số dư, mang số đọc sau khi ghi.
- Thêm MỘT 317 ngay sau 104 khi đăng nhập socket card, mang đúng `As` của cmd 100 (cùng một lần đọc, gửi cùng chuỗi trả lời đăng nhập).
  Đây là **lựa chọn của ta**, không lấy từ bản bắt gói (C2, lead cổng duyệt 14/12):
  - client chỉ lưu khung 317 để phát lại (`refreshMoneyData`, WCH:364); cmd 100 và 310 không được lưu;
  - `refreshMoneyData` về null mỗi lần vào màn tải (`T592/LoadingScene.ts:260`), và `refreshMoneyUI()` không làm gì khi nó null
    (GPM:1001-1006);
  - slot mini gọi `refreshMoneyUI()` khi máy dừng, kể cả khi dừng vì lượt bị từ chối. Không có 317 nào từ lúc đăng nhập thì `gold` cục bộ,
    đã tự trừ cược lúc bấm, hụt một mức cược tới lần số dư đổi kế (`HOP-DONG-MINI-SLOT.md` §6, "Tự lành sau lượt bị từ chối");
  - khung này không đi qua thành viên sảnh của host, nên luật "chỉ hiện số dư mới hơn" giữ nguyên; số dư mới hơn tới giữa lúc đăng nhập
    vẫn đi sau, theo đường đẩy thường. Socket mini không có 317; host Sunwin không bao giờ gửi 317.
- 310: trả lời yêu cầu `[6, "Simms", "channelPlugin", {cmd: 310}]` bằng `[5, {cmd: 310, As}]`, số dư đọc mới trong lệnh (không bao giờ cũ
  hơn số đã hiện). Đây là yêu cầu zone duy nhất host đời B phục vụ: 300 / 307 / 308 / 313 / 315 bị bỏ qua tới Pha 3 (khung trả lời của
  chúng là của Sunwin).
- Từ chối đăng nhập socket: mã 105 cho login hết tuổi hoặc nhàn rỗi quá hạn, ở cả hai socket (client gọi `onTokenExpired`, đặt cho mọi
  socket ở BS:89-91; cờ `isCallExpireCallback` cho nó chạy một lần); mọi lý do khác mã 0 kèm câu chữ (mục 3).
- Login hết tuổi hoặc nhàn rỗi quá hạn KHI socket đang mở (vòng quét của gamehost tìm ra; B6, lead cổng duyệt S1 ngày 14/12): MỌI socket
  của login đó — card lẫn mini — nhận `[1, false, 105, null, null, "<câu chữ>"]`, khung trả lời đăng nhập của token hết hạn, rồi server đóng
  socket (1008 `kicked`) sau khi đã xả hàng gửi. Không gửi cú đá `[2, true, 0]` như các lý do khác.
  - Cả hai socket đọc khung này ở `WSHandlerBase.onWsReciveMessage` (WHB:428-429, cả hai cổng). Socket nào đọc trước thì
    `BaseScene.onTokenExpired` chạy, một lần (Go88 BS:145-147, Hitclub BS:146-148).
  - Người chơi thấy CÙNG chữ với cú đá: `onTokenExpired` gọi `onWSCardLogOut([2, true, "Phiên đăng nhập hết hạn, vui lòng đăng nhập
    lại!"])` (Go88 BS:156, Hitclub BS:157). `showPopupYouAreLogout` nhận `t[2]` là chuỗi, không phải 2 hay 4, nên hiện "Tài khoản đã bị
    đăng xuất" (Go88 MGN:537-541, Hitclub MGN:532-536).
  - Câu "Phiên đăng nhập hết hạn…" chỉ nằm ở `GamePlayManager.MessageLogOut[2]` (Go88 MGN:498-500, Hitclub MGN:493-495). Nó cũng được ghi vào localStorage
    `message`, nhưng chỉ trên trình duyệt di động khi `ishtml` là `"true"`, và không chỗ nào của client đọc lại khoá đó.
  - Khác cú đá ở phía client: `onTokenExpired` xoá `<env>session_id` trong localStorage, tắt nối lại và tự đóng cả ba socket.
  - Gửi cho cả hai socket để trang rời sảnh cùng một đường, bất kể socket nào đọc trước.
    Trang không chắc đọc được mọi 105: `onTokenExpired` đóng cả ba socket ở 105 đầu, nên 105 còn đang bay tới socket khác bị bỏ. e2e
    (`genb-flow.mjs`, pha `closed`, bước 7) chỉ đòi một 105 của lượt quét, rồi chính trang đóng mọi socket trong 1 s.
  - Bấm OK ⇒ `currDomain` (trang hiện tại, bỏ query; Go88 GCM:546) ⇒ popup đăng nhập có ảnh captcha.
  - Dây Sunwin không đổi: `ISocketDialect.ClosesWhenKicked` của Sunwin là false. Có bài ghim khung và việc socket còn mở với Expired và Idle,
    ở cả hai mã hoá.
- Bảo trì (`LoginEnd.Maintenance`) cũng mã 0, KHÔNG dùng mã 104 của client (lead cổng chốt 13/12). Dòng client ở [H] (`C:\Hitclubgo88\Client\hitclub`):
  - `LoginEnd.Maintenance` là login bị THU HỒI trong đợt bảo trì toàn site (V561): xong bảo trì người chơi phải đăng nhập lại.
  - Mã 104 chỉ phát sự kiện `ON_LOGIN_FAIL` rồi `closeSocket(false)` (`T643/WSHandlerBase.ts`:431-437). Chỉ cảnh tải nghe sự kiện đó
    (`T592/LoadingScene.ts`:263; popup ở :1073-1079). Lệnh `off` ở :313 truyền một hàm `bind` mới nên không gỡ được thật, nhưng nó vẫn chỉ
    gọi vào cảnh tải, không phải xử lý của sảnh.
  - Hệ quả: socket nối lại ở sảnh (lỡ cú đá lúc mạng rớt) mà nhận 104 sẽ đóng im lặng — sảnh đứng hình, không popup, không nối lại.
  - Mã 0 vào `loginFailed` của socket card (`T643/WSCardGameHandle.ts`:271-300): popup kèm câu chữ của server, xoá `session_id`, bấm OK
    về màn đăng nhập — đúng với một login đã bị thu hồi. Socket mini thử lại (WMH:89-93) tới khi trang rời sảnh, như mọi lý do mã 0
    khác từ bước 1.3.

### 4.3 VIP

GET `<origin của verify_token_url>/loyalty/ext/v1/profile` kèm `X-TOKEN` (LYS:47-80) ⇒ `{code: 200, data: {current_level, reward:
{total_reward_level_up, total_reward_turn}}}`. `current_level` chứa `"SVIP"` hay một con số; ≤ 0 hoặc rỗng ⇒ không VIP.

Cổng phục vụ từ 26/12 (`SimmsJsonRest.Loyalty.cs`), chưa có chương trình VIP: mọi người chơi `current_level: ""`, `next_level: ""`, hai khoản
thưởng 0; phiên lạ ⇒ `{status: "FAIL", code: 401, message}`. Tab VIP vẫn ẩn (profile không có khoá `loyalty`). Phải có tuyến này vì lớp VIP
bật sẵn trong prefab của popup Thông tin cá nhân: mỗi lần mở popup, `LayerLoyalty.onEnable` gọi nó và hiện "Có lỗi xảy ra. Vui lòng thử lại
sau" khi trả lời không phải `code 200` kèm `data` (Go88 `T626/LayerLoyalty.ts`, Hitclub `T627`, :100-106).
Nhận thưởng (`POST /loyalty/ext/v1/reward/claim`) chưa có; bản web không gọi (vá D-3).

### 4.4 Hũ [AGENT]

- REST một lần `jackpot_url`: `data[0].vg_jackpots` (cùng dạng `Js` dưới); hũ slot cần `status == "OK"` và `data[0][<khoá hũ>]`
  (LVC:1155-1173), khoá lấy từ `T588/JackpotConfigManager.ts` hoặc profile `jackpotConfig`.
- Socket mini đẩy `[5, {cmd: 10000, Js: [...]}]` hoặc `JsKt` (`HOP-DONG-TAI-XIU.md` mục 10).

### 4.5 Danh sách game và bảo trì [AGENT]

Danh sách game nằm sẵn trong client; server chỉ bật/tắt:
- `fetchMaintenanceStatus`: POST `urlAPIMaintenance?xtoken=<session_id>` ⇒ `{success, rows: [{code, status, msg, hide}]}` (GCM:485-505).
- `getStatusForId` (GCM:670-676) xét lần lượt `lsCommingSoon`, `deny_game_ids`, `lsBaoTri`, rồi `rows`.

### 4.6 Chữ chạy, chuông thư, top, nhiệm vụ [AGENT]

- Chữ chạy: `bcm` (USER_INFO, cmd 104), cmd 10 `{mgs, params}`, mặc định profile `broadcast`.
- Chuông thư: POST `inbox.count` kèm `X-TOKEN` ⇒ `data[0].inbox_user + data[0].inbox_system` (GPM:892-904); SERVER_MESSAGE `t=3` khiến
  client gọi lại. **cmd 104 `ur` / `na` không điều khiển chuông** — khác Sunwin.
- Top Tài Xỉu: GET `top_user_url?type=turnover&from=0&size=20&gid=vgmn_100` ⇒ `data[] {agency_id, user_id, fullname, game_winlost}`.
- Nhiệm vụ: POST `quest.count` ⇒ `data[0].normal | daily.{total_finished, total_start, data[]}`. Cổng phục vụ từ phiếu C (C3a): mục 4.8.

### 4.7 Hộp thư — cổng phục vụ (phiếu C, C1; lead cổng duyệt 18/12)

Hai client chạy cùng một mã (`T621/PopupMail.ts`, `T621/ItemMail.ts`; đã diff). Mã server: `SimmsJsonRest.Inbox.cs`; kho thư dùng
lại `LobbyMailbox` (`lobby.mail`) — nơi mọi nguồn thư của cổng ghi vào (thư tự động hũ / thắng lớn / chào mừng, tiền, giftcode, admin đăng,
lệnh worker `lobby-mail`). Không phục vụ `LobbyApiModule` (dây Sunwin).

| Lời gọi | Client gửi | Server trả |
|---|---|---|
| `inbox.list` → `POST /api/inbox/user` | `{"from":0,"size":1000}` (PopupMail.ts:65-69), không đọc | `data[]` = 50 thư mới nhất chưa xoá (`LobbyMailbox.InboxSize`), id giảm dần: `{id, type: "USER", title, description: title, content, status: "READ"\|"UNREAD", created_time: "dd/MM/yyyy HH:mm:ss"}` giờ Asia/Ho_Chi_Minh (BusinessCalendar) |
| `inbox.system` → `POST /api/inbox/system` | như trên (:79) | luôn `data: []` |
| `inbox.read` → `POST /api/inbox/read` | `{"id": n}` (:126-130) | `{status: "OK", code: 200, message: ""}`; đọc lại vẫn OK |
| `inbox.delete` → `POST /api/inbox/delete` | `{"id": n}` (:146-149) | như read |
| `inbox.count` → `POST /api/inbox/count` | thân rỗng `""` (Go88 GPM:892-903, Hitclub :813-822) | `data: [{inbox_user: <số chưa đọc>, inbox_system: 0}]` |

- Mọi lời gọi cần phiên ở `X-TOKEN`; phiên lạ ⇒ `{status: "FAIL", code: 401, message}` không có `data`. `Origin` lạ ⇒ 403.
- read / delete id lạ, id của người khác, hoặc thân không có id ⇒ `{status: "FAIL", code: 404, message: "Thư không tồn tại"}`, không dòng nào đổi.
- Vì sao mọi thư ở `list` (lead, Q2 A): PopupMail.ts:74 đọc `status` của mục `list` KHÔNG kiểm ⇒ luôn có; :80 chỉ hiện danh sách khi `system`
  có `data` ⇒ `system` luôn trả mảng; hai danh sách gộp lại sắp theo `id` (:104-106), read/delete không nói danh sách nào ⇒ một danh sách thì
  id không bao giờ trùng. `type` chỉ quyết định bộ đếm (ItemMail.ts:35-39).
- `description` = tiêu đề: dòng đầu của thư đang mở, qua `processLink` (gọi `.replace` ⇒ phải là chuỗi). `content` được client dựng
  `[link=url]…[/link]`, `[link]url[/link]`, `<gc>mã</gc>` (:225-250).
- Chuông: khi số thư chưa đọc của sảnh TĂNG (thư mới ghi vào `lobby.mail` báo lúc commit, `PlayerInboxChanged`), socket bài đời B gửi cmd 104
  rồi `[5,{"cmd":7,"t":3}]` (SERVER_MESSAGE MAIL_NOTIFICATION, `T063/GameDefine.ts`:262-264) ⇒ client gọi lại `inbox.count` (Go88
  T642/WSCardGameHandle.ts:433-435, Hitclub T643:432-434). Số giảm (đọc / xoá) không gửi `t=3`: client tự trừ bộ đếm (PopupMail.ts:117).
  Đăng nhập lại bắt đầu từ 0 ⇒ sảnh có thư chưa đọc nhận một `t=3` sau lần đọc chuông đầu tiên (vô hại: đếm lại). Dây Sunwin không có khung
  này (`MailArrived()` = null). Socket mini không xử lý cmd 7 (WSMiniGamesHandle.ts:142-159) — chỉ sảnh bài nhận.
- Kiểm sau deploy: `curl -s -X POST https://<cổng>/api/inbox/count` (không `X-TOKEN`) ⇒ `{"status":"FAIL","code":401,…}`.

### 4.8 Nhiệm vụ — cổng phục vụ, có thưởng (phiếu C: C3a các lời gọi, C3b nhiệm vụ có thưởng; lead cổng duyệt 18/12)

Hai client chạy cùng một mã (`T586/EventController.ts`, `T587/ItemData.ts`, `T587/TabEventController.ts`, `T607/RMCPopupEventConfig.ts`; đã
diff, chỉ khác đường import). Mã server: `SimmsJsonRest.Quest.cs` (dây), `Lobby/QuestStore.cs` (đếm, nhận), `Lobby/PromoBudgetStore.cs`
(quỹ). Bảng: V775 (`lobby.quest`, `quest_round`, `quest_scan`, `quest_claim`, `promo_budget_move`).

| Lời gọi | Client gửi | Server trả |
|---|---|---|
| `quest.list` → `POST /api/quest/list` | `"{}"` (EventController.ts:151) | `data: [{daily: {total_start, total_finished, data: [nhiệm vụ…]}, normal: {…như daily}}]` |
| `quest.count` → `POST /api/quest/count` | thân rỗng `""` (Go88 `T606/GamePlayManager.ts`:917-961, Hitclub :850-905), bỏ qua khi `comingsoon` có `"nhiemvu"` | như `list` |
| `quest.reward` → `POST /api/quest/reward` | `{code, type}` (ItemData.ts:153-159) | `{status: "OK", code: 200, message: ""}` hoặc `{status: "FAIL", code, message}` (bảng dưới) |

Một nhiệm vụ (initItem, ItemData.ts:53-127):

| Ô | Nghĩa | Nguồn client |
|---|---|---|
| `code`, `type` | mã ("D1"…) và nhóm (`"daily"` / `"normal"`); client gửi lại nguyên hai ô này khi nhận | :153-159 |
| `title`, `content` | tên, mô tả; toast khi nhận trích `title` | :58-59, :167 |
| `amount` | thưởng | :61 |
| `status` | `"START"` / `"FINISHED"` / `"RECEIVED"` — luôn có (client gọi `localeCompare` không chặn) | :80, :86; EventController.ts:157-171 |
| `number` | tiến độ, tối đa bằng đích; đã nhận ⇒ bằng đích | :66-78 |
| `rolling` | đích của nhiệm vụ ngày (chỉ nhóm `daily`) | :77 |
| `value` | đích của nhiệm vụ chung (chỉ nhóm `normal`; ≥ 1e6 client viết gọn) | :66 |
| `game_id` | ô sảnh nút "Đi tới" mở; **không có nút thì bỏ hẳn khoá** (client kiểm null/undefined) | :96-106 |

- `total_start` = số nhiệm vụ START của nhóm, `total_finished` = số FINISHED (huy hiệu sảnh cộng hai nhóm, GamePlayManager.ts:924).
- Danh mục (V775, chủ duyệt; số là xu ảo, đổi bằng migration): D1 20 ván Tài Xỉu (100) → 20.000 · D2 cược 1.000.000 ở Tài Xỉu MD5 (2100) →
  10.000 · D3 50 lượt Mini Poker (199) → 10.000 · D4 10 ván Tiến Lên Miền Nam (3001) → 15.000 · D5 thắng 5 phiên Xóc Đĩa (2009) → 20.000 ·
  N1 100 ván Tài Xỉu → 50.000 · N2 tổng cược mọi game trừ bàn bài (tham chiếu 3, 9; có Bắn Cá 2400, Xì Dách 2422) 100.000.000 → 200.000 ·
  N3 thắng 50 ván bài (2001, 3001, 2008, 2004, 2002, 2005) → 100.000.
- Chữ mô tả không chứa từ nạp của client (`ngân hàng`, `1 pay`, `cào thẻ`, `thẻ cào`, `momo`, `codepay`, `code pay`, `tổng nạp` — ItemData.ts:46):
  các từ này biến nút thành nút nạp (:107-122). Ràng buộc `ck_quest_content_no_top_up` giữ điều này cho nhiệm vụ không có `game_id`.

Đếm (định nghĩa Q2 đã duyệt):
- Một "ván" là một ván ĐÃ KẾT THÚC mà người chơi có cược, đọc như lịch sử mọi game (§4.9): ví chính, và ví bàn cho ván bàn bài kiểu ví bàn.
  Ván huỷ-hoàn và ván đang chơi không tính; nổ hũ không phải ván.
- Tiền cược: bàn bài = mức bàn; lượt quay slot = tiền cược của chính lượt đó (`game.slot_spin.total_bet`; lượt miễn phí = 0 — sổ cái gộp
  cược và thắng của một lượt thành một bút toán ròng); game khác = khoản rời ví trong ván. Thắng = ròng > 0.
- 🔴 Tiền cược là phần THẬT SỰ ĐƯỢC CHƠI: phần quay lại ngay trong ván (cân cửa Tài Xỉu — `round_player.refund`) bị trừ, đúng như cột "Cược"
  của lịch sử mọi game (§4.9). Ván được hoàn trọn vẫn là MỘT VÁN đã chơi (nhiệm vụ đếm số ván vẫn +1) nhưng cộng 0 vào nhiệm vụ đếm tiền
  cược: đặt một mình rồi được trả lại nguyên thì không được lấy thưởng của quỹ khuyến mãi (lead chốt 27/12; phiếu 06 gói 1b, V840 nới `ck_quest_round_stake`
  xuống 0). Hàng ghi trước V840 (24–27/12) vẫn giữ số cũ; không viết lại.
- Ngày của ván = ngày nghiệp vụ (Asia/Ho_Chi_Minh) lúc ván KẾT THÚC (giao dịch sổ cái cuối cùng của ván), không phải lúc người thua cử động
  lần cuối (là lúc đặt). Nhiệm vụ ngày đếm ván của hôm nay, mất lúc 00:00 dù chưa nhận (Q4); nhiệm vụ chung đếm từ ngày C3b chạy.
- Ván được ghi vào `lobby.quest_round` mỗi lần `list` / `count` / `reward`: quét từ lần quét trước lùi 1 giờ (ván còn chơi lúc đó được bắt ở
  lần sau), khoá chính chống đếm hai lần. Bước này không đụng tiền.

Nhận (`reward`):
- MỘT giao dịch sổ cái: chuyển thưởng từ quỹ khuyến mãi (tài khoản loại 50) vào ví chính, khoá `quest:<người>:<mã>:<kỳ>` (kỳ = ngày
  `yyyy-MM-dd` cho nhiệm vụ ngày, `once` cho nhiệm vụ chung), tham chiếu `QuestReward` (41, id nhiệm vụ). Trong giao dịch, sau khi khoá hai tài
  khoản: đọc lại tiến độ, ghi `lobby.quest_claim` (khoá chính = chuyển "chưa nhận → đã nhận"), so số dư quỹ đã khoá với thưởng. "OK" chỉ
  sau COMMIT; số dư mới tới client bằng cmd 317 qua outbox như mọi bút toán.
- Trả lời:

| Mã | `message` | Khi nào |
|---|---|---|
| 200 `OK` | `""` (client tự viết "Hoàn thành nhiệm vụ …") | vừa trả, hoặc đã trả trước đó cho kỳ này (gửi lại) |
| 404 | Nhiệm vụ không tồn tại | mã lạ, nhóm sai (kể cả viết hoa), nhiệm vụ đã tắt |
| 409 | Nhiệm vụ chưa hoàn thành | chưa đạt đích trong kỳ |
| 503 | Quỹ nhiệm vụ tạm hết, vui lòng quay lại sau | quỹ ít hơn thưởng: không ghi gì, nhiệm vụ giữ FINISHED |
| 500 | Có lỗi, vui lòng thử lại | không rõ (DB không trả lời lúc COMMIT, khoá đã dùng cho thưởng khác…): bấm lại sẽ phát lại hoặc trả đúng một lần |

- Quỹ chỉ đầy/vơi bằng lệnh `promo-budget-fund` (VAN-HANH.md "Quỹ nhiệm vụ"; nguồn `coin_issuance`, tham chiếu `PromoBudgetMove` 42).
- Đối soát: `QuestRewardPaidAsItsClaimSays`, `PromoBudgetMovedAsItsMoveSays`, `PromoBudgetMovesOnlyByQuestsAndMoves`.
- Mọi lời gọi cần phiên ở `X-TOKEN`; phiên lạ ⇒ `{status: "FAIL", code: 401, message}` không có `data` ⇒ popup "Đã có lỗi xảy ra" rồi đóng
  (EventController.ts:153-156). `Origin` lạ ⇒ 403. Server không đọc thân của `list` / `count`.
- `popupEventConfig: {lsEvents: []}` trong profile: tab "Sự kiện" hiện nút "không có sự kiện" thay vì ném lỗi (bảng khoá ở mục 1.5).
- Nhiệm vụ hiện cả khi game của nó đang đóng công tắc (danh mục không đọc công tắc); muốn ẩn thì tắt nhiệm vụ (`enabled`) bằng migration.
- Kiểm sau deploy: `curl -s -X POST https://<cổng>/api/quest/count` (không `X-TOKEN`) ⇒ `{"status":"FAIL","code":401,…}`.

### 4.9 Lịch sử cược mọi game — cổng phục vụ (phiếu C, C2a; lead cổng duyệt 18/12)

Tab "Lịch sử cược" của popup tài khoản (Go88 `T626/PopupUserInfo.ts`:289-300, Hitclub T627) — hai client cùng hợp đồng (`T075/SlotLSCView.ts`,
ô `T625/LSCAllItem.ts` ở Go88, `T626/LSCAllItem.ts` ở Hitclub; đã diff). Mã server: `SimmsJsonRest.AllGamesHistory.cs` (dây),
`GameHistory.ReadAllGamesAsync` (đọc), các bộ đọc ván `HistoryRounds.ReadAsync` (chung với lịch sử hồ sơ Sunwin và bảng vàng).

**Gọi**: `GET {bet_history_url}/?from=<(trang−1)×5>&size=5`, `X-TOKEN`, **không** `game_id`, **không** `prefix` (SlotLSCView.ts:56-68).
Tab "Live Casino" của cùng popup gửi `prefix=lc` ⇒ trang rỗng như trước (chưa phục vụ). `game_id` lạ vẫn là trang rỗng.

**Trả**: `{status: "OK", code: 200, message: "", data: [{_source: {…}}], total}`.
- Một dòng mỗi ván **đã kết thúc** (quyết toán hoặc huỷ-hoàn xong; C2b-1) của chủ phiên mà cử động tiền cuối cùng nằm trong **24 giờ** qua (cửa sổ dài nhất client tự nêu,
  `T607/RMCDeleteLSCConfig.ts`:5-7); mới nhất trước; tối đa **100** dòng (lead, plan C Q4). `total` = số dòng đó (≤ 100); client chia trang.
- `_source` (LSCAllItem.ts:46-82):
  - `id` = số ván người chơi thấy, chuỗi (phiên `#sid` Tài Xỉu, số đếm ván, `draw_key` Lô Đề…); client đặt `sessionId`;
  - `created_time_ts` = epoch mili giây của cử động tiền cuối cùng của ván;
  - `game_name` **không bao giờ null** (`replaceGameName` gọi `localeCompare` không chặn, :229-231): khoá của `gameNameConvert` khi client
    có (Go88 `T606/GamePlayManager.ts`:125-158, Hitclub :126-159) — `Tài Xỉu KCB` (2100), `Tài Xỉu Live` (2305), `Xóc Đĩa Live` (2306),
    `Xi Dach` (2422), `TiPhuDaiDuong` (2400), `Tam Hoa` (602), `Lô đề 1|3|5 phút` (2303 theo luồng của ván) —, còn lại tên game của server
    (`HistoryWords.ServiceOf`), `getNameGame` trả nguyên chữ nó không biết (GamePlayManager.ts:975-977);
  - `game_id` = mã client (GAMEID, Go88 `T642/MessageCardGameHandler.ts`:127-205): bảng `SimmsJsonRest.AllGamesGames`. Lô Đề Siêu Tốc 2303
    là `mn_1005` (V680:1, ô sảnh), **không** phải `vgld_1005` (Lô Đề 302, không phục vụ ở đời B). Bàn C5 lấy mã của lịch sử C5 của chính nó;
  - `game_stake` = tiền rời tài khoản trong ván (tổng khoản trừ) **trừ phần quay lại trong chính ván đó mà không được chơi** (phiếu 06 mục 1,
    27/12): phần cân cửa hoàn của Tài Xỉu (`game.round_player.refund`) và cược Aviator còn mở lúc ván bị huỷ giữa chuyến trong khi một cược
    khác đã rút. Ví dụ: đặt Tài 6.000, cân cửa hoàn 3.000, thắng 2.940 ⇒ `game_stake` 3.000 (đúng tỉ lệ trả), không phải 6.000; ván hoàn trọn
    (`REFUND`) ⇒ 0. Dòng **huỷ** (`Cancel`) giữ nguyên tiền đã đặt: ván bị gọi về, không có phần "không được chơi". Ván bài tiền-bàn = mức cược
    bàn; lượt quay slot = tiền cược của chính lượt đó (`game.slot_spin.total_bet`, lượt miễn phí 0 — sổ cái gộp cược và thắng của một lượt
    thành một bút toán ròng, nên lượt thắng không có khoản trừ; lead 18/12). Lượt trả đúng bằng cược không có bút toán ⇒ không có dòng;
  - `game_winlost` = ròng; > 0 xanh, < 0 đỏ, 0 "Hoà" (ván ròng 0 vẫn là dòng — lead, plan C Q5);
  - `amount_after` = số dư ví chính ngay sau cử động cuối của ván; **không gửi** cho ván bài tiền-bàn (2005, 2007, 6), vì ván đó không chạm
    ví chính (ô hiện "-"; lead, C2a Q-A);
  - `game_ticket_status` (C2b-1, lead duyệt 18/12) = `Cancel` cho ván **huỷ-hoàn** (Q1); `REFUND` cho ván Tài Xỉu 100 được **hoàn trọn**
    lúc cân cửa (Q2 — hoàn một phần vẫn theo dấu ròng); còn lại `Win` / `Lose` / `Draw` theo dấu ròng. Ô in "Huỷ" cho cả `Cancel` lẫn
    `REFUND` (LSCAllItem.ts:75-77). Dòng huỷ: `game_stake` = tiền đã trừ (bàn bài giữ cược: mức cược bàn, Q8), `game_winlost` = 0, không
    kết quả (chữ `game_your_bet` của Tài Xỉu chỉ còn "Đặt …"). Aviator huỷ giữa chuyến mà có cược đã rút ⇒ theo ròng, không `Cancel` (Q3).
    Mã: `HistoryEnd` (`Settled` · `Voided` · `WhollyRefunded`) trên `AllGamesLine`, `SimmsJsonRest.TicketOf`;
  - `game_your_bet` = chi tiết ván **đúng hình dạng nhánh ô của game đó** (C2b-2; bảng `AllGamesCell`, `SimmsJsonRest.AllGamesDetail.cs`).
    Mã nào ô không đọc (không có trong allowShowGameYourBet, `T607/RMCGameYourBetOK.ts`:4-33, và không phải bàn C5) thì **không gửi** ⇒ ô "-"
    (lead, plan C2b Q6 A: không gửi `gameyourbetokConfig` để mở thêm mã). Theo nhánh (`T625/LSCAllItem.ts`:98-203, Hitclub `T626` cùng dòng):

    | Mã client | Game | `game_your_bet` |
    |---|---|---|
    | `vgmn_100`, `vgmn_101`, `vgmn_206`, `vgmn_110`, `vgmn_109`, `sb_volta` | 100, 2100, 206, 2305, 2306, 313 | chữ của lịch sử hồ sơ, "Đặt …, Kết quả : …" (:126-131, 161-165, 194-195) |
    | `vgmn_202`, `vgs_204` | 2202, 2204 | `{"betlines":[…],"paylines":[…]}` — ô đếm thành "Đặt N Dòng, Trúng M Dòng." (:99-105) |
    | `vgmn_221` | 2506 | `{"pEOd":<tỉ lệ rút cao nhất, 0 nếu không rút>,"sessionId":<gn>}`; dòng nổ hũ chỉ `{"sessionId":…}` (showDetailAviator, :248-263) |
    | `vgcg_9`, `vgcg_14` | 2009, 2012 | `{"r":[…kết quả…],"pBS":[{"bE":<cửa>,"v":<tiền>}],"tR":<nhận về>}`; dòng nổ hũ `{"jpE":<cửa>,"jpR":<phần>,"tR":<phần>}` (`LSCAllItemXD.ts`:12-35, `LSCAllItemBC.ts`:12-35) |
    | `vgmn_97` | 3012 | JSON riêng của Bầu Cua Bonus, đúng bản lịch sử của chính game (`T010/BauCuaBonusUtils.ts`:146-217) |
    | `vgs_270` | 608 | `{"sm":"<chữ của lịch sử hồ sơ>","b":<mức cược>,"nB":<số bi, 0 với mini game của Thử Vận May>,"tWA":<trả tất>,"mG":{"wA":<bi>,"wALw":<vòng quay>},"mNs":{"mNG1":[{"wA":…}],"mNG2":[…]},"jpa":<hũ>}` — ô in thẳng `sm` khi `plinkoConfig.isGYBUseFE` tắt (mặc định, `T607/RMCPlinkoConfig.ts`:3-7; cổng không gửi `plinkoConfig`), nhánh kia tự viết chữ từ các số còn lại (showDetailPlinko, :347-386) |
    | `mn_1005` | 2303 | mọi vé của kỳ, nối bằng "; "; vé đầu đúng chỗ ô cắt ("… đánh <số> <tiền>, rate <tỉ lệ>"), các vé sau đã ở hình dạng sau khi cắt (:144-154) |
    | 8 mã bàn C5 (`lctp_*`) | 320–328, 435, 321 | "Cược: <các cửa>" và, đã quyết toán, "; Kết quả: …" — kèm `current_result` (showDetailGameC5, :449-488) |

  - `current_result` = kết quả thô của bàn C5 như trang lịch sử của chính bàn đó gửi (một chuỗi JSON); **không gửi** cho game khác, và không
    gửi cho ván C5 bị huỷ (chưa có kết quả);
- **Không có dòng**: ván đang chơi; ván đã đóng băng mà chưa huỷ xong; ván của người khác. Huỷ-hoàn được đọc ở Tài Xỉu 100, Bầu Cua,
  Xóc Đĩa, Aviator, Live, Xì Dách, bàn bài giữ cược, Bát Môn / Tam Hoa / Keno 2415, Lô Đề. Sicbo, Rồng Hổ, Baccarat, Roulette, Keno 415
  (bảng ván riêng của Sunwin) vẫn chỉ đọc ván quyết toán: không client nào của dòng này chơi chúng (Sicbo đời B là bàn C5, đi lớp Live).
  Bàn bài tiền-bàn huỷ không có bút toán ⇒ không dòng; slot không có huỷ.
- Nhiệm vụ, popup lịch sử hồ sơ và bảng vàng vẫn chỉ đọc ván **quyết toán** (`HistoryRounds.ReadAsync(…, withVoided: false)`); chỉ lịch
  sử mọi game đọc `withVoided: true`. Ván Tài Xỉu hoàn trọn lúc cân cửa là ván quyết toán ⇒ nhiệm vụ vẫn đếm nó (như trước C2b).
- Bàn bài tiền-bàn đọc từ tài khoản tiền bàn của người chơi (loại 3), một dòng mỗi ván, ròng ở tài khoản đó; mọi game khác đọc từ ví chính.
- Phiên lạ ⇒ `{status: "FAIL", code: 401, message}` không có `data`; `Origin` lạ ⇒ 403.
- Mọi game của `game.game_switch` phải hoặc có chữ ở `AllGamesGames` và loại ván mà lịch sử đọc được, hoặc nằm trong danh sách game Sunwin
  không client nào của dòng này chơi (bài `GenBAllGamesGuardTests`): thêm game mà quên chữ ⇒ bài đỏ. Cùng bài đó chặn lệch giữa ô `Cell` của
  một game và danh sách mã mà client đọc: gửi chi tiết cho mã ô không đọc (phí công), hay quên gửi cho mã ô có đọc ("-"), đều đỏ.
- Kiểm sau deploy: `curl -s 'https://<cổng>/api/history/bets/?from=0&size=5'` (không `X-TOKEN`) ⇒ `{"status":"FAIL","code":401,…}`.

### 4.10 Tự xoá lịch sử cược — cổng phục vụ (phiếu 06 mục 5; lead cổng chốt cách C, 27/12)

Nút "xoá lịch sử cược" trong popup lịch sử cược và hai ô chọn thời gian trong popup cài đặt tài khoản — hai client cùng hợp đồng
(Hitclub `T628/AutoDeleteHistory.ts` + `T628/PopupUserInfoSetting.ts`, Go88 `T627/…`; cấu hình `T607/RMCDeleteLSCConfig.ts`). Mã server:
`SimmsJsonRest.HistorySetting.cs` (dây), `HistoryWindowStore` (bảng `lobby.history_setting`, V843), chỗ cắt duy nhất ở
`SimmsJsonRest.History.cs` (`HideOldAsync`).

**Profile**: `deleteLSCConfig: {url: "https://<cổng>/api/history/settings"}` — **chỉ** khoá `url` (bảng khoá ở mục 1.5). Mười mốc thời gian
(`lsTimeSec`, **giây**: 86400, 43200, 21600, 10800, 3600, 1800, 900, 300, 60, 0 — 0 là "Không lưu lịch sử"), chữ của chúng, mốc mặc định của
máy mới và danh sách game ẩn nút là của client, không gửi.

**Gọi** (một URL cho cả đọc lẫn ghi, `X-TOKEN`):
- `GET /api/history/settings` ⇒ `{status: "OK", code: 200, message: "", data: [{bet_retention_time, inv_retention_time}]}`, **giây**. Client đọc
  `data[0].bet_retention_time` không chặn khi `code === 200` (AutoDeleteHistory.ts:48, PopupUserInfoSetting.ts:56-67) ⇒ mã 200 luôn có đủ hai ô.
  Người chơi chưa chọn mốc nào ⇒ trả 86400 (mốc dài nhất client vẽ được) và **không ẩn gì** của họ.
- `POST {"bet_retention_time": N}`, kèm `"inv_retention_time": N` khi popup cài đặt lưu cả hai ⇒ lưu mốc. Mốc ngoài mười giá trị của client ⇒
  `{status: "FAIL", code: 400, message: "Cài đặt không hợp lệ"}`, **không ghi gì** (CHECK của bảng là chốt chặn).
- `POST {"clear_bet_history": true}` ⇒ từ lúc này lịch sử cược của chính người đó bắt đầu sau mốc vừa ghi. Client cần `code === 200` **và**
  `status === "OK"` mới báo "Xóa lịch sử cược thành công".
- `POST {"clear_inv_history": true, …}` (popup xoá lịch sử giao dịch, `T637/PopupConfirmDeleteLSGD.ts`:20-26) ⇒ `code: 400`,
  `message: "Lịch sử giao dịch chưa có trên máy chủ này"`: dây này không phục vụ lịch sử giao dịch, nên từ chối thẳng chứ không trả "OK" rỗng.
- Phiên lạ, hoặc không gửi `X-TOKEN` (sảnh mồi bộ nhớ bằng chính lời gọi GET này: `T589/LobbyViewController.ts`:854 Hitclub, :974 Go88, qua
  `AutoDeleteHistory.ts`:201 — nhánh **không** gửi token) ⇒ `{status: "FAIL", code: 401, message}` không có `data`: popup giữ nguyên thứ đang
  có, nhãn cạnh nút tự ẩn (AutoDeleteHistory.ts:58-60). Không bao giờ trả mốc của người khác. `Origin` lạ ⇒ 403 (chỉ POST).

**Cắt ở MỘT chỗ**: `BetHistoryAsync` dựng trang như cũ rồi bỏ các dòng của chính người chơi đó đặt **tại hoặc trước** mốc cắt =
muộn hơn giữa (a) mốc "đã xoá" và (b) `hiện tại − mốc thời gian đã chọn`. Áp cho mọi game và cho cả tab "Lịch sử cược" mọi game.
- 🔴 **Không xoá dòng nào**: ván, vé, ký quỹ, sổ cái, trang quản trị, nhiệm vụ, bảng xếp hạng đều nguyên vẹn; chỉ trang lịch sử của chính
  người chơi bớt dòng. Người chơi khác không bị ảnh hưởng, kể cả ở ván họ cùng chơi.
- Trang nào mất dòng vì cắt thì `total` thành `from + số dòng còn lại` ⇒ nút "trang sau" tắt (`totalPage = ceil(total / numItemPerPage)`,
  `T075/SlotLSCView.ts`:101-104, :127-134). Mọi trang của lịch sử này đều mới-nhất-trước nên dòng bị bỏ luôn nằm ở cuối. Người chơi bấm sang
  trang sau **trước** khi chọn mốc có thể gặp một trang rỗng (trang cũ đã nạp trước khi cắt): đó là cái giá của việc cắt ở một chỗ, client tự
  tính lại số trang ngay sau đó.
- Người chơi chưa chọn gì thì **không có dòng nào** trong `lobby.history_setting` ⇒ lịch sử nguyên vẹn (lead chốt: ẩn theo mốc người chơi
  chọn). Riêng tab mọi game vẫn có trần 24 giờ / 100 dòng của chính nó (mục 4.9).
- `inv_retention_time` được lưu và trả lại cho ô thứ hai của popup, nhưng chưa ẩn gì: dây này không phục vụ lịch sử giao dịch.
- Bài: `GenBBetHistoryTests.Window` (năm bài, API thật trên PostgreSQL thật).
- Kiểm sau deploy: `curl -s https://<cổng>/api/history/settings` (không `X-TOKEN`) ⇒ `{"status":"FAIL","code":401,…}`.

## 5. Các socket khác [AGENT]

| Socket | URL (khoá profile) | Đăng nhập | Ai dùng | Ghi chú |
|---|---|---|---|---|
| Mini | `server_vg.mini_game.uri` | `[1,"MiniGame","","",{…}]` | Tài Xỉu, hũ, game mini | `HOP-DONG-TAI-XIU.md` |
| Live | `configLivestream.urlSocketLiveGames` hoặc `urlCustomLiveGames[]` | khung chuẩn, zone `configLivestream.zoneNameLiveGames` (thiếu ⇒ `undefined`) | game Live | ngoài bước 0.5 |
| Soi cầu | `configLivestream.urlSoiCau` | zone `"MiniGame3"` | sảnh | chỉ đọc JSON thô `{gameId, history}`; không ping |
| Lô Đề ST MD5 | `lodeConfig.urlSocketLodeSTMd5` + token | gửi chuỗi rỗng | Lô Đề | ping `"1]"`, `"2]"`…; khung `{c: <cmd>, …}` |
| XD | `urlSocketXD` | zone `"SimmsRoBe"` | Bầu Cua / Xóc Đĩa khi `gC.sXD` | không chỗ nào mở ⇒ mã chết [SUY] |
| TechPlay | `socketTechPlay` | `{"connect": token}` | TX/XĐ Live | không ai mở ⇒ ngủ [SUY] |
| Keno | `kenoSocket` | POST `<root>user/auth` `{operator_id: 2000, token}` rồi `{"connect": member_id}` | Keno | |
| Number game | `numbergame.{api, socket}` | `user/authenticate`, `operator_id: 1000` | Number game | |

## 6. So với Sunwin (`../../HOP-DONG-DANG-NHAP.md`)

| Hạng mục | Sunwin | Đời B | Hệ quả cho backend |
|---|---|---|---|
| Cấu hình khởi động | get-bid JSON (`../sunwin/README.md`) | profile nhị phân mã hoá ở `/<configName>` (mục 1) | bộ dựng profile riêng mỗi cổng; cần passphrase |
| Đăng nhập | REST `/id`, thân một lớp `{status: <số>, data: {...}}` | POST `user.login_url`, `{status: "OK", code, message, data: [ {...} ]}` | lớp dây REST riêng |
| Lỗi REST | HTTP 200, `status` số | HTTP 200, `code` số + `status` chuỗi | |
| Kiểu thân POST | phải là JSON (chống CSRF) | captcha POST không mang Content-Type (mục 2.4) | phép chống CSRF khác — câu hỏi mở 9 |
| Thông tin xác thực socket | `?token=` trên URL + `signature` trong khung | subprotocol `["jwt", token2]` + `accessToken` trong khung | |
| Mã hoá socket | MessagePack hoặc JSON theo khung | chỉ JSON văn bản | |
| Khung đăng nhập | `{info, signature, pid, subi}` | `{agentId: "1", accessToken, reconnect}` | |
| Ping | `[7,"Simms",n,0]` (số) | `["7","Simms","1",n]` (chuỗi) | bộ đọc phải nhận cả hai kiểu |
| USER_INFO | server đẩy cmd 100 | server đẩy cmd 100; ô `uid`, `u`, `pvr`, `gC` | khung riêng |
| Chuông thư | cmd 104 `ur`, `na` | REST `inbox.count` + SERVER_MESSAGE `t=3` | |

## 7. Hitclub khác gì [AGENT]

- `configName` `"ahit"`, `enviromentName` `"hit"`; passphrase profile cùng dòng PS:88/90, khác giá trị.
- Mã lỗi 538/504: toast `message` (Go88 hiện popup tên miền mới).
- USER_INFO, REFRESH_MONEY: không đọc `As.chip`; phát thêm sự kiện `"UPDATE_USER_INFO"`.
- Khoá profile chỉ Hitclub đọc: `configTeleOTPReward`, `lockGameConfig` (khoá màn đăng nhập theo khung giờ), `loginVerifyBanks`,
  `pay.cfNapNhanh`, `urlTemplate`. Chỉ Go88 đọc: `app_info.listDomains`, `banks`, `defauleTabPopupNap`, `newBrand.*`, `popup1111.*`,
  `urlTXLivestream`, `urlXDLivestream`.
- SERVER_MESSAGE `t=44`: Hitclub có `break`, Go88 rơi xuống xử lý 45.
- Hitclub có `_waitForWasmAndLogin` / `tokenEnc` không ai gọi [SUY: mã chết].

## 8. Câu hỏi mở

1. **Passphrase của profile** (PS:88/90) và **muối `sign`** (GCM:1410-1411) là của chủ cũ. Đội client giữ hay thay? Backend phải mã
   hoá profile bằng đúng passphrase client dùng; giữ nguyên thì passphrase thành một bí mật của cổng (`.env`, không vào repo).
2. Profile thật chứa khoá nào, giá trị gì: không xác minh được nếu không giải mã (bị cấm). Danh sách ở mục 1.3 dựng từ mã. Đề nghị: backend
   tự soạn profile tối thiểu theo mục 1.3, chạy client thật để bổ sung.
3. `config-enc-v2.json`: nhánh FULL trỏ GitHub của chủ cũ; tệp mã hoá thì `decode_config` không tồn tại. Đội client xử lý thế nào (chỉ
   ảnh hưởng game nhúng)? Một cách không cần tệp mã hoá: client để FULL rỗng, trang của ta đặt `window.dataConfigM` bằng JSON thường
   (LCA:43-48, mục 1.4).
4. Wasm gán `dkm` (ô `csrf`) và `getSignedInUser` (ô `d`) làm gì: chưa đọc được `main.wasm`. Backend không đòi `csrf`. Đã giải ở B6:
   profile gửi `cfWeb` tắt cả bốn ô (mục 1.5) — không gửi thì mặc định của client là BẬT.
5. USER_INFO phải đẩy ngay sau `[1, true]` — kết luận từ grep; xác nhận bằng client thật.
6. Socket XD và TechPlay có thật là mã chết? Xác nhận trước khi quyết định không làm.
7. Profile thiếu `zoneNameLiveGames` ⇒ khung đăng nhập socket Live mang zone `undefined` — phải có khi làm Live.
8. Lần tải profile thứ 2 và nhánh FULL của appConfig gọi GitHub của chủ cũ: vá ở client (câu 9 của plan: ai dọn client).
9. Chống CSRF cho REST đời B: Sunwin dựa vào "POST phải mang JSON"; captcha đời B gửi không Content-Type. Cần một phép khác (vd. kiểm
   `Origin`) — quyết ở bước làm REST (Pha 2). **Đã chốt 13/12**: kiểm `Origin` (mục 2.7).
