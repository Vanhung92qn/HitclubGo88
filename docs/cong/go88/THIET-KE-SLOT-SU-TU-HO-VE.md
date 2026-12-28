# Thiết kế: Sư Tử Hộ Vệ (634) trên ngăn xếp slot cc30

Slot Ktek **bản v3 thứ ba** của dòng Hitclub + Go88 (sau 631 Nhịp Điệu Sân Cỏ và 632 Thỏ Ngố). Khảo sát họ: [`KHAO-SAT-KTEK.md`](KHAO-SAT-KTEK.md).
Danh mục việc phải chạm khi thêm một slot cc30: [`THEM-SLOT-KTEK.md`](THEM-SLOT-KTEK.md). Mẫu đi trước cùng biến thể dây:
Nhịp Điệu Sân Cỏ, [`THIET-KE-SLOT-NHIP-DIEU-SAN-CO.md`](THIET-KE-SLOT-NHIP-DIEU-SAN-CO.md).

| Mục | Nội dung | Gói |
|---|---|---|
| 1 | Quyết định | 1–4 |
| 2 | Luật thuần | 1 |
| 3 | Bàn, khối GigaBlox, Wild | 1 |
| 4 | Phiên và bước | 1 |
| 5 | Cược, hũ, tỉ lệ trả | 1 |
| 6 | Bảng DB | 2 |
| 7 | Can thiệp của admin | 1 (luật) · 4 (trang) |
| 8 | Sảnh, hũ công khai, lịch sử | 3 |
| 9 | Kiểm thử | 1 |
| 10 | Còn lại | — |

---

## 1. Quyết định

| Thứ | Giá trị | Nguồn |
|---|---|---|
| Mã chuẩn (gid) | **634** | phiếu 51 |
| Dịch vụ (`sId`) | `9775` | `GameConfig9775.ts` `GAME_ID` |
| Gói client | `ktek_slotv3_9775` | — |
| Ô sảnh | `kts_9775` | `hitclub.capturedLobby.json` |
| Cảnh | `g9775-VI` | phiếu 51, khớp ô sảnh |
| Biến thể dây | **C** — slot v3: khoá ngắn như B, sự kiện hũ tên `jud` | [`KHAO-SAT-KTEK.md`](KHAO-SAT-KTEK.md) §3.4 |
| Bàn trên dây | **6 cuộn × 8 hàng = 48 ô, luôn luôn** | `GameConfig9775.ts` `TABLE_FORMAT [8,8,8,8,8,8]`, `TOTAL_ROWS`, `TOTAL_COLUMNS` |
| Bàn người chơi **thấy** | 4 hàng dưới cùng ở lượt trả tiền, mỗi lượt quay lại thêm 1 hàng, tối đa 8 | `SlotSymbolModule9775.ts:401` `isVisionSymbol` |
| Đường trả | **40** ở bàn 4 hàng, +15 mỗi hàng ⇒ 40 · 55 · 70 · 85 · 100 | `GameConfig9775.ts` `LINE_NUMBER`, `PAY_LINE_MATRIX` (100 dòng) |
| Mệnh giá | 1 xu một đường của bàn ngắn ⇒ **40 xu một lượt**, không đổi khi bàn cao lên | `GameConfig9775.ts` `TOTAL_BET_CREDIT` |
| Mức cược | **13**, khoá `1`…`9`, `a`…`d`; mức phụ một, khoá `0` | ô sảnh đọc `9775_a_GRAND` … `9775_d_GRAND` |
| Hũ | **một GRAND mỗi mức cược**, khoá `9775_<mức>_GRAND` | `DEFAULT_TRIAL_JACKPOT`, `mucCuocJackpots` |

🔴 **Phiếu nói "không có tệp `GameConfig9775.ts`" — có.** Nó nằm ở cây script dùng chung
`Client/hitclub/assets/scripts/T481/GameConfig9775.ts` (707 dòng), không nằm trong gói `ktek_slotv3_9775`. Nhờ nó mà
không phải đọc cảnh `.fire`: toàn bộ 100 dòng `PAY_LINE_MATRIX`, số hàng, số cột, số đường và mầm hũ thử đều lấy thẳng
từ đó. Đã báo lead.

🔴 **Mức cược thứ 12 và 13 (`c`, `d`) là việc của tầng họ**, không phải của game này: `CoinBet` chỉ cho 11 mức
(V1000). Đã nới thành 13 trong gói dùng chung `948a79f16` + `V1080_cc30slot_thirteen_levels.sql`, lead gộp ở lượt 32.

## 2. Luật thuần (`backend/src/Games.Slots/GuardianLions/**`, không I/O)

**Ký hiệu** (`GuardianLionsSymbols`). Tám ký hiệu trả — mã client `"2"`…`"9"` theo thứ tự giá giảm dần — Scatter `"A"`,
Wild `"K"`.

