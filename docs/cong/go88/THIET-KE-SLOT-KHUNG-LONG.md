# Thiết kế: Khủng Long (633) trên ngăn xếp slot cc30

Slot Ktek thứ … của dòng Hitclub + Go88, bản slot v3 (biến thể C) thứ hai sau Nhịp Điệu Sân Cỏ 631, và **bản đầu tiên của
họ cc30 KHÔNG có hũ**. Khảo sát họ: [`KHAO-SAT-KTEK.md`](KHAO-SAT-KTEK.md). Danh mục việc phải chạm khi thêm một slot
cc30: [`THEM-SLOT-KTEK.md`](THEM-SLOT-KTEK.md). Dây: [`HOP-DONG-KHUNG-LONG.md`](HOP-DONG-KHUNG-LONG.md).

| Mục | Nội dung | Gói |
|---|---|---|
| 1 | Quyết định | 1 |
| 2 | Luật thuần | 1 |
| 3 | Bàn, thác và phiên | 1 |
| 4 | Cách sinh bàn — vì sao có kế hoạch bữa ăn | 1 |
| 5 | Cược và tỉ lệ trả | 1 |
| 6 | Không có hũ: tầng họ phải chịu được | 1 |
| 7 | Bảng DB | 2 |
| 8 | Can thiệp của admin | 1 (luật) · 4 (trang) |
| 9 | Trang quản trị, sảnh, lịch sử | 3–4 |
| 10 | Kiểm thử | 1–5 |
| 11 | Còn lại | — |

---

## 1. Quyết định

| Thứ | Giá trị | Nguồn |
|---|---|---|
| Mã chuẩn (gid) | **633** | phiếu 49 |
| Dịch vụ (`sId`) | `9809` | `GameConfig9809.ts:10` `GAME_ID` |
| Gói client | `ktek_slotv3_9809` | — |
| Ô sảnh | `kts_9809` | capturedLobby hai cổng |
| Cảnh | `g9809-VI` | bundle |
| Biến thể dây | **C** (slot v3: tên ô ngắn, thân phẳng) | KHAO-SAT-KTEK.md §3.4 |
| Bàn | vuông 5×5, lớn dần tới 7×7 | `TABLE_FORMAT`, ẢNH `9809_Content_SpecialSymbols3.png` |
| Kiểu trả | CLUSTER — khủng long ăn hàng xóm, không có đường trả | `GameConfig9809.ts:13` `PAY_SYSTEM` |
| Một vòng quay | 20 xu đường | `GameConfig9809.ts:14` `TOTAL_BET_CREDIT` |
| Hũ | **KHÔNG CÓ** | ba chứng cứ ở HOP-DONG-KHUNG-LONG.md §9 |
| Mua tính năng | **CÓ** — bậc phụ `1`, 340 xu (17 lần cược), mở chắc 5 vòng miễn phí | HOP-DONG-KHUNG-LONG.md §10, §5.1 |
| Khách ảo / chat | không: slot không có bàn | họ slot không có bàn ngồi |
| Tỉ lệ trả | **95 %**, mọi bậc cược như nhau | §5 |

## 2. Luật thuần (`backend/src/Games.Slots/KhungLong/**`, không I/O)

| Tệp | Việc |
|---|---|
| `KhungLongSymbols.cs` | mã biểu tượng, bảng trả thưởng, tên trên dây, ai ăn được gì |
| `KhungLongBoard.cs` | bàn như một giá trị: ô kề, hang của bốn con, nâng cấp thức ăn, nổ núi lửa, lớn thêm, rơi |
| `KhungLongOdds.cs` | **mọi con số rút**, một chỗ duy nhất |
| `KhungLongFill.cs` | sinh bàn: kế hoạch bữa ăn rồi dựng bàn khớp kế hoạch (§4) |
| `KhungLongRound.cs` | một bước: bốn con lần lượt đi, ăn, biểu tượng đặc biệt nổ; ra kịch bản và tiền |
| `KhungLongGame.cs` | `ICc30Slot`: phiên, thác, lượt miễn phí, hai thanh, mệnh lệnh của admin |

**Thức ăn và bảng trả thưởng** (xu đường một ô, ẢNH `9809_Content_FreeSpins2.png`):

| Màu | Con | Thức ăn | Cấp 1 | Cấp 2 | Cấp 3 |
|---|---|---|---:|---:|---:|
| `2` | T-Rex | thịt | 5 | 10 | 20 |
| `3` | Prota | lá cây | 1 | 3 | 5 |
| `4` | Pisou | cá | 2 | 5 | 10 |
| `5` | Terou | trái cây | 3 | 8 | 15 |

**Biểu tượng không của riêng ai** — con nào ăn cũng được, và con nào cũng **đi xuyên qua**:

| Ký hiệu | Việc |
|---|---|
| `K` Wild | tính là một miếng thức ăn của chính con ăn nó; **ở lại bàn** cho con khác ăn nữa, chỉ mất ở cuối bước |
| `A` Scatter | đủ 3 cái trong một phiên ⇒ 5 vòng miễn phí; **không** cộng điểm thanh hoa |
| `M-<n>` | trả ngay `n ×` tổng cược (= `n × 20` xu); không nằm trong `pl` |
| `F1` mưa | nâng thức ăn của **màu ăn nó** lên một cấp |
| `F2` giông | nâng **cả bốn** màu lên một cấp |
| `F3` núi lửa | ô thành `F33`, nổ ở bàn đầy kế tiếp: dọn quanh và bàn lớn thêm một trục một hàng |
| `F4` lốc | biến thức ăn quanh con ăn nó thành thức ăn **của nó** |

Cấp thức ăn chỉ đi lên, nhiều nhất cấp 3, và đặt lại ở vòng tính tiền sau.

## 3. Bàn, thác và phiên

Một **phiên** = một vòng tính tiền + thác của nó + lượt miễn phí nó mở + thác của từng vòng miễn phí. Cỡ bàn, cấp thức ăn,
thanh hoa và Scatter đều thuộc phiên ấy (HOP-DONG-KHUNG-LONG.md §12.1).

Một **bước**: bàn đã đầy ⇒ bốn con theo thứ tự rút, mỗi con đi sâu có quay lui khắp vùng nó tới được và ăn sạch ⇒ ô đã ăn
thành rỗng. Bước sau: núi lửa nổ (**nếu đã được trưng**, xem ngay dưới) ⇒ bàn lớn thêm ⇒ mọi thứ **rơi xuống đáy** ⇒ lỗ trên
đỉnh được đổ đầy (§4) ⇒ thanh hoa đầy thì rải ba biểu tượng đặc biệt ⇒ chạy tiếp.

🔴 **Núi lửa tốn một bước lặng trước khi nổ.** Client tự chạy hoạt cảnh nổ, và chỉ chạy khi **khung nó nhận được qua được
chốt của chính nó** (`T461/GameDataStore9809.ts:62-67` chặn `_getExplodeInfo`): có `F33` trên `mx1`, `mx1` không còn ô đã
dọn, **không có `payLines`**, và `bcnt < 30`. Nổ ngay bước sau thì client không bao giờ có bàn như thế: các ô biến mất, bàn
to thêm, **không có hoạt cảnh nào**. Nên bước sau khi ăn núi lửa là một bước **không nuôi ai** — rơi, đổ đầy, không con nào
ăn — rồi bước kế mới nổ. Đúng như REC bước 10 (`F33` nhưng `mx1` còn `E`), bước 11 (bàn đầy ⇒ nổ) và bước 12 (bàn 6×6 đã
dọn). Thanh hoa đầy thì **rải quà trước**, vì `bcnt ≥ 30` làm client bỏ qua chính hoạt cảnh ấy (HOP-DONG-KHUNG-LONG.md §7).

🔴 **Bất biến hai chiều** (`KhungLongSession.Showed`): bàn bước N+1 to hơn **khi và chỉ khi** chốt của client qua được ở
bước N. Cờ ấy là **phép đọc khung vừa gửi**, không phải lời hứa đặt từ bước trước — bước lặng *được bố trí* để lặng, nhưng
**không bảo đảm lặng**: thức ăn cũ có thể **rơi** xuống cạnh khủng long, không chỉ ô lấp mới cho ăn. Bản đầu mang cờ theo
từ bước trước (`before.Showed ||`) và đó chính là lỗi đứng bàn: client giữ 5×5, server gửi 36 ô, `mx` chạy quá đuôi
`positions[]` **trong một Promise** (`T460/VerticalCascadeModule9809.ts:207`) ⇒ bàn đứng hẳn, **không lỗi nào nổi lên**. Đo
trên luật thật (28/12): **1 trong 80** lượt thường, **1 trong 4,6** vòng mua. Sửa xong: **0** trên 1.000.000 lượt thường và
60.000 vòng mua, cả hai chiều.

Thác dừng khi một bước không ăn gì, trừ hai việc còn dở buộc thêm một bước: một `F33` chờ nổ, và một thanh hoa đầy chờ rải.

🔴 **Núi lửa hết cửa thì dừng thác luôn.** Thanh hoa chỉ phát **một lần mỗi vòng quay** (`Awarded`), nên khi vòng ấy đã phát
rồi mà thanh lại đầy thì `bcnt < 30` **không bao giờ** đúng lại trong cùng cơn thác — núi lửa ấy không còn bước lặng nào để
chờ. Giữ thác mở cho nó chỉ dẫn tới phanh `MostRespins`: 300 bước người chơi ngồi xem không để làm gì, đo được **1 trong
33.000** lượt thường và **1 trong 700** vòng mua. Nên thác **kết thúc ngay** ở đó: núi lửa ở lại trên bàn, bàn giữ nguyên cỡ
— đúng cái client đang có trên màn hình, và vòng quay sau vẽ bàn mới của nó. Sau khi sửa: phanh **không** bị chạm lần nào
trong 1.060.000 phiên, thác dài nhất 132 (thường) / 142 (mua), trước đó là 300.

