# Hợp đồng giao thức — LIÊNG (gid 5)

> Rút từ mã client Go88 dịch ngược (`C:/Reverse/go88/assets/scripts/L00/`), ảnh luật chính thức
> đóng trong client, và prefab. Mỗi khẳng định kèm `tệp:dòng`.
>
> **Đã qua một vòng thẩm tra phản biện**: 4 hướng trinh sát × 1 vòng bác bỏ, **174 khẳng định
> được mở lại tận nơi, 27 sai** đã loại hoặc sửa. Những chỗ còn nghi ghi ở §9.
>
> Đọc kèm: `GO88-BACAY-HOP-DONG.md` — tài liệu này chỉ nói chỗ Liêng **KHÁC** Ba Cây.
>
> Lập 2026-09-21.

---

## 1. Kết luận lớn nhất

**Liêng không phải Ba Cây đổi luật.** Ba Cây là game một vòng: chia bài → lật → chốt.
Liêng là game **cược theo lượt**: ante → tối đa 3 vòng Tố/Theo/Xem/Úp → nồi → chốt.

🔴 **Đính chính một hiểu nhầm dễ mắc:** `BaCayMessageHandler.js:59-70` khai **đúng mười lệnh y
hệt** bộ của Liêng (DEAL_CARDS 1500, CHANGE_TURN 1501, FINISH_GAME 1502, RAISE/CALL/FOLD/CHECK…).
Tức đây là **khuôn chung của họ game tố** trong Go88, không phải thứ Liêng tự đẻ ra. Khác biệt là
Ba Cây **không dùng** mấy lệnh cược, còn Liêng dùng. Đừng viết "Ba Cây không có buy-in vì nó là
game khác loại" — nó có khai, chỉ là không chạy.

| | Ba Cây / Cào Rùa | Liêng |
|---|---|---|
| gid trên dây | 15 (`vgcg_15`) | **5** (`vgcg_5`) |
| Dải lệnh riêng | 1500–1504 | **699–710** |
| Cược | Cố định theo bàn | **Ante + tối đa 3 vòng tố/theo** |
| Nhịp | Cả bàn cùng lúc | **Theo lượt** (`CHANGE_TURN`) |
| Tiền vào bàn | Không | **Buy-in — chip trên bàn tách khỏi ví** |
| Chia tiền | Một nồi, một người thắng | 🔴 **NHIỀU nồi, mỗi nồi một người thắng** |
| Hoà | Chia bài thêm (`acps`) | Không — phân định bằng **chất** |
| Nhà cái | Không | Không |
| Số ghế | 9 hoặc 5 | 5 hoặc 9 |

---

## 2. Luật chơi

### 2.1 Chấm điểm — `LiengController.js:786-816`

```
với mỗi lá:  N = floor(code/4) + 1          // 1..13
             chỉ cộng khi N < 10            // 10/J/Q/K cộng 0
điểm = tổng % 10                            // 0..9
```

Rồi **ghi đè** theo bộ, thứ bậc từ cao xuống:

| Bộ | Mã `rh` | Điều kiện |
|---|---|---|
| **Sáp** | 12 | ba lá **cùng QUÂN** (cùng mặt) — 🔴 KHÔNG phải cùng chất |
| **Liêng** | 11 | ba lá liên tiếp, không cần cùng chất |
| **Ảnh** | 10 | ba lá đều J/Q/K **và có đúng một đôi** — J-Q-K rơi vào nhánh Liêng |
| điểm thường | 0–9 | còn lại |

🔴 **A = 1 ở Liêng**, khác mọi game khác. `GameCardSprite.js:184-195`:
`if (1 === this.N && gameID != GAME.LIENG) this.N = 14`. Nên **A-2-3 là Liêng, Q-K-A thì không**.

🔴 **J-Q-K rơi vào nhánh Liêng (11), không phải Ảnh (10)** — vì nhánh "ba lá khác nhau + liên
tiếp" được kiểm TRƯỚC (`LiengController.js:795-814`). Nhánh Ảnh chỉ với tới bài có **đúng một
đôi** toàn J/Q/K. Ảnh luật của Go88 tự viết nhập nhằng (có đồng thời dòng "Liêng: 3 lá liên tiếp"
và dòng "Ảnh: 3 lá đều là quân Tây"); **code là nguồn có thẩm quyền**, vì nó vẽ màn hình người chơi.

