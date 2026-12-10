# Hợp đồng dây — Sicbo "Tài Phú" (gid 407, bundle `cc30-sicbo-taiphu-3979`)

Ngày: 2026-10-11 (A.2, bản đầu). Luật: `backend/src/Games.Sicbo` (A.3). Thiết kế: `docs/THIET-KE-SICBO.md` (chưa viết).

**Nguồn:** mã client ở `C:\SourceCode\Client\assets\` (repo Client). Ký hiệu:
- **[TỰ ĐỌC]** — người lập đã tự mở dòng đó ngày 2026-10-11;
- **[AGENT]** — lượt trinh sát chỉ-đọc cùng ngày dẫn dòng, chưa tự mở lại (phải tự đọc trước khi cài phần dựa vào nó);
- **[LIVE]** — bắt khung trên bản Sunwin đang chạy (`web.sunwin.review`, 2026-10-11 ~15:20 giờ máy, tài khoản thử của chủ dự án,
  CHỈ XEM, không cược). Bản live có thể là client mới hơn bản dịch ngược của ta (lý do ghi trước đây — ký hiệu giữ chỗ nhị phân
  khác — đã sai, §3.4) ⇒ **hình dạng dây lấy theo mã client của ta**; số liệu live chỉ dùng cho **tham số game** (thời lượng, trần cược, tỷ lệ, thưởng,
  MD5). Tệp bắt nằm ngoài repo (có tên và chat của người chơi khác), token đã che.

**Viết tắt** (gốc `Client/assets/`):

| Viết tắt | Tệp |
|---|---|
| GN | `_restored_scripts/_chunks_common/game-network.ts` (socket.io-client 2.1.2 + lớp MessageManager/SocketManager) |
| BGS / BGT | `cc-common/_restored_scripts/r023/BTGameState.ts` / `BTGameStateTable.ts` |
| KM | `cc-common/_restored_scripts/r024/BTKeyMapping.ts` |
| BGW / BBW | `cc-common/_restored_scripts/r025/BTGameWriter.ts` / `BTBetWriter.ts` |
| GBM | `cc-common/_restored_scripts/r023/bt-betting-gate-manager.ts` |
| LCA / CN / GNW | `cc-common/_restored_scripts/r003/loadConfigAsync.ts` / `r000/connectNetwork.ts` / `r000/globalNetwork.ts` |
| EC | `cc-common/_restored_scripts/r032/EnumCurrency.ts` |
| APC | `mock/_restored_scripts/r000/appConfig.ts` |
| CFG / GS / GW / MD5 | `cc30-sicbo-taiphu-3979/_restored_scripts/r000/Config3979.ts` / `r000/GameState3979.ts` / `r000/GameWriter3979.ts` / `r002/MD53979.ts` |
| GHN | `base/_restored_scripts/r001/GameHTTPNetwork.ts` |

---

## 1. Mở game và cấu hình

| Hạng mục | Giá trị | Nguồn |
|---|---|---|
| Biểu tượng sảnh | `ico_sicbo` mang `gameID: 407`; danh sách sảnh bật nó | `ico-game-pack/data/prefabs/ico_sicbo.prefab:393`; `deploy/client/available-games.json:12` [TỰ ĐỌC] |
| gid → bundle | 407 (`SICBO`) → `cc30-sicbo-taiphu-3979`, scene `R3979L` (toàn màn hình, không phải popup như Tài Xỉu) | `base/…/r000/Define.ts:405, 600-604`; `base/…/r000/GameInfo.ts:178` [TỰ ĐỌC] |
| Mã dịch vụ trên dây | `"3979"` (khác gid) | CFG:36 [TỰ ĐỌC] |
| Token | `localStorage["user_token"]` = accessToken của sảnh (sảnh ghi sau mỗi lần làm mới token) | GHN:380-382 [TỰ ĐỌC]; CN:19-27 [TỰ ĐỌC]; APC `USER_TOKEN: "user_token"` |
| URL máy chủ | `SOCKET_URL`, `API_URL` của cấu hình cc30. Bản build có giá trị che (XOR, trỏ `khong-cau-hinh.invalid`) | APC:11-21 [TỰ ĐỌC] |
| Cấu hình từ xa | nếu `REMOTE_CONFIG_URL_FULL` có giá trị (lấy từ `endpoints.json` khoá `mock.REMOTE_CONFIG_URL_FULL`, hiện `""`), client tải JSON đó và **thay trọn** cấu hình bằng nó (không trộn). Lỗi ⇒ dùng bản lưu `appConfigLocalStore` hoặc bản gốc | LCA:36-49, 74-88 [TỰ ĐỌC]; `_TAI_LIEU/lop-client/build-templates/web-mobile/endpoints.json:129` [TỰ ĐỌC] |

⇒ **Vá client (đã được phép):** đặt `mock.REMOTE_CONFIG_URL_FULL` trỏ về server; server phục vụ JSON đủ khoá, viết thường
(`IS_DECODE: false` hoặc vắng — LCA:90-96 chỉ giải mã khi `IS_DECODE`):
`{"API_URL": "https://<host>/cc30/", "SOCKET_URL": "wss://<host>", "USER_TOKEN": "user_token", "IS_PRODUCTION": true}` — đủ
khoá cho đường Sicbo (§2.1). (Sửa 2026-10-11, B4 — bản trước ghi `SOCKET_URL "wss://…/cc30"`, **sai**: client mở
`SOCKET_URL + "/?token=…"` [TỰ ĐỌC] GN:1223, đường của URL là namespace của socket.io ⇒ `/cc30` sẽ thành namespace `/cc30`.)

## 2. REST (gốc `API_URL`)

| Lệnh | Gọi khi | Hình dạng | Nguồn |
|---|---|---|---|
| `POST auth/token/login` (form-urlencoded) | trước khi mở socket | gửi `token`, `device` (JSON chuỗi `{os, osVersion, platform, browser, browserVersion, language, ssid}`). Trả `{data:{userId, token, displayName, wallet, walletVersion, pWallet, walletType, avatar, currency, …}}`; **thiếu `data.userId` ⇒ client coi là không xác thực được** | GN:827-874 [AGENT]; GNW:31-58 [TỰ ĐỌC]; [LIVE] `{"data":{"walletType":["main"],"languages":["en"],"token":…,"displayName":"helo123v","wallet":"0","userId":"c5150524-…","walletVersion":"1791731675959","avatar":"avatar_02","type":"USER","pWallet":"0","currency":"VND","market":"vn"}}` |
| `GET history/getLastResult` | popup thống kê | tham số `gameId=ktrng_3979, size=100, tableId, curPage`, header `Authorization` = token; trả `{data:{resultList:[{gameNum, score, resultType, facesList:[d1,d2,d3]}]}}` | Sicbo chạy `PopupAnalytic3979.ts:246-277` (lớp con của `BTPopupItem`, **không** phải `BTPopupAnalytic.ts:157-202` mà bản trước dẫn) [TỰ ĐỌC] |
| `GET history/getLastResult` — [LIVE] | như trên | mỗi phần tử còn có `key`, `keyR`, `keyS`, `md5`, `prevBonusResults:[{gate, multiple}]` (lần thưởng gần nhất), `lastBonusCount` (số ván kể từ lần đó, tính cả ván có thưởng = 1), `timeMilli`. 100/100 ván kiểm MD5 khớp | [LIVE] `#2767489`…`#2767588` |
| `GET history/getUserHistory` | popup lịch sử của mình | tham số `gameId=ktrng_3979, size, curPage`; trả `{data:{resultList:[], totalPage, curPage, resId}}` (tài khoản chưa cược) | [LIVE] |
| `history/getStatisticHistory`, `jackpothistory/rng` | danh sách phòng ở sảnh / hũ | Sicbo không gọi (không sảnh bàn, hũ tắt) | `BTConfig.ts:243-254` [AGENT] |
| POST `action/3979/getTablePlayers` | popup danh sách người chơi (nút cạnh ghế, hiện khi > 7 người) | JSON `{currPage, pageSize:15}`, `Authorization` = token thô ⇒ `{data:{currPage ≥ 1, totalPage, players:"id:tên:avatar:tiền/100:,…"}}` — người chơi viết như ghế trong `ps` (client nhân hệ số bàn), giàu trước; client tự bỏ mình và người đã ngồi ghế; currPage 0 ⇒ client không làm gì (vòng quay mãi). Cài 2026-10-13: người có socket + khách của bàn ảo (tiền ảo, `docs/THIET-KE-SICBO.md` §4.12; từ 2026-10-16 khách là tên đám đông `CrowdNames` dành cho Sicbo, không còn bot ví) | BTPopupListUser.ts:150-212, BGS:1744-1762, BTPlayerWriter.ts:71-88, 140-162 [TỰ ĐỌC] |

