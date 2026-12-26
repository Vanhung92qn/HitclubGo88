# Hợp đồng dây — Bát Môn đời B (Go88, Hitclub; gid client 99, lối vào `vgmn_99`; mã chuẩn 601)

Ngày: 2026-12-17 · Trạng thái: **lead gốc duyệt 17/12** (làn Bát Môn + Tam Hoa, phiếu lead gốc 2026-12-17), câu trả lời ở mục 16. Bảng
X2 là phương án A (mục 2), số hũ như đề xuất (mục 8.4): lead chốt, chỗ client không nói. Bảng trả theo bảng in sẵn trên bàn của
client từ 26/12 (3 bi ×5, mục 2). Mã server: xong, đang
chạy ở Hitclub. **Chủ chốt 26/12: bật hũ, bật người chơi ảo và chat ảo** (mục 8.4, 8.5), có nhãn hũ trên ô sảnh (mục 11).

Mục lục: 0 Phép đo hai cổng · 1 Luật và quyết định · 2 Bảng trả và ô X2 · 3 Socket và định tuyến · 4 Vòng đời ván và nhịp ·
5 Lệnh lên · 6 Khung xuống · 7 Không lộ ô X2 và kết quả · 8 Tiền và hũ · 9 Số dư · 10 REST và cấu hình · 11 Ô sảnh và bảng hũ sảnh ·
12 Lỗi sẵn của client · 13 Không có bản Sunwin · 14 Hitclub khác gì · 15 Việc phải làm · 16 Câu hỏi cho lead cổng

**Nguồn** (đọc ngày 2026-12-17):
- Go88: repo client, nhánh `portal/go88-m1`, HEAD `346b388ab`;
- Hitclub: repo client, nhánh `portal/hitclub-m1`, HEAD `2deca15b2`;
- backend `main` `ee736fc91`.

Ký hiệu:
- **[ĐỌC]** — người lập mở đúng dòng đó ngày 2026-12-17. Dòng dẫn không gắn ký hiệu là [ĐỌC];
- **[ĐO]** — chạy lệnh hay tính bằng máy; lệnh hoặc kết quả ghi ngay đó;
- **[SUY]** — rút từ dòng đã đọc, chưa kiểm bằng client chạy thật;
- **[ĐỊNH NGHĨA]** — client không quy định; hợp đồng đề xuất, lead cổng duyệt.

Tài liệu liên quan:
- khuôn của hợp đồng này: [`HOP-DONG-BAU-CUA-BONUS.md`](HOP-DONG-BAU-CUA-BONUS.md) (mẫu dựng theo phiếu); socket mini, `317` ở `HOP-DONG-TAI-XIU.md`
  §1, §5; khung lỗi `cmd 1` ở `HOP-DONG-TREN-DUOI.md` §3.6; lịch sử cược C7a ở `HOP-DONG-MINI-SLOT.md` §7.1; xếp hạng C7c ở
  `HOP-DONG-TAI-XIU.md` §6;
- hũ: [`../../THIET-KE-HU.md`](../../THIET-KE-HU.md) (Mô hình A bản 2; checklist §12); cần gạt admin:
  [`../../THIET-KE-ADMIN-CAN-THIEP.md`](../../THIET-KE-ADMIN-CAN-THIEP.md) §3; sảnh: [`../THIET-KE-SANH-DOI-B.md`](../THIET-KE-SANH-DOI-B.md) §2.3.

Viết tắt. Mã game ở `assets/scripts/T058/` — **cùng thư mục, cùng số dòng ở hai client** (mục 0):

| Viết tắt | Tệp (cả hai client) |
|---|---|
| EGC · EGR · DEG · U8 | `T058/EightGateController.ts` · `T058/EightGateRequestHandler.ts` · `T058/DefineEightGate.ts` · `T058/Utils8gate.ts` |
| WEG · ESH · BSG | `T058/WheelEightGate.ts` · `T058/EightGateSessionHistory.ts` · `T058/ButtonSelectGate.ts` |
| IBH · PBD · PBH | `T058/ItemBetHistory8Gate.ts` · `T058/PopupBetHistoryDetailt.ts` · `T058/PopupBetHistory8Gate.ts` |
| PR8 · PJH · IJH · PRJ | `T058/PopupRank8Gate.ts` · `T058/PopupJackpotHistory8Gate.ts` · `T058/ItemJackpotHistory8Gate.ts` · `T058/PopupRankJackpot8Gate.ts` |
| PLU · CSV | `T058/PopupListUser8Gate.ts` · `assets/subgames/eightgates/_frompack/8Gates_Localization.csv` |
| GCH · GIC · SLC | `T108/GbChatController.ts` · `T108/GbItemChatController.ts` · `T075/SlotLSCView.ts` (cùng dòng ở hai client) |
| JCM · JCT · PFR | `T588/JackpotConfigManager.ts` · `T588/JackpotContent.ts` · `T616/PopupFAQRemote.ts` (cùng dòng) |
| MGN · CPM · MCH | `T589/MiniGameNode.ts` · `T641/CommonPrefabsManager.ts` · `T642/MessageCardGameHandler.ts` — Hitclub khác dòng/thư mục, mục 14 |

## 0. Phép đo hai cổng (chạy lại được)

Chạy ở thư mục chứa hai bản checkout, `G` = Go88, `H` = Hitclub:

```bash
D=assets/scripts/T058; n=0; k=0
for f in $(cd $G/$D && ls *.ts); do n=$((n+1))
  cmp -s <(sed -E 's/T[0-9]{3}/T###/g' $G/$D/$f) <(sed -E 's/T[0-9]{3}/T###/g' $H/$D/$f) || { k=$((k+1)); echo "KHÁC $f"; }
done; echo "đã so $n tệp, $k khác"
```

Kết quả ngày 2026-12-17 [ĐO]:
- `T058`: **30 tệp `.ts`, 0 khác**. Phép đo có thấy dữ liệu: bỏ bước thay `T###` thì **11 tệp khác** (chỉ khác đường import).
- Bundle `assets/subgames/eightgates` (bản đóng gói của scene `EightGate`): **26 tệp, 0 khác** (Go88 đặt ảnh nền ở `Sprites/_4/`,
  Hitclub ở `Sprites/_5/`; so theo cặp tên đã đổi `_N`, `cmp` từng byte).
- `assets/resources/8Gates` (8 prefab popup): **8 tệp, 0 khác**.
- Mã chung mà game dùng: GCH, GIC, SLC, JCT giống hệt sau chuẩn hoá; JCM khác một dòng (danh sách `sorts`, không chạm dòng nào dẫn ở
  đây); PFR khác hai dòng chú thích của vá đã có; MGN khác bảng toạ độ (27 dòng) và lệch số dòng (mục 14).

⇒ Dây Bát Môn của hai client **giống hệt**; mọi dòng dẫn ở đây đúng cho cả hai.

Ngoài bundle [ĐO]:
- Hằng: `EIGHT_GATE = "vgmn_99"` (MCH:174, Hitclub `T643/…`:172). Không có hằng số `99` cho Bát Môn trong `GameIDLobby`.
- Bundle: `"EightGate": "eightgates"` (`assets/scripts/_bundle/GameBundleConfig.ts:26`, cả hai).
- Mã lệnh 6000–6026: ngoài `T058` không tệp nào của hai client dùng làm mã lệnh (Go88 chỉ có hằng thời gian `6e3` ở Aztec và C5;
  Hitclub không có) ⇒ không va lệnh game khác.

## 1. Luật và quyết định

