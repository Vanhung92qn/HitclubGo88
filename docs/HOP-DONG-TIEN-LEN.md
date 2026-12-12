# Hợp đồng dây — Tiến Lên Miền Nam (gid 1) và bộ khung bàn bài dùng chung

Ngày: 2026-10-10 (P6.0b). Thiết kế: `docs/THIET-KE-P6.md` (duyệt 2026-10-10). Hợp đồng đăng nhập và socket (P3/P4) không
lặp lại ở đây: xem `docs/HOP-DONG-DANG-NHAP.md` §4 — bộ mã theo từng khung, trần cỡ khung, ping, bốn luồng của một socket.

**Trạng thái:** hợp đồng trên giấy và khung vàng. **Chưa có handler nào phục vụ người chơi**: cổng đã có mã cho loại khung 3 / 4 / 5 (P6.3a,
`SocketSession.Rooms.cs`) nhưng chưa host nào đăng ký `RoomServices` nên chúng vẫn bị bỏ qua trên mọi host đang chạy, `300` vẫn trả `rs: []` và `307` / `308` / `313` vẫn trả "Chưa có bàn chơi cho
game này." (`ZoneCommands.cs:201-205`). Mỗi "server phải …" dưới đây là nghĩa vụ của các bước P6.2 – P6.6, không phải mô
tả mã đang chạy; chỗ nào đã có mã thì dẫn tệp.

**Cập nhật 2026-10-10** (sau P6.0a và quyết định tiền chặt của chủ dự án): kết quả chín phép thử client đã được chép vào —
bảng ở §15 và tại từng chỗ trước đây mang nhãn phép thử; §9.3 mang luật tiền chặt đã chốt ("chặt nào tính chặt đó").
**Không khung vàng nào đổi**: mọi khung server giả gửi theo hợp đồng này đều được client nhận đúng ở cả hai bộ mã.

**Nguồn:** mã client production `9d4f89c7`, gốc `Client/assets/`. Ký hiệu:
- Mọi `tệp:dòng` của client trong tài liệu này do người lập **tự mở ngày 2026-10-10**. Chỗ nào chỉ dựa vào bản trinh sát
  mà chưa mở lại thì ghi **[TS §x]** (`docs/soat/p6/recon-tlmn-client.md`).
- **(Sn)**, **(Sn-x)** — hành vi **đã thấy chạy** ở phép thử Sn (ca x) của bước P6.0a, ngày 2026-10-10: client thật, server
  giả, hai bộ mã. Kết quả ở §15; chi tiết, số đo và đối chứng ở `docs/soat/p6/phep-thu-client.md`. Mọi con số của các phép thử
  là sàn (trình duyệt và server cùng máy, chỉ Chromium).
- **[TỰ ĐỊNH NGHĨA]** — giá trị client không đọc; server này tự chọn và ghim bằng khung vàng.
- Tiền chặt (câu 1): chủ dự án đã chốt ngày 2026-10-10 — "chặt nào tính chặt đó" (§9.3). Bảng giá và "không phế trên tiền
  chặt" là mặc định của lead, chủ dự án chưa phản đối.
- **[SUY LUẬN]** — suy từ mã, chưa thấy chạy.

**Viết tắt:**

| Viết tắt | Tệp |
|---|---|
| TLFS | `tlmn/_restored_scripts/r000/TienLenFullScreenGameView.ts` (màn bàn) |
| TVC / TLV / TIV / CTP / JTP | `base-tableview/_restored_scripts/r000/{TableViewController,TableListView,TableItemView,CreateTablePopup,JoinTablePopup}.ts` (cảnh danh sách bàn; SC-TV = `base-tableview/data/scene_tableView.scene`) |
| GPM | `lobby/_restored_scripts/r000/GamePlayManager.ts` |
| GNRH | `lobby/_restored_scripts/r003/GameNetworkReconnectHandler.ts` |
| LVC / BECL | `lobby/_restored_scripts/r002/{LobbyViewController,BEConfigLoaderView}.ts` |
| BFS / NV / TFS / BC | `base/_restored_scripts/r001/{BaseFullScreenGameView,NotiView,TransitionFadeScreen,BubbleChat}.ts` |
| DEF / GI | `base/_restored_scripts/r000/{Define,GameInfo}.ts` |
| MBC / SU / LV | `base/_restored_scripts/r003/{MauBinh_CardLib,StringUtils,LoadingView}.ts` |
| BGPV / GBPV / COP / CUCP / CUIP | `base-card-game/_restored_scripts/r000/{BaseGameBaiPlayerView,GameBaiPlayerView,CardGameOptionsPopup,CardGameUserChatPopup,CardGameUserInvitePopup}.ts` |

**Mã hiện thực hợp đồng:**
- `backend/src/Platform.Protocol/Tables/` — khung dùng chung của mọi bàn bài (`TableWire`, `TableFrames`);
- `backend/src/Platform.Protocol/TienLen/` — khung riêng của TLMN (`TienLenWire`, `TienLenFrames`);
- `backend/src/Platform.GameHost/Realtime/ServerFrames.cs` — `cmd 100` (nay nhận `lr`), `300`, `310`, `mgs` (có từ P4);
- khung vàng ở cả hai bộ mã: `TableFramesTests`, `TienLenFramesTests` (và `WireCodecTests` của P4 cho `300` / `310` / `mgs`);
- luật: `backend/src/Games.TienLen/`.

Ba mối nối của khung (kho, game, cổng) là tệp interface riêng, không thuộc hợp đồng dây: `Platform.Infrastructure/Tables/
TableStoreContract.cs`, `Platform.GameHost/Tables/Abstractions/{TableGame,RoomGateway}.cs`.

---

## 1. Vận chuyển

| Hạng mục | Giá trị | Nguồn |
|---|---|---|
| Socket | socket game bài: `cardGameLobby.binaryWebsocketEndpoint` của get-bid (MessagePack), hoặc `.jsonWebsocketEndpoint` khi trang có `?useCardGameWSJson=true`; client gắn `?token=<wsToken>` | BECL:327-335; GPM:121, 142 |
| Zone | `"Simms"` cho mọi khung | GPM:100, 171, 225, 333 |
| Loại khung client gửi | 1 LogIn · 2 LogOut · **3 JoinRoom** · **4 LeaveRoom** · **5 RoomPlugin** · 6 ZonePlugin · 7 Ping | DEF:1147-1153 |
| Loại khung server gửi | 1 · 2 · **3 trả JoinRoom** · **4 trả LeaveRoom** · **5 Extension** `[5,{cmd,…}]` · 6 pong | DEF:1139-1144 |
| Lệnh sảnh | `[6,"Simms","channelPlugin",{cmd,…}]` | GPM:171, 200, 495, 520 |
| Vào / rời phòng | `[3,"Simms",rid,pwd]` · `[4,"Simms",rid]` | GPM:100, 217, 225 |
| Lệnh trong bàn | `[5,"Simms",rid,{cmd,…}]` — **không mang `gid`**; `rid` là `state.roomId` của trang | GPM:239, 262, 333, 341, 349, 358 |
| Bộ mã | theo từng khung, như P3/P4. Client luôn `JSON.parse` khung nhận được ⇒ mọi giá trị phải sống qua JSON: số nguyên ≤ 2^53 − 1, khoá chuỗi | GPM:526; HOP-DONG-DANG-NHAP §4.1 |

**Client định tuyến khung `[5,…]` theo CẢNH đang mở, không theo `cmd`** (GPM:720-731): cảnh sảnh → `LobbyViewController.
handleLobbyMessage`; cảnh khác → `handleMessage` của view hiện tại — danh sách bàn là TVC (TVC:386-494), bàn là TLFS
(TLFS:650-803). Cùng một `cmd` vì thế rơi vào ba handler khác nhau; khung `[3]` và `[4]` cũng tới view hiện tại
(GPM:703-719). TLFS còn xếp hàng mọi khung tới khi `root` chưa bật rồi phát lại (TLFS:651, 802, 639-644).

**Server định tuyến theo phòng, không bao giờ theo `cmd` đơn thuần** (CLAUDE.md §8): socket → lần gắn hiện tại → bàn → game
của bàn → `cmd`. Lệnh của khung: `5`, `102`, `106`; lệnh của TLMN: `253`, `254` (`TienLenWire`).

**Máy chủ bàn (`servers[]`).** get-bid trả `servers: [{id, websocketEndpoint, binaryWebsocketEndpoint}]`; client nạp nó một
lần lúc tải trang (BECL:336-339). `joinRoom(rid, sid, pwd)` (GPM:94-136):
- `state.serverId == sid` (so `==`; socket sảnh có `serverId = 0`, DEF:1311, GPM:143) ⇒ gửi `[3,"Simms",rid,pwd]` ngay;
- khác ⇒ tìm `servers[]` có `id == sid`: **đóng socket**, mở `websocketEndpoint` (chế độ JSON) hoặc `binaryWebsocketEndpoint`
  của máy chủ đó cùng `?token=`, đặt `serverId = id`, đăng nhập, rồi mới gửi JoinRoom (GPM:106-128);
- không tìm thấy ⇒ gỡ màn che và chỉ ghi console: **không có gì xảy ra** (GPM:129-134).

Từ đó mọi lần nối lại dùng đúng URL đó (`forceCardGameSocketReconnect`, GPM:315-327). Rời bàn ⇒ client đóng socket, mở lại
endpoint sảnh với `serverId = 0` (GPM:138-152; TLFS:283-306). Hệ quả cho server: `sid` trong `ri` và `lr` phải là một
`servers[].id` có thật; server này dùng `sid` = số slot của máy chủ bàn (1, 2) và đường `/ws/cardgame-s<sid>` (THIET-KE-P6
§4.4; chưa có mã — P6.3b, P6.6).

---

## 2. Sảnh và số bể

### 2.1 Lệnh client gửi

| cmd | Thân | Client gửi khi | Server phải | Nguồn |
|---|---|---|---|---|
| **300** | `gid`, `aid: 1` | mở danh sách bàn; nút tải lại; đổi "solo" / 4 người; **mỗi 5 s tới khi có một câu trả lời `300`** | trả `300` (§2.2) | GPM:513-523; TLV:256-265, 298-300, 171-196 |
| **313** | `gid`, `aid: 1`, `b` (số — `+bet`), `Mu` (2 hoặc 4; chỉ gửi cho Sâm, TLMN, Binh) | bấm một ô mức cược, **sau khi dựng màn che không có hạn chờ**; ô bị khoá 2 s | **luôn trả lời**: `ri` hoặc `mgs` (§2.3) | GPM:161-173; TIV:148-156; LV:130-145 |
| **308** | `gid`, `aid: 1`, `b`, `Mu`, `pwd` (chuỗi), `iJ` (`false` từ popup tạo bàn) | popup "Tạo bàn" (mức cược trong 12 mức `100 … 1M`, mặc định 2.000; "2 Người" / "4 Người"; ô mật khẩu), sau màn che | như `313`; `pwd` khác rỗng ⇒ `mgs` (bàn mật khẩu chưa có) | GPM:189-203; CTP:88, 174-181, 188-195 |
| **307** | `gid`, `aid: 1`, `Mu` | nút "chơi nhanh" nằm trong bố cục DÒNG — bố cục đó chỉ bật cho Xóc Đĩa, Poker, Liêng, Xì Tố, Blackjack ⇒ **TLMN không có nút nào gửi nó** | như `313`, mức cược do số dư chọn: mức cao nhất mà tiền giữ một ván nằm trong ví, cỡ theo `Mu` (2026-10-28; `THIET-KE-VI-BAN.md` cuối §13) | GPM:175-187; TLV:197-199, 235-237, 455 |
| **303** | `rid` | bấm một ghế trống trong bàn, **sau màn che không hạn chờ** | **luôn** `{cmd:303,us:[]}` | TLFS:230-235; CUIP:61-64; GPM:490-497 |
| **304** | `rid`, `us` (client tự nối thêm bốn uuid cứng) | nút "MỜI" | bỏ qua (không màn che nào chờ) | GPM:499-511 |
| **310** | — | mỗi lần màn bàn hiện (`show()`) | trả `310` như P4 | BFS:178; GPM:465-473 |

- Client **không so số dư với mức cược** trước khi gửi `313` (TIV:148-156); "Tạo bàn" chỉ đòi `gold > 0` (TLV:226).
- Server kiểm mọi giá trị: `gid` phải là game đang phục vụ; `b` thuộc danh sách mức cược của game; `Mu` ∈ {2, 4}; mọi thứ
  khác ⇒ `mgs` (câu c, §12). Thứ tự xét của `313` / `308` ở THIET-KE-P6 §5.8 (chưa có mã — P6.6).

### 2.2 `300` — danh sách bàn

```
[5,{"cmd":300,"rs":[{"inc":0,"gid":1,"rid":2000001002,"b":1000,"sid":2,"Mu":4,"uC":6,"mM":100000,"mMBI":0,"MMBI":0,"hpwd":false,"hg":false}]}]
```

Khung vàng: `TableFramesTests.A_pool_of_the_table_list_…`; khung có từ P4 (`ServerFrames.TableList`, `TableRow`).

| Ô | Client làm gì | Ràng buộc | Nguồn |
|---|---|---|---|
| `rs` | `loadTable(rs)`; đọc `rs.length` ngay | luôn là mảng: thiếu ⇒ TypeError, và client thôi hỏi lại | TVC:397-399; TLV:298-301 |
| `inc` | dòng có `inc == 1` bị bỏ | gửi 0. Ý nghĩa gốc [CHƯA BIẾT] | TLV:304 |
| `gid` | **ghi đè `gameID` của cả danh sách** ở mỗi dòng | mọi dòng mang đúng `gid` đang hỏi | TLV:304 |
| `b`, `Mu`, `uC` | TLMN vẽ **ô theo mức cược**: tự thêm đủ 15 mức `100, 500, 1K, 2K, 5K, 10K, 20K, 50K, 100K, 200K, 500K, 1M, 2M, 5M, 10M` cho `Mu` đang chọn (2 khi "solo", mặc định; 4 khi không), gộp các dòng cùng `b`, **cộng `uC`** | chỉ gửi mức cược trong 15 mức đó: bể ô chỉ có 15 nút, mức thứ 16 làm `getPooledItem(true)` trả `null` ⇒ TypeError, danh sách không hiện | TLV:410-453, 285-292, 239-246; SC-TV #296 (15 phần tử); DEF:1328 |
| `rid`, `sid`, `mM`, `mMBI`, `MMBI`, `hpwd`, `hg` | cất; bố cục ô **không dùng và không in** chúng | `mM` = tiền giữ của mức cược (100 × `b`) [TỰ ĐỊNH NGHĨA]; `mMBI` = `MMBI` = 0; `hpwd` = `hg` = false | TLV:304; TIV:73-96 |

Mỗi dòng là một **bể** — (mức cược, số ghế) đang có người — không phải một bàn; `uC` = số ghế đang ngồi của bể. Với
`rs: []` người chơi vẫn thấy đủ 15 ô ghi "0".

### 2.3 Trả lời `313` / `308` / `307`

```
[5,{"cmd":313,"ri":{"rid":2000001002,"sid":2,"gid":1,"b":1000,"Mu":4}}]
[5,{"cmd":313,"mgs":"Mức cược này chưa mở."}]
```

