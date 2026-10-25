# Hợp đồng giao thức — SÂM LỐC (Go88 `gid = 2`)

> Trạng thái: **trinh sát xong, chưa code.** Lập 2026-09-24 từ bắt gói live + đọc mã client,
> đã qua một vòng **soát đối kháng 8 agent** (40 khẳng định giữ, 42 bị bác, 9 treo).
>
> 🔴 Quy ước đọc tài liệu này: mỗi mục gắn nhãn
> **[ĐO]** = đo được trên dây thật · **[MÃ]** = đọc từ mã client · **[SUY]** = suy luận, chưa kiểm ·
> **[TRỐNG]** = chưa có dữ liệu, phải hỏi chủ dự án hoặc bắt thêm.
> Không được nâng cấp nhãn khi chép sang chỗ khác.

## 0. Nguồn dữ liệu

| Nguồn | Đường dẫn |
|---|---|
| Bắt gói 2026-09-24 (ván 1, 2, 3) | `C:\Go88Capture\captures\samloc-live-20260924-062525.jsonl` |
| Bắt gói 2026-09-23 (ván cũ) — **lẫn trong tệp TLMN**, dòng 4331–4452 | `C:\Go88Capture\captures\tlmn-vaban-20260923-204031.jsonl` |
| Mã client Sâm Lốc | `C:\ClientCaoRua\assets\samloc\scripts\` |
| Khung chung game bài | `C:\ClientCaoRua\assets\cardroom\scripts\` |

⚠️ Trường `du_lieu` trong tệp ghi là **chuỗi** chứa mảng JSON ⇒ phải `json.loads` **hai lần**.
`grep '"cmd": 701'` **không khớp** vì dấu nháy đã escape (`\"cmd\": 701`).

## 1. Không gian số

| | |
|---|---|
| `GidGiaoThuc` (trên dây) | **2** — `GameDefine.js:32` `t.SAM = 2`, `MessageCardGameHandler.js:94`; khớp `vgcg_2` trong `configLobby` |
| `GameId` (sổ sách) | **chưa cấp** — lấy số tiếp theo dải 200+ theo quy tắc ở `Protocol.cs:117-122`; hiện cao nhất là `TienLenGo88 = 210` |
| Tên miền bundle client | `samloc` |

Trước khi code: khai `led.GameSource` (GameClass = 1) và khai DB tiền ở `SqlWallet.DbOf`.

## 2. Mã lá bài — [ĐO] giống hệt TLMN

`ordinal = (rank − 1) × 4 + suit`, `suit` 0 bích · 1 chuồn · 2 rô · 3 cơ; `rank` 1 = A, 2 = quân 2, 3..13 = K.
⇒ quân 2 là ordinal **4,5,6,7**. Đã giải mã 4 bộ bài chia, khớp 100%.

**10 lá mỗi người**, 2–5 người (`Mu` = 2 hoặc 5).

## 3. Bộ lệnh — [ĐO] toàn bộ đã thấy trên dây

| Lệnh | Ý nghĩa | Hướng | Đã bắt được? |
|---|---|---|---|
| `700` | Chia bài | S→C | ✅ 4 lần |
| `701` | Kết ván | S→C | ✅ 4 lần |
| `702` | Huỷ báo sâm (thông báo cho cả bàn) | S→C | ✅ 4 lần |
| `703` | Chuyển lượt | S→C | ✅ 33 khung |
| `704` | Báo sâm / huỷ báo | **C→S** | ✅ 2 lần (`ib:true` và `ib:false`) |
| `705` | Đánh bài | C→S | ✅ 9 lần |
| `706` | Bỏ lượt | C→S | ✅ 6 lần |
| `707` | Đổi chủ bàn | S→C | ❌ — và **client không có `case 707`**, đừng trông vào |

Lệnh khung chung giữ nguyên: `5` sẵn sàng · `200` vào/rời · `202` ảnh chụp bàn · `205` tiền ·
`300` danh sách bàn · `317` ký quỹ · `1` lỗi (**nhưng xem §7.1**).

### 3.1 🔴 Đích gói C→S KHÔNG phải hằng số `-1` — [MÃ]

Bản ghi luôn thấy `[5, "Simms", -1, {...}]`, nhưng đó là **số do server quyết**, không phải hằng số:
`SamLocRemakeRequestHandler.js` gửi tới `GamePlayManager.roomID`, mà
`MainGameViewModel.js:269` gán `roomID = message[3]` của **gói ACK vào bàn**.
Go88 trả `[3, true, 0, -1, null]` nên phần tử `[3]` = −1.

