# Hợp đồng dây — họ Slot lớn: Thần Tài (204), Thủy Cung (205), Hải Tặc (217), Avenger (218)

Ngày: 2026-11-05 · Trạng thái: 🟢 HIỆN HÀNH (bản trình duyệt, chưa có mã) — client nói gì với server ở bốn bản slot lớn, đọc trực tiếp từ mã, prefab và ảnh luật. Thần Tài, Thủy Cung, Avenger (2026-11-06) và Hải Tặc (2026-11-07) đọc đủ.

> **Gói dọn 2C (V732, 2026-12-17):** dòng Hitclub + Go88 không còn bốn bản slot lớn của Sunwin — Thần Tài Classic (204), Thủy Cung (205), Hải
> Tặc (217), Avenger (218) mất công tắc, dây và host. Phần họ dùng chung vẫn chạy cho Thần Tài WildPops (2204, client vẫn gửi 204): lưới
> `ThanTaiGrid`, `LinePays`, `Gamble` (X2), `PickBonus`, kho lượt, đối soát, lịch sử. Luật thuần Avenger (`Games.Slots/Avenger`, Sáu viên đá) giữ
> cùng bài test luật, không game. Cơ chế chuỗi miễn phí của Hải Tặc (`FreeSpinChain`, `SlotChainPlaysAsItsStateSays`) còn trong mã, không game
> nào dùng (chờ bước 6.3). Mọi đoạn về bốn bản đó dưới đây là lịch sử.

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
| Hải Tặc (`HT/BigCityBonusView.ts:145-224`, §12.7) | `b2 × tổng cược` (không `toFixed`) | vật **kế tiếp** có `b2 = 0` ⇒ 3,5 s sau sang ba cửa, người chơi không phải bấm đầu lâu (`212-221`) | bộ theo số mã 10 trong `sbs` (`120`; dưới 3 cũng ra {3,4,5}) | `Σ b2 × tổng cược` " x " `rate` " = " `m` (`176-178`) |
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

Hải Tặc khác hai chỗ (§12.8): khoá cả 4 lá ngay khi gửi 1306 (mục 2 không xảy ra) và **không có nút đóng** (mục 5 không xảy ra; X2 vẫn có thể treo khi
rớt mạng hay tải lại trang).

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

## 12. Hải Tặc (217) — đọc đủ client 2026-11-07, câu hỏi luật **duyệt theo đề xuất 2026-11-07** (`THIET-KE-SLOT-LON.md` §18; E1–E9 xong, chờ lead gộp)

Một agent đọc trọn 19 tệp mã `BigCity…` (3.212 dòng), prefab `prefab_haitac.prefab` (đọc bằng JSON: 5.673 đối tượng), cảnh `scene_haitac.scene`;
so mọi câu quyết định với `Client/_reference_original_js/slot_haitac.js`; đọc 25 cặp ảnh nút chọn dòng bằng điểm ảnh. Phiên làn đọc bảy ảnh luật
(`BT_1_1` … `BT_5`, 12.3) và cả bộ ảnh ký hiệu miễn phí, rồi kiểm lại tận mắt các điểm quyết định: bộ ký hiệu theo phòng và bộ miễn phí
(`HT/BigCity_SlotMachineItemView.ts:29-47`), lớp phủ cột (`HT/BigCity_SlotMachineColumn.ts:210-220`), `playStickyWildFx` không ai gọi (grep TS và `JS`),
`IsFreeSpin` / `getBonusCount` / `onMachineStopped` / `receiveData` / `finishFreeSpins` (`HT:255-261, 364-406, 618-644`), vòng thưởng
(`HT/BigCityBonusView.ts:112-130, 150-178, 202-222`; `HT/BigCityBonusItemView.ts:52-77`), X2 (`HT/BigCityX2View.ts:92-130, 192-209`), bảng chọn dòng
(`HT/BigCityLineSelectionView.ts:41-98`), ảnh nút dòng 1, 2, 22, 23 và ba ô dòng của ảnh luật (12.4). Khuôn dây chung §2–§9 áp nguyên; dưới đây là chỗ
riêng của bản này.

**Viết tắt** (đường dẫn tính từ `Client/assets/`): `HT:n` = `slot_haitac/_restored_scripts/r000/BigCityFullScreenGameView.ts:n`; `HT/<Tệp>:n` = tệp khác cùng
thư mục; `PF:n` = `slot_haitac/data/prefab_haitac.prefab:n` (JSON in đẹp, dòng dùng được); `SC:n` = `slot_haitac/data/scene_haitac.scene:n`;
`CD/n` = cặp ảnh `slot_haitac/data/res/haitac_sprites/haitac_chondong/haitac_btn{1,2}_line_<n>.png`; `SYM/<tên>` =
`slot_haitac/data/res/haitac_sprites/haitac_symbols/<tên>.png`; `JS` = `Client/_reference_original_js/slot_haitac.js` (đã thu gọn, 57 dòng: dẫn bằng
đoạn chép nguyên văn); `BT_n` = `slot_haitac/data/res/haitac_sprites/haitac_bangthuong/haitac_bangthuong_<n>.png`; `Define`, `MGNC`, `TT` như đầu tệp; `BE/` = `backend/src/` của worktree `game/bigslot`.

### 12.0 Bundle, cảnh, nguồn

- Bundle `slot_haitac`, gid `BIGCITY: 217` (`Define:400`). `base/_restored_scripts/r000/GameInfo.ts:98-99`: `bundleName = "slot_haitac"`,
  `prefabName = "prefab_haitac"`, `loadingBGName = "haitac.png"`, `getBundleInfo()` = `Define:774-779` (`scene: G.slot_haitac` = `"scene_haitac"`, `Define:71`).
- Sảnh mở game bằng **cảnh**: `runScene({bundle: getBundleInfo(), …})` (`lobby/_restored_scripts/r002/LobbyViewController.ts:2454-2455`). `scene_haitac.scene`
  (305 dòng) chỉ có `Canvas`, `Camera` (`SC:78, 125`) và một `cc.PrefabInstance` (`SC:154`) của tài sản uuid `49fbf3b1-2d7e-4674-90c0-29e85e85e064`
  (`SC:141-150`) = `prefab_haitac.prefab` (theo `prefab_haitac.prefab.meta`), đổi tên nút thành `prefab_haitac` (`SC:173`) ⇒ **cây nút nằm trong prefab** (khác
  Avenger §13.0: Hải Tặc có tệp prefab và dùng nó). `scene_haitac_alone.scene` là bản chép cả cây với `isStandAlone: true`
  (`slot_haitac/data/scene_haitac_alone.scene:27630`). Bản build liệt kê hai cảnh và `data/prefab_haitac` (`Client/build/web-mobile/assets/slot_haitac/config.3408a.json`).
- Vòng đời: `BaseFullScreenGameView` gọi `show()` khi không standalone (`base/_restored_scripts/r001/BaseFullScreenGameView.ts:75`), `show()` gọi `initUI()`
  (`:170-179`). `initUI` (`HT:435-445`) gửi 1300 **ngay** (`HT:444`) rồi 1 s sau hiện sảnh game: 3 phòng + chơi thử (`btn_1000`, `btn_10000`, `btn_100000`,
  `btn_demo`, `PF:4599, 4632, 4665, 9429`; `HT:318-323`). Rời game (`btn_lobby_back`, `HT:348-350`) chỉ phát sự kiện cục bộ (`BaseFullScreenGameView.ts:126-128`).
- Mã là khuôn của một game "pvz" đổi tên: thuộc tính `diablo_SlotMachineCmp` (`HT:98-99`), nút `pvz_*`, ảnh đổi tên `pvz → haitac` lúc nạp
  (`HT/BigCity_SlotMachineItemView.ts:63-76`); `release()`/`releaseBundle()` còn nhắm `slot_pvz`/`prefab_pvz` (`HT:423-427, 868-872`) — không liên quan server.
- **So với JS gốc** (`JS`) — khớp từng chữ ở mọi câu quyết định: `bet_array=[1e3,1e4,1e5,1e5]`; `isTrial?1307:T.SPIN`;
  `isWild=function(){return 0==this.item.code}`; `IsFreeSpin=function(){return this.spr_background.spriteFrame.name==this.sprFrame_backgrounds[4].name}`;
  `showWild=…f.getInstance().IsFreeSpin())||n.length>0&&(this.wild_item.node.active=!0,…)`; `getRandomInt(1,11)`; `11*n+this.item.code`; `t>3&&(t=3)` (hai lần);
  `10==t&&s.bonusCount++`; `receiveData` (`this.wonFreeSpins=l-this.currentFreeSpin…`) và nhánh `n.wonFreeSpins>0?…n.sprFrame_backgrounds[4]…`;
  `finishFreeSpins=…this.diablo_SlotMachineCmp.hideStickyWild()…`; `playStickyWildFx` có **đúng một lần** (định nghĩa, không ai gọi); vòng thưởng
  `p+=this.wonMNGItems[y].rate*w.getInstance().getTotalBet()` và `" x "+this.multiRate+" = "`, `open` kiểm vật kế tiếp
  `(i=this.wonMNGItems[this.openedCount].rate*w.getInstance().getTotalBet())>0`, `openOutDoor` `3==i?(…1,2,3):4==i?(…2,3,4):(…3,4,5)`,
  `timeCountDown=2==e?3:10`; vật thưởng không khoá nút (thân `open=function(e){if(e>0){…}` không có `interactable`); X2 `request` gửi `{cmd:1306}` rồi
  `this.items.forEach((function(t,e){t.interactable=!1}))`, `x2GameResponse` (`null==t.mgs||null==t.mgs` — ngược), `stop` gửi `{cmd:1309}`, `randomResults`;
  `checkX2Game2` (`t.gs&&e?this.bigCityX2View.open(o):…`), `n.lsp&&(_=n.lsp,this.checkX2Game2(_))`; `100*e.bet`; `n<13`; đúng hai lời gọi `setText` (vòng
  thưởng, X2); `setDefaultLines` chỉ có định nghĩa. **Không thấy chỗ nào lệch** giữa TS khôi phục và JS gốc.

### 12.1 Lệnh

**Lên** — socket minigame, `[6,"MiniGame","slotMachinePlugin",{…}]` (`HT:606-607, 880-881`; `HT/BigCityX2View.ts:99-100, 198-199`):