Khung vàng: `TableFramesTests.A_room_found_…` (`TableFrames.TableFound`); bản `mgs` có từ P4 (`ServerFrames.NoTable`,
`WireCodecTests`).

| Trả lời | Client làm | Nguồn |
|---|---|---|
| có `ri` | đọc `ri.rid`, `ri.sid`, `ri.gid`, `ri.pwd ?? ""`; game không phải loại mua chip (`GameInfo.get(gid).isBuyinGame`, so `===` ⇒ `gid` phải là **số**) ⇒ `JoinRoom(ri.rid, ri.sid, pwd)`. **Màn che giữ nguyên** tới câu trả lời JoinRoom. `ri.b`, `ri.Mu` được đọc rồi bỏ | TVC:418-434; GI:36-38 |
| không `ri`, có `mgs` | gỡ màn che, toast `mgs` | TVC:435-439 |
| không cả hai | gỡ màn che, toast "Không tìm thấy phòng thích hợp!" | TVC:440 |
| `[5,{cmd:1,mgs}]` | gỡ màn che; `mgs` dài hơn 0 thì toast. **Thiếu `mgs` ⇒ TypeError** | TVC:445 |

**Số bể** [TỰ ĐỊNH NGHĨA]. `ri.rid` của một lần bấm ô là một số trong dải riêng, **từ 2.000.000.000 trở lên**
(`TableWire.FirstPoolNumber`), mã hoá (game, mức cược, số ghế, có-tạo-mới); số phòng thật của một bàn luôn nhỏ hơn mức đó.
Client chỉ mang nguyên số này vào JoinRoom; máy chủ bàn ghép bàn rồi trả **số phòng thật** ở câu trả lời JoinRoom (§3.1).
Người đang có ghế bấm bất kỳ ô nào ⇒ `ri` trỏ thẳng bàn đang ngồi (`rid` thật, `sid` của slot giữ bàn). Cách mã hoá các bit
không thuộc hợp đồng dây (client không đọc); nó là của khung (P6.4a).

### 2.4 `303` — danh sách mời

```
[5,{"cmd":303,"us":[]}]
```

Khung vàng: `TableFramesTests.Nobody_to_invite_…` (`TableFrames.NobodyToInvite`). TLFS chuyển `us` cho popup mời
(TLFS:571-573); popup gỡ màn che rồi, vì mảng rỗng, toast "Không có người ở sảnh chờ!" (CUIP:78-88). Thiếu `us` ⇒
TypeError ở `e.length` và màn che đứng mãi. Bản đầu không có mời chơi (THIET-KE-P6 §12, L10).

### 2.5 `cmd 100` có `lr`, và `310`

```
[5,{"cmd":100,"As":{"gold":400000,"safe":25},"id":1002,"dn":"player02","uid":"1002","ph":"","a":"/rs/static/avatar/avatar_03.png","vba":0,"lr":{"rid":48211,"sid":2,"gid":1}}]
```

Khung vàng: `TableFramesTests.User_info_names_the_last_room_…` (`ServerFrames.UserInfo` + `TableFrames.LastRoom`). Các ô
ngoài `lr` như P4 (HOP-DONG-DANG-NHAP §4.3).

| Cảnh | Client làm gì với `cmd 100` | Nguồn |
|---|---|---|
| **bàn** (TLFS) | đặt `gold`, `customerID`, `uid`, `displayName` từ `As.gold`, `id`, `uid`, `dn`; rồi: có `lr` ⇒ `JoinRoom(lr.rid, lr.sid, lr.pwd ?? "")`; không `lr` mà có `lg` ⇒ y như vậy với `lg`; **không có cả hai ⇒ bỏ bàn, về danh sách bàn**. Không điều kiện trạng thái nào | TLFS:590-609 |
| **danh sách bàn** (TVC) | đặt số dư và thông tin; **`lr` / `lg` bị bỏ qua** (chỉ ghi log) | TVC:463-490 |
| **sảnh** (LVC) | có `lr` ⇒ dựng màn che, `backToPlayGame(lr.gid)` — nạp cảnh danh sách bàn của game đó, phát `LoadRooms` (⇒ một `300`) — rồi `joinRoom(lr.rid, lr.sid, pwd)`; `lg` y hệt | LVC:2159-2217, 2509-2553 |

- `lr.sid` bắt buộc và phải là `serverId` hiện tại hoặc một `servers[].id` (§1). `lr.gid` phải là số của game.
- Server chỉ gửi `lr` khi người đó **có ghế vào lại được** — việc vào lại chắc chắn được nhận hoặc được kết thúc dứt khoát
  (§7); không bao giờ gửi `lg` (khác biệt gốc giữa `lr` và `lg`: [CHƯA BIẾT]; client xử hai ô như nhau).
- `310`: ở cảnh bàn TLFS chỉ lấy `As.gold` vào `GameConfigManager.gold` (TLFS:574-579); ở danh sách bàn lấy cả `gold` và
  `safe` (TVC:402-410). Thiếu `As` ⇒ TypeError ở cả hai. `310` và `100` là hai khung duy nhất đặt con số đó.

---

## 3. Vào phòng, rời phòng, gắn socket–ghế

### 3.1 JoinRoom — `[3,"Simms",rid,pwd]`

```
nhận:     [3,true,0,48211,""]        rồi LUÔN một 202 (§4)
từ chối:  [3,false,0,0,"Bạn đang ngồi ở một bàn khác."]
```

Khung vàng: `TableFramesTests.Joining_a_room_…` (`TableFrames.JoinAccepted` / `JoinRefused`).

| Cảnh lúc câu trả lời tới | Client làm | Nguồn |
|---|---|---|
| danh sách bàn | gỡ màn che; chỉ số 1 đúng ⇒ `state.roomId = khung[3]`; sai ⇒ toast `khung[4]` rồi **nối lại socket sảnh** và nạp lại danh sách | TVC:496-507 |
| sảnh | đúng ⇒ `state.roomId = khung[3]`; sai ⇒ toast `khung[4]`, gỡ màn che | LVC:1992-2006 |
| **bàn** | **không làm gì**: TLFS không ghi đè `handleJoinRoomResponse`, bản gốc rỗng | BFS:158-160 |

- **Chỉ số 3 phải là số phòng THẬT**, kể cả khi yêu cầu mang số bể: client lấy nó làm `rid` của mọi khung trong bàn. Không
  bao giờ `−1` (hệ cũ / Go88 trả `−1`), không bao giờ một số bể — `TableFrames.JoinAccepted` từ chối cả hai.
- Chỉ số 2 client không đọc: gửi 0 [TỰ ĐỊNH NGHĨA]. Chỉ số 4 là chuỗi; khi nhận, client không đọc nó: gửi `""`.
- **Bàn chỉ mở khi `202` tới** (TVC:395-397), không phải khi JoinRoom được nhận ⇒ mỗi `[3,true,…]` được theo sau bởi
  **đúng một** `202`. Mỗi `202` ở cảnh danh sách bàn khởi động một lần đổi cảnh.
- **`[3,false,…]` chỉ dành cho JoinRoom mang SỐ BỂ.** Số bể chỉ tới từ `ri` ở cảnh danh sách bàn, nơi lời từ chối được
  hiện. JoinRoom mang **số phòng thật** (từ `lr`, hoặc từ `ri` của người đang có ghế) có thể tới từ một trang đang **ở bàn**,
  nơi câu trả lời bị bỏ qua và lời từ chối là bàn trắng mãi ⇒ với số phòng thật, server chỉ có hai câu trả lời: nhận, hoặc
  **đóng socket (1012)** — khi ghế không phục vụ kịp (bàn bận quá 5 s, vượt ngân sách), ghế đã không còn, hay phòng thuộc
  slot khác. Client nối lại, và `cmd 100` kế nói cho nó biết nó đứng ở đâu (§7). (THIET-KE-P6 §5.9 còn một nhánh
  `[3,false,0,0,"Bàn đã đóng."]` cho số phòng thật — phụ lục A, mục 9.)
- JoinRoom lặp lại cho bàn mình đang gắn ⇒ trả lời và ảnh chụp lần nữa.
- `pwd` không được dùng (bản đầu không có bàn mật khẩu).

### 3.2 LeaveRoom — `[4,"Simms",rid]`, và khung `[4,…]` do server tự gửi

```
nhận:            [4,true,0,0,0,""]
từ chối giữa ván: [4,false,0,0,0,"Bạn không thể rời phòng khi đang chơi"]
server gỡ ghế:    [4,true,0,0,0,"Bạn đã rời bàn vì chưa sẵn sàng."]
```

Khung vàng: `TableFramesTests.Leaving_a_room_…`, `…The_refusal_to_leave_in_mid_game_is_the_clients_own_text_byte_for_byte`
(`TableFrames.LeaveAccepted` / `LeaveRefusedWhilePlaying` / `SeatTaken`).

Client gửi LeaveRoom khi: bấm rời lúc nó **không** ở `PLAYING` (COP:110-112 → TLFS:524-529, sau màn che); **quay lại tab
lúc đang `WAITING`** (TLFS:520-521); sau màn kết quả nếu đã hẹn rời (TLFS:1002). Lúc đang `PLAYING`, bấm rời không gửi gì:
toast "Bạn sẽ rời phòng khi kết thúc ván." và hẹn rời (COP:113-122).

TLFS đọc chỉ số 1 (`ok`), 4 (`reason`), 5 (`msg`) (TLFS:536-544):

| Khung | Client làm | Nguồn |
|---|---|---|
| `ok = false`, `msg ==` đúng **"Bạn không thể rời phòng khi đang chơi"** | `forceRefresh()`: đóng và mở lại socket ⇒ đường nối lại (§7) | TLFS:540 |
| `ok = false`, `msg` khác | **vẫn rời bàn** (về danh sách bàn); `msg` không bao giờ được hiện | TLFS:540; BFS:162-164; TLFS:524-525 |
| `ok = true`, `reason == 3` | chỉ đặt cờ `forceKick`; việc rời nằm trong đồng hồ kết ván của client | TLFS:541, 1002 |
| `ok = true`, `reason` khác | rời ngay, ở mọi trạng thái | TLFS:541; BFS:162-164 |
| mọi `ok = true` | `msg != ""` ⇒ cất vào `pendingErrorMgs`; cảnh danh sách bàn toast từng câu 0,5 s sau khi nạp (toast sau thay toast trước) | TLFS:542; TVC:98-104 |

- **Luôn đủ 6 phần tử, chỉ số 5 là chuỗi**: thiếu ⇒ `undefined != ""` ⇒ client đẩy `undefined` vào hàng toast.
- **Câu từ chối giữa ván bất di bất dịch.** `TableWire.CannotLeaveWhilePlaying` là đúng 47 byte UTF-8 của hằng trong tệp
  client (TLFS:540), khung vàng ghim từng byte. Khác một ký tự — kể cả cùng chữ nhưng khác cách ghép dấu — là client rời
  bàn trong khi ghế còn trong ván.
- **Không bao giờ `reason 3`**, và không gì được dựa vào nó (S9): một `202` chỉ **hoãn** việc rời của nó — `prepareNewGame`
  dừng đồng hồ (TLFS:1474) nhưng cờ `forceKick` còn nguyên, nên việc rời nổ ở cuối ván kế —, chỉ `[1,true]` mới xoá cờ
  (TLFS:508), và client rời theo cờ này **không gửi LeaveRoom**: server không được báo. Chỉ số 2, 3, 4 gửi 0 [TỰ ĐỊNH NGHĨA].
- **Khung `[4,true,0,0,0,<câu>]` do server tự gửi** (gỡ ghế, đóng bàn): **một lần**, chỉ tới socket đang gắn ghế đó, sau
  khi đã gỡ gắn. Cùng khung đó tới một trang **đã ở danh sách bàn** ném người chơi ra sảnh chính không một lời: TVC không
  ghi đè `handleLeaveRoomResponse`, bản gốc gọi `leaveRoom()` = về sảnh (GPM:709-719; BFS:162-164, 126-128) — S8-b: đúng thế,
  kể cả trong ~0,3 s đầu sau `202` của một JoinRoom ⇒ khung này đi **sau quãng im lặng** của §7; một khung thứ hai tới ngay sau
  khung thứ nhất thì bị client nuốt. Tới cảnh bàn (S4, S8-a): client rời ngay và câu **đọc được 2,07–2,13 s** ở danh sách bàn —
  sau ván thường, sau ăn trắng và giữa ván. Sau khung này client còn giữ socket của slot 1,5–2,6 s và lệnh người chơi bấm trong
  lúc đó vẫn tới: server bỏ và đếm, không đóng socket (THIET-KE-P6 §5.9).
- **LeaveRoom không phục vụ được** (bàn bận quá 5 s, vượt ngân sách): mọi `[4,false,…]` khác câu trên làm client rời trong
  khi ghế còn ⇒ hợp đồng chọn **đóng socket (1012)**, không trả lời. (THIET-KE-P6 §5.2 chỉ viết "nhận trả lời bận" — xem
  phụ lục A, mục 4.)
- Từ chối giữa ván chỉ áp cho ghế **được chia** ván đang chạy; ghế ngồi xem rời được. Bảng đầy đủ: THIET-KE-P6 §5.12.

### 3.3 Gắn socket–ghế (phía server; mã ở `Platform.GameHost/Realtime/SocketSession.Rooms.cs` và `SeatWatch.cs` — P6.3a)

Một socket (zone `Simms`) gắn tối đa một ghế; một ghế gắn tối đa một socket; **socket mới luôn thắng**, và socket bị thay
không được báo gì. Mỗi lần gắn có hàng khung riêng, chết cùng lần gắn. Trước khi một khung của bàn rời socket, vòng VIỆC so
người đang đăng nhập zone `Simms` và lần gắn hiện tại của socket với người nhận và lần gắn của khung; lệch ⇒ bỏ khung. Mối
nối: `Platform.GameHost/Tables/Abstractions/RoomGateway.cs`. Hai tab (S10, đúng từng bước): tab thứ hai tự vào bàn và giành ghế;
một lệnh phòng từ socket không gắn của chính người đang có ghế ⇒ server đóng socket đó (1012), nó nối lại và giành lại ghế — cú
bấm đó mất. Hai ca chỉ bỏ-và-đếm, và việc tab được quay lại tự hành động: THIET-KE-P6 §5.9.

---

## 4. `202` — ảnh chụp bàn

Ba dạng, một handler (TLFS:658-714). Thứ tự client xử: gỡ màn che → đặt trạng thái từ `gS` → `setGameConfig` (**xoá danh
sách người và mọi biểu tượng sẵn sàng**, TLFS:1365-1373, 1488-1495) → tìm ghế của mình → `addPlayer` từng dòng →
`prepareNewGame()` → (nếu có) lộ danh tính → (nếu có) dựng lại ván.