`API_URL` của bản live: `https://api.wsktnus8.net/v2/` [LIVE] — chỉ để biết, không dùng.

### 2.1 Đã cài (B4, `backend/src/Platform.GameHost/Games/Sicbo/SicboRest.cs`) [TỰ ĐỌC mọi dòng dưới đây, 2026-10-11]

Viết tắt thêm: SR = `cc-common/…/r003/serviceRest.ts`, PA / PH = `cc30-sicbo-taiphu-3979/…/r007/PopupAnalytic3979.ts` /
`r009/PopupHistory3979.ts`, PTW = `cc-common/…/r038/BTPopupTopWinner.ts`.

- **Gọi thế nào:** ba popup bắn `CALL_API` → BTDirector.ts:115-121 → BGS:1633-1659 → `SR.getWithHeader` với `Authorization` =
  token **thô** (không `Bearer`). Mọi câu trả lời là `{"data": …}`.
- **Token hỏng / hết hạn:** client **không** có nhánh riêng — mọi mã khác 200 gọi callback lỗi (SR:105-106) ⇒ popup hiện "lỗi
  dữ liệu". Server trả **401 không thân** (có thân thì SR:105 trao thân cho popup trước rồi mới báo lỗi). DB không trả lời ⇒
  503 không thân. Login: thiếu `data.userId` ⇒ "không xác thực được" (GN:848, 860-871 → GN:749); server cũng trả 401 không thân.
- **Đơn vị tiền ở REST là XU NGUYÊN** (không /100): `wallet` so trực tiếp với Σ `betAmount` (xu) ở bt-betting-gate-manager.ts:45-47,
  GN:611/615-618 không nhân hệ số; popup in số như nhận (PH:475 `convertNumberToK`, TopWinnerItem3979.ts:105 `formatMoney`).
  Hệ số 100 của EC:17-23 chỉ cho khung bàn (`ps`, `tbd`…).
- **Khoá chỉ ra sau khi pha kết quả bắt đầu** (`reveals_at <= clock_timestamp()`); ván huỷ không bao giờ hiện.

| Lệnh | Trả (hình dạng đã cài) | Client đọc |
|---|---|---|
| `GET config.json` (không xác thực) | `{"API_URL":"https://<host>/cc30/","SOCKET_URL":"wss://<host>","USER_TOKEN":"user_token","IS_PRODUCTION":true}` | thay trọn cấu hình (LCA:74-80); `API_URL`/`SOCKET_URL` globalNetwork.ts:38-40; `USER_TOKEN` connectNetwork.ts:20-25; `IS_PRODUCTION` gameCommonUtils.ts:113-118. Khoá còn lại đọc theo kiểu "vắng là mặc định" (`LOGIN_IFRAME`, `DEV_ENV`, `ENABLE_BGM/SFX`) |
| `POST auth/token/login` | `{"data":{"walletType":["main"],"languages":["en"],"token":"<token gửi lên>","displayName":"…","wallet":"<xu, chuỗi>","userId":"<player id, chuỗi>","walletVersion":"<entry_seq của ví chính, chuỗi>","avatar":"avatar_NN","type":"USER","pWallet":"0","currency":"VND","market":"vn"}}` — đúng thứ tự live | GN:848-857 (`parseInt` wallet/walletVersion/pWallet; GN:611 bỏ số dư có `version` cũ hơn) |
| `GET history/getLastResult` | `{"data":{"resultList":[{"gameNum":"#<gn>","score":<tổng>,"resultType":3\|4\|11,"facesList":[d1,d2,d3],"key":…,"keyR":"d1-d2-d3","keyS":"\|","md5":…,"prevBonusResults":[{"gate":g,"multiple":m}],"lastBonusCount":n,"timeMilli":<opens_at ms>}]}}` — tối đa `size` (≤ 100) ván đã đóng/quyết toán, mới trước | PA:288-305, 483-495; ConnectAnalytic39773.ts:200-209 (`score` là tổng, mặt là SỐ); `resultType` Config3979.ts:61-65 |
| `GET history/getUserHistory` | `{"data":{"resultList":[{"gameNum":"#<gn>","timeMilli":…,"result":[{"facesList":["NHAT"…"LUC"],"score":…,"resultType":…,"key":…,"keyR":…,"keyS":"\|","md5":…,"bonusResults":[{"gate","multiple"}]}],"items":[{"code":<cửa>,"value":<cược>,"gain":<thắng − cược, có dấu>}],"gain":<ròng cả ván>}],"totalPage":…,"curPage":…}}` — ván ĐÃ QUYẾT TOÁN của người chơi, mới trước, tối đa 500 ván | PH:393-425, 468-504; **mặt xúc xắc là TÊN** `NHAT NHI TAM TU NGU LUC` (PH:487, 525-546) — khác getLastResult |
| `GET action/3979/getTopWinnersInfo` | `{"data":{"winners":[{"rank":1,"displayName":…,"winAmount":<xu>,"avt":"avatar_NN"}]}}` — lãi ròng > 0 của các ván quyết toán trong ngày nghiệp vụ hôm nay (Asia/Ho_Chi_Minh), cao trước, bỏ tài khoản thử, tối đa `size` (≤ 100); khi bàn ảo VÀ `Sicbo:Bots:VirtualTopEnabled` bật (quyết định chủ dự án 2026-10-14), trộn theo số tiền với tối đa 20 "đại gia" ảo của ngày (tên đám đông `CrowdNames` dành cho top Sicbo — không bao giờ là quỹ; `SicboVirtualTop`, THIET-KE §4.12) — người thắng thật giữ số tiền thật | PTW:87-99, 136-157 (popup có 10 dòng, PTW:71); TopWinnerItem3979.ts:73-107 (ẩn dòng âm) |

