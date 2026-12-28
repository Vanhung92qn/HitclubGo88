# Hợp đồng dây — Tam Hoa đời B (Go88, Hitclub; gid client 89, lối vào `vgmn_89`; mã chuẩn 602)

Ngày: 2026-12-17 · Trạng thái: **lead gốc duyệt 17/12** (làn Bát Môn + Tam Hoa, phiếu lead gốc 2026-12-17), câu trả lời ở mục 16. Hàm
băm SHA-256 (mục 7), cam kết kiểu A có dấu ván lái (mục 7, 8.2), hệ số 2,94 (mục 2), nhịp mặc định client (mục 4), hũ như đề xuất
(mục 8.4): lead chốt vì client không có ảnh luật. Mã server xong, gồm khách ảo và chat ảo (mục 8.5).

**Mã nguồn client thắng phiếu** (CLAUDE.md §5): phiếu làn ghi "MD5", client gọi chuỗi là SHA256 và mock gửi 64 hex (mục 7) ⇒ "MD5" của
phiếu là tóm tắt sai. Hàm băm là SHA-256; **tên ô dây vẫn là `md5`**, không đổi một ký tự (`t.md5` ở DWC:335, 368).

Mục lục: 0 Phép đo hai cổng · 1 Luật và quyết định · 2 Bảng trả · 3 Socket và định tuyến · 4 Vòng đời ván và nhịp ·
5 Lệnh lên · 6 Khung xuống · 7 Chuỗi cam kết và không lộ · 8 Tiền và hũ · 9 Số dư · 10 REST và cấu hình · 11 Ô sảnh và bảng hũ sảnh ·
12 Lỗi sẵn của client và vá · 13 Không có bản Sunwin · 14 Hitclub khác gì · 15 Việc phải làm · 16 Câu hỏi cho lead cổng

**Nguồn** (đọc ngày 2026-12-17):
- Go88: repo client, nhánh `portal/go88-m1`, HEAD `cea147504`;
- Hitclub: repo client, nhánh `portal/hitclub-m1`, HEAD `7800956ec`;
- backend `main` `4ce222654` (Bát Môn 601 đã gộp).

Ký hiệu như [`HOP-DONG-BAT-MON.md`](HOP-DONG-BAT-MON.md):
- **[ĐỌC]** — người lập mở đúng dòng đó ngày 2026-12-17. Dòng dẫn không gắn ký hiệu là [ĐỌC];
- **[ĐO]** — chạy lệnh hay tính bằng máy; lệnh hoặc kết quả ghi ngay đó;
- **[SUY]** — rút từ dòng đã đọc, chưa kiểm bằng client chạy thật;
- **[ĐỊNH NGHĨA]** — client không quy định; hợp đồng đề xuất, lead cổng duyệt.

Tài liệu liên quan:
- khuôn: [`HOP-DONG-BAT-MON.md`](HOP-DONG-BAT-MON.md) (cùng làn, cùng socket mini, cùng kiểu ván theo nhịp) và
  [`HOP-DONG-BAU-CUA-BONUS.md`](HOP-DONG-BAU-CUA-BONUS.md) (mẫu dựng theo phiếu);
- chuỗi cam kết: [`HOP-DONG-TAI-XIU-MD5.md`](HOP-DONG-TAI-XIU-MD5.md) §5–§6 (2100), [`HOP-DONG-LO-DE.md`](HOP-DONG-LO-DE.md) §7 (2303);
- hũ: [`../../THIET-KE-HU.md`](../../THIET-KE-HU.md) (Mô hình A bản 2; checklist §12); cần gạt admin:
  [`../../THIET-KE-ADMIN-CAN-THIEP.md`](../../THIET-KE-ADMIN-CAN-THIEP.md) §3; sảnh: [`../THIET-KE-SANH-DOI-B.md`](../THIET-KE-SANH-DOI-B.md).

Viết tắt. Mã game nằm ở hai chỗ, **cùng đường, cùng số dòng ở hai client** (mục 0): `assets/scripts/T05x/` và
`assets/subgames/dynastywheel/scripts/T05x/` (viết `DW/T05x/…`).

| Viết tắt | Tệp (cả hai client) |
|---|---|
| DWC · DRH · DMS | `T053/DWController.ts` · `T053/DWRequestHandler.ts` · `T053/DWMessage.ts` |
| DMD · DCB · DWW | `T053/DWMD5.ts` · `T053/DWCountDownBar.ts` · `T053/DWWheelController.ts` |
| DBM · DBI · DCF | `T051/DWBetMoneyInfo.ts` · `DW/T051/DWBetItem.ts` · `DW/T053/DWConfig.ts` |
| DCC · DSJ · DUT | `DW/T053/DWChatController.ts` · `T055/DWSlotJackpot.ts` · `T053/DWUtils.ts` |
| DLH · DLI · DJW | `T054/DWPopupLSH.ts` · `DW/T054/DWLSHItem.ts` · `DW/T054/DWJPWinPlayer.ts` |
| DPL · DPI · DMM · DPM | `T057/DWPopupPlayerList.ts` · `DW/T057/DWPopupPlayerListItem.ts` · `DW/T057/DWMainMenu.ts` · `T057/DWPopupManager.ts` |
| DBX · DXI · DHI · DLC | `T056/DWPopupBXH.ts` · `T056/DWBXHItem.ts` · `DW/T052/DWBetHistoryItem.ts` · `T052/DWPopupLSC.ts` |
| DSC · DPS · DFQ | `T054/DWSoiCauController.ts` · `T057/DWPopupSoiCau.ts` · `T057/DWPopupFAQRemote.ts` |
| CSV · FIRE | `assets/subgames/dynastywheel/_frompack/Localization_DW.csv` · `assets/subgames/dynastywheel/DynastyWheel/TamHoa.fire` |
| CHD · SLC · SRH · PFR | `T063/ChatDialog.ts` · `T075/SlotLSCView.ts` · `T075/SlotRequestHandle.ts` · `T616/PopupFAQRemote.ts` (cùng dòng ở hai client) |
| RMC · GPM · MGN | `T607/RMCAppInfoConfig.ts` · `T606/GamePlayManager.ts` · `T589/MiniGameNode.ts` — Hitclub khác dòng ở GPM, MGN (mục 14) |
| MCH · CGR | `T642/MessageCardGameHandler.ts` · `T642/CardGameCommonRequest.ts` — Hitclub ở `T643/` (mục 14) |

## 0. Phép đo hai cổng (chạy lại được)

Chạy ở thư mục chứa hai bản checkout, `G` = Go88, `H` = Hitclub:

```bash
n=0; k=0
for f in $(cd $G && find assets -name 'DW*.ts' | sort); do n=$((n+1))
  cmp -s <(sed -E 's/T[0-9]{3}/T###/g' $G/$f) <(sed -E 's/T[0-9]{3}/T###/g' $H/$f) || { k=$((k+1)); echo "KHÁC $f"; }
done; echo "đã so $n tệp, $k khác"
```

Kết quả ngày 2026-12-17 [ĐO]:
- Mã game: **41 tệp `DW*.ts`, 0 khác** sau chuẩn hoá. Phép đo có thấy dữ liệu: so thô thì **19 tệp khác** (chỉ khác đường import
  `T###`). Không tệp nào chỉ có ở một bên.
- Bundle `assets/subgames/dynastywheel` (mọi tệp trừ `.meta`, cùng phép chuẩn hoá): **49 tệp, 4 khác**, không cái nào chạm dây:
  - `DW_PopupBXH.prefab`, `DW_PopupLSH.prefab`, `contentLshDW.prefab`: toạ độ, tên node gốc, `fileId` và liên kết prefab con;
  - `Localization_DW.csv`: dấu cách cuối dòng 13.
- Thuộc tính dây trong prefab giống nhau: `numItemPerPage` của lịch sử cược 6, lịch sử hũ 1, danh sách người chơi 24 (mục 6, 10).

⇒ Dây Tam Hoa của hai client **giống hệt**; mọi dòng dẫn ở đây đúng cho cả hai.

Ngoài bundle [ĐO]:
- Hằng: `GAME.TAM_HOA = 89` (MCH:124), `GAMEID.TAM_HOA = "vgmn_89"` (MCH:197); Hitclub `T643/…`:118, :180.
- Bundle: `"TamHoa": "dynastywheel"` (`assets/scripts/_bundle/GameBundleConfig.ts:82`, cả hai).
- Mã lệnh 11000–11023: ngoài các tệp `DW*` không tệp `.ts` nào của hai client dùng [ĐO: `grep -E '\b(11e3|1100[0-9]|1101[0-9]|1102[0-3])\b'`
  trên `assets/scripts`, `assets/subgames`, bỏ `DW*`: rỗng] ⇒ không va lệnh game khác.

