# Hợp đồng dây — Bắn Cá đời B (bản `HaiThan`, mã chuẩn 2400, bundle `ktek_fish_1999`)

Ngày: 2026-12-14 · Trạng thái: 🟢 HIỆN HÀNH (bước B0 của plan Bắn Cá đời B, lead cổng duyệt 14/12) — chỉ ghi phần **khác** hợp đồng
Sunwin [`../../HOP-DONG-BAN-CA.md`](../../HOP-DONG-BAN-CA.md) (gọi tắt **HĐ**). Mục nào không nhắc ở đây thì giống HĐ.

**Nguồn:**
- Client Go88 `H:\out\go88_moi_PROJECT` (chỉ đọc). Bundle cá của Hitclub (`H:\out\hitclub_PROJECT`) **trùng byte**: 1195 tệp ngoài
  `.meta`, băm danh sách sha256 `b4e023d385038224…` ở cả hai (đo 14/12) ⇒ một hợp đồng cho cả hai cổng.
- Hai lượt đọc song song (thế giới cá; sảnh, bàn, hũ, REST, mã lỗi). Người lập tự mở lại các dòng quyết định:
  - `F9/T337/FishManager1999.js:14-18`, `G/T235/gfBaseFish.js:123`, `G/T224/gfFishManager.js:161`, `F9/T342/gfDragon.js:14-17, 87`;
  - `F9/T334/PopupAutoBotSetting1999.js:396-414`, `F9/T229/gfWaitingLayer.js:34-66`;
  - `F9/T217/gfMainController.js:243, 283-296, 341-349, 755-764`;
  - phía server `backend/src/Platform.GameHost/Games/BanCa/BanCaDeskSocket.cs:50-65`.
- Mọi dẫn chứng của mục 1–12 được soát lại một lượt riêng (14/12); năm chỗ sai đã sửa (subprotocol, `iInf`, chiều của `mnbi`,
  cách cắt `dn`, nút phòng 4).
- Bảng hệ số ↔ kind đo bằng cách đọc JSON của cảnh nạp (mục 4.1).
- **[ĐỌC]** đọc nguyên văn · **[ĐO]** đếm/đọc dữ liệu · **[SUY]** suy ra, chưa chạy thật.

| Ký hiệu | Đường dẫn (dưới `assets/` của client) |
|---|---|
| `F9/` | `subgames/ktek_fish_1999/scripts/` (bản 1999 + bản sao các lớp `gf*`) |
| `G/` | `scripts/` (khung chung) |
| `SG/` | `subgames/ktek_fish_1999/` |
| `LD` · `LB` | `SG/KtekGames/cc-release-fish/cc-fish1-new-1999/ktf1999Loading.fire` · `…/ktf1999Lobby.fire` |
| `LANG` | `SG/_frompack/LangVi1999_9794497b.json` (bản tiếng Việt được nạp, `LD:21446-21447`) |
| `P/` | `SG/_frompack/` |

Mục lục: 0 Quyết định đã chốt · 1 Kết nối · 2 Sảnh · 3 Bàn · 4 Thế giới cá · 5 Cá đặc biệt và Rồng · 6 Hũ và thông báo · 7 REST ·
8 Mã lỗi · 9 Lệnh lên khác · 10 Bẫy làm client hỏng · 11 Đợt này không làm · 12 Chưa xác định

## 0. Quyết định đã chốt (lead cổng 14/12; lead chung xác nhận mã 2400)

- Mã chuẩn **2400** = 2000 + 400 ([`../README.md`](../README.md) §5): bản 1999 khác máy với bản `ThiemThu` (400) ở danh mục, tốc độ,
  đàn, số mức đạn và phòng 4.
- **Mỗi cổng phục vụ MỘT bản** (lead cổng duyệt phương án A của plan B4, 15/12; `IBanCaDialect`): host Go88/Hitclub phục vụ 2400,
  host Sunwin 400. 1031 trên host đời B phải mang `gmId` `"1999"` (mục 1.2); không có hoặc khác ⇒ `3000 {code:2}` rồi đóng (Q2 của
  lead). Sunwin không đọc `gmId`. Bản phải đang mở trên stack đó, không thì trả như game đóng (`1002 {code:503}`).
- Tên bản `HaiThan` lấy theo mini boss "Trấn Hải Thần" (cá trận riêng của bản 1999, mục 4.5), không theo tên phòng.
- Phòng 1, 3 và 4 mở. **Phòng 4 ("Đón Lộc Thần Tiền", Thần Tài vàng 79 / bạc 39) mở từ bước P4c** (plan P4, lead cổng duyệt 15/12):
  luật P4a, tiền và DB P4b, dây P4c (mục 2.1, 2.2, 5, 6, 7). Trước P4c phòng 4 trả `1002 {code:103}` (mục 8.1). Tên ba chế độ: `LANG:25-29` (`txtGameMode`: "Khám Phá Đại Dương.", "Săn Hũ Rồng Thần.",
  "Đón Lộc Thần Tiền"); ảnh hũ phòng 4 ghi "Fortune Caishen Room" (`SG/Sprites/1999_info_huvang.png`).
- Bảy mức đạn mỗi phòng = bảy mức đầu của Sunwin (phòng 1: 100 … 10 000; phòng 3: 1 000 … 100 000), cùng số mức mọi phòng, RTP 96 %.
  Ảnh không ghi mức ⇒ lead chốt 14/12; client có đúng 7 ảnh súng (`gun1..gun7`), `GunValue` không cắt (mục 3.1). Đã xem mọi ảnh luật
  trong `SG/Sprites/` (`Info_HeSoCa`, `Info_KyNang`, `Info_TinhNangDacBiet_x28`, `Info_HuRong1/2`, `Info_TranHaiThan_1/2`,
  `1999_info_huvang`, `1999_info_hubac`): không ảnh nào in mức đạn.
- Mini boss + hộ vệ và cá may mắn: luật có trong ảnh ⇒ bắt buộc (chủ chốt 14/12), làm ở bước B3b sau B3, trước phòng 4 (mục 11).
- 🔴 **Điều kiện mở 2400 trên một cổng** (lead cổng 15/12): bản client phát hành của cổng đó có vá D-CAM (mục 3.3) và `IPMaster1`
  (mục 1.1), và `e2e/genb-local.mjs` pha `fish` với `E2E_FISH_RELEASED=1` PASS trên đúng bản đó (mục 7.1). Cờ này làm hai việc:
  - không phủ `/app-config.json`; D-IPM đỏ nếu bản phát hành không ghi `"IPMaster1": "/ws/banca"`;
  - không gán camera cho bộ nghe; D-CAM đỏ nếu bộ nghe của bản build không tự ngắm được một lần chạm (mục 3.3).

## 1. Kết nối

### 1.1 Địa chỉ socket sảnh
`IPMaster = getConfig()["IPMaster1"]` (`F9/T217/gfMainController.js:91`; tên khoá `G/T231/gfBaseConfig.js:25`). HĐ: `IPMaster88`.
- Vá client V17: giá trị bắt đầu bằng "/" thì nối `wss://` (hoặc `ws://`) + host của trang ([`VA-CLIENT.md`](VA-CLIENT.md) V17; có trong
  bản Hitclub phát hành 14/12, Go88 chờ lần build sau).
- Cổng ghi `"IPMaster1": "/ws/banca"` vào `/app-config.json` (bước B5, qua làn Client).
- Cửa cổng (B5.1): khối `@genbFish` của `deploy/portal/Caddyfile` đưa `/ws/banca` (sảnh, và bàn theo `url` của 1006) cùng REST §7 tới
  game host đang chạy, cài đặt socket như `@genbSockets`, Host giữ nguyên (game host viết `url` của 1006 từ Host). Bài
  `DeployConsistencyTests` đọc hai đường từ mã (`BanCaWire.Path`, `BanCaHaiThanWire.JackpotHistoryPath`) và kiểm không khối nào viết
  trước nó bắt được hai đường này.

### 1.2 `1031` (lên)
`{promC, lang, gmId:"1999"}` [ĐỌC]:
- dựng ở `onLoginLobbyFurther` (`F9/T217/gfMainController.js:286-296`); mọi lần nối sảnh và nối lại đều đi qua đây (`:243`, `:283`);
  điều kiện `HasCode` luôn đúng (`F9/T336/Config1999.js:31` `"|1"`);
- `gmId` là khoá rút gọn của `GameId` (`F9/T236/gfNetworkParser.js:69`), giá trị `F9/T336/Config1999.js:27`;
- `lang` mặc định `defaultLanguage` = `"vi"` (`F9/T225/gfLoadingScene.js:109-110`; `G/T231/gfBaseConfig.js:342`).

Sunwin không bao giờ gửi `GameId`: `{PromotionCode, Language}` (Client `cc-common/_restored_scripts/r044/gfMainController.ts:232-243`;
nhánh `IsNewLogin` `:568-585` cũng không có) — vì thế host Sunwin không đọc `gmId` (mục 0).

