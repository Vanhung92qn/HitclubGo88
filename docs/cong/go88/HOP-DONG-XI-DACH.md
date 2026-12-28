# Hợp đồng dây — Xì Dách đời B (Go88, Hitclub; gid client 7994 → mã chuẩn 2422)

Ngày: 2026-12-16 · Trạng thái: **ĐÃ XÂY** (bước X4 của [`../THIET-KE-XI-DACH-DOI-B.md`](../THIET-KE-XI-DACH-DOI-B.md)); server làm theo hợp
đồng này, các chỗ phải tự quyết ghi ở §11. Chưa chạy với client thật (E2E chưa chạy) — dây của bundle `ktek_rng_7994` ("Xì Dách AutoDrawTo21", mã chuẩn 2422), bản thứ hai của họ `XiDach` bên cạnh Xì Hoàng Gia 422
(client 3966, Sunwin).

**Cửa:** 7994 cắm vào cửa cc30 sẵn có (lead cổng chốt 2026-12-16). **GIỮ lớp vận chuyển cc30** (`Cc30Hosting`, `Cc30Connection`,
`Cc30Session`): nó không còn là "mã chỉ Sunwin" mà là cửa của game đời B này; đợt dọn mã Sunwin sau này không được gỡ nó. Token là chữ
ký socket của sảnh (`sg_…`), đọc qua `ICc30Dialect` (bước X3; §6).

Mục lục: 0 Luật cứng · 1 Phiên socket · 2 Sảnh · 3 Mô hình bàn/người chơi · 4 Lệnh lên · 5 Lỗi · 6 REST · 7 Nhịp client áp đặt ·
8 Trả lời §11 của thiết kế · 9 Đối chiếu W1–W15 · 10 Câu chưa rõ · 11 Quyết định của server (X4)

