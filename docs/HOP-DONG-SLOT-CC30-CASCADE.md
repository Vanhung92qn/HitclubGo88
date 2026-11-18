# Hợp đồng dây — làn rơi tầng (cascade) của họ slot cc30: Tứ Thần Thú (411) và Santa Hậu Đậu (431)

Ngày: 2026-11-19 · Trạng thái: 🟢 HIỆN HÀNH — client nói gì với server ở hai bản slot "mitek" có rơi tầng, đọc trực tiếp từ mã, prefab, ảnh luật
và **bản ghi khung thật của server cũ** trong bundle; mỗi khẳng định có `file:dòng`. Chưa có mã server.

Khung chung của họ (phong bì `q52`, khoá rút gọn `tkn`/`sId`/`cId`, phiên `id`/`v`, gửi lại, `glt`, đồng hồ chờ, mã lỗi, ví, kênh hũ `jud`,
REST gốc): [`HOP-DONG-SLOT-CC30.md`](HOP-DONG-SLOT-CC30.md) §2–§13 — **không đổi**; tệp này chỉ ghi chỗ hai bản **khác** hoặc **riêng**.
Thiết kế server, câu hỏi và plan: [`THIET-KE-SLOT-CC30-CASCADE.md`](THIET-KE-SLOT-CC30-CASCADE.md). Làn respin (`rg` L1, mức thứ 10 L2, thắng lớn
L4, đã trên `main` từ `8d1e4a52`): [`HOP-DONG-SLOT-CC30-RESPIN.md`](HOP-DONG-SLOT-CC30-RESPIN.md).

Đường dẫn `file:dòng` tính từ `Client/assets/`. Viết tắt chung (GSS, MKM, DIR, SD, SGW, DS, BD, SU, JPC, SBH): HOP-DONG-SLOT-CC30 đầu tệp.

Mục lục: 1 Chung · 2 Tứ Thần Thú (411, `"9966"`) · 3 Santa Hậu Đậu (431, `"9780"`)

## 1. Chung

### 1.1 Hai bản

| Bản | gid (`base/_restored_scripts/r000/Define.ts`) | Bundle, scene (`base/_restored_scripts/r000/GameInfo.ts`) | `GAME_ID` = mã dịch vụ | Bản ghi khung thật | Sảnh (`deploy/client/available-games.json`) |
|---|---|---|---|---|---|
| Tứ Thần Thú | `FOURTT = 411` | `cc30-tuthanthu-9948`, `g9948P` **dọc** (:184) | 🔴 **`"9966"`** (`cc30-tuthanthu-9948/_restored_scripts/r004/Config9948.ts:23`; khoá hũ `"9966_…"`, `sId "9966"` mọi khung bản ghi) — **không** phải `"9948"` | `cc30-tuthanthu-9948/script/tutorial/TutorialData9948.json` (3 phiên, 23 khung) | :44, bật |
| Santa Hậu Đậu | `SANTA = 431` | `cc30-the-xmas-bag-9780`, `g9780L` (:216) | `"9780"` (`cc30-the-xmas-bag-9780/_restored_scripts/r001/Config9780.ts:23`) | `cc30-the-xmas-bag-9780/data/tutorial/TutorialData9780.json` (1 phiên, 13 khung) | :47, bật |

Cả hai bản ghi đều **không** ở `scripts/tutorialData/…VND.json`.

### 1.2 Rơi tầng trên dây: một lệnh mỗi lần rơi

Điểm chung quyết định thiết kế (THIET-KE §3 C1):

- Ở **cả hai** bản, mỗi lần nổ–rơi là **một lệnh của client** và **một khung của server**:
  - Tứ Thần Thú gửi `fg` (khung `s` 2), §2.6;
  - Santa gửi `rg` (khung `s` 8, `ss` 82 trong vòng miễn phí), §3.3.
- Mỗi khung mang `v` = khung trước + 1; client thoát game nếu lệch (GSS:682-690, HOP-DONG-SLOT-CC30 §2.3). Mỗi khung mang **tiền của chính lần rơi
  đó** (`wa`) và tổng phiên tới lúc đó (`wat`).
- Client **tự vẽ** rơi tầng từ các ô bị bỏ của khung trước: ô còn lại giữ thứ tự, dồn xuống đáy cột, ô mới vào từ hàng 0. Nó chỉ lấy ký hiệu cho
  **ô mới** từ lưới của khung sau, không kiểm phần còn lại:
  - Tứ Thần Thú: `cc30-tuthanthu-9948/_restored_scripts/r007/SlotReel9948.ts:271-298`;
  - Santa: `cc30-the-xmas-bag-9780/_restored_scripts/r006/SlotReel9780.ts:123-226`.
  - ⇒ 🔴 server phải gửi lưới **đúng trọng lực**. Cả hai bản ghi đúng luật này ở mọi cặp khung (§2.15, §3.17).
- Lưới theo cột, hàng 0 ở trên, như họ.
- Lệnh kế tiếp do khung báo: Tứ Thần Thú `fRe > 0`; Santa `rRe 1` (rơi tiếp) rồi `fRe` (lượt miễn phí). Server lái chuỗi.

## 2. Tứ Thần Thú (411, `"9966"`)

### 2.0 Viết tắt

Đường dẫn `file:dòng` tính từ `Client/assets/`. Viết tắt (ngoài bảng viết tắt của HOP-DONG: GSS, MKM, DIR, BD, DS, SU, JPC, SBH):

| Viết tắt | Tệp |
|---|---|
| TT: | `cc30-tuthanthu-9948/_restored_scripts/` |
| TTCFG / TTDS | `TT:r004/Config9948.ts` / `TT:r004/DataStore9948.ts` |
| SGW9 / FGW9 | `TT:r004/SlotGameWriter9948.ts` (lượt thường, nối lại) / `TT:r004/FreeGameWriter9948.ts` (mỗi bước `fg`) |
| SD9 / DIR9 / FGD9 | `TT:r004/SlotDirector9948.ts` / `TT:r004/Director9948.ts` / `TT:r004/FreeGameDirector9948.ts` |
| PBF | `TT:r001/ProgressBarFeature9948.ts` (thanh thu thập) |
| REEL / TBL / SKL | `TT:r007/SlotReel9948.ts` / `TT:r007/SlotTable9948.ts` / `TT:r007/SlotTableAnimalSkills9948.ts` |
| EFA | `TT:r001/EffectAnimals9948.ts` (thần thú nào là số mấy) |
| TD | `cc30-tuthanthu-9948/script/tutorial/TutorialData9948.json` — 3 phiên chơi thử, **khung thật** của server cũ (người `bo_user1`, `bt` 1629297638982 = 2021-08-18). Mỗi khung dẫn bằng dòng của ô `"v"`: `s0f0` = phiên 0 khung 0 (:12) |
| IMG n | `cc30-tuthanthu-9948/data/Sprites/L10N_info/Info_n.png` (9 trang luật). ⚠️ Chữ **trắng trên nền trong suốt**: mở thẳng thì thấy trang trống — phải ghép lên nền tối mới đọc được (agent ghép bằng Python, không sửa tệp) |
| PT x | `cc30-tuthanthu-9948/data/Sprites/Paytables/Paytable_<x>.png` (bảng trả thu nhỏ khi chạm ký hiệu) |


### 2.1 Lệnh, chế độ, cược

- Chỉ **hai chế độ**: lượt thường (`ng`, `s` 1) và "FreeGame" (mỗi bước một `fg`, `s` 2). **Không có lượt miễn phí thật**: chế độ FreeGame
  ở bản này chỉ là **chuỗi rơi tầng + thần thú** sau một lượt trả tiền (§2.6). Không `fo`, `mg`, `rg`, `gg`: bundle không có chế độ
  Bonus/TopUp/Respin (grep `BonusGame|TopUpGame|RespinGame` trong `TT:` chỉ thấy chữ trong lịch sử, `TT:r005/SlotBetHIstoryDetail9948.ts:203-204`);
  `sendSpinToNetwork` FreeGame ⇒ `triggerFreeSpinRequest` ⇒ `fg` thân rỗng (DIR:238-239; GSS:523-531). FreeGame tự quay liên tục
  (`isAlwaysAutoSpin` ⇒ `SpinByTimes 99999`, FGD9:34; bước kế gửi khi `fRe` > 0, FGW9:217-228).
