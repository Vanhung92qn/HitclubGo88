# Hợp đồng dây: Khủng Long (`kts_9809`, mã chuẩn 633)

Ngày: 2026-12-28 · Trạng thái: ĐANG DỰNG (gói 1 chat 49 đợt 4) — luật thuần và phép đo tỉ lệ trả đã xong; migration,
khung dây, sảnh/lịch sử, trang quản trị ở các gói sau, công tắc `game.game_switch` 633 **ĐÓNG** khi tạo.

Mục lục: 1 Phạm vi và nguồn · 2 Vào bàn · 3 Lệnh lên · 4 Khung xuống · 5 `scr` — kịch bản một bước · 6 Hai thanh và
phần thưởng · 7 Núi lửa và cỡ bàn · 8 Phiên resume · 9 Không có hũ · 10 Mua tính năng: KHÔNG có trên bản này ·
11 Những ô bản ghi có mà client không đọc · 12 Câu đã chốt

Thiết kế (luật, tỉ lệ trả, bảng DB, quản trị): [`THIET-KE-SLOT-KHUNG-LONG.md`](THIET-KE-SLOT-KHUNG-LONG.md).
Nền chung của nhóm Ktek: [`KHAO-SAT-KTEK.md`](KHAO-SAT-KTEK.md) · [`THEM-SLOT-KTEK.md`](THEM-SLOT-KTEK.md).
Nền chung của họ cc30: [`../../HOP-DONG-SLOT-CC30.md`](../../HOP-DONG-SLOT-CC30.md) · [`../../THIET-KE-SLOT-CC30.md`](../../THIET-KE-SLOT-CC30.md).

## 1. Phạm vi và nguồn

Một ô sảnh `kts_9809` "Khủng Long", bundle `ktek_slotv3_9809`, **biến thể C** của dây slot Ktek (KHAO-SAT-KTEK.md §3.4:
slot v3 ghi cứng `useShortParam` ⇒ tên ô **ngắn**, thân **phẳng**, boolean là chữ `"T"` / `"F"`). Cảnh `g9809-VI`.

Nguồn (chỉ đọc, tính từ `assets/` của client Hitclub):

| Viết tắt | Tệp |
|---|---|
| C | `subgames/ktek_slotv3_9809/scripts` — mã của bundle |
| REC | `subgames/ktek_slotv3_9809/_frompack/9809_Tutorial_VND.json` — **bản ghi khung của server Ktek**, 20 bước của MỘT phiên chơi thử |
| L | `scripts/T215/slotlib.js` — thư viện slot v3 (vận chuyển, bảng đổi tên khoá, lịch sử cược) |
| ẢNH | `subgames/ktek_slotv3_9809/Sprites/9809_Content_*.png` và `Sprites/_2/…` — 11 ảnh luật, hai ngôn ngữ |
| LOBBY | `backend/src/Platform.Api/Dialects/SimmsJson/Lobby/{go88,hitclub}.capturedLobby.json` |

🔴 REC là **một phiên chơi thử** (`isTrialMode: true`, `isFinishedTutorial: true`), không phải nhật ký của một phiên tiền
thật. Nó chứng minh **hình dạng** của khung và quan hệ số học giữa các ô; nó **không** chứng minh tỉ lệ (ván trong đó được
dựng cho đẹp). Mỗi khẳng định dưới đây ghi rõ nó đến từ REC (hình dạng) hay từ C/L (mã client đọc).

Lưới: ô (trục, hàng) nằm ở `mx[trục * cạnh + hàng]`, **hàng 0 ở trên** — đúng như `C/T468/ProgressSymbolModule9809.ts:196-203`
`_getPositionByIndex` đọc ô của một phần thưởng, và đúng với `Cc30SlotGrid`. Bàn luôn **vuông**: client suy cạnh bằng
`Math.sqrt(mx.length)` (`C/T461/GameDataStore9809.ts:86-95` `_getMatrixFormat`), nên 25 ô là 5×5, 36 ô là 6×6, 49 ô là 7×7.

## 2. Vào bàn

Cửa **cc30** (`Platform.GameHost/Games/Cc30/**`): socket.io v2 ở `/socket.io/`, phong bì XOR, uplink `q52`.
`ICc30Game.ServiceId` của game này là `"9809"`.

Khung vào bàn (`Cc30SlotGame.JoinAsync`, tên ô ngắn): `cId`, `exD`, `jp`, `gCN`.

