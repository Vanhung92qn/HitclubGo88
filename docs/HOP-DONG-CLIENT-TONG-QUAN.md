# Hợp đồng client — bản tổng quan (Sunwin, Cocos 3.6.3)

Ngày: 2026-10-05. Đây là **bản đồ** để lập kế hoạch, không phải hợp đồng chi tiết từng lệnh.
Trước khi cài một tuyến nào, phải lập hợp đồng chi tiết cho tuyến đó (ô bắt buộc, ô cấm có mặt,
hỏng thì hỏng ra sao) và kiểm lại từng dòng dẫn bên dưới.

Đường dẫn rút gọn: mọi tệp `*.ts` nằm dưới `Client/assets/<bundle>/_restored_scripts/`.
Viết tắt: **GPM** = `lobby/…/r000/GamePlayManager.ts` · **LVC** = `lobby/…/r002/LobbyViewController.ts` ·
**TVC** = `base-tableview/…/r000/TableViewController.ts` · **MNC** = `minigame/…/r002/MiniGameNodeController.ts`.

Mức tin cậy: **[TỰ ĐỌC]** = người lập kế hoạch đã mở tệp kiểm · **[AGENT]** = agent rà quét đọc và dẫn
dòng, chưa kiểm lại từng dòng.

---

## 1. Khởi động client (trước khi đăng nhập)

1. Tải `endpoints.json` ở gốc trang → `window.__EP_JSON__` (lớp client của ta, `Client/_TAI_LIEU/lop-client/README.md`).
2. Tải cấu hình web `web_config_1` (mặc định `cau-hinh/swebv363.json`), hỏng thì `web_config_2`; toàn bộ
   JSON lưu vào `localStorage.S_GAME_CONFIG`; **`brand`/`appName` bị client ghi đè thành `sun.win`/`sunprod`**
   (`WebDownloadingView.ts:212-217, 399-441`) [AGENT] ⇒ khoá `loginConfig["sun.win"]` trong cấu hình là
   khoá kỹ thuật, phải giữ đúng chữ.
3. Tải `rs_domain + bundles/bundle_config.json`, rồi từng bundle `rs_domain/bundles/<tên>-<md5>/…`
   (`WebDownloadingView.ts:304-356`, `BundleManager.ts:1526`) [AGENT]. `rs_domain` **phải kết thúc bằng `/`**
   (`mock/cau_hinh_swebv363.json` ghi chú).
4. `GET host_domain/acs?command=get-bid` → cấu hình backend: `services.{id,sa,paygate,mission,ca}`,
   `cardGameLobby.{jsonWebsocketEndpoint,binaryWebsocketEndpoint}`, `miniGameServer.{websocketEndpoint,binaryWebsocketEndpoint}`,
   `livestreamConfigs` (**bắt buộc có** — thiếu thì `TypeError` bị **nuốt** (`BEConfigLoaderView.ts:359-360`): 10 s sau
   màn đăng nhập vẫn hiện nhờ bộ đếm dự phòng, nhưng `services` không được nạp ⇒ không đăng nhập được), `servers` (mảng)…
   (`mock_p7.py:230-254`) [TỰ ĐỌC; sửa 2026-10-05].
   URL WebSocket phải **tuyệt đối** (`new URL()` trong `setToken`, `LoginPopup.ts:421, 458-471`); cấm `?` chỉ với bản
   **native** — bản web gắn `?token=` bằng `URLSearchParams` (`LoginPopup.ts:414-427`) [sửa 2026-10-05].
5. `api100` = khoá `api100` của `endpoints.json` nếu có, nếu không client **tự suy**
   `https://api100.<2 nhãn cuối của services.id>` (`GameConfigManager.ts:611-636`) [AGENT]. Ta đặt `"/api100"` (tương đối).

**Đã chứng minh ở P2** (2026-10-05, `docs/NHAT-KY.md`): client thật trên Chromium, một origin + đường dẫn (`/rs/`, `/gw/`,
`/api100/`), tới màn đăng nhập với 21/21 phép kiểm mạng/console. Khẳng định cũ dựa trên `doc_lap.py` **không có bằng chứng**
trong repo (không nhật ký trình duyệt, không ảnh). Dữ liệu của `mock_p7.py` do agent cũ **tổng hợp từ mã client**
(`mock_p7.py:7-8`), chưa từng đối chiếu máy chủ thật — mã client mới là nguồn sự thật.