| cmd | Thân | Khi nào | Bằng chứng |
|---|---|---|---|
| 1300 | `{cmd:1300, gid:217}` | `initUI` (`HT:444`) và khi socket minigame đăng nhập lại (`handleLoggedIn`, `HT:517-520`, gọi từ `MGNC:816-819`) | `subscribe` `HT:874-882` |
| 1302 | `{cmd:1302, b, aid, ls, gid:217}` | bấm quay khi mọi cuộn đã dừng và `lineArr` không rỗng (`HT:572-592`); tự quay: giữ nút ~2 s (`HT:324-330`) | `requestSpin` `HT:598-608` |
| 1307 | như 1302, `b` = 100.000 | phòng chơi thử (`isTrial`, `HT:474, 600`) | |
| 1306 | `{cmd:1306, gid:217, aid}` | bấm một trong 4 lá X2 | `HT/BigCityX2View.ts:81-104` |
| 1309 | `{cmd:1309, gid:217, aid}` | nút "Dừng" của X2; không chờ trả lời | `HT/BigCityX2View.ts:192-202` |

- `b` = mức cược **một dòng** (1.000 / 10.000 / 100.000; `HT:473, 601`). `aid` = `_aid`, khởi 1 (`HT:240`), chép từ mỗi 1302 (`HT:620`). `ls` = `lineArr`
  (`HT:603-604`): sau 1300 là mọi `lid` theo thứ tự mảng (`setLines`, `HT:737-744`); sau khi người chơi bấm bảng chọn dòng là **chỉ số các toggle đang bật**
  0..24 (`HT/BigCityLineSelectionView.ts:43-48, 79-85` → `updateLines`, `HT:750-753`); sau 1300 có `fss` khớp mức là `fss.ls` (`setLines2`, `HT:746-748, 823`).
- **Không bao giờ gửi**: 1301 (`subscribe(false)` không ai gọi: `HT:444, 519`); 1303/1305 (tự quay = client gửi 1302 liên tiếp từ `HT:384, 403, 405, 294`); 1308.
  Vòng thưởng không gửi gì. Grep `send(` / `sendGET` cả bundle: chỉ `HT:607, 881`, `HT/BigCityX2View.ts:100, 199` và hai lệnh REST (12.10).

**Xuống** — `handleMessage` (`HT:775-852`). Khung 1300–1399 có `gid` ≠ 199/202/219 đi tới màn đang mở (`MGNC:898-902`); màn này không kiểm `gid` của khung,
chỉ kiểm `gid` trên từng dòng `Js` (`HT:653`).

**1302 / 1307** (`HT:781-798`; `receiveData` `HT:618-636`):

| Ô | Bắt buộc | Nghĩa | Bằng chứng |
|---|---|---|---|
| `mgs` | chỉ ở khung lỗi | có mặt (kể cả `""`) ⇒ toast + `forceMachineStop()` ⇒ khung thành công **không** được có `mgs` | `HT:782-786` |
| `sbs` | **có**, 15 mã 0–10 | `i.map(…)` (thiếu ⇒ ném lỗi trước `stop`, cuộn quay mãi); đếm mã 10 ⇒ `bonusCount` | `HT:620-624, 635` |
| `wls: [{lid, iJ, crd}]` | **có, mảng, kể cả rỗng** | `iJ == 1` ⇒ nổ hũ; `crd` chỉ được cộng khi lượt có vòng thưởng; `lid` để vẽ dòng | `HT:625-627, 368-377, 524-528` |
| `mX` | có | `moneyExchange`: tiền cả lượt — hiện ở kết quả, màn nổ hũ, sau vòng thưởng; ngưỡng thắng lớn | `HT:625, 533, 544-560, 302` |
| `aid` | có, `1` | `_aid` | `HT:620` |
| `fss` | có, **số** | lượt miễn phí còn lại ở mức của lượt, tính sau lượt (12.6) | `HT:627-634` |
| `hMG`, `MG` | khi có vòng thưởng | `miniGameDict = hMG ? MG : null` (`MG` đọc khi truthy) | `HT:793-796, 627` |
| `lsp: {ex2, m, gs}` | khi lượt thắng được X2 | `checkX2Game2(lsp)` không có cờ thứ hai ⇒ chỉ đặt `wonX2 = ex2`, `tienDaThang = m`, `tienX2 = ⌊1,98 × m⌋`; **`gs` bị bỏ qua ở 1302** | `HT:798, 762-773` |
| `sid` | — | đọc rồi bỏ (`receiveData` không dùng tham số `o`) | `HT:791, 618` |

🔴 **Không có ô nào riêng cho lượt miễn phí**: không cờ "đang miễn phí", không vị trí Wild dính, không hệ số ×2, không tổng chuỗi — 1302 chỉ đọc các ô trên
(`HT:787-798`).

**1300** (`HT:802-842`) — thứ tự: `ls` → `Js` → `as`/`asb`… → vòng `fss` → `updateJackpot(Js, true)` → `lss` + `taxes` → `isSubcribed`:

| Ô | Bắt buộc | Nghĩa | Bằng chứng |
|---|---|---|---|
| `ls: [{lid, poss}]` | **có, mảng 25** | `lineArr = ls.map(lid)`, `LINE = ls.map(poss)` theo **vị trí** trong mảng | `HT:803-804, 737-744` |
| `Js: [{gid, J, aid, b}]` | **có, mảng** | chỉ giữ dòng `gid == 217` | `HT:805, 827, 653` |
| `fss: [{aid, b, fs, ls}]` | **có, mảng, kể cả rỗng** | chỉ dòng `aid == 1`; `ls` của dòng phải là mảng (lặp không kiểm); chỉ áp khi `b == bet` và `fs > 0`: đặt số đếm, hiện ô đếm, `setLines2(ls)` — **không** đổi nền / bộ ký hiệu miễn phí | `HT:808-826` |
| `as`, `asb`, `asaid`, `asls` | — | đọc rồi bỏ ⇒ không gửi | `HT:806-807` |
| `lss: [{ex2, m, gs}]` | không | X2 dở: `gs` truthy ⇒ mở màn X2 ngay với `m`; ngược lại bật nút X2 theo `ex2` và hiện `m` ở ô kết quả | `HT:829-831, 755-773` |
| `taxes: [{aid, tax}]` | **có khi có `lss`** | dòng `aid == 1` ⇒ `bigCityX2View.tax` (mặc định 0,02, `HT/BigCityX2View.ts:65`); lặp không kiểm | `HT:832-840` |

`fss` không phải mảng ⇒ ném lỗi ở `g.length` (`HT:808`): hũ không được đặt.

**1304** (`HT:799-801`): `Js`; chỉ cập nhật dòng 1300 đã tạo, khớp `aid` và `b` (`HT:659-662`). **1306** (`HT:802` → `HT/BigCityX2View.ts:113-130`): `{iid, crd}`
hoặc `{mgs}` (12.8). **310** (`HT:843-850`; `REFRESH_MONEY = 310`, `Define:1172`): `As.gold` → `lblCoin`; client tự xin 310 sau mỗi lượt (`HT:407`), sau vòng
thưởng (`HT:301`), sau X2 (`HT:432`), khi vào phòng (`HT:505`).

**Mất trả lời**: 1302/1307 ⇒ cuộn quay mãi (không có đồng hồ), nút quay khoá (`HT:584`), chọn dòng / về sảnh báo "Đang Quay" (`HT:343, 346, 361`); chỉ đăng
nhập lại minigame gỡ được (`HT:517-520` → `forceMachineStop` `HT:271-274` → `stop([])` `HT:610-616`) ⇒ 🔴 luôn trả lời. 1306 không trả lời ⇒ 4 lá đã khoá
(`HT/BigCityX2View.ts:101-103`) và màn X2 không đóng được (12.8 mục 6).

### 12.2 Lưới và ký hiệu (+ bộ miễn phí)

**Lưới.** 5 cuộn × 3 hàng, `sbs[hàng × 5 + cuộn]`: cuộn `i` nhận `[sbs[i], sbs[i+5], sbs[i+10]]` (`HT/BigCity_SlotMachineCmp.ts:72-81`), gán theo thứ tự con
`item-001`, `item-002`, `item-003` của panel (`HT/BigCity_SlotMachineColumn.ts:103-110`), có `y` = 77,5 / 232,5 / 387,5 (`PF:4795, 4831, 4867`, cuộn 1) ⇒
**hàng 0 là hàng dưới**. Năm cột `x` = −360 / −180 / 0 / 180 / 360 (`PF:1552, 1642, 1687, 1726, 1771`). Ba điểm vẽ dòng mỗi cuộn (`lineNode`,
`HT/BigCity_SlotMachineColumn.ts:58-62`) cùng `y` theo thứ tự (`PF:12467, 9518, 9549`) ⇒ `poss` 0 = hàng dưới.

**Mã 0–10** (`HT/BigCity_SlotMachineItemView.ts:22-47`; mảng ảnh `loaded_item_normal` 33 = bộ 1, 2, 3 × mã 0..10, `loaded_item_free_normal` 11; `PF:31418, 31620`):

| Mã | Bộ 1 — phòng 1.000 (`haitac_symbol_1_*`) | Bộ 2 — 10.000 (`_2_*`) | Bộ 3 — 100.000 và chơi thử (`_3_*`) | Bộ miễn phí (`haitac_symbol_free_*`) |
|---|---|---|---|---|
| 0 | Wild — thuyền trưởng, chữ WILD | như bộ 1 | như bộ 1 | như bộ 1 (cùng ảnh) |
| 1 | Jackpot — rương vàng, chữ JACKPOT | như bộ 1 | như bộ 1 | **tù và** (hàng đầu bảng trả miễn phí, 12.3) — một ảnh chung cho mã 1, 9, 10 |
| 2 | A | sách | người hải tặc | hồng ngọc |
| 3 | K | móc câu | người phụ nữ | nhẫn ngọc tím |
| 4 | Q | bản đồ | đại bác | sách bìa đầu lâu |
| 5 | J | ống nhòm | ống nhòm (khác) | ngọc lục bảo |
| 6 | 10 | mũ + khăn | mỏ neo | đồng xu đầu lâu |
| 7 | 9 | dây chuyền | kiếm | túi tiền |
| 8 | 8 | "fe…" (chưa rõ) | đầu lâu | kiếm cong trên cuộn giấy |
| 9 | Free | như bộ 1 | như bộ 1 | tù và |
| 10 | Bonus | như bộ 1 | như bộ 1 | tù và |

Nguồn: bộ 1 mã 0, 1, 2 và **cả** bộ miễn phí đã xem tận mắt (`SYM/haitac_symbol_1_0`, `_1_1`, `_1_2`, `SYM/haitac_symbol_free_0` … `_10`); bộ 1 còn lại khớp §12 cũ
và tên attachment spine (`1k…`, `1q…`, `1j…`, `1ten…`, `1ni…`, `1ei…`, `FREE-*`, `bn*`/`BonusBG`); bộ 2, 3 **chỉ theo tên attachment** trong
`slot_haitac/data/res/fx/haitac_symbols/haitac_symbol_<bộ>_<mã>.json` (`book`, `hook`, `map`, `scope`, `cap`/`scarf`, `necklace`, `fe*`; `man`, `wo`,
`ca`/`bullet`, `lsc`/`scope light`, `anchor`/`rope`, `sw`, `sk`) — chưa xem ảnh, chỉ là hình. Đo điểm ảnh (nhân alpha): mã 0, 1, 9, 10 **giống hệt** ở ba bộ;
`free_0` giống Wild thường; `free_1`, `free_9`, `free_10` giống hệt nhau.