- `prevBonusResults` = thưởng của ván gần nhất **tại hoặc trước** ván đó; `lastBonusCount` = `gn` của ván − `gn` của ván thưởng + 1
  (đếm theo số ván, ván huỷ cũng tính; không có thưởng trong 1.000 ván trước ván cũ nhất được liệt kê ⇒ `[]` và `0`).
  `timeMilli` = lúc ván mở: từ mẫu live, `timeMilli` của `#2767588` cách lúc mở ước tính ±16 s, cách lúc lộ kết quả ~40 s.
  Client **không đọc** ba ô này ở getLastResult (không dòng nào trong `Client/assets` đọc `prevBonusResults`/`lastBonusCount`) — giữ cho giống live.
- `resId` của live (getUserHistory) **không** gửi: không dòng nào trong `Client/assets` đọc nó.
- `gameId` khác `ktrng_3979` ⇒ danh sách rỗng (đường `/cc30/` dùng chung cho mọi bundle cc30).

## 3. Vận chuyển (socket)

### 3.1 Kết nối

| Hạng mục | Giá trị | Nguồn |
|---|---|---|
| Thư viện | socket.io-client 2.1.2, engine.io **v3** (`EIO=3`), **chỉ** `transports: ["websocket"]`, đường `/socket.io/` | GN:1223-1253 [TỰ ĐỌC]; [LIVE] URL `wss://…/socket.io/?token=…&sv=v5&env=portal&games=all&ssid=…&EIO=3&transport=websocket&t=…` |
| Query | `token=<token>&sv=v5&env=<portal\|iframe>&games=<all\|gameId>&ssid=<ssid>` (`sv` cứng `v5`; `ssid` mặc định = token) | GN:1213-1216, 1238-1252 [TỰ ĐỌC] |
| Mở | gói engine.io `0{sid, upgrades, pingInterval, pingTimeout}`; live: `pingInterval 10000`, `pingTimeout 3000`; rồi `40` (connect `/`) | [LIVE] |
| `socket-info` | sự kiện văn bản `42["socket-info",{"server":"v5","client":"v5","sId":"<uuid>"}]`. Client lấy khoá XOR từ `sId` và **chỉ coi là đã kết nối khi nhận nó** (phát `CONNECTED_EVENT`) | GN:1329-1338 [TỰ ĐỌC]; [LIVE] `sId` = `sid` của gói mở |
| Khoá XOR | 4 byte: `sId.substring(9, 13)`, từng ký tự `charCodeAt % 128` (thiếu `sId` ⇒ `"abcd"`) | GN:1578-1584 [TỰ ĐỌC] |
| Ping/pong | engine.io v3: **client** gửi `2`, server trả `3` | [LIVE] (client gửi `2` mỗi 10 s) |
| Kênh phụ | `subscribe(ch)` mở namespace `/<ch>` với `"presence"` thay bằng `"p"`, query `token&sv=v5`. Sicbo dùng `presence-3979` (phòng/hũ), `presence-<tableId>` (bàn), `presence-3979-notify` | GN:1535-1552 [AGENT]; BGS:665, 701-704 [AGENT]; [LIVE] namespace `/p-39791215743193`, `gc: "presence-3979"` |

### 3.2 Phong bì

- **Client → server:** gói socket.io **BINARY_EVENT** (`type 5`, một phụ kiện nhị phân) tên `"q52"`, có **mã ack**; phụ kiện =
  XOR(UTF-8(JSON `{id: <messageId>, da: {ev: <event>, da: <data>, v: <version \|\| 1>}}`)) [TỰ ĐỌC] GN:1449-1503.
  Server **phải trả ack** (gói `ACK` cùng id) — client đánh dấu "gửi xong" khi nhận ack (GN:1463-1467 [TỰ ĐỌC]); lệnh cược
  chờ ack và gửi lại tối đa 3 lần (`resendCount 3, shouldWaitForACK`, BGS:518-528 [AGENT]).
- **Server → client:** BINARY_EVENT tên `"2"` (XOR) hoặc `"1"` (mỗi byte **+1**; client trừ 1), phụ kiện =
  JSON `{id, da: {ev, ch, svt, sid, eid, da}, v}` → client đổi thành `{messageId, data: {event, svt, serviceId, eventId, data,
  channelType}, version}` [TỰ ĐỌC] GN:1274-1315. Bản live: kênh riêng `/` dùng `"2"`, kênh bàn `/p-…` dùng `"1"` [LIVE].
- **`eid` duy nhất:** client bỏ khung có `eventId` trùng trong 1.000 khung gần nhất [TỰ ĐỌC] GN:401, 472.
- **`id` cũng duy nhất:** client bỏ tin có `messageId` (= `id`) trùng trong 1.000 tin gần nhất [TỰ ĐỌC] GN:702, 928. `da.da` rỗng
  (null/falsy) ⇒ client bỏ khung (GN:472). `v` của tin xuống bị bỏ — chỉ `data` đi tiếp vào game (GN:928).
