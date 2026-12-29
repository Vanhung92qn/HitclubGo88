# Thay đổi trên client Hitclub (repo `C:\Hitclubgo88\Client\hitclub`)

Quy tắc: `CLAUDE.md` §7, §9 — client được sửa cho hợp server mới, sửa ở **nguồn** rồi build lại; không sửa tay trong bản build.
Thứ người chơi **thấy** thì đề xuất trước. Khuôn: [`../go88/VA-CLIENT.md`](../go88/VA-CLIENT.md) — Hitclub là cùng client đời B, các vá
giống Go88; tệp này ghi chỗ Hitclub khác và dòng của Hitclub.

Mỗi mục: commit trong repo client · tệp:dòng · lý do · cách kiểm. Dòng dẫn là của commit ghi kèm; "gốc" là dòng của `a2227eca9`
(mã giống `2652deced` và `5cde3ad30`).

**Thư mục:** `H:\clients` chuyển về `C:\Hitclubgo88\Client` ngày 2026-12-25, tên thư mục con giữ nguyên (`_anh-preview`, `_build`…).
Các mục có ngày bên dưới giữ đường dẫn lúc viết.

**Sảnh do server phát — sửa bản sao trong Api, không sửa tệp client** (lead cổng chốt 15/12, bước C7b của làn Live đời B;
[`../THIET-KE-C5-DOI-B.md`](../THIET-KE-C5-DOI-B.md) §2.11). Hồ sơ `/ahit`, `/ahitdemo` phát `configLobby.lobbyInfo` và `sortLobby`; sảnh
dùng chúng THAY HẲN `_frompack/configLobby.json` và `configSortLobby.json` (LobbyViewController.ts:378-382, :577-581). Từ 17/12 sảnh
server phát là bản chép từ trang thật Hitclub ([`../THIET-KE-SANH-DOI-B.md`](../THIET-KE-SANH-DOI-B.md) §2): thư mục
`backend/src/Platform.Api/Dialects/SimmsJson/Lobby/` giữ `hitclub.capturedLobby.json` (bản thật) và `hitclub.configLobby.json` (sảnh đóng gói
của `7c84fc633`, ô của ta thay cho ô thật thiếu ảnh). Vá client nào thêm ảnh cho một ô thật ⇒ bỏ id đó khỏi `ArtMissing` ở
`SimmsJsonLobby.cs` và `GenerationBLobbyTests.cs`, chạy lại `tools/lobby_art_check.py`; vá đổi ô đóng gói ⇒ chép tệp mới, đổi sha256 ở hai
chỗ đó; ghi commit client nguồn. Chỉ sửa tệp client thì người chơi không thấy gì.
- **C7b-(c)**, đã phát hành 26/12 trong gói X (đoạn dưới là đặc tả lúc chờ gói): ô mặc định có tên như Go88 — frame `iconDefault` trong atlas sảnh `_atlas/Hit_IconGame.plist`
  (hôm nay không có), hàm `addIconDefault` (Go88 LobbyViewController.ts:638-660) gọi khi atlas thiếu frame (Hitclub hôm nay để sprite
  trống, :400-403), và `commonFont` cho tên ô. Hôm nay server phát 5 ô C5 có ảnh (320, 324, 328, 322, 435). Bên server: hằng
  `HitclubReleaseDrawsDefaultTile` trong `SimmsJsonLobby.cs` thành true ⇒ thêm ba ô: 321 về đúng chỗ của bản thật, 327 và 323 vào cuối
  tab `live` (từ 17/12, `../THIET-KE-SANH-DOI-B.md` §2.3). Đổi hằng đó CHỈ trong commit đi cùng
  đợt chủ phát hành bản build mang vá (lead cổng 15/12): bản đang chạy sẽ vẽ ba ô thành ô trống mà vẫn nhấn được.
  - Vá C7b-(c) là commit `e2f08bed6`, vào bản build `7800956ec` (gói X, 17/12, mục cuối tệp). Hằng server lật thành true trong một commit
    riêng trên nhánh `client/goi-x` (17/12); lead gốc gộp commit đó cùng bản build này khi chủ duyệt phát hành, không trước. Từ X1, ô 321 có
    frame thật trong atlas của chính bản đó.

**Client**: repo `C:\Hitclubgo88\Client\hitclub` (clone của `H:\out\hitclub_PROJECT`, nhánh `cocos-2.4`), nhánh `portal/hitclub-m1`, tách từ
`portal/hitclub` @ `a2227eca9`. `a2227eca9` là commit tài liệu bàn giao của bản tham chiếu sạch b24k; so với mã cuối `5cde3ad30` chỉ đổi
6 tệp trong `_TAI_LIEU/`. Build như Go88: Cocos Creator 2.4.15 chính hãng, engine tuỳ biến `engine-patch/2.4.15-a5786-nhan213.patch`.
Bản build tham chiếu b24k: bảng `sha256_b24k.txt` của đội dịch ngược, 12.320 dòng, băm của bảng `f694063ed0d4…`.
- Nhánh vá dời từ `2652deced` sang `a2227eca9` ngày 12/12 (rebase; 0 tệp mã đổi, các vá áp không va).
- Clone đang sparse: chỉ có mã, vỏ, `packages/`, `settings/`, tài liệu. Tắt sparse trước khi mở editor.
- Tài liệu bàn giao trong repo client (`_TAI_LIEU/ban_giao/` 01, 03, 04 và `engine-patch/README`) ghi thêm phần nhánh này đã đổi:
  commit `6ee4c0f5c` (như Go88 `15e017d08`).

Hợp đồng profile và appConfig dùng chung với Go88: [`../go88/HOP-DONG-DANG-NHAP.md`](../go88/HOP-DONG-DANG-NHAP.md) mục 1.5, 1.6;
Hitclub khác ở mục 7 (profile `/ahit`). Comment trong `T256/loadConfigAsync.js` và `T287/loadModuleConfigAsync.ts` dẫn tệp đó.

Bí mật của chủ cũ (passphrase profile, site key reCAPTCHA, token Google Search Console) chỉ ghi vị trí, không chép giá trị.

## Mốc 1 — chạy trên tên miền của ta tới màn đăng nhập (2026-12-13, bản build `d647d3f42`)

**Trạng thái: ĐÃ BUILD, ĐÃ KIỂM TRÊN TRÌNH DUYỆT (máy làn, dưới đúng CSP cổng), ĐÃ GIAO lead cổng; ĐÃ PHÁT HÀNH 13/12 (chủ duyệt),
bản `3935469580c53d0f`.** Kiểm sau phát hành: `docs/NHAT-KY.md`, mục 2026-12-13 "phát hành client lần đầu".
- Commit giao: `d647d3f42d4958626add653a1917cd357e6da731` trên `portal/hitclub-m1`. Lần build không dời meta nào, nên cây của
  commit này đúng là cây editor đã build (khác Go88, không cần commit xoá meta sau build).
- Bảng băm `build/sha256.txt` (12 323 tệp): `e74f4d35a2f4fdd6d72e54da1450812595d654afb790eae81aa40c9e0521283c`. Lệnh, chạy trong
  `build/web-mobile`: `find . -type f -print0 | LC_ALL=C sort -z | xargs -0 sha256sum -b > ../sha256.txt && sha256sum ../sha256.txt`.
- Bản này có vá 11 ⇒ nút OK đăng nhập không mang lỗi `fb2` của bản Go88 `41bdc9a86`.
- Cột "Kiểm" ghi phép kiểm tĩnh, kết quả Preview, và kết quả trình duyệt trên bản build. Chi tiết ở mục "Kết quả build và trình duyệt".
- Nhịp làm từ nay (chủ chốt 13/12): sửa, thử cục bộ bằng Preview của editor, gom nhiều vá rồi mới build một lần.

| # | Commit | Tệp | Thay đổi | Lý do | Kiểm |
|---|---|---|---|---|---|
| 1 | `ffec19c21` | `assets/scripts/T672/`: `CallSec`, `CallSec2`, `CallSec3`, `CheckSecurity`, `HandleError`, `HandleError2`, `HandleError3`, `SecFuncs`, `SecFuncs2`, `SecFuncs3`, `SecRequest`, `SecRequest2`, `SecRequest3`; `T673/`: `EnumDefination`, `EventHandlerV2`, `GDataUtils`, `HandleErrorV2`, `RequestSecV2`, `RequestSecV2Interval` (tệp `.ts`) | Như Go88 #1; tệp đã vá chép từ Go88, chỉ đổi đường dẫn nhật ký | Như Go88 #1. 17/19 tệp gốc trùng từng byte với Go88. `CheckSecurity` (dòng 16) và `RequestSecV2Interval` (dòng 36) chỉ khác mảng đã mã hoá; không giải. Gắn vào cùng 12 tệp như Go88; khác đường: `resources/NapRut/PopupNap`, `PopupRut` (Go88 `resources/TX/…`) | Tĩnh, đã làm: không `.meta` nào đổi. Đếm theo uuid (cả dạng nén) ra đúng 12 tệp gắn, có đối chứng dương. Không có import hay tra chuỗi từ ngoài họ T672/T673 |
| 2 | `a15279d92` | `T583/appConfig.js`, `appConfig-debug.js`; `T256/loadConfigAsync.js:33`; `T287/loadModuleConfigAsync.ts:26`; vỏ: mới `app-config.json`, xoá `config-enc-v2.json`; `packages/giu-vo-goc/vo-goc.json` | Như Go88 #2. Gốc hai bên trùng từng byte; sáu tệp kết quả trùng từng byte bản đã vá của Go88 | Như Go88 #2 | Tĩnh, đã làm: `cmp` sáu tệp với Go88 `fe4bbfc2d`: trùng |
| 3 | `ecfcce38d` | `T024/FirebaseAnalytics.ts:23-31` (`init`); xoá `assets/Ext/firebase2.js` + `.meta`; `T606/GameConfigManager.ts:758-759` (gốc 759-766); `T592/LoadingScene.ts:637-638` (gốc 637-643); `T592/LoadingSceneWebcc.ts:287-288` (gốc 287-293); `T024/ReCaptchaManager2.ts:20-22` | Như Go88 #3. Khối POST `collect_url` của GCM thay bằng comment; tên biến rút gọn khác Go88 (`C`, `E`) nên vá Go88 không áp nguyên được | Như Go88 #3. `isTrackingIOS = true` (dòng 12) chỉ dùng cho Firebase iOS, không chạy trên web | Tĩnh, đã làm: uuid `firebase2.js` (trùng uuid Go88) có 0 tham chiếu; cùng phép đếm thấy uuid `CallSec` ở 2 tệp (đối chứng dương). Chỉ `FirebaseAnalytics.ts` đọc `firebase`. Biến của ba khối đã bỏ: 0 tên chưa khai báo (TS 2304; phép này có đột biến ở Go88). Biên dịch TS 0 lỗi. 🔴 **Vá này có lỗi**: `firebase2.js` là thư viện mạng `fb2`, không phải SDK Firebase; phép quét chỉ tìm `firebase` nên bỏ sót. Sửa ở vá 11, trước lần build đầu ⇒ bản build Hitclub không mang lỗi này |
| 3b | `b6b4ca947` | `T606/GameConfigObject.ts:8-12` (gốc 8-10); `T606/GameConfigManager.ts:386-388` (gốc 386), `:531-533` (gốc 529) | `urlAPIGetAllGames`, `urlAPIEditFavorite`, `urlAPITrackingGame`, `urlSocketLiveGames`, `loginURL`, `registerURL` mặc định thành `""`, như Go88 | Riêng Hitclub ([`README.md`](README.md) mục 6): mặc định là host staging của chủ cũ. Profile ghi đè khi có khoá (`user.login_url`, `user.register_url`, `configLivestream.urlSocketLiveGames`, `favoriteGameConfig.*`); thiếu khoá thì client gọi bên thứ ba | Tĩnh, đã làm: biên dịch TS 0 lỗi; hai tệp không còn `stgame.win`, `sgame.tv` |
| 3c | `c05daabee` | `T606/GameConfigManager.ts:222-224` (gốc 222-223), `:259-260` (gốc 258), `:347-348` (gốc 345) | `numberGameApi`, `numberGameSocket`, `urlLode`, `urlQRCode` mặc định thành `""`, như Go88 | Riêng Hitclub: host bên thứ ba. `T645/NumberGameController.ts:298-299` và `T590/LodeRequestHander.ts:37` lấy giá trị này vô điều kiện ⇒ thiếu khoá profile thì mặc định quyết host. `urlQRCode` không ai đọc | Tĩnh, đã làm: biên dịch TS 0 lỗi; tập host trong mã bằng Go88, trừ hai mục ở "Ghi nhận" (lệnh đo ở cuối tệp) |
| 4 | `1c4a666dc` | `T024/ProfilerService.ts`: cùng dòng với Go88 #4 (`:18`, `:48-76`, `:148-167`, `:168-174`; gốc cũng cùng dòng); `T606/GameConfigManager.ts:91-92` `profileUrl` `"/ahit"` (gốc 91: URL của chủ cũ, đoạn cuối `ahit`) | Như Go88 #4: profile luôn là `GET location.origin + "/ahit"`; lớp phủ demo `/ahitdemo` | Như Go88 #4 | Tĩnh, đã làm: dựng bằng hợp nhất ba chiều (gốc Go88 → Go88 đã vá, áp lên gốc Hitclub); che chuỗi thì giống hệt bản Go88 đã vá, trừ đường dẫn nhật ký. Không còn `githubusercontent`, `readConfig`, `MIDIService`, `.ref`. Ba hàm bỏ đi không được tệp nào khác gọi. Biên dịch TS 0 lỗi |
| 5 | `6817e71e3` | `build-templates/web-mobile/index.html`. Gốc: 8 canonical, 9 `google-site-verification`, 62-63 script (comment), 64-65 CDN, 66-67 reCAPTCHA, 72-92 khối có `onClick` (comment), 93 `oncontextmenu`, 112-115 khối "mạng yếu" (comment), 133 howler (comment), 136 `wasm_exec.js`, 138-226 script nội tuyến. Mới: `lib/boot.js`, `lib/boot-start.js`, `lib/polyfill.min.js`, `lib/swipe-up.js` + 2 tệp giấy phép. Xoá `wasm/` | Như Go88 #5, sửa trên `index.html` của Hitclub (khác Go88). `boot.js` không có `canvas.ontouchstart`: gốc Hitclub để nó trong comment. Tiêu đề, chữ, ảnh giữ nguyên | Như Go88 #5. Thêm: thẻ `google-site-verification` cho chủ cũ nhận tên miền của ta trong Google Search Console. `wasm/` trùng từng byte Go88; `dkm` vẫn được đọc ở `T619/PopupDangNhap.ts:439` | Tĩnh, đã làm: 0 `<script>` nội tuyến, 0 `\son[a-z]+=`; 8 thẻ script, cùng thứ tự Go88; mọi `src`/`href` cùng origin. `node --check` 4 tệp `lib/` đạt. 0 CR, 0 BOM |
| 6 | `5715afd5b` | `T606/GameHTTPManager.ts:307-324` (`onXHRBinaryReady`; gốc 307-314) | Như Go88 #6; vá Go88 áp nguyên | Như Go88 #6 | Tĩnh, đã làm: biên dịch TS 0 lỗi. Như Go88, `getHTTPBinary` có đúng hai chỗ gọi (`ProfilerService.ts:78`, `:152`) và `onXHRBinaryReady` chỉ được gọi ở GHM:393 |
| 7 | `bba0a25d4` | 21 tệp `.meta` mồ côi dưới `assets/`, xoá trọn chuỗi một lần. 11 meta tệp: `Sprites/_14`, `Sprites/_20`, `Sticker/stickerSet1.png_frames`, `stickerSet2.png_frames`, `c6-resources/avarta.png_frames`, `c6-resources/avatars/102/avatar.png_frames`, `103/avatar.png_frames`, `c6-resources/c6-aztec/spine/ui/ui.png_frames`, `ui2.png_frames`, `ui3.png_frames`, `c6-resources/c6-aztec/textures/ui/hud_static.png_frames`. Rồi 10 meta thư mục theo tầng: `Sticker`, `avatars/102`, `103`, `spine/ui`, `textures/ui`; `c6-resources/avatars`, `c6-aztec/spine`, `c6-aztec/textures`; `c6-resources/c6-aztec`; `c6-resources` | Như Go88 #7, nhưng làm trước lần mở editor đầu tiên. Hitclub không có `MergeBrand` | Như Go88 #7. Ở Go88, editor dời thêm một tầng mỗi lần mở; Hitclub xoá cả chuỗi để mọi lần mở và build đều thấy cây sạch | Bộ quét theo git (lặp tới điểm dừng) dự đoán đúng chuỗi này từ `e62ccff6c`; trên `bba0a25d4` ra 0 vòng. Phiên GUI (nhập library, Preview) có 0 dòng "Backup unused meta file", và sau phiên cây git chỉ bẩn đúng ô `start-scene` (đổi tạm cho Preview) |
| 8 | `bf58dc6b9` | `T256/loadConfigAsync.js:133-134, 141-142` (gốc 148, 155; từ vá 9 là 136-137, 144-145); `T287/loadModuleConfigAsync.ts:11-12, 16-17` (gốc 11, 15) | Như Go88 #8: 4 ô `dsn` thành `""` | Như Go88 #8. Gốc hai tệp trùng từng byte Go88 (mục 2) ⇒ cùng DSN, cùng dòng | Tĩnh, đã làm: biên dịch TS 0 lỗi, `node --check` đạt; `sentry.io` có 0 lần trong `assets/*.ts`, `*.js` |
| 9 | `c1a8636df` | `T256/loadConfigAsync.js:85-96` (`var u`; gốc 100-108) | Như Go88 #9 | Như Go88 #9: hồi quy của vá 2 (Preview Go88 bắt được). Tệp gốc trùng Go88 ⇒ cùng lỗi | Tĩnh, đã làm: `cmp` hai tệp `T256`, `T287` với Go88 `af0f616d7`: trùng, trừ đường dẫn nhật ký trong comment |
| 10 | `e62ccff6c` | `T607/RMCLocalizeConfig.ts:3-6` | Như Go88 #10: `urlCSV` mặc định `""` | Như Go88 #10. Ở Hitclub, `LocalizeManager.fetchRemoteLanguageData` được gọi lúc khởi động ở `LoadingScene.ts:826` | Tĩnh, đã làm: `web.hit.club` có 0 lần trong `assets/*.ts`, `*.js` (ở `a2227eca9` có 1 lần, chính ở tệp này). Preview: 0 yêu cầu tới `web.hit.club`, `hitclub.fun`, `sgame` |
| 11 | `d647d3f42` | `T619/PopupDangNhap.ts:482-483`, `:704-707`; `T606/GameHTTPManager.ts:178-179`; `T714/TaGameHTTPManager.ts:186-187`; `T606/GameConfigManager.ts:1305-1306`, `:1346-1349` (`unlockVLogFromGesture`) | Ba chỗ `fb2.getXMLHttpRequest()` thành `cc.loader.getXMLHttpRequest()`. Lệnh đăng nhập giữ hai điều `fb2` từng làm: `Content-Type: application/json` ([`../go88/HOP-DONG-DANG-NHAP.md`](../go88/HOP-DONG-DANG-NHAP.md) mục 2.1) và quá hạn 5 s. Khối `firebaseConfig.saConfig` và `unlockVLogFromGesture` kiểm `typeof fb2` trước khi dùng | **Sửa lỗi của vá 3**: `firebase2.js` là thư viện mạng `fb2` của chủ cũ, không phải SDK Firebase (mục "Lỗi của vá 3" của [`../go88/VA-CLIENT.md`](../go88/VA-CLIENT.md); Hitclub cùng mã). Thiếu vá này, nút OK đăng nhập ném `fb2 is not defined`. Lead cổng duyệt 13/12: vá trước lần build đầu. Hitclub có thêm `unlockVLogFromGesture`, chỉ gọi từ cử chỉ của tài khoản `TESTER` (`T609/PopupSetting.ts:121-133`) | Tĩnh, đã làm: biên dịch TS 4 tệp 0 lỗi, không CR, không BOM. `git grep -w fb2`: mọi chỗ dùng còn lại đều có kiểm `typeof fb2`. Preview (`/ahit`, `window.dkm = ""` thay `lib/boot.js:6`, vì Preview không nạp vỏ): bấm OK ⇒ đúng một `POST /api/user/login` cùng host, thân 274 byte, `Content-Type: application/json`, quá hạn 5000 ms, 404; không `ReferenceError`; nút OK bật lại. Gọi thử `sendPostHttpRequestUseFb` (đường của `LoyaltyService:92`, `RutNganH:281`): có session thì gửi `X-TOKEN` và `Content-Type: application/json`; 404 ⇒ hàm lỗi chạy, 0 lỗi trang. Bản build (có vỏ, không cần `dkm` giả): như Preview, ở cả `127.0.0.1` và IP LAN; URL đăng nhập theo origin của trang |

### Kết quả build và trình duyệt (bản build `d647d3f42`, 2026-12-13)

Build bằng dòng lệnh, Cocos Creator 2.4.15 chính hãng: `platform=web-mobile;debug=false;md5Cache=true`, 02:11:47–03:46:15, exit 0.
Trước build: không editor nào đang chạy, cây sạch, `temp/` đã xoá; khoá `editor-build` của văn phòng chung do làn giữ suốt phiên GUI và build.
Kiểm sau build (bộ kiểm của làn, như Go88):
- `builtin-extensions`: thư mục `2.*` không có tệp nào, không có extension cấm; trước và sau build như nhau. `~/.CocosCreator/packages` chỉ có `im-plugin`.
- Nhật ký editor: 1 037 dòng; "Generating html" đúng 1 lần; 0 dòng `error` ngoài hai dòng đã biết, 0 dòng `failed` ngoài dòng máy chủ đăng nhập đã biết. Đã nạp 58 gói, gồm `im-plugin`, `build-heap`, `giu-vo-goc`.
- 0 dòng "Backup unused meta file"; HEAD không đổi; cây vẫn sạch sau build (vá 7 đã xoá trọn chuỗi meta).
- Đầu ra 12 323 tệp, 0 dấu `RB_INIT` / `rbInitialization` / `RB1003`.
  - `index.html`: không script nội tuyến, không thuộc tính `on*`; 8 `script src` đều có tệp.
  - Mỗi tệp khởi động băm có đúng một bản, không còn tên chưa băm. `app-config.json` ở gốc, không băm tên.
  - Không có `config-enc-v2.json`, không wasm, không có tệp profile `ahit` (cổng phục vụ profile; chuỗi `"/ahit"` của vá 4 vẫn ở bundle main).
- So bảng băm với bản build tham chiếu b24k (`sha256_b24k.txt` của đội dịch ngược):
  - 12 311 tệp trùng; khác: `index.html`.
  - Chỉ ở bản ta (11): `app-config.json`, config/index của bundle main, 6 tệp `lib/*`, `main`, `settings`.
  - Chỉ ở b24k (8): config/index bundle main, `config-enc-v2.json`, `main.*.js`, `src/assets/Ext/firebase2.*.js`, `settings.*.js`, `wasm/main.wasm`, `wasm/wasm_exec.js`.
  - Engine (`cocos2d-js-min.46407.js`) trùng từng byte với b24k (Go88 khác b24d ở một module, xem mục cùng tên của Go88).
  - Mọi bundle con trùng từng byte: các vá chỉ chạm script của bundle main.

Trình duyệt (Chrome qua CDP). Máy chủ tĩnh của làn phục vụ `build/web-mobile` với đúng CSP, `nosniff` và Referrer-Policy của
`deploy/portal/Caddyfile:37`. Profile `/ahit` là bản cục bộ cùng khoá với profile tạm của cổng.
- 3 lượt ≥ 65 s, hai ở `127.0.0.1` và một ở IP LAN, mỗi lượt một ngữ cảnh trình duyệt mới. Kết quả: scene `Login`, có bốn nút
  (Đăng ký, Đăng nhập, Tải app, Hỗ trợ); 0 vi phạm CSP, 0 lỗi trang, 0 promise bị từ chối, 0 WebSocket.
- 193/193 tài nguyên cùng origin. Nhật ký máy chủ chỉ thấy host của trang. `app-config.json` và `/ahit` trả 200; `dkm` là chuỗi (vỏ đã nạp).
- `Sentry`, `firebase`, `grecaptcha`, `fb2` đều không có.
- Yêu cầu không 200: `POST /api/user/auth` 404 (backend chưa có), `POST /api/user/login` 404 (lượt bấm OK).
- Console: chỉ có `SKIPPED Trying to set empty mapping` (client tự ghi khi profile không có khoá `mapping`, như Go88) và hai dòng 404 trên.
- Nút ĐĂNG NHẬP mở popup; điền tài khoản thử rồi bấm OK, ở cả `127.0.0.1` và IP LAN:
  - đúng một `POST <origin>/api/user/login`, thân 274 byte, `Content-Type: application/json`, quá hạn 5000 ms, 404;
  - không ném lỗi, 0 lỗi trang; nút OK bật lại.

