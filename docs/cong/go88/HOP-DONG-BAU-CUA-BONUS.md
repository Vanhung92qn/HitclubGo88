# Hợp đồng dây — Bầu Cua Bonus đời B (Go88, Hitclub; gid client 97, lối vào `vgmn_97`; mã chuẩn 3012)

Ngày: 2026-12-15 · Trạng thái: lead đã soát (16/12, câu trả lời ở mục 16). Mã server ở nhánh `game/baucuabonus3012` (đợt 3, chat #9,
16/12; mục 15). Bảng ô thưởng: **bảng B**, hai ô mỗi ván (mục 2; chủ 27/12: "làm bám theo client"). Vá client: đã phát hành 26/12 (gói X).

Mục lục: 0 Phép đo hai cổng · 1 Luật và quyết định · 2 Bảng ô thưởng (đề xuất) · 3 Socket và định tuyến · 4 Vòng đời ván và nhịp ·
5 Lệnh lên · 6 Khung xuống · 7 Không lộ ô thưởng · 8 Tiền · 9 Số dư · 10 REST và cấu hình · 11 Mã thương hiệu và ô sảnh ·
12 Lỗi sẵn của client · 13 So với Bầu Cua Sunwin · 14 Hitclub khác gì · 15 Việc phải làm · 16 Câu hỏi cho lead cổng

**Nguồn** (đọc ngày 2026-12-15):
- Go88: repo client, nhánh `portal/go88-m1`, HEAD `b29a73f31`;
- Hitclub: repo client, nhánh `portal/hitclub-m1`, HEAD `d92db989d`;
- backend `main` `87d6ca40`.

Ký hiệu:
- **[ĐỌC]** — người lập mở đúng dòng đó ngày 2026-12-15. Dòng dẫn không gắn ký hiệu là [ĐỌC];
- **[ĐO]** — chạy lệnh hay tính bằng máy; lệnh hoặc kết quả ghi ngay đó;
- **[SUY]** — rút từ dòng đã đọc, chưa kiểm bằng client chạy thật;
- **[ĐỊNH NGHĨA]** — client không quy định; hợp đồng đề xuất, lead cổng duyệt.

Tài liệu liên quan:
- so luật hai cổng: [`../SO-LUAT-NHOM-A.md`](../SO-LUAT-NHOM-A.md) §19; quyết định A16 ở cùng tệp (bảng câu hỏi §8);
- Bầu Cua Sunwin: hợp đồng [`../../HOP-DONG-BAU-CUA.md`](../../HOP-DONG-BAU-CUA.md), thiết kế họ
  [`../../THIET-KE-BAU-CUA.md`](../../THIET-KE-BAU-CUA.md) (luật §4.1, đường tiền §4.4, bàn ảo §4.11); cần gạt kết quả
  [`../../THIET-KE-ADMIN-CAN-THIEP.md`](../../THIET-KE-ADMIN-CAN-THIEP.md) §3.2;
- trong thư mục này: socket mini, `317` ở `HOP-DONG-TAI-XIU.md` §1, §5; khung lỗi `cmd 1` ở `HOP-DONG-TREN-DUOI.md` §3.6; lịch sử
  cược C7a ở `HOP-DONG-MINI-SLOT.md` §7.1; xếp hạng C7c ở `HOP-DONG-TAI-XIU.md` §6; khuôn của hợp đồng này là `HOP-DONG-AVIATOR.md`.

Viết tắt. Mã của bundle ở `assets/subgames/baucuabonus/scripts/`, mã chung ở `assets/scripts/`:

| Viết tắt | Tệp Go88 | Hitclub |
|---|---|---|
| BCC · BCM · BRH | bundle `T010/BauCuaBonusController.ts` · `T010/BauCuaBonusMessage.ts` · `T010/BauCuaBonusRequestHandler.ts` | bundle `T009/…`, cùng dòng |
| BDL · CDB · IIB | bundle `T010/BauCuaBonusDealer.ts` · `T010/BauCuaBonusCountDownBar.ts` · `T010/BauCuaBonusItemInfoBonus.ts` | bundle `T009/…`, cùng dòng |
| BCF · BCH · BPR | bundle `T010/BauCuaBonusConfig.ts` · `T010/BauCuaBonusChatController.ts` · `T010/BauCuaBonusPlateResult.ts` | bundle `T009/…`, cùng dòng |
| BBI | bundle `T011/BauCuaBonusBetItem.ts` | bundle `T010/…`, cùng dòng |
| BHI · BLSC | bundle `T012/BauCuaBonusBetHistoryItem.ts` · `T012/BauCuaBonusPopupLSC.ts` | bundle `T011/…`, cùng dòng |
| BCO · FBU · RIU · BST | bundle `T013/BauCuaBonusChipCoodinator.ts` · `T013/BauCuaBonusFrameBonusUI.ts` · `T013/BauCuaBonusResultItemUI.ts` · `T013/BauCuaBonusStatistic.ts` | bundle `T012/…`, cùng dòng |
| BPM · BMM | bundle `T016/BauCuaBonusPopupManager.ts` · `T016/BauCuaBonusMainMenu.ts` | bundle `T015/…`, cùng dòng |
| BD · BU | `T010/BauCuaBonusData.ts` · `T010/BauCuaBonusUtils.ts` | `T009/…`, cùng dòng |
| GCC · GJR · GPS | `T115/GbTableChipCoodinator.ts` · `T115/GbTablePlayerJoinRoomManager.ts` · `T115/GbTablePlayerSeat.ts` | cùng tệp, cùng dòng |
| GBI · GBR · RAI | `T114/GbTableGameBetItem.ts` · `T117/GbBrandChecker.ts` · `T607/RMCAppInfoConfig.ts` | cùng tệp, cùng dòng |
| PUM · CD · GLB | `T009/PopupUserBauCuaMoreNew.ts` · `T063/ChatDialog.ts` · `T084/GameLiveBaseData.ts` | `T008/…` · cùng tệp · cùng tệp; cùng dòng |
| SLC · LGLH | `T075/SlotLSCView.ts` · `T589/LobbyGameLaunchHandler.ts` | cùng tệp, cùng dòng |
| MGN · PXH | `T589/MiniGameNode.ts` · `T611/PopupXepHangGame.ts` | cùng tệp; MGN các dòng dẫn ở đây trừ 5, PXH cộng 2 |
| MCH · GCM · CPM · LVC | `T642/MessageCardGameHandler.ts` · `T606/GameConfigManager.ts` · `T641/CommonPrefabsManager.ts` · `T589/LobbyViewController.ts` | khác dòng, ghi ở mục 14 |

## 0. Phép đo hai cổng (chạy lại được)

Thư mục `T###` của bundle lệch một số giữa hai client (mục 14). Chạy ở thư mục chứa hai bản checkout, tên `go88/` và `hitclub/`:

```bash
D=assets/subgames/baucuabonus; n=0; k=0
diff <(cd go88/$D && find . -type f ! -name '*.meta' | sed -E 's/T[0-9]{3}/T###/g' | sort) \
     <(cd hitclub/$D && find . -type f ! -name '*.meta' | sed -E 's/T[0-9]{3}/T###/g' | sort) >/dev/null && echo "cùng danh sách"
while IFS= read -r f; do hf=$(cd hitclub/$D && find . -type f -path "./$(echo "$f" | sed -E 's/T[0-9]{3}/T*/g')" | head -1)
  n=$((n+1)); cmp -s <(sed -E 's/T[0-9]{3}/T###/g' "go88/$D/$f") <(sed -E 's/T[0-9]{3}/T###/g' "hitclub/$D/$hf") || { k=$((k+1)); echo "KHÁC $f"; }
done < <(cd go88/$D && find . -type f ! -name '*.meta' | sed 's|^\./||')
echo "đã so $n tệp, $k khác"
```

Kết quả ngày 2026-12-15 [ĐO]: cùng danh sách; **148 tệp** (31 `.ts`, 8 `.prefab`, `BauCuaBonus/BauCuaBonus.fire`, 97 `.png`, 11 tệp
khác); **0 tệp khác**. Phép đo có thấy dữ liệu: bỏ bước thay `T###` thì cùng lệnh báo **23 tệp khác** (chỉ khác đường import) [ĐO].

