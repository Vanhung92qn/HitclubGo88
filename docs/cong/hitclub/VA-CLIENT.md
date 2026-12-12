# Thay đổi trên client Hitclub (repo `H:\clients\hitclub`)

Quy tắc: `CLAUDE.md` §7, §9 — client được sửa cho hợp server mới, sửa ở **nguồn** rồi build lại; không sửa tay trong bản build.
Thứ người chơi **thấy** thì đề xuất trước. Khuôn: [`../go88/VA-CLIENT.md`](../go88/VA-CLIENT.md) — Hitclub là cùng client đời B, các vá
giống Go88; tệp này ghi chỗ Hitclub khác và dòng của Hitclub.

Mỗi mục: commit trong repo client · tệp:dòng · lý do · cách kiểm. Dòng dẫn là của commit ghi kèm; "gốc" là dòng của `a2227eca9`
(mã giống `2652deced` và `5cde3ad30`).

**Client**: repo `H:\clients\hitclub` (clone của `H:\out\hitclub_PROJECT`, nhánh `cocos-2.4`), nhánh `portal/hitclub-m1`, tách từ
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

## Mốc 1 — chạy trên tên miền của ta tới màn đăng nhập (2026-12-12, `portal/hitclub-m1` = `e62ccff6c`)

**Trạng thái: mã xong, CHƯA BUILD, CHƯA KIỂM TRÊN TRÌNH DUYỆT.** Build sau Go88, cùng quy trình. Cột
"Kiểm" ghi phép kiểm tĩnh **đã làm**; phép kiểm trình duyệt **sẽ làm** giống hệt Go88 (cột "Kiểm" của Go88, đổi `/8go88` thành `/ahit`).