```
chờ:       [5,{"cmd":202,"b":1000,"gS":1,"rmT":0,"aid":1,"Mu":2,"hpwd":false,"tfeg":5000,"ps":[
              {"uid":"1001","sit":0,"dn":"player01","m":500000,"C":true,"a":"/a/03.png","r":false},
              {"uid":"1002","sit":1,"dn":"player02","m":300000,"C":false,"a":"/a/07.png","r":true}]}]
ngồi xem:  như "nối lại" bên dưới, dòng của người xem "pS":0,"rmC":0,"cs":[] — không dòng nào có bài (từ 2026-11-02, §4.3)
nối lại:   [5,{"cmd":202,"b":2000,"gS":3,"rmT":14500,"aid":1,"Mu":4,"hpwd":false,"tfeg":5000,"ps":[
              {…,"uid":"1001","sit":0,…,"pS":2,"rmC":11},
              {…,"uid":"1002","sit":1,…,"pS":3,"rmC":4,"cs":[9,30,43,5]},
              {…,"uid":"1003","sit":2,…,"pS":1,"rmC":9},
              {…,"uid":"1004","sit":3,…,"pS":0,"rmC":0}],"re":1,"ldc":[20,21]}]
```

Khung vàng: `TableFramesTests.A_waiting_table_…`, `…A_viewers_snapshot_…` (`TableFrames.Snapshot`);
`TienLenFramesTests.A_resume_snapshot_…` (`TienLenFrames.ResumeSnapshot`).

### 4.1 Ô cấp bàn

| Ô | Kiểu | Client làm gì | Thiếu / sai thì | Nguồn |
|---|---|---|---|---|
| `b` | số | nhãn `"Bàn: " + (Mu==2 \|\| hpwd ? serverId+""+roomId : "Ẩn Danh") + " - Cược: " + b`; câu xác nhận "Báo quây" | nhãn `NaN` | TLFS:660, 1367-1368, 1372 |
| `gS` | số | `3` hoặc `4` ⇒ `VIEWING`, khác ⇒ `WAITING`; `gS > 1` **và** `Mu > 2` ⇒ lộ danh tính các ghế khác | coi là chờ | TLFS:668-669, 699-700 |
| `rmT` | số (ms) | chỉ dùng khi nối lại: số giây còn lại của lượt, chặn trên 20 | `NaN` | TLFS:662-663, 876-877 |
| `aid` | số | truyền đi, không dùng | — | TLFS:664, 670 |
| `Mu` | số | `2` ⇒ chỉ vẽ một đối thủ, ẩn nút "Báo quây"; khác ⇒ ba đối thủ. Còn gác chat và ẩn danh (§11) | bố cục 4 ghế | TLFS:665, 1366-1370 |
| `hpwd` | bool | hiện số bàn | false | TLFS:667, 1367 |
| `tfeg` | số (ms) | `_timeToFinish = tfeg / 1000`: độ dài màn kết quả của **mọi** ván sau đó | mọi độ trễ thành `NaN` | TLFS:671-673, 904, 996 |
| `ps` | mảng | các ghế (§4.2) | TypeError (`d.length`) | TLFS:674 |
| `re` | số | `== 1` **cùng** `gS` 3 / 4 ⇒ dựng lại ván (`reconnectLastGame`) | ảnh chụp thường | TLFS:701-712 |
| `ldc` | mảng số | bộ bài đang nằm trên bàn, vẽ theo thứ tự mảng | TypeError khi nối lại (`n.length`) | TLFS:710, 845-875 |

- `gS` [TỰ ĐỊNH NGHĨA] (`TablePhase`): **1** = bàn chờ, hoặc đang hiện kết quả; **3** = đang có ván. Không gửi 2 và 4.
- `rmT`: 0 trong ảnh chụp chờ và ngồi xem. `aid` luôn 1. `hpwd` luôn false.
- `tfeg`: một hằng của game, có trong **mọi** `202` (bản đầu 5.000 — THIET-KE-P6 §12, L6).

### 4.2 Dòng `ps[i]`

| Ô | Kiểu | Client làm gì | Thiếu / sai thì | Nguồn |
|---|---|---|---|---|
| `uid` | chuỗi | danh tính; dòng có `uid == GameConfigManager.uid` (so `==` với `uid` của `cmd 100`) là ghế của mình | ghế không bao giờ khớp | TLFS:676, 635-637, 593-595 |
| `sit` | số | ghế **của mình** đặt `mySit`; ghế khác được xếp theo `mySit` | mình không có trong `ps` ⇒ `mySit = −1` ⇒ **không vẽ đối thủ nào** | TLFS:676-678, 1383-1387 |
| `dn` | chuỗi | tên hiển thị; client đọc `.length` | TypeError | TLFS:688; BGPV:202 |
| `m` | số | tiền dưới tên ghế | nhãn `undefined` | TLFS:684; BGPV:202, 269-275 |
| `C` | bool | là chủ bàn (biểu tượng; `getIsHost()`) | không phải chủ bàn | TLFS:683, 1433; BGPV:204 |
| `a` | chuỗi | URL ảnh đại diện của ghế **khác** (ghế mình dùng `avaURL` của `cmd 100`) | nạp `undefined` | TLFS:694; BGPV:202 |
| `r` | bool | cất làm `isReady` và **không bao giờ hiện**: biểu tượng sẵn sàng chỉ do `cmd 5` bật | — | TLFS:690, 1433; BGPV:198-205, 219-225 |
| `pS` | số | nối lại: `3` = ghế tới lượt (được thanh đồng hồ), `2` = đã bỏ lượt trong vòng đang đánh (được đếm là một lần bỏ lượt); giá trị khác: không tác dụng | — | TLFS:685, 843-845, 877-880 |
| `rmC` | số | nối lại: ghế khác được vẽ từng đó **lưng bài** | 0 lưng ⇒ ngưỡng đếm bỏ lượt sai (§6.3) | TLFS:686, 812-823 |
| `cs` | mảng số | nối lại, **chỉ đọc ở dòng của chính mình**: tay bài của mình, vẽ theo thứ tự mảng | — | TLFS:702-709, 824-842 |
| `pi`, `pid`, `As`, `id` | — | đọc, truyền đi, không dùng | — (không gửi) | TLFS:691-697 |

- **Người nhận phải có trong `ps`.** `sit` từ 0 tới `Mu − 1`, không trùng; `uid` không trùng (`TableFrames.Snapshot` từ chối
  vi phạm). Bàn 4 ghế: ghế kế (`mySit + 1`) vẽ bên phải, `+2` phía trên, `+3` bên trái (TLFS:1388-1423; vị trí từng nút: [TS §5.1]) — số ghế
  tăng dần là chiều đánh.
- `uid` là **chuỗi của id người chơi**, cùng một cách viết với `cmd 100` (`TableWire.Uid`; khung vàng so hai bên).
- Tên, ảnh, tiền của ghế khác là **thật** cả ở bàn 4 ghế: client tự che tới lúc chia rồi dùng lại dòng đã cất
  (BGPV:185-188, 198-205).
- `pS` [TỰ ĐỊNH NGHĨA ngoài 2 và 3] (`TienLenSeatStatus`): **3** tới lượt · **2** đã bỏ lượt trong vòng hiện tại · **1**
  đang trong ván · **0** không được chia. Dạng chờ **không có** `pS`, `rmC`; dạng ngồi xem có, như dạng nối lại.
- **`cs` chỉ có ở dòng của người nhận**; dòng khác không có khoá `cs`. `TienLenFrames.ResumeSnapshot` nhận đúng MỘT tay
  bài cho MỘT người và không có chỗ nào khác chứa bài (§6.5).

### 4.3 Sau `202`, client tự làm gì

`prepareNewGame()` (TLFS:1470-1477) dọn tay bài, đặt lại bộ đếm bỏ lượt, và — **nếu mình không phải chủ bàn và trạng thái
là `WAITING`** — hiện nút SẴN SÀNG, hoặc gửi `cmd 5` ngay khi bật "Tự Động Sẵn Sàng". Vì thế:

- **`202` không `re` tới một ghế đang được chia là phá ván của ghế đó** (tay bài bị dọn, trạng thái về `VIEWING` /
  `WAITING`). Giữa ván, ghế được chia chỉ nhận dạng nối lại (`re: 1`). Hệ quả: **không đổi chủ bàn giữa ván** — `203` kéo
  theo `202` (§5.2); xem phụ lục A, mục 3.
- **Không bao giờ `re: 1` trong pha kết quả**: client sẽ đứng ở `PLAYING` chờ một `252` không tới, và `250` kế buộc nó nối
  lại (TLFS:739) [SUY LUẬN]. Trong pha kết quả gửi dạng chờ (`gS: 1`).
- **Ghế ngồi xem** (từ 2026-11-02; chủ dự án: "vào giữa ván phải thấy bài trên bàn"): server gửi dạng nối lại với tay bài
  **rỗng** ở dòng của người xem (`TienLenFrames.WatchSnapshot`; `IWatchedRound` của khung, THIET-KE-P6 §5.10): `reconnectLastGame`
  vẽ lưng bài từng ghế (`rmC`), bài trên bàn (`ldc`), thanh đồng hồ của ghế `pS 3`, chữ "Bỏ" của ghế `pS 2`; nước đánh sau đó
  bay từ lưng bài ra bàn, `252` lật bài từng ghế. Gửi khi ngồi xuống / nối lại giữa ván, và lúc chia cho ghế không được chia
  (sau `202 gS:3` trơn). **Vá client #22** (TLFS:811, 881, 1017): tay rỗng ⇒ trang giữ `VIEWING` (rời được ngay), avatar không
  dời, và vòng bài kết thúc sau **ít hơn một** lần bỏ lượt (người xem coi mọi ghế của ván là đối thủ). Nút SẴN SÀNG vẫn hiện
  suốt ván nếu trang đã ngồi trước khi chia (bấm là gửi `cmd 5`, §5.3). Sau pha kết quả: `202` chờ mới (+ phát lại `cmd 5`).
  Ván **ăn trắng** thì người xem vẫn không thấy gì (chỉ `202 gS:3` trơn, rồi `252`). Trước 2026-11-02 (S3): `gS:3` không `re`,
  không lá nào; nước đánh không vẽ được vì không có lưng bài; "Bỏ" chỉ hiện 0,75 s.

---

## 5. `200`, `203`, `5` — ghế, chủ bàn, sẵn sàng

### 5.1 `200` — có người ngồi / ghế trống

```
[5,{"cmd":200,"t":1,"p":{"uid":"1002","sit":1,"dn":"player02","m":300000,"C":false,"a":"/a/07.png","r":true}}]
[5,{"cmd":200,"t":2,"p":{"uid":"1002"}}]
```

Khung vàng: `TableFramesTests.A_seat_taken_is_told_…` (`TableFrames.SeatJoined` / `SeatLeft`).

| Ô | Client làm gì | Nguồn |
|---|---|---|
| `t` | `1` = có người ngồi, `2` = ghế trống; giá trị khác: bỏ qua | TLFS:716-717, 732 |
| `p` (t = 1) | `addPlayer` với `uid`, `sit`, `dn`, `m`, `C`, `a`, `r` (không có `r` ⇒ false); `uid` đã có trong bàn thì bỏ qua. `g`, `pid`, `As`, `id` đọc rồi bỏ | TLFS:718-731, 1429-1431 |
| `p.uid` (t = 2) | `removePlayer`: **bàn 2 ghế đang `PLAYING` ⇒ hoãn** tới hết màn kết quả; ngoài ra dọn ghế ngay và xét lại nút BẮT ĐẦU | TLFS:733-734, 1449-1457, 999-1001 |

- `p` luôn có: thiếu ⇒ TypeError.
- **Không `t: 2` cho ghế đang có bài trong ván**: ở bàn 4 ghế nó hạ ngay ngưỡng đếm bỏ lượt của mọi client (§6.3). Server
  giữ ghế được chia tới hết ván nên không có ca đó.

### 5.2 `203` — đổi chủ bàn

```
[5,{"cmd":203,"uid":"1002"}]
```

Khung vàng: `TableFramesTests.A_new_owner_…` (`TableFrames.OwnerChanged`). Client (TLFS:568-570, 614-626): đặt lại cờ chủ
bàn của mọi ghế; **nút SẴN SÀNG của mình bị ẩn ở mọi `203`, ai là chủ bàn mới cũng vậy** (TLFS:622); biểu tượng sẵn sàng
của chủ bàn mới bị tắt; nếu chủ bàn mới là mình thì xét nút BẮT ĐẦU.

⇒ `203` không bao giờ đi một mình: sau nó, mỗi ghế nhận **một `202` mới** rồi các `cmd 5` phát lại (§5.3). Chỉ gửi khi bàn
đang chờ (§4.3). **Chủ bàn mới là ghế CÒN NGƯỜI ĐỨNG SAU** (socket đang gắn và có ping trong 12 s — §5.3) kế tiếp theo số
ghế, khi có một ghế như thế; chỉ khi không ghế nào còn người đứng sau thì một ghế chỉ còn gắn mới giữ / nhận quyền. Một
chủ bàn **im** (gắn mà hết ping) mất quyền ở lượt kế của bàn nếu có ghế còn người đứng sau (THIET-KE-P6 §5.10; vòng soát
lõi khung FC2-2). S1: cả chuỗi `203 → 202 → cmd 5` đưa mọi nút về đúng chỗ, cho ghế vừa gắn lại và ghế vẫn gắn nguyên (bỏ `202`
thì nút SẴN SÀNG mất hẳn; bỏ phát lại thì không ai có biểu tượng sẵn sàng).

**Một ca khác điều mong đợi (S1-f):** `203` gọi tên người khác và `202` **không bao giờ tắt nút BẮT ĐẦU** — `setHostPlayer` chỉ
gọi `checkBeginButtonState()` khi chủ bàn mới là mình (TLFS:622), nhánh `202` không gọi nó ⇒ chủ bàn **cũ** còn ngồi vẫn thấy BẮT
ĐẦU, đè lên SẴN SÀNG, tới một `200 t=2` bất kỳ, một `[1,true]` hoặc một lần chia. Server không gửi gì thêm cho ca đó (lead chốt);
vá client 6.4 (THIET-KE-P6 §6). Tới khi vá ra, nút thừa chỉ hỏi một câu và cùng lắm gửi một `cmd 5` "sẵn sàng".

### 5.3 `5` — sẵn sàng và bắt đầu

```
client:  [5,"Simms",48211,{"cmd":5}]
server:  [5,{"cmd":5,"uid":"1002"}]
```

Khung vàng: `TableFramesTests.A_new_owner_…` (`TableFrames.Ready`).

- Client gửi **cùng một lệnh** từ ba chỗ: nút SẴN SÀNG (TLFS:256-258); nút **BẮT ĐẦU của chủ bàn** (TLFS:244-255 — có ghế
  chưa sẵn sàng thì hỏi "Có người chơi chưa sẵn sàng, bạn có muốn chơi không?" trước); tự sẵn sàng sau mỗi
  `prepareNewGame` (TLFS:1476). Thân chỉ có `cmd` (GPM:329-335).
- Client nhận `{cmd:5,uid}` (TLFS:565-567, 628-633): bật biểu tượng sẵn sàng của ghế đó; nếu là mình thì ẩn nút SẴN SÀNG;
  nếu mình là chủ bàn và đó là người khác thì xét nút BẮT ĐẦU.
- Nút BẮT ĐẦU hiện ⇔ `isHost && !PLAYING && (số đối thủ có biểu tượng sẵn sàng) ≥ 1` (TLFS:1460-1468), và chỉ được **xét**
  ở ba lúc: `cmd 5` của người khác, `203` gọi tên mình, một ghế bị gỡ (TLFS:631, 622, 1456) — không ở `202`, không ở
  `200 t=1`.
