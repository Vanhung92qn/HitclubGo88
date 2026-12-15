# Hợp đồng dây — Xì Tố (gid 7)

Ngày: 2026-10-28 · Trạng thái: 🟢 HIỆN HÀNH — hợp đồng dây giữa client Xì Tố (họ màn bàn `BaseBettingGame`, cùng Liêng) và
server, đọc từ mã client (chủ dự án **duyệt 2026-10-28**). **Server đã có** trên làn `game/xito`: khung dây
`Platform.Protocol/XiTo`, ván `Platform.GameHost/Games/XiTo` (`THIET-KE-XI-TO.md` §4) — chưa chạy với client thật (§10).
Phần dùng chung với Liêng (sảnh, đặt phòng, ví bàn `699`, `204/5/698`, `[3]`/`[4]`, chat) **không chép lại** — trỏ về
`HOP-DONG-LIENG.md`; tệp này chỉ viết chỗ Xì Tố khác.

**Ký hiệu.** [ĐỌC] đọc mã client, dẫn `tệp:dòng` · [ĐỊNH NGHĨA] client không ràng buộc — hợp đồng tự đặt, cần chủ dự án duyệt ·
[ĐO] con số phải đo trên client thật (cockpit, `docs/VAN-HANH.md`) trước khi chốt.

**Viết tắt client** (gốc `Client/assets/`): XMC / XMM / XFS / XPV `xito/_restored_scripts/r000/AloneXito{MessageCode,MessageManager,
FullScreenGameView,PlayerView}.ts` · BBG `poker/_restored_scripts/r000/AlonePokerFullScreenGameView.ts` (lớp `BaseBettingGame`) ·
PMC / RP / ACL `poker/_restored_scripts/r000/{AlonePokerMessageCode,AlonePokerRaisePopup,AloneCardLib}.ts` · CFG
`base-card-game/_restored_scripts/r001/AloneConfig.ts` · ACT `base-card-game/_restored_scripts/r004/AloneCreateTableView.ts` · MBC
`base/_restored_scripts/r003/MauBinh_CardLib.ts` · IMG `base-tableview/data/sprites/luatchoi/lc_xito.png` (ảnh luật — lớp nhiễu
có alpha 1, lọc `alpha ≥ 100` là đọc được) · các mã khác như `HOP-DONG-LIENG.md`.

**Mục lục.** 0 Xì Tố khác Liêng · 1 Vận chuyển, mã lệnh · 2 Sảnh, bàn · 3 `202` · 4 Ván: `801` chia · `805`/`802` lật bài tẩy ·
`803` đổi lượt / vòng mới · lệnh cược · `804` kết ván · 5 Lá úp — ai thấy gì · 6 Tiền trên dây · 7 Thời gian · 8 Lời từ chối ·
9 Điều lạ của client · 10 Phép thử.

---

## 0. Xì Tố khác Liêng ở đâu

| | Liêng (gid 5) | Xì Tố (gid 7) |
|---|---|---|
| Bộ bài | 52 lá, 3 lá/người | **32 lá 7…A** (IMG), **5 lá/người**: 2 lá lúc chia, rồi mỗi vòng một lá ngửa (XFS:279, 283, 302, 358) |
| Bàn | 5 và 9 ghế | **chỉ 5 ghế**: popup tạo bàn ẩn lựa chọn 9 cho Xì Tố (ACT:97) |
| Mã lệnh | `699`–`710` | `699`, **`800`–`811`** (XMC:16-26) |
| Sau chia | nặn bài 8 s, lật bài tùy ý (`709`, tối đa 2 lá) | **chọn 1 trong 2 lá để lật ("lật bài tẩy")** trong 10 s (`805` lên, `802` xuống) — lá còn lại là **tẩy**, úp tới cuối (XFS:399-410, 670-711, 713-736) |
| Vòng cược | một vòng | **bốn vòng**: sau lá 2, 3, 4, 5; mỗi vòng mới cược của ghế về 0 (XFS:421-432) |
| `cb` | tổng cược cả ván | **cược trong vòng đang chạy** (XFS:430, 443-445) |
| Nồi giữa ván | không (`701` không mang `pots`) | **có**: hết mỗi vòng chip bay vào nồi (`803.pots`, XMM:175) |
| Nhãn kết quả `rh` | 0–12 | **0–9** (XFS:162-166) |

