# Hợp đồng dây — Plinko (608, client 270) đời B (Go88, Hitclub)

Ngày: 2026-12-27 · Trạng thái: HIỆN HÀNH — dây Plinko trong client đời B (Go88, Hitclub). Họ game mới, chưa có ở Sunwin.

Mục lục: 1 Phong bì và định tuyến · 2 Lệnh client gửi · 3 Khung server gửi · 4 Bàn đinh và thanh Lượt Quay ·
5 Vòng quay may mắn · 6 Mini game · 7 Thử Vận May · 8 Hũ · 9 Tiền: một lần quay là một giao dịch · 10 Hitclub khác gì ·
11 🔴 Bẫy của client — bất biến phải giữ · 12 Câu hỏi mở

**Nguồn** (HEAD lúc đọc):
- Go88 `Client/go88-m1`, HEAD `e0ac4b3df`, gốc `assets/scripts/`, Plinko ở `T649/`;
- Hitclub `Client/hitclub`, HEAD `fa790affa`: **cùng tệp từng byte**, chỉ khác số thư mục import (Plinko ở `T650/`) — đo ở §10;
- backend: làn `game/plinko` trên `main daf1856f6`.

Ký hiệu: **[ĐỌC]** — mở đúng dòng đó ngày 2026-12-27; **[ĐO]** — phép đo trên tệp, có nêu cách; **[CHỌN]** — ta chọn, client
không ép (luật, trọng số, tỉ lệ trả).

Viết tắt — client Go88 dưới `assets/scripts/T649/` (trừ khi ghi khác):

| Viết tắt | Tệp | Viết tắt | Tệp |
|---|---|---|---|
| PM | `PlinkoMessage.ts` | PMGD | `PlinkoMiniGameData.ts` |
| PRH | `PlinkoRequestHandle.ts` | PMGC | `PlinkoMiniGameController.ts` |
| PC | `PlinkoController.ts` | PW | `PlinkoWheel.ts` |
| PCM | `PlinkoCommon.ts` | MCH | `../T642/MessageCardGameHandler.ts` |

Mã của ta, dưới `backend/src/`:

| Viết tắt | Tệp |
|---|---|
| PWI | `Platform.Protocol/Plinko/PlinkoWire.cs` |
| PF | `Platform.Protocol/Plinko/PlinkoFrames.cs` |
| PWR | `Platform.GameHost/Games/Plinko/PlinkoWires.cs` |
| PCMD | `Platform.GameHost/Games/Plinko/PlinkoCommands.cs` |
| PSS | `Platform.Infrastructure/Games/Plinko/PlinkoSpinStore.cs` |
| BOARD · WHEEL · MINI · METER | `Games.Plinko/Board.cs` · `LuckyWheel.cs` · `MiniGame.cs` · `Meter.cs` |

---

## 1. Phong bì và định tuyến

| Hạng mục | Dây | Nguồn |
|---|---|---|
| Socket | Socket mini, zone `"MiniGame"` — chung với Tài Xỉu và các mini slot. Đăng nhập, ping/pong: `HOP-DONG-TAI-XIU.md` §1 | PRH:12-14 [ĐỌC] |
| Khung lên | `["6","MiniGame","plinkoPlugin",{cmd,…}]`, gửi bằng `JSON.stringify` (chỉ JSON văn bản) | PRH:20-26, 31-34, 38-42 [ĐỌC] |
| Kiểu `[0]` | **Chuỗi** `"6"` (khác mini slot, nơi `[0]` là số 6) | PRH:20 [ĐỌC] |
| Khung xuống | `[5,{cmd,…}]` → `onReceiveMessageMiniGame(t,e,i)`, rẽ theo `i.cmd` | PC:258-304 [ĐỌC] |
| Lọc game | Chỉ 1304 kiểm `i.gid == GAME.PLINKO`; **1902, 1901, 1903, 1907, 1908, 1302 KHÔNG mang `gid`** và không bị lọc | PC:281 [ĐỌC] |
| gid của client | `GAME.PLINKO = 270`; ô sảnh `vgs_270`; bundle `subgames/plinko`; scene `Plinko` | MCH:116, 179 [ĐỌC] |
| gid chuẩn của ta | **608**, họ mới. Dây đời B ánh xạ 270 ⇄ 608 ở một chỗ: `PlinkoWire.ClientGameId` | PWI; PlinkoGame.cs:18-21 |
| Định tuyến phía ta | Theo (zone, plugin, cmd) như mọi lệnh khác: `ZoneCommand` ở PCMD, không bao giờ theo `cmd` trần (CLAUDE.md §8) | PCMD |

**1302 dùng chung với mini slot.** Ở client, 1302 là ERROR_MESSAGE của Plinko (PM:8) nhưng cũng là trả lời SPIN của mini slot.
Hai game khác plugin (`plinkoPlugin` ≠ `slotMachinePlugin`), nên định tuyến theo (zone, plugin, cmd) không lẫn. Ta trả lỗi của một
lần quay **trên chính lệnh đã hỏi** (1901 hoặc 1903) kèm ô `mgs`, vì chỉ đường đó mới mở lại nút cho người chơi (§3.6).

---

## 2. Lệnh client gửi — đúng ba lệnh

| cmd | Tên | Thân | Khi nào | Nguồn |
|---|---|---|---|---|
| 1902 | SUBSCRIBLE | `{cmd, gid:270}` | Vào scene | PRH:30-36 [ĐỌC] |
| 1901 | SPIN_NORMAL | `{cmd, b, nB, aid:1, gid:270}` | Bấm thả bi; `b` là **tiền cược một bi**, `nB` là số bi | PRH:18-29 [ĐỌC] |
| 1903 | TEST_LUCKY | `{cmd, b, gid:270}` | Bấm "Thử Vận May" | PRH:37-44 [ĐỌC] |

