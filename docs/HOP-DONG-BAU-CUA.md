# Hợp đồng dây — BẦU CUA

Ngày: 2026-10-15, phiên Bầu Cua (worktree `C:\SourceCode-baucua`, nhánh `baucua/main`). Khuôn: `docs/HOP-DONG-SICBO.md`.
Số đã nhận: `LedgerReferenceKind` **7** = `BauCuaRound`, `AccountKind` **23** = `BauCuaRoundEscrow`; dùng lại giao dịch `Bet 20 / Settle 21 / VoidRefund 22`.

**Trạng thái (cập nhật 2026-10-25): HIỆN HÀNH.** Paytable ĐÃ CHỐT (2026-10-16); dây gid 16 (Lộc Thú) và gid 12 (thường)
ĐÃ DỰNG, hũ ở main từ 2026-10-22 (xem §8/§9/§10). Cổng Dual: hợp đồng chốt ở `docs/HOP-DONG-DUAL.md` (§4 ở đây chỉ còn là
tư liệu lịch sử). Mọi tính năng can thiệp kết quả/hũ đều được phép — xem `docs/TINH-NANG-CHO-PHEP.md`.

**Nguồn:** mã client `C:\SourceCode\Client\assets\` (repo Client, chỉ đọc). Ký hiệu:
- **[TỰ ĐỌC]** — phiên Bầu Cua đã tự mở dòng đó ngày 2026-10-15;
- **[AGENT]** — lượt trinh sát chỉ-đọc cùng ngày dẫn dòng, chưa tự mở lại (phải tự đọc trước khi cài phần dựa vào nó);
- **[XÓC ĐĨA]** — server-58 (luồng Xóc Đĩa) xác nhận từ phía `xocdiatulinh` (gid 14), 2026-10-15.

Viết tắt (gốc `Client/assets/`):

| Viết tắt | Tệp |
|---|---|
| DEF | `base/_restored_scripts/r000/Define.ts` |
| GI | `base/_restored_scripts/r000/GameInfo.ts` |
| GCM | `base/_restored_scripts/r000/GameConfigManager.ts` |
| NSB | `base/_restored_scripts/r002/NetworkStandaloneBrigde.ts` |
| LP | `lobby/_restored_scripts/r005/LoginPopup.ts` |
| DS | `dual/_restored_scripts/r000/DualSocket.ts` |
| DRF | `dual/_restored_scripts/r000/DualReconnectFlowHandler.ts` |
| DVC | `dual/_restored_scripts/r000/DualViewController.ts` |
| BCNH | `baucualocthu/_restored_scripts/r000/BauCuaNetworkHandler.ts` |
| BCC | `baucualocthu/_restored_scripts/r000/BauCuaController.ts` |
| GBS | `baucualocthu/_restored_scripts/r000/GameBCStruct.ts` |
| GNBCH | `baucua/_restored_scripts/r000/GameNetworkBauCuaHandler.ts` |
| BCFSGV | `baucua/_restored_scripts/r000/BauCuaFullScreenGameView.ts` |
| BGD | `base/_restored_scripts/.../BetGameDefine.ts` |

---

## 1. Mở game và cấu hình sảnh

Có **ba** bundle/icon Bầu Cua (chủ dự án chốt làm hai bản thường trước, livestream sau):

| Enum (DEF) | GID | Icon sảnh / vị trí | Bundle thật | Scene/Prefab | Endpoint WS | Giao thức |
|---|---|---|---|---|---|---|
| `BAU_CUA_NEW` | **16** "Bầu Cua Lộc Thú" | `ico_baucualocthu` **position 1 (chính)** | `baucualocthu` (`isDual`) | prefab `data/prefabs/prefab_baucua` nhúng scene `dual` | **`ws_dual`** (DÙNG CHUNG) | Simms, zone `"ShakeDisk"`+plugin `"BauCuaPlugin"` |
| `BAU_CUA_FULL` | **12** "Bầu Cua" | `ico_baucua` position 3 | `baucua` | scene riêng `scene_baucua` | **`ws_bc`** (riêng) | Simms, zone `"Simms"`, model phòng |
| `C5_BAUCUA_LIVE` | **323** | `ico_c5-baucua-livestream` | `c5-baucua-livestream` | scene `c5baucualive` | C5 riêng | **làm sau** (video người lắc) |

Nguồn: GI:100-107 [TỰ ĐỌC]; DEF:362-363 (`BAU_CUA_FULL=12`, `BAU_CUA_NEW=16`), DEF:415 (`C5_BAUCUA_LIVE=323`) [AGENT];
`deploy/client/available-games.json:22,53,23` (gid 16 pos1, gid 12 pos3, gid 323) [TỰ ĐỌC]. Icon bật/tắt = `S_GAME_CONFIG.availableGames[].isEnable`
đọc runtime (BundleManager.ts:1145-1147 [AGENT]); bản trong repo `available-games.json` phục vụ bởi backend ta.

**`isDual`** = game không chạy scene riêng mà nạp prefab chồng lên scene `dual` dùng chung; `BAU_CUA_NEW` nằm trong
`GlobalVariables.NON_GAME_LIVE_ID` (DEF:1257 [AGENT]) cùng `XOCDIA_TULINH`, `SUPERDRAGONBALL`.

**Token/đăng nhập (bản web standalone):** NSB:53-99 [TỰ ĐỌC] — lấy `accessToken`/`refreshToken` từ query URL, gọi `getLoginInfoURL()`
nhận `{info, signature, accessToken, refreshToken, wsToken}`; `wsToken` được `setToken()` gắn vào TẤT CẢ URL socket gồm
`DualWSURL` (NSB:78) và `BCWSURL` (NSB:80). Cấu hình endpoint: `shakedisk_ws_url` ghi đè `DualWSURL` **và** `XDTLWSURL` (NSB:282-283);
`cardGameServer2.websocketEndpoint` ghi `BCWSURL` (NSB:280-281). ⇒ **gid 16 và xocdiatulinh chung endpoint; gid 12 riêng.**

🔴 **Chốt endpoint (settle với server-58, 2026-10-15, [TỰ ĐỌC]):**
- **gid 16 `baucualocthu`** → `DualSocket.getInstance().init()` (BCNH:54-55) → `new WebSocket(GCM.DualWSURL)` (DS:47), `DualWSURL`=`ws_dual` (GCM:56; `shakedisk_ws_url` ghi đè NSB:283) ⇒ **CHUNG endpoint `ws_dual` với xocdiatulinh (gid 14).**
- **gid 12 `baucua`** → `BauCuaFullScreenGameView.joinRoom()` gọi `GameNetworkBauCuaHandler.initBC(GCM.BCWSURL)` (BCFSGV:438) → GNBCH tự mở `new WebSocket` RIÊNG (static `wsBC`, GNBCH:26-57,30), `BCWSURL`=`ws_bc` (GCM:66; `cardGameServer2` NSB:280-281). **KHÔNG phải** socket card-game `MainWSURL`/`GamePlayManager`; chỉ dùng chung lớp VIEW `BaseFullScreenGameView`. Model phòng: `QUICK_PLAY` `[6,"Simms","channelPlugin",{gid:12,aid:1}]` (BCFSGV:443-446) → `JoinRoom` `[3,"Simms",roomId,roomPassword]` (GNBCH:59-62) → cược `RoomPlugin` `[5,"Simms",roomId,{cmd}]`. ⇒ endpoint thứ BA, tách khỏi cả Dual (`ws_dual`) lẫn card-lobby (`MainWSURL`). Việc gid 12 có thuộc khung bàn-bài P6 của lead hay không: lead quyết (xem §4 ghi chú).

---

## 2. 🔴 R14 — mật khẩu trong khung LogIn: ĐÃ TRUNG HOÀ, KHÔNG vá client

- Khung LogIn Simms có ô password ở **index[3]**: gid 12 `[1,"Simms",username,password,{...}]` (GNBCH:92 [TỰ ĐỌC]); gid 16
  `[1,"ShakeDisk",username,password,{info,signature,pid:4,subi:true,slom:false}]` (DS:66-76 [TỰ ĐỌC]). Lấy từ `GCM.password`.
- `GCM.password` mặc định `""` (GCM:128 [TỰ ĐỌC]); grep toàn client **không nơi nào** gán lại mật khẩu thật vào nó.
- Vá đăng nhập P3 đặt `.password=""` ngay sau đăng nhập, kèm chú thích gốc *"game sockets then send '' where it went"*
  (LP:447-449 [TỰ ĐỌC]). ⇒ **bản web gửi password = `""`**; xác thực thật bằng `wsToken` (URL) + `signature` + `loginInfo`.

**Ràng buộc backend (bắt buộc, lead chốt 2026-10-15):**
1. Xác thực socket Bầu Cua **chỉ** bằng `wsToken` + `signature` (như mọi game Simms đang LIVE). KHÔNG đọc, KHÔNG lưu, KHÔNG log index[3].
2. **Test bắt buộc:** một LogIn có index[3] là chuỗi **khác rỗng** vẫn được xác thực bằng signature; chuỗi đó **không xuất hiện ở bất kỳ dòng log nào**.
3. Vá cứng `""` ở client (GNBCH:92) để lại — nếu sau cần thì qua danh sách `docs/VA-CLIENT.md` có chủ dự án duyệt. `DS:74` là tệp
   CHUNG dual (đụng xocdiatulinh) ⇒ không tự sửa.

---

## 3. Giao thức chung (Simms) — khác Sicbo (cc30)

**Simms = WebSocket thô, phong bì mảng JSON `[type, zone, target|payload, {cmd,...}]`, mã hoá JSON văn bản** (không MessagePack/XOR của cc30).
Enum cấp cao (DEF:1138-1154 [AGENT]): request `LogIn_Type=1, LogOut_Type=2, JoinRoom_Type=3, LeaveRoom_Type=4, RoomPlugin_Type=5,
ZonePlugin_Type=6, Ping_Type=7`; response `LogIn_Response=1, LogOut_Response=2, JoinRoom_Response=3, LeaveRoom_Response=4,
Extension_Response=5, Ping_Response=6`. Khác Sicbo: KHÔNG socket.io/engine.io, KHÔNG `q52`/XOR, cược **cộng dồn từng cửa** (không phải `betAmount` là TỔNG).

---

## 4. 🔴 CỔNG DUAL (gid 16) — TƯ LIỆU CHO LEAD (một component, một người viết)

> Endpoint WS `ws_dual` (= `shakedisk_ws_url`) dùng CHUNG giữa `baucualocthu` (gid 16, phiên Bầu Cua) và `xocdiatulinh`
> (gid 14, phiên Xóc Đĩa server-58). Theo luật bàn giao: KHÔNG tách lõi chung lúc này; lead quyết ai dựng khung dispatcher
> game-agnostic + giao diện cắm handler. Tài liệu dưới đây là FACTS từ client để lead quyết.

### 4.1 Kết nối / cấu hình
- `DualSocket` là **singleton** (DS:37 `instance`, DS:132 `getInstance`) [TỰ ĐỌC]. Mở `new WebSocket(GCM.DualWSURL)` (DS:47 [TỰ ĐỌC]).
- `GCM.DualWSURL` = `__EP.url('ws_dual')` (GCM:56 [TỰ ĐỌC]); bị `shakedisk_ws_url` ghi đè khi có cấu hình (NSB:283 [TỰ ĐỌC]).
  `wsToken` gắn trên URL (NSB:78 [TỰ ĐỌC]). ⇒ **khoá cấu hình = `ws_dual`** (XÓC ĐĨA xác nhận cùng khoá, DS:47 [XÓC ĐĨA]).
- `onopen` → gọi ngay `login()` + phát `ON_LOBBY_GAME_CONNECT_SUCCEED` (DS:47-51); `onmessage` → `handleMessage` (DS:52-53);
  `onclose`/`onerror` → ẩn loading + `ON_LOBBY_GAME_CONNECT_ERROR` (DS:54-58) [TỰ ĐỌC].
- `init(force)`: nếu đã kết nối và không ép ⇒ chỉ phát `ON_DUAL_LOGGED_IN [1,true]` (DS:59); `reconnect()` = `init(true)` (DS:120-122) [TỰ ĐỌC].
- Nối lại: `DualReconnectFlowHandler` ping mỗi chu kỳ, 3 s không có `Ping_Response` ⇒ `reconnect()`; **chỉ nối lại nếu
  `DualViewController.HasDualSocketGameActivating()`** (DRF, agent trước) [AGENT — cần tự đọc DRF khi dựng].

### 4.2 Handshake / auth frame (dùng chung, game-agnostic)
```
[LogIn_Type(1), "ShakeDisk", username, password, {info, signature, pid:4, subi:true, slom:false}]
```
DS:66-76 [TỰ ĐỌC]. `username`/`password` = `GCM.*` (password=`""` ở web, §2). Auth thật = `info`(loginInfo)+`signature`+`wsToken`(URL).
**Zone LogIn = `"ShakeDisk"` và KHÔNG mang gid** ⇒ đăng nhập là của cả socket Dual, không theo game. Ping: `[Ping_Type(7),"Simms",n+1,0]`
(DS:40-41 [TỰ ĐỌC] — chú ý zone ping là `"Simms"`, không phải `"ShakeDisk"`).

### 4.3 Framing
- Gửi: `ws.send(JSON.stringify(mảng))` (DS:75, 128-129) [TỰ ĐỌC]. Nhận: `JSON.parse(n.data)` ra `[type, payload]`, `payload.cmd`,
  `payload.gid` (DS:78-82; BCNH:62-66) [TỰ ĐỌC]. Văn bản JSON, không nhị phân.

### 4.4 Khoá định tuyến (gid / zone / plugin)
- **Zone**: luôn `"ShakeDisk"`.
- **Target/plugin** (phần tử [2] khi `ZonePlugin_Type=6`): Bầu Cua = `"BauCuaPlugin"` (BCNH:117,125,132,144,153,162 [TỰ ĐỌC]);
  Xóc Đĩa Tứ Linh = table-list `"ShakeDiskPlugin"` + 4 phòng `SD_HoangKimLongPlugin / SD_HoaChuTuocPlugin / SD_HaiHuyenVuPlugin /
  SD_PhongBachHoPlugin` (XocDiaTuLinhGameView.ts:2564-2567 [XÓC ĐĨA]).
- **gid trên khung xuống**: server gắn `payload.gid`; handler mỗi game **bỏ khung nếu gid khác của mình** — Bầu Cua giữ khi
  `gid == BAU_CUA_NEW(16)` (BCNH:67 [TỰ ĐỌC]); Xóc Đĩa bỏ khi `gid != 14` (NetworkHandler.ts:160-168 [XÓC ĐĨA]).
- ⇒ **Dispatcher tách game theo (zone `"ShakeDisk"` + plugin/room + gid).**

### 4.5 Phần DÙNG CHUNG vs THEO TỪNG GAME
- **Dùng chung (ở `DualSocket`):** kết nối, handshake/auth, ping/pong, nối lại (DRF), và **chặn sẵn 3 cmd Extension** phát thành
  sự kiện lobby, KHÔNG chuyển cho game: `JACKPOT_IN_GAME_DUAL` → `ON_LOBBY_UPDATE_JACKPOT`; `USER_INFO` → `ON_DUAL_USER_INFO`;
  `ERROR_MESSAGE` → `ON_DUAL_ERROR_MESSAGE` (DS:105-109 [TỰ ĐỌC]). `LogIn/LogOut/Ping_Response` cũng xử ở DualSocket
  (`ON_DUAL_LOGGED_IN/OUT`, DS:84-114). `JoinRoom/LeaveRoom_Response` = no-op ở DualSocket (DS:102-104).
- **Theo từng game:** mọi Extension còn lại được phát `ON_DUAL_RECEIVED_MESSASGE` (DS:109) kèm khung THÔ; handler game
  (`BauCuaNetworkHandler`) nghe sự kiện này (BCNH:51), re-parse, lọc gid, rồi phân nhánh theo `cmd` của game (BCNH:62-106).

### 4.6 Một client ở game Dual này có thấy game Dual kia không?
- Chơi **một** game dual tại một thời điểm (DVC kích hoạt một game; DRF chỉ nối lại khi có game dual đang hoạt động).
- `DualSocket` singleton dùng chung, nhưng handler game lọc theo gid ⇒ khung gid khác bị **bỏ im lặng**. LogIn không mang gid;
  game tự `SUBSCRIBE_INFO` trên plugin của nó (BCNH:129-135). ⇒ **client Bầu Cua chỉ nhận/xử gid 16.**
- 🔴 **Ghi chú backend:** dispatcher phải **giới hạn phạm vi phát theo subscription** — chỉ gửi khung gid 16 cho client đã
  `SUBSCRIBE_INFO` `"BauCuaPlugin"`, không rò khung của game dual khác sang (client bỏ nhưng không nên gửi thừa/ rò thông tin bàn khác).

---

## 5. Cửa cược & tỷ lệ trả — CHỜ CHỦ DỰ ÁN

- **6 cửa = 6 con vật**, `eid` 0..5: `0=Nai, 1=Bầu, 2=Gà, 3=Cá, 4=Cua, 5=Tôm` (BetGameEntry.ts:186-201; BCC:1692-1726 [AGENT]).
  Không có cửa phụ ở bản thường. 3 xúc xắc (gid 16); gid 12 có `d4` tuỳ chọn [AGENT].
- 🔴 **Tỷ lệ trả "1 ăn N" KHÔNG có trong client bản thường** (server quyết; `lbl_rate`/`setRate` không gọi cho Bầu Cua [AGENT]).
  **Đề xuất (chờ xác nhận):** cổ điển 1 mặt→1:1, 2 mặt→1:2, 3 mặt→1:3, trả gồm vốn, **phế 0%** (biên nhà cái ~7,87% nằm trong tỷ lệ,
  như Sicbo). Luật thuần `backend/src/Games.BauCua` sẽ test vét cạn 6³=216 kết quả × 6 cửa khi chủ dự án chốt con số.
- **Hũ/nổ hũ:** client có (spine `baucua/data/spines/jackpot_anim`, `baucualocthu/data/spines/jackpot`, `INGAME_JACKPOT=206`,
  máy xèng "Lộc Thú") [AGENT]. Hệ mới có thể TẮT như Sicbo (không gửi) — chờ chủ dự án.
- Mức cược (min/trần mỗi cửa/mệnh giá chip), thời lượng pha, vinh danh (người thật vs ảo): chờ chủ dự án (xem báo cáo trinh sát).

---

## 6. Bộ lệnh ván (hai profile — [AGENT], tự đọc trước khi cài)

- **gid 16 `baucualocthu`** (`GameBCStruct.BauCua_Message`, GBS:14-28): `SELF_BET=900, OTHERS_BET=901, SET_HOST=902,
  HOST_SELL_ENTRY=903, START_GAME=904, USER_BUY_ENTRY=905, START_SELLING_ENTRY=906, FINISH_GAME=907, PAY_MONEY=908, REBET=909,
  CANCEL_HOST=910, GET_MAX_VALUE_BUYING_ENTRY=911, CAN_HET=912` (trùng `XocDia_Message`, model "nhà cái bán cửa"; client chỉ
  dùng `SELF_BET(900)`, `BET_MULTI(1953)`, nhận `OTHERS_BET/START_GAME(904)/FINISH_GAME(907)/PAY_MONEY(908)`). Lệnh gửi qua
  `[6,"ShakeDisk","BauCuaPlugin",{cmd,...}]` (BCNH:117,125,132,144,153,162 [TỰ ĐỌC]); vào bàn `SUBSCRIBE_INFO=1950`.
- **gid 12 `baucua`** (`BetGameDefine.BauCua_Message`): `START_GAME=1100, SELF_BET=1101, REBET=1102, OTHERS_BET=1103,
  FINISH_GAME=1104`. Cược `[5,"Simms",roomId,{cmd:1101,...}]`; vào bàn `QUICK_PLAY=307` → JoinRoom → RoomPlugin [AGENT].
- Vòng đời: `START_GAME` → cửa sổ cược (client đếm ~20 s) → `FINISH_GAME` lộ xúc xắc → trả thưởng (`PAY_MONEY(908)` riêng ở gid 16;
  gộp trong `FINISH_GAME(1104)` ở gid 12) [AGENT].

---

## 7. Đừng nhầm
- gid 12 (`ws_bc`) ≠ gid 16 (`ws_dual`): **hai endpoint khác nhau**, đừng gộp.
- Ping zone là `"Simms"` kể cả trên socket Dual (DS:41).
- `room password` (join phòng, gid 12) ≠ mật khẩu tài khoản — không phải chuyện R14.
- Con xúc xắc thứ 4 (`d4`) chỉ gid 12 hỗ trợ, mặc định dùng 3 xúc xắc.

---

## 8. Dây gid 16 ĐÃ DỰNG (B.4/B.5, [TỰ ĐỌC] toàn bộ BCC/BCNH/GBS/BetEntry/PlayerView/HistoryItemView/RankView/JP2)

Mã: `Platform.Protocol/BauCua/LocThu/{BauCuaLocThuWire,BauCuaLocThuFrames}.cs` (test vàng `BauCuaLocThuFramesTests`),
`Platform.GameHost/Games/BauCua/LocThu/` (người kể, watch, lệnh, `BauCuaLocThuDualGame : IDualGame`). Mọi khung ra qua `DualFrames.Extension(16, …)` — gid ghi cuối. Khung vào
**không** mang gid. `uid` = player id dạng chuỗi (quy ước của USER_INFO sảnh); client tìm "chính mình" theo `dn`.

| Khung | Hình dạng | Nguồn client đọc |
|---|---|---|
| 1950 vào bàn (vào) | `{cmd}` → trả `{cmd:1950}` rồi 202 (+901 tổng cửa khi đang cược) | BCC:551-554 |
| 202 bàn | `{gS:4\|1, rmT, dices:[2], ps:[{uid,dn,m,a,b:[{eid,v}]}], gr:["d1,d2,d3"], ruc, coins:[13]}` — `dices` = **2 cuộn máy xèng** của ván vừa hiện (như live) | BCC:583-629, 1135-1148, 1271-1297 |
| 900 cược (vào) | `{cmd:900,eid,v}` — `v` CỘNG THÊM | BCC:974-985 |
| 900 nhận | `{eid,b,m,teb}` — `teb`=0 (client bỏ qua, tổng cửa tới bằng 901 trong ≤1 s) | BCC:733-742, 1568-1609 |
| 1953 cược nhiều cửa (vào/nhận) | vào `{bs:[{eid,b}]}`; nhận `{m,bs:[{eid,b}]}` | BCC:1004-1029, 1554-1566 |
| 901 cược người khác | `{ets:[6×{eid,v}] (tổng), ps:[{uid,dn,m,b:[{eid,v}]}] (chip MỚI từ lần kể trước)}` | BCC:744-748, 1623-1646 |
| 904 mở ván | `{}` — client lắc 3 s rồi đếm 20 s | BCC:750-754, 1223-1251 |
| 907 kết quả | `{rt:{d1,d2,d3}, dice:{d1,d2}}` — `rt` ba xúc xắc; `dice` **2 cuộn máy xèng** (prefab `colums` = 2), hai con rút từ số ván, độc lập xúc xắc, như live (`BauCuaLocThuSlotReels`) | BCC:756-767, 1360-1386 |
| 908 trả tiền | `{ps:[{dn,m,wm}], ew:[{eid,wns:[uid]}]}` — `wm` = tiền trả về (gồm vốn, ≥0, hiện "+wm") | BCC:769-775, 1388-1438; BCPV:259-302; BCE:270-354 |
| 1954 lịch sử | vào `{limit,skip}`; nhận `{items:[{sid,et,bs,wm,gS:1,rs,st:1}],count}` — `wm` = RÒNG (âm khi thua) | BCC:659-697; BCHIV:44-72 |
| 1960 xếp hạng | `{d:[{r,dN,m}]}` (`dN` chữ N hoa) — người thật, ngày kinh doanh, **10 dòng xếp theo tiền thắng RÒNG** (prefab `rank_node`: 10 hàng, cột "Tiền Thắng"; `t:"BET"` chỉ là tên bảng, không phải "tổng cược") | BCC:639-657; BCRV:37-55 |
| 1963 lịch sử hũ | `{items:[],count:0}` — không hũ (Q3) | BCJHV:91-110 |
| 102 chat (vào/nhận) | vào `{mgs}`; nhận `{uid,mgs}` tới mọi zone đang xem trên host, cả người viết — bong bóng trên ghế / chỗ mình / nút người xem; dòng bị bỏ thì không trả lời; không lưu | BCC:782-788, 1066-1070, 1460-1469; BauCuaUserChatPopup.ts:78-91 |
| 310 làm mới tiền | `{As:{gold,safe}}` (lúc ván bị huỷ) | BCC:863-873 |
| 1 lỗi | `{mgs}` — lời E8; "Cược không hợp lệ" client CỐ Ý giấu | BCC:777-780 |

🔴 Cạm bẫy đã xử:
- **Soi cầu cộng dồn, không bao giờ xoá** (`_danhSachSoiCau`, BCC:279, 1145, 1682) và client gửi 1950 mỗi lần đăng nhập lại/quay
  về trang ⇒ người kể nhớ **theo từng socket** kết quả mới nhất đã giao (qua `gr` hoặc 907); 202 chỉ mang kết quả socket CHƯA có.
- **Tổng cửa trong 202 = tổng `b` của những người được liệt kê** (setCurrentBetState) ⇒ khi đang cược gửi thêm 901 chỉ có `ets`
  ngay sau 202 để tổng đúng.
- **`b` của mọi người trong 202 được vẽ thành chip ở CẢ HAI nhánh** ⇒ chỉ gửi `b` khi ván còn trong cuộc (mở/đóng chờ kết quả).
- **Lịch 32 s theo live** (đo 2026-10-15, chủ dự án duyệt): mở 3 s + cược 20 s + khoá 0,5 s → 907 ở 23,5 s (live 23,0) → 908 2 s sau
  (live 2,1) → ván kế 6,5 s sau (live 7,0).
- **Lệch giờ:** client lắc 3 s rồi đếm 20 s từ lúc NHẬN 904 ⇒ lịch server pha mở **3 s** + cược 20 s (`31ee686`); 1 s làm server
  đóng cược sớm 2 s so với client.
- **Không lộ kết quả sớm:** xúc xắc gieo lúc MỞ ván; 907, `gr`, `dices` chỉ mang kết quả đã tới `reveals_at`.
- **idx do server sinh ngẫu nhiên 62 bit** (store coi `(round, player, idx)` có sẵn là "đã nhận" — đếm tăng theo host đụng nhau
  khi hai host nhận cược của cùng người).
- Ghế (`ps`) = người cược lớn nhất ván (tối đa 8, bỏ tài khoản test) + chính người chơi; số dư của họ đọc từ sổ cái. Bàn ảo (Q4)
  là bước sau.

## 9. Dây gid 12 — Bầu Cua thường (`baucua`), [TỰ ĐỌC] 2026-10-16 — khung, người kể, lệnh ĐÃ DỰNG (`Games/BauCua/Classic`)

Khung: `Platform.Protocol/BauCua/Classic/{BauCuaClassicWire,BauCuaClassicFrames}.cs` (test vàng `BauCuaClassicFramesTests`);
mã cửa 1, 102, 200, 202, 307 và vỏ `[5, …]` dùng chung `TableWire` của zone Simms; trả lời 307 dựng bằng `TableFrames.TableFound`.

Chủ dự án chốt 2026-10-16: luật + tiền như Lộc Thú (2×/3×/4× gồm vốn, phế 0 %, tối thiểu 1.000, trần 100 tr/cửa), 10 nút
chip 1K → 50 tr, hũ TẮT, MỘT bàn chung (một ván chung), bàn ảo như Lộc Thú (bản thường KHÔNG có Vinh danh), không bắt gói
Sunwin (dây theo mã client dưới đây, nhịp Lộc Thú 32 s). Phòng đi qua seam "phòng nhà cái trên Simms" (`docs/HOP-DONG-PHONG-NHA.md`,
server-58 viết, lead soát; Xóc Đĩa thường gid 9 dùng chung).

Viết tắt (gốc `Client/assets/`): BCFSGV = `baucua/_restored_scripts/r000/BauCuaFullScreenGameView.ts`, GNBCH =
`…/GameNetworkBauCuaHandler.ts`, GNBCRH = `…/GameNetworkBauCuaReconnectHandler.ts`, BJHV = `…/BauCuaJackpotHistoryView.ts`,
SCP = `…/SoiCauPopup.ts`; BGE / BGPV / BGUOP / BGOP = `base-betting-game/_restored_scripts/r000/BetGameEntry.ts` /
`BetGamePlayerView.ts` / `BetGameUserOnlinePopup.ts` / `BetGameOptionsPopup.ts`; CP = `base/_restored_scripts/r001/ChipPanel.ts`;
BECL = `lobby/_restored_scripts/r002/BEConfigLoaderView.ts`; GPM = `lobby/_restored_scripts/r000/GamePlayManager.ts`.

**Đường kết nối.** Socket RIÊNG `new WebSocket(BCWSURL)` (GNBCH:26-57), JSON văn bản hai chiều (GNBCH:40, 100); mọi khung vào
`BCFSGV.handleMessage`, KHÔNG lọc gid (GNBCH:39-47). `BCWSURL` = get-bid `cardGameServer2.websocketEndpoint`; client còn đẩy
object đó vào `GamePlayManager.servers` (BECL:348-353), nơi bàn bài tìm máy theo `id == sid` (GPM:106-122) ⇒ `id` ≠ slot bàn
(1, 2) và ≠ 0 (đường sảnh). get-bid gửi `cardGameServer2{id:1012, websocketEndpoint:"wss://<origin>/ws/bc"}` (trước đây
CỐ Ý không gửi ⇒ client nối `wss://khong-cau-hinh.invalid/ws_bc`). Đường `/ws/bc` (`HousePath("bc", {12}, 1012)`,
`Games/BauCua/Classic`): JSON, mọi màu gamehost (ván do lease lái, như `/ws/dual`), CHỈ gắn gid 12, không bao giờ chạm bàn bài
/ sảnh bàn bài; `sid` của mọi `ri` trên đường = 1012 (lead 2026-10-16).