⇒ Backend trả gì ở ACK`[3]` thì client sẽ gửi lại đúng cái đó. **Phải nhất quán**; server đòi
cứng `-1` trong khi ACK trả rid thật là chết im lặng.

## 4. Vòng đời một ván — [ĐO]

```
[3,"Simms",<rid>,"<mật khẩu>"]        C→S  vào bàn
   → [3, true, 0, <roomID>, null]     S→C  ACK — phần tử [3] là roomID client sẽ dùng về sau
202  ảnh chụp bàn                     S→C
5    sẵn sàng                         C→S  ⚠ client Go88 gửi HAI LẦN cùng một mili-giây, 4/4 lần
700  chia bài (10 lá)                 S→C  ─┐
   ⋯ cửa sổ báo sâm ⋯                        │ ≥ 1,0 s, xem §7.2
704 {ib:true|false}                   C→S   │ tuỳ chọn
702 {uid, dn}                         S→C   │ báo cho cả bàn khi có người huỷ báo
703 {tP:{uid,dn,ib?}}                 S→C  ─┘ ĐÓNG vòng báo sâm, mở lượt đầu — KHÔNG có fP
705 {cs:[...]} / 706 {}               C→S  đánh / bỏ lượt
703 {fP:{uid,dn,pS,dCs}, tP:{uid,dn}} S→C  lặp
701  kết ván                          S→C
205  cập nhật tiền                    S→C
```

### 4.1 🔴 Cửa sổ báo sâm: `tfbs` là **TRẦN**, không phải thời lượng — [ĐO]

`tfbs = 10000` ở 6/6 gói `202`. Nhưng server **đóng vòng ngay khi người cuối đã trả lời**:

| Ván | Có ai bấm 704? | 700 → 703 |
|---|---|---|
| cũ | không | **10,00 s** |
| 1 | không | **10,00 s** |
| 2 | có (`ib:true`) | **4,86 s** (703 đến sau 704 đúng 85 ms) |
| 3 | có (`ib:false`) | **3,32 s** (703 đến sau 704 đúng 182 ms) |

Code "luôn chờ đủ 10 s" là **sai nhịp** so với Go88 ở mọi ván có người bấm.

### 4.2 Hạn một lượt = **20,000 s** đúng từng mili — [ĐO] 3 lần

`tft` **không bao giờ** có trong `202` của Sâm Lốc (202 của TLMN thì có `tft=20000`) ⇒ client dùng
mặc định 20 s. Hết giờ **server tự hành động**:
- đang **dẫn** vòng → tự đánh **lá thấp nhất**
- đang **theo** → tự **bỏ lượt**

Client **không có** callback hết giờ (`PlayerView.startCountDown` chỉ chạy hoạt ảnh)
⇒ toàn bộ phanh thời gian là việc của backend.

## 5. Hình dạng từng gói

### `700` chia bài — [ĐO]
```json
{"cs":[10 ordinal của NGƯỜI NHẬN], "ps":[{"uid","m"}], "lpi":["uid",…], "cmd":700}
```
- `ps[]` **chỉ** `{uid, m}` — 🔴 không được kèm `cs` của người khác.
- 🔴 **Không có ô nào nói ai đi đầu.** Lượt đầu chỉ đến bằng gói `703` đóng vòng.

### `703` — HAI dạng, đừng lẫn — [ĐO]
**Dạng A — mở lượt đầu:** `{"cmd":703, "tP":{"uid","dn","ib"?}}` — 🔴 **không có `fP`**.
`ib:true` ⇒ người này đã báo sâm.

**Dạng B — vừa đi:** `{"cmd":703, "fP":{"uid","dn","pS","dCs"}, "tP":{"uid","dn"}}`
- `pS` = 1 đánh · 2 bỏ lượt
- 🔴 **Bỏ lượt VẪN mang `dCs`** — là nước đánh **CŨ** của chính người đó. Phải bắt chước y hệt.
- 🔴 `tP` có mặt **33/33** và **không bao giờ mang `pS`**. Nhưng client vẫn chạy
  `o.state = e.tP.pS` (`SamLocRemakeController.js:672, 735`) ⇒ bê nguyên thì **đừng gửi** `tP.pS`.
- `fP.dn` trên dây thật có khi bằng chính uid (`"1_649788707"`). Client không đọc. Kệ.

