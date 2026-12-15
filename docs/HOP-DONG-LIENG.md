# Hợp đồng dây — Liêng (gid 5)

Ngày: 2026-10-26 (server 2026-10-27) · Trạng thái: 🟢 HIỆN HÀNH — hợp đồng dây giữa client Liêng (họ màn bàn
`BaseBettingGame`) và server. **Server đã có** (làn `game/lieng`, trên tag `p6-framework-2`): ví bàn, `699`, `204/708/698`, sảnh
`300/315/316` là của khung; ván, `202` của Liêng và mọi khung `700`–`709`/`702` là của `Platform.GameHost/Games/Lieng`
(`THIET-KE-LIENG.md` §4). Những dòng gắn **[Ln]** đã thấy chạy trên client thật (bản build `Client/build/web-mobile`) với máy
chủ giả `e2e/stub/lieng-world.mjs`, cả MessagePack lẫn JSON (`e2e/probes-lieng`, §15).

**Ký hiệu.** [ĐỌC] đọc mã client, dẫn `tệp:dòng` · **[Ln]** đã thấy chạy ở probe Ln · [ĐỊNH NGHĨA] client không đọc giá trị
này hoặc đọc mà không ràng buộc — hợp đồng tự đặt · [CHƯA BIẾT] cần quyết, có đề xuất.

**Viết tắt client** (gốc `Client/assets/`): LMC / LMM / LFS `lieng/_restored_scripts/r000/AloneLieng{MessageCode,MessageManager,
FullScreenGameView}.ts` · BBG `poker/_restored_scripts/r000/AlonePokerFullScreenGameView.ts` (lớp `BaseBettingGame`) · PPV / PMC /
BMC / RP / SP / OP `poker/_restored_scripts/r000/{AlonePokerPlayerView,AlonePokerMessageCode,BaseMessageClass,AlonePokerRaisePopup,
AlonePokerSettingPopup,AlonePokerOptionsPopup}.ts` · BRV / BIS `base-card-game/_restored_scripts/r004/{AloneBookRoomView,
AloneBuyInSlider}.ts` · GPM `lobby/_restored_scripts/r000/GamePlayManager.ts` · TVC / TLV / TIV `base-tableview/_restored_scripts/
r000/{TableViewController,TableListView,TableItemView}.ts` · MBC `base/_restored_scripts/r003/MauBinh_CardLib.ts` · DEF
`base/_restored_scripts/r000/Define.ts` · IMG `base-tableview/data/sprites/luatchoi/lc_lieng.png` (ảnh luật).

**Mục lục.** 0 Liêng khác Tiến Lên · 1 Vận chuyển · 2 Sảnh · 3 Vào / rời phòng · 4 `202` · 5 Ghế, chủ bàn, sẵn sàng, bắt đầu ·
6 `699` mua chip · 7 Ván (`700` · nặn bài · `701` · lệnh · `709` · `702`) · 8 Lá úp · 9 Tiền trên dây · 10 Thời gian · 11 Chat,
báo quây, lỗi · 12 Luật · 13 Lỗi sẵn của client · 14 Đừng nhầm với Go88 · 15 Phép thử và điều còn chưa biết.

---

## 0. Liêng khác Tiến Lên ở đâu

Hợp đồng dùng chung của bàn bài (`[3]`, `[4]`, `200`, `203`, `5`, `102`, `106`, `1`, `100`, `310`) ở `HOP-DONG-TIEN-LEN.md`;
nhưng **màn bàn Liêng xử chúng bằng mã khác** (`BaseBettingGame`, không phải `TienLenFullScreenGameView`) — mục này liệt kê chỗ
khác, các mục sau nói đủ.

| | Tiến Lên | Liêng |
|---|---|---|
| Màn bàn | `TienLenFullScreenGameView` | `AloneLiengFullScreenGameView` ⊂ `BaseBettingGame` (LFS:32) |
| Tiền ở ghế | giữ theo từng ván | **chip mua vào** (`m`) sống qua nhiều ván, tách khỏi ví (`rM`) |
| Danh sách bàn | ô theo mức cược, vào bằng `313` | **dòng từng bàn thật** + dòng "tạo bàn" client tự thêm; vào bằng `315` đặt phòng [L1] |
| Vào bàn | `313` → `ri` → JoinRoom | `315` → popup mua chip → JoinRoom → client **tự gửi `699`** [L1] |
| Sẵn sàng / bắt đầu | `cmd 5`; BẮT ĐẦU của chủ bàn cũng là `5` | `204` mời → `5`; `708` đếm ngược; BẮT ĐẦU là **`698`** [L2] |
| `202` đang chơi | `gS` 3 hoặc 4 | `gS` **4** (LMM:90) |
| Ghế tới lượt | `pS` 3 | `pS` **6** (PPV:155) |
| Kết ván | `252` | `702` — `fP` vừa là nước cuối vừa là dòng kết quả |

## 1. Vận chuyển

