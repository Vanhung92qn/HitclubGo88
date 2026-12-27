# Hợp đồng dây — Long Tu đời B (Go88, Hitclub; lối vào `vgmn_203`; mã chuẩn 612)

Ngày: 2026-12-27 · Trạng thái: **nháp của làn** (chat 25 đợt 4, phiếu `H:\giao-viec\dot-4\25-long-tu.md` — plan đã duyệt). Client không có
ảnh luật ⇒ luật, bảng trả và nhịp là [ĐỊNH NGHĨA] của làn, đã gửi lead; lead nhắn lại nếu phải đổi.

Mục lục: 0 Phép đo hai cổng · 1 Luật và quyết định · 2 Bảng trả (hệ số theo thế bài) · 3 Socket và định tuyến · 4 Vòng đời ván và nhịp ·
5 Lệnh lên · 6 Khung xuống · 7 Chuỗi cam kết và không lộ · 8 Tiền · 9 Số dư · 10 REST và cấu hình · 11 Ô sảnh · 12 Lỗi sẵn của client ·
13 Không có bản Sunwin · 14 Hitclub khác gì · 15 Việc phải làm · 16 Câu hỏi cho lead

**Nguồn** (đọc 2026-12-27): client Go88 `C:\Hitclubgo88\Client\go88-m1`, Hitclub `C:\Hitclubgo88\Client\hitclub` (chỉ đọc);
backend `main` `1f74e7e85`.

Ký hiệu như [`HOP-DONG-TAM-HOA.md`](HOP-DONG-TAM-HOA.md): **[ĐỌC]** mở đúng dòng đó · **[ĐO]** chạy bằng máy, lệnh ghi kèm ·
**[SUY]** rút từ dòng đã đọc · **[ĐỊNH NGHĨA]** client không quy định, hợp đồng đề xuất.

Khuôn gần nhất: [`HOP-DONG-BAT-MON.md`](HOP-DONG-BAT-MON.md) và [`HOP-DONG-TAM-HOA.md`](HOP-DONG-TAM-HOA.md) (cùng socket mini, ván chung
cả phòng, có chat, có cam kết băm).

Viết tắt (đường dẫn từ `assets/`, **cùng tên tệp và cùng số dòng ở hai client**, mục 0):

| Viết tắt | Tệp |
|---|---|
| LTC · LTD · LTR | `subgames/longtu/scripts/T595/LongTuController.ts` · `…/LongTuData.ts` · `…/LongTuRequestHandler.ts` |
| LTE · LTEC · LTF | `…/T595/LongTuEntryButton.ts` · `…/T595/LongTuEntryController.ts` · `…/T595/LongTuFunction.ts` |
| LTS · LTCC | `…/T595/LongTuStatisticDataProcessor.ts` · `…/T595/LongTuChipController.ts` |
| LTPL · LTPI | `…/T595/LongTuTotalPlayerList.ts` · `…/T595/LongTuPlayerInfoCell.ts` |
| LTDV · LSCI | `…/T594/LongTuLSCDetailView.ts` · `…/T593/LSCItemLongTu.ts` |
| TCC · FPC | `…/T596/TempChatController.ts` · `…/T593/FPCChatController.ts` |
| GLBR · GLEB · GLEC | `scripts/T085/GameLiveBaseRequest.ts` · `scripts/T085/GameLiveEntryButton.ts` · `scripts/T085/GameLiveEntryController.ts` |
| GCS · SLC · CSV | `scripts/T604/GameCardSprite.ts` · `scripts/T075/SlotLSCView.ts` · `subgames/longtu/_frompack/Localization_LongTu.csv` |
| FIRE · MCH | `subgames/longtu/LongTu/LongTu.fire` · `scripts/T642/MessageCardGameHandler.ts` (Hitclub `T643/`, mục 14) |

## 0. Phép đo hai cổng (chạy lại được)

```bash
cd C:/Hitclubgo88/Client; G=go88-m1/assets; H=hitclub/assets; n=0; k=0
for f in $(cd $G && find subgames/longtu -type f ! -name '*.meta' | sort); do n=$((n+1))
  cmp -s <(sed -E 's/T[0-9]{3}/T###/g' "$G/$f") <(sed -E 's/T[0-9]{3}/T###/g' "$H/$f") || { k=$((k+1)); echo "KHAC $f"; }
done; echo "da so $n tep, $k khac"
```

Kết quả 2026-12-27 [ĐO]: **239 tệp, 2 khác**, không cái nào chạm dây:
- `scripts/T838/MaskOpacity.ts` — Hitclub để ở `T839/`; nội dung **giống hệt** sau chuẩn hoá (`diff` rỗng);
- `_frompack/LongTuLSCView.prefab` — chỉ đảo thứ tự hai component của node gốc (`__id__` 161 ↔ 163).

⇒ Dây Long Tu của hai client **giống hệt**; mọi `file:dòng` ở đây đúng cho cả hai.

Ngoài bundle [ĐO]:
- `GAMEID.LONG_TU = "vgmn_203"` (MCH:195 ở **cả hai**). **Không có hằng số `GAME.LONG_TU`**: game này chỉ có id chuỗi ⇒ khung lỗi
  `[5,{cmd:1,c:3006,gId}]` không dùng được như Tam Hoa (mục 12).
- Bundle: `"LongTu": "longtu"` (`scripts/_bundle/GameBundleConfig.ts:38`).
- Mã lệnh 15000–15024 trên **socket mini**: ngoài `subgames/longtu` không tệp nào của hai client dùng
  [ĐO: `grep -rnE '\b(15e3|1500[0-9]|1501[0-9]|1502[0-4])\b' assets --include=*.ts --include=*.js | grep -v /longtu/` ⇒ 21 tệp, mọi dòng
  là hằng mili-giây (`15e3`) hoặc `T099/TXLiveMessage.ts` của **Tài Xỉu Live trên socket Live**]. ⇒ Trên socket mini dải này là của
  Long Tu; định tuyến vẫn theo (zone, plugin), không theo `cmd` (CLAUDE.md §8).

## 1. Luật và quyết định

