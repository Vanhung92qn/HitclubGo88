# Hợp đồng dây — Live đời B: Tài Xỉu Live (mã chuẩn 2305, `vgmn_110`) và Xóc Đĩa Live (2306, `vgmn_109`)

Ngày: 2026-12-14 · Trạng thái: 🟢 lead cổng chốt bảy câu mục 0 (14/12); L4a xong 14/12 (`0798ee62`: socket, zone, profile, cửa, ảnh
chụp bảo trì); L4b Tài Xỉu Live xong 14/12 (`f3d5f6d2`: ván, cược, `wm`, chat, công tắc); L4c Xóc Đĩa Live xong 14/12 (`e95aed06`: một
người kể và một bộ lệnh chung cho hai game, 14010, 14016, 606); L4d sảnh + REST xong 15/12 (`bb97dbc3`: icon 10003 / 10004,
`vgmn_110` / `vgmn_109`); hũ và dòng sảnh 10000 xong 26/12) — plan dây bước L4 của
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
| 4 | Tip người chia (15017 / 14017) | L4 không tip: không gửi `tDC` ⇒ tab tip tắt (§2.2). Tip ảo (AK 74 / RK 33) là **một bước riêng sau L4** (sau L5 cũng được), có trong plan, không phải "nếu chủ muốn". **Làm 15/12** (6 điểm lead cổng duyệt): §2.4 |
| 5 | TV | Công tắc 2305 / 2306 KHÔNG mở trước vá client ẩn TV (thiết kế §6.1): không có `livestreamGames[gid]` thì TV vẫn tải `homeUrl?token=<access token>…` mỗi lần mở game (§6). Vá ghi ở `VA-CLIENT.md` của CẢ HAI cổng, đánh dấu CHỜ GÓI, là mục bảo mật đi trước. **Từ 27/12 hai bàn CÓ hình** (§6) |
| 6 | Game đóng công tắc | `errC: 10005` trong 15000 / 14000 / 15005 / 15006 / 15007 ⇒ client hiện "đang bảo trì" và sảnh đánh dấu bảo trì; 15002 / 14002 / 14010 khi đóng ⇒ cmd 1, không ghi gì (§7). Bài e2e có ca "đóng" |
| 7 | Lịch sử cược XĐ | ~~Vá client, ô `result.d1`~~ — **đổi (lead cổng, 14/12 tối)**: popup lịch sử XĐ không có cột "Kết quả", `lbResult2` đè lên "Chi Tiết Chơi" ⇒ bỏ vá L2. Server ghi kết quả vào chữ `game_your_bet` (hai dòng, luật tóm ở §5); không gửi `result`, không bao giờ giả `dice1..3` |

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
- Mã mới không chạm tệp trên ngoài các dòng đăng ký. Từ L4c: phần chung của hai game (người kể, người xem, lệnh, đăng ký) ở
  `Games/Live/GenerationB/`, mỗi game một bản (`LiveGenerationBNarrator<TGame>`, `LiveGenerationBCommands<TGame>`); phần riêng một game
  (`ILiveGenerationBGame`: gid, cửa theo `eid`, cách viết kết quả, chữ, mã từ chối) ở thư mục bản trong họ (`Games/TaiXiu/LiveBigSmall/`,
  `Games/XocDia/LiveSevenGates/`); khung dây (`ILiveGenerationBWire`) ở `Platform.Protocol`.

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
| 15017 | `{cmd, eIds: [{eId, q: 1}], sid, aid: 1, dN, dI: -2}` | tip (§2.4) | `:114-127` |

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
| `tDC.iS[]` | `{iId, v, iN, dT}` | món tip; không có `tDC` ⇒ tab tip tắt. Ta gửi 13 món (§2.4), trừ ảnh chụp bảo trì |
| `cH[]`, `iAd`, `mLC` | | lịch sử chat, quyền admin chat, độ dài chat tối đa (mặc định 40) |
| `tJpV` | xu | quỹ hũ (của HITCLUB khi nguồn có báo, §3.4); 0 khi hũ tắt (client bỏ qua số 0) |
| `errC` | số | 10005 = bảo trì; khác = hết bảo trì |

Ô client đọc rồi bỏ qua: `ag`, `ac`, `fbn`, `fba`, `enableEvent` (không gửi).

| cmd | Ô | Ghi chú |
|---|---|---|
| 15005 mở ván | `sid`, `tFB` (ms), `rmTSed` (ms còn lại), `dlN`, `errC` | G `:972-981` |
| 15007 tổng cửa | `bs[] {eid, bc, v}`, `dlN`, `errC` | gửi chung, không `b` (§0 câu 3); G `:906-971` |
| 15002 trả cược | `bs[] {eid, b, v, bc}`: `b` = tổng cược của mình trên cửa | riêng người cược; G `:982-992` |
| 15006 kết quả | `d1..d3`, `wm`, `jpV`, `iJp`, `tJpV`, `dlN`, `errC` | `iJp` = ván nổ hũ, `jpV` = phần của mình, `tJpV` = quỹ sau ván; `wm`, `jpV` riêng từng người; G hiện `wm` một lần mỗi `sid`, H mỗi lần `wm > 0`; G `:1036-1066`, H `:1030-1059` |
| 15008 chat | `fu`, `mgs`, `tst`, `c` (0 người, 999 tip, khác = dòng hệ thống đỏ), `rW`, `r`, `uid`, `tU`, `dlN`, `iId` | `fu` "system" / "admin" + "Cập nhật kết quả" / "Huỷ kết quả" ⇒ client đăng ký lại; G `:993-1035` |
| 15011 lịch sử hũ | `jpl[] {sid, eid, tB, tJpV, us[] {u, jpV, tB}, T}` | rỗng ⇒ "Chưa có lịch sử nổ hũ". `eid` là SỐ, 1 Tài, 2 Xỉu (`T100/TableCellLSHTaiXiuLive.ts:10`; gửi chữ như 1013 thì dòng nào cũng ra "Xỉu"), `T` là chữ `dd/MM/yyyy HH:mm:ss` |
| 15019 tip | `iT`, `tDC.iS[]` | bật / tắt tab; ta không gửi (§2.4) |