### Thư viện chép vào vỏ

`lib/polyfill.min.js`, `lib/swipe-up.js` và hai tệp giấy phép trùng từng byte bản của Go88: nguồn, `integrity`, `sha256` ở bảng
[`../go88/VA-CLIENT.md`](../go88/VA-CLIENT.md) mục "Thư viện chép vào vỏ" (đã đo lại `sha256` trên bản Hitclub: khớp).

### Vỏ Hitclub so với vỏ Go88 (`build-templates/web-mobile`)

So `e62ccff6c` với Go88 `e90d121e5`, theo mã băm git từng tệp: 14 tệp trùng, 8 tệp cùng tên khác nội dung, 7 tệp chỉ Go88 có, 6 tệp
chỉ Hitclub có. Lead cổng chốt 13/12: chỗ khác không gây hỏng thì giữ nguyên và ghi lại ở đây.

| Tệp | Khác thế nào |
|---|---|
| `index.html` | Vỏ gốc của mỗi cổng (Go88 90 dòng, Hitclub 109 dòng). Vá 5 sửa trên bản của từng cổng |
| `style-mobile.css` | Go88 889 dòng, Hitclub 847 dòng. Hitclub trỏ `splash/…` và hai tệp không có trong vỏ (mục dưới) |
| `main.js` | Khác 9 dòng: bản Hitclub không có vài phép kiểm `null` mà Go88 có |
| `lib/boot.js` | Hitclub không có `canvas.ontouchstart` (vỏ gốc Hitclub để nó trong comment) |
| `lib/boot-start.js`, `fsc/cmn.js` | Chỉ khác comment |
| `favicon.png`, `fonts/SVN-Franko.ttf` | Tài nguyên thương hiệu của từng cổng |
| Ảnh splash | Go88 ở `img/`, Hitclub ở `splash/`: `3dots.jpg`, `addtohome.png`, `banhd.png`, `bansd.png`, `loading_bar.png` trùng từng byte; `splash.png` khác (thương hiệu) |
| `fonts/MyriadPro-Bold.ttf` | Chỉ Go88 có. `style-mobile.css` của Hitclub vẫn trỏ tới nó ⇒ 404 cùng origin có từ gốc |

### Ghi nhận, không sửa

Các mục "Ghi nhận, không sửa" của Go88 áp cho Hitclub: cùng mã, số dòng có thể lệch. Thêm:
- **`T606/GameConfigManager.ts`** `taiApp` (`https://gamego88.club/`, gốc 139): link "tải app" người chơi bấm; profile ghi đè bằng
  `app_info.download_url`. Là dấu vết thương hiệu khác ([`README.md`](README.md) mục 6) ⇒ đổi thương hiệu để cuối (kế hoạch câu 6).
- **`T606/GameConfigManager.ts`** `currDomain` (gốc 342): Go88 cũng có mặc định của chủ cũ; trên trình duyệt bị ghi đè bằng URL trang
  (gốc 538).
- **`T024/ProfilerService.ts:102-107`** (`_transformDevUrl`, cả Go88): dựng `new URL(_profileUrl)`. Với `_profileUrl` tương đối, nó
  ném lỗi; `try` của `_tryPatchingConfigAndComplete` bắt ⇒ bỏ qua vá cấu hình dev, client đi tiếp với profile chưa vá. Bản gốc tải
  `cf<x>.csv` từ host profile. Nhánh này chỉ chạy trên host dev hoặc đường `/pre/`.
- **Khoá profile chỉ Hitclub đọc** (`configTeleOTPReward`, `urlTemplate`, `lockGameConfig`…;
  [`../go88/HOP-DONG-DANG-NHAP.md`](../go88/HOP-DONG-DANG-NHAP.md) mục 7): các lời gọi theo URL trong profile (`T624/RewardTeleOTPManager.ts`,
  WebView `homeUrl + urlTemplate` của `CommonPrefabsManager`) chỉ chạy khi profile có khoá đó.
- **Chữ đa ngôn ngữ của `LocalizeManager` rỗng ở Hitclub** (thấy ở Preview 14/12, chưa xử lý; theo lời chủ "hitclub không có thì kệ",
  lead cổng bảo không đào):
  - Ô số trang của popup lịch sử cược ghi ": 1"; Go88 ghi "Trang: 1". Cùng mã ở hai client: `T075/SlotLSCView.ts:131` ghép
    `LocalizeManager.getInstance().GetKeyValue("Page") + ": " + page`. Đã vá ở gói Y (TR-1, 27/12).
  - `T110/LocalizeManager.ts:26` đọc bảng chữ từ tệp CSV gắn vào component. `GetKeyValue` (`:69-80`) trả "" khi không thấy khoá.
  - Go88 có `assets/_frompack/LocalizeAll.csv` (dòng 12: `Page,…,Trang,Page,…`), gắn vào `LocalizeManager` trong `assets/Login/Login.fire`.
    Repo Hitclub không có tệp CSV nào chứa khoá `Page`, và `Login.fire` của Hitclub không gắn tệp chữ đó.
  - Nên mọi chữ đi qua `GetKeyValue` ở Hitclub có thể ra rỗng. Chưa rõ bản gốc Hitclub như vậy hay đục thiếu.
- **Vỏ, 404 cùng origin có từ gốc**: `style-mobile.css:482` (`splash/thanh_loading1.png`), `:505` (`fonts/MyriadPro-Bold.ttf`),
  `fsc/cmn.js:683`, `:767` (`/images/rect_Panel.png`, `/images/rect_Scoll.png`). Các tệp này không có trong vỏ gốc. Không ra ngoài
  origin; không phải lỗi của vá.

## Bản build `a4589828e` — gom các vá chờ gói (2026-12-14)

Chủ ra lệnh 13/12: build Hitclub trước, Go88 dồn sang lần build sau. Bản này gom mọi vá của mục "Các vá trong bản build này" dưới đây:
vá 12, vá 13, 3 vá Trên Dưới, V14, V15, V17. Vá 11 đã có từ `d647d3f42`.
- Lead cổng xác nhận 13/12: không làn nào còn vá client Hitclub chưa gộp. Kho của đội dịch ngược không có commit mới nào chưa vào nhánh.
- Không thêm `IPMaster1` vào `app-config.json`: cổng chưa có `/ws/banca`, để Pha 3 (lead cổng chốt 13/12). Vì vậy Bắn Cá vẫn chưa có máy
  chủ để nối.
- **ĐÃ PHÁT HÀNH 14/12 (chủ duyệt trực tiếp ở phiên cổng), bản `a95a3b6ad0850618`**, thay bản `3935469580c53d0f`. Lead cổng chạy
  thử khô trước (ĐẠT). Kiểm sau phát hành: `docs/NHAT-KY.md`, mục 2026-12-14 "phát hành client Hitclub `a95a3b6ad0850618`".

### Kết quả build và trình duyệt (bản build `a4589828e`, 2026-12-14)

Build bằng dòng lệnh như bản trước (`platform=web-mobile;debug=false;md5Cache=true`), 22:53:09–00:15:09, exit 0. Kiểm trước build
đạt hết: editor chính hãng (không `repack.json`), cây sạch, `temp/` đã xoá. Khoá `editor-build` của văn phòng chung do làn giữ.
- Kiểm sau build đạt như bản trước:
  - builtin-extensions không đổi;
  - nhật ký 1 037 dòng, "Generating html" đúng 1 lần, 0 dòng `error` / `failed` ngoài các dòng đã biết, 58 gói;
  - 0 dòng "Backup unused meta file", HEAD không đổi, cây sạch;
  - 12 323 tệp, 0 dấu `RB_INIT` / `rbInitialization` / `RB1003`;
  - `index.html` không script nội tuyến, 8 `script src` đều có tệp;
  - `app-config.json` ở gốc, không có `IPMaster1`.
- Bảng băm. Lệnh: `cd build/web-mobile && find . -type f -print0 | LC_ALL=C sort -z | xargs -0 sha256sum -b > ../sha256.txt && sha256sum ../sha256.txt`
  ⇒ `1191f26b530fabbad8876c0be245cccd03c54dc9a43b00836e2c777f2082adee`.
- `build-info.json`: commit `a4589828e03ff884bc5aeede1fd1876cf9d5e499`, `dirty` false, `platformCommit` `30dc6307…`,
  `enginePatchSha256` `f47e884b2957…` (như bản trước), `sha256Table` như trên.
- So với bản phát hành `d647d3f42` (bảng `e74f4d35…`): 12 314 tệp trùng từng byte, 17 tệp khác, đúng các chỗ có vá.
  - Khác nội dung: `index.html` (trỏ tên băm mới).
  - Đổi tên băm (8 cũ, 8 mới): config và index của bundle `main` (vá 13, Trên Dưới, V14, V15), `lieng` (vá 12), `ktek_fish_1999` (V17),
    cùng `main.*.js` và `src/settings.*.js`.
  - Engine và mọi bundle khác trùng từng byte.

Trình duyệt dưới CSP cổng: máy chủ tĩnh của làn, CSP như `deploy/portal/Caddyfile:37`, mỗi lượt một ngữ cảnh mới.
- `127.0.0.1` và IP LAN, mỗi lượt:
  - scene `Login` sau 26 s;
  - 0 vi phạm CSP, 0 lỗi trang, 0 promise bị từ chối, 0 WebSocket;
  - 193/193 tài nguyên cùng origin; yêu cầu không 200 duy nhất là `POST /api/user/auth` 404 (máy thử không có backend).
- Các vá chạy đúng trong bản build, bằng cùng kịch bản như Preview (đọc module bằng `window.__require`):
  - V14 với XHR giả: Volta đúng một `GET /volta/setting?agentId=1`, Sportsbook đúng một `GET https://gali.sb21.net/setting?agentId=1`.
    Không gọi GitHub, không đọc URL cũ lưu sẵn.
  - V14 với XHR thật (CSP sạch):
    - Volta tới máy chủ của trang (404), 0 vi phạm CSP, rồi hiện popup lỗi.
    - Sportsbook bị `connect-src` chặn trước khi ra mạng, rồi hiện popup lỗi; Sportsbook tự ghi "init domains fail"
      (`T712/SbConfigManager.ts:175`). Tới plan Sportsbook, Sportsbook trên cổng chỉ ra popup lỗi.
  - V15: hỏi `vgmn_110`, `&jwt=` theo cờ của Tài Xỉu. V16 (gốc Hitclub): callback chạy với gid đã vào socket.
  - V17: `/ws/banca` ⇒ `ws://127.0.0.1:8093/ws/banca`; URL tuyệt đối và `//…` giữ nguyên. Không có `IPMaster1` thì host là `undefined`, như
    bản trước (Pha 3).
  - Trên Dưới, cả ba vá:
    - 1500 không có `ss` ⇒ về màn đầu;
    - khôi phục ⇒ `mCurrentBet` 10.000, sau 1503 nhãn giữa "10,000";
    - 1 listener khi cửa sổ mở, 0 sau destroy.
    - Bản build không có bộ đếm lệnh gửi, như lượt đo trên bản cũ.
- Bảng băm kiểm lại sau các lượt trình duyệt: không đổi.

### Các vá trong bản build này (chờ gói tới 14/12)

- **Trên Dưới, 3 vá**: như mục "Các vá trong bản build này" của [`../go88/VA-CLIENT.md`](../go88/VA-CLIENT.md) (lead cổng giao 13/12, duyệt kết quả
  13/12, kể cả chỗ khác plan ở vá 2: chỉ `CaoThapGame` nghe).
  - Mỗi vá một commit trên `portal/hitclub-m1`: `d52eeb7cc`, `b56453cb9`, `cde6348d4`. Cùng tệp `T088/CaoThapGame.ts` và cùng dòng sau vá
    như Go88; khác vá Go88 đúng một chỗ: đường dẫn VA trong comment. Khuôn Keno ở Hitclub: `T126/KenoController.ts:172, 1070-1074`.
  - Lỗi trước vá đo trên chính bản build Hitclub `d647d3f42`, bằng cùng kịch bản bơm khung như Go88: cả ba lỗi hiện.
  - Preview Hitclub (đã vá) ra đúng như Go88. 1500 không `ss` ⇒ về màn đầu, PLAY hiện. Khôi phục ⇒ `mCurrentBet` 10.000, sau 1503
    nhãn giữa "10,000". 1 listener: gửi đúng một 1500 khi cửa sổ mở, 0 khi node tắt, 0 sau destroy. 0 lỗi; mọi yêu cầu cùng host.
  - Biên dịch TS 0 lỗi; không CR, không BOM. Bảng sha256 của bản build kiểm lại sau lượt đọc: không đổi. Đi cùng lần build gộp kế.
- **Vá 12 — nhãn Q-K-A ở Liêng**: như vá 12 trong mục "Các vá trong bản build này" của [`../go88/VA-CLIENT.md`](../go88/VA-CLIENT.md) (lead cổng giao
  13/12; bản build mốc 1 không cần vá này). Ở Hitclub cùng tệp, cùng thư mục và cùng dòng: `subgames/lieng/scripts/T585/LiengController.ts:737-768`,
  `T604/GameCardSprite.ts:131-141`. Hai tệp chỉ khác Go88 ở đường import (`T640`, `T642`, `T643`, `T772` thay cho `T639`, `T641`,
  `T642`, `T771`); `enum GAME` ở `T643/MessageCardGameHandler.ts` mang cùng giá trị với Go88 `T642`. Vì vậy máy đo chạy không cần
  `--sprite`, `--controller`.
  - Commit `70e2259ad` trên `portal/hitclub-m1`, sau commit giao `d647d3f42` (cây phải sạch tới khi ghi `build-info.json`), như vá 11
    ở Go88. Khác vá Go88 đúng một dòng: đường dẫn VA trong comment.
  - Trước vá (`d647d3f42`): `node tools/lieng-diff/go88-labels.mjs --assets H:/clients/hitclub/assets` cho 64 bộ khác, cả 64 là A-Q-K.
  - Sau vá, cùng lệnh với `--expect 0`: 0 bộ khác; số nhãn từng loại bằng đúng Go88 sau vá. Đột biến trên bản chép (`13` thành `14`): 64 bộ,
    máy đỏ. Biên dịch TS 0 lỗi; không CR, không BOM. Preview không chơi được ván Liêng (cần server game), nên phép kiểm là máy đo.
    Vào lần build gộp kế.
- **Vá 13 — nút luật chơi ra popup lỗi của client, không ném `TypeError`**: như vá 13 trong mục "Các vá trong bản build này" của
  [`../go88/VA-CLIENT.md`](../go88/VA-CLIENT.md) (lead cổng duyệt 13/12: chỉ đổi đường lỗi). Lỗi được đo trên chính bản build
  Hitclub `d647d3f42`.
  - Commit `741897958` và `d06b17a97` trên `portal/hitclub-m1`, sau commit giao `d647d3f42`. Khác vá Go88 đúng một chỗ: đường dẫn VA
    trong comment.
  - Dòng ở Hitclub:
    - `T642/CommonPrefabsManager.ts:691-695` (`showPopupHelpImage`), `:834` (callback `loadRes`), `:2126-2128` (`showPopupFAQRemote`).
    - `T067/C5GameAdapter.ts:551-553` (`showGuide`) và `T616/PopupFAQRemote.ts:102-111` (`show`) cùng dòng với Go88.
    - Mặc định `null` ở `T606/GameConfigManager.ts:311`; gán từ profile ở `:1278-1279`.
  - Không vá: `T085/LiveStreamViewController.ts:358, :375`, như Go88.
  - Preview 13/12, hai lượt (profile không có khoá, và profile có `"popupFAQRemoteConfig": {}`) ra đúng như Go88: Xóc Đĩa 9,
    Xóc Đĩa MD5 và C5 Roulette ra popup "Không thể kết nối đến máy chủ. Xin Thử lại!"; Liêng ra `PopupHelpLieng`; Long Tu ra khung tải
    lỗi "Đã có lỗi xảy ra, xin vui lòng thử lại sau!". 0 lần ném, 0 lỗi mới; mọi yêu cầu cùng host. Cùng giới hạn như Go88: ở màn Login,
    `MiniGameNode` còn tắt, nên phép kiểm chứng minh đường mã, không chứng minh hình.
  - Tĩnh: biên dịch TS 3 tệp 0 lỗi; không CR, không BOM; còn 0 chỗ đọc `popupFAQRemoteConfig[` không guard. Vào lần build gộp kế.
- **Gói vá 2 (V14, V15, V17)**: như "Gói vá 2" trong mục "Các vá trong bản build này" của [`../go88/VA-CLIENT.md`](../go88/VA-CLIENT.md) (lead cổng duyệt 13/12).
  Mỗi vá một commit trên `portal/hitclub-m1`, khác vá Go88 đúng một chỗ: đường dẫn VA trong comment.
  - V14 `a1e93410e`: `T769/VoConfigManager.ts`, `T766/VoLoginScene.ts`, `T712/SbConfigManager.ts`, `T708/SbLoginScene.ts`.
    Cùng dòng với Go88 (`initDefault` `:54-59`, `getProfiler` `:101-109`, `onGetProfilerError` `:114-119`). Sportsbook vẫn gọi nhà cung cấp
    tới khi có plan Sportsbook, như Go88; phần còn lại cho plan đó ở Hitclub là `T696/SbEventJPConfig.ts:4-7` và
    `subgames/sportsbook/scripts/T708/SbG1Scene.ts:17`. CSP sạch: kiểm ở e2e của lần build gộp.
    - **C-4 (Pha 3 lượt 0, 15/12): đường SbLogin có thật khi `configLobby` rỗng; giữ V14 theo quyết định lead cổng 15/12; e2e ghim vi phạm
      này.** Như mục C-4 cạnh V14 của [`../go88/VA-CLIENT.md`](../go88/VA-CLIENT.md). Ở Hitclub: ô `sbt_1004` ở
      `assets/_frompack/configLobby.json:860`, URL setting ở `T712/SbConfigManager.ts:95`; đúng một `GET https://gali.sb21.net/setting?agentId=1`,
      CSP chặn, popup lỗi [ĐO trên bản build `d92db989d`].
  - V15 `3f3acb4b3`: `T099/TXLiveController.ts:1232`.
  - Không có V16: `T643/WSLiveGamesHandle.ts` của Hitclub đã chạy callback đóng từ gốc.
  - V17 `a4589828e`: `assets/subgames/ktek_fish_1999/scripts/T236/gfNetworkParser.js`, giống Go88 từng byte.
  - Kiểm bằng cùng kịch bản như Go88, cùng cấu hình (`/app-config.json` của trang thêm `"IPMaster1": "/ws/banca"`, không có `enviroment`):
    - Bản phát hành `d647d3f42` (chưa vá) cho thấy đủ lỗi cũ của V14, V15, V17, y như Go88. V16 thì callback đã chạy (`vgmn_110`).
    - Preview đã vá, trang http và https:
      - V14: Volta gửi đúng một `GET /volta/setting?agentId=1`; Sportsbook đúng một `GET https://gali.sb21.net/setting?agentId=1`.
        Không gọi GitHub, không đọc URL cũ lưu sẵn; mỗi lượt một popup lỗi.
      - V15: hỏi `vgmn_110`. `&jwt=` theo cờ của Tài Xỉu.
      - V17: `ws://127.0.0.1:8198/ws/banca` trên http, `wss://127.0.0.1:8199/ws/banca` trên https; URL tuyệt đối và `//…` giữ nguyên.
    - Mọi yêu cầu cùng host; 0 lỗi mới. Bảng sha256 của bản build kiểm lại sau lượt đọc: không đổi. Lượt editor: 0 dòng "Backup unused meta
      file", builtin-extensions không đổi, cây sạch.
  - Tĩnh: biên dịch TS 0 lỗi; không CR, không BOM. Vào lần build gộp kế.

## Bản build `d92db989d` — gom mọi vá chờ gói (2026-12-14)

Lead cổng ra lệnh 14/12: build gộp, Go88 trước (bản build `b29a73f31`, [`../go88/VA-CLIENT.md`](../go88/VA-CLIENT.md)), Hitclub sau,
lần lượt, không chạy song song. Bản này gom mọi vá của mục "Các vá trong bản build `d92db989d`" dưới đây: C1, C2, C4, C3 và gói vá
14/12 (D, V1, V2, V3, VP-1, VX-2, VX-1, MB1).

Ghi chú:
- Docs đi cùng gói: commit `322babfb` (nhánh `portal/client`).
- Không thêm `IPMaster1` vào `app-config.json`, như bản `a4589828e`.
- **Chưa phát hành.** Lead cổng gom bản này với bản Go88 `b29a73f31` cùng gói, trình chủ duyệt một lần. Chủ trả lời trực tiếp.

### Kết quả build và trình duyệt (bản build `d92db989d`, 2026-12-14)

Build bằng dòng lệnh như bản trước (`platform=web-mobile;debug=false;md5Cache=true`), 19:31:21–21:56:36, exit 0, sau khi bản Go88 xong.
- Kiểm trước build đạt hết: editor chính hãng (không `repack.json`), cây sạch, `temp/` đã xoá. Khoá `editor-build` của văn phòng chung do
  làn giữ từ 16:21 tới 22:14, qua cả hai bản build.
- Kiểm sau build đạt:
  - builtin-extensions không đổi; HEAD không đổi; cây sạch; 0 dòng "Backup unused meta file";
  - nhật ký 1 037 dòng, "Generating html" đúng 1 lần, 0 dòng `error` / `failed` ngoài các dòng đã biết, 58 gói;
  - 12 325 tệp, 0 dấu `RB_INIT` / `rbInitialization` / `RB1003`;
  - `index.html` không script nội tuyến, 8 `script src` đều có tệp;
  - `app-config.json` ở gốc, không có `IPMaster1`; không có `config-enc-v2.json`, `wasm` hay profile `/ahit`.
- Bảng băm. Lệnh: `cd build/web-mobile && find . -type f -print0 | LC_ALL=C sort -z | xargs -0 sha256sum -b > ../sha256.txt && sha256sum ../sha256.txt`
  ⇒ `241d60eefef3c916596352bd9ee6c8015ea740249a3d21aff90e5138962227e1`. Kiểm lại sau mọi lượt trình duyệt: không đổi.
- `build-info.json`: commit `d92db989d23bd4e17460c962812fc1b98b264a9a`, `dirty` false, `platformCommit` `322babfb…`,
  `enginePatchSha256` `f47e884b2957…` (như bản trước), `sha256Table` như trên.
- So với bản phát hành `a4589828e` (bảng `1191f26b…`):
  - 11 266 tệp trùng từng byte, engine trùng;
  - khác nội dung: `index.html`;
  - đổi tên băm: 1 055 tệp (config, index, import) ở 68 bundle;
  - bundle `resources`: 3 tệp mới, 1 tệp mất. Đó là ảnh của VX-1 (`native/86/86ab2886…`, cùng uuid với Go88) và JSON import đóng gói lại.
  - Tổng 12 323 ⇒ 12 325 tệp. Số tệp đổi (khoảng 1 058) gần ước của C3 (mục C3 dưới), như bản Go88.

Trình duyệt dưới CSP cổng: máy chủ tĩnh của làn, CSP như `deploy/portal/Caddyfile:37`, `127.0.0.1:8093`, profile `/ahit`.
- Mỗi lượt khởi động:
  - scene `Login` sau 25 s;
  - 0 vi phạm CSP, 0 lỗi trang, 0 promise bị từ chối, 0 WebSocket;
  - 192/192 tài nguyên cùng origin;
  - yêu cầu không 200 duy nhất là `POST /api/user/auth` 404 (máy thử không có backend).
