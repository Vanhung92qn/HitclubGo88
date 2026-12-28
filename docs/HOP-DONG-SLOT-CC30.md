# Hợp đồng dây — họ slot trên cổng cc30 ("mitek"): Na Tra (421) và Ông Đồ (418) đủ, bảy bản khảo sát

Ngày: 2026-11-06 · Trạng thái: HỒ SƠ NỀN — client nói gì với server ở chín bản slot "mitek" chạy trên cổng cc30, đọc trực tiếp từ
mã, prefab, ảnh luật và **bản ghi khung thật của server cũ** có sẵn trong bundle. Na Tra đọc đủ (§2–§14); Ông Đồ đọc đủ (§18); bảy bản kia ở
mức khảo sát (§15).

> **Gói dọn 2C (V732, 2026-12-17):** dòng Hitclub + Go88 không còn game nào của họ slot cc30 — mười bản (Na Tra 421, Ông Đồ 418, Bí Ngô 429,
> Frankenstein 433, Momotaro 432, Lân Sinh 330, Tây Du 412, Tứ Thần Thú 411, Santa 431, Lộc Mã Như Ý 333) mất công tắc, dây, host, đối soát và
> trang admin. Còn lại luật thuần Na Tra (`Games.Slots/NaTra`, kể cả Jackpot Pick) với bài test luật, và lõi họ `Games.Slots/Cc30`. Tệp này giữ
> làm hồ sơ client cho luật đó; các hợp đồng respin, cascade, ways và Lộc Mã Như Ý đã xoá cùng gói.

Thiết kế server và plan: [`THIET-KE-SLOT-CC30.md`](THIET-KE-SLOT-CC30.md). Vận chuyển cc30 (socket.io v2, phong bì XOR, `q52`):
[`HOP-DONG-SICBO.md`](HOP-DONG-SICBO.md) §3 — **không đổi**. Họ Slots trên socket MiniGame: [`HOP-DONG-MINI-SLOT.md`](HOP-DONG-MINI-SLOT.md),
[`HOP-DONG-SLOT-LON.md`](HOP-DONG-SLOT-LON.md) — **khác hẳn** dây ở đây.

Đường dẫn `file:dòng` tính từ `Client/assets/`. Viết tắt:

| Viết tắt | Tệp |
|---|---|
| GSS | `cc-common/_restored_scripts/r011/gameStateSlot.ts` (`GameStateManager`: lệnh, đồng hồ chờ, kiểm khung) |
| MKM | `cc-common/_restored_scripts/r011/MsgKeyMapping.ts` (bảng khoá rút gọn) |
| U2 | `cc-common/_restored_scripts/r001/utils2.ts` |
| DIR / SD / SGW | `cc-common/_restored_scripts/r011/Director.ts` / `SlotDirector.ts` / `SlotGameWriter.ts` |
| DS / BD / SU | `cc-common/_restored_scripts/r011/DataStore.ts` / `r011/BetData.ts` / `r020/SlotUtils.ts` |
| JPC / MD / MW | `cc-common/_restored_scripts/r008/Jackpot.ts` / `r009/MiniDirector.ts` / `r009/MiniWriter.ts` |
| SBH | `cc-common/_restored_scripts/r007/SlotBaseHistory.ts` |
| GN | `_restored_scripts/_chunks_common/game-network.ts` |
| N/ | `cc30-natra-9929/_restored_scripts/` ; CFG = `N/r000/Config9929.ts` |
| TDATA | `cc30-natra-9929/scripts/tutorial/TutorialData9929.json` — 5 phiên chơi thử, **khung thật** của server cũ (người `bo_user1`, 2021-10-11) |
| IMG n | `cc30-natra-9929/data/sprites/Info-History/Info_n.png` (ảnh luật, 8 trang) |

Mục lục: 1 Chín bản · 2 Khung lệnh chung (khác họ BT) · 3 Vào game · 4 Mức cược · 5 Lượt thường · 6 Chọn lượt miễn phí · 7 Đại Chiến ·
8 Luyện Công · 9 Thiên Kiếp · 10 Hũ · 11 Phiên, đồng hồ chờ, lỗi, ví · 12 Chơi thử · 13 REST · 14 Luật Na Tra trên ảnh · 15 Tám bản còn lại ·
16 Tật của client · 17 Chưa có nguồn · 18 Ông Đồ (đủ)

## 1. Chín bản

| Bản | gid (`base/…/r000/Define.ts`) | Bundle, scene (`base/…/r000/GameInfo.ts`) | GAME_ID = mã dịch vụ cc30 | Sảnh (`deploy/client/available-games.json`) |
|---|---|---|---|---|
| Na Tra | `NATRA = 421` (:410) | `cc30-natra-9929`, `g9929L` (:176) | `"9929"` (CFG:23) | :42, bật |
| Ông Đồ | `ONGDO = 418` (:409) | `cc30-ongdo-9932`, `g9932L` (:186) | `"9932"` | :41 |
| Tây Du | `TAYDUKI = 412` (:406) | `cc30-tayduthankhi2-9947`, `g9947P` dọc (:188) | 🔴 **`"9956"`** (`cc30-tayduthankhi2-9947/_restored_scripts/r004/Config9947.ts:23`), không phải số bundle | :43 |
| Tứ Thần Thú | `FOURTT = 411` (:407) | `cc30-tuthanthu-9948`, `g9948P` dọc (:184) | 🔴 **`"9966"`** (`cc30-tuthanthu-9948/_restored_scripts/r004/Config9948.ts:23`) | :44 |
| Lân Sinh Phú Quý | `LANSINHPHUQUY = 330` (:439) | `cc30-lan-sinhphu-quy-9738`, `g9738L` (:222) | `"9738"` | :45 |
| Frankenstein | `FRANKENSTEIN = 433` (:438) | `cc30-frankenstein-9765`, `g9765P` dọc (:220) | `"9765"` | :46 |
| Santa Hậu Đậu | `SANTA = 431` (:436) | `cc30-the-xmas-bag-9780`, `g9780L` (:216) | `"9780"` | :47 |
| Momotaro | `MOMOTARO = 432` (:437) | `cc30-momotaro-9812`, `g9812L` (:218) | `"9812"` | :48 |
| Bí Ngô Ma Quái (prompt: "Bingo Ma Quái") | `BINGOMAQUAI = 429` (:440) | `cc30-haunted-pumpkins-9801`, `g9801L` (:224) | `"9801"` | :49 |

- Lộc Mãn Huy (`LOCMANHUY = 333`, `cc30-gallop-of-prosperity-9756`, `GameInfo.ts:226`) dùng khung khác (0 tệp script trùng tên với Na Tra):
  **ngoài đợt này**. Khảo sát 2026-11-20: khác Na Tra nhưng **cùng ngăn xếp `slotlib` với Frankenstein (433)** (hợp đồng riêng của nó đã
  xoá ở gói dọn 2C).
- Số tệp script trùng tên (bỏ hậu tố mã) với Na Tra: Ông Đồ 24, Tây Du 26, Tứ Thần Thú 21, Lân Sinh Phú Quý 22, Frankenstein 5, Santa 21,
  Momotaro 23, Bingo Ma Quái 22. Phần dùng chung thật nằm ở `cc-common` (§2), không ở tên tệp của bundle.

## 2. Khung lệnh chung — khác họ BT (Sicbo, Baccarat, Roulette, Keno, Xèng)

Vận chuyển y như HOP-DONG-SICBO §3: `q52` lên `{id, da:{ev, da, v}}`, `"2"`/`"1"` xuống `{id, da:{ev, ch, svt, sid, eid, da}, v}`, ví qua
`wallet-service-id`. Điều khác là **phần thân** do `GameStateManager` (GSS) dựng.

### 2.1 Lệnh lên: tên và khoá đều rút gọn

- Tên lệnh đổi qua bảng `A` (GSS:316-334) trước khi gửi (GSS:746): `client-join-game-request`→`jg`, `client-normal-spin-request`→`ng`,
  `client-free-spin-request`→`fg`, `client-free-spin-option-request`→`fo`, `client-mini-game-request`→`mg`, `client-gamble-spin-request`→`gg`,
  `client-respin-request`→`rg`, `client-lightning-spin-request`→`lng`, chơi thử `ngt` `fgt` `rgt` `mgt` `ggt` `fot` `lngt` `lgt`. `glt`, `glte`, `p`
  giữ nguyên.
- Mọi thân được gắn `token`, `serviceId` (GSS:741-744) rồi đổi khoá theo `MsgSendMapping` (GSS:745; MKM:472-502): `serviceId`→**`sId`**,
  `token`→**`tkn`**, `betId`→`bId`, `betLines`→`bLn`, `openCell`→`cOp`, `option`→`opt`, `totalBet`→`talB`, `code`→`c`, `userId`→`uId`.
- Mã lệnh nằm ở **`cId`** (`new CommandManager(n, 3, "cId")`, GSS:386; GN:302), là uuid client sinh (GN:301).
- 🔴 **Cổng cc30 hiện tại không nhận được lệnh này**: `Cc30Session.HandleAsync` đọc `token`, `serviceId`, `commandId`
  (`backend/src/Platform.GameHost/Games/Cc30/Cc30Session.cs:233-243`) ⇒ mọi lệnh slot bị bỏ ở "not the socket's token". Phải nhận thêm
  `tkn`/`sId`/`cId` (THIET-KE §4.2). Lệnh ví `client-state-request` vẫn dùng tên đầy đủ (GN:556-563) như họ BT.

Lệnh Na Tra gửi (khoá sau khi đổi):

