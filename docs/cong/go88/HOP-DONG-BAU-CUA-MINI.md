# Hợp đồng dây: Bầu Cua Mini (`ktmn_5998`, mã chuẩn 4012)

Ngày: 2026-12-27 · Trạng thái: ĐANG DỰNG (chat 22 đợt 4) — tài liệu này là phần đọc client, chốt trước khi viết mã.

Mục lục: 1 Phạm vi và nguồn · 2 Vào game · 3 Lệnh lên · 4 Khung xuống · 5 Cửa cược và bảng trả · 6 Hũ ·
7 REST · 8 Từ chối · 9 Khác với Xì Dách 7994 và Sicbo 3998 · 10 Câu đã chốt, câu còn mở

Nền chung của nhóm Ktek: [`KHAO-SAT-KTEK.md`](KHAO-SAT-KTEK.md) §2. Mẫu đã chạy trên cùng cửa: [`HOP-DONG-XI-DACH.md`](HOP-DONG-XI-DACH.md).
Hũ: [`../../THIET-KE-HU.md`](../../THIET-KE-HU.md). Họ `BauCua` (luật thuần, bảng ván): [`HOP-DONG-BAU-CUA.md`](HOP-DONG-BAU-CUA.md).

## 1. Phạm vi và nguồn

Một ô sảnh `ktmn_5998` "Bầu cua mini" — **mini game**, không phải game bàn: không có danh sách bàn, không có ghế, một ván
toàn server, ai cũng xem cùng một bát. Prefab vào game `MiniG/BauCua/{Landscape,Portrait}/game5998`, component
`ControlBtn5998`; bundle `subgames/ktek_rng_5998` chỉ chứa hai cảnh bọc (`g5998P.fire`, `g5998twomode.fire`), còn giao diện
nằm ở prefab `_frompack/c98e5dbb/baucua.prefab` của chính client.

Nguồn (chỉ đọc; đường dẫn tính từ `Client/hitclub/assets/`, Go88 trùng từng byte — `Client/go88-m1/assets/` cùng số thư mục `T`):

| Viết tắt | Tệp |
|---|---|
| CFG | `scripts/T357/Config5998.js` — mã game, chip, mức cược, mã thông báo |
| GS | `scripts/T362/gameState5998.js` — máy trạng thái mạng của game |
| DIR | `scripts/T357/Director5998.js` — đạo diễn: nhận sự kiện, gọi màn |
| MAIN | `scripts/T357/BauCuaMain5998.js` — màn chính: đọc từng ô của khung |
| INFO | `scripts/T357/BauCuaInfoManager5998.js` — trạng thái cục bộ (ô `cellId` 1..6) |
| CELL | `scripts/T358/CellLayerController5998.js` — sáu cửa |
| BTN | `scripts/T358/UserBetBtnLayerController5998.js` — dựng gói cược |
| RES | `scripts/T358/ResultLayerController5998.js` — ba hột |
| HIS | `scripts/T360/HistoryPopupController5998.js` · STA `…/StaticPopupController5998.js` · JPH `…/HistoryJackpot5998.js` · TOP `…/TopPopupController5998.js` |
| CHAT | `scripts/T360/ChatPopupController5998.js` |
| ENTRY | `scripts/T088/BauCuaMinigameNode.ts` — ô sảnh · `scripts/T362/index5998.js` = `ControlBtn5998` |
| GN | `scripts/T240/game-network.js` — vận chuyển (socket.io v2, XOR, `q52`) |
| INFOIMG | `_autoatlas/trang_1bc3df680/Panel_Info.png` — **ảnh luật trong client** |

## 2. Vào game

Cửa **cc30** (`Platform.GameHost/Games/Cc30/**`), đúng cửa Xì Dách 2422 đang dùng: `Connect5998` kế thừa
`T240/connectNetwork`, lấy `globalNetwork` (GNV3) ⇒ cùng `/socket.io/`, cùng phong bì XOR `q52` (KHAO-SAT-KTEK §2).
`ICc30Game.ServiceId` của game này là `"5998"`.