## 1. Vận chuyển, mã lệnh

- Như Liêng (`HOP-DONG-LIENG.md` §1): socket game bài, zone `"Simms"`, lệnh trong bàn `[5,"Simms",rid,{cmd,…}]` không mang gid.
  `grep` mã lệnh mọi bundle client (2026-10-28): không game nào khác dùng `800`–`811`; nhưng `699` là chung của Liêng, Poker, Xì
  Tố ⇒ vẫn định tuyến **socket → bàn → game → cmd** như mọi game (`CLAUDE.md` §8, `ITableGame.RoomCommands`).
- Mã (XMC:16-26) [ĐỌC]:

| cmd | Tên client | Chiều | Thân |
|---|---|---|---|
| `800` | `START_BETTING` | S→C | `{T}` ms — đếm ngược tới ván (XMM:185) — lệnh đếm ngược của `StartPolicy.ReadyThenCountdown` |
| `801` | `DEAL_CARDS` | S→C | §4.1 |
| `802` | `LAT_BAI_TAY` | S→C | §4.2 |
| `803` | `CHANGE_TURN` | S→C | §4.3 |
| `804` | `FINISH_GAME` | S→C | §4.5 |
| `805` | `SEND_LAT_BAI_TAY` | C→S | `{cs: <một mã>}` — **số**, không phải mảng (XFS:696-698) |
| `808` | `RAISE` | C→S | `{b}` (XMM:31-35) |
| `809` | `CALL` | C→S | `{}` (XMM:27-29) |
| `810` | `FOLD` | C→S | `{}` (XMM:19-21) |
| `811` | `CHECK` | C→S | `{}` (XMM:23-25) |
| `699` | `BUY_IN` | hai chiều | như Liêng §6 (XMM:185 → `moneyWithdrawalResponse`, BBG:742-747) — **của khung** |

- `102`, `106`, `1`, `7`, `5`, `203`, `204`, `200` xử y như Liêng (XMM:72-86, 130-147, 185-197; `HOP-DONG-LIENG.md` §5, §11).
  BẮT ĐẦU của chủ bàn là `698` (BBG:1951).

## 2. Sảnh, bàn

- `gid` **7** (CFG:26); tên "Xì Tố" (`binh/_restored_scripts/r000/textclient.ts:243`); bundle `tlmn_sam_poker`, prefab
  `prefab_xito` (`base/_restored_scripts/r000/GameInfo.ts:80-81`).
- Sảnh dạng dòng từng bàn, đặt phòng `315/316`, `307/308/313` có `ri{…, mMBI, MMBI}`, JoinRoom 4 ô, `699` sau `202`: **y như Liêng**
  (`HOP-DONG-LIENG.md` §2–§4.3, §6) — đều của khung (`TableListing.EveryTable`, `BuyInRules`).
- 🔴 **`Mu` = 5** ở mọi dòng `300`, mọi `ri`, mọi `202`: client chỉ cho tạo bàn 5 (ACT:97; nhóm "5/9" vẫn hiện, chỉ ô 9 bị ẩn) và
  vẽ bàn 5 bằng `POS5` (BBG:731). 32 lá đủ cho 5 người × 5 lá (25 lá).

## 3. `202` — ảnh chụp bàn (XMM:87-129)

### 3.1 Giống Liêng

Mọi ô cấp bàn (`b`, `gS` — **4** = đang chơi ⇒ `VIEWING`, khác ⇒ `WAITING` (XMM:88) —, `rmT`, `aid`, `Mu`, `hpwd`, `tfeg`, `mMBI`,
`MMBI`, `mb`, `pots`, `re`) và dòng `ps[i]` `{uid, C, pi, a, id, rM, m, pS, sit, dn, r, pid, cb, As, cs?, fc?}` đọc đúng như Liêng
(XMM:89-113 khớp từng ô với `HOP-DONG-LIENG.md` §4.1–§4.2): `As` là object và client gắn `rM` vào nó (XMM:109); `pS` 0 chưa gì ·
1 Úp · 2 Theo · 3 Xem · 4 Tố · 5 Tất tay (PMC:31-36) · **6 = đang tới lượt**; dòng của mình `m == 0`, `cb == 0`, không `re` ⇒ client
tự gửi `699` (XMM:112); `VIEWING` không `re` cũng tự mua (XMM:125) — bẫy L7 của Liêng áp nguyên (§9.4).

