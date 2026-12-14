# Hợp đồng dây — Live đời B: Tài Xỉu Live (mã chuẩn 2305, `vgmn_110`) và Xóc Đĩa Live (2306, `vgmn_109`)

Ngày: 2026-12-14 · Trạng thái: 🟢 lead cổng chốt bảy câu mục 0 (14/12); L4a xong 14/12 (`0798ee62`: socket, zone, profile, cửa, ảnh
chụp bảo trì); L4b Tài Xỉu Live xong 14/12 (`f3d5f6d2`: ván, cược, `wm`, chat, công tắc), kế L4c Xóc Đĩa — plan dây bước L4 của
[`../THIET-KE-LIVE-DOI-B.md`](../THIET-KE-LIVE-DOI-B.md) §4. Lớp tiền, luật, nguồn ván: thiết kế đó (L2a–L2e, L2b) và
[`../../THIET-KE-LIVE.md`](../../THIET-KE-LIVE.md).

**Nguồn:**
- Client Go88 `H:\out\go88_moi_PROJECT` (gọi **G**) và Hitclub `H:\out\hitclub_PROJECT` (gọi **H**), chỉ đọc, dưới `assets/scripts/`.
  Các tệp Live của hai client trùng số dòng (G `T774` = H `T775`, G `T769` = H `T770`, G `T642` = H `T643`; `T099/TXLiveRequestHandle.ts`,
  `T099/TXLiveMinigameNode.ts`, `T606/LivestreamConfigManager.ts` y hệt), trừ `T099/TXLiveController.ts`: dòng H ghi riêng.
- Bảng kê dây do một lượt đọc chỉ-đọc (14/12); người lập tự mở lại các dòng quyết định: `T642/WSHandlerBase.ts:455-465, 528-532`,
  `T642/WSLiveGameHandle.ts:1-104`, `T642/WSLiveGamesHandle.ts:32-130`, `T099/TXLiveRequestHandle.ts:20-53`, `T099/TXLiveController.ts:250-258,
  468-476, 495-506, 1233-1272` (G), `T099/TXLiveMinigameNode.ts:160-190`, `T606/MiniGameData.ts:60-84`, `T774/XDLiveController.ts:1011-1050,
  1418-1430, 1872-1889`. Dòng khác: kiểm lại khi viết bước dùng nó (bài của bước dẫn `file:dòng`).
- **[ĐỌC]** đọc nguyên văn · **[SUY]** suy ra, chưa chạy thật.

Mục lục: 0 Bảy câu đã chốt · 1 Kết nối · 2 Tài Xỉu Live · 3 Xóc Đĩa Live · 4 Sảnh · 5 REST lịch sử cược · 6 TV · 7 Lỗi và bảo trì ·
8 Bẫy client (giữ) · 9 Ngoài phạm vi · 10 Sửa ghi chú cũ

## 0. Bảy câu đã chốt (lead cổng, 14/12)