**Vào phòng.**
- LogIn Simms `[1,"Simms",username,password,{info,signature,pid,subi:true}]` (GNBCH:85-93) — ô [3] không đọc (R14, §2).
  `[1,true]` ⇒ client gửi ngay 307 và bắt đầu ping (BCFSGV:457-459). 100 (kể cả `lr`) / 104 của LogIn Simms: client bỏ qua
  (BCFSGV:418).
- Ping `[7,"Simms",n+1,0]` (GNBCH:70-83) → `[6,id]`; 3 s không có ⇒ client nối lại (GNBCRH:58-68).
- `[6,"Simms","channelPlugin",{cmd:307,gid:12,aid:1}]` sau MỖI LogIn, kể cả nối lại (BCFSGV:441-449; GNBCH:110-114) →
  `[5,{cmd:307,ri:{rid:2100120000,sid:1012,gid:12,b:1000,Mu:8}}]` (BCFSGV:471-481; rid theo HOP-DONG-PHONG-NHA §2; `sid`/`b`/`Mu` client
  không dùng). Không `ri` ⇒ client hiện `mgs`. 🔴 Hẹn 5 s mà CHỈ 202 dừng (BCFSGV:307-312, 527): 202 phải tới trong 5 s kể từ
  307, không thì client nối lại và lặp.