- Socket game bài, zone `"Simms"`. Lệnh trong bàn `[5,"Simms",rid,{cmd,…}]` (BMC:26-34) — **không mang gid**. Mã `699`–`710`
  trùng số với Sâm, Poker, Xì Tố (`704` = TỐ ở Liêng, BÁO SÂM ở Sâm — DEF:1297, LMC:22) ⇒ server định tuyến **socket → bàn → game
  → cmd** (`CLAUDE.md` §8); khung đã làm vậy (`ITableGame.RoomCommands`).
- Bàn nằm ở **máy chủ bàn** (slot) như P6: `315` và JoinRoom đi trên socket của slot; client tự đóng socket sảnh, mở
  `/ws/cardgame-s<sid>`, đăng nhập, rồi mới gửi (GPM:44-92, 94-136) [L1].
- Cả hai bộ mã; trả lời cùng loại khung với chiều đến (như mọi khung) [L1–L6 chạy cả hai].

## 2. Sảnh

### 2.1 Lệnh client gửi — `[6,"Simms","channelPlugin",{…}]`

| cmd | Thân | Khi nào | Nguồn |
|---|---|---|---|
| `300` | `{gid:5, aid:1}` | danh sách bàn hiện, rồi định kỳ | như P6 |
| `315` | `{rid}` | bấm **dòng bàn thật** — trên socket của slot `sid` của dòng | TIV:175-187, GPM:44-92 [L1] |
| `316` | `{rid}` | huỷ popup đặt phòng | BRV:141-146 |
| `308` | `{gid, aid:1, b, Mu, pwd:"", iJ:true}` | bấm dòng **"tạo bàn"** (dòng không `roomID`) | TIV:181, GPM:189-203 |
| `307` | `{gid, aid:1}` | nút "chơi ngay" | GPM:175-187 |

### 2.2 `300` — danh sách bàn

- `rs[]`, mỗi dòng `{inc, gid, rid, b, sid, Mu, uC, mM, mMBI, MMBI, hpwd, hg}` (TLV:298-312); `inc == 1` bị bỏ.
- 🔴 Với game mua chip, client **tự thêm** một dòng "tạo bàn" (`roomID ""`, `uC 0`, cùng `b/mM/mMBI/MMBI/Mu/sid`) cho **mỗi mức
  cược** có trong `rs`, rồi sắp theo `b` (TLV:321-353) [L1]. Server **không** gửi dòng tạo bàn.
- Nhãn một dòng: `b`; `"mMBI/MMBI"` (TIV:121) [L1: `"10K/100K"`]; `"uC/Mu"` [L1: `"1/5"`].
- 🔴 `mMBI` / `MMBI` **> 0** ở mọi khung mang chúng: popup mua chip dựng từ đó (§2.3).

### 2.3 Trả lời `315` / `307` / `308` / `313`

- **`315`** `{cmd:315, tfb, rid, b, MMBI, mMBI, sid, hpwd}` (TVC:446-460) ⇒ `showBookRoom(tfb/1000, rid, sid, mMBI, MMBI, b, hpwd)`:
  popup có thanh trượt từ `mMBI` tới `MMBI` bước `b` (BIS `init`), hiện ví (`userInfo.gold`) [L1]; popup tự đóng sau `tfb` giây
  (BRV:100-102); ví < `mMBI` ⇒ toast "Bạn không đủ tiền tham gia bàn chơi!" (BRV:114). VÀO BÀN ⇒ `moneyBuyIn` = lựa chọn, rồi
  JoinRoom (BRV:136-139, 156-161) [L1]. Không có trả lời trong 10 s ⇒ "Có lỗi kết nối hoặc phòng đã bị huỷ" (BRV:84-91).
- **`307` / `308` / `313`** có `ri{rid, sid, gid, MMBI, …}`: game mua chip ⇒ `moneyBuyIn = min(ri.MMBI, ví)` rồi **đặt phòng**
  (`315`) bàn `ri.rid` ở `ri.sid` (TVC:418-433). Không `ri` ⇒ toast `mgs` hoặc "Không tìm thấy phòng thích hợp!" (TVC:437-440).
- **`307` (server, 2026-10-28):** bể của mức **cao nhất** có `mMBI` nằm trong ví, bàn 5 ghế (cỡ đầu tiên — client không gửi `Mu`);
  không mức nào đủ ⇒ `mgs` câu a "Bạn cần tối thiểu X để vào bàn mức cược Y." với mức thấp nhất (`THIET-KE-VI-BAN.md` cuối §13).
- [ĐỊNH NGHĨA] `315` cho bàn đã đầy / đã đóng / không có: `[5,{cmd:1, mgs}]` (toast — TVC:445).
- **Game đóng** (công tắc `game.game_switch`, như host đọc gần nhất; thêm 2026-12-15, gói A của lead gốc): `315` vào bể hoặc vào bàn
  ⇒ `[5,{cmd:1, mgs:"Game đang tạm dừng để bảo trì. Vui lòng quay lại sau."}]` (câu b, `HOP-DONG-TIEN-LEN.md` §12); JoinRoom vào bể hoặc
  của một chỗ đã đặt ⇒ `[3,false,0,0,` câu b `]`. Không mở bàn, không giữ chỗ, không ghi gì. Người đã ngồi giữ như cũ: ván đang chơi
  chơi hết, `315` / JoinRoom của chính bàn mình trả như trước. Chung mọi game bàn của Sunwin (`TableRooms`); đời B cùng chỗ chặn
  (`docs/cong/go88/HOP-DONG-BAN-CHOI.md` §2.10).