- Mọi biểu tượng sẵn sàng bị tắt ở mỗi lần chia (TLFS:1230-1233) và ở mỗi `202` (TLFS:1491-1494).

Nghĩa vụ của server (THIET-KE-P6 §5.10; lõi khung ở `Platform.GameHost/Tables/TableActor*.cs`, P6.4a; cổng ở P6.3a — hai bên nối với nhau ở lát mỏng P6.L):
1. `cmd 5` từ ghế không phải chủ bàn, lúc bàn chờ — **và ghế đó còn người đứng sau** (mục 2): đặt cờ, phát `{cmd:5,uid}` cho
   **cả bàn, kể cả người gửi**. **Gửi lại khi cả bàn đã thấy dấu đó** (trang bật "Tự Động Sẵn Sàng" gửi ở mỗi `202`):
   không đổi gì — `{cmd:5,uid}` dội cho **riêng người gửi**, các ghế khác không nhận gì (P6.4b, từ vòng soát cổng). Từ một ghế **im** (socket gắn, không ping trong 12 s — tab ẩn bật "Tự Động Sẵn Sàng" vẫn
   trả lời mỗi `202` bằng lệnh này: S2, S11-g): lệnh bị **bỏ và đếm, KHÔNG dội lại** — ở bàn chờ, giữa ván và trong pha
   kết quả (FC2-2). Client khi không được dội: nút SẴN SÀNG **còn đó** (nó chỉ tự ẩn ở dấu của chính mình, TLFS:632); trang
   bật "Tự Động Sẵn Sàng" thì không có nút, và gửi lại ở `202` kế (TLFS:1476). Biểu tượng
   sẵn sàng của **chính mình** là thứ làm client coi mình là người tham gia ván kế (TLFS:1184, 1226-1228), và chỉ khung dội
   này bật nó: không có ⇒ client ở `WAITING` suốt ván và `252` làm nó chia bài lần hai (TLFS:789).
2. `cmd 5` từ chủ bàn: bắt đầu ván (đủ điều kiện), hoặc `cmd 1` (câu g, b, d — §12). Lệnh này từ ghế khác chỉ là "sẵn sàng".
   **Sau MỌI lần bắt đầu bị từ chối mà bàn còn chờ, chủ bàn nhận `cmd 1` RỒI một `{cmd:5,uid}` cho từng ghế đang sẵn sàng**
   (vòng soát lõi khung FC-1; S11): client tự ẩn nút BẮT ĐẦU ngay trong cú chạm (TLFS:244-255), `cmd 1` chỉ là toast
   (TLFS:790-792), và trang chỉ xét lại nút khi một `cmd 5` của người khác tới lúc mình là chủ bàn (TLFS:628-633) — chỉ
   `cmd 1` thì không ai ở bàn còn nút nào để bấm (S11-a); thêm các `cmd 5` thì nút hiện lại sau 73–85 ms (S11-b…d).
   **Ai được chia:** chủ bàn và các ghế sẵn sàng **còn người đứng sau** — socket đang gắn và có ping (khung loại 7) trong
   12 s gần nhất; luật áp cho cả chủ bàn, và được hỏi lại khi tiền giữ đã vào: có ghế mất người đứng sau trong lúc đó ⇒
   ván bị huỷ **trước khi có `250` nào**, tiền về đủ, chủ bàn nhận câu d + các `cmd 5`, mỗi ghế của lần giữ có thông báo
   câu z (THIET-KE-P6 §5.10). **Ghế sẵn sàng mà bị thấy là im** — ở lần bắt đầu, hay lúc tiền đã giữ — **mất dấu ngay**:
   bàn còn chờ thì mọi ghế nhận **một `202` chờ mới** rồi các `cmd 5` phát lại (đúng chuỗi của mục 5), nên điều chủ bàn
   thấy là điều sẽ được chia; trang của chính ghế im trả lời `202` đó bằng `cmd 5` — bị bỏ theo mục 1 (FC2-2).
3. **Luật phát lại:** sau mỗi `202` gửi cho một ghế khi bàn đang chờ, gửi tiếp cho ghế đó một `{cmd:5,uid}` cho **từng**
   ghế đang sẵn sàng. Lặp `cmd 5` thì người gửi nhận lại tiếng dội của mình (mục 1) — idempotent.
4. Cờ sẵn sàng thuộc về lần gắn socket đã gửi nó: mất gắn là mất cờ; cờ xoá ở mỗi lần chia.
5. **Không khung nào tắt được biểu tượng sẵn sàng của MỘT ghế** (nó chỉ tắt ở `202`, `203`, lần chia, ghế trống — S1) ⇒ khi một
   ghế đang sẵn sàng mất gắn lúc bàn chờ, các ghế còn lại nhận **một `202` chờ mới** rồi phát lại `cmd 5` của những ghế còn sẵn
   sàng (lead chốt 2026-10-10).
6. `cmd 5` **giữa ván** từ ghế không được chia (nút SẴN SÀNG của nó hiện suốt ván — S3), hay trong pha kết quả từ ghế không phải
   chủ bàn: **nhận** làm cờ cho ván sau; dội `{cmd:5,uid}` cho **riêng người gửi** ngay, các ghế khác được báo ở cuối pha kết quả
   (lead chốt 2026-10-10). Từ chủ bàn trong pha kết quả: `cmd 1` (câu d).

---

## 6. Ván — `250` … `254`

### 6.1 Lá bài

`mã = (mặt − 1) × 4 + chất`, mặt 1 = A, 2 = 2, 3 … 13 = 3 … K; chất 0 ♠, 1 ♣, 2 ♦, 3 ♥ (`decodeCard`: `S = mã % 4 + 1`,
`N = ⌊mã / 4⌋ + 1`, rồi 1 → 14 và — với TLMN — 2 → 15; MBC:46-52). A♠ = 0, 2♠ = 4, 3♠ = 8, K♥ = 51. Trùng `Games.TienLen.
Card` (`Card.cs`). **Client hiện tay bài và nước đánh theo đúng thứ tự mảng, không tự xếp** (TLFS:1196-1198, 1123-1167) ⇒
server gửi mọi mảng lá đã xếp tăng dần theo độ mạnh (3♠ trước, 2♥ sau — thứ tự duyệt của `CardSet`).

### 6.2 `250` — chia bài (riêng từng ghế)

```
[5,{"cmd":250,"cs":[8,13,18,23,24,29,34,39,40,45,50,3,4],"tP":{"uid":"1002"},"lpi":["1001","1002"]}]
```

Khung vàng: `TienLenFramesTests.A_deal_is_one_hand_…` (`TienLenFrames.Deal`).

| Ô | Kiểu | Client làm gì | Thiếu / sai thì | Nguồn |
|---|---|---|---|---|
| `cs` | mảng 13 số | tay bài của mình; **lượt đầu khởi động khi lá thứ 13 bay xong** (`(l += 1) >= 13`) | dưới 13 ⇒ lượt đầu không bao giờ bắt đầu; thiếu ⇒ TypeError | TLFS:740, 1184-1207 |
| `tP` | `{uid}` | người đi đầu (`nextTurn(tP.uid)` sau hoạt ảnh chia) | TypeError (`t.tP.uid`) | TLFS:741, 1236-1238 |
| `lpi` | mảng chuỗi | các `uid` được chia: mỗi người **khác mình** nhận một lưng bài cho mỗi lá của mình | TypeError | TLFS:742, 1209-1225 |
| `ps` | — | đọc nếu có, truyền đi, không dùng | — (không gửi) | TLFS:743-745 |

- Tới khi client đang `PLAYING` ⇒ client **tự đóng và mở lại socket** (TLFS:739). Client chỉ rời `PLAYING` sau `tfeg` giây
  kể từ `252` (§8) ⇒ ván kế không được chia sớm hơn.
- "Người tham gia" = `isHost() || isReady()` của chính ghế mình: lộ danh tính, và chỉ khi đó `_state = PLAYING`
  (TLFS:1184, 1226-1228).
- Client không áp luật đi đầu nào (không đòi 3♠).
- Server: gửi sau khi tiền giữ đã `COMMIT`; đúng 13 mã; `lpi` = mọi ghế được chia, có `tP`; **không gửi khi ăn trắng**
  (§6.6). Mỗi `250` mang đúng MỘT tay bài và đi tới đúng ghế của nó (§6.5).

### 6.3 `253` / `254` — nước của tôi; `251` — một nước đánh hoặc một lần bỏ lượt

```
client:  [5,"Simms",48211,{"cmd":253,"cs":[20,21]}]      [5,"Simms",48211,{"cmd":254}]
đánh:    [5,{"cmd":251,"fP":{"uid":"1001","pS":1,"dCs":[20,21]},"tP":{"uid":"1002"}}]
bỏ lượt: [5,{"cmd":251,"fP":{"uid":"1002","pS":2},"tP":{"uid":"1001"}}]
chặt:    [5,{"cmd":251,"fP":{"uid":"1003","pS":1,"dCs":[16,17,18,19],"mX":6000},"tP":{"uid":"1001"}}]
```

Khung vàng: `TienLenFramesTests.A_play_names_its_cards_and_a_pass_has_no_cards_at_all` (`TienLenFrames.Played` / `Passed`);
khung của cú chặt: `…A_play_carries_no_chop_amount_until_one_is_given` — tứ quý chặt một con heo đỏ ở bàn 1.000, `mX` = 6 lá ×
1.000 (§9.3).

**Client gửi.** `253 {cs}`: các mã đang chọn, theo thứ tự trên tay (TLFS:477-482; GPM:353-360), sau phép kiểm tại chỗ của
nút ĐÁNH BÀI (§13). `254`: không kiểm gì (TLFS:443-445, 473-475; GPM:345-351). Không gì đổi trên màn hình tới `251` kế.

**Server.** Xét đủ luật mọi `253` (client thật gửi được nước sai — §13). `cs` đọc bằng hàm toàn phần: mảng 1–13 số nguyên
0 … 51 không lặp; mọi thứ khác là lời từ chối. Nhận ⇒ `251`, hoặc `252` nếu nước đó hết bài. Từ chối ⇒ `[5,{cmd:1,mgs}]`
cho riêng người gửi (§12); không gì khác đổi.

| Ô của `251` | Kiểu | Client làm gì | Thiếu / sai thì | Nguồn |
|---|---|---|---|---|
| `fP` | object | người vừa hành động | TypeError (`se.pS`) | TLFS:747, 751 |
| `fP.pS` | 1 hoặc 2 | `1` = đánh, `2` = bỏ lượt; giá trị khác: hai nút của mình đã bị ẩn và không gì nữa xảy ra | — | TLFS:749-752, 765 |
| `fP.uid` | chuỗi | ghế đó | — | TLFS:754, 766 |
| `fP.dCs` | mảng số, khi `pS = 1` | lá vừa đánh, vẽ trái sang phải theo thứ tự mảng | TypeError (`n.length`) | TLFS:753, 1122-1167 |
| `fP.mX` | số, **tuỳ chọn** — server gửi ở khung của một **cú chặt** và chỉ ở đó (§9.3) | `> 0` ⇒ "+mX" ở người vừa đánh và "−mX" ở **người đánh trước đó** (`lastPlayingUserId`), 3 s; nhãn tiền ở ghế không đổi | không hiệu ứng | TLFS:758, 1100-1114 — §9.3 |
| `fP.lm` | — | đọc cùng `mX`, truyền vào `danhBai`, **không dùng** | — (không gửi) | TLFS:758, 1099 |
| `fP.rfu` | — | có ⇒ client đọc **`rfu` cấp trên** `{uid,m,mX}` rồi gọi `refundMoney`, một hàm rỗng | `fP.rfu` mà không có `rfu` cấp trên ⇒ TypeError. **Không bao giờ gửi** | TLFS:758-763, 1174-1176 |
| `tP` | `{uid}` | người tới lượt; `uid == ""` ⇒ không đổi lượt | TypeError (`ae.uid`) | TLFS:748, 755, 767, 1255-1256 |

`pS = 1` → `danhBai` (TLFS:1099-1172): xám bộ cũ; người đánh là mình thì tìm từng mã trong tay (mã lạ bị bỏ qua lặng lẽ,
TLFS:1127-1129 — nên **nước máy đánh hộ mình hiện đúng**), là người khác thì lật từng đó lưng bài; băng-rôn nếu là tứ quý /
ba đôi thông / tứ đôi thông (TLFS:1040-1068); rồi `nextTurn(tP.uid)`.

`pS = 2` → `addBoLuotPlayer(fP.uid)` rồi `nextTurn(tP.uid)` (TLFS:765-769).

**Không có khung "vòng mới": client tự đếm** (TLFS:1013-1038). Mỗi `pS: 2` tăng `boLuotCount`; khi `boLuotCount ≥ số ghế đối
thủ đang có người và còn ít nhất một lá`, client xoá bàn, xoá chữ "Bỏ", đặt "vòng mới". Bộ đếm **không** đặt lại khi có
người đánh; chỉ về 0 ở vòng mới và ở mỗi `prepareNewGame` (TLFS:1022, 1476). Nghĩa vụ của server:
- **một khung `pS: 2` cho mỗi lần bỏ lượt**, kể cả lần máy bỏ hộ; không bao giờ kể bỏ lượt thành `pS: 1, dCs: []`
  (`TienLenFrames.Played` từ chối mảng rỗng);
- ghế đã bỏ lượt đứng ngoài tới khi vòng đặt lại — đúng luật của `Games.TienLen.Round`;
- vòng đặt lại đúng lúc (số ghế còn bài − 1) lần bỏ lượt đã được kể — `TrickReset` của luật.

`nextTurn(uid)` (TLFS:1255-1272): là mình ⇒ nút ĐÁNH bật, nút BỎ LƯỢT bật trừ khi "vòng mới", **thanh đồng hồ 20 s**, và
`checkCard()` làm xám các lá không chặn được; là người khác ⇒ thanh 20 s ở ghế đó. Con số 20 là hằng trong mã (§8).

Nước làm hết bài **không có `251`**: nó là `fP` của `252`.

### 6.4 Sự kiện luật → khung

| Sự kiện của `Games.TienLen` | Khung | Tới ai |
|---|---|---|
| `RoundStarted(Hands, FirstSeat)` (`Round.cs:162`) | `250`, mỗi ghế một khung dựng từ góc nhìn của ghế đó | riêng từng ghế được chia |
| `CardsPlayed(Seat, Play, CardsLeft, NextSeat)` (`Round.cs:172`; cú chặt: `MoveResult.Chop`, `Round.cs:232`) | `251` với `pS: 1`, `dCs` = bộ luật đã nhận (đã xếp), `tP` = `NextSeat`; nước đó là một cú chặt ⇒ thêm `fP.mX` = giá của thứ bị chặt × mức cược (§9.3) | cả bàn |
| `TurnPassed(Seat, NextSeat)` (`Round.cs:188`) | `251` với `pS: 2`, không `dCs` | cả bàn |
| `TrickReset(LeaderSeat)` (`Round.cs:203`) | **không khung nào** — chỉ đổi ảnh chụp nối lại (`ldc: []`, hết `pS: 2`) | — |
| `RoundFinished(Outcome)` (`Round.cs:211`) | `252`, **sau** `COMMIT` quyết toán | cả bàn |