| # | Câu | Chốt |
|---|---|---|
| 1 | Chỗ cắm (thiết kế §5.4) | **D-A, duyệt**: socket Live dùng đúng khung đăng nhập, ping, `[5, payload]` của socket mini (cùng lớp `WSHandlerBase`, §1) ⇒ thêm đường `live` và một zone vào phương ngữ đời B. Không chọn "chung socket mini" (đặt `urlSocketLiveGames` = URL mini, zone `MiniGame`): client mở một WebSocket THỨ HAI vào zone mini và nhận mọi khung đẩy của sảnh mini qua kênh Live (§1.3). Zone trên dây `MiniGame2` (zone của nguồn HITCLUB thật), phục vụ ở chỗ của zone Dual như zone `Livestream` của Sunwin (§1.1). Tệp chạm, kể cả hạ tầng: dưới bảng. Thứ tự gộp: Tài Xỉu MD5 M3b trước, L4a vào main cùng đợt M3b (L4a xong trước thì cứ gửi, lead gỡ xung đột khi chép) |
| 2 | Xóc Đĩa Live V2 (`vgmn_111`, lệnh 16000–16020, plugin `xocdia_live_v2_gateway_plugin`) | **Ngoài phạm vi**: sảnh không có lối vào (`T589/LobbyGameLaunchHandler.ts`); 2306 là V1 (`vgmn_109`, 14xxx) |
| 3 | 15007 / 14007 gửi chung cho cả bàn hay riêng từng người | **Chung**, không có `b`: TX bỏ qua `b` của 15007, XĐ V1 chỉ đọc `b` khi có (`T774/XDLiveController.ts:1876`). Cược của chính mình đi bằng trả lời 15002 / 14002 và `bs[].b` của 15000 / 14000 |
| 4 | Tip người chia (15017 / 14017) | L4 không tip: không gửi `tDC` ⇒ tab tip tắt (§2.2). Tip ảo (AK 74 / RK 33) là **một bước riêng sau L4** (sau L5 cũng được), có trong plan, không phải "nếu chủ muốn" |
| 5 | TV | Công tắc 2305 / 2306 KHÔNG mở trước vá client ẩn TV (thiết kế §6.1): không có `livestreamGames[gid]` thì TV vẫn tải `homeUrl?token=<access token>…` mỗi lần mở game (§6). Vá ghi ở `VA-CLIENT.md` của CẢ HAI cổng, đánh dấu CHỜ GÓI, là mục bảo mật đi trước |
| 6 | Game đóng công tắc | `errC: 10005` trong 15000 / 14000 / 15005 / 15006 / 15007 ⇒ client hiện "đang bảo trì" và sảnh đánh dấu bảo trì; 15002 / 14002 / 14010 khi đóng ⇒ cmd 1, không ghi gì (§7). Bài e2e có ca "đóng" |
| 7 | Lịch sử cược XĐ | **Vá client**: ô XĐ V1 hiện kết quả XĐ (số đỏ / trắng, cùng chữ với `TableCellLSHXocDiaLive`) thay cho `result.dice1..3` chép nhầm từ TX (§5). Backend gửi một ô riêng của XĐ: `result.d1` = số đồng TRẮNG (cửa sáng), như `d1` của 14006 (đo 1 xong 14/12: tầng dây đổi từ số đỏ của luật, `d1` = 4 − đỏ); không bao giờ giả `dice1..3`. Cùng bản build với vá TV, CHỜ GÓI |

Tệp D-A chạm (câu 1). Dưới `backend/src/Platform.GameHost/`:
- `Realtime/Dialects/SimmsJsonSocketDialect.cs`: `Served` (`:49`, thêm `live`), `ZoneOf` (`:111-115`, zone `MiniGame2` về zone Dual), `ServesZone`
  (`:118`, thêm zone Dual), `Kicked` (`:152`, zone Live bị đá: im như zone mini; hết hạn ⇒ 105 như mọi socket).
- `Realtime/Dialects/SocketDialects.cs`: `AddSimmsJson` (`:87-119`), truyền lệnh của hai game Live vào `ZoneCommands.ForGenerationB`.
- `Realtime/ZoneCommands.cs`: `ForGenerationB` (`:236-264`), thêm khai báo lệnh (zone Dual, plugin `taixiu_live_gateway_plugin` /
  `xocdia_live_gateway_plugin`, cmd).
- Sảnh (L4d, §4): lệnh 10001 của socket mini — `ZoneCommands.cs:242-261` (theo sau bởi `Games/TaiXiu/Classic/TaiXiuClassicCommands.cs`
  `FollowedFromLobby`) — để đẩy 10003 / 10004; và `Games/Slots/LobbyJackpotRows.cs` (`SimmsJsonLobbyJackpotRows`, `:48`) nếu `lRs` đi qua 10000.
  Lead cổng: nếu thêm người theo sau thứ hai của 10001 thì tổng quát hoá MỘT lần thành danh sách người theo sau (mỗi người nhận 10001 một
  lần, giữ phép đếm), ghi rõ phần chung đổi lớn cỡ nào; không lồng hàm này trong hàm kia. Bắn Cá B3 cũng thêm lệnh đời B: ai sau thì rebase.
