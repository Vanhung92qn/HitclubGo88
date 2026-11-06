# Hợp đồng dây — họ Slot lớn: Thần Tài (204), Thủy Cung (205), Hải Tặc (217), Avenger (218)

Ngày: 2026-11-05 · Trạng thái: 🟢 HIỆN HÀNH (bản trình duyệt, chưa có mã) — client nói gì với server ở bốn bản slot lớn, đọc trực tiếp từ mã, prefab và ảnh luật. Thần Tài, Thủy Cung và Avenger (2026-11-06) đọc đủ; Hải Tặc ở mức khảo sát, đọc nốt ở phase của nó.

Thiết kế server và plan: [`THIET-KE-SLOT-LON.md`](THIET-KE-SLOT-LON.md). Bốn bản là bản mới của họ Mini Slot ([`HOP-DONG-MINI-SLOT.md`](HOP-DONG-MINI-SLOT.md)): cùng zone, plugin, lệnh 1300/1302/1304 và hũ.

Đường dẫn `file:dòng` tính từ `Client/assets/`. Viết tắt:
`TT` = `slot_thantai/_restored_scripts/r000/`, `TC` = `slot_thuycung/_restored_scripts/r000/`, `HT` = `slot_haitac/_restored_scripts/r000/`,
`AV` = `slot_avenger/_restored_scripts/r000/`, `Define` = `base/_restored_scripts/r000/Define.ts`, `MGNC` = `minigame/_restored_scripts/r002/MiniGameNodeController.ts`.
`TT:n` không kèm tên tệp là `ASFullScreenGameView.ts`; tương tự `TC:n` (`MIBFullScreenGameView.ts`), `HT:n` (`BigCityFullScreenGameView.ts`), `AV:n` (`DiabloFullScreenGameView.ts`).

Mục lục: 1 Bốn bản · 2 Khung dây và lệnh · 3 Đăng ký 1300 · 4 Quay 1302, chơi thử 1307 · 5 Quay miễn phí như client thấy · 6 Vòng thưởng như client thấy · 7 X2 (1306, 1309) · 8 Hũ · 9 REST · 10 Thần Tài · 11 Thủy Cung · 12 Hải Tặc · 13 Avenger · 14 Tật của client · 15 Chưa có nguồn

## 1. Bốn bản

| Bản | gid (`Define:397-400`) | Bundle, prefab (`base/_restored_scripts/r000/GameInfo.ts:92-99`) | Lớp | `bet_array` (phần tử cuối: chơi thử) | Dòng | X2 |
|---|---|---|---|---|---|---|
| Thần Tài | `ASPHALT = 204` | `slot_thantai`, `prefab_thantai` | `AS…` | `[100, 1e3, 1e4, 1e4]` (`TT:182`) | 25 | có |
| Thủy Cung | `THUYCUNG = 205` | `slot_thuycung`, `prefab_thuycung` | `MIB…` | `[100, 1e3, 1e4, 1e4]` (`TC:199`) | 20? (§11) | không |
| Hải Tặc | `BIGCITY = 217` | `slot_haitac`, `prefab_haitac` | `BigCity…` | `[1e3, 1e4, 1e5, 1e5]` (`HT:226`) | 25 | có |
| Avenger | `DIABLO = 218` | `slot_avenger`, **cảnh** `scene_avenger` (không có tệp prefab, §13.0) | `Diablo…` | `[100, 1e3, 1e4, 1e4]` (`AV:191`) | 20 | không |

- Cả bốn là màn toàn cảnh (`BaseFullScreenGameView`), lưới **5 cuộn × 3 hàng**, `sbs[hàng × 5 + cuộn]`: cột `i` nhận `[n[i], n[i+5], n[i+10]]`
  (`TT/AS_SlotMachineCmp.ts:70-79`, `TC/MIB_SlotMachineCmp.ts:70-74`, `HT/BigCity_SlotMachineCmp.ts:72-76`, `AV/Diablo_SlotMachineCmp.ts:54-58`).
- **Hàng 0 là hàng dưới cùng.** Trong prefab Thần Tài, ba ô của mỗi panel và ba điểm của `lineNode` có `y` = 90 / 270 / 450 theo đúng thứ tự con
  (đọc tọa độ `slot_thantai/data/prefab_thantai.prefab`), như Kim Cương (`HOP-DONG-MINI-SLOT.md` §4.2). Ba bản kia đọc lại ở phase của chúng.
- Tổng cược = mức cược × số dòng (`getTotalBet`: `TT:218-220`, `TC:236-238`, `HT:263-265`, `AV:212`). Bảng trả nhân với **mức cược một dòng**
  (ảnh Avenger ghi rõ "khác với tổng cược", `avenger_bangthuong_2.png`).
- Mức cuối của `bet_array` là **chơi thử**: `isTrial = t == bet_array.length - 1` (`TT:451`, `TC:514`, `HT:474`, `AV:432`).
- Rời game chỉ phát sự kiện cục bộ, không gửi gì (`base/_restored_scripts/r001/BaseFullScreenGameView.ts:126-128`).

## 2. Khung dây và lệnh

- Socket minigame, zone `"MiniGame"`, plugin `"slotMachinePlugin"`. Lên `[6,"MiniGame","slotMachinePlugin",{cmd,gid,…}]`, xuống `[5,{cmd,gid,…}]`, như Mini Slot.
- Định tuyến xuống: khung 1300–1399 mang `gid` không phải 199/202/219 đi tới màn toàn cảnh đang mở, trừ khi đang ở sảnh (`MGNC:898-904`).
  Màn đó **không** kiểm `gid` của khung; nó chỉ kiểm `gid` trên từng dòng `Js` (§8).

| cmd | Hướng | Bản dùng | Bằng chứng |
|---|---|---|---|
| 1300 đăng ký | ↑↓ | cả 4 | gửi ở `initUI` và `handleLoggedIn` (`TT:253-256, 413-426, 823-831`) |
| 1301 huỷ đăng ký | ↑ | **không** | `subscribe(false)` không có người gọi |
| 1302 quay | ↑↓ | cả 4 | `requestSpin` (`TT:582-592`, `TC:634-644`, `HT:600-607`, `AV:537-544`) |
| 1303, 1305 tự quay | ↑ | **không** | chỉ có trong enum (`Define:1263-1264`); tự quay là vòng lặp client gửi 1302 |
| 1304 hũ | ↓ | cả 4 | `TT:755-757` |
| 1306 X2: lật một lá | ↑↓ | Thần Tài, Hải Tặc | gửi `TT/ASX2View.ts:110-119`, `HT/BigCityX2View.ts:92-100`; nhận `TT:758`, `HT:802` |
| 1307 quay chơi thử | ↑↓ | cả 4 | `cmd = this.isTrial ? 1307 : SPIN_RESULT` (`TT:584`, `TC:636`, `HT:600`, `AV:537`); nhận `1307 == i` (`TT:737`) |
| 1308 quay miễn phí | ↕ | **không** | chỉ có trong enum (`Define:1265`); không bản nào gửi hay xử lý (grep 4 bundle). Lượt miễn phí đi bằng 1302 thường (§5) |
| 1309 X2: dừng, nhận tiền | ↑ | Thần Tài, Hải Tặc | `TT/ASX2View.ts:213-223`, `HT/BigCityX2View.ts:192-199`; **không có khung trả lời**: `handleMessage` không xử lý 1309 |
| 10001 / 10000 hũ sảnh | ↑ / ↓ | sảnh | như Mini Slot; `MGNC:861-864` đã liệt kê 218, 217, 204, 205 |

🔴 **Vòng thưởng không có lệnh nào.** Không `BonusView` nào gửi gì (grep `send(` trong 4 bundle chỉ thấy `requestSpin`, `subscribe` và hai lệnh X2): kết quả
vòng thưởng đến sẵn trong khung 1302 (`hMG`, `MG`, §6), người chơi chỉ mở ra xem. Lệnh nhiều bước duy nhất là **X2** (1306 nhiều lần, rồi 1309), chỉ ở
Thần Tài và Hải Tặc.

## 3. Đăng ký — 1300

Lên `{cmd:1300, gid}`. Xuống, cùng khuôn ở cả bốn bản (`TT:758-791`, `TC:813-832`, `HT:802-842`, `AV:703-722`):

| Ô | Bắt buộc | Nghĩa | Bằng chứng |
|---|---|---|---|
| `ls: [{lid, poss}]` | **có** | các dòng của bản: `lid` là chỉ số, `poss` là hàng trên **từng cuộn** (5 phần tử). Client chọn sẵn mọi dòng | `setLines` (`TT:696-708`). Bảng `LINE` tĩnh 3 cuộn trong client chỉ là bản chép từ Mini Slot, luôn bị ghi đè (`TT/AS_SlotMachineCmp.ts:184`) |
| `Js: [{gid, J, aid, b}]` | có | hũ từng mức; **mỗi dòng phải có `gid`** | §8 |
| `fss: [{aid, b, fs, ls}]` | **có, kể cả rỗng** | lượt miễn phí còn treo theo mức cược: `fs` số lượt, `ls` các dòng sẽ chơi | client lặp `e.fss.length` không kiểm (`TT:764`): thiếu là ném lỗi, hũ và trạng thái không được đặt |
| `lss: [{ex2, m, gs}]` | không | X2 dở dang (Thần Tài, Hải Tặc): `gs` truthy ⇒ mở lại màn X2 với `m` | `TT:777-780`, `checkX2Game2` (`TT:573-580`) |
| `taxes: [{aid, tax}]` | **có khi có `lss`** | phí X2 | client lặp không kiểm (`TT:781-789`) |
| `as`, `asb`, `asaid`, `asls` | — | đọc rồi bỏ (`TT:762-763`) ⇒ **không gửi** | |

- Không có X2 dở thì vẫn nên gửi `lss: []` kèm `taxes`: mảng rỗng là truthy, vòng lặp không làm gì, và `tax` được đặt.
- `fss` chỉ có tác dụng khi `b == this.bet` lúc khung tới (`TT:773`). `subscribe()` chạy trong `initUI` **trước** khi `showMain(0)` đặt mức cược sau 1 s
  (`TT:420-424`), nên vừa vào game thì thường không khớp (§14).

## 4. Quay — 1302, chơi thử — 1307

Lên `{cmd, b, aid, ls, gid}`: `b` mức cược, `aid` = 1, `ls` các `lid` đang chọn (`TT:582-592`). Chơi thử: `cmd = 1307`, `b` = phần tử cuối của
`bet_array`; client cấm tự quay và đổi dòng khi chơi thử (`TT:291, 316`).

Xuống khi lỗi: `{cmd, gid, mgs}` ⇒ toast và `forceMachineStop()` (`TT:738-742`). Xuống khi được (`TT:743-754`; `receiveData`, `TT:602-622`):

