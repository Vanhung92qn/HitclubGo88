# Hợp đồng dây — SUN RỒNG (gid 501, bundle `superdragonball`)
Ngày: 2026-11-05 · Trạng thái: 🟢 HIỆN HÀNH — hợp đồng giữa client `superdragonball` và server, đọc trực tiếp từ mã client, prefab và ảnh hướng dẫn; chủ dự án duyệt theo đề xuất 2026-11-05 (cả chữ §9; `THIET-KE-SUN-RONG.md` §13).

Thiết kế server: `THIET-KE-SUN-RONG.md`. Cổng: `HOP-DONG-DUAL.md` (zone `XGame` đi chung chỗ Dual, `THIET-KE-AVIATOR.md` §4).
Không phải Dragon Ball (gid 219, Mini Slot, `HOP-DONG-MINI-SLOT.md`).

Mục lục: 1 Nguồn và ký hiệu · 2 Kết nối · 3 Vòng đời ván như client thấy · 4 Lệnh lên · 5 Khung xuống · 6 Bánh xe ·
7 Luật gốc từ ảnh hướng dẫn · 8 Bẫy của client · 9 Lời từ chối và thông báo · 10 Khung không dùng · 11 Vá client

## 1. Nguồn và ký hiệu

Mọi đường dẫn tính từ `C:\SourceCode\Client\assets\superdragonball\_restored_scripts\` (r001, trừ chỗ ghi r000).

| Ký hiệu | Tệp | | Ký hiệu | Tệp |
|---|---|---|---|---|
| NH | `SDBNetworkHandler.ts` | | LS | `SDBLastSoiCau.ts` |
| VC | `SDBViewController.ts` | | SP | `SDBSessionPopup.ts` |
| SM | `SpinMachineCmp.ts` | | JM | `Jackpot_SlotMachineCmp.ts` |
| BB | `SDBBetButton.ts` | | JI | `Jackpot_SlotMachineItemView.ts` |
| CC | `SDBChatController.ts` | | JH | `r000/SDBJackpotHistoryView.ts` |
| CI | `SDBChatItem.ts` | | JHI | `r000/SDBJackpotHistoryItemView.ts` |
| UO | `SDBUserOnlinePopup.ts` | | UOI | `SDBUserOnlinePopupItem.ts` |
| RV | `SDBBetRankView.ts` | | RI | `SDBBetRankItemView.ts` |
| HV | `SDBBetHistoryView.ts` | | HI | `SDBBetHistoryItemView.ts` |
| RF | `SDBReconnectFlowHandler.ts` | | AH | `SDBAnimHandler.ts` |

Ngoài bundle: GCM = `base/_restored_scripts/r000/GameConfigManager.ts`, DEF = `base/_restored_scripts/r000/Define.ts`,
BEC = `lobby/_restored_scripts/r002/BEConfigLoaderView.ts`, LVC = `lobby/_restored_scripts/r002/LobbyViewController.ts`,
JIV = `base/_restored_scripts/r001/JackpotItemView.ts`.

Giá trị đọc từ prefab `assets/superdragonball/data/prefabs/prefab_sdb_landscape.prefab` (và `…_portrait.prefab`, cùng số trừ chỗ
ghi), đọc bằng script, không có dòng: kim `kim` ở `(0, 340)` ngay trên tâm bánh xe; 38 chốt `point_1..38` cách nhau 9,4737° từ 0°;
`anim_index_hard = 0`; 7 nút cược `entry_name` = `YELLOW, PINK, RED, PURPLE, BLUE, GREEN, WHITE`, không nút nào có `lbl_user`; soi cầu
nhỏ 12 ô (ảnh mặc định `sc_white.png`); bảng phiên 108 ô (ảnh mặc định `sc_blue.png`); bảng xếp hạng 10 dòng; lịch sử cược 6 dòng
một trang; lịch sử hũ 5 dòng, chi tiết 25 người; danh sách người chơi 12 người (dọc: 9).

Luật lấy từ ảnh `assets/superdragonball/data/sprites/big/hd_sdb.png` (chữ trắng trên nền trong suốt: ghép lên nền tối mới đọc được).
Không có bắt gói của game này: mọi hình dạng dưới đây là **cái client đọc và gửi**. Chỗ client không đọc thì không gửi.

## 2. Kết nối

| Việc | Client làm gì | Nguồn |
|---|---|---|
| Địa chỉ | `new WebSocket(GameConfigManager.getDBWSURL())` = `sdbWsURL`, mặc định `""` | VC:204-207; NH:65; GCM:78, 284-286 |
| Ghi đè từ get-bid | **Có**: `config.dragon_ball_ws_url` ghi `sdbWsURL` | BEC:413-416 |
| `?token=` | **Có**: `setSocketTokens` gắn `wsToken` vào `sdbWsURL` | LVC:1392-1406 (dòng 1401) |
| Server hôm nay | get-bid gửi `wss://<origin>/ws/dragonball`, đường này **không ai phục vụ** | `Platform.Api/ClientConfig/ClientConfigEndpoints.cs:212`; `Platform.GameHost/Realtime/RealtimeEndpoints.cs:23-24` |
| Zone / plugin | `"XGame"` / `"DragonWheelPlugin"` | NH:253-255 |
| LogIn | `[1,"XGame",username,password,{info,signature,pid:4,subi:true,slom:false}]` ngay khi mở | NH:69-73 |
| Kết quả LogIn | `[1,true]` (`n[1]` truthy): gửi `1950` nếu game đang mở, bắt đầu kiểm kết nối | NH:171-173; VC:729-734 |
| Ping | `[7,"Simms",n,0]` (zone **"Simms"**); chờ `[6,id]`; 5 s một ping, thiếu trả lời 3 s thì nối lại socket mới | NH:113-117, 183-185; RF:67-86 |
| LogOut | `[2,…,R]`: `R = 4` "đăng nhập nơi khác", khác "bị đẩy ra"; 1 s sau đóng game | NH:175-178; RF:92-100 |
| Lệnh | `[6,"XGame","DragonWheelPlugin",{cmd,…}]`, không có gid | NH:97-111, 210-245 |
| Khung ra | `[5,{cmd,…}]`; `gid` không đọc, gửi kèm vô hại (khung cổng Dual) | NH:165-207 |
| Mã hoá | JSON text: `JSON.stringify`, `JSON.parse` | NH:144, 166 |

