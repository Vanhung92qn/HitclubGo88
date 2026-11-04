# Hợp đồng dây — Mậu Binh (gid 4)

Ngày: 2026-10-27. Trạng thái: **hợp đồng trên giấy + luật thuần đã có** (`backend/src/Games.MauBinh`, nhánh `game/maubinh`).
Chưa có handler nào phục vụ người chơi: game chờ gói khung `p6-framework` của lead (cách bắt đầu ván thứ hai — §4) rồi mới cắm.
Thiết kế và luật đã chốt: `docs/THIET-KE-MAU-BINH.md`. Phần dùng chung với Tiến Lên **không lặp lại** ở đây — xem
`docs/HOP-DONG-TIEN-LEN.md` (vận chuyển §1, vào/rời phòng §3, `100.lr` / `310` §2.5, `303` §2.4, câu từ chối rời bàn §3.2).

**Nguồn:** mã client `Client/` commit `4efa9553`, gốc `Client/assets/`. Mọi `tệp:dòng` dưới đây người lập **tự mở ngày
2026-10-27**. Không có bản bắt gói Sunwin nào cho Mậu Binh: chỗ nào server tự chọn ghi **[TỰ ĐỊNH NGHĨA]**; chỗ nào lấy từ
bản đo trên dây **Go88** (`_ke-thua/tai-lieu-cu/GO88-MAUBINH-HOP-DONG.md` — client khác, chỉ để tham chiếu) ghi **[GO88]**.

| Viết tắt | Tệp |
|---|---|
| BV | `binh/_restored_scripts/r000/AloneBinhFullScreenGameView.ts` (màn bàn Binh) |
| BM | `binh/_restored_scripts/r000/AloneBinhMessageManager.ts` (bộ đọc khung của Binh) |
| BMC / TXT | `binh/_restored_scripts/r000/{AloneBinhMessageCode,textclient}.ts` |
| PK | `poker/_restored_scripts/r000/AlonePokerFullScreenGameView.ts` — lớp nền `BaseBettingGame` mà Binh kế thừa |
| PSP / PPV / BMS | `poker/_restored_scripts/r000/{AlonePokerSettingPopup,AlonePokerPlayerView,BaseMessageClass}.ts` |
| RNM | `base-card-game/_restored_scripts/r004/ReplaceNetworkManager.ts` |
| TLV / TIV / CTP / JTP | `base-tableview/_restored_scripts/r000/{TableListView,TableItemView,CreateTablePopup,JoinTablePopup}.ts` |
| GPM / MBC | `lobby/_restored_scripts/r000/GamePlayManager.ts` · `base/_restored_scripts/r003/MauBinh_CardLib.ts` |

🔴 **Binh KHÔNG cùng họ màn bàn với Tiến Lên.** Tiến Lên kế thừa `BaseFullScreenGameView`; Binh kế thừa `BaseBettingGame`
(PK, cùng họ Poker/Liêng/Xì Tố/Phỏm). Cùng socket `Simms` (RNM:91-97: `send` = `GameNetworkHandler.send`, `joinRoom` =
`GamePlayManager.joinRoom`), cùng phong bì, cùng mã lệnh sảnh — nhưng `202`, cách bắt đầu ván và `cmd 5` của chủ bàn **khác
nghĩa**.

---

## 1. Sảnh (gid 4)