**Bộ nào khi nào** (client tự quyết, không ô server nào):
- **Bộ thường theo phòng**: `getResourceNormalName` = `"haitac_symbol_" + min(getBetIndex() + 1, 3) + "_" + code` (`HT/BigCity_SlotMachineItemView.ts:29-33`;
  ảnh mờ `:35-39`); `getBetIndex()` = chỉ số phòng 0..3 (`HT:464-466, 469`) ⇒ 1.000 → bộ 1, 10.000 → bộ 2, 100.000 và chơi thử → bộ 3. Hoạt hình ô thắng
  `loaded_anim_item[11 × min(betIndex, 2) + code]` (`:144-147`); mảng 33 (`PF:31690`): vị trí của mã 0 luôn `expanding_wild_0.json`, mã 1, 9, 10 luôn
  `haitac_symbol_1_<mã>.json`, mã 2–8 theo bộ ⇒ **chỉ mã 2–8 đổi hình theo phòng**. Bộ 2, 3 là **cùng mã, khác hình** — trang trí từng phòng; ba trang luật
  `BT_1_1`, `_1_2`, `_1_3` in cùng số (12.3).
- **Bộ miễn phí** khi `IsFreeSpin()` = **ảnh nền đang là `sprFrame_backgrounds[4]`** (`HT:255-257`; `[4]` = `haitac_minigame/haitac_bg_free.png`, `PF:31855`):
  `bright`/`blur`/`gray` lấy `haitac_symbol_free_<code>` (`HT/BigCity_SlotMachineItemView.ts:41-47, 88-135`). **Cùng mã 0–10, khác hình** (trả lời câu mở
  "bộ ký hiệu miễn phí ↔ mã" của §15). Nền đổi sang `[4]` khi một lượt trúng lượt miễn phí dừng (`HT:393-401`), đổi về khi chuỗi hết (`finishFreeSpins`,
  `HT:365, 638-644`) hoặc khi vào phòng (`HT:476`) — 12.6.
- Ở chế độ miễn phí: không hoạt hình ô thắng (`playFx` thoát khi `IsFreeSpin()`, `:139`; nhánh dùng `loaded_free_anim_item` ở `:140-142` là mã chết), không
  hoạt hình Wild (`playWildFx`, `:164`), **không lớp phủ cột** (`HT/BigCity_SlotMachineColumn.ts:217`). `loaded_free_anim_item` chỉ có
  `haitac_sticky_wild.json` (`PF:31791`).
- Ô ngẫu nhiên lúc vào phòng: mã 1–10 (`getRandomInt(1, 11)` nửa mở, `:80`; `base/_restored_scripts/r003/GameUtils.ts:21-25`) — không bao giờ Wild.
- Mã ngoài 0–10: không có ảnh (lọc theo tên ra rỗng ⇒ ô trống) và hoạt hình lấy nhầm mã của bộ sau.
- Ảnh chọn bằng `name.indexOf(tên) >= 0` rồi lấy phần tử **đầu** (`:91-98, 110-117, 125-132`); mảng xếp mã tăng dần nên `…_1` gặp `…_1` trước `…_10` — đúng,
  nhưng phụ thuộc thứ tự mảng trong prefab.

**Wild và lớp phủ cột** (client làm gì):
- `isWild()` = `code == 0` (`HT/BigCity_SlotMachineItemView.ts:171-173`). Khi máy dừng, `showWild` chạy trên **cả 5 cột** (`HT:367`;
  `HT/BigCity_SlotMachineCmp.ts:109-113`): cột nào có **bất kỳ** ô mã 0 thì bật `wild_item` của cột với hoạt hình `expanding_wild_0` ("appear" rồi "symbolFx")
  và **ẩn cả ba panel của cột** (`HT/BigCity_SlotMachineColumn.ts:210-220`; `HT/BigCity_SlotMachineItemView.ts:162-165`). Nút phủ nằm ở ô giữa
  (`main/wild/slotmachine/column-00n/panel-001/item-002`, `PF:5119` cột 1); khung hoạt hình cao 481 px (`slot_haitac/data/res/fx/haitac_expanding_wild/expanding_wild_0.json`)
  ⇒ trùm cả cột (3 × 155).
- Client **không** đổi mã ô dưới lớp phủ, **không** giới hạn ở cột 2-3-4 (chỉ ảnh luật nói), **không** tính tiền (`wls` quyết), và **có** vẽ ở siêu tốc
  (`HT:365-367` không kiểm `isFast` — khác Avenger §13.2). Tiếng `expanding_wild_sfx` khi có Wild, kể cả lúc miễn phí (`HT:367`).
- **Lượt miễn phí: không phủ** (`IsFreeSpin() ||`, `HT/BigCity_SlotMachineColumn.ts:217`): ô Wild hiện đơn lẻ bằng ảnh `haitac_symbol_free_0`. Ngoại lệ: lượt
  **cuối** chuỗi — `finishFreeSpins` đổi nền về thường **trước** `showWild` (`HT:365-367`) ⇒ lượt đó có lớp phủ.
- Chi tiết lịch sử: ô Wild nào cũng bật lớp Wild của cột `n % 5` (`HT/BigCityBetHistoryDetail.ts:59-66`), kể cả lượt miễn phí.
- Hệ quả: `getBonusCount()` đếm mã 10 trong `sbs` **thô** (`HT:620-624`), kể cả ô bị lớp phủ che ⇒ server nên ghi lưới **đã phủ** vào `sbs` (như AV2) để số
  Bonus client đếm = số server đếm (12.7 mục 5).

**Wild dính** — client **không có**:
- Mỗi cột có 3 nút `sticky_wild_items` (15 nút `main/sticky_wild/panel-00n/item-00{1,2,3}`, `PF:5335, 5983, 6019` cột 1; thuộc tính `PF:22600`), skeleton
  `haitac_sticky_wild.json` cỡ một ô (170 × 157), nút hoạt hình `_active: false` (`PF:13050`).
- `playStickyWildFx` (`HT/BigCity_SlotMachineItemView.ts:154-156`) **không ai gọi** (grep cả bundle TS và `JS`: chỉ có định nghĩa; prefab không có sự kiện nào
  gọi). Nó còn chơi hoạt hình `"animation"` mà `haitac_sticky_wild.json` không có (chỉ `idle`, `symbolFx`).
- Chỉ có **ẩn**: `hideStickyWild` khi vào phòng (`HT:472`) và khi chuỗi miễn phí hết (`HT:642`) → `hideAllStickyWild` → `hideStickyWildFx`
  (`HT/BigCity_SlotMachineCmp.ts:127-131`; `HT/BigCity_SlotMachineColumn.ts:232-236`; `HT/BigCity_SlotMachineItemView.ts:158-160`).
- Không ô nào của 1300/1302 mang vị trí dính; client không nhớ `sbs` lượt trước (`symbols` thay mới mỗi lượt, `HT:620`).
- ⇒ 🔴 **Nguồn duy nhất của Wild dính là `sbs` của server**: mỗi lượt miễn phí sau phải tự ghi mã 0 vào các ô dính. Người chơi thấy chúng như ô Wild thường
  của bộ miễn phí (không hoạt hình, không phủ).

### 12.3 Bảng trả

Đọc trên ảnh (phiên làn, 2026-11-07), × **mức cược một dòng**. Ảnh in "Số lượng biểu tượng được tính liên tiếp nhau từ trái qua phải 25 dòng" (`BT_1_1`).

**Lượt thường** (`BT_1_1`; `BT_1_2`, `BT_1_3` in cùng số, chỉ đổi hình mã 2–8 theo bộ 2, 3):

| Mã | Ký hiệu (bộ 1) | 2 | 3 | 4 | 5 |
|---|---|---|---|---|---|
| 1 | Jackpot | 5 | 50 | 200 | **Nổ hũ** |
| 2 | A | 2 | 15 | 100 | 200 |
| 3 | K | 2 | 10 | 55 | 150 |
| 4 | Q | 2 | 10 | 40 | 100 |
| 5 | J | — | 5 | 30 | 70 |
| 6 | 10 | — | 5 | 20 | 55 |
| 7 | 9 | — | 3 | 15 | 40 |
| 8 | 8 | — | 2 | 10 | 30 |

- Wild (mã 0) không có hàng trả: "Có thể thay cho tất cả các biểu tượng khác trừ Jackpot, Bonus và Free · Chỉ xuất hiện ở cột 2-3-4 · Xuất hiện ở cột nào thì
  cột đó biến thành WILD" (`BT_2`). Wild không bao giờ ở cuộn 1 nên không tự trả.
- Bonus (mã 10): ít nhất 3 trên màn hình (`BT_2`, 12.7). Free (mã 9): 4 / 5 trên màn hình (`BT_3`, 12.6).

**Lượt miễn phí** (`BT_3`, "BẢNG THƯỞNG FREE SPIN"; tám hình khớp `SYM/haitac_symbol_free_1` … `_8` theo đúng thứ tự in, 12.2):

| Mã | Ký hiệu bộ miễn phí | 3 | 4 | 5 |
|---|---|---|---|---|
| 1 | tù và | 300 | 500 | 5000 |
| 2 | hồng ngọc | 200 | 250 | 300 |
| 3 | nhẫn ngọc tím | 100 | 200 | 250 |
| 4 | sách bìa đầu lâu | 85 | 125 | 175 |
| 5 | ngọc lục bảo | 80 | 100 | 150 |
| 6 | đồng xu đầu lâu | 50 | 80 | 100 |
| 7 | túi tiền | 25 | 35 | 45 |
| 8 | kiếm cong trên cuộn giấy | 20 | 30 | 40 |

- Không có giá cho 2 ký hiệu, không có hàng Jackpot, Free, Bonus: bộ miễn phí chỉ có Wild và tám ký hiệu trả (ảnh mã 9, 10 chỉ là bản chép ảnh tù và).
- Mầm hũ (`BT_4`): 5.000.000 / 50.000.000 / 500.000.000 ở mức 1.000 / 10.000 / 100.000 = 5.000 × mức (12.9).

