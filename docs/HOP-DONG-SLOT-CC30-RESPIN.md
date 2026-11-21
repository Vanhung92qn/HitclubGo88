# Hợp đồng dây — làn respin của họ slot cc30: Bí Ngô Ma Quái (429), Frankenstein (433), Momotaro (432)

Ngày: 2026-11-12 · Trạng thái: 🟢 HIỆN HÀNH — client nói gì với server ở ba bản slot cc30 có lệnh quay lại (`rg`), đọc trực tiếp từ mã client,
ảnh luật và **bản ghi khung thật của server cũ** có trong từng bundle. Đọc đủ cả ba (mỗi bản một mô hình nháp tái hiện mọi số tiền của bản ghi).

Thiết kế server và plan: [`THIET-KE-SLOT-CC30-RESPIN.md`](THIET-KE-SLOT-CC30-RESPIN.md). Phần chung của họ (phong bì `q52`, khoá rút gọn
`tkn`/`sId`/`cId`, phiên `id` + `v`, đồng hồ chờ `glt`, lỗi, ví, chơi thử, REST): [`HOP-DONG-SLOT-CC30.md`](HOP-DONG-SLOT-CC30.md) §2–§13 — ở đây chỉ
ghi chỗ ba bản khác hoặc thêm. Đường dẫn `file:dòng` tính từ `Client/assets/`; mỗi mục có bảng viết tắt riêng.

Mục lục: 1 Chung ba bản · 2 Bí Ngô Ma Quái · 3 Frankenstein · 4 Momotaro

## 1. Chung ba bản

### 1.1 Prompt của làn và nguồn

Prompt mô tả cả ba là "reel 5×4, 1024 ways, 4 hũ, TopUp", kèm tên tệp script không tồn tại. **Nguồn nói khác ở mọi điểm** (bằng chứng: §2.1, §3.0,
§4.0.1):

| | Bí Ngô (429, `"9801"`) | Frankenstein (433, `"9765"`) | Momotaro (432, `"9812"`) |
|---|---|---|---|
| Khung client | r011 (`gameStateSlot`, như Na Tra) | **`slotlib`** (`eno.Game`, khung SlotModule r070–r112) | r011 |
| Lưới, cách trả | 5×3, **15 dòng** | 5×3, **20 dòng** | **6×4, 25 dòng** |
| Hũ | **1 GRAND** × 10 mức | **1 GRAND** × 10 mức | **1 GRAND** × 10 mức |
| Mầm (chơi thử) · góp (bản ghi) | 10.000 × cược dòng (666,7 × tổng) · 1% | 750 × tổng cược · 1% | 800 × tổng cược · 1% |
| Respin `rg` | lượt thường: Wild mới ⇒ quay lại, **mọi Wild dính**; chuỗi tới khi không có Wild mới | **chỉ trong miễn phí**: ≥ 5 Pin Mini ⇒ quay lại, **Pin dính**; chuỗi tới khi không có Pin mới, rồi trả Tiền Thưởng theo số Pin | Chó ⇒ vẽ lại **cả lưới trừ** Wild Momotaro / Quỷ Binh / Quỷ Vương; lượt thường **và** miễn phí |
| Khung trả `rg` | `s` 8, `ss` 81 (§2.5) | `s` **8** bắt buộc, `nm`, `fm "1:2:8"`, `nIr`, `rSi`, `rRe`, `rta` (§3.6) | `s` 8, `ss` 81 / 82 (§4.5.3) |
| Vào miễn phí | **Tiến Trình Mặt Trăng** 5 mốc theo mức cược ⇒ 8 lượt | Pin Mega 2×2 **đủ** ⇒ 10 lượt | **thanh diệt Quỷ Binh** 10 nấc theo mức cược ⇒ 5 lượt đánh Quỷ Vương |
| Trạng thái mang sang theo (người, mức cược) | mặt trăng (`eData` `#gp:`) | không | thanh quỷ (`eData` `gp:…#okh:…#op:…`) |
| Nổ hũ | vòng miễn phí phủ kín 15 Wild, vòng **dừng ngay** | 15 ô Pin trong một lượt (cả lượt thường), vòng miễn phí **chơi tiếp** | hạ Quỷ Vương, vòng **dừng ngay** |
| Bản ghi khung thật | `scripts/tutorial/TutorialData9801.json` (1 phiên, 14 khung) | `scripts/TutorialData9765.json` (1 phiên, 18 khung) | `scripts/tutorialData/TutorialData9812VND.json` (1 phiên, 9 khung) |

Không bản nào có TopUp, màn chọn kiểu miễn phí (`fo`), chọn ô (`mg`), 1024 cách hay 4 tầng hũ.

### 1.2 Điều chung mới so với Na Tra / Ông Đồ

- **Lệnh `rg`** (`client-respin-request`), thân rỗng (+ `tkn`, `sId`, `cId`); chơi thử **`rgt`** — `cc-common/_restored_scripts/r011/gameStateSlot.ts:98,
  217, 319, 327, 998-1006`; slotlib `_restored_scripts/_chunks_common/slotlib.ts:7478-7493, 7726-7734`. Là một bước sau của phiên: cùng `id`, `v` + 1.
- **Thang 10 mức, khoá thứ 10 là chữ `a`**: cả ba client lấy **ký tự đầu** của mỗi mục `mb` làm khoá (`cc-common/…/r011/Director.ts:404-416`;
  slotlib `:2324-2326`) ⇒ `"…,9;…,a;…"`; khoá hũ `"<dịch vụ>_a_GRAND"`; `bId` `"a0"`. `mb` mang **tổng cược** (mức phụ duy nhất `"0"` hệ số 1).
- **Dòng cố định**, không "cách": `pl` mỗi dòng `"<số dòng>;<số ô>;<tiền>;<ký hiệu>[;<hệ số>]"` (khác Na Tra `"<ký hiệu>;<tiền>;<số cuộn>;<số cách>;<xu>"`).
- **Thắng lớn** (`wt` `BIG`/`MEGA`/`SUPER` + `bwa`) do **server** gửi; client không tự tính như Na Tra. Ngưỡng gửi lúc vào: `eData` đoạn `bw:20;50;80`.
- Ví: như họ (`wallet-updated` sau phiên, kể cả lượt trúng đúng bằng cược).

## 2. Bí Ngô Ma Quái (429, `"9801"`)

Viết tắt: `BN:` = `cc30-haunted-pumpkins-9801/_restored_scripts/`; **BNT** = `cc30-haunted-pumpkins-9801/scripts/tutorial/TutorialData9801.json`
(một phiên 14 khung, người chơi thử, 2025-08-26; 🔴 tệp ở `scripts/tutorial/`, **không có** `scripts/tutorialData/…VND.json` như prompt ghi);
**BNIMG n** = `cc30-haunted-pumpkins-9801/data/sprites/BigBG/L10N/9801_Info_n.png` (7 trang luật; trang 1, 2, 3, 4, 7 chữ trắng trên nền trong
suốt — đọc bằng cách đặt lên nền tối). Khung client: r011 (`gameStateSlot`), cùng Na Tra / Ông Đồ — phong bì, phiên `id`/`v`, đồng hồ chờ, lỗi,
ví theo HOP-DONG-SLOT-CC30 §2, §11 **không đổi**.

### 2.1 Prompt sai ở đâu (đối chiếu nguồn)

| Prompt ghi | Nguồn nói | Bằng chứng |
|---|---|---|
| reel 5×4, 1024 ways | **5×3, 15 dòng** | `BN:r000/Config9801.ts:99-100, 154-175` (`NORMAL_TABLE_FORMAT [3,3,3,3,3]`, `PAY_LINE_ALLWAYS: false`, 15 dòng); BNIMG 6, 7 |
| Wild (7) | Wild là `"K"` (mã `7` là lá A) | `Config9801.ts:150`; BNT `v` 12 `"2;5;750000.0000;7;3"` = A × 5 = 25 lần |
| TopUp (lò luyện 5–7), có `TopUpDirector9801` | **không có** TopUp, không có tệp đó | danh sách r000–r005; không chỗ nào gửi `fo`/`mg` |
| 4 hũ | **một hũ GRAND** mỗi mức | `Config9801.ts:25` `JP_NAMES: ["GRAND"]`, `:44-55`; BNIMG 4 |
| Hoa (`FreePickFlower9801`): 3 Scatter chọn 1 trong 5 kiểu | **không có** màn chọn; vào miễn phí bằng **Tiến Trình Mặt Trăng** | không có tệp đó; BNIMG 2; `MainGameWriter9801.ts:155-195` |
| TDATA `scripts/tutorialData/TutorialData9801VND.json` | `scripts/tutorial/TutorialData9801.json` | `find` bundle |
| `r001` có ExtraBetPopup, FreespinOption, IntroBonus; `r002` có Bet, ExtraBetInfo, Jackpot | `r001` là Director/Writer; `r002` là cutscene; `Bet9801` ở `r000`; không có ExtraBet* (Bí Ngô không có mức nâng cấp) | cây `_restored_scripts` |

### 2.2 Lệnh lên

| Lệnh | Thân | Khi | Nguồn |
|---|---|---|---|
| `jg` | như Na Tra (`sId:"9801"`) | mở game | `Config9801.ts:23`; HOP-DONG-SLOT-CC30 §2.1 |
| `ng` | `{bId:"<betKey>0"}` — `betKey` `1`…`9`, **`a`** | lượt trả tiền | `Config9801.ts:27-42` (`EXTRA_BETS {0: 1}`) |
| **`rg`** | **thân rỗng** `{}` (+ `tkn`, `sId`, `cId`) | mỗi lần quay lại của lượt thường | `cc-common/_restored_scripts/r011/gameStateSlot.ts:319, 998-1006`; `BN:r001/MainGameDirector9801.ts:138-141` |
| `fg` | thân rỗng | mỗi lượt miễn phí | khung chung |
| `glt` | `stateType:"9801"` | hết 5 s | khung chung |
| `ngt` `rgt` `fgt` `lgt` | như trên | chơi thử, từ phiên thứ 2 (BNT chỉ có một phiên) | `gameStateSlot.ts:217, 327, 998-1001` |

Không gửi: `fo`, `mg`, `gg`, `lng`.

### 2.3 Vào game

- `exD.mb` = **tổng cược** mỗi khoá (`EXTRA_BETS {0: 1}` ⇒ tổng = `BETS[k] × 1`): `"1;1500,2;3000,3;6000,4;15000,5;30000,6;60000,7;150000,8;300000,
  9;600000,a;1500000"` — khớp `Config9801.ts:27-38` và BNT (`bId "70"`, cược 150.000). **Khoá thứ 10 là chữ `a`** (client lấy ký tự đầu,
  `cc-common/…/r011/Director.ts:404-416`). `exD.eb` **không gửi**: vắng thì client giữ `EXTRA_BETS {0: 1}` của Config
  (`Director.ts:411-414` truyền `null`), như Ông Đồ đã chạy thật.
- 🔴 `exD.ed` (`eData`) **bắt buộc có `#`**: client đọc `eData.split("#")[1].split("gp:")[1]` không kiểm (`BN:r001/Director9801.ts:84`) ⇒ thiếu là
  ném lỗi. Dạng: `bw:20;50;80#gp:10:<n>;20:<n>;…;a0:<n>` — phần `bw:` là ngưỡng thắng lớn (`Director.ts:342-357` tìm phần bắt đầu bằng `bw`),
  phần `gp:` là **Tiến Trình Mặt Trăng** của từng mức (`betId` → 0…4), client nạp vào `freeProgressByBetId` (`Director9801.ts:84-96`). Mức không
  gửi ⇒ 0 (`DataStore9801.ts:150-155`).
- `jp` = đối tượng 10 khoá `"9801_<k>_GRAND"` với `k` ∈ `1…9, a` (`Config9801.ts:44-55`).
- `exD.ec` tuỳ chọn (`v:<ver>`, `Director9801.ts:48, 103-131`).

### 2.4 Mức cược, ký hiệu, bảng trả, dòng

- Tổng cược = **15 × cược dòng** (BNIMG 7); tiền một dòng = cược dòng × hệ số bảng × hệ số Wild. Cược dòng 100 … 100.000.
- Mã ký hiệu (khớp từng dòng `pl` của BNT với BNIMG 5): `2` nhện · `3` mèo · `4` dơi · `5` ếch · `6` chim (năm ký hiệu cao, `HIGHPAY_SYMBOL`,
  `Config9801.ts:176`) · `7` A · `8` K · `9` Q · `J` J · `Q` lá 10 · `K` Wild · `A` Scatter.
- Bảng trả (bội số cược dòng, 3 / 4 / 5 ô, BNIMG 5): Wild 30/60/150 · nhện 25/50/100 · mèo 20/40/80 · dơi 20/40/80 · ếch 15/30/60 ·
  chim 8/15/40 · A 5/10/25 · K, Q, J 3/8/15 · 10 2/5/10. Scatter không trả.
- 15 dòng: `PAY_LINE_MATRIX` (`Config9801.ts:159-175`, hàng của từng cột; khớp BNIMG 6). Tính từ cột 1 liền sang phải; **mỗi dòng trả một tổ
  hợp, tổ hợp có tiền cao nhất** (BNIMG 7); nhiều dòng cộng dồn.
- Ô mang hậu tố: `"K-2"`, `"K-3"` = Wild × 2 / × 3 (`DataStore9801.ts:140-148, 243-256`); `"A-1"` = Scatter **có** đẩy mặt trăng, `"A"` = không
  (`DataStore9801.ts:225-241`).
- 🔸 Hệ số trên dòng = **tổng** hệ số các Wild trong tổ hợp được trả, Wild không hậu tố tính 0, tối thiểu 1 — khớp BNT: `v` 8 dòng 3 (`K-2` +
  `K-3` ⇒ `;5`), `v` 11 dòng 15 (`K-3` + `K-3` ⇒ `;6`), mọi dòng không có Wild hệ số ⇒ `;1`.
- `pl` mỗi dòng: `"<số dòng>;<số ô>;<tiền, 4 số lẻ>;<ký hiệu>;<hệ số>"` (BNT `v` 5: `"2;4;80000.0000;8;1"` = dòng 2, K × 4 = 8 × 10.000).

### 2.5 Lượt thường và RESPIN (`rg`)

Luật in (BNIMG 1): *mỗi cột tối đa 1 Wild khi ma trận trả kết quả · Wild kề ký hiệu cao **có khả năng** biến chúng thành Wild mới · ma trận
xuất hiện thêm Wild ⇒ nhận thêm 1 lượt quay; ở lượt đó **mọi Wild dính** (sticky)*. Khung client:

- Lượt thường (`ng` ⇒ `s` 1, `ss` 1): `mx` (sau khi Wild lan), `mx0` (trước khi lan, chỉ khi có lan), `sRw` (Wild lan: `"<ô Wild>:<ô>,<ô>;…"`,
  đổi tên ở `DataStore9801.ts:86-97`), `pl`, `wa`, `wat`, `tFp` (mặt trăng **sau** lượt), `isF`.
- 🔴 **Có respin** khi khung mang `rg` (đổi tên thành `respinGame`, `DataStore9801.ts:91`) **hoặc** `rRe` (`respinGameRemain`, MKM:415-417) > 0:
  client xoá dòng thắng, khoá các cột đã kín Wild (`SlotTable9801.ts:153-160`, cột kín ẩn khi quay `:104-106`), đổi Wild thành `K0` giữ chỗ
  (`:190-196`), quay và **gửi `rg`** (`MainGameWriter9801.ts:188-191, 211-244`). Không có ⇒ (nếu `fg` > 0) vào miễn phí, rồi kết thúc.
  ⇒ **khung còn respin không bao giờ mở miễn phí cùng lúc** (respin đi trước, `:188`): `fg` chỉ được gửi ở khung **cuối** chuỗi.
- Khung trả `rg`: client định tuyến theo **chế độ đang chạy** (lượt thường), không theo `s` (`cc-common/…/r011/Director.ts:286-287`) ⇒ đi qua đúng
  kịch bản lượt thường (`makeScriptResultReceive` / `ShowResults`). Ô đọc khác:
  - `ss` **81** ⇒ banner "RESPIN" 2,25 s (`MainGameWriter9801.ts:107-115` mở cutscene `IntroBonusGame` = `RespinCutscene9801`,
    `g9801L.scene` phần tử 360 `sceneType: 9`; `cc-common/…/r007/CustomEnum.ts:51`) **và** bàn dừng với Wild dính (`SlotTable9801.ts:117`:
    `ss` 81 hoặc 2 ⇒ `setUpFakeMatrix`).
  - `ss` 82 chỉ đổi cách nháy dòng (`SlotGameWriter9801.ts:135`). Bản anh em cùng nhà cung cấp đặt tên: `RESPIN 8`, `RESPIN_NORMAL 81`,
    `RESPIN_FREE 82` (`cc30-momotaro-9812/_restored_scripts/r000/Config9812.ts:53-59`) — Bí Ngô không có respin trong miễn phí ⇒ chỉ dùng 81.
  - `s`: client không đọc ở lượt thường (chỉ `2 == s` ở `SlotGameWriter9801.ts:135`) ⇒ gửi **8** theo quy ước trên (khung chung r007 lại đặt
    `RespinGame = 5`, `cc-common/…/r007/CustomEnum.ts:37`; không ảnh hưởng client).
- Phiên vẫn một `id`, `v` + 1 mỗi khung (`gameStateSlot.ts:682-690`). Tiền thắng mỗi khung đi `wa`, cộng dồn `wat`; `isF "T"` ở khung cuối.
- Nối lại: `dataResume` có `rg`/`rRe` > 0 ⇒ client dựng ma trận `nMx`, Wild dính (`resumeNormalWilds`), mặt trăng `tFp`, rồi tự quay và gửi `rg`
  (`MainGameWriter9801.ts:24-94`, `:83`).

### 2.6 Tiến Trình Mặt Trăng (mang sang giữa các phiên, theo mức cược)

- 5 mốc 0…4 (BNIMG 2; `GameModeUIObject9801.ts:103` mốc 4 = đầy). Tối đa **2 Scatter** trên ma trận (BNIMG 2). Mỗi `"A-x"` đẩy +1
  (`DataStore9801.ts:225-241`, `moonIndex` tăng theo từng Scatter có hậu tố).
- Đạt mốc cuối ⇒ **8 lượt miễn phí** (BNIMG 2; BNT `v` 1 `fg 8, fRe 8, fta 8`). Vào miễn phí, client đặt mức đó về 0
  (`MainGameWriter9801.ts:301-310`).
- `tFp` ở mọi khung = tiến trình của mức sau bước; client lưu khi `> 0` (`MainGameWriter9801.ts:116-122`).
- BNT `v` 1: hai `"A-1"` đưa 2 → 4 (chơi thử mở ở 2: `UIManager9801.ts:128-136` đặt `"70"` = 2 cho bài dạy).

### 2.7 Vòng miễn phí (`fg` ⇒ `s` 2, `ss` 2)

Luật in (BNIMG 3, 4) và BNT `v` 2–14 (khung `v` ở dưới là `v` của bản ghi):

- Wild **dính tới hết vòng**. Không có Scatter (`FREE_SYMBOLS`, `Config9801.ts:148`).
- Wild lan **luôn** sang mọi ký hiệu cao kề (trên, dưới, trái, phải) — BNT `v` 4, 7, 8, 11, 13, 14 khớp từng ô; `sRw`, `mx0`.
  🔸 Wild được ghi là **nguồn** của một ô lan (phần trước `:` của `sRw`) không theo thứ tự nào bản ghi cho thấy (`v` 8 ô 4 ⇐ 7 dù 1 cũng kề;
  `v` 11 ô 12 ⇐ 13 dù 9 kề; `v` 13 ô 5 ⇐ 4 dù 2, 8 kề). Client chỉ dùng nó để vẽ hoạt cảnh lan (`scaredHighpays`) ⇒ nguồn nào kề cũng được.