| Ô | Nghĩa | Bằng chứng |
|---|---|---|
| `wls: [{lid, iJ, crd}]` | mỗi dòng trúng một mục; `iJ == 1` ở dòng nổ hũ; **`crd` = tiền của dòng** | client cộng `crd` để hiện tiền các dòng trước vòng thưởng (`TT:349-358`). Mini Slot không có `crd` |
| `aid`, `mX` | `mX` = **tổng tiền của lượt**: dòng + vòng thưởng + hũ | sau vòng thưởng client hiện `mX` (`finishedBonus`, `TT:258-269`); màn nổ hũ hiện `mX` (`TT:494`) |
| `sbs` | 15 mã ký hiệu | `TT:606-611` |
| `fss` | **một số**: lượt miễn phí còn lại ở mức cược của lượt này, tính sau lượt này | §5 |
| `hMG`, `MG` | có vòng thưởng ⇒ `hMG` truthy, `MG = {rate, items, stg:[{id, b2}], m}` | `miniGameDict = hMG ? MG : null` (`TT:617`); §6 |
| `lsp: {ex2, m, gs}` | X2 mở cho tiền vừa thắng (bản có X2) | `TT:753-754`; nút X2 bật khi máy dừng nếu không tự quay (`TT:348`) |
| `sid` | đọc rồi bỏ (`TT:747`, tham số `o` của `receiveData` không dùng) ⇒ không gửi | |

- 🔴 1302 và 1307 **luôn phải được trả lời**: như Mini Slot, client không có đồng hồ cho lượt quay.
- "Thắng lớn" khi `mX ≥ 100 × b` và không nổ hũ (`TT:531`).
- Khung không có số dư: máy dừng thì client phát `CallRefreshMoney` (`TT:383`).

## 5. Quay miễn phí như client thấy

- Client **không có lệnh quay miễn phí**, nó chỉ đếm. Server quyết lượt nào miễn phí; client gửi 1302 như thường.
- Đếm (`TT:618-620`): `wonFreeSpins = fss − currentFreeSpin`. Lớn hơn 0 ⇒ hiệu ứng FREE và `currentFreeSpin = fss`; ngược lại, đang còn lượt ⇒ trừ 1.
  Vì vậy `fss` phải là số lượt **còn lại ở đúng mức cược của lượt đó**: đổi mức cược thì `showMain` đặt lại `currentFreeSpin = 0` (`TT:470`), trả số
  của mức khác là client tưởng vừa trúng.
- Lượt miễn phí gắn với **mức cược và dòng**: 1300 trả `{b, fs, ls}`, client đặt lại dòng bằng `setLines2(ls)` (`TT:773`, `TT:710-715`). Ảnh Avenger:
  "các lượt chơi miễn phí … tính dựa trên mức cược gần nhất trước đó" (`avenger_bangthuong_4.png`).
- Thủy Cung cộng dồn tiền các lượt miễn phí để hiện "TỪ LƯỢT QUAY MIỄN PHÍ" (`TC:437-449, 672`). Hải Tặc đổi sang nền và bộ ký hiệu riêng (§12).

## 6. Vòng thưởng như client thấy

`MG = {rate, items, stg, m}`. Client tra từng `items[i]` trong `stg` lấy `b2`, rồi cho người chơi mở từng vật **theo đúng thứ tự `items`**; vật hiện ở ô
nào là ngẫu nhiên phía client (`shuffleListItem`, `TT/ASBonusView.ts:335-350`). Đếm ngược tự mở (`TT/ASBonusView.ts:182, 289-304`) không đổi gì: kết quả
đã chốt.

| Bản | Mỗi vật hiện | Kết thúc | Hệ số | Tổng in |
|---|---|---|---|---|
| Thần Tài (`TT/ASBonusView.ts:168-269`) | `b2 × tổng cược` | vật **cuối** của `items` là đèn dầu vỡ, hiện 0 (`232-256`) | `rate`: người chơi mở 1 trong 3 bao lì xì; hai bao kia hiện hai giá trị còn lại của bộ theo số Bonus trên lưới: 3 ⇒ 1,2,3 · 4 ⇒ 2,3,4 · ≥ 5 ⇒ 3,4,5 (`108-121`; số Bonus = số mã 10 trong `sbs`, `TT:608`) | `Σ b2 × tổng cược` "X" `rate` "=" `m` (`204-207`); mẫu prefab `500,000 X 3 = 1,500,000` |
| Hải Tặc (`HT/BigCityBonusView.ts:145-224`) | như Thần Tài | vật **kế tiếp** có `b2 = 0` ⇒ sang cửa nhân (`202-224`) | như Thần Tài (`120`) | như Thần Tài |
| Thủy Cung (`TC/MIBBonusView.ts:119-294`) | `b2 × mức cược dòng × hệ số đang có` | hết `items`, **hoặc** hết 15 s đếm ngược | bắt đầu 1; vật `id = −1` ⇒ hệ số +1 (hệ số cuối = 1 + số la bàn); vật `id ≥ 1` mở màn chọn hũ thứ hai (`176-251`) | `Σ b2` của **mọi** vật × mức cược dòng × hệ số cuối (`286-289`); `MG.rate` đọc rồi không dùng (`131`); `MG.m` không bao giờ hiện (§11.7) |
| Avenger (`AV/DiabloBonusView.ts:76-133`) | `rate × mức cược dòng × b2` | hết `items` (6 viên) **hoặc** hết đếm ngược 10 s (3 s siêu tốc, `:84`) | `rate` | `m` (`:105, 108`) |

- `b2` bị gọi `toFixed(2)` (`TT/ASBonusView.ts:192`) ⇒ là **số**, không phải chuỗi.
- Client tự tính tổng từ `b2`, `rate` và tổng cược của nó; `m` chỉ được in cạnh. Server phải tính `m` đúng công thức của bản đó, không thì hai số trên màn lệch.

## 7. X2 — 1306, 1309 (Thần Tài, Hải Tặc)

Ảnh luật: Thần Tài "EMERALD X2 … lựa chọn đúng biểu tượng thẻ bài bạn sẽ nhận giá trị x2 giải thưởng và có cơ hội chọn x2 giá trị vừa nhận", mẫu
WIN 1,200 ⇒ X2 2,376 (`thantai_bangthuong_4.png`). Hải Tặc "Tìm đúng biểu tượng trong 4 ảnh sẽ được x2 số Gold thắng … Chọn đúng biểu tượng đầu lâu sẽ
tính là thua … mất Gold đã thắng. Tối đa được chơi 3 lần x2 liên tiếp" (`haitac_bangthuong_5.png`).

1. Lượt thắng gửi `lsp {ex2, m, gs}` ⇒ nút X2 bật (`TT:348, 573-580`). Màn X2 hiện `m` và `⌊1,98 × m⌋` (`TT:577-578`).
2. Người chơi chọn 1 trong 4 lá ⇒ `{cmd:1306, gid, aid}` (`TT/ASX2View.ts:99-119`). Lá vẫn bấm được cho tới khi có trả lời ⇒ bấm nhanh hai lá là **hai** 1306.
3. Trả lời (`TT/ASX2View.ts:128-145`): `{cmd:1306, gid, iid, crd}`. `iid == 0` thắng, `crd` = tiền đang giữ mới, mục tiêu kế `⌊crd × (2 − tax)⌋`.
   `iid ≠ 0` thua: "Bạn đã thua cuộc", màn tự đóng sau 2,5 s. Không có `iid` ⇒ đóng màn. Màn vẽ 2 trong 4 lá là lá thắng (`randomResults`, `225-230`),
   nên **50%** là cách đọc tự nhiên.
4. "Tiếp" (`btn_play`) ⇒ chọn lại ⇒ 1306. "Dừng" ⇒ `{cmd:1309, gid, aid}`, đóng màn, rồi hiện "Chúc mừng bạn đã thắng … từ minigame X2" nếu đang giữ tiền
   (`213-223`). **Không chờ trả lời.**
5. 🔴 Màn X2 là `CommonPopup` có `btn_close` (gắn trong prefab; `base/_restored_scripts/r001/CommonPopup.ts:107-108`): đóng bằng nút X **không gửi 1309**.
   Server phải tự thu tiền X2 còn treo.
6. Client không có trần (`HT/BigCityX2View.ts` không đếm); "tối đa 3 lần" của Hải Tặc là việc của server.
7. `tax` mặc định 0,02 (`TT/ASX2View.ts:77`), đổi được bằng `taxes` của 1300. Mẫu ảnh: 1.200 × 1,98 = 2.376.

## 8. Hũ — 1304, sảnh

- 1304: `{cmd:1304, gid, Js:[{gid, J, aid, b}]}`. 🔴 **`gid` trên từng dòng `Js`**: `if (i.gid == E.ASPHALT)` (`TT:631`; `TC:683`; `HT:653`;
  `AV:581`). Khung hũ của Mini Slot không có `gid` trên dòng (`HOP-DONG-MINI-SLOT.md` §2.1): gửi y như vậy thì bốn bản không hiện hũ.
- Đủ ba mức, `aid` = 1; client xếp theo `aid` rồi `b` (`TT:642-670`).
- Sảnh: 10000 như Mini Slot, mỗi `gid` cần ít nhất 3 dòng khi đã có dòng nào (`MGNC:866-876`); `GET /api100/gameapi/public/jackpot/all` thêm dòng của game mở.
- Mầm in trên ảnh: Thần Tài 500.000 / 5.000.000 / 50.000.000 (`thantai_bangthuong_1.png`); Hải Tặc 5.000.000 / 50.000.000 / 500.000.000 ở mức
  1.000 / 10.000 / 100.000 (`haitac_bangthuong_4.png`). Cả hai đúng **5.000 × mức cược dòng**, như mầm Mini Slot đã duyệt (`THIET-KE-MINI-SLOT.md` Q2).

## 9. REST

Cùng `GET /gw/sa/?command=…` có đăng nhập, như Mini Slot (`HOP-DONG-MINI-SLOT.md` §3).

| Lệnh (`Define:1225-1229`) | Bản gọi | Ô client đọc |
|---|---|---|
| `fetchSlotMachineHistory&assetId=1&limit=6&skip=&gameId=` | cả 4 (`TT/ASBetHistoryView.ts:84-117`) | `count`, `items[{sessionId, betting, money, totalBet, numLines, createdTime, symbols, payoutLines[{id}]}]`, như Kim Cương. Cột: Phiên · Thời Gian · Mức Cược · Số Line Cược · Tổng Cược · Số Line Trúng · Tiền Thắng |
| `fetchSlotJackpotHistory&gameId=&limit=6&skip=` | Thần Tài, Hải Tặc, Avenger (`TT/ASJackpotHistoryView.ts:70-98`) | `count`, `items[{displayName, betting, money, description, createdTime}]`; `description` bị gọi `toString()` (`TT/ASJackpotHistoryItemView.ts:41`) ⇒ chuỗi. Cột: Thời Gian · Tài Khoản · Mức Cược · Tiền Thắng · Loại |
| `fetchTopSlotMachine&gameId=&limit=6&skip=` | Thủy Cung (`TC/MIBJackpotHistoryView.ts:75`) | như Mini Slot |

- Chi tiết lịch sử Thần Tài đặt ký hiệu thứ `n` vào ô `n` (`TT/ASBetHistoryDetail.ts:45-58`) và vẽ dòng qua ô `cuộn + 5 × hàng` (`74-90`) ⇒ `symbols`
  theo thứ tự `sbs`. Kiểm trên client thật như đã làm với Dragon Ball (`NHAT-KY.md` 2026-11-05).
- Màn chi tiết vẽ bằng `LINE` lấy từ 1300 (`TT/ASBetHistoryDetail.ts:76`).

