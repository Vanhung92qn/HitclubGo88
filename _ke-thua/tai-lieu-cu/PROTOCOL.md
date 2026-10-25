# Hợp đồng giao thức — hệ game bài (bản 1.2)

> Tài liệu này là **nguồn sự thật** cho cả hai phía. Server `CardGame.Server` (net10.0) và
> client Cocos 2.4.10 đều phải bám đúng đây. Sửa giao thức = sửa tệp này trước, code sau.

Ngày lập: 2026-09-11.

---

## 0. Vì sao thiết kế như thế này

Ba nguồn:

1. **Mô hình 2 tầng của SmartFoxServer** — cả Sunwin lẫn Go88 đều dùng, độc lập nhau. Đó là
   chuẩn de-facto của thị trường VN, không phải ngẫu nhiên.
2. **Bài học đo được từ hệ cũ của chúng ta** — xem §8.
3. **Những gì KHÔNG bắt chước** — xem §9.

Nguyên tắc xuyên suốt: **tầng vận chuyển không bao giờ biết luật game**. Thêm game mới chỉ là
thêm một dải `cmd`; không đụng một dòng nào của tầng mạng.

---

## 1. Phong bì (envelope)

Một khung JSON duy nhất cho MỌI bản tin, cả hai chiều.

### Client → Server

```json
{ "i": 42, "t": 5, "g": 51, "c": 51001, "d": { "amount": 1000 }, "x": "9f2c…" }
```

| Khoá | Kiểu | Bắt buộc | Nghĩa |
|---|---|---|---|
| `i` | int | ✅ | **Số thứ tự lệnh**, client tự tăng. Server PHẢI vọng lại trong phản hồi trực tiếp. |
| `t` | int | ✅ | Loại bản tin — §2 |
| `g` | int | khi `t`∈{5,8} | GameID — §4 |
| `c` | int | khi `t`∈{5,6} | Mã lệnh trong game — §5 |
| `d` | object | tuỳ lệnh | Dữ liệu |
| `x` | string | **chỉ lệnh TIỀN** | Khoá chống trùng (GUID) — §7 |

### Server → Client

```json
{ "i": 42, "t": 5, "g": 51, "c": 51101, "d": { … }, "e": 0 }
```

| Khoá | Kiểu | Nghĩa |
|---|---|---|
| `i` | int | Vọng lại `i` của lệnh gây ra phản hồi này. **Vắng mặt (hoặc 0) = server tự đẩy**, không phải trả lời ai. |
| `e` | int | Mã lỗi. `0` = thành công. Âm = lỗi — §6 |

**Quy tắc cứng:** mọi trường không có trong bảng đều bị **bỏ qua im lặng**, không phải lỗi.
Nhờ vậy thêm trường mới không làm gãy client cũ.

---

## 2. Loại bản tin (`t`)

Giữ đúng số của SmartFox để sau này ai đọc code game bài VN cũng thấy quen.

### Client → Server

| `t` | Tên | Dùng khi |
|---|---|---|
| 1 | `LOGIN` | Bắt tay, gửi access token |
| 2 | `LOGOUT` | Chủ động thoát |
| 3 | `JOIN_ROOM` | Vào một bàn **cụ thể** (biết `roomId`) |
| 4 | `LEAVE_ROOM` | Rời bàn |
| 5 | `ROOM_CMD` | **Lệnh trong bàn** — mang `g` + `c`. Đây là nơi mọi luật game sống. |
| 6 | `ZONE_CMD` | Lệnh ngoài sảnh — mang `c` (danh sách bàn, đổi mức cược…) |
| 7 | `PING` | Đo trễ + giữ kết nối |
| 8 | `QUICK_JOIN` | **Chơi ngay**: gửi `g` + mức cược, server tự xếp bàn |

### Server → Client

| `t` | Tên | Nghĩa |
|---|---|---|
| 1 | `LOGIN_RES` | Kết quả đăng nhập + hồ sơ + số dư |
| 2 | `LOGOUT_RES` | |
| 3 | `JOIN_ROOM_RES` | **Kèm ảnh chụp ĐẦY ĐỦ trạng thái bàn** — §3 |
| 4 | `LEAVE_ROOM_RES` | |
| 5 | `EXTENSION` | **Mọi sự kiện trong game về qua đây** |
| 6 | `PONG` | |
| 9 | `KICK` | Server đá: token hết hạn, đăng nhập nơi khác, bảo trì |

---

## 3. Ảnh chụp vs bản tin delta