## 2. REST

- Phong bì trả về chủ yếu `{status: 0, data: …}`; `jackpot/all` dùng `{code: 0, data: …}` (`mock_p7.py:307-308`) [TỰ ĐỌC]
  — đường dẫn thật là `<api100>/gameapi/public/jackpot/all` (`BEConfigLoaderView.ts:461-479`; so lỏng `code == 0`; sai
  phong bì ⇒ client hiện **số hũ giả ngẫu nhiên**, `FullScreenGameItemView.ts:159-178`) [sửa 2026-10-05].
- Body `status: 500` khởi động vòng làm mới token, `503` hiện popup bảo trì (`GameHTTPNetwork.ts:116-124`) ⇒ tuyến công
  khai không bao giờ trả hai số đó; lệnh lạ trả HTTP 400.
- 🔴 Client gửi `accessToken` **thô** trong header `Authorization`, **không có tiền tố `Bearer`**
  (`base/…/r001/GameHTTPNetwork.ts:145, 246, 410`: `setRequestHeader("Authorization", o.serverAccessToken)`) [TỰ ĐỌC]
  ⇒ bộ xác thực phía server phải đọc header thô.
- Lỗi đăng nhập phải trả `{status: 0, data: {status: 1, data: {message}}}` — lớp ngoài khác 0 thì client
  **im lặng chờ hết đồng hồ 10 giây** (`mock_p7.py:124-127`) [TỰ ĐỌC].
- Khoảng **75 lệnh** (`command=` / `{command: …}` / `suffix + "…"`), gom nhóm [TỰ ĐỌC — danh sách từ `grep`]:

| Nhóm | Lệnh |
|---|---|
| Khởi động | `regdis`, `get`(-bid), `getTime`, `getIP`, `getCaptcha` |
| Đăng nhập / tài khoản | `loginToken`, `loginAccessToken`, `loginWebHash`, `registerWebHash`, `refreshToken`, `forgotPassword`, `forgotPasswordVerify`, `changePass`, `changePassword`, `updateUsername`, `updateBranchUsername`, `updateDisplayName`, `updateAvatar`, `getAvatars`, `checkUserByUsernameOnWeb`, `agencyLogin` |
| Xác minh / OTP | `registerEmail`, `verifyEmail`, `sendEmailOTP`, `activePhone`, `deactivePhone`, `getOTPCode`, `submitOTP` |
| SmartPay | `loginSmartpay`, `checkLoginSmartpaySessionV2`, `verifyLoginSmartPayOTP`, `transferSmartPayOTP` |
| Nạp | `createTransactionSlip`, `createTransactionSlipOTP`, `createCryptoTransactionSlip`, `createUSDTTransactionSlip`, `fetchCryptoConfig`, `getCryptoAddress`, `fetchUSDTInfo`, `generateQRCode`, `fetchBankLookup`, `chargeCa`, `createCodePay`, `checkCodePay`, `changeCodePay`, `fetchActiveCodePay`, `createDepositComplain`, `submitDepositComplain`, `fetchDepositComplains`, `fetchTransactionSlipHistory` |
| Rút | `initWithdrawalSlip`, `confirmWithdrawalSlip`, `withdraw`, `cashout`, `userCreateBankAccount`, `fetchBankAccounts`, `lichsudt`, `huydt` |
| Két / chuyển tiền | `cattienvaoket`, `checkUserTransfer` |
| Nội dung | `fetchBanner`, `getTopNews`, `fetchInbox`, `readMessage`, `deleteMessage`, `fetch` |
| Lịch sử / hũ | `fetchCardHistory`, `fetchUpdownBettingHistory`, `fetchSlotMachineHistory`, `fetchSlotJackpotHistory`, `fetchTXUJackpotHistory`, `fetchCardGameJackpot`, `fetchTopSlotMachine`, `fetchSpinBoard` |

## 3. Đăng nhập

> **Đã thay bằng `docs/HOP-DONG-DANG-NHAP.md` (P3, 2026-10-05)** — hợp đồng đầy đủ, có `file:dòng`, và vá client #1 đã
> bỏ hẳn thư viện mô tả dưới đây. Phần này giữ lại như mô tả **bản gốc**, đã sửa bốn chỗ sai của bản trước.