- `b` ∈ `lsBetLevel = [100, 500, 1000, 5000, 10000]` (PC:96) · `nB` ∈ `lsCountBallDropsPerSpin = [10, 30, 60]` (PC:97) [ĐỌC].
  Một lần quay cược `b × nB` (PC:193-195 `TotalBet`) [ĐỌC].
- Client chặn `b <= 0` trước khi gửi (PRH:19) nhưng **không** chặn gì khác: ta kiểm lại cả hai và từ chối `InvalidBet`.
- `aid:1` ghi cứng, ta bỏ qua.
- Client **không gửi gì khác**: không có lệnh xin lịch sử, không có lệnh rời bàn, không có lệnh cho mini game — mini game chạy
  hoàn toàn bằng dữ liệu đã nhận (§6). [ĐO] `grep -n "PlinkoRequestHandle.getInstance()" T649/*.ts` ra đúng ba hàm được gọi:
  `subscribe` (PC:249, 368, 372, 401 — vào scene và mỗi lần nối lại), `testLuckySpin` (PC:446), `spin` (PC:510).

---

## 3. Khung server gửi

### 3.1 1902 — trả lời subscribe

```json
[5, {"cmd":1902, "sid":0, "iF":true, "aBn":[0,0.2,0.5,2,6,25,150,1000],
     "bs":[{"b":100,"cP":0,"tP":35000}, …], "Js":[{"b":100,"J":500000}, …]}]
```

| Ô | Nghĩa | Nguồn |
|---|---|---|
| `aBn` | **Mọi hệ số của bàn**, client tự sắp tăng dần và giữ làm `lsHeSoConfig` | PC:324-326 [ĐỌC] |
| `bs` | Thanh "Thử Vận May" từng mức cược: `b` mức cược, `cP` điểm đang có, `tP` điểm đầy | PC:714-731 [ĐỌC] |
| `Js` | Hũ từng mức cược: `b` mức cược, `J` số tiền | PC:732-745 [ĐỌC] |
| `iF` | Bật ba thẻ hướng dẫn — chỉ lần đầu người chơi vào game | PC:267 [ĐỌC] |
| `sid` | Client gán vào `sessionID`; không dùng lại ở lệnh nào | PC:265 [ĐỌC] |

### 3.2 1901 — trả lời một lần quay

```json
[5, {"cmd":1901, "sid":12345, "iLw":false, "mLw":0, "wALw":0, "wMn1":false, "wMn2":false,
     "tWA":1200, "rs":[{"bn":0.2,"sP":0,"wA":20,"p":0}, …]}]
```

| Ô | Nghĩa | Nguồn |
|---|---|---|
| `rs[]` | Một phần tử mỗi bi, **đúng `nB` phần tử**, theo thứ tự rơi | PC:519-542 [ĐỌC] |
| `rs[].bn` | Hệ số ô bi rơi vào. 🔴 Phải là **một phần tử của `aBn`**, so bằng `===` | PCM:229-263 [ĐỌC] |
| `rs[].wA` | Tiền bi đó trả | PC:481-500 [ĐỌC] |
| `rs[].p` | Điểm bi đó cộng vào thanh Thử Vận May; `> 0` làm client chọn đường đi qua đinh thưởng | PC:481-500; PCM:229-263 [ĐỌC] |
| `rs[].sP` | Phần bi đó nạp vào thanh **Lượt Quay** — **phân số của 1**, không phải phần trăm | PCM:264-292 [ĐỌC] |
| `iLw` | Có vòng quay may mắn sau khi bi rơi hết | PC:519-525; 601-647 [ĐỌC] |
| `mLw` | Hệ số vòng quay dừng lại (0 = ô BONUS) | PC:521; PW:59-100 [ĐỌC] |
| `wALw` | **Tiền** vòng quay trả. Client KHÔNG nhân: nó hiện đúng số này | PC:522, 615 [ĐỌC] |
| `wMn1`, `wMn2` | Có mini game vòng 1 / vòng 2 | PC:523-524, 620-646 [ĐỌC] |
| `tWA` | **Tổng tiền cả lần quay** — bi + vòng quay + mini game + hũ. Client đếm số dư lên tới đây và so với `10 × TotalBet` để bật Big Win | PC:526-531, 649-657 [ĐỌC] |
| `sid` | Mã lần quay; client gán vào `sessionID` | PC:276 [ĐỌC] |

### 3.3 1908 — cả mini game

```json
[5, {"cmd":1908, "sid":12345,
     "1":[{"sid":12345,"cLv":1,"nLv":2,"iLw":true,"mLw":2,"wALw":2000,"tP":35000,"tWA":9000,"iJ":false,"jpM":0,"nB":40}, …],
     "2":[ … ]}]
```

- Khoá là **chuỗi** `"1"` (vòng một) và `"2"` (vòng hai); client hỏi bằng `hasOwnProperty("1")` / `("2")` — PMGD:21, 47 [ĐỌC].
- Mỗi phần tử là một **cấp**: `cLv` đếm **từ 1** (client đọc bi vào `lsLevels[cLv - 1]`, PMGD:77-90) [ĐỌC]; `nLv` là cấp kế
  (0 nếu hết); `nB` số bi của cấp; `tP` vòng điểm của cấp (mặc định client 35000 nếu thiếu, PMGD:33) [ĐỌC]; `iLw`/`mLw`/`wALw`
  vòng quay của cấp; `iJ`/`jpM` nổ hũ; `tWA` tiền cấp đó trả.

### 3.4 1907 — bi của một cấp