- Các vá chạy đúng trong bản build, bằng cùng kịch bản như bản Go88 (module đọc bằng `window.__require`):
  - Vá 11, vá 13, Trên Dưới (3 vá), V14 (XHR thật, có CSP), V15, V16: cùng kết quả như bản Go88.
  - V17, lượt riêng với `/app-config.json` của trang thêm `"IPMaster1": "/ws/banca"`: `ws://127.0.0.1:8093/ws/banca`; URL tuyệt đối và
    `//…` giữ nguyên.
  - C1: 0 XHR ra ngoài, 0 vi phạm CSP.
  - C2: đủ 8 tên prefab, icon 64/64. Trên bản `a4589828e` sảnh trống, 0/64 icon; làn Bàn game bài đo lại lỗi này 14/12.
  - C3: tên prefab về tên gốc; 5/5 clip chạy theo tên gốc. Phải nạp `game_chung` trước các scene của Hitclub, và `ktek_slot_core` trước
    clip của `ktek_slot_9831`, như game nạp.
  - C4: 0 lần ném; `iconVerifyKYC`, `btnRequestKYC` tắt.
  - D:
    - Màn ngang 1560×878: ba game góc 0, ảnh và nút X thấy 100 %.
    - Màn dọc (trang 500×844, vùng thấy 720×1215): xoay 90°, ảnh và nút X thấy 100 %.
    - Mọi điểm chạm cho đúng kết quả như bản Go88; 0 lần chạm rơi xuống `Canvas`. Khoá FAQ chuyển sang FAQ.
  - V1: 6/6 ca.
  - V2: 11 game không còn ô mật khẩu. Đối chứng hỏi lại ở 1, 2, 11, 4, 8, 18.
  - V3: "Không đúng lượt" hiện. VP-1: `isClick` false.
  - VX-2: dòng không hũ hiện 1K / 20K; dòng có `jpa` ẩn mức.
  - VX-1:
    - `PopupHelpXocDia` mở với khung `luatCHoiXocDia` 1195×668, texture đúng uuid mới; ảnh và nút X thấy 100 % ở 1560×878.
    - Chạm giữa ảnh: vẫn mở. Bấm X: đóng. Chạm ngoài ảnh (80, 60): đóng. 0 lần chạm rơi xuống.
    - Khoá `XOCDIA` / `xocDia` chuyển sang FAQ.
  - MB1: A-5 đồng chất 549, 2-6 550, 9-K 557, 10-A 558; chữ "Binh lủng" đúng cả hai chiều.
  - Ảnh chụp: `H:\clients\_anh-preview\d92db989d\`.
- Giữa lượt C1/C2, trang tự nạp lại một lần. Đó là mã gốc, không phải vá: `T070/BaseScene.ts:213-217` (`onFocus`) nạp lại trang khi tab
  lấy lại focus sau thời gian ẩn ≥ `reloadTime` (mặc định 3600, `T606/GameConfigManager.ts:95`; profile ghi đè ở :754).
  C1/C2 đã chạy xong trước lúc đó; các phép sau chạy lại trên trang mới.
- Đối chứng cho gói sau, trên chính bản này (chưa vá): mức Tố lớn nhất ở Liêng là 9800 / 4900 / 4400; số `nextTurn` / 202 của Xì Tố trùng
  Go88. Số Go88 và lỗi: mục "Chờ gói" sau bản build `b29a73f31` của [`../go88/VA-CLIENT.md`](../go88/VA-CLIENT.md).

### Các vá trong bản build `d92db989d` (chờ gói tới 14/12, sau bản build `a4589828e`)

- **C1 và C2 — hai lỗi sau đăng nhập** (lead cổng duyệt 14/12). E2e B6 của làn Phương ngữ bắt được cả hai trên bản build `a4589828e`.
  Gốc ở client, không ở dữ liệu server; vẫn còn khi server gửi `configLobby: {}`. Cùng vá với Go88 (mục C1, C2 trong "Các vá trong bản build này" của
  [`../go88/VA-CLIENT.md`](../go88/VA-CLIENT.md): lỗi, cách sửa và lý do ghi ở đó). Ở Hitclub chỉ khác số dòng và số tệp:
  - **C1, tắt chợ P2P của chủ cũ**, commit `a2f5a1197` trên `portal/hitclub-m1`:
    - Đường gọi: `T589/LobbyViewController.ts:809` → `T589/LobbyPopupHandler.ts:93-97` → `T717/TaGameUtils.ts:10-30` →
      `TaDataService.getTransactionListDefault` (`T717/TaDataService.ts`). Đóng `T637/PopupRut.ts` cũng gọi hàm nhắc này (:298).
    - Sửa `T607/RMCTradingAppConfig.ts`, cùng dòng như Go88: `isShowReminderWithdraw` `false` (:70); 24 URL trong `domains` thành
      `""` (:6-31).
  - **C2, sảnh tìm prefab theo tên gốc**, commit `45cc85cab`:
    - `sortTab` ném lỗi ở :676; `initGameIcons` ở :386 (tra ở :394).
    - Sửa `initMaps` (:350, khoá ở :356-366), như Go88.
  - Kiểm bằng Preview (14/12, Hitclub `45cc85cab`), trang `http://127.0.0.1:8198`, CSP `connect-src` của cổng, cùng kịch bản như Go88:
    - C1:
      - cấu hình: `isShowReminderWithdraw` false; 24 khoá `domains`, 0 khoá có giá trị;
      - hàm nhắc như sảnh: 0 XHR; ép cờ bật: 0 XHR của client (lượt này có 2 yêu cầu `socket.io` cùng origin: kênh tải lại của chính
        Preview, không phải mã client);
      - `getTransactionListDefault` ⇒ c90011; `getOrders` không callback ⇒ đúng một `GET ""`, cùng origin; 0 vi phạm CSP.
    - C2: đủ 8 tên prefab; `instantiate(Icoline).y = -250` không ném lỗi; icon 64/64 mục `lobbyInfo` đóng gói.
    - 0 lỗi, 0 rejection trong lúc chạy kịch bản. Lượt editor: 0 dòng "Backup unused meta file"; console chỉ có các lỗi lúc Preview
      khởi tạo, đã có ở các lượt trước.
  - Đối chứng (thay đột biến): cùng kịch bản trên chính bản build `a4589828e`, dưới CSP đầy đủ của cổng:
    - C1: hàm nhắc gửi `https://hit-exchange.sgame.us/exchange/api/v1/transaction?page=0&limit=2`; 4 vi phạm `connect-src`.
    - C2: cả 8 tên ra null; đúng câu lỗi "Cannot set properties of null (setting 'y')"; 0/64 icon. Sảnh của bản build `a4589828e`
      không có icon game nào. Bảng sha256 của bản build kiểm lại sau lượt đọc: không đổi (`1191f26b…`).
  - Tĩnh: biên dịch TS 2 tệp 0 lỗi; không CR, không BOM. Host bên thứ ba trong mã: 67 ⇒ 65 (mục Pha 3 dưới).
  - Cách kiểm sau lần build gộp kế:
    - e2e B6 không còn đỏ ở cả ba chốt chung: CSP, origin lạ, lỗi không bắt;
    - làn Phương ngữ gỡ hai miễn trừ đích danh của C1 và C2.
- **C4 — popup người dùng ném lỗi khi hồ sơ không có `eAuthenticator`** (lead cổng giao 14/12). E2e B6 của làn Phương ngữ bắt trên
  bản build `a4589828e`. Commit `171596ecc` trên `portal/hitclub-m1`. Cùng vá với Go88 (mục C4 trong "Các vá trong bản build này" của
  [`../go88/VA-CLIENT.md`](../go88/VA-CLIENT.md): lỗi, cách sửa và lý do ghi ở đó). Mã giống Go88 từng dòng ở hai tệp vá, chỉ khác thư mục:
  - `T627/PopupUserInfo.ts:98` → `T627/LayerUserSecurityEAuthen.ts`. `eAuthenticator` mặc định `null` ở `T606/GameConfigManager.ts:386`,
    được gán ở :759; `faqUrl` mặc định `null` ở :374.
  - `T627/LayerUserSecurityEAuthen.ts`: `unbind` (:64), `register` (:96), `info` (:138), `faqUrl.eAuthenticator` (:165), `openDownloadApp` (:175).
  - `T629/PopupVerifyEAuthenticator.ts`: `getSecretNumber` (:164), `result` (:196).
  - Kiểm bằng Preview (14/12, Hitclub `171596ecc`): mở `PopupUserInfo` ở màn Login, gắn vào `Canvas` (ở Login `MiniGameNode` còn tắt,
    nên con của `popupNode` không chạy `onLoad`), rồi bấm mọi lối đọc `eAuthenticator` / `faqUrl`. Hồ sơ thử không có hai khoá này.
    - Trước vá (cùng phiên Preview, mã chưa vá; và trên bản build `a4589828e`):
      - `onLoad` ném lỗi không bắt được "Cannot read properties of null (reading 'info')";
      - cả 7 lối ném TypeError;
      - nút "Kích hoạt" gọi `showLoading` 1 lần trước khi ném lỗi;
      - `iconVerifyKYC` và `btnRequestKYC` BẬT (giữ mặc định prefab); `btnChangePassword`, `btnLogout` bật.
    - Sau vá:
      - `onLoad` chạy hết; `iconVerifyKYC` và `btnRequestKYC` TẮT; `btnChangePassword`, `btnLogout` vẫn bật
        (`isShowBtnChangePassword` = true, `T627/PopupUserInfo.ts:52`);
      - 0 exception, 0 lỗi cửa sổ, 0 rejection; `showLoading` 0 lần;
      - yêu cầu duy nhất ngoài tài nguyên: `GET /loyalty/ext/v1/profile` cùng origin, của tab khác trong popup, trước và sau vá như nhau.
    - Lượt editor: 0 dòng "Backup unused meta file", builtin-extensions không đổi, cây sạch.
  - Cách kiểm sau lần build gộp kế: e2e B6 mở popup người dùng không còn lỗi; làn Phương ngữ gỡ miễn trừ đích danh của C4.
- **Gói vá 14/12 — đi cùng lần build gộp kế, cả hai client.** Mỗi vá một commit trên `portal/hitclub-m1`, sau C3 `8d077b1a1`. Lỗi, cách
  sửa, dòng "Người chơi thấy gì khác" và phép thử: mục "Gói vá 14/12" trong "Các vá trong bản build này" của [`../go88/VA-CLIENT.md`](../go88/VA-CLIENT.md).
  Mã vá giống Go88 từng dòng. Ở Hitclub chỉ khác số thư mục, vài số dòng và commit:

  | Vá | Commit Hitclub | Tệp Hitclub (dòng như Go88 trừ chỗ ghi) | Commit Go88 |
  |---|---|---|---|
  | D, nút luật ba mini game ở màn dọc | `189b61875` | `T093/MinipokerController.ts:368-370`, `T089/KimCuongController.ts:400-402`, `T088/CaoThapGame.ts:750-752`; `T642/CommonPrefabsManager.ts:830-832`, `:845-847` | `c21ea4093` |
  | V1, Miền Nam theo `nR` | `bffddd61a` | `subgames/tlmnremake/scripts/T739/TLMNRemakeController.ts` | `3f795338b` |
  | V2, không ô mật khẩu ở game nào | `ada599d17`, `fe6f0765d` | `T632/TaoBanViewController.ts:117-120` | `232c3e8db`, `3d0e33c4d` |
  | V3, Sâm hiện câu từ chối | `e948640b1` | `subgames/samlocremake/scripts/T671/SamLocRemakeScene.ts` | `6ce7ee857` |
  | VP-1, Poker bấm lại được | `72d12b5bf` | `subgames/poker/scripts/T651/PokerController.ts` | `d2d6fbd1f` |
  | VX-2, dòng bàn chung Xóc Đĩa | `7ddab39ea` | `T639/TableCellRoomXocDia.ts` | `5a6df8aaa` |
  | VX-1, ảnh luật Xóc Đĩa | `bef429610` | bốn tệp mới trong `assets/resources/Help/`, giống từng byte với Go88 | `b29a73f31` |
  | MB1, Mậu Binh A-5 | `d92db989d` | `T071/MauBinhCheckCard.ts:229-232` | `8d610b8a6` |

  - VX-1 ở Hitclub: nút trợ giúp ở danh sách bàn `T639/RoomController.ts:215`, trong bàn `T642/InGameBackPopup.ts:63`; prefab được mở ở
    `T642/CommonPrefabsManager.ts:735`, `:800`; `gameIdFAQRemote` ở `T606/GameConfigManager.ts:313`.
  - Preview Hitclub 14/12 (editor 2.4.15, cùng cách như Go88):
    - D, V1, V3, VP-1, VX-2: cùng số với Go88 (D: màn ngang như cũ; màn dọc ảnh, nút X, nền 100 %; chạm ngoài ảnh đóng, 0 lần rơi
      xuống; đối chứng `angle` 0 rơi xuống 1 lần).
    - PopupHelpImage của Hitclub cho đóng sau 0,35 giây (`T632/PopupHelpImage.ts:28-30`; Go88 1 giây). Phép thử chờ 1,3 giây trước khi chạm.
    - V2 (một dòng cho mọi game), MB1, VX-1: Preview ở Hitclub, kết quả ghi ở mục từng vá bên Go88. Go88 kiểm V2, VX-1 bằng e2e ở
      bản build (mã và tệp giống từng dòng, từng byte).
  - MB1: làn So luật nhóm A chạy máy đo `go88-labels.mjs` trên nguồn Hitclub `d92db989d` (14/12, commit `58c32936` của làn đó). Kết
    quả trùng mọi số của Go88, gồm 4 chi đổi điểm (A-2-3-4-5 đồng chất 549) và 0 nhãn. Không đóng băng riêng: kho đóng băng là của Go88
    (`aef1e6aa`). `T071/MauBinhCheckCard.ts` của Hitclub khác Go88 đúng một dòng chú thích (đường dẫn VA).

- **Số đo màn dọc của nút luật Mini Poker, Kim Cương, Trên Dưới** (lead cổng 14/12: đo trước khi chọn; đã chọn D, xem bảng "Gói vá 14/12"
  ở trên). Bảng số đo và các cách A–E: mục cùng tên ở [`../go88/VA-CLIENT.md`](../go88/VA-CLIENT.md). Số đo Hitclub trùng Go88 từng điểm.
  - Dòng mã của Hitclub lúc đo, trước vá D (khác Go88 ở số thư mục và dòng):
    - nút luật: `T093/MinipokerController.ts:368-371`, `T089/KimCuongController.ts:400-403`, `T088/CaoThapGame.ts:750-753`;
    - `showPopupHelpImage`: `T642/CommonPrefabsManager.ts:690`. Chuyển sang FAQ khi có khoá: `:694-696`. Nhánh dọc: `:699-763`, giống
      hệt nhánh ngang. Tạo popup: `:836-838`.
    - `T632/PopupHelpImage.ts:28-30`: bấm nền / X đóng được sau 0,35 giây (Go88: 1 giây).
    - Sportsbook đặt màn dọc: `T708/SbFootballBettingController.ts:94`, `T686/SbOrientationHelper.ts:19-24`.
  - Ba prefab và ba ảnh luật cùng blob git với Go88.
  - Đo trên Preview (`8d077b1a1`, khung 390×844).
    - Hiện trạng: thông báo "Không thể kết nối đến máy chủ. Xin Thử lại!" khoảng 2 giây.
    - B: ảnh thấy 60,2 %, nút X ngoài màn, nền phủ 46,2 %, không cuộn.
    - C: co 0,603, thấy hết, chữ không đọc được.
    - Biến thể chỉ xoay ảnh: 99,6–100 %.
  - Đo trên bản phát hành `a4589828e`:
    - D (xoay cả popup): ảnh, nút X và nền đều 100 %.
    - B cho đúng số đo của Preview.
    - Bảng sha256 kiểm lại sau lượt đọc: không đổi (`1191f26b…`).
  - Ảnh chụp: cùng thư mục với Go88 (ghi ở mục bên Go88).
- **C3 — đổi 1.490 asset `_frompack` về tên gốc** (chủ chọn cách (ii) 14/12; làm 14/12). Commit `8d077b1a1` trên `portal/hitclub-m1`:
  2.980 đổi tên thuần (1.490 tệp + `.meta`) và 91 `.meta` thư mục mới, không tệp nào đổi nội dung. Lỗi, cách làm, kết quả: mục "C3" dưới.
  Cách kiểm sau lần build gộp kế: số tệp đổi trong bảng băm nằm trong khoảng ước ở mục C3; e2e B6 không đỏ.
- Bản build `a4589828e` đã phát hành 14/12 (bản `a95a3b6ad0850618`) mà không chờ các vá này. C1, C2, C4 và C3 chỉ lộ ra sau đăng
  nhập, mà production chưa đăng nhập được.

- **Vá MB1 — Mậu Binh: A-2-3-4-5 đồng chất là thùng phá sảnh NHỎ NHẤT** (lead cổng chốt 14/12 theo ảnh luật; làn So luật nhóm A yêu cầu;
  đã làm: commit `d92db989d`, trong bản build `d92db989d`; Preview ở mục "Vá MB1" của Go88). Luật và số đo: [`../SO-LUAT-NHOM-A.md`](../SO-LUAT-NHOM-A.md) §13.5. Cùng vá với Go88 ([`../go88/VA-CLIENT.md`](../go88/VA-CLIENT.md)): tệp và dòng giống hệt, trừ Poker `T650`, Xì Tố `T771`.
  - Server bản 2004 (`ScaledScoopsRules.Mark`) chấm A-2-3-4-5 đồng chất 549, dưới 2-3-4-5-6 đồng chất (550). Client chấm 558:
    `checkTPS` (`assets/scripts/T071/MauBinhCheckCard.ts:223-230`) trả `544 + e[4].N`, quân A đọc 14.
  - Sửa: trong `checkTPS`, khi `checkSanh(t) === 277` (sảnh A-2-3-4-5: `:141-143`, `:149-150`) thì trả `549`; còn lại giữ `544 + e[4].N`.
    Không sửa chỗ nào khác.
  - Ai đọc `getMark` (dòng của `a2227eca9` gốc):
    - "Binh lủng" lúc xếp: `subgames/maubinh/scripts/T598/MauBinhController.ts:808-813` (`updateTextBinh`), và bản cũ
      `scripts/T601/MauBinhO.ts:696-705`. Đây là chỗ vá đổi điều người chơi thấy.
    - Chỉ đọc dải `> 544` (không đổi gì thấy được): nhãn `getTextOfListCard` (`MauBinhCheckCard.ts:251`), `SapXepBaiTheoChi` (`:258`),
      hiệu ứng so chi (`MauBinhController.ts`, dòng `getMark(m)` ngay trước khối `prefabThungPhaSanh`), Mini Poker
      (`scripts/T093/MinipokerController.ts:206`), Xì Tố (`subgames/xito/scripts/T772/XiToController.ts:640`).
    - Gợi ý xếp `scripts/T597/MBAI.ts:82-84`, cảnh thử `subgames/maubinh/scripts/T599/TestCard.ts:144-146`: theo luật mới.
    - Poker (`subgames/poker/scripts/T651/PokerController.ts:657-661`) chọn 5 lá mạnh nhất trong 6–7 lá theo điểm này: sau vá chọn 2-3-4-5-6 đồng chất thay cho A-2-3-4-5,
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

### C3 — đổi asset `_frompack` về tên gốc (chủ chọn cách (ii) 14/12; trong bản build `d92db989d`)

**Lỗi.** Đội dịch ngược đặt mọi asset không rõ đường dẫn gốc vào 64 thư mục `_frompack`, tên `<tên gốc>_<8 ký tự đầu uuid>`; riêng
248 clip `.anim` thì tên `<uuid8>_<uuid8>`. Cocos 2.4.15 lấy `asset.name` từ tên tệp, kể cả lúc build (`_name` trong tệp nguồn bị ghi đè).
- [ĐO] trên bản build `a4589828e`: clip `aef63429` có `name` = `"aef63429_aef63429"`; `cc.Animation.play("animLoading")` trả `null`, còn
  `play("aef63429_aef63429")` thì chạy. Không có lỗi nào ném ra: hoạt cảnh lặng lẽ đứng im.
- Mỗi client có 248 clip, 100 % nằm trong `_frompack`; ngoài `_frompack` không có tệp `.anim` nào. Chúng mang 232 tên gốc khác nhau.
- Có 88 lời `play` / `stop` / `getAnimationState` theo tên chữ trong `.ts` / `.js` mà tên trùng tên một clip (đo lại 14/12; bản đề xuất
  ghi 89, đếm theo cách khác). Tên đó chỉ có ở clip bị đổi tên. Ví dụ: sảnh chọn phòng
  (`ChooseRooms` `animShow`), Aviator (`PlaneControll` `fly` / `loop`), lịch sử ván (`BaseHistory` `animLoading`), Xì Tố
  (`RevealCardPopupController`), nhiều slot ktek, Bắn Cá 1999. Clip mặc định chạy bằng `playOnLoad` thì không bị ảnh hưởng.
- Cùng một gốc với C2 (prefab sảnh). C2 đã vá bằng mã (khoá map bỏ hậu tố); clip thì không vá được bằng mã, vì tên gốc không còn trong
  bản build.
- Số asset (Hitclub; Go88 hơn 1 tệp `.csv`): 1.490 = 994 prefab, 248 anim, 116 json, 44 mtl, 35 plist, 29 effect, 12 csv, 12 txt.
  Hậu tố trùng `uuid[:8]` của chính asset ở cả 1.490 tệp. Không tên gốc nào chứa ký tự cấm trên Windows/Linux.
- Client Sunwin không có `_frompack` (lead cổng đã kiểm): lỗi chỉ có ở hai client đời B.

**Bất biến cho mọi cách.** Đổi tên tệp và `.meta` của nó cùng lúc; uuid trong `.meta` giữ nguyên. Mọi tham chiếu từ prefab, scene, clip
đều theo uuid nên còn nguyên. Không mã nào nạp `_frompack` theo đường dẫn: `git grep -n "_frompack" HEAD -- '*.ts' '*.js'` ra 0 dòng.
Không sửa tệp `.prefab` / `.fire` / `.anim` nào. Đổi tên làm khi editor đóng; tên mới lấy từ `_name` (clip) hoặc từ tên tệp bỏ hậu tố.

**Cách (i) — chỉ 248 clip, mỗi clip một thư mục con.**
- Ví dụ: `_frompack/aef63429_aef63429.anim` → `_frompack/aef63429/animLoading.anim`. Thư mục con để tránh trùng tên, vì 248 clip chỉ
  có 232 tên.
- Kịch bản đọc `_name` của từng clip rồi đổi tên tệp + `.meta`. Cần thêm `.meta` cho 248 thư mục con mới (Cocos tự tạo khi mở; nếu để
  editor tự tạo thì phải commit chúng).
- Bảng băm build [SUY, đếm tên trong bản build `a4589828e`]: khoảng 145 tệp import JSON chứa tên clip, cộng `config` của 25 bundle và
  `settings`. Tức khoảng 170 trên 12.323 tệp. Ảnh, âm thanh, script không đổi.
- C2-A giữ nguyên (prefab vẫn mang hậu tố).

**Cách (ii) — cả 1.490 asset về tên gốc.**
- Chữa luôn C2 ở nguồn; C2-A khi đó thừa nhưng vô hại (hậu tố không còn để cắt).
- Sau khi đổi, có 40 nhóm trùng tên trong cùng một thư mục (91 tệp). Kịch bản so tên không phân biệt hoa thường, vì editor chạy trên
  Windows; bản đề xuất ghi 39 nhóm, 89 tệp. Tệp trùng đi vào thư mục con `<uuid8>/`, tệp còn lại đổi tại chỗ. Hoặc cho tất cả vào thư
  mục con: đơn giản hơn, nhưng thêm khoảng 1.490 `.meta` thư mục.
- Bảng băm build [SUY]: khoảng 919 tệp import JSON, `config` của 63 bundle, `settings`. Tức khoảng 985 trên 12.323 tệp.
- Rủi ro thêm: `.effect` (29) và `.mtl` (44) cũng đổi tên. Cần soát lại xem có mã nào tra effect/material theo tên không (lần quét C2
  chỉ ra 4 tên, đều của map prefab sảnh). Soát 14/12: không có (mục Kết quả).

**Rủi ro chung và cách chặn.**
- Editor nhập lại: thư mục `library` lưu theo uuid. Chưa rõ editor có nhập lại để ghi `_name` mới hay giữ bản cũ. Bước thử (bên dưới)
  đo điều này. Nếu nó giữ bản cũ thì xoá đúng `library/imports/<2 ký tự>/<uuid>*` của các asset đã đổi, để buộc nhập lại; không xoá cả
  `library`. Đo 14/12: editor tự nhập lại, không phải xoá gì (mục Kết quả).
- Thời gian nhập lại: chưa đo. Bước thử đo trên 1 clip rồi trên toàn bộ, và ghi vào VA. Đo 14/12: Go88 6 giây cho 1.491 tệp; thời gian
  mở editor vẫn do dựng engine quyết định (mục Kết quả).
- Đội dịch ngược còn tạo lại `_frompack` từ quy trình của họ: nếu họ xuất lại client, lỗi quay về. Vì vậy tốt nhất họ sửa ở quy trình.
  Nếu ta làm, ghi kịch bản vào VA để chạy lại được.
- Người chơi thấy khác: hoạt cảnh chạy lại đúng như bản gốc. Cách (ii) không thêm thay đổi nhìn thấy nào ngoài (i) và C2.

**Các bước (cho người làm, ai cũng được).**
1. Thử 1 clip (`aef63429` → `animLoading`) trên một client. → kiểm: Preview, `loadAny` ra `name` = `"animLoading"`,
   `play("animLoading")` trả state. Ghi editor có nhập lại hay không, và mất bao lâu.