## 3. Vào phòng, rời phòng

### 3.1 JoinRoom — `[3,"Simms",rid,pwd]`

- **Bốn phần tử** (GPM:100) [L1]. KHÁC Go88 (`[3,zone,rid,pwd,null,{m}]`): tiền mua chip **không** đi cùng JoinRoom — nó đi bằng
  `699` sau `202` (§4.3).
- Trả lời `[3,true,0,rid,""]` / `[3,false,0,0,"câu"]` như P6.

### 3.2 LeaveRoom — `[4,"Simms",rid]`, và khung `[4,…]` server tự gửi (BBG:321-343 — KHÁC Tiến Lên)

- `ok = true`: chỉ số 2 là **2 hoặc 4** ⇒ hiện câu ở chỉ số 5; khác ⇒ câu ở chỉ số 5, hoặc — khi người chơi không tự bấm rời, không
  vừa gián đoạn, bàn > 1 người — "Bạn bị kick khỏi phòng" / "Bạn bị kick vì không sẵn sàng" (BBG:331-334). Chỉ số 4 = **3** ⇒ chỉ
  đặt cờ `_forcedToLeaveRoom`: client rời khi hết ván (BBG:1307); khác ⇒ rời ngay.
- `ok = false`: câu **"Bạn không thể rời phòng khi đang chơi"** ⇒ client nối lại và vào lại (`forceRefresh`); câu khác ⇒ client
  vẫn rời (BBG:339).
- [SERVER] Ghế đang được chia gửi `[4]` giữa ván ⇒ khung trả `[4,false,0,0,0,"Bạn không thể rời phòng khi đang chơi"]` (như Tiến
  Lên; `ITableRound.MayLeave` của Liêng là `false` khi ghế được chia) ⇒ client nối lại, dựng lại ván bằng `202 re 1`. Không dùng
  `[4,true,0,0,3,""]` ("rời sau ván"): khung chưa có lối đó, và client đang ngồi vốn không gửi `[4]` giữa ván (dòng dưới). Ghế không
  được chia, hoặc bàn đang chờ / đang hiện kết quả ⇒ rời ngay `[4,true,0,0,0,""]`.
- 🔴 Client **không gửi LeaveRoom giữa ván** khi đã ngồi: nút thoát chỉ bật/tắt cờ "rời sau ván" trên máy người chơi, với toast
  "Bạn sẽ rời phòng khi kết thúc ván." / "Bạn sẽ ở lại chơi tiếp." (SP:103-112); hết ván `handlePendingPlayers` mới gửi `[4]`
  (BBG:1309). Server vì thế thường nhận `[4]` ở pha chờ.
- Client tự rời sau **3 ván liền không thao tác** (BBG:1311-1312).

## 4. `202` — ảnh chụp bàn (LMM:88-131)

### 4.1 Ô cấp bàn

| Ô | Nghĩa | Client |
|---|---|---|
| `b` | mức cược = tiền sàn = bước tố | `setGameConfig` (LMM:91) |
| `gS` | **4** = đang chơi ⇒ `VIEWING`; khác ⇒ `WAITING` (LMM:90) | khác Tiến Lên |
| `rmT` | ms còn lại: ở `WAITING` của đếm ngược `708` (`startBetting(rmT/1000, true)`, LMM:130); ở `VIEWING` của **lượt** ghế `pS 6` (BBG:690-705, chặn trên 20 s) | [L6] |
| `aid`, `Mu`, `hpwd` | | `setGameConfig` (LMM:91) |
| `tfeg` | ms của pha kết quả (LMM:93) | [L5: 7.000 ms ⇒ 7,02 s] |
| `mMBI`, `MMBI` | mua chip ít nhất / nhiều nhất (LMM:94) | [L1] |
| `mb` | mức cược cao nhất của ván (chỉ `VIEWING`, LMM:118-119) | [L6] |
| `pots` | `[{id, m}]` các nồi đã gom (chỉ `VIEWING`; `setPots`, BBG:1392-1453) | |
| `re` | `1` = người nhận **có ghế trong ván đang chơi**: dựng lại ván (`reconnectLastGame`, LMM:119) | [L6] |

### 4.2 Dòng `ps[i]` — `{uid, C, pi, a, id, rM, m, pS, sit, dn, r, pid, cb, As, cs?, fc?}` (LMM:95-127; PPV:140-156)

