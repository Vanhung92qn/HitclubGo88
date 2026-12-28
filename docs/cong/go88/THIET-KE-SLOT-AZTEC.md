# Thiết kế: Kho Báu Aztec (`gps_aztec`, mã chuẩn 635)

Ngày: 2026-12-28 · Trạng thái: **XONG gói 1 + gói 2** (chat 53 đợt 4) — luật thuần, phép đo tỉ lệ trả, khung dây, cửa C6,
migration V1105, sảnh/lịch sử, lệnh thắng lớn theo bậc và trang quản trị trong mục Slot; công tắc `game.game_switch` 635
**ĐÓNG** khi tạo, mở cùng bản client mang vá AZ1.

Mục lục: 1 Phạm vi · 2 Luật · 3 Bảng trả · 4 Tỉ lệ trả — trọng số và phép đo · 5 Phanh · 6 Tiền và bảng DB ·
7 Trang quản trị · 8 Test

Hợp đồng dây (REST, socket, từng ô của khung): [`HOP-DONG-AZTEC.md`](HOP-DONG-AZTEC.md).
Nền chung của họ cc30 (tiền, bảng ván, lịch sử): [`../../HOP-DONG-SLOT-CC30.md`](../../HOP-DONG-SLOT-CC30.md) ·
[`../../THIET-KE-SLOT-CC30.md`](../../THIET-KE-SLOT-CC30.md).

---

## 1. Phạm vi

Một ô sảnh `gp-slot-aztec` "Kho Báu Aztec", đã có sẵn trong sảnh đã đo của **cả hai cổng** (không có nhãn hũ). Cảnh
`C6_AZTEC_Loading` → `C6_AZTEC_Game`. Toàn bộ cảnh, ảnh, âm thanh và 8 ảnh luật tiếng Việt đã nằm trong cả hai bản client;
thứ duy nhất thiếu là **server**: địa chỉ nhà cung cấp ghi cứng trong client và bị CSP chặn (vá AZ1, hợp đồng dây §13).

Game **không có hũ** (`JackpotLadder.None`), không có bảng ván riêng, không có kho ván: dùng nguyên lớp tiền của họ cc30
(`Cc30SlotSessionStore`, ký quỹ AK 67, tham chiếu RK 25). Thứ mới duy nhất là **đường dây**: cửa C6
(`Platform.GameHost/Games/C6/**`) — REST thường dưới `/c6/slots/*` và một socket Centrifuge ở `/c6/connection/ws`.

Luật đọc từ 8 ảnh luật tiếng Việt trong `assets/resources/c6-resources/c6-aztec/textures/i18n/vi/` (lead đã đọc), bảng trả
đối chiếu `T776/C6_AZTEC_SymbolDefinitions.ts` (`payout`), giá mua đối chiếu
`T785/C6_AZTEC_PopupFeatureBuy.ts:43,:56`.

---

## 2. Luật

**Bàn.** 6 trục × 5 hàng, cộng **hàng trên** 4 ô nằm trên trục 2–5 (đếm từ 1; trong mã là trục 1–4). 🔴 Hàng 0 là hàng
**DƯỚI CÙNG**, đúng cách dây đánh số 30 ô (`T778/C6_AZTEC_FullApiAdapter.ts:252-256`). Chỉ trang quản trị lật ngược lại.

**Hộp cao.** Mỗi trục giữa (2–5) có thể mang **một** hộp cao 2–4 ô, mang **một** ký hiệu. Hộp **bạc** (`box_type` 2) hoặc
**vàng** (3).

- 🔴 Hộp chỉ được đặt trên bàn **mở màn** của một vòng quay và **không bao giờ di chuyển** sau đó. Đó là điều kiện để client
  nối khối nó đã vẽ từ bước này sang bước sau theo vị trí (`AD:394-412`). Hộp xuất hiện giữa chừng, hay dời chỗ, làm phần
  nối của client không khớp và in `[C6_AZTEC] Skip …`.
