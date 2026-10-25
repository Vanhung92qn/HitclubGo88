# Mậu Binh (Go88) — hợp đồng dây và luật tiền

> **Nguồn:** phần lớn tài liệu này **ĐO ĐƯỢC trên dây thật**, không suy từ mã.
> Bản bắt gói `go88-tk2-20260919-204529.jsonl` chứa **5 ván Mậu Binh thật** (2, 3 và 4 người),
> gồm `600×5 · 602×6 · 603×20 · 606×13 · 607×8 · 202×3`.
> Chỗ nào **chưa đo được** đều ghi rõ 🟡 — đừng đọc nhầm thành đã chốt.
>
> 🔴 Tệp bắt gói chứa uid người chơi thật → **không đưa vào repo**, để ngoài git.

## 0. Định danh

| | |
|---|---|
| gid trên **DÂY** (client ghim cứng) | **4** · zone `vgcg_4` · cảnh `MauBinhScene` |
| Mã **kế toán** (ví, sổ cái, kho bot) | **209** (dải 200+ của họ Go88) |
| Mã phía **client** (bảng tên miền, GameBundleConfig) | **208** |
| Tên miền | `maubinh.<host>` |
| Số ghế | **4** (`Mu: 4`) |
| Ví bàn | **KHÔNG** — chốt trọn mỗi ván, tiền đi thẳng ví ↔ ví |

🔴 Bốn con số 4 / 209 / 208 / 4-ghế thuộc **bốn không gian tên khác nhau**. Chúng đã va nhau
thật một lần ở Cào Rùa (client 117 ≠ sổ sách 200). Xem `Simms/HoGame.cs`.

## 1. Vòng đời một ván (đo trên dây)

```
607 {T:7000}          đếm ngược 7 s trước khi chia        (đo: LUÔN đúng 7000)
600 {cs[13], lpi[], T:60000}   chia bài
                      🔴 client BỎ QUA `T`, hardcode countDown(60) — MauBinhController.js:739
   ← 603 {cs[13]}     người chơi bấm "Xếp xong"           (đích khung = -1)
   ← 606 {cs[13]}     nhịp tim xếp bài: lần đầu ở giây 10, rồi mỗi 5 s
603 {uid, iar}        echo cho CẢ BÀN. iar=true: đã xếp xong · false: bấm Xếp lại
602 {hb,hsc,hsh,hsl,nbSCs,ps[]}   kết quả — ngay khi người cuối chốt (đo: 0,14 s sau 603 cuối)
205 {ps:[{uid,m}]}    tiền — sau khi hoạt cảnh client xong
204 {}                nhắc sẵn sàng — đo: 2,0 s sau 205
607 …                 ván tiếp
```

**Chiều XUỐNG tuyệt đối không dùng:** `604` `605` `606` `608`. Chúng lọt vào
`onReceiveMessage` nhưng không có nhánh xử lý → rơi vào `default`, im lặng.

## 2. Mã hoá lá và cách chia chi

Lá: `ordinal = (rank-1)*4 + suit`, suit `0=♠ 1=♣ 2=♦ 3=♥` — **giống hệt Ba Cây và Liêng**.

`cs` trong `602` **chính là** mảng 13 lá người chơi gửi ở `603`, cắt theo thứ tự:

```
cs[0..4]    chi 0 — CHI DƯỚI (đầu), 5 lá, PHẢI MẠNH NHẤT
cs[5..9]    chi 1 — CHI GIỮA,      5 lá
cs[10..12]  chi 2 — CHI TRÊN (cuối), 3 lá, PHẢI YẾU NHẤT
```

✅ **Đã kiểm bằng ván thật** (gói 602 đầu tiên):

| | chi 0 | chi 1 | chi 2 | `sc` |
|---|---|---|---|---|
| gamedev6886 | `Q♦8♦5♦3♦2♦` Thùng | `5♠3♣2♣6♥6♠` đôi 6 | `A♥K♥10♣` | `-1, -1, +1` |
| hjsio9e | `8♣8♠4♦4♣4♠` Cù lũ | `7♦5♣2♥10♥10♦` đôi 10 | `A♠Q♥J♠` | `+1, +1, -1` |

Cù lũ thắng Thùng ✓ · đôi 10 thắng đôi 6 ✓ · A-K thắng A-Q ✓ — cả ba dấu khớp.

Chi trên **không được** xếp Sảnh hoặc Thùng (luật Mậu Binh; chỉ 3 lá nên cũng không xếp được).

## 3. Chấm một chi — thang "mark"

