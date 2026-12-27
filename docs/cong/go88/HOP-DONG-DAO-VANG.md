# Hợp đồng dây — Đào Vàng đời B (Go88, Hitclub; gid client 230, lối vào `vgmn_230`; mã chuẩn 607)

Ngày: 2026-12-27 · Trạng thái: **bản nháp của làn** (đợt 4, chat 33). Dây lấy từ mã client hai cổng; chỗ client không quy định
(bảng trả, RTP, trần cược, hạn tự nhận) là **[ĐỊNH NGHĨA]**, chờ lead chốt — mục 14.

Mục lục: 0 Phép đo hai cổng · 1 Luật · 2 Bảng trả · 3 Socket và định tuyến · 4 Vòng đời phiên · 5 Lệnh lên · 6 Khung xuống ·
7 Không lộ ô chưa mở · 8 Tiền · 9 Người chơi khác và số người online · 10 REST, lịch sử cược, xếp hạng · 11 Ô sảnh ·
12 Lỗi sẵn của client · 13 Không có bản Sunwin · 14 Câu hỏi cho lead · 15 Cần gạt kết quả và trang chỉnh cầu ·
16 Ảnh luật

**Nguồn** (đọc ngày 2026-12-27):
- Hitclub: `Client/hitclub`, nhánh `portal/hitclub-m1`, HEAD `fa790affa`;
- Go88: `Client/go88-m1`, nhánh `portal/go88-m1`, HEAD `e0ac4b3df`;
- backend `main` `1f74e7e85`.

Ký hiệu: **[ĐỌC]** người lập mở đúng dòng đó (mặc định) · **[ĐO]** chạy lệnh · **[SUY]** rút từ dòng đã đọc · **[ĐỊNH NGHĨA]**
client không quy định, hợp đồng đề xuất.

Viết tắt. Mã game ở `assets/scripts/` — **cùng thư mục, cùng số dòng ở hai client** (mục 0):

| Viết tắt | Tệp (cả hai client) |
|---|---|
| MSC · MSR · MSM | `T091/MineSweeperController.ts` · `T091/MineSweeperRequestHandle.ts` · `T091/MineSweeperMessage.ts` |
| BGM · BM · BB | `T091/BoardGridMines.ts` · `T091/BoardMines.ts` · `T091/BoardBet.ts` |
| PIU · PIM | `T091/PopupInfoUserBetMines.ts` · `T091/PopupInfoUserBetMinesItem.ts` |
| DVC · DRP · DRI | `T046/DaoVangController.ts` · `T046/DaoVangRewardPanel.ts` · `T046/DaoVangRewardItem.ts` |
| LSC · DWE | `T046/LSCDaoVangItem.ts` · `T046/DaoVangWinMoneyEffectItem.ts` |
| PBD · RMC | `subgames/daovang/scripts/T047/PopupBackDaoVang.ts` · `T607/RMCDaoVangConfig.ts` |
| SLV · LCI | `T075/SlotLSCView.ts` · `T626/LSCAllItem.ts` (Go88: `T625/`) |
| MCH · GBC | `T643/MessageCardGameHandler.ts` (Go88: `T642/`) · `_bundle/GameBundleConfig.ts` |

## 0. Phép đo hai cổng (chạy lại được)

Ở gốc repo nền tảng, `G` = `Client/go88-m1`, `H` = `Client/hitclub`:

```bash
G=Client/go88-m1; H=Client/hitclub; n=0; k=0
for d in T046 T091; do
  for f in $(cd $G/assets/scripts/$d && ls *.ts); do
    case "$d/$f" in T046/*) case "$f" in DaoVang*|LSCDaoVang*) ;; *) continue;; esac;; esac
    n=$((n+1))
    cmp -s <(sed -E 's/T[0-9]{3}/T###/g' $G/assets/scripts/$d/$f) <(sed -E 's/T[0-9]{3}/T###/g' $H/assets/scripts/$d/$f) \
      || { k=$((k+1)); echo "KHÁC $d/$f"; }
  done
done; echo "đã so $n tệp, $k khác"
```

Kết quả 2026-12-27 [ĐO]:
- mã game (`T046/DaoVang*.ts`, `T046/LSCDaoVangItem.ts`, cả 8 tệp `T091/*.ts`): **18 tệp, 0 khác**. Phép đo có thấy dữ liệu:
  bỏ bước thay `T###` thì **5 tệp khác** (chỉ khác số thư mục import: Hitclub `T639/T640/T642/T643`, Go88 `T638/T639/T641/T642`).
- bundle `assets/subgames/daovang`: **121 tệp, 3 khác** — hai tệp `scripts/T047/*.ts` chỉ khác đường import (0 khác sau khi
  chuẩn hoá), và `Sprites/_3/BG.jpg` (Go88) = `Sprites/_4/BG.jpg` (Hitclub) **giống từng byte**, chỉ khác số thư mục.