Đây là quyết định quan trọng nhất về hiệu năng. Hệ cũ gửi **trọn đồ thị session** ở mỗi pha:
`JToken.FromObject(_session)` rồi `DeepClone()` cho **từng người**, lặp ở 6 điểm broadcast.
Bàn 6 người = 1 lần reflect + 6 DeepClone + 6 gói ~3,9 KB **mỗi pha**.

Đo được: **3.911 B → 68 B (giảm ~98%)** khi chuyển sang delta. (Đối chiếu: nén tên khoá /
msgpack chỉ được 26–36% — nên **làm delta trước, đừng đụng định dạng dây**.)

**Luật:**

| Tình huống | Gửi gì |
|---|---|
| `JOIN_ROOM_RES` / `QUICK_JOIN` | **Ảnh chụp đầy đủ** |
| `RESYNC` (sau khi nối lại mạng) | **Ảnh chụp đầy đủ** |
| Mọi chuyển pha, mọi hành động | **Delta** — chỉ thứ vừa đổi |

Ảnh chụp đầy đủ chỉ xuất hiện đúng hai chỗ. Không có chỗ thứ ba.

---

## 4. GameID (`g`)

**Dùng đúng `BettingGame.Common/Configs/GameID.cs` hiện có** — vì tầng tiền (`BettingGameCore`,
các SP) đã ghi sổ theo dải số này. Phát minh số mới = lệch sổ sách.

| `g` | Game | Trạng thái |
|---|---|---|
| 51 | Ba Cây | **làm trước tiên** |
| 59 | Liêng | làm thứ hai — *phép thử "game sau rẻ"* |
| 52 | Phỏm | |
| 54 | Tiến Lên MN | |
| 55 | Mậu Binh | |
| 57 | Poker | |
| 58 | Sâm Lốc | |
| 53 | Poker HK | |
| 60 | Chắn | |
| 61 / 62 | Ba Cây Gà / Biên | biến thể của 51 |
| 63 | Xóc Đĩa | không phải game bài, dùng chung tầng mạng |

---

## 5. Cấp phát mã lệnh (`c`)

**Công thức: `c = g * 1000 + n`.** Ba Cây (51) chiếm 51000–51999. Không bao giờ đụng nhau,
không cần sổ đăng ký tập trung, nhìn mã là biết game nào.

Dải `0–999` dành cho **lệnh dùng chung mọi game bài** (ngồi/đứng/sẵn sàng/chat/emote/resync).

Quy ước trong mỗi dải:

| `n` | Chiều |
|---|---|
| 001–099 | client → server (hành động) |
| 101–199 | server → client (sự kiện) |
| 900–999 | gỡ lỗi / công cụ, **tắt ở bản phát hành** |

### 5.1 Lệnh dùng chung (`c` = 0–999)

| `c` | Tên | Chiều | `d` |
|---|---|---|---|
| 1 | `SIT` | → | `{ seat }` |
| 2 | `STAND` | → | `{}` |
| 3 | `READY` | → | `{ ready }` |
| 4 | `CHAT` | → | `{ text }` |
| 5 | `EMOTE` | → | `{ id, toSeat }` |
| 6 | `RESYNC` | → | `{}` — xin lại ảnh chụp đầy đủ |
| 101 | `PLAYER_JOINED` | ← | `{ seat, uid, name, avatar, balance }` |
| 102 | `PLAYER_LEFT` | ← | `{ seat, reason }` |
| 103 | `CHAT_MSG` | ← | `{ seat, text }` |
| 104 | `EMOTE_MSG` | ← | `{ fromSeat, toSeat, id }` |
| 105 | `BALANCE` | ← | `{ seat, balance, delta }` |
| 106 | `SNAPSHOT` | ← | ảnh chụp đầy đủ (trả lời `RESYNC`) |

### 5.2 Sảnh — danh sách bàn (`t` = 6, `ZONE_CMD`)

Chốt **đi theo Go88**: có danh sách bàn thật, chọn bàn cụ thể, có hiện số người.
Đối chiếu `TableCellRoomBinhThuong.js:76-84` — một ô bàn của họ hiển thị đúng các trường dưới đây.