- Bản gốc: đăng nhập / đăng ký từ popup đi qua `AuthenHandler` → thư viện `_chunks_common/auth-lib-prod.es.ts`
  (đã bị làm rối mã): iframe ẩn tới `authorizationEndpoint?data=<phong bì mã hoá>` → trang trả về
  `postMessage({type:'SW_CODE', code})` → `POST tokenEndpoint {code, code_verifier}` (PKCE)
  (`mock_p7.py:118-193`) [TỰ ĐỌC]. Không kiểm `origin` của postMessage; `nonce` **không bao giờ** tới token endpoint.
- Khoá RSA-2048 (SPKI base64 + hậu tố 32 ký tự làm mật khẩu PBKDF2) nằm cứng **trong** thư viện ở
  `auth-lib-prod.es.ts:536` và `:626` (bản trước ghi nhầm `:253`) [AGENT, đã chạy lại module trong Node để giải].
- Tự đăng nhập lại khi tải trang gửi **refresh token**, KHÔNG gửi mật khẩu: `getTime` → `POST services.id
  {command:'loginToken', refreshToken, …}` (`LobbyViewController.ts:956-968`) [TỰ ĐỌC]. Mật khẩu base64 lưu ở
  `TE9HR0VEX1BBU1NXT1JE` chỉ để điền sẵn ô (bản trước ghi sai là dùng để tự đăng nhập).
- Phản hồi đăng nhập qua thư viện cũ có **HAI lớp** (`{status, data:{status, data:{…}}}`: `AuthenHandler.ts:60-62` chỉ
  chuyển `data` khi lớp ngoài là 0, rồi `LoginPopup.ts:433-451` đọc `status`/`data` lần nữa); `loginToken` trả **một** lớp
  (`LobbyViewController.ts:1369-1372` nhận cả hai) [TỰ ĐỌC].

## 4. WebSocket — các kết nối

Phong bì chung: **mảng** `[type, zone, …]`. Loại yêu cầu (`Define.ts:1146-1154`) [TỰ ĐỌC]:
`1 LogIn · 2 LogOut · 3 JoinRoom · 4 LeaveRoom · 5 RoomPlugin · 6 ZonePlugin · 7 Ping`.
Loại phản hồi (`Define.ts:1138-1145`) [TỰ ĐỌC]: `1 LogIn · 2 LogOut · 3 JoinRoom · 4 LeaveRoom · 5 Extension · 6 Ping`.

| Kết nối | URL lấy từ | Zone | Bundle phụ thuộc | Mã hoá |
|---|---|---|---|---|
| **Sảnh / game bài** `GameNetworkHandler.ts:37-39` [TỰ ĐỌC] | get-bid `cardGameLobby.*` | `Simms` (+ plugin `channelPlugin`) | lobby, base-tableview, base-card-game, tlmn, sam, binh, phom, poker, lieng, xito, blackjack, xocdia, base-betting-game | **MessagePack**; JSON chỉ khi URL trang có `?useCardGameWSJson=true` |
| **MiniGame** `MiniGameNetworkHandler.ts:41` [TỰ ĐỌC] | get-bid `miniGameServer.*` | `MiniGame` (plugin `taixiuPlugin`, `slotMachinePlugin`, `updownPlugin`, `lobbyPlugin`) | minigame (Tài Xỉu), slot_mnpk, slot_kimcuong, slot_trenduoi, dragonball, slot_avenger, slot_haitac, slot_thantai, slot_thuycung | **MessagePack**; JSON chỉ khi `?useWSJson=true` |
| Bầu Cua `GameNetworkBauCuaHandler.ts:30` [AGENT] | `cardGameServer2.websocketEndpoint` / `ws_bc` | `Simms`, LogIn mang **tên + mật khẩu** ở vị trí [2],[3] (`:92`) | baucua | JSON |
| Dual `DualSocket.ts:47` [AGENT] | `shakedisk_ws_url` / `ws_dual` | `ShakeDisk` | xocdiatulinh, baucualocthu | JSON |
| Rồng Hổ `RongHoNetworkHandler.ts:52` [AGENT] | `rongho.wsURL` | `ShakeDisk` | rongho | JSON |
| Sun Rồng `SDBNetworkHandler.ts:65` [AGENT] | `dragon_ball_ws_url` | `XGame` | superdragonball | JSON |
| Aviator `AviatorNetWorkHandler.ts:134` [AGENT] | `ws_aviator` | `XGame` | aviator | JSON |
| Livestream (7 loại) [AGENT] | `livestreamConfigs.*` | `Livestream` | các bundle livestream | JSON |
| Không theo phong bì Simms [AGENT] | — | — | c5-* (JSON `{code,tableId,…}`), lode/lodesieutoc (`{command:n}`), sbdaga, cc30-* (có socket.io) | — |