### 3.2 Khác Liêng — bài trong `202` (`VIEWING`; XMM:118-124 → XFS:588-668)

Client gọi `setCardsForPlayer(uid, cs ?? [], fc ?? −1)` cho **mọi dòng**:

| Dòng | `cs` | `fc` | Client vẽ |
|---|---|---|---|
| **của mình** (`re 1`), chưa chọn lá lật | 2 lá của mình | **không gửi** | 2 lá ngửa trên trang mình + mở lại popup chọn lá (XFS:614-621) |
| **của mình** (`re 1`), đã chọn | **mọi lá của mình**, tẩy trước rồi lá ngửa theo thứ tự chia | **mã lá tẩy** | tẩy ở ô 0 tô xám, lá ngửa ở ô 1… (XFS:623-641) |
| ghế khác, trước `802` | `[]` | — | 2 lá úp (XFS:657-666) |
| ghế khác, sau `802` | **chỉ lá ngửa** theo thứ tự chia (không có tẩy) | — | ô 0 úp (tẩy), lá ngửa từ ô 1 (XFS:647-656) |

- Dòng của mình có `pS 6` ⇒ lượt mình, đồng hồ `rmT` (≤ 20 s) (XFS:646); không thì (chưa úp, còn chip) hiện "Theo tất" / "Xem–Úp".
- `cb` = cược của ghế **trong vòng đang chạy**; `mb` = mức cao nhất của vòng đó; `pots` = các nồi đã gom ở những vòng trước
  (`setPots`, BBG:1392-1453).
- [ĐỊNH NGHĨA] 🔴 `fc` và lá tẩy **chỉ** ở dòng của chính người nhận; dòng ghế khác không bao giờ mang tẩy hay lá chưa chia (§5).
- [ĐỊNH NGHĨA] Người **chỉ xem** vào giữa ván (`gS 4`, không `re`; từ 2026-11-02, `XiToFrames.WatchSnapshot`): mỗi ghế được chia
  với **số thật** — `cb`, `m`, `pS` (6 cho ghế tới lượt), `cs` **chỉ lá ngửa** (như "ghế khác, sau `802`" ở bảng trên; trước `802`
  không lá nào: lá đã chọn chỉ lật cùng lúc cho mọi người) —, `mb`, `pots`, `rmT`; **không `fc`** ở dòng nào. Trước đó mỗi ghế được
  vẽ "như lúc chia" và lá ngửa đầu còn úp tới `804`. **Vá client #22** (PPV:226): thanh 1 s của ảnh chụp không còn tắt thanh thật.

## 4. Ván

### 4.1 `801` — chia (XMM:148-150 → BBG:982-1064, XFS:228-322)

- `{cmd:801, cs:[2 mã của người nhận], lpi:[uid các ghế được chia]}`. Ghế không được chia nhận `cs []` (khung:
  `Narration.Undealt`, như Liêng). Client đang `PLAYING` mà nhận `801` ⇒ tự nối lại (XMM:149).
- Client **tự trừ tiền sàn** `b` khỏi chip mọi ghế trong `lpi` (`betForBegin`, XFS:61-66) và đặt mức vòng = `b` (BBG:1017) ⇒ tiền
  sàn **là cược của vòng 1**: mọi ghế mở vòng 1 với `cb = b`, `mb = b` (XEM được ngay — BBG:916).
- Ghế khác: 2 lá úp (XFS:302). Hết hoạt cảnh (≈ 1,28 s: trễ 0,6 + 0,08 + tween 0,6 — XFS:263-279) ⇒ `finishPhatBai`: popup chọn
  lá lật cho ghế được chia, **đồng hồ 10 s** dưới mọi ghế (XFS:399-410) [ĐO].