| Ô | Nghĩa |
|---|---|
| `uid`, `dn`, `a`, `id`, `sit`, `pid` | như P6; `pid` 0 |
| `C`, `r` | chủ bàn; sẵn sàng |
| `m` | **chip trên bàn**; trong ván: chip còn lại (đã trừ `cb`) |
| `cb` | tổng cược của ghế trong ván đang chơi, gồm tiền sàn (`VIEWING`, LMM:114) |
| `pS` | 0 chưa gì · 1 Úp · 2 Theo · 3 Xem · 4 Tố · 5 Tất tay (PMC:30-37) · **6 = đang tới lượt** (đồng hồ bật khi `pS > 5`, PPV:155) [L6] |
| `pi` | ghế **được chia** ván đang chơi; ở `VIEWING` ghế không `pi` là "chờ ván sau" (LMM:113) |
| `rM`, `As` | ví chính + chip trên bàn (§9.2) — client **gắn `rM` vào `As`** (LMM:112) rồi đọc `As.rM` (PPV:153): 🔴 `As` phải là **object**, thiếu `As` là mất `rM` (§9.2) |
| `cs` | 3 mã bài — **chỉ ở dòng của chính người nhận**, chỉ khi `re 1` (LMM:119-121) [L6] |
| `fc` | các lá ghế đó đã lật cho cả bàn (LMM:122-127) [L6] |

### 4.3 Sau `202` client tự làm gì

- Dòng của mình có `m == 0`, `cb == 0` và không `re` ⇒ **tự gửi `699 {m: moneyBuyIn}`** (LMM:115) [L1]; người xem vào giữa ván
  (`VIEWING`, không `re`) cũng mua (LMM:121). Dòng của mình có chip ⇒ không gửi [L1, đối chứng]. Có `re` ⇒ không gửi [L6].
- `WAITING` ⇒ đếm ngược bàn `rmT` (LMM:130). `VIEWING` ⇒ cược từng ghế, `mb`, `pots`; `re` ⇒ bài mình, lượt mình nếu `pS 6` [L6].
- [SERVER] `202` server gửi: dòng `{uid, sit, dn, m, C, a, r, pid 0, As {}, rM, pS, cb, pi, fc?, cs?}` (không gửi `id`: client không
  dùng — PPV:140-156); `mMBI`/`MMBI` mọi `202`; khi đang chơi thêm `mb` và `pots []` (nồi chỉ gom ở `702`). Người **chỉ xem** vào
  giữa ván (ngồi xuống / nối lại lúc ván chạy) nhận `gS 4` không `re` với **số thật** của từng ghế — `cb`, `m`, `pS` (6 cho ghế
  tới lượt), `fc` các lá ghế đó đã lật — và `rmT` thanh của ghế tới lượt (từ 2026-11-02; `LiengFrames.WatchSnapshot`); không dòng
  nào có `cs`. Trước đó mỗi ghế được vẽ "như lúc chia" tới khi `701` cập nhật. Người nối lại ván của mình nhận `re 1` với số thật
  của từng ghế (`THIET-KE-LIENG.md` §4). **Vá client #22** (PPV:226) sửa lỗi §13 mục 1: thanh 1 s của ảnh chụp không còn tắt thanh thật.
- 🔴 **`202 gS 4` KHÔNG `re` tới một ghế ĐÃ CÓ CHIP ⇒ client tự gửi `699 {m}`, `m` = số của lần mua trước** (LMM:121 →
  `buyIn()` → `sendBuyIn`, BBG:460-467, BMC:36-41) [L7] — một lần mua không ai bấm. Vì vậy: ghế ngồi mà **không được chia**
  được báo ván mới bằng **`700` với `cs []`** (client chỉ ngồi xem, không mua gì [L7]), **không** bằng `202` như người xem của
  Tiến Lên (khung: `Narration.Undealt`); và `699` giữa ván từ ghế đã có chip được **bỏ qua im lặng**: server trả `699 {uid, m}`
  với chip hiện tại, không chuyển tiền (lead chốt, `THIET-KE-VI-BAN.md` §11 Q-C; `THIET-KE-LIENG.md` §7 Q7).

## 5. `200` / `203` / `5` / `204` / `708` / `698` — ghế, chủ bàn, sẵn sàng, bắt đầu

- **`200`** `t 1`: `p{C, a, g, m, sit, dn, uid, r, pid, As, id, rM}` (một dòng như `202`); `t 2`: `p{uid}` (LMM:132-149). Người vào
  giữa ván thành "chờ" tới ván sau (LMM:134-148).
- **`203`** `{uid}`: chủ bàn mới (BBG:1763-1781) — là mình ⇒ ẩn SẴN SÀNG, có BẮT ĐẦU khi có người khác sẵn sàng.
- **`204`** `{}`: mời sẵn sàng. Ghế đã ngồi: **chủ bàn tự gửi `5`**; bật "tự động sẵn sàng" ⇒ tự gửi `5`; không ⇒ hiện SẴN SÀNG
  (LMM:174-179) [L2]; kèm `handlePendingPlayers(true)` (đếm ván không thao tác).
  🔴 `handlePendingPlayers` thấy chip của mình < `betRatio × b` thì gọi `withdrawMoney` (BBG:1384); `withdrawMoneyJoinRoom` còn bật từ
  lần mua sau `202` (BBG:462-466, tắt ở `nextTurn`) ⇒ **gửi lại `699` cùng số tiền**. Vì vậy ghế **chưa có chip** chỉ được mời **sau**
  `699` của nó (khung: `InviteOwed`, `InviteOnceBought`; áp cho Liêng, Poker, Xì Tố). Trước khi sửa, sống 2026-10-31: chọn 1.000 ⇒ ngồi
  2.000, ví trừ hai lần; chọn quá nửa `MMBI` ⇒ toast "Chip trên bàn không được vượt quá …" ở mỗi lần vào bàn. Ghế **thua hết chip** vẫn
  được mời lúc hết pha kết quả: đó là thứ mở popup "Buy In" của nó.
