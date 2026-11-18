# Hợp đồng dây Volta — Bóng Đá Ảo (313 `volta_game`) và Volta S (325 `volta_balance`)

Ngày: 2026-11-18 · Trạng thái: 🟢 HIỆN HÀNH — mọi REST và khung WebSocket mà hai client Volta gửi / nhận, đọc từ mã client (G0 của
làn `game/volta`). Thiết kế server và plan: `THIET-KE-VOLTA.md` Phần B.

## Mục lục

0. Nguồn và quy ước
1. 313 — phạm vi mã sống, trình tự vào game
2. 313 — tầng HTTP chung
3. 313 — mọi REST
4. 313 — socket dữ liệu trận
5. 313 — đặt cược, số dư, quyết toán
6. 325 — trình tự vào game, tầng HTTP chung
7. 325 — mọi REST
8. 325 — socket nhà (dữ liệu trận)
9. 325 — socket cược
10. Chat (chung hai bản)
11. Video (chung hai bản)
12. Đăng nhập, vé, chết vé (chung)
13. Cửa, tỷ lệ, `result_raw`
14. Bẫy làm hỏng client (server phải tránh)
15. Có trong mã nhưng không chạy

## 0. Nguồn và quy ước

- Dẫn chứng `tệp:dòng` tính từ `Client/assets/volta_game/_restored_scripts/` (313) hoặc `Client/assets/volta_balance/_restored_scripts/`
  (325). Giá trị prefab đọc từ `volta.scene` / `volta_balance.scene` (`#N` = chỉ số trong mảng JSON của cảnh). Chỗ dịch ngược đáng ngờ
  của 325 đã đối chiếu bản build gốc `Client/_reference_original_js/volta_balance.js` (ghi `[gốc]`).
- Bản đọc đầy đủ do hai agent làm (mỗi bản một agent, 2026-11-18); các dòng then chốt (tỷ lệ, thân lệnh cược, pha cược, parse hai lớp)
  đã đọc lại tay: `r006/VoltaSocket.ts:63-150`, `r006/VoltaBetting.ts:57-151`, `r006/VoltaHttp.ts:460-468`, `r006/VoltaPopup.ts:248`,
  `:1347-1353`.
- "không có trong mã" = đã grep, không thấy. "SUY RA" = rút từ luồng mã, không phải câu chữ trong mã.
- Endpoint gốc của nhà cung cấp chỉ ghi ở `Client/_TAI_LIEU/p8/endpoints-quy-tac.json` (id `c2t2-volta-*`); repo client đã tham số hoá
  mọi khoá `volta_*` qua `__EP.url(...)` (rỗng ⇒ `https://khong-cau-hinh.invalid/<bundle>/<TRUONG>`, `diem-cuoi.js:50-55`). Hiện mọi khoá
  `volta_game.*`, `volta_balance.*` trong `build-templates/web-mobile/endpoints.json:142-164` đều `""`.
- Cả hai bản chỉ đọc hai khoá get-bid của sảnh mà không bundle sống nào khác đọc: `sport_domain` (`getSportDomainURL`) và
  `ws_sport_domain` (`getSportWSDomainURL`) — grep toàn `Client/assets` chỉ ra `volta_game`, `volta_balance` và `sportbook` (không chạy).

## 1. 313 — phạm vi mã sống, trình tự vào game

### 1.1 Mã sống / mã chết (đối chiếu classid với `volta.scene`)

- **Sống:** `VoltaControler`, `VoltaLogin`, `VoltaHttpManager`, `VoltaHttp`, `VoltaSocket`, `VoltaChatWebSocketHandler`, `VoltaChatController`,
  `VoltaChatView`, `VoltaPopup`, `VoltaBetting`, `VoltaSuccessPopup`, `VoltaEventNormal`, `VoltaHistoryStatics`, `VoltaHistoryPopup`
  (**r007**), `VoltaRankPopup`, `VoltaMenuPopup`, `VoltaChipPanel`, `VoltaJsHtml`.
- **Chết:** toàn bộ khung sportsbook chung — `VoltaEventItem`, `VoltaLeagueItem`, `VoltaMarketItem`, `VoltaOddsItem`, `VoltaOutrightItem`,
  `VoltaDetailPopup`, `VoltaParlayPopup`, `VoltaHistoryPopup2` (r005), `VoltaDrawer`; `/placeBets`, `/calculateBets`, cash-out, betsReporting
  (`r004/VoltaHttpManager.ts:217-418`). `VoltaBettingPopup` chỉ sống như lớp cha của `VoltaBetting`.
- `VoltaMainWebSocket`, `VoltaWebSocket` có trong cảnh nhưng **không ai gọi `connect`** (`mainWs()` = `""`, `r001/VoltaConfig.ts:50-52`;
  `r005/VoltaLogin.ts:380`). Cảnh không có `clickEvents` nào ⇒ hàm chỉ gọi từ cảnh là chết (vd. khung Simms 1958/1959/1966 của
  `VoltaChatController`, `r002/VoltaChatController.ts:149-178`).
- `withoutServerMode` không bao giờ bật (`r005/VoltaLogin.ts:42`: `sbConfigUrl` luôn khác rỗng nhờ giá trị mặc định).
- ⇒ **Luồng thật = màn `VoltaPopup` (hai nút Đội nhà / Đội khách) + `VoltaBetting.sendPlaceBets` (`/volta/place-bet`).**

### 1.2 Trình tự (cái nào hỏng là không vào được)

`VoltaControler.onLoad` → 0,1 s sau `VoltaLogin.connect()` (`r001/VoltaControler.ts:125-136`) → `init(true)` (`r005/VoltaLogin.ts:31-119`):

| # | Việc | Dẫn chứng | Hỏng thì |
|---|---|---|---|
| 1 | `GET {IDdomainURL}?command=loginAccessToken`, `Authorization: <localStorage.user_token>`; `status !== 0` ⇒ `GET {IDdomainURL}?command=refreshToken&refreshToken=<refresh_token>` ⇒ ghi `data.accessToken` vào `localStorage.user_token` | `r005/VoltaLogin.ts:120-173`; `r001/VoltaConfig.ts:44-49` | lời gọi đầu không bắt lỗi ⇒ vòng thử lại ⇒ 555 |
| 2 | `GET {sbConfigUrl}` | `r005/VoltaLogin.ts:83-87` | `closeCreatorGame(401, "Nhận cấu hình thất bại!")` |
| 3 | `GET {getSetting}32` | `r005/VoltaLogin.ts:91-93` | §3 #5 |
| 4 | `GET {sport_domain}?command=get-token` | `r005/VoltaLogin.ts:101-103` | `closeCreatorGame(402, "Xác thực tài khoản thất bại!")` |
| 5 | `GET {expose}/user/getUserByToken?token=<vt>` | `r005/VoltaLogin.ts:105-113` | không phải object ⇒ `init` trả false ⇒ thử lại ⇒ 555 |
| 6 | `connectToServer()`: mở chat nếu `chatWs()` khác rỗng | `r005/VoltaLogin.ts:378-402` | §10 |

Rồi `VoltaPopup.init` (`r006/VoltaPopup.ts:46-75`) mở socket dữ liệu `domains.socket + "?token=" + vt` (chỉ khi `domains.socket` khác rỗng,
`:67-69`), và `show()` (`:76-127`) gọi `/volta/statistics`, `/volta/history`, `/volta?agentId=…`.

Hàng rào: sau 10 s chưa `_initOk` ⇒ `_retryTime++`, `reconnect()`; quá 10 lần ⇒ `closeCreatorGame(555)` (`r005/VoltaLogin.ts:196-197`).

## 2. 313 — tầng HTTP chung (`VoltaHttpManager.send`, `r004/VoltaHttpManager.ts:575-624`)