### 4.2 Lật bài tẩy — `805` lên, `802` xuống

- **C→S `805`** `{cs: <mã>}`: bấm một trong 2 lá trong popup (XFS:681-709); popup đóng ngay, **lá chưa đổi chỗ** tới khi có `802`.
- **S→C `802`** `{cmd:802, ps:[{uid, cs:<mã>}], tP?:{uid, cs:<mã>}}` (XMM:151-163): mỗi dòng `revealCard(uid, cs)` — dừng đồng hồ
  10 s của ghế đó; ghế mình: lá `cs` thành lá ngửa (ô 1, trắng), lá kia thành tẩy (ô 0, xám) (XFS:713-730); ghế khác: ô 1 lật thành
  `cs` (XFS:731-735). `tP` ⇒ lật lá của `tP` rồi `nextTurn(tP)` — mở cược vòng 1.
- 🔴 `cs` của `802` phải là **số**: thiếu ⇒ client lật mã **0** (A♠) (XMM:156, 161).
- [ĐỊNH NGHĨA] Server gửi **một** `802` công khai khi **mọi ghế được chia đã chọn, hoặc hết 10 s** (máy chọn hộ ghế chưa chọn —
  `THIET-KE-XI-TO.md` X6): `ps` = mọi ghế được chia **trừ** `tP`, `tP` = ghế tố trước của vòng 1 (X7) kèm lá ngửa của nó. Không
  ai cược được (mọi ghế, hoặc mọi ghế trừ một, hết chip vì tiền sàn) ⇒ `802` **không `tP`** (client chấp nhận — XMM:158) rồi `804`.
  Không gửi `802` từng ghế một: ai chọn muộn sẽ thấy lá người khác vừa lật.

### 4.3 `803` — đổi lượt và vòng mới (XMM:164-175)

Client: `mb` ⇒ mức vòng; `fP` ⇒ `setBetStateForPlayer(uid, pS, cb, m)` (cược của ghế **trong vòng**, chip còn lại — số tuyệt đối);
có `ps` ⇒ `newTurnRound(tP, ps)`, không ⇒ `nextTurn(tP)`; rồi `updatePots(pots)`.

- **Trong vòng** [ĐỊNH NGHĨA]: `{cmd:803, fP:{uid, pS, cb, m}, tP:{uid}, mb}` — **không** `ps`, **không** `pots` (gửi `pots` giữa
  vòng là cho chip bay vào nồi sớm — BBG:1454-1484).
- **Hết một vòng, chia lá kế** [ĐỊNH NGHĨA]: `{cmd:803, fP:{…nước khép vòng}, ps:[{uid, cs:[…], cb:0, m}], tP:{uid}, mb:0,
  pots:[{id, m}]}`:
  - `newTurnRound` đặt cược mọi ghế và mức vòng về 0 (XFS:427-432) rồi với mỗi dòng: `cb`, `m`, và vẽ lá mới (XFS:441-566).
  - 🔴 `cs` = **mọi lá ngửa của ghế tính tới giờ** (gồm lá vừa chia), theo thứ tự chia — client vẽ từ ô trống đầu tiên trở đi bằng
    `cs[ô − 1]` (XFS:461-497, 531-563). Gửi mỗi lá mới ⇒ client không vẽ gì và **không bao giờ trao lượt** (`nextTurn` chỉ chạy ở
    cuối hoạt cảnh lá cuối — XFS:479-486, 549-555).
  - `ps` chỉ gồm ghế **chưa úp** (cả ghế tất tay); không bao giờ rỗng (`[]` ⇒ không ai được trao lượt — XMM:174).
  - `pots` = **mọi nồi tới giờ, số tích luỹ** (client trừ số cũ theo `id` để biết phần mới — BBG:1469-1477).
  - Lượt mới bắt đầu sau hoạt cảnh ≤ 0,84 s (trễ 0,08 × chỉ số + tween 0,6).
  - Bản 2007 (Hitclub/Go88, tố từ lá thứ ba; dây Sunwin không bao giờ phát nó): `803` chia lá thứ ba ngay sau `802` (không `tP`) và
    **không có `fP`**, vì không nước nào khép vòng tiền sàn (`XiToFrames.StreetDealt`, `closing` null). Mọi `803` có `ps` của bản 7 đều có
    `fP`. Dây đời B: [`cong/go88/HOP-DONG-XI-TO.md`](cong/go88/HOP-DONG-XI-TO.md); luật: [`cong/SO-LUAT-NHOM-A.md`](cong/SO-LUAT-NHOM-A.md) §16.1.
