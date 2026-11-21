# Hợp đồng dây — slot cc30 "ways": Lân Sinh Phú Quý (330) và Tây Du (412)

Ngày: 2026-11-19 · Trạng thái: 🟢 HIỆN HÀNH — client hai bản slot cc30 của làn "ways" nói gì với server, đọc trực tiếp từ mã, ảnh luật và
**bản ghi khung thật của server cũ** trong bundle. Chưa có mã server. Thiết kế + plan + câu hỏi: [`THIET-KE-SLOT-CC30-WAYS.md`](THIET-KE-SLOT-CC30-WAYS.md).

Phần chung của họ (phong bì cc30, khoá rút gọn, phiên `id`/`v`, đồng hồ chờ, lỗi, ví, kênh hũ, chơi thử, REST) **không đổi** và không chép lại:
[`HOP-DONG-SLOT-CC30.md`](HOP-DONG-SLOT-CC30.md) §2–§13. Tệp này chỉ ghi điều riêng của hai bản và chỗ khảo sát cũ (§15.2, §15.4 của tệp đó) hay
prompt của lead sai.

Đường dẫn `file:dòng` tính từ `Client/assets/`. Viết tắt:

| Viết tắt | Tệp |
|---|---|
| LS: | `cc30-lan-sinhphu-quy-9738/_restored_scripts/` ; LSCFG = `LS:r001/Config9738.ts` ; LSDS = `LS:r001/DataStore9738.ts` |
| LST | `cc30-lan-sinhphu-quy-9738/TutorialData9738.json` — **một phiên 16 khung** của server cũ (chơi thử, `bId "50"`): lượt trả tiền mở 8 lượt miễn phí, lượt miễn phí thứ 7 mở Lì Xì Phát Lộc (7 lần mở, nổ MINI), rồi lượt miễn phí cuối |
| LSIMG n | `cc30-lan-sinhphu-quy-9738/data/sprite/BigSprite/VIew/9738_View_Info_n.jpg` (ảnh luật, 5 trang) |
| TD: | `cc30-tayduthankhi2-9947/_restored_scripts/` ; TDCFG = `TD:r004/Config9947.ts` |
| TDT | `cc30-tayduthankhi2-9947/script/tutorial/TutorialData9947.json` |
| GSS / MKM / DIR / BD | `cc-common/_restored_scripts/r011/` `gameStateSlot.ts` / `MsgKeyMapping.ts` / `Director.ts` / `BetData.ts` |

Mục lục: 1 Hai bản và chỗ prompt sai · 2 Lân Sinh Phú Quý · 3 Tây Du · 4 Lõi họ cần gì · 5 Chưa có nguồn

## 1. Hai bản và chỗ prompt sai

| | Lân Sinh Phú Quý | Tây Du |
|---|---|---|
| gid | `LANSINHPHUQUY = 330` (`base/_restored_scripts/r000/Define.ts:439`) | `TAYDUKI = 412` (`Define.ts:406`) |
| Bundle, scene | `cc30-lan-sinhphu-quy-9738`, **`g9738L`** (`base/_restored_scripts/r000/GameInfo.ts:222`) | `cc30-tayduthankhi2-9947`, **`g9947P` dọc** (`GameInfo.ts:188`) |
| Mã dịch vụ (`GAME_ID`) | `"9738"` (LSCFG:23) | 🔴 **`"9956"`** (TDCFG:23, khoá hũ `"9956_…"`) |
| Sảnh | icon bật (`deploy/client/available-games.json:45`) | icon bật (`available-games.json:43`) |
| Mã lịch sử | `LS` | đề xuất **`TY`** — `TD` đã là Trên Dưới (`backend/src/Platform.Infrastructure/Lobby/HistoryRounds.cs:517`) |
| Hũ | 4 tầng × 10 mức = 40 | **3 tầng** (GRAND, MAJOR, MINOR) × 6 mức = 18 |
| Lưới | 5×4 cố định, 1024 cách | lượt thường **5 × 3…6** (243…7.776 cách), miễn phí 5×3 |

Prompt của lead sai ở (mã client thắng, `CLAUDE.md` §5):
- **Lân Sinh không mở rộng lưới**: 5×4 cố định, 1024 cách, cả lượt thường lẫn miễn phí (`NORMAL_TABLE_FORMAT`/`FREE_TABLE_FORMAT` `[4,4,4,4,4]`,
  LSCFG:148-149; LSIMG 5 "1024 cách thắng trên ma trận gồm 4 hàng, 5 cột"). Không có `MiniDirector` mà là `BonusDirector9738` (kế thừa `MiniDirector`
  chung, `LS:r001/BonusDirector9738.ts:11, 23`). Khoá đổi tên không phải `ec` (đó là khoá chung của `exD`, DIR:326) mà mười khoá ở §2.1.
- **Tây Du `"9956"`**, không phải `"9947"` (TDCFG:23 ghi đúng `GAME_ID: "9956"` — prompt đọc nhầm số bundle). Scene `g9947P`, không phải `R9947L`.
- Scene Lân Sinh là `g9738L`, không phải `R9738L`.
- Tây Du có **3 hũ**, không phải 4; mã lịch sử `TD` trùng Trên Dưới. "total = 100 × coin" và "đào luôn ra hũ" thì đúng (§3.2, §3.7). `mul` không có
  trần trong luật in (prompt ghi "lên x10" — không có nguồn, §3.6).

## 2. Lân Sinh Phú Quý (330, `"9738"`)

### 2.1 Khoá riêng của bản

`DataStore9738._mapNewKeys` (LSDS:126-142) đổi tên **và xoá khoá gốc** trước mọi thứ khác; server gửi khoá ngắn bên trái:

| Khoá | Tên client | Dạng | Nghĩa |
|---|---|---|---|
| `tfw` | `transformWild` | `"<ô>:<0\|1>[,…]"` | Wild `K` có biến hình không (§2.5) |
| `cst` | `coinShootType` | `"<cột>:<cờ>:<số>[,…]"` | đổi `số` đồng xu của cột thành loại kia — chỉ hình (§2.7) |
| `gsi` | `goldenStackInfo` | `"<ký hiệu>:<cột>,<cột>…"` | Dải Vàng của khung này (§2.6) |
| `ami` | `levelJP` | `"<mức>:<đếm>"` | mức Lân của mức cược này (§2.7) |
| `lwb` | `currentInfoBonus` | `"<TẦNG>-<tiền>.0"` | phần thưởng kèm của ô vừa mở (§2.9) |
| `bic` | `listInfoBonus` | `"<TẦNG>-<tiền>.00;…"` | thưởng kèm cộng dồn theo tầng (§2.9) |
| `lreu` | `listResultBonus` | `["<ô>:<TẦNG>", …]` | các ô đã mở, theo thứ tự (§2.9) |
| `ngsi` / `fgsi` | `normalGoldenStackInfo` / `freeGoldenStackInfo` | như `gsi` | Dải Vàng của lượt thường / miễn phí cuối, khi vào lại (§2.11) |
| `wsbb` | `winBeforeBonus` | số | tiền trước vòng thưởng, khi vào lại (LSDS:120) |

Khoá chung của MKM vẫn dùng (`mx`, `mx0`, `pl`, `fg`, `fRe`, `fta`, `fa`, `wa`, `wat`, `bg`, `bRe`, `bTa`, `bpRe`, `jp`, `wt`, `bwa`, `isF`…). `lrea`
và `jpAmt` không nằm trong MKM hay bảng trên và không chỗ nào đọc (grep `LS:`, `cc-common`): gửi như LST.

### 2.2 Mức cược

- 🔴 `mb` là **tổng cược**, 10 mức, khoá `1`…`9`, **`a`** (LSIMG 5; LST `trialJpl` có `9738_a_*`; DIR:404-416 lấy ký tự đầu):
  `1;1000,2;2000,3;5000,4;10000,5;20000,6;50000,7;100000,8;200000,9;500000,a;1000000`. `BETS` trong Config (6 mức, LSCFG:27-35) là bản chép, sai.
- `PAY_LINE_ALLWAYS: true` (LSCFG:212) ⇒ tổng cược = `mb[k]` × hệ số mức phụ (BD:68-69); một mức phụ **khoá `0`**, hệ số 1 (`EXTRA_BETS {0: 1}`,
  LSCFG:36-38) ⇒ `bId` `"10"`…`"90"`, `"a0"`. `eb` không bắt buộc (vắng thì client giữ `EXTRA_BETS`, DIR:404-416) — như Ông Đồ.
- **Giá xu = tổng cược / 20** (`TOTAL_BET_CREDIT: 20`, LSCFG:39; BD:73; LSIMG 5 "Tổng Cược = 20 × [Giá xu]", giá xu 50 … 50.000).
  Thắng = xu × giá xu. LST: `bId "50"` trừ 20.000 khỏi ví thử (100.000.000 → 99.980.000) ⇒ giá xu 1.000.

### 2.3 Lưới, ký hiệu, bảng trả

- 5 cột × 4 hàng, `mx` 20 mã **theo cột** (ô `i` ở cột ⌊i/4⌋, hàng i mod 4, LSDS:347-353), hàng 0 ở trên như cả họ.
- `mx0`: mảng **một hoặc hai** chuỗi nối bằng `:`. Client lấy **chuỗi đầu** làm lưới dừng cuộn (LSDS:70-73; `LS:r001/SlotGameWriter9738.ts:23-69`
  dùng `matrix0 || matrix`); có Wild biến hình thì chuỗi thứ hai = lưới sau biến hình = `mx` (LST khung 5). Không biến hình: `mx0[0]` = `mx`.
- Mã ↔ hình (`cc30-lan-sinhphu-quy-9738/data/sprite/9738_StaticSymbols/9738_<mã>.png`) ↔ bảng trả (LSIMG 4), xu cho chuỗi 2 / 3 / 4 / 5 cột:

  | Mã | Hình | 2 | 3 | 4 | 5 |
  |---|---|---|---|---|---|
  | `A` | Scatter (phong bao) | — | 2 | 5 | 10 |
  | `2` | ngựa vàng | 5 | 10 | 15 | 30 |
  | `3` | túi tím | 3 | 8 | 10 | 20 |
  | `4` | cam | — | 5 | 8 | 15 |
  | `5` | thỏi bạc | — | 3 | 5 | 8 |
  | `6` | pháo | — | 3 | 5 | 8 |
  | `7` `8` `9` | A K Q | — | 2 | 3 | 5 |
  | `Q` `B` `C` | J 10 9 | — | 1 | 2 | 3 |

  LST khớp từng dòng: `"2;30000.0000;2;6;5"` (ngựa 2 cột, 3 × 2 cách × 5 xu × 1.000), `"3;2560000.0000;4;256;10"`, `"3;60000.0000;4;6;10"`,
  `"C;128000.0000;4;64;2"`, `"A;2000.0000;3;1;2"`. `PAY_TABLE` của Config (LSCFG:96-107) là bản chép của Na Tra, sai.
- **Ways** (LSIMG 5): từ cột 1, liên tiếp sang phải, số cách = tích số ô khớp mỗi cột, mỗi ký hiệu chỉ trả chuỗi dài nhất. Ví dụ in:
  Scatter `2×1×4×2 = 16 xu` ⇒ **Scatter trả như mọi ký hiệu** (theo cách, liên tiếp từ cột 1), không theo số đếm cả lưới.
- `pl` = `"<mã>;<tiền, 4 số lẻ>;<số cột>;<số cách>;<xu bảng trả>"` (LST; Na Tra/Ông Đồ dùng 2 số lẻ — client đọc `Number()`, khác số lẻ vô hại,
  gửi 4 như LST). Client xếp `pl` theo tiền giảm dần (LSDS:145-149).
- Dải cuộn client (chỉ để quay hình): thường `K` ở cột 2–4; miễn phí thêm `KS` ở cột 2–4; `A` ở cả 5 cột (LSCFG:201-202).

### 2.4 Ba Wild (LSIMG 1)