- `[1,"XGame",…]` đã về zone Dual từ đợt Aviator (`Platform.GameHost/Realtime/SocketSession.cs:318-323`); ping do `SocketConnection`
  tự trả, mọi zone. Sun Rồng **không** cần sửa `Realtime/**`.
- ⇒ **Không cần vá socket client.** Đổi một dòng get-bid thành `origin.Wss("/ws/dual")` là client mở `/ws/dual?token=…` (§11).
- Một người có thể cùng lúc giữ socket Dual của Xóc Đĩa Tứ Linh / Bầu Cua Lộc Thú và socket Sun Rồng: màn dual đặt Sun Rồng cạnh hai
  game đó (VC:853-858; DEF:1257 `NON_GAME_LIVE_ID`). Cổng cho tối đa 16 socket một login (`SocketRegistry.cs:32`).
- Tab bị ẩn: client gửi `1951`; hiện lại: gửi `1950` (VC:735-749). Thoát game: `1951` rồi đóng socket (VC:208-224, 818-828).

## 3. Vòng đời ván như client thấy

Client **tự đếm** thời gian cược; server chỉ báo mở ván, lúc quay, và kết quả.

| Bước | Khung | Client làm gì | Nguồn |
|---|---|---|---|
| Mở ván | `1955 {sessionId, timeBetCountdown, jackpotAmount}` | Nhãn `#sessionId`, đặt lại nút cược, đếm `timeBetCountdown` giây, bật "Đặt lại"/"X2" nếu có cược ván trước | VC:497-514, 601-620 |
| Đang cược | `1957` (tổng cửa), `1952` (cược của mình) | Cập nhật tổng từng cửa và tiền mình đặt | VC:430-444, 464-478 |
| Hết giờ | — | Đếm tới 0: "Chờ kết quả!"; từ đó tự chặn cược bằng "Ngưng đặt cược" | VC:615-619, 971, 975 |
| Bắt đầu quay | `1962 {resultIndex, anim}` | Ẩn đồng hồ, **1 s sau** quay bánh xe tới ô `resultIndex` và quay slot hũ; 21 s sau phát tiếng vuốt rồng nếu còn quay | VC:479-496 |
| Bánh xe dừng | — | 27 s sau khi quay (anim 1–9), 24,5 s (anim ≥ 10: dừng sớm rồi trườn 2 s) | SM:55, 157-216 |
| Kết quả | `1956 {…}` | Số dư, soi cầu, tô nút thắng "+tiền", dừng slot hũ, hoạt cảnh rồng theo màu; ván nổ hũ: chữ tiền hũ 16,7 s | VC:632-681, 1047-1060 |
| Ván kế | `1955` | — | |

