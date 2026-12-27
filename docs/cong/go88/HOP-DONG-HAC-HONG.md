# Hợp đồng dây — Hắc Hồng đời B (Go88, Hitclub; gid client 88, lối vào `vgmn_88`; mã chuẩn 610)

Ngày: 2026-12-27 · Trạng thái: **lead duyệt 27/12** (chat 23 đợt 4), các câu trả lời ở mục 16. Hệ số đỏ/đen 2,00 theo ảnh luật in trên
bàn (mục 2), hũ nổ bằng **sảnh đồng chất của chất được chọn** (mục 8.4), nhịp 15 s cược / 15 s kết quả (20 s khi nổ hũ) (mục 4), mức
cược 500 / bội 500 / trần 100 tr (mục 1): lead chốt. Mã server: gói 1 đã làm (mục 15).

**Ảnh luật CÓ trong client** (chủ dự án: "ảnh luật trong client có thì bắt buộc theo đúng"): bảng trả nằm ngay trong ảnh mặt bàn
(mục 2) — hợp đồng theo đúng ảnh, không đề xuất khác.

Mục lục: 0 Phép đo hai cổng · 1 Luật và quyết định · 2 Bảng trả (ảnh luật) · 3 Socket và định tuyến · 4 Vòng đời ván và nhịp ·
5 Lệnh lên · 6 Khung xuống · 7 Chuỗi cam kết và không lộ · 8 Tiền và hũ · 9 Số dư · 10 REST và cấu hình · 11 Ô sảnh và bảng hũ sảnh ·
12 Lỗi sẵn của client · 13 Không có bản Sunwin · 14 Hitclub khác gì · 15 Việc phải làm · 16 Câu hỏi cho lead

**Nguồn** (đọc ngày 2026-12-27):
- Go88: repo client, nhánh `portal/go88-m1`, HEAD `e0ac4b3df`;
- Hitclub: repo client, nhánh `portal/hitclub-m1`, HEAD `fa790affa`;
- backend `main` `daf1856f6`.

Ký hiệu như [`HOP-DONG-TAM-HOA.md`](HOP-DONG-TAM-HOA.md):
- **[ĐỌC]** — người lập mở đúng dòng đó ngày 2026-12-27. Dòng dẫn không gắn ký hiệu là [ĐỌC];
- **[ĐO]** — chạy lệnh hay tính bằng máy; lệnh hoặc kết quả ghi ngay đó;
- **[SUY]** — rút từ dòng đã đọc, chưa kiểm bằng client chạy thật;
- **[ĐỊNH NGHĨA]** — client không quy định; hợp đồng đề xuất, lead duyệt.

Tài liệu liên quan:
- khuôn: [`HOP-DONG-TAM-HOA.md`](HOP-DONG-TAM-HOA.md) (cùng socket mini, cùng kiểu ván theo nhịp, cùng chuỗi cam kết) và
  [`HOP-DONG-BAU-CUA-BONUS.md`](HOP-DONG-BAU-CUA-BONUS.md) (cùng khung bàn `GbTable…`: ghế, phỉnh, `bs`/`ps`/`tPs`);
- chuỗi cam kết: [`HOP-DONG-TAI-XIU-MD5.md`](HOP-DONG-TAI-XIU-MD5.md) §5–§6;
- hũ: [`../../THIET-KE-HU.md`](../../THIET-KE-HU.md) (Mô hình A bản 2); cần gạt admin:
  [`../../THIET-KE-ADMIN-CAN-THIEP.md`](../../THIET-KE-ADMIN-CAN-THIEP.md) §3; sảnh: [`../THIET-KE-SANH-DOI-B.md`](../THIET-KE-SANH-DOI-B.md).

Viết tắt. Mã game nằm ở hai chỗ, **cùng đường, cùng số dòng ở hai client** (mục 0): `assets/scripts/T1xx/` và
`assets/subgames/hachong/scripts/T1xx/` (viết `HH/T1xx/…`).

| Viết tắt | Tệp (cả hai client) |
|---|---|
| HHC · HRH · HMS | `T120/HHController.ts` · `T120/HHRequestHandler.ts` · `T120/HHMessage.ts` |
| HMD · HUT · HCB | `T120/HHMD5.ts` · `T120/HHUtils.ts` · `T120/HHCountDownBar.ts` |
| HCR · HDL · HCF | `HH/T120/HHCardResult.ts` · `HH/T120/HHDealer.ts` · `HH/T120/HHConfig.ts` |
| HCC · HCG | `HH/T120/HHChatController.ts` · `HH/T607/RMCHacHongConfig.ts` |
| HST · HDT · HSI | `HH/T122/HHStatistic.ts` · `HH/T122/HHDragonTail.ts` · `HH/T122/HHStatisticItem.ts` |
| HLH · HLI · HLD | `T121/HHPopupLSH.ts` · `HH/T121/HHLSHItem.ts` · `T121/HHLSHDetailPanel.ts` |
| HLC · HHI · HHD | `T118/HHPopupLSC.ts` · `HH/T118/HHBetHistoryItem.ts` · `T118/HHBetHistoryDetailPanel.ts` |
| HPL · HPI · HPM · HMM | `T125/HHPopupPlayerList.ts` · `HH/T125/HHPopupPlayerListItem.ts` · `T125/HHPopupManager.ts` · `HH/T125/HHMainMenu.ts` |
| HBX · HXI | `T124/HHPopupBXH.ts` · `T124/HHBXHItem.ts` |
| GBI · GEB · GCC | `T114/GbTableGameBetItem.ts` · `T114/GbTableGameEntriesBet.ts` · `T115/GbTableChipCoodinator.ts` |
| GJR · GPS · GCO | `T115/GbTablePlayerJoinRoomManager.ts` · `T115/GbTablePlayerSeat.ts` · `T115/GbTableGameConfig.ts` |
| CHD · SLC · MGN | `T063/ChatDialog.ts` · `T075/SlotLSCView.ts` · `T589/MiniGameNode.ts` |
| MCH | `T642/MessageCardGameHandler.ts` — Hitclub ở `T643/` (mục 14) |
| CSV · FIRE | `assets/subgames/hachong/_frompack/Localization_HacHong.csv` · `assets/subgames/hachong/HacHong/HacHong.fire` |
| ATL | `assets/subgames/game_chung/Spines/BlackRed_Animation/BlackRed_Animation.{atlas,png}` (ảnh luật, mục 2) |
| GIRL | `assets/subgames/hachong/Spines/BlackRed_Girl_nCards/BlackRed_Girl_nCards.json` (hoạt cảnh người chia, mục 4) |

## 0. Phép đo hai cổng (chạy lại được)

Chạy ở thư mục chứa hai bản checkout, `G` = `go88-m1/assets`, `H` = `hitclub/assets`:

```bash
n=0; k=0
for f in $(cd $G && find . -name 'HH*.ts' | sort); do n=$((n+1))
  cmp -s <(sed -E 's/T[0-9]{3}/T###/g' "$G/$f") <(sed -E 's/T[0-9]{3}/T###/g' "$H/$f") || { k=$((k+1)); echo "KHÁC $f"; }
done; echo "đã so $n tệp, $k khác"
```

Kết quả ngày 2026-12-27 [ĐO]:
- Mã game: **39 tệp `HH*.ts`, 0 khác** sau chuẩn hoá. So thô thì **17 tệp khác** — chỉ khác đường import `T###`
  (`T639`→`T640`, `T641`→`T642` ở Hitclub). Không tệp nào chỉ có ở một bên.
- Bundle `assets/subgames/hachong` (47 tệp, bỏ `.meta`): **6 khác**, đều là `.ts` và đều chỉ khác đường import.
  Không prefab, không ảnh, không CSV nào khác.
- Ghế bàn: `lsChairPos` của scene có **6** phần tử ở cả hai [ĐO: đọc `HacHong.fire`, thành phần `9ffd4dMFTdPL6dncensR6TW`].
- Số mục một trang: lịch sử cược 9 (SLC:22), lịch sử hũ 9 (HLH:18), danh sách người chơi 9 (HPL:17) — cùng giá trị ở hai client.

⇒ Dây Hắc Hồng của hai client **giống hệt**; mọi dòng dẫn ở đây đúng cho cả hai.

Ngoài bundle [ĐO]:
- Hằng: `GAME.HAC_HONG = 88` (MCH:117), `GAMEID.HAC_HONG = "vgmn_88"` (MCH:180); Hitclub `T643/…`:117, :178.
- Bundle: `"HacHong": "hachong"` và `"hachong": ["game_chung"]` (`assets/scripts/_bundle/GameBundleConfig.ts:30, 168`;
  Hitclub :30, :169). Scene: `GameConfigs.SceneName.HacHong = "HacHong"` (`T063/GameDefine.ts:126`; Hitclub :123).