```json
[5, {"cmd":1907, "id":1, "cLv":1, "rs":[{"wA":100,"p":0,"sP":0,"bn":0.5}, …]}]
```

`id` 1 hay 2 là vòng; `cLv` cấp (đếm từ 1); `rs[]` như §3.2 — PMGD:77-92 [ĐỌC].

🔴 **Mọi 1907 phải đi cùng lượt với 1908.** Khi một cấp bắt đầu, client thả **đúng những bi nó đang giữ** và không hỏi thêm
(PMGC:152-161) [ĐỌC]; cấp nào chưa có bi thì màn hình đứng im. Ta gửi `[1901, 1908, 1907 × số cấp, 1304]` trong một lượt
(PWR `Spun`).

### 3.5 1304 — hũ

```json
[5, {"cmd":1304, "gid":270, "Js":[{"b":100,"J":500123}, …]}]
```

Chỉ khung này mang `gid`; thiếu hoặc sai gid thì client bỏ im lặng — PC:280-281 [ĐỌC].

### 3.6 Từ chối và lỗi

- Từ chối một lần quay: trả **trên chính cmd đã hỏi** kèm `mgs` — 1901 có `mgs` ⇒ client hiện hộp thoại, bật lại nút thả bi và
  nút mũi tên, xoá dữ liệu phiên (PC:269-275); 1903 có `mgs` ⇒ tương tự (PC:293-305) [ĐỌC].
- 1302 chỉ dùng cho lỗi ngoài hai lệnh đó: client hiện hộp thoại rồi mở lại nút (PC:261-263) [ĐỌC].
- Câu chữ tiếng Việt gom ở `PlinkoMessages` (PWI).

| Từ chối | Câu |
|---|---|
| `InvalidBet` | "Mức cược không hợp lệ." |
| `GameClosed` | "Trò chơi đang bảo trì." |
| `InsufficientFunds` | "Số dư không đủ." |
| `SessionEnded` | "Phiên đăng nhập đã kết thúc." |
| `NotEnoughPoints` | "Chưa đủ điểm để thử vận may." |
| `MeterChanged` | "Vui lòng thử lại." |

---

## 4. Bàn đinh và thanh Lượt Quay [CHỌN]

- 8 bậc, 15 ô: hệ số `[0, 0.2, 0.5, 2, 6, 25, 150, 1000]`, ô giữa (bậc 0) là **0 và là ô Lượt Quay** — BOARD.
- Trọng số một bi (phần triệu): `225326, 183289, 122192, 61096, 18000, 2500, 250, 10` cho bậc 0…7, hai bên bậc > 0 chia đôi.
  Tổng **đúng 1 000 000**, khẳng định ngay trong `static Board()` — hỏng là ném lúc nạp lớp (BOARD).
- Bi vào ô giữa nạp thanh Lượt Quay. Ngưỡng đầy: **5** bi ở 10 bi/lần quay, **10** ở 30, **16** ở 60 (WHEEL `BarThresholds`).
  Ta gửi `sP = 1/ngưỡng` cho mỗi bi giữa, **bi thứ ngưỡng lấy phần dư** để tổng đúng 1 — client chỉ nổ khi
  `progress >= .9999999` (PCM:264-292) [ĐỌC]; cộng dồn số thập phân thiếu một phần tỉ là thanh không bao giờ đầy.
- Bi không vào ô giữa gửi `sP = 0`.

---

## 5. Vòng quay may mắn [CHỌN]

- Chỉ quay khi thanh Lượt Quay đầy trong chính lần quay đó.
- Ô dừng được của client: `0.5, 1, 2, 5, 10, 20, 100` và **BONUS** (`mLw = 0`) — PW:59-100 [ĐỌC]. Trọng số ta đặt:
  `300, 280, 200, 120, 55, 24, 1` và BONUS `20`.
- `wALw` = `mLw × b` (cược **một bi**), ô BONUS trả 0 và mở mini game.
- 🔴 Hệ số ngoài bảy ô đó (và khác 0) ⇒ không có animation dừng ⇒ `rollDoneFunction` không bao giờ chạy ⇒ treo màn hình
  (PW:47-55 bỏ qua animation tên chứa "appear") [ĐỌC]. `LuckyWheel.IsDrawable` chặn ở tầng luật.

---

## 6. Mini game [CHỌN]

- Vào bằng ô BONUS của vòng quay chính, hoặc bằng "Thử Vận May" thắng (§7).
- Vòng một: 1 hoặc 2 cấp (cấp hai 40 %). Vòng hai: 10 %. Số bi cấp một bốc trong `20, 30, … 100`; cấp hai trong `40, 60, 80, 100`.
- 🔴 Bánh xe bi thưởng vẽ **`nB / 2^(cLv−1)`** và chỉ có animation cho `20, 30, … 100` (PMGC:314-338; PW:101-142) [ĐỌC].
  Vì vậy cấp hai chỉ nhận số bi chia hết cho 2 và thương vẫn trong bảng. `MiniGameRules.IsDrawableBallCount` giữ điều này, có test
  đi hết mọi thang server sinh được.
- Mỗi cấp có 25 % vòng quay (bảng ô **không có BONUS** — PW:143-177 [ĐỌC]), 0,2 % nổ hũ.
- Bi mini game **không cược gì**: chúng không góp hũ và không tính vào tiền cược.
- 🔴 Một lượt mini game **không trả gì cả** thì không có bút toán nào để ghi (sổ cái đòi ≥ 2 bút toán, `LDG02`). Luật đặt một sàn:
  bi cuối của cấp một rơi ra ngoài ô giữa nếu mọi bi đều vào ô giữa (MINI `DrawFalls`, một lần trong 10¹³).

---

## 7. Thử Vận May

