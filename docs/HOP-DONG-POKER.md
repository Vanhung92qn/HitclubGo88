# Hợp đồng dây — Poker Texas Hold'em (gid 6)

Ngày: 2026-10-28 · Trạng thái: 🟢 HIỆN HÀNH — hợp đồng dây giữa màn bàn Poker của client (họ `BaseBettingGame`) và server.
**Chủ dự án duyệt theo đề xuất 2026-10-28** (làn `game/poker`); server: lớp cắm khung xong trên nhánh (B5, 2026-10-29: `Platform.Protocol/Poker`,
`Platform.GameHost/Games/Poker`, V110), chưa gộp `main`. Thiết kế + plan: `THIET-KE-POKER.md`. Khung dùng chung
(sảnh, đặt phòng, ví bàn `699`, `204/5/698`, `200/203`, chat) giống hệt Liêng — chỉ ghi chỗ khác; phần chung đọc ở
`HOP-DONG-LIENG.md` (§1–§3, §5, §6, §11) và `THIET-KE-VI-BAN.md`.

**Ký hiệu.** [ĐỌC] đọc mã client, dẫn `tệp:dòng` · [ĐỊNH NGHĨA] client không ràng buộc — hợp đồng tự đặt · [CHƯA BIẾT] cần quyết
hoặc probe đo, có đề xuất · **[Pn]** sẽ kiểm bằng probe Pn (§15).

**Viết tắt client** (gốc `Client/assets/`): PMC / PMM / BMC / PPV / RP / ACL `poker/_restored_scripts/r000/{AlonePokerMessageCode,
AlonePokerMessageManager,BaseMessageClass,AlonePokerPlayerView,AlonePokerRaisePopup,AloneCardLib}.ts` · BBG `poker/…/r000/
AlonePokerFullScreenGameView.ts` lớp `BaseBettingGame` (dòng 79–2062) · PFS cùng tệp, lớp `AlonePokerFullScreenGameView`
(dòng 2065–2503) · MBC `base/_restored_scripts/r003/MauBinh_CardLib.ts` · CFG `base-card-game/_restored_scripts/r001/AloneConfig.ts`
· GI `base/_restored_scripts/r000/GameInfo.ts` · DEF `base/_restored_scripts/r000/Define.ts`.

**Mục lục.** 0 Poker khác Liêng · 1 Vận chuyển · 2 Sảnh, vào/rời · 3 Lá bài · 4 `202` · 5 Ghế, sẵn sàng, bắt đầu · 6 `699` ·
7 Ván (`750` · `751` · `753` · lệnh · `752`) · 8 Lá úp · 9 Tiền trên dây · 10 Thời gian · 11 Chat, lỗi · 12 Luật · 13 Lỗi sẵn của
client · 14 Đừng nhầm với Poker AOF · 15 Probe và điều còn chưa biết.

---

## 0. Poker khác Liêng ở đâu

| | Liêng (gid 5) | Poker (gid 6) |
|---|---|---|
| Lệnh ván | `700` chia, `701` đổi lượt, `702` kết, `704/705/706/710` cược, `709` lật | `750` chia, `751` đổi lượt, **`753` sang vòng**, `752` kết, `757` TỐ, `758` THEO, `759` ÚP, `760` XEM (PMC:18-28). **Không `709`**: PMM không gửi, không xử nó |
| Đếm ngược tới ván | `708` | **`754`** `START_BETTING` (PMC:24; PMM:194) |
| Tiền vào ván | tiền sàn = `b` mọi ghế | **mù**: mù nhỏ = `b`, mù lớn = `2b` (PFS:2086-2093); mức bàn lúc chia = `2b` (BBG:1017, `betRatio() = 2` PFS:2094-2096) |
| Bài | 3 lá úp | **2 lá úp** (BBG:935, PFS:2267) + **5 lá chung** `cmc` lộ dần (PFS:2326-2426) |
| Vòng cược | một | **bốn**: trước flop, flop (3 lá), turn (1), river (1) |
| `cb` | tổng cược cả ván | 🔴 **cược trong VÒNG hiện tại** — client xoá `cb` mọi ghế mỗi khi sang vòng (PFS:2342-2345) |
| Người chia / mù | không có | `D` (uid người chia), `sb`, `bb` (PMM:52-55, 120, 159; PFS:2319-2325) |
| Nồi lúc kết | `{id, m, uid}` | `{id, m, wns:[uid…]}` — **chia nồi** cho nhiều người (PFS:2121-2180) |
| Nhãn bài `rh` | 0–12 | **0–9**: Mậu thầu · Đôi · Thú · Xám · Sảnh · Thùng · Cù lũ · Tứ Quý · Thùng Phá Sảnh · TPS Thượng (PFS:2116-2120; PMC:43-52) |
| Lá thắng sáng lên | — | `ph`: mã 5 lá tạo bài thắng (BBG:1125-1167) |
| Popup nạp thêm tự mở | chip < `b` | chip < **`2b`** (BBG:1384 với `betRatio() = 2`) |