| Mã | Hình | Thay | Ghi chú |
|---|---|---|---|
| `K` | Wild đỏ-xanh | mọi ký hiệu **kể cả Scatter** | chỉ cột 2–3–4; "mỗi lượt quay mới luôn có khả năng biến đổi" (§2.5) |
| `K1` | Wild tím | mọi ký hiệu **kể cả Scatter** | khi xuất hiện, lấp đầy cả cột bằng `KS` |
| `KS` | Wild vàng | mọi ký hiệu **trừ Scatter** | — |

- Client tô sáng `K`, `KS`, `K1` trên mọi dòng thắng (`LS:r004/SlotTableHistoryDetail9738.ts:43-48`); `SCATTER_PAYLINES ["A","K","K1"]` (LSCFG:203)
  khớp ảnh luật: chuỗi Scatter đi qua `K`, `K1`, không qua `KS`.
- "WILD xuất hiện luôn có cơ hội kích hoạt màn chơi Lì Xì Phát Lộc" (LSIMG 1) — §2.9.

### 2.5 Wild biến hình — `tfw`

- `tfw` liệt kê Wild `K` của lưới dừng: `"<chỉ số ô>:<1 nếu biến hình>"` (LSDS:218-245). Biến hình ⇒ ô đó thành `K1`, **cả cột thành `KS`**
  quanh nó. Khung có `mx0 = [trước, sau]`, `mx` = sau; client chạy `_expandWild` → `_updateMatrixHaveExpand` (`LS:r001/SlotGameWriter9738.ts:88-112`).
- LST khung 5 (lượt miễn phí): `tfw "9:1"`, `mx0[0]` có `K` ở ô 9 (cột 2, hàng 1), `mx0[1]` = `mx` có `KS K1 KS KS` ở ô 8–11. Lượt đó không thắng.
- Tiền tính trên lưới **sau** biến hình (`mx`).

### 2.6 Dải Vàng — `gsi`

- `gsi "<ký hiệu>:<các cột>"` (LSDS:166-172, 87-93): các cột phủ trọn bằng Dải Vàng; cả cột hiện `<ký hiệu>`, riêng **trong vòng miễn phí cột 2–3–4
  hiện `KS`** (LSIMG 3 "Dải Vàng cột 2-3-4 khi xuất hiện luôn mang biểu tượng [Wild vàng]"). Client vẽ khung vàng và biến ô
  (`_transformSymbolStackReel`, `_updateReelHaveStack`, `LS:r001/SlotGameWriter9738.ts:49-59`; `LS:r001/SlotDirector9738.ts:53-70`). `mx` đã là lưới
  sau Dải Vàng.
- LST (đều trong vòng miễn phí): khung 3 `"2:2,3"` (cột 2, 3 = `KS`), khung 4 `"3:0,1,2,3"` (cột 0 = `3 3 3 3`, cột 1–3 = `KS`), khung 7 `"4:2"`.
- LSIMG 1: "Dải Vàng luôn mang giá trị trả thưởng cao. Dải Vàng nối dài có khả năng chuyển đổi các biểu tượng nằm trên thành cùng 1 loại".

### 2.7 Lân thu xu — `ami`, `amc`, `cst`

- Mỗi Wild (`K`, `K1`, `KS`) trên lưới bắn một đồng xu vào Lân (`createCoinListWithMatrix`, LSDS:63, 197-208); `cst` đổi vài đồng sang loại kia
  (`isCoin: 0 == type`, `LS:r003/CoinWildController9738.ts:96`) — **chỉ hình**, có thể không gửi.
- Lân có 4 mức hình (`Idle_Lv1`…`Idle_Lv4`, `LS:r000/JackpotLevel9738.ts:50-55`); client giữ **mức của từng `bId`** (thật và chơi thử riêng, LSDS:293-314),
  hiện mức + 1.
- `ami "<mức>:<đếm>"`: client chỉ đọc `<mức>` (LSDS:159-164). Mức tăng đúng 1 ⇒ hoạt cảnh lên mức (`isPlayLevelUpJP`, LSDS:78;
  `LS:r001/SlotGameWriter9738.ts:114-173`); giảm, hoặc tăng hơn 1 ngoài vòng thưởng ⇒ ép đặt (`forceCheatLV`, LSDS:79-81). Vào vòng thưởng: Lân
  chạy `Lv<n>_to_Lv4` → `Trigger_Bonus` rồi về mức 1 (`JackpotLevel9738.ts:87-106`).
- LST: `0:0` → `0:8` → `0:20` → `0:24` → `0:24` → (mở thưởng) `0:0`. `<đếm>` = số Wild cộng dồn (8, +12, +4, +0), về 0 khi mở thưởng; mức đứng 0.
- **Vào game**: `exD.ed` có đoạn `amc:<bId>-<đếm>-<mức>;…` (đoạn tách bằng `#`, `Director9738.ts:37-50`; LSDS:284-292) = mức Lân của mọi mức cược.
  ⇒ **trạng thái bền theo người × mức cược** (khuôn dải thưởng Ông Đồ, `game.cc30_slot_carry`).

### 2.8 Vòng miễn phí

- 3 | 4 | 5 Scatter **bắt đầu từ cột 1 và liên tiếp** ⇒ 8 | 12 | 20 lượt (LSIMG 3, có hình đúng/sai); trong vòng: thêm 3 | 4 | 5 ⇒ **+5**.
- Khung lượt trả tiền vào vòng: `fg`, `fRe` = `fta` = số lượt, `isF "F"` (LST khung 0: `A` ở cột 0, 1, 2 ⇒ `fg 8`, cùng `pl "A;…;3;1;2"`).
- Mỗi `fg` (`s` 2, `v` + 1): `mx0`, `mx`, `fRe` (còn lại), `fta`, `fa` (cộng dồn tiền miễn phí, **không gồm** lượt trả tiền và vòng thưởng), `wa`,
  `wat` (cả phiên), `pl`, `gsi`, `tfw`, `ami`. Thêm lượt: khung có `fg` > 0 ⇒ hoạt cảnh rồi `spinTimes = fRe` (`LS:r001/FreeGameWriter9738.ts:63-81`).