Hết giờ: server áp `Round.TimeoutMove` (`Round.cs:348`) — bỏ lượt nếu bàn có bài, đang dẫn thì đánh lá nhỏ nhất — và kể
bằng `251` thường. Không khung nào nói một nước là của máy.

### 6.5 Lá úp

Client không bao giờ vẽ bài của ghế khác từ một khung: tay đối thủ là một **con số** — 13 lúc chia (một lưng bài cho mỗi
lá của mình, TLFS:1209-1225), `rmC` lúc nối lại (TLFS:812-823). Không có `−1` ở đâu.

| Khung | Lá nó mang | Ai được thấy |
|---|---|---|
| `250.cs` | 13 lá của người nhận | chỉ người nhận |
| `202.ps[tôi].cs` (nối lại) | tay bài hiện tại của người nhận | chỉ người nhận |
| `251.fP.dCs`, `202.ldc` | lá đã đánh ra | cả bàn |
| `252.fP.dCs`, `252.*.cs` | nước cuối; bài còn lại của mọi ghế | cả bàn — ván đã xong |
| `202.ps[khác].rmC`, `lpi` | con số, danh sách người | cả bàn |

- Kiểu khung của `Platform.Protocol.TienLen` có chỗ cho **nhiều nhất MỘT tay bài**: `TienLenDeal.Hand`, và `TienLenResume.
  Hand` kèm đúng một `PlayerId` — hàm dựng chỉ ghi `cs` vào dòng của người đó (khung vàng `A_resume_snapshot_has_cards_in_
  the_row_of_the_player_it_is_for_and_in_no_other`). Không kiểu dòng nào khác có ô chứa bài.
- Điều đó chặn việc **vô ý** đặt tay bài thứ hai vào một khung. Nó không quyết định tay bài đó là của ai, cũng không quyết
  định khung tới socket nào: `Platform.Protocol` không tham chiếu project nào nên không nhìn thấy luật. Bảo đảm đó nằm ở
  ba chỗ khác (THIET-KE-P6 §5.4): khung có bài chỉ dựng được từ góc nhìn của MỘT ghế (lớp game, P6.5a); `Narration.Private`
  mang ghế nhận trong chính khung (`TableGame.cs`); phép so người nhận ở vòng VIỆC của socket (`RoomGateway.cs`, P6.3a).

### 6.6 `252` — kết ván

Hai hình, chọn bằng việc **có `fP` hay không** (TLFS:771-789).

```
thường:    [5,{"cmd":252,"fP":{"uid":"1002","dCs":[43],"m":306860,"mX":6860},
               "ps":[{"uid":"1001","m":493000,"mX":-7000,"cs":[8,12,17,22,27,32,37]}]}]
ăn trắng:  [5,{"cmd":252,"ps":[
               {"uid":"1001","m":474000,"mX":-26000,"cs":[8,13,18,23,24,29,34,39,40,45,50,0,1]},
               {"uid":"1002","m":325480,"mX":25480,"cs":[12,17,22,27,28,33,38,43,44,4,5,6,7],"whR":2}]}]
```

Khung vàng: `TienLenFramesTests.A_played_round_…`, `…A_result_row_carries_the_seats_net_of_either_sign_…`,
`…An_instant_win_…` (`TienLenFrames.Finished` / `InstantWin`).

**(A) Kết ván thường — có `fP`.** `fP` là nước cuối **và** dòng kết quả đầu tiên: client gọi `danhBai(fP.uid, fP.dCs, "")`
rồi đẩy `fP` vào danh sách dòng, sau đó tới từng `ps[i]` (TLFS:773-788).

| Ô | Kiểu | Client làm gì | Thiếu / sai thì | Nguồn |
|---|---|---|---|---|
| `fP.dCs` | mảng số | nước cuối | TypeError | TLFS:775, 780 |
| `ps` | mảng | các dòng còn lại | TypeError (`Te.length`) | TLFS:783 |
| `sm` (cấp trên) | — | khác null ⇒ lấy `fP.mX` / `fP.lm` làm tiền chặt của nước cuối; hiệu ứng đó bị hiệu ứng kết quả thay ngay [SUY LUẬN] | **không gửi** (§9.3) | TLFS:779, 894-904 |

Mỗi dòng (`fP` và từng `ps[i]`) (TLFS:889-992):

| Ô | Kiểu | Client làm gì | Thiếu / sai thì | Nguồn |
|---|---|---|---|---|
| `uid` | chuỗi | ghế; `uid` lạ ⇒ bỏ dòng | — | TLFS:891-893 |
| `m` | số | **số tiền mới ở ghế** (`setMoney`) | nhãn `undefined` | TLFS:901-902 |
| `mX` | số | tiền của ván: `winning = \|mX\|`; `mX > 0` ⇒ hiệu ứng thắng "+…", **ngược lại** hiệu ứng thua "−…", trong `0,5 × tfeg` giây | `NaN` | TLFS:897, 903-904; BGPV:281-292, 317-354 |
| `sm` (trong dòng) | — | có ⇒ **thay** `mX` | không gửi | TLFS:898 |
| `whR` | số | mã ăn trắng (§6.7) | 0 | TLFS:899-900 |
| `cs` | mảng số | ghế **khác mình**: lật bài còn lại ra cạnh ghế | không lật gì | TLFS:907-991 |

- **`mX` là số RÒNG của ghế trong cả ván, mang dấu; chỉ dấu của nó chọn hiệu ứng, ở bất kỳ dòng nào.** Dòng `fP` có thể
  ≤ 0 và một dòng `ps` có thể > 0 — client không giả định người hết bài là người thắng. `mX = 0` ⇒ hiệu ứng **thua** với
  chữ "-0" (`setLoseAmount`: `"-" + formatMoneyNumber(0)`, BGPV:288-289; SU:55-60).
- Số được in rút gọn: ≥ 1.000 thành "K", ≥ 1.000.000 thành "M", làm tròn 2 chữ số (6.860 ⇒ "6.86K") (SU:55-60).
- Ghế có `mX ≤ 0` mà client còn đếm đủ **13** lá ở ghế đó hiện chữ **"Cóng"** trong `tfeg` giây — client tự quyết từ số lá
  nó đang vẽ, không từ ô nào (TLFS:1008, 1010).
- Đồng hồ lượt chỉ dừng ở ghế **có dòng** (TLFS:894) ⇒ **mọi ghế được chia phải có đúng một dòng**: người hết bài là `fP`,
  các ghế còn lại trong `ps`, theo số ghế; không lặp người hết bài trong `ps`.
- Sau `tfeg` giây: `_state = WAITING`; gỡ các ghế đã hoãn; rồi rời nếu đã hẹn, không thì `prepareNewGame()` (TLFS:993-1003).
- Số dư của mình ở chỗ khác (`GameConfigManager.gold`) **không** đổi theo `252`.

**(B) Ăn trắng — không `fP`.** Client đặt `_state = WAITING`, lấy `cs` ở **dòng của mình** làm tay bài, mọi `ps[].uid` làm
`lpi`, **tự chạy hoạt ảnh chia**, và khi lá thứ 13 của mình bay xong thì chạy màn kết quả với chính các dòng đó, chờ
`tfeg + 2` giây (TLFS:782-789, 1178-1238, 996). ⇒ ăn trắng là **một khung duy nhất**: không `250` trước nó; một dòng cho
**mọi** ghế được chia, kể cả người thắng; mỗi dòng có `cs` đủ 13 lá, `m`, `mX`; dòng người thắng có `whR`. Dòng của mình
thiếu `cs` ⇒ TypeError; `cs` không đủ 13 ⇒ màn kết quả không bao giờ chạy.

**Bẫy của hình (A):** client đang `WAITING` giữa ván (ghế được chia mà chưa từng thấy `cmd 5` của chính mình) nhận `252`
thường sẽ đi nhánh của (B): chia lại `cs` của dòng mình (TLFS:786-789). Chặn bằng nghĩa vụ 1 của §5.3.

**Server.** `252` chỉ đi **sau** `COMMIT` quyết toán; `m` = số dư ví chính sau quyết toán và `mX` = số ròng, đều đọc lại từ
các dòng quyết toán đã ghi (`SettledSeat` của `TableStoreContract.cs`), không cộng trừ trong RAM (THIET-KE-P6 §5.7).

### 6.7 Mã `whR`

Client đổi mã thành tên băng-rôn (TLFS:1009) rồi chỉ hiện nếu tên đó có trong 13 khung hình của prefab (TLFS:1070-1076);
không có thì không hiện gì. Mã server dùng là giá trị của `InstantWinKind` (`InstantWin.cs:14-35`):

| `whR` | Luật | Có băng-rôn? [TS §5.8] |
|---|---|---|
| 1 | tứ quý 3 (ván khởi đầu của bàn) | không |
| 2 | tứ quý heo | không |
| 4 | sáu đôi bất kỳ | **có** |
| 5 | ba đôi thông có 3♠ (ván khởi đầu) | không |
| 7 | năm đôi thông | không |
| 8 | sáu đôi thông | không |
| 9 | đồng chất | **có** |
| 10 | sảnh rồng | **có** |

Mã 3, 6, 11 client biết nhưng bảng luật không có ⇒ server không bao giờ gửi (THIET-KE-P6 §12, G14). Sau ăn trắng mọi người
thua đều hiện "Cóng" (còn 13 lá). Ván khởi đầu dùng `LightBombsRules.OpeningRound`, các ván sau `OtherRounds`
(`InstantWin.cs:52, 59`).

---

## 7. Nối lại

Nối lại là **đường đồng bộ duy nhất** của client, và nó dùng liên tục.

| Điều gì làm client tự đóng và mở lại socket khi đang ngồi | Nguồn |
|---|---|
| quay lại tab lúc `PLAYING` hoặc `VIEWING` (lúc `WAITING` thì nó gửi LeaveRoom — §3.2) | TLFS:271, 520-522, 532-534 |
| `250` tới khi đang `PLAYING` | TLFS:739 |
| LeaveRoom bị từ chối bằng đúng câu k | TLFS:540 |
| socket rơi: **một** lần thử sau 0,5–2,5 s (chỉ khi tab đang hiện); không được thì vòng ping — ping sau 5 s, 5 s nữa không có pong thì nối lại, tới 100 lần, cùng URL | GNRH:116-131, 70-88; GPM:445-452 |

Trong mọi ca client đóng socket **không gửi LeaveRoom**: ghế phải còn.

Trình tự bắt buộc:

1. Socket mới → LogIn.
2. `[1,true]` ⇒ `initUI()` của view hiện tại (GPM:559-562): ở bàn, mọi nút bị ẩn, **mọi ghế bị dọn trống**, tay bài và bể
   bài về không, `_isNewTurnRound = true`, `forceQuit` / `forceKick` bị xoá (TLFS:491-510). Bàn giờ trống trơn.
3. `[5,{cmd:100,…}]` (§2.5): có `lr` ⇒ JoinRoom; không `lr` / `lg` ⇒ client bỏ bàn. **Không có `cmd 100` thì bàn trắng mãi.**
4. `[3,"Simms",lr.rid,""]` → `[3,true,0,rid,""]` (ở bàn client bỏ qua câu trả lời — §3.1).
5. `202` theo pha của bàn (THIET-KE-P6 §5.11):

| Pha của bàn | Ghế | `202` |
|---|---|---|
| chờ, hoặc đang hiện kết quả | bất kỳ | dạng chờ (`gS: 1`) + phát lại `cmd 5` của các ghế đang sẵn sàng |
| đang chơi | được chia | dạng nối lại (§4): `gS: 3`, `re: 1`, `rmT`, `ldc`, mọi dòng có `pS` và `rmC`, dòng của mình có `cs` |
| đang chơi | không được chia | dạng ngồi xem (`gS: 3`, không `re`) |

`reconnectLastGame(cs của tôi, ldc, rmT / 1000)` (TLFS:805-883): `_state = PLAYING`; mỗi đối thủ nhận `rmC` lưng bài;
`cs` của mình lật ngửa theo thứ tự mảng; nếu mình tới lượt (`pS == 3`) mà số đối thủ có `pS == 2` ≥ số đối thủ còn bài thì
coi bàn là trống; ngược lại bày `ldc`; ghế có `pS == 3` nhận thanh đồng hồ `min(rmT / 1000, 20)` giây; mỗi ghế có `pS == 2`
được đếm là một lần bỏ lượt. Nút của mình: ĐÁNH nếu còn lá chọn được, BỎ LƯỢT ⇔ `ldc` khác rỗng (TLFS:877).

Nghĩa vụ của server:
- `ldc` = bộ đang nằm trên bàn, `[]` khi người tới lượt được dẫn; `pS` / `rmC` / `cs` khớp trạng thái thật của ván.
- `rmT` = phần còn lại của lượt đang chạy theo đồng hồ của bàn, 0 … 20.000. `TienLenFrames.ResumeSnapshot` **kẹp** con số về
  20.000 — thanh client vẽ (`min(rmT / 1000, 20)`) — và chỉ từ chối số âm: đồng hồ của server dài hơn thanh của client (lề
  1.000 ms, lượt đầu thêm 2.500 ms, và phần quãng im lặng cộng vào), nên một lần vào lại ở đầu lượt mang hơn 20.000 là
  chuyện thường, không phải lỗi (vòng soát FC-6). Lõi khung cũng không bao giờ nói với game nhiều hơn đồng hồ game đã xin.
  Đồng hồ lượt **không dừng** trong lúc một người nối lại.
- **Không phát lại `251`** sau `202`: `reconnectLastGame` tự bày `ldc` (hệ cũ phát lại cho client Go88 — §14).
- `lr` có mặt sau **mỗi** `[1,true]` chừng nào người đó còn ghế vào lại được.
- Tải lại trang giữa ván đi qua cảnh danh sách bàn: TVC **chỉ xếp hàng `202` / `200` / `5` / `203`** trong lúc đổi cảnh
  (TVC:395-397); `250` / `251` / `252` / `102` tới trong khe đó rơi vào nhánh không làm gì. S2: khung gửi trong **0,27–0,31 s**
  đầu sau `202` bị bỏ (0,37–0,39 s khi trang chỉ còn 16 khung hình/giây); nối lại tại chỗ thì không có khe. Server giữ im lặng
  **600 ms** sau mỗi `202` trả cho một JoinRoom (lead chốt 2026-10-10); khung `[4]` gỡ ghế cũng đứng sau quãng đó (§3.2); ghế
  tới lượt trong quãng đó thì hạn lượt của nó cộng thêm phần còn lại.
- Sau một lần nối lại giữa vòng, `_isNewTurnRound` còn `true` (đặt ở `initUI`, chỉ `danhBai` xoá — TLFS:505, 1100): nếu lượt
  tới mình chỉ qua các lần bỏ lượt, nút BỎ LƯỢT của mình bị ẩn tới khi có người đánh (TLFS:1256). Lỗi sẵn của client; đồng
  hồ của server lo phần còn lại (§13).