⇒ **Một dây cho hai cổng.** Dòng dẫn dưới đây đúng cho cả hai.

🔴 **Bẫy số trùng** (phiếu lead): `T063/GameDefine.ts:41` có `MINE_SWEEPER = 230` — cùng số với `GAME.DAO_VANG = 230`
(MCH Hitclub :115, Go88 :113). Không phải hai game: scene `DaoVang` (`GameConfigs.SceneName.DaoVang`, `T063/GameDefine.ts:120`)
nạp đúng `MineSweeperController` của `T091` làm thân game — DVC khai `@property(MineSweeperController) mineSweeper` (DVC:28-29)
và chuyển mọi khung xuống cho nó (DVC:81-85). `T091` cũng import ngược `T046/DaoVang*` (MSC:1-7). Hai tên, một game.

## 1. Luật

Bảng **20 cục đá**, lưới 4×5, chỉ số 0…19 (BGM `listItems` = con của `itemsParent`; MSC:391 `20 - this.boardMines.countMine`;
BGM:93 lật bong bóng ở ô 17 và 19 — hai ô mép phải).

- Người chơi đặt **mức cược** `b` (BB: mặc định 10 000, BB:90 cộng dồn chip, BB:91-92 chặn ở số dư) và **số bom** `nBp`
  (BM:14 mặc định 1, BM:27-39 giới hạn **1…15**).
- Số ô vàng trong bảng = `20 − nBp` (MSC:391, :491, :555).
- Bấm một cục đá ⇒ server mở ô đó: **vàng** thì hệ số lên một bậc và phiên chạy tiếp; **bom** thì mất cược, phiên kết thúc.
- Bất cứ lúc nào sau ít nhất một ô vàng, bấm **NHẬN** ⇒ nhận `cược × hệ số của số ô vàng đã mở`.
- Mở hết `20 − nBp` ô vàng ⇒ client tự bấm NHẬN (MSC:391-401 `forceCashOutBoardCleared`) và hiện bảng chúc mừng
  (`DaoVangCongratsPanel.onShowPopup(t.cVa)`).
- **Chế độ tự động** (toggle "Tự động", MSC:586): chọn trước một tập ô (tối đa `20 − nBp`, MSC:555-557), bấm **BẮT ĐẦU** ⇒ một
  lượt mở lần lượt các ô đã chọn cho tới khi gặp bom hoặc hết; xong thì lặp lại lượt mới cho tới khi bấm **DỪNG**
  (MSC:463-480 `endGameTuDong` → `clickBet`).
- **Turbo** (DVC:124-133) chỉ đổi tốc độ hoạt hình ở client, không lên dây.
- Không có hũ, không có chat trong game (scene không có nút chat; `bubbleNode` là bong bóng gợi ý của nhân vật, MSC:765-784).

## 2. Bảng trả [ĐỊNH NGHĨA]

🔴 Client **không in bảng trả**: `DRP.changeOddData` đọc `lsOddData[nBp]` do server gửi (DRP:56-58) và `DRI.setup` chỉ hiển thị
`e + "x"` cùng `formatMoneyNumber(e * cược)` (DRI:205-206). Bundle không có ảnh luật — nút "Luật chơi" gọi
`showPopupFAQRemote("daovang")` (PBD:62), tức trang luật ở phía server. Nên bảng trả là của ta.

Đề xuất: bảng mìn chuẩn, hệ số = `RTP × C(20,k) / C(20−nBp,k)`, làm tròn **xuống** 2 chữ số thập phân, với `k` = số ô vàng đã mở
(1…20−nBp) và **RTP = 97 %** (bằng Bầu Cua Bonus 3012, chủ chốt 2026-12-27).

Vài giá trị [ĐO] (`python -B`, `fractions`):

| `nBp` | k=1 | k=2 | k=3 | k=5 | k cuối | hệ số cuối |
|---:|---:|---:|---:|---:|---:|---:|
| 1 | 1.02 | 1.07 | 1.14 | 1.29 | 19 | 19.40 |
| 2 | 1.07 | 1.20 | 1.35 | 1.75 | 18 | 184.30 |
| 3 | 1.14 | 1.35 | 1.62 | 2.43 | 17 | 1 105.80 |
| 5 | 1.29 | 1.75 | 2.43 | 5.00 | 15 | 15 038.88 |
| 10 | 1.94 | 4.09 | 9.21 | 59.67 | 10 | 179 213.32 |
| 15 | 3.88 | 18.43 | 110.58 | 15 038.88 | 5 | 15 038.88 |

- Trả = `⌊cược × hệ_số_phần_trăm / 100⌋` (hệ số giữ bằng **số nguyên phần trăm**, không `double` — `CLAUDE.md` §3.2 rule 8).
- Trần cược `100 000 000`, sàn `1 000` (như Aviator `BetAdmission`): trả lớn nhất `100 000 000 × 179 213.32 ≈ 1.79·10¹³`, dưới
  `2⁵³ − 1` (rule 13).
