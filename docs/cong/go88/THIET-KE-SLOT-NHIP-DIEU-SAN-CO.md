# Thiết kế: Nhịp Điệu Sân Cỏ (631) trên ngăn xếp slot cc30

Slot Ktek thứ hai của dòng Hitclub + Go88, và **bản slot v3 đầu tiên**. Khảo sát họ: [`KHAO-SAT-KTEK.md`](KHAO-SAT-KTEK.md).
Danh mục việc phải chạm khi thêm một slot cc30: [`THEM-SLOT-KTEK.md`](THEM-SLOT-KTEK.md). Mẫu đi trước: The Witcher,
[`THIET-KE-SLOT-WITCHER.md`](THIET-KE-SLOT-WITCHER.md).

| Mục | Nội dung | Gói |
|---|---|---|
| 1 | Quyết định | A–F |
| 2 | Luật thuần | B |
| 3 | Phiên và bước | B |
| 4 | Cược, hũ, tỉ lệ trả | B |
| 5 | Bảng DB | D |
| 6 | Can thiệp của admin | B (luật) · E (trang) |
| 7 | Danh sách hũ công khai | C |
| 8 | Trang quản trị | E |
| 9 | Lịch sử | C |
| 10 | Đối soát và nén | D |
| 11 | Kiểm thử | B |
| 12 | Còn lại | — |

---

## 1. Quyết định

| Thứ | Giá trị | Nguồn |
|---|---|---|
| Mã chuẩn (gid) | **631** | phiếu 47 |
| Dịch vụ (`sId`) | `9710` | `GameConfig9710.ts:10` `GAME_ID` |
| Gói client | `ktek_slotv3_9710` | — |
| Ô sảnh | `kts_9710` | `jackpotConfig.json` |
| Cảnh | `g9710-VI` | phiếu 47 |
| Biến thể dây | **C** — slot v3: khoá ngắn như B, sự kiện hũ tên `jud` | [`KHAO-SAT-KTEK.md`](KHAO-SAT-KTEK.md) §3.4 |
| Bàn | 5 cuộn × 4 hàng, **20 đường cố định** | `GameConfig9710.ts:14-15` `TABLE_FORMAT`, `LINE_NUMBER` |
| Mệnh giá | 1 xu một đường ⇒ **20 xu một lượt** | như trên |
| Mức cược | **10**, khoá `1`…`9`, `a`; mức phụ một, khoá `0` | `bId` "70" của bản ghi; 10 khoá hũ |
| Hũ | **một GRAND mỗi mức cược**, khoá `9710_<mức>_GRAND` | `GameConfig9710.ts:76-85` |

Lớp đường cố định dùng chung (`LineTable`, `PayLineWin`) là **gói A**, đã lên main và đang chạy cho cả chat 39, 41, 45, 46.

🔴 **Phiếu nói "ba bậc hũ" — mã client nói một.** `DEFAULT_TRIAL_JACKPOT.VND` chỉ có `9710_1_GRAND` … `9710_a_GRAND`,
mỗi mức cược đúng một pool GRAND, không có MINI / MINOR / MAJOR. Ô sảnh cũng đọc một khoá (`9710_a_GRAND`).
Theo CLAUDE.md §5 (mã nguồn thắng tài liệu): làm **một bậc, mười pool**. Đã báo lead.

## 2. Luật thuần (`backend/src/Games.Slots/PitchRhythm/**`, không I/O)

**Ký hiệu** (`PitchRhythmSymbols`). Mười ký hiệu trả — mã client `"2"`…`"9"`, `"J"`, `"Q"` theo thứ tự giá giảm dần —
Scatter `"A"`, sub wild `"K"`, và ba **Linh Vật** `"K1"` (Maple, cuộn 1), `"K2"` (Zayu, cuộn 3), `"K3"` (Clutch, cuộn 5).

🔴 Ba ký hiệu rẻ nhất **vẽ là K, Q, J nhưng mã là `"9"`, `"J"`, `"Q"`** — chữ trên hình không khớp chữ của mã. Cả ba trả
bằng nhau nên không đồng tiền nào phụ thuộc vào chỗ này; việc ghép hình vào mã là của trang quản trị (gói E), đọc thẳng
từ sprite của gói client.

**Bảng trả** (`9710_Info_6.png`), xu cho chuỗi 3 / 4 / 5:

| `"2"` áo đỏ | `"3"` găng | `"4"` giày | `"5"` thẻ đỏ | `"6"` bình nước | `"7"` còi | `"8"` chữ A | `"9"` | `"J"` | `"Q"` | Linh Vật |
|---|---|---|---|---|---|---|---|---|---|---|
| 20/40/80 | 15/30/50 | 8/15/30 | 5/8/15 | 3/6/12 | 2/5/8 | 2/5/8 | 1/2/5 | 1/2/5 | 1/2/5 | —/—/100 |

