# Hợp đồng dây — Bắn Cá (gid 400, bundle `cc30-fish4-1993`)
Ngày: 2026-11-07 · Trạng thái: 🟢 HIỆN HÀNH — hợp đồng dây đọc từ mã client (khung "gf" của `cc-common` + bundle `cc30-fish4-1993`); thiết kế server và plan ở `THIET-KE-BAN-CA.md` (chờ chủ dự án duyệt).

**Nguồn:** `Client/assets/` của repo client `origin/main`, đọc ngày 2026-11-07, gồm bốn lượt đọc song song:
- kết nối, sảnh, tiền tệ;
- thế giới cá;
- bắn, trúng, ví;
- kỹ năng, boss, hũ.

Mọi khẳng định có `file:dòng`. Người lập đã tự mở lại các dòng quyết định đường tiền và luồng vào phòng: `gfWallet.ts:31-67`, `FishManager1993.ts:96-133`, `gfBaseConfig.ts:62,330-333`, `gfDataStore.ts:160-193`, `gfMoveByThreePoints.ts:17-36`, `gfBaseFish.ts:99-135`, `MainController1993.ts:39-86`, `NodePoolConfig1993.ts:35-315`.

**[suy ra]** đánh dấu điều suy luận từ mã, không có nguyên văn. Không có bản bắt gói nào của server gốc cho game này: `_ws_captures` của bộ công cụ chỉ có Aviator và Volta. Báo cáo chi tiết của bốn lượt đọc nằm ở scratchpad của phiên lập (không vào repo); tệp này là bản chốt.

| Ký hiệu | Đường dẫn (dưới `Client/assets/`) |
|---|---|
| `CC/` | `cc-common/_restored_scripts/` (khung gf: các lớp `gf*`) |
| `F/` | `cc30-fish4-1993/_restored_scripts/` |
| `FA/` | `cc30-fish4-1993/` (prefab, spine, ảnh) |
| `LANG` | `cc30-fish4-1993/1_Data_MultiLang/vi/Script/gfLangVi1993.json` |
| `B/` | `base/_restored_scripts/` |
| `MP` | `bundles/miteks/plugins/msgpack.min.js` (msgpack-lite) |

Mục lục: 1 Định danh · 2 Phong bì và kết nối · 3 Socket sảnh · 4 Socket game: vào bàn · 5 Thế giới cá · 6 Bắn (2005) · 7 Trúng (2007) ·
8 Ví và tiền tệ · 9 Cá đặc biệt và súng kỹ năng · 10 Phòng Rồng (3) · 11 Phòng Thiềm Thừ (4) · 12 Hũ và thông báo · 13 REST ·
14 Mã lỗi · 15 Id client không xử lý · 16 Bẫy làm client hỏng · 17 Câu hỏi mở

## 1. Định danh

| Thứ | Giá trị | Nguồn |
|---|---|---|
| gid | `400`, hằng `CA` | `B/r000/Define.ts:390` |
| Bundle · scene | `cc30-fish4-1993` · `Scenes/g1993`; bundle info `mitek_fish` | `B/r000/GameInfo.ts:162-164`; `B/r000/Define.ts:50,582-587` |
| Khung | `cc-common` "gf" (`gfMainController`, `gfNetworkSocket`…). **Chỉ bundle này dùng khung gf** (`grep` import `gfMainController` ngoài `cc-common`: 1 bundle) | `F/r002/MainController1993.ts:10` |
| `GameId` · `serviceId` hũ | `"1993"` · `"ktf_1993"` (`jpPrefix "ktf_"` + `GameId`) | `F/r002/Config1993.ts:75`; `F/r010/JackpotHistory1993.ts:68` |
| `IsNewLogin` | `false` (mặc định, không chỗ nào gán) ⇒ client đi mọi nhánh "server cũ" | `CC/r055/gfBaseConfig.ts:62` |
| Loại phòng (`KindID`) | `1` "Khám phá Đại Dương" (Thường, nút "Phòng Tập Sự") · `3` "Phòng Kho Báu Thần Long" (Rồng) · `4` "Phòng Thu Phục Thiềm Thừ" (Cóc vàng) | `F/r002/Config1993.ts:25-29`; `LANG` `txtGameMode` |
| Ghế | 4 ghế, `DeskStation` 0..3 | prefab `Player0..3`; `CC/r049/gfGunSkillController.ts:37,90` |
| Mã hoá | **chỉ MessagePack**: socket gf không có chế độ JSON | `CC/r056/gfNetworkSocket.ts:217-223` |

## 2. Phong bì và kết nối