### 1.3 Subprotocol
Sảnh: `token|5|1|1|1` trên web, như Sunwin: `appConfig` đóng gói có `IS_PRODUCTION: true` (`G/T583/appConfig.js:14`) ⇒ phiên bản lấy
`ProductVersion` "|5" (`F9/T336/Config1999.js:29`; chọn ở `F9/T217/gfMainController.js:95-100`); "|10" chỉ khi không phải production.
Server lấy phần trước dấu `|` đầu tiên như HĐ §2.3. Bàn: vé thô, như HĐ.

`token` của sảnh là `USER_TOKEN` mà sảnh chính ghi từ `token` của đăng nhập, tức chữ ký socket `sg_…`
([`HOP-DONG-DANG-NHAP.md`](HOP-DONG-DANG-NHAP.md) mục khoá `token`; `backend/src/Platform.Api/Dialects/SimmsJson/SimmsJsonWireModels.cs:41, 47`),
không phải token truy cập `at_…` của Sunwin. Server (B4.1): host đời B kiểm bằng `AuthenticateSocketAsync` qua
`IBanCaDialect.AdmitLobbyAsync`; `at_…`, hoặc `sg_…` không ứng với phiên nào ⇒ `3000 {code:2}` rồi đóng.

### 1.4 Mã hoá: chỉ MessagePack
- Lên: `f.encode` (`F9/T236/gfNetworkParser.js:602`), với `f` = msgpack-lite (`:246`). Xuống: `f.decode` (`:606-608`) trên socket
  `binaryType = "arraybuffer"` (`:299`).
- `JSON.parse` (`:435`) chỉ nằm trong nhánh mã hoá: giá trị giải ra không phải object (`_onCheckMessageEncrypted`, `:469-472`) ⇒ XOR
  theo khoá băm từ `cpm`/`pek` của 2001 (`:418-448`, `:450-477`). Server không gửi `cpm`/`pek` (như HĐ §2.6) ⇒ mọi khung là map
  MessagePack thường.
- Bundle không có chế độ JSON ⇒ quy tắc "mỗi loại khung đi thật ở cả MessagePack và JSON" (`CLAUDE.md` §4) áp cho cá thành "mọi khung
  đi thật bằng MessagePack" (lead cổng, ĐK 2 của plan B4, 15/12). Các bài socket đời B (`BanCaGatewayTests.Versions.cs`) đều đi MessagePack.

## 2. Sảnh

### 2.1 `1001` (xuống) — khác HĐ §3.2
| Khoá | 1999 dùng | Nguồn |
|---|---|---|
| `bc` | **chỉ** để dựng `betIds` của REST hũ: `listJackpotBet = values(bc).join("-")`; mức súng không lấy từ đây | `F9/T217/gfMainController.js:310-312` |
| `jpifn` | mới: `{79: trần, 39: trần}` của hũ Thần (phòng 4); mặc định 8e7 / 1e7 | `F9/T337/NetworkParser1999.js:14-22`; `F9/T336/DataStore1999.js:37-40, 73-82` |
| `av` | tra `avatarAtlas.getSpriteFrame(av)`, không thấy thì `"Avatar0"` ⇒ phải là **chuỗi** `"Avatar0"`…`"Avatar59"` [SUY: số nguyên như HĐ luôn ra Avatar0] | `F9/T225/gfLobbyLayer.js:177-190`; `SG/_atlas/avarta.plist.meta` |
| `promf` | popup tặng đạn khuyến mãi — không gửi | `F9/T227/gfPopupPromotion.js:39-63` |

Server (B4.3, Q3 của lead): `av` = `"Avatar" + (n − 1)`, với n = `AvatarNames.IdFor(playerId, avatarId)` — avatar người chơi đã chọn
(1..60), không chọn thì mặc định theo id, trải cả 60 khung (`|id % 60| + 1`; tới lượt 43 còn là `% 20`, danh mục 20 ảnh của Sunwin).
Chọn trong 1..20 thì cùng chỉ số với `avatar_NN` của dây cũ (`backend/src/Platform.Core/Identity/AvatarUrls.cs:30`). n ngoài 1..60 ⇒
`"Avatar0"` (`backend/src/Platform.Protocol/BanCa/HaiThan/BanCaHaiThanFrames.cs:23`); qua `IdFor` thì n luôn trong 1..60. Atlas có đúng 60 khung
`Avatar0`…`Avatar59` [ĐO 15/12: đếm tên khung trong `SG/_atlas/avarta.plist`]. Ghế trong bàn đọc `Avatar` y như sảnh
(`F9/T221/gfPlayer.js:134-140`) ⇒ cùng công thức ở bước B4.4.

Server (P4c): `jpifn` = `{"79": full_at Vàng, "39": full_at Bạc}` đọc từ hai dòng hũ của phòng Thần (`ReadPotsAsync`; mục 6), viết vào
1001, 1005 và 2001 (`IBanCaWire.WithGodCeilings`). Thiếu trần của một trong hai dòng ⇒ không gửi `jpifn`: client đọc cả hai khoá không
kiểm một khi có khoá (`F9/T336/DataStore1999.js:73-82`), nên gửi nửa vời là `undefined`; không gửi thì client giữ mặc định. Bản 400 không
có khoá này.

Server (B4.4): `av` của ghế trong `lu` của 2002 và trong 2003 đi qua cùng `IBanCaWire.AvatarOf`. Avatar đã chọn được đọc cùng ghế:
`BanCaSeatRow.AvatarId` lấy từ `identity.player.avatar_id` ở `ReadSeatsAsync`. Khách (người chơi ảo của đám đông) không chọn avatar,
nên `av` của khách lấy theo id tên. Host Sunwin giữ `avatar_NN` theo id như cũ.

### 2.2 `1007` (xuống) và `2033` (xuống, trong phòng)
**Một đối tượng `{am}`**, không phải mảng `[{kind, am}]` của HĐ §3.3: handler ép `KindID = 32` rồi đọc `amount`
(`F9/T337/MainController1999.js:34-38`; `F9/T336/DataStore1999.js:42-46`); đăng ký cho cả 1007 và 2033 (`F9/T217/gfMainController.js:161,
170`). Không qua quy đổi tiền tệ (`F9/T337/NetworkParser1999.js:41-44`). Gửi mảng ⇒ `amount` undefined ⇒ giữ giá trị cũ
(`jackpotValue[e] = i || jackpotValue[e]`, `F9/T336/DataStore1999.js:45`) ⇒ nhãn hũ Rồng không bao giờ chạy.
Server (B4.3): 1007 = `BanCaHaiThanFrames.LobbyJackpot`, `{am}` của hũ Rồng (mầm 2400 lấy từ dòng `game.banca_jackpot` của bản); 2033
vẫn là `BanCaFrames.RoomJackpot`, cùng hình ở hai bản.

`1012` (sảnh) / `2034` (phòng 4) `{kind: 79|39, am}` là hũ Thần: **mỗi hũ một khung, mỗi khung một đối tượng**, không phải mảng
(`F9/T337/NetworkParser1999.js:25-26`; như 1007, handler đọc `kind` và `amount` của một đối tượng). Server (P4c):
- `BanCaJackpots` đọc hai hũ Thần cùng lượt với hũ Rồng (`ReadGodJackpotsAsync`), chỉ khi bản có phòng Thần (`BanCaRules.RoomOf(Gods)`).
- Sảnh: lúc đăng nhập `1001` (có `jpifn`) ⇒ `1012` Vàng ⇒ `1012` Bạc ⇒ `1007`; sau đó gửi `1012` khi hũ Thần đổi, `1007` khi hũ Rồng đổi.
  - Socket sảnh nghe tin hũ ngay từ lúc mở (`BanCaLobby.Jackpots`, có từ B4.3, chung với 400), nên tin hũ có thể tới **trước** `1001`.
    Đo ở e2e `fish4` của Hitclub, 15/12: `1012` Vàng, `1012` Bạc, `1007`, rồi mới tới câu trả lời `1031`.
  - Client không hỏng: handler chỉ lưu số rồi phát sự kiện (`F9/T337/MainController1999.js:24, 30-33`;
    `F9/T336/DataStore1999.js:42-46`), và câu trả lời `1031` gửi lại đủ các hũ. Trong mỗi lô tin, `1012` vẫn đi trước `1007`.
- Phòng 4: `2034` Vàng rồi Bạc ngay khi vào bàn và mỗi khi hai hũ đổi. **Không bao giờ có 2033 ở phòng 4** (phòng 4 không có hũ Rồng);
  phòng 3 không có 2034.

**Ô ngoài sảnh** (`ktf_1999`, cả hai cổng) không đọc các khung trên: nó đọc một khoá, `TPDD1999_JP_GRAND`
(`T588/JackpotConfigManager.ts:146-149`), trong ô `JsKt` của khung 10000 trên socket mini. Máy chủ gửi **hũ lớn nhất trong ba hũ** của 2400
(`BanCaJackpotReader.ReadIconPoolAsync`, như ô của Sunwin: chủ dự án chốt 2026-11-08) khi công tắc mở. Trước 29/12 không gửi nên ô hiện số
viết sẵn của client, "55,000,000". Chốt: `SocketGatewayTests.A_generation_b_lobby_tells_plinko_s_three_pools_and_the_fish_s_largest_…`.

