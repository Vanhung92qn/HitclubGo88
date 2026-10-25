# Hợp đồng "phòng nhà cái" trên zone Simms (`IHouseRoomGame`) — Xóc Đĩa thường (gid 9) và Bầu Cua thường (gid 12)

> Người viết: **server-58** (Xóc Đĩa). Lead (server-b6) duyệt hướng (A) ngày 2026-10-16: **MỘT** đường cắm cho mọi game nhà cái trên
> zone `"Simms"`, anh em với `IDualGame` của cổng Dual (`docs/HOP-DONG-DUAL.md`). Bầu Cua thường (server-69) cắm vào CÙNG đường đó trên
> socket riêng `ws_bc`. Phải được **lead + server-69 OK trước khi viết mã**. Mã đường cắm nằm trong `Realtime/**` (mã lead): server-58
> viết thành diff trên nhánh, lead soát kỹ trước khi thứ gì khác đặt lên nó.
>
> **Trạng thái 2026-10-16: ĐÃ DUYỆT.** Lead duyệt khung (68e9175) kèm 3 sửa: rid trong int32 (§2), đổi giữa bàn bài và phòng nhà cái
> qua thủ tục rời của bên cũ (§3, §6), đường `ws_bc` không bao giờ chạm bàn bài / sảnh bàn bài (§4, §5, §6) — lead OK 418cd0b. server-69
> OK cho gid 12 (Lobby chỉ 307; `sid` không dùng; LogIn Simms thường), kèm một chỉnh: `[5]` ngoài ngân sách theo luật `ZoneCommands` (§4).
> **Mã đường cắm (bước 5): lead DUYỆT 2026-10-16** — các chỗ khác bản phác §3 ghi ở §9 ("đều là cải tiến"), kèm hai ghi chú của lead.
>
> Nguồn client `C:\SourceCode\Client\assets\`: GPM = `lobby/_restored_scripts/r000/GamePlayManager.ts`, TVC/TLV/TIV =
> `base-tableview/_restored_scripts/r000/TableViewController.ts` / `TableListView.ts` / `TableItemView.ts`, XV =
> `xocdia/_restored_scripts/r000/XocDiaFullScreenGameView.ts`; Bầu Cua thường: dữ kiện server-69 tự đọc (BCFSGV, GNBCH, GNBCRH —
> `baucua/_restored_scripts/r000/…`). Server: SS/SR = `Platform.GameHost/Realtime/SocketSession.cs` / `SocketSession.Rooms.cs`.

## 1. Vì sao cần (sự thật nền)

- **Client của cả hai game là game "bàn" trên zone `"Simms"`**: vào bàn `[3,"Simms",rid,pwd]`, lệnh trong bàn `[5,"Simms",rid,{cmd,…}]`,
  rời `[4,"Simms",rid]` (GPM:94-102, 221-264). Xóc Đĩa thường chạy trên socket sảnh bài `MainWSURL` (`/ws/cardgame`, JSON hoặc
  MessagePack); Bầu Cua thường trên socket riêng `BCWSURL` (JSON) — server-69.
- **Khung bàn bài P6 không chứa được game nhà cái:** ván phải cân `ΣNet + Rake = 0` (không có tài khoản nhà cái), bàn cần ≥ 2 người,
  chỉ "chủ bàn bắt đầu" (Tables/TableActor.Round.cs:668-689, TableActor.cs:132, Abstractions/TableGame.cs:74-79; THIET-KE-P6
  §672-682 gọi game nhà-cái-là-một-bên là "ngoài mô hình").
- **Hôm nay** `[3]/[4]/[5]` trên `"Simms"` chỉ được xét trên host CÓ bàn và đi thẳng tới `ITableRooms` (SS:369-370; SR:192-411);
  zone `"Simms"` không có `ZoneRequest.Watches` (ZoneCommands.cs:93-94). `300` trả `rs:[]` cho gid không phục vụ.
- Bị loại: (B) uốn mô hình tiền của `ITableGame` (đụng seam đóng băng), (C) vá client sang socket Dual (viết lại đường truyền).

## 2. Mã phòng (`rid`) — tách bằng DẢI, không tra cứu

| Loại | Dải `rid` | Nguồn |
|---|---|---|
| bàn bài (id bàn) | `1 … 1.999.999.999` | id `game.card_table` < `TableWire.FirstPoolNumber` |
| hồ bàn bài (pool) | `2.000.000.000 …` (< ~2.002.100.000: gid·64·16·2 + … ≈ 2²¹) | `PoolNumber` (Tables/PoolNumber.cs) |
| **phòng nhà cái** | **`2.100.000.000 + gid × 10.000 + chỉ số`**, chỉ số `0 … 9.999`, gid `1 … 4.700` ⇒ `≤ 2.147.009.999 < 2³¹ − 1` | hợp đồng này (lead 2026-10-16: GIỮ trong int32) |

- `HouseRoomId.Is(rid)` ⇔ `2.100.000.000 ≤ rid ≤ 2.147.483.647`; `GameOf(rid) = (rid − 2,1e9) / 10.000`; `IndexOf(rid) = (rid − 2,1e9) %
  10.000`. Xóc Đĩa thường bàn đầu = `2.100.090.000`; Bầu Cua thường phòng chung = `2.100.120.000`.
- **Vì sao int32 (lead):** bàn và hồ chưa bao giờ vượt int32, nên chưa đường client nào từng chạy với rid > 2³¹ − 1 — một `rid | 0`, `>> 0`
  hay ô Int32 sẽ đổi phòng thành số âm, im lặng. Đã rà client (`lobby/…/GamePlayManager.ts`, `base-tableview/…/{TableViewController,
  TableListView, TableItemView, JoinTablePopup, CreateTablePopup}.ts`, `xocdia/…/XocDiaFullScreenGameView.ts`, `baucua/_restored_scripts`,
  `dual/`): KHÔNG có ép kiểu số nguyên nào trên rid/roomId (`| 0`, `>> 0`, `>>> 0`, `parseInt`, `Math.floor/trunc`, Int32). Chỗ duy nhất
  đổi chuỗi ra số là ô "số bàn" gõ tay: `JoinTablePopup.ts:48-49` lấy ký tự đầu làm `sid`, phần còn lại `+(…)` làm rid — số JS, không ép.
- 🔴 Hai chiều, test ghim ở các biên `1.999.999.999` / `2.000.000.000` (hồ) / `2.099.999.999` / `2.100.000.000` / `2.147.483.647`: một id
  bàn / số hồ **không bao giờ** là của game nhà cái; một `[5]` mang rid nhà cái **không bao giờ** tới `ITableRooms`, và ngược lại.
  `TableFrames.JoinAccepted` từ chối rid ≥ 2e9 ⇒ đường nhà cái có khung trả lời riêng (§4).

## 3. Giao diện game cài (`Platform.GameHost/Games/House/` — game-agnostic, như `Games/Dual/`)

```csharp
/// <summary>One house-banked game on zone "Simms" (docs/HOP-DONG-PHONG-NHA.md): its rooms are rids of its gid's range.</summary>
internal interface IHouseRoomGame
{
    long GameId { get; }                                   // the gid of its rids (§2) and of its lobby requests
    IReadOnlyList<HouseLobbyCommand> Lobby { get; }        // 300 / 307 / 308 of zone "Simms", plugin "channelPlugin", body.gid == GameId
    Task<HouseJoin> JoinAsync(HouseJoinRequest join, CancellationToken cancellationToken);   // [3] with a rid of its range
    Task<HouseLeave> LeaveAsync(HouseRoomBinding binding, CancellationToken cancellationToken); // [4] while bound to it
    IReadOnlyList<HouseRoomCommand> Commands { get; }      // [5] cmd → handler, declared as a ZoneCommand is (queue, per-player budget)
}