| # | Commit | Tệp | Thay đổi | Lý do | Kiểm |
|---|---|---|---|---|---|
| 1 | `ffec19c21` | `assets/scripts/T672/`: `CallSec`, `CallSec2`, `CallSec3`, `CheckSecurity`, `HandleError`, `HandleError2`, `HandleError3`, `SecFuncs`, `SecFuncs2`, `SecFuncs3`, `SecRequest`, `SecRequest2`, `SecRequest3`; `T673/`: `EnumDefination`, `EventHandlerV2`, `GDataUtils`, `HandleErrorV2`, `RequestSecV2`, `RequestSecV2Interval` (tệp `.ts`) | Như Go88 #1; tệp đã vá chép từ Go88, chỉ đổi đường dẫn nhật ký | Như Go88 #1. 17/19 tệp gốc trùng từng byte với Go88. `CheckSecurity` (dòng 16) và `RequestSecV2Interval` (dòng 36) chỉ khác mảng đã mã hoá; không giải. Gắn vào cùng 12 tệp như Go88; khác đường: `resources/NapRut/PopupNap`, `PopupRut` (Go88 `resources/TX/…`) | Tĩnh, đã làm: không `.meta` nào đổi. Đếm theo uuid (cả dạng nén) ra đúng 12 tệp gắn, có đối chứng dương. Không có import hay tra chuỗi từ ngoài họ T672/T673 |
| 2 | `a15279d92` | `T583/appConfig.js`, `appConfig-debug.js`; `T256/loadConfigAsync.js:33`; `T287/loadModuleConfigAsync.ts:26`; vỏ: mới `app-config.json`, xoá `config-enc-v2.json`; `packages/giu-vo-goc/vo-goc.json` | Như Go88 #2. Gốc hai bên trùng từng byte; sáu tệp kết quả trùng từng byte bản đã vá của Go88 | Như Go88 #2 | Tĩnh, đã làm: `cmp` sáu tệp với Go88 `fe4bbfc2d`: trùng |
| 3 | `ecfcce38d` | `T024/FirebaseAnalytics.ts:23-31` (`init`); xoá `assets/Ext/firebase2.js` + `.meta`; `T606/GameConfigManager.ts:758-759` (gốc 759-766); `T592/LoadingScene.ts:637-638` (gốc 637-643); `T592/LoadingSceneWebcc.ts:287-288` (gốc 287-293); `T024/ReCaptchaManager2.ts:20-22` | Như Go88 #3. Khối POST `collect_url` của GCM thay bằng comment; tên biến rút gọn khác Go88 (`C`, `E`) nên vá Go88 không áp nguyên được | Như Go88 #3. `isTrackingIOS = true` (dòng 12) chỉ dùng cho Firebase iOS, không chạy trên web | Tĩnh, đã làm: uuid `firebase2.js` (trùng uuid Go88) có 0 tham chiếu; cùng phép đếm thấy uuid `CallSec` ở 2 tệp (đối chứng dương). Chỉ `FirebaseAnalytics.ts` đọc `firebase`. Biến của ba khối đã bỏ: 0 tên chưa khai báo (TS 2304; phép này có đột biến ở Go88). Biên dịch TS 0 lỗi |
| 3b | `b6b4ca947` | `T606/GameConfigObject.ts:8-12` (gốc 8-10); `T606/GameConfigManager.ts:386-388` (gốc 386), `:531-533` (gốc 529) | `urlAPIGetAllGames`, `urlAPIEditFavorite`, `urlAPITrackingGame`, `urlSocketLiveGames`, `loginURL`, `registerURL` mặc định thành `""`, như Go88 | Riêng Hitclub ([`README.md`](README.md) mục 6): mặc định là host staging của chủ cũ. Profile ghi đè khi có khoá (`user.login_url`, `user.register_url`, `configLivestream.urlSocketLiveGames`, `favoriteGameConfig.*`); thiếu khoá thì client gọi bên thứ ba | Tĩnh, đã làm: biên dịch TS 0 lỗi; hai tệp không còn `stgame.win`, `sgame.tv` |
| 3c | `c05daabee` | `T606/GameConfigManager.ts:222-224` (gốc 222-223), `:259-260` (gốc 258), `:347-348` (gốc 345) | `numberGameApi`, `numberGameSocket`, `urlLode`, `urlQRCode` mặc định thành `""`, như Go88 | Riêng Hitclub: host bên thứ ba. `T645/NumberGameController.ts:298-299` và `T590/LodeRequestHander.ts:37` lấy giá trị này vô điều kiện ⇒ thiếu khoá profile thì mặc định quyết host. `urlQRCode` không ai đọc | Tĩnh, đã làm: biên dịch TS 0 lỗi; tập host trong mã bằng Go88, trừ hai mục ở "Ghi nhận" (lệnh đo ở cuối tệp) |
| 4 | `1c4a666dc` | `T024/ProfilerService.ts`: cùng dòng với Go88 #4 (`:18`, `:48-76`, `:148-167`, `:168-174`; gốc cũng cùng dòng); `T606/GameConfigManager.ts:91-92` `profileUrl` `"/ahit"` (gốc 91: URL của chủ cũ, đoạn cuối `ahit`) | Như Go88 #4: profile luôn là `GET location.origin + "/ahit"`; lớp phủ demo `/ahitdemo` | Như Go88 #4 | Tĩnh, đã làm: dựng bằng hợp nhất ba chiều (gốc Go88 → Go88 đã vá, áp lên gốc Hitclub); che chuỗi thì giống hệt bản Go88 đã vá, trừ đường dẫn nhật ký. Không còn `githubusercontent`, `readConfig`, `MIDIService`, `.ref`. Ba hàm bỏ đi không được tệp nào khác gọi. Biên dịch TS 0 lỗi |
| 5 | `6817e71e3` | `build-templates/web-mobile/index.html`. Gốc: 8 canonical, 9 `google-site-verification`, 62-63 script (comment), 64-65 CDN, 66-67 reCAPTCHA, 72-92 khối có `onClick` (comment), 93 `oncontextmenu`, 112-115 khối "mạng yếu" (comment), 133 howler (comment), 136 `wasm_exec.js`, 138-226 script nội tuyến. Mới: `lib/boot.js`, `lib/boot-start.js`, `lib/polyfill.min.js`, `lib/swipe-up.js` + 2 tệp giấy phép. Xoá `wasm/` | Như Go88 #5, sửa trên `index.html` của Hitclub (khác Go88). `boot.js` không có `canvas.ontouchstart`: gốc Hitclub để nó trong comment. Tiêu đề, chữ, ảnh giữ nguyên | Như Go88 #5. Thêm: thẻ `google-site-verification` cho chủ cũ nhận tên miền của ta trong Google Search Console. `wasm/` trùng từng byte Go88; `dkm` vẫn được đọc ở `T619/PopupDangNhap.ts:439` | Tĩnh, đã làm: 0 `<script>` nội tuyến, 0 `\son[a-z]+=`; 8 thẻ script, cùng thứ tự Go88; mọi `src`/`href` cùng origin. `node --check` 4 tệp `lib/` đạt. 0 CR, 0 BOM |
| 6 | `5715afd5b` | `T606/GameHTTPManager.ts:307-324` (`onXHRBinaryReady`; gốc 307-314) | Như Go88 #6; vá Go88 áp nguyên | Như Go88 #6 | Tĩnh, đã làm: biên dịch TS 0 lỗi. Như Go88, `getHTTPBinary` có đúng hai chỗ gọi (`ProfilerService.ts:78`, `:152`) và `onXHRBinaryReady` chỉ được gọi ở GHM:393 |
| 8 | `bf58dc6b9` | `T256/loadConfigAsync.js:133-134, 141-142` (gốc 148, 155; từ vá 9 là 136-137, 144-145); `T287/loadModuleConfigAsync.ts:11-12, 16-17` (gốc 11, 15) | Như Go88 #8: 4 ô `dsn` thành `""` | Như Go88 #8. Gốc hai tệp trùng từng byte Go88 (mục 2) ⇒ cùng DSN, cùng dòng | Tĩnh, đã làm: biên dịch TS 0 lỗi, `node --check` đạt; `sentry.io` có 0 lần trong `assets/*.ts`, `*.js` |
| 9 | `c1a8636df` | `T256/loadConfigAsync.js:85-96` (`var u`; gốc 100-108) | Như Go88 #9 | Như Go88 #9: hồi quy của vá 2 (Preview Go88 bắt được). Tệp gốc trùng Go88 ⇒ cùng lỗi | Tĩnh, đã làm: `cmp` hai tệp `T256`, `T287` với Go88 `af0f616d7`: trùng, trừ đường dẫn nhật ký trong comment |
| 10 | `e62ccff6c` | `T607/RMCLocalizeConfig.ts:3-6` | Như Go88 #10: `urlCSV` mặc định `""` | Như Go88 #10. Ở Hitclub, `LocalizeManager.fetchRemoteLanguageData` được gọi lúc khởi động ở `LoadingScene.ts:826` | Tĩnh, đã làm: `web.hit.club` có 0 lần trong `assets/*.ts`, `*.js` (ở `a2227eca9` có 1 lần, chính ở tệp này) |