**Quyết định của chủ** cho luật nói chung (nguyên văn phiếu làn): "Ảnh luật trong client có thì bắt buộc theo đúng; không có thì đề
xuất, lead chốt."

**Ảnh luật trong client: chỉ có bảng trả** [ĐỌC, 2026-12-26; bản 17/12 của mục này ghi "không có" là sai]:
- bảng trả in sẵn trên bàn: `assets/_autoatlas/auto_9e4189f6/VN_infoBetContent.png` (uuid `b87a6341…`, cả hai client), node
  `Gates/bgGate/InfoReward` của scene `EightGate`: "1 TẦNG X2 · 2 TẦNG X3 · 3 TẦNG X5 · 4 TẦNG NỔ HŨ!";
- nút luật ⇒ `PopupFAQ` với `setGameID("8Gates")` (EGC:1131-1149); `PopupFAQ8Gate` chỉ kế thừa `PopupFAQRemote` (`T058/PopupFAQ8Gate.ts`):
  nội dung **tải từ xa** theo khoá `8Gates`; ảnh do server phát, mục 10;
- mặt bánh `_autoatlas/…/Wheel_1..4.png`: 8 ô màu đều nhau, không in hệ số; `X2_1..4.png`: biểu tượng X2 (một cỡ mỗi bánh), không nói
  cộng bao nhiêu.

⇒ Luật dưới đây rút từ mã client, phần client không quy định là [ĐỊNH NGHĨA]:

| Điều | Client | Server |
|---|---|---|
| Bánh, ô | 4 bánh × 8 ô (`setTotalSlotOfBoard(8)`, EGC:244-252). Một **bi** (kết quả của một bánh) là id 0..31: bánh = `floor(id/8)`, cửa = `id % 8` (EGC:697-702; U8:16-18) | Kết quả ván = 4 id, phần tử thứ i ở bánh i: `[g0, 8+g1, 16+g2, 24+g3]` [ĐỊNH NGHĨA] |
| Tám cửa | `eid` 100 Vàng · 101 Xanh lá · 102 Ngọc · 103 Xanh dương · 104 Đỏ · 105 Hồng · 106 Tím · 107 Xám (DEG:44-51; EGC:673-696: cửa = `eid − 100`) | Cửa 0..7 = `eid − 100`, một chỗ ở dây |
| Thắng | Client không tính tiền: tô cửa theo số bi ra cửa đó (EGC:778-802; BSG:94), tiền thắng do server gửi (`p.wm`, EGC:342) | Mục 2, mục 8.1 |
| Ô X2 | `bse`: danh sách id 0..31; client hiện biểu tượng X2 ở ô (bánh, cửa) đó (EGC:326-328, 666-672; WEG:17-27) | Rút **lúc đóng cược**, công bố sau `COMMIT` (mục 7) |
| Hũ | Nhãn hũ `tJpV` (EGC:338-340, 457-459), hoạt cảnh rồng khi `iJp` (EGC:564-578, 805-814), lịch sử hũ `6011` (PJH, PRJ); lịch sử cược tự nhận "Jackpot" khi 4 bi cùng cửa (IBH:58-62) | **Mẫu nổ hũ = 4 bi cùng cửa**; ván thường không bao giờ ra (mục 8.4) |
| Phỉnh | Bộ Việt `1K · 5K · 10K · 100K · 500K · 1 tr · 5 tr · 10 tr · 50 tr` (EGC:41, chọn theo `lang`, EGC:703-713). `lang` lấy `GamePlayManager.language` (EGC:224) = `Vie` (`T606/GamePlayManager.ts:120`, Hitclub :279), không chỗ nào gán khác [ĐO: `grep`] | Tối thiểu 1.000, trần 100 tr mỗi cửa mỗi người mỗi ván [ĐỊNH NGHĨA; câu 12] |

## 2. Bảng trả và ô X2

**Trả của một cược** (gồm vốn): theo số bánh dừng ở cửa mình, đúng bảng client in trên bàn (mục 1), cộng thêm **1 lần** cược cho mỗi
bánh trong số đó dừng đúng ô X2 của nó (client không nói ô X2 cộng bao nhiêu: [ĐỊNH NGHĨA], lead chốt).

| Số bánh ở cửa mình | 0 | 1 | 2 | 3 | 4 (nổ hũ) |
|---|---|---|---|---|---|
| Trả, không X2 | 0 | ×2 | ×3 | **×5** | ×5 + suất hũ |
| Trả lớn nhất, mọi bánh đó trên X2 | 0 | ×3 | ×5 | ×8 | ×9 + suất hũ |

Ở ô "4" client in "NỔ HŨ!", không in hệ số; ×5 là số của server. Bảng này chạy từ 2026-12-26 (lead chốt); trước đó 3 bánh trả ×4.

🔴 **Đổi bảng trả thì phải tăng `Paytable.Version`.** Đối soát và lịch sử cược quyết toán lại ván cũ từ ô kết quả rồi so với số đã trả:
mỗi ván giữ bảng nó đã trả ở `game.batmon_round.rules_version` (V986: 1 = 3 bánh ×4, 2 = bảng trên), ghi trong chính lệnh quyết toán.

Ván thường không ra 4 bi cùng cửa ⇒ 8⁴ − 8 = **4.088** kết quả đều nhau (rút lại khi ra mẫu nổ, mục 8.4). Với một cửa: 0 bánh ở
2.394 kết quả, 1 ở 1.372, 2 ở 294, 3 ở 28 [ĐO].

**Ô X2: mỗi bánh đúng một ô, cửa đều trên 8, bốn bánh độc lập** (phương án A, lead chốt 17/12; hai phương án kia rút 3–4 ô chung cho cả
vòng). RTP [ĐO]:

| | Bảng này | Bảng cũ (3 bánh ×4) |
|---|---|---|
| Không X2 | 269/292 ≈ 92,123 % | 267/292 ≈ 91,438 % |
| **Có X2** | **1149/1168 ≈ 98,373 %** | 1141/1168 ≈ 97,688 % |
| Đã biết cửa mình có một ô X2 | 611/584 ≈ 104,623 % | ≈ 103,9 % |

- Dòng cuối: biết X2 trước khi cược thì người chơi có lợi ⇒ X2 phải rút và công bố **sau** khi đóng cược (mục 7).
- Trả lớn nhất ×9: trần 100 tr ⇒ 900 tr ≤ 2^53 − 1 (CLAUDE.md quy tắc 13).

**Chứng minh tới phân số** [ĐO; Python 3, `python -I -B`]: chỉ 4 ô (bánh i, cửa mình) ảnh hưởng một cửa, nên liệt kê 16 mẫu X2 × 4.088
kết quả. Bài `PaytableTests` ghim cùng các phân số này bằng vét cạn trên chính mã.

```python
from fractions import Fraction as F
from itertools import product
OUT = [o for o in product(range(8), repeat=4) if len(set(o)) > 1]        # 4088 kết quả ván thường
BACK = [0, 2, 3, 5, 5]                                                     # trả theo số bánh ở cửa mình; bảng cũ [0, 2, 3, 4, 5]
def pay(o, g, x2):                                                         # 1 đồng vào cửa g; x2 = các bánh có X2 ở cửa g
    on = [i for i, v in enumerate(o) if v == g]
    return BACK[len(on)] + sum(i in x2 for i in on)
def rtp(p):                                                                # p(S) = P(đúng các ô (i, 0), i ∈ S, mang X2)
    return sum(p(S) * F(sum(pay(o, 0, S) for o in OUT), 4088)
               for S in ({i for i in range(4) if b[i]} for b in product((0, 1), repeat=4)))
print(rtp(lambda S: F(not S)))                                             # 269/292
print(rtp(lambda S: F(1, 8) ** len(S) * F(7, 8) ** (4 - len(S))))          # 1149/1168
print(F(sum(pay(o, 0, {0}) for o in OUT), 4088))                           # 611/584
```