### 2.3 Socket mini của TX Live (không thuộc dây 15xxx)

Chat xúc xắc ngẫu nhiên "[txl] a,b,c" đi socket MINI, không qua socket Live: `["6","MiniGame","taiXiuLiveTipPlugin",{cmd:1511,mgs}]`
(`T101/TXLiveChatController.ts:73`; `T100/TaiXiuLiveRequestHandler.ts:2-7, 49-55`) ⇒ L4 không phục vụ (lệnh lạ, §7).

### 2.4 Tip người chia — chung hai game (15017 / 14017; lead cổng duyệt 6 điểm, 15/12)

Mã: `LiveGenerationBCommands.TipCommand`, `LiveGenerationBGifts`, `LiveGenerationBFrame.ChatLine` / `HistoryLine`,
`LiveGenerationBNarration.ChatLineOf`. G = mã Go88; H giống G (thư mục `T775` thay `T774`).

- **Lên** (`T099/TXLiveRequestHandle.ts:114-127`, `T774/XDLiveWSRequestHandler.ts:101-114`; gọi từ G `TXLiveController.ts:1391-1393`,
  `T774/XDLiveController.ts:392-394`): `{cmd, eIds: [{eId: iId, q: 1}], sid, aid: 1, dN: tên người chia viết hoa, dI}`. Mỗi lần bấm một món là
  một lệnh (`T640/ItemTipDealer.ts:78-79` → `T640/TabTipDealerControler.ts:82-84`), `q` luôn 1, không có mã yêu cầu. Client tự chặn trước khi
  gửi: `gold < v` ⇒ "Bạn không đủ tiền để tip" (`:83-96`); chưa có tên người chia ⇒ "Tip hiện không khả dụng" (`dealerID` mặc định −2,
  `:176-178`; tên lấy từ `dlN`).
- **Ta đọc** chỉ `eIds`: đúng một món, `q` 1, `eId` là một món của bảng dưới; khác ⇒ im (không trả, không ghi). `sid`, `dN`, `dI` **không
  đọc**: tiền đi cho người chia của BÀN (lõi `ILiveBetDesk.TipAsync` đọc `Table.Dealer`); nhận ở mọi pha của ván.
- **Bảng món** (`LiveGenerationBGifts.All`). `iId` = sprite `tipDealerItem_<iId>` / `chatTipItem_<iId>` của atlas client (`_atlas/TaiXiuLive.plist`
  và `_atlas/GameLiveGeneral.plist:7-207`, 1..13, cùng một tệp ở G và H; tab tối đa 15 ô). Mỗi giá một món: dòng tip chỉ giữ số tiền, đọc
  ngược ra `iId` (bài `LiveGenerationBTipFrameTests`). `dT` 0 (không chờ giữa hai lần tip, `T640/ItemTipDealer.ts:33`).

  | `iId` | `iN` | `v` (xu) |
  |---|---|---|
  | 1 | Hoa hồng | 1 000 |
  | 2 | Kẹo mút | 2 000 |
  | 3 | Kem | 5 000 |
  | 4 | Chuối | 10 000 |
  | 5 | Dép | 20 000 |
  | 6 | Trà sữa | 50 000 |
  | 7 | Bia | 100 000 |
  | 8 | Nụ hôn | 200 000 |
  | 9 | Trái tim | 500 000 |
  | 10 | Nhẫn kim cương | 1 000 000 |
  | 11 | Điện thoại | 2 000 000 |
  | 12 | Kim cương | 5 000 000 |
  | 13 | Vương miện | 10 000 000 |

- **`tDC`** `{iS: [{iId, v, iN, dT: 0}]}` trong 15000 / 14000 (G `TXLiveController.ts:899`, `T774/XDLiveController.ts:714`: có `tDC` ⇒ bật tab;
  `updateData` chỉ chạy lần đầu). Ảnh chụp bảo trì không có ⇒ tab tắt. Không gửi 15019 / 14019, không `listTipOnTop` (`configLivestream`), không
  15018 (top tip).
- **Tiền**: lõi có sẵn (`ILiveBetDesk.TipAsync`, `LiveTipStore`), một giao dịch sổ cái: PlayerMain → AK 74 LiveTips, RK 33, khoá
  `live:tip:<RequestId>`; dòng `game.live_tip` và dòng chat kind 2 trong cùng giao dịch; kiểm đăng nhập còn sống, công tắc, số dư dưới khoá.
  Không migration (`ck_live_tip_game` có 2305 / 2306 từ V587). Không đổi lõi tip mà Sunwin dùng.