### 2.3 `1006` (lên / xuống) và ba nút phòng
- Lên: `{kind:"1"|"3"|"4"}` chuỗi (`F9/T336/Config1999.js:70-74`; `F9/T225/gfLobbyLayer.js:153-166`).
- Nút (`LB`): `BtnNormal` (`:324`, `onRoomNormalClick` `:1421`) và `BtnVip` (`:418`, `onRoomVipClick` `:1473`) lấy số phòng từ
  `RoomKind` trong handler; nút phòng 4 là nút con `BtnGoldenRoom` (`:674`) của `btnGodRoom` (`:579`), `onRoomClick` với
  `customEventData` "4" (`:1574-1575`). Không nút nào bị tắt. Phòng 1 và 3 bật màn chờ 30 s (`F9/T225/gfLobbyLayer.js:123-152`;
  `G/T231/gfBaseConfig.js:251`); **phòng 4 không bật màn chờ** (mục 8.1).
- Xuống: `{url, tok, kind}` như HĐ §3.4; **`kind` bắt buộc**: thành `currentRoom` rồi `toString()` để tra tên cảnh `Game1/3/4`
  (`F9/T217/gfMainController.js:341-349, 755-764`; `F9/T336/Config1999.js:33-39`) — thiếu là TypeError.

## 3. Bàn

### 3.1 `2001` (xuống)
- `bc` / `ubc` ⇒ `GunValue`, chép từng phần tử, **không bao giờ cắt ngắn** (`G/T217/gfDataStore.js:173-177`). Súng mức n dùng ảnh
  `"gun" + n` (`F9/T221/gfPlayer.js:192-202`); `listGunSprite` chỉ có 8 ảnh `gun1..gun7` và `gun9` (`LD:22335-22360`, gán ở
  `F9/T221/gfPlayerLayer.js:70`); `gun9` là súng laser (`G/T231/gfBaseConfig.js:89-91`). ⇒ **≤ 7 mức, cùng số mức mọi phòng**.
  `TotalGun = 7` (`G/T231/gfBaseConfig.js:54`) là hằng không ai đọc [ĐO: grep cả cây; số súng thật là `GunValue.length`,
  `G/T217/gfDataStore.js:195-197`].
- 🔴 **Không gửi `iInf`.** Client chép `iInf.lItm` thành mảng số theo chỉ số (`listItem[ID] = amount`, `G/T217/gfDataStore.js:150-151,
  168-171`), còn nút đóng băng tìm đối tượng (`listItem.find(e => e.ID === t)`, `:234-238`) ⇒ mảng có lỗ ⇒ `undefined.ID` ném TypeError
  ngay khi vào phòng (`UPDATE_LIST_ITEM`, `F9/T217/gfMainFSM.js:136` → `F9/T341/gfFreezeSkill.js:94`). Server gửi `lItm: []` thẳng trong
  2001, không bao giờ `iInf` (`backend/src/Platform.Protocol/BanCa/BanCaFrames.cs:262`) ⇒ không tìm thấy gì ⇒ nút tắt, không vỡ.

### 3.2 `2002` (xuống)
- `rkProm` bật nút "săn nhanh" (2200) — không gửi (mục 9).
- `skInf` (súng kỹ năng của ghế) khoá nút tự bắn (`F9/T338/Player1999.js:18-31`).
- `BulletMultiple` = 0 ⇒ client lấy lại mức cũ từ localStorage `betFish1999` (`F9/T221/gfPlayer.js:96`).
- `rd` khác HĐ §5.3: mục 4.4.

### 3.3 `2005` bắn (lên)
Như HĐ §6.1. `fty` ∈ {0, 1, 2, 3, 5} (bảng `FIRE_TYPE_MAPPING`, `F9/T224/gfAutoFireController.js:38-47`, ghi đè `FireType` của 2005 ở
`F9/T224/gfGameLayer.js:107, 125-133`); lúc tự bắn chạy, 2005 mang `fty` 0 (bật bot phát `IDLE_AUTO_FIRE`,
`F9/T334/PopupAutoBotSetting1999.js:205`).

🔴 **Lỗi client D-CAM: chạm màn hình không bắn được, ở mọi bản build đời B hiện có** [ĐO B5.2]
- Hiện tượng: mỗi lần chạm ném `TypeError: Cannot read properties of null (reading 'getScreenToWorldPoint')`, không gửi 2005 nào.
- Cơ chế:
  - Bộ nghe chạm lấy `this._camera = cc.Camera.main` ở `onEnable` (`F9/T224/gfTouchListener.js:43-44`), rồi dùng nó không kiểm ở
    `_updateTouchPos` (`:125-128`).
  - Nút `TouchListener` nằm trong `GameLayer` (`LD:1093`, `LD:692`) của nút bền `RoomCommonController` (`LD:520`;
    `F9/T217/gfCommonRoomController.js:19`).
  - `GameLayer` được bật ngay trong `onLoad` của cảnh bàn (`F9/T224/gfGameScene.js:10` → `F9/T217/gfCommonRoomController.js:36-38`).
- Vì sao engine 2.4.15 hỏng mà 2.1.3 không:
  - Engine 2.1.3 (bản gốc của client) gán `Camera.main` trong `__preload` của `cc.Canvas`, tức là trước mọi `onLoad`.
  - Engine 2.4.15 (mọi bản ta build: Hitclub a4589828e, 7c84fc633; Go88 b29a73f3, 6c6370ff7) chỉ gán `Camera.main` trong `onEnable`
    của camera. `onEnable` chạy sau mọi `onLoad` của cảnh. Lúc cảnh cũ bị huỷ, camera của nó cũng xoá `Camera.main` về null.
  - Đo trên trang sau khi vào bàn: `renderType` 1 (WebGL); `cc.Camera.main` = "Main Camera"; `_camera` của `TouchListener` = null.
- Sửa ở client: vá D-CAM ([`VA-CLIENT.md`](VA-CLIENT.md) mục D-CAM; Go88 `cdc3ceff2`, Hitclub `58165b1f8`). Bộ nghe lấy camera lúc
  dùng: `(this._camera || cc.Camera.main)` trong `_updateTouchPos`. `_camera` vẫn null, engine không vá. Server không làm gì được.
- e2e không có cờ phát hành làm thay bản vá trên trang: gán `cc.Camera.main` cho bộ nghe chưa có camera (`fishCameraGive` trong
  `e2e/genb-flow.mjs`), rồi mới chạm, để đo đường server. Bước bắn ghi rõ "client defect D-CAM".
- Với `E2E_FISH_RELEASED=1`, trang không gán gì. Bước "D-CAM" (`fishAim`):
  - gọi chính `_updateTouchPos` của từng bộ nghe trong bản build với tâm vùng nhìn thấy, như một lần chạm, mà không gán `_camera` hay
    `cc.Camera.main` trước; ghi `_camera` và `cc.Camera.main` lúc gọi;
  - đỏ nếu không tìm thấy bộ nghe nào, hoặc một bộ nghe ném lỗi. Bản chưa vá ném
    `TypeError: Cannot read properties of null (reading 'getScreenToWorldPoint')`;
  - không xét `_camera`: vá D-CAM để nó null, còn lúc kiểm thì `cc.Camera.main` đã có ở cả bản vá lẫn bản chưa vá.
- Bước bắn sau đó vẫn đòi ≥ 5 lần 2005 khi trang không gán camera (điều kiện mở 2400, mục 0).

### 3.4 `2007` trúng (lên / xuống)
- Lên: `{fid, mult, bid, fty, sid?}` (`F9/T217/gfMainController.js:670-674`; `F9/T236/gfNetworkParser.js:938-949`):
  - **`sid` bị bỏ khi bằng 0** (HĐ §7.1: gửi `sid` 0). Server đã nhận `sid` thiếu như 0 (`BanCaDeskSocket.cs:65`).
  - `fty` ∈ {0, 4}: là `targetState` của đạn (`F9/T224/gfBulletLayer.js:37`), chỉ nhận NONE 0 hoặc AUTO_BOT 4
    (`F9/T334/ButtonAutoBot1999.js:86-88`; `G/T231/gfBaseConfig.js:97-104`) — 0 kể cả lúc 2005 mang 2 / 3 ⇒ server
    **không được** đòi `fty` của 2007 bằng `fty` của 2005 (server hiện không đọc `fty` của 2007).
- Xuống: `FishID` **0 hoặc 320000** nghĩa là không bắt được (`G/T224/gfFishManager.js:161`) ⇒ server không cấp hai id này (mục 4.3).
  2007 nhắm 32 / 39 / 79 bị client bỏ (`F9/T337/FishManager1999.js:19-26`).