## 3. Socket và định tuyến

- Socket mini, JSON, như Tài Xỉu (`HOP-DONG-TAI-XIU.md` §1). Lên: `["6","MiniGame","eightGatesPlugin",{cmd,…}]` (EGR:19-24, 30-84).
  Xuống: `[5,{cmd,…}]`.
- Mọi khung xuống qua `MiniGameNode.onReceiveMessageMiniGame` (MGN:894-911) rồi sự kiện `WS_RECIEVE_MINIGAME_MESSAGE`; EGC chỉ xử khi
  đang ở game (`IsInGameEightGate`, EGC:164-168) và lọc theo `cmd` (EGC:311-378).
- Định tuyến server: (zone `MiniGame`, plugin `eightGatesPlugin`) → mã chuẩn 601, không theo `cmd` (CLAUDE.md §8).

## 4. Vòng đời ván và nhịp

Trạng thái client (EGC:42-47): Betting · WaitingForSpin · Spinning · ShowResult. `gS` của `6000` (EGC:395-423): **2** nhận cược,
**3** kết quả, **1** chờ (xử như 3).

Đồng hồ client:
- Betting đếm từ `tFB` (lấy ở `6000`, mặc định 30 s nếu thiếu, EGC:426-427). Còn ≤ 3 s (`timeWaitingForSpin`, hằng của client,
  EGC:121) ⇒ WaitingForSpin "Ngừng nhận cược, chờ kết quả", khoá cửa (EGC:923-927, 743-746; EGC:900-915 chỉ gửi cược ở Betting).
  `tFD` được đọc (EGC:428) nhưng không dùng ở đâu [ĐO: `grep timeForDenyBetting`].
- `6006` ⇒ Spinning: bánh quay `timeSpinning` = 10 s (EGC:122, 579-614), đồng hồ đặt `tFP/1000 + tfjpA/1000` (EGC:334-337, 752); còn
  `tFP/1000 − 10 + tfjpA/1000` ⇒ ShowResult (EGC:927-928): rơi bi 0,5 s mỗi bi, tiền thắng sau 2 s, "Debit" cộng hũ sau 2,5 s
  (EGC:778-841) ⇒ ≈ 7–8 s [SUY: độ dài hai hoạt cảnh cuối chưa đo]; ván nổ: rồng ≈ 8,8 s (EGC:564-578).

Nhịp [ĐỊNH NGHĨA; câu 4]. Mốc T là lúc gửi `6005`:

| Mốc | Server | Client |
|---|---|---|
| T | Mở ván; gửi `6005 {sid}` | Betting, đồng hồ `tFB` = 25 s (EGC:329-333, 730-742) |
| T + 22 s | **Đóng** (một giao dịch, mục 7, 8.3): ngừng nhận cược, rút X2, chốt kết quả (cần gạt, nổ hũ). Sau `COMMIT` gửi `6026 {sid, bse}` | Đã ở WaitingForSpin từ T + 22 s; hiện X2 (EGC:326-328) |
| T + 25 s | Nếu nổ: trả suất hũ người thật (giao dịch riêng, `THIET-KE-HU.md` §6). **Quyết toán** một giao dịch; sau `COMMIT` gửi `6006` cho từng người. `317` đi đường outbox riêng, thường tới **trước** `6006` (mục 9) | Quay 10 s, rồi hiện kết quả 8 s (ván nổ 13 s) |
| T + 43 s (ván nổ T + 48 s) | Ván kế: `6005` | Ván mới: dọn kết quả, đẩy kết quả cũ vào bảng thống kê (EGC:730-742) |

- `tFB` 25.000 = giá trị mặc định của trường client (EGC:120); `tFP` 18.000; `tfjpA` 5.000 chỉ ở ván nổ.
- Server đóng ở `tFB − 3 s`, đúng lúc client tự khoá: cược tới sau đó bị từ chối "Đã hết thời gian đặt cược." (mục 6.10). Lý do đóng
  sớm 3 s: X2 hiện trong lúc client đã khoá (giống pha thưởng của 3012), không ai cược được sau khi thấy X2.
- Quyết toán **trước** `6006` vì `6006` mang tiền thắng (`p.wm`): chỉ báo thắng sau `COMMIT` (CLAUDE.md quy tắc 19). Không quyết toán
  ngay lúc đóng: số dư đổi sớm 3 s sẽ lộ kết quả qua `317` của game khác (mục 9).
- `6005` tới sớm hơn hạn thì cắt hoạt cảnh: Betting gọi `setUiForShowResult(false)` ⇒ `stopAllActions` (EGC:875-889). Vì thế quãng
  `6006` → `6005` ≥ `tFP`.
- Ván huỷ-hoàn (sự cố): khung lỗi "Phiên #`sid` đã bị huỷ do sự cố máy chủ. Tiền cược đã được hoàn lại." cho người có cược, rồi `6005`
  ván mới.

## 5. Lệnh lên (`["6","MiniGame","eightGatesPlugin",{…}]`)

| `cmd` | Thân | Gửi khi | Server |
|---|---|---|---|
| 6000 | `{}` | Vào game; socket mini đăng nhập lại (EGC:204-207); trở lại tab (EGC:193-199) (EGR:28-36) | Đăng ký nghe; trả `6000` (mục 6.1) |
| 6001 | `{}` | Rời game (EGR:37-42; EGC:1102-1112) | Thôi gửi khung. Không trả lời |
| 6002 | `{b, sid, aid: 1, eid}` | Bấm cửa ở Betting: `b` = phỉnh đang chọn, **cộng thêm**; `sid = Number(sessionID)` (EGC:900-915; EGR:43-52). Client chặn khi phỉnh > số dư | Cược vào ván `sid` nếu đang nhận cược; `sid` khác ván đang mở ⇒ "Đã hết thời gian đặt cược." [ĐỊNH NGHĨA]. Nhận ⇒ `6002` (mục 6.2); từ chối ⇒ khung lỗi |
| 6010 | `{b: [{eid, v}], aid: 1, iRB: true}` | "Đặt lại" (cược ván trước, chỉ khi `sid` liền trước, EGC:530-540, 1007-1022) hoặc "x2" (gửi lại đúng cược của ván này, EGC:1023-1038). **Không có `sid`**; client không kiểm pha trước khi gửi (EGR:53-61) | Vào ván đang nhận cược; nhận hay từ chối **cả lệnh**. Nhận ⇒ một khung `6002` (mục 6.2; câu 5) |
| 6008 | `{mgs}` | Gửi chat (EGC:1045-1048; EGR:65-71) | Luật chat socket mini của Tài Xỉu (độ dài, lọc chữ); nhịp theo CSV:6 "Spam chat (>3 messages in 5 seconds)" ⇒ "Bạn đang chat quá nhanh". Gửi lại `6008` cho mọi người đang nghe, kể cả người gửi |
| 6011 | `{}` | Nút lịch sử hũ (EGC:1058-1062; EGR:72-77) | Trả `6011` (mục 6.8) |
| 6016 | `{pS: 25, pI}` | Danh sách người chơi, trang `pI` từ 0 (EGC:1053-1057; PLU:56-75; EGR:78-85) | Trả `6016` (mục 6.7) |

`aid`, `iRB`: đọc và bỏ qua. Mọi `6002`, `6010` đều có trả lời (nhận hoặc khung lỗi), không bao giờ im lặng.