| Lệnh | Thân | Khi | Nguồn |
|---|---|---|---|
| `jg` | `{c:"", env:1, eId:"0", tkn, sId:"9929", cId}` | mở game | GSS:771-790; `HAS_GAME_EVENT: false` ⇒ `eventId "0"` ⇒ `jg` không phải `jge` (CFG:260, DIR:199, GSS:780); `env` 1 ở trình duyệt (GSS:778) |
| `ng` | `{bId:"<betKey><extraKey>", tkn, sId, cId}` | lượt thường | GSS:462-488 (không `bLn`: Na Tra không chọn dòng, SD:303-308; `wo` chỉ ở ví khuyến mãi) |
| `fo` | `{opt:1\|2, …}` | chọn kiểu lượt miễn phí | GSS:533-545; `N/r001/FreespinOption9929.ts:190-200` |
| `fg` | `{…}` (thân rỗng) | mỗi lượt Đại Chiến **và** mỗi lượt Luyện Công | GSS:523-531; DIR:229-250 (TopUp cũng gọi `triggerFreeSpinRequest`) |
| `mg` | `{cOp:<số ô>, …}` | mỗi lần mở ô Thiên Kiếp | GSS:547-559; MD:221-226; `N/r000/MiniDirector9929.ts:88-104` |
| `glt` | `{stateType:"9929", sId:"9929", objectId:<userId>, tkn, cId}` | hết 5 s chưa có kết quả (§11.2) | GSS:608-619, 696-708 |
| `ngt` `fgt` `mgt` `fot` `lgt` | như trên | chơi thử (§12) | GSS:189-307, 456-606 |

Không gửi: `gg` (không X2), `rg`, `lng`, `jge`, `glte`, `p` (ping chỉ khi có sự kiện game, GSS:735-738, 385).

### 2.2 Khung xuống: tên sự kiện và khoá

- Client nhận cả tên dài lẫn bí danh: `jgr`/`client-join-game-result`, `sud`/`state-updated`, `spu`/`state-pushed`, `jud`/`jackpot-updated`,
  `erp`/`error-pushed` (GN:388-394; GSS:387-394), và các tên ngắn `n f b o g r nor fre frO bon gam lig ln pow adv` đều là `state-updated`
  (GSS:659, 807-821).
- Thân khung được đổi khoá bằng `MsgReceiveMapping` (GSS:659, 853, 869, 901, 938; MKM:13-471) bằng `mapObjectKey`, đệ quy vào mảng và đối
  tượng con (U2:292-298). Khoá vắng trong bảng giữ nguyên.
- 🔴 **Bảng đổi cả hai chiều cho vài khoá**: `cId`→`commandId` **và** `commandId`→`cId` (MKM:20-22, 265-267); `sId`↔`serviceId` (MKM:17-19,
  262-264); `bId`↔`betId` (MKM:44-46, 271-273); `tkn`/`token`; `bLn`/`betLines`; `cOp`/`openCell`. Server gửi `commandId` thì client đọc ra
  `cId` và **mọi kiểm `commandId` hỏng**. ⇒ server **luôn gửi dạng rút gọn** (`cId`, `sId`, `bId`…) như TDATA.
- `isF`, `isT` là chuỗi `"T"`/`"F"`, đổi thành boolean (MKM:170-177; U2:295).
- Khoá client đọc nhưng không có trong bảng (gửi nguyên tên): `id`, `enableOption`, `isTrialMode`, `isFinishedTutorial`, `wallet`, `trialJpl`,
  `trialJplWin` (TDATA).

### 2.3 Kiểm của client trên từng khung

1. **`cId` phải đúng lệnh đang chờ**: `client-join-game-result` (GSS:661, 869), `state-updated` (GSS:676, 901), `state-pushed` (khoá `cIdt` =
   `gameCommandId`, GSS:667, 939), `error-pushed` (`data[0].cId`, GSS:668-669). Sai ⇒ bỏ, rồi hết giờ (§11.2).
2. **Phiên (play session) có `id` và phiên bản `v`** (`_checkMismatchData`, GSS:682-690): lượt thường (`ng`) mở phiên mới phải có `v` = 1;
   mỗi khung sau của cùng phiên (`fo`, `fg`, `mg`) phải cùng `id` và **đúng `v` + 1**. Sai ⇒ "lệch dữ liệu", client thoát game (GSS:689, DIR:527-533).
   TDATA: `v` 1…8 (Thiên Kiếp), 1…10 (Đại Chiến), `id` uuid.
3. `isTrialMode` truthy chỉ được nhận khi client đang chơi thử (GSS:901).

## 3. Vào game — `jg` ⇒ `client-join-game-result`

Đọc ở GSS:867-887 rồi DIR:314-340. Không có mẫu trong TDATA.

| Ô (rút gọn → đầy đủ) | Bắt buộc | Nghĩa | Nguồn |
|---|---|---|---|
| `cId` | **có** | đúng `cId` của `jg` | GSS:869 |
| `exD` → `extendData` | **có** (đối tượng) | `n.metaDataPromotion` đọc không kiểm | GSS:871, 878 |
| `exD.mb` → `mBet` | có | mức xu: `"1;25,2;125,3;250,4;1250,5;2500,6;12500,7;25000"` — **khoá chỉ lấy ký tự đầu** (`split(";")[0][0]`) | DIR:318, 324, 404-416 |
| `exD.eb` → `eBet` | có (Na Tra) | mức nâng cấp: `"1;8,2;18,3;38,4;68,5;88"` | DIR:319, 411-413 |
| `exD.metaDataUser.currentWallets` | không | vắng thì client tự điền ví của nó | GSS:879; DIR:320-327 |
| `exD.ed` → `eData`, `exD.ec` | không | `bw:<a>;<b>;<c>` (ngưỡng thắng lớn), `v:<ver>` | DIR:326, 342-357, 818-846 |
| `exD.mDP` → `metaDataPromotion` | không | khuyến mãi: **không gửi** | GSS:878 |
| `jp` → `jackpotInfo` | có | **đối tượng** 28 khoá `"9929_<betKey>_<MINI\|MINOR\|MAJOR\|GRAND>": tiền` | DIR:328; JPC:52-56, 99-120 |
| `gCN` → `groupChannelName` | không | kênh hũ client mở (`presence-…`), ngoài ra luôn mở `presence-9929-notify` | GSS:872-873 |
| `<userId>` | không | phiên dở: `isF` = `"F"` ⇒ `dataResume` (client tự chạy tiếp, §11.3); `gm` > 0 ⇒ X2 dở (Na Tra không có) | GSS:877, 880 |

## 4. Mức cược

- `betId` = `betKey + extraBetKey` (nối chuỗi, BD:76-78): `"15"` = mức ×1, nâng cấp 88. Gửi trong `ng.bId`.
- Tổng cược (243 cách, `PAY_LINE_ALLWAYS: true`, CFG:233) = `BETS[betKey] × EXTRA_BETS[extraKey]` (BD:68-70). Client trừ đúng số này khỏi
  nhãn ví lúc bấm quay (SGW:239, 254; SD:720-724) và từ chối quay khi ví âm (SGW:239, 244).
- Na Tra (CFG:27-43; IMG 1, 3, 4): 7 mức hệ số ×1 ×5 ×10 ×50 ×100 ×500 ×1000 = 25 / 125 / 250 / 1.250 / 2.500 / 12.500 / 25.000 mỗi xu;
  5 mức nâng cấp 8 / 18 / 38 / 68 / 88 xu. Tổng cược 200 … 2.200.000. Tiền thắng = **xu × giá xu** (không nhân mức nâng cấp).
- Server quyết danh sách thật bằng `mBet`/`eBet` (§3); thiếu khoá `DEFAULT_BET` "1" / `DEFAULT_EXTRA_BET` "5" thì client lấy khoá đầu (BD:38-47).

## 5. Lượt thường — `ng` ⇒ `state-updated` (`s` = 1)

Mẫu (TDATA phiên 0, rút gọn): `{"id":"1c0383e0-…","uId":"bo_user1","sId":"9929","cId":"9929---4af55ed0-…","v":1,"s":1,"bId":"55","mx":[15 mã],
"pl":["2;150000.00;3;6;10"],"s0":["11;8"],"wsc":8,"wsa":20000,"wa":150000,"wat":150000,"isF":"T","isT":"F","bt":…,"rt":…}`.

| Ô | Nghĩa | Nguồn |
|---|---|---|
| `id`, `v` | phiên và phiên bản (§2.3) | GSS:682-690 |
| `s` → `state` | 1 thường · 2 miễn phí (cả Đại Chiến lẫn Luyện Công) · 3 kết quả chọn · 4 Thiên Kiếp | `StateGameMode` (`cc-common/…/r007/CustomEnum.ts`); TDATA |
| `mx` → `matrix` | 15 mã, **theo cột**: cuộn `i` = `mx[3i..3i+2]`, **hàng 0 ở trên** | SU:110-117; DS:161; `N/r000/DataStore9929.ts:85-93` |
| `pl` → `payLines` | mỗi tổ hợp thắng một chuỗi `"<ký hiệu>;<tiền, 2 số lẻ>;<số cuộn>;<số cách>;<xu bảng trả>"`: `"2;150000.00;3;6;10"` = Hồng Lăng, 3 cuộn, 2×1×3 = 6 cách, 10 xu ⇒ 60 xu × 2.500 | SU:94-108 (client đặt tên trường 5 là `payableSymbol`); TDATA |
| `s0` → `scatter` | Scatter trên lưới: `"<chỉ số trong mx>;<xu>"` | `N/r000/DataStore9929.ts:33, 41-48` |
| `wsc`, `wsa` | tổng xu Scatter / × giá xu — **chỉ hiển thị**, không cộng vào `wat` | TDATA phiên 0 (`wat` 150.000 không gồm `wsa` 20.000) |
| `wa`, `wat` | tiền của khung này / cả phiên tới giờ | SGW:325-327; `N/r000/SlotGameWriter9929.ts:227-228` |
| `bg`, `bRe` | có Thiên Kiếp (`bg` 1, `bRe` 1) | `N/r000/SlotGameWriter9929.ts:230, 283-315`; TDATA phiên 2 |
| `fso` → `freeSpinOption` | ≥ 6 Scatter: `[1, 2]` ⇒ màn chọn | `…SlotGameWriter9929.ts:232, 315-336`; TDATA phiên 3, 4 |
| `jp` → `jackpotInfo` | nổ hũ trong lượt: `["9929_<k>_<LOẠI>;<tiền>"]`, phần tử **cuối** được đọc | `…SlotGameWriter9929.ts:236, 247-269` |
| `isF` | `"T"` ⇒ phiên xong ⇒ client mở lại nhãn ví (§11.4) | SGW:677, 694-698 |
| `isT` | `"F"` (thật) | GSS:901 |
| `bt`, `rt` | mốc thời gian của server cũ; không thấy client đọc | TDATA |