### Thư viện chép vào vỏ

`lib/polyfill.min.js`, `lib/swipe-up.js` và hai tệp giấy phép trùng từng byte bản của Go88: nguồn, `integrity`, `sha256` ở bảng
[`../go88/VA-CLIENT.md`](../go88/VA-CLIENT.md) mục "Thư viện chép vào vỏ" (đã đo lại `sha256` trên bản Hitclub: khớp).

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
- **Vỏ, 404 cùng origin có từ gốc**: `style-mobile.css:482` (`splash/thanh_loading1.png`), `:505` (`fonts/MyriadPro-Bold.ttf`),
  `fsc/cmn.js:683`, `:767` (`/images/rect_Panel.png`, `/images/rect_Scoll.png`). Các tệp này không có trong vỏ gốc. Không ra ngoài
  origin; không phải lỗi của vá.

### Còn lại cho Pha 3 — host bên thứ ba trong mã game

Như bảng Pha 3 của [`../go88/VA-CLIENT.md`](../go88/VA-CLIENT.md). Đo cùng một lệnh trên hai repo (đếm thô, chưa bỏ host tài liệu):
`git grep -I -h -o -E "(https?|wss?)://[A-Za-z0-9.-]+\.[A-Za-z]{2,}" HEAD -- 'assets/*.ts' 'assets/*.js' | sed -E 's#^(https?|wss?)://##' | sort -u`
- Hitclub `c05daabee`: 68 host; Go88 `fe4bbfc2d`: 67.
- Sau vá 10 (bớt đúng `web.hit.club`): Hitclub `e62ccff6c` 67 host; Go88 `e90d121e5` 66.
- Chỉ Hitclub: `gamego88.club` (`taiApp`), `play.hit21.club` (`currDomain`). Chỉ Go88: `play.go88q.com` (`currDomain`).
