# Hợp đồng dây — họ Mini Slot: Mini Poker (199), Kim Cương (202), Dragon Ball (219)

Ngày: 2026-11-01 · Trạng thái: 🟢 HIỆN HÀNH (bản trình duyệt, chưa có mã) — client nói gì với server ở ba bản mini slot, đọc trực tiếp từ mã, prefab và ảnh luật của client.

> **Gói dọn 2C (V732, 2026-12-17):** dòng Hitclub + Go88 không còn Kim Cương (202) và Dragon Ball (219) của Sunwin: mất công tắc, dây và host.
> Mini Poker (199) và Kim Cương AnyTwo (2202, client vẫn gửi 202; lưới `KimCuongLines`) vẫn chạy trên lõi họ ở đây. Mọi đoạn về hai bản đã bỏ
> dưới đây là lịch sử.

Thiết kế server và plan: [`THIET-KE-MINI-SLOT.md`](THIET-KE-MINI-SLOT.md). Đường dẫn `file:dòng` dưới đây tính từ `Client/assets/`. Viết tắt:
`MP` = `slot_mnpk/_restored_scripts/r000/`, `KC` = `slot_kimcuong/_restored_scripts/r000/`, `DB` = `dragonball/_restored_scripts/r000/`,
`MGNC` = `minigame/_restored_scripts/r002/MiniGameNodeController.ts`. `MP:n`, `KC:n`, `DB:n` không kèm tên tệp là GameView của bản đó.

## 1. Khung dây

- Ba bản: `GameID.MINIPOKER = 199`, `TRUNGPS = 202` (Kim Cương), `DRAGONBALL = 219` (`base/_restored_scripts/r000/Define.ts:393-395`).
- Socket minigame, zone `"MiniGame"`, plugin `"slotMachinePlugin"`.
- **Lên:** `[6,"MiniGame","slotMachinePlugin",{cmd,gid,…}]`; `ZonePlugin_Type = 6` (`Define.ts:1152`).
- **Xuống:** `[5,{cmd,gid,…}]`; `Extension_Response = 5` (`Define.ts:1143`).
- 🔴 **Mọi khung xuống 1300–1399 PHẢI có `gid`**: client chỉ định tuyến theo `e[1].gid`, thiếu thì khung rơi sang màn đang mở (`MGNC:898-903`).
- Mã hoá MessagePack (mặc định) và JSON, như mọi khung minigame (`docs/HOP-DONG-CLIENT-TONG-QUAN.md:94`).
- `aid` luôn là 1: client mở với `_aid = 1` (`MP/MiniPokerGameView.ts:103`, `KC/KimCuongGameView.ts:119`, `DB/DragonBallGameView.ts:105`) và lấy lại từ khung trả lời. Lịch sử cũng hỏi `assetId=1` (`Define.ts:1229`).
- Mức cược cả ba bản: `chip_values = [100, 1000, 10000]` (`MP:53`, `KC:54`, `DB:52`).

## 2. Lệnh trên socket

| cmd | Hướng | Có dùng ở ba bản? | Bằng chứng |
|---|---|---|---|
| 1300 đăng ký hũ | ↑↓ | **Có** | gửi khi mở game, đổi mức cược, sau LogIn minigame (`MP/MiniPokerGameView.ts:157,188,358`) |
| 1301 huỷ đăng ký | ↑ | **Không** | nhánh có trong `subscribe(false)` nhưng không nơi nào gọi với `false` (grep toàn bộ ba bundle, `minigame`, `base`) |
| 1302 quay | ↑↓ | **Có** | `requestSpin` (`MP:237-247`, `KC:270-279`, `DB:266-275`) |
| 1303, 1305 tự quay | ↑ | **Không** | chỉ có trong enum; tự quay là vòng lặp ở client gửi 1302 (`MP:160-162,174-176`) |
| 1304 cập nhật hũ | ↓ | **Có** | `MP/MiniPokerMessageHandler.ts:62-68` |
| 1308 quay miễn phí | ↕ | **Không** | chỉ có trong enum (`MP/MiniPokerMessageHandler.ts:31`, `KC/KimCuongMessageHandler.ts:31`, `DB/DragonBallMessageHandler.ts:26`); `handleMessage` không xử lý, không nơi nào gửi |
| 10001 (`lobbyPlugin`) đăng ký hũ sảnh | ↑ | **Có** | sau LogIn minigame (`MGNC:223-230,839`) |
| 10002 (`lobbyPlugin`) huỷ | ↑ | **Không** | `subscribeSlots(false)` không có người gọi (`MGNC:839` là lời gọi duy nhất) |
| 10000 đẩy hũ sảnh | ↓ | **Có** | `MGNC:853-878` |