| `c` | Tên | Chiều | `d` |
|---|---|---|---|
| 10 | `ROOM_LIST` | → | `{ g, bet? }` — xin danh sách bàn của một game (lọc theo mức cược nếu có) |
| 11 | `ROOM_SUB` | → | `{ g }` — đăng ký nhận cập nhật sảnh |
| 12 | `ROOM_UNSUB` | → | `{ g }` |
| 13 | `CREATE_ROOM` | → | `{ g, bet, maxSeat, pwd? }` — mở bàn riêng |
| 110 | `ROOM_LIST_RES` | ← | `{ g, rooms: [Room] }` |
| 111 | `ROOM_UPD` | ← | `{ g, rooms: [Room] }` — **delta**, chỉ bàn vừa đổi |
| 112 | `ROOM_GONE` | ← | `{ g, rids: [int] }` — bàn đã đóng |

**Lược đồ `Room`** (tên đầy đủ; Go88 nén thành `b/uC/Mu/mMBI/MMBI/hpwd/rid` — ta **chưa nén**,
xem §9 "nén tên khoá vội"):

```json
{
  "rid":      1042,      // mã bàn
  "bet":      1000,      // mức cược
  "seats":    4,         // số người đang ngồi        (Go88: uC)
  "maxSeat":  7,         // tổng ghế (Ba Cây=7, server đẩy theo bàn — §13.1)
  "minBuyIn": 20000,     // buy-in tối thiểu          (Go88: mMBI)
  "maxBuyIn": 200000,    // buy-in tối đa             (Go88: MMBI)
  "locked":   false,     // có mật khẩu               (Go88: hpwd)
  "state":    "PLAYING"  // WAITING | PLAYING | FULL
}
```

Client vẽ thanh đầy bàn bằng `seats / maxSeat` và nhãn `"4/6"` — y Go88.

**Vào bàn:**

- `JOIN_ROOM` (`t`=3) `{ rid, pwd? }` — vào **bàn cụ thể** người chơi tự chọn.
- `QUICK_JOIN` (`t`=8) `{ g, bet }` — **chơi ngay**, server tự xếp. Giữ lại vì đây là luồng
  duy nhất Ba Cây hiện có, và nó vẫn là đường vào nhanh nhất.

> 🤖 **Ràng buộc với bot:** `seats` là **số ghế có người thật ngồi**, bot ngồi cũng tính.
> Đây là chỗ duy nhất người chơi cảm nhận được "sảnh đông", nên bot ngủ đông (§12) **phải
> vẫn ngồi trên ghế** để `seats` không tụt về 0. **Cấm bịa `seats`** lớn hơn số thực thể
> đang ngồi: người chơi bấm vào thấy bàn vắng hơn quảng cáo là lộ ngay, và trông như lỗi.

### 5.3 Chat & emote (`c` = 4 / 5 → 103 / 104)

Go88 có chat trong bàn (`CHAT=1711`, `CHAT_WITH_PARAM=1712`, `SUBSCRIBE_CHAT=1705`).
Ta gộp vào dải dùng chung ở §5.1 — **đã làm ở bản 1**.

Xử lý ở **tầng khung**, không đẩy xuống module: mọi game bài chat giống hệt nhau, chép
sang từng game là để chúng trôi dạt khỏi nhau.

| Chiều | `c` | `d` |
|---|---|---|
| → | 4 `CHAT` | `{ text }` |
| ← | 103 `CHAT_MSG` | `{ seat, text }` — phát cho **cả bàn, kể cả người gửi** |
| → | 5 `EMOTE` | `{ id, toSeat }` — `toSeat = -1` là ném cho cả bàn |
| ← | 104 `EMOTE_MSG` | `{ fromSeat, toSeat, id }` |

**Luật server bắt buộc** (client là thứ duy nhất kẻ phá không thèm dùng):

- `text` **tối đa 200 ký tự** sau khi làm sạch; rỗng hoặc dài hơn → `BAD_MESSAGE`.
- **Lọc sạch ký tự điều khiển.** Không phải chuyện thẩm mỹ: một chuỗi `
` dài đẩy hết tin
  của người khác ra khỏi khung chat — chặn được bằng độ dài thì không chặn được bằng số dòng.
- **Hạn ngạch gáo token**: 6 lượt dồn một lúc, nạp lại 1 lượt/1,5 giây. Vượt → `INVALID_ACTION`.
  Chat và emote **dùng chung một gáo**: đứng từ phía người bị spam thì mười dòng chữ hay mười
  quả cà chua đều là một kiểu quấy rối; tách hai gáo chỉ cho phép spam gấp đôi.
- `id` ngoài dải `0–63`, hoặc `toSeat` ngoài bàn / trỏ vào ghế trống → từ chối.