- Wild lan đôi khi mang hệ số: BNT có **10** Wild lan (`v` 4: 1, 9, 11, 13 · `v` 7: 2 · `v` 8: 4 · `v` 11: 3, 12 · `v` 13: 5 · `v` 14: 6), 3 mang hệ số (`v` 4 ô 11 `K-3`, `v` 7 ô 2 `K-2`, `v` 11 ô 3 `K-3`); không Wild **rơi** nào mang hệ số.
- Cột đủ 3 Wild ⇒ **+2 lượt** (`fg` 2, `nFRi` = chỉ số cột, `FreeGameWriter9801.ts:121-132`; BNT `v` 4, 7, 11, 13); `fRe`, `fta` tăng theo.
- **15 ô Wild ⇒ nổ GRAND và vòng kết thúc ngay** dù còn lượt (BNIMG 4; BNT `v` 14: `jpAmt 100001500`, `jp ["9801_7_GRAND;1.000015E8"]`,
  không `fRe`, `isF "T"`, `wat` = `fa` + hũ = 207.161.500).
- `wt` (`"BIG"` / `"SUPER"`) + `bwa` do **server** gửi ở khung thắng lớn (`SlotDirector9801.ts:326-353` không hiện gì khi thiếu `wt`); BNT:
  34,5–39 lần cược ⇒ `BIG` (`v` 8–10), 147–305 lần ⇒ `SUPER` (`v` 11–13); ngưỡng 20 / 50 / 80 (`bw:`) khớp.
- Hết lượt (`fRe` ≤ 0, không `fg`) ⇒ bảng tổng `wat` (`FreeGameWriter9801.ts:134-187`).

### 2.8 Hũ, chơi thử

- GRAND mỗi mức: **mầm 10.000 × cược dòng** (= 666,67 × tổng cược) — `DEFAULT_TRIAL_JACKPOT` 1e8 ở mức 7 (cược dòng 10.000), BNT `trialJpl` mức
  1…a = 1.000.000 … 1.000.000.000. **Góp 1% tổng cược**: BNT `v` 1 mức 7 = 100.001.500 (+1.500 trên cược 150.000).
- Chơi thử: client phát lại BNT (một phiên) rồi gửi `ngt`; vào chơi thử mọi mặt trăng về 0 (`DataStore9801.ts:126-129`).
- `MAX_SPIN_TRIAL` 20 (`Config9801.ts:179`): hết 20 lượt thử client hỏi về chế độ thật.

### 2.9 Chưa có nguồn (đề xuất ở THIET-KE)

Trọng số cuộn; xác suất Wild lan ở lượt thường ("có khả năng"); xác suất Scatter có / không đẩy mặt trăng; xác suất và giá trị hệ số Wild;
nghĩa `ss` 82; Wild lan có lan tiếp trong cùng lượt không; RTP; mầm và góp hũ ngoài chơi thử.

## 3. Frankenstein (433, `"9765"`)

| Viết tắt | Tệp |
|---|---|
| SL | `_restored_scripts/_chunks_common/slotlib.ts` (`eno.Game`, `slotlib 1.0.3-build-20260817`, SL:9332) — **không** có bản riêng trong bundle |
| GNW / SH | `_restored_scripts/_chunks_common/game-network.ts` / `…/sharelib.ts` |
| FR: | `cc30-frankenstein-9765/_restored_scripts/` (r000–r008) |
| CC/ | `cc-common/_restored_scripts/` (khung "SlotModule" r070–r112) |
| SCN | `cc30-frankenstein-9765/g9765P.scene` (số = chỉ số đối tượng trong mảng JSON) |
| TD[n] | `cc30-frankenstein-9765/scripts/TutorialData9765.json` — **1 phiên, 18 khung** (người chơi thử, `bt` 1764227518700 ≈ 2025-11-27). Khung [n] bắt đầu ở dòng: [0] 4 · [1] 71 · [2] 129 · [3] 182 · [4] 249 · [5] 326 · [6] 393 · [7] 447 · [8] 515 · [9] 569 · [10] 633 · [11] 702 · [12] 765 · [13] 826 · [14] 887 · [15] 967 · [16] 1042 · [17] 1108 |
| FRIMG Info_n / Paytable_n | `cc30-frankenstein-9765/data/Sprites/9765_Info_Paytable/9765_Info_n.png` / `9765_Paytable_n.png` |
| FRIMG TT_x | `cc30-frankenstein-9765/data/Sprites/9765_TooltipPaytable/9765_Paytable_x.png` |

⚠️ Bẫy đọc ảnh: chữ luật trong `9765_Info_*.png` là **chữ trắng trên nền trong suốt** — xem trên nền trắng thì mất hết, chỉ còn chữ màu.
Phải ghép lên nền tối mới đọc được.


### 3.0 Tóm tắt, và prompt sai ở đâu

**Game:** lưới **5 cột × 3 hàng**, **20 dòng cố định** (không phải "ways"). Ký hiệu thường 2–9, J, Wild `K`; hai loại **Pin năng lượng**:
Pin Mini `A1` (1 ô) và Pin Mega `A` (khối 2×2). Ba cơ chế: (1) **Tiền Thưởng tức thì** ("Hồi Sinh Frankenstein", Instant Cash) khi ≥ 6 ô pin
trong một lượt: ×5…×500 tổng cược, đủ 15 ⇒ **JACKPOT**; (2) Pin Mega **đủ 2×2** ⇒ **10 lượt miễn phí**; (3) trong miễn phí, ≥ 5 Pin Mini ⇒
**"Tiếp Năng Lượng"** = respin dính pin bằng lệnh `rg`. **Một hũ duy nhất GRAND** mỗi mức cược.

| # | Prompt ghi | Kết luận | Bằng chứng |
|---|---|---|---|
| 1 | Cuộn 5×4, 1024 ways | **SAI** — 5×3, 20 dòng | `FR:r008/TableModuleConfig9765.ts:26` `TABLE_FORMAT = [3,3,3,3,3]`; `FR:r001/GameConfig97652.ts:25` `PAY_SYSTEM = LINES`; 20 dòng `FR:r007/PaylineConfig9765.ts:24-45`; FRIMG Info_6 "ma trận 3 hàng 5 cột với 20 dòng trả thưởng"; mọi `mx` của TD có 15 ô |
| 2 | "Respin (quái vật hồi sinh)" | **Sai tên, đúng một nửa cơ chế** — respin có thật nhưng là "Tiếp Năng Lượng", chỉ trong vòng miễn phí, kích hoạt bởi ≥ 5 Pin Mini; "Hồi Sinh Frankenstein" là thang Tiền Thưởng 6–15 pin, ở cả lượt thường | FRIMG Info_3 (dòng cuối), Info_4; FRIMG Info_2 ("HỒI SINH FRANKENSTEIN … từ 6 Pin … nhận ngay Tiền Thưởng"); `FR:r003/FreeGameWriter9765.ts:32-79` (chỉ writer miễn phí có `makeScriptStartRespinning`) |
| 3 | "TopUp (thanh sét)" | **SAI** — không có chế độ TopUp. "Thanh pin" hai bên là bảng Tiền Thưởng (InstantCash) | Scene chỉ có hai chế độ: thường + `type 2` (SCN 476: `MainGamePrefab`, `FreeGamePrefab`); `FR:r005/InstantCashPaytableManager9765.ts:25, 76, 155-158` (thang 10 nấc, `M = 15` là JP); sprite `9765_MainG_Battery_No1..9`, `NoJP` |
| 4 | 4 tầng hũ Mini/Minor/Major/Grand | **SAI** — một tầng GRAND mỗi mức | `FR:r001/GameConfig97652.ts:29-41` chỉ khoá `*_GRAND`; TD[*] `trialJpl` 10 khoá `9765_<1..9,a>_GRAND`; TD[12] `jp ["9765_4_GRAND;7500100.0"]`; SCN 810/813: `JackpotModule` và `TrialJackpotModule` mỗi cái **1** `JackpotModuleItem` (kiểu mặc định GRAND, `CC/r098/JackpotModule.ts:28`) |
| 5 | Có TopUpDirector / ResurrectDirector / FreeDirector | **SAI hai phần ba** — chỉ có `NormalGameDirector9765` + `FreeGameDirector9765` (và hai writer) | danh sách tệp `FR:r003/` (4 tệp: `FreeGameDirector9765`, `FreeGameWriter9765`, `NormalGameDirector9765`, `NormalGameWriter9765`) |
| 6 | slotlib: `nm` (khung), `fm` (free), `jud` (nổ hũ), `pt` (paytable) | **SAI cả bốn** | `nm`→`nextMode` (SL:3076-3078), `fm`→`fromMode` (SL:3082-3084); `jud` là **tên sự kiện** cập nhật số hũ, không phải nổ hũ (SL:8380-8387); `pt` là **bảng đổi khoá** `MsgKeyMapping` (SL:2579-3097, xuất ra ở SL:519-522), không liên quan bảng trả |

Khảo sát cũ §15.5 đúng ở mọi điểm đã kiểm lại (5×3, 20 dòng, `LINE_NUMBER 25` lệch, A1/A, `fBi`/`hBi`, 6–14 pin ×5…×500, 15 ⇒ JACKPOT,
Pin Mega đủ ⇒ 10 lượt, ≥ 5 Pin Mini ⇒ `rg`, một GRAND, thang 10 mức tổng = 20 × giá xu).


### 3.1 Lệnh lên

#### 3.1.1 Đường gửi

- Mọi lệnh đi qua `_clientSendRequest` (SL:7832-7847): gắn `token`, `serviceId` (SL:7838-7841), đổi khoá bằng `L(a, pt)` và đổi tên lệnh qua bảng
  `Ne` (SL:7842; `Ne` ở SL:7478-7493), gửi `executeCommand({event, data, version})` với `version = GameConfig.SERVER_VERSION` (SL:8748).
  `SERVER_VERSION` **không khai báo** ở `FR:r001/GameConfig97652.ts` lẫn `CC/r091/GameConfig.ts` ⇒ `undefined` (khác Ông Đồ `v: 2`).
- `L` = `eno.CommonUtils.mapObjectKey` (SL:7497; thân ở SH:782-800): với mỗi khoá có trong `pt` thì đổi sang `pt[k].name`; `type: Boolean` ⇒
  giá trị = `"T" == v`; `keepKey` giữ cả khoá cũ; đệ quy vào đối tượng/mảng; khoá lạ giữ nguyên.
- Mã lệnh: `new CommandManager(t, 1, "cId")` (SL:8237) — khoá `cId`, **đồng thời tối đa 1 lệnh** (Na Tra: 3).
- Bảng tên lệnh rút gọn (`Ne`, SL:7478-7493): `client-normal-spin-request`→`ng`, `client-free-spin-request`→`fg`, `client-mini-game-request`→`mg`,
  `client-free-spin-option-request`→`fo`, `client-respin-request`→`rg`, `client-join-game-request`→`jg`, chơi thử `ngt fgt mgt fot rgt lgt`,
  `lng`, `lngt`.

#### 3.1.2 Lệnh game này thật sự gửi (khoá sau khi đổi)

| Lệnh | Thân (sau `pt`) | Khi nào | Đồng hồ (`Oe`) | Nguồn |
|---|---|---|---|---|
| `jg` | `{c:"<URL code>", env:1\|2, tkn, sId:"9765", cId}` | khởi tạo mạng; `env` 2 khi đăng nhập iframe | 10 s, hết ⇒ DIE (SL:7232-7238) | SL:7859-7872 (`code`→`c` qua `pt` SL:2952-2954). **Không có `eId`** (Na Tra có) |
| `ng` | `{bId:"40", l:"VI", tkn, sId, cId}` | bấm quay (kể cả tự động) | 5 s ⇒ PANIC (SL:7246-7252) | SL:7577-7590 (`l = window.languageCode \|\| "VI"`); `sendNormalSpin` chỉ truyền `betId` (SL:9161-9164) ⇒ **không có `bLn`** |
| `fg` | `{tkn, sId, cId}` | mỗi lượt miễn phí | 5 s ⇒ PANIC (SL:7260-7266) | SL:7632-7640; gọi từ `FreeGameDirector._sendSpinToNetwork` (SL:4929-4932) |
| `rg` | `{tkn, sId, cId}` | mỗi bước respin, khi khung vừa nhận có `nm` = 8 | 5 s ⇒ PANIC (SL:7344-7350) | SL:7726-7734; `_sendRespinToNetwork` (SL:4789-4797) chạy trong script `PlayRespinGameMode` (SL:4316-4329) |
| `glt` | `{sId:"9765", objectId:<userId>, stateType:"9765", tkn, cId}` | hết 5 s chờ kết quả (PANIC) | 10 s ⇒ PANIC (SL:7351-7357) | SL:7808-7818, 7735-7746 |
| `ngt` / `fgt` / `rgt` | như `ng` / `fg` / `rg` | chơi thử, **sau khi** phát xong TD (§9.2) | `ngt`/`fgt` 10 s DIE (SL:7267-7280); `rgt` 5 s DIE (SL:7407-7413) | SL:7577-7590, 7632-7640, 7726-7734 |
| `lgt` | `{tkn, sId, cId}` | rời chơi thử | `recoverEvent "NONE"` (SL:7456-7462) | SL:7747-7752, gọi ở `switchToRealMode` (SL:9217-9230) |

**Không gửi:** `fo` (không có chế độ chọn), `mg`, `gg`, `lng`, `lngt`, `fot`, `mgt`, `jge`, `client-join-game-trial-request` (`triggerJoinTrial`
SL:7572 không ai gọi). Scene chỉ dựng hai chế độ `NORMAL_GAME` (1) và `FREE_GAME` (2) (SCN 476).

#### 3.1.3 Bảng `pt` (SL:2579-3097) — các mục game này dùng

`pt` dùng **cả hai chiều** (khoá dài→ngắn cho lệnh lên, ngắn→dài cho khung xuống), y như MKM của Na Tra (HOP-DONG §2.2):

- Lên: `serviceId`→`sId` (2856), `token`→`tkn` (2862), `betId`→`bId` (2865), `code`→`c` (2952), `commandId`→`cId` (2859).
- Xuống, khung lượt: `uId`→userId (2580), `sId`→serviceId (2583), `cId`→commandId (2586), `cIdt`→gameCommandId (2589), `wat`→winAmountPS (2592),
  `wa`→winAmount (2595), `jpAmt`→jackpotWinAmount (2607), `bId`→betId (2613), `nMx`→normalGameMatrix (2616), `nLn`→normalGamePayLines (2622),
  `fRe`→freeGameRemain (2631), `fta`→freeGameTotal (2634), `fMx`→freeGameMatrix (2637), `fa`→freeGameWinAmount (2658), `v`→version (2682),
  `isF`→isFinished, Boolean (2721), `isT`→isTrialMode, Boolean (2725), `tJ`→trialJpl (2732), `tJW`→trialJplWin (2738), `rMx`→respinGameMatrix (2765),
  `rRe`→respinGameRemain (2774), `rta`→respinGameTotal (2777), `ss`→subState (2783), **`cfa`→totalFreeSpinWinAmount (2786)**, `pro`→promotion (2823),
  `jp`→jackpot (2853), `cd`→code (2877), `mx`→matrix (2892), `s`→state (2898), `pl`→payLines (2901), `fg`→freeGame (2904), `opt`→selectedOption (2907),
  `wt`→winType (2931), `bwa`→bigWinAmount (2934), `bwc`→bigWinConfig (2937), **`nm`→nextMode (3076)**, `ac`→nextMode (3079), **`fm`→fromMode (3082)**.
- Xuống, lúc vào: `exD`→extendData (2829), `mDP`→metaDataPromotion (2835), `mb`→mBet (2838), `eb`→eBet (2841), `ed`→eData (2847),
  `gCN`→groupChannelName (2850), `jp`→jackpot (2853).
- Khoá riêng của bundle (không có trong `pt`, giữ tên rồi `DataStore9765` đổi): `fBi`→fullBonusIndexes, `hBi`→halfBonusIndexes,
  `rSi`→respinSymbolIndexes, `nIr`→newIndexesRespin, `icAmt`→instantCashWinAmount (`FR:r001/DataStore9765.ts:27-34`). Mục `cfa` của bảng này
  (:33) là **mã chết**: `pt` đã đổi `cfa` thành `totalFreeSpinWinAmount` trước đó, và writer đọc đúng tên đó (`FR:r003/FreeGameWriter9765.ts:118, 225, 264`).

🔴 Hệ quả hai chiều: server gửi `commandId`/`serviceId`/`code` thì client đọc ra `cId`/`sId`/`c` và **mọi kiểm hỏng** ⇒ luôn gửi dạng ngắn
(`cId`, `sId`, `cd`, `bId`…) như TD.


### 3.2 Vào game — `jg` ⇒ `client-join-game-result` (hoặc `jgr`)

- Tên sự kiện: `jgr`/`sud`/`spu`/`erp` được `EventManager` đổi sang tên dài (GNW:388-394, 468) ⇒ tên ngắn và dài đều được. Đăng ký ở SL:7878-7890.
- Xử lý: SL:7918-7932 (tầng mạng) rồi `_onJoinGameSuccess` SL:8837-8884. **Không có mẫu trong TD.**

| Ô (ngắn → dài) | Bắt buộc | Nghĩa / client làm gì | Nguồn |
|---|---|---|---|
| `cId` | **có** | phải bằng `cId` của `jg` | SL:7920 |
| `exD` → `extendData` | **có** (đối tượng) | thiếu ⇒ `i.metaDataUser` ném TypeError | SL:7927 |
| `exD.metaDataUser.currentWalletAmount` | không | rỗng thì tầng mạng tự điền số dư đang có | SL:7927, 8845 |
| `exD.mb` → `mBet` | **trên thực tế có** | thang cược (§3); vắng thì không gọi `parseBetConfig` ⇒ không có mức nào | SL:8843, 8881 |
| `exD.eb` → `eBet` | không | game không có mức phụ; vắng thì khoá phụ mặc định `"0"`, hệ số 1 | SL:2321-2336, 2370-2373; `CC/r091/GameConfig.ts:30` |
| `exD.ec` | không | `"c:VND#v:<ver>"` (tách `#` rồi `:`, SL:1047-1057). 🔴 Có `ec` mà **thiếu `c:`** ⇒ `c` = undefined ⇒ `c.toUpperCase()` ném lỗi | SL:8847-8863 (ném ở :8857) |
| `exD.ed` → `eData` | không | `"bw:<big>;<mega>;<super>"` (tách `#`, `:`; `bw` → `bigWinConfig`, `ebi` → mức phụ) | SL:3774-3793; ngưỡng dùng ở `CC/r093/WinEffectModule.ts:99` (`megaRate = bw[1]`, `superRate = bw[2]`; mặc định `superRate 25`, `megaRate 40`, :27, 30) |
| `exD.mDP` | không | khuyến mãi — **không gửi** | SL:7927, 8860 |
| `jp` → `jackpot` | nên có | **đối tượng** 10 khoá `"9765_<k>_GRAND": <số>` (k ∈ `1..9`, `a`); 🔴 vắng `jp` thì **không đăng ký nghe `jud`** | SL:8885 → `setJackpotData` SL:1596-1611, `registerJackpotUpdate` SL:1612-1614 |
| `gCN` → `groupChannelName` | không | kênh hũ client mở; không gửi thì không mở kênh nào (Na Tra luôn mở `presence-…-notify`, ở đây **không**) | SL:7923, 8430-8432 |
| `<userId>` | không | phiên dở: `isF` = `"F"` ⇒ `dataResume`, `currentPSData` lấy `id`/`v` của nó | SL:7924; §9.1 |