- Mã mới của hai game ở thư mục bản trong họ (`Games/TaiXiu/LiveBigSmall/`, `Games/XocDia/LiveSevenGates/`), không chạm tệp trên ngoài các
  dòng đăng ký.

Hạ tầng (lead cổng thêm khi duyệt):
- `deploy/portal/Caddyfile:61` `@genbSockets path /ws/card /ws/mini`: thêm `/ws/live`. Không có bài tự thử Caddy cho cửa cổng:
  `deploy/scripts/caddy-selftest.sh` chỉ thử Caddy của Sunwin (`/ws/cardgame`, `/ws/minigame`).
- Profile của hai cổng (`backend/src/Platform.Api/Dialects/SimmsJson/SimmsJsonProfile.cs`, hiện không có `configLivestream`):
  `configLivestream` ghi ĐỦ `urlSocketLiveGames`, `zoneNameLiveGames`, `isSubProtocol` và `urlCustomLiveGames` rỗng (§1.1).
- `backend/tests/Platform.Architecture.Tests/DeployConsistencyTests.PortalDoor.cs`: số socket của profile 2 ⇒ 3, vẫn bằng `Served` và
  `@genbSockets`.

## 1. Kết nối

### 1.1 Chọn socket [ĐỌC]

- URL: mục đầu của `configLivestream.urlCustomLiveGames[]` có `gameIDs` chứa gid ⇒ `url` của mục; không có ⇒ `urlSocketLiveGames`
  (`T642/WSLiveGamesHandle.ts:32-37`). Zone: `zoneName` của mục, không có ⇒ `zoneNameLiveGames` (`:38-43`). Cờ subprotocol: `isSubProtocol`
  (`:44-49`). Một socket cho mỗi cặp URL + zone, mọi gid trỏ về đó dùng chung (`:80-121`) ⇒ TX và XĐ chung một socket nếu profile để chung.
- `connectWS` không lấy từng ô dự phòng: mục custom thiếu `url` / `zoneName` ⇒ `undefined` (`:84-85`) ⇒ profile luôn ghi đủ cả hai.
- `urlSocketLiveGames`, `zoneNameLiveGames` **không có mặc định** (`T606/LivestreamConfigManager.ts:3-13`) ⇒ thiếu thì zone `null` trong mọi khung.
  `GameConfigManager` có ô riêng `zoneNameLiveGames = "MiniGame3"` (G `T606/GameConfigManager.ts:380`, H `:387`) mà socket không đọc. Profile
  của ta ghi `MiniGame2`: zone mà nguồn HITCLUB thật dùng cho chính hai game này (`backend/src/Platform.Infrastructure/Games/Live/Hit/HitGame.cs`,
  đo sống 2026-11-08). Host phục vụ nó ở chỗ của zone Dual, như zone `Livestream` của Sunwin
  (`SunwinSocketDialect.ZoneOf`); tên `ShakeDisk` của zone Dual không phục vụ trên dây đời B.
- Có cờ subprotocol và `jwToken` ⇒ `new WebSocket(url, ["jwt", jwToken])` (`T020/WebSocketConnecter.ts:29-38`), như socket mini.

### 1.2 Khung [ĐỌC]