### 2.2 So bài khi bằng điểm — so CHẤT

Thứ tự chất: **rô > cơ > chuồn > bích**.
🔴 **Không đơn điệu theo mã chất.** `code % 4` cho 0=bích, 1=chuồn/tép, 2=rô, 3=cơ ⇒ thứ tự thật là
**2 > 3 > 1 > 0**. Sắp theo mã thô là sai. (Ánh xạ này khớp `Card.cs` `Suit { Bich=0, Tep=1,
Ro=2, Co=3 }` đang có.)

Độ lớn lá dùng cho tie-break là **A > K > Q > J > 10 > … > 2** — thang thứ HAI, khác thang tính
điểm (nơi A=1). Hai thang cùng tồn tại, đừng gộp.

### 2.3 Những thứ Liêng KHÔNG có

- **Không** nhà cái / ôm chuông. Ante bằng nhau cho mọi người. `C` → `isHost`
  (`GameBaseController.js:95-104`) chỉ là **chủ bàn**, được hiện nút Bắt đầu.
- **Không** chia bài thêm khi hoà. Không `acps`, không prefab extratime.
- **Client không so bài.** Luật chấm điểm ở client chỉ để hiện tạm bài của chính mình khi lật.
  **Server là nơi quyết.**

---

## 3. Bộ lệnh 699–710

Khung vận chuyển y hệt Ba Cây: `[5, zoneName, roomID, {cmd, …}]`.

| cmd | Tên | Chiều | Payload |
|---|---|---|---|
| 699 | BUY_IN | ↑↓ | ↑ `{m}` · ↓ `{uid, m}` — **phát cho CẢ BÀN**, không riêng người mua |
| 700 | DEAL_CARDS | ↓ | `{cs, lpi, ps}` — **không có ô `T`** (khác 1500 của Ba Cây) |
| 701 | CHANGE_TURN | ↓ | `{tP:{uid}, fP:{uid, cb, m, pS}}` |
| 702 | FINISH_GAME | ↓ | `{fP, ps[], pots[], mX}` |
| 704 | RAISE | ↑ | `{b}` — 🔴 `b` là **tiền tố THÊM**, không phải mức tổng mới |
| 705 | CALL | ↑ | `{}` |
| 706 | FOLD | ↑ | `{}` |
| 708 | READY_DEAL_CARD | ↓ | `{T}` (ms) |
| 709 | FLIP_CARDS | ↑↓ | ↑ `{cs:[1 lá]}` · ↓ `{uid, cs:[1 lá]}` |
| 710 | CHECK | ↑ | `{}` |

`ELiengPlayState` (ở `fP.pS` và `ps[].pS`) — `GameDefine.js:154-161`:
`FOLD=1, CALL=2, CHECK=3, RAISE=4, ALL_IN=5, TURN=6`.

### 🔴 3.1 Ba cạm bẫy của bộ lệnh này

**(a) Sau khi một người ra đòn, server KHÔNG được dội lại 704/705/706/710.**
Client cập nhật toàn bộ qua `CHANGE_TURN 701`. Dội lại là vẽ hai lần.

**(b) Mỗi khung 709 xuống phải mang ĐÚNG MỘT lá MỚI.** `CardSet.flipCard` dùng **bộ đếm nội bộ**
`flipIndex`, tăng TRƯỚC khi vẽ (`CardSet.js:562`), và `reset()` đặt nó về 0 (`CardSet.js:86`).
Nên lá lộ **đầu tiên vẽ vào ô 1 (lá giữa)**, lá thứ hai vào ô 2; **ô 0 không bao giờ được lật**.
Client chỉ đọc `cs[0]` (`LiengController.js:1174`). Gộp hai lá vào một khung là vẽ sai chỗ.
Trần cứng **2 lá** — `onBtnSelectCardFlip` chặn khi `totalCardShow >= 2` (`LiengController.js:1306`).