Client không quyết gì về tiền dòng: nó vẽ mọi dòng có trong `wls` (`HT:524-528`) và hiện `mX`. Màn luật (`BigCityInfoView`) có 5 trang
`haitac_bangthuong_1_1`, `_2`, `_3`, `_4`, `_5` (`PF:29806`; lật trang `HT/BigCityInfoView.ts:44-72`). Bundle còn `haitac_bangthuong_1_2.png`, `_1_3.png` nhưng
**không nút nào tham chiếu** (so uuid với prefab và cảnh alone: 0 lần) ⇒ người chơi không bao giờ thấy; hai trang đó in **cùng số** với `_1_1`, chỉ khác hình bộ 2, 3 ⇒ một bảng trả cho cả ba
phòng.

### 12.4 25 dòng (ảnh nút chọn dòng `CD/1` … `CD/25`, đọc bằng điểm ảnh), `poss` cuộn 1→5, hàng 0 = dưới

Client vẽ dòng **chỉ** từ `ls` của 1300 (`HT:741-743`); bảng `LINE` tĩnh 20 dòng × 3 cuộn (`HT/BigCity_SlotMachineCmp.ts:210`) là bản chép Mini Slot, bị ghi
đè. `drawLine(lid)` (`:170-185`) tra `LINE[lid]` và nút số `line_nodes[lid]` **theo vị trí** ⇒ `ls` phải xếp `lid` 0..24, mỗi `poss` đúng 5 số 0..2; `lid` 0–12 nối
từ nút trái, 13–24 tới nút phải (`n < 13`, `:175-181`). Bấm nút số dòng thì vẽ dòng đó 1 s (`:35-49`).

Hình 25 dòng có **trong prefab**: bảng chọn dòng có 25 toggle `toggle_1..25` (`PF:3490 … 4354`; `HT/BigCityLineSelectionView.ts:23-24`), mỗi toggle mang ảnh
`haitac_btn1_line_<n>.png` (chưa chọn) và `haitac_btn2_line_<n>.png` (dấu chọn): lưới 5×3 thu nhỏ, đường đi qua ô nào thì ô đó bị che, **số dòng in ở góc**.
Cách đọc: dựng 15 ô từ hợp mọi ô trắng của 25 ảnh; ở mỗi cuộn lấy ô có tỉ lệ điểm trắng thấp nhất — ô bị đường qua có 0 % trắng (riêng cuộn 3 của dòng 24, 25:
28–39 %), mọi ô khác ≥ 66 %. Hai bộ ảnh `btn1`, `btn2` cho **cùng** 25 hình, 25 hình khác nhau từng đôi; đã xem tận mắt `CD/1, 2, 4, 8, 10`. `lid` = số dòng − 1
= chỉ số toggle (`getSelectedLines`, `:79-85`); **0 = hàng dưới**, với giả định trên ảnh = hàng trên màn hình (như Thủy Cung §11.4).

| lid | poss | lid | poss | lid | poss | lid | poss | lid | poss |
|---|---|---|---|---|---|---|---|---|---|
| 0 | 1 1 1 1 1 | 5 | 1 2 2 2 1 | 10 | 1 2 1 0 1 | 15 | 1 1 2 1 1 | 20 | 0 2 2 2 0 |
| 1 | 2 2 2 2 2 | 6 | 1 0 0 0 1 | 11 | 2 1 1 1 2 | 16 | 1 1 0 1 1 | 21 | 1 2 0 2 1 |
| 2 | 0 0 0 0 0 | 7 | 2 2 1 0 0 | 12 | 0 1 1 1 0 | 17 | 2 2 0 2 2 | 22 | 1 0 2 0 1 |
| 3 | 0 1 2 1 0 | 8 | 0 0 1 2 2 | 13 | 2 1 2 1 2 | 18 | 0 0 2 0 0 | 23 | 2 0 2 0 2 |
| 4 | 2 1 0 1 2 | 9 | 1 0 1 2 1 | 14 | 0 1 0 1 0 | 19 | 2 0 0 0 2 | 24 | 0 2 0 2 0 |

- 🔴 Dòng 1 là **hàng giữa** (không phải hàng trên như §12 cũ). Bảng trùng bảng Thần Tài bản Sunwin (`BE/Games.Slots/ThanTai/Classic/ThanTaiClassicMachine.cs:63-70`, §10.3) **trừ hai
  cặp đổi chỗ**: `lid` 3↔4 (Hải Tặc `lid` 3 = 0 1 2 1 0, Thần Tài 2 1 0 1 2) và `lid` 9↔10 (Hải Tặc `lid` 9 = 1 0 1 2 1, Thần Tài 1 2 1 0 1). Cặp 10/11 là
  một trong bốn cặp §10.3 phải đoán cho Thần Tài; ảnh nút Hải Tặc ghi số từng dòng nên không phải đoán.
- 🔴 **Ảnh luật đánh số khác ở hai cặp** (phiên làn đọc ảnh phóng to 2026-11-07; ảnh nút 1, 2, 22, 23 xem tận mắt): ô đầu của `BT_1_1` in dòng **1 hàng
  trên**, dòng 2 hàng giữa, dòng 3 hàng dưới (`lid` 0 = 2 2 2 2 2, `lid` 1 = 1 1 1 1 1); ô thứ 11 in dòng 22 = 1 0 2 0 1 (chữ W), dòng 23 = 1 2 0 2 1 (chữ M)
  — ngược ảnh nút ở cả hai cặp. 21 dòng còn lại khớp từng hình, và điều đó xác nhận hướng dọc của ảnh nút (trên ảnh = hàng trên): lật ngược thì dòng 4/5, 8/9,
  12/13, 14/15, 18/19, 24/25 lệch ảnh luật. Hai nguồn cho **cùng tập 25 hình**, chỉ khác số của hai cặp: chơi đủ 25 dòng (mặc định) thì tiền như nhau; chỉ
  khác khi người chơi chọn một dòng của cặp mà không chọn dòng kia, và ở nút số sáng bên cạnh cuộn. Chọn nguồn: `THIET-KE-SLOT-LON.md` HT2.
- Nút số dòng hai bên là hai `Layout` dọc (`PF:669, 735`; thành phần `PF:32184, 32227`), thứ tự trên → dưới: trái 5, 9, 11, 10, 4, 12, 1, 3, 6, 7, 2, 8, 13;
  phải 17, 25, 19, 16, 14, 21, 23, 18, 20, 22, 15, 24 — không theo hàng xuất phát của dòng nào (đã thử cả hai chiều) ⇒ không dùng để kiểm hình; đường vẽ nối nút
  với ô cuộn 1 (trái) hoặc ô cuộn 5 với nút (phải), có đoạn chéo — chỉ là hình.
- **Người chơi chọn dòng**: `btn_line` (`PF:14729`) mở bảng chọn (`HT:342-344`) — cấm khi chơi thử ("Không hỗ trợ ở chế độ chơi thử"), khi tự quay hoặc đang
  quay ("Đang Quay"); **không** cấm khi còn lượt miễn phí. Bảng: 25 toggle, mặc định bật cả (Cocos `isChecked` mặc định `true`, prefab không ghi), nút chẵn
  (`index % 2 != 0` = dòng số chẵn), lẻ, tất cả, bỏ hết (`HT/BigCityLineSelectionView.ts:41-77`); mỗi lần đổi gọi ngay `updateLines` (thay `lineArr`).
  `setDefaultLines` (`:87-98`) không ai gọi ⇒ bảng **không** đồng bộ với `lineArr` (vd. sau `fss.ls` của 1300). 0 dòng ⇒ "Vui lòng chọn dòng", không gửi
  (`HT:573`). `lblLine` hiện số dòng (`HT:569`).

### 12.5 Mức cược, tổng cược, chơi thử, thắng lớn

- `bet_array = [1e3, 1e4, 1e5, 1e5]` (`HT:226`); phòng `btn_1000` / `btn_10000` / `btn_100000` / `btn_demo` = `btn_bets[0..3]` (`PF:31838`) → `showMain(i)`:
  `bet = bet_array[i]`, `isTrial = i == 3` (`HT:468-475`). Đổi phòng: `btn_choose_bet` / `btn_main_back` về sảnh game khi máy dừng (`HT:345-347, 360-362`).
- Chơi thử: 1307 với `b` = 100.000 (`HT:600-601`); nền `bigcity_bg_play_trial` (`PF:14648`; `HT:475`), bộ ký hiệu 3, nút X2 ẩn (`HT:481`), cấm tự quay
  (`HT:328`) và chọn dòng (`HT:343`). Nhãn hũ khi chơi thử = hũ thật mức 100.000 (khớp `b == bet`, `HT:698`).
- Tổng cược = `bet × lineArr.length` (`getTotalBet`, `HT:263-265`); `lblTongCuoc` (`PF:14841`), `lblCuoc`, `lblLine` cập nhật mỗi khung hình (`HT:566-570`),
  **kể cả khi quay miễn phí**.
- Thắng lớn: `!wonJackpot && mX ≥ 100 × bet` (`HT:560`) = 4 × tổng cược ở 25 dòng.
- Tiền client tự tính: vòng thưởng `b2 × getTotalBet()` (12.7); X2 `⌊1,98 × m⌋` (`HT:769`) và `⌊crd × (2 − tax)⌋` (`HT/BigCityX2View.ts:116-121`). Không gì khác.
- Giữ nút quay ~2 s (0,5 + 1,5) ⇒ tự quay (`HT:324-330`); thả khi đã có kết quả ⇒ dừng nhanh và tắt tự quay (`HT:331-338`); `btn_fast` siêu tốc (`HT:339-341`).

### 12.6 Quay miễn phí (+ Wild dính, ×2, bảng tổng)

**Ảnh luật** (`BT_3`): "Trên màn hình xuất hiện 4 Biểu tượng Free : 8 lượt quay · 5 Biểu tượng Free : 8 lượt quay và tổng kết quả được x2"; "Màn quay miễn
phí sử dụng bộ biểu tượng riêng"; "Trong lượt quay nếu xuất hiện Wild thì các lượt sau ô đó vẫn là Wild"; bảng trả miễn phí ở 12.3. Ảnh không nói gì về 3 Free.

**Đếm** (`receiveData`, `HT:627-634`):
- `wonFreeSpins = fss − currentFreeSpin` (âm ⇒ 0). > 0 ⇒ `currentFreeSpin = fss`, `isFinishedFreeSpin = false`. Ngược lại, nếu `currentFreeSpin > 0` ⇒ trừ 1,
  hiện/ẩn ô đếm theo số còn, `isFinishedFreeSpin` = (còn 0). ⇒ `fss` = lượt **còn lại ở đúng mức của lượt, tính sau lượt** (như họ §5). Client không biết số
  lượt một lần trúng: nó hiện đúng `fss`.