**Ảnh luật trong client: không có** [ĐO]: nút luật mở `PopupFAQRemote` với `setGameID(GAMEID.LONG_TU, 0)` (LTF:57-65) ⇒ ảnh tải từ xa,
server cấp (mục 10); CSV có 10 khoá, không khoá nào nói luật hay hệ số (CSV:2-11). ⇒ Luật dưới đây rút từ mã client; phần client không
quy định là [ĐỊNH NGHĨA].

| Điều | Client | Server |
|---|---|---|
| Hai bên | **Xanh** (`WiningSide.BLUE = 1`) và **Đỏ** (`RED = 2`); hoà `DRAW = 3` (LTD:25-29) | Bên 1 xanh · 2 đỏ · 3 hoà, một chỗ ở dây |
| Lá bài | Mỗi bên **4 lá**, mã lá 0..51 kiểu Mậu Binh: `setTextureWithCode(code, GAME.BINH)` (LTE:70-76; GCS:126-142 — chất `code % 4 + 1`, số `⌊code/4⌋ + 1`) | Một bộ 52 lá, 8 lá **khác nhau**, rút bằng RNG mật mã lúc mở ván |
| Điểm | `getCardValue(code) = ⌊code/4⌋ + 1` ⇒ **A = 1 … K = 13** (LTD:91-93). Tổng 4 lá hiện ở ô cuối mỗi bên (LTC:429-443) | Điểm một bên = tổng 4 lá, 4..52 |
| Thắng | Client **không tự tính**: điểm cuối và bên thắng do server gửi (`rs.bSS`, `rs.rSS`, `rs.wS`, LTC:634-638) | Bên điểm cao hơn thắng; bằng điểm ⇒ **hoà** |
| Vòng cược | **3 vòng** (ảnh `*_TEXT_DETAIL_ROUND_1..3`, `*_TEXT_STATISTIC_TURN_1..3` + `FINAL_TURN`); vòng `k` lật lá thứ `k` của mỗi bên rồi nhận cược (LTC:445-498) | Vòng 0, 1, 2 (dây gọi 1, 2, 3) |
| Lá cuối | Lá thứ 4 của mỗi bên **không có cược**: lật lúc kết quả, có màn "LÁ BÀI CUỐI" (CSV:10; LTC:601-733) | Lá thứ 4 quyết định |
| Cược vào đâu | Mỗi vòng một ô **Xanh** và một ô **Đỏ**, hệ số riêng (`bSBOdd`, `rSBOdd`, LTC:457-462); khi xanh thắng thì **cả ba ô xanh** sáng (`getBluesEid()`, LTEC:38-44) ⇒ mọi ô một bên cược **cùng một thứ: bên thắng cả ván** | Cược "bên nào thắng ván", giá theo vòng (mục 2) |
| Phỉnh | `chipValues = [500, 1K, 5K, 10K, 50K, 100K, 500K, 1tr, 5tr, 10tr]` (LTC:177) | Tối thiểu **500**, bội **500**, trần **100 tr** mỗi ô mỗi người mỗi ván [ĐỊNH NGHĨA] |
| Soi cầu | Bảng cầu dựng từ `htr`, mỗi dòng `{wS, bSC, rSC, sid}` với `bSC`/`rSC` là **điểm từng lá** (LTS:24-44 quy đổi `oC` sang điểm trước khi dựng, còn `htr` đưa thẳng vào `StatisticData`) | `htr` mang **điểm** 1..13, không mang mã lá |
| Hũ | **Không có**: không ô dây, không node, không mã nào nhắc hũ trong bundle [ĐO: `grep -rn "jackpot\|jpV\|tJpV\|JNV" subgames/longtu` ⇒ rỗng] | Không hũ, không `game.jackpot_pool` cho 612 |

**Thứ tự 8 ô trong scene** [ĐO, `LongTu.fire` node `[EntryButtonController]`]: `BlueEntry-1, BlueEntry-2, BlueEntry-3, BlueEntry-4,
RedEntry-4, RedEntry-3, RedEntry-2, RedEntry-1` — khớp đúng `getBlueEntryByTurn(t) = listBtnEntry[t]`, `getRedEntryByTurn(t) =
listBtnEntry[7 − t]`, `getBluesEid()` = chỉ số 0,1,2, `getRedsEid()` = 5,6,7 (LTEC:19-56). Cặp ô "4" (chỉ số 3, 4) chỉ để hiện lá cuối và
điểm tổng: **không bao giờ mang `eid` thật**.

**`eid` mã hoá vòng** 🔴 (LTC:827-840): client chỉ gửi cược khi `⌊eid / 1000⌋ == currentTurn + 1`. ⇒ [ĐỊNH NGHĨA] `eid` = `(vòng+1)*1000 +
1` cho Xanh, `+ 2` cho Đỏ:

| Vòng (dây) | Ô Xanh | Ô Đỏ |
|---|---|---|
| 1 (chỉ số 0) | **1001** | **1002** |
| 2 (chỉ số 1) | **2001** | **2002** |
| 3 (chỉ số 2) | **3001** | **3002** |

## 2. Bảng trả (hệ số theo thế bài) [ĐỊNH NGHĨA — câu 1 cho lead]

Client chỉ **hiện** hệ số server gửi: `setOdd(t)` ghi `"X" + t` và giữ `winRate = t` (LTE:64-67); `t ≤ 0` ⇒ nhãn rỗng. Khi thắng, nhãn đổi
thành `cược × winRate` (LTE:55-62) ⇒ **hệ số GỒM VỐN**, như Tam Hoa.

Vì mỗi vòng lật thêm một lá, hai bên **không còn cân** từ vòng 2: một hệ số cố định cho cả hai bên sẽ là tiền cho không (vòng 3 có thế bài
cầm chắc thắng). Hai ô `bSBOdd` / `rSBOdd` riêng của client chính là chỗ để báo giá theo thế bài. Vậy:

- **Hệ số = giá làm cho ô đó trả đúng 97 %**, đã tính cả hoà hoàn vốn: muốn `P(thắng) × hệ số + P(hoà) × 1 = 0,97` thì
  hệ số phần trăm = `⌊(97 × số_cách − 100 × số_cách_hoà) / số_cách_thắng⌋`, với `số_cách` là **số cách chia** phần bài chưa lộ (đếm số
  nguyên chính xác, không dấu phẩy động), làm tròn **xuống**.