| Lệnh | Client gửi | Khác Tiến Lên | Nguồn |
|---|---|---|---|
| **300** | `{gid:4, aid:1}`, mỗi 5 s | Client **gom dòng theo `b`, cộng `uC`, vẽ một ô cho mỗi `b` có trong `rs`** — KHÔNG tự điền 15 mức như Tiến Lên ⇒ server phải gửi **một dòng cho mỗi mức cược mở** (kể cả `uC: 0`), thiếu dòng là thiếu ô. Ô được vẽ bằng `show(0, b, uC, gid)` (số ghế 0) | TLV:390-412 |
| **313** | `{gid:4, aid:1, b, Mu}` khi bấm một ô | `Mu` có gửi (GPM chỉ gửi cho Sâm/TLMN/Binh) nhưng **bằng 0** — lấy từ ô vẽ bằng `show(0,…)` ⇒ server nhận `Mu: 0` là "4 ghế" | TIV:148-156 (`onQuickPlayWithBet`), :71-74 (`show`); GPM:161-173 |
| **308** | `{gid:4, aid:1, b, Mu:4, pwd, iJ:false}` từ popup "Tạo bàn" | luôn `Mu: 4`; mức cược trong **12 mức** `100, 500, 1K, 2K, 5K, 10K, 20K, 50K, 100K, 200K, 500K, 1M`, mặc định ô thứ 4 (2.000); có ô mật khẩu | CTP:88, 174-181, 186-195 |
| "Chơi nhanh" | nút `btn_choinhanh_binh_phom` **mở popup nhập số bàn + mật khẩu** (`JoinTablePopup`), không gửi `307` | phải nhập cả số bàn lẫn mật khẩu (`0 != t.length && 0 != n.length`); chữ số đầu là `sid`, phần còn lại là `rid` ⇒ `JoinRoom(rid, sid, pwd)` nếu `sid` có trong `servers[]`, không thì toast "Vui lòng nhập đúng số bàn!" | TLV:204-207, 472-473; JTP:42-53; GPM:205-214 |

- Mức cược [chủ dự án chốt L8]: đúng 12 mức của popup tạo bàn; bàn 4 ghế. Bàn mật khẩu: như Tiến Lên (`pwd` khác rỗng ⇒ `mgs`).
- `ri` của câu trả lời `313`/`308`: như Tiến Lên §2.3 (`gid` phải là **số** 4; `GameInfo.get(4).isBuyinGame` = false ⇒ client
  `JoinRoom` thẳng).

## 2. `202` — ảnh chụp bàn (bản của họ `BaseBettingGame`)

Một handler (BM:64-104). Client: gỡ cờ ẩn danh nếu `re` → đặt trạng thái từ `gS` → `setGameConfig` (**xoá mọi ghế, mọi lá, mọi
đồng hồ**, PK:706-741 → `resetUI` PK:237-260) → `addPlayer` từng dòng → ẩn danh → (đang chơi) dựng lại → nút sẵn sàng.

```
chờ:            [5,{"cmd":202,"b":1000,"gS":1,"rmT":0,"aid":1,"Mu":4,"hpwd":false,"ps":[
                   {"uid":"1001","sit":0,"dn":"player01","m":500000,"C":true,"a":"/a/03.png","r":false,"pi":false,"pS":0},
                   {"uid":"1002","sit":1,"dn":"player02","m":300000,"C":false,"a":"/a/07.png","r":true,"pi":false,"pS":0}]}]
chờ, đang đếm:  như trên, "rmT":4200 (ms còn lại của 607)
nối lại, xếp:   [5,{"cmd":202,"b":1000,"gS":4,"rmT":41500,…,"re":true,"ps":[
                   {…,"uid":"1001","pi":true,"pS":3,"cs":[…13…],"rr":10},   ← chỉ dòng của người nhận có cs / rr
                   {…,"uid":"1002","pi":true,"pS":2}]}]
pha kết quả:    "gS":5, "rmT":<ms còn của pha kết quả>, "fi":{ …thân 602… }, KHÔNG "re" — ảnh chụp chung của bàn, cho cả ghế của
                 ván vào lại; dòng của ván "pi":true,"pS":3 và "m" = số dư sau quyết toán (= "m" của 602)
ngồi xem:       "gS":4 hoặc 5, không "re", "pi":false ở dòng người xem; giữa ván mọi dòng của ván "pS":2 (server không nói ai xong)
```

### 2.1 Ô cấp bàn