🔴 **`SYMBOL_CONFIG` của client đặt tên sai so với bảng trả.** Nó gọi `"6"` là `highPay_4` và `"2"` là `BlueFire`, trong
khi `"6"` là một trong hai chất rẻ (2 xu cho chuỗi ba) còn `"2"` là ký hiệu đắt nhất (25 xu). Danh sách đó chỉ để **xếp
thứ tự hoạt ảnh** (`sortSymbols`); bảng trả dưới đây đọc từ `pl` của cả hai bản ghi và đối chiếu `9775_Info_9.png`.

**Bảng trả** (`9775_Info_9.png`), xu cho chuỗi 3 / 4 / 5 / 6:

| `"2"` sư tử đỏ | `"3"` sư tử tím | `"4"` sư tử ngọc | `"5"` sư tử nhạt | `"6"` cơ | `"7"` rô | `"8"` nhép | `"9"` bích | `"K"` Wild |
|---|---|---|---|---|---|---|---|---|
| 25/50/100/150 | 20/30/50/100 | 10/15/25/50 | 5/8/10/15 | 2/3/5/8 | 2/3/5/8 | 1/2/3/5 | 1/2/3/5 | —/—/—/200 |

**Đọc đường.** Đúng luật slot lớn dùng chung (`LinePays`, [`../../THIET-KE-SLOT-LON.md`](../../THIET-KE-SLOT-LON.md) §3):
từ cuộn 1 sang phải, Wild thay mọi ký hiệu trả và tự chạy chuỗi của nó, một đường trả một lần — lần tốt nhất.
Wild **không** thay Scatter.

🔴 **Thứ tự 100 đường là thứ tự của bàn.** Dòng 1–40 chỉ dùng hàng 4–7, 41–55 hàng 3–7, 56–70 hàng 2–7, 71–85 hàng 1–7,
86–100 hàng 0–7. Nhờ vậy bàn cao bao nhiêu thì chơi đúng **40 + 15×(hàng−4) đường đầu tiên**, và không đường nào chạm
hàng người chơi không thấy. `GuardianLionsRulesTests.The_lines_of_a_board_keep_to_the_rows_it_shows` giữ đúng điều đó,
kèm khẳng định dòng ngay sau dòng cuối **có** chạm cao hơn — nên không phải cắt bừa mà vừa khớp.

## 3. Bàn, khối GigaBlox, Wild

**Mọi cuộn đều được chia thành khối dọc.** Bản ghi của nhà cung cấp cho thấy cuộn **không** nằm trong nhóm GigaBlox chạy
3-3-2, 2-3-3 hoặc 1-3-3-1 và **không bao giờ có chuỗi bốn** (267 lần đặt ký hiệu trên 82 cột đo được), nên:

- các cuộn được chia thành **nhóm** từ trái sang phải; nhóm rộng N ≥ 2 là một **GigaBlox**, khối của nó rộng N và
  **cao N**; cuộn lẻ (N = 1) có khối cao **3**;
- 🔴 **mỗi bàn luôn có đúng một nhóm, và một bàn trong 26 có nhóm thứ hai** (bề rộng 2–6 theo trọng số, cuộn trái nhất
  theo trọng số riêng). Bàn **không** có nhóm nào làm client **ném lỗi ngay khi cuộn dừng**:
  `SlotTableModule9775.ts:147-152` `checkSoundReelStop` đọc `playSession.reelGigaMap[cuộn]` không kiểm null, mà bản đồ ấy
  chỉ được dựng khi khung có `rCgRl` (`GameDataStore9775v3.ts:39`). Bản ghi cũng vậy: 25 bàn một nhóm, 1 bàn hai nhóm,
  không bàn nào không có;
- khối đầu bắt đầu ở một trong các mốc còn phủ hàng 0 (−(cao−1) … 0), nên khối trên cùng có thể bị cắt cụt — nhóm 5 cuộn
  chạy 3-5, nhóm 6 cuộn chạy 2-6, nhóm 2 cuộn chạy 1-2-2-2-1, đúng như bản ghi;
- **một khối mang một ký hiệu**. Với nhóm N ≥ 2 client vẽ nó thành một hình lớn (`gGbI`); với cuộn lẻ người chơi thấy
  từng ô riêng, nên khối cao 3 của cuộn lẻ chỉ là cách rút ký hiệu, không lên dây.

⚠️ **Bề rộng nhóm trong bản ghi KHÔNG phải tần suất thật.** Bản ghi là phiên **hướng dẫn** của nhà cung cấp — bàn được
chọn để khoe game (26 bàn: rộng 2 có 14, rộng 3 có 9, rộng 4 có 2, rộng 5 và 6 mỗi thứ một; một bàn trả 25 triệu). Trả theo
tần suất ấy thì tỉ lệ trả vượt 200 %. Vậy hình dạng khối đọc từ bản ghi, còn **trọng số bề rộng là chỗ tự chọn**, đặt theo
phép đo 95 % (§5).