2. Chạy kịch bản cho toàn bộ (i) hoặc (ii) trên cả hai client, mỗi client một commit. → kiểm:
   - mọi `.meta` giữ uuid cũ: so danh sách uuid trước/sau, bằng nhau;
   - 0 tệp `.prefab` / `.fire` / `.anim` đổi nội dung (`git diff --stat` chỉ có đổi tên + `.meta` thư mục mới);
   - `git grep` tên cũ còn 0.
3. Preview, lấy khoá editor. → kiểm:
   - với mỗi clip, tên gốc có trong bundle của nó (đếm được bao nhiêu trong 89 chỗ gọi đã có clip; phải là 89);
   - `play("animLoading")` trả state;
   - xem tận mắt Aviator `fly` / `loop`, `ChooseRooms` `animShow`, `BaseHistory` `animLoading`.
   - Với (ii): `mapPrefabLobby.get("Icoline")` có, ngay cả khi tạm bỏ C2-A.
4. Đối chứng: chạy cùng kịch bản kiểm trên bản build cũ (`a4589828e` Hitclub, `41bdc9a86` Go88) → `play` ra `null`, `name` mang hậu
   tố. Không cần đột biến riêng: bản cũ là đối chứng.
5. Build gộp kế. → kiểm: số tệp đổi trong bảng băm nằm trong khoảng ước ở trên; e2e B6 không đỏ.

**Kết quả (14/12, bước 1–4 xong ở cả hai client; bước 5 chờ build gộp kế).**
- Cách làm:
  - Kịch bản đổi tên: lúc làm là bản nháp trong scratchpad của làn; nay là `tools/frompack_rename.py` (lead cổng chọn chỗ cất 14/12),
    có test `tools/test_frompack_rename.py`. Bản nháp có ba chế độ:
    - `plan` lập danh sách. Nó khẳng định hậu tố bằng `uuid[:8]` trong `.meta` của chính tệp, và từ chối tên rỗng, ký tự cấm, tên dành
      riêng của Windows, dấu chấm hay khoảng trắng ở cuối. Nó tìm trùng không phân biệt hoa thường, kể cả với tên sẵn có trong thư mục.
      Hai tệp không được đổ về cùng một đích, và thư mục con mới không được trùng tên.
    - `apply` chạy `git mv` cho tệp và `.meta` của nó. Với mỗi thư mục con mới, nó ghi `.meta` thư mục (cùng mẫu với `.meta` thư mục có
      sẵn, uuid mới).
    - `verify`: đường cũ đã hết; uuid ở đường mới bằng uuid đã lập; mọi thư mục mới có `.meta`. `git diff --cached -M100%` so với HEAD
      lúc lập chỉ được có đổi tên R100 và `.meta` thư mục thêm mới.
  - Bản trong repo thêm: `plan --at REV` (lập từ một commit, nên chạy lại được sau khi đã commit); `apply --dry-run` (in số tệp sẽ
    đổi, không đổi gì); và `check PROJECT BASE` mà `apply` tự chạy sau khi đổi. `check` kiểm từ BASE tới index:
    - chỉ có đổi tên R100 và `.meta` thư mục mới;
    - mọi uuid trong `.meta` của BASE (kể cả `subMetas`) còn nguyên; uuid mới chỉ nằm trong `.meta` thư mục mới;
    - không có hai tên cùng thư mục khác nhau chỉ ở hoa thường, trên toàn cây;
    - không `.meta` nào khác giữa thư mục làm việc và index (editor ghi lại mà chưa stage).
    Lệch ⇒ thoát lỗi. Đột biến (14/12): tắt từng chặn của `check` (uuid mất, uuid `subMetas`, trùng hoa thường, `.meta` chưa stage,
    đổi nội dung) ⇒ bài test tương ứng ĐỎ cả 5; khôi phục ⇒ 10/10 xanh.
  - Lệnh đã chạy (bản nháp, cùng giao diện `plan` / `apply` / `verify`), mỗi dòng một lần:

    | Client | Lệnh | Kết quả |
    |---|---|---|
    | Hitclub | `plan H:/clients/hitclub c3-plan-hitclub.json` (HEAD `171596ecc`) | 1.490 tệp, 91 thư mục, 40 nhóm trùng, 0 FAIL |
    | Hitclub | `apply … --only aef63429,e2d28446,636ead77,1035339f` rồi `verify … --only …` | thử 4 asset; hai đột biến ở trên |
    | Hitclub | `apply H:/clients/hitclub c3-plan-hitclub.json` rồi `verify …` | 1.486 tệp chuyển + 4 đã chuyển, 90 thư mục; verify 0 FAIL |
    | Hitclub | `git commit` | `8d077b1a1` trên `portal/hitclub-m1` |
    | Go88 | `plan H:/clients/go88-m1 c3-plan-go88-m1.json` (HEAD `290420f1f`) | 1.491 tệp, 91 thư mục, 40 nhóm trùng, 0 FAIL |
    | Go88 | `apply H:/clients/go88-m1 c3-plan-go88-m1.json` rồi `verify …` | 1.491 tệp, 91 thư mục; verify 0 FAIL |
    | Go88 | `git commit` | `4bd7042a7` trên `portal/go88-m1` |

  - Chạy lại bằng công cụ trong repo sau khi commit (14/12), từ thư mục gốc của repo nền tảng:
    ```
    python3 -B tools/frompack_rename.py plan  H:/clients/hitclub plan-hitclub.json --at 171596ecc
    python3 -B tools/frompack_rename.py apply H:/clients/hitclub plan-hitclub.json --dry-run
    python3 -B tools/frompack_rename.py check H:/clients/hitclub 171596ecc
    ```
    Go88: cùng ba lệnh với `H:/clients/go88-m1`, `--at 290420f1f`, BASE `290420f1f`. Kết quả cả hai:
    - `plan` ra đúng danh sách đã chạy: trùng từng cặp đi/đến, uuid, tên gốc; trùng 91 thư mục;
    - thử khô: "would move 0 files (+ their .meta), 1490 already moved" (Go88: 1491);
    - `check` exit 0. Hitclub: 2.980 R100, 91 `.meta` thư mục; uuid trong 25.195 `.meta`: 41.225 ⇒ 41.316; 46.793 đường dẫn, 0 trùng
      hoa thường. Go88: 2.982 R100, 91; 25.183 `.meta`: 41.248 ⇒ 41.339; 46.770 đường dẫn, 0 trùng.
  - Thử 4 asset trước ở Hitclub: `aef63429` (clip, thành `animLoading.anim`), `Icoline`, `configSortLobby`, `ChatItem` (vào
    `_frompack/1035339f/`). Chặn chạy trên bản thử, và đột biến:
    - đổi uuid trong `.meta` của `Icoline` ⇒ ĐỎ ("uuid changed", kèm "not a pure rename"); khôi phục (ghi tệp mới) ⇒ XANH;
    - đổi `_name` trong clip đã đổi tên ⇒ ĐỎ ("not a pure rename" + "added file that is not a folder .meta"); khôi phục ⇒ XANH.
- Chặn cứng trên toàn bộ:

  | | Hitclub `8d077b1a1` | Go88 `4bd7042a7` |
  |---|---|---|
  | Tệp đổi tên (+ `.meta`) | 1.490: 1.399 tại chỗ, 91 vào thư mục con | 1.491: 1.400 tại chỗ, 91 vào thư mục con |
  | Thay đổi trong commit | 2.980 R100 + 91 A (chỉ `.meta` thư mục `_frompack/<uuid8>.meta`) | 2.982 R100 + 91 A (như vậy) |
  | uuid trong mọi `.meta` (kể cả `subMetas`), HEAD trước ⇒ sau | 41.225 ⇒ 41.316: mất 0, thêm 91 = đúng uuid 91 `.meta` thư mục | 41.248 ⇒ 41.339: mất 0, thêm 91 như vậy |
  | `.meta` đã đổi tên giữ nguyên danh sách uuid | 1.490/1.490 | 1.491/1.491 |
  | Tên tệp cũ còn được nhắc trong `assets/`, `settings/` (`git grep --cached -F`) | 0 (dòng mẫu cài sẵn: bắt 1) | 0 (như vậy) |

  - Lần đếm đầu ghi 41.223 / 41.246: kịch bản đếm tạm đọc `git ls-files` không có `-z`. Git đặt tên có ký tự ngoài ASCII trong ngoặc
    kép, nên phép lọc `.endswith(".meta")` bỏ sót đúng một `.meta` (`ktek_rng_3997/Sprites/Loading_Screen_…2024x1200.jpg.meta`, 2 uuid).
    `check` dùng `-z` nên đếm đủ. Kết luận "mất 0" không đổi.
  - Thêm: hậu tố `uuid8` của 1.490 asset xuất hiện 0 lần trong 5.443 tệp `.ts` / `.js`. Không mã nào tra effect hay material theo tên
    (`EffectAsset.get`, `Material.create`, `effectAsset.name`: 0). Đổi tên asset không đụng tên node trong prefab (thư viện chỉ đổi
    `_name` của asset).
- Editor nhập lại: **có, tự động**, không phải xoá gì trong `library`.
  - Hitclub: mở lại sau khi đổi lúc 12:07:09, sẵn sàng lúc 12:19:34. 1.490/1.490 tệp `library/imports` mang `_name` gốc; cái mới nhất
    ghi lúc 12:15:34.
  - Go88: mở lúc 12:26:02, 1.491/1.491 nhập lại trong 6 giây (12:29:39–12:29:45), sẵn sàng lúc 12:34:38.
  - Phần lớn thời gian mở là dựng engine, như mọi lần mở (8–12 phút). 0 dòng "Backup unused meta file"; editor không ghi lại `.meta`
    nào; builtin-extensions không đổi.
- Preview (khoá editor 11:44–12:37, không build):

  | | Hitclub | Go88 | Đối chứng: bản build cũ `a4589828e` / `41bdc9a86` |
  |---|---|---|---|
  | Bundle nạp được | 64/64 | 64/64 | 64/64 |
  | JSON import mang `_name` gốc | 1.490/1.490 | 1.491/1.491 | 0 trên 472 / 471 tệp đọc được (còn lại đóng gói chung) |
  | Clip nạp thật, `getAnimationState(<tên gốc>)` có | 248/248 | 248/248 | 0/245 |
  | `play("animLoading")` / tên cũ `aef63429_aef63429` | có state / không | như vậy | — |
  | Clip trong scene / prefab thật, `play(<tên gốc>)` trả state: Aviator `fly` + `loop` (`MainAviator`), `animShow` (`SlotFootball`), `animLoading` (`PhucLocThoGame`, `BetHistory9831`) | 5/5 | 5/5 | 0/5, tên clip mang hậu tố |
  | Prefab sảnh mang đúng 8 tên gốc, không cần C2-A; tên còn hậu tố | 8/8; 0/18 | 8/8; 0/18 | 0/8; 18/18 |

  - Chạy lại kiểm C1, C2 (kịch bản c12) và C4 (kịch bản c4) sau C3: kết quả như trước C3. Sảnh 8/8 tên, icon 64/64 (Go88 47/47).
    `rawHasIcoline` đổi từ false sang true: chỉ C3 làm nên. C4: cùng tập yêu cầu, 0 lỗi.
  - Lỗi lúc chạy: 0 lỗi cửa sổ, 0 rejection. Console chỉ có các lỗi lúc Preview khởi tạo (đã có ở các lượt trước), và lỗi huỷ node do
    chính kịch bản thử dọn (nạp lại trang trước lượt sau).
  - Bảng sha256 hai bản build cũ kiểm lại sau lượt đọc: không đổi (`1191f26b…`, `0e8be594…`).
- 62 lời gọi theo tên khác thì không trùng tên clip nào: âm thanh `click`, spine, hoặc clip không có trong mã dịch ngược (vd.
  `Dice_Box_Stand_Open`, `winEff9988`). C3 không đổi gì ở đó. Ghi lại, không sửa.

### Đã vào bản build `7c84fc633` (chờ gói từ sau bản build `d92db989d`)

**Đã build** ở bản `7c84fc633` (15/12, mục cuối tệp). L2 đã revert nên không có trong bản đó.

Cùng danh sách với mục "Đã vào bản build `6c6370ff7` (chờ gói từ sau bản build `b29a73f31`)" của [`../go88/VA-CLIENT.md`](../go88/VA-CLIENT.md):
VL-1 (Liêng), VXT-1 và VXT-2 (Xì Tố), L1 (Live đời B; L2 bỏ). Lỗi, vá, dòng "Người chơi thấy gì khác" và kết quả Preview ghi ở đó; Hitclub ra
cùng số với Go88.
- VL-1, commit `d1356d781`: `subgames/lieng/scripts/T585/LiengController.ts`, cùng thư mục và cùng dòng với Go88.
- VXT-1 `9bbc41e47`, VXT-2 `01a2352b6`: `subgames/xito/scripts/T772/XiToController.ts` (Go88 `T771`), cùng dòng với Go88.
- **L1 — Live đời B: ẩn TV** (lead cổng chốt 14/12, [`../go88/HOP-DONG-LIVE.md`](../go88/HOP-DONG-LIVE.md) mục 0 câu 5; làn Live đời B nêu;
  làn Client đời B ĐÃ LÀM `5e696be41`, Preview ĐẠT 14/12, chờ gói). Cùng vá với Go88 (mục L1 trong "Chờ gói" của
  [`../go88/VA-CLIENT.md`](../go88/VA-CLIENT.md): lỗi, cách sửa, người chơi thấy gì khác và cách kiểm ghi ở đó). Công tắc 2305 / 2306 KHÔNG mở
  trước khi bản build có vá này phát hành. Ở Hitclub chỉ khác số dòng và thư mục:
  - **L1 — ẩn TV**: TX `T099/TXLiveController.ts:115` (và `:592`, `:767`), thân `setTVUrl` trước vá `:1226-1228`, sau vá `:1226-1240`,
    `getLiveUrl` `:1229-1265` (trước vá); XĐ `T775/XDLiveController.ts:369` (và `:1682`), thân `setTVUrl` trước vá `:1538-1540`, sau vá
    `:1538-1552`, `getLiveUrl` `:1541-1577` (trước vá). `StringUtil` ở `T640` (đã import, TX `:10`, XĐ `:7`).
  - **L2 — ô lịch sử cược XĐ: BỎ**, như Go88 (server ghi kết quả trong `game_your_bet`).
- L1 `5e696be41`: TX `T099/TXLiveController.ts:1226-1240` (Go88 `:1233-1247`), XĐ `T775/XDLiveController.ts:1538-1552` (Go88 `T774`, cùng
  dòng).
- L2 `844ea2813` bỏ, đã revert bằng `78d8580c4` (lead cổng 14/12): popup lịch sử Xóc Đĩa Live không có cột Kết quả. `T775/LSCXDLiveItem.ts`
  trùng bản build `d92db989d`.
- C-1 `7c84fc633` (Pha 3 lượt 1): `T606/GameConfigManager.ts:269`, `socketTechPlay` thành `""`. Lý do và số đo như vá C-1 của Go88.
- **Vá C-2 — Keno: bỏ socket mặc định của nhà cung cấp cũ** (Pha 3 lượt 1, lead cổng duyệt trước 14/12, xác nhận 15/12). Commit `112ad8a0e`.
  `T606/GameConfigManager.ts:221`: `kenoSocket` từ `wss://wspub-keno.ggclick.net/` thành `""`, như Go88 (`T606/GameConfigManager.ts:240` của Go88).
  - Không có đường [ĐO lượt 0, bản build `d92db989d`]:
    - `KenoController.init` (`T126/KenoController.ts:227-229`) chép `kenoSocket` vào `socketUrl`. Socket chỉ mở sau khi POST
      `urlKeno + "user/auth"` thành công (`:301-342`).
    - Profile cổng không gửi `urlKeno`, nên POST đi về chính origin và nhận 404. Mở cảnh Keno: 0 socket, 0 vi phạm CSP.
  - Nếu một ngày cổng phục vụ Keno mà không gửi `kenoSocket`: `new WebSocket("")` ở `:342` không ném lỗi. Chrome hiểu `""` là URL tương
    đối, nên mở socket về gốc của chính origin (`ws://<origin>/`) và máy chủ từ chối. Go88 đã như vậy từ gốc [ĐO 15/12 trên bản build
    `b29a73f31`: giả xác thực thành công ⇒ một socket tới `/` của chính origin, 0 vi phạm CSP].
  - **Người chơi thấy gì khác:** không.

### Đề xuất cho chủ, chưa làm

- **Bảng hũ ẩn Tài Xỉu khi quỹ dưới 1.000.000.000** (lead cổng 14/12, Pha 3 C6; người chơi thấy ⇒ phải chủ duyệt, `CLAUDE.md` §7).
  - `assets/_frompack/configJackpotsNode.json` dòng 26, 253, 441, 649: dòng Tài Xỉu (`gameIdJackpot` "100") có `"min": 1000000000`
    ở cả bốn bảng. `T588/JackpotContent.ts:79-82` ẩn một dòng khi số của nó nhỏ hơn `min`.
  - Mầm hũ Tài Xỉu chủ chốt 14/12 là 50.000.000 (V577). Vì vậy bảng hũ không hiện Tài Xỉu cho tới khi quỹ đạt 1e9 — với mức góp 1%,
    gần như không bao giờ. Icon Tài Xỉu ở sảnh vẫn hiện số (khung `10000`, Pha 3 C6).
  - Cách sửa nếu chủ muốn: hạ `min` của bốn dòng đó (ví dụ về 50.000.000), hoặc bỏ ô `min`. Sửa cấu hình, không sửa mã. Cùng đề xuất
    với `../go88/VA-CLIENT.md`.
  - Không đổi gì phía server.
- **Hai ảnh luật Phỏm ghi ngược nhau ở ù tròn, ù khan — biết, chưa vá ảnh** (lead cổng 14/12; ảnh người chơi thấy ⇒ phải chủ duyệt,
  `CLAUDE.md` §7).
  - `assets/resources/Help/luatCHoiPhom.png` (ảnh 1) ghi "Ù tròn: X10 lần tiền cược", "Ù khan: X5 lần tiền cược";
    `assets/resources/Help/luatCHoiPhom_2.png` (ảnh 2) ghi "Ù tròn: X5", "Ù khan: X10".
  - Server theo ảnh 1: 10 / 5 (lead cổng chốt 14/12, [`../SO-LUAT-NHOM-A.md`](../SO-LUAT-NHOM-A.md) §17.1). Ảnh 1 cũng khớp ảnh Sunwin.
  - Lead cổng hỏi chủ có cho thay ảnh 2 (sửa hai con số cho khớp ảnh 1) không. Chưa sửa gì. Cùng đề xuất với `../go88/VA-CLIENT.md`.

### Còn lại cho Pha 3 — host bên thứ ba trong mã game

Như bảng Pha 3 của [`../go88/VA-CLIENT.md`](../go88/VA-CLIENT.md). Đo cùng một lệnh trên hai repo (đếm thô, chưa bỏ host tài liệu):
`git grep -I -h -o -E "(https?|wss?)://[A-Za-z0-9.-]+\.[A-Za-z]{2,}" HEAD -- 'assets/*.ts' 'assets/*.js' | sed -E 's#^(https?|wss?)://##' | sort -u`
- Hitclub `c05daabee`: 68 host; Go88 `fe4bbfc2d`: 67.
- Sau vá 10 (bớt đúng `web.hit.club`): Hitclub `e62ccff6c` 67 host; Go88 `e90d121e5` 66.
- Sau gói vá 2: Hitclub `a4589828e` 67, Go88 `05420e26a` 66, không đổi (host Sportsbook còn ở chỗ khác).
- Sau C1 (chờ gói): Hitclub `45cc85cab` 65, Go88 `7f529b1e7` 64 (bớt `hit-exchange.sgame.us`, `web.hitclub.fun`).
- Chỉ Hitclub: `gamego88.club` (`taiApp`), `play.hit21.club` (`currDomain`). Chỉ Go88: `play.go88q.com` (`currDomain`).
- Lượt 2 (liên kết người chơi bấm, lead cổng chốt 15/12): số đo ở mục Pha 3 của [`../go88/VA-CLIENT.md`](../go88/VA-CLIENT.md), kèm
  những chỗ Hitclub khác. Vá C-3 (mục "Chờ gói" cuối tệp) bỏ `gamego88.club` khỏi mặc định `taiApp`.

## Bản build `7c84fc633` — gói vá 15/12 (2026-12-15)

Cùng gói với bản Go88 `6c6370ff7` (mục cuối của [`../go88/VA-CLIENT.md`](../go88/VA-CLIENT.md)); build sau Go88, lần lượt từng cổng. Bản này
gom các vá của mục "Đã vào bản build `7c84fc633` (chờ gói từ sau bản build `d92db989d`)" ở trên: VL-1, VXT-1, VXT-2, L1, C-1, C-2. L2 đã revert
(`78d8580c4`).
- Commit `7c84fc6332a586ca87bc842b8164379817c09918`, nhánh `portal/hitclub-m1`.
- Build ra thư mục ngoài dự án: `H:\clients\_build\hitclub-1512\web-mobile` (`buildPath=../_build/hitclub-1512`). Thư mục `build/` của bản
  `d92db989d` giữ nguyên tới khi bản đó được phát hành.
- **ĐÃ PHÁT HÀNH 17/12** (chủ duyệt; NHAT-KY "Lead: phát hành hai bản client ứng viên"). Trước đó: Lead cổng gom với bản Go88, trình chủ. Chủ duyệt trực tiếp.

### Kết quả build và trình duyệt (bản build `7c84fc633`, 2026-12-15)

Build bằng dòng lệnh như bản Go88 (`platform=web-mobile;debug=false;md5Cache=true;buildPath=../_build/hitclub-1512`), 03:13:27–05:29:54,
exit 0. Khoá `editor-build` của văn phòng chung do làn giữ; chỉ một editor chạy.
- Tải máy (mẫu 5 phút, 28 mẫu): CPU trung vị 83,5 %, 11 mẫu từ 90 % trở lên; RAM trống 0,6–8,2 GB trên 31,8 GB; editor dùng tới 8,8 GB.
- Kiểm trước build đạt hết: editor chính hãng, cây sạch, `temp/` đã xoá.
- Kiểm sau build đạt:
  - builtin-extensions không đổi; HEAD không đổi; cây sạch;
  - nhật ký 1 037 dòng, "Generating html" đúng 1 lần, 0 dòng `error` / `failed` ngoài các dòng đã biết, 58 gói;
  - 12 325 tệp, 0 dấu `RB_INIT` / `rbInitialization` / `RB1003`;
  - `index.html` không script nội tuyến, 8 `script src` đều có tệp;
  - `app-config.json` ở gốc, không có `IPMaster1`; không `config-enc-v2.json`, không wasm; bản build không mang profile `/ahit`.
- Bảng băm. Lệnh: `cd H:/clients/_build/hitclub-1512/web-mobile && find . -type f -print0 | LC_ALL=C sort -z | xargs -0 sha256sum -b > ../sha256.txt && sha256sum ../sha256.txt`
  ⇒ `d5e7a35cb51b5634a9fb35181d7d32335bd773c4aba46bb0a5edba01492f9c77`. Băm lại sau mọi lượt trình duyệt: không đổi.
- So với bản build `d92db989d` (bảng `241d60ee…`):
  - 12 316 tệp trùng từng byte, engine trùng;
  - khác nội dung: `index.html` (trỏ tên băm mới của `main` và `settings`);
  - đổi tên băm: 8 tệp cũ thành 8 tệp mới: `main.*.js`, `settings`, index và config của ba bundle `main`, `lieng`, `xito`;
  - đúng các bundle chứa 5 tệp nguồn đổi từ `d92db989d`: `T099/TXLiveController.ts`, `T775/XDLiveController.ts`,
    `T606/GameConfigManager.ts` (bundle `main`), `LiengController.ts`, `XiToController.ts`.
- Thư mục `build/` của bản `d92db989d` băm lại sau build: vẫn `241d60ee…`, trùng từng dòng.

Trình duyệt dưới CSP cổng như bản Go88, `127.0.0.1:8093`, mỗi lượt nạp trang mới; module đọc bằng `window.__require`.
- C-1, trước (bản `d92db989d`) / sau (bản này):
  - `GameConfigManager.socketTechPlay`: `gs.gameland.vip` / rỗng. `WSTechPlayHandle.urlServer`: `gs.gameland.vip` / rỗng.
  - Đường mã có chạy: ở cả hai bản, TX Live và XĐ Live gọi `connectSocket()` 1 + 1 lần, `sendData` 2 lần; 0 WebSocket, 0 vi phạm CSP,
    0 yêu cầu ra ngoài origin.