Mã chung mà bundle dùng, so cùng cách (tên tệp → tệp của client kia) [ĐO]: BD, BU, `BauCuaBonusSoundManager.ts`, GCC, GJR, GPS, GBI,
GBR, RAI, PUM, CD, GLB, SLC, LGLH, `BaseUIMinigameNode.ts` và năm tệp `BauCuaBonus*` ở `scripts/T015`, `scripts/T016`: **giống hệt**.
Khác: PXH (54 dòng), MGN (25 dòng), `WSMiniGamesHandle.ts` (4 dòng), GCM, CPM, LVC. Các chỗ khác không chạm dòng nào hợp đồng này dẫn,
trừ số dòng (mục 14) [ĐO: `diff` sau khi chuẩn hoá `T###`; MGN chỉ khác bảng toạ độ biểu tượng, `WSMiniGamesHandle` khác một lần phát
sự kiện hũ].

⇒ Dây Bầu Cua Bonus của hai client giống hệt; mọi dòng dẫn ở đây đúng cho cả hai, theo bảng viết tắt.

Ngoài bundle [ĐO]:
- Hằng: `BAUCUA_BONUS = 97` (MCH:120, Hitclub `T643/…`:123), `"vgmn_97"` (MCH:193, Hitclub :194; `T589/LobbyConstants.ts:74`).
- `T063/GameDefine.ts:38` có `BAUCUA_BONUS = 19`: số của bảng tên scene, không phải gid (README §4 đã ghi).
- Ô sảnh: **không có** `vgmn_97` trong `_frompack/configLobby.json` của cả hai client (`grep -c` = 0) — mục 11.
- Hũ: 0 tệp `.ts` của bundle nhắc `jackpot`; `_frompack/configJackpotsNode.json` không có dòng 97 ⇒ game không có hũ.

## 1. Luật và quyết định

**Quyết định của chủ** (nguyên văn phiếu làn, chủ chốt 14/12):

> **A16 Bầu Cua Bonus 97 — "Agent đề xuất, RTP 97 %"**: agent đề xuất bảng ô thưởng theo RTP 97 %; "x`pm`" là tiền lời, thay mức
> thường đúng khi con đó ra `mc` viên; các trường hợp khác trả như Bầu Cua thường. **Chủ duyệt bảng trước khi viết mã.**

Và về luật nói chung: "Luật thì theo ảnh client go88 , hitclub , còn nếu trong ảnh luật nó không có thì theo ý của bạn , còn nó có bất
buộc theo nó không tự sửa".

**Lead cổng** (14/12, nguyên văn): "Bầu Cua Bonus 97 (lệnh 23000–23026): được, làm tiếp."

**Ảnh luật trong client: không có** (SO-LUAT §19) [ĐO]. Client chỉ có:
- nút FAQ trong menu ⇒ `showPopupFAQRemote("bauCuaBonus")` (BMM:16-19): nội dung **tải từ xa** theo khoá `bauCuaBonus` của
  `popupFAQRemoteConfig` (CPM:1983-2021). Client không mang chữ luật nào. ⇒ SO-LUAT §19 viết "không popup hướng dẫn": đúng về chữ trong
  client, nhưng có một popup FAQ từ xa. Commit này sửa dòng đó;
- hình dạng ô thưởng (mục 6.4) và chữ lịch sử "Đặt Bầu(x`pm`): …" (BU:198-206).

⇒ Luật = họ `Games.BauCua` (6 con, 3 xúc xắc, trả 2 / 3 / 4 gồm vốn, phế 0 — thiết kế §4.1) **cộng ô thưởng** theo A16:

| Điều | Client | Server |
|---|---|---|
| Sáu cửa | `eid` 0 Bầu · 1 Cua · 2 Tôm · 3 Cá · 4 Gà · 5 Nai (BD:1-9). **Khác thứ tự `Animal` của họ** (`backend/src/Games.BauCua/Gate.cs:9-28`: 0 Nai · 1 Bầu · 2 Gà · 3 Cá · 4 Cua · 5 Tôm) | Bảng đổi một chỗ ở dây (mục 3.1) |
| Ô thưởng | `bse: [{eid, mc, pm}]`, công bố ở `23026` sau khi ngừng cược (BCC:200-204) | Mỗi ván **hai ô**, hai con khác nhau (mục 2, bảng B) [ĐỊNH NGHĨA] |
| Thắng thưởng | Con `eid` ra **đúng** `mc` viên (BU:122-132) | Trả `cược × (1 + pm)`, gồm vốn (A16: `pm` là tiền lời) |
| `mc` | Hiện `mc` hình xúc xắc, có 3 (IIB:28-40; scene: 3 hình mỗi ô [ĐO]); hoạt cảnh `Bonus_{mc}Odd` (IIB:23) chỉ có `Bonus_1Odd`, `Bonus_2Odd`, `Bonus_3Odd` trong `Spines/baucua/baucua.json` [ĐO] | `mc` ∈ {1, 2, 3} |
| `pm` | Nhãn đếm tới "x`pm`", làm tròn (FBU:29-39; BU:64-78). `pm > 20` ⇒ âm thanh lớn (BCC:390-399), đếm 3 s thay 2 s (FBU:31-34) | Số nguyên ≥ 2 (mục 2) |
| Trường hợp khác | Client không tính tiền: mọi khoản do server gửi (`wm`, mục 6.5) | Như Bầu Cua thường (A16) |
| Hũ | Không có (mục 0) | Không có |
| Phỉnh | Nhóm thương hiệu G0: 1K · 5K · 10K · 50K · 100K · 500K · 1 tr · 5 tr · 10 tr · 20 tr · 50 tr; nhóm khác 1 … 100K (BCF:10-17); scene có 11 nút phỉnh [ĐO] | Mức tối thiểu của họ (1.000), trần 100 tr mỗi cửa mỗi người mỗi ván (`backend/src/Games.BauCua/BetAdmission.cs`, `GateLimits.Default`) — mục 11 |

## 2. Bảng ô thưởng (đang dùng: bảng B)

**Chốt 27/12: bảng B, hai ô mỗi ván.** Chủ: "làm bám theo client , nếu client có thì làm , cho chuẩn client". Client không có con số nào của bảng, chỉ có hình dạng: 1 tới 3 viên,
"x" là số nguyên, một âm riêng khi có ô trên ×20, và nó sáng **mọi** ô server gửi trong cùng một ván (BCC:369-401 duyệt cả danh sách; scene có sáu ô thưởng). Bảng B dùng hết những
thứ đó; bảng A chỉ sáng một ô. Mã: `BauCuaBonusGame.Table` (`backend/src/Games.BauCua/Bonus/BauCuaBonusGame.cs`). Phần dưới giữ nguyên hai đề xuất và phép chứng minh.

**Cách rút** [ĐỊNH NGHĨA]: bảng A mỗi ván một ô, bảng B hai ô ở hai con khác nhau. Con của ô: đều trên sáu con. Dòng `(mc, pm)`: theo trọng số của bảng. Rút bằng RNG mật mã (CLAUDE.md
quy tắc 15), độc lập với xúc xắc, **trong giao dịch đóng cược** (mục 7).

**Bảng A — không dùng** (trọng số trên 1.000 ô):

| `mc` | `pm` | Trả gồm vốn (thường) | Trọng số | Một cược trúng dòng này | Phần RTP thêm |
|---|---|---|---|---|---|
| 1 | ×2 | 3 (2) | 150 | 1 / 115 | 0,868 % |
| 2 | ×4 | 5 (3) | 200 | 1 / 432 | 0,463 % |
| 2 | ×5 | 6 (3) | 200 | 1 / 432 | 0,694 % |
| 2 | ×8 | 9 (3) | 100 | 1 / 864 | 0,694 % |
| 2 | ×10 | 11 (3) | 40 | 1 / 2.160 | 0,370 % |
| 3 | ×30 | 31 (4) | 100 | 1 / 12.960 | 0,208 % |
| 3 | ×50 | 51 (4) | 100 | 1 / 12.960 | 0,363 % |
| 3 | ×100 | 101 (4) | 60 | 1 / 21.600 | 0,449 % |
| 3 | ×200 | 201 (4) | 50 | 1 / 25.920 | 0,760 % |
| | | | **1.000** | **1 / 65,9** | **4,870 %** |

Cách đọc [ĐO]:
- "Một cược trúng" = P(ô rơi vào con mình) × P(dòng) × P(con mình ra đúng `mc` viên) = `1/6 × w/1000 × (75 | 15 | 1)/216`.
- "Phần RTP thêm" = xác suất đó × (trả thưởng − trả thường). Cộng lại: `263/5400` = 4,870 %; 92,130 % + 4,870 % = **97 %** đúng.
- Tỉ lệ ván: ô một viên 15 %, hai viên 54 %, ba viên 31 %. Ván có `pm > 20` (âm thanh lớn): 31 %.
- Trả lớn nhất: **201 lần cược**. Một người, một cửa, trần 100 tr ⇒ 20,1 tỷ ≤ 2^53 − 1 (CLAUDE.md quy tắc 13).