## 6. Khung xuống (`[5,{cmd,…}]`)

Quy ước chung [ĐỊNH NGHĨA, theo client]:
- `sid` là **số**, tăng **đúng 1** mỗi ván: "Đặt lại" chỉ giữ cược ván trước khi `sid` mới = `sid` cũ + 1 (EGC:530-540). Chuỗi thì
  `"5" + 1 = "51"` ⇒ hỏng. ⇒ `sid` = số đếm ván của game (cột `counter`, như Keno 2415).
- `bs` luôn đủ **8 cửa** khi có: client chỉ ghi các cửa có trong mảng (EGC:509-524).
- Tiền là số nguyên.

### 6.1 `6000` — ảnh chụp cho người vừa đăng ký (EGC:395-464)

| Ô | Khi | Nghĩa, dòng đọc |
|---|---|---|
| `sid` | luôn | Ván hiện tại (EGC:396; nhãn "#sid", EGC:465-468) |
| `gS` | luôn | 2 / 3 / 1 (mục 4) |
| `rmT` | luôn | ms còn tới `6006` (gS 2) hoặc tới `6005` kế (gS 3, 1). gS 2: > 3 s ⇒ Betting, còn lại WaitingForSpin; gS 3: > 10 s ⇒ Spinning, còn lại ShowResult (EGC:397-423) |
| `tFB`, `tFD` | luôn | 25000, 3000 (EGC:426-428) |
| `tTU` | luôn | Số người đang nghe, gồm mình, cộng khách ảo của ván (mục 8.5) (EGC:429-431) |
| `bs` | luôn | `[{eid, b, v}]`: `b` của mình, `v` tổng cả bàn, gồm tiền khách ảo đã đặt tới lúc đó (EGC:441-443; `b` đọc ở EGC:449 → 541-555) |
| `p` | luôn | `{b: [{eid, v}], m}`: cược của mình — **khoá `v`** ở đây (EGC:447-452 gọi `updateUserBettingInfo` với khoá mặc định `v`, EGC:517-524); `m` số dư (EGC:486-489) |
| `htr` | khi có ván cũ | ≤ 68 ván gần nhất, **cũ trước**: `[{sid, d}]` (ESH:49-60 lấy `slice(-68)`, hiện 15 cột). Phần tử cuối vẽ lên bánh (EGC:432-435) ⇒ **không gửi mảng rỗng** (mục 12, BM1) |
| `rs` | gS 3 | `{d}`: vẽ kết quả không hoạt cảnh (EGC:436-440) |
| `bse` | gS 2 **sau khi đóng**, gS 3 | X2 của ván (EGC:461-463). Trước khi đóng: **không gửi** (mục 7) |
| `tJpV` | hũ bật | Số hũ (EGC:455-457) |
| `cH` | luôn | Chat gần nhất, mảng khung `6008` (EGC:458-460; GCH:158-164) |

### 6.2 Tiền của chính mình: `6002` (chỉ gửi đúng người)

`{cmd: 6002, bs: [{eid, b, v}]}` đủ 8 cửa: `b` = tổng mình đã cược ở cửa đó trong ván (cộng dồn), `v` = tổng cả bàn.
- Client ghi `b` (EGC:348-351 → 517-524 khoá `b`) và lấy các cửa `b > 0` làm "cược ván này" cho nút x2 và "Đặt lại" ván sau (EGC:541-555).
- `6010`: client chỉ phát tiếng (EGC:345-347), không cập nhật cược ⇒ trả lời `6010` bằng **một khung `6002`** (câu 5).

### 6.3 Nhịp cược của bàn: `6007` (gửi mọi người đang nghe)

`{cmd: 6007, sid, tTU, bs: [{eid, v}]}` mỗi 1 s trong lúc nhận cược, khi bàn có cược mới hoặc số người đổi [ĐỊNH NGHĨA] (EGC:320-325).
`tTU` và `v` gồm khách ảo (mục 8.5).

### 6.4 Ô X2: `6026` (gửi mọi người đang nghe)

`{cmd: 6026, sid, bse: [id, …]}` — gửi **sau** `COMMIT` của giao dịch đóng (mục 7). Bảng A: đúng 4 id, phần tử i ở bánh i. Client bật X2 ở từng ô (EGC:326-328, 666-672); tắt
hết ở đầu ván kế (EGC:741).

### 6.5 Mở ván: `6005` (gửi mọi người đang nghe)

`{cmd: 6005, sid}` (EGC:329-333).

### 6.6 Kết quả: `6006` (gửi từng người, sau `COMMIT` của quyết toán)

| Ô | Nghĩa | Dòng đọc |
|---|---|---|
| `sid` | Mã ván | — (client không đọc; gửi để soi log) |
| `rs` | `{d: [4 id]}`, thứ tự bánh 0..3 | EGC:335, 579-584 (mỗi bánh quay tới ô của nó) |
| `tFP` | 18000 | EGC:335-337 |
| `tfjpA` | 5000, chỉ ván nổ | EGC:338 |
| `iJp` | `true` ở ván nổ, `false` còn lại | EGC:339, 778-841 |
| `tJpV` | Số hũ **sau** ván (ván thường: đã cộng phần góp; ván nổ: mầm) — client vẽ sau hoạt cảnh (EGC:842-855, 574) | EGC:340 |
| `p` | `{wm}` của mình: tiền về ví **gồm vốn**, gồm suất hũ (câu 6). Không cược: `{wm: 0}` | EGC:341; > 0 ⇒ màn thắng lớn (EGC:815-826) |

### 6.7 Danh sách người chơi `6016` (chỉ gửi người hỏi)

`{cmd: 6016, tC, ps: [{dn, m, a}]}`: `tC` = tổng người đang nghe (gồm mình) và khách ảo, `ps` = trang `pI` cỡ `pS`, xếp theo `m` giảm dần;
`m` của khách ảo là số bịa (mục 8.5) [ĐỊNH NGHĨA] (EGC:369-373; PLU:26-50). `a` = tên khung trong atlas avatar của popup (PLU:86-95); khung không có ⇒ dòng bị bỏ
(PLU:34-37). Atlas có `Avatar0` … `Avatar59` [ĐO trước]: gửi `Avatar{n − 1}` cho avatar n ∈ 1..60, ngoài khoảng `Avatar0` (như 3012).

### 6.8 Lịch sử hũ `6011` (chỉ gửi người hỏi)

`{cmd: 6011, jpl: [{T, tJpV, rs: [4 id], us: [{u, b, jpV}]}]}`, mới trước, tối đa 50 lần nổ [ĐỊNH NGHĨA]:
- `T` mili giây epoch (IJH:20-21 → `convertTimeToString`, `new Date(t)`); `tJpV` tiền hũ đã nổ; `rs` mảng 4 id (PJH:82-84, **không**
  bọc `{d}`); `us` mọi người được chia: `u` tên hiển thị, `b` cược ở cửa nổ, `jpV` suất (PRJ:22-27). 5 dòng mỗi trang (PJH:44).
- `jpl` rỗng ⇒ client không ẩn vòng chờ: treo 20 s (EGC:374-375; CPM:208, 227-230) — mục 12, BM2.

### 6.9 Chat `6008` (gửi mọi người đang nghe)

`{cmd: 6008, uid, fu, mgs, c: 0, tst}`:
- `uid` **chuỗi** (GIC:186 so bằng `localeCompare`); `fu` tên hiển thị; `tst` mili giây (GIC:220, mặc định `Date.now()`).
- `c` 0 = người chơi; 999 = tip; khác 0 hoặc `fu` "SYSTEM" = hệ thống (GIC:225-232, 290-292). Server chỉ gửi `c: 0`.
- Client không tự hiện dòng của mình: chỉ vẽ khung tới (EGC:366-368; GCH:165-171).
- Khách ảo nói bằng đúng khung này (mục 8.5); câu của họ nằm trong `cH` như câu của người thật.