**Scatter.** Một khối của **nhóm rộng đúng 2** có thể là Scatter (4 ô, hoặc 2 ô nếu bị cạnh cắt); một cuộn lẻ có thể
mang **một** Scatter trên một ô. 🔴 Nhóm rộng hơn không bao giờ mang Scatter: cả bốn khối Scatter trong bản ghi đều của
nhóm 2, và nhóm 6 sẽ thả 36 Scatter một lúc — cả vòng quay miễn phí trong một nhát.

🔴 **Ở lượt trả tiền và lượt quay lại, Scatter không bao giờ nằm ngoài khung nhìn** (khối Scatter phải nằm trọn trong
khung). Hoạt ảnh của client quét cả 48 ô tìm Scatter (`parseScatterList`) còn phần tính thắng chỉ đếm khung nhìn, nên
một Scatter ở hàng bị che sẽ bay vào sư tử mà không cộng gì.

**Wild.** Wild **không có trên vòng quay**: không một ô `mx0` nào của 26 khung đã ghi là `"K"`. Nó chỉ đến từ sư tử bên
phải, biến **cả khối** thành Wild (`Info_2.png`: "biến bất kỳ biểu tượng nào thành WILD, ngoại trừ Scatter. Biểu tượng
GigaBlox cũng có cơ hội được biến đổi"). Sư tử làm việc này nhiều hơn hẳn trong vòng quay miễn phí: khung 0 (lượt trả
tiền) không có Wild nào, cả 25 khung miễn phí đều có.

## 4. Phiên và bước

| Bước | Lệnh | Bàn | Việc |
|---|---|---|---|
| Quay trả tiền | `ng` | 4 hàng, 40 đường | mở phiên |
| Quay lại | `rg` | +1 hàng, +15 đường | thưởng cho lượt vừa trả tiền |
| Quay miễn phí | `fg` | 8 hàng, 100 đường | vòng quay miễn phí |

**Chuỗi quay lại** (`Info_8.png`). Lượt trả tiền **trả được bất cứ gì** thì được một lượt quay lại, bàn cao thêm một
hàng. Lượt quay lại trả được nữa thì lại thêm một. Chuỗi dừng khi một lượt không trả gì, **hoặc** khi bàn đã đủ 8 hàng —
client chỉ nới tối đa 4 hàng (`NormalGameDirectorModule9775.ts:138`, `Math.min(s, 4)`).

**Mở vòng quay miễn phí** (`Info_4.png`). Một lượt của chuỗi cho thấy **5 Scatter trở lên trong khung nhìn** thì vòng
quay miễn phí được mở; chuỗi vẫn chạy nốt. Sư tử bên trái **gom Scatter của cả chuỗi**, và số lượt miễn phí bằng tổng
đã gom.

**Trong vòng quay miễn phí.** Bàn 8 hàng, 100 đường. Sư tử được **đổ về 0** khi vòng mở, rồi gom lại từ đầu. Mỗi Scatter
trong một lượt miễn phí: **+1 lượt** và **+1 nấc** trên thanh. Hệ số của bảng theo số đã gom
(`ProgressBarFree9775.ts:12` `[0, 2, 6, 12, 20]`, `Info_6.png`):

| Đã gom | 0–1 | 2–5 | 6–11 | từ 12 |
|---|---|---|---|---|
| Hệ số | ×2 | ×3 | ×5 | ×10 |

Hệ số của một lượt đọc **sau khi** cộng Scatter của chính lượt đó — bản ghi: `tScC` 0 → 2 đi cùng `mul` 3.

🔴 **Hệ số nhân theo từng ô, không theo cả bảng.** `muliF` liệt kê từng ô mang huy hiệu; một đường trả chỉ được nhân khi
huy hiệu nằm **trên chuỗi đã trả**, huy hiệu ở xa hơn trên cùng đường đó không tính. Khung 7 của bản ghi trả 57 đường,
trong đó có đường ×5 và có đường ×1 — nên "luôn nhân" hay "không bao giờ nhân" đều không qua được bài kiểm.

**Số huy hiệu mỗi lượt: hai đơn vị, một phần ba số lượt là ba.** Một đơn vị rơi vào một khối của bàn, bốc đều trong tất
cả các khối: khối của nhóm GigaBlox là **một biểu tượng trên màn hình** nên mang huy hiệu **trọn khối**, còn dải của cuộn
lẻ được vẽ thành từng ô riêng nên chỉ **một ô** của nó mang. Bản ghi đọc được cả ba điều: 25 lượt miễn phí mang 59 đơn
vị, 9 lượt có đơn vị thứ ba (36 %, đúng một phần ba); 14 đơn vị là trọn một khối GigaBlox và 45 là một ô lẻ — 14/59 đúng
bằng phần mà một lần bốc đều trong các khối cho; hai đơn vị rơi cùng một cuộn lẻ là chuyện thường, và khung 6 có hai ô
cùng **một dải** (cuộn 1, hàng 0 và hàng 2), nên không có luật nào cấm bốc trùng cuộn. Khung 15 đánh dấu cả 48 ô vì bàn
hôm đó chỉ gồm hai khối 6×6 và 6×2.