- **`svt`** = đồng hồ server (epoch ms) lúc gửi; mọi mốc của §5 so với nó.
- `ch`: `"private"` (riêng người chơi), `"presence"` (cả bàn / cả phòng) [LIVE].

### 3.3 Mã hoá phụ kiện

| Sự kiện | Mã hoá | Nguồn |
|---|---|---|
| `q52` (lên), `2` (xuống) | XOR khoá 4 byte, vị trí `i % 4` | GN:1295-1315, 1491-1503 [TỰ ĐỌC] |
| `1` (xuống) | mỗi byte + 1 (client `s[c]--`) | GN:1274-1279 [TỰ ĐỌC] |
| `chat-event` | văn bản thường (không dùng ở Sicbo) | GN:1316-1328 [AGENT] |

### 3.4 Giữ chỗ nhị phân

(Sửa 2026-10-11, bước B1 — bản trước ghi "client dùng dạng chuẩn", **sai**.) SocketManager truyền cho Manager bộ phân tích
riêng: module 9473 (GN:1184, 1232; Manager dùng `e.parser`: GN:4359-4361) với phần nhị phân riêng là module 53 [TỰ ĐỌC]:
- **Lên (client ghi):** `{"p":1,"n":<số thứ tự>}` — GN:1618-1627. Gói `q52` thật: `451-<ack id>["q52",{"p":1,"n":0}]` rồi một
  tin nhị phân `04 <phụ kiện>`.
- **Xuống (client đọc):** cả `{"_placeholder":true,"num":n}` (GN:1642) lẫn chuỗi `"b<n>"` (GN:1643). Vì GN:1643, **mọi chuỗi bắt
  đầu bằng `b`** trong gói nhị phân xuống bị thay bằng phụ kiện ⇒ tên sự kiện nhị phân không được bắt đầu bằng `b`.
- Dạng `_placeholder` chuẩn ở GN:4828 thuộc bộ phân tích mặc định (module 9113) mà client **không dùng**.

⇒ Ký hiệu bắt trên live (`"b0"` xuống, `{"p":1,"n":0}` lên) **khớp** client của ta. Server của ta ghi `{"_placeholder":true,"num":0}`
và đọc `{"p":1,"n":k}` (`backend/src/Platform.Protocol/Cc30`).

## 4. Lệnh client gửi (trong `da` của `q52`)

Mọi `data` mang `serviceId` và `token`; định tuyến theo (`serviceId`, `ev`). Mỗi lệnh có `commandId` (client sinh); câu
trả lời mang lại nó trong `cId` / `commandId`.

| `ev` | `data` | Server trả | Nguồn |
|---|---|---|---|
| `client-join-game-request` | `{serviceId:"3979", token, env: 0, lang:"vi", commandId}` | `nlr` (hoặc `client-join-game-result`) — §5.1 | BGS:580-612 [TỰ ĐỌC]; [LIVE] |
| `client-betting-request` | `{serviceId, bettingDetails:[{type: <cửa 1..52>, betAmount: <xu, nguyên>}], token, gn, idx, remains?, commandId}` — `type` vắng ở Sicbo (`isSupportTraceXnFactor` = false); `idx` = số thứ tự lượt cược tăng dần của client; `remains` = các `idx` còn chờ (chưa có trả lời) của CHÍNH socket đó lúc dựng lệnh, nối `,`, vắng khi không có (BGT:531/541 `Object.keys(_mapPendingMapNumber).join(",")`) — tổng của lệnh gồm cả phỉnh của chúng; một lệnh trong đó bị trả `ep` thì client đã trả phỉnh của nó, nên server từ chối luôn lệnh nêu tên nó (và lệnh nêu tên lệnh này): `BetRefusal.NamesARefusedRequest`, vá 2026-10-13. 🔴 **`betAmount` là TỔNG của người chơi trên cửa** (đã xác nhận + đang chờ: `getTotalAmountSubmiting` = processing − fail, bt-betting-gate.ts:101-103), KHÔNG phải số cộng thêm: lệnh dựng khi lệnh trước chưa trả lời lặp lại cửa của lệnh đó ở tổng của nó (production 2026-10-12: Tài 1M, 8M, 14M, 26M ⇒ tổng 26M) | `cbr` (§5.4) hoặc `ep` với mã lỗi cược | BGT:516-545 [TỰ ĐỌC]; GBM:215-224 [TỰ ĐỌC]; BGT:75 [AGENT] |
| `glt` | `{token, serviceId}` | `mst` — ảnh chụp để nối lại (§5.7) | BGS:1090 [AGENT]; BGT:367-411 [TỰ ĐỌC] |
| `client-leave-table-request` | `{serviceId, token}` | `client-leave-table-result` | BGS:1133 [AGENT] |
| `get-chat-history` | `{serviceId:"chat-service", token, chatServiceId:"3979", groupId:<tableId>, numberRecord:40}` | `chat-history` | BGS:1442-1453 [AGENT]; [LIVE] |
| `chat-message` | `{serviceId:"chat-service", token, chatServiceId:"3979", groupId:<tableId>, content}` — 🔴 `content` = `"<id>:::<chữ>"`: client TỰ gắn id của mình (ChatPopup3979.ts:418-425); emotion = `Emotion_1..30` (TOTAL_SMILEY) | phát `chat-message` cho bàn với `content` ĐÚNG MỘT tiền tố id (gắn hai lần ⇒ client hiện chữ `2:::Emotion_23`, sửa 2026-10-13); dòng dưới id khác hay emotion không có ⇒ bỏ | BGS:1428-1439 [AGENT]; ChatPopup3979.ts [TỰ ĐỌC] |
| `client-state-request` | `{serviceId:"wallet-service-id", objectId:<userId>, stateType:"wallet-type", token, commandId}` | `state-pushed` (ví) | [LIVE] |
| `exTkn` | `{tkn, cId, sId:"0000"}`, mỗi 300 s, serviceId `"0000"` — KHÔNG có trường `token` (token ở `tkn`). 🔴 THỰC TẾ CLIENT KHÔNG BAO GIỜ GỬI: bộ hẹn `_startIntervalExtendToken` (GN:876) không ai khởi động — trong mã gốc `_chunks_common.js` tên của nó chỉ có ở bảng chuỗi, chỉ số `(909)` chỉ có ở chỗ định nghĩa (agent e2e phát hiện, kiểm 2026-10-13). ⇒ server TỰ gia hạn: sau join và sau `glt` thành công, rồi mỗi 10 phút khi socket ở bàn VÀ người chơi có gửi yêu cầu trong 30 phút qua (`Cc30Tokens.RenewWhileSeatedAsync`; server-b6 duyệt) | server GIA HẠN (chủ dự án 2026-10-13 "Gia hạn như live"): `tkn` phải là token mới nhất của socket hoặc token liền trước ⇒ cấp access token MỚI cho login còn sống (`IIdentityService.IssueAccessTokenAsync`, một câu lệnh, null khi login hết) và đẩy sự kiện socket.io THƯỜNG trên "/" `42["update-token",{"token":…}]`; cũng gia hạn một lần ngay sau khi vào bàn thành công; tối đa 1 lần / 4 phút / socket (~12 token/giờ); socket nhận token mới nhất và token liền trước. Client đổi token cho lệnh, REST và URL nối lại (GN:937-940, 1504-1508). Token vẫn chết theo login (mọi kiểm token đòi login sống) | GN:876-890, 1338-1345 [TỰ ĐỌC] |