- Mã lệnh 5000–5022: ngoài các tệp `HH*` không tệp `.ts` nào của hai client dùng các số đó dưới dạng mã lệnh socket mini
  [ĐO: `grep -E '\b(5e3|500[0-9]|501[0-9]|502[0-2])\b'` trên `assets/scripts`, `assets/subgames`, bỏ `HH*`: rỗng] ⇒ không va lệnh
  game khác trên socket mini.

## 1. Luật và quyết định

Ba lá của **một bộ 52** được chia một lần mỗi ván; chín cửa được trả theo thứ ba lá đó làm ra.

| Điều | Client | Server |
|---|---|---|
| Lá bài | Lá là số 0..51; `rank = ⌊lá/4⌋` (0 A … 12 K), `suit = lá % 4` — **0 bích, 1 nhép, 2 rô, 3 cơ** (HUT:7-16; HCR:114-121 đặt tên `Spade`/`Club`/`Diamond`/`Heart`) | `Games.HacHong.Deck`; cột `drawn`, `result` là `smallint[3]`, hàm `game.hachong_cards_are` giữ "ba lá khác nhau, mỗi lá 0..51" |
| Chín cửa | `eid` **0 Đỏ · 1 Đen · 2 Sảnh · 3 Đôi · 4 Thùng · 5 Bích · 6 Nhép · 7 Rô · 8 Cơ** — ba nguồn độc lập: `betId` của chín nút trong FIRE (`RED` không ghi `betId` ⇒ mặc định 0; `BLACK` 1 … `HEART` 8, FIRE thành phần 447-491), bảng `switch` của chi tiết lịch sử cược (HHD:130-175), bảng `switch` của chi tiết lịch sử hũ (HLD:80-108) | `Games.HacHong.BetEntry`, cùng số; cột `entry` của bảng cược |
| Đen | ≥ 2 trong 3 lá có chất ∈ {0 bích, 1 nhép} (HUT:1-6) | `Outcome.IsBlack` |
| Đỏ | Không phải Đen (HLD:110-114: `isBlack` thì tô Đen, **ngược lại** tô Đỏ) — ba lá nên hai cửa luôn bù nhau | `Wins(Red) = !IsBlack` |
| Sảnh | Ba hạng liên tiếp, **hoặc** (0, 11, 12) = A-Q-K (HUT:22-29) | `Outcome.IsStraight` |
| Đôi | Hai lá bất kỳ cùng hạng (HUT:30-32) — gồm cả ba lá cùng hạng | `Outcome.IsPair` |
| Thùng | Ba lá cùng chất (HUT:17-21) | `Outcome.IsFlush` |
| Bích / Nhép / Rô / Cơ | **Có ít nhất một lá** chất đó (HLD:126-137: `if (!(0 != c && 0 != h && 0 != u))` cho bích…) | `Wins(suit) = cards.Any(…)` |
| Phỉnh | Nhóm G0 (cả Go88 lẫn Hitclub): `500 · 1K · 5K · 10K · 50K · 100K · 500K · 1 tr · 5 tr · 10 tr · 50 tr · 100 tr`, mặc định thứ 3 (5.000); nhóm khác `1 · 5 · … · 100K` (HCF:10-24) | Tối thiểu **500**, bội **500**, trần **100.000.000** mỗi cửa mỗi người mỗi ván [lead chốt 27/12; câu 4] |

- Chín cửa **không loại trừ nhau**: một ván trả nhiều cửa cùng lúc (ví dụ ♠A ♣2 ♠6 trả đen, bích, nhép). Mỗi cửa là một cược riêng
  đứng một mình trước nhà cái.
- Một bộ 52, ba lá khác nhau, mọi thứ tự đều có ⇒ **22.100** tổ hợp (`Outcome.HandCount`), rút đều bằng RNG mật mã.
- Client **không tự tính tiền**: nó chỉ vẽ `rs.e` (cửa thắng) và `p.wm` (tiền về ví) server gửi (HHC:294-306; GBI:89-95).

## 2. Bảng trả (ảnh luật in trên bàn)

Hệ số in ngay trong atlas mặt bàn ATL [ĐỌC ảnh, vùng `Table/*` và chữ vàng quanh bàn]:

| Cửa | Chữ trên bàn | Hệ số | Số ván thắng / 22.100 | RTP đúng phân số |
|---|---|---|---|---|
| 0 Đỏ | `ĐỎ 1:2` (TH `แดง 1:2`, EN `PINK 1:2`) | **2,00** | 11.050 | **1** (100 %) |
| 1 Đen | `ĐEN 1:2` (TH `ดำ 1:2`, EN `BLACK 1:2`) | **2,00** | 11.050 | **1** (100 %) |
| 2 Sảnh | `SẢNH 1:28` (TH `เรียง`, EN `STRAIGHT 1:28`) | **28,00** | 768 | 5.376/5.525 ≈ 97,303 % |
| 3 Đôi | `ĐÔI 1:5.5` (EN `PAIR 1:5.5`) | **5,50** | 3.796 | 803/850 ≈ 94,471 % |
| 4 Thùng | `THÙNG 1:19` (TH `ดอก`, EN `FLUSH 1:19`) | **19,00** | 1.144 | 418/425 ≈ 98,353 % |
| 5–8 Bích/Nhép/Rô/Cơ | `1:1.68` dưới mỗi ký hiệu chất | **1,68** | 12.961 | 20.937/21.250 ≈ 98,527 % |

- **"1:X" gồm cả vốn** (lead chốt 27/12; câu 1): cược 1.000 ở cửa đen thắng thì **về ví 2.000**. Giống chữ "Nhận" của lịch sử
  cược và nhãn `p.wm` (HHD:177-178 `tB`/`tW`: tổng cược, tổng nhận).
- **Đỏ/đen RTP đúng 100 %**: ba lá luôn có ≥ 2 lá cùng màu, nên P(đen) = P(đỏ) = 1/2 chính xác, nhân 2,00 là 1. Đây là con số
  **của chính ảnh luật**, không phải đề xuất — nhà cái lời ở bảy cửa còn lại. Lead đã xác nhận giữ nguyên (câu 1).
- Tiền là số nguyên: hệ số lưu dạng phần trăm (`200`, `2800`, `550`, `1900`, `168`); trả = `cược × phần trăm / 100`. Cược là bội
  **500** ⇒ mọi hệ số chia hết (500 × 168 / 100 = 840), không đồng nào bốc hơi (CLAUDE.md quy tắc 8). Bài kiểm quét **mọi** bội của
  500 tới trần, với cả chín hệ số, khẳng định phần dư luôn 0.
- Trả lớn nhất (quy tắc 13), tính bằng số nguyên:
  - một cửa: 100.000.000 × 2.800 / 100 = **2.800.000.000** (`RoundRules.MostReturnedOnAnEntry`);
  - một người một ván: cùng lắm chín cửa, < 10^10;
  - cả bàn 10^6 người: < 3 × 10^16 — **vượt 2^53 − 1**, nhưng không ô dây nào mang tổng cả bàn của một cửa quá
    `tbU`/`v` (mục 6.3), mà trần một cửa × số người thật của sandbox (≤ 5) thì còn rất xa.
- Bài kiểm ghim RTP **đúng phân số** cho từng cửa và đếm số ván thắng; đột biến đổi một hệ số hay một luật phải đỏ
  (`backend/tests/Games.HacHong.Tests/PaytableTests.cs`, `OutcomeTests.cs`).

## 3. Socket và định tuyến

- Socket mini, JSON, như Tam Hoa ([`HOP-DONG-TAM-HOA.md`](HOP-DONG-TAM-HOA.md) §3). Lên: `["6","MiniGame","redBlackPlugin",{cmd,…}]`;
  zone `MiniGame`, plugin **`redBlackPlugin`** (HRH:13-15, 19-24). Xuống: `[5,{cmd,…}]`.
- Mọi khung xuống đi qua `MiniGameNode.onReceiveMessageMiniGame` rồi sự kiện `WS_RECIEVE_MINIGAME_MESSAGE`; HHC nghe sự kiện đó và
  lọc theo `cmd` (HHC:140-197).
- Định tuyến server: (zone `MiniGame`, plugin `redBlackPlugin`) → mã chuẩn **610**, không theo `cmd` đơn thuần (CLAUDE.md §8).
- Khung `[5,{cmd: 1, c: 3006, gId: 88}]` đưa client về sảnh — dùng khi game bị đóng bằng công tắc, như Bát Môn và Tam Hoa.

## 4. Vòng đời ván và nhịp

`gS` của `5000` (HHC:237-266; HCR:178-211): **1** chờ ván (chưa mở cược), **2** nhận cược, **3** kết quả.

