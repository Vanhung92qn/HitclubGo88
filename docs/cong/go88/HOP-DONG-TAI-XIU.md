# Hợp đồng dây — Tài Xỉu đời B (Go88, Hitclub; gid 100)

Ngày: 2026-12-12 · Trạng thái: HIỆN HÀNH — dây của socket mini và Tài Xỉu (gid 100) trong client đời B (Go88, Hitclub), và chỗ khác
hợp đồng Sunwin.

Mục lục: 1 Socket mini · 2 Lệnh client gửi · 3 Khung server gửi · 4 Nhịp ván · 5 Số dư: `317` trên socket card · 6 REST · 7 So với
Sunwin · 8 Hitclub khác gì · 9 Câu hỏi mở · 10 Ba game cùng socket

**Nguồn:** mã client Go88 `H:\out\go88_moi_PROJECT`, nhánh `cocos-2.4`, HEAD `8b2a3558f`, gốc `assets/scripts/`. Hitclub
(`H:\out\hitclub_PROJECT`, HEAD `5cde3ad30`) có cùng các tệp này, chỉ khác số thư mục module (handler socket ở `T643/` thay cho `T642/`);
phần khác thật ở mục 8. Ký hiệu:
- **[TỰ ĐỌC]** — người lập đã mở dòng đó ngày 2026-12-12;
- **[AGENT]** — lượt trinh sát chỉ-đọc cùng ngày đọc và dẫn dòng;
- **[SUY]** — rút từ hai loại trên, chưa kiểm.

Hợp đồng Sunwin của cùng game: `../../HOP-DONG-TAI-XIU.md`. Tệp này ghi dây đời B đầy đủ, vì có quá nhiều chỗ khác nhỏ; bảng
đối chiếu ở mục 7. Đăng nhập REST, cấu hình khởi động và socket card: `HOP-DONG-DANG-NHAP.md` trong thư mục này (bước 0.5 của
`../KE-HOACH-HITCLUB-GO88.md`).

Viết tắt (dưới `assets/scripts/`):

| Viết tắt | Tệp | Viết tắt | Tệp |
|---|---|---|---|
| WHB | `T642/WSHandlerBase.ts` | TXC | `T095/TXController.ts` |
| WMH | `T642/WSMiniGamesHandle.ts` | TXN | `T095/TXMinigameNode.ts` |
| WCH | `T642/WSCardGameHandle.ts` | TKP | `T097/TKPTX.ts` |
| MCH | `T642/MessageCardGameHandler.ts` | CHC | `T097/ChatController.ts` |
| WSC | `T020/WebSocketConnecter.ts` | LSH · ILSH | `T097/PopupTaiXIuLSHu.ts` · `T097/ItemLSHuTaiXIu.ts` |
| GCM | `T606/GameConfigManager.ts` | PXH | `T611/PopupXepHangGame.ts` |
| GPM | `T606/GamePlayManager.ts` | MGN | `T589/MiniGameNode.ts` |
| TRH | `T096/TaiXiuRequestHandler.ts` | LSC | `T589/LobbySoiCauManager.ts` |
| BS | `T070/BaseScene.ts` | | |

## 1. Socket mini

| Hạng mục | Dây | Nguồn |
|---|---|---|
| URL | `server_vg.mini_game.uri` của cấu hình khởi động (socket card: `server_vg.card_game.uri`); chế độ dev đè bằng `socketMini` / `socketCard` | GCM:808-825 [TỰ ĐỌC] |
| Subprotocol | Cờ `server_vg.mini_game.isSubProtocol`. Bật và có `jwToken` ⇒ `new WebSocket(url, ["jwt", jwToken])`; tắt ⇒ không subprotocol, không token. Android native, cờ bật: token đi bằng `url?token=<jwToken>`. `jwToken` là `data[0].token2` của REST đăng nhập | GCM:826-828, WSC:29-39 [TỰ ĐỌC]; GPM:545 [AGENT] |
| Mã hoá | Chỉ JSON văn bản: nhận bằng `JSON.parse(e.data)` | WHB:419 [TỰ ĐỌC] |
| Mở khi nào | Ngay sau khi socket card đăng nhập xong, nếu socket mini chưa mở hoặc chưa đăng nhập | WCH:252-261 [TỰ ĐỌC] |
| Đăng nhập | `[1,"MiniGame","","",{"agentId":"1","accessToken":<token>,"reconnect":false}]`; `token` là `GamePlayManager.token` (= `data[0].token` của REST) | WCH:256-261 [TỰ ĐỌC] |
| Zone | `"MiniGame"`; đăng xuất `[2,"MiniGame"]`, trước đó gửi lệnh huỷ đăng ký sảnh (`lobbyPlugin`) | WMH:49-51, 59-61, 94-100; WHB:377-380 [TỰ ĐỌC] |
| Ping | Mỗi 5 s gửi **chuỗi** `["7", "MiniGame", "1",N]`: type `"7"` và `"1"` là chuỗi, N là số tăng dần từ 1. Socket card gửi `["7", "Simms", "1",N]` | WMH:41, 45; WCH:63; WHB:481-490 [TỰ ĐỌC] |
| Pong | Client nhận khung có `[0] === 6` (lệnh `switch` so bằng `===` ⇒ type phải là **số**); lưu `[2]` vào `pongIndex` mà không dùng ở đâu | WHB:459-462, 491-499; MCH:16-23 [TỰ ĐỌC] |
| Mất kết nối | Sau mỗi ping, 10 s không có khung nào (pong hay khung khác) ⇒ client đóng socket rồi tự nối lại | WHB:51, 88-91, 99-100, 467 [TỰ ĐỌC] |
| Khung xuống | `[5,{cmd,…}]` vào `onExtensionResponse`; type 2, 3, 4 cũng được xử lý | WHB:450-466 [TỰ ĐỌC] |
| Attestation | Khung type 8/9 (WHB:7-8 [TỰ ĐỌC]) chỉ dùng khi trang có biến toàn cục `fb2.sa`: server không cần làm | WHB:170-226 [AGENT] |

**Trả lời đăng nhập** (WHB:388-399, 423-449 [TỰ ĐỌC]) — client đọc theo thứ tự:
1. Khung rỗng hoặc chỉ một phần tử ⇒ thất bại.
2. `[2] == 105` ⇒ token hết hạn (gọi `tokenExpireCallback`).
3. `[2] == 104` ⇒ bảo trì: hiện `[5]` (có câu mặc định) và đóng socket.
4. `[1]` truthy ⇒ thành công, bắt đầu ping.
5. Còn lại ⇒ thất bại; `[5]` không rỗng thì lưu làm câu thông báo. Socket mini thất bại thì tự đóng và nối lại (WMH:89-93).

Khung `[1,true]` của Sunwin thoả bước 4 [SUY từ dòng trên].

**Client gửi lẫn số và chuỗi** (TRH:19-74 [TỰ ĐỌC]):
- type là chuỗi `"6"` ở Tài Xỉu và Trên Dưới, là số `6` ở sảnh (WMH:96, 113 [TỰ ĐỌC]) và slot [AGENT: `T075/SlotRequestHandle.ts:20-150`];
- `cmd` và `aid` là chuỗi ở `1007` và `1013`; `sid` là chuỗi ở `1007`.

Server phải nhận cả hai dạng. Bộ đọc khung hiện tại của ta đòi type là số (`FrameValues.TryInteger`, `SocketConnection.ReadFrame`) ⇒
sẽ đóng socket 1007 ngay ở khung ping đầu tiên.

**Cờ đăng ký của client:**
- Client chỉ gửi `1005` khi cờ "đã đăng ký" đang tắt, trừ lần ép (TRH:34-39).
- Cờ bật khi nhận câu trả lời `1005` (WMH:151; TXC:673), tắt khi gửi `1006` (TRH:40-43) và khi socket đóng hay lỗi (WMH:68-82).
- Mỗi lần socket mini đăng nhập xong, client ép gửi lại `1005` nếu cửa sổ Tài Xỉu đang mở, và luôn ép gửi `10001` (WMH:119-137).

[TỰ ĐỌC] cả đoạn.

**Khung chung của socket mini:**