### 3.5 `2037` (xuống)
Như HĐ §8.1, thêm: đang tự bắn mà ví ≤ 0 ⇒ client dừng bot, gửi 2050; ví < mức đạn ⇒ dừng bot và **mở popup tự bắn (gửi 2048)**
(`F9/T334/PopupAutoBotSetting1999.js:334-349`).

## 4. Thế giới cá

### 4.1 Danh mục, hệ số, tốc độ
- Hệ số: đo từ popup tự bắn trong `LD` — mỗi ô `FishCellAutoBot1999` có `fishID` và `textNode` trỏ nhãn `x…`
  (`F9/T334/FishCellAutoBot1999.js:10-15`; nhãn `LD:27624-31228`) [ĐO]. Ô `Fish_Mini_0` không ghi `fishID` (Cocos bỏ giá trị mặc định 0)
  ⇒ kind 0 [SUY]. Ảnh `SG/Sprites/Info_HeSoCa.png` (27 ô) cùng tập giá trị.
- Tốc độ: `F9/T338/NodePoolConfig1999.js:12-285` (`FishMultiple: -1` ở mọi mục — hệ số không có trong mã) [ĐỌC]. Server ghi tốc độ client
  × 1,005: `ThiemThu` ở `backend/src/Games.BanCa/ThiemThu/BanCaThiemThuRules.cs:15-57`, `HaiThan` (bước B3) ở
  `backend/src/Games.BanCa/HaiThan/BanCaHaiThanRules.cs:18-56` — cột cuối bảng dưới là số của `ThiemThu`; `HaiThan` ghi đúng cột
  "tốc độ 1999" × 1,005.

| kind | hệ số | tốc độ 1999 | server (`ThiemThu`) | ghi chú |
|---|---|---|---|---|
| 0–3 | x2, x3, x4, x5 | 100, 100, 80, 80 | 100,5 · 100,5 · 80,4 · 80,4 | |
| 4 | x6 | **80** | 40,2 | khác |
| 5 | x7 | 80 | 80,4 | |
| 6 | x8 | **40** | 80,4 | khác |
| 7–12 | x9, x10, x12, x15, x18, x20 | 60 | 60,3 | |
| 13 | x25 | **40** | 20,1 | khác |
| 14 | x30 | 40 | 40,2 | |
| 15 | x20~60 | 40 | 40,2 | |
| 16 | x50 | **20** | 60,3 | khác |
| 17–21 | x30~100, x80, x100, x60~200, x150 | 40 | 40,2 | |
| 22–25 | x180, x220, x100~500, x300 | 20 | 20,1 | |
| 27 | — (mực laser) | 20 | 20,1 | |
| 30 | x100~500 | 20 | 20,1 | |
| 31 | — | 20 | 20,1 | **có cấu hình nhưng client không bao giờ tạo** (`F9/T337/FishManager1999.js:14-18`) |
| 33 | ? | — | không có | mini boss (mục 4.5); `HaiThan` có từ B3b, không tốc độ (đàn đẩy nó) |
| 34, 35, 36, 37 | x80, x20, x5, x40 | 20 | không có | lính mini boss (`MiniBossGuardFish1999`); `HaiThan` có từ B3b: cá thường 20,1 |
| 43 | — (cá bom) | 20 | 20,1 | |

Hệ số 0–25 và 30 **trùng** server. Server có mà 1999 không có: 911 (Vua Cá; ở 1999 kind 11 chỉ là cá thường), 90, 91, 92, 96, 910, 64. Kind lạ không có
cấu hình ⇒ client bỏ im lặng (`G/T231/gfNodePoolConfig.js:345-348`; `G/T224/gfFishManager.js:287-297`).

### 4.2 `2006` và đời cá
- Đọc `fid`, `fkd`, `bt`, `pos` (2–4 điểm) và **`mul` / `mulier`** = cá may mắn x2..x5 (mới; `G/T235/gfBaseFish.js:114-141,
  195-202`); `etf` đọc ở `G/T224/gfFishManager.js:48`.
- Server (B4.4): cá may mắn mang `mul` = L (2..5) trong 2006 và trong `lf` của 2002 (`BanCaFishShown.Lucky`, theo `Spawn.Lucky`); cá
  thường không có khoá này. Cá đàn không bao giờ may mắn ⇒ `lpf` không mang `mul`. Bắt cá may mắn: 2007 thường, `grw` = mức đạn × hệ số × L
  = `banca_kill.won`; vòng hệ số do client tự quay theo `mul` đã nhận lúc cá sinh (`G/T235/gfBaseFish.js:320-338`).
- **Không trừ `TimeFreeze`**: `_timeLost = max(0, (getTime() − BuildTick)/1000)` (`G/T235/gfBaseFish.js:123`); Sunwin trừ
  (`cc-common/_restored_scripts/r048/gfBaseFish.ts:100`). Server không làm Hàn Băng ⇒ `tf` = 0 ⇒ không lệch.
- Cá 3–4 điểm: chạy tốc độ thường từ P0 (`_timeSpent` = 0 khi không nối lại, `G/T235/gfMoveByPoint.js:35`), **đường bị cắt** ở
  `D − đã trôi`, bỏ nếu đã trôi > ⅔·D (`G/T235/gfMoveByThreePoints.js:38-43, 100-101`) — giống Sunwin; câu "tăng tốc" của HĐ §5.2 đã sửa cùng bước này.

### 4.3 Id cá
Client bỏ `FishID` 0 và 320000 khi nhận 2007 (mục 3.4). Server đánh số `PhaseOf = (id − 1) / 10 000`
(`backend/src/Games.BanCa/FishSchedule.cs:213-218, 430-431`) ⇒ 320000 là id cuối của pha 31 — một pha đàn, không đàn nào tới 10 000
ô; Rồng và Thần chỉ ở pha thường ⇒ bản `HaiThan` không cấp id này (bài `HaiThanRulesTests` quét 40 pha × 5 hạt giống × 3 phòng, cả id của Rồng và Thần).

### 4.4 `rd` của `2002`
- Có `lf` thì **phải có `lpf`** (mảng, được rỗng): khi nối lại, âm thanh gọi `listFishGroup.find(kind 33)`
  (`F9/T238/gfSoundController.js:56-68`, nhận `ListParadeFish` ở `G/T224/gfFishManager.js:191-197`) — HĐ không đòi.
- `pkd` ngoài 0..4 ⇒ `cc.error`, không tạo đàn (`F9/T336/FishGroupMgr1999.js:13-33`).
- Ô của `lpf`: `{fid, fkd, tf?, mul?, lItm?}`; `fkd` < 0 bị bỏ nhưng chỉ số ô vẫn tăng (`F9/T234/gfFishGroupData.js:57-61`).

Server (B4.4):
- `BanCaHaiThanFrames.Board` gửi `lpf: []` khi không có đàn. Host Sunwin giữ đúng byte cũ: không có `lpf` khi không có đàn.
- Ô boss 33 còn sống mang `lItm` = các món còn trên boss. Client thả mọi món trong 2..6 không có trong danh sách
  (`F9/T224/gfMiniBoss33.js:182-185`); `MiniBoss.ItemsLeft` tính danh sách theo thứ tự vỡ 5, 4, 2, 3 và luôn giữ ngọc 6.
- Số món vỡ lấy theo món **đã ghi** (lô đã COMMIT ở host này, hoặc DB đọc lại), không tính món còn đang ghi. Lô đang ghi mà thua đua thì
  món đó vẫn còn trên boss; lô ghi xong thì 2007 của nó tới sau.
- Ô hộ vệ và ô đã chết không có `lItm`.

### 4.5 Đàn diễu hành và mini boss
Server gửi `pkd`, `skd`, `lf` theo thứ tự ô; client tự tính mọi vị trí và thời gian. **Mốc là lúc nhận 2022**, không phải `buildTick`
(`F9/T234/gfFishGroupHelper.js:59-63`; Sunwin `cc-common/_restored_scripts/r042/gfFishGroupHelper.ts:44-52`); cá hiện ≈ 4 s sau khi nhận
(`:65-76, 83-113`). Không có 2032, âm dương, cá đầu đàn, 2055.

| `pkd` | lớp | số ô | hết sau lúc nhận | server `ThiemThu` (`ThiemThu/BanCaThiemThuRules.cs:66-79`) |
|---|---|---|---|---|
| 0 | `F9/T336/FishGroup011999.js` | 124 | ≈ 72 s | 143 ô / 65 000 ms |
| 1 | `FishGroup021999.js` | 134 | 51 s | 75 / 54 000 |
| 2 | `FishGroup031999.js` | 182 | 51 s | 182 / 51 000 — **khớp** |
| 3 | `FishGroup041999.js` | 64 | 41,5 s | 127 / 66 200 |
| 4 | `FishGroup051999.js` | 174 | ≈ 36,4 s | 59 / 45 000 (âm dương, 2032) |