### `701` kết ván — [ĐO]
```json
{"cmd":701,
 "fP":{"uid","dn","cs":[…],"dCs":[nước cuối],"lt","mX","m"},
 "ps":[{"uid","dn","cs":[bài còn],"lt","mX","m","wcr"?}]}
```
- 🔴 **`fP` = NGƯỜI THẮNG, KHÔNG phải "người về nhất".** Ở ván báo-sâm-bị-chặn, `fP.cs`
  chứa **9 lá** — người thắng vẫn đầy bài trên tay. Code theo "fP nghĩa là hết bài" sẽ vỡ.
- 🔴 **Nước kết thúc ván KHÔNG đi bằng `703`** — nó chỉ nằm ở `fP.dCs`.
- 🔴 Ô là **`lt` chữ thường** (TLMN là `lT` chữ HOA). Sai một chữ = mất hiệu ứng, không báo lỗi.
- **Không có `wI`** — Sâm Lốc không xếp hạng.
- `ps` phải là mảng (dù rỗng) — client lặp không kiểm.

### `704` / `702` — [ĐO]
- Báo sâm: `[5,"Simms",<roomID>,{"cmd":704,"ib":true}]`
- **Huỷ báo: cùng `704` với `ib:false`** — 🔴 KHÔNG phải `702`. `702` chỉ là gói S→C.
- `702` S→C: `{"cmd":702, "uid", "dn"}`, phát cho **cả bàn**.

### `202` ảnh chụp bàn — [ĐO]
Thêm so với TLMN: mỗi `ps[i]` có **`ib`** (đã báo sâm) và **`icbs`** (đã chốt xong quyết định),
bàn có **`tfbs`**. Đo được: `gS=1` 6/6 · `tfbs=10000` 6/6 · `tfeg=2000` 6/6 · `ldc=[]` 6/6.

⚠️ Cùng một trường ký quỹ có **ba cách viết** tuỳ gói: `guaranteedGold` (202) ·
`guaranteed_gold` (317) · `guarranteed_gold` (cmd 100 socket MiniGame — sai chính tả, giữ nguyên).

## 6. Luật tiền — 🔴 PHẦN CHƯA CHỐT, ĐỌC KỸ

### 6.1 Bốn mẫu quyết toán có thật — [ĐO]

| Ván | `b` | Lá còn | Quân 2 | `mX` thua | `lt` |
|---|---|---|---|---|---|
| cũ | **100** | 9 | **1 (2♣ đen)** | −1.800 | 0 |
| 1 | **500** | 2 | 0 | −1.000 | 0 |
| 3 | **1000** | 6 | 0 | −6.000 | 0 |
| 2 | **1000** | 9 | 0 | −20.000 | **1** (báo sâm bị chặn) |

Đối soát số dư khớp đến từng đồng ở cả 4 mẫu.

### 6.2 Đã chắc

- **Phế nhà cái = 2%**, thu **chỉ trên bên THẮNG** — 4/4 mẫu (1800→1764 · 1000→980 ·
  20000→19600 · 6000→5880). Người thua luôn trả số chẵn. Dùng `Math.Floor` như `TienLenQuyetToan`.
- **Báo sâm bị chặn = 20 × b.** Và 🔴 **người chặn ăn đủ 98% dù còn 9 lá trên tay**
  ⇒ ở nhánh này, bài thừa của bên thắng **không bị tính tiền gì cả**.

### 6.3 🔴 CHƯA CHỐT: hệ số mỗi lá — `n` và `b` LẪN NHAU HOÀN TOÀN

Ba ván sạch có **ba mức cược khác nhau**, nên không tách được `n` khỏi `b`.
Một công thức **không có bất kỳ luật quân 2 nào** khớp 3/3:

> `phạt = n × g(b)` với `g(100) = 2`, `g(500) = 1`, `g(1000) = 1`

Và có bằng chứng **độc lập** rằng bậc `b=100` thật sự khác: `mM` = 10×b ở 26/28 phòng nhưng
**5×b ở đúng bậc 100** (rid 65, 66) — mà ván 18× duy nhất lại nằm đúng bậc đó.

⇒ **Giả thuyết "giữ quân 2 thì nhân đôi" có thể hoàn toàn sai.** Brute-force cho 10 nghiệm khớp
cả 3 ván thường, gom thành 3 lớp hành vi; ở tình huống "còn 3 lá + 1 quân 2 đen" chúng trả
**12× / 6× / 3×** cược. Chọn sai lớp là **sai đường tiền gấp 4 lần**.