**Chứng minh RTP đúng tới phân số** [ĐO; Python 3, chạy `python -B`]:

```python
from fractions import Fraction as F
from itertools import product
A = [(1, 2, 150), (2, 4, 200), (2, 5, 200), (2, 8, 100), (2, 10, 40),
     (3, 30, 100), (3, 50, 100), (3, 100, 60), (3, 200, 50)]       # (mc, pm, trọng số / 1000)
NORMAL = {0: 0, 1: 2, 2: 3, 3: 4}                                 # trả gồm vốn của họ BauCua
total = hit = F(0)
for cell in range(6):                                              # ô của ván rơi vào con nào
    for mc, pm, w in A:
        for dice in product(range(6), repeat=3):                   # 216 cách gieo
            k = dice.count(0)                                      # cược 1 đồng vào con 0 (sáu con như nhau)
            bonus = cell == 0 and k == mc
            p = F(1, 6) * F(w, 1000) * F(1, 216)
            total += p * ((1 + pm) if bonus else NORMAL[k])
            hit += p * bonus
print(total, hit)                                                  # 97/100 983/64800
```

Phép đo có thấy dữ liệu [ĐO]: đổi trọng số ×5 thành 210 và ×2 thành 140 ⇒ `20947/21600` (96,977 %); đặt mọi `pm` bằng mức thường
⇒ `199/216` (92,130 %, đúng Bầu Cua thường).

**Vì sao bảng A** [SUY]:
- Lưới tìm (trọng số bội 10; `mc` 2: ×4, ×5, ×8, ×10; `mc` 3: ×30, ×50, ×100, ×200) có 33.163 bảng ra đúng 97/100. Bảng A có trọng số
  tròn, ô nhỏ hay gặp (một viên ×2 ở 15 % ván), ô ×200 ở 5 % ván.
- Một ô mỗi ván: ô to, dễ thấy. Client vẫn hiện được tới sáu ô (BCC:384-389; scene có sáu ô thưởng [ĐO]).

**Bảng B — đang dùng, hai ô mỗi ván** (hai con khác nhau, mỗi ô rút độc lập; cùng cách chứng minh, ra đúng 97/100 [ĐO]):
`mc` 1: ×2 = 100 · `mc` 2: ×3 = 400, ×4 = 100, ×5 = 50, ×8 = 20 · `mc` 3: ×10 = 100, ×20 = 100, ×50 = 80, ×100 = 50.
Một cược trúng thưởng: 1 / 40 (bảng A: 1 / 66); trả lớn nhất 101 lần cược; ván có `pm > 20`: 24,3 %.

Ô nhiều hơn thì `pm` nhỏ đi: RTP đã cố định ở 97 %. Đổi bảng là đổi một hằng rồi deploy; `BonusReturnToPlayerTests` bắt bảng lệch 97 %.

## 3. Socket và định tuyến

- Socket mini, JSON, như Tài Xỉu (`HOP-DONG-TAI-XIU.md` §1). Lên: `["6","MiniGame","bauCuaBonusPlugin",{cmd,…}]`; zone `MiniGame`,
  plugin `bauCuaBonusPlugin` (BRH:14-19). Xuống: `[5,{cmd,…}]`.
- Mọi khung xuống đi qua `MiniGameNode.onReceiveMessageMiniGame` rồi sự kiện `WS_RECIEVE_MINIGAME_MESSAGE` (MGN:894-911) tới BCC
  (BCC:164-221).
- Lệnh 23000–23026 chỉ dùng cho game này: không tệp nào khác của client có các số đó [ĐO: `grep` cả dạng `23e3`].
- Định tuyến server: (zone `MiniGame`, plugin `bauCuaBonusPlugin`) → mã chuẩn của bản (câu 1), không theo `cmd` đơn thuần (CLAUDE.md §8).

### 3.1 Bảng đổi `eid` ↔ `Animal` (một chỗ ở dây)

| `eid` đời B | Con | `Animal` (= `eid` Sunwin) |
|---|---|---|
| 0 | Bầu | `Gourd` 1 |
| 1 | Cua | `Crab` 4 |
| 2 | Tôm | `Shrimp` 5 |
| 3 | Cá | `Fish` 3 |
| 4 | Gà | `Rooster` 2 |
| 5 | Nai | `Deer` 0 |

Sổ, bảng ván và luật chỉ biết `Animal`. Dây đổi cả hai chiều: lệnh lên (`eid`), khung xuống (`bs`, `eW`, `ews`, `bse`, `rs.d`, `htr`)
và chuỗi lịch sử cược (mục 10). Bài kiểm đi hết sáu con cả hai chiều; đột biến đổi chỗ hai dòng phải đỏ.

## 4. Vòng đời ván và nhịp

`gS` (BD:10-13; BBI:63-79): **1** chờ ván, **2** nhận cược (và pha thưởng: `gS` 2 có `bse`, BCC:229-231), **3** kết quả.

Nhịp [ĐỊNH NGHĨA; câu 5, lead chốt 16/12]. Mốc T là lúc gửi `23005`:

| Mốc | Server | Client |
|---|---|---|
| T | Mở nhận cược; gửi `23005` | Mở cược ngay (BCC:293-308); lắc bát 7,0 s rồi hiện "Mời đặt cược" (BDL:30-36, 58-72; `NPC_shake` 7,0 s [ĐO]) |
| T + 12 s | — | Thanh đếm còn ≤ `tFD` (3 s) ⇒ "Ngừng nhận cược", thôi gửi cược (CDB:61-78; BCC:301-304, 620-625) |
| T + 15 s | **Đóng** (`tFB` = 15.000 ms): giao dịch đóng rút ô thưởng, áp cần gạt (mục 8.3); sau `COMMIT` gửi `23026` | Ẩn thanh đếm, hiện "Cùng xem Bonus nhé" và ô thưởng (BCC:200-204, 369-401): vào 1,0 s, đếm "x`pm`" 2 s (3 s khi `pm > 20`) (IIB:28-50; FBU:29-35) |
| T + 19 s | **Quyết toán** một giao dịch; sau `COMMIT` gửi `23006` cho từng người; `317` đi qua outbox, có thể tới trước `23006` (mục 9) | Mở bát; 5,5 s sau tô cửa thắng, bay phỉnh trả 4,25 s, rồi bảng "+`wm`" 3,2 s (BDL:27, 73-92; BCO:64-165; BCC:588-606) ⇒ ≈ 13 s |
| T + 32 s | Gửi `23022` | Đóng bát (`NPC_Close` 1,167 s [ĐO]), dọn cửa (BDL:110-113; BBI:86-88) |
| T + 34 s | Ván kế: `23005` | |

- Ván dài 34 s. `tFB`, `tFD` theo mặc định của client (BCC:74-75), gửi trong `23000` (BCC:234-236).
- Trong mã: `RoundSchedule` của bản (`backend/src/Platform.GameHost/Games/BauCua/Bonus/BauCuaBonusOptions.cs`): 2 s từ `23022` tới
  `23005` · 15 s nhận cược · 3,5 s từ lúc đóng (`23026`) tới mở bát · 0,5 s tới quyết toán (T + 19 s, `23006`) · 13 s tới hết ván
  (T + 32 s, `23022`).
- `23005` tới sớm hơn thì cắt hoạt cảnh: BDL và BCO dừng mọi việc đang chạy (BDL:59; GCC:292-303); `23022` tới trước khi mở bát xong
  thì mất phần tô cửa thắng (BCC:213-216 xoá `actionShowResultCompleted`). Vì thế quãng `23006` → `23022` ≥ 13 s.
- Quyết toán **trước** khi gửi `23006`, vì `23006` mang tiền thắng của mình (`p.wm`): chỉ báo thắng sau `COMMIT` (CLAUDE.md quy tắc 19).
  Khác họ Sunwin (lộ kết quả rồi mới quyết toán): `RoundSchedule` cần lịch theo bản (mục 15).
- Ván huỷ-hoàn (sự cố): khung lỗi "Phiên #… đã bị huỷ do sự cố máy chủ. Tiền cược đã được hoàn lại." (chữ E8-i của họ,
  `backend/src/Platform.GameHost/Games/BauCua/BauCuaMessages.cs`) cho người có cược, rồi `23022`, `23005` của ván mới.

### 4.1 Bàn ảo: khách, cược hiển thị và chat (phiếu chủ dự án 27/12)