- **Trả lời**: client bỏ qua trả lời 15017 / 14017 (G `TXLiveController.ts:1069-1070`; `T774/XDLiveController.ts:776-777`).
  - Nhận: không trả gì. Phòng chat kể dòng tip cho mọi trang đang xem trên host, cả người tip; vàng mới đi bằng 317 của sảnh (outbox).
  - Từ chối: cmd 1 mã **3000** kèm chữ (client hiện popup) — thiếu tiền "Bạn không đủ tiền để tip" (chữ của client,
    `T640/TabTipDealerControler.ts:21`); bị cấm game: chữ của lệnh cấm (cổng G1 trước bộ xử lý, và lõi); công tắc đóng hoặc chưa đọc được:
    chữ bảo trì của game; phiên đăng nhập hết; bận; quá nhịp (theo NGƯỜI CHƠI: 3 lệnh một lúc, thêm 1 mỗi 2 s, như tip TX Live Sunwin) "Thao tác
    quá nhanh, vui lòng thử lại.". Không bao giờ 3006 / 3007 (trang XĐ rời bàn).
  - Không rõ số phận (`LiveTipFate.Unknown`): không gửi gì — không "lỗi", không gửi lại (CLAUDE.md §3.2 luật 10); số dư và phòng chat nói kết quả.
- **Dòng tip** (15008 / 14008, `c` 999): `{fu: tên người tip, mgs: "", c: 999, tU: tên người tip, dlN, dN, iId, tst}`. Client vẽ "tU đã tip [món]
  cho dlN" (`T099/ItemChatLive.ts:51-67`), không có số tiền. Có `fu` + `mgs` để lần client vẽ lại từ `rawChatData` (ẩn spam,
  `T097/ChatController.ts:210-224`) không bỏ mất dòng. Trong `cH`: cùng các ô, không `tst`; XĐ thêm `iB: 0` và đọc người chia ở `dN`
  (`T774/ChatXDLiveController.ts:206-222`), TX đọc `dlN` (`T101/TXLiveChatController.ts:261-272`). Tên người chia (của nguồn live) bỏ `<` `>`:
  client ghép thẳng vào RichText; trống ⇒ "Dealer". Số tiền không phải giá một món ⇒ dòng không kể (không xảy ra: lệnh chỉ nhận giá trong bảng).
- Hiệu ứng `addEffectTipBuble` đi vào iframe TV (ẩn theo vá L4e): không có gì để gửi.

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
| 14017 | như 15017 | tip (§2.4) |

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

### 3.3 Ta gửi gì (L4c, `XocDiaLiveSevenGatesFrames`, `XocDiaLiveSevenGatesGame`)

- `eid` → cửa luật (`XocDiaLiveSevenGate`): 0 → 4 Đỏ (3), 1 → 3 Đỏ 1 Trắng (5), 2 → 2-2 (7), 3 → 1 Đỏ 3 Trắng (6), 4 → 4 Trắng (4),
  5 → Chẵn (1), 6 → Lẻ (2). `bs[]` luôn đủ 7 cửa theo thứ tự `eid`.
- Tỉ lệ trả: của luật 2306 (`XocDiaLiveSevenGatesRules`), đã so với ảnh luật của client (`assets/_atlas/XDLiveFaq.png`, khung
  `noiDungTraThuong`, giống hệt ở G và H): Chẵn / Lẻ 1:2, 2 đỏ 2 trắng 1:2,65, 3-1 1:4, 4 cùng màu 1:16, "đã bao gồm tiền cược", phế trên
  cửa thắng (2% phần thắng). Ví dụ 1 000 trên 3 Đỏ 1 Trắng thắng ⇒ `wm` 3 940.
- **14000**: `sid`, `gS` (3 khi đã kể kết quả, còn lại 2; `rmT` > 0 chỉ khi ván của ta đang nhận cược), `rmT`, `tFB`, `bs[] {eid, v, b}`,
  `d1` (chỉ ở `gS` 3), `htr[] {d1, sid}`, `dlN`, `cH[] {fu, mgs, iB: 0}` (dòng tip: §2.4), `tDC` (13 món, §2.4), `tTU`, `mLC` 40, `tJpV` quỹ hũ (0 khi tắt), `errC` 0.
  Đóng công tắc ⇒ ảnh chụp bảo trì `{sid:0, gS:1, rmT:0, tFB:0, htr:[], bs:[], cH:[], dlN:"", tTU:0, errC:10005}`.
- **14002 / 14010** trả bằng 14002 `bs[] {eid, b, v}` của các cửa mình giữ (client không có xử lý riêng cho 14010).
- **14010** (đặt lại / gấp đôi): MỘT yêu cầu tới lõi (`BetAsync` nhiều dòng), nhận cả lô hoặc từ chối cả lô. Mỗi `v` trong [1, 2^53 − 1]; mỗi
  `eid` là một cửa và chỉ một lần (lõi gộp hai dòng cùng cửa ⇒ ta chặn trước); tổng cộng có kiểm tràn và ≤ 2^53 − 1; `b` rỗng hoặc nhiều
  dòng hơn số cửa ⇒ sai. Sai ⇒ cmd 1 3001 im, không gửi lõi (lead cổng, 14/12). Công tắc, hạn đóng và `sid` kiểm như 14002.