Khoá hũ: `_parseJackpotKey` bỏ tiền tố `JP_PREFIX_EVENT "9765_"` (`FR:r001/GameConfig97652.ts:24`), tách `_` ⇒ `keyBet` = phần đầu, `type` = phần
cuối (SL:1629-1645); khoá không có mã tiền tệ được chấp nhận khi tiền tệ là VND (SL:1647-1656). Nhãn hũ hiện theo `betKey` của mức đang chọn
(`handleBetChanged` lấy `betId[0]`, SL:1587-1592).


### 3.3 Mức cược

- **Thang thật** (FRIMG Info_6): "Tổng cược: 20 x [Giá xu]; Giá xu: 50 | 100 | 250 | 500 | 1,000 | 2,500 | 5,000 | 10,000 | 25,000 | 50,000"
  ⇒ tổng cược **1.000 · 2.000 · 5.000 · 10.000 · 20.000 · 50.000 · 100.000 · 200.000 · 500.000 · 1.000.000** (10 mức).
- Khớp ba nguồn độc lập: hũ chơi thử `DEFAULT_TRIAL_JACKPOT.VND` = 750× từng tổng cược trên (`FR:r001/GameConfig97652.ts:31-40`: 75e4 … 75e7);
  `DEFAULT_TRIAL_BET_ID "40"` (:27) và TD[0] ví 10.000.000 → 9.990.000 (trừ 10.000) ở `bId "40"`; mọi dòng `pl` của TD = hệ số × 500 (= 10.000 / 20).
- **Config không có thang** (khác Na Tra/Ông Đồ): bundle không khai báo `BETS`; server quyết toàn bộ bằng `mb`.
- `mb` phải là **tổng cược**, khoá **một ký tự** (`parseBetConfig` lấy `split(";")[0][0]`, SL:2324-2326) ⇒ mức thứ 10 dùng khoá **`a`**
  (khớp `a_GRAND` ở :40 và `9765_a_GRAND` của TD). Gửi:
  `mb = "1;1000,2;2000,3;5000,4;10000,5;20000,6;50000,7;100000,8;200000,9;500000,a;1000000"`.
  Thứ tự hiển thị = `Object.keys` (khoá số tăng dần, rồi `a`).
- `eb`: không cần. Vắng thì `extraBets = {}`, khoá phụ mặc định `"0"` (`DEFAULT_EXTRA_BET`, `CC/r091/GameConfig.ts:30`; SL:2370-2373), hệ số 1
  (getter `extraBetValue`, SL:2284-2288). Có thể gửi `"0;1"` cho tường minh.
- `bId` = `betKey + extraBetKey` (getter SL:2274-2278) ⇒ `"10"`, `"20"` … `"90"`, `"a0"`. TD: `"40"`.
- Tổng cược: `PAY_SYSTEM = LINES` (`FR:r001/GameConfig97652.ts:25`) ⇒ bộ quản lý `Rt` (SL:8686-8688, 3642-3658):
  `betDenom = mBet[k] / LINE_NUMBER`, `totalBet = betDenom × extra × LINE_NUMBER` = **`mBet[k]`** (SL:2229-2237). Client trừ đúng số này trên nhãn
  ví lúc bấm (`_updateWalletAfterSpin`, SL:5604-5613) và chặn quay khi ví < tổng cược (SL:5506-5520, 6023-6026).
- Giá trị cược một dòng (dùng trong bảng trả) = tổng cược / **20**; Tiền Thưởng và hũ tính theo **tổng cược** (§7).
- Mức mặc định: `DEFAULT_BET "1"` (`CC/r091/GameConfig.ts:29`; SL:2366-2369), trừ khi `localStorage` còn mức cũ (SL:2352-2363, 2382-2386).
- 🔴 `LINE_NUMBER = 25` (`FR:r001/GameConfig97652.ts:26`) sai so với 20 dòng thật (§10, tật 1).


### 3.4 Ký hiệu, cuộn, dòng, bảng trả

#### 3.4.1 Lưới và ma trận

- 5 cột × 3 hàng (`TABLE_FORMAT [3,3,3,3,3]`, `FR:r008/TableModuleConfig9765.ts:26`). `mx` = 15 mã **theo cột, hàng 0 ở trên**: cuộn `i` = `mx[3i..3i+2]`
  (`convertSlotMatrix`, SL:8490-8498). Kiểm bằng TD: mọi dòng `pl` của 18 khung tái tạo đúng với cách đọc này (§8).

#### 3.4.2 Ký hiệu (hình: `cc30-frankenstein-9765/data/Sprites/9765_StaticSymbols/9765_<mã>.png`)

| Mã | Hình | Trả 3 / 4 / 5 (hệ số × cược một dòng) | Nguồn số | Đã thấy trả trong TD |
|---|---|---|---|---|
| `K` | Wild (khung điện) | 20 / 40 / 100 | FRIMG Paytable_1; FRIMG TT_K_2 | (chỉ thay thế; hoà với 5×4, §4.4) |
| `2` | Frankenstein | 20 / 40 / 100 | FRIMG Paytable_1; FRIMG TT_K_2 | ×3, ×4, ×5 |
| `3` | nhà khoa học | 15 / 30 / 60 | FRIMG Paytable_1; FRIMG TT_3 | — |
| `4` | bộ não | 12 / 25 / 50 | FRIMG Paytable_1; FRIMG TT_4 | ×3, ×4 |
| `5` | bình thuốc | 10 / 20 / 40 | FRIMG Paytable_1; FRIMG TT_5 | ×3, ×4 |
| `6` | ống DNA | 8 / 15 / 30 | FRIMG Paytable_1; FRIMG TT_6 | — |
| `7` | A | 5 / 10 / 20 | FRIMG Paytable_1; FRIMG TT_7_8 | — |
| `8` | K (chữ) | 5 / 10 / 20 | FRIMG Paytable_1; FRIMG TT_7_8 | — |
| `9` | Q | 3 / 5 / 10 | FRIMG Paytable_1; FRIMG TT_9_10 | — |
| `J` | J | 3 / 5 / 10 | FRIMG Paytable_1; FRIMG TT_9_10 | ×3 |
| `A1` | Pin Mini (1 ô) | không trả theo dòng | FRIMG Paytable_1 ("Pin năng lượng … không có giá trị trả thưởng"); FRIMG TT_A1 "6 PIN TRỞ LÊN NHẬN NGAY TIỀN THƯỞNG" | — |
| `A` | Pin Mega (khối 2×2, 4 ô `"A"` trong `mx`) | không trả theo dòng | FRIMG Paytable_1; FRIMG TT_A "KÍCH HOẠT VÒNG QUAY MIỄN PHÍ"; `MEGA_SYMBOL_CODE "A"`, `MEGA_SIZE (2,2)` (`FR:r008/TableModuleConfig9765.ts:24-25`) | — |

- Dải cuộn giả của client (khi đang quay): `2 3 4 5 6 7 8 9 J K` mọi cột (`RANDOM_SYMBOLS_CODE`, `FR:r008/TableModuleConfig9765.ts:27`); `A1` giả chen vào
  khi quay (`BLUR_PIN_VALUE`, `FAKE_PIN_RESPIN`, :31-32; `FR:r008/MegaReelModule9765.ts:322-341`). **Không có trọng số thật.**
- Sprite mờ của `J` mang tên `9765_10.png` (`…/9765_BlurSymbol/9765_10.png`); mã trên dây vẫn là `J` (TD).

#### 3.4.3 20 dòng (hàng của từng cột 1→5; 0 = trên)

Từ `FR:r007/PaylineConfig9765.ts:24-45`, trùng `FR:r006/BetHistoryConfig9765.ts:25-46` và FRIMG Paytable_2:

```
 1 [0,0,0,0,0]   2 [0,0,1,2,2]   3 [0,1,0,1,0]   4 [0,1,1,1,0]   5 [0,1,2,1,0]
 6 [0,2,0,2,0]   7 [1,0,0,0,1]   8 [1,0,1,0,1]   9 [1,1,0,1,1]  10 [1,1,1,1,1]
11 [1,1,2,1,1]  12 [1,2,1,2,1]  13 [1,2,2,2,1]  14 [2,0,1,0,2]  15 [2,0,2,0,2]
16 [2,1,0,1,2]  17 [2,1,1,1,2]  18 [2,1,2,1,2]  19 [2,2,1,0,0]  20 [2,2,2,2,2]
```

#### 3.4.4 Luật dòng (FRIMG Info_6, FRIMG Paytable_1; kiểm bằng TD)

- Tính từ cột 1, liên tiếp sang phải; mỗi dòng chỉ trả **tổ hợp giá trị cao nhất**; "Giá trị dòng thắng = [Hệ số thưởng] × [Giá trị cược 1 dòng]";
  tổng thắng = tổng các dòng (FRIMG Info_6).
- `K` thay mọi ký hiệu **trừ Pin** (FRIMG Paytable_1). Pin `A`/`A1` **cắt** dòng: TD[7] dòng 1 = `4,4,A1,…` không trả.
- `K` đứng đầu tự trả như ký hiệu riêng (20/40/100). **Hoà** giữa "chuỗi K" và "ký hiệu thường": server cũ báo **ký hiệu thường**:
  TD[7] dòng 12 và 13 đều là `K,K,K,5,7` — K×3 = 20 và 5×4 = 20 ⇒ `pl` ghi `"12;4;10000.0000;5"` (TD dòng ~ 447+).
- Định dạng `pl` (một chuỗi mỗi dòng thắng): `"<số dòng>;<số ô khớp>;<tiền>;<mã ký hiệu>[;<hệ số>]"` (`convertPayLine`, SL:8511-8524).
  TD dùng 4 trường, tiền 4 chữ số lẻ (`"1;5;50000.0000;2"`); client đọc `Number()` ⇒ server gửi số nguyên được. Trường cuối chứa chữ `R` ⇒ client coi là
  dòng phải-sang-trái (`isRightPayLine`, `CC/r082/SlotTablePaylineData.ts:119-122`) — mã ký hiệu của game không có `R` nên vô hại.
- Không có Scatter trả tiền. (`SYMBOL_CONFIG` mặc định ghi Scatter = `"A"` ở `CC/r091/GameConfig.ts:169-172` chỉ là cấu hình chung.)


### 3.5 Khung xuống theo chế độ — `state-updated` (hoặc `sud`, hay các tên `n f r nor fre o frO bon b gam lig pow adv ln`)

Tên khung được đăng ký ở SL:7883; tên ngắn đổi thành `state-updated` (SL:7775-7777). Kiểm ở `_fireEventStateUpdated` (SL:7947-7963):
`cId` phải đúng lệnh đang chờ; rồi `_checkMismatchData` (SL:7796-7805, **chỉ ở chế độ thật**): khung của `ng` phải có `v` ≤ 1; khung sau cùng `id`
phải đúng `v` + 1, sai ⇒ "lệch dữ liệu", thoát. Sau đó `parseDataPS` (SL:3700-3711) gắn `totalBet`, `betDenom`, `isResume` và chuẩn hoá `nextMode`.

#### 3.5.1 Ô chung mọi khung

| Ô | Nghĩa | Nguồn |
|---|---|---|
| `id`, `v` | phiên chơi + phiên bản; `v` tăng 1 cho **mọi** khung, kể cả khung respin (TD: 1…18) | SL:7796-7805 |
| `cId` | đúng lệnh | SL:7951-7953 |
| `s` → `state` | **1** thường · **2** miễn phí · **8** respin. 🔴 `s` = 8 bắt buộc ở khung trả lời `rg`: client chọn `_stopRespinningTable` thay vì `_stopSpinningTable` bằng `getCurrentMode() === 8` | SL:3761-3763 (`getCurrentMode` = `parseInt(state)`), 4255-4280 |
| `nm` → `nextMode` | **bắt buộc** (`FAKE_NEXT_MODE = false`, `FR:r001/GameConfig97652.ts:28`; SL:3750-3757). Vắng ⇒ `NaN`, log "NEXT MODE IS INVALID" (SL:9308-9312) và luồng chế độ hỏng. Giá trị: **1** về thường / phiên xong · **2** (vào / tiếp) miễn phí · **8** cần một bước respin | SL:4417-4428, 4557-4612, 4922-4928 |
| `fm` → `fromMode` | đường chế độ từ lượt trả tiền: TD `"1:2"` ở khung miễn phí, `"1:2:8"` ở khung respin, vắng ở khung thường. Dùng dựng cây nối lại (§9.1) và giữ hình Mega khi về bàn thường (`"1:2" === fromMode`, `FR:r008/SlotTableModule9765.ts:148-153`) | SL:3712-3746 |
| `bId` | mức cược của phiên (TD gửi ở mọi khung); bắt buộc ở phiên dở (§9.1) | SL:5671-5679 |
| `isF` | `"T"` ⇒ phiên xong ⇒ mở lại nhãn ví (`_resumeWallet` chỉ chạy khi `isFinished`) | `CC/r107/GameModeDirectorModule.ts:626-629`; `FR:r003/NormalGameWriter9765.ts:274-276` |
| `isT` | `"F"`; client **không** kiểm (khác Na Tra GSS:901) | — |
| `opt` | 🔴 **không được gửi**: `nextMode 2` + `selectedOption` ⇒ thành `21/22` (SL:3755-3756), mà scene chỉ có chế độ 1 và 2 ⇒ "Game mode is not implemented" | `CC/r091/GameDirector.ts:133-140`; SCN 476 |
| `bt`, `rt`, `pro`, `isFinishedTutorial`, `isTrialMode`, `wallet` | server cũ gửi; client game này không đọc (`pro`→`promotion` chỉ đọc khi có lỗi khuyến mãi) | grep SL |

#### 3.5.2 Khung lượt thường (`ng` ⇒ `s` = 1)

| Ô | Nghĩa | Nguồn |
|---|---|---|
| `mx` | 15 mã (§4.1); có thể chứa `A` (Mega) và `A1` | TD[0] |
| `fBi` | mảng chuỗi, mỗi chuỗi = 4 chỉ số của **một Pin Mega đủ** (cột trái trước, tăng dần): `["7,8,10,11"]` = cuộn 3–4, hàng 2–3 (đánh số từ 1) | `FR:r008/SlotTableData9765.ts:50-70`; TD[0] dòng 23 |
| `hBi` | mảng chuỗi `"i,j"` = **nửa** Mega thấy được (một hàng, hai cột kề: `i` ở cột `⌊i/3⌋`, `j` ở cột kế); hàng trên ⇒ nửa dưới của Mega lộ ra, hàng dưới ⇒ nửa trên. **Không có mẫu trong TD** — dạng suy từ bộ đọc | `FR:r008/SlotTableData9765.ts:71-84`; `FR:r006/BetHistoryGameMode9765.ts:63-107` |
| `pl`, `wa`, `wat` | dòng thắng; `wa` = **dòng + `icAmt`** của khung (client hiện phần dòng là `wa − icAmt`); `wat` = cả phiên | `FR:r003/NormalGameWriter9765.ts:41-54`; `CC/r091/GameDataStore.ts:101-107` |
| `icAmt` | Tiền Thưởng tức thì khi ≥ 6 ô pin (`A` + `A1`) — §7.1 | `FR:r003/NormalGameWriter9765.ts:55-84`; `FR:r001/DataStore9765.ts:44-46` |
| `fg`, `fRe`, `fta` | Pin Mega đủ ⇒ `fg` = `fRe` = `fta` = **10**, `nm` 2, `isF "F"` | TD[0]; `CC/r107/FreeGameDirectorModule.ts:70-75` (`freeGameRemain \|\| freeGame`) |
| `jp`, `jpAmt` | 15 ô pin ⇒ JACKPOT: `jp ["9765_<k>_GRAND;<tiền>"]` (phần tử **cuối** được đọc) + `jpAmt` | `CC/r091/GameDataStore.ts:136-146`; `FR:r003/NormalGameWriter9765.ts:160-199` |
| `bwa`, `wt` | thắng lớn: cần **cả hai** (`isBigWin`); `wt` ∈ `BIG`/`MEGA`/`SUPER` | `CC/r091/GameDataStore.ts:109-134`; `FR:r002/WinEffect9765.ts:25-27` |
| `nm`, `isF` | không tính năng ⇒ `nm 1`, `isF "T"` (một khung = cả phiên); vào miễn phí ⇒ `nm 2`, `isF "F"` | SL:4559-4612 |

🔴 Mọi ô `"A"` trong `mx` phải được mô tả bởi `fBi` hoặc `hBi`: `SlotTableSoundEffect9765` đọc `this.megaData[i][0].reel` cho mỗi cột có `"A"`
(`FR:r008/SlotTableSoundEffect9765.ts:50-55`), mà `formatMegaData()` trả `[]` khi không có `fBi`/`hBi` (`FR:r008/SlotTableData9765.ts:50-87`)
⇒ `undefined[0]` ném TypeError. Có thể nhiều Mega một lượt (`haveMultiMegaSymbols`, `FR:r001/DataStore9765.ts:47-50`; BEAUTY_MATRIX hai Mega,
`FR:r008/TableModuleConfig9765.ts:28`).

#### 3.5.3 Khung lượt miễn phí (`fg` ⇒ `s` = 2)

| Ô | Nghĩa (TD) |
|---|---|
| `mx`, `pl` | như lượt thường; **không có `A`** trong miễn phí (FRIMG Info_3 "Vòng Quay Miễn Phí không xuất hiện Pin Mega") |
| `fRe`, `fta` | còn lại / tổng (10); `fRe` **vắng ở khung cuối** ⇒ `_gameFinish` thoát chế độ (SL:4946-4957) |
| `wa` | tiền của khung (dòng) |
| `cfa` → `totalFreeSpinWinAmount` | tiền **của lượt miễn phí hiện tại** (gồm cả các bước respin của nó, không gồm hũ); vắng khi 0 |
| `fa` | cộng dồn thắng miễn phí **không gồm hũ** |
| `wat` | cả phiên **gồm hũ** |
| `rRe`, `rta`, `rSi` | ≥ 5 `A1` ⇒ bắt đầu respin (§6) |
| khung cuối | `nm 1`, `isF "T"`, không `fRe` |

Client: lúc vào lấy số lượt `fRe || fg` (`CC/r107/FreeGameDirectorModule.ts:70-75`), tự trừ 1 mỗi lượt (:90-94), chỉ đặt lại khi `fRe` lớn hơn số đang đếm
(`FR:r003/FreeGameWriter9765.ts:253-256`). Bảng tổng cuối vòng hiện `wat` (`CC/r092/TotalWinModule.ts:89-93`).

#### 3.5.4 Khung respin (`rg` ⇒ `s` = 8) — chi tiết ở §6

`fm "1:2:8"`, `nIr`, `mx` (giữ nguyên mọi ô ngoài `nIr`), `fRe`/`fta`/`fa`/`wat` mang sang, `rta`; còn bước ⇒ `rRe 1`, `rSi`, `nm 8`; kết thúc ⇒ không `rRe`,
không `rSi`, `nm 2`, kèm `icAmt` (≥ 6 pin) hoặc `jp`/`jpAmt` (15 pin).

#### 3.5.5 Giải thích `nm` và `fm` (đúng nghĩa)