| Chiều | Khung | Nguồn |
|---|---|---|
| lên | đăng nhập `[1, zone, "", "", {agentId:"1", accessToken, reconnect}]` | `T642/WSHandlerBase.ts:528-532` (lớp cha chung của socket thẻ, mini, Live) |
| xuống | đăng nhập `[1, ok, code, …, msg]`: 105 token hết hạn, 104 bảo trì (chữ ở `[5]`) | `:423-449` |
| lên | ping `["7", zone, "1", n]` mỗi 5 s; xuống `[6, ?, n]` | `T642/WSLiveGameHandle.ts:12-13, 25`; `WSHandlerBase.ts:488, 493-496` |
| lên | lệnh `["6", zone, plugin, {cmd, …}]` (kiểu là CHUỖI `"6"`) | `T099/TXLiveRequestHandle.ts:30-53` |
| xuống | `[5, payload]`, phát `EventWSLiveGameData(payload.cmd, …)` | `WSHandlerBase.ts:463-465`; `WSLiveGameHandle.ts:89-102` |
| xuống | lỗi `[5, {cmd: 1, c, mgs}]` | `T642/MessageCardGameHandler.ts:208` (H `T643/…:206`) |
| lên | thoát: `[6, zone, "lobbyPlugin", {cmd: 10002}]` rồi `[2, zone]` | `WSLiveGameHandle.ts:39-43, 61-66` |

- Khung xuống **không mang plugin, không mang zone**: client rẽ theo `payload.cmd` ⇒ TX (15xxx) và XĐ (14xxx) chung socket không va.
- Plugin: TX `taixiu_live_gateway_plugin` (`T099/TXLiveRequestHandle.ts:23-25`); XĐ `xocdia_live_gateway_plugin` (`T774/XDLiveWSRequestHandler.ts`).

### 1.3 Đường đi trong client

Socket Live → `T589/MiniGameNode.ts` (relay: lỗi cmd 1, `WS_RECIEVE_LIVEGAME_MESSAGE`, icon mini) → controller game. XĐ V1 chỉ nhận qua
relay đó (`T774/XDLiveController.ts:266, 1602-1606`); TX qua `T099/TXLiveMinigameNode.ts:188-234` rồi `TXLiveController.onReceiveMessageLiveGame`.

## 2. Tài Xỉu Live (2305; zone theo §1.1, plugin `taixiu_live_gateway_plugin`)

Cửa: `eid` 1 = Tài, 2 = Xỉu (`T606/MiniGameData.ts:73-79`) = `Side` của luật 2305. Tiền trên dây là xu nguyên, **không nhân 1 000** (§10).

### 2.1 Lên

| cmd | Thân | Khi nào | Nguồn |
|---|---|---|---|
| 15000 | `{cmd}` | mở socket (sau 15012), hết bảo trì, chat hệ thống "Cập nhật kết quả" / "Huỷ kết quả", lấy lại tiêu điểm | `TXLiveRequestHandle.ts:29-37`; G `TXLiveController.ts:315-331, 994` |
| 15001 | `{cmd}` | đóng game | `:38-43` |
| 15002 | `{cmd, b, sid, aid: 1, eid}`; `b` = `inputingMoney` (xu, nguyên) | nút cược | `:44-53`; G `TXLiveController.ts:495-506` |
| 15008 | `{cmd, mgs}` | chat | `:57-63` |
| 15011 | `{cmd}` | lịch sử hũ (≥ 500 ms một lần) | `:72-77` |
| 15012 / 15013 | `{cmd, iM: true}` | vào / ra | `:78-91` |
| 15017 | `{cmd, eIds: [{eId, q: 1}], sid, aid: 1, dN, dI: -2}` | tip (L4 chưa, §0 câu 4) | `:114-127` |

Khai báo mà không gọi: 15009, 15010, 15015, 15016, 15018 ⇒ không phục vụ (lệnh lạ: §7).

### 2.2 Xuống

**15000** (trả 15000; G `TXLiveController.ts:842-905`, H `:840-899`):