### 2.1 Đăng ký hũ — 1300

Lên: `{cmd:1300, gid}` (`MP/MiniPokerMessageHandler.ts:38-46`).

Xuống: `[5,{cmd:1300, gid, Js:[{J, aid, b}, …]}]`, thêm `ls` riêng cho Dragon Ball.

- `Js`: **đủ cả ba mức cược**. Client đọc `Js[0].J`, `Js[1].J`, `Js[Js.length>3?3:2].J` không kiểm tra, thiếu dòng là ném lỗi (`MP/MiniPokerMessageHandler.ts:74-77`, `KC/KimCuongMessageHandler.ts:74-77`, `DB/DragonBallMessageHandler.ts:77-80`).
- Nhãn hũ khớp dòng theo `aid == _aid && b == bet` (`MP:333`).
- Dragon Ball: `ls:[{lid, poss}, …]` **bắt buộc** (`DB/DragonBallMessageHandler.ts:71-72`). `lineArr = ls.map(lid)`, `LINE = ls.map(poss)` (`DB/DragonBallGameView.ts:293-300`); thiếu `ls` thì không quay được: "Vui lòng chọn dòng" (`DB:263`). `lid` chính là chỉ số vào `LINE`.
- Kim Cương không nhận `ls`: mặc định 20 dòng 0..19 (`KC/KimCuongGameView.ts:116`), đổi bằng popup chọn dòng (`KC/KimCuongLineSelectionView.ts:80-86`).
- `as`, `asb`, `abs`, `asaid`, `asls` được đọc rồi bỏ (`MP/MiniPokerMessageHandler.ts:71-72`, `DB/DragonBallMessageHandler.ts:74-75`) ⇒ **không gửi**.

### 2.2 Quay — 1302

Lên: `{cmd:1302, b, aid, ls, gid}`. Mini Poker gửi `ls:[0]` (`MP:243`); Kim Cương gửi các dòng đã chọn; Dragon Ball gửi đủ `lineArr`.

Xuống khi thành công:

| Bản | Khung | Nguồn |
|---|---|---|
| Mini Poker | `{cmd:1302, gid, aid, mX, sbs:[5 mã lá], iJ}` | `MP/MiniPokerMessageHandler.ts:57-61`, `MP/MiniPokerGameView.ts:260-270` |
| Kim Cương | `{cmd:1302, gid, aid, mX, sbs:[9 mã], wls:[{lid, iJ}, …]}` | `KC/KimCuongMessageHandler.ts:57-61`, `KC/KimCuongGameView.ts:297-310` |
| Dragon Ball | `{cmd:1302, gid, aid, mX, sbs:[15 mã], wls:[{lid, iJ}, …]}` | `DB/DragonBallMessageHandler.ts:56-62`, `DB/DragonBallGameView.ts:302-315` |