- `[3,"Simms",rid,""]` (GNBCH:59-63) → `[3,true,0,rid,""]` (client chỉ tắt màn chờ, BCFSGV:591-594), rồi 202 là lượt đầu của watch.

| Khung | Hình dạng | Nguồn client đọc |
|---|---|---|
| 202 bàn | `{gS, rmT (ms), ps:[{uid,dn,m,a,b:[{eid,v}]}], ruc, coins:[10], htr:[{d1,d2,d3}]}` — `gS` 4 = đang cược (đếm từ `rmT`), khác ⇒ chờ 1100; `ps` liệt kê HẾT (`ruc` 0, như Lộc Thú), client tự xếp 8 người giàu nhất vào ghế (prefab `playerViews` = 8) và tìm "mình" theo `dn`; `b` = cược người đó đang có (chỉ gửi khi ván còn trong cuộc); `coins` = 10 chip 1K, 5K, 10K, 50K, 100K, 500K, 1M, 5M, 10M, 50M (prefab 10 nút, nhãn là số); `htr` = 30 kết quả gần nhất, cũ trước — client THAY cả danh sách mỗi 202 (khác Lộc Thú: cộng dồn); `pid/As/id` client đọc mà không dùng | BCFSGV:491-527, 596-661, 672-683, 731-762; CP:81-90; SCP:39, 67-86 |
| 200 vào/ra | `t:1 p:{uid,dn,m,a}` / `t:2 p:{uid}` | BCFSGV:529-551 |
| 1100 mở ván | `{}` (ô `B` không dùng) — client lắc 3 s rồi đếm 20 s ⇒ cửa cược mở ≥ 23 s tính từ 1100 | BCFSGV:565-568, 685-716 |
| 1101 cược (vào) | `[5,"Simms",rid,{cmd:1101,eid,v}]` — `v` CỘNG THÊM; "Đặt lại"/"x2" gửi MỘT 1101 cho mỗi cửa KỂ CẢ `v:0` | BCFSGV:202-229, 247-256 |
| 1101 nhận | `{eid,b,m,teb}` — `b` vừa đặt, `m` vàng sau, `teb` tổng cửa | BCFSGV:552-560, 969-1003 |
| 1103 cược người khác | `{ets:[{eid,v}], ps:[{uid,dn,m,b:[{eid,v}]}]}` — 🔴 `b[].v` là TỔNG của người đó trên cửa (client trừ phần đã vẽ), KHÁC 901 Lộc Thú (phần thêm); `ets` = tổng cửa | BCFSGV:561-564, 1014-1049 |
| 1104 kết quả + trả | `{rt:{d1,d2,d3,d4}, ps:[{dn,m,wm}], ew:[{eid,wns:[uid]}]}` — 🔴 `d4` BẮT BUỘC (client chỉ làm sáng length−1 viên; giá trị không dùng vì trả chip và soi cầu lấy 3 viên đầu); `ps` tra theo TÊN; `wm` hiện KHÔNG dấu trên ảnh người thắng = tiền ván trả về (gồm vốn), như 908 Lộc Thú; `wns` = uid người thắng cửa đó (chip bay về người đang hiện) | BCFSGV:569-582, 818-867, 1051-1070; BGE:388-458; BGPV:281-286, 346-356 |
| 102 chat (vào/nhận) | vào `{mgs}` (client đòi vàng ≥ 20.000); nhận `{uid,mgs}` — `e_` đổi thành `emo_` | BCFSGV:314-335, 373-376 |
| 1105 / 1106 / 205 | `{ruc}` / `{ps:[{m,dn,uid,a,id}]}` (phân trang người ẩn, vào `{L:6,S}`) / `{ps:[{uid,m}]}` | BCFSGV:363-367, 377-404; BGUOP:62-88 |
| 7 thông báo | `{message,t:3}` ⇒ hộp thoại + rời phòng (hoặc rời khi hết ván) | BCFSGV:419-424 |
| 1 lỗi | `{mgs}` — 🔴 LUÔN có `mgs` (thiếu ⇒ client ném lỗi); "Cược không hợp lệ" client CỐ Ý giấu | BCFSGV:583-586 |
| Rời (vào) | `[4,"Simms",-1]` — rid −1; client chỉ gửi khi ván này không có cược, có cược thì rời ở 1100 sau | GNBCH:65-68; BGOP:78-91; BCFSGV:715 |
| Rời (nhận) | `[4,true,0,0,0,""]` — LUÔN nhận (nhà cái trả từng cửa độc lập, cược nằm lại ván); client đóng socket về sảnh | BCFSGV:295-305 |