- **14007**: `bs[] {eid, v}`, `tTU`, `dlN`, `errC`. **14006**: `d1`, `sid`, `wm` (chỉ người được trả, đọc sau COMMIT; người khác 0), `jpV`
  (phần hũ, chỉ người được chia), `tJpV` quỹ sau ván, `iJp`, `dlN`, `errC`; `jPEI` = `eid` cửa nổ, chỉ gửi khi `iJp` (thiếu thì
  `:1983-1999` ném).
- **`tTU`** = số người chơi khác nhau đang xem game trên host này (14000, 14007). **606 `{tTU}`** chỉ khi số đổi, tối đa 1 khung / giây mỗi game,
  chỉ khi công tắc mở (`:768-771`; lead cổng, 14/12).
- **14016**: những người đang xem trên host này, mỗi người một lần: `uid` = mã người chơi dạng CHUỖI (popup so bằng `localeCompare`,
  `T009/PopupUserBauCuaMoreNew.ts:66, 137`), `m` 0 (không lộ số dư hay tiền cược của ai cho người khác), `a` "", `dn` tên hiển thị (lead cổng, 14/12).
- **14011**: 20 lần nổ mới nhất; `jpPOIs[0]` phần trăm nguyên theo `eid`, cộng lại đúng 100, luôn có khi `jpl` có dòng (popup đọc không hỏi).
  Chưa nổ lần nào ⇒ `{jpl: []}`. **14008**: như 15008 (§8).
- **Hũ** của cả hai game (của HITCLUB khi nguồn có báo, không thì cổng tự góp và admin đặt mới nổ):
  [`../../THIET-KE-HU.md`](../../THIET-KE-HU.md) §13.10. Người kể đọc quỹ và phần chia
  trong hạn 1 giây; quá hạn thì kể kết quả không kèm hũ, tiền đã trả từ trước đó.

### 3.4 Hũ của HITCLUB: ô nguồn và cửa (chung hai game)

Đọc cùng ván ở `/api/live/state` của trang livestream, thẻ 1310 (2305) và 1311 (2306). Ô không đọc được thì bỏ, ván vẫn chạy.

| Ô của thẻ | Nghĩa |
|---|---|
| `jackpot.amount`, `jackpot.at` | số hũ mới nhất và giờ nghe được. Ván đang mở lấy số này; cũ hơn 1 giờ thì không lấy |
| `history[].jackpot` | `{amount, popped, gate}` của ván đó. `null` = monitor không nghe trực tiếp ván này, **không phải** "không nổ" |
| `history[].jackpot.amount` | `tJpV` của khung kết quả. Ở ván nổ đây là hũ **còn lại** sau khi trả |
| `history[].jackpot.popped`, `gate` | nổ hay không, cửa nào; tới cùng kết quả. `gate` của 1310 luôn `null` (khung 15006 không có cửa) |
| `jackpot.pops[]` | `{sessionId, gate, amount, at}`: lịch sử hũ của HITCLUB. `amount` = số đã nổ, `at` = chữ giờ Việt Nam, in thẳng ra ô `T` |

- **Số tiền tới muộn**: monitor chỉ đọc lại `pops` khi có kết nối mới, khoảng 5 phút (1311) và 15 phút (1310). `tableBet` luôn `null`, `winners` luôn 20.
- **Đo một lần nổ thật** (1311, 27/12): ván 1037320 hũ 1.544.904.135, không nổ; ván 1037321 `popped`, `gate` "4", kết quả 3, `amount`
  10.000.000. Cửa nổ không theo kết quả đĩa; số đã nổ không có trong khung kết quả. Bàn 1310 chưa có lần nổ nào để đo.
- **Số đã nổ = hũ của ván liền trước** (đo cùng lần nổ đó): lịch sử hũ ghi ván 1037321 `amount` 1.544.904.135, cửa 4, lúc 13:43:04. Đúng bằng
  hũ ở kết quả ván 1037320, không cộng phần góp của ván nổ. Dòng này tới sau kết quả 85 giây, sớm hơn mức 5 phút ở trên.
  Lần nổ thứ hai cũng vậy (lead đo ở production, 27/12 16:01:42): ván 1037435, `eid` 2, `amount` 502.742.049 = hũ ở kết quả ván 1037434; dòng
  lịch sử tới sau 76 giây.
- Khung kết quả gốc của ván nổ còn hai ô chưa rõ nghĩa: `jPTp` = 1 và `tJpV2` = 0. Không đọc, không gửi.

`gate` là `eid` gốc của HITCLUB. Client của ta là client của họ nên cùng số với dây ở §2 và §3 (`LiveSourceGates`, có bài test giữ hai bên bằng nhau):