## 1. Luật và quyết định

**Quyết định của chủ** cho luật nói chung (nguyên văn phiếu làn): "Ảnh luật trong client có thì bắt buộc theo đúng; không có thì đề
xuất, lead chốt."

**Ảnh luật trong client: không có** [ĐO]:
- nút luật ⇒ `PopupFAQRemote` với `setGameID("tamhoa")` (DPM:62-67; DMM:21-25): nội dung tải từ xa, client không mang chữ luật;
- CSV có 16 khoá, không khoá nào nói hệ số hay luật (CSV:2-17).

⇒ Luật dưới đây rút từ mã client, phần client không quy định là [ĐỊNH NGHĨA]:

| Điều | Client | Server |
|---|---|---|
| Bánh, cửa | Một bánh, ba cửa: `eid` 1 Đỏ · 2 Xanh lá · 3 Xanh dương (FIRE: `betId` của nút `Red`/`Green`/`Blue`, comp 408, 411, 414; `lsBetMoneyInfo` = [Red, Green, Blue] dùng chỉ số `eid − 1`, DWC:389, 469). Tên: 1 Ngô · 2 Thục · 3 Ngụy (DHI:105-121; CSV:10-12) | Cửa 1..3, một chỗ ở dây |
| Kết quả | `rs` ∈ {1, 2, 3}: kim dừng ở ô màu đó — 1 đỏ (góc 302..423), 2 xanh lá (183..301), 3 xanh dương (64..182) (DWW:6-8, 87-96, 103-116). Góc trong ô lấy theo `sid` (`seededRandomInt`), chỉ là hình. `rs` ngoài 1..3 ⇒ `highlightsAnim[e − 1]` TypeError (DWW:146) | Rút đều 1..3 (RNG mật mã), cam kết lúc mở (mục 7) |
| Thắng | Client không tính tiền: hiện `"X" + od` ở từng cửa (DBM:48-56), tiền thắng do server gửi (`p.wm`, DWC:460-462) | Mục 2 |
| Hũ | Nhãn hũ (`tJpV`, `JNV`, DWC:305, 329, 502, 507), slot mini 4 cột (`jpR`, DSJ:16-32), màn chúc mừng theo màu `rs` (DWC:732-763), lịch sử hũ `11011` (DLH, DLI) | Mục 8.4 |
| Phỉnh | Nhóm G0: `1K · 5K · 10K · 100K · 500K · 1 tr · 5 tr · 10 tr · 50 tr`, mặc định thứ 3 (10K); nhóm khác `1 · 5 · 10 · … · 50K` (DCF:10-24). Cổng rơi vào G0 sau vá V-TH-1 (mục 12) | Tối thiểu 1.000, bội 1.000, trần 100 tr mỗi cửa mỗi người mỗi ván [ĐỊNH NGHĨA; câu 5] |

## 2. Bảng trả (lead chốt 2,94)

Client nhận hệ số từ server ở `11006` (`rs.b[].od`, DWC:467-474) và chỉ hiện nó: `od ≤ 0` ẩn, còn lại `"X" + Number(od.toFixed(2))`
(DBM:48-56). Ba ô gần bằng nhau (121°, 118°, 118°, DWW:6-8) và kết quả rút đều ⇒ mỗi cửa thắng với xác suất 1/3.

[ĐỊNH NGHĨA; câu 3] Cửa thắng trả `cược × od` (gồm vốn), hai cửa thua trả 0 (`od: 0`, client ẩn). RTP = `od / 3`:

| `od` | RTP | Ghi chú |
|---|---|---|
| **2,94** | **98/100 = 49/50** | **Lead chốt** (câu 3): bằng Tài Xỉu (98 %), gần Bát Môn (97,69 %) |
| 2,91 | 97/100 | Không chọn |
| 2,88 | 96/100 | Không chọn |

- Tiền là số nguyên: `od` lưu dạng phần trăm (`294`), trả = `cược × 294 / 100`. Cược bội 1.000 (câu 5) ⇒ phép chia luôn chẵn, không
  có phần dư phải đặt tên (CLAUDE.md quy tắc 8).
- Trả lớn nhất (quy tắc 13), tính bằng số nguyên:
  - một cửa: 100.000.000 × 294 / 100 = **294.000.000**;
  - một người một ván (chỉ một cửa thắng): 294.000.000;
  - cả bàn (mọi người cược trần cùng cửa): 294.000.000 × số người — với 10^6 người vẫn là 2,94 × 10^14 < 2^53 − 1 = 9.007.199.254.740.991;
  - phép nhân trung gian `cược × 294` lớn nhất 2,94 × 10^10, trong `long`.
- Hệ số là **một hằng** của luật; bài kiểm ghim RTP đúng phân số, đột biến đổi hằng phải đỏ.
- Cược cả ba cửa cùng số tiền thì luôn mất 2 % — đúng luật, không chặn.

## 3. Socket và định tuyến

- Socket mini, JSON, như Bát Môn (`HOP-DONG-BAT-MON.md` §3). Lên: `["6","MiniGame","dynastyWheelPlugin",{cmd,…}]` (DRH:13-71).
  Xuống: `[5,{cmd,…}]`.
- Mọi khung xuống qua `MiniGameNode.onReceiveMessageMiniGame` (MGN:894-913) rồi sự kiện `WS_RECIEVE_MINIGAME_MESSAGE`; DWC nghe sự kiện
  đó (DWC:171) và lọc theo `cmd` (DWC:183-247).
- Định tuyến server: (zone `MiniGame`, plugin `dynastyWheelPlugin`) → mã chuẩn 602, không theo `cmd` (CLAUDE.md §8).
- Khung `[5,{cmd: 1, c: 3006, gId: 89}]` đưa client về sảnh (DWC:185) — dùng khi game bị đóng bằng công tắc, như cách Bát Môn báo game đóng.

## 4. Vòng đời ván và nhịp

`gS` của `11000` (DWC:311-350): **2** nhận cược, **3** kết quả; giá trị khác chỉ ẩn màn thắng (DWC:346-349) ⇒ ta gửi **1** khi không có ván
nào đang chơi: trước ván đầu, sau ván huỷ-hoàn, khoảnh khắc giữa lúc một ván hết và ván kế mở [ĐỊNH NGHĨA, như Bát Môn].

Đồng hồ client:
- `11005` ⇒ thanh đếm `timeForBet` = `tFB/1000` (lấy ở `11000` gần nhất, DWC:264; mặc định 15 s, DWC:114). Còn ≤ `tFD/1000` (mặc định
  5 s, DWC:115, 265) ⇒ `noMoreBet`: "Ngừng nhận cược", khoá nút cược, tắt cờ số dư (DCB:87-94; DWC:370-374, 719-723). Client **tự
  khoá** ở T + `tFB` − `tFD`.
- `11006` ⇒ dừng thanh đếm, bật đồng hồ kết quả `tFP/1000` (mặc định 28 s, DWC:129, 448-453), quay bánh: 3 + 5 + 6 = **14 s** rồi hiện
  chuỗi kết quả và slot hũ (DWW:128-163; DWC:487-494), thêm 0,3 + 1,7 + 2,2 = 4,2 s rồi bảng soi cầu và tiền thắng (DWW:164-203;
  DWC:495-508; DWC:681 thêm 0,5 s). Ván có suất hũ: màn chúc mừng 1,5 + 0,5 + 3 + 3 + 0,2 = 8,2 s trước tiền thắng (DWC:497-504, 738-762).
  ⇒ tiền thắng hiện ở ≈ `11006` + 18,7 s, ván có hũ ≈ + 26,9 s < 28 s [SUY: cộng các `delayTime`, chưa đo trên client chạy].
- `11005` tới sớm thì cắt màn kết quả (`hideWinMoney`, `hideJackpotCongrats`, DWC:363-365) ⇒ quãng `11006` → `11005` ≥ `tFP`.

Nhịp [ĐỊNH NGHĨA; câu 4 — **lead chốt mặc định của client**]: `tFB` 15 s (`timeForBet = 15`, DWC:114), `tFD` 5 s (`timeForDeny = 5`,
DWC:115), `tFP` 28 s (`timePayOut = 28`, DWC:129; mock kết quả của client cũng gửi `tFP: 28e3`, DWC:440) ⇒ **43 s** một ván. Mốc T là
lúc gửi `11005`:

| Mốc | Server | Client |
|---|---|---|
| T | **Mở** ván (một giao dịch): rút kết quả, sinh khoá, ghi cam kết (mục 7). Sau `COMMIT` gửi `11005 {sid, md5}` | Đếm 15 s, nhận cược |
| T + 10 s | **Đóng** (một giao dịch): ngừng nhận cược; cần gạt (mục 8.3); rút `jpR` | Đã tự khoá ở T + 10 s |
| T + 15 s | Nếu nổ: trả suất hũ người thật (giao dịch riêng, `THIET-KE-HU.md` §6). **Quyết toán** một giao dịch; sau `COMMIT` gửi `11006` cho từng người | Thanh đếm về 0; quay 14 s, hiện kết quả |
| T + 43 s | Ván kế: `11005` | Ván mới |

- Phương án không chọn: `tFB` 25 s (cược 20 s, ván 53 s). Chỉ khác hằng, không khác mã.
- Đóng ở T + `tFB` − `tFD`, đúng lúc client tự khoá: cược tới sau đó bị từ chối "Đã hết thời gian đặt cược." (mục 6.9).
- Quyết toán ở T + `tFB` (lúc thanh đếm về 0) chứ không lúc đóng: `11006` mang tiền thắng nên chỉ gửi sau `COMMIT` (CLAUDE.md quy tắc 19),
  và lịch sử cược (REST) không thấy ván trước lúc bánh quay [ĐỊNH NGHĨA].
- Ván huỷ-hoàn (sự cố): khung lỗi "Phiên #`sid` đã bị huỷ do sự cố máy chủ. Tiền cược đã được hoàn lại." cho người có cược, rồi `11005` ván
  mới (như Bát Môn).

## 5. Lệnh lên (`["6","MiniGame","dynastyWheelPlugin",{…}]`)

| `cmd` | Thân | Gửi khi | Server |
|---|---|---|---|
| 11000 | `{}` | Vào game (DWC:175-178); trở lại tab sau quãng ngắn (DWC:636-639; lâu hơn thì về sảnh, :640-644); socket mini đăng nhập lại (DWC:651-653) (DRH:19-24) | Đăng ký nghe; trả `11000` (mục 6.1) |
| 11001 | `{}` | Rời tab (DWC:646-650), rời game (DWC:780-781) (DRH:41-47) | Thôi gửi khung. Không trả lời |
| 11002 | `{b, aid: 1, eid}` | Bấm cửa: `b` = phỉnh đang chọn, **cộng thêm** (DBI:21-31). **Không có `sid`**: `betting(t, e, i)` bỏ tham số `e` (DRH:25-33). Client chặn khi chưa cho cược hoặc phỉnh > số dư (DBI:22-28) | Cược vào ván **đang nhận cược**; không có ván đang nhận ⇒ "Đã hết thời gian đặt cược." Nhận ⇒ `11002` (mục 6.2); từ chối ⇒ khung lỗi |
| 11010 | `{b: [{eid, v}], sid, aid: 1, iRB: false}` | "Đặt lại" (cược ván trước, DWC:592-607) hoặc "Gấp đôi" (gửi lại đúng cược ván này, DWC:608-628); cả hai chỉ khi client cho cược (DRH:48-57) | `sid` phải là ván đang nhận cược, không thì "Đã hết thời gian đặt cược."; nhận hay từ chối **cả lệnh**. Nhận ⇒ **một khung `11002`** (mục 6.2; câu 8) |
| 11008 | `{mgs}` | Gửi chat (DCC:113-118; DRH:34-40) | Luật chat socket mini như Bát Môn (độ dài, lọc chữ, nhịp 3 tin / 5 s ⇒ "Bạn đang chat quá nhanh"). Gửi `11008` cho mọi người đang nghe, kể cả người gửi |
| 11011 | `{}` | Nút lịch sử hũ (DMM:31-36; DRH:58-63) | Trả `11011` (mục 6.7) |
| 11016 | `{pS: 25, pI}` | Danh sách người chơi, trang `pI` từ 0 (DMM:37-42; DPL:49-68; DRH:64-71) | Trả `11016`, mỗi trang 24 người (mục 6.6) |

`aid`, `iRB`: đọc và bỏ qua. Mọi `11002`, `11010` đều có trả lời (nhận hoặc khung lỗi), không bao giờ im lặng.

## 6. Khung xuống (`[5,{cmd,…}]`)

Quy ước chung [ĐỊNH NGHĨA, theo client]:
- `sid` là **số**, tăng **đúng 1** mỗi ván: `11000` so `t.sid − SessionID > 1` để xoá cược ván trước (DWC:271-276); "Đặt lại" gửi lại
  `SessionID` (DWC:599) ⇒ `sid` = số đếm ván của game (cột `counter`, như Bát Môn).
- `eid` và `rs` là **số**: lịch sử cược so bằng `switch` (DHI:105-121), bánh so bằng `===` (DWW:87-96).
- Tiền là số nguyên.

### 6.1 `11000` — ảnh chụp cho người vừa đăng ký (DWC:260-359)

| Ô | Khi | Nghĩa, dòng đọc |
|---|---|---|
| `sid` | luôn | Ván hiện tại (DWC:277) |
| `gS` | luôn | 2 / 3 / 1 (mục 4) |
| `rmT` | luôn | gS 2: ms còn tới T + `tFB`; ≤ `tFD` ⇒ khoá ngay (DWC:336-342; DCB:87-94). gS 3: ms còn tới `11005` kế (DWC:324-326). gS 1: 0 |
| `tFB`, `tFD` | luôn | 15000, 5000 (DWC:264-265, 269). Thiếu ⇒ `NaN` ở thanh đếm |
| `p` | **luôn** | `{b: [{eid, v}]}` cược của mình trong ván, **khoá `v`** (DWC:289-302); gS 3 thêm `wm`, `jpV` (DWC:312-317). `t.p.b` đọc không kiểm (DWC:303): thiếu `p` ⇒ TypeError |
| `md5` | gS 2 | Chuỗi băm cam kết (DWC:335; mục 7). Thiếu ⇒ `t.length` TypeError (DMD:57) |
| `rs` | gS 3 | `{e: [rs], t, rs, pc, bm}`: `t` chuỗi kết quả (DWC:321), `rs` 1..3 (DWC:327), `pc`, `bm` tổng người, tổng tiền cược của ván (DWC:328, 394-398), `e` client lưu mà không dùng (DWC:319) |
| `jpR` | gS 3 | 4 số 1..4 của slot hũ (DWC:323; DSJ:25-32) |
| `tJpV` | luôn | Số hũ đang hiện (DWC:305; mục 8.4) |
| `JNV` | gS 3 | Số hũ sau ván (DWC:329) |
| `htr` | khi có ván cũ | `[{rs, sid}]` **cũ trước**, 100 ván gần nhất (mục 6.8) |
| `cH` | **luôn** | Mảng khung chat gần nhất (`{uid, fu, mgs}`, mục 6.5); thiếu ⇒ `historyChats.push` TypeError ở tin đầu (DCC:126-137) |

`tfS` (DWC:266-268), `tTU` (DWC:355 → `setTotalUserCount` rỗng, DWC:696), `tPs` (DWC:304): không dùng ⇒ không gửi.

### 6.2 Tiền của chính mình: `11002` (chỉ gửi đúng người)

`{cmd: 11002, bs: [{eid, b}]}` đủ **3 cửa**, `b` = tổng mình đã cược ở cửa đó trong ván (cộng dồn).
- `setLastBet` **thay** cược ván này bằng `bs` (bỏ cửa `b = 0`) và `updateMoneyOfMine` **đặt** nhãn (DWC:216-220, 385-393, 654-672;
  DBM:28-33) ⇒ `bs` phải là số cộng dồn, không phải phần vừa thêm.
- Client không có nhánh cho `11010` ⇒ trả lời `11010` bằng một khung `11002` (câu 8, lead đồng ý).

### 6.3 Nhịp cược của bàn: `11007` (gửi mọi người đang nghe)

`{cmd: 11007, tbU, tbM}`: số người đã cược và tổng tiền cược của ván (DWC:213-215, 394-398). Mỗi 1 s trong lúc nhận cược, khi có cược
mới [ĐỊNH NGHĨA]. Client không có số theo từng cửa trước `11006`.