## 10. Thần Tài (204)

### 10.1 Ký hiệu (`thantai_symbol_1_<mã>.png`, tên ở `TT/AS_SlotMachineItemView.ts:29-39`)

| Mã | 0 | 1 | 2 | 3 | 4 | 5 | 6 | 7 | 8 | 9 | 10 |
|---|---|---|---|---|---|---|---|---|---|---|---|
| Ký hiệu | Wild (福) | Jackpot (Thần Tài) | Cóc vàng | Tiền xu | Pháo | A | K | Q | J | Scatter (cá chép) | Bonus (mèo) |

`10 == t ⇒ bonusCount++` (`TT:608`) khớp Bonus = 10.

### 10.2 Bảng trả, × mức cược dòng (`thantai_bangthuong_2.png`, `_3.png`)

| Ký hiệu | 2 | 3 | 4 | 5 |
|---|---|---|---|---|
| Wild | 8 | 50 | 1000 | 5000 — ảnh in "2 - 8, 2 - 50, 2 - 1000, 2 - 5000" (Q4 của thiết kế) |
| Jackpot | 4 | 25 | 100 | **NỔ HŨ** |
| Cóc vàng | — | 20 | 75 | 500 |
| Tiền xu | — | 16 | 60 | 375 |
| Pháo | — | 12 | 45 | 275 |
| A | — | 10 | 30 | 150 |
| K | — | 5 | 25 | 50 |
| Q | — | 3 | 10 | 25 |
| J | — | 2 | 5 | 10 |

- Wild "có thể thay thế tất cả các icon (trừ Scatter và Bonus)".
- Scatter: "có 3 icon scatter ở các vị trí bất kỳ sẽ nhận được các lượt quay free tương đương quay thường và vẫn nhận được các giải khác": 3 ⇒ 3, 4 ⇒ 6, 5 ⇒ 18 lượt.
- Bonus: "có 3 icon bonus trở lên ở các vị trí bất kỳ" ⇒ Lucky Cat Treasure: "click vào vật phẩm để được nhận thưởng vật phẩm ẩn sau, trò chơi sẽ dừng lại khi
  gặp đèn dầu vỡ"; rồi Lucky Money: "click chọn 1 trong 3 bao lì xì để nhận hệ số X1, X2, X3, X4, X5 cho tổng giá trị nhận thưởng" (`thantai_bangthuong_4.png`).
- "Bạn có 31 cách để chiến thắng" (`_1.png`) = 25 dòng + 3 mức Scatter + 3 mức Bonus.
- Prefab có 12 ô vật phẩm (`amount0` … `amount11`).

### 10.3 25 dòng (`thantai_bangthuong_3.png`, đọc màu từng chấm), `poss` cuộn 1→5, hàng 0 = dưới

| `lid` (số dòng) | `poss` | `lid` | `poss` | `lid` | `poss` |
|---|---|---|---|---|---|
| 0 (1) | 1 1 1 1 1 | 9 (10) | 1 2 1 0 1 | 18 (19) | 0 0 2 0 0 |
| 1 (2) | 2 2 2 2 2 | 10 (11) | 1 0 1 2 1 | 19 (20) | 2 0 0 0 2 |
| 2 (3) | 0 0 0 0 0 | 11 (12) | 2 1 1 1 2 | 20 (21) | 0 2 2 2 0 |
| 3 (4) | 2 1 0 1 2 | 12 (13) | 0 1 1 1 0 | 21 (22) | 1 2 0 2 1 |
| 4 (5) | 0 1 2 1 0 | 13 (14) | 2 1 2 1 2 | 22 (23) | 1 0 2 0 1 |
| 5 (6) | 1 2 2 2 1 | 14 (15) | 0 1 0 1 0 | 23 (24) | 2 0 2 0 2 |
| 6 (7) | 1 0 0 0 1 | 15 (16) | 1 1 2 1 1 | 24 (25) | 0 2 0 2 0 |
| 7 (8) | 2 2 1 0 0 | 16 (17) | 1 1 0 1 1 | | |
| 8 (9) | 0 0 1 2 2 | 17 (18) | 2 2 0 2 2 | | |

- Nút dòng tăng 1 → 25 rồi về 0, chọn `n` dòng đầu (`TT:315-324`); 0 dòng ⇒ "Vui lòng chọn dòng" (`TT:542`). Nhãn dòng 1–13 bên trái, 14–25 bên phải
  (`TT/AS_SlotMachineCmp.ts:149-155`).
- Bốn cặp xuất phát cùng hàng (6/7, 10/11, 16/17, 22/23): ảnh không nối số với đường, tôi lấy đường đi lên trước là số nhỏ hơn. Chỉ đổi đường vẽ, không đổi
  tiền; kiểm khi chơi thật.

## 11. Thủy Cung (205)

Đọc đủ ngày 2026-11-06 (agent đọc + kiểm lại các điểm then chốt). `PF:n` = `slot_thuycung/data/prefab_thuycung.prefab:n` (JSON in đẹp nên dòng dùng
được). Khuôn dây chung §2–§9 áp nguyên; dưới đây là chỗ riêng của bản này.

### 11.1 Lệnh

- Lên: 1300 `{cmd, gid:205}` khi mở game (`TC:469`) và khi minigame đăng nhập lại (`TC:544-547`); không bao giờ 1301. 1302 / 1307 `{cmd, b, aid, ls, gid}`
  (`TC:634-644`): `b` mức cược **mỗi dòng**, `ls` các dòng đã chọn, `aid` bắt đầu 1 rồi chép từ mỗi trả lời (`TC:214, 656`); chỉ gửi khi mọi cuộn đã dừng
  và có ít nhất một dòng (`TC:609-627`). **Không gửi** 1303, 1305, 1306, 1308, 1309 — **không có X2**; vòng thưởng không gửi gì.
- Xuống, cùng khuôn Thần Tài: 1302/1307 đọc `mgs` (có là lỗi, kể cả `""` ⇒ khung thành công **không** được có `mgs`), `wls[{lid, iJ, crd}]`, `aid`, `mX`,
  `sbs`, `fss` (số), `hMG`, `MG` (`TC:794-809, 654-674`); 1304 đọc `Js` và chỉ giữ dòng `gid == 205` (`TC:679-692`), chỉ cập nhật dòng 1300 đã tạo; 1300
  đọc `ls[{lid, poss}]`, `fss: [{aid, b, fs, ls}]`, `Js` — cả ba phải là mảng, thiếu một là ném lỗi trước `updateJackpot` (`TC:813-832`). **Không đọc**
  `lsp`, `lss`, `taxes`. Đọc 310 `As.gold` cho nhãn tiền (`TC:833-840`).
- Mất trả lời 1302/1307 ⇒ cuộn quay mãi, không đồng hồ chờ; chỉ đăng nhập lại minigame gỡ được (`TC:366-367, 411-412, 544-547`).

### 11.2 Lưới và ký hiệu

5 cuộn × 3 hàng, `sbs[hàng × 5 + cuộn]`, **hàng 0 dưới cùng**: cuộn i nhận `[sbs[i], sbs[i+5], sbs[i+10]]` (`TC/MIB_SlotMachineCmp.ts:70-79`), ô con 0 thấp
nhất (`PF:2921, 2960, 2999`; điểm dòng `PF:11963, 11991, 12019`). Mã 0–6 (`TC/MIB_SlotMachineItemView.ts:68`); **không có Wild**.

| Mã | Ký hiệu |
|---|---|
| 0 | Bonus (chai) — mở vòng thưởng "Kho báu" |
| 1 | Jackpot (đinh ba) |
| 2 | linh vật theo mức cược: ảnh `thuycung_symbol_<getBetType()>_2` (`TC/MIB_SlotMachineItemView.ts:31-50`): 100 sâu trong vỏ · 1.000 tôm hùm · 10.000 và chơi thử cá lồng đèn |
| 3 | cá răng nhọn đỏ |
| 4 | cá cam |
| 5 | sò hồng |
| 6 | Free Spins (sò ngậm ngọc) |

Đếm `10 == t ⇒ bonusCount++` (`TC:660`) là mã chết (không có mã 10, `getBonusCount` không ai gọi).

### 11.3 Bảng trả (`bangthuong_1..3.png`, mỗi mức một trang, cùng số; chỉ ảnh mã 2 đổi — `PF:29346`, `TC:360-364`)

| Ký hiệu | 3 | 4 | 5 |
|---|---|---|---|
| 1 Jackpot | ×5 | ×30 | NỔ HŨ |
| 0 Bonus | ×1 | ×5 | ×8000 |
| 6 Free | ×1 | ×5 | ×15 |
| 2 | ×4 | ×20 | ×500 |
| 3 | ×3 | ×16 | ×200 |
| 4 | ×2 | ×10 | ×75 |
| 5 | — | ×5 | ×30 |

Ảnh không nói chiều đọc, không nói Bonus/Free đếm trên dòng hay bất kỳ ô nào, không in mầm hũ. Client không quyết những điều đó: nó tô cả 5 ô của mọi
dòng trong `wls`, lượt miễn phí chỉ là số `fss`, vòng thưởng chỉ là `hMG`/`MG` (đề xuất ở `THIET-KE-SLOT-LON.md` §16).

### 11.4 20 dòng (ảnh nút chọn dòng `slot_sprites/chondong/btn{1,2}_line_<n>.png`, `PF:39929, 29374` … `PF:41107, 30115`), `poss` cuộn 1→5, hàng 0 = dưới

Mỗi ảnh là lưới 5×3 có một vỏ sò mỗi cuộn; hai bộ ảnh cho cùng 20 hình (đã xem tận mắt bảng ghép). `lid` = số trên ảnh − 1.

| lid | poss | lid | poss | lid | poss | lid | poss |
|---|---|---|---|---|---|---|---|
| 0 | 1 1 1 1 1 | 5 | 2 2 1 2 2 | 10 | 0 1 2 1 0 | 15 | 2 1 1 1 2 |
| 1 | 2 2 2 2 2 | 6 | 0 0 1 0 0 | 11 | 2 1 0 1 2 | 16 | 1 0 0 0 1 |
| 2 | 0 0 0 0 0 | 7 | 2 0 2 0 2 | 12 | 1 0 1 2 1 | 17 | 1 2 2 2 1 |
| 3 | 1 1 2 1 1 | 8 | 0 2 0 2 0 | 13 | 1 2 1 0 1 | 18 | 0 0 1 2 2 |
| 4 | 1 1 0 1 1 | 9 | 1 2 0 2 1 | 14 | 0 1 1 1 0 | 19 | 2 2 1 0 0 |

- Client vẽ dòng **chỉ** từ dữ liệu server: `ls` của 1300 thay bảng `LINE` cũ, theo vị trí trong mảng (`TC:767-775`; `TC/MIB_SlotMachineCmp.ts:146, 190`) ⇒
  `ls` phải xếp `lid` 0..19, `poss` 5 số 0..2; sai là ném lỗi trong `drawLine` (`:144-159`). Dòng 0–9 nối từ nút bên trái, 10–19 tới nút bên phải
  (`:149-155`; nút `PF:1704-2334`). Chiều dọc của ảnh (trên ảnh = hàng trên) là cách đọc tự nhiên; xác nhận trên client thật bằng dòng 2.