Bản `HaiThan` (bước B3, `HaiThan/BanCaHaiThanRules.cs`): đúng số ô của cột client, thời lượng 72 000 · 51 000 · 51 000 · 41 500 ·
36 442 ms; loại cá từng ô do server chọn, bảng ở `docs/THIET-KE-BAN-CA.md` §2.7.

`tf` theo ô: đàn 02–05 trừ `tf/2`, đàn 01 không. Mini boss 33 (`F9/T224/gfMiniBoss33.js`): prefab có ở mọi phòng, đến như một ô của đàn
[SUY mạnh: bỏ qua `pos`, đọc `buildTick` chữ thường `:146-179`]; giáp 5 món; **2007 xuống** (server) của 33 mang
`mnbi {iid, die, bf}` (`iid` = ItemID, `bf` = BonusFish, `F9/T236/gfNetworkParser.js:146, 149`) — 2007 lên không bao giờ mang `mnbi`;
chết ⇒ mọi cá bỏ chạy (`:261-282, 438-473`). Bản `HaiThan` có 33–37 từ B3b: đàn 0 luôn chở boss ở ô 0 và hộ vệ 34, 35, 36, 37 ở ô 1–4
(luật, RTP: `docs/THIET-KE-BAN-CA.md` §2.8); dây (2022 ô 0–4 với `lItm`, 2007 `mnbi`) ở B4 — tới đó công tắc 2400 đóng.

Server (B4.4) — 2007 của boss, gửi cả bàn, chỉ sau COMMIT và chỉ dựng từ `written.Awards` / `written.Caught` của lô (`BanCaSeat`):
- **Vảy hoặc món giáp:** `{fid, staId, grw, bmul, wl, mnbi: {iid}}`, `iid` 1 (vảy) hoặc 2..5; `grw` = tiền của phần thưởng
  (`banca_award.won`). Hàm dựng: `BanCaHaiThanFrames.MiniBossItem`.
- **Món thua đua:** ghế khác đã phá món đó trước, nên dòng `banca_miniboss` không còn ở số món lúc quyết ⇒ không có award ⇒ **không có
  khung**. Viên đạn chỉ tính là trượt.
- **Ngọc:** `{fid, staId, grw, bmul, wl, mnbi: {iid: 6, die: true, bf: [{fid, grw}]}}` (`BanCaHaiThanFrames.MiniBossCaught`).
  - `grw` = **tổng** tiền boss + mọi hộ vệ chết theo (Q4 của lead): ví client cộng đúng một lần `grw` của 2007
    (`G/T224/gfFishManager.js:161-165`), còn mỗi ô `bf` "tự sát" không cộng ví (`F9/T224/gfMiniBoss33.js:454-473`).
  - Hộ vệ không có 2007 riêng.
  - `die` là boolean.
- 2007 của boss không bao giờ mang `lItm`: client sẽ hiểu đó là vật phẩm của người bắn (`G/T224/gfFishManager.js:166-175`).
- Hiệu ứng thắng lớn (`grw ≥ bmul × BIG_WIN_VALUE`, trừ ngọc) do client tự xét (`F9/T224/gfMiniBoss33.js:445`).

**Bom và tia không chạm boss 33** (lead cổng chốt 15/12, Q2 của plan B3b — không coi là lệch ảnh):
- `Info_TinhNangDacBiet_x28.png` (ngư lôi giết mọi cá trừ Lucky Fish, Laser Crab, Golden/Silver Caishen, Dragon) là luật **chung** cá
  trong pool;
- `Info_TranHaiThan_1.png`, `_2.png` (phá Pháp Bảo theo thứ tự, điểm yếu ngọc hồn) là luật **riêng** của Trấn Hải Thần — luật riêng thắng
  luật chung;
- boss là cuộc hành quân của đàn, không phải cá trong pool (`F9/T224/gfMiniBoss33.js:146-179`);
- dây client không có đường hiện boss chết vì bom: khung bom → `catchListFish` chỉ mang `FishID`, `GoldReward`, `listItem`, không có
  `MiniBossInfo` (`G/T224/gfFishManager.js:144-157`) ⇒ boss vẫn sống trên màn hình.

## 5. Cá đặc biệt và Rồng

- Laser: **mọi cá** có `sid` 1 trong 2007 xuống cấp súng laser, không kiểm kind 27 (`G/T235/gfBaseFish.js:258-313`).
- Bom 43: client lưu vị trí khi nhận 2007 của con 43; `2014 {sid:5}` tới trước thì client **bỏ cả khung** (`G/T224/gfFishManager.js:56-71,
  79-105`) ⇒ thứ tự bắt buộc 2007(43) rồi 2014.
- Rồng 32 (phòng 3): đọc **`ip`** (PathID 1..3 → hoạt cảnh path1..path3, mặc định 1), không đọc `isL` (`F9/T342/gfDragon.js:14-17, 87`;
  khoá `ip` `F9/T236/gfNetworkParser.js:141`). Sunwin đọc `isL` (`cc-common/_restored_scripts/r043/gfDragon.ts:58-60`). Ba đường dài
  1261 khung / 30 fps ≈ 42 s; client không tự xoá Rồng ⇒ vẫn phải gửi 2043. 2044: nội dung không đọc.
  Server (B4.4): Rồng đi qua `IBanCaWire.Dragon`. Hải Thần gửi `ip` = `DragonVisit.Path` và không gửi `isL`; Thiềm Thừ giữ `isL` như cũ.
- Luật hũ Rồng trong ảnh 1999 (`SG/Sprites/Info_HuRong1.png`, `Info_HuRong2.png`): đủ 7 ngọc thì nổ hũ, đạn cao rơi ngọc nhiều — trùng
  HĐ §10.2.

### 5.1 Thần Vàng 79 và Thần Bạc 39 (phòng 4; bước P4c)

`GodManager1999` dùng lại mã khung của Rồng (`F9/T343/GodManager1999.js:42-45`):
- 2044 = cảnh báo, handler `:70`;
- 2042 = món rơi, handler `:73`;
- 2043 = Thần kết thúc, handler `:55`;
- 2057 = "Thần biến mất", handler `:65-69` ⇒ `playEffectGodDisappear()`. Cả `GoldenGod1999.js:260` và `SilverGod1999.js:92` đều có hàm
  này, nên 2057 dùng được cho cả hai Thần.

Luật và lịch: `docs/THIET-KE-BAN-CA.md` §2.9. Server (`BanCaDesk`, `BanCaNarration`, `BanCaHaiThanWire`):
- **Đến**: 2044 (`{}`, như cảnh báo Rồng) lúc `AtMs − 4 s`, rồi Thần trong 2006 lúc `AtMs`.
  - Thần Vàng: `ip` = đường 1..12, `dur` = `DurationMs`, `pos` rỗng.
  - Thần Bạc: không `ip`, `pos` hai điểm, `dur` 45 000.
  - `dur` → `Duration` (`F9/T343/GoldenGodConfig1999.js:144-146`).
  - Vào bàn giữa lượt: Thần có trong `lf` của 2002, cùng các khoá đó, nếu đã đến, còn ít nhất `LeastLeftMs` trước `EndMs` và chưa kết thúc.
- **Món (chỉ Thần Vàng)**: `2042` = **mảng trần** `[{iid, staId, grw}]`, không phải `{lf}`. Mỗi món một lần, gửi cho mọi ghế của bàn
  trong lúc Thần còn trên đường (`now < EndMs`); sau đó tới 2037 của ví. Thần Bạc không bao giờ rơi món: wire trả null cho 2042 của Thần
  Bạc, dù có gì được đưa vào.
- **Nổ**: một người thắng (Q9). `2043 {w: true, r: [{staId, wam}]}` tới bàn của người thắng.
  - 🔴 Người thắng đã rời ghế khi lần nổ được đọc về ⇒ bàn đó nhận **2057** thay cho 2043. Client vẽ 2043 theo ghế
    (`GoldenGod1999.js:188-259`), không có ghế là TypeError.
  - Thần Bạc chỉ nổ khi host đã đọc được hũ Bạc. Chưa đọc ⇒ trượt, không rút.
  - Thần Vàng khi chưa đọc hũ vẫn rơi món, nhưng không nổ được.
- **Nổ ở bàn khác** (Q7): Hũ Vàng nổ ở một bàn khác của phòng (bất kỳ host nào), sau lúc Thần Vàng tới bàn này ⇒ bàn này nhận **2057 một
  lần**. Từ đó mọi phát vào Thần đều trượt (`GodsPoppedElsewhere`, theo tin nổ mà `BanCaJackpots` đọc). Hũ Bạc nổ ở bàn khác không làm
  Thần Bạc ở đây biến mất.
- **Bơi hết đường mà không nổ** ⇒ **không khung nào** (không có `2043 {w: false}`). Client tự xoá Thần ở cuối đường
  (`GoldenGod1999.js:121-133`; `SilverGod1999.js:15-20`); `w: false` mà tới lúc popup người thắng đang mở thì làm hỏng popup.
  - Server coi lượt Thần đã xong khi lần đọc lúc `EndMs + DragonEndMarginMs` không thấy lần nổ nào.