Ván cũ có **ít nhất sáu** biến gây nhiễu cùng lúc: (i) 1 quân 2 đen · (ii) n=9 · (iii) không ăn
vòng nào · (iv) bị đánh hộ vì hết giờ · (v) **là ván duy nhất ở bàn b=100** · (vi) người thắng về
bằng bộ nhiều lá (sảnh) thay vì lá lẻ.
Chỉ (iv) đã bị giết — ván 1 cũng bị bỏ lượt hộ mà không bị nhân đôi.

### 6.4 Ba phép đo RẺ giải hết treo

| # | Phép đo | Giá | Giải được gì |
|---|---|---|---|
| 1 | Ngồi **rid 65** (b=100, **Mu=5**) rồi **rid 66** (b=100, **Mu=2**), đọc `317 guaranteed_gold` | **miễn phí** (chỉ ngồi rồi đứng) | Ký quỹ có phụ thuộc `Mu` không. Cả 4 lần đo cũ đều ở Mu=2 nên "45 × b" có thể chỉ là 45 **của bàn 2 người**. 🔴 ĐỪNG dùng rid 75 — nó đổi cả `b` lẫn `Mu` |
| 2 | Thua ở **bàn 100** với `n ≠ 9`, **không** giữ quân 2 | vài trăm | Tách `n` khỏi `b` |
| 3 | Thua ở **bàn 100** khi **còn giữ quân 2**, `n ≠ 9` | vài trăm | Quân 2 có thật sự phạt không, và theo lớp nào |

### 6.5 Ký quỹ — [ĐO] nhưng còn treo một biến

`guaranteed_gold` = **45 × b**, chặn trần ở số dư: b=100 → 4.500 · b=500 → 22.500 ·
b=1000 → **toàn bộ ví** (vì 45.000 > số dư).
🔴 Cả 4 lần đo đều ở bàn **Mu=2** ⇒ xem phép đo #1 ở trên.
Đã grep `guaranteed*` toàn bộ client Go88: **0 kết quả** ⇒ hoàn toàn là cơ chế server.

### 6.6 [TRỐNG] — chưa có một byte dữ liệu nào

`lt=2` CÓNG · `lt=3` ĐỀN · `lt=4` THỐI · `lt=5` ĂN SÂM (báo sâm **thành công**) ·
`wcr` 1..6 (tới trắng: Đồng Hoa · Tứ Quý 2 · Ba Xám · Năm Đôi · Sảnh Rồng · Sảnh Rồng Đồng Hoa) ·
ô `rfu` (hoàn tiền) · `sm` · `fP.puid` · `fP.lm` · **toàn bộ hình dạng gói ở bàn ≥ 3 người**.

Đo được một điều phủ định hữu ích: **giữ quân 2 KHÔNG bị chấm thối** (ván cũ `lt=0` dù còn 2♣).

## 7. 🔴 Bốn chỗ backend sẽ hỏng IM LẶNG — [MÃ]

### 7.1 Mọi thông báo lỗi trong bàn bị nuốt sạch
`SamLocRemakeController.js:434` để `case ERROR_MESSAGE: break;` (TLMN cùng chỗ gọi
`handleErrorMessage`), và `SamLocRemakeScene.js:75` ghi đè `onErrorMessage` thành **hàm rỗng**.
`handleErrorMessage` có định nghĩa ở `:427-431` nhưng **không ai gọi**.
⇒ Backend từ chối nước đi → người chơi **không thấy gì**, tưởng lag, bấm lại, rồi hết giờ bị đánh hộ.
**Hoặc vá client 1 dòng, hoặc backend tuyệt đối không dựa vào `cmd 1` để nói chuyện trong bàn.**

### 7.2 Gói `703` mở vòng phải đến SAU `700` ít nhất **1,0 s**
`_dealCardCallBack` chạy bằng `scheduleOnce(…, 1.0s)` (`:643-645`), **bật lại** hai nút báo sâm và
**tắt** nút Đánh/Bỏ lượt (`:1247-1252`). Hai nút chỉ bị tắt ở nhánh **không-fP** (`:720-722`).
Mở vòng sớm hơn 1,0 s ⇒ người chơi **mất luôn nút Đánh**. Go88 thật luôn cách 3,3–10,0 s.