**(c) `rh` quá 12 là hỏng im lặng.** Atlas có sprite `BoDoi_win/BoDoi_lose` nhưng không script nào
tham chiếu. Gửi `rh=13` thì `LiengScoreUI.setScore` rơi hết mọi nhánh → sprite rỗng, không báo lỗi.

### 3.2 `LiengMessageHandler.js` là MÃ CHẾT

🔴 `receiveMessage` (`:104-127`) ở các nhánh CALL/FOLD/RAISE/CHECK/FLIP_CARDS gọi
`i.getInstance().receiveMessage(...)` — **đệ quy vô hạn vào chính nó**. Y hệt lỗi của
`BaCayMessageHandler.js`. Đường định tuyến THẬT là `LiengController.onReceiveMessage`
(`LiengController.js:278-308`). Đừng đọc hợp đồng từ tệp chết.

---

## 4. Đường tiền — phần khác Ba Cây nhiều nhất

### 4.1 Ví bàn (chip) tách khỏi ví thật

Client phân biệt rõ **`m`** (chip trên bàn) với **`rM`** (ví thật). Chỉ họ game tố dùng `rM`.

🔴 **Hệ quả: chip trên bàn là TIỀN THẬT NẰM NGOÀI VÍ.** Ba Cây có phơi nhiễm bằng 0 vì chốt trọn
mỗi ván. Liêng thì không — tiền nằm trên bàn qua nhiều ván. Hiện **chưa có gì bảo vệ** khoản đó
khi tiến trình chết giữa chừng.

`IWallet.GetTableBalanceAsync` đã lường trước ví bàn nhưng **bản cài hiện tại là hàm rỗng** —
trả thẳng số dư ví chính.

### 4.2 Ante

Mọi người đặt ante **bằng nhau** = `b` của bàn, lúc chia bài.
🔴 Điều kiện mà dễ bỏ sót: client chỉ **tự bịa** ante = `this.bet` **khi server KHÔNG gửi `cb`**;
có `cb` thì dùng `cb` (`LiengController.js:694-700`). **Backend phải chốt đi theo nhánh nào.**

### 4.3 🔴 Nồi phụ (side pot) — bất biến bị phá

`LiengController.js:1046-1068` — `updatePotFinishGame` duyệt mảng `pots`, **mỗi phần tử dựng một
khối chip riêng** tại `170*(i - n/2)`, mỗi nồi có `uid` người thắng riêng, rồi `moveChipToPlayer`
về đúng người đó.

Đối chiếu: `BaCaySettlement.cs:136` — Ba Cây là **một nồi phẳng, một người thắng**.
⇒ `SettlementRequest` hiện tại **không diễn đạt được** N người nhận. Đây là chỗ phải sửa tầng tiền,
không phải chỗ thêm luật.

### 4.4 Buy-in

- Đáp lệnh mua chip là `cmd 699 {uid, m}`, **phát cho cả bàn**.
- 🔴 **Không có lệnh rút chip về ví.** Nút "Rút tiền" của Liêng thực ra là nút **mua chip**;
  `STAND_UP` client không bao giờ gửi.

---

## 5. Vào bàn — luồng KHÁC Ba Cây

Ba Cây: gửi thẳng khung `[3, zone, rid, pwd]`.
Liêng: **phải qua `cmd 315 BOOK_ROOM` trước**, rồi mới gửi khung vào bàn **6 ô** kèm tiền mua chip:
`[3, zone, rid, pwd, null, {m}]`.

Đáp 315 phải đủ 7 ô: `{cmd:315, tfb, rid, b, MMBI, mMBI, sid, hpwd}`.

🔴 **`MMBI` / `mMBI` phải > 0 ở MỌI chỗ** (300, 307, 308, 315, 202). Bảng chọn buy-in dựng bằng
`[mMBI, mMBI+b, mMBI+2b, …, ≤ MMBI]`. Ba Cây để `MMBI = 0` — giữ nguyên là bảng rỗng.

🔴 **Chơi nhanh mang `mMBI` (tối thiểu), KHÔNG phải `MMBI`.**
`BaseScene.js:355, :473, :484` → `GamePlayManager.js:418-425` đặt vào ô `{m}`.
`moneyBuyIn = MMBI` ở `BaseScene.js:525-528` **không hề đi lên dây** — nó chỉ được
`LiengController.buyIn()` đọc cho đường 699. Tính vốn bàn theo `MMBI` là lệch ngay ván đầu.