| Game | `eid` nguồn | Cửa luật | Chỗ đọc trong client |
|---|---|---|---|
| 2305 | 1 Tài · 2 Xỉu | 1 · 2 | `T100/TableCellLSHTaiXiuLive.ts:10`; `T099/PopupTXLiveLSHu.ts:15-21` (H = G) |
| 2306 | 0 = 4 Đỏ · 1 = 3 Đỏ 1 Trắng · 2 = 2 Đỏ 2 Trắng · 3 = 1 Đỏ 3 Trắng · 4 = 4 Trắng · 5 Chẵn · 6 Lẻ | 3 · 5 · 7 · 6 · 4 · 1 · 2 | G `T774/TableCellLSHXocDiaLive.ts:95-112`, H `T775` cùng dòng |

`eid` ngoài bảng: ghi lại, không hiện ở bàn, ghi Warning.

## 4. Sảnh

- Khi game đang mở, sảnh nghe khung Live 14000/14005/14006/14007, 15000/15005/15006/15007: `errC == 10005` ⇒ đánh dấu `qs_xocdia-102` /
  `qs_txgo-101` bảo trì, khác ⇒ bỏ (G `T589/LobbyViewController.ts:1655-1671`).
- **Icon hai game trên socket MINI** (zone `MiniGame`; L4d, lead cổng duyệt 15/12). Lệnh sảnh `[6, zone, "lobbyPlugin", {cmd: 10001}]` cho
  mọi người theo sau của sảnh theo game của nó (`ILobbyFollower`: Tài Xỉu thường của C8, rồi TX Live, rồi XĐ Live — `ZoneCommands.ForGenerationB`
  bọc 10001 và khai 10002 MỘT lần, kiểm lúc dựng); 10002 thôi theo; socket đóng ⇒ thôi theo (phiên huỷ mọi watch). Mỗi icon
  (`LiveGenerationBLobbyWatch`) nhận một khung ngay sau 10001, rồi một khung mỗi khi game đổi: công tắc, ván của ta mở, kết quả đã kể, bàn kể
  lần đầu — báo ở CUỐI lượt nhìn bàn của người kể, sau khi bàn "đã kể" được thay (đọc sớm hơn thì khung mở ván còn mang xúc xắc ván trước);
  khung trùng từng byte với khung vừa gửi thì bỏ.
  - **10003** `{gid: 10110, rmT?, r?, errC}` (`TaiXiuLiveBigSmallFrames.Lobby`). `rmT`: ms tới lúc nhà cái đóng cược, tính lúc gửi qua
    `TimeProvider`, chỉ khi ván đang nhận và còn > 0. `r {d1, d2, d3}`: xúc xắc ván mới nhất khi kết quả đã kể. Công tắc đóng ⇒ chỉ `gid` và
    `errC 10005`, kể cả trước khi có bàn. Không gửi `bs` (profile `isShowMoneyEntryBetTaiXiuLive` mặc định tắt: `T606/GameConfigManager.ts:396`
    cả hai client; `T606/MiniGameData.ts:66-84`). Client `T099/TXLiveMinigameNode.ts:164-187` (hai client y hệt): `rmT / 1e3` ⇒ đếm ngược
    (thiếu `rmT` ⇒ bỏ qua), `r` ⇒ hiện Tài / Xỉu, `errC` ⇒ `checkMaintenance` ở `:183` (G `T606/GameConfigManager.ts:677-691`, H `:669-683`:
    10005 ⇒ vào danh sách bảo trì, khác ⇒ ra).
  - **10004** `{gid: 10109, errC}` (`XocDiaLiveSevenGatesFrames.Lobby`): client chỉ đọc `errC` (G `T589/MiniGameNode.ts:900-901`, H `:895-896`).
- Bảng hũ sảnh 10000 `Js[]`: mỗi game một dòng khi công tắc game mở và bàn đã kể lần đầu (`ILiveGenerationBLobbyRow`, `LobbyJackpotRows.cs`):
  `{gid: 10110 | 10109, b: 0, J, lRs}`. `J` = quỹ như bàn vừa kể, 0 khi hũ tắt (dòng thiếu `J` thì `T588/JackpotContent.ts:56-58`, cả hai
  client, đưa `undefined` vào ô hũ). `lRs` = 10 kết quả mới nhất, cũ trước: 10110 tổng xúc xắc, 10109 `d1` (số đồng trắng)
  (`T589/LobbySoiCauManager.ts:48-130`). Chỉ ô Hitclub vẽ đường cầu; ô Go88 không có `soiCauData`.
- `urlNotifyTXLive` (sảnh hỏi REST mỗi 3 s, chỉ khi CHƯA đăng nhập): để trống ⇒ không gọi (G `LobbyViewController.ts:855-919`).

## 5. REST lịch sử cược

`GET {bet_history_url}/?from=<(trang−1)×9>&size=9&game_id=vgmn_110|vgmn_109`, header `X-TOKEN` — cùng tuyến đã có của socket mini
([`HOP-DONG-MINI-SLOT.md`](HOP-DONG-MINI-SLOT.md) mục 7, `T075/SlotLSCView.ts:57-76, 105-123`). Trả `{data: [{_source: {id, game_winlost,
game_stake, created_time, created_time_ts, game_your_bet, game_ticket_status, game_name, amount_after, tsId}, result: {dice1, dice2, dice3}}],
total}`. TX: `result.dice1..3`, `tsId == "1"` ⇒ nút chi tiết (`T101/LSCTXLiveItem.ts:12-56`). XĐ V1: ô bảng cũng đọc `dice1..3` và hiện
Tài / Xỉu (`T774/LSCXDLiveItem.ts:12-65`); popup không có cột "Kết quả" ⇒ câu 7 (đổi): không vá client, không gửi `result`, kết quả nằm
trong chữ `game_your_bet`, ô "Chi Tiết Chơi" (`LbCuaDat`) hiện NGUYÊN VĂN (`T774/LSCXDLiveItem.ts:15-19`).