### 2.1 Cấu hình từ xa
- Client lấy `/cc30/config.json` (vá client #1, `endpoints.json` `mock.REMOTE_CONFIG_URL_FULL`), thay trọn cấu hình (`CC/r003/loadConfigAsync.ts:36-43,74-96`). `initToken` chờ 100 ms một lần tới khi tải xong (`CC/r044/gfMainController.ts:72,96-98`).
- Bắn Cá đọc `IPMaster88` (`F/r002/Config1993.ts:77`; `CC/r044/gfMainController.ts:74`), `USER_TOKEN`, `IS_PRODUCTION`, `API_URL`, và tuỳ chọn `FISH_CLIENT_TYPE`, `LOGIN_IFRAME`, `URL_TOKEN`, `TOKEN`, `TOKEN_VALUE`, `DEV_ENV`, `URL_CODE` (`CC/r044/gfMainController.ts:61-71,235`).
- 🔴 **Server trả `IPMaster88: "wss://<host>/ws/banca"`** (`backend/src/Platform.GameHost/Games/Cc30/Cc30Rest.cs:136, 254`, từ bước C); thiếu khoá thì `new WebSocket(undefined)`, game không vào được. Chữ thường, không mã hoá vì không có `IS_DECODE`. Giữ `IS_PRODUCTION: true` (sai thì lúc thoát client tìm `LOBBY_SCENE_NAME`, `CC/r001/gameCommonUtils.ts:113-125`).
- `API_URL` phải tận cùng bằng `/`: REST ghép đường không thêm dấu (`CC/r051/gfBaseHistory.ts:150-163`). Giá trị hiện tại `https://<host>/cc30/` đạt.

### 2.2 Socket
- Một đối tượng `gfNetworkSocket` cho cả game; `connectMaster` và `connectGame` đóng WebSocket cũ rồi mới mở cái mới: **không bao giờ có hai socket cùng lúc** (`CC/r056/gfNetworkParser.ts:26-33,62-74`).
- `new WebSocket(url, protocol)`, `binaryType = "arraybuffer"` (`CC/r056/gfNetworkSocket.ts:63-68`). Khung hai chiều: MessagePack `{requestId, content}` (`:217-223`).
  - Server gửi **khung nhị phân** [suy ra: khung chữ cho chuỗi vào `new Uint8Array`, giải mã hỏng].
  - `requestId` phải là **số nguyên** MessagePack: 3999, 3000, 2019 so bằng `===` (`gfNetworkSocket.ts:130-138`).
  - `content` luôn là map: nhiều handler đọc thẳng trường của nó, kể cả `content.cpm` của 2001 (`:130-135`; `CC/r056/gfNetworkParser.ts:105-142`).
  - Không gửi khung `nil` [suy ra: `null.requestId` ném lỗi].
- Thư viện msgpack-lite (`MP`):
  - **mọi kiểu ext đều ném lỗi** (`MP:823`) ⇒ không dùng DateTime/timestamp của MessagePack-CSharp; thời gian là số ms;
  - int64/uint64 về JS Number, chỉ chính xác ≤ 2^53−1 (`MP:874-878`);
  - chiều lên: số ngoài int32 và mọi số lẻ đi dạng **float64** (`MP:1125`). Ví dụ `BulletID = Date.now()`, `Angle`, tiền ≥ 2^31. Server phải nhận float64 cho trường nguyên, đổi chính xác sang `long`, từ chối giá trị không nguyên.
  - `undefined` mã hoá thành nil và giữ khoá (`MP:1264`).

### 2.3 Token và bắt tay
Token đi trong **subprotocol** của WebSocket. Server phải trả lại **đúng chuỗi đó** trong `Sec-WebSocket-Protocol`, nếu không trình duyệt huỷ kết nối.
- **Socket sảnh:** `encodeURIComponent(m + "|" + RoomVersion + "|" + clientType + "|" + env + "|" + HasCode)` (`CC/r044/gfMainController.ts:95`; `CC/r056/gfNetworkParser.ts:62-67`).
  - `m` = `localStorage[USER_TOKEN]` = access token của sảnh chính (`L/r002/LobbyViewController.ts:914`; `__Game_Bridge` không có trên web).
  - Với cấu hình của mình (web, `IS_PRODUCTION`, không `FISH_CLIENT_TYPE`): `"<user_token>|5|1|1|1"`.
  - Server giải `%7C`, tách theo `|`, lấy phần đầu làm access token. Token không được chứa `(` `)`: hai ký tự này sống qua `encodeURIComponent` nhưng không hợp lệ trong subprotocol. JWT không chứa chúng.
- **Socket game:** `token4Game` = `Token` (`tok`) của 1006, gửi **không mã hoá** (`CC/r056/gfNetworkParser.ts:69-74`; `CC/r055/gfBaseConfig.ts:330-333`).
  - [suy ra] Phải là token subprotocol hợp lệ: hex, hoặc base64url không đệm.
  - Phải sống qua mọi lần nối lại, vì client dùng lại URL và token (`gfNetworkSocket.ts:63-68,146-155`).
- Sảnh và game có thể là **cùng một đường**; server phân biệt bằng dạng token [suy ra từ §2.2].

### 2.4 Ping, đóng, đá
- **Ping 3999** `{requestId:3999, content:{}}`: 2 s sau khi mở, rồi 2 s sau mỗi pong.
  - Không có pong trong 3 s ⇒ đóng và nối lại (`CC/r056/gfNetworkParser.ts:26-33`; `gfNetworkSocket.ts:162-190`).
  - Pong là bất kỳ khung nào có `requestId` 3999.
  - Pong còn xả hàng đợi 2014: lệnh laser chỉ đi sau một pong (`CC/r056/gfNetworkEvent.ts:22`; `gfNetworkSocket.ts:83-85`).
- **3000 `{code}`** (khoá `code` thô, đọc trước khi đổi tên khoá): `1` đăng nhập nơi khác · `2` xác thực hỏng · `503` bảo trì ⇒ client đóng, **không nối lại** (`gfNetworkSocket.ts:191-210`). Bắn Cá (không iframe) quay về sảnh chính im lặng; riêng 503 hiện popup rồi về sau 2 s (`F/r002/MainController1993.ts:70-85`).
- **2019** (nội dung bỏ qua): client tự đóng không nối lại, popup 207 "mời ra do không thao tác", về sảnh sau 4 s (`gfNetworkSocket.ts:138,224-227`; `CC/r044/gfMainController.ts:545-547`).
- **Nối lại:**
  - Server đóng sạch ⇒ client nối lại sau 2 s, mãi mãi.
  - Lỗi hoặc hết giờ pong ⇒ bộ đếm tăng: 1 lần ⇒ màn chờ; 5 lần ⇒ `NETWORK_DIE` ⇒ về sảnh chính (`gfNetworkSocket.ts:80-82,105-108,146-155`).
  - Mở lại thành công thì client gửi lại `3001 {dId}` khi đang trong phòng, hoặc `1031` khi ở sảnh (`CC/r044/gfMainController.ts:245-251`; `F/r002/MainController1993.ts:52-57`).
  - ⇒ Muốn đá client thì gửi 3000 hoặc 2019 **trước** khi đóng.

### 2.5 Khoá rút gọn (`CC/r056/gfNetworkKeyMap.ts:13-208`; `F/r012/KeyMap1993.ts:13-19`)
- **Chiều xuống:** mỗi khoá ở mọi tầng đổi thành `map[k] || k` (`CC/r056/gfNetworkParser.ts:84-97`). Gửi khoá ngắn hay tên dài đều được: không tên dài nào trùng khoá ngắn của mục khác.
  - 🔴 **Bẫy:** trường server mang tên trùng một khoá ngắn sẽ bị đổi tên. Ví dụ `code→Code`, `id→ID`, `n→Username`, `x→PosX`, `y→PosY`, `r→Result`, `w→wonJackpot`, `v→Version`, `st→ServerTime`, `url→Server`, `kind→KindID`, `msg→message`, `typ→type`, `am→amount`, `env→environment`, `tt→Total`, `pos→Position`.
  - `jpif` bị ghi đè thành `JackpotInfo` (`:208`).
- **Chiều lên:** tên dài đổi thành khoá ngắn **đầu tiên** cùng giá trị (`:228-246`), ví dụ `BulletID→bid`, `Username→nn`, `Balls→dgbtyp`.
- **Khoá phải viết nguyên văn** (không có trong bảng): `fishId` (2047), `buildTick` (2022/2032, chữ thường), `fishReBuild`, `isL`, `zIndex`, `isMe`, `extraBullet`, `insuranceInfo`, `Max`.

### 2.6 Mã hoá chiều xuống
- Khung giải ra giá trị không phải object được coi là mã hoá ⇒ XOR theo khoá băm từ `cpm`/`pek` của 2001 (`gfNetworkSocket.ts:109-145`; `CC/r058/hashKey.ts:12-16`).
- **Server không bao giờ gửi `cpm`/`pek`** ⇒ mọi khung là map MessagePack thường. Không nhánh nào bắt buộc mã hoá.

### 2.7 Đồng hồ
`ServerTime` (`st`) là **ms từ epoch**. `deltaTime = Date.now() − st`, `getTime() = Date.now() − deltaTime`, không bù trễ mạng (`CC/r044/gfDataStore.ts:268-274`). Client chỉ cập nhật từ **1001** và **2002** (`gfMainController.ts:260`; `F/r002/MainController1993.ts:109`). Mọi `BuildTick`, `buildTick`, `TimeBuildFishParade`, `timeToExpire` đều là ms trên cùng đồng hồ đó.

## 3. Socket sảnh

### 3.1 Mở sảnh: client chỉ gửi `1031`
- Mỗi lần mở socket sảnh, kể cả nối lại, Bắn Cá gửi **chỉ** `1031 {promC:"", lang:"en"}` (`F/r002/MainController1993.ts:52-57`; `CC/r044/gfMainController.ts:233-243`; `CC/r056/gfNetworkParser.ts:362-365`).
- **Không bao giờ gửi `1001`**: các nhánh gửi 1001 của khung gốc là mã chết với `IsNewLogin = false`.
- [suy ra] Client chờ `1001` không có hạn ⇒ **server trả `1001` rồi `1007` cho mỗi `1031`**.

### 3.2 `1001 LOBBY_LOGIN` (xuống; không đổi tiền tệ; mọi khoá chép vào `selfInfo`, `CC/r044/gfMainController.ts:259-267`)

| khoá → tên | kiểu | ghi chú |
|---|---|---|
| `st` → ServerTime | int, ms epoch | bắt buộc |
| `nn` → Username | **chuỗi** | số thì `.slice` ném lỗi (`CC/r057/gfUtilities.ts:170-175`); còn so với `data[0]` của thông báo (§12.3) |
| `wl` → Wallet | số nguyên, không `null` | thiếu thì `toString` ném lỗi (`F/r005/LobbyLayer1993.ts:168-170`) |
| `av` → Avatar | int 0..19 hoặc `"avatar_NN"` | khung `avatar_01..20` (`CC/r001/utils2.ts:245-275`) |
| `uid` → UserID | bất kỳ | chỉ lưu |
| `toc` → TypeOfCurrency | `"VND"` | sai ⇒ popup 107 không chữ, kẹt (`CC/r044/gfMainController.ts:588-601`) |
| `cr` → CurrencyRatio | `1` | §8.3 |
| `jpif` → JackpotInfo | mảng 6 số | 6 nhãn trang "Hũ Rồng" của popup thông tin (`F/r002/ValuePageInfo1993.ts:26-31`); thiếu ⇒ "NaN" |
| `iuig` → isUserInGame | `false` | `true` ⇒ client không vào sảnh, chờ server đẩy 1006 (không làm) |
| `bc` → BetConfig | mảng | chỉ dùng làm `betIDs` của REST lịch sử hũ (§13) |
| `v` → Version | chuỗi | tuỳ chọn |

Không gửi `promf` (popup khuyến mãi), `evi` (sự kiện), `skInf` ở 1001.

### 3.3 `1007 LOBBY_JACKPOT` (xuống, không đổi tiền tệ)
- **Nội dung là mảng** `[{kind:1, am}, {kind:3, am}, {kind:4, am}]`; nhãn sảnh chỉ có cho phòng 3 và 4 (`F/r002/MainController1993.ts:88-93`; `F/r005/LobbyLayer1993.ts:135-146`).
- Gửi **trước** mọi lần vào phòng. Trong phòng 4, một `2033` sẽ ném lỗi nếu mảng thiếu mục của phòng hiện tại (`F/r002/DataStore1993.ts:51-56`).
- Nhãn hoạt hoạ nhân giá trị ×1e4 ⇒ giữ ≤ ~9e11 (`CC/r044/gfAnimateNumberLabel.ts:34`).

### 3.4 `1006 LOBBY_GET_ROOM_INFO`
- **Lên:** `{kind → KindID}`, KindID là **chuỗi** `"1"`, `"3"` hoặc `"4"` (nút prefab tĩnh, `FA/bundle1993/Scenes/ktfLobby1993.prefab` #89/#302/#308). Trước khi gửi, client bật màn chờ 15 s (`F/r005/LobbyLayer1993.ts:147-167`).
- **Xuống:** `{url → Server, tok → Token, kind → KindID}` (`CC/r055/gfBaseConfig.ts:330-333`; `CC/r044/gfMainController.ts:269-281`).
  - **Mọi 1006 đều làm client nạp phòng**, rồi đóng socket sảnh và mở socket game.
  - Từ chối vào phòng thì gửi `1002 {code}` (§14), không gửi 1006.
  - Sảnh không hiện mức cược hay tiền tối thiểu của phòng: mọi điều kiện vào phòng do server xét.

### 3.5 Khung khác của sảnh
- `1002`/`2029`/`2500` `{code, msg, rcode?}` → `onSystemMessage` (`CC/r044/gfMainController.ts:302-307`); bảng mã §14.
- `1003 {wl}` → nhãn ví sảnh (không đổi tiền tệ).
- `1005`: lên `{}` khi app hiện lại ở sảnh; xuống mang `wl` (bắt buộc), `toc`/`cr`/`jpif` (`CC/r054/gfLobbyLayer.ts:95-97`).
- `1010`: lên nội dung nil mỗi lần làm mới sảnh; trả `{}` hoặc không trả (sự kiện ngoài phạm vi).
- `2052`: client gửi cả trên socket sảnh, cả lúc mới vào phòng (`CC/r054/gfGameLayer.ts:42-60`) ⇒ server bỏ qua, không làm gì.
- `1004`, `1009`, `1012`: client bỏ qua.

### 3.6 Trình tự tối thiểu tới lúc ngồi bàn
```
GET /cc30/config.json  ← {IPMaster88, API_URL, USER_TOKEN, IS_PRODUCTION}
WS  IPMaster88, subprotocol = encodeURIComponent("<user_token>|5|1|1|1")      (server trả lại đúng chuỗi)
→ 1031 {promC:"", lang:"en"}                     ← 1001 {…} ← 1007 [{kind,am}…]     (3999 hai chiều mỗi 2 s)
→ 1006 {kind:"1"}                                ← 1006 {url, tok, kind:1}  hoặc  ← 1002 {code}
  client đóng socket sảnh, nạp cảnh phòng
WS  url, subprotocol = tok
→ 3001 {dId:""}                                  ← 2001 {…} ← 2002 {st, rd, lu}     (2003 cho người khác cùng bàn)
… bắn cá …
→ 2008 {}                                        ← 2008 {staId} (cả bàn, kể cả chính mình) ⇒ client mở lại socket sảnh → 1031
```

## 4. Socket game: vào bàn

### 4.1 `3001 GAME_JOIN_DESK` (lên)
- Nội dung `{dId → DeskId}`: `""` khi vào lần đầu; khi nối lại là giá trị 2001 đã đặt (`CC/r056/gfNetworkParser.ts:268-274`; `CC/r044/gfDataStore.ts:191-193`).
- Gửi mỗi lần socket game mở, kể cả nối lại. Gửi 3001 xoá hàng đợi 2014 (`gfNetworkSocket.ts:84`).
- **Không có handler cho câu trả lời 3001** ⇒ server trả `2001` rồi `2002` [suy ra từ máy trạng thái `CC/r044/gfMainFSM.ts:159-167`].

### 4.2 `2001 GAME_LOGIN` (xuống; không đổi tiền tệ; mọi khoá chép vào `selfInfo`, `CC/r044/gfDataStore.ts:160-169`)

| khoá → tên | kiểu | ghi chú |
|---|---|---|
| `staId` → DeskStation | int 0..3 | **bắt buộc**, trước 2002: "ai là mình" và xoay màn hình khi ghế ≥ 2 (`CC/r054/gfPlayerLayer.ts:140-145`) |
| `dId` → DeskId | chuỗi/số | client gửi lại trong 3001 khi nối lại |
| `bc` → BetConfig | **mảng số nguyên tăng dần, ≤ 10 phần tử, cùng độ dài ở mọi phòng** | thành `GunValue`, không bao giờ cắt ngắn (`:183-189`). Chỉ số ≥ 10 không có ảnh đạn ⇒ TypeError (`F/r002/NodePoolConfig1993.ts:327-357`; `CC/r044/gfPoolManager.ts:189-198`) |
| `kind` → KindID | int | phòng hiện tại |
| `fs` → FireSpeed | `[turbo, thường]` giây | mặc định `[0.15, 0.25]` (`:86-89,167-169`) |
| `tgt` → TargetTime | giây | đổi mục tiêu khi tự bắn, mặc định 5 |
| `lItm` → listItem | `[{id, am}]` | vật phẩm (Hàn Băng, §9.5). 🔴 **Không gửi `iInf`**: nó ghi `listItem[ID]`, để lỗ ở chỉ số 0 ⇒ ném lỗi mỗi lần vào phòng (`:183-185`; `F/r013/FreezeSkill1993.ts:82-100`) |
| `toc`, `cr`, `jpif`, `v` | | như 1001 |
| `cpm`, `pek`, `ubc` | | **không gửi** |

### 4.3 `2002 GAME_LISTUSER_BOARD` (xuống)
- Khi app đang ẩn, client **bỏ** khung và gửi lại 2052 (`F/r002/MainController1993.ts:103-118`).
- Khi app hiện, client làm theo thứ tự:
  1. `updateDeltaTime(st)`;
  2. `ON_ENTER_GAME_ROOM`: xoá sạch cá, đạn, hiệu ứng, boss; **mọi đạn đang bay của mình bị bỏ, không gửi 2007** (`CC/r044/gfPoolManager.ts:51-52,240-245`);
  3. dựng thế giới từ `rd` (§5.3);
  4. dựng ghế từ `lu`, rồi mới nhận chạm/bắn (`CC/r054/gfTouchListener.ts:40`);
  5. xử lý `evi`.
- Đổi tiền tệ riêng: chỉ `Wallet` của **người khác** chia theo tỉ lệ (`CC/r056/gfNetworkParser.ts:118-124`).
- Mỗi người trong `lu → ListUser` (`CC/r054/gfPlayer.ts:80-124`; `F/r005/Player1993.ts:70-74,116-121`):

| khoá → tên | kiểu | ghi chú |
|---|---|---|
| `staId` → DeskStation | int | ô ghế; `=== selfDeskStation` ⇒ mình |
| `uid` → UserID | nhất quán theo người | phát hiện đổi người (`!==`) |
| `nn` → Username | chuỗi | 16 ký tự |
| `av` → Avatar | như 1001 | |
| `wl` → Wallet | số, **không `null`** | Big.js ném lỗi với `null` |
| `bmul` → BulletMultiple | một giá trị của `bc` | mình gửi `0` ⇒ client lấy mức đã nhớ `localStorage "betFish1993"` rồi tự hạ về mức trả được (`gfPlayer.ts:90-98`) |
| `skInf` → skillInfo | mảng (gửi `[]` khi không có) | ví < mức thấp nhất **và** `skInf: []` ⇒ popup 205 ngay lúc vào (`gfPlayer.ts:96`) |
| `lItm`, `trf`, `dgbtyp`, `evtd`, `rkProm` | | Hàn Băng, Rồng, sự kiện, săn nhanh: §9–§11; `rkProm` không gửi |

### 4.4 Vào, rời, ẩn, hiện
- **`2003 GAME_PLAYER_ENTER_BOARD`** (xuống): một đối tượng dạng phần tử `ListUser`, gửi cho những người đã ngồi khi có người mới vào (`CC/r044/gfMainController.ts:399-401`).
- **`2008 GAME_USER_EXIT`:**
  - Lên `{}` từ nút Thoát và từ nút OK của popup 205 (`CC/r044/gfSideMenu.ts:62-64`).
  - Xuống `{staId}` gửi **cả bàn, kể cả chính người rời**. Ghế đó về "ĐANG CHỜ"; nếu là ghế của mình thì client về socket sảnh (`CC/r044/gfMainController.ts:403-408`). Thiếu bản gửi cho chính mình ⇒ màn chờ 15 s rồi tải lại trang [suy ra].
- **Ẩn app:** client gửi `2052 {}`, xoá danh sách cá, dừng bắn giữ, tạm dừng tự bắn (`CC/r044/gfMainController.ts:437-445`; `CC/r044/gfFishManager.ts:41,48-50`).
- **Hiện lại:** client gửi `2038 {}`. Không có handler cho câu trả lời 2038 ⇒ **server trả một `2002` đầy đủ**: đó là khung duy nhất dựng lại cá đúng vị trí [suy ra] (`gfMainController.ts:427-435`).
- **Đóng tab:** client gửi `2800 {}` lúc `beforeunload` (`gfMainController.ts:160,171-177`). Không cần trả lời.
- `2035` chỉ được ghi log. `2062`, `2056` (vị trí người chơi), `2027` (chat): client không xử lý.

### 4.5 Ghế và hình học
- Tọa độ prefab, gốc ở giữa, khung 1280×720: ghế 0 (−260, −360) dưới trái · 1 (260, −360) dưới phải · 2 (260, 364) trên phải · 3 (−260, 364) trên trái.
- Người xem ngồi ghế ≥ 2 thấy cả màn xoay 180°: ô hiển thị = `[2,3,0,1][staId]`, điểm đường bơi lật `(1280−x, 720−y)` (`CC/r054/gfPlayerLayer.ts:140-145`; `CC/r048/gfBaseFish.ts:112`).
- ⇒ **Server luôn gửi tọa độ trong khung của ghế 0/1 (phía dưới)**.

## 5. Thế giới cá

### 5.1 Tọa độ
Cá là con của lớp `BelowLayer` 1280×720, gốc **dưới trái**, x sang phải, y lên trên (`FA/bundle1993/PersisNodeContainer.prefab`, đường `…/GameLayer/BelowLayer`). Màn rộng nhìn thấy x trong `[Left, Left + rộng]`, với `Left` xuống tới −162 (`CC/r054/gfResizeWindow.ts:43-67`).

### 5.2 `2006 GAME_CREATE_FISH` (xuống)
- **Nội dung là mảng trần** các con cá, không bọc (`CC/r044/gfMainController.ts:344-346`; `CC/r044/gfFishManager.ts:52-61`). Cá đến qua 2006 **không bao giờ là "nối tiếp"** (`isResume`, `:54`).

| khoá → tên | kiểu | ghi chú |
|---|---|---|
| `fid` → FishID | int **≥ 1**, duy nhất trong cá đang sống | so `===`. `0` nghĩa là "không trúng" ở 2007 (`F/r002/FishManager1993.ts:97`) |
| `fkd` → FishKind | **số** | chọn tài nguyên, tốc độ, khung va chạm. Loại không có cấu hình thì bị bỏ (chỉ cảnh báo) (`F/r002/NodePoolConfig1993.ts:399-402`) |
| `bt` → BuildTick | ms, đồng hồ server | |
| `pos` → Position | mảng **đúng 2, 3 hoặc 4** điểm `{x, y}` | 2 điểm = đoạn thẳng; 3 = Bézier bậc 2; 4 = Bézier bậc 3. Số điểm khác ⇒ ném lỗi, **phần còn lại của khung không được tạo** (`CC/r048/gfBaseFish.ts:109-134`) |
| `tf` → TimeFreeze | ms | tổng thời gian bị đóng băng |
| `etf` → TimeRemainFreeze | ms | phần đóng băng còn lại |
| `po`, `lvl` | | chỉ Vua Cá 911 (§9.3) |
| `isL` (nguyên văn) | bool | chỉ Rồng 32 |
| `stt` → State | int | chỉ Thiềm Thừ 64 |

- **Toàn bộ đường bơi nằm trong khung.** Client không có bảng đường: không chỗ nào đọc `PathID` (`grep`). **Tốc độ cố định theo loại ở client** (§5.7); không trường nào trên dây đặt tốc độ hay cỡ.
- **Thời lượng đường D (giây):**
  - 2 điểm: `D = |P1 − P0| / tốc độ` (`CC/r048/gfMoveByTwoPoints.ts:24`);
  - 3–4 điểm: lấy mẫu đường cong tại `u = l/100`, `l = 0..100`; `D = Σ |p[l] − p[l−1]| / tốc độ` (`CC/r048/gfMoveByThreePoints.ts:17-31`; công thức bậc 3 ở `gfMoveByFourPoints.ts:14-23`).
- **Thời gian đã trôi:** `max(0, (getTime() − BuildTick − TimeFreeze/2)/1000)` giây (`CC/r048/gfBaseFish.ts:105-107`).
- **Cá chết ở client đúng lúc hết đường**, trong hay ngoài màn (`gfBaseFish.ts:129-133`). Ra ngoài màn không xoá cá (`CC/r048/gfFishUpdateOutScreen.ts:39-77`).

| Cá đến qua | Hành vi ở client | Hết đời |
|---|---|---|
| 2006, 2 điểm | **bỏ qua BuildTick**: bắt đầu từ P0 lúc nhận, chạy đủ D | lúc nhận + D |
| 2006, 3–4 điểm | bắt đầu từ P0 lúc nhận, **tốc độ thường** (không phải nối lại ⇒ `_timeSpent` = 0, `CC/r048/gfMoveByPoints.ts:51`); đường bị **cắt** sau `D − đã trôi` giây: cá biến mất trước điểm cuối (`gfMoveByThreePoints.ts:33, 83-84`); **không hiện** nếu đã trôi > ⅔·D (`:32-34`) | BuildTick + TimeFreeze/2 + D |
| 2002 `RoomData.ListFish` | bắt đầu **giữa đường** tại "đã trôi", tốc độ thường | BuildTick + TimeFreeze/2 + D |

⇒ **Người vào sau, hiện lại, nối lại chỉ nhận cá qua `2002`**. Gửi lại 2006 thì cá 2 điểm chạy lại từ đầu [suy ra].

### 5.3 `2002 RoomData` (`rd`)
- `skd` → SceneKind: 0..3 (4 nền `bg01..bg04`). **Bắt buộc**: thiếu thì nền trắng (`F/r000/BackgroundController1993.ts:27-30`).
- `lf` → ListFish: mọi cá thường đang sống, giữ **BuildTick gốc, tọa độ gốc chưa lật**, `TimeFreeze` cộng dồn, `TimeRemainFreeze` còn lại; cộng `po`/`lvl` cho 911, `isL` cho 32, `stt` cho 64. Client tạo với `isResume = true` (`CC/r044/gfFishManager.ts:106-109`).
- `pkd` → ParadeKind: ≥ 0 khi đang có đàn diễu hành, −1 hoặc vắng khi không.
- `lpf` → ListParadeFish: `{fid, fkd}` theo thứ tự ô; ô đã chết gửi `fkd: −1`.
- `pttl` → TimeBuildFishParade: mốc ms của đàn. Thiếu thì client chạy lại đàn từ đầu (`CC/r042/gfFishGroupMgr.ts:31-37`; `CC/r042/gfFishGroupData.ts:33,41-46`).

### 5.4 Đàn diễu hành
- **`2022 GAME_CREATE_FISH_GROUP_NEW`** (xuống) `{pkd, lf, skd, buildTick?}`:
  - Mọi cá đang có **bỏ chạy**, hết khỏi màn sau ≈ 2 s, vẫn bắn được khi còn thấy (`CC/r048/gfBaseFish.ts:263-287`).
  - Cá của đàn vào lúc **mốc + 4 s**. Mốc là `buildTick` nguyên văn chữ thường; thiếu thì lấy lúc nhận (`CC/r042/gfFishGroupHelper.ts:44-52`).
  - `lf` chỉ cần `{fid, fkd}` theo **thứ tự ô** (ô = vị trí đội hình); `fkd < 0` để trống ô.
  - Đổi nhạc và nền.
- **`2028 GAME_CHANGE_ROUND`** (xuống) `{skd}`: nhạc thường, đổi nền nếu `skd` khác. Không xoá, không thả cá. **Không mang `pkd ≥ 0`**, vì sẽ khoá lại nút Hàn Băng (`F/r013/FreezeSkill1993.ts:124-128`). Server gửi sau khi con cuối của đàn đã hết, rồi mới thả 2006 lại [suy ra].
- Năm kiểu đàn, hình và thời gian ghi cứng ở client (`F/r006/FishGroup*.ts`). Thời lượng tính từ hằng số đã đọc:

| `pkd` | lớp | số ô | hết sau mốc |
|---|---|---|---|
| 0 | `FishGroup171993` | 143 | 65 s |
| 1 | `FishGroup181993` | 75 | 54 s |
| 2 | `FishGroup031993` | 182 | 51 s |
| 3 | `FishGroup191993` | 127 | ≈ 66,2 s |
| 4 | `FishGroupYinYang1993` (âm dương) | **đúng 59** | ≈ 45 s |

- Bẫy: ở `pkd` 3, gửi `buildTick` mới làm cá hàng chạy trễ 4 s (`delay(NaN)`, `CC/r042/gfFishGroupHelper.ts:104-120`) ⇒ **không gửi `buildTick` trong 2022**. Chỉ dùng `pttl` khi nối tiếp.
- **Âm dương (`pkd` 4):**
  - 59 ô theo thứ tự: đầu đàn Kim 90 + 20×cá 0 · Mộc 91 + 14×1 · Hoả 92 + 10×2 · Thổ 96 + 5×6 · Thuỷ 910 + 3×10 · Âm 22 · Dương 31 (`F/r002/Config1993.ts:105-118`; `F/r006/FishGroupYinYang1993.ts:28-75`).
  - **`2032 RESPAWN_FISH_GROUP`** `{pkd:4, lf, buildTick?}`: dựng lại một nhóm (đầu đàn + đúng số cá theo), có thể kèm `fishReBuild` nguyên văn. Chỉ gửi khi một đàn kiểu 4 đang chạy, nếu không client ném lỗi (`F/r006/FishGroupMgr1993.ts:77-85`).

### 5.5 Khung khác của thế giới
- **`2055 UPDATE_PAYOUT_LEADER_FISH`** `{fid, po, lvl}`: nhãn "x"+PayOut và cấp 1..4 của Vua Cá 911 (`F/r008/LeaderFish1993.ts:155-201`).
- **`2047 GAME_FISH_FREEZE`** `{fishId (nguyên văn), fkd}`: một con chậm 0,5× trong **3 s** cố định; gửi lại thì đếm lại từ đầu. Không áp cho 32, không gửi cho 64, cá trong đàn không có hiệu ứng (`F/r013/FreezeManager1993.ts:182-190`; `F/r013/FreezeIceEffect1993.ts:53-72`). Đời cá dài thêm ½ thời gian bị đóng băng.
- **Không có khung nào xoá một con cá:** 2009, 2013, 2015, 2016, 2021 không có handler. Cá chỉ mất vì bị bắt (2007, 2014), boss kết thúc (2043), đàn mới (2022, bỏ chạy), hoặc 2002 đặt lại cả thế giới.

### 5.6 Rồng, Thiềm Thừ trong thế giới
- Boss tạo qua đường thả cá thường (2006 hoặc `RoomData`). Client chỉ tạo khi phòng có tài nguyên: 32 ở phòng 3, 64 ở phòng 4; phòng khác bỏ qua (`CC/r045/gfBossController.ts:39-50,94-96`).
- Rồng sống **42 s** từ `BuildTick`; client không tự xoá ⇒ **phải gửi 2043** (`CC/r043/gfDragon.ts:28-32,57-92`).
- Thiềm Thừ ngồi giữa màn, không có hạn đời.

### 5.7 Danh mục cá
Chỉ loại có cả cấu hình lẫn tài nguyên mới vẽ được (`F/r002/NodePoolConfig1993.ts:35-315`; `FA/7_Prefabs/NodePoolAssets1993.prefab`).
- Hệ số **không có trong mã** (`FishMultiple: -1` ở mọi mục). Chỉ có trong ảnh `FA/1_Data_MultiLang/vi/Sprites/BigImages/Info/Info_HSC.png`, khớp tên thư mục spine (`11_x18`, `15_x20x60`…).
- Hệ số Cá Đầu Đàn suy theo thứ tự ảnh và quan hệ đúng 2× cá gốc.

| kind | tên / vai | tốc độ px/s | hệ số (ảnh) |
|---|---|---|---|
| 0–8 | cá nhỏ | 100,5 · 100,5 · 80,4 · 80,4 · 40,2 · 80,4 · 80,4 · 60,3 · 60,3 | x2 · x3 · x4 · x5 · x6 · x7 · x8 · x9 · x10 |
| 9, 10 | cá vừa | 60,3 | x12 · x15 |
| 11 | cá vừa; lính của Vua Cá | 60,3 | x18 |
| 12, 13, 14 | cá vừa | 60,3 · 20,1 · 40,2 | x20 · x25 · x30 |
| 15 | ngẫu nhiên (đuối) | 40,2 | x20~x60 |
| 16 | cá kiếm | 60,3 | x50 |
| 17 | ngẫu nhiên (cá đèn lồng) | 40,2 | x30~x100 |
| 18, 19 | đuối manta · cá to | 40,2 | x80 · x100 |
| 20 | ngẫu nhiên (hải cẩu) | 40,2 | x60~x200 |
| 21, 22, 23 | mực · cá voi sát thủ (Âm) · cá voi | 40,2 · 20,1 · 20,1 | x150 · x180 · x220 |
| 24 | ngẫu nhiên (cá mập vàng) | 20,1 | x100~x500 |
| 25 | cá to | 20,1 | x300 |
| 30, 31 | ngẫu nhiên; 31 là Dương | 20,1 | x100~x500 |
| 27 | **Mực Laser**: bắt được thì có súng laser | 20,1 | đặc biệt, ảnh không ghi số |
| 43 | **Cá Bom** | 20,1 | đặc biệt, ảnh không ghi số |
| 911 | **Vua Cá**, đầu đàn của cá 11 | 60,3 | `PayOut` tăng theo mỗi phát trúng, tối đa x268 (ảnh tính năng) |
| 90 · 91 · 92 · 96 · 910 | **Cá Đầu Đàn** Kim · Mộc · Hoả · Thổ · Thuỷ (của cá 0, 1, 2, 6, 10) | 100,5 · 100,5 · 80,4 · 80,4 · 60,3 | x4 · x6 · x8 · x16 · x30 [suy ra] |
| 32 | **Rồng**, chỉ phòng 3 | theo hoạt hoạ | boss hũ |
| 64 | **Thiềm Thừ**, chỉ phòng 4 | đứng yên | boss hũ |

Không vẽ được: 26, 28, 29, 33, 34, 36, 44, 46, 47, 49, 50 (hằng số có, tài nguyên không). Khung va chạm và điểm ngắm từng loại: `NodePoolConfig1993.ts:35-315`.

## 6. Bắn — `2005 GAME_USER_FIRE`

### 6.1 Lên (`CC/r054/gfGameLayer.ts:92-116`)

| khoá → tên | kiểu | giá trị |
|---|---|---|
| `bmul` → BulletMultiple | số | mức đang chọn (`GunValue[index]`) |
| `bid` → BulletID | số, **float64** | `Date.now()` của máy khách, tính bằng ms |
| `ag` → Angle | độ, theo khung **của người bắn** | ∈ [0, 180] ∪ {−90, −180} |
| `staId` → DeskStation | int | ghế mình |
| `isMe` (nguyên văn) | `true` | |
| `lfid` → LockedFishID | int | −1 khi không khoá |
| `fty` → FireType | int | 0 thường/khoá · 1 tự bắn · 2 nhắm một loại · 3 nhắm tất · 5 tạm dừng; không bao giờ 4 |
| `sid` → SkillID | int, tuỳ chọn | chỉ súng khuyến mãi 99 hoặc súng cóc 64 |

- **Nhịp bắn:** tay lần đầu ngay, giữ thì mỗi `fs[1]` giây; tự bắn mỗi `fs[0]` giây; bấm liên tục thì tới ~40 ms một phát (`CC/r054/gfTouchListener.ts:56-94`; `CC/r044/gfAutoFireScheduler.ts:59`).
- **Tối đa 20 đạn của mình còn bay**: quá thì không gửi, không vẽ (`gfGameLayer.ts:87`; `CC/r055/gfBaseConfig.ts:85`).
- **Client không tự trừ ví khi bắn.** Nó bỏ qua bản 2005 dội lại cho chính mình (`CC/r044/gfMainController.ts:335-337`), và nhãn ví chỉ đổi theo số tuyệt đối từ server (§8.1).
- Socket không mở thì 2005 **bị bỏ im lặng** nhưng đạn vẫn vẽ. Server có thể nhận 2007 cho `BulletID` chưa từng thấy (`CC/r056/gfNetworkSocket.ts:84`).
- Đổi mức (nút +/−) là việc riêng ở client, không gửi gì. Mức chỉ lên server qua `bmul` của 2005 và `mult` của 2007 (`CC/r054/gfPlayer.ts:161-190`).
- Bắn khi ví hiển thị < mức đang chọn: client tự hạ về mức cao nhất trả được. Dưới mức thấp nhất thì tắt tự bắn và hiện popup 205 (`CC/r054/gfPlayer.ts:293-308`).

### 6.2 Xuống: phát cho người khác
Nhận theo `staId` (bản của chính mình bị bỏ). Client đọc `ag` (phải là **số**, vì client cộng 180 trước `parseFloat`), `bmul` (đặt mức súng của ghế đó), `lfid` (đạn đuổi theo cá), `sid` (`gfGameLayer.ts:72-76`; `CC/r054/gfPlayer.ts:192-216`). [suy ra] Server chuyển nguyên `ag` như đã nhận.

## 7. Trúng — `2007 GAME_CATCH_FISH`

### 7.1 Lên (`F/r002/NetworkParser1993.ts:20-30`; `F/r003/Bullet1993.ts:46-60`)
Gửi `{fid, mult, bid, fty, sid}`:
- `mult` là mức của đạn lúc bắn;
- `sid` là 0 với đạn thường.

Quy tắc gửi:
- **Mỗi đạn của mình gửi đúng một 2007**, ở lần chạm đầu tiên với một con cá còn sống. Đạn **biến mất khi chạm** (`CC/r054/gfBullet.ts:74-75,99-119`).
- Đạn **nảy mãi** trong khung 1280×720, không có hạn đời, bay 938 px/s (`gfBullet.ts:85-97`; `gfBaseConfig.ts:106`).
- Đạn có khoá chỉ trúng cá mình khoá; cá đó chết thì đạn bay tự do.
- Lưới nổ chỉ là hình: không trúng theo vùng, không có 2007 thứ hai (`CC/r054/gfEffectLayer.ts:227-233`).
- 🔴 **2007 không mang vị trí, góc, thời điểm hay ghế.** Client sửa thì nhận được mọi `FishID` cho mọi đạn của mình.
- Mỗi lần nhận 2002 và lúc thoát, client **bỏ đạn đang bay mà không gửi 2007** (`CC/r044/gfPoolManager.ts:51-52,240-245`).

### 7.2 Xuống (`CC/r044/gfMainController.ts:348-352`; `F/r002/FishManager1993.ts:96-133`)
`isDie` do client tự đặt bằng `FishID > 0`; `isD` của server bị bỏ qua.

| khoá → tên | ghi chú |
|---|---|
| `fid` → FishID | **`0` = không bắt được**: client không làm gì với cá. ≠ 0: cá chết, ở **mọi máy trong bàn** |
| `staId` → DeskStation | **bắt buộc khi có thưởng**, thiếu thì ném lỗi (`CC/r054/gfEffectLayer.ts:271-272`) |
| `grw` → GoldReward | số; đã gồm hệ số may mắn |
| `bmul` → BulletMultiple | mức của đạn; mẫu số cho số đồng xu và ngưỡng thắng lớn |
| `wl` → Wallet | **chỉ dùng cho người khác** (số tuyệt đối); bỏ qua với mình |
| `lf` → ListFish | `[{fid, grw}]`. **Bắt buộc là mảng** (rỗng cũng được) khi cá bị bắt là Cá Đầu Đàn hoặc Vua Cá (kind > 89, chữ số đầu là 9), nếu không thì ném lỗi (`FishManager1993.ts:102-108`) |
| `mulier` → multiplier | chỉ phòng 4 (súng cóc). > 1 ở phòng khác ⇒ ném lỗi (§11) |
| `skInf`, `sid`, `lItm` | kỹ năng, vật phẩm (§9) |
| `ttr` → TotalReward | chỉ hiệu ứng Cá Bom |

Không trường nào khác được đọc: `isD`, `BonusFish`, `ListFishDead`, `WinAmount`.

Quy tắc phía server:
- **Kết quả bắt phải phát cho cả bàn.** Người khác chỉ biết cá chết qua 2007. Nếu người đó không thấy người bắn trúng con cá trong 1 s trước, client vẽ một viên đạn giả bay tới (`CC/r048/gfBaseFish.ts:333-359`).
- Trúng mà không chết: client chỉ làm cá nháy đỏ 0,1 s; server không cần gửi gì cho đạn thường [suy ra].
- **Hiệu ứng theo `r = GoldReward / BulletMultiple`** (`gfEffectLayer.ts:270-290,404-407`; `F/r004/BigWinWheel1993.ts:36-50`):
  - số đồng xu: r < 10 ⇒ 1; < 80 ⇒ 3; < 150 ⇒ 5; < 300 ⇒ 6; còn lại 7;
  - r ≥ 80 ⇒ nổ lớn, rung màn, bánh "Thắng Lớn";
  - r ≥ 180 ⇒ "Thắng Cực Lớn"; r ≥ 301 ⇒ "Thắng Siêu Lớn".

## 8. Ví và tiền tệ

### 8.1 `2037 GAME_UPDATE_WALLET` (xuống, không đổi tiền tệ)
- `{staId, wl}`: số dư **tuyệt đối** của một ghế, áp cho mọi ghế, nên phát cả bàn được (`CC/r044/gfMainController.ts:410-412`; `CC/r054/gfPlayer.ts:242-247`).
- **Mô hình hiển thị** (`CC/r054/gfWallet.ts:31-67`, đã kiểm):
  - `_totalAmount` = số tuyệt đối gần nhất từ server;
  - thưởng đang bay tạm cộng vào phần chờ, rồi hiện dần khi đồng xu bay tới;
  - nhãn **không bao giờ vượt `_totalAmount`**;
  - "còn bắn được không" xét theo số đang hiện.
- ⇒ Hệ quả:
  - Không có 2037 sau phát bắn ⇒ nhãn không giảm, và phép xét "còn bắn được" dùng số cũ.
  - Không có 2037 sau tiền thắng ⇒ thưởng **không bao giờ hiện**.
  - Thứ tự đúng: **2007 trước, 2037 sau**. Gửi 2037 trước thì nhãn nhảy sớm, nhưng không bao giờ cộng hai lần, vì có trần.
- Số dư của mình chỉ đến qua 2037, 2002 và 2003. Thưởng ở 2007 và 2014 chỉ cập nhật ghế người khác.

### 8.2 Không đủ tiền
- Server gửi `2029 {code:205}` (hoặc `1002`/`2500`) ⇒ popup "Số dư trong ví không đủ, vui lòng nạp thêm."; OK gửi `2008` (`CC/r052/gfPopupPrompt.ts:188-200`; `LANG:98`).
- Phát bắn bị server từ chối **không được client rút lại**: đạn đã vẽ, vẫn có thể gửi 2007 ⇒ server bỏ qua 2007 của đạn không biết hoặc đã từ chối [suy ra].
- `MissingBullet`, `BulletCount` không chỗ nào đọc. `BulletRemain` chỉ dùng cho đạn kỹ năng. Client không có cơ chế hoàn tiền đạn thường.

### 8.3 Tiền tệ (`CC/r044/gfCurrencyCalculator.ts:28-43,97-141`)
- **Khoá tiền:** `Wallet`, `GoldReward`, `BulletMultiple`, `WinAmount`, `TotalReward`.
  - Chiều xuống, chia cho `CurrencyRatio`; `BulletMultiple` đổi theo chỉ số giữa `BetConfig` và `UserBetConfig`.
  - Chiều lên làm ngược lại; riêng 2007 chỉ đổi `Multiple`.
- **Không đổi** ở 1001, 1005, 2001, 1007, 2033, 1003, 2037. Đổi riêng ở 2002 và 1008/2036.
- **Đặt:** `toc: "VND"`, `cr: 1`, không gửi `ubc` ⇒ mọi phép đổi là đồng nhất. VND hiển thị `Math.floor` có dấu ",", không lẻ (`CC/r057/gfUtilities.ts:301-344`).
- 🔴 **Không bao giờ gửi `nil`** cho `wl`, `grw`, `wam`, `ttr`: `new Big(null)` ném lỗi và mất cả khung. Vắng khoá thì client coi là 0 (`CC/r044/gfBigModule.ts:54-62`).
- Mọi số tiền là **số nguyên ≤ 2^53 − 1**; nhãn hoạt hoạ chính xác tới ~9e11.

## 9. Cá đặc biệt và súng kỹ năng
Mọi mục ở đây là **tuỳ chọn**: phòng 1 bắn, bắt, cập nhật ví đầy đủ mà không cần mục nào. Gửi sai thì một số mục làm client hỏng (§16). Chi tiết từng dòng nằm ở báo cáo đọc; đây là phần server cần.

### 9.1 Mực Laser (27) → súng laser (`SkillID 1`)
- **Cấp súng:** 2007 bắt được cá 27 mang `sid: 1` ở **cấp trên cùng**. Client lấy `SkillID` của chính khung đó; `skInf` bị bỏ qua với cá 27 (`CC/r048/gfBaseFish.ts:176,181-206`).
- Súng hiện ra với đồng hồ **30 s**, hết giờ thì tự bắn (`CC/r049/gfLaserGun.ts:37,82-120`).
- **Lên `2014`** `{ag, lf: [FishID…] hoặc [-1], sid: 1}`:
  - danh sách cá **do client chọn**: cá có khung va chạm chồng lên tia (`CC/r054/gfLaserBox.ts:29-41`);
  - đi qua hàng đợi chờ pong (§2.4); không xét ví ⇒ phát laser miễn phí.
- **Xuống `2014`** `{sid:1, staId, ag, lf: [{fid, grw}], ttr, bmul, wl}`, phát cả bàn:
  - chủ súng: `addGoldReward(ttr)`; người khác: thấy súng rồi tia (`CC/r049/gfGunSkillController.ts:226-253`);
  - **luôn phải trả lời**, kể cả `lf` rỗng, nếu không súng khoá mãi (`CC/r049/gfOneShotGunSkill.ts:43`).
- Nối lại khi đang giữ laser: phần tử người chơi mang `skInf: {sid:1, br:1, bmul}` [suy ra].

### 9.2 Cá Bom (43)
- 2007 bắt được cá 43 chỉ hiện nổ, rung, âm thanh; thưởng của chính con 43 nằm trong `grw` như mọi cá (`CC/r054/gfEffectLayer.ts:128-153`).
- **Danh sách cá chết do server chọn và đẩy** bằng `2014 {sid:5, staId, lf:[{fid, grw}], ttr, bmul, wl}`. Client không có lệnh gửi cho bom (`CC/r044/gfMainController.ts:354-362`; `gfEffectLayer.ts:155-174`).

### 9.3 Vua Cá 911 và lính 11
- 911 là cá 2006 thường có `po`/`lvl`. **Xếp sau** các con lính 11 của nó trong cùng mảng 2006, vì lúc tạo nó chỉ bật hiệu ứng cho lính đã có (`F/r008/LeaderFish1993.ts:82-88,136-139`).
- Client không có đội hình: server cho mỗi lính một đường riêng [suy ra].
- Mỗi phát trúng có thể tăng `PayOut` qua `2055` (§5.5), tối đa x268.
- Bắt 911 ⇒ 2007 mang `lf` gồm các lính chết theo (`F/r002/FishManager1993.ts:106-121`).

### 9.4 Cá Đầu Đàn (90, 91, 92, 96, 910) và âm dương
Xuất hiện trong đàn kiểu 4 (§5.4). Bắt đầu đàn ⇒ 2007 mang `lf` cá theo của nó, chúng chết theo với hiệu ứng xoáy (`F/r008/VortexFish1993.ts:28-69`; `F/r004/EffectLayer1993.ts:162-199`).

### 9.5 Hàn Băng (đóng băng)
- **Lượt dùng** là vật phẩm `{id:1, am}` (`F/r013/FreezeConfig1993.ts:24-46`):
  - lúc vào: `lItm` cấp trên cùng của 2001;
  - cập nhật: `2030 {lItm:[{id:1, am}]}`;
  - rơi từ cá: `lItm` của 2007; `am` là **tổng mới**, không phải số cộng thêm.
- `2045`:
  - lên: nội dung rỗng;
  - xuống: `{staId}` bật súng băng 10 s; client không tự trừ lượt ⇒ server đẩy 2030.
- `2046 {staId}`: tắt.
- `2047 {fishId, fkd}`: làm chậm một con (§5.5).
- Nút khoá trong lúc có đàn diễu hành.

### 9.6 Không có trong game này
- Khoan (46/47), Bão Lửa (49), BOOM (3), Mini boss (33), Tôm Hùm (34), Đèn Lồng (36), Cua Vua (50), máu boss (2015/2018/2020): không có tài nguyên, không có handler.
- Súng khuyến mãi 99 (`promf`, `rkProm`, 2100/2101), săn nhanh 2200, sự kiện (1010/2053/2054, `evi`), chat 2027, cài đặt "bot" 2048–2050 (mã chết): client chạy bình thường khi server không bao giờ gửi chúng.

## 10. Phòng Rồng (KindID 3)
Các handler chỉ sống khi cảnh phòng 3 đã nạp (`CC/r045/gfBossLoader.ts:25-49`).

### 10.1 Các khung (đọc lại ở bước H3, 2026-11-07)
- **`2044`**: nội dung không đọc; băng cảnh báo 2 s và khay ngọc của các ghế có người (`CC/r043/gfDragonNetworkController.ts:37,47-49`;
  `gfDragonWarning.ts:34-47`; `gfDragonEffectLayer.ts:158-164`). Tạo rồng cũng hiện khay (`:267-273`) ⇒ không gì phụ thuộc 2044.
- **Rồng xuất hiện:** cá kind 32 qua 2006 hoặc `RoomData`; client đọc `fid`, `fkd`, `bt`, `isL` (`CC/r045/gfBossBase.ts:31-37`;
  `CC/r043/gfDragon.ts:57-75`), **không đọc** `pos`/`tf`/`etf` (boss đi đường `createBoss` riêng: `CC/r044/gfFishManager.ts:172`).
  - `isL` đúng ⇒ hoạt cảnh vào từ phải (`Swim_In_R`), sai ⇒ từ trái (`gfDragon.ts:58`); không gì khác đọc nó.
  - Sống 42 s từ `bt`: 6 s vào, 30 s lượn, 6 s ra (`:28-32,68-91`); bỏ qua đóng băng; chỉ trúng được khi trên màn (`:103-110,155-157`).
  - 🔴 **Không có 2043 thì rồng không bao giờ bị xoá**; 2042/2043 sau đó tìm con rồng **đầu tiên** (cũ) ⇒ rồng mới không kết thúc được
    (`CC/r045/gfBossController.ts:98-103`). Chỉ 2002 dọn được (`:35,63-69`).
  - Phát trúng rồng không trả 2007 mang `fid` của rồng (sẽ giết nó trên màn).
- **`2042`:** nội dung là **mảng** `[{staId, dgbtyp}]`, `dgbtyp` = **tổng mới** số ngọc của ghế (0..7); ngọc bay từ đầu rồng tới
  khay cho các chỉ số hiện có..`dgbtyp`−1 (`CC/r043/gfDragonEffectLayer.ts:166-183`). Không mang tiền.
  - 🔴 **Ném lỗi** khi client không có boss kind 32 (trước 2006, ngay sau 2043 `w:false`, hoặc ~1,55 s sau `w:true`: `:168-169`),
    khi nội dung không phải mảng, hoặc `staId` ngoài 0..3 (`CC/r054/gfPlayerLayer.ts:140-145`).
- **`2043`** `{w, staId?, r:[{staId, wam, dgbtyp}]}` (`gfDragonEffectLayer.ts:192-205`):
  - `w:true`: rồng nổ, `staId` là người trúng; hũ hiển thị = `wam` của mục người trúng (`:399-405`), qua cảnh cắt sau hiệu ứng sao.
  - `w:false`: rồng biến ngay; **bỏ `staId`** (đặt thì mục của chính mình không bao giờ hiện: `:256-263`).
  - Mục của chính ghế ⇒ `addGoldReward(wam)` (chờ), cộng vào hiển thị khi popup / bánh xe đóng (`:149-156`;
    `CC/r043/gfDragonWheel.ts:46-73`; `CC/r046/gfWheel.ts:198-205`). Ghế khác có ngọc ⇒ bánh xe với `wam` và số ngọc.
  - 🔴 **`r` luôn là mảng** (`[]` được): thiếu `r` khi `w:true` ⇒ ném lỗi (`:197`); thiếu khi `w:false` ⇒ dữ liệu cũ, lần rơi ngọc
    sau ném lỗi (`:185-190,256-258`). 🔴 **Mọi `staId` trong `r` và người trúng phải là ghế client đang có**: client đọc người chơi
    của từng mục không kiểm (`n.isMe`, `i.isActive()`: `:197-205,276-278,333-345`). `dgbtyp` trong `r` chỉ dùng khi người rời.
  - Rồng **không có** trên client (vào sau khi rồng đi) vẫn nhận được 2043 an toàn (boss `null` được kiểm).
- **`2033`** `{am}`: số hũ của phòng (không đổi tiền tệ); phòng 3 chỉ hoạt hoạ nhãn (`CC/r045/gfJackpotBossInfo.ts:62-64`).
- Phần tử người chơi trong 2002 (`lu`) và 2003 mang `dgbtyp`: dựng lại khay và ngọc của ghế, chỉ khi lúc đó có boss kind 32
  (`gfDragonEffectLayer.ts:101-116,133-147`); `rd` được xử lý trước `lu` (`F/r002/MainController1993.ts:103-115`).

### 10.2 Luật ghi trên màn
"Thu đủ 7 viên ngọc rồng để nhận hũ"; "đạn cao hơn, tỉ lệ rơi ngọc cao hơn" (`LANG` `dragonTip1`, `dragonTip3`). `jpif`
(khoá thành `JackpotInfo`, `CC/r056/gfNetworkKeyMap.ts:95,208`) đọc ở 1001, 1005, 2001 nếu là mảng khác rỗng
(`CC/r044/gfDataStore.ts:317-321`): 6 nhãn text1..text6 của trang "Hũ Rồng" (`F/r002/ValuePageInfo1993.ts:26-31`), cạnh các dòng 1–6
viên của `Info_HuRong.png`; 7 viên là hũ. Mặc định `[]` ⇒ nhãn NaN. Luật thật của server: `THIET-KE-BAN-CA.md` §10.1.

## 11. Phòng Thiềm Thừ (KindID 4)
- **Thiềm Thừ:** cá kind 64 qua 2006 hoặc `RoomData`, đọc `fid`, `fkd`, `bt`, `stt` 0..7 (`F/r001/GoldenFrog1993.ts:142-213`);
  không đọc `pos`; ngồi giữa màn. **Client không tự tạo** cóc. `stt 0` trong 4 s đầu từ `bt` ⇒ hoạt cảnh xuất hiện, mọi cá bỏ chạy, cóc
  chưa trúng được tới khi xong.
- **Trạng thái hình (`stt`):** ≥1 giáp 1 nứt · ≥2 giáp 1 vỡ · ≥3 giận · ≥4 mất giáp 2 · ≥5 đau, giáp 3/4 nứt · ≥6 giáp 3/4 vỡ · 7 chỉ
  hào quang. Chỉ bước của **trạng thái mới** chạy khi `stt` đổi (`GoldenFrog1993.ts:221-331`) ⇒ máy chủ đi qua từng trạng thái.
- **`2042`** là **đối tượng** `{staId, stt, iid, grw, bmul, lf?}`; bỏ qua nếu không có cóc (`F/r001/EffectGoldenFrog1993.ts:97-108`).
  - →2: gầm rú, cá trong `lf` chết (`changeToState2` ⇒ `KILL_LIST_FISH_EFFECT`); →4 và →6: rơi vật phẩm trừ khi `iid` là 1.
  - `iid` 1 = xu, rơi từ thân, ở mọi trạng thái; `iid` 2/3/4 = một mảnh giáp (popup hũ `giap1/2/3.png`); `iid` 0 hoặc thiếu = 5 mảnh
    chia `grw` (`EffectGoldenFrog1993.ts:119-160`; `F/r001/ItemFrog1993.ts:141-143`). `staId:-1` ⇒ vật phẩm vỡ, không thưởng. →2 cần
    `staId` 0..3 (`F/r004/EffectLayer1993.ts:140-146`). `bmul` đặt số xu và ngưỡng thắng lớn.
  - 🔴 **SỬA (bản trước ghi "luôn gửi `lf`" là sai):** thiếu `lf` ⇒ `grw` vào phần chờ ngay, vào hiển thị khi vật phẩm đáp
    (`ItemFrog1993.ts:130-137`; `onFrogItemDropped`: `isMe && !ListFish`); có `lf` (kể cả `[]`) ⇒ `grw` chỉ được cộng trên đường →2
    (`CC/r054/gfEffectLayer.ts:155-174`). Vậy **chỉ gửi `lf:[{fid, grw}]` ở 2042 chuyển sang `stt` 2**, `grw` = tổng thưởng các cá, `iid`
    khác 1; các 2042 khác **bỏ `lf`**. 2042 nào trả thưởng cũng phải rơi một vật phẩm.
- **`2043`** `{w, r:{staId, wam, iids:[{iid, grw}], skInf:{sid, br, bmul, ttl}}}`, `r` là **đối tượng** (`EffectGoldenFrog1993.ts:290-324`;
  `F/r001/PearlFrog1993.ts:45-84`):
  - `w:true`: cóc chết, ngọc trai rơi lúc 4,47 s bay tới súng người trúng, súng cóc hiện. Người trúng thấy popup với `wam` (đã gồm
    vật phẩm `iids`), không tự đóng; đóng thì gửi **`2057`** lên. Người khác thấy bánh xe với `wam` ở ghế người trúng. `wam` vào phần
    chờ lúc 2043, vào hiển thị khi popup đóng.
  - 🔴 Bắt buộc khi `w:true`: có `r` (thiếu ⇒ ngọc trai ném lỗi); có `r.skInf` (thiếu ⇒ `CC/r049/gfGunSkillController.ts:197-201` ném
    lỗi); `r.skInf` là **đối tượng** (mảng ⇒ im lặng không có súng); `sid:64` là số; `br > 0` (không thì súng khoá ngay,
    `F/r005/FrogGun1993.ts:198-200`). `iid` ngoài 2/3/4 ném lỗi khi ≥ 2 vật phẩm và người chơi bỏ qua popup
    (`F/r001/GoldenFrogJackpotPopup1993.ts:294-303`): gửi tối đa 3 vật phẩm; `iids: []` an toàn.
  - `w:false`: cóc bỏ đi; bỏ `r`.
- **`2057`** lên, nội dung nil, sau khi popup đóng (`F/r002/NetworkParser1993.ts:37-40`) ⇒ trả `{sid:64, ttl}`, `ttl` là ms tuyệt đối của
  server; đếm ngược `min(300, ⌊(ttl−now)/1000⌋)` (`FrogGun1993.ts:88-131`); thiếu `ttl` thì không đếm, không bao giờ gửi 2056.
- **`2056`** lên, nội dung nil, khi đếm về 0 (`FrogGun1993.ts:115-119`) ⇒ trả `{staId, grw}`: ẩn súng cóc của ghế đó; `grw` chỉ vào phần
  chờ, không bao giờ hiện (`F/r005/GunSkillController1993.ts:164-183`) ⇒ gửi `grw:0`.
- **Đạn súng cóc:**
  - 2005 lên `{bmul (mức đang chọn), bid, ag, staId, isMe, lfid, fty, sid:64}`, không qua kiểm ví (`F/r007/GameLayer1993.ts:34-41`);
    2007 lên `{fid, mult, bid, fty, sid:64}`; 2005 xuống cho người khác cần `sid:64` (`F/r005/PlayerLayer1993.ts:47-50`).
  - Client không tự đếm đạn: số chỉ đến từ `skInf` trong 2007 xuống (đối tượng hoặc mảng), áp dụng cả khi `fid` là 0: `br > 0` đặt số,
    `br` 0/thiếu trừ 1, ≤ 0 ẩn súng (`GunSkillController1993.ts:123-163`).
  - 2007 xuống: `grw` **đã gồm** hệ số; `mulier` ∈ {1, 2, 5, 8, 16, 32, 88} (chỉ những số có hình: `F/r008/CoinLabelFrogGun1993.ts:24,60-79`).
  - 🔴 2007 có `skInf` súng cóc và `grw > 0` gọi hoạt hoạ trên nhãn xu chỉ bản súng cóc có (`EffectLayer1993.ts:60-77`;
    `F/r002/PoolManager1993.ts:102-107`): ném lỗi ở người bắn khi thiếu/0 `mulier`, và ở **mọi client khác** ⇒ `skInf` và `mulier` **chỉ
    trong bản gửi người bắn** [suy ra]. `mulier > 1` ở phòng 1 hoặc 3 ném lỗi cho cá đầu đàn / xoáy / danh sách (`EffectLayer1993.ts:128-151`).
  - Súng hết khi hết giờ (→2056) hoặc khi đạn về 0; hết đạn thì client không gửi gì.
  - Phần tử người chơi đang giữ súng cóc: `skInf` phải là **mảng** `[{sid:64, br, bmul, ttl}]`; đối tượng ném lỗi
    (`GunSkillController1993.ts:50-53,77-80`).
- **`2033`** `{am}`: số hũ phòng 4; ghi luôn mục 1007 của phòng hiện tại (`F/r002/DataStore1993.ts:51-56`) ⇒ cần 1007 đã có mục `kind:4`.

## 12. Hũ và thông báo

### 12.1 Số hũ
Theo **loại phòng**, không theo mức cược (`1007`, `2033`). `listJackpotBet` chỉ là bộ lọc `betIDs` của REST lịch sử (`CC/r044/gfMainController.ts:262`).

### 12.2 Trúng hũ
Bàn nhận 2043 (§10, §11). Tiền của người trúng chỉ hiện qua **2037** (§8.1).

### 12.3 Thông báo `1008` (sảnh) / `2036` (phòng)
- Nội dung `{typ, data, env?}`. Client Bắn Cá **chỉ hiện `typ` 1 và 7** (`F/r009/NotifyController1993.ts:22-24`):
  - `typ: 1` ⇒ `data = [tên, 32|64, tiền]`. Thiếu 32/64 thì không hiện.
  - `typ: 7` ⇒ `data = [tên, tiền]` (sự kiện).
- Không hiện cho người có `Username === data[0]` (`CC/r044/gfNotifyController.ts:72-77`).
- `data[2]` được đổi tiền tệ rồi định dạng thành chuỗi (`CC/r056/gfNetworkParser.ts:125-136`).

## 13. REST
- **Lịch sử hũ:** `GET {API_URL}jackpothistory/fish/v2?serviceId=ktf_1993&from=<(trang−1)×5>&size=5&roomType=<3|4>&betIDs=<1001.bc nối bằng '-'>&c=VND`.
  - Không gửi header xác thực; mở popup thì client gọi **hai lần** (`F/r010/PopupJackpotHistory1993.ts:71-111`; `CC/r051/gfBaseHistory.ts:136-187`).
  - Trả JSON thường, không đổi tên khoá: `{data:[{time, dn, betAmt, jpAmt}], total, error?}`.
  - `time` là số ms hoặc chuỗi ISO; chuỗi số thì client ra Invalid Date.
  - Đường `/cc30/jackpothistory/rng` đang có là **đường khác**.
  - Server trộn thêm **lần nổ ảo** (chỉ hiển thị, `THIET-KE-BAN-CA.md` §12.3) vào trang theo giờ, cùng bốn trường; client không phân biệt.
- **Lịch sử sự kiện** `history/fish/1993-mid-autumn-2026`: chỉ gọi khi có sự kiện ⇒ không cần.

## 14. Mã lỗi (`1002`/`2029`/`2500` `{code, msg?, rcode?}`)
Chữ ở `LANG:87-115`, hành vi ở `CC/r052/gfPopupPrompt.ts:106-248`, `F/r011/PopupPrompt1993.ts:34-49`. Mặc định popup chỉ có OK, thêm đuôi "(Lỗi: n)".

| code | chữ | dùng khi |
|---|---|---|
| 103 | Không tìm thấy loại phòng | KindID lạ hoặc phòng chưa mở |
| 105 | Không thể kết nối tới máy chủ! | lỗi tạm của server |
| 106 | Số dư trong ví không đủ, vui lòng nạp thêm. | không đủ tiền vào phòng |
| 203 | Phòng đã đầy vui lòng quay lại sau! | hết ghế |
| 205 | Số dư trong ví không đủ, vui lòng nạp thêm. (popup trong phòng; OK ⇒ 2008) | không đủ tiền bắn |
| 207 | Bạn bị mời ra khỏi bàn do không có thao tác… | đá vì không thao tác (thường dùng 2019) |
| 300 | Thao tác không thành công. | lỗi chung |
| 503 | Hệ thống đang bảo trì, vui lòng quay lại sau. | công tắc đóng (tải lại sau 2 s) |

🔴 **Không bao giờ gửi:**
- 104, 206: ngoài iframe, popup "null" không nút, kẹt hẳn ⇒ dùng `3000 {code:1}`;
- 212: `undefined.replace` ném lỗi;
- 107, 210, 211, 303: không có chữ.

## 15. Id client không xử lý (server không cần gửi)
- Không handler nào: 2009, 2011 (bên gửi có nhưng không ai gọi), 2012, 2013, 2015–2018, 2020, 2021, 2023–2025, 2034, 1012, 1070, 1071, 2051, 2070, 2071, 2027.
- Chỉ ghi log: 2035.
- Mã chết: 2048–2050.
- Lên mà không cần trả lời: 2052, 2800, 2038 (trả bằng 2002).

## 16. Bẫy làm client hỏng (bắt buộc giữ)
1. Khung nhị phân; `requestId` nguyên; `content` là map; không ext type; không khung `nil`; không `cpm`/`pek`.
2. Trả lại đúng subprotocol; token game hợp lệ subprotocol và sống qua nối lại.
3. Trả 3999 trong 3 s.
4. 1001: `nn` là chuỗi, `wl` là số, `toc` VND; 1007 là mảng có `kind` 3 và 4 trước mọi lần vào phòng.
5. 2001 có `staId` và `bc` (≤ 10 mức, tăng dần, cùng độ dài ở mọi phòng); không `iInf`.
6. Tiền không bao giờ `nil`; số nguyên ≤ 2^53−1.
7. 2006 mỗi con 2–4 điểm, `fkd` là số, `fid` ≥ 1; `SceneKind` có trong `RoomData`, 2022, 2028.
8. 2007 có thưởng thì có `staId`; Cá Đầu Đàn và Vua Cá thì có `lf` là mảng; `mulier > 1` chỉ ở phòng 4.
9. Phát trúng boss trả `fid: 0`; 2042 rồng chỉ khi rồng còn sống; 2032 chỉ khi đàn kiểu 4 đang chạy.
10. Không `extraBullet`; không cấp 99 qua `skInf` của 2007 với `isa: true` (thiếu prefab).
11. Đá client bằng 3000 hoặc 2019, không chỉ đóng socket; không mã 104/206/212/107.
12. Gửi 2008 cho chính người rời; gửi 2037 sau mỗi lần đổi tiền của ghế.

## 17. Câu hỏi mở (mã client không trả lời được)
1. Server gốc trả 2007 `fid:0` cho mọi phát không bắt, hay chỉ cho đạn kỹ năng? Client chịu cả hai.
2. Nhịp gửi 2037 của server gốc: mỗi phát, theo lô, hay chỉ khi đổi?
3. Hoàn tiền đạn bị bỏ (2002, rời phòng, mất mạng) và thời gian đá vì không thao tác: là quyết định của server.
4. Danh sách mức cược mỗi phòng, `fs`, `tgt`: không có trong client.
5. Nhịp thả cá, tỉ lệ loại cá, cách sinh đường, luật đổi `SceneKind`, độ dài và lịch đàn diễu hành: không có trong client.
6. Luật tăng `PayOut` của Vua Cá và ngưỡng cấp; hệ số của Mực Laser 27 và Cá Bom 43.
7. Luật rơi ngọc rồng, nghĩa 6 giá trị `jpif`, thưởng mỗi số viên; luật trạng thái và vật phẩm của Thiềm Thừ.
8. Server gốc gửi `buildTick` trong 2022 không (bỏ thì an toàn hơn, §5.4).
9. Sau câu trả lời 2200 (săn nhanh) server làm gì; cách `isUserInGame` đưa người về ghế cũ.
10. Ý nghĩa gốc của `betIDs` (mặc định `"50-60-70-80-90-a0-b0"` trông như mã hex).