- Bảng gửi cả 15 hàng một lần ở khung 1502 (`al`), nên đổi RTP là đổi một chỗ.

## 3. Socket và định tuyến

- Socket **mini** (`mini_game` trong profile, `/ws/mini`), zone **`MiniGame`** (MSR:30-32), plugin **`goalMachinePlugin`**
  (MSR:37, 44, 54, 65, 76, 87, 96).
- Khung lên: `[6, "MiniGame", "goalMachinePlugin", {cmd, gid, …}]` — `Message.MessageType.ZonePlugin_Type = 6` (MCH:12), gửi
  bằng `JSON.stringify` (MSR:41) ⇒ **chỉ JSON**, không MessagePack.
- Khung xuống: `[5, {cmd, …}]`, tới `MiniGameNode.onReceiveMessageMiniGame` rồi phát `WS_RECIEVE_MINIGAME_MESSAGE`
  (`T589/MiniGameNode.ts:904`); DVC:145-149 chuyển cho MSC khi còn ở trong game.
- `gid` trên dây luôn **230** (MCH `GAME.DAO_VANG = 230`); mã chuẩn của ta là **607**. `aid` luôn **1** (MSR:47, 57, 68, 79, 90).
- 🔴 `MSC.onReceiveMessageMiniGame` chỉ `switch (i.cmd)` (MSC:147) — **không đọc `gid`** trừ ở 1304 (MSC:171). Nên không khung
  minigame nào khác được dùng lại 1501-1508 ở cổng đời B. Định tuyến theo (zone, plugin, cmd) như `CLAUDE.md` §8.

## 4. Vòng đời phiên

Client giữ ba trạng thái `MinesGameState` (MSC:27-31): `START_GAME 0`, `PLAYING 1`, `END_GAME 2`.

| Bước | Ai | Khung |
|---|---|---|
| Vào scene | client | 1502 `{gid}` (DVC:68) |
| Trả lời | server | 1502: bảng trả, phiên đang mở (nếu có), người chơi khác, số online |
| Bấm một cục đá (thường) | client | 1501 `{gid, aid, sPos, b, nBp}` (MSR:75-85) |
| Mỗi ô vàng | server | 1501 không `iF`: `sPos`, `cVa`, `al`, `acoRm` |
| Trúng bom | server | 1501 `iF:true`, `mX:0`, `sPos` (ô bom là phần tử cuối), `bPos` |
| Bấm NHẬN | client | 1501 `{gid, aid, stp:true}` (MSR:86-94) |
| Trả thưởng | server | 1501 `iF:true`, `mX`, `sPos`, `bPos` |
| Lượt tự động | client | 1501 `{gid, aid, b, nBp, sAPos}` (MSR:53-63) |
| Kết lượt tự động | server | 1501 `iF:true`, `mX`, `sPos`, `bPos` |
| Rời scene | client | 1503 `{gid}` (DVC:96) |

**Ván thường bắt đầu bằng cú bấm đá đầu tiên**: ở chế độ thường client **không có nút BẮT ĐẦU** (`btnBatDau` chỉ bật khi toggle
tự động bật, MSC:586) — `clickChooseItem` gửi thẳng 1501 kèm `b` và `nBp` (MSC:569). Cú 1501 có `sPos` **và** `b`/`nBp` vừa mở
phiên vừa mở ô.

**Hạn tự nhận** [ĐỊNH NGHĨA]: server gửi `acoMs` ở 1502 ⇒ client bật chế độ "server quyết" (`serverDrivenCashout`, MSC:149) và
không bao giờ tự bấm NHẬN khi hết giờ (MSC:209, :606, :624-631). Mỗi lần mở ô, hạn đặt lại; hết hạn **server** tự trả thưởng và
đẩy 1501 `iF:true, aco:true, sid, mX` ⇒ client hiện "Tự động nhận tiền Game Đào Vàng thành công" (MSC:641-643). Đề xuất
`acoMs = 1 800 000` (30 phút), bằng mặc định `timeCountDown` của client (RMC:4) ⇒ không cần gửi `daoVangConfig`.

**Mở hết bảng**: server **không** tự quyết toán ở cú bấm cuối — nó trả khung thường (`cVa` = trả tối đa) và để client gửi
`stp` (MSC:391-401). Nếu client không gửi, hạn tự nhận lo nốt. Làm khác đi thì mất bảng chúc mừng: `onSpinResponse` đặt
`gameState = END_GAME` ngay trong nhánh `t.iF` (MSC:365) nên khung `iF` không bao giờ rơi vào nhánh `PLAYING` có popup.

## 5. Lệnh lên (client → server)