| Ô | Kiểu | Nghĩa |
|---|---|---|
| `sid` | số | mã phiên của Dealer mà ván của ta mang (`live_bet_round.session_id`, không phải `id`): cầu `htr` và chốt cược 15002 so cùng mã |
| `gS` | 1 / 2 / 3 | chờ kết quả / đang cược / trả thưởng (`T095/TXController.ts:824-860`) |
| `rmT`, `tFB`, `tFP` | ms | còn lại của pha (chỉ `gS` 2, tới hạn đóng của ta), thời gian cược (cửa sổ của Dealer), thời gian trả (ta gửi 0: G `showResult` của TX Live không đếm pha trả) |
| `htr[]` | `{d1, d2, d3, sid}` | cầu, cũ trước; ở `gS` 3 phần tử cuối là ván hiện tại |
| `bs[]` | `{eid, b, bc, v}` | `b` cược của mình, `bc` số người, `v` tổng cửa |
| `d1`, `d2`, `d3` | 1..6 | kết quả khi `gS` 3 |
| `wm` | xu | **chỉ G đọc**, khi `gS` 3: tiền thắng của mình — chỉ gửi cho chính người đó |
| `dlN` | chuỗi | tên người chia |
| `tDC.iS[]` | `{iId, v, iN, dT}` | món tip; không có `tDC` ⇒ tab tip tắt |
| `cH[]`, `iAd`, `mLC` | | lịch sử chat, quyền admin chat, độ dài chat tối đa (mặc định 40) |
| `tJpV` | xu | quỹ hũ (L5; trước L5 gửi 0) |
| `errC` | số | 10005 = bảo trì; khác = hết bảo trì |

Ô client đọc rồi bỏ qua: `ag`, `ac`, `fbn`, `fba`, `enableEvent` (không gửi).

| cmd | Ô | Ghi chú |
|---|---|---|
| 15005 mở ván | `sid`, `tFB` (ms), `rmTSed` (ms còn lại), `dlN`, `errC` | G `:972-981` |
| 15007 tổng cửa | `bs[] {eid, bc, v}`, `dlN`, `errC` | gửi chung, không `b` (§0 câu 3); G `:906-971` |
| 15002 trả cược | `bs[] {eid, b, v, bc}`: `b` = tổng cược của mình trên cửa | riêng người cược; G `:982-992` |
| 15006 kết quả | `d1..d3`, `wm`, `jpV`, `iJp`, `tJpV`, `dlN`, `errC` | `wm`, `jpV` riêng từng người; G hiện `wm` một lần mỗi `sid`, H mỗi lần `wm > 0`; G `:1036-1066`, H `:1030-1059` |
| 15008 chat | `fu`, `mgs`, `tst`, `c` (0 người, 999 tip, khác = dòng hệ thống đỏ), `rW`, `r`, `uid`, `tU`, `dlN`, `iId` | `fu` "system" / "admin" + "Cập nhật kết quả" / "Huỷ kết quả" ⇒ client đăng ký lại; G `:993-1035` |
| 15011 lịch sử hũ | `jpl[] {sid, eid, tB, tJpV, us[] {u, jpV, tB}, T}` | rỗng ⇒ "Chưa có lịch sử nổ hũ" (trước L5: rỗng) |
| 15019 tip | `iT`, `tDC.iS[]` | sau L4 |

### 2.3 Socket mini của TX Live (không thuộc dây 15xxx)

Chat xúc xắc ngẫu nhiên "[txl] a,b,c" đi socket MINI, không qua socket Live: `["6","MiniGame","taiXiuLiveTipPlugin",{cmd:1511,mgs}]`
(`T101/TXLiveChatController.ts:73`; `T100/TaiXiuLiveRequestHandler.ts:2-7, 49-55`) ⇒ L4 không phục vụ (lệnh lạ, §7).

## 3. Xóc Đĩa Live (2306, V1; plugin `xocdia_live_gateway_plugin`)

Cửa `eid` 0..6 theo nút (`T774/XDLiveEntryButton.ts:24, 82-83`): 0 "4 Đỏ", 1 "3 Đỏ - 1 Trắng", 2 "2 Đỏ - 2 Trắng", 3 "1 Đỏ - 3 Trắng",
4 "4 Trắng", 5 "Chẵn", 6 "Lẻ" (`T774/TableCellLSHXocDiaLive.ts:95-111`). Ánh xạ sang số cửa của luật 2306 (`XocDiaLiveSevenGate`) ở tầng dây.