### 7.3 Vào lại bàn giữa ván
Gói `202` với `gS=3` sẽ **bật lại** hai nút báo sâm nếu thiếu `ib`/`icbs`.
⇒ Backend **bắt buộc** đặt `icbs:true` (hoặc `ib:true`) cho người đã qua vòng báo sâm.

### 7.4 `fP.pS` thiếu = người chơi mù hoàn toàn
`changeTurn` (`:672-674`) dùng chính `s.state = e.fP.pS` làm điều kiện rẽ nhánh — thiếu thì
không vào nhánh nào: bài không lên bàn, không bong bóng "Bỏ lượt", nhưng lượt **vẫn** chuyển.
Ngược lại `pS=1` mà thiếu `dCs` thì **TypeError** ngay (`:676` đọc `e.fP.dCs.length`).

### 7.5 Thứ tự lá trong `dCs`
`dCs` của chính người chơi phải **trùng thứ tự** với `cs` họ gửi lên trong `705`
(`getListCardObject` khớp theo `serverCode`, lá lạ bị **bỏ qua im lặng** ⇒ lệch bàn tay).

### 7.6 Client tự hành động — backend phải biết để không xung đột
- **Tự rời bàn sau 3 ván không thao tác** (`handlePendingPlayers:1296-1302` → `sendLeaveRoom()`).
- **Tự gửi `cmd 5`** khi là chủ bàn hoặc bật `autoReady`; gọi ở **hai chỗ** (`:303` và `:1320`)
  ⇒ gửi **trùng**, bản ghi thấy đi thành cặp 4/4 lần. Backend phải chịu được `cmd 5` lặp.

## 8. Luật đánh — [MÃ], đã chạy chính mã client để kiểm

🔴 Khác TLMN ở ba trục, **không phải TLMN đổi hằng số**:

1. **Chất KHÔNG BAO GIỜ quyết định.** Cùng bậc khác chất **không ăn nhau** ở mọi loại bài.
   Nhánh so chất (`GetCardsHeigherHelper.js:129, 155, 204, 241`) là **mã chết**.
   ⇒ `TienLenLuat.Khoa()` (bậc×4 + chất) **không còn** là khoá so bài, chỉ dùng để sắp xếp.
2. **Sảnh dùng thang khác: quân 2 ở ĐÁY, A đứng hai đầu.** `isStraight_Sam`
   (`SamLocRemakeCardsTypeHelper.js:37-46`) thử **hai** bảng quy đổi:
   `2→2, A→14` và `2→2, A→1`. Kết quả: `A-2-3` ✓ · `2-3-4` ✓ · `2-3-4-5-6` ✓ · `J-Q-K-A` ✓ ·
   `K-A-2` ✗ (không vòng). So sảnh theo **lá thấp nhất sau quy đổi**, cùng độ dài bắt buộc.
3. **Ván kết thúc NGAY khi một người hết bài** — không có thứ hạng nhất/nhì/ba/bét.
   Bằng chứng phủ định: grep `getNextRankIndex|checkAndShowEffectRank|\.wI\b` trong
   `SamLocRemakeController.js` → **0 kết quả** (TLMN có đủ).

### 8.1 Bảng chặt — client chặn cứng những nước này
| Trên bàn | Chặt được bằng |
|---|---|
| lá lẻ | **chỉ** lá bậc cao hơn (chất vô nghĩa) |
| heo lẻ | **chỉ tứ quý** (3 đôi thông và 4 đôi thông **không** chặt được) |
| **đôi heo** | **KHÔNG GÌ CẢ** — toàn bộ bài bị bôi đen, nút Đánh tự ẩn |
| tứ quý | tứ quý cao hơn → 4 đôi thông |
| 3 đôi thông | 3 đôi thông cao hơn → 4 đôi thông → tứ quý |
| 4 đôi thông | **chỉ** 4 đôi thông cao hơn |

🟡 Lỗi client đáng ghi nhận: `h(t)` truyền `{n:3, s:1}` **chữ thường** trong khi
`getHigherFourPairs` đọc `t.N`/`t.S` ⇒ **bất kỳ 4 đôi thông nào cũng chặt được tứ quý**.

🔴 Muốn luật nhà khác mấy chỗ này thì **phải vá client** — người chơi bấm sẽ bị client
chặn **trước khi** gói kịp lên dây.

### 8.2 [TRỐNG] Ai đi đầu khi không ai báo sâm
Hai giả thuyết chưa tách: **lá thấp nhất** hay **ghế `sit=1`**.
Người **báo sâm** thì chắc chắn được đi đầu — [ĐO], `tP.ib=true`.

