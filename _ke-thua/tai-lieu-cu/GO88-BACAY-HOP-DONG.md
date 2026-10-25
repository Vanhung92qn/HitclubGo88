# HỢP ĐỒNG GIAO THỨC — BA CÂY (CÀO RÙA) GO88

> Tài liệu gộp từ 5 bản rút trích đã qua kiểm chứng chéo, viết cho lập trình viên backend .NET 10 (`C:\Server\CardGame`).
> Mọi khẳng định kỹ thuật đều kèm bằng chứng `tệp.js:dòng` hoặc `capture t=<giây>`.
> Ngày chốt: 2026-09-20.

---

## 0. Phạm vi và cảnh báo phải đọc trước

### 0.1 Mục tiêu

Client Roy88 (`C:\Server\Client`, Cocos 2.4.10) sẽ **bê nguyên** game Ba Cây của Go88 sang. Giao diện, hiệu ứng, toạ độ, luồng hoạt động phải y hệt. Chỉ backend là mình tự viết. Tài liệu này là **hợp đồng dây**: client gửi gì, chờ gì, mọi mốc thời gian là bao nhiêu.

### 0.2 🔴 CẢNH BÁO ĐỘ TIN CẬY — ĐỌC KỸ

**Ba Cây trên server Go88 ĐÃ BỊ TẮT.** Bằng chứng:

- Tài khoản `gamedev6886` có **49.900 vàng** vào bàn `rid 180` (`CaoRua#0`, `mM = 100`) vẫn bị từ chối: `[3, false, 150, -1, "Bạn không đủ tiền vào phòng"]` — capture `go88-tk2` t=12151.24. Thử **8 lần ở 5 bàn** (180 ×4, 181, 182, 186, 187), lần nào cũng mã 150.
- Cùng phiên, vào bàn Mậu Binh `rid 53` thì OK ngay: `[3, true, 0, -1, null]` (t=860.861).
- Suốt ~4 giờ 18 phút bắt gói, **1.130 dòng phòng gid 15** đều có `uC = 0` — chưa từng có một người nào. Cùng lúc đó gid 5 (Liêng) đạt `uC = 9` (kín bàn), gid 4 (Mậu Binh) đạt `uC = 214`.
- `cmd 308` (tạo bàn gid 15) gửi lúc t=12163.951 **không có bất kỳ phản hồi nào** trong 44 giây sau đó, dù socket vẫn phục vụ bình thường (ping/pong + 4 vòng `cmd 300` đi về).
- Quét cả 2 tệp capture: **0 khung mang `cmd` 1500 / 1502 / 1503 / 1504**.

Hệ quả cho độ tin cậy của từng phần:

| Phần | Độ tin cậy | Nguồn |
|---|---|---|
| **Khung bàn chung** (202, 200, 204, 5, 205, 317, 300, 307, 308, 311, ping/pong, join/leave) | 🟢 **ĐÃ ĐO TRÊN DÂY** | 5 ván Mậu Binh thật trong `go88-tk2-20260919-204529.jsonl` |
| **4 lệnh riêng Ba Cây** (1500, 1502, 1503, 1504) | 🟡 **SUY TỪ CODE CLIENT** + loại suy sang Mậu Binh (600/602/607/603) | `BaCayController.js`, `BaCayMessage.js`, `CardGameCommonRequest.js` |
| **Hằng số, mã hoá lá bài, luật tính điểm, mốc hoạt cảnh** | 🟢 **CHẮC** — đọc thẳng code client | `BaCayController.js`, `GameCardSprite.js` |
| **T của `cmd 1500`, luật chia tiền, trần số vòng hoà** | 🔴 **CHƯA BIẾT** — xem mục 7 | — |

**Quy tắc đọc:** mọi bảng trong mục 3 (lệnh riêng Ba Cây) phải hiểu là *"hợp đồng suy ra từ code"*, không phải *"đã kiểm chứng trên dây"*.

### 0.3 Nguồn dữ liệu

| Nguồn | Đường dẫn | Ghi chú |
|---|---|---|
| Code Go88 dịch ngược (bản nâng 2.4.10) | `C:\Reverse\go88\assets\scripts\L00\*.js` | 🔴 CHỈ ĐỌC |
| Asset Ba Cây | `C:\Reverse\go88\assets\BaCay\` | 🔴 CHỈ ĐỌC |
| Bản gốc 2.1.3 để đối chiếu | `C:\Reverse\go88_reverse` | 🔴 CHỈ ĐỌC. 7 tệp Ba Cây **giống hệt từng byte** giữa hai bản |
| Bắt gói (có ván Mậu Binh thật) | `C:\Go88Capture\captures\go88-tk2-20260919-204529.jsonl` | t=0 ⇔ **20:45:29,4** (neo bằng `As.time` epoch trong `cmd 317`) |
| Bắt gói (sảnh Ba Cây) | `C:\Go88Capture\captures\go88-bacay-20260919-200218.jsonl` | t=0 ⇔ 20:02:18 (neo bằng 56 bản ghi HTTP `{"data":{"time":epoch}}`) |

---

## 1. Định danh và hằng số bắt buộc

| Hằng | Giá trị | Bằng chứng |
|---|---|---|
| GameID (số) | **15** | `MessageCardGameHandler.js:87` (`GAME.BACAY`) |
| GameID (chuỗi) | **`vgcg_15`** | `MessageCardGameHandler.js:133` |
| Tên hiển thị trong sảnh | **`CaoRua`** | `LobbyConstants.js:128` |
| Tên hiển thị trong bàn | **`Cào Rùa`** | `BaCayController.js:1368-1370` (`getNameGame`) |
| Tag log | **`caorua`** | `BaCayController.js:220-222` |
| Zone WebSocket | **`Simms`** (luôn luôn) | `canUseSocketXD()` chỉ true ở scene BauCua/XocDia ⇒ Ba Cây không bao giờ dùng `SimmsRoBe` |
| Scene | **`BaCayScene`** | `GameDefine.js:69` (`BaCay`) và `:103` (`CaoRua`) — cả hai cùng trỏ vào |
| Số lá / người | **3** | `PlayerView.iniBaCayCard` (`PlayerView.js:732-736`) |
| Số ghế tối đa (`Mu`) | **9** | prefab có `pos1..pos9`; capture `"Mu": 9` |
| Mẫu số thanh đếm ngược trước ván | **7** (giây) | `GameController.js:992` `startBetting(t, 7)` |
| Hệ số thưởng J♥Q♥K♥ | **3** | `BaCayController.js:115` (`bonusJQKHeartMultiply`) |
| Mã 3 lá J♥/Q♥/K♥ | **43 / 47 / 51** | `BaCayController.js:1129-1137` |

### 8 bàn hệ thống của Go88 (đã đo trên dây)

`rid` **180 → 187**, tên `CaoRua#0` → `CaoRua#7`:

| rid | rn | b | mM | Mu | MMBI | mMBI | hpwd | sid | aid | zn | aG |
|---|---|---|---|---|---|---|---|---|---|---|---|
| 180 | CaoRua#0 | 100 | 100 | 9 | 0 | 0 | false | 1 | 1 | Simms | `__UNKNOWN__` |
| 181 | CaoRua#1 | 500 | 500 | 9 | 0 | 0 | false | 1 | 1 | Simms | `__UNKNOWN__` |
| 182 | CaoRua#2 | 1.000 | 1.000 | 9 | 0 | 0 | false | 1 | 1 | Simms | `__UNKNOWN__` |
| 183 | CaoRua#3 | 2.000 | 2.000 | 9 | 0 | 0 | false | 1 | 1 | Simms | `__UNKNOWN__` |
| 184 | CaoRua#4 | 5.000 | 5.000 | 9 | 0 | 0 | false | 1 | 1 | Simms | `__UNKNOWN__` |
| 185 | CaoRua#5 | 10.000 | 10.000 | 9 | 0 | 0 | false | 1 | 1 | Simms | `__UNKNOWN__` |
| 186 | CaoRua#6 | 20.000 | 20.000 | 9 | 0 | 0 | false | 1 | 1 | Simms | `__UNKNOWN__` |
| 187 | CaoRua#7 | 50.000 | 50.000 | 9 | 0 | 0 | false | 1 | 1 | Simms | `__UNKNOWN__` |

*(capture `go88-bacay` t=1152.113)*

8 mức cược này **khớp 100%** với `ChipCaoRuaController.getListPriceWithPrice` (`:200-258`) — hàm phân rã mệnh giá phỉnh trên bàn. **Mức cược nào ngoài danh sách 8 số này sẽ không hiện được chip nào.**

⚠️ `mM == b` là bất thường riêng của gid 15: Mậu Binh `mM ≈ 10×b`, Liêng/Xì Tố `10×b`, TLMN `2×b`, Catte `3×b`. Chưa giải thích được (xem mục 7).

---

## 2. Giao thức chung — khung bàn

Ba Cây **không có khung riêng**. Nó chạy trên đúng bộ khung mọi game bài Go88 dùng chung.

### 2.1 Bản đồ lớp

```
cc.Component
  └─ BaseScene            router bản tin toàn cục, đổi scene, token
      └─ MainGameViewModel sảnh danh sách bàn  <->  bàn chơi
          └─ BaCayScene    chỉ set gameID = 15 + dựng prefab

cc.Component
  └─ GameController        nội bộ bàn: ghế, người chơi, sẵn sàng, chủ bàn
      └─ BaCayController   luật + hiệu ứng Ba Cây
```

Đường dây định tuyến thật (đã kiểm từng chặng):

1. `WSCardGameHandle.onExtensionResponse(rawArray, payload)` — đọc `payload.cmd`; mọi cmd không thuộc nhóm hệ thống rơi vào `default` và gọi `this.onReceiveMessage(cmd, rawArray, payload, true)` (`WSCardGameHandle.js:392-425`).
2. Hàm đó được gán ở `BaseScene.onLoad`: `WSCardGameHandle.getInstance().onReceiveMessage = this.onReceiveMessage.bind(this)` (`BaseScene.js:114-115`).
3. `MainGameViewModel.onReceiveMessage` gọi super rồi chuyển tiếp xuống `this.mainGameController.onReceiveMessage(...)` — **chỉ khi node controller đang active** (`MainGameViewModel.js:129-136`).
4. `BaCayScene.onLoad` đặt `GamePlayManager.gameID = 15`, instantiate prefab rồi gán `this.mainGameController = this.baCayController` (`BaCayScene.js:65-73`).
5. `BaCayController.onReceiveMessage` gọi `GameController.onReceiveMessage` trước (lo 202/5/200/205/204/…), sau đó lọc 8 mã của `BaCayMessage` và chuyển vào `onBaCayEventReciveHandle` (`BaCayController.js:242-286`).

> ⚠️ `MessageCardGameHandler.js` **KHÔNG định tuyến gì cả** — toàn bộ 288 dòng chỉ là các IIFE khai báo enum, không có một `switch/case` nào.

### 2.2 Khung vận chuyển

**Chiều lên (client → server):**

| Type | Khung | Ý nghĩa |
|---|---|---|
| `1` | `[1, "Simms", "", "", {agentId, accessToken, reconnect}]` | Login |
| `2` | `[2, "Simms"]` | Logout — **không xuất hiện lần nào trong capture** |
| `3` | `[3, "Simms", <rid>, "<pwd>"]` · `[3, "Simms", <rid>, "<pwd>", true]` | JoinRoom · dạng 5 phần tử = vào lại giữa ván |
| `4` | `[4, "Simms", <roomTarget>]` | LeaveRoom |
| `5` | `[5, "Simms", <roomTarget>, {cmd, …}]` | RoomPlugin (lệnh trong bàn) |
| `6` | `[6, "Simms", "channelPlugin", {cmd, …}]` | ZonePlugin (lệnh ở sảnh) |
| `"7"` | `["7", "Simms", "1", <seq>]` | **Ping** |
| `8` | `[8, "Simms", <rid>, <pwd>, <gid>]` | Vào bàn theo số — **không xuất hiện trong capture** |

**Chiều xuống (server → client):**

| Dạng | Khung | Ghi chú |
|---|---|---|
| Login OK | `[1, true, 0, "<sessionId 8 ký tự>", "Simms", null]` | |
| Login lỗi | `[1, false, <mã>, <sid>, "Simms", "<thông báo>"]` | 🔴 phải đủ **6 phần tử** — xem mục 6.2 |
| Join OK | `[3, true, 0, -1, null]` | |
| Join lỗi | `[3, false, <mã>, -1, "<thông báo>"]` | |
| Leave OK | `[4, true, 1, -1, 0, ""]` | |
| **Sự kiện trong/ngoài phòng** | `[5, {cmd, …}]` | ⚠️ chỉ 2 phần tử, KHÔNG có zone/rid |
| **Pong** | `[6, 1, <seq>]` | toàn số |

🔴 **Bẫy 1 — ping là CHUỖI.** Client dựng ping bằng ghép chuỗi: hằng `CMD_PING_SIMMS = '["7", "Simms", "1",'` (`WSCardGameHandle.js:102`) rồi `sendData(CMD_PING_SIMMS + pingIndex + ']')` (`WSHandlerBase.js:512`). Backend **bắt buộc phải parse được phần tử 0 = chuỗi `"7"` và phần tử 2 = chuỗi `"1"`** — không thể ép kiểu `int`. Chiều pong thì thoải mái: client chỉ đọc `t[2]` (`WSHandlerBase.js:513-517`).

🔴 **Bẫy 2 — không phải mọi khung xuống đều là `[5,{cmd}]`.** Backend cài theo giả định đó sẽ chết ngay ở bắt tay giữ kết nối: client đếm `timeNoResponse >= 10` rồi `closeSocket()` (`WSHandlerBase.js:95-98`).

### 2.3 🔴 `roomTarget` = `-1`

Client lấy `GamePlayManager.roomID = joinRoomResponse[3]` (`MainGameViewModel.js:263-270`). Go88 trả `-1` ở vị trí đó, nên **mọi khung RoomPlugin về sau client gửi đích = `-1`**, không gửi rid.

Xác nhận trên dây: t=860.861 `[3, true, 0, -1, null]` → t=862.841 `[5, "Simms", -1, {"cmd": 5}]` → t=1034.519 `[4, "Simms", -1]`.

Backend phải **hoặc** trả `-1` ở `[3]` và hiểu `-1` nghĩa là "phòng mà kết nối này đang ngồi", **hoặc** trả rid thật (client chỉ lặp lại giá trị server đưa nên cả hai đều chạy).

⚠️ Hệ quả giao diện: `CardGameTableController.setGameConfig` thấy `roomID < 0` sẽ ghi nhãn số bàn là **"Chống Vây"** (`CardGameTableController.js:210-233`). Prefab bàn Ba Cây có gắn `lbIdBanChoi`, nên muốn "y hệt Go88" thì trả `-1`. Nếu bàn có `hpwd = true` thì nhánh khác: `lbIdBanChoi.string = roomID.toString()` ⇒ hiện chuỗi `"-1"`.

### 2.4 Máy trạng thái của bàn

`GameState`: `WAITING = 0`, `PLAYING = 1`, `VIEWING = 2` (`MessageCardGameHandler.js:255-259`).

```
        [sảnh]
          │ [3,"Simms",rid,""]
          ▼
     ┌──────────┐  cmd 202 (gS ∉ {4,5})
     │ WAITING  │◀────────────────────────┐
     └────┬─────┘                         │
          │ cmd 1500 (chia bài)           │ handlePendingPlayers()
          ▼                               │ (cuối hoạt cảnh 1502)
     ┌──────────┐                         │
     │ PLAYING  │─────────────────────────┘
     └──────────┘
          ▲
          │ cmd 202 với gS ∈ {4,5} và re = true  → reconnectLastGame()
     ┌──────────┐
     │ VIEWING  │  cmd 202 với gS ∈ {4,5} và re = false (vào xem)
     └──────────┘
```

Chi tiết chuyển pha:

- `onGetInGameTableInfo`: `state = WAITING` mặc định; **`gS === 4` hoặc `gS === 5` ⇒ `state = VIEWING`** (`BaCayController.js:326-329).
- `startGame` (nhận 1500): `state = PLAYING` (`:470`).
- `finishPhatBai` (hết pha chia): nếu mình **không** nằm trong `playersPlaying` thì `state = VIEWING` (`:740-747`).
- `handlePendingPlayers` (cuối hoạt cảnh kết quả): `state = WAITING`, `_dangKetThuc = false` (`:1305-1320`).

### 2.5 Bảng lệnh — sảnh (ZonePlugin, type 6, target `"channelPlugin"`)

| cmd | Tên | Hướng | Payload | Bắt buộc? |
|---|---|---|---|---|
| **300** | GET_TABLES | ↑ | `{cmd:300, aid:"1", gid:15}` — ⚠️ `aid` là **CHUỖI** | ✅ |
| **300** | | ↓ | `{cmd:300, rs:[{rid,rn,b,mM,gid,Mu,uC,hpwd,sid,aid,zn,inc,MMBI,mMBI,aG,ahp}]}` | ✅ |
| **307** | QUICK_PLAY | ↑ | `{cmd:307, aid:1, gid:15, inc:false}` | ✅ |
| **307** | | ↓ OK | `{cmd:307, ri:{…nguyên một phần tử của rs[]…}}` | ✅ |
| **307** | | ↓ lỗi | `{cmd:307, mgs:"Không tìm được phòng phù hợp cho bạn"}` | ✅ |
| **311** | CREATE_TABLE_RESPONSE | ↑ | `{cmd:311, gid:15, aid:1}` — mở popup Tạo bàn | ✅ |
| **311** | | ↓ | `{cmd:311, b:[các mức cược ĐÃ LỌC theo số dư], mB:<số dư>}` | ✅ |
| **308** | CREATE_TABLE | ↑ | `{cmd:308, aid:1, gid:15, b:1000, Mu:9, iJ:true, inc:false, pwd:""}` | ✅ |
| **308** | | ↓ | `{cmd:308, ri:{…}}` (client tự join) **hoặc** `{cmd:308, mgs:"…"}` | ✅ 🔴 |
| 313 | QUICK_PLAY_WITH_BET | ↓ | xử lý y hệt 307 | — |
| 315/316 | BOOK_ROOM / CANCEL | ↕ | Ba Cây **không dùng** (chỉ Liêng/Xì Tố/Poker) | ❌ |
| 305 | JOIN_TABLE_INVITATION | ↓ | `{cmd:305, ri:{…rút gọn…}, fu:{u, m}}` — lời mời vào bàn | ⚪ |
| 303/304 | tìm/mời người chơi | ↕ | | ⚪ |
| 310 | REFRESH_MONEY | ↕ | ↑ `{cmd:310}` · ↓ `{cmd:310, As:{vip,gold,chip,safe}}` | ⚪ |
| 11 | FETCH_SETTING_ROOM | ↕ | ↑ `{cmd:11, gid}` · ↓ `{cmd:11, nArr, fINArr, fPNArr}` | ⚪ |
| 10 | SETTING_SORT_CARD | ↑ | `{cmd:10, nArr, fINArr, fPNArr, gid}` | ⚪ |
| 20 | FORCE_UPDATE_NEW_VERSION | ↕ | ↑ `{cmd:20, bid:"<brand>"}` · ↓ `{cmd:20, params:[]}` — `params:[]` là an toàn | ⚪ |
| 363 | SET_AUTO_READY | ↑ | `{cmd:363, aRd:"true"}` — chỉ gửi khi `misc.sendAutoReadyPref` bật; live **không** bật | ⚪ |
| 100 | USER_INFO | ↓ | `{cmd:100, uid, u, dn, a, g, mT, id, As:{gold}, lr?:{rid,pwd,gid}}` | ✅ |
| 1 | ERROR_MESSAGE | ↓ | `{cmd:1, mgs:"…"}` — **van xả duy nhất** cho nút Chơi nhanh / Tạo bàn bị kẹt | ✅ |
| 7 | SERVER_MESSAGE | ↓ | `{cmd:7, t:<ServerMessageCommand>, message:"…"}` | ⚪ |
| 11111 | HIDE_SPAM_CHAT | ↓ | `{cmd:11111, uid}` — ẩn chat của người spam | ⚪ |

**🔴 Luật lọc của `cmd 311` (đo trên dây, không được bỏ):** `b` là danh sách mức cược tạo bàn **đã lọc ≤ số dư**, `mB` = số dư khả dụng.

| Số dư | Phản hồi | capture |
|---|---|---|
| 50.000 | `{"b":[100,500,1000,2000,5000,10000,20000,50000],"mB":50000}` | tk2 t=556.894 |
| 49.900 | `{"b":[100,500,1000,2000,5000,10000,20000],"mB":49900}` — mức 50.000 **rụng** | tk2 t=12160.636 |
| 0 | `{"b":[],"mB":0}` | bacay t=1502.641 |

Client: `if (e.b.length > 0) showPopupTaoBan(b) else popup "Bạn không đủ tiền tạo bàn chơi!"` (`BaseScene.js:497-506`). **`b` phải là MẢNG, tuyệt đối không `null`.**

### 2.6 Bảng lệnh — trong phòng (RoomPlugin, type 5, target `-1`)

| cmd | Tên | Hướng | Payload | Bắt buộc? |
|---|---|---|---|---|
| **202** | INGAME_JOIN_TABLE_INFOS | ↓ | ảnh chụp bàn — xem 2.7 | ✅🔴 |
| **200** | INGAME_USER_LEAVE_AND_JOIN_TABLE | ↓ | `{cmd:200, t:1|2, p:{…}}` | ✅ |
| **204** | INGAME_SEND_READY_TO_COUNT_DOWN | ↓ | `{cmd:204}` — không tham số | ✅🔴 |
| **5** | INGAME_USER_READY | ↕ | ↑ `{cmd:5}` · ↓ `{cmd:5, uid, dn}` | ✅ |
| **205** | INGAME_UPDATE_MONEY | ↓ | `{cmd:205, ps:[{uid, m}]}` | ✅🔴 |
| **317** | REFRESH_MONEY_SYN | ↓ | `{cmd:317, As:{vip, gold, chip, safe, guaranteed_gold, time}}` | ✅ |
| **698** | START_GAME_CARD | ↑ | `{cmd:698}` — chủ bàn bấm "Bắt đầu" | ✅ |
| 206 | UPDATE_BATCH_PLAYER_IN_ROOM | ↓ | `{cmd:206, ps:[{t, p}], tTU}` | ⚪ |
| 203 | INGAME_CHANGE_HOST | ↓ | `{cmd:203, uid}` | ⚪ |
| 102 | INGAME_USER_CHAT | ↕ | ↑ `{cmd:102, mgs}` · ↓ `{cmd:102, uid, dn, mgs, c?}` — `mgs` dạng `":<n>"` là mã biểu cảm | ⚪ |
| 107 | BATCH_INGAME_USER_CHAT | ↓ | `{cmd:107, bmgs:[{uid,dn,mgs}]}` | ⚪ |
| 106 | BAO_QUAY | ↕ | ↑ `{cmd:106}` · ↓ `{cmd:106, mgs}` — tố cáo ăn gian, dùng chung mọi game bài | ⚪ |
| 105 | SET_ROOM_PASSWORD | ↑ | | ⚪ |
| 699 | BUY_IN | ↓ | `{cmd:699, uid, m}` — Ba Cây **không dùng** (`MMBI = 0`) | ❌ |
| 3 | kick người chơi | ↑ | ⚠️ khung Go88 **thiếu ô đích**: `[5, zone, {cmd:3, uid}]` (`CardGameCommonRequest.js:172-177`) — lỗi có sẵn, chức năng kick chưa bao giờ tới đúng phòng. **Không cần cài.** | ❌ |

Chú thích: ✅ = bắt buộc · ✅🔴 = thiếu là UI kẹt cứng · ⚪ = nên có · ❌ = bỏ được.

### 2.7 `cmd 202` — ảnh chụp bàn (BẮT BUỘC)

**Mẫu thật trên dây** (tk2 t=860.904, bàn Mậu Binh nhưng schema dùng chung):

```json
[5, {"nArr": false, "b": 100,
     "ps": [{"bb": false, "a": "Avatar57", "pS": 1, "C": true, "dn": "gamedev6886",
             "pid": 0, "m": 50000, "cs": [], "aCs": [], "uid": "1_649788707",
             "r": false, "As": {"gold": 50000, "guaranteedGold": 0},
             "aiCs": [], "pi": false, "id": 0, "sit": 0}],
     "hpwd": false, "fPNArr": true, "Mu": 4, "ahp": false,
     "gS": 1, "re": false, "rmT": 0, "cmd": 202, "aid": 1, "inc": false}]
```

Các trường Ba Cây thực sự đọc (`BaCayController.js:305-363`):

| Trường | Kiểu | Ý nghĩa | Client dùng để |
|---|---|---|---|
| `b` | int | mức cược bàn | `this.bet` + `this.betOfTable`; quyết định mệnh giá chip và số tiền thưởng J♥Q♥K♥ |
| `gS` | int | trạng thái ván | **`4` hoặc `5` ⇒ `state = VIEWING`**; khác ⇒ `WAITING` |
| `rmT` | int (ms) | thời gian còn lại của đếm ngược trước chia | nếu **không** VIEWING thì `startBetting(rmT / 1000)` |
| `Mu` | int | số ghế tối đa | `maxUserInRoom` |
| `hpwd` | bool | bàn có mật khẩu | `coPass` |
| `aid` | int | assetID | lưu |
| `ps[]` | mảng | người trong bàn | `createListPlayerWhenGetTableInfo` |
| `re` | bool | tôi đang **vào lại giữa ván** | 🔴 chỉ đọc khi `gS ∈ {4,5}` |
| `fi` | object | kết quả ván vừa kết thúc (**cùng schema `1502`**) | 🔴 chỉ đọc khi `gS ∈ {4,5}`; nếu `fi.ps.length > 0` ⇒ `finishThisGame(fi, true)` |
| `nArr`, `fINArr`, `fPNArr`, `inc`, `ahp` | bool | tuỳ chọn hiển thị/xếp bài (lưu theo `uid, gid`, xem cmd 10/11) | |

🔴 **CỔNG CHẶN QUAN TRỌNG NHẤT:** cả `re` lẫn `fi` chỉ được đọc **bên trong** khối `if (this.state === GameState.VIEWING)` (`BaCayController.js:332`). Gửi `202` với `gS = 1` kèm `fi` để vẽ lại kết quả ván vừa xong ⇒ **client BỎ QUA hoàn toàn, im lặng, không lỗi**. Muốn dựng lại ván đang chạy hoặc chiếu lại kết quả thì **bắt buộc đặt `gS = 4` hoặc `5`** trong cùng khung 202.

Trường `rmT` **phải luôn có** (gửi `0` nếu không có đếm ngược). Thiếu ⇒ `o = undefined; o /= 1e3` cho `NaN`, và `startBetting(NaN)` lọt qua chốt `if (!(t <= 0))` vì `NaN <= 0` là `false` ⇒ thanh đếm ngược hỏng.

### 2.8 Đối tượng người chơi `ps[]` / `p` trong `cmd 200`

Trường client THỰC SỰ đọc (`GameController.addPlayerWithDict`, `PlayerView.addInfo`):

| Trường | Kiểu | Ý nghĩa |
|---|---|---|
| `uid` | string | khoá chính, dạng `"1_649788707"` (`<agentId>_<accountId>`) |
| `dn` | string | tên hiển thị |
| `a` | string | avatar, ví dụ `"Avatar57"` |
| `m` | number | tiền tại bàn |
| `As` | object | `{gold, guaranteedGold}` — ⚠️ **camelCase** ở đây |
| `pS` | int | trạng thái người chơi — client Ba Cây **chỉ kiểm `pS === 2 || pS === 3`** = "đang trong ván" (`BaCayController.js:1326`) |
| `sit` | int | **số ghế 0..8 — server cấp, giữ ổn định; client KHÔNG tự sinh** |
| `r` | bool | đã sẵn sàng |
| `C` | bool | **là chủ bàn** (`isHost`) — được hiện nút Bắt đầu và nút Kick |
| `pi` | bool | đang trong ván |
| `pid`, `id` | int | |
| `rM` | number | tiền thật (chỉ game có rút tiền) |
| `cb` | number | cược hiện tại — chỉ đọc khi VIEWING |
| `cs` | int[3] | bài của tôi — **chỉ có khi reconnect**, và client chỉ đọc entry trùng `uid` của chính mình |
| `rr` | int | số người đã đặt cược, dùng vẽ lại chồng chip khi reconnect |
| `aCs`, `aiCs` | array | **KHÔNG thuộc Ba Cây** (của Mậu Binh) — gửi mảng rỗng hoặc bỏ hẳn |
| `bb`, `mT`, `g` | | client game bài không đọc (`grep "\.mT\b"` → 0 hit) |

`cmd 200` có **hai dạng payload khác nhau theo `t`**:
- `t: 1` (vào bàn) — `p` đầy đủ như trên, có `sit`
- `t: 2` (rời bàn) — `p` rút gọn: `{uid, mT, dn, id}`

### 2.9 🔴 Ba cách viết khác nhau của cùng một trường tiền

Sai 1 ký tự là hỏng im lặng:

| Ngữ cảnh | Tên trường |
|---|---|
| `cmd 317` (Simms) | `guaranteed_gold` (gạch dưới) |
| `cmd 200 t=1`, `cmd 202 ps[].As` | `guaranteedGold` (camelCase) |
| `cmd 100` (MiniGame) | `guarranteed_gold` (**hai chữ `r`**) |

⚠️ `guaranteedGold`/`guaranteed_gold` **không được client game bài đọc ở bất cứ đâu** (`grep` 0 hit). Đây là sổ sách phía server. Backend có thể bỏ hẳn, hoặc gửi để giống nguyên bản.

### 2.10 Tiền: 205, 310, 317

Client xử lý `310` và `317` bằng **chung một khối code** (`BaseScene.js:357-371`):

```js
var g = i.As, m = g.vip, y = g.gold, S = g.chip, v = g.safe;
GamePlayManager.vip = m; GamePlayManager.gold = y;
GamePlayManager.chip = S; GamePlayManager.goldSafe = v;
… isCanGetREFRESH_MONEY && this.headerUi.updateUI();
```

🔴 **`As` là BẮT BUỘC** — thiếu là ném `TypeError` ngay trong `switch`, hỏng cả khung tin đó.

🔴 **Bẫy có thật của Go88:** gói `317` nó gửi chỉ chứa `{gold, guaranteed_gold, time}` — **không có `vip`, `chip`, `safe`** ⇒ sau mỗi gói 317, `GamePlayManager.vip/chip/goldSafe` bị gán `undefined`. Không vỡ màn hình vì `HeaderUi.updateUI()` chỉ đọc `gold`, nhưng UI nào đọc `vip`/`chip` sau đó sẽ thấy `undefined`. **Khuyến nghị: backend luôn gửi đủ `{vip, gold, chip, safe}`** — đây là chỗ Go88 sai, không phải đặc tính cần sao chép.

`cmd 205` đi đường riêng `GameController.updateMoneysMsg`: duyệt `ps`, tìm `uid` trùng `GamePlayManager.userID`, gán `gold = m` rồi `headerUi.updateUI()`. **Nếu `ps` thiếu chính mình thì HeaderUi không đổi** (nhưng tiền dưới avatar người khác vẫn đổi).

Bất biến đã kiểm trên 6 ván: `gold_tổng = gold_tự_do + guaranteed_gold`, và **tiền thắng được cộng vào cọc TRÊN BÀN** chứ không vào ví tự do (`4000 → 4198` sau khi ăn 98).

---

## 3. Lệnh riêng Ba Cây

🟡 **Toàn bộ mục này là hợp đồng SUY TỪ CODE** — không một khung 1500/1502/1503/1504 nào tồn tại trên dây.

### 3.1 Bảng 4 mã SỐNG

`BaCayMessage.js:10-19` khai 9 mã, nhưng `onBaCayEventReciveHandle` chỉ có **5 case thật**, trong đó `case 603` thân rỗng:

| cmd | Tên | Hướng | Trạng thái |
|---|---|---|---|
| **1500** | DEAL_CARDS | ↓ | 🟢 SỐNG — bắt buộc |
| **1502** | FINISH_GAME | ↓ | 🟢 SỐNG — bắt buộc |
| **1503** | START_BETTING | ↓ | 🟢 SỐNG — bắt buộc |
| **1504** | ARRANGED | ↕ | 🟢 SỐNG — bắt buộc, **hai chiều** |
| 603 | UPDATE_ARRANGE_CARDS_STATE | ↓ | 🔴 case có nhưng **thân rỗng**: `e.uid; e.iar; parseInt(e.r);` — 3 biểu thức trơ. Nuốt im lặng |
| 604 | REARRANGE_CARDS | — | 🔴 có trong switch ngoài, **không có case trong switch trong**. Nuốt im lặng |
| 605 | INFORM_ROYALTIES | — | 🔴 như 604 |
| 606 | UPDATE_CURRENT_CARDS_STATE | — | 🔴 như 604. Ba Cây **không bao giờ gửi** (Mậu Binh mới gửi mỗi 5 s) |
| 698 | START | ↑ | 🟢 đi theo đường `Global_Message.START_GAME_CARD`, không qua `BaCayMessage` |

**Bộ lệnh Ba Cây THỰC SỰ gửi lên chỉ gồm:** `1504` (ARRANGED), `604` (nút Xếp lại — nhưng xem cảnh báo dưới), `698` (chủ bàn bấm Bắt đầu), cộng các lệnh chung `5 / 102 / 106 / 4 / 3`.

⚠️ `BaCayRequest.js` gần như **chết**: chỉ được require ở `BaCayController.js:59` và dùng đúng 1 lần ở `:738` (`onClickXepLai`). Mà handler `onClickXepLai` **chỉ có trong prefab Mậu Binh** (`MauBinhController_a6386f3e.prefab:724`), KHÔNG có trong prefab Ba Cây (prefab Ba Cây chỉ có 3 handler: `buttonFlipAllCardClick`, `onSwitchButtonAutoFlipAllCard`, `onTargetButtonClicked`). ⇒ **Backend bỏ hẳn 603/604/605/606 khỏi bộ định tuyến của game 15.**

### 3.2 🔴🔴 BẪY LỚN NHẤT — `BaCayMessageHandler.js` là CODE CHẾT và MÂU THUẪN

Tệp `BaCayMessageHandler.js` khai một bộ lệnh hoàn toàn khác, kiểu Poker:

```
1500 DEAL_CARDS · 1501 CHANGE_TURN · 1502 FINISH_GAME · 1503 READY_DEAL_CARD
1504 RAISE {b} · 1505 CALL · 1506 FOLD · 1509 FLIP_CARDS {cs} · 1510 CHECK · 1599 BUY_IN {m}
```

**Cùng một con số mang hai nghĩa:** `1503` = START_BETTING (bảng sống) vs READY_DEAL_CARD; `1504` = ARRANGED (bảng sống) vs RAISE.

Bằng chứng tệp này CHẾT:

1. `grep -rn "BaCayMessageHandler"` trên toàn `assets/scripts` **chỉ trả về chính nó**.
2. uuid `170a1eb7-9d1b-49af-b76c-c3f67dbc2c10` **không xuất hiện trong bất kỳ `.prefab`/`.fire` nào**.
3. 🔴 Bằng chứng mạnh nhất: `receiveMessage` (dòng 103-127) ở các nhánh CALL/FOLD/RAISE/CHECK/FLIP_CARDS **gọi lại CHÍNH NÓ** (`i.getInstance().receiveMessage(t, e, n)` với `i` = chính lớp đó) ⇒ **đệ quy vô hạn, chạy vào là treo trình duyệt**. Thêm nữa `case FLIP_CARDS` bị khai **HAI LẦN** trong cùng một switch nên nhánh thứ hai là mã chết. **Một handler không thể chạy nổi một lần thì chắc chắn chưa từng phục vụ Ba Cây.**

➡️ **Kết luận: Ba Cây Go88 KHÔNG có vòng cược (RAISE/CALL/FOLD/CHECK/BUY_IN). Backend theo `BaCayMessage.js`, bỏ hoàn toàn `BaCayMessageHandler.js`.** Củng cố: `MMBI = mMBI = 0` ở cả 8 bàn (không buy-in) — tuy bằng chứng này yếu vì bàn đang tắt.

### 3.3 `cmd 1500` — DEAL_CARDS (server → client) ✅ BẮT BUỘC

```json
[5, {"cmd": 1500, "cs": [c0, c1, c2], "lpi": ["uid1", "uid2", …], "T": <ms>}]
```

| Trường | Kiểu | Ý nghĩa | Client làm gì |
|---|---|---|---|
| `cs` | int[3] | **CHỈ 3 lá của chính người nhận** | `startGame(cs, lpi)`; nạp vào 3 slot theo thứ tự **ĐẢO NGƯỢC**: `cards[o].decodeCard(cs[cs.length - 1 - o])` (`:476`). Nếu `cs.length === 0` thì bỏ qua toàn bộ khối gán bài (`:472`) |
| `lpi` | string[] | danh sách **uid** đang chơi ván này | `locPlayingPlayer(lpi)` dựng `playersPlaying` |
| `T` | int (ms) | thời gian cho pha lật/nắn bài | `startProcessCountdown(T / 1000)` — chỉ dùng để hẹn giờ **rung nút "Lật tất cả"** ở mốc `T − 1,5 s` |

Kèm theo: `state = PLAYING`, phát `Sounds/chiabai`, `hideALLForStart()`, rải chip cược của mọi người (`chipController.BetForAllUser(playersPlaying, betOfTable)`), sau **1,1 s** mới thực sự bay bài ra.

⚠️ `lpi` là **mảng uid** (chuỗi), không phải index — `locPlayingPlayer` tra `this.AllPlayers[lpi[i]]`.
⚠️ Thiếu `lpi` ⇒ `locPlayingPlayer(undefined)` ném `TypeError` ⇒ **treo game**.
⚠️ Ai không có trong `lpi` bị đẩy sang `pendingJoinPlayers`, **TRỪ chính mình** — mình vẫn ở trong `players` nhưng không ở `playersPlaying`, nên không được chia bài và không hiện ScoreUI (`GameController.js:960-982`).
⚠️ Con số "3 lá" là ràng buộc của **client** (vòng lặp chạy theo `this._thisPlayerView.cards.length` = 3 do `PlayerView.iniBaCayCard` tạo), không phải của giao thức. Gửi thừa lá thì client lặng lẽ bỏ phần dư.

### 3.4 `cmd 1503` — START_BETTING (server → client) ✅ BẮT BUỘC

```json
[5, {"cmd": 1503, "T": <ms>}]
```

Client làm (`BaCayController.js:265-273`): `hideALLForStart()` (dừng mọi action, ẩn hết bài + bong bóng chat) → `startBetting(T / 1000)` → `chipController.ClearAllChipInTable()` → `resetNanBai()` → `checkAndClearCardOfMine()`.

**🔴 Thiếu `1503` ⇒ bài và chip ván cũ còn nguyên trên bàn khi chia ván mới.**

`GameController.startBetting` (`:984-996`):
- `if (t <= 0) return;` — không vẽ gì
- nếu `players.length <= 1` ⇒ **tắt** thanh tiến trình (`stopProgressStartGame`) ⇒ **ván không nên bắt đầu khi chỉ 1 người**
- ngược lại `cardGameTableController.startBetting(t, 7)` — **`7` là mẫu số cứng**

### 3.5 `cmd 1502` — FINISH_GAME (server → client) ✅ BẮT BUỘC

```json
[5, {"cmd": 1502,
     "ps": [{"uid": "…", "cs": [c0,c1,c2], "mX": <hiệu số>, "m": <số dư sau>, "tp": <điểm>}],
     "acps": [ [ {"uid":"…", "cs": <MỘT mã lá>}, … ], … ],
     "hb": false, "hsc": false, "hsh": false, "hsl": false }]
```

| Trường | Kiểu | Client làm gì |
|---|---|---|
| `ps[].uid` | string | `getPlayer(uid)` |
| `ps[].cs` | int[3] | **bài ngửa của TẤT CẢ người chơi**. `sortCardArray` giữ nguyên các lá đã lộ trước, gắn nốt lá chưa lộ. Người khác đặt `TypeMEDIUM`, mình `TypeBIG` (chỉ khi `isAutoFlipCard === false`) |
| `ps[].mX` | number | **tiền thắng/thua của ván** (hiệu số, âm = thua). `showMoneyFxForPlayer` ở mốc 3,5 s trong `showResultTable` |
| `ps[].m` | number | **số dư sau ván**. `setMoney` trong `showResultTable` |
| `ps[].tp` | number | tổng điểm — 🔴 gán `l.totalPoint = S` rồi **không ai đọc**. Điểm hiển thị do client tự tính |
| `acps` | array[][] | các vòng rút thêm bài khi hoà. `acps[k]` = mảng `{uid, cs}` với `cs` là **MỘT SỐ** (mã lá), không phải mảng |
| `hb`,`hsc`,`hsh`,`hsl` | bool | 🔴 **đọc rồi vứt** — `BaCayController.js:803-806` là 4 biểu thức trơ. Gửi `false` hoặc bỏ |

⚠️ Các trường `nbSCs` (cấp ngoài) và `rp`, `psh`, `psl`, `gr`, `dn` (trong `ps[]`) có trong gói 602 thật của Mậu Binh nhưng **Ba Cây không đọc** — bỏ được.

🔴 **CẠM BẪY TIỀN — quan trọng nhất về nghiệp vụ:** nếu người chơi có đủ J♥Q♥K♥ (mã 43/47/51) thì client **TỰ CỘNG thêm `bet × 3`** vào **cả `mX` lẫn `m`** để hiển thị:

```js
m = ps[i].mX;  if (player.isShowAnimBonusMoney) m += this.bet * 3;   // :839-843
y = ps[i].m;   if (player.isShowAnimBonusMoney) y += this.bet * 3;   // :845-849
```

➡️ **Hợp đồng bắt buộc: `mX` và `m` trong `cmd 1502` KHÔNG được bao gồm thưởng J♥Q♥K♥.** Backend trả số **chưa cộng**; client tự cộng để vẽ; sau đó `cmd 205` / `317` gửi số dư THẬT để chốt. Nếu backend cộng sẵn vào `m` thì màn hình **đội lên gấp đôi phần thưởng**.

➡️ Hệ quả: **`cmd 205` là BẮT BUỘC** (không phải "nên có") trong mọi ván có ai đủ J♥Q♥K♥, vì số dư trên màn hình sau ván là do client bịa ra. Không có 205/317 chốt lại thì sai lệch nằm lại **vĩnh viễn** cho tới lần 202 kế tiếp.

**Hậu quả thật khi thiếu `1502`** (đính chính bản rút trích): `_dangKetThuc` khởi tạo `false` (`GameController.js:102`), đặt `true` **chỉ trong** `finishThisGame` (`:795`), trả `false` ở `handlePendingPlayers` (`:1307`). Thiếu 1502 ⇒ `finishThisGame` không chạy ⇒ `_dangKetThuc` vẫn **FALSE**, không hề "kẹt true", và **ván sau VẪN bắt đầu được** qua 1503 + 1500. Hậu quả thật là: tiền không cập nhật, `state` kẹt ở `PLAYING`, người vào giữa ván không bao giờ được gộp vào bàn, cờ `isShowAnimBonusMoney` và `_latBai` không reset, bộ đếm kick không chạy. **Ván sau chia bài được nhưng mang theo trạng thái bẩn.**

### 3.6 `cmd 1504` — ARRANGED (HAI CHIỀU) ✅ BẮT BUỘC

**Client → server** (phát sinh từ `CardGameCommonRequest`, không phải `BaCayRequest`):

| Kịch bản | Đường gọi | Khung gửi |
|---|---|---|
| Kéo lật **một** lá | `callBackCardFlip` (`:664-672`) → `sendArranged(card.serverCode)` (`:1064-1069`) → `CardGameCommonRequest.sendArranged` (`:109-123`) | `[5,"Simms",-1,{"cmd":1504,"uid":"<uid tôi>","cs":[<1 mã lá>]}]` |
| Bấm nút **Lật tất cả** | `buttonFlipAllCardClick` (`:673-687`) → `sendArayArranged(codes)` (`:1070-1075`) → `sendArrayArranged` (`:124-134`) | `[5,"Simms",-1,{"cmd":1504,"uid":"<uid>","cs":[c0,c1,c2]}]` |
| Bật "Tự động lật bài" | sau khi chia xong 1,56 s, `dealCardForPlayer` tự gọi `sendArayArranged(cs)` (`:538-548`) | như trên |

⚠️ Dạng **không có** trường `cs`: `sendArranged(-1)` sinh khung `{cmd, uid}` không kèm `cs` (`CardGameCommonRequest.js:114-121`). Đường đi thực tế luôn truyền mã lá nên không xảy ra, nhưng backend nên chịu được cả hai dạng.

**Server → client:**

```json
[5, {"cmd": 1504, "uid": "<người vừa lật>", "cs": [<các lá MỚI lộ>]}]
```

Client `Arranged(t)` (`BaCayController.js:749-778`): **bỏ qua nếu `uid` là chính mình** (`!e.isMine()`); tính mảng hiệu `i` giữa `t.cs` và các lá đã ngửa sẵn; rồi lật lá úp. Sau khi lật xong, nếu người đó lộ đủ J♥Q♥K♥ thì hiện `+bet×3` sau 0,5 s.

---

#### 🔴🔴 ĐÍNH CHÍNH SỐNG CÒN — `cs` phải là LÁ MỚI, KHÔNG PHẢI TÍCH LUỸ

Vòng lặp thứ hai trong `Arranged` (`BaCayController.js:764-774`):

```js
var r = 0;
for (s = 0; s < t.cs.length; s++) {          // ← chạy theo ĐỘ DÀI t.cs
  for (o = 0; o < e.cards.length; o++) {
    var c = e.cards[o];
    if (c.isCardBack) {
      c.setServerCode(i[s]);                 // ← nhưng lấy từ mảng HIỆU i
      c.runActionFlip2(r); r += .05;
      break;
    }
  }
}
```

`i` là mảng **hiệu** (chỉ các lá chưa lộ). Khi `cs` tích luỹ thì `t.cs.length > i.length`, các vòng dư lấy `i[s] = undefined`, gán vào lá úp kế tiếp rồi **lật nó**. `runActionFlip2` đặt `isCardBack = false` **ngay lập tức, đồng bộ** (`GameCardSprite.js:280-281`), nên lá đó bị "đốt": `setTextureWithCode(undefined)` → `getSpriteFrame` trả `null` → guard chặn nên spriteFrame vẫn là lưng bài, **nhưng `isCardBack` đã `false`**. Bản tin sau không còn lá úp nào để gán ⇒ **lá thật bị nuốt vĩnh viễn**.

Đã port nguyên văn vòng lặp sang Python và chạy:

| Kịch bản server gửi | Kết quả trên client |
|---|---|
| TÍCH LUỸ `[10]`, `[10,20]`, `[10,20,30]` | `[10, 20, None]` — 🔴 **MẤT lá thứ 3 của MỌI đối thủ trong MỌI ván** |
| CHỈ LÁ MỚI `[10]`, `[20]`, `[30]` | `[10, 20, 30]` ✅ |
| MỘT LẦN CẢ 3 `[10,20,30]` | `[10, 20, 30]` ✅ |

➡️ **Backend PHẢI gửi chỉ các lá MỚI lộ trong mỗi khung 1504** (1 lá mỗi lần kéo; 3 lá khi bấm Lật tất cả / bật tự lật). Mảng hiệu `i` chỉ là lớp phòng thủ chống gửi lặp, **KHÔNG** phải tín hiệu client chấp nhận tích luỹ.

➡️ **Hệ quả TỐT dùng được:** gửi full list vẫn đúng khi người nhận **chưa lộ lá nào** (rơi vào trường hợp "một lần cả 3"). Nên sau `cmd 202` lúc reconnect, backend **có thể bắn 1504 một lần cho mỗi đối thủ** với toàn bộ lá họ đã lộ, và client dựng lại đúng. Xem mục 5.4.

➡️ **`break` KHÔNG cứu được lỗi này.** Lệnh `break` (`:771`) bắn khi **TÌM THẤY** một lá úp, không phải khi hết lá úp. Khi hết lá úp, vòng trong chạy hết `e.cards` mà không vào nhánh `if` nào — im lặng không làm gì, và lá thật trong `i[]` bị bỏ luôn. Vòng lặp **chỉ chạy đúng khi `len(t.cs) === len(i)`**. Đây là ràng buộc cứng của hợp đồng.

⚠️ Server **không cần** gửi 1504 lại cho chính người vừa lật (client bỏ qua bằng `!e.isMine()`) — tiết kiệm băng thông.
⚠️ Không có nhánh lỗi/từ chối nào cho 1504 gửi lên. Nếu người chơi gửi mã lá không phải của mình, backend phải **lặng lẽ bỏ qua** và **tuyệt đối không phát tán mã lá đó cho người khác** (nếu không là lộ bài).

---

## 4. Mã hoá lá bài, cách tính điểm, hiệu ứng

### 4.1 Giải mã (`GameCardSprite.decodeCard`, `:176-196`)

```js
S = code % 4 + 1;                            // chất
N = Math.floor(code / 4) + 1;                // nước
if (N === 1 && gameID !== LIENG) N = 14;     // Át
// nhánh N === 2 → 15 KHÔNG áp dụng cho BACAY (BACAY nằm trong danh sách loại trừ)
```

- `code` ∈ **0..51** (52 lá đầy đủ)
- Chất: `1 = bích (D)`, `2 = chuồn (C)`, `3 = rô (B)`, `4 = cơ (A)` (`:211-220`)
- Nước: `code 0..3 → A`, `4..7 → 2`, `8..11 → 3`, … `48..51 → K`
- Kiểm chứng ngược: J♥ = 43 (`43%4=3 → S=4 cơ`, `floor(43/4)+1 = 11 = J`), Q♥ = 47, K♥ = 51 ✅

⚠️ Hàm mã hoá ngược `encodeCard` (`:197-205`) dùng công thức **KHÁC** (`13*(S-1)+N-1`) — **không dùng cho Ba Cây**, đừng nhầm.

### 4.2 Thứ tự đọc mảng `cs`

| Ngữ cảnh | Nội dung | Thứ tự |
|---|---|---|
| `1500.cs` | chỉ 3 lá của người nhận | 🔴 **ĐẢO NGƯỢC**: `cards[0] ← cs[2]`, `cards[1] ← cs[1]`, `cards[2] ← cs[0]` (`:476`) |
| `1504.cs` ↑ | mã lá vừa lật (1) hoặc cả 3 | thứ tự lật |
| `1504.cs` ↓ | 🔴 **các lá MỚI lộ** (xem 3.6) | — |
| `1502.ps[].cs` | 3 lá ngửa của từng người | `sortCardArray` ưu tiên giữ lá đã lộ rồi nối phần còn lại (`:883-902`) |
| `1502.acps[k][i].cs` | **MỘT SỐ nguyên** — lá rút thêm | — |
| `202.ps[].cs` | bài của mình khi reconnect | 🔴 cũng nạp **ĐẢO NGƯỢC**: `cards[len-1-n]` (`:421`). Vòng lặp hardcode `for (n=0; n<3; ++n)` ⇒ **`cs` phải đúng 3 lá**, thiếu là `TypeError` |

### 4.3 🔴 Luật tính điểm CHẠY Ở CLIENT — backend phải dùng đúng công thức

`getTotalScore(player)` (`BaCayController.js:1146-1166`):

```js
for (card of player.cards) {
  if (card.N === 14)                 diem += 1;      // Át = 1
  else if (card.N < 10)              diem += card.N; // 2..9 = mặt số
  else if (card.N > 10 && N <= 13)   soTay++;        // J, Q, K
  // N === 10 (mười) → cộng 0, KHÔNG tính soTay
}
diem %= 10;
if (soTay === 3) diem = 999;   // BA TÂY
```

`getScoreOfCard(card)` cho lá rút thêm (`:1167-1180`): `A → 1`, `2..9 → chính nó`, `10/J/Q/K → 0`.

➡️ **Dù `tp` gửi gì thì client vẫn vẽ điểm theo mã lá.** Nếu luật backend khác (ví dụ tính 10 = 10 điểm) thì màn hình sẽ mâu thuẫn với tiền. **Backend phải dùng đúng công thức trên.**

⚠️ Tổng bằng `0` là **BÙ — điểm THẤP NHẤT** (hiển thị bằng animation `bu`). Đây là khác biệt lớn nhất với luật Ba Cây cũ của mình (xem mục 6).

### 4.4 Ánh xạ điểm → animation Spine (`BaCayScoreUI.getNameAnimScore`, `:121-126`)

| Điểm | Tên animation |
|---|---|
| 0 | `bu` |
| 1..9 | `"<n> diem"` |
| 999, không hoà | `3tay2` |
| 999, có hoà | `3tay3` |
| hoà điểm thường | node `sameScore` bật, spine `2 nha hoa diem` |
| chờ rút thêm | prefab `BaCayAnimExtratime`, spine `sobaitiep` |
| J♥Q♥K♥ | spine riêng `Go_JQK` |

Tệp `assets/BaCay/skeletons/caorua_tinh diem.json` chứa đúng các animation trên (riêng `3tay` không được gọi). ⚠️ Anim dài 6,667 s nhưng code chỉ cho node sống 2,0–3,0 s rồi tắt — **anim bị cắt giữa chừng ĐÚNG NHƯ THIẾT KẾ GỐC**, đừng "sửa".

### 4.5 Các nhánh đặc biệt

**a) "Ba Tây" (999)** — đủ 3 lá J/Q/K bất kỳ chất, thắng mọi điểm thường. Khi mình có 999, `showAnim3TayOfMe()` (`:1045-1053`) chạy **ngay lúc lật xong, trước cả 1502**; ScoreUI được dời lên (`x -= 100, y += 280`, hiện 3 s thay vì 2 s).

**b) J♥ Q♥ K♥ — hệ số 3, CLIENT TỰ CỘNG** ⚠️ Ba chỗ client tự cộng: `showResult` → `showBonusMoneyFxForPlayer(bet*3, 2, delay)` cho đối thủ (`:949-951`); `Arranged` → khi đối thủ lộ đủ 3 lá (`:775-777`); `addScoreUI` → cho chính mình (`:1026-1028`). Cờ `isShowAnimBonusMoney` chỉ được bật bởi chính `showBonusMoneyFxForPlayer` (`PlayerView.js:607-609`). Xem lại cạm bẫy tiền ở 3.5.

**c) Đồng chất** — `startGame` gom `getSuit()` của 3 lá; nếu cả 3 giống nhau thì `isSameSuit = S`, và `playParticleCard()` bắn particle: `1→SPADE, 2→CLUB, 3→DIAMOND, 4→HEART` (`:482-488`, `:645-663`). **Thuần hiệu ứng, không ảnh hưởng tiền — server không cần biết.**

**d) Hoà → rút thêm bài (`acps`)**
- Điều kiện hiển thị "hoà": `h = (maxScore === playerScore && playerScore !== 999 && acps.length > 0)` (`:944-946`, `:954-956`) → bật spine `2 nha hoa diem`. **Chú ý: 999 không bao giờ bị coi là hoà.**
- `showResultExtraTime()` (`:1181-1212`): ẩn bài của mọi người **dưới** điểm cao nhất; người **bằng** điểm cao nhất thì **úp bài lại**. Kèm spine `sobaitiep`.
- `dealCardForExtraTime(node, acps[k])` (`:551-584`): với mỗi `{uid, cs}` tạo 1 lá mới ở `listCardPositionExtratime[indexPos]`, lật sau 0,4 s, hiện điểm `getScoreOfCard` sau 0,7 s, tự huỷ sau 3,2 s.

➡️ **Backend tự quyết ai hoà, rút thêm mấy vòng, rồi đóng gói TOÀN BỘ vào `acps` của cùng MỘT bản tin 1502.** Không có bản tin riêng cho từng vòng rút thêm. Client hỗ trợ N vòng tuỳ ý nhưng **mỗi vòng ngốn cứng 5 giây UI** (xem mục 5).

**e) Cơ chế lật bài "cào rùa"** — sau khi chia, nếu **không** bật tự lật, `createCardReview` (`:594-643`) tạo 3 lá to úp trên lớp `NanBai` + `BlackLayer` (opacity 179). Người chơi phải **KÉO** từng lá (`GameCardSprite.enableTouch`, chỉ bật cho `LIENG` và `BACAY`).

🔴 **Điều kiện lật là BỐN hướng OR** (`GameCardSprite.js:442-457`):
```js
node.y >= .85 * height  ||  node.y <= -height / 2  ||  node.x >= .5 * width  ||  node.x <= -width / 2
```
Kéo lên > 85% chiều cao, **hoặc xuống quá nửa chiều cao, hoặc sang trái/phải quá nửa chiều rộng**. Chi tiết này ảnh hưởng trực tiếp tới "cảm giác cào rùa" khi bê sang Roy88.

Lật đủ lá thứ 3 → client tự gọi `flipAllCard()` (`:666`, chỉ là hiệu ứng, không gửi thêm).

Toggle `toggleAutoFlipAllCard` → `onSwitchButtonAutoFlipAllCard`; **reset về `false` mỗi lần vào bàn** (`:306-308`), nên bật rồi rời bàn là mất.

**f) "Báo" = tố cáo ăn gian (cmd 106)** — nút trong `InGameBackPopup.onClickBaoQuay` → `{cmd:106}`. Server trả `{cmd:106, mgs}`; rỗng thì client hiện *"Chúng tôi sẽ sử lý và thông báo qua hộp thư."* Dùng chung mọi game bài.

**g) 🔴 KHÔNG CÓ NHÀ CÁI** — không có trường nào đánh dấu nhà cái, không có UI nhà cái. `C` (→ `isHost`) chỉ là **chủ phòng**: được hiện nút Bắt đầu và nút Kick. Toàn bộ người chơi ante đúng `b`, và số tiền ăn/thua do server quyết (`mX`). Client chỉ vẽ.

---

## 5. Bảng thời gian

### 5.1 Các mốc do SERVER quyết

| # | Mốc | Giá trị | Nguồn | Độ tin cậy |
|---|---|---|---|---|
| S1 | `T` của `cmd 1503` (đếm ngược trước chia) | **7000 ms** | server gửi | 🟡 **SUY LUẬN MẠNH** — mẫu số `7` nằm cứng trong lớp dùng chung `GameController.js:992`, và cmd 607 tương đương của Mậu Binh đo được `T = 7000` ở **8/8 khung**. Chưa có khung 1503 thật |
| S2 | `T` của `cmd 1500` (thời gian cạo/xem bài) | **CHƯA BIẾT** | server gửi | 🔴 **KHÔNG CÓ DỮ LIỆU**. Ràng buộc client: `> 1500` (không thì `delayTime(T-1.5)` âm), nên `> 4500`. Mốc tham chiếu duy nhất: Mậu Binh dùng `T = 60000` ở cả 5 khung `cmd 600` |
| S3 | `rmT` của `cmd 202` | ms còn lại của đếm ngược | server gửi | 🟡 chỉ quan sát được `rmT = 0` (bàn rỗi); ý nghĩa suy từ code |
| S4 | Khoảng `1502 → 205` (chốt sổ) | **CHỖ MÌNH TỰ QUYẾT** | — | 🔴 Đo Mậu Binh: **21,5 s** (bàn 2 người, 2 mẫu) và **29,2–30,1 s** (bàn 4 người, 4 mẫu). **KHÔNG phải hằng số** — bám theo sĩ số bàn |
| S5 | Khoảng `205 → 204` (mời sẵn sàng vòng mới) | **2,00 s** | đo thật | 🟢 **CHẮC** — 4/4 mẫu: 2019 / 2000 / 1994 / 1997 ms |
| S6 | Khoảng `204 → 1503` rồi `→ 1500` | không phải hằng | đo thật | 🔴 xem cảnh báo 5.2 |

### 5.2 🔴 CẢNH BÁO: `T = 7000` KHÔNG phải độ trễ thật

Đo đủ **5 ván** Mậu Binh trong tk2 (khoảng `607 → 600`):

| Ván | 607 lúc (t=) | 600 lúc (t=) | Khoảng | Số người |
|---|---|---|---|---|
| 1 | 863,025 | 870,049 | **7,024 s** | 2 (vừa vào bàn) |
| 2 | 9492,838 | 9499,800 | **6,962 s** | 2 (vừa vào bàn) |
| 3 | 12606,636 | 12609,470 | **2,834 s** | 4 (ván nối tiếp) |
| 4 | 12674,946 | 12677,747 | **2,801 s** | 4 (ván nối tiếp) |
| 5 | 12756,093 | 12757,239 | **1,146 s** | 4 (ván nối tiếp) |

Cả **8/8 khung 607 đều mang `T: 7000`**, nhưng server chia bài sớm hơn nhiều ở ván nối tiếp.

➡️ **Backend KHÔNG được cài "gửi 1503 rồi sleep 7000 ms mới chia".** Phải tách **hằng số hiển thị** (`T = 7000`) khỏi **bộ hẹn giờ thật**.

🔴 **Vì sao vẫn phải gửi đúng `T = 7000`:** `cc.ProgressBar` kẹp `progress` về `[0,1]`, và `ActionProgressTo.update` nội suy tuyến tính từ giá trị đã đặt về 0 trong đúng `t` giây. Với `T = 15000`: `setProgress(15/7) = 2,14` bị kẹp hiển thị thành đầy; hàm nội suy chạy 2,14 → 0 trong 15 s nên chỉ chạm mốc 1,0 ở giây thứ 8. ⇒ Người chơi thấy **thanh đầy bất động 8 giây rồi mới tụt trong 7 giây**. Đây là lỗi **hỏng-im-lặng**, nguy hiểm hơn lỗi lộ ra.

⚠️ `1503` được phát **LẠI** mỗi khi tập "đã sẵn sàng" thay đổi, không phải 1 lần/ván. Bằng chứng: 8 khung 607 nhưng chỉ 5 ván; hai khung thừa (t=1003,999 và t=1012,437) là khi có người mới vào bàn + sẵn sàng rồi rời ngay, ván không bao giờ chạy. **Backend phải xử lý được chuỗi 1503 liên tiếp không dẫn tới 1500.**

### 5.3 Các mốc do CLIENT tự chạy (đọc từ code — 🟢 CHẮC)

**Sau `1500` (DEAL_CARDS)** — `startGame` → `dealCardForPlayer`:

| Mốc (giây, tính từ lúc nhận 1500) | Sự kiện | Nguồn |
|---|---|---|
| 0 | phát `Sounds/chiabai`, ẩn bài cũ, rải chip cược, `state = PLAYING` | `:461-494` |
| 0 | `startProcessCountdown(T/1000)`: `btnFlipAllCard.opacity = 0`, `angle = 0` | `:231-238` |
| +1,10 | bắt đầu bay bài ra (`cc.delayTime(1.1)`) | `:491` |
| +1,10 → +1,90 | 3 lá lần lượt xuất phát, trễ 0,80 / 0,70 / 0,60 s (`h = 1 - (.2 + .1*r)`) | `:513` |
| bài bay tới người khác | 0,60 s, `easeBackOut` | `:512, 529-530` |
| bài bay tới mình | quãng đường / 1300 (giây) | `:518` |
| +2,3 | màn "nắn bài" bật (che đen opacity 179, 3 lá úp phóng to ×1,5 vào giữa) | `:627-643` |
| **+2,46** | `finishPhatBai()` — hết pha chia (`delayTime(1.16 + .2)`) | `:538-540` |
| **+2,66** | nếu bật "Tự động lật" thì **tự gửi 1504 với cả 3 lá** | `:540-548` |
| **+3,00** | nút "Lật tất cả" fadeIn 0,3 s — 🔴 **MỐC 3 GIÂY LÀ HẰNG SỐ, KHÔNG phụ thuộc `T`** | `:235` |
| **+T/1000 − 1,5** | nút rung (`rotateTo(.2, 15)` rồi `rotateTo(.2, 0)`) | `:236-237` |
| lật 1 lá | 0,30 s (0,15 co + 0,15 giãn) | `GameCardSprite.js:278-294` |
| lật liên tiếp nhiều lá | giãn cách **0,05 s/lá** | `:769-770`, `:1106-1112` |
| thu 3 lá review về chỗ mình | 0,35 s, giãn cách 0,075 s/lá | `:716-731` |

🔴 **Đính chính:** nút "Lật tất cả" **LUÔN fadeIn ở giây thứ 3 bất kể `T`** — `startProcessCountdown` chạy HAI action độc lập trên cùng node, một là `cc.sequence(cc.delayTime(3), cc.fadeIn(.3))` với mốc 3 là hằng số. Vấn đề khi `T` nhỏ là **thứ tự đảo lộn**: action rung (mốc `T-1,5`) bắn TRƯỚC khi nút kịp hiện, và với `T < 1500 ms` thì `delayTime` nhận số **âm**. ⇒ Ràng buộc thực tế: **`T` nên > 4500 ms**.

**Sau `1502` (FINISH_GAME)** — `finishThisGame` dựng sequence (`:854-867`):

| Kịch bản | Chuỗi | Tổng |
|---|---|---|
| **Không hoà** (`acps.length === 0`) | `showResult` @0 → `delayTime(4)` → `showResultTable` → `delayTime(1)` → `handlePendingPlayers` | **≈ 5 s** |
| **Có hoà** (N vòng) | `showResult` @0 → `delayTime(4)` bắt đầu chuỗi phụ; mỗi vòng = `showResultExtraTime` → `delayTime(1)` → `dealCardForExtraTime(acps[k])` → `delayTime(4)`. Sequence ngoài chờ cứng `delayTime(5 × acps.length)` rồi `showResultTable` → `delayTime(1)` → `handlePendingPlayers` | **≈ 4 + 5×N + 1 s** |

Mốc phụ bên trong:

| Mốc (từ lúc nhận 1502) | Sự kiện |
|---|---|
| +0,00 | nếu chưa lật hết → client tự lật hết bài mình (`if (0 == this.isDidFlipAllCard) this.flipAllCard()`) |
| +0,20 | hiện điểm của **MÌNH** |
| +1,00 … +3,50 | lần lượt lật bài + hiện điểm từng đối thủ: `getDelayTime(score) + 1`, tức `1 + chỉ_số × (2,5 / số_mức_điểm)` — **điểm thấp lật trước, cao nhất lật sau cùng** |
| bảng điểm đứng | 2,0 s (3,0 s nếu là Ba Tây của mình) |
| +3,50 (trong `showResultTable`) | hiệu ứng tiền thắng/thua bay lên 3,5 s; hiệu ứng ăn mừng người thắng 3,5 s |
| thưởng J♥Q♥K♥ trong `showResultTable` | trễ 2,5 s, đứng 2 s |
| thưởng J♥Q♥K♥ khi thấy người khác lật (`Arranged`) | trễ 0,5 s |
| lá phụ (hoà) | bay 0,3 → nghỉ 0,1 → lật 0,3 → nghỉ 0,3 → hiện điểm (đứng 2,2 s) → nghỉ 2,5 → tự xoá (tổng 3,2 s) |
| anim "Hoà so bài tiếp" | tự huỷ sau 1,0 s |

**Chip:**
- Chip cược bay vào giữa bàn đầu ván: trễ ngẫu nhiên 0–0,4 s + bay 0,7 s (`ChipCaoRuaController.js:86-90, 151-153`)
- Chip bay về người thắng cuối ván: trễ 0,6 s (0,2 s nếu > 25 chip) + bay 0,7 s, giãn 0,05 s/chip (0,01 nếu > 25) (`:170-197`)

**Khác:**
- Popup "Bàn đang chơi, xin vui lòng chờ!": trễ **0,7 s** (Ba Cây ghi đè; bản khung là 0,5 s) — `:1345-1349`
- Rời bàn có trễ (`isDelayLeave`): **3,0 s** — `GameController.js:905-910`

➡️ 🔴 **Backend KHÔNG được gửi `1503` của ván sau sớm hơn các mốc trên**, nếu không `hideALLForStart` sẽ cắt ngang hoạt cảnh kết quả. **Mốc tối thiểu tuyệt đối: 5 s + 5×N.**

### 5.4 Giữ kết nối (ping/pong) — 🔴 cài sai là game chết sau 10 giây

| Mốc | Giá trị | Hậu quả | Nguồn |
|---|---|---|---|
| Chu kỳ ping | **5,00 s** | | `WSHandlerBase.js:33` (`timeDelayPing = 5`) |
| **Không pong ≥ 10 s** | **`timeAutoReconnect`** | 🔴 **client tự `closeSocket()` và login lại** | `:57`, `:96-99` |
| Chu kỳ tự kiểm tra mạng | 3 s | | `:115-118` |
| Ngưỡng báo mạng 3 / 6 / 10 / 15 s | MEDIUM / LOW / VERY_LOW / LOST_CONNECT | đổi icon, popup "Bị mất kết nối" ở 15 s | `:125-157` |
| Backoff nối lại | 5 s, +2 s mỗi lần, **trần 15 s** | | `:366-392` |
| Popup mất kết nối còn hiện | `timeReconnect` +0,1 mỗi 3 s; đạt 10 ⇒ `closeSocket()` (≈300 s) | | `WSCardGameHandle.js:127-152` |
| Loading tự tắt | **20 s** | | `CommonPrefabsManager.js:271-296` |

Đo trên dây: 2.477 mẫu, khoảng cách ping p50 = **5.022 ms**, p90 = 5.051 ms. RTT p50 = **72 ms**, p90 = 92 ms (VPS ↔ Go88).

Khung: ↑ `["7", "Simms", "1", <seq>]` → ↓ `[6, 1, <seq>]`. `seq` tăng +1 và **reset về 0 mỗi lần `startPing()`** (`WSHandlerBase.js:71-74`), nên đừng dùng `seq` để phát hiện mất khung xuyên phiên.

### 5.5 Nhịp hỏi lại danh sách bàn (`cmd 300`)

- Chu kỳ đo được: **~10,17 s** (851/885 khoảng nằm trong dải 10–11 s). Mặc định trong code là 5 s (`GameConfigManager.js:354-355`) ⇒ có nguồn ghi đè, chưa xác định được (xem mục 7).
- 🔴 **Client NGỪNG HẲN hỏi khi đang trong phòng** (0 khung `cmd 300` trong cả 3 khoảng 174 s / 59 s / 263 s ở trong bàn), và gửi lại **ngay lập tức** khi rời: `[4,"Simms",-1]` lúc t=12(...)05,609 → `cmd 300` lúc +74 ms.

### 5.6 Bảng cấu hình thời gian ĐỀ XUẤT cho backend .NET 10

| Tham số | Giá trị đề xuất | Tính chất |
|---|---|---|
| `StartBettingMs` (`T` của 1503) | **7000** | 🔴 coi như BẮT BUỘC — mẫu số 7 nằm cứng trong lớp khung dùng chung |
| `DealCardsMs` (`T` của 1500) | **15000** (đề xuất) | 🔴 **MÌNH TỰ QUYẾT**. Ràng buộc cứng: `> 1500`; ràng buộc thực tế: `> 4500`; `> 2660` để người bật auto-flip kịp gửi. Dưới 12 s thì gần như không kịp cạo 3 lá thủ công. Mốc tham chiếu duy nhất từ Go88: Mậu Binh dùng 60000 |
| `AllRevealedGraceMs` (chốt sớm khi mọi người đã lật) | **150** (đề xuất) | 🔴 **MÌNH TỰ QUYẾT** — không có mẫu lặp lại. Xem cảnh báo dưới |
| `ResultWindowBaseMs` (1502 → 205) | **8000** (đề xuất) | 🔴 **MÌNH TỰ QUYẾT**. Tối thiểu tuyệt đối 5000 (lúc client dọn bàn); 8000 để hiệu ứng tiền 3,5 s chạy trọn |
| `ResultWindowPerTieGroupMs` | **5000 × `acps.length`** | ✅ **BẮT BUỘC** — đúng bằng `delayTime(5 * this.acps.length)` của client |
| `MoneyUpdateToReadyMs` (205 → 204) | **2000** | 🟢 đo thật, 4/4 mẫu |
| `PingIntervalMs` phía server chịu được | client ping mỗi **5000**, tự ngắt sau **10000** không pong | ✅ BẮT BUỘC |
| `configCaoRua.amountMatchShowPopNotInteract` | 5 | mặc định code, server ghi đè được qua remoteConfig |
| `configCaoRua.amountMatchKickUserAffterNotInteract` | 3 | như trên |
| `configCaoRua.enableKickUserIfNotInteract` | true | như trên |

🔴 **Cảnh báo về `AllRevealedGraceMs`:** con số "141 ms" từng được trích là **MỘT mẫu duy nhất**, không phải quy tắc. Đo đủ 5 ván Mậu Binh (khoảng từ khung 603 cuối cùng tới 602): ván 1 = 0,141 s, ván 3 = 0,163 s, **nhưng ván 4 = 13,2 s và ván 5 = 17,9 s**. Tính từ lúc chia bài tới 602 thì dải là 28,7 / 30,1 / 33,5 / 44,7 / 58,6 giây — **không có mốc nào lặp lại**. Muốn chốt tham số này thì phải tự định nghĩa nghiệp vụ, không được trích dẫn capture làm bằng chứng.

🔴 **Cảnh báo về `ResultWindowBaseMs`:** quy tắc "cửa sổ nghỉ = hoạt cảnh + 2 giây" từng được nêu là **sai** — nó dựng trên 2 mẫu được chọn lọc trong số 6 mẫu sẵn có. Đo đủ: 21,465 / 21,498 / 30,145 / 29,252 / 29,244 / 29,267 s. Đây là **chỗ mình tự quyết**, cần user chốt.

**Công thức chu kỳ một ván Ba Cây (không tính thời gian người chơi suy nghĩ):**

```
Chu kỳ = 7 (chờ chia) + T_xem_bài + 8 + 5×N (N = số vòng hoà) + 2   giây
```

Với `T = 15 s` và không hoà: **≈ 32 giây/ván**. Nếu mọi người lật nhanh (auto-flip) thì server chốt sớm, chu kỳ rút xuống **≈ 20 giây/ván**.

### 5.7 🔴 Client KHÔNG tự lật khi hết giờ — server BẮT BUỘC tự chốt

Trong `BaCayController` **KHÔNG có `scheduleOnce`, KHÔNG có `this.schedule`, KHÔNG có hàm `update`**. Toàn bộ mốc thời gian đều là `cc.Action` gắn trên node, và **không action nào bắn ra bản tin lúc hết `T`**.

Hai biến dễ hiểu nhầm:
- `timeAutoSendData = timeAutoSendDataDefault = 1.9` (`:104-105`, chỉnh ở `:1384`/`:1388` khi mất/lấy lại focus) — **RÁC chép từ Mậu Binh**. Ba Cây không có vòng `update` nên biến này không bao giờ được so sánh với gì. (Ở `MauBinhController.js:1214` nó có tác dụng thật.) **Đừng suy ra Ba Cây có cơ chế tự gửi trước hạn 1,9 giây — KHÔNG CÓ.**
- `remainingTime` — `setGameConfig` lưu nhưng **không có `update` nào trừ dần** (`GameController.js:439-448`). Chỉ là số chụp lại lúc vào bàn.

➡️ **Server BẮT BUỘC phải tự chốt ván khi hết `T` và gửi `1502`.** Client chỉ phản ứng thụ động: nhận 1502 thì `showResult` kiểm `if (0 == this.isDidFlipAllCard) this.flipAllCard()` và tự lật hết bài mình.

### 5.8 🔴 Đồng hồ đếm ngược TRONG ván là ĐỒ CHẾT

Prefab `BaCayController_23ef3f28.prefab` CÓ node `CountDown` (index 45) gồm `bar` (cc.Sprite), `lbCountTime` (cc.Label), `cc.ProgressBar` và script `ProcessCountdown`. Nhưng:

- `ProcessCountdown.SetProgressTo` — hàm duy nhất khởi động đồng hồ — **không ai gọi** (grep toàn `L00` chỉ ra chính `ProcessCountdown.js`).
- Property `processTimeCountdown` chỉ xuất hiện **2 lần**, cả hai đều là khai báo (`BaCayController.js:88` và `:1417`) — **không một dòng code nào đọc nó**.
- `resetProcessCountdown` (`:228-230`) và `stopProcessCountdown` (`:239-241`) thân hàm chỉ có `0;`.
- `startProcessCountdown(t)` **KHÔNG động vào thanh đếm ngược**; nó chỉ làm 2 việc với `btnFlipAllCard`: hiện nút sau 3 giây, và rung nút ở mốc `t − 1,5` giây.

*(Lưu ý: cờ `_active: false` trong prefab KHÔNG chứng minh được gì — thanh đếm ngược trước ván `countDownProgress` trong `CardGameTableCaoRua_c09fb89e.prefab` cũng để `false` và được bật lúc chạy bởi `CardGameTableController.js:274`.)*

➡️ **`T` của `cmd 1500` không vẽ ra đồng hồ nào trên màn hình Ba Cây.** Người chơi Go88 không thấy số giây đếm lùi trong lúc cạo rùa — họ chỉ thấy nút "Lật tất cả" hiện lên rồi rung nhắc khi sắp hết giờ. **Muốn Roy88 giống y hệt thì giữ nguyên, KHÔNG bật node `CountDown` lên** (vi phạm nguyên tắc 9 — không tự vẽ việc).

Ngược lại, thanh đếm ngược **TRƯỚC ván** (giữa các ván) thì **SỐNG**: `countDownActionProgressTo` trong prefab bàn, chạy bằng `ActionProgressTo`, kích hoạt bởi `1503`.

### 5.9 Client tự động làm gì

**a) Tự động bấm Sẵn sàng.** Server bắn `{cmd:204}` (không tham số). Client vào `autoSendReady()` (`GameController.js:381-395`, bọc trong `if (this._daNgoi)` — khởi tạo `true`):
- đang đứng xem (`_daNgoi === false`) → không làm gì
- `isHost === true` → **gửi READY ngay, vô điều kiện**
- không phải chủ bàn NHƯNG bật "tự động sẵn sàng" (`GameConfigManager.autoReady`, mặc định `true`) → gửi ngay
- còn lại: chỉ **bật nút Sẵn sàng** lên chờ người chơi bấm. **Không có bộ đếm giờ nào, client chờ mãi.**

Đo thật: 6/6 mẫu, khoảng `204 → cmd 5` = **0–8 ms**.

⚠️ Đừng suy ra "cmd 5 không phải nút Sẵn sàng của người chơi". Có enum `SET_AUTO_READY = 363`, nghĩa là **có công tắc "tự động sẵn sàng"** và tài khoản test đang bật nó. `cmd 5` VẪN là hành động của người chơi; client Roy88 vẫn phải có nút Sẵn sàng.

**b) Tự động lật bài.** Khi `isAutoFlipCard === true`, client tự gửi `1504` với đủ 3 lá ở mốc **2,66 s sau 1500**. Cờ được chốt lại **đúng lúc nhận 1500** (`this.isAutoFlipCard = this.isAutoFlipCardTarget`) và **reset về `false` mỗi lần vào bàn**.

**c) Tự động rời phòng vì không tương tác — CÓ HAI BỘ ĐẾM RIÊNG BIỆT.**

*Bộ đếm A — `_soVanKhongThaoTac`* (của lớp khung, đếm theo ván):
- `_khongThaoTac` đặt lại `true` ở cuối mỗi ván (`handlePendingPlayers`)
- xoá về `false` khi người chơi lật bài
- hết ván mà vẫn `true` và `_daNgoi === true` thì `++`; **đủ 3 thì client tự gửi LeaveRoom** (`:1296-1303`)

*Bộ đếm B — `GamePlayManager.countMatchNotInteract`* (cấu hình được):
- tăng trong `showResultTable` **CHỈ KHI** `isAutoFlipCard === 0` (bật tự lật thì không bao giờ bị tính)
- về 0 mỗi khi chạm 1 lá, bấm Lật tất cả, chủ bàn bấm Bắt đầu, hoặc gửi emoji chat
- đạt `amountMatchShowPopNotInteract = 5` → popup *"Sau 3 ván đấu nữa bạn sẽ được mời ra khỏi phòng nếu không có tương tác!"*
- đạt `5 + amountMatchKickUserAffterNotInteract = 8` → `handleKickOutUser()` → LeaveRoom

🔴 **Đính chính:** `showResultTable` (`:1248-1252`) gắn `setHideCallback` đặt `countMatchNotInteract = 0` **khi người chơi tắt popup**. Vì kiểm tra mốc kick dùng toán tử `==` chứ không phải `>=` (`:1253-1255`), **chỉ cần bấm tắt popup là bộ đếm về 0 và mốc 8 KHÔNG BAO GIỜ tới**. ⇒ Đường tự rời bàn thực sự hay xảy ra hơn là **bộ đếm A** (3 ván liên tiếp không lật).

Ba tham số `5 / 3 / true` đều bị server ghi đè được qua `remoteConfig.configCaoRua` (`:201-213`). **Không tìm thấy `configCaoRua` trong cả 2 capture** ⇒ Go88 đang chạy giá trị mặc định.

**d) Thoát giữa ván.** Bấm thoát khi `_dangPhatBai` hoặc `state === PLAYING` thì **KHÔNG** gửi `[4,…]`, chỉ đặt cờ `_subscribedToGetOut` + popup *"Bạn sẽ rời phòng khi kết thúc ván."*, rời ở `handlePendingPlayers`.

---

## 6. Mã lỗi và nhánh phụ

### 6.1 🔴 Client KHÔNG có chuỗi thử-lại-tự-động khi vào bàn thất bại

Toàn bộ nhánh thất bại của `MainGameViewModel.onWSCardJoinRoom` (`:263-282`) chỉ có 2 dòng:

```js
} else {
  CommonPrefabsManager.hideLoading();
  CommonPrefabsManager.showPopupMessageUtil(t[4]);   // hiện chuỗi server gửi
}
```

Không retry, không "thử bàn khác", không fallback. Chuỗi quan sát trên live lúc 00:08:00 là **người test tự bấm**:

```
12151,129 ↑ [3,"Simms",180,""]   ← bấm ô bàn 180
12152,026 ↑ [3,"Simms",180,""]   ← bấm lần 2 (cách 0,897 s — client KHÔNG chống double-click)
12154,027 ↑ [3,"Simms",181,""]
12158,827 ↑ {cmd:307}            ← bấm "Chơi nhanh"
12158,903 ↓ {ri:{rid:186,…},cmd:307}
12158,905 ↑ [3,"Simms",186,""]   ← ★ CHỖ DUY NHẤT TỰ ĐỘNG (cách đáp 307 chỉ 2 ms)
12159,032 ↑ [3,"Simms",182,""]
12160,564 ↑ {cmd:311}            ← bấm "Tạo bàn"
12163,951 ↑ {cmd:308,b:1000,…}   ← chọn cược rồi OK
```

**Phần tự động duy nhất** — `BaseScene.onReceiveQuickPlay` (dùng chung cho 307 / 313 / 308):
- có `ri` ⇒ đọc `ri.rid`, `ri.b`, `ri.sid`, `ri.gid`, `ri.pwd`; với gid ∈ {LIENG, XITO, POKER} đi đường `bookRoom` (315); **với Ba Cây (15) gọi thẳng `joinRoom(rid, sid, pwd)`** ⇒ `[3,"Simms",rid,pwd]`
- không có `ri` ⇒ `hideLoading()`, `isShowPopupDone = false`, hiện `mgs` nếu có, ngược lại *"Không tìm thấy phòng thích hợp!"*

⚠️ **Đáp 307 có `ri` KHÔNG bảo đảm join thành công.** Live: t=12158,903 server trả `{ri:{rid:186}}`, client tự join lúc 12158,905, rồi bị từ chối lúc 12159,014 `[3,false,150,-1,"Bạn không đủ tiền vào phòng"]`. **Backend phải kiểm tra lại điều kiện ở bước join**, và chấp nhận người chơi thấy popup lỗi ngay sau khi bấm Chơi nhanh.

⚠️ `checkMinMoney` chèn popup xác nhận *"Bàn có tiền cược lớn …"* — nhưng chỉ khi remote config `warningJoinRoomGameConfig` liệt kê **tường minh** gid 15 VÀ `b >= cfg[15]` (`GamePlayManager.js:1091-1117`). Hằng khởi tạo `5e4` trong code **không bao giờ được dùng** (biến cờ `a` là `true` khiến `t < o || a` luôn đúng). Không có config → không bao giờ có popup. Tham số bỏ-qua-xác-nhận `i = true` **chỉ áp cho cmd 308** (Tạo bàn), không phải 307/313.

### 6.2 Mã lỗi VÀO BÀN — client KHÔNG phân nhánh theo mã

Khung: `[3, <bool thành công>, <mã>, <rid|-1>, <thông báo>]`

Mẫu thật: `[3, false, 150, -1, "Bạn không đủ tiền vào phòng"]` — lặp lại **8 lần / 5 bàn** trong tk2 (t = 472,967 · 538,725 · 12151,129 · 12152,026 · 12154,027 · 12158,905 · 12159,032 · 12208,209).

🔴 **Client CHỈ đọc `t[1]` (bool) và `t[4]` (chuỗi).** Mã `150` (hay bất kỳ số nào) **không được đọc ở đâu cả**. ⇒ **Backend tự do chọn mã; chỉ chuỗi `t[4]` quyết định người chơi thấy gì.**

⚠️ Không có bảng mã lỗi nào khác được quan sát — `150` là mã DUY NHẤT bắt được. Ý nghĩa "thiếu tiền" suy ra từ **đúng một** thông điệp; không loại trừ khả năng nó là mã từ chối chung.

**Thông báo do CLIENT tự sinh** (không qua server — cần biết để không trùng lặp):

| Chuỗi | Ở đâu | Điều kiện |
|---|---|---|
| "Bạn không đủ tiền vào phòng!" | `TableCellRoomBinhThuong.js:97` | `gold < rs.mM && rs.Mu < 1000` — **chặn tại client, không gửi gì lên server** |
| "Bạn không đủ tiền vào phòng!" | `BaseScene.js:477` | đáp 315 có `mMBI > gold` |
| "Bạn không đủ tiền tạo bàn chơi!" | `BaseScene.js:504` | đáp 311 có `b` rỗng |
| "Không tìm thấy phòng thích hợp!" | `BaseScene.js:544` | đáp 307/313/308 không có `ri` và không có `mgs` |
| "Bàn đang chơi, xin vui lòng chờ!" | `BaCayController.js:1345-1348` | vào bàn lúc `gS ∈ {4,5}` nhưng `re = false` |
| "Đang tải game xin vui lòng chờ" | `BaseScene.js:567` | bấm mở scene đang tải dở |

➡️ **Backend nên ghi đúng ngưỡng vào bàn vào trường `mM`** của `cmd 300`, vì đó là con số duy nhất client dùng để **chặn sớm** trước khi gửi lên.

### 6.3 Mã lỗi ĐĂNG NHẬP — CÓ phân nhánh thật

Khung: `[1, <bool>, <mã>, <sessionId>, <zone>, <thông báo>]`. Đáp OK thật: `[1, true, 0, "K717rpB6", "Simms", null]`.

| Mã (`i[2]`) | Client làm gì |
|---|---|
| **105** | `tokenExpireCallback()` → xoá session_id, đóng cả 3 socket, popup *"Phiên đăng nhập hết hạn, vui lòng đăng nhập lại!"* |
| **104** | bảo trì: `cc.director.emit("ON_LOGIN_FAIL", i[5] ?? "Máy chủ đang trong chế độ bảo trì. Mời bạn quay lại sau.")` rồi `closeSocket(false)` — **không tự kết nối lại** |
| 4003 | chỉ khi đang đi host attest: quay về host cũ |
| khác, `i[1] === false` | `loginFailed()`: popup nội dung, `isForceStopRelogin = true`, xoá session, OK → về scene Login |
| `i[1] === true` | `isReconnect = true` rồi `loginSuccess()` |

🔴 **Backend PHẢI trả đủ 6 phần tử.** `WSCardGameHandle.js:326-329` đọc `e[e.length - 1]` (**phần tử CUỐI**, không phải chỉ số 5). Trả khung 5 phần tử ⇒ client in tên zone (`"Simms"`) ra làm thông báo lỗi.

### 6.4 Mã lỗi RỜI BÀN

Khung: `[4, <bool>, <mã t[2]>, <rid>, <lý do t[4]>, <thông báo t[5]>]`. Mẫu: `[4, true, 1, -1, 0, ""]`.

- `t[4] === 3` ⇒ `_forcedToLeaveRoom = true` (server đuổi) — client **không rời ngay**, đợi `handlePendingPlayers` cuối ván
- `t[2] === 2` ⇒ `showGameList` hiện popup nội dung `t[5]`

🔴 **Không trả lời `[4,…]` ⇒ người chơi KHÔNG THOÁT ĐƯỢC BÀN.** `sendLeaveRoom()` đặt `isClickExit = true` rồi **chờ**; `handleLeaveRoomResponse()` chỉ chạy từ `onWSCardLeaveRoom`. **Không có timeout.** Kẹt không tự thoát.

### 6.5 Lỗi chung `cmd 1` và bản tin hệ thống `cmd 7`

- `[5,{cmd:1, mgs:"…"}]` → popup `mgs` + `hideLoading()` + `isShowPopupDone = false`. **Đây là van xả duy nhất cho nút Chơi nhanh / Tạo bàn bị kẹt.**
- `[5,{cmd:7, t:<ServerMessageCommand>, message:"…"}]` → `WSCardGameHandle.processServerMessage`. `t` có nghĩa: `2` MAINTAIN (popup + `isserverKickOut = true` + đăng xuất khi bấm OK), `12` SOCKET_MAINTAIN, `3` MAIL, `10` MISSING_DOCUMENT (live gửi đều đặn `{"status":2}`).

⚠️ Nhánh `default` (`:639-651`): `if (isNullOrEmpty(t.cmd) || 7 != t.cmd || instance chưa dựng)` → popup 1 nút "THÔNG BÁO" gắn `onClickHideExitMessage` (bấm tắt khi `isserverKickOut` true sẽ **đăng xuất người chơi**); ngược lại chỉ `showNoti(e)` nhẹ. Backend nên **chỉ dùng các `t` trong `GameDefine.js:246-277`**.

### 6.6 Kết nối lại giữa ván

🔴 **Toàn bộ cơ chế vào lại nằm ở trường `lr` của gói `cmd 100` (USER_INFO)**, KHÔNG phải ở cờ `reconnect` của khung login.

```
↓ [1, true, 0, "<sid>", "Simms", null]
↓ [5, {uid, u, dn, a, g, mT, id, As:{gold}, cmd:100,
       lr: { rid: <số bàn THẬT>, pwd: "<mật khẩu bàn>", gid: 15 } }]