- `new CommandManager(serviceId, 2)` (GS:60): **hai lệnh cùng lúc**, tên ô khoá **dài** (`commandId`, GN:376-380 mặc định).
- Sau khi vào game xong, client mở kênh `presence-5998` (GS:`onLeaveInit`, `_commandManager.subscribe("presence-" + serviceId)`).
  Khung bàn đi trên kênh này (`channelType: "presence"`), khung của riêng người chơi đi trên gốc (`channelType: "private"`).
- Không có `glt`: lúc mất khung client gọi lại `client-join-game-request` (GS:`getLatestState`, `onEnterPanicMode`).
- **Tiền trên dây là xu nguyên**, không chia 100 (khác Sicbo 3998: không chỗ nào trong 5998 nhân 100 lại).

## 3. Lệnh lên

| Lệnh | Thân | Nguồn |
|---|---|---|
| `client-join-game-request` | `{serviceId:"5998", token, delay:0}` | GS:296-307, 748-756 |
| `client-betting-request` | `{serviceId:"5998", bettingDetails:[{betAmount, type}], token, delay:0, gn}` | GS:813-822 · BTN:136-150 |
| `client-bettingX2-request` | `{serviceId:"5998", token, gn}` | GS:866-877 |
| `chat-message` | `{serviceId:"chat-service", token, chatServiceId:"5998", groupId:"5998", sender, senderName, content}` | GS:893-906 |

- `type` là **`cellId` 1..6** (§5), `betAmount` là **phần cược cộng thêm** của lệnh này, KHÔNG phải tổng của người chơi trên cửa
  (BTN:136-150 đọc `WaitConfirmBetInfo` — các chip chưa xác nhận — rồi `cancelListBetWaittingConfirm` xoá về 0;
  GS:777-795 cộng riêng `playerState.bds` đang có để kiểm trần). 🔴 Khác Sicbo 3998, ở đó `betAmount` là tổng.
- Client gom cược trong 300 ms (`_startDeboundBetting`) khi còn hơn 5 s và tổng cược ván dưới 700.000.000, rồi gửi một lệnh.
- `client-bettingX2-request` **nhân đôi mọi cửa người chơi đang cược trong ván này** (nút "Cược X2", ảnh luật). Không mang
  `bettingDetails`: server tự nhân.
- `client-betting-all-in-request` khai ở CFG:29 nhưng **không chỗ nào gọi** — lệnh chết, server không phải làm.
- Trần của client: một cược ≥ 1.000 và tổng cược ván ≤ 1.000.000.000 (CFG `BETTING_VALUE`), tổng khi gom ≤ 700.000.000 (GS:793).
- Chip: `1000,5000,10000,50000,100000,500000,1000000,5000000,10000000,50000000` (CFG `CHIPS.rob`) — nhưng server đẩy lại
  bằng ô `rob` của khung vào game (MAIN:274 `coinLayerController.setUpCoin(t.rob)`), nên **bảng chip là của server**.

## 4. Khung xuống

Tên khung đi **nguyên** (`client-join-game-result`, `state-updated`, `error-pushed`, `chat-message`, `chat-history`);
GN:246-249 cũng nhận bản ngắn `jgr`/`sud`/`erp`.

### 4.1 `client-join-game-result` — thân phẳng theo khoá

```
{ "5998": {…khung bàn…}, "<userId>": {…khung người chơi…}, "extendData": {"gv": "<bản>", "jpi": {…hũ…}},
  "jackpot": {"5998-JP-DAILOC": <xu>, "5998-JP-DAICAT": <xu>}, "commandId": "<id lệnh>" }
```

GS:309-320 (`i[serviceId]`, `i[userId]`, `i.extendData`, `i.jackpot || i.extendData.jpi`); DIR:55-88.
`extendData.gv` nối vào chuỗi phiên bản trên popup Luật chơi (MAIN:262-267).

### 4.2 `state-updated` — thân **lồng hai tầng**

```
{ "5998": { "data": {…khung bàn hoặc khung người chơi…} } }
```

Phân biệt bằng `channelType` của phong bì: `"presence"` ⇒ khung bàn, `"private"` ⇒ khung người chơi
(GS:393-420, 441-460, 476-492, 507-520). 🔴 Khác khung vào game ở 4.1: ở đó **không có** tầng `data`.