| cmd | Ô đọc | Nghĩa | Nguồn |
|---|---|---|---|
| 1 | `c`, `mgs` | Lỗi. `mgs` rỗng ⇒ **không hiện gì**. `c=1005` ⇒ toast trong cửa sổ Tài Xỉu; `c=2001` ⇒ trong cửa sổ MD5; giá trị khác ⇒ `checkGameErrorMsg(c,mgs)` của game đang mở (Tài Xỉu: `c=1001` mở khoá nút cược), rồi popup chung. Chuỗi "Lỗi khi thực hiện số dư" bị đổi thành "Bạn không đủ số dư" | MGN:943-968; `T589/BaseUIMinigameNode.ts:71-72`; TXC:213-214 [AGENT] |
| 7 | `t`, `message`, `mms` | `t` = bảo trì socket (12) ⇒ popup "THÔNG BÁO" với `message` | WMH:151-158 [TỰ ĐỌC]; giá trị 12: `T063/GameDefine.ts:271` [AGENT] |
| 10 | `mgs`, `params` | Tin phát chung (broadcast) | WMH:144-150 [TỰ ĐỌC] |
| 10000 | `Js[]` = `{gid,b,aid,J,ae,mpt,lRs}`; `JsKt` khi `Js` rỗng | Hũ ở sảnh. Với gid 100, `lRs` là danh sách tổng xúc xắc (> 10 là Tài) vẽ soi cầu trên icon sảnh | WMH:151, LSC:49-60, 102-118 [TỰ ĐỌC]; `MiniGameData.ts:110-133` [AGENT] |
| 10001 | — | Đặt cờ "đã đăng ký sảnh" | WMH:151 [TỰ ĐỌC] |

Soi cầu trên icon sảnh không lộ kết quả sớm: Tài Xỉu đóng cổng ở `1003` và mở lại ở `1002` hay ảnh chụp gS 2; trong lúc đóng, `lRs` mới
được giữ lại, mở cổng mới vẽ (TXC:677, 710-722; LSC:49-60, 153-161 [TỰ ĐỌC]). Cổng đó chỉ giữ khi cửa sổ Tài Xỉu đang mở; cửa sổ đóng thì
icon vẽ ngay khi khung tới.

Dòng 100 của `10000` server gửi (Pha 3 C6, 2026-12-14; lead duyệt):
- `{gid:100, b:0, aid:1, J, lRs}`, sau các dòng slot và Trên Dưới.
  - `b` 0: không chỗ đọc nào lọc dòng 100 theo `b`. `mucCuoc` của dòng Tài Xỉu trong bảng hũ là chuỗi rỗng (`T588/JackpotContent.ts:41-44`),
    `jackpotKeys` của TAIXIU là `[]` (`T588/JackpotConfigManager.ts:86-88`; LVC:1098-1108).
  - Client giữ một dòng cho mỗi cặp (`b`, `aid`) (MGD:102-133) ⇒ `b` và `aid` cố định để mọi lần gửi ghi đè đúng một dòng.
- Chỉ có dòng khi **công tắc hũ 100 bật** (`JackpotSwitch`, đọc lúc host khởi động) **và** game 100 mở. Hũ tắt ⇒ không dòng 100 ⇒ icon
  Hitclub không có soi cầu. Không gửi dòng thiếu `J`: MGD gán `jackPot = undefined`, bảng hũ và icon không kiểm. Soi cầu khi hũ tắt để C8 nếu cần.
- `J` = số hũ như game đã kể (`TaiXiuJackpotHistoryStore.ReadShownPoolAsync`): ván nổ chưa quyết toán ⇒ tiền nổ, không phải mầm ván đó để lại.
- `lRs` = tổng xúc xắc của **10 ván ĐÃ quyết toán** gần nhất, cũ → mới. 10 là số ô của `LobbySoiCauGameIcon` trong prefab sảnh Hitclub
  (`_frompack/NewLobby`, `icons` 10); client lấy các phần tử cuối (`updateData`). 🔴 Không lấy ván mới khoá: xúc xắc đã có nhưng cửa sổ
  còn lắc ~4 s sau `1003`, mà icon vẽ ngay (lead 14/12; cùng loại lộ C4b đã đóng cho số hũ). Ván quyết toán ~9 s sau khoá.
- Đẩy lại ở nhịp đọc 2 s của bơm hũ sảnh khi số hoặc `lRs` đổi (cùng nhịp với dòng slot).
- Go88: sảnh đóng gói không có `soiCauData` (`_frompack/configLobby`) ⇒ không có soi cầu, `lRs` không ai đọc. Hitclub có soi cầu cho
  `vgmn_100` (`jackpotGameID` 100).

## 2. Lệnh client gửi: `["6","MiniGame","taixiuPlugin",{…}]`

| cmd | Thân | Gửi khi | Nguồn |
|---|---|---|---|
| 1005 | — | Mở cửa sổ Tài Xỉu; sau mỗi lần đăng nhập socket mini **chỉ khi cửa sổ đang mở**; khi trang lấy lại focus. Theo cờ đăng ký (mục 1) | TRH:34-39, WMH:127-131 [TỰ ĐỌC]; TXN:99, 136-140 [AGENT] |
| 1006 | — | Đóng cửa sổ (huỷ đăng ký) | TRH:40-43 [TỰ ĐỌC]; TXC:406 [AGENT] |
| 1000 | `b` (tiền cộng dồn các phỉnh), `sid` (phiên đang hiện), `aid:1`, `eid` (1 Tài, 2 Xỉu), `sqe` (bool: chế độ nặn), `a` (bool: tất tay, `b == gold`) | Bấm "Đặt" | TRH:22-33 [TỰ ĐỌC]; TXC:551-590 [AGENT] |
| 1007 | `{"cmd":"1007","sid":"<n>","aid":"1"}` — cả ba là **chuỗi** | Nút thống kê (`sid` = phiên hiện tại − 1); nút `<` `>` trong popup | TRH:54-61 [TỰ ĐỌC]; TXC:466-476, TKP:332-341 [AGENT] |
| 1011 | `mgs` | Gửi chat. Client **không tự hiện** dòng của mình: chờ server gửi lại | TRH:47-53 [TỰ ĐỌC]; CHC:128-133 [AGENT] |
| 1013 | `{"cmd":"1013","aid":"1","L":1,"S":<trang − 1>}` | Lịch sử nổ hũ, chỉ khi nhãn hũ không rỗng. `L:1` ⇒ mỗi trang một lần nổ; popup luôn coi như có 100 trang | TRH:62-74, TXC:1608-1616, LSH:47-53 [TỰ ĐỌC] |
| 1009 | `{"cmd":1009,"L":13,"aid":1}` | **Không ai gọi** (`getBetHistory`): lịch sử cược đi REST (mục 6) | TRH:19-21 [TỰ ĐỌC]; không có lời gọi [AGENT] |

Plugin sảnh `lobbyPlugin` (type là số `6`): `10001` (đăng ký) sau mỗi lần socket mini đăng nhập (WMH:111-121, 136 [TỰ ĐỌC]) và khi vào
sảnh; `10002` (huỷ) khi rời sảnh và trước khi đăng xuất socket mini (WMH:59-61, 94-100 [TỰ ĐỌC]; số lệnh và chỗ gọi ở sảnh:
`T589/LobbyViewController.ts:820, 1034` [AGENT]).

Client tự chặn trước khi gửi `1000` [AGENT: TXC:555-563, 607-615]:
- đang chờ trả lời cược ⇒ khoá tối đa 3 s;
- ván chưa mở cược ⇒ "Phiên mới chưa bắt đầu!";
- chưa chọn tiền ⇒ "Vui lòng nhập tiền đặt!";
- `gold < 1000` ⇒ "Bạn không đủ số dư";
- vượt `gold` ⇒ hạ về `gold` (tất tay).

## 3. Khung server gửi

Mọi khung là `[5,{cmd,…}]`. Client bỏ qua khung khi thân là `null` (TXC:670 [TỰ ĐỌC]).

### 3.1 `1005` — ảnh chụp

Đọc ở TXC:672-707, `resetSession` TXC:821-860 và `updateBetInfo` TXC:950-1003 [TỰ ĐỌC].