🔴 `1962` mang **ô kết quả** và là khung đầu tiên client biết kết quả ⇒ chỉ gửi **sau khi** ván đã đóng cược trong DB. Viên slot hũ
(`jackpotResultRaw`) chỉ đi trong `1956`.

## 4. Lệnh lên (`[6,"XGame","DragonWheelPlugin",{…}]`)

| cmd | Thân | Nghĩa | Trả lời client đợi | Nguồn |
|---|---|---|---|---|
| 1950 | `{}` | Vào phòng | `[5,{cmd:1950,…}]` ảnh chụp (§5.1) | NH:97-103 |
| 1951 | `{}` | Rời phòng | Không: client không nghe (`ON_SDB_UNSUBCRIBE_INFO` không ai `on`) | NH:105-111; grep |
| 1952 | `{b, eid, sid}` | Cược `b` xu vào màu `eid` (**chuỗi**: `"RED"`…) của phiên `sid` | `1952` hoặc `1` | NH:219-227; BB:191-194; VC:970-972 |
| 1953 | `{bs:[{b, eid}], sid}` | "Đặt lại" (×1) / "X2" (×2) cược ván trước | `1952` (client bỏ qua thân `1953`) hoặc `1` | NH:229-236; VC:728, 973-991 |
| 1954 | `{limit:6, skip}` | Lịch sử cược | `1954` | HV:74-84 |
| 1958 | `{mgs}` | Chat | `1958` phát cả phòng | CC:130-136 |
| 1959 | `{}` | Lịch sử chat, client hỏi sau mỗi `1950` | `1959` | CC:138-143; VC:710 |
| 1960 | `{t:"BET"}` | Bảng xếp hạng | `1960` | NH:210-217 |
| 1963 | `{limit:5, skip}` | Lịch sử hũ | `1963` | JH:112-121 |
| 1968 | `{limit, skip}` | Người trong phòng; `limit` = 12 (dọc: 9) | `1968` | UO:70-79 |

- Mức chip (cửa sổ đơn): `1K 5K 10K 100K 500K 1M 5M 10M 50M` (VC:956-962). Ở màn dual: chip lấy từ `coins` của `1950` (VC:715 →
  `DualViewController.setChip` → `ChipPanel.initChipPanel`). Client tự chặn khi tiền chip > số dư ("Không đủ tiền để cược!", VC:971).
- "Đặt lại"/"X2": client nhớ cược của mình ở ván trước theo từng nút (VC:660-663), gửi **một** `1953` với mọi màu > 0, đã nhân 1 hoặc 2,
  tự kiểm tổng ≤ số dư (VC:973-991). Nút chỉ bật khi ván mới bắt đầu mà ván trước có cược (VC:499), xám lại ngay khi gửi.