Không gửi: 206/207 (hũ TẮT), 303 (mời người — đi socket sảnh), 310 / 100 (client bỏ qua). Nút lịch sử hũ gọi HTTP
`SAdomainURL?command=fetchCardGameJackpot&gameId=12&limit=6&skip=…` (BJHV:101-143) — API không có, nút không mở gì (như hũ
Lộc Thú tắt).

🔴 Bẫy cho người dựng:
- 1101 `v:0` từ "Đặt lại"/"x2" ⇒ trả ERROR_MESSAGE `{cmd:1,mgs:"Cược không hợp lệ"}` (client giấu); seam KHÔNG gộp / khử trùng
  `[5]`. Ngân sách 1101 = của Lộc Thú (10 rồi 1/200 ms mỗi người, Ordered); vượt ⇒ "Thao tác quá nhanh, vui lòng thử lại."
  (seam gọi Refuse của handler, HOP-DONG-PHONG-NHA §4, 1e6101b). 102 Droppable 3 rồi 1/2 s, ≤ 150 ký tự (ô chat prefab_baucua
  `_maxLength` 150; 12 câu nhanh ≤ 33 ký tự — KHÔNG phải 200 của Lộc Thú). 1106 Droppable, trả `ps:[]` (mọi người đã liệt kê ở 202).