- Hộp chia trục nó đứng thành hai đoạn: dưới hộp và trên hộp. Mỗi đoạn rơi riêng. Hàng trên không rơi — mỗi ô của nó là một
  trục dài một ô.

**Cách tính thắng (ways).** Một "cách" là một lựa chọn ký hiệu khớp trên mỗi trục của chuỗi, đếm **từ trục trái nhất** và
qua các trục **liền nhau**. Hộp cao đếm là **MỘT** ký hiệu dù cao mấy ô — chính điều đó làm số cách của bàn chạy từ
5·3·3·3·3·5 = **2.025** (cả bốn trục giữa mang hộp cao 4 ô) tới 5·6·6·6·6·5 = **32.400** (không trục nào mang hộp).

Một ký hiệu trả **một lần**: chuỗi của nó là chuỗi dài nhất tính từ trục trái nhất. Tiền: `bảng × xu × số cách × hệ số`,
trong đó xu = cược ÷ 20.

**Wild (2)** chỉ đứng trên trục 2–5, thay cho mọi ký hiệu trừ Scatter, và **không tự trả gì**. 🔴 Vì Wild không bao giờ
đứng trên trục 1 nên mọi chuỗi đều bắt đầu bằng một ký hiệu thật ở trục 1 — nếu không, một bàn Wild phủ trục 1 sẽ trả
**tất cả** 11 ký hiệu cùng lúc (ways game tính từng ký hiệu độc lập).

**Scatter (3)** không trả gì. 🔴 Scatter **không bao giờ** ra từ phần lấp của một tầng rơi, và **không bao giờ** đứng ở
hàng trên: vòng quay miễn phí mua bằng Scatter của bàn **mở màn**, nên một Scatter hiện ra sau đó sẽ đứng trên bàn mà người
chơi đếm được rồi không mua gì. Bốn Scatter người chơi cần luôn đếm được trên 5 hàng chính — đúng bàn mà ảnh luật vẽ.

**Tầng rơi.** Ký hiệu thắng nổ, ký hiệu phía trên rơi xuống đáy đoạn của nó, chỗ trống được lấp, lặp lại cho tới khi không
còn thắng. Hộp tham gia một lần thắng thì **không nổ mà biến**:

| Hộp | Tham gia một lần thắng ⇒ |
|---|---|
| Bạc | thành **vàng**, mang một ký hiệu mới (rút từ `BoxSymbols`) |
| Vàng | thành **Wild** (vẫn vàng) |
| Vàng đang là Wild | 🔴 **NỔ** — hết đường leo, nổ như mọi ký hiệu thắng khác và trục đó hết hộp |

🔴 Điều cuối là bắt buộc, không phải lựa chọn: giữ nó lại thì một Wild đứng mãi trên hai trục giữa biến **mọi** ký hiệu của
trục 1 thành chuỗi ba trục, và tầng rơi chạy tới phanh **mỗi vòng quay** (đo được: 29,5 bước một vòng miễn phí, so với 2,6).

**Hệ số nhân.** Vòng quay thường bắt đầu ×1, mỗi lần thắng +1, về ×1 ở vòng quay sau. Vòng miễn phí bắt đầu ×2, mỗi lần
thắng +2, và **GIỮ** suốt cả vòng miễn phí (qua từng spin của vòng). Trần ×200 (§5).

**Vòng quay miễn phí.** 4 Scatter ở bất cứ đâu trên bàn mở màn: **10** vòng miễn phí, mỗi Scatter thừa thêm **2**. Nổ lại
(retrigger) bên trong vòng miễn phí theo đúng điều kiện ấy.

**Mua tính năng.** Giá **50 × cược** — đúng giá popup của chính client báo. 🔴 Vòng quay đã mua **mở vòng miễn phí dù có
chuyện gì xảy ra với nó, kể cả auto thua** (bài học 633): Scatter được đặt lên bàn của nó để bàn nói đúng sự thật về vòng
mà người chơi đã trả tiền; vòng ấy chơi đủ 10 spin và không spin nào trả gì.

---

## 3. Bảng trả