| Ô | Client làm | Nguồn |
|---|---|---|
| `b` | mức cược; nhãn "Bàn: … - Cược: b" | BM:67; BV:827-831 |
| `gS` | **4 hoặc 5 ⇒ `VIEWING`, khác ⇒ `WAITING`** (Tiến Lên: 3/4) | BM:66 |
| `rmT` | ms; `remainingTime = rmT/1000`. `WAITING` ⇒ `startBetting(rmT/1000, true)`: đồng hồ bàn của đếm ngược `607`. `VIEWING` không `fi` ⇒ `countDown(rmT/1000)`: đồng hồ 60 s xếp bài. `VIEWING` có `fi` ⇒ dùng để **nhảy cóc** hoạt cảnh kết quả | BM:67, 102-103; PK:677-689; BV:952-1018 |
| `aid`, `Mu`, `hpwd` | `setGameConfig(b, gS, rmT/1000, aid, Mu, !!hpwd)`; `Mu` 4 ⇒ bố cục 4 ghế (`POS4`) | BM:67; PK:731; BV:136 |
| `re` | true ⇒ bỏ ẩn danh, và khi `VIEWING` dựng lại ván của mình (`reconnectLastGame(cs, rr)`) | BM:65, 86-99 |
| `fi` | thân một `602`; có và `fi.ps.length > 0` ⇒ `finishThisGameBinh(fi, true)` (phát lại màn kết quả từ chỗ `rmT` chỉ) | BM:102 |
| `ps` | các ghế | BM:68 |

[TỰ ĐỊNH NGHĨA] mã `gS`: **1** chờ (có hoặc không đếm `607`) · **4** đang xếp bài · **5** pha kết quả. Client xử 4 và 5 như nhau.

### 2.2 Dòng `ps[i]`

`addPlayer(dn, uid, C, m, pS, 13, sit, r, pid, inRound, As, a, id)` với `inRound = !!pi || state != VIEWING || uid == mình`
(BM:69-83). `inRound` true ⇒ vào danh sách người chơi; false ⇒ hàng chờ ván sau (PK:788-799).

| Ô | Nghĩa với client | Nguồn |
|---|---|---|
| `uid`, `sit`, `dn`, `m`, `C`, `a` | như Tiến Lên §4.2; `C` của dòng mình ⇒ `setIsHost` | BM:69-83 |
| `r` | **khác Tiến Lên: được HIỆN** — `addInfo` đặt `_isReady` và gọi `setReady(r)`; `updateReadyStatus` bật biểu tượng cho ghế không phải chủ bàn | PPV:140-156; PK:666-676; BM:104 |
| `pi` | đang ngồi trong ván (chỉ có nghĩa ở `VIEWING`) | BM:83 |
| `pS` | `setCurrentState(pS, 13)`: **2** đang xếp, **3** đã "Xếp xong"; khi dựng lại: 2 ⇒ `xepLaiResponse`, 3 ⇒ `soBaiResponse` | BV:343, 396-401, 405-410 |
| `cs`, `rr` | chỉ dòng **của người nhận**, chỉ khi `re`: 13 lá theo thứ tự dây (§5.1) và mã Mậu Binh đã báo | BM:87-98; BV:380-385 |
| `pid`, `As`, `id` | đọc rồi truyền đi | BM:69-83 |

### 2.3 Ẩn danh