**Chống trùng cược:** client gửi lại cùng một lô khi chưa có ack/`cbr` (BGS:518-528 [AGENT]) ⇒ server khử trùng theo
(người chơi, `gn`, `idx`) — là khoá chống trùng của giao dịch tiền. Lần gửi lại của CommandManager mang **cùng `id` (messageId) và
cùng `commandId`** với lần đầu, chỉ mã ack của gói socket.io là mới [TỰ ĐỌC] GN:346-356.

**Ràng buộc client tự kiểm trước khi gửi:** trần mỗi cửa `mxa` (lỗi cục bộ `0003`), số dư (`0026`), dừng cược trước
`nt` 2 s (`fe0030`, GS:59-61 [TỰ ĐỌC]; BGT:494-496 [AGENT]). Server vẫn phải tự kiểm tất cả.

## 5. Khung server gửi (trong `da` của `2` / `1`)

### 5.1 `nlr` — vào bàn (riêng)

[LIVE], rút gọn:
```
{"ev":"nlr","ch":"private","svt":1791732051549,"sid":"3979","eid":"…","da":{
  "userInfo":{"tableId":"39791215743193","mdu":{"dn":"helo123v","mn":0,"av":"avatar_02","eui":"756776","env":0}},
  "<userId>":{"v":18,"gn":"#2767574","tId":"39791215743193","pi":"756776:helo123v:avatar_02:0:0:","st":"p","mn":0},
  "<tableId>":{"tId":"…","v":89722602,"gn":"#2767574","cp":1080,"ps":"<7 người, §6>","bam":1000,"mxa":"…","gr":"…",
    "er":"1:2,1:3,1:4","rob":"1000,5000,…,50000000","rh":"4,4,3,…","lhr":"1,3,5:9:4","cs":"1:<st>:<nt>","tbd":"…",
    "st":"t","rc":"THB:800,USD:20000","lbn":"31:10|5","md5":"791dc0c8…"},
  "groupId":"3979","serviceId":"3979","gc":"presence-3979","cId":"<commandId của lệnh vào>"}}
```
Client: lấy người chơi ở khoá `userId` (hoặc `"player"`), bàn ở khoá `userInfo.tableId` (hoặc `"table"`); **thiếu một trong hai
⇒ Panic_Mode** [TỰ ĐỌC] BGS:538-569. Ghép câu trả lời theo `cId`/`commandId` = commandId của lệnh vào [TỰ ĐỌC] BGS:604-611.

Dòng người chơi (cả trong `mst`) [LIVE, 2 nlr + 17 mst, 2026-10-12]: chỉ `{v, gn, tId, pi, st:"p", mn}` khi chưa cược — không
`cs`, không `idx`. Server của ta thêm `pbd`/`ttb` khi đã có cược và `idx` "curIdx:lastIdx" khi đã đánh số lệnh (BGT:423-441,
488-495: thiếu `idx` thì client đánh số lại từ 1 ⇒ trùng idx đã nhận ⇒ lệnh mới bị coi là gửi lại). Vào bàn ở pha 3/4: dòng
người chơi mang kết quả (`dr`, `gwr`, `gb`, `key`/`keyS`/`keyR`, pha 4 thêm `brs`/`wam`/`prd`/`pwr`/`tbr`) **và `cs` của
pha** — client phân biệt "hiện kết quả có hoạt ảnh" (pha 3) với "đã hiện" bằng `3 !== l.cs` [TỰ ĐỌC] GameWriter3979.ts:187-232,
286-294. Bảng trong `nlr`/`mst` ghi `v` = phiên bản `tsu` của pha đó − 1: một `tsu` cùng pha xếp hàng sau lệnh vào không bị
coi là cũ (BGT:209-224).

### 5.2 `tsu` — đổi trạng thái bàn (kênh bàn)

`{tId, v, gn, cp, ps, cs, tbd, st, md5?}` [LIVE]. `v` (phiên bản bàn) phải **tăng ngặt**, không thì Panic_Mode [TỰ ĐỌC] BGT:209-224.
[LIVE, 71 tsu]: `md5` chỉ ở pha 1–2 (và 0), không ở 3–4; `tbd` luôn có (chuỗi rỗng khi chưa ai cược). Live gửi `tsu` pha 0
**một lần trên 18 ván** — các ván khác client hết giờ chờ ⇒ glt ⇒ mst. `tsu` pha 0 live mang thêm `er, gr, mxa, rh, lhr, lbn,
tw`: khi `gn` đổi client xoá ván cũ và cập nhật lịch sử, kết quả trước, thưởng trước từ chính khung này [TỰ ĐỌC]
GameWriter3979.ts:353-420. **Server của ta gửi `tsu` pha 0 mỗi ván**, mang `er, gr, mxa, rh, lhr, lbn` (bỏ `tw` — hạng chuỗi
thắng của ghế, PlayerWriter3979.ts:33-50; vắng thì không ai có hạng).

### 5.3 `tbr` — tổng cược cả bàn (kênh bàn, ~0,4 s một lần khi có cược)