`RMCHacHongConfig.isNewLogicTime` mặc định **true** (HCG:3-5), đổi được bằng khoá cấu hình xa `hacHongConfig`. Hợp đồng viết theo
`true` (nhánh `false` là mã cũ của nhà vận hành trước, ta không gửi khoá đó).

Nhịp [lead chốt 27/12; câu 3]. Mốc T là lúc gửi `5005`:

| Mốc | Server | Client |
|---|---|---|
| T | Mở ván, cam kết ba lá (mục 7); gửi `5005` | Mở cược ngay; người chia `GIRL_DealCards_noIdle` 3,0 s + `GIRL_BeginBet` 1,833 s (HDL:37-46; GIRL [ĐO]); thanh đếm chạy `tFB` = 15 s (HHC:284-288) |
| T + 12 s | **Đóng cược** (`tFB − tFD`): giao dịch đóng chốt bài, áp cần gạt (mục 8.3) | Thanh đếm còn ≤ `tFD` (3 s) ⇒ "Ngừng nhận cược" (`noMoreBet`, HHC:284-288, 560-564; HCB:87-95), thôi gửi cược |
| T + 15 s | **Quyết toán** một giao dịch; sau `COMMIT` gửi `5006` cho từng người | Lật bài: lá 1 ở 0,33 s, lá 2 ở 0,93 s, lá 3 ở 1,56 s (HCR:136-170); lá 3 xong ⇒ tô cửa thắng, bay phỉnh trả ≈ 2,5 s (GCC:183-246; GCO:7-8) |
| T + 27 s | Gửi `5022` (`ClearsBefore` = 3 s trước khi ván sau mở) | Người chia `GIRL_ClearCards_noIdle` 1,667 s, dọn bài (HDL:100-108; HCR:67-75) |
| T + 30 s | Ván kế: `5005` | |

- Ván dài **30 s**; `tFB` = 15.000, `tFD` = 3.000 (ms) — đúng mặc định của client (HHC:88-90), gửi trong `5000` (HHC:218-219).
- 🔴 **Ván nổ hũ dài 35 s**: pha kết quả được **20 s** thay vì 15 s, vì màn chúc mừng hũ dài. `ends_at` của ván được dời muộn
  thêm 5 s **ngay trong giao dịch đóng đã nổ** — chỗ duy nhất của lịch được phép đổi, và chỉ dời ra sau (trigger
  `trg_hachong_round_assert_transition`; `RoundSchedule.JackpotExtra`). Trước lúc đóng **không khung nào** mang `ends_at` của ván
  (`rmT` đếm tới lúc quyết toán, `5022` chỉ đi sau khi đóng) nên không ai bị đổi giờ dưới chân.
- Vì sao 15 / 20 [ĐO hoạt cảnh]:
  - `tc` = 0 (thường): lá 3 xong ở 1,89 s, phỉnh trả xong ≈ 4,4 s; người chia `GIRL_RevealCard` 2,4 s + `_end` 1,667 s = 4,07 s;
  - `tc` = 1 (lá cuối hồi hộp): lá 3 chạy 5,0 s ⇒ xong ở 6,56 s, phỉnh xong ≈ 9,1 s; người chia 7,333 + 1,667 = 9,0 s;
  - `tc` = 2 (nổ hũ): lá 3 xong ở 6,56 s, rồi màn chúc mừng 0,5 + 1,75 + 3 + 0,2 = 5,45 s (HHC:573-604), rồi phỉnh 2,5 s ⇒
    ≈ 14,5 s; người chia 7,333 + 1,667 + 3,667 = 12,67 s. **15 s không đủ, 20 s đủ.**
- `rs.tc` (`HH_END_GAME_TYPE`, HHC:27-31) chỉ đổi cách lật lá thứ ba, **không dính tiền**:
  **0** thường · **1** hai lá đầu cùng chất và còn một hạng làm nên sảnh đồng chất (`Outcome.IsDramaticThirdCard`) · **2** ván
  admin nổ hũ (mục 8.4). `tc` = 2 còn bật `showJackpotUIPanel(true)` và màn chúc mừng (HCR:127-129; HHC:573, 609-612).
- 🔴 `5005` tới sớm hơn thì cắt hoạt cảnh; `5022` tới trước khi lá 3 lật xong thì mất phần tô cửa thắng và phần trả phỉnh. Vì thế
  quãng `5006` → `5022` ≥ 12 s (thường) và ≥ 17 s (nổ hũ).
- **Quyết toán trước `5006`**, vì `5006` mang `p.wm` của chính người chơi: chỉ báo thắng sau `COMMIT` (CLAUDE.md quy tắc 19).
- Ván huỷ-hoàn (sự cố): khung lỗi "Phiên #… đã bị huỷ do sự cố máy chủ. Tiền cược đã được hoàn lại." cho người có cược, rồi `5022`,
  rồi `5005` của ván mới. Ván huỷ **không bao giờ** có `result` (CHECK `ck_hachong_round_result`).

## 5. Lệnh lên (`["6","MiniGame","redBlackPlugin",{…}]`)

| `cmd` | Thân | Gửi khi | Server |
|---|---|---|---|
| 5000 | `{}` | Vào scene, socket mini đăng nhập lại (HHC:478-480), trở lại tab sau > 5 s (di động) / > 10 s (HHC:460-470) (HRH:19-24) | Đăng ký nghe bàn; trả `5000` (mục 6.1) |
| 5001 | `{}` | Rời scene (`onDestroy`, HHC:620-622) (HRH:41-46) | Thôi gửi khung bàn. Không trả lời |
| 5002 | `{b, aid: 1, eid}` | Bấm một cửa: `b` = phỉnh đang chọn, **cộng thêm** vào cửa `eid`. **Không gửi `sid`** (HRH:25-33) | Cược vào ván đang mở lúc khung tới. Nhận ⇒ `5002` cho riêng người đó (mục 6.2); từ chối ⇒ khung lỗi (mục 6.9) |
| 5010 | `{b: [{eid, v}], sid, aid: 1, iRB: false}` | "Đặt lại" (cược ván trước) hoặc "x2" (cược ván này một lần nữa) (HHC:416-452; HRH:47-56) | Nhận hay từ chối **cả lệnh**. `sid` ≠ ván đang mở ⇒ từ chối "Đã hết thời gian đặt cược." Nhận ⇒ `5002`, cùng dạng |
| 5008 | `{mgs}` | Gửi chat (HCC:115-120; HRH:34-40) | Như chat socket mini của Tam Hoa (độ dài, nhịp, lọc chữ). Gửi lại `5008` cho mọi người đang nghe, kể cả người gửi: client không tự hiện dòng của mình (HCC:136-139) |
| 5011 | `{}` | Menu → lịch sử hũ (HRH:57-62) | Trả `5011` (mục 6.7) |
| 5016 | `{pS: 25, pI: <trang − 1>}` | Menu → danh sách người chơi; đổi trang gọi lại (HPL:55, 65; HRH:63-70) | Trả `5016` (mục 6.6) |

`aid`, `iRB`: đọc và bỏ qua. Client **không gửi** `5005`, `5006`, `5007`, `5020`, `5021`, `5022` [ĐO: `grep` các tên của HMS trên cả
`assets/`: chỉ HRH gửi, HHC nhận].

Mọi `5002`, `5010` đều có trả lời (nhận hoặc khung lỗi), không bao giờ im lặng.

## 6. Khung xuống (`[5,{cmd,…}]`)

Quy ước chung [ĐỊNH NGHĨA, theo client]:
- `uid` là **chuỗi** ở mọi khung: client so bằng `!==` với `userID` (GJR:55-57) và `==` trong chat (CHD:270).
- `bs` luôn là **mảng đủ chín cửa**, kể cả khi chưa ai cược: `if (t.bs || 0 != t.bs.length)` ném lỗi khi `bs` thiếu
  (GBI:66; GCC:316) — mục 12.
- Tiền là số nguyên; lá bài là số 0..51.

### 6.1 `5000` — ảnh chụp cho người vừa đăng ký (HHC:214-275)