- Trúng thêm khi còn `c` lượt: server trả `c − 1 + w` (`BE/Platform.Infrastructure/Games/Slots/SlotSpinStore.cs:321`) ⇒ `wonFreeSpins = w − 1` ⇒ client đếm đúng
  khi `w ≥ 2`; `w = 1` thì client trừ 1 dù server còn (như Thủy Cung §14.5).

**Bắt đầu** (`onMachineStopped`, `HT:393-403`), khi `wonFreeSpins > 0` **và lượt không có vòng thưởng** (nhánh vòng thưởng `return` trước, `HT:367-381`):
hoạt hình FREE 1 s (0,25 s siêu tốc; `HT:394`; `HT/BigCity_EffectCmp.ts:71-81`), hiện ô đếm `lbl_freespinCount` + `bg_free_spin` (`PF:19253, 14623`), đổi ba ảnh
nền sang `[4]` (`haitac_bg_free`, `haitac_bg_slots_free`, `haitac_bg_slots_fg_free`; `PF:31855`), nhạc nền miễn phí (`HT:448`). **Không** gọi `showResult`: tiền
dòng, thắng lớn, màn nổ hũ của chính lượt trúng không hiện (`HT:393-406`). Từ lượt sau, ô quay bằng bộ ký hiệu miễn phí (12.2).

**Kết thúc**: lượt làm `currentFreeSpin` về 0 để `isFinishedFreeSpin = true` ⇒ khi máy dừng `finishFreeSpins()` (`HT:365, 638-644`): ba ảnh nền về của phòng,
`hideStickyWild()`, nhạc thường. **Không có màn tổng kết.** (Mọi lượt thường cũng chạy `finishFreeSpins` vì `isFinishedFreeSpin` đặt `true` ở mỗi 1302,
`HT:627` — vô hại.) Vào phòng (`showMain`) đặt lại số đếm 0, ẩn ô đếm, nền theo phòng (`HT:476-478, 499-501`).

1300 `fss` khớp mức (`HT:817-824`) đặt số đếm và dòng nhưng **không** đổi nền ⇒ chuỗi đó hiện bằng bộ thường (có lớp phủ cột) cho tới khi trúng thêm. Thường
không khớp vì 1300 tới khi `bet` còn 0 (`HT:225, 444`) ⇒ lượt đầu ở mức đó hiện FREE như vừa trúng (như họ §14.3).

**Wild dính**: client không hiện, không nhớ (12.2) ⇒ server ghi vào `sbs` của từng lượt.

**×2 cho 5 Free**: client không đọc ô nào nói ×2 (12.1), không tự nhân gì, không có chỗ hiện ×2. Ô tiền của lượt (`lbl_result_amount`) đếm tới `mX` của từng
lượt (`HT:544-557`). ⇒ ×2 chỉ có thể hiện qua `mX` (và `crd`) của từng lượt; một khoản ×2 trả **cuối chuỗi** không có màn nào để hiện (chỉ có thể cộng vào `mX`
của lượt cuối; khi đó `Σ crd ≠ mX` — client không kiểm).

**Bảng tổng**: `BigCitySummaryView` chỉ được mở bởi vòng thưởng (`HT/BigCityBonusView.ts:262-280`) và X2 (`HT/BigCityX2View.ts:201`) — đúng hai lời gọi `setText`
trong bundle và `JS`. Chữ mẫu trong prefab "Chúc mừng bạn đã thắng / từ lượt quay miễn phí. / 3,750,000 x 3 = 11,250,000" (`PF:26461, 26477, 20419`) là chữ
thừa của game gốc, **không bao giờ hiện** cho chuỗi miễn phí. Client không cộng dồn tiền miễn phí (khác Thủy Cung §11.6).

**Khoá khi miễn phí**: **không** khoá chọn dòng (`HT:342-344`) hay đổi phòng (`HT:345-347`). Tổng cược hiện `bet × lineArr.length` (`HT:567`) — dòng client đang
chọn, không phải dòng server chơi (`BE/Platform.Infrastructure/Games/Slots/SlotSpinStore.cs:254`).

### 12.7 Vòng thưởng "Tìm Báu Vật" (`HT/BigCityBonusView.ts`, `HT/BigCityBonusItemView.ts`)

**Ảnh luật** (`BT_2`): "Có ít nhất 3 biểu tượng Bonus trên màn hình sẽ vào màn chơi Bonus · Có 12 đồ vật chứa Gold hoặc đầu lâu trong màn Bonus · Người
chơi chọn đúng biểu tượng sẽ nhận được Gold và chọn tiếp · Khi gặp đầu lâu thì màn chơi kết thúc và lựa chọn cửa nhân giải thưởng · 3 / 4 / 5 Biểu tượng
Bonus : 3 cửa lựa chọn nhân 1-2-3 / 2-3-4 / 3-4-5 lần".

Luồng client:

1. Máy dừng, có `miniGameDict` ⇒ có dòng thắng thì vẽ dòng, hiện **Σ `crd`** ở ô kết quả, 1 s sau mở vòng; không có thì mở ngay (`HT:367-381`). Rồi `return`:
   lượt này không FREE, không thắng lớn, không màn nổ hũ, không xin 310 lúc dừng.
2. `show(MG, n)` (`:145-200`), `n` = 2 nếu siêu tốc, ngược lại 1 (`HT:379-380`): `multiRate = MG.rate` (`:155`); với từng `MG.items[i]` tra `MG.stg` theo `id`
   lấy `b2` **nguyên trạng** (không `toFixed`; không thấy ⇒ 0) (`:156-170`); `totalMiniGameWonMoney = MG.m` (`:171`); tráo hình 12 ô (`:174, 291-306`); dòng chữ
   `formatNumber(Σ b2 × getTotalBet()) + " x " + rate + " = " + formatNumber(m)` — Σ trên **mọi** vật của `items` (`:175-178`) — ghi vào nhãn `amount` = `lbl_3`
   của bảng tổng (`PF:20386`; chữ mẫu `PF:20419`). Hoạt hình mở màn `haitac_bonus` xong mới hiện 12 ô, ẩn màn chính, đếm ngược bắt đầu sau 3 s (`:190-195`).
3. **12 ô** `item-000 … item-011`, hai hàng 6 (`PF:2929 … 3292`; mảng `PF:26402`). Bấm một ô (`:97-102, 202-223`) ⇒ mở **vật kế tiếp** của `items` (theo thứ tự;
   bấm ô nào cũng vậy): ô hiện `"+" + formatMoneyNumber(b2 × getTotalBet())` (`HT/BigCityBonusItemView.ts:52-64`; K/M/B, 2 số lẻ:
   `base/_restored_scripts/r003/StringUtils.ts:55-60`); `b2 = 0` ⇒ đầu lâu (`:65-76`). Ô tổng tạm `lbl_totalWin` = Σ các vật đã mở × tổng cược (`:206-210`).
   **Không** nhân `rate` ở từng ô.
4. **Hết pha nhặt**: sau khi mở vật thứ k, nếu vật **k + 1** có `b2 × tổng cược = 0` ⇒ tắt đếm ngược, 3,5 s sau (2 s siêu tốc) sang ba cửa (`:212-221`) —
   người chơi **không** phải bấm đầu lâu. Bấm thêm trong 3,5 s đó thì thấy đầu lâu (vật cuối: nhánh `openedCount == length − 1` mở `open(0)`, `:204`; vật ở giữa:
   nhánh thường, hiện đầu lâu rồi lại đếm ngược). Vật cuối của `items` luôn hiện là đầu lâu khi được mở, dù `b2` của nó là gì (`:204`). Không có vật 0 nào ⇒
   không bao giờ sang cửa: hết đếm ngược ⇒ bảng tổng.
5. **Ba cửa** (`:225-244`; nút `PF:20220, 20239, 20258`), đếm ngược lại sau 4 s. Bấm một cửa (`:112-143`): bộ ba theo `getBonusCount()` = số mã 10 trong `sbs`
   của lượt (`HT:259-261, 620-624`): 3 ⇒ {1,2,3}, 4 ⇒ {2,3,4}, còn lại (≥ 5, **và cả < 3**) ⇒ {3,4,5} (`:119-120`). Cửa được chọn hiện `"x" + rate`; bỏ `rate`
   khỏi bộ (lần gặp đầu), 2 s sau (1 s siêu tốc) hai cửa kia hiện hai giá trị còn lại theo thứ tự (`"x<k>_hidden"`), 2 s sau nữa bảng tổng. Cả ba cửa khoá sau
   lần bấm đầu (`:125-127`). Hoạt hình cửa chỉ có `x1` … `x5` (`slot_haitac/data/res/fx/haitac_bonus_game/haitac_outdoor_btn.json`) ⇒ `rate` phải 1..5; `rate`
   không thuộc bộ ⇒ hai cửa kia hiện hai số đầu của bộ.
6. **Bảng tổng** (`:262-280`): `setText("chúc mừng bạn đã trúng", "từ bonus game Tìm Báu Vật.")` (không đổi `lbl_3` ⇒ vẫn là dòng "Σ x rate = m" của bước 2),
   hiện 4 s rồi tự đóng ⇒ `finishedBonus` (`HT:293-303`): vẽ lại dòng, xin 310, ô kết quả hiện `mX`.
7. **Đếm ngược**: 10 s, 3 s ở siêu tốc (`:150`); đếm `timeCountDown + 1` nhịp 1 s rồi `showTotalWinAfter(0)` (`:246-260`) — **kết thúc vòng, không tự mở**. Đặt
   lại 1,5 s sau mỗi vật vàng (`:212`), 4 s khi vào pha cửa (`:243`). Hết giờ ở pha nhặt ⇒ không có pha cửa; hết giờ ở pha cửa ⇒ cửa không lật.

Server phải gửi gì để màn khớp tiền:
- Dòng chữ tổng in `m` của server cạnh `Σ b2 × tổng cược` "x" `rate` client tự tính ⇒ **`m = rate × tổng cược × Σ b2(mọi vật)`**, tổng cược = mức × số dòng
  client đang chọn (`getTotalBet`); `b2` nguyên ≥ 1 cho vật vàng, `b2 = 0` cho đầu lâu; mọi `items[i]` có trong `stg`.
- Thứ tự `items` = [vàng × k, k ≥ 1] + [đầu lâu], đầu lâu **cuối**, đúng một: vật 0 ở giữa cắt pha nhặt sớm (các vật sau không bao giờ hiện nhưng vẫn vào Σ của
  dòng chữ); thiếu đầu lâu thì không có pha cửa. Đúng khuôn `PickBonus` (đèn cuối) của Thần Tài.
- `k + 1 ≤ 12` để hợp 12 ô. Client không cấm hơn: ô đã mở **không bị khoá** (`HT/BigCityBonusItemView.ts:52-77`; Thần Tài khoá, `TT/ASBonusItemView.ts:68`) nên
  bấm lại ô cũ mở vật kế tiếp lên chính ô đó.