Trả theo số trục của chuỗi, đơn vị **xu đường một cách** (`AztecSymbols.Table`; khớp từng số với `payout` của
`T776/C6_AZTEC_SymbolDefinitions.ts`):

| Ký hiệu | Mã | 3 trục | 4 | 5 | 6 |
|---|---|---|---|---|---|
| Vàng (Yellow) | 200 | 30 | 40 | 60 | 80 |
| Đỏ (Red) | 201 | 20 | 25 | 50 | 70 |
| Hồng (Pink) | 202 | 10 | 25 | 40 | 60 |
| Tím (Violet) | 203 | 8 | 15 | 20 | 30 |
| Lam (Blue) | 204 | 6 | 10 | 12 | 15 |
| Lục (Green) | 205 | 6 | 10 | 12 | 15 |
| A (Ace) | 100 | 4 | 6 | 8 | 10 |
| K (King) | 101 | 4 | 6 | 8 | 10 |
| Q (Queen) | 102 | 1 | 2 | 3 | 4 |
| J (Jack) | 103 | 1 | 2 | 3 | 4 |
| 10 (Ten) | 104 | 1 | 2 | 3 | 4 |
| Wild | 2 | — | — | — | — |
| Scatter | 3 | — | — | — | — |

Bậc cược (lead chốt), mỗi vòng quay 20 xu đường, mặc định bậc 4:

`1.000 · 2.000 · 5.000 · 10.000 · 20.000 · 50.000 · 100.000 · 200.000 · 500.000 · 1.000.000`

Vòng mua cùng xu đường ấy nhưng 1.000 xu một vòng (50 × 20), nên `step_bet` của khung vẫn là cược thường và bảng cược của
client không nhảy chỗ.

---

## 4. Tỉ lệ trả — trọng số và phép đo

### 4.1 🔴 Vì sao sáu trục KHÔNG dùng chung một bảng

Đây là quyết định quan trọng nhất của game, và nó giữ tỉ lệ trả chứ không phải chuyện khẩu vị. Chuỗi đếm **từ trục trái
nhất**, nên một ký hiệu chỉ trả khi **trục 1** cũng mang nó. Bàn bày 34 ký hiệu cùng lúc; với **một** bảng trọng số chung
cho cả sáu trục thì mỗi ký hiệu trong 11 ký hiệu chạy sâu ba trục ở phần lớn các vòng quay — **đo được tỉ lệ trả hơn mười
lần** mức cho phép.

Nên: **hai trục ngoài mang sáu ký hiệu giàu, bốn trục giữa mang năm ký hiệu rẻ**, và mỗi cặp bảng nghèo đúng thứ mà bảng
kia giàu. Người chơi thấy gì: ký hiệu cao cấp đứng chủ yếu ở trục đầu và trục cuối.

### 4.2 Các bảng trọng số

Tất cả cùng tổng 10.120 (bảng ngoài) / 10.124 (bảng giữa mở màn) nên đổi một số không kéo theo cái khác.

**Ô chính của hai trục NGOÀI (trục 1 và 6), bàn mở màn của vòng quay thường** — `OuterOpening`:

| 10 | J | Q | K | A | Lục | Lam | Tím | Hồng | Đỏ | Vàng | Scatter |
|---|---|---|---|---|---|---|---|---|---|---|---|
| 400 | 400 | 400 | 200 | 200 | 1.350 | 1.350 | 1.350 | 1.350 | 1.350 | 1.350 | 408 |

**Cũng hai trục ấy, trong vòng MIỄN PHÍ** — `FreeOuterOpening`. Đây là chỗ sự hào phóng của game nằm: **371 phần trong
10.120** dời từ sáu ký hiệu giàu sang năm ký hiệu rẻ, nên trục ngoài mang thứ bốn trục giữa đầy hơn một chút, chuỗi bắt đầu
thường hơn, tầng rơi chạy dài hơn — và hệ số nhân của vòng miễn phí, vốn +2 mỗi lần thắng và **giữ cả vòng**, leo theo.
Chính một thay đổi ấy làm một vòng miễn phí đáng **chừng năm mươi** vòng quay thường — đo được 50,3 lần cược ở lượt chạy
thường và 47,3 ở lượt mua — là mức mà giá mua 50 phải đối chiếu.