**Đọc đường.** Mọi wild — ba Linh Vật và sub wild — gộp về **một mã wild** trước khi đọc (`PitchRhythmSymbols.Fold`), nên
`LinePays` chỉ biết một wild đúng như nó được viết. Một đường toàn wild trả 100 xu và được **kể dưới mã mà ô đầu tiên thật
sự mang** — bản ghi thật viết `"2;5;3500000.0000;K1;7.0"`.

**Linh Vật.** Một Linh Vật rơi là **phủ kín cuộn của nó** (`mx0`). Cấp 0–3; cấp đọc ra ba chức năng:

| Cấp | 0 | 1 | 2 | 3 |
|---|---|---|---|---|
| Maple — nhân thắng đường | ×2 | ×3 | ×5 | ×7 |
| Zayu — thưởng nóng (lần tổng cược) | 1 | 3 | 5 | 7 |
| Clutch — số sub wild rải ra | 1 | 2 | 3 | 5 |

Cấp lên **bằng số Scatter của chính lượt đó**, cho mỗi Linh Vật có mặt, trần 3. Trong **trò chơi thường** cấp không tích:
nó đúng bằng số Scatter của lượt (nên tối đa 2). Trong **vòng miễn phí** cấp tích từ 0 khi vòng mở và cộng dồn — chỉ ở đó mới
tới cấp 3 (`9710_Info_4.png`). Một Linh Vật **không rơi thì không làm gì**, dù cấp nó đang cao: bản ghi bước 3 và bước 6 có
`wFi` cấp 1 mà `mul` = 1 và không có `iCa`.

**Sub wild.** Clutch rải sub wild `"K"` lên các ô không phải wild và không phải Scatter (`mx` = `mx0` cộng chúng). Đường đọc
trên `mx`.

**Thanh 5 điểm** (`9710_Info_3.png`). Ở trò chơi thường, mỗi Scatter cộng một điểm vào thanh. Thanh là **của người chơi, theo
từng mức cược** và được đọc / ghi trong **cùng giao dịch với lượt quay** (`Cc30SlotCarries`), nên điểm tích ở mức rẻ không
tiêu được ở mức đắt. Điểm thứ năm tiêu thanh ngay: một Linh Vật mà lượt đó **chưa** rơi được rải vào, phủ kín cuộn của nó, và
một Scatter của lượt nâng nó lên cấp 1 — đúng câu "1 Mascot Wild và 1 Scatter". Lượt **mở vòng miễn phí không nuôi thanh**:
hai Scatter của nó đã đi vào vòng.

**Vòng miễn phí.** Hai Scatter ở trò chơi thường ⇒ **7 lượt**; cấp ba Linh Vật đặt lại về 0. Hai Scatter trong vòng ⇒ **+2 lượt**.

**Hũ** (`9710_Info_5.png`). **Ba Linh Vật cùng rơi một lượt khi cả ba đang ở cấp 3** ⇒ nổ hũ, và **vòng miễn phí dừng ngay**:
số lượt còn lại bị bỏ. Vì cấp 3 chỉ tới được trong vòng miễn phí, hũ không bao giờ nổ ở trò chơi thường.

## 3. Phiên và bước

Một phiên mở bằng lượt trả tiền (`ng`), rồi mỗi lượt miễn phí là một bước `fg`. Trạng thái giữa hai bước là
`PitchRhythmSession`: lượt trả tiền, thanh điểm sau nó, số lượt miễn phí còn lại và tổng, cấp ba Linh Vật, tiền vòng miễn phí
đã trả, và cờ `Forced` của lệnh admin. `Cc30SlotStep.Carry` ghi thanh điểm; `Cc30SlotStep.Pop` báo hũ.

## 4. Cược, hũ, tỉ lệ trả

**Thang cược.** Xu mỗi mức: 50 · 100 · 250 · 500 · 1.000 · 2.500 · 5.000 · 10.000 · 25.000 · 50.000 ⇒ tổng cược
1.000 … 1.000.000. Chứng minh từ bản ghi: `bId` "70" (mức 7), `iCa` 300.000 = 3 lần tổng cược ⇒ tổng cược 100.000; và
`"Q"` ba ô trả 5.000 ⇒ xu mức 7 = 5.000.

**Hũ.** Một GRAND mỗi mức cược, mầm **10.000 xu của chính mức đó**, nuôi **1 % mỗi lượt trả tiền** (100 phần vạn). Mười giá trị
`DEFAULT_TRIAL_JACKPOT.VND` chia cho xu của mức đều ra đúng 10.000; `trialJpl` của bản ghi cho mức 7 là
50.001.000 = 5·10⁷ + 1 % × 100.000, đúng một lượt nuôi.