### 4.3 Khung bàn

| Ô | Nghĩa |
|---|---|
| `cs` | pha: `sg` mở ván · `bt` nhận cược · `ebt` ngừng cược · `sr` lật bát · `f` xong (GS `_` map cuối tệp) |
| `version` | tăng dần; client bỏ khung không mới hơn (DIR:164-165) |
| `csi` | số thứ tự pha; lúc vào lại, lệch đúng 1 thì client giữ trạng thái "đã cược" (DIR:220-224) |
| `gn` | số ván người chơi thấy ("PHIÊN: " + gn) |
| `st`, `nt` | mốc bắt đầu và mốc hết pha, epoch ms |
| `svt` | đồng hồ server lúc gửi, epoch ms — client đếm ngược `round((nt − svt)/1000)` (MAIN:300-309) |
| `rob` | bảng chip, chuỗi phân cách dấu phẩy |
| `bds` | tổng cược của cả bàn: `"<cellId>:<xu>:<số người>,…"` (MAIN:313-325) |
| `dr` | kết quả ba hột: `"<cellId>,<cellId>,<cellId>"`, 1..6 (RES `showDiceResult` lấy `listDiceFrame[t−1]`) |
| `gmt` | đang bảo trì ⇒ client vào Idle và hiện bảng bảo trì |
| `jpdcma` | số hũ Đại Cát lúc vào game (MAIN:285-287) — **chết**: client gán vào `this.jpdcma` rồi không ai đọc (grep `jpdcma` trong T355–T362 chỉ ra 3 chỗ: DIR:80, MAIN:285, MAIN:286). Server **không gửi** |
| `jpwin` | ván vừa nổ hũ: `"?|?|<tên người trúng>|<số may mắn>"` (MAIN:753-760 đọc `e[2]`, `e[3]`); server gửi `"DAILOC|<xu>|<tên>|<số>"` |
| `le` | `{st, nt, gn}` của **chính ván đang gửi**, lặp lại tầng trên (DIR:171-180) |

🔴 **Khung bàn luôn phải có `le`.** DIR:175 ghi log `i.le.nt` **vô điều kiện** ở nhánh `bt` — cả đường đẩy thường lẫn
đường vào lại (`reloadApp` gọi `roomStateUpdate(tableData, true)`), nên khung thiếu `le` làm client **ném lỗi** ngay trong
`roomStateUpdate`. Ở nhánh đẩy thường client lấy `st`/`nt`/`gn` từ `le`, ở nhánh vào lại lấy từ tầng trên ⇒ hai chỗ phải
bằng nhau, nếu không `reStartGame` vẽ số ván này mà đếm ngược của ván khác.

🔴 **Phải đẩy đủ năm pha, đúng thứ tự.** GS `_waitForSwitchGameState` chờ đúng pha kế tiếp trong `nt − svt + 1000` ms; khung
presence mang pha **không phải** pha hiện tại và cũng không phải pha kế tiếp ⇒ client vào panic và join lại
(`_gotoPanicMode`). Nhảy cóc một pha = mọi client join lại cùng lúc.

### 4.4 Khung người chơi

| Ô | Nghĩa |
|---|---|
| `gn`, `version` | ván và phiên bản; client bỏ khung của ván khác hoặc version không mới hơn (GS:408-414) |
| `cs`, `nt`, `svt` | pha và đồng hồ ở **tầng trên** — DIR:142 gọi `checkJackPot(t.le, t.nt, t.svt)` lấy từ tầng trên |
| `bds` | cược của chính người chơi: `"<cellId>:<xu>,…"` (MAIN:525-540) |
| `commandId` | khung trả lời một lệnh; client tìm mã lệnh của nó bằng `.includes` (GS:823-830, 877-884) |
| `le` | **gói kết quả**: `{bds, brs, wam, nt, svt, jpdciw, jpdliw, jpdcam, jpdlam}` |
| `le.brs` | cược của người chơi ở ván vừa xong, `"<cellId>:<xu>,…"` — nguồn của nút "Cược lại" (MAIN `updateBDR`) |
| `le.wam` | tổng tiền thắng của ván (gồm cả tiền hũ) — MAIN:450-458 |
| `le.jpdliw` / `le.jpdciw` | trúng hũ Đại Lộc / Đại Cát |
| `le.jpdlam` | `"<số xu hũ>|<số may mắn>"` |
| `le.jpdcam` | số xu hũ Đại Cát; có ô này ⇒ client vẽ hiệu ứng "thắng siêu lớn" |