**Tuyến (L4d):** `vgmn_110` ⇒ 2305, `vgmn_109` ⇒ 2306, đọc bằng `LivePlayerRoundReader` (tách từ `LiveBetStore.ReadPlayerRoundsAsync`,
SQL giữ nguyên từng byte; không giữ bộ nào đổi tiền): người chơi CHỈ lấy từ phiên, `size` chặn 1..10 và `from` 0..1 000 000 ở tuyến, bộ đọc
chặn 1..100. Các ván của chính người đó, mới trước, cả ván đang chơi. `_source`: `id` = số ván của Dealer (cái "#" người chơi thấy),
`created_time_ts` = lần cược đầu, `game_stake` = tổng cược, `game_winlost` = nhận về − cược (0 khi đang chơi và khi huỷ-hoàn),
`game_ticket_status` = `Running` khi đang chơi, `Win` / `Lose` / `Draw` theo `game_winlost` (huỷ-hoàn ⇒ `Draw`); không gửi `tsId`
(⇒ khác "1", không nút chi tiết), `game_name`, `amount_after`, `created_time`. `result {dice1..3}`: CHỈ TX, khi ván đã quyết toán trên
xúc xắc đọc được.

**`game_your_bet` của TX Live** (L4d, lead cổng câu 5; `SimmsJsonRest.TaiXiuLiveYourBet`): cùng hình với XĐ, cùng hàm chung
(`LiveYourBet`): dòng 1 `Đặt Tài <tiền>` / `Đặt Xỉu <tiền>` (chữ của luật, như ô viết ở `T101/LSCTXLiveItem.ts:43`); ván đã quyết toán ⇒
CHỈ dòng 1 (xúc xắc và Tài / Xỉu là của ô, `:22-43`); huỷ-hoàn ⇒ dòng 2 `Ván huỷ - Hoàn trả <tiền>`; đang chơi ⇒ dòng 2 `Chờ kết quả`.
Ô hiện nguyên văn (`:15-20`, rộng 450 khi không có `tsId`).

**`game_your_bet` của XĐ Live** (lead cổng 14/12; chữ: `SimmsJsonRest.XocDiaLiveYourBet`, ngay sau L4c; tuyến REST `vgmn_109` dùng nó từ L4d). Hai dòng, ngăn bằng `\n`; tiền viết `#,0` như lịch sử TX thường
(`SimmsJsonRest.History.Money`, "10,000"); không bao giờ có `#` (`clickButtonDetail` tách chữ theo `#`, `:57-65`); `tsId` khác "1".
- Dòng 1: một cửa ⇒ `Đặt <tên cửa> <tiền>`; từ 2 cửa ⇒ `Đặt N cửa: <tổng>`. Tên cửa đúng chữ `TableCellLSHXocDiaLive.ts:95-111`
  (`XocDiaLiveSevenGatesRules.GateWords`).
- Dòng 2: đã quyết toán ⇒ `Kết quả: <mặt> (Chẵn|Lẻ)` (mặt theo số đỏ: "4 Đỏ" … "4 Trắng"); ván huỷ-hoàn ⇒ `Ván huỷ - Hoàn trả <tiền>`;
  chưa xong ⇒ `Chờ kết quả`.
- Bề rộng (làn Client đời B Preview 14/12 trên popup thật `LSCViewXDLive` của cả hai client, MyriadPro-Bold 20, rộng 450 / 370 khi `tsId` "1",
  hàng cao 84): mọi chuỗi tới 13 chữ số đều đúng 2 dòng ở cả hai bề rộng; dòng kết quả dài nhất "Kết quả: 2 Đỏ - 2 Trắng (Chẵn)" 263 px;
  ở 370 dòng "Ván huỷ - Hoàn trả …" giữ 2 dòng tới 15 chữ số, 2^53 − 1 gãy thành 3 dòng nhưng vẫn trong hàng ⇒ không rút gọn tiền.
  Ảnh và kịch bản: thư mục `l2-xoc-dia-live` trong `C:\Hitclubgo88\Client\_anh-preview`.

### 5.1 Bảng xếp hạng của TX Live (28/12)

Nút cúp ở bàn (`onClickRank`: Go88 `T099/TXLiveController.ts:1381`, Hitclub `:1374`) mở popup chung `T611/PopupXepHangGame.ts` với gid
`vgmn_110`; XĐ Live không có nút này. Dây là dây xếp hạng của Tài Xỉu ([`HOP-DONG-TAI-XIU.md`](HOP-DONG-TAI-XIU.md) §6): tab "Tổng thắng" hỏi
`top/vgmn_110/{daily|weekly}/win`, tab "Săn hũ" hỏi `top-jp/vgmn_110/{daily|weekly}`. Tới 28/12 hai tuyến không biết gid này nên popup luôn trống.
- **Tổng thắng**: `LiveWinnersReader` (tách từ `LiveBetStore.ReadTopWinnersAsync`, câu SQL giữ nguyên): nhận về − cược của các ván đã quyết
  toán trong ngày / tuần, chỉ ai lời; ván huỷ-hoàn không tính; bỏ tài khoản thử, đám đông và tài khoản đã đóng.