🔴 **Trục mới vào BÊN TRÁI, hàng mới vào TRÊN**: ô ở `(trục, hàng)` chuyển sang `(trục+1, hàng+1)` (`KhungLongBoard.Grown`).
Client làm đúng thế — `T468/SlotTableData9809.ts:82-100` `convertNewMatrix`, `T468/SlotTableModule9809.ts:191-199` dời chỉ
số núi lửa chưa nổ — và REC xác nhận: cú nổ giữa bước 11 và 12 đặt **14 trên 17** ô sống sót đúng chỗ khi mọc bên trái,
**1 trên 17** khi mọc bên phải. Mọc sai chiều không làm đứng bàn, nhưng mọi ô sống sót trượt một trục khỏi chỗ người chơi
vừa nhìn nó rơi.

## 4. Cách sinh bàn — vì sao có kế hoạch bữa ăn

🔴 **Server không rải biểu tượng rồi xem chuyện gì xảy ra.** Bốn con trên hai mươi lăm ô, mỗi con bốn hàng xóm và bốn màu
thức ăn để gặp: một bàn rải tự do gần như lần nào cũng cho ai đó ăn, thác không bao giờ dừng, và tỉ lệ trả là bất cứ thứ gì
hình dạng bàn tình cờ cho — không đo được, không chỉnh được. Chính bản ghi của server Ktek cho thấy họ cũng không rải tự do:
bàn thứ hai của nó (`_frompack/9809_Tutorial_VND.json`, bước 2) để **cả bốn** con không có gì để ăn, điều một bàn rải tự do
làm được chừng một lần trong năm trăm.

Cách làm:

1. Con nào mất ô (bị nổ cuốn đi) thì đặt lại vào một lỗ — bàn luôn đủ bốn con (ẢNH `9809_Content_FoodCollection.png`).
2. Tính trước **vùng ép buộc** của mỗi con: những ô **sống sót sau khi rơi** mà nó đã với tới. Lỗ chặn đường, nên vùng này
   chỉ đi qua ô còn nguyên.
3. Nếu bước này **được nuôi**, mỗi con có `EatsBp` cơ hội nhận một bữa; cỡ bữa rút từ `MealWeights`. Bữa lớn dần từ vùng
   ép buộc ra các lỗ kề nó, mỗi lần một lỗ. Bước được nuôi mà không con nào trúng thì con đầu tiên trong thứ tự rút vẫn được
   một bữa — **độ dài thác là số rút, nên bước được nuôi phải có người ăn**.
4. Mỗi bữa rắc thêm: Wild, Scatter, hệ số nhân, bốn đặc biệt — mỗi thứ một cơ hội riêng, đặt lên chính ô của bữa đó, nên
   con vật đi vào nó.
5. **Mọi lỗ còn lại** nhận thức ăn của một màu mà **không hàng xóm nào của nó đã nằm trong vùng con ấy với tới**. Ô đặt như
   thế về sau cũng không thể bị với tới: cách duy nhất nối nó vào một hang là lấp một lỗ kề nó bằng cùng màu **ngay cạnh
   vùng kia**, và đó đúng là điều luật này từ chối. Chỉ **thức ăn** được đặt ở đây: mọi biểu tượng khác bốn con đều ăn được,
   đặt một cái là tặng ai đó một bữa không ai định.
6. Lỗ mà cả bốn màu đều kẹt (hiếm) nhận màu **rẻ nhất**: bữa thật rộng hơn kế hoạch một ô, và bước sau trả theo cái nó
   thật sự tìm thấy chứ không theo kế hoạch.

🔴 **Bàn mở của một vòng không được nuôi thì phải thật sự không nuôi ai** — mệnh lệnh "trả 0" và auto-thua chỉ dựa vào đúng
điều đó. Bước 6 phá nó: một lỗ có **bốn** hàng xóm là **bốn** con khác màu thì không còn màu nào trống, nó lấy màu rẻ nhất
và bị ăn — chừng một bàn trong một nghìn. Nên `KhungLongFill.Opening` dựng bàn **rồi kiểm** (`Feeds`): còn nuôi thì rút lại,
tối đa 20 lần; hết 20 lần thì đặt bốn con vào **bốn góc** và lấp lần cuối — bàn năm ô trở lên không có ô nào kề hai góc, nên
mọi lỗ còn ít nhất ba màu để chọn và bàn góc không bao giờ nuôi ai. Không ném lỗi trên đường tiền. Bàn **giữa thác** không
có bảo đảm này: ở đó bốn con đã đứng sẵn, lấp hụt chỉ làm thác dài thêm một bước và trả theo cái nó tìm thấy.