🔴 Lúc **vào lại** (`reload-app`) client đọc **thẳng ở tầng trên** chứ không qua `le` (DIR:247-260 với `isResume = true`):
khung người chơi phải mang **cả hai** — `bds`, `brs`, `wam`, `nt`, `svt` ở tầng trên và một `le` y hệt. `le` cũng bị
dereference vô điều kiện (DIR:138, 142), nên khung thiếu `le` làm client ném lỗi.

🔴 **`bds` không bao giờ đi chung với `brs`/`wam`.** DIR:138-141 đọc *bất kỳ* khung nào có `le.bds` là "cược đã vào", và
GS:412-420 tự điền `le.bds` từ `bds` tầng trên nếu `le.bds` rỗng. Khung kết quả mang `bds` ⇒ client vẽ lại ván vừa xong như
ván đang chạy và bật cờ "đã cược". Hai hình dạng khung:

| Khung | Ô mang |
|---|---|
| trả lời cược / vào lại giữa `bt` | `bds` (+ `commandId` nếu trả lời lệnh) |
| kết thúc ván / vào lại ở `f` | `brs`, `wam`, và `jpdliw` + `jpdlam` nếu trúng hũ |

Người chơi chưa cược gì thì **không gửi `bds`** (gửi sáu số 0 là chuỗi truthy ⇒ client bật cờ "đã cược").

### 4.5 `error-pushed`

Mảng **một phần tử** mang `{code, commandId}`. 🔴 Phải đúng một: GS đọc phần tử **cuối**
(`gameState5998.js:331, 341, 618`: `e[e.length - 1].code`) còn DIR đọc phần tử **đầu** (`Director5998.js:267`:
`t[0].code`) — mảng hai phần tử thì một trong hai đọc nhầm mã. 5998 **không** đọc mã rỗng ở đâu (khác Sicbo 3998,
`gameState3998.js:746` coi `""` như `0027`). Mã 5998 đọc (MAIN `errorPushed`):

| Mã | Client hiện |
|---|---|
| `0001`, `0026` | "Không đủ tiền cược" |
| `0002` | dưới mức cược nhỏ nhất |
| `0003` | quá mức cược lớn nhất |
| `0010`, `0013`, `0031` | đặt cược thất bại |
| `0099` | bảo trì (GS cũng đưa máy trạng thái về Idle) |

🔴 Bảng mã này **khác** Sicbo 3998 (`W2001`, `W2004`…): 5998 không đọc mã `W…` nào.

### 4.6 Chat

`chat-message` xuống mang `{senderName, content}` (CHAT:87-91 `_parseChatData`). GS gom vào `listChatMessage`, giữ tối đa
100 dòng (GS:596-605); `chat-history` xuống mang `{listMessageChat:[…]}` và **thay cả danh sách** (GS:606-614).
Client **không** hỏi `get-chat-history` bao giờ (tên lệnh có trong bảng chiến lược GS:272 nhưng không ai gọi), nên server
phải tự đẩy `chat-history` sau khi vào game.

🔴 **Chat của 5998 không có đường đẩy ra màn hình.** `NEW_CHAT_MESSAGE_EVENT` được DIR đăng ký (DIR:104) nhưng GS **không
bao giờ phát** (grep `NEW_CHAT_MESSAGE_EVENT` trong `gameState5998.js` ra đúng 1 dòng: chỗ khai báo, :1119). Popup chỉ đọc
`gameStateManager.getListChatMessage()` lúc **mở popup** và lúc bấm vào ô nhập (CHAT:125-141 `_loadListHistory`). Hệ quả cho
khách ảo: dòng chat vẫn phải đẩy bằng `chat-message` để nằm trong `listChatMessage`, nhưng người chơi chỉ thấy khi mở popup —
đừng tính nhịp chat theo "người chơi đang nhìn".