- ⇒ 🔴 **Mọi cách chơi trả như nhau**: cược một bên hay cả hai, một vòng hay ba, cược sớm hay đợi xem hai lá rơi — ô nào, thế bài nào cũng
  về 97 % (chỉ kém đi phần làm tròn xuống). Không có ô ngon, không có thế bài ngon, không có kẽ ăn chắc. Đây là lý do chọn công thức này
  thay vì `97 / P(thắng | không hoà)`: công thức kia để hoà **ngoài** giá nên trả ra `97 % + 3 % × P(hoà)`, tức 97,0–97,3 % tuỳ thế bài —
  vẫn an toàn nhưng con số "97 %" không còn đúng và người chơi chọn được thế bài hoà nhiều.
- **Hoà hoàn vốn**: `wS = 3` ⇒ mọi cược hoàn nguyên, cả hai bên. Đã nằm trong công thức trên.
- **Ô đóng** = `*SBOdd: 0` **và** `*SBId: -1` ⇒ client ẩn hệ số và **bỏ qua cú bấm** (`onEntryClick` thoát ngay khi `eid == -1`, LTC:828)
  — không cần vá client; server cũng từ chối mọi cược vào ô đóng. Ba trường hợp đóng:
  1. Bên đó **không thể thắng**: mọi cặp lá cuối đều cho nó thua hoặc hoà.
  2. 🔴 Hệ số ra **≤ 1,00** (lead chốt 2026-12-27): thắng mà nhận lại không hơn vốn thì người chơi coi là lỗi. Không kẹp **lên** 1,00 —
     kẹp lên là máy in tiền (cược trần bên chắc thắng mỗi ván, lời 1 %/ván, không rủi ro) — nên đóng chứ không báo giá. Ván đã ngã ngũ ⇒
     **cả hai ô vòng 3 cùng đóng**: một ô vì không thể thắng, một ô vì ≤ 1,00. Lá cuối vẫn lật bình thường.
  3. Hệ số ra **trên ×100** (trần). Giữ ô ở đúng trần thì nó chỉ trả một phần nhỏ giá trị thật — cơ hội ×500 bán giá ×100 trả về ~19 %,
     đúng cái phá vỡ dòng "mọi cách chơi trả như nhau". Đóng thì thật thà, kẹp thì là bẫy. Trần cũng giữ trả lớn nhất một ô
     = 100 tr × 100 = 10^10 < 2^53 − 1.

Số đo [ĐO, `python -B -I`, đếm chính xác bằng tổ hợp]:

| | |
|---|---:|
| Số cách chia 8 lá 4/4 từ bộ 52 | 52.677.670.500 |
| Mỗi bên thắng | 48,181 % |
| **Hoà** | **3,638 %** |
| Hệ số hai bên khi hai lá đầu bằng điểm | **1,93** |

Dải hệ số:

| Vòng | Dải | Ô đóng |
|---|---|---|
| 1 | **1,06–11,31** [ĐO, duyệt hết 13×13 thế bài] | **không bao giờ** — vòng 1 luôn mở cả hai ô |
| 2 | 1,01–99,34 | 464/8.000 ô (5,8 %) |
| 3 | 1,01–98,89 | 2.481/8.000 ô (31 %); **không ô nào mở** ở 1.057/4.000 ván (26 %) |

(vòng 2, 3: 4.000 ván mô phỏng, hạt 7; xác suất từng thế bài vẫn đếm chính xác, chỉ thế bài là lấy mẫu.)

**Trả thực tế** [ĐO, kỳ vọng chính xác trên từng thế bài, không phải mô phỏng tiền]: cược đều mọi ô mở ⇒ **96,77 %**; ô tệ nhất gặp
được **96,08 %**. Thấp hơn 97 % đúng bằng phần làm tròn xuống phần trăm (ô hệ số nhỏ mất nhiều nhất: `⌊1,0199⌋ = 1,01`). **Không ô nào,
không cách chơi nào vượt 97 %.**

- Tiền là số nguyên: hệ số lưu **phần trăm** (`193`), trả = `cược × phần trăm / 100`. Cược bội **500** ⇒ `500 × od / 100 = 5 × od` luôn
  chẵn: không đồng nào bốc hơi (CLAUDE.md quy tắc 8).
- Sáu hệ số của một ván (3 vòng × 2 bên) **chỉ phụ thuộc các lá đã lộ**, mà các lá đã rút xong lúc mở ⇒ **tính một lần lúc mở ván và lưu
  vào dòng ván**. Không tính lại khi lật, không đổi khi cần gạt đổi lá cuối (cần gạt chỉ chạm lá thứ 4, mục 8.3).
- Bài kiểm đo RTP: nhiều vạn ván ngoài tuyến, mọi cách cược ⇒ trả về **≤ 97 %** và **≥ 96 %**; và kiểm bất biến chặt từng ô:
  `P(thắng) × hệ số + P(hoà)` nằm trong `(0,97 − 1/hệ_số_phần_trăm, 0,97]`. Đột biến đổi `97`, bỏ hoà hoàn vốn, hay đổi làm tròn xuống
  thành làm tròn gần nhất phải đỏ.

## 3. Socket và định tuyến

- Socket **mini**, JSON. Lên: `["6","MiniGame","longTuPlugin",{cmd,…}]` (LTR:18-23 `zoneName` = `"MiniGame"`, `pluginName` =
  `"longTuPlugin"`; khung do GLBR:52-129 dựng). Xuống: `[5,{cmd,…}]`.
- Mọi khung xuống đi qua `MiniGameNode` rồi sự kiện `WS_RECIEVE_MINIGAME_MESSAGE`; LTC nghe sự kiện đó (LTC:215) và lọc theo `cmd`
  (LTC:249-283).
- Định tuyến server: (zone `MiniGame`, plugin `longTuPlugin`) → mã chuẩn **612**, không theo `cmd` (CLAUDE.md §8) — bắt buộc ở đây vì
  15000–15008 trùng số với Tài Xỉu Live trên socket Live (mục 0).
