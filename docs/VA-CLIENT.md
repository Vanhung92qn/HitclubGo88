# Thay đổi trên client (repo `C:\Sunwin\Client`)

Quy tắc: `CLAUDE.md` §7 — client được sửa cho hợp server mới (chỉ thị chủ dự án 2026-10-05), sửa ở **nguồn** rồi build lại
bằng `Client/tools/build-web.ps1`; không sửa tay trong bản build. Thứ người chơi **thấy** thì đề xuất trước.
Mỗi mục: commit trong repo client · tệp:dòng · lý do · cách kiểm. Dòng dẫn là của commit ghi kèm.

**Thư mục:** repo client chuyển từ `C:\SourceCode\Client` về `C:\Sunwin\Client` ngày 2026-12-25. Các mục có ngày bên dưới giữ đường
dẫn lúc viết.

**Nhịp phát hành (chủ dự án, 2026-11-18):** vá client nhỏ xong thì **chưa build, chưa phát hành**: gộp vào `main` của repo client,
ghi mục ở đây với dấu "CHỜ GÓI: chưa build/phát hành", rồi đợi. Lần build kế tiếp (có vá lớn, hoặc chủ dự án bảo phát hành) dựng
**một lần** từ `main` và mang theo mọi vá đang chờ; mục phát hành kể tên từng vá nó mang. Lý do: mỗi vòng build + phát hành tốn
hàng chục phút và chủ dự án phải tự chạy lệnh, vá nhỏ không đáng một vòng riêng. Vá mà một game đang mở trên prod cần ngay (thiếu
nó game hỏng) thì báo chủ dự án để chủ chọn phát hành sớm hay chờ. Sau mỗi lần phát hành, `main` của repo client tua tới đúng
commit đã phát hành: `main` = bản đang chạy + các vá đang chờ.

## P2 — khởi động tới màn đăng nhập trên một origin (2026-10-05, client `main` = `c5b410a8`)

| # | Commit | Tệp | Thay đổi | Lý do | Kiểm |
|---|---|---|---|---|---|
| 1 | `291486e5` | `build-config.web-mobile.json`, `tools/build-web.ps1` | Cấu hình build vào repo (dựng lại từ dòng 6 nhật ký build 2026-10-04, bỏ `configPath`); script build: gỡ `ELECTRON_RUN_AS_NODE`, chờ đến khi nhật ký báo `build success`, ghi `build/web-mobile/build-info.json` (commit, sạch/bẩn, phiên bản Cocos, thời gian) | Bản build cũ dựng từ thư mục ngoài repo, tệp cấu hình đã mất — không tái lập được | Build lại từ repo: 21.455/21.510 tệp trùng từng byte với bản cũ; phần khác giải thích ở "Lỗi có sẵn" |
| 2 | `57b536b5` | `build-templates/web-mobile/index.ejs` (dòng 7–25 cũ), xoá `sw.js` (cả bản trong lớp client) | Bỏ hẳn service worker: đăng ký, listener `REDIRECT_TO_BACKUP`, `<meta name="sw-valid">` | Cơ chế dự phòng tên miền + thử lại ngầm (50 lần × 6 s mỗi GET hỏng) của nhà vận hành cũ: che lỗi, gây khó gỡ rối | Bản build: không chuỗi `serviceWorker`, không `sw.js`; trình duyệt: 0 đăng ký (bản cũ: có SW hoạt động); E2E `service-worker` |
| 3 | `5b883522` | `index.ejs:207, 288, 296, 298-310`; mới `lib/boot-dom-guards.js`, `lib/boot-endpoints.js` (vẫn đồng bộ, vẫn trước SystemJS), `lib/boot-start.js` | 0 script nội tuyến, 0 thuộc tính `on*=` (bỏ `oncontextmenu`, gắn bằng `addEventListener`) | CSP `script-src 'self' 'unsafe-eval' 'wasm-unsafe-eval'` không cần mã băm từng bản build | Bản build: 9 thẻ `<script src>` đúng thứ tự, 0 nội tuyến; trình duyệt dưới CSP đó: vào sảnh, 0 vi phạm (bản cũ: 4 script bị chặn, không khởi động) |
| 4 | `a3b0eaf1` | `build-templates/web-mobile/endpoints.json:4, 11, 12` (+ bản trong lớp client, giữ giống hệt) | `web_config_2` = `cau-hinh/swebv363.json`; `theo_doi` = `""`; `api100` = `/api100` (tương đối); bỏ `sw_du_phong` | `api100` rỗng ⇒ client tự suy `https://api100.<tên miền>` (máy lạ); `web_config_2` rỗng ⇒ sau 5 s client tải lại chính trang; tracking bên thứ ba cũ | Mọi chỗ dùng `api100` đi qua XHR (không `new URL()`); trình duyệt: `GET /api100/gameapi/public/jackpot/all` 200; E2E `origin` |
| 5 | `cfdad897` | `extensions/vo-trang-goc/goc/application.goc.js` (bỏ dòng 13–118 và 863–881 cũ; ghi chú ở 756–758) | Bỏ khoá AES-128-CBC + IV của chủ cũ và đường `?token=` (giải mã vào `localStorage.data_from_lp` ⇒ tự đăng ký/đăng nhập từ trang landing cũ) | Bí mật của người khác; token hỏng làm game không bao giờ khởi động | Bản build: không còn khoá, IV, CryptoJS; `?token=abc!`: bản mới vào sảnh, bản cũ treo |
| 6 | `5f5941fa` | `assets/base/_restored_scripts/r000/ForceUpdateHandler.ts:44-49`, `BundleManager.ts:1589-1597` | Hỏi `bundle_config.json` mỗi **60 s** (cũ: 10 s), bỏ `?time=`; `loadRemote(…, {cacheAsset: false})` | Mỗi client mở game gửi 6 yêu cầu/phút không cache được; giờ trình duyệt hỏi lại và nhận 304 | Trình duyệt: các lần hỏi cách 60,01 s, lần 2 trở đi 304; E2E `idle-bundle-config` |
| 7 | `c5b410a8` | `assets/_restored_scripts/main/WebDownloadingView.ts:304-314` | Tải `bundle_config.json` **một** lần lúc khởi động (cũ: lệnh `sendGET` bên trong được tính như đối số ⇒ 2 lần, chạy `loadGame` 2 lần) | Lỗi của bản dịch ngược | Trình duyệt: 1 yêu cầu lúc khởi động |

**Kiểm đầu–cuối trên production** (`tools/vps.sh e2e`, client release `997cda1fe69cbf23`): 21/21 phép kiểm đạt — mọi
yêu cầu chỉ tới `https://varder4.online`, 0 vi phạm CSP, 0 lỗi HTTP, `regdis` → `get-bid` → `jackpot/all` đúng thứ tự,
`jackpot/all` 0,2 s sau `regdis` (không phải bộ đếm dự phòng 10 s). Đột biến trên hệ thật: dừng API ⇒ 8 phép kiểm đỏ.

## P3 — vá client #1: đăng nhập (2026-10-05, client nhánh `p3/login`: `3fa1a6a3`, soát vòng 1 `9ae1879b`, vòng 2 `d06eb84a`, vòng 3 `eb1c2834`, vòng 4 `8cde7a2d`, vòng 5 `72d17e30`, vòng 6 `c8661a48`)

Hợp đồng: `docs/HOP-DONG-DANG-NHAP.md`. Chủ dự án duyệt hai thay đổi người chơi thấy (2026-10-05): ô mật khẩu không còn
điền sẵn; lỗi mạng khi đăng nhập/đăng ký hiện hộp lỗi thay vì quay vòng 10 giây rồi im lặng.

| # | Tệp | Thay đổi | Lý do | Kiểm |
|---|---|---|---|---|
| 1 | `assets/base/_restored_scripts/r000/AuthenHandler.ts` (viết lại), xoá `assets/_restored_scripts/_chunks_common/auth-lib-prod.es.ts`, `auth-lib-dev.es.ts` (+ `.meta`) | Giữ nguyên API (`create`, `setOnSuccess`, `setOnFailure`, `doLogin`, `doRegister`) ⇒ 5 chỗ gọi không đổi; ruột: `fetch POST services.id` JSON `{command: login\|register, …}`. Mọi phản hồi của server (lỗi hay không) → `onSuccess` (người gọi hiện thông báo); chỉ lỗi truyền tải (mạng, quá 9 s — xem #8, HTTP lỗi, thân hỏng) → `onFailure` (hộp lỗi có sẵn). Thêm `AuthenHandler.signOut()` | Thư viện cũ: mã làm rối, khoá RSA của chủ cũ, iframe + postMessage không kiểm origin; trên một origin HTTPS nó không bảo vệ gì (khoá PBKDF2 và khoá MD5 nằm sẵn trong client); mất phản hồi = im lặng 10 s | E2E `login-flow` (cả hai bộ mã) + đột biến `silent-login` |
| 2 | `LoginPopup.ts:448, 480, 539-549`; `RegisterPopup.ts:650, 678`; `LobbyViewController.ts:898, 931, 1140, 1286, 1416` | Không ghi mật khẩu (base64) vào `localStorage` nữa (6 chỗ); lần tự đăng nhập kế tiếp xoá bản đã lưu; không giữ mật khẩu trong bộ nhớ sau đăng nhập (`GameConfigManager.password = ""`); ô đăng nhập chỉ điền sẵn tên | Tự đăng nhập vốn chỉ dùng refresh token (`LobbyViewController.ts:956-968`); mật khẩu thô trong `localStorage` là mồi cho XSS/máy dùng chung | E2E `login-flow`: sau đăng ký khoá `TE9HR0VEX1BBU1NXT1JE` không tồn tại |
| 3 | `ProfilesPopup.ts:330-339` | Nút đăng xuất gọi thêm `AuthenHandler.signOut()`: `POST /id {command:"logout", refreshToken}` + `Authorization` ⇒ server thu hồi **cả phiên**, rồi xoá `user_token`/`refresh_token` | Bản gốc chỉ gửi `[2,"Simms"]` qua socket — mà `LogOut` socket cũng là bước "đăng nhập lại" khi tab mở lại, nên server không thể thu hồi ở đó; hai token còn nguyên trong `localStorage` | E2E: sau đăng xuất cả hai khoá biến mất, `logout` trả `status 0`; test server: mọi thông tin xác thực của phiên chết |
| 4 | `LobbyViewController.ts:1467` sau vá (nhánh lỗi của `loginCompleted`, gốc LVC:1458-1494) | `loginToken` nhận `status 401` (phiên đã hết) ⇒ xoá hai token, `IS_LAST_LOGIN_SUCCEED = "false"` | Không thì mỗi lần tải trang lại gửi một refresh token chết và báo lỗi (cờ vẫn `"true"`); chỉ xoá khi 401, không khi "bận" (`status 1`) | Test server: phiên hết ⇒ 401; E2E: tải lại sau khi đăng nhập vẫn tự vào |
| 5 | `LobbyViewController.ts` `reloginCompleted` (nhánh mới) | Quay lại tab mà `loginToken` trả `401` ⇒ như #4 (xoá token **nếu vẫn là token vừa gửi**, cờ `"false"`), toast câu của server; `404` (khoá tài khoản) ⇒ hộp thoại như lúc tải trang, giữ token; rồi `GamePlayManager.logoutLocally()` (#6) — token được giữ thì **trả lại cờ** mà `onLoggedOut` vừa ghi `"false"` (vòng 3). `loginCompleted` cũng chỉ xoá token nó đã gửi | Vòng 1: #4 chỉ vá `loginCompleted`; quay lại tab bỏ qua 401 rồi đăng nhập lại socket bằng chữ ký chết ⇒ sảnh "trông như đã đăng nhập". Vòng 2: chờ `[2,true,0]` trên socket chết/đóng thì không bao giờ tới; tab khác vừa đăng nhập thì bị xoá mất token | E2E `login-flow` bước 7 "tab return" (phiên kết thúc ở nơi khác, socket sảnh chết) + đột biến `wait-for-logout-reply` |
| 6 | `GamePlayManager.ts` `logoutLocally()` (mới), `logout()` (nhánh socket đóng), handler `CallLogout` | `logoutLocally()`: xoá `logoutCb` cũ, đóng socket sảnh, chạy đường "đã đăng xuất" bằng **chuỗi JSON** `[2,true,0]`, rồi đóng cả socket minigame (vòng 3: một `[1,true]` minigame tới muộn mở lại minigame trên sảnh đã đăng xuất). Đăng xuất (sau REST logout) và 401 khi quay lại tab dùng nó — không chờ server | Vòng 1 truyền **mảng** vào `handleMessage`, mà hàm này `JSON.parse` đối số ⇒ ném lỗi ở mọi lần gọi (ra khỏi listener chạm: bộ điều phối chạm kẹt, nút chết tới khi tải lại). Chờ `[2,true,0]` thì hỏng ba kiểu: socket đóng/đang nối bỏ khung; socket chết sau NAT không trả; `logoutCb` cũ biến câu trả lời thành ĐĂNG NHẬP LẠI | E2E bước 8 "dead socket" (đăng xuất khi socket sảnh chết: sảnh đăng xuất ≤ 2 s, không màn chờ) + phép kiểm cuối "no event-listener error swallowed by the engine" — nguồn của nó là bước 3: OK của hộp đăng xuất bấm bằng cú chạm thật, `CallLogout` ⇒ `logoutLocally()` chạy ngay trong listener chạm (P4.6 vòng 6: trước đó không bước nào chạm thật, phép kiểm này chưa từng đỏ được; đột biến `touch-listener-throws`); bước 9a "pending re-login" (đăng xuất đúng lúc lần đăng nhập lại còn chờ trên socket chết — có kiểm tiền đề `logoutCb` đang đặt) + đột biến `keep-stale-logoutcb` |
| 7 | `LobbyViewController.ts` (4 chỗ gán `GameConfigManager.password`); `ChangePasswordPopup.ts:229`; `ProfilesPopup.ts:334` | `password = ""` sau mọi đường đăng nhập; đổi mật khẩu xong không giữ cũng không ghi `LOGGED_PASSWORD`; đăng xuất **xoá** khoá `LOGGED_PASSWORD` (bản gốc ghi `""`) | #2 sót: mật khẩu vẫn trong bộ nhớ trên một đường sống, và còn chỗ ghi `localStorage` | `grep`: không còn chỗ gán mật khẩu thật vào `GameConfigManager.password`, không còn `setItem(…LOGGED_PASSWORD…)` |
| 8 | `AuthenHandler.ts` | Hạn chờ 15 s → **9 s** (dưới bộ hẹn 10 s im lặng của 3 popup gọi) và tính cả lúc đọc thân; callback lấy **theo từng yêu cầu**; `signOut()` không bao giờ ném lỗi, cảnh báo khi server không xác nhận (`status ≠ 0`), quên luôn chữ ký và token **trong bộ nhớ** | Lần gửi trước trả muộn rơi vào spinner của lần sau; thân treo sau header không gọi callback; `signOut` ném ⇒ bỏ qua đăng xuất socket; chữ ký còn sống trong bộ nhớ ⇒ quay lại tab, minigame đăng nhập lại và mở ra trên sảnh đã đăng xuất | E2E: mọi bước đăng nhập/đăng xuất |
| 9 | `GameHTTPNetwork.ts` (7 hàm: `sendSimpleGET`, `sendSimpleGET2`, `sendGET`, `sendGETWithLoadingOnTop`, `sendPOST`, `sendPOST_2`, `sendPOSTWithoutResend`) | Trả lời HTTP có **thân rỗng** (Caddy trả 502 rỗng khi API sập) ⇒ đi đường lỗi của chính yêu cầu đó (`onerror`) | Trước đó im lặng mãi: `getTime` của các popup đăng nhập treo màn chờ vĩnh viễn | Đọc mã: nhánh mới chỉ chạy khi `readyState 4`, `status ≠ 0`, thân rỗng (lỗi mạng đã có `onerror` riêng — không gọi hai lần) |
| 10 | `GameNetworkReconnectHandler.ts` / `MiniGameGameNetworkReconnectHandler.ts` (`onShowGame`) | Quay lại tab mà socket đã bị **đóng có chủ đích** (`ws == null`: đăng xuất) ⇒ không làm gì; socket rớt (vẫn còn đối tượng) ⇒ nối lại như cũ | Vòng 3: sau `logoutLocally` tab không còn socket sảnh, mỗi lần quay lại tab vòng ping gửi vào hư không rồi cứ 5 s nối lại một lần khi tab khác đã đăng nhập (cờ `IS_LAST_LOGIN_SUCCEED` dùng chung) — màn đen chớp, tốn lượt mở socket của cả IP | E2E bước 11 "quiet tab" (tab đã đăng xuất, cờ `"true"` như tab khác vừa đăng nhập, quay lại tab ⇒ 0 socket mới trong 12 s) + đột biến `logged-out-tab-reconnects` |
| 11 | `LobbyViewController.ts` `setSocketTokens` (mới) — dùng ở `reloginCompleted` và 3 chỗ cũ (`loginCompleted`, `loginFromLPCompleted`, `registerCompletedFromLPCompleted`) | `wsToken` của phiên tab đang giữ được gắn vào **cả 14** URL socket, ở mọi câu trả lời đăng nhập của sảnh | Vòng 4: quay lại tab có thể **nhận phiên mới của tab khác** (tab khác đăng xuất rồi đăng nhập lại; chung `localStorage`) — `reloginCompleted` lưu `wsToken` mới nhưng URL giữ token của phiên đã chết ⇒ mọi lần mở socket sau đó bị từ chối 401, sảnh trông như đã đăng nhập mà chết. Đường đăng ký từ landing còn sót `PhisingLivestream` | E2E bước 10 "two tabs" (tab B đăng xuất rồi đăng nhập lại; tab A quay lại với socket chết ⇒ socket mới được nhận và `[1,true]`) + đột biến `stale-ws-token` |
| 12 | `LobbyViewController.ts` `loginEpoch` (mới; `onLoggedOut` tăng), `reloadLoginInfo`, `reloginCompleted` | Câu trả lời `loginToken` của lần quay lại tab chỉ được dùng khi tab **vẫn giữ đúng phiên lúc hỏi** (chưa đăng xuất, chưa đăng xuất rồi đăng nhập lại) | Vòng 4: đăng xuất trong lúc `loginToken` đang bay ⇒ `status 0` tới sau ghi lại token (đè token của tab khác), mở socket — tab đã đăng xuất "đăng nhập lại"; một 401 cũ báo phiên mới "đã hết hạn" | Đọc mã (cần trễ mạng ≥ 1,5 s mới gặp) |
| 13 | `GameNetworkHandler.ts` `close()`, `onclose`, `init()` (vòng 5) | Đóng socket sảnh — do ta (`close()`) hay do server (`onclose`) — và mở socket mới đều xoá `GamePlayManager.logoutCb` | Vòng 4: callback của một lần đăng nhập lại chờ câu trả lời `LogOut` **của socket nó gửi đi**; sống sót qua lần nối lại, nó nuốt câu `LogOut` kế tiếp (server đá ra ở P4, `MESSAGE_INGAME t=3`) thành đăng nhập lại | E2E bước 9b "reconnect": sau khi nối lại không còn callback + đột biến `keep-logoutcb-on-close` |
| 14 | `GamePlayManager.ts` `login()` | Đã có một lần đăng nhập lại đang chờ (`logoutCb` còn) ⇒ không gửi `LogOut` thứ hai: `LogIn` của nó đọc chữ ký lúc gửi nên phục vụ luôn lần gọi này | Vòng 4: hai lần quay lại tab trong lúc một `LogIn` chờ DB ⇒ hai `LogOut`; câu trả lời thứ hai tới khi callback đã dùng xong ⇒ sảnh bị **đăng xuất** rồi đăng nhập lại (chớp, đóng popup, đóng minigame) | E2E bước 9b: hai lần quay lại tab trên socket chết ⇒ đúng một `LogOut` + đột biến `double-relogin` |
| 15 | `GameNetworkHandler.ts` `onclose` → `GamePlayManager.lobbySocketLost()` (mới) → `LobbyViewController.loginInterrupted()` / `clearUnfinishedLogin()` (mới); vòng 5: cờ `GamePlayManager.loginInFlight` (đặt ở `login()` khi sảnh chưa đăng nhập, xoá khi `LogIn` được trả lời hay khi `logoutLocally`), bỏ qua `onclose` của socket mồ côi (`this !== ws` — `init()` thay một socket đang nối mà không đóng nó) | Socket sảnh tự đóng **trong lúc một lần đăng nhập của sảnh chưa đăng nhập còn chờ trả lời**: đóng cả hai socket, ẩn màn chờ, xong màn intro, đóng minigame và hũ đã mở sẵn, báo "Có lỗi xảy ra trong quá trình đăng nhập / Vui lòng thử lại"; giữ token (lần tải trang sau thử lại). Sảnh đã đăng nhập thì để vòng ping lo như cũ | Vòng 4: trước lần `[1,true]` đầu không có vòng ping nào chạy, `onclose` chỉ ghi log ⇒ gamehost khởi động lại, hay `LogIn` chờ DB quá sức chịu của server (1013), để lại màn chờ / màn intro **vĩnh viễn**. Lần mở socket bị từ chối cũng vậy (không bao giờ `onopen` ⇒ `CLOSE_BY_MANUAL` cũ còn `true`, nên gọi bất kể cờ đó). Vòng 5: "sảnh chưa đăng nhập" không có nghĩa "đang chờ đăng nhập" — sau `[1,false]` hay sau một lần server cho đăng xuất, socket còn mở; lần đóng sau đó bật hộp lỗi trên trang người chơi chẳng làm gì ⇒ phải có cờ | E2E bước 12 "interrupted sign-in" + đột biến `ignore-lost-socket`; bước 13 "interrupted page load" + đột biến `interrupted-load-left` |
| 16 | `LobbyViewController.ts` `loginCompleted` nhánh `404` và nhánh lỗi chung; `start()` (vòng 5: giữ hàm mở minigame hẹn 0,4 s trong `openMiniGamesAtStart`) | Tài khoản khoá lúc tải trang (`loginToken` trả 404): ngoài hộp thoại, `clearUnfinishedLogin()` — xong màn intro, đóng minigame và hũ, **huỷ lần mở minigame `start()` đã hẹn**; nhánh lỗi chung (401…) dùng chung hàm đó thay cho hai lệnh ẩn hũ / đóng minigame của nó | Vòng 4: nhánh 404 không bao giờ hoàn tất màn intro (chỉ `[1,true]` hoặc nhánh lỗi làm, `BEConfigLoaderView.ts:450-452`) ⇒ trang kẹt ở màn intro sau hộp thoại; vòng 3 trả lại cờ khi 404 lúc quay lại tab nên lần tải sau cũng rơi vào đây. Vòng 5: `start()` hẹn mở minigame 0,4 s sau khi tải trang khi cờ là `"true"` — câu trả lời tới sớm hơn (mạng nhanh) thì minigame bị đóng rồi lại **mở lại** trên sảnh đã đăng xuất; nhánh 401 lúc tải trang dính cùng cuộc đua | E2E bước 15 "locked page load" (404 tiêm vào) + đột biến `locked-load-left` |
| 17 | `LobbyViewController.ts` `reloginCompleted` / `loginCompleted` (nhánh 401) | Chỉ xoá token khi chúng **đúng là cái 401 nói tới**: `refresh_token` đang lưu `===` cái đã gửi (bỏ "đã gửi null thì cứ xoá") | Vòng 4: lúc hỏi chưa có token nào, trong lúc đó tab khác đăng nhập ⇒ 401 xoá mất phiên mới của tab kia và tắt tự đăng nhập; `null === null` vẫn phủ trường hợp không có gì | Đọc mã |
| 18 | `PopupController.ts` `showCommonPopup` | Popup chung còn đang **mờ dần** sau lần ẩn trước (0,3 s, `root` vẫn bật) ⇒ `hideImmediately()` trước rồi mới đặt nội dung và `show()` | Vòng 6 (người soát chạy bản build thật với server giả): `show()` bỏ qua khi `root` còn bật mà độ mờ khác 1 (`CommonPopup.ts:171`) ⇒ thông báo hiện trong khoảng mờ dần bị **nuốt** — người chơi bấm OK ở "Có lỗi…" rồi thử lại ngay khi API sập thì không thấy gì. `showCommonPopupImmediately` dùng `forceShow()`, không dính. Không ai nghe `HAS_POPUP_HIDE`, PopupController không đặt `onHide` ⇒ ẩn ngay không có tác dụng phụ | E2E bước 14: bấm OK rồi hiện lại cùng lúc ⇒ 1 s sau popup vẫn hiện + đột biến `popup-refade-lost` |

Soát đối kháng vòng 2 (2026-10-05) tìm ra lỗi **nghiêm trọng** trong chính bản vá vòng 1 (#6 cũ: `handleMessage` nhận mảng) — bộ
e2e lúc đó không đi qua đường đó; nay có bước 7–8 và phép kiểm lỗi bị engine nuốt. Vòng 4 tìm ra ba lỗi **của chính bộ e2e**:
điều kiện chờ nối lại của bước 9 cũ đã đúng sẵn trước khi giết socket (bản gốc chắc chắn trượt), đột biến `logout-throws`
nổ ngay bước 3, `keep-stale-logoutcb` không tái hiện đúng lỗi — nay đột biến nào phá sớm thì chỉ "kích hoạt" từ bước của nó,
và mọi bước dựng tình huống đều kiểm tiền đề (số socket bị giết, `logoutCb` đang chờ, socket mới thật sự được trả lời).

Còn lại cho pha đổi mật khẩu: `ChangePasswordPopup.ts:182` so mật khẩu cũ người chơi gõ với `GameConfigManager.password`
(giờ luôn `""`) ⇒ khi làm lệnh đổi mật khẩu phải bỏ phép so ở client, để server kiểm. Popup này chỉ mở được trên native
(`ProfilesPopup.ts:344-348`).

## P4.2 — vá client #2: đá phiên (2026-10-06, client nhánh `p4/kicks`: `7387ff65`)

Server từ P4.2 đá phiên tới socket đang mở (`[2,true,R]`) và cho socket của phiên đã kết thúc mở được, `LogIn` trả lý do
(THIET-KE-P4 §4.5). Ba vá cho client hợp với điều đó; kiểm bằng `e2e/login-flow.mjs` (bước mới 10a–10c, 16–19) và đột biến.

| # | Tệp | Thay đổi | Lý do | Kiểm |
|---|---|---|---|---|
| 1 (5.2) | `GamePlayManager.ts` `handleMessage`, nhánh `[1,false]` | Sảnh đang trông như đã đăng nhập (`isLoggedIn()`) ⇒ sau popup lý do, `logoutLocally()`: sảnh đăng xuất, hai socket đóng | C7: đăng nhập lại (quay lại tab, nối lại) một phiên đã kết thúc trong lúc đó chỉ hiện popup — sảnh vẫn trông như đã đăng nhập tới khi tải lại trang | E2E bước 17 "offline device" (V6) + đột biến `refused-login-stays`; bước 10c |
| 2 (5.3) | mới `GameConfigManager.ownsStoredLogin()`; dùng ở `GamePlayManager.ts` (`[1,false]`, `LogOut` lý do 4), `LobbyViewController.onLoggedOut`, `TableViewController.onLoggedOut` | Ghi `IS_LAST_LOGIN_SUCCEED = "false"` chỉ khi refresh token đang lưu là của tab này (giá trị nó giữ trong bộ nhớ) hoặc không có | C2: cờ và token ở `localStorage` chung mọi tab — phiên cũ của một tab kết thúc đè `"false"` lên phiên MỚI tab khác vừa đăng nhập ⇒ tab đó mất tự nối lại, lần tải sau ra màn đăng nhập. So bằng refresh token: tab khác cùng phiên có thể đã xoay token đang lưu — tab đó cũng bị báo và tự ghi | E2E bước 10c "ended re-login" + đột biến `shared-flag-overwritten` |
| 3 | `GamePlayManager.ts` `handleMessage`, nhánh `LogOut` không có `logoutCb` | Sau đường đăng xuất: đóng socket sảnh và minigame (`LogOut` của minigame vừa xếp hàng đi trước) — như `logoutLocally` | C5 + §4.5.6: giữ socket sau khi bị đá thì 60 s sau server đóng nó; quay lại tab khi tab khác đã lưu `"true"` ⇒ nối lại và đăng nhập lại phiên đã chết ⇒ popup từ chối ở MỖI lần quay lại. Nay: trang đã đăng xuất không có socket nào (bất biến của vá #1, `GameNetworkReconnectHandler.onShowGame`) | E2E bước 10a, 16, 19 ("no socket left open") + đột biến `kicked-tab-keeps-sockets` |

Bộ kiểm cũng đổi theo server mới (V18: chỉ các bài ghim §4.5.1/§4.5.6, liệt kê trong commit): socket "chết" nay mất **cả hai
chiều** (sau NAT, khung đá của server cũng mất — P3 cho khung tới lọt qua, và chưa bước nào có khung server tự gửi); bước 7
giết socket **trước** khi phiên kết thúc ở nơi khác (socket còn sống thì bị đá trước khi kịp quay lại tab — đó là bước 10a);
bước 10 cũ (tab A nhận phiên mới) nay ngủ trước khi tab B đăng xuất, và kiểm `wsToken` trên URL thay cho việc socket mở được
(từ §4.5.6 `wsToken` của phiên đã kết thúc vẫn mở được socket ⇒ đột biến `stale-ws-token` nhắm bước mới).

## P4.3 — vá client #3: nối lại nhanh (2026-10-06, client nhánh `p4/reconnect`: `7b774c83`)

Server từ P4.3 khởi động lại `gamehost` bằng xả êm: mọi socket nhận 1012 rải trong 10 s (THIET-KE-P4 §4.7.1). Vá 5.1 cho
client nối lại ngay thay vì chờ vòng ping; kèm vá lỗi socket mồ côi (trước đây ghi ở "Lỗi có sẵn"). Kiểm bằng
`e2e/login-flow.mjs` bước 20–21 và hai đột biến.

| # | Tệp | Thay đổi | Lý do | Kiểm |
|---|---|---|---|---|
| 1 (5.1) | `GameNetworkReconnectHandler.ts`, `MiniGameGameNetworkReconnectHandler.ts` (mới: `setReconnectOnDrop`, `socketDropped`); `GamePlayManager.ts` (`lobbySocketLost(socket)`, hai nhánh `LogIn`); `MiniGameNodeController.ts` (mới `miniSocketLost`, hai nhánh `LogIn`); `GameNetworkHandler.ts`, `MiniGameNetworkHandler.ts` (`onclose`) | Socket sảnh hoặc minigame **đã đăng nhập** rơi mà không do client tự đóng (`close()` gỡ `onclose` trước) ⇒ nối lại **một lần** sau 0,5–2,5 s ngẫu nhiên, qua đúng `reconnect()` vòng ping vẫn dùng, trừ khi trong lúc chờ socket đã bị thay hay đóng (lần nối lại khác, đăng xuất). Cờ đặt bởi mỗi câu trả lời `LogIn` (`[1,true]` bật, `[1,false]` tắt), tiêu ở lần rơi đầu: lần thử rơi trước `[1,true]` để vòng ping lo ⇒ server sập không thành bão nối lại. Vòng ping giữ nguyên làm dự phòng | C8: trước đây chỉ vòng ping nối lại — tới 10 s, mất khung trong lúc đó (từ P5: bấm cược không ăn). Khoảng nghỉ ngẫu nhiên cộng cửa sổ xả 10 s rải các lần nối lại vào màu mới | E2E bước 20 "quick reconnect" (đóng cả hai socket như gamehost khởi động lại ⇒ mỗi đường một socket mới đăng nhập sau 500–3.500 ms, sảnh như cũ, không hiện gì) + đột biến `no-quick-reconnect`; tải V9 (bộ sinh tải nối lại đúng như vậy) |
| 2 | `GameNetworkHandler.ts` / `MiniGameNetworkHandler.ts` `init()` (mới `MiniGameNetworkHandler.wsURL`) | Socket còn **CONNECTING** không bị thay: cùng URL ⇒ dùng lại (`onopen` của nó đăng nhập); khác URL (`wsToken` của phiên mới hơn) ⇒ đóng hẳn rồi mới mở cái mới. `onclose` của minigame bỏ qua socket nó không còn giữ | Lỗi có sẵn thấy ở staging P4.2: hai lần `init` sát nhau (sảnh đăng nhập lại + một lần nối lại) ⇒ socket đầu mồ côi, không gửi gì, server đóng ở 60 s; `onopen` của nó gửi thêm một `LogIn` trên socket mới | E2E bước 21 "double init" (gọi lối đăng nhập của mỗi đường hai lần liền ngay sau khi socket đóng ⇒ đúng một socket mới, đã đăng nhập; lần nối lại hẹn giờ của socket rơi thấy socket đã bị thay, không mở thêm) + đột biến `double-init-orphan` |

## P4.6 — vá client #4: vá 5.1/5.2 ở mọi màn, tab ẩn, vòng ping, listener (2026-10-08, client `71928ddc` + `0ebd2dcb` + `6cfdc7ae` + `9d4f89c7`)

Soát đối kháng vòng 1 (mảng client) tìm ra: vá 5.1/5.2 chỉ chạy khi màn sảnh đang nạp; nối lại nhanh ở tab ẩn; vòng ping
đóng lần nối lại nhanh giữa chừng; rời sảnh một lần là xoá mọi listener ẩn/hiện của trang. Kiểm bằng `e2e/login-flow.mjs`
bước 9d, 17b, 20c, 20e–20g và 7 đột biến mới.

| # | Tệp | Thay đổi | Lý do | Kiểm |
|---|---|---|---|---|
| 1 (D1) | `GamePlayManager.ts` (mới `holdsLogin`; `lobbySocketLost`, hai nhánh `LogIn`, nhánh `LogOut` không có `logoutCb`) | "Trang đang giữ một phiên" = từ `[1,true]` của socket sảnh tới một lần đăng xuất hay `LogIn` bị từ chối — thay `isLoggedIn()` của view sảnh (chỉ có khi màn sảnh đang nạp) ở 5.1 và 5.2. Không có `PopupController` (ngoài màn sảnh) ⇒ lý do hiện qua `NotiView` bền, như cú đá lý do 1–2 | Ở danh sách bàn: socket sảnh rơi không được nối lại ngay; đăng nhập lại bị từ chối thì trang vẫn trông như đã đăng nhập, không ai báo, bấm "chơi nhanh" là màn che kẹt mãi (server không trả lời 307 cho zone chưa đăng nhập) | E2E bước 17b "table list offline" + đột biến `off-lobby-no-quick-reconnect`, `refused-login-stays-off-lobby` |
| 2 (D2) | `GameNetworkReconnectHandler.ts`, `MiniGameGameNetworkReconnectHandler.ts` `socketDropped` | Không nối lại nhanh khi engine đang dừng (`game.isPaused()` — tab ẩn), cả lúc rơi lẫn lúc hẹn giờ tới: để lần quay lại tab và vòng ping lo, như trước vá #3 | Từ 9 tab cùng một phiên (quá 16 socket một phiên của server — từ P4.6 vòng 2 tính theo CHỖ: socket cũ nhất bị đóng, đăng nhập hay không): mỗi lần đăng nhập trục xuất socket cũ nhất, tab ẩn của nó nối lại ngay, trục xuất cái kế — vòng lặp mãi, ~0,6 lần mở + `LogIn` mỗi giây | E2E bước 20g "hidden tab" + đột biến `hidden-tab-reconnects` |
| 3 (D4) | như mục 2 | Lần nối lại nhanh khởi động lại vòng ping (`checkConnection(pingID + 1)`) | Vòng ping vẫn đếm từ pong cuối ⇒ đóng lần thử đang chờ `LogIn` và mở lần khác (gamehost chậm: hai lần thử thay vì một) | E2E bước 20f "slow quick reconnect" (socket mở "chết", `LogIn` không bao giờ được trả lời ⇒ 9,5 s chỉ một lần mở) + đột biến `ping-loop-counts-from-pong` |
| 4 (D6) | `LobbyViewController.ts` (`onGameShow`/`onGameHide`, `onDestroy`) | Chỉ gỡ đúng hai listener ẩn/hiện của chính nó | `game.off(sự kiện)` không kèm callback xoá **mọi** listener (CallbacksInvoker.removeAll) ⇒ sau lần đầu vào danh sách bàn hay một game, `onShowGame` của bộ nối lại socket sảnh (`GameNetworkReconnectHandler`, sống suốt trang) không bao giờ chạy nữa. Bộ của minigame được dựng lại cùng mỗi cảnh nên vẫn nghe (P4.6 vòng 4 sửa câu này: trước ghi "của hai bộ") | E2E bước 9d + đột biến `lobby-removes-every-show-listener` (đỏ ở nửa sảnh; nửa minigame canh một thay đổi làm nó sống suốt trang) |
| 5 | `CCMiniGameRoot.ts`, `AlonePokerFullScreenGameView.ts`, `XocDiaFullScreenGameView.ts`, `NganHangNapTayTopupView.ts`, `NapNganHangHistoryPopup.ts` | Năm listener ẩn/hiện ẩn danh gắn `target` là chính component: engine tự bỏ khi component bị huỷ (`CallbackInfo.check`); khi còn sống, hành vi y nguyên | Trước đây chúng sống nhờ lỗi ở mục 4 dọn hộ; không gắn thì mỗi lần mở lại cộng thêm, còn chạy sau khi component đã huỷ (Poker/Xóc Đĩa gọi `handleBackGameFromInterupt` của view đã huỷ — ném lỗi trong `_onShow` thì `resume()` không chạy ⇒ trang đứng hình) | Soát mã (cả 92 tệp có `EVENT_SHOW/HIDE`: mọi listener khác đã có `target` hoặc tự gỡ) |
| 6 (D6, gốc) | `EventManager.ts` `on` | Bọc `onDestroy` của component bằng hàm gốc **gắn vào component** (`r.bind(l)`), không phải gắn vào chính hàm (`r.bind(l.onDestroy)`) | Lỗi có sẵn (Sunwin): mọi component đăng ký với `EventManager` chạy `onDestroy` của mình với `this` = hàm ⇒ `this.onGameShow` là `undefined` ⇒ `off(EVENT_SHOW, undefined)` = xoá **mọi** listener — mục 4 thành vô hiệu (staging bắt được ở bước 9d: ghi `off` kèm stack ⇒ `onDestroy` của sảnh, gọi từ vỏ bọc của `EventManager`); gọi phương thức trên `this` thì ném lỗi ⇒ dọn dẹp của `MiniGameGameNetworkReconnectHandler`, `DualViewController` chưa từng chạy; Sâm/Tiến Lên cũng xoá mọi listener khi thoát. Nay mỗi `onDestroy` chạy đúng như đã viết (engine tự bỏ tween của node đã huỷ ⇒ dừng vòng ping của bộ nối lại đã huỷ không đổi gì) | E2E bước 9d + đột biến `lobby-removes-every-show-listener` (gỡ hết lúc rời cảnh sảnh: `EVENT_BEFORE_SCENE_LAUNCH` trong `runSceneImmediate`, đúng lúc lỗi thật gỡ — bản trước móc `EVENT_BEFORE_SCENE_LOADING`, chỉ `director.loadScene` phát, client không dùng ⇒ đột biến không bao giờ chạy, soát vòng 2) |
| 7 (vòng 2) | `AlonePokerFullScreenGameView.ts` `onDestroy` (lớp cha của Poker, Binh, Blackjack, Liêng, Phỏm, Xì Tố), `XocDiaFullScreenGameView.ts` `onDestroy` | Bỏ `game.off(EVENT_SHOW)` / `game.off(EVENT_HIDE)` không kèm callback: listener của chính view (mục 5) đã gắn `target`, engine tự bỏ khi view huỷ | Cùng dạng mục 4: rời một phòng là xoá **mọi** listener ẩn/hiện của trang — `onShowGame` của `GameNetworkReconnectHandler` (đăng ký một lần trên node bền) mất hẳn. Chú thích mục 5 nói chúng "sống quá game" — sai: chính hai lệnh xoá này đã gỡ chúng | Soát mã (vòng 2, chỉ dò dạng `.EVENT_SHOW)` — sót mục 8). Chưa có bước e2e: P4 không vào được phòng (307 trả D3-f) — bước "rời phòng ⇒ cả hai bộ nối lại nghe quay lại tab" đi cùng phòng ở P6 |
| 8 (vòng 3) | `SbLogin.ts` (sportbook) `onDestroy`, `onLoad` | Bỏ `game.off(h.game_EVENT_SHOW)` / `game.off(h.game_EVENT_HIDE)` không callback; hai listener của nó gắn `target` là chính component | Cùng dạng mục 4 và 7, qua bí danh `h.game_EVENT_SHOW` mà lần dò vòng 2 bỏ sót: Sportbook (gameID 300) BẬT ở P4 — mỗi lần rời Sportbook, `onShowGame` của `GameNetworkReconnectHandler` (trên node bền, đăng ký một lần) mất hẳn, cùng VideoPlayer và móc xoay màn | Dò có bí danh (mọi receiver, mọi biểu thức gọi tên show/hide, `off`/`removeAll`/`targetOff` một đối số): không còn chỗ nào, bắt được cả hai chỗ ở bản trước. Mọi lượt e2e FAIL ở bước cuối "no code removed every show/hide listener of the page" khi bất cứ cảnh nào nó đi qua xoá sạch — bọc `cc.game.removeAll` (nơi `off` không callback và `targetOff` đi qua; P4.6 vòng 4) và `cc.game.clear` (vòng 5), đột biến `sweep-via-targetoff`, `sweep-via-removeall`. **Sửa ở vòng 5:** bộ canh báo qua `console.warn`, mà chính sách console của client (`app_core/plugins/chinh-sach-console.js`) làm rỗng nó trước mọi script game ⇒ trước vòng 5 phép kiểm này chưa từng đỏ được ở lượt nào; nay báo qua binding (`__e2eWatch` từ vòng 6: cùng kênh báo cả lỗi component engine bắt), có phép kiểm "bộ canh đã báo về" và đột biến `sweep-watch-unwired`. Chưa có bước e2e mở Sportbook |
| 9 (vòng 3) | `VoltaLogin.ts` `onLoad` | Hai listener ẩn/hiện gắn `target` là chính component | Không target, không ai gỡ: trước `0ebd2dcb` được `onDestroy` (sai `this`) của sảnh xoá hộ cùng mọi listener khác; sau đó cộng dồn một cặp mỗi lần vào Volta và chạy ở mọi lần quay lại tab của trang — hôm nay vô hại (các đơn thể đã xoá khi huỷ) nhưng giữ component đã huỷ sống, và đơn thể nào còn sống thì thành lấy token + `VoltaLogin.connect` từ sảnh, hoặc ném lỗi trong `_onShow` (trang đứng hình) | Soát mã + đầu dò trình duyệt của người soát (rời Volta, listener vẫn trong `game_on_show`) |

## Sicbo — vá client #5: cấu hình từ xa của các game cc30 (2026-10-12, client `main` = `bb152f20`, phát hành `4cbeb4ca318ab852`)

Chủ dự án chọn (2026-10-12): vá trong worktree riêng `C:\SourceCode-sicbo-client` (nhánh `sicbo/client` từ `main` =
`9d4f89c7`) — phiên dẫn dắt gộp, build và phát hành cùng lúc triển khai server Sicbo. Thiết kế: `docs/THIET-KE-SICBO.md` §5.

| # | Commit | Tệp | Thay đổi | Lý do | Kiểm |
|---|---|---|---|---|---|
| 1 | `bb152f20` | `build-templates/web-mobile/endpoints.json:129` (+ bản trong lớp client `_TAI_LIEU/lop-client/…`, giữ giống hệt) | `"mock.REMOTE_CONFIG_URL_FULL": ""` → `"/cc30/config.json"` | Khung cc30 (`cc-common`) thay TRỌN cấu hình của nó bằng tệp này (`mock/appConfig.ts:20` qua `__EP` → `loadConfigAsync.ts:37-43, 74-80`, `loadModuleConfigAsync.ts`), rồi đăng nhập `API_URL + auth/token/login` bằng access token sảnh (`user_token`, sảnh đã ghi ở `GameHTTPNetwork.ts:382`, `LoginPopup.ts:473`) và mở socket.io `SOCKET_URL/?token=…`. Rỗng ⇒ `khong-cau-hinh.invalid` ⇒ Sicbo không vào được. Server phục vụ `{API_URL: https://<host>/cc30/, SOCKET_URL: wss://<host>, USER_TOKEN, IS_PRODUCTION}` (SicboRest). Đường tương đối: `__EP.url` trả nguyên chuỗi (`app_core/plugins/diem-cuoi.js`), XHR cùng gốc, CSP `connect-src 'self' wss://<host>` cho qua | Chung cho cả 20 bundle cc30 (`Define.ts:327-333, 558-677`); các game cc30 khác vẫn không được phục vụ như trước. Kiểm: `e2e/sicbo-flow` (chưa viết) sau khi phát hành; trước đó test đầu–cuối socket `SicboGatewayTests` nói cc30 như client |

## Sicbo — vá client #6: khung của 58 atlas `.plist` (2026-10-12, client `main` = `290ce177`)

Chủ dự án chọn "cả 58 atlas, 17 bundle" sau khi thấy Sicbo không ảnh phỉnh, tiền chữ đen.

| # | Commit | Tệp | Thay đổi | Lý do | Kiểm |
|---|---|---|---|---|---|
| 1 | `290ce177` | 58 tệp `.plist` của atlas (cc-common, 15 × cc30-*, qilin_game, volta_balance); mới `tools/fix-atlas-frame-keys.py` | Thêm ".png" vào 1.599 khoá khung (`<key>100</key>` → `<key>100.png</key>`), không đổi gì khác | Khoá trần ⇒ Creator 3.6.3 cắt đuôi ra "" ⇒ mỗi atlas MỘT khung khoá "" ⇒ `getSpriteFrame(tên)` null (lỗi có sẵn 1). Có ".png" ⇒ đủ khung, mỗi khung GIỮ id con | Dự án một-atlas (phỉnh Sicbo): trần ⇒ `[""]`, ".png" ⇒ 36 khoá, tên → id trùng cả 36; công cụ kiểm phân tích lại từng tệp; chạy lại không còn khoá trần. Build: khoá atlas trong `library/` = khung `.plist`, các `.meta` không đổi sau nhập |
| — | `2a842609`, `4fea8c20` (đã đảo ngược trong `290ce177`) | 58 `.plist.meta` | Điền `displayName` = `name` | SAI: importer ghi lại `displayName: ""` mỗi lần nhập — không phải nguyên nhân | Build sau chúng: atlas phỉnh vẫn `[""]`, 57 `.meta` bị ghi lại |

## Sicbo — vá client #7: chat ở mọi số dư (2026-10-13, client `main` = `0c5ac42a`, phát hành `a6fa11a28a77106e`)

Chủ dự án (2026-10-13): "bỏ đi số dư 20K mới đc chat, 0K cx cho chat". Ngưỡng chỉ ở client — server không kiểm số dư khi chat
(`SicboSession.ChatAsync`: đã vào bàn, 2 s/dòng, ≤ 100 ký tự).

| # | Commit | Tệp | Thay đổi | Lý do | Kiểm |
|---|---|---|---|---|---|
| 1 | `0c5ac42a` | `assets/cc30-sicbo-taiphu-3979/_restored_scripts/r000/Config3979.ts` (`defineConfig`, sau `CHAT_SUGGEST`) | Thêm `CHAT_CONFIG: { LIMIT_CHAT_MONEY: -1 }` — chỉ Sicbo; các bundle cc30 khác giữ 20K của `cc-common` | `cc-common/…/r025/BTConfig.ts:260` đặt `LIMIT_CHAT_MONEY: 2e4`; `ChatPopup3979.ts:420` (`_sendChat`) và `:571` (`_checkCanChatWithCurrentMoney`) chặn khi số dư < ngưỡng. **-1, không phải 0:** `injectConfig` (BTConfig.ts:284-291) chép khoá của nền đè lên giá trị của game khi giá trị đó falsy (`_[E] = _[E] \|\| T[E]`) ⇒ 0 sẽ thành 20K | Đọc mã: số dư ≥ 0 không bao giờ `< -1`; `undefined < -1` vẫn `false` như với 20K. Bản build: bundle Sicbo chứa `LIMIT_CHAT_MONEY:-1`. Build từ worktree sạch (`dirty:false`), HAI lần (worktree nhập asset lần đầu: lần 1 thiếu 1 asset `cc30-fish4-1993`); khác bản live `6515b387…` 7 object (0,4 MB). Staging PASS `49f878b` + `a6fa11a28a77106e` (8 bộ, kể cả `sicbo-flow` mới) ⇒ phát hành 2026-10-13 |

## Xóc Đĩa thường — vá client #8: soi cầu, số dư trong bàn, tên gid 9 (2026-10-17, client nhánh `xocdia/client-classic` = `b17067d2`; CHƯA phát hành)

Chủ dự án (2026-10-16): soi cầu "Sửa" — lỗi của Go88 (JS gốc `push(!0)/push(!1)`). Không mã hoá `tr` nào của server làm cả ba chỗ
đúng (docs/HOP-DONG-XOC-DIA.md §11.7). Phải phát hành TRƯỚC khi mở gid 9.

| # | Commit | Tệp | Thay đổi | Lý do | Kiểm |
|---|---|---|---|---|---|
| 1 | `b17067d2` | `assets/xocdia/_restored_scripts/r000/XocDiaFullScreenGameView.ts:1473` | Kết quả trực tiếp lưu `rt` (số), không `true/false` | Danh sách trộn số (`tr` lúc vào bàn) với boolean; đếm bằng `% 2` (`:1496-1498`) ⇒ boolean đếm ngược: Chẵn thành Lẻ | Đọc mã: mọi phần tử là `rt` 0..4, đếm `% 2` đúng |
| 2 | `b17067d2` | `assets/xocdia/_restored_scripts/r000/XocDiaSoiCauPopup.ts:49` | Tô ô theo `rt % 2 == 0` (Chẵn), không theo đúng/sai | `rt = 0` (4 Đỏ, Chẵn) là falsy ⇒ tô Lẻ; `rt` lẻ là truthy ⇒ tô Chẵn | Đọc mã |
| 3 | `b17067d2` | `XocDiaFullScreenGameView.ts:1443` (`showLastResult`) | `if (null != e)` thay cho `if (e)` | Bỏ qua `rt = 0`: kết quả cuối 4 Đỏ không hiện | Đọc mã |
| 4 | `b17067d2` | `XocDiaFullScreenGameView.ts:650` (`REFRESH_MONEY`) | `As.guarranteed_gold \|\| 0` | Server không gửi trường đó ⇒ `GameConfigManager.gold` = NaN trong bàn. Chỉ cổng chat (`:696`) đọc nó (NaN < 20.000 sai ⇒ vẫn cho chat); nhãn tiền là `my_info` (202/900/907); sảnh và danh sách bàn tự đặt lại từ `As.gold` — chặn cho chắc | Đọc mã |
| 5 | `b17067d2` | `_TAI_LIEU/mock/tro_choi_san_co.json:58` + backend `deploy/client/available-games.json`, `tools/test_client_release.py` (`AVAILABLE_GAMES_SHA256`) | gid 9 `gameDisplayName` "Bầu Cua" → "Xóc Đĩa" | Bản mẫu ghi nhầm (§11.1). Bản backend là bản sao TỪNG BYTE của bản mẫu, mã băm ghim trong test ⇒ đổi cả ba cùng lúc (CI `a9b9bda4` đỏ khi chỉ đổi bản backend) | `test_client_release`: bản sao khớp bản mẫu, mã băm `d39694c3…` |

Phát hành: build từ worktree SẠCH (`C:\SourceCode-xocdia-client`, `dirty:false`), hai lần (worktree chưa từng nhập asset), trả các
`.meta` editor ghi lại; theo lời "phát hành" của chủ dự án với phiên chạy lệnh.

## Xóc Đĩa thường — vá client #9: một dòng mỗi mức ở danh sách bàn (2026-10-17, client `ab861bb8`)

Chủ dự án (2026-10-17, ảnh chụp sảnh): mỗi mức hiện HAI dòng — bàn thật (vd. 35/50, có khách ảo) và một dòng 0/50 — bấm dòng
nào cũng vào cùng bàn. Chọn "vá client, giữ 50 chỗ" (thay vì server gửi `Mu` 500 ⇒ "x/500", hoặc giữ nguyên).

| # | Commit | Tệp | Thay đổi | Lý do | Kiểm |
|---|---|---|---|---|---|
| 1 | `ab861bb8` | `assets/base-tableview/_restored_scripts/r000/TableListView.ts:364` (`loadTable`, nhánh `M.XOCDIA`, :353-386) | `if (500 != r)` → `if (false && 500 != r)` + chú thích: nhánh gid 9 không thêm dòng "tạo bàn" | Client Go88 thêm một dòng tạo bàn cho MỖI mức server liệt kê trừ khi `Mu` = 500 (phòng hệ thống); bàn bản thường cố định, "Tạo bàn" = bàn có sẵn của mức, 50 chỗ ⇒ dòng thứ hai vô nghĩa. 🔴 Trong callback `n` = cược của dòng (che `n = this`) ⇒ không dùng `n.gameID` | Đọc mã: nhánh chỉ chạy khi `this.gameID == M.XOCDIA`; nút "Tạo Bàn" và chơi nhanh không đổi |

Phát hành: build từ worktree sạch `C:\SourceCode-xocdia-client` (đã nhập asset ⇒ một lần), trả `.meta`, `dirty:false`; lead chạy
`tools/vps.sh client <dir> --without-staging --by owner --note …` (quy trình 2026-10-17: không staging).

## Két sảnh — vá client #10: biểu tượng "thành công" của két, OK chạy một lần khi popup đang đóng (2026-10-18, client `main` = `215342cc`; CHƯA build/phát hành)

Chủ dự án (2026-10-18, thử két trên prod): "Gửi két thành công." hiện loa + dấu X đỏ như báo lỗi. Chủ dự án duyệt vá mã ngay,
gộp vào `main` của Client, **không build lúc này** — lần build client lớn kế tiếp tự mang theo.

| # | Commit | Tệp | Thay đổi | Lý do | Kiểm |
|---|---|---|---|---|---|
| 1 | `215342cc` | `assets/base-popup/_restored_scripts/r001/SafePopup.ts:73, :110` (nhánh `0 == n` của gửi và rút) | `showMessage(i)` → `showMessage(i, null, 0, 1)` | Không ghi kiểu ⇒ `NotiView` dùng kiểu mặc định 2 = `noti_error.png` (`NotiView.ts:53, 60`; ba kiểu của `persistent.prefab`: 0 `noti_normal`, 1 `noti_succeed`, 2 `noti_error`) cho một lần chuyển ĐÃ thành công; JS gốc cũng vậy (`_reference_original_js/base-popup.js`). Nhánh lỗi giữ `noti_error`. Các thông báo thành công khác của mảng tài khoản đã ghi kiểu đúng (SĐT 1; email, xoá lịch sử 0) | Sau build: gửi/rút két ⇒ `noti_succeed`; rút quá két ⇒ vẫn `noti_error` |
| 2 | `215342cc` | `assets/base/_restored_scripts/r001/CommonPopup.ts:110-116` (`init`, nút OK) | OK bị bỏ qua khi `black_screen` đã tắt (popup đang đóng) | `hide()` tắt màn đen ngay nhưng `root` còn nhận bấm suốt 0,3 s mờ dần (`CommonPopup.ts:233-262`), màn chờ của yêu cầu biến mất ngay khi có trả lời (`GameHTTPNetwork.ts:118`) ⇒ bấm đúp nhanh chạy `onOK` hai lần ⇒ két chuyển hai lần (soát két, lead chấp nhận tạm). Popup còn mở (nhập sai, hỏi lại) giữ màn đen ⇒ OK vẫn chạy; không lớp con nào tự tắt màn đen mà dùng `btn_ok`/`onOK` (đã grep) | Sau build: bấm đúp OK của két ⇒ đúng một dòng `reference_kind = 8`; popup báo lỗi vẫn bấm OK được |

## Lịch sử chơi — vá client #11: đổi thời gian lưu lịch sử thì danh sách đang mở đọc lại ngay (2026-10-18, client nhánh `lobby/client-11` = `fdd7d108` trên `main` `215342cc`; CHƯA build/phát hành)

Chủ dự án (2026-10-18, thử lịch sử chơi trên prod, qua lead): đổi "Thời gian lưu lịch sử" xong danh sách không đổi — phải đóng
popup mở lại. Chỉ gộp mã; lần phát hành client kế tiếp mang theo cùng vá #10.

| # | Commit | Tệp | Thay đổi | Lý do | Kiểm |
|---|---|---|---|---|---|
| 1 | `fdd7d108` | `assets/base-popup/_restored_scripts/r001/PrivacySettings.ts` (`setTime`) | Trả lời `status` 0 ⇒ `eventManager.emit(ON_UPDATE_PRIVACY_SETTING, phút)` | Sáu popup nhúng `privacy.prefab` (lịch sử chơi; lịch sử nạp ngân hàng, thẻ; rút ngân hàng, thẻ, USDT — đã grep uuid prefab) đều NGHE sự kiện này nhưng không ai PHÁT, kể cả JS gốc (`_reference_original_js/base-popup.js` `setTime`) ⇒ popup giữ dòng của cửa sổ cũ. Không ai nghe ⇒ không có gì xảy ra | Sau build: mở Lịch sử chơi, đổi 15 → 0 ⇒ danh sách trống + ảnh "chưa phát sinh cược" ngay; đổi lại 15 ⇒ dòng về, trang 1 |
| 2 | `fdd7d108` | `GameHistoryPopup.ts` + `lobby/_restored_scripts/r004/Rut{NganHang,The,USDT}HistoryPopup.ts`, `r006/Nap{NganHang,The}HistoryPopup.ts` (người nghe) | Thay hẹn giờ cũ (`unschedule`) rồi `updatePrivacyTime()` NGAY | Đọc lại từ trang 1 (`fetchHistory()` mặc định về trang 1) ⇒ cửa sổ không còn dòng nào thì hiện ảnh "chưa phát sinh cược", không giữ dòng cũ; đổi nhiều lần không chồng nhiều hẹn giờ | Đổi giờ ở trang 2 ⇒ về trang 1 |
| 3 | `fdd7d108` | cùng sáu tệp (`updatePrivacyTime`) | `this.IsOpening` → `this.IsOpening()` | `IsOpening` là HÀM của `CommonPopup` — viết thiếu `()` thì luôn đúng (lỗi có sẵn trong JS gốc). Vô hại khi sự kiện không bao giờ phát; phát rồi thì popup ĐÃ ĐÓNG cũng đọc lại (nạp/rút sẽ toast "Đã xảy ra lỗi!" vì server chưa có các lịch sử đó) và tự hiện lên khi hẹn giờ chạy | Đổi giờ trong Lịch sử chơi khi popup nạp/rút đã từng mở rồi đóng ⇒ không toast, không popup nào tự hiện |

Huy hiệu thời gian lưu ở popup Hồ sơ (`ProfilesPopup.getTimePrivacy`) KHÔNG cần sửa (đã soát; báo trước đó của server-fd là sai):
mọi nút của Hồ sơ dẫn tới popup có ô giờ lưu đều đóng Hồ sơ — Két và Nạp `hide()`, Lịch sử chơi `close()`
(`base-popup/_restored_scripts/r001/ProfilesPopup.ts:350-361`) — và mỗi lần mở Hồ sơ đều đọc lại giờ lưu (`fetchInfo` →
`getTimePrivacy`: `lobby/_restored_scripts/r003/PopupController.ts:610-626`, `base-tableview/_restored_scripts/r000/TableViewController.ts:127-136`).

## Rồng Hổ — vá client #12: socket của Rồng Hổ mở đường Dual (2026-10-28, client `main` = `4917ada3`)

| # | Commit | Tệp | Thay đổi | Lý do | Kiểm |
|---|---|---|---|---|---|
| 1 | `4917ada3` | `assets/rongho/_restored_scripts/r000/RongHoNetworkHandler.ts:49-51` | Khoá `rongho.wsURL` rỗng ⇒ dùng `GameConfigManager.DualWSURL` (get-bid `shakedisk_ws_url`) cắt phần `?token=` mà `setToken` đã gắn (NetworkStandaloneBrigde.ts:78), rồi nối `?token=` như cũ | Rồng Hổ nói đúng giao thức cổng Dual (zone ShakeDisk, plugin DragonTigerPlugin) và server phục vụ nó ở `/ws/dual` (docs/HOP-DONG-RONG-HO.md §2, §10); khoá Tier-2 `rongho.wsURL` không có khoá backend ⇒ trước đây trỏ `wss://khong-cau-hinh.invalid/…`. Không ghi tên miền vào bản build | Client thật mở Rồng Hổ: socket tới `wss://<origin>/ws/dual?token=…`, LogIn `[1,true]`, 1950 → 202 |

Kèm (repo backend, không phải bản build): `deploy/client/available-games.json:10` `gameID` 15 → **507** — icon mở gid 507, tra bảo trì / live
theo 507 (FullScreenGameItemView.ts:119-121).

## Xì Tố — vá client #13: thanh trượt tố dừng ở 1–20 mức cược rồi trần (2026-10-29, client nhánh `xito/raise-slider` = `f0c8b570` trên `main` `c00cd275`; vào `main` client `d688694e`, phát hành cùng #16 ở `bdc1054fb5919ead`)

Số #13 tính sau #12 của Rồng Hổ trên `main`; lead đánh lại số nếu làn khác gộp trước. Chủ dự án duyệt luật X9
(`THIET-KE-XI-TO.md` §8, 2026-10-28): tố thêm **1–20 × mức cược bàn**, hoặc **đúng bằng trần** (tố tất), như ảnh luật của client.
Popup tố dùng chung (Liêng, Poker, Xì Tố) không có giới hạn 20 × ⇒ ở bàn Xì Tố, các nấc 21b, 22b… gửi lên sẽ bị server từ chối
("Mức tố không hợp lệ."). Đây là thay đổi người chơi **thấy**: chủ dự án đã duyệt nó trong bước 3b của kế hoạch.

| # | Commit | Tệp | Thay đổi | Lý do | Kiểm |
|---|---|---|---|---|---|
| 1 | `f0c8b570` | `assets/poker/_restored_scripts/r000/AlonePokerRaisePopup.ts` (trường mới `_mostSteps`; `getBetMoneyOnSliderWith`; `setBetsListView`) | `setBetsListView` ghi `_mostSteps = 7 == e.gameID ? 20 : 0`. Với `_mostSteps > 0`: bước không nới quá `b` (bỏ vòng "≤ 100 nấc"), các nấc dừng ở `b … 20b` khi còn dưới trần, nấc cuối là trần (`_betLimit`) | Ảnh luật "Số tiền tố thêm giới hạn từ 1-20 lần tiền cược của bàn" + "Tố tất cả" là quyền riêng; server nhận đúng các mức đó (`Round.RaiseRange`, `HOP-DONG-XI-TO.md` §4.4). `gameID` của màn Xì Tố = 7 (`AloneXitoFullScreenGameView.ts:46`); `e` của `setBetsListView` là màn game (`AlonePokerFullScreenGameView.ts:1996`). Trường thường, không `@property` ⇒ prefab không đổi | `node tools/xito-diff/raise-slider.mjs <tệp vá> <tệp gốc>` (repo backend): chạy hai hàm cắt ra từ nguồn trên bàn giả — gid 7 cho `0, 1b … 20b, trần` với trần 0,6b · 7b · 20b · 20,5b · 25b · 300b; gid 5 và 6 trùng từng nấc với tệp gốc. Đưa tệp gốc vào chỗ tệp vá ⇒ hai bàn gid 7 ĐỎ (gốc cho 21b…25b; trần 300b thì nhảy 3b một nấc). Sau build: cockpit đọc các nấc ở bàn Xì Tố và bàn Liêng (`THIET-KE-XI-TO.md` §7 bước 3b) |

Phát hành (2026-10-29, cùng lần deploy Xì Tố `d0e6c2e`): gộp vào nhánh `release/xito` (`f2aeeb80`, worktree đầy đủ
`C:\client-xito-release`), build bằng `tools/build-web.ps1`. Bản đầu `23320cb012dab842` cắt từ `main` cũ nên đè mất #16 ⇒ gộp `main`
client vào (`d688694e`, đã push thành `main`), làn Lô Đề build `817d27d5` và phát hành `bdc1054fb5919ead` (mục #16). Kiểm hiện vật:
bundle `poker` (`c4532`) trên site có `_mostSteps` và `7==e.gameID`; bản sau đó `ba0efdbd37bc97dd` (`10305ab5`) vẫn chứa
`817d27d5`. Còn kiểm sống: cockpit đọc các nấc của thanh trượt ở bàn Xì Tố có hai ghế.

## Lô Đề Nhanh — vá client #14: cấu hình từ xa trên origin này, token bị từ chối thì gia hạn một lần (2026-10-29, client `main` = `f86f43e9`, phát hành `076c8f98a29f0cbe`)

Số #13 đã thuộc làn Xì Tố (nhánh `xito/raise-slider`). Thiết kế: `docs/THIET-KE-LO-DE.md` §12 (V0, V2, V3 của 303; vá của 302 đi cùng bước 5).

| # | Commit | Tệp | Thay đổi | Lý do | Kiểm |
|---|---|---|---|---|---|
| 1 | `f86f43e9` | `build-templates/web-mobile/endpoints.json:124` (+ bản trong `_TAI_LIEU/lop-client/…`, giữ giống hệt) | `"lodesieutoc.RemoteConfigURL": ""` → `"/lodesieutoc/config"` (V0) | Bundle 303 tải cấu hình từ xa (base64 của `{sport_domain, ws_sport_domain, api_domain}`, `LDSTCallApi.ts:37-45`) rồi mới lấy REST từ get-bid `lodeConfigs` và WS chat từ cấu hình; rỗng ⇒ `khong-cau-hinh.invalid` ⇒ không vào được. Tương đối như `mock.REMOTE_CONFIG_URL_FULL` của cc30 (`__EP.url` trả nguyên chuỗi, `diem-cuoi.js:50-55`) — không ghi tên miền vào bản build | Client thật vào 303: `GET /lodesieutoc/config` 200 cùng origin |
| 2 | `f86f43e9` | `assets/lodesieutoc/_restored_scripts/r001/LDSTGameHTTPManager.ts:14-42, 79-99, 218-239` | GET/POST có token bị **401** ⇒ `renewAccessToken`: một lần `RefreshTokenURL + refresh_token` (đọc lại `localStorage.refresh_token` — sảnh giữ nó mới nhất), ghi token mới vào `LDSTGameInfos.access_token` + `localStorage.user_token` (như `LDSTController.ts:91`), gửi lại lời gọi với token mới, cờ `renewed` chặn vòng lặp; các lời gọi cùng bị 401 chờ chung một lần gia hạn; gia hạn hỏng ⇒ lỗi cũ (V3) | Lỗi L8 (hợp đồng §4): bundle chỉ gia hạn mỗi 900 s tính từ lúc vào game (`LDSTController.ts:458`) mà token sống 15 phút — token sảnh mang vào, hay token lúc tab ẩn, hết hạn giữa hai lần gia hạn ⇒ mọi lời gọi có token (`/user`, `/order`, `/history`, `/results`, `/analytics`) lỗi "Token Không được xác thực". Lời gọi bị 401 chưa làm gì ở server (xác thực trước mọi việc) ⇒ gửi lại không bán hai lần; lệnh `refreshToken` không xoay refresh token (`RefreshAccessTokenAsync`) | Client thật: vào 303 bằng token đã hết hạn ⇒ một lần gia hạn, lời gọi đi tiếp |
| 3 | `f86f43e9` | `assets/lodesieutoc/_restored_scripts/r002/LDSTWebSocketHandler.ts:91-93` | `s.data.assToken` → `s.data.accessToken` (V2) | Ô `assToken` không tồn tại: sau `error 500` socket đăng nhập lại bằng `undefined`, bị từ chối, gia hạn, lặp mãi (lỗi L2) | Ép server từ chối token đăng nhập ⇒ socket đăng nhập lại bằng token thật |

Build: worktree `C:\client-lode` (nhánh `lode/client`), `tools/build-web.ps1` — 1.868 s, cây sạch, 2 lỗi atlas cc30 đã biết. Chép
`library/` từ `C:\SourceCode\Client` (robocopy, 79 nghìn tệp) KHÔNG đỡ được: worktree mới mang mốc giờ tệp mới nên Cocos vẫn import lại
18 phút. Bản build kiểm bằng hiện vật: `endpoints.json` có `/lodesieutoc/config`; `assets/lodesieutoc/index.baddf.js` có
`renewAccessToken`, 0 lần `assToken`. Phát hành `--without-staging --by owner` (chủ dự án giao agent quyết, 2026-10-29): `current
6a2cf47a1e1fbb38 → 076c8f98a29f0cbe`, 10 object mới; site thật trả `endpoints.json` mới và `bundle_config` `lodesieutoc` `baddf`.
`main` của repo client tua thẳng tới `f86f43e9` (đã push) để bản phát hành kế của mọi phiên giữ vá này.

## Baccarat Kim Tài — vá client #15: chat ở mọi số dư (2026-10-29, client `main` = `e0e94008`, phát hành `17e38f6259349f84`)

Chủ dự án duyệt cùng thiết kế Baccarat (2026-10-28, `THIET-KE-BACCARAT.md` §10.Q8): như Sicbo (vá #7). Người chơi thấy khác: hết dòng
"Số dư của bạn phải từ 20K để có thể chat".

| # | Commit | Tệp | Thay đổi | Lý do | Kiểm |
|---|---|---|---|---|---|
| 1 | `e0e94008` | `assets/cc30-bacc-kimtai-3971/_restored_scripts/r000/Config3971.ts` (`defineConfig`, sau `CHAT_SUGGEST`) | Thêm `CHAT_CONFIG: { LIMIT_CHAT_MONEY: -1 }` | `cc-common/…/r025/BTConfig.ts:260` đặt ngưỡng 20K; `ChatPopup3971.ts:498` (gửi) và `:691` (kiểm) chặn khi số dư < ngưỡng. **-1, không phải 0**: `injectConfig` (BTConfig.ts:284-291) giữ khoá của game chỉ khi nó truthy, 0 sẽ thành 20K; `CHAT_DELAY_IN_SECONDS` vẫn lấy của nền | Bản build: `assets/cc30-bacc-kimtai-3971/index.c4810.js` chứa `LIMIT_CHAT_MONEY:-1`; site thật trả `bundle_config` `cc30-bacc-kimtai-3971` `c4810` và tệp đó có chuỗi trên |

Build: worktree `C:\client-baccarat` (nhánh `baccarat/chat-any-balance` trên `main` `f86f43e9` — giữ vá #14), `tools/build-web.ps1` — 1.624 s,
cây sạch, 2 lỗi atlas cc30 đã biết (`cc30-xi-hoang-gia-3966` cards.plist). Chép `library/` từ `C:\SourceCode\Client` trước khi build
(robocopy 1,7 GB): lần này build xong ngay lần đầu. Phát hành `--without-staging --by owner` (chủ dự án: "CI sơ sơ, test để chủ"):
`current 076c8f98a29f0cbe → 17e38f6259349f84`, 11 object mới (3 MB). `main` của repo client tua thẳng tới `e0e94008` (đã push).

## Lô Đề Nhanh — vá client #16: gốc REST trước khi có cấu hình, lịch sử chat ngắn vẫn mở khung chat (2026-10-29, client `main` = `817d27d5` cùng #13, phát hành `bdc1054fb5919ead`)

Hai lỗi tìm ra khi agent chơi thử bằng client thật (chủ dự án: "test giúp tôi như người dùng, dùng MCP devtool chrome"), hợp đồng
`HOP-DONG-LO-DE.md` §4 L9, L10.

| # | Commit | Tệp | Thay đổi | Lý do | Kiểm |
|---|---|---|---|---|---|
| 1 | `16a7ffc7` | `build-templates/web-mobile/endpoints.json:126` (+ bản trong `_TAI_LIEU/lop-client/…`, giữ giống hệt) | `"lodesieutoc.LoDeURL": ""` → `"/lodesieutoc"` | `LDSTController.onLoad` gọi `initConfig()` (chưa chờ) rồi `initDataContents()` ngay (SC:71): `/categories`, `/game-list`, `/time-left` (SC:568-600) đi bằng `LoDeURL` tĩnh của `endpoints.json` trước khi `parseConfig` thay ⇒ khoá rỗng ⇒ máy chủ giữ chỗ `khong-cau-hinh.invalid`, CSP chặn ⇒ lần vào đầu sau khi tải trang: tab trống, không đồng hồ (lần vào sau mới đúng: biến tĩnh đã được ghi) | Client thật sau phát hành: tải lại trang, vào lần đầu ⇒ 6 nhóm, 3 dòng kỳ; `/lodesieutoc/categories`, `/game-list`, `/time-left/60` 200 trên `varder4.online` |
| 2 | `e8b256bb` | `assets/lodesieutoc/_restored_scripts/r000/LDSTChatController.ts:52-55` | `onFetchChatBox` gọi `loadChatHistory` cả khi lịch sử rỗng (bỏ `this.chatArray.length > 0 &&`) | `LDSTChatView` chỉ nhận dòng mới sau một lần tải lịch sử (`isUpdatable` cần `is_loaded_history`, do lượt xếp khung sau `loadChatHistory` đặt) ⇒ phòng rỗng lúc vào: mọi dòng, cả của chính mình, kẹt trong `chatArray` mãi | Trước vá, đo trên client thật: `is_loaded_history false`, dòng của mình nằm trong bộ đệm; lịch sử có một dòng thì hiện ngay. Bundle `index.f04be.js` có `loadChatHistory(this.chatArray)` không điều kiện |
| 3 | `a9901b80` | `assets/lodesieutoc/_restored_scripts/r000/LDSTChatItemView.ts:50-55` | `isDirty()` = `IS_DIRTY && node.active` | Vá 2 chưa đủ: lượt xếp khung đầu tiên chờ MỌI dòng của bể 20 hết dirty, dòng chưa từng hiện (node tắt) không chạy `update()` ⇒ lịch sử < 20 dòng (sau mỗi lần khởi động gamehost) thì khung vẫn không nhận dòng mới | Sau deploy bot chat, client thật: 7 dòng lịch sử, 13 dòng bể dirty, `is_loaded_history false`; thay `isDirty` ngay trên trang ⇒ khung tải liền, 45 s sau đủ 20 dòng bot |

Build: worktree `C:\client-lode` (nhánh `lode/client`, tua thẳng tới `main` `e0e94008` — giữ #14, #15), `tools/build-web.ps1` hai lần:
1.596 s (vá 1) và 1.234 s (vá 2), cây sạch, 2 lỗi atlas cc30 đã biết. Phát hành `--without-staging --by owner` hai lần, như nhau:
`17e38f6259349f84 → b908fd0a1c2c2f97` (vá 1, 7 object) → `6187ee2b9ee53a91` (vá 2, 7 object); site thật trả `endpoints.json` mới và
`bundle_config` `lodesieutoc` `f04be`. `main` của repo client tua thẳng tới `e8b256bb` (đã push). 302 có cùng lỗi chat
(`lode/…/r000/ChatController.ts:68`) — vá ở bước 5.

Vá 3 và lần gộp với #13: lead phát hành `23320cb012dab842` (Xì Tố #13, cắt từ `e0e94008` trước khi #16 lên `main`) lúc ~05:59 UTC — thay
`6187ee2b9ee53a91`, site mất #16. Lead gộp `main` vào nhánh phát hành của #13 (`d688694e`); làn này gộp nó vào `lode/client`, đẩy
thành `main` `817d27d5` (#13 + ba commit #16), dừng bản build cũ của chính mình (`a9901b80`, thiếu #13 — chỉ cây tiến trình
`--project C:\client-lode`), build lại một lần (1.173 s) và phát hành `23320cb012dab842 → bdc1054fb5919ead` (7 object): site thật trả
`bundle_config` `lode 19a0b`, `lodesieutoc 1f820` (`IS_DIRTY&&this.node.active`, `loadChatHistory` không điều kiện), `poker c4532`
(`_mostSteps`, `7==e.gameID` của #13). Bài học: `build-web.ps1` từ chối khi có Cocos khác chạy, nhưng hai worktree vẫn có thể
dựng hai bản phát hành mà mỗi bản thiếu vá của bên kia — trước khi phát hành, gộp client `main` mới nhất vào nhánh build.

## Lô Đề — vá client #17: cấu hình từ xa và gốc REST trên origin này, token bị từ chối thì gia hạn một lần, chat mở khi lịch sử ngắn (2026-10-29, client `main` = `10305ab5`, phát hành `ba0efdbd37bc97dd`)

Thiết kế `THIET-KE-LO-DE.md` §12 (V0, V1, V2 của 302), hợp đồng `HOP-DONG-LO-DE.md` §4 L1, L2, L3, L10. Vá của 303 (#14, #16) làm mẫu.
Phải phát hành TRƯỚC khi server 302 lên: socket chat của họ Lô Đề gửi `error 500` khi token đăng nhập bị từ chối, và client 302 chưa vá
ghi `"undefined"` vào `localStorage.user_token` của sảnh (L2).

| # | Commit | Tệp | Thay đổi | Lý do | Kiểm |
|---|---|---|---|---|---|
| 1 | `10305ab5` | `build-templates/web-mobile/endpoints.json:118, 120` (+ bản trong `_TAI_LIEU/lop-client/…`, giữ giống hệt) | `"lode.RemoteConfigURL": ""` → `"/lode/config"`; `"lode.LoDeURL": ""` → `"/lode/"` (V0) | `initConfig` tải cấu hình từ xa rồi `parseConfig` lấy gốc REST từ get-bid `lodeEndpoint` (`Config.ts:33-39`); trước đó `checkLive` (lịch 30 s, `LoDeController.ts:744`) hay `initGameInfos(true)` khi tab hiện lại (`:1434`) có thể gọi gốc tĩnh ⇒ `khong-cau-hinh.invalid` (cùng hình dạng L9 của 303). Tương đối, không ghi tên miền vào bản build | Bản build: `endpoints.json` có `/lode/config`, `/lode/` |
| 2 | `10305ab5` | `assets/lode/_restored_scripts/r005/GameHTTPManager.ts` (`renewAccessToken`, `sendGetHttpRequestWithAuthorization`, `sendPostHttpRequestWithAuthoriztion`) | GET/POST có token bị **401** ⇒ gia hạn một lần (`RefreshTokenURL` + `refresh_token` đọc lại từ `localStorage`), ghi `GameInfos.access_token` + `localStorage.user_token`, gửi lại lời gọi; các lời gọi cùng bị 401 chờ chung một lần; gia hạn hỏng ⇒ lỗi cũ (V1) | L1: 302 không gia hạn token bao giờ ⇒ 15 phút sau khi sảnh cấp token mọi lời gọi có token lỗi "Token Không được xác thực". Lời gọi bị 401 chưa làm gì ở server ⇒ gửi lại không bán hai lần | e2e: vào 302 bằng token đã hết hạn ⇒ một lần gia hạn, lời gọi đi tiếp |
| 3 | `10305ab5` | `assets/lode/_restored_scripts/r006/WebSocketHandler.ts:115` | `i.data.assToken` → `i.data.accessToken` (V2) | L2: ô `assToken` không có ⇒ sau `error 500` client ghi `"undefined"` vào `user_token` của sảnh rồi nối lại bằng nó | Bản build không còn `assToken` |
| 4 | `10305ab5` | `assets/lode/_restored_scripts/r004/LoDeController.ts:224` | `n.data.access_token` → `n.data.accessToken` | L3: token gia hạn ở đường lỗi `initContents` gán sai ô (tự lành nhờ `refresh()` đọc lại `localStorage`) | — |
| 5 | `10305ab5` | `assets/lode/_restored_scripts/r000/ChatController.ts:68` | `onFetchChatBox` gọi `loadChatHistory` cả khi lịch sử rỗng | L10a, như #16.2 | e2e: phòng rỗng lúc vào, dòng mới vẫn hiện |
| 6 | `10305ab5` | `assets/lode/_restored_scripts/r000/LoDeChatItem.ts:50-55` | `isDirty()` = `IS_DIRTY && node.active` | L10b, như #16.3: lượt xếp khung đầu chờ MỌI dòng của bể hết dirty, dòng chưa hiện không chạy `update()` | như trên |

Build: worktree `C:\client-lode` (nhánh `lode/client` = `10305ab5` trên client `main` `817d27d5` — giữ #13, #14, #15, #16), `tools/build-web.ps1` — 1.013 s, cây sạch, 2 lỗi atlas cc30 đã biết. Bản build kiểm bằng hiện vật: `endpoints.json` có `/lode/config` và `/lode/`; `assets/lode/index.a299c.js` có `renewAccessToken`, `IS_DIRTY&&this.node.active`, 0 lần `assToken`. Lệnh phát hành bị auto mode chặn khi agent tự làm; chủ dự án cho phép ("Deploy, rồi mở 302 để thử") ⇒ phát hành `--without-staging --by owner` TRƯỚC khi deploy server 302 (L2): `bdc1054fb5919ead → ba0efdbd37bc97dd`, 8 object mới; site thật trả `endpoints.json` có `/lode/config`, `/lode/` và `bundle_config` `lode a299c`, `lodesieutoc 1f820`, `poker c4532`. `main` của repo client tua thẳng tới `10305ab5` (đã push).

## Lô Đề — vá client #18: thông báo đặt vé thành công mang ảnh thành công (2026-10-29, client `main` = `8995432d`, phát hành `02aa7cd7d93706f4`)

Chủ dự án (ngày thật đầu tiên của 302): "Đặt cược thành công mà hiện ... ảnh messenger của thất bại". `FloatingMessage.show` của 302 chuyển
mọi câu sang thông báo chung của sảnh (`NotiView.showMessage(t, null, GameID.LODE)`) mà không truyền ảnh ⇒ ảnh mặc định 2. Ba ảnh của
`NotiView.sprFrame_type` (prefab `base/data/prefabs/persistent.prefab`, uuid → tệp): 0 `noti_normal.png`, 1 `noti_succeed.png`, 2
`noti_error.png` (loa có dấu X đỏ). Lỗi có sẵn của client gốc; người chơi thấy ⇒ chủ dự án báo lỗi = duyệt sửa.

| # | Commit | Tệp | Thay đổi | Lý do | Kiểm |
|---|---|---|---|---|---|
| 1 | `8995432d` | `assets/lode/_restored_scripts/r009/FloatingMessage.ts:34-38` | `show(t)` → `show(t, kind = 2)`, truyền `kind` làm ảnh của `NotiView.showMessage` | câu nào cũng ảnh lỗi | bản build: `void 0===e&&(e=2),…showMessage(t,null,u.LODE,e)` |
| 2 | `8995432d` | `assets/lode/_restored_scripts/r004/LoDeController.ts:506` | `show("Đặt cược thành công!")` → `show("Đặt cược thành công!", 1)`; mọi câu khác (lỗi, cảnh báo) giữ ảnh 2 | câu thành công duy nhất của bundle (grep cả `r000`, `r007`) | bản build có `"Đặt cược thành công!",1` |

Build: worktree `C:\client-lode` (nhánh `lode/client` = `8995432d` trên client `main` `10305ab5`, bản đang chạy `ba0efdbd37bc97dd` dựng từ
`10305ab5` — không bản vá nào của làn khác bị đè), `tools/build-web.ps1` — 919 s, cây sạch, 2 lỗi atlas cc30 đã biết. Phát hành `--without-staging
--by owner` (chủ dự án duyệt kế hoạch 6 bước): `ba0efdbd37bc97dd → 02aa7cd7d93706f4`, 7 object mới; site thật trả `src/settings.4cf74.json`
có `"lode":"8e65d"` và `assets/lode/index.8e65d.js` có vá. `main` của repo client tua thẳng tới `8995432d` (đã push).

## Trên Dưới — vá client #21: hỏi lại game khi socket minigame đăng nhập lại (2026-11-01, nhánh `trenduoi/client` = `c262a413`, CHƯA phát hành lúc ghi — đã lên prod: kiểm 2026-11-18, client `main` `6b2a149b` (bản đang chạy) chứa commit này)

Thiết kế `THIET-KE-TREN-DUOI.md` §11, hợp đồng `HOP-DONG-TREN-DUOI.md` §3.

| Commit | Tệp | Thay đổi | Lý do | Kiểm |
|---|---|---|---|---|
| `c262a413` | `assets/slot_trenduoi/_restored_scripts/r000/TrenDuoiGameView.ts:164-166, 215-219` | `onLoad` nghe `MiniSocketLoggedIn`, hàm mới `onMinigameLoggedIn` gửi 1500 | Client không hỏi lại sau khi nối lại: rớt mạng lúc chờ trả lời 1502 thì lá quay mãi, mũi tên khoá, tới khi đóng–mở cửa sổ. 1500 khôi phục phiên và dừng lá (`resInfoGame` → `resetAll`). Khuôn `DragonBallGameView.ts:145, 205-208` | Chưa chạy trên client thật (làn không build, không phát hành): lead build; kiểm bằng cắt socket lúc đang quay |

Không đổi prefab, không đổi tên prefab gọi. Không vá thì tiền vẫn đúng (`THIET-KE-TREN-DUOI.md` §7), chỉ màn hình kẹt.
## Roulette 3D — vá client #19: dựng lại effect bị mất, chat ở mọi số dư (2026-11-01, nhánh `roulette/client` = `0320a52e`, CHƯA phát hành lúc ghi — đã lên prod: kiểm 2026-11-18, client `main` `6b2a149b` (bản đang chạy) chứa commit này)

Số vá tạm: lead đổi nếu trùng lúc gộp. Lead phát hành.

**1. Effect bị mất** (kỹ thuật, không phải đổi người chơi thấy: trước vá bàn 3D không chạy).
- `assets/cc30-roulette-3D-3959/resources_3D/3959_Table/3959_Matcap/3959_matcap.effect` + `.meta` uuid `69785851-3a4b-4e95-bed3-d2b849e05ad4` (uuid giữ nguyên: 6 vật liệu `3959_ring`, `3959_top`, … tham chiếu nó).
- Lý do: effect không có trong repo client ⇒ 6 vật liệu rỗng ⇒ `localSetLayout` undefined và `reading 'length'` mỗi khung hình khi mở scene `R3959L`.
- Kiểm: build lại, mở scene bằng Chrome, `MATS` báo effect `3959_matcap` có 1 pass; không còn lỗi vật liệu trong console; `fire(17)` bi về ô 17 (ảnh chụp bánh xe, 436 khung). Dựng theo vai trò "matcap" đọc từ vật liệu, không có bản gốc để so: **màu vòng kim loại có thể khác bản gốc đôi chút**.

**2. Chat ở mọi số dư** (người chơi thấy khác, chủ dự án duyệt Q7 2026-11-01, như vá #7, #15).
- `r000/Config3959.ts`: `CHAT_CONFIG: {LIMIT_CHAT_MONEY: -1}` (`ChatPopup3959.ts:702`).
- `r000/DataStore3959.ts`: `getMinChatAmount` trả -1 khi server không gửi `mc` (`ChatPopup3959.ts:317, 512`).
- Kiểm: server không gửi `mc`; `e2e/roulette-flow` chạy trên chính bản build này, PASS 60/60, có khách ảo nói chuyện, 0 lỗi trang. Chưa kiểm riêng ô nhập chat của người chơi với số dư thấp.
## Aviator — vá client #20: socket mở đầu nối Dual kèm token (2026-11-01, nhánh `aviator/client` = `d14d6eb9`, CHƯA phát hành lúc ghi — đã lên prod: kiểm 2026-11-18, client `main` `6b2a149b` (bản đang chạy) chứa commit này)

`AviatorWSURL` chỉ có khoá `ws_aviator` của `endpoints.json`, không có khoá get-bid và không được `setSocketTokens` gắn token (`grep AviatorWSURL Client/assets` ra đúng hai dòng) ⇒ game không kết nối được. Kỹ thuật, người chơi không thấy khác; cùng cách vá #12 của Rồng Hổ.

| # | Commit | Tệp | Thay đổi | Lý do | Kiểm |
|---|---|---|---|---|---|
| 1 | `d14d6eb9` | `assets/aviator/_restored_scripts/r005/AviatorNetWorkHandler.ts:131` | `l.AviatorWSURL` → `__EP.url('ws_aviator') \|\| l.DualWSURL.split("?")[0]`, thêm `"?token=" + l.wsToken` | Zone `XGame` phục vụ chung chỗ Dual (`THIET-KE-AVIATOR.md` §4): không đổi `endpoints.json`, Caddy, get-bid | Phía server: `SocketGatewayTests.Aviator` nối `/ws/dual` với đúng khung LogIn của client. Trình duyệt thật: lead kiểm sau khi gộp và phát hành (socket mở `/ws/dual?token=…`, không có yêu cầu tới `khong-cau-hinh.invalid`) |

Nhánh được tạo không qua checkout (`git commit-tree` trên `origin/main` `8995432d`), thư mục làm việc `C:\SourceCode\Client` không đổi. Lead gộp và build bằng `tools/build-web.ps1` như mọi vá.

## Game bài — vá client #22: vào giữa ván thấy bài trên bàn (2026-11-03, nhánh `watch/client` = `4baad18e` trên `a2ba68c3` — phát hành 2026-11-05: `5f5803ec50b24e88 → 30bd8de305b30323`; client `main` tua tới `4baad18e`)

Chủ dự án (2026-11-02): "đang đánh dở tôi vào thì thấy họ đánh dở, phải hiển thị được bài trên bàn". Server gửi ghế không được
chia ảnh chụp của ván như cả bàn thấy (`IWatchedRound`, THIET-KE-P6 §5.10); vá này để trang vẽ nó đúng. Chủ dự án yêu cầu = duyệt
thay đổi người thấy (gồm bỏ che "Giấu Mặt" cho trang đang xem ở Phỏm, Mậu Binh, như ghế được chia).

| # | Tệp | Thay đổi | Lý do |
|---|---|---|---|
| 1 | `assets/tlmn/_restored_scripts/r000/TienLenFullScreenGameView.ts:811`, `assets/sam/…/SamFullScreenGameView.ts:910` | `reconnectLastGame`: tay rỗng ⇒ `_state = VIEWING` (không `PLAYING`) | người xem rời được ngay (`isEnded`), không nút Sâm, `250` không làm nó nối lại |
| 2 | cùng hai tệp, cuối `reconnectLastGame` | avatar không dời góc khi tay rỗng | không có tay bài cần chỗ |
| 3 | cùng hai tệp, `addBoLuotPlayer` + hàm mới `isWatchingRound()` | ngưỡng xoá bàn = số đối thủ còn bài − 1 khi đang xem | người xem coi mọi ghế của ván là đối thủ; ghế đánh sau cùng không bao giờ bỏ lượt — thiếu thì bàn không xoá đúng lúc |
| 4 | `assets/phom/_restored_scripts/r000/AlonePhomMessageManager.ts:98` | `setRoomIncognito(!re && !hpwd && state != VIEWING)` | còn che thì mặt lá không vẽ (PFS:313-321) |
| 5 | `assets/binh/_restored_scripts/r000/AloneBinhMessageManager.ts:85`, `AloneBinhFullScreenGameView.ts:577` | như #4 lúc vào giữa ván; `600` bỏ che cho mọi trang (cả trang không được chia) | `602` không lật mặt bài khi còn che (BV:337-339) |
| 6 | `assets/poker/_restored_scripts/r000/AlonePokerPlayerView.ts:226` (dùng chung Liêng, Xì Tố) | `Tween.stopAllByTarget(spr_avatar)` trước khi hẹn giờ tắt thanh mới | thanh 1 s của ảnh chụp tắt thanh thật (HOP-DONG-LIENG §13 mục 1) |

Kiểm: bài test server (bảy game) + chạy client thật trên production sau phát hành — mỗi game vào giữa ván, ảnh chụp có lưng bài /
bài trên bàn / đồng hồ, rời bàn được ngay, ván sau được chia. Ghi kết quả ở đây khi xong.

## Hoạt cảnh — vá client #23: 189 clip lấy lại khung khoá từ bản build gốc (2026-11-05, nhánh `anim/curves` = `d0e7d8bc` trên `4baad18e` — phát hành 2026-11-05: `30bd8de305b30323 → a261c130b9bce68b`; client `main` tua tới `d0e7d8bc`)

Chủ dự án (2026-11-05): "background nền khi phượng bay nó không di chuyển, như sunwin tôi thấy nó trôi". Lỗi của bản dịch ngược, không
phải của server, và không riêng Aviator.

- **Gốc lỗi:** bản build gốc lưu clip hoạt cảnh dạng CCON: tài liệu JSON + một khối nhị phân; mỗi `cc.RealCurve` giữ khung khoá trong khối
  đó (`bytes`: `TypedArrayRef`, offset + length). Tệp `.anim` dựng lại giữ tài liệu JSON và các `TypedArrayRef` nhưng **không** giữ khối,
  nên trong editor mọi đường cong như vậy có 0 khung khoá: clip chạy mà không gì chuyển động. Ở Aviator: cảnh chỉ gắn
  `AviatorBackgroundController_3` (`BGController`), nó bật/tắt `Animation` của sáu prefab `bg_sunphung_1..6` theo `isFlying()`; liên kết
  (`targetOverrides`) đúng, clip `bg_sunphung_N_1` 30 s lặp, nhưng track `position` của node `bg` có 0 khung khoá. Bản gốc: x 780 → −780.
- **Phạm vi:** 189 clip, 15.493 đường cong, mọi đường hỏng đều là `RealCurve`: qilin 36, cc30-natra 23, cc30-ongdo 22, Rồng Hổ 18,
  volta_game 15, cc30-fish4 13, Aviator 11, cc30-haunted-pumpkins 11, các slot cc30 khác, volta_balance 9, base-card-game 2, cc-common 2,
  base 1, sportbook 1. Cả 189 có `.cconb` gốc trong bundle `C:\ToolDucAssetCocosCreator\in\sunwin_hockey\…\bundles` (bản tải gốc
  của bundle mà client dựng lại từ đó; ngoài repo).
- **Sửa:** `tools/restore-anim-curves.py` (mới, repo client) đọc `.cconb` gốc theo uuid của clip, đòi tài liệu JSON gốc có đúng các đường
  cong với đúng offset/length, giải mã từng đường như Creator 3.6.3 ghi (`cocos/core/curves/curve.ts`: `[serializeTag]`,
  `saveRealKeyFrameValue`) và ghi lại dạng JSON của editor (`_times`, `_values`, `preExtrapolation`, `postExtrapolation`). Mọi thứ khác
  trong tệp giữ nguyên; clip nào không khớp bản gốc thì để nguyên và báo.
- **Kiểm:** `--verify <build>` so khối nhị phân của mọi clip có bản gốc trong bản build mới với bản gốc, từng byte. Trước vá: 101 trùng,
  189 lệch (chính là 189 clip hỏng; 101 clip lành trùng chứng minh phép so nhìn thấy dữ liệu). Sau vá, build lại: **290 trùng, 0 lệch**.
- **Chưa kiểm trên client thật:** cần phát hành rồi mở Sun Phụng xem nền trôi khi bay; nên xem thêm Rồng Hổ và vài slot cc30, vì hoạt
  cảnh của chúng cũng sẽ chạy như bản gốc từ lần phát hành này.
- **Phát hành (lead, 2026-11-05):** build sạch `d0e7d8bc` (`dirty: false`, 29 phút) ⇒ `--verify`: 290 trùng, 0 lệch. Builder báo 2 lỗi
  `cc30-xi-hoang-gia-3966/…/cards.plist` — có sẵn từ các bản build trước (01/11, 03/11), không do vá này. Bản đang phục vụ: tải
  `aviator/import/af/af6f61a8-….0fa6d.cconb` (`bg_sunphung_1_1`) từ `https://varder4.online/` ⇒ sha256 trùng bản build và bản gốc. Xem
  bằng mắt (nền trôi khi bay, Rồng Hổ, slot cc30) để chủ dự án.

## Aviator — vá client #24: hệ số dừng ở khung nổ (2026-11-05, nhánh `aviator/crash-rate` = `84ce661e` trên `d0e7d8bc` — phát hành 2026-11-05: `a261c130b9bce68b → 6e93948c71adde36`; client `main` tua tới `84ce661e`)

Chủ dự án (2026-11-05), về chuyện số còn leo sau điểm nổ (`THIET-KE-AVIATOR.md` §16): "nếu là điều đáng sửa thì nên sửa".

- **Gốc:** client tự đếm hệ số bằng đồng hồ của nó. Khi nhận khung nổ (`914 bId 3` hoặc `5`), nó phóng thiên thạch vào phượng và chỉ
  gọi `stopRate` khi thiên thạch tới (`AviatorGamePlay.ts:217-222` → `endFlying`); vòng đếm (`countDownState`, trạng thái FLYING) vẫn ghi
  đè nhãn cho tới `907`. Server gửi khung nổ sau `COMMIT` nên luôn tới sau điểm nổ một chút: màn hình hiện hệ số cao hơn điểm nổ
  (ván ×46,59 hiện tới ×48,01), nút rút tiền còn chạy số.
- **Sửa** (`assets/aviator/_restored_scripts/r001/`): `AviatorGamePlay.onFlyingEventSignal` gặp khung nổ thì đặt `_crashTold` và gọi
  `AviatorGamePlayPanel.freezeRate(t.rate)` (mới: đặt `_finalRate` = `aM` của khung nổ rồi `stopRate`); `countDownState` ở FLYING không
  gọi `_gamePlayPanel.updateCountDownState` khi `_crashTold` (phượng, thiên thạch vẫn diễn); `resetData` xoá cờ. Không đổi prefab,
  `.meta`, tên lớp.
- **Kiểm:** build lại sạch (`build-info.json`: `84ce661e`, `dirty: false`; hai lỗi builder cũ của `cc30-xi-hoang-gia`), `freezeRate`
  có trong `assets/aviator/index.*.js`. **Chưa xem trên client thật:** sau phát hành, một ván: số dừng đúng điểm nổ ngay khi thiên thạch
  phóng ra, dải lịch sử và số trên màn hình trùng nhau; ván nổ sát ×1,00 và ván chạm ×100 vẫn kết bình thường.

## Xèng Tài Xỉu — vá client #25: chat ở mọi số dư (2026-11-06, nhánh `xeng/client` = `064f9f2f` trên `84ce661e` — phát hành 2026-11-06: `6e93948c71adde36 → b97cd339d17d2c55`; client `main` tua tới `064f9f2f`)

Chủ dự án duyệt cùng thiết kế Xèng (2026-11-05, `THIET-KE-XENG.md` §10 Q8): như Sicbo (#7), Kim Tài (#15), Roulette (#19). Người chơi thấy khác: hết dòng
"Số dư của bạn phải từ 20K để có thể chat".

| # | Commit | Tệp | Thay đổi | Lý do | Kiểm |
|---|---|---|---|---|---|
| 1 | `064f9f2f` | `assets/cc30-xeng-3985/_restored_scripts/r000/Config3985.ts` (`CHAT_CONFIG`, trước `TOAST_MESSAGE`) | Thêm `LIMIT_CHAT_MONEY: -1` | `cc-common/…/r025/BTConfig.ts:260` đặt ngưỡng 20K; `ChatPopup3985.ts:342` (mở khung) và `:499` (gửi) cùng chặn khi số dư < ngưỡng. **-1, không phải 0**: `injectConfig` (BTConfig.ts:284-291) giữ khoá của game chỉ khi nó truthy, 0 sẽ thành 20K | Bản build: `assets/cc30-xeng-3985/index.d9a0c.js` chứa `LIMIT_CHAT_MONEY:-1` (bản đang chạy `C:\client-aviator` thì không). E2E cục bộ, tiền tặng 15.000 nên số dư sau cược là 9.000 < 20K, bước chat ngay sau cược: bản đang chạy **ĐỎ** đúng bước đó (`sendChat` từ chối, 44/45), bản vá **XANH** (dòng "Tài" đi ra, bàn kể lại dưới id người chơi; cả luồng 45/45) |

Build: worktree `H:\client-xeng` (nhánh `xeng/client` trên `aviator/crash-rate` `84ce661e` — bản client đang chạy, vá #24), `library/` chép từ
`C:\client-aviator` (cùng commit), `tools/build-web.ps1` — 1.397 s, `build-info.json`: `064f9f2f`, `dirty: false`; 2 lỗi builder cũ của
`cc30-xi-hoang-gia` (`cards.plist`). Nhánh đã đẩy lên origin của repo client.

- **Phát hành (lead, 2026-11-06):** chủ dự án duyệt theo đề xuất gộp đợt 6. Server `31986e6` (V250–V252) đã lên trước.
  - Phát hành chính bản build ở `H:\client-xeng` bằng `tools/vps.sh client … --without-staging --by owner`.
  - Bản phát hành `b97cd339d17d2c55`: 13 đối tượng mới.
  - `assets/cc30-xeng-3985/index.d9a0c.js` trên `https://varder4.online` trùng sha256 với bản build (`99ca3535…`) và có `LIMIT_CHAT_MONEY:-1`.
  - Công tắc 404 vẫn đóng tới khi chủ dự án mở.

## Thủy Cung — vá client #26: bảng tổng "Kho báu" nhân hệ số cuối server gửi (2026-11-06, nhánh `bigslot/client` = `169d7580` trên `064f9f2f` — phát hành 2026-11-06: `b97cd339d17d2c55 → f58d306fe79d0b6c`; client `main` tua tới `169d7580`)

Chủ dự án duyệt `THIET-KE-SLOT-LON.md` §16.4 cách A ("sửa luôn", 2026-11-06). Người chơi thấy khác: hết 15 s mà còn la bàn chưa mở thì bảng
"TỪ KHO BÁU VỪA RỒI" giờ in đúng tiền nhận (trước: chỉ nhân các la bàn đã mở — tật `HOP-DONG-SLOT-LON.md` §14 mục 10, soát C9).

| # | Commit | Tệp | Thay đổi | Lý do | Kiểm |
|---|---|---|---|---|---|
| 1 | `169d7580` | `assets/slot_thuycung/_restored_scripts/r000/MIBBonusView.ts:287` (`showTotalWinAfter`, +2 dòng chú thích) | `× e.multiRate` → `× (e.multiRateLast \|\| e.multiRate)` | `multiRate` đếm la bàn **đã mở** (`:206`); hết giờ thì `showTotalWinAfter(0)` (`:270`) ⇒ bảng thiếu. `multiRateLast` là `MG.rate` client đọc ở `:131` mà chưa dùng = 1 + số la bàn của vòng (`TreasureBonus`); khung thiếu `rate` giữ cách cũ. Ví và `mX` vốn đúng | Bundle `assets/slot_thuycung/index.f4b58.js` có `multiRateLast\|\|e.multiRate`. **E2E cục bộ** (`e2e/thuycung-local.mjs` → `thuycung-flow.mjs`: client thật, đăng ký, mở Thủy Cung từ sảnh, mức 100 × 20 dòng, lệnh ép 3 chai, **không bấm**, đọc bảng ở `MIBSummaryView.setText`, so `MG.m`, `bonus_won`, ví): bản đang chạy `064f9f2f` **ĐỎ** đúng bước đó (vòng `[0,0,0,-1]`: trả 3.000, bảng in 1.500; 21/22); bản vá **XANH** 14/14 (vòng `[-1,3,0]`: trả 25.000, bảng in 25.000 — bản cũ sẽ in 12.500; ảnh: hệ số trên màn vẫn "1X", 3 vật chưa mở) |

Build: worktree `H:\client-bigslot` (nhánh `bigslot/client` trên `064f9f2f` — bản client đang chạy, vá #25), `library/` chép từ `H:\client-xeng` (cùng commit),
`tools/build-web.ps1` — 948 s (lần build thử trước đó trên cùng mã: 1.338 s), `build-info.json`: `169d7580`, `dirty: false`; 2 lỗi builder cũ của
`cc30-xi-hoang-gia` (`cards.plist`). Bản build: `H:\client-bigslot\build\web-mobile`. Lead phát hành.

- **Phát hành (lead, 2026-11-06):** chủ dự án "sửa luôn".
  - Phát hành chính bản build của làn ở `H:\client-bigslot` (`build-info.json`: `169d7580`, `dirty: false`) bằng `tools/vps.sh client … --without-staging --by owner`.
  - `assets/slot_thuycung/index.f4b58.js` trên `https://varder4.online` trùng sha256 với bản build (`9339dfee…`) và có `multiRateLast||e.multiRate`.
  - Sau đó lead mở công tắc 205 (chủ chọn "đợi vá #26").


## Sun Rồng — vá client #27: soi cầu khi lịch sử ngắn (2026-11-06, bản vá `861c4f53` + commit ghi số `9c88d5df` trên nhánh `sunrong/client` (từ `064f9f2f`); lead dựng lại trên #26: nhánh `release/sunrong-27` = `9e3fcf69` trên `169d7580` — phát hành 2026-11-06: `f58d306fe79d0b6c → 47af0477ad8f9555`; client `main` tua tới `9e3fcf69`)

Chủ dự án duyệt cùng thiết kế Sun Rồng (2026-11-05, `THIET-KE-SUN-RONG.md` §13 Q8: "vá client 2 chỗ, ẩn ô chưa có kết quả"). Lỗi gốc:
game mới có ít hơn 12 kết quả (`htr`) ⇒ client ném TypeError (`HOP-DONG-SUN-RONG.md` §8). Đệm `htr` không được (ô trống hiện thành kết
quả Trắng / Lam giả, §8.1). Người chơi thấy khác: lúc game mới mở, soi cầu chỉ hiện các ván đã có và đầy dần theo từng ván, thay vì màn
lỗi một phần.

| # | Commit | Tệp | Thay đổi | Lý do | Kiểm |
|---|---|---|---|---|---|
| 1 | `861c4f53` | `assets/superdragonball/_restored_scripts/r001/SDBLastSoiCau.ts` (`initCau`, sau `var i = t.length - a - 1`) | Ô không có kết quả (`i < 0`) thì `node.active = false` và bỏ qua; ô có kết quả thì `active = true` | Đọc `t[i].result` với `i` âm ⇒ TypeError giữa `1950`: không đặt bánh xe, không số hũ, không chip màn dual (cả `lastSoiCau` lẫn `lastSoiCau_dual`, cùng lớp) | Vào game khi `htr` < 12: không lỗi console, soi cầu chỉ có các ô của kết quả đã có |
| 2 | `861c4f53` | cùng tệp (`updateCau`, trong `.call` đặt ảnh ô mới) | `a.node.active = true` cho ô nhận kết quả mới nhất | Ô đưa lên đầu là ô cuối — đang ẩn khi lịch sử ngắn ⇒ không có dòng này thì soi cầu không bao giờ đầy | Sau mỗi `1956`: thêm đúng một ô ở đầu |
| 3 | `861c4f53` | `assets/superdragonball/_restored_scripts/r001/SDBSessionPopup.ts` (`updateCau`) | `resultList[length - 2]` chỉ đọc khi `length >= 2`; ô nhận kết quả mới `node.active = true` | Kết quả đầu tiên của game (`htr` rỗng) ⇒ đọc phần tử `-1` ⇒ TypeError giữa `1956`: không tô nút thắng, không dừng slot hũ | Game mới, ván đầu: bảng phiên có một ô, nút thắng sáng, slot dừng |

Không vá (server tránh): `htr` đúng 108 phần tử (`SDBViewController.ts:552`) — server không bao giờ gửi đúng 108.

Build: CHƯA — lead build và phát hành sau lần deploy gộp Sun Rồng (lead cấp số #27; #26 là vá "Kho báu" của Thủy Cung). Làn không build
Cocos. Nhánh đã đẩy lên origin của repo client (`sunrong/client`).
Cách thử sau phát hành: mở game 501 khi DB chưa có ván nào (hoặc < 12 ván) ⇒ vào phòng không lỗi, soi cầu và bảng phiên đầy dần.

- **Phát hành (lead, 2026-11-06):** chủ dự án duyệt gộp Sun Rồng; server `099cd70` lên trước.
  - Bản build: worktree `H:\client-sr27`, `library/` chép từ `H:\client-bigslot`, `tools/build-web.ps1` 992 s.
  - `build-info.json`: `9e3fcf69`, `dirty: false`; chỉ 2 lỗi builder cũ của `cc30-xi-hoang-gia` (`cards.plist`).
  - `assets/superdragonball/index.a7080.js` trên prod trùng sha256 với bản build (`ca8357d6…`), có `node.active=i>=0` và `resultList.length>=2`.
  - Tệp #26 (`slot_thuycung/index.f4b58.js`) vẫn trùng (`9339dfee…`).

## Kỳ Lân (Sun Lân) — vá client #28: socket nối Dual kèm token, đăng nhập theo phiên sảnh (2026-11-06, nhánh `qilin/client` = `d8d807aa` — bản vá `0b1cb030` + commit ghi số — trên `064f9f2f`; lead dựng lại trên #27: nhánh `release/qilin-28` = `a56c5529` trên `9e3fcf69` — phát hành 2026-11-06: `47af0477ad8f9555 → 260759f7701e3e35`; client `main` tua tới `a56c5529`)

Bản gốc không vào được server mới (`HOP-DONG-QILIN.md` §14): socket mở `prodSocket` của nhà vận hành cũ, và trước khi mở socket game
gọi `loginAccessToken` (server không có), rồi ghi đè `user_token`/`refresh_token` của sảnh. Kỹ thuật, người chơi không thấy khác; cùng
cách vá #12 (Rồng Hổ) và #20 (Aviator).

| # | Commit | Tệp | Thay đổi | Lý do | Kiểm |
|---|---|---|---|---|---|
| 1 | `0b1cb030` | `assets/qilin_game/_restored_scripts/r001/QilinConfig.ts:78-83` (`socketUrl`) | `c.prodSocket` → `__EP.url('qilin_socket') \|\| o.DualWSURL.split("?")[0]`, thêm `"?token=" + o.wsToken` | Kỳ Lân nói giao thức Dual (zone `ShakeDisk`, `QilinPlugin`): phục vụ chung chỗ Dual, không đổi `endpoints.json`, Caddy, get-bid | Phía server: `SocketGatewayTests.Qilin` nối `/ws/dual` với đúng khung LogIn của client. Trình duyệt thật: socket mở `/ws/dual?token=…`, không yêu cầu nào tới tên miền cũ |
| 2 | `0b1cb030` | `assets/qilin_game/_restored_scripts/r004/QilinHttpManager.ts:18` (import), `:256-271` (`getLoginInfo`) | Có chữ ký + `loginInfo` của phiên sảnh (`GameConfigManager`) thì trả ngay một ảnh đăng nhập đông cứng từ chúng (token sảnh đọc từ `localStorage`, không ghi); không có (mở ngoài sảnh) thì chạy như cũ | Không gọi `loginAccessToken`, không ghi đè token của sảnh (ghi đè làm sảnh mất phiên khi về sảnh) | Trình duyệt thật: vào game không có yêu cầu `loginAccessToken`; về sảnh vẫn đăng nhập; vào lại game được |

Nhánh tạo trong worktree `H:\client-qilin`, thư mục làm việc `C:\SourceCode\Client` không đổi; đã đẩy lên origin của repo client.
Build: CHƯA — lead cấp số #28 (#26 là "Kho báu" của Thủy Cung, #27 là soi cầu của Sun Rồng); lead cherry-pick lên client `main` `9e3fcf69`,
build bằng `tools/build-web.ps1` và phát hành cùng đợt gộp Kỳ Lân. Làn không build Cocos.

- **Phát hành (lead, 2026-11-06):** chủ dự án "Gộp + deploy + vá #28".
  - Cherry-pick `0b1cb030` + `d8d807aa` lên `9e3fcf69` (worktree `H:\client-sr27`, nhánh `release/qilin-28` = `a56c5529`), không xung đột.
  - Build 662 s, `build-info.json`: `a56c5529`, `dirty: false`. Builder báo đúng 2 lỗi `cards.plist` của Xì Hoàng Gia — có sẵn (cùng ở build #23, #27; mục 2 dưới), vá #29 sửa.
  - `tools/vps.sh client … --without-staging --by owner`: 7 object mới.
  - Trên `https://varder4.online`: `assets/qilin_game/index.ade72.js` trùng sha256 với bản build (`a8f1c73b…`), có `DualWSURL.split("?")[0]` và `qilin_socket`; bundle Sun Rồng (`ca8357d6…`) và Thủy Cung (`9339dfee…`) không đổi.
  - Công tắc 508 vẫn ĐÓNG: chủ thử theo `docs/HUONG-DAN-THU-QILIN.md` rồi mới mở.

## Xì Hoàng Gia — vá client #29: atlas mặt lá `cards.png` dựng lại từ spine nặn bài (2026-11-06, bản vá `132009c4` + commit ghi số `60c1de4c` trên nhánh `xihoanggia/client` (từ `9e3fcf69`); lead dựng lại trên #28: nhánh `release/xihoanggia-29` = `b17ca14b` trên `a56c5529` — phát hành 2026-11-06: `260759f7701e3e35 → ed9a34edea4527f3`; client `main` tua tới `b17ca14b`)

Bắt buộc để chơi được (`THIET-KE-XI-HOANG-GIA.md` §10, chủ dự án duyệt cùng plan 06/11). Lỗi có sẵn 2 bên dưới: bundle `cc30-xi-hoang-gia-3966`
có `cards.plist` (53 khung trên trang 1843 × 1843, `.meta` trỏ texture `611efdda-5bee-4a27-b4e8-dc1108b273c8@6c48a`) mà không có `cards.png` ⇒ builder
báo `cc.SpriteAtlas is invalid`, mọi lá ở bàn, ở lịch sử và lúc nặn đều trống. Người chơi thấy khác: lá bài hiện mặt.

| # | Commit | Tệp | Thay đổi | Lý do | Kiểm |
|---|---|---|---|---|---|
| 1 | `132009c4` | `tools/build-xidach-cards.py` (mới) | Cắt 53 mặt lá từ `resources/spines/anim_cards/anim_nanbai.png`: skin `card_NN` của spine nặn bài (slot `cardback_squeeze`, attachment `card_front_squeeze`) cho khung N (thứ tự `CARDS_CODE`, `Config3966.ts:393`; `CardContainerItem3966.ts:75`); vùng `rotate: true` cắt h × w rồi xoay lại ¼ vòng xuôi chiều kim đồng hồ; lật gương (spine giữ mặt lá lật gương vì lúc nặn lá lật); dán vào đúng `textureRect` của `cards.plist`, khung `textureRotated` dán xoay ¼ vòng xuôi chiều | Mặt lá có sẵn trong bundle; không vẽ tay, chạy lại ra đúng ảnh đó | Kịch bản tự kiểm: cỡ khung = cỡ vùng (128 × 172), không khung nào chồng nhau / ra ngoài trang; `--check` so điểm ảnh với ảnh đã commit. Bảng 53 khung cắt lại như Creator vẽ: A♥…K♥, A♦…K♦, A♣…K♣, A♠…K♠, mặt sau — chữ xuôi, không lá nào nằm ngang. Chiều xoay đối chứng bằng `number.plist` của Kim Tài (có ảnh): khung xoay đọc xuôi khi Creator xoay ngược chiều kim đồng hồ |
| 2 | `132009c4` | `assets/cc30-xi-hoang-gia-3966/resources/images/main_ui/PackAtlas/cards/cards.png` (+ `.meta`) | Ảnh do kịch bản sinh; `.meta` theo khuôn `number.png.meta` của Kim Tài, mang ĐÚNG uuid `611efdda-…` + sub-asset `6c48a` mà `cards.plist.meta` đã trỏ | Không đổi uuid nào; `cards.plist(.meta)` giữ nguyên | `.meta` không CR, không BOM (`.gitattributes` của repo client: `* -text`) |

Atlas này vẽ gì (đọc từ scene/prefab): chồng bài chia cạnh nhà cái (`R3966L.scene`, `CardManager3966-public/private` → `dealCardBG`) và **mọi lá
của popup lịch sử** (`PopupHistory3966.prefab`, 108 tham chiếu; `CardContainerItem3966.updateCard` lấy khung theo `CARDS_CODE.indexOf`). Lá trên
bàn vẽ bằng skin spine (`CardItem3966.changeCard` → `coreAnim.setSkin`) nên vốn đã hiện — thiếu atlas thì chồng bài và popup lịch sử trống.

Build: worktree `H:\client-xihoanggia` (nhánh `xihoanggia/client` trên `9e3fcf69` — bản đang phục vụ, vá #27), `library/` chép từ `H:\client-sr27`
(cùng commit), `tools/build-web.ps1` — 932 s; `build-info.json`: `132009c4`, `dirty: false`. Nhật ký builder: **hết** `cc.SpriteAtlas is invalid`
của `cards.plist` (bản `9e3fcf69`: 1 dòng); còn 4 dòng "Get Serialized JSON … failed" có sẵn ở bản `9e3fcf69` (cũng 4 dòng), không dính lá bài.
`cards.plist.meta` được editor ghi lại đủ 53 khung con trong lúc nhập — tác dụng phụ, KHÔNG commit (`git checkout --`), như lỗi có sẵn 4. Texture có
trong bản build: `assets/cc30-xi-hoang-gia-3966/native/61/611efdda-5bee-4a27-b4e8-dc1108b273c8.465a2.png`. Bản build: `H:\client-xihoanggia\build\web-mobile`.

Kiểm bằng client thật (`e2e/xihoanggia-local.mjs` + `e2e/xihoanggia-flow.mjs` của repo server, máy này, DB riêng): **PASS 54/54** — sảnh 6 bàn,
bàn chung 2 ván (một ván mất mạng giữa chừng rồi tự nối lại `glt → mst`), bàn solo ("Bắt đầu"), atlas có 53 khung ở mỗi ván, **popup lịch sử
hiện đúng các lá của ván vừa quyết toán** (tên khung = mã lá trong DB), tiền khớp DB và sổ cái, không lỗi trang, không 5xx, không 404 ảnh lá.
Ảnh chụp: bàn lúc rút (lá có mặt, nhà cái úp mặt sau), popup lịch sử (K♥ J♠ 20 · 5♠ 6♦ 9♠ 20, hoà, cược chính 1K → 0).

Lead cấp số **#29** (2026-11-06; #28 là vá Kỳ Lân); lead cherry-pick lên client `main` lúc phát hành. Cách thử sau phát hành: vào Xì Hoàng Gia, chơi một ván, mở menu → "Lịch sử": các lá của ván hiện mặt.

- **Phát hành (lead, 2026-11-06):** chủ dự án "Gộp + deploy + vá #29".
  - Bản build của làn nằm trên `9e3fcf69` (thiếu #28) ⇒ lead cherry-pick `132009c4` + `60c1de4c` lên `a56c5529` (worktree `H:\client-sr27`, nhánh `release/xihoanggia-29` = `b17ca14b`), không xung đột.
  - Build 556 s, `build-info.json`: `b17ca14b`, `dirty: false`. Nhật ký builder: 0 `cc.SpriteAtlas is invalid`, 0 "Get Serialized JSON". Editor ghi lại `cards.plist.meta` lúc nhập (mục 4 dưới) — trả về bằng `git checkout --`, không commit.
  - `tools/vps.sh client … --without-staging --by owner`: 9 object mới.
  - Trên `https://varder4.online`, trùng sha256 với bản build: `cc30-xi-hoang-gia-3966/native/61/611efdda-….465a2.png` (`70bdd2c7…`), `cc30-xi-hoang-gia-3966/index.a4a4a.js`; bundle Kỳ Lân (`a8f1c73b…`), Sun Rồng (`ca8357d6…`), Thủy Cung (`9339dfee…`) không đổi.
  - Công tắc 422 vẫn ĐÓNG: chủ thử theo `THIET-KE-XI-HOANG-GIA.md` §17 rồi mới mở.

## Chắn — vá client #30: ô bàn 2 người không còn làm sập danh sách bàn (2026-11-07, bản vá `bbb8ecf1` trên nhánh `chan/client` (từ `b17ca14b`, bản đang phục vụ — vá #29); lead thêm commit ghi số: nhánh `release/chan-30` = `0ce11ce6` — phát hành 2026-11-07: `ed9a34edea4527f3 → 8d62bcb6524e17dc`; client `main` tua tới `0ce11ce6`)

Lỗi của chính bản client (lỗi có sẵn, không do server): prefab `assets/cc30-chan-7992/prefabs/lobby/RoomItem7992.prefab` có hai bố cục
`lstLayout = [Layout2, Layout4]`; các ghế của **Layout2** chỉ có `seat`, `player` — **không có** `ic_player_wait` (Layout4 có đủ). Mã
`RoomItem7992.setPlayerSeat` đặt `ic_player_wait.active` không kiểm ⇒ mỗi ô nhóm bàn 2 người (ô sảnh `grn` có `maxSeat` = 2 — `RoomList7992` dùng
chính số này để chia tab "2 người / 4 người", nên server không thể né bằng cách gửi 4) văng `TypeError: Cannot set properties of null
(setting 'active')` giữa vòng `loadRoomList` ⇒ các ô sau đó không dựng. Thấy khi chạy client thật (`e2e/chan-local.mjs`, ngăn xếp:
`setPlayerSeat ← updateCapacityLayout ← updateCapacityLayoutV3 ← updateData ← setData ← loadRoomList`). Người chơi thấy khác: danh sách bàn
đủ ô; ô bàn 2 người không có biểu tượng "ghế chờ" (Layout2 vốn không vẽ nó).

| # | Commit | Tệp | Thay đổi | Lý do | Kiểm |
|---|---|---|---|---|---|
| 1 | `bbb8ecf1` | `assets/cc30-chan-7992/_restored_scripts/r003/RoomItem7992.ts` (`setPlayerSeat`) | `l && (l.active = …)` ở cả hai nhánh (ghế có người / ghế trống) | Layout2 không có `ic_player_wait`; không đổi prefab, uuid, tên hàm nào | e2e client thật trên bản build này: không còn lỗi trang ở sảnh |

Build: worktree `H:\client-chan` (nhánh `chan/client` trên `b17ca14b`), `library/` chép từ `H:\client-sr27` (cùng commit), `tools/build-web.ps1`
— 2.108 s (máy bận chạy test cùng lúc); nhật ký builder: 1 dòng "Get Serialized JSON … failed" có sẵn; editor ghi lại `cards.plist.meta` của Xì
Hoàng Gia lúc nhập — trả về bằng `git checkout --`, không commit (lỗi có sẵn 4). Bản build: `H:\client-chan\build\web-mobile`.

- **Phát hành (lead, 2026-11-07):** chủ dự án "Gộp + deploy + vá #30".
  - Commit ghi số `0ce11ce6` (rỗng) trên `bbb8ecf1` (worktree `H:\client-sr27`, nhánh `release/chan-30`).
  - Build 1.044 s, `build-info.json`: `0ce11ce6`, `dirty: false`. Nhật ký builder: 0 `cc.SpriteAtlas is invalid`, 0 "Get Serialized JSON"; chỉ các cảnh báo vòng tham chiếu có sẵn. Editor ghi lại `cards.plist.meta` — trả về bằng `git checkout --`, không commit.
  - `tools/vps.sh client … --without-staging --by owner`: 7 object mới.
  - Trên `https://varder4.online`, trùng sha256 với bản build: `cc30-chan-7992/index.b3652.js` (`736fb4d8…`), `cc30-chan-7992/config.b3652.json` (`2b62049b…`); bundle Kỳ Lân, Xì Hoàng Gia không đổi.
  - Công tắc 408 vẫn ĐÓNG: chủ thử theo `docs/HUONG-DAN-THU-CHAN.md` rồi mới mở.

## Sảnh — vá client #31: game cc30 mở bằng token sảnh vừa gia hạn (2026-11-07, bản vá `c737416d` trên nhánh `banca/token` (từ `0ce11ce6`, bản đang phục vụ — vá #30); chủ dự án duyệt qua lead; lead thêm commit ghi số: nhánh `release/banca-31` = `649baf6c` — phát hành 2026-11-07: `8d62bcb6524e17dc → 043f1ed5e0cd8cfd`; client `main` tua tới `649baf6c`)

Lỗi thấy trên prod sau đợt deploy Bắn Cá (lead, 2026-11-07): trang để mở nhiều giờ, sau deploy socket cc30 nối lại bằng token sảnh đã hết hạn và bị
từ chối mãi (Chrome: "HTTP Authentication failed"); mở Bắn Cá thì bị đưa về sảnh tới khi nạp lại trang. Nguồn: game cc30 lấy token sảnh từ
`localStorage` lúc mở — `connectNetwork.getToken` (game socket.io, `cc-common/…/r000/connectNetwork.ts:19-28`), `gfMainController.initToken` (cá,
`cc-common/…/r044/gfMainController.ts:59-97`) — còn sảnh chỉ gia hạn token khi một lời gọi HTTP của chính nó lỗi (`GameHTTPNetwork.sendGET`
`status 500` ⇒ `refreshToken`). Token sống 15 phút (`LoginPolicy.AccessTokenLifetime`). Kỹ thuật, người chơi không thấy khác.

| # | Commit | Tệp | Thay đổi | Lý do | Kiểm |
|---|---|---|---|---|---|
| 1 | `c737416d` | `assets/lobby/_restored_scripts/r002/LobbyViewController.ts` (`renewTokenFirst31` cấp module; đầu `playGame`, `backToPlayGame`) | Game có `bundleName` bắt đầu `cc30-` (20 game: cá, Chắn, Cờ Úp, Keno, slot cc30…): gọi `GameHTTPNetwork.refreshToken` (`?command=refreshToken`: ghi `localStorage.user_token` + `serverAccessToken`, không xoay refresh token) rồi mới chạy hàm cũ; không có trả lời sau 3 s thì mở như cũ; một cú bấm lúc đang chờ là cùng cú bấm; không có refresh token (chưa đăng nhập) thì như cũ | Game đọc token mới; socket cc30 đang nối lại bằng token chết bị thay khi game mở (`initSocket` gặp token khác ⇒ `closeAndCleanUp` + kết nối mới, `game-network.ts:712-750`) | e2e client thật (dưới) |

Build: worktree `H:\client-banca` (nhánh `banca/token` trên `0ce11ce6`), `tools/build-web.ps1` — 1.987 s (nhập lại toàn bộ `library/`),
`build-info.json`: `c737416d`, `dirty: false`; nhật ký builder 0 "Get Serialized JSON"; editor ghi lại `cards.plist.meta` của Xì Hoàng Gia — trả
về bằng `git checkout --`, không commit. Bản build có vá: `assets/lobby/index.7eaf4.js` chứa `indexOf("cc30-")` và chờ `3e3`.

Kiểm bằng client thật trên máy này (`e2e/banca-token-local.mjs` + `e2e/banca-token-flow.mjs`: DB riêng trên cụm test, API, game host, worker,
site HTTPS như Caddy; trang **không bao giờ nạp lại**):
- **Bản vá — PASS 20/20:** đăng ký → mở Chắn (vào bàn) → về sảnh → mọi token truy cập của người chơi hết hạn (`identity.access_token.expires_at`
  về quá khứ, như 15 phút) + **khởi động lại game host** → sảnh gia hạn, Chắn vào lại (`client-join-game-result`) → về sảnh → token hết hạn lần
  nữa → sảnh gia hạn, Bắn Cá đăng nhập sảnh cá (1001, không bị đá 3000) → vào phòng 1 (2002). Socket cc30 cũ nối lại bằng token chết bị từ
  chối ("HTTP Authentication failed" — đúng triệu chứng prod) chỉ tới lúc Chắn mở bằng token mới; trang không lỗi gì khác.
- **Đối chứng 1 — bản chưa vá** (`H:\client-chan\build\web-mobile`, bản #30): bước "Chắn vào lại sau khi token hết hạn + khởi động lại host"
  HỎNG (không gia hạn, không vào bàn trong 120 s). Bước Bắn Cá không đo được trên bản build cục bộ đó: bundle cá thiếu tệp (404) — lỗi riêng
  của bản build cục bộ ấy.
- **Đối chứng 2 — bản vá, mọi lời gia hạn bị huỷ** (`E2E_BLOCK_RENEWAL=1`): bước 1 (token còn mới) vẫn vào Chắn qua đường dự phòng (hai lần
  `playGame` cách nhau đúng 3,0 s); Chắn vào lại sau khi hết hạn HỎNG; Bắn Cá mở socket bằng token chết, không có 1001 — HỎNG. Một lượt đối
  chứng 2 khác hỏng ngay bước 1 với popup "Bạn đã mất kết nối" (không mở socket); lượt lặp lại thì đạt — chưa giải thích, chỉ thấy khi gia hạn
  bị huỷ (mọi lượt chạy bản vá bình thường — hơn mười lượt — đạt bước đó).

Phát hành: lead (build lại trên `main` của repo client, `tools/vps.sh client … --without-staging --by owner`).

- **Phát hành (lead, 2026-11-07):** chủ dự án "Làm vá client" (lead build + phát hành).
  - Commit ghi số `649baf6c` (rỗng) trên `c737416d` (worktree `H:\client-sr27`, nhánh `release/banca-31`).
  - Build 1.595 s, `build-info.json`: `649baf6c`, `dirty: false`; 0 `cc.SpriteAtlas is invalid`, 0 "Get Serialized JSON". Editor ghi lại `cards.plist.meta` — trả về bằng `git checkout --`, không commit.
  - `tools/vps.sh client … --without-staging --by owner`: 7 object mới.
  - Trên `https://varder4.online`, `assets/lobby/index.7eaf4.js` (chứa bản vá) trùng sha256 với bản build (`adacfe75…`); bundle Chắn, Kỳ Lân không đổi.
  - Kiểm trên prod (Chrome, `leadqa01`, client mới): mở Keno ⇒ client gọi `/id?command=refreshToken` trước, Keno mở bình thường, không lỗi trang.

## Bắn Cá — vá client #32: cá, Rồng, Thiềm Thừ được vẽ ngay khi vào phòng (2026-11-07, bản vá `e2179fb2` trên nhánh `banca/fish-visible` (từ `649baf6c`, bản đang phục vụ — vá #31); chủ dự án duyệt "Điều tra + vá" qua lead)

Lỗi lead thấy trên prod (07/11, `docs/THIET-KE-BAN-CA.md` §18): 15–20 s đầu vào phòng không thấy cá, dù máy chủ gửi đủ. **Nguyên nhân:**
material của cá trỏ (theo uuid) tới effect mà dự án client dựng lại **không có**: `colorMask_spine.mtl` → effect `bc0b21ee-…`,
`colorMask_sprite.mtl` → `9fef6169-…` (cả bản `webp_*`). Material mất effect thì không có pass nào ⇒ renderer không vẽ gì. Đo trong trang
(bản #31, `e2e/banca-token-flow.mjs` bước 5 + bộ dò): cá dựng ngay, đúng chỗ, đục 255, có Spine/texture, đúng lớp camera; `customMaterial`
= `colorMask_spine`, `effect: null`, `passes: 0` — còn vầng sáng (`Aura`, vật liệu mặc định) thì `passes: 1`. Cá thường, cá xoáy **không bao
giờ** được vẽ; thứ hiện ra sau vài chục giây là **Cá Đầu Đàn** (`LeaderFish1993.prefab` dùng vật liệu mặc định) và các hiệu ứng (vầng sáng,
nổ) — nên trên prod trông như "15–20 s đầu trống". Cùng lỗi, cùng game: **Rồng** (`Dragon1993`) và **Thiềm Thừ** (`GoldenFrog1993`) dùng
`brightness_spine`; popup hũ Thiềm Thừ (icon, chữ tiền) và hệ số súng cóc (`HeSo`) dùng `brightness_contrast_sprite`; rơi vật phẩm
(`ItemDrop1993`), cutscene thắng sự kiện (`CutsceneWinEvent1993`), khay sự kiện (26 Spine trong `PersisNodeContainer`) dùng
`webp_builtin_spine` — tất cả chưa từng hiện.

Quét toàn client (105 material, đối chiếu effect của dự án ở `649baf6c` và effect của engine 3.6.3): trước vá 41 material trỏ 21 effect
không có; 10 material mà prefab/scene của Bắn Cá dùng (52 prefab + scene) nằm trong số đó. Vá này dựng lại đủ 6 effect của chúng ⇒ cả 10
có effect; còn 31 material / 15 effect — xem "Còn lại" dưới.

| # | Commit | Tệp (`assets/cc-common/cc30-fishbase/Material/`) | Thay đổi | Lý do | Kiểm |
|---|---|---|---|---|---|
| 1 | `e2179fb2` | `colorMask-spine.effect` + `.meta` (uuid `bc0b21ee-70c6-4d37-b6da-6e9e6ac482d8`) | effect mới: `builtin-spine` 3.6.3 + khối WebP | `colorMask_spine.mtl`, `webp_colorMask_spine.mtl`: cá Spine (`SpineFish1993`, `VortexFish1993` → `mainSpine`) | e2e (dưới) |
| 2 | `e2179fb2` | `colorMask-sprite.effect` + `.meta` (`9fef6169-394d-4096-b3cd-2b516a8f68ba`) | `builtin-sprite` + khối WebP | `colorMask_sprite.mtl`, `webp_colorMask_sprite.mtl`: cá sprite (`SpriteFish1993` → `mainFish`) | e2e |
| 3 | `e2179fb2` | `brightness-spine.effect` + `.meta` (`30ca4750-8523-4fd2-aa3f-ab92049dc901`) | `builtin-spine` + độ sáng gốc (bỏ nhân trước alpha, `+ brightness`, nhân lại) + khối WebP | `brightness_spine.mtl`, `webp_brightness_spine.mtl`: Rồng, Thiềm Thừ (không script nào đổi `brightness` của hai Spine này ⇒ vẽ y như `builtin-spine`) | e2e: số material có pass; nhìn trên prod |
| 4 | `e2179fb2` | `brightness-contrast-sprite.effect` + `.meta` (`576a9f9d-3162-42e7-9a92-045c2b0d8785`) | `builtin-sprite` + `(rgb − 0,5)·contrast + 0,5 + brightness` + khối WebP | `brightness_contrast_sprite.mtl` (+ `webp_`): popup hũ Thiềm Thừ (`GoldenFrogJackpotPopup1993.updateBrightness`: 1 → 0, loé trắng rồi tắt), hệ số súng cóc (`CoinLabelFrogGun1993`: 0,3) | nhìn trên prod |
| 5 | `e2179fb2` | `WebP/Spine/webp-builtin-spine.effect` + `.meta` (`702c987e-ba0f-4683-b39f-c2420da44ca7`) | `builtin-spine` + khối WebP | `webp_builtin_spine.mtl`: rơi vật phẩm, cutscene thắng sự kiện, khay sự kiện | nhìn trên prod |
| 6 | `e2179fb2` | `WebP/Sprite/webp-builtin-sprite.effect` + `.meta` (`009967f5-283c-4df2-8544-b330b4b77ec2`) | `builtin-sprite` + khối WebP | `webp_builtin_sprite.mtl`: không renderer nào dùng; `MaterialPlatformUpdate` (`g1993`) đặt `isNative` lên nó | — |

- **Logic lấy từ đâu:** effect gốc của chính nhà cung cấp trong một bản dịch ngược Cocos **2.x** của cùng game cá trên máy này
  (`H:\go88_reverse\assets\ktf1999_BanCa\materials\`: `colorMask_sprite`, `brightness_contrast_spine`, `webp_builtin_2d_spine`) — chuyển sang
  cú pháp 3.6.3 (uniform trong khối, `cc_spriteTexture`, `TWO_COLORED`, `USE_LOCAL`), phần khung lấy nguyên từ `builtin-spine`/`builtin-sprite`
  của engine. colorMask = texture × màu đỉnh (màu đỏ khi trúng đạn của `gfBaseFish.HIT_COLOR`). Khối WebP: `IS_WEBP_TEXTURE` bỏ nhân trước
  alpha **chỉ khi** `isNative > 0` (native nhận WebP đã nhân trước); `MaterialPlatformUpdate` đặt 0 trên web ⇒ trên web không đổi gì. colorMask
  2.x còn uniform `color_mask` (xám + nhân màu) — không script nào của client này đặt ⇒ bỏ.
- **Không đổi gì có sẵn:** không uuid, prefab, script, tên thuộc tính nào; chỉ thêm 12 tệp (6 effect + 6 `.meta` theo đúng uuid material đang
  trỏ). Tên effect theo đường dẫn (`../cc-common/cc30-fishbase/Material/colorMask-spine`…), không trùng.

Build: worktree `H:\client-banca`, `tools/build-web.ps1` — 980 s, `build-info.json`: `e2179fb2`, `dirty: false`; editor nhập 6 effect
vào `library/` (mỗi effect 1 pass, GLSL 1/3/4), không viết lại `.meta` nào; ghi lại `cards.plist.meta` của Xì Hoàng Gia — trả về bằng
`git checkout --`, không commit. Bản build: `assets/cc-common/config.2d04c.json` liệt kê đủ 6 uuid effect, gói import `08d3f8de0` chứa
`colorMask-spine`; nhật ký builder 0 lỗi, 0 "Get Serialized JSON", 0 `cc.SpriteAtlas is invalid`.

Kiểm bằng client thật trên máy này (`e2e/banca-token-local.mjs` với `E2E_FLOW=banca-fish-flow.mjs`: DB riêng trên cụm test, backend `main`
`d8af6ad`, site HTTPS như Caddy; Chrome headless swiftshader). Cách đo "được vẽ": cảnh tạm dừng (vẫn vẽ mỗi khung), thiết bị đồ hoạ đếm số
tam giác của khung khi renderer của cá bật rồi tắt — hiệu là thứ cá vẽ; ở 3 s và 5 s chụp thêm hai ảnh (có cá / không cá) và đếm điểm ảnh khác.
- **PASS 23/23.** Người A đăng ký, vào phòng 1 một mình ⇒ bàn mới (desk 1 mở 89 ms trước phiên của A). Lần đo đầu, **0,25 s** sau 2002:
  client giữ 31 cá, 22 trong màn (đúng số lead đo trên prod), 31/31 renderer có material có pass (`colorMask_spine`, `colorMask_sprite`), cá
  vẽ **1.386 tam giác**; mọi lần đo sau (tới 5 s) cũng vẽ; ảnh 3 s / 5 s: 76.662 / 69.271 điểm ảnh khác giữa có cá và không cá.
- Người B vào phòng 1 sau 20 s ⇒ ngồi ghế 1 của desk 1, **bàn đã chạy 33,7 s**. Lần đo đầu, **0,26 s** sau 2002: 40 cá, 40/40 renderer có
  pass, cá vẽ **1.827 tam giác**; ảnh 3 s / 5 s: 88.545 / 90.455 điểm ảnh. Hai trang không lỗi nào.
- Headless swiftshader giờ vẽ cá: trước vá nó cũng không vẽ — không phải do swiftshader như ghi chú cũ của `e2e/banca-token-flow.mjs`.

Đối chứng — bản #31 (trước vá, cùng máy, cùng backend cục bộ, cùng cách vào phòng; đo bằng bộ dò trong trang, không bằng
`banca-fish-flow.mjs` — không build lại #31 chỉ để chạy đối chứng, theo quy tắc chi phí test của chủ dự án): 55 cá dựng ngay, đúng chỗ, đục;
renderer `mainSpine` có `customMaterial` = `colorMask_spine` với `effect: null`, `passes: 0` (vầng sáng `Aura`, vật liệu mặc định: `passes: 1`);
ảnh 0–4 s không có con cá nào.

**Còn lại (ngoài #32 — báo lead, chưa sửa):** 29 material của 5 game cc30 khác trỏ effect không có trong dự án — **Na Tra** (421, đang LIVE):
`HSV_sprite.mtl` (effect `b0e039eb-…`), dùng ở 35 chỗ (hiệu ứng ký hiệu K, popup cược thêm, cutscene thắng hũ / thắng lớn, mini game, lịch sử)
⇒ các phần đó không hiện trên prod; momotaro 9812 (6), xmas-bag 9780 (12), frankenstein 9765 (7), gallop 9756 (3) — chưa phát hành. Bản dịch
ngược go88 có effect gốc của nhiều game cùng nhà cung cấp — nguồn để dựng lại khi làm các game đó. Hai material Bắn Cá không ai dùng
(`spine_alpha_spr`, `jpgTransparent_splitAlpha`) để nguyên.

Phát hành: lead (build lại trên `main` của repo client, `tools/vps.sh client … --without-staging --by owner`), sau khi chủ dự án đồng ý.

- **Phát hành (lead, 2026-11-07):** chủ dự án "Phát hành + thử".
  - Commit ghi số `b903f6eb` (rỗng) trên `e2179fb2` (worktree `H:\client-sr27`, nhánh `release/banca-32`); client `main` tua tới `b903f6eb`.
  - Build 1.490 s, `build-info.json`: `b903f6eb`, `dirty: false`; 0 `cc.SpriteAtlas is invalid`, 0 "Get Serialized JSON". Editor ghi lại `cards.plist.meta` — trả về bằng `git checkout --`, không commit.
  - `tools/vps.sh client … --without-staging --by owner`: 10 object mới; phát hành `043f1ed5e0cd8cfd → 58031324780b5639`.
  - Trên `https://varder4.online`, `assets/cc-common/config.2d04c.json` và `index.2d04c.js` trùng sha256 với bản build.
  - Kiểm trên prod (Chrome, `leadqa01`, client mới): vào phòng 1 ⇒ ~2 s sau đã thấy cá bơi kín màn (cá thường, sứa, đàn cá) và nền đại dương (trước vá: nền đá trống, 15–20 s không thấy cá); Thoát ⇒ phiên đóng, tiền về đủ ví.

## Na Tra — vá client #33: lửa và hiệu ứng đổi màu được vẽ (2026-11-08, bản vá `b5178747` trên nhánh `slots/effects` (từ `b903f6eb`, bản đang phục vụ — vá #32); chủ dự án duyệt qua lead)

**Lỗi** (làn Bắn Cá thấy khi làm #32, lead giao cho làn slot cc30): `HSV_sprite.mtl` của Na Tra (`assets/cc30-natra-9929/data/materials/`) trỏ effect
`b0e039eb-7c13-4952-8fab-821801bd95de` mà dự án client dựng lại **không có**. Material mất effect thì không có pass nào ⇒ mọi sprite đeo nó không
bao giờ được vẽ. Na Tra đang LIVE ⇒ trên prod các phần này chưa từng hiện. 35 chỗ dùng (uuid material `5eb25688-…`):
- `g9929L.scene` (8), bảng cược thêm `ExtraBetPopupPrefab` (8), mini game Thiên Kiếp `MiniGame` (9);
- cutscene nổ hũ `JackpotWin` (2: lửa trước, lửa sau theo màu tầng hũ), thắng lớn `WinEffect` (1);
- lịch sử `MiniItemHistory9929` (1), Luyện Công `A0`–`A2` + `TopupRespinSymbol9929` (4), lửa vòng miễn phí `UI_FreeG_Fire` (1), va chạm ký hiệu
  K `Impact_Symbol_K` (1).

| # | Commit | Tệp | Thay đổi | Lý do | Kiểm |
|---|---|---|---|---|---|
| 1 | `b5178747` | `assets/cc30-natra-9929/data/materials/HSV-sprite.effect` + `.meta` (uuid `b0e039eb-7c13-4952-8fab-821801bd95de`) | effect mới: `builtin-sprite` 3.6.3 + phép đổi màu HSV gốc | `HSV_sprite.mtl` (35 chỗ dùng) | e2e (dưới) |

- **Logic lấy từ đâu:** effect gốc Cocos **2.x** của chính nhà cung cấp, `9710_hue_color` (`H:\go88_reverse\assets\_shared\materials\
  9710_hue_color_af178761.effect`, game `g9710_SoccerBeast`) — cùng tên uniform `vHSV`: sắc độ + `x` (một vòng là 1, quá 1 thì quấn), bão hoà × `y`,
  độ sáng × `z`; hai hàm đổi rgb↔hsv chép nguyên. Na Tra đặt `vHSV` qua `SpriteMaterial9929` (`setProperty("vHSV", Vec4)`, `w` bỏ qua) theo tầng
  hũ: `JackpotWin9929` (GRAND `(1,45; 3,95; 1,8)`, MAJOR `(1,2; 3; 1,8)`, MINOR `(0,7; 2,9; 2,5)`, MINI `(0,95; 4,5; 2)`), `WinEffect9929`,
  `MiniTable9929`, `TableEffectMgr9929`; mặc định `(1, 1, 1)` giữ nguyên màu. Khung (`sprite-vs`, `cc_spriteTexture`,
  `CCSampleWithAlphaSeparated`, `IS_GRAY`, `ALPHA_TEST`) lấy nguyên từ `builtin-sprite` của engine, như #32.
- **Không đổi gì có sẵn:** chỉ thêm 2 tệp (effect + `.meta` đúng uuid material đang trỏ); không uuid, prefab, script, tên thuộc tính nào đổi.

Build: worktree `H:\client-cc30slot` (nhánh `slots/effects`), `tools/build-web.ps1` — 1.353 s (nhập lại toàn bộ `library/`), `build-info.json`: `ac1e2863`
(bản vá trước khi chuyển sang gốc `b903f6eb` — cùng cây: `b903f6eb` là commit ghi số, không đổi tệp nào), `dirty: false`. Bản build:
`assets/cc30-natra-9929/config.25c97.json` có `data/materials/HSV-sprite` kiểu `cc.EffectAsset` (uuid nén `b04DnrfB…`), gói import `01d455b5f` chứa
GLSL đã biên dịch (`vHSV`, `rgb2hsv`). Nhật ký builder: 2 dòng "Get Serialized JSON of {asset(url)} failed" trong nhóm JSON material cá
(`cc30-fishbase`, lần nhập đầu; bản build phát hành #32 của lead, thư viện đã nhập, có 0), không dòng nào về Na Tra. Editor ghi lại
`cards.plist.meta` của Xì Hoàng Gia — trả về bằng `git checkout --`, không commit.

Kiểm bằng client thật trên máy này (`e2e/natra-local.mjs` với `E2E_HSV=1` và `E2E_CLIENT_ROOT=<bản build>`: DB riêng trên cụm test, backend `main`
`d8af6ad`, site HTTPS như Caddy, Chrome headless swiftshader). Cách đo như #32: ở mỗi chỗ có sprite đeo `HSV_sprite`, cảnh tạm dừng (vẫn vẽ mỗi
khung), thiết bị đồ hoạ đếm tam giác của khung khi các sprite đó bật rồi tắt — hiệu là thứ chúng vẽ; thêm ảnh có / không. Ba chỗ: bảng cược
thêm (mở như client mở lúc vào game, `Director9929.ts:49`), bảng Thiên Kiếp (lệnh admin Thiên Kiếp + Lam Hỏa), bảng nổ hũ Lam Hỏa.

- **Bản vá: PASS 137/137**, `reconcile` sạch:
  - bảng cược thêm: 8 sprite đeo `HSV_sprite` (`Red_00`), 8 có pass, thêm **16 tam giác**, ảnh bật/tắt khác 9.170 điểm ảnh;
  - bảng Thiên Kiếp: 6 (`Fire_00`, `Red_00`), 6 có pass, **16 tam giác**, 14.898 điểm ảnh;
  - bảng nổ hũ Lam Hỏa: 10 (`VFX_UI_Jackpot_Fire_Back` / `Front`, `Shield`, `Fire_00`, `Red_00`), 10 có pass, **24 tam giác**, 38.349 điểm
    ảnh — ngọn lửa xanh Lam Hỏa quanh Na Tra hiện ra (trước vá không có).

- **Đối chứng — bản #32** (`H:\client-banca`, build `e2179fb2`: cùng gốc, chưa có vá này; cùng flow, cùng backend): 6 bước #33 **ĐỎ** — bảng cược
  thêm 8 sprite đeo `HSV_sprite`, 0 có pass, 0 tam giác; bảng Thiên Kiếp 6 / 0 / 0; bảng nổ hũ 10 / 0 / 0 (`VFX_UI_Jackpot_Fire_Back`,
  `VFX_UI_Jackpot_Fire_Front`, `Shield`, `Fire_00`, `Red_00`).
- Hai flow (`natra-flow.mjs`, `ongdo-flow.mjs`): bước Auto thua chờ hết phút rồi mở lại trang khi ô nhập còn khoá — trang Auto thua đọc một dòng
  mỗi game lúc mở và sau mỗi lần lưu, giới hạn 60 yêu cầu/phút/địa chỉ của trang admin (nâng lên 1.200 ngày 11/12/2026) trả 429 cho phần còn lại của phút (đối chứng trên đã
  vướng đúng chỗ đó).

**Còn lại (ngoài #33 — báo lead, chưa sửa):** 4 bundle cc30 chưa phát hành có 27 material trỏ 13 effect không có:
- Frankenstein 9765: `4c03be52-…` (6 material: ảnh JPG + mặt nạ alpha riêng — nền, nạp, tổng thắng, chuyển cảnh, thắng lớn, nhân vật hũ) và
  `9a3ff22d-…` (đèn pin, 1);
- Gallop 9756: `e08e100c-…` (3, JPG + mặt nạ);
- Momotaro 9812: 6 effect, mỗi effect 1 material — bốn JPG + mặt nạ (`c6bb2669` chuyển cảnh hũ, `7af04a64` nền, `1000a462` hũ, `4ae22ced` tổng
  thắng), `05dac449` thắng lớn (ảnh gốc + mặt nạ), `1b32cb55` ánh sáng thắng lớn (ảnh nhiễu);
- Xmas Bag 9780: `ccf86e34-…` (10, JPG + mặt nạ), `3cee06de-…` (quét sáng thắng lớn, nhiều tham số), `be29d5a6-…` (khung hũ, dải màu).

`go88_reverse` không có bốn game này; chỉ họ "JPG + mặt nạ" có bản gốc gần (`g9710_SoccerBeast/materials/JPG_Atlas_*.effect`,
`g9831_*_Shader_*.effect`, cùng tên `JPG_Texture` / `JPG_Mask_Texture`); quét sáng, dải màu, đèn pin không có. Bốn game chưa có backend ⇒ chưa
chứng minh được trên client thật như Na Tra. Đề xuất: làn của từng game dựng effect của game đó cùng lúc làm backend.

Phát hành: lead (dựng lại lên `main` của repo client khi main có #32, `tools/vps.sh client … --without-staging --by owner`), sau khi chủ dự án đồng ý.
- **Đã phát hành 2026-11-11** (chủ dự án: "deploy luôn"; lệnh do chủ dự án chạy vì chế độ tự động chặn agent): client `main` tua
  `9e3fcf69 → b5178747`; build sạch trên `main` (`build-info.json`: `b5178747`, `dirty: false`, 1.416 s), nhật ký builder 0 dòng lỗi;
  release `772ee308d4b75ebc → e0629911ffa371cd`, 12 object mới. Trên site thật: `config.25c97.json` của Na Tra và gói shader
  `01d455b5f` trùng sha256 bản build. Chưa xem bằng mắt trên client thật.
- **Bẫy phát hành:** chạy `bash` từ cmd là bash của WSL (`C:\Windows\System32\bash.exe`, không có `python`) ⇒ dùng Git Bash
  (`"C:\Program Files\Git\bin\bash.exe" tools/vps.sh client …`).

## Slot lớn — vá client #34: bốn slot lớn hiện đúng điều server gửi (P1–P7) (2026-11-08, bản vá `9466a707` + `3ca5063a` trên nhánh `bigslot/client-2` (từ `b903f6eb`, bản đang phục vụ — vá #32); chủ dự án duyệt §19 "duyệt theo đề xuất")

Chủ dự án "vá luôn client" (2026-11-08), duyệt `THIET-KE-SLOT-LON.md` §19.4 (P1–P7 trong một vá; P8 không làm). Các tật đã ghi ở
`HOP-DONG-SLOT-LON.md` §12.11, §13.10, §14 khi làm từng bản; server không đổi gì vì vá này. **Người chơi thấy khác:**
- **P1 (cả 4):** vào game (hay tải lại trang) rồi chọn mức thì thấy ngay số lượt miễn phí còn treo ở mức đó, đúng dòng đã chơi. Trước: 1300 tới khi mức còn 0
  (`initUI`) và `showMain` đặt lại số đếm ⇒ không thấy lượt treo; lượt quay đầu ở mức đó (server vẫn cho miễn phí) hiện FREE như vừa trúng, còn đúng 1 lượt thì
  lượt đó trôi lặng lẽ (`HOP-DONG-SLOT-LON.md` §14 mục 3, 9; §13.10 mục 1; §12.11 mục 1).
- **P2 (Thủy Cung, Avenger, Hải Tặc):** lượt trúng lượt miễn phí hiện tiền dòng / thắng lớn / nổ hũ của chính nó trước, rồi mới tới màn FREE. Trước: nhảy thẳng sang FREE.
- **P3 (Thủy Cung, Avenger, Hải Tặc):** lượt vừa có vòng thưởng vừa nổ hũ / thắng lớn / trúng lượt miễn phí: hết vòng thưởng thì hiện màn đó. Trước: mất.
- **P4 (Thủy Cung, Avenger, Hải Tặc):** vòng thưởng đã chơi không chạy lại khi lượt sau bị từ chối (hay sau đăng nhập lại).
- **P5 (Thủy Cung):** đang quay miễn phí mà trúng thêm đúng 1 lượt thì số lượt không tụt 1 (số là số server gửi).
- **P6 (Thần Tài, Hải Tặc):** X2 bị từ chối thì hiện lời của server (trước: lời chỉ hiện khi **không** có lời). Thần Tài: nút X (hay bấm ra ngoài) là "Dừng" — tiền
  đang giữ về ví ngay (1309), không đợi lượt quay kế. Hải Tặc: tiền thắng / tiền X2 hiện ngay sau mỗi lần lật, không chờ "Tiếp".
- **P7 (Hải Tặc):** vào lại giữa chuỗi miễn phí thấy đúng bộ ký hiệu miễn phí (nền 4); lượt trúng chuỗi kèm vòng thưởng cũng sang bộ đó sau vòng; một ô vòng thưởng
  bấm hai lần chỉ mở một lần; X2 thắng lần thứ 3 thì không còn nút "Tiếp" (server trả tiền ở lần đó, HT10); ảnh luật đổi lại số dòng 1↔2 và 22↔23 (HT18).

| # | Vá | Tệp (`assets/…/_restored_scripts/r000/`) | Thay đổi | Lý do |
|---|---|---|---|---|
| 1 | P1 | `slot_thantai/…/ASFullScreenGameView.ts:190`, `:473` (`showMain`), `:626` (`receiveData`), `:783` (`handleMessage`, 1300) | thêm `freeSpinsByBet` (`{fs, ls}` theo mức): 1300 ghi mọi mức, mỗi lượt ghi mức của nó (trừ chơi thử); `showMain` hiện lượt treo của mức vừa chọn | 1300 tới trước khi chọn mức |
| 2 | P6 | `slot_thantai/…/ASX2View.ts:107` (`onLoad`), `:143` (`x2GameResponse`) | `onCancel = stop` (1309, rồi bảng tổng như "Dừng"); `null != t.mgs && "" !== t.mgs`, lời gắn với `this.main` | X không trả tiền; điều kiện lời bị đảo; `this.node` (`x2_node`) không có `UIOpacity` — `NotiView.showMessage` đọc `node.getComponent(UIOpacity).opacity` (`NotiView.ts:53`) ⇒ ném lỗi, lời không hiện, `hide()` sau đó không chạy; `main` (nút `root`) là nút `CommonPopup` tự đọc (`CommonPopup.ts:106`) |
| 3 | P1–P5 | `slot_thuycung/…/MIBFullScreenGameView.ts:214`, `:251` (`forceMachineStop`), `:284` (`finishedBonus`), `:410` (`onMachineStopped`), `:445` (`showFreeSpinsWon`, mới), `:559` (`showMain`), `:696` (`receiveData`), `:858` (`handleMessage`) | như #1; P2: `wonFreeSpins > 0` ⇒ `moneyExchange > 0 ? showResult(showFreeSpinsWon) : showFreeSpinsWon()`; P3: hết vòng ⇒ nổ hũ / ≥ 100 × mức ⇒ `showResult` rồi FREE; P4: `miniGameDict = null` khi vòng xong và khi máy dừng ép; P5: `currentFreeSpin = l` (số server) | §14.5, §14.7–§14.9 |
| 4 | P1–P4 | `slot_avenger/…/DiabloFullScreenGameView.ts:205`, `:223`, `:255`, `:365`, `:387` (`showFreeSpinsWon`, `showWaitingFreeSpins`, mới), `:480`, `:604`, `:756` | như #3 (không P5: Avenger đếm đúng) | §13.10 |
| 5 | P1–P4, P7 | `slot_haitac/…/BigCityFullScreenGameView.ts:240`, `:274`, `:298`, `:406`, `:422` (`showFreeSpinsWon`, `showWaitingFreeSpins` — sang bộ miễn phí: nền, khung, nhạc), `:539`, `:675`, `:862` | như #3; lượt treo và lượt trúng chuỗi hiện trên bộ miễn phí | §12.11.1–4 |
| 6 | P7 | `slot_haitac/…/BigCityBonusView.ts:91`, `:102`, `:158` | `openedCells`: ô đã mở không mở nữa; xoá khi vòng mới bắt đầu | bấm hai lần đếm hai vật |
| 7 | P6, P7 | `slot_haitac/…/BigCityX2View.ts:27` (`X2_MOST_WINS = 3`, đặt trên `@ccclass`), `:111`, `:129`, `:158` | điều kiện lời và `this.main` như #2; nhãn tiền cập nhật mỗi lần lật; đếm lần thắng, lần thứ 3 ẩn "Tiếp" | như #2; nhãn trạng thái 2 chỉ đổi sau "Tiếp" (§12.11 mục 7); trần X2 HT10 (`haitac_bangthuong_5.png`). Hải Tặc không có nút X (chỉ "Dừng") |
| 8 | P7 | `slot_haitac/res/…/haitac_bangthuong/haitac_bangthuong_1_1.png` | đổi chỗ hai ô số (28,286–48,305 ↔ 28,308–48,327; 602,378–626,396 ↔ 602,402–626,420) | ảnh luật ghi lệch dòng 1↔2, 22↔23 so với bảng dòng client dùng (HT18) |

- **Không đổi gì có sẵn:** không uuid, prefab, tên thuộc tính, tên hàm prefab gọi. Hàm mới (`showFreeSpinsWon`, `showWaitingFreeSpins`) chỉ mã gọi; thuộc tính mới
  (`freeSpinsByBet`, `openedCells`, `wins`) không `@property`. `const` của Hải Tặc đặt **trên** `@ccclass` (đặt giữa decorator và lớp là lỗi cú pháp).
- **Kiểm cú pháp** trước build: `typescript.transpileModule` cho 7 tệp — 0 lỗi.

Build: worktree `H:\client-bigslot` (nhánh `bigslot/client-2` trên `b903f6eb`), `tools/build-web.ps1` — 1.957 s (bản đầu `9466a707`: 2.267 s, máy bận), `build-info.json`:
`3ca5063a`, `dirty: false`; nhật ký builder 0 dòng lỗi, 0 "Get Serialized JSON", 0 `cc.SpriteAtlas is invalid`. Editor ghi lại `cards.plist.meta` của Xì Hoàng Gia
— trả về bằng `git checkout --`, không commit. Bản build: `H:\client-bigslot\build\web-mobile`.

Kiểm bằng client thật trên máy này: `e2e/bigslot-local.mjs` (DB riêng `bigslot_e2e` trên cụm test, ba host của nhánh `game/bigslot-2`, site HTTPS như Caddy,
Chrome headless) chạy `e2e/bigslot-flow.mjs` từng game. Người chơi đăng ký như client, vào game từ sảnh, chờ màn đầu của client (1 s sau `initUI`) rồi mới chọn
mức như người. Lệnh ép lưới (`game.slot_force`) dựng từng kịch bản; thứ client hiện đọc ở chính component của nó, tiền ở DB.
- **Bản vá (`3ca5063a`), lượt cuối:** Thần Tài **45/45**, Avenger **49/49**, Hải Tặc **61/61**, Thủy Cung Thủy Cung trọn **40/40** ở lượt trên `9466a707` (mã Thủy Cung y hệt `3ca5063a`: commit thứ hai chỉ chạm X2 của Thần Tài và Hải Tặc); trên `3ca5063a`, mỗi bước của Thủy Cung xanh ở ít nhất một trong ba lượt. Ba lượt đó đỏ một bước mỗi lượt: một là màn nổ hũ chờ chạm (sửa luồng); hai lượt kia là lúc cụm test dùng chung không trả lời (host ghi tới 582 lần đọc DB thất bại ở mọi game, socket 503); **0 lỗi trang**, 0 lỗi HTTP ≥ 500 ở cả 4.
  - P1: chọn mức ⇒ bàn quay hiện ngay số lượt treo (3 · 1 · 10 · 8), Hải Tặc trên nền miễn phí (P7).
  - P2: `receiveData → showResult → showFreeSpinsWon` (Thủy Cung, Avenger, Hải Tặc).
  - P3: `finishedBonus → showResult`, cờ nổ hũ.
  - P4: công tắc tắt, lượt bị từ chối ⇒ không vòng thưởng nào chạy lại.
  - P5: Thủy Cung trúng thêm đúng 1 lượt ⇒ số giữ 1 = DB.
  - P6:
    - X2 mở bằng nút, công tắc tắt, lật lá ⇒ toast hiện đúng lời server ("Game đang tạm dừng để bảo trì…") trên nhãn và nền của nó, popup đóng, không lỗi
      (Thần Tài, Hải Tặc).
    - Thần Tài: lật thắng (`crd` 1.980), bấm X ⇒ DB `slot_gamble` = xong, trả bởi người chơi (`3 1`), bảng tổng "1,980" hiện như "Dừng".
  - P7: ô vòng thưởng bấm hai lần ⇒ 0 → 1 → 1.
- **Bắt được nhờ chạy thật** (đã sửa trước lượt cuối):
  - Lượt đầu của bản `9466a707`, lời từ chối X2 gắn `this.node` ném `Cannot read properties of null (reading 'opacity')` ở Thần Tài và Hải Tặc. Lời không hiện,
    popup không đóng, trong khi phép kiểm cũ chỉ đếm lời gọi nên vẫn xanh. Đã sửa ở `3ca5063a`; phép kiểm giờ đòi toast hiện và popup đóng.
  - Hai chỗ đo sai của chính luồng:
    - Cột cuối báo "đã dừng" 0,2 s trước `onMachineStopped`, nên test chụp sự kiện quá sớm.
    - Chọn mức trước `showLobby` 1 s của client ⇒ view bị đẩy về màn chọn mức.
  - Màn nổ hũ chờ một cú chạm (`…NoHuView.activeClick`, 7 s) — hành vi gốc. Luồng chạm như người chơi.
- **Đối chứng — client #32 (chưa vá), Hải Tặc** (game có đủ P1–P4, P6, P7):
  - Đỏ đúng chỗ: P1 (0 lượt hiện), P2 (không `showResult`), P3, P4 (vòng thưởng chạy lại), P6 (lời không hiện), P7 (bộ thường; ô bấm hai lần 0 → 1 → 2).
  - Chơi thử và lịch sử ảo xanh (của server).
  - P5 và nút X của Thần Tài chưa đối chứng trên bản cũ.

Phát hành: lead (`tools/vps.sh client … --without-staging --by owner`), cùng lượt deploy backend `game/bigslot-2` (chơi thử, lịch sử ảo cần server mới; P1–P7 chạy
được trên server cũ). **Phát hành 2026-11-08: `772ee308d4b75ebc`** (build `3ca5063a`, từ bản #32 `b903f6eb`).

## Live — vá client #38: video Dealer của 9 game phát trên trang player của operator (2026-11-13, bản vá `7dabbaeb` trên nhánh `live-core/client` (từ `b5178747`, `origin/main` của repo client); chủ dự án duyệt plan C3a.2 qua lead; ĐÃ build, CHƯA phát hành)

**Phát hành chung #35–#38 (đợt Live #1), 2026-11-13: release `2cc518698b16e1ee`** (chủ dự án tự chạy `tools/vps.sh client … --without-staging
--by owner`; trước đó `e0629911ffa371cd`). Build `6263210a` = client `main` sau khi lead gộp bốn nhánh (`live-core/client`, `live-baucua/client`,
`live-xocdia/client`, `live-taixiu/client`; không tệp nào chồng nhau) trên `b5178747`, `tools/build-web.ps1` ở `H:\client-live-batch1`
(`library/` chép từ `H:\client-live-core`), 1.609 s, `dirty: false`; 1 lỗi builder có sẵn ("Get Serialized JSON … failed"), `cards.plist.meta` của
Xì Hoàng Gia bị editor ghi lại — đã hoàn lại. Kiểm trong bản build: `encrypted-media` ở đúng 8 bundle, `allowLiveVideo` ở `base`,
`tai_xiu_livestream`, `xocdia_livestream`; điều kiện `chatArray.length>0&&` của #36 / #37 không còn; `getLoginInfo` của #35 đọc `user_token`;
4 khoá `c5-baucua-livestream.*` trong `endpoints.json`. Kiểm trên site sau phát hành: `build-info.json` = `6263210a`, sha256 của
`assets/{c5-baucua-livestream,tai_xiu_livestream,xocdia_livestream}/index.*.js` và `endpoints.json` khớp bản build. Backend cùng đợt: `030f1fb5`.

Vé video của cả 9 game Live khoá theo tên miền operator (V-B, `THIET-KE-LIVE.md` §6.3): trang player phải là trang của operator, trên
tên miền hiện hành. Server trả trang đó (tuyệt đối, không query) cùng vé; client dựng URL trên trang đó thay vì `location.href` của ta.
**Người chơi thấy khác:** có video Dealer (trước: không — `auth-stream` / `stream-token` trả 404). Server cũ (không `url`) ⇒ client dựng như
cũ.

| # | Tệp (`assets/…/_restored_scripts/`) | Thay đổi | Lý do |
|---|---|---|---|
| 1 | `base/r000/GameConfigManager.ts:496`, `:504`, `:512`, `:522` | bốn hàm dựng trang 305/306 thêm tham số cuối `livePage = null`; có thì `livePage + "?stream-name=…&jwtoken=…"` (Xóc Đĩa thêm `&platform=` như cũ) | K1: vé chỉ phát trên trang operator |
| 2 | `base/r000/GameConfigManager.ts:534` (`allowLiveVideo`, mới) | đặt `allow="autoplay; fullscreen; encrypted-media"` lên `webView.nativeWebView` (iframe trên web; native không có `setAttribute` ⇒ bỏ qua) | K3: V0 P4 — thiếu thì câm |
| 3 | `tai_xiu_livestream/r001/TaiXiuLiveStreamController.ts:937`, `:944`, `:960`, `:966`, `:1013` | `authenLiveStream` đưa cả `data` vào callback (`liveTicket`); có tiếng dùng `liveTicket.url`, không tiếng `liveTicket.urlNoSound`; `allowLiveVideo` trước khi gán `url` | K1, K3 |
| 4 | `xocdia_livestream/r001/XocDiaLiveStreamController.ts:750`, `:764`, `:780`, `:786`, `:832` | như #3 | K1, K3 |
| 5 | `c5-baucua-livestream/r006/C5BCLCallAPI.ts:88`, `:91`; `r005/C5BCLWebview.ts:109`, `:118`; `r007/C5BCLConfig.ts:62` | `data.url` theo vé tới `loadAutoSoundVideo(e, livePage)` ⇒ `getBauCuaVideoURL(…, livePage)`; `allow` trước `url` | K2, K3 |
| 6 | `c5-xocdialivestream/r006/C5XDLCallAPI.ts:88`; `r005/C5XDLWebview.ts:99`, `:107`; `r007/C5XDLConfig.ts:65` | như #5 | K2, K3; trang riêng của 321 đã 404 trên operator, server trả trang JP (`C5GameOptions`) |
| 7 | `c5-xocdiajackpot/r007/C5XDLJPCallAPI.ts:93`; `r006/C5XDLJPWebview.ts:122`, `:130`; `r008/C5XDLJPConfig.ts:69` | như #5 (`livePage || VIDEO_URL`) | K2, K3 |
| 8 | `c5-sicbo-livestream/r000/C5SBL_GameController.ts:357`, `:408`, `:411`, `:421` | `loadAutoSoundVideo(token, data.url)` ⇒ `getWebViewUrl(…, livePage)`; `muted` / `platform` như cũ | K2, K3 |
| 9 | `c5_baccaratlivestream/r000/C5_BaccaratLiveController.ts:414`, `:466`, `:475`, `:484` | như #8 | K2, K3 |
| 10 | `c5-rongho-livestream/r000/C5_RHLViewController.ts:795`, `:800`; `r002/C5_RHLDefine.ts:192`; `r000/C5_RHLLiveStreamViewController.ts:114` | `getVideoStreamURL(…, data.url)`; `allow` trong `playLiveStreamVideo` | K2, K3 |
| 11 | `c5_taixiujackpot/r000/C5TXJP_ViewController.ts:826`, `:831`; `r003/C5TXJP_Define.ts:280`; `r000/C5TXJP_LiveStreamViewController.ts:126` | như #10; trang 327 không có `stream-name` (như cũ) | K2, K3 |

- **Không đổi gì có sẵn:** không uuid, prefab, tên thuộc tính, tên hàm prefab gọi, tên sự kiện. Tham số mới luôn ở cuối, tuỳ chọn; tên
  tham số tránh bí danh module của tệp (`p` là lớp WebView trong `XocDiaLiveStreamController.ts`, `u` là `sys` trong Sicbo / Baccarat).
- **`site`** các bundle vẫn gửi (`window.location.hostname`): server không đọc nữa.
- **Kiểm:** `typescript.transpileModule` cho 20 tệp — 0 lỗi. Bài canh CSP `e2e/live-video-csp.mjs` (repo chính): iframe https của
  origin khác nạp được với `allow` (autoplay = true), iframe http bị chặn, fetch / WebSocket / media khác origin của tài liệu ta vẫn bị chặn.
  Phát thật: chủ thử trên prod sau deploy + bật `LIVE_VIDEO_ENABLED`.
- **Gộp:** không chạm tệp của #35 (Bầu Cua: `getLoginInfo`, `endpoints.json`), #36 (`XDLiveStreamChatController.ts`), #37
  (`TXLiveStreamChatController.ts`).
- **Build:** worktree `H:\client-live-core` (nhánh `live-core/client` @ `7dabbaeb`), `tools/build-web.ps1` — 1.793 s (worktree mới: nhập
  toàn bộ `library/`). `build-info.json`: commit `7dabbaeb00001a15c148013745bd00ab85adb169`, `dirty: false`, Cocos 3.6.3,
  `2026-11-12T23:30:15Z` → `2026-11-13T00:00:09Z`. Cây build 21.514 tệp; sha256 của danh sách `sha256sum` (đường dẫn `./…` sắp
  `LC_ALL=C`) = `fff0969d3e78429f43d4f469b07e7ca2e52521e6f66479eff79a32a2e84f249`. `tools/client_release.py publish --dry-run` (repo chính
  @ `f558f659`, không gửi gì): release `1aa710bd44790dc7`, 21.537 tệp, 1.566,5 MB — id còn theo `deploy/client/` của commit chạy công cụ.
  Nhật ký builder: 3 dòng "Get Serialized JSON … failed" (1 loại, không nêu tài nguyên) — có sẵn, gặp ở các build nhập lại `library/`
  (Xóc Đĩa Live `04-34`: 4 dòng; vá #30: 1 dòng); còn lại chỉ cảnh báo vòng tham chiếu có sẵn. Editor ghi lại `cards.plist.meta` của Xì
  Hoàng Gia — trả về bằng `git checkout --`, không commit. Bản build có vá: chuỗi `encrypted-media` ở đúng 8 bundle như 8 tệp nguồn
  (`base`, `c5-baucua-livestream`, `c5-rongho-livestream`, `c5-sicbo-livestream`, `c5-xocdiajackpot`, `c5-xocdialivestream`,
  `c5_baccaratlivestream`, `c5_taixiujackpot`); `allowLiveVideo` ở `base`, `tai_xiu_livestream`, `xocdia_livestream`.
## Bầu Cua Live — vá client #35: đăng nhập bằng phiên sảnh, đường REST của bundle (2026-11-13, bản vá `86d087a3` trên nhánh `live-baucua/client` (từ `b5178747`, `origin/main` — vá #33); số vá lead cấp; Q10 = B của lõi Live)

Kỹ thuật, người chơi không thấy khác (CLAUDE.md §7 "được sửa thẳng"); thiết kế: `THIET-KE-BAU-CUA-LIVE.md` §7, hợp đồng:
`HOP-DONG-BAU-CUA-LIVE.md` §1, §6.

- **`assets/c5-baucua-livestream/_restored_scripts/r000/C5BCLGameController.ts` `getLoginInfo` (dòng 85-92):** bản gốc gọi
  `ID_DOMAIN_URL + "id?command=loginAccessToken"` (`r007/C5BCLConfig.ts:53-55`, `r006/C5BCLCallAPI.ts:29-31`) — server ta không có lệnh này
  (`IdentityEndpoints.cs`). Nay: lấy `localStorage.user_token` / `refresh_token` của sảnh vào `C5BCLGameInfo` (như `C5BCLGameInfo.init`,
  `r007/C5BCLGameInfo.ts:30-35`, đọc lại vì sảnh có thể đã làm mới) rồi `getAgentLoginAccessToken()`. `id?command=refreshToken` chỉ cấp
  access token mới, không xoay refresh token (`PostgresIdentityService.RefreshAccessTokenAsync`) ⇒ trang game làm mới không làm hỏng tự
  đăng nhập của sảnh. Các ô bản gốc ghi (`wsToken`, `loginInfo`, chữ ký, khoá `c5_baucua_live_*` ở localStorage) không ai khác đọc (grep).
  Không đổi tên hàm, thuộc tính prefab, sự kiện, uuid.
- **`build-templates/web-mobile/endpoints.json`** (chỉ khoá của bundle): `c5-baucua-livestream.ID_DOMAIN_URL` = `/`, `.SPORT_DOMAIN_URL` =
  `/gw/live/sport/`, `.REFRESH_MONEY_API_URL` = `/api100/gameapi/public/user/refresh-money`, `.RANKING_URL` =
  `/api100/gameapi/public/ranking?gameId=` (HUONG-DAN-VIET-GAME-LIVE §2.5). `WSURL`, `CHAT_WSURL`, `STREAM_TOKEN_API_URL` để `""`: get-bid
  `c5_config` của lõi thắng (`C5BCLGameController.ts:72-78`). `CONFIG_URL` không ai gọi; `VIDEO_APP_URL` chỉ bản native.
- **Kiểm (2026-11-13):** build tái lập `tools/build-web.ps1` từ `86d087a3`, cây sạch — 2.564 s (lần đầu, không có `library/`), 1 lỗi
  atlas cc30 đã biết. Hiện vật: `assets/c5-baucua-livestream/index.b4e4d.js` có `getLoginInfo=function(){C.userToken=i.localStorage.getItem("user_token")…;this.getAgentLoginAccessToken()}`,
  `endpoints.json` có 4 khoá trên. Client thật cục bộ `e2e/baucualive-local.mjs` **24/24**: vào từ sảnh bằng phiên sảnh, 100 → cược →
  chat → tip → khoá → kết quả "+70,000" → lịch sử, số dư khớp sổ cái từng bước, không lỗi trang, không yêu cầu ra ngoài site.
  Phát hành: lead, sau khi lõi + làn lên prod; công tắc 323 vẫn đóng.
- **`assets/c5-baucua-livestream/_restored_scripts/r001/C5BCLChatView.ts` `updateChat`, `loadChatHistory` → `showLines`** (client `f9200b69`
  + `5460f32b`; chủ dự án duyệt 2026-11-13, người chơi THẤY khác): bản gốc mỗi dòng mới vẽ lại MỌI dòng vào ô lấy từ đầu một vòng 24 ô
  mà không tắt ô đã vẽ; Cocos 3.6.3 không đổi thứ tự ô khi gán lại cùng cha (`base-node.ts:402`) ⇒ một câu chat rồi một tip hiện
  "câu – tip – câu", càng nhiều dòng càng lộn. Server gửi mỗi dòng một lần (đã bắt khung). Nay: dòng mới nhất ở ô đầu, mỗi dòng một ô
  (`setSiblingIndex`), ô thừa ẩn. Khung chứa xếp từ dưới lên (scene: Layout `_verticalDirection` 0, BOTTOM_TO_TOP; engine `layout.ts:134`)
  nên ô đầu là dòng dưới cùng — `f9200b69` đặt ngược (dòng mới lên trên), `5460f32b` sửa. Cùng mã gốc ở `c5-xocdialivestream` (321),
  `c5-xocdiajackpot` (329), `c5-roullet`: lead đã ghi cho làn 321/329 (chép cả hai commit, kiểm hướng bố cục của scene mình).
  Kiểm: bước "hộp chat hiện câu rồi tip, mỗi dòng một lần" của `e2e/baucualive-flow.mjs` đọc thứ tự theo toạ độ trên màn hình —
  ĐỎ trên bản build `f9200b69` (`["… đã tip 10K", "…: Cua đi ae"]`), xanh trên `5460f32b` (25/25).
## Xóc Đĩa Live — vá client #36: khung chat vẽ dòng mới khi lịch sử phòng rỗng (2026-11-13, bản vá `a95c172b` trên nhánh `live-xocdia/client` (từ client `origin/main` `b5178747` — vá #33); lead cấp số; chưa phát hành — lead phát hành cùng đợt Live)

**Lỗi** (làn Xóc Đĩa Live thấy ở e2e G2c): `XDLiveStreamChatController.onFetchChatBox` chỉ nạp lịch sử vào các khung chat khi lịch sử có dòng. Lịch sử rỗng
thì không khung nào được đánh dấu "đã nạp" — `XDLiveStreamChatView.updateLayoutChat` chỉ bật `is_loaded_history` sau một lần nạp
(`XDLiveStreamChatView.ts:105`), `isUpdatable` đòi cờ đó (`:111`) — nên mọi dòng mới (`addChatMessage`, `addNotiMessage`) nằm lại trong `chatArray`,
không hiện, tới khi tải lại trang gặp lịch sử có dòng. Phòng Sunwin không bao giờ rỗng (31 dòng) nên lỗi không lộ; phòng chat của ta (`game.live_chat`,
lõi `live-core-3`) rỗng được: ngày đầu, sau deploy khi chưa ai nói, khi tắt bot chat.

| # | Commit | Tệp | Thay đổi | Lý do | Kiểm |
|---|---|---|---|---|---|
| 1 | `a95c172b` | `assets/xocdia_livestream/_restored_scripts/r001/XDLiveStreamChatController.ts:119` (`onFetchChatBox`) | Bỏ điều kiện `this.chatArray.length > 0 &&`: luôn gọi `loadChatHistory` của bốn khung (ba khung chat + khung Dealer), kể cả với lịch sử rỗng | Lịch sử rỗng: vòng lặp của `loadChatHistory` không chạy, chỉ bật `is_chat_layout_dirty` ⇒ lần vẽ kế bật `is_loaded_history` (`XDLiveStreamChatView.ts:114-127`, `Dealer_XDLiveStreamChatView.ts:115-128` cùng khuôn) | e2e (dưới) |

- **Không đổi gì khác:** một dòng trong một script; không prefab, uuid, tên thuộc tính, tên hàm nào đổi. Người chơi thấy khác: trong phòng vừa mở, dòng
  chat và dòng tip hiện ngay thay vì chờ tải lại.
- **Build:** worktree `H:\client-live-xocdia` (nhánh `live-xocdia/client`), `library/` chép từ `H:\client-cc30slot` (cùng commit gốc `b5178747`),
  `tools/build-web.ps1` — 1.917 s, `build-info.json`: `a95c172b`, `dirty: false`; 1 lỗi builder đã biết (`cards.plist` của `cc30-xi-hoang-gia-3966`);
  bước nhập asset viết lại `cards.plist.meta` — đã hoàn lại, không commit. Bundle `assets/xocdia_livestream/index.1b56e.js` (sha256 bắt đầu
  `68045ad0a8a46941`) không còn `chatArray.length>0&&(this.xdLiveStreamChatView.loadChatHistory`; bản đang phục vụ `C:\client-aviator`
  (`index.8f52b.js`) còn nó. Nhánh đã đẩy lên origin của repo client.
- **Kiểm (client thật cục bộ, `e2e/xocdialive-local.mjs` của làn `game/live-xocdia`, bot chat tắt ⇒ phòng rỗng lúc vào):** bước "in a room whose
  history was empty, the page draws the tip and the chat line" — bản đang phục vụ **ĐỎ** (lịch sử `[]`, `is_loaded_history` false, 2 dòng kẹt trong
  `chatArray`, 22/23), bản vá **XANH** (cả dòng tip "… đã tip Fake 10K" và dòng chat được vẽ, `chatArray` rỗng; cả luồng 23/23).
- **Phát hành:** chưa (lead phát hành cùng đợt Live 305 + 306 + 323). Làn Tài Xỉu Live (305) được nhắc soi chat controller của họ (cùng khuôn Sunwin).
## Tài Xỉu Live — vá client #37: chat vẽ dòng trực tiếp đầu tiên khi lịch sử phòng rỗng (2026-11-13, bản vá `337a5266` trên nhánh `live-taixiu/client` (từ `b5178747`, `origin/main` của repo client); lead cấp số; CHƯA phát hành — lead phát hành cùng đợt Live)

Cùng lỗi gốc với Xóc Đĩa Live (#36, `XDLiveStreamChatController.ts:119`), làn 306 tìm ra, lead nhờ 305 soi. **Người chơi thấy khác:** vào phòng mà lịch
sử chat rỗng thì dòng mới (người, khách của bàn ảo, tip) hiện ngay. Trước: không dòng nào hiện cho tới khi vào lại lúc phòng đã có dòng. Sunwin không
bao giờ rỗng nên chưa lộ; phòng của ta rỗng được (host mới, công tắc 305 đóng, tắt bot).

| # | Tệp (`assets/tai_xiu_livestream/_restored_scripts/r001/`) | Thay đổi | Lý do |
|---|---|---|---|
| 1 | `TXLiveStreamChatController.ts:92` (`onFetchChatBox`) | bỏ `this.chatArray.length > 0 &&`: nạp lịch sử vào cả 4 khung chat (`txLiveStreamChatView`, hai khung `multiGames_…`, `txDealerChatViewPopup`) kể cả khi rỗng | lịch sử rỗng không đánh dấu khung "dirty" ⇒ `TXLiveStreamChatView.is_loaded_history` (`:104`, chỉ bật trong `updateLayoutChat` khi dirty) không bật ⇒ `isUpdatable()` (`:109`) sai mãi ⇒ `addChatMessage` / `addNotiMessage` (`TXLiveStreamChatController.ts:117`, `:127`) giữ dòng trong `chatArray`, không vẽ. `Dealer_TXLiveStreamChatView.ts:106`, `:112` cùng khuôn |

- **Không đổi gì có sẵn:** không uuid, prefab, tên thuộc tính, tên hàm prefab gọi.
- **An toàn với mảng rỗng:** vòng `for` của `loadChatHistory` không chạy, chỉ đánh dấu dirty ⇒ lượt `updateLayoutChat` kế bật `is_loaded_history`;
  `loaded_chat_items` là pool ô có sẵn trong prefab (`reduce` không gặp mảng rỗng); `TXDealerChatViewPopup.loadChatHistory` chỉ chuyển tiếp (`:26-28`).
- **Server không bù:** không bịa dòng hệ thống để lịch sử khỏi rỗng (lead đồng ý). Bàn ảo + bot chat (compose bật) che phần lớn trong lúc chờ vá.

Build: worktree `H:\client-live-taixiu` (nhánh `live-taixiu/client` trên `b5178747`), `tools/build-web.ps1` — 1.777 s (build đầu, `library/`
rỗng), `build-info.json`: `337a5266`, `dirty: false`, 94 bundle. Nhật ký builder có 3 dòng "Get Serialized JSON … failed" không tên asset — đúng cạm
bẫy build đầu trên `library/` rỗng (mục "Lỗi có sẵn" số 3: build hai lần); bundle `tai_xiu_livestream` đủ. **Build lần hai** (cùng `337a5266`,
`dirty: false`): 1.235 s, nhật ký builder **0 dòng lỗi** — bản dùng cho lượt kiểm cuối. Mỗi lần build, editor ghi lại `cards.plist.meta` của Xì Hoàng Gia
— trả về bằng `git checkout --`, không commit. Bản build: `H:\client-live-taixiu\build\web-mobile`.

Kiểm bằng client thật trên máy này (G4 của làn, `e2e/taixiulive-local.mjs` + `e2e/taixiulive-flow.mjs`: DB riêng `taixiulive_e2e`, ba host của
nhánh `game/live-taixiu`, cầu 120 ván gieo sẵn, ván Dealer giả `live-fake-round 305 --result 456`, bàn ảo TẮT ⇒ phòng chat RỖNG lúc vào):
- **Bản vá (`337a5266`): 24/24** trên cả bản build đầu và bản build lần hai (sạch) — 1959 `{d: []}` ⇒ khung chat nạp (`is_loaded_history` bật); dòng TIP ("<tên> đã tip Fake 10K") và dòng chat
  (`<tên>: ‹color=red›xin vía‹/color› ae`) được VẼ trong phòng rỗng, `chatArray` không giữ dòng nào; phần còn lại của ván (cược, từ chối Xỉu sau
  Tài, ngưng cược đúng giờ khoá, +21,780, lịch sử, tip) như bản cũ; 0 lỗi trang, 0 yêu cầu ra ngoài.
- **Đối chứng — client chưa vá** (`C:/client-aviator/build/web-mobile`, build `84ce661e`, `E2E_PATCHED=0`): **24/24 với kỳ vọng ngược** — khung
  chat KHÔNG nạp, hai dòng đó nằm trong `chatArray`, không vẽ (đúng lỗi). Bật bàn ảo (`E2E_BOTS=1`): 26/26, dòng của khách cũng bị giữ.

## Live — vá client #39: tiếng của video Live (2026-11-13, bản vá `9444294a` + `1e2b2e25` trên nhánh `live-core/client-2` (từ `6263210a`, `origin/main` của repo client, đã có #35–#38); lead giao sau khi chủ thử trên iPhone/iPad; ĐÃ build, CHƯA phát hành)

Chủ thử trên iPhone/iPad: video có hình; Tài Xỉu Live KHÔNG có icon loa; Xóc Đĩa và Bầu Cua có icon, chạm mới có tiếng. Chủ muốn tự có
tiếng.

**Vì sao** (đọc mã trang player của operator, GET công khai không vé: `taixiulive_withautoplay_213_017d.html`, `xocdialive_withautoplay_213_017d.html`,
`c5_baucualive_withautoplay.html`):
- Trang Sunwin chỉ đọc `stream-name`, `jwtoken`, `putButtonSoundInLeft` (`isMuted` client gắn bị bỏ qua). Mọi icon loa ẩn tới lần `onPlay`
  đầu; lúc đó trang tự bấm icon "tắt" ⇒ `soundOn()` (bỏ câm + icon "bật"), TRỪ KHI đã nhận một tin có chữ `soundOff`. Tin
  `messagetogame://<lệnh>` được trang chạy (`eval`).
- Tài Xỉu gửi `"soundOff"` TRẦN trên iOS (trình duyệt) và Safari chưa qua chính sách (`TaiXiuLiveStreamController.ts:949`) ⇒ trang chỉ đặt cờ:
  không icon nào, câm mãi. Xóc Đĩa gửi `sendToWebView("soundOff", "")` = `"messagetogame://soundOff('')"` (`XocDiaLiveStreamController.ts:769`)
  ⇒ trang chạy `soundOff()`: hiện icon "tắt", chạm vào là `soundOn()` bằng cú chạm thật.
- Cocos 3.6.3 tạo iframe của WebView ở `__preload` (lần đầu node active) và nạp URL ngay ở đó (`web-view.ts:166-175`); `nativeWebView` = null
  trước đó ⇒ `allow` của #38 đặt khi iframe chưa có thì không có tác dụng. C5 Bầu Cua và C5 Xóc Đĩa gán `url` rồi mới bật node
  (`C5BCLWebview.ts:119-120`, `C5XDLWebview.ts:108-109`) — đúng đường đó.

| # | Tệp (`assets/…/_restored_scripts/`) | Thay đổi | Lý do |
|---|---|---|---|
| 1 | `base/r000/GameConfigManager.ts:532-562` (`allowLiveVideo`) | nhận COMPONENT WebView; có iframe ⇒ đặt `allow` như #38; chưa có ⇒ một lần `node.once("loading")` (phát ngay sau khi Cocos gán src cho iframe vừa tạo): đặt `allow` rồi RÚT iframe khỏi wrapper và GẮN LẠI đúng chỗ ⇒ khung mới, cùng src, dưới `allow` (cùng phần tử: Cocos giữ tham chiếu và listener; một sự kiện `load`). Chỉ khi src (đọc bằng `getAttribute`) là trang `http(s)`. Cờ chống gắn hai lần. Gán lại cùng src KHÔNG đủ: Chromium bỏ điều hướng tới URL đang nạp dở (bản đầu `9444294a` làm vậy, e2e bắt được ⇒ `1e2b2e25`) | (b) |
| 2 | `tai_xiu_livestream/r001/TaiXiuLiveStreamController.ts:949` | iOS (trình duyệt) và Safari chưa qua `isPassPolicySafari`: `t.sendToWebView("soundOff", "")` như Xóc Đĩa | (a) |
| 3 | `c5-baucua-livestream/r005/C5BCLWebview.ts:118`; `c5-rongho-livestream/r000/C5_RHLLiveStreamViewController.ts:114`; `c5-sicbo-livestream/r000/C5SBL_GameController.ts:411`; `c5-xocdiajackpot/r006/C5XDLJPWebview.ts:131` (+ `import GameConfigManager as LiveVideoConfig` dòng 17); `c5-xocdialivestream/r005/C5XDLWebview.ts:107`; `c5_baccaratlivestream/r000/C5_BaccaratLiveController.ts:475`; `c5_taixiujackpot/r000/C5TXJP_LiveStreamViewController.ts:126` | bản chép `allow` của #38 ⇒ `GameConfigManager.allowLiveVideo(<component WebView>)` qua bí danh sẵn có của tệp (`I`, `W`, `Q`, `d`, `ie`, `v`) | (b) |

- **(c) tự có tiếng chỗ trình duyệt cho:** không cần mã riêng. Trang Sunwin tự `soundOn()` ở `onPlay` khi không nhận `soundOff` (Tài Xỉu, Xóc
  Đĩa: client chỉ gửi trên iOS/Safari); trang C5 (Bầu Cua) tự `soundOn()` khi `muted=0` (client gửi `muted=0` ngoài iOS/Safari). Điều kiện:
  iframe có `allow="autoplay"` — (b) bảo đảm — và người chơi đã bấm vào trang (cú bấm vào game).
- **Giới hạn iOS (cho lead giải thích với chủ):** Trên iPhone/iPad (Safari, và mọi trình duyệt trên iOS), Apple không cho video tự phát CÓ TIẾNG: tiếng chỉ bật khi người chơi chạm vào CHÍNH khung video. Cú chạm để vào game ở sảnh không tính, vì khung video là trang của nhà cung cấp video nằm trong game (một trang khác). Không client hay server nào vượt được giới hạn này. Vì vậy trên iPhone/iPad, vá #39 làm Tài Xỉu Live hiện icon loa "tắt" ở góc khung video — giống Xóc Đĩa và Bầu Cua — người chơi chạm vào icon là có tiếng. Trên máy tính (Chrome) và điện thoại Android, video tự có tiếng ngay sau khi người chơi bấm vào game, không cần chạm thêm.
- **Không đổi gì có sẵn:** không uuid, prefab, tên thuộc tính, tên hàm prefab gọi, tên sự kiện; `sendToWebView` có sẵn trong lớp.
- **Kiểm:**
  - `typescript.transpileModule` (TypeScript 4.6.3 của Cocos) cho 9 tệp — 0 lỗi.
  - **e2e client thật cục bộ** (`e2e/livevideo-local.mjs` + `e2e/livevideo-flow.mjs`, nhánh `game/live-core-video`): DB riêng trên cụm thử, API +
    game host + worker thật, site HTTPS như Caddy, và một site HTTPS THỨ HAI khác origin (`https://localhost`) đứng thay trang player của
    operator; vé 305 trong kho trỏ trang đó. Bản build `1e2b2e25`: **PASS 21/21** — máy tính (Chrome): khung nạp đúng trang của vé (`stream-name`, `jwtoken` của vé, `isMuted=0`), iframe có `allow`, trang được tự phát (`document.featurePolicy.allowsFeature('autoplay')` = true, xem từ trong khung), không có tin `soundOff` nào ⇒ trang tự bật tiếng; iframe tạo muộn (WebView trên node chưa active, URL gán trước khi bật — `allowLiveVideo` lấy qua `System.import('chunks:///_virtual/GameConfigManager.ts')` của chính bundle base) ⇒ iframe có `allow` và trang cuối được tự phát; iPhone (UA iOS): `isMuted=1`, trang nhận `messagetogame://soundOff('')`, không bao giờ `soundOff` trần; không lỗi trang.
  - **Đối chứng trên bản build #38** (`7dabbaeb`, chưa vá): 17/21 — iframe tạo muộn không có `allow` và không được tự phát (lỗi của #38 trên đường C5 Bầu Cua/Xóc Đĩa), iPhone nhận `soundOff` TRẦN (đúng lỗi chủ thấy: không icon); bản đầu `9444294a` 20/21 (iframe muộn có `allow` nhưng trang không được tự phát: gán lại cùng src không nạp lại).
  - **Đột biến** (thay chuỗi trong bundle đã build lúc phục vụ, `E2E_MUTATE`; không build lại): M39a Tài Xỉu iOS gửi lại `soundOff` trần ⇒ 2 bước iOS đỏ (19/21) · M39b iframe muộn không rút ra gắn lại ⇒ trang muộn không được tự phát (20/21) · M39c bỏ móc `loading` (#38 như cũ) ⇒ 2 bước iframe muộn đỏ (19/21) · M39d bỏ hẳn `allow` ⇒ 4 bước đỏ (17/21); bản như build 21/21. Mỗi phép thay phải khớp đúng một chỗ trong bundle, không thì chạy dừng.
  - Phát thật (vé thật, trang thật của operator): chủ thử trên iPhone/iPad và máy tính sau phát hành.
- **Build:** worktree `H:\client-live-core-2` (nhánh `live-core/client-2` @ `1e2b2e25`, `library/` chép từ `H:\client-live-batch1`), `tools/build-web.ps1` — 1.159 s. `build-info.json`: commit `1e2b2e25a71adf1439ff594e043dee6ad54e7be3`, `dirty: false`, Cocos 3.6.3, `2026-11-13T08:56:06Z` → `09:15:26Z`. Cây build 21.514 tệp; sha256 của danh sách `sha256sum` (đường dẫn `./…` sắp `LC_ALL=C`) = `07e377d5db5fda792c396632560a0e8d1cabc37a446ef66743f9a5692d786c6a`. `tools/client_release.py publish --dry-run` (repo chính @ `8c67bdf9`, không gửi gì): release `079c2b0c73dad0f2`, 21.537 tệp. Nhật ký builder: 0 dòng "Get Serialized JSON". Editor ghi lại `cards.plist.meta` của Xì Hoàng Gia — trả về bằng `git checkout --`, không commit. Bản build có vá: chuỗi `encrypted-media` chỉ còn ở `base` (`allowLiveVideo`), 10 bundle gọi `allowLiveVideo` (base, 7 bàn C5, `tai_xiu_livestream`, `xocdia_livestream`), móc `once("loading"` + rút/gắn iframe có trong base; `tai_xiu_livestream` gọi `sendToWebView("soundOff","")`, 0 lời `postMessage("soundOff"` trần.
- **Gộp:** chồng #38 ở `GameConfigManager.ts`, `TaiXiuLiveStreamController.ts` và 7 tệp C5 (thay đúng dòng #38 đã thêm); không chạm tệp của #35
  (`getLoginInfo`, `endpoints.json`), #36 (`XDLiveStreamChatController.ts`), #37 (`TXLiveStreamChatController.ts`).

## Bầu Cua Live — vá client #40: lộ khung video sau quãng chờ (2026-11-16, nhánh `live-baucua/client-2` từ `1e2b2e25` `origin/main` của repo client; số vá lead cấp; chủ gặp lỗi 2026-11-16 "video loading mãi, phải mở/tắt popup khác video mới chạy")

Kỹ thuật, khôi phục hành vi bản gốc (lỗi của bản dịch ngược — CLAUDE.md §7 "được sửa thẳng"); nguồn: so với bản Xóc Đĩa đang chạy.

- **`assets/c5-baucua-livestream/_restored_scripts/r005/C5BCLWebview.ts` `loadAutoSoundVideo`, tween chờ 2 s (dòng 122-124):** bản gốc chỉ
  gọi `initNativeWVCallBack()` — rỗng trên web (`if (S.isNative)`). Nó BỎ bước lộ khung mà bản Xóc Đĩa `C5XDLWebview.ts:110-116` giữ:
  `_isShowingWebview = true; _webView.node.position = _.ZERO; hideAllInGamePopup()`. Vì vậy iframe nằm ngoài màn hình (vị trí
  `(99999, 99999)` đặt ở dòng 117), trình duyệt không tự phát (autoplay chặn khung ẩn), video kẹt "đang tải" tới khi một popup khác đóng
  và `onPopupHiding` (`:142-145`) kéo iframe về `ZERO` — đúng lỗi chủ gặp. Nay tween khôi phục đúng ba dòng lộ khung của Xóc Đĩa trước
  `initNativeWVCallBack()`. `onVideoPlayedSignal` (`:193-198`) vẫn ẩn chấm tải `_nodeDotContainer` khi video phát thật (web nhận qua
  `window.addEventListener("message")` ở `r000/C5BCLGameController.ts:32-34`). Không đổi tên thuộc tính, hàm, uuid, sự kiện.
- **Kiểm:** build `9eebf951` (content-sha `27ea4114…`, 21 514 tệp): bundle có `_isShowingWebview=!0` trong thân tween của
  `loadAutoSoundVideo`. **Đã phát hành 2026-11-16** (chủ chạy): `client-status` = `6b8e8ae487a09e0b`, lead grep thấy bước lộ khung.

## Bầu Cua Live — vá client #41: quay lại tab không tải lại cả game, video giữ nguyên (2026-11-16, nhánh `live-baucua/client-3` từ `9eebf951` (#40), commit `0af09350`; chủ gặp 2026-11-16 "video hay bị mất liên tục khi tôi chuyển quay lại nó load cả game luôn"; chủ duyệt "Làm vá #41")

Người chơi thấy khác (§7: đề xuất rồi mới làm — chủ duyệt). Là hành vi **GỐC** của client C5, không phải lỗi của vá #40:
- **Gốc** (`r000/C5BCLGameController.ts`): tab ẩn ⇒ `onHideGame` → `closeAllConnect` đóng socket game + chat và phát `CLEAN_WEBVIEW` ⇒
  `r005/C5BCLWebview.ts` `removeWebviewURL` xoá url iframe video. Tab hiện ⇒ `onShowGame` đóng lại lần nữa, bật màn tải (màn đen
  `r001/C5BCLLoadingView` `_blackScreen`) và đặt đếm nối lại 1 s (`r006/C5BCLNetWorkHandler.reduceCountdownReconnect`) ⇒ `reconnect()` lấy
  vé agent mới, nối lại hai socket (mỗi `init` lại bật màn tải), lấy vé video mới, tải lại iframe + trễ 2 s. Cảnh báo console
  "[Violation] Permissions policy violation: unload" là của nanoplayer trong trang player upstream — ta không đặt `Permissions-Policy`
  (grep `deploy/` + `backend/src`: 0 khớp) — vô hại.
- **Sửa** (3 tệp; không đổi tên thuộc tính, hàm prefab gọi, uuid, sự kiện; trường mới không phải `@property`):
  - `C5BCLGameController`: `closeAllConnect(keepVideo = false)` chỉ phát `CLEAN_WEBVIEW` khi `!keepVideo`. `onHideGame` đóng socket, GIỮ
    video, ghi `_hiddenAt` và hẹn `VIDEO_KEPT_HIDDEN_MS` (2 phút) giải phóng video nếu vẫn ẩn (băng thông luồng, tiếng nền). `onShowGame`
    huỷ hẹn giờ; ẩn quá 2 phút (kiểm thêm bằng `Date.now()` — điện thoại treo bộ hẹn giờ của trang) thì giải phóng video ngay; bật
    `_resuming`; thay `show()` bằng `showAfter(QUIET_RECONNECT_SECONDS = 4)`; giữ đếm 1 s như gốc. `reconnect()` tiêu `_resuming`: lần nối
    lại do tab hiện giữ video, nối lại khác (rớt socket) như gốc. `onDisable` huỷ hẹn giờ.
  - `C5BCLLoadingView.showAfter(giây)`: màn tải chỉ hiện nếu chưa socket nào mở (`hide()`) trong cửa sổ; `show()` trong cửa sổ chờ theo;
    `hide()` đóng cửa sổ; `onDestroy` huỷ hẹn giờ.
  - `C5BCLWebview._hasVideo` (đặt khi gán url trong `loadAutoSoundVideo`, xoá trong `removeWebviewURL`): `onDoneGetAgentTokenSignal` không
    tải video khác khi đang có. Luồng chết trong lúc giữ ⇒ trình phát báo `video_paused_signal` ⇒ `onVidePausedSignal` tải lại như cũ.
- **Đánh đổi:** ẩn ≤ 2 phút thì video (và tiếng dealer) vẫn chạy nền như YouTube; quá thì giải phóng như gốc. Quay lại: bảng hiện trạng
  thái cũ ~1–2 s tới khi khung 100 mới về; cú bấm cược trong lúc đó bị bỏ (socket chưa mở — không có tiền nào đi). Nối lại chậm > 4 s thì
  màn tải hiện như gốc.
- **Thấy thêm, không sửa** (ngoài phạm vi): `onEnable`/`onDisable` gắn/gỡ `visibilitychange` bằng hai lần `this.onVisibilityChange.bind(this)`
  khác nhau ⇒ gỡ không được, mỗi lần vào lại game thêm một listener (có sẵn ở cả `C5BCLSoundManager`, `C5BCLChipController`); các bước của
  #41 lặp lại vô hại.
- **Kiểm:** build `0af09350` (dirty=false): mã đã build có `showAfter`, `_hasVideo`, `_resuming`, `closeAllConnect(!0)`, `12e4`. E2e client
  thật `e2e/baucualive-tab.mjs` (qua `baucualive-local.mjs`, `E2E_FLOW=baucualive-tab.mjs`; vé video giả: chặn `POST /gw/live/c5/stream-token`,
  trang player giả báo `video_played_signal`) **15/15**: ẩn/hiện ngắn giữ CÙNG iframe + src, không xin vé mới, không màn đen, socket game
  nối lại (100 mới); ẩn quá 3 phút (đồng hồ trang đi trước) và quá hẹn giờ (rút còn 1,5 s) ⇒ video tải lại bằng vé mới, không màn đen;
  **đặt lại handler gốc trong trang ⇒ màn đen + video tải lại** (phép kiểm thấy đúng lỗi chủ gặp). Luồng thật (upstream, tiếng nền, điện
  thoại) chỉ xác nhận được trên prod. Bản phát hành là build gom #41 + #42 (`0ddd5e34`): bundle 323 của nó phải trùng byte với bundle 323
  của build đã e2e (băm thư mục `assets/c5-baucua-livestream`, build `0af09350`: `a850ac59…`, 135 tệp).
- **Các bundle C5 khác** (quét chỉ đọc, đưa lead cho Pha C): 321, 329 cùng hình dạng 323; 320, 327 (Initor + ViewController: ẩn chỉ tắt
  tiếng), 322, 324 (webview trong GameController) khác thiết kế nhưng hiện lại cũng xoá video + nối lại; KHÔNG bundle nào có
  `video_paused_signal` tự tải lại ⇒ bê #41 sang phải kèm đường hồi (giữ khi ẩn ngắn, tải lại khi ẩn lâu). Không bundle nào dính lỗi tween #40.

## Tài Xỉu Live + Xóc Đĩa Live — vá client #42: số dư hiện ngay khi vào game (2026-11-16, nhánh `live-baucua/client-3` sau #41, commit `0ddd5e34`; lead chẩn đoán; chủ gặp 2026-11-16 "số dư = 0 lúc vào game")

Kỹ thuật, sửa lỗi hiển thị (§7 "được sửa thẳng"):
- **Gốc:** nhãn `lbl_money` giữ "0" mặc định của prefab tới khi khung USER_INFO (cmd 100) của socket Live về — sau khi socket Live nối +
  LogIn (một vòng DB).
- **Sửa:** `initUI()` sơn `lbl_money` từ `GameConfigManager.gold` (số dư sảnh đã có) đúng như `handleRefreshMoney`; USER_INFO / REFRESH_MONEY
  vẫn sơn lại. `assets/tai_xiu_livestream/_restored_scripts/r001/TaiXiuLiveStreamController.ts` `initUI` (`j.formatNumber(U.gold)`),
  `assets/xocdia_livestream/_restored_scripts/r001/XocDiaLiveStreamController.ts` `initUI` (`z.formatNumber(x.gold)`); +4 dòng mỗi tệp. Không
  gọi `setUserInfo()` (nó đụng cả tên hiển thị và ảnh đại diện).
- **Kiểm:** hiện vật khi build gom `0ddd5e34`: bundle hai game có dòng sơn `lbl_money` trong `initUI`. Chủ thử: vào 305/306 thấy số dư đúng
  ngay, không chớp "0".

## Xóc Đĩa Techplay (321) — vá client #43: đăng nhập bằng phiên sảnh, ô chat, quay lại tab giữ video (2026-11-17, nhánh `live-c5xocdia/client` từ `1e2b2e25` (#39), commit `5ba7f071` + `a30a4c25` + `65cda8e7`; lead cấp số; chủ duyệt Pha C "duyệt theo đề xuất" XC8 — phần đồng hồ + số phiên phát hành 2026-11-18: `900efcadce66bb43 → bfd8f915e78bd340`; client `main` tua tới `6b2a149b`)

Kỹ thuật + bê vá đã duyệt của Bầu Cua Live sang bundle `c5-xocdialivestream` (cùng hình dạng 323 — quét ở #41):
- **Đăng nhập** (như #35): `r000/C5XDLGameController.ts` `getLoginInfo` không gọi `id?command=loginAccessToken` (server ta không có) — đọc
  `user_token` / `refresh_token` của sảnh rồi `getAgentLoginAccessToken` (get-token của lõi).
- **Quay lại tab** (như #41, cùng đường hồi 2 phút vì bundle không có `video_paused_signal`): `closeAllConnect(keepVideo = false)`, `onHideGame`
  giữ video + hẹn `VIDEO_KEPT_HIDDEN_MS` 120 s, `onShowGame` kiểm `Date.now()`, `_resuming`, `showAfter(QUIET_RECONNECT_SECONDS = 4)`;
  `reconnect()` tiêu `_resuming`; `onDisable` huỷ hẹn giờ. `r001/C5XDLLoadingView.ts` (bọc `LoadingView` chung) thêm `showAfter`, `show`
  chờ trong cửa sổ, `hide` đóng cửa sổ. `r005/C5XDLWebview.ts` `_hasVideo` (đặt khi gán url, xoá ở `removeWebviewURL`):
  `onDoneGetAgentTokenSignal` không tải video khác khi đang có.
- **Ô chat** (như #35, `f9200b69` + `5460f32b`): `r001/C5XDLChatView.ts` `showLines` — mỗi dòng một item, dòng mới nhất ở item đầu (khung
  xếp `BOTTOM_TO_TOP`: `scenes/C5XocDiaLiveScene.scene`, Layout `_verticalDirection 0`), item dư ẩn; gốc vẽ lại dòng vào item lấy từ đầu
  hàng và để item cũ hiện ⇒ "dòng, tip, dòng".
- **Lịch sử thay khung chat khi nối lại** (`a30a4c25`, lead hỏi sau khi 324 tìm ra ở #48): `r001/C5XDLChatController.ts` `onFetchChatBox`.
  Mỗi lần nối lại (tab hiện lại, socket rớt) trang mở socket chat mới, phòng gửi lại TOÀN BỘ lịch sử (`BACK_ROOM_DATA`); gốc đẩy lịch sử vào
  `chatArray` đang giữ ⇒ mọi dòng đã hiện lặp lại (câu + tip của người chơi x2 sau một lần quay lại, x3 sau lần hai). Họ A không có cờ
  `is_loaded_history` như 324: nay đầu hàm gán `chatArray = []` (dòng nhận trong lúc đó nằm trong lịch sử), và `loadChatHistory` gọi cả khi lịch
  sử rỗng (`showLines([])` ẩn mọi item; gốc giữ dòng cũ). **Cùng hình ở 323** (`C5BCLChatController.ts:72-136` trên `origin/main` của client) — đã
  báo lead, làn này không sửa.
- **Đồng hồ đếm + số phiên trên video** (`65cda8e7`, chủ dự án báo 2026-11-17: ô `#bgCountDown` của video hiện "00" / "99999"):
  `r005/C5XDLWebview.ts`. Trang player riêng của 321 (`c5_xocdialive_withautoplay_03w.html`) đã bị operator gỡ (404), nên lõi giao trang của
  329 (`c5_xdlivejp_withautoplay_0_s.html`, `C5GameOptions.All`). Trang này có ô đếm ngược + số phiên (dòng 274–277), nạp bằng `setCountDown`
  / `setSessionId` (dòng 481–488) qua `messagetogame://`. Client 329 gốc gửi hai lệnh này (`r006/C5XDLJPWebview.ts:114-119, 189-198`); client 321
  gốc chỉ gửi `dark`, `light`, `setDealerName` (bản gốc `c5-xocdialivestream.js`). Nay 321 chép đúng cách của 329: `UPDATE_SESSION` ⇒
  `setSessionId("#"+phiên)` (khung 101 đến ít nhất mỗi giây); `UPDATE_GAME_STATE` vào `betting` ⇒ đếm từ `timer − 1`, mỗi giây một lần; rời
  `betting` ⇒ `"00"`; `UPDATE_USER_INFO` ⇒ đặt lại.
- **`endpoints.json`** (chỉ khoá `c5-xocdialivestream.*`): `CONFIG_URL` `/gw/live/c5/config/c5-xocdialivestream` (CONFIG của lõi, khoá ở
  `XocDiaC5LiveConfig`), `ID_DOMAIN_URL` `/`, `SPORT_DOMAIN_URL` `/gw/live/sport/`, `REFRESH_MONEY_API_URL`
  `/api100/gameapi/public/user/refresh-money`, `RANKING_URL` `/api100/gameapi/public/ranking?gameId=`.
- Không đổi tên thuộc tính, hàm prefab gọi, sự kiện, uuid; trường mới không phải `@property`. Kiểm biên dịch: TypeScript 4.6.3 của Cocos
  (`transpileModule`) 0 lỗi trên 5 tệp. **Build** `a30a4c25` (cùng #44, `dirty=false`, 1.114 s, 0 lỗi builder; thay build `90c8baba`): mã đã
  build có `onFetchChatBox=function(t){this.chatArray=[]`, không còn `chatArray.length>0&&…loadChatHistory`, có `showAfter`, `_hasVideo`,
  `_resuming`, `12e4`, `setSiblingIndex`, `"user_token"`; bundle `c5-xocdialivestream` 130 tệp, băm thư mục
  `ccdb61a8f0f69cab99aac67f1ee7de89ab750a66a56ed1b3de401a231d694615` (lệnh băm "của làn", ghi ở mục build `65cda8e7` dưới; bản phát hành phải
  trùng). **E2e client thật** (`e2e/xocdiac5-local.mjs`, `E2E_GAME=321`): luồng chơi 26/26 (chat "câu rồi tip" mỗi dòng một lần, phòng rỗng lúc
  vào), chuyển tab (`E2E_FLOW=xocdiac5-tab.mjs`) **18/18** — câu + tip vẫn mỗi thứ một lần sau lần quay lại thứ nhất và thứ hai (lịch sử gửi lại
  có đủ cả hai: phép kiểm thấy dữ liệu); đặt lại handler gốc thì màn đen + video tải lại; bàn ảo 25/25 (ở build `90c8baba`). **Đột biến:** bài
  chuyển tab trên build CŨ `90c8baba` ⇒ ĐỎ đúng hai bước chat (giữ 4 rồi 6 dòng, câu + tip hiện 2 rồi 3 lần), sau sửa ⇒ xanh.
- **Build `65cda8e7`** (đồng hồ + số phiên; `dirty=false`, 1.464 s, thay build `a30a4c25`): bundle `c5-xocdialivestream` 130 tệp, băm thư mục
  `d6c781853e7f70c304514e4f59a92d9802f83b8365b25f2091716c8440c23f8a` (bản phát hành phải trùng). **Băm thư mục là băm của MỘT lệnh — ghi kèm
  lệnh, đường dẫn trong danh sách đổi là băm đổi.** Băm "của làn" ở mục này và các mục #43/#44 trên: chạy trong `build/web-mobile/assets`,
  `find <bundle> -type f | LC_ALL=C sort | xargs sha256sum | sha256sum` (đường dẫn mang tiền tố `<bundle>/`). Lệnh của lead (dùng để đối chiếu
  bản phát hành): chạy trong thư mục bundle, `find . -type f | LC_ALL=C sort | while read f; do sha256sum "$f"; done | sha256sum` (đường dẫn
  `./…`). Cùng build `65cda8e7`: `c5-xocdialivestream` = `d6c78185…` (làn) = `230cb2ef8917aabfb3efffd5ae7cd43c076e1fc3c998a6d1dac8b78cd1137821`
  (lead); `c5-xocdiajackpot` = `f32498a4…` (làn) = `24bffe426bc95ac90dc9c2ae2078b6c13321868c7cdbaa0750e26940cb8fbc15` (lead). Lead dựng
  `live-batch-3/client` = `6b2a149b` (client prod `7ecda81c` + cherry-pick `65cda8e7`), ra đúng hai băm lead trên; so `bundleVers` với site
  prod: 94 bundle, chỉ `c5-xocdialivestream` đổi (`4b53a` → `ad4f9`). Mã đã build có `onUpdateSessionSignal`,
  `setSessionId","#"+e`, `setCountDown","00"`. `c5-xocdiajackpot` giữ nguyên `f32498a4…` (build tái lập). Biên dịch thử 0 lỗi. **E2e client thật**
  (nhánh backend `game/live-c5xocdia-countdown`): vé video do bài trả, trang thế chỗ chép nguyên văn ô `#bgCountDown`, bộ nghe `messagetogame://`,
  `setSessionId`, `setCountDown` của trang operator. 321 luồng chơi **28/28**: ô hiện đúng `#9001794932185647`, đồng hồ 37 → 35, rồi `"00"` khi
  có kết quả. Phép kiểm chỉ xanh khi thấy đúng số phiên của ván; mặc định của trang là "99999". Chuyển tab **18/18**; 329 luồng chơi **32/32**.
  Không chạy đột biến build cũ (build mới đã ghi đè thư mục; mã hiển thị, không phải đường tiền).
- **Phát hành phần đồng hồ + số phiên (2026-11-18, chủ dự án chạy lệnh):** `tools/vps.sh client … --without-staging --by owner`,
  bản build `live-batch-3/client` `6b2a149b` (= `7ecda81c` đang chạy của lượt gộp batch-2 + `65cda8e7`; `dirty: false`):
  `900efcadce66bb43 → bfd8f915e78bd340`, 7 object mới (0,3 MB), 147 s. **Kiểm trên site thật:** chuỗi `/` → `index.f93c4.js` →
  `application.51b63.js` → `src/settings.47588.json` trùng từng byte bản build (sha256 `b376d1d0…`);
  `assets/c5-xocdialivestream/config.ad4f9.json` và `index.ad4f9.js` trùng từng byte. Client `main` tua tới `6b2a149b` (đã push):
  trước đó `main` đứng ở `1e2b2e25` (#39), thiếu #40–#51 dù cả loạt đã chạy prod (batch-2, release `900efcadce66bb43`).

## Xóc Đĩa Jackpot (329) — vá client #44: đăng nhập bằng phiên sảnh, ô chat, quay lại tab giữ video (2026-11-17, nhánh `live-c5xocdia/client` sau #43, commit `90c8baba` + `a30a4c25`; lead cấp số; chủ duyệt XC8)

Như #43 trên bundle `c5-xocdiajackpot`, ba chỗ khác:
- `r002/C5XDLJPLoadingView.ts` tự vẽ màn đen + vòng quay (`_blackScreen`, `_loadingNode`), không bọc `LoadingView` chung: `showAfter` gọi
  lại chính `show(e)` của nó, và một `show(e)` chờ trong cửa sổ giữ cờ màn đen `e` nó xin (`_showOwedBlack`).
- `r000/C5XDLJPGameController.ts` `closeAllConnect` giữ nguyên `stopCheckConnection()` của CẢ HAI socket như gốc của bundle này.
- Khung chat `content` của `scenes/C5XDLJPScene.scene` cũng `BOTTOM_TO_TOP` (Layout `_layoutType 2`, `_verticalDirection 0`, đọc bằng mã).
- `endpoints.json` khoá `c5-xocdiajackpot.*`: `CONFIG_URL` `/gw/live/c5/config/c5-xocdiajackpot` (`XocDiaC5JackpotConfig`, đủ 5 khoá —
  trang này không có giá trị dự phòng), `ID_DOMAIN_URL`, `SPORT_DOMAIN_URL`, `REFRESH_MONEY_API_URL`, `RANKING_URL` như #43.
- Lịch sử thay khung chat khi nối lại (`a30a4c25`): `r001/C5XDLJPChatController.ts` `onFetchChatBox`, như #43.
- Kiểm biên dịch 0 lỗi trên 5 tệp. Build `a30a4c25` cùng #43: bundle `c5-xocdiajackpot` 198 tệp, băm thư mục
  `f32498a4a38634642f94bbd14b7ad85812478369b58efec6b3cd1315ca50dbbb` (thay `b776837f…` của build `90c8baba`). E2e client thật (`E2E_GAME=329`):
  luồng chơi 30/30 (meter tới nhãn trang, slot chỉ ở kết quả, 219 → 117), chuyển tab **18/18** (câu + tip mỗi thứ một lần sau hai lần quay lại),
  bàn ảo 29/29 (ở build `90c8baba`).

## Tài Xỉu Jackpot — vá client #45: đăng nhập bằng phiên sảnh, `expireIn`, làm mới token không kẹt, khoá endpoints, chuyển tab giữ video, chat không nhân đôi khi nối lại (2026-11-17, nhánh `live-c5taixiu/client` từ `1e2b2e25` `origin/main` của repo client, commit `ceea94ff` + `d4bf01c5` + `d65dd1d2` (K5); lead cấp số; chủ duyệt Q12 "theo đề xuất" cho K4)

K1–K3, K5 kỹ thuật (§7 "được sửa thẳng"); K4 người chơi thấy khác (chủ duyệt Q12). Thiết kế: `THIET-KE-TAI-XIU-JACKPOT.md` §7; hợp đồng:
`HOP-DONG-TAI-XIU-JACKPOT.md` §1. K2, K4 cùng khuôn vá #50 của làn Rồng Hổ Live (320) — hai làn thống nhất tên và hình.

- **K1 — `assets/c5_taixiujackpot/_restored_scripts/r003/C5TXJP_Initor.ts` `getLoginInfo` (dòng 106-119):** bản gốc gọi
  `id?command=loginAccessToken` — server ta không có. Nay: lấy `localStorage.user_token` / `refresh_token` của sảnh (đọc lại, sảnh có thể đã
  làm mới), đặt `expireIn = Date.now() + 12 h` rồi `getAgentLoginAccessToken()` như gốc. **Vì sao `expireIn`:** `C5TXJP_GameBridge.expireIn`
  khởi đầu 0 và `C5TXJP_ViewController.scheduledTrackingExpiredGameToken` (dòng 586-592) kiểm mỗi 2 s sau mỗi khung 100 ⇒ không đặt thì socket
  game bị bỏ 2 s sau khi vào (khác 320: trang Rồng Hổ không gọi bộ kiểm này). 12 h = đời dài nhất của vé agent (`LiveAgentTickets`); vé hết
  sớm hơn được socket báo bằng khung 400 "Anonymous", trang quay lại đây xin vé mới. Không ghi đè token của sảnh.
- **K2 — `r003/C5TXJP_BaseHttpNetwork.ts` `sendGET` (dòng 49-79), `refreshToken` (dòng 141-168):** bản gốc (a) `retryCount` chỉ tăng — sau lần
  làm mới thứ 5 của đời trang (token truy cập sống 15 phút) mọi 500 bị nuốt, số dư đứng; (b) hết lượt thì không báo ai ⇒ `refreshMoney` kẹt
  `isRefreshingMoney`; (c) làm mới hỏng không báo về lời gọi gốc. Nay: lấy `user_token` của sảnh nếu khác (sảnh đã làm mới), không thì làm mới
  bằng `refresh_token` của sảnh; `retryCount` về 0 khi lời gọi **gốc** thành công (lời làm mới của chính nó không tính: `keepTries`, không thì
  một request server cứ trả 500 sẽ làm mới mãi); hết lượt, làm mới bị từ chối (status ≠ 0) hay không có trả lời ⇒ gọi callback lỗi của lời gọi
  gốc (`refreshToken(e, f)`). Tham số mới ở cuối, tuỳ chọn.
- **K3 — `build-templates/web-mobile/endpoints.json`** (chỉ khoá của bundle): `c5_taixiujackpot.CONFIG_URL` = `/gw/live/c5/config/c5_taixiujackpot`,
  `.STREAM_TOKEN_DOMAIN_URL` = `/gw/live/c5/stream-token` (`LiveEndpoints.StreamTokenPath`), `.GET_RANKING_DOMAIN_URL` =
  `/api100/gameapi/public/ranking?gameId=` (`C5Ranking` ở game host). Các khoá khác để `""`: CONFIG của lõi (`TaiXiuC5JackpotConfig`) mang
  ws/chat/refresh-money/phòng chat/bàn.
- **K4 — `r000/C5TXJP_ViewController.ts` `onEventGameUnfocus` / `onEventGameFocusing` / `reconnectSocketsQuietly` (dòng 226-231, 338-365):**
  gốc: mỗi lần tab hiện lại ⇒ `connectViewToGameServer` xoá iframe video, bật màn tải, xin vé video mới. Nay: ẩn ghi `hiddenAt`; hiện lại trong
  `VIDEO_KEPT_HIDDEN_MS` (2 phút) mà video đã tải ⇒ giữ iframe, bật lại tiếng nếu trình duyệt cho (`canOpenVideoSound`), vẽ lại cầu
  (`forceUpdateBetSoiCauState` — lúc ẩn `updateBetSoiCauStateWithAnimation` không vẽ mà `historyRoundInfos` vẫn nhận ván), mở lại riêng socket
  nào đã đóng, không màn tải, không vé mới; lâu hơn (hoặc chưa có video) ⇒ như gốc. Trường mới không phải `@property`; không đổi tên hàm prefab
  gọi, sự kiện, uuid.
- **K5 — `r000/C5TXJP_ChatViewController.ts` `binding` (dòng 111-125):** hộp chat là **bể cố định 20 ô** (scene có đúng 20
  `C5TXJP_ChatItemViewController`); `BACK_ROOM_DATA` gán `slice(-20)` vào ô 0..h-1 theo thứ tự trên màn hình, dòng mới (`bindingNewMessage`) xoay ô
  trên cùng xuống đáy. Lịch sử tới lại mỗi lần socket chat mở lại (quay tab: K4 mở lại socket đã rớt, `ViewController.ts:364`; > 2 phút như gốc,
  `:357`; bộ theo dõi 5 s khi socket rớt, `:834`) — phòng dưới 20 dòng (phòng mới, host vừa khởi động, bàn ảo tắt; server gửi tối đa 50:
  `LivestreamChat.HistoryLines`) thì các ô không được gán giữ chữ cũ = đúng các dòng mới nhất lịch sử vừa gửi lại ⇒ mỗi dòng, mỗi tip hiện hai lần.
  Nay: đầu `binding` xoá các ô lịch sử không lấp (`hideUIMessageNormal` + `hideUIMessageOndDealerTip`) — như lần vào đầu của trang gốc. Lead báo lỗi
  2026-11-17 (làn Baccarat 324 thấy ở các trang C5; 324 sửa kiểu khác vì bundle đó giữ mảng dòng, #48).
- **Thấy thêm, không sửa** (ngoài phạm vi): bản gốc in `user_token` và vé video ra console trình duyệt (`C5TXJP_Initor.getAgentLoginAccessToken`,
  `connectViewToGameServer` "LEXIE->token") — chỉ ở máy người chơi, không phải log server.
- **Kiểm (2026-11-17):** cú pháp `typescript 4.6.3 transpileModule` 3 tệp, 0 lỗi. Build tái lập `tools/build-web.ps1` từ `d4bf01c5`
  (`build-info.json`: dirty=false), 1 744 s, 1 lỗi atlas cc30 đã biết; editor sửa `cards.plist.meta` của cc30 lúc build — đã trả lại, không
  commit. Hiện vật `assets/c5_taixiujackpot/index.c3be4.js`: `localStorage.getItem("user_token")`, `432e5` (12 h), `sendGET=function(e,t,r,o,s,u)`,
  `refreshToken=function(e,t)` gọi `t()` khi làm mới hỏng, `VIDEO_KEPT_HIDDEN_MS`, `forceUpdateBetSoiCauState()`, `reconnectSocketsQuietly`;
  `endpoints.json` có 3 khoá trên. Băm thư mục bundle (sha256 các tệp theo tên, rồi sha256): `4849e44f474ccaad…`, 192 tệp (bản `d4bf01c5`, đã thay bởi
  bản K5 dưới đây). E2e client thật `e2e/c5taixiujackpot-local.mjs` **34/34** (bàn ảo bật: **33/33**): vào từ sảnh bằng phiên sảnh, socket còn mở qua kỳ kiểm
  `expireIn`, ẩn tab 2 s ⇒ cùng iframe + src, không vé mới, không màn tải; ẩn > 2 phút (đồng hồ trang đi trước) ⇒ vé mới, video tải lại như gốc.
  Luồng thật (video upstream, tiếng, điện thoại) chỉ xác nhận được trên prod. Phát hành: lead (cùng đợt Live), công tắc 327 vẫn đóng.
- **Kiểm K5 (2026-11-17):** chốt đỏ trước khi vá — `e2e/c5taixiujackpot-flow.mjs` thêm `chatShown()` (chữ từng ô theo thứ tự màn hình, cả nhãn tip)
  và hai bước sau (a) cắt socket game giữa ván, (b) quay tab > 2 phút: đòi `BACK_ROOM_DATA` mới có dòng + tip của người chơi, rồi mỗi thứ hiện
  đúng một lần. Trên build `d4bf01c5`: **cả hai FAIL** — lịch sử 2 dòng, màn hình 4 hàng (dòng, tip, dòng, tip); 34 bước còn lại xanh. Sau vá:
  cú pháp `typescript 4.6.3` 0 lỗi; build tái lập `d65dd1d2` (dirty=false), 1 204 s; trong bundle `binding=function(e){…this.chatItemViews.forEach(
  …i<e.length||(t.hideUIMessageNormal(),t.hideUIMessageOndDealerTip())…`. **Băm thư mục bundle mới: `dd436a910e55ecf5…`, 192 tệp — bản phát hành
  phải trùng** (thay `4849e44f…`). E2e **36/36** (bàn ảo bật: **35/35**); hai bước K5: lịch sử 2 dòng, màn hình đúng 2 hàng.
  Một lần build trước đó (cùng `d65dd1d2`) hỏng ở bước chờ: `tools/build-web.ps1` chờ MỌI tiến trình `CocosCreator` thoát, editor của làn
  khác mở 5 s sau "build success" ⇒ hết 10 phút, không ghi `build-info.json` — đã build lại, không sửa tay bản build.

## Sicbo Live — vá client #46: đăng nhập bằng phiên sảnh, URL số dư / xếp hạng từ CONFIG, chat khi lịch sử rỗng (2026-11-17, nhánh `live-sicbo/client` từ `1e2b2e25` (`origin/main` của repo client), commit `f2c9b41d` + `f7c9b0c3`; số vá lead cấp; Q10 = B của lõi Live)

Kỹ thuật, người chơi không thấy khác (CLAUDE.md §7 "được sửa thẳng"); thiết kế: `THIET-KE-SICBO-LIVE.md` §7.2, hợp đồng: `HOP-DONG-SICBO-LIVE.md` §1,
§6, §10. Cùng khuôn với làn Baccarat 324 (họ B, thống nhất 2026-11-16).

| # | Tệp | Đổi | Lý do |
|---|---|---|---|
| 1 | `assets/c5-sicbo-livestream/_restored_scripts/r000/C5SBL_Initor.ts` `getLoginInfo` | không gọi `id?command=loginAccessToken`; lấy `localStorage` `user_token`, `refresh_token` của sảnh vào `C5SBL_GameBridge`, `tokenExpireTime = Date.now() + 12 h`, rồi `getAgentLoginAccessToken()` | server ta không có lệnh này; mốc 0 làm trang xin vé agent lại sau MỖI lần nối (`C5SBL_GameController.ts` `onRemoteConfigLoaded` gán `tickingTime` từ mốc, `update` kêu vé hết khi ≤ 0 và không bao giờ giảm nó); vé sống theo login tối đa 12 h, chết sớm thì lõi gửi khung 400 ⇒ trang tự xin vé |
| 2 | `…/r000/C5SBL_Initor.ts` `parseConfig` + `…/r000/C5SBL_Define.ts` (`REFRESH_MONEY_API_URL`, `RANKING_API_URL`, `getRefreshMoneyURL`, `getFetchRankUrl`) | đọc khoá CONFIG mới `refresh_money_url`, `ranking_url` (lõi dựng từ `Platform:PublicOrigin`); không có thì như gốc | gốc dựng `sub_api_domain + <phần 2 và 3 của api_domain cắt theo dấu chấm> + đường` — không tên miền nào của ta qua được (Baccarat 324 dựng thẳng, không cần) |
| 3 | `…/r001/C5SBL_ChatController.ts` `onFetchChatBox` | luôn `loadChatHistory(this.chatArray)`, kể cả rỗng | khung chat chỉ vẽ dòng mới sau khi đã nạp lịch sử (`C5SBL_ChatView` `isUpdatable` / `is_loaded_history`): phòng chưa có dòng nào thì không bao giờ hiện dòng nào (như #36 Xóc Đĩa Live, #37 Tài Xỉu Live) |
| 4 | `build-templates/web-mobile/endpoints.json` (+ bản `_TAI_LIEU/lop-client/…`) | `c5-sicbo-livestream.CONFIG_URL` = `/gw/live/c5/config/c5-sicbo-livestream`; các khoá khác của bundle để `""` (CONFIG thắng) | HUONG-DAN-VIET-GAME-LIVE §2.8 |
| 5 | `…/r001/C5SBL_ChatController.ts` `onFetchChatBox` (đầu hàm; `f7c9b0c3`, lead yêu cầu 2026-11-17, khuôn #48 Baccarat) | ẩn mọi item của `C5SBL_ChatView.loaded_chat_items`, `is_loaded_history = false`, xoá `chatArray`, rồi mới đẩy lịch sử | mỗi lần nối lại (tab hiện lại) phòng gửi lại cả lịch sử (`BACK_ROOM_DATA`); bản gốc vẽ từng dòng ngay (`addChatMessage` khi `isUpdatable`) chồng lên các dòng đang hiện ⇒ câu và tip đã có hiện hai lần |

Không chạm: tên thuộc tính prefab, hàm prefab gọi, uuid `.meta`, sự kiện, các hàm video của #38. Ghi chú: hai bản `endpoints.json` (`build-templates`
và `_TAI_LIEU/lop-client`) khác nhau sẵn trên `origin/main` ở hai khoá Bầu Cua (`ID_DOMAIN_URL`, `SPORT_DOMAIN_URL`, #35 chỉ sửa bản build) — không sửa
ở đây, báo lead.
- **Kiểm (2026-11-17):** build tái lập `tools/build-web.ps1` từ `ffb31c06` (#46 + #47), cây sạch (`dirty: false`) — 2.515 s (lần đầu, không có
  `library/`), 1 lỗi atlas cc30 đã biết; editor ghi lại `cards.plist.meta` của Xì Hoàng Gia, đã `git checkout --`. Hiện vật: bundle
  `assets/c5-sicbo-livestream/index.9a21d.js` có `refresh_money_url`, `ranking_url`, mốc `432e5`, `_resuming`; `endpoints.json` có `CONFIG_URL`.
  Client thật cục bộ `e2e/sicbolive-local.mjs` **29/29** (vào từ sảnh bằng phiên sảnh — không yêu cầu `loginAccessToken`; số dư đọc ở refresh-money
  của CONFIG; dòng chat đầu tiên vẽ được khi phòng chưa có lịch sử; xếp hạng ở URL của CONFIG; không lỗi trang, không yêu cầu ra ngoài site) và
  `E2E_VIRTUAL=1` **28/28** (bàn ảo + khách chat, tip ảo hiện trong hộp chat).
- **Kiểm dòng 5 (2026-11-17, lead yêu cầu trước khi build client batch):** chốt e2e mới "sau khi nối lại, lịch sử thay khung: câu và tip của người chơi mỗi thứ một lần" (`e2e/sicbolive-flow.mjs`, sau bước quay lại tab) — **ĐỎ** trên bản build cũ `ffb31c06` (`index.9a21d.js`): khung hiện `["sblive0152: Bão đi ae", "Ä|sblive0152|đã tip 10K|ḥ", "Ěsblive0152: Bão đi ae", "ÄĚ|sblive0152|đã tip 10K|ḥ"]` (mỗi dòng hai lần; hai bước khác đỏ vì mật khẩu `platform_app` của cụm test dùng chung bị làn khác đặt lại — môi trường, lượt xanh chạy lại chúng). Build tái lập `tools/build-web.ps1` từ `f7c9b0c3`: `build-info.json` commit `f7c9b0c35ac54d7aa31ae9e25b4c189cce3b4eb7`, `dirty: false`, Cocos 3.6.3, `2026-11-17T03:08:46Z` → `03:29:51Z` (1.265 s); editor ghi lại `cards.plist.meta` của Xì Hoàng Gia, đã `git checkout --`. Bundle mới `assets/c5-sicbo-livestream/index.3232f.js` (sha256 `9b996db5cebf2d77…`) + `config.3232f.json` (`ca5159cbcde577ff…`), có `loaded_chat_items.forEach(…active=!1),e.is_loaded_history=!1,this.chatArray=[]` ở đầu `onFetchChatBox`; thư mục bundle 213 tệp, sha256 danh sách `sha256sum` (`./…`, `LC_ALL=C`) = `26cace3319cf3134…`. Cây build 21.514 tệp, sha256 của danh sách `sha256sum` (đường dẫn `./…` sắp `LC_ALL=C`) = `0cce3b9f810707203373fc1389acb1a46040241b6dac456513b2c9b0137ca31d`. Chốt đòi "mỗi thứ một lần" còn đúng 1,5 s sau lần thấy đầu (lịch sử có thể vẽ sau khung một nhịp). Client thật: **30/30** (chốt mới xanh: `["Ěsblive7365: Bão đi ae", "ÄĚ|sblive7365|đã tip 10K|ḥ"]`), `E2E_VIRTUAL=1` **29/29**; ba lượt giữa đỏ riêng bước ván hoàn vì 28P01 (`live-void` / `live-fake-round`, cụm dùng chung), chốt chat xanh cả ba.

## Sicbo Live — vá client #47: quay lại tab giữ video, không màn đen ngay (2026-11-17, nhánh `live-sicbo/client` sau #46, commit `ffb31c06`; chủ dự án duyệt Q10 2026-11-17, khuôn #41 Bầu Cua; số vá lead cấp)

Người chơi THẤY khác (đề xuất đã duyệt). `assets/c5-sicbo-livestream/_restored_scripts/r000/C5SBL_GameController.ts`:
- **Gốc:** ẩn tab chỉ đặt `isHidingGame` (socket vẫn mở, khung 101/104 bị bỏ); hiện tab thì hiện màn tải ngay, `cleanUpWebView` (xoá video), nối lại
  socket ⇒ khung 100 ⇒ `getLiveStreamToken` tải video từ đầu.
- **Sửa:** `onHideGame` giữ video, hẹn `VIDEO_KEPT_HIDDEN_MS` = 2 phút thì giải phóng; `onShowGame` huỷ hẹn, ẩn quá 2 phút (kiểm thêm `Date.now()`: điện
  thoại treo hẹn giờ) thì giải phóng như gốc; nối lại socket như gốc nhưng màn tải chỉ hiện nếu sau `QUIET_RECONNECT_MS` = 4 s chưa có khung 100;
  `onSubcription` xoá hẹn màn tải và KHÔNG xin vé video mới khi video còn phát (`_resuming && isLoadedWebView`); `closeGame` xoá hai hẹn. Nối lại vì im
  6 s (`reconnect`) và rời game vẫn giải phóng video như gốc. Màn tải hẹn giờ trong controller — không sửa `LoadingView` dùng chung của `base`.
- **Đường hồi:** bundle không có `video_paused_signal` (chỉ 323 có) ⇒ mốc 2 phút là đường duy nhất để video chết được tải lại.
- **Kiểm (2026-11-17, cùng bản build `ffb31c06`):** `e2e/sicbolive-flow.mjs` (video bằng vé giả trỏ trang nội bộ — broker vé tắt ở máy này): ẩn
  1,5 s rồi hiện giữa ván ⇒ khung 100 mới trả cược của mình, iframe giữ nguyên `src`, KHÔNG xin vé video thứ hai, không màn tải; ẩn "hơn 2 phút"
  (`_hiddenAt` lùi 121 s) ⇒ vé thứ hai, video tải lại.

## Baccarat Live — vá client #48: đăng nhập bằng phiên sảnh, chat lịch sử rỗng + lịch sử thay khung khi nối lại, CONFIG_URL (2026-11-17, nhánh `live-baccarat/client` từ `1e2b2e25` `origin/main` repo client, commit `5bc293c1` + `68db3ad8`; lead cấp số; Q10 = B của lõi Live)

Kỹ thuật, người chơi không thấy khác (CLAUDE.md §7 "được sửa thẳng"); thiết kế: `THIET-KE-BACCARAT-LIVE.md` §8.3, hợp đồng:
`HOP-DONG-BACCARAT-LIVE.md` §1, §7. Cùng khuôn vá #46 của Sicbo Live (họ B, đã thống nhất 2026-11-16).
- **`assets/c5_baccaratlivestream/_restored_scripts/r001/C5_Initor.ts` `getLoginInfo`:** bản gốc gọi `id?command=loginAccessToken` (ta không có).
  Nay: `localStorage.user_token` / `refresh_token` của sảnh vào `C5_GameBridge`, `tokenExpireTime = Date.now() + 12 h` (mặc định 0 làm trang xin
  vé lại ngay sau lần nối đầu: `C5_BaccaratLiveController.ts:325, 857-858`), rồi `getAgentLoginAccessToken()` như gốc.
- **`r002/C5BCL_ChatController.ts` `onFetchChatBox`:** lịch sử rỗng vẫn gọi `loadChatHistory` — hộp chat chỉ vẽ dòng mới sau khi đã nạp lịch sử
  (`C5BCL_ChatView.ts:103-110`), phòng chưa có dòng nào thì không bao giờ hiện dòng (như #36/#37/#46).
- **`r002/C5BCL_ChatController.ts` `onFetchChatBox` (`68db3ad8`, tìm ra ở G4):** lịch sử **thay** khung chat. Mỗi lần nối lại (tab hiện lại) trang
  mở chat mới và phòng gửi lại toàn bộ lịch sử; bản gốc đẩy từng dòng qua `addChatMessage`, mà hàm này vẽ ngay khi khung đã nạp lịch sử
  (`isUpdatable`) ⇒ mọi dòng đã hiện bị vẽ thêm một lần (câu và tip của người chơi x2). Nay đầu `onFetchChatBox` ẩn các item của khung, đặt
  `is_loaded_history = false`, xoá `chatArray` (dòng còn chờ nằm trong lịch sử đó) ⇒ khung về trạng thái "chưa có lịch sử" như lúc mở trang, lịch sử
  vẽ đúng một lần. Socket chat cũ vẫn được đóng như gốc (`C5_BaseWebSocketHandler.connect`) ⇒ chỉ lịch sử bị trùng. **Cùng hình ở client Sicbo
  (#46, `C5SBL_ChatController.ts:114-120, 130-137`)** — đã báo lead, làn 324 không sửa client của làn khác.
- **`build-templates/web-mobile/endpoints.json`** (+ bản `_TAI_LIEU/lop-client`): chỉ khoá `c5_baccaratlivestream.CONFIG_URL` =
  `/gw/live/c5/config/c5_baccaratlivestream`; bảy khoá kia để `""` (CONFIG của lõi thắng: `C5_Initor.ts:48-59`). **Không vá URL refresh-money /
  ranking** (khác Sicbo #46): bundle dựng thẳng `sub_api_domain + đường` (`C5BCRL_Define.ts:174-176, 190-192`), CONFIG đặt `sub_api_domain` =
  `/api100/` của lõi.
- Không đổi tên thuộc tính, hàm prefab gọi, uuid, sự kiện; biến mới không phải `@property`.
- **Build (cùng #49):** worktree `H:\client-live-baccarat` (nhánh `live-baccarat/client` @ `68db3ad8`, `library/` chép từ `H:\client-live-core-2` cùng
  gốc `1e2b2e25`), `tools/build-web.ps1` — 1.083 s, 0 lỗi builder (build trước ở `7d17970d`: 1.518 s, 1 dòng "Get Serialized JSON … failed" có sẵn).
  `build-info.json`: commit `68db3ad8ed946ab1b0400e5561bebe02c74d3aab`, `dirty: false`, Cocos 3.6.3, `2026-11-16T21:16:02Z` → `21:34:05Z`. Cây build
  21.514 tệp, sha256 của danh sách `sha256sum` (đường dẫn `./…` sắp `LC_ALL=C`) = `84e424ddf7037e08cc55b2784e5afcc34ccca33675ffcbe2fb924d062cf69369`;
  bundle `c5_baccaratlivestream` 292 tệp (`index.f0b3d.js`), băm thư mục `b3d772059bf4048bd7f216c9c669a4f440470b886f79ee6605d0a9d1ca334804` (bản
  phát hành phải trùng). Editor ghi lại `cards.plist.meta` của Xì Hoàng Gia — trả bằng `git checkout --`, không commit. Mã đã build có
  `localStorage.getItem("user_token")` + `tokenExpireTime=Date.now()+432e5`, `is_loaded_history=!1,this.chatArray=[]`, `_hiddenAt`, `_resuming`,
  `_freeVideoTimer`, `_loadingTimer`, `12e4`; `endpoints.json` có `c5_baccaratlivestream.CONFIG_URL` = `/gw/live/c5/config/c5_baccaratlivestream`.
- **Kiểm (2026-11-17, client thật cục bộ):** `e2e/baccaratlive-local.mjs` + `e2e/baccaratlive-flow.mjs` — **27/27** (không bàn ảo) và **28/28**
  (`E2E_VIRTUAL=1`): vào từ sảnh bằng phiên sảnh (không `loginAccessToken`), CONFIG + get-token, 100 đúng bàn/phòng/10 kết quả, 114 mở chat, số dư
  từ refresh-money ở `sub_api_domain` = sổ cái, video từ stream-token; ba cửa qua bảng phỉnh của trang, 103 + số dư khớp sổ; câu chat đầu tiên vẽ
  được khi phòng rỗng; tip 10K thật; "Ngưng đặt cược!" không muộn hơn giờ khoá của ta; 104 Cái 39.000 + Con Đôi 130.000, trang "+169.000"; lịch sử
  106; xếp hạng +129.000; ván hoàn (`live-void`) ⇒ 104 `win {}`, số dư về; mọi khung JSON, 0 lỗi trang, 0 yêu cầu ra ngoài site. Bàn ảo: khách
  hiện tiền + số người trên ván ta, nói và tip trong phòng, 0 dòng chat/tip/cược của họ (chốt đếm cả dòng của chính người chơi để chứng minh
  đọc thấy dữ liệu). **Đột biến:** chốt "mỗi dòng một lần sau khi nối lại" chạy trên bản build TRƯỚC `68db3ad8` ⇒ ĐỎ (câu + tip của người chơi
  hiện 2 lần), sau sửa ⇒ xanh.

## Baccarat Live — vá client #49: quay lại tab giữ video, không màn đen ngay (2026-11-17, nhánh `live-baccarat/client`, commit `7d17970d`; chủ duyệt Q14 "duyệt theo đề xuất"; lead cấp số)

Người chơi thấy khác (§7: chủ duyệt), cùng khuôn #41 (Bầu Cua) và #47 (Sicbo):
- **Gốc** (`r000/C5_BaccaratLiveController.ts:299-317`): tab ẩn ⇒ `onHideGame` XOÁ video (`cleanUpWebView`) — khác Sicbo, nơi ẩn không xoá; tab hiện ⇒
  `onShowGame` bật màn tải, xoá video lần nữa, `connect()` ⇒ khung 100 ⇒ `onSubcription` xin vé video mới, tải lại iframe.
- **Sửa:** `onHideGame` giữ video (nhạc nền của game vẫn dừng như gốc), ghi `_hiddenAt`, hẹn `VIDEO_KEPT_HIDDEN_MS` (2 phút) giải phóng video;
  `onShowGame` huỷ hẹn, ẩn quá 2 phút (kiểm thêm `Date.now()` — điện thoại treo bộ hẹn giờ) thì giải phóng ngay, `_resuming = isLoadedWebView`, màn
  tải chỉ hiện sau `QUIET_RECONNECT_MS` (4 s) bằng `setTimeout` trong controller (không sửa `LoadingView` chung của base), vẫn `connect()` như gốc;
  `onSubcription` huỷ hẹn màn tải và không xin vé video khi còn video; `closeGame` xoá hai hẹn. Bundle không có tín hiệu "video dừng" ⇒ mốc 2 phút
  là đường hồi duy nhất. `reconnect()` do im 6 s vẫn xoá video như gốc.
- Không đổi tên thuộc tính, hàm prefab gọi, uuid, sự kiện; trường mới không phải `@property`.
- **Kiểm:** cùng bản build và e2e của #48: tab ẩn 1,5 s rồi hiện giữa ván ⇒ 100 mới trả lại cược của mình, cùng URL video, KHÔNG xin vé thứ hai, không
  màn tải; tab ẩn quá 2 phút (`_hiddenAt` lùi 121 s) ⇒ vé thứ hai, video tải lại.

## Rồng Hổ Live — vá client #50: đăng nhập theo phiên sảnh, làm mới token đúng, giữ video khi chuyển tab ngắn, chat không trùng khi lịch sử gửi lại (2026-11-17, nhánh `live-rongho/client` từ `1e2b2e25` `origin/main` của repo client, commit `49f23a0d` + `87696a10` + `422f01fc`; số vá lead cấp; chủ duyệt R9 ngày 2026-11-17; build tái lập từ `422f01fc` ngày 2026-11-17 — bundle `c5-rongho-livestream` `index.b2ead.js` (trước: `99bbd` của `87696a10`), e2e client thật đạt; phát hành 2026-11-17 trong release batch `900efcadce66bb43`)

Thiết kế: `THIET-KE-RONG-HO-LIVE.md` §7; hợp đồng: `HOP-DONG-RONG-HO-LIVE.md` §1, §6, §8. Cùng khuôn với vá #45 của Tài Xỉu JP (327, họ C): hai bundle
sửa một cách.

- **K1 — kỹ thuật** (`assets/c5-rongho-livestream/_restored_scripts/r002/C5_RHLInitor.ts` `getLoginInfo`): bản gốc gọi
  `id?command=loginAccessToken` — server ta không có (Q10 = B). Nay đọc `localStorage.user_token` / `refresh_token` của sảnh vào
  `C5_RHLGameBridge` rồi `getAgentLoginAccessToken()` (khuôn #35). Không đặt `expireIn`: `scheduledTrackingExpiredGameToken`
  (`r000/C5_RHLViewController.ts:555-561`) không ai gọi trong bundle này (khác 327).
- **K2 — kỹ thuật, lỗi gốc** (`r002/C5_RHLBaseHttpNetwork.ts` `sendGET`, `refreshToken`): bản gốc làm mới xong ghi access token MỚI vào
  `refresh_token` (không phải `user_token` mà mọi lời gọi ký), nên lời gọi gửi lại vẫn token cũ ⇒ 500; `retryCount` tĩnh chỉ tăng; hết 5 lượt
  thì nhánh 500 trả về không gọi hàm lỗi ⇒ `isRefreshingMoney` kẹt ⇒ **số dư đứng im sau ~15 phút** (token của ta sống 15 phút). Nay: token
  mới vào `user_token`; token sảnh đã làm mới thì lấy luôn (không ghi ngược vào kho của sảnh); lượt thử đếm theo một chuỗi từ chối (thành
  công ⇒ về 0, trừ thành công của chính lần làm mới — `keepTries`, như #45: không thì lời gọi bị từ chối dù token mới sẽ thử mãi); hết lượt hoặc làm mới hỏng ⇒ gọi hàm lỗi của lời gọi.
- **R9 — người chơi thấy, chủ duyệt** (`r000/C5_RHLViewController.ts` `onEventGameUnfocus`, `onEventGameFocusing`, mới
  `reconnectSocketsQuietly`, `hiddenAt`, `VIDEO_KEPT_HIDDEN_MS`): bản gốc hiện lại tab ⇒ `connectViewToGameServer` xoá iframe video, màn tải,
  nối lại hai socket, vé video mới (~4 s). Nay ẩn ≤ 2 phút và video đã nạp ⇒ giữ iframe, bật lại tiếng như lúc vào, vẽ lại soi cầu từ
  `historyRoundInfos` (hoạt cảnh bị bỏ lúc ẩn), chỉ mở lại socket nào đã rớt; ẩn lâu hơn ⇒ như gốc (đường hồi; bundle không có
  `video_paused_signal`). Không đổi tên thuộc tính prefab, hàm prefab gọi, uuid, sự kiện; trường mới không phải `@property`.
- **R10 — kỹ thuật, lỗi gốc** (`r000/C5_RHLChatViewController.ts` `binding`, mới `r000/C5_RHLChatItemViewController.ts` `clearItem`; commit
  `422f01fc`, lead hỏi sau lỗi #48 của Baccarat Live): mỗi lần socket chat mở lại (tab hiện sau > 2 phút; socket đã rớt) phòng gửi lại
  `BACK_ROOM_DATA`. Bundle này vẽ chat bằng bể **20 ô cố định** (scene có đúng 20 `C5RHLChatItemViewController`), không phải danh sách nối
  thêm như 324; bản gốc chỉ ghi đè k ô đầu (k = số dòng lịch sử, `slice(-20)`), các ô dưới giữ dòng đang hiện — những dòng lịch sử cũng có ⇒
  **phòng < 20 dòng thì dòng + tip hiện hai lần** (phòng ≥ 20 dòng thì 20 ô bị ghi đè hết, sạch). Nay `binding` đi qua cả 20 ô, ô lịch sử không
  phủ tới thì `clearItem()`: dừng hoạt cảnh mờ, độ mờ 255, xoá chữ dòng và chữ tip, ẩn hình quà — như ô rỗng lúc tải trang. Dòng mới
  (`bindingNewMessage`) không đổi. Không đổi tên thuộc tính prefab, hàm prefab gọi, uuid, sự kiện.
- **endpoints.json** (chỉ khoá của bundle): `c5-rongho-livestream.CONFIG_URL` = `/gw/live/c5/config/c5-rongho-livestream`,
  `.GET_RANKING_DOMAIN_URL` = `/api100/gameapi/public/ranking?gameId=` (không nằm trong CONFIG, `r002/C5_RHLDefine.ts:129`). Còn lại `""`:
  CONFIG của lõi (`RongHoLiveConfig`) thắng.
- **Không vá** (soi theo các bẫy C5 đã gặp): video không kẹt ngoài màn hình (lộ khung theo giờ, `r000/C5_RHLLiveStreamViewController.ts:110-120`,
  không chờ tín hiệu "đã phát" — không dính lỗi #40); chat vẽ dòng mới không phụ thuộc lịch sử (`r000/C5_RHLChatViewController.ts`
  `bindingNewMessage`) — đúng ở lần tải đầu; lần lịch sử gửi lại thì không (G4 chưa kiểm đường đó) ⇒ R10 ở trên.
- **Kiểm:** `typescript.transpileModule` (TypeScript 4.6.3 của Cocos) cho 3 tệp — 0 lỗi. Build `tools/build-web.ps1` từ `87696a10`
  (`build-info.json` `dirty: false`): bundle có `VIDEO_KEPT_HIDDEN_MS`, `hiddenAt`, `reconnectSocketsQuietly`, đọc `user_token` / `refresh_token`
  của sảnh. Client thật (`e2e/rongholive-local.mjs`): 32/32, bàn ảo bật 33/33 — K1 vào bằng phiên sảnh; K2 một refresh-money trả 500 ⇒ token mới
  vào `user_token`, hỏi lại bằng nó, `isRefreshingMoney` nhả; R9 ẩn 2 s giữ nguyên iframe + nguồn, không vé, không socket game, không màn tải —
  ẩn > 2 phút như gốc. R10 (lần kiểm đầu, chỉ lần tải): chat phòng ít dòng vẽ đúng.
- **Kiểm R10** (build tái lập từ `422f01fc`, `dirty: false`, bundle `index.b2ead.js` có `clearItem` + `chatItemViews.forEach`): bước mới của
  `e2e/rongholive-flow.mjs` sau "ẩn > 2 phút" — chờ `BACK_ROOM_DATA` lần 2, đếm câu + tip của mình trên màn. **Đỏ trên build `87696a10`**:
  `{"rooms":[0,2],"ourLine":2,"ourTip":2}` (màn "câu, tip, câu, tip"). Build mới: 33/33 (`rooms [0,2]`, mỗi thứ 1 lần, 2 dòng); bàn ảo bật
  34/34 (`rooms [0,9]`, màn = đúng 9 dòng của lịch sử theo thứ tự, kể cả tràng 5 tip 5K của một khách).

## Bầu Cua Live — vá client #51: lịch sử chat thay khung khi nối lại (2026-11-17, nhánh `live-baucua/client-4` từ `0ddd5e34` (bản đang chạy prod, release `3099918fd4ab14ab`), commit `46b3e277`; lead cấp số; làn Xóc Đĩa C5 thấy lỗi, cùng hình #48 Baccarat Live và #43/#44 Xóc Đĩa C5; phát hành 2026-11-17 trong release batch `900efcadce66bb43` (live-batch-2/client, nền `0ddd5e34`))

Sửa lỗi hiển thị (mỗi dòng chat một lần — cùng ý chủ dự án đã duyệt ở #35 ngày 2026-11-13); không đổi luật, luồng màn hình hay giao diện.
- **`assets/c5-baucua-livestream/_restored_scripts/r001/C5BCLChatController.ts` `onFetchChatBox` (:72-143):** mỗi lần nối lại — tab hiện lại (#41
  nối lại hai socket sau màn hình) hoặc socket chat rớt (vòng nối lại riêng, `C5BCLChatNetworkHandler.ts:159-162`) — trang mở socket chat mới và
  phòng gửi lại TOÀN BỘ lịch sử (`BACK_ROOM_DATA` ⇒ `FETCH_CHAT_HISTORY`, `C5BCLChatNetworkHandler.ts:145-146`). Bản gốc đẩy lịch sử nối vào
  `chatArray` đang giữ rồi vẽ lại ⇒ mọi dòng đã hiện hiện thêm một lần: câu + tip của người chơi ×2 sau một lần quay lại, ×3 sau hai lần. Lỗi có từ
  bản gốc (trước #41, lúc hiện tab trang cũng nối lại cả hai socket mà controller vẫn giữ mảng cũ), không do #41. Nay đầu hàm `this.chatArray = []`
  — lịch sử thay khung; dòng tới trong lúc chờ đã nằm trong lịch sử đó (lõi trả dòng đã lưu + dòng bot trong bộ nhớ host,
  `LivestreamChat.RecentAsync`) — và `loadChatHistory` gọi cả khi lịch sử rỗng (gốc chỉ khi > 0): `C5BCLChatView.showLines([])` ẩn mọi item (#35)
  ⇒ lịch sử rỗng xoá khung.
- **Đánh đổi biết trước:** DB lỗi tạm thời lúc đọc lịch sử thì lõi chỉ trả dòng trong bộ nhớ host (`LivestreamChat.cs:272-277`) ⇒ khung chỉ còn các
  dòng đó tới lần nối lại sau (chỉ hiển thị, hiếm; như 321/324); dòng báo cục bộ "Số dư của bạn phải trên 20.000…" mất khi nối lại.
- Không đổi tên thuộc tính, hàm prefab gọi, uuid, sự kiện.
- **Build:** worktree `H:\client-live-baucua` (nhánh `live-baucua/client-4` @ `46b3e277`), `tools/build-web.ps1` — 1.084 s, 0 dòng lỗi builder
  (chạy sau khi editor của làn 321 thoát: tool từ chối khi còn CocosCreator). `build-info.json`: commit `46b3e277fdff71af696326c5546079917986bc1b`,
  `dirty: false`, Cocos 3.6.3, `2026-11-17T01:53:24Z` → `02:11:27Z`. Cây build 21.514 tệp, sha256 của danh sách `sha256sum` (đường dẫn `./…` sắp
  `LC_ALL=C`) = `2cae8eeff8f167cf7a187c3ae28de95659001613956e1706d243f99c48e47c7f`; bundle `c5-baucua-livestream` 135 tệp (`index.e6f1d.js`), băm thư
  mục (sha256 nối "đường dẫn tương đối + NUL + sha256 tệp", duyệt thư mục có sắp xếp) =
  `02a287b1f6efd9f18156f268e916cbc9f2759805c1f1ce461928935c4b9aa359` — bản phát hành phải trùng (bản prod `0ddd5e34`: `a850ac59…13db6`,
  `index.f24bf.js`). Mã đã build: `onFetchChatBox=function(t){this.chatArray=[];…` và `…loadChatHistory(this.chatArray),this.chatArray.length>this._chatLength&&…`
  (không còn `length>0&&` trước nó; hai `chatArray.length>0&&…updateChat` còn lại là `addChatMessage` / `addNotiMessage` gốc); #41 (`showAfter`,
  `_hasVideo`, `_resuming`, `_freeVideoTimer`) và #42 (bundle `tai_xiu_livestream`, `xocdia_livestream`) còn nguyên. Editor ghi lại `cards.plist.meta`
  của Xì Hoàng Gia — trả bằng `git checkout --`, không commit.
- **Kiểm (2026-11-17, client thật cục bộ):** `e2e/baucualive-local.mjs` + `E2E_FLOW=baucualive-tab.mjs`, thêm phép kiểm #51: trang nói một câu + tip
  10K trước khi ẩn tab; sau mỗi lần hiện, chờ `BACK_ROOM_DATA` của socket chat mới mang đủ câu + tip rồi đọc khung một nhịp sau (không chờ điều
  kiện: trước khi lịch sử tới khung vẫn hiện đúng 2 dòng cũ), đòi khung hiện câu rồi tip, mỗi thứ một lần, và `chatArray` giữ đúng 2 dòng. **Đỏ trên
  bản build prod `0ddd5e34`:** 18/20 — đúng 2 bước mới FAIL (khung 4 dòng sau lần quay lại thứ nhất, 6 sau lần thứ hai; `chatArray` 4 rồi 6; các
  `BACK_ROOM_DATA` mang [0, 2, 2, 2, 2] dòng). **Xanh trên `46b3e277`:** 20/20 (59 s), sau mỗi lần quay lại khung 2 dòng, `chatArray` 2 dòng, 0 lỗi trang.

## Baccarat Long Bảo — vá client #52: đăng nhập bằng phiên sảnh, làm mới token không kẹt, chat lịch sử rỗng + thay khung khi nối lại, quay lại tab giữ video, video trang operator, CONFIG_URL (2026-11-18, nhánh `live-c5longbao/client` từ `6b2a149b` (`origin/main` repo client = bản đang chạy prod), commit `b95b9917`; lead cấp số; đã phát hành 2026-11-18 trong release `6af69d92d4d1023a`)

**ĐÃ PHÁT HÀNH 2026-11-18** trong release chung `6af69d92d4d1023a` (batch-4, mục "Phát hành chung #52–#55" bên dưới).

Bundle `c5_baccaratlongbao` (gid 328, C5 họ B, bàn 77779) chưa nằm trong vá nào từ #38 tới #51. Thiết kế: `THIET-KE-BACCARAT-LONG-BAO.md` §8.3;
hợp đồng: `HOP-DONG-BACCARAT-LONG-BAO.md` §1, §6, §7, §8. Mỗi dòng chép đúng hình một vá đã duyệt cho bundle anh em, trên mã của chính bundle này.

| # | Tệp (`assets/c5_baccaratlongbao/_restored_scripts/`) | Đổi | Khuôn | Loại |
|---|---|---|---|---|
| K1 | `r001/C5_Initor2.ts` `getLoginInfo` | không gọi `id?command=loginAccessToken` (ta không có); lấy `localStorage` `user_token` / `refresh_token` của sảnh vào `C5_GameBridge`, rồi `getAgentLoginAccessToken()`. Bundle này không có `tokenExpireTime` (khác 324) ⇒ không đặt mốc; vé chết thì socket báo `"Anonymous"` / 400 | #48 (324) | kỹ thuật |
| K2 | `r001/C5_BaccBaseHttpNetwork2.ts` `sendGET`, `refreshToken` | `retryCount` về 0 khi lời gọi GỐC thành công (`keepTries` cho lời làm mới của chính nó); hết lượt / làm mới hỏng ⇒ gọi callback lỗi của lời gọi gốc; lấy `user_token` sảnh đã làm mới trước khi tự làm mới bằng `refresh_token` sảnh. Gốc: `retryCount` chỉ tăng ⇒ sau lần làm mới thứ 5 (~75 phút) mọi 500 bị nuốt, số dư đứng. Thêm `sys as ccSys` vào import | #45 K2 (327) | kỹ thuật |
| K3 | `r002/C5BCLLB_ChatController.ts` `onFetchChatBox` | đầu hàm ẩn item khung, `is_loaded_history = false`, xoá `chatArray` (lịch sử THAY khung khi nối lại — gốc vẽ chồng mỗi dòng hai lần); luôn `loadChatHistory` kể cả rỗng (gốc: phòng rỗng không bao giờ vẽ dòng mới) | #48 (324, cả hai commit) | kỹ thuật |
| K4 | `r000/C5_BaccaratLiveLongBaoController.ts` `onHideGame` / `onShowGame` / `onSubcription` / `closeGame`, hằng `VIDEO_KEPT_HIDDEN_MS` | gốc: ẩn tab chỉ tắt tiếng (giữ socket, giữ video — như Sicbo), hiện tab thì `cleanUpWebView` ⇒ 100 mới xin vé, tải lại iframe. Nay: ẩn ghi `_hiddenAt`, hẹn 2 phút giải phóng; hiện trong 2 phút ⇒ giữ iframe, `soundOn` nếu trình duyệt cho (`canOpenVideoSound`; lệnh chuẩn của trang player C5, như 320/327), `connect()` như gốc, 100 không xin vé khi `_resuming && isLoadedWebView`; quá 2 phút (kiểm thêm `Date.now()`: điện thoại treo hẹn giờ) ⇒ như gốc. `reconnect()` (im 6 s) như gốc. Bundle không có tín hiệu "video dừng" ⇒ mốc 2 phút là đường hồi | #47 (322) / #49 (324) | **người chơi thấy khác** — chủ duyệt Q11 18/11 |
| K5 | `…Controller.ts` `getLiveStreamToken`, `loadAutoSoundVideo`, `getWebViewUrl` | `loadAutoSoundVideo(token, data.url)` ⇒ `getWebViewUrl(…, livePage)`: có `livePage` (trang operator, tuyệt đối) thì dựng trên đó, giữ nguyên query của bundle (`stream-name`, `jwtoken`, **`groupID`**, `muted`, `platform`); `allow="autoplay; fullscreen; encrypted-media"` trước khi gán `url`; server cũ (không `url`) ⇒ như gốc | #38 mục 9 (324) — Lõi Live đồng ý làn làm 18/11 (`HUONG-DAN-VIET-GAME-LIVE.md` §2.10) | **người chơi thấy khác** (có video) — Q11 |
| K6 | `build-templates/web-mobile/endpoints.json` (+ bản `_TAI_LIEU/lop-client/…`) | `c5_baccaratlongbao.CONFIG_URL` = `/gw/live/c5/config/c5_baccaratlongbao`; bảy khoá kia `""` (CONFIG của lõi thắng: `C5_Initor2.ts:48-60`). Không vá URL refresh-money / ranking: dựng thẳng từ `sub_api_domain` như 324 | #48 | kỹ thuật |

- Không đổi tên thuộc tính prefab, hàm prefab gọi, uuid `.meta`, sự kiện; trường mới không phải `@property`; tham số mới luôn ở cuối, tuỳ chọn.
- **Không sửa (đề xuất riêng, chủ chọn giữ — Q9):** ván Hoà, trang gốc hiện "+cược" trên mọi ô có cược kể cả ô đôi thua (`showFinishGameFx`,
  `C5_BaccaratLiveLongBaoController.ts` `refundMoney` cho mọi ô không phải Long Bảo) — tiền thật vẫn đúng luật.
- **Kiểm (build cục bộ, chỉ để chạy e2e — KHÔNG phát hành):** `tools/build-web.ps1` trên `b95b9917` (sạch), Cocos 3.6.3, 2.293 s, builder
  "build success" 11:35:57; `build-info.json` ghi tay đúng các ô script ghi (script chờ MỌI tiến trình CocosCreator thoát, mà phiên làn 435 mở
  editor build riêng lúc 11:36 ⇒ dừng script, xem cạm bẫy ở NHAT-KY). Builder có 5 lỗi "Get Serialized JSON … failed", đều ở ảnh
  `cc-common/cc30-lobby-999/data/clientData4/smiley/*` (thư viện chép từ worktree khác), không thuộc bundle 328. Bundle `c5_baccaratlongbao`
  (254 tệp, `index.94f24.js`) có đủ dấu K1–K5 (`localStorage`, `12e4`, `_hiddenAt`, `_freeVideoTimer`, `"allow"`, `groupID`, `soundOn`,
  `is_loaded_history`); `endpoints.json` của bản build có `CONFIG_URL` K6. Băm bundle `99cf23e1e4451cda74e60e00024f4b21c14bae0fb8930509cd2775e8b481085d`
  — lệnh (chạy TRONG `build/web-mobile/assets/c5_baccaratlongbao`):
  `find . -type f | LC_ALL=C sort | while read f; do sha256sum "$f"; done | sha256sum`. Editor sửa `cards.plist.meta` (Xì Hoàng Gia) lúc
  build — đã trả lại, không commit. e2e client thật trên bản build này: `e2e/baccaratlongbao-flow.mjs` 33/33, 34/34 với bàn ảo; trên bản chưa vá thì
  ĐỎ ở bước mở game (NHAT-KY "Baccarat Long Bảo G3 + G4").

## Roulette C5 (435) — vá client #53: đăng nhập bằng phiên sảnh, làm mới token, video, quay lại tab, làm mới 9 phút giữ video, chat, endpoints (2026-11-18, nhánh `live-c5roulette/client` từ `6b2a149b` (`main` repo client), commit `787089b7` + `b12bcced` + `6f0621f7`; lead cấp số; chủ duyệt Đợt Live 2 "theo đề xuất" — RL7, RL8)

**ĐÃ PHÁT HÀNH 2026-11-18** trong release chung `6af69d92d4d1023a` (batch-4, mục "Phát hành chung #52–#55" bên dưới). Trước đó: CHỜ GÓI, công tắc 435 đóng. Bundle `c5-roullet` là nhân bản bundle
Bầu Cua Live (323) — cùng mã gốc từng dòng, đổi tên lớp — nên mang đúng bộ vá của 323 (#35, #38/#39, #41, #51) cộng sửa token của #50.
Mã: tiếng Anh, mỗi chỗ một chú thích `Patch #53`. Không đổi tên thuộc tính prefab, hàm prefab gọi, uuid, sự kiện; trường mới không phải
`@property`. Đường dẫn dưới đây dưới `assets/c5-roullet/_restored_scripts/`.

- **K1 — kỹ thuật** (`r000/C5RoulletGameController.ts` `getLoginInfo` :102-110): bản gốc gọi `id?command=loginAccessToken` — server ta không
  có (Q10 = B của lõi). Nay đọc `localStorage.user_token` / `refresh_token` của sảnh rồi `getAgentLoginAccessToken()` (khuôn #35). Không đặt
  `expireIn`: bundle không có bộ kiểm hết hạn gọi theo khung (khác 327).
- **K2 — kỹ thuật, lỗi gốc** (`r006/C5RoulletHttpNetworkHandler.ts` `sendGET` :52-86, `refreshToken` :147-167; khuôn #50 của 320): `retryCount`
  tĩnh chỉ tăng ⇒ sau lần làm mới thứ 5 của đời trang mọi 500 bị nuốt im, `refresh-money` và `get-token` đứng. Bundle này còn có vòng làm mới
  9 phút (K5) đọc lại token sảnh — có thể đã cũ — nên chạm trần sớm hơn 323. Nay: lượt thử đếm một chuỗi từ chối (lời gọi gốc thành công ⇒
  về 0; lời làm mới của chính nó không tính — `keepTries`); hết lượt hoặc làm mới hỏng ⇒ gọi hàm lỗi của lời gọi; token sảnh đã làm mới thì lấy
  luôn, không thì làm mới bằng `refresh_token` của sảnh (không ghi ngược vào kho của sảnh). Lõi trả 500 cho phiên hết (`LiveEndpoints.cs:128`).
- **K3 — video** (`r006/C5RoulletCallAPI.ts` :87-88, `r007/C5RoulletConfig.ts` `getRoulletVideoURL` :61-64, `r005/C5RoulletWebview.ts`; khuôn
  #38/#39): vé của lõi kèm trang player (`data.url`) ⇒ dùng trang đó; `GameConfigManager.allowLiveVideo` trước khi đặt `url` (iframe được tự
  phát có tiếng). L3 của thiết kế: bundle thứ 10 dùng đúng đường vé chung, lõi không đổi gì.
- **R1 — quay lại tab** (`r000/C5RoulletGameController.ts` `onHideGame` / `onShowGame` / `closeAllConnect(keepVideo)` / `reconnect`, hằng
  `VIDEO_KEPT_HIDDEN_MS` 2 phút, `QUIET_RECONNECT_SECONDS` 4; `r001/C5RoulletLoadingView.ts` `showAfter`; `r005/C5RoulletWebview.ts` `_hasVideo`;
  khuôn #41 chủ đã duyệt cho 323): bản gốc ẩn tab ⇒ xoá iframe; hiện ⇒ màn đen ngay, vé mới, dựng lại tất cả. Nay socket nối lại sau màn
  hình (màn tải chỉ khi chậm quá 4 s), video giữ nguyên; ẩn quá 2 phút thì video được giải phóng và nạp lại khi hiện.
- **R2 — làm mới 9 phút giữ video** (`r000/C5RoulletIdleDetector.ts` :28-31, mới `r000/C5RoulletGameController.ts` `renewQuietly` :154-160;
  chủ duyệt RL7; commit `b12bcced`): `RoulletIdleDetector` cứ 9 phút đóng mọi kết nối rồi đăng nhập lại (vé agent mới, socket mới) — giữ
  nguyên. Bản gốc giải phóng video (phát lại từ đầu mỗi 9 phút) và `init()` của hai socket bật màn tải đen ngay (`r006/C5RoulletNetWorkHandler.ts:110`,
  `r006/C5RoulletChatNetworkHandler.ts:85`) tới lúc socket mở. Nay `renewQuietly()`: `closeAllConnect(true)` + `showAfter(4 s)` như lần hiện
  tab ⇒ video chạy tiếp, màn tải chỉ hiện nếu socket chậm quá 4 s.
- **K4 — kỹ thuật, lỗi gốc** (`r000/C5RoulletDataManager.ts` :234-236): khung 100 mở bàn — bản gốc đọc cứng `e[0..49]` của lịch sử ⇒ lịch sử
  ngắn hơn 50 thì ném lỗi giữa chừng (không thống kê, không số người, không đọc số dư). Nay đọc tối đa số dòng có. Server gửi đủ số ván gương
  đang giữ (≤ 100); bàn mới trên prod (gương còn ít ván) thì ít hơn 50 — vá để trang không chết lúc đó.
- **K5 — kỹ thuật, lỗi gốc** (`r000/C5RoulletStatistic.ts` `onUpdateSingleRoundHistory` :100-103; commit `6f0621f7`; e2e client thật bắt
  được): khi một ván có kết quả, bản gốc lặp đủ 15 ô thống kê với `this.results[r]`; lịch sử ít hơn 15 ván ⇒ `setData(undefined)` ⇒
  `t.toString()` ném ⇒ khung 101 `result` đầu tiên của ván bị bỏ giữa chừng (bàn không nhận pha, lịch sử không thêm ván). Lỗi trang:
  "TypeError: Cannot read properties of undefined (reading 'toString')". Nay lặp tối đa số kết quả có.
- **R3 — chat** (`r001/C5RoulletChatView.ts` `showLines`, `r001/C5RoulletChatController.ts` `onFetchChatBox` :72-143, `onChatBtnClick` :237-239,
  `INSUFFICIENT_BALANCE` :202-205): (a) mỗi dòng một ô, mới nhất ở ô đầu (#35 — bản gốc vẽ "câu, tip, câu"); (b) lịch sử thay khung khi nối
  lại, lịch sử rỗng cũng xoá khung (#51 — bản gốc nhân đôi mỗi lần quay lại; ở bundle này còn mỗi 9 phút); (c) ngưỡng chat "trên 50.000"
  (`<= 5e4` chặn, cả chữ báo) — đúng luật server `LivestreamChatRules.LeastBalance 50_001` của mọi trang C5 (chủ duyệt RL8; bản gốc 20.000).
- **endpoints.json** (`build-templates/web-mobile/endpoints.json` :51-59 + bản `_TAI_LIEU/lop-client/…`, giống nhau ở các khoá này; chỉ khoá của
  bundle): `c5-roullet.CONFIG_URL` = `/gw/live/c5/config/c5-roullet` (`RouletteLiveConfig`: `api_domain`, `sport_domain`, `c5_roulletlive_ws_url`,
  `c5_chat_ws_url`, `c5_stream_token_api_url`), `.REFRESH_MONEY_API_URL` = `/api100/gameapi/public/user/refresh-money`, `.RANKING_URL` =
  `/api100/gameapi/public/ranking?gameId=` (hai khoá không nằm trong CONFIG, `r007/C5RoulletConfig.ts:35, 41`). Còn lại `""`: CONFIG thắng; trang
  không đi đường `c5_config` của get-bid (`r000/C5RoulletGameController.ts:82` đòi `c5_roullet_ws_url`, lõi không phát).
- **Kiểm:** `typescript.transpileModule` (TypeScript 4.6.3 của Cocos) cho 10 tệp — 0 lỗi; bản chép hỏng một dấu ngoặc báo 2 lỗi (phép kiểm có
  kêu).
- **Build cục bộ (chỉ để e2e, KHÔNG phát hành) — bản cuối:** worktree `H:\client-live-c5roulette` @ `6f0621f7`, `tools/build-web.ps1` —
  1.235 s. `build-info.json`: commit `6f0621f7de859481c1d031f34d77c1922a6344bd`, `dirty: false`, Cocos 3.6.3, `2026-11-18T05:24:00Z` →
  `05:44:35Z`. Nhật ký builder: 0 dòng "Get Serialized JSON"; editor ghi lại `cards.plist.meta` của Xì Hoàng Gia — trả bằng `git checkout --`,
  không commit. Bundle `c5-roullet`: 359 tệp, `index.b4cca.js`; băm theo lệnh của lead, chạy TRONG `build/web-mobile/assets/c5-roullet`:
  `find . -type f | LC_ALL=C sort | while read f; do sha256sum "$f"; done | sha256sum` =
  `11752fc417ef36511b6062dccfe0ed564fd3788903c23a7cac6c2fa2b9c5f007` (bản phát hành phải trùng khi build từ cùng commit). Mã đã build có
  `renewQuietly`, `showAfter`, `_hasVideo`, `_resuming`, `_freeVideoTimer`, `data.url`, "trên 50.000", `…500!=u)a||(n.retryCount=0)` (K2),
  `getItem("user_token");if(o&&o!=u.userToken)`, `this.statisticItemsList.length&&e<this.results.length` (K5). Bản trước, từ `b12bcced`
  (chưa có K5): `index.23c42.js`, băm `517d1a65…bf019bdd` — chỉ để đối chiếu lượt e2e đầu.
- **e2e client thật:** xem dòng G4 của `docs/THIET-KE-ROULETTE-C5.md` §10 và `NHAT-KY.md`.

## Volta (313) — vá client #54: đăng nhập bằng phiên sảnh, làm mới token sảnh khi get-token báo hết, endpoints của bundle, chat khi lịch sử rỗng + lịch sử thay khung khi nối lại (2026-11-18, nhánh `volta/client` từ `6b2a149b` (`main` repo client = bản đang chạy prod), commit `f3bc2caa` + `6fd1be0c` + `8a217f15`; lead cấp số; Q10 = B của lõi Live, chủ duyệt G0 Đợt Live 2)

**ĐÃ PHÁT HÀNH 2026-11-18** trong release chung `6af69d92d4d1023a` (batch-4, mục "Phát hành chung #52–#55" bên dưới). Trước đó: CHỜ GÓI, công tắc 313 đóng. Thiết kế:
`THIET-KE-VOLTA.md` §B.3.4, §B.5.11; hợp đồng: `HOP-DONG-VOLTA.md` §1.2, §3. Kỹ thuật, người chơi không thấy khác (CLAUDE.md §7).

| # | Tệp (`assets/volta_game/_restored_scripts/`) | Đổi | Lý do |
|---|---|---|---|
| K1 | `r005/VoltaLogin.ts` `refreshToken` | đọc access token của sảnh (`localStorage.user_token`) vào `VoltaHttpManager.userToken`, không gọi gì. Gốc: `?command=loginAccessToken` (Authorization = token sảnh), `status ≠ 0` ⇒ `?command=refreshToken` | server ta không có `loginAccessToken` (`IdentityEndpoints.cs` ⇒ "Unsupported") ⇒ bản gốc LUÔN rơi xuống `refreshToken`, đúc một access token mới mỗi lần vào game và mỗi lần nối lại toàn phần (10 s một lần khi lỗi) |
| K2 | `r004/VoltaHttpManager.ts` `getVoltaToken` (hàm mới `askVoltaToken54` cấp module) | lấy token sảnh mới nhất trong `localStorage` (sảnh tự làm mới) rồi hỏi get-token; trả lời `status 500` (access token chết: `LobbyEndpoints.Reply` "500 = làm mới access token") ⇒ làm mới bằng refresh token của sảnh (`?command=refreshToken`, không xoay refresh token ⇒ tự đăng nhập của sảnh vẫn đúng), ghi token mới vào `user_token` + `serverAccessToken` (chat đăng nhập bằng nó), hỏi get-token **một** lần nữa. Làm mới hỏng / không trả lời ⇒ trả lời đầu tiên, như bản gốc | access token sống 15 phút; get-token chạy lúc vào game, mỗi 300 s và khi tab hiện lại ≥ 15 s (`r005/VoltaLogin.ts:289-320`). Gốc chỉ làm mới ở lần nối lại toàn phần: quá 15 phút, lần hỏi 300 s để trang không có vé ⇒ lời gọi kế bị 401 ⇒ cả game nối lại. Bỏ hẳn bước làm mới (như dòng đầu của thiết kế ghi) thì sau 15 phút ở sảnh không vào được game — nên giữ, chỉ dời tới đúng chỗ cần |
| K3 | `build-templates/web-mobile/endpoints.json` (+ bản `_TAI_LIEU/lop-client/…`) | `volta_game.sbConfigUrl` = `/volta/sbconfig`, `volta_game.getSetting` = `/volta/setting?agentId=` (trang nối `32`), `volta_game.voltaStaticsTopPerfomance` = `/volta/ranking?size=10`. `volta_game.topUrl` để `""` (không ai gọi, `r001/VoltaConfig.ts:60-62`) | ba khoá đã tham số hoá qua `__EP` (`r001/VoltaConfig.ts:17`, `r005/VoltaLogin.ts:91`, `r006/VoltaHttp.ts:226`); rỗng ⇒ `khong-cau-hinh.invalid` ⇒ "Nhận cấu hình thất bại! (401)". Mọi đường khác dựng từ `setting.domains` của server (`/volta/*`) và get-bid (`sport_domain`, `ws_sport_domain`) |
| K4 | `r002/VoltaChatController.ts` `onFetchChatBox` (`6fd1be0c`) | đầu hàm ẩn mọi ô của khung, `is_loaded_history = false`, xoá `chatArray` (lịch sử THAY khung khi nối lại); luôn `loadChatHistory` kể cả rỗng | gốc chỉ nạp lịch sử khi có ≥ 1 dòng, mà khung chỉ vẽ dòng mới sau khi đã nạp lịch sử (`VoltaChatView.isUpdatable`) ⇒ phòng chưa ai nói thì câu của chính người chơi về `/ws/sport` rồi nằm mãi trong `chatArray` (e2e client thật 18/11, ĐỎ trên bản `f3bc2caa`); mỗi lần nối lại (tab hiện lại sau 15 s) phòng gửi lại cả lịch sử, gốc vẽ chồng ⇒ mỗi dòng hai lần. Khuôn #36 (306), #48 (324) |
| K5 | `r002/VoltaChatView.ts` `updateLayoutChat` (`8a217f15`) | lượt dàn khung chỉ chờ các ô **đang hiện** hết bẩn (`t.active && e.isDirty()`) | 30 ô của khung tạo ra ẩn và bẩn (`onLoad`; `VoltaChatItemView.IS_DIRTY = true`), ô chỉ xoá cờ trong `update()` của chính nó — ô ẩn không chạy `update()` ⇒ phòng có dưới 30 dòng lịch sử thì lượt dàn khung thoát sớm mãi, `is_loaded_history` không bao giờ bật, mọi dòng mới bị giữ. Phòng của nhà cung cấp luôn đủ 30 dòng; phòng của ta bắt đầu rỗng. Thấy trên client thật: sau K4 khung vẫn "bẩn, chưa nạp" với câu của người chơi bị giữ (e2e 18/11). Các khung chat C5 cùng kiểu đã có e2e phòng rỗng xanh (#48, #52) ⇒ không kẹt như vậy; `volta_balance` (325) kiểm ở G3 của 325 |

- Không đổi tên thuộc tính prefab, hàm prefab gọi, uuid `.meta`, sự kiện; hàm mới cấp module, không phải `@property`.
- **Không vá (ghi để chủ chọn):** logo đội. Feed ghi URL logo CloudFront của nhà cung cấp (ô `19`/`20`); trang tải bằng `fetch()`
  (`r006/LogoCache.ts:183-293`) ⇒ CSP `connect-src 'self'` của site chặn ⇒ ô logo giữ hình mặc định của prefab. Muốn hiện logo: nới
  `connect-src` cho CDN logo đó (Caddy, lead), không vòng qua.
- **Build cục bộ (chỉ để e2e, KHÔNG phát hành) — bản cuối:** worktree `H:\client-volta` @ `8a217f15` (thư mục `library/` chép từ
  `H:\client-live-c5roulette` cho khỏi nhập lại), `tools/build-web.ps1` — 1.114 s. `build-info.json`: commit
  `8a217f151726314907faef3550cec59fdb19e3ad`, `dirty: false`, Cocos 3.6.3, `2026-11-18T11:27:31Z` → `11:46:05Z`. Editor ghi lại
  `cards.plist.meta` của Xì Hoàng Gia — trả bằng `git checkout --`, không commit. Bundle `volta_game`: 300 tệp, `index.2bf89.js`; băm theo lệnh
  của lead, chạy TRONG `build/web-mobile/assets/volta_game`:
  `find . -type f | LC_ALL=C sort | while read f; do sha256sum "$f"; done | sha256sum` =
  `c44e29fdbb9530fc95a2f2766206ecc66c53f573bc941f55e7c6a7224364aac8` (bản phát hành phải trùng khi build từ cùng commit). Mã đã build có
  `_user_token=localStorage.getItem(f.userTokenKey)||t._user_token` và `n&&500===n.status&&r?t.send(f.refreshUrl()+r,…)` (K2),
  `t.active=!1})),e.is_loaded_history=!1),this.chatArray=[]` (K4), `return t.active&&e&&e.isDirty()` (K5); chuỗi `loginAccessToken` chỉ
  còn trong `VoltaConfig.loginUrl` (không ai gọi nữa). `endpoints.json` của bản build có ba khoá K3. Hai bản trước chỉ để đối chiếu các lượt
  e2e đầu: `f3bc2caa` (`index.2fe87.js`, băm `7d8041d3…a569dd23f`, chưa K4/K5) và `6fd1be0c` (`index.20caf.js`, băm `dcc404c1…ebf2fd4ca`,
  chưa K5) — chat ĐỎ trên cả hai.
- **e2e client thật:** `e2e/volta-local.mjs` + `e2e/volta-flow.mjs` — xem `NHAT-KY.md` "Volta 313, G3 + G4".

## Volta S (325) — vá client #55: đăng nhập bằng phiên sảnh, làm mới token sảnh khi get-token báo hết, endpoints của bundle, chat khi lịch sử rỗng + lịch sử thay khung khi nối lại, tiền mình cược không bị xoá khi vào giữa trận (2026-11-18, nhánh `volta/client` sau #54, commit `402bd350` + `e0477949`; lead cấp số; Q10 = B của lõi Live, chủ duyệt G0 Đợt Live 2)

**ĐÃ PHÁT HÀNH 2026-11-18** trong release chung `6af69d92d4d1023a` (batch-4, mục "Phát hành chung #52–#55" bên dưới). Trước đó: CHỜ GÓI, công tắc 325 đóng. Thiết kế: `THIET-KE-VOLTA.md` §B.3.4, §B.5.7, §B.5.11;
hợp đồng: `HOP-DONG-VOLTA.md` §7–§9. K1–K4 kỹ thuật, người chơi không thấy khác (CLAUDE.md §7); K5 là lỗi hiển thị của trang gốc (cùng loại
với vá chat #36/#48: trang không hiện thứ nó định hiện) — **lead/chủ xem lại** nếu coi đó là thay đổi người chơi thấy.

| # | Tệp (`assets/volta_balance/_restored_scripts/`) | Đổi | Lý do |
|---|---|---|---|
| K1 | `r003/JVoltaLogin.ts` `refreshToken` | đọc access token của sảnh (`localStorage.user_token`) vào `JVoltaHttpManager.userToken`, không gọi gì. Gốc: `?command=loginAccessToken`, hỏng ⇒ `?command=refreshToken` | như K1 của #54: server ta không có `loginAccessToken` ⇒ gốc luôn đúc một access token mới mỗi lần vào game / nối lại |
| K2 | `r003/JVoltaHttpManager.ts` `getVoltaToken` (hàm mới `askVoltaToken55` cấp module) | token sảnh mới nhất trong `localStorage` rồi hỏi get-token; `status 500` ⇒ làm mới bằng refresh token của sảnh (không xoay), ghi token mới như sảnh ghi, hỏi get-token **một** lần nữa; làm mới hỏng ⇒ trả lời đầu tiên | như K2 của #54: token sảnh sống 15 phút, get-token chạy lúc vào game và mỗi 300 s (`r003/JVoltaLogin.ts:214-227`) |
| K3 | `build-templates/web-mobile/endpoints.json` (+ bản `_TAI_LIEU/lop-client/…`) | `volta_balance.apiDomain` = `/volta-s`, `volta_balance.getTopWinning` = `/volta-s/ranking?gameId=325`, `volta_balance.getWebviewLink_4` = `/volta-s/player` | ba khoá đã tham số hoá qua `__EP` (`r003/JVoltaHttpManager.ts:479-481`, `r003/JVoltaHttp.ts:558`, `r003/JVoltaHttpManager.ts:373-381`); rỗng ⇒ `khong-cau-hinh.invalid`. `sbConfigUrl` của 325 không đọc gì (chỉ kiểm có/không, `r003/JVoltaLogin.ts:48, 162`) |
| K4 | `r001/JVoltaChatController.ts` `onFetchChatBox` | luôn `clearAllChatMessage()` rồi `loadChatHistory` kể cả rỗng | như K4 của #54: khung chỉ vẽ dòng mới sau khi đã nạp lịch sử; phòng `volta_balanced` của ta bắt đầu rỗng. Khung này **không** cần K5 của #54 (vòng dàn khung không chờ ô ẩn) — e2e: câu của người chơi hiện ngay trong phòng rỗng |
| K5 | `r001/JVoltaController.ts` `updateStatus`, nhánh `"Active"` (`e0477949`) | trận mới chỉ xoá hai cửa khi trang **đã biết một trận trước đó** (`0 != this.currentSessionId && …`) | vào (hoặc tải lại) giữa lúc cược: `fetchInformation` xoá hai cửa rồi dựng tiền của mình từ `statistics/player`, trong khi socket nhà mở song song kể trận ngay. Khung đó tới sau ⇒ `currentSessionId` còn 0 ⇒ dòng này xoá số vừa dựng: người chơi không thấy tiền mình đã cược trên trận (e2e client thật 18/11: `statistics/player` trả `awayStake 20000`, cửa được dựng lúc …10.043, bị xoá lúc …10.125 bởi `updateStatus`; ĐỎ hai lượt trên bản `402bd350`). Lúc mới vào hai cửa vừa được xoá, và `statistics/player` nói về đúng trận đang hiện |

- Không đổi tên thuộc tính prefab, hàm prefab gọi, uuid `.meta`, sự kiện; hàm mới cấp module, không phải `@property`.
- **Không vá (ghi để chủ chọn):** logo đội — như 313 (`r000/JLogoCache.ts` `fetch()` bị CSP `connect-src 'self'` chặn; feed không ghi logo thì
  trang không tải gì).
- **Phía server đi cùng (không phải vá client):** trang 325 chỉ khoá nút trên một khung `"Active"` có số đếm ≤ 0, đếm bằng giây chẵn của `[36]`
  ⇒ server báo giờ bắt đầu để khoá rơi trên giây chẵn ≥ 2 s trước giờ khoá của ta (`VoltaBalanceMatches.ShownStartOf`); và chỉ báo `"Settled"`
  khi tiền của ván ta đã COMMIT (lần hỏi số dư duy nhất của trang). `THIET-KE-VOLTA.md` §B.5.7.
- **Build cục bộ (chỉ để e2e, KHÔNG phát hành) — bản cuối:** worktree `H:\client-volta` @ `e0477949`, `tools/build-web.ps1` — 994 s.
  `build-info.json`: commit `e0477949b53f57d51f53b83d47052a152909c49f`, `dirty: false`, Cocos 3.6.3, `2026-11-18T14:28:51Z` → `14:45:25Z`.
  Editor ghi lại `cards.plist.meta` của Xì Hoàng Gia — trả bằng `git checkout --`, không commit. Bundle `volta_balance`: 168 tệp,
  `index.0e1eb.js`; băm theo lệnh của lead, chạy TRONG `build/web-mobile/assets/volta_balance`:
  `find . -type f | LC_ALL=C sort | while read f; do sha256sum "$f"; done | sha256sum` =
  `76750d3508148dc4f0299fb8bf2b1e08ac9f73473670b56bea67d239e1cac202`. Bundle `volta_game` của cùng bản build (lệnh như trên, trong
  `assets/volta_game`) = `c44e29fdbb9530fc95a2f2766206ecc66c53f573bc941f55e7c6a7224364aac8` — **trùng** bản `8a217f15` của #54: #55 không chạm
  313, build tái lập được. Mã đã build có `userToken=localStorage.getItem(s.userTokenKey)||""` (K1), `n&&500===n.status&&r?e.send(i.refreshUrl()+r,…)`
  (K2), `h&&h.clearAllChatMessage(),h&&h.loadChatHistory(this.chatArray),this.chatArray=[]` (K4),
  `e&&(0!=this.currentSessionId&&this.currentSessionId!=t.eventId&&…` (K5); chuỗi `loginAccessToken` chỉ còn trong `JVoltaConfig.loginUrl`
  (không ai gọi). `endpoints.json` của bản build có ba khoá K3. Bản trước chỉ để đối chiếu: `402bd350` (`index.14e0e.js`, băm
  `2748a577…cbb569`, chưa K5 — bước "vào lại giữa trận" ĐỎ).
- **e2e client thật:** `E2E_GAME=325 node e2e/volta-local.mjs` + `e2e/volta-s-flow.mjs` — xem `NHAT-KY.md` "Volta S 325, G3 + G4".

## Phát hành chung #52–#55 (Đợt Live 2), 2026-11-18: release `6af69d92d4d1023a`

- **Build:** nhánh client `live-batch-4/client` `09ab38d7` = `main` `6b2a149b` (#43, release `bfd8f915e78bd340`) + gộp `live-c5longbao/client`
  `b95b9917` (#52) + `live-c5roulette/client` `6f0621f7` (#53) + `volta/client` `e0477949` (#54 + #55). `build-info.json`: `09ab38d7`,
  `dirty: false`, 1.115 s. Editor sửa `cards.plist.meta` (Xì Hoàng Gia) lúc build ⇒ `git checkout --` trả lại, không commit.
- **Băm bundle** (lệnh chạy TRONG `build/web-mobile/assets/<bundle>`: `find . -type f | LC_ALL=C sort | while read f; do sha256sum "$f"; done | sha256sum`),
  khớp số các làn báo: `c5_baccaratlongbao` `99cf23e1…` (254 tệp) · `c5-roullet` `11752fc4…` (359) · `volta_game` `c44e29fd…` (300) ·
  `volta_balance` `76750d35…` (168).
- **Phát hành** (chủ dự án chạy lệnh): `tools/vps.sh client … --without-staging --by owner --note "Live wave 2 batch-4: client patches 52 53 54 55"`,
  `bfd8f915e78bd340 → 6af69d92d4d1023a`, 11 object mới (1,2 MB), 24 s. Lần chạy đầu bị từ chối "working tree is dirty" vì `.codex/`,
  `AGENTS.md` chưa track ⇒ lead cất tạm (stash có tên), chạy lại, rồi trả.
- **Kiểm trên site thật:** chuỗi `/` → `index.4a850.js` → `application.4ebe3.js` → `src/settings.cc645.json` trùng từng byte bản build
  (sha256 `2d3fa15f…`); `endpoints.json` và `config` + `index` của cả bốn bundle trùng từng byte. Client `main` tua tới `09ab38d7`, đã push.
- **Ghi nhận:** hai bản `endpoints.json` (`build-templates/` và `_TAI_LIEU/lop-client/build-templates/`) lệch nhau từ TRƯỚC lượt này: bản
  trong `_TAI_LIEU` thiếu các khoá C5 đã điền. Build dùng bản ở gốc. Chưa sửa, chỉ ghi lại.
- Cùng lượt deploy backend Đợt Live 2 (`bda2cfd2`); công tắc 313, 325, 328, 435 mở sau lượt kiểm này.

## Frankenstein (433) — vá client #56: hai effect thiếu của 7 material, bảng chọn cược chia cho 20 dòng (2026-11-19, nhánh `cc30-respin/client` từ `origin/main` `09ab38d7`, commit `e59d4a53`; số vá lead cấp; FK5 chủ dự án duyệt 2026-11-18)

**ĐÃ PHÁT HÀNH 2026-11-20** trong release chung `1c5310014702cac6` (batch-5, mục "Phát hành chung #56–#58" bên dưới). Trước đó: CHỜ GÓI. Lead gộp vào `main` của repo client; lần build kế tiếp mang theo. Không gấp cho tiền: không có vá này game vẫn
chơi đúng, nhưng 7 phần không vẽ và engine ném lỗi mỗi khung (bên dưới). Phát hành trước khi mở công tắc 433 cho người chơi thì đẹp hơn.

**Lỗi:** 7 material của `cc30-frankenstein-9765/data/shaders/` trỏ 2 effect mà dự án client không có (khảo sát ở mục #33):
`4c03be52-ebbd-4077-a7e1-5ea8228c57c9` (6 material, đều trên `sp.Skeleton`: `9765_BG`, `9765_Loading`, `9765_TransitionFG` trong scene,
`9765_TotalWin`, `9765_UI_BigWin`, `9765_UI_JackpotCharacters` trong prefab cảnh) và `9a3ff22d-a32e-4361-b9b7-8d43993aca43` (`FlashLight.mtl` trên
sprite toàn màn của `JackpotWin.prefab`, `WinEffect.prefab`). Material mất effect thì không có pass ⇒ không vẽ, và engine ném
`TypeError: Cannot read properties of undefined (reading 'localSetLayout')` ở `getDescriptorSet` **mỗi khung** (đo trên bản đang phát hành, dưới).
Thêm: `LINE_NUMBER = 25` trong khi game có 20 dòng ⇒ bảng chọn cược hiện giá xu = tổng / 25 (10.000 ⇒ 400 thay vì 500).

| # | Tệp (`assets/cc30-frankenstein-9765/`) | Thay đổi | Lý do |
|---|---|---|---|
| 1 | `data/shaders/9765_JPG_Mask.effect` + `.meta` (uuid `4c03be52-…`) | effect mới, khung `builtin-spine` 3.6.3: `USE_JPG_TEXTURE` ⇒ màu từ `JPG_Texture`, alpha từ kênh đỏ `JPG_Mask_Texture`, cùng toạ độ; rồi tô màu Spine (`TWO_COLORED`) như `builtin-spine` | 6 material Spine ảnh JPG; logic là của chính nhà cung cấp (`go88_reverse` `g9710_SoccerBeast/materials/JPG_Atlas_fae1237c.effect`, Cocos 2.x: `atlas.rgb *= jpg.rgb; atlas.a *= mask.r`) |
| 2 | `data/shaders/9765_Flash_Light/FlashLight.effect` + `.meta` (uuid `9a3ff22d-…`) | effect mới, khung `builtin-sprite`: một đốm sáng mép mềm tại `flashlightCenter`, bán kính `flashlightRadius` (toạ độ `uv0` của sprite, gốc trên trái), số mũ hình `roundness` (2, 2: elip), trong đốm màu `flashlightColor`, ngoài `borderColor`, mép `edgeSoftness` | **Không còn bản gốc** (go88 không có): đọc từ thứ điều khiển nó — `FlashLightController` đặt bốn tham số, `JackpotWin9765.ts:28-77` tween các trạng thái (đốm (0,5; 0,32) bán kính 0,35 × 0,18, viền đen alpha 220 → 255 khi đốm khép về 0 → 0; bán kính 3 × 1,5 = sáng cả sprite). Sprite là một ảnh trọn (`9765_Backgrounds/BG_A`, 720 × 1720) ⇒ `uv0` phủ 0…1 |
| 3 | `_restored_scripts/r001/GameConfig97652.ts:26` | `LINE_NUMBER` 25 → 20 | FK5: giá xu = tổng / 20 như luật in (FRIMG Info_6). Tổng cược trừ ví không đổi (= `mBet`) |

- Không đổi gì có sẵn: 4 tệp mới đúng uuid material đang trỏ, một hằng số. Không uuid, prefab, tên thuộc tính, hàm prefab gọi nào đổi.
- **Build cục bộ (chỉ để e2e, KHÔNG phát hành):** worktree `H:\client-cc30-respin` @ `e59d4a53`, `tools/build-web.ps1` — 2.876 s (nhập lại toàn bộ
  `library/`, máy đang bận). `build-info.json`: `e59d4a5360ebda9abc41739c50f532a532507dc5`, `dirty: false`, 3.6.3, `2026-11-18T19:50:47Z` →
  `20:38:44Z`. Bundle: `config.c8c72.json` có `data/shaders/9765_JPG_Mask` và `data/shaders/9765_Flash_Light/FlashLight` kiểu `cc.EffectAsset`;
  gói import `0253d019a` chứa GLSL đã biên dịch (`JPG_Mask_Texture`, `flashlightRadius`). Nhật ký builder: 1 dòng "Get Serialized JSON of
  {asset(url)} failed" ở một nhóm JSON lúc 03:29 (lần nhập đầu, như #33), 0 dòng về hai effect. Editor ghi lại `cards.plist.meta` của Xì Hoàng
  Gia — trả bằng `git checkout --`, không commit.
- **Kiểm bằng client thật** (`e2e/frankenstein-local.mjs` + `frankenstein-flow.mjs`, DB riêng trên cụm thử, backend nhánh `game/cc30-respin`):
  - **Đối chứng — bản đang phát hành** (`H:/client-cc30slot/build/web-mobile`, chưa vá): cả luồng đúng, **73/74**; bài đỏ: engine ném
    `reading 'localSetLayout'` mỗi khung từ giây 41; **48 renderer** của 7 material, **0 có pass**.
  - **Bản vá** (`H:/client-cc30-respin/build/web-mobile`, `E2E_EFFECTS=1`): **PASS 78/78**, đối soát của worker sạch, **0 lỗi trang**; 48
    renderer của 7 material (`9765_BG` 12, `9765_Loading` 8, `9765_TransitionFG` 4, `9765_TotalWin` 4, `9765_UI_BigWin` 8,
    `9765_UI_JackpotCharacters` 4, `FlashLight` 8), **48 có pass**. Ảnh: nền, nhân vật, bảng Pin, cảnh JACKPOT 15 Pin vẽ đủ.
  - Chưa xem bằng mắt hoạt cảnh đèn pin chạy theo tween (headless chỉ chụp tĩnh); chủ dự án thấy ở bước 7 của `HUONG-DAN-THU-FRANKENSTEIN.md`.
## Santa Hậu Đậu (431) — vá client #58: ba effect thiếu của 12 material (2026-11-19, nhánh `cc30-cascade/client` từ `origin/main` `09ab38d7`, commit `a8445d5b`; số vá lead cấp; SA14 chủ dự án duyệt 2026-11-19)

**ĐÃ PHÁT HÀNH 2026-11-20** trong release chung `1c5310014702cac6` (batch-5, mục "Phát hành chung #56–#58" bên dưới). Trước đó: CHỜ GÓI. Lead gộp vào `main` của repo client; lần build kế tiếp mang theo. Không gấp cho tiền: không có vá này game vẫn chơi
đúng, nhưng 12 phần không vẽ (bên dưới). Phát hành trước khi mở công tắc 431 cho người chơi thì đẹp hơn.

**Lỗi** (khảo sát ở mục #33, hợp đồng `HOP-DONG-SLOT-CC30-CASCADE.md` §3.19): 12 material của `cc30-the-xmas-bag-9780/data/anim/9780_Animation/` trỏ 3
effect mà dự án client không có ⇒ không pass ⇒ không vẽ. Cả 12 đều trên `sp.Skeleton`:
- `ccf86e34-b080-4961-b4db-05adf6d15d1c` (10 material, `JPG_Texture` + `JPG_Mask_Texture`): nút quay, chuyển cảnh vòng miễn phí, hệ số trên cây
  (`ChristmasTree.prefab`), khung hũ, bảng tổng (`TotalWinPanel.prefab`), số thắng, nổ rơi tầng (`EffectExplosion9780.prefab`), sắp vào, đường thắng
  (`Winline9780.prefab`), Santa rơi — đa số qua `g9780L.scene`;
- `3cee06de-515c-4b09-93e7-55cd32a82723` (`9780_UI_Bigwin.mtl`: thắng lớn, `WinEffect.prefab`, `9780_UI_BigWin.prefab`);
- `be29d5a6-2cc3-41f4-8c9a-4650666a3c33` (`9780_UI_Jackpot.mtl`: cảnh nổ hũ, `9780_UI_Jackpot.prefab`).

| # | Tệp (`assets/cc30-the-xmas-bag-9780/data/anim/9780_Animation/`) | Thay đổi | Lý do |
|---|---|---|---|
| 1 | `9780_JPG_Mask.effect` + `.meta` (uuid `ccf86e34-…`) | effect mới, khung `builtin-spine` 3.6.3: màu từ `JPG_Texture`, alpha từ kênh đỏ `JPG_Mask_Texture`, cùng toạ độ; rồi tô màu Spine (`TWO_COLORED`) | 10 material; logic của nhà cung cấp (`go88_reverse` `g9710_SoccerBeast/materials/JPG_Atlas_fae1237c.effect`), như `9765_JPG_Mask` của #56 — nhưng material của Santa **không đặt define** (Frankenstein đặt `USE_JPG_TEXTURE`) ⇒ hai ảnh đọc vô điều kiện |
| 2 | `9780_UI_Animation/9780_UI_Bigwin/9780_Effect/9780_UI_Bigwin.effect` + `.meta` (uuid `3cee06de-…`) | effect tối giản cùng khung: màu `baseTexture`, alpha kênh đỏ `maskTexture`, tô màu Spine; khai báo đủ `noiseTexture`, `LightOffset`, `PosUV`, `atlasSize`, `lightAlpha`, `Transition` (khối `BigWinLight`) | **Không có bản gốc** (go88 không có effect nào mang `LightOffset`, `lightAlpha`, `noiseTexture`); SA14: bỏ quét sáng. `Transition` = bậc thắng lớn 0/1/2 do `WinEffect9780.ts:480-489` `setProperty`/`getProperty` ⇒ phải khai báo để hai lời gọi đó vẫn hợp lệ |
| 3 | `9780_UI_Animation/9780_UI_Jackpot/9780_Shader/9780_UI_Jackpot.effect` + `.meta` (uuid `be29d5a6-…`) | như 2, thêm `C3_TL`, `C4_TL`, `CC_TL`, `CL_TL` (khối `JackpotLight`) | Không có bản gốc; SA14: bỏ quét sáng và dải màu |

- Cả ba giữ khai báo `cc_spriteTexture` (binding 11, như `builtin-spine` và #56) để bộ mô tả cục bộ của Spine giữ chỗ của nó.
- Đặt trong thư mục **đã có** (không thêm `.meta` thư mục nào). Không đổi gì có sẵn: 6 tệp mới đúng uuid material đang trỏ; không uuid, prefab, tên
  thuộc tính, hàm prefab gọi nào đổi.
- **Build cục bộ (chỉ để kiểm, KHÔNG phát hành):** worktree `H:\client-cc30-cascade` @ `a8445d5b`, `tools/build-web.ps1` — **BUILD OK** 2.378 s (nhập lại
  toàn bộ `library/`). `build-info.json`: `a8445d5b13b6d3e2dae117e34f0eec118b7c4ffc`, `dirty: false`, 3.6.3. Bundle: `config.ca33a.json` có
  `data/anim/9780_Animation/9780_JPG_Mask`, `…/9780_UI_Bigwin/9780_Effect/9780_UI_Bigwin`, `…/9780_UI_Jackpot/9780_Shader/9780_UI_Jackpot` kiểu
  `cc.EffectAsset` (uuid nén `cc+G40…`, `3c7gbe…`, `beKdWm…`); gói import `0d8de680d` chứa GLSL đã biên dịch của cả ba (`JPG_Mask_Texture`,
  `BigWinLight`, `JackpotLight`, `texture(maskTexture, uv0).r`). Nhật ký builder: 2 dòng "Get Serialized JSON of {asset(url)} failed" lúc nhập
  lần đầu (như #33, #56), **0 dòng về ba effect**. Editor ghi lại `cards.plist.meta` của Xì Hoàng Gia — trả bằng `git checkout --`, không commit.
- **Chưa kiểm bằng client thật** (ý chủ dự án: viết mã trước, chủ tự thử — `HUONG-DAN-THU-SANTA.md`): chưa đếm renderer có pass như #56, chưa xem bằng
  mắt. Lúc phát hành, lead đối chiếu: bundle có ba `cc.EffectAsset` trên, nhật ký builder không dòng nào về chúng; chủ dự án thấy nút quay, chuyển cảnh,
  cây hệ số, đường thắng, nổ rơi tầng, thắng lớn, cảnh nổ hũ hiện ra (trước vá: không).

## Momotaro (432) — vá client #57: sáu effect thiếu của 6 material, lệnh respin thiếu ở vòng miễn phí (2026-11-19, nhánh `cc30-respin/client` sau #56 `e59d4a53`, commit `48057256` + `90755711`; số vá lead cấp; bản vá trong plan chủ dự án duyệt 2026-11-18)

**ĐÃ PHÁT HÀNH 2026-11-20** trong release chung `1c5310014702cac6` (batch-5, mục "Phát hành chung #56–#58" bên dưới). Trước đó: CHỜ GÓI. Lead gộp vào `main` của repo client; lead xếp vào build gom sau (cùng #58). Không gấp cho tiền: không có vá này
game vẫn chơi đúng, nhưng 6 phần không vẽ (bên dưới). Phát hành trước khi mở công tắc 432 cho người chơi thì đẹp hơn.

**Lỗi:** 6 material của `cc30-momotaro-9812/data/9812-Animation/9812_SPINE_ASSETS/*/9812_Shader/` trỏ 6 effect mà dự án client không có (khảo sát ở
mục #33). Material mất effect thì không có pass ⇒ không vẽ. Đo trên bản build #56 (chưa có vá này, `e2e/momotaro-flow.mjs`, `E2E_EFFECTS=1`): 6 material,
48 lần thấy renderer, **0 có pass** (nền 16, cảnh hũ 12, tổng thắng 8, thắng lớn 4, ánh sáng thắng lớn 4, chuyển cảnh hũ 4). Khác Frankenstein: engine
không ném lỗi mỗi khung.

| # | Tệp (`assets/cc30-momotaro-9812/data/9812-Animation/9812_SPINE_ASSETS/`) | Thay đổi | Lý do |
|---|---|---|---|
| 1 | `9812_Transiton_Jackpot/9812_Shader/9812_Transiton_Jackpot_JPG_Mask.effect` + `.meta` (uuid `c6bb2669-…`) | effect Spine "JPG + mặt nạ": màu từ `JPG_Texture`, alpha từ kênh đỏ `JPG_Mask_Texture`, rồi tô màu Spine như `builtin-spine` | trang atlas duy nhất của skeleton là ảnh JPG (tệp `.png` mang đầu JPEG); logic gốc của nhà cung cấp (`go88` `g9710_SoccerBeast` `JPG_Atlas`), như #56 |
| 2 | `9812_UI_BG/9812_Shader/9812_UI_BG_JPG_Mask.effect` + `.meta` (`7af04a64-…`) | như 1 | bốn skeleton nền (Left_Side, Right_Side, Smoke, Stone) cùng một trang atlas |
| 3 | `9812_UI_Jackpot/9812_Shader/9812_UI_Jackpot_JPG_Mask.effect` + `.meta` (`1000a462-…`) | như 1 | skeleton cảnh hũ và rương hũ |
| 4 | `9812_UI_TotalWin/9812_Shader/9812_UI_TotalWin_JPG_Mask.effect` + `.meta` (`4ae22ced-…`) | như 1 | bảng tổng thắng cuối vòng miễn phí |
| 5 | `9812_UI_Bigwin/9812_Shader/9812_UI_Bigwin_Mask.effect` + `.meta` (`05dac449-…`) | như 1, tên thuộc tính của material: `baseTexture`, `maskTexture` | skeleton chữ thắng lớn |
| 6 | `9812_UI_Bigwin/9812_Shader/9812_UI_Bigwin_Light_Noise.effect` + `.meta` (`1b32cb55-…`) | effect sprite (khung `builtin-sprite`): quầng sáng quanh tâm sprite, vệt theo ảnh nhiễu `noiseTexture` đọc quanh tâm, xoay chậm theo `u_Time`, tắt hẳn trước mép sprite (không lộ hình vuông), màu theo `Transition` từ xanh lá (BIG) qua xanh lơ (MEGA) tới hồng tím (SUPER), cộng sáng lên nền | **Không còn bản gốc** (`go88` không có): đọc từ thứ điều khiển nó — `_ShaderTime` (`r000/9812_ShaderTime.ts`) đặt `u_Time` mỗi khung (0,0005 × `performance.now()`) và `Transition` khi nhận `UPDATE_TRANSITION`; `WinEffect9812` (`r001/WinEffect9812.ts:136-156, 243`) gửi 0, 1, 2 khi chữ đổi BIG → MEGA → SUPER; màu lấy từ chính chữ THẮNG LỚN / CỰC LỚN / SIÊU LỚN trong atlas `9812_UI_BigWin.png`. Sprite (1524 × 1524, sau hạt và chữ) mang trọn trang atlas làm khung — material không bật `USE_TEXTURE` nên không đọc nó |

- Bốn material 1–4 không bật define nào ⇒ effect đọc JPG luôn (khác #56, nơi material bật `USE_JPG_TEXTURE`). Năm effect Spine giống hệt nhau trừ
  chú thích và tên thuộc tính (sinh từ cùng một khuôn).
- Không đổi gì có sẵn: 12 tệp mới đúng uuid material đang trỏ. Không uuid, prefab, tên thuộc tính, hàm prefab gọi nào đổi. LF, UTF-8 không BOM.
- 🔸 **Effect 6 là thứ người chơi thấy mà không có bản gốc để so** — chủ dự án xem bằng mắt ở bước 9 của `HUONG-DAN-THU-MOMOTARO.md`; muốn màu, độ sáng
  khác thì chỉnh `bigTint`, `megaTint`, `superTint`, `intensity` (thuộc tính của effect, mặc định trong tệp).

**Thêm (commit `90755711`, chủ dự án duyệt 2026-11-19 qua lead):**

| # | Tệp (`assets/cc30-momotaro-9812/_restored_scripts/`) | Thay đổi | Lý do |
|---|---|---|---|
| 7 | `r000/FreeGameDirector9812.ts:172-177` | thêm `_playStaticImpactMultiply(t)`: `this.table.emit("PLAY_ALL_STATIC_ANIM_IMPACT_MULTIPLY")` rồi `executeNextScript(t)` — đúng thân của `r000/MainGameDirector9812.ts:80-83` | `r000/SlotGameWriter9812.ts:148-151` (`getRespinScripts`) đẩy lệnh này ở MỌI respin, kể cả trong vòng miễn phí, mà chỉ `MainGameDirector9812` có nó ⇒ mỗi respin của lượt miễn phí, bộ chạy kịch bản ghi `No command _playStaticImpactMultiply in FreeGame<FreeGame>` (lỗi console) rồi đi tiếp (`cc-common/_restored_scripts/r011/BaseDirector.ts:68`), hệ số Trĩ trên lưới không chạy hoạt cảnh tĩnh lúc respin. Tật có sẵn của client, server nào cũng gặp; người chơi thấy khác ⇒ đề xuất, chủ duyệt sửa |

- Kiểm: `e2e/momotaro-flow.mjs` với `E2E_EFFECTS=1` đòi director của chế độ miễn phí (`Director9812.gameModes[…].director`, lớp đăng ký tên
  `'FreeGame'`) có lệnh này **và** không một dòng `No command` nào — đứng được cả khi ván không có respin nào trong vòng miễn phí. Bản trước vá: đúng một
  dòng mỗi respin của lượt miễn phí (đối chứng trên bản build #56: 2 dòng ở 2 respin).
- **Build cục bộ (chỉ để e2e, KHÔNG phát hành):** worktree `H:\client-cc30-respin` @ `90755711`, `tools/build-web.ps1` — **934 s**, `build-info.json`
  `90755711b11c37e2b22ed26aba4f1692253f1fe9`, `dirty: false`, 3.6.3. Lần build đầu hỏng (`ENOENT cocos-js/cc.js`): mục `7eb5bb7e…` của kho engine dùng chung
  (`%LOCALAPPDATA%\Temp\CocosCreator\3.6.3\builder\engine`) bị sửa lúc 05:43 sáng 19/11 và mất hết tệp engine — mọi build web dùng nó đều hỏng, cả build gom
  batch-5 của lead. Lead đồng ý, mục đó chuyển sang `_broken-20261119`, builder dựng lại. **Engine dựng lại trùng nội dung bản đang phát hành**: `cc.d379b.js`
  (sha256 `d2cf8dcf…`) trùng `cc.f7deb.js` (`aa43938d2266…`) từng byte trừ tên khúc `instantiated-…` nó import; `instantiated-f2561932.js` trùng
  `instantiated-8a463fbc.js` trừ 8 byte tên `bullet.cocos-…`; `bullet.cocos-*.js` trùng từng byte; wasm cùng sha256 — tên hash của các khúc không theo
  nội dung, nên hậu tố md5 của `cc.js` đổi theo. Editor ghi lại `cards.plist.meta` của Xì Hoàng Gia như #56 — trả bằng `git checkout --`.
- **Kiểm bằng client thật** (`e2e/momotaro-local.mjs` + `momotaro-flow.mjs`, DB riêng trên cụm thử, backend nhánh `game/cc30-respin`):
  - **Đối chứng — bản build #56** (`e59d4a53`, chưa có vá này): cả luồng đúng, **75/76**, đối soát sạch; bài đỏ: 6 material, 48 lần thấy renderer, **0 có pass**.
    Lần chạy đối chứng trước đó (trước khi sửa bộ kiểm "mạng chết") có 2 dòng `No command _playStaticImpactMultiply in FreeGame` ở 2 respin của lượt miễn phí.
  - **Bản vá** (`H:/client-cc30-respin/build/web-mobile` @ `90755711`, `E2E_EFFECTS=1`): **PASS 76/76**, đối soát của worker sạch, **0 lỗi trang**:
    - 48 lần thấy renderer của 6 material (nền 16, cảnh hũ 12, tổng thắng 8, chuyển cảnh hũ 4, thắng lớn 4, ánh sáng thắng lớn 4), **48 có pass**;
    - director của vòng miễn phí có `_playStaticImpactMultiply`, 0 dòng `No command` (lần chạy này không có respin nào trong vòng miễn phí, nên kết luận
      dựa vào director có lệnh, không dựa vào việc không thấy dòng lỗi);
    - ảnh: rương hũ (`9812_UI_Jackpot_Chest`, góc trên phải) hiện ở bản vá, trống ở bản đối chứng.
  - Chưa xem bằng mắt quầng sáng sau chữ thắng lớn (ảnh chụp trúng lúc chưa hiện bảng thắng lớn) — chủ dự án thấy ở bước 9 của `HUONG-DAN-THU-MOMOTARO.md`.

## Phát hành chung #56–#58 (slot cc30), 2026-11-20: release `1c5310014702cac6`

- **Build:** nhánh client `live-batch-5/client` `a75afe41` = `main` `09ab38d7` (#52–#55, release `6af69d92d4d1023a`) + gộp `cc30-respin/client`
  `90755711` (#56 Frankenstein + #57 Momotaro, gồm sửa `_playStaticImpactMultiply` chủ duyệt 19/11) + `cc30-cascade/client` `a8445d5b` (#58 Santa).
  `build-info.json`: `a75afe41`, `dirty: false`. Editor sửa `cards.plist.meta` (Xì Hoàng Gia) lúc build ⇒ `git checkout --` trả lại.
- **Kho engine Cocos hỏng (19/11):** mục `%LOCALAPPDATA%\Temp\CocosCreator\3.6.3\builder\engine\7eb5bb7e…` mất `cc.js` (sửa lúc 05:43) ⇒ hai
  lần build ENOENT `cocos-js/cc.js`. Làn respin chuyển mục sang `_broken-20261119`, builder dựng lại; engine mới trùng từng byte bản đang phát hành
  trừ tên mảnh (`cc.f7deb.js` → `cc.d379b.js`, `instantiated-…`, `bullet.cocos-…` đổi tên; `bullet.wasm` cùng sha256).
- **Phát hành** (chủ dự án chạy lệnh): `tools/vps.sh client … --without-staging --by owner --note "batch-5: client patches 56 57 58"`,
  `6af69d92d4d1023a → 1c5310014702cac6`, 18 object mới (23,1 MB), 26 s.
- **Kiểm trên site thật:** chuỗi `/` → `index.c6a5a.js` → `application.27b7a.js` → `src/settings.37409.json` trùng từng byte bản build
  (sha256 `8561acbe…`); `endpoints.json` và `config` + `index` của `cc30-frankenstein-9765`, `cc30-momotaro-9812`, `cc30-the-xmas-bag-9780`
  trùng từng byte. Client `main` tua tới `a75afe41`, đã push.
- Backend của 412 / 433 / 432 / 431 đã chạy từ deploy `cfb8187e` (19/11 00:45Z); công tắc bốn game mở sau lượt kiểm này (2026-11-20).

## Lộc Mã Như Ý (333) — vá client #59: effect "JPG + mặt nạ" thiếu của 3 material (2026-11-21, nhánh `locmanhuy/client` từ `main` `a75afe41`, commit `788d36a7`; số vá lead cấp)

**ĐÃ PHÁT HÀNH 2026-11-21** trong release `773586a72f115761` (batch-6, mục "Phát hành #59" bên dưới). Trước đó: CHỜ GÓI. Lead gộp vào `main` của repo client; lần build kế tiếp mang theo. Không gấp cho tiền: không có vá này game vẫn chơi được, tiền đúng,
nhưng popup thắng lớn không vẽ.

**Lỗi:** 3 material của `cc30-gallop-of-prosperity-9756` trỏ effect `e08e100c-ff9b-4120-8682-383fbf687313` mà dự án client dựng lại **không có** (đã
liệt kê ở mục #33 phía trên) ⇒ material không có pass nào, không vẽ:
- `data/spines/9756_Popup_BigWin(JPEG_Atlas)/9756_Popup_BigWin.mtl` (`USE_JPG_TEXTURE`) — popup thắng lớn;
- `data_multilang/EN/spines/9756_JackpotWin(JPEG_Atlas)/9756_JackpotWin.mtl` (`USE_JPG_TEXTURE`) — cảnh nổ hũ bản EN. Ở VI, `LocalizeSpine9756`
  gỡ `customMaterial` và dùng ảnh PNG của VI (`LM:r000/LocalizeSpine9756.ts:35`) ⇒ người chơi VI không thấy lỗi ở cảnh này;
- `data/spines/JPG_Atlas/JPG_Atlas.mtl` (không define) — không prefab / scene nào trỏ tới.

| # | Commit | Tệp | Thay đổi | Lý do | Kiểm |
|---|---|---|---|---|---|
| 1 | `788d36a7` | `assets/cc30-gallop-of-prosperity-9756/data/shaders/9756_JPG_Mask.effect` + `.meta` (uuid `e08e100c-ff9b-4120-8682-383fbf687313`), `data/shaders.meta` | effect mới, chép logic `9765_JPG_Mask` của #56: `USE_JPG_TEXTURE` ⇒ màu từ `JPG_Texture`, alpha từ kênh đỏ `JPG_Mask_Texture`; không define ⇒ ảnh atlas của skeleton như `builtin-spine`; rồi tô màu Spine (`TWO_COLORED`) | 3 material trên | e2e (dưới) |

- **Logic lấy từ đâu:** effect gốc của nhà cung cấp (`go88_reverse` `g9710_SoccerBeast/materials/JPG_Atlas_*.effect`, Cocos 2.x), đã dựng ở #56 cho
  Frankenstein — cùng định nghĩa uniform và define với material của bản này. Không uuid, prefab, script, tên thuộc tính nào đổi.
- **`DEFAULT_LANGUAGE = "EN"`** (`LM:r001/GameConfig9756.ts:29`, lead cho phép đổi nếu client hiện tiếng Anh): **không đổi**. Scene tải `g9756-VI`
  đặt ngôn ngữ tài nguyên VI (`AssetLangController9756.language "VI"`); trên client thật mọi chữ của game là tiếng Việt và lệnh `ng` gửi `l: "VI"`.

Build: worktree `H:\client-locmanhuy`, `tools/build-web.ps1` — 1.262 s (nhập lại toàn bộ `library/`), `build-info.json`: `788d36a7`, `dirty: false`;
nhật ký builder 0 dòng `-error`. Bản build: `assets/cc30-gallop-of-prosperity-9756/config.cec3a.json` có `data/shaders/9756_JPG_Mask`. Editor ghi lại
`cards.plist.meta` của Xì Hoàng Gia — trả về bằng `git checkout --`, không commit.

Kiểm bằng client thật trên máy này (`e2e/locmanhuy-local.mjs` + `e2e/locmanhuy-flow.mjs`, `E2E_EFFECTS=1`; DB riêng trên cụm thử, backend
`game/locmanhuy`, site HTTPS như Caddy, Chrome headless swiftshader):
- **Bản vá: PASS 81/81**, đối soát sạch. Renderer của `9756_Popup_BigWin` thấy 24 lần đo, **24/24 có pass**.
- **Đối chứng — bản `main` `a75afe41`** (`C:\SourceCode\Client\build\web-mobile`, chưa có vá này; cùng flow, cùng backend): **80/81**, đỏ duy nhất
  ở bước #59 — 24/24 renderer của `9756_Popup_BigWin` **0 pass**. Không có lỗi trang nào ở cả hai bản.

Phát hành: lead gom cùng các vá nhỏ kế tiếp (dấu CHỜ GÓI), sau khi chủ dự án đồng ý.

## Phát hành #59 (Lộc Mã Như Ý), 2026-11-21: release `773586a72f115761`

- **Build:** nhánh client `live-batch-6/client` `f94415a8` = `main` `a75afe41` (#56–#58, release `1c5310014702cac6`) + `locmanhuy/client`
  `788d36a7` (#59). `build-info.json`: `f94415a8`, `dirty: false`; engine `cc.d379b.js` không đổi. Editor sửa `cards.plist.meta` (Xì Hoàng Gia)
  lúc build ⇒ `git checkout --` trả lại.
- **Phát hành** (chủ dự án chạy lệnh): `tools/vps.sh client … --without-staging --by owner --note "batch-6: client patch 59"`,
  `1c5310014702cac6 → 773586a72f115761`, 8 object mới (1,0 MB), 23 s.
- **Kiểm trên site thật:** chuỗi `/` → `index.2b837.js` → `application.94e14.js` → `src/settings.37839.json` trùng từng byte bản build
  (sha256 `e84d5315…`); `endpoints.json` và `config` + `index` của `cc30-gallop-of-prosperity-9756` trùng từng byte. Client `main` tua `f94415a8`.
- Backend 333 chạy từ deploy `b8054ddd` (2026-11-20 21:05Z); công tắc 333 mở sau lượt kiểm này.

## Slot (QA prod 21–22/11) — vá client #60a–#60h: nhãn hũ, tiền thắng sau đăng nhập lại, token popup REST, lỗi trang khi về sảnh, lịch sử, trần X2 Thần Tài (2026-11-22, nhánh `qa-slot/client` từ `origin/main` `2515b95d`, tip `25bf8991`; số vá lead cấp; nguồn: `H:\qa-slot\qa-out\client-batch.md` dòng 2, 3, 4, 6–11)

**ĐÃ PHÁT HÀNH 2026-11-22** trong release `016ea522419fe538` (batch-7, mục "Phát hành #34 + #60a–#60h" bên dưới). Trước đó: CHỜ GÓI. Client `main` tua `25bf8991`. Không gấp cho tiền: không vá nào chạm đường tiền; tiền trên
server đúng ở mọi ca QA. Mọi vá là lỗi kỹ thuật hoặc lỗi của bản dịch ngược (CLAUDE.md §7 "được sửa thẳng"); không uuid, prefab, tên thuộc tính
prefab, tên hàm prefab gọi, tên sự kiện nào đổi (chỉ thêm trường mới `resultReceived`, `firstFreePage` trên lớp — prefab không biết chúng).
Dòng 4 (Thần Tài X2 lần thắng 5) chủ dự án duyệt 2026-11-22 ⇒ #60h. Không làm: dòng 5 (Mini Poker `onMachineStopped` 3 lần — thấp).

| # | Commit | Tệp:dòng (sau vá, gốc `assets/`) | Thay đổi | Lý do | Kiểm |
|---|---|---|---|---|---|
| 60a | `8f19a3da` | `slot_mnpk/…/MiniPokerGameView.ts:342`; `slot_kimcuong/…/KimCuongGameView.ts:386`; `dragonball/…/DragonBallGameView.ts:391`; `slot_trenduoi/…/TrenDuoiGameView.ts:536`; `slot_thantai/…/ASFullScreenGameView.ts:694`; `slot_thuycung/…/MIBFullScreenGameView.ts:767, 791`; `slot_avenger/…/DiabloFullScreenGameView.ts:673, 697`; `slot_haitac/…/BigCityFullScreenGameView.ts:752, 776` (tất cả `_restored_scripts/r000`) | hàm `progress` của tween nhãn hũ (và nhãn hũ sảnh ở 4 slot lớn): `var v = start + (end - start) * ratio`, gán nhãn (và `jackpot_amount` / `lobbyJackpots`) bằng `v`, `return v` | Cocos 3.6 gọi `progress(start, end, current, ratio)` với `current` = giá trị **bước trước**; nhãn dừng thiếu một bước (~0,1–0,3 %) vì không có `.call` cuối ghi số đúng | grep bản build (dưới); quét: tween tiền thắng (`lbl_result_amount`) và popup nổ hũ (`…NoHuView`) đã có `.call` cuối ghi số đúng ⇒ không sửa; Trên Dưới (206) cùng hình ⇒ sửa |
| 60b | `0a0b42c5` | `slot_kimcuong/_restored_scripts/r000/KimCuongGameView.ts:121, 129-130, 270, 309`; `dragonball/_restored_scripts/r000/DragonBallGameView.ts:117, 129-130, 266, 314` | trường `resultReceived` (đặt `false` ở `spin`, `true` ở `receiveData`); `forceMachineStop` không huỷ khi kết quả lượt này đã về | `onMinigameLoggedIn` gọi `forceMachineStop()` ⇒ `stop([])` xoá `moneyExchange`/`rewards` và đặt cờ `forceStop` ⇒ cuộn dừng đúng lưới nhưng không hiện tiền thắng, không vẽ dòng (QA C11b 202 lượt 110092, 219 lượt 110294). Chưa có kết quả (mất câu trả lời, hoặc server trả `mgs` lỗi) ⇒ như cũ | grep bản build |
| 60c | `29f2cb31` | `cc-common/_restored_scripts/r000/globalNetwork.ts:61-65` | `getToken()` trả `MessageManager.playerStateInfo.getToken()` (token socket đã gia hạn), chưa có thì token lúc tải | `game-network` nhận `update-token` chỉ ghi vào `playerStateInfo` (`_chunks_common/game-network.ts:937-940`, `auth/token/login` đặt nó trước — server trả lại nguyên token); `globalNetwork.setToken` không ai gọi ⇒ popup lịch sử cược / lịch sử hũ (`r006/SlotBetHistory.ts:89`, `r007/SlotJackpotHistory.ts:114`, các `SlotBetHistoryDetail*`) gửi token lúc tải ⇒ 401 sau 15 phút. `game-network` là chunk dưới cc-common, **không với tới** `globalNetwork` ⇒ cắm ở cc-common, đọc trạng thái game-network đã giữ | grep bản build. Ảnh hưởng thêm: `globalNetwork.initGame` (BT game cc30, `r025/BTDirector.ts:293`) nay nhận token mới nhất thay token lúc tải — cùng một đăng nhập, server nhận cả hai (`Cc30Tokens`) |
| 60d | `5e78b76a` | `cc30-tuthanthu-9948/_restored_scripts/r001/EffectAnimals9948.ts:80, 96, 126, 138, 158, 189, 209, 222`; `AnimalsContoller9948.ts:145` | `findSpineData` trả `null` khi không còn spine database; `setEggActiveFeature` / `setEggFlyingPrepareFeature` / `updateLastPositionFeature` không làm gì khi đó; callback fade-out của `playSkills` và bước tween nổ trứng bỏ qua khi không có dữ liệu | về sảnh tắt `SpineSkeletonDatabase` (`onDisable` ⇒ director `spineSkeletonDatabase = null`) trước khi node bị huỷ; tween `tweenShow` và callback `playSkills` vẫn chạy ⇒ `TypeError … reading 'getSpineSkeletonData'`, một lần treo trang (QA d/411 guardian→drop→rejoin). `onDestroy` (`stopAllByTarget(this.node)`, `AnimalsContoller` dừng tween trứng/tia) đến quá muộn nên không phải chỗ vá | grep bản build. Đang chơi DB luôn có ⇒ màn hình không đổi |
| 60e | `cd26f3f5` | `cc30-the-xmas-bag-9780/_restored_scripts/r006/SlotTablePayline9780.ts:356, 390, 529` | `createAnimSymbolCascadeByColRow`: `createIdleSymbol` trả `null` ⇒ `return null`; cùng hình: `createAnimFollowSymbol` trả `{idleSymbol: null, multiplier: null}` (nơi gọi đã kiểm), `createIdleSymbols` chỉ ẩn ký hiệu tĩnh khi có ký hiệu động | `createIdleSymbol` trả `null` khi pool không cho object (QA d/431 resume sau rớt mạng) rồi `S.getPosition()` ⇒ TypeError giữa lượt rơi | grep bản build |
| 60f | `c07d6324` | `cc30-lan-sinhphu-quy-9738/_restored_scripts/r004/SlotTableHistoryDetail9738.ts:103-105` | điều kiện Wild vàng: `o > 0 && o < matrixFormat.length - 1` (thay `matrixFormat[o] - 1` — số hàng của cột) | chi tiết lịch sử vòng miễn phí không vẽ Dải Vàng `KS` ở cột 4; bàn chơi thật dùng `e > 0 && e < reels.length - 1` (`r005/SlotTable9738.ts:99`). Lỗi bản gốc, `HOP-DONG-SLOT-CC30-WAYS.md` §2.12 mục 2 | grep bản build |
| 60g | `33f2b9a9` | `cc30-haunted-pumpkins-9801/_restored_scripts/r004/SlotTablePayline9801.ts:266-269`; `r003/TableHistoryDetail9801.ts:49, 62-63, 208` | `resetSymbolPaylines` kiểm `"function" == typeof reset` (như `putAllObjectsIntoPool`, `StickyWild9801` đã làm); tiêu đề "Free N" đếm từ mục `free` đầu tiên của chỉ số cuộn (`firstFreePage`) | (1) ký hiệu dòng thắng tạo ẩn dưới holder ẩn chưa chạy `onLoad` ⇒ chưa có `node.reset` ⇒ `n.reset is not a function` khi về sảnh giữa vòng miễn phí (QA c/429, 1/2); (2) tiêu đề in chỉ số cuộn: có respin trước vòng miễn phí thì lượt miễn phí đầu ghi "Free 2" (lỗi bản gốc). Không respin ⇒ y như cũ | grep bản build |
| 60h | `25bf8991` | `slot_thantai/_restored_scripts/r000/ASX2View.ts:27-28, 130-131, 176-178` | hằng `X2_MOST_WINS = 5`; `open` đặt `wins = 0`; mỗi lần thắng `wins + 1`, nút "Tiếp" (`btn_play`) chỉ hiện khi `wins < X2_MOST_WINS` — đúng hình #34 P7 của Hải Tặc (`BigCityX2View.ts:27-28, 111-112, 161-163`, trần 3) | server trả phiên X2 vào ví ở lần thắng thứ 5 (`ThanTaiMachine.X2`, `Gamble(mostPicks: 5)`); client vẫn hiện "Tiếp", lần 1306 kế bị từ chối khi tiền đã ở ví. Nay ở lần thắng 5 chỉ còn "Dừng" (1309 + bảng tổng kết như trước). Người chơi thấy khác ⇒ chủ dự án duyệt 2026-11-22 | grep bản build |

- **Chưa sửa, cùng gốc với 60g(2) (người chơi thấy — lead hỏi chủ):** nút trang `PrevPageBtn` / `NextPageBtn` của tab Free
  (`r003/TableHistoryDetail9801.ts:65-66`, `:222`) cũng so `currentFreeGamePage` (chỉ số cuộn) với số trang Free tính từ 1 ⇒ khi có respin trước
  vòng miễn phí, "sau" có thể ẩn sớm một trang, "trước" không tắt ở lượt miễn phí đầu. Chưa thấy trên QA; không sửa vì đổi luồng bấm.
- **Quét cùng hình, không sửa:** tween nhãn hũ ngoài slot (`base/r001/JackpotItemView.ts`, `…LiveJackpotNumberView`) và helper `cc-wrap-func`
  đã có `.call` cuối ghi số đúng. `findSpineData` không kiểm null còn ở các thành phần khác của Tứ Thần Thú (`EffectTable9948`, `WinEffect9948`, …)
  — QA chỉ thấy lỗi ở `EffectAnimals9948`; `StickyWild9801.ts:375` gọi `reset()` trên ký hiệu dính đang hiện (đã `onLoad`).

Build: `C:\SourceCode\Client` (nhánh `qa-slot/client`), `tools/build-web.ps1`, hai lần: `33f2b9a9` (#60a–#60g) 1.039 s, rồi `25bf8991` (+#60h) 1.792 s — `build-info.json`: `25bf8991`, `dirty: false`; nhật ký builder `temp/builder/log/web-mobile11-22-2026 05-00.log` (lần đầu `…02-30.log`) **0 dòng lỗi** (chỉ cảnh báo cũ: tham chiếu vòng, trùng URL tải), "build success". Bản build để nguyên ở `C:\SourceCode\Client\build\web-mobile` (lần build kế sẽ ghi đè). Editor ghi lại `cards.plist.meta` của Xì Hoàng Gia — trả bằng `git checkout --`, không commit. Chưa chạy e2e (chủ tự thử trên prod sau phát hành).

Grep bản build (`build/web-mobile`), một chuỗi đặc trưng mỗi vá:
  - #60a: `var X=start+(end-start)*ratio;return null!=…lblJackpot…(Math.floor(X))…,X` — `slot_mnpk/index.f9f1a.js`, `slot_kimcuong/index.28b1c.js`,
    `dragonball/index.87af3.js`, `slot_trenduoi/index.11fd8.js`, `slot_thantai/index.da7d5.js` mỗi tệp 1; `slot_thuycung/index.f0478.js`, `slot_avenger/index.1df76.js`, `slot_haitac/index.b136a.js` mỗi tệp 2
    (nhãn hũ + nhãn hũ sảnh) — đủ 11 chỗ.
  - #60b: `resultReceived` — `slot_kimcuong/index.28b1c.js`, `dragonball/index.87af3.js`.
  - #60c: `playerStateInfo.getToken()||` — `cc-common/index.238a4.js`.
  - #60d: `spineSkeletonDatabase;return X?X.getSpineSkeletonData` — `cc30-tuthanthu-9948/index.9544f.js`.
  - #60e: `idleSymbol:null,multiplier:null` — `cc30-the-xmas-bag-9780/index.e50a1.js`.
  - #60f: `matrixFormat.length-1` — `cc30-lan-sinhphu-quy-9738/index.a2165.js`.
  - #60g: `"function"==typeof X.reset&&X.reset()` và `firstFreePage` — `cc30-haunted-pumpkins-9801/index.8c2ac.js`.
  - #60h: `this.wins=(this.wins||0)+1,this.btn_play.node.active=this.wins<5` — `slot_thantai/index.da7d5.js`.

## Phát hành #34 + #60a–#60h (QA slot), 2026-11-22: release `016ea522419fe538`

- **Build:** client `main` `25bf8991` = `2515b95d` (gộp lại #34 của `bigslot/client-2`, đã phát hành 08/11 từ nhánh nhưng rơi khỏi `main`)
  + `qa-slot/client` (#60a–#60h). `build-info.json`: `25bf8991`, `dirty: false`.
- **Phát hành** (chủ dự án cho phép, lead chạy bằng Git Bash): `tools/vps.sh client … --without-staging --by owner --note "batch-7: client patches 34 60a-60h (slot QA)"`,
  `773586a72f115761 → 016ea522419fe538`, 21 object mới (5,1 MB), 24 s. Bẫy: gõ `bash tools/vps.sh` trong **cmd** gọi bash của WSL
  (`C:\Windows\System32\bash.exe`), git trong WSL thấy mọi tệp lệch CRLF ⇒ "working tree is dirty" dù repo sạch — chạy bằng Git Bash.
- **Kiểm trên site thật:** 34/34 tệp trùng từng byte bản build: `index.html` (sha256 `15a04ae6…`), `index.70908.js`, `application.c8fb4.js`,
  `src/settings.d642d.json` (`3614cca9…`), `src/import-map.d40eb.json`, `build-info.json`, cùng `config` + `index` của 13 bundle đổi
  (`slot_mnpk`, `slot_kimcuong`, `dragonball`, `slot_trenduoi`, `slot_thantai`, `slot_thuycung`, `slot_avenger`, `slot_haitac`, `cc-common`,
  `cc30-tuthanthu-9948`, `cc30-the-xmas-bag-9780`, `cc30-lan-sinhphu-quy-9738`, `cc30-haunted-pumpkins-9801`).

## Bí Ngô (429) — vá client #60i: lật trang tab Free ở chi tiết lịch sử khi có respin trước vòng miễn phí (2026-11-22, nhánh `qa-slot/client-2` từ `origin/main` `25bf8991`, commit `3b5b6c18`)

**ĐÃ PHÁT HÀNH 2026-11-25** trong release `594955fd771aee36` (batch-8, mục "Phát hành #60i, #61, #62, #63, #63b" bên dưới). Trước đó: CHỜ GÓI (chủ dự án chọn 2026-11-22: đi cùng lần build client kế). Đã gộp client `main` `3b5b6c18`. Chủ dự án duyệt vá 2026-11-22 (người chơi thấy khác: chỉ trong popup lịch sử).

- **Nguyên nhân:** `currentFreeGamePage` là chỉ số scroll (`pageIndex`), không phải thứ tự trong các lượt free (`SlotBetHistoryDetail9801.ts:116-121`, `:40-45`).
  Respin chỉ có ở lượt trả tiền (`BiNgoFrames.cs:168-178`) ⇒ các mục free là đuôi scroll. Bản gốc so Next với *số* lượt free và chỉ ẩn Prev
  ở chỉ số 1 ⇒ có k respin thì Next mất sớm k trang, Prev lùi ra bước respin (tiêu đề "Respin 0:" trong tab Free).
- **Thay đổi** (`cc30-haunted-pumpkins-9801/_restored_scripts/r003/TableHistoryDetail9801.ts`): trường thường `lastFreePage` (`:50-51`, không phải
  `@property`); `:66-72` Next bật khi `currentFreeGamePage < lastFreePage`, Prev bật khi `> firstFreePage`; `onPrevPage` (`:228-229`) ẩn Prev khi
  `<= firstFreePage`. Tiêu đề #60g giữ nguyên; cc-common không đổi.
- **Kiểm:** harness Node (esbuild) chạy mã thật của `SlotBetHistoryDetail9801` + `TableHistoryDetail9801` + lớp gốc cc-common, giả `cc`:
  scroll 0 / 1 / 2 respin × 4 lượt free — `origin/main` ĐỎ ở 1 và 2 respin, bản vá ĐẠT cả ba; ca không respin giống hệt bản gốc. Chưa thử trên client thật.
- **Grep bản build:** `lastFreePage` trong `cc30-haunted-pumpkins-9801/index.*.js`.
- **Không làm (chờ chủ):** Mini Poker `onMachineStopped` chạy 3 lần mỗi lượt (`MiniPoker_SlotMachineColumn.ts:148-155`, 3 item mỗi cột đều gọi
  `onStopped`) ⇒ tiếng thắng và nhạc nổ hũ phát 3 bản chồng, 3 yêu cầu REFRESH_MONEY mỗi lượt. Sửa về một lần thì hai tiếng đó nhỏ đi (người chơi nghe khác) ⇒ chủ dự án chọn 2026-11-22: **giữ nguyên như bản gốc**.

## Nạp / rút — vá client #61: rút không còn sàn riêng của client, mức tối thiểu là của server (2026-11-22, nhánh `naprut/client` từ `origin/main` `3b5b6c18`, commit `a318f6a6`)

**ĐÃ PHÁT HÀNH 2026-11-25** trong release `594955fd771aee36` (batch-8, mục "Phát hành #60i, #61, #62, #63, #63b" bên dưới). Trước đó: CHỜ GÓI (đi cùng lần build client kế). Chủ dự án chốt 2026-11-22: "bỏ phần client, theo 50K từ server"
(người chơi thấy khác: rút được từ mức server cho phép thay vì từ 200.000).

- **Nguyên nhân:** `NganHangCashoutView.ts:133` (bản gốc) chặn mọi lệnh rút dưới 200.000 trước khi hỏi server ("Số tiền rút tối thiểu là
  200,000 VNĐ") ⇒ mức rút tối thiểu 50.000 chủ đặt trong cài đặt admin (`game.money_request_settings`, `THIET-KE-NAP-RUT.md` §4) không
  có tác dụng.
- **Thay đổi** (`lobby/_restored_scripts/r004/NganHangCashoutView.ts:132-137`): nút Rút gọi thẳng `requestRutTien()`. Các chặn khác giữ
  nguyên (trống, không phải số, quá số dư — `requestRutTien`). Dưới mức tối thiểu, server trả `status 1` + "Số xu rút tối thiểu là 50.000."
  và client hiện nó như mọi lời từ chối (`responseRutTien`, `showMessage`).
- **Kiểm:** quét `200000`/`200,000` trong `lobby` + `base`: không còn sàn nào khác. e2e `e2e/naprut-flow.mjs` bước "Least" tự nhận ra bản có
  #61 (phiếu đi, server từ chối, không giữ gì) hay bản trước #61 (client tự chặn); lượt 2026-11-22 chạy bản build trước #61. Chưa thử trên
  bản build có #61.
- **Grep bản build:** chuỗi `Số tiền rút tối thiểu là 200,000` KHÔNG còn trong `lobby/index.*.js`.
- **Không làm (chủ: để sau):** tab "Thẻ cào" ở màn rút ném `TypeError` khi không có thẻ (`TheCaoCashoutView.ts:174-178`).

## Nạp / rút — vá client #62: lịch sử rút hiện mã giao dịch của server và "Rút tiền" (2026-11-23, nhánh `naprut/client-62` từ `origin/main` `a318f6a6`, commit `c8ce3f27`)

**ĐÃ PHÁT HÀNH 2026-11-25** trong release `594955fd771aee36` (batch-8, mục "Phát hành #60i, #61, #62, #63, #63b" bên dưới). Trước đó: CHỜ GÓI (đi cùng #60i + #61 ở lần build client kế; lead giữ số). Lead gộp 2026-11-23: client `main` tua `a318f6a6` → `c8ce3f27`, đã push. Chủ dự án chốt 2026-11-23: mã giao dịch không
còn `#1, #2, #3` mà mỗi lệnh một mã kiểu `5JH4XR` (`THIET-KE-NAP-RUT.md` §9); "Hình thức" hiện "rút tiền" (đợt 4).

- **Nguyên nhân:** lịch sử rút tự ghi `transactionCode = "N/A"` và `type = "Rút"` cho mọi dòng, bỏ qua thứ server gửi
  (`lobby/_restored_scripts/r004/RutNganHangHistoryPopup.ts:209/212` — lần đọc trang; `:276/279` — lần đọc chờ "Đang xử lý" sau khi gửi phiếu).
- **Thay đổi:** `transactionCode = <dòng server>.transactionCode || "N/A"`, `type = "Rút tiền"` ở cả hai chỗ. Server không gửi mã ⇒ vẫn "N/A"
  như cũ. Dòng bị từ chối (`status 3`) client vẫn ẩn ô mã, hiện nút chi tiết (`RutNganHangHistoryItemView.ts:163-166`, không đổi).
- **Kiểm:** e2e `e2e/naprut-flow.mjs` bước lịch sử rút tự nhận bản có #62 (ô mã = mã trong popup) hay bản trước #62 ("N/A"). Chưa build ⇒ chưa
  thử trên bản build có #62; người duyệt bản build xem nhãn "Rút tiền" có vừa ô "Hình thức" của prefab rút không (lịch sử nạp đã hiện "Nạp tiền"
  cùng cỡ).
- **Grep bản build (sau khi build):** `_0x...transactionCode || "N/A"` có trong `lobby/index.*.js`; chuỗi `type = "Rút";` không còn.

## Xác minh SĐT — vá client #63: nút "LẤY MÃ OTP" mở bot Telegram trong lần bấm (2026-11-25, nhánh `account/client-63` từ `origin/main` `c8ce3f27`, commit `d5b7f295`; số vá lead cấp)

**ĐÃ PHÁT HÀNH 2026-11-25** trong release `594955fd771aee36` (batch-8, mục "Phát hành #60i, #61, #62, #63, #63b" bên dưới). Trước đó: CHỜ GÓI (đi cùng #60i + #61 + #62 ở lần build client kế). Chủ dự án yêu cầu 2026-11-24 (Q2: "ô nhập số + nút Lấy OTP,
ấn vào nhảy qua bot Telegram", giao agent quyết cách làm). Thiết kế: `THIET-KE-XAC-MINH-SDT.md` §2.6; hợp đồng: `HOP-DONG-TAI-KHOAN-SANH.md` §4.2b.
Server đã gửi khoá get-bid `telegramBot` từ Pha 1f. Server chạy đúng cả trước lẫn sau vá: thiếu vá thì popup như cũ, câu trả lời của
`getOTPCode` vẫn nêu `@bot`.

- **Nguyên nhân:** popup Kích hoạt SĐT được làm cho mã SMS. Bây giờ mã đến từ bot Telegram, mà người chơi phải tự đi tìm bot.
- **Thay đổi (dùng lại popup, không thêm prefab):**
  - `lobby/_restored_scripts/r002/BEConfigLoaderView.ts:406-410`: đọc `config.telegramBot` của get-bid (chỉ nhận chuỗi);
  - `base/_restored_scripts/r000/GameConfigManager.ts:232-234`: `static telegramBot = ""`;
  - `base-popup/_restored_scripts/r000/KichHoatSDTPopup.ts`:
    - `:44-46`: có tên bot và ô số không rỗng ⇒ mở bot **trong chính lần bấm**, trước `sendGetOTP`. Trình duyệt chỉ cho mở cửa sổ trong
      cử chỉ người dùng, nên không chờ được câu trả lời;
    - `:55-62` `openTelegramBot()`: `window.open("https://t.me/" + encodeURIComponent(bot) + "?start=otp", "_blank")`, rồi
      `opener = null`, bọc `try`. Cửa sổ bị chặn thì không đổi gì: popup OTP vẫn nêu `@bot`;
    - `:103-114` `show()`: chữ nút "KÍCH HOẠT" ⇒ "LẤY MÃ OTP". Label là con của `btn_kichhoat`, không thuộc tính nào trỏ tới
      (`kichHoatSDTPopup.prefab`), nên tìm bằng `getComponentInChildren(Label)`; prefab không đổi.
      Câu mặc định "Vui lòng nhập SĐT của bạn" ⇒ "Nhập SĐT rồi bấm Lấy mã OTP. Telegram sẽ mở bot để gửi mã cho bạn."
      Câu do nơi gọi truyền vào (banner BV:142) và nhánh "Đổi SĐT" giữ nguyên.
  - Tên bot `""` (tính năng đóng, hoặc server cũ không có khoá) ⇒ không mở gì, chữ như cũ.
- **Cỡ chữ:** `lbl_messga` (620 px, cỡ 24, `RESIZE_HEIGHT`, trong layout dọc) đã từng hiện câu hai dòng (banner BV:142). Câu mới tối đa
  hai dòng. Nút 186 × 75 px, nhãn cỡ 22 không tràn: "LẤY MÃ OTP" có 10 ký tự, "KÍCH HOẠT" có 9.
- **Kiểm:**
  - e2e `e2e/phone-flow.mjs` tự nhận bản build có #63 (`GameConfigManager.telegramBot` là chuỗi) hay chưa:
    - có #63: kiểm chữ nút, câu hướng dẫn, và mỗi lần bấm mở đúng `https://t.me/<bot>?start=otp`. t.me được thay bằng trang giả;
    - chưa có #63: popup y như cũ, không mở cửa sổ nào.
  - Chưa build ⇒ chưa chạy trên bản có #63.
  - 🔴 **Chủ thử trên iPhone (Safari) + Android (Chrome).** Phải xác nhận Cocos phát sự kiện "click" của nút **đồng bộ** trong sự kiện chạm
    của trang; nếu phát ở khung hình sau thì Safari chặn `window.open`. e2e Chromium không chứng minh được điều này, vì Playwright tắt chặn
    cửa sổ.
  - Không đạt ⇒ phương án lùi (THIET-KE §2.6): lần bấm đầu hiện link, lần bấm hai mới mở.
- **Grep bản build (sau khi build):** `openTelegramBot` và `t.me/` có trong `base-popup/index.*.js`; `telegramBot` có trong `lobby/index.*.js` và
  bundle `base`.

## Xác minh SĐT — vá client #63b: popup OTP của SĐT không tự đóng khi quay lại từ Telegram, nút "MỞ TELEGRAM" cạnh OK (2026-11-25, nhánh `account/client-63b` từ Client `main` `d5b7f295`, commit `f5a9c3f3`; lead cấp số)

**ĐÃ PHÁT HÀNH 2026-11-25** trong release `594955fd771aee36` (batch-8, mục "Phát hành #60i, #61, #62, #63, #63b" bên dưới). Trước đó: CHỜ GÓI (đi cùng #60i + #61 + #62 + #63). Chủ dự án thử bot thật ngày 25/11 và yêu cầu: (1) popup nhập OTP cần nút sang
bot; (2) đang ở popup OTP mà sang app Telegram rồi quay lại thì popup bị đóng, lần nào cũng vậy. Chủ chọn "nút cạnh OK". Thiết kế:
`THIET-KE-XAC-MINH-SDT.md` §2.7.

- **Nguyên nhân lỗi (2):** quay lại trang ⇒ socket sảnh và socket minigame đăng nhập lại ⇒ mỗi lần sảnh gọi `hideOTPPopup()`:
  `lobby/_restored_scripts/r002/LobbyViewController.ts:1729/1745` (`onLoggedIn`) và `:1896` (`onMinigameLoggedIn`, qua `MiniSocketLoggedIn`).
  Lời gọi đó vốn để đóng popup OTP **của màn đăng nhập**, nhưng nó đóng mọi popup OTP đang mở.
- **Thay đổi:**
  - `lobby/_restored_scripts/r003/PopupController.ts:1093-1100` `hideOTPPopup()`: bỏ qua popup có `isPhoneOTP()`.
  - `base-popup/_restored_scripts/r000/OTPPopup.ts`:
    - `:136-138` `isPhoneOTP()`: `OTP_URL` là `activateAccURL()` hoặc `deactivateAccURL()` (GCM:878-888);
    - `:66-71`: thêm các ô `btn_telegram`, `okX`, `telegramShift`;
    - `:107`, `:110-132` `makeTelegramButton()`: `instantiate(btn_sendOTP.node)`, xoá `clickEvents`, chữ "MỞ TELEGRAM" cỡ 22, làm con của OK, đặt
      bên trái cách 30 px, ẩn sẵn. Listener `node.on("click")` của OK không bị chép;
    - `:140-147` `showTelegramButton()`: nút hiện khi `isPhoneOTP()` và `GameConfigManager.telegramBot` có giá trị (#63). Khi nút hiện, OK
      dịch phải nửa khoảng cách để cặp nút nằm giữa; với mọi OTP khác, OK về chỗ cũ. Gọi ở `:185` (`showOTPWithData`) và `:211`
      (`showVerifySmartOTP`), vì một popup phục vụ mọi loại OTP;
    - `:149-156` `openTelegramBot()`: Kích hoạt mở `https://t.me/<bot>?start=otp`; Hủy SĐT mở `https://t.me/<bot>`. `opener = null`, bọc `try`.
  - Prefab không đổi (CLAUDE.md §7).
- **Token sau lần đăng nhập lại:** popup được giữ lại gửi mã bằng token lúc gửi, vì `GameHTTPNetwork.sendGET` đặt `Authorization` từ
  `GameConfigManager.serverAccessToken` khi gửi (`base/_restored_scripts/r001/GameHTTPNetwork.ts:109-154`). URL của popup chỉ có `%otp%`.
- **Kiểm (e2e `e2e/phone-flow.mjs`, tự nhận bản có #63b qua `OTPPopup.isPhoneOTP`):**
  - Bước làm rớt socket: đóng socket `/ws/cardgame` và `/ws/minigame` đang mở; client tự đăng nhập lại, và lần đếm lời gọi `hideOTPPopup` tăng 2.
    - có #63b: popup vẫn mở;
    - chưa có #63b: popup đóng — tái hiện đúng lỗi chủ gặp.
  - Có #63b, nhấn chuột thật lên "MỞ TELEGRAM", để chứng minh cú chạm không lọt xuống OK:
    - ô mã đã có `000000` trước khi nhấn;
    - kết quả: mở đúng URL, không có request `activePhone`/`deactivePhone` nào, popup vẫn mở;
    - ở popup mã hủy cũng vậy, URL không có `start`.
  - Kết quả và lệnh build thử cục bộ: `NHAT-KY.md` (25/11).
- **Grep bản build (sau khi build):** `isPhoneOTP`, `makeTelegramButton`, `MỞ TELEGRAM` có trong `base-popup/index.*.js`; `isPhoneOTP` có trong
  `lobby/index.*.js`.

## Phát hành #60i, #61, #62, #63, #63b, 2026-11-25: release `594955fd771aee36`

Chủ dự án bảo trong chat ngày 25/11: "build client và deploy". Làn SĐT build và phát hành; lead biết trước và không build hay phát hành
song song.

- **Build** từ `C:\SourceCode\Client`, client `main` `f5a9c3f3` (= `origin/main`; `git branch -r --no-merged origin/main` rỗng).
  - Lệnh: `powershell -NoProfile -ExecutionPolicy Bypass -File tools\build-web.ps1`.
  - Kết quả: 2.501 s; `build-info.json` ghi `f5a9c3f3`, `dirty: false`.
  - Nhật ký builder `temp/builder/log/web-mobile11-25-2026 09-38.log`: "build success", 0 dòng mức error. Có 20 cảnh báo tham chiếu vòng,
    cùng số với lần build 22/11.
  - Engine `cc.d379b.js` không đổi.
  - Editor ghi lại `cards.plist.meta` của Xì Hoàng Gia ⇒ đã trả bằng `git checkout --`, không commit.
- **Kiểm bản build** bằng grep các dấu ghi ở từng mục trên: đạt 14/14.
  - #60i: `lastFreePage` có trong `cc30-haunted-pumpkins-9801/index.eceff.js`.
  - #61: `Số tiền rút tối thiểu là 200,000` không còn trong `lobby/index.656ce.js`.
  - #62: `.transactionCode||"N/A"` có, và `type="Rút tiền"` có ở cả hai chỗ của lịch sử rút ngân hàng. Lịch sử rút USDT
    (`RutUSDTHistoryPopup.ts:226, 293`) vẫn ghi "Rút": ngoài phạm vi #62.
  - #63: `openTelegramBot`, `t.me/`, `LẤY MÃ OTP` có trong `base-popup/index.7ea1e.js`; `telegramBot` có trong `lobby` và `base/index.96d02.js`.
  - #63b: `isPhoneOTP`, `makeTelegramButton`, `MỞ TELEGRAM` có trong `base-popup`; `isPhoneOTP` có trong `lobby`.
  - Bộ kiểm đọc cả dạng `\uXXXX` của chuỗi. Đã thử đột biến: xoá `lastFreePage` và `isPhoneOTP` trong một bản sao ⇒ ĐỎ đúng hai dấu đó.
- **Trước khi phát hành:** bản trên site lúc đó build từ `25bf8991` (đọc `https://varder4.online/build-info.json`), là tổ tiên của `f5a9c3f3`.
  Vì vậy lần phát hành không đè vá nào của làn khác.
- **Phát hành** chạy bằng Git Bash từ worktree tạm sạch `C:\deploy-sdt-client`, tách rời ở server `d5a3e6c5`, vì `C:\SourceCode` có tệp chưa track.
  - Lệnh: `tools/vps.sh client "C:/SourceCode/Client/build/web-mobile" --without-staging --by owner --note "owner asked in chat 2026-11-25 (build client va deploy): batch-8 client patches 60i 61 62 63 63b"`.
  - Kết quả: `016ea522419fe538 → 594955fd771aee36`; 21.537 tệp, 10 object mới (1,4 MB), mất 26,7 s. `client-status`: current `594955fd771aee36`.
  - Không deploy server: phần server của các vá này đã chạy từ trước (SĐT `49192e26`, nạp/rút V475–V479).
- **Kiểm trên site thật:**
  - 14/14 tệp trùng từng byte với bản build:
    - `index.html` (sha256 `b7f10a0adb369656…`), `build-info.json`, `index.*.js`, `application.*.js`;
    - `src/settings.feca5.json` (`a82b98b2ee39bb3a…`), `src/import-map.*.json`;
    - `index` + `config` của `lobby` (`index.656ce.js` `d9d88ac894f707b6…`), `base`, `base-popup` (`index.7ea1e.js` `af0b431e034498ce…`) và
      `cc30-haunted-pumpkins-9801`.
  - `SLOT=phone tools/vps.sh e2e` (bài khởi động P2): PASS 21/21, 0 vi phạm CSP, 0 lỗi trang; artifacts trên VPS ở
    `/home/deploy/e2e-artifacts/20261125T031338Z`.
  - Không chạy `e2e/phone-flow.mjs` và `e2e/naprut-flow.mjs` trên prod: hai bộ đó chạy cục bộ với DB riêng (`*-local.mjs`; phone cần thêm
    Bot API giả). `phone-flow` đạt 67/67 trên bản build cục bộ `f5a9c3f3` (cùng commit với bản phát hành; `NHAT-KY.md` 25/11, mục lời bot HTML; sửa
    25/11: bản trước ghi nhầm 79/79 — đó là lượt Pha 2, chạy trên bản client phát hành cũ). `naprut-flow`
    CHƯA chạy trên bản build nào có #61 + #62.
- 🔴 **Còn chờ chủ dự án:** thử #63 và #63b trên iPhone (Safari) và Android (Chrome). Cần xác nhận: `window.open` sang `t.me` trong lần bấm;
  popup OTP còn mở sau khi quay lại từ Telegram; nút "MỞ TELEGRAM" nằm cạnh OK.
- Client `main` đã ở đúng commit phát hành, `f5a9c3f3`.

## Xác minh SĐT + email — vá client #64: "LẤY MÃ OTP" chỉ gửi số, "MỞ TELEGRAM" mở link riêng của yêu cầu; email lưu không mã (2026-11-25, nhánh `account/client-64` từ Client `main` `f5a9c3f3`, commit `1794eebc`; lead cấp số)

**ĐÃ PHÁT HÀNH 27/11: release `647c7d3aa8c9f015`** (mục "Phát hành #64" ngay dưới). Server (V492) phải lên TRƯỚC (đã lên trong lô
`6e3663d7`, 25/11): client cũ bỏ qua ô mới, còn client #64 trên server cũ thì `registerEmail`
vẫn "chưa hỗ trợ" và nút mở `?start=otp`. Chủ dự án thử gói `594955fd771aee36` rồi chốt 25/11:
- "LẤY MÃ OTP" chỉ mở popup Xác thực OTP; chỉ nút "MỞ TELEGRAM" mới sang Telegram, và bot chào đúng tài khoản; tự vào bot thì như cũ;
- "Thêm email": game ghi nhận luôn, không xác thực.

Thiết kế: `THIET-KE-XAC-MINH-SDT.md` §2.8, §2.9; hợp đồng: `HOP-DONG-TAI-KHOAN-SANH.md` §4.2c, §4.5.

- **Thay đổi** (gốc `assets/`):
  - `base-popup/_restored_scripts/r000/KichHoatSDTPopup.ts`:
    - bỏ lần mở Telegram trong lần bấm (#63) và hàm `openTelegramBot` của nó (`:44-45` là ghi chú thay chỗ);
    - `:79-81` `activateCallback` giữ `data.telegramStart` vào `GameConfigManager.telegramStart`, chỉ khi đúng dạng 32 ký tự
      `[A-Za-z0-9_-]`, còn không thì `""`;
    - `:98-100` câu mặc định "Nhập SĐT rồi bấm Lấy mã OTP. Mã gửi qua bot Telegram." (chữ nút "LẤY MÃ OTP" giữ nguyên).
  - `base/_restored_scripts/r000/GameConfigManager.ts:236-239`: `static telegramStart = ""`.
  - `base-popup/_restored_scripts/r000/OTPPopup.ts:149-158` `openTelegramBot`: Kích hoạt mở `?start=` + `encodeURIComponent(telegramStart || "otp")`;
    Hủy SĐT vẫn mở chat trơn.
  - `base-popup/_restored_scripts/r000/ActiveEmailPopup.ts:58-60`: `registerEmail` status 0 ⇒ toast, `GameConfigManager.email =
    StringUtils.maskEmail(email)`, đóng popup, gọi callback; KHÔNG mở `OTPMailPopup` (server không có `verifyEmail`).
  - `lobby/_restored_scripts/r002/LobbyViewController.ts:2219-2220` (USER_INFO): `GameConfigManager.email = em` khi `em` là chuỗi. Client gốc
    chỉ lấy email từ JWT, mà `wsToken` không phải JWT ⇒ trước vá hồ sơ không bao giờ hiện email sau khi đăng nhập lại.
  - Không prefab, uuid, `@property`, tên hàm prefab gọi nào đổi. `ProfilesPopup` đã có sẵn `lbl_email` / `btn_kichhoat_email` (PP:439-443).
- **Không làm (người chơi thấy khác ⇒ chủ chọn sau):** nút "Đổi email" (`btn_change_email` bản gốc luôn ẩn, PP:444, 462).
- **Build thử cục bộ** (chỉ để chạy e2e, không phát hành): worktree `H:\client-64`, cache `library/` chép từ `C:\SourceCode\Client`.
  - Lệnh: `powershell -NoProfile -ExecutionPolicy Bypass -File tools\build-web.ps1`. Kết quả: 1.986 s; `build-info.json` ghi `1794eebc`,
    `dirty: false`. Editor ghi lại `cards.plist.meta` (Xì Hoàng Gia) ⇒ đã trả bằng `git checkout --`.
  - Nhật ký builder có 2 dòng lỗi "Get Serialized JSON of {asset(url)} failed" ở vật liệu `cc-common/cc30-fishbase` (Bắn Cá). Lỗi do cache
    `library/` chép sang, không thuộc vá này: build phát hành từ `C:\SourceCode\Client` sáng 25/11 có 0 dòng lỗi.
- **Grep bản build** (đã kiểm trên bản thử: 8/8; bản phát hành `594955fd771aee36`: 3/8):
  - `telegramStart` có trong `base/index.*.js` và `base-popup/index.*.js`;
  - `Mã gửi qua bot Telegram.` có, `Telegram sẽ mở bot để gửi mã cho bạn.` không còn, trong `base-popup`;
  - `?start=` và `maskEmail(` có trong `base-popup`;
  - `.em&&` có trong `lobby/index.*.js`.
- **Kiểm:** e2e `e2e/phone-local.mjs` trên bản thử (`E2E_CLIENT_ROOT=H:\client-64\build\web-mobile`): xem `NHAT-KY.md` 25/11.
  - Bài tự nhận bản có #64 (`GameConfigManager.telegramStart` là chuỗi).
  - Có #64: "LẤY MÃ OTP" không mở cửa sổ; "MỞ TELEGRAM" (nhấn chuột thật) mở `?start=<mã>` của câu trả lời; bot giả nhận `/start <mã>` ⇒
    chào bằng tên; mã gửi kèm "👤 Tài khoản"; email lưu không mã, hiện `N***A@gmail.com` sau khi tải lại trang.
  - 🔴 **Chủ thử trên iPhone + Android** khi gói phát hành: nút "MỞ TELEGRAM" mở đúng bot, bot chào đúng tên; thêm email rồi tải lại trang
    vẫn thấy email.

## Phát hành #64, 2026-11-27: release `647c7d3aa8c9f015`

Chủ dự án duyệt thứ tự "server trước, client sau" (lead chuyển lại). Server V492 lên prod trong lô `6e3663d7` (lead, 25/11; game-probe PASS
60 game). Lệnh phát hành bị hệ thống quyền chặn cho tới khi chủ dự án bảo trong chat ngày 27/11: "cho phát hành". Lead biết trước, không
build hay phát hành song song.

- **Build** từ `C:\SourceCode\Client`, client `main` `1794eebc`: `account/client-64` gộp tua nhanh vào `main` cục bộ (trước đó `f5a9c3f3`).
  - Lệnh: `powershell -NoProfile -ExecutionPolicy Bypass -File tools\build-web.ps1`.
  - Kết quả: 1.385 s (25/11, 10:03–10:26 UTC); `build-info.json` ghi `1794eebc`, `dirty: false`.
  - Nhật ký builder `temp/builder/log/web-mobile11-25-2026 17-10.log`: "build success", 0 dòng mức error. 20 cảnh báo "Found possible
    circular reference", cùng số với lần build sáng 25/11 (`09-38.log`). Hai dòng lỗi Bắn Cá của bản build thử `H:\client-64` không có ở
    đây: chúng do cache `library/` chép sang.
  - Engine `cc.d379b.js` không đổi.
  - Editor ghi lại `cards.plist.meta` của Xì Hoàng Gia ⇒ đã trả bằng `git checkout --`, không commit.
- **Kiểm bản build:** đạt 8/8 dấu ghi ở mục #64 trên (bộ kiểm đọc cả dạng `\uXXXX` của chuỗi).
- **Trước khi phát hành:** site build từ `f5a9c3f3` (release `594955fd771aee36`), là tổ tiên của `1794eebc` ⇒ không đè vá nào của làn khác.
- **Phát hành** bằng Git Bash từ worktree tạm sạch `C:\deploy-client-64`, tách rời ở server `9aa62fad`.
  - Lệnh: `tools/vps.sh client "C:/SourceCode/Client/build/web-mobile" --without-staging --by owner --note "owner approved release (2026-11-27): batch-9 client patch 64 phone start link and email"`.
  - Kết quả: `594955fd771aee36 → 647c7d3aa8c9f015`; 21.537 tệp, 9 object mới (1,1 MB), mất 202,9 s; dọn release `6af69d92d4d1023a`.
    `client-status`: current `647c7d3aa8c9f015`.
  - Không deploy server.
- **Kiểm trên site thật** (`https://varder4.online`):
  - 12/12 tệp then chốt trùng từng byte với bản build:
    - `index.html` (sha256 `501e510a708f8a79…`), `build-info.json`, `index.b8e8d.js`, `application.ca4c8.js`;
    - `src/settings.ccb1f.json` (`caf45ce5a0fb89ed…`), `src/import-map.d40eb.json`;
    - `index` + `config` của `lobby` (`index.49ec8.js` `cf494a5bc92e2903…`), `base` (`index.41579.js` `5eac06de72837f6d…`) và `base-popup`
      (`index.5be3c.js` `5fd5a65a4567db85…`).
  - 8/8 dấu #64 có trên bản của site. Cùng bộ kiểm chạy lên site trước lúc phát hành: ĐỎ (1/12 tệp trùng — tệp tên băm mới trả 404; 1/8 dấu),
    exit 1.
  - `SLOT=phone tools/vps.sh e2e` (bài khởi động P2): PASS 21/21, 0 vi phạm CSP, 0 lỗi trang; artifacts trên VPS ở
    `/home/deploy/e2e-artifacts/20261127T090242Z`.
  - Luồng #64 (`e2e/phone-local.mjs`) chỉ chạy cục bộ (DB riêng + Bot API giả): PASS 94/94 trên bản build thử cùng commit `1794eebc`
    (`NHAT-KY.md` 25/11). Không chạy trên prod.
- 🔴 **Còn chờ chủ dự án:** thử trên iPhone (Safari) và Android (Chrome):
  - "LẤY MÃ OTP" chỉ mở popup Xác thực OTP, không sang Telegram;
  - "MỞ TELEGRAM" mở đúng bot, bot chào đúng tài khoản; tự vào bot thì như cũ;
  - thêm email rồi tải lại trang vẫn thấy email.
- **Client `main` đã lên origin** ở đúng commit phát hành `1794eebc` (`f5a9c3f3..1794eebc`, tua nhanh). Lệnh `git push origin main` bị
  hệ thống quyền của phiên làn chặn, nên chủ dự án tự chạy ngày 27/11.

## Tài Xỉu Live (305) + Xóc Đĩa Live (306) — vá client #65: nhãn tên dealer trên video chỉ hiện tên (2026-12-03, nhánh `live-video/client-65` từ Client `main` `1794eebc`, commit `c274475d`; lead)

Chủ thấy 03/12: nhãn tên dealer trên video 305/306 hiện `agetogame://('Helen')` thay vì `Helen` (phần `mess` bị khuất mép trái).

**Vì sao** (đọc mã trang player của operator, GET công khai không vé, 03/12):
- Operator viết lại tại chỗ hai trang Nanocosmos của Sunwin, giữ nguyên tên tệp: `taixiulive_withautoplay_213_017d.html`,
  `xocdialive_withautoplay_213_017d.html` (và hai trang `_nosound_`).
- Trang mới KHÔNG còn `eval` phần sau `messagetogame://`. Bộ nghe chỉ hiểu:
  - `includes("dark")` ⇒ làm tối; `includes("light")` ⇒ bỏ tối;
  - `includes("setDealerName")` ⇒ `innerHTML` của `#dlname` = tin nhắn bỏ chữ `setDealerName` (lần đầu). Client gửi
    `messagetogame://setDealerName('Helen')` ⇒ nhãn ra `messagetogame://('Helen')`.
  - Trang `_nosound_` hiểu thêm `includes("soundOff")`.
- Trang mới tự tắt tiếng lúc phát, trừ khi URL có cả `isMuted=0` LẪN `isManualMuted=0` (thiếu `isManualMuted` coi như `1`). Client chỉ gắn
  `isMuted` ⇒ trên máy tính video bắt đầu câm, có icon "tắt" (vá #39 (c) "tự có tiếng" không còn đúng).
- Hai trang JStream (`txlive_`/`xdlive_withautoplay_jstream_01w.html`, trang dự phòng khi vé là `JStream`) vẫn `eval` dạng cũ.
- 9 trang C5 (`c5_*`) vẫn `eval` dạng cũ: không game C5 nào dính.

| # | Tệp (`assets/…/_restored_scripts/`) | Thay đổi | Lý do |
|---|---|---|---|
| 1 | `tai_xiu_livestream/r001/TaiXiuLiveStreamController.ts:54-64`, `xocdia_livestream/r001/XocDiaLiveStreamController.ts:59-69` | hàm mới `videoPageMessage(page, command, argument)`: trang không phải JStream ⇒ `setDealerName` → `"setDealerName" + tên`, `turnOnBlackScreen` → `"dark"`, `turnOffBlackScreen` → `"light"`; còn lại (và mọi lệnh tới trang JStream) giữ `messagetogame://<lệnh>('<đối số>')` | tên dealer; Xóc Đĩa làm tối video dưới bảng xếp hạng |
| 2 | cùng hai tệp, nhánh trình duyệt của `__sendToWebView_async` (`:70`, `:75`) | `postMessage(videoPageMessage(o.url, e, i), "*")` — dạng theo `url` của khung. Nhánh native (`evaluateJS`) không đổi | |
| 3 | `TaiXiuLiveStreamController.ts:956-958`, `XocDiaLiveStreamController.ts:776-778` | URL video gắn `&isManualMuted=` cùng giá trị với `isMuted` | tiếng tự bật như trước khi trang đổi |

- `soundOff` (iOS / Safari, vá #39) giữ dạng cũ: trang `_nosound_` vẫn nhận (`includes`); trang autoplay bỏ qua nó nhưng tự hiện icon "tắt" vì
  iOS gắn `isMuted=1`.
- **Không đổi gì có sẵn:** không uuid, prefab, `@property`, tên hàm prefab gọi, tên sự kiện. Tên mới chỉ là một hàm cấp mô-đun và một biến
  cục bộ `muted`.
- **Kiểm:**
  - `typescript.transpileModule` (TypeScript 4.6.3 của Cocos) hai tệp: 0 lỗi.
  - Hàm `videoPageMessage` chép từ chính tệp, chạy bằng node với URL trang thật (Nanocosmos, JStream, rỗng): 7/7 đúng ở cả hai tệp.
  - **Trên trang thật của operator** (Chrome, mở trang không vé, gửi tin vào chính trang): Tài Xỉu và Xóc Đĩa đều cho dạng cũ ⇒ nhãn
    `messagetogame://('Helen')` (đúng lỗi chủ thấy), dạng mới ⇒ `Helen`; `dark` ⇒ `#blackscreen` hiện, `light` ⇒ ẩn; `turnOnBlackScreen`
    dạng cũ ⇒ không đổi gì.
- **Dashboard live monitor** (`deploy/live-monitor/index.html`, repo chính, không phải client): `sendDealer` gửi `"setDealerName" + tên`
  cho game 305/306 (chọn theo gid: khung là `/api/live/video/{gid}`, chuyển hướng sang origin khác nên không đọc được trang), bỏ thêm `<>&`
  khỏi tên vì trang mới dùng `innerHTML`. Chủ duyệt, đã chép lên VPS 03/12 (đọc mỗi lần tải, không cần khởi động lại). Ảnh chụp: "Helen"
  trên 305, "Tiny" trên 306.
- **Build + phát hành (03/12, chủ duyệt "duyệt"):** `tools/build-web.ps1` từ `c274475d` (`dirty: false`, 1.294 s; nhật ký builder 0 dòng
  `[error]`, 20 cảnh báo tham chiếu vòng như mọi lần). Dấu: `isManualMuted`, `"dark"`, `"light"`, `jstream` có ở cả `tai_xiu_livestream`
  (`index.5343e`) và `xocdia_livestream` (`index.2651c`). `tools/vps.sh client … --without-staging --by owner` ⇒ release
  **`e7421b8602050da8`** (12 object mới, 3,3 MB; trước là `647c7d3aa8c9f015` = `1794eebc`). Site thật: 8/8 tệp then chốt trùng từng byte bản
  build; `isManualMuted` trong hai bundle: bản cũ 0, bản mới 2. Client `main` tua nhanh lên `c274475d`, đã đẩy origin.

## Sicbo Tài Phú (407) — vá client #66: nhãn `keyResult` co chữ (SHRINK) — **HUỶ 2026-12-10: không cần** (2026-12-08)

> **HUỶ 2026-12-10:** chủ dự án revert cam kết MD5 Sicbo về RÀNG BUỘC (bản gốc — xem `docs/NHAT-KY.md` 2026-12-10). `keyR` lại là xúc xắc `"d1-d2-d3"` (≤ 5 ký tự) nên không tràn ô ⇒ vá này **không cần**. **Không build, không đụng client** (client live vẫn là bản gốc). Việc sửa nguồn prefab overflow `NONE→SHRINK` (nếu đã làm) là vô hại cho keyR 5 ký tự — để nguyên hoặc hoàn nguyên ở lần build client kế. Đoạn dưới giữ làm lịch sử.

Cam kết MD5 của Sicbo chuyển sang **không ràng buộc** (backend V554, docs/HOP-DONG-SICBO.md §8): `keyR` lúc có kết quả không còn là chuỗi xúc
xắc `"d1-d2-d3"` (≤ 5 ký tự) mà là **mã kết quả ngẫu nhiên 12 ký tự**. Nhãn `keyResult` trong popup Lịch sử (`PopupHistory3979`) để overflow
`NONE` (ô rộng 43,88 px, vừa 5 ký tự ở cỡ 18) ⇒ `keyR` 12 ký tự sẽ **tràn ra ngoài ô**, đè sang `keyS`/`key`. Trong màn chơi `keyResult` vốn đã
SHRINK (không hề gì); chỉ popup lịch sử là NONE.

| # | Tệp | Đổi | Vì sao | Kiểm |
|---|---|---|---|---|
| 1 | `assets/cc30-sicbo-taiphu-3979/prefabs/popups/PopupHistory3979.prefab` (thành phần `cc.Label` của node `keyResult`) | Thêm `"_overflow": 2` (SHRINK) vào component Label — trước đó không có khoá `_overflow` nên mặc định 0 (NONE) | `keyR` 12 ký tự co vừa ô 43,88 px thay vì tràn; không đổi tên node, tên prefab gọi, uuid, sự kiện — chỉ một giá trị thuộc tính hiển thị | `python -I tools/...inspect` (scratchpad) ra `keyResult overflow=SHRINK`; JSON vẫn parse. Sau build: mở popup Lịch sử một ván mở từ V554 ⇒ `keyR` 12 ký tự co nhỏ nằm trong ô, không đè `keyS`/`key` |

Chỉ sửa **nguồn** prefab; chưa build (nhịp phát hành: gom vào lần build client kế tiếp). Số vá #66 tạm — lead xác nhận khi gộp (tránh đụng phiên song song).

## Lỗi có sẵn trong repo client (CHƯA sửa — không chặn P2, phải sửa trước khi làm các game liên quan)

- **`MiniGameNetworkHandler.login` ghi `cc.log(loginInfo, signature)`** mỗi lần `LogIn` minigame: chữ ký là thông tin xác
  thực sống. Bản build phát hành im lặng (`debug: false` ⇒ `cc.log` không làm gì); một bản build `debug: true` sẽ in nó ra
  console. Bộ e2e che `at_`/`rt_`/`sg_`/`ws_` trong `console.jsonl` như trong khung (P4.6 vòng 4). Sửa khi client có thay đổi
  kế tiếp, hoặc trước khi có bản build debug nào chạy với người thật.
- **Chú thích của vá #4 mục 5 ở `CCMiniGameRoot.ts:57`** ("part of the lobby scene") sai: gốc minigame được dựng lại cùng mỗi cảnh (P4.6 vòng 4,
  thăm dò trên trình duyệt). Chỉ là chú thích — sửa cùng lần client thay đổi kế tiếp.
- ~~**Nút OK của popup xác nhận nhận bấm lần hai**~~ và ~~**két báo THÀNH CÔNG bằng biểu tượng LỖI**~~ — đã sửa trong mã ở vá client
  #10 (`215342cc`), có hiệu lực từ lần build client kế tiếp.

- ~~**Khởi tạo kép sinh socket mồ côi**~~ — đã sửa ở P4.3 (vá #3 mục 2).
- **`AloneNetworkManager` (base-card-game, chế độ chơi độc lập):** đối tượng đơn của trang, đăng ký listener hiện tab một
  lần (`firstLogin`) — đúng ý — nhưng gọi `messageHandleer.handleBackGameFromInterupt` không kiểm view đó còn sống: sau khi
  rời game, `messageHandleer` có thể là view đã huỷ ⇒ ném lỗi trong `_onShow` ⇒ `resume()` không chạy (trang đứng hình). Chưa
  tới được (chưa có backend game bài, P5+); khi bật chế độ này phải kiểm `isValid` trước khi gọi. (P4.6 vòng 1) Thêm (vòng 3):
  `login` đăng ký một cặp listener mỗi khi `firstLogin` đúng, mà `close()` đặt lại nó về đúng ⇒ một cặp mỗi kết nối, không
  phải "một lần"; sweep của AlonePoker (đã bỏ ở mục 7) từng dọn chúng. Khi bật: gắn `target` hoặc gỡ đúng cặp.
- **`LobbyViewController.onLoad` đăng ký `INTEGRATION_BACK_TO_LOBBY` và `EVENT_CLIENT2_RECONNECT` trên director không
  target, không bao giờ gỡ** (có sẵn; P4.6 vòng 3, không tính lỗi): mỗi lần nạp sảnh thêm một closure giữ sảnh đã huỷ (4 sau
  4 lần). Đo không thấy hại (`fadeIn` khởi động lại, các lần `backToLobby` thừa gặp `_isRunning`). KHÔNG gắn target: listener
  `INTEGRATION_BACK_TO_LOBBY` phải sống qua lúc sảnh bị huỷ — chính nó đưa người chơi từ màn game về sảnh.
- **Đăng xuất 5.2 trong một màn game không về sảnh** (P4.6 vòng 2, chấp nhận tới P6): đăng nhập lại bị từ chối (`[1,false]`)
  hay `LogOut` lý do 0 khi đang ở màn game (không phải sảnh, không phải danh sách bàn) ⇒ trang đã đăng xuất, hai socket đã
  đóng, nhưng màn game vẫn đứng — `BaseFullScreenGameView.onLoggedOut` rỗng, chỉ `TableViewController` (phát
  `INTEGRATION_BACK_TO_LOBBY`) và sảnh ghi đè; cú đá lý do 1/2/4 thì về sảnh nhờ `LOGGED_IN_OTHER_DEVICE` /
  `KICK_OUT_OFF_SYSTEM` (`BaseFullScreenGameView.show`). Cược gửi vào socket đã đóng, mất im lặng tới khi người chơi bấm về.
  Chưa tới được có ý nghĩa ở P4 (không phòng nào chơi được). Sửa ở P6, cùng bước e2e "trong phòng, phiên kết thúc nơi khác,
  quay lại tab ⇒ về sảnh": `BaseFullScreenGameView.onLoggedOut` về sảnh như `TableViewController` (bản độc lập:
  `StandaloneExit`). Coi chừng về sảnh HAI LẦN với cú đá lý do 1/2/4: `GamePlayManager` phát `LOGGED_IN_OTHER_DEVICE` sau
  500 ms, khi màn game có thể còn sống (nạp sảnh mất thời gian).

1. ~~**58 atlas `.plist` hỏng khi nhập mới.**~~ — đã sửa ở vá client #6 (`290ce177`). Nguyên nhân thật là khoá khung TRẦN
   trong `.plist` ("100" thay vì "100.png"), không phải `displayName: ""` của `.meta` (importer luôn ghi ""). Nhập mới dựng
   atlas có đúng một khoá `""` ⇒ `getSpriteFrame(tên)` trả `null` (vd. `qilin_game/…/QilinChipsPanel.ts:230`,
   `cc30-keno-3995/…/ConnectAnalytic39772.ts:231`, Sicbo `BTChipItem.ts:70-76`). Bundle bê thêm sau này: chạy
   `tools/fix-atlas-frame-keys.py assets` (không ghi) — phải ra 0.
2. **Thiếu `cc30-xi-hoang-gia-3966/…/PackAtlas/cards/cards.png`.** `cards.plist` không nhập được (mất 54 asset; nhật ký
   build báo `cc.SpriteAtlas is invalid`).
3. **Build đầu tiên trên thư mục `library/` rỗng chạy trước khi nhập xong** (lode mất 3 asset, cc30-ongdo-9932 sai chỉ số
   kiểu). Sau khi clone mới: build **hai lần**. Hướng làm chắc: script tự phát hiện (so số asset với lần trước) và từ chối.
4. Mỗi lần build, editor ghi lại 9 tệp `.plist.meta` (màu particle, xoá trắng `cards.plist.meta`) — **không commit**,
   `git checkout --` trả lại (script build in danh sách).

## Còn tham chiếu cơ chế đã bỏ (vô hại, ghi để biết)

- Mã sảnh vẫn đọc `data_from_lp` (`BEConfigLoaderView.ts:423-448`, `LobbyViewController.ts:913`, `processDataFromLP`
  `:986`) — đường bàn giao qua `#hash` của trang landing cũ vẫn sống; cân nhắc khi làm đại lý/giới thiệu.
- Tài sản HTML của `c5_taixiujackpot` còn thẻ meta `sw-valid` (không tác dụng khi không có SW).
- `?time=` / `?_=` chống cache lúc khởi động trong `WebDownloadingView` (giữ — một lần mỗi lượt mở).

## Thương hiệu (chờ chủ dự án chọn tên — người chơi thấy)

`index.ejs:27-30, 72, 285, 290` (tiêu đề, canonical `https://play.sun.win/`, liên kết `sunwin.hockey`), logo SUN trong
prefab sảnh, `LobbyViewController.ts:730-748` (`lp_domain`; server đang gửi `"/"`), `BannerView.ts:129-131`,
`ChangeBrandPopup.ts:39, 52`.