**Cuộn** (`PitchRhythmReels`). Client không giữ dải cuộn nào, nên dải là của server. Trọng số mười ký hiệu trả, như nhau trên
mọi cuộn và mọi ô: 5 · 7 · 10 · 14 · 18 · 23 · 26 · 31 · 34 · 38 (tổng 206). Một Linh Vật phủ cuộn của nó **154 lần trong
1.000** ở lượt trả tiền và **3 lần trong 10** ở lượt miễn phí; Scatter rơi trên mỗi cuộn 2 và 4 **1 lần trong 10** ở lượt trả
tiền và **7 lần trong 50** ở lượt miễn phí.

**Tỉ lệ trả.** 154/1.000 là con số duy nhất cả tỉ lệ được chỉnh theo. Đo 2.000.000 lượt trả tiền, hai hạt giống
(`PitchRhythmRtpTests`):

| Phần | Tỉ lệ |
|---|---|
| Đường của lượt trả tiền (đã nhân Maple) | ~0,504 |
| Thưởng nóng của Zayu | ~0,252 |
| Toàn bộ lượt miễn phí (không kể hũ) | ~0,181 |
| Hũ trả ra (1 % nuôi + mầm) | ~0,011 |
| **Tổng** | **0,9513 và 0,9471** |

Vòng miễn phí mở ~1 % số lượt; hũ nổ ~5 lần trong 1.000.000 lượt; thanh điểm đầy ~3,6 % số lượt. Chốt kiểm đòi
tổng trong **[0,94; 0,96]** và từng phần trong dải riêng, nên một thay đổi làm xê dịch một phần hiện ra đúng chỗ của nó chứ
không chỉ ở tổng.

## 5. Bảng DB

Gói D, **đã làm** (`V1060_pitchrhythm.sql`, mốc EF `20261229070000`): mười dòng `game.cc30_slot_pool` GRAND (tier 4), mỗi
mức cược một quỹ, hạt giống 10.000 xu **của chính mức đó** (500.000 ở mức 1, 500.000.000 ở mức 10) và góp 100 phần vạn;
`game.game_switch` 631 **đóng**; một dòng `game.session_game` (không có lease — mỗi lượt chơi tự phục vụ, máy dò sau deploy
đọc ở đó). Không có bảng ván riêng: họ cc30 dùng kho phiên chung `game.cc30_slot_*`, ký quỹ `AccountKind.Cc30SlotJackpot`
(67), tham chiếu `LedgerReferenceKind.Cc30SlotSession` (25) — không thêm loại tài khoản hay bảng ván nào, nên
`ClosedSwitchSql`, `RoundReconciliationTests` và `CardTableSchemaTests` không phải sửa.

## 6. Can thiệp của admin (sandbox, [`../../TINH-NANG-CHO-PHEP.md`](../../TINH-NANG-CHO-PHEP.md))

Ba lệnh (`PitchRhythmOrders`), lệnh nào cũng hợp với mọi mức cược:

| Lệnh | Làm gì |
|---|---|
| `Jackpot` | Lượt trả tiền mở vòng miễn phí, và **mọi lượt trong vòng** rút đủ ba Linh Vật và hai Scatter, nên tới lượt thứ hai cả ba đứng ở cấp 3 và hũ nổ. Người chơi phải chơi hết vòng. |
| `FreeGame` | Hai Scatter: vòng miễn phí mở. |
| `Nothing` | Lượt không trả gì và không nuôi gì (cũng là thứ auto-thua rút tới). |

Trang chỉnh (gói E) và ô auto-thua riêng theo luật chung của đợt.

## 7. Danh sách hũ công khai · 8. Trang quản trị · 9. Lịch sử · 10. Đối soát và nén

Hợp đồng dây (khung kể, REST, lịch sử, khoá hũ trên sảnh) xong ở gói C:
[`HOP-DONG-NHIP-DIEU-SAN-CO.md`](HOP-DONG-NHIP-DIEU-SAN-CO.md). Đối soát và nén là của họ cc30, không có gì riêng.

Trang quản trị (gói E, **đã làm**): **một** mục trong `backend/src/Platform.Admin/web/src/cc30Slots.ts` — tên, phù hiệu, RTP
thiết kế, ba lệnh bằng tiếng Việt và khối ảnh; không sửa gì khác của trang. Ảnh chép **nguyên byte** từ bundle sang
`web/public/cc30/631/` (16 tệp, 988 KB), xuất xứ và sha256 từng tệp ở `web/public/cc30/631/SOURCES.md`.