- Công tắc game 12 đọc LÚC VÀO phòng (một dòng theo khoá): mở ⇒ phòng thật; đóng / không có dòng / đọc không được ⇒ 202 rỗng + lệnh 7
  `t:3` "Bầu Cua đang bảo trì, mời bạn quay lại sau." ⇒ client tự rời. Mở mà chưa có ván (game mới mở, host vừa khởi động) ⇒ vẫn
  trả 202 ngay (chỉ người chơi ở đây, chờ) để hẹn 5 s không bắt client nối lại; ván đầu được kể ⇒ mọi socket nhận 202 mới.
- Nhịp và tiền như Lộc Thú: 1100 ở 0 s, cược đóng 23 s, 1104 (kết quả + trả gộp) ~25 s, ván sau 32 s; không có 908 riêng.
- `uid` = player id dạng chuỗi, `dn` = tên phiên — giống mọi khung Bầu Cua (USER_INFO của game Dual khác cũng tới client Lộc Thú).

## 10. Hũ — cả hai bản (chủ dự án chốt 2026-10-18, thiết kế `docs/THIET-KE-HU.md` Mô hình A; mã ở main từ 2026-10-22) — [AGENT] đọc client 2026-10-18; DỰNG: 207, 206, 10000, 1963, `jackpot/all`, `fetchCardGameJackpot` — CHƯA: 317 trên socket sảnh (THIET-KE-HU "Chưa làm")