Bàn 3012 có **bàn ảo** như Bầu Cua 2012 (`../../HOP-DONG-BAU-CUA.md` mục 4): tên của kho tên chung (kind 3) ngồi ở bàn cạnh người chơi
thật. 🔴 **Chỉ hiển thị**: khách ảo không có dòng cược, không có vị trí ván, không có bút toán sổ cái — tiền của họ chỉ sống trong bộ nhớ
tiến trình. Công tắc `BauCua__Bonus__Bots__Enabled` ở `deploy/compose.portal.yml` (cả hai cổng, BẬT); số người, tỉ lệ đặt và chat là dòng
3012 của bộ cài bot (`game.bot_game_settings`, V955, trang "Bot & bàn ảo"): 14 ghế ở 14 phút, 120 khách lúc cao điểm ở 10 phút, 57 % đặt
mỗi ván, 300 dòng chat một giờ, giữ 20 dòng. Tắt công tắc hay đóng công tắc game ⇒ bàn chỉ còn các socket thật, khung y như trước.

Khách ảo hiện ở đúng những khung client đã đọc — không thêm khung nào:

| Khung | Khách ảo góp gì |
|---|---|
| `23000` | `tPs` (sau người chơi thật), `tTU`, `ps` (phỉnh ván đang mở), `cH` |
| `23020` | `tPs` + `tTU`, gửi lại khi tập người ngồi đổi |
| `23007` | `ps` (phỉnh mới của từng khách) cộng vào `bs`, `tTU` |
| `23016` | nối sau người chơi thật, tới `pS` |
| `23006` | `ps`: `m` là tiền bàn ảo giữ cho khách (không bao giờ là số dư), `wm` là tiền về **theo ô thưởng của chính ván đó** (`Paytable.ReturnMultiple`, cùng luật với người chơi) |
| `23008` | mỗi dòng dưới `uid`/`fu` của khách nói |

Chat của khách gõ như người thật (`Games/Bots/ChatHand.cs`; chủ dự án 26/12), lời lấy ở `Games/BauCua/BauCuaGuestLines.cs` — thêm ba
chuyện của riêng bản này: **cửa đang sáng**, **ô nhân to**, và **vừa ăn trúng ô Bonus**. Không lặp lại dòng nào trong 50 dòng gần nhất;
dòng cũ còn nguyên khi vào lại bàn và qua một lần deploy (`game.chat_tail`).

Mã: `Games/BauCua/Bonus/BauCuaBonusNarrator.cs` (ghép khách vào khung), họ `Games/BauCua/BauCuaVirtualTable.cs` (tiền, phỉnh, trả
thưởng theo ô), `BauCuaCrowd.cs` (ai đang ở bàn), `BauCuaBotChatter.cs` (nói gì, lúc nào). Trang quản trị đọc bàn ảo ở
`game.virtual_table_shown` (V975, phòng `''`), ghi mỗi 2 s.

## 5. Lệnh lên (`["6","MiniGame","bauCuaBonusPlugin",{…}]`)

| `cmd` | Thân | Gửi khi | Server |
|---|---|---|---|
| 23000 | `{}` | Vào scene (BCC:125-128), socket mini đăng nhập lại (BCC:222-225), trở lại tab sau > 5 s (di động) / > 10 s (BCC:540-549) (BRH:23-28) | Đăng ký nghe bàn; trả `23000` (mục 6.1) |
| 23001 | `{}` | Rời scene (BCC:129-136), trước khi đăng ký lại (BCC:545) (BRH:29-34) | Thôi gửi khung bàn. Không trả lời |
| 23002 | `{b, aid: 1, eid}` | Bấm một cửa: `b` = phỉnh đang chọn, **cộng thêm** vào cửa `eid`. Client chặn khi chưa mở cược hay thiếu tiền (BBI:50-60). Không gửi `sid` dù có truyền (BRH:35-43) | Cược vào ván đang mở lúc khung tới. Nhận ⇒ `23002` cho riêng người đó (mục 6.2); từ chối ⇒ khung lỗi (mục 6.8) |
| 23010 | `{b: [{eid, v}], sid, aid: 1, iRB: false}` | "Đặt lại" hoặc "x2": mỗi cửa của ván trước nhân 1 hoặc 2 (BCC:488-522); tự đặt lại (`holdRebet`, BCC:117-119) gọi cùng đường (BRH:51-60) | Nhận hay từ chối **cả lệnh**. `sid` ≠ ván đang mở ⇒ từ chối "Đã hết thời gian đặt cược." [ĐỊNH NGHĨA]. Nhận ⇒ `23010`, cùng dạng `23002` |
| 23008 | `{mgs}` | Gửi chat (BCH:143-148; BRH:44-50) | Như chat socket mini của Tài Xỉu (độ dài, nhịp, lọc chữ). Gửi lại `23008` cho mọi người đang nghe, kể cả người gửi: client không tự hiện dòng của mình (BCH:169-175) |
| 23016 | `{pS: 200, pI: 0}` | Menu → danh sách người chơi (BMM:26-31; BRH:61-68) | Trả `23016` (mục 6.7) |

`aid`, `iRB`: đọc và bỏ qua. Client không gửi `23004` (`FETCH_HISTORY`), không gửi `23020`, `23021`, `23022` [ĐO: `grep` các tên ở
BCM:1-16 trên cả `assets/`].

Mọi `23002`, `23010` đều có trả lời (nhận hoặc khung lỗi), không bao giờ im lặng.

## 6. Khung xuống (`[5,{cmd,…}]`)

Quy ước chung [ĐỊNH NGHĨA, theo client]:
- `uid` là **chuỗi** ở mọi khung: client so bằng `localeCompare` (PUM:66, 137) và `!==` với `userID` (GJR:56).
- `bs` luôn là **mảng**, kể cả rỗng: `if (t.bs || 0 != t.bs.length)` ném lỗi khi `bs` thiếu (GCC:316; GBI:66) — mục 12.
- `eid` đời B ở mọi chỗ (mục 3.1). Tiền là số nguyên.

### 6.1 `23000` — ảnh chụp cho người vừa đăng ký (BCC:232-292)

| Ô | Khi | Nghĩa, dòng đọc |
|---|---|---|
| `sid` | luôn | Mã ván (số; `toString`, BCC:461-466) |
| `gS` | luôn | 1 / 2 / 3 (mục 4) |
| `tFB`, `tFD` | luôn | 15000, 3000 (ms; BCC:234-236) |
| `rmT` | `gS` 2, trước khi đóng | ms còn tới lúc đóng; client chạy thanh từ đó, ngừng cược khi còn ≤ `tFD` (BCC:267-278) |
| `bse` | `gS` 2 **sau khi đóng**, và `gS` 3 | Ô thưởng của ván (mục 6.4). Trước khi đóng: **không gửi** (mục 7) |
| `bs` | luôn (mảng) | `[{eid, b, v}]` đủ sáu cửa: `b` của mình, `v` tổng cả bàn (BCC:251-253; BBI:61-81; GBI:65-78; BCO:59 qua GCC:383-410) |
| `ps` | `gS` 2 | Người ngồi ghế có cược: `[{uid, b: [{eid, v}]}]` (BCO:166-173) |
| `tPs` | luôn | Người ngồi ghế: `[{uid, dn, m, a, b?}]` (BCC:254-256; GJR:47-118). Client bỏ chính mình, xếp theo `m`, lấy 7 người giàu nhất (scene có 7 ghế [ĐO]) |
| `tTU` | luôn | Số người ở bàn, gồm mình; client hiện `tTU − 1` (BCC:615-619) |
| `cH` | luôn | Chat gần nhất: **mảng** `[{uid?, fu, mgs}]` (BCC:233; BCH:161-168; CD:265-281). Thiếu thì lần chat sau ném lỗi (`historyChats.push`, BCH:170) |
| `htr` | luôn | 30 ván gần nhất, cũ trước: `[{sid, d, bse}]` (BCC:284-289; BST:41-53; RIU:15-45) |
| `rs`, `eW`, `p` | `gS` 3 | Như `23006` (mục 6.5): client dựng lại kết quả không hoạt cảnh (BCC:258-265; BDL:93-102; BBI:63-70) |

### 6.2 Tiền của chính mình: `23002`, `23010` (chỉ gửi đúng người)

`{cmd, bs: [{eid, b, v}]}`, đủ sáu cửa: `b` = tổng mình đã cược ở cửa đó trong ván (cộng dồn), `v` = tổng cả bàn (gồm mình, người ngồi
ghế, khách ảo).
- Client dựng lại cược của mình từ các cửa có `b ≠ 0` (BCC:566-587): thiếu cửa ⇒ "Đặt lại" ván sau thiếu cửa đó.
- Phỉnh bay theo phần chênh `b − b cũ` (GCC:314-338).