| Ô | Khi | Nghĩa, dòng đọc |
|---|---|---|
| `sid` | luôn | Số ván (HHC:224; HCR:108, 184) |
| `gS` | luôn | 1 / 2 / 3 (mục 4) |
| `tFB`, `tFD` | luôn | 15000, 3000 (ms; HHC:218-219, 223) |
| `rmT` | luôn | `gS` 2: ms còn tới lúc **quyết toán** (hết `tFB`) — client chạy thanh đếm từ đó và tự ngừng cược khi còn ≤ `tFD` (HHC:253-259). `gS` 3: ms còn tới hết ván. `gS` 1: 0. 🔴 Ở `gS` 1 và 3 client **không đọc** `rmT` trong nhánh `isNewLogicTime` (HCR:199-211; HDL:71-82), nên nó chỉ để đầy đủ |
| `md5` | `gS` 2 | Hàm băm công bố của ván (mục 7) — client hiện nó với tiêu đề "SHA256" (HHC:252; HMD:37-81) |
| `rs` | `gS` 3 | `{e: [cửa thắng], t: <chuỗi kết quả>, d: [3 lá], tc}` — client đọc `rs.e`, `rs.t` (HHC:245-247) và `rs.d` (HCR:179) |
| `bs` | luôn (mảng 9) | `[{eid, b, v}]`: `b` của mình, `v` tổng cả bàn ở cửa đó (HHC:228-230 → `setLastBet`; GBI:65-78; GCC:384-410) |
| `ps` | luôn | Người ngồi ghế có cược: `[{uid, b: [{eid, v}]}]` (GCC:344-382); rỗng khi chưa ai cược |
| `tPs` | luôn | Người ngồi ghế: `[{uid, dn, m, a}]` (HHC:231-233; GJR:54-118). Client **bỏ chính mình**, xếp tăng dần theo `m`, lấy **6** người giàu nhất (6 ghế, mục 0) |
| `tTU` | luôn | Số người đang nghe bàn, **kể cả chính người vừa đăng ký** (đếm lúc trả lời, không lấy số đã công bố trước đó — vào bàn trống phải thấy 1, không phải 0); client hiện nguyên số (HHC:273, 529-532) |
| `tJpV` | luôn | Tiền hũ đang hiện (HHC:234, 312-331) |
| `cH` | luôn | Chat gần nhất: **mảng** `[{uid?, fu, mgs}]` (HHC:217; HCC:128-132; CHD:265-281). Thiếu thì lần chat sau ném lỗi (`historyChats.push`, HCC:136-139) |
| `htr` | luôn khi đã có ván quyết toán | Các ván gần nhất, **cũ trước**: `[{sid, d: [3 lá]}]` (HHC:267-272; HST:68-96). 🔴 `gS` 3 thì **bắt buộc không rỗng**: HCR:180 đọc thẳng `t.htr[t.htr.length − 1].d` |
| `p` | luôn | `{wm, jpV}` của mình: `wm` tổng về ví từ ván, `jpV` suất hũ (HHC:237-243); **0 / 0** ngoài pha kết quả. 🔴 Không có `m`: số dư của người chơi đi bằng `317` của socket bài (HHC:199-212), khung này không mang |

`tfS` **không gửi**: client đọc nó vào `timeForStart` rồi không dùng ở đâu cả [ĐO: `grep -rn timeForStart` trên `assets/` — chỉ hai dòng
của HHC, và hai của Tam Hoa].

Gửi **100** ván đã quyết toán gần nhất trong `htr` [ĐỊNH NGHĨA]: bảng soi cầu giữ 96 ô (HST:41) và sau mỗi `5006` client `push` rồi
`shift` (HST:76-83), nên độ dài mảng phải ≥ 96 ngay lúc đăng ký. Chưa có ván nào quyết toán: **không gửi** `htr` (HHC:267 đã chặn);
nhưng khi đó `gS` không thể là 3.

### 6.2 Tiền của chính mình: `5002` (chỉ gửi đúng người)

`{cmd: 5002, bs: [{eid, b, v}]}`, **đủ chín cửa**: `b` = tổng mình đã cược ở cửa đó trong ván (cộng dồn), `v` = tổng cả bàn ở cửa đó
(gồm mình, người ngồi ghế, khách ảo).
- Client dựng lại cược của mình từ các cửa có `b ≠ 0` (HHC:482-500): thiếu cửa ⇒ "Đặt lại" ván sau thiếu cửa đó.
- Phỉnh bay theo phần chênh `b − b cũ` (GCC:315-338); nhãn "của tôi" / "của người khác" lấy từ `b` và `v` (GBI:65-78).
- 🔴 `v` phải là tổng bàn **sau khi** cược này vào: client ghi thẳng vào nhãn, không cộng thêm.
- Trả lời của `5010` cũng mang `cmd: 5002` (HHC:173-177 chỉ xử một nhánh).

### 6.3 Nhịp cược của bàn: `5007` (gửi mọi người đang nghe)

`{cmd: 5007, bs: [{eid, v}], ps: [{uid, b: [{eid, v}]}], tPs?, tTU, tJpV}` (HHC:167-172):
- `bs` tổng bàn từng cửa; `ps` phỉnh của người ngồi ghế; `tPs` có thì client cập nhật ghế (HHC:168);
- `tJpV` cập nhật nhãn hũ, **chỉ khi chưa kết thúc ván** (HHC:170);
- `tTU` cập nhật số người (HHC:171).
- Nhịp [ĐỊNH NGHĨA]: mỗi 400 ms trong pha nhận cược, chỉ khi bàn có gì đổi.

### 6.4 Mở ván `5005` và kết quả `5006`

`5005` = `{cmd: 5005, sid, md5}` (HHC:143-157, 276-290): client đặt số ván, hiện hàm băm, chạy thanh đếm `tFB` từ đầu, xoá cược cũ.

`5006` = `{cmd: 5006, sid, rs: {d: [l1, l2, l3], e: [cửa thắng], t: <chuỗi kết quả>, tc}, p: {wm, jpV}, ps, tJpV, md5}`
(HHC:158-163, 291-311; HCR:103-170; GCC:305-311):

| Ô | Nghĩa | Dòng đọc |
|---|---|---|
| `rs.d` | Ba lá theo thứ tự chia | HCR:104-106, 114-132 |
| `rs.e` | Các cửa thắng, số `eid`, tăng dần, mỗi cửa một lần | HHC:294; HCR:109-113; GBI:89-95 |
| `rs.t` | Chuỗi kết quả — mở được hàm băm (mục 7) | HHC:295; HMD:37-81 |
| `rs.tc` | 0 / 1 / 2 (mục 4) | HCR:122-130; HDL:52-69 |
| `p.wm` | Tiền về ví từ ván **gồm vốn**, 0 khi không thắng gì | HHC:299-302 |
| `p.jpV` | Suất hũ của mình, **luôn gửi**, 0 khi không có (client đọc `void 0 != t.p.jpV`, nhận 0 bình thường) | HHC:303-305 |
| `ps` | Người ngồi ghế được trả: `[{uid, m, wm}]`, `m` = tiền sau khi trả | GCC:309; GPS:123-137 |
| `tJpV` | Quỹ hũ **sau** ván (đã cộng phần đóng góp, đã trừ phần nổ). Client **không đọc** ô này ở `5006` (nhánh `END_GAME` không gọi `updateJackpotMoney`, HHC:158-163): gửi để đối soát và để kiểm tra đầu–cuối; nhãn hũ đi lên bằng `5007` của ván sau | HHC:167-172 |
| `md5` | Hàm băm của chính ván này, gửi lại cùng kết quả để người chơi đối chiếu ngay trong khung. Client **không đọc** | — |

### 6.5 Chat `5008` (gửi mọi người đang nghe)

`{cmd: 5008, uid, fu, mgs}` (HHC:164-166; CHD:265-281): `uid` **chuỗi**, có ⇒ dòng người chơi (so với `userID`), không có ⇒ dòng hệ
thống. `fu` tên hiển thị. Tối đa 30 dòng giữ lại (CHD:20). Biểu tượng: `"<n>" + "Emojjiiin3"`, `n` ∈ 1..12 (CHD:8, 22, 203;
HCC:81-105). Client không tự hiện dòng của mình: chỉ vẽ khung tới (HCC:136-139).

### 6.6 Danh sách người chơi `5016` (chỉ gửi người hỏi)

`{cmd: 5016, tC, ps: [{dn, m, a}]}` (HPL:36-44; HPI:19-32): `tC` tổng người đang nghe (gồm mình), `ps` = trang `pI` cỡ `pS` = 25,
xếp theo `m` giảm dần [ĐỊNH NGHĨA]. Client hiện 9 dòng một trang nhưng xin 25 (HPL:17, 55) ⇒ **gửi đủ `pS` mục**, client tự cắt.
`a` = tên khung trong atlas avatar của client: `Avatar{n − 1}` cho avatar n ∈ 1..60, ngoài khoảng `Avatar0`. Khung không có ⇒ ảnh
trống, không lỗi (HPI:31).

### 6.7 Lịch sử hũ `5011` (chỉ gửi người hỏi)

`{cmd: 5011, jpl: [{sid, T, tJpV, rs: [3 lá], tW, us: [{u, jpV}], jpTpIds?}]}`, **mới trước**, tối đa 50 lần nổ [ĐỊNH NGHĨA]:
- `T` mili giây epoch (HLI:31 → HUT:33-36); `tJpV` tiền hũ đã nổ (HLI:34-37); `rs` ba lá của ván nổ (HLI:38-42);
- `tW` số người được chia (HLD:64, hiện nguyên chuỗi); `us` các suất, client hiện tối đa 10 dòng theo đúng thứ tự gửi
  (HLD:64-77) ⇒ **gửi theo `jpV` giảm dần**: `u` tên hiển thị, `jpV` suất;