Nhánh bàn ảo `rid === -1` được kiểm **TRƯỚC** nhánh LIENG/POKER/XITO — không đi qua 315.

---

## 6. Backend phải làm gì

### 🔴 6.1 Chốt chặn đầu tiên: `SimmsHub` khoá cứng vào Ba Cây

`SimmsHub.cs:681`:
```csharp
if (conn.RoomId == 0 || !_tables.TryGet(conn.RoomId, out var ban) || ban is not SimmsBaCayTable t) return;
```
**MỌI lệnh trong bàn** đi qua câu này — kể cả 4 lệnh **dùng chung mọi game bài**: `5` sẵn sàng
(`:685`), `102` chat (`:700`), `698` bắt đầu (`:714`), `106` báo quay (`:720`). Chưa nới thì bàn
Liêng **không nhận nổi cả lệnh Sẵn sàng lẫn lệnh Chat**, chứ chưa nói tới 699–710.

Tổng cộng **10 chỗ** đóng cứng vào `SimmsBaCayTable`. Thẩm tra cho thấy chúng **không đồng hạng**:
5 chỗ chỉ cần đổi sang lớp gốc `SimmsTable`, **2 chỗ là `new`** — đó mới là điểm rẽ nhánh thật.

`cmd 300` có mang `gid` nhưng hub **bỏ qua hoàn toàn**, luôn trả bàn của game duy nhất nó biết.

### 6.2 Khác

- `SqlWallet.DbOf` **không có nhánh Liêng** → gọi tới là ném `ArgumentOutOfRangeException`.
  Trên máy live **chưa có DB nào** cho Liêng.
- **Bot ở bàn Simms chưa từng ra một lệnh nào** — là mã chết *có chủ ý*, vì Cào Rùa không có
  quyết định nào ảnh hưởng kết quả. Liêng thì có: bot phải biết tố/theo/bỏ. Cần bộ não mới.
- **Phanh trần lỗ bot sẽ báo động giả.** Nó đo `−SUM(Amount)` mọi dòng `AccountID ≤ 0` trong ngày;
  mỗi lần bot buy-in sinh một dòng trừ. Mối nguy thật không phải "cộng dồn" mà là **lượng chip
  đang nằm trên bàn** chưa được tính vào đâu cả.
- **Bot chat** đóng cứng luật Ba Cây (điểm 0..9, bộ J♥Q♥K♥). Liêng có **bộ 18 câu riêng**.
- Cấu hình Simms **không đọc từ `appsettings`** — mã game và gid nằm cứng trong mã nguồn, một
  tiến trình chỉ phục vụ được một game.
- Bộ bàn sảnh Liêng thật của Go88 nằm sẵn trong client dạng mock: **16 bàn rid 55..70**, gid 5,
  tên `Lieng#0..#15`, cược 100→50.000, ghế xen kẽ 5/9.

---

## 7. Client — khối lượng thật

```
Bao đóng require từ LiengController : 67 script
   đã bê sẵn                        : 51
   PHẢI BÊ MỚI                      : 16

Tài sản: 126 tệp / 19,0 MB
   đã có (đối chiếu theo uuid)      : 93 tệp / 16,10 MB
   MỚI                              : 33 tệp / 2,88 MB
      riêng Liêng   : 10 tệp (153 KB)
      dùng chung    : 23 tệp (2.793 KB) → phải vào bundle `cardroom`
```

Thư mục `Lieng/` của Go88 rất mỏng: **10 tệp / 152,5 KB** (5 png, 4 prefab, 1 .fire).
Không spine, không âm thanh, không plist riêng — phần nhìn chủ yếu **dùng chung**.

### 🔴 7.1 Cạm bẫy phần nhìn

- **`scene-sang-prefab.js` cho ra prefab SAI mà không báo lỗi.** Chạy thử trên `LiengScene.fire`
  ra đúng 2 node, mất hẳn nhánh `PopupController`. `LiengScene.fire` có 12 phần tử và **hai nhánh
  gốc**; `BaCayScene.fire` có 10 và một nhánh.