- Hết lượt: khung không `fRe`, `isF "T"` ⇒ bảng tổng `wat` (`FreeGameWriter9738.ts:84-125`, `scriptExitFree` :96; LST khung 15).
- Lưới miễn phí cũng 5×4; dải cuộn có `KS` (§2.3).

### 2.9 Lì Xì Phát Lộc (vòng thưởng chọn ô) — `mg`

- Kích hoạt **ở lượt thường hoặc lượt miễn phí** (LSIMG 1; LST khung 7 là lượt miễn phí): khung có `bg 1`, `bRe 1`, `bTa 1`, `bpRe 11`,
  `lrea [0…11]`. Lượt thường có cả thưởng lẫn miễn phí: client chạy thưởng **trước** (`LS:r001/MainGameWriter9738.ts:51-84`).
- Bàn 12 phong bao: **3 ô mỗi tầng** MINI, MINOR, MAJOR, GRAND (`listValue`, `LS:r005/BonusTable9738.ts:23`; LSIMG 2). Mỗi lần mở: `mg {cOp: 0…11}`
  (khung `MiniDirector` chung, HOP-DONG-SLOT-CC30 §9).
- Khung mỗi lần mở (`s` 4, `v` + 1): `lreu` (mọi ô đã mở, theo thứ tự), `lrea` (ô còn đóng), `lwb` (tầng + thưởng kèm của ô vừa mở),
  `bic` (thưởng kèm cộng dồn theo tầng), `bpRe` = số ô đóng − 1, `bRe 1`, `bTa 1`, `fRe`/`fta` của vòng miễn phí nếu có. Client đọc tầng ô vừa mở
  ở **mục cuối** của `lreu` (LSDS:246-248) và tăng số hũ hiện bằng `bic` của tầng đó khi `lwb` cùng tầng (LSDS:114-117).
- **Thưởng kèm theo tầng** (LST, giá xu 1.000): GRAND 500.000 · MAJOR 250.000 · MINOR 100.000 · MINI 50.000 mỗi ô = **500 / 250 / 100 / 50 xu**.
  Ô thứ ba của một tầng **không** cộng thêm (LST: MINI ô 7 → 50.000, ô 6 → 100.000, ô 4 (thứ ba) → vẫn 100.000).
- Lần mở cuối (ô thứ ba cùng tầng): **không** `bRe`, `bpRe`; `jp ["9738_<k>_<TẦNG>;<hũ>.0"]`, `jpAmt` = hũ, `wa` = **hũ + `bic` của tầng thắng**,
  `wat` += `wa`. LST khung 14: `jp ["9738_5_MINI;1000000.0"]`, `wa` 1.100.000 = 1.000.000 + 100.000. Client mở nốt bàn từ phần còn lại của
  `listValue` và hiện bảng nổ hũ (`LS:r001/BonusWriter9738.ts:35-139`; `BonusTable9738.ts:46-69`) — khung không cần `bMx`.
- Hết thưởng giữa vòng miễn phí: lệnh kế là `fg` (LST khung 15). Lượt cuối vòng thưởng không cần mang `pl`.

### 2.10 Hũ — bốn tầng × mười mức

- 40 hũ `"9738_<1…9|a>_<MINI|MINOR|MAJOR|GRAND>"`. Mầm (LST `trialJpl` = `DEFAULT_TRIAL_JACKPOT`, LSCFG:41-82), theo xu của mức:
  **MINI 1.000 · MINOR 2.000 · MAJOR 10.000 · GRAND 20.000** (= 50 / 100 / 500 / 1.000 × tổng cược).
- Góp (LST: một lượt 20.000 ở mức 5): GRAND +100 (**0,5%**), MAJOR +60 (**0,3%**), MINOR +0, MINI +0.
- Chỉ nổ ở Lì Xì Phát Lộc (§2.9). `JP_LIST_HISTORY "GRAND-MAJOR"` (LSCFG:116).

### 2.11 Thắng lớn, vào game, nối lại, chơi thử, lịch sử

- **Thắng lớn chỉ khi khung có `bwa`** (`LS:r001/MainGameWriter9738.ts:72`, `FreeGameWriter9738.ts:84`) — khác Na Tra (client tự tính). LST khung 4:
  128 × tổng cược ⇒ `wt "SUPER"`, `bwa`; khung 3 (6,4 ×) không có. Ngưỡng đọc ở `exD.ed` đoạn `bw:` (DIR:342-357).
- **Vào game**: `exD.mb` (§2.2), `exD.ed` = `"bw:<a>;<b>;<c>#amc:10-<đếm>-<mức>;…;a0-<đếm>-<mức>"` (DIR:342-357 tìm đoạn `bw`,
  `Director9738.ts:37-50` tìm đoạn `amc`), `jp` đối tượng 40 khoá.
- **Phiên dở** (`<userId>`, `isF "F"`): `nMx`, `nLn`, `bId`, `wat`, `ngsi` (`MainGameWriter9738.ts:187-224`); vòng thưởng dở: `bRe`, `lreu`, `bic`
  (`BonusDirector9738.ts:85-111`, `MainGameWriter9738.ts:24-35`); miễn phí dở: `fRe`, `fMx`, `fgsi` (`FreeGameWriter9738.ts:24-41`). Thưởng
  giữa miễn phí: `bRe` cùng `fMx`.
- **Chơi thử**: `TRIAL_BET "5"` (LSCFG:84); client phát lại phiên LST rồi gửi `ngt`…; sau **20 lượt** (`MAX_SPIN_TRIAL`, LSCFG:258) client tự kết
  thúc hướng dẫn (`MainGameWriter9738.ts:227-250`). Mức Lân chơi thử riêng, xoá khi vào thử (`UIManager9738.ts:240`).