- Wild (`"K"`, CFG:220) trên lưới: client chạy hoạt cảnh "Hỗn Nguyên Đan" (`N/r002/JackpotTop9929.ts`) — **toàn bộ phía client**, phần trăm
  khởi đầu ngẫu nhiên (:58-65), cộng theo số Wild (:71-78); server không gửi gì cho nó. Có Thiên Kiếp hay không là `bg` của server.
- "Thắng lớn" do client tự hiện khi `wa ≥ 20 × tổng cược` và không nổ hũ (`…SlotGameWriter9929.ts:239`).

## 6. Chọn lượt miễn phí — `fo` ⇒ `state-updated` (`s` = 3)

- Màn chọn (`N/r001/FreespinOption9929.ts:142-200`): hai lựa chọn; `enableOption` (chỉ có trong TDATA hướng dẫn) ép một ô. Không có thì người
  chơi bấm, **hết giờ tự chọn 1** (:155-158).
- `opt` = 1 ⇒ **Đại Chiến** (`FreeGame`), `opt` = 2 ⇒ **Luyện Công** (`TopUpGame`) (`N/r000/SlotDirector9929.ts:132-147`).
- Trả lời: `{opt, s:3, fRe, fta, ssi:"<tổng s0>;0;0", s0, mx?, v:2, …}` — TDATA phiên 3 bước 1 (`opt 2, fRe 6, fta 6, ssi "498;0;0"`), phiên 4
  bước 1 (`opt 1, fRe 8, fta 8, ssi "108;0;0"`). Không tiền.

## 7. Đại Chiến (FreeGame) — `fg` ⇒ `state-updated` (`s` = 2, `opt` = 1)

Đọc ở `N/r000/FreeWriter9929.ts:24-158`. TDATA phiên 4 bước 2–9:

| Ô | Nghĩa |
|---|---|
| `mx`, `pl` | như lượt thường; ký hiệu **`"A1"`** = Na Tra (Wild **và** Scatter của chế độ này, CFG:222, 224); không Wild `K`, không A K Q (IMG 8) |
| `tsc` → `totalScatterCredit` | tổng "bí kíp" tới giờ: mỗi `A1` cộng giá trị Na Tra (= tổng xu Scatter lúc vào, `ssi` phần 1: 108 ⇒ 108, 324, 540, 648, 864) |
| `wa` | dòng + **mỗi `A1` trả giá trị Na Tra × giá xu** (bước 2: 250.000 dòng + 108 × 2.500 = 520.000) |
| `fa`, `wat` | cộng dồn của chế độ / cả phiên |
| `fRe`, `fta` | còn lại / tổng; ≥ 3 `A1` ⇒ client chạy hoạt cảnh +lượt (:109-132) và đặt `spinTimes = fRe` (IMG 8: "+3 lượt") |
| bước cuối | `isF "T"`, `bwa`, `wt "SUPER"`, `bwc "10,20,30"`, có thể `jp` (TDATA nổ GRAND ở bước cuối) |

Hết lượt (`fRe` vắng hoặc ≤ 0) ⇒ bảng tổng `TotalWinPanel` với `wat`, `fta`, rồi về lượt thường (:138-155).

## 8. Luyện Công (TopUp, hold & spin) — `fg` ⇒ `state-updated` (`s` = 2, `opt` = 2)

Đọc ở `N/r000/TopUpWriter9929.ts:64-250`, IMG 7. TDATA phiên 3 bước 2–7:

| Ô | Nghĩa |
|---|---|
| `mx` | `"A"` lửa tím = các Scatter lúc vào, **giữ nguyên chỗ và giá trị**; `"A1"` lửa xanh lá; `"A2"` lửa xanh lam; `"J"` = +1 SPIN (:291-298); `"10"` = ô trống |
| `s0`, `s1`, `s2` | tím / xanh lá / xanh lam, `"<chỉ số>;<xu>"` |
| `ssi` | `"<Σ tím>;<Σ xanh lá>;<Σ xanh lam>"` |
| `fRe`, `fta` | còn lại / tổng (6 lượt, không đặt lại khi có lửa mới) |
| bước cuối | `isF "T"`, `wa` = `fa` = `bwa` = **Σ mọi giá trị × giá xu** (19.920 × 2.500 = 49.800.000), `wat` = `fa` + hũ; `jp` khi đủ 15 ô |

Luật suy từ TDATA (khớp từng số): xanh lá = Σ tím; xanh lam = Σ tím + xanh lá + xanh lam **trước** lượt đó (hai xanh lam cùng lượt đều 2.988);
tiền chỉ trả ở bước cuối. 15 ô đều là lửa ⇒ nổ hũ (TDATA: GRAND ở mức 5).

## 9. Thiên Kiếp (bonus chọn hũ) — `mg` ⇒ `state-updated` (`s` = 4)

Kích hoạt trong lượt thường (`bg` 1, `bRe` 1), cần có Wild trên lưới (IMG 5; TDATA phiên 2 có `K`). Đọc ở `N/r000/MiniWriter9929.ts:23-130`,
`N/r000/MiniDirector9929.ts:42-104`:

| Ô | Nghĩa |
|---|---|
| `bv` → `bonusValue` | giá trị ô vừa mở: 1 MINI · 2 MINOR · 3 MAJOR · 4 GRAND (`MiniDirector9929.ts:20`); 5 · 6 · 7 = BONUS 25% · 50% · 100% (:47, `MiniWriter9929.ts:62`) |
| `bMx` → `bonusGameMatrix` | 15 ô, các ô đã mở mang giá trị, còn lại 0 |
| `bpRe`, `bRe`, `bTa` | lượt mở còn lại (15 − đã mở) / còn vòng / tổng vòng |
| `eba` → `extraBonusGameWinAmount` | sau khi mở ô BONUS: `"<GRAND>;<MAJOR>;<MINOR>;<MINI>"` = % × mầm từng hũ (TDATA: `"5.0E8;5.0E7;5000000.0;500000.0"` = 100% mầm ở mức 5) |
| bước cuối (mở đủ 3 ô cùng loại) | `jp ["9929_5_GRAND;1.00000132E9"]` = hũ + phần thêm của loại trúng; `ba` = `wat` = cùng số; `isF "T"`; client hiện hũ = `jp − eba[loại]` rồi cộng (`MiniWriter9929.ts:28-39`) |

- Mỗi lần bấm: `{cOp: <id ô>}` (`MiniDirector9929.ts:93-98`); 15 s không bấm thì client tự mở (`MD:48`, `MiniDirector9929.ts:260-266`).
- Cấu tạo bàn 15 ô theo client (`N/r004/MiniTable9929.ts:116-149`; CFG:82-107): 12 ô hũ, mỗi loại 3 ô — mức nâng cấp < 3 (8, 18) thì MAJOR,
  GRAND thành ô **khoá** `33`, `44` (`MINI_VALUE_1`), còn lại `1 2 3 4` (`MINI_VALUE_2`); và 3 ô Thưởng Thêm theo mức: 8–18 `[55, 66, 77]` (khoá
  cả ba), 38 `[5, 66, 77]`, 68 `[5, 6, 77]`, 88 `[5, 6, 7]` (IMG 3). Hết vòng, ô chưa mở được **client tự điền** từ phần còn lại của bàn
  (`MiniTable9929.ts:171-185`) ⇒ khung cuối chỉ cần các ô đã mở (đúng TDATA).
- `isSmallBet` (`N/r002/Jackpot9929.ts:196-199`): mức nâng cấp < 3 ẩn MAJOR, GRAND.

## 10. Hũ — bốn tầng × bảy mức hệ số

- Tên: Xích Hỏa = MINI, Tử Hỏa = MINOR, Thanh Hỏa = MAJOR, Lam Hỏa = GRAND (`N/r002/Jackpot9929.ts:24-29`; CFG:25 `JP_NAMES`).
- Khoá `"9929_<betKey>_<LOẠI>"` (JPC:117-120): hũ theo **mức hệ số** (×1…×1000), không theo mức nâng cấp.
- Mầm (IMG 4; CFG:46-75 khớp): MINI 5.000 · MINOR 50.000 · MAJOR 500.000 · GRAND 5.000.000, nhân hệ số (×1000: 5 tr / 50 tr / 500 tr / 5 tỷ).
- Vào game: `jp` là đối tượng đủ 28 khoá (§3). Cập nhật: `jackpot-updated` trên kênh hũ, thân là đối tượng khoá → tiền, **gộp** vào bản đang
  có (JPC:58-61). Trong khung lượt: `jp` là **mảng chuỗi** `"khoá;tiền"` (§5, §9).
- 🔴 **Kênh hũ là namespace socket.io, không phải lần vào game** (đo trên client thật, bước J): mất mạng thì client mở socket mới, socket.io
  tự mở lại mọi namespace của nó (`/p-9929-jackpot`, game-network.ts:1384-1391, 1535-1541) nhưng **không gửi `jg`** (gameStateSlot.ts:421-423
  chỉ đánh dấu mạng đã nối lại). Server đẩy hũ cho mọi socket đang mở kênh; socket mới mở kênh nhận đủ 28 hũ ở nhịp đầu rồi chỉ phần đổi.
- Bảng nổ hũ (`JackpotWin`) đếm tiền rồi **chờ người chơi chạm** để nhận (cc-common r008/JackpotWin.ts:150-161, 169-175); chỉ tự đóng khi
  đang quay tự động. Client đứng ở màn chọn hũ tới lúc đó — không phải lỗi server.
- Mức nâng cấp < 3 ẩn MAJOR, GRAND và hiện khung khoá (`N/r002/Jackpot9929.ts:127-199`).
- Nổ theo ảnh luật: Thiên Kiếp 3 ô cùng loại; đủ 15 Scatter trên lưới thường (IMG 5); Luyện Công đủ 15 ô (IMG 7); mỗi Na Tra ở Đại Chiến có
  "% trúng hũ" (CFG:302; IMG 8). Ba cách sau: Tử Hỏa ở mức 8–18, Lam Hỏa ở 38–88 (IMG 7, 8); 15 Scatter: ảnh ghi "Xích Hỏa / Tử Hỏa" ở
  8–18 và "Thanh Hỏa / Lam Hỏa" ở 38–88 (IMG 5) — chọn một trong hai thế nào: §17.