- `rate` ∈ bộ ba ứng với số mã 10 **trong `sbs`** (đếm trên lưới đã phủ nếu server phủ cột), `rate` ∈ 1..5.
- `mX = Σ crd + m` (dòng nổ hũ có `crd` = tiền hũ). Ví nhận đủ `m` trong giao dịch lượt quay, người chơi mở bao nhiêu cũng vậy.

So với Thần Tài (`TT/ASBonusView.ts`): cùng công thức (`b2 × tổng cược`, `Σ … X rate = m`) và cùng ba bộ hệ số; khác: Hải Tặc không `toFixed` `b2` (Thần Tài có,
`TT/ASBonusView.ts:192`), chữ " x " thường (Thần Tài " X ", `:207`), pha nhặt hết khi **vật kế tiếp** = 0 (Thần Tài: người chơi bấm vật cuối là đèn,
`TT/ASBonusView.ts:232-256`), ô không khoá, 12 ô hiện sau hoạt hình mở màn, chữ bảng tổng khác ("từ bonus game Tìm Báu Vật." / "từ bonus game!", `:319`).

### 12.8 X2 "cướp tàu" (`HT/BigCityX2View.ts`)

**Ảnh luật** (`BT_5`): "Tìm đúng biểu tượng trong 4 ảnh sẽ được x2 số Gold thắng · Chọn đúng biểu tượng đầu lâu sẽ tính là thua · Phiên chơi kết thúc và mất
Gold đã thắng · Tối đa được chơi 3 lần x2 liên tiếp".

1. Lượt thắng gửi `lsp {ex2, m}` ⇒ `wonX2 = ex2`, `tienDaThang = m`, `tienX2 = ⌊1,98 × m⌋` (`HT:762-769`); nút X2 (`PF:2827`) bật khi máy dừng nếu không tự quay
   (`HT:365`). Mỗi lần quay tắt nút (`HT:582-583`); đổi phòng **không** tắt (`showMain` chỉ đọc `btn_x2.interactable`, `HT:503`) ⇒ bấm X2 ở phòng khác vẫn được
   cho tiền thắng của phòng cũ. Chơi thử: nút ẩn (`HT:481`).
2. Bấm nút ⇒ `open(0)` (`HT:357-359`; `:106-111`): `tienTongKet = 0`; trạng thái 1: hiện `tienDaThang`, `tienX2`, 4 lá đứng yên và bấm được, ẩn "Tiếp", tiêu đề
   `""` (chữ mẫu "Chọn tàu để cướp", `PF:31198`, không bao giờ hiện) (`:135-146`).
3. Bấm một lá ⇒ `{cmd:1306, gid, aid}` và **khoá cả 4 lá ngay** (`:92-104`) ⇒ một lần chọn chỉ một 1306 (khác Thần Tài, khoá khi có trả lời:
   `TT/ASX2View.ts:110-119, 167, 183`).
4. Trả lời (`:113-130`): `iid == 0` thắng ⇒ `tienTongKet = crd`, mục tiêu kế `⌊crd × (2 − tax)⌋`, trạng thái 2: "Chúc mừng bạn đã cướp được châu báu", hiện
   "Tiếp", lá chọn `action_win`, thêm một lá ngẫu nhiên `action_win2`, hai lá còn lại `action_lose2` (`:147-162, 204-209`); nhãn `lbl_win`/`lbl_x2` chỉ cập nhật
   khi bấm "Tiếp" (`:183-185`). `iid ≠ 0` thua ⇒ `tienTongKet = 0`, "Bạn đã thua cuộc", lá chọn `action_lose`, thêm một lá `action_lose2`, hai lá `action_win2`;
   tự đóng sau 2,5 s (`:163-180`). Không có `iid` ⇒ toast **chỉ khi `mgs` rỗng** (ngược, `:124-127`), rồi đóng.
   Cả hai kết cục đều vẽ 2 lá thắng + 2 lá đầu lâu (`haitac_x2_btn.json`: `action_win`, `action_win2`, `action_lose`, `action_lose2`) ⇒ 50 % là cách đọc tự
   nhiên. "Đầu lâu = thua" trong mã chỉ là `iid ≠ 0`; client không chọn lá nào thắng.
5. "Tiếp" (`btn_play`) ⇒ trạng thái 1 ⇒ chọn lại ⇒ 1306 (`:183-185`). "Dừng" (`btn_stop`, luôn hiện) ⇒ `{cmd:1309, gid, aid}`, đóng màn, rồi nếu `tienTongKet > 0`
   hiện bảng tổng "Chúc mừng bạn đã thắng / từ minigame cướp tàu / `formatNumber(tienTongKet)`" (`:192-202`) — cùng thành phần bảng tổng với vòng thưởng
   (`PF:20302`). **Không chờ trả lời** 1309 (`handleMessage` không xử lý 1309).
6. 🔴 **Không có nút đóng**: thành phần X2 không gắn `btn_close` và có `canClickOutSide: false` (`PF:31248-31250`; cơ chế ở
   `base/_restored_scripts/r001/CommonPopup.ts:83-90, 107-109`); dưới `x2_node` chỉ có `btn_play`, `btn_stop`, 4 lá và `black_screen`. Thoát màn chỉ bằng "Dừng"
   (gửi 1309), thua (tự đóng) hoặc trả lời không có `iid`. Khác Thần Tài (§7.5). Vẫn có X2 treo không 1309: rớt mạng, tải lại trang, trả lời lỗi; và lời mời X2
   không bấm thì lượt kế bỏ qua nó.
7. **Client không có trần**: không biến đếm nào trong `BigCityX2View.ts`; "Tiếp" hiện sau mọi lần thắng. "Tối đa 3 lần" là việc của server. Server tự trả ở trần
   thì client vẫn hiện "Tiếp": lần 1306 kế bị từ chối (`{mgs}`) ⇒ màn đóng, không toast (mục 4); bấm "Dừng" thì gửi 1309 và bảng tổng in `crd` cuối — đúng tiền.
8. `hide()` (`:187-190`) ⇒ `finishX2Game` (`HT:429-433`): xoá ô kết quả, tắt nút X2, xin 310.
9. 1300 `lss [{ex2, m, gs}]`: `gs` truthy ⇒ mở màn ngay, `tienTongKet = m` ("Dừng" ngay thì bảng tổng in `m`); `gs` falsy ⇒ bật nút theo `ex2`, ô kết quả hiện `m`
   (`HT:755-773`). `taxes` đặt `tax` (`HT:832-840`).

So với Thần Tài: cùng 1306/1309, cùng `iid`/`crd`, cùng `randomResults`, cùng lỗi `mgs` ngược; khác ở mục 3 (khoá lá), mục 6 (không nút đóng), tiêu đề, chữ
bảng tổng ("từ minigame cướp tàu" / "từ minigame X2", `TT/ASX2View.ts:222`); không có màn hướng dẫn X2 (ảnh `haitac_x2_huongdan*.png` có trong bundle, prefab
không dùng).

### 12.9 Nổ hũ

- **Phát hiện**: có dòng `wls` với `iJ == 1` (`HT:625-627`). Không có ô tiền hũ riêng.
- **Màn NỔ HŨ** (`HT/BigCityNoHuView.ts:54-90`), từ `showResult` (`HT:532-539, 561`): 2 s sau đếm lên tới **`mX`** trong 4 s; tự quay thì tự đóng sau 14,5 s, quay
  tay thì bấm đóng được sau 7 s (`HT:534-539`; `HT/BigCityNoHuView.ts:42-52`); đóng ⇒ `finishedJackpot` hiện `mX` (`HT:305-308`). Không thắng lớn ở lượt nổ
  (`HT:560`). **Không hiện** khi lượt có vòng thưởng (`HT:367-381`) hoặc trúng lượt miễn phí (`HT:393-406`).
- **Nhãn hũ**: 1300 dựng `_jackpotInfos` từ dòng `gid == 217`, xếp `aid` 1 theo `b` tăng rồi `aid` 2 (`HT:646-695`); 1304 chỉ cập nhật dòng đã có (`HT:659-662`).
  Nhãn trong game = dòng `aid == _aid && b == bet` (`HT:697-717`; `PF:14673`); ba nhãn sảnh game `lbl_lobby_jackpots[0..2]` = ba dòng đầu sau khi xếp
  (`HT:719-735`; `PF:19150, 19176, 19202`) ⇒ 1300 cần đúng ba dòng `gid` 217, `aid` 1, `b` 1.000 / 10.000 / 100.000. 🔴 `gid` trên từng dòng (`HT:653`).
- **Sảnh chung**: 10000 lọc `gid == 217` (`MGNC:862`), lấy `n[0].J`, `n[1].J`, `n[n.length > 3 ? 3 : 2].J` sau khi xếp theo `b` (`MGNC:875`) ⇒ có dòng nào thì
  phải ≥ 3 dòng (1 dòng ⇒ `n[1].J` ném lỗi). Popup hũ sảnh có ô `gameID: 217` (`lobby/data/prefabs/slotTopJackpotView.prefab:3768`), lọc theo `b` ∈ {100,
  1.000, 10.000, 100.000} (`lobby/_restored_scripts/r005/TopJackpotPopup.ts:63, 88-127`) ⇒ Hải Tặc hiện ở ba thẻ 1K / 10K / 100K; biểu tượng
  `lobby/data/sprites/logos/tophu_icon_217.png`.
- Ảnh luật (`BT_4`): "Sưu tầm được 5 biểu tượng Jackpot trên 1 dòng sẽ nổ hũ"; mầm 5.000.000 / 50.000.000 / 500.000.000 ở mức 1.000 / 10.000 / 100.000
  (= 5.000 × mức). Client không có mầm.
- Jackpot trả 2 / 3 / 4 trên một dòng (5 / 50 / 200 × mức, 12.3): với client chỉ là dòng `wls` thường (`iJ` 0, có `crd`) — không có gì riêng.

### 12.10 REST (`Define:1225-1229`)

| Lệnh | Mở từ | Ô client đọc | Bằng chứng |
|---|---|---|---|
| `fetchSlotMachineHistory&assetId=1&limit=6&skip=<6 × (trang − 1)>&gameId=217` | nút lịch sử ở thanh trên (`HT:412-414`); "Lịch sử cược" trong cài đặt (`HT/BigCitySettingView.ts:56-58`) | `data.items` (null ⇒ không làm gì, popup không mở), `data.count`; mỗi dòng `sessionId`, `betting`, `money`, `totalBet`, `numLines`, `createdTime`, `symbols` (null được: `if (s.symbols)`), `payoutLines[{id}]` (**phải là mảng**: lặp không kiểm) | `HT/BigCityBetHistoryView.ts:84-117` |
| `fetchSlotJackpotHistory&gameId=217&limit=6&skip=<…>` | nút `btn_ranking` ở thanh trên (`HT:409-411`) và "Lịch sử hũ" (`HT/BigCitySettingView.ts:59-61`) | `data.items` (null ⇒ không mở), `data.count`; mỗi dòng `displayName`, `betting`, `money`, `description` (gọi `toString()`), `createdTime` | `HT/BigCityJackpotHistoryView.ts:70-98`; `HT/BigCityJackpotHistoryItemView.ts:37-44` |