| Ô | Kiểu / ví dụ | Nghĩa |
|---|---|---|
| `cH` | `[{fu,mgs,dn?,uid?}]` | **Bắt buộc là mảng** (`loadChatHistory`). `fu` phải là chuỗi (CHC:201-209, 232, 251-252 [AGENT]) |
| `sid` | 1201 | Phiên hiện tại |
| `gS` | 1 · 2 · 3 | 1: chỉ vẽ lịch sử. 2: đang nhận cược. 3: đang hiện kết quả |
| `rmT` | ms | gS 2: thời gian cược còn lại. gS 3: thời gian tới phiên sau |
| `tFB`, `tFP` | ms | Độ dài pha cược và pha trả |
| `htr` | `[{sid,d1,d2,d3}]`, cũ → mới | Lịch sử. Ở gS 3 phần tử **cuối** là phiên này |
| `hst` | `[{s:1201,d:"345"}]` | Dạng thay cho `htr`; có thì được ưu tiên |
| `d1`, `d2`, `d3` | số; chỉ ở gS 3 | **Có**: lịch sử = `htr` bỏ phần tử cuối, hiện xúc xắc ngay, vẽ `gi`. **Không có**: client lấy phần tử cuối làm kết quả, **không vẽ lại lịch sử và tổng cược** ⇒ ở gS 3 luôn gửi |
| `gi` | `[{aid:1,B:{tB,tU},S:{tB,tU},b?:{eid,v,GX?}}]` | `B` Tài, `S` Xỉu (cả hai bắt buộc); `tB` tiền, `tU` số người. `b` là cược của chính người nhận (`eid` 1 Tài). Ở gS 3, `b.GX` khác 0 thì client hiện "+GX" một lần mỗi phiên. Icon sảnh đọc `gi[0].B.tB` (TXN:220 [AGENT]) |
| `tJpV` | số, tuỳ chọn | Nhãn hũ. Không có thì nhãn giữ chữ mặc định của prefab |
| `ag`, `ac`, `fbn`, `fba` | — | Đọc rồi chuyển vào `resetSession`, không dùng |
| `enableEvent`, `eventMgs`, `eventUrl` | tuỳ chọn | Banner sự kiện |

### 3.2 `1002` — phiên mới

`{sid}` (TXC:708-717 [TỰ ĐỌC]): bắt đầu ván mới, mọi nhãn tiền về 0, client tự đếm `tFB` từ lúc khung tới, gọi REST lấy top
(mục 6). Toast "Phiên mới." khi số đếm bằng `tFB` [AGENT: TXC:1047-1057, 1080-1092].

### 3.3 `1004` — tiền

Đọc ở TXC:754-767 và `updateResultMoney` TXC:1366-1443 [TỰ ĐỌC].

| Ô | Kiểu | Nghĩa |
|---|---|---|
| `G` | số | Cờ "có phần cá nhân": không có ⇒ mọi ô cá nhân bị coi là 0 |
| `GX` | số | Tổng ván trả về. Sau 7,5 s client hiện `GX − gR`, một lần mỗi phiên; ở chế độ nặn thì để tới lúc lộ (TXC:1185-1188) |
| `gR` | số | Hoàn cân cửa: hiện "+gR" ngay, cả ở thanh trên (0 thì bỏ qua) |
| `gB` | số | Tổng đã cược; nhãn "cược của tôi" hiện `gB − gR` |
| `gBB` | số | Tổng **mỗi** cửa sau khi cân |
| `C`, `CX`, `cR`, `cB`, `cBB`, `ag`, `ac` | tuỳ chọn | Tài sản thứ hai |

Khung này tắt cờ "đang chơi" của client. Nó phải tới **trước** `1003`: toast "Trả Tiền Cân Cửa." của `1003` chỉ hiện khi người nhận
không thắng, mà cờ thắng được tính ở đây (TXC:1107-1109, 1419 [TỰ ĐỌC]).

### 3.4 `1003` — kết quả

Đọc ở TXC:718-743 [TỰ ĐỌC].

| Ô | Kiểu | Nghĩa |
|---|---|---|
| `d1`..`d3` | 1–6 | Xúc xắc; Tài khi tổng > 10 |
| `tJpV` | số | Gán **vô điều kiện** (TXC:729), và lúc lộ nhãn hũ chạy tới số này (TXC:1193-1196) ⇒ **luôn gửi**; thiếu thì nhãn chạy tới NaN [AGENT: `GameUtils.ts:342-357`] |
| `iJp` | bool | Có nổ hũ ⇒ hoạt cảnh rồng lúc lộ xúc xắc (TXC:730, 1197-1199, 1214-1227 [TỰ ĐỌC]) |
| `jpV` | số | Chỉ cất, không dùng (TXC:731; biến `jackpotValueUseran` chỉ được gán [TỰ ĐỌC]) |
| `gBB` | số | Khác 0 ⇒ đặt tổng hai cửa |
| `tUB`, `tUS` | số | Số người Tài / Xỉu; chỉ dùng khi có **cả hai** khoá |

Nhận `1003`, client khoá nhãn số dư (`isCanGetREFRESH_MONEY = false`) tới lúc lộ xúc xắc (mục 5).

Ván nổ hũ (từ C4a; luật ở `../../THIET-KE-HU.md` §13.8): `d1..d3` là xúc xắc mẫu — 6-6-6 khi nổ cửa Tài, 1-1-1 khi nổ cửa Xỉu; `tJpV` là
số của dòng quỹ đã về mầm. Server gửi `iJp` và `jpV` ở **mọi** `1003` (C4b): ván nổ ⇒ `true` và tiền nổ (cả hũ, cùng một số cho mọi
người nhận); ván thường ⇒ `false` và `0`. Ván tự nổ theo luật (Phiếu B M3, 17/12) đi đúng như lần nổ admin: cùng `iJp`, `jpV`, `tJpV`,
xúc xắc vốn đã là mẫu. Dây không đổi.

### 3.5 `1000` — xác nhận cược; `1008` — tổng

`1000` (TXC:744-753 [TỰ ĐỌC]; TXC:1307-1351 [AGENT]):

| Ô | Kiểu | Nghĩa |
|---|---|---|
| `aid` | 1 | Phải trùng `aid` đang chọn |
| `eid` | 1 · 2 | 1 Tài, giá trị khác là Xỉu |
| `tB` | số | Cược của người nhận ở cửa đó; > 0 ⇒ toast "Đặt cược thành công!" |
| `tEB` | số | Tổng của cửa |
| `tU` | số | Số người của cửa; `-1` = giữ nguyên |
| `ab` | — | Đọc rồi bỏ: hàm nhận nó rỗng (TXC:752, 1352 [TỰ ĐỌC]) |

Khung này mở khoá nút cược và không mang `sid`.

`1008 {gi}` (TXC:768-771, 984-999 [TỰ ĐỌC]): cập nhật tổng tại chỗ. Có `b` thì đặt cược của người nhận; **không có `b` thì giữ
nguyên**, không về 0. Khung cho một `aid` client chưa có (chưa nhận `1005` nào) bị bỏ.

### 3.6 `1011` — chat

Đọc ở TXC:772-799 [TỰ ĐỌC].

| Ô | Kiểu | Nghĩa |
|---|---|---|
| `tst` | tuỳ chọn | Không rỗng và trùng `tst` của dòng ngay trước ⇒ dòng bị **bỏ** |
| `c` | 0 | `0` (số, so bằng `===`) = dòng người chơi. Khác hoặc thiếu ⇒ dòng hệ thống chữ đỏ, chỉ hiện `mgs` |
| `fu` | chuỗi; bắt buộc khi `c:0` | Tên người viết (`localeCompare` ⇒ phải là chuỗi). Trùng tên hiển thị của người nhận ⇒ màu "của tôi" |
| `mgs` | chuỗi | Nội dung |
| `uid` | tuỳ chọn | Tô màu theo top 20 khi cấu hình bật `isChatTxIdOk` |

### 3.7 `1007` — thống kê phiên

Đọc ở TXC:800-814 [TỰ ĐỌC]; TKP:117-202 [AGENT].

| Ô | Kiểu | Nghĩa |
|---|---|---|
| `sid` | số, **bắt buộc** | `sid ≥` phiên đang hiện ⇒ "Phiên chưa kết thúc". Câu trả lời "chưa kết thúc" của Sunwin (`{ended:false}`, không `sid`) đi tiếp vào popup với `bs` rỗng [SUY: TypeError] |
| `ended` | bool | `false` ⇒ hiện chữ báo lỗi thay xúc xắc (bảng cược vẫn vẽ) |
| `bs` | mảng, **bắt buộc** | Mọi lượt cược: `eid` (số; `=== 1` là Tài), `b`, `rf`, `crt` (ms), `dn` (tuỳ chọn, cắt ở 14 ký tự). Client tự cộng tổng; 7 dòng mỗi trang [AGENT: TKP:37, 142-160] |
| `d1`..`d3` | số | Xúc xắc |
| `st` | ms Unix | Hiện "#sid (HH:MM:SS)" |

### 3.8 `1013` — lịch sử nổ hũ