**Người gửi cũng nhận lại tin của mình.** Client không phải tự vẽ rồi đoán xem server có nhận
được hay không — thấy tin hiện lên là biết đã tới nơi.

### 5.3b Đẩy số dư (`c` = 105 `BALANCE`)

`{ seat, balance, delta }` — phát cho cả bàn **sau mỗi lần ví trả lời**: lúc trừ tiền cược,
lúc hoàn cược, và sau khi chia tiền cuối ván.

Vì sao cần, khi `SETTLE` đã nói ai ăn thua bao nhiêu: `SETTLE` là để **chạy hiệu ứng**, còn
số dư đúng chỉ tồn tại **sau** vòng gọi DB. Bắt client tự cộng trừ lấy là để con số trên màn
hình trôi dần khỏi ví thật sau mỗi ván lỗi, mỗi gói mất, mỗi lần làm tròn phế khác server.

Hai con số trong bản tin **luôn khớp nhau**: `balance` mới = `balance` trước đó + `delta`.
Client được phép tin `balance` và dùng `delta` chỉ để chạy số nhảy.

> 🔴 **Ràng buộc cài đặt:** server tra ghế theo **AccountId**, tuyệt đối không theo số ghế.
> Ghi sổ chạy bất đồng bộ, nên giữa lúc gọi ví và lúc ví trả lời, người cũ có thể đã rời và
> người mới đã ngồi vào đúng ghế đó — dán theo số ghế là đặt số dư của người này lên ví
> người kia.

### 5.4 Ba Cây / Cào Rùa (`c` = 51000–51999)

> 🔴 **CHỐT 2026-09-11 — theo luật Cào Rùa của Go88, KHÔNG theo biến thể có chuông.**
> Mọi người góp **tiền sàn** bằng nhau, chia 3 lá, **ai cao điểm nhất ăn hết**.
> Không chuông, không gà, không biên, không vòng đặt cược.
>
> Lý do là một quyết định kinh doanh, không phải cắt bớt cho dễ: bỏ ba pha (đặt cược, hỏi bán
> chuông, hỏi mua chuông) rút ván từ **39 giây xuống ~18 giây**, mà phế thì thu trên MỖI VÁN.
> Cùng một lượng người, ván ngắn hơn gần một nửa nghĩa là gần gấp đôi doanh thu.

**Luật chơi** (ảnh luật chính thức trong client Go88, `resources/Help/luatCHoiBaCay.png`):

- 10, J, Q, K = **0 điểm**; A = 1 điểm; còn lại theo mặt. Tổng 3 lá lấy **hàng đơn vị**.
- **Ba Tây** (cả 3 lá là J/Q/K) thắng luôn, không cần tính điểm. Xếp hạng: `Ba Tây > 9 > … > 0`.
- ⚠ **0 là BÉT**, không phải 10. Biến thể cũ quy tổng 0 thành 10 và coi 10 là cao nhất — Cào Rùa không thế.
- Hoà ở đỉnh → **rút thêm 1 lá** so; độ lớn `K=Q=J=10 < A < 2 < … < 9` (chính là điểm của lá).
- **J♥ Q♥ K♥** → ăn **×3** tiền sàn. Đúng 1/22.100 bộ.
- Chất bài **không bao giờ** ảnh hưởng kết quả.

**Client → server**

| `c` | Tên | `d` | Tiền? |
|---|---|---|---|
| 51001 | `FLIP` | `{ all }` — `all=true` lật sạch một lần | không |

Đúng một lệnh. Cào Rùa **không có lệnh tiền nào do client gửi** — tiền chỉ đi ở pha chia tiền,
do server tự tính. Lật bài không đổi kết quả, nên cũng không cần khoá chống trùng.

**Server → client**

| `c` | Tên | `d` |
|---|---|---|
| 51101 | `PHASE` | `{ phase, endsInMs, … }` — một bản tin cho MỌI chuyển pha |
| 51102 | `DEAL` | `{ myCards, othersCardCount, ante }` — bài người khác **luôn úp** tới `SHOWDOWN`. `othersCardCount` là **object** khoá theo ghế: `{"3":3,"5":3}` |
| 51103 | `FLIPPED` | `{ seat, count }` — chỉ SỐ LÁ, không lộ mặt bài |
| 51104 | `SHOWDOWN` | `{ hands: [{ seat, cards, point, baTay, jqkCo }] }` |
| 51105 | `EXTRATIME` | `{ round, draws: [{ seat, card, value }] }` — phát nhiều lần nếu rút thêm vẫn hoà |
| 51106 | `SETTLE` | `{ pot, rake, winner, bonusJQK, results: [{ seat, delta }] }` |