- `jpTpIds` các cửa được tô trong bảng chi tiết (HLD:78-108): **có gửi** — các cửa ván đó trả. Client tự tính được từ `rs` bằng đúng
  luật mục 1 khi thiếu (HLD:109-140), nhưng gửi thì bảng không phụ thuộc vào bản dịch ngược của luật trong client.
- 9 lần nổ một trang, client tự phân trang trên cả mảng (HLH:18, 81-88).
- `jpl` **luôn có**, rỗng được (HLH:51-53 đọc `t.jpl` rồi `showData`; mảng rỗng ⇒ 0 trang, không lỗi).

### 6.8 Chờ ván `5022` (gửi mọi người đang nghe)

`{cmd: 5022}` (HHC:194-196 → `EVENT_WAITING_TO_START_GAME`; HDL:100-108 dọn bài). Gửi `ClearsBefore` = 3 s trước khi ván sau mở.

### 6.9 Khung lỗi `[5,{cmd: 1, mgs}]`

Quy tắc chung của socket mini: **không gửi `c`** ([`HOP-DONG-TREN-DUOI.md`](HOP-DONG-TREN-DUOI.md) §3.6). Chữ: bộ chữ E8 của họ
(`backend/src/Platform.GameHost/Games/HacHong/HacHongMessages.cs`):

| Tình huống | Chữ |
|---|---|
| Ngoài pha nhận cược; `5010` có `sid` cũ | "Đã hết thời gian đặt cược." |
| Thiếu tiền | "Số dư không đủ." |
| Dưới mức / không bội 500 | "Mức cược tối thiểu là 500." |
| Quá trần một cửa | "Mức cược tối đa mỗi cửa là 100.000.000." |
| Phiên đăng nhập hết | "Phiên đăng nhập đã hết hạn. Vui lòng đăng nhập lại." |
| Quá nhịp / hệ thống bận | "Thao tác quá nhanh, vui lòng thử lại." / "Hệ thống đang bận, vui lòng thử lại." |
| `eid`, số tiền sai dạng | "Cược không hợp lệ" |
| Chat quá nhịp | "Bạn đang chat quá nhanh" (`HacHongCommands.cs`, `HacHongChat.TooFast`) |
| Ván huỷ-hoàn | "Phiên #`sid` đã bị huỷ do sự cố máy chủ. Tiền cược đã được hoàn lại." |

### 6.10 `5020` và `5021`

- `5020` (`TOP_PLAYERS`): `{cmd: 5020, tPs, tTU}` — client cập nhật ghế và số người (HHC:190-193). **Có dùng**: gửi khi tập người
  ngồi ghế đổi ngoài pha cược (giữa hai ván), nơi `5007` không chạy.
- `5021` (`KICK_USER`): client hiện CSV `KickUser` rồi về sảnh (HHC:186-189). **Không bao giờ gửi** [ĐỊNH NGHĨA; câu 7 của khuôn
  Bát Môn].

## 7. Chuỗi cam kết và không lộ

Client gọi chuỗi băm là **SHA256** (CSV:6 "Copy chuỗi SHA256 thành công!") nhưng với tiếng Việt nó **thay chữ SHA256 bằng MD5** khi
hiện popup (HMD:89-95) — chỉ là nhãn. Ô dây vẫn tên `md5`, không đổi một ký tự. Client **không tự băm, không tách chuỗi**: chỉ hiện
`hMaxchar`/`bMaxchar` ký tự đầu rồi "…" và chép cả chuỗi (HMD:58-75, 88-98).

[Theo tiền lệ Tài Xỉu MD5 §5 và Tam Hoa §7]:
- Chuỗi kết quả `rs.t` = `#<sid>{<l1>,<l2>,<l3>}<key>`, ví dụ `#1201{0,5,20}aZ09…`; `key` 32 ký tự `0-9A-Za-z`, RNG mật mã lúc mở.
- `md5` = **SHA-256**(`rs.t` của ba lá **đã rút lúc mở**), 64 hex chữ thường. Công bố ở `5005` và ảnh chụp `gS` 2.
- Lúc mở ván: rút ba lá, sinh `key`, ghi `md5` cùng giao dịch mở. DB giữ
  `CHECK md5 = encode(sha256(convert_to('#' || counter || '{' || drawn[1] || ',' || drawn[2] || ',' || drawn[3] || '}' || result_key, 'UTF8')), 'hex')`:
  cam kết luôn khớp chính nó, và ba lá rút cùng khoá không bao giờ đổi (trigger).
- 🔴 **Ván bị lái mang dấu của cần gạt** (`result_source` 2 set kết quả · 3 auto thua · 4 nổ hũ), và DB bắt
  `result_source = 1 ⇒ result = drawn`: một ván "của lượt rút" luôn hiện đúng lượt rút. Ván bị lái thì `rs.t` của nó **không** băm
  ra `md5` — đúng như hệ cũ, người chơi kiểm được là ván đã bị can thiệp. Đối soát chỉ kiểm cam kết của các ván `result_source = 1`.
- 🔴 **Không lộ**: ba lá rút lúc mở và `result_key` **không ra dây** trước khi ván được quyết toán. Mọi `SELECT` của bộ lưu ván chỉ
  trả `reveal` từ trạng thái 3 trở đi (`HacHongRoundStore.RoundColumns`); `5000` ở `gS` 1, 2 chỉ có `md5`; `5007` không có gì về bài;
  `htr` chỉ chứa ván đã quyết toán; `5011` chỉ chứa pop của ván đã quyết toán (pop được ghi lúc **đóng**, sớm hơn `5006`).
- Bài kiểm: ghi mọi khung xuống của một ván, khẳng định không khung nào trước `5006` mang `rs`; đọc `ReadRoundAsync` ở trạng thái
  1 và 2 phải trả `Reveal = null`
  (`backend/tests/Platform.Ledger.Tests/HacHong/HacHongRoundStoreTests.cs` — `No_read_hands_over_a_rounds_cards_or_key_before_it_is_settled`).

## 8. Tiền và hũ

### 8.1 Bảng trả (gồm vốn) [ảnh luật]
Mục 2. Một cược đứng một mình trước nhà cái; không cắt phế; một ván trả nhiều cửa cùng lúc.

### 8.2 Đường tiền (họ mới `HacHong`, CLAUDE.md §3)

- Loại tham chiếu sổ cái **`HacHongRound` = 50**, loại tài khoản **`HacHongRoundEscrow` = 82** (lead cấp 27/12; câu 5).
- Cược: một giao dịch sổ cái cho **cả lệnh** — ví người chơi → ký quỹ của ván; khoá chống trùng là **id yêu cầu** mà host gán cho
  khung khi nó tới. Gửi lại dưới **cùng** id là `AlreadyTaken`, không nhân đôi; cùng id với nội dung khác ⇒ `IdempotencyConflictException`.
- Quyết toán: **một** giao dịch — ký quỹ → ví người thắng theo bảng trả, phần còn lại → `HouseCapital`, phần thiếu lấy từ
  `HouseCapital`. Sau giao dịch ký quỹ của ván bằng 0. Trước khi trả, bộ lưu đối chiếu **ba bản ghi của cùng một tập cược** (cược,
  vị thế người chơi, ký quỹ); lệch ⇒ `HacHongEscrowMismatchException`, **không đồng nào di chuyển** (quy tắc 16).
- Huỷ-hoàn: một giao dịch hoàn đủ cho mọi người có cược; ván sang trạng thái 4, **không có** `result`.
- Chuyển trạng thái bằng cập nhật có điều kiện + đếm số dòng, trong cùng giao dịch với tiền (quy tắc 18); trigger khẳng định đường
  đi 1 → 2 → 3 hoặc 1 → 5 → 4 và không gì khác.
- Đối soát: chín phép kiểm đăng ký trong `ReconciliationCatalog` (`LedgerReconciler.HacHong.cs`) — ký quỹ của ván đã xong phải 0,
  tổng cược bằng tổng ký quỹ, tổng trả bằng bảng trả áp lên bài đã hiện, cam kết của mọi ván `result_source = 1`, v.v.

### 8.3 Cần gạt của admin ([`../../THIET-KE-ADMIN-CAN-THIEP.md`](../../THIET-KE-ADMIN-CAN-THIEP.md) §3)