- **Không có đặt cược tự động.** `SDBAutoOrderCmp` (AO:27-41) chỉ đổi cha các node con cho đúng lớp vẽ; không gửi gì.
- Client không bao giờ gửi `1955–1957`, `1961`, `1962`, `1964–1967`, `1969` (grep `send(` trong bundle).

## 5. Khung xuống (`[5,{cmd,…}]`)

Tên ô chép đúng từng ký tự. Dòng "bắt buộc" là ô làm client ném lỗi nếu thiếu.

### 5.1 `1950` — ảnh chụp phòng (VC:530-600, 706-716)

| Ô | Nghĩa | Ghi chú |
|---|---|---|
| `sessionId` | Số phiên | Nhãn `#sessionId`; client gửi lại trong `sid` của `1952`/`1953` |
| `status` | `"RESULTING"` (đang quay), `"ENDED"` (đã có kết quả, chờ ván kế), chữ khác = đang cược / chờ | VC:565-599 |
| `timeBetCountdown` | Giây cược còn lại; `0` khi không cược | `> 0` ⇒ đếm; `RESULTING` chỉ được hiểu khi đúng `0` (VC:567) |
| `odds` | **Bắt buộc** `[{name, rate}]` × 7 | Nhãn nút "1 : rate" (BB:92-94) |
| `bs` | **Bắt buộc** `[{eid, uC, v}]`: tổng cược mỗi màu | `uC` không vẽ (không nút nào có `lbl_user`) |
| `b` | **Bắt buộc** `[{eid, v}]`: cược của mình ván này | VC:445-458 |
| `htr` | **Bắt buộc** `[{result, sessionId, st}]`, cũ trước mới sau | **≥ 12 phần tử và ≠ 108** (§8) |
| `jackpotAmount` | Số hũ | Tuỳ chọn ở đây |
| `resultIndex`, `anim`, `second` | `RESULTING`: ô, kiểu dừng, giây quay còn lại | `second ≤ 2` ⇒ đặt ngay vào ô (SM:218-227) |
| `jackpotResultRaw` | `RESULTING`: chỉ cần khác null để slot hũ quay; `ENDED`: 3 viên `"RED,WHITE,GREEN"` | VC:575-588 |
| `lastResultIndex`, `lastJackpotResultRaw` | Các trạng thái khác: kết quả ván trước để bánh xe và slot đứng đúng chỗ | VC:591-598 |
| `coins` | **Bắt buộc ở màn dual**: mảng mức chip | VC:709, 715 |
| `version` | **Bắt buộc**: một object; `{version:"1.0.2"}` | Thiếu ⇒ TypeError (VC:1022-1024); khác `"1.0.2"` ⇒ màn "cập nhật bản mới" (VC:64, 1025-1029) |

`anim` của mọi nhánh (`n.anim || 1`, VC:566) là kiểu dừng của **ô đang hiện**: gửi đúng `anim` của ván có `resultIndex` /
`lastResultIndex` đó để bánh xe đứng y như lúc nó dừng.

### 5.2 Nhịp ván

| cmd | Thân | Khi nào | Nguồn |
|---|---|---|---|
| 1955 | `{sessionId, timeBetCountdown, jackpotAmount}` | Mở ván | VC:497-514 |
| 1957 | `{bs:[{eid, v}], uC}` (`jackpotAmount` tuỳ chọn) | Trong lúc cược, khi tổng đổi | VC:464-478 |
| 1962 | `{resultIndex, anim}` | **Sau COMMIT đóng cược**; client quay 1 s sau | VC:479-496 |
| 1956 | `{wns, result, sessionId, startTime, jackpotResultRaw, jackpotAmount, jackpot}` | Lúc bánh xe dừng, sau COMMIT quyết toán | VC:632-681 |

`1956` chi tiết:

| Ô | Nghĩa |
|---|---|
| `result` | **Bắt buộc**: màu thắng `"RED"`… — tô nút, soi cầu, da rồng (`toLowerCase`, AH:105-113) |
| `wns` | **Bắt buộc** mảng `[{uid, wm, m, jW}]`; client chỉ đọc dòng `uid == uid của mình`: cộng `wm`, lấy `m` làm số dư, `jW` khi ván nổ |
| `wm` | Tiền về của mình = cược màu thắng × tỷ lệ (gồm vốn) **+ `jW`**; nút thắng hiện `wm − jW` (VC:646-651, 671). Cùng nghĩa `wm` của khung trả tiền Bầu Cua / Rồng Hổ (gồm vốn, ≥ 0), khác `wm` ròng có dấu của lịch sử (`HOP-DONG-BAU-CUA.md:194-195`, `HOP-DONG-RONG-HO.md:191, 208`) |
| `m` | Số dư sau quyết toán (đã gồm tiền hũ) |
| `jackpotResultRaw` | 3 viên, cách dấu phẩy; ván nổ ⇒ dừng ngay (`stopImmediately`), ván thường ⇒ dừng lần lượt 0 / 0,3 / 0,6 s (JM:41-70) |
| `jackpotAmount` | **Bắt buộc**: số hũ sau ván — thiếu thì đồng hồ hũ vẽ `NaN` (VC:679; JIV:39-60) |
| `jackpot` | `true` ⇒ hoạt cảnh nổ hũ, chữ tiền hũ của mình 16,7 s (VC:678, 1047-1060) |
| `sessionId`, `startTime` | Vào soi cầu; `startTime` không vẽ |

### 5.3 Tiền của chính mình (chỉ gửi đúng người)

| cmd | Thân | Nguồn |
|---|---|---|
| 1952 | `{bs:[{eid, b}], m}`: `b` là **tổng** cược của mình ở màu đó ván này (gán, không cộng), `m` số dư sau cược; `m = -1` ⇒ không đổi nhãn tiền. Thiếu `m` ⇒ nhãn `$NaN` | VC:430-444; BB:196-203 |
| 1964 | `{msg, m}` (`jackpotAmount` tuỳ chọn): dòng nổi `msg`, đặt số dư `m` | VC:717-727 |

🔴 `1952` chỉ trả lời người gửi: client ghi đè số dư theo `m` không kiểm `uid`.

### 5.4 Trang truy vấn

| cmd | Thân | Nguồn |
|---|---|---|
| 1954 | `{count, items:[{sid, rs, et, wm, bs:[{eid, b}]}]}`. `rs` màu thắng; `et` giờ (mili giây); `wm` **ròng có dấu** (thua âm: client tự thêm "-", `formatNumber` bỏ dấu); `bs` chỉ dòng `b > 0` được vẽ; `count` tính số trang (`count / 6`) | VC:398-429; HI:41-61; `base/…/r003/StringUtils.ts:92-101` |
| 1960 | `{t:"BET", d:[{r, dn, m}]}`: phải có `t:"BET"`; 10 dòng; `r ≤ 3` vẽ huy hiệu. Cột của bảng: "Hạng / Tên Tài Khoản / **Tiền Thắng**" ⇒ `m` là tiền thắng ròng trong ngày | VC:682-686; RV:42-63; RI:37-44; `prefab_sdb_landscape.prefab` `popup/rank_node/popup_1/tienthang_title` |
| 1963 | `{count, items:[{jackpotValue, T, jackpotResult, sid, wns:[{wm, dn, bA}]}]}`: `T` mili giây; `jackpotResult` 3 viên, client vẽ cả ba bằng viên đầu; `wns` tối đa 25 dòng | JH:123-162; JHI:68-86 |
| 1968 | `{ps:[{dn, uid, m, a, tB}]}`: `a` phải khớp `/avatar[_-]?(\d+)/i` (không khớp là TypeError); `tB` hạng (≤ 3 huy hiệu, > 3 số, 0 không vẽ); `ps` rỗng ⇒ client lùi trang, không mở | UO:81-94; UOI:66-75 |
| 1959 | `{d:[{dn, mgs, t?}]}`: dòng `t:"TIP"` là thông báo tip (không dùng) | CC:54-78 |