## 9. Lưới bàn — [ĐO]

**28 phòng cố định, `rid` 65–92, 14 mức cược, mỗi mức đúng 2 phòng (5 ghế + 2 ghế).**
Mức: 100 · 500 · 1.000 · 2.000 · 5.000 · 10.000 · 20.000 · 50.000 · 100.000 · 200.000 ·
500.000 · 1tr · 2tr · 5tr.
`mM` = **10 × b**, 🔴 **riêng bậc 100 thì `mM` = 500 (5 × b)**.
`mMBI` = `MMBI` = **0** (không buy-in) — nhưng **vẫn phải gửi hai ô này với giá trị 0**, vì thiếu ô
thì client so với `undefined` nên chốt chặn luôn cho qua (xem `SimmsDto.cs:98-108`).

Hỏi danh sách: `[6,"Simms","channelPlugin",{"cmd":300,"aid":1,"gid":2}]` → `[5,{"rs":[…],"cmd":300}]`.
Lệnh này chạy ở **sảnh**, **không cần tiền**.

Bảng phòng của backend hiện **là mã C# cứng**, mỗi game một hàm `BanSanhMacDinh()` — không nằm
trong DB, không nằm trong `appsettings`.

### 9.1 🔴 `rid` là LOẠI bàn, KHÔNG phải một cái bàn
`uC` **thường xuyên lớn hơn** `Mu`: `Sam#13` (rid 78, **Mu=2**) báo **uC=116**;
Mậu Binh rid 57 (Mu=4) báo uC=217; tổng 42 phòng có `uC > Mu`.
⇒ Một dòng sảnh Go88 là một **bể** theo mức cược, server tự xếp người thành nhiều bàn song song.

Backend hiện theo mô hình **1 rid = 1 bàn** (`SimmsHub.MoTaBan` đặt `UC = t.SeatedCount`)
⇒ bê nguyên 28 phòng thì **cả game Sâm Lốc chỉ chứa nổi 98 người cùng lúc**
(14×5 + 14×2), và bàn 2 ghế của một mức chỉ phục vụ được đúng một cặp.
**Đây là quyết định kiến trúc phải chốt trước khi code**, không phải chi tiết.

### 9.2 Bonus — đã bắt được luôn danh sách phòng của 6 game khác
`gid` **1** (Đếm Lá) · **4** (Mậu Binh) · **6** (Poker) · **7** (Xì Tố) · **8** (Phỏm) · **18** (Cát Tê).
Tức 4/5 game còn thiếu backend đã có sẵn cấu hình bàn, khỏi phải bắt lại.
`cmd 315` (BOOK_ROOM) **chỉ** xuất hiện ở gid 6/7 — Sâm Lốc không dùng.
Phòng người chơi tự mở (gid 6, 7): `mM` = 25×b, `mMBI` = 10×b, `MMBI` = 50×b.

## 10. Tái dùng từ TLMN — [SUY], ước lượng

| Tệp | Tái dùng | Ghi chú |
|---|---|---|
| `TienLenLuat.cs` | ~55% | GIỮ enum bộ, `Bac`, `LaHeo`, `CungBac`, khung `PhanLoai`, `Doc`. **VIẾT MỚI** `LaSanh` (thang A/2) và `ChatDuoc` (bảng chặt mới) |
| `TienLenMayVan.cs` | ~65% | GIỮ `DanhBai` (kể cả chốt kiểm bài có thật trên tay), `BoLuot`, `HetGioLuot`. **SỬA** `ChuyenLuot`: bất kỳ ai hết bài ⇒ chốt ván; bỏ `ThuHang`/`SoNguoiDaVe`. **THÊM** máy báo sâm |
| `TienLenMoveGenerator.cs` | ~70% | **VIẾT MỚI** `AddStraights` (phải sinh được `A-2-3` và `2-3-4`) |
| `TienLenQuyetToan.cs` | ~30% | GIỮ `PheNhaCai` 2%. **ĐỔI** `SoLaChia` 13→10. **VIẾT MỚI** gần hết |

🔴 **KHÔNG sửa bốn tệp TienLen đang chạy.** Dựng cây riêng `Games/SamLoc/` và bê phần dùng lại
sang. TLMN vừa deploy, đang xanh 335/335; sửa `TienLenLuat.ChatDuoc` để "dùng chung" hai game là
cách chắc chắn nhất làm hỏng con bot TLMN vừa tinh chỉnh xong.