- Vòng điểm: `tP = 35 000` mỗi mức cược, lưu **theo người chơi × mức cược** (`game.plinko_meter`).
- Mỗi bi có 12,5 % mang `p = 134` điểm (METER). Client bật nút khi `cP/tP ≥ 1 %` (PC:574) [ĐỌC].
- Bấm nút: ta tung một lần, xác suất thắng = `cP / tP`, rồi **xoá sạch điểm** dù thắng hay thua (PC:430-440 cũng đặt
  `currentPoint = 0` ngay) [ĐỌC]. Thắng ⇒ mở một mini game (gửi 1903 `w:true`, rồi 1908 + 1907).
- Chống bấm hai lần: xoá điểm bằng `UPDATE … WHERE points = <giá trị đã đọc>` và đòi đúng 1 dòng; lần thứ hai nhận
  `MeterChanged`. Cùng `request_id` thì đọc lại kết quả cũ từ `game.plinko_try` (PSS).
- Lượt **thua** không chuyển đồng nào nên chạy trong giao dịch thường, không qua sổ cái; lượt **thắng** là một giao dịch sổ cái
  đầy đủ (§9).

---

## 8. Hũ

- Một hũ cho mỗi mức cược, tài khoản sổ cái `AccountKind.PlinkoJackpot = 80`, hạt giống `5 000 × mức cược`, góp **1 %** tiền cược
  (`JackpotContributionBp = 100`).
- Nổ trong mini game (0,2 % mỗi cấp): trả cả hũ, rồi hũ được nạp lại hạt giống trong **cùng** giao dịch.
- Admin ép nổ: trang P8 (gói 4).

---

## 9. Tiền: một lần quay là một giao dịch

- Một 1901 = **một** giao dịch sổ cái: cược, mọi bi, vòng quay, cả hai mini game và hũ. Khoá chống trùng
  `pk:spin:<request_id>`; tham chiếu `(LedgerReferenceKind.PlinkoSpin = 48, spin_id)`; khoá dòng: ví người chơi, quỹ nhà, hũ của
  mức cược.
- 1907/1908 chỉ là trình bày, gửi **sau COMMIT** (PCMD).
- Bút toán: `ví = trả − cược` · `hũ = góp + nạp lại − trả hũ` · `quỹ nhà = cược − góp − trả − nạp lại`. Tổng bằng 0.
- Đọc lại một `request_id` đã quay trả **đúng khung cũ**: chỉ phần ngẫu nhiên được lưu (`steps`, `meter_points`, `wheel_bp`,
  `mini`), mọi thứ còn lại tính lại bằng chính hàm luật đã sinh ra nó (PSS `ReadTakenAsync`).

---

## 10. Hitclub khác gì

Không khác gì. [ĐO] `diff` bảy tệp Plinko của hai client sau khi che số thư mục import (`sed 's#\.\./T[0-9]\{3\}/#../TXXX/#g'`)
ra **0 dòng** cho `PlinkoController`, `PlinkoCommon`, `PlinkoMiniGameData`, `PlinkoMessage`, `PlinkoRequestHandle`, `PlinkoWheel`,
`PlinkoMiniGameController`. Nên mọi `file:dòng` ở trên đúng cho cả hai; chỉ đổi `T649/` → `T650/`.

---

## 11. 🔴 Bẫy của client — bất biến phải giữ

| Bẫy | Hậu quả | Chốt |
|---|---|---|
| `bn` không có trong `aBn` | Client **bỏ bi**, không đếm ⇒ lần quay không bao giờ kết thúc, nút khoá vĩnh viễn (PC:481-500 kiểm `null != s`) | `Board.Multipliers` là nguồn duy nhất của cả `aBn` lẫn `bn` |
| `mLw` ngoài bảy ô (và ≠ 0) | Vòng quay không có animation dừng ⇒ treo | `LuckyWheel.IsDrawable` |
| `nB / 2^(cLv−1)` ngoài `20…100` | Bánh xe bi thưởng không dừng ⇒ treo | `MiniGameRules.IsDrawableBallCount` + CHECK trong V890 |
| Tổng `sP` < 1 | Thanh Lượt Quay không đầy dù đủ bi | bi cuối lấy phần dư |
| 1907 đến sau khi cấp bắt đầu | Cấp không có bi, màn hình đứng | gửi mọi 1907 cùng lượt với 1908 |
| Thiếu `gid` ở 1304 | Hũ không cập nhật, im lặng | `PlinkoFrames.Jackpots` luôn ghi `gid` |
| Đặt tên tự động (`camelCase`) | `aBn` → `abn`, client đọc `undefined` | mọi ô viết tay trong `PlinkoFrames` |

---

## 12. Lịch sử mọi game

Lần quay hiện ở hai chỗ: nút "Lịch sử cược" trong menu của chính cảnh (§12.1) và tab "Lịch sử cược" của hộp hồ sơ — lịch sử mọi game
([`HOP-DONG-DANG-NHAP.md`](HOP-DONG-DANG-NHAP.md) §4.9), mục này. Ô "Cược" ở đó ĐỌC chi tiết vì `vgs_270` nằm trong `allowShowGameYourBet`
(`T607/RMCGameYourBetOK.ts`:32, Hitclub cùng dòng).

🔴 Bản đầu của mục này ghi "cảnh không có nút lịch sử của riêng nó" vì chỉ tìm trong `assets/scripts`. Menu của cảnh nằm ở bundle con
(`assets/subgames/plinko/scripts/…/PopupBackPlinko.ts`), nên nút ấy có từ đầu mà máy chủ trả trang trống (chủ dự án thấy 29/12). Tìm nút
của một cảnh thì tìm cả `assets/`.