- Thưởng Thêm BONUS 25/50/100%: "tiền thưởng của tất cả các hũ sẽ tăng thêm … của giá trị khởi tạo hũ" (IMG 4) — chỉ trong vòng Thiên Kiếp
  đó, trả cho hũ trúng (`eba`, §9).
- Sảnh: icon `ico_natra` có nhãn hũ (`ico-game-pack/data/prefabs/ico_natra.prefab:251, 546`), nghe `JackpotUpdateGame` theo gid
  (`lobby/_restored_scripts/r001/FullScreenGameItemView.ts:160-185`) — nguồn số đọc ở bước REST/sảnh (THIET-KE §9).

## 11. Phiên, đồng hồ chờ, lỗi, ví

### 11.1 Gửi lại

Mọi lệnh game `resendCount 100`, chờ ack (GSS:41-307). Không có ack thì CommandManager gửi lại **cùng `cId`, cùng thân** (GN:338-358). Cổng
cc30 ack mọi `q52` ngay lúc đọc (`Cc30Connection.cs:315-317`) ⇒ gửi lại chỉ xảy ra quanh lúc nối lại socket.

🔴 **Token của lệnh sau khi nối lại:**
- `GameStateManager` đọc token **một lần**, lúc vào game (GSS:381), rồi gửi nó ở mọi lệnh (GSS:742).
- Socket mới sau khi mất mạng mở bằng token **mới nhất** của URL (GN:1504-1508) và không gửi `jg`, nên không có lần pin nào.
- Host gia hạn token của socket ngồi bàn mỗi 10 phút. Nếu gia hạn đã xảy ra, token slot gửi lên không phải token của socket mới.
- Socket vì vậy nhận thêm token mà kho định danh nói là **của chính login đó** (`Cc30Session.AcceptsAsync`, `Cc30Tokens.Keep`).
- Trước bản sửa (QA prod 2026-11-21): mọi lệnh slot trên socket mới bị bỏ; client đứng ở "mất kết nối".

### 11.2 Hết giờ

- Sau ack, client chờ kết quả: lệnh game **5 s** (`recoverEvent "PANIC"`), `jg` 10 s (`"DIE"`) (GSS:41-187, 756-769).
- PANIC ⇒ gửi `glt {stateType:"9929", sId, objectId:userId}` (GSS:696-708); server trả **`state-pushed`** có `cIdt` = mã lệnh đang chờ và trạng
  thái phiên **sau** lệnh đó (client gọi `stateUpdate` với nó, GSS:935-951), hoặc `error:[{cd, cId}]` (GSS:947-950). `cIdt` khác ⇒ hỏi lại mỗi 2 s,
  tối đa 10 lần, rồi "lệch dữ liệu" (GSS:954-960).
- DIE ⇒ "lỗi hệ thống", thoát (DIR:558-564).
- Đồng hồ chờ chạy song song (`_waitForNetwork`, GSS:764-769): không có câu trả lời ⇒ hộp "mất kết nối" (DIR:566-572).

### 11.3 Phiên dở khi vào lại

`<userId>` trong `client-join-game-result` với `isF "F"` (GSS:877) ⇒ `makeScriptResume` (`N/r000/SlotGameWriter9929.ts:22-180`) đọc
`nMx` (`normalGameMatrix`), `nLn`, `bRe`, `fRe`, `fMx`, `bMx`, `wat`, `bId`, `fso`, `wo`, `s0`, `ssi` và chạy tiếp (Thiên Kiếp, màn chọn, lượt miễn
phí). Có phiên dở thì client khoá đổi mức cược và nút quay thường (DIR:330).

### 11.4 Ví

- Lúc bấm quay client trừ tổng cược trên nhãn và **tạm dừng nhận số dư** (SGW:254-256; SD:720-724, 844-849); chỉ mở lại khi `isF` (SGW:694-698;
  SD:851-865). Sau đó số dư mới tới (`wallet-updated` của `wallet-service-id`, GN:525-541) mới hiện.
- ⇒ Server **phải đẩy số dư** sau mỗi giao dịch của phiên; không đẩy thì nhãn ví đứng ở "số dư − tổng cược", thiếu tiền thắng. Đẩy sớm không lộ
  kết quả (nhãn đang tạm dừng). Khác Mini Slot: `LedgerBalancePublisher` cố ý **bỏ** tham chiếu 15 (`backend/src/Platform.Infrastructure/Outbox/
  LedgerBalancePublisher.cs:43`).
- Lượt trả tiền trúng **đúng bằng** tổng cược không để bút toán nào trên ví (sổ cái gộp theo tài khoản, bỏ phần ròng 0 — `PostingRules.Normalize`)
  ⇒ không có gì lên bus ⇒ nhãn đứng ở "số dư − tổng cược" (e2e Ông Đồ bước J bắt được). Vì vậy ghế slot cc30 **tự gửi** `wallet-updated` cho socket
  của nó khi phiên xong (`Cc30Session.TellWalletAsync`, sau khung `isF`), kể cả cùng `version` đã gửi: client nhận `version` bằng bản đang có
  (`_restored_scripts/_chunks_common/game-network.ts:611`, `version <= mới`).
- Khung không mang số dư ở chế độ thật (TDATA có `wallet` chỉ vì chơi thử).

### 11.5 Lỗi — `error-pushed`

Thân `[{cd|code, cId}]` (GSS:850-865; `cd`→`code`, MKM:283-285):

| Mã | Client làm gì | Nguồn |
|---|---|---|
| `0001` | "không đủ tiền", hộp thoại, chơi tiếp | GSS:855; DIR:626-628 |
| `W…`, `0000` | lỗi ví, hộp thoại; `0000` ngắt | GSS:855; DIR:615-625 |
| `0007` | "không có phiên chơi", **thoát** | DIR:629-632 |
| `0014` | "không có lựa chọn lượt miễn phí", **thoát** | DIR:637-640 |
| `0029` | "nhóm đang bảo trì", **thoát** (dùng cho công tắc game đóng) | DIR:633-636 |
| còn lại | "lỗi hệ thống", **thoát** (`_gotoDieMode`) | GSS:856-861; DIR:584-591 |

## 12. Chơi thử

Nút chơi thử (`UIManager.switchMode`, `cc-common/…/r011/UIManager.ts:430-433`): **5 phiên đầu phát lại TDATA** ở client (GSS:501-521), không
gửi gì; từ phiên thứ 6 gửi `ngt` / `fot` / `fgt` / `mgt` (GSS:462-606) và đợi khung `isTrialMode` có `wallet`, `trialJpl` như TDATA. Không ai trả
lời ⇒ 10 s rồi "lỗi hệ thống" (`recoverEvent "DIE"`). Rời chế độ thử: `lgt` ⇒ `lgtr {status:"0"}` (GSS:963-967). Đề xuất: THIET-KE §2.

## 13. REST (gốc `API_URL`, `Authorization` = token thô; riêng `jackpothistory/slot` server trả không cần token — slotlib gọi nó không có header, xem hợp đồng respin §3.9.3, đã xoá ở gói dọn 2C)

| Lệnh | Tham số | Trả | Nguồn |
|---|---|---|---|
| `GET history/getHistoryUserSpins` | `serviceId=9929, from, size` | `{data:{total, resultList:[{sessionId, time, totalBetAmount, bettingLines, totalWinAmount, walletOption, …}]}}` | `cc-common/…/r006/SlotBetHistory.ts:83`; SBH:157-170, 202-212; `…/r006/SlotBetCellHistory.ts:73` |
| `GET history/getHistoryUserSpinDetails` / `…SpinSummary` | `psId` (+ trang) | chi tiết từng bước của một phiên | `…/r006/SlotBetHistoryDetail.ts:175-212` |
| `GET jackpothistory/slot` | `serviceId=<tiền tố><9929>, from, size, type="GRAND-MAJOR", betIds="10-20-30-40-50-60"` | `{total, data:[…]}` (khác dạng trên) | `…/r007/SlotJackpotHistory.ts:75, 85-114`; SBH:139-155, 196-200; CFG:135-136 |

Ô của từng dòng và màn chi tiết (`N/r003/*`) đọc đủ ở bước REST (THIET-KE plan bước H). Bốn đường **chưa có** trong backend (grep 2026-11-06)
⇒ không đụng `Cc30SharedRoutes`.

**Đọc đủ ở bước H** (2026-11-06; CC = `cc-common/_restored_scripts`, N = `cc30-natra-9929/_restored_scripts`):

- **Chung:** URL = `API_URL` (`/cc30/`) + đường, không `/` đầu (CC/r003/serviceRest.ts:96). `Authorization` = token thô; lời trả không
  đổi khoá (không qua `mapObjectKey`) ⇒ gửi đúng tên dài dưới đây. Trạng thái khác 200 mà có thân ⇒ client chạy CẢ đường thành công
  lẫn đường lỗi (:104-107) ⇒ lỗi trả không thân.