### 3.1 Lên (`T774/XDLiveWSRequestHandler.ts`)

| cmd | Thân | Ghi chú |
|---|---|---|
| 14000 / 14001 | `{cmd}` | như TX |
| 14002 | `{cmd, b, sid, aid: 1, eid}`; `b` một trong `[1e3, 5e3, 1e4, 5e4, 1e5, 5e5, 1e6, 5e6, 1e7, 5e7]` (`XDLiveController.ts:211`) | |
| 14008 | `{cmd, mgs}` | |
| 14010 | `{cmd, b: [{eid, v}], sid}` | đặt lại / gấp đôi ván trước, nhiều cửa một lệnh ⇒ nhận cả lô hoặc từ chối cả lô (`ILiveBetDesk.BetAsync`) |
| 14011 | `{cmd}` | lịch sử hũ |
| 14012 / 14013 | `{cmd, iM: false}` | |
| 14016 | `{cmd}` | danh sách người chơi |
| 14017 | như 15017 | tip (L4 chưa) |

### 3.2 Xuống (`T774/XDLiveController.ts:618-794`)

- Tới 14000 đầu tiên, client chỉ xử 14000, 202, 14016 (`noNhanMess`, `:627, :720`).
- **14000**: `sid`, `gS` (2: `rmT > 0` ⇒ đếm giờ, không ⇒ "chờ"; 3: kết quả), `rmT`, `tFB` (ms), `bs[] {eid, v, b}` (`b` = của mình), `d1`
  (0..4, ở `gS` 3; thiếu ⇒ lấy phần tử cuối `htr`), `htr[] {d1, sid}`, `dlN`, `cH`, `tDC`, `tTU` (số người, hiện `tTU − 1`), `tJpV`, `errC`,
  `iAd`, `mLC`.
- **14005**: như 15005. **14007**: `bs[] {eid, v}` (chung, không `b`), `tTU`, `dlN`, `errC`. **14002** trả cược: `bs[] {eid, b, v}` (riêng).
- **14006**: `d1`, `sid`, `wm`, `jpV`, `tJpV`, `iJp`, `jPEI` (cửa nổ hũ), `dlN`, `errC`. Client vẽ `d1` đồng đỏ nhưng sáng cửa `d1` và lưu cầu
  `4 − d1` (`:1017-1049`). Đo 1 (14/12, video HITCLUB 1311, 5 ván + 2 ván đối chứng): `d1` = **số đồng trắng**, đỏ = 4 − `d1` — khớp vế
  sáng cửa và cầu, bác vế vẽ `chipDo`. Ta gửi `d1` = 4 − số đỏ của luật (cửa `eid` = số trắng), ở 14000 / 14006 / `htr` / sảnh 10000 `lRs`.
- **14011**: `jpl[] {sid, eid, tJpV, us[] {u, jpV}, T}` và `jpPOIs[0]["0".."6"]` (phần trăm mỗi cửa) (`T774/PopupXDLiveLSHu.ts:12-17`).
- **14016**: `ps[] {uid, m, a, dn}`; `ps.length ≤ 1` ⇒ "Không có người chơi trong danh sách này.". **606 / 202**: `tTU`.
- **14008**: như 15008; `fu == "SYSTEM"` tô vàng; `cH[]` thêm `iB` (khác 0 ⇒ bỏ dòng).
- 3006 / 3007 (cmd 1): người trong `listLiveStream` thì đăng ký lại, người khác rời bàn (`:620-626`).

## 4. Sảnh

- Khi game đang mở, sảnh nghe khung Live 14000/14005/14006/14007, 15000/15005/15006/15007: `errC == 10005` ⇒ đánh dấu `qs_xocdia-102` /
  `qs_txgo-101` bảo trì, khác ⇒ bỏ (G `T589/LobbyViewController.ts:1655-1671`).