- **`CanvasScene` trong prefab bọc sẽ không giải được** — lớp giả đã bê có uuid KHÁC bản gốc.
- **Bẫy uuid:** Go88 có **hai SpriteAtlas khác nhau trỏ vào cùng một PNG**, cùng 75 tên frame,
  nhưng uuid từng frame khác nhau. Bản đã bê chỉ có một cái.
- **Thiếu 11 tệp mp3** mà Liêng gọi tới (nạp động theo đường dẫn nên đồ thị uuid không thấy).
  Loại hỏng im lặng — game chạy, chỉ là câm.
- **Hai tên script đụng tên có sẵn trong Roy88** — Cocos cấm trùng tên tệp script toàn project.
  Đã có tiền lệ xử ở bản Ba Cây (đổi tên PHÍA ROY88, giữ uuid).
- Bàn Liêng là bản **có người chia bài (Dealer)** — khác prefab và khác spine so với Ba Cây,
  nhưng **cùng script** `CardGameTableController` (đã bê).
- Logo tên game **không nằm trong prefab**, gán lúc chạy (node `Sgame_Poker`, `cc.Sprite` rỗng).

---

## 8. Mốc thời gian client TỰ chạy (server không điều khiển được)

| Mốc | Giá trị | Ghi chú |
|---|---|---|
| Đếm ngược sau chia bài | 10 s | |
| **Mỗi lượt cược** | **20 s** | 🔴 **đóng cứng ở client**, không đọc từ bản tin |
| Ẩn tiền/điểm cuối ván | 5,5 s | |
| Gọi `endGame`, reset bàn | 6,0 s | `tfeg` của 202 chỉ dùng cho nhánh khác |
| Chống bấm dội Úp/Theo/Xem | 2 s | chỉ là gợi ý, nằm ở client |
| Chống bấm dội Tố | 0,3 s | |

Hai chốt client **tự rời bàn**: (a) 3 ván liên tiếp không thao tác; (b) `_realMoney < this.bet`.

---

## 9. Chưa chắc — phải xác minh trước khi code

1. **Số vòng cược tối đa = 3** lấy từ **ảnh luật**, không từ code. Client không đếm vòng, chỉ chạy
   theo `CHANGE_TURN`. Server quyết hoàn toàn ⇒ cần chốt lại bằng bắt gói live hoặc chấp nhận tự đặt.
2. **Ante: đi nhánh `cb` hay để client tự bịa?** Cả hai đều chạy được, nhưng phải chọn một và
   ghi vào hợp đồng, không để tuỳ hứng.
3. **Mã kế toán `GameId.Lieng`** chưa chốt. Cần khai `led.GameSource` trước khi code —
   🔴 chú ý: địa chỉ DB của bảng đó KHÔNG phải như `Protocol.cs:119` ghi (ghi trống tên DB).
4. **Client tự gửi lệnh thay người chơi** khi bật 2 ô tick "Úp/Xem" và "Theo/Tất tay", và có
   nhánh gửi **trùng lặp**. Rẽ theo `this.maxBet > tiền tôi đã đặt`, không theo `fP.pS` như
   thoạt nhìn. Server phải chịu được lệnh đến hai lần.
5. Lỗi có sẵn trong mã Go88 (không sửa, chỉ để biết): nhánh vào-lại-giữa-ván của Liêng
   **switch nhầm trường**.

---

## 10. Vòng thẩm tra thứ hai — 2026-09-22

> 4 hướng trinh sát × 1 vòng bác bỏ độc lập. **201 khẳng định** mở lại tận nơi:
> 171 đúng · 29 sai một phần (phần lớn là **dẫn lệch số dòng**, nội dung đúng) · 1 sai hẳn.
> Dưới đây chỉ ghi thứ **đổi kết luận** hoặc **chưa từng có trong hợp đồng**.

### 10.1 🔴 Sửa lại chính hợp đồng này