**Pha**: `WAITING` · `CONFIRM` · `DEALING` · `FLIPPING` · `SHOWDOWN` · `EXTRATIME` · `SETTLING`.
`EXTRATIME` **chỉ chạy khi cần**; ván bình thường bỏ qua pha này.

#### Ảnh chụp bàn Ba Cây (`SNAPSHOT`, c=106)

```jsonc
{
  "rid": 1001, "g": 51, "bet": 1000, "ante": 1000, "maxSeat": 9,
  "phase": "Flipping", "endsInMs": 4200,
  "mySeat": 2,
  "myCards": [12, 7, 43],          // CHỈ của người nhận
  "winner": null,                  // số ghế thắng, có khi ván đã ngã ngũ
  "extraRound": 0,                 // vòng rút thêm hiện tại, 0 = chưa hoà
  "seats": [{
    "seat": 3, "uid": 1234, "name": "abc", "balance": 900000,
    "inRound": true,
    "cards": 3,                    // SỐ LÁ — luôn có
    "flipped": 2,                  // đã nắn được mấy lá
    "hand": null,                  // 🔒 chỉ khác null TỪ pha SHOWDOWN
    "point": null, "baTay": false,
    "extra": null                  // lá rút thêm, công khai ngay khi rút
  }]
}
```

🔒 **`hand` / `point` là thông tin có điều kiện.** Chúng chỉ được điền từ pha `SHOWDOWN`
trở đi (`SHOWDOWN`, `EXTRATIME`, `SETTLING`). Trước đó là `null` — **không phải mảng
rỗng**, để bên nhận không nhầm "đã lộ, mà rỗng". Server quyết định điều này ở **đúng một
chỗ** (`BaCayModule.BuildSnapshot`, biến `daLoBai`); rải điều kiện ra từng trường là mở
đường cho lần sau sửa sót một chỗ — mà sót ở đây thì lộ bài cả bàn và không ai thấy cho
tới khi có người nhìn vào gói tin.

⚠️ Thiếu `flipped` thì người **nối lại giữa pha nắn bài** thấy cả bàn úp sạch, kể cả những
người đã lật xong từ lâu; thiếu `hand` thì nối lại giữa pha **so bài** không thấy bài ai.
Cả hai đều là hỏng-im-lặng: không lỗi, chỉ là màn hình sai.

### 5.4b Tiền chỉ đi ĐÚNG MỘT LẦN mỗi người mỗi ván

Tiền sàn **KHÔNG bị trừ ở đầu ván**. Toàn bộ dòng tiền xảy ra ở pha chia tiền, mỗi người
đúng một lượt gọi ví với con số RÒNG.

Vì sao không thu trước rồi hoàn: đó chính là cái bẫy của hệ cũ. Nó khoá tiền ở pha đầu, và
khi khoá hỏng thì khoản đã trừ không bao giờ được hoàn — đo thật trên DB live là **2.215 phiên
Gà/Biên khoá tiền thất bại**, cộng 530 phiên với **3.264.600 xu kẹt vĩnh viễn**.

Hệ quả sạch sẽ: **ván huỷ giữa chừng không tốn một lượt gọi ví nào**, vì tiền chưa bao giờ rời ví.
Một mình trong bàn, hoà tới hết trần rút thêm, người cuối cùng rớt mạng — đều không sinh giao dịch.

**Điều kiện vào từng ván: số dư ≥ 3 × tiền sàn.** Đây là trường hợp xấu nhất khi có người ăn
J♥Q♥K♥; cho vào ván khi chưa đủ khả năng trả là tự tạo một khoản nợ không đòi được.
Thiếu thì ngồi xem, và không mất gì.

**Thứ tự ghi sổ là bất biến:** trừ hết người thua trước, rồi cộng cho người thắng **đúng số
thật sự thu được**. Một chân trừ hỏng chỉ làm người thắng nhận ít đi — không bao giờ sinh tiền.

---

## 6. Mã lỗi (`e`)

| `e` | Nghĩa |
|---|---|
| 0 | Thành công |
| −1 | Sai định dạng bản tin |
| −2 | Chưa đăng nhập / token hết hạn |
| −3 | Không ở trong bàn |
| −4 | Không đúng lượt / sai pha |
| −5 | Hành động không hợp lệ lúc này |
| −6 | Bàn đầy |
| −7 | Bàn chưa mở (xem `EnableMaxStar`) |
| −520 | **Không đủ số dư** — giữ nguyên số của SP tầng tiền |
| −98 | **Không rõ kết quả** — lệnh tiền hỏng giữa chừng, xem bên dưới |
| −99 | Lỗi server |