- Đăng nhập lại socket mini ⇒ client tự `Subscribe` lại (LTC:216, 880-886); mất nét lâu hơn 5 s (web: 20 s) cũng vậy (LTC:888-901).

## 4. Vòng đời ván và nhịp [ĐỊNH NGHĨA — câu 2 cho lead]

`gS` của `15000` (LTD:5-10): **1** `WAIT_FOR_START` · **2** `BETTING` · **3** `PAYOUT` · **4** `STOPPED`.

Client đọc nhịp từ ba ô (LTC:305-312, 366):

| Ô | Nghĩa trong client | Ta gửi |
|---|---|---|
| `tFB` | `bettingTime = tFB/1000/3 − 3` — **thanh đếm một vòng**; client chia ba ⇒ `tFB` là **tổng thời gian cược cả 3 vòng** | **45.000** ms (15 s/vòng) |
| `tFD` | `timeDenyBet`; client tự khoá cược khi thanh còn dưới `tFD` (LTC:805-807) | **2.000** ms |
| `rmT` | thời gian còn lại của **pha hiện tại** | xem bảng dưới |
| `tRmT` | thời gian còn lại của **vòng hiện tại** (LTC:366) | còn lại của vòng, ms |

⇒ Thanh của client một vòng = 15 − 3 = **12 s**, khoá cược 2 s cuối ⇒ client cho cược **10 s** mỗi vòng (3 s đầu dành cho hoạt ảnh chia
bài: `playCardAnimation` chạy xong mới mở cược, LTC:480-499). Server nhận cược rộng hơn client: cả vòng trừ `tFD`, tức **13 s** ⇒ không
bao giờ từ chối một cú bấm mà client đã cho phép.

Nhịp một ván (mốc tính từ lúc mở, đồng hồ **của DB**):

| Mốc | Việc | Khung gửi |
|---|---|---|
| 0 s | Mở ván: rút 8 lá, tính 6 hệ số, sinh `key`, công bố `md5`; vòng 1 nhận cược | `15005` (`md5`, `sid`, `cB`, `oC` 1 lá/bên) |
| 15 s | Vòng 2: lật lá 2 | `15024` (`cB`, `oC` 2 lá/bên) |
| 30 s | Vòng 3: lật lá 3 | `15024` (`cB`, `oC` 3 lá/bên) |
| 45 s | **Đóng cược**, chốt kết quả (cần gạt, mục 8.3) | — |
| 45 s | Quyết toán, rồi báo kết quả | `15006` (`oC` 4 lá/bên, `rs`, `p`) |
| 55 s | Chờ ván mới | `15022` (`tfS` = 5.000) |
| 60 s | Ván sau mở | `15005` |

Hoạt ảnh kết quả của client dài ~8 s (màn "LÁ BÀI CUỐI" 1 s + hai lần chia lá cuối, mỗi lần ~2,5 s + 1 s, LTC:601-733) ⇒ pha kết quả
**10 s** đủ, pha chờ **5 s**. Một ván **60 s**.

`rmT` theo pha: gS 1 ⇒ ms tới lúc mở ván sau · gS 2 ⇒ ms tới lúc đóng cược (hết vòng 3) · gS 3 ⇒ ms tới lúc hết ván.

## 5. Lệnh lên (`["6","MiniGame","longTuPlugin",{…}]`)

| `cmd` | Tên client | Thân | Client gửi khi |
|---|---|---|---|
| **15000** | `SUBSCRIBLE` | `{cmd}` | vào scene, đăng nhập lại socket, lấy lại nét (LTC:217, 884, 899) |
| **15001** | `UNSUBSCRIBLE` | `{cmd}` | rời scene (LTC:239) |
| **15002** | `ADD_BETTING` | `{cmd, b, sid, aid: 1, eid}` | bấm ô cược (LTC:836; GLBR:52-61) |
| **15008** | `CHAT` | `{cmd, mgs}` | gửi chat (LTC:386-388) |
| **15016** | `GET_LIST_PLAYERS` | `{cmd}` | bấm "danh sách người chơi" (LTF:48-52) |

Không dùng: `rebetCmd`, `fetchJPCmd`, `joinRoomCmd`, `leaveRoomCmd`, `autoBetCmd`, `tipDealerCmd` (GLBR mặc định `-1`, LongTu không ghi
đè) ⇒ server không nhận các lệnh đó.

`b` = số tiền, `sid` = `sessionID` client đang giữ, `eid` = ô. Server **bỏ qua `sid`** của client để quyết định ván (nó chỉ là số ván
client nghĩ là đang chạy) nhưng **từ chối** khi `sid` khác ván đang nhận cược: client gửi `sid` cũ nghĩa là nó đang trễ nhịp.

## 6. Khung xuống (`[5,{cmd,…}]`)

Mọi tên ô dưới đây **đúng từng ký tự** (khai báo tường minh, CLAUDE.md §2). Số: `sid`, `eid`, `gS`, mọi thời gian và tiền là **số**;
`uid` là **chuỗi**; `*SBOdd` là **số thập phân ≤ 2 chữ số** (hiện thẳng qua `toString()`, LTE:66).

### 6.1 `15000` — ảnh chụp cho người vừa đăng ký (LTC:291-368)