- `exD` mang **ba ô**:
  - `mb` = `"1;1000,2;2000,3;5000,4;10000,5;20000,6;50000,7;100000,8;200000,9;500000,a;1000000"` — mười bậc cược, một vòng
    quay là 20 xu đường (`GameConfig9809.ts:14` `TOTAL_BET_CREDIT = 20`; `Cc30SlotFrame.Ladder`; client lấy **ký tự đầu**
    mỗi khoá nên bậc thứ mười là `a`).
  - `ed` = `"bw:10;25;40"` — ba ngưỡng biểu ngữ thắng lớn, tính theo **tổng cược**. REC ràng buộc ba điểm: 1,5 tổng cược
    không có biểu ngữ (bước 4), 13,25 và 13,75 là `BIG` (bước 14 và 19), 43,95 là `SUPER` (bước 9). Ngưỡng `MEGA` nằm đâu
    đó giữa 13,75 và 43,95; 25 là con số tròn trong khoảng đó.
  - `eb` = `"0;1,1;17"` — hai bậc phụ, đọc **y hệt** `mb` (`L:2280-2296 parseBetConfig`) nhưng giá trị là **hệ số nhân
    cược chính**, không phải số xu: `totalBet = betValue × extraBetValue` (`L:2204-2211`). Khoá `0` là lượt thường (hệ số 1),
    khoá `1` là **vòng mua** — xem §10. Thiếu ô này thì nút Mua báo giá bằng cược thường và ví client lệch sổ cái.
- `jp` = `{}` **rỗng** và `gCN` vẫn là kênh hũ của dịch vụ: game không có hũ nào (§9). Client 9809 không có lớp hũ nào đọc
  `jp`, nên ô rỗng không vẽ gì.
- Phiên đang mở gửi kèm dưới khoá `<userId>` (§8).

## 3. Lệnh lên

| `cmd` | Nghĩa | Thân |
|---|---|---|
| `ng` | vòng tính tiền | `bId` (khoá mức cược + khoá bậc phụ, vd. `"70"`), `cId` |
| `rg` | một bước thác — client tự gửi, người chơi không bấm | `cId` |
| `fg` | một vòng miễn phí | `cId` |
| `glt` | xin khung mới nhất (bắt kịp sau mất mạng) | `cId` |
| `…-trial-request` | các lệnh chơi thử | như trên, không chạm tiền |

`DEFAULT_TRIAL_BET_ID = "70"` (`GameConfig9809.ts:20`) ⇒ chơi thử mở ở bậc cược 7, bậc phụ 0: đúng mức REC ghi.

## 4. Khung xuống

### 4.1 Đầu khung (mọi bước)

`Cc30SlotFrame.ShortHead`: `id` (phiên chơi), `sId` `"9809"`, `cId` (không có ở khung resume), `v` (số bước, đếm từ 1),
`bId`, `isF` (`"T"`/`"F"`), `isT` (luôn `"F"`; chơi thử ghi thêm `isTrialMode: true` **sau** nó).

🔴 REC **không có** `uId` và `stateType` ở bất kỳ bước nào ⇒ không gửi.

### 4.2 Trạng thái một bước — `s` và `ss`

`s` là chế độ, `ss` là trạng thái con; cả hai lấy từ enum của slotlib (`L` `NORMAL_GAME 1`, `FREE_GAME 2`, `RESPIN_GAME 8`,
`RESPIN_NORMAL_GAME 81`, `RESPIN_FREE_GAME 82`). REC dùng đúng bốn cặp:

| Bước là gì | `s` | `ss` |
|---|---:|---:|
| vòng tính tiền | 1 | 1 |
| một bước thác của vòng tính tiền | 8 | 81 |
| một vòng miễn phí | 2 | 2 |
| một bước thác của vòng miễn phí | 8 | 82 |

`FAKE_NEXT_MODE = true` (`GameConfig9809.ts:16`) ⇒ **không gửi `nm`/`fm`**: client tự suy chế độ kế tiếp
(`L:3885` `_checkNextMode`) — `rRe > 0` ⇒ còn một bước thác; không còn mà `fRe > 0` ⇒ một vòng miễn phí; không còn gì ⇒ xong.

### 4.3 Thân một bước