Áp **trong giao dịch đóng**, theo thứ tự, chỉ khi đăng ký công khai đang đóng (sandbox):
1. **Set kết quả** (`game.hachong_result_override`): ba lá admin chọn; `result_source = 2`; bản ghi đánh dấu đã dùng, một lần.
2. **Nổ hũ** (mục 8.4): `result_source = 4`.
3. **Auto thua** (`game.result_control`, chung với các game khác): chỉ khi ván có cược; rút đều trong các bàn tay mà nhà cái giữ
   lại nhiều nhất trên đúng tập cược của ván (`AutoLose.Worst`); `result_source = 3`.
4. Không cần gạt nào ⇒ ba lá đã rút lúc mở; `result_source = 1`.

Set kết quả **đi trước** nổ hũ: ask hũ của ván đó bị huỷ kèm lý do (`JackpotStore.Reasons.ForcedAtAsk`).

Trang chỉnh cầu (`HacHong.tsx`, gói 3): bảng ván đọc qua `game.hachong_admin_table` (V922) — ván đang chạy, tiền thật từng cửa
kèm số trả nếu cửa đó về, khách ảo của bàn (V975), người cược thật, 100 ván đã quyết toán, set đang chờ, quỹ hũ. Đặt ba lá bằng
`POST /api/admin/games/610/hachong-result` (Superadmin + CSRF), xem trước bằng `GET …/hachong-preview?cards=a,b,c` — cả hai tính
bằng chính luật game (`HacHongResultAdmin` gọi `RoundRules.Settle`), không có bản sao luật nào trong SQL. Auto thua vẫn chỉ ở
trang Auto thua (`AutoLose.tsx`, 610 trong danh sách game).

🔴 **Sảnh đồng chất đặt tay vẫn không nổ**: `result_source` = 2, không ghi `game.jackpot_pop`, quỹ không đụng tới — trang nói
đúng câu đó cạnh ba lá đã chọn (`HacHongAdminTests`).

### 8.4 Hũ ([`../../THIET-KE-HU.md`](../../THIET-KE-HU.md), Mô hình A bản 2)

- Quỹ ảo ngoài sổ: gieo **50.000.000**, góp **100 phần vạn** (1 %) mỗi ván, không trần — bằng Bát Môn (V750), game mini anh em của
  cùng client. Ô sảnh của `vgmn_88` không mang `jackPotDefault` riêng, chỉ chỗ giữ `"0,000,000"` (mục 11).
- 🔴 **Không bao giờ tự nổ**: chỉ admin bấm. Mẫu nổ là **sảnh đồng chất của chất admin chọn** (lead chốt 27/12; câu 2) ⇒ chỉ nổ
  được ở **cửa chất**: 5 bích, 6 nhép, 7 rô, 8 cơ. Hỏi ở năm cửa kia bị từ chối kèm lý do (`HacHongJackpotAsker`): một sảnh đồng
  chất trả đỏ-hoặc-đen, sảnh, thùng và một chất cùng lúc, quỹ sẽ chia cho một cửa mà ván không chỉ ra.
- 🔴 **Chiều ngược lại không đúng và không được đúng**: 48 trong 22.100 bàn tay là sảnh đồng chất, nên một lượt rút công bằng vẫn
  có thể ra sảnh đồng chất — khi đó nó **trả các cửa của nó và không nổ gì** (`result_source` vẫn 1, `rs.tc` = 1 nếu hai lá đầu
  cùng chất). Trigger chỉ bắt chiều "đã nổ ⇒ phải là sảnh đồng chất của đúng chất đã hỏi".
- Chia theo cược ở cửa nổ, trả từ `HouseCapital` bằng một giao dịch `JackpotPop` (RK 24) **trước** giao dịch quyết toán; quỹ về
  lại mức gieo. `p.jpV` của `5006` là suất của chính người chơi.
- Ván nổ dài thêm 5 s (mục 4) và đi ra client với `rs.tc` = 2.
- Lệnh nổ của trang quản trị đi qua `game.admin_ask_hachong_jackpot(game, gate, by, note)` (V922, chủ `jackpot_asker`): chỉ nhận
  cửa 5..8, từ chối `gate` ở mọi cửa khác và khi không truyền cửa; `no_pool` · `closed` (không có ván đang nhận cược, còn hơn 1 s
  trước khi khoá) · `forced` (có set kết quả đang chờ) · `standing` (ván đã có lệnh); ván được giữ `FOR SHARE` nên một lượt đóng
  đang chạy phải chờ lệnh, và ngược lại. Trang chỉ hiện **bốn nút chất**; `JackpotPopAdmin` từ chối trước khi vào SQL nếu công
  tắc hũ của 610 đang tắt.

### 8.5 Bàn ảo: khách ảo, ghế và chat ([`../../THIET-KE-QUAN-LY-BOT.md`](../../THIET-KE-QUAN-LY-BOT.md) §16)

- **Công tắc**: `HacHong:Bots:Enabled` (compose master, §16.2) bật bàn ảo. `HacHong:Bots:ChatEnabled` chỉ dùng khi **không có**
  cài đặt bot (cấu hình của test); có cài đặt thì `chat_on` và `chat_per_hour` của hàng 610 nói thay. Tắt công tắc thì bàn chỉ
  còn người thật, không một con số nào dưới đây đổi khác.
- **Hàng khách lấy từ cài đặt bot** (`game.bot_game_settings`, hàng 610 do **V921** thêm — một bản mới chép nguyên bản đang
  hiệu lực lúc chạy, **không game nào bị nhường chỗ**): ghế 0 chỗ / 10 phút, khách đứng **600** chỗ / 15 phút, `day_permille`
  theo giờ (chép của Bát Môn), `racers` 20, chat bật **600** câu/giờ, bảng vinh danh bật (100.000.000–500.000.000).
  Chỗ tên: `600 × 20 / 15 = 800` trên 24.750 ⇒ **0,0323**; tổng đang dùng 0,349 + 0,0323 còn dưới trần 0,5 mà mọi host kiểm
  lúc nhận bản cài đặt. 610 cũng vào `CrowdDay.SeedPeak` (100).
- 🔴 **Khách ảo không bao giờ chạm tiền**: không hàng `game.hachong_round_player`, không bút toán, không tài khoản, không ví.
  Họ là **tên** của đám đông (`identity.player.kind = 3`), chia cho các game bằng `CrowdNames` — một tên chỉ ở một chỗ một lúc.
- Họ hiện ở: `tTU` (người nghe thật + khách), tổng mỗi cửa của `5000`/`5007` (`tbU`, `v`), sáu ghế `tPs` (sáu người giàu nhất
  trong người thật **và** khách), danh sách người chơi `5016`, và chat `5008`.
- **Quỹ hũ lớn theo tiền họ đặt**: `HacHongVirtualTable.ShownToTheClose` đưa số đã hiện lúc chốt vào `CloseAsync`, nên quỹ chạy
  cả khi chưa người thật nào cược — vẫn đúng Mô hình A bản 2, quỹ ảo ngoài sổ, không một bút toán nào.
- **Chat như người gõ thật** (`HacHongChatComposer`, `HacHongGuestChatter`): một phần tư số tên là người hay nói; câu đi theo pha
  của ván (đang cược, đang chia, đang lật, đã lật), theo cầu (cửa nóng, cửa nguội), theo kết quả của chính người nói và theo hũ;
  mỗi người một giọng (viết tắt, bỏ dấu, kéo dài chữ), giờ trong ngày đổi lời chào. **Không** dùng câu nhanh có sẵn của client.
  Câu cũ còn nguyên khi vào lại bàn (`cH`).
- 🔴 **Một hàng mới của cài đặt bot chỉ "đầy" sau chừng hai mươi phút**: một tên được xử theo bản cài đặt đang hiệu lực **lúc
  phiên 20 phút của chính nó bắt đầu** (`CrowdNames`), mà bản mới của V921 còn giữ 90 giây nữa mới hiệu lực. Sau khi triển khai,
  bàn đầy dần trong hai mươi phút — không phải lỗi, và e2e `hachong-flow` chờ đúng khoảng đó.

## 9. Số dư

- Nhãn tiền của chính mình cập nhật bằng `317` (`REFRESH_MONEY`) của họ, nhưng client **chỉ nhận** khi `isCanGetREFRESH_MONEY`
  (HHC:199-212): bật lúc `5005`, tắt lúc `5006` và lúc tự ngừng cược (HHC:153, 161, 560-564).
- `317` của quyết toán có thể tới **trước** `5006` (đi qua outbox) — không lộ gì, vì nhãn đã thôi chạy từ lúc ngừng cược, và số dư
  không nói cửa nào thắng.
- `p.wm` của `5006` và `m`/`wm` của `ps` là **tiền sau khi trả** (GPS:123-137).

## 10. REST và cấu hình