- **getHistoryUserSpins** `?serviceId=9929&from=<độ lệch dòng>&size=6` (CC/r007/SlotBaseHistory.ts:157-170) ⇒
  `{data:{total, resultList}}`. Mỗi dòng (CC/r006/SlotBetCellHistory.ts:72-91; N/r003/DotsHistory9929.ts:24-31):
  - `sessionId`: chuỗi, client hiện 8 ký tự cuối và gửi lại làm `psId`;
  - `time`: mili giây;
  - `totalBetAmount`, `totalWinAmount`;
  - `totalBonusWinAmount` / `totalJpWinAmount` > 0 ⇒ chấm thưởng;
  - `selectedOption`: 1 chấm Free, 2 chấm Topup.
  - `bettingLines`, `walletOption` không có tác dụng ở Na Tra.
  - **Cả họ (2026-11-19, nhánh `fix/cc30-history-rows`):** dòng nào cũng có `freeGameTotal` (số bước `fg` của phiên) và `totalFreeWinAmount` (tiền
    các bước đó) — chấm Free của Ông Đồ, Lân Sinh, Momotaro, Santa (CC/r006/DotsHistory.ts:53), Bí Ngô (`DotHistory9801.ts:26`), Frankenstein
    (CC/r110/BetCellHistoryModule.ts:106, 139-144); bản trả dòng cố định có `bettingLines` (Bí Ngô 15, Momotaro 25: cột dòng, CC/r006/
    SlotBetCellHistory.ts:73 khi `PAY_LINE_ALLWAYS` false; Frankenstein 20: nút dòng của slotlib tắt trong prefab). Tứ Thần Thú đánh các lần rơi
    của chuỗi bằng `fg` ⇒ chúng được đếm, nhưng ô của 9948 không có chấm. Không có chấm Topup (chỉ Na Tra có vòng Top-up, chấm của nó đọc
    `selectedOption`), không ví khuyến mãi (`walletOption`), `betDenom` không bản nào đọc (nhãn của 9765 không nối).
- **getHistoryUserSpinSummary** `?serviceId&psId` (khi mở một dòng) và **…Details** `?serviceId&psId&from=<chỉ số bước>&size=1&scroll=true`
  (khi chọn một tab), CC/r006/SlotBetHistoryDetail.ts:187-213. Cả hai trả `{data:{resultList:[MỘT mục], scroll:[…]}}`.
  - 🔴 **`scroll` bắt buộc**, kể cả mảng rỗng: Na Tra gọi `forEach` không kiểm null (N/r003/SlotBetHistoryDetail9929.ts:191).
  - Mỗi mục `scroll` dạng `"chỉ số:kiểu:…"` (:191-207): `normal` (chỉ số = tab Normal); `free` với trường 3 = 1 ⇒ tab "Free" n, khác
    ⇒ "Topup" n; `bonus` ⇒ "Bonus" n; `free_option` đặt lại bộ đếm, không tạo tab. Chỉ số của tab phải ≥ 1.
  - Mục tóm tắt (N/r003/SlotBetSummaryHistory9929.ts:60-72): `totalWinAmount`, `totalNormalWinAmount`, `totalFreeWinAmount`,
    `selectedOption` (SỐ, so `===`), `jpInfo:[{id ∋ "MINI"…"GRAND", amt}]`.
  - Mục bước (N/r003/SlotBetTableHistoryDetail9929.ts:39-90):
    - `matrixResult`: phẳng, theo cột (bước chọn ô: số của bàn chọn ô);
    - `matrixFormat` `[3,3,3,3,3]`;
    - `result.scatter` / `scatter1` / `scatter2`: **cả ba luôn là mảng**, mục `"vị trí;xu"`. Tab Free: tổng của `scatter` hiện trên ô `A1`.
    - `selectedOption` (số);
    - `winAmount`; `totalFreeWinAmount` / `totalBonusWinAmount` (điều kiện để tab hiện tiền);
    - `latestWinJackpotInfo:[{jackpotId, jackpotAmount}]`.
- **jackpothistory/slot** `?serviceId=kts_9929&from&size=8&type=GRAND-MAJOR&betIds=10-20-30-40-50-60` ⇒ `{total, data:[…]}`.
  - Mỗi dòng (CC/r007/SlotJackpotCellHistory.ts:54-73): `time` (mili giây, **số** — không parseInt), `dn`, `betAmt`, `jpAmt`, `jpType`
    (đúng "GRAND" hay "MAJOR").
  - `type` = các tầng, nối bằng gạch ngang.
  - `betIds` không phải bet id nào của Na Tra (bet id là "11"…"75"); server cũ dùng nó ra sao: client không cho biết.
  - **Lần nổ ảo** (chủ dự án, 26/12/2026: lịch sử nổ hũ của game nào cũng có người; V1129): trộn vào giữa các lần nổ thật theo thời gian,
    `total` đếm cả hai. Chỉ hai bậc popup hỏi: mỗi bản trung bình 1 lần GRAND và 2 lần MAJOR mỗi ngày, chia cho các mức cược, mức rẻ nhiều hơn.
    Tiền = mầm của quỹ, cộng 0,4 % mầm mỗi ngày kể từ lần nổ ảo trước và phần lẻ dưới 2 % mầm: hũ thật của họ này chỉ lớn lên bằng lượt quay
    thật nên luôn đứng gần mầm. Mã: `Games.Slots/Cc30/Cc30VirtualPops.cs`, đọc qua `SlotVirtualBoards`.
  - Chỉ để xem: không dòng DB, không trừ hũ, không vào sổ hay thống kê. Công tắc từng game ở trang admin của slot, trong ô "Hũ"
    (`game.slot_virtual_board`); tắt thì sau khoảng 30 giây chỉ còn lần nổ thật.
- **Nhãn hũ icon sảnh** (gid 421, một nhãn): `GET /api100/gameapi/public/jackpot/all` lúc nạp cấu hình sảnh, không hỏi lại. Client gom
  theo `gameId`, xếp `betting` tăng dần, nhãn hiện số dư mục đầu (lobby BEConfigLoaderView.ts:462-519; FullScreenGameItemView.ts:174-186).
  Đẩy socket `cmd 317` cũng được (LobbyViewController.ts:2096-2129); `cmd 10000` không cho 421.

## 14. Luật Na Tra trên ảnh (IMG 1–8)

- 5×3, **243 cách thắng**; tính từ cuộn 1 liên tiếp sang phải (trừ Scatter); mỗi ký hiệu chỉ trả tổ hợp lớn nhất (IMG 1).
- Tiền = (tích số ô khớp mỗi cuộn) × xu bảng trả × giá xu (25 ở ×1). Ví dụ in: `(2 x 1 x 3) x 10 = 60 xu x (25 x 10) = 15,000` (IMG 1).
- Bảng trả, đơn vị xu (IMG 2; CFG:115-126): mã 33 (ông béo, khung vàng) 35/65/250 · 44 (người cầm tháp) 15/50/200 · 55 (nữ tướng) 15/35/150 ·
  66 (vòng lửa) 10/30/100 · 2 (Hồng Lăng) 10/15/50 · 3, 4, 5, 6 (bốn ký hiệu chưa nâng cấp) 5/10/20 · A K Q (mã 7, 8, 9) 5/9/12 — cho 3/4/5.
- Wild `K` thay mọi ký hiệu trừ Scatter (IMG 2); dải cuộn hiển thị của client chỉ có `K` ở cuộn 2–4 (CFG:223).
- Nâng cấp theo mức (IMG 3; `EXTRA_BET_SYMBOL` CFG:113): 8 không · 18 vòng lửa 6→66 · 38 + nữ tướng 5→55 · 68 + người cầm tháp 4→44 · 88 + ông
  béo 3→33. Giá trị Scatter: 8 ⇒ {8}; 18 ⇒ 8~18; 38 ⇒ 8~38; 68 ⇒ 8~68; 88 ⇒ 8~168 (`RANDOM_ACTIVE_SYMBOL` CFG:114).
- Hũ: §10. Wild tích Hỗn Nguyên Đan, "có khả năng" vào Thiên Kiếp (IMG 5). ≥ 6 Scatter ⇒ chọn Luyện Công (6 lượt) hoặc Đại Chiến (8 lượt) (IMG 6).
- Luyện Công: §8 (IMG 7). Đại Chiến: §7 (IMG 8).

## 15. Tám bản còn lại — khảo sát

Khảo sát 2026-11-06 (agent đọc, các điểm then chốt đã kiểm lại tận dòng). Chung cho cả tám: **phong bì, phiên (`id`, `v`), mã lệnh, đồng hồ
chờ, lỗi, ví là của `cc-common` (§2, §11), không đổi**; mỗi bản có **ô riêng, dạng lưới riêng, nội dung `eData` lúc vào riêng**, nhiều bản có
bảng khoá riêng ngoài MKM. Mỗi bundle có `TutorialData<số>.json` — khung thật cùng kiểu TDATA. Tên tệp trùng với Na Tra **không** có nghĩa trùng
mã: sau khi chuẩn hoá mã số, 24 cặp tệp của Ông Đồ khác gần hết (chỉ `Turbo` gần trùng). 🔴 Ở ba bản, **thang cược trong Config sai so với ảnh
luật và TDATA** ⇒ server phải gửi `mBet` đúng (§3).

### 15.1 Ông Đồ (418, `"9932"`) — viết tắt `OD:` = `cc30-ongdo-9932/_restored_scripts/`

**Đọc đủ ở §18** (2026-11-06); các dòng dưới là khảo sát ban đầu.

- 5×3, **243 cách** (Info_4); chế độ: thường + miễn phí (`ng`, `fg`); không `fo`/`mg`/TopUp/nâng cấp. Lệnh lên mang `v: 2` (`SERVER_VERSION: 2`,
  `OD:r001/Config9932.ts:222`; cổng không kiểm `v`, `backend/src/Platform.Protocol/Cc30/Cc30Envelope.cs:112-121`).
- `BETS` 1.000…1.000.000 (8 mức) là **tổng cược**; giá xu = tổng / 50 (`OD:r001/Config9932.ts:28-42`; `OD:r001/Bet9932.ts:23-30`). Hũ: GRAND
  ("Hũ TÀI"), MAJOR ("Hũ LỘC").
- Cơ chế riêng: **dải thưởng 7 ô** trên cuộn (`bro` dải hiện tại, `abro` dải mọi mức cược, `nxbro` dải sau lượt miễn phí; MKM:355-368): ô màu
  mang chữ + xu, ô vàng (Phúc/An/Khang). Scatter rơi dưới ô màu ăn xu, dưới ô vàng ⇒ 10 lượt miễn phí (+2 trong vòng miễn phí); gom chữ
  Cung-Hỷ-Phát-Tài ⇒ GRAND, Tấn-Tài-Tấn-Lộc ⇒ MAJOR; vòng thường khoá ô trên cuộn 2 và 4 (`OD:r001/DataStore9932.ts:24-25, 60-117`).