**Một chỗ đọc đám đông** (lead, câu 9): mọi số "của bàn" — `tbU`/`tbM` (`11007`), `rs.b[].v`/`pc` (`11006`), `pc`/`bm` (`11000` gS 3) —
và danh sách người chơi `11016` (mục 6.6) đọc qua **một** giao diện của host (`ITamHoaTableFigures`). Từ 29/12 khách ảo (mục 8.5) được cộng
**ở đúng chỗ đó**, không sửa nghiệp vụ tiền. `11002` (tiền của chính mình, cộng dồn 3 cửa, mục 6.2) đọc DB của người đó, không qua chỗ này:
phần ảo không bao giờ là cược của người thật.

### 6.4 Mở ván `11005` và kết quả `11006`

`11005` (gửi mọi người đang nghe): `{cmd: 11005, sid, md5}` (DWC:360-384). Client gửi `310` lấy số dư (DWC:198-199).

`11006` (gửi **từng người**, sau `COMMIT` của quyết toán; DWC:444-510):

| Ô | Nghĩa | Dòng đọc |
|---|---|---|
| `sid` | Mã ván (khoá cho slot hũ) | DWC:479; DSJ:18 |
| `tFP` | 28000 | DWC:448-450 |
| `rs` | `{e: [rs], rs, t, b: [{eid, od, v, pc}]}` đủ 3 cửa: `od` hệ số (cửa thắng 2,94, cửa thua 0), `v` tổng cược cả bàn ở cửa, `pc` số người cược cửa | DWC:455, 467-474, 478, 487-488 |
| `p` | `{wm, jpV}` của mình: `wm` tiền về ví **gồm vốn**, **không gồm** suất hũ; `jpV` suất hũ. Không cược: `{wm: 0, jpV: 0}` | DWC:459-466; hai số hiện riêng (DWC:497-507, 750-754) |
| `jpR` | 4 số 1..4 (mục 8.4) | DWC:489; DSJ:16-24 |
| `JNV` | Số hũ sau ván (ván thường: đã cộng phần góp; ván nổ: mầm). **Luôn gửi**: thiếu ⇒ nhãn về 0 | DWC:502, 507 |
| `md5` | Chuỗi băm của ván (client không đọc; gửi để soi log) | — |

Mock của client còn có `iJp`, `tJpV`, `tJpV2`, `jpTpIds`, `ps` (DWC:399-443): không dòng nào đọc ⇒ không gửi.

### 6.5 Chat `11008` (gửi mọi người đang nghe)

`{cmd: 11008, uid, fu, mgs}` (CHD:265-281): `uid` **chuỗi**, có ⇒ dòng người chơi, so với `userID` bằng `==` (CHD:516-518); không có ⇒
dòng hệ thống. `fu` tên hiển thị. Tối đa 30 dòng (CHD:20). Biểu tượng: `"<n>" + "Emojjiiin3"` (CHD:8, 203; DCC:79-102). Client không tự
hiện dòng của mình: chỉ vẽ khung tới (DCC:134-137).

### 6.6 Danh sách người chơi `11016` (chỉ gửi người hỏi)

`{cmd: 11016, tC, ps: [{dn, m, a}]}` (DPL:36-44; DPI:19-30): `tC` tổng người đang nghe (gồm mình) và khách ảo của ván, `ps` = trang `pI`,
xếp theo `m` giảm dần [ĐỊNH NGHĨA]; `m` của khách ảo là số bịa (mục 8.5). 🔴 Mỗi trang **24 người**, dù client xin `pS: 25`: client vẽ 24
hàng và đếm số trang theo 24 (`TamHoaWire.MostPerPage`; mục 12, TH3).
`a` = tên khung trong atlas `avarta_592daeaf` (prefab `contentPLayerList.prefab:249-250`) — cùng atlas với Bát
Môn: `Avatar{n − 1}` cho avatar n ∈ 1..60, ngoài khoảng `Avatar0`. Khung không có ⇒ ảnh trống, không lỗi.

### 6.7 Lịch sử hũ `11011` (chỉ gửi người hỏi)

`{cmd: 11011, jpl: [{sid, T, tJpV, rs: [4 số], us: [{u, jpV, tB}]}]}`, mới trước, tối đa 50 lần nổ [ĐỊNH NGHĨA]:
- `T` mili giây epoch (DLI:60 → DUT:33-36, `new Date(Number(t))`); `tJpV` tiền hũ đã nổ (DLI:35); `rs` = `jpR` của ván nổ (DLI:36-40);
  `us` mọi người được chia, client xếp theo `jpV` giảm dần (DLI:41-55): `u` tên hiển thị, `jpV` suất, `tB` cược ở cửa nổ (client
  nhận nhưng không hiện, DJW:13-23).
- Ba ô phần trăm theo màu `rs[0]` 1..3 (DLH:35-56). 1 lần nổ mỗi trang (`DW_PopupLSH.prefab:1781`).
- `jpl` **luôn có**, rỗng được: vòng chờ tắt ở DWC:222, bảng hiện 0 % · 0 % · 100 %. Thiếu `jpl` ⇒ TypeError (DLH:39).

### 6.8 Bảng soi cầu (`htr` của `11000`)

- Bảng chính hiện 13 ván cuối (`DSC:21-38`, node `soicau` có 13 ô [ĐO: đếm FIRE]); popup hiện 98 ván cuối và đếm theo màu (DPS:21-31,
  47-76; `contentNode` 7 hàng × 14 ô [ĐO]).
- Sau mỗi `11006` client `push` ván mới rồi `shift` ván cũ nhất (DWC:477-481): độ dài mảng giữ nguyên như lúc đăng ký.
  ⇒ gửi **100** ván đã quyết toán gần nhất (đủ 98). Chưa có ván nào: không gửi `htr` (mảng mặc định rỗng, DWC:127, 351-354).
- `rs` ngoài 1..3 bị bỏ qua (DSC:29; DPS:58), không lỗi.

### 6.9 Khung lỗi `[5,{cmd: 1, mgs}]`

Quy tắc chung của socket mini: **không gửi `c`** (`HOP-DONG-TREN-DUOI.md` §3.6); MGN:947-972 hiện `mgs` bằng popup. Chữ như Bát Môn
(`HOP-DONG-BAT-MON.md` §6.10):

| Tình huống | Chữ |
|---|---|
| Không có ván đang nhận cược; `11010` có `sid` cũ | "Đã hết thời gian đặt cược." |
| Thiếu tiền | "Số dư không đủ." |
| Dưới mức / không bội 1.000 / quá trần một cửa | "Mức cược tối thiểu là 1.000." / "Cược không hợp lệ" / "Mức cược tối đa mỗi cửa là 100.000.000." |
| Phiên đăng nhập hết | "Phiên đăng nhập đã hết hạn. Vui lòng đăng nhập lại." |
| Quá nhịp / hệ thống bận | "Thao tác quá nhanh, vui lòng thử lại." / "Hệ thống đang bận, vui lòng thử lại." |
| `eid`, số tiền sai dạng | "Cược không hợp lệ" |
| Chat quá nhịp | "Bạn đang chat quá nhanh" |
| Ván huỷ-hoàn | "Phiên #`sid` đã bị huỷ do sự cố máy chủ. Tiền cược đã được hoàn lại." |

### 6.10 Không dùng

- `11020` (`TOP_PLAYERS {tPs, tTU}`): client chỉ gọi `setTotalUserCount` rỗng (DWC:234-237, 696) ⇒ không gửi.
- `11021` (`KICK_USER`, về sảnh với CSV:7), `11023` (`WARNING_KICK_USER`, CSV:17): không bao giờ gửi (như Bát Môn câu 7; câu 9).
- `11022` (`WAITING_FOR_START`): chỉ đưa về sảnh khi người chơi đã bấm thoát (DWC:238-242) ⇒ không gửi.

## 7. Chuỗi cam kết và không lộ

Client gọi chuỗi băm là **SHA256** (CSV:6 "Copy chuỗi SHA256 thành công!"; ảnh tiêu đề `SHA256` của `TamHoa.plist` [ĐỌC]); mock gửi
`md5` 64 hex và `rs.t` = `"<uuid>#<sid>{<rs>}_{<chuỗi ngẫu nhiên>}"` (DWC:429, 439). Client **không tự băm, không tách chuỗi**: chỉ hiện
20 ký tự đầu rồi "…" (DMD:35-77; FIRE:10110-10115 `hMaxchar`, `bMaxchar` 20) và chép cả chuỗi (DMD:83-90). Ô dây vẫn tên `md5`.