- XHR, `timeout` 10 s (`:590`); `POST` nếu `post`, ngược lại `GET` (`:614`). Header: `lng` (chỉ place-bet, `"vi"`), `token: <vt>`
  nếu `header_token`, `Authorization: <token || vt>` nếu `authorization` (chuỗi trần), `Content-Type: application/json` (`:615-618`).
- 2xx–3xx ⇒ `JSON.parse(text || "{}")` (lỗi ⇒ `{}`) (`:592-603`); 502/504 ⇒ resolve `{}`; mã khác ⇒ reject **chuỗi** `responseText`
  (`:606`); lỗi mạng ⇒ `"error"`, timeout ⇒ `"timeout"` (`:608-613`).
- 🔴 **Mọi phản hồi không 2xx/3xx (kể cả 502/504), lỗi mạng, timeout ⇒ 10 s sau `VoltaLogin.connect()` toàn phần** (`:582-586`, mã yêu
  cầu chỉ được gỡ ở nhánh 2xx–3xx `:601-603`). ⇒ Server **luôn trả 2xx**; lỗi nghiệp vụ nói trong thân.
- 🔴 **Bốn tuyến trả CHUỖI JSON lồng hai lớp**: `/volta/statistics`, `/volta/statistics/{league}/{event}`, `/volta/statistics/player`,
  `/volta/history` — client `send(..., {json:true})` rồi `VoltaHttp.parseJsonObject(kết_quả)` = `JSON.parse(t || "{}")` lần nữa
  (`r006/VoltaHttp.ts:126, 195, 321, 393, 460-468`). Thân là object/mảng thường ⇒ lần parse hai ném ⇒ `{}`. Ngược lại `/volta` phải là
  **mảng JSON thường** (`r006/VoltaSocket.ts:69-76`). `groupReporting`, ranking nhận cả hai dạng (`r006/VoltaHttp.ts:241, 278`).

## 3. 313 — mọi REST

Ký hiệu: **K** bắt buộc lúc vào · **C** chu kỳ · **S** theo diễn biến trận · **Y** theo người chơi. `<expose>`, `<betting>` = các ô của
`setting.domains` (`r004/VoltaHttpManager.ts:102`). `<vt>` = vé Volta (`data.token` của get-token).