- **Một dòng một lần quay**, khoá sổ cái `LedgerReferenceKind.PlinkoSpin` (48): `HistoryRounds.PlinkoSpinsAsync` đọc thẳng `game.plinko_spin`.
  Ván quyết toán ngay khi dòng được ghi (§9) nên không có lần quay "chưa xong" và không bao giờ có huỷ-hoàn.
- **"Cược" lấy từ dòng của chính lần quay** (`SpinStake` = `total_bet`), không lấy cử động trên ví: cược và trả là MỘT bút toán nên ví chỉ
  đổi bằng phần ròng — y như slot. Mini game của một "Thử Vận May" thắng (kind 2) cược 0 ⇒ **không nhiệm vụ nào đếm nó**
  (`GameHistory.ReadEndedRoundsAsync` bỏ ván cược 0), nhưng vẫn là một dòng lịch sử.
- **Chữ**: `Cược <tiền>` · `<n> bi: <k> ô <hệ số>×, …` (ô trả cao trước), rồi `vòng quay <hệ số>×` / `vòng quay BONUS`, `mini game <n> cấp`
  (`+ <n> cấp` nếu có vòng hai), `nổ hũ`. Lần "Thử Vận May": `Thử vận may` + `mini game …`. Tên game: `Plinko`
  (`HistoryWords.ServiceOf`, đúng `gameName` của ô sảnh `vgs_270`); `gameNameConvert` không có khoá nào cho nó nên client in thẳng.
- **`game_your_bet`**: `AllGamesCell.Plinko` → JSON mang **cả hai** nhánh của ô (bảng ở §4.9). Mặc định `isGYBUseFE` tắt nên ô in `sm`;
  nếu cổng bật nó, các số `b`, `nB`, `tWA`, `mG`, `mNs`, `jpa` đủ để ô tự viết chữ.
- Chốt: `GenBAllGamesGuardTests` (608 ⇒ `PlinkoSpin`, ô phải khác `None`) · `AllGamesDetailHistoryTests` (ván ép 150×: "Cược" = cả tiền cược
  dù ví chỉ đổi phần ròng).

### 12.1 "Lịch sử cược" trong menu của cảnh

Nút `btnLSC` của menu (`PopupBackPlinko.onClickLSC`, hitclub `T650`, go88 `T649`) nạp prefab `LSC/LSCPlinko` (`PopupLSCPlinko` ⊂
`SlotLSCView`) rồi hỏi như mọi game đời B, kèm phiên: `GET {bet_history_url}/?from=<bỏ qua>&size=6&game_id=vgs_270` (`T075/SlotLSCView.ts`).

- **Một dòng một lần quay của người đang hỏi**, cả hai loại (thả bi có cược; mini game của một "Thử Vận May" thắng), và xen vào theo giờ là
  **những lần "Thử Vận May" thua**: chúng không mở ván nào nên chỉ nằm ở `game.plinko_try`. `total` đếm cả ba. Nguồn:
  `PlinkoHistoryStore.ReadPlayerBetsAsync`; trang được cắt theo giờ trước, rồi mới đọc bi và mini game của đúng các dòng ấy.
- **Ô một dòng** (`LSCPlinkoItem.initValue`): giờ `created_time_ts` · mức cược `game_bet_value` (tiền một bi) · tổng cược `game_stake` ·
  thắng thua `game_winlost` (ròng) · số phiên lấy từ `sid` trong `game_your_bet`.
  - `game_stake` 0 in "Thử vận may". Cùng `game_ticket_status` `"Lose"` thì in 0 và **tắt nút chi tiết**: đó là lần thử thua, dòng mang
    `id` 0, `game_winlost` 0 và không có `game_your_bet`.
- **`game_your_bet` là chuỗi JSON** cho popup chi tiết (`LSCPlinkoDetail.setupDetail`, `LSCPlinkoDetailItem`):

| Khoá | Nghĩa |
|---|---|
| `sid`, `b`, `tWA`, `jpa` | số phiên, tiền một bi, tổng trả, tiền hũ |
| `mG` | lượt thả chính, chỉ có khi lần quay thả bi |
| `mNs.mNG1[]`, `mNs.mNG2[]` | mini game vòng một và vòng hai, mỗi cấp một hàng, `cLv` đếm từ 1 |

  Một hàng: `nB` số bi; `wA02M`, `wA05M`, `wA2M`, `wA6M`, `wA25M`, `wA150M`, `wA1000M` là **số bi** rơi vào từng ô trả tiền (client gọi
  `.toString()` không kiểm, thiếu một khoá là popup ném lỗi); `wA` tiền các ô trả; `wALw`, `lWBns` tiền và hệ số của vòng quay may mắn —
  không có vòng quay thì không có `lWBns`, 0 là BONUS, in "Bonus Game" —; `Js` tiền hũ, ở cấp nổ. Popup có 9 hàng, một lần quay cần nhiều
  nhất 5.
- Chốt: `GenBBetHistoryTests.Plinko_s_history_…` (API thật, PostgreSQL thật: đúng bộ khoá, thứ tự, trang, dòng của người khác không lọt
  vào); bước 7 của `e2e/genb-plinko-flow.mjs` mở từng popup bằng nút của chính cảnh ở hai cổng.

---

## 13. Bảng hũ của chính cảnh Plinko

Nút lịch sử hũ trong cảnh (`PlinkoController.onClickedLSHBtn`, go88 T649:462-479; hitclub T650 cùng chỗ) nạp prefab
`Slots/LSHView_Plinko` (thành phần `LSHPlinko` ⊂ `SlotLSHView`) rồi gọi `showData(GAME.PLINKO)` với `GAME.PLINKO = 270`
(`T642/MessageCardGameHandler.ts:116`). `SlotLSHView.showData` (`T074/SlotLSHView.ts:43`) gửi **không kèm phiên**:

```
GET {jackpot_history_url}?game_id=270&offset=<trang × 9>&limit=9
```

tức `/api/history/jackpots`, đúng tuyến mọi game đời B dùng chung (`SimmsJsonRest.Boards.cs`).

- **Nguồn**: `game.plinko_spin` có `jackpot_won > 0`, mới nhất trước (`ix_plinko_spin_pops`, V890) — đọc thẳng bảng ván của mình,
  **y như các mini slot**. Hũ Plinko là tiền của tài khoản riêng (`AccountKind.PlinkoJackpot`), không phải hũ dùng chung
  `game.jackpot_pop`, thứ mà V031 ghi rõ "là con số bên cạnh game, không bao giờ là tiền" — hai mô hình không trộn.
- **Cộng lần nổ ảo** (chủ dự án 29/12: bảng trống), theo khuôn chung `CrowdPops` với Trên Dưới: năm hũ, trung bình một lần nổ mỗi
  1,5 · 3 · 5 · 8 · 15 ngày từ mức cược thấp lên cao (`PlinkoVirtualPops`), mang tên của đám đông, xếp chung theo giờ với lần nổ thật. Một
  phần mười là "Thử vận may" (`totalBet` 0), còn lại cược 10, 30 hoặc 60 bi. Người nổ hũ hôm ấy có trên bảng xếp hạng cùng ngày (§13.1).
  Số ảo chỉ có trong câu trả lời: không DB, không sổ cái, không đổi số hũ. Tắt top của 608 thì lần nổ ảo cũng tắt.
- **Cả hai loại ván**: mini game của một "Thử Vận May" thắng (kind 2) cũng nổ hũ được và cược 0; dòng của nó mang `totalBet` 0, và
  chính ô của client đọc số 0 đó để in chữ "Thử vận may" (`T648/LSHPlinkoItem.ts:29-33`, hitclub `T649` cùng dòng).
- **Ô một dòng** (`LSHPlinkoItem.initValue`): `timestamp` (mili giây) · `content.displayName` · `content.betting` (mức cược) ·
  `content.sessionId` (in "#…") · `content.totalBet` · tiền thắng đọc `content.jackpotWin` → `content.jackpot` → `content.jackpotCredit`
  → "-". Dòng mang `jackpot`, ô mà mọi bảng khác cũng mang; không mang `symbols` (Plinko không có cuộn hình).
- Chốt: `GenBBoardsTests.The_jackpot_history_of_plinko_…` — API thật, PostgreSQL thật, ghim đúng bộ khoá
  `displayName, betting, jackpot, gameId, sessionId, totalBet`, ván không nổ không có mặt, hỏi bằng 608 thì rỗng.
  Đột biến: đổi tên ô `totalBet` → `totalbet` ⇒ bài ĐỎ ("Expected: totalBet / Actual: totalbet").

Tin nổ hũ ở sảnh thì **không** đụng tới: `LobbyAutoNewsStore` chỉ đọc `game.jackpot_pop`, và tin tự động (`source <> 0`) client đời B
không đọc ở đâu cả (chủ dự án qua lead, 2026-12-27) — mọi hũ-là-tiền, kể cả các mini slot, đều không lên tin.

### 13.1 Bảng xếp hạng ngày

Nút cúp của menu gọi `showPopupXepHangGame(GAME.PLINKO)` (`T650/PopupBackPlinko.ts:79`, Go88 `T649`). Plinko cùng nhóm với Aviator và Đào
Vàng: popup **có bộ chọn ngày** (`isEnableChooseDate`, `T611/PopupXepHangGame.ts:360-362`), nên hỏi
`POST {dua_top_tx}?type=turnover&from=0&size=20&gid=vgs_270&date=dd/MM/yyyy` và đọc `date` / `next` / `prev` như Aviator
([`HOP-DONG-AVIATOR.md`](HOP-DONG-AVIATOR.md) §10.1).

- Số của người thật: **tiền ròng trong ngày nghiệp vụ** của mọi ván 608, tức mọi khoản ván trả (ô, vòng quay, mini game, hũ) trừ tiền cược.
  Ván mini game của "Thử Vận May" cược 0 nên tính trọn. Chỉ hiện người trên 0 (`PlinkoHistoryStore.ReadDayWinnersAsync`).
- Xếp chung với 20 người ảo mỗi ngày (V847; người dẫn đầu cuối ngày 20–80 triệu, bằng Mini Poker và Kim Cương), theo khuôn chung ở
  [`THIET-KE-QUAN-LY-BOT.md`](../../THIET-KE-QUAN-LY-BOT.md) §16.4. Số ảo chỉ có trong câu trả lời.
- Ba popup có bộ chọn ngày đi chung một hàm: `SimmsJsonRest.DatedWinnersAsync`; game mới của nhóm này thêm một dòng ở `DatedTopGameOf`.
- Chốt: `GenBBoardsTests.The_ranking_of_plinko_…`, `GenBTaiXiuRankingTests` (bảng ngày của cả ba game), `PlinkoRankingRacersMigrationTests`.

### 13.2 Hũ ở ô sảnh

Ô `vgs_270` có **ba nhãn hũ** (`jackPotType "Mini"`, `NewMiniGameJackPot.prefab`: Pot1–Pot3, chữ gốc "0") và bảng hũ của sảnh có một dòng gid
270 ở mỗi mức cược 1.000 · 5.000 · 10.000 (`mucCuoc`). Cả hai đọc hàng `Js` của khung 10000 trên socket mini:
`{gid: 270, b: <mức cược>, J: <hũ>, aid: 1}`. `jackpotKeys` của ô để trống nên client lấy mọi hàng của gid, xếp theo `b`.