- 1–20 dòng; nút chẵn, lẻ, tất cả, bỏ hết (`TC/MIBLineSelectionView.ts:55-90`); 0 dòng ⇒ "Vui lòng chọn dòng", không gửi (`TC:611`); vào game chọn cả 20
  (`TC:534-537`).

### 11.5 Mức cược, chơi thử, thắng lớn

`bet_array = [100, 1e3, 1e4, 1e4]` (`TC:199`), chỉ số 3 là chơi thử, gửi 1307 với `b` 10.000 (`TC:513-515, 636`); chơi thử khoá quay tự động (`TC:321`).
Tổng cược = `b` × số dòng (`TC:236-238`). Thắng lớn khi `mX ≥ 100 × b` (`TC:595`).

### 11.6 Quay miễn phí

Như §5. Riêng bản này: lượt trúng lượt miễn phí bỏ qua `showResult` — tiền thắng của chính lượt đó, màn thắng lớn và màn nổ hũ không hiện (`TC:398-405`);
trúng thêm ≥ 2 lượt thì tổng tạm "TỪ LƯỢT QUAY MIỄN PHÍ" về 0 (`TC:670-672`); `setLines2(fss.ls)` chỉ áp từ 1300 (`TC:828`).

### 11.7 Vòng thưởng "Kho báu" (`TC/MIBBonusView.ts`)

- Mở khi `hMG` truthy và có `MG` (`TC:669, 808`), 1 s sau khi hiện tiền các dòng (`TC:372-386`).
- Đọc `MG.items` (thứ tự mở), `MG.stg[{id, b2}]` (tra `id == item`, không khớp ⇒ 0), `MG.m` (`:131-147`); `MG.rate` đọc vào `multiRateLast` rồi bỏ (`:131`).
- Màn 1: 16 vật (`PF:26125`); mỗi lần bấm mở **vật kế tiếp** của `items`, bấm vật nào cũng vậy (`:175-213`):
  `id = −1` la bàn ⇒ hệ số **+1** (bắt đầu 1); `id = 0` ngọc ⇒ hiện `b2 × mức dòng × hệ số đang có`; `id ≥ 1` hũ ⇒ mở màn 2.
- Màn 2: 6 hũ; hũ được chọn hiện `b2 × mức dòng × hệ số`, năm hũ kia hiện số giả ×1 hoặc ×2 của nó, mờ (`:220-249`;
  `TC/MIBBonusItemView2.ts:53-74`); rồi về màn 1.
- Kết thúc khi mở hết `items` hoặc hết 15 s đếm ngược (đếm ngược **kết thúc** vòng, không tự mở: `:270`). Bảng tổng (`:280-289`) = Σ `b2` của **mọi**
  vật × mức dòng (`getBet`, `TC:240-242`) × `multiRate` — hệ số **đang có**: 1 + số la bàn **đã mở** (`:206, 287`), không phải `MG.rate` (đọc vào
  `multiRateLast` rồi bỏ, `:131`); chữ "TỪ KHO BÁU VỪA RỒI"; rồi `finishedBonus` hiện `mX` (`TC:288`). Hết giờ mà còn la bàn chưa mở thì bảng hiện
  thiếu (§14 mục 10). `MG.m` ghi vào nhãn bị bảng tổng ghi đè (`PF:26116`, `PF:20312`): **không bao giờ thấy**. Hơn 16 vật thì không bấm hết được:
  đồng hồ kết thúc.
- Để màn khớp: `m = mức dòng × (1 + số la bàn) × Σ b2` (mọi vật) — bảng tổng bằng `m` khi mọi la bàn đã mở; `mX = Σ crd + m`, dòng nổ hũ có `crd` là
  tiền hũ (không cộng hũ lần nữa); `b2` nguyên (client in tích thô).

### 11.8 Nổ hũ

Có dòng `wls` với `iJ == 1` (`TC:666-668`). Màn NỔ HŨ (`TC/MIBNoHuView.ts:54-87`) đếm lên tới **`mX`**, cả lượt — không có ô tiền hũ riêng; bỏ qua khi lượt
cũng có vòng thưởng hay lượt miễn phí mới (`TC:372-386, 398-402`). Nhãn hũ: dòng `Js` khớp `aid` và `b == bet` (`TC:727-747`); sảnh ba nhãn từ dòng `aid` 1
xếp theo `b` (`TC:695-724, 749-765`; `PF:30475`); chơi thử hiện hũ thật mức 10.000. Khung sảnh 10000 cần ≥ 3 dòng của 205 (`MGNC:864, 875`).

### 11.9 REST

- Lịch sử cược `fetchSlotMachineHistory&assetId=1&limit=6&skip=&gameId=205` (`Define:1229`; `TC/MIBBetHistoryView.ts:91-118`): như §9; `sessionId`,
  `numLines` bị gọi `toString()` (`TC/MIBBetHistoryItemView.ts:47, 50`); màn chi tiết đặt `bet = betting` để ảnh mã 2 khớp mức — `betting` phải là 100,
  1.000, 10.000; ký hiệu thứ n vào ô n theo `sbs`; vẽ dòng qua ô `cuộn + 5 × poss` bằng bảng dòng của 1300, mỗi 2,5 s (`TC/MIBBetHistoryDetail.ts:45-90`).
- Xếp hạng `fetchTopSlotMachine&gameId=205&limit=6&skip=` (`Define:1225`; `TC/MIBJackpotHistoryView.ts:74-94`), mở từ thanh trên và từ nút "lịch sử
  hũ" của cài đặt: `items`, `count`, mỗi dòng `displayName`, `betting`, `money`, `description` (gọi `toString()`), `createdTime`; mẫu prefab "Nổ hũ"
  (`PF:28660`). **Không** gọi `fetchSlotJackpotHistory`.

## 12. Hải Tặc (217) — khảo sát

- Ký hiệu (`haitac_symbol_1_*.png`): 0 Wild · 1 Jackpot · 2 A · 3 K · 4 Q · 5 J · 6 "10" · 7 "9" · 8 "8" · 9 Free · 10 Bonus.
- Bảng (`haitac_bangthuong_1_1.png`): Jackpot 5 nổ / 4 ×200 / 3 ×50 / 2 ×5 · A 200 / 100 / 15 / 2 ×2 · K 150 / 55 / 10 / 2 ×2 · Q 100 / 40 / 10 / 2 ×2 ·
  J 70 / 30 / 5 · 10: 55 / 20 / 5 · 9: 40 / 15 / 3 · 8: 30 / 10 / 2. "Số lượng biểu tượng được tính liên tiếp nhau từ trái qua phải, 25 dòng"; hình 25
  dòng **khác Thần Tài** (dòng 1 ở hàng trên).
- Wild thay mọi ký hiệu trừ Jackpot, Bonus, Free; **chỉ ở cột 2-3-4**; "xuất hiện ở cột nào thì cột đó biến thành WILD": client tự phủ cả cột từ một ô Wild
  (`HT/BigCity_SlotMachineColumn.ts:210-221`) ⇒ server phải tính cả cột là Wild.
- Bonus ≥ 3: 12 đồ vật chứa vàng hoặc đầu lâu; gặp đầu lâu thì chọn cửa nhân 1-2-3 / 2-3-4 / 3-4-5 (`haitac_bangthuong_2.png`).
- Free: 4 ⇒ 8 lượt; 5 ⇒ 8 lượt "và tổng kết quả được x2". Màn miễn phí dùng **bộ ký hiệu riêng** với bảng trả riêng (`haitac_bangthuong_3.png`;
  `loaded_item_free_*`, `HT:108-117`) và **Wild dính**: "trong lượt quay nếu xuất hiện Wild thì các lượt sau ô đó vẫn là Wild" (`hideStickyWild`, `HT:642`)
  ⇒ server phải nhớ ô Wild qua các lượt.
- X2 tối đa 3 lần. Hũ ở mức 1K / 10K / 100K, mầm 5 / 50 / 500 triệu.

## 13. Avenger (218) — đọc đủ client 2026-11-06, câu hỏi luật **duyệt theo đề xuất 2026-11-06** (`THIET-KE-SLOT-LON.md` §17)

Một agent đọc trọn client (18 tệp mã `Diablo…`, 2.631 dòng; cảnh `scene_avenger.scene`; 5 ảnh luật; ký hiệu; hoạt hình), so các câu then chốt với
`Client/_reference_original_js/slot_avenger.js`; phiên làn kiểm lại tận mắt các điểm quyết định (lưới `Diablo_SlotMachineCmp.ts:54-62`, `isWild`
`Diablo_SlotMachineItemView.ts:112-114`, lớp phủ cột `Diablo_SlotMachineColumn.ts:206-211`, vòng thưởng `DiabloBonusView.ts:84-133`, cảnh `Define:768-773`,
bốn ảnh luật). Khuôn dây chung (§2–§9) áp nguyên; dưới đây là chỗ riêng của bản này.

**Viết tắt** (đường dẫn tính từ `Client/assets/`): `AV:n` = `slot_avenger/_restored_scripts/r000/DiabloFullScreenGameView.ts:n`, `AV/<Tệp>:n` = tệp khác
cùng thư mục; `SC:n` = `slot_avenger/data/scene_avenger.scene:n`; `bt_n` = `slot_avenger/data/res/avenger_sprites/avenger_bangthuong/avenger_bangthuong_n.png`;
`Define` = `base/_restored_scripts/r000/Define.ts`; `MGNC` = `minigame/_restored_scripts/r002/MiniGameNodeController.ts`.

### 13.0 Bundle, cảnh, nguồn

- Bundle `slot_avenger`, gid `DIABLO: 218` (`Define:399`; `base/_restored_scripts/r000/GameInfo.ts:96-97`). 18 tệp mã `Diablo…` trong
  `slot_avenger/_restored_scripts/r000/`. Đã so các câu then chốt với bản JS gốc `Client/_reference_original_js/slot_avenger.js`
  (`bet_array=[100,1e3,1e4,1e4]`, `0==this.item.code||1==this.item.code`, `getRandomInt(2,15)`, `timeCountDown=2==n?3:10`,
  `this.multiRate*w.getInstance().bet*this.wonMNGItems[this.openedCount].rate`, `1307:M.SPIN_RESULT`): khớp.
- 🔴 **Không có tệp `prefab_avenger.prefab`.** `git ls-files` của bundle chỉ có `data/scene_avenger.scene` và `data/scene_avenger_alone.scene`; bản
  build `build/web-mobile/assets/slot_avenger/config.5be29.json` cũng chỉ liệt kê hai cảnh này. `GameInfo.ts:96` ghi `prefabName = "prefab_avenger"`
  nhưng game mở bằng **cảnh**: `getBundleInfo()` trả `Define:768-773` (`scene: G.slot_avenger`) = `"scene_avenger"` (`Define:70`); các màn khác mở
  Avenger rồi gọi `show()` trên `Canvas` của cảnh (vd. `tlmn/_restored_scripts/r000/TienLenFullScreenGameView.ts:304`). Cây nút nằm trong cảnh, nút gốc
  tên `prefab_avenger` (`SC:2536`). `scene_avenger_alone.scene` cùng cây, chỉ thêm `isStandAlone = true` và bỏ nhãn phiên bản (đã so hai cây nút).