`MineSweeperMessage` (MSM:1-10): `SPIN 1501`, `SUBSCRIBLE 1502`, `UNSUBSCRIBLE 1503`, `UPDATE_PLAYING 1504`,
`PLAYER_ONLINE 1304`, `BIG_WIN_MESSAGE 1506`, `AUTO_SPIN 1507`, `STOP_AUTO_SPIN 1508`.

| cmd | Ô | Nghĩa | Dòng |
|---|---|---|---|
| 1502 | `gid` | Vào game, xin trạng thái | MSR:36-42 |
| 1501 | `gid, aid, sPos, b, nBp` | Mở ô `sPos` (0…19); mở phiên nếu chưa có | MSR:75-85 |
| 1501 | `gid, aid, b, nBp` | Mở phiên chế độ thường, chưa mở ô | MSR:43-52 |
| 1501 | `gid, aid, b, nBp, sAPos` | Một lượt tự động trên tập ô `sAPos` | MSR:53-63 |
| 1501 | `gid, aid, stp:true` | NHẬN | MSR:86-94 |
| 1503 | `gid` | Rời game | MSR:95-101 |
| 1507 | `gid, aid, b, nBp, sAPos` | `autoSpin` — **không đường nào của client gọi** [ĐO: `grep -n "autoSpin(" ` chỉ ra khai báo MSR:64]. Không phục vụ. |

Ô: `b` = cược (nguyên), `nBp` = số bom, `sPos` = chỉ số ô, `sAPos` = mảng chỉ số ô của lượt tự động, `stp` = dừng/nhận,
`aid` = 1.

## 6. Khung xuống (server → client)

### 6.1 `cmd 1502` — trả lời vào game (MSC:148-155, :223-321)

| Ô | Kiểu | Nghĩa |
|---|---|---|
| `acoMs` | số | Hạn tự nhận, ms. Có ô này ⇒ client để server quyết (MSC:149-150). `> 0` thì đồng hồ hiện. |
| `al` | đối tượng | Bảng trả: khoá là **số bom dạng chuỗi** `"1"`…`"15"`, giá trị là mảng hệ số theo số ô vàng (DRP:56-58). |
| `lss` | mảng | Phiên gần nhất, hoặc **rỗng** khi chưa có (MSC:224 `isNullOrEmpty(t.lss[0])`). 🔴 Luôn phải có ô này. |
| `pS` | `{b, nBp}` | Cược và số bom lần trước, để dựng lại bảng (MSC:234-239). |
| `tP` | số | Số người đang chơi; thiếu thì client giấu nhãn (MSC:153). |
| `tPI` | mảng | Danh sách người chơi khác, tối đa 30 (PIU:36-45). Dạng ô ở §9. |
| `fg` | bool | Lần đầu chơi ⇒ hiện 4 bước hướng dẫn (MSC:151). |
| `as` | bool | Lượt tự động đang chạy (MSC:243). Ta không dùng: một lượt tự động xong trong một lời gọi. |

`lss[0]` khi có phiên:

| Ô | Nghĩa |
|---|---|
| `iF` | Phiên đã kết thúc |
| `sid` | Số phiên (client hiện "#sid") |
| `b`, `nBp` | Cược, số bom |
| `sPos` | Mảng ô đã mở |
| `nVa` | Số ô vàng đã mở — `> 0` mới vào nhánh đang chơi (MSC:284) |
| `cVa` | Tiền sẽ nhận nếu NHẬN bây giờ |
| `acoRm` | Hạn tự nhận còn lại, ms (MSC:295) |
| `aco`, `m` | Phiên trước đã được **tự** nhận, và nhận bao nhiêu ⇒ hiện thông báo một lần theo `sid` (MSC:254-261) |

### 6.2 `cmd 1501` — trả lời một nước

Ô vàng (phiên chạy tiếp) — MSC:367-402:

| Ô | Nghĩa |
|---|---|
| `sPos` | **Mọi** ô đã mở, theo thứ tự; ô vừa mở là phần tử cuối (BGM:92) |
| `cVa` | Tiền sẽ nhận nếu NHẬN bây giờ |
| `acoRm` | Hạn tự nhận còn lại, ms |
| `al` | 🔴 **Mảng** `[{ma}, …]`, `ma` = tiền cộng dồn ở `k` ô vàng (`al[k-1].ma`). Client lấy hiệu hai phần tử cuối làm số tiền bay lên (MSC:377-385, DWE:61). **Khác dạng với `al` của 1502** — client đọc hai chỗ khác nhau. |
| `tP` | Số người đang chơi (MSC:164) |

Kết thúc (bom, NHẬN, hết hạn, hết lượt tự động) — MSC:322-366:

| Ô | Nghĩa |
|---|---|
| `iF` | `true` |
| `mX` | Tiền thắng; `0` khi trúng bom |
| `sPos` | Ô đã mở (trúng bom: ô bom là phần tử **cuối**, BGM:107) |
| `bPos` | **Mọi** vị trí bom — chỉ ở khung này (§7) |
| `sid` | Số phiên |
| `aco` | Phiên được **tự** nhận khi hết hạn (MSC:333-337) |
| `cVa` | Tiền đã nhận (bằng `mX`), để nhãn NHẬN khớp |