Lỗi **luôn** đi kèm `i` của lệnh gây ra nó. Client bắt buộc mở lại nút và hiện thông báo —
không bao giờ để nút chết im lặng.

### −98 khác −99 thế nào, và vì sao phải tách

| | Nghĩa | Client phải làm gì |
|---|---|---|
| **−99** | Chắc chắn **không** có gì xảy ra | Gửi lại được (cùng `x`) |
| **−98** | **Có thể đã xảy ra rồi** — ví có thể đã chuyển tiền | **CẤM tự động gửi lại.** Xin `RESYNC` rồi vẽ lại theo ảnh chụp |

Gộp hai thứ này vào một mã là mời client tự trừ tiền mình lần thứ hai. Trường hợp sinh ra
−98 thực tế nhất không phải "server sập" mà là **timeout sau khi stored procedure đã commit**:
tiền đã đi, chỉ có câu trả lời là không về kịp.

Server **không bao giờ nhả khoá `x`** khi lệnh tiền ném lỗi — nó chốt khoá đó lại bằng đúng
−98. Người chơi bấm lại nút là một hành động MỚI với khoá `x` MỚI; đó mới là thứ được phép
chạy lần nữa.

---

## 7. Chống trùng lệnh (idempotency) — ĐỌC KỸ

> 🔴 **Ràng buộc thứ tự quan trọng nhất của cả dự án:**
> phải có chống trùng **TRƯỚC** khi bật hàng đợi/gửi lại.

Hệ cũ đang "an toàn nhờ hỏng": `Hub.send` **vứt gói** khi mất mạng, nên không bao giờ gửi lại,
nên không bao giờ trừ tiền hai lần. Thêm hàng đợi mà chưa có chốt này = **biến lỗi mạng thành
lỗi tiền**.

**Luật:**

1. Mọi lệnh đụng tiền (đánh dấu 💰 ở §5) **bắt buộc** mang `x` = GUID do client sinh.
2. Server lưu `x` → kết quả trong **60 giây**.
3. Gặp `x` đã thấy: **trả lại kết quả cũ**, tuyệt đối không thực thi lại.
4. Client gửi lại cùng một lệnh thì **giữ nguyên `x`** (đổi `x` = lệnh mới = trừ tiền lần nữa).

Sunwin dám `resendCount` tới 100 lần chính vì họ có chốt tương đương (`commandId` UUID).

---

## 8. Bốn lỗi của hệ cũ mà giao thức này phải chặn

Đều đã mở tệp xác minh:

| # | Lỗi cũ | Giao thức mới chặn bằng |
|---|---|---|
| 1 | `Hub.send` vứt gói im lặng khi mất mạng (`Hub.js:586`, không có nhánh `else`) | Hàng đợi + `x` chống trùng (§7) |
| 2 | 14 view chỉ đọc `response.M[0]`, vứt phần còn lại của khung SignalR gộp | **Một bản tin = một khung.** Không gộp, không mảng lồng |
| 3 | Reconnect không khôi phục bàn (4 hub override `OnReconnected()` rỗng, `BaCayHub` không có) | `RESYNC` (c=6) + `SNAPSHOT` (c=106) là hợp đồng bắt buộc |
| 4 | `data.I` được gán nhưng **không nơi nào khớp lại với phản hồi** | `i` bắt buộc vọng lại; client giữ `Map<i, {cmd, ts}>`, quá 5 s thì mở nút + báo |

---

## 9. KHÔNG bắt chước

- **Mã hoá XOR của Sunwin.** Khoá 4 byte suy trọn được từ `sId` mà chính server phát công khai.
  Đó không phải bảo mật. Bảo mật thật nằm ở **server không tin client** (§10).
- **12 ngăn xếp mạng của Sunwin.** Đó là vết sẹo gom game từ nhiều nhà cung cấp, không phải
  thiết kế. Ta dùng **một** ngăn xếp.
- **Cấu hình điều khiển client đặt trên GitHub/Pastebin công khai.**
- **Nén tên khoá vội.** Chỉ được 26–36%; làm delta (98%) trước đã.

---

## 10. Bất biến bảo mật