- C-2, trước / sau:
  - `GameConfigManager.kenoSocket`: `wspub-keno.ggclick.net` / rỗng.
  - Cảnh Keno với xác thực giả thành công: trước, một socket tới `wss://wspub-keno.ggclick.net/` (bộ kiểm chặn, không mở); sau, một
    socket URL `""` về chính origin, như ghi ở mục C-2. 0 vi phạm CSP ở cả hai.
- Dấu trong bundle `main`: bản cũ có `this.socketTechPlay="wss://gs.gameland.vip/socket"` và `this.kenoSocket="wss://wspub-keno.ggclick.net/"`;
  bản này `this.socketTechPlay=""` và `this.kenoSocket=""`. Còn lại như bản cũ: 2 `rootUrl` `gs.gameland.vip` (API TX Live / XĐ Live, REST
  đi về chính origin) và mặc định riêng `e.socketUrl` của `KenoController` (bị `kenoSocket` ghi đè ở `init`, mục C-2).
- VL-1 (9 bàn), VXT-1, VXT-2, L1: kết quả trùng từng ô với bản Go88 `6c6370ff7` (cùng ba kịch bản; 102, 71 và 85 ô, 0 ô khác).
- Quét cảnh và ghim C-4 (mục C-4 cạnh V14 của [`../go88/VA-CLIENT.md`](../go88/VA-CLIENT.md)):
  - 7 trang, 52 cảnh chạy, 50 nạp được: 53 tên của lượt 0, bỏ `R3998`.
  - Mỗi lượt khởi động: 0 vi phạm CSP, 0 yêu cầu ra ngoài origin.
  - Đúng 1 vi phạm CSP: `SbLogin`, `connect-src`, `gali.sb21.net`, `/setting`. Yêu cầu ra ngoài origin duy nhất là chính XHR đó.
    Ghim: ĐẠT.
  - Đột biến:
    - thêm một `fetch` tới host lạ ⇒ ĐỎ (vi phạm lạ, yêu cầu lạ);
    - bỏ trang có `SbLogin` ⇒ ĐỎ (vi phạm đã biết 0 lần; `SbLogin` không nạp; 45 cảnh, cần 50);
    - chạy lại bộ thật ⇒ ĐẠT.
- Các mục [CHƯA ĐO] của lượt 0, đo lại:
  - `g9967`, `ChanScene`: vẫn Cocos 1209, không có trong bản build.
  - `R3998` và phần sau cảnh nạp của Ktek: vẫn **[CHƯA ĐO]**, như Go88. Đo được khi bản build chạy trên một cổng có backend.

### Đã phát hành 26/12 trong gói X (chờ gói từ sau bản build `7c84fc633`)

Mỗi vá một commit trên nhánh `portal/hitclub-m1`, sau `7c84fc633` (lead cổng duyệt 15/12). Các vá chung với Go88: lỗi, vá, dòng
"Người chơi thấy gì khác", cách kiểm và kết quả Preview ghi ở mục "Đã phát hành 26/12 trong gói X (chờ gói từ sau bản build `6c6370ff7`)" của
[`../go88/VA-CLIENT.md`](../go88/VA-CLIENT.md); Hitclub ra cùng số. C-3 chỉ có ở Hitclub. Đã phát hành 26/12.
- "Trước" là bản build chưa vá `7c84fc633` (`127.0.0.1:8093`); "sau" là Preview 15/12 trên HEAD của nhánh, sau Go88 trong cùng khoá
  `editor-build` (05:56–06:28). Sau lượt editor: builtin-extensions không đổi; `settings/project.json` trả về cảnh khởi động `current`; cây
  sạch.
- TLDL (Đếm Lá) `c49550542`: `subgames/tldl/scripts/T737/TLDLController.ts` (Go88 `T736`), cùng dòng: điều kiện `:1036`, chú thích
  `:1033-1035`. Preview: lượt đầu không kết luận (chờ 4 s, chưa thấy chữ ăn trắng); lượt lại chờ `endGame` (6 417 ms): chữ của A hiện, 0
  hiệu ứng cóng / thối. Ván thường: 2, như trước.
- **Vá C-3 — `taiApp` mặc định không còn trỏ tên miền Go88 của chủ cũ** (Pha 3 lượt 2; lead cổng chốt 15/12). Commit `d5574792a`. Tệp
  `T606/GameConfigManager.ts`.
  - Lỗi: mặc định `taiApp = "https://gamego88.club/"` (trước vá `:140`; mục "Ghi nhận, không sửa" ở trên). Profile chỉ ghi đè khi có
    `app_info.download_url` (`:798-800`); cổng không gửi `download_url` (từ 26/12 `app_info` chỉ có `brandCode`). Các chỗ đọc `taiApp`:
    `T592/LoadingScene.ts:989`, `T592/LoadingSceneWebcc.ts:578`, `T615/PopupDownloadApp.ts:51`, `T615/PopupDownloadAppLoyalty.ts:23`, `:40`.
  - Vá: `taiApp = ""` (`:142`, chú thích `:140-141`), như Go88 từ gốc.
  - **Người chơi thấy gì khác:** nút tải app (nếu tới được) không còn mở `gamego88.club`; xử như Go88.
  - Đo: bản build `7c84fc633` ⇒ `taiApp` là `https://gamego88.club/`; Preview sau vá ⇒ `""`. Go88 (bản build `6c6370ff7` và Preview) ⇒ `""`.
- D-3 `d604683b5`: `T627/LayerLoyalty.ts` (Go88 `T626`), cùng dòng: `claimReward` `:247`, nhánh web `:269-271`. Chữ và hàm toast lấy từ
  `T627/PopupUserInfo.ts:262`, `:272`. Tab VIP ẩn như Go88 (`T627/LoyaltyConfigManager.ts:13`, `T627/PopupUserInfo.ts:161-163`); 2 lần GET
  `/loyalty/ext/v1/profile` (`T627/LoyaltyService.ts:66`), 404 lúc đó; backend phục vụ từ 26/12.
- **D-1 `7c3bbf652`** — cùng hành vi với Go88, mã khác vì `initSupportButtons` của Hitclub khác. Tệp `T589/LobbyViewController.ts`.
  - Trước vá: `initSupportButtons` (`:622-631` sau vá) gọi `setSupportButton` (`:637-643` sau vá), hàm này chỉ chạy khi liên kết khác rỗng (`t && e`)
    nên với `""` không đụng gì. `IconFb`, `IconTelegram` có `interactable` false sẵn trong prefab sảnh (transition SCALE, không autogray) ⇒
    trông bình thường, bấm không ăn.
  - Vá: sau các lời gọi `setSupportButton`, `portalHideEmptySupportLink` (`:628-630` gọi, hàm `:632-636`) đặt `node.active = trim().length > 0`
    cho Telegram và Facebook (cùng phép thử của bản gốc). `onClickMenuListHoTro` (`:1435-1446`) và `portalSupportLinksHidden`
    (`:1447-1451`) như Go88. Toast lấy chữ và hàm của `T627/PopupUserInfo.ts:262`.
  - Khung `boderHoTro` của Hitclub (node `BgClose copy`, có Layout) chứa `IconTelegram` và `IconFb`; `iconViber`, `IconMessenger` tắt sẵn.
  - Preview: profile rỗng ⇒ hai icon ẩn; bấm "Cộng đồng" ⇒ toast, khung đóng; `support247` của popup banner ⇒ toast. Đối chứng có `urlFp` ⇒
    khung chỉ có `IconFb` (trước: `IconTelegram` và `IconFb`), bấm mở đúng URL.
  - Ảnh trong `H:\clients\_anh-preview\l2-d1\`: `hit-menu-truoc.png`, `hit-hotro-truoc.png` (trước: khung có Telegram và Facebook bấm không
    ăn), `hit-congdong-sau.png` (sau: toast).
- JP `6121d0047`: `T588/JackpotsNode.ts`, cùng dòng với Go88 (`:88`, chú thích `:85-87`). Preview: khung 1 và 3 mỗi khung 29 lần gọi nhãn,
  0 lỗi; trước: TypeError, 0 lần.
- B5.3 `c67e138c7`: `build-templates/web-mobile/app-config.json` thêm `"IPMaster1": "/ws/banca"`, cùng byte với Go88 `68860225c`. Lý do, người
  chơi thấy gì khác và cách kiểm: mục B5.3 của Go88. V17 của Hitclub là `a4589828e` (trong bản build từ `a4589828e`).
- **Vá C7b-(c) — ô sảnh thiếu ảnh vẽ ô mặc định có tên, như Go88** (làn Live đời B nêu, §2.11 `THIET-KE-C5-DOI-B.md`; lead cổng chốt 15/12:
  Hitclub làm, phông cách (i); Go88 không vá, mục C7b-(c) của [`../go88/VA-CLIENT.md`](../go88/VA-CLIENT.md)). Commit `e2f08bed6`.
  - Lỗi: sảnh của cổng (`configLobby.lobbyInfo`, bước C7b) mang ba bàn C5 mà `_atlas/Hit_IconGame` không có ảnh: 321 Xóc Đĩa BigWin, 327 Tài
    Xỉu Jackpot, 323 Bầu Cua Live. `initGameIcons` gán `getSpriteFrame(icon)` cả khi không có frame ⇒ ô trống, chỉ còn nhãn LIVE, mà vẫn
    nhấn mở được bàn. Hitclub không có `addIconDefault`, atlas không có `iconDefault`; Go88 có cả hai.
  - Vá:
    - `_atlas/Hit_IconGame.png`: chép frame `iconDefault` của Go88 (`_atlas/gameIcon.png`, `{{2,1799},{291,162}}`, không chữ, không thương
      hiệu) vào `{{2,2015},{291,162}}`. Atlas không còn chỗ trống, nên ảnh nới phía dưới từ 2243×2013 lên 2243×2177; điểm ảnh cũ trùng từng
      điểm. Lưu lại PNG mức nén 9: 7 159 421 → 7 138 189 byte.
    - `Hit_IconGame.plist`: thêm frame `iconDefault`, `size` mới. `Hit_IconGame.plist.meta`: thêm subMeta `iconDefault` (uuid mới
      `aef36c67-da18-46af-a7c1-24db7a6be5f6`, viền chín ô trên 82 / dưới 68 như Go88), chiều cao 2177; `Hit_IconGame.png.meta`: chiều cao 2177.
    - `T589/LobbyViewController.ts`: thêm `@property(cc.Font) commonFont` (`:143-146`); nhánh ô sprite (`:413-422`) có frame thì gán như cũ,
      không có thì gọi `addIconDefault`; `addIconDefault` chép nguyên của Go88 (`:493-523`; Go88 `:648-676`).
    - `_frompack/NewLobby.prefab`: thêm ô `commonFont` của `LobbyViewController`, trỏ phông Font-export (`6586acd7-…`, prefab đã dùng 13 lần).
      Không đổi tên thuộc tính, hàm hay uuid nào.
  - **Người chơi thấy gì khác:** ô bàn C5 không có ảnh hiện khung đỏ sẫm viền vàng với tên bàn, như ô thiếu ảnh của Go88, thay vì ô trống
    chỉ có nhãn LIVE. Ô có ảnh như cũ. Hai ô đóng gói thiếu frame (`kts_9967` ThanXa, `vgcg_15` Cao Rua) không nằm trong tab nào, nên vẫn
    không hiện.
  - Ba ô 321 / 327 / 323 chỉ lên sảnh khi server bật hằng `HitclubReleaseDrawsDefaultTile` (làn Live). Khi chủ phát hành bản build mang vá
    này: báo lead cổng để server bật CÙNG đợt (mục theo dõi ở đầu tệp, làn Live ghi). 17/12: 321 về từ vá X1; commit bật hằng nằm trên
    nhánh `client/goi-x`, đi cùng bản build `7800956ec`.
  - Kiểm (Preview 15/12, khoá `editor-build` 09:05–09:20; "trước" là bản build `7c84fc633`). Sảnh dựng như server C7b gửi
    (`SimmsJsonLobby.Build` của làn Live, Hitclub có ô mặc định): 64 ô đóng gói, 8 ô C5 ở cuối, khối C5 sau `line` đầu của `live` và
    `allGame`. Tab Live:
    - trước: 321 / 327 / 323 sprite null, ô trống chỉ có nhãn LIVE; bản build không có `addIconDefault`;
    - sau: ba ô `iconDefault` 276×429, nhãn đúng tên bàn, phông Font-export. Năm ô có ảnh giữ frame (`icon_tp_rongho_big`,
      `icon_tp_baccaratBigWin_big`, `icon_tp_baccaratLongBao_big`, `icon_tp_sicboBigWin_big`, `icon_tp_rouletteBigWin`), không nhãn;
    - `addIconDefault` được gọi 5 lần, lần nào frame cũng không có trong atlas (3 ô C5, `kts_9967`, `vgcg_15`); 37 / 37 ô đóng gói có frame hiện
      đúng frame của nó;
    - sau commit, so commit cha và commit vá: 62 / 62 subMeta cũ trùng nguyên (kể cả uuid), chỉ thêm `iconDefault`; uuid atlas và ảnh không đổi;
    - TS 0 lỗi; không CR, không BOM; builtin-extensions không đổi; cây sạch.
    - Ảnh trong `H:\clients\_anh-preview\c7b\`: `hit-truoc.png`, `hit-sau.png`; `go88-o-mac-dinh.png` (bản build Go88 `6c6370ff7`, cùng kiểu sảnh
      server); `so-sanh-o-mac-dinh-go88-hit.png` (ô Tài Xỉu Jackpot: trái Go88, phải Hitclub; nhãn LIVE là của từng client).
- D-CAM `58165b1f8`: `subgames/ktek_fish_1999/scripts/T224/gfTouchListener.js`, cùng tệp và cùng dòng với Go88 (`:131`, chú thích
  `:127-129`). Lỗi, vá, người chơi thấy gì khác và cách kiểm: mục D-CAM của Go88. Trước (bản build `7c84fc633`) / sau (Preview): cùng số
  với Go88.
- FAQ-1 `f65a29fbc`: `T616/PopupFAQRemote.ts`, cùng dòng với Go88 (`:166`, chú thích `:161-164`). Mục FAQ-1 của Go88; trước (bản build
  `7c84fc633`) / sau (Preview): cùng số với Go88.

### Đã phát hành 26/12 trong gói X (chờ gói từ sau bản build `7c84fc633`) — C8 của làn Live đời B

Cùng ba vá V-C8-1, V-C8-2, V-C8-3 với mục cùng tên của [`../go88/VA-CLIENT.md`](../go88/VA-CLIENT.md): lỗi, vá, người chơi thấy gì khác và
cách kiểm ghi ở đó (lead cổng duyệt 15/12; [`../THIET-KE-C5-DOI-B.md`](../THIET-KE-C5-DOI-B.md) §2.13). Đã phát hành 26/12.
Dòng dẫn là của `7c84fc633`; bốn tệp không đổi tới HEAD `58165b1f8` của nhánh. Ở Hitclub chỉ khác:
- V-C8-1, V-C8-3: `T067/C5GameAdapter.ts` trùng Go88 từng dòng, trừ đường import (`:3`, `:9-10`, `:13`) và một chú thích (`:552`)
  ⇒ cùng dòng: `C5Game` `:20-28`, `C5_SCENE` `:29-37`, `C5_SCENES` `:38`, `C5_SCENE_GAME` `:39-47`, `FALLBACK` `:49-134`, bộ nghe
  `:177-212`, `tableSet` `:305-315`.
- V-C8-2: `SceneName` ở `T063/GameDefine.ts:139-145` (thêm `C5TaiXiuJackpot` sau `C5Roulette`, `:145`); danh sách tên `N` ở
  `T609/PopupSetting.ts:33`, dùng ở `:242`.
- 🔴 Công tắc 327 mở trên hai cổng khi chủ phát hành bản build mang V-C8-1 (cả Go88 và Hitclub); tới lúc đó giữ đóng.
- Làn Client, 15/12: commit `3af144a63` trên `portal/hitclub-m1`, cùng ba vá như Go88 `fd806d6ac`. Dòng sau vá: `C5GameAdapter.ts` cùng
  dòng với Go88; `T063/GameDefine.ts:147` (chú thích `:146`); `T609/PopupSetting.ts:33`. Kiểm: cùng kịch bản, trước (bản build `7c84fc633`)
  / sau (Preview) cùng số với Go88 (mục cùng tên của Go88), kể cả hai chỗ khác đặc tả và khoá FAQ `c5TaiXiuJp` của bàn TXJ.

### Đã phát hành 26/12 trong gói X (chờ gói từ sau bản build `7c84fc633`) — V7 Volta của làn Live đời B

Cùng ba vá V-VO-1, V-VO-2, V-VO-3 với mục cùng tên của [`../go88/VA-CLIENT.md`](../go88/VA-CLIENT.md): lỗi, vá, người chơi thấy gì khác và
cách kiểm ghi ở đó (lead cổng duyệt 15/12; [`../THIET-KE-VOLTA-DOI-B.md`](../THIET-KE-VOLTA-DOI-B.md) §7 V7). Đã phát hành 26/12.
- Ba vá đầu của V7 trong plan đã làm: V14 (`a1e93410e`), có trong bản phát hành `a4589828e`. Vì vậy sau V6 Volta vào được trên Hitclub, chỉ
  thiếu ba vá này (giao diện).
- Dòng dẫn là của `7c84fc633`; năm tệp không đổi tới HEAD `3af144a63` của nhánh. Ở Hitclub chỉ khác:
  - mã Volta trùng Go88 từng dòng, trừ đường import và số thư mục: `T125/VoltaPlugin.ts` (cùng thư mục), `T752/VoUserInfo.ts`,
    `T763/VoVoltaController.ts`, `subgames/vo/scripts/T756/VoChatController.ts` ⇒ cùng dòng;
  - V-VO-1: `MiniGameNode.onLoginMiniSuccess` ở `T589/MiniGameNode.ts:910-913`; `SceneName.Volta` ở `T063/GameDefine.ts:112`;
  - V-VO-3: `T642/CommonPrefabsManager.ts` khác dòng: lớp "đang tải" `TOP + 1e4` ở `:216`, popup chữ `TOP + 1e3` ở `:360`, `:400`, tự tắt ở
    `:229-232`. Vá vẫn ở `T763/VoVoltaController.ts:419-420`.
- Công tắc 313 (lead cổng 15/12): mở trên hai cổng sau khi backend V4 + V5 + V6 deploy, không chờ ba vá này.

### Đã phát hành 26/12 trong gói X (chờ gói từ sau bản build `7c84fc633`) — Bầu Cua Bonus 97 (đợt 3, chat #9)

Cùng bốn vá V-BCB-2, V-BCB-3, V-BCB-4, V-BCB-5 với mục cùng tên của [`../go88/VA-CLIENT.md`](../go88/VA-CLIENT.md): lỗi, vá, người chơi
thấy gì khác và cách kiểm ghi ở đó. Lead gốc 16/12: làn game không sửa repo client. Đã phát hành 26/12, trừ V-BCB-5.
🔴 Vào được game trên client thật cần V-BCB-4 và V-BCB-5.
- **V-BCB-5 KHÔNG LÀM** (lead gốc 17/12, phiếu gói X): sảnh do server phát đã có ô `vgmn_97`. V-BCB-2/3/4 ở bản build `7800956ec` (mục
  cuối tệp).
- Dòng dẫn đọc ở HEAD `4902cd4a6` của `portal/hitclub-m1`. Mã game trùng Go88 từng dòng (hợp đồng §0), chỉ khác số thư mục:
  - bundle `T009/…` thay `T010/…` (Controller, Config, ChatController, ChipSelectorItem), `T012/…` thay `T013/…` (ChipItem, Statistic) —
    cùng dòng;
  - `assets/scripts/T014/BauCuaBonusBXHItem.ts:29` và `assets/scripts/T015/BauCuaBonusPopupPlayerListItem.ts:25` thay `T015/…`, `T016/…`;
  - `T607/RMCAppInfoConfig.ts:5-7`, `T117/GbBrandChecker.ts:2`, `:20` cùng dòng;
  - `SceneName.BauCuaBonus` ở `T063/GameDefine.ts:131`; `_bundle/GameBundleConfig.ts:8` cùng dòng.
- V-BCB-5: thêm cùng ô vào cuối `lobbyInfo` (sau `lcvv_10011_vivo`). Spine `icon lobby 4` có `baucuabonus` [ĐO 16/12]; Hitclub đã dùng
  `icon lobby 4` cho `vgmn_889`, `vgmn_108`.

### Đã phát hành 26/12 trong gói X (chờ gói từ sau bản build `7c84fc633`) — Lô Đề Siêu Tốc MD5 (2303), làn lode2303

Cùng ba vá L1, L3, L8 của mục cùng tên ở [`../go88/VA-CLIENT.md`](../go88/VA-CLIENT.md) (hợp đồng `HOP-DONG-LO-DE.md` mục 13: không khác
trên dây; socket ở `T643/` thay `T642/`). Đã phát hành 26/12.

### Đã phát hành 26/12 trong gói X (chờ gói từ sau bản build `7c84fc633`) — Keno 2415 (K1, K2, K4, K5, K6) của làn Keno 2415

Cùng năm vá với mục cùng tên của [`../go88/VA-CLIENT.md`](../go88/VA-CLIENT.md): lỗi, vá, người chơi thấy gì khác và cách kiểm ghi ở đó
(hợp đồng [`../go88/HOP-DONG-KENO.md`](../go88/HOP-DONG-KENO.md) mục 8). Làn Keno 2415 chỉ đọc client: làn Client làm commit. Đã phát hành 26/12.
🔴 **K2 là vá bảo mật**, đi đầu gói: lead giữ công tắc 2415 ĐÓNG tới khi K2 được phát hành (16/12).
- K3 của hợp đồng đã làm: vá C-2 ở trên (`112ad8a0e`, trong bản build `7c84fc633`).
- Dòng dẫn là của HEAD `4902cd4a6` của nhánh `portal/hitclub-m1` (đọc 16/12, bằng `git show`). Mã Keno của Hitclub trùng Go88 trừ dòng của
  `T126/KenoController.ts` (dòng ≤ 148 giống; Go88 150–1002 = Hitclub trừ 1; Go88 ≥ 1005 = Hitclub trừ 2; hợp đồng mục 0):
  - K2: `onPlayWebView` ở `T126/KenoController.ts:917-921`; `Keno.fire:9982` (node `PlayWeb`), `:12113` (handler) — cùng dòng Go88;
  - K1: `TableCellKetQuaCuoc.ts:34`, `PopupKetQuaCuoc.ts:91-92`, `T640/StringUtil.ts` — cùng dòng Go88;
  - K4: vòng câu chúc ở `T126/KenoController.ts:1049`;
  - K5: `case 1211` ở `T126/KenoController.ts:695-696`; khuôn Lô Đề cùng chỗ Go88 (`T590/LodeController.ts:1246`, `case 1111`);
    `ChatKenoController.ts:100-103` cùng dòng;
  - K6: `T126/KenoController.ts:69-70`, cùng dòng Go88.

### Đã phát hành 26/12 trong gói X (chờ gói từ sau bản build `7c84fc633`) — Bát Môn (601), làn Bát Môn + Tam Hoa

Cùng vá V-BM-2 với mục cùng tên của [`../go88/VA-CLIENT.md`](../go88/VA-CLIENT.md): lỗi, vá, người chơi thấy gì khác và cách kiểm ghi ở đó
(hợp đồng [`../go88/HOP-DONG-BAT-MON.md`](../go88/HOP-DONG-BAT-MON.md) §12, BM2). Lead gốc 17/12: vào gói client X; làn game không sửa repo
client. Đã phát hành 26/12.
- Dòng dẫn đọc ở HEAD `2deca15b2` của `portal/hitclub-m1`. `assets/scripts/T058/EightGateController.ts:374-375` và `:1058-1062`, bảng chữ
  `subgames/eightgates/_frompack/8Gates_Localization.csv:17`: cùng dòng Go88 (hợp đồng §0, 30 tệp 0 khác).
- Khác Go88 duy nhất: `CommonPrefabsManager` ở `T642/CommonPrefabsManager.ts`, `showLoading` `:209` (Go88 `T641/…:208`); cùng hành vi
  tự tắt sau 20 s. Câu console của cách kiểm dùng tên lớp nên giữ nguyên.

### Đã phát hành 26/12 trong gói X (lần build cuối) — Bát Môn (601) V-BM-4, làn Bát Môn + Tam Hoa

Cùng vá V-BM-4 với mục cùng tên của [`../go88/VA-CLIENT.md`](../go88/VA-CLIENT.md): lỗi, vá (bốn chỗ), người chơi thấy gì khác và cách
kiểm ghi ở đó (hợp đồng [`../go88/HOP-DONG-BAT-MON.md`](../go88/HOP-DONG-BAT-MON.md) §9, §12, BM6). Lead gốc 17/12: **không** vào gói X,
vào gói client kế; làn game không sửa repo client. **26/12: vào lần build cuối của gói X**, commit `fabe8ebb9` (mục cuối tệp).
- Dòng dẫn đọc ở HEAD `7800956ec` của `portal/hitclub-m1` (đã có V-BM-2). `assets/scripts/T058/EightGateController.ts` `:42-47`, `:204-207`,
  `:211-221`, `:329-344`, `:402-410`, `:737-767`, `:827-832`, `:930-932`: cùng dòng Go88 HEAD `cea147504` (dòng 280–1300 của hai tệp chỉ khác
  một dòng chú thích của V-BM-2, dòng 376). `T606/GamePlayManager.ts`: cùng đường dẫn, câu console giữ nguyên.
- Khuôn 3012 ở Hitclub: `subgames/baucuabonus/scripts/T009/BauCuaBonusController.ts` (Go88 `T010/…`), cùng dòng: `noMoreBet` `:624-629`,
  bật lại ở `23005` `:180`.

### Đã phát hành 26/12 trong gói X (chờ gói từ sau bản build `7c84fc633`) — Cào Rùa 604: W-a, tiền thưởng J♥Q♥K♥ (làn Catte + Cào Rùa)

Cùng vá W-a với mục cùng tên của [`../go88/VA-CLIENT.md`](../go88/VA-CLIENT.md): lỗi, vá, người chơi thấy gì khác và cách kiểm ghi ở đó
(hợp đồng [`../go88/HOP-DONG-CAO-RUA.md`](../go88/HOP-DONG-CAO-RUA.md) §8, §15: bundle `bacay` giống Go88 trừ dòng `import`). **26/12: vào
lần build cuối của gói X**, commit `5ae4efb7b` (mục cuối tệp).
- Tệp `subgames/bacay/scripts/T001/BaCayController.ts`, cùng dòng Go88 (`:781-790`; hiệu ứng `:722`, `:890`, `:961`; `:1160-1162`);
  `scripts/T608/PlayerView.ts:420-422` cùng dòng. Đọc ở HEAD `7800956ec` của `portal/hitclub-m1`; không đổi từ bản phát hành `7c84fc633`
  (`git diff` rỗng), hai phép cộng có trong `assets/bacay/index.926e1.js` của bản đó [ĐO 17/12]. Bản ứng viên ở
  `H:\clients\_build\hitclub-1712` có cùng `bacay/index.926e1.js` ⇒ chưa có vá này.

### Đã phát hành 26/12 trong gói X (chờ gói từ sau bản build `7c84fc633`) — Tam Hoa (602) V-TH-1, làn Bát Môn + Tam Hoa

Cùng vá V-TH-1 với mục cùng tên của [`../go88/VA-CLIENT.md`](../go88/VA-CLIENT.md): lỗi, vá (năm chỗ đọc, bốn dòng import), người chơi thấy
gì khác và cách kiểm ghi ở đó (hợp đồng [`../go88/HOP-DONG-TAM-HOA.md`](../go88/HOP-DONG-TAM-HOA.md) §12, TH1, câu 11). Lead gốc 17/12: vào
gói client X; làn game không sửa repo client. **26/12: vào lần build cuối của gói X bằng cách vá khác**, commit `5bfa739cf` (mục cuối tệp).
🔴 Không có vá này thì không mở được game ⇒ công tắc 602 ĐÓNG tới khi gói X phát hành.
- Dòng dẫn đọc ở HEAD `7800956ec` của `portal/hitclub-m1` (đã có V-BCB-4). `DWChatController.ts:6`, `:22`; `DWConfig.ts:3`, `:15`, `:19`;
  `DWMD5.ts:6`, `:36`; `DWPopupPlayerListItem.ts:2`, `:24`: cùng đường dẫn, cùng dòng Go88 [ĐO 17/12, `grep -n`]. `getBrandCodeConfigOrG0`
  ở `assets/scripts/T607/RMCAppInfoConfig.ts:10-13`, `T117/GbBrandChecker.ts:2`, `:20`: cùng dòng. `grep -c "getBrandCodeConfig()"` toàn
  `assets` = 41 trước vá, như Go88 ⇒ 36 sau vá.

## Bản build `7800956ec` — gói X 3.27 (2026-12-17)

Cùng phiếu và cùng các vá với mục "Bản build `cea147504` — gói X 3.27" của [`../go88/VA-CLIENT.md`](../go88/VA-CLIENT.md): lỗi, vá, người
chơi thấy gì khác, công cụ và kiểm ghi ở đó; dưới đây chỉ ghi chỗ Hitclub khác. Build sau Go88, không chạy hai editor cùng lúc.
**Trạng thái: ĐÃ PREVIEW, ĐÃ BUILD (`hitclub-1712`), ĐÃ KIỂM (mục kết quả dưới); CHƯA PHÁT HÀNH** (chỉ chủ duyệt phát hành; làn không rsync).
- Commit `7800956ec` trên `portal/hitclub-m1` (chưa push). Bản build trước là `7c84fc633` (`hitclub-1512`, build 05:29 15/12).
- Mười commit đầu sau `7c84fc633`, đã kiểm ở mục "Chờ gói" của chúng (kiểm lại trên bản build ở bước kiểm sau build): `c49550542` Đếm Lá,
  `d5574792a` C-3, `d604683b5` D-3, `7c3bbf652` D-1, `6121d0047` hũ sảnh không có dòng Thần Tài, `c67e138c7` B5.3, `e2f08bed6` C7b-(c),
  `58165b1f8` D-CAM, `f65a29fbc` FAQ-1, `3af144a63` V-C8-1/2/3. Gói X, sau `3af144a63`:

  | Commit | Vá |
  |---|---|
  | `622d4c7d5` | V-VO-1, V-VO-2, V-VO-3 |
  | `29c906ac1` | K2 |
  | `dcea53a12` | K1, K4, K5, K6 |
  | `1c022e47c` | L1, L3, L8 |
  | `c1ef5777d` | V-BCB-2, V-BCB-3, V-BCB-4 |
  | `36a85a0a4` | W-PH1 |
  | `88f5ec881` | VL-2 (X2 của 3.27) |
  | `9518ed716`, `d3deb9999` | X1 (3 khung ô 321, rồi 9 khung) |
  | `7800956ec` | V-BM-2 |

- Không làm (lead gốc 17/12): V-BCB-5, L-RI1 (Hitclub vốn không bị), V-BM-3.
- Reword 17/12, như Go88 (cây từng commit giữ nguyên, diff 0). Cũ → mới: `4902cd4a6` → `622d4c7d5`, `c0e372cc5` → `29c906ac1`,
  `c3e89361b` → `dcea53a12`, `58e9d25cc` → `1c022e47c`, `c9b9ae4be` → `c1ef5777d`, `2e6660d65` → `36a85a0a4`, `de367fd5c` → `88f5ec881`,
  `2deca15b2` → `9518ed716`, `277630339` → `d3deb9999`, `92506fb1f` → `7800956ec`. Dòng dẫn "ở `4902cd4a6`" trong các mục trên vẫn đúng ở
  `622d4c7d5`.
- Dòng dẫn là của `7800956ec`. Mã các vá trùng Go88 từng dòng, trừ:
  - W-PH1: `T631/WarningPhishingLiveStreamViewController.ts:116-121` (Go88 `T630/`);
  - V-BM-2: `T058/EightGateController.ts:374-382`, nút `:1065-1069`, chữ `NoDataFound` ở
    `subgames/eightgates/_frompack/8Gates_Localization.csv:17`: cùng dòng Go88. Vòng tải tự tắt sau 20 s ở `T642/CommonPrefabsManager.ts:229`;
  - VL-2: `subgames/lieng/scripts/T585/LiengController.ts`, cùng dòng Go88;
  - X1: atlas `_atlas/Hit_IconGame.png` / `.plist` / `.plist.meta` / `.png.meta`. Trang 2243×2177 → 2526×2177 (`9518ed716`) → 2810×2177
    (`d3deb9999`); bộ nhớ RGBA 19,5 MB → 24,5 MB. `verify-x1.py`: 63/63 rồi 66/66 frame cũ trùng điểm ảnh, 3/3 rồi 9/9 khung mới bằng PNG
    giao; bốn đột biến ĐỎ. Server (`bc74ff49f`): `ArtMissing` của Hitclub còn `kts_9967`, `vgcg_15`, `chan`.
- 26 tệp chữ đổi từ `3af144a63`: LF, không BOM. Biên dịch TS 0 lỗi.

### Kiểm bằng Preview (17/12)

Cùng kịch bản, cùng cách chạy với Go88. Trước: bản build `7c84fc633` (`H:\clients\_build\hitclub-1512`, CSP cổng). Sau: Preview trên
`7800956ec` (`settings/project.json` mở thẳng Login trong lúc Preview, rồi trả về `"current"`, không commit). **Mọi ô của bảng Go88 ra
cùng kết quả**, trước lẫn sau (so tệp kết quả bằng máy; chỉ câu K4 hai dòng khác, vì được chọn ngẫu nhiên), trừ X1:
- X1 trước: atlas 62 frame, 0/12 frame mới, trang 2243×2013 (18,1 MB). Bản 1512 build trước C7b-(c), nên chưa có `iconDefault`; nguồn ngay
  trước X1 là 2243×2177.
- X1 sau: 75 frame, 12/12, rect khớp plist 13/13 (kèm `icon_tp_rongho_big`, frame xoay, vẽ đúng chiều), trang 2810×2177.
- Ảnh: `H:\clients\_anh-preview\goi-x\hit-prev-sau-x1.png`, đối chứng `hit-build-truoc.png`.

### Kết quả build và kiểm (bản build `7800956ec`, 2026-12-17)

Build bằng dòng lệnh như Go88 (`platform=web-mobile;debug=false;md5Cache=true;buildPath=../_build/hitclub-1712`), sau khi build Go88 xong:
10:21:29–12:37:33, exit 0. Khoá `editor-build` do làn giữ; một editor. `temp/` đã xoá trước build.
- Ra thư mục mới `H:\clients\_build\hitclub-1712\web-mobile`. `hitclub-1512` không đổi: `sha256sum -c` theo bảng của nó đạt, bảng vẫn
  `d5e7a35c…`.
- Tải máy (mẫu 5 phút, 27 mẫu): CPU trung vị 77 %, 7 mẫu từ 90 % trở lên; RAM trống 4,1–27,6 GB; editor dùng tới 25,2 GB.
- Kiểm trước build (`buildcheck.py pre`) và sau build (`buildcheck.py post`) đạt hết, như Go88:
  - nhật ký 1 037 dòng, "Generating html" đúng 1 lần, 0 dòng `error` / `failed` ngoài các dòng đã biết, 58 gói;
  - 12 325 tệp, 0 dấu `RB_INIT`; `index.html` không script nội tuyến, 8 `script src` đều có tệp;
  - `app-config.json` ở gốc, `IPMaster1` = `"/ws/banca"` (B5.3); bản build không mang profile `/ahit`.
- Bảng băm. Lệnh: `cd H:/clients/_build/hitclub-1712/web-mobile && find . -type f -print0 | LC_ALL=C sort -z | xargs -0 sha256sum -b > ../sha256.txt && sha256sum ../sha256.txt`
  ⇒ `9a49fb98cc632619258e3d1f433c910980bf27c02766ba1df958f1eca0a419c3`.
- So với bản `7c84fc633` (bảng `d5e7a35c…`):
  - 12 304 tệp trùng từng byte, engine trùng;
  - khác nội dung: `app-config.json` (thêm `IPMaster1`), `index.html` (trỏ `main` và `settings` mới);
  - đổi tên băm, 19 tệp cũ thành 19 tệp mới: `main.*.js`; `settings`; index và config của bảy bundle `main`, `keno`, `ktek_fish_1999`, `lieng`,
    `lodest`, `baucuabonus`, `tldl`; một tệp import của `keno` (`Keno.fire`, K2); tệp import gói của `main` chứa `NewLobby` (C7b-(c)) và
    SpriteAtlas `Hit_IconGame.plist` (`iconDefault` và 12 frame X1); texture atlas sảnh `40dda3cb…` (X1);
  - đúng các bundle chứa 39 tệp đổi từ `7c84fc633`. Texture trong bản build trùng từng byte `assets/_atlas/Hit_IconGame.png` ở `7800956ec`.
- `build-info.json` cạnh `web-mobile` do `buildinfo.py` của làn viết sau commit tài liệu này.

Kiểm trên bản build, máy chủ tĩnh của làn có CSP cổng, cùng kịch bản với Go88 (`goix\post-checks.sh hitclub`, năm lượt, exit 0). Đối chứng là
`hitclub-1512`, chạy cùng kịch bản:
- `goix-test.js` và `vvo-test.js`: trùng kết quả Preview từng ô (`cmp-out.py`, 251 và 51 ô), trừ `mode`, cỡ vùng nhìn thấy, và câu K4 hai
  dòng (chọn ngẫu nhiên). Gồm X2 (VL-2).
- D-CAM: 5 chạm ⇒ 5 điểm ngắm, 5 `ON_SEND_FIRE`, 0 TypeError; `_camera` null, `Camera.main` "Main Camera". Đối chứng: 0 lần bắn, 5 TypeError.
- FAQ-1: 3 lượt, popup vẽ ảnh, 0 lỗi. Đối chứng: 3 lượt `i.getContent is not a function`. Với hồ sơ server phát
  (`popupFAQRemoteConfig` `{}`): như Go88, 0 lỗi (mục FAQ-1 của `../go88/VA-CLIENT.md`, "Kết quả build và kiểm").
- V-C8: ô TXJ ⇒ cảnh `C5TaiXiuJackpotBuild`, `gameID` `lctp_sicbo_77782`, có `verifyToken`; Baccarat `lctp_baccarat_77779`; không cấu hình
  ⇒ 0 socket; FALLBACK 0 khoá, 0 host cũ; 0 yêu cầu ra ngoài origin. Đối chứng: FALLBACK 6 khoá và 28 host cũ; TXJ `gameID` `VC8_SENTINEL`,
  không `verifyToken`; lượt không cấu hình mở 2 socket và 1 iframe ra ngoài origin.
- Sảnh, với sảnh do server của nhánh `client/goi-x` dựng (`SimmsJsonProfile.Build`, `HitclubReleaseDrawsDefaultTile` = false):
  - `assets/main/import` có 8 tên prefab sảnh trần, 0 hậu tố `_<uuid8>`;
  - `lobby-test.js`: `mapPrefabLobby` 8/8, icon 80/80, 6 tab và 0 lỗi `sortTab`. Đột biến bỏ khoá `Icoline` ⇒ ĐỎ (5 trên 6 tab ném lỗi);
  - `x1tile-test.js`: 9/9 ô X1 vẽ bằng frame thật, 0 nhãn, kể cả 321; atlas 75 frame. Còn hai ô mặc định, đều ẩn trên sảnh: `kts_9967`
    (frame `55`, `gameremove`) và `vgcg_15` (frame `37`), nay vẽ `iconDefault` thay vì trống. Đột biến đổi `icon` của 321 ⇒ ô mặc định có
    nhãn "Xóc Đĩa Bigwin" (C7b-(c) chạy), ĐỎ. Đối chứng `hitclub-1512`: 9 ô trống, không nhãn;
  - `tools/lobby_art_check.py`: exit 0, `0 items MISSING, 0 MISFIT; 176 OK, 0 DEFAULT, 0 REMOTE, 13 HIDDEN, 9 SKIPPED, 9 NOTE` (đối chứng
    `hitclub-1512`: exit 1, 8 MISSING).
- Lỗi ngoài phép đo, có cả ở bản build và đối chứng: `configJackpotsNode` null; `"not found" is not valid JSON` (máy chủ tĩnh trả 404).
- Ảnh: `H:\clients\_anh-preview\goi-x\hit-1712-*.png`; đối chứng sảnh `hit-1512-x1-sanh.png`.

e2e: `e2e/genb-local.mjs` pha `fish`, `E2E_FISH_RELEASED=1`, `E2E_CLIENT_ROLE=candidate`, như Go88; backend của nhánh `client/goi-x`.
- `hitclub-1712` (bảng `9a49fb98…`), 12 lượt: 9 PASS trọn pha, 3 ĐỎ ở bước boot (dưới). Trên main `dad0da394`: 10 lượt, 8 PASS (năm lượt
  chạy với đầu dò tạm, chỉ thêm một bước ghi). Trên main `209e30230` (như Go88): 1 ĐỎ ở boot rồi 1 PASS (won 300, đối
  soát 29 giao dịch / 58 bút toán). Mọi lượt qua boot cho cùng kết quả:
  - D-IPM: `IPMaster1` `"/ws/banca"`;
  - boot, login (nhãn 5,000,000 = sổ), ô cá ⇒ 1031 `gmId` "1999", 1001; lịch sử hũ HTTP 200 "no jackpot"; phòng 1: 1006 trả
    `wss://hitclub.test:18706/ws/banca`, 2001;
  - D-CAM: 1 bộ nghe `TouchListener`, `_camera` lúc gọi null, `Camera.main` "Main Camera", ngắm được;
  - bắn: 25 lần 2005, trang không gán camera, 25 trúng; phiên 2400 status 1, buy-in 5 000 000, staked 2 500, 25 viên;
  - 0 vi phạm CSP, 0 lỗi không bắt, 0 yêu cầu ra ngoài origin, 0 HTTP 5xx; đối soát sạch (29 tài khoản, 26–30 giao dịch, gấp đôi số
    bút toán); công tắc 2400 đóng lại như lúc vào.