Lỗi: `{cmd:1501, mgs:"…"}` ⇒ client hiện popup và quay về `START_GAME` (MSC:156-163). Khung lỗi chung `{cmd:1500, mgs}` cũng
hiện popup (MSC:177-179).

### 6.3 `cmd 1504` — người chơi khác vừa xong

`{cmd:1504, d:[…]}`, `d` là mảng mục như `tPI` (MSC:167-169, PIU:26-35). Client đẩy lên đầu danh sách, giữ 30.

### 6.4 `cmd 1304` — số người online

`{cmd:1304, gid:230, tP:<số>}` — client chỉ nhận khi `gid` đúng (MSC:170-172).

### 6.5 `cmd 1506/1507/1508`

Client bỏ qua (MSC:173-176). Không gửi.

## 7. Không lộ ô chưa mở

🔴 `bPos` **chỉ** có trong khung kết thúc. Trong lúc phiên chạy, client chỉ biết `sPos` (ô đã mở) và `cVa`. Server rút vị trí
bom bằng `RandomNumberGenerator` lúc **mở phiên** và cất trong hàng phiên (`CLAUDE.md` §3.2 rule 15, rule 17): một nước gửi lại
mở đúng ô cũ, và không đường nào gửi ô chưa mở xuống client.

## 8. Tiền

Một phiên = một `game.daovang_session`; ký quỹ riêng của phiên (`AccountKind` 79, `dao_vang_session_escrow`), tham chiếu sổ cái
`LedgerReferenceKind` 47 (`DaoVangSession`).

| Việc | Một giao dịch sổ cái |
|---|---|
| Mở phiên (cú bấm đầu, hoặc lượt tự động) | `main −b`, `escrow +b` |
| Mở thêm ô vàng | **không có tiền** — chỉ hàng phiên và hàng nước |
| Trúng bom | `escrow −b`, `house +b` |
| NHẬN / tự nhận / hết bảng | `escrow −b`, `main +mX`, `house +(b − mX)` |
| Lượt tự động xong trong một lời gọi | gộp vào giao dịch mở phiên: `main −b`, `escrow +b`, `escrow −b`, `main +mX`, `house +(b − mX)` |

- Bất biến: phiên đang mở ⇒ ký quỹ giữ **đúng tiền cược**; phiên đã xong ⇒ ký quỹ **rỗng**. Đối soát kiểm cả hai.
- Khoá chống trùng: `dv:bet:<sid>` khi mở, `dv:end:<sid>:<số nước>:<p|m>` khi kết (`p` người chơi, `m` máy/hết hạn).
- Mỗi nước là `UPDATE … WHERE id = $1 AND picks = $2 AND status = 1` kiểm đúng 1 dòng (rule 18).
- Phiên bị đặt lệnh hay trúng auto-thua đi **đúng những bút toán trên**, chỉ khác chỗ bàn được viết lại (mục 15).

## 9. Người chơi khác và số người online

Mục của `tPI` và `d` (PIM:89-113):

| Ô | Kiểu | Nghĩa |
|---|---|---|
| `uid` | số | Id người chơi; bằng id của mình thì tô đỏ |
| `dn` | chuỗi | Tên hiện |
| `b` | số | Cược |
| `mX` | số | Thắng |
| `v` | số | Hệ số, client in `v.toFixed(2) + "x"` ⇒ **phải là số**, không chuỗi |

`tP` là số người đang chơi (MSC:791-795). Nguồn: khán giả ảo của giờ đó (`BotAudience.Count`, `audience_peak` = 100 ở V881,
nhân hình ngày của 607) + số người thật đang mở socket ở game **trên host này**. Tắt khách ảo (`DaoVang__Bots__Enabled` = false) thì
không gửi `tP` — client ẩn nhãn (MSC:153) thay vì hiện một con số chỉ đếm zone của một host.

### 9.1 Khách ảo (gói 2)

Game không có bàn, không có ghế và **không có chat** (không khung nào của dây mang chữ; bóng thoại trong cảnh là câu gợi ý
của chính client, `MSC:277-278`, `:490-491`, `:619-620`). Thứ duy nhất người ảo làm là **đứng tên trong danh sách vừa ăn** và đếm
vào `tP`. Hiển thị thuần: không ví, không dòng `game.daovang_session`, không bút toán, không thứ gì các cần gạt đọc.

