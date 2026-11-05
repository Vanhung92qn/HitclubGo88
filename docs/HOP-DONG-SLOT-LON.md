# Hợp đồng dây — họ Slot lớn: Thần Tài (204), Thủy Cung (205), Hải Tặc (217), Avenger (218)

Ngày: 2026-11-05 · Trạng thái: 🟢 HIỆN HÀNH (bản trình duyệt, chưa có mã) — client nói gì với server ở bốn bản slot lớn, đọc trực tiếp từ mã, prefab và ảnh luật. Thần Tài và Thủy Cung (2026-11-06) đọc đủ; Hải Tặc, Avenger ở mức khảo sát, đọc nốt ở phase của từng bản.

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
| Avenger | `DIABLO = 218` | `slot_avenger`, `prefab_avenger` | `Diablo…` | `[100, 1e3, 1e4, 1e4]` (`AV:191`) | 20 | không |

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
| Avenger (`AV/DiabloBonusView.ts:76-133`) | `rate × mức cược dòng × b2` | hết `items` | `rate` | `m` (`118`) |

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

## 13. Avenger (218) — khảo sát

- Ký hiệu 0–14 (`avenger_symbol_1_*.png`): 0 Wild (Captain Marvel) · 1 Wild (Iron Man) · 2 Jackpot · 3 Spider-Man · 4 Black Widow · 5 Rocket · 6 Groot ·
  7 Ant-Man · 8 búa Thor · 9 khiên · 10 Con mắt · 11 vibranium · 12 Hulk · 13 Bonus · 14 Free.
- Wild 0 chỉ ở cột 2, Wild 1 chỉ ở cột 4, mỗi cái phủ cả cột (`AV/Diablo_SlotMachineColumn.ts:206-211`); Wild thay mọi ký hiệu trừ Free. Jackpot chỉ ở
  cột 1, 3, 5; "xuất hiện các biểu tượng này cùng lúc trên một line sẽ trúng JACKPOT" (`avenger_bangthuong_1.png`) ⇒ có lẽ Jackpot · Wild · Jackpot · Wild ·
  Jackpot trên một dòng.
- Bảng, × mức cược dòng (`_2.png`): Spider-Man 2 ×2 / 3 ×40 / 4 ×200 / 5 ×1000 · Black Widow, Rocket 30 / 100 / 400 · Groot, Ant-Man 20 / 100 / 250 ·
  búa 10 / 35 / 200 · khiên, Con mắt 5 / 30 / 150 · vibranium, Hulk 5 / 20 / 50.
- Bonus: "xuất hiện nhiều hơn 3 con … không cần theo tổ hợp thắng"; "tổng giải thưởng có thể lên gấp 5 lần tổng tiền cược" (`_3.png`).
- Free: 3 ⇒ +5, 4 ⇒ +10, 5 ⇒ +20 lượt; "tiền ăn được trong lượt chơi miễn phí sẽ được cộng dồn" (`_4.png`). 20 dòng có hình (`_5.png`).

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
   `m`, `mX` hiện sau đó đúng. Tự quay mà không bấm thì luôn hệ số 1. Vá được ở client (đề xuất, `THIET-KE-SLOT-LON.md` §16.4) — soát C9, 2026-11-06.

## 15. Chưa có nguồn — đề xuất ở `THIET-KE-SLOT-LON.md` §2

- Trọng số cuộn và RTP (client không biết, chỉ hiện kết quả).
- Wild Thần Tài "2 - …"; Wild có thay Jackpot không; dòng được đọc từ trái sang hay mọi phía.
- Nội dung vòng thưởng: bảng giá vật, số vật mở trước đèn vỡ, phân bố hệ số.
- X2 Thần Tài: tỉ lệ thắng, trần số lần.
- Thủy Cung (đề xuất ở `THIET-KE-SLOT-LON.md` §16): chiều đọc dòng; Bonus/Free đếm trên dòng hay bất kỳ ô; nghĩa "Bonus ×1/×5/×8000" và "Free
  ×1/×5/×15"; nội dung vòng thưởng (số vật, giá, la bàn, hũ); mầm hũ; chơi thử có nổ hũ / lượt miễn phí không; xếp hạng liệt kê gì. Hình 20 dòng **đã có**
  (§11.4).
- Hải Tặc bộ ký hiệu miễn phí ↔ mã; Avenger mẫu nổ hũ, Bonus "nhiều hơn 3".

Điểm chỉ thử được bằng client thật, sau khi lead gộp và deploy: đường vẽ 25 dòng, thứ tự ô của chi tiết lịch sử, màn vòng thưởng, X2 và màn nổ hũ.