Client tự chặn chat nhanh hơn 5 s/lần và dài quá 40 ký tự.

## 5. Cửa cược và bảng trả

Sáu cửa, `cellId` **1..6**, ba nguồn độc lập cùng chỉ một thứ tự:

| cellId | Linh vật | Chứng cứ |
|---|---|---|
| 1 | Bầu | `symbolIDArray` CFG:41 + `symbolArray` của CELL (`Cell<symbolID+1>`, CELL:97-98) ⇒ `sym_ruou`; `IconFrames` (STA) và `getCubeFromCode` (HIS:250-268) cùng đặt `BAU` ở chỉ số 0; `listDiceFrame[0]` = `Cube_Bottle` |
| 2 | Cua | như trên: `sym_cua` · `CUA` · `Cube_Crab` |
| 3 | Tôm | `sym_tom` · `TOM` · `Cube_Shrimp` |
| 4 | Cá | `sym_ca` · `CA` · `Cube_Fish` |
| 5 | Gà | `sym_ga` · `GA` · `Cube_Chicken` |
| 6 | Nai | `sym_huou` · `NAI` · `Cube_Deer` |

`TYPES` ở INFO:21-28 ghi thứ tự khác (`PRAWN:1, GOURD:2…`) nhưng **không chỗ nào dùng** — hằng chết của bản gốc, bỏ qua.

Bảng trả, đúng ảnh luật INFOIMG: linh vật ra trên **1 / 2 / 3** hột ⇒ người chơi **thắng x1 / x2 / x3** số tiền đặt
(= tiền lãi) ⇒ tiền **về tay** là **2× / 3× / 4×** tiền cược. Đúng bằng `Games.BauCua/Paytable.ReturnMultiple` đang chạy
cho Lộc Thú 16, thường 12, 2012 và 3012 ⇒ RTP 199/216 = 92,13 %, không phế, không tỉ lệ nào ghi trong client.

## 6. Hũ

Ảnh luật INFOIMG viết: hũ **Đại Lộc** lớn lên theo mỗi đồng cược; mỗi 1.000 xu cược được 1 "Vé Nổ Hũ"; sau mỗi lần mở bát
hệ thống công bố một số may mắn, vé trùng số thì nhận cả hũ.

Client đọc:

- Hai khoá: `5998-JP-DAICAT`, `5998-JP-DAILOC` (GS `_emitJackpotUpdate`, làm tròn xuống cả hai).
- **Chỉ Đại Lộc được vẽ**: trong game (MAIN `updateJackPot` đọc đúng `5998-JP-DAILOC`) và ở ô sảnh
  (`jackpotConfig.json` `"ktmn_5998": {"jackpotKeys": ["5998-JP-DAILOC"], "indexKey": "0"}`; `configLobby.json`
  `jackPotType "SingleMini"`, mặc định hiện "500,000"). Đại Cát không có chỗ nào hiện số.
- Lịch sử hũ: `jackpothistory/rng` với `type: "DAILOC-DAICAT"`, mỗi dòng `{time, dn, betAmt, jpAmt, jpType}`,
  `jpType` là `"DAILOC"` hoặc `"DAICAT"` (JPH:65-152).
- Số may mắn: 6 chữ số, đệm 0 (`RNGBaseUtil.formatJackpotNo`, mặc định 6).
  - `getLastResult` trả `jpTn` cho **mỗi ván** — STA:65 vẽ thẳng, nên ô này phải luôn có.
  - `getUserHistory` trả `jpTns` = `"<vé đầu>|<vé cuối>|<số may mắn>"`; client chỉ đọc khi có (`if (t.jpTns)`), và bật nhãn
    "trúng" khi `vé đầu ≤ số may mắn ≤ vé cuối` (HIS:181-190).

🔴 **Vướng chính sách — đã chốt.** `docs/THIET-KE-HU.md` §2 quyết định 2 (chủ dự án 2026-12-26): "Không bao giờ tự nổ…
Không game nào được ngoại lệ." Ảnh luật của 5998 mô tả đúng một hũ **tự nổ** theo số may mắn. Lead chốt 2026-12-27:
**theo luật nền tảng** (phương án A). Cụ thể:

| Điểm | Chốt |
|---|---|
| Nổ | chỉ khi admin hỏi; quỹ `game.jackpot_pool` mã 4012 cộng dồn theo cược như mọi game |
| Chia | theo **tổng cược của từng người trong ván**, không theo cửa ⇒ lệnh `jackpot-pop 4012` đứng ở cửa 0, y như mọi bản Aviator (`AviatorRoundStore.JackpotGate`, `AdminGameEndpoints.cs:711-780`) |
| Ván nổ mà không ai thật cược | như mọi game ở `THIET-KE-HU.md`: tiền ở lại quỹ |
| `jpTn` (số may mắn) | bốc **mỗi ván** bằng RNG mật mã lúc mở ván, lưu ở cột `game.baucua_round.jp_ticket` (V910) — popup "kết quả gần đây" vẽ số này cho mọi ván |
| `jpTns` (vé của người chơi) | **chỉ gửi ở ván admin đã nổ**, và ở ván đó dải vé phải **chứa** `jpTn` |
| Quỹ Đại Cát | **không có**. `jpdciw`/`jpdcam` không bao giờ đặt; mọi dòng lịch sử hũ mang `jpType "DAILOC"`; khoá `5998-JP-DAICAT` vẫn **gửi, giá trị 0** (không bỏ ô: bỏ thì client giữ số của khung trước) |

**Vì sao `jpTns` chỉ ở ván nổ.** HIS:181-190 bật nhãn "trúng hũ" **chỉ** từ `vé đầu ≤ jpTn ≤ vé cuối` — không nhìn tiền,
không nhìn sổ cái. Nếu ván thường cũng gửi dải vé thì xác suất trùng ngẫu nhiên là `tổng vé / 1.000.000`, tức **rất cao** ở
ván đông (1.000 xu = 1 vé), và lịch sử sẽ khoe một cú trúng hũ mà sổ cái không hề trả. Bỏ `jpTns` ở ván thường là cách duy
nhất giữ màn hình đúng với tiền mà không phải bịa dải vé.

**Dải vé của ván nổ** (`Games.BauCua/Mini/BauCuaMiniTickets.cs`): số vé = ⌊tổng cược / 1.000⌋ (đúng ảnh luật), dải là
`tổng vé` số **kết thúc đúng ở** `jpTn` — "những vé người ta mua, vé cuối là vé trúng". Dải tràn qua 0 thì bắt đầu từ 0, khi
ấy vẫn chứa `jpTn` vì `jpTn` nhỏ hơn số vé. Không bao giờ cuộn vòng, vì client so `từ ≤ x ≤ đến`.

## 7. REST

Tất cả dưới `API_URL` của `/app-config.json`, cùng cửa `@genbKtekRest` mà 7994 đang đi.

| Đường dẫn | Tham số | Trả | Nguồn |
|---|---|---|---|
| `history/getLastResult` | `gameId=ktmn_5998`, `size=10` | `data.resultList[] {gameNum, timeMilli, symbolList[3], jpTn}` | STA:30-70 |
| `history/getUserHistory` | `gameId=ktmn_5998`, `size=1`, `curPage` (có `Authorization`) | `data.totalPage`, `data.resultList[] {code, gameNum, timeMilli, items[]{code,value,gain}, gain, result[3], jpTns}` | HIS:134-180 |
| `jackpothistory/rng` | `serviceId=ktmn_5998`, `from`, `size=6`, `type=DAILOC-DAICAT` | `{total, data[] {time, dn, betAmt, jpAmt, jpType}}` — **ở gốc, không bọc `data:`** | JPH:69-110 |
| `action/5998/getTopWinnersInfo` | `size=10` (có `Authorization`) | `data.winners[] {rank, displayName, winAmount}` | TOP:30-88 |

**Một dòng lịch sử hũ = một lần nổ**, mang tên người **ăn phần lớn nhất** của lần nổ đó, `betAmt` là tổng cược của người ấy
trong ván và `jpAmt` là **phần người ấy nhận**, không phải cả quỹ (quỹ chia cho nhiều người; in cả quỹ cạnh một cái tên là
nói sai về tiền). Cùng một quy ước với `jpwin` trên dây (§4, mục 14). Lần nổ không ai nhận phần nào thì không có dòng.
`type` chỉ lọc theo tên bậc: Mini chỉ có `DAILOC`, nên yêu cầu không nhắc `DAILOC` được trả rỗng.