| Chỗ | Bản cũ ghi | Sự thật |
|---|---|---|
| §2.1 bảng bộ | Sáp = "ba lá cùng **nước**" | **cùng QUÂN** (cùng mặt). Khối chấm bài không đụng chất một lần nào. Câu cũ đọc ra thành "cùng chất" — đủ để viết sai luật. |
| §2.1 bảng bộ | Ảnh = "ba lá đều J/Q/K" | thêm **"và có đúng một đôi"**. J-Q-K là ba lá khác nhau nên rơi vào nhánh Liêng trước. |
| §3 khung | zone = `vgcg_5` | zone = **`"Simms"`** cho MỌI game bài (`NetworkConfig.js:7-9`). `vgcg_5` thuộc một bảng tên plugin khác, dùng cho phong bì kiểu "6". Dùng nhầm là server không nhận ra gói. |

### 10.2 🔴 Ba thứ thiếu là bàn Liêng KHÔNG CHẠY, và không có dòng lỗi nào

1. **Lệnh bắt đầu ván của Liêng là `698` (AUTO_START), KHÔNG phải `5`.**
   `TableMessageHandler.js:110-113` — riêng `gameID == LIENG` thì luôn gửi 698, bất kể có bật
   tự động hay không. Server không nhận 698 ⇒ bàn không bao giờ khởi động.
2. **`CHANGE_TURN 701` phải mang `tP`** (người tới lượt), không chỉ `fP`.
   `LiengController.js:878-882` — thiếu `tP.uid` thì không ai chạy đồng hồ, và điều kiện
   so `userID` ở `:940` không bao giờ đúng ⇒ **nút hành động không bao giờ bật**.
3. **`rM` phải có trong ô mô tả người chơi**, không chỉ trong `702`.
   `PlayerView.js:345-346` là chỗ DUY NHẤT ngoài 702 đặt `_realMoney`. Thiếu nó thì `_realMoney`
   đứng ở 0 ⇒ `LiengController.js:332` luôn đúng ⇒ bấm mua chip chỉ ra popup "không đủ tiền",
   **vĩnh viễn**, và không có lỗi nào trên dây để lần ra.

### 10.3 Ngữ nghĩa các ô — chỗ dễ hiểu ngược

- **`m` = chip TRÊN BÀN · `rM` = ví THẬT ngoài bàn.** Ghế hiện `m`; nút mua chip bị chặn bằng `rM`.
- **`cb` là mức cược TÍCH LUỸ của người đó, KHÔNG phải phần vừa thêm.**
  `:936 setMoney(r, …)` là **gán tuyệt đối**. Gửi kiểu delta là hiện sai cược ngay ván đầu.
  `maxBet` chỉ nhận `cb` của hành động **khác CHECK** (`:930`).
- **Số tiền trong `RAISE 704` client gửi lên là SỐ TUYỆT ĐỐI** (`betListView.currentValue`),
  không phải bội số. Trần do client tự tính và bị cắt xuống bằng stack lớn nhất của đối thủ —
  **server phải tự kiểm lại, đừng tin**.
- **Ô lỗi tên là `mgs`**, không phải `msg` (`:281`). Gõ đúng chữ mới hiện được lý do từ chối.
- **`T` ở `708` / START_BETTING tính bằng MILI GIÂY** (`:302`, `:1184`). Gửi giây là đồng hồ
  chạy nhanh 1000 lần.

### 10.4 🔴 `FINISH_GAME 702` — hai chốt làm hỏng hình

- **`fP` phải NẰM NGOÀI mảng `ps`.** `:1024-1032` lặp `ps` rồi gọi RIÊNG `updateUserFinishGame(e.fP)`.
  Nhét `fP` vào cả `ps` ⇒ hai hộp điểm chồng nhau, hai lần tiếng thắng, hai MoneyUI bay lên.
- **`rh` phải gửi cho MỌI phần tử `ps`**, kể cả người thua và người đã úp bài. Thiếu ⇒ `n = ""`
  ⇒ sprite null ⇒ **ô nhãn của người đó trống trơn**, không lỗi, không log.
- Nhịp cố định ở client: tiền người thắng set ở **3,7 s**, ẩn UI ở **5,5 s**, `endGame` ở **6,0 s**.
  Đừng mở ván mới sớm hơn ~6 s sau khi gửi 702.