### 6.3 Nhịp cược của bàn: `23007`, `23020` (gửi mọi người đang nghe)

| `cmd` | Thân | Khi [ĐỊNH NGHĨA] | Dòng đọc |
|---|---|---|---|
| 23007 | `{bs: [{eid, v}], ps: [{uid, b: [{eid, v}]}], tTU, tPs?}` | Mỗi 400 ms trong lúc nhận cược, khi bàn có cược mới (nhịp 901 của họ, thiết kế §4.11) | BCC:190-194; GCC:339-410 (phỉnh người ghế theo `ps`, phần còn lại của `v` là "người khác"); GBI:79-86 |
| 23020 | `{tPs, tTU}` | Ngay sau `23005`, khi ghế đổi | BCC:209-212 |

### 6.4 Ô thưởng `23026` (gửi mọi người đang nghe)

`{cmd: 23026, sid, bse: [{eid, mc, pm}]}` — gửi **sau** `COMMIT` của giao dịch đóng (mục 7).
- Client tô đen các cửa, hiện ô ở cửa `eid` (BCC:369-401; BBI:183-188), ẩn thanh đếm (BCC:203).
- Bảng A: `bse` có đúng một phần tử; bảng B: hai, `eid` khác nhau.

### 6.5 Kết quả `23006` (gửi từng người, sau `COMMIT` của quyết toán)

| Ô | Nghĩa | Dòng đọc |
|---|---|---|
| `sid` | Mã ván | BCC:352-355 |
| `rs` | `{d: [e1, e2, e3], bse}`: ba con theo thứ tự gieo (client tự xếp, BU:118-121), kèm ô thưởng | BDL:73-92; BPR:16-22; BCC:342-345, 351 (đẩy vào thống kê) |
| `eW` | `[{eid}]`: các cửa có ít nhất một con, tăng dần, mỗi cửa một lần | BCC:347-348; BBI:154-182; BCO:39-45 |
| `p` | `{wm, ews: [{eid, wm}]}` của mình: `wm` tổng trả về ví, `ews` từng cửa có trả > 0. Không cược thì `{wm: 0, ews: []}` | BCC:309-322, 323-340; BBI:155-163 |
| `ps` | Người ngồi ghế được trả: `[{uid, m, wm}]`, `m` = tiền sau khi trả | BCO:44; GPS:123-136 |

- `wm`, `ews[].wm`: tiền trả **gồm vốn** (số tiền về ví), không phải tiền lời [ĐỊNH NGHĨA; câu 6]. Bảng "+`wm`" (BCC:601) và chữ "Nhận"
  của lịch sử (BU:213-215) đều là tiền nhận về.
- Cửa có ô thưởng, ra đúng `mc` viên ⇒ client tự nhận ra "thắng thưởng" (BU:122-132; BBI:158) và chạy hoạt cảnh thưởng; `isMeWinBonus`
  khi mình có tiền ở cửa đó (BBI:143-145).

### 6.6 Chờ ván `23022` (gửi mọi người đang nghe)

`{cmd: 23022}` (BCC:213-216; BDL:110-113; BBI:86-88).

### 6.7 Danh sách người chơi `23016` (chỉ gửi người hỏi)

`{cmd: 23016, ps: [{uid, dn, m, a}]}`, **gồm chính mình**, tối đa `pS` người.
- `ps.length ≤ 1` ⇒ "Không có người chơi trong danh sách này." (BCC:205-208).
- Popup xếp mình đầu, rồi theo `m` giảm dần (PUM:66).
- `a` = tên avatar dạng `AvatarN` trong atlas của client (GJR:113; PUM:134-146). Atlas `assets/resources/c6-resources/avarta.plist` có
  60 khung `Avatar0` … `Avatar59` ở cả hai client [ĐO 16/12: đếm khoá `AvatarN` của plist]. Server gửi `Avatar{n − 1}` cho avatar
  n ∈ 1..60 của người chơi, ngoài khoảng đó `Avatar0` [ĐỊNH NGHĨA] (`BauCuaBonusFrames.Avatar`).

### 6.8 Khung lỗi `[5,{cmd: 1, mgs}]`

Quy tắc chung của socket mini: **không gửi `c`** (`HOP-DONG-TREN-DUOI.md` §3.6). `c` 3001, 3010 làm client im lặng (MGN:954-956; GLB:12-15).
Chữ: bộ chữ E8 của họ, chủ duyệt 2026-10-09 (`backend/src/Platform.GameHost/Games/BauCua/BauCuaMessages.cs`):

| Tình huống | Chữ |
|---|---|
| Ngoài pha nhận cược; `23010` có `sid` cũ | "Đã hết thời gian đặt cược." |
| Thiếu tiền | "Số dư không đủ." |
| Dưới mức / quá trần một cửa | "Mức cược tối thiểu là 1.000." / "Mức cược tối đa mỗi cửa là 100.000.000." |
| Phiên đăng nhập hết | "Phiên đăng nhập đã hết hạn. Vui lòng đăng nhập lại." |
| Quá nhịp / hệ thống bận | "Thao tác quá nhanh, vui lòng thử lại." / "Hệ thống đang bận, vui lòng thử lại." |
| `eid`, số tiền sai dạng | "Cược không hợp lệ" |
| Ván huỷ-hoàn | "Phiên #`sid` đã bị huỷ do sự cố máy chủ. Tiền cược đã được hoàn lại." |

### 6.9 Không dùng

- `23021` (`KICK_USER`): client nhận `{cmd: 23021, c: 3006}` thì về sảnh, "KickUser" (BCC:164-171). Đề xuất **không bao giờ gửi**
  (câu 7).
- `23004`: client không gửi.

## 7. Không lộ ô thưởng

- Ô thưởng **chưa tồn tại** trước khi đóng: rút trong chính giao dịch đóng cược, ghi vào ván bằng cập nhật có điều kiện (trạng thái mở →
  đóng, CLAUDE.md quy tắc 18). Không có gì để lộ.
- Không khung nào trước `COMMIT` của giao dịch đóng mang `bse` có phần tử: `23000` ở `gS` 2 trước khi đóng không có `bse`; `23007`,
  `23020` không bao giờ có.
- Xúc xắc (họ: rút và lưu lúc mở, thiết kế §4.3) không ra dây trước `23006`: `23000` trong pha thưởng không có `rs`, `eW`.
- `317` của quyết toán có thể tới **trước** `23006` (đi qua outbox); không lộ vì nhãn số dư đã thôi chạy từ lúc client tự ngừng cược (mục 9).
- Bài kiểm: ghi mọi khung xuống của một ván, khẳng định không khung nào trước lúc đóng có `bse` khác rỗng, không khung nào trước `23006`
  có `rs`. Đột biến rút ô lúc mở và đưa vào `23000` phải đỏ.

## 8. Tiền

### 8.1 Bảng trả (gồm vốn) [ĐỊNH NGHĨA theo A16]

`k` = số viên ra đúng con của cửa:
- cửa mang ô thưởng `(mc, pm)` và `k = mc` ⇒ `cược × (1 + pm)`;
- còn lại ⇒ bảng của họ: `k` 0 → 0, 1 → 2, 2 → 3, 3 → 4 (`backend/src/Games.BauCua/Paytable.cs`).

Phế 0. Lợi thế nhà cái nằm trong bảng: RTP **97/100** đúng tới phân số (mục 2).

### 8.2 Đường tiền (họ `BauCua`, CLAUDE.md §3)

- Cược, ký quỹ, quyết toán: như họ (thiết kế §4.4). Ký quỹ `BauCuaRoundEscrow` (AK 23), tham chiếu `BauCuaRound` (RK 7); bảng ván
  `game.baucua_round` có `game_id`. Bản `Bonus` không thêm loại tài khoản hay loại tham chiếu.
- Quyết toán cả ván là **một** giao dịch nhiều bút toán, tổng bằng 0. Mọi số là số nguyên, không có phép chia.
- Trả lớn nhất của một cửa lúc nhận cược: chưa biết ô ⇒ `cược × 201` (bảng A; bảng B: 101). `GateLimits` kiểm 100 tr × 201 = 20,1 tỷ
  ≤ 2^53 − 1.
- Ô thưởng lưu ở ván: con, `mc`, `pm`, kèm `CHECK` (đủ ba hoặc không có; `mc` 1..3; `pm` 1..1.000.000 ở V710, siết `pm` ≥ 2 bằng
  `ck_baucua_round_bonus_profit` ở V712–V713; luật thuần: `BonusCell.LeastPayout`).