**Bảng "Top" có người ảo** (chủ dự án 29/12: bảng trống). `BauCuaMiniVirtualTop` lấy 20 người của ngày từ khuôn chung `CrowdTop`
([`THIET-KE-QUAN-LY-BOT.md`](../../THIET-KE-QUAN-LY-BOT.md) §16.4), theo dòng cài đặt bot của 4012 (`racers`, `top_on`, `leader_least`–
`leader_most`), xếp chung với người thắng thật trong ngày theo tiền ròng rồi cắt còn `size`. Tắt `top_on` thì chỉ còn người thật. Game này
không đi qua popup xếp hạng chung nên lần thêm người ảo cho mọi bảng (26/12) đã sót nó. Số ảo chỉ có trong câu trả lời: không DB, không sổ
cái. Chốt: `BauCuaMiniGatewayTests.The_top_is_the_days_racers_of_the_crowd_…`.

`items[].code` và `result[]` của `getUserHistory` là **chuỗi tên** (`"BAU"`, `"CUA"`, `"TOM"`, `"CA"`, `"GA"`, `"NAI"`),
không phải số — HIS:250-268 `getCubeFromCode`.

🔴 **`symbolList` là mảng ĐỐI TƯỢNG, không phải mảng số** (đọc lại 2026-12-27). STA:103 vẽ `IconFrames[o.type - 1]` với `o`
là **phần tử** của `symbolList`, nên mỗi phần tử phải là `{"type": <ô 1..6>}`. Chính popup cũng bọc như vậy khi thêm dòng
trực tiếp từ dây: `addResultItem` (STA:115-120) đẩy `{type: parseInt(e[n])}`. Gửi mảng số trần thì `o.type` là `undefined`
và ba ô kết quả trắng trơn.

Ba ô khác cần biết ở `getUserHistory` (HIS:158-177): `code` được chép vào mục của popup nhưng **không vẽ ở đâu** (gửi số
phiên cho đúng hình dạng bản thật); `gain` là lãi/lỗ cả ván; `result` là **ba tên**, không phải ba số.

🔴 **Lỗi của bản dịch ngược (client), không sửa ở backend**: dòng kết quả thêm tại chỗ bằng `addResultItem` không mang
`jpTicketNo`, nên nhãn mã may mắn của dòng đó in ra chữ `undefined` cho tới khi popup gọi lại REST. Ghi vào mục "Chờ gói"
cho làn client (chat 04).

## 8. Từ chối

- Cấm chơi game (ban): game này không có hộp chữ riêng ⇒ `error-pushed` `0099`, client vào bảng bảo trì và không cược được nữa.
- Hết phiên đăng nhập: cc30 gửi `0033`; 5998 không đọc mã này, nhưng `userLoggedOut` của GN vẫn đóng game (DIR:332-346).
- Cấm chat: bỏ dòng, không báo gì (client không tự vẽ dòng của mình trước khi server trả).

## 9. Khác với Xì Dách 7994 và Sicbo 3998

| | 5998 Bầu Cua Mini | 7994 Xì Dách | 3998 Sicbo Dragon |
|---|---|---|---|
| Bàn | không có, một ván chung | có bàn, có ghế | có bàn |
| `cs` | chuỗi `sg/bt/ebt/sr/f` | số 0..11 | số 0..4 |
| `betAmount` | phần cộng thêm | phần cộng thêm | **tổng trên cửa** |
| Tiền trên dây | xu nguyên | xu nguyên | **chia 100** ở chuỗi `bds` |
| `glt` | không dùng | có | có |
| Mã lỗi | `0001/0002/0003/0010/0013/0026/0031/0099` | `0100`, `0033`, `0099` | `W2001`, `W2004`, … |
| Thân `state-updated` | lồng `data[sid].data` | lồng | lồng |
| Tên ô trên dây | **thô, không qua bảng ánh xạ** | khoá dài | khoá dài |
| Lệnh chờ cùng lúc | **2** | — | — |