| 10 | J | Q | K | A | Lục | Lam | Tím | Hồng | Đỏ | Vàng | Scatter |
|---|---|---|---|---|---|---|---|---|---|---|---|
| 477 | 477 | 477 | 274 | 274 | 1.290 | 1.290 | 1.290 | 1.290 | 1.290 | 1.290 | 408 |

**Ô chính của bốn trục GIỮA, bàn mở màn** (thường và miễn phí như nhau) — `MiddleOpening`:

| 10 | J | Q | K | A | Lục | Lam | Tím | Hồng | Đỏ | Vàng | Wild | Scatter |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| 1.750 | 1.750 | 1.750 | 1.500 | 1.500 | 400 | 400 | 250 | 200 | 120 | 80 | 150 | 204 |

**Phần LẤP một chỗ trống, và HÀNG TRÊN ở mọi bước** — đúng ba bảng trên **bỏ Scatter** (`MiddleRefill`, `OuterRefill`,
`FreeOuterRefill`; `TopOpening = MiddleRefill`). Lý do ở §2.

**Ký hiệu của một hộp cao** (lúc đặt, và lúc hộp bạc thắng rồi đổi ký hiệu) — `BoxSymbols`. Ký hiệu giàu hiếm hơn ở đây so
với một ô thường của trục giữa, vì một hộp mang nó phủ trọn chuỗi trên trục ấy:

| 10 | J | Q | K | A | Lục | Lam | Tím | Hồng | Đỏ | Vàng |
|---|---|---|---|---|---|---|---|---|---|---|
| 2.000 | 2.000 | 2.000 | 1.300 | 1.300 | 500 | 500 | 200 | 100 | 70 | 30 |

**Hộp cao** (phần vạn):

| | Vòng thường | Vòng miễn phí |
|---|---|---|
| Mỗi trục giữa mang một hộp | 2.000 (20 %) | 3.500 (35 %) |
| Hộp là vàng chứ không phải bạc | 2.000 (20 %) | 3.000 (30 %) |

Chiều cao hộp: trọng số `[60, 30, 10]` cho 2, 3, 4 ô.

### 4.3 Phép đo

Đo bằng `AztecRtpTests` (xoshiro256\*\*, hạt ghim trong bài, nên con số lặp lại đúng mỗi lần chạy):

| | Vòng quay thường | Vòng đã MUA |
|---|---|---|
| Số mẫu | 1.000.000 vòng quay (hạt `63_5_001`) | 100.000 vòng mua (hạt `63_5_002`) |
| **Tỉ lệ trả** | **95,141 %** | **95,318 %** |
| Phần game cơ bản | 0,6007 × cược | 0,0073 × cược |
| Một vòng miễn phí | 50,30 × cược, trên 10,29 spin | 47,30 × cược, trên 10,00 spin |
| Tần suất mở vòng | 1 trong 143 vòng quay (0,697 %) | 100 % (theo định nghĩa) |
| Số bước một vòng quay | 1,61 | 17,93 |
| Tỉ lệ bước có trả | 33,0 % | 35,1 % |
| Tầng rơi dài nhất | 9 bước | 10 bước |
| Hệ số nhân cao nhất | ×82 | ×72 |
| Phiên chạm trần | 0 | 0 |
| Giá mua công bằng | — | 49,8 × cược (client thu 50) |

Cả hai nằm trong khoảng lead chốt: **95 % ± 0,5 điểm**.

🔴 **Sai số của chính phép đo.** Độ lệch chuẩn của MỘT vòng miễn phí là chừng 155 × cược, nên ở 1.000.000 vòng quay (≈ 7.000
vòng miễn phí) sai số chuẩn của con số 95,141 % là khoảng **±0,6 điểm**. Vì thế bài test khẳng định khoảng **±1 điểm** quanh
95 % chứ không chặt hơn — một bài chặt hơn sẽ đỏ vì hạt giống chứ không phải vì luật. Muốn chặt hơn thì phải tăng số mẫu,
không phải siết khoảng.