- **Tia laser và cá kéo theo không chạm Thần** (Q8; store kiểm bằng `GodHitStands`). Phòng 4 của Hải Thần không có ếch: phát vào id của
  ếch là trượt (M10).

### 5.2 Đo trên client thật (P4e, 15/12)

Pha `fish4` của `e2e/genb-local.mjs` chạy `fish4Phase` trong `e2e/genb-flow.mjs`. Site và công tắc 2400 dùng chung với pha `fish`
(hai tầng Caddy thật, mục 7.1); host admin chạy kèm như pha `txmd5-admin`.

**Cách dựng lượt Thần.** Bàn phòng 4 do lượt chạy tự mở, đúng như `BanCaSessionStore.OpenDeskAsync`: cùng dòng, thế giới bắt đầu 30 s
trước lúc mở. Chỉ hạt giống được ghim: hạt 7 cho Thần Vàng ở pha thường đầu (đường 6, mốc 60 000 → 126 333 ms của thế giới; tính bằng
`BanCaHaiThanRules.Rules.WorldOf(7, RoomKind.Frog).Phase(0).God`). Server vẫn quyết Thần nào tới (khác thì bước Thần đỏ) và mọi lượt
rút của từng phát.

**Kiểm**, theo thứ tự:
1. Sảnh như mục 2.1 và 2.2. Hai nhãn hũ Thần của sảnh (`LobbyJackpotHandler1999`) chạy tới đúng `am` và hiện chữ số.
2. Nút phòng 4 (`onRoomClick` `"4"`, `F9/T225/gfLobbyLayer.js:153`): `1006 {kind:"4"}`, url là origin wss của site, trang ngồi đúng
   bàn đã mở. `2034` Vàng rồi Bạc; không có `2033`.
3. `2044`, rồi Thần trong `2006` (`fkd` 79, `ip`, `dur`), không quá 60 s từ lúc mở bàn. Trang vẽ Thần với đúng id.
4. Chạm vào chỗ trang vẽ Thần (tâm từng collider, đổi từ thế giới sang trang rồi kiểm ngược theo đường chạm của engine). `2007` gửi lên
   với id Thần. `2042` là mảng trần `[{iid, staId, grw}]` của ghế mình; mỗi món là một dòng thưởng loại 5 trong sổ.
5. Lệnh nổ đặt từ trang admin ("Bắn Cá › Hũ & cài đặt", bản 2400, "Hũ Thần Vàng · Phòng 4", người đang ngồi) khi có món đầu tiên, muộn
   nhất khi lượt Thần còn 30 s. Kết quả phải có:
   - `2043 {w:true, r:[{staId, wam}]}` cho ghế mình;
   - lệnh trạng thái 2 với phiên của mình;
   - lần nổ nguyên nhân 4, pot 79, `pop_order` = lệnh, số tiền = `wam`;
   - popup thắng (`GodJackpotWinPopup1999`, `winValue` = `wam`);
   - trang admin hiện "Đã nổ" và "theo lệnh".
6. Đối soát của worker sạch khi lượt chạy xong.

**Kết quả** (bản ứng viên 15/12; `wam` = mầm 10 000 000 cộng phần góp 1 % của các phát; đối soát của worker sạch ở cả ba lượt):

| Lượt | Thần tới sau khi mở bàn | Chạm / trúng Thần | Món (iid = grw) | `wam` |
|---|---|---|---|---|
| Go88 6c6370ff7, lượt đầu | 30,1 s | 72 / 11 | 1 = 2 000, 4 = 20 000 | 10 000 670 |
| Hitclub 7c84fc633 | 30,4 s | 72 / 9 | 2 = 4 000, 1 = 2 000 | 10 000 650 |
| Go88 6c6370ff7, trên mã cuối (sau đột biến) | 30,6 s | 73 / 9 | 2 = 4 000 | 10 000 630 |

## 6. Hũ và thông báo

`1008` (sảnh) / `2036` (phòng), typ 1: **`data = [tên, tiền, loại]`** (HĐ §12.3: `[tên, 32|64, tiền]`) [ĐỌC]:
- vị trí ba phần tử: `{userName:0, goldReward:1, jackpotType:2}` (`F9/T336/Config1999.js:85-88`);
- `tên` phải là chuỗi: `getMessageText` chạy **ngoài** `try` (`F9/T225/gfNotifyJackpot.js:88-89`) → `formatUserName`
  (`F9/T335/NotifyJackpot1999.js:57`; `G/T239/gfUtilities.js:68-73`) ném lỗi với số hoặc null; tin có `data[0]` trùng tên mình bị lọc
  (`F9/T225/gfNotifyController.js:78-82`);
- `tiền`: số, quy đổi tiền tệ rồi định dạng (`F9/T337/NetworkParser1999.js:59-72`);
- `loại` so lỏng `==` (`F9/T225/gfNotifyJackpot.js:122-129`) với các loại chuỗi '32' (Rồng), '79', '39' (Thần) của `notifyConfig`
  (`LD:24835`); loại khác ⇒ chuỗi mẫu rỗng ⇒ `JSON.parse` lỗi trong `try` ⇒ **tin bị bỏ im lặng** (`F9/T225/gfNotifyJackpot.js:87-93`).
  Dạng của HĐ (`[tên, 32, tiền]`) ⇒ loại đọc ra là số tiền ⇒ mọi tin bị bỏ.
- Câu chữ loại 32: "Chúc mừng {tên} nổ hũ thắng {tiền}" (`LANG:15`). typ 7 không bao giờ hiện (`F9/T335/NotifyJackpot1999.js:46-52`).

Server (B4.3, P4c): `BanCaHaiThanFrames.JackpotNotice` ⇒ `[tên, tiền, loại]`. Loại lấy theo **nguyên nhân** của lần nổ, không theo
phòng: 1 (ngọc Rồng) ⇒ 32, 4 (Thần Vàng) ⇒ 79, 5 (Thần Bạc) ⇒ 39. Nguyên nhân khác (giai đoạn ếch của 400) ⇒ không có tin. Tin đi tới mọi
sảnh và mọi bàn của bản, như HĐ.

Hũ Thần (bước P4b, V605; thiết kế `docs/THIET-KE-BAN-CA.md` §10.3): DB đã có hai hũ của phòng 4 — Thần Vàng (pot 79, nền 10 000 000, đầy ở
80 000 000) và Thần Bạc (pot 39, nền 2 000 000, đầy ở 10 000 000), chủ `2400·10^9 + pot·1000 + 4`. Trần của `jpifn` (mục 2.1) có **một
nguồn**: cột `full_at` của `game.banca_jackpot`. Tin nổ loại 79/39, 1012/2034 và `jpifn` lên dây ở P4c (mục 2.1, 2.2, 5.1). Hai giới hạn của đối soát trần
(lead chấp nhận): R4 chỉ là điều kiện cần (hũ từng đầy); lô đi đường không tiền khi đọc hai hũ đầy mà một hũ nổ trước `COMMIT` ⇒ nhà cái
giữ ≤ K của lô đó.

## 7. REST lịch sử hũ

| Mục | Giá trị |
|---|---|
| Gọi | `GET (apiUrl ‖ API_URL) + "jackpothistory/fish?" + tham số`, XHR, hạn 15 s, chỉ header `Content-Type`, **không token**; khác 200 ⇒ gọi lỗi (thân không rỗng thì gọi cả hàm thành công trước) (`G/T256/serviceRest.js:50-93`) |
| Tham số | `serviceId=ktf_1999`, `from=(trang−1)·4`, `size=4` (`itemPerPage` 4, `LD:24976`), `type=GRAND-MAJOR-FORTUNE`, `betIds=<bc nối bằng "-">`, `c=VND` (`F9/T226/gfJackpotHistory.js:94-124`; `F9/T335/PopupJackpotHistory1999.js:11-28`) |
| Khác HĐ §13 | không `/v2`, không `roomType`; `betIds` (I hoa; HĐ `betIDs`); `size` 4; thêm `type`; mỗi lần mở chỉ gọi một lần |
| Trả lời | `{data:[{time, dn, betAmt, jpAmt, jpType}], total, error?}`; `error`, rỗng hoặc thiếu `data` ⇒ "Chưa có hũ nổ"; số trang ceil(total/4) (`F9/T226/gfJackpotHistory.js:80-93`) |
| Hiển thị | `time` → "DD/MM hh:mm:ss"; `dn` dài hơn 18 ký tự thì lấy 15 ký tự + "...", `dn` không phải chuỗi ⇒ ném lỗi ở `.trim()` (`G/T249/utils.js:728-734`, gọi từ `G/T244/BaseCellHistory.js:31`); `jpType` GRAND (rồng) · MAJOR (bạc) · FORTUNE (vàng) (`P/JackpotCellHistory1999_e341dc50.prefab:279-301`) |
| Đường | `API_URL` của cổng là "" ([`HOP-DONG-DANG-NHAP.md`](HOP-DONG-DANG-NHAP.md) mục tệp `/app-config.json`) ⇒ URL tương đối theo trang [ĐO B5.2, mục 7.1] |