- **Tên**: `CrowdNames` cấp cho 607 ở chỗ `Guests` (V881: 80 tên lúc cao điểm, ở lại 12 phút — 0,0054 kho tên, không ghế nào).
- **Lượt**: game không có ván, nên **một phút là một ván**. Mỗi phút, `bet_percent` % số khách chơi một lượt (V881: 80 %).
  Một lượt rút số bom, tiền cược và số cục vàng định lấy, rồi **đào thật**: mỗi hòn thử đúng xác suất của bàn (`mines ÷ số hòn còn`).
  Trúng bom thì **không hiện đâu cả** — danh sách chỉ có người ăn tiền (lead chốt 27/12). Nhờ vậy phân bố hệ số trên màn hình
  đúng như người thật thấy: bàn 15 bom trả 15 038× hiện ra khoảng một lần trong mười lăm nghìn lượt.
- **Thuần**: cùng một phút và cùng một tên cho cùng một kết quả trên mọi host và sau khi khởi động lại (`DaoVangVirtualPlan`).
- **Đường ra dây**: 1502 trộn lượt của khách với phiên thật theo thời gian, mới nhất trước, cắt 30 dòng; `DaoVangFeeder` cứ 2 giây
  gửi 1504 những lượt vừa xong và cứ 15 giây gửi 1304. Không ai trong game thì không gửi gì.
- **Công tắc**: `DaoVang__Bots__Enabled` (compose của cổng). Tắt ⇒ danh sách chỉ còn phiên thật và không có `tP`.
- **Xếp hạng**: V881 cũng cho 607 20 racer một ngày nghiệp vụ và top dẫn đầu 20–60 triệu, bằng Trên Dưới 206 (V995 cho mọi bảng đời B).
- 🔴 **Sau deploy phải chờ tới 20 phút mới đủ người**: bản cài bot của V881 có hiệu lực sau 90 giây, và `CrowdNames` xử mỗi tên theo các chỗ
  có hiệu lực **lúc phiên 20 phút của tên đó bắt đầu**. Nên số khách ở 607 tăng dần từ 0 tới đủ trong 20 phút đầu. `tP` thì đúng
  ngay (khán giả không phụ thuộc chỗ). Đây cũng là lý do bài e2e lấy chỗ từ cấu hình (`BotSettings__Source=Configuration`) chứ không
  từ DB: V881 có bài riêng chạy trên PostgreSQL thật.

## 10. REST, lịch sử cược, xếp hạng

- **Lịch sử cược**: menu gọi `SlotLSCView.showData(GAMEID.DAO_VANG)` = `"vgmn_230"` (PBD:93-94, MCH:177) ⇒
  `GET {bet_history_url}/?from=&size=&game_id=vgmn_230`. Một dòng = một phiên đã xong.
  `game_your_bet` là chuỗi JSON `{"sessionId": <sid>, "currOdd": <hệ số>, "aco": <true khi tự nhận>}` (LSC:190-226,
  LCI:256-270): `currOdd > 0` in "`<hệ số>`x" xanh, `currOdd` ≤ 0 hoặc `game_winlost < 0` in "BOM" đỏ.
  `game_stake` = cược, `game_winlost` = lãi/lỗ ròng, `amount_after` = số dư sau.
- **Xếp hạng**: `showPopupXepHangGame(GAME.DAO_VANG)` (PBD:76); `T611/PopupXepHangGame.ts:221-222, :361` xếp Đào Vàng cùng
  nhóm Aviator/Plinko ⇒ bảng **có bộ chọn ngày** (`gid=vgmn_230&date=dd/MM/yyyy`), như Aviator §10.1.
- **Luật chơi**: `showPopupFAQRemote("daovang")` (PBD:62) đọc `popupFAQRemoteConfig["daovang"]` của profile. Profile **đã gửi**
  khoá này từ gói 4 — một trang ngang, mục 16.

## 11. Ô sảnh

Ô `vgmn_230` → scene `DaoVang` có sẵn trong `configLobby` của **cả hai** cổng (`go88.capturedLobby.json:1891`,
`hitclub.capturedLobby.json`), không nằm trong `gameremove`, không thuộc `ArtMissing`. Bundle `daovang` phụ thuộc `game_chung`
(GBC:24, :166). Không phải đổi gì ở sảnh.

(Bảng đóng gói của Go88 có ô `vgmn_28389` sceneName rỗng cho "daovang" — bản đóng gói đó chỉ dùng khi thiếu ảnh, không phải
trường hợp này.)

## 12. Lỗi sẵn của client

- `PIU.addItemInfoUserBet` gọi `console.error(t)` với cả mảng (PIU:27) — rác log của client, không đổi.
- `MSC.update` mở lại 1502 sau mỗi lần socket lên; mất mạng quá **5 phút** thì đá về sảnh (MSC:184-200).
- Ở chế độ tự động, sau khi nối lại client **gửi lại** `startGameAuto` (MSC:152) ⇒ một lượt mới, một lần cược mới. Dây không có
  khoá chống trùng của client, server không thể gộp; giữ nguyên hành vi gốc.