🔴 **Độ dài thác được rút trước, không để nó tự xảy ra.** Nếu bữa ăn của mỗi bước quyết định có bước sau hay không, thác tự
nuôi mình và độ dài của nó là 1 ÷ (1 − cơ hội một bước có người ăn). Cơ hội ấy là của bốn con cộng lại, nên độ dài — và cả
tỉ lệ trả — nhảy một phần mười mỗi khi cơ hội của một con nhích một phần trăm. Rút độ dài trước biến tỉ lệ trả thành tích
của hai số, mỗi số đo riêng được và mỗi số đứng yên.

## 5. Cược và tỉ lệ trả

Thang cược chép của 631: mười bậc, một xu đường là 50 · 100 · 250 · 500 · 1.000 · 2.500 · 5.000 · 10.000 · 25.000 · 50.000,
một vòng quay 20 xu ⇒ 1.000 … 1.000.000 một vòng. Bản ghi chứng minh bậc 7: `bId` `"70"` lấy ví từ 10.000.000 xuống 9.900.000,
và bốn con cá cấp 1 (2 xu một ô) trả 40.000 ⇒ một xu là 5.000.

**Hai bậc phụ**, khoá `0` và `1`: `BetLadder([…mười xu…], [20, 340], firstExtraKey: 0)`. Khoá `0` là lượt thường, không đổi một
con số nào. Khoá `1` là **vòng mua** (§5.1) — client gửi đúng lệnh `ng` với `bId` `"<khoá cược>1"`.

### 5.1 Giá vòng mua: đo, không chọn

Vòng mua **là đúng cái phiên mà game vẫn tự mở**: bàn mở có ba Scatter nằm trong bữa ăn, khủng long ăn chúng, thác chạy hết thì
5 vòng miễn phí mở ra — cùng bảng rút, cùng `FreeRetriggerBp`, cùng mọi thứ khác (`KhungLongGame.Spin` đi đúng một nhánh, chỉ khác
ở chỗ `KhungLongSession.Forced` được bật nên vòng đã trả tiền thì chắc chắn mở). Không có bảng riêng cho vòng mua.

⇒ Cái duy nhất được chọn là **giá**, và nó được **đo**:

| | |
|---|---:|
| Một phiên mua trả trung bình | **322,3 xu** (= 16,12 lần cược thường) |
| 95 % của nó | 339,3 xu |
| Làm tròn chục gần nhất ⇒ `BuyCoins` | **340 xu** = `BuyPrice` **17** lần cược thường |
| Tỉ lệ trả đo được ở giá ấy | **94,80 %** |

(40.000 phiên mua ở bậc cược 7, hạt giống `98_09_117`, chạy chính `KhungLongGame.Spin` / `Advance`.)

🔴 Bài đo **ghim** giá, không chỉ kiểm nó nằm trong dải: `KhungLongRtpTests.The_bought_round_returns_ninety_five_percent` tự tính
`round(trung bình / 0,95 / 10) × 10` và đòi đúng `KhungLongGame.BuyCoins`. Đổi một con số trong `KhungLongOdds` thì bài đo đỏ **và
nói luôn giá mới phải là bao nhiêu**. Bài đó cũng đòi **mọi** phiên mua mở được vòng miễn phí (40.000/40.000).

Bội số nguyên (17, không phải 16,5) là cố ý: client nhân `mainBets[khoá cược] × extraBets[khoá phụ]` để trừ ví, nên số nguyên thì
ví client và sổ cái không bao giờ lệch nhau một phép làm tròn.

Tỉ lệ trả **95 %**, không có hũ nên không có phần hũ. Đo bằng `KhungLongRtpTests`, chạy **chính** `KhungLongGame.Spin` và
`KhungLongGame.Advance` — thác, cấp thức ăn, bàn lớn dần, thanh hoa và lượt miễn phí đều ra từ luật, nên phép đo không có
một bản đọc luật thứ hai để trôi khỏi bản thứ nhất.

| Phần | Tỉ lệ |
|---|---:|
| Thức ăn (cả vòng tính tiền lẫn miễn phí) | 88,66 % |
| Hệ số nhân | 6,13 % |
| **Cộng** | **94,79 %** |
| *trong đó, lượt miễn phí* | *26,19 %* |

(2.000.000 vòng cược ở bậc 7, hạt giống `98_09_633`; bài đo đã gộp chạy 400.000 vòng cùng hạt giống ấy.)

Một vòng tính tiền mở lượt miễn phí **1,70 %** số vòng (`FreeBp` 170 phần vạn, cộng phần hiếm do ba Scatter rắc tự do
rơi vào cùng một phiên), mỗi lượt 5 vòng, mỗi vòng miễn phí có `FreeRetriggerBp` 400 phần vạn cơ hội thêm 5 vòng nữa.