| Ô | Kiểu | Nghĩa |
|---|---|---|
| `mx` | mảng chuỗi | bàn **vừa đổ đầy**, trước khi con nào chạm vào |
| `mx1` | mảng chuỗi | bàn **bước này để lại** (ô đã ăn là `"E"`) |
| `scr` | mảng chuỗi | kịch bản: ai đi đâu, cái gì nổ, bàn ra sao sau mỗi lượt (§5) |
| `pl` | mảng chuỗi | mỗi loại thức ăn thu được trong bước và nó trả bao nhiêu (§4.4) |
| `wa` | số | bước này trả bao nhiêu tiền |
| `wat` | số | cả phiên đã trả bao nhiêu (`winAmountPS`; biểu ngữ thắng lớn đếm theo nó) |
| `bcnt` | số | thanh hoa sau bước này (§6) |
| `scnt` | số | số Scatter đã thu và chưa tiêu, sau bước này (§6) |
| `sRwd` | mảng chuỗi | các biểu tượng đặc biệt thanh hoa đầy vừa rải lên `mx` (§6) |
| `rRe` | số | **còn** một bước thác nữa: luôn là 1, vắng mặt khi thác đã hết |
| `rta` | số | số bước thác cả phiên đã **hứa**, cộng dồn (xem ghi chú ngay dưới bảng) |
| `fRe` | số | số vòng miễn phí còn lại SAU vòng này |
| `fta` | số | tổng số vòng miễn phí của lượt đang chơi |
| `fg` | số | vòng miễn phí vừa được thưởng; chỉ có ở bước kết thúc thác đã thu đủ 3 Scatter |
| `fa` | số | cả lượt miễn phí đã trả bao nhiêu |
| `wt` | chuỗi | `"BIG"` / `"MEGA"` / `"SUPER"` — biểu ngữ thắng lớn, chỉ ở bước kết thúc thác |
| `bwa` | số | số tiền biểu ngữ đó công bố |

Ô **vắng mặt** nghĩa là 0 / không có: REC bỏ hẳn `rRe` ở bước cuối thác, bỏ `scnt` khi bằng 0, bỏ `pl` và `scr` ở bước
không ăn gì.

Tên biểu tượng trong `mx` / `mx1` (`C/T468/TableModuleConfig9809.ts:38-44`, `C/T465/MovingSymbolConfig9809.ts:6-110`):
bốn con khủng long là `"2"`…`"5"`; thức ăn của một màu là chữ số đó cộng `O`, `P` hoặc `Q` cho ba cấp; `"K"` là Wild,
`"A"` là Scatter, `"F1"`…`"F4"` là bốn biểu tượng đặc biệt, `"E"` là ô đã dọn, `"M-<n>"` là hệ số nhân, `"F33-<n>"` là núi
lửa đang nổ (§7).

🔴 **Chữ số của một màu KHÔNG phải thứ tự giá trị**: `"2"` là T-Rex, thịt của nó ĐẮT nhất; `"3"` là Prota, lá của nó rẻ nhất.

🔴 `rta` **đếm lời hứa, không đếm việc đã làm**: nó tăng ở bước **hứa** một bước thác nữa, không ở bước thực hiện nó. REC
đi đúng như vậy — bước 0 (`rRe: 1`) `rta: 1`, bước 1 (không `rRe`) vẫn `rta: 1`, bước 3 (`rRe: 1`) `rta: 2`, bước 4 `rta: 2`,
bước 5 `rta: 3`, bước 6 `rta: 4`… ⇒ khung tính `rta` = số bước thác đã chạy **+ 1 nếu bước này còn hứa một bước nữa**.

### 4.4 `pl` — một loại thức ăn thu được

`<ký hiệu>;<tiền>;<số ô>;<số tổ hợp>;<xu một ô>` — `C/T461/GameDataStore9809.ts:227-245` `_convertPaylines` tách bằng `;`
và đặt tên `symbol, amount, symbolCount, combinationCount, payAble` (ô thứ sáu `multiple` không dùng ở bản này).

- `<tiền>` ghi dạng thập phân một chữ số: REC viết `"40000.0"`, `"525000.0"`. Client đọc bằng `parseFloat`, nên số chữ số
  là hình dạng của bản ghi chứ không phải số học.
- `<số tổ hợp>` luôn `1`.
- `<xu một ô>` là **bảng trả thưởng** tại cấp đó, tính bằng xu đường: thịt 5·10·20, trái cây 3·8·15, cá 2·5·10,
  lá 1·3·5 (ẢNH `9809_Content_FreeSpins2.png`). REC chứng minh bốn trong mười hai: `4O;40000.0;4;1;2`,
  `5Q;525000.0;7;1;15`, `2Q;100000.0;1;1;20`, `3Q;25000.0;1;1;5`.
- Tiền = số ô × xu một ô × giá một xu. ẢNH `Sprites/_2/9809_Content_Payout.png`: "Tổng xu thắng = Số biểu tượng thu thập
  được x Bảng trả thưởng", "Tổng tiền thắng = Tổng xu thắng x Mức Cược".

🔴 **Hệ số nhân KHÔNG nằm trong `pl`.** `"M-<n>"` trả `n ×` **tổng cược**, và client tự đọc `n` ra khỏi tên ô
(`C/T461/GameDataStore9809.ts:245-250` `_calcWin`: ký hiệu bắt đầu bằng `M` thì nhân tổng cược với phần sau dấu gạch).
REC bước 5 chứng minh: `pl` cộng lại 305.000, `wa` là 2.305.000, phần chênh đúng 20 × 100.000 của một `M-20`.