⚠️ **Một khung lệch**: khung 10 đánh dấu 12 trên 15 ô của khối. 24 khung còn lại đều trọn khối, nên ta theo số đông và
ghi lại chỗ lệch ở đây. Số đơn vị là **chỗ tự chọn** — hình luật không nói — nên nó được chọn cho tỉ lệ trả 95 % (§5).

**Hũ.** Scatter thứ **20** mà sư tử gom được trong vòng quay miễn phí thì **đổ GRAND** của mức cược ra. Sau đó không
Scatter nào rơi nữa và vòng chơi nốt số lượt còn lại (`Info_6.png`; bản ghi: nổ ở khung 21, còn 4 lượt chơi tiếp).

## 5. Cược, hũ, tỉ lệ trả

**Thang cược (13 mức).** Xu: 25 · 50 · 75 · 125 · 250 · 500 · 750 · 1.250 · 2.500 · 5.000 · 7.500 · 12.500 · 25.000
⇒ một lượt 1.000 … 1.000.000. Mức 4 (`bId` "40", xu 125, lượt 5.000) là mức của bản ghi, và được chứng minh bằng khung
15: bàn biến thành Wild toàn bộ trả 25.000.000 = 100 đường × 200 xu × ×10 × 125.

**Nút Mua vòng miễn phí (Buy Feature): 360 xu, bằng 9 lượt thường.** Client có nút này
(`GameConfig9775.ts:572 HAS_BUY_FEATURE = true`; cảnh chơi `g9775L.fire` có 7 chỗ cắm `BuyFeatureModule` và một
`9775_Btn_Buy`). Không có lệnh riêng: nút gửi **một lệnh quay bình thường** với `bId` = khoá mức cược + khoá phụ
`"1"` — "41" ở mức 4 (`T259/BuyFeatureConfig.ts` PREFIX_EXTRA_BET, `slotlib.js:5375-5393` makeScriptBuyFeatureSpin,
`:9838` sendBuyFeatureSpin chính là triggerSpinRequest) — nên bậc phụ **1** của thang cược là lượt mua: 360 xu thay vì 40.

- **Mua được cái gì**: đúng vòng miễn phí mà game vẫn tự mở. Lượt trả tiền của nó được rút **như mọi lượt khác** rồi
  rút lại tới khi hiện đủ 5 Scatter (`GuardianLionsSpin.DrawBought`) — không phải bàn riêng, không trọng số riêng. Khoảng
  **1 lượt trả tiền trong 72** họt điều kiện đó; 100.000 lần mua, lần tốn nhất rút 831 bàn (trần `SpinChooser.LosingDraws`
  10.000).
- **Giá đo ra**: chuỗi mua trả trung bình **333,5 xu** (đường của chính lượt đó 3,2 · lượt quay lại 9,4 · vòng miễn phí
  321,0), nổ GRAND **1 lần trong 8.300 lần mua**. Với 360 xu cược thì hũ thêm 3,6 xu tiền góp + 4,8 xu phần mầm
  ⇒ **(333,5 + 8,4) / 360 = 95,0 %**. Số này đo trên chính 28.000 chuỗi của lượt đo 2 triệu lượt ở trên mà lượt trả tiền
  của chúng đã mở vòng — đúng phân phối mà `DrawBought` rút (`GuardianLionsRtpTests`).
- **Dây**: `exD.eb` = `"0;1,1;9"` — **hệ số nhân** của cược thường, không phải số xu, vì client tính giá bằng
  `extraBets["1"] × mainBets[betKey]` (`slotlib.js:2496-2498`). Bội số **nguyên** (9) để ví client và sổ không bao giờ
  lệch. 🔴 Thiếu `eb` thì popup lấy giá bằng **một lượt thường** (`extraBets["1"] || 1`), trừ ví rồi lệnh bị từ chối.
  `exD.mb` chỉ một dòng một **bậc cược** (13 khoá), không phải một dòng mỗi cặp (bậc × bậc phụ).
- **Sổ và lịch sử**: tiền cược của lượt mua là xu × 360, tự nhiên từ `CoinBet.TotalBet`; hũ cũng góp 1 % của số đó.

**Mầm hũ = 1.000 lần tiền cược của chính mức đó** (40.000 xu). Đúng trong **cả hai** bản ghi: VND `bId` "40" mầm
5.000.000 trên lượt 5.000; USD cùng mức mầm 2.000 trên lượt 2.00.