Trung bình 1,82 bước thác một vòng tính tiền; 3,57 % số vòng làm bàn lớn hơn 5×5. Phiên dài nhất trong 2 triệu vòng đo
được: **125** bước thác — dưới cả `CalmAfter` (250, ngừng nuôi) lẫn `MostRespins` (300, dừng hẳn), nên **hai cái phanh
không bao giờ ăn vào luật chơi**; bài đo khẳng định điều đó.

🔴 **Bước lặng của núi lửa (§3) cũng trả tiền, nên nó nằm trong số đo.** Bàn lặng **giữa thác** không bảo đảm không nuôi ai:
một lỗ mà cả bốn con đều với tới chỉ còn cách lấy màu rẻ nhất (§4 bước 6), và mid-thác các vùng với tới đã rộng. Thêm một
bước lặng mỗi lần nổ đã đẩy tỉ lệ trả từ 94,95 % lên 95,94 % trước khi `StepWeights` được rút ngắn lại (trung bình
1,698 → 1,674 bước được nuôi). Đây đúng là lý do §4 nói độ dài thác phải **rút trước**: cái gì trả tiền ngoài kế hoạch thì
phải đo, không đoán.

🔴 **Thanh hoa chỉ cho quà MỘT lần mỗi vòng quay.** Biểu tượng nó rải xuống nằm ngay cạnh khủng long và bị ăn, cái bị ăn lại
cộng điểm lên chính nó: để nó đầy và cho quà tự do trong một thác thì nó tự nuôi mình, và phiên chạy tới phanh. Ảnh luật
cũng nói "ở cuối mỗi vòng quay" (`9809_Content_SymbolCollectionProgress.png`).

🔴 Mọi con số rút nằm trong `KhungLongOdds.cs` và **chỉ** ở đó. Đổi một con số thì đo lại: thác là tích của nhiều thứ.

## 6. Không có hũ: tầng họ phải chịu được

Phiếu 49 đòi kiểm tầng họ có sống được với một bản không có quỹ không. Đã kiểm và đã vá (commit `f32faba9d`, gộp main
lượt 32):

| Chỗ | Trước | Sau |
|---|---|---|
| `JackpotLadder` | hàm dựng từ chối danh sách bậc rỗng (`Jackpots.cs:57`) | thêm `JackpotLadder.None`, hàm dựng công khai vẫn nghiêm |
| `Cc30LobbyTilesTests` | đòi **mọi** bản có một ô sảnh | bài kiểm thành **hai chiều**: có ô ⇔ có quỹ để bơm |

Những chỗ đã đọc và **không** phải sửa:

- `Cc30SlotSessionStore` (đường tiền) lặp trên danh sách quỹ ⇒ không quỹ là không vòng lặp nào chạy.
- `Cc30SlotRest` lịch sử hũ: `tiers.Count == 0` đã trả trang rỗng.
- `Cc30SlotGame.JoinAsync`: `jp` thành `{}`; client 9809 không có lớp hũ nào đọc nó.
- `Cc30SlotJackpotPump` (`Cc30SlotHosting.cs:100-199`): không có quỹ ⇒ `moved` rỗng ⇒ **không** đẩy gì cho socket đã biết.
  Socket mới mở kênh vẫn nhận **một** khung `jud` với tập quỹ rỗng. Vô hại (client không có lớp nào đọc), và sửa nó là chạm
  mã dùng chung của mọi bản có hũ ⇒ để nguyên, ghi ở đây.
- `GameSwitches.StatusSql`: slot cc30 dùng `game.session_game`, không có nhánh bảng ván nào phải thêm.
- `CrowdDay.SeedPeak`: slot mặc định 0 khách ảo, không thêm dòng nào.

## 7. Bảng DB (gói 2)

Không có bảng ván riêng: họ cc30 dùng `game.session_game` và `game.cc30_slot_session` sẵn có. Migration trong dải
**V1070–V1074**, mốc EF trong `[20261229090000, 20261229100000)`:

- `INSERT INTO game.session_game (game_id) VALUES (633)`.
- Dòng `game.game_switch` 633, **công tắc ĐÓNG**.
- **Không** có dòng `game.cc30_slot_pool` nào.

## 8. Can thiệp của admin (sandbox, [`../../TINH-NANG-CHO-PHEP.md`](../../TINH-NANG-CHO-PHEP.md))

Hai mệnh lệnh, cả hai hợp mọi bậc cược **thường** (bậc phụ `0`):

| Kiểu | Việc | Coi là xong khi |
|---|---|---|
| `FreeGame` (1) | bàn của vòng tính tiền mang ba Scatter nằm trong bữa ăn ⇒ lượt miễn phí mở | ba Scatter đã lên bàn |
| `Nothing` (2) | mọi con bị lấp cạnh thức ăn nó không săn ⇒ không ăn gì, phiên kết thúc ngay | vòng ấy trả 0 |