- `mX`: tổng tiền thắng của lượt, gồm cả hũ. `wls`: mỗi dòng trúng một mục; `iJ == 1` ở dòng nổ hũ (`KC:306-308`). `sid`, `fss` của Dragon Ball được đọc rồi bỏ (`DB/DragonBallMessageHandler.ts:60-61`) ⇒ không gửi.
- `iJ` của Mini Poker: truthy ⇒ màn nổ hũ (`MP:171,268`).
- Xuống khi lỗi: `{cmd:1302, gid, mgs:"…"}` ⇒ toast + `forceMachineStop()` (`MP/MiniPokerMessageHandler.ts:53-55`, `MP:132-135`). Khung thành công **không được có `mgs`**.
- 🔴 **1302 phải luôn được trả lời.** Không có đồng hồ phía client: mất câu trả lời thì máy quay mãi (`MP:249-254`).
- Số dư không đi trong 1302: máy dừng thì client phát `CallRefreshMoney` (`MP:177`, `KC:196`, `DB:196`) ⇒ 310 đã có sẵn (`lobby/_restored_scripts/r000/GamePlayManager.ts:877`). 🔴 Vì vậy server **không đẩy** số dư sau một lượt (`LedgerBalancePublisher`): `COMMIT` đến trước khi cuộn dừng, đẩy ngay thì nhãn tiền lộ kết quả, nhất là lúc nổ hũ.

### 2.3 Cập nhật hũ — 1304

`[5,{cmd:1304, gid, Js:[{J, aid, b}, …]}]`, đủ ba mức, cùng lý do như 1300 (`MP/MiniPokerMessageHandler.ts:63-68`).

### 2.4 Hũ ở sảnh

- `[5,{cmd:10000, Js:[{gid, b, J, …}, …]}]` (`MGNC:853-878`). Mỗi `gid` lọc rồi sắp theo `b`, cần ít nhất ba dòng khi đã có dòng nào. `TopJackpotPopup` đọc cùng `Js`, lọc `b ∈ {100,1000,10000,100000}` (`lobby/_restored_scripts/r005/TopJackpotPopup.ts:63,93-125`).
- `GET /api100/gameapi/public/jackpot/all` đã có (`Platform.Api/ClientConfig/ClientConfigEndpoints.cs:60`): mỗi mức cược một dòng `{gameId, gameName, betting, balance}`, client sắp theo `betting` (`lobby/_restored_scripts/r002/BEConfigLoaderView.ts:485-514`); icon nhận ba số (`lobby/_restored_scripts/r001/MiniSlotGameItemView.ts:113-119`).

## 3. REST

Cùng `GET /gw/sa/?command=…` có đăng nhập, như các lệnh sảnh (`Platform.Api/Lobby/LobbyEndpoints.cs:24,76-89`); client đọc `JSON.parse(body).data`.

### 3.1 `fetchSlotMachineHistory&assetId=1&limit=6&skip=&gameId=` (`Define.ts:1229`)

`data: {count, items:[…]}`; số trang `ceil(count/6)`. Dragon Ball đọc `items.length` không kiểm tra (`DB/DragonBallBetHistoryView.ts:104-107`) ⇒ luôn là mảng.

| Ô | Ý nghĩa | Bản dùng |
|---|---|---|
| `sessionId` | số lượt (hiện "#…") | cả ba |
| `betting` | mức cược | cả ba |
| `money` | tiền thắng | cả ba |
| `createdTime` | thời điểm (`new Date(…)`) | cả ba |
| `symbols` | MP, KC: như `sbs`. DB: **theo cuộn**, hàng dưới trước, `symbols[cuộn × 3 + hàng] = sbs[hàng × 5 + cuộn]` — màn chi tiết đặt ký hiệu n vào ô `dragonBall_SlotMachineItemView[n]` (`DB/DragonBallBetHistoryDetail.ts:51-60`), prefab xếp ô theo cuộn (đọc trên client thật 2026-11-05); `sbs` thì theo hàng (`DB/DragonBall_SlotMachineCmp.ts:58`). Mỗi bản tự nói thứ tự của nó: `ISlotMachine.HistorySymbols` | cả ba |
| `totalBet`, `numLines` | tổng cược, số dòng | KC, DB (`KC/KimCuongBetHistoryView.ts:111-112`) |
| `payoutLines:[{id}]` | dòng trúng, `id` = `lid` | KC, DB (`KC/KimCuongBetHistoryView.ts:119-122`) |

Nguồn Mini Poker: `MP/MiniPokerBetHistoryView.ts:83-104`.