🔴 **Một ước lượng ghép thì SAI.** Vòng thử đầu đã tính tỉ lệ trả thường bằng `cơ bản + tần suất × giá trị vòng mua × tỉ lệ
số spin`, ra 93,983 % trong khi chính lượt đo ấy cho 95,141 %. Nguyên nhân: hệ số nhân của vòng miễn phí **giữ cả vòng**,
nên một vòng 12 spin đáng **hơn** 1,2 lần một vòng 10 spin — giả định tuyến tính dưới phép ghép ấy không đúng. Ước lượng
ghép đã bị xoá khỏi bài test; chỉ đo trực tiếp.

### 4.4 Chỉnh số

Một cái phanh tay: `d ln q / d ln w ≈ 4,4` — nới trọng số Scatter 1 % thì tần suất mở vòng đổi chừng 4,4 %. Lượt chỉnh cuối
hạ Scatter **410 → 408** (trục ngoài) và **205 → 204** (trục giữa) để kéo 96,065 % về 95,141 %. Đổi một số ⇒ **đo lại**.

---

## 5. Phanh

| Phanh | Giá trị | Vì sao |
|---|---|---|
| `MostMultiplier` | ×200 | Client vẽ đúng thứ nó nhận (`maxMultiplier` của nó là 0, tức không tự chặn), nên trần là của server và nó chặn **tiền** chứ không chặn hình: một vòng miễn phí cứ thắng sẽ leo không ngừng |
| `MostCascades` | 30 bước một vòng quay | Mỗi bước là một lời gọi HTTP của client, nên nó chặn cả số lời gọi. Chạm phanh thì bước ấy vẫn được trả và tầng rơi dừng ở đó — client đi theo `next_spin_type`, không cần một bàn không trả để dừng |
| `MostSessionCoins` | 500.000 xu đường (25.000 × một vòng quay) | Bước nào vượt thì chỉ được trả tới trần và phiên kết thúc, còn vòng miễn phí hay không. Số tiền **được VẼ** của từng ký hiệu cũng bị cắt theo, để khung và sổ khớp nhau |
| `LosingDraws` | 10.000 | Số bàn tối đa rút lại cho một vòng quay bị lệnh trả **không gì**. Thừa thãi: hơn nửa số bàn vốn đã không trả gì |

🔴 Phanh hỏng thì **ĐÓNG**: `AztecFill.Losing` không tìm ra bàn nào trả không gì thì **ném lỗi**, không trả bừa một bàn
(CLAUDE.md §3.2 quy tắc 16).

---

## 6. Tiền và bảng DB

Không có bảng mới. Nguyên lớp tiền của họ cc30:

| | |
|---|---|
| Kho phiên | `game.cc30_slot_session`, `game.cc30_slot_step` (có cột `game_id`) |
| Ký quỹ | AK 67 `Cc30SlotSession` |
| Tham chiếu | RK 25 `LedgerReferenceKind.Cc30SlotSession` |
| Khoá chống trùng | `cc30slot:{sessionId}:{version}` |
| Hũ | **không có** — `game.cc30_slot_pool` **không có dòng nào** của 635, và `game.slot_pool` cũng không |
| Kho ván / lease | **không có** — một phiên là của riêng một người chơi |

V1105 mang: công tắc 635 **ĐÓNG**, `game.session_game (635)`, `game.cc30_slot_version (635)`. Không tạo bảng nào.

Mới ở **tầng họ** (commit riêng `feat(slots):`): `Cc30SlotStepBalances` — đọc từ sổ cái số dư và thời điểm mà **từng bước**
của một phiên để lại, theo version tách ra từ khoá chống trùng. Cần vì client vẽ `current_balance` ở mọi bước của một phiếu
cược; một bước báo tổng cả phiên sẽ nói trước kết quả của tầng rơi.