- Máy chủ gửi **ba hàng 1.000 · 5.000 · 10.000** khi công tắc 608 mở (`SimmsJsonLobbyJackpotRows.PlinkoLobbyLevels`), số đúng bằng khung 1304
  trong game (`PlinkoPoolReader`). Hai mức 100 và 500 không gửi: client bỏ mọi hàng gid 270 có `b` khác ba mức trên
  (`T606/MiniGameData.ts:119`). Game đóng thì không gửi hàng nào.
- Trước 29/12 không gửi hàng nào nên ba nhãn đứng ở "0" (chủ dự án thấy).
- Chốt: `SocketGatewayTests.A_generation_b_lobby_tells_plinko_s_three_pools_…`; bước 7 của `e2e/genb-plinko-flow.mjs` đọc ba nhãn trên màn.

---

## 14. Lệnh của nhà vận hành: đặt bước rơi và ép nổ hũ

Bảng `game.plinko_force` (V890) giữ **một** lệnh đang chờ cho mỗi (game, người chơi) — `uq_plinko_force_waiting`. V891 thêm
hai cột và ba ràng buộc để lệnh nói đủ cho một lần **nổ hũ**:

| Cột | Nghĩa |
|---|---|
| `steps smallint[]` | Ô rơi của từng bi: **khoảng cách từ ô giữa**, `0` = ô giữa … `7` = ô ngoài cùng (§4, bảng hệ số).
  Số phần tử = số bi của lần thả. Khoảng hợp lệ do `ck_plinko_force_bins` (V892) giữ. |
| `pop boolean` | Lệnh này là lệnh **ép nổ hũ**. |
| `stake bigint` | Mức cược lệnh áp cho; `NULL` = hợp mọi mức. Lệnh nổ hũ **bắt buộc** nêu mức. |

- 🔴 **Hũ nằm trong mini game**, mà chỉ lát BONUS của vòng quay mở ra, mà chỉ **thanh Lượt Quay đầy** mới quay được (§4–§6).
  Nên một lệnh nổ hũ **đồng thời là lệnh về bi**: mọi bi vào ô giữa. Hai đầu cùng nói một điều — DB từ chối bằng
  `ck_plinko_force_pop` (`steps <@ ARRAY[0]`), và `PlinkoRules.Spin` **ném lỗi** nếu cần lát BONUS mà bi không làm đầy thanh.
  Phanh hỏng thì đóng, không bao giờ mở (CLAUDE.md quy tắc 16).
- 🔴 **Một hũ cho mỗi mức cược** (`game.plinko_pool`: 100/500/1000/5000/10000). Lệnh nổ hũ phải nêu `stake`
  (`ck_plinko_force_pop_names_its_pool`), và `PlinkoSpinStore.ReadLeversAsync` **bỏ qua** lệnh mà mức cược hoặc số bi không
  khớp lần thả này — lệnh của mức 100 không bao giờ moi hũ của mức 500.
- Lệnh **vẫn rút đúng số ngẫu nhiên** mà một ván tự nhiên rút (`MiniGame.DrawRound` quay rồi mới `|| pop`): lệnh của nhà vận
  hành không đổi dòng ngẫu nhiên, nên ván sau vẫn như ván sau của một ván thường.
- Tiền thì **không có gì riêng**: một lần thả vẫn là MỘT giao dịch (§9), hũ trả từ `AccountKind.PlinkoJackpot`, nhà cái nạp lại
  hạt giống trong cùng giao dịch đó. Lệnh chỉ đổi **kết quả**, không đổi đường tiền. `outcome_from = Forced`.
- Quyền: V890 không cho `backoffice_app` gì cả; V891 cho **đọc** sáu bảng Plinko, **ghi** một lệnh
  (`INSERT (game_id, player_id, steps, pop, stake, created_by)`), **huỷ** lệnh (`UPDATE (status)`), và núm auto thua
  (`game.plinko_lever.auto_lose_bp`, phần vạn — hình dạng của mini slot, không phải `game.result_control`). Nó **không** được
  ghi `game.plinko_spin`: ván là của runtime, trong đúng giao dịch chuyển tiền.
- Chốt: `PlinkoSpinStoreTests.An_ordered_pop_pays_the_pool_of_its_bet_level_…` (PostgreSQL thật: hũ trả bằng quỹ + phần góp của
  chính lần thả, quỹ về hạt giống, quỹ mức 500 không suy suyển, ví đổi đúng phần ròng, sổ cân, một giao dịch, lệnh bị tiêu) và
  `An_order_of_one_bet_level_is_not_an_order_for_a_spin_of_another`. `PlinkoAdminMigrationTests` chạy V891 trên DB **đã có dòng**
  (ba lệnh cũ mọi trạng thái) — không phải template rỗng — rồi dò từng ràng buộc mới theo tên.
  Đột biến: bỏ phép so mức cược trong `ReadLeversAsync` ⇒ bài thứ hai ĐỎ (`Assert.False() Failure`).

---

## 15. Trang quản trị — "Chỉnh cầu → Plinko"

Một trang cho cả hai cổng (`Plinko.tsx` + `plinko.css`, mục `control` của `gamePages.tsx` mang `portalGame: 608` nên chỉ hiện ở
cổng có 608). Thanh thống kê, bộ chọn kỳ và màu tiền dùng chung với mục Slot (`SlotParts`); `Hero` của Slot thì **không** (nó
viết "Slot ·" trước tiêu đề), trang giữ `page-head` của khung.