`setRoomIncognito(!re && !hpwd)` sau mỗi `202` (BM:85): nhãn bàn "Giấu Mặt", ghế khác bị che, chat bị chặn ("Không chat trong
bàn giấu mặt!", BV:3804-3806). Gỡ khi một `600` có bài tới (BV:577). Như Tiến Lên 4 ghế: tên/tiền thật vẫn gửi đủ.

## 3. `200`, `203`, `5`

- **`200`** (BM:105-132): `t:1` + `p{C,a,g,m,sit,dn,uid,r,As,id,pid}` — bàn **không** `WAITING` ⇒ thêm vào hàng chờ ván sau, có
  che; bàn chờ ⇒ thêm thẳng. `t:2` + `p.uid` ⇒ `removePlayer`: giữa ván thì hoãn tới hết ván (PK:811-860).
- **`203 {uid}`** (BM:49 → PK:1763-1781): đặt chủ bàn; mình là chủ ⇒ ẩn nút SẴN SÀNG, hiện BẮT ĐẦU nếu có ≥ 1 ghế khác sẵn sàng.
- **`5 {uid}`** (BM:49 → PK:1690-1762): bật dấu sẵn sàng; chủ bàn thấy BẮT ĐẦU khi có ≥ 1 ghế khác sẵn sàng.

## 4. 🔴 Bắt đầu ván — họ `BaseBettingGame` (phần lead làm trong gói `p6-framework`)

| Bước | Khung | Client làm | Nguồn |
|---|---|---|---|
| Mời sẵn sàng | ↓ `{cmd:204}` | chỉ khi mình đã ngồi (`_daNgoi`): **chủ bàn tự gửi `5` ngay**; ghế khác tự gửi `5` nếu bật "Tự động sẵn sàng" (lưu `localStorage`), không thì hiện nút SẴN SÀNG. Rồi `handlePendingPlayers(false)`: dọn ván cũ, áp người vào/ra đang hoãn, về `WAITING`, chủ bàn thấy nút đá | BM:136-141; PK:2053-2056; PSP:89-94, 137-140; BV:730-784 |
| Sẵn sàng | ↑ `[5,"Simms",rid,{cmd:5}]` | từ **mọi** ghế, kể cả chủ bàn — với Binh `cmd 5` của chủ bàn là **sẵn sàng, không phải bắt đầu** (khác Tiến Lên) | BMS:43-45; PK:1937-1942 |
| Bắt đầu | ↑ `{cmd:698}` | chỉ chủ bàn, nút BẮT ĐẦU: `_autoReady` = true với Binh (PK:272) ⇒ gửi `698`; còn ghế chưa sẵn sàng thì hỏi "Có người chưa sẵn sàng. Bạn có muốn chơi trước không?" trước | PK:1943-1959 |
| Đếm ngược | ↓ `{cmd:607, T:<ms>}` | `startBetting(T/1000)`: đồng hồ bàn; bàn ≤ 1 người ⇒ dừng đồng hồ; chủ bàn thấy BẮT ĐẦU | BM:136; PK:677-689 |
| Chia | ↓ `{cmd:600, cs:[13], lpi:[uid…]}` | xem §5.2 | BM:133-135 |

- Client **không có khung nào tắt đếm ngược** ngoài một `202` mới (`resetUI` → `table.stopCountDown`, PK:239).
- [GO88] `607 {T:7000}` luôn 7 s; `204` tới 2,0 s sau kết quả. Go88 không đo được ai kích `607`.
- Đề xuất cho lead (chi tiết, lý do: `THIET-KE-MAU-BINH.md` §4): `204` khi bàn chờ có ≥ 2 người ngồi · `5` = cờ sẵn sàng của
  ghế (dội như Tiến Lên) · đủ ≥ 2 ghế sẵn sàng ⇒ `607 {T:7000}` rồi chia khi hết giờ · `698` của chủ bàn ⇒ chia ngay nếu ≥ 2 ghế
  sẵn sàng, không thì `{cmd:1, mgs}` · số ghế sẵn sàng tụt dưới 2 lúc đang đếm ⇒ `202` chờ mới (huỷ đồng hồ trên client).

## 5. Ván — `600` … `607`

Mã lệnh: `600 DEAL_CARDS · 602 FINISH_GAME · 603 UPDATE_ARRANGE_CARDS_STATE · 604 REARRANGE_CARDS · 605 INFORM_ROYALTIES ·
606 UPDATE_CURRENT_CARDS_STATE · 607 START_BETTING` (BMC:16-22). **Lệnh trong phòng không mang `gid`**: định tuyến theo phòng.

### 5.1 Lá và thứ tự 13 lá trên dây

Mã lá như Tiến Lên (`(mặt−1)·4 + chất`, MBC:46-52); với Binh hạng 2 giữ là 2, A = 14 (MBC:51). Mọi `cs` 13 lá theo **thứ tự
dây**: `cs[0..4]` = chi client ghi **"Chi 1"** (5 lá, mạnh nhất) · `cs[5..9]` = "Chi 2" · `cs[10..12]` = **"Chi 3"** (3 lá).
Client giữ ngược lại (lá `cs[i]` là lá `12 − i` của nó; `_chi1` = 3 lá đầu của nó = `cs[12..10]`) — BV:579-591, 2069-2080,
3680-3691. ⚠️ "Chi 3" là chi **3 lá**: client đánh số ngược cách nhiều người gọi ("chi đầu 3 lá").

### 5.2 `600` — chia (riêng từng ghế)

`{cmd:600, cs:[13 mã], lpi:[uid các ghế được chia]}`. Client (BV:516-691): đang `PLAYING` mà nhận `600` ⇒ `forceRefresh` (nối
lại, BM:134); ghế không có trong `lpi` ⇒ hàng chờ (BV:556-576); `cs` rỗng ⇒ người xem, ở `VIEWING` (BV:555, 698-719); `cs`
có ⇒ gỡ ẩn danh (BV:577). **Đồng hồ xếp bài cứng 60 s** — client không đọc thời gian nào trong `600` (BV:690). Chỉ người được
chia nhận `cs` của chính mình; người khác nhận `cs: []`.

### 5.3 Lệnh client gửi khi xếp

| Lệnh | Thân | Khi nào | Nguồn |
|---|---|---|---|
| `606` | `{cs}` | **sau mỗi lần đổi chỗ hai lá** (kéo thả) — không phải nhịp tim định kỳ như Go88 | BV:204-252 (gọi `sendUpdateBai`), 2068-2084 |
| `603` | `{cs}` | nút "Xếp xong"; **và tự gửi khi đồng hồ còn dưới 1 s** nếu nút còn hiện. Trước khi gửi, client **tự sắp lại thứ tự lá TRONG từng chi** (`sapXepBai`) — chi giữ nguyên tập lá, thứ tự trong chi đổi ⇒ server nhận mọi thứ tự trong chi (đã thấy chạy: B1) | BV:3671-3714, 2093-2181; 798-819 |
| `604` | `{}` | nút "Xếp lại" | BV:3716-3720 |
| `605` | `{cs}` | nút "Báo Binh" — chỉ hiện khi client tự thấy hand là Mậu Binh (§8); cũng qua `sapXepBai`. **Bị từ chối một lần là nút xám suốt ván** (`_daBaoBinh` chỉ xoá ở ván mới) | BV:3722-3748, 2939-2953, 3795-3802 |

### 5.4 Khung server gửi khi xếp

| Khung | Client làm | Nguồn |
|---|---|---|
| `{cmd:603, uid, iar:true}` | ghế khác: đánh dấu "đã xếp" (`_mauBinhSoBai`); **mình**: đóng lớp xếp, hiện nút Xếp lại | BM:136; BV:1099-1202, 2281-2298 |
| `{cmd:603, uid, iar:true, r:<rr>}` | **mình**: `r > 1` ⇒ hiện nhãn Mậu Binh, **ẩn nút Xếp lại** (khoá); `r == 1` ⇒ hiện "Binh Lủng", khoá. Ghế khác bỏ qua `r` | BV:1127-1169, 1198-1201, 2287 |
| `{cmd:603, uid, iar:false}` | ghế khác: về "đang xếp"; **mình**: mở lại lớp xếp | BV:2300-2336 |
| `{cmd:1, c:600}` | "Báo Binh không thành công!", ẩn nút Báo Binh, mở lại nút Xếp xong | BM:142-144 |
| `{cmd:1, mgs}` | lỗi khác: toast `mgs` | BM:145 |

Quyết định của server [TỰ ĐỊNH NGHĨA]: `603` dội cho **cả bàn**; `r` chỉ gửi cho **chính người báo binh** (khung riêng), người
khác nhận `603` không `r` — không lộ thông tin bài úp; **không bao giờ gửi `r:1` khi "Xếp xong"** (khoá người chơi khỏi Xếp lại).
`606` được nhận im lặng (không khung nào).

### 5.5 `602` — kết quả

```
{"cmd":602,"hb":false,"hsc":true,"hsh":true,"hsl":false,"ps":[
  {"uid":"1001","cs":[…13…],"gr":[[{"sc":1,"uid":"1002"},{"sc":3,"uid":"1003"}],[…],[…]],
   "psh":3,"psl":0,"rp":0,"tp":7,"mX":686,"m":500686},
  {"uid":"1004","cs":[…],"gr":[[{"sc":0,"uid":"1001"},…],…],"psh":0,"psl":0,"rp":-50,"tp":-50,"rr":1,"mX":-5000,"m":…}]}
```

| Ô | Client làm | Nguồn |
|---|---|---|
| `hsc` / `hsh` / `hsl` / `hb` | bật từng chặng hoạt cảnh: so 3 chi · "So Sập Hầm" · "So Sập Làng" · "So Binh" | BV:878-882, 951-1078 |
| `ps[].cs` | **lộ bài mọi ghế** ở đây (thứ tự dây) | BV:892-914 |
| `ps[].gr[c][k]` `{sc, uid}` | `gr[0]` = Chi 1, `gr[1]` = Chi 2, `gr[2]` = Chi 3; mỗi chi một ô cho mỗi ghế khác; client **chỉ cộng** `sc` của một chi thành bong bóng "+N Chi" — thứ tự ô không quan trọng | BV:931-946, 1453-1457, 1618-1622, 1779-1783, 1866-1882 |
| `psh`, `psl`, `rp`, `tp` | số chi của từng chặng; "Kết Quả" hiện `tp` | BV:919-925, 1957-2018 |
| `rr` | **có** ⇒ ghế không so chi: `1` "Binh Lủng" (bài xám), khác ⇒ nhãn Mậu Binh; **không có** ⇒ so chi | BV:926-930, 1208-1298 |
| `mX` | hiệu ứng "+N"/"−N" và thắng/thua | BV:915-916, 2043-2044 |
| `m` | tiền dưới tên ghế sau ván (`setMoney(_tempMoney)`) | BV:917-918, 2042 |

**Độ dài màn kết quả** (BV:948-1085): với `k` = số ghế không `rr`, `ni = 0,8 × (k − 1) + 2` giây; tổng = `hsc ? 3 × (ni + 3) : 0`
+ `hsh ? 3 : 0` + `hsl ? 3 : 0` + `hb ? 3 : 0` + 3 ("Kết Quả") + 1 (bảng) — rồi client tự `handlePendingPlayers`. Pha kết quả của
server phải dài ít nhất chừng đó trước khi gửi `204` / `607` kế.

`205` (`INGAME_UPDATE_MONEY`) **không có nhánh** trong bộ đọc của Binh (BM:49-152): đừng dựa vào nó. Tiền ghế chỉ đổi ở `202`,
`200`, `602`.

## 6. Nối lại, ngồi xem, rời bàn

- **Nối lại**: client mất socket ⇒ `forceRefresh` → đăng nhập lại → `cmd 100` có `lr` ⇒ `JoinRoom` (BM:52-59 → PK:312-320;
  **không có `lr`/`lg` ⇒ `forceLeaveRoom`**). Giữa lúc xếp: server gửi `202` có `re:true` + dòng của mình có `pS`/`cs`/`rr`
  (`reconnectLastGame`, BV:368-403). Trong pha kết quả: ảnh chụp chung của bàn — `gS 5`, `fi` + `rmT` còn lại, **không** `re` ⇒
  client hiện "đang xem" (`showViewTableMessage`, BM:94) rồi `finishThisGameBinh(fi, true)` (BM:102); số dưới tên theo `m` của
  dòng `202`, nên `m` phải là số dư sau quyết toán (probe B3, 2026-10-27: không có điều đó thì tiền dưới tên đứng ở số cũ).
- **Ngồi xem**: `202` `gS:4|5` không `re` ⇒ `showViewTableMessage`; `600` tới với `cs: []`; `602` cho xem bài và kết quả. Từ
  2026-11-02 (`MauBinhFrames.WatchSnapshot`) `202` cho người ngồi xuống / nối lại giữa lúc xếp có `rmT` (60 s còn lại: đồng hồ của
  trang chạy; trước đó `0` làm nó dừng) và `pS 3` cho ghế đã "Xếp xong" (603 mọi người đã được báo). **Vá client #22** (BM:85,
  BV:577): trang đang xem được bỏ che "Giấu Mặt" — thấy tên, và ở `602` thấy mặt bài từng tay (`setTextureWithCode` không làm gì
  khi còn che, BV:337-339).