🔴 **Mệnh lệnh mở lượt miễn phí là lời hứa, không phải cơ hội.** Ba Scatter đặt trong bữa để bàn nói đúng sự thật, nhưng
Scatter là thức ăn của **mọi** màu: con khác màu mà bữa của nó chạm vào ô ấy ăn mất trước, chừng một vòng trong một trăm,
và lượt miễn phí lặng lẽ không mở. Nên chính mệnh lệnh được mang trong phiên (`KhungLongSession.Forced`) và lượt mở ở cuối
thác dù nhặt được mấy cái. Bàn chật tới mức không nhận đủ ba Scatter thì mệnh lệnh **chờ** (`OrderWaits`) sang vòng sau —
đó là trường hợp duy nhất nó không nổ. Lượt miễn phí **rút được** và lượt **tái kích hoạt** thì không mang cờ này: chúng
cưỡi trên Scatter như người chơi thấy, mất một cái chỉ là phương sai và đã nằm trong số đo.

Không có mệnh lệnh hũ: không có hũ. Auto-thua dùng chính đường `Nothing` trên lượt thường.

🔴 **Lượt MUA không nhận mệnh lệnh nào** (`KhungLongGame.Fits` đòi bậc phụ `0`). Lý do thẳng thắn: `Nothing` trên bản này
nghĩa là *không con nào ăn gì*, nên ba Scatter chẳng bao giờ được nhặt và cái vòng người chơi vừa trả 340 xu để mua sẽ không
mở — đó là ăn mất tiền mua. Còn `FreeGame` thì chính là việc lượt mua làm sẵn. Mệnh lệnh không hợp **không bị tiêu**: tầng họ
để nó nằm chờ lượt thường kế tiếp (`Cc30SlotSessionStore.ReadLeversAsync` chỉ lấy khi `Fits`), và bài
`genb-khunglong-flow.mjs` bước 7 đi đúng đường đó — đặt lệnh, mua một vòng, lệnh vẫn còn, rồi lượt thường sau ăn nó.

### 8.1 Auto thua VẪN bắt lượt mua — phiên "đói" (`Starved`)