### 6.10 Khung lỗi `[5,{cmd: 1, mgs}]`

Quy tắc chung của socket mini: **không gửi `c`** (`HOP-DONG-TREN-DUOI.md` §3.6); MGN:947-970 hiện `mgs` bằng popup. Chữ [ĐỊNH NGHĨA,
theo bộ chữ E8 mà 3012 dùng]:

| Tình huống | Chữ |
|---|---|
| Ngoài pha nhận cược; `6002` có `sid` cũ | "Đã hết thời gian đặt cược." |
| Thiếu tiền | "Số dư không đủ." |
| Dưới mức / quá trần một cửa | "Mức cược tối thiểu là 1.000." / "Mức cược tối đa mỗi cửa là 100.000.000." |
| Phiên đăng nhập hết | "Phiên đăng nhập đã hết hạn. Vui lòng đăng nhập lại." |
| Quá nhịp / hệ thống bận | "Thao tác quá nhanh, vui lòng thử lại." / "Hệ thống đang bận, vui lòng thử lại." |
| `eid`, số tiền sai dạng | "Cược không hợp lệ" |
| Chat quá nhịp | "Bạn đang chat quá nhanh" (CSV:6) |
| Ván huỷ-hoàn | "Phiên #`sid` đã bị huỷ do sự cố máy chủ. Tiền cược đã được hoàn lại." |

### 6.11 Không dùng

- `6021` (`KICK_USER`): client về sảnh, `c` 3006 ⇒ "Bạn đã xem game quá lâu." (EGC:352-365). CSV:8-9 mô tả luật gốc "đứng 9 ván ⇒ nhắc,
  10 ván ⇒ mời ra". Đề xuất **không bao giờ gửi** (câu 7, như 3012).

## 7. Không lộ ô X2 và kết quả

- X2 và kết quả **chưa tồn tại** trước khi đóng: rút trong chính giao dịch đóng cược, ghi vào ván bằng cập nhật có điều kiện (mở →
  đóng, CLAUDE.md quy tắc 18).
- Không khung nào trước `COMMIT` của giao dịch đóng có `bse`: `6000` ở gS 2 trước khi đóng không có `bse`; `6007` không bao giờ có.
- Không khung nào trước `6006` có `rs` của ván: `6000` sau khi đóng mà trước `6006` vẫn là gS 2, không `rs`.
- `317` của quyết toán có thể tới **trước** `6006` (mục 9): nhãn số dư của client chưa vá chạy sớm. Chỉ là hiển thị; lead gốc 17/12 nhận
  điều này, vá client V-BM-4 ở gói client sau gói X (mục 12, BM6).
- Vì sao bắt buộc: biết X2 thì cửa có X2 kỳ vọng > 1 (mục 2).
- Bài kiểm: ghi mọi khung xuống của một ván; khẳng định không khung nào trước lúc đóng có `bse` khác rỗng, không khung nào trước `6006`
  có `rs` của ván đó. Đột biến rút X2 lúc mở và đưa vào `6000` phải đỏ.

## 8. Tiền và hũ

### 8.1 Bảng trả (gồm vốn) [ĐỊNH NGHĨA]

Như mục 2. Phế 0. Lợi thế nhà cái nằm trong bảng.

### 8.2 Đường tiền (họ mới `BatMon`, CLAUDE.md §3)

- Họ mới, khuôn bảng của Keno 2415 (V690): `game.batmon_round` (có `counter` = `sid`), `game.batmon_bet` (`request_id` UNIQUE),
  ký quỹ riêng của họ (AK mới **77 `BatMonRoundEscrow`**), tham chiếu riêng (RK mới **39 `BatMonRound`**) — câu 13, lead kiểm lại lúc gộp.
- Cược: trừ ví, vào ký quỹ ván, một giao dịch. Quyết toán cả ván: **một** giao dịch nhiều bút toán, tổng 0; nhà cái trả phần thắng từ
  `HouseCapital` như Keno 2415. Mọi số nguyên, không phép chia (trả = cược × hệ số nguyên).
- Kết quả, X2 lưu ở ván kèm `CHECK` (4 id đúng bánh: phần tử i ∈ [8i, 8i+7]; X2 đúng 4 phần tử, phần tử i ∈ [8i, 8i+7] (bảng A); ván
  thường không mẫu nổ trừ khi có lần nổ).
- Đối soát tính lại tiền từ kết quả + X2 đã lưu, tỉ lệ viết ngay trong câu SQL, so với `returned` đã lưu (như
  `BauCuaRoundReturnsFollowItsDiceAndCells` của 3012): quyết toán trả sai hệ số thì lưu và ghi sổ cùng một số sai, phép "trả đúng số
  đã lưu" không thấy.

### 8.3 Cần gạt của admin (`THIET-KE-ADMIN-CAN-THIEP.md` §3; `THIET-KE-HU.md` §7)

Trong giao dịch đóng, theo thứ tự:
1. rút X2 (luôn ngẫu nhiên; admin không đặt X2 — câu 16);
2. **đặt kết quả** (chỉnh cầu) nếu có lệnh: 4 cửa, không được là mẫu nổ (mẫu nổ chỉ qua lệnh nổ hũ). Tiền trả vẫn tính theo X2 vừa rút
   (lead 17/12);
3. không thì **nổ hũ** nếu có lệnh và hũ bật: kết quả = 4 bánh cùng cửa nổ;
4. không thì **auto thua** (mức % của gid 601, `AutoLose.tsx`): chọn trong 4.088 kết quả cái giữ cho nhà cái nhiều nhất, **khi đã biết
   X2**;
5. không thì rút ngẫu nhiên đều (RNG mật mã), rút lại khi ra mẫu nổ.

### 8.4 Hũ (`THIET-KE-HU.md`, Mô hình A bản 2; checklist §12)

- Hũ ảo, ngoài sổ cái, không bao giờ tự nổ. Dòng `game.jackpot_pool` gid 601: mầm **50.000.000**, góp **100 phần vạn** tổng cược,
  không trần (như số chủ chốt cho Tài Xỉu đời B), ghi ở V750 — lead chốt 17/12 (câu 3); chủ muốn số khác thì sửa bằng một V sau. Công tắc `Jackpot:Games:601:Enabled`: mã để **Tắt**,
  `deploy/compose.portal.yml` **bật** cho cả hai cổng (chủ, 26/12), cùng một giá trị ở mọi tiến trình.
- Mẫu nổ = 4 bánh cùng cửa. Lệnh nổ của admin (cửa g) áp vào ván đang nhận cược; ván đó ra `[g, 8+g, 16+g, 24+g]`.
- Góp và chia tính cả tiền khách ảo đã hiện tới lúc đóng (`JackpotClose`, mục 8.5): hũ lên sau mọi ván; suất của khách ảo chỉ hiện ở
  `6011` (`game.jackpot_share`), không trả đồng nào. Chỉ ví thật được trả, theo tiền cược cửa g trên tổng cả bàn (`JackpotShares.Split`).
  Không ai, kể cả khách ảo, cược g ⇒ lệnh huỷ (`THIET-KE-HU.md` §4).
- 🔴 Host vừa khởi động chưa đọc xong tên khách thì không biết bàn đã hiện ai: ván đó không góp hũ và không quyết lệnh nổ (chia lúc đó là
  dồn cả hũ cho ví thật); lần đóng ván kế huỷ lệnh, admin đặt lại. Cổng không có tên khách nào thì hũ góp và nổ theo người thật như thường.