Server (B4.5): đường và cách đọc yêu cầu nằm trong wire của bản (`IBanCaWire.JackpotHistoryPath` / `JackpotAsk`); bước đọc trang và trộn
lần nổ ảo dùng chung `BanCaRest`. Host đời B phục vụ `/jackpothistory/fish` (đường theo trang [ĐO B5.2]; cửa cổng nối ở B5.1), không phục vụ
`/cc30/jackpothistory/fish/v2` của Sunwin:
- không xác thực, không `roomType`: ba loại hũ của 2400 — `GRAND` = Rồng (phòng 3, nguyên nhân 1), `FORTUNE` = Thần Vàng (nguyên nhân 4),
  `MAJOR` = Thần Bạc (nguyên nhân 5) (P4c);
- `type` là các loại nối bằng "-"; thiếu hoặc rỗng ⇒ cả ba; không loại nào khớp ⇒ `{"total":0,"data":[]}`;
- lần nổ thật lọc theo nguyên nhân (`ReadPopPageAsync` theo danh sách nguyên nhân, gồm cả `banca_pop_kept`); `jpType` của mỗi dòng theo
  nguyên nhân của dòng đó;
- lần nổ ảo của đám đông (P4d): mỗi loại được hỏi trộn lần nổ ảo của đúng hũ đó, khi bảng ảo của hũ đó bật — `GRAND` của Rồng (phòng 3,
  pot 0), `FORTUNE` / `MAJOR` của Thần Vàng / Thần Bạc (phòng 4, pot 79 / 39; tên đám đông phòng 4; không vượt trần `full_at`). Dòng ảo
  của Thần mang nguyên nhân 4 / 5 nên `jpType` đúng loại. Bảng ảo hai Thần **tắt** khi V605 tạo; admin bật theo pot;
- `betIds` lọc mức đạn như `betIDs` của Sunwin (ASP.NET so tên tham số không phân biệt hoa thường);
- mỗi dòng `{time, dn, betAmt, jpAmt, jpType}`: `time` epoch ms (`new Date(t)`, `G/T244/BaseCellHistory.js:36-37`), `dn` là
  chuỗi (`display_name`). Lần nổ ảo xen với lần thật theo giờ như Sunwin;
- DB không trả lời ⇒ 503 không thân, như Sunwin.

Dòng của Sunwin giữ đúng bốn tên, không có `jpType` (bài ghim).

### 7.1 Đo qua hai tầng Caddy thật (B5.2, 15/12)

Dựng: `e2e/genb-local.mjs`, pha `fish`, với `e2e/genb-caddy-front.mjs`. Cả hai bản đều chạy trong Docker cục bộ, chỉ trên 127.0.0.1;
mọi tệp đọc thẳng từ cây mã, không chép.
- **Tầng 1, edge**: `deploy/caddy/Caddyfile` của Sunwin, nguyên văn, chạy với `PLATFORM_CADDY_GLOBAL=local_certs` và
  `PLATFORM_SITE_HOST=test`.
  - Trước khi chạy: `caddy adapt` phải cho mọi chính sách TLS chỉ có issuer `internal`, nếu không thì dừng. Đo được: một chính sách,
    `["internal"]`, nên không gọi ACME.
  - Site `<cổng>.test` đi tới `<cổng>-door:8080` như trên VPS.
- **Tầng 2, cửa cổng**: `deploy/portal/Caddyfile`, nguyên văn (mount cả thư mục như production), `PLATFORM_SITE_HOST=<cổng>.test:18706`.
  - Bản client chỉ đọc ở `/srv/client/current`.
  - `/app-config.json` của bản phát hành được thêm `"IPMaster1": "/ws/banca"` khi chưa có. Việc này thay cho B5.3 của làn Client
    cho tới khi bản phát hành mang khoá đó.
- **Relay**: hai Caddy mang tên `gamehost` / `api` (alias trong mạng `genb-fish-net`), chuyển nguyên Host tới host .NET chạy trên máy
  qua `host.docker.internal`. Container `genb-fish-*` bị xoá khi xong; đếm lại còn 0 container và 0 mạng.
- **Bản phát hành** (`E2E_FISH_RELEASED=1`, mục 0): bỏ cả hai thứ chạy thay.
  - `/app-config.json` phục vụ nguyên như bản phát hành. Dòng "D-IPM" đỏ nếu không có `"IPMaster1": "/ws/banca"`; trang vẫn chạy tiếp để
    thấy người chơi gặp gì.
  - Không gán camera. Bước "D-CAM" đỏ nếu bộ nghe của bản build không tự ngắm được một lần chạm (mục 3.3).

Lệnh (biến mật khẩu của cụm test không ghi ở đây):
```
E2E_PORTAL=hitclub E2E_PHASES=fish E2E_CLIENT_ROLE=candidate \
E2E_CLIENT_ROOT=C:/Hitclubgo88/Client/_build/hitclub-1512/web-mobile E2E_ARTIFACTS_DIR=<thư mục> \
E2E_ADMIN_PG=… E2E_APP_PASSWORD=… E2E_BACKOFFICE_PASSWORD=… node e2e/genb-local.mjs
```

Mỗi máy chạy được ba lượt `genb-local` cùng lúc (27/12; trước đó một lượt), mỗi lượt một **làn**: làn 1 cổng 18700–18706, làn 2 cổng
18710–18716, làn 3 cổng 18720–18726, mỗi làn một tên DB (`genb_<cổng>_e2e`, `…_2`, `…_3`).
- Lượt chạy giữ khoá của làn (`127.0.0.1:18699`, `18709`, `18719`) từ trước khi đụng DB tới khi tiến trình node kết thúc. Với
  `E2E_KEEP=1`, khoá ở lại cùng host.
- Pha Bắn Cá (`fish`, `fish4`) chỉ chạy ở làn 1, vì container `genb-fish-*` có tên cố định. Các pha khác lấy làn 2, 3 trước.
- Hai lượt không bao giờ dùng chung một cụm PostgreSQL (khoá riêng theo cổng của cụm): cùng `migrate` là `XX000`, và một gamehost đã giữ
  khoảng 55 trong 100 kết nối của cụm thử. Muốn chạy song song thì mỗi chat dùng cụm của mình.
- Hết làn hoặc cụm đang bận ⇒ lượt in `waiting, …` và chờ, thăm dò 10 s một lần, tối đa `E2E_PORT_WAIT_MIN` phút (mặc định 30).
  Hết trần ⇒ `FAIL E2E_PORT_WAIT`, mã 75.
- Có làn mà một cổng của làn vẫn bị giữ (đã chờ 15 s) ⇒ `FAIL E2E_PORTS_LEFT`, mã 76. Thường là container `genb-fish-*` của một
  lượt đã chết, hoặc một lượt chạy bản chưa có khoá.
- Cả hai lỗi đều xảy ra trước khi khởi động thứ gì. Chi tiết ở chú thích đầu `e2e/genb-local.mjs`.

Nhận được, nguyên văn (Hitclub 7c84fc633, bảng d5e7a35c…; Go88 6c6370ff7, bảng cab7c117…):
- Socket sảnh mở ở `wss://hitclub.test:18706/ws/banca` (Go88: `wss://go88.test:18706/ws/banca`).
- REST: `GET https://hitclub.test:18706/jackpothistory/fish?serviceId=ktf_1999&from=0&size=4&type=GRAND-MAJOR-FORTUNE&betIds=1000-2000-5000-10000-20000-50000-100000&c=VND`,
  trả 200 `total` 0. Popup hiện "chưa có hũ nổ".
- **`url` của 1006: `wss://hitclub.test:18706/ws/banca`** (Go88: `wss://go88.test:18706/ws/banca`); `kind` 1. Bàn mở ở đúng url đó, có 2001.
  Host giữ nguyên qua edge, cửa cổng và relay: là tên miền của site, không phải tên container.
- Đột biến: thêm `header_up Host {upstream_hostport}` vào khối `@genbFish` thì `url` thành `wss://172.28.0.2:8080/ws/banca` (địa chỉ của
  relay). CSP chặn, bàn không mở, bước phòng 1 ĐỎ.

## 8. Mã lỗi (`1002` / `2029` / `2500`)

Nội dung = `LANG.MessagesSystem[code]`, không có thì chính con số; thêm `"\n(Lỗi: n)"` trừ các mã 209, 212, 301, 302, 400, 9004
(`G/T227/gfPopupPrompt.js:150-286`; `F9/T336/Config1999.js:84`). Khác HĐ §14:

| Mã | 1999 |
|---|---|
| 103 | "Không tìm thấy loại phòng\n(Lỗi: 103)", nút "ĐỒNG Ý" chỉ đóng popup (mục 8.1) |
| 106 | "Số dư hiện tại không khả dụng,\nvui lòng nạp thêm.\n(Lỗi: 106)" |
| 107 | có chữ ("Tài khoản bạn không được hỗ trợ loại tiền tệ này…"), OK ⇒ tải lại trang |
| 205 | dừng tự bắn (gửi 2050), popup hết tiền, OK ⇒ 2008 rời bàn |
| 209 | đọc `rcode` để điền tên phòng; thiếu ⇒ chữ "undefined" |
| 210, 211 | không có chữ ⇒ hiện "210\n(Lỗi: 210)" |
| 212, 301, 302 | hiện con số, **không** lỗi `undefined.replace` như HĐ |
| 104, 206 | vẫn "null" như HĐ ⇒ không gửi |
| 9004 | khai báo nhưng giá trị thật là 210 (`lodash.merge`, `F9/T338/NetworkGameEvent1999.js:8-17`) ⇒ server không gửi |

### 8.1 Phòng bị từ chối: người chơi thấy gì
Từ P4c phòng 4 mở; `1002 {code:103}` chỉ còn cho phòng bản không có (vd. `kind:"2"`, bài `A_generation_B_lobby_serves_rooms_3_and_4_and_refuses_a_room_it_has_not`).
Trước P4c đây là điều xảy ra khi bấm phòng 4.

Bấm nút phòng 4 ("Đón Lộc Thần Tiền") ⇒ client gửi `1006 {kind:"4"}`, **không bật màn chờ** (`F9/T225/gfLobbyLayer.js:153-166`). Server trả
`1002 {code:103}` ⇒ `HIDE_WAITING` rồi popup (`F9/T337/MainController1999.js:54-86`; `G/T227/gfPopupPrompt.js:213-217, 282-286`):
- tiêu đề "THÔNG BÁO" (`LANG:67`), nội dung **"Không tìm thấy loại phòng\n(Lỗi: 103)"** (`LANG:33`, "Lỗi: " ở `LANG:95`), nút
  "ĐỒNG Ý" (`LANG:73`);
- người chơi ở lại sảnh, socket sảnh vẫn mở, client không thử lại, không vỡ. Server im lặng thay vì trả 103 ⇒ bấm không thấy gì.

## 9. Lệnh lên khác

| Id | Khi nào | Server phải |
|---|---|---|
| **2048** `{rk}` | mở popup tự bắn: bấm nút, hoặc 2037 báo ví thấp khi bot chạy (mục 3.5) | 🔴 **trả 2048**, `{}` là đủ (`fkd` thiếu ⇒ `[]`, `ttl` thiếu ⇒ mục 1) (`F9/T334/PopupAutoBotSetting1999.js:396-414`). Client bật màn chờ **không hạn** trước khi gửi (`:244-270`; `F9/T229/gfWaitingLayer.js:34-66`) ⇒ im lặng là kẹt UI vĩnh viễn. Sunwin: im lặng (HĐ §15) |
| 2049 `{fkd, ttl, rk}` · 2050 `{}` | bấm Start · bot dừng | im lặng được (không handler) |
| 2045 | nút đóng băng | server không gửi `iInf` (mục 3.1) ⇒ nút tắt, không bao giờ tới |
| 2200 | nút săn nhanh, chỉ hiện khi 2002 có `rkProm` | không gửi `rkProm` ⇒ không bao giờ tới (nếu tới mà im lặng: màn chờ 5 s rồi popup "Không thể kết nối tới máy chủ!", `F9/T224/gfQuickHuntBtn.js:31-43`) |
| 1005 (nội dung nil) | app hiện lại khi đang ở sảnh (`F9/T217/gfMainController.js:560-561`) | như HĐ |

Server (B4.3): 2048 ⇒ `{}` cho đúng socket bàn đã gửi (`IBanCaWire.AutoBot`); host Sunwin không trả gì.

## 10. Bẫy làm client hỏng (bắt buộc giữ)

1. Trả 2048 (mục 9).
2. `kind` trong câu trả lời 1006 (mục 2.3).
3. `bc` ≤ 7 mức, cùng số mức mọi phòng (mục 3.1).
4. Có `lf` thì có `lpf` (mục 4.4).
5. 1007 / 2033 là đối tượng `{am}` (mục 2.2).
6. Thông báo `[tên chuỗi, tiền, 32]` (mục 6); `dn` của REST hũ là chuỗi (mục 7).
7. 2007 của cá bom trước 2014 `sid` 5 (mục 5).
8. Không cấp `FishID` 320000; không tạo kind 31 (mục 4.1, 4.3).
9. Không gửi `iInf` (mục 3.1).
10. 2057 (ở 1999 là "Thần biến mất", `F9/T343/GodManager1999.js:45, 65-69`) **chỉ ở phòng 4**: Hũ Vàng nổ ở bàn khác, hoặc Thần nổ ở bàn
    này mà người thắng đã rời ghế (mục 5.1). Không gửi 9004, 104, 206.
11. 1012 / 2034 mỗi hũ một khung, mỗi khung một đối tượng `{kind, am}` (mục 2.2); `jpifn` đủ hai khoá hoặc không gửi (mục 2.1).
12. 2042 là mảng trần và chỉ của Thần Vàng; Thần bơi hết đường mà không nổ thì không gửi khung nào, không có `2043 {w: false}` (mục 5.1).

## 11. Đợt này không làm (client vẫn chạy)

| Thứ | Client khi không có |
|---|---|
| Mở 2400 trên cổng: phòng 4 đã đủ, có e2e `fish4` PASS ở hai cổng trên bản ứng viên (P4e, mục 5.2) | 2400 vẫn đóng tới khi bản phát hành có D-CAM / IPMaster1 và e2e trên bản đó PASS với `E2E_FISH_RELEASED=1` |
| Đóng băng (`iInf`, 2045–2047), săn nhanh (`rkProm`, 2200), đạn khuyến mãi (`promf`, 2100/2101) | nút tắt / ẩn |

**B3b** (lead cổng chốt 14/12): mini boss, hộ vệ và cá may mắn có luật trong ảnh ⇒ bắt buộc theo ảnh; làm ngay sau B3, trước phòng 4;
RTP tính chính xác, **lead cổng** duyệt bảng số trước khi viết mã (duyệt 15/12; luật đủ ở `docs/THIET-KE-BAN-CA.md` §2.8); công tắc 2400
đóng tới hết B4. Nguồn từng số ghi tên ảnh + ngôn ngữ của ảnh:
- `SG/Sprites/Info_TranHaiThan_1.png` (chữ Việt): "Thỉnh thoảng trong game sẽ xuất hiện một loại cá trận đặc biệt là màn hành quân của
  Trấn Hải Thần cùng đoàn hộ vệ Long Cung." Hộ vệ x5, x20, x40, x80. "Khi bị tấn công, Hải Thần sẽ sử dụng các loại Pháp Bảo khác nhau để
  tự vệ. Người chơi có thể phá vỡ các Pháp Bảo theo thứ tự như sau (càng còn ít Pháp Bảo thì Hải Thần càng dễ bị tiêu diệt):"
- `SG/Sprites/Info_TranHaiThan_2.png` (chữ Thái, bảng Pháp Bảo chỉ có ở ảnh này; dịch nguyên văn ở plan B3b): khiên vàng x120, đinh ba
  vàng x90, giáp tay vàng x60, mũ vàng x30, ngọc hồn x150 (điểm yếu), vảy cá x2~x10.
- `SG/Sprites/Info_TinhNangDacBiet_x28.png` (chữ Khmer): cá may mắn, vòng x2 / x3 / x4 / x5.

## 12. Chưa xác định

1. ~~Vị trí của 33 và lính trong đàn~~ — lead cổng chốt 15/12: đàn 0 ô 0 boss, ô 1–4 hộ vệ 34, 35, 36, 37. Nhịp thả cá và tỉ lệ kind của
   server gốc không có nguồn ⇒ lead cổng chốt 14/12 (bước B3): lịch thả của `ThiemThu` bỏ 911 và 31, thêm kind 11 trọng số 45; loại cá
   từng ô của năm đàn do server chọn — bảng đủ ở `docs/THIET-KE-BAN-CA.md` §2.7.
2. ~~Phần luật mini boss ảnh không ghi~~ — lead cổng chốt 15/12 (`docs/THIET-KE-BAN-CA.md` §2.8): trọng số vảy / ngọc / món kế mỗi phát,
   kỳ vọng mỗi phát = RTP chính xác; mỗi món vỡ một lần mỗi lượt boss, trả cho phát phá nó; boss đến với đàn 0 (một trong năm đàn) và
   bắn được tới hết đàn 0.
3. `rk` trong 2048 / 2049 là chuỗi hay số; thời lượng thật của `ttl` 1..5.
4. Hiển thị của Cocos khi ảnh súng thiếu (mức ≥ 8) — tránh bằng mục 10.3.
5. Có ai nghe `LOGIN_ANOTHER_DEVICE` ngoài `G/` không (mã 104 / 206).