### 3.2 `fetchTopSlotMachine&gameId=&limit=6&skip=` (`Define.ts:1225`)

`data: {count, items:[{betting, displayName, money, description, createdTime}]}` (`MP/MiniPokerBetRankView.ts:71-91`). `description` **phải là chuỗi**: client gọi `.toString()` (`MP/MiniPokerBetRankItemView.ts:43`). Mẫu trong prefab, cột "Loại": `Đôi J+`, `Thung pha sanh` (Mini Poker), `No hu` (Kim Cương).

### 3.3 `fetchSlotJackpotHistory`

Ba bản này **không gọi**; chỉ `slot_avenger`, `slot_haitac`, `slot_thantai` gọi (grep `JACKPOT_RANK_TOP_URL`) ⇒ để đợt 4 slot lớn.

## 4. Mã ký hiệu và lưới

### 4.1 Mini Poker: 5 lá, mỗi cột một lá

`sbs[i]` là mã lá 0..51: `S = code % 4 + 1` (1 Bích, 2 Tép, 3 Rô, 4 Cơ), `N = floor(code / 4) + 1`, `N = 1` đọc là Át 14; `decodeCard(code, BINH)` nên lá 2 giữ nguyên là 2 (`base/_restored_scripts/r003/MauBinh_CardLib.ts:46-52,67-69`).

### 4.2 Kim Cương: 3 cuộn × 3 hàng, `sbs[hàng*3 + cuộn]`

| Mã | 0 | 1 | 2 | 3 | 4 | 5 |
|---|---|---|---|---|---|---|
| Ký hiệu | Wild | Xanh dương | Đỏ | Cam | Xanh lá | Tím |

(`slot_kimcuong/data/sprites/symbol/tps_symbol_*.png`, `KC/KimCuong_SlotMachineItemView.ts:29-35`.)

Hàng: `KC/KimCuong_SlotMachineCmp.ts:74`. Trong prefab con của `lineNode` và con của mỗi `panel` cùng thứ tự theo `y` tăng dần (37, 131, 224,55), tức chỉ số 0 là hàng **dưới cùng**; khớp ảnh chọn dòng, dòng 1 ở trên cùng ứng với `[2,2,2]`.

20 dòng, chỉ số `lid` 0..19, `dòng[cuộn] = hàng` (`KC/KimCuong_SlotMachineCmp.ts:162`):
`[2,2,2] [1,1,1] [0,0,0] [2,0,2] [0,2,0] [2,1,2] [2,1,0] [0,1,2] [1,0,1] [1,2,1] [0,1,0] [2,2,1] [1,1,0] [1,1,2] [0,0,1] [1,2,2] [0,1,1] [2,1,1] [1,0,0] [2,0,1]`.

### 4.3 Dragon Ball: 5 cuộn × 3 hàng, `sbs[hàng*5 + cuộn]`

| Mã | 0 | 1 | 2 | 3 | 4 | 5 | 6 | 7 | 8 |
|---|---|---|---|---|---|---|---|---|---|
| Ký hiệu | Goku | Vegeta | Piccolo | Gohan | ×3 | ×5 | ×10 | Wild | Frieza |

(`dragonball/data/sprites/symbols/dball_symbol_1_*.png`, `DB/DragonBall_SlotMachineItemView.ts:25-27`.) Cuộn 4, 5 chỉ có `[4,5,6,8]` (`DB/DragonBall_SlotMachineItemView.ts:56`). Hàng: `DB/DragonBall_SlotMachineCmp.ts:58`; `lineNodes` theo `y` tăng dần.

**27 dòng, không phải 20.** Bảng 20 dòng tĩnh (`DB/DragonBall_SlotMachineCmp.ts:161`) bị `ls` của 1300 ghi đè. Mẫu trong prefab, cột "Số Line Cược", là `27`; ảnh luật tính "3 cuộn đầu có 4 line" đúng như tích số ô trùng trên từng cuộn (1 × 2 × 2). Mỗi dòng có 3 vị trí (`poss`) trên 3 cuộn đầu: khung chi tiết chỉ có 9 điểm `linePos`, đánh số `cuộn + 3*hàng` (`DB/DragonBallBetHistoryDetail.ts:83-84`).