Chế độ `ALONE` của game bài (`AloneNetworkManager.ts`) hiện chưa bật trong bản build này.

### Khung sảnh (`Simms`) [AGENT, dòng LogIn/Ping TỰ ĐỌC]

| Hướng | Khung |
|---|---|
| C→S LogIn | `[1,"Simms","","",{info,signature,pid,subi}]` (`GameNetworkHandler.ts:96-102`) |
| C→S Ping | `[7,"Simms",n+1,0]` (`MiniGameNetworkHandler.ts:103-114`) → **S→C `[6, n+1]`** (client đọc chỉ số [1], `GPM:626-628`) |
| C→S JoinRoom / LeaveRoom | `[3,"Simms",rid,pwd]` / `[4,"Simms",rid]` |
| C→S ZonePlugin / RoomPlugin | `[6,"Simms","channelPlugin",{cmd…}]` / `[5,"Simms",roomId,{cmd…}]` |
| S→C LogIn | `[1, ok, …, msg@5]` — thất bại hiện popup với thông điệp ở chỉ số 5 (`GPM:461-510`) |
| S→C LogOut | `[2, _, reason@2]` — 1/2 bị mời ra · **4 đăng nhập nơi khác** (khoá kết nối lại) (`GPM:515-596`) |
| S→C Extension | `[5, {cmd…}]` |

Lệnh sảnh chính [AGENT]: `100 USER_INFO` (`As.gold`, `As.safe`, `id`, `dn`, `uid`, `ph`, `a`, `vba`, `lr`/`lg` tự vào lại bàn; `dn` rỗng ⇒ client gửi `309 {dn}`) ·
`104` (`ur`, `bcm[]` là MẢNG, `na`) · `300 GET_TABLES` (client hỏi mỗi 5 s, `{gid,aid:1}` → `rs[{rid,b,mM,gid,Mu,uC,hpwd,sid,MMBI,mMBI,inc}]`) ·
`307/313/308` chơi nhanh / tạo bàn · `310 REFRESH_MONEY` (`As{vip,gold,chip,safe}`) · `315/316` giữ chỗ · `317 GET_JACKPOTS` (`Js[]`).

### Bẫy hỏng-im-lặng đã biết [AGENT]
- 🔴 `ri.sid` / `lr.sid` phải bằng `serverId` hiện tại (**0** trên socket sảnh) hoặc khớp `servers[].id` của get-bid — sai là **vào bàn thất bại không báo gì** (`GPM:94-134`).
- `cmd 1` phải có ô `mgs` (client đọc `.length`) (`LVC:2018-2030`).
- `cmd 104.bcm` phải là mảng; `317.Js` phải là mảng (client gọi `.forEach`).
- Cặp ô khác mỗi chữ hoa `MMBI` / `mMBI` trong `cmd 300` — đúng loại cặp đã làm sập kết nối ở hệ cũ khi tuần tự hoá JSON không phân biệt hoa thường.

### Game bài — chung một socket, mã lệnh VA NHAU [AGENT; va chạm 704 TỰ ĐỌC]

| Bundle | gid | Lệnh riêng |
|---|---|---|
| tlmn | 1 | 250-254 |
| sam | 2 | 700-706 |
| binh | 4 | 600, 602-607 |
| lieng | 5 | 699-702, 704-706, 708-710 |
| poker | 6 | 698, 699, 709, 750-754, 757-760 |
| xito | 7 | 699, 800-805, 808-811 |
| phom | 8 | 850-858 |
| blackjack | 13 | 1000-1012 |