[ĐỊNH NGHĨA; câu 1, câu 2 — **lead chốt SHA-256 và phương án A**] theo tiền lệ Tài Xỉu MD5 (`HOP-DONG-TAI-XIU-MD5.md` §5), chỉ đổi hàm
băm cho khớp nhãn của client:
- Chuỗi kết quả `t` = `#<sid>{<rs>}<key>`, ví dụ `#1201{2}aZ09…`; `key` 32 ký tự `0-9A-Za-z`, RNG mật mã lúc mở.
- `md5` = **SHA-256**(`t`), 64 hex chữ thường. Công bố ở `11005` và ảnh chụp gS 2.
- Lúc mở ván: rút `rs`, sinh `key`, ghi `md5` cùng giao dịch mở. DB giữ `CHECK md5 = encode(sha256(convert_to('#' || counter || '{' ||
  drawn || '}' || key, 'UTF8')), 'hex')`: cam kết luôn khớp chính nó.
- Ván không bị lái: `rs.t` của `11006` băm ra đúng `md5` đã công bố.
- Ván bị lái (đặt kết quả, nổ hũ, auto thua — mục 8.3): `rs.t` mang kết quả **hiện** ⇒ không khớp — trừ khi kết quả hiện trùng kết quả rút
  (chuỗi giống hệt, vẫn khớp; ván vẫn mang dấu, xem dòng dưới). Tài Xỉu MD5 2100 làm vậy, chủ đã nhận.
  Phương án không chọn (như Lô Đề 2303): admin chỉ đặt kết quả cho **ván chưa mở**.
- 🔴 **Ván bị lái được ĐÁNH DẤU trong DB**, không suy ra (lead, câu 2): cột `result_source` của ván, do giao dịch đóng ghi cùng kết quả
  hiện — 1 kết quả rút (đã cam kết) · 2 admin đặt · 3 auto thua · 4 nổ hũ. Cần gạt nào quyết kết quả thì ván mang dấu cần gạt đó, kể cả
  khi nó chọn trùng kết quả rút. DB giữ `CHECK`: nguồn 1 ⇒ kết quả hiện = kết quả rút; nguồn 4 ⇔ ván nổ hũ (trigger khẳng định, như
  Bát Môn: hỏi nổ của chính ván đã `popped`).
- **Đối soát "cam kết khớp"**: mọi ván đã quyết toán trong cửa sổ có nguồn 1 phải có `md5` = SHA-256 của `#<counter>{<kết quả HIỆN>}<key>`.
  Chỉ bỏ qua ván có dấu 2, 3, 4. Bài kiểm: một ván lái mà không có dấu (dựng bằng cách gỡ `CHECK` trong DB của bài) ⇒ đối soát **đỏ**;
  đột biến bỏ qua mọi ván, hay so với kết quả rút thay vì kết quả hiện ⇒ bài đó đỏ.

**Không lộ** — kết quả rút lúc mở nằm trong DB suốt pha cược:
- Trước `11006`, không khung nào mang `rs`, `t` hay `key` của ván đang chạy: `11000` gS 2, `11005`, `11007`, `11002` chỉ có `md5`.
- Mọi đường đọc (lịch sử cược, xếp hạng, soi cầu `htr`, lịch sử hũ, người kể, REST) chỉ lấy kết quả / `key` của ván **đã quyết toán**; ván
  sống chỉ lấy `md5`. Mỗi đường một bài, đột biến "đọc ván sống" phải đỏ.
- Cổng cược không đọc kết quả rút. Log không ghi `key`.
- `jpR` rút lúc đóng, chỉ đi ra ở `11006` và gS 3.

## 8. Tiền và hũ

### 8.1 Bảng trả (gồm vốn) [ĐỊNH NGHĨA]

Như mục 2. Phế 0. Lợi thế nhà cái nằm trong hệ số.

### 8.2 Đường tiền (họ mới `TamHoa`, CLAUDE.md §3)

- Họ mới, khuôn bảng của Bát Môn (V750), migration **V790** (bảng họ) và **V792** (hàm admin), mốc EF trong dải `20261223100000`–
  `20261223190000` (lead, câu 15): `game.tamhoa_round` (có `counter` = `sid`, kết quả rút, kết quả hiện, `result_source`, `key`, `md5`,
  `jpR`),
  `game.tamhoa_bet` (`request_id` UNIQUE), `game.tamhoa_round_player`; ký quỹ riêng của họ (AK mới **78 `TamHoaRoundEscrow`**), tham chiếu
  riêng (RK mới **40 `TamHoaRound`**) — câu 10: còn trống trên main `41504660a`, lead kiểm lại lúc gộp.
- Cược: trừ ví, vào ký quỹ ván, một giao dịch. Quyết toán cả ván: **một** giao dịch nhiều bút toán, tổng 0; nhà cái trả phần thắng từ
  `HouseCapital` như Bát Môn.
- `CHECK` ở ván: `rs` ∈ 1..3; `jpR` đúng 4 phần tử 1..4, ván thường không 4 số bằng nhau; chuỗi cam kết (mục 7).
- Đối soát tính lại tiền từ kết quả hiện đã lưu, hệ số viết ngay trong câu SQL, so với `returned` đã lưu (như Bát Môn). Mang theo các bài
  học soát của Bát Môn: `RoundPaid` hai chiều, chốt chia hũ đủ mọi ví trên cửa nổ, cửa sổ `HouseFundWindowOpens` có `game_id`.

### 8.3 Cần gạt của admin (`THIET-KE-ADMIN-CAN-THIEP.md` §3; `THIET-KE-HU.md` §7)

Trong giao dịch đóng, theo thứ tự:
1. **đặt kết quả** (chỉnh cầu) nếu có lệnh: cửa 1..3;
2. không thì **nổ hũ** nếu có lệnh và hũ bật: kết quả = cửa nổ g, `jpR` = `[g, g, g, g]`;
3. không thì **auto thua** (mức % của gid 602, `AutoLose.tsx`): chọn trong 3 kết quả cái giữ cho nhà cái nhiều nhất;
4. không thì kết quả **rút lúc mở** (đã cam kết).

`jpR` ván thường rút lúc đóng: 4 số đều 1..4, rút lại khi 4 số bằng nhau (252 mẫu). Admin không đặt `jpR`. Hàm ask của admin giữ ván
`FOR SHARE` (bài học điểm 4 của Bát Môn).

Trang admin (lead, bước 6): trang **Tam Hoa** chép từ `BatMon.tsx` + `batmon.css` — chính trang đó dựng theo khuôn `SunRong.tsx` +
`sunrong.css` mà bước dọn 2A đã gỡ khỏi repo (`f6603847b`). Đặt kết quả, nổ hũ, xem ván. Auto thua **chỉ** ở trang Auto thua: gid 602 thêm
vào `AutoLose.tsx`, trang Tam Hoa không có ô auto thua.

### 8.4 Hũ (`THIET-KE-HU.md`, Mô hình A bản 2; checklist §12)

- Hũ ảo, ngoài sổ cái, không bao giờ tự nổ (chỉ admin nổ). Dòng `game.jackpot_pool` gid 602 [ĐỊNH NGHĨA; câu 6 — **lead chốt**]: mầm
  **5.000.000** (đúng `jackPotDefault` của mục `vgmn_89` ở ô sảnh thật: `backend/src/Platform.Api/Dialects/SimmsJson/Lobby/
  go88.capturedLobby.json:2276-2277`, `hitclub.capturedLobby.json:2369-2370`), góp **100 phần vạn** tổng cược, không trần.
- Công tắc `Jackpot:Games:602:Enabled` tạo **Tắt**; lead **bật** ở cả hai cổng 27/12/2026 (`&portal-env` của `deploy/compose.portal.yml`;
  game đã mở từ trước đó mà quên bật hũ). 🔴 Bài kiểm hũ chạy với công tắc **BẬT** (tắt thì hũ không
  góp, không nổ: bài xanh mà không chứng minh gì).
- Mẫu nổ = kết quả g và slot `[g, g, g, g]` (màn chúc mừng theo màu `rs`, DWC:739-748; lịch sử hũ chia ba loại theo `rs[0]` 1..3,
  DLH:38-44). Lệnh nổ của admin (cửa g) áp vào ván đang nhận cược.