## 5. `scr` — kịch bản một bước

Mỗi phần tử là `<khoá>:<đích>:<nội dung>[:<đã thu>]`, tách bằng `:`
(`C/T461/GameDataStore9809.ts:286-365` `formatDataMoving`). Ba khoá:

| Khoá | Đích | Nội dung | Đã thu |
|---|---|---|---|
| `D` | chữ số con khủng long | đường đi, các chỉ số tách bằng `;` | bản đếm cộng dồn, `<ký hiệu>|<số>` tách bằng `;` |
| `F` | số của biểu tượng đặc biệt vừa nổ (1…4) | **cả bàn** sau khi nó nổ | — |
| `X` | chữ số con khủng long | **cả bàn** sau khi lượt của nó xong | — |

Đường đi của `D`: phần tử đầu là **ô con vật đang đứng** và không tính là ăn; mỗi phần tử sau kề phần tử trước. Đây là một
lượt **đi sâu có quay lui**, các bước quay lui được ghi ra: REC bước 3 có
`D:4:21;22;17;12;11;10;15;10;11;12;17;18;19;14;19;24` — đi tới 15 rồi quay về 10, đi tới 14 rồi quay về 19. Đường dừng ở ô
mới cuối cùng, nên con vật **đứng lại trên miếng cuối nó ăn**.

Một lượt của một con có thể bị cắt làm nhiều `D`: khi nó giẫm phải một biểu tượng đặc biệt, cái đó nổ **ngay**, một dòng
`F` chép lại cả bàn, rồi một dòng `D` mới đi tiếp từ chỗ nó đứng. `X` chỉ có **một** cho cả lượt, ở cuối. REC bước 5:
`D:5:13;12:` (không thu gì — ô 12 là `F2`), `F:2:…` (mọi thức ăn lên cấp `P`), `D:5:12;17:5P|1`, `X:5:…`.

Con vật **tới được** một ô khi có một dây ô kề nhau nối từ chỗ nó tới ô đó, mỗi ô trên dây là thức ăn **đúng màu nó** hoặc
một biểu tượng không của riêng ai — Wild, Scatter, hệ số nhân, một trong bốn đặc biệt — thứ nó ăn dọc đường và **đi
xuyên qua**, nên một cái như thế nối được hai mảng cùng màu (`C/T461/GameDataStore9809.ts:133-203` `getTargetIndices`, chính
client đọc cùng luật ấy để tự vẽ gợi ý).

Hai điều một `X` cho thấy mà dễ bỏ sót:

- **Wild không mất khi bị ăn.** REC bước 17: `"K"` ở ô 21 được con `4` ăn (đếm là `4Q`), nhưng mọi dòng `X` sau đó vẫn vẽ
  `"K"` ở đó; chỉ `mx1` mới là `"E"`. Lý do ở client: `generateMovingSteps` cho một con KHÁC ăn lại cùng ô Wild
  (`C/T461/GameDataStore9809.ts:375-395`), nên Wild phải còn trên bàn tới hết bước.
- **Ô con vật rời đi thành `"E"`**, kể cả ô nó khởi hành và chưa ăn gì ở đó (REC bước 17, ô 27).

Bản đếm `<đã thu>` chỉ dùng để tô màu cho Wild: `rawSymbolWild` (`C/T461/GameDataStore9809.ts:404-412`) tìm `<chữ số>Q`,
rồi `P`, rồi `O` trong bản đếm để biết Wild hoá thành thức ăn cấp nào. Server vì thế **cộng Wild vào đúng ô thức ăn của màu
ăn nó**, để khoá ấy luôn có mặt.

## 6. Hai thanh và phần thưởng

- `scnt` — **Scatter**. Mỗi `"A"` thu được cộng 1. Đủ **3** thì lượt miễn phí mở ra (ẢNH `9809_Content_FreeSpins1.png`:
  "3 Scatter = 5 lượt quay miễn phí"); phần dư tính tiếp cho lượt sau. REC bước 0 thu `A|3` và ghi `scnt: 3`, bước 1 — bước
  kết thúc thác — ghi `fg: 5`, `fRe: 5`, `fta: 5` và bỏ hẳn `scnt`. Vậy **thưởng rơi vào bước kết thúc thác**, không phải
  bước thu đủ. Một ngoại lệ duy nhất, không ai ngoài trang quản trị thấy: vòng do admin ra lệnh mở lượt miễn phí thì `fg`
  rơi ở cuối thác **dù `scnt` chưa tới 3** — chừng một lệnh trong một trăm, khi con khác màu ăn mất một Scatter
  ([`THIET-KE-SLOT-KHUNG-LONG.md`](THIET-KE-SLOT-KHUNG-LONG.md) §8). An toàn vì client **không** mở lượt theo `scnt`:
  lượt miễn phí chạy theo `fRe`/`fta` (`scripts/T215/slotlib.js:2630-2634` — `freeGameRemain`, `freeGameTotal`), còn `scnt`
  chỉ nuôi hoạt ảnh sắp-trúng và dòng lịch sử (`T468/SlotTableNearWinModule9809.ts:27`, `T466/BetHistoryGameMode9809.ts:50`).