- Đối soát tính lại tiền từ xúc xắc + ô đã lưu: `BauCuaRoundReturnsFollowItsDiceAndCells`
  (`backend/src/Platform.Infrastructure/Reconciliation/LedgerReconciler.BauCua.cs`; gói 2 đặt tên `BauCuaBonusRound…` và chỉ đọc ván
  có ô, gói 3 mở cho cả họ). Với mỗi ván trạng thái 3, câu SQL tính lại từng cược theo bảng 8.1 (ván không ô: bảng của họ), tỉ lệ viết
  ngay trong câu, không đọc `Paytable`, rồi so với `returned` đã lưu. Lý do: quyết toán trả sai bội số thì lưu và ghi sổ cùng một số
  sai, `BauCuaRoundPaidEachPlayerItsReturn` không thấy được. Bài: `BauCuaBonusReconciliationTests` (ván có ô),
  `BauCuaReconciliationTests` (cả họ).

### 8.3 Cần gạt của admin (`THIET-KE-ADMIN-CAN-THIEP.md` §3.2)

Trong giao dịch đóng, theo thứ tự:
1. rút ô thưởng;
2. đặt kết quả (chỉnh cầu) nếu có lệnh — lệnh mang kèm **hai ô admin tự chọn** (V956, mục 8.4): có thì chúng thay hẳn ô vừa rút;
3. không thì "auto thua": `AutoLose.Worst` chọn xúc xắc giữ cho nhà cái nhiều nhất **khi đã biết ô thưởng** — `HouseNet` tính bằng bảng
   trả có ô (`backend/src/Platform.Infrastructure/Games/BauCua/BauCuaRoundStore.cs`, đoạn đóng cược).

Bàn ảo (nếu bật, câu 8): tiền khách ảo chỉ để nhìn, không dòng DB (thiết kế §4.11). Tiền thắng của họ tính bằng cùng bảng trả có ô, để
màn hình khớp.

### 8.4 Đặt ô thưởng từ trang chỉnh cầu (V956)

Lệnh chỉnh cầu của họ `BauCua` (`game.baucua_result_override`) nay mang thêm ba cột mảng: `bonus_gates`, `bonus_dice`, `bonus_payouts` —
cả ba cùng NULL (lệnh chỉ đặt xúc xắc, như trước), hoặc cùng dài đúng `CellsPerRound` ô. `CHECK ck_bcro_cells` giữ: cửa 0..5 và khác nhau,
số viên 1..3, hệ số NULL hoặc 2..1.000.000. Hệ số để trống ⇒ lúc đóng rút theo bảng của bản (`BonusDraw.PayoutFor`), đúng trọng số dòng
`mc` ấy; ô vẫn là `BonusCell` nên mọi ràng buộc của ô giữ nguyên. Ô đặt được ghi vào dòng ván cùng giao dịch đóng, nên `23026` và `23006`
nói đúng ô đó và quyết toán trả theo nó.

Trang: **Chỉnh cầu › Bầu Cua › tab "Bầu Cua Bonus"** (`backend/src/Platform.Admin/web/src/BauCua.tsx`). Trang cho thấy ô thưởng của ván đang
chạy với hệ số, "nhà cái nếu ra 3 con này" tính **có ô**, 60 ván gần nhất kèm ô của từng ván, và bảng ô của bản (mỗi dòng `mc` · `pm` kèm
xác suất). Ô "Đặt kết quả" chọn ba viên, rồi hai ô: con, số viên, hệ số (hoặc "Rút theo bảng"). Mọi lệnh ghi một dòng kiểm toán có ô đã đặt.
Trang không có hũ cho 3012 (bản này không hũ) — chỗ hũ là bảng ô thưởng.

## 9. Số dư

Như Tài Xỉu (`HOP-DONG-TAI-XIU.md` §5): server đẩy `[5,{cmd:317, As:{vip,gold,chip,safe}}]` trên **socket card** mỗi khi số dư đổi.
- Sau mỗi cược được nhận: trong pha cược, cờ `isCanGetREFRESH_MONEY` bật, nhãn số dư chạy ngay (BCC:149-163, 176-178).
- Sau quyết toán: `317` đi qua outbox nên có thể tới **trước** `23006`. Không lộ kết quả: lúc tự ngừng cược (T + 12 s) client tắt cờ
  (`noMoreBet`, BCC:620-623), `23006` giữ tắt (BCC:187), chỉ `23005` bật lại (BCC:178). Nhãn vẽ lại khi phỉnh trả bay xong
  (`refreshMoneyUI`, BCC:408-415). Người vào ở pha thưởng không có cược ở ván đó nên không nhận `317` của quyết toán.

## 10. REST và cấu hình

| Thứ | Client | Ta |
|---|---|---|
| Lịch sử cược (menu → LSC) | BMM:21-25 → `showData("vgmn_97")` (BPM:29-34; BLSC:8 kế thừa SLC) ⇒ `GET {bet_history_url}/?from=&size=5&game_id=vgmn_97`, có token (SLC:57-76) [ĐO: `numItemPerPage: 5` ở `subgames/baucuabonus/_frompack/BauCuaBonus_PopupLSC.prefab:1320`] | Tuyến C7a (`HOP-DONG-MINI-SLOT.md` §7.1) thêm nhánh `vgmn_97`, dòng ở bảng dưới |
| Xếp hạng (menu → BXH) | `showPopupXepHangGame(97)` (BMM:52-56) ⇒ `vgmn_97` (PXH:237-238) thuộc `isEnableChooseType` (PXH:361-362), không thuộc `isEnableChooseDate` (PXH:358-360) ⇒ `GET {rankingConfig.urlRanking}top/vgmn_97/{weekly\|daily}/win` (PXH:416-427). Bảng trái (Tổng thắng / hũ) bị ẩn cho 97 (PXH:428-441) ⇒ chỉ tab Tổng thắng; tiêu đề "CAO THỦ BẦU CUA BONUS" (PXH:354-355) | Tuyến C7c (`HOP-DONG-TAI-XIU.md` §6) thêm nhánh `vgmn_97`: ròng của người thật trên các ván của bản đã quyết toán, trong ngày / tuần nghiệp vụ. Không gửi `date`, `next`, `prev` [ĐỊNH NGHĨA]. Từ 26/12 bảng có cả người ảo (`../../THIET-KE-QUAN-LY-BOT.md` §16.4) |
| FAQ (menu → FAQ) | `showPopupFAQRemote("bauCuaBonus")` (BMM:16-19), không truyền hướng ⇒ prefab ngang, đọc `URLs` | Profile gửi khoá `bauCuaBonus` trong `popupFAQRemoteConfig`: một trang ngang 1200×520 `/faq/baucuabonus-rules-landscape-<sha8>.png` (`SimmsJsonRest.Faq.cs`), vẽ từ `tools/faq-images/baucuabonus.json`. Nội dung: cách chơi, trả thường (x2 · x3 · x4, gồm vốn), hai ô thưởng mỗi ván và cách ăn 1 + hệ số, bảng hệ số, mức cược 1.000 – 100.000.000 mỗi con. `BauCuaBonusRulesImageTests` ghim từng số vào mã |
| Danh sách người chơi | `23016` (mục 6.7). Trả lời mở popup dùng chung của prefab `TX/popupUserXDLiveV2` (BCC:207-209 → `CommonPrefabsManager.showPopupAllUserXDLiveV2`); `ps` từ 1 dòng trở xuống thì chỉ hiện "Không có người chơi trong danh sách này.". Lớp của popup khác tên ở hai cổng: Hitclub `PopupPlayerListXDLiveV2` (`assets/scripts/T642/CommonPrefabsManager.ts:1142-1156`), Go88 `PopupUserBauCuaMoreNew` (`…/T641/…:2126-2138`) — `BauCuaBonusPopupPlayerList` của chính game là mã chết, không ai gọi | — |

**Dòng lịch sử cược** (`_source`; SLC:111-125 thêm `sessionId = _source.id`) [ĐỊNH NGHĨA, theo C7a]: một dòng mỗi **ván** của người
đó (đã quyết toán, hoặc đã huỷ-hoàn), mới trước.