- `DRP.onLoad` dựng đúng **19** mục (DRP:164) = số ô vàng lớn nhất; hàng của `nBp = 1` vừa khít.

## 13. Không có bản Sunwin

Client Sunwin không có game này (không có `T091`, không có bundle `daovang`). 607 là **họ mới**, chỉ cho cổng đời B.

## 14. Câu hỏi cho lead

1. **Bảng trả và RTP** (mục 2): client không in bảng, không có ảnh luật. Đề xuất bảng mìn chuẩn ở RTP 97 %. Phương án B: RTP
   96 % (nhiều nhà cái dùng). Chọn một con số, ta đổi một hằng.
2. **Trần cược** 100 000 000 và sàn 1 000 (theo Aviator). Client cho cộng chip tới hết số dư, nên quá trần sẽ bị từ chối bằng
   `mgs`. Giữ hay nới?
3. **Hạn tự nhận** 30 phút (mục 4). Ngắn hơn (vd. 5 phút) thì ký quỹ không treo lâu, nhưng người chơi rời máy sẽ bị nhận sớm.
4. **Danh sách người chơi khác** (mục 9): đề xuất chỉ liệt kê phiên **có thắng** (`mX > 0`) — ô hệ số của client in
   `v.toFixed(2)`, phiên thua sẽ là "0.00x". Hay liệt kê cả phiên thua?
5. ~~**Trang luật** `popupFAQRemoteConfig["daovang"]` (mục 10)~~ — **xong ở gói 4**, mục 16.

## 15. Cần gạt kết quả và trang chỉnh cầu (gói 3)

Bàn Đào Vàng là **bàn của riêng một người**: không có ván chung để "ra kết quả", nên cần gạt không đặt kết quả mà đặt **số cục
vàng người chơi lấy được trước khi gặp bom** (`rig_gold`, 0 = nổ ngay hòn đầu). Lead chốt 27/12 **phương án B**: cần gạt nằm trên
phiên và quyết ở **từng nhát đập**, vì quyết một lần lúc rút bàn thì với `mines = 1` câu "hòn đầu là bom" chỉ đúng 1/20 lần.

### 15.1 Lệnh đợi — `game.daovang_force` (V882)

Một dòng = một lệnh **chờ phiên sau** của đúng một người chơi; `uq_daovang_force_pending ON (player_id) WHERE status = 1` nên
không bao giờ có hai lệnh chờ cùng một người.

| Cột | Nghĩa |
|---|---|
| `mines`, `stake` | `NULL` = phiên nào cũng hợp; có số = chỉ phiên đúng số bom / đúng mức cược mới nhận, lệnh còn lại **nằm đợi** |
| `gold` | số cục vàng cho lấy. `0` = nổ hòn đầu; `NULL` = dọn sạch bàn (= `20 − mines`, tính lúc phiên mở) |
| `status` | 1 chờ · 2 đã dùng · 3 admin huỷ. `(status = 2) = (applied_session_id IS NOT NULL AND applied_at IS NOT NULL)` |
| `created_by` | `admin:<tên>` hoặc `worker:<tên>`, ép bằng `CHECK` |

Phiên nhận lệnh trong **cùng giao dịch với tiền cược**: `UPDATE … WHERE id = $1 AND status = 1` rồi kiểm đúng 1 dòng
(`CLAUDE.md` §3.2 rule 18) ⇒ một lệnh không bao giờ ăn hai phiên. Lời gọi mở phiên gửi lại cùng `idempotency_key` thì cả phần
nhận lệnh nằm trong phần bị bỏ qua, nên bàn và lệnh vẫn y nguyên.

### 15.2 Ba nguồn kết quả — cột `source` trên `game.daovang_session`

| `source` | Nghĩa | `rig_gold` | `rig_id` |
|---|---|---|---|
| 1 `Natural` | bàn rút ngẫu nhiên, không ai đụng | `NULL` | `NULL` |
| 2 `Order` | lệnh ở §15.1 | số cục vàng của lệnh | id lệnh |
| 3 `AutoLose` | núm **Auto thua** dùng chung (`game.result_control.auto_lose_percent`, 0–100) trúng | `0` | `NULL` |

`CHECK` ép cả ba hình: `(rig_gold IS NULL) = (source = 1)`, `(rig_id IS NOT NULL) = (source = 2)`,
`rig_gold BETWEEN 0 AND 20 - mines`, `source <> 3 OR rig_gold = 0`.

### 15.3 Viết lại bàn ở từng nhát đập

`Games.DaoVang/Rigging.cs` (thuần, không I/O): mỗi nhát đập, nếu phiên có `rig_gold` thì **dời đúng một quả bom** sao cho ô người
chơi vừa chọn ra đúng thứ cần ra — còn thiếu vàng thì dời bom khỏi ô đó, đủ vàng rồi thì dời một quả bom **vào** ô đó. Ô chọn để
dời lấy bằng `RandomNumberGenerator` (rule 15). Những hòn **đã đập** không bao giờ đổi, và số bom luôn giữ nguyên `mines`.