- `nm` = chế độ **kế tiếp** client phải chạy sau khi diễn khung này: client không tự suy (`FAKE_NEXT_MODE false`). Luồng:
  `_showResult` — `nm` = 8 ⇒ gửi `rg` ngay (SL:4417-4428); khác ⇒ `ShowResult` ⇒ `_playGameModes`: `nm` = 1 dừng, = 8 respin, khác ⇒ vào chế độ đó
  và lặp **cho tới khi `nm` ∈ {chế độ hiện tại, 1, 8}** (SL:4559-4612). 🔴 Vì vòng lặp đọc lại `nm` của **khung cuối** sau khi vòng miễn phí thoát,
  khung miễn phí cuối **phải có `nm 1`**, nếu vẫn `2` client mở thêm một vòng miễn phí.
- `fm` = đường chế độ đã đi (`"1"`, `"1:2"`, `"1:2:8"`), chỉ để dựng cây nối lại; mã respin 8/81/82 và 3 bị bỏ khỏi cây (SL:3734-3738).


### 3.6 🔴 Respin "Tiếp Năng Lượng"

#### 3.6.1 Luật (FRIMG Info_3, Info_4)

- "Trong Vòng Quay Miễn Phí, mỗi khi xuất hiện từ **5 viên Pin Mini** trở lên sẽ kích hoạt cơ chế Tiếp Năng Lượng" (Info_3).
- "Tiếp Năng Lượng cho thêm 1 lượt quay để kiếm thêm Pin Mini. Nếu trong lượt quay đó: xuất hiện thêm Pin Mini mới sẽ được thưởng thêm 1 lượt quay
  nữa; nếu không có Pin Mini nào mới thì sẽ trả thưởng dựa vào ma trận hiện tại" (Info_4).
- Chỉ trong miễn phí: chỉ `FreeGameWriter9765` có kịch bản respin dính (`makeScriptStartRespinning` với `isRespinning: true`,
  `FR:r003/FreeGameWriter9765.ts:32-79`); `NormalGameWriter9765` không có ⇒ dùng bản gốc không truyền `isRespinning`
  (`CC/r107/GameModeWriterModule.ts:79-90`) ⇒ cả bàn quay lại, không dính. 🔴 Server **không** gửi `nm 8` ở lượt thường.

#### 3.6.2 Cái gì dính, cái gì quay

- **Dính:** mọi ô `A1` của ma trận kích hoạt và các ô `A1` mới (`LIST_SYMBOL_FORCE_STICKY ["A1"]`, `FR:r008/StickySymbolConfig9765.ts:21`;
  chỉ số dính lấy từ ma trận, `CC/r076/StickySymbolData.ts:62-70`; đăng ký lúc từng cuộn dừng khi `rRe > 0`, `FR:r008/StickySymbolModule9765.ts:60-66`).
- **Quay lại:** đúng các ô trong `rSi` của khung **trước** (= mọi ô không phải `A1`). Client chỉ quay các **cuộn** có ít nhất một ô trong `rSi`
  (`getRespinningReels`, `FR:r008/SlotTableData9765.ts:89-97`; `FR:r008/SlotTableModule9765.ts:81-96`); cuộn khác được đặt thẳng kết quả không hoạt cảnh
  (`applyReelRespinResult`, `FR:r008/MegaReelModule9765.ts:178-204`; `FR:r008/SlotTableModule9765.ts:118-120`). Cuộn đang quay vẫn quay cả cột, ô `A1`
  dính nằm trên lớp riêng (`CC/r076/StickySymbolModule.ts:72-78`) ⇒ `mx` mới **phải giữ `A1` đúng chỗ cũ**, ô ngoài `nIr` không đổi.
- Còn đúng **một cuộn** quay ⇒ hiệu ứng "sắp nổ hũ" (`FR:r008/SlotTableModule9765.ts:87`; `FR:r008/SlotTableNearwinFree9765.ts:28-52` với `nIr` dài 1).

#### 3.6.3 Các ô

| Ô | Nghĩa | Bắt buộc khi | Bằng chứng |
|---|---|---|---|
| `rRe` → `respinGameRemain` | còn bước respin; TD luôn **1**, vắng khi hết | khung có `nm 8` | TD[3], [4], [9]–[11], [14], [15] |
| `rta` → `respinGameTotal` | **tổng số bước respin đã cấp trong cả phiên** (= số `rg` đã gửi + `rRe`), mang sang mọi khung sau | 🔴 > 0 ở khung kết thúc chuỗi: `isFinishSticky = rta && !rRe` (`FR:r008/StickySymbolData9765.ts:32-34`) — thiếu thì lớp pin dính **không bị xoá** và hiện đè lên lượt sau (`FR:r008/StickySymbolModule9765.ts:60-66`, `CC/r076/StickySymbolModule.ts:51-53`) | TD: 1→2 (chuỗi 1), 3→5 (chuỗi 2), 6→7 (chuỗi 3) |
| `rSi` → `respinSymbolIndexes` | mảng số = **mọi ô không phải `A1`** của `mx` khung này = các ô sẽ quay ở bước kế | 🔴 mọi khung `nm 8`: thiếu ⇒ `getRespinIndexes().forEach` ném TypeError lúc bắt đầu quay (`FR:r008/SlotTableData9765.ts:89-97`) | TD[3] `[3,4,5,6,9,10,11,12,13,14]` = phần bù của `{0,1,2,7,8}` (cả 7 khung `rSi` đều đúng phần bù) |
| `nIr` → `newIndexesRespin` | ô **vừa được quay** ở bước này = `rSi` của khung trước | mọi khung `s 8`; 🔴 **không** gửi ở khung kích hoạt (`s 2`): client coi "`rSi` có mà `nIr` không" là bước đầu chuỗi ⇒ dọn bàn, hiện mascot (`FR:r003/FreeGameWriter9765.ts:33-47, 60-65`) | TD[4] `nIr` = TD[3] `rSi` (đúng cả 7 khung `s 8`) |
| `icAmt` | trả ở khung **kết thúc** chuỗi theo số ô pin của ma trận cuối (§7.1) | ≥ 6 pin | TD[5], TD[16] |
| `jp`, `jpAmt` | 15 pin ⇒ hũ, chuỗi dừng | 15 pin | TD[12] |
| `rMx` → `respinGameMatrix` | client đọc cho dòng thắng khi `state 8` (`CC/r082/SlotTablePaylineData.ts:63-67`); TD không gửi ⇒ dùng `mx` | không | — |

#### 3.6.4 Thứ tự sự kiện trong một phiên trả tiền

1. `ng` (`v` 1, `s` 1). Có Pin Mega đủ ⇒ `nm 2` + `fg/fRe/fta 10` ⇒ client vào miễn phí (SL:4673-4686), gửi `fg`.
2. Mỗi `fg` (`s` 2, `fm "1:2"`): dòng thắng trả ngay trong khung (`wa`, `cfa`). Có ≥ 5 `A1` ⇒ **cùng khung đó** có `nm 8`, `rRe 1`, `rta`+1, `rSi`; client
   **không** chạy `ShowResult` cho khung này mà chuyển thẳng `PlayRespinGameMode` (SL:4417-4428, 4316-4329) ⇒ gửi `rg`.
3. Mỗi `rg` (`s` 8, `fm "1:2:8"`, `nIr`): có `A1` mới ⇒ `nm 8`, `rRe 1`, `rta`+1, `rSi` mới; không có mới ⇒ khung kết thúc: `nm 2`, không `rRe/rSi`,
   `icAmt` (≥ 6) hoặc `jp` (15); `cfa` = tiền lượt miễn phí đó gồm `icAmt`; `fa`, `wat` cộng `icAmt`; `wa` = `icAmt` (+ dòng nếu có).
4. Hết chuỗi ⇒ `_gameFinish`: `fRe > 0` ⇒ `fg` kế (SL:4946-4957). `fRe` **không đổi** trong các khung respin (TD[3]–[5] đều `fRe 7`).
5. Khung miễn phí cuối: `nm 1`, `isF "T"`, không `fRe`.

Cách hiện tiền khi kết thúc chuỗi: nhấp nháy pin, hiệu ứng gom, sáng nấc Tiền Thưởng theo số pin, sét, mascot
(`FR:r003/FreeGameWriter9765.ts:111-169`); tooltip lượt = `jpAmt + cfa` nếu có hũ, không thì `cfa` (:218-258); thắng lớn nếu có `bwa`/`wt` (:208-214).

#### 3.6.5 Khung TD chứng minh

| Khung | `v` | `s` | `nm` | ô `A1` | `rRe` | `rta` | `rSi` / `nIr` | Tiền |
|---|---|---|---|---|---|---|---|---|
| [3] | 4 | 2 | 8 | 0,1,2,7,8 (5) | 1 | 1 | `rSi` 10 ô | — |
| [4] | 5 | 8 | 8 | +3, +9 (7) | 1 | 2 | `nIr` = [3].`rSi`; `rSi` 8 ô | — |
| [5] | 6 | 8 | 2 | không mới (7) | — | 2 | `nIr` = [4].`rSi` | `icAmt` 100.000 = ×10 × 10.000; `cfa` 100.000; `fa` 150.000 |
| [9] | 10 | 2 | 8 | 8 ô | 1 | 3 | `rSi` [2,3,6,7,8,9,10] | — |
| [10] | 11 | 8 | 8 | +2,3,6,7 (12) | 1 | 4 | `rSi` [8,9,10] | — |
| [11] | 12 | 8 | 8 | +8,9 (14) | 1 | 5 | `rSi` [10] (một cuộn ⇒ near-win JP) | — |
| [12] | 13 | 8 | 2 | +10 (15) | — | 5 | `nIr` [10] | `jp ["9765_4_GRAND;7500100.0"]`, `jpAmt` 7.500.100; `wat` 7.772.100; `fa` giữ 272.000 |
| [14] | 15 | 2 | 8 | 9,10,12,13,14 (5) | 1 | 6 | `rSi` 10 ô | dòng 46.000 (`wa`, `cfa`) |
| [15] | 16 | 8 | 8 | +0..4 (10) | 1 | 7 | `rSi` [5,6,7,8,11] | `cfa` 46.000 mang sang |
| [16] | 17 | 8 | 2 | không mới (10) | — | 7 | `nIr` = [15].`rSi` | `icAmt` 500.000 = ×50; `wa` 500.000; `cfa` 546.000; `wt "MEGA"`, `bwa` 546.000 |