`{lbd:[{<playerId>:"<cửa>:<tiền>,…"}, {"a":"…"}], tId, v, gn, tbd, psm}` [LIVE]. `gn` phải là ván đang chạy; **`v` không được
nhảy quá 1** so với `tbr` trước, không thì Panic_Mode [TỰ ĐỌC] BGT:226-245 ⇒ **không được bỏ khung `tbr` nào** của một socket
(bộ đếm `v` của `tbr` riêng theo ván — live 65, 66… — khác `v` của `tsu`).
[LIVE, 1.363 `tbr`]: `lbd` = cược MỚI từ `tbr` trước — người ngồi ghế dưới id (`{"994158":"17:2000"}`), mọi người khác cộng theo
cửa dưới `"a"`, xu/100; client bay phỉnh từ ghế hoặc từ đám đông, bỏ khoá của chính mình (BetWriter3979.ts:23-50). `psm`
= tiền người ngồi ghế vừa đổi (`"994158:278480.1"`); server của ta ghi cả 7 ghế — client chỉ cập nhật ghế có tiền khác
(BetWriter3979.ts:69-84), nên như nhau. `cp` live 1.063–1.182.
**Server của ta, từ 2026-10-13 — bàn ảo** (`docs/THIET-KE-SICBO.md` §4.12): `lbd` và `tbd` gồm cả tiền của bàn ảo — khách ngồi ghế
dưới id của nó (id có trong `ps`), đám đông cộng vào `"a"` (khách đứng không cược), mọi số là tổng phỉnh (bội 1.000 xu ⇒ bội 10 trên
dây); `tbd` = tiền thật (DB) + tiền ảo đã kể; `psm` của khách là tiền ảo (khách ngồi ghế là khách giàu nhất: thường vài chục triệu tới
200 tr). Không gì của bàn ảo vào dòng riêng của người chơi (`pbd`, `ttb`, `mn`).

### 5.4 `cbr` — xác nhận cược (riêng)

Dữ liệu người chơi (§6) kèm `cId`/`commandId` = các commandId đã ghi, nối `;`. Client: bỏ qua nếu `gn` khác ván đang chạy hay
`version` không lớn hơn bản đang giữ; khớp commandId thì xoá lượt chờ, đọc `pbds` (cược của mình theo cửa) [TỰ ĐỌC]
BGT:248-283. Không có `cbr` mang commandId trong 3 s ⇒ Panic_Mode [TỰ ĐỌC] BGT:549-560. **Không bắt được trên live**
(không cược) — theo mã client.

### 5.5 `pse` — kết quả (riêng, đầu pha 3)

[LIVE]: `{"cs":"3:<st>:<nt>","keyR":"6-6-5","keyS":"|","key":"_!S}qrp3$M-b82rXi3QDW]q)~[-h6[!5>~A,q","gwr":"2,3,10,32,37,38,52",
"v":20,"nw":0,"gb":"10:10","dr":"6,6,5:17:3"}` — `dr` = `"d1,d2,d3:tổng:loại"` (3 Tài, 4 Xỉu, 11 Bão), `gwr` = mọi cửa thắng,
`gb` = cửa thưởng:hệ số (vắng khi ván không có thưởng). GW:468-564 [TỰ ĐỌC]: `dr` + `gwr` ⇒ hiện xúc xắc, thời lượng `(nt − svt)/1000`.
`gbr` (riêng người nhận, chỉ khi người đó cược cửa thưởng) = `"<cửa>:<tiền nhận về ở cửa thưởng, xu/100>"` ⇒ banner thắng
thưởng của CHÍNH mình (x2/x5/x10/x88, đếm tiền: ShowResultState3979.ts:144-145, BigWin3979.ts:90-126); cũng có trong hàng
người chơi khi vào giữa pha 3/4 (GW:182-198). Live chưa bắt được ván mình thắng thưởng ⇒ số tiền [SUY LUẬN] = tiền nhận về
ở cửa đó (cược × tỷ lệ × hệ số, như `prd`). Trước 2026-10-13 không gửi ⇒ banner không bao giờ hiện.

### 5.6 `pfe` — kết thúc ván (riêng, đầu pha 4)

[LIVE, đo 3 ván 2026-10-12, khớp đến từng đồng]: `prd` = `"<ghế>:<cửa>|<GỘP>;…,a:<cửa>|<GỘP>;…,<mình>:<cửa>|<GỘP>;…"` — tiền
bay từ ô thắng về từng ghế, về nhóm "a" (mọi người chơi không ngồi ghế, trừ mình) và về mình, **gộp** (cược × tỷ lệ × thưởng);
`pwr` = `"<ghế>:<tổng gộp>,…,a:<tổng gộp>"` (+ `,<mình>:<tổng gộp>` khi mình thắng — client bỏ qua id của mình trong `pwr`
(BTGameWriter.ts:161) nhưng chỉ hiện "+tiền" của mình khi `pwr` không rỗng: thắng một mình thì trước đây không thấy). Kiểm: ván 6-6-5 thưởng Đôi 6 ×10 — Tài: (ghế + a) gộp 1.367.540 ⇒ ròng 683.770 =
`tbr` 3:683770; Tổng 17 (1 ăn 61): gộp 1.187.670 × 60/61 = 1.168.200 = `tbr` 52; Đôi 6 (11 × 10 = 110): gộp 1.625.800 × 109/110
= 1.611.020 = `tbr` 10. Client dùng `prd` cho chip về ghế (FinishState3979.ts:84-104), `pwr` cho số thắng hiện cạnh ghế
(BTGameWriter.ts:152-181). Của mình: `wam` = tổng **gộp**, xu nguyên (hiện cùng danh sách với `pwr` của ghế — [SUY LUẬN] cùng
nghĩa, live chưa bắt được ván mình thắng); `brs` = `"<cửa>:<ròng xu/100>:w"`, `"l"` là thua (CompoBet3979.ts:196-208 in
"+tiền" lên ô) — [SUY LUẬN] ròng như `tbr` của ô.

Server của ta, từ 2026-10-13: `prd`, `pwr` và `tbr` gồm cả tiền thắng của bàn ảo, tính bằng chính luật quyết toán trên xúc xắc + thưởng
thật của ván (khách ngồi ghế dưới id, đám đông dưới `"a"`); `wam`, `brs` chỉ của người nhận.

[LIVE]: `{"cs":"4:<st>:<nt>","tam":0,"brs":"","wam":0,"prd":"…","gwr":"…","tbr":"32:31300,2:34580,…","v":21,"gn":"#2767574",
"pwr":"925288:10000,…","tId":"…"}`. **`tbr` (trường) = tiền thắng RÒNG mỗi cửa thắng = cược × tỷ lệ × hệ số thưởng − cược**,
đơn vị xu/100 — đã kiểm tay cả 7 cửa của ván mẫu, kể cả cửa thưởng ×10. Client chỉ nhận khi `gn` đúng và `version` tăng
[TỰ ĐỌC] BGT:356-363.

### 5.7 Khác