| Ô | Nội dung |
|---|---|
| `sid` | số ván (`counter`). Khác `sessionID` cũ ⇒ client reset bàn (LTC:299-304) |
| `gS` | 1 · 2 · 3 (mục 4) |
| `rmT`, `tFB`, `tFD`, `tRmT` | mục 4 (`tRmT` chỉ có nghĩa ở gS 2) |
| `oC` | `{bSC: [mã lá…], rSC: [mã lá…]}` — **số lá đã lộ**: 1..3 ở gS 2, **4** ở gS 3; rỗng/không gửi ở gS 1 |
| `pBs` | hệ số các vòng **đã qua**: `[{bSBId, rSBId, bSBOdd, rSBOdd}, …]`, đúng `vòng hiện tại` phần tử ở gS 2, **3** phần tử ở gS 3 |
| `cB` | hệ số **vòng đang nhận cược**: `{bSBId, rSBId, bSBOdd, rSBOdd}`. **Không gửi** ở gS 1 và gS 3 |
| `bs` | mỗi ô đang có tiền: `{eid, v, b}` — `v` tổng cả bàn, `b` của chính mình (LTC:316-344) |
| `ps` | cược của người khác ở ghế: `[{uid, b: [{eid, v}]}]` |
| `tPs` | người ở ghế: `[{uid, dn, m, a}]` (`GbTablePlayerJoinRoomManager:91-161`) |
| `tTU` | tổng người trong phòng; client hiện `tTU − 1` (LTC:796-800) |
| `p` | của chính mình: `{b: [{eid, v}], wm, ews}` — ở gS 3 là cược và tiền về của ván vừa xong (LTC:350-362) |
| `rs` | **chỉ ở gS 3**: `{wS, bSS, rSS, t}` |
| `md5` | **chỉ ở gS 2** (và gS 1 gửi rỗng `""`, LTC:364) |
| `htr` | soi cầu: `[{sid, wS, bSC: [4 điểm], rSC: [4 điểm]}]`, **cũ trước**, 100 ván cuối |
| `cH` | chat: `[{uid, fu, mgs}]`, 30 dòng cuối (`countShowChat = 30`, LTC:203) |

🔴 Ở gS 2 khung **không mang** `rs`, `t`, `key` hay lá chưa lộ (mục 7).

### 6.2 `15002` — trả lời cược (chỉ gửi đúng người) (LTC:744-767)

`{cmd, bs: [{eid, b, v}]}` — `b` là **tổng của mình** trên ô đó sau khi nhận cược (client lấy hiệu với số nó đang giữ để chạy phỉnh),
`v` là tổng cả bàn.

### 6.3 `15007` — nhịp cược của bàn (gửi mọi người nghe) (LTC:547-600)

`{cmd, bs: [{eid, v}], ps: [{uid, b: [{eid, v}]}], tPs, tTU}`. Gửi mỗi giây khi có thay đổi, **giống nhau cho mọi người**.

🔴 `bs` **không mang `b`**. Client **CỘNG** `b` của `15007` vào số nó đang giữ trên ô (`updateBet` → `addCurrentBet`,
GameLiveEntryButton:108-111) chứ không đặt bằng ⇒ gửi tổng chạy thì mỗi giây cộng thêm một lần tiền của chính mình. Người chơi biết tiền
của mình qua `15002` trả về (đặt bằng, mục 6.2) và qua `15000`. `ps` **có cả người nhận khung**: client lấy dòng `uid` của chính nó
để trừ ra phần không phải của mình (LTC:558-570).

### 6.4 `15005` mở cược · `15024` sang vòng · `15022` chờ ván mới

- `15005`: `{cmd, sid, md5, oC, cB}` (LTC:414-428).
- `15024`: `{cmd, oC, cB}` (LTC:531-536) — `oC` đã thêm lá của vòng mới; `cB` là hệ số vòng mới.
- `15022`: `{cmd, tfS}` — ms tới lúc ván sau mở (LTC:781-790).

### 6.5 `15006` — kết quả (gửi mọi người nghe, phần `p` riêng từng người) (LTC:601-733)

`{cmd, sid, oC, rs: {wS, bSS, rSS, t}, p: {wm, ews}}`

- `oC` đủ **4 lá mỗi bên**; client lật lá thứ 4 bằng hoạt ảnh.
- `rs.wS` 1 xanh · 2 đỏ · 3 hoà; `rs.bSS`/`rs.rSS` điểm tổng hai bên; `rs.t` chuỗi kết quả (mục 7).
- `p.wm` tiền về của người nhận, **gồm vốn** (0 khi không cược, hoặc khi thua sạch); `p.ews` danh sách `eid` **thắng** — ba `eid` của bên
  thắng, **rỗng khi hoà** (client không tô màu ô nào khi `ews` rỗng, LTEC:47).

### 6.6 `15008` chat (gửi mọi người nghe) (LTC:369-385)

`{cmd, c, fu, mgs}` — `c = 0` dòng của người chơi (`fu` tên hiện, so với tên của chính mình để tô màu); `c ≠ 0` dòng hệ thống (hiện đỏ,
không tên).

### 6.7 `15016` danh sách người chơi (chỉ gửi người hỏi) (LTC:389-401)

`{cmd, ps: [{dn, m, a}]}` — tên hiện, số dư, avatar. Client **báo "không có người chơi"** khi `ps.length ≤ 1` (LTC:392-394) ⇒ luôn gửi cả
người hỏi.

### 6.8 `15020` đổi người ở ghế · `15021` mời ra

- `15020`: `{cmd, tPs}` (LTC:285-290).
- `15021`: `{cmd, msg}` — client hiện `msg` rồi về sảnh (LTC:791-795). Dùng khi công tắc game đóng giữa chừng.

### 6.9 Khung lỗi `[5,{cmd: 1, mgs}]`

Popup chung của socket mini. Lời như Tam Hoa (`TamHoaMessages`).

### 6.10 Không dùng

`15003`, `15004`, `15009`–`15015`, `15017`–`15019`, `15023` — LTD không khai, LTC không lọc.

## 7. Chuỗi cam kết và không lộ

Client gọi chuỗi là **SHA256** (nhãn `lbResultTitle` đổi giữa `"SHA256:"` và `"Kết Quả:"`, LTC:810-825; CSV:3 `toastCopySHA256`). Client
**không tự băm, không tách chuỗi**: chỉ cắt bớt cho vừa 350 px rồi chép nguyên (LTC:810-825; LTF `onCopySHA256Click`). Ô dây vẫn tên `md5`.

[ĐỊNH NGHĨA] theo đúng khuôn Tam Hoa §7 (phương án A: cam kết lúc mở, ván bị lái mang dấu):