### 10.5 Lật bài `709` — một cơ chế chơi, không phải chỉ một mã lệnh

Người chơi được lật **tối đa 2 trong 3 lá** cho cả bàn xem. Client gửi lên **mã lá (ordinal)**,
không phải chỉ số. 🔴 Client có **lệch một**: `:1303` dùng `<= 2` trong khi nút ẩn ở `< 2` và
`onBtnSelectCardFlip` chặn ở `>= 2` — client bị sửa có thể gửi **lá thứ ba**.
**Server phải tự chặn 2 lá, và kiểm lá gửi lên đúng là lá của người đó.**

### 10.6 Hai lỗ hạ tầng phải quyết trước khi có chip trên bàn

1. **Đường Simms KHÔNG có chống trùng ở tầng lệnh.** Khung có sẵn `IIdempotencyStore` và
   `Dispatcher.cs:180-190` dùng nó cho đường Roy88, nhưng `SimmsHub` không hề nhận. Cộng với
   §9.4 (client có nhánh gửi trùng lặp) thì đây là chỗ phải cắm, và mảnh ghép đã có sẵn đúng kiểu.
2. **Ghế của người rớt mạng bị giữ VÔ THỜI HẠN trên đường Simms.** Cơ chế ân hạn 60 giây
   (`TableTicker.ThuHoiGheHetAnHan`) có sẵn nhưng đường Simms chưa bao giờ gọi tới
   (`SimmsHub.cs:182` ghi rõ). Với Liêng thì ghế bị giữ cũng đồng nghĩa **chip bị giữ**.
   Ghế chỉ được nhả ở **đúng hai chỗ** — `GameTable.cs:187` (trong `Leave`) và `GameTable.cs:303`
   (thu hồi hết ân hạn) — nên móc trả chip về ví cắm vào hai chỗ đó là phủ hết, kể cả đường bot.

### 10.7 Đã trả lời được, và đã CHỐT

| Câu hỏi cũ | Trả lời |
|---|---|
| §9.3 mã kế toán | **ĐÃ CHỐT: 201** (`GameId.LiengGo88`), DB `eCardGame.LiengDB`, đã khai `led.GameSource`. |
| Thứ tự Sáp/Liêng/Ảnh | **Không có trong client** — 4.747 tệp JS không có một phép so hai bài nào. Chủ dự án chốt: Sáp > Liêng > Ảnh > điểm, điểm 0 thấp nhất. |
| So hai bài cùng loại | **Không có trong client.** Chủ dự án chốt: theo thang độ lớn A>K>Q>…>2. |
| So chất khi bằng điểm | Chủ dự án chốt: mỗi người lấy **lá có chất cao nhất** (trùng chất thì lấy lá to hơn), so chất trước rồi so độ lớn. Bài thường bằng điểm **KHÔNG** so độ lớn ba lá trước. |
| A-2-3 / Q-K-A | 🔴 **CỐ Ý LỆCH CLIENT.** Chủ dự án chốt luật phổ thông: **A đứng cả hai đầu** — A-2-3 là Liêng nhỏ nhất, Q-K-A là Liêng to nhất. Client Go88 giữ A = 1 nên chỉ nhận A-2-3. Xem §10.8. |

### 10.8 🔴 DANH SÁCH VÁ CLIENT (bắt buộc làm khi bê bundle Liêng sang Roy88)

| # | Tệp | Chỗ | Vì sao |
|---|---|---|---|
| 1 | `LiengController.js` | ~dòng 806, nhánh chấm chuỗi | Thêm nhánh nhận `[1,12,13]` ⇒ Q-K-A là Liêng. **Không vá thì người cầm Q-K-A thấy hiện "1 điểm" lúc lật, rồi lúc chốt ván đổi thành "Liêng"** — bài mình bị chấm lại trước mắt. Client tự chấm bài của CHÍNH mình ở `:844`, dùng chung bộ vẽ với nhãn server gửi ở `:1122`. |

Ngoài chỗ này, phần chấm bài của server **khớp client từng bộ một** — đã đối chiếu máy móc
cả **22.100** bộ ba lá, lệch đúng **64** bộ và tất cả đều là Q-K-A (`LiengHandTests`).