Client đã có đủ popup / spine / chữ — không vá. Client **không bao giờ hỏi** tiền hũ (không gửi 207 / 317 / 10000; `sendGetJP`
không ai gọi) ⇒ server tự đẩy. 206 **không đổi số dư** ở cả hai bản: tiền hũ (khi có người thật trúng — chế độ làm sau) phải nằm
sẵn trong `m` của khung trả tiền hoặc một khung số dư (310 / 205). Không khung nào có tiền hũ ngoài `ba` của 206/207/10000/317.
Viết tắt: BCC/BCNH/NOHU/JPH/JPHI/JPR = `baucualocthu/_restored_scripts/{r000/BauCuaController, r000/BauCuaNetworkHandler,
r000/BauCuaNewNoHuView, r002/BauCuaJackpotHistoryView2, r002/BauCuaJackpotHistoryItemView2, r002/BauCuaJackpotRankItemView2}.ts`;
BCFSGV/BJHV/BJHIV = `baucua/_restored_scripts/r000/{BauCuaFullScreenGameView, BauCuaJackpotHistoryView,
BauCuaJackpotHistoryItemView}.ts`; JIV = `base/_restored_scripts/r001/JackpotItemView.ts`; DS = `dual/…/r000/DualSocket.ts`;
DVC = `dual/…/r000/DualViewController.ts`; BEC = `lobby/…/r002/BEConfigLoaderView.ts`; FSGIV = `lobby/…/r001/FullScreenGameItemView.ts`.