Host chết giữa ván, slot chưa khôi phục xong, câu báo sau sự cố: THIET-KE-P6 §5.8 — S7: cả chuỗi đúng như mong đợi. Client thử
lại đường của slot một lần sau 0,55–2,5 s, rồi 10,0 s một lần; trong lúc chờ **bàn trông như còn sống** (đồng hồ chạy, cú bấm
bị bỏ im lặng); `cmd 100` không `lr` ⇒ bàn trắng 1,2–2,4 s rồi danh sách bàn; câu báo trên đường sảnh đọc được 2,07–2,15 s.
Lead chốt: trên đường của slot chưa quét xong, `LogIn` bị **giữ chờ** (tối đa 20 s) thay vì đóng 1012 ngay — client giữ đúng một
socket chừng nào ping của nó còn được đáp. `lr` trỏ sang slot khác khi đang ở bàn — S5: client tự đóng socket, mở đường của slot
kia, đăng nhập và JoinRoom (hai lần); bàn hiện lại lúc chờ và giữa ván.

---

## 8. Thời gian

```
ô mức cược → 313 → {ri} → [3,"Simms",rid,""] → [3,true,0,rid,""] → 202 (đổi cảnh) → 200 / 203 / 5 …
   khách: SẴN SÀNG → 5 → (dội) 5{uid}          chủ bàn: BẮT ĐẦU → 5
250 {cs×13, tP, lpi} ── hoạt ảnh chia ──▶ lượt(tP): thanh 20 s
   253 {cs} / 254 → 251 {fP, tP} → lượt(tP): thanh 20 s …        (client tự đếm bỏ lượt để biết "vòng mới")
252 {fP, ps} ── màn kết quả tfeg ──▶ WAITING → SẴN SÀNG lại       (ăn trắng: 252 không fP; tự chia rồi tfeg + 2 s)
```

| Đồng hồ | Giá trị | Từ đâu |
|---|---|---|
| Thanh lượt | **20 s**, client tự đếm, chỉ để nhìn: về 0 client **không tự làm gì** | hằng trong mã: TLFS:1256, 1266; GBPV:33, 103-132 |
| Thanh lượt khi nối lại | `min(rmT / 1000, 20)` | TLFS:876-880 |
| Hoạt ảnh chia | lá thứ *i* bắt đầu sau `0,2 + 0,08·i` s, bay `khoảng cách / 700` s; lượt đầu chạy khi lá thứ 13 tới nơi — S2: **1,94–1,97 s** từ lúc `250` được gửi (2,00–2,08 s khi trang chỉ còn 16–25 khung hình/giây) | TLFS:1199-1207; S2 |
| Màn kết quả | `tfeg` ms của `202` | TLFS:671-673, 996 |
| Sau ăn trắng | hoạt ảnh chia của client + `tfeg` + 2 s | TLFS:996, 1237 |
| Hiệu ứng `fP.mX` | 3 s | TLFS:1103-1113 |
| Toast | 0,2 + 2 + 0,3 s; toast mới thay toast đang hiện; **mọi lần đổi cảnh giết nó** | NV:51-92, 144-149; TFS:116-120 |
| Ping / pong | 5 s / 5 s — S2: 5,02–5,05 s giữa hai ping khi tab hiện; **tab ẩn không ping lần nào** | GNRH:70-88; S2 |
| Hỏi lại `300` | 5 s tới khi được trả lời | TLV:256-265 |

Server (THIET-KE-P6 §5.3; `TableClock` và lõi khung ở `Platform.GameHost/Tables/`, P6.4a; cổng ở P6.3a — hai bên nối với nhau ở lát mỏng P6.L): hành động **sau** khi thanh của client cạn — lượt = 20.000 ms + 1.000 ms lề;
lượt đầu sau `250` cộng thêm **2.500 ms** cho hoạt ảnh chia (S2; lead chốt); pha kết quả dài `tfeg` + lề, sau ăn trắng cộng thêm phần
client tự chia và 2 s. Ảnh luật của client ghi "30s" (§13).

**Bàn đang chờ — ai không có mặt thì không giữ bàn lại** (THIET-KE-P6 §5.10; đã cài ở P6.4b, chưa nối vào cổng). Chỉ lúc
bàn chờ; trong ván thì máy đánh hộ và cuối pha kết quả mới xét.

| Tình huống | Sau bao lâu | Client nhận |
|---|---|---|
| Ghế mất socket | 30 s kể từ lúc socket rơi | không gì (không còn socket); người khác: `200 t=2` |
| Ghế im — socket còn, tab ẩn (không ping quá 12 s) | mất dấu sẵn sàng khi server thấy (12–24 s sau ping cuối: cả bàn nhận `202` mới + phát lại `cmd 5`); gỡ ghế 30 s sau đó | `[4,true,0,0,0,"Bạn đã rời bàn vì không hoạt động."]` (câu aa) tới socket còn mở; người khác: `200 t=2` |
| Ghế có mặt, không phải chủ bàn, chưa sẵn sàng trong khi có người khác có mặt | 60 s | `[4,true,0,0,0,"Bạn đã rời bàn vì chưa sẵn sàng."]` (câu m) |
| Chủ bàn có mặt, đã có người sẵn sàng, không bấm BẮT ĐẦU | 15 s (tính lại từ mỗi lần bấm); không tính khi game đang đóng hoặc hệ thống không chia được ván | cả bàn: `203 {uid}` của chủ bàn mới, `202` mới, phát lại `cmd 5` (§5.2) |
| Chủ bàn im | ở lượt server thấy nó im (muộn nhất ~24 s sau ping cuối) | như trên; rồi nó là một ghế im |
| Một người ngồi một mình | 15 phút | `[4,true,0,0,0,"Bàn đã đóng vì chưa có người chơi cùng."]` (câu r) |

---

## 9. Tiền trên dây

Client **không tính đồng nào**: mọi số tiền nó hiện đều đọc từ khung.

### 9.1 Ba con số

| Con số | Ở đâu trên màn hình | Khung | Nguồn |
|---|---|---|---|
| Số dư của tôi (`GameConfigManager.gold`) | sảnh, danh sách bàn; trong bàn không hiện nhưng gác cổng chat (≥ 20.000) | `100.As.gold`, `310.As.gold` | TLFS:574-579, 590-595, 646-648 |
| Tiền ở ghế | nhãn dưới tên từng ghế | `202.ps[].m`, `200.p.m`, `252.*.m` — nhãn **chỉ** đổi ở ba khung này | TLFS:684, 720, 901-902; BGPV:269-275 |
| Thắng / thua ván này | hiệu ứng "+N" / "−N" trong màn kết quả | `252.*.mX` | TLFS:897-904 |

Không có ô phế, không có cờ "thối", không có bảng phân tích từng khoản: mỗi ghế một con số có dấu.

### 9.2 Server gửi số nào (THIET-KE-P6 §5.6–5.7)

- Tiền giữ lúc chia = `LightBombsRules.Prices.MaximumLoss(mức cược, số ghế)` = **100 × mức cược** mỗi ghế
  (`LightBombsRules.MaximumBillInCards`; đã chứng minh cùng tiền chặt — phụ lục B), chuyển từ ví chính sang ví bàn của chính
  người đó; `310` đẩy số khả dụng mới (P4.4).
- `m` ở ghế = ví chính + phần đang giữ ở bàn này ⇒ **không nhảy lúc chia**.
- `252.m` = ví chính sau quyết toán (`balance_after`); `252.mX` = số ròng của ghế trong ván (`net`).
- Phế 2% (`LightBombsRules.DefaultRakeBasisPoints`) trên **tổng các hoá đơn cuối ván** mà người về nhất thu
  (`RoundSettlement.Collected` — không gồm tiền chặt), làm tròn xuống (`Settlement.RakeOf`); `Σ mX` của một ván = −phế. Gốc
  tính phế đó không nằm trên dây; nó đi cùng quyết toán vào sổ (`card_round.collected` — THIET-KE-P6 §5.6).
- Mọi số tiền ≤ 2^53 − 1 (`WireCodec` từ chối số lớn hơn).

### 9.3 Tiền chặt — chủ dự án đã chốt ngày 2026-10-10: "chặt nào tính chặt đó"

Luật (THIET-KE-P6 §5.6; nghiên cứu ở `docs/soat/p6/tien-chat.md` §4.1): một **cú chặt** là một bộ hàng (ba đôi thông, tứ quý,
tứ đôi thông) đánh đè lên một con heo, một đôi heo hoặc một bộ hàng khác; người bị chặt nợ người chặt **giá của thứ bị chặt**.
**Mỗi cú chặt là một hoá đơn riêng**: không khoản nào bị xoá, bị gộp hay được hoàn về sau. Nợ dù ai về nhất; trả trong giao
dịch quyết toán cuối ván; không phế trên tiền chặt. Heo bị heo lớn hơn đè không phải là chặt.

| Thứ bị chặt | Giá (lá) | `251.fP.mX` ở bàn 1.000 |
|---|---|---|
| heo đen (2♠, 2♣) | 3 | 3000 |
| heo đỏ (2♦, 2♥) | 6 | 6000 |
| đôi heo | cộng hai con của nó: 6 / 9 / 12 | 6000 / 9000 / 12000 |
| ba đôi thông | 6 | 6000 |
| tứ quý | 10 | 10000 |
| tứ đôi thông | 10 | 10000 |
| bốn con heo (vừa là tứ quý, vừa là bốn con heo) | 6 + 6 + 3 + 3 + 10 = **28** | 28000 |

Chủ dự án chỉ trả lời luật của chuỗi chặt; **bảng giá** (danh sách "thối" của chính bảng luật) và **"không phế trên tiền
chặt"** là mặc định của lead, chủ dự án chưa phản đối — bảng giá còn đổi được. Một nguyên tắc, không ngoại lệ: **giá chặt
của một thứ = tiền thối của đúng những lá đó nếu còn trên tay** (`CardCountPrices.ChopPriceInCards`; vì thế bốn con heo là 28,
không phải 10 — lead quyết 2026-10-10). Bảng hằng nằm ở luật thuần; hợp đồng chỉ chép.

| Chỗ trên dây | Server gửi |
|---|---|
| `251.fP.mX` | **có ở khung của một cú chặt, và chỉ ở đó**: số nguyên > 0 = giá của thứ bị chặt × mức cược. Ở mọi nước khác không có khoá — có thì client vẽ "−" lên người đánh trước (`lastPlayingUserId`, TLFS:1100-1114) |
| `252.*.mX` | số ròng của ghế trong cả ván = phần cuối ván ± các khoản chặt của nó ⇒ dòng `fP` có thể ≤ 0, một dòng `ps` có thể > 0; `Σ mX` = −phế. **Không đổi hình** |
| `252.*.m` | ví chính sau quyết toán |
| `fP.rfu`, `rfu` cấp trên, `fP.lm`, `sm` (cấp trên và trong dòng) | **không bao giờ gửi** |

- **Lúc chặt không đồng nào chạy**: `mX` của `251` là con số chung cuộc được ghi nhận — không nước nào về sau đổi được nó — và
  được thanh toán trong quyết toán cuối ván; nhãn tiền ở ghế không đổi tới `252`. Ván bị huỷ không trả khoản chặt nào.
- Kiểu khung đã mang đủ từ P6.0b: `TienLenFrames.Played(…, chopAmount)` (mặc định null ⇒ không có khoá; ≤ 0 bị từ chối);
  `TienLenFinisher.Net` / `TienLenSeatResult.Net` nhận mọi dấu. Khung vàng: `A_play_carries_no_chop_amount_until_one_is_
  given` (con số của nó là một con số thật: tứ quý chặt heo đỏ ở bàn 1.000 = 6000), `A_result_row_carries_the_seats_net_of_
  either_sign_…` (đúng ví dụ một chuỗi chặt của `tien-chat.md` §4.4), `No_frame_of_a_round_carries_the_refund_…`.
- Điều client làm được với tiền chặt, không vá: "+N" ở người chặt và "−N" ở người đánh ngay trước đó, cùng một N, 3 s,
  nhãn tiền ở ghế không đổi. Nó **không** hiện được: hoàn lại cho nạn nhân trước (`refundMoney` rỗng), hai số khác nhau cho
  hai bên, phí trên tiền chặt, bảng phân tích — luật đã chốt không cần thứ nào trong đó. Sau một lần nối lại
  `lastPlayingUserId` là null (TLFS:509) ⇒ cú chặt đầu tiên sau đó chỉ hiện "+N".
- Cú chặt **làm hết bài** không có `251`; nó chỉ nằm trong các số ròng của `252`.
- **Luật thuần đã mang các cú chặt** (P6.1b, `main` = `24f07b3`): `MoveResult.Chop` khác null **chỉ** ở nước là một cú chặt —
  kể cả nước kết ván — và `Chop.PriceInCards × mức cược` là đúng con số của `251.fP.mX`; phép thử lắp `TableGameFitTests` đã
  chơi một cú chặt qua mối nối game: `mX` ở `251` của cú chặt và ở không khung nào khác. Lớp game thật (P6.5a) chưa viết.
  Những gì đi theo, ngoài hợp đồng dây: phụ lục B.

---

## 10. Luật đã chốt, và chỗ client khác luật

Luật nằm ở `Games.TienLen` (P6.1, đã gộp) theo ảnh luật của client (`base-tableview/data/sprites/luatchoi/lc_tlmn.png`,
bản chép ở [TS §10.3]) và quyết định của chủ dự án 2026-10-09 / 2026-10-10 (THIET-KE-P6 §12).

| Luật | Giá trị | Mã |
|---|---|---|
| Thể thức | "đếm lá": ván xong ngay khi một người hết bài; người còn bài trả theo bài còn lại; **tiền chặt** cộng thêm, ghế trả ghế (§9.3) | `Round.cs`; `CardCountSettlement.Settle` |
| Người đi đầu | ngẫu nhiên mỗi ván; chiều đánh = số ghế tăng dần | `Deal.cs` (`Shuffle`) |
| Giá | mỗi lá 1 lần cược; heo đỏ 6, heo đen 3; thối ba đôi thông 6, tứ quý 10, tứ đôi thông 10; cóng 26; ăn trắng 26 mỗi người; bị đút 3♠ gấp đôi số lá; **giá chặt = tiền thối của đúng những lá đó** | `LightBombsRules.CardsPerHeld…`, `NeverPlayedCards`, `InstantWinCards`, `ChopPriceInCards` |
| Một ghế **nợ** nhiều nhất (hoá đơn cuối ván + nợ chặt) | 100 lá — ghế chưa đánh lá nào; ghế đã bị chặt: 66; ghế về nhất: 48 | `LightBombsRules.MaximumBillInCards`; `MaximumLossTests` |
| Phế | 2% tổng các hoá đơn cuối ván người về nhất thu (không gồm tiền chặt), làm tròn xuống | `LightBombsRules.DefaultRakeBasisPoints`, `RakeOf` |
| Ăn trắng | ván khởi đầu của bàn: tứ quý 3, ba đôi thông có 3♠; ván khác: tứ quý heo, sáu đôi thông, năm đôi thông, sáu đôi, sảnh rồng, đồng chất | `InstantWin.cs:52-66` |
| Hết giờ | bỏ lượt; đang dẫn thì đánh lá nhỏ nhất | `Round.TimeoutMove` (`Round.cs:348`) |
| Bàn | 2 hoặc 4 ghế; bàn 4 ghế chơi được từ 2 người; 15 mức cược; muốn ngồi cần 100 × mức cược | THIET-KE-P6 §12 (câu 8, G8) |
| Mười bốn mặc định G1–G14 | đã nhận cả gói (câu 4) | THIET-KE-P6 §12 |