🔴 **PHẢI TRÙNG KHÍT `MauBinhCheckCard.getMark`** (`assets/cardroom/scripts/`). Nhãn
"Cù lũ / Thùng / Sảnh…" hiện trên từng chi là do **CLIENT tự chấm lại** bài server gửi
(`MauBinhController.js:1568-1571`). Lệch là nhãn cãi nhau với mũi tên thắng/thua.

Thang `N` của quân bài: **2..14, Át = 14** (`indexA` tìm `N === 14`).

```
mark = base + N_quyết_định

base   0   Mậu thầu   (getMark trả 0)
      68   Đôi        + N của đôi
     136   Thú        + N của đôi CAO HƠN
     204   Xám        + N của bộ ba
     272   Sảnh       + N lá cao nhất      🔴 hai ngoại lệ bên dưới
     340   Thùng      + N lá cao nhất
     408   Cù lũ      + N của bộ ba
     476   Tứ quý     + N của bộ bốn
     544   TPS        + N lá cao nhất
```

**Hai ngoại lệ của Sảnh** (khớp luật "A đứng cả hai đầu"):

| | mark |
|---|---|
| `A-2-3-4-5` — sảnh NHỎ NHẤT | **277** (= 272 + 5) |
| `10-J-Q-K-A` — sảnh LỚN NHẤT | **286** (= 272 + 14) |

Thứ tự thử trong `getMark`: TPS → Tứ quý → Cù lũ → Thùng → Sảnh → Xám → Thú → Đôi.

### So hai chi

1. `mark` lớn hơn thì thắng.
2. Bằng `mark` → so **lá lẻ** (kicker) theo `N` giảm dần — đúng cách `soSanhMauThau` so mậu thầu.
3. Hoà tuyệt đối → `sc = 0`.

🟡 **Bước 2 và 3 là QUYẾT ĐỊNH CỦA TA, chưa đo được.** Chế độ chơi thử trong client
(`MauBinhO.soSanhDiem`) chỉ so `mark` rồi trả `0` khi bằng — nhưng đó là máy chủ GIẢ cho phần
hướng dẫn, không phải Go88 thật. Bản bắt gói không có ván nào hoà mark nên không đối chiếu được.
Chọn so kicker vì nó **không thể mâu thuẫn nhãn**: bằng mark ⇒ cùng nhãn, chỉ khác mũi tên.

## 4. Gói `602` — hình dạng đã đo

```jsonc
{ "cmd":602, "hb":false, "hsc":true, "hsh":false, "hsl":false, "nbSCs":2,
  "ps":[ { "uid","dn","cs":[13],
           "gr":[ [ {"sc":±1|±4|0,"uid":"…"}, … ], … ],   // gr[chi][từng đối thủ]
           "tp", "psh", "psl", "rp", "hsc", "mX", "m" } ] }
```

| ô | nghĩa | đo được |
|---|---|---|
| `hsc` | có so chi | `true` ở cả 6 gói |
| `hsh` / `hsl` | có sập hầm / sập làng | dùng để bật chặng hoạt cảnh |
| `hb` | có mậu binh | `false` ở cả 6 gói 🟡 |
| `nbSCs` | **số người trong ván** | 2→2, 3→3, 4→4 |
| `gr[c][k]` | điểm chi `c` với đối thủ thứ `k` | ±1, và ±4 khi có thưởng |
| `rp` | 🟡 chưa rõ | `0` ở cả 6 gói |

### 🔴 Thứ tự đối thủ trong `gr[c]` theo **SỐ GHẾ**, không theo thứ tự mảng `ps[]`

Dựng lại được từ chính dữ liệu: mỗi phần tử `gr[c][k]` có kèm `uid`, và ba ván 4 người của
cùng một bàn đều cho **một thứ tự duy nhất** `ps0 < ps2 < ps3 < ps1` — tức `ps[]` KHÔNG xếp
theo ghế, còn `gr[]` thì có.

Bỏ qua chỗ này thì mọi `tp`/`mX` vẫn đúng (tổng không đổi) nhưng **mũi tên thắng/thua hiện
sai người**. Bản đầu của ta xếp đối thủ theo thứ tự `ps[]` và lệch đúng 11 ô trong 6 ván —
tất cả đều là hoán vị, không sai một giá trị nào. Đây là kiểu lỗi mà chốt "tổng bằng 0"
KHÔNG bắt được.

## 5. 🔴 LUẬT TIỀN — đo được, không suy