- Cảnh chép từ một game "naruto" (tên nút `naruto_bg`, `naruto_bottom`, atlas `atlas_naruto_chondong.pac`). Chữ mẫu trong cảnh (`+1.5M` trên sáu viên
  đá, `7,500,000` ở bảng tổng `SC:19317`, `#1645519949543` ở chi tiết lịch sử) bị ghi đè lúc chạy — **không dùng làm nguồn luật** (13.7).

### 13.1 Lệnh

**Lên** — socket minigame, `[6,"MiniGame","slotMachinePlugin",{…}]` (`AV:543-544, 764-765`):

| cmd | Thân | Khi nào | Bằng chứng |
|---|---|---|---|
| 1300 | `{cmd:1300, gid:218}` | mở game (`initUI`, gửi ở `AV:399`) và khi socket minigame đăng nhập lại (`handleLoggedIn`, `AV:238-241`, gọi từ `MGNC:816-820`) | `subscribe` `AV:758-766` |
| 1302 | `{cmd:1302, b, aid, ls, gid:218}` | bấm quay khi mọi cuộn đã dừng và `lineArr` không rỗng (`AV:515-533`) | `requestSpin` `AV:535-545` |
| 1307 | như 1302, `b` = 10.000 | ở phòng chơi thử (`isTrial`, `AV:432, 537`) | |

- `b` = mức cược **một dòng** (`AV:430, 538`); `aid` = `_aid`, khởi 1 (`AV:205`) rồi chép từ mỗi trả lời 1302 (`AV:556`); `ls` = `lineArr` = mọi `lid`
  của 1300, theo thứ tự mảng (`AV:540-541, 665-668`).
- **Không bao giờ gửi**: 1301 (`subscribe(false)` không ai gọi: hai lời gọi `AV:240, 399` đều mặc định `true`); 1303/1305 (tự quay là client gửi 1302
  liên tiếp, `AV:285-291, 344, 358, 360`); 1306/1309 — **không có X2** (không có màn X2, không đọc `lsp`/`lss`/`taxes`); 1308. Vòng thưởng không gửi gì.
  Grep `send(` và `sendGET` cả bundle: chỉ `AV:544`, `AV:765` và hai lệnh REST (13.9).
- **Không có chọn dòng.** Không có tệp mã chọn dòng; ảnh `avenger_chondong/avenger_line_chooser_*.png` có trong bundle nhưng cảnh không tham chiếu
  (so uuid: 0 lần cho cả 10 ảnh); nhãn số dòng là chữ tĩnh `"20"` (`SC:27660`), hai huy hiệu hai bên đều là `avenger_line_numb_0.png` vẽ chữ "20"
  (`SC:30583, 30604`). Client luôn quay đúng các dòng 1300 gửi, trừ khi `fss` của 1300 đặt lại dòng (13.6).

**Xuống** — `handleMessage` (`AV:678-732`). Khung 1300–1399 có `gid` không phải 199/202/219 đi tới màn toàn cảnh đang mở (`MGNC:898-904`); màn này
không kiểm `gid` của khung, chỉ kiểm `gid` trên từng dòng `Js`.

**1302 / 1307** (`AV:684-699`; `receiveData` `AV:555-572`):

| Ô | Bắt buộc | Nghĩa | Bằng chứng |
|---|---|---|---|
| `mgs` | chỉ ở khung lỗi | có mặt (kể cả `""`) là lỗi: toast rồi `forceMachineStop()` ⇒ khung thành công **không** được có `mgs` | `AV:685-689` |
| `sbs` | **có**, 15 mã 0–14 | thiếu ⇒ `i.map` ném lỗi trước `stop`, cuộn quay mãi | `AV:557-561, 571` |
| `wls: [{lid, iJ, crd}]` | **có, mảng, kể cả rỗng** | thiếu ⇒ `this.rewards.filter` ném lỗi, cuộn quay mãi. `iJ == 1` ⇒ nổ hũ; `crd` chỉ được cộng khi lượt có vòng thưởng (13.7) | `AV:562-566, 332-334` |
| `mX` | có | tiền cả lượt (dòng + vòng thưởng + hũ): hiện ở kết quả, màn nổ hũ, sau vòng thưởng | `AV:563, 486-498, 476, 259` |
| `aid` | có, `1` | chép vào `_aid`; thiếu ⇒ lượt sau gửi `aid` rỗng và nhãn hũ không còn khớp dòng nào | `AV:556, 626` |
| `fss` | có, **số** | lượt miễn phí còn lại ở mức của lượt, tính sau lượt (13.6); thiếu ⇒ `NaN`, client coi như không trúng | `AV:568-570` |
| `hMG`, `MG` | khi có vòng thưởng | `miniGameDict = hMG ? MG : null`; `MG = {rate, items, stg:[{id, b2}], m}`, đủ cả bốn (13.7) | `AV:567, 696-698` |
| `sid` | — | đọc rồi bỏ (`receiveData` không dùng tham số `o`) ⇒ không cần gửi | `AV:694, 699` |
| `lsp` | — | **không đọc** | |

**1300** (`AV:703-722`) — thứ tự đọc: `ls` → `Js` → `as`/`asb`… → vòng `fss` → `updateJackpot(Js, true)` → `isSubcribed = true`:

| Ô | Bắt buộc | Nghĩa | Bằng chứng |
|---|---|---|---|
| `ls: [{lid, poss}]` | **có, mảng 20** | `lineArr = ls.map(lid)`, `LINE = ls.map(poss)` theo **vị trí** trong mảng; thiếu ⇒ ném lỗi, phần sau không chạy | `AV:704-705, 665-672` |
| `Js: [{gid, J, aid, b}]` | **có, mảng** | chỉ giữ dòng `gid == 218`; ba dòng `aid` 1 là ba nhãn phòng (13.8) | `AV:706, 721, 581` |
| `fss: [{aid, b, fs, ls}]` | **có, mảng, kể cả rỗng** | chỉ dòng `aid == 1`; `ls` của dòng phải là mảng (lặp không kiểm); chỉ áp khi `b == bet` | `AV:709-720` |
| `as`, `asb`, `asaid`, `asls` | — | đọc rồi bỏ ⇒ không gửi | `AV:707-708` |
| `lss`, `taxes` | — | **không đọc** (không X2) | |

**1304** (`AV:700-702`): `Js`; chỉ cập nhật dòng 1300 đã tạo, khớp `aid` và `b` (`AV:587-590`), rồi chạy số nhãn trong game và nhãn phòng.

**310** (socket chính; `lobby/_restored_scripts/r000/GamePlayManager.ts:720-729` chuyển khung cho màn đang mở): `As.gold` → nhãn tiền `lblCoin`
(`AV:723-729`). Client tự xin 310 sau mỗi lượt (`CallRefreshMoney`, `AV:362`) và sau vòng thưởng (`AV:258`).

**Mất trả lời**:

- 1302 / 1307: cuộn quay mãi, không có đồng hồ; nút quay bị khoá (`AV:525`, kiểm ở `:293`); nút về phòng / thoát báo "Đang Quay" (`AV:274, 322`). Chỉ đăng
  nhập lại minigame gỡ được (`AV:238-241` → `forceMachineStop` `AV:220-223` → `stop([])` `AV:547-553`) ⇒ 🔴 **luôn trả lời**, như họ.
- 1300: không có dòng ⇒ bấm quay báo "Vui lòng chọn dòng" (`AV:516`); `LINE` vẫn là bảng tĩnh 3 cuộn chép từ Mini Slot (`AV/Diablo_SlotMachineCmp.ts:179`);
  không có nhãn hũ.
- 1304: nhãn hũ đứng yên.

### 13.2 Lưới và ký hiệu

- 5 cuộn × 3 hàng, `sbs[hàng × 5 + cuộn]`: cuộn `i` nhận `[sbs[i], sbs[i+5], sbs[i+10]]` (`AV/Diablo_SlotMachineCmp.ts:54-62`), gán theo thứ tự con
  `item-001`, `item-002`, `item-003` của panel (`AV/Diablo_SlotMachineColumn.ts:99-104`), có `y` = 80 / 235 / 390 (`SC:6369, 6405, 6441`) ⇒ **hàng 0 là
  hàng dưới**. Ba điểm vẽ dòng mỗi cuộn (`lineNode`, `AV/Diablo_SlotMachineColumn.ts:55-59`) cũng `y` 80 / 235 / 390 theo thứ tự (`SC:6691, 6725, 6759`)
  ⇒ `poss` 0 = hàng dưới. Màn chi tiết lịch sử cùng thứ tự (13.9).
- Mã 0–14, ảnh `avenger_symbol_1_<mã>.png` (`AV/Diablo_SlotMachineItemView.ts:29-35`). Mảng ảnh của màn chính (`SC:21208`) chỉ có bộ `_1_`, theo mã
  0..14; mảng hoạt hình: mã 0, 1 là `expanding_wild_0/1.json`, mã 2–14 là `avenger_symbol_1_<mã>.json`. Bộ `avenger_symbol_2_*`, `_3_*` có trong bundle
  nhưng cả hai cảnh không tham chiếu (so uuid) ⇒ **ký hiệu không đổi theo mức cược** (khác Thủy Cung). Đã xem tận mắt (ảnh ghép cả 15 mã):

| Mã | Ký hiệu | Vai trò (ảnh luật) |
|---|---|---|
| 0 | Wild — Captain Marvel | chỉ ở cuộn 2, xuất hiện thì phủ cả cuộn 2 (`bt_1`) |
| 1 | Wild — mũ Iron Man | chỉ ở cuộn 4, xuất hiện thì phủ cả cuộn 4 (`bt_1`) |
| 2 | Jackpot — chữ A của Avengers | chỉ ở cuộn 1, 3, 5 (`bt_1`) |
| 3 | Spider-Man | trả từ 2 (13.3) |
| 4 | Black Widow | |
| 5 | Rocket | |
| 6 | Groot | |
| 7 | Ant-Man | |
| 8 | Búa Thor | |
| 9 | Khiên Captain America | |
| 10 | Mắt Agamotto ("Con mắt") | |
| 11 | Mảnh tinh thể đen — tên **chưa chắc** (ảnh không ghi chữ; §13 cũ gọi "vibranium") | |
| 12 | Hulk | |
| 13 | Bonus — Găng vô cực | đếm ở bất kỳ ô (`bt_3`) |
| 14 | Free — Iron Man | đếm ở bất kỳ ô (`bt_4`) |

- Client chỉ biết hai điều về mã: Wild là mã 0 hoặc 1 (`isWild`, `AV/Diablo_SlotMachineItemView.ts:112-114`); ô ngẫu nhiên lúc vào màn lấy mã 2–14
  (`:53`; `getRandomInt` nửa mở, `base/_restored_scripts/r003/GameUtils.ts:21-25`). Mã ngoài 0–14 ⇒ ô trống (không thấy ảnh, `:70-72, 92-94`).