- **Lịch sử** (REST như Na Tra): mục bước đọc thêm `result.metaDataDetail.gsi` (Dải Vàng) và `…lreu` (bàn thưởng); tab thưởng ghi
  `latestWinJackpotInfo[0].jackpotAmount` (`LS:r004/SlotTableHistoryDetail9738.ts:55, 64-68, 99-150`); mục `scroll` thưởng liền nhau gộp một tab, trường 6
  là `winJackpot` (`LS:r004/SlotBetHistoryDetail9738.ts:232-270`). Đọc đủ ở bước REST.
  - Tab thưởng: tiêu đề "Bonus : `winAmount` + `jackpotAmount`" ⇒ `winAmount` của lần mở là **thưởng kèm**, `jackpotAmount` là **hũ** (`:64-68`).
  - Tóm tắt (`resultList[0]`, `LS:r004/SlotBetHistoryDetail9738.ts:192-200`): prefab `BetHistory9738.prefab` chỉ gắn 4 nhãn — tổng, Normal, Free,
    Jackpot (không có nhãn Bonus). Nhãn Jackpot đọc `totalJpWinAmount` (`cc-common/r006/SlotBetSummaryHistory.ts:64-71`, vắng ⇒ `parseInt` ra NaN)
    rồi bị `metaData.totalJpBonusWinAmount` đè nếu khác 0 (`LS:SlotBetSummaryHistory9738.ts:25-27`) ⇒ cả hai = cả tiền Lì Xì (hũ + thưởng kèm).

### 2.12 Tật của client

1. `loadingBGName "momotaro.png"` (`GameInfo.ts:222`) — ảnh nạp của bản khác; không sửa (người chơi thấy, cần đề xuất).
2. Lịch sử tô Dải Vàng `KS` chỉ ở cột 1, 2 (đếm từ 0): điều kiện `o < matrixFormat[o] − 1` (`SlotTableHistoryDetail9738.ts:99-111`) — lỗi hiển thị cột 3.
3. `BETS`, `PAY_TABLE`, `TUTORIAL_TEXT` của Config chép từ game khác (§2.2, §2.3; chữ hướng dẫn nói "3 lần mở rương", "Eva").

## 3. Tây Du (412, `"9956"`)

Đọc 2026-11-19 (agent đọc đủ, các điểm then chốt kiểm lại tận dòng và bằng kịch bản riêng trên TDT). Viết tắt thêm: TDDS = `TD:r004/DataStore9947.ts`,
TDMW / TDFW / TDNW = `TD:r006/MainWriter9947.ts` / `FreeWriter9947.ts` / `MiniWriter9947.ts`, TDST = `TD:r007/SlotTable9947.ts`, TDIMG n =
`cc30-tayduthankhi2-9947/data/Sprites/info/Info_n.png` (7 trang, chữ trắng nền trong — đọc sau khi ghép nền tối). TDT có **3 phiên** (người `bo_user1`,
2021-10-05): phiên 0 một lượt `bId "50"`; phiên 1 lượt `"60"` mở Tiệc Bàn Đào (6 lần mở, nổ GRAND); phiên 2 lượt `"60"` lên 6 hàng, 8 lượt miễn phí.

### 3.1 Lệnh, chế độ

- Ba chế độ: thường (`ng`, `s` 1), miễn phí "Đại Náo Thiên Cung" (mỗi lượt một `fg {}`, `s` 2, client tự gửi mỗi 1 s, `TD:r006/FreeDirector9947.ts:173-188`),
  Tiệc Bàn Đào (mỗi lần mở một `mg {cOp}`, `s` 4; 20 s không bấm thì client tự mở, `TD:r006/MiniDirector9947.ts:35`). Không `fo`, `rg`, mua tính năng.
- Một lượt mở được **cả hai**: client chạy Tiệc Bàn Đào trước rồi miễn phí (TDMW:428). TDT không có mẫu ca này.
- Lệnh lên mang `v: 2` (`SERVER_VERSION`, TDCFG:26) như Ông Đồ; cổng không kiểm.

### 3.2 Mức cược

- 6 mức **tổng cược** `1;2000,2;5000,3;10000,4;50000,5;100000,6;500000` = **100 × giá xu** 20 · 50 · 100 · 500 · 1.000 · 5.000 (TDIMG 2; TDT: `"50"`
  trừ 100.000, `"60"` trừ 500.000). `BETS` của Config là **giá xu** (TDCFG:29-36): gửi nguyên thì client trừ 20…5.000 (BD:68-70; nút Max/Min so giá
  trị `mb`, `TD:r004/Bet9947.ts:42-68`) ⇒ `mb` phải mang tổng cược.
- Một mức phụ khoá `0` (`EXTRA_BETS {0: 1}`, TDCFG:37-40) ⇒ `bId` `"10"`…`"60"`; `eb` không cần. `TOTAL_BET_CREDIT 25` (TDCFG:41) chỉ `getBetLevel`
  đọc (BD:72-74), Tây Du không gọi — không liên quan dây. `MAP_GOLD_SYMBOL`, `B C D E` không lên dây (§3.3).
- Thắng = cách × xu bảng trả × giá xu (TDIMG 2: "2 x 1 x 3 x 50 = 300 xu x 20 = 6,000").

### 3.3 Ký hiệu, bảng trả

| Mã | Thường (TDIMG 3) | Miễn phí (TDIMG 5) | Xu 3 / 4 / 5 | Cột |
|---|---|---|---|---|
| `2` | Kim Cang Trát | Tam Tiêm Đao | 100 / 120 / 150 | 1–5 |
| `3` | Quạt Ba Tiêu | Phong Hỏa Luân | 50 / 90 / 120 | 1–5 |
| `4` | Ngọc Tịnh Bình | Lung Linh Bảo Tháp | 40 / 60 / 100 | 1–5 |
| `5` | Thừng Hoàng Kim | Cửu Xỉ Đinh Ba | 25 / 50 / 80 | 1–5 |
| `6` | A | — | 20 / 25 / 55 | 1–5 |
| `7` | K (chữ, khác Wild `K`) | — | 10 / 15 / 50 | 1–5 |
| `Q` | Q | — | 8 / 10 / 30 | 1–5 |
| `J` | J | — | 6 / 8 / 20 | 1–5 |
| `K` | **Kim Đan = Scatter = Wild** (một mã) | Wild Ngộ Không | không trả | thường: 2–4 |
| `R` | Bonus Hồ Lô | không có | không trả | 1, 3, 5 |