**Khoản trả đúng bằng 1,0× tiền cược** — đã giải quyết ở **tầng họ**, trên main, bởi `5ed551b98`
(*fix(slots): a paid spin that moves nothing is written as it was drawn, without a ledger transaction*), đã deploy lượt 38
ở cả hai cổng. Ở 635 chuyện này chạm tới được (Q ba trục trả 1 xu một cách, nên 20 cách Q = đúng 20 xu = tiền cược), nên
nhánh này phải **rebase lên main** trước khi gộp để mang bản vá ấy theo.

---

## 7. Trang quản trị (gói 2)

Vỏ chung của mục Slot (`Platform.Admin/web/src/cc30Slots.ts` + `Cc30SlotPage.tsx`), sân khấu theo màu của game (vàng khung
hộp `250, 191, 61`), lưới 6 × 5 cộng hàng trên **chỉ ở bốn cuộn giữa**, hộp bạc/vàng vẽ đúng chiều cao. Lệnh:

| Lệnh | `AztecOrders` | Hiệu lực |
|---|---|---|
| Mở vòng miễn phí | `FreeGame` = 1 | Đặt 4 Scatter lên bàn mở màn của vòng quay **thường** kế tiếp; bàn vẫn được rút chứ không bị giữ, nên nó có thể trả tiền, chạy tầng rơi và nổ lại |
| Thắng lớn 10× cược | `BigWin` = 3 | Mở vòng miễn phí rồi **rút cho tới khi cả vòng trả ít nhất 10 lần tiền cược** |
| Thắng lớn 35× cược | `MegaWin` = 4 | Như trên, sàn 35 lần |
| Thắng lớn 50× cược | `SuperMegaWin` = 5 | Như trên, sàn 50 lần |
| Không trả gì | `Nothing` = 2 | Rút lại tới khi được một bàn không trả gì và dưới 4 Scatter |

### 7.1 Ba bậc thắng lớn — lấy từ chính client

Ba con số **không phải do ta chọn**: chúng là ba bậc biểu ngữ của client, `winThresholds = [2, 5, 10, 35, 50]`
(`T776/C6_AZTEC_GameManager.ts:41`, dùng ở `:777-786`) với ba tấm ảnh `big_win` / `mega_win` / `supermega_win`
(`T781/C6_AZTEC_WinAnimation.ts:19-24`) — `AztecOdds.AimBets = [10, 35, 50]`. Nên người chơi **thấy đúng cái biểu ngữ**
mà nhà quản trị đã đặt. Mã lệnh là `kind` 3/4/5 với `Tier = null`: 635 **không có hũ** nào để xếp bậc, nên mượn
`JackpotTier` của họ slot là sai chỗ.

🔴 Sàn, không phải trần: lệnh hứa "ít nhất chừng ấy". Vòng trả nhiều hơn là chuyện bình thường, và nhãn trên trang quản trị
nói đúng chữ "từ … trở lên".

Lời hứa được giữ bằng **hai lớp**, mỗi lớp một bài test riêng (chủ trương của lead 28/12: giữ cả hai, vì lời hứa chắc quan
trọng hơn việc một phép đột biến riêng lẻ làm đỏ):

1. **Rút lại** (`AztecFill.Aimed`): bàn mở màn và từng vòng miễn phí được rút cho tới khi nó trả đủ **phần còn nợ chia cho
   số vòng còn lại** (`AztecSession.AimCoins` trừ dần theo từng bước đã trả), tối đa `AztecOdds.AimedDraws` = 2.000 lần rút
   rồi lấy bàn giàu nhất đã thấy.
2. **Cắm Scatter cho vòng miễn phí CUỐI mà còn nợ**: vòng ấy nhận đủ 4 Scatter ⇒ nổ lại, thêm 10 vòng nữa để trả nốt. Đây
   là chốt chặn: không có nó thì một chuỗi rút xui vẫn kết thúc thiếu.

Đột biến đã đo (mỗi lần dựng `--no-incremental`, khôi phục bằng cách **ghi tệp mới** để mtime không cũ hơn DLL):