- **Không** gọi `fetchTopSlotMachine` (biến tên `JACKPOT_RANK_TOP_URL` nhưng lệnh là `fetchSlotJackpotHistory`, `Define:1227`); nút "xếp hạng" mở lịch sử hũ.
- Dòng lịch sử cược: `"#" + sessionId.toString()`, thời gian, `formatNumber(betting)`, `numLines.toString()`, **`totalBet.toString()` (không phân cách nghìn)**,
  số dòng trúng = `payoutLines.length`, `formatNumber(money)`; nút "chi tiết" chỉ khi `numLines > 0` (`HT/BigCityBetHistoryItemView.ts:46-67`).
- Chi tiết (`HT/BigCityBetHistoryDetail.ts:48-104`): ô thứ n nhận `symbols[n]`; mảng ô xếp hàng dưới trước, cuộn 1→5 (`PF:11199 … 11633`; ô `y` −185 / −30 / 125
  theo tọa độ tuyệt đối) ⇒ `symbols` **theo thứ tự `sbs`**; ô Wild bật lớp Wild cột `n % 5`; vẽ dòng qua ô `cuộn + 5 × poss` bằng `LINE` của 1300, mỗi dòng
  2,5 s. Ảnh ký hiệu lấy theo **phòng đang chọn** và chế độ miễn phí **đang có** của màn chính (`bright()` dùng `getBetIndex()`/`IsFreeSpin()`,
  `HT/BigCity_SlotMachineItemView.ts:122-135`), không theo `betting` của dòng (khác Thủy Cung §11.9).
- Lịch sử hũ: dòng trống ẩn bằng độ mờ 1 (`HT/BigCityJackpotHistoryView.ts:108`).

### 12.11 Tật của client Hải Tặc (server sống được với tất cả, không vá trừ khi chủ dự án muốn)

1. Vào game không thấy lượt miễn phí treo (1300 khi `bet` = 0, `HT:225, 444, 817`; `showMain` đặt lại, `HT:501`): lượt đầu ở mức đó hiện FREE như vừa trúng; còn
   đúng 1 lượt thì lượt đó trôi lặng lẽ bằng bộ thường. Khi 1300 có khớp (đăng nhập lại minigame giữa chuỗi), chuỗi hiện bằng bộ thường (`HT:817-824` không đổi nền).
2. Lượt trúng lượt miễn phí không `showResult` (`HT:393-406`): tiền dòng, thắng lớn, màn nổ hũ của lượt đó không hiện (tiền vẫn vào ví).
3. Lượt có vòng thưởng `return` sớm (`HT:367-381`): không FREE, không thắng lớn, không màn nổ hũ; nếu lượt đó cũng trúng lượt miễn phí thì **cả chuỗi hiện bằng bộ
   thường** (nền không đổi; ô đếm chỉ hiện từ lượt sau, `HT:630-632`).
4. `miniGameDict` chỉ được thay ở 1302 thành công (`HT:627`); lượt trả `mgs` hoặc đăng nhập lại giữa lúc quay ngay sau lượt có vòng thưởng ⇒ `stop([])` giữ ô cũ và
   vòng thưởng cũ chạy lại (như Avenger §13.10 mục 4, Thủy Cung §14.7). Chỉ hiển thị.
5. Vòng thưởng: ô đã mở không khoá; vật 0 ở giữa cắt pha nhặt; vật cuối luôn hiện đầu lâu; `rate` ngoài 1..5 không có hoạt hình; số Bonus < 3 vẫn ra bộ {3,4,5};
   hết giờ thì cửa không lật (12.7).
6. Chế độ miễn phí: không lớp phủ Wild, không hoạt hình ô; mã 1, 9, 10 cùng một ảnh tù và; lượt cuối chuỗi có lớp phủ vì nền đã đổi về (`HT:365-367`).
7. X2: `mgs` ngược (`HT/BigCityX2View.ts:124-127`); nhãn trạng thái 2 không cập nhật tới khi "Tiếp"; không trần; nút X2 sống qua đổi phòng (`HT:503`).
8. Bảng tổng dùng chung: `lbl_3` vừa là dòng "Σ x rate = m" của vòng thưởng vừa là số tiền X2; chữ mẫu "từ lượt quay miễn phí." không bao giờ hiện.
9. Chi tiết lịch sử dùng ảnh của phòng và chế độ hiện tại; mở trước khi 1300 tới ⇒ `LINE` tĩnh 20 dòng × 3 cuộn: `lid` ≥ 20 ném lỗi
   (`HT/BigCityBetHistoryDetail.ts:88-91`); `totalBet` in thô; bộ nghe "chi tiết" gắn thêm mỗi lần hiện trang (`HT/BigCityBetHistoryItemView.ts:63-65`) — vô hại.
10. Hai popup REST không mở khi `items` null ⇒ luôn gửi `items: []`; `payoutLines` null ⇒ ném lỗi.
11. Bảng chọn dòng không đồng bộ với `lineArr` (`setDefaultLines` không ai gọi); đổi dòng / đổi phòng khi còn lượt miễn phí được phép ⇒ tổng cược và dòng chữ
    vòng thưởng theo dòng client, tiền theo dòng server lưu (như họ §14.4).
12. `lblTongCuoc` hiện tổng cược cả khi quay miễn phí (`HT:567`).
13. `release()`/`releaseBundle()` gỡ nhầm bundle `slot_pvz` (`HT:423-427, 868-872`) — không ảnh hưởng server.
14. Như họ: rời game không gửi gì; 1302 không được trả lời là kẹt; `mgs` rỗng cũng là lỗi.

### 12.12 Chỗ server hiện có chưa làm được (`backend/src`)

| Hải Tặc cần | Hiện có | Hướng |
|---|---|---|
| Bản vào họ | `SlotMachines.All` (`Games.Slots/SlotMachine.cs:91-99`); `SlotWires.All` (`Platform.GameHost/Games/Slots/SlotWires.cs:54`) | thêm `HaiTac/HaiTacMachine` và một `IBigSlotWire` |
| Mức 1.000 / 10.000 / 100.000, chơi thử 100.000, 25 dòng người chọn | `TotalBet` kiểu Thần Tài (`Games.Slots/ThanTai/ThanTaiGrid.cs:60-61`), `LineGrid.AreLines` (`SlotMachine.cs:140-144`) | dùng sẵn; `Stakes` = [1000, 10000, 100000]; `Lines` = bảng 12.4 (sau khi đối chiếu ảnh luật) |
| Wild phủ cột 2-3-4 ở lượt thường | `LineGrid.Draw` rút từng ô (`SlotMachine.cs:147-161`); khuôn phủ của Avenger: `Cover`, `IsWhole`, `Accepts` (`Games.Slots/Avenger/AvengerMachine.cs:146-151, 175-176, 264-294`) cho hai cuộn, hai mã | bản Hải Tặc phủ cuộn 2-3-4 bằng mã 0 sau khi rút, ghi lưới **đã phủ** vào `sbs` (để `getBonusCount` khớp, 12.2), trong `Draw`, `DrawJackpot` và lưới admin ép |
| Lượt miễn phí biết mình là lượt miễn phí (ảnh `BT_3`: bộ cuộn và bảng trả riêng, mã 0–8) | `ISlotMachine.Draw(random)`, `Evaluate(symbols, stake, lines)`, `Accepts`, `DrawJackpot` không có trạng thái chuỗi (`SlotMachine.cs:46-55`); `SpinChooser.Choose` gọi `machine.Draw`/`DrawJackpot` (`Games.Slots/SpinChooser.cs:33-60`); `SlotSpinStore` biết `spendsOne` (`Platform.Infrastructure/Games/Slots/SlotSpinStore.cs:252-254`) nhưng không truyền xuống (`:282-283`) | mở rộng giao diện (một tham số trạng thái chuỗi cho `Draw`/`Evaluate`/`Accepts`/`DrawJackpot`/`SpinChooser`), hoặc một mặt riêng cho bản có chuỗi miễn phí |
| Wild dính qua các lượt miễn phí | `game.slot_free_spin` chỉ có `remaining`, `lines`, `last_spin_id` (`Platform.Infrastructure/Persistence/Sql/V220_bigslot.sql:61-74`), trigger chỉ canh ba thứ đó (`:77-103`); `FreeSpinsRow` (`SlotSpinStore.cs:539`), đọc `FOR UPDATE` (`:379-390`), ghi có điều kiện (`:396-421`) | thêm cột ô dính (vd. mặt nạ 15 bit có `CHECK`) vào dòng quyền; đọc cùng khoá, phủ lên lưới rút **trước** `Evaluate` và trước khi ghi `slot_spin.symbols`; ghi lại trong cùng `UPDATE … WHERE remaining = $7`; xoá khi `remaining` về 0; mở rộng trigger (chỉ đổi cùng một lượt) và đối soát chuỗi (`SlotFreeSpinsFollowTheirSpins`, `SlotFreeSpinsAreWhatTheLastSpinLeft`, `Platform.Infrastructure/Reconciliation/LedgerReconciler.cs:651-653`) |
| ×2 cho chuỗi do 5 Free mở | không có hệ số ở dòng quyền, `SpinOutcome`, `LineWin` (`SlotMachine.cs:6-25`) | thêm hệ số chuỗi vào dòng quyền (và vào `slot_spin` để đối soát); áp lên tiền của lượt miễn phí ⇒ `crd`, `mX` đã nhân (client không có chỗ hiện khoản cuối chuỗi, 12.6); trúng thêm trong chuỗi ×2 theo ảnh luật |
| Auto-thua trong lượt miễn phí | `SpinChooser.Losing` rút tới khi `IsBlank`, 10.000 lần rồi ném lỗi (`SpinChooser.cs:78-91`) | với Wild dính, lượt trắng có thể không tồn tại ⇒ lượt miễn phí bị từ chối; cần quy tắc riêng (bỏ qua auto-thua khi miễn phí, hoặc rút "trả ít nhất") |
| Nổ hũ ép / lưới ép trong lượt miễn phí | `DrawJackpot`, `Accepts` một chế độ (`SlotMachine.cs:49, 52`) | bộ miễn phí không có Jackpot (mã 1 là tù và, 12.3) ⇒ lệnh nổ phải chờ lượt thường; lưới ép kiểm theo chế độ của lượt và phủ Wild dính (HT15) |
| Jackpot trả 2/3/4 trên dòng, 5 nổ | `LinePays` đọc chạy từ cuộn 1, Jackpot có hàng trả riêng, 5 Jackpot = nổ (`Games.Slots/LinePays.cs:79-97`); dòng nổ chỉ nhận hũ, dòng nổ thứ hai trả như 4 (`ThanTai/Classic/ThanTaiClassicMachine.cs:86-104`) | dùng sẵn |
| Wild thay mọi ký hiệu trừ Jackpot, Free, Bonus | `wildStandsFor` (`LinePays.cs:22-36`) | dùng sẵn |
| Bảng trả lượt miễn phí: mã 1–8, chỉ 3 / 4 / 5, Wild thay cả mã 1 (tù và) | `LinePays` nhận bảng và tập Wild thay (`LinePays.cs:22-36`) | một `LinePays` thứ hai cho bộ miễn phí |
| Vòng thưởng: vàng rồi đầu lâu cuối; `Σ b2 × tổng cược × rate`; bộ {1,2,3}/{2,3,4}/{3,4,5} | `PickBonus` (`Games.Slots/PickBonus.cs:22-147`): đèn luôn cuối (`:118`; `Holds` `:123-132`), `PickBonusBasis.TotalBet` (`:135-146`), như Thần Tài (`ThanTai/ThanTaiGrid.cs:48-54`) | dùng sẵn với "đèn" = đầu lâu (`b2` 0); giữ `MostPrizes + 1 ≤ 12`, hệ số ≤ 5; số Bonus đếm trên lưới đã phủ; `ck_slot_spin_bonus` (≥ 2 vật, `V220_bigslot.sql:45-49`) thỏa |
| X2 trần 3 | `Gamble(mostPicks)` (`Games.Slots/Gamble.cs:13-18`); tự trả khi chạm trần (`Platform.Infrastructure/Games/Slots/SlotGambleStore.cs:279, 343`); Thần Tài 5 (`ThanTai/Classic/ThanTaiClassicMachine.cs:57`; bản Hitclub/Go88 2204: 3, `ThanTai/WildPops/ThanTaiWildPopsMachine.cs:59`) | `new Gamble(mostPicks: 3)` |
| X2 bỏ dở (không nút đóng, nhưng rớt mạng / quay tiếp) | thu khi quay lượt kế (`Platform.GameHost/Games/Slots/SlotCommands.cs:151`), vòng quét 2 phút (`Platform.GameHost/Games/Slots/SlotGambleSweeper.cs:18`) | dùng sẵn |
| Khung 1300 (`lss`, `taxes`), 1302 (`lsp`), 1306 | `BigSlotFrames.Subscribed` / `Spun` / `Picked` (`Platform.Protocol/Slots/BigSlotFrames.cs:48-92, 106-159, 162-163`); `lsp` khi không nổ (`SlotWires.cs:77`) | dùng sẵn; Hải Tặc bỏ qua `gs` của `lsp` |
| Lịch sử, lịch sử hũ | `fetchSlotMachineHistory`, `fetchSlotJackpotHistory` tầng họ (`Platform.Api/Lobby/LobbyEndpoints.cs:95, 97`) | dùng sẵn; `HistorySymbols` = `sbs` (đã phủ, đã dính) |