Cả 7 khung `s 8`: ô ngoài `nIr` giống hệt khung trước (kiểm bằng mô hình nháp của làn; bước B tái hiện bằng bài C#).


### 3.7 Tiền Thưởng, Pin Mega, miễn phí, hũ

#### 3.7.1 Tiền Thưởng tức thì ("Hồi Sinh Frankenstein")

- FRIMG Info_2: "Xuất hiện từ 6 Pin năng lượng bất kì (Mini & Mega) trở lên trong 1 lượt quay sẽ nhận ngay Tiền Thưởng · 10 mốc: 9 mốc Tiền Thưởng,
  1 mốc JACKPOT · **Tiền Thưởng = Tổng Cược × Hệ Số**".

| Ô pin | 6 | 7 | 8 | 9 | 10 | 11 | 12 | 13 | 14 | 15 |
|---|---|---|---|---|---|---|---|---|---|---|
| Hệ số × **tổng cược** | ×5 | ×10 | ×20 | ×30 | ×50 | ×100 | ×200 | ×300 | ×500 | JACKPOT |

  (FRIMG Info_2, bảng trên hình bàn; TD[5] 7 pin = 100.000, TD[16] 10 pin = 500.000 ở tổng 10.000.)
- "1 Pin Mega tương đương 4 Pin Mini" (FRIMG Info_1). Client đếm **số ô** `A`/`A1` trong `mx` (`FR:r001/DataStore9765.ts:44-46`) và sáng nấc
  `pinSymbolAmount − 6` (`FR:r005/InstantCashPaytableManager9765.ts:155-158`) ⇒ Mega đủ = 4 ô = 4 pin; nửa Mega = 2 ô (xem §10.2).
- Lượt thường: trả ngay trong khung `ng` (`icAmt`, cộng vào `wa`). Miễn phí: chỉ trả ở cuối chuỗi respin (vì ≥ 5 `A1` luôn mở respin trước).
  5 pin không có mới ⇒ không có gì (thang bắt đầu từ 6).

#### 3.7.2 Pin Mega 2×2 và vòng miễn phí

- Mega chiếm 2 cột kề × 2 hàng kề (hàng 1–2 hoặc 2–3) (`formatMegaData` chỉ nhận cặp `[r0,r1]` hoặc `[r1,r2]` trong mỗi cột,
  `FR:r008/SlotTableData9765.ts:57-69`). Code không giới hạn cặp cột nào (TD: cột 3–4; BEAUTY_MATRIX: cột 1–2, 4–5).
- **Kích hoạt:** "Pin Mega ở hình dạng **đầy đủ** sẽ kích hoạt Vòng Quay Miễn Phí với **10 lượt**"; Mega bị cắt (nửa) **không** kích hoạt (FRIMG Info_3, hai hình
  ✔/✘). TD[0]: `fBi` + `fg 10`.
- Trong miễn phí không có Pin Mega ⇒ **không có trúng lại** lượt. Tổng cược giữ nguyên (FRIMG Info_6). Không có `fo` (không có lựa chọn).
- Hai Mega đủ cùng lượt: client vẽ được (`haveMultiMegaSymbols`), số lượt khi đó: **chưa có nguồn**.

#### 3.7.3 Hũ

- **Một tầng GRAND mỗi mức cược** ⇒ 10 hũ `"9765_<k>_GRAND"`, k ∈ `1..9`, `a` (§0, mục 4).
- **Mầm (theo chơi thử):** 750 × tổng cược: 750.000 … 750.000.000 (`FR:r001/GameConfig97652.ts:31-40`; TD `trialJpl`).
- **Góp (theo TD):** lượt trả tiền 10.000 ⇒ hũ mức 4 từ 7.500.000 lên **7.500.100** (+1 %; TD[0] `trialJpl`), các khung miễn phí/respin không làm hũ đổi
  (TD[1]–[11]). Một điểm dữ liệu duy nhất ⇒ coi là gợi ý.
- **Nổ:** đủ **15 ô pin** trong một lượt (FRIMG Info_5: "Xuất hiện đủ 15 Pin Năng Lượng, hồi sinh Frankenstein, thắng ngay JACKPOT"; hình mẫu là 1 Mega + 11 Mini,
  tức có thể ở lượt thường). TD: nổ trong miễn phí qua respin (TD[12]). Trả **cả hũ** (7.500.100) rồi hũ về mầm (TD[12] `trialJpl` 4 → 7.500.000).
- Trong khung: `jp` = **mảng chuỗi** `"9765_4_GRAND;7500100.0"` (phần tử cuối được đọc, `CC/r091/GameDataStore.ts:136-146`), `jpAmt` = tiền;
  `wat` cộng hũ, `fa`/`cfa`/`wa`/`icAmt` **không** (TD[12]). Client đặt nhãn hũ bằng số này rồi tạm dừng cập nhật (`CC/r107/GameModeDirectorModule.ts:636-639`),
  chạy cảnh JACKPOT (`CC/r107/GameModeDirectorModule.ts:93-117`; `FR:r002/JackpotWin9765.ts:117-139`).
- **Đẩy số hũ:** sự kiện **`jud`** (chỉ tên này khi `useShortParam`, SL:8380-8387 — **không** nghe `jackpot-updated`), thân = **đối tượng**
  `{"9765_<k>_GRAND": <số>, …}`, gộp vào bản đang có theo từng khoá (SL:1615-1628). Chỉ nghe nếu `jp` có ở `jg` (SL:8885).
- Người khác nổ (`JPA`, SL:7888, 7979-7986): tuỳ chọn; nếu gửi phải có `jpInfo[0]` với `cmdId|cId`, `dn`, `amt` (`CC/r112/JackpotWinNoticePopup.ts:70-104`).
- Sảnh: `ico_frankenstein` có một nhãn hũ (`ico-game-pack/data/prefabs/ico_frankenstein.prefab:177, 241, 369, 526`); gid 433 bật ở
  `deploy/client/available-games.json:46` — cùng đường số liệu sảnh với Na Tra (HOP-DONG §13).


### 3.8 TD từng khung — tái tạo mọi số tiền

Tổng cược 10.000 (`bId "40"`), cược một dòng 500. Đã chạy mô hình nháp kiểm (dò 20 dòng theo §4.4, đếm pin, tính `icAmt`): **mọi tập `pl` trùng khít**
(không thừa, không thiếu dòng), mọi `icAmt`, `cfa`, `fa`, `wat` khớp.

| # | Lệnh | `v` | `s` | `nm` | Diễn biến | Số tiền và cách ra |
|---|---|---|---|---|---|---|
| [0] | `ng` | 1 | 1 | 2 | cuộn: `[7,3,4] [6,K,5] [6,A,A] [2,A,A] [A1,4,9]`; Mega đủ `fBi ["7,8,10,11"]`; 5 ô pin (<6) | không thắng; `fg/fRe/fta` 10; ví thử 9.990.000; hũ 4 → 7.500.100 |
| [1] | `fg` | 2 | 2 | 2 | 3 `A1` | `"1;5;50000;2"`: dòng 1 = `2,2,K,K,2` ⇒ 2×5 = 100 × 500 = 50.000 = `wa` = `cfa` = `fa` = `wat`; `fRe` 9 |
| [2] | `fg` | 3 | 2 | 2 | không gì | `fRe` 8 |
| [3] | `fg` | 4 | 2 | 8 | 5 `A1` ⇒ respin | `rRe 1`, `rta 1`, `rSi`; `fRe` 7 |
| [4] | `rg` | 5 | 8 | 8 | +2 `A1` ⇒ 7 | — |
| [5] | `rg` | 6 | 8 | 2 | không mới | `icAmt` 7 pin ×10 = 100.000 = `wa` = `cfa`; `fa` 50.000 + 100.000 = 150.000 = `wat` |
| [6] | `fg` | 7 | 2 | 2 | 4 `A1` (<5) | `fRe` 6 |
| [7] | `fg` | 8 | 2 | 2 | 10 dòng | 6.000 + 12.500 + 20.000 + 20.000 + 10.000 + 10.000 + 12.500 + 12.500 + 12.500 + 6.000 = **122.000** (dòng 2 `4×3`=12; 8 `4×4`=25; 10, 11 `2×4`=40; 12, 13 `5×4`=20 (hoà với K×3); 14, 15, 19 `4×4`; 20 `4×3`) ⇒ `fa` = `wat` = 272.000 |
| [8] | `fg` | 9 | 2 | 2 | không gì | `fRe` 4 |
| [9] | `fg` | 10 | 2 | 8 | 8 `A1` ⇒ respin | `rta 3`; `fRe` 3 |
| [10] | `rg` | 11 | 8 | 8 | +4 ⇒ 12 | `rta 4` |
| [11] | `rg` | 12 | 8 | 8 | +2 ⇒ 14 | `rta 5`, `rSi [10]` |
| [12] | `rg` | 13 | 8 | 2 | +1 ⇒ **15** | hũ = 7.500.100 (= mầm 7.500.000 + góp 100 của [0]); `wat` 272.000 + 7.500.100 = **7.772.100**; `fa` 272.000 |
| [13] | `fg` | 14 | 2 | 2 | 3 dòng | 10.000 + 10.000 + 10.000 = 30.000 ⇒ `fa` 302.000, `wat` 7.802.100; `fRe` 2 |
| [14] | `fg` | 15 | 2 | 8 | 9 dòng + 5 `A1` | 10.000 + 10.000 + 1.500 + 1.500 + 1.500 + 5.000 + 10.000 + 1.500 + 5.000 = **46.000** (`2×3`=20, `J×3`=3, `5×3`=10) = `wa` = `cfa`; `fa` 348.000; `wat` 7.848.100; `rta 6`; `fRe` 1 |
| [15] | `rg` | 16 | 8 | 8 | +5 ⇒ 10 | `cfa` 46.000 mang sang; `rta 7` |
| [16] | `rg` | 17 | 8 | 2 | không mới | `icAmt` 10 pin ×50 = 500.000 = `wa`; `cfa` 46.000 + 500.000 = 546.000; `fa` 848.000; `wat` 8.348.100; `wt "MEGA"`, `bwa` 546.000 (= `cfa`, 54,6× tổng cược) |
| [17] | `fg` | 18 | 2 | **1** | 5 dòng | 12.500 + 10.000 + 12.500 + 12.500 + 12.500 = 60.000 ⇒ `fa` **908.000**, `wat` **8.408.100**; không `fRe`; `isF "T"`; ví thử 18.398.100 = 9.990.000 + 8.408.100 |

**Không tái tạo được bằng luật (chỉ đọc được từ dữ liệu):** số tiền hũ 7.500.100 (= `trialJpl` lúc nổ; luật chỉ nói "thắng ngay JACKPOT");
ngưỡng thắng lớn (`wt` chỉ có ở [16]; không có ở [7] 12,2× hay [5] 10× ⇒ ngưỡng BIG > 12,2×, ngưỡng MEGA ≤ 54,6×, TD không gửi `bwc`).
Cách chọn ký hiệu báo khi hoà (K×3 vs 5×4 ⇒ báo `5`) là suy từ TD[7], không có trong luật in.


### 3.9 Nối lại, chơi thử, REST

#### 3.9.1 Nối lại (phiên dở)

- Phiên dở = đối tượng dưới khoá `<userId>` trong kết quả `jg`, có `isF "F"` (SL:7924). Client: `parseDataPS(t, true)`, `parseResumeTree` (SL:3712-3746),
  phát `STATE_RESUME`, rồi `resume` chế độ thường (SL:8888-8894). **Không có mẫu nào** của server cũ.
- Cây nối lại = các số trong `fm` (bỏ 3, 8, 81, 82) + `nm` (nếu không phải respin), luôn bắt đầu bằng 1 (SL:3734-3745). Ví dụ `fm "1:2"`, `nm 2` ⇒ `[1,2,2]`;
  `fm "1:2:8"`, `nm 8` ⇒ `[1,2]`.
- Kịch bản lượt thường (SL:5174-5224): `_resumeLastBet` ⇒ `UPDATE_BET_ID` với `betId` ⇒ 🔴 **`bId` bắt buộc** (`updateBetId` đọc `t[0]`, `t[1]`, SL:2387-2395);
  `_preResumeGameMode` (`FR:r003/NormalGameWriter9765.ts:88-107`: dựng bàn thường, `_showScatterPayLine` nếu `fRe > 0`, `_resumeWinAmount` = `wat`,
  `_pauseWallet`); `_checkResumeGameMode` vào chế độ kế trong cây (SL:4636-4671). Nếu `nm 8` và `ss` ∈ {1, 81} ⇒ chạy thẳng respin của lượt thường
  (SL:5207-5222, 5737-5747) — game này không dùng.
- Chế độ miễn phí nối lại (SL:4222-4233, 4716-4735): `nm` = 8 **hoặc** `rRe > 0` ⇒ gửi `rg` ngay; không thì gửi `fg` (SL:4922-4928).
  `fRe`, `fta` dựng số lượt (`CC/r107/FreeGameDirectorModule.ts:70-75`).
- Ma trận dựng lại:
  - bàn thường: `getResumeMatrix` lấy `mx` của phiên dở **trước**, rồi `nMx`, rồi `mx` (`CC/r084/SlotTableData.ts:47-51`) ⇒ có `mx` thì bàn thường
    hiện `mx` (có thể là ma trận miễn phí), không phải `nMx`;
  - bàn miễn phí: `fMx || mx` (`FR:r008/SlotTableDataFree9765.ts:21-23`);
  - hình Mega trên cả hai bàn lấy từ `fBi`/`hBi` của **cùng** đối tượng phiên dở (`FR:r008/SlotTableModule9765.ts:145-175`) — gửi `fBi` thì bàn miễn phí
    cũng vẽ Mega.
  - pin dính: phiên dở có `rSi` ⇒ client đăng ký lại ô dính (`FR:r008/SlotTableModule9765.ts:234-237`).
- `currentPSData` lấy `id`/`v` của phiên dở ⇒ khung trả lời lệnh kế phải có `v` = `v` phiên dở + 1 (SL:7924, 7796-7805).
- Có phiên dở thì tạm dừng nhãn ví (`_pauseWallet`).

#### 3.9.2 Chơi thử

- Bấm thử: `switchToTrialMode` (SL:9207-9216) nạp mức `DEFAULT_TRIAL_BET_ID "40"`, ví thử **200.000.000** (`DEFAULT_WALLET_TRIAL.VND`,
  `CC/r091/GameConfig.ts:138-142`), hũ thử `DEFAULT_TRIAL_JACKPOT.VND` (SL:1908-1931).
- Scene có **một** lựa chọn hướng dẫn trỏ tới TD (SCN 790-792) ⇒ client phát ngay **1 phiên TD** (18 khung) không gửi gì (`playTutorialOption`,
  SL:1931-1940; `_getNewTrialPS`/`_returnTrialPS`, SL:7606-7630: mỗi lệnh lấy một khung, gắn `cId` giả, trả sau 300 ms).
- Hết TD: game **không** truyền `gameTrialData` (SL:8746-8768 không có khoá này) ⇒ `_spinTrialData` rỗng ⇒ mọi lượt sau gửi `ngt`/`fgt`/`rgt` lên server
  (SL:7577-7590, 7632-7640, 7726-7734). Không ai trả ⇒ 10 s (`ngt`/`fgt`) hoặc 5 s (`rgt`) rồi DIE "lỗi hệ thống".
- Khung thử: client **không** kiểm `isT`/`isTrialMode`, **không** đọc `wallet` (ví thử là của client, cộng `wat` cuối phiên: SL:4802-4806, 5940, 5968);
  có đọc `trialJpl` (mảng `"khoá;số"`) và `trialJplWin` khi có hũ (SL:1877-1906). Không `_checkMismatchData` ở chế độ thử (SL:7959).
- Tối đa `MAX_TRIAL_SESSION` 20 phiên rồi mời về thật (`CC/r091/GameConfig.ts:144`; SL:5819-5835, 1991).
- Rời: `lgt` ⇒ `lgtr {status:"0"}` (SL:7987-7991).

#### 3.9.3 REST (thư viện chung của slotlib — không có bản riêng như Na Tra `N/r003`)

| Đường | Tham số | Trả | Nguồn |
|---|---|---|---|
| `GET history/getHistoryUserSpins` | `serviceId=9765, from, size=7, c=VND`; header `Authorization` = token lúc khởi tạo | `{data:{resultList, total, from}}` | SL:3520-3524, 3615-3634, 3581-3600; `itemPerPage 7` ở `data/prefabs/Popup/History/BetHistory.prefab` |
| `GET history/getHistoryUserSpinSummary` | `serviceId, psId` | `{data:{resultList:[MỘT mục], scroll:[…]}}` | SL:3157-3182, 3183-3202 |
| `GET history/getHistoryUserSpinDetails` | `serviceId, psId, from=<chỉ số bước>, size=1, scroll=true` | `{data:{resultList:[MỘT mục]}}`; `result` được đổi khoá qua `pt` | SL:3157-3182, 3203-3220 |
| `GET jackpothistory/slot` | `serviceId=kts_9765, from, size=7, type=GRAND-MAJOR, betIds=1-2-3-4-5-6-7-8-9-a, c=VND`; 🔴 **không có** header `Authorization` (`eno.ServiceRest.get`, SL:7088-7099; chỉ lịch sử cược tự thêm header, SL:3631) ⇒ server trả **không cần token** (QA prod 2026-11-21: trước đó 401 ⇒ popup "Lỗi kết nối") | `{total, data:[…]}` | SL:6993-7009, 7076-7099; `jpList` mặc định `CC/r112/JackpotHistoryModule.ts:27`; `itemPerPage 7` SCN 568; `betIds` từ `mb` (SL:6993-6999) |

Ô client đọc **ngoài** Na Tra:

- Dòng danh sách (`CC/r110/BetCellHistoryModule.ts:93-151`): `sessionId`, `time`, `betDenom`, `metaData.baseBet` hoặc `totalBetAmount`, `totalWinAmount`,
  `bettingLines`, **`freeGameTotal` > 0** ⇒ chấm Free, `totalJpWinAmount` > 0 ⇒ chấm JP, `totalBonusWinAmount`.
- Tóm tắt (`_formatSummaryData`, SL:3233-3272): `totalWinAmount`, `totalNormalWinAmount`, `totalFreeWinAmount`, `totalJpWinAmount`, `totalBonusWinAmount`,
  `totalBetAmount`, `betDenom`, `metaData`, `selectedOption` (= 2 thì tiền miễn phí hiện ở cột TopUp ⇒ **không gửi** hoặc gửi 1).
- `scroll`: mỗi mục `"<chỉ số>:<kiểu>[:<lựa chọn>]"`, kiểu `normal` / `free` / **`respin`** (tên tab = tab trước + " n") (SL:3275-3330). Không bắt buộc
  (`e && e.forEach`) nhưng thiếu thì không có tab.
- Mục bước: `mode` (`"normal"`/`"free"`/`"respin"`; respin vẽ bàn miễn phí trừ khi `result.metaDataDetail.subState` = 1/81, `CC/r110/GameModeHistory.ts:44-57`),
  `matrixResult` (15 mã theo cột), `matrixFormat` `[3,3,3,3,3]`, `paylines` (định dạng `pl`), `winAmount`, `latestWinJackpotInfo:[{jackpotAmount}]`
  (`CC/r110/BetHistoryDetailModule.ts:180-197`), và **`result.metaDataDetail`** với `icAmt`, `fBi`, `hBi`, `jpAmt` (→ `jackpotWinAmount`)
  (`FR:r006/BetHistoryGameMode9765.ts:27-40`; `FR:r006/BetHistoryPaytableView9765.ts:22-70`).
  - 🔴 `result.metaDataDetail` **luôn phải có** (đọc `.icAmt` không kiểm, `FR:r006/BetHistoryGameMode9765.ts:29-31`; `…PaytableView9765.ts:28`).
  - 🔴 Có `icAmt` > 0 thì `paylines` phải là mảng (kể cả rỗng): `i.length` không kiểm (`FR:r006/BetHistoryPaytableView9765.ts:29-31`).
  - Không gửi `fmt`/`formatMatrix` trong `metaDataDetail` (client sẽ đổi ma trận qua `convertMegaSymbols`, `CC/r110/BetHistoryGameMode.ts:106-107`).
- Hũ (`CC/r112/JackpotHistoryCell.ts:75-83`): `time`, `dn`, `exDt.baseBet` hoặc `betAmt`, `jpAmt`.


### 3.10 Tật của client và "chưa có nguồn"

#### 3.10.1 Tật / bẫy

1. **`LINE_NUMBER = 25`** (`FR:r001/GameConfig97652.ts:26`) trong khi game có 20 dòng: bảng chọn cược hiện cột "giá xu" = `mb / 25`
   (`CC/r086/BetSelectionPanel.ts:118-120, 166-171`; `ScrollViewBetDenom` đang bật trong SCN 515) ⇒ ở tổng 10.000 hiện **400** thay vì 500. Tổng cược vẫn đúng
   (SL:2229-2237). Server không sửa được — cần vá client (25 → 20). `DenomLabel`/`TotalLineLabel` ở thanh dưới đang tắt (SCN 405, 406).
2. `pt` hai chiều: gửi tên dài `commandId`/`serviceId`/`code` ⇒ client đọc thành `cId`/`sId`/`c`. Mã lỗi phải ở **`cd`** (`code`→`c`!), SL:2877, 2952.
3. `ec` có mà thiếu `c:` ⇒ vỡ lúc vào game (SL:8851-8857).
4. Chỉ nghe **`jud`** (không `jackpot-updated`), và chỉ khi `jg` có `jp` (SL:8380-8387, 8885).
5. `"A"` trong `mx` mà không có `fBi`/`hBi` phủ cột đó ⇒ TypeError (`FR:r008/SlotTableSoundEffect9765.ts:50-55`).
6. Khung `nm 8` thiếu `rSi` ⇒ TypeError (`FR:r008/SlotTableData9765.ts:89-97`); khung `s 8` thiếu `nIr` ⇒ client tưởng chuỗi mới, dọn bàn
   (`FR:r003/FreeGameWriter9765.ts:33-47`); `rta` thiếu ở khung kết thúc ⇒ pin dính không xoá (`FR:r008/StickySymbolData9765.ts:32-34`).
7. `s` phải là 8 ở khung trả lời `rg` (SL:4255-4280); `nm` của khung miễn phí cuối phải là 1 (SL:4588-4612).
8. Gửi `opt` ⇒ `nextMode` 21/22, chế độ không tồn tại (SL:3755-3756; `CC/r091/GameDirector.ts:133-140`).
9. Thắng lớn chỉ khi có **cả** `bwa` và `wt` (`CC/r091/GameDataStore.ts:129-134`); ngưỡng hoạt cảnh MEGA/SUPER lấy từ `bw` lúc vào, mặc định lạ
   `superRate 25 < megaRate 40` (`CC/r093/WinEffectModule.ts:27, 30`) ⇒ nên gửi `ed "bw:…"`.
10. Khoá mức cược chỉ lấy **ký tự đầu** (SL:2324-2326): mức thứ 10 phải là `a`, không phải `10`.
11. Ví: nhãn tạm dừng từ lúc bấm (`CC/r107/NormalGameWriterModule.ts:57-78`), mở lại chỉ khi `isF` (`CC/r107/GameModeDirectorModule.ts:626-629`) ⇒ server
    phải đẩy `wallet-updated` sau phiên (như Na Tra §11.4, kể cả phiên thắng đúng bằng tổng cược).
12. Mã chết: `DataStore9765` đổi `cfa`→`currentFreeGameWinAmount` (`FR:r001/DataStore9765.ts:33`) nhưng `pt` đã đổi trước; không ảnh hưởng.
13. Lỗi `0036` (`ERROR_NO_RESPIN`, SL:603) ⇒ client báo "lệch dữ liệu" và **thoát** (SL:9005-9008, 9027-9029) — dùng khi `rg` không có respin.
14. Ảnh luật chữ trắng trên nền trong suốt (đầu tài liệu).

#### 3.10.2 Chưa có nguồn (client không cho biết) — câu hỏi mở

1. Trọng số / dải cuộn thật, RTP, xác suất `A1` mỗi ô, xác suất Pin Mega (đủ / nửa), vị trí Mega cho phép (code không giới hạn cặp cột).
2. Xác suất ô quay lại trong respin ra `A1` (có phụ thuộc số pin đang có không).
3. Nửa Mega tính 2 hay 4 pin khi đếm Tiền Thưởng/hũ? Client đếm **ô** (2) và sáng nấc theo đó (`FR:r001/DataStore9765.ts:44-46`) ⇒ đề xuất đếm ô cho khớp
   hình; luật in chỉ nói "1 Pin Mega = 4 Pin Mini" cho Mega đủ.
4. Hai Mega đủ cùng lượt: 10 hay 20 lượt?
5. Lượt thường vừa có Mega đủ vừa ≥ 6 pin: trả Tiền Thưởng **và** vào miễn phí? (client xử lý được cả hai trong một khung:
   `FR:r003/NormalGameWriter9765.ts:23-86, 139-158`). Lượt thường 15 pin có Mega đủ: nổ hũ **và** vào miễn phí?
6. Khung respin có trả dòng trên ma trận mới không? Client hỗ trợ (`pl` trong `makeScriptStopRespinningTable`, `FR:r003/FreeGameWriter9765.ts:126-137`),
   TD không có trường hợp nào để kiểm.
7. Respin kích hoạt ở lượt miễn phí **cuối**: suy ra khung kết thúc chuỗi mang `nm 1`, `isF "T"`, không `fRe` (theo SL:4588-4612, 4946-4957) — TD không có.
8. Một lượt miễn phí ra thẳng 15 `A1` (không qua respin): nổ hũ ngay hay vẫn respin rỗng?
9. Ngưỡng thắng lớn (`bw`) của server cũ: TD chỉ cho biết BIG > 12,2× và MEGA ≤ 54,6×; thắng lớn tính trên `cfa` (lượt miễn phí gồm respin) — với lượt thường
   không có mẫu.
10. Mầm (750×) và góp (1 %) thật ngoài chế độ thử; hũ nổ trả cả số dư hũ (TD) hay chỉ mầm?
11. Dạng đối tượng phiên dở của server cũ (có `mx` hay chỉ `nMx`/`fMx`, có `fBi` không) — client đọc theo §9.1, không có mẫu.
12. Dạng `hBi` thật (suy từ bộ đọc, TD không có).

#### 3.10.3 Năm điều server phải gửi đúng (tóm tắt)

1. **`nm` ở mọi khung** (1/2/8) + `s` (1/2/8) + `fm` (`"1:2"`, `"1:2:8"`) + chuỗi `id`/`v` liên tục **kể cả khung `rg`**, `cId` đúng lệnh.
2. **Respin:** khung kích hoạt (`s 2`) có `nm 8`, `rRe 1`, `rta`, `rSi` (= mọi ô không `A1`), **không** `nIr`; mỗi khung `rg` có `s 8`, `nIr` = `rSi` trước,
   `mx` giữ nguyên ô ngoài `nIr`, còn bước thì `rRe 1` + `rSi` + `nm 8`, hết thì bỏ `rRe`/`rSi`, `nm 2` (hoặc 1 nếu hết lượt), `rta` > 0, kèm `icAmt` hoặc `jp`.
3. **Mega:** mọi ô `A` phải có `fBi` (đủ, `"a,b,c,d"`) hoặc `hBi` (nửa, `"i,j"`); Mega đủ ⇒ `fg = fRe = fta = 10`, `nm 2`, `isF "F"`.
4. **Tiền:** `pl` `"dòng;số ô;tiền;mã"`, `wa` = dòng + `icAmt`, `icAmt` = hệ số × tổng cược, `cfa` (lượt miễn phí gồm respin), `fa` (không hũ), `wat` (gồm hũ),
   hũ = `jp ["9765_<k>_GRAND;<tiền>"]` + `jpAmt`; thắng lớn = `bwa` + `wt`.
5. **Vào game:** `exD.mb` 10 mức tổng cược khoá `1…9,a`, `jp` đối tượng 10 khoá GRAND (rồi đẩy `jud`), `exD.ed "bw:…"`; `ec` chỉ khi có `c:VND`; sau mỗi phiên đẩy
   `wallet-updated`.

## 4. Momotaro (432, `"9812"`)

| Viết tắt | Tệp |
|---|---|
| MO: | `cc30-momotaro-9812/_restored_scripts/` |
| MOCFG / MODS / MODIR | `MO:r000/Config9812.ts` / `MO:r000/DataStore9812.ts` / `MO:r000/Director9812.ts` |
| MGW / MGD / FGW / FGD / SGW9 / SGD9 | `MO:r000/MainGameWriter9812.ts` / `MainGameDirector9812.ts` / `FreeGameWriter9812.ts` / `FreeGameDirector9812.ts` / `SlotGameWriter9812.ts` / `SlotGameDirector9812.ts` |
| CHC / OKC / STP / ST | `MO:r004/CharacterControl9812.ts` / `OniKingControl9812.ts` / `SlotTablePayline9812.ts` / `SlotTable9812.ts` |
| BET9 / OP9 / OKP9 / UI9 | `MO:r002/Bet9812.ts` / `OniProgress9812.ts` / `OniKingProgress9812.ts` / `UIManager9812.ts` |
| GSS / MKM / DIR / DS / BD | `cc-common/_restored_scripts/r011/gameStateSlot.ts` / `MsgKeyMapping.ts` / `Director.ts` / `DataStore.ts` / `BetData.ts` |
| MOT | `cc30-momotaro-9812/scripts/tutorialData/TutorialData9812VND.json` (bản ghi khung thật; "khung n" = phần tử n, `v` = n + 1) — **1 phiên, 9 khung** thật của server cũ (mốc `bt` 1759396267985 = 2025-10-02), `bId "90"` |
| MOIMG n | `cc30-momotaro-9812/data/9812-UI/9812_Info/9812_Info_n.png` (6 trang luật) |

### 4.0 Bản ghi khung thật nào là thật

- Scene `cc30-momotaro-9812/g9812L.scene:8162-8188`: component `__type__ "2298a5cvkVB9oaS5OR2A3Y+"` (= `TutorialMgr9812`, classid ở
  `MO:r005/TutorialMgr9812.ts:4`) có `tutorialData.__uuid__ = "312a4b13-14ca-4656-80c4-90196c1689f0"`; `g9812L.scene:10139-10148`
  (`b1b34zOlrFIPbxiJa3MUfhR` = `Director9812`, MODIR:4) cũng trỏ uuid đó. Uuid này là của
  `scripts/tutorialData/TutorialData9812VND.json.meta`. ⇒ **MOT = tệp VND**.
- `scripts/tutorial/TutorialData9812.json` (uuid `3fdc257c-…`) **không được tham chiếu ở đâu** (grep scene/prefab/json: 0); nội dung là game
  khác (`"9965"`, `uId "bot_user1999"`). Không dùng. `scripts/tutorial/TutorialStep9812.json` (uuid `f2f8072a-…`) là `tutorialSteps` của
  `TutorialMgr9812` (`g9812L.scene:8186-8188`).

#### 4.0.1 Prompt sai ở đâu

| # | Prompt ghi | Kết luận | Bằng chứng |
|---|---|---|---|
| 1 | Cuộn 5×4, 1024 cách | **SAI** — 6 cột × 4 hàng, **25 dòng cố định** | MOCFG:124-125 (`[4,4,4,4,4,4]`), :186-187 (`PAY_LINE_LENGTH 25`, `PAY_LINE_ALLWAYS false`), :215-241; MOIMG 5, MOIMG 6 ("25 dòng … 4 hàng và 6 cột") |
| 2 | "Respin (quỷ hồi sinh)" | **SAI** — respin là kỹ năng **Chó** (`R1`/`K1`): vẽ lại cả lưới trừ `K`, `R4`, `JP`; không có quỷ hồi sinh | MOIMG 1; SGW9:135-171; CHC:627-689 (giữ `K`,`R4`,`JP` ở :660); MOT khung 3–4 |
| 3 | "TopUp (thanh năng lượng)" | **SAI** — không có chế độ TopUp; thanh là **tiến trình diệt Quỷ Binh** 10 nấc theo mức cược ⇒ 5 lượt miễn phí | Scene chỉ có node `NormalGame`, `FreeGame` (`g9812L.scene`, grep `_name`); `TOPUP_TABLE_FORMAT` (MOCFG:126) không ai đọc; MOIMG 2; OP9; BET9 |
| 4 | 4 tầng hũ Mini/Minor/Major/Grand | **SAI** — **một** tầng GRAND × 10 mức cược | MOCFG:25 `JP_NAMES ["GRAND"]`, :41-52; MOT `trialJpl`, `jp` |
| 5 | Có ResurrectDirector (FreeDirector), TopUpDirector | **SAI** — chỉ `MainGameDirector9812`, `FreeGame` (`FreeGameDirector9812.ts:21`), `SlotGameDirector9812`; grep `resurrect` toàn `Client/assets`: 0 tệp; grep `TopUp` trong MO: 0 | danh sách `MO:r000/` |
| 6 | Free: 4 Scatter ⇒ chọn kiểu lượt miễn phí | **SAI** — không có Scatter, không `fo`; miễn phí mở khi thanh quỷ đầy, luôn **5 lượt đánh Quỷ Vương** | MOCFG:174-175 (không mã Scatter); grep `freeSpinOption` MO: 0; MOIMG 2; MOT khung 0 `fg 5` |

§15.7 của hợp đồng chung đúng ở: 6×4, 25 dòng, Chó ⇒ `rg`, tiến trình theo mức cược, 5 lượt đánh Quỷ Vương `JP` 2×2 máu 10, một GRAND. Cần sửa:
Chó **không** đổi `K`/`R4`/`JP` ("cả ma trận" chưa đủ chính xác); `pl` trường 5 là **hệ số cộng dồn** (Trĩ + Quỷ Vương), trường 2 là số ô, không phải
dạng Na Tra; "15 khoá riêng" thực là 18 (MODS:53-71), trong đó 2 là mã chết (§1.1).

### 4.1 Lệnh lên

Mọi thân được `GSS:739-746` gắn `token`, `serviceId` rồi đổi khoá theo MKM:472-502 (`tkn`, `sId`, `bId`, `cOp`, `opt`…); tên lệnh đổi qua
bảng `GSS:316-334`; `cId` = uuid client. **Momotaro không có bảng khoá gửi riêng** (bundle không ghi đè `_clientSendRequest`).

| Lệnh | Thân (sau đổi khoá) | Khi gửi | Nguồn |
|---|---|---|---|
| `jg` | `{c:"", env:1, eId:"0", tkn, sId:"9812", cId}` | mở game | GSS:771-790; `HAS_GAME_EVENT: false` (MOCFG:242) ⇒ `eventId "0"` (DIR:199) ⇒ `jg`, không `jge` (GSS:780) |
| `ng` | `{bId:"<betKey><extraKey>", tkn, sId, cId}` (vd. `"90"`) | quay trả tiền (mở phiên, `v` 1) | GSS:462-488; DIR:235-236. Không `bLn` (không `HAS_SELECT_BET_LINE`). `wo:1` chỉ ở ví khuyến mãi (GSS:476-479) |
| `fg` | `{tkn, sId, cId}` (thân rỗng) | mỗi lượt miễn phí đánh Quỷ Vương | GSS:523-531 (free director tự quay `SpinByTimes`, FGD:77) |
| 🔴 **`rg`** | `{tkn, sId, cId}` (thân rỗng) | **ngay sau khung có `rRe` > 0** (Chó) — cả ở lượt thường lẫn lượt miễn phí | `SGD9:105-108` gọi thẳng `gameStateManager.triggerRespinRequest()`; GSS:998-1006; chờ ack, 5 s rồi PANIC (GSS:98-111) |
| `glt` | `{stateType:"9812", sId:"9812", objectId:<userId>, tkn, cId}` | hết 5 s chưa có kết quả | GSS:608-619, 696-708 (chung) |
| `ngt` `fgt` **`rgt`** `lgt` | như trên | chơi thử sau khi phát xong MOT (§9) | GSS:462-531, 998-1006; `rgt` 10 s rồi DIE (GSS:217-230) |

**Không gửi**: `fo`/`fot` (không có màn chọn — grep `freeSpinOption|triggerFreeSpinOption` trong MO: 0), `mg`/`mgt` (không bonus chọn ô — grep
`triggerMiniGame|openCell`: 0), `gg`, `lng`, `jge`, `glte`, `p`.

- `SERVER_VERSION: ""` (MOCFG:243) ⇒ `version` rỗng trên phong bì (GSS:739-750; DIR:190-194). Cổng không kiểm.

#### 4.1.1 Khoá nhận đổi tên RIÊNG của Momotaro (ngoài MKM)

`DataStore9812._mapNewKeys` (MODS:52-77), chạy **sau** MKM (GSS:901 đổi MKM → `Director._stateUpdate` → `formatData` → `_mapNewKeys`,
DIR:286-288; MODS:79-81). Đổi tên **và xoá khoá gốc** (MODS:73-75):

| Khoá dây | Tên trong client | Client có đọc? |
|---|---|---|
| `aWMD` | `activeWildMomotaroData` | có (SGW9:29-47; CHC:110-118, 197-200) |
| `aMD` | `activeMonkeyData` | có (SGW9:48-55; CHC:304-313) |
| `aPD` | `activeBirdData` | có (SGW9:56-62; CHC:401-409) |
| `aPDN` / `aPDF` | `activePheasantDataNormal` / `…Free` | chỉ khi **nối lại** (MGW:36, 70-72; FGW:31, 54-57) |
| `oP` | `currentOniProgress` | có (MGW:122, 134, 168, 178-181) |
| `iOP` | `incrementOniProgress` | chỉ xét **truthy** (SGW9:45, 53, 60; CHC:204, 228, 383, 394…) |
| `oKH` | `currentOniKingHeart` | có (FGW:88, 107, 145, 167-172; FGD:43) |
| `dOKH` | `decrementOniKingHeart` | chỉ khi nối lại (FGD:45, 51-55) |
| `oKM` | `oniKingMultiply` | **không** (grep: 0 chỗ đọc ngoài lịch sử) |
| `oKMD` | `oniKingMoveDirection` | có (FGW:87, 103-106; OKC:145-173) |
| `aOK` | `attackOniKing` | có (SGW9:30-40; CHC:110-196) |
| `rMx` | `respinGameMatrix` | không đọc |
| `ra` | `reSpinGameWinAmount` | không đọc |
| `cna` | `currentNormalGameWinAmount` | không đọc |
| `tfa` | `totalFreeGameWinAmount` | không đọc |
| `cfa`, `rLn` | (`currentFreelGameWinAmount`, `reSpinGamePayLines`) | **chết**: MKM đã đổi `cfa`→`totalFreeSpinWinAmount` (MKM:424-426), `rLn`→`respinGamePayLines` (MKM:469-471) trước; không ai đọc |

Khoá MKM khác Momotaro dùng: `mx`→`matrix`, `mx0`→`matrix0` (MKM:298-303), `pl`→`payLines`, `s`→`state`, `ss`→`subState` (MKM:409-411,
không đọc khi chơi), `rRe`→`respinGameRemain` (MKM:415-417), `fg`→`freeGame`, `fRe`, `fta`, `fa`, `fMx`, `fLn`→`freeGamePaylines`,
`nMx`, `nLn`→`normalGamePaylines`, `na`→`normalGameWinAmount`, `wa`, `wat`→`winAmountPS`, `wt`→`winType`, `bwa`→`bigwinAmount`,
`jp`→`jackpotInfo`, `mul`→`multiplier`, `isF`, `isT`. Không có trong cả hai bảng (giữ nguyên, client không đọc): `rta`, `jpAmt`, `bt`, `rt`.

### 4.2 Vào game (`jg` ⇒ `client-join-game-result`)

Đọc ở GSS:867-887 → DIR:314-340 → `Director9812.extendJoinGame` (MODIR:35-56). Như Na Tra (HOP-DONG §3) cộng thêm:

| Ô | Bắt buộc | Nghĩa | Nguồn |
|---|---|---|---|
| `exD.mb` | có | thang **tổng cược** (§3) | DIR:318, 324, 404-416 |
| `exD.eb` | không | `"0;1"`; vắng thì giữ `EXTRA_BETS {0:1}` của Config | MOCFG:35-38; DIR:411-414 |
| `exD.ed` (`eData`) | **không**, nhưng có thì phải đủ 3 đoạn | `"gp:<k>:<n>;<k>:<n>;…#okh:<HP>#op:<ngưỡng>"` | MODIR:35-56 |
| `exD.ec` | không | `"v:<ver>"` (tách `#` rồi `:`) | MODIR:23-33; DIR:326, 818-846 |
| `jp` | có | đối tượng **10 khoá** `"9812_<1..9,a>_GRAND": tiền` | DIR:328; `cc-common/_restored_scripts/r008/Jackpot.ts:52-56, 112-115` |
| `gCN` | không | kênh hũ (chung) | GSS:872-873 |
| `<userId>` | không | phiên dở `isF "F"` ⇒ `dataResume` (§9.1) | GSS:877 |

#### 4.2.1 `eData` — từng đoạn (MODIR:35-56)

`eData.split("#")`, rồi với mỗi khoá dùng `.find(e => e.includes("<khoá>")).replace("<khoá>:", "")`:

1. **`gp:`** (MODIR:41-45) — tiến trình quỷ theo mức cược: `"gp:1:3;2:0;…;a:7"`. Phần sau `gp:` tách `;` ⇒ gửi
   `RESUME_ONI_PROGRESS` cho `Bet9812` (BET9:93-101): mỗi mục `"<k>:<n>"`, khoá = **ký tự đầu** của `k`, chỉ nhận khi
   `oniProgressSteps.hasOwnProperty(k)` — mà `oniProgressSteps` khởi tạo từ `ONI_STEPS {1..9, a}` (MODS:31; MOCFG:203-214) ⇒ 🔴 **khoá mức
   cược phải đúng `1`…`9`, `a`**. Giá trị 0…9 (10 = đã đầy ⇒ đã vào miễn phí, xem §7.2).
2. **`okh:`** (MODIR:46-49) ⇒ `dataStore.initCurrentOniKingHeart = Number(…)`. Đây là **máu tối đa** của Quỷ Vương (= 10), không phải máu đang
   có: thanh máu vẽ `Stage_(okh − HP)` (OKP9:86-88), lịch sử coi `oKH === okh` là "chưa mất máu" (`MO:r003/SlotBetTableHistoryDetail9812.ts:126-129`),
   mỗi ván miễn phí mới đặt HP = okh (OKC:114-117, 236-243).
3. **`op:`** (MODIR:50-53) ⇒ `initCurrentOniProgress`. Dù tên là "current", code dùng nó làm **trần** của thanh tiến trình: tăng chỉ khi
   `current !== op`, và kẹp `current + e > op ⇒ chỉ tăng tới op` (OP9:47-55). ⇒ gửi **`op:10`** (ngưỡng). Gửi tiến trình hiện tại vào đây sẽ làm
   thanh **đứng yên** (current == op ⇒ bỏ qua).
- 🔴 `eData` có mặt mà thiếu một trong ba đoạn ⇒ `.find()` trả `undefined` ⇒ `.replace` ném **TypeError** trong `joinGameSuccess` (vỡ màn vào).
  So khớp bằng `includes`, không `startsWith` ⇒ đừng đặt trước chúng một đoạn có chứa chuỗi `gp`/`okh`/`op`.
- `eData` vắng hẳn: bỏ qua cả ba; HP mặc định 10 (MODS:26) nhưng `op` = 0 (MODS:27) ⇒ hoạt cảnh tăng tiến trình bị tắt (OP9:52) — chỉ còn
  nhảy thẳng tới `oP` (OP9:72-75). ⇒ **luôn gửi `eData`**.
- Đoạn **`bw:a;b;c`** (ngưỡng thắng lớn) đọc riêng ở DIR:342-357 (`startsWith("bw")`), tuỳ chọn. MOT không có.

**Đề xuất gửi**: `"gp:1:<n1>;2:<n2>;3:…;9:<n9>;a:<n10>#okh:10#op:10"`.

#### 4.2.2 Hũ lúc vào

`JP_NAMES: ["GRAND"]` (MOCFG:25), `JP_PREFIX_EVENT "9812_"` (MOCFG:24); khoá `"9812_" + betKey + "_GRAND"` (`cc-common/_restored_scripts/r008/Jackpot.ts:112-115`).
⇒ `jp` = `{"9812_1_GRAND":…, …, "9812_9_GRAND":…, "9812_a_GRAND":…}` (10 khoá). Cập nhật `jackpot-updated` gộp vào (`Jackpot.ts:58-61`).

### 4.3 Mức cược

- Luật in (MOIMG 6): **"25 dòng trả thưởng trên ma trận 4 hàng và 6 cột. Tổng cược = [Cược] × [Tổng số dòng]. Cược: 40 | 80 | 200 | 400 | 800 |
  2,000 | 4,000 | 8,000 | 20,000 | 40,000"** ⇒ tổng cược 1.000 · 2.000 · 5.000 · 10.000 · 20.000 · 50.000 · 100.000 · 200.000 · 500.000 · 1.000.000.
- Khớp `STEPS {1:1e3 … 9:5e5, a:1e6}` (MOCFG:191-202; không chỗ nào đọc `STEPS`) và `ONI_STEPS` 10 khoá (MOCFG:203-214). 🔴 `BETS` của Config
  (6 mức 500…500.000, MOCFG:27-34) **sai** — chỉ là mặc định trước `jg`.
- MOT: `bId "90"`, ví thử 200.000.000 → 199.500.000 sau `ng` (khung 0 `wallet`) ⇒ mức `9` = 500.000; `TRIAL_BET "9"` (MOCFG:61).
- Công thức (không all-ways, `PAY_LINE_ALLWAYS false` MOCFG:187): `denom = mBet[k] / 25` (`PAY_LINE_LENGTH 25`, MOCFG:186), tổng =
  `denom × eBet × 25` = `mBet[k]` (BD:31-35, 68-70). Nhãn "Cược" = `denom` (cược dòng), nhãn tổng = `mBet[k]` (`cc-common/_restored_scripts/r006/Bet.ts:121-131`).
  Tiền thắng một dòng = **xu bảng trả × cược dòng × hệ số** (MOT khớp với cược dòng 20.000, §4.3).
- `bId` = `betKey + extraBetKey` (BD:76-78) = `"10"`…`"90"`, `"a0"`.
- 🔴 **Server phải gửi**: `mb = "1;1000,2;2000,3;5000,4;10000,5;20000,6;50000,7;100000,8;200000,9;500000,a;1000000"` (khoá = ký tự đầu,
  DIR:408; khoá `a` cho mức 10 vì chỉ đọc một ký tự), `eb = "0;1"` (hoặc bỏ). Mỗi giá trị chia hết cho 25.
- `TOTAL_BET_CREDIT: 20` (MOCFG:39) chỉ dùng ở `showPaylineInfoAllways` (`cc-common/_restored_scripts/r020/SlotTablePaylineInfo.ts:100-107`) — Momotaro
  không all-ways nên dùng `showPaylineInfoLine` (:53, 60-75) ⇒ số 20 vô hại, không phải hệ số tiền.

### 4.4 Ký hiệu, lưới, dòng, bảng trả

#### 4.4.1 Lưới

- **6 cột × 4 hàng**: `NORMAL_TABLE_FORMAT` = `FREE_TABLE_FORMAT` = `[4,4,4,4,4,4]` (MOCFG:124-125); MOIMG 6. `mx` 24 ô **theo cột**: ô `i` = cột
  `⌊i/4⌋`, hàng `i mod 4`, hàng 0 ở trên (CHC:792-797; `cc-common/_restored_scripts/r011/DataStore.ts:170-173`).
  `TOPUP_TABLE_FORMAT`, `BONUS_TABLE_FORMAT` (MOCFG:126-127) là thừa, không ai đọc.
- `mx0` = lưới **khi cuộn dừng** (trước kỹ năng nhân vật); `mx` = lưới **sau** kỹ năng (để tính dòng). Cuộn dừng trên `mx0 || mx` (MGW:142-156,
  FGW:117-131); dòng dựng trên `mx` (MGW:171-177). Không có biến đổi thì bỏ `mx0` (MOT khung 2, 5, 6).

#### 4.4.2 Ký hiệu (hình: `cc30-momotaro-9812/data/9812-UI/9812_StaticSymbols/9812_<mã>.png`; bảng trả MOIMG 4)

| Mã | Hình | Vai |
|---|---|---|
| `2` | quả đào | thường |
| `3` | giáp đỏ | thường |
| `4` | guốc gỗ | thường |
| `5` | cờ xanh | thường |
| `6`, `7` | A, K | thường |
| `8`, `9` | Q, J | thường |
| `K` | Momotaro (WILD) | Wild, chém quỷ hình chữ thập (MOIMG 1) |
| `R1` / `K1` | Chó / Chó WILD | đổi mới lưới (respin, §6) |
| `R2` / `K2` | Khỉ / Khỉ WILD | biến ô trong tầm thành một loại (2 hoặc 3) |
| `R3` / `K3` | Trĩ / Trĩ WILD | hệ số ×2 / ×5 trong tầm |
| `R4` | Quỷ Binh | không Wild, chặn dòng; bị diệt ⇒ `K4` |
| `K4` | Quỷ Binh đã diệt (WILD) | Wild |
| `JP` | Quỷ Vương 2×2 (WILD × `oKM`) | chỉ trong miễn phí |

- Wild = `K K1 K2 K3 K4` (`SPECIAL_WILD_LIST`, MOCFG:179) + `JP` (MOIMG 4: sáu hình WILD, "Wild có thể thay thế tất cả các biểu tượng khác").
  `R1`–`R4` **không** Wild (MOT: dòng qua `R2` khung 1, `R3` khung 2, `R4` khung 5–6 đều đứt — kiểm §8).
- **Không có Scatter**: `SYMBOL_NAME_LIST` chỉ `2…9 K R1…R4` (MOCFG:174-175); thư mục hoạt cảnh chỉ `2_3_4_5_6_7_8_9, JP, K, K_Text, R1…R4`
  (`cc30-momotaro-9812/data/9812-Animation/9812_SYMBOLSMAING/`).
- Animal biến Wild **khi có `K` trên lưới** (MOIMG 1: "Khi cùng xuất hiện trên ma trận, [Wild] ném bánh cho [Khỉ, Chó, Trĩ] và biến chúng thành
  WILD với kỹ năng nâng cấp"). Client dò `K` + `K1|K2|K3` trong `mx` thô ⇒ `buffSymbols` ⇒ hoạt cảnh ném bánh (MODS:88-94; SGW9:31-33; CHC:235-269).

#### 4.4.3 Dòng và bảng trả

- **25 dòng cố định**, `PAY_LINE_MATRIX` (MOCFG:215-241; hàng của từng cột), khớp MOIMG 5: 1 `[1,1,1,1,1,1]` · 2 `[0…0]` · 3 `[2…2]` · 4 `[3…3]` ·
  5 `[1,0,0,0,0,1]` · 6 `[1,2,2,2,2,1]` · 7 `[0,1,1,1,1,0]` · 8 `[2,1,1,1,1,2]` · 9 `[2,3,3,3,3,2]` · 10 `[3,2,2,2,2,3]` · 11 `[1,1,0,0,1,1]` ·
  12 `[1,1,2,2,1,1]` · 13 `[0,0,1,1,0,0]` · 14 `[2,2,1,1,2,2]` · 15 `[2,2,3,3,2,2]` · 16 `[3,3,2,2,3,3]` · 17 `[1,0,1,0,1,0]` · 18 `[1,2,1,2,1,2]` ·
  19 `[1,2,3,2,1,0]` · 20 `[0,1,0,1,0,1]` · 21 `[0,1,2,3,2,1]` · 22 `[2,1,2,1,2,1]` · 23 `[2,1,0,1,2,3]` · 24 `[2,3,2,3,2,3]` · 25 `[3,2,3,2,3,2]`.
- Từ cột 1, liên tiếp sang phải, mỗi dòng trả tổ hợp cao nhất (MOIMG 6).
- **Bảng trả (xu × cược dòng)**, MOIMG 4 — cho 3 / 4 / 5 / 6 ô:

| Mã | 3 | 4 | 5 | 6 |
|---|---|---|---|---|
| `2` đào | 25 | 50 | 80 | 100 |
| `3` giáp | 20 | 40 | 60 | 80 |
| `4` guốc, `5` cờ | 10 | 20 | 40 | 60 |
| `6` A, `7` K | 5 | 15 | 30 | 40 |
| `8` Q, `9` J | 5 | 10 | 20 | 30 |
| 6 Wild | — | — | — | 200 |

  `PAY_TABLE` của Config (MOCFG:72-83) là bản chép Na Tra, **sai**, không ai đọc (grep `PAY_TABLE` ngoài Config: 0).
- **`pl` (khác Na Tra)**: `"<dòng>;<số ô>;<tiền 4 số lẻ>;<ký hiệu>;<hệ số>"` (MODS:37-50: `payLineID, payLineWinNumbers, payLineWinAmount, symbolName, multiplier`).
  Vd. `"17;4;4000000.0000;3;5"` = dòng 17, 4 ô giáp, 40 × 20.000 × 5. Dòng toàn Wild: ký hiệu = ô đầu (`"1;6;60000000.0000;K3;15"`, MOT khung 7).
  - Tiền ở trường 3 **đã nhân hệ số**: client vẽ `tiền/hệ số + " x " + hệ số` (STP:458-459). Trường 5 vắng ⇒ 1 (MODS:46).
  - Client sắp `pl` theo tiền giảm dần (MODS:154-158).
- **Hệ số một dòng** (suy ra, khớp **98/98 dòng** MOT, §8): `Σ hệ số ô` (danh sách `mul` = `"<ô>:<hệ số>"`, chỉ ô do Trĩ nâng) trên **đoạn thắng**
  (`số ô` đầu của dòng) `+ oKM` **một lần** nếu đoạn có ô `JP`; tổng 0 ⇒ 1. Ví dụ khung 7 dòng 1: ô 5, 9, 13 mỗi ô ×5 ⇒ 15; dòng 3: `JP` ×10 + ô 10,
  14 ×5 ⇒ 20. Cộng, không nhân. Client **không** đọc `mul` hay `oKM` (grep), chỉ đọc trường 5 ⇒ server tự tính.

### 4.5 Khung xuống theo `s`

`s`: 1 thường · 2 miễn phí · **8 respin**; `ss` (subState): 1 · 2 · **81** respin ở lượt thường · **82** respin ở lượt miễn phí
(`CURRENT_GAME_STATE`, MOCFG:53-59). Khi chơi client không đọc `ss`; lịch sử bắt buộc (§9.3).

#### 4.5.1 `s` 1 — kết quả `ng` (MGW:118-201)

| Ô | Nghĩa / quy tắc | Nguồn |
|---|---|---|
| `id`, `v` 1, `cId`, `sId`, `bId`, `isT "F"` | chung | GSS:682-690, 901 |
| `mx0`, `mx` | §4.1 | MODS:95-98 |
| `pl`, `mul` | §4.3 | MODS:154-158 |
| `aWMD`, `aMD`, `aPD` | kỹ năng (§7.1) — chỉ khi xảy ra | SGW9:22-63 |
| `iOP` | truthy khi có quỷ bị diệt (MOT: số quỷ diệt, `1`) | SGW9:45-60 |
| `oP` | tiến trình **sau** lượt, mức cược hiện tại, chuỗi (MOT `"10"`); `10` hoặc lưới có `R4` ⇒ hiệu ứng gần thắng | MGW:134-137, 178-181; ST:143-152 |
| `fg`, `fRe`, `fta` | đầy thanh ⇒ `fg 5, fRe 5, fta 5` ⇒ vào miễn phí | MGW:182-193 |
| `rRe`, `rta` | Chó ⇒ `rRe 1` ⇒ client gửi `rg` | MGW:169, 181; SGW9:135-171 |
| `wa`, `wat`, `na`/`cna` | tiền lượt / cả phiên (`na`, `cna` client không đọc) | SGD9:139-159 |
| `bwa`, `wt` | thắng lớn: có `bwa` ⇒ cảnh BigWin với `winType` `BIG`/`MEGA`/`SUPER` | MGW:181; SGW9:65-107; `MO:r001/WinEffect9812.ts:35-39, 87-102` |
| `isF` | `"F"` nếu còn respin/miễn phí | GSS:877; SGW9:230-234 |

#### 4.5.2 `s` 2 — kết quả `fg` (FGW:82-233)

| Ô | Nghĩa | Nguồn |
|---|---|---|
| `oKMD` | `"<Δhàng>;<Δcột>"` của góc trên-trái Quỷ Vương so với lượt trước; `"0;0"` ở lượt đầu (vị trí đầu cố định: cột 2–3, hàng 1–2) | OKC:145-173; ST:119-124; OKC:114-118 |
| `oKH` | máu **sau** lượt (chuỗi); `< 6` ⇒ triệu hồi Quỷ Binh dính + hiệu ứng thêm lượt | FGW:107-112, 167-187 |
| `dOKH` | máu mất ở lượt (client chỉ đọc khi nối lại) | FGD:51-55 |
| `oKM` | hệ số Wild của Quỷ Vương **sau** lượt: HP 10–6 ×2, 5–3 ×5, 2–0 ×10 (MOIMG 3; MOT) — client không đọc | MOIMG 3 |
| `aOK` | `"<ký hiệu>:<sát thương>;…"` ai đánh Quỷ Vương | CHC:110-196 |
| `aWMD`, `aMD`, `aPD`, `mul`, `pl`, `mx0`, `mx` | như §5.1 | |
| `fg` | số lượt **thêm** ở lượt này (3) — client không đọc trong miễn phí | FGW không đọc `freeGame` |
| `fRe`, `fta` | còn lại / tổng đã cấp; `fRe` tăng ⇒ hoạt cảnh "+3" (một hay hai lần tuỳ chênh ≤ 3 hay > 3) | FGW:174-187; OKP9:96-122 |
| `fa`, `cfa`, `tfa` | thắng miễn phí **không gồm respin** / lượt này + respin của nó / cộng dồn **gồm respin** — client không đọc | MOT |
| `wa`, `wat` | lượt này / cả phiên (gồm hũ) | FGW:139-141, 206 |
| `rRe`, `rta` | Chó ⇒ `rg` | FGW:143, 173 |
| `jp`, `jpAmt` | nổ hũ (§7.4) | FGW:146, 156-166, 235-278 |
| bước cuối | `isF "T"`, **không `fRe`** ⇒ bảng TotalWin (`wat`) rồi thoát | FGW:187-225 |

#### 4.5.3 `s` 8 — kết quả `rg` (MGW:128-133, 150-152; FGW:96-102, 125-127)

`ss` 81 (thường) / 82 (miễn phí); `mx0`/`mx` = lưới mới; `pl`, `mul`, `aPD`/`aMD`/`aWMD` nếu nhân vật mới xuất hiện có kỹ năng; `wa` = `ra` =
thắng của respin; `bwa`/`wt` tính trên **lượt + respin** (MOT `bwa` = `cfa`); trong miễn phí thêm `oKH`, `dOKH`, `oKM`, `aOK`, `fRe`, `fta`, `fg`,
**không `oKMD`** (Quỷ Vương không nhảy). Không có `rRe` ⇒ respin xong.

### 4.6 🔴 Respin (`rg`) — kỹ năng Chó

- **Kích hoạt**: Chó (`R1`, hoặc `K1` khi có `K`) xuất hiện. MOIMG 1: "Đổi mới toàn bộ biểu tượng đang có trên ma trận, trừ [Wild Momotaro] và
  [Quỷ Binh]" — cả `R1` lẫn Chó WILD cùng mô tả. Server báo bằng `rRe: 1` (+ `rta`) trên khung chứa Chó (MOT khung 3: `R1` ô 11 → `K1`, `rRe 1`,
  `rta 1`).
- **Client làm** (SGW9:135-171): chờ hoạt cảnh dòng, ghim Wild/Quỷ (`_showStickyWild` ⇒ ô `K` và `R4` thành "dính", STP:277-291), nhân bản Chó
  (CHC:270-285), xoá dòng giữ hiệu ứng, rồi `_respinGame` ⇒ `rg` (SGD9:105-108). Lượt respin **không trừ tiền, không trừ `fRe`** (MOT: `fRe` 2 → 5
  = 2 + 3 lượt thưởng máu).
- **Khung trả về** `s 8` (§5.3). Hoạt cảnh đổi lưới `_transformRespinSymbols` (CHC:627-689): ô Chó biến mất rồi rơi ký hiệu mới; ô đang là
  **`K`, `R4`, `JP` đổi ngay sang ký hiệu server gửi, không nổ** (CHC:660); mọi ô khác (kể cả `K1 K2 K3 K4`) nổ rồi rơi ký hiệu mới. ⇒ Server **giữ
  nguyên `K`, `R4`, `JP` tại chỗ**; vẽ lại mọi ô còn lại (gồm ô Chó). MOT khung 3 → 4: `K` ô 9, `JP` ô 1, 2, 5, 6 giữ; ô Chó 11 → `"2"`.
- **Dính khi respin**: trước lượt quay, client chỉ xoá Wild/Quỷ dính khi **không** đang respin (STP:302-310).
- **Trong respin vẫn có kỹ năng**: MOT khung 4: Trĩ mới `R3` ô 22 → `K3` (vì `K` còn), nâng ×5, đánh Quỷ Vương 2.
- **Kết thúc**: khung respin không có `rRe` (MOT khung 4). Respin chuỗi (khung `s 8` lại có `rRe`) client chịu được (`getRespinScripts` chạy bất kể
  `s`, MGW:181, FGW:173), luật server **chưa có nguồn**.
- **Tiền**: `wa` (= `ra`) là thắng của lưới respin; `wat` cộng tiếp; `cfa` = lượt gốc + respin; `bwa` (thắng lớn) gộp cả hai và chỉ gửi ở khung
  respin (khung 3 thắng 27,6× nhưng không `bwa`; khung 4 `bwa` = 113.800.000).
- **Thứ tự trong một phiên trả tiền** (MOT, `v` 1…9): `ng` (v1, đầy thanh ⇒ `fg 5`) → `fg` (v2) → `fg` (v3) → `fg` (v4, Chó ⇒ `rRe 1`) → **`rg`**
  (v5, `s 8 ss 82`, +3 lượt) → `fg` (v6) → `fg` (v7) → `fg` (v8, +3 lượt) → `fg` (v9, hạ Quỷ Vương ⇒ hũ, `isF "T"`). Respin cũng có thể xảy ra ở
  lượt thường (`ss 81`; MGW:89-105, 128-133): `ng` (rRe) → `rg` → (nếu đầy thanh) `fg`….

### 4.7 Nhân vật, thanh tiến trình, Quỷ Vương, hũ

#### 4.7.1 Kỹ năng và định dạng dữ liệu

| Nhân vật | Tầm (MOIMG 1, xác nhận bằng MOT) | Dữ liệu | Nguồn |
|---|---|---|---|
| Momotaro `K` | chữ thập: 4 ô kề trên/dưới/trái/phải | `aWMD = "K4:<ô>;<ô>"` = Quỷ Binh bị chém (chỉ khi có) | CHC:197-234; khung 0 `"K4:16"`, 7 `"K4:11"`, 8 `"K4:6"` |
| Khỉ `R2` | 2 cột × 3 hàng: cột của nó (trên/dưới) + một cột bên (`R`/`L`) | `aMD = "<R\|L\|F>:<ô bị đổi>-<ô trong tầm>"` | CHC:304-400; khung 1 `"R:6;8-4;6;8;9;10"` |
| Khỉ WILD `K2` | 3×3 quanh nó (`F`) | như trên | khung 0, 7 |
| Trĩ `R3` | một hàng, từ cột kế sang hướng `R`/`L` tới mép | `aPD = "<R\|L>:<hàng>[;<hàng 2>]-<ô>:<hệ số>;…"`, ×2 | CHC:401-563; khung 2 `"L:1-17:2;1:2;13:2"` |
| Trĩ WILD `K3` | hai hàng: hàng nó (sang hướng) + hàng kề (cả cột của nó) | như trên, ×5 | khung 0 `"R:1;2-6:5;…"`, 4 `"L:2;1-…"`, 7 |
| Chó `R1`/`K1` | cả lưới | `rRe` (§6) | |

- **Khỉ**: phần trước `-` = ô bị đổi: ký hiệu mới đọc từ **`mx`** của chính ô đó (`K4` nếu là `R4` bị diệt; khác ⇒ `CHANGE_TO_SYMBOL`) (CHC:754-791);
  ô trong tầm mà không ở phần trước ⇒ hiệu ứng "chặn", giữ nguyên (CHC:690-700). Ô `K R1 R3 K1 K3 K4 JP` bị client lọc khỏi tầm (CHC:321, 336-338).
  MOT: khung 0 (K2) đổi cả 8 ô thành `2` (kể cả ô `3`); khung 1 (R2) đổi `5`, `4` → `2` nhưng **giữ** ô `3`; khung 7 (K2, có Quỷ Binh trong tầm)
  chỉ diệt 3 Quỷ, không đổi ô nào. Luật chọn ô/loại: **chưa có nguồn**.
- **Trĩ**: mỗi ô `"<ô>:<v>"`; `v` 2/5 = hệ số; **`v` 1 = ô Quỷ Binh do chính Trĩ diệt** (không hệ số) — MOT khung 7: ô 17, 21 (`R4`→`K4`) mang `:1` và
  **không** có trong `mul`; ô 5, 13 (Quỷ do Khỉ diệt trước) mang `:5` và có trong `mul`. Ô `JP` không ghi (khung 2, 4). `mul` = các mục `v ≥ 2` của
  `aPD` (khớp mọi khung). Hàng nào được đánh trước: thứ tự trong phần hàng (CHC:427).
- **Thứ tự hoạt cảnh trong một khung** (SGW9:22-63): ném bánh (`buffSymbols`) → Momotaro (`aOK` nếu có, kèm Quỷ của `aWMD`; không thì `aWMD`) → Khỉ
  → Trĩ. Server tính theo cùng thứ tự (khung 7: Quỷ do Khỉ diệt trước Trĩ ⇒ nhận ×5).

#### 4.7.2 Thanh tiến trình quỷ (lượt thường)

- MOIMG 2: "Mỗi Quỷ Binh bị tiêu diệt trở thành WILD giúp Momotaro tiến một bước đến gần lâu đài Quỷ Vương. Diệt hết Quỷ Binh trên đường dẫn đến lâu
  đài: kích hoạt ngay Vòng Quay Miễn Phí với 5 lượt quay." Hình thanh có **10 nấc** (crop MOIMG 2). Mọi nhân vật diệt Quỷ đều cộng
  (CHC:204, 228, 383, 394, 475, 526, 558: `INCREASE_ONI_PROGRESS` theo số Quỷ).
- **Theo từng mức cược**: client giữ `oniProgressSteps[betKey]` (MODS:31), đổi mức cược ⇒ hiện tiến trình của mức đó (BET9:37-42, 103-113);
  lượt thường ghi `oP` vào mức hiện tại (MGD:62-66 → BET9:115-124). Vào miễn phí ⇒ client đặt mức đó về **0** (SGW9:196-198 → SGD9:226-230).
- MOT khung 0: tiến trình 9 (thử: client đặt sẵn 9, BET9:81-91), diệt 1 (`iOP 1`) ⇒ `oP "10"` ⇒ `fg 5`.
- Server phải: lưu tiến trình 0…9 theo (người, mức cược) qua các phiên; gửi lúc vào trong `gp`; mỗi lượt thường có diệt Quỷ gửi `iOP` + `oP`; đủ 10 ⇒
  `fg 5`, `fRe 5`, `fta 5`, rồi lưu 0. Diệt vượt (vd. 9 + 3) có dồn sang không: **chưa có nguồn** (client kẹp ở `op`, OP9:55).
- Quỷ Binh ở lượt thường **không dính** sang lượt sau (STP:309: không miễn phí, không respin ⇒ xoá hết dính).

#### 4.7.3 Vòng miễn phí — đánh Quỷ Vương

- Vào: 5 lượt (MOIMG 2; MOT `fg 5`). Quỷ Vương `JP` 2×2 xuất hiện ở giữa (ô cột 2–3, hàng 1–2; ST:119-124, OKC:114-118), máu `okh` (10).
- MOIMG 3: "Chiến đội Quả Đào tấn công Quỷ Vương trong tầm đánh"; "Quỷ Vương di chuyển đến vị trí ngẫu nhiên sau mỗi lượt quay"; thanh máu
  WILD×2 (5 nấc) · WILD×5 (3 nấc) · WILD×10 (2 nấc); "Khi máu chạm các mốc +3 ⇒ nhận thêm 3 lượt"; ở pha ×5, ×10 "Quỷ Vương triệu hồi thêm Quỷ
  Binh sau khi di chuyển"; "Đánh bại Quỷ Vương: thắng ngay JACKPOT".
- Pha theo máu: ≥ 6 pha 1, 3–5 pha 2, 1–2 pha 3, 0 hạ (OKC:106, 183). Mốc +3 khi máu xuống ≤ 5 và ≤ 2 (MOT khung 4: 7 → 4 `fg 3`; khung 7: 4 → 1 `fg 3`).
- Sát thương mỗi khung = Σ `aOK` = `dOKH`: Momotaro 1 nếu `JP` kề chữ thập; Khỉ 1 nếu `JP` trong tầm; Trĩ = **số hàng tầm cắt qua `JP`** (1 hoặc 2:
  khung 4 `K3:2` khi `JP` phủ cả hai hàng, khung 7 `K3:1` khi chỉ một hàng). Chó: client không có nhánh `R1`/`K1` trong `playAttackOniKing`
  (CHC:120-137 chỉ xét `K`, `R2/K2`, `R3/K3`) ⇒ Chó không đánh Quỷ Vương.
- **Quỷ Binh dính khi máu < 6**: client tạo Quỷ dính cho mọi ô `R4` mới (STP:258-275, FGW:107-112) và giữ chúng qua các lượt (STP:302-310). MOT:
  khung 5 triệu hồi ô 17, 21; khung 6 giữ 17, 21 + mới 12, 13; khung 7 giữ cả bốn + mới 5, 11, rồi diệt hết; khung 8 mới ô 6. ⇒ server giữ Quỷ chưa
  chết ở nguyên ô qua các lượt miễn phí khi máu < 6.
- **Hết**: (a) máu 0 ⇒ nổ hũ, **kết thúc ngay**, lượt còn lại bỏ (khung 8: `fta 11`, mới chơi 7, không `fRe`); (b) hết lượt ⇒ bảng TotalWin, không hũ.
- `oKMD` mỗi `fg` (§5.2); vị trí sau khi nhảy phải khớp ô `JP` trong `mx`; client lấy vị trí khi nối lại từ ô `JP` đầu tiên theo thứ tự cột
  (MODS:109-124).

#### 4.7.4 Hũ — một tầng GRAND theo mức cược

- `JP_NAMES ["GRAND"]` (MOCFG:25) ⇒ 10 hũ `"9812_<k>_GRAND"`.
- Mầm thử (`DEFAULT_TRIAL_JACKPOT`, MOCFG:41-52; MOT `trialJpl`): **800 × tổng cược** (mức 1 = 800.000 … mức `a` = 800.000.000).
- Góp: MOT `9812_9_GRAND` 400.000.000 → **400.005.000** sau một lượt 500.000 ⇒ **1 %** tổng cược mỗi lượt trả tiền; nổ ⇒ về mầm 400.000.000 (khung 8).
- Nổ: chỉ khi hạ Quỷ Vương (MOIMG 3). Khung cuối: `jp ["9812_9_GRAND;4.00005E8"]` (client đọc phần tử **cuối**, `slice(7)` lấy tên tầng, `Number()`
  lấy tiền — FGW:235-243), `jpAmt` (không đọc). Tiền hũ cộng vào `wat`, không vào `wa`/`fa`/`cfa`/`tfa`. Gửi số nguyên (`"400005000"`).
- Client tạm dừng cập nhật hũ khi khung có `jp` (FGW:93-95), hiện cảnh nổ do nhân vật ra đòn cuối (CHC:171-180, 358-367, 447-466).

### 4.8 MOT — từng khung (tổng cược 500.000, cược dòng 20.000)

Mọi dòng `pl` của 9 khung (98 dòng) được tính lại bằng §4.3 (bảng trả MOIMG 4, 25 dòng, Wild = `K K1–K4 JP`, hệ số = Σ `mul` + `oKM` một lần): **khớp
cả 98, không thiếu, không thừa** (mô hình nháp của làn khi khảo sát; bước B tái hiện bằng bài C#). Tổng `pl` = `wa` mọi khung.

| # | Lệnh, `v`, `s`/`ss` | Chuyện gì xảy ra | Tiền |
|---|---|---|---|
| 0 | `ng` v1, 1/1 | `K` ô 12; `R3` ô 5 → `K3`, `R2` ô 18 → `K2`; `K` chém `R4` ô 16 (`aWMD K4:16`); `K2` (F) đổi 8 ô thành `2`; `K3` (R, hàng 1;2) ×5 trên 9 ô; `iOP 1`, `oP "10"` ⇒ `fg 5`, `fRe 5`, `fta 5` | 4 dòng giáp ×5: 2+2+2+4 tr = **10 tr** = `wa` = `wat` = `na` = `cna`; `bwa` 10 tr (20×) `wt BIG`; ví 200 tr − 0,5 tr = 199,5 tr |
| 1 | `fg` v2, 2/2 | Quỷ Vương ở giữa, `oKMD "0;0"`; `R2` ô 5 (R) đổi ô 6, 8 → `2`, giữ ô 4 (`3`); `aOK R2:1` ⇒ HP 9, `oKM 2` | 3 dòng ×2: 3,2+1,6+2 = **6,8 tr**; `wat` 16,8; `fa`=`cfa`=`tfa` 6,8; `fRe 4` |
| 2 | `fg` v3 | `oKMD "0;-1"`; `R3` ô 21 (L, hàng 1) ×2 ô 17, 13, 1 (bỏ `JP`); `aOK R3:1` ⇒ HP 8 | 12 dòng = **10 tr** (20×, `BIG`); `wat` 26,8; `tfa` 16,8; `fRe 3` |
| 3 | `fg` v4 | `oKMD "0;-1"`; `K` ô 9, `R1` ô 11 → `K1`; `aOK K:1` ⇒ HP 7; **`rRe 1`, `rta 1`** | 16 dòng = **13,8 tr** (27,6×, **không** `bwa`); `wat` 40,6; `tfa` 30,6; `fRe 2` |
| 4 | **`rg`** v5, **8/82** | Lưới mới, giữ `K` ô 9 và `JP` ô 1,2,5,6; `R3` mới ô 22 → `K3` (L, hàng 2;1) ×5 trên 7 ô; `aOK K:1;K3:2` = `dOKH 3` ⇒ HP 4 (qua mốc 5) ⇒ `fg 3`, `fRe 5`, `fta 8`, `oKM 5`; không `oKMD`, không `rRe` | 15 dòng = **100 tr** = `wa` = `ra`; `cfa` 113,8 = 13,8 + 100 = `bwa` (`SUPER`); `wat` 140,6; `tfa` 130,6; **không `fa`** |
| 5 | `fg` v6 | `oKMD "1;4"`; pha 2 ⇒ triệu hồi `R4` ô 17, 21; không đòn | 2 dòng: 0,2 tr (×1) + 4 tr (×5) = **4,2 tr**; `fa` 34,8 (= `tfa` 134,8 − 100); `fRe 4` |
| 6 | `fg` v7 | `oKMD "-2;-3"`; giữ `R4` 17, 21 + mới 12, 13 | 12 dòng ×5 = **28 tr** (56×, `MEGA`); `fa` 62,8; `fRe 3` |
| 7 | `fg` v8 | `oKMD "2;-1"`; giữ 12,13,17,21 + mới 5, 11; `R3` ô 1 → `K3`, `R2` ô 9 → `K2`, `K` ô 10; `K` chém 11, `K2` diệt 5,12,13, `K3` diệt 17,21 (`:1`) và ×5 7 ô; `aOK K3:1;K2:1;K:1` ⇒ HP 1 (qua mốc 2) ⇒ `fg 3`, `fRe 5`, `fta 11`, `oKM 10` | 22 dòng = **379 tr** (`SUPER`); `wat` 551,8; `fa` 441,8 |
| 8 | `fg` v9 | `oKMD "-1;2"`; mới `R4` ô 6; `K` ô 5 chém 6 + `aOK K:1` ⇒ HP 0 ⇒ **hũ** `jp ["9812_9_GRAND;4.00005E8"]`, `jpAmt 400005000`; `isF "T"`, không `fRe` | 12 dòng ×10 = **59 tr** (`SUPER`); `fa` 500,8; `tfa` 600,8; **`wat` 1.010.805.000** = 10 + 600,8 + 400,005 tr; ví 199,5 tr + 1.010,805 tr = **1.210.305.000** ✓; `trialJpl` mức 9 về 400.000.000 |

- Chuỗi `wat`: mỗi khung = khung trước + `wa`; khung cuối + hũ — khớp cả 9. `fa` = `tfa` − 100 tr (respin) từ khung 5 — khớp.
- **Số không tái tạo được bằng luật**: không có số tiền nào. Không tái tạo được *lựa chọn* (RNG/luật ẩn): ô Khỉ đổi (khung 1, 7), hướng `L/R` và hàng thứ
  hai của Trĩ, chỗ Quỷ Vương nhảy, số/chỗ Quỷ triệu hồi, lưới respin (khung 4 giữ 10/19 ô vẽ lại trùng ký hiệu cũ — nhiều hơn ngẫu nhiên đều, có thể
  là kịch bản dàn), ngưỡng `wt` (BIG ở 20×, MEGA ở 56×, SUPER từ 113,8×; ranh giới giữa 56× và 113,8× không xác định).

### 4.9 Nối lại, chơi thử, REST

#### 4.9.1 Nối lại (`<userId>` với `isF "F"` trong kết quả `jg`)

- Lượt thường (MGW:23-116) đọc: `bId`, `nMx` (hoặc `mx`), `fta`, `fMx`, `rRe`, `wat`, `oP`, `aPDN`, và `normalGamePayLines` (§10.2). `fta > 0` ⇒ vào miễn
  phí (`fMx` có ⇒ nối giữa vòng, không ⇒ màn vào); `rRe` ⇒ **gửi lại `rg`**; còn lại ⇒ kết thúc phiên.
- Miễn phí (FGW:24-80; FGD:30-58) đọc: `rRe`, `wat`, `fLn`, `oKH`, `aPDF`, `fRe`, `fg`, `dOKH`; vị trí Quỷ Vương = ô `JP` đầu tiên của
  `mx0 || mx || fMx || nMx` (MODS:109-124) ⇒ 🔴 **không gửi `mx` là lưới thường** khi đang giữa vòng miễn phí (vị trí sẽ về ô 0); gửi `fMx` (lưới lượt
  miễn phí cuối, có `JP`). Nối lại giữa respin còn tính lại `spinTimes` từ `oKH + dOKH` và `fRe ≥ 3` (FGD:51-55).
- Thanh tiến trình nối lại = `oP` (MGW:67-69).

#### 4.9.2 Chơi thử

- Bật thử: `UIManager.switchToTrialMode` đặt mức `TRIAL_BET "9"` (`cc-common/_restored_scripts/r011/UIManager.ts:435-446`), rồi Momotaro đặt **tiến
  trình thử mức 9 = 9**, mọi mức khác 0 (UI9:112-121 → BET9:81-91). Ví thử 200 tr (MOCFG:60), hũ `DEFAULT_TRIAL_JACKPOT`.
- Phiên thử đầu tiên phát lại **MOT (1 phiên)** ở client (GSS:501-521; `_spinTutorialIndex` về 0 mỗi lần bật thử, GSS:442-445). Từ phiên thứ hai client
  gửi `ngt` / `fgt` / **`rgt`** và đợi khung `isTrialMode` có `wallet`, `trialJpl` như MOT. Sau MOT, tiến trình thử mức 9 đã về 0 (vào miễn phí).
- Tối đa `MAX_PLAY_TRIAL 20` phiên thử rồi hộp "Quay về chế độ chơi thật" (MOCFG:190; MGD:36-39, 112-128). Về thật: `lgt` (UI9:133).

#### 4.9.3 REST (gốc `API_URL`, như Na Tra §13) — chỗ Momotaro đọc thêm

- **getHistoryUserSpins**: không all-ways ⇒ cột dòng hiện `bettingLines` (`cc-common/_restored_scripts/r006/SlotBetCellHistory.ts:72-73`) ⇒ gửi `25`. Không có
  `DotsHistory` riêng (không đọc `selectedOption`).
- **getHistoryUserSpinSummary** (`MO:r003/SlotBetHistoryDetail9812.ts:103-151`): mục tóm tắt đọc `totalWinAmount`, **`metaData.cna`** (thắng thường),
  **`metaData.tfa`** (thắng miễn phí), `totalJpWinAmount`, `eventExtraAmountTotal`/`userLevel` (tuỳ chọn) (`MO:r003/SlotBetSummaryHistory9812.ts:24-26`);
  `metaData.jpInfo` (`LOAD_JP_DATA`, không thấy ai nghe). `scroll` **được phép vắng** (`e && e.forEach`, :235), mục `"<chỉ số>:<normal|free|respin>"` ⇒ tab
  "Normal", "Free n", "Respin n" (respin đếm lại từ 1 mỗi cụm, :230-256).
- **getHistoryUserSpinDetails** (`…SlotBetTableHistoryDetail9812.ts:92-267`): `matrixResult` (24, theo cột), `matrixFormat [4,4,4,4,4,4]`,
  **`result.metaDataDetail` bắt buộc ở mọi bước** (`GameModeHistory9812.ts:38` đọc `.ss` không kiểm), với `oP` (bước thường) hoặc `oKH` + `oKM` (bước miễn
  phí), `aPD` (vẽ hệ số), **`ss` 81/82 cho bước respin** (tab respin chỉ hiện khi `ss` là 81 hoặc 82, `GameModeHistory9812.ts:39-40`); `paylines` = **mảng
  chuỗi dạng `"[pl1,pl2,…]"`** (tách `[`, `]`, `,`, `:183-185`); `winAmount` (**số**, vì client cộng `winAmount + jackpotAmount`, :143-146);
  `latestWinJackpotInfo:[{jackpotAmount}]`.
- **jackpothistory/slot**: chung (`kts_9812`); client gửi `type "GRAND-MAJOR"`, `betIds "10-20-30-40-50-60"` (MOCFG:92-94, bản chép, không khớp game) ⇒
  server bỏ qua, trả các lần nổ GRAND. Ô thời gian `new Date(time)` (`MO:r003/SlotJackpotCellHistory9812.ts:23-29`).
- Sảnh: icon `ico-game-pack/data/prefabs/ico_momotaro.prefab` có nhãn `lbl_jackpot_single` (một hũ) — nguồn số như Na Tra.

### 4.10 Tật của client và "Chưa có nguồn"

#### 4.10.1 Tật

1. `eData` có mặt mà thiếu `gp`/`okh`/`op` ⇒ TypeError lúc vào (MODIR:41-53); so khớp `includes` ⇒ đoạn lạ chứa `gp`/`op` đặt trước sẽ bị nhận nhầm.
2. `op` là **trần** của thanh, không phải tiến trình hiện tại (OP9:51-55); `okh` là **máu tối đa** (OKP9:86-88).
3. Khoá mức cược phải là `1…9, a` (một ký tự, có trong `ONI_STEPS`) — khác thì tiến trình bị bỏ (BET9:95-99) và `slice(7)` tên hũ sai (FGW:242).
4. Nối lại lượt thường đọc `normalGamePayLines` (L hoa, MGW:28) nhưng MKM đổi `nLn` thành `normalGamePaylines` (MKM:56-57) ⇒ dòng thắng lúc nối lại
   không bao giờ hiện, trừ khi server gửi đúng khoá dài `normalGamePayLines`.
5. `cfa`, `rLn` trong `_mapNewKeys` là mã chết (MKM đổi trước). `getPaylineMap` đọc `payLineSymbol` không tồn tại ⇒ bản đồ rỗng (MODS:164-175), vô hại.
6. Client **không** đọc `oKM`, `mul`, `ss`, `rta`, `ra`, `cna`, `tfa`, `fa`, `jpAmt` khi chơi — hệ số trên màn hình chỉ từ trường 5 của `pl`.
7. Respin: ô `K`/`R4`/`JP` được "đổi ngay" không hoạt cảnh (CHC:660) ⇒ server gửi khác ký hiệu ở đó thì đổi hình đột ngột; ô `K1–K4` luôn nổ và thay.
8. `oP` là số `0` thì falsy ⇒ không cập nhật (MGW:178) — gửi chuỗi như MOT.
9. Config sai so với luật in: `BETS` 6 mức (MOCFG:27-34), `PAY_TABLE` (MOCFG:72-83), `TOTAL_BET_CREDIT 20` (MOCFG:39), `JP_LIST_HISTORY`/`BET_IDS`
   (MOCFG:92-94), `TUTORIAL_TEXT` (MOCFG:249-260, nói về "Eva", "Bonus", "Free" của game khác). Server phải gửi `mb` đúng.
10. MOT khung có cả `isT "F"` lẫn `isTrialMode: true`: `mapObjectKey` duyệt khoá theo thứ tự, khoá sau ghi đè ⇒ `isTrialMode` = `true`
    (`cc-common/_restored_scripts/r001/utils2.ts:292-298`); khung không có `uId`.
11. Thắng lớn chỉ hiện khi server gửi `bwa` (+ `wt`), không tự tính như Na Tra (MGW:181; FGW:173).

#### 4.10.2 Chưa có nguồn (client không biết)

- Dải cuộn / trọng số mỗi cột (thường, miễn phí, respin), RTP, xác suất `K`, từng nhân vật, `R4` ở lượt thường; có `R4` ở pha 1 miễn phí không.
- Khỉ: chọn loại (`2` hay `3`) và ô nào bị đổi (MOT khung 1 giữ ô `3`, khung 7 không đổi gì khi có Quỷ trong tầm).
- Hướng `L/R` của Khỉ thường và Trĩ; hàng thứ hai của Trĩ WILD (MOT: hàng 1 → 1;2, hàng 2 → 2;1).
- Respin: có giữ thêm gì ngoài `K`/`R4`/`JP` không; `R1` không có `K` có respin không (MOIMG 1 nói có); respin chuỗi; số `rta` tối đa.
- Diệt vượt ngưỡng 10 có dồn sang phiên sau không; tiến trình có dồn khi phiên bị bỏ dở lúc vừa đầy không.
- Quỷ Vương: luật nhảy (MOT: luôn trong lưới, không đè Quỷ dính), số và chỗ Quỷ triệu hồi (MOT 2, 2, 2, 1), Quỷ Vương có đè Quỷ dính được không.
- Hũ thật: mầm (thử 800×), phần góp (thử 1 %), có nhà bù không.
- Ngưỡng `wt` (BIG/MEGA/SUPER) và có gửi `bwc` không.