- **Rời bàn**: đang chơi mà bấm rời ⇒ client **không gửi gì**, chỉ hẹn "Bạn sẽ rời phòng khi kết thúc ván." (PSP:103-112) và tự
  `leaveRoom` sau ván. Trả lời `[4,…]` đọc như Tiến Lên §3.2 — cùng câu từ chối byte-cho-byte "Bạn không thể rời phòng khi đang
  chơi" ⇒ `forceRefresh` (PK:323-342).

## 7. Chat, "Báo quây", thông báo

`102 {uid, mgs}` hiện bong bóng (BM:49; chặn khi ẩn danh BV:412-414). `106` có `mgs` ⇒ popup chung (BM:146-151).
`7 {message, t:3}` ⇒ toast; không chơi ⇒ rời bàn, đang chơi ⇒ rời sau ván (BM:60-63). `310` / `100` cập nhật số dư (BM:49-58).

## 8. Điều client TỰ tính (server phải khớp — đã đối chứng toàn bộ, `ClientOracleTests`)

- **Nhãn từng chi** lúc xếp và lúc lật bài: `getMark` của client (BV:2860-2863, 1436, 1601, 1762, 2865-2938). Server dùng đúng
  điểm đó để so (`RowMark`) ⇒ mũi tên không bao giờ cãi nhãn.