- Đối chứng `hitclub-1512`, cùng lệnh, 5 lượt: D-IPM ĐỎ (`IPMaster1` null); boot và login qua cả 5; ô cá ĐỎ (cảnh `ktf1999Loading`, không
  socket sảnh cá). Go88: 7/7 lượt qua boot.
- Ba lượt ĐỎ ở boot dừng trước mọi bước của gói X. Nguyên nhân không ở gói X:
  - trang có 29 popup `PopupDangNhap`. Popup đầu không có ô captcha (ảnh mặc định 2×2); 28 popup sau đều có ảnh 200×50 của server.
    `live('PopupDangNhap')` của e2e luôn lấy popup đầu, nên bấm lại mỗi 5 s tới hết 150 s;
  - mỗi lần bấm "Đăng nhập" là một popup mới (`T642/CommonPrefabsManager.ts:1162-1164`). Popup quyết định có ô captcha một lần, ở `start()`
    (`T619/PopupDangNhap.ts:117`, `checkNeedShowCaptcha`), theo `CaptchaManager.needAuth()`. Hàm này chỉ đúng khi đã có trả lời
    `/api/user/auth` (`T024/CaptchaManager.ts:59-61`, `data.auth > 0`). Popup mở trước trả lời đó không có ô captcha;
  - giờ bấm đầu so với giờ e2e thấy trả lời `/api/user/auth`, 5 lượt: −23, +150, −20, +119, −26 ms (cả 5 qua). Nút "Đăng nhập" bấm được
    gần như cùng lúc trả lời về, nên `start()` chạy trước hay sau khi client lưu `auth` là cuộc đua một hai khung hình;
  - các tệp này không đổi từ `7c84fc633`. Người chơi gặp trường hợp này thì lần đăng nhập đầu nhận 400 `auth: 1` của server, client toast
    rồi tự hiện ô captcha (`T619/PopupDangNhap.ts:531-532`; [`../go88/HOP-DONG-DANG-NHAP.md`](../go88/HOP-DONG-DANG-NHAP.md) mục 2.7,
    "Đăng nhập" bước 1);
  - đo bằng đầu dò tạm trong `genb-flow.mjs` (liệt kê mọi popup; giờ bấm), rồi khôi phục đúng từng byte.
  Sửa e2e (lead gốc chọn A, 17/12; commit riêng trên `client/goi-x`): `genb-flow.mjs` chỉ bấm "Đăng nhập" của màn tải khi client đã có
  trả lời `/api/user/auth` đòi captcha (`CaptchaManager.data.auth > 0`, như `needAuth`), như người chơi chờ trang tải xong; mỗi lần bấm ghi
  `auth` lúc bấm (`presses` trong chi tiết bước). Mọi chỗ gọi hàm đó theo: bảy bước boot, boot của pha `open`, và ba bước của pha `closed`
  (sau 105, điều kiện 12, sau đăng xuất).
  - Điều kiện là `> 0`, không `≠ 0`: `auth` bắt đầu ở -1, chưa hỏi (`T024/CaptchaManager.ts:21`); 0 sau `reset()` hay `logOut()`.
  - `hitclub-1712`, pha `fish`, 12 lượt: 12 PASS, mỗi lượt đúng một lần bấm, lúc `auth` 1. Thêm một lượt thử trước đó: PASS.
  - Đột biến, bằng bản sao tạm của `genb-flow.mjs` (khôi phục đúng từng byte sau mỗi lượt):
    - bỏ chờ, trả lời `/api/user/auth` chậm 2 s (route Playwright): ĐỎ ở boot; lần bấm đầu lúc `auth` -1, 29 lần bấm, popup đầu không có ô
      captcha (ảnh 2×2), đúng dạng ba lượt đỏ ở trên;
    - giữ chờ, cùng độ chậm 2 s: PASS, một lần bấm, lúc `auth` 1;
    - bỏ chờ, không làm chậm, 4 lượt: 4 PASS. Hai lượt bấm lúc `auth` -1 mà vẫn qua: popup quyết định ở `start()`, một khung sau lần bấm,
      và trả lời kịp về trước đó. Đua tự nhiên hiếm, nên phép đột biến dùng độ chậm.
  - Go88 `go88-1712`, pha `fish`: PASS, một lần bấm, `auth` 1.
  - Pha `closed` + `open`: `open` PASS ở mọi lượt. `closed` với bản sửa: Hitclub 2/4, Go88 1/2 PASS; ở mọi lượt PASS, bốn chỗ gọi (boot, sau
    105, điều kiện 12, sau đăng xuất) mỗi chỗ một lần bấm, lúc `auth` 1. Các lượt đỏ đều ở bước 7 ("the login past its lifetime"), trước mọi
    chỗ gọi của bản sửa.
    - Đối chứng, `genb-flow.mjs` của HEAD, cùng lệnh, Hitclub 8 lượt: 3 PASS; 3 ĐỎ ở bước 7 như trên; 1 ĐỎ ở bước "its OK…" (chỗ gọi sau
      105, popup ảnh 2×2) và 1 ĐỎ ở boot (29 lần bấm, ảnh 2×2). Hai lượt cuối là đúng cuộc đua bản sửa chữa.
    - Cơ chế bước 7 đỏ, đọc từ các khung đã ghi: sau khi tải lại trang, socket `/ws/live` (MiniGame2) mở khoảng 5 s sau socket card, gần
      đúng lúc bước 6 thấy sảnh. Hitclub: e2e cho phiên hết hạn trong DB trước khi LogIn của `/ws/live` tới ⇒ server trả `[1,false,105]`
      cho LogIn đó, client đóng cả ba socket trước khi lượt quét gửi 105 lên card và mini. Go88: lượt quét gửi 105 lên live và mini trước,
      client đóng cả ba socket sau 17 ms, card chưa kịp nhận.
    - Không do gói X hay bản sửa: sau khi tải lại, trang không còn gì của lúc boot. Từng gặp ở làn khác (`../../NHAT-KY.md`, mục "Dưới tải,
      bước "the login past its lifetime"…"). Việc sửa bước 7 để lead gốc quyết.
  Sửa bước 6 và 7 (lead gốc chọn A, 17/12; commit riêng trên `client/goi-x`). e2e kiểm cái người chơi thấy; vế "server gửi 105 cho
  mọi socket" đã có bài GameHost (`SocketGatewayTests.GenerationB.cs:153-160`), nên không đòi trình duyệt nhận khung đang bay.
  - Bước 6 chỉ xong khi mọi socket đã LogIn trước lần tải lại (card, mini, `/ws/live`) LogIn lại `[1,true]`. Trước lần tải lại cũng chờ
    socket live. Dạng H hết: không còn LogIn nào tới server sau khi login hết hạn.
  - Bước 7, ba vế:
    1. trang đọc một 105 của lượt quét: không socket nào gửi LogIn từ lúc login hết hạn tới 105 đầu;
    2. trong 1 s sau 105 đầu, chính trang đóng mọi socket. Đo bằng cách bọc `WebSocket.prototype.close` từ bước 7, không sửa client:
       `onTokenExpired` → `closeSocket` trên ba handle (Go88 BS:150-152, Hitclub BS:151-153) → `close()` của socket (WHB:160);
    3. không nhận gì khác 105, trừ pong: không cú đá `[2,…]`, không LogIn bị từ chối vì lý do khác.
  - Chi tiết bước ghi, với từng socket: `told105` (ms sau 105 đầu, `null` nếu không đọc được), `closedByPage`, `closed`. Kèm
    `logInSentSinceTheEnd`.
  - Lệch so với ba vế lead duyệt, hai chỗ, đều để đột biến có nghĩa (đo được):
    - Vế 2 đòi CHÍNH TRANG đóng. Với "nhận 105 hay bị trang đóng", đột biến (b) vẫn xanh: socket nào cũng nhận 105 của nó rồi bị server đóng.
      Thử trước "trang bỏ `session_id`" cũng không đủ: chặn `onTokenExpired` thì socket live nối lại, bị từ chối mã 0, và `session_id`
      vẫn bị xoá sau 102 ms qua một đường khác của client (`onWSCardLogOut` cũng xoá nó, MGN:506).
    - Vế 1 đòi 105 của lượt quét. Thiếu nó, đột biến "bỏ chờ ở bước 6 + giữ khung live 3 s" XANH: LogIn trễ của live bị trả 105
      (`LogInRefused`), và trang đóng mọi socket y hệt, nên lượt quét không được thử.
  - Đột biến (bản sao tạm của `genb-flow.mjs`, khôi phục đúng từng byte, kiểm `cmp`):
    - (a) server không gửi 105 nào: `SocketConnection.Reply` bỏ mọi khung `[1,false,105,…]`, dựng lại `--no-incremental`, rồi khôi phục và
      dựng lại. Không dùng route Playwright được: `routeWebSocket` có lọc thì giấu khung khỏi trang, nhưng `page.on('websocket')` vẫn ghi nhận
      khung đó (đầu dò tạm). Kết quả: ĐỎ vế 1, `first: null`. Server đóng im ba socket; socket live nối lại và chỉ nhận `[1,false,0,…]`;
    - (b) chặn `onTokenExpired`: `tokenExpireCallback` của ba handle và của socket live thành hàm rỗng ngay trước khi cho hết hạn. ĐỎ vế 2,
      `closedByPage` null cả ba; server đóng chúng 15 ms sau 105;
    - bỏ chờ ở bước 6 + giữ khung gửi của `/ws/live` 3 s: ĐỎ vế 1, `logInSentSinceTheEnd: ["/ws/live"]`. Bản sửa, cùng giữ khung: PASS.
  - Pha `closed`, bản cuối: Hitclub 8/8 PASS, Go88 4/4 PASS.
    - Hai lượt Hitclub là dạng G (một socket bị chính trang đóng trước khi đọc 105 của nó: `/ws/mini` một lượt, `/ws/live` một lượt). Hai
      lượt đó qua nhờ vế 2.
    - Mọi lượt, trang gọi `close()` cả ba socket từ 0 tới 66 ms TRƯỚC lúc bộ ghi Playwright ghi 105 đầu: bộ ghi nhận sự kiện trễ hơn trang.
  - Cùng hình dạng (lead gốc giao, 17/12): `genb-txmd5-flow.mjs` và `genb-bigslot-flow.mjs` thêm `pressLogin` như `__genb.pressLogin`
    (chỉ bấm khi `CaptchaManager.data.auth > 0`), và ghi `presses` ở bước boot.
    - Mỗi pha một lượt trên bản build 1712, đều PASS, 0 FAIL, boot đúng một lần bấm lúc `auth` 1: `txmd5-flow` Hitclub và Go88;
      `bigslot-flow` Hitclub (`E2E_BIGSLOT_STEPS=3`) và Go88.
    - Không có self-test cho hai tệp này: `e2e/self-test.mjs` chỉ phủ `boot-to-login.mjs` của Sunwin. Đột biến của cùng hình dạng đã làm ở
      `genb-flow.mjs`.
- Ảnh: bàn `H:\clients\_anh-preview\goi-x\hit-1712-e2e-fish-desk.png` (số dư 4,999,000 = 5 000 000 − 2 500 + 1 500); lượt boot đỏ
  `hit-1712-e2e-boot-hai-popup.png`.

Thử công tắc `HitclubReleaseDrawsDefaultTile` (17/12, tạm, không commit): đặt `true` ở `SimmsJsonLobby.cs:90`, build `Platform.Api`, dump hồ
sơ bằng `SimmsJsonProfile.Build`, rồi trả tệp nguồn về đúng từng byte.
- Hồ sơ `/ahit` thêm đúng hai ô ở cuối tab Live, `icon` rỗng: `lctp_sicbo_77782` "Tài Xỉu Jackpot" (327) và `lctp_baucua_77784` "Bầu Cua
  Live" (323); 80 → 82 ô. Hồ sơ `/8go88` không đổi.
- Trên `hitclub-1712`:
  - `x1tile-test.js` (bản sao thêm hai ô này vào danh sách kiểm): cả hai vẽ `iconDefault` có nhãn tên game; 321 vẫn vẽ frame thật;
  - `lobby-test.js`: icon 82/82, 6 tab, 0 lỗi;
  - `lobby_art_check.py`: exit 0, `176 OK, 2 DEFAULT`.
- Trên `hitclub-1512`, cùng hồ sơ: `lobby_art_check.py` exit 1, 10 MISSING (tám ô X1 và hai ô này).
- Vậy công tắc lật trong commit đi cùng lần phát hành bản `7800956ec`, không trước. Ảnh: `hit-1712-x1-sanh-cong-tac-o-mac-dinh.png`. Dải ảnh
  có 9 chỗ, nên hai ô C5 che 321 và Hắc Hồng.
- Commit đó (17/12, nhánh `client/goi-x`, lead gốc gộp khi chủ duyệt): hằng `true`, chú thích ở thì hiện tại; bài test theo: bảng `Tiles`
  Hitclub thêm 327, 323 (`icon` rỗng), điều kiện icon rỗng cho cả hai client, cả hai thêm 6 bàn, REST `76 + 6`.
  - Build `--no-incremental` 0 cảnh báo; Api (`GenerationBLobby`, `Composition`, `GenerationBRest`, `GenerationBBanner`,
    `GenerationBC5Config`) 54/54; GameHost `Composition` 4/4.
  - Đột biến: hằng về `false`, giữ bài test mới ⇒ 8 bài ĐỎ, đúng các configName Hitclub (`/ahit`, `/ahitdemo`, trên cả hai cổng). Khôi
    phục (ghi tệp mới), build `--no-incremental`: 54/54.
  - Hồ sơ dump từ build của commit trùng từng byte hồ sơ của lần thử ở trên (đã kiểm trên trang).

### Đã phát hành 26/12 trong gói X (lần build cuối, sau bản build `7800956ec`) — đợt lỗi của chủ 18/12

Cùng đợt và cùng các vá với mục "Đã phát hành 26/12 trong gói X (lần build cuối, sau bản build `cea147504`)" của
[`../go88/VA-CLIENT.md`](../go88/VA-CLIENT.md): lỗi, vá, người chơi thấy gì khác ghi ở đó; dưới đây chỉ ghi chỗ Hitclub khác. Chủ duyệt
và build 26/12. Commit trên `portal/hitclub-m1` (chưa push), sau `7800956ec`:

| Commit | Vá |
|---|---|
| `fb4acff0b` | FG-1 |
| `f14fcd1db` | ML-1 |
| `e17ff6b01` | X-C2 |
| `701d6ca35` | X-C3, hộp thư (chỉ Hitclub) |
| `ef0844668` | X-C4 |
| `02a41326c` | gỡ VX-2 (revert `7ddab39ea`) |
| `817891be4` | X-C3, xếp hạng (chỉ Hitclub; lead gộp vào X-C3) |
| `9b0a8bec3` | VX-3 |

- FG-1, ML-1, X-C2, X-C4: mã trùng Go88 từng dòng, cùng số dòng (`fairygui.js` và `cc-loader-213-compat.js` của hai client vốn trùng nhau;
  engine và bản vá engine trùng nhau), trừ đường dẫn tài liệu trong chú thích.
- Gỡ VX-2: `T639/TableCellRoomXocDia.ts:46`, `:53-55` (Go88 `T638/`). Tệp trùng từng byte bản trước VX-2 (`git diff --quiet 7ddab39ea~1 HEAD -- <tệp>`).
- VX-3: `IconBanCHoiXocdia.prefab` trùng từng byte Go88, trước và sau vá. Script dòng `T639/TableCellRoomXocDia.ts` cùng mã với Go88 `T638/`.
- **Vá X-C3 — hộp thư không gửi yêu cầu khi hồ sơ không có URL đếm thư.** Tệp `T606/GamePlayManager.ts:823-836` (`getInbox`, sau phần xếp hạng).
  - Lỗi (làn sảnh đời B, phiếu C): `getInbox` POST tới `api_inbox_count` không kiểm rỗng. Hồ sơ server phát không có URL đó ⇒ XHR mở URL rỗng,
    tức POST tới chính trang, mỗi lần vào sảnh (`T589/LobbyViewController.ts:973`) và khi socket báo (`T643/WSCardGameHandle.ts:433`). Go88
    vốn có phép chặn này (`T606/GamePlayManager.ts:894` của Go88).
  - Vá: như Go88, URL rỗng hay `undefined` ⇒ không gửi.
  - **Người chơi thấy gì khác:** không (bớt một yêu cầu thừa).
- **X-C3, phần xếp hạng — sảnh không hỏi xếp hạng Tài Xỉu khi hồ sơ không có URL.** Tệp `T606/GamePlayManager.ts:751-756` (`getTopTX`),
  `:787-792` (`getTopTXMd5`). Lead gốc gộp vào X-C3 (18/12), từ lượt quét cùng hình của làn.
  - Lỗi: hai hàm ghép `getTopUpDownURL + "?type=turnover…"` không kiểm rỗng; mỗi lần vào sảnh gọi cả hai (`T589/LobbyViewController.ts:973`).
    Server không gửi `top_user_url` (`backend/src/Platform.Api/Dialects/SimmsJson/SimmsJsonProfile.cs:26`), `GameConfigManager` không có giá trị mặc định ⇒ trường là
    `undefined` ⇒ hai `GET /undefined?type=turnover&from=0&size=20&gid=…` (404) mỗi lần vào sảnh. Callback chịu `null`, không lỗi, chỉ thừa yêu
    cầu. Go88 vốn chặn (`T606/GamePlayManager.ts:827`, `:860` của Go88). Xếp hạng Tài Xỉu / MD5 đi đường khác (`/api/history/ranking/top`, `SimmsJsonRest.Ranking.cs:41`).
  - Vá: đầu mỗi hàm, URL rỗng hay `undefined` ⇒ `return` (cùng nghĩa phép chặn của Go88; viết bằng thoát sớm để không thụt lề lại thân hàm).
  - **Người chơi thấy gì khác:** không (bớt hai yêu cầu thừa mỗi lần vào sảnh).
- Biết, không vá: như Go88 (nút VIP của dòng Xóc Đĩa; hai bảng xếp hạng). Dòng dẫn Hitclub: `showPopupXepHang` ở `T642/CommonPrefabsManager.ts:881`,
  `requestRankingForWebCC` ở `T611/PopupXepHangGame.ts:384`, khai báo `isLoginWebcc = false` ở `T606/GameConfigManager.ts:301`.

#### Kiểm bằng Preview (18/12)

Cùng khoá `editor-build` và cùng lượt `buildcheck.py pre` như Go88 (mục Preview của [`../go88/VA-CLIENT.md`](../go88/VA-CLIENT.md)), một editor,
Go88 đóng rồi mới mở Hitclub (khoá giữ 06:25–07:31). Trước khi mở lại: `buildcheck pre` cho đúng hai dòng FAIL của các bản editor khác, kho
`builtin-extensions/2.4.15` rỗng; nhật ký editor không nạp gói `runtime-bridge` / `openpaas` nào. Cùng kịch bản. Trước: bản build `7800956ec`
(`H:\clients\_build\hitclub-1712`, máy chủ tĩnh của làn). Sau: Preview editor 2.4.15 trên `9b0a8bec3` (start-scene tạm là `Login`, trả về
`current` sau). Preview xác nhận chạy mã đã vá như ở Go88 (`_stTimeWithRAF === _stTime`, hai plugin `Ext` mang dấu vá, `creatMail` có
`showUserMail`).

| Vá | Trước (`hitclub-1712`) | Sau (Preview) |
|---|---|---|
| FG-1, Long Bảo | 8 ô cửa: lineHeight 21 / 21 / 35 / 16 / 19 / 17 / 35 / 19, dòng đè nhau | 42 / 42 / 45 / 41,14 / 40,24 / 43,71 / 45 / 40,24: trùng từng ô số "nhánh < 2.4" đo lúc chạy trên bản build; hai dòng tách như trang thật |
| FG-1, 8 game C5 | đối chứng: trên chính bản build, ép mọi ô chữ bitmap đi nhánh < 2.4 lúc chạy | 304 ô so được: 296 trùng lineHeight đối chứng, 283 khác bản build như đang phát; 8 ô còn lại là `tb0`–`tb7` rỗng của `c5_roulette`, giữ 15 như ở Go88 |
| ML-1 | vòng chính mỗi khung sau 1/2/3 lần ẩn–hiện: 2/3/4; chữ chạy 289 → 577 / 860 / 1 150 px/s | 1/1/1; chữ chạy 289 → 288 / 288 / 288 px/s |
| X-C2 | trang HTML 2xx: ba hàm không gọi callback nào; 1 lỗi trang `Unexpected token '<'` | cả ba gọi callback lỗi "Không thể kết nối đến máy chủ, xin hãy thử lại."; 0 lỗi trang. JSON: callback thành công như cũ |
| X-C3, hộp thư | `api_inbox_count` rỗng: 1 POST tới chính trang (`http://127.0.0.1:18810/`) mỗi lần gọi `getInbox` | 0 POST; có URL thì vẫn 1 POST tới URL đó |
| X-C3, xếp hạng | `getTopTX` + `getTopTXMd5` (cặp gọi khi vào sảnh, `T589/LobbyViewController.ts:973`): URL `undefined` ⇒ 2 GET `/undefined?type=turnover…&gid=vgmn_100` / `vgmn_101`; URL rỗng ⇒ 2 GET `/?type=turnover…` tới chính trang | 0 GET ở cả hai ca; có URL thì vẫn 2 GET tới URL đó |
| X-C4 | thư user 2 thư; thư hệ thống 500 / `{}` / trang HTML ⇒ 0 dòng | 2 dòng (2 thư user) ở cả ba ca; hệ thống có dữ liệu ⇒ 3 dòng như cũ |
| gỡ VX-2 | dòng `Mu` 1001–1004: mức "100" / "1K" / "5K" / "10K" hiện, ô tối thiểu = `mM` | mức ẩn, ô tối thiểu "0", số người "18" / "10" / "12" / "567"; bàn 9 chỗ như cũ ("100", "1K", "0/9", "1/9") |
| VX-3 | cùng Preview, đặt lại REALTIME lúc chạy (10 dòng như Go88, Chrome headless): 45,9 fps; hai dòng VIP (SƯ, PHỤNG) vẽ mảnh nền LONG lệch sang trái | 143,7 và 143,9 fps (hai lượt), cả hai skeleton `isAnimationCached` true; ANIMBANLONG / HO / SU / PHUNG chạy; `iconVip` của hai dòng VIP bật nhưng không có khung, không vẽ gì; bốn dòng nhà cái ghi "0" như trang thật |

- Hai bảng xếp hạng (mục "biết, không vá"): ép mở trên Preview cho đúng như Go88: T610 gửi `GET /undefined?type=turnover…` và
  `POST /undefined?type=rich…`, hiện 2 lần câu lỗi kết nối, vòng chờ tắt; T611 gửi `GET /undefined?…&gid=vgcg_9`, hiện 1 lần.
- Màn chỉ có `Login`: 141–144 fps; máy 144 Hz. Số VX-3 phát hành đo lại bằng `E2E_PHASES=xocdia-measure` (≥ 100 fps) như Go88.
- Ảnh: `H:\clients\_anh-preview\goi-x-1812\hit-*.png` (ngoài repo; `-truoc` = `hitclub-1712`, `-sau-preview` = Preview): Long Bảo, chữ chạy,
  hộp thư bốn ca, dòng danh sách Xóc Đĩa (gỡ VX-2; VX-3 và REALTIME đối chứng), hai bảng xếp hạng ép mở.
- 0 lỗi trang ở mọi lượt Preview.

### Đã phát hành 26/12 trong gói X (lần build cuối, sau `9b0a8bec3`) — vá 26/12 (phiếu 04, đợt 4)

Cùng phiếu và cùng các vá với mục cùng tên của [`../go88/VA-CLIENT.md`](../go88/VA-CLIENT.md): lỗi, vá, người chơi thấy gì khác ghi ở đó.
Commit trên `portal/hitclub-m1` (chưa push), sau `9b0a8bec3`:

| Commit | Vá |
|---|---|
| `d99fe0b6b` | V-AV-1 |
| `5bfa739cf` | V-TH-1 |
| `fabe8ebb9` | V-BM-4 |
| `5ae4efb7b` | W-a |

- Mã trùng Go88 từng dòng. Khác đường dẫn: Aviator ở `T652/` (Go88 `T651/`), `BaCayController.ts` ở `subgames/bacay/scripts/T001/` (Go88
  `T002/`). HU-1 không cần: `T639/HeaderUi.ts` của Hitclub vốn có `break`. Biên dịch TS 0 lỗi (5 tệp).

#### Kiểm bằng Preview (26/12)

Khoá `editor-build` của văn phòng chung do làn giữ từ 14:31, một editor. Gói `runtime-bridge` lại có trong kho
`~/.CocosCreator/builtin-extensions/2.4.15` (163 tệp, trùng băm với lần 18/12): làn dời sang `Client/_lan-client-x-1712/quarantine-2612/`,
kho rỗng trước khi mở editor. Hồ sơ KHÔNG có `app_info`. Trước: bản build `7800956ec` (`_build/hitclub-1712`). Sau: Preview editor 2.4.15 trên
`5ae4efb7b`. Kịch bản `dot-2612/make-tests.mjs` của làn (ngoài repo): mở đúng cảnh game, gọi đúng hàm đã vá, không server.

| Vá | Trước (`hitclub-1712`) | Sau (Preview) |
|---|---|---|
| V-AV-1 | cược 500, hệ số 1,91 → 2,10: nút ghi "500" ở cả 15 mẫu | "950" ở 1,91 → "1,020" ở 2,05: 15/15 mẫu đúng công thức; ô thứ hai chưa cược giữ "10,000"; rút, hết ván, đăng ký lại đều về "500" |
| V-TH-1 | `getBrandCodeConfig()` ném TypeError; cảnh Tam Hoa ném khi dựng | `bc114102`; hồ sơ có `app_info` thì vẫn lấy của hồ sơ; Tam Hoa dựng xong, 9 phỉnh 1K…50M, 0 lỗi trang |
| V-BM-4 | WaitingForSpin: cờ bật, nhãn chạy tới số mới ngay | cờ tắt, nhãn đứng yên; ván huỷ về Betting thì nhãn theo số mới; vào giữa WaitingForSpin cờ tắt, vào lúc Betting cờ bật |
| W-a | ghế đã vẽ hiệu ứng J♥Q♥K♥: +398.000, số dư 5.398.000 | +248.000, 5.248.000 như `mX`, `m` của server; ghế chưa vẽ không đổi |

- Ảnh: `Client/_anh-preview/goi-x-2612/hit-*.png` (ngoài repo; `-truoc`, `-sau-preview`). 0 lỗi trang ở cả bốn lượt Preview.

#### Kết quả build và kiểm (bản build `5ae4efb7b`, 26/12)

**Trạng thái: ĐÃ PHÁT HÀNH 26/12 17:07 (`hitclub-2612`, bản phát hành `9e1b976fa12a99d5`).** Build bằng dòng lệnh như bản 17/12, 14:53–17:01,
exit 0, ra `Client/_build/hitclub-2612/web-mobile` (thư mục mới).
- `buildcheck.py post`: đạt mọi mục về nhật ký editor và bản build (12 325 tệp, 0 dấu `RB_INIT`, 8 `script src`, không profile). Hai dòng FAIL đã biết: thư mục
  `builtin-extensions` của các bản editor KHÁC có gói `runtime-bridge`; kho của 2.4.15 rỗng trước và sau build.
- Bảng băm. Lệnh: `cd C:/Hitclubgo88/Client/_build/hitclub-2612/web-mobile && find . -type f -print0 | LC_ALL=C sort -z | xargs -0 sha256sum -b > ../sha256.txt && sha256sum ../sha256.txt`
  ⇒ `423e43711caa82ca9402e00b7c53ccf2f2210a6a6cef9e7c8024339db183ad4b`.
- So với `hitclub-1712`: 12 313 tệp trùng từng byte. Khác: `index.html`, `main`, `settings`, index và config của `main`, `game_chung`, `bacay`, prefab dòng phòng
  Xóc Đĩa, `cc-loader-213-compat`, `fairygui`. Đúng 12 tệp nguồn đổi từ `7800956ec`, không tệp nào khác.

Kiểm trên bản build, không đăng nhập, máy chủ tĩnh của làn; đối chứng `hitclub-1712`:

| Việc | Đối chứng | Bản mới |
|---|---|---|
| Bốn vá 26/12 | lỗi như bảng trên | như cột Preview, 0 lỗi trang |
| Dòng phòng Xóc Đĩa | bốn phòng nhà hiện "100", "1K"…; 0 spine dùng bộ đệm; 41 khung/s | nhãn mức ẩn; 20/20 spine dùng bộ đệm; 121 khung/s |
| Ẩn rồi hiện trang 10 lần | 11 vòng lặp mỗi khung hình | 1 vòng |
| Nút "?" luật chơi, hồ sơ của server mới | — | 16 khoá, 21 popup (ngang, và dọc nếu có ảnh): popup nào cũng đủ ảnh, gồm Bát Môn (`8Gates/PopupFAQ`, 1140×520, 2 trang), Tài Xỉu 1200×520 và 588×1120. Ảnh nằm trọn khung; riêng luật MD5 màn dọc 588×1584 cuộn, như thiết kế |
| Sảnh, hồ sơ của server mới | — | 82/82 ô dựng, 6 tab 0 lỗi; Bát Môn `batmon`, Tam Hoa `TQ`; Cào Rùa ô mặc định có tên; `lobby_art_check` 0 MISSING, 0 MISFIT, 3 DEFAULT |
| Server đang chạy (`tools/client_live.mjs`) | — | vào màn đăng nhập, 194 yêu cầu, 0 lỗi; `/ws/banca` mở; ba socket kia 401 vì chưa đăng nhập |

Chưa kiểm: mọi thứ sau đăng nhập trên server thật, và một ván Aviator thật (vá V-AV-1 đo bằng số đẩy vào cảnh thật).

### Gói Y — bản build `fa790affa` (27/12, phiếu 04 việc 3), sau bản `5ae4efb7b`

Mọi vá ở mục cùng tên của [`../go88/VA-CLIENT.md`](../go88/VA-CLIENT.md): lỗi, vá, người chơi thấy gì khác, cách kiểm, số đo và các
việc còn chờ ghi ở đó. Thêm một vá chỉ Hitclub có: TR-1. **Đã build và kiểm 27/12, phát hành cùng gói Z** (kết quả ở cuối mục). Commit trên
`portal/hitclub-m1` (chưa push), sau `5ae4efb7b`:

| Commit | Vá |
|---|---|
| `dda947028` | Aviator A1 |
| `bb99ebe78` | Aviator A2 |
| `4cc457b8a` | Aviator A3 |
| `0b6d9f06c` | Aviator A6 |
| `954f655ad` | Aviator A7 |
| `3eb22d340` | L2 |
| `0ddb21159` | L4 |
| `8230d46d6` | L7 |
| `1807a5408` | F-1 (41 prefab và cảnh) |
| `7d153c7f7` | U-1: địa chỉ thiếu thì không gửi yêu cầu |
| `fe9c357d9` | L6, K7: nhãn "Hoàn tiền" (2303, 302, 2415) |
| `b923eb290` | ảnh luật Phỏm trang 2: Ù tròn X10, Ù khan X5 |
| `626f6c5a0` | L6, thêm: câu báo khi bấm "Kết quả" của vé hoàn; TR-1: chữ "Trang" ở popup lịch sử cược |
| `fa790affa` | BM-1: hai câu của Bát Môn 601 |

- Cùng dòng với Go88. Khác: Aviator ở `T652/` (Go88 `T651/`); A6 ở `T611/PopupXepHangGame.ts:832-841` (Go88 `:830-839`); U-1 của Volta ở
  `T754/VoGameHTTPManager.ts` (Go88 `T753/`).
- Kiểm: cùng kịch bản, trước là bản build `hitclub-2612`, sau là Preview của editor đang mở. Mọi số trùng Go88.
- Hũ Tài Xỉu ở sảnh và màn nổ hũ Kim Cương: chủ chốt 26/12, giữ như gốc.
- **TR-1** `T075/SlotLSCView.ts:129-132`: số trang ghi thẳng "Trang: " như `updatePage` cùng tệp; bỏ import thừa. Trước ": 1", sau "Trang: 1" ở lịch sử của một game và của mọi
  game. Khoá `Page` chỉ được tra ở dòng này; các popup lịch sử kế thừa lớp đó (Live, slot, Lô Đề, Plinko) hết theo. Những chữ còn rỗng vì thiếu bảng, không vá: câu lỗi mạng ở
  `T121/HHPopupLSH.ts:117` (Hắc Hồng), tiêu đề và hai nút ở `subgames/longtu/_frompack/` (Long Tu), hai câu lỗi của `getRawHTTP` (chỉ `LocalizeManager` gọi khi có `urlCSV`, server
  không gửi). Hai game đó chưa mở. Nếu mở thì vá tận gốc: đưa bảng `LocalizeAll.csv` và node `LocalizeManager` của Go88 vào `Login.fire`.

#### Kết quả build và kiểm gói Y (bản build `fa790affa`, 27/12)

**Trạng thái: đã build và kiểm, không phát hành riêng: lên cùng gói Z 27/12 (mục dưới).** Build bằng dòng lệnh như bản 26/12, 01:03–02:34, exit 0, ra `Client/_build/hitclub-2712/web-mobile`
(thư mục mới).
- `buildcheck.py post`: đạt mọi mục về nhật ký editor và bản build (12 325 tệp). Hai dòng FAIL đã biết, như bản 26/12: thư mục của các bản editor KHÁC có tệp; kho của
  2.4.15 rỗng trước build.
- Bảng băm. Lệnh: `cd C:/Hitclubgo88/Client/_build/hitclub-2712/web-mobile && find . -type f -print0 | LC_ALL=C sort -z | xargs -0 sha256sum -b > ../sha256.txt && sha256sum ../sha256.txt`
  ⇒ `51a3ad2cb6f490c348a3890aa774a9d3eaa712fde216bd7b83eb73c126c023cb`.
- So với bản đang chạy (`hitclub-2612`): 12 254 tệp trùng từng byte, 71 tệp mới hoặc đổi, 70 tên cũ bỏ đi. Truy hai chiều bằng `dot-y/trace-build.py` của làn (ngoài repo): 71 tệp đều
  về đúng 57 tệp nguồn đã vá, và tệp nguồn nào cũng có mặt trong bản build. Mã chỉ đổi ở `main`, `keno`, `lode`; `index.js` của 11 bundle còn lại chỉ đổi tên, trùng từng byte.
- **Tệp engine: Hitclub không đổi (`cocos2d-js-min.46407.js`), Go88 cùng gói ra `.0cbd6.js`.** Hai tệp là cùng một chương trình, khác vì bộ nén, không phải vì vá
  ([`../go88/VA-CLIENT.md`](../go88/VA-CLIENT.md), cùng mục). Bản build sau của Hitclub mà ra `.0cbd6.js` thì cũng là chuyện đó: đừng đi tìm một vá engine, không có.

Kiểm trên bản build, không đăng nhập, máy chủ tĩnh của làn:

| Việc | Bản mới |
|---|---|
| Vào sảnh lần đầu với cấu hình thật (ba lượt) | 0 `GET /undefined`; lời gọi nào cũng có địa chỉ |
| Các vá A1–A7, L2, L4, L6, L7, K7, U-1, BM-1, TR-1, ảnh Phỏm | mọi số như cột "Sau" của bảng Preview |
| F-1, chữ của 34 prefab | 0 nhãn còn ký tự lạ (bản đang chạy: 62), 0 dòng F12 cho ký tự đó |
| Các bài của gói X: Aviator, Bát Môn, Tam Hoa, phòng Xóc Đĩa, 21 popup luật, 82/82 ô sảnh, ẩn/hiện trang 10 lần | như bản 26/12; `lobby_art_check` 0 MISSING, 0 MISFIT, 3 DEFAULT |

Lỗi trang còn thấy khi chạy các kịch bản (`configJackpotsNode`, `rows`, `length`): bản đang chạy cũng có, cùng kịch bản. Chưa kiểm: mọi thứ sau đăng nhập trên server thật, một vé
hoàn thật, và bản build này với server đang chạy (`tools/client_live.mjs`).

### Gói Z — bản build `e8e90d79e` (27/12, phiếu 04), sau bản `fa790affa`

**Đã phát hành 27/12** (kết quả ở cuối mục). Bản build có cả gói Y; chủ duyệt 27/12 phát hành bản gộp. Lỗi, vá, người chơi thấy gì khác, số đo và các việc không vá: mục cùng tên của
[`../go88/VA-CLIENT.md`](../go88/VA-CLIENT.md). Thêm một vá chỉ Hitclub có: N11. Commit trên `portal/hitclub-m1` (chưa push), sau `fa790affa`:

| Commit | Vá |
|---|---|
| `6981be4ff` | **N11: bốn trong sáu bàn của 609 chơi được** |
| `0ca94b441` | N7: dòng chat 609 tới lúc đang xem |
| `d2338ae7e` | N2: nút "PlayWeb" của 609 (**vá bảo mật**) |
| `111d35965` | N4: bàn Mini, cược "Banh thứ 2" |
| `2bd1b1e08` | N6: lý do từ chối cược của server |
| `1bd522574` | N9: nhãn Next Combo của bàn Supper |
| `f7f70e6e8` | N10: hai nhãn tab để mở chat 609 (chủ duyệt 27/12) |
| `5c4fc170c` | BCB5: nút Back của mọi màn dùng thanh đầu chung |
| `6e7461e3b` | K10: hộp chat Keno 2415 giữ đủ các dòng |
| `5c430e6a8` | K11: nhãn tab để mở chat Keno 2415 (chủ duyệt 27/12) |
| `a6ade9fa9` | LY1: thẻ khách hàng thân thiết, trả lời tới sau khi đóng hộp tài khoản |
| `3d2c8266e` | DN1: câu báo thừa khi đăng nhập bằng mã Authenticator |
| `2df48b064` | LT1: hộp chat Long Tu 612 tự cuộn xuống dòng vừa tới |
| `c0104af1a` | HH1: bảng cầu và số dư trên bàn Hắc Hồng 610 lúc còn ít ván (gồm cả HH2) |
| `1dda8abd2` | RB1: bảng cầu Tài Xỉu, MD5, xí ngầu live, Xóc Đĩa live khi lịch sử ngắn |
| `dc7c073b6` | V-TH-2: lịch sử Tam Hoa 602 dài dần |
| `f3e2a17c5` | P1: popup "Kích hoạt SĐT" báo mã nằm ở đâu theo server |
| `52b789465` | BL1: hết màn đen khi đổi màn |
| `e8e90d79e` | P2: nút "MỞ TELEGRAM" khi server gửi `url` |

- Cùng dòng với Go88. Khác: thư mục `T645/` (Go88 `T644/`); BCB5 ở `T639/HeaderUi.ts:335-336` (Go88 `T638/HeaderUi.ts:383-384`); LY1 ở
  `T627/LayerLoyalty.ts` (Go88 `T626/`); RB1 ở `T744/TXSTLiveDragonTail.ts` (Go88 `T743/`); BL1 ở `T592/LoadingScene.ts:686-708`, `:1055-1072`,
  `T070/BaseScene.ts:577-582`, `:624-633`, `T589/MiniGameNode.ts:1287` (Go88 lệch dòng).
- 🔴 **N11** `subgames/numbergame/scripts/T645/TableMiniNumberGameUI.ts:115-125`, `TableSupperNumberGameUI.ts:83-88`, và hai prefab `_frompack/TableMiniNumberGameContent.prefab`,
  `_frompack/TableSupperNumberGameContent.prefab`.
  - Lỗi: lớp cha của Hitclub đặt tên cửa thứ ba của Warrior là `l3rd` / `l3rdBtn`, hai lớp con vẫn ghi `l3nd` / `l3ndBtn` ⇒ khung tỉ lệ đầu tiên của bốn bàn Mini và Supper ném lỗi, và
    bàn đó không hỏi tỉ lệ nữa.
  - Vá: đổi tên ở hai lớp con **và** gắn hai ô đó trong hai prefab. Hợp đồng §8 ghi prefab đã gắn sẵn: không đúng, hai prefab này không gắn tên nào, chỉ đổi tên thì vẫn ném lỗi vì ô rỗng.
    Mỗi ô trỏ về đúng nhãn và nút mà prefab Go88 dùng; hai prefab của hai cổng trùng nhau từng đối tượng.
  - **Người chơi thấy gì khác:** bốn bàn Mini Game và Supper hiện tỉ lệ, bóng, đồng hồ và cược được. Hiện nay bảng đứng im. Cửa thứ ba của bàn Mini ghi "3rd" (Go88 ghi "3nd", chữ gốc, để nguyên).
  - Kiểm bằng Preview, sáu bàn, mỗi bàn ba lượt hỏi tỉ lệ: trước `[3, 3, 0, 0, 0, 0]` lượt hỏi tiếp và ném `Cannot set properties of undefined (setting 'string')`; sau
    `[3, 3, 3, 3, 3, 3]`, 0 lỗi. Cửa "Blue"/"Red" của Supper và "2nd"/"3rd" của Mini gửi đúng `next_h` / `next_l`.
  - Chưa kiểm: pha e2e `numbergame-flow` với server thật, chờ bản build gói Z.

#### Kết quả build và kiểm gói Z (bản build `e8e90d79e`, 27/12)

**Trạng thái: ĐÃ PHÁT HÀNH 27/12 18:06 (`hitclub-2712z`, bản phát hành `2f2efab19781e0c3`, thay `9e1b976fa12a99d5`).** Lead chạy mười pha e2e trên bản này, đều đạt; 609 mở ở Hitclub cùng lúc. Build bằng dòng lệnh như gói Y, 13:35–15:50 (máy bận nên lâu), exit 0, ra `Client/_build/hitclub-2712z/web-mobile` (thư mục mới).
- `buildcheck.py post`: đạt mọi mục về bản build (12 325 tệp, 8 `script src`, không profile). Tệp nhật ký của editor không đọc được vì editor Go88 mở sẵn đang giữ nó, nên phần nhật ký kiểm trên đầu ra dòng lệnh
  (`dot-y/post-stdout.py`), như Go88 ở gói Y: 0 dòng lỗi, 58 gói. Ba dòng FAIL đã biết: kho của các bản editor khác (hai dòng), và ba dòng `Load profile failed: local://settings.json` chỉ có ở đầu ra dòng lệnh.
- Bảng băm. Lệnh: `cd C:/Hitclubgo88/Client/_build/hitclub-2712z/web-mobile && find . -type f -print0 | LC_ALL=C sort -z | xargs -0 sha256sum -b > ../sha256.txt && sha256sum ../sha256.txt`
  ⇒ `b8977a4caefb511cbb838d1a1fcaa9b122833e9e14e67111637610ea1292846f`.
- So với bản đang chạy (`hitclub-2612`): 12 245 tệp trùng từng byte, 80 tệp mới hoặc đổi, 79 tên cũ bỏ đi. So với bản gói Y (`hitclub-2712`): 17 tệp mới hoặc đổi. Truy hai chiều: tệp nào cũng về một
  tệp nguồn đã vá, và tệp nguồn nào cũng có mặt trong bản build. Engine không đổi (`cocos2d-js-min.46407.js`).

Kiểm trên bản build, không đăng nhập, máy chủ tĩnh của làn, so từng số với Preview hoặc với bản gói Y:

| Việc | Bản mới |
|---|---|
| 28 bài của gói Z (609, Keno, Long Tu, Hắc Hồng, bảng cầu, đăng nhập, hộp tài khoản, P1, P2, BL1) | như cột "Sau" của bảng Preview |
| BL1, đăng nhập → sảnh | đen 0,33 giây, một khung hình (cùng bộ đo, bản gói Y 8,5 giây); màn đứng hình như trước |
| BL1, vào game; về sảnh; tải game bị từ chối | đen 0–0,1 giây; 0,1–0,4 giây; sảnh còn nguyên, "Tải game thất bại!" |
| 15 bài của gói Y, trong đó F-1 trên 34 prefab | trùng bản gói Y |
| Các bài của gói X: sảnh, 21 popup luật, Bát Môn, Tam Hoa, Aviator, phòng Xóc Đĩa, ẩn/hiện trang 10 lần | trùng bản gói Y; `lobby_art_check` 0 MISSING, 0 MISFIT, 3 DEFAULT |

Cạm bẫy: **mã thoát 0 của một bài trang không có nghĩa là bài đã chạy.** Máy đầy tải thì trang không vào được cảnh (`timeout …` nằm trong kết quả) mà kịch bản vẫn in `exit=0`: tám bài phải chạy lại. Luôn so từng số
với một lượt đã biết là đúng.

Mười pha e2e của lead: numbergame, russianroulette, longtu, daovang, baucuabonus, lode, phone, totp, hachong, batmon.

Chưa kiểm: mọi thứ sau đăng nhập ngoài mười pha đó, P2 với bot thật.

### Chờ gói sau — SP1 vào sảnh nhanh, HT1 hộp tài khoản đóng sớm, BM1 kết quả Bầu Cua Mini, SD1 Sicbo Dragon, AK1 tên hình Ktek, NK1 rời game 9831 (27/12, phiếu 04), sau bản build `e8e90d79e`

**ĐÃ PHÁT HÀNH 28/12 trong `hitclub-2812c`** (build lần đầu ở `_build/hitclub-2712b`, mã bản `89847edc2ce4db31`). Trên `portal/hitclub-m1` (chưa push), sau `e8e90d79e`:
`547874e7e` và `5faa27038` SP1 (`T589/LobbyViewController.ts:406-410`, `T589/LobbyGameInfo.ts:23`, `:56-65`); `34676a127` HT1 (hai tệp hộp tài khoản ở `T627/`, Go88 `T626/`; còn lại cùng dòng). `1895772f1` BM1 (`T360/StaticPopupController5998.js:57-59`). `206869e69` SD1 (`ktek_rng_3998/scripts/T408/SwitchDynamicAsset3998.js:33-39`). `8bd0776d0` AK1 (tên của 185 hình trong tám gói Ktek, không sửa mã). `735b2e534` NK1 (ba script của `ktek_slot_9831` và engine-patch).
Lỗi, vá, số đo của cả hai cổng và việc chưa kiểm: mục cùng tên của [`../go88/VA-CLIENT.md`](../go88/VA-CLIENT.md). SP1: Hitclub có 25 ô Spine (Go88 11), nên được lợi nhiều hơn:
dựng các ô từ 4,6–5,0 giây còn 0,4–0,5 giây; bộ đệm hình ở sảnh từ 316 MB còn 70 MB.

### Bước sau khi build — sáu tệp hình được đặt lại đúng tên (28/12, lead), trên bản build `735b2e534`

**`_build/hitclub-2812` (mã bản `dd62484d8ba8a517`) thay `hitclub-2712b`; bước này có trong bản đã phát hành `hitclub-2812c`.** Lỗi, bước vá `tools/client_subasset_names.py` (chạy sau khi build, trước khi làm bảng băm), chốt chặn
ở công cụ phát hành, số đo của cả hai cổng: mục cùng tên của [`../go88/VA-CLIENT.md`](../go88/VA-CLIENT.md).

### Vá chờ gói kế tiếp — AU1 âm thanh bị tắt hai lần (28/12, phiếu 04), sau bản build `735b2e534`

**ĐÃ PHÁT HÀNH 28/12 trong `hitclub-2812c`.** `1b8d29666` trên `portal/hitclub-m1` (chưa push), chỉ đổi engine-patch. Lỗi, vá và cách kiểm của cả hai cổng: mục cùng tên của [`../go88/VA-CLIENT.md`](../go88/VA-CLIENT.md).

### Vá chờ gói kế tiếp — KL1 cảnh vào của Khủng Long 633 (28/12, phiếu 04), sau bản build `735b2e534`

**ĐÃ PHÁT HÀNH 28/12 trong `hitclub-2812c`.** `60eac23aa` trên `portal/hitclub-m1` (chưa push), một dòng trong `g9809-VI.fire`. Lỗi, vá, cách kiểm của cả hai cổng và hai việc thấy thêm: mục cùng tên của [`../go88/VA-CLIENT.md`](../go88/VA-CLIENT.md).

### Vá chờ gói kế tiếp — RS1 đổi cỡ cửa sổ trong game Ktek, C5, C6 (28/12, phiếu 04), sau bản build `735b2e534`

**ĐÃ PHÁT HÀNH 28/12 trong `hitclub-2812c`.** `0e2024e18` trên `portal/hitclub-m1` (chưa push), tệp `T022/CanvasScene.ts`.

- Người chơi thấy khác: đổi cỡ cửa sổ trên bàn Sicbo 3932 và 3998 thì bàn hết co lại, hết dải đen; nút MINI GAME không còn ra ngoài màn hình.
- Không gỡ hàm đổi cỡ ở `onDestroy`: gỡ thì khung MINI GAME đứng ở cỡ cũ. Canvas đã huỷ thì hàm chỉ bỏ phần chỉnh khung và phần ép cỡ 1560×720.
- Lỗi, số đo và cách kiểm của cả hai cổng: mục cùng tên của [`../go88/VA-CLIENT.md`](../go88/VA-CLIENT.md).

### Bản build `hitclub-2812b` — sáu vá của `hitclub-2812` cộng AU1, KL1, RS1 (28/12, phiếu 04), bản xin phát hành

Bản xin phát hành cho tới 20:06 ngày 28/12, nay thay bằng `hitclub-2812c` (mục bên dưới). Commit client `0e2024e18`, mã bản `c8731424fdf29d47`, 12.325 tệp, bảng băm
`a4e09e8b04ead27f9349b62d90a35e9fafc0365f1e53c6123c5c5aa3d184d58a`.

- Mọi bài chơi thử đạt trên chính bản này với máy chủ thật ở máy: đăng nhập và sảnh 28, Sâm 20, Tài Xỉu MD5 22 mục, cửa sổ Tài Xỉu thường, vào lại sáu game Ktek 6 trên 6. AU1, KL1, RS1 đều đo trước và sau.
- Khác `hitclub-2812` ở chỗ nào, phép so engine, số đo của cả hai cổng, lỗi còn lại của 633 (ở server) và việc chưa kiểm: mục cùng tên của [`../go88/VA-CLIENT.md`](../go88/VA-CLIENT.md).

### Vá chờ gói kế tiếp — AZ1 máy chủ của Kho Báu Aztec 635 (28/12, phiếu 04), sau bản build `0e2024e18`

**ĐÃ PHÁT HÀNH 28/12 trong `hitclub-2812c`.** `c23fe216b` trên `portal/hitclub-m1` (chưa push): `T779/C6_AZTEC_SettingsRepository.ts:17`, `T779/C6_AZTEC_ApiClient.ts:21`, `T783/C6_AZTEC_BalancePanel.ts:59`.

- Game gọi `/c6` của chính trang thay cho máy chủ của nhà cung cấp cũ, nên vào được bàn thay vì đứng ở màn tải.
- Người chơi Hitclub thấy khác: avatar trong game lấy từ atlas 103 (của Hitclub, có sẵn trong client), trước vá là 102 của Go88.
- Capybara và Bóng Đá Nova không đổi gì. Lý do, số đo trước và sau của cả hai cổng, việc chưa kiểm: mục cùng tên của [`../go88/VA-CLIENT.md`](../go88/VA-CLIENT.md).

### Vá chờ gói kế tiếp — AZ2 rời Kho Báu Aztec giữa lúc quay (28/12, phiếu 04), sau bản build `0e2024e18`

**ĐÃ PHÁT HÀNH 28/12 trong `hitclub-2812c`.** `b9d6f19ad` + `cf12b7261` trên `portal/hitclub-m1` (chưa push), tệp `T784/C6_AZTEC_ReelMotorBase.ts:295`, `:390`, `:426` và
`T784/C6_AZTEC_ReelGroupController.ts:363`, `:559`. Rời bàn khi trục còn quay thì hết ném lỗi ở mỗi khung hình; người chơi không thấy khác.
Nguyên nhân, số đo, bẫy về component đã huỷ: mục cùng tên của [`../go88/VA-CLIENT.md`](../go88/VA-CLIENT.md).

### Bản build `hitclub-2812c` — `hitclub-2812b` cộng AZ1, AZ2 (28/12, phiếu 04), chạy tới 29/12

**ĐÃ PHÁT HÀNH 28/12 22:36 (chủ duyệt), thay `2f2efab19781e0c3` (`hitclub-2712z`).** Quay lui về trước bản này thì đóng công tắc 621, 622, 623, 624, 628, 632, 635
và đưa ô Kho Báu Aztec về lại diện bảo trì. Commit client `cf12b7261`, mã bản `178a4ebf2a0f188e`, 12.325 tệp, bảng băm
`dee85b5e9fe07f66a6388daa77ab5676dae637de89c617e8d58a6bd54cef89f8`.

- Khác `hitclub-2812b` chỉ ở năm module mã của Aztec và các tệp ghi tên theo tệp mã đó. Người chơi thấy khác: vào được Kho Báu Aztec khi công tắc 635 mở.
- Đăng nhập và sảnh, vào lại 621, Kho Báu Aztec với máy chủ thật ở máy: đều đạt. Số đo của cả hai cổng và việc chưa kiểm: mục cùng tên của [`../go88/VA-CLIENT.md`](../go88/VA-CLIENT.md).

### Vá chờ gói kế tiếp — AZ3 âm thanh sau khi rời Kho Báu Aztec (28/12, phiếu 04), sau bản build `cf12b7261`

**Đã phát hành 29/12 trong `hitclub-2912` (mục cuối tệp).** `9dfb68d73` trên `portal/hitclub-m1` (chưa push), tệp `T784/C6_AZTEC_ReelGroupController.ts:306`, `:559` và `T784/C6_AZTEC_ReelMotorBase.ts:567`. Người chơi không thấy khác.
Lỗi, số đo, chỗ chưa vá: mục cùng tên của [`../go88/VA-CLIENT.md`](../go88/VA-CLIENT.md).

### Vá chờ gói kế tiếp — hình tiếng Việt của bốn slot v3 (28/12, phiếu 04), sau bản build `cf12b7261`

**Chủ duyệt 28/12, đã phát hành 29/12 trong `hitclub-2912` (mục cuối tệp).** `c1a3fccdb` + `ddde7a18a` trên `portal/hitclub-m1` (chưa push), nằm sau AZ3. 41 tệp `.fire` và `.prefab` của 9697, 9710, 9775, 9809 (gid 632, 631, 634, 633), giống Go88 từng tệp.

- Người chơi thấy khác: chữ trong hình của bốn game đổi sang tiếng Việt, hộp thông báo của 9809 và 9775 hiện đủ dấu.
- Đã mở từng bảng trên Preview của cổng này: 0 hình trống, 0 chữ thiếu, 0 lỗi. Danh sách chỗ còn tiếng Anh, cách kiểm, việc chưa kiểm: mục cùng tên của [`../go88/VA-CLIENT.md`](../go88/VA-CLIENT.md).

### Vá V-TH-2 (TH6) — năm nút của Tam Hoa gọi nhầm lớp của Hắc Hồng (29/12, phiếu 04), sau bản build `cf12b7261`

**Đã phát hành 29/12 trong `hitclub-2912` (mục dưới).** `cd51cb7f3` trên `portal/hitclub-m1` (chưa push), năm dòng `_componentId` trong ba tệp của `assets/subgames/dynastywheel/`, giống Go88 từng byte.
Người chơi thấy khác: hai nút lật trang của danh sách người chơi ở Tam Hoa bấm được. Lỗi, các dòng, cách kiểm của cả hai cổng: mục cùng tên của [`../go88/VA-CLIENT.md`](../go88/VA-CLIENT.md).

### Bản build `hitclub-2912` — `hitclub-2812c` cộng AZ3, hình tiếng Việt bốn slot v3, V-TH-2 (29/12, phiếu 04), ĐANG CHẠY

Chủ duyệt 29/12, lead phát hành 09:15. Quay lui về `hitclub-2812c`: `178a4ebf2a0f188e`. Commit client `cd51cb7f3`, mã bản `97f08c7dcab3abef`, 12.628 tệp, bảng băm `2ca031c95b563ef98f6ab1bc0dc8ca36ab5087a93d45c29fa46a284ba4338136`.

- Người chơi thấy khác so với bản trước: chữ trong hình của bốn slot v3 là tiếng Việt; nhãn "Tổng kết", "Chơi thường", "Game thường" ở "Chi tiết cược" hết mất chữ; Tam Hoa lật được trang danh sách người chơi.
- Tám bài chơi thử với máy chủ thật ở máy đều đạt, 0 mục trượt. Số đo của cả hai cổng, khác bản cũ chỗ nào, việc chưa kiểm: mục cùng tên của [`../go88/VA-CLIENT.md`](../go88/VA-CLIENT.md).