- Wild thay mọi ký hiệu thường, trừ Bonus và Scatter; Scatter và Wild chỉ ở cột 2–4; Bonus chỉ cột 1, 3, 5 (TDIMG 3). Kim Đan mở hàng thì hiện thành Wild
  (TDIMG 4). Dải cuộn client khớp (TDCFG:190-191).
- Ở miễn phí client tự vẽ `2…5`, `K` thành hình vũ khí / Ngộ Không (`B C D E`, `K_FG`, `TD:r007/SlotSymbol9947.ts:73-92`); dây vẫn `2…5`, `K`.
- All ways từ cột 1, liên tiếp, mỗi ký hiệu một chuỗi dài nhất (TDIMG 2); `pl` `"<mã>;<tiền 2 số lẻ>;<số cột>;<số cách>;<xu>"`, cách đếm trên lưới đang
  thấy (`mx`). TDT: **28/28 dòng `pl` khớp bảng trên** (kể cả `"2;9000000.00;5;12;150"` trên lưới 6 hàng). `PAY_TABLE` (TDCFG:80-91) là bản chép Na Tra.
- **Thắng lớn client tự tính**: lượt thường ≥ 15 × tổng cược (TDMW:367); miễn phí 15/30/60 × trên `fa` (TDFW:140-158). Không đọc `wt`, `bwa`, `bwc`.

### 3.4 Lưới mở rộng — `mx0`, `mx`

| Điểm | Kết luận | Nguồn |
|---|---|---|
| `mx0` | khung **lượt thường**: luôn 30 ô = 5 cột × 6 hàng, theo cột, hàng 0 ở trên; cuộn dừng trên nó | TDDS:62 (`NORMAL_TABLE_FORMAT [6,6,6,6,6]`, TDCFG:133); TDMW:312, 338-351 |
| `mx` | lượt thường: **5 × R ô** (R = 3…6), cột `c` = **R ô cuối** của cột `c` trong `mx0` (lưới mở lên trên) | TDDS:63-64, 76-79; TDT cả 3 khung lượt thường |
| số hàng R | **không có ô riêng**: client lấy `mx.length / 5`, đều cả 5 cột | `getNormalTableFormat`, TDDS:76-79 |
| số cách | R⁵: 243 · 1.024 · 3.125 · **7.776** | suy từ trên |
| miễn phí | 5×3 cố định, `mx` 15 ô, không `mx0` | `FREE_TABLE_FORMAT [3,3,3,3,3]`, TDCFG:134; TDT phiên 2 |

**Cách client mở hàng** (`setupNormalStickyWild`, TDST:154-188) — server phải cho R khớp, lệch là hoạt cảnh vỡ: ngân sách = R − 3; vùng thấy bắt đầu ở
hàng 3–5; duyệt cột 0…4, mỗi cột quét từ dưới lên, mỗi `K` trong vùng thấy được đếm (tới hết ngân sách) là một Wild hiện + một hàng mở **từ cột kế**;
đủ 3 ⇒ hoạt cảnh "phá lò". Client **không tự dừng** ở cột không có `K` — chỉ dừng nhờ ngân sách. Luật in: Kim Đan "bắt đầu từ cột thứ 2 và liên tiếp
nhau sẽ mở rộng khung quay tương ứng số Wild có"; "các symbol mới ở hàng mới được thêm vào để tính tổ hợp" (TDIMG 4).
⇒ Server: duyệt cột 2, 3, 4; dừng ở cột đầu tiên không có `K` trong vùng thấy; R = 3 + số `K` đã đếm (trần 6). TDT phiên 2 khung 0: `K` ở `mx0` 10, 14, 19
⇒ 6 hàng, `fg 8`.

### 3.5 Lượt thường — `ng` ⇒ `s` 1

`id, uId, sId, cId, v, s, bId, isF, isT` như chung; `mx0` (30), `mx` (5 × R), `pl`, `wa`, `wat`; `bg 1` khi 3 `R` (TDT phiên 1: `R` ở cột 1, 3, 5); vào miễn
phí: `fg 8`, `fRe 8`, `fta 8` (`fRe` bắt buộc, `TD:r001/FreeSpriteController9947.ts:58-61`). `wp "7"` có trong TDT nhưng không ai đọc. Không `jp`.

### 3.6 Đại Náo Thiên Cung (miễn phí) — `fg` ⇒ `s` 2

| Điểm | Kết luận | Nguồn |
|---|---|---|
| kích hoạt | 3 Kim Đan ở **cả 3 cột 2-3-4** ⇒ lưới 6 hàng ⇒ "phá lò" | TDIMG 5; TDST:184-186 |
| số lượt | **8**, không thêm lượt | TDIMG 5; TDT `fRe` 7…1, khung cuối không `fRe` |
| vào vòng | client vẽ 3 hàng dưới của lưới 6 hàng và **tự đặt Wild ở ô giữa (cột 3, hàng 1 = ô 7)** | TDST:368-371; `TD:r001/FreeStickyWild9947.ts:79-87` |
| Wild dính | mọi `K` trong `mx` là Wild dính; client **giữ** mọi Wild đã có tới hết vòng ⇒ server gửi lại mọi `K` cũ ở mỗi khung, **ô 7 luôn `K`**; `K` mới do server đặt (dải miễn phí không có `K`) | `FreeStickyWild9947.ts:116-150`; TDT: {7} → {5,7} → {3,5,7} … → {3,5,7,9,11}, ≤ 1 mới mỗi lượt, cột 2–4 |
| `mul` | bắt đầu 1; **+1 cho mỗi loại vũ khí (`2`–`5`) có chuỗi 5 cột** trong lượt (tính cả Wild) | TDIMG 5 ("1 loại biểu tượng vũ khí ở cả 5 cột … hệ số nhân được tăng thêm 1"); `TD:r007/SlotTablePayline9947.ts:196`; TDT khung cuối `"5;…;5;12;80"` ⇒ 2 (khung có `Q` 5 cột không tăng) |
| nhân | **một lần ở cuối**: khung cuối `fa` = Σ`wa` × `mul` | TDIMG 5; TDFW:88, 121-127; TDT (25.080.000 + 6.000.000) × 2 = 62.160.000 |
| hoạt cảnh | `skill1`…`skill3` (tăng tối đa 3 mỗi lượt mới có hình), 24 hình hệ số | `TD:r001/FreeSpineController9947.ts:168-196` |
| khung giữa | `mx` 15, `pl`, `wa` thô, `fa` cộng dồn thô, `wat`, `fRe`, `fta`, `mul` | TDT |
| khung cuối | `isF "T"`, không `fRe`; `fa` đã nhân; `wat` = lượt trả tiền + `fa`; không `wt`/`bwa` | TDT phiên 2 khung 8 |
| hũ | không | TDIMG 5, 6 |