| Bỏ gì | Kết quả |
|---|---|
| Chỉ bỏ lớp 1 (rút lại) | Lời hứa vẫn đạt ở các hạt giống ấy, nhưng vòng dài ra: 34 bước trung bình / 74 bước dài nhất (trần 28/70) ⇒ bài "một vòng đòi mức giàu nhất xong trong dúm bước" **ĐỎ** |
| Chỉ bỏ lớp 2 (cắm Scatter) | Bài chốt chặn **ĐỎ**: "vòng miễn phí cuối còn nợ mang 0 Scatter" |
| Bỏ **cả hai** | Chính lời hứa gãy: *"Kind 3 promised 10 bets (100000) and the round paid 98000 over 16 steps"* |

🔴 **Không lệnh ⇒ không tốn một lần gọi RNG nào thêm**: `AimCoins` = 0 thì đường rút y như trước, và có bài so hai bộ sinh
sau cả một vòng — chúng vẫn **cùng một bước**. Phiên cũ đã lưu trong DB đọc lại được: JSON không có `AimCoins` ⇒ 0 ⇒ chơi
y hệt (`AztecGame.Json` bỏ qua thuộc tính chỉ-đọc, nên trường lưu tên PascalCase `"AimCoins"`).

🔴 Không cần migration mới: `ck_cc30_slot_force_kind CHECK (kind BETWEEN 1 AND 99)` (V280:267) đã nhận 3/4/5. Số **V1106**
cấp cho làn này **không dùng**, trả lại.

### 7.2 Lưới trên trang: hộp cao được VẼ KHUNG

Các game khác đánh dấu ô đặc biệt bằng một ảnh góc (`.cc-mark`). Hộp của Aztec cao 2–4 ô của **một** cuộn, nên trang
**tô khung** quanh khối: `Cc30SlotGrid.Gilt` (thành viên thứ 7 của bản ghi, chỉ Aztec dùng) nói ô nào thuộc hộp **vàng**,
`Marks` nói ô nào thuộc hộp nói chung; CSS `.cc-cell.boxed` tô bạc, `.cc-cell.boxed.gold` tô vàng. Không chép thêm ảnh nào
cho khung: màu đo từ chính `textures/symbols/frames/silver_top.png` (202, 214, 221) và `gold_top.png` (250, 191, 61).

13 ảnh ký hiệu chép **nguyên byte** từ bản client vào `Platform.Admin/web/public/cc30/635/` (196 KB), kèm
`SOURCES.md` ghi sha256, kích thước và **ba bước tra tên của client** (`symbolIdToCode` FAA:113-143 → `symbolCodeToName`
RBV:240-270 → `SymbolDefinitions` theo tên, RBV:53-59) cùng hai ngoại lệ (Wild không khai `icon` ⇒ lấy `frames/wild_x1.png`;
Scatter lấy `icons/scatter_ic.png`).

### 7.3 Auto thua

`levers.AutoLoseBp`, phần vạn. 🔴 Vòng đã mua bị auto thua bắt vẫn **mở** vòng miễn phí và chơi đủ số spin, vòng ấy chỉ
không trả gì (`AztecSession.Starved`).

🔴 Không lệnh nào hợp với cược **đã mua**: một vòng đã trả tiền không phải để nhà quản trị sắp đặt. Lệnh đặt nhầm lên đó bị
**từ chối** chứ không bị âm thầm bỏ (CLAUDE.md §3.2 quy tắc 16). Lệnh không hợp thì **chờ** vòng quay thường kế tiếp.

---

## 8. Test