**Tỉ lệ góp: 100 phần vạn — 1 %** của mỗi lượt trả tiền (`GuardianLionsGame.Pools`), đọc thẳng từ bản ghi: quỹ
`9775_4_GRAND` trong phiên đứng ở **5.000.050**, hơn mầm đúng **50** xu = 1 % của một lượt 5.000 mà phiên đã chơi.

**Tỉ lệ trả: 95,16 %, tính cả hũ** — `GuardianLionsRtpTests`, 2.000.000 lượt trả tiền ở mức cược 4, hạt giống 97_75_634,
pool giữ đúng như kho giữ (mầm 40.000 xu, góp mỗi lượt, nổ thì trả trọn rồi gieo mầm lại).

| Thành phần | Phần của tiền cược |
|---|---:|
| 40 đường của lượt trả tiền | 0,2787 |
| mọi lượt quay lại | 0,3632 |
| mọi lượt miễn phí (không kể hũ) | 0,2921 |
| hũ đã trả (góp + mầm) | 0,0176 |
| **tổng** | **0,9516** |

Nhịp chơi đo được: một vòng quay miễn phí mỗi **31 chuỗi trả tiền** (64.181 vòng), mỗi vòng trung bình **7,8 lượt**;
**0,79 lượt quay lại** trên mỗi lượt trả tiền; GRAND đổ ra **16 lần**, tức khoảng **một lần mỗi 125.000 lượt** — mầm
40.000 xu thêm khoảng nửa điểm vào phần hũ, bên cạnh một điểm của tiền góp.

⚠️ **Nhiễu giữa các lượt đo**: đổi trọng số là đổi cả dòng ngẫu nhiên, nên hai lượt đo cạnh nhau lệch tới ±0,004 ở phần
miễn phí và ±0,002 ở phần hũ (số lần nổ 8–18 trên 2 triệu lượt). Dải của bài đo đặt rộng theo đó, không ghim vào số đo.

**Bộ số đã chọn** (`GuardianLionsReels`):

| Số | Giá trị |
|---|---|
| Trọng số bề rộng nhóm (2…6) | `1.000, 142, 20, 5, 2` |
| Trọng số cuộn trái nhất của nhóm (0…4) | `19, 30, 25, 20, 15` |
| Nhóm thứ hai | 1 bàn trong 26 |
| Trọng số ký hiệu `"2"`…`"9"` | `2, 4, 8, 18, 38, 38, 78, 78` |
| Khối cao của cuộn lẻ | 3 |
| Scatter: khối nhóm-2 / cuộn lẻ, lượt trả tiền | 8/200 · 14/200 |
| Scatter: khối nhóm-2 / cuộn lẻ, lượt miễn phí | 1/200 · 1/33 |
| Sư tử biến Wild: lượt trả tiền / lượt miễn phí | 4/1.000 · 22/1.000 |
| Đơn vị mang huy hiệu mỗi lượt miễn phí | 2, thêm đơn vị thứ ba 1/3 số lượt |

**Cách chọn.** Khách quan duy nhất là bảng trả, 100 đường và các nấc thanh (đều từ client / bản ghi). Những thứ còn lại
là của máy chủ — client không giữ vòng quay nào — nên chúng được chọn theo thứ tự sau, mỗi bước đo lại:

1. **Trọng số bề rộng nhóm.** Đây là cần gạt mạnh nhất: một nhóm GigaBlox rộng ≥ 3 bắt đầu từ cuộn 1 làm **mọi đường**
   khớp ba ô đầu, nên bàn trả gấp nhiều lần. Bản đầu (nhóm rộng thường xuyên) cho tỉ lệ trả **274 %**. Chốt lại ở
   `[1.000, 142, 20, 5, 2]` (bảng trên): gần 87 % số bàn là một nhóm rộng 2, 12 % rộng 3, còn lại hiếm. Bảo đảm mỗi bàn
   một nhóm (§3) một mình nó đưa tỉ lệ trả lên **224 %** nếu giữ trọng số cũ, nên cả bảng được đặt lại. Thang 1.000 để
   một nấc của bề rộng 3 chỉ đổi tỉ lệ trả khoảng 0,001 — đủ mịn, vì đây là nấc cả tỉ lệ trả lẫn mật độ nhóm nhạy nhất
   với nó.
2. **Trọng số ký hiệu**, lệch hẳn về hai chất rẻ, để kỳ vọng của chuỗi ba hạ xuống.
3. **Scatter của lượt trả tiền**, chọn cho số vòng quay miễn phí.
4. **Wild của vòng quay miễn phí**, chọn cho phần trả của vòng — cần gạt mạnh thứ hai (chỉ đổi riêng nó đã đưa phần miễn
   phí từ 0,21 lên 0,58).