Client khác luật ở đâu — máy đối chiếu `tools/tlmn-diff` (P6.1), lớp X1–X3; xem §13.

---

## 11. Chat và "Báo quây"

**`102`** — `client: [5,"Simms",rid,{"cmd":102,"mgs":"…"}]` · `server: [5,{"cmd":102,"uid":"1002","mgs":"emo_7"}]`. Khung
vàng: `TableFramesTests.A_new_owner_…` (`TableFrames.Chat`).

- Client gửi (GPM:257-264) từ: câu nhanh hoặc biểu cảm (`mgs` = chữ của nhãn, hoặc tên nút `emo_N`); ô nhập — ở sự kiện
  `editingDidEnded` của ô (prefab `tlmn/data/prefab_tlmn.prefab` #491 → #2311 `onEndChat`), tức Enter **hoặc mất tiêu
  điểm**, với bất cứ gì đang có trong ô, **kể cả chuỗi rỗng** (CUCP:81-90). Ô dài tối đa 150 ký tự (`_maxLength` của #491).
- Client tự chặn: `gold < 20.000` ⇒ toast "Số dư của bạn phải trên 20.000 để có thể chat", không gửi (TLFS:646-648); nút
  chat chỉ mở ở bàn 2 ghế hoặc khi ghế mình đã lộ danh tính, không thì "Không chat trong bàn ẩn danh!" (TLFS:236-239).
- Client nhận (TLFS:560-564, 546-549): **bỏ qua** trừ khi `Mu == 2` hoặc ghế mình đã lộ danh tính; trong `mgs`, `"e_"` đầu
  tiên bị đổi thành `"emo_"`; bong bóng 5 s ở ghế người gửi; `emo_1` … `emo_16` chạy biểu cảm; có từ nào dài hơn 10 ký tự
  thì cả câu thành "Không được chat quá dài!" (BC:94-103). **Người gửi chỉ thấy tin của mình nếu server dội lại.**
- Server (THIET-KE-P6 §5.13; **đã cài ở P6.4b**, `TableChatAndReportTests`): `mgs` phải là chuỗi; cắt ở 150 ký tự (theo
  ký tự Unicode, không cắt đôi một ký tự); rồi luật một dòng của nền tảng (của chat Tài Xỉu): tab thành khoảng trắng,
  và dòng bị **bỏ lặng lẽ** nếu rỗng / toàn khoảng trắng / toàn ký tự vô hình, có xuống dòng hay ký tự điều khiển, có quá
  ba dấu chồng liên tiếp, hoặc có ký tự đảo chiều chữ. Dòng qua được thì phát cho **mọi socket đang gắn của bàn, kể cả
  người gửi và ghế chỉ ngồi xem**, ở bàn chờ, trong ván và trong pha kết quả; ghế ngồi xem cũng gửi được. 3 tin liền rồi
  1 tin / 2 s mỗi người, vượt thì bỏ (không câu trả lời). Chưa lọc từ (P8). Không lưu.

**`106`** — `client: [5,"Simms",rid,{"cmd":106}]` · `server: [5,{"cmd":106,"mgs":"…"}]`. Khung vàng như trên
(`TableFrames.ReportAnswer`).

- Client gửi sau một hộp xác nhận mà **nó tự dựng câu**: "Báo quây sẽ tạm không thu tiền. Bạn sẽ được tặng tối thiểu là
  {1×b}đ cho đến {10×b}đ nếu thông tin chính xác." (COP:65-71, 85-92; GPM:337-343). Nút bị ẩn ở bàn 2 ghế (TLFS:1370).
- Client nhận: có `mgs` ⇒ popup `mgs`; không `mgs` ⇒ không gì xảy ra (TLFS:793-798).
- Server (**đã cài ở P6.4b**): luôn trả câu s (§12) ngay, **lần nào cũng trả**, cho riêng người gửi; ghi nhận một dòng
  (`TableReport` của `TableStoreContract.cs`: bàn, ván đang chơi nếu có, người báo, ai ngồi ghế nào) nhiều nhất **một lần
  / 60 s mỗi ghế** — báo lại trong quãng đó vẫn nhận câu s, không ghi. Server nhận `106` ở mọi cỡ bàn.
  Lời hứa thưởng trong câu của client không có thật ⇒ vá client 6.2 (câu 7 đã duyệt).

---

## 12. Câu chữ

`[5,{"cmd":1,"mgs":"…"}]` — khung vàng `TableFramesTests.A_new_owner_…` (`TableFrames.Error`). Toast ở cả ba cảnh: bàn
(TLFS:790-792), danh sách bàn (TVC:445 — gỡ cả màn che), sảnh (LVC:2131-2143 — gỡ cả màn che). **`mgs` phải có và là chuỗi**:
thiếu ⇒ TypeError ở `.length` ở cả ba; chuỗi rỗng ⇒ không hiện gì. `cmd 7` (`{message, t: 3}`) **không dùng**: ở sảnh, nút
của popup đó đăng xuất người chơi (LVC:2145-2157; ở bàn: TLFS:582-587).

Câu chữ do chủ dự án duyệt (THIET-KE-P6 §12, phụ lục) — chép nguyên, sửa ở đó trước:

| Mã | Khi nào | Khung | Câu chữ |
|---|---|---|---|
| a | bấm ô / vào bàn mà thiếu tiền | `313.mgs`, `[3,false]` | "Bạn cần tối thiểu {100 × mức cược} để vào bàn mức cược {mức cược}." |
| b | game đang đóng | `313.mgs`, `[3,false]`, `cmd 1` | "Game đang tạm dừng để bảo trì. Vui lòng quay lại sau." |
| c | mức cược hoặc cỡ bàn chưa mở | `313.mgs` | "Mức cược này chưa mở." |
| d | hệ thống bận, thao tác quá nhanh, một lệnh làm máy chủ lỗi | `313.mgs`, `[3,false]`, `cmd 1` | "Hệ thống đang bận, vui lòng thử lại." |
| e | đang có ghế ở bàn khác | `[3,false]` | "Bạn đang ngồi ở một bàn khác." |
| f | tạo bàn có mật khẩu | `308.mgs` | "Bàn có mật khẩu chưa được hỗ trợ." |
| g | chủ bàn bắt đầu khi chưa ai sẵn sàng | `cmd 1` | "Chưa có người chơi nào sẵn sàng." |
| h | đánh khi chưa tới lượt | `cmd 1` | "Chưa tới lượt của bạn." |
| i | bài đánh sai luật, không chặn được, thân lệnh sai | `cmd 1` | "Bài đánh không hợp lệ!" — đúng câu client tự dùng (TLFS:461-463) |
| j | bỏ lượt khi đang được đánh tuỳ ý | `cmd 1` | "Bạn đang được đánh trước, hãy ra bài." |
| **k** | bấm rời giữa ván | `[4,false]` | **"Bạn không thể rời phòng khi đang chơi"** — bất di bất dịch (§3.2) |
| l | không đủ tiền cho ván sau | `[4,true]` | "Số dư không đủ cho ván tiếp theo ở mức cược này." |
| m | chưa sẵn sàng quá lâu | `[4,true]` | "Bạn đã rời bàn vì chưa sẵn sàng." |
| n | cả ván không thao tác | `[4,true]` | "Bạn đã rời bàn vì không thao tác trong ván vừa rồi." |
| o | bàn đóng khi nâng cấp | `[4,true]` | "Máy chủ vừa được nâng cấp. Mời bạn chọn bàn để chơi tiếp." |
| p | ván bị huỷ do sự cố — **chỉ** sau khi giao dịch hoàn đã `COMMIT` | `[4,true]`, thông báo | "Ván vừa rồi đã bị huỷ do sự cố máy chủ. Tiền của bạn đã được hoàn lại đầy đủ." |
| q | ván bị huỷ vì quá hạn nâng cấp | `[4,true]`, thông báo | "Ván đã bị huỷ để nâng cấp máy chủ. Tiền của bạn đã được hoàn lại đầy đủ." |
| r | ngồi một mình quá lâu | `[4,true]` | "Bàn đã đóng vì chưa có người chơi cùng." |
| s | trả lời "Báo quây" | `106.mgs` | "Cảm ơn bạn. Thông tin đã được ghi nhận để kiểm tra." |
| t | bàn đóng do sự cố mà ván vừa rồi **đã quyết toán** — chỉ tới ghế của ván đó | `[4,true]`, thông báo | "Bàn đã đóng do sự cố máy chủ. Kết quả ván vừa rồi đã được ghi nhận. Mời bạn chọn bàn khác." |
| u | ván bị cách ly, hoặc **còn ngờ** (máy chủ không biết chắc ván đã quyết toán hay chưa) — chỉ tới ghế của ván đó. **(sửa ở P6.4b: thêm "(nếu còn)" — câu đúng dù ván kết thúc đường nào; không bao giờ có chữ "hoàn")** | `[4,true]`, thông báo | "Ván vừa rồi đang được kiểm tra. Khoản tiền giữ của ván (nếu còn) sẽ được xử lý sau khi kiểm tra xong." |
| v | tài khoản có khoản tiền bàn mà không ván nào của một bàn đang mở giữ — thường là một ván còn ngờ đang chờ được gỡ. **(sửa ở P6.4b)** | `313.mgs`, `[3,false]` | "Tài khoản của bạn có một khoản tiền bàn đang được xử lý. Vui lòng thử lại sau ít phút; nếu vẫn chưa vào được bàn, hãy liên hệ hỗ trợ." |
| w | vào lại một bàn đã không còn | — (không gửi được bằng `[3,false]`: §3.1; chỉ còn là thông báo) | "Bàn đã đóng." |
| x | người vận hành đóng bàn | `[4,true]`, thông báo | "Bàn đã được đóng để bảo trì. Tiền của bạn đã được hoàn lại đầy đủ." (không có ván đang dở, hoặc ghế chỉ ngồi xem: bỏ câu thứ hai) |
| y | **(mới)** bàn đóng do sự cố khi không có ván nào, hoặc tới ghế chỉ ngồi xem ván | `[4,true]` | "Bàn đã đóng do sự cố máy chủ. Mời bạn chọn bàn khác." |
| z | **(mới; viết lại 2026-10-10, FM2-1)** ván đã giữ tiền mà chưa chia thì bị huỷ vì một ghế mất kết nối — **chỉ** sau khi giao dịch hoàn đã `COMMIT`. Bàn sống tiếp và câu được đọc ở lần vào **sảnh** kế, sau những ván đã chơi thật: nó phải đúng bất kể đọc lúc nào | thông báo (bàn không đóng: không có `[4]`) | "Một ván trước đó chưa kịp chia bài đã được huỷ vì có người chơi mất kết nối. Khoản tiền giữ cho ván đó đã được hoàn lại đầy đủ." |
| aa | **(mới ở P6.4b)** ghế im (socket còn gắn, tab ẩn) ở bàn đang chờ, 30 s sau khi server thấy nó im | `[4,true]` | "Bạn đã rời bàn vì không hoạt động." |
| — | **(không lời, có chủ ý)** ghế mất socket 30 s ở bàn đang chờ | — (không khung, không thông báo) | — |

"Thông báo" = dòng chờ đọc, giao bằng `cmd 1` ở lần đăng nhập đường **sảnh** kế tiếp, hoặc bằng `mgs` của lần bấm ô đầu
tiên (THIET-KE-P6 §5.8) — không bao giờ trên đường của slot: `cmd 1` tới cảnh bàn ngay trước một lần đổi cảnh bị giết
(TFS:116-120; S7 đối chứng: ở đó nó chỉ đọc được 0,40–0,98 s, trên bàn trắng). Người còn socket lúc bàn đóng nhận **cả** khung
`[4,true,…,<câu>]` **lẫn** thông báo đó ⇒ có thể đọc cùng một câu hai lần, mỗi lần 2,07–2,15 s ở danh sách bàn (S7, S8).

Câu sẵn của client (không qua dây): "Bạn chưa chọn bài để đánh!" (TLFS:465), "Bài đánh không hợp lệ!" (TLFS:461-463), "Bạn
sẽ rời phòng khi kết thúc ván." / "Bạn sẽ ở lại chơi." (COP:113-122), "Có người chơi chưa sẵn sàng, bạn có muốn chơi
không?" (TLFS:248), "Không có người ở sảnh chờ!" (CUIP:87), "Không tìm thấy phòng thích hợp!" (TVC:440), "Bạn không đủ
tiền để tạo bàn!" (TLV:226).

---

## 13. Lỗi sẵn của client — ghi lại, không sửa

- **Nút ĐÁNH BÀI không so hạng của lá đơn** (TLFS:447-466): từ 2 lá trở lên nó kiểm hình dạng và kiểm chặt được; với **1
  lá** nó chỉ đòi bàn trống hoặc bàn đang có đúng 1 lá. Client thật vì thế gửi được nước sai luật ⇒ server xét mọi nước và
  trả câu i. Lớp X1 của máy đối chiếu.
- **Đôi thông bằng hạng**: client không gửi được nước thắng nhờ lá cao nhất của đôi trên cùng, và khi đó là nước duy nhất
  thì ẩn nút ĐÁNH; nó còn giữ nút ĐÁNH cho "tứ đôi thông" Q-Q-K-K-A-A-2-2 mà chính nó không gửi được [TS §9.5, D2–D3]. Lớp
  X2–X3.
- **`254` không được kiểm gì**: nó đi bất cứ khi nào nút BỎ LƯỢT đang hiện — kể cả khi client và server lệch nhau về "vòng
  mới" ⇒ server trả câu j.
- **Nối lại giữa vòng** ẩn nút BỎ LƯỢT của mình tới khi có người đánh (§7).
- **Ghế ngồi xem** xoá bàn ở mỗi lần bỏ lượt và không thấy lá nào; sau một `252` ăn trắng nó không chạy màn kết quả và
  không hiện gì của ván đó — không số tiền, không băng-rôn (`startGame` với `cs` rỗng không bao giờ gọi `finishPhatBai`,
  TLFS:1184-1207, 786-789; S3). Nút SẴN SÀNG của nó thì chưa từng tắt: nó hiện suốt ván.
- **Ảnh luật ghi "30s"** mỗi lượt và "máy sẽ tự động Bỏ lượt"; thanh đồng hồ trong mã là 20 s. Ảnh luật ghi cóng "2 lần
  tiền cược" ở phần định nghĩa và "26 lá" ở bảng tiền [TS §10.3]. Vá client 6.3 nếu chủ dự án muốn (câu 10).
- **Bảy trong mười một mã `whR` không có băng-rôn** (§6.7).
- **`cmd 304`** luôn kèm bốn uuid lạ (GPM:500-503).
- **Màn bàn không về sảnh khi bị đăng xuất** (`BaseFullScreenGameView.onLoggedOut` rỗng, BFS:189-191) ⇒ vá client 6.0 đã
  giao cho P6 (`docs/VA-CLIENT.md`).

---

## 14. Đừng nhầm với hệ cũ / Go88

Bảng đầy đủ ở THIET-KE-P6 §3.2. Những điểm ai mang thói quen hệ cũ sang là hỏng im lặng:

| Khung | Hệ cũ / Go88 | Client này đòi |
|---|---|---|
| Trả lời JoinRoom | chỉ số 3 luôn `−1` | chỉ số 3 = **số phòng thật** (§3.1) |
| Trả lời LeaveRoom | luôn nhận | bản từ chối với **đúng** câu k; 6 phần tử, chỉ số 5 là chuỗi (§3.2) |
| `202` | `gS` 4 = đang chơi; `re` là boolean; không `ldc`, không `tfeg` | `gS` 3; `re == 1`; **`ldc` và `tfeg` bắt buộc** (§4) |
| `pS` trong `202` | 1 trong ván · 2 đã bỏ lượt; người tới lượt suy từ `251` phát lại | **`pS == 3` = người tới lượt** (§4.2) |
| Sau `202` lúc nối lại | phát lại một `251` | không phát gì (§7) |
| `252` | một hình, không `fP`, có thứ hạng | kết ván thường **phải có `fP`**; không `fP` = ăn trắng (§6.6) |
| Chuyển chủ bàn | không bao giờ gửi `203` | `203` + `202` + `cmd 5` phát lại (§5.2) |
| `lr` | `{rid,pwd,gid}` | `{rid,sid,gid}` — **`sid` bắt buộc** (§2.5) |
| `313` | không có handler | đường vào bàn duy nhất của ô mức cược (§2.1) |
| `251.fP` của Go88 | `puid`, `lm` cho người bị chặt | client này không có `puid`; `lm` đọc mà không dùng (§6.3) |

---

## 15. Phép thử và những điều còn chưa biết

Hợp đồng dựa vào các phép thử sau của P6.0a (THIET-KE-P6 §9) và phép thứ mười một, S11, thêm sau vòng soát thứ nhất của lõi
khung. **Mười phép thử client đã chạy ngày 2026-10-10**, mỗi phép ở cả
hai bộ mã, không khác biệt nào giữa hai bộ mã; chi tiết, số đo, đối chứng và giới hạn: `docs/soat/p6/phep-thu-client.md`; chạy
lại: `node e2e/probes/run.mjs`.

| # | Hỏi client điều gì | Hợp đồng dựa vào ở | Kết quả |
|---|---|---|---|
| S1 | chuỗi `203 → 202 → cmd 5` đưa mọi nút về đúng trạng thái (ghế vừa gắn lại; ghế vẫn gắn nguyên) | §5.2, §5.3 | **đạt ở năm ca; khác ở một ca**: chủ bàn cũ còn ngồi vẫn thấy BẮT ĐẦU (§5.2) ⇒ vá client 6.4. Thêm: không khung nào tắt biểu tượng sẵn sàng của một ghế (§5.3 điểm 5) |
| S2 | khe đổi cảnh danh sách bàn → bàn; hoạt ảnh chia tới lúc thanh lượt đầu chạy; nhịp ping khi tab hiện / ẩn | §7 (quãng im lặng), §8 (lề lượt đầu) | khe 0,27–0,31 s ⇒ im lặng **600 ms**; chia 1,94–2,08 s ⇒ lề lượt đầu **2.500 ms**; ping 5,02–5,05 s khi tab hiện, tab ẩn không ping |
| S3 | ngồi xem bằng `202 gS:3`; `202` cho người xem sau ván thường và sau ăn trắng | §4.3, §13 | **đạt**; nút SẴN SÀNG của người xem hiện suốt ván ⇒ `cmd 5` giữa ván được nhận (§5.3 điểm 6); "Bỏ" hiện 0,75 s; ăn trắng thì người xem không thấy gì |
| S4 | `[4,true,0,0,0,<câu>]` ở cuối pha kết quả: client rời, câu hiện ở danh sách bàn ≥ 2 s | §3.2 | **đạt**: đọc được 2,07–2,12 s, sau ván thường và sau ăn trắng |
| S5 | `cmd 100` mang `lr` trỏ slot khác tới giữa bàn | §7 (việc sau) | **đạt**, lúc chờ và giữa ván |
| S7 | host bị giết giữa ván: bị đóng 1012 trước `[1,true]` thì thử lại theo nhịp nào; `cmd 100` không `lr` ⇒ về danh sách bàn; thông báo `cmd 1` có đọc được ≥ 2 s không | §7, §12 | **đạt**: thử lại 0,55–2,5 s rồi 10,0 s; câu đọc được 2,07–2,15 s. Lead chọn giữ `LogIn` chờ (tối đa 20 s) |
| S8 | `[4,true,…]` không ai xin tới giữa ván; cùng khung đó tới khi client đã ở danh sách bàn | §3.2, §12 | **đạt** (ở danh sách bàn: ném ra sảnh chính, mất câu chữ); khung thứ hai bị nuốt; socket slot còn mở 1,5–2,6 s sau khung |
| S9 | `reason 3` rồi một `202` hoặc một lần nối lại trong pha kết quả | §3.2 | **khác một chi tiết**: `202` chỉ hoãn việc rời, nối lại mới huỷ; rời theo cờ không gửi LeaveRoom. "Không bao giờ `reason 3`" giữ nguyên |
| S10 | tab thứ hai khi đang ngồi: nó tự vào bàn; một lệnh từ tab đầu bị đóng socket ⇒ nó giành lại ghế | §3.3 | **đạt**, không vòng giành qua lại; tab được quay lại tự hành động |
| S11 | cú BẮT ĐẦU bị từ chối: chỉ `cmd 1` thì chủ bàn còn nút nào không; `cmd 1` rồi các `cmd 5` phát lại có đưa nút trở lại không; chủ bàn bật "Tự Động Sẵn Sàng" ở tab ẩn có tự gửi `cmd 5` không | §5.3 (2) | **đạt cả sáu ca**: chỉ `cmd 1` ⇒ không ai còn nút nào (đối chứng); thêm `cmd 5` ⇒ BẮT ĐẦU hiện lại sau 73–85 ms; chủ bàn không bao giờ tự gửi `cmd 5` |

(S6 là phép thử Caddy, không thuộc hợp đồng dây: của lead, trên staging, chưa chạy.)

**[CHƯA BIẾT]** — không xác định được từ mã client, không có bản bắt gói Sunwin nào; server này tự định nghĩa và ghim:

| Điều | Server này chọn |
|---|---|
| Giá trị `gS` ngoài "3 hoặc 4 = đang có ván" và "> 1 = lộ danh tính" | 1 và 3 (§4.1) |
| Giá trị `pS` ngoài 1 / 2 ở `251` và 2 / 3 ở `202` | 0 và 1 ở `202` (§4.2) |
| Khác biệt `lr` và `lg` | chỉ dùng `lr` (§2.5) |
| Chỉ số không được đọc: `[3]` chỉ số 2; `[4]` chỉ số 2, 3; `reason` khác 3 | 0 (§3) |
| `inc` của dòng `300`; `iJ` của `308`; `aid` ngoài "luôn là 1" | `inc` 0; bỏ qua `iJ`; `aid` 1 (§2) |
| Server gốc trả tiền chặt thế nào (`mX`, `lm`, `rfu`, `sm`) | chỉ `fP.mX` ở khung của cú chặt, và số ròng ở `252` (§9.3; chủ dự án chốt luật 2026-10-10) |
| Người hết bài có lặp lại trong `252.ps` không | không lặp (§6.6) |
| `tfeg` gốc | 5.000 (L6) |

---

## Phụ lục A — chỗ thiết kế và mã client / mã luật lệch nhau (client thắng trong hợp đồng này)

Bảng dưới là **biên bản**, giữ nguyên như lúc lập (P6.0b). Về sau: lead phán quyết ngày 2026-10-10 — mục 3, 4, 9 như hợp đồng
viết; mục 5, 6, 7, 8 như đã viết; mục 2 chờ S3, và S3 đã đạt (người xem thấy đồng hồ và kết quả, "Bỏ" hiện 0,75 s — §4.3); mục 1:
chủ dự án đã chốt tiền chặt, `fP.mX` được gửi ở cú chặt (§9.3). Bản thiết kế đã được sửa tại chỗ theo cả chín mục.

| # | THIET-KE-P6 | Mã nói gì | Hợp đồng viết |
|---|---|---|---|
| 1 | §5.14 dòng `251`, §5.6: "không bao giờ có `mX`" | client đọc `fP.mX` (TLFS:758, 1100-1114); chủ dự án chưa quyết tiền chặt và lead chỉ dẫn (2026-10-10) để hình dạng sẵn | `fP.mX` là ô tuỳ chọn, hôm nay không gửi (§9.3) |
| 2 | §5.10 "ghế ngồi xem … thấy đồng hồ, chữ 'Bỏ', kết quả" | với người xem, số đối thủ còn bài là 0 nên **mỗi** lần bỏ lượt gọi `doNewTurn()`, nó ẩn ngay chữ "Bỏ" của mọi ghế (TLFS:1013-1032) | không khẳng định người xem thấy "Bỏ": [PHÉP THỬ S3] (§4.3, §13) |
| 3 | §5.10 "Chủ bàn rời, **vắng (mất socket)**, hay ngồi im quá hạn ⇒ quyền sang ghế có mặt kế tiếp. Mỗi lần đổi: `203`, rồi một `202` mới" — không nói pha | `202` không `re` tới một ghế đang được chia dọn tay bài của nó (`prepareNewGame`, TLFS:1470-1477) và đặt trạng thái `VIEWING` (TLFS:668-669) | **không đổi chủ bàn giữa ván**: `203` chỉ được gửi khi bàn đang chờ (§4.3, §5.2). Chủ bàn vắng giữa ván thì quyền chuyển ở cuối pha kết quả — cần lead xác nhận |
| 4 | §5.2 "`Reserve` / `Confirm` / `Leave` nhận trả lời 'bận'" | mọi `[4,false,…]` khác câu k làm client **rời** (TLFS:540) trong khi ghế còn | LeaveRoom không phục vụ được ⇒ đóng socket 1012, không trả `[4,false,"bận"]` (§3.2) — cần lead xác nhận |
| 5 | §5.1 `ITableRound.Parameters` (đọc từ ván) so với §5.6 "chèn `parameters` trong giao dịch giữ" + "giữ trước, xáo sau" | ván chỉ tồn tại sau khi chia, mà chia chỉ được làm sau khi giữ đã `COMMIT` | mối nối game có `ITableGame.ParametersOf(DealRequest)` — tính trước khi chia, không rút ngẫu nhiên nào (`TableGame.cs`) |
| 6 | §5.1 `DealRequest(Seats: int[])` | khung của game phải mang `uid` (`250.tP`, `lpi`, `251.fP.uid`) | `DealRequest.Seats` là (ghế, người chơi) (`TableGame.cs`) |
| 7 | §5.6 "`252`, dựng từ các dòng `card_round_seat` đọc lại sau `COMMIT`" so với §5.1 "`RoundStep.Tell` — mọi điều một ván nói" | `252` cần cả bài (của game) lẫn `m` (của quyết toán) | `RoundEnd.Result.Tell(các dòng đã quyết toán)` dựng `252` sau `COMMIT`; `Tell` của bước kết ván rỗng (`TableGame.cs`) |
| 8 | §5.5, §5.16 bảng `game.card_game.accepting` của riêng khung | lead (2026-10-10): cờ "không chia ván mới" là MỘT cơ chế cho mọi game — `game.game_switch` (đã có trên `main`: migration V012) | lần giữ kiểm `game.game_switch` trong giao dịch của nó; "game đang đóng" là một kết cục của lần giữ (`HoldRefusal.GameClosed`, `TableStoreContract.cs`); `card_game` không còn gì |
| 9 | §5.9 "`rid` thật … có dòng ghế mà không có ghế trong bộ nhớ ⇒ rác: kết thúc dòng rồi `[3,false,0,0,"Bàn đã đóng."]`" — cùng mục đó viết "trong bàn, một lời từ chối là bàn trắng mãi" | trang gửi JoinRoom với số phòng thật có thể đang ở cảnh bàn (nối lại tại chỗ; ghế vừa bị gỡ giữa `cmd 100` và JoinRoom), nơi `[3,…]` không được đọc (BFS:158-160) | số phòng thật không bao giờ nhận `[3,false]`: không nhận được thì đóng socket 1012 (§3.1; `RoomJoin.Close` ở `RoomGateway.cs`). Câu w không còn đường `[3,false]` — cần lead xác nhận |

## Phụ lục B — tiền chặt: luật đã chốt, và những gì đi theo nó

Chủ dự án chốt ngày 2026-10-10: **"chặt nào tính chặt đó"** (§9.3; THIET-KE-P6 §5.6). Hai phương án không được chọn —
"chặt chồng" và "không có tiền chặt" — chỉ còn là ghi chép ở `docs/soat/p6/tien-chat.md` §4.2–§4.3.

**Đã đóng từ trước và không đổi:** hình dạng `251` và `252` (§9.3); `SeatResult.Net` theo từng ghế ở mối nối game
(`TableGame.cs`) và `SeatSettlement.Net` ở kho (`TableStoreContract.cs`) — "mỗi ghế một số ròng mang dấu", không phải "người
thua trả người thắng"; mức giữ 100 × mức cược; mọi khung vàng. **Một điểm của mối nối ĐÃ đổi vì tiền chặt** (sửa đổi 2, điểm
8 — lead, 2026-10-10): kết ván phải **nói gốc tính phế** của nó (`RoundEnd.Collected`, `SettleRequest.Collected`), và phanh
quyết toán thêm `0 ≤ gốc ≤ (số ghế − 1) × tiền giữ`, `phế ≤ ⌊gốc × mức phế / 10.000⌋` — vì với tiền chặt, ghế về nhất có thể
âm (ván hợp lệ −24.160 / +24.000 / +17.000 / −17.000, phế 160 trên gốc 8.000), nên không ai suy được gốc từ số ròng.

**Đi theo quyết định, ngoài hợp đồng dây:**
- luật thuần — **ĐÃ LÀM** (P6.1b, `main` = `24f07b3`; vòng soát `docs/soat/p6/rc1-chop.md`): ván nhớ danh sách các cú chặt
  (`RoundState.Chops`, `RoundOutcome.Chops`; `MoveResult.Chop` ở nước là cú chặt); kết ván trả kết quả theo từng ghế
  (`SeatSettlement`: nợ, nhận, phế, số ròng) với **mười hai** lý do — thêm `ChopPaid`, `ChopReceived`, `Collected`; bảng giá
  là một bảng hằng ở một chỗ, dùng chung cho "thối" và "chặt"; và **phép chứng minh vét cạn** cho "mọi thứ một ghế nợ ≤ 100
  lần cược": trên 12.737.207 hình dạng tay bài, ghế đã bị chặt nợ nhiều nhất 72 theo cận và **66** trong thực tế (một ván
  chơi thật đạt tới), ghế về nhất nhiều nhất **48** (một ván bốn ghế chơi thật đạt đúng 48 — đã ghim, P6.1c), ghế chưa đánh lá
  nào **100**; phanh "một ghế nợ quá mức tối đa" nằm ngay trong kiểu `SeatSettlement` (không dựng được); gốc
  tính phế không đổi (chỉ các hoá đơn cuối ván);
- lớp game của TLMN (P6.5a): gắn `chopAmount` = giá × mức cược vào `251` của cú chặt; số ròng của ghế gồm cả chặt;
- biên bản ván và phép đối soát chơi lại; module luật tiền độc lập của e2e; mô hình tiền của bộ sinh tải; trang trợ giúp;
  một vòng soát đường tiền.