- Icon TX Live trên socket MINI (zone `MiniGame`), sau `[6, zone, "lobbyPlugin", {cmd: 10001}]`: **10003** với `gid` 10110 —
  `bs.b[] {eid, v}` (tổng cửa, chỉ khi profile `isShowMoneyEntryBetTaiXiuLive`), `rmT` (ms), `r {d1, d2, d3}`, `errC`
  (`T099/TXLiveMinigameNode.ts:163-187`; `T606/MiniGameData.ts:66-84`). **10004** với `gid` 10109: chỉ `errC`.
- Bảng cầu sảnh: 10000 `Js[] {gid, …, lRs}` — 10110: tổng xúc xắc, 10109: `d1` (`T589/LobbySoiCauManager.ts:48-130`).
- Phục vụ 10003 / 10004 / `lRs` chạm lệnh sảnh 10001 của socket mini (`ZoneCommands.ForGenerationB`, đã theo sau bởi Tài Xỉu thường) ⇒ bàn
  với làn Phương ngữ cùng câu 1.
- `urlNotifyTXLive` (sảnh hỏi REST mỗi 3 s, chỉ khi CHƯA đăng nhập): để trống ⇒ không gọi (G `LobbyViewController.ts:855-919`).

## 5. REST lịch sử cược

`GET {bet_history_url}/?from=<(trang−1)×9>&size=9&game_id=vgmn_110|vgmn_109`, header `X-TOKEN` — cùng tuyến đã có của socket mini
([`HOP-DONG-MINI-SLOT.md`](HOP-DONG-MINI-SLOT.md) mục 7, `T075/SlotLSCView.ts:57-76, 105-123`). Trả `{data: [{_source: {id, game_winlost,
game_stake, created_time, created_time_ts, game_your_bet, game_ticket_status, game_name, amount_after, tsId}, result: {dice1, dice2, dice3}}],
total}`. TX: `result.dice1..3`, `tsId == "1"` ⇒ nút chi tiết (`T101/LSCTXLiveItem.ts:12-56`). XĐ V1: ô bảng cũng đọc `dice1..3` và hiện
Tài / Xỉu (`T774/LSCXDLiveItem.ts:12-65`) ⇒ chốt câu 7: vá client, ô hiện số đỏ / trắng; backend gửi ô riêng của XĐ, không giả `dice1..3`.

## 6. TV

`setTVUrl()` chạy mỗi lần mở game (G `TXLiveController.ts:117`; `T774/XDLiveController.ts:369`) và dựng
`homeUrl + urlHtml + "?token=" + <access token> + "&enableSound=…" + … + "&zoneName=…"` (G `TXLiveController.ts:1233-1272`;
`XDLiveController.ts:1538-1577`). Không có `livestreamGames[gid]` ⇒ `urlHtml` rỗng ⇒ iframe mở trang chủ của cổng với token trong query;
có mục mà thiếu `urlHtml` ⇒ `undefined.includes` ném. Hai game không có video (thiết kế §6 câu 2) ⇒ vá client ẩn TV trước khi mở công tắc.

## 7. Lỗi và bảo trì

- `[5, {cmd: 1, c, mgs}]`: `T589/MiniGameNode.ts:943-968` hiện `mgs` trong popup; `c` 3001 (hết giờ cược) và 3010 im lặng; "Lỗi khi thực hiện
  số dư" đổi thành "Bạn không đủ số dư". Mã: 3001, 3006 thiếu tiền, 3007 đá, 3010 (`T084/GameLiveBaseData.ts:11-15`).