- Chuỗi kết quả `t` = `#<counter>{<b0>,<b1>,<b2>,<b3>|<r0>,<r1>,<r2>,<r3>}<key>` — **mã lá**, xanh trước, ví dụ
  `#1201{8,0,4,3|1,12,5,11}aZ09…`; `key` 32 ký tự `0-9A-Za-z`, RNG mật mã lúc mở.
- `md5` = **SHA-256**(`t`), 64 hex chữ thường. Công bố ở `15005` và ảnh chụp gS 2.
- DB giữ `CHECK`: `md5 = encode(sha256(convert_to('#' || counter || '{' || array_to_string(drawn_blue, ',') || '|' ||
  array_to_string(drawn_red, ',') || '}' || result_key, 'UTF8')), 'hex')`.
- `rs.t` của `15006` luôn là chuỗi **đã cam kết** (8 lá RÚT) ⇒ băm ra luôn khớp `md5`. Ván bị lái thì lá hiện khác lá rút — ván mang
  **dấu** `result_source` (1 rút · 2 admin đặt · 3 auto thua), đúng như 2100 và Tam Hoa làm, chủ đã nhận.
- **Đối soát "cam kết khớp"**: mọi ván quyết toán trong cửa sổ có `result_source = 1` phải có lá **hiện** = lá **rút** và `md5` = SHA-256
  của chuỗi đó. Bỏ qua ván dấu 2, 3.

**Không lộ** — 8 lá rút nằm trong DB suốt pha cược:
- Trước `15006`, không khung nào mang `rs`, `t`, `key` hay **lá chưa tới lượt lật**: `oC` chỉ có đúng số lá của vòng hiện tại; `pBs`/`cB`
  chỉ có hệ số các vòng đã mở. **Hệ số vòng sau cũng không lộ** (biết hệ số vòng 3 là biết thế bài vòng 3).
- Mọi đường đọc (lịch sử cược, xếp hạng, `htr`, người kể, REST, trang admin) chỉ lấy lá/kết quả/`key` của ván **đã quyết toán**.
- Log không ghi `key`.

## 8. Tiền

### 8.1 Bảng trả

Mục 2. Phế 0. Lợi thế nhà cái nằm trong hệ số (3 %, làm tròn xuống thì hơn).

### 8.2 Đường tiền (họ mới `LongTu`, CLAUDE.md §3)

Khuôn Tam Hoa (V790), migration **V940** (bảng họ) + **V941** (hàm admin), mốc EF trong dải `20261228140000`–`20261228150000`:

- `game.longtu_round`: `counter` (= `sid`), `drawn_blue`/`drawn_red` (mã lá rút, 4 + 4), `odds_blue`/`odds_red` (3 + 3, phần trăm),
  `result_key`, `md5`, `shown_blue`/`shown_red` (lá hiện, do đóng ghi), `result` (bên thắng 1/2/3), `result_source`, lịch (`opens_at`,
  `closes_at`, `settles_at`, `ends_at`), trạng thái 1 mở → 2 đóng → 3 quyết toán, hoặc 1 → 5 đóng băng → 4 hoàn.
- `game.longtu_round_player`: `stake`, `returned` (ghi một lần lúc quyết toán).
- `game.longtu_bet`: `request_id`, `round_id`, `player_id`, `login_id`, `turn` (0..2), `side` (1 xanh, 2 đỏ), `amount`.
- `game.longtu_result_override`: kết quả admin đặt, một bản chờ mỗi game.
- Loại tài khoản **AK 84** `long_tu_round_escrow`; tham chiếu sổ cái **RK 52** `LongTuRound`.
- Một cược = một giao dịch sổ cái (người → ký quỹ), khoá `longtu:bet:<request_id>`. Quyết toán = **một** giao dịch
  (`longtu:settle:<round>`): ký quỹ → người thắng và người hoà, phần còn lại về `house_capital`. Hoàn ván =
  `longtu:void:<round>`.
- Đối soát đăng ký vào `ReconciliationCatalog`: ký quỹ về 0 sau quyết toán · tiền trả = bảng trả tính lại từ cược và lá hiện · cam kết
  khớp (mục 7) · lá hiện là 8 mã lá khác nhau · hệ số lưu khớp hệ số tính lại từ lá đã lộ (chỉ ván `result_source = 1`).

### 8.3 Cần gạt của admin (`THIET-KE-ADMIN-CAN-THIEP.md` §3)

🔴 Khác mọi game trước: **ba lá đầu mỗi bên đã lộ và đã được cược theo hệ số công bố** ⇒ cần gạt chỉ được đổi **lá thứ 4 của mỗi bên**,
nếu không thì điểm hiện (`rs.bSS`) sẽ chửi nhau với lá hiện trên màn và với bảng soi cầu.

Lúc đóng (một giao dịch, theo thứ tự):
1. **Admin đặt kết quả** (bản chờ): chọn đều một cặp lá cuối trong **46 lá chưa lộ** cho ra bên admin muốn. Không cặp nào cho ra được
   (ví dụ bảo "xanh thắng" khi xanh đang kém 20 điểm) ⇒ **không áp**, bản chờ **vẫn chờ** ván sau.
2. **Auto thua** (`game.result_control`, chỉ khi ván có cược): trong các bên **làm được**, lấy bên nhà cái giữ nhiều nhất, hoà kể cả
   (hoà hoàn vốn ⇒ nhà cái giữ 0, thường tốt hơn trả thưởng); rồi chọn đều một cặp lá cuối cho ra bên đó.
3. Không cần gạt nào ⇒ **lá rút lúc mở**, `result_source = 1`.

Hệ số **không đổi** khi cần gạt đổi lá cuối: hệ số chỉ phụ thuộc lá đã lộ (mục 2).

### 8.4 Bàn ảo: khách ảo và chat ảo (V942, chỉ để hiện)

Tên của lớp khách ảo dùng chung (`CrowdNames`, phần `Guests` của game 612) được **hiện là đang cược** — không cược thật, không dòng
nào trong `game.longtu_bet`, không bút toán nào. Công tắc `LongTu__Bots__Enabled` trong `deploy/compose.portal.yml` (tắt nếu không đặt);
mọi thứ còn lại — bao nhiêu khách, cược bao nhiêu phần trăm, chat mấy dòng một giờ — nằm ở dòng 612 của bảng cài bot (**V942**: 160 khách
giờ cao điểm, 12 một bàn, hiện 20, ≈ 0,0108 kho tên).