- Client tự chấm nhãn **bài của mình** sau mỗi lá mới bằng `getMark` (XFS:500-519) — chỉ hiển thị; server không gửi nhãn giữa ván.
- 🔴 Server **không dội lại** `808`–`811`: mọi cập nhật đi bằng `803` / `804` (như Liêng §7.3).

### 4.4 Lệnh của ghế tới lượt (nút: BBG:880-932; popup tố: RP:151-164)

| cmd | Nút | Client cho bấm khi |
|---|---|---|
| `811` | XEM | cược mình trong vòng = mức vòng (BBG:916) |
| `809` | THEO (nhãn = mức vòng − cược mình; "tất tay" khi không đủ) | cược mình < mức vòng (BBG:926) |
| `808 {b}` | TỐ — `b` = phần **THÊM trên mức theo**, bước `b` bàn (RP:161), trần = min(chip mình sau khi theo, chip-sau-khi-theo lớn nhất của ghế khác chưa úp) (RP:154-160) | không ẩn bởi BBG:915, 917, 924 |
| `810` | ÚP | luôn |

- Đồng hồ lượt **20 s** cứng ở client (BBG:889). "Theo tất" / "Xem–Úp" tự gửi `809`/`811`/`810` ngay khi tới lượt (BBG:891-896).
- `pS 2` mà `cb` không đổi ⇒ client hiện "Xem" (BBG:646).
- Ảnh luật: "Số tiền tố thêm giới hạn từ 1-20 lần tiền cược của bàn"; "Tố tất cả (All IN)" là quyền riêng. **Client không có
  trần 20×** (RP:82-101, 154-160). Chốt (`THIET-KE-XI-TO.md` X9): server nhận `b` trong `[b bàn … 20 × b bàn]` (không vượt trần)
  **hoặc đúng bằng trần** (tố tất); client được vá cho gid 7 để thanh trượt chỉ có các nấc đó (`docs/VA-CLIENT.md`).

### 4.5 `804` — kết ván (XMM:176-184 → BBG:1065-1193, XFS:98-160, 168-226)

- `{cmd:804, fP?, ps[], pots[]}`. `fP` = **nước cuối VÀ dòng kết quả** của ghế đó; **không lặp** trong `ps` (client xử
  `ps + [fP]`, XMM:184); không `fP` khi ván xong mà không ai hành động (dòng rỗng bị bỏ — BBG:1104).
- Một dòng: `{uid, pS, cb, m, mX, rM, rh?, cs?}` — `m` chip sau quyết toán; `rM` ví chính + chip sau (người nhận:
  `userInfo.gold = rM`, BBG:1120-1121); `mX` lãi/lỗ ván (> 0 ⇒ hoạt cảnh thắng, BBG:1116, 1124); `rh` 0–9 ⇒ "Mậu thầu", "Đôi",
  "Thú", "Xám", "Sảnh", "Thùng", "Cù lũ", "Tứ Quý", "Thùng Phá Sảnh", "TPS Thượng" (XFS:162-166; PMC:43-52).
- `cs` = **cả 5 lá** của ghế so bài theo thứ tự **tẩy, rồi lá ngửa theo thứ tự chia**: client dựng lại hàng bài từ `cs` (XFS:98-160)
  rồi lật (`latBai`: ghế khác ô `d` = `cs[d]`, XFS:571-586). Thiếu `cs` / `rh` ⇒ không lật / không nhãn, không lỗi.