- `bcnt` — **thanh hoa**. Mỗi biểu tượng thu được **trừ Scatter** cộng một điểm (ẢNH
  `9809_Content_SymbolCollectionProgress.png`). Đầy ở **30** điểm; đầy thì rải `sRwd` và trừ đi 30. REC: 5 → 18 → 34 → 37,
  rồi bước 8 mang `sRwd` ba phần tử và `bcnt: 8` (= 37 − 30 + 1 cái `F2` bước ấy ăn). Biểu tượng đặc biệt bị ăn **có** tính
  điểm dù không nằm trong bản đếm của `D` (bước 5: 15 thức ăn + 1 `F2` = 16 điểm).
- `sRwd` — `"<ký hiệu>-<chỉ số ô>"`, ba cái (`C/T468/ProgressSymbolData9809.ts:8-20`). REC bước 8:
  `["F1-0", "F3-10", "F2-22"]`, và `mx` của chính bước đó đã có `F1` ở ô 0, `F3` ở ô 10, `F2` ở ô 22.
- Cả hai thanh **đặt lại ở mỗi vòng tính tiền** (`C/T463/NormalGameDirectorModule9809.js:140-151` `_beforeSpinStart` phát
  `RESET_PROGRESS_SCATTER` và `RESET_PROGRESS_SYMBOL`), và **không** đặt lại trong lượt miễn phí
  (`C/T463/FreeGameDirectorModule9809.ts`, ẢNH `9809_Content_FreeSpins1.png`).
- Khi thanh hoa đầy mà thác đã hết chuyện để làm, server vẫn gửi **thêm một bước thác** để rải phần thưởng: REC bước 7
  không ăn gì nhưng vẫn `rRe: 1`, và bước 8 mang `sRwd`.

## 7. Núi lửa và cỡ bàn

Núi lửa `"F3"` bị ăn thì **không mất**: ô ấy thành `"F33-<n>"` và ở lại cho người chơi thấy. `<n>` chỉ là **thứ tự vẽ**:
`_getExplodeInfo` (`C/T461/GameDataStore9809.ts:96-121`) gom mọi ô tên `F33-<số>` rồi **sắp theo số đó**. REC đánh `1` rồi
`0` cho cùng một núi lửa ở hai bước liền — con số không mang nghĩa nào khác.

🔴 **Vùng nổ KHÔNG phải của ta chọn.** Client tự tính lấy từ `mx1` nó nhận được
(`C/T468/SlotTableData9809.ts:30-46` `getMatrixExplode`): mọi ô trong vòng **hai trục và hai hàng** quanh nó, **trừ bốn góc
xa** (`|Δtrục| = 2` và `|Δhàng| = 2`), và **trừ** ô nào tên bắt đầu bằng `"F"` — bốn đặc biệt và núi lửa khác sống sót; ô của
chính nó luôn bị dọn. Server phải dọn **đúng** các ô ấy, nếu không hoạt cảnh dọn một đằng và bàn sau một nẻo.

Nổ xong bàn **to thêm một trục và một hàng**, nhiều nhất 7×7 (ẢNH `9809_Content_SpecialSymbols3.png`).

🔴 **Trục mới vào BÊN TRÁI, hàng mới vào TRÊN** — ô đang ở `(trục, hàng)` chuyển sang `(trục+1, hàng+1)`. Client làm đúng
thế và không có đường nào khác: `C/T468/SlotTableData9809.ts:82-100` `convertNewMatrix` đọc ô mới `(r, l)` từ ô cũ
`(r − thêm, l − thêm)`, còn `C/T468/SlotTableModule9809.ts:191-199` dời chỉ số của núi lửa **chưa nổ** sang
`(trục + thêm) * cột_mới + (hàng + thêm)`. REC nói y như vậy: ở cú nổ giữa bước 11 và 12 của `9809_Tutorial_VND.json`, đặt
trục mới bên trái thì **14 trên 17** ô sống sót nằm đúng chỗ REC ghi (ba ô lệch đúng là ba con khủng long, chúng tự đi trong
lúc rơi); đặt bên phải chỉ được **1 trên 17**. Mọc sai chiều thì mọi ô sống sót trượt một trục khỏi chỗ người chơi vừa nhìn
nó rơi xuống.