🔴 **5998 không có bảng ánh xạ khoá.** `T362/gameState5998.js:45-47` chỉ `require` ba thứ: máy trạng thái, `EventEmitter`
và `T240/game-network`; nó **không** kế thừa `BTGameState` và `T355`–`T362` không hề có tệp `*KeyMapping*`. Nghĩa là mọi
tên ô trong §4 (`cs`, `version`, `csi`, `gn`, `st`, `nt`, `svt`, `rob`, `bds`, `brs`, `wam`, `le`…) là **tên đi thẳng trên
dây** — khác Xì Dách 7994 và Sicbo Dragon 3998 (khoá dài, `Platform.Protocol/Cc30/KtekTableWire.cs`) và khác Baccarat 3997,
Sicbo Super 3932, Rồng Hổ 3919 (khoá ngắn qua bảng ánh xạ riêng). Chép đúng từng ký tự, kể cả hoa thường (CLAUDE.md §2).

`this._commandManager = new l(this.serviceId, 2)` (`T362/gameState5998.js:60`, lớp lấy ở `:48`) đặt `maxConcurrentCommand = 2` và `_commandIdFieldName =
"commandId"` (`T240/game-network.js:246-257`): client **chỉ giữ 2 lệnh chưa có trả lời cùng lúc**, nên trần lệnh chờ của
một socket ở server không cần lớn như Sicbo (16).

## 10. Câu đã chốt, câu còn mở

Đã chốt từ mã client, không phải hỏi:

1. Sáu cửa `cellId` 1..6 = Bầu, Cua, Tôm, Cá, Gà, Nai (§5, ba nguồn độc lập).
2. Bảng trả 2×/3×/4× tiền về tay — đúng họ `BauCua` đang chạy, không phải viết mới.
3. `betAmount` là phần cộng thêm; tiền trên dây là xu nguyên.
4. Không có bàn, không có `glt`, không có lệnh all-in.
5. Ô sảnh và trong game chỉ hiện **một** số hũ: `5998-JP-DAILOC`.
6. Khung bàn luôn mang `le`; phải đẩy đủ năm pha đúng thứ tự, nếu không client panic (§4.3).
7. Khung người chơi mang mọi ô **hai lần** (tầng trên và trong `le`), và `bds` không đi chung với `brs`/`wam` (§4.4).
8. `jpdcma` là ô chết — không gửi.

Lead chốt 2026-12-27 (§6 ghi đầy đủ):

9. Hũ theo **luật nền tảng**: chỉ admin nổ, chia theo tổng cược của từng người trong ván, lệnh đứng ở cửa 0.
10. **Không có quỹ Đại Cát**; khoá `5998-JP-DAICAT` vẫn gửi với giá trị 0.
11. `jpTn` bốc mỗi ván và lưu; `jpTns` chỉ gửi ở ván admin đã nổ, và ở ván đó dải vé chứa `jpTn`.
12. Ngân sách tên khách ảo của cả game: **0,0105** (tổng nền tảng đang 0,4272 / 0,5).
13. Dây 5998 dùng **tên ô thô**, không qua bảng ánh xạ khoá nào (§9) — đọc từ client, không phải lead chốt.

Lead chốt 2026-12-27 (trả lời gói 1):

14. **`jpwin` nêu tên người được chia nhiều nhất**, tính cả khách ảo đang hiện ở bàn nếu họ có phần; bằng nhau thì người
    **đặt trước**. Ván không ai có phần thì **không gửi** `jpwin`. (Màn hình alert chỉ có một tên và một số may mắn,
    MAIN:754-768; mỗi người nhận vẫn tự thấy phần của mình ở `jpdlam` trong khung riêng.)
15. **Không thêm dòng `gameIdMapping`** vào `jackpotConfig.json` của client. Ô nhóm Ktek đọc hũ theo **tên ô + khoá**:
    `jackpots["ktmn_5998"]` đã có sẵn khoá `5998-JP-DAILOC`, và server báo bằng `LobbyKeyedJackpot` ở
    `Games/Slots/LobbyJackpotRows.cs` (`ReadKeyedAsync`) như các slot cc30 — **chỉ khi công tắc game mở**.

Không còn câu nào chờ chủ hay lead.