```

Client (`BaseScene.onUserInfoRespone`, `:396-407`):
- `reconnectData = t.lr`
- đang ở **Lobby hoặc Login** → `openReconnectRoom(t.lr.gid)`; với `gid === 15` nó `loadScene("BaCayScene")`. Khi scene mới `onLoad`, thấy `reconnectData != null` nên gửi **`[3,"Simms", lr.rid, lr.pwd, true]`** (tham số thứ 5 `true` = cờ vào lại)
- đã ở **trong scene game** → gửi ngay `[3,"Simms", lr.rid, lr.pwd]`

🔴 **Không có `lr`** ⇒ `MainGameViewModel.checkAndShowListRoom` gọi `showListRoomScene()` ⇒ **người chơi bị đá về sảnh, mất ván.** Đây là nút bấm quyết định.

Sau đó server trả `[3,true,0,-1,null]` rồi **`cmd 202` dạng vào-lại**:
- `gS = 4` hoặc `5` ⇒ `state = VIEWING`
- `re: true` ⇒ `reconnectLastGame(cs, rr)`: dựng lại chip trên bàn, `state = PLAYING`
- trong `ps[]`, phần tử của chính tôi phải có **`cs` đúng 3 lá** (vòng lặp hardcode `for (n=0; n<3; ++n)` — thiếu là `TypeError`) và `rr` (số người đã đặt cược)
- ⚠️ nếu `ps[tôi].rr` vắng mặt thì `rr` rơi về `ps.length` ⇒ chip đặt vẽ **sai số lượng mà KHÔNG báo lỗi**
- ván đã kết thúc trong lúc mất kết nối: kèm `fi` (cùng schema 1502); `fi.ps.length > 0` ⇒ `finishThisGame(fi, true)` — ⚠️ **vẫn dựng nguyên chuỗi hoạt cảnh 4s / 5s×N + 1s**, người reconnect phải xem lại ~5 giây trước khi vào được ván mới
- `re = false` mà `gS` vẫn 4/5 ⇒ "vào xem": dựng chip giả `BetForUserReconect` + popup *"Bàn đang chơi, xin vui lòng chờ!"*

🔴 **Reconnect KHÔNG khôi phục được bài đã lộ của ĐỐI THỦ.** Trong `onGetInGameTableInfo` client chỉ đọc `p.cs` của **đúng entry trùng userID của mình** (`:333-341`); `ps[].cs` của người khác bị bỏ qua hoàn toàn. Người vào lại giữa ván sẽ thấy bài đối thủ **úp hết tới tận 1502**.

➡️ **Giải pháp backend (đã kiểm chứng bằng mô phỏng, hợp lệ vì rơi vào trường hợp "một lần cả 3"):** ngay sau `202` có `gS ∈ {4,5}`, **bắn thêm một khung `1504` cho mỗi đối thủ đang có lá lộ**, `cs` = toàn bộ lá họ đã lộ.

**Cờ `reconnect` trong khung login** — đừng dùng để suy nghiệp vụ. Nó phản ánh vòng đời của **đối tượng `WSHandlerBase` trong tab hiện tại**, không phải vòng đời phiên người chơi: tệp tk2 có HAI lần login zone `Simms` (t=272,506 và t=309,712), **cả hai đều `reconnect: false`** vì tải lại trang sinh instance mới.

Ba nguồn sinh login lại: (1) mất pong ≥ 10 s; (2) socket đóng (`onWSClose` → `isNeedLogin = true`, `isReconnect = true`, backoff); (3) app trở lại foreground sau khi ẩn ≥ 5 s (native) / 20 s (trình duyệt) và không ở Lobby.

**Device attest (kiểu 9 lên / 8 xuống):** nếu host không phải host attest thì bỏ qua hoàn toàn. Backend tự viết **không cần** làm gì — chỉ cần đừng chạy trên host khiến `isAttestWsUrl()` trả `true`.

### 6.7 🔴 Những chỗ backend không gửi là UI KẸT CỨNG

Xếp theo mức nguy hiểm.

**★★★ K1 — Join trả `true` nhưng không gửi `cmd 202`. Điểm chết số 1.**

`onWSCardJoinRoom` gọi `showLoading(true)` rồi `walkUpBase(this)` — bật node bàn nhưng để **opacity 0, scale 0** (vô hình). Chỉ `GameController.onGetInGameTableInfo` (xử lý 202) mới đặt `opacity = 255, scale = 1`, ẩn `roomController.node` **và gọi `hideLoading()`** (`:397-404`).

Không có 202: loading che màn 20 s rồi tự tắt, **bàn vẫn vô hình**, người chơi **vẫn nhìn thấy danh sách bàn** — nhưng phía server họ **đã ngồi trong phòng**. Không thoát được trừ khi bấm bàn khác hoặc thoát scene.

Thêm nữa: `_thisPlayerView` sẽ `null` ⇒ `flipAllCard` (`:700`) và `reconnectLastGame` (`:416`) ném lỗi.

**★★★ K2 — Nhận `cmd 308` (tạo bàn) mà không trả lời. 🔴 ĐÂY LÀ LỖI GO88 ĐANG MẮC.**

Live 00:08:12,9: client gửi `{cmd:308, aid:1, gid:15, b:1000, Mu:9, iJ:true, inc:false, pwd:""}` và **không có bất kỳ đáp nào** — mặc dù socket vẫn phục vụ bình thường (ping/pong + 4 vòng `cmd 300` trong 44 giây đó).

`TaoBanViewController.btnOKPress` đã `showLoading()` và `RoomController.onClickTaoBan` đã đặt `isShowPopupDone = true`. Hai cờ này chỉ được gỡ bởi: đáp 308/307/313, hoặc đáp 311, hoặc đáp 315, hoặc gói lỗi `cmd 1`, hoặc **hết 20 s timeout của loading**, hoặc `onWSCardJoinRoom` (`MainGameViewModel.js:266` đặt `isShowPopupDone = false` ngay đầu hàm, không phân biệt thành/bại).

⇒ Nút "Tạo bàn" và "Chơi nhanh" **chết đúng 20 giây**.

➡️ **`cmd 308` LUÔN phải có đáp:** `{ri:{…}, cmd:308}` (client tự join) **hoặc** `{mgs:"…", cmd:308}` **hoặc** `[5,{cmd:1, mgs:"…"}]`.

**★★★ K3 — Không gửi `cmd 300` sau khi mở scene hoặc sau khi rời bàn.** `MainGameViewModel.onLoad` gọi `showLoading(true)` rồi `GetListRoom()`. Chỉ `onGetListTableSuccess` mới `hideLoading()`. Không đáp ⇒ 20 s loading trắng, sau đó sảnh **rỗng**.

**★★★ K4 — `cmd 300` trả `pR: null` hoặc `srs: null`.** `updateListFull` chỉ áp mặc định `[]` khi tham số là `undefined`. `initListRoom` sau đó làm `this.pR.forEach(...)` và `this.srs.forEach(...)` (**không điều kiện**). Gửi JSON `null` ⇒ **TypeError, sảnh không dựng được lưới bàn**.

Go88 với gid 15 bỏ hẳn hai khoá (gói chỉ có `{rs, cmd}` — kiểm 141/141 gói). *(Lưu ý: các gid khác vẫn gửi `pR` mảng rỗng — 855/1032 gói toàn bộ có `pR`.)*

➡️ **Hoặc bỏ hẳn `pR`/`srs`, hoặc gửi mảng rỗng. TUYỆT ĐỐI không `null`.**

**★★ K5 — Không gửi `cmd 204`.** `autoSendReady()` **chỉ** được gọi từ nhánh 204. Không có 204: nút "Sẵn sàng" không bao giờ `active = true`, chủ bàn cũng không tự gửi ready ⇒ **bàn đứng ở WAITING vĩnh viễn, không timeout, không popup.** Kẹt **không tự thoát**.

**★★ K6 — Không gửi `cmd 1503` hoặc gửi `T <= 0`.** `startBetting` `return` ngay ⇒ không có vòng đếm ngược. Với Ba Cây, 1503 còn kiêm `hideALLForStart()` + `ClearAllChipInTable()` + `resetNanBai()` + `checkAndClearCardOfMine()` ⇒ **bài và chip ván trước còn nguyên trên bàn khi ván mới chia.**

**★★ K7 — `cmd 1500` có `lpi` sai hoặc thiếu `uid` của tôi.** `locPlayingPlayer` dựng lại `players`/`playersPlaying` **chỉ từ `lpi`**. Nếu `uid` tôi không nằm trong `lpi`, `finishPhatBai()` đặt `state = VIEWING` ⇒ **tôi có bài trên tay nhưng client coi mình là khán giả, nút lật bài không ăn.**

**★★ K8 — Không trả lời `[4, "Simms", -1]`.** Xem 6.4.

**★★ K9 — Đáp `cmd 311` với `b` không phải mảng.** `e.b.length` ném TypeError; `hideLoading()` đã chạy trước nên không treo, nhưng nút Tạo bàn **im lặng không phản ứng**.

**★ K10 — `cmd 7` với `t` lạ.** Xem 6.5.

**★ K11 — `cmd 202` thiếu `gS` / `rmT`.** Xem 2.7.

**★ K12 — `cmd 310`/`317` thiếu `As`.** TypeError ngay trong `switch`, hỏng cả khung tin.

### 6.8 Bảng kiểm nhanh cho backend

| Client gửi | Backend **bắt buộc** trả | Hậu quả nếu im lặng |
|---|---|---|
| `[1,…]` login | `[1, bool, mã, sid, zone, msg]` (**đủ 6 phần tử**) + `cmd 100` (kèm `lr` nếu đang ngồi bàn) | kẹt màn login |
| `[3, zone, rid, pwd]` | `[3, bool, mã, -1, msg]` + **`cmd 202` nếu true** | **K1** |
| `[4, zone, -1]` | `[4, true, 1, -1, 0, ""]` | **K8** |
| `["7", zone, "1", n]` | `[6, 1, n]` trong **< 10 s** | client tự đóng socket |
| `{cmd:300}` | `{cmd:300, rs:[…]}` — **không `pR`/`srs` null** | K3, K4 |
| `{cmd:307}` | `{cmd:307, ri:{…}}` **hoặc** `{cmd:307, mgs:"…"}` | nút Chơi nhanh chết 20 s |
| `{cmd:308}` | `{cmd:308, ri:{…}}` **hoặc** `{cmd:308, mgs:"…"}` | **K2 — lỗi Go88 hiện tại** |
| `{cmd:311}` | `{cmd:311, b:[…lọc theo số dư…], mB:n}` — `b` là MẢNG | K9 |
| `{cmd:5}` ready | `{cmd:5, uid, dn}` phát lại | icon Sẵn sàng không lên |
| `{cmd:698}` start | `1503` rồi `1500` | bấm Bắt đầu không có gì xảy ra |
| `{cmd:1504}` lật bài | `{cmd:1504, uid, cs:[LÁ MỚI]}` cho **người khác** | không sai chức năng, nhưng mất hẳn cảm giác "cào rùa" |
| — (server chủ động) | `204` mỗi lần cần giục ready | **K5 — bàn chết vĩnh viễn** |
| — (server chủ động) | `1502` khi hết `T` | **client KHÔNG tự chốt** (5.7) |

---

## 7. Khác biệt giữa Ba Cây Go88 và Ba Cây cũ của mình

### 7.1 Bối cảnh bản cũ

`BettingGame.BaCay`, deploy `C:\IIS\API\cBaCay`, **VẪN ĐANG CHẠY THẬT** (~31–43 giây/ván, mode 31 s, đo trên `eCardGame.ThreeCardDB`).

Engine sống duy nhất: class **`AbstractBaCayGameLoop`** nằm trong `GameLoops/BienGameLoop.cs` (`Factories/BaCayGameFactory.cs:60` là chỗ duy nhất `new`). `GameLoops/_AbstractBaCayGameLoop.cs` và `GameLoops/ChuongGameLoop.cs` là **code chết** — đọc nhầm sẽ rút ra luật SAI (ví dụ `_AbstractBaCayGameLoop.StartFinishPhrase` có `Thread.Sleep(20000)`, không phải 2000).

⚠️ **Đọc DB thì phải UNION `GameSessionsEven` + `GameSessionsOdd`** (ván ghi luân phiên); `GameSessionsAll` hiện **rỗng 0 dòng**.

### 7.2 Bảng đối chiếu

| # | Điểm | **Ba Cây CŨ** (đang chạy) | **Cào Rùa Go88** | Bản .NET 10 đang viết theo bên nào |
|---|---|---|---|---|
| 1 | Bộ bài | **36 lá** (A..9, không 10/J/Q/K) | **52 lá** (`code` 0..51) | Go88 |
| 2 | Tổng chia hết 10 | **= 10 điểm, CAO NHẤT** | **= 0, BÙ, THẤP NHẤT** (anim `bu`) | Go88 |
| 3 | Hạng đặc biệt | 10 Át Rô > Vảy (sảnh đồng chất, ×4) > Sáp (ba lá giống, ×3) — **nhưng Sáp/Vảy đã TẮT**, mọi bàn tạo với `rule = 0`; chỉ 10 Át Rô còn tác dụng | **Ba Tây** = 3 lá J/Q/K bất kỳ chất → điểm 999, thắng tuyệt đối | Go88 |
| 4 | Thưởng bộ hoa | **Không có** (bộ bài không có J/Q/K) | **J♥Q♥K♥ → ×3 mức cược**, 🔴 **CLIENT TỰ CỘNG** | Go88 |
| 5 | Hoà điểm | So lá lớn nhất; **Át Rô mạnh tuyệt đối**; ngoài ra so `OrdinalValue` = **CHẤT trước rồi SỐ** (bích<tép<cơ<rô, vì offset 0/9/18/27); bằng nữa thì **chuông thắng** | **Rút thêm lá** (`acps`), nhiều vòng nếu cần, mỗi vòng ngốn 5 s UI | Go88 |
| 6 | Nhà cái | 🔴 **CÓ CHUÔNG** luân phiên, đối đầu từng người, bán/mua chuông | 🔴 **KHÔNG có chuông** — nồi chung, client không có khái niệm nhà cái | Go88 |
| 7 | Vòng cược | Người chơi chọn số tiền `MinBet..MaxBet` trong 12 giây | **KHÔNG có** (xem 3.2 — `BaCayMessageHandler` là code chết, đệ quy vô hạn) | .NET 10 (đúng) |
| 8 | Góp Gà (61) / Đánh Biên (62) | 🔴 **CÓ, ĐANG CHẠY THẬT**: ~800 ván gà + ~650 ván biên trong 24h | Không có dấu vết nào trong client Go88 (grep `assets/BaCay` + 7 tệp script: 0 hit về "gà") | Bỏ hẳn |
| 9 | Số ghế | **7** | **9** (`Mu: 9`) | Go88 (9) |
| 10 | Mức cược | 12 mức 100 → 500.000 (chỉ STAR), bàn sinh động | **8 bàn CỐ ĐỊNH** rid 180–187: 100/500/1.000/2.000/5.000/10.000/20.000/50.000 | Chưa chốt |
| 11 | Nhịp ván | ~31 s (mode), đuôi tới 43 s khi chuyển chuông | ❓ chưa bắt được ván thật | ~23 s theo `BaCayTableOptions` |
| 12 | Rake | **4%** trên **lãi ròng**, **SQL cắt** qua `GameRoomTypes.PrizeRate = 0.96`; 🔴 Gà(61)/Biên(62) `PrizeRate = 1.0` ⇒ **rake 0% — lỗ rò có thật** | ❓ không rút được từ client | 4% do C# tự cắt, **không ghi sổ** |
| 13 | Tiền sàn | Trừ NGAY khi đặt + khoá tiền đầu ván (`(số người−1)×MaxBet×2` cho chuông) | — | **Không trừ trước**, chỉ đi tiền 1 lần lúc chia tiền |
| 14 | ID bot | **DƯƠNG** trong engine, đổi dấu khi ghi sổ (`ConvertUtil.AccountIdBot`) | — | **ÂM** luôn (`BotIdentity.HopLe => AccountId < 0`) |
| 15 | Loại tiền | Chỉ **STAR** (`moneyType != 1` bị chặn thẳng) | — | Không phân biệt |
| 16 | Ghi sổ | 3 nhịp SQL: `SP_GameSession_CreateGameSession_WithPar` → `CreateTransaction` (lock/unlock) → `SP_GameRoomsAll_Finish` | — | Đi thẳng `SP_Transaction_Exchange`, **bỏ hẳn `GameSessionsAll`/`GameSessionAccounts*`** ⇒ mất đường đối soát |

### 7.3 Đã có sẵn gì dùng lại được trong `C:\Server\CardGame` (.NET 10)

🟢 **DÙNG LẠI NGUYÊN — khung, không dính luật:**

| Tệp | Nội dung |
|---|---|
| `src/CardGame.Contracts/Envelope.cs` | Khung Simms `[type, zone, target, {cmd,…}]` |
| `src/CardGame.Contracts/Protocol.cs` | `MsgType` 1-8, `MsgRes`, `Err` (giữ −520, thêm −98), `GameId` dùng **đúng dải cũ** (BaCay = 51) |
| `src/CardGame.Contracts/RoomInfo.cs` | Mô tả bàn cho sảnh |
| `src/CardGame.Server/Net/` (11 tệp) | `Dispatcher`, `Connection`, `ConnectionRegistry`, `MessageBuffer`, `TokenBucket`, `IIdempotencyStore` + Redis + in-memory, `ChatService`, `IGameModule` |
| `src/CardGame.Server/Table/` | `GameTable` (ghế, ngủ đông, broadcast), `Seat`, `TableRegistry`, `TableTicker` |
| `src/CardGame.Server/Lobby/` | `LobbyService` (QuickJoin/JoinRoom/CreateRoom), `LobbyBroadcaster` |
| `src/CardGame.Server/Auth/` | `LegacyTokenValidator` — đọc **access_token hệ cũ** (TripleDES + SHA256) |
| `src/CardGame.Server/Wallet/` | `SqlWallet` gọi `dbo.SP_Transaction_Exchange`; đã map `GameId.BaCay → "eCardGame.ThreeCardDB"` ⇒ **sổ cái liền mạch** |
| `src/CardGame.Server/Bots/` | `BotDirector`, `BotIdentity` + `SqlBotProvider` đọc `EmulatorGame.dbo.BotCardGames` (**cùng kho bot với bản cũ**) |
| `docs/PROTOCOL.md` | Hợp đồng giao thức |

🟡 **VIẾT CHO CÀO RÙA — phải quyết trước khi dùng:** `Contracts/Games/BaCayCmd.cs` (dải 51000-51999, client chỉ có `Flip`), `Games/BaCay/Rules/*` (52 lá, 0 là bù, Ba Tây, J♥Q♥K♥ ×3, `MucBaoDam = tienSan × 3`), `Games/BaCay/State/BaCayRoundState.cs` (nhịp pha Confirm 4s / Dealing 3s / Flipping 7s / Showdown 4s / Extratime 3s / Settling 4s, `VongRutThemToiDa = 5`), `Games/BaCay/Phases/*` (6 pha), `Games/BaCay/BaCayModule.cs` (`DefaultMaxSeat = 9`).

🔴 **CHƯA CÓ / CHƯA CẮM:** `appsettings.json` có `ConnectionStrings:BettingGameCore` **rỗng**, `Redis` **rỗng**, `Auth:SignalSecret` **rỗng** ⇒ hiện chạy bằng `DevWallet` + `InMemoryIdempotencyStore`. Chưa có module nào ngoài BaCay. `Protocol.cs` **không khai `BaCayGa = 61` / `BaCayBien = 62`** và `SqlWallet.DbOf` cũng không map — nếu quyết GIỮ Gà/Biên thì phải mở cả hai chỗ này.

⚠️ 🔴 **Dải cmd của bản .NET 10 (51000-51999) KHÔNG khớp Go88 (1500-1504).** Muốn client Go88 chạy được thì phải đổi sang dải Go88.

### 7.4 Cạm bẫy đã biết của bản cũ (BÁO, chưa sửa — tham khảo khi thiết kế bản mới)

1. 🔴 **`Web.config` SOURCE bật đường ép bài, LIVE thì tắt.** Source `BettingGame.BaCay\Web.config:17`: `<add key="DataTestFile" value="~/App_Data/data_test.txt"/>` — **ĐANG BẬT**; live đã comment. `Deck.Shuffle()` gọi `CreateDataTest()` TRƯỚC khi xáo và `if (CreateDataTest()) { return; }` ⇒ **thoát luôn, vòng xáo bài không bao giờ chạy, ván nào cũng y hệt ván nào**. **Deploy đè `Web.config` từ source lên live = mở lại cửa ép bài.**
2. 🟡 `SearchOwner` sắp xếp bằng `players.Sort((a,b) => (int)(aMon - bMon))` — **ép hiệu hai số dư `long` về `int`**. Server có ví hàng nghìn tỷ ⇒ hiệu vượt dải `int` làm comparer mâu thuẫn ⇒ `List.Sort` ném `InvalidOperationException` ⇒ **giết cả ván**. Chỉ chạy khi KHÔNG AI đủ điều kiện làm chuông nên rất khó phát hiện.
3. 🟡 `SearchOwner` chọn chuông bằng `new Random()` **tạo mới mỗi lần gọi** — trên .NET Framework seed theo `Environment.TickCount`, hai bàn chọn trong cùng 1 tick ra **cùng chỉ số**.
4. 🟡 `SP_GameRoomsAll_Finish` live vẫn `DECLARE @_Amount INT` — biên an toàn mỏng ở mức cược lớn.
5. 🟡 Gà/Biên rake 0% nhưng client vẫn hiển thị đã trừ `MoneyPercent` ⇒ số người chơi thấy và số vào ví **lệch nhau**.

---

## 8. Câu hỏi còn bỏ ngỏ

Xếp theo mức độ chặn việc.

### 🔴 Chặn việc — phải chốt trước khi code

**Q1. Luật nào? Bê nguyên Cào Rùa Go88 hay giữ luật cũ?**
Đây là quyết định lớn nhất. (a) Go88: 52 lá, 0 là bù, Ba Tây, J♥Q♥K♥ ×3, nồi chung, KHÔNG chuông, 9 ghế — đúng mục tiêu "hai anh em sinh đôi", nhưng game bài của mình **đổi luật hoàn toàn với người chơi cũ**. (b) Giữ luật cũ (36 lá, 0→10 điểm cao nhất, có chuông + gà + biên) và chỉ thay tầng dây — nhưng khi đó **client Go88 sẽ không vẽ đúng** (điểm hiển thị do client tự tính từ mã lá, xem 4.3). Quyết định này làm lại hoặc giữ nguyên toàn bộ `Games/BaCay/Rules`, `State`, `Phases`.
*Cách làm rõ:* user chốt. Nếu chọn (a) thì nên mở `C:\Reverse\go88\assets\resources\Help\luatCHoiBaCay.png` đối chiếu luật chính thức Go88 (ảnh này chưa được đọc trong lần rà này).

**Q2. `T` của `cmd 1500` là bao nhiêu ms?**
Không có dữ liệu thật (Go88 đã tắt Ba Cây, không tệp cấu hình nào trong bản dịch ngược ghi con số). Ràng buộc client: `> 1500`, thực tế `> 4500`, nên `> 12000` để kịp cạo 3 lá thủ công. Mốc tham chiếu duy nhất từ Go88: Mậu Binh dùng 60000.
*Cách làm rõ:* đề xuất **15000**; hoặc chấp nhận đây là chỗ mình tự quyết; hoặc quan sát Go88 thật từ IP Việt Nam nếu game được bật lại.

**Q3. Luật chia tiền (ai thắng/thua bao nhiêu) và có rake không?**
Client hoàn toàn không biết — chỉ vẽ `mX`. Cào Rùa Go88 là so bài vòng tròn giữa mọi người hay có nhà cái ngầm ở server? Client KHÔNG có khái niệm nhà cái (chỉ `isHost` = chủ phòng). Cần chốt luật chia tiền + rake ở phía backend.
*Cách làm rõ:* quyết định nghiệp vụ thuần tuý; tham khảo mô hình rake 4% của bản cũ và memory `bot-money-model`.

**Q4. `mX` / `m` trong `1502` có bao gồm thưởng J♥Q♥K♥ không? Và Go88 có thực sự chi thưởng này không?**
Hợp đồng đã chốt ở 3.5: backend trả số **CHƯA cộng**. Nhưng vẫn cần xác nhận Go88 có trả tiền thật tương ứng hay `bonusJQKHeartMultiply = 3` chỉ là hiệu ứng suông — không có ván Ba Cây nào trên dây để đối chiếu.
*Cách làm rõ:* quyết định nghiệp vụ; nếu quyết có thưởng thì nhớ gửi `205`/`317` chốt số dư thật.

**Q5. Ghi sổ: giữ luồng 3 SP cũ hay đi thẳng `SP_Transaction_Exchange`?**
Bản .NET 10 bỏ hẳn `GameSessionsAll`/`GameSessionAccounts*` và cơ chế rake bằng `GameRoomTypes.PrizeRate`. Có chấp nhận **mất đường đối soát/báo cáo Ba Cây** không?
*Cách làm rõ:* cần kiểm thêm — chưa đọc `SP_Transaction_Exchange` để biết nó có tự sinh dòng `GameSessionAccounts*` hay không.

**Q6. Có giữ Góp Gà (61) và Đánh Biên (62) không?**
Cả hai ĐANG CHẠY THẬT (~800 + ~650 ván/24h) nhưng bản .NET 10 đã bỏ hẳn, và Go88 không có. Nếu bỏ thì phải thông báo người chơi; nếu giữ thì phải thiết kế lại vì chúng bám chặt vào mô hình chuông, và phải mở `Protocol.GameId` + `SqlWallet.DbOf`.

### 🟡 Cần chốt nhưng không chặn

**Q7. Cửa sổ nghỉ sau `1502` (`ResultWindowBaseMs`): 8 giây hay sát mức tối thiểu 5 giây?**
Đo Mậu Binh: 21,5 s (2 người) / 29,2–30,1 s (4 người) — không phải hằng số, bám theo sĩ số. Chọn giữa "giống Go88 về nguyên tắc" và "ván chạy nhanh hơn".

**Q8. `roomTarget`: trả `-1` (bê nguyên Go88, nhãn số bàn hiện "Chống Vây") hay trả rid thật (dễ hỗ trợ khách hàng hơn, nhưng khác Go88)?**

**Q9. Mức cược: giữ 12 mức 100→500.000 của mình hay bê 8 mức cố định của Go88? Bàn sinh động hay 8 bàn cố định rid 180-187?**
⚠️ Ràng buộc cứng: mức cược ngoài 8 số của `ChipCaoRuaController` **sẽ không hiện chip nào**.

**Q10. Trần số vòng rút thêm khi hoà (`acps.length`)?**
Client hỗ trợ N vòng tuỳ ý, không có giới hạn trên, nhưng **mỗi vòng ngốn cứng 5 giây UI**. Bản .NET 10 đang đặt `VongRutThemToiDa = 5` (⇒ tối đa 25 giây chờ).

**Q11. Quy ước dấu ID bot: DƯƠNG (như engine cũ) hay ÂM (như bản .NET 10)?**
Chốt một bên để khỏi lẫn hai sổ cái.

**Q12. Nhịp ván mong muốn: ~31-32 s (như bản cũ) hay ~23 s (theo `BaCayTableOptions`)?**
Ván ngắn hơn = thu phế nhiều hơn nhưng khác cảm giác chơi cũ.

**Q13. Có cho phép TẮT hẳn `DataTestFile` trong `Web.config` SOURCE của bản cũ không?** (Đang bật ở source, tắt ở live — deploy đè là mở lại cửa ép bài.) Đây là sửa config nên phải xin phép.

### ⚪ Chưa biết, ảnh hưởng nhỏ

**Q14. `pS` (trạng thái người chơi) mang ý nghĩa gì cho từng số?** Client Ba Cây chỉ kiểm `pS === 2 || pS === 3` = "đang trong ván". Capture chỉ thấy `pS = 1` lúc bàn rảnh. 0/4/5 chưa rõ.

**Q15. `gS` (trạng thái phòng): đã chắc `4`/`5` = ván đang diễn ra, capture cho thấy `1` = đang chờ. Còn 0/2/3?**

**Q16. `rmT` khi bàn đang đếm ngược / đang trong ván là bao nhiêu?** Chỉ bắt được `rmT = 0` (bàn rảnh). Go88 gửi "còn lại bao nhiêu ms của pha hiện tại" hay "tổng thời gian pha"?

**Q17. `remoteConfig.configCaoRua` — Go88 có ghi đè không và bằng giá trị nào?** Hai capture không chứa payload remoteconfig nào ⇒ chỉ biết mặc định `5 / 3 / true`. Roy88 có định cấu hình lại 3 tham số này không?

**Q18. Nguồn ghi đè `timeRefreshListRoom`?** Code mặc định 5 s nhưng live đo được **10,17 s**. Tệp cấu hình không nằm trong capture.

**Q19. Vì sao `mM == b` ở gid 15** trong khi Mậu Binh `10×b`, TLMN `2×b`, Catte `3×b`? Và vì sao 49.900 vàng vẫn bị từ chối ở bàn `mM = 100`? ⇒ Server còn một ngưỡng ẩn không phản ánh ra client, hoặc game đã bị khoá hẳn. **Không phân biệt được từ dữ liệu hiện có.**
*Cách làm rõ:* 🔴 **thí nghiệm rẻ nhưng quyết định** — nạp cho tài khoản test số dư lớn (ví dụ 5.000.000) rồi thử vào `rid 180` lần nữa. VẪN mã 150 ⇒ Ba Cây tắt ở tầng server, chốt hẳn. VÀO ĐƯỢC ⇒ bắt được ván Ba Cây thật, biến toàn bộ mục 3 từ "suy từ code" thành "đo từ dây". **Đây là việc duy nhất có thể nâng độ tin cậy của hợp đồng này.**

**Q20. `aG` (`"G"` ở phòng hệ thống game khác vs `"__UNKNOWN__"` ở cả 8 phòng gid 15), `ahp`, `inc` — client đọc ở đâu?** Nghi là cờ nhóm đại lý / ẩn danh. *(Đã loại trừ: `__UNKNOWN__` KHÔNG phải cờ riêng gid 15 — gid 4/5/7 cũng có ở phòng người chơi tạo.)*

**Q21. `cmd 103` VERIFY_PHONE_NUMBER, `322` LOAN_MESSAGE, `339` GET_MAX_LOAN, `330`/`335` REFRESH_JAR(S), `666` WON_JACKPOT** có trong enum nhưng không xuất hiện trên live và không thấy nhánh xử lý trong luồng game bài. Giả định không cần cho Ba Cây — xác nhận trước khi bỏ hẳn.

**Q22. `gid 18` (Catte) cũng `uC` max = 0 trên 24 dòng mẫu, `gid 6` (Poker) 2 dòng `uC = 0`** — có thể cũng đã tắt, nhưng mẫu quá ít. Nếu định bê thêm game ngoài Ba Cây thì phải kiểm riêng trước khi lên kế hoạch bắt gói.

---

## 9. Phụ lục — cạm bẫy khi bê prefab/script sang Roy88

Theo quy tắc CẤM đổi tên của `CLAUDE.md`:

**1. Không đổi tên 12 `@property`** đang bind trong prefab Ba Cây:
`listPlayerCardPos`, `listCardPositionExtratime`, `playerCardPosWhenDone`, `prefabBaCayScoreUI`, `prefabBaCayAnimExtratime`, `nodeNanBai`, `blackLayer`, `processTimeCountdown`, `chipController`, `particleCaoRua`, `btnFlipAllCard`, `toggleAutoFlipAllCard`
(+ kế thừa từ `GameController`: `playerAvartaPrefabs`, `btnInvitePrefabs`, `prefabsGameCard`, `listBtnInvitePos`, `prefabsCardGameTableController`)

**2. Không đổi tên 2 hàm bị nút gọi** trong `BaCayController_23ef3f28.prefab`: `buttonFlipAllCardClick`, `onSwitchButtonAutoFlipAllCard`.
Prefab bàn `CardGameTableCaoRua_c09fb89e.prefab` còn: `sendReady`, `sendStart`, `onBackClick`, `onClickBtnChat`.

**3. `cid` trong prefab phải khớp `uuid` trong `.meta`:**

| cid | uuid | Script |
|---|---|---|
| `bf2a6tJriVK4Y1SKMLqohcg` | `bf2a6b49-ae25-4ae1-8d52-28c2eaa21720` | BaCayController |
| `e726fBQ9adBO5mn95909yWU` | `e726f050-…` | BaCayScene |
| `7956aGt/VRLPIhWzZ7lh+SJ` | `7956a1ad-…` | ChipCaoRuaController |
| `1886f4nYYFMOarrnCpQFvt/` | `1886fe27-…` | ParticleCaoRua |
| `db73d3IEp9O/IZR7NkPoMkR` | `db73ddc8-…` | BaCayScoreUI |
| `5c877+9V39IepRTvEK5WhyJ` | `5c877fbd-…` | BaCayAnimExtratime |
| `d410cWVjWZACYatha2hrneq` | `d410c595-8d66-4009-86ad-85ada1ae77aa` | ProcessCountdown |

**4. Bản dựng 2.4.10 KHÔNG đổi script:** `diff C:/Reverse/go88_reverse` vs `C:/Reverse/go88` cho toàn bộ 7 tệp Ba Cây → **giống hệt từng byte**. Yên tâm dùng bản `go88`.

**5. Tài sản Ba Cây rất gọn:** `assets/BaCay/` chỉ có 4 ảnh (`caorua_mid_table`, `club`, `diamond`, `spade`), 2 plist (`atlas_1ae528df`, `particle_corochuonbich_95c154cd` + `heart.png`), 2 spine (`caorua_tinh diem`, `Go_JQK`), 14 prefab (1 controller + 1 bàn + score UI + extratime + particle card + 9 chip màu), 1 scene. Ảnh trợ giúp ở `assets/resources/Help/PopupHelpBaCay.prefab`.

**6. Lớp giả (shim) phải viết cho các "trục" mà `BaCayController` gọi tới:**
`GameController` (lớp cha, lớn nhất), `GamePlayManager` (userID, gameID, roomID, countMatchNotInteract, checkBaoTriGame), `CardGameCommonRequest` (sendArranged / sendArrayArranged / sendReady / sendStart / sendLeaveRoom / GetListRoom), `WSCardGameHandle`, `MessageCardGameHandler` (enum), `CommonPrefabsManager` (popup), `MusicPlayer`, `GameConfigManager` (remoteConfig, isAnDanh, canUseSocketXD), `PoolManager`, `AnalyticsManager`, `GameCardSprite`/`GameCardSpriteType`, `GameZOrder`, `StringUtil`, `ProcessCountdown`.

**7. Lỗi tiềm ẩn ĐÃ CÓ SẴN trong code Go88 — ghi nhận, ĐỪNG "sửa" khi bê:**
- `Arranged` lặp `s` tới `t.cs.length` nhưng lấy `i[s]` từ mảng ngắn hơn — chỉ chạy đúng khi `len(t.cs) === len(i)`. Đây là **ràng buộc cứng của hợp đồng**, không phải bug cần vá ở client (xem 3.6).
- `showResult` dùng `this.state === PLAYING` nên **người xem (VIEWING) không thấy ScoreUI của ai cả**.
- `hideAllCard` (`:870-882`) bỏ qua người có cờ `binhLung`/`mauBinh` — cờ Mậu Binh, ở Ba Cây luôn `false`.
- `sendKickUser` dựng khung 3 phần tử `[5, zone, {cmd:3, uid}]` — **thiếu ô đích**, chức năng kick chưa bao giờ tới đúng phòng.
- Gói `317` của Go88 thiếu `vip`/`chip`/`safe` ⇒ `GamePlayManager.vip/chip/goldSafe` bị gán `undefined` sau mỗi gói.

---

*Hết. Mọi sửa đổi phải giữ nguyên tắc: một khẳng định kỹ thuật = một bằng chứng `tệp:dòng` hoặc `capture t=<giây>`.*