Thời điểm nổ: client chỉ chạy hoạt cảnh khi khung nó nhận **qua được chốt của chính nó**
(`C/T461/GameDataStore9809.ts:62-67`): có `F33` trên `mx1`, `mx1` **không còn ô `"E"` nào**, **không có `payLines`**, và
`bcnt < 30`. REC khớp: bước 10 tạo ra `F33-1` nhưng `mx1` còn `"E"` ⇒ không nổ; bước 11 đổ đầy, ô `F33` rơi xuống đáy, `mx1`
đầy ⇒ nổ; bước 12 là bàn 6×6 đã dọn và đổ đầy. Vậy **dấu `F33` trên một bàn đầy buộc server gửi thêm một bước thác**, và bàn
của bước sau đó là bàn đã nổ, đã to thêm, đã rơi và đã đổ đầy.

🔴 **Bất biến hai chiều, không co giãn**: bàn của bước N+1 to hơn **khi và chỉ khi** chốt của client qua được ở bước N.
- To mà client không nổ ⇒ client giữ bàn 5×5, `mx` 36 ô tới nơi và `C/T460/VerticalCascadeModule9809.ts:207` đọc
  `positions[t][s]` quá đuôi **trong một Promise** ⇒ bàn đứng hẳn, không lỗi nào nổi lên. Đo trên luật thật: **1 trong 80**
  lượt thường và **1 trong 4,6** vòng mua (28/12).
- Client nổ mà bàn không to ⇒ mọi bàn về sau lệch một trục so với màn hình.

🔴 Bước lặng **không bảo đảm lặng**: thức ăn cũ có thể **rơi** xuống cạnh khủng long, không chỉ ô lấp mới cho ăn. Nên cờ
"đã cho xem" của server phải là **phép đọc khung vừa gửi**, không phải lời hứa đặt trước ở bước trước đó.

🔴 Hệ quả cho server: đừng rải phần thưởng của thanh hoa (§6) vào bước có `F33` chờ nổ — `bcnt ≥ 30` làm client bỏ qua
hoạt cảnh nổ. Và vì thanh hoa chỉ **phát một lần mỗi vòng quay**, khi vòng ấy đã phát rồi mà thanh lại đầy thì `bcnt < 30`
**không bao giờ** đúng lại trong cùng cơn thác: núi lửa ấy hết cửa, nên server **kết thúc cơn thác ngay** thay vì chạy tới
phanh 300 bước (đo được 1 trong 33.000 lượt thường, 1 trong 700 vòng mua). Núi lửa ở lại trên bàn, bàn giữ nguyên cỡ —
đúng cái client đang có trên màn hình.

## 8. Phiên resume

Khung vào bàn mang phiên đang mở dưới khoá `<userId>`. `_getResumeInfo` (`C/T461/GameDataStore9809.ts:246-285`) đọc theo
`ss` và lấy ra bốn thứ: bàn để tiếp, `pl` để tiếp, bàn cho hoạt cảnh đi lại, và bàn của vòng tính tiền.

| `ss` của phiên | bàn để tiếp | `pl` | bàn đi lại |
|---|---|---|---|
| 1 — vòng tính tiền | `nMx1` | `nLn` | `nMx` |
| 2 — vòng miễn phí | `fMx` | `fLn` | `fMx` |
| 81 — thác của vòng tính tiền | `nMx1` | `rLn` | `rMx` |
| 82 — thác của vòng miễn phí | `rMx` | `rLn` | `rMx` |

Khoá ngắn (`L` bảng đổi tên): `nMx` `normalGameMatrix`, `nLn` `normalGamePayLines`, `fMx` `freeGameMatrix`,
`fLn` `freeGamePayLines`, `rMx` `respinGameMatrix`, `rLn` `respinGamePayLines`; `nMx1` và `fMx1` là khoá **riêng của 9809**
(`C/T468/SlotTableData9809.ts:10`, `:98`) — bàn **cuối** của vòng tính tiền và của vòng miễn phí.

🔴 `isResume` là cờ client tự đặt, **server không gửi** (`L:7909` `_onStateResume` gọi `parseDataPS(t, true)`).

🔴 **Bàn "lần theo" (`traceWayMatrix`) KHÔNG đi qua `_getResumeInfo`**: `parseDataPS` lấy thẳng từ khoá của khung
(`C/T461/GameDataStore9809.ts:19-26`, `:56-58`) — `b = mx1 || nMx1`, rồi `fta > 0` thì `b = fMx1 || b`. Nó mới là bàn mà client
đọc **núi lửa** ra để tự chạy hoạt cảnh nổ (`:57-67`), nên khung resume phải mang nó:

| `ss` | bàn lần theo client đọc | server gửi |
|---|---|---|
| 81 — thác của vòng tính tiền | `fMx1` nếu `fta > 0`, không thì `mx1 \|\| nMx1` | `nMx1` |
| 82 — thác của vòng miễn phí | `fMx1` (trong vòng miễn phí `fta > 0` luôn) | `fMx1`, cùng ô với `rMx` |