1. **Server không bao giờ tin client.** Mọi mức cược, mọi lượt, mọi quyền đều kiểm lại phía server.
2. **Bài của người khác luôn úp** cho tới `SHOWDOWN`. Không bao giờ gửi lá bài mà người nhận
   chưa có quyền thấy — kể cả khi client "hứa" sẽ không hiển thị.
3. **Tiền chỉ đổi qua SP của tầng tiền.** Không có đường tắt.
4. Token kiểm ở `LOGIN`; hết hạn giữa chừng thì `KICK` (t=9), không để trôi.

---

## 11. Bốn câu đã chốt (2026-09-11)

Chủ hệ thống giao quyết: **"đã làm thì cứ đi y theo Go88"**. Đã mở code Go88 đối chiếu rồi chốt:

| # | Câu hỏi | Chốt | Căn cứ |
|---|---|---|---|
| 1 | Danh sách bàn hay chỉ chơi-ngay? | **CÓ danh sách bàn** (`rid`) + **giữ cả** `QUICK_JOIN` | Go88 có `joinRoom(rid)` và `bookRoom(rid)`; `rid=-1` là trường hợp đặc biệt (`TableCellRoomBinhThuong.js:102-116`) |
| 2 | Sảnh hiện số người? | **CÓ** — `seats/maxSeat` + thanh đầy bàn | `processBar.progress = e.uC / e.Mu`, nhãn `"uC/Mu"` (`:78-82`) |
| 3 | Ba Cây Gà (61) / Biên (62) | **Thành CHẾ ĐỘ của 51**, không phải game riêng | Go88 không có biến thể này. Hai cái đang chiếm **43% lượt ghi DB với rake 0%** ⇒ chi phí thuần. Gộp thành `mode` trong `d` của `JOIN_ROOM`. |
| 4 | Chat/emote bản 1? | **CÓ — đã làm** | Go88 có `CHAT=1711`, `CHAT_WITH_PARAM=1712`, `SUBSCRIBE_CHAT=1705`; xem §5.3 |

Thứ **thêm** so với bản 1.0 nhờ đọc Go88, hệ cũ của ta chưa hề có:

- **Bàn riêng có mật khẩu** (`locked` / `pwd`)
- **Khoảng buy-in theo bàn** (`minBuyIn` / `maxBuyIn`) — tách khỏi mức cược
- **Đặt chỗ trước** (`bookRoom`) — giữ ghế trước khi vào
- **Trạng thái bàn** `WAITING | PLAYING | FULL` để sảnh vẽ đúng

## 12. Bot & sảnh — ràng buộc bắt buộc

Hệ cũ để bot đánh nhau 24/7: đo được **4.482 ván/6 giờ mà chỉ 11 ván có người thật (0,25%)**,
đốt **8–12,2 triệu đồng vốn bot mỗi ngày**, ~1 triệu lượt ghi DB/ngày, 109–127 MB log/ngày.
Cơ chế đốt: `SP_GameRoomsAll_Finish` trả người thắng `profit × 0,96`, còn **4% rake không được
cộng lại cho ai** ⇒ tiền bốc hơi khỏi ví bot.

**Luật cho hệ mới:**

1. **Bàn không có người thật thì KHÔNG chạy ván.** Không chia bài, không tính tiền, không ghi DB.
2. **Bot vẫn ngồi trên ghế** để `seats` ngoài sảnh không tụt về 0 — đó là toàn bộ mục đích
   của bot khi vắng khách.
3. **Người thật vào bàn ngủ đông ⇒ ván chạy trong ≤2 giây.** Đường đánh thức không được
   phụ thuộc sĩ số (bẫy cũ: `AllowStartGame()` đòi `CountPlayer == 2` **bằng đúng 2**).
4. **Bot ngồi bàn ngủ đông KHÔNG bị quét vì idle.** Bẫy cũ: `ConfigTimeout.MaxIdle = 75s` áp cho
   mọi người chơi kể cả bot, và `CheckBotInValid()` duyệt **toàn cục** — một bàn chạy xong một ván
   là quét sạch bot ngủ ở **mọi bàn khác**.
5. `seats` **phải bằng số thực thể đang ngồi**. Cấm bịa — xem §5.2.

## 13. Hai câu cuối — đã chốt

Chủ hệ thống: *"thiết kế như Go88, chỗ nào tối ưu được hơn thì cứ tối ưu, miễn mượt và ổn định"*.

### 13.1 Số ghế — **server đẩy theo từng bàn**, mặc định Ba Cây = 7