| Endpoint (`AdminPlinkoEndpoints`) | Quyền | Việc |
|---|---|---|
| `GET /api/admin/games/608/plinko-board?from=&to=` | Read | công tắc, núm auto thua, năm hũ, thống kê kỳ + từng ngày, lượt thả gần nhất, lệnh đang chờ, người chơi trong kỳ |
| `POST …/plinko-order` `{username, steps[], stake?}` | SuperadminWrite | đặt ô rơi cho **lần thả kế tiếp** của một người chơi |
| `DELETE …/plinko-order?username=` | SuperadminWrite | huỷ lệnh đang chờ |
| `POST …/plinko-pop` `{username, stake, balls}` | SuperadminWrite | hẹn nổ hũ một mức cược: mọi bi vào ô giữa |
| `POST …/plinko-auto-lose` `{bp}` | SuperadminWrite | núm auto thua (phần vạn) — trang **Auto thua** gọi, không phải trang này |

- Game id khác 608 ⇒ **404**: trang này là của riêng Plinko. Khoảng ngày qua `AdminDays.Answers`; mọi ghi đều audit trong cùng
  giao dịch (`PlinkoAdmin`), và ghi đổi kết quả bị từ chối **409 `disabled`** khi đăng ký công khai đang mở (chế độ lab).
- 🔴 **Ô rơi là khoảng cách từ ô giữa, 0–7** — trang đếm bi theo từng ô, endpoint kiểm `IsBin`, DB kiểm `ck_plinko_force_bins`
  (V892). Hai đầu cùng nói một điều, như `ck_plinko_force_pop` ở §14.
- 🔴 Nút **"Hẹn nổ hũ" không nổ ngay**: trang nói thẳng rằng lần thả bi kế tiếp *của đúng người chơi đó, ở đúng mức cược đó,
  với đúng số bi đó* mới nổ; thả khác thì lệnh vẫn nằm chờ. Mỗi mức cược một hũ riêng nên ô chọn hũ là ô chọn **mức cược**.
- "Nhà cái giữ" = `total_bet − contribution − bins_won − wheel_won − mini_won − top_up` — đúng phần ròng mà
  `PlinkoSpinStore` ghi cho tài khoản nhà cái, không phải hiệu cược trừ trả.
- Công tắc game dùng endpoint chung `/api/admin/games/608/switch` (bước xác thực lại — step-up — cho lần ghi nguy hiểm đầu,
  rồi 5 phút sau mới hỏi lại). Mở được vì 608 có dòng `game.session_game` (V846): thiếu dòng đó, endpoint chung từ chối
  **409 `not_openable` / `no_driver`**.
- Auto thua **không** nằm trên trang này: nó ở trang `Auto thua` cùng các game khác, nhóm slot (phần vạn), ghi
  `game.plinko_lever.auto_lose_bp` — hạ về 0 thì luôn được, còn bật > 0 thì chỉ trong chế độ lab (phanh mở thì từ chối).
- Chốt: `PlinkoLeverEndpointTests` (2 bài, PostgreSQL thật), `AdminHostListingTests` (hai bảng đông cứng có đủ 5 endpoint +
  dịch vụ `PlinkoAdmin`), và màn e2e `plinko-admin` (`e2e/genb-local.mjs`): năm hũ đúng hạt giống, một lệnh 10 bi, huỷ, một
  lệnh nổ hũ mức 500, công tắc đóng–mở qua step-up, auto thua 5% → 0%, trang ở 390 px, không lỗi trang, không 5xx.

---

## 16. Ảnh luật — "Luật chơi" của menu phụ

Nút **Luật chơi** trong menu phụ của cảnh gọi `showPopupFAQRemote("plinko")` — Hitclub
`subgames/plinko/scripts/T650/PopupBackPlinko.ts:62-68`, Go88 `subgames/plinko/scripts/T649/PopupBackPlinko.ts:62-68`. Không truyền
hướng ⇒ prefab ngang `PopupFAQ/PopupFAQRemote` (game chỉ chơi ngang), **một trang**, không số trang.

- Nhà vận hành cũ giữ ảnh ở máy chủ của họ, ta **tự vẽ**: `tools/faq-images/plinko.json` → `render.mjs` →
  `Platform.Api/Dialects/SimmsJson/Faq/plinko-rules-landscape.png` + `plinko.lock.json`. Profile gửi
  `popupFAQRemoteConfig.plinko` (`SimmsJsonRest.Faq.cs`), ảnh phục vụ ở `/faq/plinko-rules-landscape-<sha8>.png`.
- Trang gồm năm khối: **Cách chơi · Bảng hệ số · Thử Vận May** (cột trái) và **Thanh Lượt Quay và vòng quay · Mini game và hũ**
  (cột phải).
- 🔴 Trang chỉ nói thứ người chơi **đọc được trên bàn**: hệ số ô, hệ số vòng quay, ngưỡng thanh, hạt giống hũ, phần góp 1 %,
  mốc 35.000 điểm. **Trọng số và mọi xác suất rút ra từ chúng là của nhà cái, không ghi lên trang** (giống Bầu Cua Bonus).
- Chốt: `PlinkoRulesImageTests` — mọi số trên ảnh đúng bằng mã (và **chỉ** những số ấy: thêm một số mà không ghim là đỏ), dãy hệ
  số trang liệt kê đúng là bàn (`Board.PayBpOf(1..7)`) và vòng quay (`LuckyWheel.MainGame` trừ BONUS). `FaqImagesTests` — nguồn
  từng dòng có thật, khoá sha256 khớp ảnh đã vẽ. `GenerationBFaqTests` — 26 ảnh phục vụ được, khoá `plinko` trong profile đúng
  thứ tự và đủ mười hai ô của lớp client.

---

## 17. Câu hỏi mở

Không còn. (Câu 1, bảng xếp hạng `vgs_270`: đã làm 27/12, §13.1.)