### 12.13 Sửa bản khảo sát §12 cũ (và các câu về Hải Tặc ở §5–§7, §15)

1. §12 "hình 25 dòng **khác Thần Tài** (dòng 1 ở hàng trên)": đúng với **ảnh luật** (ô đầu của `BT_1_1`), nhưng ảnh nút chọn dòng (25 hình, hai bộ, số dòng in
   trên ảnh) cho **dòng 1 = hàng giữa**, dòng 2 hàng trên, dòng 3 hàng dưới, và đổi chỗ dòng 22/23 so với ảnh luật. Ảnh nút trùng Thần Tài trừ `lid` 3↔4 và
   9↔10 — hai cặp này ảnh luật Hải Tặc in như ảnh nút (12.4).
2. §12 "client tự phủ cả cột từ một ô Wild (`…:210-221`) ⇒ server phải tính cả cột là Wild": lớp phủ chỉ là hình, phủ **bất kỳ** cột có mã 0 (không giới hạn 2-3-4),
   **có** ở siêu tốc, **không** ở chế độ miễn phí (`HT/BigCity_SlotMachineColumn.ts:217`). "Tính cả cột" là luật của ảnh, client không quyết; nên ghi lưới đã phủ vào
   `sbs` vì `getBonusCount` đếm `sbs` thô.
3. §12 "Màn miễn phí dùng **bộ ký hiệu riêng** … (`loaded_item_free_*`, `HT:108-117`)": **cùng mã 0–10**, khác hình (12.2): 0 Wild như cũ, 2–8 bảy "báu vật", 1, 9, 10
   chung một ảnh tù và. Bộ được chọn bằng trạng thái nền của client (`IsFreeSpin`, `HT:255-257`), không bằng ô server. Trả lời mục "Hải Tặc bộ ký hiệu miễn phí ↔ mã"
   của §15.
4. §12 "Wild dính … (`hideStickyWild`, `HT:642`) ⇒ server phải nhớ ô Wild qua các lượt": đúng, và mạnh hơn: client **không bao giờ hiện** lớp Wild dính
   (`playStickyWildFx` không ai gọi), không nhớ gì ⇒ server phải ghi mã 0 vào `sbs` ở các ô dính mỗi lượt.
5. §12 "Free: … 5 ⇒ 8 lượt 'và tổng kết quả được x2'": client không có ô, không có màn nào cho ×2 hay tổng chuỗi (12.6); chữ mẫu "từ lượt quay miễn phí." của bảng
   tổng không bao giờ hiện.
6. §12 "Bonus ≥ 3: 12 đồ vật …; gặp đầu lâu thì chọn cửa nhân": đúng 12 ô; bổ sung: client tự sang cửa khi **vật kế tiếp** có `b2 = 0` (không phải khi người chơi
   bấm đầu lâu), ô không khoá, bộ cửa theo số mã 10 trong `sbs` (cả khi < 3 ⇒ {3,4,5}), `rate` 1..5, `m = rate × tổng cược × Σ b2` (12.7).
7. §12 "Ký hiệu (`haitac_symbol_1_*.png`): 0 Wild · 1 Jackpot · 2 A · …": đúng cho phòng 1.000; mã 2–8 đổi hình theo phòng (bộ 2, 3), mã 0, 1, 9, 10 giống hệt.
8. §12 "X2 tối đa 3 lần. Hũ ở mức 1K / 10K / 100K, mầm 5 / 50 / 500 triệu": trần và mầm chỉ có trong ảnh; client không đếm, không có mầm.
9. §6 hàng Hải Tặc: "Mỗi vật hiện như Thần Tài" — đúng (`b2 × tổng cược`) nhưng không `toFixed`; "Tổng in như Thần Tài" — chữ " x " thường, nằm ở `lbl_3` của bảng
   tổng; "Kết thúc: vật kế tiếp có b2 = 0" — đúng, kèm các ngoại lệ ở 12.7 mục 4.
10. §7 mục 2 ("bấm nhanh hai lá là hai 1306") là của Thần Tài: Hải Tặc khoá cả 4 lá ngay khi gửi (`HT/BigCityX2View.ts:101-103`).
11. §7 mục 5 (đóng bằng nút X không gửi 1309) là của Thần Tài: màn X2 Hải Tặc không có `btn_close` và `canClickOutSide: false` (`PF:31250`).
12. §5 "Hải Tặc đổi sang nền và bộ ký hiệu riêng": đúng; bổ sung: client tự đổi theo phép đếm `fss`, và không đổi khi `fss` tới từ 1300 hay khi lượt trúng có vòng
    thưởng (12.6, 12.11 mục 1, 3).

Các câu khác về Hải Tặc ở §1–§4, §8, §9 đã đúng (`HT:226`, `HT:600-607`, `HT:802-842`, `HT:653`, `HT/BigCityX2View.ts:92-100, 192-199`).

### 12.14 Chưa chắc / không có nguồn trong client

- Ảnh luật đã trả lời: hai bảng trả, mầm hũ, "tù và" là mã 1 của bộ miễn phí (12.3), một bảng trả cho cả ba phòng. Còn lại client và ảnh đều không quyết —
  đề xuất ở `THIET-KE-SLOT-LON.md` §18 (HT1–HT18, **duyệt theo đề xuất 2026-11-07**): nguồn số dòng (ảnh luật hay ảnh nút, 12.4), Wild có phủ cột ở lượt miễn phí không, Wild dính theo ô hay theo
  cột, ×2 trả từng lượt hay cuối chuỗi, 3 Free, Free / Bonus nằm dưới cột Wild, cần gạt trong lượt miễn phí, nội dung vòng thưởng, tỉ lệ X2, RTP.
- Hướng dọc của ảnh nút chọn dòng (trên ảnh = hàng trên): 21 dòng khớp ảnh luật theo chiều này (12.4); vẫn nhìn lại trên client thật.
- Tên hình bộ 2, 3 lấy từ tên attachment spine, chưa xem ảnh; mã 8 bộ 2 ("fe…") chưa rõ — chỉ là hình.
- Server gốc gửi `sbs` đã phủ cột / đã dính hay không: không có bản bắt gói.
- Chỉ kiểm được bằng client thật (sau khi có server): đường vẽ 25 dòng, lớp phủ Wild, đổi nền và bộ ký hiệu miễn phí, vòng 12 ô và ba cửa khớp `m`, X2 ở trần
  (nút "Tiếp" sau khi server tự trả), màn nổ hũ, thứ tự ô chi tiết lịch sử.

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
| Bảng trọng số khác nhau theo cuộn | đã có: `LineGrid.Draw(IReadOnlyList<WeightedSymbols> reels, …)`; Thần Tài dùng một bảng × 5 (`ThanTai/Classic/ThanTaiClassicMachine.cs:54`) | dùng sẵn |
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
- Hải Tặc: bộ ký hiệu miễn phí ↔ mã đã có (§12.2, §12.3); đề xuất ở `THIET-KE-SLOT-LON.md` §18 (HT1–HT18), duyệt 2026-11-07. Avenger: đề xuất ở `THIET-KE-SLOT-LON.md` §17 (AV1–AV16).

Điểm chỉ thử được bằng client thật, sau khi lead gộp và deploy: đường vẽ 25 dòng, thứ tự ô của chi tiết lịch sử, màn vòng thưởng, X2 và màn nổ hũ.