- **Săn hũ**: phần chia của các lần nổ (`game.jackpot_share`, §3.4), như ba game có hũ khác.
- **Người ảo**: dòng 2305 trong cài đặt bot, V1127: 20 người mỗi ngày, người dẫn đầu cuối ngày 200–800 triệu, tab hũ bằng một phần tư
  ([`THIET-KE-QUAN-LY-BOT.md`](../../THIET-KE-QUAN-LY-BOT.md) §16.4); chỉnh ở trang admin Bot.

## 6. TV

`setTVUrl()` chạy mỗi lần mở game (G `TXLiveController.ts:117`; `T774/XDLiveController.ts:369`) và dựng
`homeUrl + urlHtml + "?token=" + <access token> + "&enableSound=…" + … + "&zoneName=…"` (G `TXLiveController.ts:1233-1272`;
`XDLiveController.ts:1538-1577`). Không có `livestreamGames[gid]` ⇒ `urlHtml` rỗng ⇒ iframe mở trang chủ của cổng với token trong query;
có mục mà thiếu `urlHtml` ⇒ `undefined.includes` ném. Vá client L1 (14/12): không có mục thì ẩn TV, không tải gì.

**Hai bàn có hình từ 27/12** (chủ: "giữ trọn HITCLUB", vào game là phát luôn). Hồ sơ gửi `livestreamGames` cho `vgmn_110` và `vgmn_109`
(`SimmsJsonLiveTv.Games`), `urlHtml` là trang của api `/live/tv/tv.html?game=2305|2306`; client nối `&token=…&jwt=…` vào sau.

- `tv.html` (cùng origin với cổng) xoá hai mã đăng nhập khỏi địa chỉ của nó, không đọc, không gửi đi đâu; vẽ lớp chờ, tên người chia và quà
  tip theo lời client (`sendDataWebview`: `showDealerName`, `addEffectTipBuble` với `iId` 1–13); các lời khác bỏ qua.
- Hình nằm trong khung con `picture.html` **không có origin** (`sandbox="allow-scripts"`), chạy trình phát của nanocosmos và mở socket tới máy
  chủ phát lại của bên thứ ba (`txhit`, `xdhit`): nguồn, cách tìm ra và rủi ro ở `backend/src/Platform.Api/Dialects/SimmsJson/LiveTv/SOURCES.md`.
  Cửa cổng cho riêng trang này một CSP (`@genbTvPicture`); CSP của các trang còn lại không đổi.
- 🔴 Đừng nối thẳng từ `tv.html`: khung không origin là thứ giữ cho mã bên ngoài không đọc được phiên đăng nhập và máy chủ kia không biết tên
  miền của cổng.
- Máy chủ kia tắt ⇒ TV báo đang kết nối lại và thử thưa dần (2 giây tới 60 giây). Ván, cược, hũ không đọc gì ở đây.
- 🔴 **Im từ 29/12** (chủ báo 01:25; đo lúc 01:30 và 02:50): cả năm máy `plz1`…`plz5` mở socket được mà không gửi byte nào, ở cả hai bàn. Trang
  nguồn đã dời từ `v.hitclubs.irish` sang `v.hitclubs.guru`; mở chính trang đó cũng trống. Lỗi ở nguồn, mã của ta không đổi; nguồn phát lại thì
  TV tự hiện. Đổi máy chủ thì sửa hai chỗ: `picture.js` và CSP `@genbTvPicture`.
- Đo 27/12 trên Chrome: từ lúc mở tới khung hình đầu 6,7 giây (2305) và 9,9 giây (2306), phần lớn là chờ khung khoá của luồng; người chơi đã
  chạm trang thì có tiếng ngay, chưa chạm thì phát câm và có nút loa.

## 7. Lỗi và bảo trì

- `[5, {cmd: 1, c, mgs}]`: `T589/MiniGameNode.ts:943-968` hiện `mgs` trong popup; `c` 3001 (hết giờ cược) và 3010 im lặng; "Lỗi khi thực hiện
  số dư" đổi thành "Bạn không đủ số dư". Mã: 3001, 3006 thiếu tiền, 3007 đá, 3010 (`T084/GameLiveBaseData.ts:11-15`).