- Góp và chia tính cả tiền khách ảo đã hiện tới lúc đóng (`JackpotClose`, mục 8.5): hũ lên sau mọi ván, kể cả ván chưa ai thật cược. Chia
  cho mọi người cược cửa g theo tiền cược (`JackpotShares.Split`); suất của khách ảo chỉ hiện ở lịch sử hũ, không một đồng nào ra khỏi nhà
  cái. Không ai, kể cả khách ảo, cược g ⇒ lệnh huỷ (`THIET-KE-HU.md` §4).
- Tiền: suất người thật trả bằng một giao dịch `JackpotPop` (RK 24) từ `HouseCapital`, **trước** giao dịch quyết toán ván.
- Người cược cửa nổ thắng cả tiền ván (`× 2,94`) lẫn suất hũ; `wm` và `jpV` gửi riêng (mục 6.4).
- Số hũ trên dây: `tJpV` (`11000`) và `JNV` (`11006`) **luôn gửi**, kể cả khi hũ tắt (client đọc không kiểm, DWC:305, 502, 507). Giá trị là
  số hũ "đang hiện": giữa lúc trả suất hũ và `11006` vẫn là số trước khi nổ (bài học điểm 3 của Bát Môn, `ReadShownPoolAsync`).

### 8.5 Khách ảo và chat ảo ([`../../THIET-KE-QUAN-LY-BOT.md`](../../THIET-KE-QUAN-LY-BOT.md) §16; 29/12, V1130)

Chỉ để hiển thị: khách ảo không có ví, không dòng cược, không bút toán. Cần gạt của admin (đặt kết quả, auto thua) và số liệu nhà cái chỉ
tính tiền thật. Khuôn chép của Bát Môn (đặt cược, hũ) và Hắc Hồng (chat).
- **Ai**: tên đám đông (`identity.player` loại 3) mà `CrowdNames` chia cho game 602: 300 khách lúc đông nhất, mỗi người ở 15 phút, lên xuống
  theo giờ trong ngày. Danh sách giữ nguyên trong một ván. Tiền hiện ở `11016` do mã suy từ id người đó (200 nghìn tới 2 tỷ, đa số ít tiền),
  trôi chậm trong 10 %, trừ tiền đã đặt trong ván và cộng tiền về khi ván trả.
- **Đặt**: 85 % khách đặt mỗi ván, phần lớn một cửa, số ít hai hoặc ba, bằng phỉnh của bàn, rải trong 90 % đầu giờ cược; mỗi ván có cửa
  đông hơn cửa khác. Kế hoạch gieo từ mã ván và id khách ⇒ mọi host ra cùng một bàn, và **không nhìn** kết quả hay cược của ai.
- **Chat**: câu tự ghép kiểu gõ thật (không dùng câu nhanh có sẵn của client), 600 câu mỗi giờ lúc đông nhất, nói cả khi phòng trống. Một
  phần tư số tên là người hay nói, mỗi người một giọng. Câu đi theo cửa mình đặt, cầu, hũ, thắng thua của chính khách đó; không lặp câu
  trong 60 câu gần nhất. 🔴 Không nói gì về kết quả trước khi bánh dừng (14 s sau `11006`). Chỉ host đang giữ lease nói.
- **Hũ**: `TamHoaVirtualTable.ShownToTheClose` đưa tiền đã hiện lúc đóng vào `CloseAsync`. Host chưa đọc được tên khách thì trả "không biết"
  (`null`): ván đó không góp và không quyết lệnh nổ, tiền ván vẫn chạy; ván sau quyết.
- **Chỉnh**: dòng 602 ở trang admin "Bot & bàn ảo": số khách, thời gian ở, % đặt, nhịp chat, đua top. Trang Tam Hoa hiện khách ảo và tiền ảo
  từng cửa bên cạnh tiền thật (`virtual` của `game.tamhoa_admin_table`, V1131). Công tắc cứng `TamHoa:Bots:Enabled` (compose); tắt thì bàn
  chỉ còn người thật.

## 9. Số dư

Như Bát Môn (`HOP-DONG-BAT-MON.md` §9): server đẩy `[5,{cmd:317, As:{…}}]` trên **socket card** mỗi khi số dư đổi. Client Tam Hoa giữ cờ
`isCanGetREFRESH_MONEY`:
- `11005` bật cờ và gửi `310` (DWC:198-199; CGR:146-154); `noMoreBet` (T + 10 s) tắt cờ (DWC:719-723); `11006` tắt cờ (DWC:207).
- `310`/`317` tới lúc cờ tắt được **cất lại** (DWC:248-258) và vẽ ở `11005` kế (DWC:380-383); màn thắng gọi `refreshMoneyUI` bật cờ và vẽ số
  dư mới (DWC:684; GPM:1001-1006).

⇒ `317` của quyết toán (T + 15 s, cờ đã tắt từ T + 10 s) **không** làm nhãn chạy sớm: khác Bát Môn, không cần vá client [SUY: e2e ghi
thứ tự `317`/`11006` như pha `batmon-wire`].

## 10. REST và cấu hình

| Thứ | Client | Ta |
|---|---|---|
| Lịch sử cược | `DWPopupLSC.showData("vgmn_89")` (DPM:68-73; DLC kế thừa SLC) ⇒ `GET {bet_history_url}/?from=&size=6&game_id=vgmn_89`, có token (SLC:57-76; `DW_PopupLSC.prefab:4171` `numItemPerPage: 6`) | Tuyến C7a thêm nhánh `vgmn_89`, dòng ở bảng dưới |
| Xếp hạng | `GET {urlRanking}top/vgmn_89/daily/win` (DBX:25-38) ⇒ `code: 200`, `data[].{fullname, total}`, 20 dòng đầu (DBX:39-45; DXI:20-41) | Tuyến C7c thêm nhánh `vgmn_89`, cùng luật Bát Môn (ròng người thật > 0, nhiều trước). Từ 26/12 bảng có cả người ảo (`../../THIET-KE-QUAN-LY-BOT.md` §16.4) |
| Luật | `PopupFAQRemote` khoá `tamhoa` (DPM:62-67) | Một trang ảnh 920×506 từ 29/12 (trước đó bảng "tải thất bại"): chữ và số ở `tools/faq-images/tamhoa.json`, khai ở `SimmsJsonRest.Faq.cs`, `TamHoaRulesImageTests` ghim từng số vào mã luật. Ô hiện của popup 930×514, ảnh nguyên cỡ. 🔴 Giữ **một** trang: mũi tên lật trang của popup này gọi nhầm lớp (TH6). Câu 13 |
| Soi cầu | `htr` của `11000` (mục 6.8) | Không REST |

**Dòng lịch sử cược** (DHI:30-100) [ĐỊNH NGHĨA, theo C7a]: một dòng mỗi **ván** của người đó (đã quyết toán, hoặc đã huỷ-hoàn), mới trước.

| Ô | Ta gửi | Client hiện |
|---|---|---|
| `created_time_ts` | epoch mili giây lúc cược đầu tiên của ván | DHI:35 (DUT:33-36) |
| `game_stake` | tổng cược của ván | DHI:36 |
| `game_your_bet` | **chuỗi** JSON `{"sid", "bs": [{"eid", "b"}], "rs": {"rs"}, "tW"}`; `tW` = tiền về ví (gồm vốn, không gồm suất hũ). Huỷ-hoàn: `{"sid", "bs"}`, không `rs` | "#sid", "Cược: Ngô: …, …; Kết Quả: …; Nhận: …" (DHI:38-56). Thiếu `rs` ⇒ bắt lỗi trong `try`, ô tóm tắt giữ "-" (DHI:37, 57) |
| `game_winlost` | ròng của ván: trả − cược (không gồm suất hũ: suất hũ là dòng "Nổ hũ" riêng ở Lịch sử chơi, `THIET-KE-HU.md` §6) | > 0 xanh "+…", < 0 đỏ, còn lại "0" (DHI:58-69) |
| `game_ticket_status` | `Win` / `Lose` theo dấu; huỷ-hoàn: `REFUND` | `REFUND` ⇒ "0" và dấu huỷ (DHI:89-98) |

## 11. Ô sảnh và bảng hũ sảnh

- **Ô sảnh** `vgmn_89`: có ở cả hai cổng từ gói client X (26/12/2026), gói mang frame `TQ` mà atlas sảnh 3.26 thiếu; trước đó cả hai cổng
  bỏ ô này (`THIET-KE-SANH-DOI-B.md` dòng 83, 95, 280). Câu 12.