5. **Scatter của vòng quay miễn phí**, chọn cho **số lần nổ hũ**. 🔴 Đây là chỗ nhạy nhất: mỗi Scatter vừa cộng nấc vừa
   cộng một lượt, nên nếu trung bình mỗi lượt miễn phí có gần 0,5 Scatter thì vòng quay gần như không bao giờ tắt và
   16 % số vòng chạm 20 Scatter — đo ra hũ chiếm **73 %** tỉ lệ trả. Mầm 40.000 xu buộc hũ phải nổ thưa hơn **một lần
   mỗi khoảng 100.000 lượt** thì phần hũ mới nằm trong 1–2 %.
6. **Số đơn vị mang huy hiệu** (2 hoặc 3) giữ nguyên như bản ghi; nó không phải cần gạt để cân, mà là ràng buộc. Sửa
   đơn vị của cuộn lẻ từ trọn dải 3 ô xuống **một ô** — đúng bản ghi — hạ tỉ lệ trả **2,2 điểm**, bù lại ở bước 1.

Đã ghi tên vào `Cc30Slots.All` ở gói khung (gói 2), không sớm hơn:
`Cc30LobbyTilesTests.Every_version_of_the_family_has_one_tile` đòi mỗi bản của họ có đúng một ô sảnh, mà ô sảnh cần
`KeyOf` của khung — ghi tên ở gói 1 thì main đỏ giữa chừng. Luật ở gói này đứng một mình được: bài kiểm dựng thẳng `GuardianLionsGame`.

## 6. Bảng DB

Không bảng mới: game dùng trọn `game.cc30_slot_pool`, `game.cc30_slot_session`, `game.cc30_slot_step`,
`game.cc30_slot_carry` của họ, loại tài khoản `Cc30SlotJackpot` (AK 67) và loại tham chiếu `Cc30SlotSession` (RK 25).
Không xin AK / RK mới.

Di trú của game: **V1081** — 13 dòng pool, một dòng `game.session_game`, công tắc `game.game_switch` **đóng**
(lead mở sau khi triển khai).

## 7. Can thiệp của admin ([`../../TINH-NANG-CHO-PHEP.md`](../../TINH-NANG-CHO-PHEP.md))

| Lệnh | Việc |
|---|---|
| Hũ | lượt trả tiền mở vòng quay miễn phí, và mọi lượt miễn phí của vòng đó rút tới khi sư tử đủ 20 Scatter rồi đổ GRAND |
| Vòng quay miễn phí | 5 Scatter, vòng mở |
| Không gì | lượt không trả gì, không gom gì — **không hợp với lượt mua**, nằm chờ lượt thường |

Lệnh hũ **chắc chắn nổ**: mỗi lượt miễn phí bị ép rút lại tới khi có ít nhất một Scatter, mà mỗi Scatter cũng cộng một
lượt — nên vòng không thể tắt trước khi sư tử đầy.

Tỉ lệ thua tự động (`AutoLoseBp`) rút lượt "không gì" như mọi bản cc30 khác.

**Lượt mua (bậc phụ 1) và hai cần gạt này:**

- Lệnh **"không gì"** không **hợp** với lượt mua (`Fits` trả false) — nó **nằm chờ** lượt thường kế tiếp chứ không bị
  tiêu mất trên một lượt đã trả tiền cho vòng miễn phí. Hai lệnh kia (hũ, vòng miễn phí) hợp với cả hai bậc phụ.
- 🔴 **Thua tự động VẪN đọc lượt mua**, nhưng không lấy đi vòng đã mua: vòng **vẫn mở và vẫn chạy**, còn phiên mang cờ
  **yên lặng** (`GuardianLionsSession.Silent`) — mọi lượt quay lại và mọi lượt miễn phí của nó không trả gì, không
  Scatter nào ⇒ không thêm lượt, không nổ hũ. Cờ nằm trong **trạng thái phiên**, không khung nào của client mang nó — người
  chơi thấy một vòng miễn phí bình thường đen đủi. Chỉ còn đường của chính lượt mở (phải hiện 5 Scatter) là trả tiền,
  nên phiên mua luôn trả dưới giá (`GuardianLionsRulesTests.Auto_lose_leaves_a_bought_round_open_and_silent`: 2.000
  phiên, `AutoLoseBp` = 10.000, tổng trả dưới 5 % tiền cược).

## 8. Sảnh, hũ công khai, lịch sử

Ô sảnh `kts_9775` đã có sẵn trong `hitclub.capturedLobby.json` (`sceneName` `g9775-VI`, `icon` `icon_sutuhove`,
`jackPotType` "Mini", `new: true`), và `configJackpotsNode.mucCuocJackpots` tab 0–3 đọc `9775_a_GRAND` … `9775_d_GRAND`.
🔴 `JackpotConfigManager.ts` của client **không** có mục nào cho 9775, nên `jackpotConfig.json` của ta phải cấp một mục.