- **Wild phủ cột — client làm gì.** Khi máy dừng (không ở siêu tốc), cột nào có **bất kỳ** ô mã 0/1 thì bật `wild_item` của cột đó với hoạt hình của ô
  Wild đầu tiên và phát tiếng (`AV/Diablo_SlotMachineColumn.ts:206-211`; `AV:327`). Nút `wild-item-00n` nằm giữa cột (`SC:2759`, `y` 235), hoạt hình
  `expanding_wild_*` cao ~718 px — trùm cả 3 ô. Client **không** đổi mã các ô dưới lớp phủ, **không** giới hạn ở cột 2/4 (giới hạn đó chỉ có trong ảnh),
  và **không** tính tiền: `wls` quyết dòng nào thắng. Siêu tốc thì không có lớp phủ (`AV:327`). ⇒ Server phải tự coi cả cột là Wild (đề xuất ghi cả cột
  vào `sbs`: AV2).

### 13.3 Bảng trả (`bt_2`; đọc lại trên ảnh cắt phóng to)

"Tiền thắng sẽ được nhân với giá trị mức cược (khác với tổng cược)" ⇒ × **mức cược một dòng**.

| Mã | Ký hiệu | 2 | 3 | 4 | 5 |
|---|---|---|---|---|---|
| 3 | Spider-Man | ×2 | ×40 | ×200 | ×1000 |
| 4 | Black Widow | — | ×30 | ×100 | ×400 |
| 5 | Rocket | — | ×30 | ×100 | ×400 |
| 6 | Groot | — | ×20 | ×100 | ×250 |
| 7 | Ant-Man | — | ×20 | ×100 | ×250 |
| 8 | Búa Thor | — | ×10 | ×35 | ×200 |
| 9 | Khiên | — | ×5 | ×30 | ×150 |
| 10 | Mắt Agamotto | — | ×5 | ×30 | ×150 |
| 11 | Tinh thể đen | — | ×5 | ×20 | ×50 |
| 12 | Hulk | — | ×5 | ×20 | ×50 |

- Ảnh không có hàng trả cho Wild (0, 1), Jackpot (2), Bonus (13), Free (14). Wild "có thể thay thế tất cả các biểu tượng khác trừ FREE để kết hợp thành
  tổ hợp thắng khác" (`bt_1`).
- Ảnh không nói chiều đọc, không nói "liên tiếp". Client không quyết: nó vẽ mọi dòng có trong `wls` (`AV:467-471`) và hiện `mX`.
- Không có dòng "bao nhiêu cách thắng" như Thần Tài.

### 13.4 20 dòng (`bt_5`; đọc bằng điểm ảnh và bằng mắt)

Mỗi hình là lưới 5×3 có một ô vuông trắng ở mỗi cuộn. Đã đo `y` của ô trắng ở từng cuộn (ba mức cách nhau ~20 px, khớp ba dòng thẳng 1, 2, 3) rồi đối
chiếu bằng mắt — hai cách cho cùng kết quả. `lid` = số trên ảnh − 1; `poss` cuộn 1→5, **0 = hàng dưới** (trên ảnh = hàng trên màn hình).

| lid | poss | lid | poss | lid | poss | lid | poss |
|---|---|---|---|---|---|---|---|
| 0 | 2 2 2 2 2 | 5 | 1 2 1 2 1 | 10 | 1 0 0 0 1 | 15 | 2 0 2 0 2 |
| 1 | 1 1 1 1 1 | 6 | 1 0 1 0 1 | 11 | 0 0 1 0 0 | 16 | 0 2 0 2 0 |
| 2 | 0 0 0 0 0 | 7 | 2 1 2 1 2 | 12 | 2 2 1 2 2 | 17 | 1 1 2 1 1 |
| 3 | 2 1 0 1 2 | 8 | 0 1 0 1 0 | 13 | 0 1 1 1 0 | 18 | 1 1 0 1 1 |
| 4 | 0 1 2 1 0 | 9 | 1 2 2 2 1 | 14 | 2 1 1 1 2 | 19 | 0 0 2 0 0 |

- 🔴 **Dòng 1 là hàng TRÊN** (Thần Tài, Thủy Cung: dòng 1 là hàng giữa) — không chép bảng của bản khác. 20 hình khác nhau từng đôi.
- Client vẽ dòng **chỉ** từ `ls` của 1300 (`AV:669-671`; `drawLine` `AV/Diablo_SlotMachineCmp.ts:146-154` tra `LINE[lid]` theo vị trí mảng) ⇒ `ls` xếp
  `lid` 0..19, mỗi `poss` đúng 5 số 0..2; `lid` ngoài mảng hay `poss` > 2 ⇒ ném lỗi trong `drawLine`.
- Không có nhãn số từng dòng hai bên (chỉ hai huy hiệu "20"), nên đường vẽ chỉ kiểm được bằng client thật: ép một dòng hàng trên, dòng 1 phải sáng.
- Hệ quả của Wild phủ cột (cuộn 2, 4): các dòng có cùng hàng ở cuộn 1, 3, 5 đọc như nhau khi hai cuộn đó là Wild. Bộ (hàng cuộn 1, 3, 5): (2,2,2) lid 0, 7,
  15 · (1,1,1) 1, 5, 6 · (0,0,0) 2, 8, 16 · (2,0,2) 3 · (0,2,0) 4, 19 · (1,2,1) 9, 17 · (1,0,1) 10, 18 · (0,1,0) 11, 13 · (2,1,2) 12, 14 (dùng ở AV4).

### 13.5 Mức cược, tổng cược, chơi thử, thắng lớn

- `bet_array = [100, 1e3, 1e4, 1e4]` (`AV:191`). Màn sảnh của game có ba phòng `btn_1/2/3` (100 / 1.000 / 10.000) và `btn_demo` (chơi thử) =
  `btn_bets[0..3]` (`SC:21208`; `btn_demo` `SC:6184`); `showMain(i)` đặt `bet = bet_array[i]`, `isTrial = i == 3` (`AV:279-284, 430-433`). Nút thử chỉ hiện
  ở sảnh game (`AV:414, 426`).
- Chơi thử: 1307 với `b` 10.000 (`AV:537-538`); giữ nút để tự quay bị cấm ("Không hỗ trợ tự quay ở chế độ chơi thử.", `AV:289`); nền
  `naruto_bg_play_trial` (`AV:433`). Nhãn hũ khi chơi thử là hũ thật mức 10.000 (khớp `b == bet`, `AV:626`).
- Tổng cược = `bet × lineArr.length` (`AV:212-214`) = 20 × mức; nhãn `lblTongCuoc` cập nhật mỗi khung hình (`AV:511-513`; chữ mẫu `"2K"`, `SC:15955`),
  kể cả lúc quay miễn phí.
- Thắng lớn: `mX ≥ 100 × b` (= 5 × tổng cược) và lượt không nổ hũ (`AV:501`).
- Giữ nút quay 1,5 s ⇒ tự quay (`AV:285-291`); nút "siêu tốc" `btn_fast` (`AV:305-307`).

### 13.6 Quay miễn phí

Ảnh `bt_4`: "Các biểu tượng FREE xuất hiện trên màn hình từ 3 con trở lên sẽ được tăng lượt chơi miễn phí tương ứng": ×3 "Tăng 5 lượt", ×4 "Tăng 10 lượt",
×5 "Tăng 20 lượt". "Các lượt chơi miễn phí được tăng sẽ được tính dựa trên mức cược gần nhất trước đó. Tất cả tiền ăn được trong lượt chơi miễn phí sẽ
được cộng dồn."

Client (như họ, `HOP-DONG-SLOT-LON.md` §5):

- Không có lệnh quay miễn phí; lượt miễn phí là 1302 thường. Đếm: `wonFreeSpins = fss − currentFreeSpin`; > 0 ⇒ `currentFreeSpin = fss`; ngược lại, còn lượt
  ⇒ trừ 1 và cập nhật ô đếm (`AV:568-570`) ⇒ `fss` = lượt **còn lại ở đúng mức của lượt đó, tính sau lượt đó**.
- Lượt trúng (`wonFreeSpins > 0`): hoạt hình FREE 3 s và hiện ô đếm (`AV:353-358`), **không** gọi `showResult`: tiền dòng, thắng lớn, màn nổ hũ của
  chính lượt đó không hiện (tiền vẫn vào ví; 13.10 mục 2).
- Trúng thêm khi còn `c` lượt: server trả `c − 1 + w` (w ∈ {5, 10, 20}) ⇒ `wonFreeSpins = w − 1 ≥ 4` ⇒ client đếm đúng. Tật "trúng thêm đúng 1 lượt" của
  Thủy Cung (§14.5) **không** xảy ra ở Avenger.
- 1300 `fss: [{aid:1, b, fs, ls}]` chỉ áp khi `b == bet` (`AV:718`): đặt số đếm và `lineArr = ls` (`setLines2`, `AV:674-676`). `subscribe()` chạy trong
  `initUI` khi `bet` còn 0 (`AV:190, 399`), và `showMain` đặt lại số đếm (`AV:448-449`) ⇒ vào game không thấy lượt treo (13.10 mục 1). `lineArr` giữ
  `fss.ls` tới lần 1300 sau ⇒ `fss.ls` phải là đủ 20 `lid`.
- **Không có bảng tổng tiền lượt miễn phí** (khác Thủy Cung): trong cảnh không có nhãn nào như vậy (đã liệt kê cả 39 nhãn có chữ). "Cộng dồn" của ảnh chỉ
  có thể là tiền từng lượt vào ví.
- Đổi phòng giữa chuỗi: `showMain` đặt số đếm về 0 (`AV:449`); quay lại phòng cũ, lượt kế hiện như vừa trúng (như họ §5).

### 13.7 Vòng thưởng "Bonus Game" — 6 viên đá vô cực (`AV/DiabloBonusView.ts`, `AV/DiabloBonusItemView.ts`)

Ảnh `bt_3`: "Khi biểu tượng BONUS xuất hiện nhiều hơn 3 con trên màn hình trong lượt quay đó, không cần theo tổ hợp thắng, sẽ kích hoạt trò chơi Bonus.
Với tổng giải thưởng có thể lên gấp 5 lần tổng tiền cược."

Luồng client:

1. Máy dừng, có `miniGameDict` ⇒ nếu có dòng thắng: vẽ các dòng và hiện **Σ `crd`** của `wls`, 1 s sau mở vòng; không có dòng thì mở ngay
   (`AV:327-341`). Rồi `return`: lượt này không FREE, không thắng lớn, không màn nổ hũ, không xin 310 (13.10 mục 3).
2. `show(MG, n)` (`AV/DiabloBonusView.ts:76-123`), `n` = 2 nếu siêu tốc, ngược lại 1 (`AV:339`):
   - `multiRate = MG.rate` (`:89`);
   - với từng phần tử của `MG.items`, tra `MG.stg` theo `id` lấy `b2`; không thấy ⇒ 0 (`:90-104`);
   - **`MG.m` vào thẳng nhãn bảng tổng** (`:105, 108`) — bảng "Chúc mừng bạn đã trúng / *m* / Từ Bonus Game" (`SC:31118, 19317, 31142`);
   - 6 viên đá: nút `item-000` … `item-005` (`SC:2071-2221`), hoạt hình `appear_0..5`, `idle_0..5`, `disappear_0..5` của `avenger_minigame_item.json`,
     ảnh `INFINITY STONE BONUS GAME.png`; đá hiện sau `3/n` s (`:118-122`).