**Luật client in sẵn:** Lộc Thú — ảnh `baucualocthu/data/sprites/big_sprites/info_baucualocthu.png` "Tiền hũ Bầu Cua sẽ nổ khi: 3 xí
ngầu trong bát giống với 2 xí ngầu minislot", popup lịch sử "5 xí ngầu giống nhau thì nổ hũ"; thường — popup lịch sử "3 xí ngầu
giống nhau thì nổ hũ", ảnh `baucua/data/sprites/tut/tut_baucua.png` "Nổ hũ nếu 3 xí ngầu giống nhau". Không chữ nào nói ai trúng /
chia sao (⇒ THIET-KE-HU Phần 3).

| Khung | Lộc Thú (gid 16, `/ws/dual`) | Thường (gid 12, `/ws/bc`) |
|---|---|---|
| 207 tiền hũ `{cmd:207,gid,ba}` | nhãn `bc_table/btn_jackpot/…/lbl_jackpot` chạy số 2 s (nhãn tách màn hình 4 s), spine `idle_coin` một lần rồi `idle`; chỉ chạy khi `ba` khác số đang hiện (BCC:825-833; JIV:39-67). Chưa có 207/206/10000 thì nhãn chính "0", nhãn tách màn hình "1,000,000,000" (prefab) ⇒ đẩy NGAY sau SUBSCRIBE | nhãn `top_panel/bg_jackpot/lbl_jackpot` chạy số 4 s (BCFSGV:337-339, 411-414); chưa có thì "0" ⇒ đẩy ngay sau 202 |
| 206 nổ `{cmd:206,gid,ba,wns:[{uid,mX}]}` | nhãn → `ba`; mỗi người trong `wns`: avatar `winning = mX`; `uid` = mình ⇒ popup NOHU (đếm 0→`mX` 4 s, đóng được sau 4 s, không tự đóng); MỌI người nghe `nohu_bgm` kể cả `wns` rỗng (BCC:815-823, 1095-1115; NOHU:46-98). `wns` PHẢI là mảng | nhãn → `ba`; người trong `wns`: `winning = mX`; `uid` = mình ⇒ popup `root/popup/nohu` (BetGameNoHuView); người khác nghe `jackpot.mp3`; spine `win` lặp tới 1100 sau (BCFSGV:341-361, 405-410). Một `uid` một dòng (trùng ⇒ popup chạy lại) |
| Lúc gửi 206 | ngay SAU 908: trong ~3,6 s sau 908 avatar đọc `winning` ⇒ hiện `mX` (gửi trước 908 thì 908 ghi đè bằng `wm`) | ngay SAU 1104 (cùng lý do, ~3,6 s); trước 1100 sau (spine `win` tới đó) |
| `gid` | BẮT BUỘC 16 (BCNH:67 bỏ khung khác gid) | đọc rồi bỏ |
| Lịch sử hũ | 1963 vào `{limit:5,skip:5*(p−1)}` ⇒ `{cmd:1963,gid:16,items:[{timestamp(ms),jackpotAmount,results[],winners:[{displayName,jackpotWin,betAmount}]}],count}`; chỉ `results[0]` hiện (5 lần) ⇒ gửi 3 xí ngầu; chi tiết ≤ 25 người theo thứ tự server, `jackpotWin == 0` để trống; luôn PHẢI trả (lớp chờ chỉ gỡ khi có trả) (JPH:71-163; JPHI:87-94; JPR:38) | HTTP `SAdomainURL?command=fetchCardGameJackpot&gameId=12&limit=6&skip=5*(p−1)`, có `Authorization` ⇒ `{status,data:{count,items:[{timestamp,results:[d1,d2,d3],winners:[{displayName,jackpotWin}]}]}}`; 5 dòng/trang; cột "Tiền Hũ" = client CỘNG `jackpotWin`; thiếu `data/items/winners/results` ⇒ lỗi, popup không mở (BJHV:101-171; BJHIV:52-54). Thêm lệnh vào `/gw/sa/` (LobbyEndpoints) |
| Dual 10000 `{Js:[{gid,ba}]}` | DS tự xử (không tới game), cập nhật nhãn trong game + icon gid 16 ở danh sách game Dual (DS:106; BCC:893-901; DVC:741-752). Tứ Linh cũng `Js.find` ⇒ luôn là mảng | — |
| Icon sảnh | `/api100/gameapi/public/jackpot/all` → `{code:0,data:{jackpots:[{gameId,gameName,betting,balance}]}}` MỘT lần lúc boot; icon lấy `balance` của dòng `betting` nhỏ nhất của `gameId`; rỗng ⇒ "0"; `code≠0`/không trả ⇒ client bịa số 100.000–999.999 (BEC:461-519; FSGIV:159-186). Sau đó chỉ 317 `{Js:[{gid,ba}]}` trên socket sảnh, khi đang ở sảnh | như Lộc Thú (gameId 12) |

**Máy xèng Lộc Thú (2 cuộn):** quay từ 904 + 3 s (vào giữa giờ cược: quay ngay); dừng theo 907 `dice:{d1,d2}` cùng lúc mở bát
(cuộn 2 trễ 0,3 s); vào lúc không cược: 202 `dices:[d1,d2]` đặt thẳng (BCC:583-629, 1244-1250, 1369-1375; SLOT:56-63). Client KHÔNG
so cuộn với bát (`win()` rỗng, không ai đặt `onMachineStopped`). Có `dice` mà thiếu `d1`/`d2` ⇒ client vỡ; bỏ hẳn `dice` thì an toàn.
Mã 0..5 = cửa (Nai…Tôm), như xí ngầu.

**Bẫy:** spine `"Jackpot_start"`/`"jackpot_loop"` mà BCC:1113 gọi KHÔNG có trong `jackpot.json` (chỉ `idle`, `idle_coin`,
`jackpot_start`) ⇒ không hiện gì — client nguyên xi, không vá. Đơn vị `timestamp` = mili giây (`new Date(x)`).