- [ĐỊNH NGHĨA] `cs`, `rh` **chỉ** cho ghế còn lại lúc so bài (≥ 2 ghế chưa úp); ván kết thúc vì úp hết còn một ⇒ không ai lật.
- `pots[{id, m, uid}]` — nồi cuối, số tích luỹ, `uid` người lấy ⇒ chip bay về người lấy (BBG:1454-1717, XFS:168-226).
- Ô `ph` (bài thắng lấp lánh, BBG:1125-1167) là của Poker — **không gửi**.
- Pha kết quả: xoá bài ở `tfeg − 1` s, `handlePendingPlayers` ở `tfeg` s (BBG:1191-1192); chip < `b` ⇒ popup nạp (BBG:1384).

## 5. Lá úp — ai thấy gì

| Lá | Ai được thấy, khi nào | Khung mang nó |
|---|---|---|
| 2 lá đầu của ghế X | chỉ X, từ lúc chia | `801.cs` (riêng X); `202.ps[X].cs` (`re 1`, riêng X) |
| lá ngửa đầu tiên của X (X chọn) | cả bàn, từ `802` | `802`; `202.ps[X].cs` sau `802` |
| **lá tẩy** của X | chỉ X tới khi so bài; cả bàn ở `804` nếu X còn lại lúc so bài | `202.ps[X].fc`/`cs` (riêng X) · `804.cs` |
| lá thứ 3–5 của X | **không ai** trước vòng của nó; cả bàn từ `803` vòng đó | `803.ps[X].cs` |
| lá của ghế úp | lá ngửa đã lộ giữ nguyên; tẩy và lá chưa chia **không bao giờ** | — |
| lá chưa chia khi ván dừng sớm | **không bao giờ** — trừ khi ván chạy tới so bài vì mọi người tất tay (X11) | `804.cs` của ghế so bài |

Bộ soi bất-can-thiệp (P6, như Liêng): đổi **lá tẩy** của ghế khác, hoặc **lá chưa tới vòng** của bất kỳ ai, ⇒ mọi khung tới X
giống từng byte cho tới lúc lá đó thành công khai.

## 6. Tiền trên dây

| Ô | Nghĩa | Ở đâu |
|---|---|---|
| `m` | chip trên bàn của ghế (tuyệt đối) | `202`, `200`, `699`, `803.fP`, `803.ps`, `804` |
| `cb` | cược của ghế **trong vòng đang chạy** (vòng 1 gồm tiền sàn) | `202`, `803.fP`, `803.ps` (= 0), `804.fP` |
| `mb` | mức cao nhất của vòng đang chạy | `202`, `803` |
| `mX` | lãi (+) / lỗ (−) cả ván | `804` |
| `pots[].m` | tiền một nồi, **tích luỹ**; `uid` người lấy (chỉ `804`) | `202`, `803` (hết vòng), `804` |
| `rM` | ví chính + chip trên bàn (khung, `THIET-KE-VI-BAN.md` C2) | `202`/`200` (trong `As`), `804` |
| `mMBI`, `MMBI` | mua chip ít / nhiều nhất | `202`, `300`, `315`, `ri` |

Mọi số nguyên ≤ 2^53 − 1. Client không tính tiền — trừ tiền sàn lúc chia (§4.1) và nhãn "Theo X" (BBG:926).

## 7. Thời gian

| Mốc | Giá trị | Ai giữ |
|---|---|---|
| Hoạt cảnh chia 2 lá | ≈ 1,28 s (XFS:263-279) [ĐO] | client |
| Chọn lá lật | **10 s** sau hoạt cảnh (XFS:408) | client đếm; server lật bằng `802` |
| Lượt | **20 s** cứng (BBG:889) | client |
| Hoạt cảnh lá mới | ≤ 0,84 s trước khi trao lượt (XFS:479-486) | client |
| Pha kết quả `tfeg` | đề xuất **7.000 ms** như Liêng [ĐO: hoạt cảnh nồi `t + 2 + 0,07n + 2,5` s, XFS:187-197] | server báo |
| Đếm ngược `800.T` · popup đặt phòng `315.tfb` | đề xuất **15.000 ms** · **15.000 ms** như Liêng | server |

## 8. Lời từ chối lệnh trong ván — [ĐỊNH NGHĨA, chủ dự án duyệt 2026-10-28]