## 1. Vận chuyển

- gid **6** (`GameId.Poker = 6`, CFG:25); nhóm **mua chip vào** cùng Liêng, Xì Tố (`isBuyinGame`, GI:36-38). Màn bàn đặt
  `gameID = Poker` (PFS:2077).
- Socket game bài, zone `"Simms"`, lệnh trong bàn `[5,"Simms",rid,{cmd,…}]` (BMC:26-34) — **không mang gid**. `757`–`760` không
  trùng Liêng nhưng `699`, `204`, `5`, `698` dùng chung ⇒ định tuyến **socket → bàn → game → cmd** như mọi game của khung
  (`CLAUDE.md` §8; `ITableGame.RoomCommands`). Bàn ở máy chủ bàn (slot) như Liêng (`HOP-DONG-LIENG.md` §1).
- Cả hai bộ mã MessagePack và JSON; trả lời cùng loại khung với chiều đến. **[P1–P8 chạy cả hai]**

## 2. Sảnh, vào / rời phòng

Giống Liêng từng chữ (cùng `TableListView` / `TableViewController` / `AloneBookRoomView` vì cùng `isBuyinGame`):
`300 {gid:6, aid:1}` ⇒ một dòng mỗi bàn mở + dòng bể (`TableListing.EveryTable`, `THIET-KE-VI-BAN.md` §13 D7); `315`/`316` đặt
phòng với popup mua chip `mMBI…MMBI` bước `b`; `307`/`308` trả `ri`; JoinRoom 4 ô `[3,"Simms",rid,pwd]`; LeaveRoom và `[4,…]` server
gửi như `HOP-DONG-LIENG.md` §3 (BBG:321-343). Client không gửi `[4]` giữa ván (cờ "rời sau ván", BBG:1307-1309). **[P1]**

- [ĐỊNH NGHĨA] Nhãn dòng sảnh và tiêu đề bàn hiện **`b` = mù nhỏ** ("Bàn: … - Cược: b", `AlonePokerTable.ts:48`).

## 3. Lá bài

- Mã `0…51`: chất `S = code % 4 + 1` (1 ♠ "B", 2 ♣ "T", 3 ♦ "R", 4 ♥ "C"), hạng `N = ⌊code / 4⌋ + 1`, `1 → 14` (A); với Poker lá
  2 **giữ** `N = 2` (MBC:46-51, 67-69). ⇒ `code = 4 × (hạng − 1) + (chất − 1)`, hạng A = 1.
- Chất **không** xếp hạng trong Poker (chỉ dùng cho Thùng): hai tay cùng giá trị là **hoà, chia nồi** (§7.5, `THIET-KE-POKER.md` §3).

## 4. `202` — ảnh chụp bàn (PMM:89-137)

### 4.1 Ô cấp bàn

| Ô | Nghĩa | Client |
|---|---|---|
| `b` | **mù nhỏ** = bước tố của thanh trượt | `setGameConfig` (PMM:92; RP:161) |
| `gS` | **4** = đang chơi ⇒ `VIEWING`, khác ⇒ `WAITING` (PMM:90) | như Liêng |
| `rmT` | ms: ở `WAITING` của đếm ngược `754` (PMM:136); ở `VIEWING` của lượt ghế `pS 6` (chặn trên 20 s: BBG:697-698, 1299) | |
| `aid`, `Mu`, `hpwd`, `tfeg`, `mMBI`, `MMBI` | như Liêng (PMM:92-95) | |
| `cmc` | **các lá chung đã lật** (0, 3, 4 hoặc 5 mã), chỉ `VIEWING`: vẽ ngay, không hoạt cảnh (`newTurnRound("", cmc, false)`, PMM:120) | **[P7]** |
| `D` | uid người chia (chuỗi), chỉ `VIEWING` (PMM:120) | |
| `sb`, `bb` | uid mù nhỏ / mù lớn — **chuỗi** ở `202` (PMM:120: `"string" == typeof S ? S : ""`) | 🔴 ở `750` là **object** (§7.1) |
| `mb` | mức cược cao nhất **của vòng** (chỉ khi `re`, PMM:121) | |
| `pots` | `[{id, m}]` các nồi đã gom từ **những vòng trước** (`setPots`, BBG:1392-1453) | |
| `re` | `1` = người nhận có ghế trong ván đang chơi ⇒ dựng lại ván (PMM:120-132) | **[P7]** |

### 4.2 Dòng `ps[i]` — `{uid, C, pi, a, id, rM, m, pS, sit, dn, r, pid, cb, As, cs?}` (PMM:96-117; PPV:140-156)