[LIVE, 2026-10-12]: `mst` live chỉ có `cId`; glt của client lại chờ `mst` có **`commandId`** bằng lệnh của nó (BGS:1097-1103,
không có thì hết giờ ⇒ chế độ chờ) — server của ta ghi cả hai. Rời bàn: client chờ `client-leave-table-result` **hoặc** `lg`
(BGT:87-94 đổi CLIENT_LEAVE_GAME_RESULT thành `lg`; BGT:563-590) — live đẩy `lg` `{groupId, serviceId, gc, cId}`, server của ta
trả `lg` (Sicbo không có sảnh phòng). `ep` live có khi thiếu `commandId` (`[{"code":"0033"}]`); server của ta luôn ghi
`commandId` (BGT:420 gọi `.split` trên nó). `chat-history` riêng `{groupId:<bàn>, listMessageChat:[{senderName, content, av}],
serviceId:"3979"}`; `chat-message` trên kênh bàn `{senderName, content:"<id>:::<chữ>", groupId, av}`.

| `ev` | Khi | Ghi chú | Nguồn |
|---|---|---|---|
| `psu` | danh sách 7 ghế đổi | `{v, ps, cp}` | [LIVE]; BGT:184-188 [TỰ ĐỌC] |
| `mst` | trả `glt` | `{<userId>: người, <tableId>: bàn, cId}` | BGT:367-411 [TỰ ĐỌC] |
| `ep` | lỗi | mảng, phần tử cuối `{code, commandId}`; `0099` bảo trì, `0033`/`0100` thoát, `0027`/`""` huỷ đăng ký kênh, `0034` nối lại; mã lỗi cược `0031 W2001 W2004 W2008 W2408 W2500 W29999 0101` | BGT:179-183, 295-322 [TỰ ĐỌC] |
| `wallet-updated`, `state-pushed` | ví đổi / trả `client-state-request` | `{amount, availableAmount, version, pAmt, pAvaiAmt, pVer, stateType:"wallet-type", rt}`, `sid: "wallet-service-id"` | [LIVE] |
| `chat-message` | dòng chat của bàn | `{senderName, content:"<eui>:::<chữ>", groupId, av}` | [LIVE]; GW:429-433 [AGENT] |
| `chat-history` | trả `get-chat-history` | danh sách dòng | [LIVE] |

## 6. Ngữ pháp các ô nén

| Ô | Dạng | Đơn vị | Nguồn |
|---|---|---|---|
| `cs` | `"trạng thái:st:nt"`, st/nt = epoch ms server | — | BGS:1803-1813 [TỰ ĐỌC] |
| `gn` | chuỗi `"#<số>"` | — | [LIVE] |
| `ps` / `pi` | mỗi người `externalId:displayName:avatar:money:uenv?:rank?:walletType?`, nối `,` | money xu/100 | PW3979:22-31 [AGENT]; BGT:662-689 [TỰ ĐỌC]; [LIVE] |
| `tbd` / `pbd(s)` | `"<cửa>:<tiền>,…"` | xu/100 (`TABLE/PLAYER_MULTIPLIER = 100`) | BBW:229-245 [AGENT]; EC:17-36 [TỰ ĐỌC] |
| `mxa` | `"<cửa>:<trần>,…"` | **xu** (`MXA_MULTIPLIER = 1`) | BGS:1814-1823 [TỰ ĐỌC]; EC [TỰ ĐỌC] |
| `rob` | mệnh giá phỉnh, nối `,` | xu | CFG:52-59 [TỰ ĐỌC]; [LIVE] |
| `bam` | cược tối thiểu | xu | [LIVE] `1000` |
| `gr` | `"<cửa>\|<tỷ lệ>,…"`, tỷ lệ viết `"1:N"` | — | BGW:140-150 [TỰ ĐỌC]; [LIVE] |
| `er` | ba mức của cược 1 mặt `"1:2,1:3,1:4"` | — | [LIVE]; BetWriter3979:56-65 [AGENT] |
| `rh` | loại kết quả 12 ván gần nhất (3/4/11), nối `,`, **mới trước** (phần tử đầu = loại của `lhr` ở mọi mẫu) | — | [LIVE] |
| `lhr` | ván trước `"d1,d2,d3:tổng:loại"` (client còn đọc `:cửa thưởng:hệ số`) | — | GW:134-149 [TỰ ĐỌC]; [LIVE] |
| `lbn` | thưởng gần nhất `"<cửa>:<hệ số>\|<cách đây mấy ván>"` | — | GW:151-159 [TỰ ĐỌC]; [LIVE] `"31:10\|5"` |
| `dr` | `"d1,d2,d3:tổng:loại"` | — | GW:89-106 [TỰ ĐỌC] |
| `gwr(s)` | cửa thắng, nối `,` | — | GW:475, 513 [TỰ ĐỌC] |
| `gb` / `gbr` | `"<cửa>:<hệ số>"` / `"<betId>:<tiền>,…"` | gbr xu/100 | GW:108-132 [TỰ ĐỌC] |
| `brs` | `"<cửa>:<tiền>:<trạng thái>,…"` | xu/100 | GW:529-545 [TỰ ĐỌC] |
| `idx` | `"curIdx:lastIdx"` | — | BGT:666-675 [TỰ ĐỌC] |
| `md5`, `key`/`keyS`/`keyR` | §8 | — | |

Tiền xu/100 có thể lẻ (live `psm: "925288:581009.8"`). Xu của ta luôn nguyên và mọi số tiền Sicbo là bội của 1.000 (phỉnh nhỏ
nhất), nên chia 100 luôn ra số nguyên trừ số dư ví (§6 `ps`).

## 7. Vòng đời ván và thời lượng

Trạng thái (GS:24-52 [TỰ ĐỌC]): **0 Start_Table → 1 Betting → 2 End_Betting → 3 Show_Result → 4 Finish → 0**. Client chờ
khung đổi trạng thái tới trong `nt − svt + 1000` ms, không thì Panic_Mode (BGS:1547-1585 [AGENT]).

Số đo [LIVE], 14 ván liên tiếp, không ván nào lệch:

| Pha | `nt − st` khai báo | Thực tế (tới pha sau) |
|---|---|---|
| 0 Start | 5.000 | 5.010–5.031 |
| 1 Betting | 35.000 | **32.000** (pha 2 bắt đầu ở giây 32) |
| 2 End_Betting | 8.000 | **3.050** |
| 3 Show_Result | 10.000 (không thưởng) / 22.000 (có thưởng) | đúng như khai báo |
| 4 Finish | 8.000 | — |

Chu kỳ: 60,6 s (không thưởng) / 72,6 s (có thưởng). Ảnh luật ghi "Người chơi có 35s để cược".