- Tiền: suất người thật trả bằng một giao dịch `JackpotPop` (RK 24) từ `HouseCapital`, **trước** giao dịch quyết toán ván (§6 ở đó).
- Người cược đúng cửa nổ thắng cả tiền ván theo bảng trả (4 bi, ×5 gồm vốn, thêm X2 nếu có) lẫn suất hũ.
- Dây: `iJp`, `tfjpA`, `tJpV` ở `6006` (mục 6.6); `6011` (mục 6.8); dòng bảng hũ sảnh (mục 11).
- CSV:4 có chữ "Chúc mừng các đại gia thắng siêu hũ Bát Môn {0}" nhưng không dòng mã nào dùng [ĐO: `grep jackpotWinnersFound`] ⇒
  không gửi gì thêm.

### 8.5 Người chơi ảo và chat ảo (chủ chốt 26/12: "bật")

Chỉ để hiển thị: khách ảo không có ví, không dòng cược, không bút toán. Cần gạt của admin (đặt kết quả, auto thua) và số liệu nhà cái chỉ
tính tiền thật.
- **Ai**: tên đám đông (`identity.player` loại 3) mà `CrowdNames` chia cho game 601: 600 khách lúc đông nhất, mỗi người ở 15 phút, lên xuống
  theo giờ trong ngày. Danh sách giữ nguyên trong một ván. Tiền hiện ở `6016` do mã suy từ id người đó (200 nghìn tới 2 tỷ, đa số ít tiền),
  trôi chậm trong 10 %, trừ tiền đã đặt trong ván và cộng tiền về khi ván trả.
- **Đặt**: 85 % khách đặt mỗi ván, 1–3 cửa, bằng đúng phỉnh của bàn (EGC:41), rải trong 90 % đầu giờ cược; mỗi ván có hai ba cửa đông hơn.
  Kế hoạch gieo từ mã ván và id khách ⇒ mọi host ra cùng một bàn, và **không nhìn** kết quả, ô X2 hay cược của ai.
- **Chat**: câu tự ghép kiểu gõ thật (không dùng câu nhanh có sẵn của client), khoảng 12 câu mỗi phút, nói theo cầu, hũ, X2, thắng thua của
  chính khách đó; không lặp câu trong 60 câu gần nhất. Không nói gì về kết quả trước khi bánh dừng (11 s sau quyết toán), về X2 trước khi
  đóng cược (mục 7). Chỉ host đang giữ lease nói.
- **Hũ**: tổng tiền khách ảo lúc đóng góp vào hũ như tiền thật. Bàn đầy hiện khoảng 130 triệu một ván ⇒ hũ lên khoảng 1–2 tỷ một ngày.
- **Chỉnh**: dòng 601 ở trang admin "Bot & bàn ảo" (V985): số khách, thời gian ở, % đặt, nhịp chat, đua top. Công tắc cứng
  `BatMon:Bots:Enabled` (compose); tắt thì bàn chỉ còn người thật.

### 8.6 Trang chỉnh cầu (trang quản trị, `BatMon.tsx`; 26/12)

Trận bát quái: tám hướng là tám cửa, bốn vành là bốn bánh, chạy theo đúng nhịp ván (mục 4). Trang đọc `game.batmon_admin_table`
2 giây một lần; endpoint như cũ, bảng có thêm hai khoá:
- `virtual` (V987): khách ảo ở bàn và tiền ảo theo cửa, do gamehost ghi vào bảng chung `game.virtual_table_shown` (V975,
  [`../../THIET-KE-QUAN-LY-BOT.md`](../../THIET-KE-QUAN-LY-BOT.md) §17). Tiền ảo chỉ của ván đang hiện; chưa host nào ghi thì `null`;
- `houseIf`: nhà cái giữ bao nhiêu tiền thật nếu **một** bi dừng ở cửa đó, ba bi kia vào cửa không ai cược, chưa tính X2. Đặt đủ bốn bánh
  thì trang hỏi `batmon-preview`: hai mức thấp nhất và cao nhất theo X2, vì X2 tới lúc đóng cược mới rút.

Kết quả và ô X2 chỉ hiện khi ván đã khoá cược. Ván đã trả lấy số đã trả thật, không tính lại, vì ván cũ có thể trả theo bảng cũ (mục 2).

## 9. Số dư

Như Tài Xỉu (`HOP-DONG-TAI-XIU.md` §5): server đẩy `[5,{cmd:317, As:{vip,gold,chip,safe}}]` trên **socket card** mỗi khi số dư đổi;
client nghe `INTEGRATION_MONEY_UPDATED` (EGC:236) và vẽ lại nhãn nếu `canUpdateUserBalance` (EGC:211-221).
- Sau mỗi cược được nhận: cờ bật ⇒ nhãn chạy ngay.
- Sau quyết toán: `6006` tắt cờ (EGC:749, pha Spinning) tới ShowResult (EGC:760), nhãn vẽ lại khi màn thắng chạy
  (`checkNeedUpdateBalance`, EGC:815-826). Nhưng `317` **có thể tới trước** `6006`: `317` đi đường outbox (`LedgerBalancePublisher`) ngay
  sau `COMMIT` của quyết toán, còn `6006` do người kể gửi khi lần đọc DB kế (mỗi 250 ms) thấy ván đã quyết toán. Khi đó client còn ở
  WaitingForSpin, cờ còn bật (WaitingForSpin không đụng cờ, EGC:743-746) ⇒ nhãn số dư chạy tới số sau quyết toán **sớm khoảng 10 s**,
  trước khi bánh quay xong. [ĐỊNH NGHĨA, lead gốc 17/12] Nhận như vậy: chỉ là hiển thị, tiền đã `COMMIT`; không đổi server (không hoãn
  `317`). e2e ghi lại thứ tự `317`/`6006` đo được [ĐO, `genb-local` pha `batmon-wire`, 17/12]: `317` tới trước ở cả 3 lần (Go88 29 ms,
  172 ms; Hitclub 250 ms). Vá client **V-BM-4** (mục 12, BM6) tắt cờ ở WaitingForSpin, vào gói client sau gói X.
  3012 cùng thứ tự phía server nhưng client 3012 đã tắt cờ lúc tự ngừng cược
  (`noMoreBet`, `subgames/baucuabonus/scripts/T010/BauCuaBonusController.ts:624-629`, T + 12 s) và bật lại ở `23005` (`:178-180`), nên
  nhãn không chạy sớm.
- Cũng vì thế quyết toán ở T + 25 s chứ không lúc đóng (T + 22 s): trong 3 s chờ quay cờ còn bật, một `317` bất kỳ (cược game khác
  cùng lúc) sẽ mang số dư đã gồm tiền thắng [SUY].

## 10. REST và cấu hình