TXC:815-817, LSH:40-53 [TỰ ĐỌC]; ILSH:18-89 [TỰ ĐỌC, C4b]. Hitclub: cùng hai tệp, chỉ khác đường import.
- `jpL` rỗng hoặc thiếu ⇒ toast "Chưa có lịch sử nổ hũ"; chỉ khung `1013` gỡ lớp "đang tải" (TXC:816).
- `pBig`, `pSl` ⇒ % Tài = `100·pBig/(pBig+pSl)`, in bằng `toString()` (không làm tròn) cạnh chữ "Nổ Tài:"; cạnh "Nổ Xỉu:" là 100 trừ
  số đó (LSH:41-44). Hai ô này chỉ hai popup đọc: LSH và LSH5 của MD5 (grep `pBig` / `pSl` cả hai client, 18/12).
- Mỗi mục `jpL`: `sid`; `eid` là chữ, so (sau khi thường hoá) với "tài" (ILSH:26); `tB` (chỉ hiện khi khác 0, in thô, ILSH:37-42);
  `tJpV` tiền nổ (ILSH:43); `us[]{u,jpV,tB?}` (client tự sắp theo `jpV`, hiện 20 dòng, nút "Xem thêm" hiện nốt, ILSH:44-61, 90-100);
  `T` chuỗi giờ, in thô (ILSH:84).
- Popup luôn tưởng có 100 trang (LSH:47-50) và hỏi trang `S` với `L:1` (LSH:51-53).

Server (C4b, `TaiXiuJackpotHistoryCommand`, ngân sách chung với `1007`):
- Đọc `aid` = 1 (chữ hoặc số), `L` (1–100), `S` ≥ 0; dạng ngắn không có `L`, `S` (TRH:62-74, không màn nào gửi) = 100 lần nổ đầu.
  Yêu cầu sai, vượt ngân sách, lỗi DB ⇒ `{cmd:1013, jpL:[]}`.
- Chỉ lần nổ của ván **đã quyết toán**, mới nhất trước: lần nổ không lộ trước khi client lộ xúc xắc.
- `eid` = "Tài" / "Xỉu"; `tB` = tổng phần khớp của mọi tên ở cửa nổ (bằng tổng `stake` các suất); `us` tối đa 100 suất lớn nhất, `u` =
  tên mà `1007` của phiên đó hiện, `tB` = phần khớp của tên đó; `T` = `dd/MM/yyyy HH:mm:ss` theo múi giờ nghiệp vụ (chữ mẫu của prefab
  dọc là "dd/mm/yyyy" [TỰ ĐỌC, `_frompack/contentLshuTx_portrait_7c3e8077.prefab`]).
- `pBig`/`pSl` = phần trăm **nguyên** của mỗi cửa trong số lần nổ (ván đã quyết toán), tổng đúng 100 (từ 18/12;
  `TaiXiuClassicSimmsJsonWire.PopPercents`):
  - làm tròn kiểu phần dư lớn nhất: mỗi cửa lấy phần nguyên, điểm còn thiếu (tối đa một) cho cửa có phần dư lớn hơn;
  - hoà (mỗi cửa dư đúng nửa điểm) ⇒ điểm cho cửa ít lần nổ hơn, để hai cửa được đối xử như nhau;
  - ví dụ: 1 Tài 2 Xỉu ⇒ 33 / 67; chỉ Tài ⇒ 100 / 0; 3 Tài 1 Xỉu ⇒ 75 / 25; 1 Tài 7 Xỉu ⇒ 13 / 87;
  - client chia lại ra đúng số nguyên đó ⇒ in "33%" / "67%";
  - trước 18/12 server gửi số lần nổ ⇒ 1 Tài 2 Xỉu in "33.333333333333336%", tràn đè lên chữ "Nổ Xỉu:" (chủ báo kèm ảnh, 18/12).
- Lần tự nổ theo luật (M3, 17/12, `origin` 2) được liệt kê và tính vào `pBig`/`pSl` y như lần nổ admin: `1013` không phân biệt nguồn.

### 3.9 `1015`, `1016` — chỉ cho icon sảnh

TXN:219-298 [TỰ ĐỌC, Go88; Hitclub giống từng dòng]. TXController bỏ qua cả hai.
- `1016 {cmd, gS, rmT, tFP, d1..d3?}` (TXN:221-229): `rmT` là đồng hồ, `tFP` độ dài pha trả; `gS` 3 kèm `d1` ⇒ icon hiện Tài/Xỉu.
  Không đọc tiền, không đọc `tFB`.
- `1015 {cmd:1015, d:{cmd,…}}` (TXN:242-263):
  - `d.cmd` 1008 ⇒ `bTB`, `sTB` lên nhãn tiền;
  - `d.cmd` 1002 ⇒ xoá tiền, đếm `timeForBetting` (TXN:269-282). Số này mặc định 50 s; chỉ `1005` đổi được nó bằng `tFB` (TXN:34, 220).
    Server cổng cũng 50 s (`TaiXiuOptions`). Host nào đặt khác thì icon chỉ-sảnh đếm sai tới `1016` kế;
  - `d.cmd` 1004 ⇒ `d1..d3`, `gBB`; 5 s sau icon hiện kết quả, đếm `timeForPaying` (TXN:283-298).

Khi cửa sổ Tài Xỉu đóng, client chỉ gửi `10001` ⇒ đồng hồ và tổng cược trên icon sảnh chỉ chạy nếu server đẩy `1015`/`1016` cho
các socket đã gửi `10001` (câu hỏi 1, mục 9).

Đã làm — icon sảnh (Pha 3 C8, 14/12; `TaiXiuLobbyWatch`, `TaiXiuNarrator.Lobby.cs`; lead cổng duyệt plan kèm bốn điều kiện):
- **Ai nhận.** Zone mini đã gửi `10001` và **không** xem Tài Xỉu. Trên host đời B, `10001` là một lệnh làm hai việc
  (`TaiXiuLobbySubscribeCommand`): phần hũ của slot như cũ (`10000`), và icon theo ván từ đó.
  - `1005` ⇒ icon ngừng nhận: cửa sổ kể mọi thứ, và icon đọc luôn khung của cửa sổ (TXN:219-240).
  - `1006` ⇒ một `1016` mới rồi các `1015`, **chỉ** cho zone đã gửi `10001`. Zone chưa gửi `10001` thì `1006` không bật gì.
  - `10002` (client gửi khi rời sảnh và trước khi đăng xuất socket mini, mục 2) ⇒ icon ngừng, không trả lời gì
    (`TaiXiuLobbyUnsubscribeCommand`; lead cổng chốt 14/12). Vào lại sảnh, client gửi `10001` ⇒ `1016` mới, như lần đầu. Phần hũ
    slot (`10000`) không đổi: `10002` không dừng nó. Đăng xuất, socket đóng: mọi watch bị huỷ cùng phiên.
- **Khi nào.**
  - `1016` ngay sau `10001` (sau `10000` nếu có). Đang cược thì kèm `1015{1008}` tổng hiện tại: `1016` không mang tiền.
  - `1015{1002}` khi mở ván, cùng lúc `1002` của cửa sổ.
  - `1015{1008}` tối đa 1 lần/giây và chỉ khi đổi, cùng nhịp `1008` của cửa sổ.
  - `1015{1004}` cùng lúc `1003` của cửa sổ, dựng từ ván đọc **đã đóng** ⇒ sau COMMIT đóng. Trước đó không khung nào của icon mang
    xúc xắc (quy tắc 17): `d1..d3` của `1016` chỉ có ở `gS` 3.
  - Ván thấy muộn (đóng hay mở trễ quá 0,7 s), đọc đuổi, lần kể đầu: không `1015` mà một `1016` mới (có xúc xắc nếu ván đã đóng).
    Huỷ ván, bảo trì: icon không được kể gì.
- **Không chặn người kể.** Hàng chờ mỗi zone tối đa 8 khung. Đầy, không xếp được lượt (hàng việc của socket đầy), hay khung mở/đóng chờ
  quá 1 s ⇒ bỏ hết, lượt sau là một `1016` mới. Người kể chỉ đặt khung và đánh thức, không bao giờ chờ.
- **Sunwin.** `ShowsLobby` = false: người kể không dựng khung sảnh nào, `10001` của Sunwin chỉ là phần hũ.
- **Tải** (đo 14/12 trên máy làn, bài e2e chỉ-sảnh, JSON):
  - Ván ngắn của bài, từ `10001` tới khi đóng: 4 khung, 219 byte (`1016` 47 B, `1015{1008}` 49–57 B, `1015{1004}` 66 B).
  - Mỗi ván thật (65 s), mỗi socket: `1015{1002}` (34 B) + tối đa 50 `1015{1008}` (≤ 1/giây, chỉ khi đổi) + `1015{1004}` ⇒ trần
    ≈ 52 khung, ≈ 3,1 KB. Ván không ai cược: 2 khung, khoảng 100 B. Lúc `10001` / `1006`: thêm `1016` + `1015{1008}` một lần.