3. Bấm một viên chưa mở (`:66-74`; viên đã mở bị khoá, `AV/DiabloBonusItemView.ts:57`): hiện **vật kế tiếp** của `items` (theo thứ tự, bấm viên nào cũng
   vậy) với chữ `"+" + formatMoneyNumber(rate × bet × b2)`, `bet` là mức cược dòng phía client (`:125-133`; `AV/DiabloBonusItemView.ts:56-66`;
   `formatMoneyNumber` làm tròn 2 số lẻ, viết K / M / B: `base/_restored_scripts/r003/StringUtils.ts:55-60`).
4. Kết thúc khi mở hết `items` (bảng tổng sau 1 s, `:131`) **hoặc** hết đếm ngược: 10 s, 3 s ở siêu tốc (`:84`); bắt đầu 3 s sau hoạt hình mở màn và đặt
   lại 1,5 s sau mỗi lần mở (`:113, 131, 135-148`). Hết giờ **kết thúc vòng**, không tự mở vật (`:145`). Bảng tổng hiện 4 s (`:150-165`) ⇒
   `finishedBonus` (`AV:250-261`): vẽ lại dòng, xin 310, hiện `mX`.
5. Mã không giới hạn số vật, nhưng chỉ có 6 viên, mỗi viên mở một lần ⇒ hơn 6 vật thì người chơi không mở hết; vòng chỉ dứt bằng đồng hồ.

Server phải gửi gì để màn khớp tiền:

- Bảng tổng in thẳng `m`; từng viên client tự tính `rate × mức dòng × b2`. Hai số khớp khi **`m = rate × mức dòng × Σ b2(items)`** (mọi vật),
  **`items.length ≤ 6`**, mọi `items[i]` có trong `stg`, `rate` và `b2` nguyên ≥ 1 (tiền nguyên; `b2` phải là số — client nhân, không gọi `toFixed`).
- Ví nhận đủ `m` trong giao dịch lượt quay, người chơi mở bao nhiêu viên cũng vậy (bảng tổng luôn in `m`); `mX = Σ crd + m` (dòng nổ hũ có `crd` = tiền hũ).
- Không có "vật kết thúc" kiểu đèn vỡ của Thần Tài: một vật giá 0 sẽ hiện "+0" trên một viên đá.
- `hMG` truthy mà `MG` thiếu `items` hay `stg` ⇒ ném lỗi trong `show`, màn kẹt (nút quay không mở lại). `hMG` truthy mà không có `MG` ⇒ không có vòng.
- "Tổng giải thưởng có thể lên gấp 5 lần tổng tiền cược" ⇒ `m ≤ 5 × 20 × mức dòng = 100 × mức dòng` (AV7). Chữ mẫu trong cảnh (`+1.5M` ×6, `7,500,000`)
  không khớp trần này ở mức cược nào (7,5 tr là 37,5 lần tổng cược mức 10.000) — chữ thừa của game gốc, không phải nguồn.

### 13.8 Nổ hũ

- **Điều kiện** (`bt_1`): Wild Captain Marvel (0) chỉ ở cuộn 2, Wild Iron Man (1) chỉ ở cuộn 4, mỗi cái phủ cả cuộn; Jackpot (2) chỉ ở cuộn 1, 3, 5;
  "Xuất hiện các biểu tượng này cùng lúc trên một line sẽ trúng JACKPOT" ⇒ trên một dòng: **Jackpot · Wild 0 · Jackpot · Wild 1 · Jackpot**. Giả thuyết của
  §13 cũ khớp ảnh; không có cách đọc khác vì mỗi ký hiệu chỉ ở cuộn của nó. Vì cuộn 2, 4 phủ cả cột, mẫu chỉ phụ thuộc hàng của ba Jackpot ở cuộn 1, 3, 5
  ⇒ nhiều `lid` cùng thành mẫu trong một lượt (vd. ba Jackpot hàng trên: `lid` 0, 7, 15 — bảng bộ hàng ở 13.4) — AV4.
- **Client**: nổ = có dòng `wls` với `iJ == 1` (`AV:564-566`). Màn NỔ HŨ (`AV/DiabloNoHuView.ts:54-87`) đếm lên tới **`mX`** trong 4 s (`AV:476`) — không có
  ô tiền hũ riêng; tự quay thì tự đóng sau 14,5 s, quay tay thì bấm đóng được sau 6 s (`AV:477-481`); đóng ⇒ `finishedJackpot` hiện `mX` (`AV:263-266`).
  Không hiện khi lượt cũng có vòng thưởng hoặc trúng lượt miễn phí (`AV:327-341, 353-358`).
- Nhãn hũ trong game: dòng `Js` có `aid == _aid` và `b == bet` (`AV:625-645`). Nhãn ba phòng ở sảnh game (`lbl_jackpot1..3`, `SC:14188, 14201, 14214`) =
  ba dòng đầu của `_jackpotInfos` sau khi xếp (`aid` 1 theo `b` tăng, rồi `aid` 2; `AV:592-623, 647-663`) ⇒ 1300 cần đúng ba dòng `gid` 218, `aid` 1,
  `b` 100 / 1.000 / 10.000.
- 🔴 `gid` trên **từng dòng** `Js` (`AV:581`), như ba bản kia.
- Ảnh Avenger **không in mầm hũ** (`bt_1` không có số).
- Sảnh chung: khung 10000 lọc `gid == 218` (`MGNC:861`) và cần ≥ 3 dòng khi đã có dòng (`MGNC:875`); popup hũ sảnh có ô `gameID: 218`
  (`lobby/data/prefabs/slotTopJackpotView.prefab:3283`), hiện dòng có `b` khớp nút 100 / 1.000 / 10.000 / 100.000
  (`lobby/_restored_scripts/r005/TopJackpotPopup.ts:63, 88-127`); biểu tượng `lobby/data/sprites/logos/tophu_icon_218.png`.

### 13.9 REST (`Define:1225-1229`)

| Lệnh | Mở từ | Ô client đọc | Bằng chứng |
|---|---|---|---|
| `fetchSlotMachineHistory&assetId=1&limit=6&skip=<6 × (trang − 1)>&gameId=218` | nút lịch sử ở thanh trên (`AV:311-313`); "Lịch Sử Đặt Cược" trong cài đặt (`AV/DiabloSettingView.ts:56-58`) | `data.items` (null ⇒ popup không mở), `data.count`; mỗi dòng `sessionId`, `betting`, `money`, `totalBet`, `numLines`, `createdTime`, `symbols[]`, `payoutLines[{id}]` | `AV/DiabloBetHistoryView.ts:84-120` |
| `fetchSlotJackpotHistory&gameId=218&limit=6&skip=<6 × (trang − 1)>` | "Lịch Sử Hũ" trong cài đặt (`AV/DiabloSettingView.ts:59-61`) | `data.items` (null ⇒ popup không mở), `data.count`; mỗi dòng `displayName`, `betting`, `money`, `description` (gọi `toString()`), `createdTime` | `AV/DiabloJackpotHistoryView.ts:70-98`; `AV/DiabloJackpotHistoryItemView.ts:37-43` |

- **Không** gọi `fetchTopSlotMachine` (grep `_URL` cả bundle: chỉ hai lệnh trên) ⇒ Avenger không có bảng xếp hạng.
- "Lịch Sử Cược" (tiêu đề `SC:27997`): cột Phiên · Thời Gian · Mức Cược · Số Line Cược · Tổng Cược · Số Line Trúng · Tiền Thắng (`SC:29144-29348`); hiện
  `"#" + sessionId`, `formatNumber(betting)`, `numLines.toString()`, **`totalBet.toString()` (không phân cách nghìn)**, `payoutLines.length`,
  `formatNumber(money)` (`AV/DiabloBetHistoryItemView.ts:46-53`).
- Chi tiết (`AV/DiabloBetHistoryDetail.ts:48-103`): ký hiệu thứ n vào ô n; mảng ô xếp hàng dưới trước, cuộn 1→5 (`SC:19584`; ô `y` 80 / 225 / 370,
  `SC:7409, 7443, 7477`) ⇒ `symbols` theo thứ tự `sbs`. Ô nào Wild thì bật lớp Wild của cột `n % 5` (`:59-67`); vẽ dòng qua ô `cuộn + 5 × poss` bằng
  `LINE` của 1300 (`:87-103`), mỗi dòng 2,5 s (`:70`).
- "Lịch Sử Hũ" (tiêu đề `SC:29534`): cột Thời Gian · Tài Khoản · Mức Cược · Tiền Thắng · Loại (`SC:30338-30474`).

### 13.10 Tật của client Avenger (server sống được với tất cả, không vá trừ khi chủ dự án muốn)

1. Vào game không thấy lượt miễn phí đang treo (1300 tới khi `bet` = 0, `AV:190, 399, 718`; `showMain` đặt lại, `AV:448-449`): lượt đầu ở mức đó hiện FREE
   như vừa trúng (`AV:568`); còn đúng 1 lượt thì lượt đó trôi qua lặng lẽ. Chỉ hiển thị.
2. Lượt trúng lượt miễn phí không gọi `showResult` (`AV:353-358`): tiền dòng, thắng lớn, màn nổ hũ của chính lượt đó không hiện; nhãn tiền không cập nhật.
3. Lượt có vòng thưởng `return` sớm (`AV:327-341`): không FREE, không thắng lớn, **không màn nổ hũ** dù lượt đó nổ; ô đếm lượt miễn phí chỉ hiện từ lượt
   sau. `finishedBonus` hiện `mX` (`AV:259`).
4. `miniGameDict` không bao giờ được xoá (`AV:250-261, 515-533, 547-553`): ngay sau lượt có vòng thưởng, một lượt trả lỗi (`mgs`) hoặc đăng nhập lại
   minigame giữa lúc quay ⇒ vòng thưởng cũ chạy lại (bảng tổng in `m` cũ, rồi `mX` hiện 0). Chỉ hiển thị (như Thủy Cung §14.7).
5. Siêu tốc: không có lớp phủ Wild (`AV:327`) — nếu `sbs` chỉ có một ô Wild, người chơi thấy một ô Wild mà cả cột được tính (lý do AV2 ghi cả cột vào `sbs`);
   đếm ngược vòng thưởng 3 s (`AV/DiabloBonusView.ts:84`).
6. Vòng thưởng: hơn 6 vật thì không mở hết; bảng tổng luôn in `m` của server, từng viên in `rate × bet × b2` — sai công thức là hai số lệch (13.7).
7. Lịch sử cược: `totalBet` in thô `toString()` (`AV/DiabloBetHistoryItemView.ts:51`); mỗi lần hiện trang lại gắn thêm một bộ nghe nút "chi tiết"
   (`:62-64`) — bấm một lần chạy nhiều lần, lần cuối thắng; vô hại.
8. Chi tiết lịch sử dùng `LINE` từ 1300 (`AV/DiabloBetHistoryDetail.ts:89`): mở trước khi 1300 tới ⇒ bảng tĩnh 3 cuộn (`AV/Diablo_SlotMachineCmp.ts:179`),
   vẽ sai hoặc ném lỗi.