- Vào game: `extendData.eData` = **chuỗi dải của mọi mức** `"10:…,20:…"`, không phải `bw:` (`OD:r001/Director9932.ts:36-48`). Nối lại đọc khoá
  **dài** `normalBonusRolls` (MKM chỉ có `nbro`→`normalBonusRoll`).
- Bảng trả (xu): 2 ấn rồng 50/100/150 · 3 nghiên bút 40/80/120 · 4 lì xì 30/60/90 · 5 quạt 20/40/60 · 6, 7 15/30/45 · 8, 9 (A, K) 10/20/30 · B, C
  (Q, J) 8/16/24; Wild `K` chỉ cột 2–4.

### 15.2 Tây Du (412, `"9956"`) — `TD9:` = `cc30-tayduthankhi2-9947/_restored_scripts/`

- All-ways, **lưới mở rộng 3→6 hàng**: Wild (cũng là Scatter "Kim Đan", cột 2–4) liên tiếp từ cột 2 mở thêm hàng; `mx` 15…30 ô, `mx0` luôn 30
  ô (`TD9:r004/DataStore9947.ts:25-79`). Lệnh lên `v: 2`.
- Miễn phí "Đại Náo Thiên Cung": 8 lượt, Wild dính do server đặt, **hệ số `mul`** +1 khi một vũ khí phủ cả 5 cột, nhân tổng cuối
  (`TD9:r006/FreeWriter9947.ts:44-179`). Bonus "Tiệc Bàn Đào": 3 Hồ Lô (`R`, cột 1-3-5) ⇒ chọn 9 quả đào, **`mg` với `openCell` 1–9**
  (`TD9:r006/MiniWriter9947.ts:84-94`), ô `symV` ngoài MKM, luôn kết thúc bằng hũ (GRAND / MAJOR / MINOR = 1 / 2 / 3).
- Thang thật: giá xu 20…5.000, **tổng = 100 × giá xu** (2.000…500.000) — Config ghi `BETS` là giá xu ⇒ `mBet` phải là tổng cược.
- `JPA` (người khác nổ hũ) hiện popup, cần `jpInfo[0].amt/dn/jpId` (`TD9:r003/JackpotPopUp9947.ts:87-104`). Nối lại đọc khoá dài `wildPosition`.

### 15.3 Tứ Thần Thú (411, `"9966"`) — `TT9:` = `cc30-tuthanthu-9948/_restored_scripts/`

- **Đọc đủ ở hợp đồng cascade (đã xoá ở gói dọn 2C) §2** (2026-11-19); các dòng dưới là khảo sát ban đầu. Sửa: thanh `wst`
  đếm ô của mọi cụm (Wild đếm lại ở mỗi cụm), về 0 mỗi lượt trả tiền; `fg` là bước rơi **hoặc** bước thần thú (`uf` rồi `fr`); ngưỡng mặc định 500 ở
  `TT9:r001/ProgressBarFeature9948.ts:74-109`; thắng lớn client tự tính ở 10×; mầm GRAND 1.000 × tổng cược.
- **5×5 theo cụm** (≥ 4 liền kề ngang/dọc), **rơi tầng**: mỗi bước rơi là một `fg` ở trạng thái `s: 2`, `fRe` do server lái
  (`TT9:r004/FreeGameDirector9948.ts:34`, `TT9:r004/FreeGameWriter9948.ts:217-228`); `pl` dạng cụm `"ký hiệu;vị trí;tiền;số ô"`.
- Thanh thu thập mở 4 thần thú ở 10/30/50/70 ô và **hũ GRAND duy nhất ở 350** (ảnh; client mặc định 500 tới khi `eData` lúc vào gửi ngưỡng,
  `TT9:r004/Director9948.ts:32-36`). Khoá riêng `wf wst uf fr rf` (`TT9:r004/DataStore9948.ts:95-107`); `pro` là chuỗi `"0;0"`.
- Thang thật 8 mức, **tổng = 20 × giá xu** (1.000…500.000); Config 10 mức khác hẳn. `JPA` cần `jpInfo[0].dn` (thiếu là ném lỗi).

### 15.4 Lân Sinh Phú Quý (330, `"9738"`) — `LS:` = `cc30-lan-sinhphu-quy-9738/_restored_scripts/`

- 5×4, **1024 cách**; Scatter cũng trả tiền; miễn phí 8/12/20 lượt cho 3/4/5 Scatter liên tiếp từ cột 1, +5 khi trúng lại; ba loại Wild
  (`K`, `K1` lấp cột bằng `KS`), "Dải Vàng".
- Bonus "Lì Xì Phát Lộc": 12 phong bao, **`mg` với `openCell` 0–11** (lớp chung, 0-based), 4 hũ, tiền = hũ + thưởng kèm theo loại (`bic`).
- Khoá riêng **đổi tên và xoá khoá gốc**: `tfw cst gsi ami lwb bic lreu ngsi fgsi wsbb` (`LS:r001/DataStore9738.ts:126-142`); `mx0` là chuỗi nối
  `:`; vào game `eData` có phần `amc:` (mức hũ theo cược) cạnh `bw:`. Thắng lớn chỉ khi server gửi `bwa`.
- Thang thật 10 mức, **tổng = 20 × giá xu** (1.000…1.000.000); Config 6 mức khác.

### 15.5 Frankenstein (433, `"9765"`) — `FR:` = `cc30-frankenstein-9765/_restored_scripts/`, `SL` = `_restored_scripts/_chunks_common/slotlib.ts`

- **Đọc đủ ở hợp đồng respin (đã xoá ở gói dọn 2C) §3** (2026-11-12); các dòng dưới là khảo sát ban đầu (đúng ở mọi điểm
  đã kiểm lại).
- 🔴 **Client dựng trên ngăn xếp khác** (khung "SlotModule" `cc-common` r070–r112 + `eno.Game` trong SL), không dùng `gameStateSlot`; **dây
  vẫn cùng lệnh, cùng sự kiện, cùng khoá ngắn** (`useShortParam`, SL:8753). Khác: **`nm` (nextMode) bắt buộc** (`FAKE_NEXT_MODE: false`,
  `FR:r001/GameConfig97652.ts:28`), `fm` dựng cây nối lại; cập nhật hũ nghe **`jud`** (SL:8380-8387 — gửi `jud` thì cả khung r011 cũng nhận, GSS:387-394);
  `ng` thêm `l` (ngôn ngữ); bảng khoá riêng `pt` (SL:2579-3097: `jp`→`jackpot`, `bwa`→`bigWinAmount`…); `s`: 1 thường, 2 miễn phí, 8 respin.
- 5×3, **20 dòng** (Config ghi `LINE_NUMBER: 25` — lệch hiển thị). Pin Mini `A1`, Pin Mega `A` (2×2, `fBi`/`hBi`): 6–14 pin ⇒ Instant Cash ×5…×500
  tổng cược (`icAmt`), 15 pin ⇒ JACKPOT; Pin Mega đủ 2×2 ⇒ 10 lượt miễn phí; trong miễn phí ≥ 5 Pin Mini ⇒ **respin dính pin bằng `rg`**
  (`rSi`, `nIr`, `rRe`). Một hũ GRAND theo mức. Thang: tổng = 20 × giá xu, 10 mức (1.000…1.000.000), `mBet` = tổng cược.

### 15.6 Santa Hậu Đậu (431, `"9780"`) — `SA:` = `cc30-the-xmas-bag-9780/_restored_scripts/`

- **Đọc đủ ở hợp đồng cascade (đã xoá ở gói dọn 2C) §3** (2026-11-19); các dòng dưới là khảo sát ban đầu. Sửa: `ss 81` không có
  mẫu nào và dòng nguồn dẫn dưới không chứa số đó; `rRe 1` nằm ở khung **trước** `rg` (cả khung Elf không thắng); thang thật 10 mức khoá `a` (Config 6 mức
  sai); mầm GRAND 500 × tổng cược; `pl` cần ≥ 5 trường; thắng lớn theo `bwa`.
- Khung r011 **biến thể rơi tầng** (`cc-common` r014/r015) + **mua tính năng** (r013): mỗi lần nổ–rơi là một bước **`rg`** do server lái (`s: 8`,
  `ss` 81/82, `rRe: 1`; `cc-common/_restored_scripts/r015/SlotDirectorCascade.ts:51`); mua = `ng` với `betId = betKey + chỉ số mua`, giá =
  `eBet[k > 0] × tổng cược` ⇒ `eBet` phải có `0;1`.
- 5×4, **1024 cách**; Santa `R1` biến ô thành quà (xu vàng `R3` ×0,1–×8 tổng cược; tuần lộc `R4` tiền tới ×12 hoặc hệ số tới ×5; `JP` = hũ, chỉ
  trong miễn phí); Elf `R2` hệ số cộng dồn; 3 Scatter ⇒ 8 lượt (+5). Một hũ GRAND.
- Vào game: **`extendData.ec` bắt buộc**, `eData` có `:` thì phải có đoạn `gp:` đủ 2 phần (`SA:r001/Director9780.ts:40-44, 110-125`); 17 khoá riêng
  ngoài MKM (`tw`, `iCF`/`iCN`, `mulF`/`mulN`, `eMPF`/`eMPN`, `mx0F`/`mx0N`, `sMP`, `cna`, `ra`…).

### 15.7 Momotaro (432, `"9812"`) — `MO:` = `cc30-momotaro-9812/_restored_scripts/`

- Khung r011, không rơi tầng. **6×4, 25 dòng** (`PAY_LINE_ALLWAYS: false`); `pl` có trường 5 = hệ số.
- **Đọc đủ ở hợp đồng respin (đã xoá ở gói dọn 2C) §4** (2026-11-12); các dòng dưới là khảo sát ban đầu.
- Wild `K` chém quỷ; Chó `R1` ⇒ **đổi mới cả ma trận bằng `rg`** (đọc đủ: trừ `K`, `R4`, `JP`), Khỉ `R2` biến ô thành một loại, Trĩ `R3` ×2/×5; Quỷ Binh `R4` bị diệt thành `K4`,
  đẩy **thanh tiến trình theo từng mức cược**; đủ ⇒ 5 lượt miễn phí đánh Quỷ Vương (`JP` 2×2, máu `oKH` 10→0); hạ ⇒ JACKPOT GRAND.