### 3.7 Tiệc Bàn Đào — `mg` ⇒ `s` 4

- 3 Bonus Hồ Lô ⇒ `bg 1` (TDIMG 6). Bàn 9 quả đào 3 × 3 theo cột (`TD:r007/MiniTable9947.ts:90-96`).
- Lệnh `{cOp: 1…9}` = **chỉ số ô + 1** (TDNW:84-94, `openCell: n + 1`).
- Mỗi lần mở: `symV` (ngoài MKM, gửi đúng tên) **`1` GRAND · `2` MAJOR · `3` MINOR** (`TD:r000/MiniItem9947.ts:106-110`; TDNW:28-35) và `bMx` 9 số (ô đã mở
  mang giá trị, còn lại 0; `bMx[cOp − 1] = symV`). Không có đào rỗng.
- Kết thúc ở **quả thứ ba cùng loại** (3–7 lần mở): khung mang `jp ["9956_<k>_<TẦNG>;<hũ>"]` — client đọc **`jp[0]`**, `Math.floor(Number(…))`
  (TDNW:36-46) — `wat`, `isF`. Thiếu `jp` khi đã đủ ba ⇒ client không gửi `mg` nữa và kẹt (TDDS:45-57). Ô chưa mở **không** được client điền.
- Tiền = **số hũ lúc nổ** (gồm phần góp của chính lượt mở), không có phần thêm. TDT phiên 1: `symV` 1, 2, 2, 3, 1, 1 ⇒ `jp "9956_6_GRAND;2.50005E8"`, `wat 250005000`.
- `BOX_MAP_VALUES`, `BONUS_VALUES` (TDCFG) không ai đọc; `BONUS_VALUES` còn ghi ngược mã thật.

### 3.8 Hũ — ba tầng × sáu mức

- **GRAND · MAJOR · MINOR** (TDCFG:27) ⇒ 18 hũ `"9956_<1…6>_<TẦNG>"`.
- Mầm (TDT `trialJpl`): **MINOR 25× · MAJOR 100× · GRAND 500× tổng cược** = 2.500 / 10.000 / 50.000 xu. `DEFAULT_TRIAL_JACKPOT` (TDCFG:43-62) lệch ở mức 2, 4 —
  chỉ là số chơi thử.
- Góp mỗi lượt trả tiền (TDT, kiểm riêng): **MINOR 0,2% · MAJOR 0,5% · GRAND 1%**; lượt miễn phí, lần mở đào không góp. Nổ ⇒ về đúng mầm (250.005.000 → 250.000.000).
- `JPA` (người khác nổ): thân không đổi khoá `{jpInfo:[{cId, amt, dn, jpId}]}`, hiện băng rôn (`TD:r003/JackpotPopUp9947.ts:87-104`).
- Sảnh: icon một nhãn (`ico-game-pack/data/prefabs/ico_taydu.prefab:257`).

### 3.9 Vào game, nối lại, chơi thử

- `jg`: Director9947 không ghi đè `_joinGameSuccess` (DIR:313-340) ⇒ cần `mb` (§3.2) và `jp` đối tượng 18 khoá; `eb`, `ed` không cần.
- Phiên dở (`<userId>`, TDMW:22-291): luôn `nMx` (5 × R) và `mx0`; `nLn` nếu lượt đó thắng; `bId`, `wat`, `fa`; Tiệc Bàn Đào dở: `bg`, `bpRe` = 9 − số ô đã mở,
  `bMx`; miễn phí dở: `fRe`, `fta`, `mul`, `fMx` = lưới lượt miễn phí cuối **có mọi Wild dính** (chưa quay lượt nào ⇒ không `fMx`). `wildPosition` đọc nhưng
  không dùng (TDMW:36; `FreeDirector9947.ts:30-41`).
- Chơi thử: `TRIAL_BET "5"`, client phát lại **3 phiên** TDT rồi gửi `ngt` / `fgt` / `mgt` (không `fot`).

### 3.10 REST — khác Na Tra

- Danh sách `size=11`, mỗi dòng chỉ đọc `sessionId, time, totalBetAmount, totalWinAmount` (`TD:r002/BetCellHistory9947.ts:33-35`).
- Tóm tắt: thiếu `resultList[0]` ⇒ client ném lỗi; `scroll` không bắt buộc (`TD:r002/BetDetailHistoryProtrail9947.ts:121-149`).
- 🔴 Chi tiết **một lần lấy mọi bước** (`from=0, size=20`, `{data:{total, from, resultList:[…]}}`, `BetDetailHistoryProtrail9947.ts:82, 166-205`) — Na Tra hỏi
  từng bước `size=1`. Mỗi bước: `mode` (`normal`/`bonus`/`free`), `matrixResult` (`mx`; bonus: 9 số), **`paylines` là chuỗi `"[…]"`, bắt buộc kể cả `"[]"`**,
  `winAmount`, `multiplier`, `latestWinJackpotInfo` ở bước bonus cuối (`TD:r002/BetDetailHistoryPage9947.ts:60-118`, `TD:r002/SlotTableHistory9947.ts:57-148`).