9. Hai popup REST không mở khi `items` null (`AV/DiabloBetHistoryView.ts:93-118`, `AV/DiabloJackpotHistoryView.ts:79-96`) ⇒ luôn gửi `items: []`.
10. `lblTongCuoc` hiện tổng cược cả khi quay miễn phí (`AV:512`).
11. Như họ: rời game không gửi gì (`base/_restored_scripts/r001/BaseFullScreenGameView.ts:126-128`); 1302 không được trả lời là kẹt; `mgs` rỗng cũng là lỗi.

### 13.11 Chỗ server hiện có chưa làm được (`backend/src`)

| Avenger cần | Hiện có | Hướng |
|---|---|---|
| Hai mã Wild (0 ở cuộn 2, 1 ở cuộn 4), như nhau khi đọc dòng | `LinePays` nhận **một** `wild` (`Games.Slots/LinePays.cs:26`) | bản Avenger quy mã 1 về 0 trước `Read`, hoặc `LinePays` nhận một tập Wild |
| Wild phủ cả cuộn | `LineGrid.Draw` rút từng ô độc lập (`Games.Slots/SlotMachine.cs:146-161`); `LineGrid.Accepts` chỉ kiểm từng ô (`:176-194`) | bản Avenger phủ cột sau khi rút, trong `DrawJackpot` và với lưới admin ép; `Accepts` từ chối cột có Wild chưa phủ (AV2) |
| Mẫu nổ trộn ký hiệu J·W·J·W·J | `LinePays` chỉ nổ khi **cả 5 ô là chính Jackpot** (`LinePays.cs:86-89`) và ném lỗi nếu Wild được thay Jackpot (`:35`) | bản Avenger tự kiểm mẫu nổ; hàng Jackpot của bảng toàn 0 (AV4) |
| Vòng thưởng không "đèn", ≤ 6 vật, hệ số lộ trên từng vật | `PickBonus` luôn thêm đèn giá 0 ở cuối (`Games.Slots/PickBonus.cs:118`; `Holds` đòi `items[^1] == Lamp`, `:130`) | `PickBonus` có tùy chọn không đèn, hoặc một `ISlotBonus` mới; công thức `Σ prize × basis × multiplier` với `PickBonusBasis.LineStake` (`:4-8, 135`) đã đúng công thức client |
| Bảng trọng số khác nhau theo cuộn | đã có: `LineGrid.Draw(IReadOnlyList<WeightedSymbols> reels, …)`; Thần Tài dùng một bảng × 5 (`ThanTai/ThanTaiMachine.cs:98`) | dùng sẵn |
| Không X2, không `lsp` / `lss` / `taxes` | `BigSlotFrames.Subscribed(…, gambles: false, …)` (`Platform.Protocol/Slots/BigSlotFrames.cs:79`); `Spun(…, gamble: null)` (`:153`); `b2` nguyên (`:140`) | không đổi khung |
| Ràng buộc vòng thưởng trong DB | `ck_slot_spin_bonus`: hệ số ≥ 1, ≥ 2 vật (`Platform.Infrastructure/Persistence/Sql/V220_bigslot.sql:45-49`) | 3–6 viên thỏa |
| Đếm Free / Bonus ở mọi ô | `LineGrid.Count` (`SlotMachine.cs:163`) | dùng sẵn (đếm trên lưới đã phủ) |
| REST lịch sử, lịch sử hũ | `fetchSlotMachineHistory`, `fetchSlotJackpotHistory` tầng họ (`Platform.Api/Lobby/LobbyEndpoints.cs:95, 97`) | dùng sẵn |
| Bản vào họ | `SlotMachines.All` (`SlotMachine.cs:91-98`) | thêm `Avenger/AvengerMachine` |

### 13.12 Sửa bản khảo sát §13 cũ (và §1, §6 của `HOP-DONG-SLOT-LON.md`)

1. §1 bảng "Bundle, prefab … `slot_avenger`, `prefab_avenger`": **không có tệp `prefab_avenger.prefab`**; game mở cảnh `scene_avenger` (`Define:70, 768-773`),
   tọa độ đọc từ cảnh (13.0). Thần Tài, Thủy Cung, Hải Tặc đều có tệp prefab; Avenger thì không.
2. §6 hàng Avenger: "Tổng in … `m` (`118`)" ⇒ đúng là `:105, 108` (`:118` là `delay(3/n)`); "Kết thúc: hết `items`" thiếu: **hoặc hết đếm ngược 10 s
   (3 s ở siêu tốc), đặt lại sau mỗi lần mở**, và chỉ có 6 viên.
3. §13 "Wild 0 chỉ ở cột 2, Wild 1 chỉ ở cột 4, mỗi cái phủ cả cột (`AV/Diablo_SlotMachineColumn.ts:206-211`)": "chỉ cột 2 / 4" và "phủ cả cột" là của
   **ảnh `bt_1`**; mã `:206-211` phủ **bất kỳ** cột có mã 0/1, chỉ là lớp hình, và bỏ qua ở siêu tốc (`AV:327`).
4. §13 Jackpot: giả thuyết đúng theo ảnh. Bổ sung: Wild phải thay Jackpot (khác Q5 của Thần Tài), và nhiều dòng cùng thành mẫu trong một lượt.
5. §13 Free "cộng dồn": Avenger không có bảng tổng như Thủy Cung; chỉ là tiền từng lượt vào ví.
6. §13 Bonus: thiếu — vòng in thẳng `MG.m`, từng viên `rate × mức dòng × b2`, 6 viên, đếm ngược kết thúc vòng.
7. §13 "20 dòng có hình (`_5.png`)": đã đọc (13.4); dòng 1 là hàng trên.
8. Tên mã 10 ("Con mắt" = Mắt Agamotto) đúng; mã 11 "vibranium" là đoán theo hình — chưa chắc, không ảnh hưởng mã.

Bảng trả của §13 cũ đúng từng số (đã đọc lại trên ảnh phóng to).

### 13.13 Chưa chắc / không có nguồn trong client

- Mọi điều client không quyết — chiều đọc dòng, Wild thay gì khi đếm Free / Bonus, nổ hũ khi nhiều dòng cùng thành mẫu, mầm hũ, "nhiều hơn 3" Bonus,
  nội dung vòng thưởng, số lượt khi ≥ 6 Free, RTP, số dòng nhận — đề xuất ở `THIET-KE-SLOT-LON.md` §17.
- Server gốc gửi `sbs` đã phủ cột hay chỉ một ô Wild: không có bản bắt gói; đề xuất ở AV2.
- Tên ký hiệu 11.
- Chỉ kiểm được bằng client thật (sau khi có server): đường vẽ 20 dòng (dòng 1 hàng trên), lớp Wild phủ đúng cột, vòng 6 viên khớp `m`, màn nổ hũ, thứ tự
  ô chi tiết lịch sử.

## 14. Tật của client

Không vá trong đợt này trừ khi chủ dự án muốn (`THIET-KE-SLOT-LON.md` §8.4); server sống được với tất cả.

1. Lỗi X2 không hiện chữ: `x2GameResponse` hiện toast khi `mgs` **rỗng** (`TT/ASX2View.ts:139-142`; bản gốc có lẽ là `!= null`). Server vẫn gửi `mgs`.
2. Đóng màn X2 bằng nút X không gửi 1309 (§7).
3. Vừa vào game thường không thấy lượt miễn phí đang treo (§3); lượt kế ở mức đó vẫn miễn phí và client đếm lại từ `fss`.
4. Đổi dòng khi còn lượt miễn phí: client tính tổng cược theo dòng mới, server chơi theo dòng đã lưu ⇒ dòng chữ "… X … = …" của vòng thưởng lệch; tiền theo server.
5. Thủy Cung: lượt miễn phí trúng đúng 1 lượt khi đang còn lượt ⇒ `fss − current = 0`, client trừ 1 dù server còn; lượt kế vẫn miễn phí. Client về 0 sớm
   một lượt nên bảng tổng lượt miễn phí hiện sớm và thiếu tiền lượt cuối (đã kiểm lại 2026-11-06).
6. Thủy Cung đếm `10 == t` (`TC:660`) trong khi mã chỉ 0–6 (`TC/MIB_SlotMachineItemView.ts:68`): mã chép thừa, không ảnh hưởng.
7. Thủy Cung: lượt trả lỗi hoặc đăng nhập lại ngay sau lượt có vòng thưởng thì vòng thưởng cũ chạy lại (`miniGameDict` không xoá ở `finishedBonus`,
   `TC:279-290, 372-386, 646-651`); chỉ là hiển thị.
8. Thủy Cung: lượt nổ hũ hoặc thắng lớn cùng lượt có vòng thưởng / lượt miễn phí mới thì không hiện màn nổ hũ / thắng lớn; lượt trúng lượt miễn phí
   không hiện tiền thắng của chính nó (§11.6).
9. Thủy Cung: 1300 `fss` không bao giờ khớp lúc vào game (mức cược còn 0, `TC:197, 465-468`; `showMain` còn đặt lại số đếm, `TC:529`) ⇒ lượt miễn phí
   đang treo hiện ra ở lượt quay đầu như vừa trúng.
10. Thủy Cung: bảng tổng "Kho báu" nhân với hệ số của các la bàn **đã mở** (`TC/MIBBonusView.ts:206, 270, 287`): hết 15 s mà còn la bàn chưa mở thì
   bảng hiện ít hơn `m` (vd. vật `[-1, 0, 3]` ở mức 100 không bấm: server trả `(5 + 120) × 100 × 2` = 25.000, bảng in 12.500). Tiền đúng: ví nhận đủ
   `m`, `mX` hiện sau đó đúng. Tự quay mà không bấm thì luôn hệ số 1. **Vá** (chủ duyệt `THIET-KE-SLOT-LON.md` §16.4 A, 2026-11-06): nhánh client
   `bigslot/client` `169d7580` (vá #26) — bảng nhân `multiRateLast` (= `MG.rate`); có hiệu lực khi lead phát hành (`docs/VA-CLIENT.md`).

## 15. Chưa có nguồn — đề xuất ở `THIET-KE-SLOT-LON.md` §2

- Trọng số cuộn và RTP (client không biết, chỉ hiện kết quả).
- Wild Thần Tài "2 - …"; Wild có thay Jackpot không; dòng được đọc từ trái sang hay mọi phía.
- Nội dung vòng thưởng: bảng giá vật, số vật mở trước đèn vỡ, phân bố hệ số.
- X2 Thần Tài: tỉ lệ thắng, trần số lần.
- Thủy Cung (đề xuất ở `THIET-KE-SLOT-LON.md` §16): chiều đọc dòng; Bonus/Free đếm trên dòng hay bất kỳ ô; nghĩa "Bonus ×1/×5/×8000" và "Free
  ×1/×5/×15"; nội dung vòng thưởng (số vật, giá, la bàn, hũ); mầm hũ; chơi thử có nổ hũ / lượt miễn phí không; xếp hạng liệt kê gì. Hình 20 dòng **đã có**
  (§11.4).
- Hải Tặc bộ ký hiệu miễn phí ↔ mã. Avenger: đề xuất ở `THIET-KE-SLOT-LON.md` §17 (AV1–AV16).

Điểm chỉ thử được bằng client thật, sau khi lead gộp và deploy: đường vẽ 25 dòng, thứ tự ô của chi tiết lịch sử, màn vòng thưởng, X2 và màn nổ hũ.