### 3.10 `10` — chữ chạy "Tài Xỉu <tên> thắng <số>" ở thanh trái đầu sảnh

Phiếu A F4, 17/12. Đọc ở client Go88 `go88-m1` cea147504 và Hitclub `hitclub` 7800956ec; hai bản giống từng dòng, trừ thư mục handler
(`T642/` / `T643/`) [TỰ ĐỌC]. Số dòng `T602/BroadCast.ts` khớp bản phát hành G 6c6370ff7 / H 7c84fc633.
- **Client.** `cmd 10` = `Global_Message.BROADCAST_MESSAGE` (MCH G :218, H :216).
  - Socket mini đưa khung cho `onReceiveBroadCast` (WMH:147-148); socket card cũng vậy (WCH:344).
  - Cả hai được gắn vào thanh trái `BroadCastBigWin` (`T602/BroadCastBigWin.ts`:29-32). Thanh này kế thừa `BroadCast` (:13) và nằm
    ở header (MGN G :661, H :656).
  - Thanh chỉ hiện khi đã đăng nhập (:48) và header đang bật (:52). Khung đến lúc đang trong game thì vào hàng đợi.
  - `BroadCast.onReceiveBroadCast` (`T602/BroadCast.ts`:98-111):
    - mỗi `\t` của `mgs` thành 6 dấu cách;
    - rồi lần lượt từng `params[n]`: `n` chẵn thay `%c` đầu tiên còn lại bằng `<color=#ff6600> …</c>` (cam), `n` lẻ thay `%y` đầu tiên
      còn lại bằng `<color=#f71e1e> …</c>` (đỏ);
    - giá trị chèn **nguyên văn** ⇒ server tự viết số có dấu chấm.
  - `popMessage` (:83-89): hết hàng thì trả lại dòng CUỐI ⇒ thanh lặp dòng cuối tới khung kế. Dòng mặc định "Chúc mừng … hôm nay"
    (:20-28, từ `top_user_url`, cần ≥ 3 tên) chỉ hiện khi chưa có `cmd 10` nào. Ta không gửi `top_user_url` (HOP-DONG-DANG-NHAP.md).
- **Khung** (chỉ socket mini đời B):
  `[5,{"cmd":10,"mgs":"Tài Xỉu %c thắng %y\tTài Xỉu %c thắng %y","params":["45huong","29.595.000","abcdef1","12.000.000"]}]`.
  - Chữ `Tài Xỉu %c thắng %y` lấy từ ảnh trang Hitclub thật chủ gửi 17/12: "Tài Xỉu 45huong thắng 29.595.000", tên cam, số đỏ.
    Ngay bên trái là đuôi "…0" của người trước trên cùng dòng ⇒ một `mgs` chở nhiều người, nối bằng `\t` [SUY từ :102 và ảnh].
  - Tiếng Việt đi dạng `\uXXXX` (bộ ghi JSON của host); `JSON.parse` trả lại đúng chữ.
- **Ai được kể** (lead cổng chốt 17/12): người thật, bot và tên đám đông có **lãi ròng ≥ 5.000.000** trong ván. Một khung tối đa 5 người,
  lãi lớn trước; lãi bằng nhau thì theo tên (thứ tự byte), để host nào cũng ra cùng dòng.
  - Lãi = trả về − cược (`refund + payout − stake`), cộng theo tên hiển thị.
  - Tên đám đông: từng phần của mỗi mẩu cược (chunk), tính như chi tiết phiên `1007` (`CrowdDisplay.RefundShares` / `ShareNet`).
  - Bỏ ra như bảng xếp hạng ngày: tài khoản test, quỹ đám đông (kind 3), người chơi đã đóng (status 3).
  - Tên không phải toàn chữ cái, chữ số và dấu cách ⇒ **bỏ người đó**, không thoát ký tự: tên nằm trong thẻ `<color>` của RichText.
- **Lúc nào.** Một lần mỗi ván, khi người kể của host đọc thấy ván chuyển Closed → Settled.
  - Lúc đó tiền đã COMMIT. Khung đóng (`1003`/`1004`, `1015{1004}`) đã kể trước, và quyết toán chỉ đến `RoundDriver.SettleDelay` sau
    đóng ⇒ không lộ xúc xắc trước hoạt cảnh.
  - Ván đọc thấy quyết toán trễ hơn 30 s (`TaiXiuNarrator.BigWinsTellableFor`; đo theo đồng hồ DB, vd. host vừa khởi động) ⇒ không
    kể, không kể bù.
  - Không ai đạt ngưỡng ⇒ không khung. Đọc lỗi ⇒ báo lỗi, không kể; người kể vẫn chạy.
- **Ai nhận.** Mọi zone của host đã gửi `10001` (client gửi sau mỗi LogIn mini), **kể cả** zone đang xem Tài Xỉu (`1005`): icon ngừng,
  chữ chạy thì không. Mỗi zone có hàng chờ riêng, không chặn người kể (`TaiXiuLobbyWatch.Announce`). Dòng mới chưa gửi thay dòng cũ
  chưa gửi.
- **Một lần mỗi người, cả cổng, kể cả hai host xanh/lục.**
  - Mỗi host chỉ kể cho zone của chính nó, mỗi sid một lần. Một socket chỉ nằm trên một host ⇒ mỗi người nhận một lần.
  - Không dựa vào lease. Lease chỉ quyết host nào **lái ván** (RoundDriver.cs:58-62). Người kể thì mỗi host một cái và chỉ kể cho zone
    của mình (TaiXiuNarrator.cs:16-23). Chỉ cho host giữ lease kể thì zone của host kia không bao giờ nhận gì (không có bus).
  - Ca biên: socket chuyển host đúng trong vài giây giữa hai lần kể ⇒ có thể thấy cùng dòng hai lần. Thanh vốn lặp dòng cuối (:83-89).
- **Sunwin.** `ITaiXiuWire.BigWinLine` = null ⇒ người kể không đọc gì.
- **MD5** (`HOP-DONG-TAI-XIU-MD5.md` §3.11): chữ "Tài Xỉu MD5 %c thắng %y", cùng ngưỡng và giới hạn; người thật của ván cộng khách bàn
  ảo ở cửa thắng (lead chốt cách B, 17/12).
- **Tải.** Một câu SQL mỗi ván trên mỗi host, đọc ván + người chơi + chunk (`TaiXiuRoundWinners`), qua cổng DB nền của host. Một khung
  ≤ 5 người, ≈ 200 B, dựng một lần và dùng chung cho mọi zone.
- **Còn mở.** Thanh PHẢI (lớp `BroadCast`, profile `broadcast` / `bcm` của `cmd 104`) ở ta vẫn trống. Trang thật hiện "Hệ thống đã tối
  ưu tốc độ giao dịch, NẠP/RÚT thông suốt"; chữ phải được chủ duyệt.

## 4. Nhịp ván

- Chu kỳ phía client (TXC:728, 1098-1135 [TỰ ĐỌC]): `1002` ⇒ đếm `tFB` → `1004` → `1003` → chờ 2 s, xúc xắc bay 2,15 s → lộ → đếm
  `tFP/1000 − 4,05` s → `1002` kế.
- Client **không tự đóng cược**: cờ "đang chơi" chỉ tắt ở `1004` hoặc `1003` (TXC:1100, 1367 [TỰ ĐỌC]).
- Ảnh chụp ở gS 2/3 dùng `rmT`. Icon sảnh mặc định 50 s cược, 20 s trả [AGENT: TXN:34-36].
- Phỉnh: màn ngang `[1e3,1e4,5e4,1e5,5e5,1e6,1e7,5e7]`; màn dọc `[1e3,1e4,5e4,1e5,5e5,1e6,5e6,1e7,2e7,5e7]` [AGENT: TXC:108, 278-284].
  Client chỉ chặn số dư ≥ 1.000 và tiền cược ≤ số dư; không có trần.

## 5. Số dư: `317` trên socket card

- Client đời B **chỉ gửi `310`** lúc quay lại tab trên điện thoại (`GPM.onFocus`) và trong màn nạp/rút (`T053/DWController.ts:199`)
  (GPM:332-336 [TỰ ĐỌC]; mọi lời gọi `sendRefreshMoney()` [TỰ ĐỌC]). Tài Xỉu không bao giờ gửi.