Thiếu cả ba khoá ⇒ `b` rỗng ⇒ **không dựng `cascadeInfo`, không dựng `explodeInfo`** ⇒ núi lửa đứng im trong khi server cho
bàn to ra ở bước sau — **đứng bàn** đúng như lỗi 1 (§7). Đo trên bản phát hành: tải lại trang giữa thác của vòng miễn phí ném
`TypeError … reading 'includes'` ở `C/T465/MovingSymbolData9809.ts:12` ở mọi khung từ đó trở đi, vì `_currentMovingSymbol` không bao
giờ được gán (`C/T465/MovingSymbolModule9809.ts:372` đọc `symbolCode` của một con vật chưa ai dựng).

Đường này chỉ đi qua khi **tải lại trang giữa một thác** (`ss` 81/82); rời bàn rồi vào lại giữa hai lượt miễn phí (`ss` 2) không chạm
nó, vì `fMx` đủ cho `freeGameMatrix`.

🔴 **Không gửi `rLn` ở 81/82.** Chốt nổ của client là `!payLines && !resumePl` (`:63`): còn một dòng trả trên khung resume
nghĩa là "bước này có ăn, đừng nổ", và nó dập đúng hoạt cảnh mà bàn lần theo được mang theo để chạy. Cột `pl` của bảng trên là
những gì `_getResumeInfo` ĐỌC, không phải những gì server gửi.

## 9. Không có hũ

Game này **không có hũ nào**. Ba chứng cứ độc lập:

1. Bundle không có lớp hũ nào và `GameConfig9809.ts` không có `JP_NAMES`; `JP_PREFIX_EVENT = "9809_"` chỉ là tiền tố sự kiện.
2. LOBBY: ô `kts_9809` có `jackPotType: ""` và không có dòng `mucCuocJackpots` nào, ở **cả hai** cổng.
3. REC mang `"trialJpl": []` ở mọi bước.

Hệ quả trong backend: **không** có dòng `game.cc30_slot_pool` nào, **không** có dòng `Cc30LobbyTiles`, **không** có tên
trong `JackpotCodes.Names`, và `ICc30Slot.Jackpots` là `JackpotLadder.None` (thêm ở tầng họ, commit `f32faba9d`).

## 10. Mua tính năng: CÓ, và server phải phục vụ

> 🔴 Sửa ngày 28/12: mục này trước đây viết "không có trên bản này". **Sai** — phép kiểm đã nói dối: nó `grep` uuid nguyên dạng
> trong `.fire`, mà Cocos 2.x ghi script trong cảnh bằng **uuid nén** (`cc.js._getClassId`), nên 0 lần tìm thấy không chứng minh gì.
> Và nó soi `g9809-VI.fire`, là cảnh **nạp**, không phải cảnh chơi. Cách kiểm đúng: nén uuid rồi tìm trong `g9809L.fire` /
> `g9809H.fire` (5 ký tự hex đầu + base64 từng 3 hex còn lại).

`GameConfig9809.ts:19` có `HAS_BUY_FEATURE = true`, và cảnh chơi **cắm đủ cả ba phần**:

| Script | uuid | uuid nén | Nút trong `g9809L.fire` |
|---|---|---|---|
| `scripts/T259/BuyFeatureButton.ts` | `e74be6d1-…` | `e74bebRNxxP8YfemJnf1Dd5` | `Canvas/Director/UIManager/TopButton/BuyFeatureButton` (**đang bật**, có `cc.Button`) |
| `…/ktek_slotv3_9809/scripts/T467/BuyFeatureModule9809.ts` | `a33df9bd-…` | `a33dfm9e9tNvYzZDqDDwvKU` | `Canvas/Director/PopupControl/BuyFeatureModule` (tắt sẵn, nút mở ra) |
| `scripts/T259/BuyFeatureConfig.ts` | `31ff570c-…` | `31ff5cMC79EspF7Uj6VNmSd` | cùng nút ấy — `PREFIX_EXTRA_BET = "1"`, `CONTEXT_TEXT = "FREE SPINS"` |

### 10.1 Luồng của client

1. `BuyFeatureButton.onBtnBuyFeature` (`T259/BuyFeatureButton.ts:36-45`) mở popup khi `HAS_BUY_FEATURE`.
2. Popup hiện giá `getTotalExtraBet(betKey, "1")` = `extraBets["1"] × mainBets[betKey]`
   (`T259/BuyFeatureModule.ts:68-71`, `L:2496-2498`) — **`extraBets` là HỆ SỐ nhân cược chính**, không phải số xu
   (`L:2204-2211`: `totalBet = betValue * extraBetValue`, và `extraBetValue` rơi về `1` cho khoá không có — `L:2160-2165`).
