# Hợp đồng dây — khung bàn chơi chung đời B (Go88, Hitclub)

Ngày: 2026-12-14 · Trạng thái: BẢN ĐẦU, chờ lead cổng duyệt cùng thiết kế `THIET-KE-BAN-CHOI.md` — thứ backend phải phục vụ để
client đời B đi từ sảnh một game bài vào bàn, chơi, rời bàn, và vào lại giữa ván. Phần chung cho MỌI game bài đời B (làn "Bàn game
bài" và làn "Game bài 2 + nhà cái" cùng dựa vào); phần riêng của Sâm (gid 2), Tiến Lên Đếm Lá (gid 1) và Tiến Lên Miền Nam (gid 11)
ở mục 9.

Mục lục: 1 Vận chuyển · 2 Đường vào bàn · 3 Trong bàn · 4 Vào lại giữa ván · 5 Một socket, không `sid` · 6 gid · 7 So với Sunwin ·
8 Hitclub khác gì · 9 Phần riêng Sâm, Đếm Lá, Miền Nam · 10 Câu hỏi mở

**Nguồn:** mã client Go88 `H:\out\go88_moi_PROJECT` (HEAD `e50fabe2a`) và Hitclub `H:\out\hitclub_PROJECT` (HEAD `a2227eca9`), gốc
`assets/`. Dòng dẫn là của Go88; Hitclub theo bảng độ lệch ở cuối mục này. Phía ta: `backend/src/` của main `88fdc610`. Ký hiệu như
`HOP-DONG-DANG-NHAP.md`:
- **[TỰ ĐỌC]** — người lập đã mở dòng đó ngày 2026-12-14;
- **[AGENT]** — lượt trinh sát chỉ-đọc cùng ngày đọc và dẫn dòng (bốn lượt: khung chung, Hitclub ↔ Go88, Sâm, Tiến Lên);
- **[SUY]** — rút từ hai loại trên, chưa kiểm.

Viết tắt (dưới `assets/scripts/`, trừ ba bundle game):

| Viết tắt | Tệp | Viết tắt | Tệp |
|---|---|---|---|
| WHB | `T642/WSHandlerBase.ts` | GC | `T606/GameController.ts` |
| WCH | `T642/WSCardGameHandle.ts` | GBC | `T605/GameBaseController.ts` |
| CGR | `T642/CardGameCommonRequest.ts` | PV | `T608/PlayerView.ts` |
| MCH | `T642/MessageCardGameHandler.ts` | CGTC | `T071/CardGameTableController.ts` |
| GPM | `T606/GamePlayManager.ts` | RC | `T638/RoomController.ts` |
| MGVM | `T606/MainGameViewModel.ts` | TLR | `T638/TableListRoomChongQuayNew.ts` |
| BS | `T070/BaseScene.ts` | TCF | `T638/TableCellRoomFull.ts` |
| GCM | `T606/GameConfigManager.ts` | TBV | `T631/TaoBanViewController.ts` |
| RMH | `T063/RoomMessageHandler.ts` | PJR | `T631/PopupJoinRoom.ts` |
| CPM | `T641/CommonPrefabsManager.ts` | PPT | `T624/PopupPasswordTable.ts` |
| SLC | `subgames/samlocremake/scripts/T670/SamLocRemakeController.ts` | SLS | `…/T670/SamLocRemakeScene.ts` |
| TLDL | `subgames/tldl/scripts/T736/TLDLController.ts` | TLDLS | `subgames/tldl/scripts/T736/TLDLScene.ts` |
| TLMN | `subgames/tlmnremake/scripts/T738/TLMNRemakeController.ts` | TLMNS | `…/T738/TLMNRemakeScene.ts` |

**Hitclub:** thư mục từ `T625` trở lên mang số lớn hơn 1 (`T642/` → `T643/`, `T638/` → `T639/`, `T631/` → `T632/`, `T641/` → `T642/`;
bundle: `T668`–`T670` → `T669`–`T671`, `T735`–`T736` → `T736`–`T737`, `T736`–`T738` → `T737`–`T739`). Sau khi bỏ số thư mục, 30 trên 31 tệp của ba bundle và các tệp WHB, CGR,
RMH, MGVM, GBC, PV, TLR, TCF, TBV, PPT trùng từng dòng [AGENT, `diff` 233 cặp tệp; TỰ ĐỌC lại 7 cặp]. Tệp lệch dòng:

| Tệp | Dòng Go88 → Hitclub |
|---|---|
| BS | ≤ 112: trùng · 200–291: +13 · 298–971: +11 |
| GC | ≤ 282: trùng · 289–938: −2 · ≥ 945: −4 |
| RC | 39–124: −3 · ≥ 137: −10 |
| GPM | trùng (dòng 387 khác chữ ký, khung gửi đi trùng — mục 8) |
| WCH | ≤ 340: trùng · 363–364: −1 |
| CPM | `showPopupBuyIn` 402 → 404 |
| SLC | trùng tới 511; Hitclub thêm một dòng ở 516 (mục 8) |

## 1. Vận chuyển

Đã có ở `HOP-DONG-DANG-NHAP.md` §3 (socket card JSON, subprotocol, đăng nhập, ping). Thêm cho bàn:

- **Khung server gửi không mang zone**: trả lời plugin là `[5, {cmd, …}]`, client đọc đối tượng ở chỉ số 1 (WHB:463-465) [AGENT].
  Giống Sunwin (`TableFrames.Extension`, `backend/src/Platform.Protocol/Tables/TableFrames.cs:369`).
- Kiểu khung client xử: 1 đăng nhập, 2 đăng xuất, 3 vào phòng, 4 rời phòng, 5 plugin, 6 pong (WHB:422-466). **Kiểu 8 và 9 bị nuốt**
  như khung chứng thực thiết bị (WHB:421, 468-478) [AGENT] ⇒ server không bao giờ gửi kiểu 8; câu trả lời cho yêu cầu kiểu 8 là `[3,…]`
  (mục 2.6).
- **Không có try/catch** từ WHB:417 tới bộ xử lý của màn game (WHB:417-466 → WCH:340-372 → GC:226 → controller) [AGENT; làn Game bài 2
  đọc độc lập cùng kết quả]. Một ô mà client đọc `.length` hay đọc thuộc tính con, thiếu là TypeError và phần còn lại của khung bỏ dở.
  ⇒ Mọi ô ghi "**bắt buộc**" dưới đây phải luôn có.
- `cmd` luôn là **số**: mọi chỗ so `===` với enum số.
- Lệnh bị nuốt trước mọi màn: 10, 7, 104, 101, 11111, 20 (WCH:343-362) [AGENT].
- Zone `"Simms"` cho mọi game bài trên socket card (`canUseSocketXD()` chỉ đúng cho màn Bầu Cua / Xóc Đĩa, GCM:1430-1431) [AGENT].
- Một khung phòng tới controller chỉ khi nút controller đang bật (MGVM:76-81); nút bật sau một `[3, true, …]` (MGVM:201-208 →
  `walkUpBase`, GC:133-140) [TỰ ĐỌC MGVM]. Khung bàn tới trước `[3, true]` bị bỏ.

## 2. Đường vào bàn

### 2.1 Từ sảnh tới danh sách bàn

- Ô game trong sảnh: `vgcg_1` → màn `TLDLScene`, `vgcg_2` → `SamLocRemake`, `vgcg_11` → `TLMNRemakeScene`, loại `"Card"` (cần socket card
  mở, không thì buộc nối lại) (`T589/LobbyViewController.ts:328-331`, `T589/LobbyGameLaunchHandler.ts:82-186`) [AGENT].
- Màn đặt `gameID`: Sâm `GAME.SAM` = 2 (SLS:15), Miền Nam 11 (TLMNS:15). Đếm Lá: màn đặt **8** (`GAME.PHOM`, TLDLS:15) rồi controller
  đặt lại 1 (TLDL:125) trước khi màn gửi 300 (TLDLS:22) [AGENT; thứ tự dựa vào cách Cocos bật nút — SUY]. ⇒ Server nhận 300 `gid` 8 từ
  màn Đếm Lá thì đó là lỗi thứ tự này, không phải Phỏm: e2e phải bắt được (`THIET-KE-BAN-CHOI.md` §7, K8).
- Danh sách bàn của 1, 2, 11 (và 4, 8) là `RoomSceneChongQuay` → ô `TableCellRoomFull` (MGVM:31-48) [AGENT].

### 2.2 300 GET_TABLES

Lên: `[6,"Simms","channelPlugin",{cmd:300, aid:"1", gid:<số>}]` (MGVM:46-50; CGR:63-70) [AGENT]. 🔴 **`aid` là CHUỖI `"1"`**; Sunwin
gửi số. Gửi lại khi rời bàn (MGVM:192), khi hiện lại danh sách (MGVM:90), và theo nhịp **5 s** khi danh sách đang hiện
(`timeRefreshListRoomChongQuay`, RC:202-206, 214-221; GCM:345-346, 1223-1230 — profile có thể đổi) [AGENT]. Không hỏi khi đang ngồi.

Xuống: `[5, {cmd:300, rs:[…], pR?, srs?}]` (mẫu ở BS:99) [AGENT]. Đường đọc: BS:251 → `MGVM.onGetListTableSuccess` (MGVM:114-163) →
`RC.updateRoom` (RC:191-207).

| Ô | Client đọc | file:dòng | Thiếu |
|---|---|---|---|
| `rs` | **bắt buộc**, mảng; sắp theo `b` rồi liệt kê | MGVM:115-126; TLR:156 | TypeError MGVM:116, vòng quay chờ không tắt (chỉ tắt ở MGVM:158-160). `null` cũng hỏng |
| `pR`, `srs` | gộp vào danh sách (bàn riêng; "BÀN RIÊNG (n)") | MGVM:127-152; TLR:160-166, 239-241 | bỏ đi được; **`null` ⇒ TypeError** |
| `rs[].rid` | đích vào bàn; `-1` = tạo bàn (gửi 308) | TCF:35, 67-80 | vào phòng `null` |
| `rs[].b` | nhãn mức cược, sắp, kiểm tiền | TCF:31, 66; TLR:180-182 | nhãn NaN |
| `rs[].Mu` | lọc theo thẻ, nhãn "SOLO"/"n NGƯỜI", sắp | TCF:48-53; TLR:178, 208-230, 355 | dòng ẩn ở mọi thẻ theo số ghế |
| `rs[].uC` | số người đang ngồi | TCF:42; TLR:209-240 | NaN |
| `rs[].hpwd` | bàn có mật khẩu ⇒ hỏi mật khẩu | TCF:32-38, 76-77; TLR:184-187 | coi là bàn công khai |
| `rs[].mM` | chặn vào khi `gold < mM && Mu < 1000` | TCF:58-61 | không chặn |
| `rs[].gid, sid, zn, aid, inc, rn, MMBI, mMBI` | **không đọc** trên đường 1/2/11 (`MMBI`/`mMBI` chỉ ô `TableCellRoomBinhThuong` của 5/6/7). Client **không kiểm gid của dòng** | TLR:173-175, 319-337 | — |

Thẻ: gid 1 và 11 có thẻ SOLO + 4 NGƯỜI, gid 2 có SOLO + 5 NGƯỜI; thẻ mặc định là SOLO (`Mu === 2 && !hpwd`) trừ khi localStorage nhớ
`roomtype<gid>`; dòng có `Mu` khác chỉ hiện ở thẻ "TẤT CẢ" (RC:80-94; TLR:63-74, 133-153, 268-298, 352-359) [AGENT].

**Sunwin:** `ServerFrames.TableList` (`backend/src/Platform.GameHost/Realtime/ServerFrames.cs:96-106`), dòng `TableRow.ToJson`
(`ServerFrames.cs:150-174`): `inc, gid, rid, b, sid, Mu, uC, mM, mMBI, MMBI, hpwd, hg`. ⇒ **Đủ mọi ô đời B đọc**; khác: `gid` của dòng
phải là gid client (mục 6), và `aid` lên là chuỗi (bộ đọc của ta đọc `gid` bằng `FrameValues.TryInteger`, không đọc `aid` —
`TableTileCommand.cs:223`).

### 2.3 Chơi nhanh 307

Lên, gid 1/2/11: `{cmd:307, aid:1, gid, inc:false}` — **không có `b`, không có `Mu`**; gid 5/6/7 thêm `b` (RC:157-180; GPM:402-427)
[AGENT]. 🔴 **313 không bao giờ được gửi.** Nút chơi nhanh bị khoá tới khi có trả lời (RC:158) ⇒ 307 **phải luôn được trả lời**.

Xuống (BS:264-270 → `onReceiveQuickPlay`, BS:427-465) [AGENT]:
- có `ri` ⇒ đọc `ri.rid`, `ri.b` (→ `GameConfigManager.bet`), `ri.sid` (**bỏ qua**), `ri.gid` (rẽ 5/6/7 hay không), `ri.pwd` (thành phần
  tử thứ 4 của `[3]`), `ri.MMBI` (chỉ 5/6/7) ⇒ gid 1/2/11 gửi `[3,"Simms",rid,pwd]`;
- `ri.gid` phải là số khi profile có `warningJoinRoomGameConfig` (GPM:1017 gọi `e.toString()`);
- không `ri` ⇒ hiện `mgs`, hoặc "Không tìm thấy phòng thích hợp!".

**Sunwin:** `TableTileCommand` (`backend/src/Platform.GameHost/Realtime/TableTileCommand.cs`) đã xử 307 không `b` (mức cao nhất mà số dư
đủ, :159-163, 187-198) và không `Mu` (cỡ bàn đầu tiên của game, :115) [TỰ ĐỌC]; trả `TableFrames.TableFound` `ri{rid,sid,gid,b,Mu}`
(`TableFrames.cs:273-296`) hoặc `NoTable` `{cmd, mgs}` (`ServerFrames.cs:112-113`). ⇒ Dùng lại nguyên; chỉ `ri.gid` đổi sang gid client.

### 2.4 Tạo bàn: 311 rồi 308

- `{cmd:311, gid, aid:1}` (RC:181-190; GPM:394-401) ⇒ trả lời **bắt buộc** có `b` là mảng mức cược (BS:417-426, `e.b.length` ở 420):
  mảng rỗng ⇒ "Bạn không đủ tiền tạo bàn chơi!"; thiếu `b` ⇒ TypeError [TỰ ĐỌC BS:415-426].
- Popup tạo bàn (TBV): gid 1/11 chọn 2 hoặc 4 người, gid 2 chọn 2 hoặc 5 (TBV:46-60) [TỰ ĐỌC]. 🔴 **gid 1/2/11 bắt buộc nhập mật khẩu**:
  ô mật khẩu rỗng ⇒ "Chưa nhập mật khẩu bàn !" và không gửi gì (TBV:122) [TỰ ĐỌC]. Rồi
  `{cmd:308, aid:1, gid, b, Mu, iJ:true, inc:false, pwd}` (GPM:428-440; TBV:145-146).
- **Sunwin không có 311** (grep `311` trong `Realtime/` và `Protocol/Tables/`: không có). 308 có mật khẩu bị từ chối bằng câu f
  `TableTileCommand.PasswordNotServed` = "Bàn có mật khẩu chưa được hỗ trợ." (`TableTileCommand.cs:51-52, 132-135`) ⇒ trên đời B, **tạo bàn
  của 1/2/11 luôn bị từ chối** chừng nào chưa có bàn mật khẩu. Đề xuất vá client V2 (`THIET-KE-BAN-CHOI.md` §8).

### 2.5 Khung 3 — vào phòng

| Yêu cầu | Hình | Ai gửi |
|---|---|---|
| `joinRoom(rid, _, pwd)` | `[3,"Simms",rid,pwd]` — đối số `sid` bị bỏ; `pwd` thiếu ⇒ `null` | bấm dòng, chơi nhanh, popup mật khẩu, nối lại khi đang ở màn game (GPM:369-377; BS:325) |
| `joinRoom(…, true)` | `[3,"Simms",rid,pwd,true]` | màn game mở với `reconnectData` (vào lại từ sảnh, BS:69-74), lời mời (BS:75-84) [TỰ ĐỌC BS:69-84] |
| `joinRoomAndBuyIn` | `[3,"Simms",rid,pwd,null,{m}]` — 6 phần tử | popup mua chip / chơi nhanh có đặt phòng, chỉ 5/6/7 (GPM:378-386) |

Bấm một dòng: `hpwd` ⇒ popup mật khẩu ⇒ `[3,"Simms",rid,pwd]`, không thì `[3,"Simms",rid,""]` (TCF:58-86; PPT:16-25) [AGENT].

**Sunwin** đọc `rid` ở chỉ số 2 (`SocketSession.Rooms.cs:184-188`) và bỏ qua phần tử sau [TỰ ĐỌC]; `rid` ≥ 2.000.000.000 là số bể
(`TableWire.FirstPoolNumber`). ⇒ Đủ cho 1/2/11: phần tử 5, 6 không đổi gì. Mật khẩu (phần tử 3): bàn mật khẩu chưa có (`THIET-KE-BAN-CHOI.md` §9).
**Không đủ cho 5/6/7** (làn "Game bài 2" báo 14/12): client đời B KHÔNG tự gửi 699 sau 202 (Sunwin thì gửi), nên `{m}` của khung 3 sáu
phần tử là lần mua chip duy nhất lúc vào bàn; bỏ nó thì ghế ngồi 0 chip.

**Đã làm (B2b, `THIET-KE-BAN-CHOI.md` §8).** Trên dây đời B (`ISocketDialect.BuysInAtJoin`), khung 3 sáu phần tử mà phần tử 5 là object thì
socket chuyển `{m}` cho bàn của ghế vừa vào, dưới lệnh nội bộ `TableCommands.BuyInAtJoin` (−699). Lệnh này không nằm trong bảng lệnh của
game nào, nên client không gọi tới được. Bàn mua như một 699 của chính ghế: cùng số thứ tự của lượt ngồi, cùng một giao dịch
`tx:card-buyin:{ghế}:{số}`, cùng câu từ chối. Thứ tự client đọc: `[3,true,0,bàn,""]`, rồi 202 (0 chip), rồi 699 `{uid,m}` sau khi
COMMIT. Chỉ lần mua ĐẦU của lượt ngồi được mua. Ghế đã mua (kể cả bị từ chối) hoặc đã có chip mà gửi join lại thì chỉ được báo số chip
đang có. `m` không phải số nguyên trong khoảng 1 … 2^53−1 ⇒ "busy", không tốn số thứ tự. Dây Sunwin bỏ qua phần tử 5.

**Không có đường nạp thêm chip bằng join** (đọc mã client Go88, điều kiện 2 của lead).
- Khung 6 phần tử chỉ gửi từ `joinRoomAndBuyIn` (GPM:378-386). Hàm này có hai chỗ gọi, đều đi sau trả lời đặt phòng (`onBookRoomResponse`):
  - Chơi nhanh của Liêng / Xì Tố / Poker (BS:404);
  - popup mua chip mở với `isJoinRoom = true` (BS:411 → `BuyInViewController.ts:51-52, 64-68`).
- Trả lời đặt phòng đến sau 315, mà 315 chỉ gửi khi CHƯA ngồi:
  - từ danh sách phòng (`TableCellRoomBinhThuong.ts:59`, `TableCellRoomFull.ts:73`, `TableCellRoomXocDia.ts:128`);
  - từ Chơi nhanh (BS:450, `onReceiveQuickPlay`);
  - từ lời mời lúc nạp cảnh (BS:80).
- Nạp thêm trong bàn luôn là 699, qua `withdrawMoney` (popup với `isJoinRoom = false`) hoặc tự mua (`buyIn()`):
  - Liêng: `LiengController.ts:1264-1268`, `:285-303`; `LiengMessageHandler.ts:116-122`;
  - Poker: `PokerController.ts:1338-1342`, `:1377-1390`; `PokerRequestHandler.ts` `sendWithdrawMoneyCommom` (`PokerMessage.BUY_IN = 699`);
  - Xì Tố: `XiToController.ts:1458-1465`, `:1495-1509`; `XiToRequestHandler.ts` `sendWithdrawMoneyCommom`.
- Nối lại (BS:76-78) gửi `joinRoom(t,0,e,true)`, 5 phần tử, không có `{m}`.

### 2.6 Khung 8 — vào phòng theo số

`[8,"Simms",roomId(số),pwd(chuỗi),gameID(số)]`, chỉ từ PJR (PJR:26-40; GPM:387-393) [TỰ ĐỌC GPM]. Nút này chỉ hiện khi profile đặt
`roomConfig.roomChongQuaySettingData[GAME_NAME].useButtonJoinRoom` — khi đó nó THAY nút chơi nhanh (RC:140-147, 239-242; GCM:1239-1244)
[AGENT]. **Client không có bộ xử lý trả lời kiểu 8**: trả lời bằng `[3,…]` — PJR tự đóng qua sự kiện `JoinRoom` (PJR:17-24; MGVM:206)
[AGENT]. Hitclub: hàm có thêm một đối số không dùng, khung gửi đi trùng (mục 8). Sunwin: không có kiểu 8 (`SocketSession.cs:393-398` chỉ nhận
3, 4, 5; kiểu khác ghi log rồi bỏ qua).
**Kết luận (B2):** không phục vụ. `useButtonJoinRoom` mặc định `false` (`T639/RoomChongQuaySettingData.ts:4`) và cấu hình khởi động của cổng
không đặt `roomConfig` ⇒ nút không hiện, client không gửi kiểu 8. Muốn bật nút thì là việc riêng (đọc khung 8 như khung 3, kiểm phần tử 4).

### 2.7 Khung 4 — rời phòng

Lên: `[4,"Simms",roomID]` (CGR:59-62). Ai gửi (GC:985-1030) [TỰ ĐỌC]:
- `onUserClickExit`: **đang chia hoặc đang chơi** ⇒ chỉ bật/tắt "rời khi hết ván" ở client (popup "Bạn sẽ rời phòng khi kết thúc ván."),
  KHÔNG gửi gì; ngoài ván ⇒ gửi `[4]` ngay;
- `checkAndQuitRoom` lúc hết ván: đã đăng ký rời, game bảo trì, hoặc **3 ván liền không thao tác** ⇒ gửi `[4]`.

⇒ Đời B hầu như không bao giờ gửi `[4]` giữa ván [SUY: trừ đua giữa lúc server còn trong ván và client đã thấy hết ván].

### 2.8 Trả lời `[3, …]`

`MGVM.onWSCardJoinRoom` (MGVM:201-220) [TỰ ĐỌC]: `t[1]` là cờ thành công; **`t[3]` = `roomID`** dùng cho mọi khung phòng sau, phải là số
(CGTC:178-186 gọi `roomID.toString()`); thất bại ⇒ popup `t[4]`; `t[2]` không đọc. Sunwin `[3,true,0,rid,""]` / `[3,false,0,0,words]`
(`TableFrames.cs:27-46`) ⇒ **trùng**. Khác Sunwin: trang Sunwin đang ở bàn không hiện `[3,false]` (`TableFrames.cs:39-41`); đời B thì
hiện popup — không đổi gì cho server.

### 2.9 Trả lời `[4, …]`

`MGVM.onWSCardLeaveRoom` (MGVM:103-113) và `showGameList` (MGVM:178-200) [TỰ ĐỌC]:
- `t[1]` phải truthy và controller đang bật; không thì **không làm gì** (người chơi kẹt ở bàn);
- `t[4] === 3` ⇒ bị buộc rời, làm lúc hết ván (`_forcedToLeaveRoom`, GC:990-993);
- còn lại ⇒ về danh sách, hỏi lại 300; **`t[5]` chỉ hiện khi `t[2] === 2`**, và khi đó `t[5]` phải là chuỗi (`.length` ở MGVM:188).

Sunwin: rời được `[4,true,0,0,0,""]`; từ chối giữa ván `[4,false,0,0,0,"Bạn không thể rời phòng khi đang chơi"]`; server lấy ghế
`[4,true,0,0,0,words]` (`TableFrames.cs:53-73, 366-367`). Đời B:
- rời được ⇒ **trùng**;
- từ chối giữa ván ⇒ đời B bỏ qua (`t[1]` false), không popup — chấp nhận được vì đời B không gửi `[4]` giữa ván (2.7);
- 🔴 **server lấy ghế kèm lời**: đời B chỉ hiện lời khi `t[2] === 2` ⇒ phải gửi `[4,true,2,0,0,words]`. **KHÁC.**

### 2.10 Đặt phòng 315, huỷ đặt 316 (game mua chip: Poker 6, Liêng 5, Xì Tố 7)

Thêm 2026-12-15 (làn "Game bài 2", P2 Poker). e2e trang đo được lỗi: dây đời B chưa phục vụ 315, nên trang Poker gửi
`{cmd:315, rid:<pool>}` rồi đứng ở màn chờ. Ứng viên Hitclub `7c84fc633` đợi 130 s không có trả lời, không toast, không lỗi trang.

Client gửi 315 ở các chỗ sau:
- chơi nhanh: `onReceiveQuickPlay` ⇒ `bookRoom(ri.rid)` (BS:450, Hitclub :461; GPM:360-368);
- bấm một dòng danh sách (`TableCellRoomBinhThuong.ts:59`);
- lời mời lúc nạp cảnh (BS:80).

Lên: `[6,"Simms","channelPlugin",{cmd:315, rid}]` (GPM:360-368 ở Go88 `6c6370ff7`; Hitclub `7c84fc633` GPM:360-368, trùng). `rid` là pool
(≥ 2.000.000.000) hoặc id bàn. Chơi nhanh của 5/6/7 đi qua `RoomController.onClickChoiNhanh` ⇒ `requestquickPlayBet(gid, GameConfigManager.bet)`,
tức 307 **có** `b` (mặc định `0`; RC Hitclub `T639/RoomController.ts:147-163`). Server bỏ qua `b` của 307 chơi nhanh và chọn mức theo số dư
(`TableTileCommand.cs:137-141, 171-174`).

Xuống: `BaseScene.onReceiveMessage`, nhánh `BOOK_ROOM` (G `T070/BaseScene.ts:271-286`, H `:284-298`) [TỰ ĐỌC cả hai ứng viên]. Client đọc
từng ô như sau:

| Ô | G (Go88 `6c6370ff7`) | H (Hitclub `7c84fc633`) | Client làm gì |
|---|---|---|---|
| `tfb` | BS:272 | BS:285 | đọc vào biến rồi bỏ: `onBookRoomResponse` không dùng đối số đầu (G :393-416, H :404-427) |
| `rid` | BS:273, :282 | BS:286, :295 | `roomID`; chơi nhanh ⇒ `joinRoomAndBuyIn(rid, …)` (G :404, H :415) |
| `b` | BS:274, :284 | BS:287, :297 | `GamePlayManager.bet`; popup mua chip (G :411, H :422) |
| `MMBI` | BS:275, :281 | BS:288, :294 | `maxBuyIn`; popup mua chip (G :411, H :422) |
| `mMBI` | BS:276, :280 | BS:289, :293 | `minBuyIn`; ví < `mMBI` ⇒ "Bạn không đủ tiền vào phòng!" (G :396, H :407); chơi nhanh mua đúng `mMBI` (G :404, H :415) |
| `sid` | BS:277, :283 | BS:290, :296 | `serverID`, truyền vào đối số bị bỏ của `joinRoomAndBuyIn` (GPM:378-386) |
| `hpwd` | BS:279 | BS:292 | thiếu / `null` ⇒ `false`; `true` ⇒ popup mua chip hiện ô mật khẩu (G :412-414, H :423-425) |

`RoomMessageHandler` cũng có nhánh 315 (`T063/RoomMessageHandler.ts:92-93` ở cả hai). Nhánh này gọi `onReceiveBookRoom`, mà hàm đó mặc định
rỗng (`:15`) và không chỗ nào gán lại (grep cả hai ứng viên) ⇒ không làm gì.

**So với Sunwin:** `TableFrames.Booked` (`backend/src/Platform.Protocol/Tables/TableFrames.cs:353-372`) gửi
`{cmd:315, tfb, rid, b, MMBI, mMBI, sid, hpwd:false}`. ⇒ **Đủ mọi ô, cùng nghĩa**: không ô nào đời B đọc khác Sunwin. Chỉ có `tfb` là đời B
không dùng. Khung không có `gid`: ánh xạ `ClientGameIdOf` của `BookRoomCommand` không thấy được trên dây ở bất kỳ game nào. Từ chối:
`TableFrames.Error(words)` = `[5,{cmd:1,mgs}]`.

**Đã làm (2026-12-15).** `ZoneCommands.GenerationBTableCommands` đăng ký 315 và 316 bằng đúng hai dòng của Sunwin (`LobbyCommands`):
- 315 `BookRoomCommand`, `Ordered` + `TableTileCommand.Budget`;
- 316 `CancelBookingCommand`, `Droppable` + `LobbyQuery`, không trả lời.

Không đổi `BookRoomCommand`, `TableRooms` hay khung nào. Bài PostgreSQL ở `GenerationBTablesOnPostgresTests.Booking.cs`:
- đặt từ `ri` của 307 ⇒ đúng khung 315 ⇒ join `{m: mMBI}` ⇒ 202 `gS` 1 ⇒ 699; 316 trả chỗ;
- người bị cấm chơi Poker ⇒ `[5,{cmd:1,mgs:"Bạn đang bị tạm ngưng chơi game này."}]`, không giữ chỗ, 0 dòng sổ;
- công tắc đóng: xem "Game đóng" bên dưới.

**Game đóng — chặn ở 315 và `[3]` (gói A, lead gốc duyệt 15/12; cả hai dây, cùng một chỗ).** `TableRooms` hỏi công tắc mà host đọc gần
nhất (`TableDirectory.GameIsOpen` ⇒ `GameSwitchCache`, cũ một hai giây; game chưa đọc lần nào là ĐÓNG) trước khi đọc, giữ hay ghi bất cứ gì:
- 315 vào bể hoặc vào một bàn ⇒ `TableFrames.Error(TableWords.GameClosed)` = `[5,{cmd:1,mgs:"Game đang tạm dừng để bảo trì. Vui lòng quay
  lại sau."}]` (toast ở BS, như mọi lời từ chối 315 ở trên);
- `[3,…]` vào bể, và `[3,…]` của một chỗ đã đặt trước khi game đóng ⇒ khung từ chối của chính JoinRoom `[3,false,0,0,"Game đang tạm dừng để
  bảo trì. Vui lòng quay lại sau."]` (`TableFrames.JoinRefused`; đời B hiện popup `t[4]`, §2.8), không phải `cmd 1`. Chỗ đã đặt được trả lại (bài
  `TableHostTests.A_game_whose_switch_the_host_never_read_open…`).
- Không mở bàn, không giữ chỗ, không ghi gì: 0 dòng `card_table` / `card_seat` / `card_round`, 0 chỗ giữ, 0 dòng sổ (bài PostgreSQL
  `A_closed_poker_books_no_place…` đời B và `A_closed_poker_on_sunwins_wire…` Sunwin JSON + MessagePack).
- **Người đã ngồi giữ hành vi hôm nay**: ván đang chơi chơi hết và quyết toán; 315 của chính bàn mình trả "đã đặt" như cũ; `[3]` của chính
  bàn mình là "vào lại". Ván sau không mở (`HoldRefusal.GameClosed`, như trước gói A). Bài: `Poker_closed_under_a_round_in_play…`.

Mã: `TableRooms.Closed` (`backend/src/Platform.GameHost/Tables/TableRooms.cs`), gọi ở `BookPoolAsync`, `BookTableAsync` (sau nhánh "ghế của
chính mình"), `JoinBookedAsync`, `JoinPoolAsync`. `JoinBackAsync` không đổi. Trước gói A (P2, phương án B), game đóng vẫn đặt được chỗ và mở
bàn rỗng; tiền và ván đã bị chặn từ trước.

## 3. Trong bàn

### 3.1 Thứ tự

Trước hết `[3, true, _, rid]`, rồi **202 là khung phòng ĐẦU TIÊN** [AGENT]: trước `[3]` controller chưa bật nên 202 bị bỏ, vòng quay
không tắt; cmd 5 tới trước 202 làm Tiến Lên / Sâm đổ vì `_thisPlayerView` còn null (TLDL:380). Sunwin cũng luôn gửi 202 ngay sau
`[3,true]` (`TableActor.Seats.cs:89-91`) ⇒ **trùng**.

### 3.2 202 — phần chung

Đường đọc: `GC.onGetInGameTableInfo` (GC:338-362) → `GBC.onGetInGameTableInfo` (GBC:21-84) → controller của game [TỰ ĐỌC GBC].

| Ô | Đời B đọc | file:dòng | Sunwin gửi (`TableFrames.Snapshot`, `TableFrames.cs:94-140`) |
|---|---|---|---|
| `b` | nhãn cược | GBC:22, 38 | có |
| `gS` | 🔴 **chỉ `4` = ván đang chạy** (VIEWING, ẩn nút sẵn sàng / bắt đầu); mọi giá trị khác = WAITING và chạy đếm ngược `startBetting(rmT/1000)` | GBC:23, 33-36, 70-71, 80-83 | 1 chờ, **3 đang chơi** (`TableWire`); bản Sâm khi vào lại: 3 = hỏi báo Sâm, 4 = đang đánh |
| `rmT` | ms | GBC:24-25 | có |
| `aid`, `Mu`, `hpwd` | cấu hình; `Mu === 2` hoặc `hpwd` tắt chế độ ẩn danh | GBC:26-32 | có (`hpwd:false`) |
| `tfeg` | ms; mặc định 5 s | GBC:38-40, 57-61 | có |
| `MMBI`, `mMBI` | ngưỡng mua chip | GBC:41-43 | không (game mua chip tự thêm) |
| `ps` | **bắt buộc**; **người nhận phải có mặt** (GBC:51) | GBC:44-56 | có, có người nhận |
| `re` | 🔴 chỉ `true === e.re` (so nghiêm) cùng `gS:4` ⇒ `onReconnect`; không thì "Bàn đang chơi, xin vui lòng chờ!" | GBC:63-69 | **`re:1`** (số) ở bản vào lại của Tiến Lên và Sâm (`TienLenFrames.cs:309`, `SamLocFrames.cs:328`) |
| `cH` | lịch sử chat `{uid,tst,mgs,fu\|dn}`, `fu` phải là chuỗi; client cất vào `listChatHistory` mà **không vẽ**: khung "Tán gẫu" (`ChatInGamePopup.prefab`) không gắn `ChatController` | GC:354-361, CGTC:317-325 | có từ 29/12: 30 câu cuối của bàn, thiếu ô khi bàn chưa ai nói (`TableFrames.ChatHistory`) |

### 3.3 Dòng ghế — `ps[]` của 202 và `p` của 200

`GC.addPlayerWithDict` (GC:405-439) → `PV.addInfo` (PV:159-220) [TỰ ĐỌC]:

| Ô | Đọc | Thiếu / sai |
|---|---|---|
| `uid` | **chuỗi** (`localeCompare`, GC:408); phải trùng `uid` của cmd 100 cho chính mình | số ⇒ TypeError |
| `As` | 🔴 **bắt buộc, đối tượng**: truyền vào `addInfo` làm `p`, đọc `p.rM` (PV:185); `rM` của dòng được chép vào `As.rM` (GC:430-433) | thiếu ⇒ **TypeError ở dòng ghế đầu tiên** — bàn trắng |
| `pi` | `isPlaying` (GC:435); ở VIEWING, ghế không `pi` vào hàng chờ (`pendingJoinPlayers`, GC:419-421, 461-465). Gửi `0`/`1` hoặc `false`/`true` tường minh | ghế được chia mà thiếu ⇒ không đếm vào ván |
| `pS` | trạng thái lượt (0 không, 1 đã đánh, 2 bỏ lượt, 3 có lượt) | — |
| `sit` | thứ tự chỗ ngồi | — |
| `dn` | tên người khác (tên mình lấy từ `GamePlayManager.displayName`) | — |
| `m` | **số dưới tên** = số dư (PV:166-170) | — |
| `C` | chủ bàn | — |
| `r` | sẵn sàng | — |
| `a` | ảnh: tên khung atlas `Avatar0`…`Avatar59`. Chuỗi rỗng ⇒ `Avatar0` (mọi ghế một mặt); chuỗi khác không chứa `"Avatar"` ⇒ client chọn ngẫu nhiên, đổi mỗi lần vẽ (PV:194-214). Máy chủ gửi `Avatars.NameFor`: mặt người chơi đã chọn, chưa chọn thì mặt theo mã người chơi (lượt 43; trước đó là `""`) | số ⇒ TypeError (`.includes`) |
| `id`, `pid`, `rM`, `cb` | `id` mặc định 0; `cb` chỉ đọc ở VIEWING (GC:435-438) | — |

Sunwin gửi `uid, sit, dn, m, C, a, r` (`TableFrames.cs:350-364`) ⇒ **thiếu `As` và `pi`**. Dòng `p` của 200 do chính game vẽ bằng
`Snapshot` một ghế (`TableActor.Stack.cs:149-159`) ⇒ cùng một chỗ sửa cho cả 202 và 200. Liêng, Poker, Blackjack của Sunwin đã gửi
`As:{}` trong dòng của chúng [AGENT].

**Số dư ghế:** `m` = số dư sổ cái (317), không phải số dựng trong RAM (`CLAUDE.md` quy tắc 12). Ván giữ-mỗi-ván (Sâm, Tiến Lên): `m` là
số dư ví chính như Sunwin (`TableSeat.Balance`).

### 3.4 Các khung chung khác trong bàn

| cmd | Đời B đọc | file:dòng | Sunwin | Kết luận |
|---|---|---|---|---|
| 200 | `t` (1 vào, 2 ra), `p` (dòng ghế 3.3; ra chỉ cần `p.uid`) | GC:234-238, 363-379 | `{t:1,p}` / `{t:2,p:{uid}}` (`TableFrames.cs:152-195`) | khác ở dòng `p` (3.3) |
| 206 | `ps[]` của `{t,p}`, `tTU` tuỳ chọn | GC:239-254 | không gửi | không cần |
| 203 | `uid` chuỗi; mình thành chủ khi WAITING ⇒ client tự gửi sẵn sàng | GC:296-299, 955-981 | `{uid}` (`TableFrames.cs:201-202`) | trùng |
| 204 | không đọc ô; tự sẵn sàng hoặc hiện nút | GC:268-270; GBC:192-207 | `{cmd:204}` | trùng |
| 5 | `uid` | GC:271-274, 573-595; TLDL:379-392 | `{uid}` (`TableFrames.cs:208-209`) | trùng |
| 205 | `ps[]{uid,m}` — **chỉ cập nhật số tiền trên đầu màn của mình**, không đổi nhãn ghế | GC:275-278, 923-935 | không gửi | không cần |
| 102 | `uid` (chuỗi khi `c` 0/thiếu), **`mgs` bắt buộc** (`.length`), `dn` (thiếu ⇒ tên rỗng trong nhật ký chat), `c` (khác 0 = tin hệ thống) | GC:219-225, 863-881 | `{uid,mgs}` (`TableFrames.cs:243-247`) | trùng; thiếu `dn` chỉ làm nhật ký chat không tên |
| 107 | `bmgs[]`, mỗi dòng `uid` | GC:258-267 | không gửi | không cần |
| 1 | màn hiện `mgs` (MGVM:165-177); **Sâm nuốt** (SLS:24, SLC:398-399); Tiến Lên hiện lại từ controller | BS:254-257; TLDL:369-378 | `{mgs}` (`TableFrames.cs:261-265`) | trùng; Sâm: mục 9.1 |
| 699 | `uid`, `m` ⇒ tiền của ghế (game mua chip) | GC:291-295, 558-572 | `{uid,m}` (`TableFrames.cs:179-183`) | trùng |
| 310 / 317 | **`As` bắt buộc** `{vip,gold,chip,safe}` | BS:287-300; GC:279-290 | phương ngữ đời B đã gửi (`SimmsJsonSocketDialect.cs:237`) | đã có |
| 106 | `mgs` ⇒ popup (rỗng ⇒ câu mặc định) | GC:315-316 | `{mgs}` (`TableFrames.cs:250-254`) | trùng |
| 303 | `us[].u` ⇒ client tự gửi 304 | GC:300-307 | `{us:[]}` (`TableFrames.cs:330-331`) | trùng |
| 363 | chỉ ghi log. Lên `{cmd:363, aRd:"true"\|"false"}` chỉ khi `misc.sendAutoReadyPref` (mặc định false) | GC:231-233, 319-321; RMH:60-68 | không có | profile của ta không bật ⇒ không có |
| kick `[5,"Simms",{cmd:3,uid}]` | **không có bộ xử lý nhận**; khung lên **không có roomID**; nút đá luôn tắt, `_kickUser` không ai gọi | CGR:139-145; PV:698-703 | — | đời B không có đá khỏi bàn |
| 105, 330, 335, 322, 339, 666 | chỉ có trong enum, không gửi không nhận | MCH:232-247 | — | không làm |

Đếm ngược tới ván: đời B đọc `rmT` của 202 lúc WAITING (`startBetting`, GBC:70-71). Tiến Lên và Sâm của ta là "chủ bàn bắt đầu"
(`StartPolicy.OwnerStarts`), không có đếm ngược ⇒ `rmT:0`.

### 3.5 Lệnh client gửi khi ngồi

`[5,"Simms",rid,{cmd, …}]` (CGR:48-82, 162-167) [AGENT]: chat `{cmd:102,mgs}`; sẵn sàng `{cmd:5}`; **bắt đầu** `{cmd:getCmdStart()}` —
1/2/11 là **5** (TLDL:183-185; SLC:177-179), Liêng/Xì Tố/mặc định 698; báo quây `{cmd:106}`. Lệnh riêng game: Tiến Lên 253/254, Sâm
704–706. Sunwin: định tuyến theo bảng lệnh của ràng buộc phòng (`RoomCommandTable`, `SocketSession.Rooms.cs:165-175`) ⇒ trùng.

Client có thể gửi `{cmd:5}` giữa ván (202 `gS` khác 4 ⇒ client coi là WAITING rồi `autoSendReady`) và trong lúc hiện kết quả ăn trắng
(SLC:534-535, 1241, 1255) [AGENT] ⇒ server phải nhận và bỏ qua êm, không đóng socket.

## 4. Vào lại giữa ván

cmd 100 (USER_INFO) trên socket card, `BS.onUserInfoRespone` (BS:305-346) [TỰ ĐỌC]:
- `As` bắt buộc (đọc `As.chip`, `As.gold`, `As.vip` ở BS:307); `uid` ⇒ `userID` (danh tính ghế); `lg` **không đọc ở đâu**;
- **`lr = {gid, rid, pwd}`**: đang ở Sảnh hoặc màn Đăng nhập ⇒ `openReconnectRoom(lr.gid)` mở màn theo `gid` so nghiêm `===` (**số**,
  gid client: 1 Đếm Lá, 2 Sâm, 11 Miền Nam…, BS:347-388) rồi màn mới gửi `[3,"Simms",rid,pwd,true]` (BS:69-74); đang ở màn game ⇒ gửi
  `[3,"Simms",rid,pwd]` (BS:322-327);
- 🔴 **cmd 100 KHÔNG có `lr` khi người chơi đang ngồi ⇒ client ẩn bàn, hiện danh sách** (`MGVM.checkAndShowListRoom`, MGVM:93-102)
  [TỰ ĐỌC]. ⇒ Có ghế thì cmd 100 **luôn** có `lr`.

Điều kích nối lại: socket đóng ⇒ đăng nhập lại `[1,"Simms","","",{agentId,accessToken,reconnect:true}]` (WHB:345-370; `reconnect` ở
WHB:170-185) [TỰ ĐỌC]; lần thử đầu ngay, các lần sau chờ tăng 2 s mỗi lần, trần 15 s (WHB:351-366); ứng dụng nằm nền ≥ 20 s (web) ⇒
buộc nối lại (BS:219-227; MGVM:52-60) [AGENT].

Client chờ nhận: `[3,true,_,rid]`, rồi 202 `gS:4, re:true` kèm phần riêng của game (bài của mình, bàn đang có, lượt, đồng hồ) ⇒
`onReconnect` (GBC:63-79). Không lộ lá úp của ghế khác: dòng ghế khác chỉ mang số lá (`rmC`), không `cs` (mục 9).

**Sunwin:** cmd 100 có `lr{rid,sid,gid}` (`TableFrames.LastRoom`, `TableFrames.cs:339-348`); phương ngữ đời B hiện KHÔNG gửi `lr`
(`SimmsJsonSocketDialect.cs:213-230`: "cổng chưa có bàn"). Đời B cần `lr{gid,rid,pwd}`: `gid` là gid client, `pwd` chuỗi (rỗng).

## 5. Một socket, không `sid`

Client đời B có MỘT địa chỉ socket card (`server_vg.card_game.uri`, GCM:809-828) và **không bao giờ đổi socket theo `sid`** [AGENT,
grep `serverID|\.sid\b` khắp mã chung và ba bundle]:
- `joinRoom` / `joinRoomAndBuyIn` bỏ đối số thứ 2 (GPM:369-386);
- `sid` của 315 vào `GamePlayManager.serverID` rồi chỉ được truyền vào chính các đối số bị bỏ đó (BS:283; CPM:419);
- `sid` của lời mời được lưu, không dùng; `zn`, `aid`, `inc` không bao giờ được so.

Sunwin thì khác: 313 trả `ri.sid` và trang mở socket của slot đó (`/ws/cardgame-s1…`), socket sảnh không nhận ghế
(`docs/THIET-KE-P6.md` §4.4, §5.9). ⇒ Trên đời B, socket card vừa là sảnh vừa là đường vào bàn. Cách server chịu ràng buộc này (slot
theo màu gamehost khi deploy): `THIET-KE-BAN-CHOI.md` §2. Các ô `sid` vẫn gửi (đời B bỏ qua).

## 6. gid

| gid client | Game | Mã chuẩn | Bản luật |
|---|---|---|---|
| 1 | Tiến Lên Đếm Lá (`tldl`) | **2001** (lead chung cấp 14/12; V583, B4) | `HeavyBombs` |
| 2 | Sâm Lốc (`samlocremake`) | 2002 (đã có, V572) | `PairStraights` |
| 11 | Tiến Lên Miền Nam (`tlmnremake`) | **3001** (lead chung cấp 14/12; V584, B5) | `StakeMultiples` |

Ô mang gid trên dây bàn:
- **vào** (gid client ⇒ mã chuẩn): `gid` của 300, 307, 308, 311 (và 313 nếu có);
- **ra** (mã chuẩn ⇒ gid client): `rs[].gid` của 300, `ri.gid` của 307/308/313, `lr.gid` của cmd 100.

202 không mang gid. gid client 2 KHÔNG BAO GIỜ được hiểu là mã chuẩn 2 (Sâm Sunwin) trên đời B. gid client không có trong bảng ⇒ coi như
game không phục vụ (như `SlotWireTable`, `backend/src/Platform.GameHost/Games/Slots/SlotWires.cs:55-99`).

## 7. So với Sunwin — tóm tắt

| Mục | Kết luận | Việc của khung chung |
|---|---|---|
| 300 lên (`aid` chuỗi) | khác kiểu `aid`, ta không đọc `aid` | không |
| 300 xuống | đủ ô | `rs[].gid` ra gid client |
| 307 không `b`, không `Mu` | đã xử | `ri.gid` ra gid client |
| 311 | **thiếu** | trả `b[]` |
| 308 có mật khẩu bắt buộc | Sunwin từ chối mọi mật khẩu | vá client V2 |
| 313 | đời B không gửi | không |
| khung 3 | trùng | không |
| khung 8 | client không gửi (§2.6) | không phục vụ |
| `[3]` trả lời | trùng | không |
| 315 đặt phòng, 316 huỷ (5/6/7) | trùng mọi ô; đời B không dùng `tfb` (§2.10) | đăng ký trên dây đời B (đã làm 15/12); game đóng chặn ở 315 và `[3]`, cả hai dây (gói A, 15/12) |
| `[4]` trả lời | khác ở "server lấy ghế kèm lời" | `t[2] = 2` theo phương ngữ |
| 202 `gS` đang chơi | **3 ⇒ 4** | theo phương ngữ |
| 202 `re` | **`1` ⇒ `true`** | theo phương ngữ |
| dòng ghế | **thiếu `As`, `pi`** | theo phương ngữ |
| 200, 203, 204, 5, 102, 1, 699, 106, 303 | trùng | không |
| cmd 100 `lr` | **thiếu** (phương ngữ đời B chưa gửi) | `lr{gid,rid,pwd}` |
| `sid` | đời B bỏ qua | slot: thiết kế §2 |
| đá khỏi bàn | đời B không có | không |

## 8. Hitclub khác gì

Trên dây bàn: **không khác** [AGENT, 233 cặp tệp]. Hai chỗ lệch không đổi byte nào:
- `joinRoomWithGameID(t, i, n, o)` thêm một đối số không dùng; khung gửi đi `[8,"Simms",roomId,pwd,gameID]` trùng Go88 (Hitclub GPM:387-393,
  `T632/PopupJoinRoom.ts:38`).
- Go88 đọc thêm `As.chip` ở 310/317 và cmd 100 (GC:279-290, 936-944; BS:287-299, 307); không chỗ nào dùng giá trị đó. Hitclub không đọc.
- Hitclub thêm `this.isDealCard = true;` khi chia ở Sâm (`T671/SamLocRemakeController.ts:516`): trạng thái giao diện cục bộ.

Ngoài bàn (không thuộc hợp đồng này): Go88 `WCH:546-549` thiếu `break` ở CODPAY2_SUCCESS (thanh toán).

## 9. Phần riêng Sâm, Đếm Lá, Miền Nam

Mã lá trùng Sunwin ở cả ba: `mã = (hạng−1)·4 + chất`, ♠0 ♣1 ♦2 ♥3, `−1` úp (`T604/GameCardSprite.ts:126-142`; `T062/GameCard.ts:12-21`)
[AGENT, hai lượt độc lập]. Client không tự sắp bài ⇒ server gửi đã sắp, như Sunwin. Phần ghi "KHÁC" là việc của các bước B2–B5.

### 9.1 Sâm (gid 2 ⇒ 2002)

Lệnh 700–706 trùng Sunwin (`T670/SamLocRemakeMessage.ts:1-10`; `backend/src/Platform.Protocol/SamLoc/SamLocWire.cs:15-23`). Lên: 704
`{ib:true}` báo Sâm, 704 `{ib:false}` huỷ báo, 705 `{cs}` đánh, 706 bỏ lượt (SLC:1141-1180). Khác:

| Mục | Đời B | Sunwin | Việc |
|---|---|---|---|
| cmd 1 | **nuốt cả hai nơi** (SLS:24 ghi đè popup; SLC:398-399) ⇒ câu từ chối không bao giờ hiện | hiện | vá client V3 |
| 202 vào lại | `re` so nghiêm `true`; dòng được chia cần `pi` (thiếu ⇒ không đếm được bỏ lượt, vòng mới ở mỗi lần bỏ lượt — SLC:304-312) | `re:1`, không `pi` | khung chung (7) |
| 703 chặt | tiền âm của người bị chặt hiện qua `fP.puid` + `fP.lm` (âm) (SLC:686-696) | không gửi; client Sunwin tự vẽ −mX | thêm `fP.puid`, `fP.lm` |
| 703 mở vòng `tP.ib` | so giá trị `1 == ib` | gửi khi true | trùng (true == 1) |
| 704 xuống `{uid}` | có xử ("Báo Sâm") | không gửi (báo qua `tP.ib`) | không bắt buộc |
| 701 `lt` | hiện bất kể dấu `mX` | client Sunwin lọc theo dấu | giữ (thiết kế §8) |
| `rfu`, `sm` | đọc ở cấp ngoài / theo dòng | không gửi | không gửi |
| bỏ lượt / thời gian | hết ván về chờ sau `tfeg + 1 s` (ăn trắng `+ 3 s`); 700 tới sớm hơn bị `endGame` muộn làm hỏng (SLC:958-959, 1025, 1066-1068) | pha kết quả 6,5 s / 11 s (`SamLocClock.cs:56-71`) | trùng (lề đủ) |

Nước client gửi được mà luật từ chối: một lá đè một heo đơn bằng lá của tứ quý (`T669/SamLocRemakeCardBlockHelper.ts:7-9` → `T669/SamLocRemakeRecommendCardsHelper.ts:41-42`; SLC:1163-1164) ⇒ từ chối không
thấy được (vá V3).

### 9.2 Tiến Lên Đếm Lá (gid 1 ⇒ 2001)

Lên 253 `{cs}`, 254 `{}` trùng Sunwin (`T735/TLDLRequestHandler.ts:28-40`; `backend/src/Platform.Protocol/TienLen/TienLenWire.cs:15-21`).
250 `cs, tP{uid}, lpi` trùng. 252 thường và ăn trắng trùng (`whR` 1–11, `T736/TLDLConstant.ts:89-102`: cùng thứ tự với
`InstantWinKind` 1–11 của `Games.TienLen`, B4 đã so). Khác (B4 đã làm, 15/12):

| Mục | Đời B | Sunwin | Việc |
|---|---|---|---|
| 251 `tP.uid` | đọc vô điều kiện (TLDL:591); `""` ⇒ TypeError | `""` nghĩa là không đổi lượt | không bao giờ gửi `""` (đã đúng: `TableWire.Uid` ném lỗi với id ≤ 0) |
| 251 `tP.pS` | đặt trạng thái ghế tới lượt (TLDL:591; `DANG_CO_LUOT` = 3, TLDL:29-34) | không gửi | gửi 3 trên dây đời B (`TienLenFrames.Played` / `Passed` theo dây) |
| 251 chặt | `fP.mX` (+) ở người chặt, `fP.lm` (âm) ở `fP.puid` (TLDL:585-597, 627-634) | chỉ `fP.mX` | thêm `fP.puid`, `fP.lm`. Số tiền là lượng chuyển ngay lúc chặt (`TienLenSettlement.TransferInUnits`): chặt nối chuyền của Đếm Lá trả người chặt cuối ⇒ lần chặt sau mang cả chuỗi tới lúc đó (2♥ bị chặt 6, chặt lại 6 + 14 = 20). Bản 1 của Sunwin: bằng giá chặt, byte không đổi |
| 202 | `gS:4`, `re:true`, dòng `As`, `pi`; `tft` tuỳ chọn (mặc định 20 s) | `gS:3`, `re:1` | khung chung (7) |
| pha kết quả | về chờ sau `tfeg + 1 s`; ăn trắng `tfeg + 3 s` (`i = 1, n = 0`, ăn trắng `n = i = 1.5`; chờ `tfeg + i + n`: TLDL:914-915, 1003, 1050-1052) | `TienLenClock.ResultPhase` 6,5 s, ăn trắng `InstantWinResultPhase` 11 s | trùng: lề 0,5 s (như Sâm đời B) và 3 s |
| cmd 1 | hiện `mgs` nguyên văn; không có danh mục mã lỗi | hiện | câu của `TienLenWords` dùng được |

### 9.3 Tiến Lên Miền Nam (gid 11 ⇒ 3001)

Như 9.2, cộng các mục dưới (B5 đã làm, 15/12). Client: `subgames/tlmnremake/scripts/T738/TLMNRemakeController.ts` của Go88 (Hitclub:
`T739`, giống hệt trừ dòng import); gid `TLMN = 11` ở `T642/MessageCardGameHandler.ts:91` (Hitclub `T643`, cùng dòng). Mã:
`backend/src/Platform.Protocol/TienLen/StakeMultiples/` (`StakeMultiplesWire`, `StakeMultiplesFrames`).

| Mục | Đời B | Trước B5 | B5 làm |
|---|---|---|---|
| người về giữa ván | 251 `pS:1`, `dCs` = lá cuối; `remainingCards` về 0; hạng = số ghế đã hết bài (TLMN:634-655, 1371-1378) | host ném lỗi với `PlaceTaken` / `NeverPlayedOut` | hai sự kiện không sinh khung: 251 thường của nước cuối đã đủ cho client |
| `fP.uid == tP.uid` khi đánh | client mở vòng mới (TLMN:625-633, 709-716) | khớp `CardsPlayed(seat→seat)` + `TrickReset` (`Round.cs:574-577`) | trùng |
| 🔴 client tự đoán vòng mới khi có người về | mở vòng khi `P ≥ N−2` và ghế kế có bài sau người về là `tP` (TLMN:639-650) | luật giữ nước của người về trên bàn (`Round.cs:613-620`, quyết định "Được chặt, người về vẫn trả"; ảnh luật không ghi) | **`nR`** ở cấp ngoài của **mọi** 251 (đánh hoặc bỏ lượt), chỉ ở 3001: `true` khi ghế ở `tP` được đánh tự do (`TrickReset` trong cùng bước), `false` ở mọi 251 khác; không khung nào khác mang `nR`. Client hôm nay không đọc ô này: **vá V1** mở vòng theo `nR: true` và thôi tự đoán — nhưng chỉ ở 251 CÓ `nR`: 251 thiếu `nR` thì bản vá vẫn đoán như cũ (bản ứng viên Go88 `6c6370ff7` / Hitclub `7c84fc633`, TLMN đã vá: 627, 661-680, 689, 706). Vì vậy server đánh dấu mọi 251 (lead cổng chốt (A) 15/12, sau e2e E4b; B5 ban đầu chỉ gửi `nR: true`) |
| 🔴 ghế cóng | client vẫn đếm ghế cóng là còn bài ⇒ chờ một lần bỏ lượt không bao giờ tới (bàn 4, đúng một ghế cóng) (TLMN:981-1002) | `Round.cs` bỏ qua ghế cóng | D3 = (a): cùng `nR` của vá V1 |
| 252 | đọc `fP{uid, dCs, m, mX, wI, lT}` và mỗi dòng `ps{uid, m, mX, cs, wI, lT}` (TLMN:1043-1199); **mọi dòng bắt buộc `cs`**, `dCs` khi `cs` rỗng; `wI` == số người ⇒ "Bét" (TLMN:887); thiếu `lT` ⇒ client tự đoán thối/cóng, `lT: 0` ⇒ không vẽ gì | `fP` = người nhất, `Finished` ném lỗi với dòng 0 lá (`TienLenFrames.cs:152-156`) | `StakeMultiplesFrames.Finished`: `fP` = **nước kết thúc ván** (`RoundOutcome.LastPlay` / `LastPlaySeat`) kèm `wI` của ghế đó và `lT: 0`; `ps` không có dòng của ghế `fP`; ghế đã về `cs: []` + `dCs: []`; hạng 1..n theo `Places`, ghế cóng sau mọi hạng theo số ghế tăng; `lT` ở **mọi** dòng: 1 cóng, 2 có trả thối (dòng quyết toán lý do `HeldRedTwo`…`HeldFourPairStraight`), 0 không |
| 252 ăn trắng | `whR` như 9.2; `lT` mỗi dòng | — | `StakeMultiplesFrames.InstantWin`: dòng 252 của `TienLenFrames.InstantWin` + `lT` (2 nếu người thua trả thối, 0 nếu không; người thắng 0; không bao giờ 1) |
| 4 đôi thông mở vòng | client cho gửi (TLMN:1283-1291) | từ chối `FourPairStraightLead` ⇒ câu `BadPlay` | câu riêng `TienLenWords.FourPairStraightMayNotLead` = "4 Đôi Thông không vô vòng tự do." (chữ ảnh luật) |
| `rfu` (251, 252) | đọc khi có (TLMN:610-613, 1066-1069) | không gửi | không gửi |
| hiệu ứng "đút mù" | rỗng (TLMN:965-967) | — | không |

## 10. Câu hỏi mở

Gom ở `THIET-KE-BAN-CHOI.md` §8: quyết định của lead (D1–D3, Q1 mức cược — chốt 14/12), vá client (V1–V3 lead đồng ý 14/12; V4 chỉ khi
e2e thấy).