- **Bảng hũ sảnh**: bốn dòng `{gameIdJackpot: "89", mucCuoc: ""}` cũng có lại từ gói X (tên game ghi trong bảng là "Tam Quốc", chữ gốc của
  client). Dòng `10000` `{gid: 89, b: 0, aid: 1, J}` từ 27/12/2026, theo khuôn Bát Môn: gửi khi cổng phục vụ game, hũ đang chạy và game đang
  mở; `J` là quỹ như bàn đã kể (`ITamHoaRoundStore.ReadLobbyPoolAsync`: còn giữ số đã nổ tới khi ván được trả), không `lRs`
  (`Platform.GameHost/Games/Slots/LobbyJackpotRows.cs`).
- **Nhãn của ô**: bảng mặc định của client không có 89 ở cả `gameIdMapping` lẫn `jackpots` (`T588/JackpotConfigManager.ts:6-163`) ⇒ hồ sơ của
  ta khai cả hai (`Platform.Api/Dialects/SimmsJson/Lobby/jackpotConfig.json`), như Bát Môn và Hắc Hồng; thiếu thì nhãn giữ số in sẵn.

## 12. Lỗi sẵn của client và vá

| # | Lỗi | Dòng | Xử lý |
|---|---|---|---|
| TH1 | 🔴 **Mã thương hiệu**: profile cổng lúc đó không gửi `app_info` (từ 26/12 gửi `app_info.brandCode` = `bc114102`, nên lỗi này không còn dù chưa vá client) ⇒ `getBrandCodeConfig()` ném TypeError (RMC:5-7). Tam Hoa đọc 5 chỗ: DCC:22 (`_initUI` lúc nạp scene), DCF:15, :19 (danh sách phỉnh), DMD:36 (mỗi `11000`/`11005`/`11006`), DPI:24 ⇒ **không mở được game** | RMC:5-7; 4 tệp trên | Vá **V-TH-1**: 5 chỗ đọc `getBrandCodeConfig()` → `getBrandCodeConfigOrG0()` (hàm đã có, RMC:10-13, vá V-BCB-4 của 3012) và 4 dòng import (DCC:6, DCF:3, DMD:6, DPI:2). Cổng rơi vào nhóm G0: phỉnh 1K…50M (DCF:11), khung chat `chatPrefabHit` (DCC:27). Kiểm: `grep -c "getBrandCodeConfig()"` trên 4 tệp = 0, toàn `assets` 41 → 36. **Lead (câu 11): vào gói client X**; đã phát hành 26/12, vá ở một chỗ thay cho năm (`VA-CLIENT.md` hai cổng); 602 mở cùng ngày |
| TH2 | `htr` rỗng lúc đăng ký ⇒ `push` rồi `shift` giữ mảng rỗng: bảng soi cầu trống tới lần đăng ký sau | DWC:351-354, 477-481 | Chỉ xảy ra trước ván đầu. Không vá |
| TH3 | Danh sách người chơi xin trang 25 người, vẽ 24 và tính số trang theo 24. Phát đúng 25 thì người thứ 25 của mỗi trang không hiện, và trang cuối có lúc rỗng (vd. 49 người: 3 trang, trang 3 bắt đầu từ người 51); từ trang rỗng client không lùi lại được (DPL:62: mảng rỗng thì không hỏi) | DPL:39-44, 49-68; `DW_PopupPlayerList.prefab:973` | **Server phát 24 người một trang** (29/12, khi bàn có khách ảo; mục 6.6). Không cần vá client. Các danh sách cùng kiểu đã quét, đều khớp: Bát Môn 25/25, Hắc Hồng 25/25, Cò Quay Nga 10/10, Bầu Cua Bonus nhận cả 200 người rồi tự chia trang |
| TH4 | Rời game gửi `slotMachinePlugin` `1301` với gid 88 (Hắc Hồng — game Tam Hoa được nhân bản ra) | DWC:564; SRH:27-33 | Server bỏ qua, ghi log, không trả lời (`SocketSession.cs:774-779`). Không vá, **không đổi hành vi** (lead). Chú thích `backend/src/Platform.GameHost/Games/Slots/SlotCommands.cs:34` ("1301: không đường nào của client gửi") sai: sửa ở bước 4; log ồn thì chỉ hạ mức log |
| TH5 | Nút "chi tiết" của dòng lịch sử cược trỏ vào khung chi tiết của Hắc Hồng; nút ẩn trong prefab | `DW_PopupLSC.prefab`; DLC:23-27 | Tính năng chết, không lỗi. Không vá |
| TH6 | Prefab và cảnh chép từ Hắc Hồng còn năm sự kiện trỏ vào lớp của Hắc Hồng, mà node đích chỉ có lớp của Tam Hoa ⇒ bấm không có gì xảy ra. Người chơi gặp: hai nút lật trang của danh sách người chơi (chỉ xem được 24 người đầu). Ba chỗ còn lại đang ẩn: hai mũi tên của popup luật (luật có một trang), nút đóng khung chat | `DW_PopupPlayerList.prefab:1440, 1499`; `DW_PopupFAQRemote.prefab:1949, 2012`; `TamHoa.fire:15966` (cùng dòng ở hai cổng) | Vá client **V-TH-2**, `_componentId` của từng sự kiện: danh sách → `0ce5cOnANtDOJnlWOxoM0/n` (`DWPopupPlayerList`), luật → `f6934te5j1EjoHqN5Scnxge` (`DWPopupFAQRemote`), chat → `bbfd63bBfZEfYTSZdQDKOyi` (`DWChatController`). Vào gói client kế tiếp sau `*-2812c`. Hai nút ẩn khác của dòng lịch sử (`contentLSC.prefab:1060`, `contentLshDW.prefab:2097`) là tính năng chết, không vá (TH5) |

## 13. Không có bản Sunwin

Họ mới: Sunwin không có Tam Hoa (`docs/KE-HOACH-DON-SUNWIN.md` §10: "Làm Bát Môn/Tam Hoa thì mẫu là Bầu Cua Bonus 3012"). Không chép mã họ
nào; dựng theo khuôn Bát Môn 601 (cùng làn, vừa gộp): host, dây, người kể, kho ván, đối soát, admin. Không sửa mã 3012 và 601.

## 14. Hitclub khác gì

Dây: **không khác** (mục 0). Chỉ khác ngoài mã game:
- MCH: `T643/MessageCardGameHandler.ts`, `TAM_HOA` :118 (`GAME`), :180 (`GAMEID`).
- CGR: `T643/CardGameCommonRequest.ts`, `sendRefreshMoney` :146 (Go88 `T642` :146).
- MGN: `onReceiveMessageMiniGame` :889, `onErrorMessage` :942 (Go88 :894, :947).
- GPM: `refreshMoneyUI` :920 (Go88 :1001).
- Ô sảnh, bảng hũ sảnh: cả hai cùng bỏ (mục 11).

## 15. Việc phải làm

Server — kế hoạch lead duyệt 17/12 (TH1–TH8; mã chuẩn 602; migration V790–V799, mốc EF `20261223100000`–`20261223190000`). Mỗi bước có
phép kiểm; **đột biến chỉ ở mã tiền và chỗ giấu kết quả** (kết quả không lộ trước `11006`), các bước khác không cần (lead):
1. **Luật thuần** `Games.TamHoa` (dự án mới, tầng họ; một bản ⇒ chưa có thư mục bản, CLAUDE.md §2): cửa, hệ số, rút kết quả, chuỗi cam kết
   và SHA-256, rút `jpR` bỏ mẫu nổ, mẫu nổ, `AutoLose.Worst`. Dòng `COPY` của dự án trong `Dockerfile` (`DockerfileRestoreTests`).
2. **Migration** V790 (bảng họ): bảng, `result_source`, AK 78, RK 40, công tắc 602 ĐÓNG, lease, `game.jackpot_pool` 602 (mầm 5 tr, 100
   phần vạn), `CHECK` (gồm cam kết SHA-256 và dấu ván lái), trigger chỉ khẳng định, quyền cột. V792 (hàm admin): bảng xem, hàm ask nổ hũ
   có `FOR SHARE`.