| Thứ | Client | Ta |
|---|---|---|
| Lịch sử cược | `PopupBetHistory8Gate.showData("vgmn_99")` (EGC:1167-1184; PBH kế thừa SLC) ⇒ `GET {bet_history_url}/?from=&size=10&game_id=vgmn_99`, có token (SLC:57-76) [ĐO: `numItemPerPage: 10` ở `resources/8Gates/PopupBetHistory.prefab:2045`] | Tuyến C7a thêm nhánh `vgmn_99`, dòng ở bảng dưới |
| Xếp hạng | `GET {urlRanking}top/vgmn_99/daily/win` (PR8:24-31) ⇒ `data[].{fullname, total}`; `total` hiện ở cả hai cột (PR8:57-62) | Tuyến C7c thêm nhánh `vgmn_99`: ròng của người thật (không tài khoản test, tên đám đông, tài khoản đã đóng) trên các ván đã quyết toán trong kỳ, chỉ người ròng > 0, nhiều trước. Client chỉ hỏi `daily`; `weekly` trả theo cùng đường như mọi game C7c. Từ 26/12 bảng có cả người ảo (`../../THIET-KE-QUAN-LY-BOT.md` §16.4) |
| Luật | `PopupFAQRemote` khoá `8Gates` (EGC:1131-1149) | Hai trang ảnh (luật và ô X2; hũ) 1140×520, sinh từ `tools/faq-images/batmon.json`, số trong ảnh do `BatMonRulesImageTests` ghim vào mã. Phát khi bật `SimmsJsonFaq.ReleaseLoadsRemoteImages` lúc phát hành gói vá client FAQ-1; tới lúc đó profile giữ `popupFAQRemoteConfig: {}` ⇒ bảng "tải thất bại", không TypeError. Câu 14 |
| Thống kê | Bảng từ `htr` của `6000` và kết quả từng ván (ESH; `PopupSessionHistory`) | Không REST |

**Dòng lịch sử cược** (`_source`; SLC:111-125 thêm `sessionId = _source.id`) [ĐỊNH NGHĨA, theo C7a]: một dòng mỗi **ván** của người đó
(đã quyết toán, hoặc đã huỷ-hoàn), mới trước.

| Ô | Ta gửi | Client hiện |
|---|---|---|
| `id` | `sid` | "#`sid`" (IBH:45) |
| `created_time_ts` | epoch mili giây lúc cược đầu tiên của ván | IBH:46 |
| `game_stake` | tổng cược của ván | IBH:47 |
| `game_winlost` | ròng của ván: trả − cược (không gồm suất hũ: suất hũ là dòng "Nổ hũ" riêng ở Lịch sử chơi, `THIET-KE-HU.md` §6) | > 0 ⇒ "+…" và Win (hoặc Jackpot khi 4 bi cùng cửa), còn lại Lose (IBH:84-97) |
| `game_ticket_status` | `Win` / `Lose` theo dấu; huỷ-hoàn: `REFUND` | `REFUND` ⇒ "-" (IBH:78-83) |
| `game_your_bet` | **chuỗi** JSON `{"sid", "rs": {"d"}, "bs": [{"eid", "b"}], "bse": [vị trí]}`. Huỷ-hoàn: `{"sid", "pBS": [{"eid", "b"}]}`, không `rs` | 4 bi (IBH:53-57, 110-121); chi tiết 8 cửa đọc `b` hoặc `v` (PBD:12-22) |

- `bse` trong lịch sử là **vị trí bi 0..3** mang X2 (bi i dừng trên ô X2), không phải id 0..31: client dùng phần tử làm chỉ số
  `listIconBonus[t[e]]` (IBH:101-108), mảng 4 nút đè đúng 4 bi [ĐO trước: prefab `_frompack/ItemBetHistory8Gate.prefab`]. Id 0..31 ⇒
  TypeError.
- `amount_after`: không gửi (như C7a).

## 11. Ô sảnh và bảng hũ sảnh

**Ô sảnh** — `THIET-KE-SANH-DOI-B.md` §2.3:
- Hitclub: phát **ô đóng gói** `vgmn_99` (`_frompack/configLobby.json`: `type: "None"`, `icon: "icon lobby 3"`, `anim: "batmon"`,
  `nodeType: "NodeSpine"`, `jackPotType: "SingleLarge"`) [ĐO]. Vào được game.
- Go88: **bỏ ô** (ô thật thiếu frame `batmon`; sảnh đóng gói Go88 có 47 ô, không có `vgmn_99` [ĐO]) ⇒ chưa vào được game.
  - Bản hợp đồng đầu đề xuất vá V-BM-3 (thêm ô đóng gói dùng spine `icon lobby 2`/`batmon` có sẵn).
  - **Lead 17/12: không làm V-BM-3.** Sảnh thật dùng khung `batmon` của atlas 3.27, một trong 12 khung mới của 3.27. Gói client X đưa cả
    12 khung vào atlas 3.26 của hai client. Khi bản đó phát hành, server gửi nguyên văn ô thật `vgmn_99`; phần server đó do làn client
    làm. Làn này không sửa bản sao sảnh. Câu 9.

**Nhãn hũ trên ô sảnh** (chủ chốt 26/12, thay câu 10): bảng nhãn gốc của client không có `vgmn_99` (`gameIdMapping`, JCM:8). Profile gửi
`jackpotConfig` = nguyên bảng gốc của client và thêm `vgmn_99` → 99 (`Dialects/SimmsJson/Lobby/jackpotConfig.json`). Client gộp **nông**
(`getJackpotConfig`, JCM:171-175) nên cả `gameIdMapping` lẫn `jackpots` phải gửi đủ, thiếu game nào thì game đó mất nhãn; `sorts` không gửi.
Số lấy từ dòng `{gid: 99, …}` của khung `10000` dưới đây. Kiểm trên client Hitclub thật: `e2e/genb-batmon-flow.mjs`.

**Bảng hũ sảnh** (khung `10000`, `{gid, b, aid, J}`): Hitclub có dòng `{gameIdJackpot: "99", mucCuoc: ""}` (`hitclub.capturedLobby.json`
`mucCuocJackpots`); JCT:39-47 khớp `gid.toString() == "99"` và `mucCuoc ""` khớp mọi `b` ⇒ hũ bật thì thêm dòng `{gid: 99, b: 0, aid: 1,
J}` vào `10000` (như Aviator, `HOP-DONG-AVIATOR.md` §8). Go88 không có dòng 99 ⇒ không hiện gì thêm.

## 12. Lỗi sẵn của client

| # | Lỗi | Dòng | Xử lý |
|---|---|---|---|
| BM1 | `htr` rỗng ⇒ `t.htr[-1].d` TypeError khi vào game | EGC:432-435 | Server: không gửi `htr` khi chưa có ván nào. Không vá |
| BM2 | `jpl` rỗng (chưa nổ lần nào, hoặc hũ tắt) ⇒ không `hideLoading`, vòng chờ treo 20 s | EGC:374-375; CPM:208-230 | Vá **V-BM-2**: `jpl` rỗng ⇒ `hideLoading()` và báo "Không tìm thấy dữ liệu" (`NoDataFound`, CSV:17). Chờ gói |
| BM3 | "Đặt lại" / "x2" gửi `6010` ở mọi pha (chỉ kiểm khi danh sách rỗng) | EGC:1007-1038 | Server từ chối "Đã hết thời gian đặt cược." Không vá |
| BM4 | `U8.ConvertArrayToFrequencyGateId` **sửa mảng đầu vào** (id → cửa) | U8:10-15; EGC:782, 942 | Không ảnh hưởng dây (client dùng mảng sau khi đã vẽ bánh). Không vá |
| BM5 | Go88 thiếu ô sảnh | mục 11 | Không vá ô: gói client X thêm khung `batmon` vào atlas; làn client gửi ô thật (câu 9) |
| BM6 | WaitingForSpin không tắt cờ số dư ⇒ `317` của quyết toán tới trước `6006` làm nhãn chạy sớm ~10 s (mục 9) | EGC:743-746, 749, 730-742 | Vá **V-BM-4**: tắt cờ ở WaitingForSpin, bật lại ở Betting (như 3012). Gói client sau gói X |

## 13. Không có bản Sunwin