- `310` (`REFRESH_MONEY`) và `317` (`REFRESH_MONEY_SYN`) đọc cùng một thân `As:{vip,gold,chip,safe}` (MCH:226-227; BS:287-300
  [TỰ ĐỌC]). `gold` — số client dùng để chặn cược (mục 2) — luôn được ghi; riêng nhãn số dư chỉ vẽ lại khi cờ `isCanGetREFRESH_MONEY`
  đang bật (BS:294-299).
- Riêng `317` được lưu làm `refreshMoneyData` (WCH:364 [TỰ ĐỌC]). Lúc lộ xúc xắc, client vẽ lại nhãn số dư (TXC:1189 [TỰ ĐỌC]) từ khung
  `317` cuối cùng [AGENT: GPM:1001-1006].

⇒ Server **đẩy** `[5,{cmd:317,As:{vip,gold,chip,safe}}]` trên **socket card** mỗi khi số dư đổi: sau mỗi cược được nhận và sau
quyết toán. Sunwin đẩy `310` trên socket sảnh (`../../HOP-DONG-DANG-NHAP.md` §4.3); `vip` và `chip` là ô mới.

Thứ tự `1003` và `317` của quyết toán (đo 2026-12-14, bài thử socket đời B trên PostgreSQL, Pha 3 bước 4a): `1003` tới ~1,06 s sau khi
ván đến hạn đóng; `317` của quyết toán ~10,15 s — tiền chỉ chuyển ở bước quyết toán, `RoundDriver.SettleDelay` (9 s) sau lúc đóng. Vậy
`317` luôn tới sau `1003` và sau lúc client lộ xúc xắc (4,15 s, mục 4): nhãn số dư không lộ kết quả sớm.

Vì sao `317` tới sau `1003` là vô hại (Go88 `e50fabe2a` [TỰ ĐỌC]): `317` được lưu làm `refreshMoneyData` và vẫn được chuyển cho
`BaseScene` (WCH:364), nơi `gold`… luôn được gán; nhưng nhãn số dư chỉ vẽ lại khi cờ `isCanGetREFRESH_MONEY` bật (BS:298-299), mà `1003`
tắt cờ này (TXC:727); hết hoạt cảnh kết quả, `refreshMoneyUI` bật lại cờ và phát lại `317` đã lưu (TXC:1189 ⇒ GPM:1001-1005). Ngược lại, `317` tới **trước** `1003` thì cờ còn bật, nhãn vẽ ngay ⇒ lộ kết quả.

## 6. REST

Gọi từ client [AGENT]; địa chỉ lấy từ cấu hình khởi động (`HOP-DONG-DANG-NHAP.md` mục 1).

| Lời gọi | Client đọc | Nguồn |
|---|---|---|
| `GET {bet_history_url}/?from=&size=&game_id=vgmn_100`, header `X-TOKEN: <session_id>` | `{data:[{_source:{id,game_winlost,game_stake,created_time,game_your_bet},result:{dice1,dice2,dice3}}],total}`. `dice*` là **số** 1–6 (client cộng để ra Tài/Xỉu). `game_your_bet` là chuỗi, client tách theo các mốc "Hoàn trả", "Nhận ", "Jackpot", "Tổng đặt" | `SlotLSCView.ts:60-75`; `GameHTTPManager.ts:169`; GCM:754; `LSCTXItem.ts:27-70` |
| `GET {top_user_url}?type=turnover&from=0&size=20&gid=vgmn_100` (mỗi `1002`) | `data[].{user_id, fullname, game_winlost, agency_id}`: tô màu chat theo top | GPM:826-858 |
| `GET {rankingConfig.urlRanking}top/vgmn_100/{daily\|weekly}/win`; tab hũ `top-jp/vgmn_100/{daily\|weekly}`; header `X-TOKEN` khi có phiên | `data[].{fullname, game_winlost\|total, uid, username}`; rỗng ⇒ "Chưa có lịch sử thắng" / "…nổ hũ" | PXH:361-362, 416-427, 755-835; GCM:1283-1284 |

**Đã làm — lịch sử cược (Pha 3 C7a, 2026-12-14).** `GET /api/history/bets/?from=&size=&game_id=vgmn_100`, khoá profile `bet_history_url`
(`HOP-DONG-DANG-NHAP.md` §1.5). Mã: `Platform.Api/Dialects/SimmsJson/SimmsJsonRest.History.cs`, bộ đọc `TaiXiuBetHistoryStore`.
- Chỉ ván **đã quyết toán** của chủ `X-TOKEN`, mới nhất trước, như `1009` của Sunwin: ván đã khoá mà chưa quyết toán, và ván huỷ, không hiện.
  `total` = số ván như thế (client tính số trang, SlotLSCView.ts:104-107).
- `_source`: `id` = sid; `created_time_ts` = lúc đặt cược, epoch ms; `game_stake`; `game_winlost` = hoàn (phần không khớp) + trả + phần hũ − cược;
  `game_ticket_status` = Win / Lose / Draw theo dấu của `game_winlost`; `game_your_bet` (chữ, xem dưới). `result` = `{dice1, dice2, dice3}`.
- Ô bảng đọc `created_time_ts`, không đọc `created_time`: `LSCTXItem` kế thừa `TableCellLSCKimCuong` (T090:30). Bảng trên ghi `created_time`
  là lệch; `created_time` chỉ được chép sang `createdTime`, không ai đọc (SlotLSCView.reloadWithData).
- Phần hũ: dòng `game.jackpot_share` của ví (`wallet`) thuộc lần nổ của ván này (`game.jackpot_pop` status 2). Được trả ngoài quyết toán (V577), nên
  không nằm trong cột trả.
- 🔴 **Ván có xúc xắc ⇒ `game_your_bet` = `""`** (lead cổng chốt hướng A, 17/12; chủ báo ảnh đè chữ). Ô vẽ chữ và xúc xắc vào CÙNG chỗ:
  nhãn `LbCuaDat` (`Ketqua copy`) phủ [195..565] lên cụm xúc xắc [206..480] ở `contentLsc` (ngang), [657..928] lên [666..858] ở
  `contentLsc_portrait` (dọc); MD5 `contentLscMD5` [198..562] lên [206..480]. Hai client giống hệt từng tọa độ (đọc prefab, không Preview).
  Chữ rỗng ⇒ ô hiện xúc xắc và `lbResult2` "10\nXỉu" (tâm x = 514, không đụng gì; LSCTXItem.ts:27-28, 49-75). Phần hũ không còn chữ riêng,
  vẫn nằm trong `game_winlost`. TX 100 chỉ có ván đã quyết toán ⇒ mọi dòng đều rỗng chữ; chữ dưới đây chỉ còn cho dòng không xúc xắc (ván
  MD5 hoàn cả ván, `HOP-DONG-TAI-XIU-MD5.md` §8). Tiền lệ cùng hình: Tài Xỉu Live (`HOP-DONG-LIVE.md` §5).
- `game_your_bet` của dòng không xúc xắc [SUY: định dạng gốc không có nguồn]: `Tổng đặt Tài 30,000 - Hoàn trả 10,000 - Nhận 39,800`, có phần hũ thì thêm
  ` - Jackpot 1,234`. Số theo cách client in tiền (`formatMoneyNumberWithColom`, dấu phẩy). Client tách chuỗi (LSCTXItem.ts:27-45):
  - màn ngang: có `Jackpot` ⇒ xuống dòng sau chữ `Jackpot`; không có mà phần quanh `Hoàn trả` và `Nhận ` dài (tính theo `indexOf("Hoàn trả") − 42`,
    `indexOf("Nhận ")`) ⇒ xuống dòng trước `Nhận`; luôn xuống dòng sau `Tổng đặt`;
  - màn dọc: in nguyên.
  Chữ `Nhận ` (có dấu cách) và `Jackpot` là mốc client dò: đổi chữ thì giữ hai mốc này.
- `top_user_url` chưa làm, giữ như hôm nay: profile không gửi, Go88 bỏ qua; Hitclub gọi vào trang, nhánh lỗi, vô hại.