🔴 Mệnh lệnh và auto-thua là hai thứ khác nhau, và chỗ này từng bị gộp nhầm (bản đầu của mục 8 viết "auto-thua cũng không
chạm nó" — **sai**, tổ trưởng bắt 28/12). Mệnh lệnh nhắm **một lượt**, nên một lượt mua không phải lượt nó nhắm. Auto thua là
**tỉ lệ trên mọi lượt người chơi bấm**: chủ bật 100 % mà người chơi bấm nút Mua vẫn thắng như thường thì cái công tắc ấy coi
như hỏng. Nên lượt mua **cũng bốc** `AutoLoseBp`, bằng đúng phép bốc của lượt thường.

Trúng auto thua, lượt mua không bị *lấy mất*, nó bị **bỏ đói**:

| | Lượt thường trúng auto thua | Lượt MUA trúng auto thua |
|---|---|---|
| Vòng tính tiền | không con nào ăn, phiên hết ngay | không con nào ăn |
| Vòng miễn phí | không có | **vẫn mở đủ 5** — đó là thứ đã bán |
| Mỗi vòng miễn phí | — | bàn không con nào ăn được, không tái kích hoạt |
| Phiên trả | 0 xu | **0 xu** |

Cờ là `KhungLongSession.Starved`, nằm trong **trạng thái phiên** và chỉ ở đó: vào lại giữa chừng vẫn đói đúng như lúc rời đi,
và **không khung nào của client mang nó** — người chơi thấy một vòng mua xui, không thấy công tắc
(`KhungLongFramesTests.The_starved_flag_never_reaches_the_client`; mục đó cũng ghi rõ phép đột biến nào nó **không** bắt).

🔴 Bàn của vòng đói dựng bằng `KhungLongFill.FreeCalm`, **không** phải `FreeOpening(fed: false)`. Bộ lấp thường được bảo
"đừng cho ai ăn" vẫn cho ai đó ăn chừng một bàn trong nghìn (đường chót của `Pad`: lỗ có bốn hàng xóm là bốn con khác màu thì
không còn màu nào vô hại để lấp). Trên lượt thường đó là một mẩu vụn; dưới auto thua 100 % đó là cái phanh trượt — và nó đã
trượt thật: bài 2.000 phiên đầu tiên đỏ ở **1 xu**. `FreeCalm` bốc lại tới 20 lần và, nếu vẫn không được, đặt bốn con vào bốn
**góc** (không ô nào của bàn ≥ 5 cạnh hai góc, nên mọi lỗ còn ba màu để chọn) — đúng cách `Opening` vẫn làm cho lượt thường.

Phép đột biến đã chạy (CLAUDE.md §4):

| Đột biến | Bài | Kết quả |
|---|---|---|
| lượt mua bỏ qua phép bốc auto thua | `The_auto_lose_starves_a_bought_round_without_taking_it` | **ĐỎ** |
| vòng đói dùng `FreeOpening` thay `FreeCalm` | bài trên | **ĐỎ** — `Expected 0, Actual 1` xu |
| khung thêm ô `starved` | `The_starved_flag_never_reaches_the_client` | **ĐỎ** |
| khung thêm ô `q9` chỉ khi đói | bài trên | **ĐỎ** |
| khung thêm ô `q9` cho **mọi** lượt, mang giá trị cờ | bài trên | XANH — chỗ bài không với tới, đã ghi trong chính bài |

## 9. Trang quản trị, sảnh, lịch sử (gói 3–4)

Theo đúng danh mục [`THEM-SLOT-KTEK.md`](THEM-SLOT-KTEK.md), trừ những dòng chỉ dành cho bản có hũ (ô sảnh hũ,
`JackpotCodes.Names`, `jackpotConfig.json`). Lưới của trang quản trị là ô vuông đúng cỡ **bước đó** đã chơi
(`ReadGrid` trả `Reels = Rows = Size`), ô sáng là ô bước ấy đã dọn.

## 10. Kiểm thử

| Bài | Chứng minh |
|---|---|
| `KhungLongRtpTests` | 95 % ở bậc 7 trên 2 triệu vòng; mọi bậc trả như nhau; hai cái phanh không ăn vào luật; **giá vòng mua ghim theo số đo** (§5.1) và 40.000/40.000 phiên mua mở được vòng |
| `KhungLongRulesTests` | bàn, vùng nổ khớp từng ô với cách client tính, đường đi là đi sâu có quay lui, Wild sống tới cuối bước, bữa thật khớp bữa đã định; 2.000 bàn không được nuôi **không con nào ăn**; 200 mệnh lệnh `FreeGame` mở đủ **200** lượt; mọi lần bàn lớn thêm đều có **một bước lặng mang `F33` trên bàn đầy** ngay trước nó; **100 vòng mua đều mở**, không mệnh lệnh nào hợp bậc phụ 1; **2.000 phiên mua dưới auto thua 100 % đều mở đủ 5 vòng và đều trả 0 xu**, vào lại giữa chừng vẫn đói, lượt thường không bao giờ đói (§8.1) |
| `KhungLongFramesTests` | khung từng bước khớp bản ghi; `exD` mang `mb` (một dòng một bậc cược), `eb` (`0;1,1;17`) và `ed`, và client nhân hai bảng ấy ra đúng số tiền sổ cái lấy; **cờ `Starved` không rò ra khung nào** — không ô nào mang tên nó, không ô nào chỉ phiên đói mới có |
| `genb-khunglong-flow.mjs` | một lượt chơi thật trên client hai cổng: không quỹ, không dòng hũ ở sảnh, thác, vòng miễn phí rời giữa chừng rồi vào lại, **nút Mua bấm thật** (ví client − 340 xu, sổ khớp, lệnh admin vẫn chờ) |
| `Cc30JackpotLadderTests` | `JackpotLadder.None` phải gọi đích danh; hàm dựng công khai vẫn từ chối danh sách rỗng |
| `Cc30LobbyTilesTests` | có ô sảnh ⇔ có quỹ |

## 11. Còn lại

- Lốc `F4` ở ảnh luật còn nói nó có thể biến thức ăn thành "biểu tượng đặc biệt ngẫu nhiên"; bản này chỉ biến thành thức ăn
  của con ăn nó. Thêm nhánh kia là đổi tỉ lệ trả ⇒ để sau, có số đo.
- ~~Nút mua tính năng~~ — **đã làm** (28/12, chủ làn chốt đường (A)): cảnh chơi `g9809L.fire` **có** cắm nút ấy; bản ghi chép
  trước đó nói không là do phép kiểm tìm uuid nguyên dạng trong `.fire`, mà Cocos ghi uuid **nén** (HOP-DONG-KHUNG-LONG.md §10).
- 🔴 **Bản này mở bàn bằng một màn "TAP TO START", và trước khi bấm thì KHÔNG hỏi server một câu nào.** `GameInit9809.start()`
  (`ktek_slotv3_9809/scripts/T461/GameInit9809.ts:10-14`) không gọi `connect()`; nó đưa `connect()` cho màn mở đầu qua sự kiện
  `SET_CALLBACK_INTRO_GAME`, và `IntroGameModule9809.onClickJoinGame` (`T462`) chạy callback ấy sau một tween **3,5 giây**. Ba bản
  slot v3 kia (9710, 9697, 9775) không có màn này. ⇒ Bài chơi thử phải bấm `Canvas/Director/IntroGame/BtnJoinGame` rồi mới chờ `jg`;
  chờ suông thì chờ mãi — cảnh lên, game khởi tạo, ví hỏi xong, mà `jg` không bao giờ đi. Lần vào lại cũng bấm: `_isHideIntroGame`
  đã lưu nên `jg` tự đi, nhưng `joinGameSuccess()` của bản này để TRỐNG, màn mở đầu không tự ẩn — bấm là cách ẩn nó.
- **KL1 — lỗi thật của client, nhưng KHÔNG chặn**: node `Canvas` của `g9809-VI.fire` (màn mở đầu) mang
  `scripts/T284/CustomCanvasModuleSize` mà **thiếu** `scripts/T284/CanvasModuleController` — `onLoad` của component ấy đọc
  `._canvasController` không kiểm null nên ném một lần lúc nạp cảnh. Là cảnh **duy nhất** của cả client ở tình trạng đó
  (`g9710-VI` có cả hai, `g9697-VI` và `g9775-VI` không có cái nào), và có ở mọi bản build, cả hai cổng. Cảnh vẫn đi tiếp sang
  `g9809` rồi `g9809L` sau chừng 3,6 giây, nên nó không ngăn được gì. Chat 04 vá ở nguồn client (gói KL1).

  🔴 **Ghi lại một kết luận SAI của chính làn này (28/12)**: báo đầu tiên nói "cảnh không mở được, công tắc bị chặn". Không đúng —
  cảnh mở được, chỉ là bài chưa bấm nút mở đầu. Cái bẫy: hai thứ hỏng cùng lúc ở cùng một bước, và lỗi ném ra là cái **nhìn thấy
  trước**, nên nó bị gán cho hậu quả của cái kia. Vá thử lỗi ném ra rồi chạy lại là phép kiểm đã bắt được nhầm lẫn: lỗi biến mất
  mà `jg` vẫn không đi.
- **Ô `"E"` không có ảnh, và đúng là phải thế**: `"E"` là ô thác vừa xoá, chưa được rơi lấp. Danh sách sprite của bản này có **31**
  ô — `"2".."5"` kèm ba bậc `O`, `P`, `Q` của mỗi con, `"A"`, `"F1".."F4"`, `"F33"`, `"H"`, `"K"`, `"K1".."K5"`, `"M"` — và không
  có `"E"` (`ktek_slotv3_9809/_frompack/SymbolPrefab9809.prefab` `symbolSfList`). Tra ảnh là một phép đọc map
  (`T279/SlotSymbolResourceManager.ts:32`), trượt thì gán khung rỗng và chỉ `warn` (`T279/SlotSymbolModule.ts:274-279`). Bài chơi
  thử miễn **đúng một mã ấy, có tên** (`NO_PICTURE`) và in ra riêng, nên không nới rộng lặng lẽ được; mọi mã khác thiếu ảnh là đỏ.
- 🔴 **Vòng mua trả tiền NGAY khi nó mở, nên không đọc tách được số dư và `won`**: client tự xin từng vòng miễn phí ngay sau khi
  ván mở, và mỗi vòng ghi tiền thắng cùng `won` của dòng phiên trong **cùng một giao dịch sổ cái**
  (`Cc30SlotSessionStore.cs:870` gọi `MoveSessionAsync` bên trong `PostWithinLockedAsync`). Đọc hai lần (một câu số dư, một câu
  `won`) là một cuộc đua không phép chờ nào giải được — lượt chạy đầu đỏ đúng vì thế, số dư đã trừ 17.000 *và* đã cộng 9.700 giữa
  hai câu psql. Bài đọc **một câu** cả cặp (`goldWith`), và ví trên màn đọc **trước** mọi phép chờ ván vì client tự trừ giá ngay
  trong đoạn mã gửi `ng`.
- 🔴 **Phép chờ vòng miễn phí tính theo ĐỨNG YÊN, không theo độ dài vòng**: vòng của bản này tự đẻ thêm, vòng mua đẻ hai lần là
  nợ **20** lượt, mỗi lượt một thác client dựng hình — trên máy đang tải nặng là chừng 20 giây một lượt. Ngân sách phẳng 300 s vì
  thế **đánh trượt bài khi game thắng nhiều** (một lượt chạy chết ở 16/20 lúc vòng vẫn đang chạy). Nay mốc là 90 s **không nhúc
  nhích** (không `fg` nào mới đi ra *và* `version` của phiên trong sổ không đổi), có chặn trên rất rộng chỉ để khỏi treo mãi.
- **Bài `genb-khunglong-flow.mjs` miễn KL1 có tên, không miễn theo loại**: chỉ đúng câu lỗi ấy, chỉ khi khung ngăn xếp là `onLoad`,
  chỉ trên hai bản build đã soi (`hitclub e8e90d79…`, `go88 dfe04d11…`, so cả bảng băm), và số lỗi không quá hai lần số lần nạp
  `g9809-VI` (đếm bằng chính dòng `LoadScene g9809-VI` của client). Dư một lỗi, hay một chỗ khác đọc `_canvasController`, là đỏ.