Họ mới: Sunwin không có Bát Môn (`docs/KE-HOACH-DON-SUNWIN.md` §10: "Làm Bát Môn/Tam Hoa thì mẫu là Bầu Cua Bonus 3012"). Không chép mã
họ nào; dựng theo khuôn 3012 (host, dây, người kể) và Keno 2415 (bảng họ mới, kho ván). Không sửa mã 3012.

## 14. Hitclub khác gì

Dây: **không khác** (mục 0). Chỉ khác ngoài `T058`:
- MCH: `T643/MessageCardGameHandler.ts`, `EIGHT_GATE` :172.
- MGN: `onReceiveMessageMiniGame` :889, `onErrorMessage` :942 (Go88 :894, :947).
- CPM: `T642/CommonPrefabsManager.ts`, `showLoading` :209 (Go88 `T641` :208).
- `convertTimeToString`: `T024/GameUtils.ts:838` (Go88 :900), thêm tham số ngăn cách mặc định `-`, cùng định dạng.
- Ô sảnh: Hitclub có ô đóng gói, Go88 không (mục 11). Bảng hũ sảnh: Hitclub có dòng 99, Go88 không.

## 15. Việc phải làm

Server — kế hoạch lead gốc duyệt 2026-12-17 (mã chuẩn 601; migration V750–V759; mốc EF 20261222010000 … 20261222090000). Mỗi bước có phép
kiểm và đột biến; chi tiết ở tin gửi lead và `docs/NHAT-KY.md` khi làm:
1. **Luật thuần** `Games.BatMon` (dự án mới, tầng họ; một bản ⇒ chưa có thư mục bản, CLAUDE.md §2): bi, cửa, rút 4 bánh bỏ mẫu nổ, rút
   X2 theo bảng đã duyệt, bảng trả, mẫu nổ, `AutoLose.Worst`. Bài vét cạn ra đúng các phân số mục 2.
2. **Migration** V750 (bảng họ, AK 77, RK 39, công tắc 601 ĐÓNG, lease, `game.jackpot_pool` 601, `CHECK`, trigger chỉ khẳng định, quyền
   cột). Không cần V751 (validate): bảng mới tạo rỗng, mọi `CHECK` hiệu lực ngay, không có `NOT VALID` nào phải kiểm lại.
3. **Kho ván**: mở, cược (khoá `request_id`), đóng (X2, cần gạt, hũ), quyết toán, huỷ-hoàn; lease theo epoch; trên PostgreSQL thật.
4. **Host + dây đời B**: khối cắm, lịch mục 4, lệnh mục 5, khung mục 6, `317` có thể trước `6006` (mục 9, e2e ghi thứ tự), bài không
   lộ (mục 7); cắm plugin `eightGatesPlugin` → 601 ở chỗ cắm của game cổng; dòng `10000`.
5. **REST**: nhánh `vgmn_99` ở C7a, C7c.
6. **Admin**: trang Bát Môn (theo mẫu `SunRong.tsx`): đặt kết quả, nổ hũ, xem ván; gid 601 vào `AutoLose.tsx`.
7. **Đối soát**: bộ của họ vào `ReconciliationCatalog` và các chỗ liệt kê bảng ván; tính lại tiền từ kết quả + X2.
8. e2e `genb-local`; tài liệu (dòng 601 ở `../README.md` §5, `THUAT-NGU.md`, `VA-CLIENT.md` Chờ gói, `NHAT-KY.md`).

Client (hàng "Chờ gói" của `VA-CLIENT.md` hai cổng; làn client áp trong gói X): V-BM-2 (`jpl` rỗng), đặc tả đã gửi lead 17/12. Ô sảnh Go88:
khung `batmon` trong gói X (câu 9). V-BM-4 (cờ số dư ở WaitingForSpin, mục 9): gói client sau gói X.

Kiểm đầu–cuối trên client thật (CLAUDE.md §4), Go88 và Hitclub: mỗi lệnh mục 5; mỗi khung mục 6; đăng ký lúc gS 2 trước và sau khi đóng,
gS 3; một ván thắng có X2; một ván nổ hũ; lịch sử cược, xếp hạng, danh sách người chơi, chat, lịch sử hũ.

## 16. Câu hỏi cho lead cổng

Lead gốc trả lời 17/12 ("Lead DUYỆT hợp đồng + kế hoạch Bát Môn (5001, nay 601), B1–B8"):

1. **Mã chuẩn 5001** (phiếu cấp): ghi dòng ở `../README.md` §5 trong commit đầu tiên có mã. — **Lead đổi sang 601** (họ mới lấy số
   601–999: mã ≥ 4096 không có số bể `PoolNumber.MostGames`, mã > 4700 không có phòng nhà `HouseRoomId.LastGameId`; `../README.md` §5).
2. **Bảng X2**: C, A hay B (mục 2)? — **Lead: A**, một X2 mỗi bánh; vét cạn ghim phân số. **Lead 26/12:**
   3 bánh trả ×5 theo bảng client in trên bàn, thay ×4 ⇒ 1149/1168 (mục 2).
3. **Số hũ**: mầm 50.000.000 · góp 100 phần vạn · không trần (mục 8.4)? — **Lead: như đề xuất**, ghi ở V750; chủ đổi thì một V sau.
4. **Nhịp**: cược 25 s (server đóng ở 22 s cùng lúc client khoá, X2 hiện 3 s), quay 10 s + kết quả 8 s ⇒ 43 s một ván; ván nổ thêm 5 s
   (mục 4)? — **Lead: 43 s (ván nổ 48 s).**
5. **`6010` trả bằng một khung `6002`** (đủ 8 cửa, cộng dồn), không gửi khung `6010` (mục 6.2)? — **Lead: có**, theo client.
6. **`wm` gồm vốn và gồm suất hũ** (mục 6.6); lịch sử cược không gồm suất hũ (mục 10)? — **Lead: có**, theo client.
7. **Không đuổi khỏi bàn**: không bao giờ gửi `6021` (mục 6.11)? — **Lead: đồng ý.**
8. **Không bàn ảo, không bot chat**? — Lead 17/12: đồng ý. **Chủ 26/12: bật cả hai** (mục 8.5).
9. **Ô sảnh Go88**: vá V-BM-3? — **Lead: không.** Khung `batmon` vào gói client X; làn client gửi ô thật khi bản đó phát hành; làn này chỉ
   thêm dòng `10000` `{gid: 99, b: 0, aid: 1, J}` (mục 11).
10. **Nhãn hũ trên ô sảnh**: để tĩnh? — Lead 17/12: tĩnh. **26/12: số thật** (mục 11).
11. **Vá client** V-BM-2 (`jpl` rỗng treo 20 s)? — **Lead: vào gói client X.** Đặc tả ở `VA-CLIENT.md` hai cổng, đã gửi lead 17/12.
12. **Mức cược**: tối thiểu 1.000, trần 100 tr mỗi cửa mỗi người mỗi ván? — **Lead: đồng ý.**
13. **AK 77 `BatMonRoundEscrow`, RK 39 `BatMonRound`**? — **Lead: còn trống trên main** (cuối là AK 76, RK 38); lead kiểm lại lúc gộp.
14. **FAQ** rỗng? — **Lead: đồng ý.** Thay ngày 26/12: hai trang ảnh, bật lúc phát hành gói vá FAQ-1 (mục 10).
15. **Chat** như Tài Xỉu, nhịp 3 tin / 5 s? — **Lead: đồng ý.**
16. **Admin đặt X2**: không? — **Lead: đồng ý**; nhưng đặt kết quả 4 bánh vẫn tính đúng X2 đã rút, auto thua dùng `Worst` khi đã biết X2
    (mục 8.3).