- **"Binh Lủng"** lúc xếp: `sosanhChi2vsChi1(chi giữa, chi 3) >= 0 && sosanhChi3vsChi2(chi 1, chi giữa) >= 0` ⇒ không lủng
  (BV:2954). Server chép nguyên (kể cả lỗi: K-Q-9 với K-Q-8 Mậu Thầu bị coi là hoà).
- **Nút Báo Binh**: `getMarkMauBinh` > 0 (BV:2551-2561, 2939-2953). Mã nội bộ của client ≠ mã dây:

| Client nội bộ | Bộ | `rr` trên dây (BV:1137, 1267) |
|---|---|---|
| 10 | 3 Sảnh | 2 |
| 11 | 3 Thùng | 3 |
| 12 | 6 Đôi | **4** |
| 16 | 5 Đôi 1 Xám | **5** |
| 13 | Đồng Hoa (13 lá cùng màu) | 8 (client in như 9) |
| 14 | Sảnh Rồng | 10 |
| — (client không bao giờ ra 15: lỗi chia không làm tròn BV:2469) | Sảnh Rồng Đồng Hoa | 11 — server tự nhận, client in nhãn theo `r` |
| — | Binh Lủng | 1 |

## 9. Bẫy "Go88 ≠ Sunwin"

1. `rr` 4/5 **đảo** so với Go88 (Go88: 4 = 5 đôi 1 xám).
2. Bảng thưởng chi: client Sunwin là 3/2/7/9/4/5 (`getSpecialCard` BV:3629-3636, khoá `binh_*+N` TXT:295-300) — Go88 đo 6/4/16/20/8/10.
3. `606` là "sau mỗi lần đổi lá", không phải nhịp tim mỗi 5 s; `604`/`605`/`606` là lệnh **lên**.
4. `205` không có tác dụng ở Binh Sunwin.
5. `cmd 5` của chủ bàn là sẵn sàng; bắt đầu là `698`.