Như Liêng (`HOP-DONG-LIENG.md` §4.2) — `As` phải là object, client gắn `rM` vào đó (PMM:114) — trừ:

| Ô | Poker |
|---|---|
| `m` | chip còn trên bàn của ghế (đã trừ mọi cược của ván, kể cả vòng hiện tại) |
| `cb` | 🔴 cược của ghế **trong vòng hiện tại** (PMM:116; gom vào `pots` khi sang vòng) |
| `pS` | 0 · 1 Úp · 2 Theo · 3 Xem · 4 Tố · 5 Tất tay (PMC:31-36) · **6 = đang tới lượt** (đồng hồ bật khi `pS > 5`, PPV:155) |
| `cs` | **2** mã — chỉ dòng của chính người nhận, chỉ khi `re 1` (PMM:122-131) |
| `fc` | không có (Poker không lật bài giữa ván) |

### 4.3 Sau `202` client tự làm gì

- Như Liêng: dòng mình `m == 0`, `cb == 0`, không `re` ⇒ **tự gửi `699`** (PMM:117); `VIEWING` không `re` ⇒ cũng tự gửi `699` một lần
  (PMM:133) — nên ghế **đã có chip mà không được chia** phải được báo ván bằng **`750` với `cs []`** (`Narration.Undealt`), không bằng
  `202` (bài học probe L7 của Liêng; `HOP-DONG-LIENG.md` §4.3). `699` giữa ván từ ghế đã có chip ⇒ khung bỏ qua im lặng.
- `WAITING` ⇒ đếm ngược `rmT` (PMM:136). `VIEWING` ⇒ vẽ lá chung, cược vòng từng ghế (`setCurrentBetStateForPlayers`, BBG:690-705),
  dấu D/SB/BB, nồi; `re` ⇒ bài mình, lượt mình nếu `pS 6` (`reconnectLastGame`, BBG:1263-1302).
- [ĐỊNH NGHĨA] Người **chỉ xem** vào giữa ván (ngồi xuống / nối lại lúc ván chạy) nhận `gS 4` không `re` **có đủ ván như mọi người
  thấy** (F2, từ 2026-11-02; `PokerFrames.WatchSnapshot`): `cmc`, `D/sb/bb`, `mb`, `pots`, mỗi ghế được chia `cb`, `m`, `pS` (6 cho ghế
  tới lượt), `rmT` thanh của ghế tới lượt; không dòng nào có `cs`. Trước đó `202` này không có `cmc`, `D/sb/bb`, `pots` (tự lành ở `753`).
  **[P7 ✅]** người xem tự gửi `699` (mua chip lần đầu). **Vá client #22** (PPV:226): thanh 1 s của ảnh chụp không còn tắt thanh thật.

## 5. Ghế, chủ bàn, sẵn sàng, bắt đầu

Như Liêng (`HOP-DONG-LIENG.md` §5; PMM:74, 138-155, 194-199; BBG:1718-1781, 1943-1959): `200` vào/rời ghế, `203` chủ bàn mới,
`204` mời sẵn sàng (chủ bàn và "tự động sẵn sàng" tự gửi `5`), `5` sẵn sàng, `698` chủ bàn BẮT ĐẦU — **khác duy nhất**: đếm ngược tới
ván là **`754 {T}`** (ms; `startBetting(T/1000)`, PMM:194 → BBG:677-689). Khung: `StartPolicy.ReadyThenCountdown(754, …)`. **[P2]**

## 6. `699` — mua chip / nạp thêm

Của khung, như Liêng (`HOP-DONG-LIENG.md` §6; BMC:36-41; `moneyWithdrawalResponse`, BBG:742-747). Chỉ khác ngưỡng client tự mở popup
nạp thêm sau ván: **chip < `2b`** (BBG:1384, `betRatio() = 2`). **[P1, P6]**

## 7. Ván

### 7.1 `750` — chia bài (PMM:156-160; `startGame`, BBG:982-1064; `phatBai`, PFS:2181-2313)

- `{cmd:750, cs:[2 mã của người nhận], lpi:[uid các ghế được chia], tP:{uid}, D:"uid", sb:{uid}, bb:{uid}}`. Ghế không được chia nhận
  `cs []` (các ô khác như nhau). `sb`/`bb` là **object** có `uid` (PMM:159: `"object" == typeof S && S.uid`); `D` là chuỗi.