**Đã làm — xếp hạng (Pha 3 C7c, 2026-12-14).** Profile gửi `rankingConfig: {urlRanking: "https://<host>/api/history/ranking/"}`; chỉ một
khoá này, nên popup mở theo mặc định của client: tab "Tổng thắng" và tab tuần (`tabLeftRankingDefault` = `tabRightRankingDefault` = 0,
PXH:111-125, GCM:388-389). Mã: `Platform.Api/Dialects/SimmsJson/SimmsJsonRest.Ranking.cs`.
- Hai tuyến `GET`, cần phiên (`X-TOKEN`, GameHTTPManager.ts:49-52). Không có phiên ⇒ `code` 401, không có `data`.
  - `/api/history/ranking/top/{gid}/{daily|weekly}/win`: tab "Tổng thắng".
  - `/api/history/ranking/top-jp/{gid}/{daily|weekly}`: tab hũ.
- `data[]` = `{uid, username, fullname, game_winlost}`, tối đa 20 dòng, nhiều nhất trước, hoà thì id nhỏ trước. `username` và `fullname`
  đều là **tên hiển thị**: tên đăng nhập không rời server. `uid` = id người chơi, để `ItemPoint` tô dòng của chính mình (T611/ItemPoint.ts:27-64).
- Không gửi `date`, `next`, `prev`: có đủ ba khoá thì popup bật khung chọn ngày (PXH:756-773). Không gửi `event`.
- Kỳ là ngày nghiệp vụ, hoặc tuần nghiệp vụ từ thứ Hai 00:00 tới thứ Hai sau, giờ Asia/Ho_Chi_Minh (lead cổng 14/12). Mốc tuần tính ở một chỗ:
  `BusinessCalendar.WeekStartOf` (quy tắc 14).
- "Tổng thắng": định nghĩa top ngày của Sunwin, đọc qua `ITaiXiuRanking.ReadNetWinningsAsync` (không sửa dòng nào). Ròng = hoàn + trả − cược
  trên các ván **đã quyết toán** trong kỳ; tên lớn của đám đông xếp chung (chủ 16/10); bỏ tài khoản test; chỉ ròng > 0. Đọc 1.000 ván mỗi lần,
  theo sid, cộng dồn.
- Tab hũ: tổng `game.jackpot_share.won` của các lần nổ Tài Xỉu (status 2) có `decided_at` trong kỳ, theo từng tên. Gồm cả tên của bàn ảo
  (không vào ví), như `1013` liệt kê; bỏ tài khoản test. Tên là `display_name` của phần chia mới nhất.
- `gid` khác `vgmn_100`, hay kỳ khác `daily`/`weekly` ⇒ `data` rỗng ⇒ popup hiện "Chưa có lịch sử thắng" / "Chưa có lịch sử nổ hũ".
  Tài Xỉu MD5 (`isEnableChooseType` gồm nó, PXH:362) thêm nhánh gid của nó ở hai hàm `RankingWinsAsync`, `RankingJackpotsAsync`.

**Đã làm, để TẮT — ảnh luật của nút "?" (phiếu A F5, 2026-12-17).** Nút "?" của cửa sổ Tài Xỉu mở FAQ từ xa theo khoá `taixiuBalance`
(`TXController.ts:516`, hai client). Hôm nay profile gửi `popupFAQRemoteConfig` = `{}` ⇒ không có mục ⇒ toast "Không thể kết nối đến máy
chủ. Xin Thử lại!" (`showPopupFAQRemote`, Hitclub T642:2131-2168, Go88 T641:1983-2020).
- Ảnh có sẵn trong client (`resources/Help/luatCHoiTaiXiu.png`) không phải luật của ta (RTP, hũ tự nổ) ⇒ ảnh riêng, vẽ như ảnh MD5
  (`HOP-DONG-TAI-XIU-MD5.md` §11 mục 3): nội dung ở `tools/faq-images/taixiu.json`, mỗi câu một nguồn `file:dòng`; `render.mjs` vẽ
  `taixiu-rules-landscape` 1200×520 và `taixiu-rules-portrait` 588×1120 vào `Platform.Api/Dialects/SimmsJson/Faq/`, khoá `taixiu.lock.json`.
- Năm mục, số nào cũng là số của mã (host không cấu hình, như production):
  - giới thiệu: 11–18 Tài, 3–10 Xỉu; 50 giây cược rồi 15 giây mở kết quả và trả;
  - cân cửa: cửa nhiều tiền hơn được hoàn phần chênh, từ lệnh đặt sau cùng ngược lên (ví dụ Tài 300.000, Xỉu 200.000 ⇒ Tài được hoàn
    100.000); cửa không ai đặt thì cửa kia được hoàn toàn bộ; tiền hoàn về ví lúc trả, thắng hay thua;
  - trả thưởng: gấp đôi phần khớp trừ phí 2% phần khớp, phí làm tròn xuống (khớp 10.000 ⇒ nhận 19.800); cửa thua mất phần khớp;
  - giới hạn: một cửa mỗi phiên, cộng dồn; tối thiểu 1.000 mỗi lần đặt; phiên lỗi hoàn toàn bộ;
  - hũ: tăng theo tổng tiền khớp hai cửa; nổ khi phiên ra 1-1-1 và số lần cược cửa Xỉu chẵn; cũng nổ khi ra 6-6-6 và số lần cược cửa
    Tài chẵn — hai dòng, như hai gạch đầu dòng của ảnh client (`../../THIET-KE-HU.md` §13.8, từ Phiếu B M3 17/12; ảnh không nói tới nút
    nổ của admin; câu cũ "phiên nổ hũ cửa Tài ra 6-6-6, cửa Xỉu ra 1-1-1" đã bỏ 17/12 vì trùng và thiếu "chẵn"); tiền hũ chia cho người
    chơi cửa thắng theo tỷ lệ tiền cược được khớp, cửa nổ vẫn được trả như thường.
- Kiểm: `TaiXiuRulesImageTests` ghim từng số (216 bộ xúc xắc, mặc định `TaiXiuOptions`, hai ví dụ qua `RoundRules.Resolve`) và các câu
  cân cửa; `FaqImagesTests` kiểm nguồn từng câu và khoá của mọi manifest; `GenerationBFaqTests` kiểm cấu hình khi bật.
- Popup: khoá này không có `path` riêng ⇒ `PopupFAQ/PopupFAQRemote` (khung 1230×530), dọc `PopupFAQ/PopupFAQRemote_portrait`
  (614×1161), ảnh RAW căn giữa, không cuộn. Cỡ ảnh = cỡ ảnh kiểm tra MD5, đã đo hiện trọn trong đúng hai popup đó. [SUY] Ảnh TX chưa đo
  trên bản build: đo cùng lượt M6.3 của MD5, trên bản gói X.
- Mục hũ nói luật của Phiếu B M3 (17/12): câu "Hũ chỉ nổ khi nhà cái mở hũ" đã bỏ, thay bằng câu điều kiện tự nổ và câu chia; ảnh vẽ
  lại cùng gói với M3. `TaiXiuRulesImageTests` kiểm hai câu đó theo `TaiXiuClassicJackpotRule.GateByRule`.
- Cấu hình: `SimmsJsonFaq.ProfileEntry`, TẮT (`SimmsJsonFaq.ReleaseLoadsRemoteImages = false`) tới khi chủ phát hành gói X có vá FAQ-1.
  Bật trước thì toast hôm nay thành TypeError và popup rỗng. Cách bật: `docs/NHAT-KY.md` 17/12, mục F5.

## 7. So với Sunwin