- Lịch sử hũ `serviceId=kts_9956`, `type=GRAND-MAJOR`, `betIds` đúng 6 `bId`.
- Đọc thêm ở bước TE (2026-11-19):
  - `paylines` client bỏ `[`, `]` và **hai** dấu cách đầu rồi tách theo `,` (`SlotTableHistory9947.ts:121-123`) ⇒ server gửi `"[a,b]"`, không cách.
  - Bảng đào cần `matrixFormat` (`[3,3,3]`) và `latestWinJackpotInfo[0]` (`renderBonusTable` đọc `n[0]`, thiếu là ném lỗi). Chỉ bước đào cuối của một dãy được
    vẽ (`BetDetailHistoryPage9947.ts:85-87`), và bước đó luôn là lần nổ.
  - Tóm tắt cần `totalBetAmount`, `totalWinAmount`, `totalNormalWinAmount`, `totalFreeWinAmount`, `totalJpWinAmount` (`SummaryDetail9947.ts:42-55`), và
    `freeGameTotal` cho "Lượt a/b" (`SlotTableHistory9947.ts:66-72`), và `bonusGameTotal` (số lần mở đào): dòng "Chọn hũ" chỉ hiện `totalJpWinAmount` khi nó > 0 (`SummaryDetail9947.ts:44, 57`; thêm 2026-11-21 sau QA prod).
  - Một lượt mở **cả hai** (TD8, không có bản ghi): client xếp `scriptMiniGame` rồi `scriptFreeGame` từ khung lượt trả tiền (TDMW:428), rồi đọc
    `playSession` mới nhất. ⇒ Khung đào mang `fRe`, `fta`, `mul` khi có vòng miễn phí chờ phía sau, như các lần mở của Lân Sinh trong bản ghi của nó.
  - Lỗi hiển thị của client, không sửa: nối lại phiên có R = 4, 5 (chỉ khi đào còn dở) thì `_setupNormalStickyWild` quét `nMx` R hàng với vùng thấy bắt đầu
    ở hàng 3 (`TDMW:62-78`). Hoạt cảnh Wild lúc nối lại có thể thiếu con; tiền và lưới vẫn đúng.

### 3.11 Chỗ §15.2 của HOP-DONG-SLOT-CC30 và prompt sai

| Câu | Thực tế |
|---|---|
| prompt "dịch vụ 9947", "4 hũ" | `"9956"`; 3 tầng |
| prompt "total = 100 × coin", "đào luôn ra hũ" | đúng |
| prompt "Tây Du mã `TD`" | 🔴 `TD` đã là Trên Dưới (`backend/src/Platform.Infrastructure/Lobby/HistoryRounds.cs:517`) — thiết kế cũ đề xuất `TY` (THIET-KE-SLOT-CC30 Q13) |
| §15.2 "chọn 9 quả đào" | mở tới khi đủ 3 cùng loại (3–7 lần) |
| §15.2 "`mx0` luôn 30 ô" | chỉ ở khung lượt thường |
| §15.2 "liên tiếp từ cột 2 mở thêm hàng" | một hàng **mỗi Wild**, có hiệu lực từ cột kế; server phải tự dừng ở cột không có `K` |
| §15.2 "`mul` +1 khi một vũ khí phủ 5 cột" | +1 **mỗi loại** vũ khí có chuỗi 5 cột, nhân một lần cuối vòng |
| §15.2 "nối lại đọc `wildPosition`" | đọc mà không dùng; cần `nMx`, `mx0`, `fMx` đủ `K`, `mul` |

## 4. Lõi họ cần gì

| Cần | Bản | Có sẵn? |
|---|---|---|
| Thang **10 mức**, khoá `a` | Lân Sinh | ❌ — commit L2 của làn respin (`0bbfd5ca`, V390) |
| `WaysTable`: chuỗi **2 cột** trả tiền | Lân Sinh (`2`, `3`) | ❌ — `PayOf` chỉ 3–5 (`backend/src/Games.Slots/Cc30/Ways.cs:47-58`) |
| `WaysTable`: **nhiều Wild**, mỗi ký hiệu một tập thay nó (`KS` không thay `A`) | Lân Sinh | ❌ — `Read(cells, rows, wild)` một Wild cho mọi ký hiệu (`Ways.cs:63-103`) |
| `WaysTable` trên lưới **5 × R**, R đổi theo lượt | Tây Du | ✅ — `Read` nhận `rows` mỗi lần gọi; `cells.Length == rows × 5` (`Ways.cs:65-68`). **Không cần sửa** |
| Trạng thái mang sang theo người × mức cược | Lân Sinh (mức Lân) | ✅ — `Cc30SlotCarries`, `game.cc30_slot_carry` (Ông Đồ) |
| Bước `mg` xen giữa các `fg` của một phiên | Lân Sinh | ✅ — `Next` do bản quyết (`Cc30SlotStep.Next`) |
| Hũ một bước + phần nhà cái trả thêm (`Boost`) | Lân Sinh (thưởng kèm Lì Xì) | ✅ — `JackpotPop.Boost` |
| Hũ ít tầng (3) | Tây Du | ✅ — `JackpotLadder` nhận tập tầng con |
| REST chi tiết **nhiều bước một lần** (`from`, `size`) | Tây Du | ❌ — `Cc30SlotRest.cs:100` trả một bước theo `from` |

## 5. Chưa có nguồn — đề xuất ở THIET-KE

- Cả hai: trọng số cuộn, RTP, tần suất từng tính năng.
- Lân Sinh: Wild thay Scatter có tính vào 3/4/5 lượt miễn phí không; Dải Vàng xuất hiện ra sao; Wild biến hình bao nhiêu; cơ hội vào Lì Xì theo số Wild; mức Lân lên
  thế nào và có đổi cơ hội không; tầng thắng của Lì Xì.
- Tây Du: có cho 2 Kim Đan cùng cột không (luật in đòi "cả 3 cột 2-3-4" để vào miễn phí, client vẫn "phá lò" với mọi lưới 6 hàng); `K` hiện mà không mở hàng có làm
  Wild khi tính tiền không; `R` lộ ra ở hàng mới mở có tính vào 3 Bonus không; Wild dính mới trong miễn phí (khi nào, ô nào); trần `mul`; tầng thắng của Tiệc Bàn Đào;
  tầng lên nhãn sảnh; `JPA` cho ai.