- 🔴 **Trạng thái bền theo người × mức cược** (tiến trình quỷ) gửi lúc vào trong `eData` `gp:…#okh:…#op:…` — thiếu đoạn nào client ném lỗi
  (`MO:r000/Director9812.ts:35-56`). 15 khoá riêng (`aWMD`, `aMD`, `aPD`, `oP`, `iOP`, `oKH`, `oKMD`…). Bản ghi khung thật ở
  `cc30-momotaro-9812/scripts/tutorialData/TutorialData9812VND.json`; tệp `scripts/tutorial/TutorialData9812.json` là của game khác (`sId "9965"`),
  không scene nào dùng.

### 15.8 Bí Ngô Ma Quái (429, `"9801"`) — `BN:` = `cc30-haunted-pumpkins-9801/_restored_scripts/`

- **Đọc đủ ở hợp đồng respin (đã xoá ở gói dọn 2C) §2** (2026-11-12): respin là chuỗi (Wild mới ⇒ thêm một lượt), mặt
  trăng vào miễn phí, `ss` 81 cho khung respin; các dòng dưới là khảo sát ban đầu.
- Tên in trên ảnh luật là **"Bí Ngô Ma Quái"** (prompt, icon sảnh: "Bingo Ma Quái"). Khung r011. 5×3, **15 dòng**; `BETS` trong Config khớp TDATA.
- Ô mang hậu tố: `"K-3"` = Wild ×3, `"A-1"` = Scatter có tăng mốc; Wild lan sang ký hiệu cao cấp kề bên (`sRw`); **Wild dính + 1 respin bằng `rg`** ở
  lượt thường (⚠️ `rg` vừa là tên lệnh vừa là khoá dữ liệu "respinGame" của bản này).
- 🔴 **Tiến Trình Mặt Trăng 5 mốc, lưu theo từng mức cược** (`tFp`), gửi lúc vào ở **đoạn `#` thứ hai** của `eData` (`gp:<betId>:<n>;…`); `eData` không có
  `#` ⇒ client ném lỗi (`BN:r001/Director9801.ts:84`). Đủ mốc ⇒ 8 lượt miễn phí; trong đó 3 Wild cùng cột ⇒ +2; 15 ô Wild ⇒ hũ GRAND và kết thúc ngay.

### 15.9 Chung cho tám bản — cho thiết kế

- **REST giống Na Tra** (`history/getHistoryUserSpins`, `…Details`, `…Summary`, `jackpothistory/slot` tiền tố `kts_`); mỗi bản đọc thêm vài ô riêng.
- **Bước sau của phiên** gồm: lượt miễn phí `fg`, chọn ô `mg` (đánh số khác nhau), **respin / rơi tầng `rg`** (Frankenstein, Santa, Momotaro, Bí Ngô),
  và Tứ Thần Thú rơi tầng bằng `fg`.
- **Trạng thái mang sang phiên sau, theo người × mức cược**: dải thưởng Ông Đồ, tiến trình quỷ Momotaro, mặt trăng Bí Ngô, mức hũ Lân (`ami`).
- Năm bản chỉ có **một hũ GRAND**; mầm chơi thử gợi ý 500×–800× tổng cược (Santa, Frankenstein, Momotaro), 10.000× cược dòng (Bí Ngô).
- Số trong `jp` của TDATA có dạng `"4.00005E8"`; client đọc bằng `Number()` ⇒ server gửi số nguyên.

## 16. Tật của client

1. Token chụp một lần lúc khởi tạo (GSS:381) và gửi mãi (GSS:741-744); cổng chỉ nhận token mới nhất và liền trước
   (`Cc30Tokens.cs:57-63`) ⇒ **gia hạn hai lần là lệnh slot bị bỏ** (THIET-KE §4.2).
2. Popup lịch sử dùng token lúc `auth/token/login` (`cc-common/…/r000/globalNetwork.ts:61-66`; `…/r006/SlotBetHistory.ts:89`) ⇒ có thể 401 sau
   15 phút chơi liền (kiểm ở bước REST).
3. "Thắng lớn" tính ở client (≥ 20 × tổng cược), không theo `wt`/`bwc` của server ở lượt thường.

## 17. Chưa có nguồn — đề xuất ở THIET-KE §2

- Trọng số cuộn, RTP, xác suất vào Thiên Kiếp theo số Wild, xác suất ≥ 6 Scatter, "% trúng hũ" của Na Tra ở Đại Chiến, xác suất lửa mới /
  +1 SPIN ở Luyện Công — client không biết.
- 15 Scatter nổ hũ nào trong cặp (IMG 5).
- Thiên Kiếp: thứ tự lật (hũ nào trúng, có mở ô thưởng không) và ô khoá có được lật ra không — client chỉ cho cấu tạo bàn (§9).
- Phần góp hũ, cách chia cho 4 tầng.

## 18. Ông Đồ (418, `"9932"`) — đọc đủ

Đọc 2026-11-06 (phase Ông Đồ). Viết tắt thêm:

| Viết tắt | Tệp |
|---|---|
| OD: | `cc30-ongdo-9932/_restored_scripts/` ; ODCFG = `OD:r001/Config9932.ts` ; ODDS = `OD:r001/DataStore9932.ts` |
| ODMS / ODMT | `OD:r005/MiniSymbols9932.ts` / `OD:r005/MiniTable9932.ts` (dải thưởng) |
| ODT | `cc30-ongdo-9932/scripts/tutorial/TutorialData9932.json` — 3 phiên chơi thử, **khung thật** của server cũ (người `bot_tutorial`, 2022-01-10): phiên 0 một lượt `bId "70"`; phiên 1 một lượt `"80"`; phiên 2 vào miễn phí, 10 lượt miễn phí, nổ GRAND |
| ODIMG n | `cc30-ongdo-9932/data/UI/BigImages/InfoPages/Info_n.png` (5 trang luật) |

### 18.1 Lệnh, chế độ, cược

- Chỉ hai chế độ: thường (`ng`, `s` 1) và miễn phí (mỗi lượt một `fg`, `s` 2); không `fo`, `mg`, `rg` (`OD:r001/Director9932.ts:50-57` chỉ dựng
  hai chế độ đó). Phiên = lượt trả tiền (`v` 1) + các lượt miễn phí nó mở (`v` 2, 3, …). Lệnh lên mang `v: 2` (`SERVER_VERSION`, ODCFG:222;
  cổng không kiểm).
- `mb` = **tổng cược** 8 mức `"1;1000,2;5000,3;10000,4;25000,5;50000,6;100000,7;250000,8;1000000"` (ODCFG:28-37; ODT: ví −250.000 ở `"70"`,
  −1.000.000 ở `"80"`). Một mức phụ, **khoá `0`**, hệ số 1 (ODCFG:38-41) ⇒ `bId` `"10"`…`"80"`, tổng cược = `mb` × 1 (BD:68-70, 76-78). `eb` không
  bắt buộc: vắng thì client giữ `EXTRA_BETS` của Config (`cc-common/…/r011/Director.ts:404-416`).
- **Giá xu = tổng cược / 50** (`TOTAL_BET_CREDIT` 50, ODCFG:42; `OD:r001/Bet9932.ts:25`; ODIMG 4): 20 · 100 · 200 · 500 · 1.000 · 2.000 · 5.000 ·
  20.000. Thắng = xu × giá xu. 🔴 Khác Na Tra: ở Na Tra `mb` mang giá xu và mức phụ đánh khoá từ 1.

### 18.2 Ký hiệu, cuộn, bảng trả

- 5×3, **243 cách**, từ cột 1 liên tiếp sang phải, mỗi ký hiệu trả tổ hợp lớn nhất (ODIMG 4). `mx` 15 ô **theo cột** như Na Tra: ODT phiên 0
  `"4;900000.00;3;6;30"` = (2 × 1 × 3) cách × 30 xu × 5.000.
- Bảng trả, xu cho 3/4/5 (ODIMG 5; hình `cc30-ongdo-9932/data/UI/StaticSymbols/<mã>.png`): `2` ấn rồng 50/100/150 · `3` nghiên bút 40/80/120 ·
  `4` lì xì 30/60/90 · `5` quạt 20/40/60 · `6` mai, `7` cúc 15/30/45 · `8` (A), `9` (K) 10/20/30 · `B` (Q), `C` (J) 8/16/24. Mọi dòng `pl` của
  ODT khớp bảng này. `PAY_TABLE` ở ODCFG:74-85 là bản chép của Na Tra (mã 22…66), không khớp ảnh luật.
- Wild `K` chỉ ở cột 2–4, thay mọi ký hiệu trừ Scatter (ODIMG 5; dải cuộn ODCFG:183-184). ⚠️ ODT phiên 2 khung 7 có `K` ở cột 1 (`mx[2]`) và
  server cũ tính là Wild (`"4;600000.00;3;1;30"`): bản ghi chơi thử là kịch bản dàn sẵn — luật in và dải cuộn thắng.
- Scatter `A` (Ông Đồ) không trả theo cách. Dải cuộn thường chỉ có `A` ở **cột 1, 3, 5**; dải miễn phí có `A` ở cả 5 cột (ODCFG:183-184).

### 18.3 Dải thưởng — `bro`, `abro`, `nxbro`

- Dải 7 ô. Client dựng 9 nút (`TOTAL_BORUL_ROLL` 9, ODCFG:190; ODMT:107-125), ô `i` ở nút `i + 1`; **thấy 5 ô giữa** (`dải[1..5]`, trên cột 1–5),
  ô 0 và ô 6 nằm ngoài khung (ODDS:115, ODMT:186, `OD:r002/JackpotWin9932.ts:63` đều lấy `slice(1, len − 1)`).
- Mã ô (ODMS:18-28): chữ `T` Cung · `U` Hỷ · `V` Phát · `X` Tài · `Y` Tấn · `Z` Lộc, liền sau là **số xu** (`"X200"`); ô vàng `F` Phúc · `G` An ·
  `H` Khang, không số. Dải = 7 ô cách `;` (ODDS:60-76).