## 5. Luật in trên client

### 5.1 Mini Poker (`slot_mnpk/data/sprites/main/tut_mnpk.png`): "Tiền thắng = Hệ số × Mức cược"

| Bài | Hệ số |
|---|---|
| Thùng Phá Sảnh J (ảnh: 9♦ 10♦ J♦ Q♦ K♦) | **Nổ hũ** |
| Thùng Phá Sảnh (ảnh: 4–8♣) | 1000 |
| Tứ Quý | 150 |
| Cù Lũ | 50 |
| Thùng | 20 |
| Sảnh | 13 |
| Xám | 8 |
| Hai Đôi | 5 |
| Đôi J trở lên | 2,5 |

Client tự đọc tên bài từ 5 lá (`MauBinh_CardLib.ts:302-318`) nên server phải phân loại **trùng khớp** bộ đọc đó. Nó hiện kết quả chỉ khi không phải Mậu Thầu và `mX > 0` (`MP:205`); đôi dưới J có `mX = 0` nên không hiện.

### 5.2 Kim Cương (`slot_kimcuong/data/sprites/main/lc_kc.png`): "Số tiền thưởng = Hệ số × Mức cược", 2 hoặc 3 biểu tượng giống nhau trên cùng 1 dòng

| Dòng | Hệ số |
|---|---|
| Wild Wild Wild | **Jackpot** |
| 3 Xanh dương | 85 |
| 3 Cam | 20 |
| 3 Xanh lá | 7 |
| 3 Tím | 3 |
| 2 Xanh lá | 0,8 |
| 2 Tím | 0,4 |

Wild "thay thế được cho mọi symbol khác". **Ký hiệu Đỏ (mã 2) không có trong bảng.** Mẫu trong prefab khớp bảng này và tổng cược theo dòng: mức 100, 20 dòng, tổng cược 2.000, trúng 2 dòng, thắng 80 (= 2 × 0,4 × 100).

### 5.3 Dragon Ball (`dragonball/data/sprites/help-portrait/tut_{0,1,2}.png`)

| Dòng (3 cuộn đầu) | Hệ số |
|---|---|
| 3 Goku + ×10 + ×10 | **Jackpot** |
| 3 Goku | 10 |
| 3 Vegeta | 1 |
| 3 Piccolo | 0,35 |
| 3 Gohan | 0,1 |

- "Tiền thắng bằng tổng tất cả các bộ, nhân theo bảng thưởng". Ví dụ in sẵn: 4 line Piccolo, hai cuộn sau ×10 ×10, mức 100: `4 × 0,35 × 10 × 10 × 100 = 14.000`.
- Wild thay mọi ký hiệu **trừ Goku**.
- 2 cuộn cuối là hệ số nhân, "chỉ tính 2 icon ở hàng giữa"; "hệ số nhân sẽ mất giá trị nếu Frieza đứng trước".
- Mẫu trong prefab: mức 500, 27 dòng, **tổng cược 500** (khác Kim Cương: tổng cược bằng mức cược). Client hiện "thắng lớn" khi `mX > 100 × bet` (`DB/DragonBallGameView.ts:242`).

## 6. Chưa có nguồn: đề xuất, chờ chủ dự án chốt

Những điểm sau client không quyết định; đề xuất và câu hỏi ở [`THIET-KE-MINI-SLOT.md`](THIET-KE-MINI-SLOT.md) §2.

- Nghĩa chính xác của "Thùng Phá Sảnh J".
- Tỷ lệ ra ký hiệu của từng cuộn (client không biết, chỉ hiện kết quả).
- Mầm hũ, tỷ lệ trích.
- Chữ lỗi `mgs` của 1302: chưa thấy trong client vì nội dung do server gửi.

Điểm chỉ thử được bằng client thật, sau khi lead gộp và deploy: thứ tự hàng Dragon Ball khi vẽ dòng, và màn nổ hũ của cả ba bản.