Ví dụ va chạm: `704` = `BAO_SAM` ở Sâm (`Define.ts:1297`) nhưng = `RAISE` ở Liêng (`AloneLiengMessageCode.ts:22`);
`701`/`702` cũng khác nghĩa giữa hai game. Khung trong phòng không mang `gid` ⇒ **server định tuyến theo phòng**.

**Mã hoá lá bài** (`MauBinh_CardLib.ts:46-52`) [TỰ ĐỌC]: số nguyên 0..51 = `(hạng−1)·4 + chất`, chất 0 ♠ · 1 ♣ · 2 ♦ · 3 ♥,
hạng 1 = A … 13 = K; `-1` = lá úp. **Trùng khớp** `_ke-thua/CardGame-rules/Cards/Card.cs`.

### MiniGame [AGENT]
- Đăng nhập xong client đăng ký Tài Xỉu (`1005`) và slot qua `lobbyPlugin` (`10001`/`10002`); `10000` đẩy hũ.
- **Tài Xỉu** (gid 100, `taixiuPlugin`): `1005 SUBSCRIBE_INFO` (`sid, gS, rmT, htr, gi, ag, ac, cH, J`) · `1000 BET` ↑`{b,aid,sid,eid}` (eid 1 Tài, 2 Xỉu) ↓`{aid,eid,tB,tEB,tU}` · `1002 START_GAME` · `1003 SHOW_RESULT {d1,d2,d3}` · `1004 CALCULATE_RESULT_MONEY` · `1007…1011` thống kê / cập nhật cược / lịch sử / cược miễn phí / chat.
- **Mini slot** (`slotMachinePlugin`, payload có `gid`): `1300/1301` đăng ký hũ · `1302 SPIN` ↑`{b,aid,ls,gid}` ↓`{sbs,aid,mX,iJ}` · `1303/1305` tự quay · `1304` hũ · `1308` quay miễn phí.
- **Trên Dưới** (gid 206, `updownPlugin`): `1500-1504`.
- Số dư chủ yếu do client **kéo**: sau cược/quay, client gửi `310` trên socket **sảnh**; server cũng có thể đẩy `310`.

### Giữ kết nối [AGENT]
Đăng nhập xong: chờ 5 s → ping → chờ 5 s; không có pong ⇒ client tự `reconnect()` (tối đa 100 vòng).
Server đóng socket thì client chỉ ghi log, việc nối lại trông vào vòng canh ⇒ chậm tới ~10 s.
Nối lại chỉ khi `IS_LAST_LOGIN_SUCCEED == "true"`; bàn đang chơi khôi phục qua `USER_INFO.lr`/`lg`.

## 5. Đối chiếu với tài liệu Go88 cũ (`_ke-thua/tai-lieu-cu/`) [AGENT]

- `PROTOCOL.md` **không phải** Simms — là thiết kế nội bộ v1.2 (phong bì đối tượng `{i,t,g,c,d,x}`); client này không đọc được.
- `GO88-*-HOP-DONG.md` mới là Simms: **cùng** phong bì mảng, loại 1-7, zone `Simms`, `channelPlugin`, `[5,{cmd}]`.
  Khác: mã hoá (Go88 JSON, đây MessagePack), dữ liệu LogIn, định dạng ping/pong (Go88 dùng chuỗi, đọc chỉ số [2]).
- Lệnh sảnh **trùng số và nghĩa**: 1, 5, 100, 102, 103, 106, 200, 202-205, 300, 303-305, 307, 308, 310, 311, 313, 315, 316…
  **Trùng số khác nghĩa**: 7, 10, 206, 317 (gửi `317` kiểu Go88 là client ném lỗi ở `LVC:2011`).
- Game bài: gid TLMN 1, Sâm 2, Binh 4, Liêng 5, Poker 6, Xì tố 7, Phỏm 8 **trùng**; Mậu Binh 600-607 **trùng hẳn**;
  Liêng 699-710 trùng số; Sâm 700-706 trùng. **Không có** hợp đồng Go88 cho TLMN 250-254, Poker, Xì tố, Phỏm, Blackjack.
- ⇒ Hợp đồng Go88 cũ là **tài liệu tham chiếu tốt**, nhưng từng lệnh phải kiểm lại với mã client Sunwin trước khi dùng.