| Bài | Ở đâu | Chứng minh gì |
|---|---|---|
| `AztecRulesTests` (18 bài) | `tests/Games.Slots.Tests` | Số cách 2.025–32.400 · tiền = bảng × cách × hệ số · chuỗi bắt từ trục trái nhất · Wild thay mọi thứ trừ Scatter và không tự trả · hộp cao đếm là một ký hiệu · bạc→vàng→Wild→nổ · hộp không thắng thì y nguyên · rơi theo từng đoạn của trục · Scatter không ra từ phần lấp, không ở hàng trên · 4 Scatter = 10 spin, mỗi Scatter thừa +2, nổ lại · hệ số +1 / +2 và vòng miễn phí GIỮ · vòng mua 50× · lệnh và auto thua · hộp không dời chỗ · khung một bước cộng đúng · lưới cho trang quản trị đánh dấu MỌI hộp và tô vàng đúng những hộp vàng |
| `AztecRtpTests` (3 bài) | `tests/Games.Slots.Tests` | §4.3; và mọi bậc cược trả như nhau |
| `AztecBigWinTests` (7 bài) | `tests/Games.Slots.Tests` | §7.1: cả ba bậc đều vượt sàn trong 200 vòng mỗi bậc · lệnh mở vòng miễn phí và kéo dài nó · vòng đòi mức giàu nhất xong trong ≤ 28 bước trung bình / 70 bước dài nhất · chốt chặn cắm Scatter chỉ cho vòng cuối còn nợ · **không lệnh thì hai bộ sinh vẫn cùng bước** · phiên cũ không có `AimCoins` đọc lại được · mỗi `kind` hợp mọi cược thường, không hợp cược mua, không bậc hũ |
| `Cc30SlotGridTests` (20 bài) | `tests/Games.Slots.Tests` | Lưới của MỌI bản slot cc30 đúng hình, và mọi ô `Gilt` đều nằm trong `Marks` |
| `AztecFramesTests` (11 bài) | `tests/Platform.GameHost.Tests/Slots` | Từng ô của khung so với `C6_AZTEC_FullApiAdapter.ts` (hợp đồng dây §4) |
| `AztecSchemaTests` | `tests/Platform.Ledger.Tests/Cc30Slot` | Trên PostgreSQL thật: công tắc đóng, `session_game` có, `lease` không, `cc30_slot_version` có, không hũ, không phiên, không carry |
| `GameSwitchTests`, `Cc30SlotVersionTests`, `MaintenanceWordsTests`, `GenBAllGamesGuardTests`, `WireDialectTests` | nhiều nơi | Các bảng đếm toàn cụm (74 → 75 công tắc) |
| `GameHostCompositionTests` | `tests/Platform.GameHost.Tests/Composition` | Cửa C6 cắm đúng chỗ, cấu hình Sunwin **không đổi một byte** |
| `Cc30SlotAdminTests` (7 bài), `SlotSectionAdminTests` (5 bài) | `tests/Platform.Identity.Tests` | Trang quản trị của họ: mục Slot liệt kê đủ bản, lệnh/auto thua đi đúng đường |
| `genb-aztec-flow.mjs` | `e2e/` | Chơi thật trên client thật, hai cổng (gói 1, mục cuối) |
| `cc30slot-admin.mjs` với `E2E_CC30_GAME=635` | `e2e/` | Trang quản trị 635 trong trình duyệt thật: **21/21** — không hũ nên một dòng "Game này không có hũ.", đúng năm lệnh của bản này theo thứ tự, một lệnh đặt rồi huỷ, auto thua lưu từ trang của nó, 12 phiên vẽ đúng lưới máy chủ gửi (hộp đếm bằng khung chứ không phải ảnh góc), ở 390 px không tràn |
| `genb-aztec-flow.mjs` phase `aztec-soak` | `e2e/` | Chơi dài, **23/23 trên go88**: 60 vòng liên tiếp **không một lệnh nào** trong sách (`ordersEverLaid` = 0), 143 bước, 3 vòng mua (vòng 8, 30, 52) đều lấy 50× cược và chơi hết 10 lượt miễn phí, 2 vòng bị tải lại trang giữa chừng đều chơi nốt; mỗi vòng: sổ cái nhúc nhích đúng cược và thắng của chính vòng ấy, nhãn ví = sổ cái, không `[C6_AZTEC] Skip`, không ném, không lỗi console, không 4xx/5xx. 🔴 Chạy **lượt riêng**: `aztec-flow` cố ý tiêu sạch ví ở bước 9 |