| Việc | Đường | Dòng đọc |
|---|---|---|
| Lịch sử cược | `GET <bet_history_url>/?from=<(trang−1)×9>&size=9&game_id=vgmn_88`, có token | HPM:51-56; SLC:57-72, 22 |
| Bảng xếp hạng | `GET <urlRanking>top/vgmn_88/daily/win`, 20 dòng `{fullname, total}` | HBX:25-44; HXI:22-47 |
| Luật | `PopupFAQRemote.setGameID("hacHong")` — nội dung tải từ xa, client không mang chữ luật | HPM:45-50 |

Ảnh luật (nút "?"): hai trang ngang `hachong-rules-landscape` (1040×532: cách chơi, tiền nhận về, kiểm tra kết quả) và
`hachong-hu-landscape` (1040×520: hũ, khi nào nổ, ai được chia), vẽ từ `tools/faq-images/hachong.json` bằng
`tools/faq-images/render.mjs`, phục vụ ở `popupFAQRemoteConfig` dưới khoá `hacHong` (`SimmsJsonRest.Faq.cs`). Hắc Hồng mở prefab
của chính nó nên `path`/`pathPortrait` của mục này không ai đọc; không có ảnh dọc (`setGameID` không nói hướng ⇒ `fetchImg` lấy
`URLs`). Số trong ảnh ghim vào mã bằng `HacHongRulesImageTests`; khoá ảnh bằng `FaqImagesTests`.

Lịch sử cược trả mỗi dòng `{created_time_ts, game_stake, game_winlost, game_ticket_status, game_your_bet}` (HHI:31-89):
- `game_your_bet` là **chuỗi JSON**: `{sid, md5, rs: {t, d: [3 lá]}, bs: [{eid, b, wm}], tB, tW, jpV?}` (HHD:112-184).
  `bs` chỉ các cửa người đó có cược; `b` cược, `wm` nhận về cửa đó; `tB` tổng cược, `tW` tổng nhận; `jpV` **chỉ có khi > 0**
  (HHD:179-182 dùng `hasOwnProperty`).
- `game_ticket_status`: `"Win"`/`"Lose"` ván đã quyết toán · `"Cancel"` hay `"REFUND"` ván huỷ-hoàn — khi đó client **ẩn nút chi
  tiết** (HHI:78-88), nên dòng huỷ không cần `rs`; `"Running"` không dùng (ta chỉ ghi dòng sau khi ván xong).
- `game_winlost` là **lãi/lỗ** (nhận − cược), âm được; `game_stake` là tổng cược.

Ô "cược của bạn" ở lịch sử **mọi game**: `vgmn_88` không nằm trong `allowShowGameYourBet` (`T607/RMCGameYourBetOK.ts`) ⇒ ô hiện
"-", như 601 và 602. Tên hiện của game lấy từ server (`[610] = ("vgmn_88", "Hắc Hồng")` trong `SimmsJsonRest.AllGamesHistory.cs`):
`GamePlayManager.gameNameConvert` của hai client **không có** khoá cho `vgmn_88` [ĐO].

Cấu hình: `Games__610__…` cho lịch; `Jackpot__Games__610__Enabled` bật quỹ (vào production tắt, lead **bật** ở cả hai
cổng 27/12/2026); công tắc game 610 do lead mở (27/12/2026).

## 11. Ô sảnh và bảng hũ sảnh

- Ô sảnh đã có sẵn ở **cả hai cổng** (gói client X, 26/12): Go88 `lobbyInfo/54`, Hitclub `lobbyInfo/56` —
  `{"id": "vgmn_88", "icon": "hachong", "sceneName": "HacHong", "jackPotType": "SingleMini", "jackPotDefault": ["0,000,000"]}`
  [ĐỌC `Platform.Api/Dialects/SimmsJson/Lobby/{go88,hitclub}.capturedLobby.json`].
- **Số hũ trên ô sảnh đi bằng khung `10000` của sảnh** (`docs/cong/go88/THIET-KE-SOCKET-MINI.md` §4 bước 6), như Bát Môn:
  một dòng `{gid: 88, b: 0, aid: 1, J}` khi cổng phục vụ game **và** hũ đang chạy (`Jackpot:Games:610:Enabled`) **và** game đang mở —
  `J` là quỹ như bàn đã kể (`IHacHongRoundStore.ReadLobbyPoolAsync`: còn giữ số đã nổ tới khi ván được trả, không bao giờ là hạt giống
  giữa lúc chốt và `5006`). Không có `lRs`: ô này không có cầu [`Platform.GameHost/Games/Slots/LobbyJackpotRows.cs`].
- **Nhãn của ô phải được khai trong `jackpotConfig`**: client chỉ vẽ ô nào có mặt trong `jackpots`
  (`LobbyViewController.ts:1097-1150` tra `mapSingleJackPotLobby.get(id + indexKey)`), mà bảng mặc định của client **không có**
  `vgmn_88` (`T588/JackpotConfigManager.ts:6-163`: 35 game, 29 nhãn) [ĐO]. Nên hồ sơ của ta thêm một dòng, đúng như đã thêm cho Bát Môn:
  `"vgmn_88": {"jackpotKeys": [], "indexKey": "0"}` — `indexKey` `"0"` vì ô là `SingleMini` một vị trí `jackPot`
  [`Platform.Api/Dialects/SimmsJson/Lobby/jackpotConfig.json`]. `gameIdMapping` đã có sẵn `"vgmn_88": 88` trong bảng của client.
- Thư/tin tự động của sảnh đọc tên theo **mã chuẩn**: `JackpotCodes` có `[610] = "Hắc Hồng"`.
- Hitclub còn có `vgmn_88` trong `configJackpotsNode/mucCuocJackpots` (`gameIdJackpot: "88"`, `gameName: "Hắc Hồng"`,
  `gameIcon: "icon_Hachong"`) ở cả ba nhóm mức cược; Go88 **không có** [ĐO]. Chỉ là bảng mức cược của sảnh Hitclub, không chạm dây.

## 12. Lỗi sẵn của client

| Lỗi | Hậu quả | Server tránh thế nào |
|---|---|---|
| `if (t.bs || 0 != t.bs.length)` (GBI:66; GCC:316) — `||` đáng ra là `&&` | `bs` thiếu ⇒ TypeError ở `t.bs.length` | **Luôn** gửi `bs` đủ chín cửa ở `5000`, `5002`, `5007` |
| HCR:180 đọc `t.htr[t.htr.length − 1].d` không kiểm rỗng | `gS` 3 mà `htr` rỗng ⇒ TypeError, màn kết quả hỏng | `gS` 3 **luôn** kèm `htr` không rỗng (ván vừa quyết toán đã ở trong đó) |
| HST:72 đọc `this.history[this.history.length − 1].sid` | `htr` rỗng ⇒ TypeError | HHC:267 đã chặn (`t.htr.length > 0`); ta vẫn không gửi `htr` rỗng |
| HCC:136-139 `historyChats.push` | `cH` thiếu ⇒ lần chat sau ném lỗi | **Luôn** gửi `cH` (mảng rỗng được) |
| HLH:51-53 đọc `t.jpl` | Thiếu `jpl` ⇒ TypeError | **Luôn** gửi `jpl` (mảng rỗng được) |
| HHC:529-532 `if (t) {…}` cho `tTU` | `tTU` = 0 không cập nhật nhãn | Không quan trọng: `tTU` ≥ 1 khi có người nghe |

**Hai lỗi của client phải vá (đo 27/12 trên build `go88-1712` commit `cea147504`, Hitclub `7800956ec` — một bản TRƯỚC bản cổng đang phục vụ;
pha `hachong-flow`)** — server không tránh được, đã ghi cho gói client:

🔴 Bản build nằm trong `C:\Hitclubgo88\Client\<cổng>\build\web-mobile` là bản **14/12** (`b29a73f31`), chậm hai lần phát hành so với
cái cổng đang phục vụ (`C:\Hitclubgo88\Client\_build\go88-2612`, `…\hitclub-2612`, phát hành 26/12 — mục "ĐÃ PHÁT HÀNH" của
`VA-CLIENT.md` từng cổng). Đo trên bản cũ ra **lỗi đã vá rồi**: lượt chạy 27/12 trên bản 14/12 thấy nhãn hũ sảnh đứng ở `0` (lỗi
`JackpotsNode.onUpdateJackPotMini`, đã vá ở `7aa7b1547`) và popup "?" ném `TypeError: i.getContent is not a function` (đã vá ở
`064cb30a2`, vá FAQ-1); trên bản đang phát hành cả hai **chạy đúng** — nhãn hũ hiện `50.000.150`, popup "?" lấy đủ hai trang. Chạy e2e
thì trỏ `E2E_CLIENT_ROOT` vào bản đang phát hành.