- Cược bị từ chối (hết giờ theo đồng hồ server, vượt trần, cấm giữ hai cửa TX, ván không còn nhận) ⇒ cmd 1 với mã và chữ; không ghi gì.
- Game đóng công tắc (chốt câu 6): 15002 / 14002 / 14010 ⇒ cmd 1, không ghi gì; các khung 15000 / 14000 / 15005 / 15006 / 15007 mang `errC 10005`.
- Mã cmd 1 của hai game (L4b, L4c, `LiveGenerationBWords.For`; mã thiếu tiền là của game: `ILiveGenerationBGame.Refusal`):
  - 3001 "Đã hết thời gian đặt cược." (client im): hết giờ theo đồng hồ server, `sid` không phải ván đang nhận, ván không còn nhận, thân hỏng;
  - 3006 "Bạn không đủ số dư": thiếu tiền, vượt trần cửa / ván (như Sunwin `TaiXiuLiveWords`) — CHỈ TX. XĐ gửi 3000 với cùng chữ: trên 3006 /
    3007 trang XĐ rời bàn (`T774/XDLiveController.ts:620-626`; lead cổng, 14/12);
  - 3000 (mã của ta, client hiện popup): dưới mức 1 000, giữ hai cửa (TX), phiên đăng nhập hết, quá nhanh, bận, người bị cấm game (cổng G1, trước
    bộ xử lý); ván của ta bị huỷ thì người đã cược nhận "Phiên #sid đã bị huỷ do sự cố. Tiền cược đã được hoàn lại.";
  - 10005 với chữ bảo trì: công tắc đóng, hoặc host chưa đọc được công tắc (đọc lỗi ngay từ đầu ⇒ đóng).
- Công tắc là chốt DUY NHẤT ở lệnh cược: lô cược của lõi không đọc nó (chỉ bộ lái ván đọc trong SQL khi mở ván). Người kể đọc qua
  `GameSwitchCache` mỗi 2 s; đổi trạng thái ⇒ một 15007 mang `errC` mới tới mọi trang. Một lần đọc lỗi SAU khi đã đọc được "mở" thì giữ "mở"
  (ngữ nghĩa của `GameSwitchCache`); bộ lái vẫn không mở ván mới vì tự đọc trong SQL.
- Tip 15017 / 14017 (§2.4): từ chối bằng 3000 kèm chữ; món lạ im; nhận thì không trả (dòng tip `c` 999 kể cho cả phòng).
- Lệnh Live không khai báo (15009, 15010, 15015, 15016, 15018, 14018): bỏ qua như mọi lệnh lạ của host (không trả).
- `errC 10005` (§0 câu 6): TX popup "Tài xỉu livestream đang bảo trì, vui lòng quay lại sau." khi profile `isNeedCheckMaintainTxLiveFromServer`
  (mặc định bật); XĐ "Xóc đĩa livestream đang bảo trì, vui lòng quay lại sau."; hết bảo trì ⇒ client tự 15012 + 15000.

## 8. Bẫy client (giữ)

- G không bao giờ gọi callback đóng socket Live của game (`WSLiveGamesHandle.ts:109-117` bọc hàm trong hàm); H gọi.
- Gửi khi socket chưa mở thì mất im (`WSLiveGamesHandle.ts:74-79`).
- `dI` của tip luôn −2; TV TX đọc cờ subprotocol của gid XĐ (G `TXLiveController.ts:1239`).
- Chat TX Live: dòng chứa "txl" bị client tách làm dòng xúc xắc không kiểm (`T101/TXLiveChatController.ts:111-115, 286-287`); không có dấu
  cách thì ném. Ta gửi "txl" thành "TXL" ở 15008 và `cH` (`TaiXiuLiveBigSmallGame.ShownChat`). Chat XĐ Live không có bẫy đó: dòng đi
  nguyên văn (`T774/ChatXDLiveController.ts:205-237`). Luật phòng chat 2305 và 2306 (`LiveGenerationBHosting.ChatRules`): không đòi số dư
  tối thiểu, dài tối đa 40 (`mLC` 40).

## 9. Ngoài phạm vi L4

Xóc Đĩa Live V2 (`vgmn_111`); các lối TechPlay (`socketTechPlay`, khoá `"create-game"`,
`"game-result"`…, tiền × 1 000) và plugin mini `taiXiuLiveTipPlugin` / `xocDiaLiveTipPlugin`; REST cũ `urlTXLive` / `urlXDLive`; 15100 / 14100 (hũ tăng giữa ván): không gửi, quỹ chỉ đổi khi ván có kết quả nên 15006 / 14006 đã mang số mới.
- `socketTechPlay` không dùng: profile để `""` (vá C-1 của làn Client đời B). Ô sảnh của 2305 / 2306 là loại `LiveMini`
  (`assets/_frompack/configLobby_3b7c5b6e.json`: G `:754, :782`; H `:800, :832`), chốt mở game chỉ hỏi mạng (`T589/LobbyGameLaunchHandler.ts:139-144`);
  chỉ loại `Live` (`:133-138`) đòi socket TechPlay mở. Profile gửi `configLobby` rỗng ⇒ sảnh dùng ô đóng gói (`T589/LobbyViewController.ts:328-331`).
  Đừng trỏ `socketTechPlay` về `/ws/live`: TechPlay nói giao thức khác (`T642/WSTechPlayHandle.ts:59-64`).

## 10. Sửa ghi chú cũ

Gói soát L2b (14/12) ghi "client TX Live nhân tiền × 1 000 (`G:T099/TXLiveController.ts:255, 474`)" — **sai**: hai dòng đó thuộc lối
TechPlay cũ (`totalAmount`, `betType` "BIG" / "SMALL"); lệnh 15002 gửi `b: inputingMoney` nguyên (`T099/TXLiveRequestHandle.ts:44-53`) [ĐỌC].