- **`5`** C→S `{cmd:5}` (BMC:43-45) [L2]. S→C `{cmd:5, uid}` ⇒ bật biểu tượng, ẩn SẴN SÀNG của ghế đó; chủ bàn có BẮT ĐẦU khi
  ≥ 1 người khác sẵn sàng (BBG:1718-1762) [L2].
- **`708`** `{T}` ms ⇒ đếm ngược bàn `T/1000` s; chủ bàn thấy BẮT ĐẦU; bàn ≤ 1 người ⇒ không đếm (BBG:677-689) [L2].
- **`698`** C→S `{cmd:698}`: chủ bàn bấm BẮT ĐẦU (BBG:1943-1959; `_autoReady` bật cho mọi game trừ Phỏm, BBG:272) [L2]. Có người
  chưa sẵn sàng ⇒ client hỏi "Có người chưa sẵn sàng. Bạn có muốn chơi trước không?" rồi vẫn gửi `698`.
- Hết đếm ngược `708` mà chủ bàn chưa bấm (lead chốt 2026-10-26, StartPolicy #2 của gói khung, dùng chung Mậu Binh): **đủ người ⇒
  server tự chia** (`700`); **không đủ ⇒ huỷ lượt bắt đầu**, gửi `202` chờ (`gS` khác 4 ⇒ client về `WAITING`, LMM:90, 130).

## 6. `699` — mua chip / nạp thêm

- **C→S** `{cmd:699, m}` — `m` là lựa chọn trên thanh trượt `[mMBI … MMBI]` bước `b` (BMC:36-41; BRV:163-170) [L1, L5]. Ba đường:
  tự gửi sau `202` khi vào bàn (§4.3); popup "Buy In" tự mở khi hết ván mà chip < `b` (BBG:1384 → `withdrawMoney` →
  `showIngame`, tự đóng sau `tfeg` s) [L5]; nút "Rút tiền" — thật ra là **nạp thêm** (BBG:2011-2016).
- **S→C** `{cmd:699, uid, m}` — `m` = **chip của ghế sau lần mua** (số tuyệt đối: `_money = m`, BBG:742-747) [L1, L5]; gửi cả bàn.
- 🔴 **Không có lệnh rút chip về ví.** Chip về ví khi rời bàn — server tự làm (`THIET-KE-LIENG.md` §5).
- [ĐỊNH NGHĨA, lead chốt 2026-10-26 — `THIET-KE-LIENG.md` §5, §7 Q3] `m` của C→S là số chip **mua thêm** (cộng vào). Chip sau lần
  mua vượt `MMBI` ⇒ **từ chối cả lệnh** bằng `[5,{cmd:1, mgs}]`, không cắt ngầm số tiền đã chọn; chip của ghế giữ nguyên.
- Popup chặn "không đủ tiền" bằng `userInfo.gold` (BRV:114, 121): `310`/`100` đặt nó = ví (LMM:73-83); `702` đặt nó = `rM` (§9.2).

## 7. Ván

### 7.1 `700` — chia bài

- `{cmd:700, cs:[3 mã của người nhận, theo thứ tự hiện], lpi:[uid các ghế được chia]}` (LMM:150-152; BBG:982-1064) [L3]. Ghế không
  được chia nhận `cs []`. Client đang `PLAYING` mà nhận `700` ⇒ tự nối lại (LMM:151). Bàn chưa có ai (`players` rỗng) ⇒ mọi khung
  ván bị bỏ (LMM:150).
- 🔴 Client **tự trừ tiền sàn** = `b` khỏi chip mọi ghế trong `lpi` (`betForBegin`, LFS:79-84) và đặt mức bàn = `b` (BBG:1017) [L3]
  ⇒ `m` server gửi trước `700` là chip **trước** tiền sàn.
- Lá ghế khác: 3 lá úp [L3].

### 7.2 Nặn bài

- Hết hoạt cảnh chia (**đo 1,37 s** [L3]) ⇒ toast "Bắt đầu nặn bài." + đếm ngược bàn **8 s** (LFS:430-456) [L3]. LẬT TẤT lật bài của
  mình **trên trang mình**, không gửi gì [L3].
- Server mở vòng cược bằng `701` không `fP` (§7.3) sau ≈ hoạt cảnh + 8 s (`THIET-KE-LIENG.md` §4).

### 7.3 `701` — đổi lượt

- **Không `fP`**: `{cmd:701, tP:{uid}}` ⇒ client lật bài mình (`latBaiLieng`) và trao lượt cho `tP` (LMM:164) [L4].
- **Có `fP`**: `{cmd:701, fP:{uid, pS, cb, m}, tP:{uid}, mb, pots?}` ⇒ `setBetStateForPlayer(uid, pS, cb, m)` với `cb` = **tổng
  cược** (tuyệt đối), `m` = chip còn lại (tuyệt đối); `mb` ⇒ mức bàn; lượt cho `tP` (LMM:153-163) [L4]. `pS 2` mà `cb` không
  đổi ⇒ client hiện "Xem" (BBG:646).
- 🔴 Server **không dội lại** `704/705/706/710`: mọi cập nhật đi bằng `701` / `702`.
- Đồng hồ lượt **20 s** cứng ở client (BBG:889) [L4].

### 7.4 Lệnh của ghế tới lượt

| cmd | Thân | Nút | Client cho bấm khi | |
|---|---|---|---|---|
| `710` | `{cmd}` | XEM | cược mình = mức bàn (BBG:916) | [L4] |
| `705` | `{cmd}` | THEO — nhãn = mức bàn − cược mình; "tất tay" khi không đủ | cược mình < mức bàn (BBG:926) | [L4] |
| `704` | `{cmd, b}` | TỐ | `b` = phần **THÊM trên mức theo**; giá trị `bước b … trần`, trần = min(chip mình sau khi theo, chip-sau-khi-theo lớn nhất của các ghế khác còn lại) (RP:151-163, 82-105) | [L4] |
| `706` | `{cmd}` | ÚP | luôn có | [L4] |

- TỐ bị ẩn khi: không đủ để theo (BBG:915); `_realMoney == 0` hoặc chip 0 (BBG:917) [L6]; không ai còn trả lời được (BBG:924) [L4].
- "Theo tất" / "Xem–Úp" tự động: client tự gửi `705` / `710` / `706` ngay khi tới lượt (BBG:891-896) ⇒ lệnh có thể tới sát ngay sau
  `701`; server xét như mọi lệnh.
- Luật xét lệnh: `Games.Lieng.Round` (`THIET-KE-LIENG.md` §3) — khoảng tố của server **trùng** trần client [L4].

### 7.5 `709` — lật bài cho cả bàn xem

- **C→S** `{cmd:709, cs:[1 mã]}`: popup chọn trong 3 lá, mỗi lần một lá, **tối đa 2 lá** cả ván (LFS:702-765) [L3].
- **S→C** `{cmd:709, uid, cs}` ⇒ lá úp đầu tiên của ghế đó lật thành `cs` (LFS:548-569) [L3]; gửi cả bàn, kể cả người lật.

### 7.6 `702` — kết ván (LMM:165-173; BBG:1065-1193) [L5]

- `{cmd:702, fP?, ps[], pots[]}`.
- `fP`: **nước cuối VÀ dòng kết quả** của ghế đó — `{uid, pS, cb, m, mX, rM, rh, cs}`. Không `fP` khi ván xong mà không ai hành
  động (client bỏ qua dòng rỗng, BBG:1104).
- 🔴 Ghế của `fP` **không lặp** trong `ps` (client xử `ps + [fP]`, LMM:173).
- Một dòng: `m` = chip sau quyết toán; `rM` = ví chính + chip sau quyết toán (người nhận: `userInfo.gold = rM`); `mX` = lãi/lỗ của ván — `mX > 0` ⇒
  hoạt cảnh thắng [L5]; `rh` 0–12 ⇒ nhãn `rankToText` (LFS:134-138: "n Điểm", "Bộ Đội", "Liêng", "Sáp") [L5]; `cs` ⇒ lật bài
  ghế đó [L5]. Thiếu `rh` ⇒ không nhãn; thiếu `cs` ⇒ không lật — không lỗi (BBG:1124, 1183).
- `pots[{id, m, uid}]` ⇒ chip nồi bay về `uid` (BBG:1454-1717; LFS:140-198) [L5].
- Pha kết quả: xoá bài ở `tfeg − 1` s, `handlePendingPlayers` ở `tfeg` ⇒ `WAITING` [L5: 7,02 s]; chip < `b` ⇒ popup nạp thêm [L5].

## 8. Lá úp — ai thấy gì

| Khung | Mang bài của | Ai nhận |
|---|---|---|
| `700.cs` | người nhận | chỉ người nhận (mỗi ghế một khung) |
| `202.ps[mình].cs` (`re 1`) | người nhận | chỉ người nhận |
| `709.cs`, `202.ps[].fc` | ghế đã lật | cả bàn — đã công khai |
| `702.*.cs` | **ghế còn lại lúc so bài** | cả bàn |

[ĐỊNH NGHĨA] Server **không** gửi `cs` / `rh` của ghế đã úp, và không gửi của ghế còn lại một mình (ván không so bài): bài đó
không bao giờ thành công khai (`Games.Lieng.RoundOutcome.Shown`, có đột biến). Client chạy đúng khi thiếu hai ô đó (§7.6).

## 9. Tiền trên dây

### 9.1 Các số

| Ô | Nghĩa | Ở đâu |
|---|---|---|
| `m` | chip trên bàn của ghế (tuyệt đối) | `202`, `200`, `699`, `701.fP`, `702` |
| `cb` | tổng cược ván này của ghế, gồm tiền sàn | `202`, `701.fP`, `702.fP` |
| `mb` | mức cược cao nhất của ván | `202`, `701` |
| `mX` | lãi (+) / lỗ (−) của ván | `702` |
| `pots[].m` | tiền một nồi; `uid` người lấy | `202`, `701?`, `702` |
| `rM` | ví chính + chip trên bàn (§9.2) | `202` / `200` (qua `As`), `702` |
| `mMBI`, `MMBI` | mua chip ít / nhiều nhất | `202`, `300`, `315`, `ri` |

Mọi số là số nguyên ≤ 2^53 − 1 (`CLAUDE.md` rule 13). Client **không tính** tiền: mọi con số đọc từ server — trừ tiền sàn lúc chia
(§7.1).

### 9.2 `rM` là gì — lead chốt 2026-10-26: **ví chính + chip trên bàn** (phương án b dưới đây)

- Client đọc `rM` ở PPV:153 (`202`/`200` qua `As`) và BBG:1120-1121 (`702`; người nhận: `userInfo.gold = rM`). Client **dùng** nó:
  BBG:917 ẩn TỐ khi `rM == 0` [L6]; qua `userInfo.gold` — popup nạp thêm hiện ví và chặn "không đủ tiền" (BRV:103, 121).
- (a) `rM` = **ví chính**: đúng cho popup; nhưng ai mang **hết** ví lên bàn (ví 0) **mất nút TỐ** dù còn chip [L6].
- (b) `rM` = **ví + chip trên bàn**: TỐ luôn đúng; popup nạp thêm hiện dư tới `310` kế tiếp (server từ chối mua quá ví).
- Chốt **(b)** — nút TỐ là luật chơi, popup chỉ là hiển thị (`THIET-KE-LIENG.md` §7 Q1). `rM` gửi ở `202`/`200` (trong `As`) và
  `702`, đọc trong giao dịch (quy tắc 12).

## 10. Thời gian

| Mốc | Giá trị | Ai giữ | |
|---|---|---|---|
| Lượt | 20 s, cứng | client (BBG:889) | [L4] |
| Hoạt cảnh chia | ~1,4 s | client | [L3: 1,37 s] |
| Nặn bài | 8 s sau hoạt cảnh | client (LFS:434); server mở cược bằng `701` | [L3] |
| Pha kết quả | `tfeg` = **7.000 ms** (lead chốt) | server báo, client chờ | [L5] |
| Đếm ngược tới ván | `708.T` = **15.000 ms** (lead chốt) | server | [L2] |
| Popup đặt phòng | `315.tfb` = **15.000 ms** (lead chốt) | server báo, client đóng | |
| Popup nạp thêm | `tfeg` s | client | [L5] |

## 11. Chat, báo quây, lỗi

- `102` C→S `{mgs}`, S→C `{uid, mgs}` (LMM:73); câu chat sẵn (LFS:67).
- `106` "Báo quây": client tự dựng câu xác nhận "Báo quây sẽ tạm không thu tiền. Bạn sẽ được tặng tối thiểu là 1×b … 10×b nếu
  thông tin chính xác." (OP:52-58); trả lời `{cmd:106, mgs}` ⇒ popup (LMM:180-186). Cùng chính sách với Tiến Lên (chỉ ghi nhận).
- `1` `{mgs}` ⇒ toast (LMM:180). `7` `{t:3, message}` ⇒ toast; ngoài ván ⇒ rời bàn; trong ván ⇒ rời sau ván (LMM:84-87).
- [ĐỊNH NGHĨA — **chủ dự án đã duyệt cả 8 câu, 2026-10-28**] Lời từ chối lệnh trong ván (`[5,{cmd:1, mgs}]`, chỉ người gửi; `LiengWords`). Nút của
  client chỉ cho bấm điều luật nhận (§7.4), nên các câu này chỉ tới trang gửi muộn (sau khi máy đã đánh hộ) hoặc không phải client:

  | Khi | Câu |
  |---|---|
  | cược khi chưa tới lượt | "Chưa tới lượt của bạn." (như Tiến Lên) |
  | cược lúc nặn bài | "Đang nặn bài, chưa tới lúc cược." |
  | xem khi còn thiếu mức bàn | "Bạn phải Theo hoặc Úp." |
  | tố ngoài khoảng / không được tố / `b` không phải số nguyên dương | "Mức tố không hợp lệ." |
  | lật lá không giữ, đã lật, `cs` hỏng | "Không lật được lá bài này." |
  | lật lá thứ ba | "Bạn chỉ được lật tối đa 2 lá." |
  | lệnh của ghế đã úp | "Bạn đã úp bài." |
  | lệnh khác | "Lệnh không hợp lệ." |

## 12. Luật

Luật đã chốt ở `THIET-KE-LIENG.md` §3. Client chỉ tự chấm **nhãn bài của chính mình** khi lật (LFS:501, 571-608) — server chấm cùng
nhãn trên **cả 22.100 bộ ba lá, 0 lệch** (`tools/lieng-diff`, `Games.Lieng.Tests.ClientLabelsTests`). Client không so hai bài nào:
ai thắng là server quyết. Ảnh luật (IMG) lấy J♥ Q♦ K♥ làm ví dụ "Ảnh", nhưng client chấm J-Q-K là **Liêng** — chủ dự án chốt
theo client (L1).

## 13. Lỗi sẵn của client — ghi lại, không sửa

1. Sau `202 re 1`, đồng hồ của ghế tới lượt **tắt sau ~1 s**: `addInfo` chạy một đồng hồ `max(1, _countDownTime)` = 1 s (PPV:155)
   mà tween của nó không bị huỷ khi đồng hồ `rmT` thật bắt đầu (PPV:226-228). Lượt và các nút vẫn còn [L6]. **Đã sửa: vá client #22**
   (2026-11-02, `stopAllByTarget(spr_avatar)` trước khi hẹn giờ tắt thanh mới) — chung cho Liêng, Poker, Xì Tố.
2. `rM == 0` ẩn TỐ dù ghế còn chip (BBG:917) [L6] — xem §9.2.
3. Popup đặt phòng: `okLabel` không gắn trong prefab (BRV:105) — chữ nút là của prefab [L1].
4. `checkLieng` sắp xếp chính mảng nó nhận (LFS:585) — vô hại ở đây (mảng tạm, LFS:496-500).

## 14. Đừng nhầm với Go88 (`_ke-thua/tai-lieu-cu/GO88-LIENG-HOP-DONG.md`)

| | Go88 | Client này |
|---|---|---|
| JoinRoom | 6 ô, mang `{m}` | **4 ô**; tiền mua bằng `699` sau `202` [L1] |
| Ace trong Liêng | A = 1 ⇒ chỉ A-2-3 | A = 14, 2 = 15 (MBC:50-51) ⇒ Q-K-A **và** A-2-3 là Liêng — không cần vá client |
| Nhãn hạng 10 | "Ảnh" | "Bộ Đội" (LFS:136) |
| `709` S→C | một lá mới mỗi khung, vẽ vào ô 1 trước | lá úp đầu tiên của ghế lật thành `cs` (LFS:561-568) |
| `701` | `fP` + `tP` | thêm: **không `fP`** = hết nặn bài |
| `708` | READY_DEAL_CARD | `START_BETTING` (LMC:20): đếm ngược tới ván |
| `202` đang chơi | `gS` 4 | `gS` 4; ghế tới lượt `pS 6` (PPV:155) |

## 15. Phép thử và điều còn chưa biết

**Probe** (`node e2e/probes-lieng/run.mjs [L1…L6] [--codec msgpack|json|both]`; cần `npm ci` trong `e2e/`; client build ở
`C:/SourceCode/Client/build/web-mobile` hoặc `CLIENT_BUILD`). Tự kiểm: `--mutation no-auto-buy-in` (L1 phải CHANGED),
`--mutation raise-uncapped` (L4 phải CHANGED).

| Probe | Điều được ghi lại | Hành vi |
|---|---|---|
| L1 | dòng bàn + dòng "tạo bàn" client tự thêm; `315` trên socket slot; popup `mMBI…MMBI` bước `b`; JoinRoom 4 ô; `699 {m}` tự gửi; `699` trả lời là chip | 12 |
| L2 | `204` ⇒ chủ bàn tự `5`, khách có SẴN SÀNG; `5` echo; `708` đếm ngược; BẮT ĐẦU = `698` | 11 |
| L3 | `700` bài + 3 lá úp người khác; client tự trừ tiền sàn; nặn 8 s; LẬT TẤT không gửi; `709 {cs:[1 lá]}`, tối đa 2; `709` người khác | 12 |
| L4 | `701` không `fP` mở cược; nút theo tình huống; trần tố; `704.b` = phần thêm; `705`/`710`/`706` | 11 |
| L5 | `702`: chip, `rM`, nhãn `rh`, bài, hoạt cảnh thắng, nồi; `tfeg`; popup nạp thêm + `699` | 11 |
| L6 | rớt mạng ⇒ tự nối lại, `lr` ⇒ JoinRoom; `202 re 1` dựng bài, lượt (`pS 6`, `rmT`), `fc`; `rM 0` ẩn TỐ | 9 |
| L7 | ghế có chip không được chia: `700 cs []` ⇒ ngồi xem, không mua; `202 gS 4` không `re` ⇒ **tự gửi `699`** bằng số mua trước | 5 |

**Đã chốt** (lead 2026-10-26, `THIET-KE-LIENG.md` §7): hết `708` — đủ người tự chia, không đủ huỷ và `202` chờ (§5); `rM` = ví +
chip (§9.2); nạp vượt `MMBI` ⇒ từ chối (§6); `tfeg` 7 s, `tfb` 15 s, `708.T` 15 s (§10); lệnh trùng / sai lượt do khung xếp thứ tự
và từ chối (luật giả định lệnh tới đúng thứ tự); `701` không mang `pots` giữa ván.

**Còn lại:** probe L1–L7 chạy lại với **server thật** thay stub (`THIET-KE-LIENG.md` §6 V5) — chủ dự án chốt 2026-10-28: sau khi
lead gộp, trên VPS bằng `e2e/run.sh`, tuần tự, báo lead trước. Câu chữ từ chối §11: đã duyệt.