### 5.5 Chat (`1958 {dn, mgs}`) — CC:80-93; CI:56-74

- Client tự chặn: dòng ≥ 75 ký tự ("Không được chat quá dài"), số dư < 20.000 ("Số dư của bạn phải trên 20.000 để có thể chat")
  (CC:118-128).
- `dn` có `"[TOP"` hoặc là tên mình ⇒ chữ vàng; tên có `#` dài ≥ 20 ký tự bị rút gọn.

### 5.6 Hệ thống

| cmd | Thân | Nguồn |
|---|---|---|
| 1 | `{mgs}`: **bắt buộc** `mgs` (thiếu ⇒ TypeError). `"Cược không hợp lệ"` bị **giấu**; `"Bạn không thể spam chat"` vào khung chat; chữ khác ⇒ dòng nổi | VC:701-705 |
| 1967 | `{uC}`: số người chơi, nhãn cạnh nút người chơi | VC:459-463 |

## 6. Bánh xe

### 6.1 Ô → màu

`resultIndex = k` (0..37) là ô thứ k **theo chiều kim đồng hồ** tính từ kim. Đo bằng script trên `wheel.png` (626×626, 38 cung 9,4737°,
lấy mẫu ba bán kính) và đối chiếu prefab (bánh xe không lật, không xoay sẵn; chốt `point_1` ở 0°):

| k | 0 | 1 | 2 | 3 | 4 | 5 | 6 | 7 | 8 | 9 | 10 | 11 | 12 | 13 | 14 | 15 | 16 | 17 | 18 |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| màu | YELLOW | WHITE | GREEN | PURPLE | WHITE | BLUE | WHITE | GREEN | WHITE | RED | WHITE | GREEN | WHITE | BLUE | WHITE | PURPLE | WHITE | GREEN | WHITE |

| k | 19 | 20 | 21 | 22 | 23 | 24 | 25 | 26 | 27 | 28 | 29 | 30 | 31 | 32 | 33 | 34 | 35 | 36 | 37 |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| màu | PINK | WHITE | GREEN | WHITE | BLUE | WHITE | GREEN | WHITE | PURPLE | WHITE | GREEN | WHITE | RED | WHITE | GREEN | WHITE | BLUE | WHITE | GREEN |

Đếm: Vàng 1 · Hồng 1 · Đỏ 2 · Tím 3 · Lam 4 · Lục 9 · Trắng 18 = 38, **khớp cột "tỷ lệ xuất hiện" của ảnh hướng dẫn** (§7).

Vì sao `k` là ô thứ k: góc bánh xe lúc dừng là `−(9,4737 × (37 − k) + lệch(anim))` (SM:280-294, cùng kết quả với SM:157-216),
`node.angle` dương là ngược chiều kim đồng hồ ⇒ dưới kim là điểm `9,4737 × (k + 1) − lệch(anim)` của ảnh gốc, nằm trong ô k khi
`0 < lệch ≤ 9,4737°`. Ô vẽ sáng (`highLightResultAnim`, góc `5 − lệch`, SM:273-278) luôn trùng ô k.

### 6.2 `anim` — kiểu dừng (chỉ là hình)

`lệch(anim) = getBeginOffset + getAfterOffset` (SM:296-314). Vị trí kim trong ô k, tính từ mép trái ô:

| anim | 1–9 | 10–13 | 14 | 15 | 16–19 | ≥ 20 |
|---|---|---|---|---|---|---|
| Kim cách mép trái | 5,0° → 0,6° | 4,5° → 1,1° | **0°** (đúng chốt) | **−2,2°** (ô k − 1) | 0,5° → 8,5° | âm (ô k + 1) |
| Cách quay | quay thẳng 27 s | chậm lại sớm rồi trườn tiếp 2 s, tổng 24,5 s | | | vượt qua chốt rồi quay ngược về 2 s, tổng 24,5 s; kim đảo chiều từ 18 | |