| Lỗi | Hậu quả người chơi thấy | Trạng thái |
|---|---|---|
| `HHDragonTail.showPopUp` đọc `t[t.length]` không kiểm khi `startIndex` = 0 (`subgames/hachong/scripts/T122/HHDragonTail.ts:286`) | Lịch sử chỉ có **một** ván ⇒ `TypeError: Cannot read properties of undefined (reading 'd')` ⇒ `HHStatistic.onUpdateLastRoundHandle` chết trước khi vẽ ⇒ bảng cầu trống | **Đã vá ở nguồn 27/12 (HH1, gói Z), chưa build**; còn trên bản đang phát hành. Bàn đã chạy từ hai ván thì không gặp |
| Nhãn tiền trên bàn không vẽ lại sau khi trả thưởng: `HHController.onReceiveMessage` chỉ vẽ khi `isCanGetREFRESH_MONEY` (go88 `T120/HHController.ts:199-212`, hitclub cùng dòng), mà client tắt cờ đó ở `END_GAME` (`:161`, `:563`); sau khi trả thưởng nhãn chỉ được vẽ lại qua `coinMovePayoutToMineDone` (`:332-344`) → `GamePlayManager.refreshMoneyUI` (go88 `T606/GamePlayManager.ts:1001-1006`, hitclub `T606/:934-939`), hàm **phát lại khung 317 đã lưu** (go88 `T642/WSCardGameHandle.ts:364`, hitclub `T643/:363`) | Server trả đúng: `5006` mang `wm` = tiền nhận về và card socket đẩy 317 với số dư mới, client **mang** số dư mới (`GamePlayManager.gold`) — nhưng nhãn trên bàn còn đứng ở số trước khi trả cho tới ván sau (đo 27/12 trên bản đang phát hành, bước 5b của `hachong-flow`: đặt 3 × 500 Đỏ/Đen/bích, `wm` = 1.840, sổ cái 5.000.340, `carried` 5.000.340, nhãn `gold` vẫn 4.998.500) | **Đã vá ở nguồn 27/12, chưa build**: cùng một lỗi với dòng trên (HH1). Bảng cầu ném lỗi trước khi client báo trả chip, nên `coinMovePayoutToMineDone` không chạy. Bàn đã có hai ván thì nhãn cộng đúng, `317` tới trước hay sau `5006` cũng vậy; server không thiếu khung nào |

Nếu phát sinh thêm, ghi mục "Chờ gói" trong báo cáo cho lead (chat 04 vá).

## 13. Không có bản Sunwin

Client Sunwin không có `vgmn_88`, không có bundle `hachong`, không có `redBlackPlugin` [ĐO 27/12]. Hắc Hồng chỉ chạy ở dòng
Hitclub + Go88; không có phần dùng chung nào với repo `Sunwin` (CLAUDE.md §9).

## 14. Hitclub khác gì

- Đường import: `T639`→`T640`, `T641`→`T642`, `T642`→`T643` (mục 0). Không chạm dây.
- `MessageCardGameHandler` ở `T643/` thay vì `T642/`, cùng giá trị (`GAME.HAC_HONG = 88`, `GAMEID.HAC_HONG = "vgmn_88"`).
- Ô sảnh ở `lobbyInfo/56` thay vì `/54`; `jackPot` lệch toạ độ vài điểm ảnh.
- Hitclub có `vgmn_88` trong bảng mức cược của sảnh, Go88 không (mục 11).
- **Nghiệp vụ không rẽ nhánh theo cổng** (CLAUDE.md §9): mọi khác biệt trên là cấu hình, không phải `if (portal == …)`.

## 15. Việc phải làm

Gói 1 (dây chạy được) — **đã làm**:
- luật thuần `Games.HacHong` (bài, chín cửa, bảng trả, cam kết, lịch, auto thua) + 86 bài kiểm RTP/luật;
- V920: bảng ván, cược, vị thế, set kết quả, loại tài khoản 82, lease, công tắc (đóng), quỹ hũ; EF `20261228120000_HacHong`;
- bộ lưu ván, kho lịch sử, bộ hỏi hũ, chín phép đối soát, `Platform.Protocol/HacHong`;
- host: driver, người kể, bảy lệnh zone, ghế bàn, `AddHacHong`; REST: lịch sử cược, bảng xếp hạng, lịch sử mọi game;
- 8 bài kiểm tiền trên PostgreSQL thật (`HacHongRoundStoreTests`) + một phép đột biến;
- dòng hũ của ô sảnh (mục 11): `SimmsJsonLobbyJackpotRows` + `vgmn_88` trong `jackpotConfig`;
- một lượt đi thật trên client thật: `e2e/genb-hachong-wire.mjs`, pha `hachong-wire` của `e2e/genb-local.mjs`.

Gói 2 (bàn ảo) — **đã làm**:
- `HacHongCrowd` + `HacHongCrowdRoster` (tên đám đông của 610), `HacHongVirtualTable` (kế hoạch cược mỗi ván, ví ảo, ghế),
  `HacHongVirtualTableFigures` (trộn người thật với khách cho `tTU`, tổng mỗi cửa, sáu ghế, danh sách người chơi);
- `HacHongChatComposer` + `HacHongGuestChatter`: chat kiểu gõ tay theo pha ván, theo cầu, theo kết quả và theo hũ;
- **V921** `20261228121000_HacHongBotSettings`: bản cài đặt bot mới có hàng 610, chép nguyên bản đang hiệu lực; 610 vào
  `CrowdDay.SeedPeak`; `HacHongBotSettingsMigrationTests` trên PostgreSQL thật;
- quỹ hũ lớn theo tiền khách ảo đặt (`ShownToTheClose` → `IHacHongRoundStore.CloseAsync`);
- một lượt đi thật trên **màn hình** client thật: `e2e/genb-hachong-flow.mjs`, pha `hachong-flow`.

Gói 3 (trang admin + ảnh luật) — **đã làm**:
- **V922** `20261228122000_HacHongAdmin`: `game.hachong_admin_table` (chủ `admin_board_reader`, quyền đọc theo từng cột — không
  có `drawn`, `result_key`, `md5`) và `game.admin_ask_hachong_jackpot` (chủ `jackpot_asker`, chỉ cửa chất);
- `HacHongResultAdmin` + `AdminHacHongEndpoints` (bảng ván, xem trước ba lá, đặt và xoá set kết quả, sau cổng sandbox và có
  nhật ký `audit.event`), 610 trong `JackpotPopAdmin`;
- `HacHong.tsx` + `hachong.css` + 610 trong `AutoLose.tsx`, `gameNames.ts`, `gamePages.tsx`, `api.ts`; hai danh sách đông cứng
  của host quản trị vẽ lại;
- ảnh luật nút "?": `tools/faq-images/hachong.json` → hai ảnh + khoá, khoá `hacHong` trong `SimmsJsonRest.Faq.cs` (mục 10);
- 7 bài `HacHongAdminTests` trên PostgreSQL thật (bảng không lộ cam kết, tiền từng cửa, set/xoá có nhật ký, lệnh nổ chỉ cửa
  chất, quyền của ba vai) + một phép đột biến (cấp `drawn` cho `admin_board_reader` ⇒ đỏ), 3 bài `HacHongRulesImageTests`;
- một lượt `hachong-flow` trên build `go88-1712`, `hitclub-1712` (một bản trước bản đang phát hành), xanh ở **cả hai cổng** 27/12:
  nút "?" lấy hai ảnh của cổng (200/200), popup vẽ cả hai trang; ván của mình đặt ba cửa Đỏ/Đen/bích nên lượt nào cũng có trả
  thưởng để đo (ba lá luôn có hai lá cùng màu ⇒ một trong Đỏ/Đen trả 2,00).

## 16. Câu hỏi cho lead

| # | Câu | Trả lời (lead, 2026-12-27) |
|---|---|---|
| 1 | Hệ số đỏ/đen 2,00 cho RTP đúng 100 % — giữ theo ảnh luật hay hạ? | **Giữ 2,00** theo ảnh luật; "1:X" gồm cả vốn |
| 2 | Hũ nổ theo mẫu nào? Sảnh đồng chất tự nhiên có nổ không? | Sảnh đồng chất của **chất admin chọn**; cửa nổ = cửa chất đó. Sảnh đồng chất tự nhiên **không** nổ |
| 3 | Nhịp ván? | 15 s cược · 15 s kết quả · **20 s** khi nổ hũ · `5022` 3 s trước ván sau |
| 4 | Mức cược? | Tối thiểu 500, bội 500, trần 100.000.000 mỗi cửa |
| 5 | Số cấp phát? | AK 82, RK 50, V920–V929, dải mốc EF `[20261228120000, 20261228130000)` |
| 6 | Chia gói? | Ba gói như đề xuất; gửi gói 1 ngay khi một ván chạy được trên client thật |