3. **Kho ván**: mở (rút + cam kết), cược (khoá `request_id`), đóng (cần gạt, hũ, `jpR`), quyết toán, huỷ-hoàn; lease theo epoch; PostgreSQL thật.
4. **Host + dây đời B**: khối cắm, lịch mục 4, lệnh mục 5, khung mục 6, không lộ (mục 7), cắm plugin `dynastyWheelPlugin` → 602 ở
   `WireDialects.GamesOf`; số của bàn và `11016` qua một chỗ (mục 6.3); sửa chú thích 1301 (mục 12, TH4).
5. **REST**: nhánh `vgmn_89` ở C7a, C7c.
6. **Admin**: trang Tam Hoa chép `BatMon.tsx` + `batmon.css` (đặt kết quả, nổ hũ, xem ván; mục 8.3); gid 602 vào `AutoLose.tsx`.
7. **Đối soát**: bộ của họ, có cửa sổ và `game_id`; `RoundPaid` hai chiều; chốt chia hũ theo cửa; tính lại tiền theo hệ số; cam kết khớp
   chỉ bỏ qua ván có dấu lái (mục 7).
8. e2e `genb-local` pha `tamhoa-wire`, khoá 18699 (không trình duyệt: chưa có ô sảnh, chưa có V-TH-1); tài liệu (dòng 602 ở `../README.md` §5, `THUAT-NGU.md`,
   `VA-CLIENT.md` hai cổng V-TH-1, `NHAT-KY.md`).

Client (`VA-CLIENT.md` hai cổng): V-TH-1 (bắt buộc để vào game), đã phát hành 26/12 trong gói X; 602 mở cùng ngày. Ô sảnh: frame `TQ` của gói client mang ảnh 3.27; phía server không làm gì bây giờ.

Kiểm đầu–cuối trên client thật (CLAUDE.md §4) chỉ làm được sau V-TH-1 và ô sảnh: mỗi lệnh mục 5; mỗi khung mục 6; đăng ký lúc gS 2 trước
và sau khi đóng, gS 3; một ván thắng; một ván nổ hũ; lịch sử cược, xếp hạng, danh sách người chơi, chat, lịch sử hũ, soi cầu.

## 16. Câu hỏi cho lead cổng

Lead gốc trả lời 17/12 ("Lead DUYỆT hợp đồng + kế hoạch Tam Hoa 602, TH1–TH8"):

1. **Hàm băm**: phiếu ghi "MD5"; client gọi là SHA256 (CSV:6, ảnh tiêu đề) và mock gửi 64 hex. Đề xuất **SHA-256**, ô dây vẫn tên `md5`
   (mục 7). — **Lead: SHA-256.** Mã nguồn client thắng phiếu (CLAUDE.md §5); "MD5" của phiếu là tóm tắt sai. Tên ô dây vẫn là `md5`,
   không đổi một ký tự (đầu tệp).
2. **Cam kết khi admin lái**: (A, đề xuất) như Tài Xỉu MD5 2100 — rút lúc mở, cần gạt áp lúc đóng, ván bị lái thì chuỗi không khớp băm; hay
   (B) như Lô Đề 2303 — admin đặt cho ván chưa mở, luôn khớp, mất auto thua và nổ hũ trong ván đang chạy? — **Lead: A**, với điều kiện: ván
   bị lái ĐÁNH DẤU trong DB (`result_source`), không suy ra; đối soát "cam kết khớp" chỉ bỏ qua ván có dấu; ván lái mà không có dấu thì đối
   soát đỏ — có bài và đột biến (mục 7).
3. **Hệ số** cửa thắng: **2,94** (RTP 98 %), 2,91 (97 %) hay 2,88 (96 %)? (mục 2) — **Lead: 2,94** (RTP 49/50). Một hằng; bài vét cạn ghim
   phân số.
4. **Nhịp**: mặc định client `tFB` 15 s / `tFD` 5 s / `tFP` 28 s (cược 10 s, ván 43 s), hay `tFB` 25 s (cược 20 s, ván 53 s)? (mục 4) —
   **Lead: mặc định client**, 43 s; dòng dẫn DWC:114, 115, 129 (mock DWC:440) ở mục 4.
5. **Mức cược**: tối thiểu 1.000, **bội 1.000** (để `× 2,94` luôn chẵn), trần 100 tr mỗi cửa mỗi người mỗi ván? — **Lead: đồng ý.** Phép
   tính trả lớn nhất ≤ 2^53 − 1 ở mục 2.
6. **Hũ**: mầm 5.000.000 (theo `jackPotDefault` sảnh thật) · góp 100 phần vạn · không trần · công tắc tắt; mẫu nổ = kết quả g và slot
   `[g, g, g, g]`; `tJpV`/`JNV` luôn gửi kể cả hũ tắt? (mục 8.4) — **Lead: đồng ý.** Chỉ admin nổ; `jpR` ván thường bỏ mẫu 4 số bằng nhau;
   công tắc tạo tắt, lead bật cùng lúc mở game; bài kiểm hũ chạy với công tắc BẬT. Dòng `jackPotDefault` ở mục 8.4.
7. **`wm` gồm vốn, không gồm suất hũ** (`jpV` riêng) — theo client: hai số hiện riêng (mục 6.4)? — **Lead: đồng ý**; dòng client hiện
   `jpV` riêng: DWC:459-466 (đọc), 497-504 (màn chúc mừng trước tiền thắng), 750-754 (nhãn chúc mừng chạy số `jpV`).
8. **`11010` trả bằng một khung `11002`** (đủ 3 cửa, cộng dồn): client không có nhánh `11010` (mục 6.2)? — **Lead: đồng ý.**
9. **Không đuổi** (`11021`, `11023`), không `11020`, `11022`; không bàn ảo, không bot chat (như Bát Môn)? — **Lead: đồng ý** cho TH1–TH8.
   Một bước sau sẽ thêm đám đông ảo cho 601/602 theo khuôn phiếu B của MD5 ⇒ số của bàn và `11016` đọc qua MỘT chỗ (mục 6.3). **Làm ngày
   29/12** (lượt 50): khách ảo và chat ảo, mục 8.5.
10. **AK 78 `TamHoaRoundEscrow`, RK 40 `TamHoaRound`**: còn trống trên main `4ce222654` (cuối là AK 77, RK 39 của Bát Môn). — **Lead: còn
    trống trên main `41504660a`**; lead kiểm lại lúc gộp.
11. **Vá client V-TH-1** (mã thương hiệu, mục 12): bắt buộc để mở game. Vào gói client nào? — **Lead: gói client X.** Đặc tả ở `VA-CLIENT.md`
    hai cổng, trạng thái "Chờ gói", rồi báo lead. Công tắc 602 ĐÓNG sau khi gộp, tới khi gói đó phát hành.
12. **Ô sảnh**: không làm gì phía server bây giờ (cả hai cổng bỏ ô vì thiếu frame `TQ`, chờ gói client mang ảnh 3.27)? (mục 11) — **Lead:
    đồng ý, không làm gì bây giờ.**
13. **FAQ** rỗng (bảng "tải thất bại", như Bát Môn)? — **Lead: đồng ý.** Từ 29/12 có một trang ảnh luật do ta vẽ (mục 10).
14. **Không tách phần chung với Bát Môn**: khác ở cam kết, bảng trả, mã lệnh, số cửa; chép khuôn 601 rồi sửa (như 601 chép 3012). Đồng ý?
    — **Lead: đồng ý**; không sửa mã Bát Môn.
15. **Dải migration và mốc EF** cho Tam Hoa (làn cần hai số: bảng họ, hàm admin — như V750, V752). — **Lead: V790–V799, EF
    `20261223100000`–`20261223190000`**; V790 bảng họ, V792 hàm admin.

Điều kiện thêm của lead (17/12):
- `1301` `slotMachinePlugin` gid 88: giữ bỏ qua; sửa chú thích sai ở bước 4; log ồn thì hạ mức log, không đổi hành vi (mục 12, TH4).
- Admin: trang Tam Hoa theo khuôn `SunRong.tsx` + `sunrong.css` (đã gỡ ở 2A; `BatMon.tsx` chép từ nó nên Tam Hoa chép `BatMon.tsx`), auto
  thua chỉ ở trang Auto thua (mục 8.3).
- Đột biến chỉ ở mã tiền và chỗ giấu kết quả; các bước khác không cần (mục 15).
- e2e `genb-local` khoá 18699. Rebase **một lần**, ngay trước khi báo gộp; không push. Báo gộp kèm danh sách bài đã chạy (số theo lớp) và
  các đột biến đã đỏ.