| Ô | Ta gửi | Client hiện |
|---|---|---|
| `id` | `sid` | dự phòng cho "#Phiên" (BHI:54-58) |
| `created_time_ts` | epoch mili giây lúc cược đầu tiên của ván | "dd-mm-yyyy hh:mm:ss" (BHI:33; BU:25-28) |
| `game_stake` | tổng cược của ván | BHI:34 |
| `game_winlost` | ròng: trả − cược; huỷ-hoàn: 0 | `+` xanh / đỏ / "0" (BHI:63-74) |
| `game_ticket_status` | `Win` / `Lose` / `Draw` theo dấu của `game_winlost`; huỷ-hoàn: `REFUND` | `REFUND` ⇒ "0" trắng (BHI:75-83) |
| `game_your_bet` | **chuỗi** JSON `{"sid", "rs": {"d"}, "bse", "bs": [{"eid", "b"}], "tW"}`; `tW` = trả gồm vốn. Huỷ-hoàn: `{"sid", "pBS": [{"eid", "b"}]}`, không `rs` | "#`sid`", ba con kèm dấu ô thưởng (BHI:45-53; RIU:15-45), chữ "Kết quả Bầu, Cua, Gà. Đặt Bầu(x10): 10,000, Cua: 5,000. Nhận 115,000." (BU:146-217). Có `try` quanh `JSON.parse` (BHI:36-40) |
| `amount_after` | không gửi (như C7a) | — |

## 11. Mã thương hiệu và ô sảnh

**Mã thương hiệu** (câu 3). `getBrandCodeConfig() = getConfig("app_info").brandCode` (RAI:2-7). `getConfig` trả `null` khi profile
không có khoá (GCM:443-445). Profile của ta lúc đó không gửi `app_info` (từ 26/12 gửi `app_info.brandCode` = `bc114102`, nhóm G0:
`backend/src/Platform.Api/Dialects/SimmsJson/SimmsJsonProfile.cs`) ⇒ **TypeError** ngay lúc vào game [SUY, chưa chạy]:
- `setPlayerInfo` ở `onLoad` (BCC:116, 467-469);
- danh sách phỉnh (BCF:14-17), chat (BCH:42-44), phỉnh và nút phỉnh (bundle `T013/BauCuaBonusChipItem.ts:24`,
  `T010/BauCuaBonusChipSelectorItem.ts:16`).

Nhóm G0 (GBR:20: `bc114102`, `bc114103`, `bc114121`, `bc112120`, `bc119070`, `bc114118`, `bc118116`, `bc114114`) được phỉnh 1K … 50 tr
và khung chat `chatPrefabHit` (BCH:43-44) [SUY: G0 là nhóm thương hiệu Việt của Go88/Hitclub]. Nhóm khác được phỉnh 1 … 100K (dưới mức
tối thiểu 1.000 của họ).

Hai cách:
- **(a)** profile gửi `app_info.brandCode` một mã G0, như bản gốc hẳn đã gửi [SUY]. Nhưng client gọi `getBrandCodeConfig()` 50 lần
  [ĐO: `grep`], 41 lần ngoài game này (`T024/BrandUtils.ts:16-37`, Hắc Hồng, Tam Hoa, Russian Roulette, DGL, Sportbook…); mã còn vào
  `bid` của cmd 20 (`HOP-DONG-DANG-NHAP.md` mục 4.1) ⇒ phải soát từng chỗ trước khi bật.
- **(b)** vá client: `getBrandCodeConfig` không ném khi thiếu `app_info`, và Bầu Cua Bonus dùng nhóm G0 khi không có mã. Gọn, chỉ chạm
  game này.

Đề xuất **(b)** cho Pha 2; (a) để khi có việc cần mã thương hiệu thật.

**Ô sảnh** (câu 4). Sảnh lấy `configLobby.lobbyInfo` của server nếu có, không thì lấy bản đóng gói (LVC:335-339). Profile gửi
`configLobby: {}` ⇒ dùng `_frompack/configLobby.json`, **không có ô `vgmn_97`** ⇒ không vào được game.
- Ô cần có [SUY: theo LGLH:85-105 — có `sceneName` thì mở scene]: `{id: "vgmn_97", sceneName: "BauCuaBonus", type: "mini", icon: "icon lobby 4",
  anim: "baucuabonus", nodeType: "NodeSpine", …}`. Spine `Spines/icon lobby 4/icon lobby 4.json` có sẵn hoạt cảnh `baucuabonus` [ĐO].
- **(a)** vá client: thêm ô vào `_frompack/configLobby.json` của cả hai client. **(b)** server gửi `configLobby.lobbyInfo`: phải chép cả
  danh sách đóng gói (nó thay toàn bộ, LVC:336-339).
- Đề xuất **(a)**. Đây là thay đổi người chơi thấy ⇒ lead / chủ duyệt.
- Lead chốt (a) 16/12. Đặc tả vá: V-BCB-5 ở [`VA-CLIENT.md`](VA-CLIENT.md). Khác chỗ đoán ở trên: `type` là `Mini` (chữ hoa) vì game chạy
  trên socket mini — `Mini` thì sảnh chặn khi socket mini chưa mở (LGLH:145-150); `mini` chữ thường (như Aviator) không qua chặn nào.

## 12. Lỗi sẵn của client

| # | Lỗi | Dòng | Xử lý |
|---|---|---|---|
| BCB1 | `if (t.bs \|\| 0 != t.bs.length)` ném lỗi khi thiếu `bs` | GCC:316; GBI:66 | Server luôn gửi `bs` là mảng (mục 6). Không vá |
| BCB2 | Thống kê `push` rồi `shift` mỗi ván: lịch sử ngắn hơn 30 ván **không bao giờ dài thêm**; thiếu `htr` thì bảng trống mãi | BST:41-53 | Server gửi 30 ván gần nhất. Vá: chỉ `shift` khi dài quá `totalItems`: V-BCB-2, đã phát hành 26/12 (gói X) |
| BCB3 | `_allowPlaceBet` mặc định `true` (BCC:92) và không bị tắt khi đăng ký vào lúc `gS` 1 hay pha thưởng (BCC:258-283): bấm cửa vẫn gửi `23002` | BCC:92, 258-283 | Server từ chối "Đã hết thời gian đặt cược." Vá: tắt khi không ở pha cược: V-BCB-3, đã phát hành 26/12 (gói X) |
| BCB4 | Thiếu `app_info` ⇒ TypeError | RAI:5-7 | Mục 11, câu 3: V-BCB-4, đã phát hành 26/12 (gói X) |
| — | Nhãn số dư: `317` của cược cuối tới sau lúc client tự ngừng cược thì nhãn chưa vẽ lại, tới `317` kế | BCC:153, 620-625 | Không vá: số `gold` vẫn đúng (`HOP-DONG-TAI-XIU.md` §5) |
| BCB5 | Rời bàn trong vòng 1 giây sau khi header bật: `delayActiveButtonBack` đợi 1 s rồi đặt `interactable` trên nút đã huỷ ⇒ `TypeError: Cannot read properties of null (reading 'color')` ở console. Của **mọi game** (header dùng chung), không phải riêng 3012 | Hitclub `assets/scripts/T639/HeaderUi.ts:327-339`; Go88 `assets/scripts/T638/HeaderUi.ts:375-387` | Người chơi không thấy gì (nút vẫn bật lại ở lần vào sau). **Chờ gói client**: `case 1` kiểm `cc.isValid(t)` trước khi đặt. `e2e/genb-baucuabonus-flow.mjs` tạm bỏ qua đúng lỗi này (`KNOWN`) |

## 13. So với Bầu Cua Sunwin ([`../../HOP-DONG-BAU-CUA.md`](../../HOP-DONG-BAU-CUA.md))

| Thứ | Sunwin (Lộc Thú 16, Classic 12) | Bầu Cua Bonus đời B |
|---|---|---|
| Socket | Socket game của Sunwin (Dual cho 16; hợp đồng §4, §9) | Socket mini, chỉ JSON |
| Thứ tự `eid` | 0 Nai … 5 Tôm (= `Animal`) | 0 Bầu … 5 Nai: bảng đổi (mục 3.1) |
| Trả | 2 / 3 / 4 gồm vốn, RTP 199/216 | Thêm ô thưởng, RTP 97/100 (mục 2) |
| Pha | Cược → mở → trả | Cược → **pha thưởng** → mở (đã quyết toán) → chờ (mục 4) |
| Cửa sổ cược | 20 s (thiết kế §4.2) | 15 s (client ngừng ở 12 s) |
| Hũ | Lộc Thú: Mô hình A bản 2 | Không |
| Cược | `SELF_BET {eid, v}` cộng thêm; `BET_MULTI` nhiều cửa (thiết kế §4.5) | `23002 {b, eid}` cộng thêm; `23010` nhiều cửa, cả lệnh |
| Bàn ảo | Lộc Thú: có (thiết kế §4.11) | Đề xuất dùng lại (câu 8) |

## 14. Hitclub khác gì

Dây: **không khác** (mục 0). Chỉ khác đường dẫn và số dòng:
- Thư mục bundle: Go88 `T010` … `T014`, `T016` = Hitclub `T009` … `T013`, `T015`. Mã chung: Go88 `scripts/T010` = Hitclub `scripts/T009`;
  `T015` = `T014`; `T016` = `T015`; PUM `T009` = `T008`.