- 🔴 **Số xu chỉ được là 100, 200, 300, 400, 500, 1000**: màu ô tra theo số (100–200 xanh lá, 300–400 xanh lam, 500 và 1000 tím; ODMS:33-41,
  317-319); số khác ⇒ không có màu, `changeToSymbol` bỏ cả khung ô (ODMS:175-188). Tiền hiện trên ô = xu × tổng cược / 50 (ODMS:330-335).
- **Trôi một ô mỗi lượt**, thường và miễn phí: dải mới = dải cũ bỏ ô 0, dồn trái, thêm một ô mới ở vị trí 6. Client cuộn đúng một ô rồi ghi
  đè cả dải theo khung (ODMT:135-188, 205-211) ⇒ ô nào khác "dồn một ô" sẽ **đổi hình ngay trước mắt** lúc dải dừng. ODT: mọi khung miễn phí
  `bro` = `bro` trước dồn một ô + ô mới. `pbro` = dải trước lượt; client không đọc `pbro`, cũng không đọc `ma` (grep `cc-common` và bundle: 0 chỗ).
- Lượt thường **khoá ô trên cột 2 và 4** (ODDS:117; ODMT:225-240; ODIMG 2 "Khoá"); lượt miễn phí mở cả 5 (ODIMG 2 "Mở khoá").
- **Mỗi mức cược một dải** của người chơi: `abro` = `"10:<dải>,20:<dải>,…,80:<dải>"`, khoá = `bId`, client lấy ký tự đầu (ODDS:91-109). Đổi
  mức cược ⇒ client hiện dải của mức đó (ODMT:390-438). Mức chưa chơi: `"X100;T100;T100;U100;U100;U100;U300"` (ODT `abro` mức 10–60 ở mọi
  khung; mặc định của client ODDS:82).
- Client đọc dải nào (ODDS:43-58): lượt thường không vào miễn phí ⇒ dải của mức hiện tại **trong `abro`**; khung có `fg` (vào miễn phí) hoặc
  `s` 2 ⇒ `bro`. ⇒ 🔴 khung lượt thường **phải có `abro`** (thiếu ⇒ dải còn là chuỗi, `isNearWinJackpot` hỏng).
- `nxbro`: ở khung vào miễn phí = **dải miễn phí** (client lật sang, `OD:r001/FreeGameDirector9932.ts:44-65`); ở khung miễn phí cuối = **dải thường
  sau vòng** (client lật về, `OD:r001/FreeGameWriter9932.ts:221-249`). ODT: cả hai là dải mới.

### 18.4 Scatter ăn ô

- Scatter ở cột c (lượt thường: c ∈ {1, 3, 5}) ăn ô thấy được trên cột đó (`bro[c]`):
  - **ô chữ** ⇒ xu × giá xu vào `wa` (ODT phiên 1: Scatter cột 5 dưới `Z100` ⇒ 100 × 20.000 = 2.000.000); chữ sáng lên ở cuộn chữ
    (`OD:r001/JackpotAnimation9932.ts:69-79`);
  - **ô vàng** ⇒ **10 lượt miễn phí** ở lượt thường (ODT phiên 2 khung 0: Scatter cột 3 dưới `G` ⇒ `fg` 10), **+2** trong vòng miễn phí (ODIMG 2).
- `ma` = tiền ô theo cột, 5 số 2 chữ số lẻ (`"0.00;0.00;0.00;0.00;2000000.00"`); chỉ có khi tổng > 0 (ODT).
- Hiệu ứng ô tính **theo cột** (`OD:r005/SlotTablePayline9932.ts:110-123`). Nhiều ô vàng trúng cùng lượt: client vẽ từng ô ("10" mỗi ô ở màn vào,
  `OD:r002/IntroFreeGame9932.ts:21-22, 71-97, 120`; "+2" mỗi ô, `OD:r000/FreeWinParticleController9932.ts:106-110`); số lượt thật do `fg`, `fRe` quyết.

### 18.5 Vòng miễn phí

- Khung vào (`s` 1, `isF "F"`): `fg` = số lượt, `nxbro` = dải miễn phí, `bro` = dải thường sau khi trôi; `wa`/`wat` nếu có thắng.
- Mỗi `fg` (`s` 2, `v` + 1): `bro`, `pbro`, `abro`, `fRe` (còn lại sau lượt), `fta` (tổng), `fa` (cộng dồn thắng miễn phí, **không gồm hũ**), `wa`
  (lượt này, không gồm hũ), `wat` (cả phiên, **gồm hũ**), `pl`, `ma`, `jp`. ODT phiên 2: `fRe` 9…1; khung cuối không có `fRe`, `isF "T"`,
  `wt "SUPER"`, `bwc "10,20,30"`, `nxbro`.
- `fRe` lớn hơn số lượt client đang đếm ⇒ hiệu ứng thêm lượt (`OD:r001/FreeGameWriter9932.ts:146-157`); hết lượt ⇒ bảng tổng `wat`, `fta` rồi
  lật dải về `nxbro` (221-249).

### 18.6 Hũ — gom chữ trong MỘT lượt

- Hai tầng mỗi mức: GRAND "Hũ Tài", MAJOR "Hũ Lộc" (`JP_NAMES`, ODCFG:26; ODIMG 3) ⇒ **16 hũ** `"9932_<1..8>_GRAND|MAJOR"`.
- **GRAND**: Scatter dưới đủ 4 chữ **Cung, Hỷ, Phát, Tài** (`T U V X`) **trong cùng một lượt**; **MAJOR**: dưới đủ 3 chữ **Tấn, Tài, Lộc** (`Y X Z`)
  (ODIMG 3; ODDS:24-25, 133-138; `OD:r002/JackpotWin9932.ts:62-73`). Gom trong một lượt: viền chữ dựng lại mỗi lần dải dừng
  (`OD:r001/JackpotAnimation9932.ts:93-105`), chữ sáng khi cột dừng có Scatter dưới chữ đó (69-79). ODT phiên 2 khung 9: 4 Scatter dưới
  `U500 V1000 X500 T400` ⇒ `jp ["9932_8_GRAND;2.00002E9"]`.
  - Lượt thường chỉ mở 3 ô ⇒ **GRAND chỉ có trong vòng miễn phí**; MAJOR có cả hai. Một lượt không thể trúng cả hai (cần 6 ô, chỉ có 5).
- Tiền: ô chữ vẫn trả xu (`wa` 48.000.000 = 4 ô), hũ cộng riêng vào `wat` (2.116.940.000 = `fa` 116.920.000 + hũ 2.000.020.000).
- **Mầm**: GRAND = 2.000 × tổng cược, MAJOR = 200 × tổng cược (ODCFG:44-61; ODT `trialJpl`). **Góp**: GRAND 1%, MAJOR 0,5% tổng cược mỗi lượt
  trả tiền (ODT `trialJpl`: mức 7 +2.500 / +1.250 trên 250.000; mức 8 +10.000 / +5.000 trên 1.000.000). Nổ ⇒ về mầm (ODT mức 8 GRAND về
  2.000.000.000). `jp` của ODT là `"2.00002E9"`: client đọc `Number()` ⇒ server gửi số nguyên (§15.9).

### 18.7 Vào game, nối lại, chơi thử, sảnh

- `exD.ed` (`eData`) = **chuỗi `abro` của mọi mức** (`OD:r001/Director9932.ts:36-48`). 🔴 Không thêm đoạn `#bw:…`: ODDS:91-109 cắt theo `,` rồi `:`
  ⇒ đoạn lạ làm hỏng dải mức 8; không có `bw` thì client giữ ngưỡng thắng lớn mặc định (`cc-common/…/r011/Director.ts:342-356`).
- `jp` lúc vào: đối tượng 16 khoá (§3).
- Phiên dở (`<userId>`): **không** phải khung cuối. Kịch bản nối lại (`OD:r001/NormalGameWriter9932.ts:24-125`) đọc các tên dài của MKM
  (`cc-common/…/r011/MsgKeyMapping.ts:47-103`):
  - `nMx` → `normalGameMatrix` (cuộn của lượt trả tiền), `nLn` → `normalGamePaylines` (dòng thắng của nó, nếu có), `fMx` → `freeGameMatrix`
    (cuộn của lượt miễn phí cuối, nếu đã quay);
  - `fRe` → `freeGameRemain` > 0 thì vào vòng miễn phí, kể cả khi chưa quay lượt nào; `s` = 2, cùng `fta`, `fa`, `wat`. Gửi khung `fg` như khung
    vào vòng thì không có `nMx`: client đổi `undefined` thành cuộn và vỡ (e2e bước J bắt được);
  - dải: chưa quay lượt miễn phí nào thì `bro` = dải thường, `nxbro` = dải miễn phí; đã quay thì `bro` = dải miễn phí. Client lật dải sang `nxbro`
    nếu có, không thì `bro` (`OD:r001/FreeGameDirector9932.ts:37-66`);
  - `abro` và khoá **dài** `normalBonusRolls` = dải thường của mọi mức (`OD:r001/Director9932.ts:40-44`; MKM chỉ có `nbro`→`normalBonusRoll`, số ít).
- Chơi thử: `TRIAL_BET "7"`, ví 200 tr, dải `DEFAULT_TRIAL_BONUSROLL`, hũ `DEFAULT_TRIAL_JACKPOT` (ODCFG:44-64, 193); client tự phát 3 phiên ODT rồi
  gửi `ngt`… như Na Tra (§12); về thật thì client trả lại dải thật đã cất (`OD:r000/UIManager9932.ts:88-124`).
- Sảnh: icon Ông Đồ bật sẵn (`deploy/client/available-games.json:41`).

### 18.8 Chưa có nguồn — đề xuất ở THIET-KE §16.2

Trọng số cuộn; tần suất Scatter mỗi cột; phân bố ô mới của dải thường và dải miễn phí (vàng / chữ / số xu); RTP; nhiều ô vàng cùng lượt cộng
hay không; dải thường sau vòng miễn phí; lệnh admin làm gì với dải người chơi đã thấy.