| Mục | Sunwin (`../../HOP-DONG-TAI-XIU.md`) | Đời B | Kết luận |
|---|---|---|---|
| Socket | `/ws/minigame`, MessagePack hoặc JSON | URL do cấu hình; chỉ JSON; subprotocol `jwt` tuỳ chọn | Khác |
| Khung lên | `[6,"MiniGame","taixiuPlugin",…]` | type `"6"` là chuỗi; `1007`, `1013` dùng chuỗi | Khác |
| Ping | `[7,"Simms",n,0]` trên cả hai socket (`../../HOP-DONG-DANG-NHAP.md` §4.2) | `["7","MiniGame","1",N]` trên socket mini | Khác |
| Khung xuống | `[5,{cmd}]` | Như Sunwin | Giống |
| Đăng ký | Sau mỗi lần đăng nhập và khi mở cửa sổ; không có huỷ | Chỉ khi cửa sổ mở; `1006` khi đóng; sảnh dùng `10001` | Khác |
| Lỗi `cmd 1` | `{mgs}`; rỗng ⇒ câu mặc định | `{c,mgs}`; rỗng ⇒ im lặng; `c` quyết định chỗ hiện | Khác |
| Lên `1000` | `b,aid,sid,eid` | Thêm `sqe`, `a` | Đời B thêm ô |
| Lên `1007` | `sid`, `aid` là số | Chuỗi | Khác |
| `1009` | Có | Không ai gọi; dùng REST | Khác |
| `1006`, `1013` | Không có | Có | Chỉ đời B |
| `1005` | `cH,sid,gS,rmT,tFB,tFP,htr,gi` | Cùng nghĩa; thêm `hst`, `tJpV`, `b.GX`; ở gS 3 cần `d1..d3` ở gốc | Gần giống |
| Nhịp sau kết quả | Lắc 6 s (`tFP` > 6000) | Lộ sau 4,15 s, đếm `tFP − 4,05` s | Khác |
| `1004` | `G,GX,gR,gB,gBB`; toast "Trả Tiền Cân Cửa." ở đây | Cùng thân; toast dời sang `1003`; "+(GX−gR)" sau 7,5 s | Giống thân |
| `1003` | `d1..d3` | Thêm `tJpV` (bắt buộc), `iJp`, `jpV`, `gBB`, `tUB`/`tUS` | Khác |
| `1008` | Thiếu `b` ⇒ "cược của tôi" về 0 | Thiếu `b` ⇒ giữ nguyên | Khác hành vi, cùng thân |
| Xuống `1000` | `aid,eid,tB,tEB,tU` | Thêm `ab`; `tU:-1` = giữ | Giống |
| `1007` chưa kết thúc | `{ended:false}` | Phải có `sid ≥` phiên hiện tại | Khác |
| Xuống `1011` | `{fu,mgs}`; `fu` null = dòng hệ thống | Phải có `c:0` cho dòng người chơi; `tst` để khử trùng | Khác |
| Số dư | Client gửi `310` sau mỗi việc; server đẩy `310` | Client không gửi; server đẩy `317` trên socket card | **Khác lớn** |
| Xếp hạng | `fetch-mini-game-ranking` | `urlRanking` và `top_user_url` | Khác |
| Phỉnh | … 500K **5M** 10M 50M | … 500K **1M** 10M 50M (màn dọc 10 phỉnh) | Khác |
| Hũ | Không | Có (`tJpV`, `iJp`, `1013`) | Khác |

## 8. Hitclub khác gì

[AGENT] Hitclub để handler socket ở `T643/`.
- **Giống hệt Go88** (từng byte): `TaiXiuConstant`, `SlotMessage`, `UpDownMessage`, `WebSocketConnecter`.
- **Chỉ khác đường import**: `TXMinigameNode`, `WSHandlerBase`, `ChatController`, `TKPTX`, các popup hũ, `CaoThapGame`,
  `MinipokerController`, `KimCuongController`, `TaiXiuMd5Controller`; và `TaiXiuRequestHandler`, `GameReplaceVariant`,
  `SlotRequestHandle`, `TaiXiuMD5RequestHandle`, `UpDownRequestHandle`, `MiniGameData`, `JackpotsNode`.
  - Bản 2026-12-12 xếp 7 tệp sau vào nhóm "giống hệt".
  - So lại ngày 2026-12-13 [TỰ ĐỌC] ở Go88 `e50fabe2a` và Hitclub `a2227eca9`: `diff` thường báo khác; sau khi thay mọi `T[0-9]{3}`
    thành `T###` (`sed -E 's|T[0-9]{3}|T###|g'`) thì giống. Bốn tệp ở dòng trên giống ở cả hai cách so.
- **Khác thật, không đổi khung dây**:
  - `WSMiniGamesHandle` (`T643/WSMiniGamesHandle.ts:151`): nhận `10000` có `Js` không rỗng thì phát thêm sự kiện
    `GameEventMessage.GetJackpotData`.
  - `TXController`: toast "Trả Tiền Cân Cửa." luôn hiện ở `1003`; "+(GX−gR)" hiện sau mỗi `1004`, không giới hạn một lần mỗi phiên;
    ảnh chụp gS 3 luôn hiện lại kết quả và `b.GX`.
  - `BaseScene`: khi nhận `310`/`317` không đọc `As.chip`.

## 9. Câu hỏi mở

Cho thiết kế dây đời B của Tài Xỉu (Pha 3, đợt 1). Các mục ghi **Chốt** là mặc định lead chốt 14/12, đổi sau khi chủ thử; server
làm theo từ bước 4a (`TaiXiuSimmsJsonWire`).
1. **Icon sảnh.** Server có đẩy `1015`/`1016` cho các socket đã gửi `10001` không, và nhịp nào? Không đẩy thì icon sảnh đứng yên khi
   cửa sổ đóng. — **Đã làm** (C8, 14/12): có đẩy, theo nhịp của cửa sổ; chi tiết ở mục 3.9.
2. **Hũ Tài Xỉu.** `1003` buộc phải có `tJpV`. Chạy hũ thật cho đời B, hay gửi một số cố định? Một số khác rỗng ở `1005` làm nút lịch
   sử hũ bấm được (TXC:1611). — **Chủ chốt 13/12** ("Theo đề xuất"): hũ ảo, admin cho nổ (`../../THIET-KE-HU.md` bản 2). Dòng quỹ
   gid 100 ở V576, số ở V577 (**quyết định chủ 14/12**): mầm 50.000.000, góp 100 phần vạn, không trần, gốc góp gồm đám đông. `tJpV` ở mọi `1005`
   và `1003` là số của dòng đó. Cộng dồn, admin nổ, chia và trả người thật: **C4a** (14/12; ví = `identity.player.kind = 1`, luật ở
   `../../THIET-KE-HU.md` §13.8; khoá Tắt ở cả hai cổng tới khi chủ duyệt bật — commit riêng). `iJp`, `jpV`, `1013`: **C4b** (14/12, mục 3.4, 3.8). Số quỹ: **C4c** (14/12).
3. `b.GX` ở ảnh chụp gS 3 là tổng trả về hay chỉ phần thắng? — **Chốt**: tổng trả về, như `GX` của `1004` (hoàn cân cửa + tiền thắng).
4. `tst` của `1011` mang giá trị gì? Server gửi giá trị riêng cho mỗi dòng, hay bỏ hẳn ô này? — **Chốt**: không gửi `tst`; `1005` cũng
   không gửi `hst` (chỉ `htr`).
5. Độ dài tối đa ô chat, chữ báo lỗi của `1007` khi `ended:false`, chữ mặc định của nhãn hũ: nằm trong prefab, chưa đọc. — **Chốt** cho
   `1007` chưa kết thúc: `{cmd:1007, ended:false, sid, bs:[]}`, `sid` = số lớn hơn giữa phiên client hỏi và phiên đang chạy.
6. Bảng mã `c` của khung lỗi: client chỉ xử lý riêng 1001 và 1005 [SUY: 1001 là lỗi cược]. — **Chốt**: lỗi cược `c:1001` (mở khoá
   nút cược, TXC:213-214), mọi lỗi khác `c:1005` (toast trong cửa sổ Tài Xỉu, MGN:943-968).
7. `fbn`, `fba`, `ag`, `ac` của `1005`: đọc nhưng không dùng; nghĩa chưa rõ. — Không gửi.

Tài Xỉu MD5 (gid 101) dùng plugin `taixiuKCBPlugin`, lệnh 2000–2010, khung khác `1005` ở vài ô (`bs` thay `gi`, `md5`/`rs`/`ets`, `wm`)
[AGENT: MCH:57-69; `T104/TaiXiuMD5RequestHandle.ts`; `T105/TaiXiuMd5Controller.ts:711-865`]. Hợp đồng riêng khi làm game đó.

## 10. Ba game cùng socket

Chỉ danh sách lệnh, cho Pha 3 đợt 1 [AGENT].
- **Slot (199 Mini Poker, 202 Kim Cương)**: `[6,"MiniGame","slotMachinePlugin",{…}]`, `6` là số (`T075/SlotRequestHandle.ts:20-150`;
  `T075/SlotMessage.ts:1-15`). Lệnh: 1300 `{gid}` đăng ký hũ · 1301 `{gid}` huỷ · 1302 `{aid:1,b,gid,ls}` quay (Mini Poker `ls:[0]`) ·
  1303 tự quay · 1305 huỷ tự quay (không ai gửi) · 1304 server đẩy hũ `Js`. Khung server lọc theo `gid`.
- **Trên Dưới (206)**: `["6","MiniGame","updownPlugin",{…}]` (`T088/UpDownRequestHandle.ts:17-49`; `T088/UpDownMessage.ts:1-7`). Lệnh:
  1500 thông tin · 1501 `{aid:1,b}` bắt đầu · 1502 `{aid:1,b,sid,udr}` đoán · 1503 `{sid}` dừng · 1504 server đẩy hũ `Js`.