Trigger `game.daovang_session_guard()` canh đúng hai điều đó ở mức DB:

- `layout` của phiên **không có cần gạt** (`rig_gold IS NULL`) thì cấm đổi, một byte cũng không;
- phiên có cần gạt thì đổi được, nhưng hòn nào đã nằm trong `opened` mà đổi giữa vàng và bom là `check_violation`.

🔴 Cổng canh là `rig_gold IS NULL` chứ không phải `rig_id IS NULL`: phiên auto-thua cũng viết lại bàn mà **không có dòng lệnh** nào.

Rule 17 vẫn nguyên: bàn chỉ đổi ở **ô người chơi vừa chọn**, và không khung nào mang ô chưa mở xuống client (§7).

### 15.4 Hai cửa sổ `SECURITY DEFINER`

`game.daovang_admin_board(p_day date)` và `game.daovang_admin_session(p_id bigint)` — `STABLE`, chủ là vai `admin_board_reader`
(V140, `NOLOGIN`), `REVOKE ALL FROM PUBLIC`, chỉ `backoffice_app` được `EXECUTE`. Bảng trả về đếm riêng phiên bị đặt lệnh
(`ordered`), phiên auto-thua (`autoLost`) và lãi ròng nhà cái từ các phiên đó (`riggedNet`), nên phiên có cần gạt **vẫn vào** thống
kê tiền chung chứ không bị giấu đi.

### 15.5 Trang `Chỉnh cầu → Đào Vàng`

`Platform.Admin/web/src/DaoVang.tsx` (+ `daovang.css`, ảnh ở `public/daovang/`): phiên đang chạy với bàn thật những hòn đã đập,
bảng phiên đã xong của một ngày nghiệp vụ, ô đặt lệnh (nổ hòn đầu · cho lấy N cục · dọn sạch bàn), danh sách lệnh chờ và lệnh cũ,
và thẻ **chi tiết ván**: cả bàn 4×5 kể cả bom chưa lộ, nguồn kết quả, và thang hệ số từng cục. Núm **Auto thua** vẫn chỉ ở trang
`Auto thua` (quy ước chung), 607 đã có trong danh sách của trang đó.

## 16. Ảnh luật (gói 4)

Nút "?" trong menu thoát gọi `showPopupFAQRemote("daovang")` (PBD:59-65) **không kèm hướng**, nên client mở
`PopupFAQ/PopupFAQRemote` ở **ngang** (mặc định của `showPopupFAQRemote`, Hitclub `T642/CommonPrefabsManager.ts:2131`, Go88
`T641/CommonPrefabsManager.ts:1983`). Một trang, không có bản dọc.

Client **không có ảnh luật sẵn**: bundle `daovang` không chứa trang luật nào, và bảng trả cũng là của ta (mục 2). Nên ảnh này do
ta vẽ, như Aviator và Bầu Cua Bonus:

- **Nguồn chữ và số**: `tools/faq-images/daovang.json` — mỗi dòng ghi `source` trỏ `file:dòng` của chính mã luật, mỗi con số là một
  mục trong `numbers`. `node tools/faq-images/render.mjs` vẽ ra
  `backend/src/Platform.Api/Dialects/SimmsJson/Faq/daovang-rules-landscape.png` (1200×520, nền trong suốt, chỉ hai phông đi kèm) và
  khoá lại bằng `daovang.lock.json` (sha256 của mọi nguồn và của ảnh).
- **Đường phục vụ**: khoá `daovang` trong `SimmsJsonFaq.Entries` ⇒ profile gửi `popupFAQRemoteConfig["daovang"]` đủ mười hai ô của
  lớp client, `URLs` một tên băm, `URLsPortrait` rỗng (client tự lùi về `URLs`). Ảnh đi qua
  `GET /faq/daovang-rules-landscape-<sha8>.png` sẵn có — **không thêm tuyến nào**.
- **Nội dung**: cách chơi · đặt cược (1 000 – 100 000 000, 1–15 bom) · chế độ tự động · hệ số và trả thưởng (97 %, ví dụ 3 bom /
  3 hòn vàng, hệ số cao nhất x179 213,32) · nhận tiền (NHẬN, dọn sạch bàn, tự nhận sau 30 phút, vào lại đúng ván cũ).
- **Chốt kiểm**: `DaoVangRulesImageTests` ghim **mọi** con số của ảnh vào mã (`Board`, `BetAdmission`, `Paytable`, `DaoVangOptions`) và
  chứng minh hệ số cao nhất đúng là lớn nhất trong mọi bàn; `FaqImagesTests` kiểm mọi `source` có thật và khoá khớp từng byte;
  `GenerationBFaqTests` kiểm api phục vụ đủ 26 ảnh và profile trỏ đúng từng nút.