Ở 14 và 15 kim bị chốt đẩy lệch vào ô k (SM:129-140), nhưng mũi kim nằm ngay trên chốt. Server chỉ dùng **1–13 và 16–19** (đề xuất,
`THIET-KE-SUN-RONG.md` §3.4); thêm 14, 15 chỉ khi xem trên client thấy đúng ô.

### 6.3 Slot hũ (3 viên)

Ba cột, mỗi cột một viên trong 7 màu (JM:41-70; JI:66-72 tên `whi gre blu pin red yl pur`). Quay cùng bánh xe từ `1962`, dừng ở `1956`.

## 7. Luật gốc từ ảnh hướng dẫn (`hd_sdb.png`)

**Trả thưởng** (bảng nguyên văn):

| Màu ngọc | Tỷ lệ xuất hiện | Tỷ lệ trả thưởng |
|---|---|---|
| Vàng | 1/38 | 1:36 |
| Hồng | 1/38 | 1:36 |
| Đỏ | 2/38 | 1:18 |
| Tím | 3/38 | 1:12 |
| Lam | 4/38 | 1:9 |
| Lục | 9/38 | 1:4 |
| Trắng | 18/38 | 1:2 |

"1:N" là **trả N lần cược, gồm vốn**: mọi màu có kỳ vọng `số ô × N / 38 = 36/38` (RTP 94,74 %). Đọc là "N lần lãi cộng vốn" thì
Lục trả 45/38, Trắng 54/38 — không thể là luật. Nhãn nút do server gửi (`odds`, §5.1).

**Giới thiệu:** "Mỗi phiên Rồng thần sẽ hoá thân bất kỳ vào 1 trong 7 viên ngọc rồng … Người chơi sẽ dự đoán Bánh xe Long Nguyên
dừng ở ô màu gì để cược vào ngọc rồng màu đó."

**Luật nổ hũ:** "Hũ rồng là một mini slot … hoạt động đồng thời với bánh xe Long Nguyên. Nếu 3 viên ngọc trên slot trùng nhau và trùng
với màu trên bánh xe Long Nguyên khi dừng thì hũ rồng sẽ nổ."

**Cách tính thưởng hũ:** "Thưởng hũ = Cược của bạn ở cửa nổ / TỔNG CƯỢC của cửa nổ × Số tiền hũ khi nổ." — đúng luật chia của
`THIET-KE-HU.md` §5 (Mô hình A bản 2).

**Cách chơi:** "Chọn màu ngọc muốn đặt cược. LƯU Ý: đã chọn thì không thể hoàn tác"; "Đặt lại: lặp lại đặt cược trước đó"; "Đặt X2:
nhân đôi mức cược trước đó".

## 8. Bẫy của client (server phải tránh)

| Bẫy | Hậu quả | Server làm |
|---|---|---|
| `htr` < 12 phần tử: `SDBLastSoiCau.initCau` đọc `t[i].result` với `i` âm (LS:54-56) | TypeError giữa `1950`: không đặt bánh xe, không số hũ, không chip màn dual | Không đệm được (ô trống hiện thành kết quả Trắng/Lam giả, §8.1) ⇒ vá client (Q8): nhánh client `sunrong/client` `861c4f53`, `VA-CLIENT.md` — chưa phát hành thì chờ đủ 12 ván |
| `htr` đúng 108 phần tử: vòng lặp bắt đầu ở `−1` (VC:552) | TypeError | Không bao giờ gửi đúng 108 (gửi ≤ 107 hoặc 109) |
| Kết quả đầu tiên khi `htr` rỗng: `SDBSessionPopup.updateCau` đọc `resultList[length − 2]` (SP:159) | TypeError giữa `1956`: không tô nút, không dừng slot hũ (số dư vẫn cập nhật, VC:652) | Như dòng đầu (cùng bản vá) |
| `1956` thiếu `jackpotAmount` | Đồng hồ hũ `$ NaN` | Luôn gửi |
| `1950` thiếu `version` (object) | TypeError, màn dual mất chip | `{version:"1.0.2"}` |
| `1952` thiếu `m` | Nhãn `$NaN`, số dư phía client hỏng | Luôn gửi `m` |
| `1` thiếu `mgs` | TypeError | Luôn gửi |
| `a` trong `1968` không chứa `avatar_NN` | TypeError, danh sách không mở | `Avatars.UrlFor` (`/rs/static/avatar/avatar_NN.png`) |
| Mọi khung có `n[1]` null | TypeError ở `s.cmd` (NH:169) | Không bao giờ |