Hệ cũ hardcode trong `GameConfig.GetDefaultMaxPlayer()` (Ba Cây = 7). Go88 làm tốt hơn:
`maxUserInRoom = e.Mu` — **giá trị của từng bàn, server gửi xuống**. Lấy cách của Go88, giữ con
số 7 của ta (client hiện có đúng 7 ô nên không phải dựng lại UI).

⇒ `maxSeat` nằm trong lược đồ `Room` (§5.2) và trong ảnh chụp lúc vào bàn. **Client không được
hardcode số ghế** — đọc từ server.

### 13.2 Buy-in — **là ĐIỀU KIỆN VÀO BÀN, không phải ví bàn**

Đây là chỗ dễ thiết kế thừa. Đã mở Go88 đối chiếu: họ **không** chuyển tiền lên bàn cho Ba Cây,
chỉ **chặn cửa vào** — `gold < data.mM` ⇒ *"Bạn không đủ tiền vào phòng!"*
(`TableCellRoomBinhThuong.js:96-99`).

**Chốt bản 1:**

- `minBuyIn` / `maxBuyIn` trong `Room` = **ngưỡng số dư ví** để được ngồi, hiển thị ngoài sảnh.
- Ván vẫn settle thẳng từ **ví chính**, đúng như hệ cũ và đúng như Go88 làm với Ba Cây.
- **KHÔNG** dựng ví bàn / chip stack ở bản 1.

**Vì sao không làm ví bàn ngay:** nó là **một tầng sổ sách mới** (ví chính → ví bàn → ví chính),
kéo theo nguy cơ tiền mắc kẹt trên bàn khi server chết giữa chừng, và phải mở rộng đối soát
`led.*`. Ba Cây settle trọn mỗi ván nên **không cần** chip tồn giữa các ván.

**Khi nào mới cần:** Poker và Liêng — chip tồn qua nhiều ván nên bắt buộc có ví bàn.
Vì vậy `IWallet` của khung **phải khai sẵn khái niệm ví-phạm-vi-bàn ngay từ đầu**, bản 1 cài
kiểu xuyên suốt (pass-through về ví chính). Thiết kế interface trước, cài đặt sau — đổi interface
mới là phần đắt.

## 14. Chưa chốt

> ⚠️ Mục này từng ghi *"trống — mọi câu đã quyết"*. Điều đó **không đúng**, và một tài liệu
> nói dối về chỗ nó chưa biết còn nguy hiểm hơn tài liệu thiếu. Danh sách thật:

| Câu | Trạng thái |
|---|---|
| Gà / Biên / chuông | **ĐÃ BỎ** — theo Go88, xem §5.4 |
| Phế Gà/Biên | không còn câu hỏi |
| Thưởng J♥Q♥K♥ lấy tiền từ đâu | **CHỐT: từ người thua**, không phải nhà cái |
| Hoà tới hết trần rút thêm | **CHỐT: bỏ ván**, không chọn bừa người thắng |
| Số ghế | **9** theo Go88 (cũ 7) |

### 14.1 Sổ ghi ván nguyên tử — ĐÃ GIẢI QUYẾT BẰNG CÁCH KHÁC

Mục này từng ghi rằng Gà/Biên là nghiệp vụ nhiều chân nên bắt buộc phải có một đơn vị ghi sổ
nguyên tử trước khi cắm chúng vào.

Bỏ Gà/Biên đã xoá luôn bài toán đó, và mô hình **tiền chỉ đi một lần** (§5.4b) còn mạnh hơn cả
giải pháp định làm: mỗi người đúng một lượt gọi ví mỗi ván, nên không còn khái niệm "một nửa số
chân đã ghi". Thứ tự trừ-trước-cộng-sau lo nốt phần còn lại.

## 15. Nhật ký thay đổi

| Bản | Ngày | Thay đổi |
|---|---|---|
| 1.0 | 2026-09-11 | Bản đầu. Khung 2 tầng SmartFox; delta; chống trùng lệnh; bảng lệnh Ba Cây. |
| 1.1 | 2026-09-11 | Chốt 4 câu theo Go88: có danh sách bàn + hiện số người; Gà/Biên thành chế độ của 51; chat bản 1. Thêm §5.2 sảnh, §12 ràng buộc bot. |
| 1.2 | 2026-09-11 | Chốt ghế do server đẩy theo bàn (mặc định 7); buy-in là ĐIỀU KIỆN VÀO BÀN không phải ví bàn — nhưng IWallet khai sẵn ví-phạm-vi-bàn cho Poker/Liêng sau này. |