Lịch sử cược: `SimmsJsonRest.AllGamesHistory`, `HistoryRounds`, như mọi slot cc30 (gói 3).

## 9. Kiểm thử

| Bài | Giữ gì |
|---|---|
| `GuardianLionsRecordedTests` | **phát lại trọn phiên 26 bước của nhà cung cấp**: từng đường, từng số tiền, `fRe` · `fta` · `tScC` · `mul` · `fa`, và hũ nổ đúng ở Scatter thứ 20 với 4 lượt còn lại chơi tiếp |
| `GuardianLionsRulesTests` | thứ tự 100 đường theo bàn · mọi ô thuộc đúng một khối · Scatter không bao giờ ngoài khung ở lượt trả tiền · chuỗi quay lại và trần 8 hàng · các nấc thanh · lệnh admin · trang admin chỉ thấy hàng người chơi thấy · vòng đo chạy đúng cái game chạy |
| `GuardianLionsRtpTests` | 95 % tính cả hũ, kèm từng thành phần |

Bài phát lại là bài **không thể bịa ra**: nó đóng đinh bảng trả theo mã ký hiệu của client, thứ tự 100 đường, hệ số
nhân **theo từng đường**, các nấc thanh đọc sau khi cộng Scatter của chính lượt đó, và mốc nổ hũ.

## 10. Trang quản trị (gói 3)

Một mục `634` trong [`../../../backend/src/Platform.Admin/web/src/cc30Slots.ts`](../../../backend/src/Platform.Admin/web/src/cc30Slots.ts) là đủ: trang riêng dưới **Chỉnh cầu**, hàng ở **Auto thua**
và tên + huy hiệu trên mọi trang mục Slot tự có ([`THEM-SLOT-KTEK.md`](THEM-SLOT-KTEK.md) §6). Không thêm endpoint nào.

- **Ảnh**: 12 tệp chép nguyên byte vào `backend/src/Platform.Admin/web/public/cc30/634/`, kèm `SOURCES.md` ghi cả chuỗi
  mã → frame → uuid → tệp. Ký hiệu trên cuộn là **spine** (`SymbolPrefab9775.prefab` có 5 `sp.Skeleton`), nhưng không phải
  cắt `9775_Info_9.png` như §9 của bản nháp đoán: **hai** prefab của bundle (`SymbolHistoryPrefab9775`, `SymbolPrefab9775`)
  đều giữ một mảng `symbolSfList` khoá theo `symbolCode`, trỏ cùng một bộ ảnh phẳng `_6x6` 300×300 — chính bộ mà client vẽ
  ở lịch sử cược. Huy hiệu hệ số (`Marks`) là `Board_Multiply` của `BetHistory.prefab`.
- **e2e**: một mục `634` trong bảng `VERSIONS` của [`../../../e2e/cc30slot-admin.mjs`](../../../e2e/cc30slot-admin.mjs); kịch bản chạy nguyên si với `E2E_CC30_GAME=634`.
  Lượt 28/12 trên Hitclub: **PASS 20/20** (13 quỹ đúng mầm, ba lệnh đúng thứ tự, một lệnh đặt rồi huỷ, auto thua 5 % rồi 0 %).
  Bước lưới nói "chưa ai chơi" vì chạy một mình; chạy chung ngăn xếp với pha chơi thử của gói 4 thì **PASS 21/21**, bước lưới
  xanh trên cả hai cổng (§11).

## 11. Bài chơi thử trên client thật (gói 4)

[`../../../e2e/genb-guardianlions-flow.mjs`](../../../e2e/genb-guardianlions-flow.mjs) — pha `guardianlions-flow` của [`../../../e2e/genb-local.mjs`](../../../e2e/genb-local.mjs), cộng một dòng `{ game: 634, tile: 'kts_9775' }`
vào `GAMES` của [`../../../e2e/genb-reenter-flow.mjs`](../../../e2e/genb-reenter-flow.mjs). Chạy trên bản client **đang phát hành** (`Client/_build/<cổng>-2712z/web-mobile`): 634 không
cần bản client mới.

**33 dòng: 22 bước + 8 phép kiểm cuối + 1 phép kiểm ảnh ký hiệu** — bấm bằng chính `clickEvents` của prefab, đối chiếu khung cc30
với sổ cái:

1. Công tắc 634 mở trên DB của lượt chạy, 13 quỹ GRAND đúng mầm (V1081) · ô sảnh `kts_9775` mang **4 khoá hũ** trong khung
   `10000`/`JsKt`, mỗi khoá = quỹ của bậc cược đó.
2. Vào từ ô sảnh: `jg` trả `exD.mb` = thang 13 bậc, `exD.eb` = hai bậc mua, `exD.ed` = ngưỡng thắng lớn, ví = số dư sổ cái ·
   **mọi thứ người chơi phải thấy** kiểm theo cả **dây node cha** (bàn, nút quay, ví, cược + credit, thanh hũ, nút Mua, cài đặt,
   nút ra) · `jud` trả đủ 13 quỹ.
