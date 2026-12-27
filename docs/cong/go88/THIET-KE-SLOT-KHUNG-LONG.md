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
| Mua tính năng | **không có trên bản build này** | HOP-DONG-KHUNG-LONG.md §10 |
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

🔴 **Núi lửa tốn một bước lặng trước khi nổ.** Client tự chạy hoạt cảnh nổ, và chỉ chạy khi bàn nó **nhận được** không còn ô
nào đã dọn và thanh hoa dưới 30 (`T461/GameDataStore9809.ts:62-67` chặn `_getExplodeInfo` bằng `!mx1.includes("E")` và
`bcnt < 30`). Nổ ngay bước sau thì client không bao giờ có bàn như thế: các ô biến mất, bàn to thêm, **không có hoạt cảnh
nào**. Nên bước sau khi ăn núi lửa là một bước **không nuôi ai** — rơi, đổ đầy, không con nào ăn — rồi bước kế mới nổ. Đúng
như REC bước 10 (`F33` nhưng `mx1` còn `E`), bước 11 (bàn đầy ⇒ nổ) và bước 12 (bàn 6×6 đã dọn). Thanh hoa đầy thì **rải
quà trước**, vì `bcnt ≥ 30` làm client bỏ qua chính hoạt cảnh ấy (HOP-DONG-KHUNG-LONG.md §7). Phiên nhớ việc này ở
`KhungLongSession.Showed`: cờ ấy đọc **thẳng từ bước vừa gửi** đúng ba điều kiện client kiểm — có `F33`, không ô nào bị
dọn, `bcnt < 30` — chứ không mang theo từ bước trước. Nhờ vậy bàn lặng lỡ nuôi ai thì bước sau trưng lại (không mất hoạt
cảnh), và một núi lửa bị ăn **ngay trên bước vừa nổ cái trước** cũng được một bước lặng của riêng nó.

Thác dừng khi một bước không ăn gì, trừ hai việc còn dở buộc thêm một bước: một `F33` chờ nổ, và một thanh hoa đầy chờ rải.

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
một vòng quay 20 xu ⇒ 1.000 … 1.000.000 một vòng. Một bậc phụ duy nhất, khoá `0`. Bản ghi chứng minh bậc 7: `bId` `"70"` lấy
ví từ 10.000.000 xuống 9.900.000, và bốn con cá cấp 1 (2 xu một ô) trả 40.000 ⇒ một xu là 5.000.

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

Hai mệnh lệnh, cả hai hợp mọi bậc cược:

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

Không có mệnh lệnh hũ: không có hũ. Auto-thua dùng chính đường `Nothing`.

## 9. Trang quản trị, sảnh, lịch sử (gói 3–4)

Theo đúng danh mục [`THEM-SLOT-KTEK.md`](THEM-SLOT-KTEK.md), trừ những dòng chỉ dành cho bản có hũ (ô sảnh hũ,
`JackpotCodes.Names`, `jackpotConfig.json`). Lưới của trang quản trị là ô vuông đúng cỡ **bước đó** đã chơi
(`ReadGrid` trả `Reels = Rows = Size`), ô sáng là ô bước ấy đã dọn.

## 10. Kiểm thử

| Bài | Chứng minh |
|---|---|
| `KhungLongRtpTests` | 95 % ở bậc 7 trên 2 triệu vòng; mọi bậc trả như nhau; hai cái phanh không ăn vào luật |
| `KhungLongRulesTests` | bàn, vùng nổ khớp từng ô với cách client tính, đường đi là đi sâu có quay lui, Wild sống tới cuối bước, bữa thật khớp bữa đã định; 2.000 bàn không được nuôi **không con nào ăn**; 200 mệnh lệnh `FreeGame` mở đủ **200** lượt; mọi lần bàn lớn thêm đều có **một bước lặng mang `F33` trên bàn đầy** ngay trước nó |
| `Cc30JackpotLadderTests` | `JackpotLadder.None` phải gọi đích danh; hàm dựng công khai vẫn từ chối danh sách rỗng |
| `Cc30LobbyTilesTests` | có ô sảnh ⇔ có quỹ |

## 11. Còn lại

- Lốc `F4` ở ảnh luật còn nói nó có thể biến thức ăn thành "biểu tượng đặc biệt ngẫu nhiên"; bản này chỉ biến thành thức ăn
  của con ăn nó. Thêm nhánh kia là đổi tỉ lệ trả ⇒ để sau, có số đo.
- Nút mua tính năng: nếu một bản client sau cắm nó vào, thêm một bậc phụ và một luật "vòng này mở lượt miễn phí"
  (HOP-DONG-KHUNG-LONG.md §10).