- MCH: `T643/MessageCardGameHandler.ts`, `BAUCUA_BONUS` :123 và :194.
- MGN: `onReceiveMessageMiniGame` :889, `onErrorMessage` :938 (Go88 :894, :943).
- PXH: các dòng dẫn cộng 2 (`BAUCUA_BONUS` :239-240, :356; `isEnableChooseType` :364; ẩn bảng trái :435).
- GCM `getConfig` :453; CPM `T642/CommonPrefabsManager.ts`, `showPopupFAQRemote` :2131; LVC `initGameIcons` :386-390.
- Ô sảnh: cũng không có `vgmn_97` [ĐO].

## 15. Việc phải làm

**Trạng thái 16/12** (gói 1 đã gộp main `50a6bf27`, lead thêm golden `79ddcc94`; gói 2 trên nhánh `game/baucuabonus3012`):
- Xong: 1 (`44d6a44d`); 2 (`44d6a44d`; lịch của bản ở `11f2c558`, mục 4); 3 (V710–V711 `897aac0e`, công tắc `515e910d`); kho ván rút ô
  lúc chốt (`7df8b574`); 4 (`11f2c558`); 6 (`af878fde`); 7 (`967128c8`: không đặt ô, câu 9); 8 (bài đối soát ván 3012, `50a6bf27`; gói 2 dời
  nó sang `BauCuaBonusReconciliationTests`).
- Gói 2 (lead soi sau khi gộp): đối soát tính lại tiền từ xúc xắc + ô (mục 8.2); `pm` ≥ 2 ở `BonusCell` và V712–V713.
- 5: lead TẮT (câu 8) ⇒ không nối bàn ảo, không bot chat.
- Bảng ô thưởng: xong 27/12, bảng B (`BauCuaBonusGame.Table`, mục 2), kèm bài vét cạn 97/100.
- Còn (chat Bầu Cua, từ 27/12): khách ảo và chat ảo ở bàn này (câu 8 đổi theo ý chủ ở đợt 4), ảnh luật cho nút "?" (câu 10).
- Client: V-BCB-2, V-BCB-3, V-BCB-4 đã phát hành 26/12 (gói X), V-BCB-5 không làm (server phát ô sảnh). Ghi ở [`VA-CLIENT.md`](VA-CLIENT.md) (Hitclub: cùng mục ở
  [`../hitclub/VA-CLIENT.md`](../hitclub/VA-CLIENT.md)). Lúc viết: vào game trên client thật cần V-BCB-4 (câu 3) và V-BCB-5 (câu 4).
- Kiểm đầu–cuối trên client thật (đoạn cuối mục này): **chưa chạy** — chờ bảng và bản build mang vá.

Server (plan gửi lead gốc 2026-12-16, đợt 3 chat #9; migration V710–V719):
1. **Luật thuần** `Games.BauCua/Bonus/`: ô thưởng (con, `mc`, `pm`), bảng đã duyệt, rút bằng `IRandomSource` tiêm vào, bảng trả có ô.
   Bài vét cạn 216 × sáu con × bảng ⇒ đúng `97/100`. Đột biến: đổi một trọng số; `k == mc` thành `k >= mc`; `1 + pm` thành `pm` — mỗi cái phải đỏ.
2. **Họ nhận bản**: `RoundRules.Settle` nhận ô; trả lớn nhất theo bản (201); `AutoLose.Worst` tính `HouseNet` có ô; `RoundSchedule`
   theo bản (15 s / 4 s / quyết toán rồi 13 s / 2 s, mục 4). Lịch và bảng trả của Sunwin giữ **từng byte**, có bài kiểm.
3. **Migration**: công tắc (ĐÓNG) cho mã chuẩn; các cột ô thưởng ở `game.baucua_round` kèm `CHECK`; không backfill. Thử bằng
   `PostgresFixture.MigrateThroughAsync` trên DB có ván ở mọi trạng thái (CLAUDE.md §4: template rỗng là xanh giả).
4. **Dây đời B**: plugin `bauCuaBonusPlugin` → mã chuẩn; bảng `eid` ↔ `Animal` một chỗ (mục 3.1); lệnh mục 5; khung mục 6; `317` có thể tới
   trước `23006` (mục 9). Bài không lộ (mục 7), có đột biến.
5. Bàn ảo và bot chat dùng lại của họ (`BauCuaCrowd`, `BauCuaVirtualTable`, chatter) nếu lead duyệt câu 8; mặc định TẮT trong mã.
6. REST: nhánh `vgmn_97` ở C7a (mục 10) và C7c.
7. Admin: đặt kết quả, auto thua cho mã mới (thêm vào `AutoLose.tsx`); đặt ô thưởng nếu lead duyệt câu 9.
8. Đối soát của họ đi qua `game_id` mới; tính lại tiền từ xúc xắc + ô đã lưu.

Client (`VA-CLIENT.md` cổng; Go88 và Hitclub cùng vá; đã phát hành 26/12, gói X): BCB2, BCB3 (lỗi client, không đổi luật);
mã thương hiệu (câu 3); ô sảnh (câu 4).

Kiểm đầu–cuối trên client thật (CLAUDE.md §4), cả Go88 lẫn Hitclub: mỗi lệnh mục 5; mỗi khung mục 6 (socket mini chỉ có JSON); đăng ký
vào lúc `gS` 1, `gS` 2 trước và sau khi đóng, `gS` 3; một ván thắng thưởng đủ hoạt cảnh; lịch sử cược, xếp hạng, danh sách người chơi, chat.

## 16. Câu hỏi cho lead cổng

1. **Mã chuẩn** — ĐÃ CHỐT: **3012**, lead chung cấp 2026-12-16 (bản chỉ-cổng thứ hai của họ `BauCua`: 3000 + 12; 2012 đã là bản
   `FourReels` của Bầu Cua 14). Ghi ở `../README.md` §5.
2. **Bảng ô thưởng** (chủ duyệt, A16): bảng A (một ô mỗi ván, tới ×200, trúng 1/66 cược) hay bảng B (hai ô, tới ×100, trúng 1/40), hay
   bảng khác. Cả hai ra đúng RTP 97/100 (mục 2). — **Chốt 27/12: bảng B** (chủ: bám theo client; lý do ở mục 2).
3. **Mã thương hiệu**: (b) vá client cho game này (đề xuất), hay (a) profile gửi `app_info.brandCode` G0 và soát 50 chỗ đọc (mục 11)?
   — **Lead 16/12: (b)**, vá V-BCB-4.
4. **Ô sảnh**: (a) vá `_frompack/configLobby.json` của cả hai client (đề xuất), hay (b) server gửi cả `configLobby.lobbyInfo` (mục 11)?
   — **Lead 16/12: (a)**, vá V-BCB-5.
5. **Nhịp**: cược 15 s (client ngừng ở 12 s), pha thưởng 4 s, quyết toán rồi 13 s kết quả, chờ 2 s ⇒ 34 s một ván (mục 4)? — **Lead: 34 s.**
6. **`wm`, `tW` gồm vốn** (số tiền về ví), không phải tiền lời (mục 6.5)? — **Lead: gồm vốn.**
7. **Không đuổi khỏi bàn**: không bao giờ gửi `23021` (mục 6.9)? — **Lead: không bao giờ gửi.**
8. **Bàn ảo và bot chat** cho bản này, dùng lại của họ (chủ đã duyệt cho Lộc Thú, thiết kế §4.11)? Không thì bàn chỉ có người thật.
   — **Lead: TẮT.**
9. **Admin đặt ô thưởng** cho ván kế, cạnh "đặt kết quả" và "auto thua" (mục 8.3)? Mặc định đề xuất: không, ô luôn rút ngẫu nhiên.
   — **Lead: không.**
10. **FAQ**: để rỗng như Aviator (câu 7 ở đó), hay viết một trang FAQ giải thích ô thưởng (người chơi thấy ⇒ chủ duyệt)? — **Lead: rỗng.**
11. **Vá client** BCB2 (lịch sử thống kê không dài thêm) và BCB3 (bấm cửa ngoài pha cược) vào hàng Chờ gói (mục 12)?
    — **Lead gốc 16/12:** làn game không sửa repo client nào; ghi đặc tả vào `VA-CLIENT.md` (Chờ gói), một chat client áp và build một
    lần sau. Đã ghi: V-BCB-2, V-BCB-3 (cùng V-BCB-4, V-BCB-5). Ba vá đầu đã phát hành 26/12.