## 10. Chưa biết / server tự chọn

**Phép thử client thật trên server giả** (`node e2e/probes/binh-run.mjs`, 2026-10-27, Chromium + bản build `Client/build/web-mobile`,
**cả hai bộ mã**: 6/6 lượt AS RECORDED, 32 hành vi): B1 sảnh → ngồi → `204`/`5`/`698`/`607` → `600` → `606`/`603`/`604`/`605` (hỏng
và được); B2 kết quả — thứ tự chặng đúng §5.5, **thời lượng đo 29,818 s / công thức 29,8 s** (3 người, sập hầm + sập làng) và
**7,003 s / 7 s** (chỉ So Binh); B3 nối lại giữa lúc xếp (`re`, `cs`, `pS`, `rr`, `rmT`) và trong pha kết quả (`fi`). Tự kiểm: 4 đột
biến của stub (`BINH_STUB_MUTATION`: `gS 3` lúc đang xếp ⇒ client về `WAITING`; `600` thứ tự ngược; `r:1` khi Xếp xong; thiếu `fi`)
đều làm đúng probe báo CHANGED.

| # | Điều | Đang chọn | Kiểm bằng |
|---|---|---|---|
| U1 | mã `gS` | 1 / 4 / 5 | ✅ phép thử B1–B3 (`gS 3` làm hỏng nối lại) |
| U2 | `T` của `607` | 7.000 ms [GO88] | — |
| U3 | hạn xếp bài của server | 60 s + 3 s ân hạn (client tự nộp ở < 1 s) | đồng hồ client đọc `rmT` khi nối lại ✅ (B3); tự nộp chưa đo |
| U4 | Đồng Hoa gửi 8 hay 9 | 8 (client in như nhau) | — |
| U5 | ai kích `607` | ≥ 2 ghế sẵn sàng (đề xuất, §4) | lead chốt trong `p6-framework` |