**Server live không gửi `tsu` pha 0:** hết hạn pha 4, client tự vào Panic_Mode, gửi `glt`, nhận `mst` (pha 0) — mỗi ván, 8/8 ván
quan sát [LIVE]. Bảng chuyển trạng thái của client cho phép 4 → 0 (GS:46-50 [TỰ ĐỌC]).

**Nhịp phát [LIVE]:** `tbr` ~0,4 s một lần trong pha cược; `psu` ~0,5 s; `pse` (riêng) ngay đầu pha 3 rồi `tsu`; `pfe` (riêng)
đầu pha 4 rồi `tsu`. `ps` live = 7 người giàu nhất bàn, giảm dần theo tiền. Server ta (chủ dự án 2026-10-13): người thật ngồi
trước (giàu trước), rồi khách giàu nhất của bàn ảo, giàu trước (như live; `docs/THIET-KE-SICBO.md` §4.12); người vào giữa ván ngồi
ngay (ghế trống hoặc ghế của khách nghèo nhất đang ngồi). `ep` cho một lệnh bị từ chối có thể nêu nhiều commandId `"<lệnh>;<lệnh bị từ chối mà remains
nêu>"` (client tách `;`, bỏ qua commandId đã xử lý): client ở Idle_Mode lỡ `ep` của lệnh trước thì nay xoá được nó.

## 8. MD5 — minh bạch kết quả

`md5` gửi từ lúc mở cược (bàn); lúc có kết quả, `pse` mang `keyR`, `keyS`, `key`. Chuỗi người chơi chép để kiểm = `keyR + keyS + key`
(MD5:126-130 [TỰ ĐỌC]). Client chỉ **nối ba ô rồi băm** — nó KHÔNG đọc xúc xắc ra từ `keyR`, nên giá trị của `keyR` do server chọn.

**Bản hiện tại = bản gốc nhà vận hành cũ (RÀNG BUỘC — chủ dự án revert V554 ngày 2026-12-10):** `keyR = "6-6-5"` (xúc xắc), `keyS = "|"`,
`key` = 37 ký tự ngẫu nhiên lấy từ 85 ký tự in được (100/100 ván [LIVE]); `md5("6-6-5|_!S}qrp3$M-b82rXi3QDW]q)~[-h6[!5>~A,q") =
791dc0c83b728c29ba1a4e98e9a8b83a` = `md5` đã công bố — **đã kiểm**. Vì `keyR` là xúc xắc nên `md5` **mã hoá kết quả**. Admin vẫn lái được
kết quả lúc đóng ván (P8: set kết quả / auto thua, V300), nhưng `md5` công bố buộc vào xúc xắc lúc **MỞ**; khi có kết quả, `pse`/REST phát
`keyR` dựng từ KẾT QUẢ hiện trên bàn (`Commitment.KeyROf(draw.Dice)`), nên người chơi tính `md5(keyR_kết_quả + "|" + key)` ra **KHÁC** `md5`
đã công bố ⇒ **lái là lộ** (đúng hành vi gốc, chủ dự án chọn — khác V554 vốn giấu chỗ lệch này; docs/TINH-NANG-CHO-PHEP.md vẫn cho phép lái,
chỉ không che). Nguồn: `Games.Sicbo.Commitment` (`KeyROf`, `Md5Of(keyR, key)`) + `RoundDraw` (`keyR = KeyROf(dice)` lúc mở).

**Lược đồ V554 GIỮ NGUYÊN (không migration):** cột `game.sicbo_round.key_r` và ràng buộc `ck_sicbo_round_commitment = md5(key_r || '|' ||
result_key)` vẫn đó. Một ván binding là ván có `key_r` = chuỗi xúc xắc (5 ký tự) + `key` 37 — ràng buộc chấp nhận (binding vì `key_r` mã hoá
xúc xắc), INSERT vẫn ghi `key_r` nên không sập. Ván mở TRƯỚC V554 giữ `key_r` xúc xắc + `key` 37 (như bản gốc); ván mở 08–10/12 dưới V554 giữ
`key_r` 12 ký tự ngẫu nhiên + `key` 52 — hai độ dài vẫn được chấp nhận (`IsKeyR ∈ {5,12}`, `IsKey ∈ {37,52}`) nên `md5` cũ của chúng vẫn mở. Vá
client #66 (co nhãn cho keyR 12 ký tự) HUỶ — keyR về 5 ký tự, không cần (docs/VA-CLIENT.md).

## 9. Bảng cửa, tỷ lệ, trần cược

Cửa 1..52 và tỷ lệ: `backend/src/Games.Sicbo/Gate.cs`, `Paytable.cs` (theo ảnh luật; [LIVE] `gr` trùng khớp từng cửa).

Trần cược mỗi cửa `mxa` [LIVE] (xu): Tài/Xỉu/Chẵn/Lẻ 1.000.000.000 · Đôi 120.000.000 · Bão bất kỳ 120.000.000 · Bộ ba 12.000.000 ·
Cặp số 240.000.000 · 1 mặt 120.000.000 · Tổng 4/17 24.000.000 · 5/16 50.000.000 · 6/15 120.000.000 · 7..14 240.000.000.
Cược tối thiểu `bam` 1.000. Phỉnh `rob` `1000,5000,10000,50000,100000,500000,1000000,5000000,10000000,50000000`.

Thưởng Thiềm Thừ [LIVE, 100 ván lịch sử + 14 ván xem trực tiếp]: **6/100 ván** có thưởng, **cả 6 lần ×10**; cửa được thưởng
luôn thuộc Đôi / Cặp số / Tổng (Tổng 12 ở ván 4-4-4, Đôi 5, Tổng 9, Tổng 12, Cặp 4-6, Đôi 6) — chưa lần nào vào Tài/Xỉu/Chẵn/
Lẻ hay 1 mặt (chọn đều trong MỌI cửa thắng thì xác suất ấy ≈ 0,4 %). Ván 4-4-4 xác nhận cửa Tổng thắng khi ra bão. Con số
server dùng: `docs/THIET-KE-SICBO.md` (chọn đều trong mọi cửa thắng với 6 % × 10 làm Tài/Xỉu/Chẵn/Lẻ hoàn trả 103,77 %).

## 10. Đừng nhầm

- `c5-sicbo-livestream` (gid 322) và `sicbolivestream` (311): game livestream, giao thức khác hẳn.
- Phong bì `{cmd}` của Tài Xỉu / Simms: không dùng ở đây.
- Hũ (`jpwin`, `jackpot-updated`): client có, ảnh luật không nhắc — **không gửi**.