- Cược bị từ chối (hết giờ theo đồng hồ server, vượt trần, cấm giữ hai cửa TX, ván không còn nhận) ⇒ cmd 1 với mã và chữ; không ghi gì.
- Game đóng công tắc (chốt câu 6): 15002 / 14002 / 14010 ⇒ cmd 1, không ghi gì; các khung 15000 / 14000 / 15005 / 15006 / 15007 mang `errC 10005`.
- Mã cmd 1 của TX Live (L4b, `TaiXiuLiveBigSmallWords.For`):
  - 3001 "Đã hết thời gian đặt cược." (client im): hết giờ theo đồng hồ server, `sid` không phải ván đang nhận, ván không còn nhận, thân hỏng;
  - 3006 "Bạn không đủ số dư": thiếu tiền, vượt trần cửa / ván (như Sunwin `TaiXiuLiveWords`);
  - 3000 (mã của ta, client hiện popup): dưới mức 1 000, giữ hai cửa, phiên đăng nhập hết, quá nhanh, bận, người bị cấm game (cổng G1, trước
    bộ xử lý); ván của ta bị huỷ thì người đã cược nhận "Phiên #sid đã bị huỷ do sự cố. Tiền cược đã được hoàn lại.";
  - 10005 với chữ bảo trì: công tắc đóng, hoặc host chưa đọc được công tắc (đọc lỗi ngay từ đầu ⇒ đóng).
- Công tắc là chốt DUY NHẤT ở lệnh cược: lô cược của lõi không đọc nó (chỉ bộ lái ván đọc trong SQL khi mở ván). Người kể đọc qua
  `GameSwitchCache` mỗi 2 s; đổi trạng thái ⇒ một 15007 mang `errC` mới tới mọi trang. Một lần đọc lỗi SAU khi đã đọc được "mở" thì giữ "mở"
  (ngữ nghĩa của `GameSwitchCache`); bộ lái vẫn không mở ván mới vì tự đọc trong SQL.
- Lệnh Live không khai báo (15009, 15010, 15015, 15016, 15018, tip 15017 / 14017 khi L4 chưa tip): bỏ qua như mọi lệnh lạ của host (không trả).
- `errC 10005` (§0 câu 6): TX popup "Tài xỉu livestream đang bảo trì, vui lòng quay lại sau." khi profile `isNeedCheckMaintainTxLiveFromServer`
  (mặc định bật); XĐ "Xóc đĩa livestream đang bảo trì, vui lòng quay lại sau."; hết bảo trì ⇒ client tự 15012 + 15000.

## 8. Bẫy client (giữ)

- G không bao giờ gọi callback đóng socket Live của game (`WSLiveGamesHandle.ts:109-117` bọc hàm trong hàm); H gọi.
- Gửi khi socket chưa mở thì mất im (`WSLiveGamesHandle.ts:74-79`).
- `dI` của tip luôn −2; TV TX đọc cờ subprotocol của gid XĐ (G `TXLiveController.ts:1239`).
- Chat TX Live: dòng chứa "txl" bị client tách làm dòng xúc xắc không kiểm (`T101/TXLiveChatController.ts:111-115, 286-287`); không có dấu
  cách thì ném. Ta gửi "txl" thành "TXL" ở 15008 và `cH` (`TaiXiuLiveBigSmallNarration.ShownChat`). Luật phòng chat 2305: không đòi số dư
  tối thiểu, dài tối đa 40 (`mLC` 40).

## 9. Ngoài phạm vi L4

Xóc Đĩa Live V2 (`vgmn_111`); các lối TechPlay (`socketTechPlay`, khoá `"create-game"`, `"game-result"`…, tiền × 1 000) và plugin mini
`taiXiuLiveTipPlugin` / `xocDiaLiveTipPlugin`; REST cũ `urlTXLive` / `urlXDLive`; hũ (15100 / 14100, 15011 / 14011 có dữ liệu): L5.

## 10. Sửa ghi chú cũ

Gói soát L2b (14/12) ghi "client TX Live nhân tiền × 1 000 (`G:T099/TXLiveController.ts:255, 474`)" — **sai**: hai dòng đó thuộc lối
TechPlay cũ (`totalAmount`, `betType` "BIG" / "SMALL"); lệnh 15002 gửi `b: inputingMoney` nguyên (`T099/TXLiveRequestHandle.ts:44-53`) [ĐỌC].