- **Vẽ một lần cho mỗi ván, giống nhau trên mọi host**: `LongTuVirtualPlan.ForRound` chỉ nhận số ván, thời gian cược, **sáu hệ số đã công
  bố** và danh sách tên — không nhận lá bài, không nhận kết quả, không nhận cược của ai.
- 🔴 **Hai luật riêng của Long Tu**: ô chỉ nhận cược **trong vòng của nó** (khách đặt trong vòng nó vào, không bao giờ sau khi vòng đó
  đóng — `LastShare` 0,82 của vòng, trong 13 s/15 s mà game nhận), và ô bị **đóng** (hệ số 0, `eid -1`) thì **không bao giờ** có tiền ảo —
  tiền trên ô đóng là tiền bàn không nhận được.
- Tiền ảo đi cùng tiền thật ở mọi chỗ đếm tổng ô (`15000`, `15007`), khách được đếm (`tTU`) và liệt kê cạnh người xem (`15016`, **20**
  tên — cảnh chỉ có 4 ghế), và trang admin được báo đúng những số đó qua `game.virtual_table_shown` (V975).
- **Cần gạt không cân tiền ảo**: đặt kết quả và auto thua chỉ đọc cược thật (mục 8.3); game không có hũ để chia.
- **Chat**: `LongTuGuestChatter` nói như người gõ (không dùng câu nhanh sẵn của client) và chỉ nói điều **đúng**: ô nó vừa đặt, bàn đang
  nghiêng bên nào, hệ số nó lấy, cầu đang chạy, và kết quả **theo đúng những gì bảng trả trả cho cược của chính nó**. 🔴 Không một câu
  nào nhắc lá thứ tư hay kết quả trước khi ván đã quyết toán và lá đã lật xong.

## 9. Số dư

Như Tam Hoa: client tự hỏi lại số dư (`isCanGetREFRESH_MONEY`, LTC:803-809) qua socket game bài; `15006` chỉ mang `p.wm` để chạy hoạt ảnh.

## 10. REST và cấu hình

- **Lịch sử cược** (nút "Lịch sử" trong menu, LTF:67-78): `SlotLSCView.showData("vgmn_203")` ⇒
  `GET {bet_history_url}/?from=&size=&game_id=vgmn_203` (SLC:57-76). Một dòng một **ván** (không phải một cược):
  `{id, createdTime, game_stake, game_winlost, game_ticket_status, game_your_bet}` (LSCI:31-59).
- **Chi tiết một dòng** — 🔴 **HAI nơi đọc cùng một `game_your_bet`**, phải đủ cho cả hai:
  - **LTDV** = `subgames/longtu/scripts/T594/LongTuLSCDetailView.ts:34-89` — bảng chi tiết của chính game (nút "Chi tiết" của
    `LSCItemLongTu`, mở qua `LongTuLSCView.onClickDetail:23-26`, **không có try/catch**).
  - **LSCA** = `scripts/T625/LSCAllItem.ts:283-345` hàm `showDetailLongTu` (hitclub: `T626/LSCAllItem.ts`, giống từng dòng) — tab
    "tất cả game" của popup tài khoản, **có** try/catch (lỗi ⇒ in "-").

  Hợp cả hai: `{"bDs": [{"turn","bSBId","rSBId","bSBOdd","rSBOdd"} × 3], "oC": {"bSC": [4 mã lá], "rSC": [4 mã lá]},
  "bs": [{"eid","b","wm"}], "rs": {"bSS","rSS","wS"}, "tB", "tW"}`
  - `bDs`: hệ số **cả 3 vòng**, **theo thứ tự vòng** (LTDV:45-50 duyệt theo chỉ số); `turn` đếm từ **1** (LSCA duyệt `d = 1..3` rồi
    `find(e => e.turn === d)`, LSCA:300-309) — khác với vòng 0-based của dây. Ô đóng vẫn mang `bSBId`/`rSBId` = **−1** như trên dây.
  - `oC`: đủ **4 lá mỗi bên** (LTDV:51-56). Ván **hoàn tiền: hai mảng RỖNG** — nó không lật lá nào (mục 7); LTDV không vẽ lá,
    LSCA không đọc ô này.
  - `bs`: chỉ các ô người đó đã cược; cả hai nơi tra theo `eid` lấy từ `bDs` (LTDV:71-88; LSCA:286-289, 310-316). `b` tiền cược,
    `wm` **tiền về của riêng ô đó** (gồm vốn; LTDV:77, 85) — tính theo hệ số **ghi trong dòng cược**.
  - `rs`: `bSS`/`rSS` điểm hai bên (LTDV:57-58); `wS` 1 xanh · 2 đỏ · 3 hoà (LSCA:317). Ván hoàn tiền: điểm **0** và **không có `wS`**
    ⇒ LSCA in "hoà" và "Nhận 0" (LSCA:317-322), còn `game_ticket_status` của dòng đã nói "Refund".
  - `tB` tổng cược, `tW` tổng tiền về (gồm vốn); LSCA in `tW − tB` (LSCA:323-338).
  - Bản trước của mục này chỉ đọc LTDV nên thiếu `turn`, `wS`, `tB`, `tW`; sửa 2026-12-27 sau khi đọc thêm LSCA.
- **Ảnh luật**: thêm một mục `vgmn_203` vào `popupFAQRemoteConfig` (`SimmsJsonFaq.Entries`), ảnh do `tools/faq-images` vẽ, ngang
  (`PopupFAQ/PopupFAQRemote`). Client đã được vá để không nổ khi thiếu mục (vá FAQ-1, gói X — xem `PopupFAQRemote.ts:102-110`).
- **Xếp hạng**: client Long Tu **không có popup xếp hạng** [ĐO: không tệp nào trong bundle gọi `top/`] ⇒ không cần đường xếp hạng riêng;
  game vẫn vào bảng xếp hạng chung nếu lead muốn (`SimmsJsonRest.RankingGames`).

## 11. Ô sảnh

