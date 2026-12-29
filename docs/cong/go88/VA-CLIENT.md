# Thay đổi trên client Go88 (repo `C:\Hitclubgo88\Client\go88`)

Quy tắc: `CLAUDE.md` §7, §9 — client được sửa cho hợp server mới, sửa ở **nguồn** rồi build lại; không sửa tay trong bản build.
Thứ người chơi **thấy** thì đề xuất trước. Khuôn: [`../../VA-CLIENT.md`](../../VA-CLIENT.md) (Sunwin).

Mỗi mục: commit trong repo client · tệp:dòng · lý do · cách kiểm. Dòng dẫn là của commit ghi kèm; "gốc" là dòng của `943b859c0`.

**Thư mục:** `H:\clients` chuyển về `C:\Hitclubgo88\Client` ngày 2026-12-25, tên thư mục con giữ nguyên (`_anh-preview`, `_build`…).
Các mục có ngày bên dưới giữ đường dẫn lúc viết.

**Sảnh do server phát — sửa bản sao trong Api, không sửa tệp client** (lead cổng chốt 15/12, bước C7b của làn Live đời B;
[`../THIET-KE-C5-DOI-B.md`](../THIET-KE-C5-DOI-B.md) §2.11). Hồ sơ `/8go88`, `/8go88demo` phát `configLobby.lobbyInfo` và `sortLobby`; sảnh
dùng chúng THAY HẲN `_frompack/configLobby.json` và `configSortLobby.json` (LobbyViewController.ts:327-331, :546-550). Từ 17/12 sảnh
server phát là bản chép từ trang thật Go88 ([`../THIET-KE-SANH-DOI-B.md`](../THIET-KE-SANH-DOI-B.md) §2): thư mục
`backend/src/Platform.Api/Dialects/SimmsJson/Lobby/` giữ `go88.capturedLobby.json` (bản thật) và `go88.configLobby.json` (sảnh đóng gói của
`6c6370ff7`, ô của ta thay cho ô thật thiếu ảnh). Vá client nào thêm ảnh cho một ô thật ⇒ bỏ id đó khỏi `ArtMissing` ở `SimmsJsonLobby.cs`
và `GenerationBLobbyTests.cs`, chạy lại `tools/lobby_art_check.py`; vá đổi ô đóng gói ⇒ chép tệp mới, đổi sha256 ở hai chỗ đó; ghi commit
client nguồn. Chỉ sửa tệp client thì người chơi không thấy gì.
- Ô C5 của Go88: 320 có ảnh (`icon_tp_rongho_big`), 328 là ô thật (ảnh từ xa `/banner/c5_longbao-…png`), sáu ô kia là ô mặc định có tên
  (`addIconDefault`, LobbyViewController.ts:638-660). **Không vá** atlas sảnh (làn Client chốt 15/12): ba frame 324 / 322 / 435 chỉ có trong atlas của
  `game_chung`, kiểu Hitclub, hẹp hơn 38 px, khung vàng. Giữ vậy tới khi có ảnh đúng kiểu Go88; phía server Go88 không cần đổi gì.
  Từ bản build `cea147504` (vá X1, 17/12) ô 321 có ảnh thật: frame của 3.27 thêm vào atlas sảnh; ba ô 324 / 322 / 435 vẫn như trên.

**Client**: repo `C:\Hitclubgo88\Client\go88`, nhánh `portal/go88-m1` (worktree `C:\Hitclubgo88\Client\go88-m1`), tách từ `portal/go88` @ `943b859c0`.
`943b859c0` là bản dựng lại có bản build tham chiếu b24d. Build: Cocos Creator 2.4.15 chính hãng, engine tuỳ biến
`engine-patch/2.4.15-a5786-nhan213.patch`. Cách build: tài liệu bàn giao số 01 (dựng engine và build) trong `_TAI_LIEU/ban_giao/` của repo client.

Bí mật của chủ cũ (passphrase profile, site key reCAPTCHA, token Telegram) chỉ ghi vị trí, không chép giá trị
([`HOP-DONG-DANG-NHAP.md`](HOP-DONG-DANG-NHAP.md) mục 1).

## Mốc 1 — chạy trên tên miền của ta tới màn đăng nhập (2026-12-13, bản build `41bdc9a86`)

**Trạng thái: ĐÃ BUILD, ĐÃ KIỂM TRÊN TRÌNH DUYỆT (máy làn, dưới đúng CSP cổng), ĐÃ GIAO lead cổng; ĐÃ PHÁT HÀNH 13/12 (chủ duyệt),
bản `7c042caa40d36bee`.** Bản này còn lỗi `fb2` ở nút đăng nhập (mục "Lỗi của vá 3"); vá 11 sửa ở bản build kế. Kiểm sau phát hành:
`docs/NHAT-KY.md`, mục 2026-12-13 "phát hành client lần đầu".
- Commit giao: `41bdc9a8652f253a856ff3813b12950e0e36f073` trên `portal/go88-m1`. Cây của commit này đúng là cây editor đã build (vá 7).
- Bảng băm `build/sha256.txt` (12 306 tệp): `0e8be594c5e41ebdd083662bb00b90d0dd7a48a03c9839363eca9f7b5212c95e`. Lệnh, chạy trong
  `build/web-mobile`: `find . -type f -print0 | LC_ALL=C sort -z | xargs -0 sha256sum -b > ../sha256.txt && sha256sum ../sha256.txt`.
- 🔴 **Lỗi đã biết trong bản này**: bấm OK đăng nhập ném `ReferenceError: fb2 is not defined`. Đây là lỗi của vá 3; vá 11 sửa nó, đang chờ gói.
  Câu gửi chủ kèm bản giao: "bấm OK đăng nhập chưa chạy: lỗi đã biết, sửa ở bản build kế".
- Cột "Kiểm" ghi phép kiểm tĩnh và kết quả trình duyệt trên bản build này. Chi tiết ở mục "Kết quả build và trình duyệt".
- Nhịp làm từ nay (chủ chốt 13/12): sửa, thử cục bộ bằng Preview của editor, gom nhiều vá rồi mới build một lần.

Hợp đồng profile và appConfig: [`HOP-DONG-DANG-NHAP.md`](HOP-DONG-DANG-NHAP.md) mục 1.5, 1.6 (lead cổng duyệt 12/12).
Tài liệu bàn giao trong repo client (`_TAI_LIEU/ban_giao/` 01, 03, 04 và `engine-patch/README`) ghi thêm phần nhánh này đã đổi: commit `15e017d08`.

| # | Commit | Tệp | Thay đổi | Lý do | Kiểm |
|---|---|---|---|---|---|
| 1 | `30cc0f865` | `assets/scripts/T671/`: `CallSec`, `CallSec2`, `CallSec3`, `CheckSecurity`, `HandleError`, `HandleError2`, `HandleError3`, `SecFuncs`, `SecFuncs2`, `SecFuncs3`, `SecRequest`, `SecRequest2`, `SecRequest3`; `T672/`: `EventHandlerV2`, `HandleErrorV2`, `RequestSecV2`, `RequestSecV2Interval`, `EnumDefination`, `GDataUtils` (tệp `.ts`) | 17 lớp component thành lớp rỗng: giữ tên lớp và uuid `.meta`. `EnumDefination` giữ hai export thuần `deDataSec`, `__decode`. `GDataUtils` (không ai import) giữ export `startFrame`, `callFrame` dạng hàm rỗng. `T671/SecUtils.ts` (base64 thuần) không đổi | Công tắc tự huỷ khoá tên miền của chủ cũ. Chuỗi mã XOR. Trên host khác `localhost`: GET 12 đường `res/import/…json` cùng origin ⇒ 404 ⇒ phá ngẫu nhiên `cc.director` / `cc.renderer` / `cc.game` hoặc huỷ scene. Gắn bằng uuid vào `Login/Login.fire`, `LobbyNew/LobbyNew.fire` và 10 prefab: `_frompack/SecNode-1/-2/-3`, `SDataV2`, `PopupUserInfo`; `resources/MiniG/TaiXiuMD5`, `TxGame2`, `TxGameLive`; `resources/TX/PopupNap`, `Popuprut`. Node `SecInterval` (`Login.fire`, được `RequestSecV2Interval` giữ qua các scene) chỉ chứa component này | Tĩnh, đã làm: không `.meta` nào đổi. Đếm theo uuid (cả dạng nén) ra đúng 12 tệp gắn, có đối chứng dương. Không có import hay tra chuỗi từ ngoài họ T671/T672. Trình duyệt, bản build: 3 lượt 65–66 s (2 lượt ở `127.0.0.1`, 1 lượt ở IP LAN), scene `Login` còn sống (~9 000 khung hình), 0 lỗi trang. Nhật ký máy chủ có 0 yêu cầu `/res/import/`. Đối chứng thay cho đột biến: bản build gốc b24d (còn công tắc) trên cùng máy chủ, nới script nội tuyến ⇒ `GET /res/import/…json` 404 hai lần, `cc.director` mất trước giây thứ 5, ~8 000 lỗi `getScheduler` |
| 2 | `c5c781a24` | `assets/scripts/T583/appConfig.js`, `appConfig-debug.js`; `T256/loadConfigAsync.js:33` (gốc 33-42); `T287/loadModuleConfigAsync.ts:26` (gốc 26-34, 68-77); vỏ: mới `build-templates/web-mobile/app-config.json`, xoá `config-enc-v2.json`; `packages/giu-vo-goc/vo-goc.json` (`giuTen`) | `appConfig.js`: `API_URL` `""`, `SOCKET_URL` `[]`, bỏ `IPMaster1/3/6/7`, `IS_DECODE` `false`, `REMOTE_CONFIG_URL_FULL` `""`, `REMOTE_CONFIG_URL` `"/app-config.json"`. `appConfig-debug.js`: host về rỗng. Hai bộ nạp bỏ nhánh `REMOTE_CONFIG_URL_FULL` ⇒ chỉ đọc `/app-config.json` cùng origin (hoặc bản đóng gói). `giu-vo-goc` giữ tên `app-config.json` không băm | `REMOTE_CONFIG_URL_FULL` trỏ tệp trên GitHub (bên thứ ba). Host API/socket là của chủ cũ. `config-enc-v2.json` là tệp mã hoá của chủ cũ: không giải mã, không ghi nội dung (lời giao việc) | Tĩnh, đã làm: `node --check` đạt; biên dịch TypeScript (`transpileModule`, TS 5.9.3) 0 lỗi, có đột biến chứng minh phép này kêu. Trình duyệt, bản build: `GET /app-config.json` 200 cùng origin (2 lần mỗi lượt), 0 yêu cầu tới `config-enc-v2.json` hay GitHub. Bản build không có `config-enc-v2.json`, không có `wasm/`, còn `app-config.json` thì giữ tên không băm |
| 3 | `9f3b8b1a3` | `T024/FirebaseAnalytics.ts:23-31` (`init`); xoá `assets/Ext/firebase2.js` + `.meta`; `T606/GameConfigManager.ts:777` (gốc 775-785); `T592/LoadingScene.ts:630` (gốc 630-636); `T592/LoadingSceneWebcc.ts:278` (gốc 278-284); `T024/ReCaptchaManager2.ts:20-22` | Firebase không còn khởi tạo trên web (`isTrackingWeb = false`): mọi lời gọi log thành rỗng. SDK Firebase bị xoá. Ba lời gọi POST `user.collect_url` bị bỏ; vẫn gán `colectURL`. Site key reCAPTCHA mặc định của chủ cũ thành `""` | Theo dõi bên thứ ba. Hợp đồng mục 1.5 "Khoá KHÔNG gửi". Bản thứ ba của POST `collect_url` (`LoadingSceneWebcc`) tìm ra khi quét cùng hình dạng | Tĩnh, đã làm: uuid của `firebase2.js` (cả dạng nén) có 0 tham chiếu trong `.fire` / `.prefab` / `.meta` / `.json`. Cùng phép đếm tìm thấy uuid `CallSec` trong `Login.fire` (đối chứng dương). `\bfirebase\.` ở `943b859c0` chỉ có trong `FirebaseAnalytics.ts` (2 chỗ), nay 0. `localCallZya` 0. Trình duyệt, bản build: 162/162 tài nguyên cùng origin; `Sentry`, `firebase`, `grecaptcha` đều `undefined`. 🔴 **Vá này có lỗi**: `firebase2.js` không phải SDK Firebase (mục "Lỗi của vá 3" dưới bảng) |
| 4 | `5ef25fa74` | `T024/ProfilerService.ts:48-76` (`getUrlProfiler`, `callProfile`, `_parseProfile` mới; gốc 49-108); `:148-167` (demo; gốc 191-212); `:168-174` (`receiveProfile`; gốc 213-221); bỏ `randomRangeInt` (gốc 94-96), `_doCallBackup` (gốc 129-137), `receiveBackup` (gốc 275-287); `:18` `_profileUrl` `"/8go88"` (gốc 19: URL staging của chủ cũ); `T606/GameConfigManager.ts:90-91` `profileUrl` `"/8go88"` | Profile luôn là `GET location.origin + "/8go88"`, kể cả `localhost`. Không đọc `<env>_pro5_url`, không URL chủ cũ, không GitHub, không passphrase. Thân đọc bằng `TextDecoder("utf-8", {fatal: true})` + `JSON.parse`. Không phải object (mảng, `null`, số, UTF-8 hỏng, JSON hỏng) ⇒ thử lại, tối đa 3 lần, rồi gọi hàm lỗi của bên gọi (`ProfilerService.ts:96-100` → `T070/BaseScene.ts:178-180`, hàm này chỉ đặt `needGetProfiler = true`). Lớp phủ `/demo` (`/8go88demo`) cùng định dạng; không phải object thì đi tiếp không lớp phủ (gốc: treo) | Hợp đồng mục 1.5 | Tĩnh, đã làm: biên dịch TS 0 lỗi; `ProfilerService.ts` không còn `githubusercontent`, `readConfig`, `MIDIService`, `.ref`. Trình duyệt, bản build: `GET /8go88?key=…` cùng origin; `_serverConfig.localTestMarker` đọc lại đúng dấu của profile đã phát. Profile hỏng ⇒ đúng 3 yêu cầu rồi đứng ở màn Login **không có nút, không popup**: sửa lời cũ "rồi popup", vì ở scene Login không ai đọc `needGetProfiler` (chỉ `SbLoginScene`, `VoLoginScene` đọc). Đã thử với HTTP 404 / 500 / 502 và cắt kết nối (vá 6). Thân `[]` / `null` / không phải JSON: chưa thử trên trình duyệt |
| 5 | `276545659`, `d99833c47` (đổi tên tệp giấy phép) | `build-templates/web-mobile/index.html`. Gốc: 5-16 GTM, 24 canonical, 63-64 CDN, 66-67 reCAPTCHA, 72-78 GTM noscript, 79 `oncontextmenu`, 89-92 khối "mạng yếu" (comment), 109 howler (comment), 112 `wasm_exec.js`, 114-201 script nội tuyến. Mới: `lib/boot.js`, `lib/boot-start.js`, `lib/polyfill.min.js`, `lib/swipe-up.js` + 2 tệp giấy phép. Xoá `wasm/main.wasm`, `wasm/wasm_exec.js` | 0 script nội tuyến, 0 thuộc tính `on*`. Script nội tuyến chuyển sang `lib/boot.js`: splash, xử lý canvas, mặt nạ vuốt, biến toàn cục `dkm` (ô `csrf` của lệnh đăng nhập). Phần khởi động engine chuyển sang `lib/boot-start.js`. Engine nạp bằng `<script src="cocos2d-js-min.js">` thường để md5Cache vẫn đổi tên. Bỏ GTM, reCAPTCHA, canonical tới tên miền chủ cũ. CDN thay bằng bản chép, trùng từng byte (mục dưới) | CSP cổng (`deploy/portal/Caddyfile:37`) không có `'unsafe-inline'` cho script. CDN, GTM, reCAPTCHA là bên thứ ba. Tệp wasm của chủ cũ đặt `dkm` và `getSignedInUser` (chỉ dùng khi profile có `cfWeb`; lead cổng chốt gỡ 12/12) | Tĩnh, đã làm: 0 `<script>` nội tuyến, 0 `\son[a-z]+=`. URL còn lại chỉ trong hai comment mẫu của Cocos. Bản build b24d không có `physics-min.js` ⇒ `boot-start.js` luôn đi nhánh `window.boot()`. Trình duyệt, bản build: dưới đúng CSP cổng, listener `securitypolicyviolation` gắn trước điều hướng (CDP) ⇒ 0 vi phạm ở cả 3 lượt; `dkm` là chuỗi. Đối chứng: `index.html` gốc b24d dưới cùng CSP ⇒ 6 vi phạm (2 script nội tuyến, cdnjs, unpkg, `www.google.com`, 1 `script-src-attr`), engine không nạp |
| 6 | `3f7dc9784` | `T606/GameHTTPManager.ts:307-324` (`onXHRBinaryReady`; gốc 307-314) | `readyState == 4 && status >= 400` ⇒ gọi hàm lỗi `{code: status, msg: ""}`. Chừa `status 0`: lỗi mạng và quá hạn cũng tới `readyState 4` với `status 0`, mà `onerror` / `ontimeout` (GHM:395-405) đã gọi hàm lỗi ⇒ gọi thêm ở đây sẽ mở chuỗi thử lại thứ hai. `getHTTPBinary` có đúng hai chỗ gọi: profile (`ProfilerService.ts:78`, thử lại ≤ 3 rồi gọi hàm lỗi của bên gọi) và lớp phủ demo (`:152`, đi tiếp không lớp phủ) | Bản gốc không gọi hàm nào khi HTTP ≥ 400 ⇒ profile gặp 404 / 502 (api của cổng khởi động lại lúc deploy) thì màn tải treo vĩnh viễn. Lead cổng đề xuất 12/12, làn đồng ý (`CLAUDE.md` §7, hạ tầng tải/khởi động; chỉ chạm đường lỗi). Hợp đồng mục 1.5 có thêm dòng "HTTP ≥ 400" | Tĩnh, đã làm: biên dịch TS 0 lỗi; `onXHRBinaryReady` chỉ được `getHTTPBinary` dùng (GHM:393). Trình duyệt, bản build, máy chủ giả: `/8go88` trả 404, 500, 502, hoặc cắt kết nối (`status 0`) ⇒ mỗi trường hợp đúng 3 yêu cầu, rồi đứng ở Login không nút, không popup, 0 lỗi. Đếm ở phía client (CDP / `performance`); khi cắt kết nối, nhật ký máy chủ ghi 7 dòng vì Chrome tự thử lại ở tầng truyền. Đột biến: bỏ chừa `status 0` (xoá `t.status>=400&&` ở nhánh `else` trong `index` của bundle main, phục vụ thay tệp của bản build), cắt kết nối ⇒ 7 yêu cầu > 3 ⇒ phép đếm đỏ |
| 7 | `54160ccab`, `e90d121e5`, `41bdc9a86` | 21 tệp `.meta` mồ côi dưới `assets/`. 12 meta tệp: `MergeBrand/MergeBrand.png_frames`, `Sprites/_14`, `Sprites/_20`, `Sticker/stickerSet1.png_frames`, `stickerSet2.png_frames`, `c6-resources/avarta.png_frames`, `c6-resources/avatars/102/avatar.png_frames`, `103/avatar.png_frames`, `c6-resources/c6-aztec/spine/ui/ui.png_frames`, `ui2.png_frames`, `ui3.png_frames`, `c6-resources/c6-aztec/textures/ui/hud_static.png_frames`. 6 meta thư mục: `MergeBrand`, `Sticker`, `c6-resources/avatars/102`, `103`, `c6-aztec/spine/ui`, `c6-aztec/textures/ui`. 3 meta thư mục: `c6-resources/avatars`, `c6-aztec/spine`, `c6-aztec/textures` | Xoá. Không đụng meta nào còn tài nguyên | Khi mở asset DB, editor tự dời mọi meta không còn tài nguyên ("Backup unused meta file") ⇒ cây git bẩn sau mỗi lần mở. Bỏ một tầng thì thư mục cha rỗng, meta của nó thành mồ côi ở lần mở sau. 3 meta cuối do chính lần build dời: commit `41bdc9a86` xoá đúng 3 tệp đó, nên cây của commit giao bằng cây editor đã build | Nhật ký editor ghi đúng các tệp này. Bộ quét theo git (lặp tới điểm dừng) dự đoán cùng chuỗi. Meta mồ côi không gắn tài nguyên nào ⇒ không đổi đầu ra. Bộ ghi `build-info.json` chỉ nhận HEAD khác commit đã build khi HEAD là đúng một commit xoá đúng các meta mà nhật ký build ghi đã dời. Còn 2 meta thư mục: mục "Các vá trong bản build này" của bản build `b29a73f31` |
| 8 | `855ffb9a8` | `T256/loadConfigAsync.js:133-134, 141-142` (trong `setUpSentry`, `:126`; gốc 148, 155; từ vá 9 là 136-137, 144-145); `T287/loadModuleConfigAsync.ts:11-12, 16-17` (trong `setUpSentry`, `:4`; gốc 11, 15) | 4 ô `dsn` của Sentry thành `""`. Giá trị cũ không chép (của chủ cũ) | DSN Sentry của chủ cũ ⇒ báo lỗi về máy chủ bên thứ ba. Lead cổng đồng ý 13/12. Khoá XOR ở `T287:105` giữ nguyên, chỉ ghi chỗ | Tĩnh, đã làm: biên dịch TS 0 lỗi, `node --check` đạt; `sentry.io` có 0 lần trong `assets/*.ts`, `*.js`. Preview: không có `window.Sentry`, 0 yêu cầu ra ngoài origin |
| 9 | `af0f616d7` | `T256/loadConfigAsync.js:85-96` (`var u`; gốc 100-108) | Nếu `t` là object (đã parse) thì dùng thẳng; nếu là chuỗi thì xử như cũ. `appConfigLocalStore` lưu `JSON.stringify(dataUpdateProd)` thay cho `t` | **Hồi quy của vá 2**. Từ vá 2, `/app-config.json` đi qua `ServiceRest.get`, mà hàm này trả object đã parse (`serviceRest.js:72`). Bản gốc đọc cấu hình dạng chuỗi (nhánh `getRawTextWeb` đã bỏ) ⇒ object rơi xuống `d(i)`, gọi `decode_config` không tồn tại ⇒ ném `s.decode_config is not a function`. Preview bắt được lỗi này. `T287` không bị: nó đã nhận object và lưu `JSON.stringify(dataUpdateProd)` (`:71`) | Preview: trước vá ném lỗi trên. Sau vá, `T256` và `T287` đều có `IS_FINISHED_REMOTE` true, với giá trị lấy từ `app-config.json` của vỏ: `API_URL` `""`, `SOCKET_URL` `[]`, sảnh `LobbyNew` |
| 10 | `72a1476da` | `T607/RMCLocalizeConfig.ts:3-6` | `urlCSV` mặc định thành `""` (gốc: tệp CSV trên `web.hit.club`) | Lúc khởi động, `LoadingScene.ts:802` gọi `LocalizeManager.fetchRemoteLanguageData` (`T110/LocalizeManager.ts:28-35`). Hàm này tải `urlCSV` khi nó khác rỗng ⇒ mỗi lần vào game là một yêu cầu tới host của chủ cũ (Preview bắt được, `ERR_CONNECTION_REFUSED`). Rỗng ⇒ client dùng chữ có sẵn trong build. Hồ sơ cổng không gửi `localizationConfig.urlCSV` (lead cổng chốt 13/12); muốn tải chữ từ xa thì đề xuất riêng | Tĩnh, đã làm: `web.hit.club` có 0 lần trong `assets/*.ts`, `*.js` (ở `943b859c0` có 1 lần, chính ở tệp này). Preview: 0 yêu cầu tới host đó, 250/250 yêu cầu cùng origin |

### Lỗi của vá 3: `firebase2.js` là thư viện mạng `fb2`, không phải SDK Firebase

Tìm ra 13/12 khi bấm thử nút OK đăng nhập trên bản build `41bdc9a86`.
- `assets/Ext/firebase2.js` của `943b859c0` (211 763 byte) là thư viện mạng `fb2` của chủ cũ, không phải SDK Firebase.
  - `fb2.getXMLHttpRequest()` trả một `HttpRequestEx` giống XHR.
  - `send` parse thân thành JSON rồi gửi qua `HttpClient`, mặc định `Content-Type: application/json`, quá hạn 5 s (`timeoutDefault`).
  - Chứng thực SA chỉ có ở bản native.
- Vá 3 xoá tệp này, nhưng phép quét cùng hình dạng chỉ tìm `\bfirebase\.` nên bỏ sót các chỗ dùng `fb2`.
- Quét đúng: `git grep -n -w fb2 -- 'assets/*.ts' 'assets/*.js'` (37 dòng ở `943b859c0`, kể cả 1 dòng của chính `firebase2.js`; 36 dòng ở `41bdc9a86`). Phần lớn đã tự kiểm `"undefined" != typeof fb2`
  (`T020/WebSocketConnecter.ts`, `T067/C5GameAdapter.ts`, `T642/WSHandlerBase.ts`). Các chỗ không kiểm:
  - `T619/PopupDangNhap.ts:482`: nút OK đăng nhập, `var N = fb2.getXMLHttpRequest()`.
  - `T606/GameHTTPManager.ts:178`: `sendPostHttpRequestUseFb`, được gọi từ `T627/LoyaltyService.ts:92` và `T637/RutNganH.ts:281`.
  - `T713/TaGameHTTPManager.ts:186`: `sendPostHttpRequest`.
  - `T606/GameConfigManager.ts:1281-1294`: đọc `fb2.https`, `fb2.vlog`, nhưng chỉ khi profile có `firebaseConfig.saConfig`; hồ sơ cổng không gửi khoá này.
- Ba chỗ gọi đầu chỉ dùng API XHR chuẩn: `open`, `send`, `setRequestHeader`, `readyState`, `status`, `responseText`, `timeout`,
  `onreadystatechange` / `addEventListener`, `onerror`, `ontimeout`. Không đọc thuộc tính riêng của `fb2` ⇒ thay bằng `cc.loader.getXMLHttpRequest()` được.
- 🔴 **Bản build `41bdc9a86` MANG lỗi này**: bấm ĐĂNG NHẬP mở popup bình thường, nhưng bấm OK thì ném `ReferenceError: fb2 is not defined`.
  Không có yêu cầu nào được gửi; nút OK bị tắt và không bật lại.
- Sửa: vá 11, trong bản build `b29a73f31` (mục "Các vá trong bản build này").

### Kết quả build và trình duyệt (bản build `41bdc9a86`, 2026-12-13)

Build bằng dòng lệnh, Cocos Creator 2.4.15 chính hãng: `platform=web-mobile;debug=false;md5Cache=true`, 00:08:31–01:36:08, exit 0.
Kiểm sau build (bộ kiểm của làn):
- `builtin-extensions`: thư mục `2.*` không có tệp nào, không có extension cấm; trước và sau build như nhau. `~/.CocosCreator/packages` chỉ có `im-plugin`.
- Nhật ký editor: 1 039 dòng; "Generating html" đúng 1 lần; 0 dòng `error`, 0 dòng `failed`. Đã nạp 58 gói, gồm `im-plugin`, `build-heap`, `giu-vo-goc`.
- Đầu ra 12 306 tệp, 0 dấu `RB_INIT` / `rbInitialization` / `RB1003`.
  - `index.html`: không script nội tuyến, không thuộc tính `on*`; 8 `script src` đều có tệp.
  - Mỗi tệp khởi động băm có đúng một bản, không còn tên chưa băm.
  - Không có `config-enc-v2.json`, không wasm, không có tệp profile `8go88` (cổng phục vụ profile). Đính chính 13/12: bản trước ghi
    "không chuỗi `/8go88`", sai: phép kiểm chỉ xét tên tệp, và chuỗi `"/8go88"` của vá 4 vẫn ở bundle main.
- So bảng băm với bản build tham chiếu b24d:
  - 12 293 tệp trùng; khác: `index.html`.
  - Chỉ ở bản ta: `app-config.json`, config/index của bundle main, engine, 6 tệp `lib/*`, `main`, `settings`.
  - Chỉ ở b24d: config/index bundle main, engine, `config-enc-v2.json`, `main.*.js`, `src/assets/Ext/firebase2.*.js`, `settings.*.js`, `wasm/main.wasm`, `wasm/wasm_exec.js`.
- Engine (`cocos2d-js-min`) khác b24d ở đúng một module (deserialize đã biên dịch). Thay hằng `SUPPORT_MIN_FORMAT_VERSION` (`var f=1`) vào
  chỗ dùng và đổi tên biến cục bộ thì hai bản bằng nhau theo token; phần còn lại (~1,94 MB) trùng từng byte.

Trình duyệt (Chrome qua CDP). Máy chủ tĩnh của làn phục vụ `build/web-mobile` với đúng CSP, `nosniff` và Referrer-Policy của
`deploy/portal/Caddyfile:37`. Profile `/8go88` là bản cục bộ cùng khoá với profile tạm của cổng.
- 3 lượt ≥ 60 s ở `127.0.0.1` và IP LAN. Kết quả: scene `Login`; 0 vi phạm CSP, 0 lỗi trang, 0 promise bị từ chối, 0 WebSocket.
  162/162 tài nguyên cùng origin; URL đăng nhập là `<origin>/api/user/login`.
- Yêu cầu không 200: `POST /api/user/auth` 404 (backend chưa có), `favicon.ico` 404.
- Console còn lại, không phải lỗi của vá:
  - Chrome báo Quirks Mode: `index.html` không có doctype, giống vỏ gốc.
  - Engine gọi `createImageBitmap` kiểu cũ (Chrome báo "deprecated").
  - `SKIPPED Trying to set empty mapping`: client tự ghi `console.error` khi profile không có khoá `mapping`.
- Nút ĐĂNG NHẬP mở popup: 0 lỗi, `grecaptcha` không có. Nút OK: lỗi `fb2` ở trên.
- Các lượt đối chứng và đột biến: cột "Kiểm" của vá 1, 5, 6.

### Thư viện chép vào vỏ (thay CDN)

| Tệp vỏ | Gói | Nguồn | integrity (npm) | sha256 | Giấy phép |
|---|---|---|---|---|---|
| `lib/polyfill.min.js` | js-polyfills 0.1.42 | `https://registry.npmjs.org/js-polyfills/-/js-polyfills-0.1.42.tgz`; trùng từng byte bản cdnjs `ajax/libs/js-polyfills/0.1.42/polyfill.min.js` mà vỏ gốc nạp | `sha512-chP8mTuNIVgzG0tTH801tQYMWVVjMK7vwuJ5hFDcY/ZqkZSiLHulv2Mdbh00Btx8Dfo3zByDgHNTarJSGr6kng==` | `fd77c41d41a299d224e36572ee84e734bb53f2c56b3babe78619ec413d56d68a` | Unlicense, `lib/js-polyfills.LICENSE.txt` (`19da4d32…`) |
| `lib/swipe-up.js` | swipe-up 1.2.16 | `https://registry.npmjs.org/swipe-up/-/swipe-up-1.2.16.tgz`; trùng từng byte bản unpkg `swipe-up@1.2.16/dist/swipe-up.js` | `sha512-T/5JdZpNxkDqOfS/KiO1NI4C6X4q4rGLFsGsB59CA/bUVwXQbKSBgtsc9+0DlPgBHiQ1q6hy5uiQRvdlkKEmKw==` | `a97d685311a8a0049b7c83cebdec495a8e7db905a909c8d4b91cbe332e3829b8` | MIT, `lib/swipe-up.LICENSE.txt` (`2aa1fb31…`) |

Đã soát cả hai tệp: không gọi mạng, không gắn handler nội tuyến.
- `polyfill.min.js` dùng `http://example.com` làm gốc khi thử tính năng `URL`; không có yêu cầu nào được gửi.
- `polyfill.min.js` có `eval` (CSP cổng cho phép `'unsafe-eval'`) và polyfill `fetch` viết bằng XHR.

howler không chép: nó chỉ nằm trong comment của vỏ gốc, và mã chỉ dùng `Howl` sau khi kiểm `globalThis.Howl` (vd. `T215/cc-wrap-func.js:415`).

### Ghi nhận, không sửa

Các chỗ dưới đây là mã chết, hoặc chỉ chạy khi profile có khoá mà profile của ta không gửi:
- **`fsc/cmn.js:1574`** (vỏ): `configLinkEnc = '/config-enc-v2.json'`, nhưng `methodGetData` không ai gọi. Trình duyệt sẽ kiểm: 0 yêu cầu tới tệp đó.
- **`T606/GameConfigManager.ts:198-200, 538`**: `teleUrl`, `loginErrorUrl`, `naprutErrorUrl` ghép `api.telegram.org/bot` với một token.
  Ba trường này được gán nhưng không ai đọc; các trường token (`:189-192`) là chuỗi rỗng.
- **`T639/StringUtil.ts:144-153`** (`isDevWebHost`): nhận `localhost`, `127.0.0.1` và `*.stgame.win` (miền dev của chủ cũ).
  Nó chỉ mở các tham số dev (`?profiler=`, `?wscard=`…); trên tên miền cổng không có tác dụng.
- **`T024/ProfilerService.ts:183-184`**: nhánh vá cấu hình dev (URL có `stgame.win`, hoặc đường `/pre/`).
  Nó chỉ tải `cf/<x>.txt` cùng origin, hoặc URL cùng host (`_isTrustedPatchOrigin`) ⇒ không ra bên thứ ba.
  `_transformDevUrl` (`:102-107`) dựng `new URL(_profileUrl)`; từ vá #4 `_profileUrl` là đường tương đối nên nó ném lỗi, `try` của
  `_tryPatchingConfigAndComplete` bắt ⇒ bỏ qua vá dev, client đi tiếp với profile chưa vá (bản gốc tải `cf<x>.csv` từ host profile).
- **Facebook**: nút đăng nhập Facebook mở `www.facebook.com/…/oauth` khi người chơi bấm.
  Chỗ: `LoadingScene.ts:292`, `PopupDangNhap.ts:818`, `PopupDangKy.ts:311`, `HeaderUi.ts:447, 479`.
  Bỏ nút là thay đổi người chơi thấy ⇒ không tự làm (`CLAUDE.md` §7).
- **`T024/FacebookSdk.ts`** không ai khởi tạo.
- **`T000/AnalyticService.ts`** chỉ chạy khi profile có `analyticConfig`.
- **`T024/MIDIService.ts`** vẫn dùng để mã hoá localStorage (`StorageUtil.ts`) ⇒ giữ nguyên.
- **`settings/project.json` `start-scene`**: chỉ đổi tạm sang scene Login (uuid `db3c677f-…`) để Preview mở thẳng màn đăng nhập.
  Trước khi build đã trả lại `"current"` bằng `git checkout`; không commit (lead cổng chốt 12/12).
- **Lỗi editor GUI khi mở dự án**: 4 dòng "Failed to `new X()` under the hood" (`RutThe`, `RutNganH`, `LodeController`,
  `LodeSTController`) và một dòng `'_id' of null`. Tài liệu bàn giao số 05 (điều còn mở, `_TAI_LIEU/ban_giao/` của repo client) §6 đã ghi; build bằng
  dòng lệnh không có các dòng này. Mỗi lần GUI biên dịch lại script (khi cửa sổ được focus) còn ghi thêm "Class already exists" /
  "Failed to new": đó là tiếng ồn của nạp nóng, không phải lỗi của mã.

## Bản build `b29a73f31` — gom mọi vá chờ gói (2026-12-14)

Lead cổng ra lệnh 14/12: build gộp ngay, Go88 trước rồi Hitclub, không chờ vá Live. Bản này gom mọi vá của mục "Các vá trong bản build
này" dưới đây:
- vá 11, 12, 13; 3 vá Trên Dưới; 2 meta thư mục mồ côi; gói vá 2 (V14–V17); C1, C2, C3, C4;
- gói vá 14/12: D, V1, V2, V3, VP-1, VX-2, VX-1, MB1.

Ghi chú:
- Docs đi cùng gói: commit `322babfb` (nhánh `portal/client`).
- Không thêm `IPMaster1` vào `app-config.json`, như bản Hitclub `a4589828e`.
- **Chưa phát hành.** Lead cổng gom bản này với bản Hitclub cùng gói, trình chủ duyệt một lần. Chủ trả lời trực tiếp.

### Kết quả build và trình duyệt (bản build `b29a73f31`, 2026-12-14)

Build bằng dòng lệnh như bản trước (`platform=web-mobile;debug=false;md5Cache=true`), 16:22:04–18:58:54, exit 0.
- Kiểm trước build đạt hết: editor chính hãng (không `repack.json`), cây sạch, `temp/` đã xoá. Khoá `editor-build` của văn phòng chung do
  làn giữ.
- Kiểm sau build đạt:
  - builtin-extensions không đổi; HEAD không đổi; cây sạch;
  - nhật ký 1 036 dòng, "Generating html" đúng 1 lần, 0 dòng `error` / `failed` ngoài các dòng đã biết, 58 gói;
  - 12 308 tệp, 0 dấu `RB_INIT` / `rbInitialization` / `RB1003`;
  - `index.html` không script nội tuyến, 8 `script src` đều có tệp;
  - `app-config.json` ở gốc, không có `IPMaster1`.
- Bảng băm. Lệnh: `cd build/web-mobile && find . -type f -print0 | LC_ALL=C sort -z | xargs -0 sha256sum -b > ../sha256.txt && sha256sum ../sha256.txt`
  ⇒ `d4af0dba0b878947939b195ca92960286efe2c7cf164ba9ec2894fc4977bfc23`. Kiểm lại sau mọi lượt trình duyệt: không đổi.
- `build-info.json`: commit `b29a73f31fbf124d78cd22af43915d9f635fc294`, `dirty` false, `platformCommit` `322babfb…`,
  `enginePatchSha256` `f47e884b2957…` (như bản trước), `sha256Table` như trên.
- So với bản phát hành `41bdc9a86` (bảng `0e8be594…`):
  - 11 250 tệp trùng từng byte, engine trùng;
  - khác nội dung: `index.html`;
  - đổi tên băm: 1 055 tệp cũ thành 1 057 tệp mới, ở config, index và import của mọi bundle;
  - thêm 2 tệp: prefab và ảnh của VX-1 (bundle `resources`).
  - Số tệp đổi (khoảng 1 058) gần ước của C3 (khoảng 985: import JSON, config 63 bundle, settings). Phần dư là các vá khác.

Trình duyệt dưới CSP cổng: máy chủ tĩnh của làn, CSP như `deploy/portal/Caddyfile:37`, `127.0.0.1:8094`, mỗi lượt nạp trang mới.
- Mỗi lượt khởi động:
  - scene `Login` sau 25 s;
  - 0 vi phạm CSP, 0 lỗi trang, 0 promise bị từ chối, 0 WebSocket;
  - 161/161 tài nguyên cùng origin;
  - yêu cầu không 200 duy nhất là `POST /api/user/auth` 404 (máy thử không có backend).
- Các vá chạy đúng trong bản build, bằng cùng kịch bản như Preview (module đọc bằng `window.__require`). Ở màn Login `MiniGameNode` còn
  tắt; phép thử cần popup thì bật nó như sảnh bật.
  - Vá 11:
    - bấm OK của popup đăng nhập ⇒ đúng một `POST /api/user/login` cùng origin, `Content-Type: application/json`, quá hạn 5000 ms;
    - `fb2` không có mà không ném gì; nút OK bật lại.
  - Vá 12: không chơi được ván Liêng ở máy thử; bundle `lieng` có đổi trong bảng băm.
  - Vá 13: Liêng ra `PopupHelpLieng`; Xóc Đĩa MD5 và C5 Roulette ra "Không thể kết nối đến máy chủ. Xin Thử lại!"; Long Tu ra khung tải
    lỗi. 0 lần ném.
  - Trên Dưới, 3 vá:
    - 1500 không `ss` ⇒ về màn đầu;
    - khôi phục ⇒ `mCurrentBet` 10.000, sau 1503 nhãn giữa "10,000";
    - 1 listener khi cửa sổ mở, 0 sau destroy.
  - V14:
    - Volta gửi đúng một `GET /volta/setting?agentId=1` cùng origin, qua CSP, rồi popup lỗi;
    - Sportsbook bị `connect-src` chặn trước khi ra mạng, rồi popup lỗi;
    - không gọi GitHub.
  - V15: hỏi `vgmn_110`, `&jwt=` theo cờ của Tài Xỉu. V16: callback đóng chạy (`vgmn_110`).
  - V17, lượt riêng với `/app-config.json` của trang thêm `"IPMaster1": "/ws/banca"`: `ws://127.0.0.1:8094/ws/banca`; URL tuyệt đối và
    `//…` giữ nguyên.
  - C1: 0 XHR ra ngoài, 0 vi phạm CSP. C2: sảnh 8/8 tên, icon 47/47.
  - C3:
    - tên prefab về tên gốc (`NewLobby`, `PopupUserInfo`);
    - 5/5 clip chạy theo tên gốc. Clip của `ktek_slot_9831` cần nạp `ktek_slot_core` trước, như game nạp.
    - Lúc kịch bản dọn node, engine ném lỗi huỷ node mỗi khung. Giống lượt Preview, do chính kịch bản thử dọn, nên trang được nạp lại
      trước các phép sau.
  - C4: 0 lần ném; `iconVerifyKYC`, `btnRequestKYC` tắt.
  - D:
    - Màn ngang 1560×878: ba game góc 0, ảnh 100 %.
    - Màn dọc (trang 500×844, vùng thấy 720×1215): Mini Poker, Kim Cương, Trên Dưới xoay 90°; ảnh và nút X thấy 100 %.
    - Chạm trong ảnh: vẫn mở. Chạm ngoài ảnh hoặc bấm X: đóng. 0 lần chạm rơi xuống `Canvas`.
    - Khoá FAQ của Trên Dưới chuyển sang FAQ, không mở ảnh.
  - V1: 6/6 ca; ván đứng chỉ mở vòng mới khi `nR` true.
  - V2:
    - 11 game (1, 2, 11, 4, 8, 18, 5, 6, 7, 15, 9) không còn ô mật khẩu, bấm OK không hỏi.
    - Đối chứng bật lại ô rồi bấm OK: hỏi lại ở 1, 2, 11, 4, 8, 18. Năm game kia không hỏi vì `btnOKPress` sẵn bỏ qua gid 9, 6, 5, 7, 15
      (`T631/TaoBanViewController.ts:125-126`).
  - V3: "Không đúng lượt" hiện. VP-1: `isClick` false sau lời từ chối, popup vẫn hiện.
  - VX-2: dòng không hũ hiện mức 1K và tiền vào 20K; dòng có `jpa` ẩn mức.
  - VX-1:
    - `PopupHelpXocDia` mở với khung `luatCHoiXocDia` 1195×668, texture đúng uuid mới; ảnh và nút X thấy 100 % ở 1560×878.
    - Chạm giữa ảnh: vẫn mở. Bấm X: đóng. Chạm ngoài ảnh (80, 60): đóng. 0 lần chạm rơi xuống `Canvas`.
    - Khoá FAQ dưới `XOCDIA` hay `xocDia`: chuyển sang FAQ, không mở ảnh.
  - MB1: A-5 đồng chất 549, 2-6 550, 9-K 557, 10-A 558. Chi giữa A-5 với chi đầu 9-K: không lủng; đảo hai chi: "Binh lủng".
- Đối chứng cho gói sau, trên chính bản build này (chưa vá):
  - Liêng: ba bàn của [`../SO-LUAT-NHOM-A.md`](../SO-LUAT-NHOM-A.md) §14.3 cho mức Tố trên cùng 9.800 / 4.900 / 4.400, đúng cột "Trần
    popup Go88";
  - Xì Tố: `isClick` còn true sau lời từ chối; vào lại đúng lượt mình thì nút giữ trạng thái mặc định.
- Ảnh chụp trong bản build, trên máy làm việc: `H:\clients\_anh-preview\b29a73f31\`.

### Các vá trong bản build này (chờ gói tới 14/12)

Chủ chốt 13/12: Hitclub build trước (bản build `a4589828e`, `../hitclub/VA-CLIENT.md`), Go88 dồn sang lần build sau.

- **Vá 11 — bỏ `fb2` ở nút đăng nhập và hai bộ HTTP** (lead cổng duyệt 13/12). Sửa lỗi của vá 3 (mục "Lỗi của vá 3").
  Commit `93862f27b` trên `portal/go88-m1`, sau commit giao `41bdc9a86` (theo lead). Preview đạt 13/12 (dòng "Kiểm bằng Preview" dưới); vào lần build gộp kế.
  Cùng vá với Hitclub `d647d3f42` (`../hitclub/VA-CLIENT.md`, vá 11). Tĩnh, đã làm: biên dịch TS 4 tệp 0 lỗi; không CR, không BOM;
  `fb2.getXMLHttpRequest` còn 0 lần; mọi chỗ dùng `fb2` còn lại đều có kiểm `typeof fb2` (trực tiếp, hoặc qua `_vlogShouldLog` ở `T020/WebSocketConnecter.ts:16-18`).
  - `T619/PopupDangNhap.ts:482`, `T606/GameHTTPManager.ts:178`, `T713/TaGameHTTPManager.ts:186`: `fb2.getXMLHttpRequest()` →
    `cc.loader.getXMLHttpRequest()`.
  - Lệnh đăng nhập giữ hai điều `fb2` từng làm: `Content-Type: application/json` (hợp đồng
    [`HOP-DONG-DANG-NHAP.md`](HOP-DONG-DANG-NHAP.md) mục 2.1) và quá hạn 5 s.
  - `T606/GameConfigManager.ts:1281`: thêm điều kiện `"undefined" != typeof fb2`.
  - Kiểm bằng Preview: bấm OK ⇒ đúng một `POST /api/user/login` cùng host, có `Content-Type: application/json`, quá hạn 5000 ms;
    không `ReferenceError`; nút OK bật lại. Gọi thử `sendPostHttpRequestUseFb` (đường của `LoyaltyService:92` và `RutNganH:281`).
    Preview không nạp vỏ, nên phải đặt `window.dkm = ""` trước khi tải để thay `lib/boot.js:6`.
  - Kết quả Preview 13/12 (editor 2.4.15, proxy cùng host): đúng một `POST /api/user/login`, `Content-Type: application/json`,
    quá hạn 5000 ms, server giả trả 404. `fb2` là `undefined` mà không ném gì; nút OK bật lại sau 8 s; 0 lỗi, 0 promise bị từ chối.
- **Vá 12 — nhãn Q-K-A ở Liêng** (lead cổng giao 13/12; không build riêng vì vá này). Commit `77e88730c` trên `portal/go88-m1`.
  - Lỗi: ở Liêng client giữ A = 1 (`T604/GameCardSprite.ts:131-141`). Khối chấm của `flipAllCard`
    (`subgames/lieng/scripts/T585/LiengController.ts:737-768`) vì vậy nhận A-2-3 là Liêng nhưng chấm Q-K-A là "1 điểm". Server
    (luật Sunwin, `Hand.cs:143-151`) chấm Q-K-A là Liêng cao nhất. Người cầm Q-K-A thấy "1 điểm" lúc lật, rồi "Liêng" lúc kết ván.
  - Quyết định của chủ từ hệ cũ, 2026-09-22: "A đứng cả hai đầu", và phải vá client (`_ke-thua/tai-lieu-cu/GO88-LIENG-HOP-DONG.md`
    §10.7, §10.8). Nguồn so luật: `SO-LUAT-NHOM-A.md` §14.1 và §7, hiện trên nhánh `portal/rules-a`.
  - Vá: `LiengController.ts:759-761`. Ba mặt khác nhau, sắp xếp ra `[1, 12, 13]`, cũng là Liêng (11).
  - Kiểm bằng máy đo `tools/lieng-diff/go88-labels.mjs` (nhánh `portal/rules-a`, commit `2bf76c7b`; máy chỉ đọc client). Máy cắt
    nguyên `decodeCard` và khối chấm ra khỏi mã client, chạy trên 22.100 bộ ba lá × 6 thứ tự, rồi so với corpus nhãn của server.
    Lệnh: `node tools/lieng-diff/go88-labels.mjs --assets H:/clients/go88-m1/assets --expect 0`.
    - Trước vá (`93862f27b`): 64 bộ khác, cả 64 là A-Q-K (client "1", server Liêng).
    - Sau vá: 0 bộ khác. Nhãn "1" giảm từ 2.144 xuống 2.080 bộ, Liêng tăng từ 704 lên 768 bộ.
    - Đột biến trên bản chép (`13` thành `14` ở nhánh mới): lại 64 bộ, máy đỏ với `--expect 0`.
    - Biên dịch TS 0 lỗi; không CR, không BOM.
  - Cùng vá với Hitclub (`../hitclub/VA-CLIENT.md`, vá 12). Preview không chơi được ván Liêng (cần server game), nên phép kiểm là
    máy đo ở trên. Vào lần build gộp kế.
- **Vá 13 — nút luật chơi ra popup lỗi của client, không ném `TypeError`** (lead cổng duyệt 13/12: chỉ đổi đường lỗi).
  Commit `bc61cb259` và `82443d1c3` trên `portal/go88-m1`.
  - Lỗi:
    - `popupFAQRemoteConfig` mặc định là `null` (`T606/GameConfigManager.ts:374`). Nó chỉ được gán khi profile có khoá này (`:1254-1255`).
    - Profile không có khoá ⇒ bấm nút luật chơi ném `TypeError` ("reading 'XOCDIA'", "reading 'LIENG'"), không hiện popup nào.
    - Có khoá rỗng `{}` thì Xóc Đĩa 9 vẫn ném `TypeError` ("setting 'parent'"). Build không có prefab luật Xóc Đĩa, nên `loadRes`
      trả `undefined`, mà mã chỉ kiểm `null`.
    - Đo trên bản build Hitclub `d647d3f42` trước vá (cùng mã).
  - Ba chỗ lead duyệt:
    - `T641/CommonPrefabsManager.ts:671-675` (`showPopupHelpImage`) và `:1978-1980` (`showPopupFAQRemote`): đọc
      `(popupFAQRemoteConfig || {})[id]`.
    - `:814`, callback `loadRes` của prefab luật: `!o` thay `null === o`. Thiếu prefab thì hiện popup có sẵn của client
      "Không thể kết nối đến máy chủ. Xin Thử lại!".
  - Hai chỗ làn thêm khi quét, cùng hình dạng (báo lead):
    - `T067/C5GameAdapter.ts:551-553` (`showGuide`, luật các game C5): cùng phép đọc có guard.
    - `T616/PopupFAQRemote.ts:102-111` (`show`): game không có mục thì hiện ngay khung "tải lỗi" của chính popup.
    - Vì sao cần chỗ thứ hai: `createButtonClickable` và `setPageUI` đọc `this.config` trước phép kiểm có sẵn, và nút luật của
      Long Tu mở popup này thẳng, không qua `CommonPrefabsManager`.
    - Commit `82443d1c3` là phần trả sớm ở `show`. Guard ở `:105` một mình không đủ: Preview vẫn ném `TypeError`
      ("reading 'openLinksAction'") rồi trang tự tải lại.
  - Không vá, vì khác hình dạng:
    - `T085/LiveStreamViewController.ts:358, :375` đọc `popupFAQRemoteConfig.url`, chỉ khi `configLive` có ảnh nền riêng.
    - Profile tạm của lead có `"popupFAQRemoteConfig": {}` (`c168b0b9` trên `portal/hitgo-stack`). Khi đó hai dòng này chỉ ra URL
      hỏng, không ném.
    - `PopupFAQRemote.ts:152` chỉ chạy khi đã có `this.config`.
  - Kiểm bằng Preview 13/12 (editor 2.4.15, proxy cùng host, `window.dkm = ""`), hai lượt: profile không có khoá, và profile có
    `"popupFAQRemoteConfig": {}`. Hai lượt ra giống nhau:
    - `showPopupHelpImage(9)` (Xóc Đĩa 9): popup "Không thể kết nối đến máy chủ. Xin Thử lại!".
    - `showPopupHelpImage(5)` (Liêng): `PopupHelpLieng`, vì prefab này có trong build.
    - `showPopupFAQRemote('xocDia', 1)` (Xóc Đĩa MD5): popup "Không thể kết nối…".
    - `C5GameAdapter.getInstance().showGuide(Roulette)`: popup "Không thể kết nối…".
    - Long Tu (`loadRes('PopupFAQ/PopupFAQRemote')`, `setGameID('longtu', 0)`, `show()`): khung tải lỗi của popup, chữ
      "Đã có lỗi xảy ra, xin vui lòng thử lại sau!".
    - 0 lần ném, 0 lỗi mới, trang không tải lại.
    - Giới hạn: ở màn Login, `MiniGameNode` còn tắt. Popup được tạo và bật dưới `MiniGameNode/PopupNode` nhưng không hiện trên màn.
      Phép kiểm chứng minh đường mã (không ném, chọn đúng popup), không chứng minh hình. Chưa thử trong sảnh: cần đăng nhập, chờ REST 2.1.
  - Tĩnh: biên dịch TS 3 tệp 0 lỗi; không CR, không BOM; còn 0 chỗ đọc `popupFAQRemoteConfig[` không guard.
  - Vá không đổi nội dung luật. Xóc Đĩa nên hiện luật gì là câu hỏi A17 cho chủ.
  - Cùng vá với Hitclub (`../hitclub/VA-CLIENT.md`, vá 13). Vào lần build gộp kế.
- **2 meta thư mục còn lại**: `assets/c6-resources/c6-aztec.meta` và `assets/c6-resources.meta`.
  - Trên máy làn, `c6-resources/c6-aztec/` còn là thư mục rỗng nên editor không dời hai meta này.
  - Checkout mới không có thư mục rỗng ⇒ editor sẽ dời chúng ở hai lần mở kế, và cây lại bẩn.
  - Đã xoá 13/12, commit `2aa5a4eb0` trên `portal/go88-m1`: hai meta (uuid của chúng không tệp nào nhắc tới) cùng hai thư mục rỗng.
    Hitclub đã xoá trọn chuỗi ở `bba0a25d4`.
  - Kiểm tĩnh sau commit, cả hai client: 0 meta nào thiếu tài nguyên (Go88: 25.092 meta được git theo dõi); 0 thư mục thiếu meta;
    0 thư mục rỗng. Lần mở editor kế (lượt build gộp) phải ra 0 dòng "Backup unused meta file" và cây sạch.
- **Profile hỏng thì màn Login đứng im** (ghi nhận, không phải lỗi của vá):
  - Sau 3 lần thử, client đứng ở màn Login không có nút và không báo gì.
  - Bản gốc cũng không báo: treo ở màn tải, hoặc gọi đúng hàm lỗi này.
  - Thêm popup "không tải được" là thay đổi người chơi thấy ⇒ chỉ đề xuất, không tự làm (`CLAUDE.md` §7).

- **Bắn Cá thiếu `IPMaster1`**: vá 2 bỏ `IPMaster1` khỏi `appConfig`, nhưng Bắn Cá đọc ô này từ `getConfig()`
  (`subgames/ktek_fish_1999/scripts/T217/gfMainController.js:91`; tên khoá ở `T231/gfBaseConfig.js:25`), rồi dùng ở `:654`
  (`connectMaster` → `T236/gfNetworkParser.js:298`). Mở Bắn Cá sẽ không có máy chủ để nối. Lead cổng chốt 13/12: không chặn mốc 1,
  xử ở Pha 3. Phía client đã làm ở V17 (gói vá 2, dưới): cổng chỉ cần thêm `"IPMaster1": "/ws/banca"` vào `/app-config.json`.
- **Nền của nhánh**: bản build này dựng trên `943b859c0`. Giao xong mới chuyển `portal/go88` lên `e50fabe2a` của đội dịch ngược
  (commit này chỉ sửa một câu trong tài liệu bàn giao số 00 của repo client, không chạm mã). Lead cổng đồng ý 13/12.
  - Đã chuyển 13/12: `portal/go88` (thư mục làm việc `H:/clients/go88`) tiến thẳng lên `e50fabe2a`, lấy từ kho gốc của đội dịch ngược.
  - `portal/go88-m1` giữ nền `943b859c0`, không rebase. Phần khác nhau chỉ là tài liệu, không vào bản build.
- **Trên Dưới, 3 vá** (lead cổng giao 13/12, duyệt kết quả 13/12; nguồn [`HOP-DONG-TREN-DUOI.md`](HOP-DONG-TREN-DUOI.md) §4.2, §4.3,
  plan [`THIET-KE-SOCKET-MINI.md`](THIET-KE-SOCKET-MINI.md) §3.4). Mỗi vá một commit trên `portal/go88-m1`: `abf017995`, `802062ef7`,
  `009f2bd0e`. Cả ba ở `T088/CaoThapGame.ts` (CTG). Dòng ghi dưới đây là dòng sau vá.
  1. `resInfoGame` (`:518-523`): nhận 1500 không có `ss` thì gọi `resetAll()`, như Sunwin (`TrenDuoiGameView.ts:384`). Phiên đã hết mà
     client gửi lệnh cũ thì server trả 1500 không có `ss`; trước vá, client giữ lá quay mãi. Chủ duyệt 13/12.
  2. Nghe `WS_MINIGAME_LOGIN_SUCCESS` rồi gửi lại 1500, theo khuôn `T126/KenoController.ts:173, 1072-1076`: đăng ký ở `onLoad`
     (`:136-138`), gỡ ở `onDestroy` (`:150`), gửi ở `onMiniLoggedIn` (`:152-159`) khi node cửa sổ còn bật.
     - Lý do: server gắn watch theo socket ⇒ socket mini mới không nhận 1502, 1503, 1504 cho tới khi client gửi một lệnh. Cùng việc với vá
       #21 của Sunwin (commit `c262a413` của repo client Sunwin); sửa kỹ thuật theo `CLAUDE.md` §7.
     - Khác plan (lead đồng ý): chỉ CTG nghe, `T088/CaoThapMinigameNode.ts` (CTN) không nghe. Cả hai cùng nghe thì mỗi lần nối lại gửi
       hai 1500. CTG sống đúng bằng thời gian cửa sổ mở, vì CTN destroy nó khi đóng.
  3. Khôi phục phiên thì đặt luôn `mCurrentBet = ss.b` (`:498-500`). Trước vá, `resInfoGame` đổi toggle mức cược mà không đổi
     `mCurrentBet` ⇒ lượt PLAY kế có thể cược mức cũ trong khi toggle hiện mức đã khôi phục. Sửa lỗi client.
  - Kiểm bằng khung bơm thẳng vào `CaoThapGame.onReceiveMessageMiniGame` (không cần server):
    - Gắn prefab `MiniG/CaoThapGame` vào `Canvas`: ở màn Login, `MiniGameNode` còn tắt nên con của nó không chạy `onLoad`.
    - Trạng thái PLAY và đoán đặt đúng như `reqStartGame`, `reqStartNewTurn` làm, chỉ bỏ lệnh gửi. Ở Preview, `sendData` của
      `UpDownRequestHandle` được thay bằng bộ đếm lệnh.
    - Bản build Hitclub `d647d3f42` (chưa vá, cùng mã) cho thấy cả ba lỗi. Đang cuộn mà nhận 1500 không `ss` ⇒ vẫn cuộn, PLAY ẩn,
      `mIsPlaying` vẫn true. Khôi phục với `ss.b` = 10.000 ⇒ toggle 10K nhưng `mCurrentBet` 1.000, và sau 1503 nhãn giữa hiện "1,000".
      Không có listener nào. 0 lỗi.
    - Preview Go88 (đã vá):
      - 1500 không `ss` ⇒ hết cuộn, PLAY hiện, chữ "Nhấn BẮT ĐẦU để chơi.".
      - Khôi phục ⇒ `mCurrentBet` 10.000; sau 1503 nhãn giữa "10,000".
      - 1 listener. Gửi đúng một 1500 khi cửa sổ mở, 0 khi node tắt, 0 listener và 0 lần gửi sau destroy.
      - 0 lỗi, 0 promise bị từ chối.
    - Biên dịch TS 0 lỗi; không CR, không BOM. Nhật ký editor chỉ có lỗi đã biết, cộng một dòng của chính editor
      (`stashScene`: Preview mở khi editor chưa mở scene nào).
  - Vào lần build gộp kế.
- **Gói vá 2 (V14–V17)** (lead cổng duyệt 13/12, để chờ gói; mỗi vá một commit trên `portal/go88-m1`). Một kịch bản kiểm chạy được cả
  trên bản build lẫn Preview: chạy trên bản phát hành `41bdc9a86` (chưa vá) để thấy lỗi cũ, rồi chạy trên Preview đã vá. Chạy qua proxy
  cùng host 127.0.0.1, không qua `localhost`, vì `loadConfigAsync.js` bỏ qua `/app-config.json` khi host là `localhost`. Mọi yêu cầu
  HTTP của Volta/Sportsbook đi qua một XHR giả: nó ghi URL rồi trả 404, nên không yêu cầu nào ra khỏi trang.
  - **V14 — Volta và Sportsbook bỏ nhánh GitHub của chủ cũ; Volta lấy setting cùng origin.** Commit `e10835b3b`.
    - Hành vi gốc:
      - Volta: `T768/VoConfigManager.ts` lấy setting từ nhà cung cấp (`gali.sb21.net/volta/setting` ở prod, `gali-stg.sportb2.com` ở môi trường khác).
        `T765/VoLoginScene.ts` đọc một URL lưu trong localStorage (`akisdgajkhsgdvmjahsgdk2==`) đè lên URL đó. Gọi setting lỗi thì tải tệp
        URL dự phòng trên `raw.githubusercontent.com` của chủ cũ và lưu URL mới vào cùng khoá, dùng cho mọi lần mở sau.
      - Sportsbook: cùng khuôn, `T711/SbConfigManager.ts`, `T707/SbLoginScene.ts`, khoá `key_sdjfbhskdjfnng==`.
    - Vá:
      - `VoConfigManager.ts`: `urlGitHub = ""`. `initDefault` (`:54-59`) gán `urlSetting = "/volta/setting?agentId=" + GetAgentID()` ở mọi môi trường.
        Bỏ hai URL oauth của nhà cung cấp vì là mã chết: `VoGameHTTPManager.checkTokenExprite()` luôn trả false, `requestNewAccessToken` rỗng.
      - `VoLoginScene.ts`: `getProfiler` (`:101-109`) không đọc khoá cũ nữa. `onGetProfilerError` (`:114-119`) gọi thẳng popup lỗi có sẵn của client
        "Không thể kết nối tới máy chủ!".
      - `SbConfigManager.ts`: `urlGitHub = ""`, giữ URL setting. `SbLoginScene.ts`: `getProfiler` không đọc khoá cũ; `onGetProfilerError`
        gọi thẳng popup lỗi. Bản gốc còn kiểm môi trường "stag" trước nhánh GitHub; nhánh này bỏ cùng.
    - Backend: route `/volta/setting` không đọc `agentId` (`backend/src/Platform.GameHost/Games/Volta/Classic/VoltaClassicRoutes.cs:57-60`).
      Client vẫn gửi `?agentId=1` như bản gốc.
    - **Sportsbook vẫn gọi nhà cung cấp tới khi có plan Sportsbook**: `gali.sb21.net/setting` ở prod, `gali-stg.sportb2.com/setting` ở môi trường khác
      (`SbConfigManager.ts:95`). Plan Sportsbook có sẵn một lối không cần sửa mã: profile có `sbConfig.urlSetting` thì client dùng URL đó
      (`T606/GameConfigManager.ts:1098` → `SbConfigStore` → `SbConfigManager.ts:95`).
    - **C-4 (Pha 3 lượt 0, 15/12): đường SbLogin có thật khi `configLobby` rỗng; giữ V14 theo quyết định lead cổng 15/12; e2e ghim vi phạm
      này.** Profile cổng gửi `configLobby {}` (khoá `configLobby` trong `backend/src/Platform.Api/Dialects/SimmsJson/SimmsJsonProfile.cs`), nên sảnh dùng danh
      sách đóng gói: ô `sbt_1004` (`SbLogin`) ở `assets/_frompack/configLobby.json:803`. `sbConfig` null ⇒ sảnh nạp thẳng `SbLogin`
      (`T589/LobbyGameLaunchHandler.ts:161-186`) ⇒ đúng một `GET https://gali.sb21.net/setting?agentId=1` (`SbConfigManager.ts:95`), CSP
      `connect-src` chặn, rồi popup lỗi [ĐO trên bản build `b29a73f31`]. Không vá: yêu cầu không rời trình duyệt, người chơi thấy cùng popup,
      và lối `sbConfig.urlSetting` cho plan Sportsbook vẫn còn. Probe CSP ở e2e mỗi lần build đòi đúng vi phạm này: một mục, host
      `gali.sb21.net`, đường `/setting`, trong cảnh `SbLogin`; thiếu nó hay có thêm bất kỳ vi phạm / yêu cầu ra ngoài origin nào ⇒ ĐỎ.
    - CSP sạch: kiểm ở e2e của lần build gộp, vì Preview không chạy sau CSP cổng.
    - Kiểm (gọi `getProfiler` trên một đối tượng `VoLoginScene`/`SbLoginScene`, hai lượt: chưa lưu gì, và lưu sẵn URL cũ dưới khoá cũ):
      - Bản phát hành `41bdc9a86` (chưa vá): Volta gọi `https://gali.sb21.net/volta/setting?agentId=1`, lỗi thì gọi tệp trên
        `raw.githubusercontent.com`. Có URL cũ lưu sẵn thì gọi URL cũ thay cho URL setting. Sportsbook y hệt (`gali.sb21.net/setting`,
        rồi GitHub). Lượt nào cũng kết thúc bằng popup lỗi.
      - Preview đã vá, trên cả trang http lẫn https:
        - Volta gửi đúng một `GET /volta/setting?agentId=1` (cùng origin) ở cả hai lượt. Không gọi GitHub, không đọc URL cũ lưu sẵn,
          rồi hiện đúng một popup lỗi.
        - Sportsbook gửi đúng một `GET https://gali.sb21.net/setting?agentId=1` ở cả hai lượt (URL giữ có chủ ý), không gọi GitHub,
          một popup lỗi. `urlGitHub` của cả hai rỗng.
      - Còn trong Sportsbook, để cho plan Sportsbook:
        - `T695/SbEventJPConfig.ts:4-7`: jackpot trên `sportb2.com`.
        - `subgames/sportsbook/scripts/T707/SbG1Scene.ts:17`: cấu hình trên `raw.githubusercontent.com` của một tài khoản khác. Đây là
          scene vào riêng; sảnh không đi qua nó vì sảnh vào thẳng `SbLogin` (`T063/GameDefine.ts:110`) [ĐO]. Không lời gọi `loadScene` nào
          nhắc tên nó; chỉ có ánh xạ scene → bundle ở `_bundle/GameBundleConfig.ts:64`. Vậy nó chỉ vào được nếu sảnh do server phát liệt kê
          tên scene này, mà sảnh do ta phát. Lệnh đo, cả hai client:
          `git grep -n "SbG1Scene" HEAD -- 'assets/*.ts' 'assets/*.js'` ⇒ chỉ `GameBundleConfig.ts:64` và chính tệp `SbG1Scene.ts`.
  - **V15 — TX Live hỏi cờ sub-protocol của chính Tài Xỉu.** Commit `1ed04a46f`. `T099/TXLiveController.ts:1239` (`getLiveUrl`) hỏi
    `isSubProtocol(GAMEID.XOCDIA_LIVESTREAM)`; vá đổi thành `TAIXIU_LIVESTREAM`. Cờ này quyết định URL video có `&jwt=` hay không.
    - Kiểm: đặt cờ khác nhau cho hai gid (TX bật và XĐ tắt, rồi ngược lại), rồi gọi `getLiveUrl` trên một đối tượng `TXLiveController`.
    - Bản phát hành: cả hai lần đều hỏi `vgmn_109` (Xóc Đĩa), nên `&jwt=` theo cờ của Xóc Đĩa.
    - Preview đã vá (http và https): cả hai lần đều hỏi `vgmn_110` (Tài Xỉu). `&jwt=` có mặt khi cờ TX bật, vắng khi cờ TX tắt.
  - **V16 — socket Live đóng thì báo cho màn Live (chỉ Go88).** Commit `98423b19c`. Trong `T642/WSLiveGamesHandle.ts` (`connectWS`), Go88 gán
    `onclose` là một hàm trả về callback mà không chạy nó. Vá chạy callback cho từng gid đã vào socket, như `T643/WSLiveGamesHandle.ts` của Hitclub.
    - Callback làm gì: nó là `onWSLiveClose` của màn Live, chỉ đổi cờ và luồng video, không mở popup, không gửi lệnh, không tự nối lại.
      `TXLive`/`XDLive` đặt `noNhanMess = false`. `GameLiveBaseScene` dựng lại luồng video, đặt `isGameUnsubscribing`/`isGameDisconnect`.
      `TXST`/`XDLiveV2` đặt `noNhanMess = true` và dựng lại luồng. `PopupIdolLive`/`PopupWarningPhishing` dựng lại luồng, đặt `disConnected`.
      `TabIdolLive` không làm gì.
    - Callback chỉ chạy cho gid đã đăng nhập vào socket (`gameIDs` được gán trong `onLoginSuccess`). Socket bị từ chối ngay (vd. trước Pha 2,
      khi cổng chưa có `/ws/*`) thì không có gid nào, nên callback không chạy cho màn nào.
    - Nối lại do `T642/WSHandlerBase.ts` lo, không đổi: `connectWS` đặt chờ 5 s (`:523-525`). Mỗi lần đóng, khoảng chờ tăng 2 s, tối đa 15 s
      (`onWSClose`, `:345-370`; `update`, `:75-85`). Không nối lại ở màn Login, khi chưa có token, hay sau khi đăng xuất. Vì vậy socket Live
      đóng không làm client nối lại dồn dập.
    - Kiểm: `connectWS` với một socket chết (`ws://127.0.0.1:1/…`, trình duyệt từ chối ngay). Rồi giả một gid đã vào socket, như
      `onLoginSuccess` làm, và gọi `onWSClose`.
    - Bản phát hành `41bdc9a86`: callback không chạy, kể cả khi gid đã vào socket.
    - Preview đã vá (http và https): socket bị từ chối khi chưa có gid ⇒ callback không chạy. Có gid ⇒ callback chạy đúng một lần với
      `vgmn_110`. Trong 8 s sau đó chỉ có đúng một lần mở socket (lần đầu), vì ở màn Login client không nối lại.
    - Đối chứng, bản phát hành Hitclub `d647d3f42`: callback chạy với `vgmn_110`, như Go88 sau vá.
  - **V17 — Bắn Cá nối socket theo `IPMaster1` tương đối (phương án B).** Commit `05420e26a`.
    - `assets/subgames/ktek_fish_1999/scripts/T236/gfNetworkParser.js:296-305` (`connect`), ngay trước `new WebSocket`: host bắt đầu bằng một
      dấu "/" là đường dẫn trên host của trang. Trang https thì nối `wss://`, trang http thì `ws://`. URL tuyệt đối giữ nguyên, kể cả `Server`
      trong khung 1006 (server ta gửi `wss://{Host}/ws/banca`). Áp cho cả lần nối lại, vì nối lại cũng đi qua `connect`.
    - Cổng phải thêm `"IPMaster1": "/ws/banca"` vào `/app-config.json`. Bắn Cá đọc ô này qua `loadConfigAsync.getConfig()`
      (`T217/gfMainController.js:91`, tên khoá ở `T231/gfBaseConfig.js:25`).
    - Không dựa vào việc trình duyệt mới tự hiểu URL WebSocket tương đối: WebView cũ ném `SyntaxError` với `/ws/banca`.
    - Cấu hình đã dùng để kiểm: `/app-config.json` của trang. Máy chủ thử phục vụ vỏ
      `build-templates/web-mobile/app-config.json` thêm `"IPMaster1": "/ws/banca"`. `loadConfigAsync` đọc đúng tệp này: `IS_FINISHED_REMOTE` là
      true; localStorage không có `enviroment` (không phải test/staging, nên không đọc `appConfig-debug`); host là 127.0.0.1, không phải
      `localhost`. `getConfig().IPMaster1` ra `/ws/banca`.
    - Kiểm: dựng `NetworkSocket` (`gfNetworkParser.socketClass`) với host lấy từ `getConfig()[IPMasterName]`, như `initToken` làm.
      Một WebSocket giả ghi lại URL.
    - Bản phát hành: `new WebSocket("/ws/banca", …)`, nguyên đường dẫn.
    - Preview đã vá:
      - Trang `http://127.0.0.1:8198` ⇒ `ws://127.0.0.1:8198/ws/banca`.
      - Trang `https://127.0.0.1:8199` (chứng chỉ tự ký) ⇒ `wss://127.0.0.1:8199/ws/banca`.
      - `wss://…` và `ws://…` tuyệt đối, cùng `//…`, giữ nguyên ở cả hai trang.
    - Chưa nối thật tới `/ws/banca`: Preview không có server Bắn Cá. Việc này thuộc e2e của lần build gộp.
  - Chung mọi lượt kiểm:
    - Mọi yêu cầu cùng host. Bảng sha256 của hai bản phát hành kiểm lại sau lượt đọc: không đổi.
    - 0 lỗi mới trong lúc chạy kịch bản. Console chỉ có các lỗi lúc Preview khởi tạo, đã có ở các lượt trước (`RutThe`, `RutNganH`,
      `LodeController`, `LodeSTController`).
    - Hai lượt editor đều ra 0 dòng "Backup unused meta file", builtin-extensions không đổi, cây sạch.
  - Tĩnh, cả bốn vá: biên dịch TS 0 lỗi (V17 là tệp JS); không CR, không BOM. Trong bốn tệp V14 chỉ còn đúng một host nhà cung cấp:
    URL setting của Sportsbook (cố ý giữ). Cùng vá với Hitclub (`../hitclub/VA-CLIENT.md`, trừ V16). Vào lần build gộp kế.
- **C1 và C2 — hai lỗi sau đăng nhập** (lead cổng duyệt 14/12). E2e B6 của làn Phương ngữ bắt được cả hai trên Hitclub `a4589828e`;
  Go88 có cùng mã, cùng tệp. Gốc ở client, không ở dữ liệu server. Cùng vá với Hitclub (`../hitclub/VA-CLIENT.md`, mục C1, C2).
  - **C1, tắt chợ P2P của chủ cũ** (loại "sửa thẳng", CLAUDE.md §7), commit `19850d2c8` trên `portal/go88-m1`:
    - Lỗi: sau mỗi lần đăng nhập, sảnh hỏi `hit-exchange.sgame.us` hai giao dịch P2P gần nhất, và CSP cổng chặn. Đường gọi:
      `T589/LobbyViewController.ts:975` → `T589/LobbyPopupHandler.ts:93-97` → `T716/TaGameUtils.ts:10-30` →
      `TaDataService.getTransactionListDefault`. Đóng `T636/PopupRut.ts` cũng gọi hàm nhắc này (:298).
    - Không có chỗ nào trên cổng để trỏ về. Màn chợ không có trong client: `TaMainScene`, `TaLogin`, `TaLoadingPortrait` không có tệp
      `.fire`. Backend cũng không có API cho nó.
    - Sửa `T607/RMCTradingAppConfig.ts`:
      - `isShowReminderWithdraw` mặc định `false` (:70);
      - 24 URL trong `domains` thành `""`, giữ khoá (:6-31): 22 https và 1 ws tới `hit-exchange.sgame.us`, 1 tới `web.hitclub.fun`.
    - Các lối gọi còn lại rơi vào nhánh "không có URL" sẵn có của client (c90011). Riêng guard dạng `x && x.length || null == cb`, khi
      không có callback, gửi tới `""`, tức chính trang.
    - Profile vẫn ghi đè được `tradingApp`, vì phép trộn là nông (:73-76).
    - Người chơi không thấy khác: popup nhắc chỉ hiện khi có lệnh rút P2P đang treo, mà ở đây không thể có.
  - **C2, sảnh tìm prefab theo tên gốc** (lỗi của bản dịch ngược), commit `7f529b1e7`:
    - Lỗi: đội dịch ngược đặt tên các prefab trong `_frompack` là `<tên>_<8 ký tự đầu uuid>`. Cocos 2.4 lấy tên asset từ tên tệp, nên
      `mapPrefabLobby` giữ khoá `"Icoline_e2d28446"`, trong khi sảnh hỏi `"Icoline"`.
    - Hệ quả 1: `sortTab` ném "Cannot set properties of null (setting 'y')" ở dòng "line" đầu tiên (:721).
    - Hệ quả 2: `initGameIcons` (:335, tra ở :343) không tạo icon nào, vì `map.get(nodeType)` ra null với mọi loại ô.
    - Sửa `initMaps` (:296, khoá ở :302-312): khoá mỗi prefab bằng tên bỏ hậu tố, chỉ khi hậu tố đúng bằng `_uuid[:8]` của chính
      asset. Tên gốc tình cờ kết thúc bằng `_<8 hex>` không bị cắt; tệp đổi lại tên gốc vẫn chạy.
    - `_uuid` đọc được lúc chạy, cả ở Preview lẫn bản build. 18 tên gốc sau khi cắt không trùng nhau.
  - Kiểm bằng Preview (14/12, Go88 `7f529b1e7`), trang `http://127.0.0.1:8198`, CSP `connect-src` của cổng:
    - C1:
      - cấu hình đọc được: `isShowReminderWithdraw` false; 24 khoá `domains`, 0 khoá có giá trị;
      - gọi hàm nhắc như sảnh: 0 XHR; ép cờ bật: vẫn 0 XHR;
      - `getTransactionListDefault` có callback lỗi ⇒ nhánh c90011 "Không lấy được URL từ config", 0 XHR;
      - `getOrders` không callback ⇒ đúng một `GET ""`, tới `http://127.0.0.1:8198`, tức cùng origin; 0 lỗi mới;
      - 0 vi phạm CSP.
    - C2: dựng `NewLobby` mà không gắn vào scene, rồi chạy `initMaps` + `initGameIcons` thật:
      - `get` của `Icoline`, `Empty`, `NodeSpine`, `NodeSpineMini`, `NodeSpriteLarge`, `NodeSpriteMini`, `ToggleFavoriteGame`,
        `NewMiniGameJackPot` đều có;
      - `instantiate(Icoline).y = -250` không ném lỗi;
      - icon: 47/47 mục `lobbyInfo` đóng gói.
    - 0 lỗi, 0 rejection trong lúc chạy kịch bản.
    - Lượt editor: 0 dòng "Backup unused meta file", builtin-extensions không đổi, cây sạch. Log có thêm `stashScene … 'name' of null`:
      lỗi nội bộ của editor (`app.asar`, lúc Preview xin scene), không phải mã dự án.
  - Đối chứng (thay đột biến): chạy cùng kịch bản trên bản phát hành chưa vá `41bdc9a86`, dưới CSP đầy đủ của cổng:
    - C1: hàm nhắc gửi `https://hit-exchange.sgame.us/exchange/api/v1/transaction?page=0&limit=2`; 4 vi phạm `connect-src`.
    - C2: cả 8 tên ra null; đúng câu lỗi "Cannot set properties of null (setting 'y')"; 0/47 icon. Sảnh của bản phát hành không có
      icon game nào.
  - Tĩnh: biên dịch TS 2 tệp 0 lỗi; không CR, không BOM. Host bên thứ ba trong mã: 66 ⇒ 64 (bớt `hit-exchange.sgame.us`,
    `web.hitclub.fun`; đếm thô bằng lệnh ở mục Pha 3 của `../hitclub/VA-CLIENT.md`).
  - Cách kiểm sau lần build gộp kế:
    - e2e B6 không còn đỏ ở cả ba chốt chung: CSP, origin lạ, lỗi không bắt;
    - làn Phương ngữ gỡ hai miễn trừ đích danh của C1 và C2.
- **C4 — popup người dùng ném lỗi khi hồ sơ không có `eAuthenticator`** (lead cổng giao 14/12; e2e B6 của làn Phương ngữ bắt trên
  Hitclub `a4589828e`, Go88 cùng mã). Commit `290420f1f` trên `portal/go88-m1`. Cùng vá với Hitclub `171596ecc`.
  - Lỗi: mở popup người dùng thì ném `TypeError: Cannot read properties of null (reading 'info')`. Chuỗi gọi:
    `T626/PopupUserInfo.ts:98` `layerSecurity.init` → `T626/LayerUserSecurityEAuthen.ts` `getQRCode`.
    - `eAuthenticator` mặc định `null` (`T606/GameConfigManager.ts:365`); chỉ được gán khi hồ sơ có khoá đó (:770).
    - Hồ sơ cổng không gửi khoá này, và sẽ không gửi (lead cổng chốt 14/12).
    - `onLoad` dừng ở :98, nên :99-102 không chạy: `iconVerifyKYC` và `btnRequestKYC` giữ trạng thái mặc định của prefab.
  - Sửa: 7 chỗ đọc, mỗi chỗ trả về trước khi đụng giá trị nếu nó là `null`. Không gửi yêu cầu, ô QR để trống, bấm nút không làm gì.
    - `T626/LayerUserSecurityEAuthen.ts`: `unbind` (:64), `register` (:96), `info` (:138), `faqUrl.eAuthenticator` (:165; `faqUrl`
      mặc định `null`, `T606/GameConfigManager.ts:99`), `openDownloadApp` (:175).
    - `T628/PopupVerifyEAuthenticator.ts`: `getSecretNumber` (:164), `result` (:196).
    - Chặn `register` ĐẶT TRƯỚC `showLoading`. Trước vá, nút "Kích hoạt" bật lớp loading rồi mới ném lỗi, nên lớp loading kẹt lại; sau
      vá thì không bật. `onResendClick` cũng trả về trước `delayActiveResend`, nên nút gửi lại không bị khoá 10 giây.
  - Không ẩn tab Bảo mật, không thêm thông báo. Hai việc đó là thay đổi người chơi thấy, phải đề xuất chủ riêng (§7).
  - Kiểm bằng Preview (14/12, Go88 `290420f1f`): mở `PopupUserInfo` ở màn Login, gắn vào `Canvas` (ở Login `MiniGameNode` còn tắt, nên
    con của `popupNode` không chạy `onLoad`), rồi bấm mọi lối đọc `eAuthenticator` / `faqUrl`. Hồ sơ thử không có hai khoá này.
    - Sau vá:
      - `onLoad` chạy hết; `iconVerifyKYC` và `btnRequestKYC` TẮT; `btnChangePassword`, `btnLogout` vẫn bật
        (`isShowBtnChangePassword` = true, `T626/PopupUserInfo.ts:52`, không chỗ nào khác ghi);
      - 0 exception, 0 lỗi cửa sổ, 0 rejection; `showLoading` 0 lần;
      - yêu cầu duy nhất ngoài tài nguyên: `GET /loyalty/ext/v1/profile` cùng origin, của tab khác trong popup, trước và sau vá như nhau.
    - Đối chứng (thay đột biến): cùng kịch bản trên bản phát hành `41bdc9a86`:
      - `onLoad` ném lỗi không bắt được "Cannot read properties of null (reading 'info')";
      - cả 7 lối ném TypeError; nút "Kích hoạt" gọi `showLoading` 1 lần trước khi ném;
      - `iconVerifyKYC`, `btnRequestKYC` BẬT (giữ mặc định prefab).
      - Hitclub cho kết quả giống hệt, cả trước lẫn sau vá (`../hitclub/VA-CLIENT.md`, mục C4).
    - Bảng sha256 của bản phát hành kiểm lại sau lượt đọc: không đổi (`0e8be594…`). Lượt editor: 0 dòng "Backup unused meta file",
      builtin-extensions không đổi, cây sạch.
  - Tĩnh: biên dịch TS 2 tệp 0 lỗi; không CR, không BOM. Mã vá giống Hitclub từng dòng.
  - Cách kiểm sau lần build gộp kế: e2e B6 mở popup người dùng không còn lỗi; làn Phương ngữ gỡ miễn trừ đích danh của C4.
- **Gói vá 14/12 — đi cùng lần build gộp kế, cả hai client.** Mỗi vá một commit trên `portal/go88-m1`, sau C3 `4bd7042a7`. Hitclub cùng
  vá, cùng dòng trừ chỗ ghi riêng: mục "Gói vá 14/12" của [`../hitclub/VA-CLIENT.md`](../hitclub/VA-CLIENT.md).
  - Theo lời chủ 14/12 (lead cổng chuyển): vá người chơi thấy được vào gói, mỗi vá một dòng "Người chơi thấy gì khác"; chủ xem các dòng
    này khi duyệt phát hành.
  - Thử: Preview editor 2.4.15, scene Login, proxy cùng host, `window.dkm = ""`. Phép thử gọi đúng hàm đã biên dịch của client. e2e ở
    bản build gói.
  - Mỗi lượt editor: 0 dòng "Backup unused meta file"; builtin-extensions không đổi; cây sạch sau commit.
  - Tĩnh: biên dịch TS mọi tệp vá 0 lỗi; không CR, không BOM.

- **Vá D — màn dọc: nút luật Mini Poker, Kim Cương, Trên Dưới hiện ảnh luật, xoay 90°** (lead cổng chọn D 14/12). Commit `c21ea4093`
  (Hitclub `189b61875`). Số đo các cách A–E: mục "Số đo màn dọc của nút luật …" ngay dưới.
  - Hai chỗ sửa, đúng đề xuất D:
    1. `onClickHelp` của ba game gọi `showPopupHelpImage(GAME.MINI_POKER / KIM_CUONG / UP_DOWN)` ở mọi hướng. Nhánh màn dọc gọi
       `showPopupFAQRemote` bị bỏ.
       - `T093/MinipokerController.ts:368-370`;
       - `T089/KimCuongController.ts:400-402`;
       - `T088/CaoThapGame.ts:750-752`.
    2. `T641/CommonPrefabsManager.ts`, trong `showPopupHelpImage`:
       - `:810-812` đánh dấu ba game này;
       - `:825-827`, sau `cc.instantiate`: nếu lớp mini game đang dọc (`IsOrientationPortrait()`: dọc hoặc lộn ngược) thì nút gốc của
         popup lấy `angle = 90`, như `T615/PopupDownloadApp.ts:35`.
       - Game khác, và màn ngang, giữ nguyên.
       - Hitclub `T642`: `:830-832`, `:845-847`.
    - Không đổi ảnh, prefab, uuid hay tên hàm prefab gọi.
  - Đính chính: dòng Trên Dưới là `T088/CaoThapGame.ts:750-753` ở cả hai client. Phiếu giao ghi `:731`.
  - **Ghi cho làn Phương ngữ (khoá FAQ):**
    - Hồ sơ có `popupFAQRemoteConfig` cho một trong ba game thì `showPopupHelpImage` tự chuyển sang FAQ
      (`T641/CommonPrefabsManager.ts:673-676`), ở cả hai hướng, và không xoay.
    - Khoá là TÊN trong enum `GAME`: `MINI_POKER`, `KIM_CUONG`, `UP_DOWN`. Ba game này không có trong `gameIdFAQRemote`.
    - FAQ mở theo hướng mặc định (ngang), nên đọc `path`, không đọc `pathPortrait`.
    - Khoá cũ của màn dọc (`miniPoker`, `kimcuong`, `updown`) không còn được đọc.
  - **Người chơi thấy gì khác:** ở màn dọc, bấm nút luật của ba game này giờ hiện ảnh luật xoay ngang (trước: báo "Không thể kết nối…").
    Màn ngang không đổi.
  - Preview 14/12. Màn dọc ở khung 390×844, đặt như Sportsbook (mục "Cách đo" dưới); màn ngang ở khung 1600×900. Gọi `onClickHelp` thật
    của từng game.
    - Màn ngang: `angle` 0. Ảnh (183, 8, 1196×668) và nút X (1282, 625, 96×50) đều thấy 100 %, như trước vá.
    - Màn dọc: `angle` 90. Ảnh 668×1196 thấy 100 %, nút X 50×96 thấy 100 %, nền phủ 100 % màn.
    - Chạm ngoài ảnh (dưới, mép phải, góc phải trên, mép trái): popup đóng; 0 lần chạm rơi xuống `Canvas` bên dưới.
      - Đối chứng: cùng popup, đặt lại `angle` 0, chạm phía dưới thì 1 lần rơi xuống `Canvas` và popup không đóng.
    - Chạm giữa ảnh: không đóng, 0 lần rơi xuống. Bấm X: đóng.
    - Đặt khoá FAQ cho từng game: `showPopupFAQRemote` được gọi với `MINI_POKER` / `KIM_CUONG` / `UP_DOWN` ở cả hai hướng; không ảnh nào mở.
    - 0 vi phạm CSP, 0 lỗi. Hitclub ra cùng số.
  - Ảnh chụp ngoài repo, trên máy làm việc: `H:\clients\_anh-preview\c7b-man-doc\`, các tệp `c7d-*.png`.

- **Số đo màn dọc của nút luật Mini Poker, Kim Cương, Trên Dưới** (lead cổng 14/12: đo trước khi chọn; đã chọn D, xem "Vá D" ở trên). Số
  đo của Hitclub trùng từng điểm: mục cùng tên ở `../hitclub/VA-CLIENT.md`.
  - **Hiện trạng trước vá D** (dòng lúc đo). Màn dọc gọi FAQ từ xa, màn ngang gọi ảnh luật:
    - `T093/MinipokerController.ts:368-371` (dọc hoặc lộn ngược);
    - `T089/KimCuongController.ts:400-403`;
    - `T088/CaoThapGame.ts:750-753`.
  - Hồ sơ không gửi khoá FAQ cho ba game này (C7b, lead chọn). Đo được: chỉ hiện thông báo "Không thể kết nối đến máy chủ. Xin Thử
    lại!" ở đầu màn, khoảng 2 giây, rồi mờ đi.
  - **Prefab ảnh luật có sẵn**, cả hai client cùng blob git cho ba prefab và ba ảnh:
    - prefab `assets/resources/Help/PopupHelpMiniPoker.prefab`, `PopupHelpKimCuong.prefab`, `PopupHelpCaoThap.prefab`;
    - ảnh `luatCHoiMiniPoker.png`, `luatCHoiKimCuong.png`, `luatCHoiTrenDuoi.png`.
    - Nhánh dọc của `showPopupHelpImage` (`T641/CommonPrefabsManager.ts:679-743`) trỏ đúng các prefab của nhánh ngang (hai `switch`
      giống hệt). Tức là client không có ảnh luật dọc riêng cho ba game này.
  - **Cấu tạo prefab.**
    - Gốc 1560×720.
    - `background` 1560×720: bấm vào là đóng (`T631/PopupHelpImage.ts:28-36`, sau 1 giây).
    - Ảnh khoảng 1195×670; nút X 96×50 ở góc phải trên của ảnh.
    - Không có ScrollView, không Mask ⇒ **không cuộn được**.
    - `T064/PopupBase.ts:54-70` phóng `popup` từ 0,4 lên tỉ lệ `i` (mặc định 1); không co theo màn.

Số đo (điểm thiết kế; màn dọc nhìn được 720×1558, khung 390×844):

| Cách | Phần ảnh thấy (rộng × cao) | Nút X | Nền tối phủ màn | Cỡ ảnh so với màn ngang |
|---|---|---|---|---|
| A. Như hiện nay | — (chỉ thông báo lỗi ~2 giây) | — | — | — |
| B. Màn dọc gọi `showPopupHelpImage`, không sửa gì thêm | 60,2 % × 100 % (mất ~237 điểm mỗi bên) | ngoài màn (x 862–958) | 46,2 % (một dải ngang) | 1 |
| C. B + co ảnh theo bề rộng (0,603) | 100 % × 100 % | thấy, 58×30 điểm (~31×16 px CSS) | 46,2 % | 0,603: chữ không đọc được ở khung 390×844 |
| D. B + xoay cả popup 90° | 100 % × 100 % | thấy, ở góc màn | 100 % | 1: người chơi xoay máy sang ngang để đọc |

  - **B**: không đóng được bằng nút X. Muốn đóng phải chạm đúng dải nền. Chạm phía trên hay dưới dải thì rơi xuống game bên dưới.
  - **D**: đo trên bản phát hành Hitclub `a4589828e` ở khung 390×844 (xoay nút gốc −90°, tỉ lệ 1).
    - Ảnh 668×1196; nút X 50×96 ở góc màn; nền 720×1560 phủ 100 %, nên chạm ngoài ảnh là đóng.
    - Client đã có tiền lệ xoay popup 90° khi máy dựng đứng: `T615/PopupDownloadApp.ts:29-37` (`this.popup.angle = 90`). Đo bằng −90°;
      +90° cho cùng khung (đối xứng), nút X sang góc đối diện. Lúc vá đo lại bằng góc đã chọn.
    - Đã thử biến thể chỉ xoay ảnh, phóng 1,07–1,08 cho kín bề ngang: vừa khung (99,6–100 %), nhưng nền vẫn là dải 46 %. Xoay cả popup
      gọn hơn.
  - **E** (không đo lại): hồ sơ gửi khoá FAQ cho ba game. Khi đó màn dọc mở `PopupFAQRemote_portrait.prefab`: khung 614×1161, ảnh để
    nguyên cỡ, chỉ cuộn dọc (lead cổng đo) ⇒ ảnh luật rộng 1195 vẫn bị cắt hai bên. Muốn khác phải có ảnh luật dọc riêng: client không
    có, và luật chung không cho sửa ảnh luật.
  - **Đề xuất: D** (lead cổng chọn 14/12; đã làm: "Vá D" ở trên). Vá nhỏ, cùng chỗ ở hai client:
    1. ba chỗ `onClickHelp` ở trên gọi `showPopupHelpImage` cả ở màn dọc. Nếu sau này hồ sơ có khoá FAQ cho game đó,
       `showPopupHelpImage` tự chuyển sang FAQ (`T641/CommonPrefabsManager.ts:674-676`);
    2. trong `showPopupHelpImage`, sau `cc.instantiate` (`:816-818`): nếu lớp mini game đang dọc và game là một trong ba game này thì
       đặt `angle` của nút gốc. Game khác giữ nguyên.
    - Không đổi ảnh, prefab, tên thuộc tính, uuid.
    - **Người chơi thấy gì khác:** ở màn dọc, bấm nút luật ra ảnh luật xoay ngang, đầy đủ, cùng cỡ với màn ngang, thay cho thông báo lỗi.
  - **Cách kiểm khi vá:** Preview hai client như lần đo. Ảnh, nút X và nền phải 100 %; bấm nền và bấm X đều đóng được. Màn ngang
    không đổi (so với ảnh đối chứng màn ngang).
  - **Cách đo.**
    - Preview của editor: Go88 `4bd7042a7`, Hitclub `8d077b1a1`; scene Login; khung 390×844.
    - Đặt màn dọc như Sportsbook làm: `T707/SbFootballBettingController.ts:94` đặt thiết kế 720×1560 FIXED_WIDTH;
      `T685/SbOrientationHelper.ts:19-24` phát `CHANGE_ORIENTATION_MINI_GAME_NODE` dọc.
    - Bật lớp mini game bằng tay (ở Login nó tắt); gọi đúng hàm của client; dừng hiệu ứng mở và đặt tỉ lệ bằng giá trị cuối.
    - Chưa đi qua Sportsbook thật (không chạy được ở local).
    - Đối chứng màn ngang: ảnh vừa 100 %, nút X thấy. Bản phát hành Hitclub cho đúng số đo của B như Preview. Bảng sha256 bản phát
      hành Hitclub kiểm lại sau lượt đọc: không đổi (`1191f26b…`, lệnh ở mục build `a4589828e` của Hitclub).
    - Ảnh chụp (ngoài repo, trên máy làm việc): `H:\clients\_anh-preview\c7b-man-doc\`, 26 ảnh, kèm kịch bản đo `c7-portrait.js`.

- **Vá V1 — Tiến Lên Miền Nam (gid 11): mở vòng mới theo ô `nR` của server** (làn Bàn game bài yêu cầu, lead cổng duyệt 14/12).
  Commit `3f795338b` (Hitclub `bffddd61a`, `T739`). Dây và lý do: hợp đồng bàn chơi Go88 §9.1, §9.3 và thiết kế bàn chơi mục 8 của làn
  Bàn game bài (nhánh portal/card-table, chưa vào main). Tên ô `nR` chốt với làn đó 14/12.
  - Lỗi: client tự đoán lúc hết vòng ở hai chỗ, và cả hai lệch luật server.
    - `changeTurn` (`:638-655` trước vá): có người về thì client cho người kế đánh tự do. Server bắt người kế chặn nước cuối của người về.
    - `addBoLuotPlayer` (`:981-986`): `getNumPlayersPlaying` đếm ghế cóng là còn bài, nên client chờ một lần bỏ lượt không bao giờ tới.
      Vòng treo.
  - Vá (`subgames/tlmnremake/scripts/T738/TLMNRemakeController.ts`): khung 251 có ô `nR` (ngang hàng `fP`, `tP`) thì client theo ô.
    - `nR` true: hết vòng, `tP` đánh tự do. Đi đường mở vòng có sẵn, sau `delay(h + 0.7)`.
    - `nR` false: vòng còn.
    - Chỗ sửa: nhánh đánh `:625-652`, nhánh bỏ lượt `:687-696`, điều kiện mở vòng `:706`.
    - Không có ô (Đếm Lá 2001, mọi bàn Sunwin): đường cũ y nguyên. Hiệu ứng hạng và đút mù của người về giữ nguyên.
  - **Người chơi thấy gì khác:** sau khi một người về, người kế còn trong vòng phải chặn nước cuối của người đó hoặc bỏ lượt, thay vì
    được đánh tự do. Ghế cóng không làm vòng bị treo.
  - Preview: `changeTurn` đã biên dịch chạy trên một bàn dựng tạm (hàm thật của lớp, phần hiển thị giả).
    - Có người về: `nR` false thì đánh tiếp, không mở vòng; `nR` true thì mở vòng; không có `nR` thì như cũ (client tự đoán, mở vòng).
    - Ghế cóng: `nR` true thì mở vòng (`onNewRound`, danh sách bỏ lượt về 0); không có `nR` thì vòng treo như cũ.
    - Hai client cùng kết quả.
  - Cách kiểm ở bản build: e2e B5 của làn Bàn game bài (Miền Nam 3001, bàn 4: A về nhất rồi bị B chặn nước cuối, D cóng).
  - **Server cổng nay luôn gửi `nR` ở 3001** (làn Bàn game bài báo 15/12; lead cổng chọn (A), gói ở nhánh `portal/card-table-e2e`
    `ab26a17e`, chờ lead cổng soát rồi deploy): `nR` true ở lượt tự do, false ở mọi 251 còn lại. Vá V1 chỉ thôi đoán ở 251 CÓ `nR`
    (`:627`, `:661-680`, `:689`, `:706`; Hitclub cùng dòng ở `T739`). Không phải vá client: hai bản ứng viên `6c6370ff7` / `7c84fc633` giữ
    nguyên, không build lại.

- **Vá V2 — popup tạo bàn: không còn ô mật khẩu ở game nào** (làn Bàn game bài yêu cầu cho 1/2/11; lead cổng mở rộng ra mọi game 14/12:
  "một luật cho tất cả: không ô mật khẩu, không bắt nhập"). Commit `232c3e8db` (bản đầu, ba game) và `3d0e33c4d` (một dòng cho mọi
  game); Hitclub `ada599d17` và `fe6f0765d` (`T632`).
  - Lỗi: server chưa có bàn mật khẩu cho game nào; lệnh 308 có mật khẩu nhận câu "Bàn có mật khẩu chưa được hỗ trợ."
    - `btnOKPress` (`T631/TaoBanViewController.ts:126`) bắt nhập mật khẩu khi ô đang hiện, trừ Xóc Đĩa, Poker, Liêng, Xì Tố, Ba Cây. Tiến
      Lên Đếm Lá (1), Sâm (2), Miền Nam (11), Mậu Binh (4), Phỏm (8), Catte (18) vì vậy không tạo được bàn.
    - Liêng, Poker, Xì Tố, Ba Cây không bắt nhập, nhưng ô vẫn hiện; ai gõ mật khẩu thì bị server từ chối.
  - Vá: một dòng ở cuối `initUser` (`T631/TaoBanViewController.ts:117-120`), sau chuỗi `if` theo game: `this.edtPassword.node.active =
    false`. Xóc Đĩa và Sicbo vốn đã ẩn ô. `btnOKPress` chỉ hỏi khi ô hiện, nên tự qua; lệnh 308 đi với mật khẩu rỗng. Bản đầu thêm dòng
    này ở từng nhánh 1/2/11; bản sau thay bằng một dòng chung.
  - **Gỡ vá** khi backend có bàn mật khẩu: bỏ dòng này ở cả hai client (Hitclub cùng dòng, `T632`).
  - **Người chơi thấy gì khác:** popup tạo bàn không còn ô mật khẩu ở game bài nào; tạo bàn ở 1, 2, 11, 4, 8, 18 không còn bị hỏi mật khẩu.
  - Preview (Hitclub; Go88 kiểm bằng e2e ở bản build): popup tạo bàn thật (`showPopupTaoBan`) cho từng game.
    - 1, 2, 11, 4, 8, 18, Liêng (5), Poker (6), Xì Tố (7), Ba Cây (15), Xóc Đĩa (9): ô ẩn, `btnOKPress` không hỏi mật khẩu.
    - Đối chứng, cùng popup bật lại ô: 1, 2, 11, 4, 8, 18 hỏi "Chưa nhập mật khẩu bàn !"; năm game còn lại không hỏi (ngoại lệ có sẵn
      của `btnOKPress`).
    - Bản đầu (chỉ 1/2/11) đã thử ở cả hai client: 1, 2, 11 ẩn ô; Phỏm, Mậu Binh còn hỏi. Đó là lý do lead mở rộng.

- **Vá V3 — Sâm: hiện câu từ chối của server** (làn Bàn game bài; lead duyệt 14/12). Commit `6ce7ee857` (Hitclub `e948640b1`, `T671`).
  - Lỗi: `subgames/samlocremake/scripts/T670/SamLocRemakeScene.ts:24` ghi đè `onErrorMessage` bằng hàm rỗng, nên mọi khung lỗi ở bàn Sâm
    bị nuốt. Trong client chỉ cảnh Sâm làm vậy.
  - Vá: bỏ hàm rỗng, để lại một dòng chú thích. Cảnh dùng `MainGameViewModel.onErrorMessage` (`T606/MainGameViewModel.ts:165-176`) như
    mọi game bài khác.
  - **Người chơi thấy gì khác:** ở bàn Sâm, nước bị từ chối hiện câu của server (ví dụ "Không đúng lượt"), thay vì im lặng.
  - Preview: lớp cảnh không còn hàm riêng mà dùng hàm của lớp cha. Gọi với câu "Không đúng lượt" thì popup hiện đúng câu đó.

- **Vá VP-1 — Poker (gid 6): nút bấm lại được sau lời từ chối** (làn Game bài 2; lead duyệt 14/12). Commit `d2d6fbd1f` (Hitclub
  `72d12b5bf`, `T651`). Dây: hợp đồng Poker Go88 §11.3 của làn Game bài 2 (nhánh portal/cards2).
  - Lỗi: `handleErrorMessage` (`subgames/poker/scripts/T650/PokerController.ts:128-132` trước vá) hiện toast nhưng để `isClick` là true.
    Mọi nút (TỐ, THEO, ÚP, XEM) đọc cờ này, nên người chơi đứng tới hết giờ lượt.
  - Vá: `:129-131` đặt `this.isClick = false` trước khi hiện toast.
  - **Người chơi thấy gì khác:** sau toast lỗi, bấm lại được ngay.
  - Preview: khung lỗi "Mức tố không hợp lệ." cho ra `isClick` false, và toast vẫn hiện.
  - Cách kiểm ở bản build: e2e của làn Game bài 2. Gửi 757 vượt trần thì có toast; rồi bấm THEO thì 758 đi, 751 về.

- **Vá VX-2 — Xóc Đĩa (gid 9): dòng bàn chung không có hũ ghi mức cược và tiền vào** (làn Game bài 2; lead duyệt 14/12). Commit
  `5a6df8aaa` (Hitclub `7ddab39ea`, `T639`). Dây: hợp đồng Xóc Đĩa Go88 §2.1, §18 của làn Game bài 2 (nhánh portal/cards2).
  - Lỗi: server gửi `Mu` 1001 (bàn chung) và không gửi `jpa`. Dòng `Mu >= 1e3` (`T638/TableCellRoomXocDia.ts:45-58` trước vá) ẩn
    `lbMucCuoc` và ghi đè ô tiền vào bằng `oldTienCuocToiThieu`, tức 0. Sáu bàn trông như nhau.
  - Vá:
    - `:46-48`: hiện `lbMucCuoc` khi dòng không có `jpa`;
    - bỏ phép ghi đè (`:53-54` cũ), để ô giữ `mM`.
    - Dòng có `jpa`: như cũ.
  - **Người chơi thấy gì khác:** mỗi dòng bàn chung Xóc Đĩa ghi mức cược và tiền vào.
  - Preview trên prefab dòng thật (`game_chung/_frompack/IconBanCHoiXocdia`):
    - `Mu` 1001, không `jpa`: mức "1K", tiền vào "20K";
    - có `jpa`: mức ẩn như cũ;
    - dòng thường: không đổi.

- **Vá VX-1 — Xóc Đĩa (gid 9): thêm ảnh luật cho nút trợ giúp** (làn Game bài 2; lead cổng duyệt chữ, chọn bản B 14/12). Commit
  `b29a73f31` (Hitclub `bef429610`).
  - Lỗi: nút trợ giúp ở danh sách bàn (`T638/RoomController.ts:225`) và trong bàn (`T641/InGameBackPopup.ts:63`) gọi
    `showPopupHelpImage(9)`. Hàm này mở `Help/PopupHelpXocDia` (`T641/CommonPrefabsManager.ts:715`, `:780`), mà client không có prefab
    đó: chỉ có `PopupHelpXocDiaLive`. Từ vá 13 người chơi thấy popup "Không thể kết nối đến máy chủ. Xin Thử lại!".
  - Vá: bốn tệp MỚI trong `assets/resources/Help/`, không sửa dòng mã nào, không đổi ảnh có sẵn:
    - `luatCHoiXocDia.png`, 1195×671, cùng khung vàng và kênh alpha với `luatCHoiBauCua.png`. Kênh alpha giống từng điểm, nên
      `luatCHoiXocDia.png.meta` lấy cùng cách cắt viền (1195×668).
    - `PopupHelpXocDia.prefab`: chép `PopupHelpBauCua.prefab` (blob giống nhau ở hai client), đổi tên nút gốc, uuid prefab, `fileId` và
      khung ảnh.
    - Các `.meta` mang uuid mới, giống nhau ở hai client: prefab `7544528f-89e4-4cbe-8a7d-626c98499ab4`, texture
      `86ab2886-9119-40b3-b359-a2c90da0c537`, khung `735f2e00-9c74-4e17-aceb-4b2f9aeb5f64`.
    - Ảnh dựng bằng kịch bản Python (Pillow) từ khung của ảnh Bầu Cua; kịch bản và hai bản xem trước nằm ngoài repo, trên máy làm việc:
      `H:\clients\_anh-preview\vx1-xoc-dia\`.
  - Chữ trên ảnh (luật server, làn Game bài 2 soát từng số theo `Games.XocDia/Paytable.cs` và cấu hình bàn):
    - Giới thiệu: 4 đồng xu, mỗi đồng một mặt Đỏ, một mặt Trắng; nhà cái xóc rồi mở bát; người chơi đặt một hoặc nhiều cửa trong 7 cửa.
    - Cửa và tiền nhận về (đã gồm tiền cược):
      - Chẵn (4 Đỏ, 4 Trắng hoặc 2 Đỏ 2 Trắng) và Lẻ (3 Đỏ 1 Trắng hoặc 3 Trắng 1 Đỏ): x1,98;
      - 3 Đỏ, 3 Trắng: x3,96; Sấp Đôi (2 Đỏ 2 Trắng): x2,64; 4 Đỏ, 4 Trắng: x15,84.
    - Luật tính tiền:
      - "Tiền nhận về đã gồm tiền cược. Ví dụ: cược 10.000 vào Chẵn, thắng nhận về 19.800."
      - "Tỉ lệ đã tính phí 1%, khi trả không trừ thêm."
      - "Cược tối thiểu mỗi lần đặt bằng mức cược của bàn. Không giới hạn mức cược tối đa, chỉ cần đủ số dư."
      - "Số ghi trên ô cửa chỉ là nhãn; tiền trả theo bảng trên." Dòng này là chỗ khác của bản B. Nhãn trên ô cửa (`_atlas/xd.png`:
        1:2, 1:4, 1:16, 1:2.65) giữ theo quyết định chủ 16/10, trong khi tiền trả đã trừ phí 1%.
    - Không có câu làm tròn: mọi khoản cược là bội của 100 (mức bàn từ 100; phỉnh 1/5/10/50/100 × mức), và bốn tỉ lệ nhân 100 đều ra
      số nguyên. Không MD5, không hũ.
  - **Ghi cho làn Phương ngữ (khoá FAQ):** `gameIdFAQRemote` có Xóc Đĩa (`T606/GameConfigManager.ts:376`, khoá `xocDia`). Hồ sơ có
    `popupFAQRemoteConfig` dưới khoá `XOCDIA` hoặc `xocDia` thì nút mở FAQ thay cho ảnh này.
  - **Người chơi thấy gì khác:** nút trợ giúp Xóc Đĩa giờ mở một ảnh luật (trước không có, chỉ báo "Không thể kết nối…").
  - Preview (Hitclub 14/12; bốn tệp giống từng byte ở Go88): gọi `showPopupHelpImage(9)` như hai nút trợ giúp.
    - Mở `PopupHelpXocDia`, khung `luatCHoiXocDia` 1195×668, texture đúng uuid mới; ảnh và nút X thấy 100 % ở màn ngang 1560×720.
    - Chạm giữa ảnh: không đóng. Bấm X hoặc chạm ngoài ảnh: đóng. 0 lần rơi xuống `Canvas`.
    - Không còn thông báo "Không thể kết nối…". Khoá FAQ dưới `XOCDIA` hay `xocDia`: chuyển sang FAQ (`showPopupFAQRemote` nhận đúng
      khoá đó), không mở ảnh.
    - Lượt import của editor không viết lại hai `.meta` (băm như lúc tạo). 0 lỗi, 0 vi phạm CSP.
    - Ảnh chụp trong client: `H:\clients\_anh-preview\vx1-xoc-dia\vx1-hit-preview-landscape.png`.
  - Cách kiểm ở bản build: bảng băm có thêm đúng ảnh và prefab này; e2e mở trợ giúp Xóc Đĩa.

- **Vá MB1 — Mậu Binh: A-2-3-4-5 đồng chất là thùng phá sảnh NHỎ NHẤT** (lead cổng chốt 14/12 theo ảnh luật; làn So luật nhóm A yêu cầu).
  Commit `8d610b8a6` (Hitclub `d92db989d`), trong bản build `b29a73f31`. Luật và số đo: [`../SO-LUAT-NHOM-A.md`](../SO-LUAT-NHOM-A.md) §13.5. Cùng vá với Hitclub ([`../hitclub/VA-CLIENT.md`](../hitclub/VA-CLIENT.md)): tệp và dòng giống hệt, trừ Poker `T651`, Xì Tố `T772`.
  Mục gộp hai phần: yêu cầu, người đọc điểm, "người chơi thấy gì khác" và cách kiểm do làn So luật nhóm A viết; dòng vá, Preview và
  kho đóng băng do làn Client đời B ghi.
  - Server bản 2004 (`ScaledScoopsRules.Mark`) chấm A-2-3-4-5 đồng chất 549, dưới 2-3-4-5-6 đồng chất (550). Client chấm 558:
    `checkTPS` (`assets/scripts/T071/MauBinhCheckCard.ts:223-230`) trả `544 + e[4].N`, quân A đọc 14.
  - Sửa: trong `checkTPS`, khi `checkSanh(t) === 277` (sảnh A-2-3-4-5: `:141-143`, `:149-150`) thì trả `549`; còn lại giữ `544 + e[4].N`.
    Không sửa chỗ nào khác. Dòng sau vá: `T071/MauBinhCheckCard.ts:229-232`.
  - Ai đọc `getMark` (dòng của `943b859c0` gốc):
    - "Binh lủng" lúc xếp: `subgames/maubinh/scripts/T598/MauBinhController.ts:808-813` (`updateTextBinh`), và bản cũ
      `scripts/T601/MauBinhO.ts:696-705`. Đây là chỗ vá đổi điều người chơi thấy.
    - Chỉ đọc dải `> 544` (không đổi gì thấy được): nhãn `getTextOfListCard` (`MauBinhCheckCard.ts:251`), `SapXepBaiTheoChi` (`:258`),
      hiệu ứng so chi (`MauBinhController.ts`, dòng `getMark(m)` ngay trước khối `prefabThungPhaSanh`), Mini Poker
      (`scripts/T093/MinipokerController.ts:206`), Xì Tố (`subgames/xito/scripts/T771/XiToController.ts:640`).
    - Gợi ý xếp `scripts/T597/MBAI.ts:82-84`, cảnh thử `subgames/maubinh/scripts/T599/TestCard.ts:144-146`: theo luật mới.
    - Poker (`subgames/poker/scripts/T650/PokerController.ts:657-661`) chọn 5 lá mạnh nhất trong 6–7 lá theo điểm này: sau vá chọn 2-3-4-5-6 đồng chất thay cho A-2-3-4-5,
      đúng luật Poker.
  - **Người chơi thấy gì khác** (chỉ Mậu Binh, chỉ tay có hai thùng phá sảnh, một cây là A-2-3-4-5):
    - chi 1 = A-2-3-4-5 đồng chất, chi giữa = K-high đồng chất (hay 6-high … Q-high): trước vá KHÔNG hiện "Binh lủng", sau vá HIỆN. Server đã
      tính lủng ⇒ trước khi bản vá ra, người chơi thua mà không được cảnh báo (ca có hại, lý do ưu tiên);
    - đảo lại (chi 1 = K-high, chi giữa = A-2-3-4-5): trước vá hiện "Binh lủng", sau vá không. Server tính không lủng.
  - Cách kiểm (Preview), hai chiều:
    - xếp K-high đồng chất ở chi đầu (chi 1), A-2-3-4-5 đồng chất ở chi giữa ⇒ KHÔNG báo lủng;
    - đảo hai chi ⇒ báo "Binh lủng";
    - thùng phá sảnh lớn 10-J-Q-K-A ở chi 1, A-2-3-4-5 ở chi giữa ⇒ không lủng; đảo lại ⇒ lủng (như trước vá).
  - Sau khi bản build có vá ra (không trước): đóng băng lại kho `go88-fouls.json` bằng `tools/maubinh-diff/go88-labels.mjs --freeze`
    (§13.1). Bài "16 cặp dạng" của `Go88ClientOracleTests` đổi thành 0 cặp.
  - Preview Go88 (`getMark` và `MauBinhController.updateTextBinh` đã biên dịch, trên tay dựng tạm):
    - điểm: A-5 đồng chất 549, 2-6 550, 9-K 557, 10-A 558;
    - chi giữa A-5, chi đầu 9-K đồng chất: không báo lủng; đảo hai chi: "Binh lủng";
    - chi giữa A-5, chi đầu 10-A: không lủng; đảo: lủng (như trước vá);
    - đối chứng, cùng tay với công thức cũ thay vào lúc chạy: A-5 ra 558 và hai lần báo lủng ngược lại.
  - Preview Hitclub: cùng điểm, cùng chữ "Binh lủng", cùng đối chứng.
  - Làn So luật nhóm A đã đóng băng lại `go88-fouls.json` từ bản build `b29a73f31` (14/12): commit `aef1e6aa` trên nhánh
    portal/rules-a-3. Có 4 chi đổi điểm (A-2-3-4-5 đồng chất 549) và 0 nhãn đổi. Kho lấy từ bản build chưa phát hành: nếu MB1 không được
    phát hành thì phải bỏ commit đó.

- **C3 — hoạt cảnh gọi theo tên không chạy; đổi 1.491 asset `_frompack` về tên gốc** (chủ chọn cách (ii) 14/12; làm 14/12). Cùng gốc
  với C2: 248 clip `.anim` trong `_frompack` mang tên `<uuid8>_<uuid8>`. Go88 có cùng 248 clip; 1.491 asset `_frompack` (hơn Hitclub 1
  tệp `.csv`).
  - Commit `4bd7042a7` trên `portal/go88-m1`: 2.982 đổi tên thuần (1.491 tệp + `.meta`, 1.400 tại chỗ, 91 vào thư mục con `<uuid8>/`)
    và 91 `.meta` thư mục mới; không tệp nào đổi nội dung; uuid mọi `.meta` giữ nguyên (41.248 ⇒ 41.339: mất 0, thêm đúng 91 uuid
    thư mục).
  - Lệnh đã chạy: `plan H:/clients/go88-m1 c3-plan-go88-m1.json` (HEAD `290420f1f`), rồi `apply` và `verify` cùng kế hoạch, rồi
    `git commit` ⇒ `4bd7042a7`. Kiểm lại sau commit bằng công cụ trong repo:
    `python3 -B tools/frompack_rename.py check H:/clients/go88-m1 290420f1f` ⇒ exit 0. Thử khô:
    `python3 -B tools/frompack_rename.py apply H:/clients/go88-m1 plan-go88.json --dry-run` ⇒ 0 tệp cần đổi, 1.491 đã đổi
    (kế hoạch lập bằng `plan … --at 290420f1f`).
  - Preview Go88: JSON import 1.491/1.491 mang tên gốc; clip 248/248 chạy theo tên; 5/5 clip trong scene / prefab thật; sảnh 8/8 tên
    không cần C2-A. Kiểm C1, C2, C4 chạy lại như trước. Đối chứng trên bản phát hành `41bdc9a86`: 0/245 clip, sảnh 0/8. Bảng sha256 của
    bản phát hành kiểm lại sau lượt đọc: không đổi (`0e8be594…`).
  - Lỗi, cách làm, chặn cứng, đột biến, số đo cả hai client: mục "C3" của [`../hitclub/VA-CLIENT.md`](../hitclub/VA-CLIENT.md).
  - Cách kiểm sau lần build gộp kế: số tệp đổi trong bảng băm nằm trong khoảng ước (mục C3 của Hitclub); e2e B6 không đỏ.

### Đã vào bản build `6c6370ff7` (chờ gói từ sau bản build `b29a73f31`)

**Đã build** ở bản `6c6370ff7` (15/12, mục cuối tệp). L2 đã revert nên không có trong bản đó.

Làm sau khi bản build Hitclub của gói 14/12 xong (lead cổng 14/12): trong lúc build, hai cây client đứng yên. Ba vá Game bài và vá
L1 (Live) đã commit và Preview 14/12, chờ build; L2 bỏ. Gói sau build vào thư mục khác: hai thư mục `build/` của gói 14/12 giữ nguyên tới
khi chúng được phát hành (lead cổng 14/12).

- **Vá VL-1 — Liêng (gid 5): danh sách Tố và nút Tố theo đúng trần của server** (làn Game bài 2 giao 14/12, lead cổng duyệt; hợp đồng
  Liêng §11.4 của làn đó, nhánh `portal/cards2`). Commit `eb90b6a13` (Hitclub `d1356d781`). Cùng tệp
  `subgames/lieng/scripts/T585/LiengController.ts` và cùng dòng ở hai client; hai bản chỉ khác đường import và đường dẫn VA.
  - Lỗi (đọc mã; ba bàn ví dụ ở [`../SO-LUAT-NHOM-A.md`](../SO-LUAT-NHOM-A.md) §14.3):
    - Mức trên cùng của danh sách Tố (`onBtnToClicked`) tính từ `cb` của nước không-úp cuối, không từ mức bàn. Ghế khác tính bằng chip
      còn, không trừ phần ghế đó còn phải theo. Ghế đã úp vẫn được tính.
    - Vì vậy ở ba bàn i / ii / iii client chào tới 9.800 / 4.900 / 4.400. Server chỉ nhận tới 1.800 / 2.900 / 3.900
      (`Games.Lieng/Round.cs:613-619`) và từ chối mức trên cùng ("Mức tố không hợp lệ.").
    - Nút Tố ẩn theo phần tăng của ghế vừa đi so với chip mình. Phép so đó có lúc ẩn nhầm, có lúc hiện ở chỗ không tố được. `701` mở
      cược thì không xét gì.
  - Vá:
    - Trần tính như server: min(chip mình + cược mình − M; lớn nhất trên các ghế khác chưa úp của chip + cược − M). M là mức bàn: `mb`
      server gửi ở `701` / `202`, không thì mức cược lớn nhất client đã thấy, tối thiểu là mức cược `b`.
    - Ghế đã úp lấy từ `fP.pS` 1 của `701` và `pS` 1 của `202`. Danh sách xoá ở `reset()`.
    - Danh sách Tố giữ cách dựng cũ (`b`, `2b`, … dưới trần, rồi chính trần), trên trần mới.
    - Mỗi `701` tới lượt mình, kể cả `701` mở cược: nút Tố hiện khi và chỉ khi trần > 0.
    - Bấm Tố lúc trần ≤ 0 (ví dụ vào lại bằng `202` đúng lượt mình): nút ẩn, không mở danh sách, không gửi `704`.
    - Dòng sau vá: ô `:91-94`; `reset` `:338-339`; `202` `:409-410` (mức bàn), `:435` (ghế úp); `701` `:834-837` (mức bàn), `:860` (ghế
      úp); nút Tố `:927-930`; `onBtnToClicked` `:1183-1191`; `portalRaiseCap` `:1218-1233`.
  - **Người chơi thấy gì khác:** mức trên cùng của danh sách Tố có thể nhỏ hơn trước, bằng đúng mức server nhận. Nút Tố ẩn khi không
    tố được, và hiện ở chỗ luật cũ ẩn nhầm (bàn v dưới đây). Theo lời chủ 14/12: luật ảnh không ghi thì theo backend, vá client.
  - Preview 14/12, Go88 `8451d7e16` và Hitclub `01a2352b6`, ra cùng số. Kịch bản chạy hàm thật của `LiengController` đã biên dịch trên bàn
    dựng tạm, khung như server gửi (`LiengFrames.cs` Acted / BettingOpened):
    - bàn i / ii / iii: trần 1.800 / 2.900 / 3.900; danh sách từ 100 tới đúng trần; bấm mức trên cùng ⇒ đúng một lệnh Tố với số đó;
    - bàn iv (trần 0): nút Tố ẩn. Bàn v (luật cũ ẩn nhầm): nút hiện, trần 400. Bàn vi (`701` mở cược, trần 0): ẩn. Bàn vii (`701` mở
      cược): trần 4.900. Bàn viii (nút đang hiện, trần 0): bấm ⇒ nút ẩn, không mở danh sách, không gửi gì;
    - đột biến (tính cả ghế đã úp): bàn i ra lại 9.800, nên phép thử thấy được ghế úp;
    - 0 lỗi, 0 promise bị từ chối; hàm gốc được trả lại sau phép thử.
    - Đối chứng trên hai bản build chưa vá (Go88 `b29a73f31`, Hitclub `d92db989d`): 9.800 / 4.900 / 4.400, đúng cột "Trần popup Go88"
      của §14.3. Bàn iv và viii hiện nút với mức tới 5.000; bàn v ẩn nút.
  - Chờ e2e trên server đời B (lead cổng 14/12): bấm mức trên cùng ⇒ server trả `701`, không popup lỗi. Cần server Liêng đời B (Giai
    đoạn 2 của làn Game bài 2); làn đó báo khi có.

- **Vá VXT-1 — Xì Tố (gid 7): nút bấm lại được sau lời từ chối** (làn Game bài 2; lead cổng duyệt 14/12, bắt buộc ở gói này; hợp đồng
  Xì Tố §11.3 của làn đó, nhánh `portal/cards2`). Commit `a3aaae20a` (Hitclub `9bbc41e47`, thư mục `T772`).
  - Lỗi: `handleErrorMessage` (`subgames/xito/scripts/T771/XiToController.ts:166-170` trước vá) chỉ hiện popup, `isClick` vẫn bật. Mọi
    nút đọc cờ này (Tố, Theo, Úp, Xem), nên sau một lời từ chối không bấm được gì tới hết 20 s. Hết giờ khi còn thiếu cược thì server
    úp hộ, người chơi mất ván.
  - Vá: `this.isClick = false;` ở đầu `handleErrorMessage` (`:167-169`), như VP-1 của Poker.
  - **Người chơi thấy gì khác:** sau popup lỗi bấm lại được ngay; trước đây phải đứng tới hết giờ.
  - Preview 14/12 (hai client): lời từ chối ⇒ popup "Mức tố không hợp lệ.", `isClick` false. Đối chứng trên hai bản build chưa vá:
    `isClick` vẫn true.
  - Chờ e2e trên server đời B (lead cổng 14/12): gửi `808` vượt trần rồi bấm Theo ⇒ `809` đi, `803` về. Cần server Xì Tố đời B.

- **Vá VXT-2 — Xì Tố: vào lại đúng lượt mình thì nút khớp tình huống** (làn Game bài 2; lead cổng duyệt 14/12, cùng gói với VXT-1;
  hợp đồng Xì Tố §15 mục 4). Commit `8451d7e16` (Hitclub `01a2352b6`).
  - Lỗi: vào lại bằng `202` đúng lượt mình (dòng mình `pS` 6), `setCardsForPlayer` gọi `cc.callFunc(this.nextTurn, …)`. Lời gọi đó chỉ
    tạo hành động mà không chạy, nên Theo / Xem / Tố giữ trạng thái mặc định. Bấm Xem khi phải theo thì bị "Bạn phải Theo hoặc Úp.".
  - Vá: khối tính nút của `nextTurn` chuyển nguyên văn sang `portalTurnButtons()` (`:421-449`). `nextTurn` (`:869`) và nhánh `pS` 6 của
    dòng mình ở `setCardsForPlayer` (`:1697-1700`) cùng gọi hàm này. Đồng hồ giữ như cũ: chạy theo phần còn lại.
  - Nhánh ghế khác của `setCardsForPlayer` có cùng một `cc.callFunc` không chạy. Nó vô hại nên không vá; đã báo làn Game bài 2.
  - **Người chơi thấy gì khác:** vào lại đúng lượt mình thì nút đúng (Xem hay Theo; Tố ẩn khi không tố được).
  - Preview 14/12 (hai client), bốn ca (phải theo; được xem; không tố được; thiếu tiền): nút sau `202` trùng từng ô với nút sau
    `nextTurn` (Theo, Xem, Tố, bảng, công cụ, `isClick`, `isDisTo`). Đồng hồ của `202` vẫn [12, 0,4], tức chạy theo phần còn lại.
    Đối chứng trên hai bản build chưa vá: sau `202` nút giữ mặc định (Theo, Xem, Tố, công cụ đều hiện; `isClick` true).
  - Tĩnh (cả ba vá, hai client): biên dịch TS 0 lỗi; không CR, không BOM. Tên chưa khai báo so với bản trước vá chỉ đổi ở `Math` (VL-1
    dùng `Math.max`, `Math.min`) và `cc` (VXT-2 bỏ một `cc.callFunc`).
  - Lượt editor (Go88 rồi Hitclub, lần lượt, khoá `editor-build` 22:19–23:02): 0 dòng "Backup unused meta file", builtin-extensions
    không đổi, cây sạch. Hai bảng băm của gói 14/12 không đổi.

- **Vá LD1 — `LoadingScene` không gọi `logDeviceURL` khi khoá rỗng** (lead cổng duyệt 14/12: cơ chế đo của nhà vận hành cũ, loại "được
  sửa thẳng", `CLAUDE.md` §7; e2e của làn Bàn game bài thấy). CHƯA LÀM — và từ 17/12 KHÔNG CẦN: đề xuất BỎ khỏi gói kế (dưới).
  - **17/12 — công tắc phía server thay vá này.** Hồ sơ đời B gửi `comingsoon: "logdevice"` cho cả hai client (`SimmsJsonProfile`;
    [`../THIET-KE-SANH-DOI-B.md`](../THIET-KE-SANH-DOI-B.md) §2.5; lead chọn cách 1). Client bỏ qua cả bốn chỗ gọi khi danh sách có
    `logdevice` (Go88 `T592/LoadingScene.ts:642`, `T606/GamePlayManager.ts:988`; Hitclub `T592/LoadingScene.ts:648`,
    `T606/GamePlayManager.ts:882`), kể cả chỗ của Hitclub mà vá này không chạm.
    - Dòng "Chỉ Go88: Hitclub đã kiểm đúng" cũ SAI: `getDeviceInfo` của Hitclub (`T606/GamePlayManager.ts:881-884`, gọi ở
      `T619/PopupDangNhap.ts:678` sau khi đăng nhập ở popup) không kiểm URL, cũng GET `"?fg=…"` trên chính origin.
    - Bỏ hay giữ làm lớp phụ: BỎ. Lý do: công tắc phủ cả hai client và cả bốn chỗ; bài `GenerationBRestTests`
      (`…_in_exactly_twenty_one_keys`) ghim khoá, gỡ khoá là đỏ; giữ vá là thêm một chỗ sửa client phải build và kiểm mà không bắt thêm lỗi nào.
    - Mục tha `LOG_DEVICE_DEFECT` của e2e (`e2e/genb-flow.mjs`, `e2e/genb-bigslot-flow.mjs`) chỉ tha, không đòi ⇒ không đỏ khi lỗi hết; gỡ
      được sau lần deploy có công tắc này.
  - Lỗi: `onUserInfoRespone` (`T592/LoadingScene.ts:640-645` ở `b29a73f31`; `:645-650` ở bản gốc) gọi GET
    `logDeviceURL + "?fg=" + fingerprint` khi khoá khác `null` / `undefined`.
    - Mặc định là `""` (`T606/GameConfigManager.ts:57`); chỉ bị ghi đè khi profile có khoá không rỗng (`:916`).
    - Vì vậy sau mỗi USER_INFO, trang gọi `/?fg=…` trên chính origin, nhận về `index.html`, và `GameHTTPManager` ném `SyntaxError` ở
      `JSON.parse` (`onreadystatechange`). Lỗi có từ bản gốc, không do vá nào của ta.
  - Sửa: ở `T592/LoadingScene.ts:642`, đổi `null != GameConfigManager.getInstance().logDeviceURL` thành
    `"" != GameConfigManager.getInstance().logDeviceURL`, giống đường thứ hai của chính client (`T606/GamePlayManager.ts:988`) và giống
    Hitclub (`T592/LoadingScene.ts:653`). Không đổi gì khác.
  - Không chọn cách đặt khoá trong profile thành một URL của ta (lead 14/12): client sẽ gọi URL đó sau mỗi USER_INFO mà không được gì.
  - Người chơi thấy gì khác: không. Chỉ mất một yêu cầu thừa và một lỗi console sau mỗi lần đăng nhập.
  - Cách kiểm sau lần build gộp kế:
    - e2e `cards` / `closed` của Go88: 0 yêu cầu `/?fg=`, 0 lỗi `SyntaxError … onreadystatechange`;
    - gỡ mục tha `LOG_DEVICE_DEFECT` trong `e2e/genb-flow.mjs`. Mục tha chỉ áp cho bản `b29a73f31` có bảng băm `d4af0dba…`: bản build
      khác mà còn lỗi này thì e2e đỏ.
  - Hợp đồng: [`HOP-DONG-DANG-NHAP.md`](HOP-DONG-DANG-NHAP.md), đoạn "`logDeviceURL` trên Go88".

- **L1 — Live đời B: ẩn TV** (lead cổng chốt 14/12, [`HOP-DONG-LIVE.md`](HOP-DONG-LIVE.md) mục 0 câu 5; làn Live đời B nêu; làn Client
  đời B ĐÃ LÀM `638326123`, Preview ĐẠT 14/12, chờ gói). Cùng một bản build với Hitclub (`../hitclub/VA-CLIENT.md`, cùng mục). Công tắc
  2305 / 2306 KHÔNG mở trước khi bản build có vá này phát hành. (L2 — ô lịch sử cược XĐ — BỎ: xem dưới.)
  - **L1 — ẩn TV khi game không có video (bảo mật, đi trước).** `setTVUrl()` chạy mỗi lần mở game: TX `T099/TXLiveController.ts:117` (và
    `:594`, `:769`), XĐ `T774/XDLiveController.ts:369` (và `:1682`). Nó dựng `homeUrl + urlHtml + "?token=" + <access token> + …`
    (`T099/TXLiveController.ts:1233-1272`, `T774/XDLiveController.ts:1538-1577`). Hai game không có video ⇒ profile không có
    `livestreamGames[gid]` ⇒ `urlHtml` rỗng ⇒ webview TV mở trang chủ của cổng với access token trong query, mỗi lần mở game.
    Sửa trong thân `setTVUrl` (trước vá TX `:1233-1235`, XĐ `:1538-1540`; sau vá TX `:1233-1247`, XĐ `:1538-1552`), để mọi chỗ gọi đều được:
    `urlHtml(gid)` rỗng (`StringUtil.isNullOrEmpty`) ⇒ gán `tivi.url = ""`, `disableTV(false)` (TV ra ngoài màn hình, y = 5000), tắt node TV.
    Gán `""` thay cho "không gán" (lead cổng duyệt): mọi chỗ bật TV lại đều hỏi `"" !== this.tivi.url` (TX `:560, :584, :1202`; XĐ `:1111,
    :1697, :1762`), `setTVCorner` gán `""` rồi gọi lại `setTVUrl(false)`; `reloadStream` chỉ bật lại node, node vẫn ngoài màn hình. Có
    `urlHtml` ⇒ như cũ.
  - **L2 — ô lịch sử cược XĐ Live: BỎ** (lead cổng 14/12 tối). Popup `LSCViewXDLive` / `LSCViewXDLive2` không có cột "Kết quả" (chỉ Phiên /
    Thời Gian / Tổng Cược / Tiền Thắng / Chi Tiết Chơi); `lbResult2` đè lên "Chi Tiết Chơi". Ô "Chi Tiết Chơi" hiện NGUYÊN VĂN
    `game_your_bet` (`T774/LSCXDLiveItem.ts:15-19`) ⇒ server ghi kết quả trong chữ đó, hai dòng (`HOP-DONG-LIVE.md` §5); làn Client đời B đã
    Preview chuỗi dài nhất ĐẠT. Không vá client.
  - **Người chơi thấy gì khác**: khung TV của TX Live và XĐ Live trống (ẩn) thay cho trang chủ thu nhỏ trong khung.
  - Cách kiểm (Preview): profile không `livestreamGames` ⇒ mở TX Live, XĐ Live ⇒ 0 iframe, 0 yêu cầu mang token, 0 lỗi, 0 vi phạm CSP; profile
    có `livestreamGames[gid].urlHtml` ⇒ TV gán như cũ (ĐẠT 14/12 ở cả hai client).

- **Vá L1 — Live Tài Xỉu / Xóc Đĩa đời B: game không có video thì không có TV (bảo mật)**: phần làm và đo của làn Client đời B; đặc tả
  của làn Live ở mục ngay trên (lead cổng 14/12, theo commit `f243a4fa` của
  nhánh `portal/live-genb`: hợp đồng Live của Go88 trên nhánh đó, mục 0 câu 5). Commit `638326123` (Hitclub `5e696be41`). Công tắc
  2305 / 2306 không mở trước khi bản build có vá này phát hành.
  - Lỗi:
    - `setTVUrl()` chạy mỗi lần mở game: TX `T099/TXLiveController.ts:117`, `:570`, `:594`, `:769`; XĐ `T774/XDLiveController.ts:369`,
      `:1694`, `:1758`. Nó dựng `homeUrl + urlHtml + "?token=" + <access token> + …`.
    - Hai game đời B không có video ⇒ profile không có `livestreamGames[gid]` ⇒ `urlHtml` rỗng ⇒ khung TV mở trang chủ của cổng, access
      token nằm trong query.
    - Một mục `livestreamGames[gid]` thiếu `urlHtml` thì `getLiveUrl` ném lỗi (`includes` của `undefined`).
  - Vá trong thân `setTVUrl`, nên mọi chỗ gọi đều được: TX `T099/TXLiveController.ts:1233-1247`, XĐ `T774/XDLiveController.ts:1538-1552`
    (dòng mới TX `:1234-1245`, XĐ `:1539-1550`). Hitclub: TX `T099/TXLiveController.ts:1226-1240` (mới `:1227-1238`), XĐ
    `T775/XDLiveController.ts:1538-1552` (mới `:1539-1550`).
    - `urlHtml(gid)` rỗng ⇒ `tivi.url = ""`, `disableTV(false)` (TV ra khỏi màn, `y` 5000), tắt node TV, thoát.
    - Có `urlHtml` ⇒ như cũ.
  - Khác `f243a4fa` một chỗ, lead cổng duyệt 14/12: đặc tả ghi "không gán `tivi.url`"; vá gán `""`. Lý do:
    - mọi chỗ bật lại TV đều hỏi `"" !== this.tivi.url`: TX `:560`, `:584` (⇒ `enableTV` `:585`), `:1202`; XĐ `:1111`, `:1697`, `:1762`.
      `""` làm chúng hiểu là không có TV. Không gán thì `url` giữ giá trị cũ (ví dụ `about:blank` sau lần đóng trước, TX `:760`), và các
      chỗ đó bật TV lại;
    - `reloadStream()` (TX `:1226-1232`, XĐ `:1462-1467`) tắt rồi bật node TV khi socket mở lại. Vì vậy vá thêm `disableTV(false)`: node
      bị bật lại vẫn ở ngoài màn và không có `url`, người chơi không thấy.
  - **Người chơi thấy gì khác:** khung TV của Tài Xỉu Live và Xóc Đĩa Live trống (ẩn), thay cho trang chủ thu nhỏ trong khung.
  - Preview 14/12, hai client ra cùng số. Kịch bản chạy hàm `setTVUrl` thật đã biên dịch, của cả TX và XĐ, trên TV dựng tạm; token giả
    `TESTTOKEN`:
    - profile không có `livestreamGames` ⇒ `url` "", node tắt, `y` 5000, không ném lỗi;
    - mục thiếu `urlHtml` ⇒ cũng ẩn, không ném lỗi;
    - có `urlHtml` ⇒ `url` như cũ, kèm token;
    - đường thật: prefab `resources/MiniG/TxGameLive.prefab` gắn vào cảnh (tự gọi `setTVUrl` ở `onLoad`), profile không có game ⇒
      0 iframe, 0 yêu cầu mang `token=`, TV ẩn;
    - 0 lỗi, 0 promise bị từ chối, 0 vi phạm CSP.
    - Đối chứng trên hai bản build chưa vá (Go88 `b29a73f31`, Hitclub `d92db989d`):
      - TV nhận `<origin>?token=TESTTOKEN&…`;
      - prefab thật dựng 1 iframe hiện trên màn và 1 yêu cầu mang token;
      - mục thiếu `urlHtml` ném lỗi.
- **L2 — ô kết quả của lịch sử cược Xóc Đĩa Live: BỎ** (lead cổng chốt 14/12). Commit `ddffc5457` đã được revert bằng `c923120f4` (Hitclub
  `844ea2813` bằng `78d8580c4`). `LSCXDLiveItem.ts` của hai client trùng bản build (`b29a73f31`, `d92db989d`).
  - Đặc tả `f243a4fa` (cùng hợp đồng, mục 0 câu 7) cho ô "Kết quả" ghi số đỏ / trắng và Chẵn / Lẻ vào `lbResult2`.
  - Lý do bỏ: popup lịch sử XĐ Live không có cột Kết quả.
    - `resources/Popup/LSCViewXDLive.prefab` (`showPopupLSCXDLive`, `T641/CommonPrefabsManager.ts:1733-1753`) và `LSCViewXDLive2.prefab`
      chỉ có các cột Phiên / Thời Gian / Tổng Cược / Tiền Thắng / Chi Tiết Chơi. Popup Bầu Cua Live thì có "Kết Quả".
    - Nhãn `lbResult2` ("LbKetQua copy", chép từ ô Tài Xỉu) nằm ngay trên chữ "Chi Tiết Chơi". Vá L2 ghi đúng chữ, nhưng chữ đè lên chữ
      cược ("3 Đỏ - 1 Trắng / Lẻ" chồng lên "Đặt Lẻ 10.000"). Ảnh Preview: `H:\clients\_anh-preview\l2-xoc-dia-live\l2-go88-preview-de-chu.png`.
  - Thay bằng phía server: làn Live ghi dòng kết quả vào `game_your_bet`. Ô "Chi Tiết Chơi" hiện nguyên văn `game_your_bet`
    (`T774/LSCXDLiveItem.ts:19`, không tách chữ như Tài Xỉu).
    - Thử trên popup thật với `game_your_bet` = "Đặt Lẻ 10.000\nKết quả: 3 Đỏ - 1 Trắng (Lẻ)", không gửi `result` ⇒ hai dòng gọn, không
      đè, ở cả hai client. Ảnh: `H:\clients\_anh-preview\l2-xoc-dia-live\l2-go88-preview-ket-qua-trong-chi-tiet.png` và
      `l2-hit-preview-ket-qua-trong-chi-tiet.png` cùng thư mục, kèm kịch bản `l2-popup-alt.js`.
    - Giới hạn của ô: rộng 450, cỡ chữ 20, tự giãn chiều cao, hàng cao 84 ⇒ tối đa 2 dòng. Khi `tsId` "1" ô hẹp lại còn 370 để chừa nút
      Chi Tiết (`T774/LSCXDLiveItem.ts:49-55`).
  - **Người chơi thấy gì khác:** không có gì từ phía client. Dòng kết quả trong "Chi Tiết Chơi" đến từ server.
  - Chữ dài nhất của làn Live, đo 14/12 trên hai bản build 14/12 (ô và prefab trùng HEAD), Go88 = Hitclub:
    - ô rộng 450 (`tsId` "0"): cả 6 chuỗi 2 dòng, nằm trong hàng;
    - ô rộng 370 (`tsId` "1"): chuỗi hoàn 9.007.199.254.740.991 (2^53 − 1) ra 3 dòng (cao 57), vẫn trong hàng 84; các chuỗi khác 2 dòng.
    - Không cần rút gọn số tiền; đã báo làn Live.
- **Vá C-1 — Go88 / Hitclub: bỏ socket TechPlay mặc định của nhà cung cấp live cũ** (Pha 3 lượt 1, lead cổng duyệt trước 14/12, xác nhận
  15/12). Commit `6c6370ff7` (Hitclub `7c84fc633`). `T606/GameConfigManager.ts:285` (Hitclub `:269`): `socketTechPlay` từ
  `wss://gs.gameland.vip/socket` thành `""`.
  - Vì sao vá dù không có đường [ĐO lượt 0, trên hai bản build 14/12]: `LoadingScene` chép giá trị này vào `WSTechPlayHandle.urlServer`
    (`T592/LoadingScene.ts:773`, Hitclub `:795`), nhưng không gì quay số nó.
    - Không chỗ nào gọi `connect` / `startConnect` / `reConnect` của handler này.
    - `update()` riêng của nó (`T642/WSTechPlayHandle.ts:139-146`, Hitclub `T643` `:136-143`) không ai gọi:
      `T589/MiniGameNode.ts:736-740` (Hitclub `:731-735`) chỉ gọi 5 socket khác.
    - `onWSClose` / `_fallbackToOldHostFromAttest` của lớp cha cần một socket đã mở.
    - TX Live / XĐ Live chỉ gọi `connectSocket()` (`T099/TXLiveController.ts:293`, `T774/XDLiveController.ts:856`; Hitclub `:291`,
      `T775` `:856`). Hàm đó chỉ gửi trên socket đang mở; đo với token giả: 0 socket, chỉ bật `isNeedLogin`.
    - Socket Live của cổng nói giao thức khác, nên profile không gửi `socketTechPlay`. Ô sảnh 2305 / 2306 là `LiveMini`, chỉ hỏi
      `checkNetWorkOk` (`T589/LobbyGameLaunchHandler.ts:139-144`).
  - Không thêm chặn trong `startConnect` (lead cổng 15/12): không có đường gọi.
  - **Người chơi thấy gì khác:** không.
- **Vá C-2 — chỉ Hitclub: bỏ socket Keno mặc định** (Pha 3 lượt 1): ghi ở mục "Chờ gói" của [`../hitclub/VA-CLIENT.md`](../hitclub/VA-CLIENT.md).
  Go88 vốn đã `kenoSocket = ""` (`T606/GameConfigManager.ts:240`).
- Tĩnh (L1, hai client): biên dịch TS 0 lỗi; không CR, không BOM. Tên chưa khai báo so với bản trước vá: không đổi.
- Lượt editor (Go88 rồi Hitclub, lần lượt, khoá `editor-build` 23:11–23:38): 0 dòng "Backup unused meta file", builtin-extensions không
  đổi, cây sạch. Hai bảng băm của gói 14/12 không đổi (Go88 `d4af0dba…`, Hitclub `241d60ee…`).

### Đề xuất cho chủ, chưa làm

- **Bảng hũ ẩn Tài Xỉu khi quỹ dưới 1.000.000.000** (lead cổng 14/12, Pha 3 C6; người chơi thấy ⇒ phải chủ duyệt, `CLAUDE.md` §7).
  - `assets/_frompack/configJackpotsNode.json` dòng 26, 253, 441, 649: dòng Tài Xỉu (`gameIdJackpot` "100") có `"min": 1000000000`
    ở cả bốn bảng. `T588/JackpotContent.ts:79-82` ẩn một dòng khi số của nó nhỏ hơn `min`.
  - Mầm hũ Tài Xỉu chủ chốt 14/12 là 50.000.000 (V577). Vì vậy bảng hũ không hiện Tài Xỉu cho tới khi quỹ đạt 1e9 — với mức góp 1%,
    gần như không bao giờ. Icon Tài Xỉu ở sảnh vẫn hiện số (khung `10000`, Pha 3 C6).
  - Cách sửa nếu chủ muốn: hạ `min` của bốn dòng đó (ví dụ về 50.000.000), hoặc bỏ ô `min`. Sửa cấu hình, không sửa mã. Cùng đề xuất
    với `../hitclub/VA-CLIENT.md`.
  - Không đổi gì phía server.
- **Hai ảnh luật Phỏm ghi ngược nhau ở ù tròn, ù khan — biết, chưa vá ảnh** (lead cổng 14/12; ảnh người chơi thấy ⇒ phải chủ duyệt,
  `CLAUDE.md` §7).
  - `assets/resources/Help/luatCHoiPhom.png` (ảnh 1) ghi "Ù tròn: X10 lần tiền cược", "Ù khan: X5 lần tiền cược";
    `assets/resources/Help/luatCHoiPhom_2.png` (ảnh 2) ghi "Ù tròn: X5", "Ù khan: X10".
  - Server theo ảnh 1: 10 / 5 (lead cổng chốt 14/12, [`../SO-LUAT-NHOM-A.md`](../SO-LUAT-NHOM-A.md) §17.1). Ảnh 1 cũng khớp ảnh Sunwin.
  - Lead cổng hỏi chủ có cho thay ảnh 2 (sửa hai con số cho khớp ảnh 1) không. Chưa sửa gì. Cùng đề xuất với `../hitclub/VA-CLIENT.md`.

### Còn lại cho Pha 3 — host bên thứ ba trong mã game

Các host này chỉ được gọi khi người chơi mở game đó, hoặc khi profile có khoá của game đó. Chưa vá.

| Nhóm | Tệp | Host | Khi nào chạy |
|---|---|---|---|
| C5 (live casino) | `T067/C5GameAdapter.ts:55-128`, `subgames/c5_*` (7 game) | `*.stgame.win`, `*.sgame.us`, `streamingtp.com`, `nanocosmos.de`, `chatbox.live`, `vergo.dev`, `gameland.today`, `s2-tool.com` và vài miền khác | mở game C5 |
| C6 | `T790/C6_CAPY_NetworkConfig.ts:9-24`, `T778`, `subgames/c6_football` | `c6gamestag.win`, `syzcgemas.net`, `c6-gbrand*.stgame.win` | mở game C6 |
| Sportsbook (Volta đã gỡ ở V14) | `T711/SbConfigManager.ts:95` (URL setting), `T695/SbEventJPConfig.ts:4-7` (jackpot), `subgames/sportsbook/scripts/T707/SbG1Scene.ts:17` (cấu hình trên GitHub, scene sảnh không đi qua [ĐO], xem V14) | `sb21.net`, `sportb2.com`, `raw.githubusercontent.com` | mở Sportsbook (sảnh vào `SbLogin`, `T063/GameDefine.ts:110`) |
| TX Live, XĐ Live | `T100/TaiXiuLiveApiRequestHander.ts:13`, `T774/XDLiveApiRequestHander.ts:13`; socket `T606/GameConfigManager.ts:285` | `gs.gameland.vip` | REST lấy `urlTXLive` / `urlXDLive` của profile; socket TechPlay: không gì quay số, mặc định bỏ ở vá C-1 (lượt 0 dưới) |
| Keno | `T126` | `keno.vngapi.info`, `wspub-keno.ggclick.net` | mở Keno |
| Lô Đề | `T590/LodeRequestHander.ts:13` | `api-sg.apixld.com` (bị thay bằng `urlLode` của profile) | mở Lô Đề |
| Number game | `T644/NumberGameController.ts:160` | `nbg.vngapi.info`, `dev-webnbg.gamingon.net` (bị thay bằng `numberGameApi`) | mở game số |
| Nạp code | `T636/NapCodePay.ts:445`, `NapCodePay3.ts:400`, `NapCodePayExtProvider.ts:434` | `w001gw-pm.sgame.us` | không có đường người chơi: nút ẩn (lượt 0 dưới) |
| RMC (gỡ ở C1, chờ gói) | `T607/RMCTradingAppConfig.ts:5-28` (trước C1), 24 URL | `hit-exchange.sgame.us`, `web.hitclub.fun` | sau mỗi lần đăng nhập (nhắc lệnh rút P2P, xem C1 ở mục "Các vá trong bản build này") và khi đóng `PopupRut`; `T722`, `T730`, `T731`, `T734` cũng đọc `getTradingAppConfig`. Tệp CSV chữ trên `web.hit.club` lúc khởi động: đã gỡ (vá 10) |
| Trợ giúp | `T631/PopupHelp.ts:17` | `gamebai.club` (webview) | mở popup luật |
| Liên kết người chơi bấm | `T615`, `T626`, `T622`, `T628` | `apps.apple.com`, `play.google.com`, `telegram.org`, `t.me`, `one.one.one.one` | bấm nút; đo và vá ở lượt 2 (dưới) |
| Công cụ thử của chủ cũ | `T734/TestDataService.ts:27`, `T641/TestLayerPopup.ts:20` | `gw-staging.stgame.win`, `www.google.com` | không có đường (lượt 0 dưới) |

Đo lại (64 host sau khi bỏ host tài liệu và giấy phép; 65 trước vá 10, bớt đúng `web.hit.club`):
`git grep -I -o -E "(https?|wss?)://[A-Za-z0-9.-]+\.[A-Za-z]{2,}" HEAD -- 'assets/*.ts' 'assets/*.js'`

Sau gói vá 2 (`05420e26a`), số host không đổi: `raw.githubusercontent.com`, `sb21.net`, `sportb2.com` vẫn còn ở Sportsbook (bảng trên).

#### Lượt 0 — đo đường người chơi (15/12, lead cổng duyệt kế hoạch Pha 3 ngày 14/12)

Đo trên hai bản build 14/12 (Go88 `b29a73f31`, Hitclub `d92db989d`). Cách đo:
- máy chủ tĩnh của làn, CSP như cổng (`connect-src 'self' wss://<host>`);
- probe bắt sự kiện `securitypolicyviolation` (yêu cầu bị CSP chặn không hiện trong nhật ký mạng), mọi `WebSocket`, XHR, `fetch`,
  `window.open`;
- token giả để qua cửa đăng nhập. Go88 và Hitclub ra cùng kết quả ở mọi mục.

Kết quả:
- Khởi động tới màn đăng nhập: 0 vi phạm CSP, 0 yêu cầu ra ngoài origin.
- Nạp lần lượt mọi cảnh có tên trong sảnh đóng gói (Go88 nạp được 34 / 37 tên, Hitclub 50 / 53). Yêu cầu ra ngoài origin duy nhất:
  `SbLogin` → `GET https://gali.sb21.net/setting?agentId=1`, CSP chặn. Đó là C-4: giữ V14, e2e ghim (mục C-4 cạnh V14).
  - Năm socket nội bộ (bài, mini, Live, …) đều trỏ về chính origin hoặc rỗng.
  - Cảnh Ktek (`g99xx`, `R39xx`, `R7994`) chỉ đo tới cảnh nạp của chúng (`…L`).
- **[CHƯA ĐO]**, đo lại ở e2e có đăng nhập thật của lần build gộp:
  - `R3998`: không đăng nhập thật thì cảnh lặp lỗi `exitGame` liên tục và làm sập trình duyệt đo;
  - `g9967`, `ChanScene`: không có trong bản build (Cocos báo lỗi 1209);
  - phần sau cảnh nạp của các game Ktek.
- Nạp code (`w001gw-pm.sgame.us`, C-7): không có đường người chơi.
  - Các nút `btnTestNotify`: Go88 có 2 trong `resources/TX/PopupNap.prefab`; Hitclub có 2 trong `resources/NapRut/PopupNap.prefab` và 2
    trong `PopupRut.prefab`.
  - Nút nào cũng tắt trong prefab, dưới `TabCodePay` và `layerCodepay1|2` cũng tắt. Dựng popup thật: `activeInHierarchy` false.
  - Ngoài `cc.Button` và `AnalyticButtonHelper` của chính nút, không thành phần nào giữ tham chiếu tới nút; không mã nào nhắc tên nó.
  - Gọi thẳng `onTestNotifyClick`: `NapCodePay` và `NapCodePayExtProvider` gửi POST kèm `session_id`, CSP chặn. Không vá (lead cổng 15/12).
- Socket TechPlay (`gs.gameland.vip`): không gì quay số. Vá C-1 vẫn bỏ giá trị mặc định (mục "Chờ gói").
- Keno, chỉ Hitclub (`wspub-keno.ggclick.net`): socket chỉ mở sau xác thực, mà xác thực không qua. Vá C-2 (mục "Chờ gói" của
  [`../hitclub/VA-CLIENT.md`](../hitclub/VA-CLIENT.md)).
- C5, C6: không có ô sảnh; không lệnh nạp cảnh nào nhắc tên cảnh của chúng ngoài bảng tên (`T063/GameDefine.ts:138-150`,
  `_bundle/GameBundleConfig.ts`). C5 chỉ được cài khi profile có `c5Config` (`T606/GameConfigManager.ts:1298-1302`); cổng không gửi.
- Công cụ thử của chủ cũ:
  - `TestLayerPopup` chỉ dựng khi profile có `cfTestCon.enable` (`T592/LoadingScene.ts:781-794`; mặc định `enable: false`,
    `T606/GameConfigManager.ts:403-404`). Cổng không gửi `cfTestCon`.
  - `TestDataService` chỉ nằm trong cảnh `TA/Tests/TestData.fire` (có trong bundle `main`); không mã nào nạp cảnh đó.
- Lô Đề, Lô Đề siêu tốc, game số, LiveStream: mở cảnh không gửi gì ra ngoài origin. Lô Đề siêu tốc mở socket về chính origin.
- Còn lại cho lượt 2: một danh sách câu hỏi cho chủ (liên kết người chơi bấm: Facebook, Telegram, `one.one.one.one`, trang băm MD5 / SHA-256;
  và `taiApp` của Hitclub). Lead cổng gửi một lần.

#### Lượt 2 — liên kết người chơi bấm (lead cổng chốt 15/12)

Đo trên Go88 `6c6370ff7` và Hitclub `7c84fc633`, đọc mã và prefab (trạng thái `active`, `interactable` trong prefab, điều kiện bật trong mã);
D-1 và D-3 đo thêm trên trình duyệt (mục "Chờ gói" sau bản build `6c6370ff7`, cuối tệp). Profile cổng không gửi `urlFp`, `facebook_url`,
`support_telegram_url`, `botTelgramURL`, `botTeleName`, `bannerInfo`, `remoteconfig`, `configOTPTeleReward`: `git grep` trong `backend/src`
(`*.cs`, `*.json`) ra 0 dòng mỗi khoá. Hitclub chỉ khác ở những chỗ ghi rõ.

- **D-1 Facebook / Telegram ở menu Hỗ trợ — vá** (mục "Chờ gói" cuối tệp).
  - Trước vá: `urlFp` và `support_telegram_url` rỗng ⇒ `initSupportButtons` (`T589/LobbyViewController.ts:616-644` trước vá) đặt
    `interactable = false` cho `IconFb`, `IconTelegram`. Nút có transition SCALE, không autogray ⇒ trông bình thường, bấm không ăn.
  - Hitclub: `setSupportButton` (`T589/LobbyViewController.ts:629-635` trước vá) chỉ chạy khi liên kết khác rỗng, nên với `""` nó không đụng
    gì; `IconFb`, `IconTelegram` đã có `interactable` false sẵn trong prefab sảnh. Kết quả như Go88 (đo: hiện, `interactable` false, opacity 255).
  - Ẩn luôn mục "Cộng đồng" (`boderSetting/IconHoTro`) thì để một ô trống chừng 85 px giữa hai vạch, vì `boderSetting` không có Layout
    (Hitclub cũng không). Lead cổng chọn cách (c): giữ mục, bấm ra toast.
  - Đường khác tới `onClickMenuListHoTro`: `T614/PopupRemoteBanner.ts:166-167`, action `support247` của popup banner. Popup này lấy action
    từ `remotePopupBanner.popupOpenID` (`:57`), tức khoá `remoteconfig` của profile (`T606/GameConfigManager.ts:993`, `:1006-1007`; Hitclub
    `:1021-1022`), và được mở từ `T588/BannerActionHandler.ts:62`, `T587/TabEventController.ts:103`. Cổng không gửi `remoteconfig` ⇒ **hiện
    không tới được từ cổng**.
  - `support247` của `T588/BannerActionHandler.ts:91-92` gọi `headerUi.onClickMenu` (mở menu), không phải hàm này.
  - BannerAction của cổng (`backend/src/Platform.Infrastructure/Lobby/BannerCommands.cs:8-16`): `Nothing`, `Link`, `Game`, `Deposit`,
    `Withdrawal`, `PhoneActivation`. `CommandOf` (`:72-79`) ra `""`, `*openurl*…`, `banner_game_NN_`, `banner_slot_NNN`, `banner_cashin`,
    `banner_cashout_`, `banner_activate`: lệnh của banner sảnh (`fetchBanner`, `BannerView`), không qua `BannerActionHandler`. Không có
    `support247`.
- **D-2 Telegram trong Bảo mật — không vá.** Ba đường tới `PopupBaoMat`, đường nào cũng bị chặn (đọc mã và prefab):
  - `PopupUserInfo.onBtnBaoMatClicked` (`T626/PopupUserInfo.ts:260-273`, Hitclub `T627`): cần `botTeleName` (cổng không gửi), thiếu thì toast
    "Tính năng sắp ra mắt". Không prefab hay cảnh nào gọi hàm này (`git grep` trong `*.prefab`, `*.fire`: 0).
  - Banner action `otp` (`T588/BannerActionHandler.ts:102-103`): banner lấy từ profile `bannerInfo`, thiếu thì từ
    `_frompack/configBanner.json` (`T588/BannerController.ts:64-73`). Tệp đó (hai client như nhau) chỉ có một banner, `support247`, không có ô
    `action` ⇒ `isEnabledForPlatform` (`:74-80`) bỏ ⇒ không banner nào hiện.
  - Chỉ Hitclub: `PopupRewardTeleOTP` (`T624/RewardTeleOTPManager.ts:28`), cần `configOTPTeleReward` (`T606/GameConfigManager.ts:1165`; cổng
    không gửi).
  - Trong `LayerUserSecurity` (`T626/LayerUserSecurity.ts:29-33`): tab Telegram chỉ hiện khi `UserInfo.isActiveTelegramOTP`.
- **D-3 one.one.one.one — vá** (mục "Chờ gói" cuối tệp).
  - `PopupDownloadAppLoyalty` còn chữ HIT.CLUB và 1.1.1.1 nhưng không còn đường tới trên web (sau vá D-3).
  - **Chờ backend:** khi cổng có Loyalty, bản web gọi `requestClaimReward` như bản native và gỡ vá D-3.
- **D-4 trang băm MD5 / SHA-256** (`md5hashgenerator.com`, `sha256generator.com`; chỉ trong popup luật Ktek RNG 3998 / 3919 / 3932 và C6
  bóng đá): không làm; xét lại khi cổng làm 3998 / 3919 / 3932 / C6.
- **C-3 `taiApp` mặc định của Hitclub — vá** (chỉ Hitclub, mục "Chờ gói" của [`../hitclub/VA-CLIENT.md`](../hitclub/VA-CLIENT.md)). Go88 đã
  là `""` từ gốc.

## Bản build `6c6370ff7` — gói vá 15/12 (2026-12-15)

Lead cổng ra lệnh 15/12: build gói kế ngay (L4a–L4c đã lên main), e2e đầy đủ có ghim C-4, build lần lượt từng cổng. Bản này gom các vá
của mục "Đã vào bản build `6c6370ff7` (chờ gói từ sau bản build `b29a73f31`)" ở trên: VL-1, VXT-1, VXT-2, L1, C-1. L2 đã revert (`c923120f4`).
- Commit `6c6370ff743a35dac7c4a40afffb798a3c06b984`, nhánh `portal/go88-m1`.
- Build ra thư mục ngoài dự án: `H:\clients\_build\go88-1512\web-mobile` (`buildPath=../_build/go88-1512`). Thư mục `build/` của bản
  `b29a73f31` giữ nguyên tới khi bản đó được phát hành.
- **ĐÃ PHÁT HÀNH 17/12** (chủ duyệt; NHAT-KY "Lead: phát hành hai bản client ứng viên"). Trước đó: Lead cổng gom bản này với bản Hitclub cùng gói, trình chủ. Chủ duyệt trực tiếp.

### Kết quả build và trình duyệt (bản build `6c6370ff7`, 2026-12-15)

Build bằng dòng lệnh như bản trước (`platform=web-mobile;debug=false;md5Cache=true;buildPath=../_build/go88-1512`), 00:48:25–03:07:38,
exit 0. Khoá `editor-build` của văn phòng chung do làn giữ; chỉ một editor chạy.
- Tải máy (mẫu 5 phút, 28 mẫu): CPU trung vị 93 %, 15 mẫu từ 90 % trở lên; RAM trống 0,7–8,8 GB trên 31,8 GB; editor dùng 0,2–8,5 GB.
- Kiểm trước build đạt hết: editor chính hãng, cây sạch, `temp/` đã xoá.
- Kiểm sau build đạt:
  - builtin-extensions không đổi; HEAD không đổi; cây sạch;
  - nhật ký 1 036 dòng, "Generating html" đúng 1 lần, 0 dòng `error` / `failed` ngoài các dòng đã biết, 58 gói;
  - 12 308 tệp, 0 dấu `RB_INIT` / `rbInitialization` / `RB1003`;
  - `index.html` không script nội tuyến, 8 `script src` đều có tệp;
  - `app-config.json` ở gốc, không có `IPMaster1`; không `config-enc-v2.json`, không wasm.
- Bảng băm. Lệnh: `cd H:/clients/_build/go88-1512/web-mobile && find . -type f -print0 | LC_ALL=C sort -z | xargs -0 sha256sum -b > ../sha256.txt && sha256sum ../sha256.txt`
  ⇒ `cab7c1177d72e13667e86792be807c147ff132b0dfe90cd9de70a218c4bc289e`. Băm lại sau mọi lượt trình duyệt: không đổi.
- So với bản build `b29a73f31` (bảng `d4af0dba…`):
  - 12 299 tệp trùng từng byte, engine trùng;
  - khác nội dung: `index.html` (trỏ tên băm mới của `main` và `settings`);
  - đổi tên băm: 8 tệp cũ thành 8 tệp mới: `main.*.js`, `settings`, index và config của ba bundle `main`, `lieng`, `xito`;
  - đúng các bundle chứa 5 tệp nguồn đổi từ `b29a73f31`: `T099/TXLiveController.ts`, `T774/XDLiveController.ts`,
    `T606/GameConfigManager.ts` (bundle `main`), `LiengController.ts`, `XiToController.ts`.
- Thư mục `build/` của bản `b29a73f31` băm lại sau build: vẫn `d4af0dba…`, 12 308 tệp, trùng từng dòng.
- Cạm bẫy của bộ kiểm: lần chạy đầu, bước băm báo FAIL. Python gọi `bash` theo tên, Windows tìm `System32\bash.exe` (WSL) trước PATH,
  và WSL không `cd` được `H:/`. Bộ kiểm giờ gọi Git Bash bằng đường dẫn đầy đủ. Lỗi báo to, không nói dối.

Trình duyệt dưới CSP cổng: máy chủ tĩnh của làn, `connect-src 'self' wss://<host>`, `127.0.0.1:8094`, mỗi lượt nạp trang mới. Cùng
kịch bản như Preview; module đọc bằng `window.__require`.
- C-1, trước (bản `b29a73f31`) / sau (bản này):
  - `GameConfigManager.socketTechPlay`: `gs.gameland.vip` / rỗng. `WSTechPlayHandle.urlServer`: `gs.gameland.vip` / rỗng.
  - Đường mã có chạy: ở cả hai bản, TX Live và XĐ Live gọi `connectSocket()` 1 + 1 lần, `sendData` 2 lần; 0 WebSocket, 0 vi phạm CSP,
    0 yêu cầu ra ngoài origin.
  - Dấu trong bundle `main`: bản cũ có `this.socketTechPlay="wss://gs.gameland.vip/socket"`, bản này `this.socketTechPlay=""`.
  - `gs.gameland.vip` còn 2 lần trong bundle `main`, như bản cũ: `rootUrl` của API TX Live / XĐ Live (bảng Pha 3 ở trên). Lúc chạy, REST
    đi về chính origin (`round/running/v2`).
- VL-1: 9 bàn ra đúng số của Preview 14/12.
  - Trần 1.800 / 2.900 / 3.900; bàn iv và vi ẩn nút; bàn v hiện nút, trần 400; bàn vii trần 4.900.
  - Bàn viii: bấm ⇒ nút ẩn, không gửi gì.
  - Đột biến tính cả ghế úp vẫn ra 9.800. 0 lỗi.
- VXT-1: `isClick` từ true về false sau lời từ chối; popup "Mức tố không hợp lệ." vẫn hiện.
- VXT-2: bốn tình huống (theo, xem, không tố được, thiếu chip), hàng nút sau `202` trùng hàng nút của `nextTurn`. 0 lỗi.
  - Cạm bẫy: cờ "đã vá VXT-1" của kịch bản dò chuỗi `isClick = false` trong mã hàm. Bản build rút gọn thành `this.isClick=!1`, nên cờ
    báo "chưa vá" trong khi hành vi đã vá. Kịch bản giờ nhận cả hai dạng; hành vi (true → false) mới là phép đo.
- L1, Tài Xỉu và Xóc Đĩa Live:
  - profile không có game ⇒ URL rỗng, TV tắt; có video ⇒ URL `/tv/live.html?token=…`, TV bật;
  - prefab `TxGameLive` thật: 0 iframe, 0 yêu cầu vé.
  - L2 đã gỡ: ô kết quả trống như bản gốc.
- Quét cảnh và ghim C-4 (mục C-4 cạnh V14):
  - 5 trang, 36 cảnh chạy, 34 nạp được: 37 tên của lượt 0, bỏ `R3998`.
  - Mỗi lượt khởi động: 0 vi phạm CSP, 0 yêu cầu ra ngoài origin.
  - Đúng 1 vi phạm CSP: `SbLogin`, `connect-src`, `gali.sb21.net`, `/setting`. Yêu cầu ra ngoài origin duy nhất là chính XHR đó.
    Ghim: ĐẠT.
  - Đột biến:
    - thêm một `fetch` tới host lạ ⇒ ĐỎ (vi phạm lạ, yêu cầu lạ);
    - bỏ trang có `SbLogin`, hạ ngưỡng còn 29 để chỉ còn lý do đó ⇒ ĐỎ (vi phạm đã biết 0 lần; `SbLogin` không nạp);
    - chạy lại bộ thật ⇒ ĐẠT.
- Các mục [CHƯA ĐO] của lượt 0, đo lại:
  - `g9967`, `ChanScene`: vẫn Cocos 1209, không có trong bản build.
  - `R3998` và phần sau cảnh nạp của Ktek: vẫn **[CHƯA ĐO]**. Cần đăng nhập thật; máy thử của làn không có backend
    (`POST /api/user/auth` 404). Đo được khi bản build chạy trên một cổng có backend.

### Đã phát hành 26/12 trong gói X (chờ gói từ sau bản build `6c6370ff7`)

Mỗi vá một commit trên nhánh `portal/go88-m1`, sau `6c6370ff7`. Bốn vá đầu commit sau khi bản build Hitclub `7c84fc633` xong (trong lúc build,
hai cây client đứng yên), rồi Preview kèm đối chứng (lead cổng duyệt 15/12); B5.3, D-CAM và FAQ-1 thêm sau, cùng ngày. Hitclub có cùng các vá, cộng C-3
(mục cùng tên của [`../hitclub/VA-CLIENT.md`](../hitclub/VA-CLIENT.md)). Đã phát hành 26/12.

Cách kiểm chung (Preview 15/12, khoá `editor-build` 05:56–06:28, Go88 rồi Hitclub, lần lượt):
- "Trước" là bản build chưa vá `6c6370ff7` dưới máy chủ tĩnh của làn (CSP cổng, `127.0.0.1:8094`); "sau" là Preview của editor trên HEAD của
  nhánh. Cùng kịch bản, chạy hàm thật đã biên dịch của client; module đọc bằng `window.__require` (bản build) hay
  `__quick_compile_project__` (Preview).
- Kịch bản móc `XMLHttpRequest`, `fetch`, `window.open`, bấm thẻ `a`, `showPopupMessageUtil` và `showPopupDownloadAppLoyalty` để đếm.
- Tĩnh: biên dịch TS 0 lỗi; không CR, không BOM.
- Sau lượt editor: builtin-extensions không đổi; `settings/project.json` trả về cảnh khởi động `current`; cây sạch.
- Lỗi nền ở sảnh, có cả trước và sau, không thuộc các vá: đọc `configJackpotsNode` của null; ở bản build thêm chuỗi "not found" không
  phải JSON (máy chủ tĩnh trả 404).

- **Vá TLDL — Đếm Lá (gid 2001): ván có người ăn trắng thì không đoán cóng / thối** (làn Bàn game bài nêu; lead cổng duyệt cách (a) 15/12).
  Commit `471c9ebbd` (Hitclub `c49550542`, thư mục `T737`, cùng dòng). Tệp `subgames/tldl/scripts/T736/TLDLController.ts`.
  - Lỗi (đọc mã): `runAnimationFinishGame` (`:911`) gặp người ăn trắng (dòng `ps` có `whR`, chữ ở `:961-994`) thì chia lại đủ 13 lá cho
    mọi ghế để khoe bài (`dealCards`, `:1002`). Sau đó với từng người thua (dòng không có `whR`), hai phép đoán ở `:1037-1043` vẫn chạy:
    `remainingCards` là 13 ⇒ hiệu ứng CÓNG; `checkThoi` trên bài trên tay ⇒ hiệu ứng THỐI. Server chỉ tính giá ăn trắng.
  - Vá: điều kiện `:1036` đổi từ "dòng này không có `whR`" thành "không dòng nào có `whR`" (`!e.ps.some(…)`; chú thích `:1033-1035`). Ván có
    người ăn trắng ⇒ bỏ cả hai phép đoán. Ván thường y nguyên. Đúng ảnh luật "Tới trắng: mỗi người còn lại bị phạt 26 lá" (lead cổng 15/12).
  - **Người chơi thấy gì khác:** ván có người ăn trắng, người thua không còn hiện hiệu ứng cóng / thối; chữ ăn trắng của người thắng vẫn
    hiện. Ván thường như cũ.
  - Preview 15/12: hàm thật `runAnimationFinishGame` chạy trên bàn dựng tạm (`checkThoi` giả: bài đánh dấu "thối" ⇒ 1), chờ tới khi gọi
    `endGame`:
    - ván ăn trắng (A `whR` 6; B, C mỗi người 13 lá, B có bài thối): trước ⇒ 3 hiệu ứng (B thối, B cóng, C cóng); sau ⇒ 0. Chữ "4 Đôi Thông
      có 3 Bích" của A vẫn hiện, `dealCards` 1 lần;
    - ván thường (A hết bài; B 13 lá có bài thối; C 5 lá): trước và sau đều 2 (B thối, B cóng);
    - Hitclub ra cùng số. Lượt Preview đầu của Hitclub chưa thấy chữ của A (chờ cố định 4 s, Preview chậm hơn) nên không kết luận; kịch bản
      giờ chờ `endGame` (Hitclub 6 417 ms), lượt lại thấy chữ, 0 hiệu ứng.
  - Chờ e2e trên server đời B, ở lần build có vá này.

- **Vá D-3 — VIP: nhận thưởng trên web ra toast "sắp ra mắt", không mời tải app** (Pha 3 lượt 2; lead cổng chọn cách (b) 15/12). Commit
  `d222f755c` (Hitclub `d604683b5`, thư mục `T627`, cùng dòng). Tệp `T626/LayerLoyalty.ts`.
  - Lỗi: `claimReward` (`:247`) trên bản native gọi `requestClaimReward`; trên web nó mở `PopupDownloadAppLoyalty` (`T615`), popup mời tải
    app của chủ cũ (chữ HIT.CLUB, tải 1.1.1.1 ở `one.one.one.one`).
  - Vá: nhánh web (`:269-271`) gọi `showPopupMessageUtil("Tính năng sắp ra mắt")`, cùng hàm và cùng chữ client đã dùng
    (`T626/PopupUserInfo.ts:262`, `:272`). Nhánh native không đổi.
  - **Người chơi thấy gì khác:** bấm nhận thưởng VIP trên web ra toast "Tính năng sắp ra mắt" thay cho popup tải app. Hiện tab VIP ẩn (số đo
    dưới), nên người chơi chưa tới được nút này.
  - `PopupDownloadAppLoyalty` còn chữ HIT.CLUB và 1.1.1.1 nhưng không còn đường tới trên web (sau vá D-3).
  - **Chờ backend:** khi cổng có Loyalty, bản web gọi `requestClaimReward` như bản native và gỡ vá D-3.
  - Preview 15/12, gọi thẳng `claimReward("TURN")` trên `LayerLoyalty`: trước ⇒ popup tải app 1 lần, có trong cảnh; sau ⇒ toast "Tính năng
    sắp ra mắt", 0 popup, 0 yêu cầu mạng. Hitclub cùng số.
  - Tab VIP, đo trên hai bản build 15/12 (Go88 `6c6370ff7`, Hitclub `7c84fc633`):
    - profile cổng không có khoá `loyalty` (`getConfig("loyalty")` ra null) ⇒ `LoyaltyConfigManager.config.active` false
      (`T626/LoyaltyConfigManager.ts:13`) ⇒ `updateVipBadge` (`T626/PopupUserInfo.ts:161-163`) ẩn tab VIP ⇒ `LayerLoyalty` và hai nút nhận
      thưởng (`levelUpRewardActiveNode`, `toRewardNode`) không ở trong cảnh. Vá D-3 vì vậy chỉ kiểm được bằng gọi thẳng hàm;
    - mở popup thông tin người chơi một lần: client vẫn gửi 2 lần GET `<origin>/loyalty/ext/v1/profile` (`T626/LoyaltyService.ts:66`) và
      nhận 404. Lúc đo ghi là "không hiện gì"; **sai**: lần gọi của lớp VIP hiện "Có lỗi xảy ra" (chủ báo 26/12). Backend phục vụ tuyến này từ
      26/12, hợp đồng ở [`HOP-DONG-DANG-NHAP.md`](HOP-DONG-DANG-NHAP.md) §4.3.

- **Vá D-1 — menu Hỗ trợ: liên kết rỗng thì ẩn icon; không còn liên kết nào thì "Cộng đồng" ra toast** (Pha 3 lượt 2; lead cổng chọn cách
  (c) 15/12). Commit `e31220967` (Hitclub `7c3bbf652`, mã khác, xem mục Hitclub). Tệp `T589/LobbyViewController.ts`.
  - Lỗi: cổng không gửi `urlFp`, `support_telegram_url` (lượt 2, mục Pha 3 ở trên) ⇒ `initSupportButtons` đặt `interactable = false` cho
    `IconFb`, `IconTelegram`: trông bình thường mà bấm không ăn. Bấm "Cộng đồng" (`boderSetting/IconHoTro`) mở khung `boderHoTro` chỉ có hai
    icon chết đó.
  - Vá, chỉ đổi thân hàm (không ẩn hay dời node prefab, không đổi tên):
    - `initSupportButtons` (`:616-647`): liên kết rỗng (cùng phép thử `trim().length > 0` của bản gốc) ⇒ `node.active = false` thay cho
      `interactable = false` (Telegram `:621-622`, Facebook `:643-644`). Messenger, Hotline giữ nguyên;
    - `onClickMenuListHoTro` (`:1459-1470`): cả hai icon đều ẩn (`portalSupportLinksHidden`, `:1471-1475`) ⇒ toast "Tính năng sắp ra mắt"
      (cùng hàm, cùng chữ với vá D-3) và không mở khung. Còn lại bật / tắt khung như cũ.
  - Đường khác tới `onClickMenuListHoTro`: `T614/PopupRemoteBanner.ts:166-167`, hiện không tới được từ cổng (lượt 2).
  - **Người chơi thấy gì khác:** mục "Cộng đồng" vẫn còn trong menu; bấm ra toast "Tính năng sắp ra mắt" thay vì khung có hai icon bấm không
    ăn. Khi cổng gửi một liên kết, khung mở với đúng icon đó.
    - Ảnh trong `H:\clients\_anh-preview\l2-d1\`: `go88-menu-truoc.png` (menu, trước), `go88-hotro-goc.png` (trước: khung Hỗ trợ mở với hai
      icon chết), `go88-congdong-sau.png` (sau: bấm "Cộng đồng" ra toast, khung đóng).
    - Hai cách bị bỏ, cũng ở đó: `go88-menu-sau.png` (ẩn mục "Cộng đồng": ô trống giữa hai vạch) và `go88-hotro-rong.png` (ẩn icon mà khung
      vẫn mở: khung rỗng).
  - Preview 15/12, profile rỗng:
    - vào sảnh: trước ⇒ `IconFb`, `IconTelegram` hiện, `interactable` false, opacity 255; sau ⇒ cả hai ẩn;
    - bấm "Cộng đồng": trước ⇒ khung mở, không toast; sau ⇒ toast "Tính năng sắp ra mắt", khung đóng. Mạng: chỉ tài nguyên âm thanh của
      nút, như trước;
    - `PopupRemoteBanner.onClickBanner("support247")`: trước ⇒ khung mở; sau ⇒ toast;
    - đối chứng, profile có `urlFp` (`https://fanpage.example/portal-test`), nạp lại sảnh: trước ⇒ khung có `IconTelegram` và `IconFb`; sau
      ⇒ chỉ `IconFb`. Bấm Facebook ⇒ mở đúng URL đó (thẻ `a`, `_blank`) ở cả hai.
  - Hitclub cùng số (ảnh `hit-menu-truoc.png`, `hit-hotro-truoc.png`, `hit-congdong-sau.png`, cùng thư mục).

- **Vá JP — hũ sảnh không ném lỗi khi khung hũ thiếu Thần Tài** (làn Tài Xỉu MD5 đời B nêu; lead cổng giao 15/12). Commit `7aa7b1547`
  (Hitclub `6121d0047`, cùng dòng). Tệp `T588/JackpotsNode.ts`.
  - Lỗi: khung hũ chỉ mang các game có dòng; cổng không gửi dòng Thần Tài (204). Khi đã đăng nhập, `LobbyViewController.onUpdateJackPot`
    (`T589/LobbyViewController.ts:1086-1088`) gọi `JackpotsNode.onUpdateJackPotMini` ngay trong vế đầu của vòng `for`; hàm đó đọc
    `t[GAME.THAN_TAI].length` không kiểm (`:85` trước vá) ⇒ TypeError ở mọi lượt cập nhật, vòng cập nhật nhãn hũ sảnh không bao giờ chạy.
  - Vá: thêm `t[GAME.THAN_TAI] &&` vào điều kiện (`:88`; chú thích `:85-87`). Không đổi tên gì.
  - Quét các chỗ khác đọc khung hũ theo gid: `getJackpotData` (`T589/LobbyViewController.ts:1105-1116`) đã kiểm `e[o] ? e[o] : null`;
    `JackpotContent.onUpdateJackPot` (`T588/JackpotContent.ts:51-65`) đã kiểm `null != n`; vòng sắp xếp ở `:1088-1096` chỉ đi qua khoá có
    trong khung. Chỉ `:85` không kiểm.
  - **Người chơi thấy gì khác:** nhãn hũ ở sảnh cập nhật đều mỗi lượt, không còn lỗi console.
  - Bảng hũ nổi (`JackpotsNode`) khi đã đăng nhập vẫn chỉ nạp qua đường này khi khung có dòng Thần Tài (hành vi gốc, giữ); nó còn nhận số
    qua `updateSlotJackpot` (`T589/LobbyViewController.ts:1176`) và `onReceiveMessageMiniGame` (`T589/MiniGameNode.ts:907`). Bảng đó hiện
    gì khi thiếu 204: chưa đo.
  - Preview 15/12, sảnh đã đăng nhập (token giả), 4 khung hũ có dòng 199 và 206, không có 204: trước ⇒ khung 1 và 3 TypeError "reading
    'length'", 0 lần gọi nhãn; sau ⇒ khung 1 và 3 mỗi khung 29 lần gọi nhãn, 0 lỗi. Khung 2 và 4 không làm gì ở cả hai (sảnh chỉ xử lý
    một khung trong hai: `isCountUpdateJackpot % 2`, hành vi gốc). Hitclub cùng số.

- **Vá B5.3 — Bắn Cá (gid 2400) tìm socket ở `/ws/banca` trên host của trang** (làn Phương ngữ, Bắn Cá B5.3; lead cổng giao 15/12). Commit
  `68860225c` (Hitclub `c67e138c7`, cùng dòng). Tệp `build-templates/web-mobile/app-config.json`: thêm `"IPMaster1": "/ws/banca"`.
  - Lý do: Bắn Cá đọc host từ ô này (`T217/gfMainController.js:91`, tên khoá `T231/gfBaseConfig.js:25`). Không có ô thì host là `undefined`.
    V17 (`05420e26a`, đã ở trong bản build từ `b29a73f31`; Hitclub `a4589828e`, cùng byte) đổi đường dẫn thành `ws(s)://<host của trang>/ws/banca`.
  - Thay luật cũ của làn "không thêm `IPMaster1` vào `app-config.json`". Bước kiểm sau build lần tới đòi `IPMaster1` đúng bằng `/ws/banca`.
  - **Người chơi thấy gì khác:** chưa gì, vì 2400 còn đóng. Khi cổng mở 2400, Bắn Cá nối được socket của cổng. 2400 chỉ mở khi bản build có vá
    này được phát hành.
  - Kiểm: JSON hợp lệ, 10 khoá, LF, không BOM. Đường chạy đã đo ở lượt V17 với đúng dòng này trong `/app-config.json` của trang: socket
    `ws://127.0.0.1:8094/ws/banca` (mục "Kết quả build và trình duyệt" của bản build `b29a73f31`). Preview không dùng `build-templates`, nên phép
    đo trên bản build là ở lần build kế.

- **C7b-(c) Go88: không vá, chốt (b) 15/12** (lead cổng; dây ở §2.11 `THIET-KE-C5-DOI-B.md` của làn Live đời B). Ba bàn 324 / 322 / 435 dùng ô
  mặc định có tên (`addIconDefault`, `T589/LobbyViewController.ts:648`) như các ô thiếu ảnh khác; server rơi về ô đó khi atlas sảnh không có frame.
  - Không chép ba frame `icon_tp_baccaratBigWin_big`, `icon_tp_sicboBigWin_big`, `icon_tp_rouletteBigWin` từ atlas `game_chung`
    (`subgames/game_chung/_atlas/Hit_IconGame.plist`, ảnh kiểu Hitclub). Lý do:
    - ảnh đó khung vàng, 276×446 (sicbo 275×431); ảnh sảnh Go88 khung bạc, 314×453. Sprite của `_frompack/NodeSpriteLarge.prefab` lấy cỡ
      theo frame (`_sizeMode` mặc định), nên ô hẹp hơn chừng 38 px, lệch hàng lưới sảnh, và khung vàng lẫn vào sảnh Go88;
    - atlas sảnh `_atlas/gameIcon` (1752×1975) không còn chỗ trống cho 276×446; phải nới ảnh lên 1752×2423, tốn thêm chừng 3 MB bộ nhớ trên
      điện thoại.
  - Ảnh so sánh: `H:\clients\_anh-preview\c7b\go88-o-sanh-so-sanh.png` (từ trái: Rồng Hổ của Go88, bốn ảnh kiểu Hitclub, `iconDefault`).
  - Có ảnh đúng kiểu Go88 (khung bạc 314×453) thì thay sau.

- **Vá D-CAM — chạm vào bàn Bắn Cá (gid 2400) thì bắn được** (lỗi do làn Phương ngữ đo ở B5.2, §3.3 của
  [`HOP-DONG-BAN-CA.md`](HOP-DONG-BAN-CA.md); lead cổng giao 15/12 và duyệt cách (a)). Commit `cdc3ceff2` (Hitclub `58165b1f8`, cùng dòng). Tệp
  `subgames/ktek_fish_1999/scripts/T224/gfTouchListener.js`, giống hệt nhau ở hai client.
  - Lỗi: `gfTouchListener` lấy `cc.Camera.main` ở `onEnable` (`:43-45`) và chỉ dùng nó ở một chỗ, `_updateTouchPos` (trước vá `:128`). Lớp
    bàn (`GameLayer`, chứa `TouchListener`) được gắn vào cảnh bàn và bật ngay trong `gfGameScene.onLoad` (`T224/gfGameScene.js:10` →
    `T217/gfCommonRoomController.js:36-41`), trước khi camera của cảnh bàn bật. Engine 2.4.15 chỉ gán `Camera.main` ở `Camera.onEnable`;
    camera của cảnh cũ khi tắt thì xoá nó về null (`cocos2d/core/camera/CCCamera.js:607-627` của engine). Engine gốc 2.1.3 gán ở
    `Canvas.__preload`. Kết quả: `_camera` null, mọi lần chạm ném `TypeError` trước khi kịp bắn, không viên nào đi.
  - Vá: ở `_updateTouchPos` dùng `(this._camera || cc.Camera.main)` (`:131`, chú thích `:127-129`). Lúc chạm, `Camera.main` là camera của cảnh
    bàn: mỗi cảnh `ktf1999*.fire` có đúng một `cc.Camera`.
    - Không vá engine (cách (b)): `XDLiveControllerV2.ts` và 8 tệp `C5*Build.ts` cũng đọc `Camera.main`, vá engine sẽ đổi cả chúng.
    - Không đổi tên thuộc tính, hàm hay uuid nào; `onEnable` / `onDisable` giữ nguyên.
  - **Người chơi thấy gì khác:** chưa gì, vì 2400 còn đóng. Khi cổng mở 2400: chạm vào bàn thì súng bắn về chỗ chạm, như bản gốc; trước vá,
    chạm không làm gì. 2400 chỉ mở khi bản phát hành có vá này và B5.3.
  - Kiểm (khoá `editor-build` 10:21–12:41). "Trước" là bản build chưa vá (Go88 `6c6370ff7` ở `127.0.0.1:8094`, Hitclub `7c84fc633` ở
    `127.0.0.1:8093`); "sau" là Preview trên HEAD của nhánh. Không có server cá, nên kịch bản:
    - đi Loading → Lobby → `ktf1999Game_1` như `gfMainController.loadScene`: phát `CLOSE_SCENE`, đặt `currentSceneName`, máy trạng thái ở
      `loadGame` trước cảnh bàn, rồi `LOADING_TRANSITION`;
    - cho socket cá một socket giả đứng ở trạng thái đang nối, để bundle không báo lỗi nối rồi thoát;
    - gọi `registerTouch` (server thật kích nó qua `ON_AFTER_INIT_PLAYER_LIST`);
    - bấm chuột 5 lần lên canvas bằng sự kiện DOM; bộ nhập của engine biến chúng thành chạm. Không gán camera cho listener (không có bước
      `fishCameraGive` của e2e).
    - Trước, ở cả hai client: ở bàn `Camera.main` = "Main Camera", `_camera` của `TouchListener` = null. 5 chạm ⇒ 5 `TypeError: Cannot read
      properties of null (reading 'getScreenToWorldPoint')` tại `_updateTouchPos` ← `_onUserStartTouch`; vị trí ngắm (`mousePos`) không có;
      0 lệnh bắn (`GAME_LAYER.ON_SEND_FIRE`).
    - Sau (Preview, cả hai client, cùng số): ở bàn `_camera` vẫn null, như trước (vá không gán nó). 5 chạm ⇒ 5 vị trí ngắm đúng chỗ chạm,
      5 lệnh bắn mang đúng điểm đó, 0 lỗi.
    - Cả bốn lượt chạy cùng một bản kịch bản (`dcam-test.js` của làn, sha256 `70715ab7…`). Ở cả bốn lượt, cây cảnh nhận chạm chỉ có `Canvas`
      và `TouchListener`: không lớp nào chặn.
    - Bàn không có ghế của mình (không có server), nên `sendDataPlayerFire` không gửi gì: phép kiểm này không đo `2005` lên dây. Phép đo đó là
      e2e `fish` của làn Phương ngữ trên bản build kế, không có `fishCameraGive` (cờ `E2E_FISH_RELEASED=1`).
    - Ảnh trong `H:\clients\_anh-preview\dcam\`: `hit-build-truoc.png` (bàn `ktf1999Game_1` của bản build Hitclub trước vá), `hit-prev-sau.png`,
      `go88-prev-sau.png`. Bàn không ghế nên ảnh trước/sau trông giống nhau; phép đo là số lỗi và số lệnh bắn ở trên.

- **Vá FAQ-1 — popup FAQ từ xa vẽ được ảnh** (làn TX MD5 tìm ra ở M6; lead cổng giao 15/12). Commit `064cb30a2` (Hitclub `f65a29fbc`, cùng dòng).
  Tệp `T616/PopupFAQRemote.ts`.
  - Lỗi: `fetchImg` tải ảnh bằng `cc.loader.load(URLs)` (`:154`) rồi lấy từng ảnh bằng `n.getContent(url)` (trước vá `:162`), hàm của
    `LoadingItems` ở engine 2.1.3. Engine 2.4.15 giữ `cc.loader.load` như lớp tương thích (`cocos2d/core/asset-manager/deprecated.js:111-181`
    của engine). Kết quả trả về là Texture2D trần nếu có một URL, là `{isCompleted, _map}` nếu nhiều URL. Không dạng nào có `getContent`.
    ⇒ `TypeError: i.getContent is not a function` ngay sau `showLoadingSuccess`; popup hiện khung rỗng.
  - Chạm mọi FAQ từ xa: `taiXiuMD5`, `taiXiuSHA256`, `xocDia`, `taixiuBalance`, `taixiuLive`, bàn C5, các game Live (`nameFaqRemote`).
    `.getContent(` chỉ có ở chỗ này trong mỗi client; nhánh `isStackImages` dùng chung mảng `faqContents` lấy ra ở đây.
  - Vá: lấy ảnh bằng `cc.assetManager.assets.get("string" == typeof a ? a : a.url)` (`:166`, chú thích `:161-164`).
    - Mỗi ảnh tải xong, engine cất vào đó theo đúng URL (`cc.assetManager.assets.add(url, asset)`, `deprecated.js:166`). Khoá là
      `popupFAQRemoteConfig.url + URLs[i]`.
    - `cc.loader.load` còn sửa ngay mảng nó nhận (`e` của `fetchImg`): mỗi chuỗi URL thành `{url, __isNative__: true}` (vòng đầu của `load`,
      `deprecated.js:122`). Vì vậy trong callback `e[o]` là object, và URL phải đọc lại ở `.url`.
    - Lời vá đầu (làn TX MD5 đề xuất) là `assets.get(e[o])`: hết TypeError nhưng vẫn 0 ảnh (đo trên Preview Go88: 0/1, 0/2, 0/2 frame). Làn
      TX MD5 đã đọc lại engine và nhận dòng có `.url`.
  - **Người chơi thấy gì khác:** hôm nay chưa gì. Server gửi `popupFAQRemoteConfig = {}`, nên nút "?" vẫn báo "Không thể kết nối đến máy
    chủ…" như trước. Khi bản phát hành có vá này và server bật cấu hình FAQ (làn TX MD5 bật SAU khi chủ phát hành), popup FAQ hiện ảnh luật,
    thay vì khung rỗng. Ảnh luật mới hiện ra ⇒ chủ duyệt cùng lần phát hành.
  - Kiểm (khoá `editor-build` 10:21–12:41). Kịch bản `faq1-test.js` của làn:
    - nạp sảnh;
    - đặt `popupFAQRemoteConfig` như shim của làn TX MD5, ảnh luật MD5 của làn đó phục vụ ở `/faq-test/` cùng origin;
    - gọi `CommonPrefabsManager.showPopupFAQRemote` như game gọi, với ba mục: một ảnh (`taiXiuMD5`, prefab
      `PopupFAQRemoteTXMD5`), hai ảnh, hai ảnh xếp chồng (`isStackImages`).
    - Trước (bản build Go88 `6c6370ff7`, Hitclub `7c84fc633`): 3/3 popup mở, mỗi popup một `TypeError: i.getContent is not a function`;
      `faqContents` 0, không frame nào. `cc.assetManager.assets.get(url)` có đủ từng ảnh: engine đã cất ảnh, chỉ client không lấy ra.
    - Sau (Preview, mã đã vá biên dịch thật): một ảnh 1/1 frame, popup hiện ảnh 1130×530; hai ảnh 2/2 frame; xếp chồng 2 lát (1130×530 và
      1200×460); 0 lỗi. Hitclub (Preview, cùng kịch bản): cùng số.
    - Bốn lượt cùng một bản kịch bản (`faq1-test.js`, sha256 `bee36da9…`). Lỗi lúc nạp sảnh (`configJackpotsNode` null, vài tệp 404 của
      máy thử không backend) có ở cả trước lẫn sau, ngoài các lượt popup.
    - Editor 2.4.15 không nạp lại tệp `.ts` sửa trong lúc editor đang mở (asset-db giữ mtime cũ, đưa cửa sổ lên trước cũng không): phải đóng và mở
      lại editor, rồi khẳng định bản Preview mang đúng dòng vá (`fetchImg.toString()`) trước khi đo.
    - Ảnh: `H:\clients\_anh-preview\faq1\go88-prev-sau.png` (popup "HƯỚNG DẪN" của Go88 với ảnh luật MD5), `hit-prev-sau.png` (cùng popup ở Hitclub).

### Đã phát hành 26/12 trong gói X (chờ gói từ sau bản build `6c6370ff7`) — C8 của làn Live đời B

Ba vá C8, lead cổng duyệt 15/12 (A cả bốn câu; [`../THIET-KE-C5-DOI-B.md`](../THIET-KE-C5-DOI-B.md) §2.13). Làn Live đời B chỉ đọc client:
làn Client làm commit, Preview, rồi gom vào lần build kế (vá nhỏ, không build riêng). Đã phát hành 26/12.
- Dòng dẫn là của `6c6370ff7`; bốn tệp dưới không đổi tới HEAD `cdc3ceff2` của nhánh. Hitclub cùng vá: `C5GameAdapter.ts` cùng dòng,
  `GameDefine.ts` và `PopupSetting.ts` khác dòng (mục cùng tên của [`../hitclub/VA-CLIENT.md`](../hitclub/VA-CLIENT.md)).
- Server không đổi: `c5Config` có khoá `taixiujp` từ C7a (`taixiujp` → `lctp_sicbo_77782`, `C5GenerationBTables.cs`), video tắt lúc đó (`urlLive` "", mở 26/12).

- **Vá V-C8-1 — Tài Xỉu Jackpot (gid 327) vào bốn bảng C5 của host.** Tệp `T067/C5GameAdapter.ts`.
  - Lỗi (đọc mã): scene `C5TaiXiuJackpotBuild` chỉ có ở `_bundle/GameBundleConfig.ts:17` (scene → bundle `c5_taixiujackpot`). Bảy bàn kia
    có thêm trong `C5Game` (`:20-28`), `C5_SCENE` (`:29-37`), `C5_SCENES` (`:38`), `C5_SCENE_GAME` (`:39-47`).
  - Hệ quả: bộ nghe `EVENT_AFTER_SCENE_LAUNCH` (`:177-212`) bỏ qua scene TXJ. Không đặt `GamePlayManager.gameID` từ
    `c5Config.taixiujp.gameId`, không `verifyToken`, không tắt nhạc sảnh, không lọc lời mời bàn (`filterInvites`), không bật lớp trong suốt
    cho video (`syncTransparent`). Bộ nghe cũng đặt lại vị trí nút mini game (`:203-212`), nhưng `autoMove` chạy ngay sau đó: nút về cùng chỗ
    ở mọi bàn C5 (làn Client đo, mục dưới).
  - Vá:
    - `C5Game`: thêm `TaiXiuJp: "taixiujp"`. Đây là khoá bundle TXJ tự đọc (`getConfig("taixiujp")`) và khoá server gửi;
    - `C5_SCENE`: thêm `C5TaiXiuJackpotBuild: "C5TaiXiuJackpotBuild"`;
    - `C5_SCENES`: thêm `C5GameAdapter.C5_SCENE.C5TaiXiuJackpotBuild` ở cuối;
    - `C5_SCENE_GAME`: thêm `[C5GameAdapter.C5_SCENE.C5TaiXiuJackpotBuild]: C5GameAdapter.C5Game.TaiXiuJp`.
  - Không thêm vào `C5_BG_MUSIC_SCENES` (`:48`): như 6/7 bàn, chỉ Sicbo bật nhạc (câu Q1). Không thêm vào `FALLBACK` (vá V-C8-3) hay
    `FAQ_KEY` (`:136-142`: thiếu cả Roulette, ngoài C8).
  - **Người chơi thấy gì khác:** vào bàn Tài Xỉu Jackpot thì như bảy bàn kia: nhạc sảnh tắt, lời mời bàn được lọc.
  - 🔴 **Công tắc 327** (lead cổng 15/12): mở trên hai cổng KHI chủ phát hành bản build mang vá này; tới lúc đó giữ đóng. Bảy bàn kia
    (320, 321, 322, 323, 324, 328, 435) đã mở 15/12 04:36Z, không cần vá C8.
  - Cách kiểm (Preview, hoặc e2e như C7b: Chrome headless riêng, hồ sơ có `c5Config`): mở scene TXJ ⇒ `GamePlayManager.gameID` là
    `lctp_sicbo_77782`, một lời gọi `verifyToken`, nhạc sảnh tắt. Đối chứng trên `6c6370ff7`: `gameID` không đổi, 0 `verifyToken`. Bảy bàn
    kia: trước và sau như nhau.

- **Vá V-C8-2 — Tài Xỉu Jackpot vào danh sách scene C5 của bảng Cài đặt.** Tệp `T063/GameDefine.ts`, `T609/PopupSetting.ts`.
  - Lỗi (đọc mã): `SceneName` (`T063/GameDefine.ts:138-144`) có bảy scene C5, thiếu TXJ. Danh sách `B` (`T609/PopupSetting.ts:32`) có bảy
    tên đó; `:226` dùng nó để ẩn hai nút "Tự động sẵn sàng" (`nodeTuDongSanSang`) và "Chặn chat bàn chung" (`nodeChanShowChatBanChung`,
    `:234-240`). Ở bàn TXJ hai nút này vẫn hiện.
  - Vá: thêm `C5TaiXiuJackpot = "C5TaiXiuJackpotBuild"` sau `C5Roulette` (`:144`) trong `SceneName`; thêm
    `GameConfigs.SceneName.C5TaiXiuJackpot` vào cuối `B`.
  - **Người chơi thấy gì khác:** bảng Cài đặt mở ở bàn TXJ không còn nút "Tự động sẵn sàng" (như bảy bàn kia). "Chặn chat bàn chung" vốn
    ẩn ở bàn TXJ: prefab tắt nó, `show` chỉ bật nó cho Xóc Đĩa / Bầu Cua (`O`, `:25`, `:225-233`) — làn Client đo, mục dưới.
  - Cách kiểm: Preview, mở Cài đặt ở scene TXJ ⇒ hai node `active` false; đối chứng `6c6370ff7` ⇒ "Tự động sẵn sàng" hiện.

- **Vá V-C8-3 — `FALLBACK` rỗng.** Tệp `T067/C5GameAdapter.ts:49-134`.
  - Lỗi (đọc mã): `FALLBACK` giữ bảng 6 bàn (không có `baccarat2`) với host của nhà vận hành cũ (`gameland.today`, `stgame.win`, `vergo.dev`, `s2-tool.com`).
    `tableSet` (`:305-315`) dùng nó khi hồ sơ không có `c5Config` hoặc chuỗi `c5Config` hỏng ⇒ client gọi host bên thứ ba.
  - Vá: `static FALLBACK = {};` (câu Q2; `CLAUDE.md` §7: host nhà vận hành cũ, sửa thẳng). Thiếu `c5Config` thì `getConfig` trả null như
    mọi khoá lạ.
  - Không đụng bảng mặc định riêng trong 8 bundle C5 (vd. bundle TXJ): để Pha 3 của làn Client (câu Q3, bảng "Còn lại cho Pha 3").
  - **Người chơi thấy gì khác:** không, với hồ sơ cổng (luôn có `c5Config`, C7a). Hồ sơ hỏng ⇒ bàn C5 không vào được thay vì gọi host cũ.
  - Cách kiểm: tĩnh, `gameland.today`, `stgame.win`, `vergo.dev`, `s2-tool.com` có 0 lần trong `T067/C5GameAdapter.ts`. Preview với hồ sơ
    bỏ `c5Config`: mở một bàn C5 ⇒ 0 yêu cầu ra ngoài origin.

- **Làn Client, 15/12: commit và kiểm.** Commit `fd806d6ac` trên `portal/go88-m1` (Hitclub `3af144a63` trên `portal/hitclub-m1`): một commit
  mỗi cổng cho cả ba vá, đúng như đặc tả trên, không thêm gì. Mỗi chỗ đổi có chú thích "Portal patch (V-C8-n)". Dòng sau vá (Go88; Hitclub
  `C5GameAdapter.ts` cùng dòng):
  - `T067/C5GameAdapter.ts`: `TaiXiuJp` `:30` (chú thích `:28-29`); `C5TaiXiuJackpotBuild` ở `C5_SCENE` `:40`, `C5_SCENES` `:42`,
    `C5_SCENE_GAME` `:51`; `static FALLBACK = {};` `:57` (chú thích `:54-56`), bỏ 86 dòng. Bốn host cũ có 0 lần trong tệp.
  - `T063/GameDefine.ts`: `C5TaiXiuJackpot` `:146` (chú thích `:145`; Hitclub `:146-147`). `T609/PopupSetting.ts`: cuối danh sách `B` `:32`
    (Hitclub `N` `:33`).
  - TS 0 lỗi; LF, không BOM.
  - Kiểm (khoá `editor-build` 10:21–12:41, Hitclub rồi Go88). Kịch bản `vc8-test.js` của làn (sha256 `58350783…`), cùng một bản cho bốn lượt:
    - nạp sảnh. Mọi WebSocket là socket giả đứng ở trạng thái đang nối (ghi URL); yêu cầu hay `src` ra ngoài origin bị ghi lại, không gửi.
      `verifyToken` chỉ đếm, không gọi api;
    - mở cảnh như `BaseScene.openSceneGame` mở (`cc.BundleLoader.loadScene`, rồi `currentScene`, `T070/BaseScene.ts:568`). `c5Config` có hai
      khoá `taixiujp`, `baccarat`, dạng của `C5GenerationBTables`, socket trỏ về origin của trang;
    - trước khi mở: `gameID` là một giá trị canh, `isLobbyMusicBg` true. Sau 8 s đọc `gameID`, số `verifyToken`, số `stopMusic`,
      `isLobbyMusicBg`; rồi mở Cài đặt như `C5GameAdapter.showSetting` và đọc hai nút.
    - Trước (bản build Go88 `6c6370ff7` ở `127.0.0.1:8094`, Hitclub `7c84fc633` ở `127.0.0.1:8093`; cùng số):
      - TXJ: `gameID` giữ giá trị canh, 0 `verifyToken`, 0 `stopMusic`, `isLobbyMusicBg` vẫn true. Cài đặt: "Tự động sẵn sàng" HIỆN,
        "Chặn chat bàn chung" ẩn;
      - Baccarat: `gameID` `lctp_baccarat_77779`, 1 `verifyToken`, 1 `stopMusic`, `isLobbyMusicBg` false. Cài đặt: hai nút ẩn;
      - `FALLBACK` 6 khoá (không có `baccarat2`), bốn host cũ 28 lần. Không `c5Config` thì `getConfig("baccarat")` ra bảng có host cũ,
        `getConfig("taixiujp")` null. Lượt "không `c5Config`" không mở bàn trên bản chưa vá: bàn sẽ nối host của nhà vận hành cũ.
    - Sau (Preview, mã vá đã biên dịch; Go88 và Hitclub cùng số):
      - TXJ: `gameID` `lctp_sicbo_77782`, 1 `verifyToken`, 1 `stopMusic`, `isLobbyMusicBg` false. Cài đặt: hai nút ẩn;
      - Baccarat: như trước;
      - `FALLBACK` 0 khoá. Không `c5Config` (`serverConfig` null), mở Baccarat: `getConfig` null với mọi khoá, 0 socket, 0 yêu cầu ra ngoài
        origin. Bộ ghi trong trang ra 0; nhật ký mạng của Chrome cũng vậy (1 000 yêu cầu cuối, đều về origin của Preview). `gameID` giữ giá
        trị canh.
    - Lỗi ngoài phép đo, có cả trước lẫn sau: `configJackpotsNode` null lúc nạp sảnh. Ở Go88 còn một `Cannot read properties of null (reading
      'node')` lúc rời sảnh sang bàn đầu tiên.
  - Hai chỗ khác đặc tả, đo được:
    - Đối chứng của V-C8-2: ở bản chưa vá, bàn TXJ chỉ hiện "Tự động sẵn sàng". "Chặn chat bàn chung" đã ẩn sẵn: trong `show`
      (`T609/PopupSetting.ts:225-257`) chỉ nhánh game Xóc Đĩa / Bầu Cua (`O`, `:25`) bật nó; nhánh mặc định để nguyên prefab, mà prefab tắt nó.
      Người chơi chỉ thấy một nút biến mất.
    - Nút mini game: trên máy thử, ở mọi bàn C5 (Baccarat, và TXJ sau vá) nút về cùng chỗ, vì `autoMove` chạy ngay sau khi đặt `y`
      (`T067/C5GameAdapter.ts:131-133`). Không đo được "dời lên"; không phải điều kiện đạt.
  - Một hệ quả của V-C8-1 ngoài đặc tả (đọc mã, đo trên Preview). Nút "?" của bàn TXJ gọi `showGuide("taixiujp")` (bundle
    `C5TaiXiuJackpotBuild.ts:11432`). `showGuide` (`T067/C5GameAdapter.ts:320-334`) tìm khoá FAQ theo thứ tự: `faqKey` của `c5Config`,
    `FAQ_KEY`, `faqKeyOf` (duyệt `C5Game`), rồi `gameId`.
    - Trước vá, `faqKeyOf` không thấy `taixiujp` ⇒ khoá là `lctp_sicbo_77782`.
    - Sau vá, `faqKeyOf("taixiujp")` = `c5TaiXiuJp` (đo), như `c5BauCua` của Bầu Cua.
    - Server gửi `popupFAQRemoteConfig = {}`, nên hôm nay người chơi chưa thấy khác. Đã báo làn Live: dòng "TXJ không khoá — cần `faqKey`" của
      [`../THIET-KE-C5-DOI-B.md`](../THIET-KE-C5-DOI-B.md) §8.

### Đã phát hành 26/12 trong gói X (chờ gói từ sau bản build `6c6370ff7`) — V7 Volta của làn Live đời B

Ba vá V7 của Volta (gid 313), lead cổng duyệt 15/12 ([`../THIET-KE-VOLTA-DOI-B.md`](../THIET-KE-VOLTA-DOI-B.md) §7 V7, §8.1 câu 5). Làn Live đời
B chỉ đọc client: làn Client làm commit, Preview, rồi gom vào lần build kế (vá nhỏ, không build riêng). Đã phát hành 26/12.
- Ba vá đầu của V7 trong plan (setting cùng origin, bỏ GitHub, bỏ oauth) ĐÃ LÀM: là V14 ở trên. Còn đúng ba vá dưới đây.
- Dòng dẫn là của `6c6370ff7`; năm tệp dưới không đổi tới HEAD `fd806d6ac` của nhánh. Mã Volta của Hitclub trùng Go88 từng dòng, trừ đường
  import và số thư mục; `MiniGameNode.ts` và `GameDefine.ts` khác dòng (mục cùng tên của [`../hitclub/VA-CLIENT.md`](../hitclub/VA-CLIENT.md)).
- Server không đổi: chat 1805/1806/1811 trên socket mini (V5), `balance` chuỗi có dấu chấm nghìn (V3), trả lời cược bị từ chối có
  `errorCode` + `message` (V4).
- Công tắc 313 (lead cổng 15/12): mở trên hai cổng sau khi backend V4 + V5 + V6 deploy, KHÔNG chờ ba vá này (chỉ là giao diện, không chạm tiền).

- **Vá V-VO-1 — Volta: hộp chat đang mở thì đăng ký lại chat sau khi socket mini nối lại.** Tệp `T125/VoltaPlugin.ts`, `T589/MiniGameNode.ts`.
  - Lỗi (đọc mã): hộp chat gửi 1805 (`SUBSCRIBE_CHAT`) khi bật, 1806 khi tắt (`subgames/vo/scripts/T755/VoChatController.ts:112-121`, qua
    `EVENT_MESSAGE_VO_TO_GAME` tới `VoltaPlugin.onReceiveMessageFromVolta`, `:57-66`). Socket mini nối lại là kết nối mới: server không còn
    nhớ đăng ký. `VoltaPlugin.OnReconectSuccess` (`:31-36`) gửi lại 1805 nhưng không ai gọi. Sportsbook có cùng hàm và được gọi ở
    `MiniGameNode.onLoginMiniSuccess` (`:915-918`) khi `currentScene` là Sportsbook.
  - Hệ quả: sau khi socket mini nối lại, hộp chat Volta đang mở không nhận dòng mới tới khi người chơi đóng rồi mở lại hộp chat.
  - Vá:
    - `VoltaPlugin.ts`: thêm cờ `isChatSubscribed` (mặc định `false`). Trong `onReceiveMessageFromVolta`: nhánh `SUBSCRIBE_CHAT` (`:57`) đặt
      `true`, nhánh `UNSUBSCRIBE_CHAT` (`:62`) đặt `false`. `OnReconectSuccess` chỉ gửi 1805 khi cờ là `true`.
    - `MiniGameNode.ts`, `onLoginMiniSuccess` (`:915-918`): thêm, cạnh nhánh Sportsbook, `if (currentScene == GameConfigs.SceneName.Volta)
      VoltaPlugin.getInstance().OnReconectSuccess();` (`SceneName.Volta` = `"VoMainScene"`, `T063/GameDefine.ts:111`; `VoltaPlugin` đã
      import ở `:43`).
    - Cờ để hộp chat đóng không bị đăng ký lại: server sẽ đẩy dòng tới một hộp chat không nghe.
  - **Người chơi thấy gì khác:** sau khi mạng chập chờn, hộp chat Volta đang mở tiếp tục nhận dòng mới. Lịch sử `cH` gửi lại như khi mở hộp
    chat; trang đã bỏ dòng có `tst` trùng (V5).
  - Cách kiểm (Preview, hồ sơ có `voltaConfig`, socket mini giả hoặc backend local): vào Volta, mở hộp chat (1 lần 1805), đóng socket mini để
    nó tự nối lại ⇒ sau `onLoginMiniSuccess` thêm đúng một 1805. Lặp với hộp chat đã đóng ⇒ 0 lần 1805. Ngoài Volta (sảnh) ⇒ 0. Đối chứng
    `6c6370ff7`: 0 lần 1805 sau khi nối lại.

- **Vá V-VO-2 — Volta: số dư không có dấu chấm cũng đọc thành số.** Tệp `T751/VoUserInfo.ts`.
  - Lỗi (đọc mã): `InitData` (`:47-52`) và `RequestUserBalance` (`:93-95`) chỉ `parseInt` khi chuỗi `balance` có dấu chấm; số dư dưới 1 000
    (vd. `"500"`) giữ nguyên chuỗi. Hoạt ảnh số dư cộng bằng `+=` (`T760/VoUtils.ts:263-270`) ⇒ nối chuỗi khi số dư CŨ là chuỗi.
  - Vá: cả hai chỗ đọc `Number(String(x.balance).replace(/\./g, ""))` (`x` là `t` ở `:47-52`, `i` ở `:93-95`), bỏ nhánh `indexOf`.
  - **Người chơi thấy gì khác:** nhãn số dư đúng khi số dư dưới 1 000. Người đó không cược được (tối thiểu 1 000), nên chỉ nhãn bị ảnh hưởng.
  - Cách kiểm (Preview, gọi hàm đã biên dịch): `InitData({balance: "500"})` rồi `RequestUserBalance` trả `"1.500"` ⇒ nhãn ra 1,500, `balance`
    là số. Đối chứng `6c6370ff7`: `balance` là chuỗi `"500"`, hoạt ảnh nối chuỗi.

- **Vá V-VO-3 — Volta: cược bị từ chối thì tắt lớp "đang tải" trước popup.** Tệp `T762/VoVoltaController.ts`.
  - Lỗi (đọc mã, có sẵn trong client gốc): `requestPlaceBet` bật lớp "đang tải" (`:409`). Nhánh từ chối (`:419-420`) hiện popup chữ rồi
    `return`, không `hideLoading()`; chỉ nhánh thành công (`:433`) và nhánh lỗi HTTP (`:435`) tắt. Lớp "đang tải" (zIndex `TOP + 1e4`,
    `T641/CommonPrefabsManager.ts:215`) nằm TRÊN popup chữ (`TOP + 1e3`, `:358`, `:398`) và chỉ tự tắt sau 20 s (`:228-231`).
  - Vá: gọi `CommonPrefabsManager.getInstance().hideLoading();` ngay trong nhánh từ chối, trước `return` (`:419-420`).
  - **Người chơi thấy gì khác:** cược bị từ chối (hết giờ, không đủ số dư, vượt mức…) thì popup chữ hiện ngay, không bị che 20 s.
  - Cách kiểm (Preview, `urlAPIPlaceBet` trả `{"errorCode":1,"message":"Số dư không đủ"}`): sau lời trả lời, lớp "đang tải" tắt và popup
    hiện trong cùng khung hình. Đối chứng `6c6370ff7`: lớp "đang tải" còn tới 20 s.

### Đã phát hành 26/12 trong gói X (chờ gói từ sau bản build `6c6370ff7`) — Bầu Cua Bonus 97 (đợt 3, chat #9)

Bốn vá cho Bầu Cua Bonus (gid client 97, `vgmn_97`, mã chuẩn 3012), hợp đồng [`HOP-DONG-BAU-CUA-BONUS.md`](HOP-DONG-BAU-CUA-BONUS.md) §11,
§12. Lead gốc 16/12: làn game **không sửa repo client nào**, chỉ ghi đặc tả ở đây; một chat client áp và build một lần sau. V-BCB-2,
V-BCB-3, V-BCB-4 đã phát hành 26/12; V-BCB-5 không làm.
- Dòng dẫn đọc bằng `git show` (không checkout) ở HEAD `d7158991d` của nhánh `portal/go88`; Hitclub `4902cd4a6` của `portal/hitclub-m1`
  (mục cùng tên của [`../hitclub/VA-CLIENT.md`](../hitclub/VA-CLIENT.md)). `B` = `assets/subgames/baucuabonus/scripts`.
- 🔴 **Vào được game trên client thật cần V-BCB-4 và V-BCB-5** (câu 3 và câu 4 của hợp đồng, lead chốt: 3 → (b) vá client, 4 → (a) vá
  `configLobby.json`). V-BCB-2, V-BCB-3 là lỗi sẵn của client (câu 11).
  - **V-BCB-5 KHÔNG LÀM** (lead gốc 17/12, phiếu gói X): sảnh do server phát (đầu tệp) đã có ô `vgmn_97`, và hồ sơ gửi `configLobby` thì
    client không đọc `_frompack/configLobby.json`. V-BCB-2/3/4 ở bản build `cea147504` (mục cuối tệp).
- Server không đổi theo vá: dây ở hợp đồng; nhánh backend `game/baucuabonus3012`. Công tắc 3012 tạo ĐÓNG; bảng ô thưởng chờ chủ (§2) —
  chưa có bảng thì host không mở ván (gS 1 mãi, không ai cược được).

- **Vá V-BCB-4 — mã thương hiệu: thiếu `app_info` thì game này lấy nhóm G0.** Tệp `assets/scripts/T607/RMCAppInfoConfig.ts` và 9 chỗ đọc.
  - Lỗi (đọc mã): `getBrandCodeConfig()` là `getAppInfoConfig().brandCode` (`T607/RMCAppInfoConfig.ts:5-7`); profile cổng không gửi
    `app_info` ⇒ `getConfig` trả `null` ⇒ **TypeError** ở `onLoad` (`B/T010/BauCuaBonusController.ts:116` → `:468`). Game đọc mã 9 lần:
    `B/T010/BauCuaBonusController.ts:154`, `:468`; `B/T010/BauCuaBonusConfig.ts:15`, `:19`; `B/T010/BauCuaBonusChatController.ts:43`;
    `B/T010/BauCuaBonusChipSelectorItem.ts:16`; `B/T013/BauCuaBonusChipItem.ts:24`; `assets/scripts/T015/BauCuaBonusBXHItem.ts:29`;
    `assets/scripts/T016/BauCuaBonusPopupPlayerListItem.ts:25`. 41 chỗ đọc khác (Hắc Hồng, Dynasty Wheel, Russian Roulette, `BrandUtils`…)
    **không đụng**.
  - Vá:
    - `T607/RMCAppInfoConfig.ts`: thêm sau `:7` một hàm mới, không đổi hàm cũ:
      ```ts
      // Portal patch (V-BCB-4): the portal's profile sends no app_info; Bau Cua Bonus then reads the G0 group (bc114102).
      export const getBrandCodeConfigOrG0 = function () {
        var t = getAppInfoConfig();
        return t && t.brandCode || "bc114102";
      };
      ```
      `"bc114102"` là `BRAND_CODE.BC102`, phần tử đầu của nhóm G0 (`T117/GbBrandChecker.ts:2`, `:20`);
    - 9 chỗ đọc ở trên: `getBrandCodeConfig()` → `getBrandCodeConfigOrG0()`, và tên trong dòng import tương ứng (`B/T010/BauCuaBonusController.ts:18`,
      `B/T010/BauCuaBonusConfig.ts:3`, `B/T010/BauCuaBonusChatController.ts:5`, `B/T010/BauCuaBonusChipSelectorItem.ts:2`, `B/T013/BauCuaBonusChipItem.ts:6`, `T015/BauCuaBonusBXHItem.ts:2`,
      `T016/BauCuaBonusPopupPlayerListItem.ts:2`).
  - **Người chơi thấy gì khác:** vào được game (trước: TypeError, màn đen). Nhóm G0: phỉnh 1K · 5K · 10K · 50K · 100K · 500K · 1 tr · 5 tr ·
    10 tr · 20 tr · 50 tr (`B/T010/BauCuaBonusConfig.ts:11`) — khớp mức tối thiểu 1.000 của server; khung chat `chatPrefabHit` (`B/T010/BauCuaBonusChatController.ts:44`); số dư định dạng bằng
    `formatMoneyNumberWithColom` (`B/T010/BauCuaBonusController.ts:156`, `:470`); hình phỉnh VN (`B/T013/BauCuaBonusChipItem.ts:29`, `B/T010/BauCuaBonusChipSelectorItem.ts:17-20`).
  - Cách kiểm: tĩnh, `grep -c "getBrandCodeConfig()"` trên 7 tệp của game = 0, trên toàn `assets` = 41. Preview với profile cổng (không
    `app_info`): mở Bầu Cua Bonus ⇒ không lỗi console, 11 nút phỉnh 1K…50M. Đối chứng `d7158991d`: TypeError
    `Cannot read properties of null (reading 'brandCode')`.

- **Vá V-BCB-5 — ô sảnh `vgmn_97`.** Tệp `assets/_frompack/configLobby.json`.
  - Lỗi (đọc mã): `lobbyInfo` không có `vgmn_97` (47 ô Go88, 64 ô Hitclub); profile gửi `configLobby: {}` ⇒ sảnh dùng bản đóng gói
    (`T589/LobbyViewController.ts:335-339`) ⇒ không có nút vào game; bấm theo id thì "game không khả dụng"
    (`T589/LobbyGameLaunchHandler.ts:84-88`).
  - Vá: thêm phần tử cuối của `lobbyInfo` (sau ô `vgmn_224`), thụt lề như các ô khác:
    ```json
    {
      "id": "vgmn_97",
      "name": "Bau Cua Bonus",
      "sceneName": "BauCuaBonus",
      "type": "Mini",
      "icon": "icon lobby 4",
      "anim": "baucuabonus",
      "nodeType": "NodeSpine",
      "new": true,
      "comingSoon": false,
      "lsc": false,
      "checkDownload": false,
      "jackPotType": ""
    }
    ```
    - `sceneName` `BauCuaBonus` = `GameConfigs.SceneName.BauCuaBonus` (`T063/GameDefine.ts:129`), bundle `baucuabonus`
      (`_bundle/GameBundleConfig.ts:8`); có `sceneName` ⇒ `launchSceneGame` (`T589/LobbyGameLaunchHandler.ts:100-101`);
    - `type` `Mini`: game chạy trên socket mini (plugin `bauCuaBonusPlugin`) ⇒ chặn khi socket mini chưa mở
      (`T589/LobbyGameLaunchHandler.ts:145-150`). Hợp đồng §11 đoán `mini` (chữ thường, như Aviator `vgmn_221`: không qua chặn nào); sửa ở đây;
    - `icon` + `anim`: spine `assets/Spines/icon lobby 4/icon lobby 4.json` có hoạt cảnh `baucuabonus` ở cả hai client [ĐO 16/12];
    - không hũ ⇒ `jackPotType` rỗng, không `jackPotDefault` / `jackPot` (hợp đồng §1).
  - **Người chơi thấy gì khác:** sảnh có thêm ô Bầu Cua Bonus (nhãn "mới"). Thay đổi người chơi thấy: lead chốt (a) 16/12.
  - Cách kiểm: `python -c "import json;d=json.load(open('assets/_frompack/configLobby.json',encoding='utf-8'));print(sum(e['id']=='vgmn_97' for e in d['lobbyInfo']))"`
    = 1. Preview: ô hiện với hoạt cảnh; bấm ⇒ scene `BauCuaBonus` tải, gửi `["6","MiniGame","bauCuaBonusPlugin",{"cmd":23000,…}]`.

- **Vá V-BCB-2 — thống kê không dài thêm.** Tệp `B/T013/BauCuaBonusStatistic.ts:50-51`.
  - Lỗi (đọc mã): mỗi ván mới `push` rồi `shift` (`:50-51`): lịch sử ngắn hơn `totalItems` 30 (`:25`) không bao giờ dài thêm; vào bàn khi
    chưa có ván nào (không `htr`) thì bảng trống mãi.
  - Vá: `this.history.push(t.dataPush); if (this.history.length > this.totalItems) { this.history.shift(); }`.
  - **Người chơi thấy gì khác:** bảng thống kê dài dần tới 30 ván thay vì đứng yên.
  - Cách kiểm: Preview, vào bàn khi server có 3 ván đã trả ⇒ 3 ô; sau 2 ván ⇒ 5 ô. Đối chứng: vẫn 3 ô.

- **Vá V-BCB-3 — bấm cửa ngoài pha cược.** Tệp `B/T010/BauCuaBonusController.ts`.
  - Lỗi (đọc mã): `_allowPlaceBet = true` mặc định (`:92`); ảnh chụp bàn (`:258-283`) không tắt nó khi vào lúc chờ ván (`gS` 1), lúc pha
    thưởng (`isBonusPhase`, `:268-269`) hay khi `rmT` ≤ 0 (`:271-272`) ⇒ bấm cửa vẫn gửi `23002`; server từ chối "Đã hết thời gian đặt cược."
  - Vá: `:92` → `_allowPlaceBet = false;`; thêm `this._allowPlaceBet = false;` ngay trước `if (t.gS === BCBGameStateEnum.SHOW_RESULT)`
    (`:258`); ở nhánh cược, chuyển `this._allowPlaceBet = true;` (`:271`) vào trong `if (t.rmT > 0) {` (`:272`). `gameStart` vẫn bật
    (`:298`), đếm ngược hết vẫn tắt (`:275`, `:303`).
  - **Người chơi thấy gì khác:** vào bàn ngoài pha cược thì bấm cửa không gửi gì (trước: popup từ chối của server).
  - Cách kiểm: Preview, vào bàn lúc `gS` 1 ⇒ bấm cửa, 0 khung `23002`; lúc `gS` 2 còn giờ ⇒ cược được.

### Đã phát hành 26/12 trong gói X (chờ gói từ sau bản build `6c6370ff7`) — Lô Đề Siêu Tốc MD5 (2303), làn lode2303

Ba vá của `HOP-DONG-LO-DE.md` mục 11 cho Siêu Tốc MD5 (gid client `mn_1005`, mã chuẩn 2303), lead cổng duyệt 16/12. Đã phát hành 26/12
(commit `c148a781f`). Số dòng đọc trên `portal/go88-m1` `d7158991d`; Hitclub cùng mã (hợp đồng mục 13), mục cùng tên của
[`../hitclub/VA-CLIENT.md`](../hitclub/VA-CLIENT.md). Cả ba kỹ thuật, người chơi không thấy khác ngoài lỗi được sửa.

- **Vá L1 — Siêu Tốc: số xu gửi lên luôn là số nguyên.** Tệp `T591/LodeSTRequestHander.ts`, `lodest/scripts/T591/LDPopupNuoiSoST.ts`.
  - Lỗi (đo bằng Node, hợp đồng mục 11): `amount: 1e3 * Number(n)` (SRH:80, 86; Nuôi số NSS:374) cho `2009.9999999999998` với tiền gõ
    `2.01` K; 20.052 / 1.089.168 mức ra số không nguyên.
  - Vá: `Math.round(1e3 * Number(n))` ở ba chỗ đó (NSS:367 chỉ so với số dư, để nguyên).
  - Server (đã có, nhánh `game/lode2303`): `amount` không phải số xu nguyên ⇒ từ chối, chữ "Số tiền cược phải là số xu nguyên…"
    (`/user/bet`) hay `ILLEGAL_PARAM` (`/user/pre-bets`); không làm tròn hộ.
  - Cách kiểm: đặt `2.01` K Đề ⇒ thân POST có `"amount":2010`, vé bán. Đối chứng `6c6370ff7`: `2009.9999999999998`, bị từ chối.

- **Vá L3 — Nuôi số Siêu Tốc: lỗi HTTP không khoá nút "Đặt cược".** Tệp `T591/LodeSTRequestHander.ts`.
  - Lỗi (đọc mã): `onClickDatCuoc` khoá nút (NSXS:71) rồi `postPreBetsAPI` (SRH:172-182); chỉ callback thành công gọi `onPreBetResult`, nơi
    mở lại nút (NSXS:75). Đường lỗi chỉ `onLoadErr` (SRH:180-182) ⇒ nút khoá tới khi đóng popup.
  - Vá: đường lỗi của `postPreBetsAPI` gọi thêm `e(null)` sau `onLoadErr(t)` (callback đã xử `null`: NSXS:75 mở nút trước khi đọc `t`).
  - Server (đã có): lỗi từng kỳ đi trong mảng, HTTP 200; HTTP ≥ 400 chỉ khi thân không phải lệnh client gửi được (thiếu ô, quá 20 kỳ).
  - Cách kiểm: `/user/pre-bets` trả 400 ⇒ popup lỗi hiện, nút bấm lại được. Đối chứng: nút khoá.

- **Vá L8 — Siêu Tốc: bỏ qua popup xổ theo MÃ kỳ, không theo số thứ tự trong ngày.** Tệp `T591/LodeSTController.ts`.
  - Lỗi (đọc mã): `isIgnoreShowResult` (SC:3671-3676) so `Number(cr.no.split("-")[1])` — số thứ tự trong ngày — với số đã lưu
    (`sessionIDIgnoreResult`). Đóng popup ở kỳ 1440 lúc gần 0 h rồi ở lại ⇒ cả ngày sau (kỳ 1…1439) không hiện xổ (kết quả vẫn ở tab).
  - Vá: lưu và so cả mã kỳ `yyyyMMdd-NNNN` (so chuỗi cùng độ dài, hoặc ngày rồi số).
  - Server không đổi: `no` là mã kỳ `yyyyMMdd-NNNN` (`DrawStreamSchedule.KeyOf`).
  - Cách kiểm: đặt đồng hồ máy gần 0 h, đóng popup ở kỳ cuối ngày ⇒ kỳ 0001 ngày sau vẫn hiện xổ.

### Đã phát hành 26/12 trong gói X (chờ gói từ sau bản build `6c6370ff7`) — Keno 2415 (K1, K2, K4, K5, K6) của làn Keno 2415

Năm vá kỹ thuật của Keno đời B (`vgkn_1003`, gid client 129873), từ mục 8 của [`HOP-DONG-KENO.md`](HOP-DONG-KENO.md). Làn Keno 2415
(chat #8 đợt 3) chỉ đọc client, không sửa repo client (lead 16/12): làn Client làm commit, Preview, rồi gom vào lần build kế. **Đã phát
hành 26/12.**
- Dòng dẫn là của HEAD `d7158991d` của nhánh `portal/go88-m1` (đọc 16/12, bằng `git show`; trùng dòng hợp đồng đọc ở `b29a73f31`). Gốc
  `assets/scripts/`, trừ hai tệp ô bảng (gốc `assets/subgames/keno/scripts/`). Dòng Hitclub: mục cùng tên của
  [`../hitclub/VA-CLIENT.md`](../hitclub/VA-CLIENT.md).
- K3 của hợp đồng (mặc định `kenoSocket` của Hitclub) **đã làm**: vá C-2 của Hitclub (`112ad8a0e`, có trong bản build `7c84fc633`). Go88
  vốn là `""`.
- Server không cần vá nào để chạy (profile luôn gửi `urlKeno`, `kenoSocket`; không gửi `broadCastKeno*`, `server_vg.keno`), nhưng lead
  **giữ công tắc 2415 ĐÓNG tới khi K2 được phát hành**, dù backend đã deploy (lead 16/12).

- 🔴 **Vá K2 — VÁ BẢO MẬT: bỏ nút "PlayWeb" của màn Keno (token trên URL).** Tệp `T126/KenoController.ts`,
  `subgames/keno/Keno/Keno.fire`.
  - Lỗi (đọc mã): `onPlayWebView` (`T126/KenoController.ts:918-922`) mở `kenoURL + "&token=" + token` ra tab mới; `token` là accessToken
    (`HOP-DONG-DANG-NHAP.md` §2.7). Nút là node `PlayWeb` (`Keno.fire:9982`, handler `onPlayWebView` ở `:12113`), đang bật. Profile không
    gửi `server_vg.keno.url` ⇒ `kenoURL` rỗng hay `undefined`, URL thành đường tương đối với trang: token đi vào đường dẫn của yêu cầu, vào
    access log của cổng và lịch sử trình duyệt [SUY]. Nút là cơ chế của nhà vận hành cũ (web Keno của nhà cung cấp; CLAUDE.md §7).
  - Vá: node `PlayWeb` `_active: false` trong `Keno.fire`; thân `onPlayWebView` thành rỗng (giữ tên hàm: scene còn gọi theo chuỗi,
    CLAUDE.md §7 cấm đổi).
  - **Người chơi thấy gì khác:** thanh nút của màn Keno mất nút "PlayWeb" (trỏ về web của chủ cũ). Các nút `History`, `Xoso`, `Luat`, `Back`
    giữ nguyên.
  - Cách kiểm: Preview màn Keno ⇒ không thấy nút; bản build: không còn chuỗi `"&token="` trong mã Keno; nhật ký mạng lúc ở màn Keno: không
    yêu cầu nào có `token=` trên URL.
- **Vá K1 — tiền K có số lẻ hiện thiếu 1 xu.** Tệp `subgames/keno/scripts/T126/TableCellKetQuaCuoc.ts:34`, `T126/PopupKetQuaCuoc.ts:91-92`.
  - Lỗi (đo bằng Node): server gửi tiền theo K, số thực (`amount`, `amount_win`, `amount_total`); client hiện
    `formatMoneyNumberWithColom(1e3 * K)`, hàm này làm tròn xuống (`T639/StringUtil.ts:81-90`). `1e3 * 128.64` = `128639.99999999999` ⇒
    hiện 128.639. Trên bảng tỉ lệ, cược 1–50.000 K: 9.170 / 1.200.000 số hiện sai (hợp đồng mục 8, K1).
  - Vá: `Math.round(1e3 * …)` ở các chỗ gọi (TCC:34 hai ô `amount`, `amount_win`; PKC:91-92 `amount`, `amount_total`). Không sửa
    `StringUtil` (dùng chung mọi game).
  - **Người chơi thấy gì khác:** "Kết quả cược" hiện đúng tới xu (128.640 thay 128.639).
  - Cách kiểm: Preview "Kết quả cược" với một dòng `amount_win` 128.64 ⇒ hiện 128.640; đối chứng bản build ⇒ 128.639.
- **Vá K4 — câu chúc ≤ 1 dòng làm treo tab.** Tệp `T126/KenoController.ts:1051`.
  - Lỗi (đọc mã): `for (t = floor(random × length); t == luuPosCauChuc;)` chọn câu khác câu trước, không bao giờ thoát khi danh sách có
    ≤ 1 câu. Hôm nay an toàn: profile không gửi `broadCastKeno` (lead cổng 14/12), danh sách mặc định có 3 câu (`:154`).
  - Vá: danh sách ≤ 1 câu thì lấy câu 0 (danh sách rỗng: không đổi chữ), không vào vòng.
  - **Người chơi thấy gì khác:** không (vá phòng khi sau này cấu hình gửi một câu).
  - Cách kiểm: Preview với `broadCastKeno` một dòng ⇒ tab không treo, câu đó lặp lại.
- **Vá K5 — chat Keno hiện ngay lúc đang xem màn.** Tệp `T126/KenoController.ts:696-697`.
  - Lỗi (đọc mã): `onReceiveMessageMiniGame`, `case 1211: break;` ⇒ dòng chat server phát bị bỏ; gửi chat (`ChatKenoController.ts:53-62`)
    cũng không tự hiện dòng của mình. Chỉ thấy khi vào lại màn (lịch sử 1205, `bH`).
  - Server (đã làm, nhánh `game/keno2415`): 1211 `{cmd, fu, mgs, c: 0, tst}` tới mọi người đang nghe, cả người viết — cùng hình với 1111 của
    Lô Đề.
  - Vá: xử 1211 như Lô Đề xử 1111 (`T590/LodeController.ts:1246-1256`): bỏ khung trùng theo `tst`; màu vàng nếu `fu` là `displayName` của
    mình, cam nếu không; gọi `this.createChat(fu + ": " + mgs, fu + ": ", màu)` như `ChatKenoController.creatChatHistory` (`T126/ChatKenoController.ts:100-103`).
  - **Người chơi thấy gì khác:** dòng chat (của mình và người khác) hiện ngay khi đang ở màn Keno.
  - Cách kiểm: hai tab cùng màn Keno, tab A gửi một câu ⇒ cả hai tab thấy ngay, mỗi tab một lần.
- **Vá K6 — xoá URL nhà cung cấp cũ trong mặc định của `KenoController` (mã chết).** Tệp `T126/KenoController.ts:69-70`.
  - Lỗi (đọc mã): `rootUrl = "https://keno.vngapi.info/web/"`, `socketUrl = "wss://wspub-keno.ggclick.net/"`; `init()` luôn ghi đè hai
    ô bằng `urlKeno`, `kenoSocket` trước lời gọi đầu (`:229-230`) ⇒ chết. Cũng là dòng Keno của bảng "Còn lại cho Pha 3" ở trên.
  - Vá: hai mặc định thành `""`.
  - **Người chơi thấy gì khác:** không.
  - Cách kiểm: bản build: không còn `keno.vngapi.info`, `wspub-keno.ggclick.net` trong bundle; Preview màn Keno vẫn mở như trước.

### Đã phát hành 26/12 trong gói X (chờ gói từ sau bản build `6c6370ff7`) — sảnh: ô có ảnh từ xa không giữ nhãn ô mặc định (lead, 17/12)

- **KHÔNG LÀM — thay bằng X1** (lead gốc 17/12, phiếu gói X): atlas có frame thật của ô 321 thì `addIconDefault` không chạy, không sinh
  nhãn; server gửi ô 321 nguyên văn, không `urlIconRemote` của ta. Đặc tả cũ giữ dưới đây để tra.
- **Vá L-RI1 — ô có `urlIconRemote` mà atlas thiếu frame thì nhãn tên game đè lên ảnh.** Tệp `scripts/T589/LobbyViewController.ts`.
  - Lỗi (đo trên prod 17/12, làn sảnh đợt 3, ảnh `go88-02-xocdia-bigwin-321.png` trong scratchpad của lead): ô Xóc Đĩa BigWin (321,
    `lctp_xocdia_77786`) gửi `icon: "icon_xocdia_bigwin_big"` (frame của 3.27, atlas 3.26 không có) kèm `urlIconRemote`. `initGameIcons`
    không thấy frame ⇒ `o = false` ⇒ `addIconDefault` (`:380-383`, thân `:648-672`) đặt frame `iconDefault` và THÊM một `cc.Label` mang
    tên game. Sau đó `applyRemoteTileIcons` (`:478-494`) → `loadRemoteIcon` (`:453-477`) chỉ thay `spriteFrame`, không gỡ nhãn ⇒ chữ vàng
    "Xóc Đĩa Bigwin" nằm giữa ảnh thật. Hitclub không bị (bản phát hành chưa có ô mặc định kèm nhãn, C7b-(c)).
  - Vá: trong lời gọi thành công của `loadRemoteIcon` từ `applyRemoteTileIcons`, gỡ nhãn mà `addIconDefault` đã thêm vào sprite của ô
    (đánh dấu nhãn đó lúc tạo, vd. đặt tên node, rồi xoá đúng node đó; không xoá nhãn nào khác).
  - **Người chơi thấy gì khác:** ô 321 trên Go88 chỉ còn ảnh thật, hết dòng chữ đè.
  - Cách kiểm: Preview sảnh với hồ sơ `/8go88` của prod ⇒ ô 321 không có nhãn; ô không có `urlIconRemote` mà thiếu frame vẫn hiện ô
    mặc định có nhãn như cũ.
  - Phía server không đổi: đặt `icon` của 321 thành một frame có sẵn (vd. `icon_tp_rongho_big`) thì hết nhãn nhưng ô hiện nhầm ảnh Rồng Hổ
    trong lúc tải ảnh từ xa; `iconDefault` (291×162) thì `tools/lobby_art_check.py` báo MISFIT. Chờ vá client.
- **Ghi nhận, chưa tìm chỗ:** popup "Cảnh báo" của Go88 gọi iframe ở đường dẫn `/&enableSound=…&token=…` (thiếu `?`, 404; làn sảnh 17/12).
  Token phiên nằm trong path; Caddy của cổng không ghi access log (`deploy/portal/Caddyfile`), nên không lộ ra tệp log. Làn client tìm
  chỗ ghép URL rồi vá cùng gói. **Đã tìm và vá: W-PH1** (bản build `cea147504`, mục dưới).

### Đã phát hành 26/12 trong gói X (chờ gói từ sau bản build `6c6370ff7`) — Bát Môn (601), làn Bát Môn + Tam Hoa

Một vá cho Bát Môn (gid client 99, `vgmn_99`, mã chuẩn 601), hợp đồng [`HOP-DONG-BAT-MON.md`](HOP-DONG-BAT-MON.md) §12 (BM2). Lead gốc 17/12:
vào gói client X; làn game không sửa repo client. Đã phát hành 26/12.
- Dòng dẫn đọc ở HEAD `346b388ab` của `portal/go88-m1`. Mã game `assets/scripts/T058/` trùng Hitclub từng byte sau khi đổi tên `T###`, cùng
  dòng (hợp đồng §0). Ô sảnh Go88 (V-BM-3 của bản hợp đồng đầu) **không làm**: lead đưa 12 khung mới của 3.27, trong đó có `batmon`, vào gói X.

- **Vá V-BM-2 — lịch sử hũ rỗng làm vòng chờ treo 20 s.** Tệp `assets/scripts/T058/EightGateController.ts:374-375`.
  - Lỗi (đọc mã): nút lịch sử hũ bật vòng chờ rồi gửi `6011` (`:1058-1062`). Nhánh `6011` chỉ mở popup khi `jpl` khác rỗng (`:374-375`), còn
    lại không làm gì. Vòng chờ chỉ tự tắt sau 20 s (`T641/CommonPrefabsManager.ts:208-230`, `delayTime(i)`, `i` mặc định 20). Server gửi
    `jpl: []` khi game chưa nổ hũ lần nào hoặc hũ tắt (hợp đồng §6.8) ⇒ trong 20 s đó vòng chờ phủ màn hình. Nhánh `6016` ngay trên
    (`:369-373`) đã tắt vòng chờ khi danh sách rỗng.
  - Vá: thay hai dòng `:374-375` bằng
    ```ts
            case CMD8Gate.JACKPOT_HISTORY:
              if (n.hasOwnProperty("jpl") && n.jpl.length > 0) {
                this.showPopupJackpotHistory(n.jpl);
              } else {
                CommonPrefabsManager.getInstance().hideLoading();
                this.showMessageUtil(this.GetLocalizeString("NoDataFound", "No data found"));
              }
    ```
    `CommonPrefabsManager` đã được import trong tệp (`:371` dùng nó). Khoá `NoDataFound` có sẵn trong bảng chữ của game:
    `subgames/eightgates/_frompack/8Gates_Localization.csv:17`, cột VN "Không tìm thấy dữ liệu".
  - **Người chơi thấy gì khác:** bấm lịch sử hũ khi chưa có lần nổ nào thì thấy ngay "Không tìm thấy dữ liệu" (trước: vòng chờ 20 s, không
    báo gì).
  - Cách kiểm (Preview, có đối chứng). Server Bát Môn chưa có, nên gọi thẳng hàm đã biên dịch như các vá trước (module đọc bằng
    `window.__require`):
    - Mở scene `EightGate` (bundle `eightgates`). Trong console:
      `C = window.__require("EightGateController").default.instance; P = window.__require("CommonPrefabsManager").default.getInstance()`.
    - Lượt rỗng: `P.showLoading(); C.OnReceiveMessageMiniGame(6011, null, {cmd: 6011, jpl: []})`.
      - Đã vá: `P.loadingUI.node.active` là `false` ngay sau lời gọi; toast "Không tìm thấy dữ liệu" hiện.
      - Đối chứng (cùng lệnh trên Preview chưa vá, hoặc bản build `6c6370ff7`): vòng chờ còn tới giây thứ 20, không toast.
    - Lượt có dữ liệu (không được đổi): `P.showLoading(); C.OnReceiveMessageMiniGame(6011, null, {cmd: 6011, jpl: [{T: Date.now(),
      tJpV: 50000000, rs: [3, 11, 19, 27], us: [{u: "a", b: 1000, jpV: 50000000}]}]})` ⇒ popup lịch sử hũ mở, một dòng, bốn bi màu cửa 3,
      vòng chờ tắt — giống hệt trước vá.

### Đã phát hành 26/12 trong gói X (lần build cuối) — Bát Môn (601) V-BM-4, làn Bát Môn + Tam Hoa

Một vá cho Bát Môn (gid client 99, `vgmn_99`, mã chuẩn 601), hợp đồng [`HOP-DONG-BAT-MON.md`](HOP-DONG-BAT-MON.md) §9, §12 (BM6). Lead gốc
17/12: **không** vào gói X, vào gói client kế; làn game không sửa repo client. **26/12: vào lần build cuối của gói X**, commit `b6cde4fdb`
(mục cuối tệp).
- Dòng dẫn đọc ở HEAD `cea147504` của `portal/go88-m1` (đã có V-BM-2 ⇒ từ dòng 376 trở đi lệch +7 so với hợp đồng, hợp đồng đọc ở
  `346b388ab`). Hitclub cùng dòng ở HEAD `7800956ec` (mục Hitclub cùng tên).

- **Vá V-BM-4 — nhãn số dư chạy tới số sau quyết toán trước khi bánh quay.** Tệp `assets/scripts/T058/EightGateController.ts`.
  - Lỗi (đọc mã): nhãn số dư chỉ vẽ lại khi cờ `canUpdateUserBalance` bật (`onUserInfoUpdate`, `checkNeedUpdateBalance`, `:211-221`). Cờ
    chỉ tắt ở Spinning (`:756`, do `6006`, `:334-344`) và bật lại ở ShowResult (`:767`); nhãn vẽ lại khi màn thắng chạy (`:827`, `:832`).
    WaitingForSpin (`:750-753`; client tự vào khi đồng hồ còn ≤ 3 s, `:930-932`; người vào giữa chừng, `:410`) không đụng cờ. Server
    quyết toán ở T + 25 s; `317` của quyết toán đi đường outbox ngay sau `COMMIT`, còn `6006` tới ở lần đọc DB kế của người kể (≤ 250 ms)
    ⇒ `317` thường tới **trước** `6006`, lúc client còn ở WaitingForSpin, cờ còn bật ⇒ nhãn chạy tới số đã gồm tiền thắng khoảng 10 s
    trước khi bánh dừng (lộ thắng/thua). Tiền đúng; chỉ là hiển thị (hợp đồng §9, lead nhận cho tới khi có vá này).
  - Vá: bốn chỗ, cùng một cờ.
    - `changeStateGame`, `case a.WaitingForSpin:` (`:750`) — dòng đầu của nhánh:
      ```ts
            case a.WaitingForSpin:
              this.canUpdateUserBalance = false;
      ```
    - `changeStateGame`, `case a.Betting:` (`:737`) — dòng đầu của nhánh:
      ```ts
            case a.Betting:
              if (!this.canUpdateUserBalance) {
                this.canUpdateUserBalance = true;
                this.checkNeedUpdateBalance();
              }
      ```
      Cần vì ván huỷ-hoàn không có `6006` (hợp đồng §4): client đi WaitingForSpin → Betting (`6005`, `:329-333`) mà không qua ShowResult;
      thiếu chỗ này cờ tắt suốt ván kế, kể cả `317` hoàn cược. Ván thường thì tới Betting cờ đã bật (ShowResult), nhánh không chạy.
    - `handleSubscribe`, gS 2 (`:408`, `:410`) — sau mỗi dòng gán pha:
      ```ts
                this.gameState = a.Betting;
                this.canUpdateUserBalance = true;
              } else {
                this.gameState = a.WaitingForSpin;
                this.canUpdateUserBalance = false;
      ```
      Người vào (hoặc nối lại, `onWsReconnected` `:204-207` chỉ đăng ký lại, không gọi `resetAllForNewGame`) giữa WaitingForSpin gán pha
      thẳng, không qua `changeStateGame` ⇒ cần tắt cờ ở đây. Nối lại lúc Spinning (cờ tắt) rồi ảnh chụp mới là Betting ⇒ bật lại; nhãn
      lấy số `p.m` của ảnh chụp ngay sau đó (`:459`, `:493-496`).
    - Đúng khuôn client Bầu Cua Bonus 3012 (`subgames/baucuabonus/scripts/T010/BauCuaBonusController.ts`): tắt cờ lúc tự ngừng cược
      (`noMoreBet`, `:624-629`), bật lại ở `23005` (`:178-180`).
  - **Người chơi thấy gì khác:** nhãn số dư đứng yên từ lúc "Ngừng nhận cược, chờ kết quả" tới màn thắng (trước: chạy tới số mới ngay lúc
    server quyết toán, khi bánh chưa quay). Cược nhận ở sát giây cuối mà `317` tới sau lúc client tự ngừng cược: nhãn trừ ở màn kết quả
    thay vì ngay. Ván huỷ: nhãn cộng tiền hoàn lúc `6005` ván kế.
  - Cách kiểm (Preview, có đối chứng). Gọi thẳng hàm đã biên dịch như V-BM-2 (module đọc bằng `window.__require`; pha: Betting 0,
    WaitingForSpin 1, `:42-47`):
    - Mở scene `EightGate` (bundle `eightgates`). Trong console:
      `C = window.__require("EightGateController").default.instance; G = window.__require("GamePlayManager").default.getInstance(); g0 = G.gold`.
    - Giữ ở WaitingForSpin: `C.changeStateGame(1); G.gold = g0 + 123000; C.onUserInfoUpdate(); [C.canUpdateUserBalance, C.moneyTemp === G.gold]`.
      - Đã vá: `[false, false]`, nhãn đứng yên.
      - Đối chứng (cùng lệnh trên Preview chưa vá, hoặc bản build của gói X): `[true, true]`, nhãn chạy tới số mới.
    - Thả ở Betting (ván huỷ): tiếp ngay `C.changeStateGame(0); [C.canUpdateUserBalance, C.moneyTemp === G.gold]` ⇒ đã vá `[true, true]`,
      nhãn chạy tới số mới.
    - Người vào giữa WaitingForSpin: `C.handleSubscribe({sid: 1, gS: 2, rmT: 2000, tFB: 25000, tFD: 3000}); C.canUpdateUserBalance` ⇒ đã vá
      `false`, đối chứng `true`. Rồi `C.handleSubscribe({sid: 2, gS: 2, rmT: 20000, tFB: 25000, tFD: 3000}); C.canUpdateUserBalance` ⇒
      `true` ở cả hai.
    - Không được đổi: ở Betting, `G.gold += 1000; C.onUserInfoUpdate(); C.moneyTemp === G.gold` ⇒ `true` ở cả hai (nhãn chạy ngay sau mỗi
      cược như trước). Xong: `G.gold = g0`, tải lại scene.

### Đã phát hành 26/12 trong gói X (chờ gói từ sau bản build `6c6370ff7`) — Cào Rùa 604: W-a, tiền thưởng J♥Q♥K♥ (làn Catte + Cào Rùa)

- **Vá W-a — bỏ hai phép cộng thưởng trong `finishThisGame`.** Tệp `subgames/bacay/scripts/T002/BaCayController.ts`. **26/12: vào lần build
  cuối của gói X**, commit `f5fb3d2bc` (mục cuối tệp).
  - Lỗi: server gửi số thật ở `1502` (Q2 = W-a, lead 17/12; [`HOP-DONG-CAO-RUA.md`](HOP-DONG-CAO-RUA.md) §8): `mX` = ròng của ghế, gồm
    thưởng J♥Q♥K♥ 3 × b do nhà trả; `m` = số dư sau quyết toán. Trang đã vẽ hiệu ứng "+b×3" của một ghế TRƯỚC `1502` thì cờ
    `isShowAnimBonusMoney` của ghế đó đã bật (`scripts/T608/PlayerView.ts:420-422`). Hiệu ứng được vẽ ở `BaCayController.ts:722` khi
    `1504` công khai đủ J♥Q♥K♥ của người khác, và ở `:961` khi mình tự lật đủ ba lá (`flipAllCard` → `showAnim3TayOfMe` `:979-990` →
    `addScoreUI`).
    `finishThisGame` thấy cờ thì cộng `this.bet * this.bonusJQKHeartMultiply` (3, `:78`) vào cả `mX` lẫn `m` (`:781-790`) ⇒
    `showResultTable` (`:1160-1162`) hiện tiền thắng và số dư dưới tên người nhận dư 3 × b.
  - Vá: bỏ hai khối `if (l.isShowAnimBonusMoney) { … += this.bet * this.bonusJQKHeartMultiply; }` (`:782-784`, `:788-790`). Giữ hiệu ứng
    "+b×3" (`showBonusMoneyFxForPlayer` ở `:722`, `:890`, `:961`) và giữ cờ (nó vẫn chặn vẽ hiệu ứng hai lần).
  - **Người chơi thấy gì khác:** ở ván có J♥Q♥K♥, tiền thắng bay ra và số dư dưới tên người nhận luôn là số của sổ, ở mọi trang (mức
    50.000, ba ghế: +248.000, không còn +398.000 ở trang đã vẽ hiệu ứng). Hiệu ứng "+150.000" vẫn hiện như cũ.
  - Chưa vá: sổ đúng; chỉ trang đã vẽ hiệu ứng trước `1502` hiện dư 3 × b ở ghế nhận, tới khung kế mang `m` của ghế đó (`1502` ván sau,
    hoặc `202` khi trang vào lại bàn). Khoảng một tay trong 22.100, cộng các ván admin set `named:jqk_hearts`.
  - Cách kiểm: hai trang ở một bàn 604, admin set `named:jqk_hearts` (trang Game bài) cho một trang; trang đó lật tay đủ ba lá trước khi
    hết giờ ⇒ ở cả hai trang, số bay ra = `mX` và số dưới tên = `m` của `1502` = số dư trên sổ. Lặp lại với "Tự động lật" bật ở trang
    nhận ⇒ cũng vậy. Phía server đã kiểm qua dây ở e2e `genb-caorua-wire.mjs` (R10: `mX` 248.000 = ròng trên sổ).
  - Dòng dẫn đọc ở HEAD `cea147504` của `portal/go88-m1`; bundle `bacay` và `PlayerView.ts` không đổi từ bản phát hành `6c6370ff7`
    (`git diff` rỗng), và hai phép cộng có trong `assets/bacay/index.dd06b.js` của bản đó [ĐO 17/12]. Bản ứng viên ở
    `H:\clients\_build\go88-1712` có cùng `bacay/index.dd06b.js` ⇒ chưa có vá này.

### Đã phát hành 26/12 trong gói X (chờ gói từ sau bản build `6c6370ff7`) — Tam Hoa (602) V-TH-1, làn Bát Môn + Tam Hoa

Một vá cho Tam Hoa (gid client 89, `vgmn_89`, bundle `dynastywheel`, mã chuẩn 602), hợp đồng [`HOP-DONG-TAM-HOA.md`](HOP-DONG-TAM-HOA.md)
§12 (TH1), câu 11. Lead gốc 17/12: vào gói client X; làn game không sửa repo client. **26/12: vào lần build cuối của gói X bằng cách vá
khác** — một chỗ ở `RMCAppInfoConfig.ts` thay cho năm chỗ đọc dưới đây, commit `2d4423dbc` (mục cuối tệp).
🔴 **Không có vá này thì không mở được game** ⇒ công tắc 602 ĐÓNG sau khi gộp backend, tới khi gói X phát hành.
- Dòng dẫn đọc ở HEAD `cea147504` của `portal/go88-m1` (đã có V-BCB-4 và V-BM-2). `DW` = `assets/subgames/dynastywheel/scripts`. Mã game
  trùng Hitclub từng byte sau khi đổi tên `T###`, cùng dòng (hợp đồng §0).
- Server không đổi theo vá: dây ở hợp đồng; nhánh backend `game/tamhoa`.

- **Vá V-TH-1 — mã thương hiệu: thiếu `app_info` thì Tam Hoa lấy nhóm G0.** Bốn tệp, năm chỗ đọc; dùng lại hàm của V-BCB-4.
  - Lỗi (đọc mã): `getBrandCodeConfig()` là `getAppInfoConfig().brandCode` (`assets/scripts/T607/RMCAppInfoConfig.ts:5-7`); profile cổng
    lúc đó không gửi `app_info` (từ 26/12 gửi `brandCode` = `bc114102`) ⇒ `getConfig` trả `null` ⇒ **TypeError**. Tam Hoa đọc mã ở 5 chỗ:
    - `DW/T053/DWChatController.ts:22` — `_initUI` lúc nạp scene ⇒ scene không dựng xong, không vào được game;
    - `DW/T053/DWConfig.ts:15`, `:19` — danh sách phỉnh;
    - `assets/scripts/T053/DWMD5.ts:36` — mỗi lần hiện chuỗi cam kết (`11000`, `11005`, `11006`);
    - `DW/T057/DWPopupPlayerListItem.ts:24` — mỗi dòng danh sách người chơi.
  - Vá: năm chỗ đọc trên `getBrandCodeConfig()` → `getBrandCodeConfigOrG0()`, và tên trong bốn dòng import:
    `DW/T053/DWChatController.ts:6`, `DW/T053/DWConfig.ts:3`, `assets/scripts/T053/DWMD5.ts:6`, `DW/T057/DWPopupPlayerListItem.ts:2`. Hàm
    `getBrandCodeConfigOrG0` đã có (`T607/RMCAppInfoConfig.ts:10-13`, vá V-BCB-4): trả `"bc114102"` (`BRAND_CODE.BC102`, nhóm G0,
    `T117/GbBrandChecker.ts:2`, `:20`) khi không có `app_info`. Đường dẫn import giữ nguyên, chỉ đổi tên hàm. Không thêm hàm mới, không đổi
    `RMCAppInfoConfig.ts`. Chú thích tiếng Anh một dòng ở mỗi tệp, theo khuôn V-BCB-4:
    `// Portal patch (V-TH-1): the portal's profile sends no app_info; Tam Hoa then reads the G0 group (bc114102).`
  - **Người chơi thấy gì khác:** vào được game (trước: TypeError, scene không dựng). Nhóm G0:
    - phỉnh `1K · 5K · 10K · 100K · 500K · 1 tr · 5 tr · 10 tr · 50 tr`, mặc định thứ 3 (10K) (`DW/T053/DWConfig.ts:11`, `:22-24`) — khớp
      mức tối thiểu 1.000, bội 1.000 của server (hợp đồng câu 5);
    - khung chat `chatPrefabHit` (`DW/T053/DWChatController.ts:27`);
    - khung chuỗi cam kết dùng bố cục `hX`/`hWidth`/`hMaxchar` khi hiện đủ chuỗi (`assets/scripts/T053/DWMD5.ts:43-47`);
    - danh sách người chơi: không đổi (`DW/T057/DWPopupPlayerListItem.ts:27` gọi `isG0()` rồi bỏ kết quả).
  - Cách kiểm:
    - tĩnh: `grep -c "getBrandCodeConfig()"` trên bốn tệp = 0; trên toàn `assets` 41 → 36; `grep -c "getBrandCodeConfigOrG0()"` trên bốn tệp
      = 5;
    - Preview với profile cổng (không `app_info`): mở scene `TamHoa` (bundle `dynastywheel`) ⇒ không lỗi console, 9 nút phỉnh 1K…50M, phỉnh 10K
      chọn sẵn. Đối chứng `cea147504`: TypeError `Cannot read properties of null (reading 'brandCode')` ở `_initUI`;
    - trên server thật (sau khi mở công tắc 602, chỉ khi chủ dự án cho): đăng ký nhận `11000` ⇒ chuỗi `md5` hiện ở khung cam kết, không lỗi
      console; mở danh sách người chơi ⇒ hiện tên và số dư.

## Bản build `cea147504` — gói X 3.27 (2026-12-17)

Phiếu lead gốc `client-goi-x-327` (17/12): một bản build mỗi cổng, Go88 trước, gom mọi vá của các mục "Chờ gói (lần build gộp kế, sau bản
build `6c6370ff7`)" ở trên, đường X của so sánh 3.27 với 3.26 (X1, X2 = VL-2), và V-BM-2 của làn Bát Môn 5001. **Trạng thái: ĐÃ PREVIEW,
ĐÃ BUILD (`go88-1712`), ĐÃ KIỂM (mục kết quả dưới); CHƯA PHÁT HÀNH** (chỉ chủ duyệt phát hành; làn không rsync).
- Commit `cea147504e41c28cd136d1840685a5d9af9f15d3` trên `portal/go88-m1` (chưa push). Bản build trước là `6c6370ff7` (`go88-1512`).
- Tám commit đầu sau `6c6370ff7`, đã kiểm ở mục "Chờ gói" của chúng (kiểm lại trên bản build ở bước kiểm sau build): `471c9ebbd` Đếm Lá,
  `d222f755c` D-3, `e31220967` D-1, `7aa7b1547` hũ sảnh không có dòng Thần Tài, `68860225c` B5.3, `cdc3ceff2` D-CAM, `064cb30a2` FAQ-1,
  `fd806d6ac` V-C8-1/2/3. Gói X, sau `fd806d6ac`:

  | Commit | Vá | Đặc tả |
  |---|---|---|
  | `7f5fa3a2f` | V-VO-1, V-VO-2, V-VO-3 | mục "Đã phát hành … V7 Volta" |
  | `5c01c26e6` | K2 | mục "Đã phát hành … Keno 2415" |
  | `5d0168bb9` | K1, K4, K5, K6 | như trên |
  | `c148a781f` | L1, L3, L8 | mục "Đã phát hành … Lô Đề Siêu Tốc MD5" |
  | `7fc3bc73a` | V-BCB-2, V-BCB-3, V-BCB-4 | mục "Đã phát hành … Bầu Cua Bonus 97" |
  | `4e8ab0591` | W-PH1 | dưới đây |
  | `6f16bdebb` | VL-2 (X2 của 3.27) | dưới đây |
  | `5ff3298b0`, `2e78ac011` | X1 (3 khung ô 321, rồi 9 khung) | dưới đây |
  | `cea147504` | V-BM-2 | dưới đây |

- Không làm (lead gốc 17/12): V-BCB-5 (sảnh server phát đã có `vgmn_97`); L-RI1 (thay bằng X1); V-BM-3.
- Dòng dẫn trong mục này là của `cea147504`. Mỗi chỗ đổi trong mã có chú thích `Portal patch (<mã vá>)`. Biên dịch TS 0 lỗi. 26 tệp chữ đổi từ `fd806d6ac`: LF, không BOM.
- **Reword 17/12.** V-VO lên nhánh 15/12 bằng commit "wip:" `d7158991d`: Preview chưa chạy được (máy tắt nâng RAM). Preview đạt 17/12 ⇒
  dựng lại 10 commit bằng git plumbing (công cụ `reword.py` của làn), chỉ đổi lời commit V-VO; cây từng commit giữ nguyên, diff cây cũ/mới
  bằng 0. Cũ → mới: `d7158991d` → `7f5fa3a2f`, `48263167c` → `5c01c26e6`, `ba81e77c0` → `5d0168bb9`, `e03ce1871` → `c148a781f`,
  `35ddf5c0f` → `7fc3bc73a`, `dbb614486` → `4e8ab0591`, `1fba74710` → `6f16bdebb`, `346b388ab` → `5ff3298b0`, `09ac6411e` → `2e78ac011`,
  `a96d6da50` → `cea147504`. Dòng dẫn "ở `d7158991d`" trong các mục trên vẫn đúng ở `7f5fa3a2f` (cùng cây).

### Vá mới trong gói X (không có mục "Chờ gói")

- **Vá W-PH1 — popup "Cảnh báo" không nạp trang khi cổng không có trang cho luồng của nó.** Tệp
  `T630/WarningPhishingLiveStreamViewController.ts:116-121` (`loadWebView`).
  - Lỗi (đọc mã; làn sảnh ghi nhận 17/12, mục "sảnh: ô có ảnh từ xa…" ở trên): `PopupWarningPhishing` hiện lúc đăng nhập khi
    `warningPhishing.active` (mặc định true). `loadWebView` đặt `webView.url` = `homeUrl` + `urlHtml("vgmn_115")` + `"&enableSound=…&token=…"`
    (`addParamToUrl` luôn nối bằng `&`). Hồ sơ cổng không có mục `livestreamGames` cho `vgmn_115` ⇒ `urlHtml` rỗng ⇒ iframe hỏi chính origin
    `/&enableSound=…&token=…`: token phiên nằm trong path, và trang trả về không phải trang cảnh báo.
  - Vá: `urlHtml` rỗng ⇒ `return`, không đặt `url`. Popup vẫn hiện như cũ. Lead chọn cách (b) này, thay cho tắt popup bằng hồ sơ (người
    chơi sẽ thấy khác).
  - **Người chơi thấy gì khác:** khung trong popup trống thay vì một trang sai; không còn yêu cầu nào mang token trên đường dẫn.
- **Vá VL-2 (X2 của 3.27) — Liêng theo client 3.27.** Tệp `subgames/lieng/scripts/T585/LiengController.ts` (`setOtherPlayerCards` `:637`, chú
  thích `:646`; `changeTurn` `:830`, vá `:865-866`).
  - Nguồn: đường X của so sánh 3.27 với 3.26 (chủ chốt): client ta giữ 3.26 và nhận đúng hai chỗ 3.27 đổi trong `LiengController`, lấy từ
    diff đã chuẩn hoá của làn "HITCLUB + GO88" (gói `giao_x`, cùng byte cho hai site). Phần còn lại của diff thô là đổi tên do minifier. Mã
    VL-1 không nằm trong hai đoạn này.
  - `setOtherPlayerCards`: 3.26 chỉ dựng ghế khi `gameState` khác 5, ngược lại xoá về 0. 3.27 đổi 5 thành 0, luôn dựng ghế, rồi tắt
    `_dangPhatBai`. Không chỗ nào của client (3.26 hay 3.27) đặt `gameState` = 5, và server gửi `gS` 1 hoặc 4 (`LiengFrames.cs:321`) ⇒ không
    bàn nào ta phục vụ đổi hành vi. Giữ để theo 3.27.
  - `changeTurn`: `playerBetBefore` đọc 0 cho ghế không có ô cược, thay vì ném `TypeError` ở `h.tableBetUI.money`.
  - **Người chơi thấy gì khác:** không, trừ ghế không có ô cược (trước: lỗi JS giữa lượt).
- **Vá X1 — 12 khung mới của sảnh 3.27 vào atlas sảnh.** Tệp `assets/_atlas/gameIcon.png`, `gameIcon.plist`, `gameIcon.plist.meta`,
  `gameIcon.png.meta`.
  - Lỗi (đo, làn sảnh 17/12; `tools/lobby_art_check.py` trên `H:\clients\_build\go88-1512`): sảnh server phát (bản chép từ trang thật) gọi
    frame của atlas 3.27 mà atlas 3.26 của ta không có ⇒ ô rơi về `addIconDefault`. Ô 321 (Xóc Đĩa BigWin) cần `icon_xocdia_bigwin_big`,
    `icon_xocdia_bigwin_small`, `icon_tp_xocdiaBigwin_small`; 8 ô khác cần một trong 9 frame `TQ`, `aztec`, `batmon`, `bongdanova`, `capybara`,
    `coquay`, `hachong`, `longtu`, `thoquaduong` (chưa ô nào dùng `capybara`).
  - Vá: 12 PNG lấy từ trang 3.27 (làn HITCLUB + GO88 giao `giao_x`, `giao_x2`: không xoay, offset 0, không cắt), xếp vào chỗ trống của
    `gameIcon.png`: cách 2 px trong suốt, không đè điểm ảnh cũ nào, thiếu chỗ thì mở cột mới bên phải. Vẫn một trang. Mọi frame cũ giữ rect,
    điểm ảnh và subMeta; subMeta mới mang uuid frame của 3.27 (không trùng `.meta` nào khác). Trang 1752×1975 → 2070×1975 (`5ff3298b0`) →
    2388×1975 (`2e78ac011`). Bộ nhớ texture RGBA 13,8 MB → 18,9 MB (lead chấp nhận atlas lớn hơn).
  - Công cụ của làn (ngoài repo): `apply-x1b.py` xếp và ghi bốn tệp; `verify-x1.py` so với HEAD: 57/57 frame cũ trùng điểm ảnh, trang
    không đổi ngoài khung mới, 9/9 khung mới bằng PNG giao, vòng 2 px trong suốt, không chồng nhau. Bốn đột biến (một điểm ảnh cũ, một rect
    cũ, một điểm ảnh mới, một uuid mới) đều ĐỎ.
  - Server đi cùng, chờ phát hành (nhánh `client/goi-x` của repo nền tảng): `1e4df28ef` gửi ô 321 nguyên văn (bỏ `urlIconRemote` và ảnh banner
    của ta); `bc74ff49f` bỏ 8 ô X1 vẽ được khỏi `ArtMissing` (Go88 còn `kts_9967`, `chan`). 🔴 **Hai commit đó phải lên cùng bản build
    này**: sảnh mới với client cũ ⇒ 9 ô về ô mặc định; client mới với sảnh cũ ⇒ ô 321 vẫn có chữ đè.
  - **Người chơi thấy gì khác:** 9 ô sảnh có ảnh thật (trước: ô mặc định có tên game); ô 321 hết chữ đè (lỗi L-RI1).
- **Vá V-BM-2 — Bát Môn: lịch sử hũ rỗng thì tắt vòng tải và báo.** Tệp `T058/EightGateController.ts:374-382`.
  - Lỗi (đọc mã, làn Bát Môn 5001): nút lịch sử hũ gửi 6011 rồi bật vòng tải (`onClickShowPopupJackpotHistory`, `:1065-1069`); câu trả 6011 chỉ mở popup khi `jpl` không rỗng,
    ngược lại không làm gì ⇒ vòng tải ở lại tới hạn 20 s (`T641/CommonPrefabsManager.ts:208-230`). Server gửi `jpl: []` khi chưa ai trúng hũ.
  - Vá: như câu trả `PLAYER_LIST` ngay trên, `jpl` rỗng hay thiếu ⇒ `hideLoading()` rồi `showMessageUtil` khoá `NoDataFound` ("Không tìm thấy
    dữ liệu", `8Gates_Localization.csv:17`). Có dòng ⇒ mở popup như cũ.
  - **Người chơi thấy gì khác:** bấm lịch sử hũ khi chưa có hũ ⇒ thông báo ngay, không còn vòng tải 20 s.

### Kiểm bằng Preview (17/12)

Khoá `editor-build` của văn phòng chung do làn giữ từ 07:27 (BANG_TIN); một editor. Kịch bản `goix-test.js` của làn (cùng một bản cho bốn
lượt), cùng `vvo-test.js` cho V-VO: gọi đúng hàm đã vá trên một `this` thay thế hay trên thể hiện của lớp, ghi kết quả. Mọi POST HTTP và hàm
mở URL bị thay trong lúc gọi (không gửi gì). Atlas X1 đọc như sảnh dùng: `LobbyViewController.spritesLobby` trong prefab `NewLobby` của scene
`LobbyNew`.
- Trước: bản build `6c6370ff7` (`H:\clients\_build\go88-1512`, máy chủ tĩnh của làn có CSP cổng). Sau: Preview editor 2.4.15 trên
  `cea147504`, qua proxy của làn không CSP (trang Preview có script nội tuyến; CSP kiểm trên bản build).

  | Vá | Trước (`6c6370ff7`) | Sau (Preview) |
  |---|---|---|
  | K1 | 128,639 / +1,004 (ô và tổng ngày) | 128,640 / +1,005 |
  | K2 | node `PlayWeb` bật; `onPlayWebView` mở `…&token=…` | node tắt; 0 URL mở |
  | K4 | 1 câu và 0 câu: vòng chọn câu không thoát (bộ canh 200 000 lần `Math.random` trong một khung nổ) | 1 câu hiện câu đó; 0 câu giữ chữ; 0 lần nổ |
  | K5 | 0 dòng hiện | 2 dòng (`tst` trùng hiện 1 lần); tên mình vàng, người khác cam |
  | K6 | `keno.vngapi.info`, `wspub-keno.ggclick.net` | `""`, `""` |
  | L1 | `2009.9999999999998` ở cả ba đường | `2010` |
  | L3 | callback không được gọi | callback nhận `null` |
  | L8 | lưu số `480`; kỳ đầu ngày sau và F5 ngày sau bị bỏ popup | lưu `"20261217-0480"`; hai trường hợp đó hiện popup |
  | V-BCB-4 | TypeError `brandCode` (`setPlayerInfo`, danh sách phỉnh) | nhóm G0, `setPlayerInfo` chạy |
  | V-BCB-3 | mặc định `true`; `gS` 2 hết giờ, `gS` 1, pha thưởng: cho bấm | mặc định `false`; chỉ `gS` 2 còn giờ cho bấm |
  | V-BCB-2 | lịch sử 1 ván + 2 ván mới ⇒ `[3]` | `[1, 2, 3]`; đầy 30 vẫn bỏ ván cũ nhất |
  | W-PH1 | iframe `…/&enableSound=…&token=…` | `url` rỗng, 0 yêu cầu |
  | VL-2 | `gameState` 5: ghế không dựng; `changeTurn` ném TypeError `money` | ghế dựng, cược 500; không ném, `playerBetBefore` 0 |
  | V-BM-2 | `jpl` rỗng hay thiếu: vòng tải còn, 0 thông báo | vòng tải tắt, "No data found"; `jpl` có dòng ⇒ popup |
  | X1 | atlas 54 frame, 0/12 frame mới, 1752×1975 | 66 frame, 12/12, rect khớp plist 13/13 (kèm `icon_tp_rongho_big`), 2388×1975 |
  | V-VO-1 | 0 lần 1805 sau login mini | Volta, hộp chat mở: đúng 1; hộp chat đóng: 0; sảnh: 0 |
  | V-VO-2 | `"500"` giữ chuỗi, nhãn NaN | số 1500, nhãn 1,500 |
  | V-VO-3 | lớp "đang tải" còn sau cược bị từ chối | `hideLoading` trước popup |

- Ảnh: `H:\clients\_anh-preview\goi-x\go88-prev-sau-x1.png` (12 frame mới và Rồng Hổ vẽ bằng `cc.Sprite` trên màn Login), đối chứng
  `go88-build-truoc.png`.
- Lỗi ngoài phép đo, có cả trước lẫn sau: `configJackpotsNode` null lúc nạp sảnh (như ở V-C8); bốn dòng "Failed to `new X()` under the
  hood" (đã ghi ở trên). Bản đối chứng còn 111 TypeError `opacity`: do chính bộ canh K4 ném giữa `ActionManager.update`.

### Kết quả build và kiểm (bản build `cea147504`, 2026-12-17)

Build bằng dòng lệnh như bản `6c6370ff7` (`platform=web-mobile;debug=false;md5Cache=true;buildPath=../_build/go88-1712`), 08:03:27–10:18:05,
exit 0. Khoá `editor-build` của văn phòng chung do làn giữ; một editor.
- Ra thư mục mới `H:\clients\_build\go88-1712\web-mobile`. `go88-1512` không đổi: `sha256sum -c` theo bảng của nó đạt, bảng vẫn `cab7c117…`.
- Tải máy (mẫu 5 phút, 26 mẫu): CPU trung vị 96,5 %, 20 mẫu từ 90 % trở lên; RAM trống 0,4–24,4 GB trên 63,8 GB; editor dùng tới 24,8 GB.
- Kiểm trước build (`buildcheck.py pre`) đạt hết: editor chính hãng, cây sạch, `temp/` đã xoá.
- Kiểm sau build (`buildcheck.py post`) đạt hết:
  - builtin-extensions không đổi; HEAD không đổi; cây sạch;
  - nhật ký 1 036 dòng, "Generating html" đúng 1 lần, 0 dòng `error` / `failed` ngoài các dòng đã biết, 58 gói;
  - 12 308 tệp, 0 dấu `RB_INIT` / `rbInitialization` / `RB1003`;
  - `index.html` không script nội tuyến, 8 `script src` đều có tệp;
  - `app-config.json` ở gốc, `IPMaster1` = `"/ws/banca"` (B5.3); không `config-enc-v2.json`, không wasm; bản build không mang profile `/8go88`.
- Bảng băm. Lệnh: `cd H:/clients/_build/go88-1712/web-mobile && find . -type f -print0 | LC_ALL=C sort -z | xargs -0 sha256sum -b > ../sha256.txt && sha256sum ../sha256.txt`
  ⇒ `3aad45e27739391b13102a6f770aa2756d56ef9d8a94faca042e2a2b5053de2e`.
- So với bản `6c6370ff7` (bảng `cab7c117…`):
  - 12 287 tệp trùng từng byte, engine trùng;
  - khác nội dung: `app-config.json` (thêm `IPMaster1`), `index.html` (trỏ `main` và `settings` mới);
  - đổi tên băm, 19 tệp cũ thành 19 tệp mới: `main.*.js`; `settings`; index và config của bảy bundle `main`, `keno`, `ktek_fish_1999`, `lieng`,
    `lodest`, `baucuabonus`, `tldl`; một tệp import của `keno` (`Keno.fire`, K2); tệp import gói của `main` chứa SpriteAtlas `gameIcon.plist`
    (thêm 12 frame X1); texture atlas sảnh `b5fe3530…` (X1);
  - đúng các bundle chứa 37 tệp đổi từ `6c6370ff7`. Texture trong bản build trùng từng byte `assets/_atlas/gameIcon.png` ở `cea147504`.
- `build-info.json` cạnh `web-mobile` do `buildinfo.py` của làn viết sau commit tài liệu này (`platformCommit` = commit đó).

Kiểm trên bản build, máy chủ tĩnh của làn có CSP cổng; cùng kịch bản với Preview (`goix\post-checks.sh` của làn chạy cả năm lượt):
- `goix-test.js` và `vvo-test.js`: trùng kết quả Preview từng ô (`cmp-out.py`, 251 và 51 ô), trừ `mode` và cỡ vùng nhìn thấy (cửa sổ khác).
  Gồm X2 (VL-2) và mọi vá trong bảng Preview ở trên; đối chứng `go88-1512` mang các lỗi cũ như cột "Trước".
- D-CAM (`dcam-test.js`): 5 chạm ⇒ 5 điểm ngắm, 5 `ON_SEND_FIRE`, 0 TypeError; `_camera` null, `Camera.main` "Main Camera". Đối chứng
  `go88-1512`: 0 lần bắn, 5 TypeError.
- FAQ-1 (`faq1-test.js`): 3 lượt, popup vẽ ảnh, 0 lỗi. Đối chứng: 3 lượt `i.getContent is not a function`.
  - Với hồ sơ server phát (`popupFAQRemoteConfig` `{}`, lead gốc giữ cho đợt phát hành này; 17/12, `goix/faq-empty-test.js`): đường của
    game (`showPopupFAQRemote`) ⇒ không mở popup FAQ, hiện thông báo "Không thể kết nối đến máy chủ. Xin Thử lại!"; mở thẳng prefab (như
    Long Tu) ⇒ bảng "tải lỗi" của popup, 0 ảnh. 0 lỗi; mã của FAQ-1 không chạy tới. Như nhau trên `go88-1712` và `hitclub-1712`.
- V-C8 (`vc8-test.js`): ô TXJ ⇒ cảnh `C5TaiXiuJackpotBuild`, `gameID` `lctp_sicbo_77782`, có `verifyToken`; Baccarat `lctp_baccarat_77779`;
  không cấu hình ⇒ 0 socket; FALLBACK 0 khoá, 0 host cũ; 0 yêu cầu ra ngoài origin. Đối chứng: FALLBACK 6 khoá và 28 host cũ, TXJ không
  có `gameID` của nó.
- Sảnh, với sảnh do server của nhánh `client/goi-x` dựng (`SimmsJsonProfile.Build`, gồm `1e4df28ef` và `bc74ff49f`):
  - `assets/main/import` có 8 tên prefab sảnh trần, 0 hậu tố `_<uuid8>`;
  - `lobby-test.js`: `mapPrefabLobby` 8/8, icon 82/82, 6 tab và 0 lỗi `sortTab`. Đột biến bỏ khoá `Icoline` ⇒ ĐỎ (5 trên 6 tab ném lỗi);
  - `x1tile-test.js`: 9/9 ô X1 vẽ bằng frame thật, 0 nhãn, kể cả 321 (`icon_xocdia_bigwin_big`); atlas 66 frame. Còn vẽ ô mặc định:
    `kts_9967` (frame `55`; ẩn bởi `gameremove`) và năm ô C5 có `icon` rỗng (327, 323, 324, 322, 435). Đột biến đổi `icon` của 321 ⇒ ô mặc
    định có nhãn, ĐỎ. Đối chứng `go88-1512`: 9 ô về ô mặc định có nhãn;
  - `tools/lobby_art_check.py`: exit 0, `0 items MISSING, 0 MISFIT; 168 OK, 5 DEFAULT, 0 REMOTE, 13 HIDDEN, 9 SKIPPED, 9 NOTE` (đối chứng
    `go88-1512`: 160 OK, 13 DEFAULT).
- Lỗi ngoài phép đo, có ở cả bản build và đối chứng: `configJackpotsNode` null; `"not found" is not valid JSON` (máy chủ tĩnh trả 404 cho
  `/auth/token/login`, `/loyalty/ext/v1/profile`). Riêng Go88, V-C8 có một rejection `Cannot read properties of null (reading 'node')`
  (lượt không cấu hình), đối chứng `go88-1512` có ở cùng lượt. Hitclub không có.
- Ảnh: `H:\clients\_anh-preview\goi-x\go88-1712-*.png`; đối chứng sảnh `go88-1512-x1-sanh.png`.

e2e: `e2e/genb-local.mjs` pha `fish`, `E2E_FISH_RELEASED=1`, `E2E_CLIENT_ROLE=candidate`, cụm PostgreSQL test riêng của làn.
- PASS trên `go88-1712` (bảng `3aad45e2…`), backend của nhánh `client/goi-x` trên main `209e30230`:
  - build `--no-incremental` 0 cảnh báo; test `GenerationBLobby`, `GenerationBRest`, `GenerationBBanner`, `Composition` 52/52, GameHost
    `Composition` 4/4; hồ sơ `/8go88` và `/ahit` trùng từng byte bản đã kiểm sảnh;
  - won 1 000, đối soát 30 giao dịch / 60 bút toán;
  - sau đó nhánh rebase lên `3223e8481`, chỉ thêm mã test `StagedClock` và nhật ký.

  Lần trên main `dad0da394`, chi tiết:
  - D-IPM: `IPMaster1` `"/ws/banca"`;
  - boot, login (nhãn 5,000,000 = sổ), ô cá ⇒ 1031 `gmId` "1999", 1001; lịch sử hũ HTTP 200 "no jackpot"; phòng 1: 1006 trả wss của site, 2001;
  - D-CAM: 1 bộ nghe `TouchListener`, `_camera` lúc gọi null, `Camera.main` "Main Camera", ngắm được;
  - bắn: 25 lần 2005, trang không gán camera; phiên 2400 status 1, buy-in 5 000 000, staked 2 500, won 2 700, 25 viên;
  - 0 vi phạm CSP, 0 lỗi không bắt, 0 yêu cầu ra ngoài origin, 0 HTTP 5xx; đối soát sạch (29 tài khoản, 31 giao dịch, 62 bút toán);
    công tắc 2400 đóng lại như lúc vào.
  - Lần chạy trên backend trước rebase (main `121e62698`) cũng PASS: 25 lần 2005, won 4 000, đối soát sạch.
- Bước "D-CAM" trước đây đòi `_camera` khác null nên ĐỎ trên bản này. Lead gốc chọn kiểm theo hành vi (17/12, [`HOP-DONG-BAN-CA.md`](HOP-DONG-BAN-CA.md)
  §3.3; commit `d95e0f04d`).
- Đột biến (backend trước rebase; bước D-CAM chỉ đọc trang), ĐỎ đúng ở bước D-CAM:
  - bản sao bỏ vá D-CAM: `cp -al H:/clients/_build/go88-1712/web-mobile H:/clients/_lan-client-x-1712/dcam-mut/web-mobile`; rồi
    `assets/ktek_fish_1999/index.fec44.js` ghi thành tệp mới, `(this._camera||cc.Camera.main).getScreenToWorldPoint` ⇒
    `this._camera.getScreenToWorldPoint` (tệp `ac24275d…`, gốc `27864d19…` không đổi). Bảng `53a20db12f27c686b59d4a00813ecdfa6fb8a681041c0326c9e4131f72c24cfa`.
    Kết quả `aimed: false`, `Cannot read properties of null (reading 'getScreenToWorldPoint')`;
  - đầu dò tìm một lớp không có ⇒ `aims: []`, FAIL. Khôi phục đúng từng byte.
- Ảnh bàn: `H:\clients\_anh-preview\goi-x\go88-1712-e2e-fish-desk.png`, từ lần chạy trước rebase (số dư 5,001,500 = 5 000 000 − 2 500 + 4 000).

### Đã phát hành 26/12 trong gói X (lần build cuối, sau bản build `cea147504`) — đợt lỗi của chủ 18/12

Lead gốc lọc ảnh lỗi của chủ (`Pictures\Screenshots\Loi\`) và duyệt 18/12: FG-1, ML-1, X-C2, X-C4, gỡ VX-2 và VX-3 (số đo của làn Xóc
Đĩa 2009) vào CÙNG gói X. Lúc đó gói X
chưa phát hành, nên không build riêng; chủ duyệt và build 26/12. Preview có đối chứng ở mục cuối. Commit trên
`portal/go88-m1` (chưa push), sau `cea147504`:

| Commit | Vá |
|---|---|
| `cddd420f2` | FG-1 |
| `ce29dfa85` | ML-1 |
| `e3be15be2` | X-C2 |
| `be92309af` | X-C4 |
| `9b0b80b21` | gỡ VX-2 (revert `5a6df8aaa`) |
| `292fc3f40` | VX-3 |

- X-C3 chỉ có ở Hitclub: `getInbox`, `getTopTX`, `getTopTXMd5` của Go88 vốn đã chặn URL rỗng (`T606/GamePlayManager.ts:894`, `:827`, `:860`).
- Không làm: X-C1 (nút Tin tức mở hộp thư; người chơi thấy khác, chờ chủ).
- Mỗi chỗ đổi có chú thích `Portal patch (<mã vá>)`. Biên dịch TS 0 lỗi (`tscheck.js` của làn, các tệp `.ts` đổi); `node --check` hai tệp `Ext`
  đạt. Tệp đổi: LF, không BOM (`fairygui.js` một dòng, không xuống dòng cuối, như gốc).

- **Vá FG-1 — chữ nhiều dòng của game C5 (FairyGUI) không đè nhau; Baccarat Long Bảo (328) hết chữ cửa đè.** Tệp `assets/Ext/fairygui.js`
  (một dòng): chỗ duy nhất `o=!!n&&2===Number(n[1])&&Number(n[2])<4;` ⇒ `o=!0;` kèm chú thích.
  - Lỗi (ảnh `baccaratlongbao.png` của chủ; đo trên `hitclub-1712` và `go88-1712`, cùng số): `GTextField.updateFontSize` của FairyGUI (plugin của bản gốc) rẽ theo
    `cc.ENGINE_VERSION`. Với chữ bitmap, engine < 2.4 đặt `lineHeight = fntSize + (leading + 4) * fntSize / labelFs`; còn lại đặt
    `labelFs + leading + 4`. Engine của ta là 2.4.15 kèm bản vá "[ngu nghia 2.1.3]" (`engine-patch/2.4.15-a5786-nhan213.patch`, `bmfont.js`
    `_getFontScale`: lineHeight nhân `fontSize / fntSize` với mọi overflow, như 2.1.3), nên nhánh 2.4 bị nhân thêm một lần nữa và dòng sau đè
    dòng trước. Bản gốc chạy 2.1.3, nơi phép thử trên ra true. Ví dụ ô cửa "CON\nLONG BẢO": font gốc cỡ 36, hiện cỡ 18, leading −1 ⇒
    lineHeight 21, tức khoảng dòng thật 10,5 px; nhánh < 2.4 cho 42, tức 21 px, khớp trang thật.
  - Vá: luôn đi nhánh < 2.4. Chỉ 8 bundle C5 dùng FairyGUI: `c5_baccarat` (Long Bảo), `c5_baccarat2`, `c5_rongho`, `c5_baucua103`,
    `c5_xocdialivebigwin`, `c5_sicbobigwin`, `c5_roulette`, `c5_taixiujackpot`.
  - **Người chơi thấy gì khác:** tám ô cửa Long Bảo xuống dòng như trang thật; ở `c5_baucua103`, `c5_rongho`, `c5_taixiujackpot` vài nhãn một
    dòng xê dịch 1–2 px; bốn game kia không đổi điểm ảnh nào.
- **Vá ML-1 — mỗi lần đổi tab không còn thêm một vòng chính; chữ chạy đầu sảnh giữ tốc độ.** Tệp `assets/Ext/cc-loader-213-compat.js:286-297`
  (mục 14): `cc.game._stTimeWithRAF = cc.game._stTime`, không áp trong editor.
  - Lỗi (ảnh `chuchay.png`): game đặt `setFrameRate(59)` khi `EVENT_HIDE` và 60 khi `EVENT_SHOW` (`T606/GamePlayManager.ts` init,
    `T602/CalculatorLockManager.ts` `onAppHide` / `onAppShow`). Ở 2.4.15, khung của tốc độ khác 60 và 30 đi qua `_stTimeWithRAF`
    (`engine/cocos2d/core/CCGame.js:600-608`): một `setTimeout` rồi mới xin `requestAnimationFrame`, và chỉ trả id của timeout;
    `setFrameRate` (`:245-254`) huỷ bằng `clearTimeout`. Tab ẩn thì timeout đã chạy, còn rAF của nó chờ tab hiện lại ⇒ `setFrameRate(60)` không
    huỷ được gì, vòng cũ thức dậy bên cạnh vòng mới. Mỗi lần ẩn–hiện thêm một vòng chính. Chữ chạy (`T602/BroadCastBigWin.ts:37-44`) dời
    `speed` = 2 điểm mỗi vòng (`resources/BroadCast/BroadcastBigWin.prefab:405`), nên chạy nhanh gấp N. Tốc độ do client đặt; server chỉ gửi
    chữ (`mgs`, `params`). 2.1.3 không có `_stTimeWithRAF` (engine gốc `cocos2d-js-min.a5786.js`, cả 2.3.3), chỉ có `_stTime`: một
    `setTimeout` mà `clearTimeout` huỷ trọn.
  - Vá: cho tốc độ 59 dùng `_stTime` của chính engine; `_setAnimFrame` đọc `this._stTimeWithRAF` mỗi lần gọi nên nhận hàm mới.
  - **Người chơi thấy gì khác:** chữ chạy và mọi thứ chạy theo khung (hoạt ảnh, đồng hồ đếm theo khung) giữ tốc độ sau khi đổi tab.
- **Vá X-C2 — câu trả HTTP 2xx không phải JSON gọi callback lỗi.** Tệp `T606/GameHTTPManager.ts`, ba hàm cùng hình:
  - `sendGetHttpRequestWithToken` (`:139`, vá `:144-153`): `JSON.parse` ném ra khỏi `onreadystatechange` ⇒ không callback nào chạy;
  - `sendPostHttpRequestBase` (`:189`, vá `:200-204`) và `sendPostHttpRequestWithMap` (`:254`, vá `:266-269`): `if (i) n(i)` không có nhánh
    else ⇒ câu trả không parse được hay parse ra rỗng thì im lặng.
  - Nguồn: làn sảnh đời B (phiếu C) nêu `:187-192`; làn quét cùng hình và vá cả ba. `sendGetHttpRequest` không cùng hình (nuốt lỗi parse rồi gọi
    callback thành công với `null`, các nơi gọi đã chịu `null`): không đổi.
  - Vá: gọi callback lỗi với chữ chung `r` ("Không thể kết nối đến máy chủ, xin hãy thử lại.").
  - **Người chơi thấy gì khác:** khi máy chủ trả một trang lỗi HTML (502 của proxy với mã 2xx, trang bảo trì), vòng tải tắt và có thông báo,
    thay vì quay mãi.
- **Vá X-C4 — hộp thư vẫn hiện thư riêng khi lời gọi thư hệ thống lỗi.** Tệp `T621/PopupMail.ts:79-105` (`creatMail`).
  - Lỗi: thư riêng (`api_inbox_user`) chỉ được vẽ trong callback thành công của lời gọi thứ hai (`api_inbox_system`). Lời gọi đó lỗi hay trả
    không có `data` ⇒ không vẽ gì, kể cả thư riêng đã có.
  - Vá: hàm `showUserMail` vẽ thư riêng; gọi nó khi lời gọi hệ thống lỗi hay không có `data`. Có `data` thì như cũ.
  - **Người chơi thấy gì khác:** thư riêng hiện cả khi thư hệ thống không tải được.
- **Gỡ VX-2 — dòng bàn chung Xóc Đĩa không ghi mức cược, như trang thật.** Tệp `T638/TableCellRoomXocDia.ts:46` (`lbMucCuoc` tắt) và
  `:53-55` (ô tiền vào lại là `oldTienCuocToiThieu` khi không có `jpa`). Revert `5a6df8aaa`: tệp trùng từng byte bản trước VX-2
  (`git diff --quiet 5a6df8aaa~1 HEAD -- <tệp>`).
  - Lý do: VX-2 (14/12) bật mức cược cho dòng `Mu >= 1000`. Ảnh của chủ: trang thật (`xocdiachuanhitclubgo88.png`) không ghi mức ở bốn dòng nhà
    cái LONG, HỔ, SƯ, PHỤNG; ô tối thiểu ghi `0`, PHỤNG ghi hũ (`jpa`), số người không có "/Mu". Bản ta (`roomxocdia.png`) ghi "100" đè chữ
    LONG, "1K" đè HỔ.
  - **Người chơi thấy gì khác:** như trước 14/12, như trang thật.
- **Vá VX-3 — màn danh sách phòng Xóc Đĩa hết giật: spine của dòng chạy chế độ cache chung.** Tệp
  `assets/subgames/game_chung/_frompack/IconBanCHoiXocdia.prefab:177-178`, `:714-715`: hai `sp.Skeleton` (`BANCHOIXOCDIAMD5` là `bgSpine`, và
  `iconVip`) có `"_preCacheMode": 1` và thêm `"_cacheMode": 1` (SHARED_CACHE). Prefab trùng từng byte ở hai client, trước và sau vá.
  - Lỗi (làn Xóc Đĩa 2009 đo trên `*-1512`, Chrome headless): màn danh sách phòng Hitclub 37,3 fps, Go88 38,6 fps; sảnh và trong phòng
    118–144 fps. Khoảng 75 % thời gian khung là clipping của spine (`clip`, `fillVertices`, `clipTriangles`): bộ xương
    `game_chung/Spines/BANCHOIXOCDIAMD5` có 58 xương và một mặt nạ clipping `MASK 1`, chạy REALTIME ở mọi dòng.
  - Trường: `sp.Skeleton` đọc `_cacheMode` (`Skeleton.js:290` của engine 2.4.15; 2.1.3 cùng nghĩa). `_preCacheMode` chỉ ghi "chế độ trước"
    và bị ghi đè bằng `_cacheMode` khi nạp (`:1358`). Prefab không có `_cacheMode`, nên mặc định là REALTIME. Đặt riêng `_preCacheMode` = 1
    không bật cache: đo trên `go88-1712`, isAnimationCached vẫn false, 53,1 fps. Dạng vá là dạng mọi skeleton SHARED_CACHE của client gốc
    mang, ví dụ `Login/Login.fire:3629-3630`, `resources/MiniG/MiniPokerGame.prefab`. Không thêm `_defaultCacheMode` (trường chỉ dành cho editor;
    bản gốc không có).
  - Script của dòng (`T638/TableCellRoomXocDia.ts`) chỉ gọi `bgSpine.setAnimation(0, tên, true)` và bật/tắt node `bgSpine`, `iconBanVip`.
    Không có `setMix`, `setAttachment`, màu hay ẩn slot, `findBone` / `findSlot`, `addAnimation`, tức không có API nào mà cache mode không
    chạy. Script còn lại trên prefab là `T000/AnalyticButtonHelper.ts`, không đụng spine.
  - Hệ quả ở nút VIP: `iconVip` không có `defaultAnimation` (mục "biết, không vá" dưới). Ở REALTIME nó vẽ tư thế dựng của cả bộ xương; ở
    cache mode nó không có khung nào nên KHÔNG vẽ gì. Dòng kích VIP vì thế không còn mảnh nền lệch.
  - **Người chơi thấy gì khác:** danh sách phòng Xóc Đĩa mượt (số đo ở mục Preview); dòng nhà cái có `b > banVipMinBet` không còn mảnh nền
    LONG chèn lệch sang trái.

#### Biết, không vá (18/12)

- **Nút VIP của dòng bàn chung Xóc Đĩa không có hoạt cảnh.** `subgames/game_chung/_frompack/IconBanCHoiXocdia.prefab`, `sp.Skeleton` của
  node `iconVip` (dòng 714-716): chỉ có `"_animationName": "ANIMVIP"`, không có `defaultAnimation` (`bgSpine` ở dòng 177 thì có cả hai).
  `sp.Skeleton` nạp `animation = defaultAnimation` ⇒ rỗng (engine 2.4.15 và 2.1.3 như nhau). Prefab khôi phục từ gói của bản gốc (`_frompack`)
  đã như vậy.
  - Kích khi dòng có `Mu >= 1000` (dòng nhà cái) và `b > banVipMinBet` (mặc định 4 000, khoá hồ sơ `banVipMinBet`;
    `T638/TableCellRoomXocDia.ts:94-100`).
  - Trước VX-3 (REALTIME): vẽ tư thế dựng, hiện cả 53 slot, gồm nền `BanLong` lệch sang trái (ảnh `roomxocdia.png` của chủ, dòng 3–6). Sau VX-3:
    không vẽ gì. Trang thật không hiện VIP ở bốn dòng nhà cái (`xocdiachuanhitclubgo88.png`).
  - Lead gốc chọn sửa phía server (18/12): làn Xóc Đĩa 2009, gói 1 (bốn phòng nhà cái), chọn `b <= banVipMinBet` hoặc nâng `banVipMinBet`
    trong hồ sơ. Không đặt `defaultAnimation` ở client (người chơi sẽ thấy huy hiệu mà trang thật không có).
- **Hai bảng xếp hạng ghép `getTopUpDownURL` không chặn rỗng: người chơi không mở tới.** Hai cổng như nhau; lead gốc chốt không vá (18/12).
  - `T610/PopupXepHang.ts:89-92`: hàm mở `showPopupXepHang` (`T641/CommonPrefabsManager.ts:861`) không có nơi gọi nào trong `.ts`, `.js`,
    `.prefab`, `.fire`.
  - `T611/PopupXepHangGame.ts:382` (`requestRankingForWebCC`): chỉ chạy khi `GameConfigManager.isLoginWebcc`, mà cờ này chỉ có một phép gán là
    khai báo `false` (`T606/GameConfigManager.ts:313`). Bảng xếp hạng game thật đi `requestRanking` (`urlRanking`, `duatopTxURL`).
  - Ép mở trên `go88-1712` (`getTopUpDownURL` = `undefined` như hồ sơ server để; T611 bật tạm `isLoginWebcc`): T610 gửi
    `GET /undefined?type=turnover…` và `POST /undefined?type=rich…` (404), hiện 2 lần "Không thể kết nối đến máy chủ, xin hãy thử lại.",
    bảng rỗng, vòng chờ tắt; T611 gửi `GET /undefined?type=turnover…&gid=vgcg_9` (404), hiện 1 lần câu đó, vòng chờ tắt.

#### Kiểm bằng Preview (18/12)

Khoá `editor-build` của văn phòng chung do làn giữ từ 06:25 (BANG_TIN); một editor. Trước khi mở: `buildcheck.py pre`. Kho
`~/.CocosCreator/builtin-extensions/2.4.15` lúc đó có `runtime-bridge` 0.1.22 (bị bản cài 3.6.3 đóng gói lại của dự án khác thả vào mọi thư mục
phiên bản lúc 04:13 18/12; `05_DIEU_CON_MO.md` mục 6): làn dời đúng thư mục đó sang
`H:\clients\_lan-client-x-1712\quarantine-1812\` (163 tệp, có bảng sha256, `sha256sum -c` đạt; lead gốc nhận). Kho 2.4.15 rỗng; hai dòng FAIL
còn lại của `buildcheck pre` là thư mục của các bản editor khác (2.3.3, 2.4.4–2.4.10, 3.x), mà editor 2.4.15 không đọc; nhật ký editor không nạp
gói `runtime-bridge` / `openpaas` nào. 🔴 Build phát hành của gói X phải có `buildcheck pre` đạt hết.

Kịch bản của làn (ngoài repo, `goix-probe.mjs`, `vx3-probe.mjs`, `hide-sim.mjs`, `lb-probe.mjs`, `c5-sweep.mjs`): Playwright, Chrome hệ thống;
câu trả HTTP giả qua `page.route` dưới `<origin>/__probe/`, không server, không tài khoản. Gọi đúng hàm đã vá (lớp lấy qua `__require` ở
bản build, `__quick_compile_project__.require` ở Preview) hoặc dựng prefab thật. Trước: bản build `cea147504` (`H:\clients\_build\go88-1712`,
máy chủ tĩnh của làn). Sau: Preview editor 2.4.15 trên `292fc3f40` (start-scene tạm là `Login`, trả về `current` sau), qua proxy của làn không
CSP. Trước khi đo, Preview xác nhận chạy mã đã vá: `cc.game._stTimeWithRAF === cc.game._stTime`, hai plugin `Ext` được phục vụ mang dấu
`Portal patch (FG-1)` / `(ML-1)`, `creatMail` có `showUserMail`.

| Vá | Trước (`go88-1712`) | Sau (Preview) |
|---|---|---|
| FG-1, Long Bảo | 8 ô cửa: lineHeight 21 / 21 / 35 / 16 / 19 / 17 / 35 / 19, dòng đè nhau | 42 / 42 / 45 / 41,14 / 40,24 / 43,71 / 45 / 40,24: trùng từng ô số "nhánh < 2.4" đo lúc chạy trên bản build; hai dòng tách như trang thật |
| FG-1, 8 game C5 | đối chứng: trên chính bản build, ép mọi ô chữ bitmap đi nhánh < 2.4 lúc chạy (`c5-sweep.mjs`) | 298 ô so được (khớp theo id + chữ): 290 trùng lineHeight đối chứng, 277 khác bản build như đang phát; 8 ô còn lại (`tb0`–`tb7` của `c5_roulette`, chữ rỗng) giữ 15 như bản build: game không đưa chúng qua `updateFontSize`, gán chữ vẫn 15 (đối chứng cho 57 chỉ vì phép quét ép tính lại) |
| ML-1 | vòng chính mỗi khung sau 1/2/3 lần ẩn–hiện: 2/3/4; chữ chạy 281 → 574 / 836 / 1 149 px/s | 1/1/1; chữ chạy 287 → 288 / 285 / 288 px/s |
| X-C2 | trang HTML 2xx: `GetWithToken`, `PostBase`, `PostWithMap` không gọi callback nào trong 3 s; 1 lỗi trang `Unexpected token '<'` | cả ba gọi callback lỗi "Không thể kết nối đến máy chủ, xin hãy thử lại."; 0 lỗi trang. JSON: callback thành công như cũ |
| X-C3 (Go88 không vá) | `api_inbox_count` rỗng: 0 POST; xếp hạng không URL: 0 GET | như trước |
| X-C4 | thư user 2 thư; thư hệ thống 500 / `{}` / trang HTML ⇒ 0 dòng | 2 dòng (2 thư user) ở cả ba ca; hệ thống có dữ liệu ⇒ 3 dòng như cũ |
| gỡ VX-2 | dòng `Mu` 1001–1004: mức "100" / "1K" / "5K" / "10K" hiện (đè chữ LONG, HỔ), ô tối thiểu = `mM` | mức ẩn, ô tối thiểu "0", số người "18" / "10" / "12" / "567"; bàn 9 chỗ như cũ ("100", "1K", "0/9") |
| VX-3 | 10 dòng (4 nhà cái, 2 dòng `b > 4000` kích VIP; 6 bàn 9 chỗ), Chrome headless: 76,4 fps, `isAnimationCached` false; dòng VIP vẽ mảnh nền LONG lệch | 143–144 fps (ba lượt), cả hai skeleton `isAnimationCached` true; ANIMBANLONG / HO / SU / PHUNG chạy; dòng VIP không vẽ gì. Cùng Preview, đặt lại REALTIME lúc chạy: 80,9 và 70,4 fps |

- Màn chỉ có `Login` (không dòng): 144 fps ở cả hai bên; máy 144 Hz, nên 144 là trần. Số của làn Xóc Đĩa (37–39 → 128–134 fps) đo trên màn
  danh sách thật; đợt phát hành đo lại bằng `E2E_PHASES=xocdia-measure` (`e2e/genb-xocdia-measure.mjs`, đòi ≥ 100 fps ở cả hai cổng).
- Chữ chạy đo bằng Chrome có cửa sổ (GPU): Chrome headless vẽ bằng phần mềm, số khung/giây tụt theo số vòng chính (52 → 14 ở đối chứng), nên px/s
  gần như không đổi và che mất lỗi.
- Hai bảng xếp hạng (mục "biết, không vá"): Preview cho đúng như đối chứng (không vá).
- Ảnh: `H:\clients\_anh-preview\goi-x-1812\go88-*.png` (ngoài repo; `-truoc` = `go88-1712`, `-sau-preview` = Preview): Long Bảo, chữ chạy,
  hộp thư bốn ca, dòng danh sách Xóc Đĩa (gỡ VX-2; VX-3 với bốn dòng nhà cái và hai dòng VIP; REALTIME đối chứng trong cùng Preview), hai bảng
  xếp hạng ép mở.
- 0 lỗi trang ở mọi lượt Preview. Lỗi editor đã biết (bốn dòng "Failed to `new X()` under the hood") vẫn có, như ở mục trên.

### Đã phát hành 26/12 trong gói X (lần build cuối, sau `292fc3f40`) — vá 26/12 (phiếu 04, đợt 4)

Chủ duyệt phát hành gói X ngày 26/12. Phiếu 04 của đợt 4 thêm năm vá nhỏ rồi build một lần. Commit trên `portal/go88-m1` (chưa push), sau
`292fc3f40`:

| Commit | Vá |
|---|---|
| `ca50fde59` | V-AV-1 |
| `2d4423dbc` | V-TH-1 |
| `b6cde4fdb` | V-BM-4 (mục "Chờ gói" của Bát Môn ở trên, làm đúng như viết) |
| `f5fb3d2bc` | W-a (mục "Chờ gói" của Cào Rùa ở trên, làm đúng như viết) |
| `7be4e0f3e` | HU-1 (chỉ Go88) |

- Mỗi chỗ đổi có chú thích `Portal patch (<mã vá>)`, trừ HU-1 (một dòng `break;`). Biên dịch TS 0 lỗi (6 tệp). Tệp đổi: LF, không BOM.
- **Vá V-AV-1 — nút DỪNG của Aviator ghi số tiền sẽ nhận khi dừng.** Tệp `T651/AviatorBoxBet.ts:335`, `:345`, `:433-439`;
  `T651/AviatorController.ts:231`, `:608-609`.
  - Lỗi (chủ báo 26/12): máy bay bay, hệ số tăng mà số trên nút DỪNG đứng yên ở mức cược. Client gốc chỉ vẽ lại số đó khi đổi mức cược.
  - Vá: mỗi lần nhãn hệ số đổi (`setStringHeSo`), hai ô cược gọi `showCashOutMoney(hệ số)`. Ô đã đặt và chưa rút ghi
    `floor(cược × floor(hệ số × 100) / 100)`: làm tròn xuống như server trả (`Payout.Won`). Rút xong (`cashOutResponse`), hết ván
    (`endGame`) và mỗi lần đăng ký lại phòng thì số về mức cược.
  - Đăng ký lại: hai lời gọi `udpateBetLabel()` ở nhánh SUBSCRIBLE vốn chỉ chạy ở lần đầu (`isFirstSub`), nay chạy mọi lần; thiếu chỗ này
    thì mất mạng giữa ván, vào lại sẽ còn số của ván trước.
  - **Người chơi thấy gì khác:** số trên nút DỪNG tăng theo hệ số; bấm dừng nhận đúng số đang ghi, hoặc nhỉnh hơn nếu hệ số kịp tăng trước
    khi server nhận lệnh.
- **Vá V-TH-1 — thiếu `app_info` thì mã thương hiệu là nhóm G0, ở mọi nơi đọc.** Tệp `T607/RMCAppInfoConfig.ts:5-11`.
  - Lỗi: `getBrandCodeConfig()` ném `Cannot read properties of null (reading 'brandCode')` khi hồ sơ không có `app_info`; 41 chỗ gọi, gồm
    năm chỗ của Tam Hoa (602 không mở được) và chỗ đặt vị trí popup (`T024/GameUtils.ts`, popup của Bát Môn).
  - Vá: hàm trả `"bc114102"` khi thiếu; `getBrandCodeConfigOrG0` (V-BCB-4) nay là chính hàm đó. Thay cách sửa năm chỗ đọc viết ngày 17/12.
  - Từ 26/12 server cũng gửi `app_info.brandCode` = `bc114102` (`SimmsJsonProfile`, commit `a256793cf`). Hai bên cùng giá trị nên chạy được
    với server có hay không có khoá đó.
- **Vá HU-1 — chủ đề World Cup không còn bật kèm trang trí Halloween.** Tệp `T638/HeaderUi.ts:162`: nhánh `ThemeType.WORLD_CUP` thiếu
  `break;` nên chạy tiếp vào nhánh HALLOWEEN. Hitclub vốn có `break`. **Người chơi thấy gì khác:** hôm nay không (chủ đề đang là Noel).
- Không làm: cảnh báo `Can't find letter definition in texture atlas Font-export.png` (phiếu: tốn thì bỏ qua). Bốn hàm
  `getEnvironmentConfig`, `getAppIDConfig`, `getDownloadURLConfig`, `getHostURLConfig` cùng hình với V-TH-1 nhưng không có nơi gọi.

#### Kiểm bằng Preview (26/12)

Như Hitclub ([`../hitclub/VA-CLIENT.md`](../hitclub/VA-CLIENT.md), cùng mục), cùng kịch bản, editor 2.4.15 trên `7be4e0f3e`; hồ sơ KHÔNG có `app_info`. 0 lỗi trang ở cả bốn lượt.

| Vá | Sau (Preview) |
|---|---|
| V-AV-1 | 15/15 mẫu đúng công thức; rút, hết ván, đăng ký lại đều về "500" |
| V-TH-1 | `bc114102`; cảnh Tam Hoa dựng xong, 9 phỉnh |
| V-BM-4 | WaitingForSpin: cờ tắt, nhãn đứng yên; về Betting thì theo số mới |
| W-a | +248.000, 5.248.000 như server, đã vẽ hiệu ứng hay chưa |
| HU-1 | chủ đề World Cup chỉ bật trang trí World Cup (đối chứng `go88-1712`: bật kèm Halloween) |

- Ảnh: `Client/_anh-preview/goi-x-2612/go88-*.png` (ngoài repo).

#### Kết quả build và kiểm (bản build `7be4e0f3e`, 26/12)

**Trạng thái: đã build và kiểm; ĐÃ PHÁT HÀNH 26/12 18:45 (`go88-2612`, bản phát hành `c28354fd22e1faf9`).** Build bằng dòng lệnh như bản Hitclub cùng ngày, 17:17–18:39, exit 0,
ra `Client/_build/go88-2612/web-mobile` (thư mục mới).
- `buildcheck.py post`: đạt mọi mục về nhật ký editor và bản build (12 308 tệp, 0 dấu `RB_INIT`, 8 `script src`, không profile). Hai dòng FAIL đã biết,
  như Hitclub: thư mục của các bản editor KHÁC có gói `runtime-bridge`; kho của 2.4.15 rỗng trước và sau build.
- Bảng băm. Lệnh: `cd C:/Hitclubgo88/Client/_build/go88-2612/web-mobile && find . -type f -print0 | LC_ALL=C sort -z | xargs -0 sha256sum -b > ../sha256.txt && sha256sum ../sha256.txt`
  ⇒ `8b8d66dfe2b08efffd0f64c8934134271884774982afaef5219a746d3f71aa39`.
- So với `go88-1712`: 12 296 tệp trùng từng byte. Khác: `index.html`, `main`, `settings`, index và config của `main`, `game_chung`, `bacay`, prefab dòng phòng
  Xóc Đĩa, `cc-loader-213-compat`, `fairygui`. Khớp với 12 tệp nguồn đổi từ `cea147504`.

Kiểm trên bản build, không đăng nhập, máy chủ tĩnh của làn, cùng kịch bản với Hitclub:

| Việc | Bản mới |
|---|---|
| Năm vá 26/12 (V-AV-1, V-TH-1, V-BM-4, W-a, HU-1) | như cột Preview ở trên, 0 lỗi trang |
| Dòng phòng Xóc Đĩa | nhãn mức của bốn phòng nhà ẩn; 20/20 spine dùng bộ đệm; 133 khung/s |
| Ẩn rồi hiện trang 10 lần | 1 vòng lặp mỗi khung hình |
| Nút "?" luật chơi, hồ sơ của server mới | 16 khoá, 21 popup: popup nào cũng đủ ảnh; riêng luật MD5 màn dọc 588×1584 cuộn, như thiết kế |
| Sảnh, hồ sơ của server mới | 82/82 ô dựng, 6 tab 0 lỗi; Bát Môn `batmon`, Tam Hoa `TQ`; `lobby_art_check` 0 MISSING, 0 MISFIT, 5 DEFAULT (như bản 17/12) |
| Server đang chạy (`tools/client_live.mjs`, server Go88 chưa có gói X) | vào màn đăng nhập, 163 yêu cầu, 0 lỗi; `/ws/banca` mở; ba socket kia 401 vì chưa đăng nhập |

- Đối chứng trên `go88-1712` có cho HU-1, V-TH-1, W-a. V-AV-1, V-BM-4, dòng phòng Xóc Đĩa và ẩn/hiện trang: đối chứng chạy trên `hitclub-1712`
  ([`../hitclub/VA-CLIENT.md`](../hitclub/VA-CLIENT.md), cùng mục), không chạy lại trên Go88.

Chưa kiểm: mọi thứ sau đăng nhập trên server thật, và một ván Aviator thật.

### Gói Y — bản build `e0ac4b3df` (27/12, phiếu 04 việc 3), sau bản `7be4e0f3e`

**Đã build và kiểm 27/12, phát hành cùng gói Z** (kết quả ở mục "Kết quả build và kiểm gói Y" bên dưới).
Commit trên `portal/go88-m1` (chưa push), sau `7be4e0f3e`; Hitclub có đủ các vá này và thêm một vá riêng (TR-1), mục cùng tên của
[`../hitclub/VA-CLIENT.md`](../hitclub/VA-CLIENT.md).

| Commit | Vá | Người chơi thấy gì khác |
|---|---|---|
| `7499869bd` | Aviator A1 | số dư không còn tụt hai lần tiền cược rồi nhảy về |
| `4726027c6` | Aviator A2 | cược bị từ chối thì ô mở lại ngay; cược hẹn ván sau bị từ chối không tự gửi lại mỗi ván |
| `07f4e37a3` | Aviator A3 | mất mạng quá 60 s lúc máy bay đang bay: popup "Vui lòng thử lại" bật một lần, không bật lại liên tục |
| `b4c7a0c3c` | Aviator A6 | bảng xếp hạng ngày chưa ai thắng vẫn có hàng ngày và lùi được về hôm trước |
| `c0d82e2ab` | Aviator A7 | "Tổng thắng" của ván không nhảy lên rồi lùi lại |
| `d1d8bce5c` | L2 (Lô Đề 302, Nuôi số) | cược lẻ như 2,01 K gửi đúng số tiền, server không còn lý do từ chối |
| `939f230d0` | L4 (Lô Đề Nhanh 2303, Lô Đề 302) | gõ 100 K vào ô tổng: hiện đúng số sẽ trừ (99,9 K), không giữ 100 K |
| `02b3d562f` | L7 (Lô Đề 302, Thống kê) | chọn 50 / 100 kỳ thì xem đúng đài đang chọn |
| `7bc3ec38d` | F-1 | không gì; hết dòng "Can't find letter definition … Font-export.png" trong F12 |
| `db7c63cd7` | U-1 | không gì; hết dòng `GET /undefined` 404 trong F12 lúc vào sảnh |
| `c4ea61544` | L6, K7 (Lô Đề Nhanh 2303, Lô Đề 302, Keno 2415) | vé của kỳ huỷ ghi "Hoàn tiền" và số tiền trả lại, màu trắng, không dấu cộng trừ |
| `2e1466c5f` | Ảnh luật Phỏm trang 2 | hai số: Ù tròn X10, Ù khan X5, khớp trang 1 và server |
| `e3a4f06cf` | L6, thêm (2303) | bấm "Kết quả" của vé hoàn tiền thì hiện "Phiên này đã huỷ, không có kết quả" |
| `e0ac4b3df` | BM-1 (Bát Môn 601) | bảng xếp hạng ngày chưa ai thắng ghi "Không tìm thấy dữ liệu", không còn popup trống; bấm hũ không ai trúng thì báo "Hũ này chưa có người trúng" thay cho câu tiếng Anh |

U-1, L6, K7 và ảnh Phỏm: chủ duyệt 26/12. Câu báo của `e3a4f06cf` và BM-1: lead duyệt 27/12.

Lỗi gốc của tám vá đầu: [`HOP-DONG-AVIATOR.md`](HOP-DONG-AVIATOR.md) §11 và [`HOP-DONG-LO-DE.md`](HOP-DONG-LO-DE.md) §11. Chỗ sửa (dòng sau vá):
- **A1** `T651/AviatorController.ts:267-270`, `:355`: `100002` không còn viết nhãn số dư hay `tempGold`; nhãn chỉ chạy theo `310` / `317` (`:334-337`).
- **A2** `T651/AviatorBoxBet.ts:104`, `:315-326`; `AviatorController.ts:325-328`. Cờ `isBetSent` bật lúc gửi cược (`:296`, `:423`), tắt ở `100002`, lúc
  cất cánh và `resetBoxBet`. Khung lỗi `cmd 1` không ghi ô nào, nên mọi ô còn chờ trả lời đều mở lại. Ô đã cược, ô chỉ mới hẹn (chưa gửi) và ô đang
  Tự động cược không đổi.
- **A3** `AviatorController.ts:108`, `:610`, `:621-622`: cờ `isRetryShown`, tắt khi hệ số chạy lại.
- **A7** `AviatorController.ts:447-450`: chỉ cộng `ps[n].wm` khi khung không có `tWA`.
- **A6** `T611/PopupXepHangGame.ts:830-839`: chỉ khi trả lời có đủ `date`, `next`, `prev` (hôm nay chỉ Aviator). Bản dọc của popup không đổi: Aviator luôn mở bản ngang.
- **L2** `subgames/lode/scripts/T590/LDPopupNuoiSo.ts:892-893`: làm tròn 2 số lẻ rồi viết lại như cũ (`"81"` vẫn là `"81"`).
- **L4** `T591/LodeSTController.ts:1211-1218`, `T590/LodeController.ts:1176-1183`: tính lại tổng từ tiền mỗi con đã làm tròn.
- **L7** `T590/LodeController.ts:1797-1798`: gọi cùng hàm với lúc chọn đài.
- **F-1** 41 prefab và cảnh: bỏ ký tự điều khiển U+0008 và U+001D trong `_string` / `_N$string` của nhãn dùng font ảnh. Font không có chữ đó nên engine bỏ
  qua và ghi một dòng F12 cho mỗi nhãn. Chỉ đổi hai trường đó (kịch bản so từng đối tượng JSON trước và sau). Tên node cũng có ký tự này, KHÔNG đụng.

- **U-1** `T606/GameHTTPManager.ts:14-22`: `isMissingUrl` (`null`, `undefined`, rỗng, hoặc chữ bắt đầu bằng `undefined` / `null`) và `failNextTick`. Chặn ở
  đầu cả mười hàm gửi (`:33`, `:79`, `:130`, `:166`, `:220`, `:288`, `:441`, `:471`, `:501`, `:532`): không gửi, gọi nhánh lỗi của nơi gọi ở nhịp sau, nơi gọi truyền
  `null` cũng không ném. `T753/VoGameHTTPManager.ts:127`, `:207`, `:244` (Volta 313) chặn cùng cách. Các lớp cùng hình dạng không sửa vì không chạy ở hai cổng:
  `GbHTTP` (không nơi nào import), `TaGameHTTPManager` (cảnh không tồn tại), `SbGameHTTPManager` và `DGLGameHTTPManager` (game nhà cung cấp, chưa phục vụ).
- **L6** `T591/TableCellLSCLodeST.ts:36`, `:74-89` (lịch sử 2303); `T591/VeCuocLodeST.ts:116` `showRefunded`, `T591/LodeSTController.ts:1376-1379`, `:1421-1422` (bảng vé
  2303); `T590/TableCellLSCLode.ts:52` (302, `status` 3). Vé hoàn không còn tính là đang chờ (`:1679`) và không cộng vào tiền thắng của kỳ (`:1748`), nên không phát tiếng
  thắng. Nút "Kết quả" của vé hoàn (`VeCuocLodeST.ts:60-62`, `TableCellLSCLodeST.ts:89-91`) không hỏi server mà báo "Phiên này đã huỷ, không có kết quả", bằng đúng
  popup của câu "Kết quả sẽ có sau khi kết thúc phiên": kỳ huỷ không có kết quả, bản cũ mở popup rồi ném lỗi.
- **K7** `subgames/keno/scripts/T126/TableCellKetQuaCuoc.ts:53`: `status` `"4"` = "HOÀN TIỀN" (viết hoa như ba trạng thái kia), hiện `amount`. Server đang gửi `"3"`; đổi
  sang `"4"` SAU khi gói này phát hành, đổi trước thì client cũ giữ chữ của ô vẽ lần trước.
- **BM-1** `resources/8Gates/PopupRank.prefab`: nhãn `lbErr` có sẵn câu tiếng Việt, nhưng khoá `NoDataFound` tra ở bảng chữ chung (không có khoá đó ở cổng nào) rồi ghi đè
  thành rỗng; bỏ khoá, câu viết đúng như bảng chữ của game. `T058/PopupJackpotHistory8Gate.ts:69`: câu báo ghi thẳng, bỏ import thừa.
- **Ảnh Phỏm** `resources/Help/luatCHoiPhom_2.png`: hoán đổi hai con số lấy từ chính ảnh đó; ngoài hai ô số không điểm ảnh nào đổi. Cỡ, `.meta` và uuid giữ nguyên.
  sha256 mới `845454b849716ba8…`, cũ `7b21ede7…`.

L2, L4 và L7 của Lô Đề 302 chưa thử được trên trang chơi: server chưa phục vụ `/lotte/*` ở hai cổng.

#### Kiểm bằng Preview (26/12)

Trước: bản build đang phát hành (`_build/go88-2612`, `_build/hitclub-2612`). Sau: Preview của hai editor đang mở. Kịch bản `dot-y/make-y.mjs` của làn (ngoài
repo): mở đúng cảnh game, gọi đúng hàm đã vá, đẩy khung giả vào, không server. Hai cổng ra cùng số, 0 lỗi trang ở bài Aviator.

| Vá | Trước | Sau |
|---|---|---|
| A1, khung số dư tới trước | 5.000.000 cược 100.000: nhãn 4.800.000 | 4.900.000 |
| A1, khung số dư tới sau | 4.900.000 | 5.000.000 rồi 4.900.000 khi khung tới |
| A2, cược bị từ chối | phỉnh và nút cược khoá | mở lại, nút "Đặt cược" |
| A2, cược hẹn bị từ chối, sang ván sau | gửi lại (2 lần trong 2 ván) | 1 lần; ô về "Đặt cược" |
| A2, đã cược rồi mới có khung lỗi; ô Tự động cược | — | không đổi |
| A3, một giây sau phút đầu mất mạng | 17–18 lời gọi popup | 1; mất mạng lần nữa thì thêm 1 |
| A7, ba khung chốt (tổng đúng 3.000, 8.000, 9.000) | 6.000, 13.000, 14.000 | 3.000, 8.000, 9.000 |
| A6, hôm nay chưa ai thắng | không hàng ngày, nút lùi khoá | hàng ngày hiện, lùi hỏi đúng 25/12; ngày cuối dải thì khoá nút lùi |
| L4, gõ tổng 100 K, `pay_number` 27 | 3,7 K và 100 K | 3,7 K và 99,9 K (108 K thì vẫn 108 K) |
| L2, 2,01 K × 27 | `"54.269999999999996"` | `"54.27"` |
| L7, đang xem đài 14, chọn 100 kỳ | hỏi đài 1 | hỏi đài 14 |
| U-1, 14 hàm × 7 kiểu địa chỉ thiếu | mỗi hàm gửi 7 yêu cầu | 0 yêu cầu, nhánh lỗi chạy đủ 7 lần; 4 địa chỉ thật vẫn gửi |
| U-1, vào sảnh lần đầu với cấu hình thật | `GET /undefined` | mọi lời gọi có địa chỉ, 0 dòng 404 |
| L6, vé 2303 hoàn trong lịch sử | giữ chữ và màu của ô vẽ trước ("Thắng +99,000", "Thua -54,000") | "Hoàn tiền 54,000" trắng, ở mọi thứ tự vẽ lại ô |
| L6, bảng vé 2303 | "Thắng: -999,999M" đỏ, hoặc "Đang chờ.." mãi | "Hoàn tiền: 54K" trắng, không tính là đang chờ |
| L6, bấm "Kết quả" của vé 2303 hoàn | hỏi server, bảng vé ném lỗi `reading 'code'` | không hỏi, hiện câu báo; vé đang chờ và vé thắng như cũ |
| L6, vé 302 `status` 3 | giữ chữ của ô vẽ trước | "Hoàn tiền" và tiền cược, trắng |
| BM-1, xếp hạng ngày rỗng, hoặc server lỗi | popup trống | "Không tìm thấy dữ liệu"; ngày có người thắng thì không hiện |
| BM-1, bấm hũ không ai trúng | "Jackpot has no winners!" | "Hũ này chưa có người trúng" |
| K7, lệnh Keno `"4"` | giữ chữ của ô vẽ trước, số 0 | "HOÀN TIỀN" và tiền cược, trắng |
| F-1, chữ của 34 prefab đã sửa vẽ bằng font của chúng | — | 0 dòng cho ký tự điều khiển. Kịch bản có tự kiểm: vẽ một nhãn chứa U+0008 thì đếm được 1 dòng |

- Ảnh: `Client/_anh-preview/goi-y-2612/` (ngoài repo). Tiêu đề popup trong ảnh A6 là "Tài Xỉu" vì kịch bản không gọi `init`.
- L6 và K7 kiểm bằng dòng giả đẩy vào màn thật. Chưa có vé hoàn thật nào: chỉ có khi một kỳ bị huỷ.
- Chưa kiểm: một ván Aviator thật và mọi thứ sau đăng nhập trên server thật.

#### Kết quả build và kiểm gói Y (bản build `e0ac4b3df`, 27/12)

**Trạng thái: đã build và kiểm, không phát hành riêng: lên cùng gói Z 27/12 (mục dưới).** Build bằng dòng lệnh như bản Hitclub cùng ngày, 02:48–05:04, exit 0, ra `Client/_build/go88-2712/web-mobile`
(thư mục mới).
- `buildcheck.py post`: đạt mọi mục về bản build (12 308 tệp, 8 `script src`, không profile). Hai dòng FAIL đã biết, như Hitclub. Tệp nhật ký của editor bị mất (xem cạm bẫy), nên
  phần nhật ký kiểm trên đầu ra dòng lệnh đã lưu: 0 dòng lỗi, 58 gói, một lần "Generating html". Dòng FAIL thứ ba là ba dòng `Load profile failed: local://settings.json` chỉ có ở
  đầu ra dòng lệnh; lần build Hitclub cũng in đúng ba dòng đó và đã đạt bằng nhật ký thật.
- Bảng băm. Lệnh: `cd C:/Hitclubgo88/Client/_build/go88-2712/web-mobile && find . -type f -print0 | LC_ALL=C sort -z | xargs -0 sha256sum -b > ../sha256.txt && sha256sum ../sha256.txt`
  ⇒ `36dc8171192731f35c8a65d9a2c6daa6d5fc646ced960e0315ce35a8e3289d0b`.
- So với bản đang chạy (`go88-2612`): 12 236 tệp trùng từng byte, 72 tệp mới hoặc đổi, 71 tên cũ bỏ đi. 71 tệp truy về đúng 56 tệp nguồn đã vá, và tệp nguồn nào cũng có mặt trong
  bản build. Mã chỉ đổi ở `main`, `keno`, `lode`; `index.js` của 11 bundle còn lại chỉ đổi tên.
- **Tệp thứ 72 là engine, không vá nào đụng**: `cocos2d-js-min.0cbd6.js` thay cho `.46407.js`. Khác ở một mô-đun 4,4 KB (`deserialize-compiled`), phần còn lại của 1,94 MB trùng từng
  byte. Bộ nén giữ hai hằng số (`1`, `0`) thành biến, bản cũ ghi thẳng số. Mã nguồn engine của hai cổng trùng nhau cả 643 tệp và không đổi từ 12/12. Thay hằng số về số rồi đổi tên biến
  cùng một kiểu thì hai bản là một chương trình (`dot-y/engine-module-equal.mjs` của làn, ngoài repo; ba thay đổi giả đều bị bắt). Chưa rõ vì sao bộ nén ra khác ở lần này. Mọi bài
  kiểm dưới đây chạy trên chính tệp đó. Lead chốt 27/12: dùng bản này, không build lại; người chơi tải lại tệp engine một lần.
  **Ghi chú cho lần sau: engine đổi tên ở bản này vì bộ nén, không phải vì vá. Đừng đi tìm một vá engine: không có.**

Kiểm trên bản build, không đăng nhập, máy chủ tĩnh của làn, cùng kịch bản với Hitclub:

| Việc | Bản mới |
|---|---|
| Vào sảnh lần đầu với cấu hình thật (ba lượt) | 0 `GET /undefined`; lời gọi nào cũng có địa chỉ |
| Các vá A1–A7, L2, L4, L6, L7, K7, U-1, BM-1, ảnh Phỏm | mọi số trùng Hitclub và cột "Sau" của bảng Preview |
| F-1, chữ của 34 prefab | 0 nhãn còn ký tự lạ (bản đang chạy: 50), 0 dòng F12 (bản đang chạy: 52) |
| Các bài của gói X | như bản 26/12: 20/20 spine dùng bộ đệm, 21 popup luật, 82/82 ô sảnh, một vòng lặp sau 10 lần ẩn/hiện; `lobby_art_check` 0 MISSING, 0 MISFIT, 5 DEFAULT |

Chưa kiểm: mọi thứ sau đăng nhập trên server thật, một vé hoàn thật, và bản build này với server đang chạy (`tools/client_live.mjs`).

Cạm bẫy: **đừng mở editor thứ hai khi đang build.** Editor khởi động là xoá `CocosCreator.log` của editor đang chạy; build đóng lại là nhật ký mất. Luôn lưu đầu ra dòng lệnh của lần build:
nó in đủ mọi mức, dòng lỗi có dạng `[pid] Error: …`.

#### Còn chờ, chưa vá

| Việc | Người chơi sẽ thấy gì khác | Chờ ai |
|---|---|---|
| ~~Hũ sảnh Tài Xỉu: `assets/_frompack/configJackpotsNode.json` ẩn hũ dưới 1.000.000.000, hũ mồi 50.000.000~~ | không đổi | chủ chốt 26/12: giữ như gốc |
| ~~Kim Cương nổ hũ chỉ hiện "+mX"~~ | không đổi | chủ chốt 26/12: giữ như gốc |
| Nút tự xoá lịch sử cược / giao dịch: server chưa có chức năng (mục dưới) | nút giữ nguyên, bấm là chạy thật | chốt 27/12: không ẩn; server làm ở chat 06 (`deleteLSCConfig.url`) |
| ~~L5: chat của Lô Đề Nhanh~~ | thấy chat của người khác và lịch sử chat | không cần vá: server 2303 tự nghe thay (27/12, `HOP-DONG-LO-DE.md` mục 9) |

#### Nút tự xoá lịch sử: người chơi đang thấy gì (26/12)

Server không có chức năng này và không gửi `deleteLSCConfig`. Ảnh `tuxoa-*.png` trong `Client/_anh-preview/goi-y-2612/`, hai cổng như nhau. Chưa ẩn gì.

| Chỗ | Nút người chơi thấy | Bấm thì |
|---|---|---|
| Hồ sơ, tab "CÀI ĐẶT" | "XÓA LỊCH SỬ GIAO DỊCH" và "XÓA LỊCH SỬ CƯỢC": mỗi khối một ô chọn giờ và nút "XÓA TOÀN BỘ"; dưới là HỦY, LƯU | LƯU, hoặc XÓA TOÀN BỘ rồi XOÁ: báo lỗi kết nối [đọc mã] |
| Popup lịch sử cược của từng game và của mọi game | ô đen trống ở góc trái (đúng ra ghi số giờ) | mở popup "CÀI ĐẶT" ở dòng dưới |
| Popup "CÀI ĐẶT" trong game | ô chọn giờ, "XÓA TOÀN BỘ", "LƯU" | LƯU báo "Không thể kết nối đến máy chủ, xin hãy thử lại." (đã bấm); XÓA TOÀN BỘ cũng vậy [đọc mã] |
| Popup lịch sử cược của mọi game | thùng rác cạnh ô đen | hỏi "Bạn có chắc chắn muốn xóa lịch sử cược không?", XOÁ thì báo lỗi kết nối [đọc mã] |

### Gói Z — bản build `dfe04d110` (27/12, phiếu 04), sau bản `e0ac4b3df`

Number Game 609, bảng cầu Hắc Hồng, chat Keno 2415 và Long Tu 612, đăng nhập hỏi mã, nút Back, màn đen khi đổi màn, nút mở Telegram.
**Đã vá ở nguồn và thử bằng Preview 27/12; đã phát hành cả hai cổng 27/12** (kết quả ở mục "Kết quả build gói Z" bên dưới). Bản build gói Z có cả gói Y; chủ duyệt 27/12 phát hành
bản gộp, gói Y không phát hành riêng. Commit trên `portal/go88-m1` (chưa push), sau `e0ac4b3df`. Hitclub có đủ các vá này và thêm N11 (mục cùng tên của [`../hitclub/VA-CLIENT.md`](../hitclub/VA-CLIENT.md)); trước đó
Hitclub chỉ chơi được 2 trong 6 bàn của 609.

| Commit | Vá | Người chơi thấy gì khác |
|---|---|---|
| `6d727f48f` | N7: dòng chat 609 tới lúc đang xem | dòng của mình và của người khác hiện ngay, đủ các dòng cũ phía trên |
| `d09ca2b6c` | N2: nút "PlayWeb" của 609 (**vá bảo mật**, token trên URL) | mất nút "PlayWeb" (trỏ về web của chủ cũ) |
| `f9a214286` | N4: bàn Mini, cược "Banh thứ 2" gửi nhầm cửa "Banh thứ 3" | không: hai tỉ lệ bằng nhau, và server đang tự đọc nhãn để sửa |
| `8f80c59cf` | N6: cược bị từ chối | thấy lý do của server, không còn một câu chung cho mọi lỗi |
| `3f48b6b9f` | N9: bàn Supper, popup cược Next Combo | "Tài 37.5/Chẵn" thay cho "Tài 1.91/Chẵn" (1.91 là tỉ lệ, 37.5 là ngưỡng) |
| `92dfb2f24` | N10: mở được hộp chat 609 | 🔴 **thêm hai nhãn tab "CHAT" và "CƯỢC MỚI" trên bảng vé: bản gốc giấu** (chủ duyệt 27/12) |
| `bcac853ca` | BCB5: nút Back của mọi màn dùng thanh đầu chung | không gì; hết một lỗi trong F12 khi rời màn trong giây đầu |
| `ba9236f02` | K10: hộp chat Keno 2415 | đủ các dòng chat; trước đây mở màn ra chỉ thấy dòng cuối |
| `4058065d7` | K11: mở được hộp chat Keno 2415 | 🔴 **thêm nhãn tab "CHAT" cạnh "CƯỢC MỚI": bản gốc giấu** (chủ duyệt 27/12) |
| `ca3035044` | LY1: thẻ khách hàng thân thiết trong hộp tài khoản | không gì; hết một lỗi trong F12 khi đóng hộp tài khoản trước lúc server trả lời |
| `a35fa1223` | DN1: đăng nhập của tài khoản bật Authenticator | mỗi câu báo hiện một lần, không còn câu "Mã xác thực không được để trống!" lúc bấm OK ở ô 6 số |
| `7a5e9cf71` | LT1: hộp chat Long Tu 612 | hộp tự cuộn xuống dòng vừa tới, của mình cũng vậy; trước đây phải tự kéo |
| `c81ef394c` | HH1: bàn Hắc Hồng 610 lúc còn ít ván (gồm cả HH2) | bảng cầu hiện từ ván đầu; chip được trả và số dư trên bàn cộng đúng; trang hai của ô "Lịch sử phiên" không còn đầy chấm đỏ giả |
| `ea8627888` | RB1: bảng cầu Tài Xỉu, MD5, xí ngầu live, Xóc Đĩa live | bảng cầu hiện khi lịch sử dưới khoảng 50 ván; trước đây trống |
| `0c346d0df` | V-TH-2: lịch sử Tam Hoa 602 | vào bàn lúc chưa có ván nào thì bảng cầu dài dần; trước đây trống cả buổi |
| `da9a7cfc5` | P1: popup "Kích hoạt SĐT" | câu báo theo server: mã nằm trong Hộp thư, không phải SMS |
| `a1ac94f93` | BL1: đổi màn (đăng nhập → sảnh, sảnh ↔ game) | màn cũ đứng yên tới khi màn mới lên; trước đây đen vài giây |
| `dfe04d110` | P2: popup "Kích hoạt SĐT", nút mở Telegram | 🔴 khi server gửi `url`: thêm nút "MỞ TELEGRAM" cạnh "XÁC NHẬN". Server chưa gửi thì như P1 |

Lỗi gốc của N2–N10: [`HOP-DONG-NUMBER-GAME.md`](HOP-DONG-NUMBER-GAME.md) §8. Gốc `assets/scripts/`, popup và cảnh ở `assets/subgames/numbergame/`. Dòng sau vá:
- **N7** `T644/NumberGameController.ts:651-661`: `1311` vẽ như Keno vẽ `1211` (vá K5): cùng `tst` thì một lần, tên mình vàng, tên khác cam.
  `T644/ChatNumberGameController.ts:84-88`, lỗi thứ hai chưa có trong hợp đồng: nạp lịch sử thì cắt hộp còn 8 hàng, và 22 dòng kế tiếp ghi đè lên cùng một hàng. Nay
  giữ cả 30 hàng, giấu hết rồi mới vẽ lịch sử, như Lô Đề Siêu Tốc.
- **N2** `T644/NumberGameController.ts:756-760`: thân `onPlayWebView` rỗng, giữ tên hàm vì cảnh gọi theo chuỗi; node `PlayWeb` `_active: false`. Cùng cách với K2 của Keno.
- **N4** `scripts/T644/PopupDanhMiniNumberGame.ts:408-411`: `next_h` và tỉ lệ của `next_h`, như bàn đủ.
- **N6** `T644/NumberGameController.ts:347-348`: hiện `message`; rỗng thì giữ câu cũ.
- **N9** `scripts/T644/PopupDanhSupperNumberGame.ts:653-673`: bốn nhãn dùng `odds.ouvalue`.
- **N10** `NumberGame/NumberGame.fire`, node `CuocTab/TongOn` và `CuocTab/ChatOff`: bật, và dời về (-14,8; 359) và (-164,6; 381,7). Chỉ bật thôi thì chữ "CHAT" nằm sau ô chọn bàn;
  chỗ mới trùng chỗ hai nhãn đó trên bảng chat, nên đổi tab không nhảy. Bỏ N10 thì N7 không ai thấy.
- **BCB5** `T638/HeaderUi.ts:383-384`: nút khoá một giây rồi bật lại; rời màn trong giây đó thì nút đã huỷ và engine ném `reading 'color'` ở `_updateColorTransition`. Thêm `cc.isValid`.
- **K10** `T126/ChatKenoController.ts:87-91`: cùng lỗi và cùng cách vá với nửa sau của N7. Keno cắt còn 14 hàng, nên cả các dòng của lịch sử cũng ghi đè nhau.
- **K11** `assets/subgames/keno/Keno/Keno.fire`, node `TongTab/ChatOff`: bật, đứng đúng chỗ của nó sẵn. Node `TongTab/TongOn` đang nằm đè lên đó nên dời từ x -113 về 36,6, trùng chỗ của nó
  trên bảng chat.
- **LY1** `T626/LayerLoyalty.ts:102-106`: hộp tài khoản hỏi `/loyalty/ext/v1/profile` mỗi lần mở; đóng hộp trước khi có trả lời thì engine đã đặt mọi ô của thẻ về null, và
  `clearMilestoneItems` đọc `length` của null. Nay trả lời tới muộn thì bỏ. Hộp còn mở thì không có lỗi này, ở mọi độ trễ đã thử.
- **DN1** `T619/PopupDangNhap.ts:453-455`, `:565-566` ([`HOP-DONG-DANG-NHAP.md`](HOP-DONG-DANG-NHAP.md), mã 271). Lần gửi lại có mã 6 số thì không báo thiếu captcha; câu của 271 đã hiện ở `:518` nên
  không hiện lần hai. Thứ client gửi lên không đổi.
  - Không làm theo cách miễn 271 ở `:518` như 272–274: khi đó client giữ ảnh captcha đã dùng, người chơi đóng ô 6 số rồi đăng nhập lại thì bị báo "Mã xác thực không đúng" dù không gõ sai (đã đo).
- **LT1** `assets/subgames/longtu/scripts/`: `T596/TempChatController.ts:207-209`, `T593/FPCChatController.ts:63-65`, `T595/LongTuController.ts:380-382`. `loadChat` đọc `rawData`, tham số thứ bảy
  mất lúc dịch ngược và không nơi nào khai báo: mỗi khung `15008` ném `ReferenceError`, nên hộp không cuộn và hàng không được cất. Không chỗ gọi nào truyền sẵn, nên nay `processChat` đưa dòng gốc
  của server vào. Dòng của nhà cái (`c` khác 0) không cất, như lịch sử vốn bỏ dòng không tên.
- **HH1** `assets/subgames/hachong/scripts/T122/`: `HHDragonTail.ts:46-47`, `:284-290`; `HHStatistic.ts:65-67`, `:84-87`, `:91-104`.
  - Lỗi: lịch sử có 0 hoặc 1 ván thì `showPopUp` đọc quá cuối mảng và ném `reading 'd'`. Lá thứ ba lật xong thì `T120/HHCardResult.ts:42-65` báo bảng cầu trước, báo trả chip sau, nên lỗi này chặn
    luôn chip bay về và lệnh vẽ lại số dư. **Đó là toàn bộ HH2**: server gửi đủ khung, `317` tới trước hay sau `5006` đều được.
  - Vá: không có ván thì không vẽ; lịch sử không lấp đầy bảng thì vẽ hết (bản gốc bỏ ván cũ nhất); lần vẽ sau lại bắt đầu từ cột trái; lịch sử dài dần tới 96 ván rồi mới bỏ ván cũ, như V-BCB-2.
  - Trang hai của ô đó (96 chỗ) bật cả 96 chỗ dù lịch sử ngắn, chỗ trống hiện biểu tượng ĐỎ của ô mẫu. Nay chỉ bật chỗ có ván, ván mới nhất nằm cạnh chữ "Mới". Đủ 96 ván thì như cũ.
- **RB1** `T094/TaiXiuDragonTail.ts:296-298` (hai bảng của Xóc Đĩa live kế thừa), `T743/TXSTLiveDragonTail.ts:264-266`: cùng chỗ đọc với HH1. Nay chưa tới ván đầu thì bảng lùi tiếp thay vì ném lỗi.
- **V-TH-2** `T053/DWController.ts:481-484`: mỗi ván mới đẩy ván cũ nhất ra dù lịch sử ngắn. Nay chỉ bỏ khi quá 100 ván, số ván server gửi.
- **P1** `T613/PopupActivePhone.ts:224-226` ([`HOP-DONG-DANG-NHAP.md`](HOP-DONG-DANG-NHAP.md) §2.12): có `msg` thì hiện `msg`, không có thì giữ câu gốc.
- **BL1** `T592/LoadingScene.ts:680-702`, `:1073-1090`; `T070/BaseScene.ts:566-571`, `:613-622`; `T589/MiniGameNode.ts:1292`.
  - Lỗi: client làm mờ màn cũ về đen rồi mới dựng màn mới, và engine dựng màn mới trong một tác vụ liền (sảnh khoảng 4 giây trên Chrome thật). Suốt lúc đó màn hình đen.
  - Vá: bỏ đoạn làm mờ; màn cũ và vòng tải đứng yên tới khi màn mới bắt đầu. **Thời gian dựng không đổi**: khoảng đen thành khoảng đứng hình.
  - `MiniGameNode` vẫn bật đúng lúc cũ, vì `start()` của nó phải chạy trước `onLoad` của sảnh (nó và sảnh cùng ghi `WSMiniGamesHandle.onclose`, ai sau thì thắng). Nó trong suốt tới khi màn
    đăng nhập huỷ.
  - Cùng khuôn, không vá vì không màn nào dùng: `LoadingSceneWebcc.ts`, `T244/LoadingScreenKol.js`.
- **P2** `T613/PopupActivePhone.ts:227`, `:239-265`: `postSendOtp` trả thêm `url` thì hiện nút, bấm mới mở (`callOpenUrl`, tab mới, `noopener`). Chỉ nhận địa chỉ bắt đầu bằng `https://t.me/`. Nút là
  bản sao của "XÁC NHẬN" tạo lúc chạy, không sửa prefab. Địa chỉ mang mã dùng một lần: client không ghi ra F12, và popup đóng là mất.

#### Kiểm bằng Preview (27/12)

Trước: bản build gói Y chưa có các vá này (`_build/go88-2712`, `_build/hitclub-2712`, chỉ phục vụ để đọc). Sau: Preview của hai editor đang mở. Kịch bản `dot-z/make-z.mjs` của làn
(ngoài repo): mở đúng cảnh 609, trả lời thay server ở mỗi lời gọi, đẩy khung socket giả vào. Hai cổng ra cùng số, trừ N11. 0 lỗi trang sau vá.

| Vá | Trước | Sau |
|---|---|---|
| N7, một dòng tới lúc đang xem; cùng `tst` tới hai lần | 0 dòng | 1 dòng, tên mình vàng |
| N7, lịch sử rồi thêm 17 dòng | 1 hàng, ghi đè | 14 hàng sau lần đầu, giữ đủ 17 dòng mới |
| N7, lịch sử tới lần hai (ba dòng) | "dong cu", "hai" | "mot", "hai", "ba" |
| N2, bấm nút | mở địa chỉ có `&token=` | nút không hiện; gọi thẳng hàm cũng không mở gì |
| N4, "Banh thứ 2" ở hai bàn Mini | `next_l` | `next_h`; "Banh thứ 3" vẫn `next_l` |
| N6, server từ chối kèm lý do; không lý do; nhận | câu chung; câu chung; "Đặt cược thành công!" | đúng lý do; câu chung; "Đặt cược thành công!" |
| N9, bốn cửa Next Combo | `Tài 1.91/…`, `Xỉu 1.96/…` | `Tài 37.5/…`, `Xỉu 37.5/…` |
| N10, bấm chuột thật vào chỗ hai nhãn | không đổi gì | Vé cược → Chat → Vé cược; bấm tab đang mở thì không đổi gì |
| BCB5, rời màn trong giây đầu | ném `reading 'color'` | 0 lỗi; ở lại thì nút vẫn bật lại sau 1 giây |
| K10, lịch sử 2 dòng; rồi thêm 17 dòng; lịch sử 20 dòng | 1 dòng; 3 dòng; 1 dòng mới | 2 dòng; 19 dòng; 14 dòng cuối |
| K11, bấm chuột thật vào nhãn | nhãn "CHAT" không có | Vé → Chat → Vé; bấm tab đang mở thì không đổi gì; gửi chat ra đúng khung `1211` |
| LY1, đóng hộp tài khoản rồi trả lời mới tới | ném `reading 'length'` | 0 lỗi; thẻ có mốc thưởng vẫn vẽ đủ khi mở lại |
| DN1, đăng nhập nợ mã | câu của server hiện hai lần | một lần |
| DN1, bấm OK với mã sai; mã đúng | thêm "Mã xác thực không được để trống!" ở cả hai | chỉ "Mã OTP không đúng."; vào thẳng |
| DN1, đóng ô 6 số rồi đăng nhập lại; sai mật khẩu; mã 209, 264, 270, 272, 273, 274, 552 | — | như trước |
| LT1, hộp đủ 30 dòng đang kéo lên đầu, thêm hai dòng | dòng mới nằm khuất dưới 360 px; mỗi dòng ném `rawData is not defined` | hộp ở đúng dòng cuối; 0 lỗi |
| LT1, thêm 23 dòng rồi ẩn chat của một người | chỉ còn 30 dòng lịch sử, mất cả dòng mới của người khác | bỏ đúng 20 dòng của người đó, dòng của người khác còn |
| HH1, vào bàn có 0 hoặc 1 ván, đặt 3 × 500, thắng 1.840 | ném `reading 'd'`; bảng cầu trống; chip không trả; nhãn đứng ở 4,998,500 | 0 lỗi; 1 rồi 2 dấu; nhãn lên 5,000,340 |
| HH1, vào bàn có 2, 30, 96 ván; `317` tới sau khi chip bay xong; ván thua | nhãn vốn đã đúng; 2 ván chỉ thấy 1 dấu | nhãn vẫn đúng; đủ 2 dấu |
| HH1, trang hai với 2 ván | 96 biểu tượng, 94 cái giả | 2 biểu tượng, ở đầu "Mới" |
| HH1 và RB1, bảy bảng cầu riêng lẻ, mỗi độ dài 0–130 ván 12 lịch sử ngẫu nhiên | Hắc Hồng ném ở 36 lịch sử; bốn bảng Tài Xỉu, xí ngầu, Xóc Đĩa live ném ở 668 trên 1.572, tới 49 ván (cầu bệt: 104) | 0 lỗi |
| cùng phép đo, những lịch sử vốn vẽ được | — | bốn bảng RB1 không đổi một ô; Hắc Hồng chỉ thêm các ván cũ từng bị bỏ, dài hơn 69 ván thì không đổi; Xóc Đĩa 2009 và Võ (không vá) không đổi |
| V-TH-2, vào lúc chưa có ván nào, một ván xong | lịch sử 0 ván, 0 dấu | 1 ván, 1 dấu |
| P1, `msg` có; rỗng; thiếu; bị từ chối | — | câu của server; câu gốc; câu gốc; lý do từ chối, ở lại ô nhập số |
| BL1, đăng nhập → sảnh, thời gian đen liền nhau (đọc lại từng khung hình, chỉ đo Hitclub trước vá) | Chrome thật 4,4 giây; Preview 8,9–15,1 giây | màn cũ sáng tới lúc đổi; một, hai khung đầu của màn mới đen, 0,06–0,6 giây (một lượt Go88 1,1 giây) |
| BL1, sảnh → game; game → sảnh | 0,8–2,0 giây; 0,06–0,9 giây | như trên |
| BL1, tải game bị từ chối | — | sảnh còn nguyên, "Tải game thất bại!", vòng tải tắt |
| P2, có `url`; hỏi lại lần hai; bấm chuột thật | — | nút hiện, theo câu trả lời mới, bấm mới mở đúng địa chỉ; "XÁC NHẬN" vẫn gửi `verify-otp` |
| P2, thiếu; rỗng; không phải chữ; `https://t.me.example.com` | — | không có nút, "XÁC NHẬN" ở giữa như gốc |

**Cùng khuôn với HH1 và HH2, đã xem** (đặt cược, thắng và thua, lịch sử 0, 1 và 30 ván, hai cổng). Bát Môn 601, Tam Hoa 602, Long Tu 612, Cò Quay Nga 611: nhãn trừ lúc đặt và cộng khi màn kết quả xong
(khoảng 15, 19, 6 và 27 giây sau khung kết quả), 0 lỗi. Bảng cầu của bốn bàn đó không có chỗ đọc quá cuối mảng. Bầu Cua Bonus 3012: chỉ đọc mã, đã vá từ V-BCB-2.

- Kiểm cú pháp TypeScript mọi tệp đã sửa: 0 lỗi. Editor biên dịch đủ (đếm ghi chú "Portal patch" trong bản biên dịch).
- Ảnh của HH1 và P1 cũng ở thư mục dưới: `hh1-hac-hong-truoc-va.png`, `hh1-hac-hong-sau-va.png`, `hh1-trang-hai-truoc-sau.png`, `p1-popup-sdt-sau-va.png`, `p2-mo-telegram.png`.
- Ảnh: `Client/_anh-preview/goi-z-2712/` (ngoài repo). `n10-bon-anh.png` và `k11-bon-anh-keno.png` để chủ xem: hiện nay, chỉ bật nhãn, sau vá, bảng chat.
- **Chưa kiểm**: pha e2e `numbergame-flow`, và `e2e/genb-baucuabonus-flow.mjs` sau khi bỏ `_updateColorTransition` khỏi `KNOWN`. Cả hai chạy trên bản build, nên chờ gói Z. Pha `totp-flow` cũng vậy (bỏ được ô
  miễn LY1), `e2e/genb-longtu-flow.mjs` (bỏ `rawData is not defined` khỏi `KNOWN`), `e2e/genb-hachong-flow.mjs` (bỏ `showPopUp` và
  `_updateColorTransition`) và `e2e/genb-phone-flow.mjs`. Mọi thứ sau đăng nhập trên server thật cũng chưa. Máy chủ giả của bài DN1 làm theo luật server trong hợp đồng, không phải server thật.

#### Không vá trong gói Z

- **Đào Vàng 607, `T046/DaoVangRewardPanel.ts` `moveToScrollAnim`**: không tái hiện được. Rời màn lúc bảng thưởng đang chạy thì engine tự huỷ hẹn giờ, 0 lỗi; ép gọi hàm sau khi
  huỷ thì ra lỗi khác (`setAnimation`), không phải `_updateColorTransition`. Lỗi mà `e2e/genb-daovang-flow.mjs` bỏ qua nhiều khả năng là BCB5, từ nút Back của sảnh lúc vào game [SUY]. Bỏ
  `_updateColorTransition` khỏi `KNOWN` của tệp đó rồi chạy lại trên bản build gói Z; còn đỏ thì cần nguyên ngăn xếp.
- **Câu hướng dẫn captcha ở popup đăng nhập ("Hãy nhập các ký tự màu xanh"): đã hiện sẵn, không cần vá.** Client mở `PopupDangNhapPublic.prefab` (`T641/CommonPrefabsManager.ts`,
  `showPopupDangNhap`), prefab này đã nối `lbMessage`; `PopupDangNhap.prefab` thì chưa nối nhưng không nơi nào mở. Đo trên bản build chưa vá, hai cổng: câu của `c.message` hiện ngay trên hàng captcha,
  không đè ô mật khẩu, ảnh hay nút, và ẩn theo captcha. Ảnh `captcha-dang-nhap-chua-va.png`.
- **Long Tu 612, lịch sử chat dưới 30 dòng**: các dòng mới đầu tiên thay chỗ dòng cũ thay vì thêm vào (3 dòng cũ thêm 2 vẫn là 3). Lỗi sẵn có, để nguyên: bàn có khách ảo chat nên lịch sử sớm đủ 30 dòng [SUY].
  Hộp dưới 14 dòng thì các dòng dồn xuống đáy hộp sau vá LT1 (lệnh cuộn gốc nay mới chạy tới); dòng nào cũng nằm trong khung.
- **Mã 6 số sai thì một ô 6 số nữa mở chồng lên ô cũ** (`T619/PopupDangNhap.ts`, `processLoginWithEAuthenticator`): lỗi sẵn có, để nguyên; bỏ cuộc thì phải đóng hai lần;
  đăng nhập được thì cả hai mất theo màn [SUY].
- **Nút "Tin tức" (TT1): để ẩn như client gốc, cả hai cổng** (lead chốt 27/12). Prefab giấu nút: `iconTinTuc` ở menu đầu sảnh (`_frompack/NewLobby.prefab`), `btnTinTuc` ở ba danh sách phòng
  (`RoomScenebinhThuong.prefab`, `RoomScenebinhThuongXocDia.prefab`, `RoomSceneChongQuay.prefab` trong `subgames/game_chung/_frompack/`); không script nào bật. Muốn hiện thì phải xếp lại menu, vì
  chỗ của nút đã có nút khác: Hitclub `iconTinTuc` y −42,9 và `IconCongDong` y −48,9; Go88 `iconTinTuc` y −34,9 và `IconHoTro` y −36. Kèm một vá mã: `HeaderUi.onClickTinTuc` đang chỉ hiện
  "Tính năng sắp ra mắt !". Tin tức tới được qua Nhiệm vụ → "Sự kiện" và banner loại "events" ([`../THIET-KE-SANH-DOI-B.md`](../THIET-KE-SANH-DOI-B.md) §3.4).
- **Dựng sảnh mất khoảng 4 giây**: vá SP1, để gói sau (mục cuối tệp này).
- N3 (câu chạy ≤ 1 dòng), N5, N8: giữ như gốc, theo hợp đồng.

#### Kết quả build gói Z (bản build `dfe04d110`, 27/12)

**Trạng thái: ĐÃ PHÁT HÀNH 27/12 20:06 (`go88-2712z`, bản phát hành `a3e02afe8f3d5369`, thay `c28354fd22e1faf9`).** Lead chạy mười pha e2e trên bản này, đều đạt (Lô Đề còn một phép so của bài kiểm, lỗi phía bài). Build bằng dòng lệnh như gói Y, 16:12–18:41 (máy bận nên lâu), exit 0, ra `Client/_build/go88-2712z/web-mobile` (thư mục mới).
- `buildcheck.py post`: đạt mọi mục về bản build (12 308 tệp, 8 `script src`, không profile) và về nhật ký thật của editor (0 dòng lỗi, 58 gói). Hai dòng FAIL đã biết: kho của các bản editor khác.
- Bảng băm. Lệnh: `cd C:/Hitclubgo88/Client/_build/go88-2712z/web-mobile && find . -type f -print0 | LC_ALL=C sort -z | xargs -0 sha256sum -b > ../sha256.txt && sha256sum ../sha256.txt`
  ⇒ `f4365153303acca3fd15d367c4484a94b6a7ad1d1bc93d91000819164cd26bc2`.
- So với bản đang chạy (`go88-2612`): 12 229 tệp trùng từng byte, 79 tệp mới hoặc đổi, 78 tên cũ bỏ đi. So với bản gói Y (`go88-2712`): 15 tệp mới hoặc đổi, 12 293 tệp trùng. Truy hai chiều: tệp nào cũng về một
  tệp nguồn đã vá, và tệp nguồn nào cũng có mặt trong bản build, trừ tệp engine: `cocos2d-js-min.0cbd6.js` trùng từng byte với tệp của bản gói Y (khác bản đang chạy chỉ do bộ nén, đã chứng minh ở mục gói Y).

Kiểm trên bản build, không đăng nhập, máy chủ tĩnh của làn, so từng số với Preview hoặc với bản gói Y:

| Việc | Bản mới |
|---|---|
| 28 bài của gói Z | như cột "Sau" của bảng Preview (khác: thời gian tải, vị trí theo thanh công cụ của Preview) |
| BL1, đăng nhập → sảnh | đen 0,23 giây, một khung hình |
| BL1, vào game; về sảnh; về màn đăng nhập; tải game bị từ chối | đen 0,1–0,17 giây; 0,1 giây; 0,1 giây; sảnh còn nguyên, "Tải game thất bại!" |
| 15 bài của gói Y | trùng bản gói Y |
| Các bài của gói X: sảnh, 21 popup luật, Bát Môn, Tam Hoa, Aviator, phòng Xóc Đĩa, ẩn/hiện trang 10 lần | trùng bản gói Y; `lobby_art_check` 0 MISSING, 0 MISFIT, 5 DEFAULT (như gói Y) |

Cạm bẫy khi kiểm:
- **Popup "CẢNH BÁO LỪA ĐẢO" che gần hết sảnh và gần như đen**: bộ đo màn đen (đếm 35 điểm) tính nhầm nó là 1–2 giây đen lúc bấm vào game. Muốn chắc thì chụp khung hình (`dot-z/z-blq2.js`).
- **Máy chủ thử để quên giữ cổng của bài kiểm**: ba bài đầu mở nhầm bản Hitclub mà vẫn `exit=0`; lộ ra vì tấm ghép tên `Hit_IconGame.plist`. Trước khi kiểm một bản build thì dừng hết máy chủ thử của mình.

Chưa kiểm: mọi thứ sau đăng nhập trên server thật ngoài các pha e2e của lead, P2 với bot thật.

### Chờ gói sau — SP1 vào sảnh nhanh, HT1 hộp tài khoản đóng sớm, BM1 kết quả Bầu Cua Mini, SD1 Sicbo Dragon, AK1 tên hình Ktek, NK1 rời game 9831 (27/12, phiếu 04), sau bản build `dfe04d110`

**ĐÃ PHÁT HÀNH cả hai cổng 28/12 trong `*-2812c`** (bảng dưới là lần build đầu, `*-2712b`). Trên `portal/go88-m1` (chưa push), sau
`dfe04d110`. Hitclub: cùng vá.

| Bản build | Commit | Mã bản (tính ở máy) | Tệp | Byte, so với bản đang chạy |
|---|---|---|---|---|
| `_build/hitclub-2712b` | `735b2e534` | `89847edc2ce4db31` | 12.325 (59 tệp mới hoặc đổi) | 1.145.870.221 (−21.010) |
| `_build/go88-2712b` | `7bbb6903e` | `ffb7f789f7de4889` | 12.308 (59 tệp mới hoặc đổi) | 1.173.730.169 (−21.006) |

- Mọi tệp đổi truy được về các vá dưới đây. Engine đổi đúng một chỗ là `[NK1]`; module 232 của engine cũng khác chữ nhưng tương đương (công cụ nén đặt tên biến khác mỗi lần build).
- Hai FAIL của phép kiểm sau build là hai mục đã biết về kho extension của các bản editor khác.
- **AK1 trên bản build**: auto-atlas gom đủ thư mục con mới, số hình và dung lượng hình của 24 gói Ktek không đổi (3.016 hình); tên còn đuôi băm 185 → 0; đổi ký hiệu cho mọi mã 0 ô trống.
- **NK1 trên bản build**, không server, sáu vòng vào ra 9831: sảnh lên cả sáu, 0 lỗi mới, 0 hình chết, số texture và bộ nhớ JS không đổi qua các vòng.
- **SP1 trên bản build**, một lượt mỗi bản, máy đang đầy tải (bản đang chạy → bản mới): dựng các ô Hitclub 5.853 → 683 ms, Go88 3.739 → 245 ms; khung hình dài nhất lúc vào sảnh Hitclub 6.292 → 1.229 ms, Go88 4.077 → 493 ms.
- BM1, SD1, HT1: từng giá trị trùng với lượt đo trên Preview.
- **43 bài trang của gói Y và Z**, hai cổng, so từng giá trị với bản đang chạy: chỉ khác thời gian, thứ tự tải và mã ngẫu nhiên, trừ lỗi `reading 'pause'` ở hai bài của Go88.
- Lỗi `reading 'pause'` ở hai bài đó có từ trước, bản đang chạy cũng ném; vá AU1 ở mục cuối tệp, chưa nằm trong hai bản này.
- Server thật ở máy: lead chạy tám bài luồng trên bản Hitclub, đều đạt (mục 2026-12-28 của [`../../NHAT-KY.md`](../../NHAT-KY.md)); bản Go88 lead đang chạy. Chưa kiểm: điện thoại và máy thật.

| Commit | Vá | Người chơi thấy gì khác |
|---|---|---|
| `6c7195a42`, `a0cfe3361` | SP1: ô game ở sảnh | màn đăng nhập đứng hình ngắn hơn nhiều trước khi sảnh hiện; hình và hoạt cảnh của các ô không đổi. Máy yếu: hoạt cảnh của ô chạy chậm ở lượt đầu |
| `b4352a54e` | HT1: hộp tài khoản và popup SĐT đóng trước khi server trả lời | hết vòng tải nằm lại tới 20 giây; số dư két vẫn được cập nhật |
| `d420b044b` | BM1: popup kết quả gần đây của Bầu Cua Mini 4012 | hết dòng "undefined" và hết ván lặp hai lần |
| `ce68e24b2` | SD1: hình đổi chế độ sáng/tối ở bàn Sicbo Dragon 2407 | không (chỉ hết lỗi trong console) |
| `096ac1d61` | AK1: tên hình của tám gói Ktek | năm game slot hết ô trống trên guồng; Sicbo Dragon đổi sang đêm rồi về ngày thì hình về lại đủ |
| `7bbb6903e` | NK1: rời game 9831, và lưới an toàn ở engine | rời Hắc Thoại Ngộ Không thì sảnh lên (trước đó màn hình đứng) |

- **SP1** `T589/LobbyViewController.ts:360-364`, `T589/LobbyGameInfo.ts:23`, `:56-65`.
  - Lỗi: khoảng 90% thời gian dựng sảnh là Spine của các ô game. Nhiều ô dùng chung một tệp Spine (Go88 7 ô trên một tệp; Hitclub 7, 6, 6, 2 ô trên bốn tệp). Ở chế độ cache chung, mỗi khi ô sau đổi
    hoạt cảnh, engine tính nốt cả hoạt cảnh của ô trước ngay tại chỗ (`engine/extensions/spine/skeleton-cache.js:105-119`).
  - Vá, phần một: mỗi ô một cache riêng (`PRIVATE_CACHE`), khung hình được tính dần khi chạy.
  - Vá, phần hai: ô nằm ngoài màn hình thì tạm dừng. **Bỏ phần này là hỏng**: lúc bắt đầu cuộn, client bật lại mọi ô (`showAllItemOutOfView`), các ô chưa tính xong cùng tính dồn, và lần cuộn đầu tiên
    khựng tới 2 giây (đã đo).
  - Vá, phần ba (`a0cfe3361`, `T589/LobbyGameInfo.ts:61-64`): trong lượt đầu, mỗi khung hình chỉ tính thêm một khung hoạt cảnh. Engine tính bù số khung theo thời gian của khung hình vừa rồi, nên trên máy yếu
    khung chậm làm khung sau chậm hơn nữa, tới 2,4 giây một khung khi cuộn.

Đo trên bản build gói Y có cùng thay đổi chép vào tệp mã chính, Chrome thật chạy ẩn, 1280 × 720, dữ liệu giả, hai lượt mỗi kiểu, máy đang bận build. Kịch bản `dot-z/next/` của làn (ngoài repo):

| | Hitclub trước | Hitclub sau | Go88 trước | Go88 sau |
|---|---|---|---|---|
| Dựng các ô game (`initGameIcons`), ms | 4.578; 5.030 | 390; 542 | 1.818; 2.426 | 145; 144 |
| Khung hình dài nhất lúc vào sảnh, ms | 4.929; 5.444 | 661; 946 | 2.024; 2.686 | 286; 288 |
| Vào lại sảnh sau một game, `initGameIcons`, ms | 284; 328 | 361; 338 | 105; 177 | 112; 188 |
| Bộ đệm hình (`backingStorageSize`) sau 60 giây ở sảnh, MB | 315,6 | 69,9 | 104,4 | 45,4 |
| Bộ nhớ riêng của tiến trình trang, cùng lúc, MB | 923 | 630 | 625 | 555 |
| Như trên, sau khi vào một game rồi về sảnh, MB | 1.158 | 856 | 835 | 767 |

- **Hình từng ô, trước và sau** (Hitclub 25 ô, Go88 11 ô): mọi khung hình của mọi hoạt cảnh trùng nhau từng byte (đỉnh, chỉ số, màu, ảnh), và ảnh chụp riêng từng ô ở ba thời điểm trùng từng điểm ảnh.
- **Bộ nhớ**: giảm vì chỉ những ô đã hiện trên màn hình mới được tính. Cuộn qua hết sảnh thì mỗi ô giữ đúng số khung như trước, nên mức cao nhất bằng bản cũ [SUY, từ số khung và cỡ khung bằng nhau].
- Cuộn sảnh hết chiều dài rồi về, Hitclub: ô nào vào màn hình cũng hiện và chạy, 0 lỗi mới.
- Kiểm cú pháp TypeScript của mọi tệp đã sửa: 0 lỗi.
- **Máy yếu** (CPU hãm 4 lần, đo xen kẽ trên máy đang bận, `dot-z/next/weak.sh` và `step.sh`; mỗi số là một lượt):

  | | Hitclub trước | Hitclub sau | Go88 trước | Go88 sau |
  |---|---|---|---|---|
  | Dựng các ô game, giây | 35,5; 17,1 | 1,6; 3,1 | 14,0; 8,1 | 0,9 |
  | Khung hình dài nhất lúc vào sảnh, giây | 38,5; 32,8 | 2,7; 5,2 | 15,8; 8,9 | 1,6 |
  | Khung hình dài nhất lúc cuộn hết sảnh rồi về, giây | 0,30; 0,22 | 0,13; 0,17 | 0,09; 0,16 | 0,13 |
  | Như trên, chỉ có phần một và hai | | 1,6; 2,4; 1,4 | | 0,38; 0,15 |

- **Ô bị tạm dừng giữa lượt đầu rồi bật lại** (`dot-z/next/resume.mjs`, cuộn đi cuộn về nhanh, CPU hãm 4 lần), Hitclub: 24 ô bị dừng nửa chừng đều chạy tiếp, tính đủ khung và lặp; 19 ô so được có số khung đúng bằng bản cũ.
- **Preview của editor**, hai cổng, phần một và hai: dựng các ô 64 ms (Hitclub) và 47 ms (Go88); cuộn hết sảnh, ô nào vào màn hình cũng chạy, khung dài nhất 35 ms.
- **Chưa kiểm SP1**: máy thật, tab khác của sảnh, bài tạm dừng rồi bật lại trên Go88 (bài đo chỉ thấy một ô; mã hai cổng giống hệt).
- **HT1** `T626/PopupUserInfo.ts:367-372`, `T626/LayerUserSecurityEAuthen.ts:142-143`, `:152-154`, `T613/PopupActivePhone.ts:113-116`, `:225-228`, `:238-240` (chat 03 báo 27/12, từ `e2e/genb-phone-flow.mjs`).
  - Lỗi: mở popup "Kích hoạt SĐT" là huỷ hộp tài khoản; `postSafeLoad` và `eAuthenticator.info` trả lời sau đó thì callback ghi vào nhãn đã mất và ném lỗi. Callback của két ném **trước** khi lưu
    `extraMoney` và trước `hideLoading()`, nên số dư két không cập nhật và vòng tải nằm lại tới lần `showLoading` / `hideLoading` kế tiếp, lâu nhất khoảng 20 giây
    (`T641/CommonPrefabsManager.ts`, `showLoading` tự hẹn giờ tắt). Ảnh e2e của chat 03 (`hitclub-2612`) không có vòng tải: popup SĐT tự gọi lại hai hàm đó [SUY].
  - Vá: node đã mất thì chỉ bỏ qua phần vẽ; số dư vẫn lưu, vòng tải vẫn tắt. Cùng khuôn, vá luôn: ảnh QR tải xong sau khi đóng, popup SĐT đóng trước khi `postSafeLoad` hoặc `postSendOtp` trả lời.
  - Đo trước vá, bản build gói Y của Hitclub, trả lời thay server, bài `ht` của `dot-z/make-z2.mjs`: sáu tình huống đóng sớm đều ném lỗi; đóng hộp tài khoản hoặc popup SĐT lúc đang chờ két thì vòng tải còn đó 0,9 giây sau
    khi server đã trả lời; hộp tài khoản đóng sớm thì `extraMoney` giữ số cũ. Để mở thì không lỗi.
  - Sau vá, trên Preview của editor, hai cổng, cùng bài: sáu tình huống 0 lỗi, vòng tải tắt, `extraMoney` được lưu; để hộp mở thì như cũ. Chưa kiểm: tài khoản và REST thật.
- **BM1** `T360/StaticPopupController5998.js:57-59` (chat 22 báo 27/12 qua lead: dòng lịch sử in "undefined" ở ô số may mắn).
  - Lỗi: mỗi lần mở bát, client tự thêm một dòng không có số may mắn (`addResultItem`). Dòng đó bị ẩn; chỉ lượt vẽ sau khi REST trả lời mới bật mọi dòng. Nên người chơi chỉ thấy "undefined" khi ván mở bát
    **đúng lúc popup đang chờ REST**, và khi đó ván ấy hiện hai lần.
  - Không điền số vào dòng thêm tại chỗ được: khung `sr` không mang số may mắn (chỉ `jpwin` ở ván nổ hũ có).
  - Vá: REST trả lời thì xoá danh sách cũ rồi mới vẽ.
  - Đo trên bản build gói Z của Hitclub, trước và sau khi chép vá vào tệp mã chính, hai prefab `baucua`, REST trả lời thay server (bài `dot-z/z-bm.js`): `106 | undefined` cộng `#106 | 654321` còn một dòng `#106 | 654321`; tám bước khác
    không đổi. Trên Preview của editor, hai cổng: cùng kết quả. Chưa kiểm: REST thật.
  - 🔴 Cùng lượt đo thấy một lỗi của **server**, không vá ở client: `gn` của 4012 gửi dạng số thì `t.matchId.replace` ném lỗi giữa lúc mở bát, đồng hồ không dừng và bát không mở theo giờ (bài `dot-z/z-bg.js`). Phải gửi
    `"#<số ván>"` như ba bàn Ktek kia. Lead giao chat 22 sửa ở server; 4012 chưa mở tới khi xong.
- **SD1** `assets/subgames/ktek_rng_3998/scripts/T408/SwitchDynamicAsset3998.js:33-39` (chat 37 báo 27/12 qua lead, từ `e2e/genb-sicbodragon-flow.mjs`).
  - Lỗi: `switchUIMode` đọc `spriteFrame.name` khi ảnh của node chưa tải xong, nên ném lỗi ở `start` và ở mọi khung hình sau đó tới khi có ảnh. Chỉ ảnh hưởng hình.
  - Vá: chưa có ảnh thì chưa làm gì; `update` tự gọi lại khi ảnh tới.
  - Đo trên bản build gói Z của Hitclub, trước và sau khi chép vá vào tệp mã của bundle (bài `dot-z/z-sd.js`): 25–28 lần ném trong 0,4 giây còn 0; ảnh tới sau vẫn đổi đúng chế độ; node có ảnh sẵn không đổi gì.
    Trên Preview của editor, hai cổng: cùng kết quả. Chưa kiểm: bàn thật. Có bản build mang vá thì chat 37 bỏ mục tha lỗi này.
- **AK1** 185 hình của tám gói `ktek_slot_9998`, `ktek_slot_9831`, `ktek_slotv3_9710`, `ktek_slot_9848`, `ktek_slot_9906`, `ktek_slot_9991`, `ktek_slotv3_9697`, `ktek_rng_3998` (chat 40 báo 27/12, từ `e2e/genb-ankhe-flow.mjs`;
  lead giao làm cho cả tám gói).
  - Lỗi: lúc rã bản web, hai hình trùng tên thì công cụ gắn thêm đuôi vào tên hình thứ hai: `_` cộng 8 ký tự đầu của uuid. Game Ktek tra hình **theo tên** (`assets[tên]`), nên hình có đuôi coi như không có: ô trống
    trên guồng, và vòng quay miễn phí của 9998 đứng khi trúng thêm lượt vì chờ hoạt cảnh của ô không có hình.
  - Vá: chuyển từng hình cùng `.meta` vào thư mục con với tên gốc, đổi khoá `subMetas` theo. uuid giữ nguyên nên mọi prefab và cảnh vẫn trỏ đúng; không sửa dòng mã nào. Công cụ `dot-z/next/apply-ak1.py` của làn (ngoài repo).
  - Bộ dò của lead (`do-ten-bam.py`): 0 ở tám gói, hai cổng. Trong thư viện của editor và lúc chạy trên Preview: 0 trên 185 hình còn đuôi, 0 hình mất, mảng hình trong script đúng tên, đúng thứ tự.
  - Gọi hàm đổi ký hiệu của guồng cho mọi mã, tĩnh và nhoè (bài `dot-z/z-aks.js`; cột trước vá đo trên bản build gói Z của Hitclub):

    | Game | Ô trống trước vá | Sau vá, Preview hai cổng |
    |---|---|---|
    | 9998 | 11 trên 16 ký hiệu | 0 |
    | 9831 | 3 trên 18 | 0 |
    | 9848 | 6 trên 10 | 0 |
    | 9906 | 9 trên 13 | 0 |
    | 9991 | 8 trên 17 | 0 |
    | Sicbo Dragon 3998, đổi sang đêm rồi về ngày | mọi hình kẹt ở bản đêm | xúc xắc, nền, biểu tượng về lại đủ |

  - Cố ý để nguyên: hình của phông chữ số ở 3998, 11 hình của Aviator và nhóm hình trong `_autoatlas/`: không mảng nào của script trỏ tới.
  - **Chưa kiểm AK1**: vòng miễn phí của 9998 và thanh dòng thắng của 9710, 9697 (cần server).
- **NK1** `assets/subgames/ktek_slot_9831/scripts/T577/SpineMissionPanel9831.js:53-59`, `T579/WinEffect9831.js:457`, `:467`, `:477`, `T576/ReleaseAsset9831.js`, và engine `engine-patch/2.4.15-a5786-nhan213.patch`
  (`cocos2d/core/node-activator.js`, dấu `[NK1]`) (chat 36 báo 27/12 qua lead: rời game 9831 thì sảnh không lên).
  - Lỗi: **lần nào cũng gặp**. Đổi cảnh thì engine huỷ cảnh cũ trước khi chạy cảnh mới, con trước cha. `onDestroy` của hai script gán `skeletonData = null` cho Spine đã mất node, engine ném lỗi, và
    cảnh mới không bao giờ được chạy: màn hình đứng ở khung cuối của game.
  - Vá, phần một: hai script chỉ gỡ dữ liệu khi node còn.
  - Vá, phần hai: `ReleaseAsset9831` không ép huỷ tài nguyên của cảnh nữa. Nó huỷ cả ảnh dùng chung, nên chỉ có phần một thì lần vào thứ hai vẽ bằng ảnh đã chết. Các game Ktek khác không có script này. Tên lớp và hai
    thuộc tính mà cảnh trỏ tới giữ nguyên.
  - Vá, phần ba, cho mọi game: engine gọi `onDestroy` trong `try`/`catch` rồi `cc._throw`. Lỗi vẫn hiện trong console nhưng không khoá việc đổi cảnh nữa.
  - Đo trên bản build gói Z của hai cổng, thay tệp mã (và engine ở Go88), không server, vào qua cảnh nạp như người chơi (bài `dot-z/z-nk5.js`), sáu vòng vào game rồi về sảnh, ba vòng có bật bảng thắng lớn:
    sảnh lên đủ ô cả sáu vòng, 0 lỗi mới; hình, Spine, phông, hạt của bàn và của 26 loại prefab trong pool đều còn sống; số texture sau mỗi vòng không đổi (226 Hitclub, 200 Go88), bộ nhớ JS không tăng đều.
  - Chỉ có phần ba, không vá script: hai lỗi vẫn hiện trong console, sảnh vẫn lên.
  - **Chưa xong**: engine cũng không bọc `onDisable`, một lỗi ở đó lúc đổi cảnh vẫn khoá sảnh như trước. Để ngoài vì component có lỗi có thể còn nằm trong danh sách `update`.
- **CB1, không phải vá mới** (chat 41 báo 27/12 qua lead: `reading 'color'` ở `_updateColorTransition` khi rời game 9999). Đó là lỗi BCB5 của gói Z: lần chạy đó dùng bản `hitclub-2612`, chưa có vá. Cảnh và prefab của 9999
  không có nút nào dùng hiệu ứng màu, và nút không khai `target` thì engine dùng chính node của nó. Trên hai bản build gói Z, cùng tình huống: 0 lỗi.

### Bước sau khi build — sáu tệp hình được đặt lại đúng tên (28/12, lead), trên bản build `7bbb6903e`

**`_build/go88-2812` và `_build/hitclub-2812`** thay `*-2712b`; bước này có trong bản đã phát hành `*-2812c`.

- **Lỗi** (chat 48 thấy 28/12: vào Thỏ Ngố 632 là màn chơi không mở, engine báo lỗi 1210). Trình dựng của Cocos 2.4 có `md5Cache` ghi một hình cắt từ ảnh, nếu hình đó không nằm trong gói nào, thành
  `<uuid>.<md5>@6c48a.json`, và ghi md5 ấy vào `config.json` dưới uuid của **ảnh gốc**. Engine thì hỏi `<uuid>@6c48a.json` ⇒ 404 ⇒ cả màn chơi không nạp.
- Sáu tệp, giống hệt nhau ở **mọi** bản build trước đây của hai cổng: năm tệp của `game_chung`, một tệp của `ktek_common`. Chưa game nào đang mở dùng tới chúng.
- **Vá**: `tools/client_subasset_names.py <bản>/web-mobile` đọc `config.json` của từng bundle rồi đổi tên; chạy lần hai không đổi gì. Chạy **sau khi build, trước khi làm bảng băm**.
- **Chốt chặn**: `tools/client_release.py` từ chối bản của một cổng còn tệp sai tên và nói tên bước phải chạy (`tools/test_client_release.py`, `MisnamedPartTests`). Thử thật: bản `hitclub-2712b` bị từ chối.
- So hai bảng băm: mỗi cổng 6 tên cũ mất, 6 tên mới có, cùng byte; không tệp nào khác đổi. `build-info.json` thêm ô `afterBuild` ghi bước này.
- **Chơi thử trên chính hai bản này** (chat 48, 28/12, `e2e/genb-thongo-flow.mjs`): Thỏ Ngố đi đủ 11 bước ở cả hai cổng, từ sảnh vào bàn, đóng băng giữa vòng miễn phí rồi vào lại, nổ hũ, hai
  lịch sử, về sảnh; 0 FAIL, 0 lỗi ném ra, sổ cân tới từng xu.

| Bản | Mã bản | Tệp | Bảng băm |
|---|---|---|---|
| `_build/hitclub-2812` | `dd62484d8ba8a517` | 12.325 | `9753f1ddc7c952609547098587cfd0ffd790c34ac0001ec3ab20c8e99ed1182c` |
| `_build/go88-2812` | `9f00486fbf151d3d` | 12.308 | `8e01147b932a182d265a4f5d0fb0abab3016ebf4179e53708514b894674ffb5c` |

### Vá chờ gói kế tiếp — AU1 âm thanh bị tắt hai lần (28/12, phiếu 04), sau bản build `7bbb6903e`

**ĐÃ PHÁT HÀNH 28/12 trong `*-2812c`.** Commit `07eaff373` trên `portal/go88-m1`, `1b8d29666` trên `portal/hitclub-m1` (chưa push). Không có trong `go88-2712b` và `hitclub-2712b`.

- **AU1** engine `engine-patch/2.4.15-a5786-nhan213.patch`, tệp `cocos2d/audio/CCAudio.js`, dấu `[AU1]` (hai dòng, `stop` và `setVolume`). `engine/` của hai client đã dựng lại.
  - Lỗi: âm thanh bị tắt hai lần trước lúc sẵn sàng phát thì engine ném `Cannot read properties of null (reading 'pause')`: lần tắt đầu đã thu hồi âm thanh, lần sau dùng phần tử đã mất. Lỗi cắt ngang hàng chờ của tệp, nên âm thanh khác
    đang chờ cùng tệp đó không bao giờ phát, và lần tắt kế tiếp ném lỗi vào mã game. Hay gặp khi mạng chậm: nhiều lệnh phát và tắt dồn vào lúc tệp về.
  - Thấy ở: Number Game 609, `playSfxLongQuay` (`T644/NumberGameController.ts`).
  - Vá: âm thanh đã bị thu hồi thì `stop` và `setVolume` không làm gì.
  - Cách kiểm 1, bài `dot-z/z-au.js` (`next/au.sh <hitclub|go88>`), bản build 2712b của hai cổng, engine cũ rồi engine có vá: phát, tắt hai lần, phát lại cùng tệp. Engine cũ ném lỗi và âm thanh thứ hai không phát; có vá thì 0 lỗi,
    âm thanh thứ hai phát. Tắt một lần, đổi âm lượng sau khi tắt, nhạc nền tắt hai lần, tạm dừng rồi phát tiếp: đúng, không còn âm thanh nào kẹt lại.
  - Cách kiểm 2, cho tệp âm thanh về chậm 6 giây (`SLOW_SOUND=6000`, `next/pause.sh 1 0 z-s0.js:__z_s0`), Go88: bản đang chạy và 2712b mỗi bản 2 lỗi, 2712b thay engine có vá 0 lỗi.
  - Bản build thật: đã đo, xem mục cuối tệp. Chưa kiểm: nghe bằng tai.

### Vá chờ gói kế tiếp — KL1 cảnh vào của Khủng Long 633 (28/12, phiếu 04), sau bản build `7bbb6903e`

**ĐÃ PHÁT HÀNH 28/12 trong `*-2812c`.** Commit `8a3dabe90` trên `portal/go88-m1`, `60eac23aa` trên `portal/hitclub-m1` (chưa push). Cùng gói với AU1.

- **KL1** `ktek_slotv3_9809/…/g9809-VI.fire`, node `Canvas`, một dòng: component `CanvasScaleByOrientation` (`489090MPSZEt4mU9TodEQWL`) đổi lớp thành `CanvasModuleController` (`52255JT6lRJypv3ykfpi2YP`). Ba thuộc tính `isPortrait`, `canvas`, `customDSWidth` giữ nguyên; hai lớp dùng cùng tên, cùng nghĩa.
  - Lỗi: `CustomCanvasModuleSize` (`T284/CustomCanvasModuleSize.ts:23`) hỏi cảnh lấy `CanvasModuleController` rồi đọc thẳng, nên ném `reading '_canvasController'` mỗi lần vào game.
  - Mười cảnh có `CustomCanvasModuleSize`; chín cảnh kia dùng `CanvasModuleController` và không cảnh nào có cả hai lớp. Vì vậy đổi lớp, không thêm component thứ hai: hai bộ sẽ cùng ghi cỡ khung.
  - 🔴 **Lỗi này không làm game đứng.** Bản `2812` chưa vá vẫn đi `g9809-VI` → `g9809` → `g9809L`. 633 đứng ở màn "TAP TO START": `GameInit9809.ts:10-14` giao `connect()` cho màn mở đầu, và nó chỉ chạy 3,5 giây sau khi người chơi
    bấm `Canvas/Director/IntroGame/BtnJoinGame`. Bài chơi thử phải bấm nút đó, cả khi vào lại giữa chừng.
  - Cách kiểm 1, `dot-z/z-kl.js` và `next/kl.mjs`, không máy chủ, từ sảnh vào bàn, bấm bắt đầu, đổi cỡ cửa sổ, về sảnh. Preview hai cổng: trước vá ném lỗi, sau vá không còn; `connect()` chạy sau 3,5 giây; khung ở cả ba cảnh bằng 9710.
  - Cách kiểm 2, `next/kl.sh <hitclub|go88> 2812`: bản build của hai cổng, thay riêng tệp cảnh đã vá: hết lỗi, bàn và ba cỡ cửa sổ giống lượt chưa vá và giống 9710. Chạy lại ở cỡ điện thoại nằm ngang (thêm `phone`): như trên.
  - Bản build thật: đã đo, xem mục cuối tệp.

**Thấy trong lúc kiểm, chưa sửa vì là mã dùng chung hoặc người chơi sẽ thấy khác:**

- **Hàm đổi cỡ của sảnh sống lâu hơn sảnh** và ném `reading 'width'` trên bàn Ktek khi cửa sổ qua mốc 13:6. Đã vá: RS1, mục kế tiếp.
- **Bốn slot v3 (9697, 9710, 9775, 9809) hiện chữ tiếng Anh dù có sẵn bộ hình tiếng Việt.** `LocalizationLoader<game>` thay hình bằng cách móc vào bộ tải của Cocos 2.1; 2.4 không gọi móc đó (`Ext/cc-loader-213-compat.js`, mục 5). Số phần tử trên bàn đáng lẽ được thay: 51, 43, 11 và 55 (9809, 9710, 9697, 9775).
  Ở 9809 và 9775, phông của hộp thông báo không có chữ có dấu, nên câu tiếng Việt bị mất chữ: "Xác thực tài khoản thất bại." hiện thành "XC THC TI KHON THT BI.". Phông đủ dấu của 9809 có sẵn trong gói.
  Đã vá ở nguồn, chưa build: mục "hình tiếng Việt của bốn slot v3" ở cuối tệp.

### Vá chờ gói kế tiếp — RS1 đổi cỡ cửa sổ trong game Ktek, C5, C6 (28/12, phiếu 04), sau bản build `7bbb6903e`

**ĐÃ PHÁT HÀNH 28/12 trong `*-2812c`.** Commit `b1c157e62` trên `portal/go88-m1`, `0e2024e18` trên `portal/hitclub-m1` (chưa push). Cùng gói với AU1 và KL1. Tệp `CanvasScene.ts` của hai cổng giống nhau.

- **RS1** `T022/CanvasScene.ts`, `updateDesktopSize`: canvas đã huỷ thì không chỉnh `fitWidth`/`fitHeight` và không ép `cc.winSize` về 1560×720. Phần còn lại của hàm vẫn chạy.
- **Lỗi**: `onLoad` đăng ký `cc.view.setResizeCallback` và không ai gỡ. Vào game có canvas không phải `CanvasScene` (Ktek, C5, C6) thì hàm của sảnh vẫn chạy, trên canvas đã huỷ:
  - Cửa sổ qua mốc 13:6 (theo chiều nào cũng vậy): ném `reading 'width'` tại `applySettings`. Phần sau của lượt đổi cỡ không chạy, nên slot v3 giữ tỉ lệ cũ, hàng nút dưới bị cắt.
  - Chưa qua mốc: không ném lỗi, nhưng `cc.winSize` bị ép về 1560×720. Các bàn Ktek đời cũ tính bố cục theo số đó mỗi khung hình.
- 🔴 **Người chơi thấy khác, theo hướng đúng lên**: trước vá, đổi cỡ cửa sổ trên bàn Sicbo 3932 và 3998 thì bàn co lại, có dải đen trên dưới, hộp thông báo lệch xuống; nút MINI GAME có lúc ra ngoài màn hình. Sau vá bàn giống hệt lúc mở mới ở cỡ đó.
- 🔴 **Vì sao không gỡ hàm ở `onDestroy`**: trong các game này, lớp MINI GAME (`MiniGameNode.onWindowResize`) chỉ biết cỡ mới qua `CanvasScene.onSizeChangeCallback`, do chính hàm này gọi. Đã đo cách gỡ hàm: hết lỗi, nhưng khung MINI GAME đứng ở cỡ cũ (1560×878 trong khi màn hình là 1700×720).
- **Cách kiểm**: so vị trí từng nút đang vẽ sau khi đổi cỡ với chính cảnh đó mở mới ở cùng cỡ (sai số 2 điểm), không máy chủ. Bỏ ô biểu tượng của guồng vì ngẫu nhiên.
  - Bản build `hitclub-2812`, thay riêng đoạn mã đã vá, sáu lần đổi cỡ mỗi game (`next/own.sh`), 12 game: 9710, 9988, 9991, 3919, 3932, 3997, 3998, 7994, C5 Baccarat, C6 Capybara, C6 Aztec (không máy chủ thì chỉ tới màn mở đầu, so được 5 nút), C6 Football. Có vá: đúng chỗ hết, 0 lỗi. Chưa vá, ví dụ:

    | Game | Nút đúng chỗ khi chưa qua mốc | Khi qua mốc |
    |---|---|---|
    | Sicbo 3932 | 0 đến 4 trên 156 | 156, ném lỗi |
    | Sicbo 3998 | 0 đến 2 trên 124 | 124, ném lỗi |
    | 7994 | 20 trên 43 | 40 trên 40, ném lỗi |
    | Slot 9710 | 41 trên 41 | 0 trên 41 ở cửa sổ rộng, ném lỗi |

  - Preview hai cổng, mã nguồn thật (`next/rs1.sh`): đăng nhập, sảnh, bàn 3998, slot 9710, Keno, và về sảnh sau mỗi game; mỗi cảnh qua mốc 13:6 hai chiều. Đúng chỗ hết, 0 lỗi khi đổi cỡ. Riêng nút cài đặt của 3998 khác bề rộng vì bảng đang thu hay đang mở; bản chưa vá cũng vậy.
- Bản build thật: đã đo, xem mục cuối tệp. **Chưa kiểm**: máy thật xoay màn hình. Client không có game Ktek màn dọc nào người chơi vào được (`g5998P`, `g9000P` không mã nào mở), nên không có bài màn dọc.
- Preview: ẩn thanh công cụ thì khung hình mới theo cỡ cửa sổ; để nguyên thì khung luôn là 1560×720 và phép thử đổi cỡ không chứng minh gì.

### Bản build `*-2812b` — sáu vá của `*-2812` cộng AU1, KL1, RS1 (28/12, phiếu 04), bản xin phát hành

Bản xin phát hành cho tới 20:06 ngày 28/12, nay thay bằng `*-2812c` (mục bên dưới). Mọi thư mục `_build/*-2712*` và `*-2812*` từ giờ chỉ đọc.

| Bản | Commit client | Mã bản | Tệp | Bảng băm |
|---|---|---|---|---|
| `_build/hitclub-2812b` | `0e2024e18` | `c8731424fdf29d47` | 12.325 | `a4e09e8b04ead27f9349b62d90a35e9fafc0365f1e53c6123c5c5aa3d184d58a` |
| `_build/go88-2812b` | `b1c157e62` | `f40c552d01f9aa47` | 12.308 | `09f9e4a5baf68360cb7aa836e006e3e5ef7d10c779857223d8d7e512f1452453` |

- **Khác `*-2812` chỗ nào**: mỗi cổng 9 tệp mới hoặc đổi, mọi tệp khác trùng byte. Là gói `ktek_slotv3_9809` (KL1), `main` (RS1), engine (AU1) và các tệp ghi tên của ba thứ đó.
- **Engine**: 420 trên 422 module trùng byte. Module âm thanh khác đúng hai dòng của AU1. Module `deserialize-compiled` khác chữ nhưng tương đương: công cụ nén mỗi lần dựng đặt tên biến khác, và ở Go88 còn thay hằng số vào thẳng. Đưa về
  cùng dạng thì hai bản trùng nhau; bốn thay đổi cố ý đều bị phép so bắt (`dot-y/engine-module-equal.mjs` của làn, ngoài repo).
- Bước đổi tên sáu tệp hình đã chạy trước khi làm bảng băm; bảng băm tính lại lần hai trùng; chạy thử phát hành (`tools/client_release.py`, thử khô) qua ở cả hai cổng. Hai FAIL của phép kiểm sau build là hai mục đã biết.
- **Hình tiếng Việt của bốn slot v3 không nằm trong bản này**: ở nhánh riêng `portal/hitclub-vi-ktek` và `portal/go88-vi-ktek`. Chủ duyệt 28/12, đã gộp vào nguồn: mục cuối tệp.

**Chơi thử trên chính hai bản, máy chủ thật ở máy, mỗi lúc một trình duyệt** (mã server main `7e991754b`):

| Bài (`e2e/`) | Hitclub | Go88 |
|---|---|---|
| Đăng nhập, sảnh, tải lại trang, đăng nhập lại (`closed`) | 28 PASS | 28 PASS |
| Sâm, chơi trọn ván (`cards`) | 20 PASS | 20 PASS |
| Tài Xỉu MD5 (`txmd5-flow`) | 22 PASS | 21 PASS (soi cầu 101 chỉ có ở Hitclub) |
| Cửa sổ Tài Xỉu thường: đặt, kết quả, sổ và số dư trên màn hình | đạt | đạt |
| Vào, ra, vào lại 621, 622, 623, 624, 628, 632 (`reenter-flow`) | 6 trên 6, 0 hình mất | 6 trên 6, 0 hình mất |

**Ba vá, đo trên bản trước (`2812`) rồi bản này:**

| Vá | Trước | Sau, cả hai cổng |
|---|---|---|
| AU1: tắt âm thanh hai lần rồi phát lại | ném `reading 'pause'`, các bước sau không chạy | 0 lỗi, âm thanh sau phát |
| KL1: vào Khủng Long 633 | ném `reading '_canvasController'` | hết lỗi; bàn và ba cỡ cửa sổ như trước |
| RS1: Sicbo 3932, đổi cỡ cửa sổ sáu lần | có lúc 0–4 trên 156 nút đúng chỗ, nút MINI GAME ra ngoài màn hình | 156 trên 156 |
| RS1: Sicbo 3998 | có lúc 0–2 trên khoảng 120 | đúng hết, trừ nút cài đặt (bảng đang thu hay mở, trước vá cũng vậy) |
| RS1: slot 9710 | 0 trên 41 khi cửa sổ qua mốc 13:6 | 41 trên 41; riêng Go88 ở bề rộng 1100 là 40, mở mới ở cỡ đó cũng 40 |

- 🔴 **Khủng Long 633 còn đứng hình, lỗi ở server, không phải ở bản này**: mã của game giống từng byte bản đang chạy. Server cho núi lửa nổ và gửi bàn lớn hơn ngay sau một bước còn ô trống, trong khi client chỉ lớn bàn khi bàn đầy
  (`ktek_slotv3_9809/scripts/T461/GameDataStore9809.ts:62-67`), nên client ném lỗi ở `T460/VerticalCascadeModule9809.ts:207`. Mô phỏng luật: 1 trong 80 lượt thường, 1 trong 5 vòng mua. Tiền không mất. Chat 49 vá ở server.
- **Chưa kiểm**: điện thoại và máy thật, nghe bằng tai, bot thật.

### Vá chờ gói kế tiếp — AZ1 máy chủ của Kho Báu Aztec 635 (28/12, phiếu 04), sau bản build `b1c157e62`

**ĐÃ PHÁT HÀNH 28/12 trong `*-2812c`.** Go88 `9876e9e5c` trên `portal/go88-m1`, Hitclub `c23fe216b` trên `portal/hitclub-m1` (chưa push). Hợp đồng của game: phiếu 53.

- **Lỗi**: game gọi thẳng máy chủ của nhà cung cấp cũ, CSP của trang chặn, nên người chơi đứng mãi ở màn "Đang tải trò chơi… Mất kết nối, đang thử lại".
- **Vá** (Hitclub: thư mục `T` lớn hơn một số, cùng nội dung):
  1. `T778/C6_AZTEC_SettingsRepository.ts:17`, `loadBaseUrl()`: trả `<origin của trang>/c6`. Bỏ phần chọn môi trường stag, pre, prod: không còn ai gọi.
  2. `T778/C6_AZTEC_ApiClient.ts:21`, `toWsUrl()`: địa chỉ REST đổi `http` thành `ws`, ra `wss://<host>/c6/connection/ws`. Hàm gốc (`T835/C6_ApiClient.ts:634`) chỉ biết hai tên miền cũ.
  3. `T782/C6_AZTEC_BalancePanel.ts:59`: bộ avatar theo cổng, Hitclub 103, Go88 102. Trước vá cổng nào cũng ra 102. Hai atlas đều có sẵn trong cả hai client.
- **Chỉ đổi Aztec.** Hàm socket viết ở lớp con của Aztec, `T835/C6_ApiClient.ts` giữ nguyên; ngoài ra chỉ Aztec kế thừa lớp đó. Capybara (`T790/C6_CAPY_NetworkConfig.ts:22`) và Bóng Đá Nova
  (`subgames/c6_football/scripts/T817/GPS_FOOTBALL_BuildConfig.ts:28`) có địa chỉ riêng, vẫn trỏ máy chủ cũ, và trên Hitclub vẫn chọn avatar 102.
- **Vì sao nhận cổng bằng `enviromentName`**: dịch vụ avatar đọc `localStorage.enviroment`. Khoá đó chỉ được ghi khi hồ sơ có `versionInfo` (`T592/LoadingScene.ts:825`, `LoadingSceneWebcc.ts:467`; Hitclub `:849`, `:483`)
  hoặc khi tên cổng chứa "test" (`LoadingSceneWebcc.ts:442`; Hitclub `:451`). Hai cổng không có cả hai điều đó; đo lúc chạy, khoá là `null` ở cả hai.
  `brandCode` cũng không dùng được: hồ sơ không khai nên cả hai cổng đều ra `bc114102`.

**Đo trước và sau**, bản sao của `*-2812b` chỉ đổi tệp mã `main`, chạy qua Caddy với CSP thật; máy chủ `/c6` là câu trả lời đóng thế:

| | Trước (`*-2812b`) | Sau, cả hai cổng |
|---|---|---|
| Lấy thông tin game | 4 lần tới `api.syzcgemas.net`, bị chặn | `<trang>/c6/slots/game-info?game_id=gps_aztec` |
| Socket | 3 lần tới `ws.syzcgemas.net`, bị chặn | `wss://<host>/c6/connection/ws` |
| CSP chặn | `connect-src` | không |
| Vào bàn | không, đứng ở màn tải | bàn sẵn sàng, số dư hiện, về sảnh được, 0 lỗi |
| Avatar | không tới | Hitclub atlas 103, Go88 atlas 102 |

- **Chính mã nguồn đã commit**, chạy trên Preview của hai editor với cùng câu trả lời đóng thế (`az-prev.mjs` của làn, ngoài repo): bàn sẵn sàng, địa chỉ REST và socket đúng, đúng một socket, atlas 103 và 102, 0 lỗi, cả hai cổng.
- Máy chủ hứa nhịp `ping` 25 giây thì phải thật sự gửi `{}`. Bản đóng thế lúc đầu không gửi: client nối lại lần hai, có lần nạp lại cả bàn. Gửi nhịp đều và máy rảnh thì hết; chưa tách riêng hai nguyên nhân.
- **Quay thật với máy chủ C6** (chat 53 chạy `aztec-flow` trên hai bản sao và báo kết quả): 44 trên 44 bước ở mỗi cổng, CSP không chặn gì, không gọi ra ngoài trang, mỗi lần vào bàn đúng một socket. Bài này thấy một lỗi của client, vá ở AZ2 dưới đây.
- Bản build thật: đã đo, xem mục `*-2812c` bên dưới. **Chưa kiểm**: điện thoại thật.

### Vá chờ gói kế tiếp — AZ2 rời Kho Báu Aztec giữa lúc quay (28/12, phiếu 04), sau bản build `b1c157e62`

**ĐÃ PHÁT HÀNH 28/12 trong `*-2812c`.** Go88 `f7c39f9b3` + `661ff3822`, Hitclub `b9d6f19ad` + `cf12b7261` (chưa push). Tệp `T783/C6_AZTEC_ReelMotorBase.ts:295`, `:390`, `:426` và
`T783/C6_AZTEC_ReelGroupController.ts:363`, `:559` (Hitclub `T784`). Đi cùng gói với AZ1.

- **Lỗi** (chat 53 thấy): người chơi rời bàn khi trục còn quay thì mỗi khung hình ném `Cannot read properties of undefined (reading 'blurThreshold')`, tới khi cảnh gỡ xong. Không chạm tiền, người chơi không thấy gì.
- **Nguyên nhân**: game manager bị huỷ trước các trục. Biến trỏ tới nó vẫn "có", còn `speedMode` đã bị engine xoá thành chuỗi rỗng `""`, nên tra bảng tốc độ ra `undefined`.
- 🔴 **Trường kiểu chữ của component đã huỷ là `""`, không phải `undefined` hay `null`**: chặn bằng `null != x ? x : mặc định` không bắt được, phải dùng `x || mặc định`. Hai chỗ của
  `ReelGroupController` chặn kiểu cũ nên cũng đổi, dù chưa thấy chúng ném lỗi.
- **Đo trên Preview, mã nguồn thật** (`az-leave.mjs` của làn: cho 7 trục quay rồi về sảnh, đếm khung trục còn chạy sau khi manager đã huỷ):

| | Khung chạy khi manager đã huỷ | Lỗi của game |
|---|---|---|
| Hitclub trước vá | 1.162 | mọi khung đều ném lỗi |
| Hitclub sau vá | 371 | 0 |
| Go88 sau vá | 364 | 0 |

- Go88 trước vá không đo riêng (hai tệp giống nhau; `aztec-flow` đếm 54 lần ở Go88, 125 ở Hitclub). Trên bản build, với máy chủ thật: 0 lỗi, xem mục `*-2812c` bên dưới.

### Bản build `*-2812c` — `*-2812b` cộng AZ1, AZ2 (28/12, phiếu 04), chạy tới 29/12

**ĐÃ PHÁT HÀNH 28/12 22:36 (chủ duyệt)**: Hitclub thay `2f2efab19781e0c3`, Go88 thay `a3e02afe8f3d5369` (`*-2712z`). Quay lui về trước bản này thì đóng công tắc
621, 622, 623, 624, 628, 632, 635 và đưa ô Kho Báu Aztec về lại diện bảo trì. Hai thư mục này và mọi thư mục `*-2712*`, `*-2812*` khác chỉ đọc.

| Bản | Commit client | Mã bản | Tệp | Bảng băm |
|---|---|---|---|---|
| `_build/hitclub-2812c` | `cf12b7261` | `178a4ebf2a0f188e` | 12.325 | `dee85b5e9fe07f66a6388daa77ab5676dae637de89c617e8d58a6bd54cef89f8` |
| `_build/go88-2812c` | `661ff3822` | `68e230e0814569c2` | 12.308 | `6f4b89c9ecb506732dcfb54f83cb5bb68bc807bb28adec76901c4331c0f498b1` |

- **Khác `*-2812b` chỗ nào**, hai cổng như nhau: tệp mã `assets/main/index.js` và bốn tệp ghi tên theo nó (`assets/main/config.json`, `index.html`, `main.js`, `src/settings.js`). Mọi tệp khác trùng byte, kể cả engine.
  Trong tệp mã đúng 5 module đổi, đều của Aztec.
- Hình tiếng Việt của bốn slot v3 và AZ3 (mục dưới) không nằm trong bản này.
- Bước đổi tên sáu hình chạy trước khi làm bảng băm; bảng băm tính lại lần hai trùng; chạy thử phát hành qua. Hai FAIL của phép kiểm sau build là hai mục đã biết.

**Chơi thử trên chính hai bản, máy chủ thật ở máy** (mã server main `04ea730bc`, build lại trước khi chạy):

| Bài (`e2e/`) | Hitclub | Go88 |
|---|---|---|
| Đăng nhập, sảnh, tải lại trang, đăng nhập lại (`closed`) | 28 PASS | 28 PASS |
| Vào, ra, vào lại 621 (`reenter-flow`) | đạt, 0 hình mất | đạt, 0 hình mất |
| Kho Báu Aztec (`aztec-flow`) | 46 PASS, 0 FAIL | 46 PASS, 0 FAIL |
| Khung trục còn quay sau khi manager đã huỷ | 113, 0 lỗi | 85, 0 lỗi |

- `aztec-flow` lượt đầu đỏ ở cả hai cổng, bước leo mức cược. Lỗi của bài: nút cộng bật lại trễ dưới nửa giây sau vòng quay, và bài đếm cả lần bấm bị nút từ chối. 46 PASS là lượt chạy sau khi chỉ đếm lần bấm được nhận; main đã sửa bài đúng như vậy.
- 🔴 **Số lỗi bằng 0 khi rời bàn chỉ có nghĩa khi đếm được khung chạy sau lúc huỷ**: rời bàn đúng lúc êm thì bản chưa vá cũng ra 0.
- **Chưa kiểm**: điện thoại và máy thật. Các bài của `*-2812b` không chạy lại, vì không tệp nào của chúng đổi.

### Vá chờ gói kế tiếp — AZ3 âm thanh sau khi rời Kho Báu Aztec (28/12, phiếu 04), sau bản build `661ff3822`

**Đã phát hành 29/12 trong `*-2912` (mục cuối tệp).** Go88 `443d3a6f4`, Hitclub `9dfb68d73` (chưa push).

- **Lỗi** (chat 53 thấy): rời bàn giữa ván thì game còn gọi `playSfx`, `stopSfx` qua manager đã huỷ và ném lỗi. Hẹn giờ ném lỗi thì engine gọi lại ở mỗi khung, nên một tiếng hụt thành hàng chục lỗi. Không chạm tiền, người chơi không thấy.
- **Vá**: ba hàm kiểm "ván này còn hiệu lực" hỏi manager có tồn tại không; nay hỏi `cc.isValid`, như bảng thắng của chính game (`T782/C6_AZTEC_WinPanel.ts:280`). `T783/C6_AZTEC_ReelGroupController.ts:306`, `:559` và `T783/C6_AZTEC_ReelMotorBase.ts:567` (Hitclub `T784`).
- **Đo trên Preview, mã nguồn thật** (`az-leave3.mjs` của làn: cho thác chạy liên tục rồi rời bàn): Hitclub trước vá 58 lỗi, sau vá 0 ở hai lượt, trong khi hẹn giờ vẫn nổ muộn 35 và 42 lần; Go88 sau vá 0, nổ muộn 40 lần.
- **Chơi bình thường không bị chặn**: bản sao của `go88-2812c` có thêm AZ3, `aztec-flow` với máy chủ thật 46 PASS, 0 FAIL.
- **Chưa vá**: `SpinController`, `WinAnimation`, `PopupResult` còn gọi âm thanh mà chỉ hỏi manager có tồn tại. Chưa thấy chỗ nào trong đó ném lỗi.
- Bản build thật: đã đo, xem mục `*-2912` ở cuối tệp. `e2e/genb-aztec-flow.mjs` không còn tha lỗi nào của client, nên bản trước AZ3 chạy bài này có thể đỏ.

### Vá chờ gói kế tiếp — hình tiếng Việt của bốn slot v3 (28/12, phiếu 04), sau bản build `661ff3822`

**Chủ duyệt 28/12, đã phát hành 29/12 trong `*-2912` (mục cuối tệp).** Go88 `8b1227687` + `def0d1e73`, Hitclub `c1a3fccdb` + `ddde7a18a` (chưa push), nằm sau AZ3.
Bốn game: Nhịp Điệu Sân Cỏ 631 (9710), Thỏ Ngố 632 (9697), Khủng Long 633 (9809), Sư Tử Hộ Vệ 634 (9775).

- **Người chơi thấy khác**: chữ nằm trong hình đổi sang tiếng Việt ở màn mở, nút, bảng miễn phí, thắng lớn, hũ, bảng luật, lịch sử, cài đặt. Hộp thông báo của 9809 và 9775 hiện đủ dấu.
- **Vá**: 41 tệp `.fire` và `.prefab` mỗi cổng (9697: 17, 9710: 11, 9775: 5, 9809: 8), chỉ đổi hình, phông, hoạt hình mà từng chỗ trỏ tới; không đổi mã. Hình lấy từ bộ tiếng Việt có sẵn trong gói của nhà làm game, khớp theo mã node của cảnh `g<game>-VI`.
  Bốn game ở hai cổng giống nhau từng tệp.
- **Thiếu của lượt đổi đầu, đã bù ở `def0d1e73` / `ddde7a18a`**, thấy khi mở từng bảng:
  - 9697, lịch sử cược và lịch sử hũ: hàng tiêu đề bị kéo giãn ra cả bảng. Khung tiếng Việt là hình chín mảnh, phải đặt `_type` 1 và `_sizeMode` 0.
  - 9697, nút quay: còn "HOLD FOR AUTO", "CLICK TO STOP"; nay "GIỮ ĐỂ TỰ QUAY", "BẤM ĐỂ DỪNG".
  - 9775, nút xác nhận mua và nút chi tiết ở lịch sử: hiện hình tiếng Anh trong khung hình đầu rồi mới đổi.

**Còn tiếng Anh vì bộ tiếng Việt không có hình đó** (giữ hình cũ, không chỗ nào trống). Ở cả bốn game: ký hiệu WILD, SCATTER và chữ JACKPOT trong hình nổ hũ.

| Game | Chỗ còn tiếng Anh |
|---|---|
| 9697 | "25 LINES" trên khung; tên trang luật FREE GAME, JACKPOT; nhãn FREE GAME, JACKPOT ở chi tiết cược |
| 9710 | Tên trang luật MASCOT WILDS, JACKPOT; nhãn FREE GAME, JACKPOT; tên linh vật MAPLE, ZAYU, CLUTCH |
| 9775 | Tên trang luật GIGABLOX, RE-SPINS, FREE GAME, JACKPOT; nhãn NORMAL, FREE GAME, JACKPOT |
| 9809 | Tên trang luật WILD; nhãn NORMAL, FREE GAME |

**Đã kiểm trên Preview hai cổng, không có máy chủ** (`vi-panels.mjs`, `vi-extra.mjs` của làn, ngoài repo): mở từng bảng có chữ, mọi trang luật, thắng lớn ba bậc, hũ, chụp rồi xem bằng mắt.

- Khoảng 235 ảnh mỗi cổng: 0 hình trống, 0 chữ thiếu trong phông, 0 lỗi. Trả phông cũ vào hộp thông báo thì phép kiểm báo "lacks áựàảấạ", gỡ một hình thì báo "no picture".
- Cỡ hình: cỡ ghi trong tệp khác cỡ của hình tiếng Việt ở khoảng 80 chỗ, nhưng lúc chạy hình tự lấy cỡ của nó. Đo lúc chạy, không kết luận từ con số trong tệp.
- **Có đủ trong gói**: trên hai bản `*-2812c`, 318 hình, phông, chất liệu, hoạt hình mà bộ tiếng Việt trỏ tới đều tải được theo mã và lên hình; một mã giả thêm vào thì bị báo thiếu.
- **Chưa kiểm**: điện thoại. Bản build và ván thật đã kiểm, xem mục `*-2912` ngay dưới.

### Vá V-TH-2 (TH6) — năm nút của Tam Hoa gọi nhầm lớp của Hắc Hồng (29/12, phiếu 04), sau bản build `661ff3822`

**Đã phát hành 29/12 trong `*-2912` (mục dưới).** Go88 `37bd32d67`, Hitclub `cd51cb7f3` (chưa push). 🔴 Trùng tên với V-TH-2 của gói Z (`0c346d0df`, lịch sử dài dần) nhưng là lỗi khác.

- **Lỗi**: cảnh và hai popup chép từ Hắc Hồng còn năm sự kiện mang mã lớp của Hắc Hồng, mà node đích chỉ có lớp của Tam Hoa, nên bấm không có gì xảy ra. Người chơi gặp ở hai nút lật trang của danh sách người chơi: chỉ xem được 24 người đầu.
- **Vá**: đổi `_componentId`, cùng dòng ở hai cổng, dưới `assets/subgames/dynastywheel/`:

| Tệp | Nút | Lớp mới |
|---|---|---|
| `_frompack/DW_PopupPlayerList.prefab:1440`, `:1499` | lật trang danh sách người chơi | `DWPopupPlayerList` |
| `_frompack/DW_PopupFAQRemote.prefab:1949`, `:2012` | lật trang bảng luật (đang ẩn, luật có một trang) | `DWPopupFAQRemote` |
| `DynastyWheel/TamHoa.fire:15966` | đóng khung chat (đang ẩn) | `DWChatController` |

- **Đã kiểm ở nguồn**: ba mã lớp tính lại từ uuid trong `.meta`; node đích có lớp mới, lớp mới có đúng hàm được gọi. Quét mọi nút của client trước và sau: đúng năm dòng biến mất, không dòng mới (Go88 167 còn 162, Hitclub 185 còn 180).
- **Không vá**: `contentLSC.prefab:1060` và `contentLshDW.prefab:2097`, nút ẩn của tính năng chết ([`HOP-DONG-TAM-HOA.md`](HOP-DONG-TAM-HOA.md) §12, TH5).

### Bản build `*-2912` — `*-2812c` cộng AZ3, hình tiếng Việt bốn slot v3, V-TH-2 (29/12, phiếu 04), ĐANG CHẠY

Chủ duyệt 29/12, lead phát hành Hitclub 09:15, Go88 09:17. Trang của mỗi cổng gọi đúng tệp mã và tệp cài đặt của bản; bảng kê của năm gói đổi trùng bản dựng từng byte.
Quay lui về `*-2812c`: Hitclub `178a4ebf2a0f188e`, Go88 `68e230e0814569c2`.

| Bản | Commit client | Mã bản | Tệp | Bảng băm |
|---|---|---|---|---|
| `_build/hitclub-2912` | `cd51cb7f3` | `97f08c7dcab3abef` | 12.628 | `2ca031c95b563ef98f6ab1bc0dc8ca36ab5087a93d45c29fa46a284ba4338136` |
| `_build/go88-2912` | `37bd32d67` | `7b702ff1411a8ba9` | 12.611 | `48b3b18a28c44fd198941eecd59c1b788cb1a72e4477c846a52ab1cb77f8f84b` |

- **Khác `*-2812c` chỗ nào**, hai cổng như nhau:
  - bốn gói `ktek_slotv3_*`: hơn 303 tệp. Danh sách tài nguyên không thêm, không bớt mã nào; Cocos chỉ gói lại theo hình mà cảnh trỏ tới;
  - gói `dynastywheel` (Tam Hoa): ba tệp và bảng kê của gói;
  - tệp mã `assets/main/index.js`: đúng hai module của AZ3; bốn tệp ghi tên theo nó đổi theo.
  - Engine và mọi tệp khác trùng byte.
- Bước đổi tên sáu hình chạy trước khi làm bảng băm; bảng băm tính lại lần hai trùng; chạy thử phát hành qua. Hai FAIL của phép kiểm sau build là hai mục đã biết.

**Chơi thử trên chính hai bản, máy chủ thật ở máy** (mã server main `fa7164b1f`, build lại trước khi chạy):

| Bài (`e2e/`) | Hitclub | Go88 |
|---|---|---|
| Đăng nhập, sảnh, tải lại trang, đăng nhập lại (`closed`) | 28 PASS | 28 PASS |
| Vào, ra, vào lại 621 (`reenter-flow`) | đạt | đạt |
| Tam Hoa 602 (`look-flow`): lật danh sách người chơi bằng nút của client | 10 PASS, `deadPageButtonsMended: 0` | 10 PASS, `deadPageButtonsMended: 0` |
| Kho Báu Aztec (`aztec-flow`), không tha `playSfx` | 46 PASS, 0 lỗi ném ra | 46 PASS, 0 lỗi ném ra |
| Khung trục còn quay sau khi rời bàn, 0 lỗi | 122 | 141 |
| Nhịp Điệu Sân Cỏ 631 (`pitchrhythm-flow`) | 29 PASS | 29 PASS |
| Thỏ Ngố 632 (`thongo-flow`) | 29 PASS | 29 PASS |
| Khủng Long 633 (`khunglong-flow`) | 40 PASS | 40 PASS |
| Sư Tử Hộ Vệ 634 (`guardianlions-flow`) | 32 PASS | 32 PASS |

- **Đối chứng**: trên `hitclub-2812c`, bài Tam Hoa phải tự nối 2 nút hỏng mới lật được trang.
- **Mở lại từng bảng của bốn slot trên bản build** (không máy chủ, 231 ảnh ở Hitclub, 236 ở Go88): cùng bộ hình như lượt Preview 28/12, 0 hình trống, 0 lỗi; 318 tài nguyên tiếng Việt đều tải được theo mã.
- **"Chi tiết cược" với ván thật**, một ván thường và một ván có vòng miễn phí, trang tổng kết và lưới quay, cả bốn game: mọi nhãn và số tiền hiện đủ.
  - 🔴 Bản trước `*-2812c` mất chữ ở đây: "Tổng kết" ra "Tng kt" (cả bốn game), "Chơi thường", "Game thường" ra "CHI THNG", "GAME THNG" (9697, 9710), vì phông của bản tiếng Anh không có dấu. Bản này hết, nhờ phông của bộ tiếng Việt.
    Mở bảng không có máy chủ thì các nhãn đó trống, nên lượt Preview không thấy.
  - 9775: mã phiên dài bị nút đóng che vài chữ. Bản tiếng Anh cũng vậy, của game, không vá.
- Mở game không tải nhiều tệp hơn bản cũ: 604, 490, 438, 446 tệp ở 9697, 9710, 9775, 9809, so với 624, 516, 488, 530 (Hitclub, hai lượt chụp gần giống nhau).
- `guardianlions-flow` đòi ít nhất 6 dòng ở lịch sử nổ hũ, trong khi client 634 xin mỗi trang 5 dòng (9697, 9710 xin 7), nên đỏ cả trên bản trước. Nay bài đòi đúng số dòng client xin.
- **Chưa kiểm**: điện thoại và máy thật. Các bài của những game khác không chạy lại, vì không tệp nào của chúng đổi.