3. Bấm xác nhận ⇒ `SEND_BUY_FEATURE_SPIN_REQUEST(betKey, "1")` (`BuyFeatureModule.ts:79-84`), kịch bản
   `makeScriptBuyFeatureSpin` (`L:5375-5393`) chạy theo thứ tự: kiểm đủ tiền → **trừ ví ngay bằng
   `getTotalExtraBet`** (`L:5695-5704`) → gửi **đúng lệnh `ng` thường** với `bId = betKey + "1"` (`L:5385`, `:9838`,
   `triggerSpinRequest` `L:9715-9736`).

⇒ Trên dây **không có lệnh mới nào**: vòng mua là một `ng` với bậc phụ `"1"`.

### 10.2 Server phải trả gì

- `exD.eb` trong `jg`: `"0;1,1;17"` — khoá `0` là lượt thường (hệ số 1), khoá `1` là vòng mua. Thiếu `eb` thì popup báo
  giá bằng cược thường, ví client bị trừ sai và `ng {bId:"…1"}` bị server từ chối: ví trên màn hình lệch sổ cái.
- `exD.mb` vẫn **một dòng một bậc cược** (mười dòng), không phải một dòng mỗi cặp (bậc cược × bậc phụ).
- Một `ng` với bậc phụ `1` tiêu `KhungLongGame.BuyCoins` xu của bậc cược ấy và **chắc chắn** mở 5 vòng miễn phí
  (`KhungLongSession.Forced`), còn lại chơi đúng luật thường — giá đo theo chính luật ấy (thiết kế §5).
- **Lệnh của admin không áp lên lượt mua** (`KhungLongGame.Fits` đòi bậc phụ `0`): lệnh nằm chờ lượt thường kế tiếp,
  không bị ăn mất (`Cc30SlotSessionStore.ReadLeversAsync`).
- 🔴 **Auto thua thì CÓ chạm lượt mua** (sửa 28/12; dòng cũ ở đây viết ngược). Trên dây thì **không thấy gì khác**: vẫn `jg`
  ấy, vẫn 5 vòng miễn phí, chỉ là không vòng nào ăn gì — không ô nào của khung mang cờ ấy, không ô nào chỉ phiên đói mới có
  (`KhungLongFramesTests.The_starved_flag_never_reaches_the_client`). Người chơi thấy một vòng mua xui. Luật: thiết kế §8.1.

## 11. Những ô bản ghi có mà client không đọc

Gửi hay không cũng vậy; bản này **không gửi**, để khung nói đúng những gì client dùng:

| Ô | Vì sao bỏ |
|---|---|
| `preId` | không có nơi nào trong `scripts/` hay bundle đọc nó |
| `cwa` | không có nơi nào đọc nó; biểu ngữ đếm theo `wat`, tổng của một vòng nằm ở `bwa` |
| `trialJpl` | danh sách hũ chơi thử; game không có hũ (§9) |
| `isFinishedTutorial` | của riêng tệp hướng dẫn |
| `wallet`, `bt`, `rt` | ví và mốc thời gian do tầng cc30 chung lo |
| `F33` trong bản đếm của `D` | REC có `F33|1` bên cạnh `F3|1` cho cùng một núi lửa; `rawSymbolWild` chỉ tìm khoá thức ăn, và `bcnt` chỉ cộng một điểm cho cái `F3` — gửi thêm khoá ấy không đổi gì |

## 12. Câu đã chốt

1. **Một phiên = một vòng tính tiền** và tất cả những gì nó kéo theo: thác của nó, lượt miễn phí nó mở, thác của từng vòng
   miễn phí. Cỡ bàn, cấp thức ăn, `bcnt`, `scnt` đều là của phiên ấy và bắt đầu lại ở vòng tính tiền sau (§6) ⇒
   `TrialCarries = Cc30SlotCarries.None`, không ghi `carry` nào.
2. **Một bước thác = một lệnh `rg`.** Client tự gửi; `rRe: 1` là lời mời gửi nó.
3. **Thác hết khi một bước không ăn gì** — và chỉ khi ấy, trừ hai việc còn dở buộc thêm một bước: một `F33` chờ nổ (§7) và
   một thanh hoa đầy chờ rải (§6).
4. **Vùng nổ và cách rơi là của client tính được**, nên server phải khớp từng ô (§7, `KhungLongBoard.Blast`).
5. `fa` ở REC chỉ cộng tiền của các bước `ss = 2`, bỏ tiền các bước thác của chúng. Bản này gửi **cả lượt miễn phí** —
   client 9809 không đọc ô ấy ở đâu cả (§11), nên đúng vẫn hơn chép lỗi.