🔴 **Chữ trên ảnh không phải mã**: bốn ký hiệu rẻ nhất vẽ là bài **A, K, Q, J** nhưng mã client của chúng là `"8"`, `"9"`,
`"J"`, `"Q"` theo đúng thứ tự đó (đọc lại từ `Sprites/9710_Info_6.png` ngày 27/12; mã 7 trước đó ghi nhầm là "cờ góc", nay là
`PitchRhythmSymbols.Ace`). Ba Linh Vật lấy ảnh **phủ cả cuộn** (`K1_EX`…), vì chúng luôn phủ hết cuộn của mình.

## 11. Kiểm thử

`backend/tests/Games.Slots.Tests/PitchRhythmRulesTests.cs`, `PitchRhythmRtpTests.cs`,
`backend/tests/Platform.GameHost.Tests/Slots/PitchRhythmFramesTests.cs` và
`backend/tests/Platform.Ledger.Tests/Cc30Slot/PitchRhythmSchemaTests.cs`.

- **Bản ghi thật là trọng tài.** Ba bước của `_frompack/9710-Tutorials-VND.json` được đọc lại từ `mx0` + ô sub wild + cấp
  trước đó, và phải ra đúng `wFi`, `mul`, `iCa`, `wa` và danh sách đường của bản ghi — kể cả đường toàn wild kể dưới `K1`.
- **Luật của trò chơi thường**: Linh Vật đọc theo Scatter của chính lượt đó, không theo cấp mang sang.
- **Thanh điểm**: theo mức cược, ghi qua `Carry`, tiêu đúng ở điểm thứ năm, và lượt mở vòng miễn phí không nuôi nó.
- **Hũ cắt vòng**: lượt nổ trả `Pop`, `Next` rỗng, `FreeLeft` về 0.
- **`ReadGrid`**: ô, ô trúng, ô sub wild.
- **Phép đo và trò chơi là một**: 20.000 lượt chạy qua `PitchRhythmGame.Spin` / `Advance` thật phải ra **đúng từng xu** cùng
  số tiền và cùng số lần nổ hũ như vòng lặp đo.
- **Migration là luật** (gói D): mười dòng pool trên PostgreSQL thật được so **từng mức cược một** với
  `PitchRhythmGame.Pools` và `PitchRhythmGame.Ladder` (bậc : tier : hạt giống : góp), cùng công tắc đóng và dòng
  `game.session_game`; bảng `game.slot_pool` không được có dòng nào của 631.
- **Khung là bản ghi thật** (gói C): cả **mười** bước của `9710-Tutorials-VND.json` được chơi lại qua luật rồi đóng khung,
  và so **từng ô một** với bản ghi: đúng tập khoá, đúng giá trị, không thừa ô nào — trừ các ô chơi thử ghi thêm sau
  (`bt`, `rt`, `wallet`, `trialJpl`, `isTrialMode`) và `isFinishedTutorial` của riêng tệp hướng dẫn. sha256 của bản ghi
  được kiểm trong chính bài test.

Đột biến (đều đỏ, khôi phục bằng cách ghi tệp mới nên mtime = lúc khôi phục, rồi dựng lại `--no-incremental`):

| Đột biến | Đỏ |
|---|---|
| Hũ nổ không cắt vòng miễn phí nữa | 1 bài |
| Lượt mở vòng miễn phí cũng nuôi thanh điểm | 2 bài |
| `BarOf` đọc thanh của mức cược 1 thay vì mức đang chơi | 2 bài |
| `fm` luôn là `"1"`, và `pCL` đi cả ở vòng mở miễn phí (gói C) | 1 bài (`PitchRhythmFramesTests`) |
| Hạt giống mức cược 7 gieo 4.000 xu thay vì 5.000 (gói D) | 1 bài (`PitchRhythmSchemaTests`) |

## 12. Còn lại

- ~~`pCL` (thanh điểm trên dây) **không có trong bản ghi**~~ — **xong ở gói C**: client bỏ qua thanh ở đúng vòng mở miễn phí
  (`BaseDirectorModule9710.ts:32`) nên bản ghi không có; khung gửi `pCL` ở mọi vòng tính tiền **không** mở miễn phí, và gửi
  **5** ở vòng làm đầy thanh (HOP-DONG §4.7). Vì thế `PitchRhythmSession.Bar` là số đi trên dây (0…5) còn `PitchRhythmCarry`
  là số đó modulo 5.
- ~~Hình của ba mã rẻ nhất (`"9"`, `"J"`, `"Q"`) ghép vào sprite nào~~ — **xong ở gói E**: client tra ảnh bằng tên frame
  (`SlotSymbolResourceManager.initAssets`), mảng `symbolSfList` của `_frompack/SymbolPrefab9710.prefab` nối frame → tệp, nên
  mã ⇄ frame ⇄ tệp là một dây liền; bảng đầy đủ ở `web/public/cc30/631/SOURCES.md`.