`[5,{cmd:1, mgs}]`, chỉ người gửi (`XiToWords`). Nút client chỉ cho bấm điều luật nhận (§4.4) ⇒ các câu chỉ tới trang gửi muộn
(sau khi máy đã đánh hộ) hoặc không phải client. Giữ nguyên văn phong các câu Liêng chủ dự án đã duyệt:

| Khi | Câu |
|---|---|
| cược khi chưa tới lượt | "Chưa tới lượt của bạn." |
| cược lúc đang chọn lá lật | "Đang chọn bài tẩy, chưa tới lúc cược." |
| xem khi còn thiếu mức vòng | "Bạn phải Theo hoặc Úp." |
| tố ngoài khoảng / `b` không phải số nguyên dương | "Mức tố không hợp lệ." |
| `805` lá không giữ / ngoài lúc chọn / đã chọn | "Không chọn được lá bài này." |
| lệnh của ghế đã úp | "Bạn đã úp bài." |
| lệnh khác | "Lệnh không hợp lệ." |

## 9. Điều lạ của client — ghi lại, không sửa

1. `finishThisGameLatBai` bỏ qua dựng lại bài khi `_soVongDaTo == 4` (XFS:101), nhưng biến này chỉ tăng ở `newTurnRound`
   (XFS:434) — tối đa **3** lần một ván (lá 3, 4, 5) ⇒ điều kiện luôn đúng, client luôn dựng lại bài từ `804.cs`. Vô hại.
2. `getMark` (ACL:325-329) — nhãn bài của mình giữa ván: các phép `checkThung/Sanh/CuLu/TuQuy/Thu/TPS` trả 0 khi đủ **đúng 3** lá
   (ACL:69, 95, 161, 174, 214, 268) ⇒ với 3 lá chỉ có "ĐÔI"/"XÁM CÔ"; sảnh A thấp chỉ biết A-2-3-4-5 (ACL:101-111) — với bộ 7…A
   không bao giờ có. Chỉ là chữ trên trang mình; nhãn thật là `804.rh` của server (đối chiếu: `THIET-KE-XI-TO.md` V3).
3. Bẫy L7 của Liêng áp nguyên: `202 gS 4` không `re` tới ghế **đã có chip** ⇒ client tự gửi `699` (XMM:125) — khung đã chốt "bỏ
   qua im lặng" (`THIET-KE-VI-BAN.md` §11 Q-C); ghế không được chia nhận `801 cs []`, không `202`.
4. Ảnh luật chép từ poker 52 lá: ví dụ dùng lá 3, 4, 5, 6 không có trong bộ 32 lá (IMG mục Cù lũ, Thùng, Sảnh, Xám).

## 10. Phép thử

Không dựng stub riêng (chủ dự án chốt 2026-10-28: thử bằng client thật trên server thật). Sau khi deploy với công tắc đóng, agent
mở game cho tài khoản thử và lái **cockpit** (`e2e/cockpit/`, thêm gid 7) hai ghế trên `varder4.online`, chủ dự án xem:

| # | Ghi lại | Đối chiếu |
|---|---|---|
| X1 | dòng bàn `Mu 5`, đặt phòng, popup mua chip, `699` tự gửi | §2 |
| X2 | `204`/`5`/`800`/`698` | §1 |
| X3 | `801` 2 lá; popup chọn lá + 10 s; `805 {cs:số}`; `802` một lần, tẩy xám ở ô 0 | §4.1–4.2, đo hoạt cảnh |
| X4 | `803` trong vòng và hết vòng (`ps` tích luỹ, nồi bay, lượt trao sau hoạt cảnh) qua đủ 4 vòng | §4.3 |
| X5 | `804`: so bài 5 lá, `rh`, nồi về người lấy, `tfeg` | §4.5, đo pha kết quả |
| X6 | rớt mạng giữa vòng 2 ⇒ `202 re 1` (`cs` + `fc`, lượt `pS 6`, `rmT`) | §3.2 |
| X7 | tất tay sớm ⇒ chạy tới so bài (X11) | §4.5 |

X1–X7 đã chạy trên client thật 2026-10-31 (hai ghế, bàn 3380, 3574; `NHAT-KY.md`), khớp hợp đồng; các số `[ĐO]` về hoạt cảnh chưa đo riêng.