**Nguồn:** client Go88 `C:\Hitclubgo88\Client\go88-m1\assets\` (chỉ đọc). Ký hiệu: không đánh dấu = người lập đã mở dòng đó ngày 2026-12-16;
**[SUY]** = rút từ mã đã đọc, chưa chạy thử. Mâu thuẫn với thiết kế: mã thắng, ghi ở mục 9.

Viết tắt. Gốc `assets/scripts/`:

| Viết tắt | Tệp | Viết tắt | Tệp |
|---|---|---|---|
| GN | `T240/game-network.js` | GS | `T456/gameState7994.js` |
| KNS | `T205/ktNetworkGameState.js` | CFG | `T456/config7994.js` |
| CARD | `T208/ktBaseCard.js` | SR | `T256/serviceRest.js` |

Gốc `assets/subgames/ktek_rng_7994/scripts/`:

| Viết tắt | Tệp | Viết tắt | Tệp |
|---|---|---|---|
| KI | `T205/ktIndex.js` | IDX | `T453/Index7994.js` |
| KCP | `T206/ktCurrentPlayer.js` | KPM | `T206/ktPublicModel.js` |
| KT | `T206/ktTable.js` | PLY | `T206/ktPlayer.js` |
| DLG | `T208/ktDialogMessage.js` | RL | `T208/ktRoomList.js` |
| PVM | `T454/G7994PlayerViewManager.js` | PSET | `T454/PopupSetting7994.js` |
| RD | `T454/G7994RoomDetail.js` | HIS | `T454/G7994DialogHistory.js` |
| TOP | `T454/G7994DialogTopWiner.js` | TI | `T454/G7994GameTableInfo.js` |
| CMD | `T455/g7994CommandManager.js` | HSET | `T455/ktHistorySetting.js` |
| GAME | `T457/g7994Game.js` | CUR | `T457/g7994CurrentPlayer.js` |
| TBL | `T457/g7994Table.js` | PM | `T457/g7994PlayerModel.js` |
| DST · PST · FST | `T458/g7994DealState.js` · `…PlayingState.js` · `…FinishState.js` | WST · SM | `T458/g7994WaitingState.js` · `…StateMachine.js` |

Scene game: `KtekGames/cc-release-rng/cc-xi-dealer-7994/R7994L.fire` (`R7994.fire` chỉ là màn tải).

---

## 0. Luật cứng (vi phạm là client treo, ném lỗi JS, hoặc lộ bài)

| # | Luật | Nguồn |
|---|---|---|
| L1 | Mọi khung của game mang `sid = "7994"`; số dư mang `sid = "wallet-service-id"` | GN:1488-1495; KNS:106-144; GN:543-560 |
| L2 | Mỗi khung có `eid` khác nhau (client bỏ khung trùng `eid` trong 1.000 khung cuối) và `da` không rỗng | GN:24-53, :451-456 |
| L3 | Mọi lệnh có trả lời: trả đúng `data.commandId` của lệnh, hoặc `error-pushed` có `commandId`; quá hạn ⇒ PANIC ⇒ `glt` | KNS:391-420 |
| L4 | Mỗi khung người chơi phải có `cs` (mã 0, 4–11) và `ac` hoặc `le` (ở pha 4, 5, 7, 8 thiếu cả hai là ném lỗi JS) | KNS:1210-1230; GAME:173-180, :424 |
| L5 | `version` số nguyên tăng ngặt, hai chuỗi riêng: khung bàn và khung người chơi. Sau PANIC bàn phải ≥ 1 | KPM:173-221 |
| L6 | Có kết quả ⇒ khung pha 9 đầu tiên và khung pha 10 đầu tiên phải mang đủ `ps` (+ `ws` không rỗng ở pha 10); khung sau của cùng pha bị bỏ qua | GAME:268-323; FST:488 |
| L7 | Không gửi mã lá, `score`, `cardStrength`, `winLose` hay kết quả cửa phụ của tay chưa lật (client ghi lặng vào lá úp) | PLY:196-219; PVM:321-364 |
| L8 | `displayName`, `avatar`, `tableId`, `externalId` không chứa `:` `,` `;` `\|` (mọi chuỗi đều tách bằng các dấu này) | GS:280-334; KI:673-689 |
| L9 | Lỗi đi bằng `error-pushed` (`erp`); `ep` không được ánh xạ ở client này ⇒ client không nghe | GN:375-381 |
| L10 | Mã lỗi là chuỗi (client gọi `.replace`) | KI:264-272 |

---

## 1. Phiên socket (thư viện GN)

### 1.1 Phong bì — cửa cc30 đã làm (`Platform.Protocol/Cc30/Cc30Envelope.cs:16-45`)

| Chiều | Dạng | Client đọc | Nguồn |
|---|---|---|---|
| Xuống | `{id, v:"v4", da:{ev, ch, svt, sid, eid, da}}` (XOR khoá `socket-info`) | `{messageId:id, data:{event:ev, svt, serviceId:sid, eventId:eid, data:da, channelType:ch}}` | GN:1723-1745 |
| Lên | gói `q52`: `{id, da:{ev, da, v: version‖1}}`, XOR; kèm ack socket.io | — | GN:1895-1922, :1936-1964 |
| Ack | Server phải ack gói lên. Có ack ⇒ lệnh thôi chờ gửi lại; KHÔNG ack ⇒ gửi lại cùng payload (cùng `commandId`) tới `resendCount` lần | — | GN:311-347, :1210-1222 |
| Chống trùng | `messageId` (MessageManager) và `eventId` (Duplicate 1.000) | — | GN:1204-1207, :454-456 |
| `da` rỗng | bỏ khung | — | GN:453, :470 |

Tên viết tắt mà client tự đổi (GN:375-381): `jgr`→`client-join-game-result`, `sud`→`state-updated`, `spu`→`state-pushed`, `erp`→`error-pushed`,
`mep`→`message-pushed`. Mọi tên khác dùng nguyên (`state-update`, `multi-state-pushed`, `client-join-table-result`, `client-leave-table-result`…).

**Chú ý `state-updated` ≠ `state-update`:** `state-updated` (có "d") là khung trạng thái server đẩy; `state-update` (không "d") là **trả lời lệnh**
(rút, dằn, cược, cược phụ, chống non, sẵn sàng) — GS:170-172, :200-202, :574-576, :608-610, :642-644; KNS:891-893.

### 1.2 Định tuyến theo `sid`

| `sid` | Ai nghe | Nguồn |
|---|---|---|
| `"7994"` | game (KNS), đăng ký bằng `gameData.gameId` | KNS:86-106; CFG:8 |
| `"wallet-service-id"` | số dư: `wallet-updated`, `wud-pAmt`, `wud`, `state-pushed` | GN:515-532, :543-560 |
| `"0000"`, `"all"` | hệ thống: `user-logged-out`… | GN:524-527, :570-589 |

### 1.3 Kênh (`ch`) và presence

| Kênh client mở | Khi | Nguồn |
|---|---|---|
| `presence-7994` | vào sảnh | KNS:104, :1439 |
| `presence-7994-notify` | vào sảnh; mang sự kiện `"1"` = toast hệ thống | KNS:1454-1455, :1174-1182 |
| `presence-<tableId>` và `private-<userId>` | vào bàn; cửa phải nhận cả hai (`Cc30Connection.IsChannel`): đóng socket vì kênh sau thì client nối lại và mở lại mãi, màn chờ che bàn | KNS:1416-1420 |

- Client đổi `presence` → `p` rồi mở namespace `/<kênh>?token=…&sv=v5` (GN:1999-2015); `unSubscribe` GN:2016-2035.
- Ô `ch` chỉ được đọc ở hai chỗ, cả hai chỉ để **huỷ đồng hồ chờ**: `_waitToChangeStateEvent` so với `"precense"` (viết sai, KNS:1236-1241, :428-436),
  và `_listenToLeaveTableEvent(t)` so với `"private"` khi có hạn chờ (KNS:1105-1116).
- **Kết luận: giá trị `ch` không quyết định đúng sai.** Mọi khung người chơi có `cs` đều làm FSM đổi trạng thái (thẳng, hoặc qua `Resume` khi không
  được phép — KNS:1221-1227, bảng chuyển KNS:225-279); `onLeave*` gọi `_removeAllRemainingCommandAndEvent` ⇒ xoá mọi đồng hồ chờ
  (KNS:471-476, :1494-1590; GN:416-421). Đề xuất: khung chung bàn/sảnh `ch:"presence"`, khung riêng `ch:"private"` (như cc30). [SUY]
- `_isRightPredictStates` so `n.currentState` thô (KNS:452-469) — ô này không có trên dây (client tự đặt `currentState` sau khi parse, KNS:1658-1660) ⇒
  không bao giờ khớp; vô hại vì lý do trên.

### 1.4 Vào game

Lên: `client-join-game-request` `{serviceId:"7994", token, delay:0, commandId, fVer:1}` — gửi lại 3, chờ 15 s, quá hạn ⇒ DIE
(KNS:552-574; `commandId` GN:282-283; `fVer` KNS:391-392, GS:262-265).

Trả `client-join-game-result` (`jgr`), `sid "7994"`:

| Ô trong `da` | Bắt buộc | Client làm gì | Nguồn |
|---|---|---|---|
| `commandId` | có | huỷ đồng hồ 15 s | KNS:398-401 |
| `extendData` | có | thiếu ⇒ client chỉ ghi log, đứng màn tải | KNS:1294-1325 |
| `extendData.mdu {av, dn, eui, mn}` | có | avatar, tên, `externalId`, tiền ở sảnh; thiếu `mdu` ⇒ ném lỗi | KNS:1296-1302; KI:168-183 |
| `extendData.tableId` | khi người đang ngồi bàn | vào lại bàn: bàn = `da[tableId]`, người = `da[userId]` | KNS:1311-1316 |
| `"7994": {tl}` | khi không ngồi bàn | danh sách bàn (KHÔNG bọc `.data`) | KNS:1318-1321; KI:204-211 |
| `svt` (phong bì) | nên có | mốc tính thời gian pha | KNS:1293 |

- Gửi lại join-game từ sảnh (sau rời bàn, KNS:1457-1476): thiếu `"7994"` ⇒ `JSON.parse(JSON.stringify(undefined))` ném lỗi (KI:205); có
  `extendData.tableId` ⇒ DIE "WTF LEAVE/JOIN RULE" (KNS:1473-1476).
- `userId` (khoá `da[userId]`, kênh `private-`) là `data.userId` của REST đăng nhập; `externalId` (so ở `isCurrentPlayer`, `===`) là `pi[0]` của chính mình
  (KI:191-203; PLY:425-428). Đề xuất cùng một chuỗi. [SUY]

### 1.5 Mất mạng: PANIC / IDLE / DIE

| Sự kiện | Client làm | Nguồn |
|---|---|---|
| `connected` (mỗi lần nối lại), hoặc hết hạn chờ PANIC | `resetVersions()` (người −1, bàn 0); gửi `glt {serviceId, token}` (+`commandId`, `fVer`), gửi lại 3, chờ `multi-state-pushed` 30 s; hết hạn ⇒ IDLE | KNS:1164-1172, :948-967, :529-550; KI:250-251; KPM:173-176 |
| `multi-state-pushed` (có `commandId`) | `da[userId]` có `tableId` và có `da[tableId]` ⇒ vào lại bàn; nếu không ⇒ về sảnh bằng `da["7994"]` và tự bịa lỗi `79940027` (trừ khi đang rời bàn) | KNS:969-1010 |
| `state-updated` người chơi của bàn đang ngồi, trong PANIC | về NORMAL, cập nhật, đổi trạng thái | KNS:1184-1206 |
| IDLE: `connected`/`pong` | thử PANIC lại | KNS:1021-1035 |
| IDLE: `error-pushed`, mã cuối `"0099"` / `"0033"` (so **thô**, không bỏ tiền tố) | DIE bảo trì / bị đá | KNS:1036-1047 |
| ngắt socket 10 s / 15 s | toast mạng / hộp mất kết nối | GN:1818-1829 |
| `force-disconnect` | đóng hẳn | GN:1850-1857 |

### 1.6 Số dư, token, đăng xuất

| Khung | Dạng | Nguồn |
|---|---|---|
| `wallet-updated` / `state-pushed`, `sid "wallet-service-id"` | `da {amount, availableAmount, version}` (+ tuỳ chọn `pAmt, pAvaiAmt, pVer`); `version` nhỏ hơn bản đang giữ ⇒ bỏ | GN:515-532, :599-629 |
| `client-state-request` (lên, lúc nối) | `{serviceId:"wallet-service-id", objectId:userId, stateType:"wallet-type", token, commandId}` | GN:548-560 |
| `exTkn` (lên, mỗi 300 s, `sid "0000"`) | `{tkn, cId, sId:"0000"}` | GN:1160-1177 |
| `update-token` (sự kiện socket thô) | `{token}` ⇒ đổi token lệnh và query socket | GN:1763-1769, :1223-1226 |
| `user-logged-out` | màn "đăng nhập nơi khác" (bản phát hành, không iframe) | KNS:145-152; IDX:42-69 |

Tiền của mình trong bàn = `pi[4]` khi có ô đó (KCP:99-103). Tiền người khác: `money` = 0 hoặc vắng ⇒ giữ giá trị cũ; `numOfCards` = 0 cũng giữ giá trị cũ (PLY:133-153).

---

## 2. Sảnh

| Việc | Lên | Trả | Nguồn |
|---|---|---|---|
| Danh sách bàn (đẩy) | — | `state-updated`, `da = {"7994": {data: {stateType:"room", tl}}}`; thiếu `.data` ⇒ ném lỗi | KNS:1440-1452 |
| Danh sách bàn (trong `jgr`/`multi-state-pushed`) | — | `da["7994"] = {tl}` (không `.data`) | KNS:1318-1321, :999-1001 |
| Chơi nhanh | `client-quick-join-table-request {channelId:"", serviceId, token, delay:0}` — không mang mức cược | `client-join-table-result` | KNS:733-763; KI:592-595 |
| Vào bàn theo id | `client-join-table-with-id-request {channelId:"", tableId, serviceId, token, delay:0}` | `client-join-table-result` | KNS:700-731; KI:576-579 |
| Rời bàn | `client-leave-table-request {channelId:tableId, roomId, tableGroupId, tableId, serviceId, token, delay:0}` (`roomId`, `tableGroupId` không ai đặt ⇒ vắng trên dây [SUY]); chỉ gửi khi NORMAL | `client-leave-table-result` | KNS:835-868; KI:610-619 |
| Rời game | không gửi gì | — | KI:289-299 |

- **`tl`**: các bàn nối bằng `,`; mỗi bàn 7 ô nối bằng `:` — `tableId:betAmount:minAmount:currentSeat:capacity:isPrivate:isChangeHost`
  (`isPrivate` = `!!+ô`, `isChangeHost` rỗng ⇒ true) — KI:673-689. Mỗi lần là ảnh chụp đủ; bàn vắng trong ảnh bị gỡ (RL:42-161). Đầy khi
  `currentSeat ≥ capacity` (RL:42-161). `isPrivate` phải 0: hộp nhập mật khẩu và hộp tạo bàn không có trong scene (RD:28-58; quét `R7994L.fire`).
- **`client-join-table-result`** `da = {commandId, groupId: tableId, [tableId]: <bàn>, [userId]: <người, có tableId, pi, cs…>}`, `svt` ở phong bì
  (KNS:724-729 ⇒ `_onJoinTableSuccess(da[userId], da[da.groupId], svt)`, KNS:1397-1425). Ở sảnh client còn nghe khung này **không cần lệnh**
  và xử như `multi-state-pushed` (`da[userId].tableId`) — KNS:1484-1486. `tableId`, `userId`, `"7994"` chung một không gian khoá ⇒ không được trùng.
- **Từ chối vào bàn**: `error-pushed` có `commandId` (KNS:402-413). Mã: 0001 thiếu tiền, 0002 đang trong bàn, 0013 bàn không tồn tại (về sảnh), 0020 đầy.
- **`client-leave-table-result`**: lời gọi lệnh không làm gì (KNS:864-866); bộ nghe chung thấy `da` khác rỗng ⇒ `Resume` → `Lobby` không dữ liệu
  ⇒ client **tự gửi lại join-game** để lấy `tl` (KNS:1103-1124, :1457-1476). Server đá người (0027, 0035…) = gửi khung này không cần `commandId`
  + `error-pushed` để hiện hộp thoại.
- **Rời khi đang chơi**: trả `error-pushed` `0015` ⇒ client đánh dấu "đã đăng ký rời" + toast (DLG:115-130), rồi **tự gửi lại** lệnh rời khi
  `ac` có `ltb` (DLG:118-130). Server này không tự cho rời cuối ván: không cần, client đã giữ lời xin. [SUY: hành vi server gốc không thấy được]

---

## 3. Mô hình bàn / người chơi

### 3.1 Khung `state-updated` trong bàn

`da = {[tableId]: X}` hoặc `{[tableId]: {data: X}}`; `X.stateType` = `"table"` hoặc `"player"` (KNS:1074-1101). **Cả khung bàn lẫn khung
người chơi đều dùng khoá `tableId`** ⇒ một khung chỉ mang một trong hai. Khung người chơi (riêng từng người) gây đổi trạng thái FSM
(KNS:1247-1262); khung bàn chỉ cập nhật hiển thị.

### 3.2 Khung bàn (`stateType:"table"`)

| Ô | Dạng | Nguồn |
|---|---|---|
| `tableId` | chuỗi | KNS:1621-1625 |
| `version` | số nguyên (`parseInt`), chuỗi riêng | KNS:1625; KPM:199-221 |
| `tbi` | `tableNum:capacity:betAmount:minAmount:maxBetAmount` | KNS:1625-1632 |
| `ps` | danh sách người (3.4) | KNS:1633-1635 |
| `psId` | id phiên ván (3.8) | KNS:1625 |
| `rob` | các mức phỉnh `a,b,c…` (thiếu ⇒ cấu hình `CHIPS.rob` = `1000,…,50000000`) | KNS:1625; TBL:106; CFG:13 |
| `mxa` | trần theo cửa `gate:amt,…` (cửa 1, 2, 15–18; thiếu cửa ⇒ lùi về cửa 1) | GS:341-347; TBL:110-117 |
| `gr` | tỉ lệ theo cửa `gate:rate,…` | GS:348-354; TBL:119-126 |

`tbi[4]` (`maxBetAmount`) hiện ở nhãn bàn (TI:20-35); `gn` hiện làm tên ván (TI:26-28; GAME:134-136).

### 3.3 Khung người chơi (`stateType:"player"`) — gửi riêng cho từng người

| Ô | Dạng | Nghĩa | Nguồn |
|---|---|---|---|
| `tableId`, `version`, `gn` | chuỗi / số / chuỗi | `version` chuỗi riêng của người chơi | KNS:1645-1657 |
| `cs` | `code:startMs:nextMs` | pha (3.6) và mốc; thời gian chờ = `next − svt` (chỉ khi cả `svt`, `start`, `next` khác 0) | KNS:1210-1230, :1657-1661 |
| `inf` | 16 ô như `pi` | đọc trước, `pi` đè lên | KNS:1656, :1662-1667 |
| `pi` | 16 ô (3.4) | chính mình | KNS:1662-1667 |
| `ps` | danh sách 16 ô | mọi người trong bàn, gồm nhà cái và mình | KNS:1668-1670; KPM:190 |
| `psId` | chuỗi | id phiên ván | KNS:1662 |
| `ac` | `{cmds:"bt,sbt,…", prps?}` | lệnh được phép (3.7) | KNS:1671-1692; GS:244-278 |
| `le` | đối tượng | chép nguyên vào `lastEvent` (3.7) | KNS:1693-1697 |
| `pbds` | `gate\|bet;gate\|bet` | cửa phụ của mình, TỔNG; cửa chỉ 1 hoặc 2; **không `;` thừa cuối** (mục rỗng ⇒ cửa NaN ⇒ ném lỗi) | GS:479-488; CUR:364-373; TBL:192-202, :151-165 |
| `tbds` | `eui:gate\|bet;…,eui:…` | cửa phụ người khác; cửa 1/2 | GS:489-509; TBL:224-240 |
| `pbrs` | `gate\|status\|amount;` | kết quả cửa phụ của mình (`status "w"` = thắng) | GS:510-522; PM:113-116 |
| `tbrs` | `eui:gate\|status\|amount;…,` | kết quả cửa phụ người khác | GS:523-544 |
| `sc` (cấp ngoài) | `eui:x,` (ô sau `:` bắt buộc) | người mình **được đánh biên** | GS:418-421, :358-376; CUR:322-336, :356-360 |
| `ob` | `eui:gate\|bet\|status,` | đánh biên của mình lên `eui` (TỔNG) | GS:422-425; CUR:390-408; TBL:310-333 |
| `or` | như `ob` | kết quả đánh biên của mình (ô bet = tiền thắng) | GS:426-429; CUR:409-426 |
| `otb` | `eui:gate\|bet\|status,` | tổng người khác đánh biên lên `eui`; `eui` = mình ⇒ cửa 19; khác ⇒ cửa phải 1/2 (thực tế 2) | GS:430-433; TBL:335-366 |
| `otr` | `eui:winEui\|gate;status;amount_…,` | kết quả đánh biên của người khác | GS:434-458 |
| `ws` | `eui:wonAmount,` | tiền thắng mỗi người (pha 10) | GS:459-468; GAME:283-295 |
| `pp` | `eui:playing,` | `playing ≠ 0` ⇒ người đó có cược ván này | GS:469-478; TBL:173-184 |
| `adc` | `x:maxScore` | chống non của mình (3.7) | GS:545-547; CUR:484-498 |
| `svt` | phong bì | — | KNS:1086-1093 |

Ghi chú: ô `sc` cấp ngoài (danh sách đánh biên) khác chữ `sc` trong `ac.cmds` (= DẰN). Ô bet/gate đọc bằng `Number`, tiền là xu nguyên.

### 3.4 Chuỗi người chơi 16 ô (`pi`, `inf`, phần tử `ps`) — nối bằng `:`

| # | Ô | Kiểu | # | Ô | Kiểu |
|---|---|---|---|---|---|
| 0 | `externalId` | chuỗi | 8 | `isStand` | int |
| 1 | `displayName` | chuỗi | 9 | `numOfCards` | int |
| 2 | `avatar` | chuỗi (`"Avatar"+x` hoặc tên khung) | 10 | `cardList` | mã lá nối `;` (hoặc `,`) |
| 3 | `seatIndex` | int — **client bỏ qua**, tự xếp ghế | 11 | `isShowCards` | int |
| 4 | `money` | số | 12 | `score` | chuỗi (`"a/b"` được) |
| 5 | `isReady` | int (1 = có cược ván này) | 13 | `cardStrength` | chuỗi (3.11) |
| 6 | `isHost` | int (nhà cái = 1) | 14 | `winLose` | `Number` — rỗng = 0 = HOÀ |
| 7 | `betAmount` | số, TỔNG cửa chính | 15 | `wonAmount` | `Number`, rỗng ⇒ 0 |

Nguồn: GS:280-334; avatar `T208/ktBasePlayer.js:114-125`; seat KT:86-110, :219-221; TBL:133-136.
Ô cắt bớt (chuỗi ngắn hơn) ⇒ thuộc tính vắng (`undefined`), khác với ô rỗng (GS:285-331). `winLose`: 1 THẮNG, −1 THUA, 2 THẮNG×2, −2 THUA×2,
khác = HOÀ (PVM:375-404) ⇒ chưa có kết quả thì **cắt chuỗi còn 14 ô** (W10, đúng). Nhà cái: `isHost = 1`, `isReady = 1` (GAME:342-375 chỉ vẽ lá
cho người `isReady`). `ps` vắng một người ⇒ client gỡ người đó (KT:184-205); đổi `isHost` ⇒ đổi cái (KT:230-262).

### 3.5 Phiên bản

| Điều | Nguồn |
|---|---|
| Hai bộ đếm: người chơi bắt đầu −1, bàn −1; nhận khi `version > hiện tại`; `NaN` ⇒ luôn bỏ | KPM:20-21, :180-221 |
| Sau PANIC: người −1, bàn **0** ⇒ khung bàn sau nối lại phải `version ≥ 1` | KPM:173-176; KI:250-251 |
| Lúc mới vào (init) client gom tới khi có **ít nhất một khung bàn VÀ một khung người chơi** mới vẽ | KPM:117-172 |
| Khung bàn và khung người chơi trong `jgr`/`client-join-table-result`/`multi-state-pushed` cũng qua bộ đếm này | KNS:1403-1414 |

### 3.6 Pha (`cs` mã đầu) — GS:213-227; nhóm GS:228-242; FSM KNS:301-326

| Mã | Tên | Nhóm FSM | Client mong |
|---|---|---|---|
| 0 | INIT | InitGame | dọn bàn (GAME:153-172) |
| 4 | BETTING | WaitReady | `ac` có `bt` (+`sbt` nếu cho cửa phụ); `cs` có mốc ⇒ đồng hồ (GAME:173-191); phỉnh gửi mỗi 0,3 s (CMD:502-543) |
| 5 | END_BETTING | WaitReady | phỉnh chưa xác nhận bay về (WST:175-221) |
| 6 | DEAL | Deal | khung đầu: chia 2 lá cho mỗi người `isReady`/nhà cái; `pi[10]` của mình đủ đúng số lá (khác ⇒ "lỗi mạng") — GAME:192-230, :602-639 |
| 7 | PLAYER_DRAW | Playing | `ac` có `dc` (rút) / `sc` (dằn); lá mới qua `pi[9]`/`pi[10]` (GAME:231-267; PLY:230-276) |
| 8 | HOST_PLAY | Playing | lá nhà cái; lật từng tay khi xét (PST:184-346) |
| 9 | SHOW_RESULT | Finish | khung đầu: `ps` đủ ⇒ "xét hết" (FST:77-220) |
| 10 | FINISH | Finish | khung đầu: `ps` + `ws` ⇒ trả tiền (FST:221-503) |
| 11 | END_GAME | EndGame | xoá dữ liệu ván (GAME:324-337) |

Mã khác (1, 2, 3…) ⇒ không đổi trạng thái (KNS:1215-1227). Hạn chờ khung người chơi kế tiếp: `next − svt + 1000` ms, hoặc 5.000 ms nếu
không tính được (KNS:1232-1236); hết hạn ⇒ PANIC.

### 3.7 `ac` và `le`

- `ac.cmds`: chuỗi mã nối `,` (client gọi `.split`); mã: `ltb` rời, `bt` cược, `sbt` cửa phụ, `re` sẵn sàng, `pr` xét một, `pa` xét hết, `sg` bắt đầu,
  `dc` rút, `sdc` dừng rút, `sc` dằn, `rh` làm cái, `pwd` chơi với cái (GS:244-260). `ac.prps` = danh sách `externalId` được "xét" (GS:266-278; CUR:448-470).
  Server chỉ cần: `bt`, `sbt`, `dc`, `sc`, `ltb`. Nút dằn kiểm `STAND_CARD` = `sc` (CMD:569-578).
- `ac:{}` (không `cmds`) ⇒ xoá mọi nút (KCP:86-92, :151-177). `le.availableCommands` (tên đầy đủ, không ánh xạ) đè `ac` (KCP:87-91) — đừng gửi.
- Khi `cmds` có BETTING và có cược ván trước, client tự thêm `X2BET`, `REBET` (CUR:431-443).
- `le` đọc: `stateStartTime`/`stateNextTime` (GAME:180-181, :424), `wnb` cảnh báo ít tiền, `nAMM`/`notifyAddMoreMoney` mời nạp (GAME:138-151, :165-171),
  `bad` ⇒ hiện bong bóng "sẵn sàng tự rút" (CUR:478-482; `G7994NotifyAutoDrawCard.js:15-23`), `lob` ⇒ hoạt cảnh đánh biên của người khác
  `{k: {eui: "targetEui|x:amt,…"}}` (GS:394-416; TBL:269-307), `currentRound` (GAME:412-445, không ai nghe — mục 8).
- `adc`: tách `:`; có ≥ 2 phần ⇒ `maxScore = Number(phần 2)`; 1 phần ⇒ 0 = tắt; chỉ đọc khi `adc` khác rỗng (CUR:484-498) ⇒ báo "tắt" bằng `adc`
  không có `:` (vd. `"0"`), không được bỏ trống ô.

### 3.8 Ván mới

| Dấu hiệu | Client làm | Nguồn |
|---|---|---|
| `psId` khác `psId` đang giữ (cả hai khác rỗng) | `clearPlayingSession`, `clearGameData`, đổi phiên | GAME:90-114 |
| pha 11 | xoá dữ liệu ván | GAME:324-337 |
| `gn` đổi | chỉ đổi nhãn | GAME:134-136 |

`psId` = id phiên ván (`playSessionId`, KNS:1625, :1662). Mỗi ván một `psId` mới.

### 3.9 Ghế, sức chứa, nhà cái

| Điều | Nguồn |
|---|---|
| Ghế cục bộ: mình = 1, nhà cái = `capacity`, người khác ghế trống đầu tiên trong 2…capacity−1, hết chỗ ⇒ `capacity` (đè nhà cái) | KT:86-110, :219-221 |
| `capacity` ∈ {5, 7} (`tbi[1]`); bố cục 3/5/7 có thật trong scene (prefab `matrixPlayerInfo3/5/7`, `CardPos3P/5P/7P`) | CFG:192; PVM:19-23, :45-75 |
| capacity 5 ⇒ tối đa mình + 3 người + cái (người thứ 4 trùng ghế cái); capacity 7 ⇒ mình + 5 + cái | KT:99-108 [SUY] |
| Cửa đánh biên theo ghế: 2→15, 3→16, 4→17, 5→18 (ghế 6 không có); 19 = tiền người khác đánh biên lên mình | CUR:168-174, :92-167 |
| capacity 5: ghế 5 là cái ⇒ cửa 18 vô dụng; server không bao giờ liệt kê cái trong `sc` | CUR:322-336 [SUY] |

### 3.10 Mã lá và độ mạnh

- Mã: `A,2…9,M,J,Q,K` (`M` = 10) + chất `C,R,H,B` — 52 mã (CARD:7-10; HIS:12-15). Chất ↔ tên chất: không rõ (không ảnh hưởng điểm).
- `cardStrength` client biết: `POINT`, `BLACKJACK` (Xì Dách), `DOUBLE_ACES` (Xì Bàng), `FIVE_CARD` (Ngũ Linh), `BUSTED`/`OVER_POINT` (Quắc),
  `LOWER_POINT` (Non), `STAND` (PM:245-264; HIS:96-121; `_frompack/CardStrength.prefab`). Đặc biệt (Xì, Xì Bàng…) ⇒ ẩn điểm; `FIVE_CARD` hiện điểm, ẩn huy hiệu (PVM:347-361).

---

## 4. Lệnh lên — mọi lệnh tự có `commandId` (uuid) và `fVer:1`

| Lệnh (`ev`) | `da` | Gửi lại / trùng | Chờ | Trả server phải gửi | Nguồn |
|---|---|---|---|---|---|
| `client-join-game-request` | 1.4 | 3 / không | `client-join-game-result` 15 s ⇒ DIE | 1.4 | KNS:552-574 |
| `glt` | `{serviceId, token}` | 3 / không | `multi-state-pushed` 30 s ⇒ PANIC/IDLE | 1.5 | KNS:529-550 |
| `client-quick-join-table-request` | mục 2 | 3 / không | `client-join-table-result` 10 s ⇒ PANIC | mục 2 | KNS:733-763 |
| `client-join-table-with-id-request` | mục 2 | 3 / không | như trên | mục 2 | KNS:700-731 |
| `client-leave-table-request` | mục 2 | 3 / không | `client-leave-table-result` 10 s ⇒ PANIC (mã `reason_leave_tavle`) | mục 2 | KNS:835-868 |
| `client-betting-request` | `{channelId:tableId, tableId, betAmount: TỔNG cửa chính, serviceId, token, delay:0}` — **không `gn`** | 99 / có | `state-update` 5 s ⇒ PANIC | `state-update {commandId, [tableId]:<người>}` sau COMMIT | GS:585-617; CMD:502-518 |
| `client-sidebetting-request` | `{channelId:tableId, serviceId, tableId, bettingDetails:[…], token, gn}` — **có `gn`, không `delay`** | 99 / có | như trên | như trên | GS:619-651; IDX:110-134 |
| `client-draw-card-request` | `{channelId:tableId, tableId, serviceId, token, delay:0}` | 3 / không | như trên | như trên | GS:150-179; CMD:558-568 |
| `client-stop-draw-card-request` (DẰN) | như rút | 3 / không | như trên | như trên | GS:180-209; CMD:569-578 |
| `client-setting-auto-draw-card-request` | `{userId, enable, maxScore, serviceId, token, delay:0}`; tắt ⇒ `{enable:false}` không `maxScore` | 3 / không | như trên | như trên | GS:551-583; PSET:125-158 |
| `chat-message` | `{serviceId:"chat-service", token, chatServiceId:"7994", groupId:tableId, senderName, content:"<người gửi>:::<chữ>"}` (sid gói = `"7994"`) | 3 / không | không chờ | phát `chat-message {content}` (`sid "7994"`) cho bàn; hoặc `chat-event` | KNS:615-643, :1141-1162 |
| `client-player-ready-request`, `client-start-game-request`, `client-register-host-request`, `…play-with-dealer…`, xét | chỉ khi `ac` có `re`/`sg`/`rh`/`pwd`/`pr`/`pa` | 3 | `state-update` 5 s | **không bao giờ mời** (không gửi các mã đó) | KNS:870-934; GS:89-149, :653-718 |

`bettingDetails` (IDX:110-134), số tiền là TỔNG trên cửa (CUR:217-227):

| Phần tử | Nghĩa |
|---|---|
| `{type:1, betAmount}` | cửa phụ 1 = Cái Đôi (PST:272) |
| `{type:2, betAmount}` | cửa phụ 2 = Con Đôi (PST:277) |
| `{type:2, betAmount, externalId}` | **đánh biên** lên người `externalId` — phân biệt với Con Đôi chỉ bằng có `externalId` |

- Đánh biên chỉ cho người có `betAmount > 0` và có trong `sc` (IDX:115-122; CUR:322-336); gửi trong pha có `bt` (CMD:398-427, :524-533).
  Cửa phụ 1/2 cần `sbt` (CMD:376-397, :531-533).
- Cùng một nhịp 0,3 s client có thể bắn **hai lệnh liền** (chính rồi phụ); lệnh sau `clearRemainingCommand()` huỷ lần gửi lại của lệnh trước
  (GS:589, :623; GN:298-302) ⇒ mỗi lệnh phải được trả riêng theo `commandId` (L3).
- **Gửi lại**: chỉ khi socket không ack (GN:320-347); payload giữ nguyên ⇒ cùng `commandId` có thể tới lại sau khi nối (khoá chống trùng T1).
  Lệnh cược phụ mang `gn` ⇒ server từ chối `gn` cũ được; lệnh cược chính không có `gn`.
- Trả lời: bộ `registerOnce` của lệnh chạy ở khung `state-update` **đầu tiên**, không xét `commandId` (KNS:396) — nó chỉ gọi
  `_fireStateUpdateJoinedTable` (không đổi trạng thái). `commandId` chỉ dùng để huỷ đồng hồ (KNS:398-401).
- Kiểm phía client trước khi gửi (CMD:276-365): `2·chính + Σ cửa phụ/đánh biên > ví + đã xác nhận` ⇒ toast `0026`; vượt trần cửa (`mxa`,
  `tbi[4]`) ⇒ `0003`. Server vẫn phải tự kiểm.

---

## 5. Lỗi

Khung: `error-pushed` (`erp`), `sid "7994"`, `da = [{code, commandId?}, …]` (mảng; chấp nhận cả `da.commandId` — KNS:402-413).
Client đọc **phần tử cuối**, bỏ tiền tố `"7994"` bằng `.replace` (KI:264-272).

| Mã | Chữ (CFG:261-287, nguyên văn chữ hoa) | Client làm |
|---|---|---|
| 0001 | KHÔNG ĐỦ TIỀN VÀO BÀN | toast (CFG:288) |
| 0002 | ĐANG TRONG BÀN CHƠI | hộp thoại |
| 0003 | VƯỢT QUÁ MỨC CƯỢC CHO PHÉP | toast |
| 0009 | KHÔNG Ở TRONG GAME | hộp thoại |
| 0011 / 0012 / 0013 | KHÔNG TÌM THẤY PHÒNG / NHÓM / BÀN KHÔNG TỒN TẠI | 0013 ⇒ về sảnh (DLG:115-117) |
| 0015 | KHÔNG ĐƯỢC RỜI PHÒNG KHI VÁN CHƯA KẾT THÚC | đăng ký rời + toast (DLG:118-130) |
| 0016 | CHỦ BÀN DƯỚI 15 ĐIỂM | hộp thoại |
| 0017 / 0018 / 0019 (và 0014) | BỊ MỜI RA KHỎI PHÒNG (00xx) | hộp thoại rồi về sảnh (DLG:109-164) |
| 0020 | BÀN ĐÃ ĐẦY | toast |
| 0021 / 0022 | MẬT KHẨU KHÔNG ĐÚNG / KHÔNG CÓ MẬT KHẨU | 0022 toast |
| 0023 / 0024 | KHÔNG TÌM THẤY BÀI / BÀI KHÔNG ĐÚNG | hộp thoại |
| 0026 | CẦN CHỪA LẠI ĐỦ TIỀN ĐỂ CHUNG GẤP ĐÔI KHI CÁI XÌ BÀNG HOẶC NGŨ LINH | hộp thoại (client tự toast ở CMD) |
| 0027 | BỊ MỜI RA KHỎI BÀN DO KHÔNG CÓ THAO TÁC… | hộp thoại; IDX:70-83 ẩn hộp "bị đá" |
| 0035 | MỜI RA KHỎI BÀN DO KHÔNG ĐỦ TIỀN CƯỢC TỐI THIỂU | hộp thoại |
| 0039 | HỆ THỐNG ĐANG TỰ ĐỘNG RÚT BÀI | toast |
| 0099 | GAME TẠM DỪNG ĐỂ BẢO TRÌ… | hộp bảo trì (KI:273-274); ở IDLE ⇒ DIE (KNS:1040-1042) |
| 0034 | (không có chữ) | "lỗi mạng" (KI:275-276) |
| 0100 | (không có chữ) | hộp "bị khoá" (KI:277-278) |
| 0033 | (không có chữ) | chỉ ở IDLE ⇒ DIE KICK_OUT (KNS:1043-1045) |
| 0010 | (không có chữ) | khi đang rời bàn ⇒ về sảnh (CMD:154-158) |

- Mã không có trong bảng chữ ⇒ **không hiện gì** (DLG:113-115).
- Ở IDLE client so mã **thô** (`"0099"`, `"0033"`), không bỏ tiền tố (KNS:1040-1046) ⇒ đề xuất gửi mã **không tiền tố** (`"0099"`): cả hai chỗ đều
  hiểu (`.replace("7994","")` trên `"0099"` vô hại). [SUY]
- Không có mã nào làm phỉnh bay về: phỉnh chưa xác nhận tự về ở pha 5 (WST:175-191).
- `Cc30Session.LoginEnded` và `ICc30Game.RefuseBanned` mặc định gửi `ep` (`Cc30Session.cs:275-285`; `ICc30Game.cs:37-38`) ⇒ bản 7994 phải ghi
  đè để gửi `error-pushed` (L9).

---

## 6. REST — mọi đường tương đối theo `API_URL` (SR:174-226; GN:2481-2519)

| Lời gọi | Lên | Client đọc | Nguồn |
|---|---|---|---|
| POST `auth/token/login?v=4` (form-urlencoded) | `token` (token gốc localStorage), `device` (JSON) | thành công ⇔ `body.data.userId`; `data.v`: `"4"`/`"2"` ⇒ `userId` giải XOR, `"3"` ⇒ **không đặt** `userId`, khác/vắng ⇒ dùng nguyên; `token` (dùng cho lệnh và header), `displayName`, `currency`, `market` (mặc định `vn`), `walletType` (mặc định `["main"]`), `wallet`, `walletVersion`, `pWallet`, `walletInfos?`, `type` | GN:1050-1159 |
| GET `history/getUserHistory?gameId=ktc_7994&size=1&curPage=N`, header `Authorization: <token>` | — | `data.{totalPage, curPage, resultList[]}`; mỗi mục: `timeMilli`, `result[0].{gn, bettings‖betInfos:[{gateType 0/1/2, betAmount, winAmount(±)}], crossBetInfos:[{displayName, betAmount, winAmount}], player:{cards[], score, strength}, dealer:{…}, crossPlayers:[{displayName, cards, score, strength}]}` | HIS:190-209, :254-275, :288-397 |
| GET `action/7994/getTopWinnersInfo?size=10`, header `Authorization` | — | `data.winners[{rank, displayName, winAmount}]` | TOP:86-100, :125-156, :184-215 |
| POST JSON `history/update-settings` | `{bet_retention_time, clear_bet_history}` + `Authorization` | chỉ khi localStorage có `<displayName>KEY_SETTING_TIME_LSC` ⇒ thực tế không gọi | HSET:25-36, :88-135 |

- Lỗi HTTP ≠ 200 ⇒ `callbackErr` (SR:174-226): lịch sử ⇒ toast "kết nối kém" (HIS:213-216).
- `gateType` lịch sử: 0 = cửa chính, 1, 2 = cửa phụ theo thứ tự ô (HIS:310-322); `winAmount` có dấu (HIS:281-296). `cards` là mã lá (3.10).
- Cửa cc30 hiện có trả đăng nhập `{data:{walletType, languages, token, displayName, wallet, userId, walletVersion, avatar, type, pWallet, currency, market}}`,
  không có `v` (`Cc30Rest.cs:146-176`, `:258-270`) ⇒ hợp.
- **Đường đi (B2, lead cổng 2026-12-16, không vá client):** `API_URL ""` ⇒ ba lời gọi tương đối theo trang: `/auth/token/login`,
  `/history/getUserHistory`, `/action/7994/getTopWinnersInfo`. Cửa cổng (`deploy/portal/Caddyfile`, `@genbKtekRest`) viết lại sang
  `/cc30/…` giữ query, rồi tới game host; socket `/socket.io/*` đi `@genbCc30Socket`. Ghim: `DeployConsistencyTests.PortalCc30`.
- **Token:** lời gọi đăng nhập mang `token` = chữ ký socket của sảnh; cửa đời B đọc bằng `AuthenticateSocketAsync`, trả lại nguyên như
  đến, không gia hạn (`SimmsJsonCc30Dialect`); access token Sunwin bị từ chối 401 ở cửa đời B (`Cc30DoorTests`).

---

## 7. Nhịp client áp đặt (thời lượng hoạt cảnh tối thiểu)

| Bước | Thời lượng | Nguồn |
|---|---|---|
| Chia (pha 6) | `0,3·(2N − 1) + 0,6` s, N = số tay được chia (gồm cái) | DST:49-58 |
| Lật bài mình sau chia | 1 s | DST:97-109 |
| Lá thiếu bù | 2 s | PST:27-49 |
| Rút lá: mình/cái 0,5 s; người khác 0,01 + 0,25 + 0,25 s | PST:284-346 |
| Lật tay khi xét: lật 0,5 s, hiện kết quả 1,25 s (POINT 1 s) | PST:184-283 |
| Cửa phụ thắng ở pha 8 | 0,5 s | PST:152-169 |
| Xét hết (pha 9) | 4 × 0,4 = 1,6 s có cái (0,8 s không) | FST:77-220 |
| Kết thúc (pha 10) | 0,01 + 0,75 + 1,2 + 1 + 1 + 0,75 + 0,1 = 4,81 s | FST:221-503 |
| Phỉnh gửi | mỗi 0,3 s, dồn khi còn ≤ 2 s | CMD:502-543 |
| Chống non bong bóng | 3,5 s | `G7994NotifyAutoDrawCard.js:15-23` |
| Chat giãn | 2,5 s; cần ≥ 20.000 xu | CFG:256-260 |
| Hạn khung người chơi kế | `next − svt + 1` s (hoặc 5 s) | KNS:1232-1236 |
| Hạn trả lời lệnh | 5 s (`state-update`); vào bàn/rời 10 s; vào game 15 s; `glt` 30 s | mục 4 |

---

## 8. Trả lời các mục §11 của thiết kế

| Mục | Kết luận | Nguồn |
|---|---|---|
| Giá trị `ch` | Không quyết định: mọi khung người chơi có `cs` làm đổi trạng thái và xoá đồng hồ; `"precense"` không bao giờ phải gửi. Gửi `presence`/`private` như cc30 | KNS:1221-1227, :1236-1262, :471-476 |
| `inf` khác `pi` | Cùng 16 ô; `inf` đọc trước, `pi` đè từng ô. Không thấy chỗ nào dùng riêng `inf` ⇒ không cần gửi | KNS:1656-1667 |
| Ô đầu `adc` | Không đọc; chỉ đếm số phần và lấy phần 2 | CUR:484-498 |
| `psId` | Id phiên ván; đổi ⇒ ván mới | GAME:90-114; KNS:1625, :1662 |
| Bố cục 5 / 7 | Có thật: prefab `matrixPlayerInfo3/5/7` gắn ở component PVM trong `R7994L.fire`, mỗi uuid thấy một lần | PVM:19-23, :45-75 |
| `le.currentRound` | Phát `MODEL_GAME_UPDATE_ROUND`; không bộ nghe nào trong bundle 7994 ⇒ không tác dụng | GAME:412-445 |

---

## 9. Đối chiếu W1–W15 (`../THIET-KE-XI-DACH-DOI-B.md:77-93`)

| W | Kết luận | Sửa / bổ sung |
|---|---|---|
| W1 | Đúng | Thêm: bộ gọi lại chạy ở `state-update` đầu tiên bất kể `commandId`; khung người chơi `state-updated` nào tới trước cũng huỷ đồng hồ (mục 4) |
| W2 | Đúng một phần | Gửi lại **chỉ khi socket không ack**, không phải khi thiếu trả lời (GN:320-347). Mọi khung người chơi có `cs` cũng huỷ lần gửi lại đang chờ (KNS:471-476) |
| W3 | Thiếu | Cửa phụ và **đánh biên đi bằng lệnh riêng** `client-sidebetting-request` **có `gn`**, không `delay`; Con Đôi vs đánh biên phân biệt bằng `externalId` (IDX:110-134) |
| W4 | Đúng | Dằn = `client-stop-draw-card-request`, nút kiểm `sc` |
| W5 | Đúng | `adc` "tắt" phải là chuỗi không có `:`, không được trống (CUR:484-498) |
| W6 | Đúng | `ac:{}` xoá nút; đừng gửi `le.availableCommands` |
| W7 | Đúng | Thêm: lúc init cần cả khung bàn và khung người chơi mới vẽ (KPM:117-172) |
| W8 | Đúng | — |
| W9 | Đúng | Chỉ khi mình `isReady`; `numOfCards` phải khác 0 thì `cardList` mới được tách (GAME:126-128) |
| W10 | Đúng | — |
| W11 | Đúng | — |
| W12 | Đúng, thiếu | Mã gửi không tiền tố cho chắc (IDLE so thô); `ep` của `Cc30Session`/`ICc30Game` phải thay |
| W13 | Đúng | `pbds` không `;` thừa; cửa `pbds`/`tbds`/`otb` (người khác) chỉ 1/2, sai là ném lỗi |
| W14 | Đúng | capacity 5 = 4 nhà con + cái (người khác thứ 4 đè ghế cái); capacity 7 ghế 6 không đánh biên |
| W15 | Đúng | — |

Thêm ngoài W: khung bàn và khung người chơi cùng khoá `tableId` (một khung một loại, 3.1); `tl` hai cách bọc (mục 2); kết quả chỉ xử ở **khung
đầu** pha 9 và pha 10 (L6).

---

## 10. Câu chưa rõ

1. `isChangeHost` (ô 7 của `tl`): đọc nhưng không thấy dùng ở cửa chọn bàn — nghĩa không rõ; đề xuất `0`.
2. `currentSeat` của `tl` có tính nhà cái không: không rõ (chỉ so với `capacity` để báo đầy, RL:42-161). Server tính cả cái cho khớp `capacity` (§11).
3. `gr` (tỉ lệ cửa): `getRateByGate` không có lời gọi trong bundle ⇒ không rõ có hiển thị không.
4. Chữ trạng thái cửa phụ ngoài `"w"` (thua, hoà): không rõ; client chỉ so `"w"` (PM:113-116).
5. `le.lob` khoá ngoài `k` nghĩa gì: không rõ (client duyệt mọi khoá, GS:394-416).
6. Ô 2 của phần tử `sc`/`ob`/`otb` (`status`): đọc nhưng không thấy dùng cho `sc`; nghĩa không rõ.
7. Chất `C,R,H,B` ↔ tên chất: không rõ.
8. Ba mục rỗng trong `CardStrength.prefab`: không rõ.
9. `chat-event` (sự kiện socket thô) hay `chat-message` nên dùng cho chat bàn: client nghe cả hai (KNS:1141-1162); `chat-event` lấy `serviceId` từ
   `t.data.serviceId` (GN:1748-1762). Server dùng `chat-message` qua phong bì thường như cc30 (§11).
10. Nội dung `presence-7994-notify` / sự kiện `"1"` (toast hệ thống): dạng `da` không rõ ngoài việc chuyển thẳng cho `TOAST_SYSTEM` (KI:247-249).
11. Đường vào bàn qua `invitedTableId` (KNS:1330-1395, gửi thêm `bet`): nguồn `gameData.invitedTableId` không rõ; coi như không dùng.
12. Hành vi gốc server khi rời bàn giữa ván là [SUY]; ảnh/bắt gói không có. Server này: 0015, client tự gửi lại khi có `ltb` (§2).

---

## 11. Quyết định của server (X4, 2026-12-16)

Chỗ mã client không buộc một cách duy nhất; server chọn như sau. Mã: `Platform.Protocol/XiDach/AutoDrawTo21/`,
`Platform.GameHost/Games/XiDach/AutoDrawTo21/`. Bài kiểm: `XiDachAutoDrawTo21FramesTests`, `XiDachAutoDrawTo21ViewTests`,
`XiDachAutoDrawTo21GatewayTests` (host go88, PostgreSQL thật).

| Điều | Server làm | Vì sao |
|---|---|---|
| `tableId` | `"7994T"` + số bàn 6 chữ số (`7994T000008`) | Chung không gian khoá với `userId` (toàn số) và `"7994"` (§2): chữ `T` tách khỏi mọi id người chơi |
| Nhà cái | Một dòng cuối `ps`: id `-1`, `isHost` 1, `isReady` 1, không tên, không tiền; không có trong `pi` | Client chỉ chia cho người `isReady` (GAME:342-375), tìm cái bằng `isHost` (KT:177-267) |
| Số ghế | Sức chứa bàn + 1 (cái): bàn 4 người ⇒ `tbi` ghế 5, `tl` ghế đã ngồi = số người + 1 | §3.9: `capacity` tính cả ghế cái |
| `psId` | id ván trong DB | Mỗi ván một `psId` mới (§3.8) |
| `ws` | Tiền ròng mỗi người của ván (trả về − cược − phần thua gấp đôi), từ khung pha 10 **đầu tiên** | W/L6: thiếu ở khung đầu thì client không vẽ kết quả |
| Dòng trước kết quả | 14 ô; 16 ô từ lúc lật bài của dòng đó | W10: ô `winLose` rỗng bị đọc là hoà |
| Bài người khác | Chỉ số lá; mã, điểm, độ mạnh, kết quả chỉ khi lật; "Dằn" (`STAND`) khi người đó dằn hoặc hết pha rút — bài tự dừng (quắc, 21, ngũ linh) trông như còn đang nghĩ | L7; quy tắc 17 |
| Bài mình | Mã lá từ khung chia đầu tiên (pha 6) | W9: client đếm lá khi chia |
| Chơi nhanh | Bàn có mức vào ≤ ví và còn ghế: đông nhất, rồi mức cược nhỏ nhất, rồi số bàn. Không bàn nào ví tới ⇒ `0001`; tới mà hết ghế ⇒ `0020` | [SUY] luật gốc không thấy; lệnh không mang mức cược (§2) |
| Bàn mời ra | Ghế kết thúc mà người không xin rời: `client-leave-table-result` (không `commandId`) + `error-pushed 0027`; lệnh sau đó `0013` | §2 (server đá người); mã `0027` [SUY] |
| Hết phiên đăng nhập | `error-pushed 0033`, rồi đóng socket | Bundle không nghe `ep` (GN:375-381); so `0033` khi rảnh (KNS:1036-1047) |
| Cấm game | `error-pushed 0100` ở mọi lệnh đặt tiền: vào bàn (id, nhanh), cược, cược phụ | KI:277-278, :392-410 |
| `le` | Chỉ `bad` (chống non vừa rút hộ). Không gửi `lob`, `wnb`, `nAMM` | `wnb` ở 7994 là cảnh báo thiếu tiền, không phải "ngồi không"; `otb` đã cho chip đánh biên |
| Khung đẩy | Chỉ khung người chơi (`state-updated`); khung bàn đi kèm trả lời join, vào bàn, `glt` (cùng `version`) | KPM:117-172: client vẽ bàn khi có đủ một khung mỗi loại |
| Chat | `chat-message` trên kênh `/p-<tableId>`, `content` = `userId:::chữ`; 100 ký tự, 2 s một dòng; không giữ lịch sử | KI:580-587; KNS:1141-1162, :1417-1420; client không hỏi `get-chat-history` |
| Khách, bot | Không có. Bật `XiDach:AutoDrawTo21:Bots:Enabled` ⇒ host từ chối khởi động; góc nhìn ném lỗi nếu gặp khách | Khung chưa có dòng khách; nợ ghi ở NHAT-KY |
| Cổng | Hitclub và Go88 cùng dây ⇒ 2422 chạy ở cả hai (`WireDialects.GamesOf`) | §9 CLAUDE.md: công tắc của cổng, không rẽ nhánh theo tên |
| Game khác trên cửa | Socket cc30 của cổng đời B chỉ được giao game của cổng (`ICc30Dialect.Serves` = `WireDialects.GamesOf`: 2422). Lệnh nêu game cc30 khác mà host lắp cho dòng (Sicbo 3979, Xì Hoàng Gia 3966, Baccarat, slot…) không gặp game nào ⇒ bỏ qua, dù công tắc của nó mở. Cửa Sunwin vẫn phục vụ mọi game | `/socket.io/*` trên origin đời B tới thẳng cửa cc30 (Caddy `@genbCc30Socket`); DB cổng dựng mới có thể mở công tắc các game đó. Bài: `Cc30DoorTests.A_generation_B_door_serves_its_portals_own_game_alone` (soát của lead 16/12) |
| Chống non lạ | `maxScore` không phải số nguyên vừa `int`, hoặc bật mà không có `maxScore` ⇒ từ chối như 22: không ghi gì, trả cài đặt đã lưu. Tắt thì không cần `maxScore` | Trước đây cả hai bị lưu im lặng thành 16 (soát của lead 16/12) |

**Rủi ro còn lại (nợ):**

- **Cược ma** (soát của lead 16/12): chặn T1 chỉ nhớ `commandId` đã có dòng cược. Lần gửi đầu bị từ chối mà không ghi gì (sai pha, không
  có gì mới) rồi client gửi lại muộn sang pha cược của ván sau ⇒ thành cược mới ở ván đó. Tiền chỉ trừ một lần, nhưng người chơi thấy một
  cược mình tưởng đã hỏng. Thiết kế §8.8.
- Lệnh rút và dằn không mang `gn`. Gửi lại cùng `commandId` sau khi nối lại, tới muộn sang pha rút của ván sau, sẽ
được xử ở ván đó (khoá chống trùng tính theo ván). Chỉ xảy ra khi lần gửi lại tới muộn hơn khoảng cách giữa hai pha rút (≥ ~30 s: kết
thúc ván, pha cược 15 s, chia bài); client gửi lại cùng `commandId` cả sau khi nối lại (T1). Bản sửa cần một dấu ván trong lệnh hoặc khoá theo người.