3. Một lượt quay admin ép **trả 0 xu**: `ng {bId:"10"}` trả khung `state-updated` **phẳng 48 ô** · hai lượt máy tự quay, mỗi lượt
   chơi hết chuỗi quay lại + miễn phí của nó.
4. **Vòng miễn phí theo lệnh, cắt ngang giữa chừng**: đóng băng trang ngay sau lượt miễn phí đầu, tải lại trang, **về sảnh rồi vào
   lại** — khung vào lại mang ván đang mở làm bản khôi phục (số lượt còn lại, bàn đang đứng và bàn trước đó) — rồi chơi nốt.
5. **Nút Mua**: popup hiện giá **9.000** (= `eb` khoá `"1"` × 9 lượt cược thường), xác nhận → `ng {bId:"11"}`.
6. Nổ **GRAND** theo lệnh: dây báo đúng số sổ cái giữ, quỹ trả rồi về mầm · lịch sử cược + chi tiết + tab kế · lịch sử hũ · nút về
   sảnh · **sổ cái**: mọi giao dịch của họ tổng bằng 0, số dư = vốn ban đầu − tổng cược + tổng thắng.

**Lượt cuối 28/12, cả hai cổng đạt** (`PASS genb hitclub-guardianlions-flow`, `PASS genb go88-guardianlions-flow`), chạy chung
ngăn xếp với `cc30slot-admin` ⇒ trang quản trị **PASS 21/21**, kể cả bước lưới (6 phiên, mỗi phiên vẽ đúng lưới server gửi và ảnh
tải được). Đối soát của worker sạch, lượt bắt kịp của vận hành sạch. Số đo của lượt Hitclub:

| Hạng mục | Số đo |
|---|---|
| Lượt mua | `ng {bId:"11"}` cược **9.000**, bước trả `fg 5, fta 5` ⇒ 5 lượt miễn phí, 0 quay lại, 7 lần chạm; ván số 5 trong sổ: `totalBet 9000`, `won 9775`; ví 5.013.375 → 5.014.150 |
| Vòng nổ hũ | **30 lượt miễn phí + 1 quay lại, 40 lần chạm**; nổ 1.000.140 = quỹ 1.000.130 + phần của lượt 10; quỹ về mầm 1.000.000; ván thắng 1.056.240 qua **32 phiên bản** |
| Sổ cái | 6 ván, cược 14.000 (trong đó mua 9.000), trả 1.083.390, 5.000.000 → 6.069.390, **0 giao dịch lệch** |
| Ảnh ký hiệu | **10/10 tên** ký hiệu đứng trên bàn vẽ đúng ảnh của mình, soi trên 214.740 ô (Go88: 252.540 ô) |

### Năm điều của client 9775 mà bài chơi thử tìm ra

1. 🔴 **`TotalLineLabel` bị TẮT** (`active: false`) ở bản này: bàn mọc từ 40 lên 100 đường nên client hiện `TotalCreditLabel`
   ("40 CREDITS") thay cho số đường. Bài không đòi thấy node đó (ghi `demanded: false`), và đòi thấy `TotalCreditLabel`.
2. 🔴 **`DenomLabel` là XU một đường, không phải credit**: bậc 1 hiện `25`, còn `40` là credit một lượt (40 đường của bàn ngắn).
   Nhầm hai số này thì cả thanh cược lẫn dòng lịch sử đều sai.
3. **Nhãn tiền có dạng ngắn**: ô cược hiện `1K` cho 1.000. Bài đọc cả hai dạng (`moneyShown`) cho mọi nhãn tiền.
4. 🔴 **`"E"` là ô RỖNG của client** (`GameDataStore9775.ts` dựng hàng bằng `Array(6).fill("E")` rồi đọc lại thành `null`), không phải ký hiệu
   thứ 11. Phép kiểm ảnh coi `"E"` và ô trống của khối GigaBlox là "không ảnh mới đúng".
5. **Dòng lịch sử cược KHÔNG có cột xu**: prefab bản này để trống nhãn `betDenom` của ô dùng chung (T307) ⇒ đọc ra `null`.
   Server vẫn gửi `betDenom`; xu chỉ chứng minh được ở thanh cược.

Hai cạm bẫy khi chạy: vòng nổ hũ là **vòng dài nhất của cả nhóm Ktek** (mỗi lượt miễn phí ép ít nhất một Scatter, mà mỗi Scatter
lại cho thêm một lượt) nên hạn của bước đó để **1.200 s**; và lượt quay nào cũng có thể còn nợ quay lại trước khi mở vòng miễn
phí, nên bước đóng băng phải đi **từng bước** tới khi `s = 2` và `fRe > 0`.