- Client đang `PLAYING` mà nhận `750` ⇒ tự nối lại (PMM:157). Bàn chưa có ai ⇒ mọi khung ván bị bỏ (PMM:156).
- 🔴 Client **tự trừ mù**: ghế mang dấu SB trừ `b`, BB trừ `2b` (`betForBegin`, PFS:2086-2093; dấu đặt bằng `setDealerSmallBigBlind`,
  một ghế một dấu, ưu tiên BB > SB > D — PFS:2323) và đặt mức bàn = `2b` (BBG:1017) ⇒ `m` server gửi trước `750` là chip **trước** mù.
  Hai người: người chia **là** SB (luật Hold'em) — `D` = `sb.uid`, dấu hiện là SB.
- `tP` = người hành động đầu tiên trước flop (ghế sau BB; hai người: SB). Client trao lượt **sau hoạt cảnh chia** (`finishPhatBai(tP)`,
  PFS:2247-2251, 2308-2312; BBG:1243-1251). [ĐỊNH NGHĨA] Không ai hành động được (mọi ghế, hoặc mọi ghế trừ một, đã tất tay vì mù)
  ⇒ `tP` vắng ⇒ không lượt, server chạy bài (§7.3). Với F1 (khung chỉ chia ghế có ≥ `2b`) điều này **không xảy ra**: mù nhỏ còn ≥ `b`
  sau khi đặt mù nên luôn hành động được — luật giữ nhánh đó làm phòng thủ. **[P3 ✅]**

### 7.2 `751` — đổi lượt trong vòng (PMM:161-168)

- `{cmd:751, fP:{uid, pS, cb, m}, tP:{uid}, mb}` ⇒ `setBetStateForPlayer(uid, pS, cb, m)`: `cb` = **cược trong vòng** của ghế (tuyệt
  đối), `m` = chip còn lại (tuyệt đối), `mb` = mức cao nhất của vòng; rồi lượt cho `tP` (đồng hồ 20 s, BBG:889). `pS 2` mà `cb` không
  đổi ⇒ client hiện "Xem" (BBG:646). **[P4]**
- 🔴 Server **không dội lại** `757–760`: mọi cập nhật đi bằng `751` / `753` / `752` (như Liêng).

### 7.3 `753` — sang vòng mới (PMM:185-193; `newTurnRound`, PFS:2326-2448)

- `{cmd:753, fP:{uid, pS, cb, m}, tP:{uid}, cmc:[mọi lá chung đã lật], pots:[{id, m}], mb}`. Thứ tự client: `fP` (nước đóng vòng) ⇒
  xoá `cb` mọi ghế và mức bàn về 0 (PFS:2342-2345 — `mb` của khung này bị ghi đè, [ĐỊNH NGHĨA] gửi `0`) ⇒ hoạt cảnh lật **các lá mới**
  (từ `_communityCards.length` tới hết `cmc`, PFS:2367-2426) ⇒ `updatePots` gom phỉnh của ghế vào nồi (PMM:193; BBG:1454-1717).
- 🔴 Lượt của `tP` **chỉ bắt đầu khi lá mới cuối cùng lật xong** (`nextTurn(e)` nằm trong hoạt cảnh của lá cuối, PFS:2398-2408). `753`
  có `tP` mà **không có lá mới** ⇒ không ai được trao lượt. ⇒ Server luôn gửi `753` đúng một lần mỗi vòng, kèm đủ lá của vòng (flop 3,
  turn 1, river 1); `tP` = ghế còn bài đầu tiên sau người chia.
- `pots`: số **tích luỹ** sau khi gom vòng; `id` **ổn định**: 0 = nồi chính, rồi nồi phụ theo mức tất tay tăng dần — nồi mới chỉ
  thêm vào cuối, nồi cũ chỉ tăng (vì mức tất tay sau luôn ≥ mức trước: mọi ghế còn bài đã theo tới mức trước). Client tạo nồi khi gặp
  `id` mới (BBG:1605-1703). Phần cược không ai theo nổi là một nồi chỉ ghế đó tranh (về lại ghế đó lúc `752`) — như Liêng.
- **Chạy bài** khi không còn ai cược được (mọi ghế còn bài, hoặc mọi ghế trừ một, đã tất tay): mỗi vòng còn lại một `753` **không
  `tP`** (client chỉ vẽ lá, không trao lượt — nhánh `e.length > 0` ở PFS:2398 sai), cách nhau một đồng hồ cả bàn ≈ 1,5 s, rồi `752`
  không `fP`. **[P8 ✅ 2026-10-29]**: lá chung lớn dần 3 → 4 → 5, không `nextTurn`, không nút, không đồng hồ, không treo; `752` không
  `fP` chốt ván, không vẽ trùng lá. Trong lúc chạy bài client **không** tự chấm nhãn bài của mình (chỉ chấm khi có `tP`, PFS:2427).
  Phương án dự phòng — một `752` mang đủ 5 lá sau tất tay trước flop, không `753` nào — cũng chạy (client vẽ cả 5 lá, PMM:182).

### 7.4 Lệnh của ghế tới lượt (PMM:18-34; nút: BBG:880-932, 1987-2022)

| cmd | Thân | Nút | Client cho bấm khi |
|---|---|---|---|
| `760` | `{cmd}` | XEM | cược vòng của mình = mức bàn (BBG:916) |
| `758` | `{cmd}` | THEO — client ghi nhãn = mức bàn − cược mình, "tất tay" khi không đủ (BBG:926), nhưng **không ai thấy** (§13.5): nút chỉ hiện chữ "THEO" | cược mình < mức bàn |
| `757` | `{cmd, b}` | TỐ | `b` = phần **THÊM trên mức theo** (`sendRaise(_currentBetMoneyOnSlider)`, BBG:1999). Giá trị thanh trượt: bội của bước `r` (`r` = `b` của bàn, tăng tới khi ≤ 100 nấc) tới trần, và **chính trần** (RP:82-101); trần = chip mình sau khi theo, nhưng là ghế giàu nhất thì = chip-sau-khi-theo lớn **thứ hai** của các ghế còn bài (RP:151-164) |
| `759` | `{cmd}` | ÚP | luôn có |

- TỐ ẩn khi: không đủ để theo (BBG:915); `rM == 0` hoặc chip 0 (BBG:917); không ai khác còn trả lời được (BBG:918-925).
  [ĐỊNH NGHĨA — chủ dự án chốt Q10, 2026-10-29: "bám theo client"] Server nhận `757` **đúng khi** client hiện TỐ và giá trị nằm trong
  thanh trượt: không có quy tắc nào khép quyền tố của người đã hành động sau một lần tất tay nhỏ hơn `b` (khác TDA). Bất biến này được
  kiểm trên 100.000 ván ngẫu nhiên (`RoundPropertyTests`).
- "Theo tất" / "Xem–Úp" tự động: client tự gửi `758` / `760` / `759` ngay khi tới lượt (BBG:891-896).
- 🔴 Mức tố nhỏ nhất client gửi được là **`b` = mù nhỏ** (hoặc toàn bộ trần khi trần < `b`) — xem câu hỏi Q2 ở `THIET-KE-POKER.md` §8:
  luật Hold'em chuẩn đòi ≥ mức tố trước (≥ mù lớn); muốn vậy thì phải sửa thanh trượt client.
- Trước flop, khi mọi người chỉ theo, BB vẫn được lượt (option): client hiện XEM + TỐ vì mức bàn `2b` = cược của BB (BBG:916). **[P4]**

### 7.5 `752` — kết ván (PMM:169-184; `finishThisGame`, BBG:1065-1193; PFS:2121-2180)

- `{cmd:752, fP?, ps[], cmc, pots[]}`.
- `fP`: nước cuối **và** dòng kết quả của ghế đó; ghế của `fP` **không lặp** trong `ps` (client xử `ps + [fP]`, PMM:177-181). Không
  `fP` khi ván kết mà không ai vừa hành động (chạy bài).
- Một dòng `{uid, pS, cb, m, mX, rM, rh?, cs?, ph?}`: `m` = chip sau quyết toán; `rM` = ví chính + chip sau (người nhận:
  `userInfo.gold = rM`, BBG:1120-1121); `mX` = lãi/lỗ cả ván (> 0 ⇒ hoạt cảnh thắng, BBG:1124); `rh` 0–9 ⇒ nhãn (BBG:1183-1187);
  `cs` 2 mã ⇒ lật bài ghế đó (`playerLatBai`, PFS:2314-2318); `ph` = mã **5 lá** tạo bài của ghế — chỉ đọc khi `mX > 0`: lá chung và lá
  của ghế thuộc `ph` sáng lên, lá khác xám (BBG:1125-1167). Thiếu `rh`/`cs`/`ph` ⇒ không nhãn / không lật / không sáng — không lỗi.
- `cmc`: **đủ 5 lá** khi có so bài; client vẽ phần còn thiếu (`newTurnRound("", cmc)`, PMM:182). [ĐỊNH NGHĨA] Ván kết vì mọi người
  khác úp ⇒ `cmc` = những lá **đã lật**, không lật thêm lá nào.
- `pots[{id, m, wns}]`: `m` = tiền nồi; `wns` = **uid những người lấy nồi** — chip bay chia đều về từng người (PFS:2127-2134; gọi từ
  `updatePots(G, true)`, BBG:1715). Nồi chỉ một người tranh (phần không ai theo) ⇒ `wns` = ghế đó.
- Pha kết quả: xoá bài ở `tfeg − 1` s, `handlePendingPlayers` ở `tfeg` (BBG:1191-1192); chip < `2b` ⇒ popup nạp thêm (BBG:1384). **[P6]**

## 8. Lá úp — ai thấy gì

| Khung | Mang bài của | Ai nhận |
|---|---|---|
| `750.cs` | người nhận | chỉ người nhận (mỗi ghế một khung; ghế không được chia `cs []`) |
| `202.ps[mình].cs` (`re 1`) | người nhận | chỉ người nhận |
| `753.cmc`, `202.cmc`, `752.cmc` | lá chung **đã tới lúc lật** | cả bàn |
| `752.*.cs`, `752.*.rh`, `752.*.ph` | **ghế còn bài lúc so bài** | cả bàn |

- 🔴 Server rút **cả 5 lá chung lúc chia** (một lần xáo, nguồn mật mã của khung) nhưng một lá chung **chỉ rời server khi vòng của nó
  tới** — không khung nào, không `202` nào mang lá chung chưa lật. Bộ soi bất-can-thiệp: đổi lá chung **chưa lật** và lá của ghế khác ⇒
  mọi khung tới X giống từng byte cho tới lúc lá đó lật.
- [ĐỊNH NGHĨA] Không gửi `cs`/`rh`/`ph` của ghế đã úp, và của ghế thắng vì mọi người khác úp (không so bài) — bài đó không bao giờ công
  khai. Client chạy đúng khi thiếu (BBG:1124, 1183).

## 9. Tiền trên dây

| Ô | Nghĩa | Ở đâu |
|---|---|---|
| `m` | chip trên bàn của ghế (tuyệt đối) | `202`, `200`, `699`, `751.fP`, `753.fP`, `752` |
| `cb` | cược của ghế **trong vòng hiện tại** | `202`, `751.fP`, `753.fP`, `752.fP` |
| `mb` | mức cược cao nhất của vòng | `202` (`re`), `751` (`753`: luôn `0`) |
| `pots[].m` | tiền một nồi (tích luỹ) | `202`, `753`, `752` |
| `mX` | lãi (+) / lỗ (−) cả ván, sau phế | `752` |
| `rM` | ví chính + chip trên bàn | `202` / `200` (qua `As`), `752` |
| `mMBI`, `MMBI` | mua chip ít / nhiều nhất | `202`, `300`, `315`, `ri` |

Mọi số là số nguyên ≤ 2^53 − 1 (`CLAUDE.md` rule 13). Client không tính tiền ngoài việc trừ mù lúc chia (§7.1).

## 10. Thời gian

| Mốc | Giá trị | Nguồn | |
|---|---|---|---|
| Lượt | 20 s, cứng | BBG:889 | [P4 ✅] |
| Hoạt cảnh chia (tới lúc trao lượt) | **0,8 + 0,18 × (2n − 1) s** với n ghế được chia (2 ghế 1,34 s · 5 ghế 2,42 s · 9 ghế 3,86 s) — là trang chậm nhất trong các ghế được chia: ghế `sit` nhỏ nhất (client chia từ `sit` lớn nhất xuống, PFS:2200-2219); ghế khác xong sớm hơn. [ĐỌC] Trang của ghế ngồi mà không được chia tự tính mình vào thứ tự ⇒ xong muộn hơn 0,36 s — không đổi đồng hồ server (ghế đó không có lượt) | PFS:2236-2251, 2310 (`e` = 0,6 từ BBG:1059) | **P3 đo**: 2 ghế 1.353 ms · 4 ghế 2.069 ms |
| Hoạt cảnh lật lá chung (tới lúc trao lượt) | flop ≈ 0,65 s · turn / river ≈ 0,49 s | PFS:2387-2408 | **P5 đo**: flop 669 ms · turn 501 ms · river 495 ms |
| Pha kết quả | `tfeg` **7.000 ms** như Liêng: client xoá bài ở `tfeg − 1` s, chờ ván mới ở `tfeg`; nồi bay xong trong ~5–6 s (PFS:2139-2172) | server báo | **P6 đo**: xoá bài 6.035 ms · chờ lại 7.035 ms |
| Chạy bài | một `753` không `tP` mỗi ≈ 1,5 s | server | P8 ✅ |
| Đếm ngược tới ván | `754.T` — **15.000 ms** | server | [P2 ✅] |
| Popup đặt phòng | `315.tfb` 15.000 ms (khung) | | |

## 11. Chat, báo quây, lỗi

Như Liêng (`HOP-DONG-LIENG.md` §11; PMM:74, 85-88, 200-206); câu chat sẵn của Poker ở PFS:2080. [ĐỊNH NGHĨA — **chủ dự án đã duyệt, 2026-10-28**] Lời từ
chối lệnh trong ván (`[5,{cmd:1, mgs}]`, chỉ người gửi; `PokerWords`) — chỉ tới trang gửi muộn hoặc không phải client:

| Khi | Câu |
|---|---|
| cược khi chưa tới lượt | "Chưa tới lượt của bạn." (như Tiến Lên, Liêng) |
| cược lúc đang chia / đang lật lá chung / chạy bài | "Chưa tới lúc cược." |
| xem khi còn thiếu mức bàn | "Bạn phải Theo hoặc Úp." (như Liêng) |
| tố ngoài khoảng / không được tố / `b` không phải số nguyên dương | "Mức tố không hợp lệ." (như Liêng) |
| lệnh của ghế đã úp | "Bạn đã úp bài." (như Liêng) |
| lệnh khác | "Lệnh không hợp lệ." (như Liêng) |

## 12. Luật

Luật đã chốt ở `THIET-KE-POKER.md` §3. Client **không** quyết ai thắng: nó chỉ tự chấm **nhãn bài của chính mình** sau
mỗi lần lật lá chung (tổ hợp 5 trong 2 + lá chung, `getMark`, PFS:2427-2447; ACL:325-336) — server đối chiếu nhãn đó trên **cả
2.598.960** bộ 5 lá bằng `tools/poker-diff` (như `tools/lieng-diff`): **0 lệch** — tally client = sách (TPS 40 · tứ quý 624 · cù lũ
3.744 · thùng 5.108 · sảnh 10.200 · xám 54.912 · thú 123.552 · đôi 1.098.240 · mậu thầu 1.302.540); băm SHA-256 chuỗi nhãn giữ ở
`backend/tests/Games.Poker.Tests/TestData/client-labels.txt`, `ClientLabelsTests` so với server. Bảy lá: điểm các loại của client nằm ở
những khoảng không chồng nhau, nên điểm cao nhất trong 21 bộ 5 là loại cao nhất (công cụ kiểm thêm 100.000 bộ 7 lá lấy mẫu). Nhãn tự
chấm của client chỉ có "THÙNG PHÁ SẢNH"; "TPS Thượng" chỉ hiện ở kết quả (`rh` 9).

## 13. Lỗi sẵn của client — ghi lại, không sửa

1. `_isSmallBlind` không bao giờ được đặt `true` (`setType` chỉ đổi hình, PPV:203-206) ⇒ hoạt cảnh chia luôn bắt đầu từ cùng một đầu
   danh sách ghế, không từ SB (PFS:2204-2210). Chỉ là hình.
2. Chung với Liêng: sau `202 re 1` đồng hồ ghế tới lượt tắt sau ~1 s (PPV:155) — lượt và nút vẫn còn; `rM == 0` ẩn TỐ (BBG:917) — lý do
   `rM` = ví + chip (`HOP-DONG-LIENG.md` §9.2).
3. ~~Nhãn bài tự chấm của client có thể lệch luật chuẩn~~ — **không lệch** (2026-10-28, §12): `tools/poker-diff` chạy chính mã client
   (bundle tham chiếu và bản build phục vụ `index.45d34.js`) trên cả 2.598.960 bộ 5 lá: nhãn client trùng loại bài của server ở mọi bộ.
4. `753` có `tP` mà không có lá mới thì không ai được lượt (PFS:2398) — server không bao giờ gửi như vậy (§7.3). P5 xác nhận: không
   `nextTurn`, mọi nút tắt.
5. Nút THEO **không bao giờ hiện số tiền theo hay chữ "tất tay"** (P4, P8, 2026-10-29): BBG:926 ghi nhãn và bật đúng phần, nhưng cả hai
   nằm dưới node `btn_call > moving` mà `poker/data/prefab_poker.prefab` để `_active: false` — người chơi chỉ thấy chữ "THEO". Số tiền
   phải theo chỉ đọc được từ phỉnh cược trên bàn. Muốn hiện là thay đổi người chơi **thấy** ⇒ đề xuất riêng (`CLAUDE.md` §7), không làm.
6. `handleMessage` của màn bàn **nuốt mọi lỗi** của bộ xử lý khung (`try … catch (e) {}`, BBG:372-378): một khung server làm bộ xử lý
   ném lỗi sẽ để trang nửa cập nhật mà không báo gì. Probe bọc bộ xử lý để ghi lại lỗi trước khi bị nuốt (P1–P8: không có lỗi nào).

## 14. Đừng nhầm với Poker AOF (gid 426)

Bundle `cc30-poker-aof-7985` (`POKER_AOF: 426`, DEF:413, 594-598; GI:182-183) là **game khác hẳn**: họ cc30 (socket.io, phong bì
XOR như Sicbo — `THIET-KE-SICBO.md` §4.7), chỉ **tất tay hoặc úp** trước flop (`ACTION_TYPE {ALLIN: 5, FOLD: 6}`,
`GameDefine7985.ts`), sảnh bàn / cash-out riêng, ~17.900 dòng client. Không đi qua khung bàn bài P6 ⇒ ngoài hợp đồng này
(đề xuất làn riêng sau — `THIET-KE-POKER.md` §1).

## 15. Probe và điều còn chưa biết

Probe với client thật (bản build `Client/build/web-mobile`, client `4917ada`) và máy chủ giả `e2e/stub/poker-world.mjs`, cả hai bộ mã — cùng
khuôn `e2e/probes-lieng`. Chạy: `node e2e/probes-poker/run.mjs [P1 …] [--codec msgpack|json|both]`; tự kiểm: `--mutation <tên>`. Mỗi
probe ghi lại hành vi client mà hợp đồng dựa vào: bản client mới đổi một điều thì probe báo CHANGED và chỉ đúng điều đó.

**Kết quả 2026-10-29: cả 8 probe × 2 bộ mã khớp như ghi** (103 điều ghi lại mỗi bộ mã; P2 phải chạy lại một lần vì máy đang bận — trang thứ
hai không khởi động kịp 120 s, không phải hành vi client).

| Probe | Điều ghi lại | Đột biến tự kiểm (phải CHANGED) |
|---|---|---|
| P1 | dòng bàn + dòng "tạo bàn" ("40K/200K", "1/5"); `315` trên socket máy chủ bàn; popup `mMBI…MMBI` bước `b`; JoinRoom 4 ô; `699` tự gửi = lựa chọn của popup; tiêu đề "Bàn: … - Cược: 1K" (`b`); đối chứng `202` có chip ⇒ không `699` | `no-auto-buy-in` |
| P2 | `204` ⇒ chủ bàn tự `5`, khách SẴN SÀNG; `754 {T}` ⇒ đếm ngược T/1000 s; BẮT ĐẦU = `698` | — |
| P3 | `750`: 2 lá mình theo thứ tự gửi + 2 lá úp mỗi ghế khác; dấu một ghế một dấu (BB > SB > D; hai người: người chia hiện SB); client tự trừ `b`/`2b`, mức bàn `2b`; lượt `tP` chỉ sau hoạt cảnh chia (đo §10); không tới lượt ⇒ hai ô "Theo tất" / "Xem–Úp"; `cs []` ⇒ xem, không mua | `blinds-not-taken` |
| P4 | BB option (XEM, TỐ, ÚP); popup tố: bước `b`, trần = min(chip mình sau theo, chip sau theo của ghế giàu nhất còn lại), nấc nhỏ nhất `b` (lớn dần tới ≤ 100 nấc); `757 {cmd, b}` = phần thêm; `751.fP` tuyệt đối; THEO + nhãn (không hiện, §13.5); `760` / `759` chỉ `cmd`; ghế còn lại tất tay ⇒ không TỐ | `raise-uncapped` |
| P5 | `753`: `cb` mọi ghế và mức bàn về 0; lá mới = `cmc` trừ phần đã vẽ; nồi gom, `id` mới = nồi mới; lượt `tP` sau lá cuối (đo §10); nhãn tự chấm "ĐÔI" → "THÚ" → "CÙ LŨ"; `753` có `tP` không lá mới ⇒ không ai có lượt (§13.4) | — |
| P6 | `752`: `m`, `rM` (ví = `rM`), `cs` lật, `rh` ⇒ "Thú", hoạt cảnh thắng khi `mX > 0`, `ph` sáng đúng 5 lá của từng người thắng, hai nồi `wns` hai người; xoá bài ở `tfeg − 1` s, chờ lại ở `tfeg`; còn 1,5b (< `2b`) ⇒ popup nạp thêm tự mở, OK = `699` | `top-up-at-b` |
| P7 | rớt mạng ⇒ tự JoinRoom (`lr`); `202 re 1`: bài mình, `cmc` vẽ không hoạt cảnh, D/sb/bb chuỗi, `pots`, `cb`/`mb`, lượt `pS 6` (đồng hồ 1 s rồi `rmT`), không `699`; người vào xem giữa ván: `gS 4` không `re` ⇒ xem + tự `699`, không lá chung / dấu / nồi, ghế được chia hiện chip lúc chia; `753` kế tiếp ⇒ vẽ đủ lá chung | `resume-without-board` |
| P8 | THEO khi tất tay lớn hơn chip mình: cờ "tất tay" bật (không hiện), không TỐ; `758` chỉ `cmd`; chạy bài `753` không `tP` ×3 rồi `752` không `fP`; dự phòng `752` đủ 5 lá | — |

Đột biến chỉ ở probe tiền / lá úp (quy tắc chi phí test). **Đã chốt** (chủ dự án 2026-10-28, "theo đề xuất" — `THIET-KE-POKER.md` §8):
tố ít nhất theo client (≥ `b`); chạy bài từng vòng bằng `753` không `tP` (P8 ✅); `tfeg` 7 s (P6 ✅); câu từ chối §11. F1 (chia khi chip ≥
`2b`) — chủ dự án duyệt, khung có từ tag `p6-framework-3` (2026-10-29). **Còn mở:** `202` của người xem giữa ván đủ lá chung / dấu / nồi
(F2) — **đã làm 2026-11-02** bằng `IWatchedRound` (khung, ngoài mối nối đóng băng; THIET-KE-P6 §5.10).