// HouseJoinRequest(Session session, long RoomId, string Password, IHouseRoomWatch Watch)
// HouseJoin = Joined(HouseRoomBinding) | Refused(string Words)        — words shown by the table list
// HouseLeave = Left | RefusedWhilePlaying                              — the game decides (its round, the player's bets)
// HouseRoomCommand(long Command, QueueClass Queue, RequestBudget? Budget, IHouseRoomCommandHandler Handler)
```

- **Watch theo socket:** `IHouseRoomWatch` = khuôn `XocDiaWatcher` (phiên bản / snapshot khi tụt / không bao giờ đóng socket vì tụt),
  lượt gửi chạy trong vòng làm việc của socket như `SeatWatch`; khung mã hoá MỘT lần mỗi bộ mã. Một socket tối đa **một** ràng buộc
  phòng (bàn bài HOẶC phòng nhà cái). 🔴 **Đổi từ cái này sang cái kia KHÔNG thả thẳng** (lead): vào phòng nhà cái khi đang ngồi bàn bài
  ⇒ đi qua thủ tục rời của KHUNG BÀN BÀI (`ITableRooms.LeaveAsync`), khung đó có thể từ chối khi một ván còn giữ tiền của ghế ⇒ `[3]`
  nhà cái trả `Refused` với chính câu của khung bàn bài; chiều ngược lại y vậy: `[3]` bàn bài khi đang ràng buộc phòng nhà cái ⇒ đi qua
  `IHouseRoomGame.LeaveAsync` (có thể từ chối khi đang chơi) ⇒ `[3]` bàn bài trả lời như khung bàn bài trả một lần vào bị từ chối.
- **Nhiều host:** phòng nhà cái phục vụ trên **MỌI host** và **mọi đường Simms** (sảnh, `cardgame-s1/s2`, `ws_bc`) — ván do một host
  giữ lease lái, người kể chạy ở mọi host tự đọc DB rồi kể cho socket của host mình (như Tứ Linh, HOP-DONG-DUAL L4). Không có slot,
  không có ghế trong `game.card_seat`, không có `lr` ở bản 1.

## 4. Định tuyến ở socket (diff `Realtime/**` — server-58 viết, lead soát)

| Khung | Điều kiện | Đi đâu / trả gì |
|---|---|---|
| `[6,"Simms","channelPlugin",{cmd:300\|307\|308, gid}]` | `gid` là game nhà cái đã đăng ký | `Lobby` của game đó (cùng ngân sách "lobby query" 10 rồi 1/s). Gid khác: như hôm nay (`TablePoolsCommand`, `NoTableYet`, `TableTileCommand`). |
| `[3,"Simms",rid,pwd]` | `HouseRoomId.Is(rid)` | game `GameOf(rid)`: `Joined` ⇒ `[3,true,0,rid,""]` rồi lượt đầu của watch là ảnh chụp CỦA GAME (Bầu Cua: trong 5 s); `Refused` ⇒ `[3,false,0,0,words]`; gid không đăng ký ⇒ `[3,false,0,0,"Phòng không tồn tại"]`. Ngân sách vào phòng theo người chơi (như `JoinBudget`). |
| `[3,"Simms",rid,pwd]` | không phải dải nhà cái | như hôm nay (`ITableRooms`, chỉ host có bàn). |
| `[4,"Simms",rid]` | socket đang ràng buộc phòng nhà cái — **bất kể rid** (Bầu Cua gửi `-1`, GNBCH:65-68) | `LeaveAsync`: `[4,true,0,0,0,""]` hoặc `[4,false,0,0,0,"Bạn không thể rời phòng khi đang chơi"]` (`TableFrames.LeaveAccepted` / `LeaveRefusedWhilePlaying`). Không ràng buộc gì và rid nhà cái ⇒ `[4,true,0,0,0,""]`. Còn lại: như hôm nay. |
| `[5,"Simms",rid,{cmd,…}]` | `HouseRoomId.Is(rid)` | chỉ khi socket ràng buộc ĐÚNG rid đó, cùng người chơi, `cmd` có trong `Commands` của game ⇒ ngân sách người chơi: trong ngân sách ⇒ handler; **ngoài ngân sách ⇒ như `ZoneCommands`** (server-69): handler có trả lời khi từ chối (bắt buộc với lệnh `Ordered` có ngân sách, §5) thì nó trả lời — Bầu Cua "Thao tác quá nhanh, vui lòng thử lại." — lệnh `Droppable` thì bỏ. Các trường hợp khác (không/sai ràng buộc, cmd lạ, chưa đăng nhập) ⇒ BỎ + đếm + một dòng debug, **không đóng socket**. **Không gộp, không khử trùng**: Bầu Cua gửi một 1101 cho MỖI cửa kể cả `v:0` (BCFSGV:202-229 — "đặt lại"/"x2" bắn 6 lệnh một lúc, vừa ngân sách 10) và game tự trả `{cmd:1,mgs:"Cược không hợp lệ"}`. |
| `[5,"Simms",rid,…]` | không phải dải nhà cái | như hôm nay (bàn bài). |

- `sid` trong dòng bàn / `ri` mà game nhà cái trả = **mã máy chủ của chính socket đang hỏi**: `0` trên đường sảnh, số slot trên
  `cardgame-s<slot>`, **mã riêng của đường** trên đường chỉ phòng nhà cái (`HousePath.ServerId`; `ws_bc` = 1012, lead 2026-10-16 —
  không bao giờ 0 hay slot bàn: get-bid đưa đúng mã đó làm `id` của đường) ⇒ `GamePlayManager.joinRoom` gửi `[3]` ngay trên socket đó,
  không đổi máy (GPM:94-103, 138-152). Đường cắm đưa giá trị này vào `HouseLobbyRequest`. (Bầu Cua: `sid` lưu nhưng không dùng — server-69.)
- LogOut / bị đá / đóng socket / ràng buộc mới ⇒ watch chết + game được báo (`Detached`); cược đã đặt vẫn nằm trong ván.
- Lệnh 100 lúc LogIn Simms: KHÔNG đổi (`lr` chỉ cho ghế bàn bài; phòng nhà cái bản 1 không có `lr`).
- 🔴 **Đường `ws_bc` (lead):** trên đường đó một `[3]/[4]/[5]` mang rid KHÔNG thuộc dải nhà cái, và `300/307/308` của gid KHÔNG gắn vào
  đường, **không bao giờ** tới `ITableRooms` hay sảnh bàn bài — xử như host không có bàn: `[3]` ⇒ `[3,false,0,0,"Phòng không tồn tại"]`,
  `[4]` ⇒ `[4,true,0,0,0,""]`, `[5]` ⇒ bỏ (một dòng debug), `300` ⇒ `rs:[]`, `307/308` ⇒ không có bàn (câu `NoTableYet`).

## 5. Kiểm khi khởi động (host không lên nếu sai — như `DualGateway`)

- Hai game nhà cái cùng gid; gid ngoài `1 … 9.999`; gid nhà cái trùng gid của một `ITableGame`.
- Lệnh `[5]` trùng trong một game; ngân sách theo người chơi mà không cần đăng nhập; lệnh `Ordered` có ngân sách mà handler không trả
  lời khi từ chối (luật `ZoneCommands` hiện có).
- Đường `ws_bc` chỉ gắn những game nhà cái được khai cho nó (bản 1: gid 12) — server-69 khai đường + `cardGameServer2{id,
  websocketEndpoint}` trong get-bid (`id` = `HousePath.ServerId` = 1012 ≠ 0 và ≠ slot bàn 1, 2) — và KHÔNG gắn bàn bài lẫn sảnh bàn bài (§4).
- `HousePath.ServerId` ≤ 0 hoặc hai đường cùng một mã ⇒ host không lên.
- gid nhà cái ngoài `1 … 4.700` (dải §2) ⇒ host không lên.

## 6. Test bắt buộc (tối thiểu)

- Dải rid hai chiều (id bàn, số hồ, rid nhà cái — các biên ở §2); `[5]` nhà cái không tới `ITableRooms` và `[5]` bàn không tới game
  nhà cái (host CÓ bàn và host KHÔNG có bàn).
- Đổi ràng buộc hai chiều: đang ngồi bàn bài (ván giữ tiền ghế) mà vào phòng nhà cái ⇒ `[3]` từ chối bằng câu của khung bàn bài, ghế
  còn nguyên; đang ở phòng nhà cái (đang chơi) mà vào bàn bài ⇒ từ chối, ràng buộc nhà cái còn nguyên; cả hai khi được phép ⇒ cái cũ
  rời đúng thủ tục rồi mới ràng buộc cái mới.
- Đường `ws_bc`: `[3]/[4]/[5]` rid bàn bài và `300/307/308` gid không gắn ⇒ không tới `ITableRooms`/sảnh bàn bài (trả như host không có bàn).
- `[3]` nhà cái: trả lời trước, ảnh chụp ngay sau (thứ tự trên dây); từ chối có chữ; gid lạ.
- `[4]` rid `-1` khi đang ràng buộc ⇒ tới đúng game; đang chơi ⇒ câu từ chối duy nhất client biết.
- 1101 `v:0` đi qua nguyên vẹn (không gộp); ngoài ngân sách ⇒ bỏ, không đóng.
- Khởi động từ chối các cấu hình sai §5. Khung vàng `[3]`/`[4]` JSON + MessagePack.

## 7. Phần của từng game (không thuộc hợp đồng đường cắm)

- **Xóc Đĩa thường (gid 9, server-58)** — chủ dự án chốt 2026-10-16: **bàn cố định theo mức** (100 / 1K / 5K / 10K / 50K / 100K, mỗi
  mức một bàn, luôn chạy ván, 50 chỗ); "Tạo bàn" / "Chơi nhanh" đưa vào bàn sẵn có của mức; **bàn ảo như Tứ Linh**; **sửa lỗi soi cầu**
  (client); 6 cửa, không MD5; lợi thế 1% như Tứ Linh. Nhãn tỷ lệ trên ảnh (1:16 / 1:4): chủ dự án quyết GIỮ — lead và server-58 đã
  nêu lệch hiển thị (xem THIET-KE-XOC-DIA). Khung trong bàn (202/200/900/901/904/907/908/1105/1106/205/310…) ở hợp đồng riêng của game.
- **Bầu Cua thường (gid 12, server-69)** — MỘT phòng chung, 307 luôn trả cùng rid, luật + tiền như Lộc Thú, bàn ảo, không hũ; khung
  1100/1101/1103/1104/… của game.

## 8. Thứ tự (lead chốt 2026-10-16)

1. Hợp đồng này → lead + server-69 OK. 2. Tách Tứ Linh sang `Games/XocDia/TuLinh/` (đổi tên, KHÔNG đổi hành vi) — commit riêng, lên
production trước mọi mã Classic. 3. Bộ lưu ván nhận gid. 4. Nhu cầu migration (`xocdia_round.room` cho bàn gid 9, `xocdia_chat.game_id`,
P7b V024 "mới nhất theo (game_id, room)") gửi lead — lead dựng lại 5 hàm P7b. 5. Diff đường cắm (nhánh riêng, lead soát). 6. Xóc Đĩa
thường; server-69 cắm gid 12 sau bước 5.

## 9. Đường cắm như đã viết (bước 5, nhánh `xocdia/house-seam`) — chỗ khác bản phác §3

Mã: `Platform.Protocol/House/` (`HouseRoomId`, `HouseFrames`), `Platform.GameHost/Games/House/` (`IHouseRoomGame` + kiểu đi kèm,
`HouseRooms` = kiểm khởi động §5 + tra cứu, `HousePath`, `AddHouseRooms()`), `Realtime/SocketSession.Houses.cs` (định tuyến),
`Realtime/HouseSocketPaths.cs` (đường chỉ phòng nhà cái), và vài chỗ nối trong `SocketSession.cs` / `SocketSession.Rooms.cs` /
`ZoneCommands.cs` / `SocketServices.cs` / `RealtimeEndpoints.cs`. Không có game nhà cái nào đăng ký ⇒ zone "Simms" y như trước.

- **Watch là của GAME** (khuôn watcher Tứ Linh: `IZoneWatch`, phiên bản, ảnh chụp thay cho phần tụt, không đóng socket vì tụt) — thay
  cho `IHouseRoomWatch` trong bản phác: `HouseJoinRequest(Session, RoomId, Password, IHouseRoomSocket Socket)`, game trả
  `HouseJoin.Joined(new HouseRoomBinding(rid, playerId, watch))`. `IHouseRoomSocket { PushCodec; Waiting(watch) }` = phía socket: một
  lượt của vòng làm việc lấy hết những gì chờ trong watch (`TakeAsync`, rồi `Queued`) — CHỈ khi watch đó là của ràng buộc hiện tại;
  ràng buộc cũ thì watch đã bị `Dispose` và lượt không lấy gì. Trả lời `[3,true,0,rid,""]` vào hàng gửi TRƯỚC lượt ảnh chụp.
- **`Detached(binding)`** có trong giao diện (§4: "game được báo"): sau `Left`, khi đăng xuất / bị đá / đăng nhập login khác / socket
  đóng / ràng buộc mới — watch đã `Dispose`; một lần mỗi ràng buộc; game bỏ qua ràng buộc nó không còn giữ.
- **Sảnh:** `HouseLobbyCommand(Command ∈ {300, 307, 308}, IHouseLobbyHandler)`; handler có `HandleAsync(HouseLobbyRequest)` và
  `Refuse(HouseLobbyRequest, Unserved)` (trả lời hoặc null để bỏ — 307/308 nên trả lời: lớp phủ không hạn chờ).
  `HouseLobbyRequest(ZoneRequest Request, long ServerId)`; `ZoneRequest` thêm `ServerId` = slot trên `cardgame-s<slot>`, 0 nơi khác.
  Cách chờ + ngân sách của 300/307/308 vẫn là của sảnh (gid nào cũng vậy): 300/307 Foldable "lobby query"; 308 Ordered "table tile" trên
  host có bàn, Foldable "lobby query" nơi khác. Lệnh sảnh của gid mà game không khai ⇒ như game không có bàn.
- **Lệnh trong phòng:** `HouseRoomCommand(Command, Queue, Budget?, IHouseRoomCommandHandler)`; ngân sách LUÔN theo người chơi;
  ngoài ngân sách ⇒ `IHouseRoomCommandRefusal.Refuse(request)` nếu handler có, không thì bỏ. `HouseRoomRequest(Session, Binding,
  Body, Codec, Connection, Logger, ReadAt).Reply(frame)`. Đếm chung `realtime.room.commands` (cùng nhãn kết cục với bàn bài).
- **Ngân sách vào / rời:** `house.join` và `house.leave` theo người chơi, 4 rồi 1/s (riêng với `table.join` / `table.leave`). Vào quá
  ngân sách ⇒ `[3,false,0,0,"Hệ thống đang bận, vui lòng thử lại."]` (`TableWords.Busy`); rời quá ngân sách ⇒ đóng socket (như bàn bài, không bao giờ từ chối bằng câu khác).
- **Đổi ràng buộc:** thêm trường hợp phòng nhà cái → phòng nhà cái KHÁC: đi qua `LeaveAsync` của phòng cũ (từ chối ⇒ `[3,false,0,0,
  "Bạn không thể rời phòng khi đang chơi"]`); cùng phòng (vào lại) ⇒ không rời, ràng buộc mới thay ràng buộc cũ. Rời ghế bàn bài để vào
  phòng nhà cái mà bàn không trả lời kịp ⇒ đóng socket (như khi rời bàn đó).
- **Đường chỉ phòng nhà cái (`ws_bc`):** game khai `services.AddSingleton(new HousePath("<endpoint>", new HashSet<long> { gid }, serverId))`;
  host dựng cho đường đó MỘT bảng lệnh riêng (`ZoneCommands.ForHousePath`: lệnh sảnh như host không có bàn + 300/307/308 của các game
  của đường) và phiên trên đường đó không có `RoomServices` ⇒ cấu trúc không thể chạm bàn bài / sảnh bàn bài. Tên đường trùng một đường
  host đã phục vụ ⇒ host không lên. server-69: khai `HousePath` + get-bid `cardGameServer2`.
- **Rời TRƯỚC, vào SAU (lead, khi duyệt):** đổi bàn bài → phòng nhà cái (hay nhà cái → nhà cái khác) thì ràng buộc cũ rời trước rồi
  mới hỏi game vào; game mới mà từ chối thì người chơi KHÔNG ở phòng nào — chấp nhận được, vì lần rời cũ chỉ thành khi không còn gì
  đang đặt (bàn từ chối khi ván giữ tiền ghế; game từ chối khi người chơi đang chơi).
- **Lỗi của game thì nổ to (lead, khi duyệt):** game trả lời vào / rời bằng thứ nó không được trả, hay ràng buộc sai phòng / sai người
  chơi ⇒ ném ngoại lệ ⇒ socket đóng (1011, một dòng Error) — một lỗi của game lộ ra ngay, không im lặng.
- **Host không có bàn bài:** khung phòng của rid bàn bài vẫn bị bỏ qua (một dòng debug) như trước; phòng nhà cái vẫn phục vụ.
- Test: `tests/Platform.GameHost.Tests/House/` — `HouseRoomIdTests` (biên dải + khung vàng hai bộ mã), `HouseRoomsTests` (kiểm khởi
  động), `HouseRoomRoutingTests` (trên host thật: biên định tuyến hai chiều, thứ tự trả lời → ảnh chụp, lệnh không gộp, ngân sách, rời
  rid −1, đổi ràng buộc hai chiều + nhà cái → nhà cái, kết thúc ràng buộc, sảnh với `sid`, đường `ws_bc`, host không bàn).