- Phiên = lượt trả tiền (`v` 1) + mọi bước nó mở (`v` 2, 3, …, +1 mỗi bước). TD: `s1f0` `v` 1 … `s1f19` `v` 20 (:155 … :1774), cùng `id`.
- `SERVER_VERSION: ""` (TTCFG:230) ⇒ lệnh lên không mang `v` như Ông Đồ. `HAS_GAME_EVENT: false` (TTCFG:229) ⇒ `jg` (không `jge`).
- **Thang cược 8 mức, `mb` = TỔNG cược** (IMG 1, dòng cuối: "50 | 250 | 500 | 1,000 | 2,500 | 5,000 | 10,000 | 25,000 tương ứng với số tiền cược
  thực tế là 1,000đ | 5,000đ | 10,000đ | 20,000đ | 50,000đ | 100,000đ | 200,000đ | 500,000đ"):
  `mb` = `"1;1000,2;5000,3;10000,4;20000,5;50000,6;100000,7;200000,8;500000"`.
  - Tổng cược = `mb[betKey] × eb[extraKey]` (BD:68-70), một mức phụ khoá `"0"` hệ số 1 (`EXTRA_BETS {0: 1}`, TTCFG:39-42) ⇒ `bId` `"10"`…`"80"`
    (BD:76-78). TD: `bId "30"` trừ 10.000 (ví thử 1e8 ⇒ 99.990.000, `s0f0` :12), `bId "40"` trừ 20.000 (100.010.000 ⇒ 99.990.000 `s1f0`;
    140.702.200 ⇒ 140.682.200 `s2f0`).
  - **Giá xu = tổng cược / 20**: nhãn xu = `tổng / PAY_LINE_LENGTH` (`TT:r004/Bet9948.ts:64-65`; `PAY_LINE_LENGTH: 20`, TTCFG:202) — khớp IMG 1.
  - Nút +/− **ghi cứng khoá "1"…"8"** (`maxBet "8"`, `minBet "1"`, `TT:r004/Bet9948.ts:57-58`) ⇒ `mb` phải có đúng khoá 1..8.
  - 🔴 Config sai: `BETS` 10 mức 200…20.000 khoá `1..9, a`, `DEFAULT_BET "200"` (không phải khoá), `TOTAL_BET_CREDIT 10` (TTCFG:26-43) ⇒ server
    **phải gửi `mb`**. Khoá mặc định không có trong `mb` ⇒ client lấy khoá nhỏ nhất `"1"` (BD:38-41). `eb` không bắt buộc (vắng thì giữ
    `{0:1}`, BD:42).
- Tiền thắng = **xu × giá xu** (§2.3). Tổng cược trừ trên nhãn ví lúc bấm, tạm dừng nhận số dư tới khung `isF` (HOP-DONG-SLOT-CC30 §11.4 — không đổi).

### 2.2 Lưới, thứ tự ô, rơi tầng

- **5×5**, `TABLE_FORMAT [5,5,5,5,5]` (TTCFG:122-126). `mx` 25 mã **theo cột**: cuộn `c` = `mx[5c .. 5c+4]` (SU:110-117 cắt theo `TABLE_FORMAT`),
  cuộn đặt theo trục x (TBL:59-64), **hàng 0 ở trên** (`showSymbols` thêm bằng `unshift` từ dưới lên, REEL:81; `_getSymbolShowY(i)` giảm dần,
  REEL:321-323). Chỉ số ô `p` ⇒ cột `⌊p/5⌋`, hàng `p mod 5` (REEL:96-98; `TT:r007/SlotTablePayline9948.ts:122-123`; lịch sử `5·cột + hàng`,
  `TT:r005/SlotBetTableHistoryDetail9948.ts:255-257`).
- **Rơi tầng do client vẽ theo `pl` của khung TRƯỚC** (REEL:205-298):
  1. Khung trước gọi `_setUpPaylines` ⇒ mỗi cuộn nhớ các hàng có trong `pl` (`setupPaylines`, REEL:90-102).
  2. Khung sau (`fg`) ⇒ `START_FALLING_SYMBOL` với cột mới đảo ngược (TBL:111-115): các ô đã nhớ bị **xoá** (kể cả Wild trong cụm); các ô còn lại
     **giữ thứ tự, rơi xuống đáy**; `s` ô mới vào **từ trên**, lấy đúng `s` hàng trên cùng của cột mới (`_addedSymbols = newMatrix.slice(5−s)`,
     REEL:271-290, 292-298).
  3. Client **không kiểm** phần dưới của cột mới — server phải gửi `mx` đúng trọng lực: `[s ô mới] + [ô sống sót theo thứ tự cũ]` mỗi cột,
     nếu không client hiện ô cũ khác `mx`.
  - TD `s0f0`→`s0f1` (:12→:84): `pl` `"T;0,1,5,2,6,3,4;…"` xoá cả cột 0 và hàng 0–1 cột 1; cột 0 mới `2 2 3 3 5` (5 ô mới), cột 1 `5 T | 4 X Z`
    (2 ô mới trên, `4 X Z` cũ giữ chỗ), cột 2–4 y nguyên. Làn kiểm luật này trên **mọi** cặp khung của TD: 22/22 khớp (§2.15).

### 2.3 Ký hiệu, cụm, bảng trả

- Ký hiệu (TTCFG:190-195; ảnh `cc30-tuthanthu-9948/data/Spines/Symbols/Symbol_<mã>/`; IMG 2; tên thần thú theo EFA:22-26):

  | Mã | Hình | Loại |
  |---|---|---|
  | `K` | Wild âm dương (`WILD_SYMBOL`, TTCFG:193) | thay **mọi** ký hiệu khác (IMG 2 "có thể thay thế tất cả các biểu tượng khác"); **không có hàng trả riêng** |
  | `Z` | Chu Tước (phượng) | đặc biệt (`SYMBOL_SPECIALS`, TTCFG:194) |
  | `Y` | Bạch Hổ | đặc biệt |
  | `X` | Thanh Long | đặc biệt |
  | `T` | Huyền Vũ (rùa) | đặc biệt |
  | `5` `4` `3` `2` | ngọc đỏ · vàng · lam · lục (`Symbol_5.png` đỏ, `Symbol_2.png` lục; thứ tự cột IMG 2 khớp số trả) | **phổ thông** (client coi `≤ 5` là thường: FGW9:96-102; lịch sử `Number(symbol) <= 5`, `TT:r005/SlotBetTableHistoryDetail9948.ts:160, 181`) |

  Không có Scatter. `PAY_TABLE` của Config (mã 22…66, TTCFG:69-80) là bản chép Na Tra — **không dùng**.
- **Luật cụm** (IMG 1): "bất kỳ tổ hợp gồm **4 biểu tượng trở lên liền kề** nhau theo hàng ngang hoặc dọc"; thắng thì nổ, ô trên rơi xuống, tính
  tiếp "cho đến khi không còn tổ hợp chiến thắng nào"; "trả thưởng được thực hiện cho mỗi biểu tượng theo Bảng trả thưởng"; "giá trị tiền nhận
  được sẽ bằng giá trị hiển thị ở Bảng trả thưởng nhân với giá trị xu". Suy từ TD (khớp 23/23 khung, §2.15):
  - Cụm = thành phần **liên thông 4 hướng** của {ô ký hiệu S} ∪ {ô `K`} chứa ít nhất một ô S; cỡ ≥ 4 **tính cả Wild**; Wild nối hai vùng S
    (`s1f3` cụm T `0,1,2,6,11,10,16` đi qua `K` ở 6; `s1f9` cụm Y đi qua chuỗi `K` 8–13–12).
  - **Một Wild thuộc mọi cụm kề nó** (cụm khác ký hiệu dùng chung Wild): `s1f0` (:155) 4 cụm có tổng `số ô` 30 trên 25 ô; `s1f9` Z và Y chung
    `K` 8, 12, 13, 18, 23.
  - Hai cụm rời cùng ký hiệu là **hai dòng `pl`** (`s1f12` hai dòng Z, `s1f14` hai dòng T và hai dòng Z).
- **`pl`** (TTDS:109-122, thay `convertPayLine` của khung chung): `"<ký hiệu>;<các ô, cách ','>;<tiền, 2 số lẻ>;<số ô>"`, cần ≥ 4 trường; `số ô` =
  số phần tử danh sách (tính cả Wild). Ví dụ `"Z;5,6,10,7,11,8,16,13;100000.00;8"` (`s1f0`). Client cộng tiền các dòng để in "THẮNG …"
  (`TT:r007/PaylineWinInfo9948.ts:104-109`) ⇒ Σ dòng = `wa` (TD: đúng mọi khung).
  - Thứ tự (client không phụ thuộc, chỉ hiện theo thứ tự nhận; khớp 23/23 khung TD): ô trong dòng theo **BFS** từ ô S có chỉ số nhỏ nhất, láng giềng
    xét theo **trên (−1), trái (−5), dưới (+1), phải (+5)**; các dòng xếp theo ký hiệu theo **lần đầu xuất hiện khi quét hàng 0 trái→phải, rồi hàng
    1…** (bỏ `K`), trong cùng ký hiệu theo ô bắt đầu tăng dần.
- **Bảng trả** (xu; IMG 2 — cột theo thứ tự ảnh: phượng, hổ, rồng, rùa / đỏ, vàng, lam, lục; khớp PT Z/Y/X/T/5/4/3/2 ở các hàng 4–6 và 25):

  | Số ô | `Z` | `Y` | `X` | `T` | `5` | `4` | `3` | `2` |
  |---|---|---|---|---|---|---|---|---|
  | 4 | 30 | 20 | 15 | 10 | 5 | 4 | 3 | 2 |
  | 5 | 40 | 30 | 25 | 20 | 10 | 8 | 4 | 3 |
  | 6 | 50 | 40 | 35 | 30 | 20 | 12 | 5 | 4 |
  | 7 | 80 | 60 | 50 | 40 | 30 | 15 | 6 | 5 |
  | 8 | 100 | 70 | 60 | 50 | 40 | 20 | 7 | 6 |
  | 9 | 200 | 100 | 80 | 60 | 50 | 40 | 8 | 7 |
  | 10–12 | 400 | 200 | 150 | 100 | 60 | 50 | 20 | 10 |
  | 13–14 | 600 | 400 | 300 | 200 | 120 | 100 | 50 | 30 |
  | 15–17 | 1.000 | 500 | 400 | 300 | 200 | 150 | 80 | 50 |
  | 18–20 | 2.000 | 1.000 | 800 | 500 | 300 | 200 | 200 | 100 |
  | 21–24 | 8.000 | 2.000 | 1.000 | 800 | 400 | 300 | 300 | 200 |
  | 25 | 15.000 | 5.000 | 1.200 | 900 | 600 | 500 | 400 | 300 |

  Tiền dòng = xu × (tổng cược / 20). Làn kiểm **mọi** dòng `pl` của TD với bảng này: 0 lệch (vd. `s1f5` `"Z;…;15000000.00;25"` = 15.000 × 1.000;
  `s1f0` `"2;…;7000.00;9"` = 7 × 1.000; `s0f0` `"T;…;20000.00;7"` = 40 × 500).

### 2.4 Thanh thu thập

- Mỗi lượt quay, các biểu tượng thắng nổ được "tích lũy vào thanh thu thập"; đủ số thì mở phong ấn thần thú tương ứng; "thanh thu thập sẽ trở về
  giá trị 0 khi bắt đầu một lượt quay mới" (IMG 3). Client xoá thanh mỗi lần bấm quay thường (`RESET_FEATURE`, SD9:102). ⇒ **không mang sang
  phiên sau, không lưu theo mức cược** (khác Ông Đồ, Momotaro, Bí Ngô).
- **`wst`** (`wonSymbolTotal`, TTDS:98) = **Σ `số ô` của mọi dòng `pl` từ đầu phiên** (Wild đếm lại ở mỗi cụm nó thuộc): `s1f0` 30 (25 ô thật);
  đúng mọi khung TD (§2.15). Client chỉ vẽ thanh theo `wst` (PBF:150-174); `prevWonSymbolTotal` = `wst − Σ số ô của nLn/fLn` (TTDS:55-62) chỉ dùng lúc
  nối lại (§2.10).
- Ngưỡng (IMG 4–8): **10** Huyền Vũ, **30** Thanh Long, **50** Bạch Hổ, **70** Chu Tước, **350** nổ hũ. Client mặc định 10/30/50/70/**500**
  (`mapLvl`, PBF:74-109) cho tới khi nhận `eData` lúc vào (§2.9); nối lại ghi cứng 350 (SGW9:74, 113). Chữ "x / max" kẹp ở mức cuối (PBF:358-364).
- **`wf`** (`wonFeature`, TTDS:97) = số thần thú đã mở theo `wst` (1–4); TD chỉ gửi ở khung có `pl` và `wf` > 0 (`s1f0` 2, `s1f3` 3, `s1f5`…`s1f18` 4;
  vắng ở `s0f0` vì `wst` 7). **Client không đọc `wf`** (grep `wonFeature` trong `TT:` chỉ có TTDS:97).
- `pro` = `promotion` (MKM), không phải thanh: `"0;0"` ở khung `s` 1 của TD (`s0f0` :19); client chỉ dùng khi dài > 3 (SGW9:345-348) hoặc tách được
  số > 0 (SGW9:45-49, 198) ⇒ `"0;0"` vô hại, bỏ cũng được.

### 2.5 Bốn thần thú

Số tính năng `n` ⇒ thần thú `n − 1` trong `["Turtle9948","Dragon9948","Tiger9948","Phoenix9948"]` (EFA:22-26, 79-80; `TT:r001/Feature9948.ts:107-113`).
Mỗi thần thú ra tay **một lần mỗi lượt quay**, theo thứ tự mở; "khi thần thú được mở phong ấn trước thực hiện xong tính năng và **không có tổ hợp
chiến thắng nào trên màn chơi** thì thần thú sau mới thực hiện" (IMG 3).

**`fr`** (`featureResult`, TTDS:100) = `"<n>;<danh sách cách ', '>"`, client tách thành `featureID` + `symbolList` (n 1, 4) hoặc `positionList` (n 2, 3)
(TTDS:68-93); không có `;` ⇒ `null`.

| n | Thần thú (IMG) | Làm gì với lưới | `fr` (TD) | Client vẽ thế nào |
|---|---|---|---|---|
| 1 | Huyền Vũ — "Địa Liệt" (IMG 4): "tất cả các biểu tượng phổ thông sẽ bị loại bỏ khỏi guồng quay" | xoá mọi ô `2 3 4 5`, rơi tầng, điền ô mới; `mx` = bàn sau khi điền | `"1;2, 3, 4, 5"` (:288) | rùa đánh dấu các hàng có ký hiệu trong `symbolList` làm hàng bị xoá (`removeNormalSymbols`, SKL:78-81; REEL:104-110; `TT:r000/Turtle9948.ts:43-51`) rồi rơi như §2.2 với `mx` |
| 2 | Thanh Long — "Chân Long Chúc Phúc" (IMG 5): tặng 4 Wild ở 4 ô cố định | `mx[6] = mx[8] = mx[16] = mx[18] = K`, ô khác y nguyên | `"2;6, 8, 16, 18"` (:351) | 🔴 rồng **chỉ thay ô ở cuộn 1 và 3** (`REPLACE_SYMBOLS` với `1`, `3`, `TT:r000/Dragon9948.ts:55-57`; SKL:99-102) ⇒ vị trí phải nằm ở cột 2, 4 |
| 3 | Bạch Hổ — "Nộ Phác" (IMG 6): "1 biểu tượng đặc biệt được chọn ngẫu nhiên sẽ được thêm vào" 13 ô bàn cờ | 13 ô chỉ số chẵn (= `cột + hàng` chẵn, có 4 góc) thành **cùng một** ký hiệu; TD chọn `K` | `"3;0, 2, 4, …, 24"` (:483) | thay đúng các ô trong `positionList` bằng mã ở `mx` (SKL:104-110; REEL:112-125; `TT:r000/Tiger9948.ts:45-55`) |
| 4 | Chu Tước — "Hỏa Dực Phần Thiên" (IMG 7): "tất cả các biểu tượng phổ thông sẽ được chuyển thành biểu tượng đặc biệt", "lặp lại cho đến khi không còn biểu tượng phổ thông nào" | ở **mọi bước sau đó** của phiên: mọi ô `2–5` đổi thành một trong `T X Y Z K`; `mx0` = bàn trước khi đổi, `mx` = sau | `"4;T, X, Y, Z, K"` ở **mọi** khung từ `s1f7` tới khung cuối (:612 … :1769) | đổi từng ô khác `mx` (bỏ qua ô đang là `K`, REEL:127-146; SKL:132-138); phượng ở lại tới khung `isF` (`TT:r000/Phoenix9948.ts:64-73`) |

- Chu Tước trong TD: **mỗi loại thường đổi thành MỘT loại đích trong mỗi bước** (13/13 khung, vd. `s1f7` 2→Z 3→T 4→K 5→Y; `s1f12` 2→T 4→Y 5→Z), đích
  có cả `K`. Luật in không nói cách chọn (§2.17).
- Ở khung Chu Tước **đầu tiên** (`s1f7` :617) `mx0` **giống hệt `mx`** (bàn trước đó không có rơi tầng, client chỉ dùng `mx` để đổi, §2.6.3).
- Thứ tự client vẽ trong một bước `fg` (FGW9:24-94): (a) nếu `featureID ≤ 3` **hoặc** thần thú vừa ra trước là 3 ⇒ thần thú ra tay **trước** rơi tầng,
  trên bàn hiện tại, đích = `mx` (FGW9:48-62); (b) rơi tầng theo `pl` khung trước, đến `mx0` nếu có, không thì `mx` (FGW9:63-69); (c) nếu `featureID 4`
  và lần trước đã là 4 ⇒ Chu Tước đổi `mx0` → `mx` **sau** rơi tầng (FGW9:70-85); (d) hiện `pl` của khung, cập nhật thanh, hũ, `uf` (FGW9:104-215).
  ⇒ khung mang `fr` 1–3 (và khung Chu Tước đầu tiên) **chỉ được đến sau một khung KHÔNG có `pl`** — đúng luật IMG 3 "không có tổ hợp chiến thắng
  nào" và đúng TD (khung trước `s1f2`, `s1f3`, `s1f5`, `s1f7` đều không `pl`).

### 2.6 Chuỗi bước của một phiên

#### 2.6.1 Máy trạng thái (suy từ IMG 1, 3, 8 + TD, khớp 23/23 khung)

1. **Lượt trả tiền** (`ng` ⇒ `s` 1): rút bàn, tính cụm. Không thắng ⇒ `isF "T"`, không `pl`/`wst`/`fRe` (`s2f0` :1870). Có thắng ⇒ `pl`, `wa`, `wat`,
   `wst`, `wf`, `fRe` ≥ 1, `isF "F"`.
2. Mỗi `fg` (`s` 2) là **một** trong:
   - **Bước rơi**: xoá các ô của `pl` khung trước, rơi, điền (§2.2); nếu Chu Tước đang chạy thì đổi ô thường (`mx0` → `mx`); tính cụm.
   - **Bước thần thú** (chỉ khi bàn hiện tại không có cụm thắng và còn thần thú đã mở chưa ra tay): áp thần thú kế (§2.5) lên bàn; tính cụm.
3. Sau mỗi bước: bàn có cụm ⇒ bước kế là bước rơi. Bàn **không** có cụm và còn thần thú chờ ⇒ khung này mang **`uf` = số thần thú sẽ ra tay ở bước
   kế** (client chạy hoạt cảnh trứng bay, `_prepareFeature`, FGW9:196-200; `TT:r001/Feature9948.ts:87-99`), bước kế là bước thần thú đó. Bàn không có
   cụm và không còn gì chờ ⇒ **khung cuối**: `isF "T"`, không `fRe` (`s1f19` :1774; `s0f1` :84).
4. Khi `wst` vượt ngưỡng ở một bước, thần thú tương ứng vào hàng chờ (theo thứ tự 1→4). Hũ: §2.7.

#### 2.6.2 Ô của khung lượt / bước

| Ô | Có khi (TD) | Nghĩa | Client |
|---|---|---|---|
| `id`, `v`, `cId`, `uId`, `sId`, `bId`, `s`, `isT "F"` | mọi khung | như họ (HOP-DONG-SLOT-CC30 §2.3, §2.5) | `bId` có ở **mọi** bước `fg` của TD |
| `mx` | mọi khung | bàn sau bước | 🔴 **bắt buộc**: `s` 1 ⇒ `normalGameMatrix`, `s` 2 ⇒ `freeGameMatrix` (TTDS:44); thiếu ⇒ `_resultReceive` không có ma trận |
| `mx0` → `matrix0` (MKM) | mọi khung từ khi Chu Tước ra tay | bàn sau rơi, trước khi đổi | dùng cho rơi tầng (FGW9:64) |
| `pl` | khung có thắng | §2.3 | gắn theo `s` (TTDS:44, 51) — 🔴 `s` phải đúng |
| `wa` | khung có `pl` | tiền của bước này (không gồm hũ) | in theo Σ `pl` |
| `wat` | `wat` > 0 | tiền cả phiên: lượt thường + mọi bước + **hũ** (`s1f17` 39.672.200 = 19.672.000 + hũ 20.000.200) | "TỔNG THẮNG", thắng lớn (§2.8) |
| `fa` | `fa` > 0 | Σ `wa` của các bước `fg` (không gồm lượt thường, không gồm hũ; `s1f19` 20.525.000) | **không đọc** (grep `freeGameWinAmount` trong `TT:`: 0) |
| `wst` | `wst` > 0 | §2.4 | thanh |
| `wf` | có `pl` và > 0 | §2.4 | không đọc |
| `uf` → `usingFeature` (TTDS:99) | bàn ổn định + còn thần thú chờ | §2.6.1 bước 3; **số**, so `4 ===` (`TT:r007/SlotTableFeature9948.ts:79`) | `_prepareFeature` |
| `fr` | bước thần thú 1–3; mọi khung từ khi Chu Tước ra tay | §2.5 | |
| `fRe` → `freeGameRemain` | > 0 | client chỉ xét `> 0`: còn bước ⇒ gửi `fg` tiếp, không ⇒ thoát chế độ (FGW9:207-228; SGW9:298-315). TD: `fRe` = (1 nếu bàn còn cụm thắng) + số thần thú đã mở chưa ra tay (Chu Tước đang chạy không tính) — đúng mọi khung | |
| `jp` | khung `wst` vượt 350 | §2.7 | |
| `isF` | mọi khung | `"F"` tới khung cuối | §2.6.1 |
| `pro` | khung `s` 1 | §2.4 | |
| `bt`, `rt` | mọi khung | mốc thời gian server cũ | không thấy client đọc |

`rf` (`runFeature`) không có trong TD, chỉ đọc khi nối lại (§2.10).

#### 2.6.3 Vì sao khung "uf" phải tách khỏi khung thần thú

Bước thần thú 1–3 được vẽ **trước** rơi tầng (FGW9:48-62). Nếu khung trước có `pl`, rùa ghi đè danh sách hàng bị xoá (REEL:104-110 đặt lại
`paylineRows`), rồng/hổ đặt Wild lên bàn chưa rơi rồi rơi tầng dời chúng đi ⇒ hình sai. Luật IMG 3 và TD cùng loại trừ trường hợp này: server
**không bao giờ** gửi `fr` 1–3 (hay khung Chu Tước đầu tiên) ngay sau khung có `pl`.

### 2.7 Hũ

- **Một tầng** `GRAND` (`JP_NAMES ["GRAND"]`, TTCFG:25) × 8 mức ⇒ 8 hũ `"9966_<1..8>_GRAND"` (`JP_PREFIX_EVENT "9966_"`, TTCFG:24; khoá theo
  `betKey`, JPC:117-120). Lúc vào thiếu khoá nào thì ô hũ của mức đó bị ẩn (JPC:132).
- Nổ: "nếu thu thập được **350** biểu tượng người chơi sẽ được Nổ Hũ"; "tuỳ thuộc vào mức cược"; "sau khi Nổ Hũ, người chơi có thể quay lại màn hình
  game để chơi tiếp nếu còn đủ điều kiện hợp biểu tượng để thắng" (IMG 8). TD `s1f17` (:1582): `wst` 334 → 361 ⇒ `jp ["9966_4_GRAND;2.00002E7"]`, rồi
  chuỗi chạy tiếp (`s1f18` thắng thêm, `s1f19` hết). Một lần mỗi phiên (`s1f18` `wst` 386 không có `jp`).
- Khung: `jp` = **mảng chuỗi** `"<khoá>;<tiền>"`; client đọc **phần tử ĐẦU** (`r[0]`, FGW9:35, 166 — Na Tra đọc phần tử cuối), hiện cảnh `JackpotWin`
  với `⌊Number(tiền)⌋`, tạm dừng rồi mở lại ô hũ (FGW9:34-46, 154-180). Server gửi số nguyên (HOP-DONG-SLOT-CC30 §15.9).
- 🔴 **Chỉ khung `s` 2 mới xử lý `jp`**: `makeScriptShowResults` lượt thường không đọc `jackpotInfo` (SGW9:220-327). Một bàn 25 ô không thể đạt 350 ⇒
  hũ chỉ nổ ở một bước `fg`.
- Tiền hũ cộng vào `wat`, không vào `wa`/`fa` (§2.6.2).
- **Mầm và góp** (TD `trialJpl`, chơi thử): mầm mức 1…8 = 1 tr, 5 tr, 10 tr, 20 tr, 50 tr, 100 tr, 200 tr, 500 tr = **1.000 × tổng cược**; góp
  **1 %** tổng cược mỗi **lượt trả tiền** (mức 3 10.000.000 → 10.000.100 sau `s0f0`; mức 4 20.000.000 → 20.000.200 sau `s1f0` và sau `s2f0`); các bước
  `fg` không góp (`trialJpl` đứng yên `s1f1`…`s1f16`); nổ trả **cả hũ** (20.000.200, gồm phần góp của chính lượt đó) rồi **về mầm** (20.000.000 ở
  `s1f17`). `DEFAULT_TRIAL_JACKPOT` của Config 10 khoá (TTCFG:45-56) — sai như `BETS`.
- `JPA` (người khác nổ hũ, sự kiện `JPA`, GSS:806, 921-928): `jpInfo[0].cId` trùng lệnh của mình ⇒ chỉ dừng ô hũ; khác ⇒ popup với `jpInfo[0].amt`,
  `jpInfo[0].dn` (DIR9:41-44). 🔴 `dn.trim()` không kiểm ⇒ thiếu `dn` là ném lỗi (`TT:r005/JackpotPopup9948.ts:83-90`). Không gửi `JPA` cũng được.
- Cập nhật hũ: `jud` gộp vào bản đang có (JPC:58-60), kênh namespace như họ (HOP-DONG-SLOT-CC30 §10). Chơi thử ẩn ô hũ (`TT:r004/UIManager9948.ts:171`).

### 2.8 Thắng lớn

- **Client tự tính**: cảnh BigWin khi `wat ≥ 10 × tổng cược` **và** `isF` (SGW9:232, 288-297; FGW9:117, 181-189) — **10×**, không phải 20× như
  Na Tra (HOP-DONG-SLOT-CC30 §16.3). Nội dung cảnh chỉ có `{winAmount, currentBetData}` ⇒ bậc lớn/cực lớn/siêu lớn theo tỉ lệ của prefab (cc-common
  `r012/WinEffect.ts:166-189`, không có `winType`).
- Server **không cần** `wt`, `bwa`, `bwc` (TD không có ở khung nào; grep `winType|bigwinAmount` trong `TT:`: 0). `eData` không mang `bw:` (§2.9).

### 2.9 Vào game — `jg` ⇒ `client-join-game-result`

Không có mẫu trong TD (TD chỉ có khung lượt). Như HOP-DONG-SLOT-CC30 §3, trừ:

| Ô | Bắt buộc | Nội dung | Nguồn |
|---|---|---|---|
| `exD.mb` | có | 8 mức **tổng cược**, khoá `1..8` (§2.1) | DIR:404-416; `TT:r004/Bet9948.ts:57-58` |
| `exD.eb` | không | `"0;1"` (vắng thì giữ `{0:1}`) | BD:42 |
| `exD.ed` (`eData`) | nên có | **ngưỡng thanh** `"1;10,2;30,3;50,4;70,5;350"` — cách `,`, mỗi đoạn `"<cấp>;<ngưỡng>"`, đủ 5 cấp. Suy từ mã: `initFeature` tách `,` rồi `;`, gán `max` cho cấp 1..5 (PBF:264-277, qua DIR9:34 ⇒ SD9:56-59 ⇒ `TT:r007/SlotTableFeature9948.ts:46-48`); cùng dạng `configFeature` của REST (§2.12). Thiếu cấp nào ⇒ `max` = `undefined`; vắng cả `eData` ⇒ hũ hiện "x / 500" | — |
| | | 🔴 DIR9:34 **xoá `eData`** trước khi gọi lớp cha ⇒ đoạn `bw:` (nếu có) bị bỏ; không thêm đoạn lạ vào `eData` | DIR9:32-36; DIR:342-357 |
| `jp` | có | **đối tượng 8 khoá** `"9966_<1..8>_GRAND": tiền` | JPC:52-56, 117-120 |
| `gCN` | không | như họ | GSS:872-873 |
| `exD.ec` | không | như họ | DIR:322, 326 |
| `<userId>` | khi có phiên dở | §2.10 | GSS:877 |

### 2.10 Nối lại — phiên dở trong `client-join-game-result`

`<userId>` với `isF "F"` ⇒ `dataResume` (GSS:877) ⇒ `makeScriptResume` (SGW9:24-202). Client đọc (tên dài sau MKM / TTDS):

- `nMx` hoặc `mx` khi `s` 1 ⇒ `normalGameMatrix`; `fMx` hoặc `mx` khi `s` 2 ⇒ `freeGameMatrix`; `nLn`/`pl`(s 1), `fLn`/`pl`(s 2) ⇒ dòng thắng
  (TTDS:44-51); `fRe`, `wat`, `bId`, `wst`, `fr`, `uf`, `pro`, **`rf`**.
- `rf` = **số** thần thú đã ra tay (client đánh dấu 1..`rf` đã chạy: `TT:r001/Feature9948.ts:81-85`; nền thiên hà theo `rf`,
  `TT:r001/EffectBackground9948.ts:77-81`). `fr` có `featureID < 4` **khác** `rf` ⇒ client **chạy lại** hoạt cảnh thần thú đó (SGW9:91-111) ⇒ gửi `rf` =
  `featureID` của `fr` khi khung cuối là bước thần thú.
- Có `uf` ⇒ không vẽ dòng thắng, chạy trứng bay (SGW9:117-145, 169-174); `wst ≥ 350` ⇒ coi như đã nổ hũ (SGW9:113-115); thanh tĩnh ở `min(wst′, 350)`
  với `wst′ = prevWonSymbolTotal` (SGW9:73-83) — gửi `pl` thay `nLn`/`fLn` thì `wst′ = wst` (TTDS:55-62), thanh không chạy, vô hại.
- `fRe > 0` ⇒ vào FreeGame với bàn `fMx` (hoặc `nMx`) rồi tự gửi `fg` (SGW9:175-191).
- ⇒ Đề xuất: gửi **nguyên thân khung cuối đã gửi** của phiên (như khung `state-updated` của bước đó) **thêm `rf`**. Chưa thử trên client thật.

### 2.11 Chơi thử

Như HOP-DONG-SLOT-CC30 §12, khác: **3 phiên** TD phát lại ở client (`_getNewTrialPS`, GSS:501-505; TD có 3 phiên) rồi mới gửi `ngt`/`fgt`; `TRIAL_BET "3"` (10.000),
`TRIAL_EXTRA_BET "0"`, ví thử `DEFAULT_TRIAL_WALLET` 1e8 (TTCFG:57-59; cc-common `r011/UIManager.ts:435-456`); ô hũ **ẩn** khi chơi thử
(`TT:r004/UIManager9948.ts:171`). Khung thử như TD: `isTrialMode`, `wallet`, `trialJpl` (8 hũ + `"snT;<ms>"`), `isFinishedTutorial` ở khung cuối
của phiên cuối (:1879).

### 2.12 REST

Gốc, `Authorization`, không đổi khoá: như HOP-DONG-SLOT-CC30 §13.

- **`history/getHistoryUserSpins`** `?serviceId=9966&from=<(trang−1)×11>&size=11` (`itemPerPage 11`, `cc30-tuthanthu-9948/data/prefabs/cutscenes/BetHistory.prefab:5821`;
  SBH:157-170) ⇒ `{data:{total, resultList}}`. Dòng chỉ đọc `sessionId`, `time` (ms, `parseInt`), `totalBetAmount`, `totalWinAmount`
  (`TT:r005/SlotBetCellHistory9948.ts:34` — ghi đè hàm của lớp cha, không đọc `bettingLines`, `selectedOption`, chấm thưởng).
- **Chi tiết** (popup thật là `SlotBetHIstoryDetail9948` trong `BetHistory.prefab`; hai lớp `…Portrait9948` không gắn vào scene/prefab nào ⇒ mã chết):
  `history/getHistoryUserSpinDetails ?serviceId=9966&psId=<sessionId>&from=<chỉ số bước>&size=4&scroll=true`
  (`TT:r005/SlotBetHIstoryDetail9948.ts:68-90`). **Không gọi `…Summary`** (chỉ khi `from < 0`, không có đường nào gọi vậy).
  - Trả `{data:{total, resultList:[≤ 4 bước], scroll:[…]}}`; `total` = số bước (cả lượt thường) ⇒ "Lượt a/total" (`…SlotBetTableHistoryDetail9948.ts:89`).
  - `scroll` (đọc một lần, cc-common `r006/SlotBetHistoryDetail.ts:245-256`): mục `"<chỉ số>:<kiểu>:…:…:…:<1 nếu nổ hũ>"`; kiểu `normal` (chỉ số 0)
    và `free` (mỗi bước `fg`, chỉ số **1, 2, 3 … liên tiếp**: client xin trang `p` bằng `from = freeIndexes[p−1]` và đòi `≥ 1`, rồi nhét 4 bước trả về
    vào danh sách theo thứ tự, chỉ khi trang chẵn — :97-104, 163). Trường 3–5: client không đọc (chưa có nguồn).
  - Mỗi bước (`…SlotBetTableHistoryDetail9948.ts:83-257`; `TT:r005/SlotBetHistoryDetailPaylines.ts:55-110`; `TT:r005/BetCellHistoryPaylines9948.ts:88-105`):
    - `mode` `"normal"` | `"free"` (tiêu đề "Quay Thường"/"Quay Miễn Phí"; `free` hiện cược 0) (:91; `…SlotBetHIstoryDetail9948.ts:173`); `timestamp` ms;
      `totalBetAmount`;
    - `matrixResult` 25 mã phẳng theo cột, `matrixFormat [5,5,5,5,5]` (cc-common `r006/SlotBetTableHistoryDetail.ts:38`);
    - `paylines`: 🔴 **chuỗi** dạng `List.toString` của Java: `"[T;0,1,2,6,3;20000.00;5, Z;5,6,10;100000.00;8]"` hoặc `"[]"` — client bỏ `[`, `]`, tách bằng
      **dấu cách** rồi bỏ dấu phẩy thừa ở `số ô` (:191, 217-226; `…SlotBetHistoryDetailPaylines.ts:108`). Gửi mảng ⇒ `.replace` ném lỗi;
    - `winAmount`; bước `free` cần thêm `totalFreeWinAmount` (giá trị bất kỳ, chỉ để hiện `winAmount`, cc-common `r006/BaseTableHistoryDetail.ts:132`;
      prefab `sceneType 1`, `BetHistory.prefab:6343`);
    - `latestWinJackpotInfo:[{jackpotAmount}]` ⇒ thêm dòng "Thắng Jackpot", tổng = `winAmount + jackpotAmount` (:192-203);
    - `result.numberWinFeatures` = số thần thú đã mở tới bước này (0–4; dòng "Mở phong ấn …" cho phần mới mở; :124-133;
      `…SlotBetHistoryDetailPaylines.ts:58-90`);
    - `result.usingFeature` = **`uf` của bước đó** (1–4): bảng vẽ bàn của bước với hiệu ứng thần thú sắp ra tay (1, 4: ô `≤ 5` nứt/sáng; 2: tự đổi
      6, 8, 16, 18 thành `K`; 3: sáng ô chẵn) và mô tả kỹ năng thay bảng dòng thắng (:135-186) — khớp khung `uf` của TD (bàn trước khi thần thú ra tay);
    - `result.configFeature` 🔴 **bắt buộc**: mảng `["1;10","2;30","3;50","4;70","5;350"]` (`forEach` không kiểm, :141-147; PBF:256-262);
    - `result.totalWinSymbol` = `wst` tới bước này (:143-152).
- **`jackpothistory/slot`** `?serviceId=kts_9966&from&size=11&type=GRAND-MAJOR&betIds=10-20-30-40-50-60` (`itemPerPage 11`,
  `cc30-tuthanthu-9948/g9948P.scene:10574`; `JP_LIST_HISTORY`, `BET_IDS` TTCFG:89-91; cc-common `r007/SlotJackpotHistory.ts:72-92`; SBH:139-155)
  ⇒ `{total, data:[…]}`; dòng: `time`, `dn` (🔴 `trim()` không kiểm, `TT:r005/SlotJackpotCellHistory9948.ts:21-24`), `betAmt`, `jpAmt`, `jpType`
  (cc-common `r007/SlotBaseCellHistory.ts:49`). `betIds` chỉ có 6/8 mức (10…60) — server cũ dùng thế nào: chưa có nguồn.

### 2.13 Sảnh

- `deploy/client/available-games.json:44`: `{"gameID": 411, "prefabName": "data/prefabs/ico_tuthantu", "isEnable": true, "isLandscape": false}`.
- Icon **có nhãn hũ một số** như Na Tra: nút `jackpot_single_parent` / `lbl_jackpot_single` (`ico-game-pack/data/prefabs/ico_tuthantu.prefab:193, 257`;
  Na Tra `ico_natra.prefab:187, 251`) ⇒ nguồn số như HOP-DONG-SLOT-CC30 §13 cuối (`/api100/gameapi/public/jackpot/all`, theo `gameId`, mục `betting` nhỏ nhất).
- `Client/_TAI_LIEU`: chỉ nhắc 9948 trong các bảng chỉ mục bundle (`evidence/bundle_config.2026-09-24.json` …) — không có ghi chú luật.
- Popup "Lịch sử chơi": mã dòng đề xuất `TU` (THIET-KE-SLOT-CC30 Q13).

### 2.14 Tật của client (ảnh hưởng server)

1. Config sai thang cược, hũ thử, bảng trả (§2.1, §2.7, §2.3) ⇒ server luôn gửi `mb`, `eData`.
2. Rồng chỉ thay cuộn 1, 3 (§2.5) ⇒ vị trí tính năng 2 cố định 6, 8, 16, 18.
3. Thần thú 1–3 vẽ trước rơi tầng ⇒ khung `fr` 1–3 chỉ sau khung không `pl` (§2.6.3). Thần thú 4 lần đầu chỉ vẽ trước rơi tầng khi thần thú trước là 3
   (`"3" === lastActiveFeature`, FGW9:50) — luôn đúng vì thứ tự 1→4.
4. `jp` lượt thường bị bỏ qua; `jp` bước `fg` đọc phần tử đầu (§2.7).
5. `_updateValueJP` truyền `{value}` mà UI đòi `{jpType, jpValue}` (FGW9:40-45 so cc-common `r011/UIManager.ts:371-375`) ⇒ không làm gì; ô hũ đứng tới
   `_resumeJackpot` — vô hại, server nên đẩy `jud` mầm mới sau lần nổ.
6. `DIR9` xoá `eData` trước lớp cha ⇒ không có cấu hình thắng lớn từ server (§2.8, §2.9).
7. `paylines` lịch sử là chuỗi `List.toString`, `configFeature` bắt buộc, `dn` bắt buộc (§2.12).
8. Chu Tước bỏ qua ô đang là `K` khi đổi (REEL:133) — đúng luật (Wild không phải ký hiệu thường).
9. `uf` so `4 ===` (số) ở `TT:r007/SlotTableFeature9948.ts:79` ⇒ gửi số, không gửi chuỗi; `rf` cũng số. `isF`/`isT` chuỗi `"T"`/`"F"` (MKM).
10. Khoá riêng `wf wst uf fr rf` được **chép** sang tên dài, không xoá khoá gốc (TTDS:95-107); không trùng khoá MKM (MKM có `fg` → `freeGame`,
    không dùng ở bản này).

### 2.15 Đối chiếu bản ghi (TD)

Làn viết một bộ kiểm (Python, ngoài repo; bước B dựng lại thành bài C#) chạy trên cả 23 khung: (a) tìm cụm theo §2.3 và so **tập ô + thứ tự** với `pl`;
(b) tiền mỗi dòng theo bảng §2.3 × giá xu; (c) `wst` cộng dồn; (d) trọng lực §2.2 giữa mọi cặp khung (rơi theo `pl` khung trước, hoặc xoá ô thường với
`fr` 1, hoặc chỉ đổi các ô của `positionList` với `fr` 2, 3); (e) Chu Tước chỉ đổi ô thường. Kết quả: **23/23 khung khớp mọi mục.**

Phiên 0 (`bId "30"`, 10.000, giá xu 500):

| Khung | `v` | Nội dung | Luật giải thích |
|---|---|---|---|
| `s0f0` :12 | 1 | `pl` T×7 (có `K` ở 1) = 40 xu ⇒ 20.000; `wst` 7; `fRe` 1; `isF "F"` | cụm §2.3; thắng ⇒ còn một bước rơi |
| `s0f1` :84 | 2 | rơi cột 0 (5 ô) + 2 ô cột 1; không cụm; `isF "T"`, `wat` 20.000 | §2.2; hết chuỗi |

Phiên 1 (`bId "40"`, 20.000, giá xu 1.000):

| Khung | `v` | Nội dung | Luật giải thích |
|---|---|---|---|
| `s1f0` :155 | 1 | 4 cụm T5, Z8, X8, 2×9 (Wild 6, 8, 16, 18 dùng chung) = 187.000; `wst` 30 ⇒ `wf` 2; `fRe` 3 | 1 bước rơi + 2 thần thú chờ |
| `s1f1` :231 | 2 | rơi cả 25 ô; không cụm; `uf` 1; `fRe` 2 | bàn ổn định ⇒ báo Huyền Vũ |
| `s1f2` :293 | 3 | `fr "1;2, 3, 4, 5"`: xoá 12 ô thường, rơi, điền; không cụm; `uf` 2; `fRe` 1 | rùa §2.5; còn rồng chờ |
| `s1f3` :356 | 4 | `fr "2;6, 8, 16, 18"`: 4 ô thành `K`; cụm T7, Y13, X7, Z4 = 520.000; `wst` 61 ⇒ `wf` 3; `fRe` 2; `fa` 520.000 | rồng; 1 rơi + hổ chờ |
| `s1f4` :424 | 5 | rơi 25 ô (bàn cờ Z); không cụm; `uf` 3; `fRe` 1 | ổn định ⇒ báo Bạch Hổ |
| `s1f5` :488 | 6 | `fr "3;0,2,…,24"`: 13 ô chẵn thành `K`; Z×25 = 15.000 xu ⇒ 15.000.000; `wst` 86 ⇒ `wf` 4; `fRe` 2 | hổ chọn `K`; 1 rơi + phượng chờ |
| `s1f6` :553 | 7 | rơi 25 ô; không cụm; `uf` 4; `fRe` 1 | ổn định ⇒ báo Chu Tước |
| `s1f7` :617 | 8 | `fr "4;T, X, Y, Z, K"`, `mx0` = `mx`; bàn `s1f6` đổi 2→Z 3→T 4→K 5→Y; Z9, Y13, T9 = 660.000; `fRe` 1 | phượng lần đầu, vẽ trước rơi (không có rơi) |
| `s1f8` :713 | 9 | rơi 25; `mx0` có 2, 4, 5 ⇒ 2→X 4→X 5→K; T4, X16, Z5 = 450.000 | rơi rồi đổi |
| `s1f9` :809 | 10 | rơi 25; 4→K; Z12, Y10 (chung 5 Wild) = 600.000 | |
| `s1f10` :904 | 11 | rơi 17 ô (cột 0, 1, 3, 4 giữ T X ở hàng 3–4); 2, 3, 5→X, 4→Z; X17, Z4, T6 = 460.000 | trọng lực §2.2 |
| `s1f11` :1000 | 12 | 2, 3→X; Z4, X17, T4 = 440.000 | |
| `s1f12` :1096 | 13 | 2→T 4→Y 5→Z; T8, Z5, Z4, X4, Y4 = 155.000 | hai cụm Z rời |
| `s1f13` :1194 | 14 | 2→T 3→Z 4, 5→X; Z5, X9, T9 = 180.000 | |
| `s1f14` :1290 | 15 | rơi 21; 2→T 3→Y 4→Z 5→T; T4, T4, Y5, Z5, Z4, X5 = 145.000 | |
| `s1f15` :1389 | 16 | 2→Y 3→X; Z4, X13, Y4, T4 = 360.000 | |
| `s1f16` :1486 | 17 | 4→T; T5, Z8, Y5 = 150.000; `wst` 334 | |
| `s1f17` :1582 | 18 | rơi 17; 5→Y, 2/3/4→T; Y5, T16, X6 = 365.000; `wst` 361 ⇒ `jp ["9966_4_GRAND;2.00002E7"]`; `wat` 39.672.200 | §2.7: vượt 350 ⇒ nổ cả hũ mức 4 |
| `s1f18` :1681 | 19 | 3, 4→Y; Y20, Z5 = 1.040.000; `wst` 386; không `jp` | chơi tiếp sau hũ (IMG 8) |
| `s1f19` :1774 | 20 | rơi 25; 3→X 2→Z; không cụm; `isF "T"`; `wat` 40.712.200 = 187.000 + `fa` 20.525.000 + hũ 20.000.200 | khung cuối |

Phiên 2 (`s2f0` :1870): `bId "40"`, không thắng: không `pl`/`wst`/`wat`/`fRe`, `isF "T"`, `pro "0;0"`, `isFinishedTutorial: true`; `trialJpl` mức 4 +200.

Chưa giải thích được từ TD: cách server cũ **rút** bàn, ô mới, ký hiệu của Bạch Hổ, đích của Chu Tước (TD là kịch bản dàn sẵn — mọi bàn quá đẹp để là
ngẫu nhiên); trường 3–5 của `scroll`; ý nghĩa `betIds` lịch sử hũ.

### 2.16 Sửa so với HOP-DONG-SLOT-CC30 §15.3 (khảo sát cũ)

- ✅ Đúng: 5×5 cụm ≥ 4 kề ngang/dọc; mỗi bước một `fg` `s` 2, `fRe` do server; `pl` 4 trường; ngưỡng 10/30/50/70/350, mặc định client 500 (nhưng mặc định
  nằm ở PBF:74-109, DIR9:32-36 chỉ chuyển tiếp); khoá riêng `wf wst uf fr rf`; 8 mức, tổng = 20 × giá xu; `JPA` cần `dn`.
- ✏️ Sửa/thêm: (1) thanh đếm **biểu tượng trong cụm, Wild đếm lại ở mỗi cụm**, không phải số ô nổ; (2) `fg` gồm **bước rơi và bước thần thú**, nhịp
  "bàn ổn định ⇒ `uf` ⇒ bước thần thú" (§2.6); (3) `eData` lúc vào = `"1;10,2;30,3;50,4;70,5;350"` và **`bw` không dùng được** (DIR9 xoá `eData`);
  (4) hũ: mầm 1.000 × tổng cược, góp 1 %, `jp` đọc phần tử **đầu**, chỉ ở khung `s` 2; (5) thắng lớn 10×, client tự tính; (6) chi tiết lịch sử `size=4`,
  `paylines` là chuỗi, `configFeature` bắt buộc, không gọi Summary; (7) rồng chỉ cuộn 2, 4; Bạch Hổ đặt **một ký hiệu đặc biệt ngẫu nhiên** (TD: `K`),
  không phải "đổi nhiều biểu tượng" tuỳ ý; Chu Tước chạy **mọi bước tới hết phiên**; (8) chơi thử phát **3** phiên TD (không phải 5).

### 2.17 Chưa có nguồn (server / chủ dự án phải quyết)

1. Trọng số ký hiệu khi rút bàn và khi điền ô mới (cả tỉ lệ `K`), RTP, trần số bước một phiên.
2. Bạch Hổ: rút ký hiệu từ tập nào (`T X Y Z K`?) và trọng số (TD chọn `K`; IMG 6 "biểu tượng đặc biệt được chọn ngẫu nhiên").
3. Chu Tước: giữ "mỗi loại thường ⇒ một loại đích mỗi bước" như TD (13/13 khung) hay mỗi ô rút riêng; tập đích có `K` (TD có) và trọng số.
4. Huyền Vũ: `symbolList` luôn `"2, 3, 4, 5"` (đề xuất) hay chỉ các loại có trên bàn.
5. Cụm chỉ toàn `K` (≥ 4 Wild không kèm ký hiệu thật) có trả / có tính vào thanh không — bảng trả không có hàng Wild. Cụm 1 ký hiệu thật + 3 `K`
   (đề xuất: hợp lệ theo luật "Wild thay thế tất cả").
6. Hũ: xác nhận mầm 1.000 × tổng cược và góp 1 % (từ `trialJpl` chơi thử, chưa chắc bằng chế độ thật); trần hũ; ai bù mầm khi nổ.
7. `betIds` của lịch sử hũ chỉ 6/8 mức — lọc hay bỏ qua.
8. Cần gạt admin cho bản này (sandbox, được phép): đặt kết quả lượt kế (vd. "mở đủ 4 thần thú", "nổ hũ", "không thắng"), auto thua — dạng lệnh và cách
   ép chuỗi đạt 350.
9. Trường 3–5 của mục `scroll` lịch sử.
10. Mã dòng lịch sử hồ sơ (`TU` theo THIET-KE Q13).

## 3. Santa Hậu Đậu (431, `"9780"`)

### 3.0 Viết tắt

Đường dẫn `file:dòng` tính từ `Client/assets/`. Viết tắt (ngoài GSS, MKM, DIR, SD, SGW, DS, BD, JPC của HOP-DONG):

| Viết tắt | Tệp |
|---|---|
| SA: | `cc30-the-xmas-bag-9780/_restored_scripts/` |
| SACFG / SADS / SADIR | `SA:r001/Config9780.ts` / `SA:r001/DataStore9780.ts` / `SA:r001/Director9780.ts` |
| SASD / SAGW | `SA:r001/SlotDirectorCascade9780.ts` / `SA:r001/SlotGameWriterCascade9780.ts` |
| SAND / SANW | `SA:r001/NormalDirectorCascade9780.ts` / `SA:r001/NormalGameWriter9780.ts` |
| SAFD / SAFW | `SA:r001/FreeDirectorCascade9780.ts` / `SA:r001/FreeGameWriter9780.ts` |
| SAREEL | `SA:r006/SlotReel9780.ts` |
| DSC / SDC / SGWC | `cc-common/_restored_scripts/r014/DataStoreCascade.ts` / `r015/SlotDirectorCascade.ts` / `r015/SlotGameWriterCascade.ts` |
| UIM / BET / BFP | `cc-common/_restored_scripts/r011/UIManager.ts` / `r006/Bet.ts` / `r013/BuyFeaturePopup.ts` |
| SAT kN | `cc30-the-xmas-bag-9780/data/tutorial/TutorialData9780.json`, phiên 0, khung N (dòng bắt đầu: k0 :4 · k1 :94 · k2 :172 · k3 :239 · k4 :320 · k5 :407 · k6 :468 · k7 :549 · k8 :642 · k9 :724 · k10 :793 · k11 :862 · k12 :946) — **1 phiên, 13 khung**, chơi thử, `bId "40"` |
| SAIMG n | `cc30-the-xmas-bag-9780/data/sprites/9780_Info/9780_Info_n.png` (6 trang luật) |

`TutorialStep9780.json` chỉ có 2 bước (`_activeBet false`, `_spinClick`) — không mang dữ liệu khung.

### 3.1 Lệnh, chế độ, cược

- Lệnh lên: `jg`, `ng` (lượt thường **và mua tính năng**), `fg` (mỗi lượt miễn phí), **`rg`** (mỗi bước rơi tầng, thân rỗng `{}`), thử `ngt`
  `fgt` `rgt`, `lgt`, `glt` (GSS:316-334, 462-531, 998-1006; DIR:229-250 — `RespinGame` ⇒ `triggerRespinRequest`). Không `fo`, `mg`, `gg`,
  `lng`. `rg` chờ 5 s rồi PANIC như lệnh game khác (GSS:98-104).
- `HAS_GAME_EVENT: false` ⇒ `jg` (không `jge`); `SERVER_VERSION: ""` ⇒ lệnh lên mang `v: ""` (SACFG:247-248; DIR:192; GSS:739-750; cổng không kiểm).
- Chế độ trên dây (`s`, `ss`; MKM:304, 409): lượt thường `s 1 ss 1` (SAT k0); lượt miễn phí `s 2 ss 2` (k1, k2, k4, k5, k7, k8, k9, k12);
  bước rơi tầng trong miễn phí `s 8 ss 82` (k3, k6, k10, k11). Bước rơi tầng ở lượt thường: **chưa có mẫu** — đề xuất `s 8 ss 81` (lý do §3.3.6).
- `fm` (`"1:2"`, `"1:2:82"`), `rta`, `bt`, `rt`: client **không đọc** (grep `SA:` và `cc-common` r007/r011/r014/r015: 0 chỗ) — gửi như bản ghi
  hoặc bỏ.
- **Cược** (SAIMG 6; SACFG:27-39; `SA:r001/Bet9780.ts:35-40`): tổng cược = giá xu × 20 (`TOTAL_BET_CREDIT` 20); giá xu 50 · 100 · 250 · 500 ·
  1.000 · 2.500 · 5.000 · 10.000 · 25.000 · 50.000 ⇒ **10 mức tổng cược 1.000 … 1.000.000**. Nhãn cược của client hiện tổng/20 (Bet9780.ts:37).
  - 🔴 `BETS` trong Config chỉ 6 mức `500, 1e3, 5e3, 1e4, 5e4, 5e5` — **sai so với ảnh**, chỉ mức 4 (10.000) trùng ⇒ server phải gửi `mb`.
    Bằng chứng mức 4 = tổng 10.000: SAT k0 ví 99.990.000 (−10.000), giá xu trong `pl` = 500 (k2 `10000/20`).
  - Khoá mức = **ký tự đầu** (DIR:404-416) ⇒ mức thứ 10 phải là khoá `"a"` (khớp `"9780_a_GRAND"` trong `DEFAULT_TRIAL_JACKPOT`, SACFG:41-52, và
    `trialJpl` SAT k0). Thứ tự `"1"…"9","a"` đúng với `Object.keys` (BET:243-253). Đề xuất `mb` =
    `"1;1000,2;2000,3;5000,4;10000,5;20000,6;50000,7;100000,8;200000,9;500000,a;1000000"` (mầm hũ SACFG:41-52 = đúng 500 × các số này).
  - `bId` = `betKey + extraKey` (BD:76-78): lượt thường luôn `"<k>0"` (`EXTRA_BETS {0:1}`, SACFG:35-38); **`"<k><chỉ số mua>"` = mua tính năng** (§3.8).
    Tổng cược = `mb[k] × eb[extra]` (BD:68-70).

### 3.2 Lưới, ký hiệu, cách thắng, bảng trả

- **5 cột × 4 hàng, 1024 cách** (SAIMG 6; `TABLE_FORMAT [4,4,4,4,4]`, SACFG:119-123; `PAY_LINE_ALLWAYS true`, SACFG:183). `mx` 20 ô **theo cột**:
  cột `c` = `mx[4c..4c+3]`, **hàng 0 ở trên** — `parseElfOrMul`/`parseInstantCash`/`parseTraceWay` lấy `col = ⌊i/4⌋`, `row = i mod 4`
  (SADS:269-307, 420-434); hàng 0 ở trên chứng minh bằng trọng lực ở SAT k2→k3 (§3.17).
- Luật đọc (SAIMG 6): từ cột 1, liên tiếp trái → phải, mỗi tổ hợp chỉ trả giá trị cao nhất; ví dụ in `(1×1×2) × 20 = 40 xu`; tổng thắng = giá xu × tổng xu.
- Ký hiệu (ảnh `cc30-the-xmas-bag-9780/data/sprites/9780_StaticSymbols/9780_<mã>.png`; bảng trả SAIMG 5, xu cho 3/4/5):

| Mã | Hình | 3 / 4 / 5 | Kiểm bằng bản ghi |
|---|---|---|---|
| `2` | quả cầu tuyết | 20 / 40 / 100 | k2 `2;…;3;1;20` |
| `3` | vòng hoa chuông | 15 / 30 / 60 | k2 `3;…;4;1;30` |
| `4` | kẹo gậy | 10 / 20 / 40 | k9 `4;…;3;1;10` |
| `5` | bánh gừng | 8 / 15 / 30 | k9 `5;…;4;1;15` |
| `6` | quả châu xanh | 5 / 10 / 15 | — |
| `7`, `8` | A, K | 2 / 5 / 8 | k10 `7;…;3;1;2` |
| `9`, `B`, `C` | Q, J, 10 | 1 / 2 / 5 | k10 `9;…;3;1;1` |
| `K` | Wild (Santa chữ WILD) | — | thay mọi ký hiệu **trừ** Scatter, Santa, Elf (SAIMG 5) |
| `A` | Scatter "Dear Santa" | — | k0 |
| `R1` | Santa (tặng quà) | không trả (SAIMG 1) | k4, k7 |
| `R2` | Elf (hệ số) | không trả (SAIMG 1) | k5 |
| `R3` | quà xu vàng | tiền | k4, k7 |
| `R4` | quà tuần lộc (tiền hoặc hệ số) | tiền / ×N | k4, k7 |
| `JP` | quà Tuần Lộc Mũi Đỏ = hũ | hũ | k7 |

  - `R5` (hộp quà), `R2_Lost`, `R4_Red` chỉ là hình của client (`SA:r006/SlotTableFeature9780.ts:363`; `SA:r006/SlotSymbol9780.ts:153`) — server **không** gửi.
  - 🔴 `PAY_TABLE` ở SACFG:67-78 là bản mẫu chép từ `cc-common/_restored_scripts/r005/Config9000.ts:61` (mã 22…66 của Na Tra), không khớp ảnh, không
    chỗ nào trong `SA:` đọc nó.
  - Dải cuộn hiển thị (SACFG:170-171): 6 danh sách cho 5 cột; danh sách đầu không có `K` ⇒ gợi ý Wild không ở cột 1 (không có ảnh nói rõ).
- **`pl`** (MKM:50; DSC:66-79): `"<mã>;<tiền>;<số cột>;<số cách>;<xu>;<hệ số>"`, vd `"2;10000.0000;3;1;20;1.0"`. Client đọc trường 1 (tiền,
  cộng vào `payLinesAmount`, SADS:149-156, 182-188), trường 2 (`symbolCount`, dùng ở lịch sử), trường 3 (`payableSymbol`), và **gọi
  `r[4].split("|")`** (DSC:75) ⇒ 🔴 `pl` phải có **≥ 5 trường**, nếu không client ném TypeError. Trường 5 (`1.0`) không đọc.
  - Tiền = cách × xu × giá xu (× hệ số dòng): k2 20 × 500 = 10.000; k10 1 × 500 = 500. Mọi dòng bản ghi có 1 cách ⇒ trường "xu" là xu của **một**
    cách hay đã nhân số cách **chưa kiểm được** ở Santa (Na Tra: xu một cách, HOP-DONG-SLOT-CC30 §5).
- `tw` (`traceWay`) = chỉ số các ô của tổ hợp thắng, cách `,` (SADS:61; DSC:50-64); `ctw` (`currentTraceWay`) = các ô thắng client tô **ngay sau
  khi rơi** (`posPreWin`, SADS:92-97; SASD:826-840). Bản ghi: `ctw` = `tw` ở cả ba khung thắng (k2, k9, k10).

### 3.3 Rơi tầng (cascade) — `rg`

#### 3.3.1 Một lượt = một chuỗi bước

- Khung có **`rRe: 1`** (`respinGameRemain`, MKM:415) ⇒ client gửi `rg` **ngay**, rồi mới chạy hoạt cảnh nổ/rơi và **đợi** khung `rg` (SGWC:121-128;
  SAGW:573-580; SAFW:293-300; SDC:47-53, 129-147). Khung `rg` trả lưới mới; nếu còn nổ thì lại có `rRe: 1`. Khung cuối của chuỗi **không có `rRe`**.
- `rRe` đặt khi **có ô phải bỏ**: tổ hợp thắng (`tw`, k2, k9, k10) **hoặc** Elf trên lưới (`eMP*`, k5 — không thắng gì vẫn rơi). SAIMG 1: "Cascade sẽ kết
  thúc khi không còn tổ hợp thắng nào".
- Ô bị bỏ ở một bước: `tw` nếu không có Elf; **có Elf thì client lấy vị trí Elf thay cho `tw`** (SANW:227; SAFW:159) ⇒ 🔴 server **không** gửi Elf và
  tổ hợp thắng trong cùng một khung (client sẽ nổ ô thắng nhưng chỉ rơi ở ô Elf). Thứ tự: **Elf trước** — số của một Elf chỉ lấy từ `eMP*` của
  khung nó rơi xuống (`SA:r006/SlotReel9780.ts:65-69` qua `getMatrixElf`, SADS:75, 134), và lịch sử bỏ mọi đường thắng khi lưới có `R2`
  (`SA:r004/SlotBetTableHistoryDetail9780.ts:71`) ⇒ lưới có Elf phải là bước Elf (soát 2026-11-19; trước đó ghi "chưa có nguồn").
- Wild `K` trong tổ hợp thắng nằm trong `tw` và nổ theo (hoạt cảnh `Win` rồi `Disappear` của `K`, `SA:r006/SlotSymbolPayline9780.ts:121`).

#### 3.3.2 Lưới sau khi rơi — phải đúng trọng lực

- Client **không** đổi ký hiệu của ô còn lại: mỗi ô còn lại tụt xuống đúng số ô trống bên dưới nó, chỉ các ô **mới** (đầu cột) lấy ký hiệu từ lưới của
  khung `rg` (`SAREEL:123-226`, `CHANGE_TO_SYMBOL` chỉ cho ô `isRestored`, :206; lưới mới nạp ở `SAREEL:106-109` qua `SA:r006/SlotTableCascade9780.ts:35-37`).
- ⇒ 🔴 lưới khung `rg` phải bằng: mỗi cột, ô còn lại giữ thứ tự và dồn xuống đáy, ô mới lấp từ hàng 0. Sai luật ⇒ màn hình khác dữ liệu (đường thắng tô nhầm
  ô). Bản ghi đúng luật này ở cả 4 khung rơi (§3.17).

#### 3.3.3 Khoá của bước

| Ô | Nghĩa | Nguồn |
|---|---|---|
| `mx` | lưới **trước** khi nổ ở khung có `rRe`; lưới sau khi rơi ở khung `rg` | SAT k2/k3 |
| `tw`, `ctw` | §3.2 | SADS:61, 92-97 |
| `pl` | dòng thắng của **riêng bước này** | k2, k9, k10 |
| `wa` | tiền **thêm** ở bước này (§3.6); bước không thắng: không có `wa` | k3, k6 |
| `cfa` (miễn phí, MKM:424 `totalFreeSpinWinAmount`) / `cna` (thường, `currentNormalReSpinAmount`, SADS:384) | cộng dồn của lượt tới bước này (§3.6) | k2-k3, k9-k11; SANW:197-205 |
| `wat` | cả phiên, gồm hũ | mọi khung |
| `rRe` | 1 = còn rơi | k2, k5, k9, k10 |
| `rta` | đếm số khung có `rRe` trong cả phiên (1, 2, 3, 4) — client không đọc | k2…k12 |
| `mx0F` / `mx0N` | **chỉ ở khung cuối của chuỗi** (khung không `rRe`): lưới có Santa trước khi mở quà; không Santa thì = `mx` | k1, k3, k4, k6, k7, k8, k11, k12 có; k2, k5, k9, k10 không |

#### 3.3.4 Client làm gì ở bước cuối

- Santa và quà, Elf bay vào tổng, `fg` (vào miễn phí), cộng tiền thắng: **chỉ ở khung không còn `rRe`** (SANW:242 `!l && i || (…)`; SAFW:174 `o || (…)`;
  SAFD:110-119 — còn `rRe` thì `_checkGameRestart` gửi `rg`). ⇒ `fg`, tăng `fRe`, quà, hệ số Elf cuối: đặt ở khung cuối.

#### 3.3.5 Hai Scatter trong lúc rơi

- Lưới sau rơi có **đúng 2** `A` ⇒ client chạy hoạt cảnh "sắp vào" (rơi phần dưới trước, chờ 2 s, rồi rơi phần trên) (SASD:800-809, 826-840; SAGW:957-1003).
  Chỉ là hình — Scatter không nổ, ở lại qua các bước, đếm ở bước cuối.

#### 3.3.6 Lượt thường có rơi (không có mẫu)

- Đường mã như miễn phí: SANW:160-312 đọc `rRe`, `tw`, `mx0N`, `cna`, `eMPN`, `eMN`, `iCN`, `iNA`, `mulN`, `bwa`, `fg`.
- `ss` của khung `rg` ở lượt thường: client chơi không kiểm (SAND:44-58). Lịch sử thì kiểm: `ss` (hay `subState`) **chứa chữ số `1`** ⇒ "thường",
  không chứa ⇒ "miễn phí" (`SA:r004/SlotBetHistoryDetail9780.ts:296`; `SA:r004/SlotBetTableHistoryDetail9780.ts:62-63, 84`); `DataStore` coi là miễn phí khi
  `ss == 82` hoặc `s == 2` (SADS:62). ⇒ đề xuất `s 8 ss 81` (HOP-DONG-SLOT-CC30 §15.6 cũ ghi 81 nhưng nguồn dẫn là `SlotDirectorCascade.ts:51`, dòng đó không có số 81).

### 3.4 Santa, quà, xe trượt tuyết

#### 3.4.1 Santa `R1` đổi ô thành quà

- Ô quà = với mỗi Santa ở `(c, r)` trong `mx0F`/`mx0N`: **mọi ô cột `c` từ hàng 0 tới hàng `r`, gồm cả ô Santa** (`collectPosGiftNeedChange`,
  SADS:250-260; Santa bay lên đỉnh cột và rắc quà, `SA:r006/SlotTableFeature9780.ts:138-170`; SAIMG 2). Ô dưới Santa giữ nguyên.
- `mx` (cùng khung) mang ký hiệu quà ở đúng các ô đó: `R3` xu vàng, `R4` tuần lộc, `JP` hũ (SADS:63, 75, 134; SAT k4, k7).
- Loại quà của ô do **danh sách** quyết, xét theo thứ tự hệ số → tiền → hũ (`mergeGift`, SADS:190-220):
  - `mulF`/`mulN` `"<ô>:<hệ số>,…"` (SADS:290-307) ⇒ tuần lộc hệ số (client đặt hình `R4`);
  - `iCF`/`iCN` `"<ô>:<tiền>,…"` (SADS:269-288; số thập phân được, `parseFloat`) ⇒ quà tiền, hình theo `mx`: `R3` = xu vàng, `R4` = tuần lộc tiền
    (`SA:r006/SlotTableFeature9780.ts:266`);
  - ô `JP` trong `mx` **và** khung có `jp` ⇒ hũ (SADS:75 chỉ gom `posJP` khi có `jp`).
  - 🔴 Mỗi ô quà phải nằm trong đúng một nhóm; ô quà không thuộc nhóm nào không có loại (mở ra trống).
- Luật quà (SAIMG 2): mỗi hộp ngẫu nhiên 1 trong 3 — xu vàng **×0,1 tới ×8 tổng cược**; tuần lộc tiền **tới ×12 tổng cược**; tuần lộc **hệ số tới ×5**, nhân
  giá trị các quà tiền (xu vàng hoặc tuần lộc tiền).
  - Bản ghi (tổng 10.000): xu vàng 1.000 / 2.000 / 3.000 / 5.000 (×0,1–×0,5); tuần lộc tiền 100.000 / 120.000 (×10, ×12); hệ số ×5, ×2.
- **Tiền quà của lượt** = Σ tiền quà × **Π** mọi hệ số tuần lộc (client nhân lần lượt: SADS:66-73, 137-144; SAGW:292-358) = `iFA`/`iNA`
  (k4: 238.000 × 5 = 1.190.000; k7: 105.000 × 2 = 210.000). Nhiều hệ số cộng hay nhân: client nhân (tích) — chưa có mẫu 2 hệ số.
- Ở miễn phí client dùng tổng **tự tính** (`instantCashFreeTotal`, SAFW:115) — `iFA` không đọc; ở thường dùng `iNA` của server (SANW:180). Gửi cả hai cho khớp.
- 🔴 Hai Santa cùng một cột: client gom ô trùng (không lọc, SADS:250-260) và xe trượt tuyết chỉ tìm một Santa mỗi cột
  (`SA:r008/SantaSnowMobile9780.ts:150-153`) ⇒ server giữ **tối đa một `R1` mỗi cột**. Bản ghi: k4, k7 mỗi Santa một cột.
- Hiệu ứng "quà mạnh" (rung, đỏ, giả sắp nổ hũ) do client tự quyết theo ngưỡng (`isStrong`: tiền ≥ `RATE_LUXURY_INSTANT_CASH` × tổng cược hoặc hệ số
  ≥ `RATE_LUXURY_MULTIPLIER`; SADS:196-218; SAGW:491-514; SAND:75-90 với `Math.random()`) — chỉ hình, không ảnh hưởng tiền. Ngưỡng mặc định 15× / ×5
  (SACFG:57-59), server đè được qua `gp:` (§3.11). ⚠️ 15× lớn hơn mức tối đa trên ảnh (12×) ⇒ với mặc định, quà tiền không bao giờ "mạnh".

#### 3.4.2 Xe trượt tuyết — `sMP` (chỉ miễn phí)

- `sMP` (`snowMobilePosition`, SADS:395) = chỉ số các Santa do **xe trượt tuyết thả**, cách bằng **`:`** (`"5:8:18"`, SADS:112-125; SAT k7). Client ẩn các `R1` đó
  trên lưới (SAREEL:71-73), chạy cảnh xe (≈ 7,5 s, SAFW:24-42; `SA:r008/SantaSnowMobile9780.ts:69-83`), thả Santa xuống, thêm vài Santa "giả" rơi trượt ở
  các cột khác do client tự chọn (SADS:76-90).
- Lượt thường không có cảnh xe (`addScriptSnowMobile` rỗng, SAGW:33-35) ⇒ `sMP` chỉ ở `s 2`. Santa thả vẫn phải có trong `mx0F`/`mx` như Santa thường.
- Nếu lượt có xe còn thắng/rơi: Santa của xe rơi theo các bước (`SantaSnowMobile9780.ts:128-148`) ⇒ gửi `sMP` **chỉ ở khung `fg`** (bước đầu); khung `rg`
  có `sMP` sẽ chạy lại cảnh xe (SAGW:77-80 chạy mỗi khung có `sMP`).
- SAIMG 3: "Thỉnh thoảng SANTA xuất hiện cùng cơn bão tuyết và gửi [Santa] lên ma trận. Có thể may mắn xuất hiện thêm hộp quà Tuần Lộc Mũi Đỏ" —
  hũ trong bản ghi đến từ đúng một lượt có xe (k7).

### 3.5 Elf `R2` và hệ số

- `eMPF`/`eMPN` `"<ô>:<hệ số>,…"` = các Elf trên lưới **của khung này** (SADS:290-307); client bỏ các ô này và cho rơi (§3.3.1).
- `eMF` (miễn phí) = **tổng cộng dồn từ đầu vòng** (k5: Elf ×3 và ×5 ⇒ `eMF 8`; k6…k12 giữ 8). SAIMG 3: "tích lũy vô hạn suốt Đêm Giáng Sinh".
- `eMN` (thường) = tổng Elf của **lượt này**; không mang sang vòng miễn phí (SAIMG 1). Không có mẫu.
- Hệ số mỗi Elf "tới x5" (SAIMG 1). Áp ở **bước cuối của mỗi lượt** lên cả tổng thắng của lượt (dòng + quà), **không** lên hũ (SAIMG 1, 4; §3.6).
- Client hiện hệ số: ở bước có Elf hiện **tích** các Elf của bước (`totalMulElf` = Π, SADS:63-65, 134-136; SAGW:1033-1035 →
  `SA:r008/MultiplierElfMgr9780.ts:59-61`); ở bước cuối hiện số server `eMF`/`eMN` (SAGW:667-716 → `MultiplierElfMgr9780.ts:63-66`). Hai Elf một bước
  (k5) ⇒ client thoáng hiện "x15" rồi "x:8" — tật §3.18.1.
- `eMF` chỉ có từ lúc có Elf đầu tiên (k1–k4 không có) ⇒ vắng = 0 = ×1.

### 3.6 Tiền của một lượt (đối chiếu từng số)

Một "lượt" = lượt trả tiền hoặc một lượt miễn phí, cùng mọi bước rơi của nó.

```
L  = Σ tiền dòng `pl` mọi bước của lượt
G  = (Σ iC) × Π mul            -- chỉ bước cuối; = iFA / iNA
E  = eMF (miễn phí, tích lũy) | eMN (thường, của lượt); E = 0 ⇒ ×1
cfa|cna ở bước giữa = L tới bước đó
cfa|cna ở bước cuối = (L + G) × max(1, E)
wa  (mỗi bước)      = cfa|cna bước này − cfa|cna bước trước của cùng lượt   (vắng khi = 0)
bwa                  = cfa|cna bước cuối, khi ≥ bw[0] × tổng cược (mặc định 20, DS:48)
wat                  = Σ wa của cả phiên + hũ
```

| Khung | L | G | E | `cfa` | `wa` | `wat` |
|---|---|---|---|---|---|---|
| k2 → k3 | 25.000 | 0 | 0 | 25.000 → 25.000 | 25.000 / — | 25.000 |
| k4 | 0 | 238.000 × 5 | 0 | 1.190.000 | 1.190.000 (`bwa`, 119×, `wt SUPER`) | 1.215.000 |
| k7 | 0 | 105.000 × 2 | 8 | 1.680.000 | 1.680.000 (`bwa`, 168×) | 1.215.000 + 1.680.000 + hũ 5.000.100 = 7.895.100 |
| k9 → k10 → k11 | 12.500 + 1.500 | 0 | 8 | 12.500 → 14.000 → **112.000** | 12.500 / 1.500 / **98.000** | 7.907.600 → 7.909.100 → 8.007.100 |

- Khung cuối k11 không có dòng thắng mà có `wa 98.000` = phần Elf nhân thêm (14.000 × 8 − 14.000). Client cần đúng dạng này: `_checkUpdateWinAmount` lấy
  `cfa / E` làm số "trước nhân" và đếm từ đó lên `cfa` (SASD:583-608).
- Nhãn "thắng" dưới bàn hiện `wat` (SGWC:170-176; SAGW:874-880).

### 3.7 Vòng miễn phí "Đêm Giáng Sinh"

- **3 Scatter ⇒ 8 lượt** (SAIMG 3; k0: `A` ở ô 1, 9, 17 = cột 1, 3, 5 ⇒ `fg 8, fRe 8, fta 8`). Khung vào: `s 1`, `isF "F"`, `fg` = số lượt, `fRe`, `fta`;
  `fg` chỉ có tác dụng ở **khung cuối** của chuỗi (SANW:242, 259-282). 4–5 Scatter: ảnh chỉ ghi "Đủ 3 Scatter" — chưa có nguồn.
- Client vào chế độ miễn phí (`IntroFreeGame`, SANW:314-361), đặt số lượt = `fRe > 0 ? fRe : fg` (SAFD:54, 84-91) và tự quay: mỗi lượt một `fg`.
- Mỗi khung miễn phí: `fRe` = số còn lại **sau** lượt này, giữ nguyên qua các bước rơi (k10, k11 vẫn `fRe 1`); `fta` = tổng.
- **+5 lượt** khi 3 Scatter trong vòng (SAIMG 3): ở khung cuối của lượt, `fRe` lớn hơn số đếm của client ⇒ hoạt cảnh "+N" với N = hiệu (SAFW:243-270).
  ⇒ `fRe` mới = `fRe` cũ − 1 + 5; `fta` + 5 (đề xuất — không có mẫu).
- Tổng cược giữ nguyên trong vòng (SAIMG 6). Hệ số Elf `eMF` tích lũy cả vòng (§3.5).
- Khung cuối: `fRe` vắng (hoặc 0), `isF "T"` (k12) ⇒ bảng tổng `TotalWinPanel` với `wat` (gồm hũ, SAFW:227-241), về lượt thường.
- Khung rơi trong vòng: `FreeDirector` bỏ qua "dừng cuộn" khi `s == 8` (SAFD:121-129) ⇒ khung `rg` miễn phí **phải** `s 8`.

### 3.8 Mua tính năng

- **Bật**: `HAS_BUY_FEATURE: true` cứng (SACFG:264) ⇒ `_setupBuyConfig(eBet)` (DIR:339, 359-373): mỗi mục `"<k>;<giá>"` của `eb` có ký tự đầu `k > 0`
  là **một gói mua**, `buyFeatureConfig[k] = giá` (bội số **tổng cược**). Giá phải trả = `giá × tổng cược` (DS:213-216).
- **Một gói**: `BUY_ITEM_TITLE {1: "Mua 3 Scatter"}` (SACFG:265-267); nút "Mua" lấy khoá **đầu** của `buyFeatureConfig` (`SA:r002/BuyFeatureScene9780.ts:24-27`),
  luôn bỏ hộp xác nhận (:29-31). Ảnh popup: "MUA TÍNH NĂNG · VÒNG QUAY MIỄN PHÍ · TỔNG CƯỢC" (`data/sprites/9780_BuyFeature/9780_Title_BuyFeature.png`,
  `9780_Text_FreeSpin.png`, `9780_FrameBet_BuyFeature.png`). Popup có nút đổi mức cược (`BuyFeaturePopup9780.prefab:1736, 1748`) và cập nhật giá, khoá nút khi ví
  < giá (BFP:127-140).
- **Giá**: 🔴 **client không có số nào** — prefab chỉ có chữ mẫu `"Mua 6 Scatter"`, `"75000"` của game khác (`data/prefabs/buyFeature/BuyItem9780.prefab:98, 117`),
  bị `UPDATE_TITLE`/`UPDATE_COST_AMOUNT` ghi đè (BFP:69-90, 132-140). ⇒ chủ dự án chốt (§3.20).
- **`eb` bắt buộc có `"0;1"`**: `eb` thay cả bảng mức phụ (BD:38-47); thiếu khoá `0` thì `extraBetKey` lấy khoá đầu = `"1"` ⇒ mọi lượt thường thành lượt mua
  với tổng cược × giá. Mẫu: `eb = "0;1,1;<giá>"`. Giá đọc bằng `Number` ở gói mua (DIR:367) nhưng `parseInt` ở bảng mức phụ (DIR:411-413) — dùng số nguyên.
- **Lệnh**: `ng` (`client-normal-spin-request`, phiên mới `v 1`) với **`bId = betKey + "1"`** (`"41"`, mức 10 là `"a1"`) (SGW:608-649; SD:303-308; GSS:462-488).
  Client trừ giá khỏi nhãn ví và tạm dừng ví (SGW:618-631); ví không đủ ⇒ không gửi, hiện "không đủ tiền" (SGW:638-647).
- **Trả lời**: khung lượt thường bình thường (`s 1`). Client không có nhánh riêng cho lượt mua (SANW:160-312) ⇒ "Mua 3 Scatter" thành hiện thực chỉ khi khung có
  3 `A` trên lưới và `fg 8` ở bước cuối. Có được thắng / rơi / Santa trong lượt mua hay không, và lượt mua có góp hũ không: chưa có nguồn (§3.20).
- **Tắt được không**: không có cờ. Gửi `eb` không có khoá `> 0` ⇒ `buyFeatureConfig = {}`, nút vẫn hiện, bấm "Mua" ⇒ giá `NaN` ⇒ "không đủ tiền" (suy từ mã:
  BuyFeatureScene9780.ts:24-27, 39-43; DS:213-216; SGW:611-613, 638-647). **Vắng `eb`** ⇒ `buyFeatureConfig = null` ⇒ bấm "Mua" ném TypeError
  (`Object.keys(null)`, BuyFeatureScene9780.ts:25). ⇒ server luôn gửi `eb`; muốn tắt mua thì từ chối ở server (`bId` khác `"<k>0"`).
- **Chế độ thử**: vào thử thì nút mua bị tắt (UIM:431, 612-613), nhưng `enableBet` bật lại nút không kiểm chế độ (UIM:393-395) và `BuyFeatureScene9780.ts:33-44`
  có nhánh thử (quá `MAX_SPIN_TRIAL` 20 thì mời chơi thật) ⇒ client **có thể** gửi `ngt` với `bId` mua.
- **Lịch sử**: `metaData.eb` > 1 ⇒ ô "mua" hiện `totalBetAmount` (`SA:r004/SlotBetrSummaryHistory9780.ts:33-38`); cột cược hiện `totalBetAmount / eb`
  (`SA:r004/SlotBetCellHistory9780.ts:30-36`); ngưỡng quà mạnh ở chi tiết tính trên `totalBetAmount / eb` (`SA:r004/SlotBetTableHistoryDetail9780.ts:76-78`)
  ⇒ lượt mua: `totalBetAmount` = giá đã trả, `metaData.eb` = bội số mua; lượt thường `eb` = 1.

### 3.9 Hũ — một GRAND mỗi mức

- `JP_NAMES ["GRAND"]`, `JP_PREFIX_EVENT "9780_"` (SACFG:24-25) ⇒ **10 hũ** `"9780_<betKey>_GRAND"` (JPC:117-120). Khoá thiếu ⇒ client ẩn nhãn hũ (JPC:119, 132).
- **Mầm = 500 × tổng cược**: `DEFAULT_TRIAL_JACKPOT` 5e5 … 5e8 (SACFG:41-52) = 500 × (1.000 … 1.000.000).
- **Góp 1 % tổng cược** của lượt trả tiền: `trialJpl` mức 4 5.000.000 → 5.000.100 sau một lượt 10.000 (SAT k0); lượt miễn phí không góp (k1–k6 giữ 5.000.100).
- **Nổ**: chỉ trong vòng miễn phí (SAIMG 4; lượt thường không có nhánh hũ: SAND:75-90 chỉ mở quà thường), khi một ô quà là `JP` (§3.4.1). Trả **cả hũ**
  (k7 `jp ["9780_4_GRAND;5000100.0"]` = đúng số hũ lúc đó) rồi về mầm (`trialJpl` k7…k12 = 5.000.000). Không nhân hệ số nào (SAIMG 4).
- Khung nổ: `jp` = mảng `"khoá;tiền"`, client đọc phần tử **đầu** cho hoạt cảnh và cắt `slice(7)` lấy tên tầng (SAGW:55-69, 1297-1394; SADS:323-345).
  🔴 Có `jp` thì phải có ô `JP` trong `mx` ở một ô quà, và ngược lại (SAGW:534-548 tìm quà loại `jackpot`; SASD:187-203). Tiền hũ vào `wat`, không vào
  `wa`/`cfa`/`bwa` (k7).
- `jpAmt` (k7…k12 = 5.000.100): client chơi **không đọc** (SADS:57 bỏ); lịch sử đọc trong `metaDataDetail` (§3.15).
- Vào game: `jp` đối tượng 10 khoá (§3.11). Cập nhật: `jackpot-updated` như HOP-DONG-SLOT-CC30 §10. Kênh `presence-9780-notify` + `gCN` (GSS:872-873).

### 3.10 Thắng lớn

- Client hiện thắng lớn **chỉ khi khung có `bwa` > 0** (`isBigWin = bwa > 0`: SANW:206; SAFW:132) và dùng `bwa` làm số hiện (SAGW:718-797, 199-290); cấp
  (BIG / MEGA / SUPER) do client chọn theo `bigWinConfig` (mặc định `[20, 50, 80]` × tổng cược, DS:48; `SA:r002/WinEffect9780.ts:90, 276-282`).
- `wt` (MKM:328) **không đọc** ở Santa (grep `winType` trong `SA:` 0 chỗ). Bản ghi gửi `wt "SUPER"` cùng `bwa` ở k4 (119×), k7 (168×); k9–k11 (11,2×) không có.
- ⇒ server gửi `bwa` = `cfa`/`cna` bước cuối khi ≥ `bw[0]` × tổng cược (không gồm hũ); `wt` gửi kèm cho đủ.

### 3.11 Vào game — `jg` ⇒ `client-join-game-result`

| Ô | Bắt buộc | Nội dung | Nguồn |
|---|---|---|---|
| `exD.mb` | có | 10 mức tổng cược, khoá `"1"…"9","a"` (§3.1) | DIR:318, 324, 404-416 |
| `exD.eb` | **có** | `"0;1,1;<giá mua>"` (§3.8) | DIR:319, 339, 359-373 |
| 🔴 `exD.ec` | **có, là chuỗi** | `Director9780` gọi `ec.split("#")` không kiểm (SADIR:38-46, 48-58) — vắng ⇒ TypeError, vào game hỏng. Chỉ đoạn `v:<số>` được dùng (thêm `/v<số>` vào nhãn phiên bản, SADIR:60-79). Tối thiểu `""`. | SADIR:40, 44 |
| `exD.ed` (`eData`) | không | Có dấu `:` ⇒ 🔴 **phải** có đoạn `gp:` và đoạn đó **phải có dấu `,`**: `gp:<x>;<xu>,<…>;<hệ số>` ⇒ `RATE_LUXURY_INSTANT_CASH = xu / 20`, `RATE_LUXURY_MULTIPLIER` = số cuối đoạn sau dấu phẩy (SADIR:110-125; chạy **trước** `super._joinGameSuccess`, ném lỗi là hỏng cả lần vào). Đoạn `bw:<a>;<b>;<c>` (ngưỡng thắng lớn) tuỳ chọn (SADIR:93-108; DIR:342-357). Phần `<x>`, `<…>` client không đọc. Không gửi `ed` (hoặc không có `:`) ⇒ giữ 15× / ×5 và `[20,50,80]`. | SADIR:110-125 |
| `exD.metaDataUser` | không | vắng thì GSS tự điền ví | GSS:879 |
| `jp` | có | **đối tượng** 10 khoá `"9780_<k>_GRAND": tiền` | DIR:328; JPC:52-56, 117-120 |
| `gCN` | không | kênh hũ | GSS:872 |
| `<userId>` | không | phiên dở (§3.13) | GSS:877 |

### 3.12 Khoá riêng — bảng `_mapNewKeys` của Santa (SADS:380-404)

Client **chép thêm** tên dài, giữ khoá ngắn (không xoá) — gửi khoá ngắn. 17 khoá, không có trong MKM:

| Ngắn | Dài | Nghĩa | Dùng ở |
|---|---|---|---|
| `tw` | `traceWay` | ô nổ của bước | SADS:61; DSC:50-64 |
| `ctw` | `currentTraceWay` | ô thắng tô ngay sau rơi | SADS:92-97 |
| `cna` | `currentNormalReSpinAmount` | cộng dồn của lượt (thường) | SANW:40, 197-205 |
| `eMPN` / `eMPF` | `elfMulPosInNormal` / `elfMulPosInFree` | Elf của khung `"ô:hệ số,…"` | SADS:63, 134 |
| `eMN` / `eMF` | `elfMultiplierInNormal` / `elfMultiplierInFree` | tổng hệ số Elf (§3.5) | SANW:186; SAFW:121 |
| `iCN` / `iCF` | `instantCashNormal` / `instantCashFree` | quà tiền `"ô:tiền,…"` | SADS:66-73, 136-144 |
| `iNA` / `iFA` | `instantCashNormalWinAmount` / `instantCashFreeWinAmount` | tổng quà sau hệ số tuần lộc | SANW:180 (`iFA` không đọc) |
| `mulN` / `mulF` | `multiplierNormal` / `multiplierInFree` | tuần lộc hệ số `"ô:hệ số,…"` | SADS:63, 134 |
| `sMP` | `snowMobilePosition` | Santa do xe thả `"ô:ô:ô"` | SADS:75-91 |
| `mx0N` / `mx0F` | `normalGameMatrix0` / `freeGameMatrix0` | lưới bước cuối trước khi mở quà | SADS:63, 134 |
| `ra` | `reSpinWinAmount` | chỉ đọc lúc nối lại rồi bỏ (SANW:60, 149 → SAFD:29 không dùng) — nghĩa: chưa có nguồn | — |

Thêm: `DataStoreCascade` đổi `tWay` → `traceWay` (DSC:81-89) — Santa không dùng. MKM đã có `cfa`, `rRe`, `rMx`, `rLn`, `ss`, `nMx`, `fMx`, `nLn`.

### 3.13 Phiên dở khi vào lại

`<userId>` với `isF "F"` ⇒ `dataResume` (GSS:877) ⇒ `NormalGameWriter9780.makeScriptResume` (SANW:27-158) rồi (nếu miễn phí) `FreeDirectorCascade9780.ready`
(SAFD:26-76). Gửi trạng thái **sau khung cuối đã giao** (cùng `id`, cùng `v`, GSS:877):

- 🔴 `nMx` (lưới lượt trả tiền) **luôn có**: `_updateMatrix` đầu kịch bản (SANW:75-80) → `CHANGE_MATRIX` đọc `matrix[c]` không kiểm
  (`cc-common/_restored_scripts/r020/SlotTable.ts:104-107`).
- **Giữa chuỗi rơi ở lượt thường** (`rRe` 1, không miễn phí): `nMx` = lưới của khung cuối đã giao (có ô sắp nổ), `tw`, `ctw`, `eMPN` (nếu là bước Elf), `cna`,
  `eMN`, `wat`, `rRe 1`, tuỳ chọn `rLn` = `pl` của khung đó (client hiện tổng của nó, không có thì hiện `cna`, SANW:111-121) ⇒ client nổ, rơi, gửi `rg`
  (SANW:96-134).
- **Trong vòng miễn phí**: `fRe` (hoặc `fg` khi chưa quay lượt nào), `fta`, `cfa`, `eMF`, `wat`, `s 2`/`8`, `ss 2`/`82`; `fMx` = lưới lượt miễn phí cuối
  (vắng ⇒ coi là chưa quay lượt nào, SANW:65; SAFD:46). Giữa chuỗi rơi thêm `rRe 1`, `tw`, `ctw`, `eMPF`, tuỳ chọn `rLn` ⇒ `ResumeReSpin` gửi `rg`
  (SAFD:55-70; SAFW:44-88); không thì tự quay tiếp `fRe` lượt (SAFD:71).
- Không gửi `nMx`/`fMx` của khung ở giữa vòng như khung `fg` (Ông Đồ e2e bước J đã vỡ đúng chỗ này, HOP-DONG-SLOT-CC30 §18.7).
- Tật: kịch bản nối lại của Santa **không** đặt mức cược theo `bId` (thiếu `_updateBetId` mà khung chung có ở SGW:53-56) ⇒ nhãn cược hiện mức lưu trong máy
  (§3.18.4). Có phiên dở thì client khoá nút quay thường (SADIR:81-91).

### 3.14 Chơi thử

- `TRIAL_BET "4"`, `TRIAL_EXTRA_BET "0"` ⇒ `bId "40"`; ví thử `DEFAULT_TRIAL_WALLET` 200.000.000; hũ thử `DEFAULT_TRIAL_JACKPOT` 10 khoá (SACFG:41-55;
  UIM:435-448). Nhãn hũ thật ẩn, hiện nhãn hũ thử (`SA:r008/UIManager9780.ts:130-134`).
- Client tự phát **1 phiên SAT** (13 khung, mỗi lệnh `ng`/`fg`/`rg` lấy khung kế, ghi đè `cId`; GSS:501-521), rồi gửi `ngt`, `fgt`, **`rgt`** (GSS:325-327,
  462-531, 998-1006) và đợi khung `isTrialMode` có `wallet`, `trialJpl` như SAT. Trong bản ghi `wallet` có ở k0 và k12, `[]` ở giữa.
- Hết phiên thử client tự cộng `wat` vào ví thử (SANW:369). Sau `MAX_SPIN_TRIAL` 20 lượt thì mời chơi thật (SACFG:222; SAND:132-134).
- Mua tính năng ở chế độ thử: §3.8.
- Ghi chú: SAT k0 ví thử của server cũ bắt đầu ở 100.000.000 (99.990.000 + 10.000), không phải 2e8 của Config — client dùng số của nó.

### 3.15 REST lịch sử (`serviceId=9780`)

Đường và tham số như HOP-DONG-SLOT-CC30 §13. Riêng Santa:

- **Danh sách** (`getHistoryUserSpins`): mỗi dòng như §13 + `metaData.eb` (nếu có `metaData` thì phải có `eb`, cột cược = `totalBetAmount / eb`,
  `SlotBetCellHistory9780.ts:30-36`). Cột dòng hiện "All Ways" (`SlotBetCellHistory9780.ts:25-28`).
- **Tóm tắt** (`getHistoryUserSpinSummary`): `{data:{resultList:[mục], scroll:[…]}}`, thiếu `scroll` ⇒ báo không có dữ liệu
  (`SA:r004/SlotBetHistoryDetail9780.ts:168-187`). Mục: `totalWinAmount`, `totalNormalWinAmount`, `totalFreeWinAmount`, `totalJpWinAmount`,
  `totalBonusWinAmount`, `totalTopUpWinAmount` (`cc-common/_restored_scripts/r006/SlotBetSummaryHistory.ts:62-78`), `metaData.eb` (§3.8).
- **`scroll`**: mỗi mục `"<chỉ số>:<kiểu>:…:…:…:<hũ>"` — trường 0 chỉ số bước, trường 1 kiểu `normal` · `free` · `respin` (bước rơi; hiện "Vòng n", đếm lại
  sau mỗi `free`), trường 5 số (lưu `winJackpot`); trường 2–4 client không đọc (`SlotBetHistoryDetail9780.ts:200-240`).
- **Chi tiết một bước** (`getHistoryUserSpinDetails`, `size=1`, `scroll=true`; :121-148): `resultList[0]` cần
  - 🔴 **`mode`** (`normal` | `free` | `respin`) — Santa lấy khung hiển thị theo `t.mode` của mục (:289-307), khác Na Tra; vắng ⇒ không bảng nào hiện;
  - `matrixResult` (20 mã theo cột), **`matrixFormat` `[4,4,4,4,4]`** (dựng bàn, `SlotBetTableHistoryDetail9780.ts:158-195`);
  - `paylines` (mảng chuỗi `pl`, ≥ 5 trường), `winAmount`, `totalBetAmount`, `latestWinJackpotInfo[0].jackpotAmount`;
  - `result.subState` (số; chứa `1` = thường), `result.lastJPLine` (có ⇒ tô ô `JP`), `result.metaData.eb`;
  - 🔴 `result.metaDataDetail` = khoá **ngắn** của khung: **`ss` bắt buộc** (`n.ss.toString()`, :296), `eMPN`/`eMPF`, `eMN`/`eMF` (nhãn "X<hệ số>"
    trên cây), `iCN`/`iCF`, `mulN`/`mulF`, `cfa`/`cna`, `jpAmt`, `ctw` (:293-315; `SlotBetTableHistoryDetail9780.ts:50-131`).
  - Ô `R2` trên bàn lấy hệ số từ `eMP*` theo thứ tự (`SlotBetTableHistoryDetail9780.ts:92-99`).
- **Lịch sử hũ** (`jackpothistory/slot`): `type=GRAND-MAJOR`, `betIds=10-20-30-40-50-60` (SACFG:87-89 — không có 70…a0); dòng: `time`, `dn`, `jpAmt`, cược =
  `exDt.mainBet` nếu có, không thì `betAmt` (`SA:r004/JackpotCellHistory9780.ts:24-31`).

### 3.16 Sảnh

- `deploy/client/available-games.json:47` (`gameID 431`, `ico_santa_haudau`, `isEnable true`).
- Icon **có nhãn hũ**: `ico-game-pack/data/prefabs/ico_santa_haudau.prefab:515` (`gameID 431`), `:526` (`jackpotItemView`), `:369` (`lbl_jackpot`) — cùng
  thành phần với Na Tra (HOP-DONG-SLOT-CC30 §13: `/api100/gameapi/public/jackpot/all`, gom theo `gameId`, mục mức nhỏ nhất).

### 3.17 Đối chiếu bản ghi (SAT, 13 khung, tổng cược 10.000, giá xu 500)

| Khung | Lệnh → khung | Nội dung | Luật giải thích |
|---|---|---|---|
| k0 | `ng` → `s1 ss1 v1` | `A` ở 1, 9, 17 (cột 1, 3, 5) ⇒ `fg 8 fRe 8 fta 8`, `isF F`; `mx0N = mx`; không thắng (`7`, `A` không có ở cột 2; `3` có ở cột 1–2 nhưng không ở cột 3); ví 99.990.000; `trialJpl` GRAND_4 5.000.100 | §3.7, §3.9 góp 1 % |
| k1 | `fg` → `s2 ss2 v2` | `fRe 7`; không thắng; `mx0F = mx` | §3.7 |
| k2 | `fg` → `s2 v3` | `pl` `2` ×3 = 20 xu, `3` ×4 = 30 xu; `tw = ctw = 0,3,4,6,8,10,14`; `wa = cfa = wat = 25.000`; `rRe 1 rta 1`; không `mx0F` | §3.2, §3.3.1, §3.6 |
| k3 | `rg` → `s8 ss82 v4` | lưới sau rơi: cột 1 `2,5,4,3` bỏ hàng 0, 3 ⇒ `5,6 \| 5,4`; cột 2 `2,8,3,7` bỏ 0, 2 ⇒ `2,B \| 8,7`; cột 3 `2,8,3,C` bỏ 0, 2 ⇒ `9,5 \| 8,C`; cột 4 `6,5,3,6` bỏ 2 ⇒ `6 \| 6,5,6`; cột 5 giữ — **khớp trọng lực**; không thắng; `cfa 25.000`, không `wa`; `mx0F = mx` | §3.3.2 |
| k4 | `fg` → `s2 v5` | `mx0F`: Santa ở 6 (cột 2 hàng 2), 9 (cột 3 hàng 1), 15 (cột 4 hàng 3) ⇒ quà ở {4,5,6}, {8,9}, {12,13,14,15} (ô 7, 10, 11 giữ); `iCF` 8 ô = 238.000 (xu vàng 1.000–5.000; tuần lộc tiền 100.000, 120.000 ở ô 4, 12), `mulF 14:5`; `iFA = cfa = wa = bwa = 1.190.000`, `wt SUPER`; `wat 1.215.000` | §3.4.1, §3.6, §3.10 |
| k5 | `fg` → `s2 v6` | Elf ở 6 (×3), 13 (×5) ⇒ `eMPF`, `eMF 8`; không thắng; `rRe 1 rta 2`, không `tw` | §3.3.1, §3.5 |
| k6 | `rg` → `s8 ss82 v7` | bỏ ô Elf, cột 2 `2,B,R2,2` ⇒ `3 \| 2,B,2`; cột 4 `7,R2,3,9` ⇒ `B \| 7,3,9` — khớp trọng lực; `eMF 8` | §3.3.2 |
| k7 | `fg` → `s2 v8` | `sMP 5:8:18` = cả 3 Santa của `mx0F` (cột 2 h1, cột 3 h0, cột 5 h2) ⇒ quà {4,5}, {8}, {16,17,18}; ô 17 `JP`; `iCF` 4 ô = 105.000, `mulF 18:2` ⇒ `iFA 210.000`; `cfa = wa = bwa = 1.680.000 = 210.000 × 8`; `jp ["9780_4_GRAND;5000100.0"]`, `jpAmt 5.000.100`; `wat 7.895.100`; `trialJpl` → 5.000.000 | §3.4.2, §3.6, §3.9 |
| k8 | `fg` → `s2 v9` | `fRe 2`; không thắng; `jpAmt` vẫn gửi | — |
| k9 | `fg` → `s2 v10` | `pl` `5` ×4 = 15 xu, `4` ×3 = 10 xu; `wa = cfa = 12.500` (chưa nhân Elf); `rRe 1 rta 3` | §3.6 |
| k10 | `rg` → `s8 v11` | trọng lực khớp; `pl` `9` ×3 = 1 xu, `7` ×3 = 2 xu; `wa 1.500`, `cfa 14.000`; `rRe 1 rta 4`; vẫn `fRe 1` | §3.3, §3.6 |
| k11 | `rg` → `s8 v12` | trọng lực khớp; không thắng; `cfa 112.000 = 14.000 × 8`, `wa 98.000`; `wat 8.007.100`; `mx0F = mx` | §3.6 |
| k12 | `fg` → `s2 v13` | lượt 8; không `fRe`; `isF T`; ví 107.997.100 = 99.990.000 + 8.007.100 | §3.7 |

**Chưa giải thích được / không có mẫu**: client hiện "x15" ở k5 trong khi server dùng 8 (§3.5, §3.18.1); `rta`, `fm`, `bt`, `rt` (không đọc); `jpAmt` gửi lại ở
k8–k12; vì sao tuần lộc tiền 10×/12× không vượt ngưỡng "mạnh" 15× (§3.4.1); lượt thường có rơi, Elf ở lượt thường, trúng lại +5, hai hệ số tuần lộc một lượt,
lượt mua — không có khung nào.

### 3.18 Tật của client ảnh hưởng server

1. **Elf hiện tích, server tính tổng**: một bước có ≥ 2 Elf, client thoáng hiện tích (SADS:63-65, 134-136 → SAGW:1033-1035) rồi hiện `eMF`/`eMN` của server
   (SAGW:667-716). Tiền theo server (bản ghi: tổng). Chỉ là hình.
2. **Config cược sai** (§3.1): 6 mức thay vì 10 ⇒ `mb` bắt buộc đúng.
3. **`pl` phải ≥ 5 trường** (DSC:75).
4. **Nối lại không đặt mức cược** theo `bId` (SANW:27-158 thiếu `_updateBetId`, SGW:53-56). Nếu sau này có `setBetId` ở nối lại: `_setupBuyConfig` chạy sau
   `_stateResume` (DIR:330 vs 339) ⇒ `BET:116-119` sẽ đặt `extraBetKey = "1"` cho phiên mua.
5. **Nút mua ở chế độ thử** bật lại sau mỗi lượt (UIM:393-395) dù `switchMode` tắt (UIM:431, 612-613).
6. **Không cờ tắt mua**; vắng `eb` ⇒ lỗi JS khi bấm mua (§3.8).
7. **`ec` bắt buộc**, **`eData` có `:` mà thiếu `gp:` / thiếu `,`** ⇒ TypeError lúc vào (§3.11).
8. Khung có cả Elf lẫn thắng: rơi sai ô (§3.3.1). Hai Santa một cột: quà trùng (§3.4.1). Lưới `rg` sai trọng lực: hiện khác dữ liệu (§3.3.2).
9. Lịch sử chi tiết cần `mode` và `metaDataDetail.ss` (§3.15); `showNextPayline` lặp 5 hàng trên bàn 4 hàng (`SlotBetTableHistoryDetail9780.ts:198`, vô hại).
10. Chữ mẫu của game khác trong Config/prefab: `PAY_TABLE`, `BOX_MAP_VALUES`, `ACTIVE_SYMBOL`, `TREASURE_VALUE_1`, `PAY_LINE_MATRIX` (SACFG:40, 60-78, 223-244),
    `TUTORIAL_TEXT` nói "Eva", "Bonus" (SACFG:249-261), `"Mua 6 Scatter"` / `"75000"` (BuyItem9780.prefab:98, 117) — không dùng cho tiền.

### 3.19 Effect thiếu (12 material, 3 effect)

Không có effect nào trong 3 uuid dưới đây ở dự án client (quét `*.effect.meta` của `Client/assets`: 0) ⇒ material không pass, sprite không bao giờ được vẽ
(cơ chế như vá #32/#33, `docs/VA-CLIENT.md`).

| Effect (uuid) | Material (`cc30-the-xmas-bag-9780/data/anim/9780_Animation/…`) | Thuộc tính | Dùng ở |
|---|---|---|---|
| `ccf86e34-b080-4961-b4db-05adf6d15d1c` (10 material, "JPG + mặt nạ") | `9780_UI_Animation/9780_Btn_Spin/…/9780_Btn_Spin_Material`, `9780_UI_FreeG_Transition/…_Material`, `9780_UI_HSN/…_Material`, `9780_UI_Jackpot_Frame/…_Material`, `9780_UI_Totalwin/…_Material`, `9780_UI_WinAmount/…_Material`, `9780_VFX_Cascade/…_Material`, `9780_VFX_Nearwin/…_Material`, `9780_VFX_Winline/…_Material`, `9780_UI_Drop_Santa/…_Material` | `JPG_Texture`, `JPG_Mask_Texture` | nút quay, chuyển cảnh miễn phí, hệ số trên cây (`ChristmasTree.prefab`), khung hũ, bảng tổng (`TotalWinPanel.prefab`), số thắng, nổ rơi tầng (`EffectExplosion9780.prefab`), sắp vào, đường thắng (`Winline9780.prefab`), Santa rơi — đa số qua `g9780L.scene` |
| `3cee06de-515c-4b09-93e7-55cd32a82723` | `9780_UI_Bigwin/9780_Effect/9780_UI_Bigwin.mtl` | `baseTexture`, `maskTexture`, `noiseTexture`, `LightOffset`, `PosUV`, `Transition`, `atlasSize`, `lightAlpha` | thắng lớn (`WinEffect.prefab`, `9780_UI_BigWin.prefab`) |
| `be29d5a6-2cc3-41f4-8c9a-4650666a3c33` | `9780_UI_Jackpot/9780_Shader/9780_UI_Jackpot.mtl` | như trên + `C3_TL`, `C4_TL`, `CC_TL`, `CL_TL` | cảnh nổ hũ (`9780_UI_Jackpot.prefab`) |

- `H:\go88_reverse\cc30-the-xmas-bag-9780`: **không tồn tại**; không thư mục nào trong `H:\go88_reverse\assets` mang tên xmas/santa/9780.
- 27 tệp `.effect` trong `H:\go88_reverse\assets`: **0** tệp mang 3 uuid trên. 13 tệp có `JPG_Mask_Texture` (gần họ `ccf86e34`):
  `g9710_SoccerBeast/materials/JPG_Atlas_fae1237c.effect`, 10 tệp `g9831_HacThoaiNgoKhong/materials/9831_*_Shader_*.effect`,
  `g9848_LinhChauAtTy/materials/JPG_Atlas_4c2abff5.effect`, `JPG_Atlas_Jackpot_b71d71bf.effect`. **0** tệp có `LightOffset`, `C3_TL`, `lightAlpha` hay
  `noiseTexture` ⇒ hai effect thắng lớn / hũ không có bản gốc gần.

### 3.20 Chưa có nguồn — chủ dự án chốt

1. **Giá mua tính năng** (bội số tổng cược) — client không có số.
2. **Lượt mua cho gì**: lượt thường ép đủ 3 Scatter (vẫn có thể thắng / rơi / Santa / Elf) hay chỉ khung vào 8 lượt? Mua có góp hũ không, góp theo giá hay theo tổng cược?
   Cho mua ở chế độ thử không?
3. 4 hoặc 5 Scatter cho bao nhiêu lượt; Scatter chỉ ở cột 1, 3, 5 (như k0) hay mọi cột; trúng lại trong vòng: mỗi lần +5, có trần không.
4. Wild `K` ở cột nào (dải hiển thị gợi ý không ở cột 1), có trong vòng miễn phí không.
5. Elf: phân bố hệ số 1…5; nhiều Elf một bước **cộng** (như bản ghi) — xác nhận; Elf ở lượt thường có nhân cả quà không (ảnh: "nhân với tổng thắng trong 1 lượt").
6. ~~Thứ tự khi một lần rơi đem tới cả Elf và tổ hợp thắng~~ — mã client trả lời: Elf trước (§3.3.1).
7. Hai tuần lộc hệ số một lượt: **nhân** (client) hay cộng.
8. Phân bố quà: tỉ lệ xu vàng / tuần lộc tiền / tuần lộc hệ số; dải tiền (×0,1–×8, tới ×12) và hệ số (tới ×5); có ở lượt thường đủ ba loại không.
9. Hũ: chỉ khi xe trượt tuyết (như k7) hay mọi lượt miễn phí có Santa; tần suất; trả cả hũ (k7) rồi về mầm 500×; góp 1 % (k0) — xác nhận.
10. Xe trượt tuyết: tần suất, số Santa thả (k7: 3), ô nào.
11. Tối đa một Santa mỗi cột — xác nhận.
12. `gp:` — có gửi không, ngưỡng "quà mạnh" bao nhiêu (mặc định 15× > tối đa 12× trên ảnh).
13. `ss` của bước rơi ở lượt thường (đề xuất 81), `fm`, `rta` (client không đọc) — gửi hay bỏ.
14. Trọng số cuộn, RTP, xác suất Santa / Elf / quà / hũ — client không biết.
15. Ngưỡng/tên tầng thắng lớn (`bw`): gửi hay để mặc định 20/50/80.

### 3.21 Sửa khảo sát cũ HOP-DONG-SLOT-CC30 §15.6

- "mỗi lần nổ–rơi là một bước `rg` … `ss` 81/82, `rRe: 1`": đúng hướng, nhưng `rRe 1` nằm ở khung **trước** `rg` (khung có ô phải bỏ), cả khung Elf không thắng
  (k5); `ss 82` có mẫu, **`81` không có mẫu** và nguồn dẫn (`r015/SlotDirectorCascade.ts:51`) không chứa số đó — 81 chỉ là đề xuất (§3.3.6).
- "mua = `ng` với `betId = betKey + chỉ số mua`, giá = `eBet[k > 0] × tổng cược` ⇒ `eBet` phải có `0;1`": **đúng**; thêm: vắng `eb` là lỗi JS khi bấm, không cờ tắt, giá
  không có trong client (§3.8).
- "Santa `R1` biến ô thành quà": thiếu luật ô — **mọi ô từ hàng 0 tới Santa trong cột của nó** (§3.4.1); "JP chỉ trong miễn phí": đúng; thêm xe trượt tuyết `sMP` (§3.4.2).
- "Elf `R2` hệ số cộng dồn": đúng (tổng, `eMF` tích lũy cả vòng); thêm: áp ở bước cuối mỗi lượt lên (dòng + quà), không lên hũ; client hiện tích trong một bước (§3.5, §3.6).
- "3 Scatter ⇒ 8 lượt (+5)": đúng theo ảnh; 4–5 Scatter chưa có nguồn.
- "`extendData.ec` bắt buộc, `eData` có `:` thì phải có đoạn `gp:` đủ 2 phần": **đúng**; nghĩa của `gp:` = hai ngưỡng hiệu ứng quà mạnh (§3.11).
- "17 khoá riêng ngoài MKM": đúng 17 (§3.12); client chép thêm tên dài, **không xoá** khoá ngắn (khác Lân Sinh Phú Quý).
- Thiếu ở HOP-DONG-SLOT-CC30 §15.6: `mb` phải là **10 mức tổng cược, khoá `a` cho mức 10** (Config 6 mức sai); mầm hũ 500× và góp 1 %; `pl` 6 trường, ≥ 5 bắt buộc;
  lưới `rg` phải đúng trọng lực; `bwa` quyết thắng lớn (không phải `wt`); lịch sử cần `mode`, `matrixFormat [4,4,4,4,4]`, `metaDataDetail.ss`.