### 8.1 Vì sao không đệm `htr`

Phần tử `{result:""}` không khớp `case` nào nên ô giữ ảnh mặc định của prefab: soi cầu nhỏ `sc_white.png`, bảng phiên `sc_blue.png`.
Người chơi sẽ thấy các kết quả Trắng / Lam chưa từng có. Đó là bịa lịch sử.

## 9. Lời từ chối và thông báo (`{cmd:1,mgs}` / `1964`) — chủ dự án duyệt 2026-11-05 (Q7)

| Tình huống | Chữ | Ghi chú |
|---|---|---|
| Cược sau khi đóng | "Ngưng đặt cược" | Chữ chính client dùng (VC:971) |
| Thiếu tiền | "Không đủ tiền để cược!" | Chữ của client (VC:971) |
| Dưới mức / vượt trần màu / lô "Đặt lại" vượt trần | "Mức cược không hợp lệ" | |
| `eid` lạ, `sid` không phải phiên đang cược, thân hỏng | "Cược không hợp lệ" | Client **giấu** chữ này (VC:704): giữ đúng hành vi gốc cho lệnh lạc phiên |
| Quá nhịp cược | "Thao tác quá nhanh, vui lòng thử lại." | Chữ các game khác |
| Chat quá nhịp | "Bạn không thể spam chat" | Client đưa vào khung chat (VC:704) |
| Ván bị huỷ (`1964`) | "Phiên bị huỷ, đã hoàn cược" | Kèm `m` sau hoàn |
| Game đóng công tắc | "Sun Rồng đang bảo trì, vui lòng quay lại sau" | Client này không có màn bảo trì |
| Kết quả không rõ (DB chậm) | "Hệ thống bận, vui lòng thử lại" | Không bao giờ nói "thất bại" khi chưa rõ |
| Đăng nhập gửi lệnh đã hết | "Phiên đăng nhập đã hết hạn. Vui lòng đăng nhập lại." | **Đề xuất của làn** (chữ chung của nền tảng, như Aviator); §9 chưa có dòng này, chủ dự án đổi được |

## 10. Khung không dùng

- `100` (USER_INFO): sảnh đã đặt số dư, tên, uid; `1952`, `1956`, `1964` mang `m`. Không gửi (luật L7 của cổng Dual).
- `10000` (JACKPOT_IN_GAME_DUAL): client gọi `onLobbyUpdateJackpot() {}` rỗng (VC:917). Không gửi.
- `1969` (VERSION): không gửi; `1950` đã có `version`.
- `1965` (SESSION_ANALYTIC), `1961` (SEND_TIP): không ai trong bundle nghe / gửi.
- `1951`: không trả lời.

## 11. Vá client

- **Socket: không vá.** Server đổi `DragonBallWsUrl` thành `/ws/dual` (`ClientConfigEndpoints.cs:212`) và sửa bài vàng get-bid
  (`BootRouteGoldenTests.cs:56`). Kiểm trên client thật: socket mở `/ws/dual?token=…`, khung đầu `[1,"XGame",…]`.
- **Lịch sử ngắn (Q8, chủ dự án chọn vá 2026-11-05):** hai chỗ, kỹ thuật, người chơi không thấy khác khi lịch sử đủ dài:
  `SDBLastSoiCau.initCau`/`updateCau` ẩn ô không có kết quả; `SDBSessionPopup.updateCau` bỏ qua khi danh sách < 2. Nhánh client
  `sunrong/client`, số vá lead cấp, ghi `VA-CLIENT.md`.