```
tp  = Σ(mọi sc) + psh + psl + rp
mX  = tp × cược,  bên THẮNG bị trừ phế 2%   (bên thua trả ĐỦ, không giảm)
```

**Sập hầm** (`psh`): thắng **cả 3 chi** trước một nhà ⇒ nhà đó bị phạt thêm **1 lần tổng số chi
đã thua** = **3**. Cộng dồn theo từng nhà bị sập.

**Sập làng** (`psl`): thắng cả 3 chi trước **MỌI** nhà ⇒ thêm **2 lần** nữa = **6 mỗi nhà**.
**Cộng dồn với sập hầm**, không thay thế.

### Đối chiếu số thật

| ván | người | Σsc | psh | psl | tp | mX (cược 100) |
|---|---|---|---|---|---|---|
| 3 người | memay78901 | 6 | +6 | +12 | **24** | 2400 − 48 = **2352** |
| | Ngocthuy1945 | −4 | −3 | −6 | **−13** | **−1300** |
| | ciuasfv | −2 | −3 | −6 | **−11** | **−1100** |
| 4 người | memay78901 | 4 | +6 | 0 | **10** | 1000 − 20 = **980** |
| | Ngocthuy1945 | 10 | 0 | 0 | **10** | **980** |
| | ciuasfv | −8 | −3 | 0 | **−11** | **−1100** |
| | gamedev6886 | −6 | −3 | 0 | **−9** | **−900** |

Tổng `tp` mỗi ván **luôn bằng 0** (24−13−11 = 0 · 10+10−11−9 = 0) — bất biến bảo toàn,
dùng làm chốt kiểm.

Phế 2% kiểm trên 7 mẫu: `100→98 · 300→294 · 400→392 · 600→588 · 800→784 · 1000→980 · 2400→2352`.

### Thưởng theo chi (thay hẳn ±1 của chi đó, với MỌI nhà)

| bộ | chi | ăn |
|---|---|---|
| Xám | trên (chi 2) | 6 |
| Cù lũ | giữa (chi 1) | **4** ✅ đo được (`sc: 4,4,4`) |
| Tứ quý | dưới / giữa | 8 / 16 |
| Thùng phá sảnh | dưới / giữa | 10 / 20 |

🟡 **Chưa đo:** khi hai nhà cùng có thưởng ở cùng một chi thì xử ra sao, và thưởng có áp dụng
khi chủ bộ đó **thua** chi ấy không.

### Mậu binh 13 lá (`rr`) 🟡 chưa có ván nào trong bản bắt gói

Mã lấy từ `MauBinhO.getRankMb` + `getTextofMauBinh` của chính client:

| `rr` | bộ | ăn |
|---|---|---|
| 2 | 3 Sảnh | 8 |
| 3 | 3 Thùng | 8 |
| 4 | 5 đôi 1 xám | 10 |
| 5 | 6 Đôi | 8 |
| 8 | Đồng hoa | 30 |
| 10 | Sảnh rồng | 50 |
| 11 | Sảnh rồng đồng hoa | 100 |

🟡 `rr` 6, 7, 9 chưa biết — không xuất hiện trong bảng của client.

**Binh lủng** (xếp sai thứ tự chi): mỗi chi thua **đền x2**. 🟡 Chưa đo được cách ghi trên dây:
`sc` là −2 hay vẫn −1 rồi nhân đôi ở `tp`.

## 6. Gói `202` — ảnh chụp bàn (đo được)

```jsonc
{ "cmd":202, "b":100, "Mu":4, "gS":1|4, "rmT":0|57945, "aid":1,
  "nArr":false, "fPNArr":true, "ahp":false, "hpwd":false, "inc":false, "re":false, "ps":[…] }
```

`gS`: **1** = đang chờ · **4** = đang chơi. `ps[]` lúc đang xếp bài có thêm `cs`, `aCs`, `aiCs`, `bb`.

## 7. Những chỗ còn phải hỏi / bắt gói thêm

1. 🟡 Hoà mark thì so tiếp thế nào (đang chọn: kicker → 0).
2. 🟡 `rp` là gì — 0 ở mọi mẫu.
3. 🟡 Binh lủng ghi trên dây ra sao.
4. 🟡 Hai nhà cùng thưởng một chi; thưởng khi chủ bộ thua chi đó.
5. 🟡 Bàn 2 người thắng cả 3 chi: tính sập hầm, hay tính luôn sập làng (vì đã thắng mọi nhà)?
   — Ván 2 người trong bản bắt gói không có ai thắng cả 3 chi nên không đo được.
6. 🟡 `rr` 6, 7, 9.