Ô đã có sẵn trên **cả hai cổng** từ gói X (26/12): `{"id": "vgmn_203", "name": "LongTu", "sceneName": "LongTu", "icon": "longtu",
"nodeType": "NodeSpriteMini", "lsc": false, "cayHu": false, "comingSoon": false}` — `go88.capturedLobby.json` `lobbyInfo[66]`,
`hitclub.capturedLobby.json` `lobbyInfo[68]`. Không có ô hũ (game không có hũ). Không phải sửa gì.

## 12. Lỗi sẵn của client

1. **Không có `GAME.LONG_TU`**: MCH chỉ có `GAMEID.LONG_TU` (mục 0) ⇒ không dùng được khung `[5,{cmd:1,c:3006,gId}]` để đẩy client về
   sảnh như Tam Hoa. Thay bằng `15021` (`KICK_USER`) kèm lời nhắn — client hiện popup rồi tự về sảnh (LTC:791-795). Không phải vá client.
2. `setTestData()` (LTC:225-234) chỉ chạy khi URL có `?showStaticTest=true` (LTS:7-12); không ảnh hưởng.
3. `StatisticData.calculateResultForLine` cộng **mã lá** chứ không cộng điểm (LTD:58-80) trong khi `calculateTotalScore` cộng **điểm**
   (LTC:429-443). Chỉ ảnh hưởng cột "lật kèo" của bảng soi cầu, không chạm tiền: bên thắng của mỗi dòng lấy từ `wS` của server. **Không
   vá** (vá là đổi thứ người chơi thấy, §7 CLAUDE.md) — ghi lại ở đây để không ai tưởng server sai.

## 13. Không có bản Sunwin

`C:\Sunwin` không có game nào tên Long Tu [ĐO: `grep -ril longtu C:/Sunwin/backend/src` ⇒ rỗng] ⇒ **họ mới hoàn toàn**, không chép luật
từ đâu.

## 14. Hitclub khác gì

Chỉ số thư mục `T###` của hai tệp dùng chung (`MaskOpacity` ở `T839/`, `MessageCardGameHandler` ở `T643/`). Dây, lệnh, tên ô: **giống
hệt** (mục 0). Không có công tắc nào rẽ theo cổng.

## 15. Việc phải làm

| # | Việc | Xong là khi |
|---|---|---|
| L1 | Luật thuần `Games.LongTu` (bộ bài, điểm, hệ số theo thế bài, hoà hoàn vốn, auto thua) + bài đo RTP | RTP ≤ 97 % mọi cách cược, đột biến đổi hằng đỏ |
| L2 | V940 + mốc EF, `LongTuRoundStore`, sổ cái AK 84 / RK 52, đối soát | Migration chạy trên PG thật, bài tiền xanh |
| L3 | `Platform.Protocol/LongTu` + driver, người kể, lệnh, watcher, cổng `longTuPlugin` | Chơi được từ ô sảnh hai cổng |
| L4 | REST lịch sử cược + `game_your_bet`, mục FAQ `vgmn_203` | Popup lịch sử và chi tiết hiện đúng |
| L5 | Người chơi ảo + chat ảo (ghế, `tTU`, phỉnh của người khác) | Bàn có người, chat như người gõ |
| L6 | Trang admin "Chỉnh cầu → Long Tu" | Đổi được kết quả, xem được thống kê |

Xong cả sáu (27/12, phiếu 25): L1–L3 trong các gói đầu, L4 (REST + ảnh luật `longtu-rules-landscape`) ở gói ảnh luật, L5 ở gói khách ảo
(V942, mục 8.4), L6 ở gói trang chỉnh cầu (V941, mục 8.3).

## 16. Câu hỏi cho lead

1. **Hệ số theo thế bài** (mục 2): RTP 97 %, trần ×100, hoà hoàn vốn, ô không thể thắng thì đóng (`eid: -1`). ✅ **Lead chốt 2026-12-27:
   đồng ý, thêm một điều** — hệ số ra **≤ 1,00 cũng đóng ô** (`eid -1`, `odd 0`), không báo `X0.97`; không kẹp lên 1,00 là đúng. Đã áp
   (`Odds.LeastHundredths`).
   **Hai chỗ mình siết thêm khi viết mã, báo để lead biết** (không đổi điều lead chốt, chỉ làm "RTP 97 %" thành đúng nghĩa đen):
   - Công thức đổi sang `⌊(97 × số_cách − 100 × hoà) / thắng⌋`, tức **tính hoà vào giá**. Công thức cũ `97 / P(thắng|không hoà)` trả ra
     97,0–97,3 % tuỳ thế bài (hoà nằm ngoài giá) ⇒ người chơi chọn được thế bài nhiều hoà. Công thức mới: **mọi ô, mọi thế bài, mọi cách
     cược đều 97 %**. Giá đổi rất ít — thế bài cân: 1,94 → **1,93**.
   - Hệ số ra **trên ×100 thì đóng ô**, thay vì kẹp xuống ×100. Kẹp = bán cơ hội ×500 với giá ×100 ⇒ ô đó chỉ trả ~19 %, đúng cái phá vỡ
     dòng trên. Gặp 261/24.000 ô (1,1 %) ở vòng 2–3. Trần ×100 lead chốt vẫn giữ nguyên nghĩa "không bao giờ báo quá ×100".
   Trả đo được sau hai điều này: **96,77 %** (ô tệ nhất 96,08 %), chênh với 97 % đúng bằng phần làm tròn xuống. Lead thấy không ổn chỗ nào
   thì nói, sửa một dòng.
2. **Nhịp 60 s** (mục 4): 15 s/vòng × 3 + 10 s kết quả + 5 s chờ. Đề xuất: **đồng ý** (hoạt ảnh kết quả của client đã ngốn ~8 s). Muốn ván
   nhanh hơn thì chỉ còn cách rút vòng xuống 12 s (client cược 7 s/vòng) — hơi gấp.
3. **Trần cược** 100 tr mỗi ô (6 ô ⇒ 600 tr một ván một người), tối thiểu 500, bội 500 theo phỉnh của client. Đề xuất: **đồng ý**.