| # | Hàm | Method + URL | Header | Client đọc | Lỗi / rỗng | Khi |
|---|---|---|---|---|---|---|
| 1 | `refreshToken` (`r005/VoltaLogin.ts:131-135`) | `GET {IDdomainURL}?command=loginAccessToken` (không `/` trước `?`) | `Authorization: <user_token>` | `status` | §1.2 | K |
| 2 | như trên (`:161-165`) | `GET {IDdomainURL}?command=refreshToken&refreshToken=<refresh_token>` | — | `status`, `data.accessToken` | §1.2 | K khi #1 `status !== 0` |
| 3 | `getVoltaToken` (`r004/VoltaHttpManager.ts:36-67`) | `GET {sport_domain}?command=get-token` (`r001/VoltaConfig.ts:69-71`) | `Authorization: <user_token>` | `data.token` (`:61`) | vào game: 402; chu kỳ: 111 (`r005/VoltaLogin.ts:294-296`) | K + C mỗi 300 s và khi tab hiện lại sau ≥ 15 s (`r005/VoltaLogin.ts:289-320`) |
| 4 | `init` (`r005/VoltaLogin.ts:83-87`) | `GET {volta_game.sbConfigUrl}` | — | `urlSetting` (không dùng), `team`, `league`, `volta` → `VoltaLogosHelper` (`:91`; vô dụng: `init` rỗng, `r003/VoltaLogoHelper.ts:37-39`) | lỗi ⇒ 401 | K |
| 5 | `getSetting` (`r004/VoltaHttpManager.ts:68-108`) | `GET {volta_game.getSetting}` + `32` — giá trị phải kết thúc bằng `?agentId=` | — | `domains` (object: `expose`, `betting`, `socket`, `urlVideoJS`, `urlVirtualVideoJS`), `updateBalance.timeRefeshBalance`, `updateBalance.refeshWithAPI` (`:102`) | thân lỗi `{errorCode:418}` ⇒ "Hệ thống đang bảo trì.\nVui lòng quay lại sau!" + về sảnh; `{message}` ⇒ hiện message (`:87-94`) | K |
| 6 | `getInfo("getUserByToken")` (`r004/VoltaHttpManager.ts:109-191`) | `GET <expose>/user/getUserByToken?token=<vt>` (`:150`) | — | `balance`, `uid`, `displayName`, `cust_login`, `cust_id`, `currency`, `status` (`:171-185`) | lỗi ⇒ `null` ⇒ init false | K |
| 7 | `getInfo()` từ `VoltaMenuPopup` (`r005/VoltaMenuPopup.ts:62-84`) | `GET <expose>/user/getBalanceUser?token=<vt>` | — | như #6 | bỏ qua | C mỗi `timeRefeshBalance` s (mặc định 5, `:496`) **chỉ khi `refeshWithAPI` truthy** |
| 8 | `VoltaHttp.volta` (`r006/VoltaHttp.ts:36-83`) | `GET <expose>/volta?agentId=32&token=<vt>&days=1&isLive=true` (`:61`) | `token` | mảng giải đấu → `VoltaSocket.format` (§4) | reject ⇒ `show()` dừng + bẫy 10 s | K + mỗi `webview_on` (`r006/VoltaPopup.ts:1132`) |
| 9 | `voltaStatistics` (`r006/VoltaHttp.ts:84-138`) | `GET <expose>/volta/statistics` (`:113`) | `token` | **lồng**: `[0]` dãy `"H"`/`"A"` cũ → mới (client đảo, lấy 50 — `r006/VoltaPopup.ts:477-543`); `[1..4]` đọc không dùng | rỗng ⇒ nhãn `NaN%` | K + mỗi lần đổi trận (`r006/VoltaPopup.ts:285`) |
| 10 | `voltaStatisticsEvent` (`r006/VoltaHttp.ts:139-214`) | `GET <expose>/volta/statistics/2008/<eventId>` (`:182`) | `token` | **lồng** object: `h` MD5 (hiện trước / trong trận), `r` "Mã Kết Quả" (pha kết quả, giải `uXXXX` không `\`, `r006/VoltaPopup.ts:1469-1473`), `m[0]`/`m[1]` phong độ 10 trận Nhà / Khách (`"W"` thắng, khác thua), `m[6]`/`m[7]` tên đội (`r006/VoltaPopup.ts:593-601`) | rỗng ⇒ md5 trống | S đổi trận + vào pha kết quả (`:261, 283`) |
| 11 | `voltaStatisticsPLayer` (`r006/VoltaHttp.ts:289-331`) | `GET <expose>/volta/statistics/player?eventId=<id>` (`:314`) | `token` | **lồng** mảng: `[1]` eventId, `[3]` tiền mình cược Nhà, `[4]` Khách (xu); `> 0` khoá Cược lại / x2 (`r006/VoltaPopup.ts:608-639, 1561-1563`) | rỗng ⇒ 0 | S đổi trận |
| 12 | `voltaHistory(20)` (`r006/VoltaHttp.ts:369-399`) | `GET <expose>/volta/history?fromDate=<ISO>&timezoneOffset=-420&matchType=4&size=20` (`:386`) | `token` | **lồng**; `[1]` = các dòng: `[0]` giờ bắt đầu, `[2]` Nhà, `[3]` Khách, `[11]` **TÊN đội thắng** (so chuỗi với `[2]`/`[3]`), `[12]` link (nút video = hàm rỗng, `r006/VoltaEventNormal.ts:151-155`), `[13].h` md5, `[13].r` kết quả, `[14]`/`[15]` logo (`r006/VoltaHttp.ts:471-489`) | lỗi nuốt ⇒ []; thử lại ≤ 5 lần chỉ ở pha bet (`r006/VoltaPopup.ts:657-691`) | K + S 6 s sau mỗi lần đổi trận (`:287-297`) |
| 13 | `voltaStaticVoltaetReporting` (`r006/VoltaHttp.ts:252-288`) | `GET <expose>/volta/bet/groupReporting?&check-total=true&index=0&size=50&status=Settled&status=Active` (`:263`) | `token` | `[1]` = vé (mảng 33 ô, `parseVoltaBet`): `[1]` `placementDate` (cắt chuỗi, không đổi múi ⇒ gửi giờ VN), `[4]` `eventName` (**phải chứa `"vs"`**, thiếu ⇒ TypeError), `[5]` `oddsName` (`"Home"` ⇒ Nhà), `[9]` `totalStake`, `[12]` `status` (`"Settled"` ⇒ `-stake` khi payout 0, ngược lại `+payout`; khác ⇒ hiện nguyên chữ), `[13]` `actualPayout`, `[14]` `gameScore` `"h:a"` (null ⇒ lọc), `[30]` `matchId` (`r007/VoltaHistoryPopup.ts:99-171`, `r007/VoltaHistoryItemView.ts:65-85`) | lỗi ⇒ "Tải dữ liệu lịch sử thất bại!" | Y |
| 14 | `voltaStaticsTopPerfomance` (`r006/VoltaHttp.ts:215-251`) | `GET {volta_game.voltaStaticsTopPerfomance}` (URL đầy đủ, gốc `…/volta/ranking?size=10`) | **không** | `{message:"Success", data:[{name, score}]}` (10 dòng, `r007/VoltaRankPopup.ts:25-35`) | `message` khác ⇒ "Không thể tải bảng xếp hạng." | Y |
| 15 | `placeBet` (`r006/VoltaHttp.ts:332-368`) | `POST <betting>/volta/place-bet` (`:351`) | `Content-Type`, `token`, `lng: vi` | §5 | §5 | Y |
| 16 | `getStatuVoltayTicketId` (`r004/VoltaHttpManager.ts:331-354`) | `GET <expose>/bet/getStatusByTicketId?ticketId=<id>&token=<vt>` (`:342`) | `token`; **không** `json` | văn bản thô, bỏ mọi `"` rồi so `Active` / `Declined` (`r005/VoltaSuccessPopup.ts:285-296`) | khác ⇒ hỏi lại sau 3 s (`:301-303`) | S sau cược "chờ" |
| 17 | `getLiveLink` (`r004/VoltaHttpManager.ts:192-216`) | `GET <expose>/streaming/get-live-link/<eventId>/?brand=<brand>` (`:203`) | `token` | `h5Link`, `type` (`r006/VoltaPopup.ts:417`) | §11 | S vào pha watch |

`brand` = `S_GAME_CONFIG.brand` ánh xạ (`zo`, `nhat`, `macau`, còn lại `sun`) (`r001/VoltaConfig.ts:22-25, 41-43, 117-128`).
`volta_game.topUrl` không ai gọi (`r001/VoltaConfig.ts:60-62`). Logo: `fetch()` URL tuyệt đối (cần CORS + `connect-src`,
`r006/LogoCache.ts:183-330`). Avatar: sprite cục bộ (`r001/VoltaControler.ts:247-260`), không gọi mạng.

## 4. 313 — socket dữ liệu trận (`VoltaSocket`)

- URL: `setting.domains.socket + "?token=" + vt` (`r006/VoltaPopup.ts:67-69`). `domains.socket` không được có `?` sẵn.
- Khung **văn bản JSON**; parse lỗi ⇒ bỏ (`r004/VoltaBaseWebSocket.ts:147-153`).
- Lên: chỉ chuỗi `"ping_<N>"` (không phải JSON) (`r004/VoltaBaseWebSocket.ts:131-133`); không có khung đăng nhập — xác thực bằng `?token=`.
- Ping: mở ⇒ 5 s sau `ping_1`; server trả `{"pong":N}` (N truthy) hoặc `[0,N]` ⇒ 5 s sau `ping_<N+1>` (`:51, 89-90, 156-171`). Không
  pong ⇒ client ping một lần rồi thôi; client **không** có hạn im lặng.
- Xuống: `{"t":"current","d":"<CHUỖI JSON của mảng giải đấu>"}` (`r006/VoltaSocket.ts:42-51, 63-92`). `t` khác ⇒ bỏ; `d` phải là chuỗi
  (`:70-75`). Khung có `pong` truthy hay `[0,N≠0]` coi là pong (`:155-160`).
- Giải đấu: `[leagueId, leagueName, events[]]` (client đọc `u[0]`, `u[1]`, `u[2]` — mảng hay object khoá `"0"`… đều được trong JS);
  **chỉ giữ `leagueId === 2008` (số)** (`r006/VoltaSocket.ts:80-81, 154`).
- Trận (`parseEvent`, `r006/VoltaSocket.ts:94-124`):

| Ô | Nghĩa | Kiểu | Dẫn chứng |
|---|---|---|---|
| `[0]` | giờ bắt đầu; `startSecond = Date.parse/1000` | chuỗi ISO có múi (`…Z`) | `:95, 112-113` |
| `[2]` / `[3]` | tên Nhà / Khách | chuỗi | `:98-99` |
| `[7]` | kèo: chỉ đọc `[7][16][0]` (§13) | object/mảng có khoá `16` | `:126-150` |
| `[8]` | `eventId` | **số** (sắp bằng phép trừ, so `===`, `r006/VoltaPopup.ts:231-236`) | `:97` |
| `[14]` | `matchType` (cất, không dùng) | số | `:139` |
| `[19]` / `[20]` | logo Nhà / Khách | URL tuyệt đối hoặc `""` | `:116-117` |
| `[24]` | `[homeMoney, awayMoney, homeUser, awayUser]` — tổng tiền + số người mỗi cửa | mảng số | `:100-106` |
| `[25]` | `won`: 1 Nhà · 2 Khách · 0/thiếu = chưa | **số** (`r006/VoltaPopup.ts:1451`) | `:122` |
| `[28]` | giờ kết thúc | chuỗi ISO | `:96, 120-121` |

  Ô khác (kể cả `[22]`) **không đọc** ở 313; `isLive` luôn `false` (`:110, 118`).
- Gộp (`r006/VoltaPopup.ts:225-242`): trận đã có ⇒ `E.assign` ghi đè mọi ô (chỉ `start`/`finish` giữ khi bản mới rỗng, `:233`) ⇒ mỗi lần
  đẩy một trận phải **đủ** `[7]`, `[24]`, `[25]`. Trận mới nối thêm, sắp theo `eventId`; danh sách cắt đầu từ trận đầu tiên còn hiệu lực
  (`:234-241`). Trận hiện tại = `_eventList[0]` (`:242`).
- **Pha** (`r006/VoltaPopup.ts:248`), theo **đồng hồ máy khách** `Date.now()/1000` (`:1604-1606`): `bet` khi `now ≤ start`; `watch` khi
  `now > start` và `won = 0`; `result` khi `now > start` và `won ≠ 0`. Pha `result` kéo tới `finish + 4 s` (`resultDelay −2`,
  `resultDuration 6`, cảnh `#592`; lọc ở `:227-228`); trận `finish − start < 30 s` được cộng 5 s (`:225-226`). **Thiếu `[28]` ⇒ kẹt ở
  pha result; `[25]` tới sau `finish + 4 s` ⇒ không bao giờ hiện kết quả trận đó.**
- 🔴 Mọi chuyển pha (và khoá cược ≤ 2 s) chỉ chạy khi một lô `current` được xử lý (`update()` lấy một lô mỗi khung hình,
  `r006/VoltaPopup.ts:1190-1193`; hàng chờ ≤ 100 lô, `:1291`) ⇒ **server đẩy `current` đều đặn** (đề xuất mỗi 1 s).
- Nối lại: `onclose`/`onerror` ⇒ `VoltaLogin.reconnect()` (init lại, vé mới) rồi `maybeReconnect()` mở lại **đúng `_url` cũ, vé cũ**
  (`r004/VoltaBaseWebSocket.ts:21-37, 96-110`; `r005/VoltaLogin.ts:378-410`; `r006/VoltaSocket.ts:59-61`); kiểm mỗi 5 s. ⇒ Server nhận vé
  cũ trong đời phiên.

## 5. 313 — đặt cược, số dư, quyết toán

### 5.1 Lệnh cược

- Bấm `homeBet`/`awayBet` ⇒ `bet(team)` (`r006/VoltaPopup.ts:1084-1090, 1514-1548`): đang có lệnh bay ⇒ bỏ im; chưa mở cược ⇒ "Đã hết thời
  gian đặt cược!" (`:1517-1521`); tiền = phỉnh chọn, phỉnh `[1000, 10000, 50000, 100000, 500000, 5000000, 20000000]` (`:44`), mặc định
  50.000 (`r005/VoltaChipPanel.ts:40`); Cược lại / x2 = `_last × 1|2`, chặn `≥ 40.000.000` (`:43, 1426-1429, 1592-1602`);
  `1000 × user_balance_x1k < tiền` ⇒ "Bạn không đủ số dư đặt cược. Vui lòng nạp thêm...!" (`:1526-1533`). Gửi ngay, không màn xác nhận
  (`r006/VoltaBetting.ts:57-85`).
- `POST <betting>/volta/place-bet`, thân **đúng 4 ô** (`r006/VoltaBetting.ts:112-117`):
  ```json
  {"displayOdds":"1.98","selectionId":"<selectionIdHome|Away>","stake":50000,"winnings":99000}
  ```
  `displayOdds` = chuỗi từ `[7][16][0]` (odds MỚI NHẤT client nhận, có thể khác nhãn — `E.assign` ghi đè `_eventCurrent`,
  `r006/VoltaPopup.ts:233, 1534-1536`); `winnings = Math.round(stake × displayOdds)` (`r006/VoltaBetting.ts:103-108`). **Không có
  eventId, offerId, userId, acceptBetterOdds** ⇒ `selectionId` là thứ duy nhất định danh trận + cửa. Trận thiếu odds ⇒ `selectionId` của lần
  cược trước hoặc `""` (`r006/VoltaBetting.ts:87-89`).
- Client không tính min/max (min 0, max `Number.MAX_VALUE`, `r006/VoltaBetting.ts:96-101`) ⇒ server tự áp.

### 5.2 Trả lời

- **Nhận**: 2xx có `ticketId` truthy (`r006/VoltaBetting.ts:122-136`) ⇒ cộng tiền vào ô "đã cược", hiện `VoltaSuccessPopup` đọc `ticketId`,
  `status` (`"Active"` ⇒ thành công, tự ẩn; `"Declined"` ⇒ thất bại; khác/thiếu ⇒ "đang chờ", hỏi §3 #16 mỗi 3 s tới khi Active/Declined),
  `selections[0].stake`, `selections[0].winnings` (xu; thiếu `selections` ⇒ NaN) (`r005/VoltaSuccessPopup.ts:222-224, 269-305`).
  Mẫu: `{"ticketId":"…","status":"Active","selections":[{"stake":50000,"winnings":99000}]}`.
- **Từ chối**: 2xx **không** `ticketId` ⇒ "Đặt cược thất bại!" (`r006/VoltaBetting.ts:136-144`). HTTP lỗi ⇒ reject chuỗi ⇒ `errorCode`
  `undefined` ⇒ không hiện gì (`:145-150`) + bẫy 10 s ⇒ **bảng mã 600–618 không bao giờ hiện được ở 313**.

### 5.3 Số dư

Client không tự trừ / cộng. Hai nguồn: lệnh `310` của socket sảnh (`As.gold`) ⇒ sự kiện `update-money` ⇒ `user_balance_x1k = gold/1000`
(`base/_restored_scripts/r002/NetworkStandaloneBrigde.ts:202-204`, `r005/VoltaMenuPopup.ts:93-95`); hoặc §3 #7 khi `refeshWithAPI`.
⚠️ Nguồn thứ nhất chỉ là của chế độ không sảnh (`NetworkStandaloneBrigde`). Có sảnh thì `GamePlayManager` phát `update-money` kèm **nguyên
khung** Extension (`lobby/_restored_scripts/r000/GamePlayManager.ts:720-721`) ⇒ trang không đọc được số, nhãn đứng yên (e2e client thật
2026-11-18); khung có `cmd 310` chỉ đặt lại bộ đếm (`refreshInfo(true)`). ⇒ Server phải bật `refeshWithAPI`. Số dư
ban đầu = `GameConfigManager.gold` rồi `getUserByToken.balance` ghi đè (`r001/VoltaControler.ts:175-176`). `balance` là **số nguyên xu**
(client xoá mọi dấu `.`).

### 5.4 Quyết toán như client thấy

Chỉ qua `event[25]` ⇒ pha result ⇒ `showResult(won)`: hoạt cảnh bên thắng, âm thắng/thua, `"+<số>"` = `_homeSuccess × _homeOdds` — **con số
client tự tính** từ tiền đã cược × odds của nhãn (`r006/VoltaPopup.ts:261, 585, 1448-1463`). Không có khung payout riêng.

## 6. 325 — trình tự vào game, tầng HTTP chung

### 6.1 Trình tự

`JVoltaController.start()` → `connect()` (`r001/JVoltaController.ts:132-134, 207-271`):
1. `JVoltaLogin.init(true)` (`r003/JVoltaLogin.ts:31-89`): loginAccessToken / refreshToken như 313 (`:90-143`; lời gọi đầu không `.catch`);
   `userToken` rỗng ⇒ 333; get-token (lỗi ⇒ "Xác thực tài khoản thất bại!\n(402)"); `GET [API]/user/?token=` (§7 A.2; không phải object ⇒
   init false); `connectToServer()` mở chat (bet socket bỏ qua lần đầu vì settings chưa tải, `:319`).
2. `init` falsy ⇒ controller **dừng hẳn**; lần thử lại sau không gọi lại settings / mở socket ⇒ kẹt màn chờ tới khi tải lại cảnh
   (`r001/JVoltaController.ts:230-234`; `r003/JVoltaLogin.ts:168-170`).
3. `fetchInformation()` (`r001/JVoltaController.ts:60-77`): `Promise.all([/statistics, /user?token=, /jackpot?gameId=3, /statistics/player])`
   rồi `/events` (≤ 3 lần) rồi tắt màn chờ. 🔴 **Một lời gọi trong `Promise.all` bị reject ⇒ màn chờ không bao giờ tắt.**
4. `voltaSetting()` ⇒ `GET [API]/agents/123/settings` (một lần mỗi lần vào cảnh) ⇒ mở socket nhà và socket cược (`:242-263`).

### 6.2 Tầng HTTP (`JVoltaHttpManager.send`, `r003/JVoltaHttpManager.ts:266-314`)

Như 313: timeout 10 s; header `lng`, `token: [V]`, `Authorization`, `Content-Type`; 2xx–3xx parse (`base64` ⇒ `atob`); 502/504 ⇒ `{}`;
mã khác ⇒ reject. 🔴 Mọi phản hồi không 2xx ⇒ 10 s sau `JVoltaLogin.connect()` (`:270-296`). ⇒ **Luôn 2xx.** Gọi khác origin ⇒ CORS cho
`token`, `lng`, `Authorization`, `Content-Type`.

## 7. 325 — mọi REST (`[API]` = `volta_balance.apiDomain`, getter `r003/JVoltaHttpManager.ts:451-453`; `[V]` = vé Volta)

| # | Hàm | Method + URL | Header | Client đọc | Rỗng / lỗi | Khi |
|---|---|---|---|---|---|---|
| A.1 | `voltaSetting` (`r003/JVoltaHttp.ts:41-74`) | `GET [API]/agents/123/settings` (**123 cứng**, tham số agentId bị bỏ, `:52`, `[gốc]`) | `token` | khoá vị trí (`:30-37, 515-524`): `"4"` mảng ⇒ `[0]` gốc URL socket nhà; `"6"` maxStake (0/thiếu ⇒ 50.000.000, `r004/JVoltaBettingView.ts:84-93`); `"7"` URL socket cược (`String(t[7])`: chuỗi hoặc mảng 1 phần tử); `"0"`, `"1"`, `"5"` parse không dùng | `errorCode 418` ⇒ bảo trì + về sảnh; thiếu thân ⇒ TypeError ⇒ không socket nào mở | K |
| A.2 | `getInfo` (`r003/JVoltaHttpManager.ts:145-204`) | `GET [API]/user/?token=[V]` | — | `s[1]` displayName, `s[2]` currency, `s[3]` balance, `s[4]` status, `s[5]` playerId (khoá số hoặc chuỗi; không có `s[1]` thì đọc tên ô); balance: bỏ mọi `.` rồi **/1000**; nhớ 60 s | không phải object ⇒ init false | K |
| A.3 | `voltaUserData` (`r003/JVoltaHttp.ts:75-111`) | `GET [API]/user?token=[V]` (không `/` trước `?`) | `token` | `"1"` username, `"2"` currency, `"3"` balance (= số dư/1000; nhãn `1000 × balance`, `r008/JVoltaUserInfoView.ts:41-56`), `"4"`, `"5"` | thiếu ⇒ số dư 0 ⇒ chặn mọi cược | K |
| A.4 | `voltaUserBalance` (`:112-148`) | `GET [API]/user/balance` | `token` | như A.3 | | sau `update-money`: 1 s sau mỗi cược nhận (`r008/JVoltaTeamView.ts:151-153`), STAKE_CHANGE, `"Settled"` (`r001/JVoltaController.ts:387`) |
| A.5 | `getJackpotInfo` (`:149-190`) | `GET [API]/jackpot?gameId=3` | `token`, `lng: vi` | `"1"` gameId, `"2"` currentAmount, `"3"` isWin, `"4"` iconSlots ⇒ nhãn hũ + cuộn dừng sẵn (`r001/JVoltaController.ts:425-441`) | rỗng ⇒ bỏ qua | K |
| A.6 | `voltaStatistics` (`:191-239`) | `GET [API]/statistics` | `token` | **tên ô**: `winTeams` (mảng `"H"`/`"A"`); `homeWinCount`… đọc không dùng; tối đa 50 ô, 5 hàng | rỗng ⇒ `NaN%` | K |
| A.7 | `getPlayerStatistics` (`:465-495`) | `GET [API]/statistics/player` | `token` | `r[0]`: `homeStake`, `homeWinning`, `awayStake`, `awayWinning` (`r004/JVoltaBettingView.ts:226-229`) | `[]` được; `[{}]` ⇒ NaN | K |
| A.8 | `voltaStatisticsEvent` (`:240-296`) | `GET [API]/events` | `token` | `r[0]` = mảng-trận như type 1 (nhưng `[0]` số ⇒ giây; không đọc `[36]`; `[35]` phải có) | không có `[35]` ⇒ không dựng trận đầu (chờ socket) | K, ≤ 3 lần |
| A.9 | `placeBet` (`:297-335`) | `POST [API]/volta-balance-bet` — **dự phòng khi socket cược không OPEN** | `token`, `lng`, `Content-Type` | thân gửi `{"stake", "selection":"Home"|"Away", "sessionId":<eventId>}` (`r008/JVoltaTeamView.ts:125-129`); đọc `status`, `stake`, `winning` như §9 | reject ⇒ "declined" | Y |
| A.10 | `getBetHistory` (`:336-388`) | `GET [API]/user/bet-history?page=<p>&size=15` | `token` | `"5"` = vé; mỗi vé khoá vị trí: `1` sessionId, `2` sessionStartTime (ms hoặc ISO), `3`/`4` Nhà/Khách, `7` winTeam (1/2), `8` selectionName, `9` stake, `10` refund, `12` payout, `13` status ∈ `Settled`, `Refunded`, `Unsettled`, `Unrefunded`, `Declined`, `Void`, `Won`, `Lost` (`Ongoing` bị lọc) (`r007/JVoltaHistoryItem.ts:101-144`) | `{}` ⇒ "không có dữ liệu" | Y |
| A.11 | jackpot history (`:389-432`) | `GET [API]/jackpot/history?page=<p>&size=4&gameId=3` | `token`, `lng` | `s[1]` mảng: `"1"` jackpotId, `"2"` amount, `"3"` selection, `"4"` timestamp ms (`r008/JVoltaJackpotHistoryItem.ts:17-62`) | `s[1]` không phải mảng ⇒ rỗng | Y |
| A.12 | ranking detail (`:433-464`) | `GET [API]/jackpot/history/<jackpotId>/player?page=<p>&size=25&gameId=3` | `token`, `lng` | **`"3"` mảng bắt buộc** (thiếu ⇒ popup lỗi); mỗi người `"1"` hạng, `"2"` tên, `"3"` stake, `"4"` tiền trúng | | Y |
| A.13 | `getTopWinning` (`:554-570`) | `GET {volta_balance.getTopWinning}` (URL đầy đủ, gốc `…/ranking?gameId=325`) | **không** | `{"message":"Success","data":[{displayName,total}]}` (`r008/JVoltaRankItem.ts:56-60`); `message` khác ⇒ `[]` | | Y |

Không phải request thật: `getSetting`, `getConfig` (`mainConfigUrl = ""`), `urlHomeExposeService`, `topUrl`, `sbConfigUrl` (chỉ là cờ
khác rỗng, `r003/JVoltaLogin.ts:48, 200`). Ảnh đại diện, cài đặt, nhạc nền: không gọi mạng (`r008/JVoltaUserInfoView.ts:62-76`,
`r008/JVoltaSettingPopup.ts:111-125`).

## 8. 325 — socket nhà (`JVoltaSocket`)

### 8.1 Lớp nền chung (`JVoltaBaseWebSocket`, cho cả ba socket 325)

- `onclose`/`onerror` ⇒ `reconnect()` ⇒ `JVoltaLogin.reconnect()` = đăng nhập lại cả chuỗi rồi mở lại socket; kiểm mỗi 5 s
  (`r003/JVoltaBaseWebSocket.ts:87-128`; `r003/JVoltaLogin.ts:270-275`).
- Nhận **cả văn bản lẫn nhị phân** (Blob / ArrayBuffer / TypedArray ⇒ giải UTF-8 ⇒ `JSON.parse`) (`:164-239`).
- Pong: JSON **mảng** `[0, n]` hoặc **object có khoá `pong`** ⇒ pong (`:196-207`) ⇒ cấm gửi khung dữ liệu là mảng bắt đầu bằng `0`.
- Ping: chuỗi `"ping_" + (n+1)` (`:150-152`), 5 s sau mỗi pong (`:241-248`). Không có hạn im lặng phía client.

### 8.2 URL

Lần đầu `settings["4"][0] + "/?token=" + [V] + "&playerId=" + playerId` (chỉ cắt `/` cuối, `r001/JVoltaController.ts:245-251, 201-205`) ⇒
**kết nối riêng từng người**. Nối lại dùng lại `_url` cũ, vé cũ (`r003/JVoltaSocket.ts:126-129, 272-274`).

### 8.3 Phong bì và chống dội

Xuống: object `{"1": type, "3": payload}` (`r003/JVoltaSocket.ts:139`, `[gốc]`). Khung cùng type với khung trước ⇒ hoãn 200 ms, chỉ giữ cái
cuối (`:140, 145-149`). Type (`:334-341`): 1 SESSION_CHANGE · 2 STAKE_CHANGE · 3 ALL_STATISTIC_CHANGE · 4 JACKPOT · 99 PAYOUT.

### 8.4 Type 1 SESSION_CHANGE — `"3"` mảng trận, **chỉ đọc `[0]`** (`:155-157`)

| Ô | Nghĩa | Kiểu / cách đọc | Dùng |
|---|---|---|---|
| 0 | StartTime | chuỗi ISO **có `T` và `Z`**; `Date.parse/1000` (`:157-159`) | đếm ngược, `skip` video |
| 1 | IsLive | **boolean `true`** (`true === isLive`, `r001/JVoltaController.ts:331`) | khoá cược + nạp video |
| 2 / 3 | Nhà / Khách | chuỗi | tên đội |
| 7 | Market | §13 — **không ai dùng** | — |
| 8 | EventID | số | `m` của lệnh cược; phát hiện trận mới |
| 22 | LinkVideoLiveStream | chuỗi (`:215`) | §11 |
| 24 | `[homeTotal, awayTotal, homeUsers, awayUsers]` (`:172-177`) | mảng số | nhãn tổng cược / số người (`r008/JVoltaTeamView.ts:166-167`) |
| 25 | TeamWinning | số 0 / 1 Nhà / 2 Khách (`:168-169`) | hoạt cảnh khi `"Settled"` |
| 28 | EndTime | parse, không dùng | — |
| 34 | Status | client so ba chuỗi **`"Active"`**, **`"Finised"`** (gõ sai trong mã, cả bản build gốc), **`"Settled"`** (`r001/JVoltaController.ts:39-42`); upstream gửi **`"Finished"`** (bản bắt 18/11: 40/40) ⇒ nhánh `Finised` của client không bao giờ chạy trên Sunwin — ta gửi `"Finished"` như upstream (hành vi gốc) | §8.5 |
| 35 | HeadToHead | khoá `1` Nhà, `2` Khách, `3`/`4` logo URL, `5`/`6` phong độ (đếm `"W"`, tối đa 10) (`:203-213`; `r005/JVoltaEventsStatics.ts:88-96`) | logo, bảng đối đầu |
| 36 | ServerNow | chuỗi ISO (`"T"` ⇒ `Date.parse`; không ⇒ thêm `Z`) (`:178`; `r001/JVoltaController.ts:443-446`) | đồng hồ đếm ngược |

`"3"` rỗng ⇒ TypeError (`r003/JVoltaSocket.ts:217`) — không bao giờ gửi.

### 8.5 Cửa sổ cược của client (`r001/JVoltaController.ts:313-392`)

- Đếm ngược chỉ chạy khi `currentStatus == "Active"`: `remainTime = |serverNow − startTime| − 4` (`:126, 318-320`); `> 0` ⇒ mở cược, cuộn
  hũ quay; `≤ 0` ⇒ "Đã hết thời gian đặt cược!", khoá, nút "chờ xem TV" (`:321-328`).
- 🔴 Đồng hồ chỉ nhích khi có SESSION_CHANGE mới (`update()` rỗng, `:309-311`) ⇒ **server gửi type 1 mỗi giây** trong pha `"Active"`.
- `abs()`: nhận `"Active"` sau giờ bắt đầu ⇒ mở khoá lại ⇒ server đổi status khỏi `"Active"` trước `start − 4 s`. `isLive: true` cùng
  `"Active"` còn giờ ⇒ cũng mở khoá lại (`:337, 341`).
- `"Finised"` / `"Settled"` **không** khoá (và `"Finished"` của upstream không khớp nhánh nào) ⇒ client vào giữa chừng có thể gửi cược ⇒
  server luôn tự kiểm.
- Trận mới: `eventId` của TeamView về 0 tới khung type 1 kế (`:373`; `r008/JVoltaTeamView.ts:173-178`) ⇒ cược bấm trong khe đó gửi `m: 0`.
- Vòng đời (bản bắt 18/11 xác nhận): `Active` (isLive false, từ lúc trận hiện ra, 24–25 s trước giờ bắt đầu) → `Finished` (~3 s trước giờ
  bắt đầu: upstream đóng cược) → isLive true từ giờ bắt đầu (video `[22]` có từ giờ bắt đầu + 0–1 s) → `Settled` + `[25]` (isLive false) →
  `Active` trận mới. `"Settled"` ⇒ hoạt cảnh thắng, làm mới số dư (A.4).

### 8.6 Type 2 STAKE_CHANGE — cân cửa

`"3"`: `"1"` `"Home"`/khác, `"2"` NewStake (`r003/JVoltaSocket.ts:239-246, 305-308`) ⇒ nhãn "cược của tôi" = NewStake, popup
**"Trả tiền cân cừa !  "**, làm mới số dư (`r001/JVoltaController.ts:290-298`). SUY RA: cơ chế "balance" — phần cược vượt cân bị hoàn.

### 8.7 Type 3 ALL_STATISTIC_CHANGE

`"3"` tên ô `winTeams` (mảng `"H"`/`"A"`) ⇒ vẽ lại dải lịch sử (`r003/JVoltaSocket.ts:218-222`; `r001/JVoltaController.ts:344-346`). Null ⇒
TypeError.

### 8.8 Type 4 JACKPOT

`"3"`: `"1"` gameId (không dùng), `"2"` currentAmount (xu), `"3"` isWin, `"4"` iconSlots (`r003/JVoltaSocket.ts:223-238, 309-314`).
- `isWin === true` ⇒ cuộn về `"VOLTA"`, hoạt cảnh `jackpot`, nhãn hũ tween **về 0** trong 2 s (`r001/JVoltaController.ts:351-355`).
- Khác ⇒ `iconSlots[i]` (1..5) ⇒ chữ `V O L T A` (`r003/JVoltaSocket.ts:278-284`); 🔴 **phải đúng 5 số trong 1..5** (thiếu ⇒ cuộn không dừng,
  `r005/VoltaSlotMachine.ts:59, 84`); `currentAmount` đổi ⇒ tween 2 s.
- Cuộn quay vòng trong pha cược (`r001/JVoltaController.ts:325`), khung type 4 mang 5 ô để dừng.
- `"3"` thiếu ⇒ TypeError (`r001/JVoltaController.ts:357`).

### 8.9 Type 99 PAYOUT — kết quả của chính người chơi

`"3"`: `"0"` payout, `"1"` jackpotPayout, `"2"` sessionId (`r003/JVoltaSocket.ts:247-255, 329-333`). Chỉ dùng `"0"`: `> 0` ⇒ `"+<payout>"` + âm
thắng; ngược lại âm thua (`r001/JVoltaController.ts:299-305`). Không tự làm mới số dư.

## 9. 325 — socket cược (`JVoltaEventSocket`)

- URL lần đầu `String(settings["7"]) + "/?token=" + [V] + "&playerId=" + playerId` (`r001/JVoltaController.ts:253-262`); **nối lại**
  `settings["7"] + "?token=" + [V]` (không `/`, không `playerId`, `r003/JVoltaLogin.ts:324`) ⇒ server nhận cả hai dạng.
- Ping lên `{"cmd":0,"d":{"n":<số>}}` (`r003/JVoltaEventSocket.ts:39-47`); server đáp object `cmd: 0` (hoặc `{"pong":n}`) ⇒ ping kế sau 5 s
  (`:69-71`).
- **PLACE_BET lên** (`r003/JVoltaEventSocket.ts:85-99`, `[gốc]`): `{"cmd":1,"d":{"o":"h"|"a","a":<xu>,"t":<[V]>,"m":<eventId>}}`. Không có mã
  yêu cầu; mỗi bấm một lệnh. Phỉnh cứng `[1000, 10000, 50000, 100000, 500000, 5000000, 20000000]` (`r004/JVoltaBettingView.ts:109`); client
  chặn khi số dư thiếu, hoặc `cược_cửa + phỉnh >= maxStake` (`r008/JVoltaTeamView.ts:107-148`). Socket không OPEN ⇒ đường HTTP A.9.
- **Trả lời** (`r001/JVoltaController.ts:273-287`): phong bì `{"cmd":1,"c":<mã>,"s","m","o","d":<object | chuỗi JSON>}` — client **chỉ đọc
  `cmd`, `c`, `d`**:
  - `c == 200` ⇒ `d.outcome` (`"h"` ⇒ Nhà, khác Khách); `d.status`: `"Active"` ⇒ thành công (`stake += d.stake`, `totalWinning += d.winning`,
    1 s sau làm mới số dư); `"Declined"` ⇒ thất bại; khác (`"Pending"`…) ⇒ "đang chờ" (không hỏi lại) (`r008/JVoltaTeamView.ts:150-155`;
    `r007/JVoltaBetSuccess.ts:22-79`). `d.stake`, `d.winning` phải là **số JSON**.
  - `c == 500` ⇒ "Có lỗi xảy ra vui lòng thử lại sau!"; `c == 418` ⇒ bảo trì + về sảnh; mã khác ⇒ im lặng.
  - Mẫu: `{"cmd":1,"c":200,"d":{"outcome":"h","status":"Active","stake":50000,"winning":99000}}`.
- `cmd 2` BET_RESULT: không có bộ xử lý (`r003/JVoltaEventSocket.ts:121-126`).

## 10. Chat (chung hai bản)

- URL `GameConfigManager.getSportWSDomainURL()` = get-bid `ws_sport_domain` + `?token=<wsToken>` do sảnh gắn
  (`base/_restored_scripts/r002/NetworkStandaloneBrigde.ts:87, 312-313`; 313 `r001/VoltaConfig.ts:53-55`; 325 `r000/JVoltaConfig.ts:54-56`).
  Rỗng ⇒ không mở chat, game vẫn chạy (`r005/VoltaLogin.ts:381-400`; `r003/JVoltaLogin.ts:297-312`). Trỏ chỗ không phục vụ ⇒ socket lỗi ⇒
  `reconnect()` toàn phần mỗi ~5 s.
- **Không phải phong bì Simms** (zone `"Simms"` chỉ có trong ping): văn bản JSON có `command`; khung không phải JSON làm client ném lỗi
  (`r002/VoltaChatWebSocketHandler.ts:69-88`).
- Lên: `{"command":"login","accessToken":<token sảnh>,"wsToken":<wsToken>}` (313 có `wsToken`, 325 không) ⇒ sau khi nhận `login`:
  `{"command":"fetchChatBox","roomName":<phòng>}` ⇒ gửi chat `{"command":"chat","roomName":<phòng>,"message":"{\"chatContent\":\"<text>\"}"}`
  (`message` là **chuỗi JSON**) ⇒ ping `[7,"Simms",N,0]` (~10 s, tối đa 100 lần), không cần đáp (`r002/VoltaChatWebSocketHandler.ts:50-151`;
  325 `r002/JVoltaChatWebSocketHandler.ts:32-153`).
- Xuống: `{"command":"login"}`; `{"command":"fetchChatBox","roomName","messages":[{fromUser, message, top, t}]}`; `{"command":"chat","roomName",
  "fromUser","message","top","t"}`; `{"command":"error"}` (chỉ log). `t === "TIP"` ⇒ bỏ dòng; `top > 0` ⇒ tiền tố `"[TOP n] "`.
- Phòng: 313 **`"volta"`** (`r001/VoltaConfig.ts:27`); 325 **`"volta_balanced"`** (`r000/JVoltaConfig.ts:28`, chỉ nhận đúng phòng này).
- 🔴 Dòng chat sống chỉ hiện sau khi `fetchChatBox` có **≥ 1 dòng hợp lệ** (313 `r002/VoltaChatView.ts:101, 276-283`,
  `r002/VoltaChatController.ts:108-111`; 325 `r005/JVoltaChatView.ts:205-212`). Client không tự hiện dòng của mình ⇒ server phát lại cho cả
  người gửi.
- Luật client: số dư < 20.000 ⇒ "Số dư của bạn phải trên 20.000 để có thể chat", không gửi (313 `r002/VoltaChatController.ts:58-64`; 325
  `r001/JVoltaChatController.ts:52-58`). 313: ô nhập tối đa 50 ký tự (cảnh `#437`), 30 dòng (`#654`).

## 11. Video (chung hai bản)

- **313:** vào pha watch ⇒ `getLiveLink(eventId, brand)` (§3 #17) ⇒ `h5Link`, `type`; iframe = `domains.urlVideoJS + "/?link=" +
  encodeURIComponent(h5Link)` cho type 1/3/4 (type 2 ⇒ `urlVirtualVideoJS`; khác hoặc domain rỗng ⇒ nguyên `h5Link`), nối `"&sound=on"` khi
  trình duyệt cho phép âm và `"&skip=<giây kể từ start>"` khi > 0 (`r004/VoltaHttpManager.ts:643-652`; `r006/VoltaPopup.ts:385-476`). Không
  có `h5Link` ⇒ thử lại mỗi 2 s, quá 5 lần ⇒ "Không thể tải video. Vui lòng thử lại sau." (`:418-433`). Tắt TV 4 s sau khi vào pha result.
- **325:** chỉ khi `isLive === true`: `loadWebView([22], startTime)` (`r001/JVoltaController.ts:336`; `r006/JVoltaLiveStreamView.ts:150-175`)
  ⇒ `{volta_balance.getWebviewLink_4} + "/?link=" + encodeURIComponent(link)` (`r003/JVoltaHttpManager.ts:345-353`) `+ "&sound=on"` (không
  iOS/Safari, cùng origin, `r000/JVoltaSoundManager.ts:92-102`) `+ "&skip=" + (|Date.now()/1000 − start| + 2)`. Link rỗng ⇒ không làm gì.
- Gốc trang player của nhà cung cấp: `iuvtr.sb21.net` (`THIET-KE-VOLTA.md` §2). Clip m3u8 CloudFront chỉ phát trong trang player đó.

## 12. Đăng nhập, vé, chết vé (chung)

- Vé Volta: `GET {sport_domain}?command=get-token`, header **`Authorization: <localStorage.user_token>`** (không `token`), đọc **`data.token`**
  (313 `r004/VoltaHttpManager.ts:36-67`; 325 `r003/JVoltaHttpManager.ts:90-121`). Làm mới mỗi **300 s**.
- Vé đi: header `token` (REST), query `?token=` (`/user*`, `/volta`, URL socket, `getStatusByTicketId`), ô `t` (lệnh cược 325).
- Không có nhánh 401 riêng; lời gọi hỏng ⇒ bẫy 10 s ⇒ đăng nhập lại (vé mới). Socket nối lại bằng **vé cũ** trên URL cũ (§4, §8.2).
- Bảo trì: chỉ `{errorCode:418}` của setting (313) / settings (325) và `c:418` của socket cược 325 được client hiểu.
- `/id?command=loginAccessToken`: Api của ta không có lệnh này (`backend/src/Platform.Api/Identity/IdentityEndpoints.cs:62-97`, mặc định
  `{status:1}`) ⇒ client luôn đi nhánh `refreshToken` và **ghi đè `localStorage.user_token`** của sảnh — đúng tình huống Q10 = B của lõi
  (`HUONG-DAN-VIET-GAME-LIVE.md` §2.9: vá client lấy token của sảnh, không gọi `loginAccessToken`).
- get-bid hiện `sport_domain: ""` (`backend/src/Platform.Api/ClientConfig/ClientConfigEndpoints.cs:220`) ⇒ URL get-token thành
  `"?command=get-token"` tương đối; `ws_sport_domain = wss://<origin>/ws/sport` (`:254`) mà chưa ai phục vụ `/ws/sport` (grep
  `backend/src`: chỉ dòng get-bid).

## 13. Cửa, tỷ lệ, `result_raw`

### 13.1 Cửa

Hai cửa ở cả hai bản: **Nhà** (313 `homeBet`, `oddsName "Home"`; 325 `o:"h"`, `selection:"Home"`) và **Khách** (`awayBet`; `o:"a"`,
`"Away"`). Không Hoà, không chấp, không tài xỉu, không góc, không xiên (mã chết, §1.1). Lưu `game.live_bet.gate`: **1 Nhà, 2 Khách** (đề
xuất, `THIET-KE-VOLTA.md` §B.5).

### 13.2 Tỷ lệ như client hiện

- **313**: nhãn tỷ lệ = `displayOddsHome`/`Away` của chuỗi `event[7][16][0]` = `"<oddsHome>*<selIdHome> <oddsAway>*<selIdAway> <offerId>"`
  (`r006/VoltaSocket.ts:126-150`); thiếu ⇒ `oddsDefault` **1.98** (cảnh `#592`, `r006/VoltaPopup.ts:279`). Khoá `16` = `DrawNoBetFT` trong enum
  chết (`r001/VoltaMarketItem.ts:675`): kèo hai cửa. Nhãn chỉ cập nhật khi đổi trận (`r006/VoltaPopup.ts:263-279`). Thập phân, gồm vốn
  (`oddsStyle "de"`, `r006/VoltaBetting.ts:153-155`). Không có xử lý đổi kèo / chấp nhận kèo tốt hơn.
- **325**: client **không hiển thị, không gửi, không dùng** tỷ lệ — `[7]` parse cùng regex vào `odds` mà không ai đọc (`r003/JVoltaSocket.ts:179-202`);
  `/events` luôn `odds: undefined` (`r003/JVoltaHttp.ts:286`); tiền thắng người chơi thấy = `PAYOUT "0"` do server tính.
- ⇒ Ở cả hai bản, chuỗi tỷ lệ là thứ **server của ta gửi**; tỷ lệ do server quyết.
- **Upstream dùng tỷ lệ CỐ ĐỊNH, mỗi bản một số** (bản bắt chỉ-đọc của game-live, 2026-11-18 03:11–03:31 UTC,
  `H:\game-live\capture\volta-capture-2026-11-18T0311.jsonl` sha256 `b5be4863…`, `.analysis.txt` `0e6311ce…`):
  - 313: `"7":{"16":["1.98*<eventId>h 1.98*<eventId>a"]}` ở 8.291/8.291 khung — không có offerId;
  - 325: `"7":["1.96*Home 1.96*Away"]` ở 2.112/2.112 khung.
  - ⇒ ta trả 313 **1,98**, 325 **1,96** (Q-V1, lead 2026-11-18).

### 13.3 `result_raw` (hợp đồng feed ↔ luật)

- Dạng feed đang ghi (cả 313 và 325, `VoltaFeedWebSocket.cs:244-251`; `3084d33e:VoltaBalanceFeedWebSocket.cs:206-214`):
  **`<tên Nhà>\t<tên Khách>\t<bàn Nhà>\t<bàn Khách>`**, vd. `Napoli\tTottenham\t0\t1`. Feed suy từ ô `25` (1 ⇒ `1\t0`, 2 ⇒ `0\t1`) — luật
  "bàn thắng vàng" của Sunwin, luôn 1–0.
- `session_id` của `game.live_round` = `eventId` (ô `8`).
- Luật đọc: đúng 4 phần tách `\t`; hai phần cuối là số nguyên ≥ 0; Nhà thắng khi bàn Nhà > bàn Khách, Khách thắng khi ngược lại; **bằng nhau
  hay không đọc được ⇒ `null`** (ván hoàn) — không đoán.

## 13.4 Khung upstream (bản bắt 2026-11-18, cho feed)

- Mỗi khung đúng **một** trận (313: 8.291/8.291; 325: 2.112/2.112). Trận kế chỉ hiện ra sau khi trận trước có kết quả.
- Trận kế hiện ra trước giờ bắt đầu: 313 **34–35 s**, 325 **24–25 s**. Bắt đầu → kết quả: 313 12–97 s, 325 14–48 s. Bắt đầu → bắt
  đầu: 313 56–141 s (TB ~86), 325 46–80 s (TB ~58).
- Ô `29` (MD5 32 hex) có ở 8.291/8.291 lượt trận 313. Ô `22` (clip) chỉ có từ giờ bắt đầu + 0–1 s.
- 325 type 4 (hũ): `{"1":3,"2":<số hũ>,"3":<isWin>,"4":[5 số 1..5],"5":true}`, mỗi lần trận hiện ra và mỗi lần trận bắt đầu; type 3
  (`winTeams` 48 kết quả + %) sau mỗi trận.
- 🔴 **Dữ liệu cá nhân:** ô `"31"` (danh sách cược của trận) và khung `{t:"top"}` của 313 mang **tên người chơi thật** của nhà cung cấp.
  Feed không lưu, không log hai thứ đó (và không log khung nguyên văn).

## 14. Bẫy làm hỏng client (server phải tránh)

| # | Bẫy | Bản |
|---|---|---|
| 1 | Mọi phản hồi không 2xx (kể cả 502/504, timeout) ⇒ 10 s sau đăng nhập lại toàn phần | cả hai |
| 2 | Bốn tuyến thống kê / lịch sử 313 phải là chuỗi JSON lồng; `/volta` là mảng thường | 313 |
| 3 | `current`: `d` là chuỗi; `leagueId` số 2008; `eventId`, `won` là số; đủ ô mỗi lần đẩy; đẩy đều đặn; `[28]` đi cùng `[25]`, `[25]` trước `finish + 4 s` | 313 |
| 4 | Lỗi place-bet chỉ báo được bằng 2xx không `ticketId` | 313 |
| 5 | Một lời gọi trong `Promise.all` của `fetchInformation` hỏng ⇒ kẹt màn chờ; init đầu hỏng ⇒ không bao giờ mở socket | 325 |
| 6 | Type 1/3/4 với `"3"` rỗng ⇒ TypeError; `iconSlots` phải 5 số 1..5 | 325 |
| 7 | `isLive` phải là `true`; `[34]` là `"Active"`/`"Finished"`/`"Settled"` như upstream; `[0]`, `[36]` ISO có `Z`; type 1 mỗi giây khi `"Active"` | 325 |
| 8 | Số dư `"3"` = số dư/1000 dạng chuỗi đúng 3 chữ số lẻ (vd. 1.234.567 xu ⇒ `"1234.567"`) để cả A.2 lẫn A.3 đọc đúng | 325 |
| 9 | `d.stake`/`d.winning`, `selections[0].*` là số JSON | cả hai |
| 10 | Khung dữ liệu là mảng bắt đầu bằng `0` ⇒ bị nuốt làm pong | cả hai |
| 11 | `fetchChatBox` rỗng ⇒ chat không bao giờ hiện; `ws_sport_domain` trỏ chỗ không phục vụ ⇒ vòng nối lại 5 s | cả hai |
| 12 | `/statistics/player` của 325 trả `[{}]` ⇒ NaN (trả `[]` hoặc đủ 4 số) | 325 |

## 15. Có trong mã nhưng không chạy (không phục vụ)

- 313: khung sportsbook chung (§1.1), `/placeBets`, `/calculateBets`, cash-out, `betsReporting`, `getBetSlipByStatus`, `urlStatistics`,
  `topUrl`, `VoltaMainWebSocket`, `VoltaWebSocket`, khung Simms 1958/1959/1966, `[22]` (313 không đọc).
- 325: `BET_RESULT` (cmd 2), phong bì `s`/`m`/`o`, `odds`/`[7]`, `[28]`, `[31]`, `PAYOUT "1"`/`"2"`, settings `"0"`/`"1"`/`"5"`, `getSetting`,
  `getConfig`, `urlHomeExposeService`, `topUrl`, toggle ngày/tuần của xếp hạng, `totalWinning`, chat dạng Simms.
