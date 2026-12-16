# Hợp đồng dây — Xóc Đĩa: Tứ Linh (gid 14, bundle `xocdiatulinh`, §1–§10) và thường (gid 9, bundle `xocdia`, §11)

> Giao thức client↔server. Mọi `file:dòng` trỏ mã client dưới `C:\SourceCode\Client`. Thiết kế: `docs/THIET-KE-XOC-DIA.md`;
> dữ kiện cổng Dual dùng chung: `docs/lich-su/DUAL-GATEWAY-RECON.md`. 🔴 Các ô đánh dấu **(xác minh khi wiring B)** là tên trường khung
> hiển thị lấy từ trinh sát, sẽ đọc lại từng dòng khi viết người kể/người lái ở Giai đoạn B. Phần TIỀN (cược, cửa, tỷ lệ,
> quyết toán) đã kiểm và chốt.

## 1. Mở game và cấu hình

- gid **14** (`GameID.XOCDIA_TULINH`, Define.ts:358); bản MD5 `XOCDIA_TULINH_MD5=14000` (:359). Khung dual `isDual=true`
  (GameInfo.ts:104). Biểu tượng sảnh `ico-game-pack/data/prefabs/ico_xocdia-tulinh.prefab`. Prefab `data/prefabs/prefab_xdtl`.
- 4 phòng (plugin, GameView.ts:2564-2567): `SD_HoangKimLongPlugin`, `SD_HoaChuTuocPlugin`, `SD_HaiHuyenVuPlugin`,
  `SD_PhongBachHoPlugin`; plugin danh sách bàn `ShakeDiskPlugin` (NetworkHandler.ts:98). Cấu hình per-phòng: THIET-KE §4.13.
- `availableGames` của client phải có gid 14 (cấu hình backend). Cổng mở ở trạng thái game ĐÓNG tới khi chủ dự án
  `worker game-switch 14 open`.

## 2. REST

Chưa xác định endpoint REST riêng (Sicbo cc30 có `/cc30/`; Dual có thể chỉ dùng socket + api100 chung). **(xác minh khi wiring B)** —
đọc có popup nào gọi REST (getTablePlayers, lịch sử…) hay tất cả qua socket. Cấu hình URL qua get-bid/ClientConfigEndpoints
(khoá `ws_dual`).

## 3. Vận chuyển (socket)

### 3.1 Kết nối
WebSocket thô tới `GameConfigManager.DualWSURL` (khoá `ws_dual`) — DualSocket.ts:47. **Dùng chung với Bầu Cua gid 16** (cổng
Dual, THIET-KE §7). Khi mở: `login()` (DualSocket.ts:47-51).

### 3.2 Bắt tay (LogIn)
`[LogIn_Type(1), "ShakeDisk", username, password, {info, signature, pid:4, subi:true, slom:false}]` (DualSocket.ts:66-76).
- Auth = **wsToken + signature** (`info=loginInfo`, `signature`). 🔴 `password` (index[3]) **KHÔNG đọc, KHÔNG log** (R14).
- `LogIn_Response(1)`: `message[1]` truthy = thành công ⇒ `isConnected=true`, `ON_XDTL_LOGGED_IN` (NetworkHandler.ts:173-181);
  thất bại: `message[5]` = chữ lỗi (DualSocket.ts:88-90). Khung từ chối/thành công dùng chữ như zone MiniGame (THIET-KE §7, lead #6).

### 3.3 Phong bì (envelope)
Mảng JSON. **Gửi:** `[type, zone, room, {cmd, ...}]`. **Nhận:** `msg[0]=type`, `msg[1]=dict`, `dict.cmd`, `dict.gid`
(NetworkHandler.ts:160-165). Mã hoá: MessagePack (mặc định) + JSON. Zone game = `"ShakeDisk"`; type cược/lệnh = `ZonePlugin_Type(6)`.
🔴 **Khung VÀO không mang `gid`** (SELF_BET `{cmd,eid,v}`) — cổng suy gid từ (zone, plugin) đăng ký (THIET-KE §7.4).
Khung RA: server gắn `dict["gid"]=14`, client bỏ nếu `gid!=14` (NetworkHandler.ts:166-168).

### 3.4 Ping
`[Ping_Type(7), "Simms", n+1, 0]` — zone ping là `"Simms"` (KHÁC "ShakeDisk") (DualSocket.ts:40-42). `Ping_Response(6)` →
`DualReconnectFlowHandler.checkConnection`.

Enum (Define.ts): `MessageRequest`: LogIn=1, LogOut=2, JoinRoom=3, LeaveRoom=4, RoomPlugin=5, **ZonePlugin=6**, Ping=7.
`MessageResponse`: LogIn=1, LogOut=2, JoinRoom=3, LeaveRoom=4, **Extension=5**, Ping=6.

## 4. Lệnh client gửi (trong `dict` của khung `ZonePlugin_Type(6)`, zone "ShakeDisk")

| cmd | room | payload | ý nghĩa | file:dòng |
|---|---|---|---|---|
| **SELF_BET=900** | phòng | `{eid, v}` | 🔴 cược **1 chip, `v` = SỐ CỘNG THÊM** (chip đang chọn) — KHÔNG phải tổng | NetworkHandler:66-77; GameView:1434-1438 |
| **BET_MULTI** | phòng | `{bs:[{eid, b}]}` | đặt lại/x2: `b` = số cộng thêm mỗi cửa | NetworkHandler:79-85; GameView:1448-1473 |
| SUBSCRIBE_INFO=1950 | `ShakeDiskPlugin` | `{}` | lấy danh sách bàn | NetworkHandler:95-101 |
| SUBSCRIBE_INFO=1950 | phòng | `{}` | vào bàn (join) | NetworkHandler:103-109 |
| UNSUBSCRIBE_INFO=1951 | phòng | `{}` | rời bàn | NetworkHandler:111-116 |
| INGAME_USER_CHAT=102 | phòng | `{mgs}` | chat (🔴 cần số dư ≥ 20.000; ô chat tối đa 200 ký tự — prefab_xdtl EditBox `_maxLength`; từ nào > 10 ký tự ⇒ client tự thay cả dòng bằng "Không được chat quá dài!" rồi vẫn gửi — UserChatPopup:79-94) | NetworkHandler:118-128 |
| 303 | phòng | `{rid}` | lấy người trong sảnh/mời | NetworkHandler:130-136 |
| REFRESH_MONEY=310 | phòng | `{}` | làm mới số dư | NetworkHandler:138-143 |
| 317 | phòng | `{}` | lấy hũ — client KHÔNG BAO GIỜ gửi (sendGetJP không ai gọi) ⇒ server tự đẩy 207 | NetworkHandler:145-150 |
| FETCH_TOP=1960 | phòng | `{t:"BET"}` | xếp hạng | NetworkHandler:87-93 |
| GET_BET_HISTORY=1954 | phòng | `{limit, skip}` | lịch sử cược | BetHistoryView:72-86 |
| FETCH_JP_HISTORY=1963 | phòng | `{limit, skip}` | lịch sử hũ — chỉ HKL khi hũ chạy (§5.6); phòng khác/hũ tắt: trang rỗng | JackpotHistoryView:93-110 |

Mời chơi `sendInvitationsTo` đang **disable** (NetworkHandler:152-158).

## 5.6 Hũ Hoàng Kim Long (mô hình A — LAB ONLY; ở main từ 2026-10-22 theo lệnh chủ dự án)

> 📍 *Mục này thuộc nhóm §5 (khung server gửi) nhưng in trên §5.0 vì lý do lịch sử — đọc sau §5.1. Hũ ảo admin-set là tính năng hợp lệ, xem `docs/TINH-NANG-CHO-PHEP.md`.*

Lõi hũ chung (`Platform.Infrastructure/Games/Jackpot`, server-74; bảng `game.jackpot_*` V031) + dòng hũ của game 14 (V033): mầm
50.000.000, KHÔNG trần, góp 50 phần vạn tổng cược bàn mỗi ván (½ biên 1%), gồm bàn ảo. Chạy CHỈ khi `Jackpot:Games:14:Enabled`
true VÀ `Identity:RegistrationOpen` false (đăng ký mở/thiếu ⇒ tắt hẳn). Nổ CHỈ khi operator ra lệnh cho ván HKL đang mở; ván có
bất kỳ dòng cược ví nào ⇒ lệnh HUỶ (lúc ra lệnh hoặc lúc khoá cược). Bát (xu) KHÔNG đổi.

| Khung | Khi nào | Nội dung | Client |
|---|---|---|---|
| **907** | mở bát, HKL | thêm `dice{d1..d4}` (mặt 1–6): ván thường rút từ id ván, KHÔNG BAO GIỜ 4 mặt trùng; ván nổ = 4 × mặt của cửa nổ | GV:1015-1020, 1640-1645 |
| **202** | ảnh chụp HKL khi KHÔNG nhận cược | `dice` = máy slot dừng lần cuối (đang nhận cược ⇒ không gửi, client tự quay) | GV:795-811 |
| **207** | sau mỗi 908 HKL + mỗi 5 s cùng 1105 | `{ba}` = số hũ | GV:599-602, 1548-1556 |
| **206** | sau 908 của ván nổ | `{ba: mầm, wns:[{uid, mX}]}` — mọi tên ảo được chia, tổng `mX` = hũ; 908 đặt `winning=wm` trước, 206 đè thành phần hũ trên ghế | GV:591-598, 1557-1583 |
| **1950** | danh sách bàn | `jA` của HKL = số hũ (phòng khác 0) | TableListViewTuLinh.ts:156-186 |
| **1963** | HKL hỏi | `items[{winners[{jackpotWin,displayName,betAmount}] (≤25), jackpotAmount, timestamp (ms), results[4]}], count` (5/trang) | JackpotHistoryView:105-140 |

Mặt ↔ cửa (ảnh cửa HKL, prefab_xdtl `sprFrames_nonglow[0]`): 1 Lẻ(5) · 2 4 Đỏ(0) · 3 3 Trắng(3) · 4 4 Trắng(4) · 5 3 Đỏ(1) · 6 Chẵn(2).
Dual `10000 {Js}` do lõi chung gửi (cả Bầu Cua), Tứ Linh không gửi riêng.

## 5. Khung server gửi (Extension_Response(5), `dict.gid=14`) — ĐÃ XÁC MINH (2026-10-15)

Nguồn: agent Explore đọc toàn bộ bundle (90 lần đọc) + server-58 tự đối chiếu các điểm tiền/danh tính (GV:701-823, 945-1053,
1665-1695; Md5Loader.ts:30-83). GV = `xocdiatulinh/_restored_scripts/r001/XocDiaTuLinhGameView.ts`; tệp khác ghi tên.

### 5.0 PHẢI GỬI (thiếu ⇒ TypeError hoặc hỏng im lặng)
- Mọi khung `[5, dict]` với dict khác null (DualSocket đọc `e[1].cmd`). Ping trả `[6, n]` trong 3 s (DualReconnectFlowHandler:66-73).
- 1950 danh sách: `plugins` có ĐỦ 4 phòng, mỗi phần tử có `rmC` (TableItemViewTuLinh:64 `.toString()`).
- 202: `ets`, `gr`, `ps`, `coins` là mảng; khi `gS`∈{4,5,6} mỗi `ps[i].b` là mảng (GV:1873); `rs` không null khi có md5/rmd5.
- 900: `eid` nguyên hợp lệ. 901: `ets`, `ps`, mỗi `ps[i].b`. 1953: `bs`. 908: `ps`, `ew`, mỗi `ew[i].wns`. 102: `mgs`.
- 🔴 Danh tính: client nhận "mình" theo `dn` (= displayName sảnh) VÀ `uid` (= uid sảnh) — sảnh hệ mới gửi `uid` = playerId dạng
  CHUỖI, `dn` = tên hiển thị (`Platform.GameHost/Realtime/ServerFrames.cs:39-58`). Bản thân người chơi PHẢI có trong `ps` của 202.
- 🔴 **Hoàng Kim Long LUÔN 6 cửa** (GV:704-708 ép bố cục thường, KHÔNG Sấp Đôi): 202 `ets` phải đúng 6 phần tử; 7 sẽ lệch bố cục.
  Phòng khác: `ets.length==7` ⇒ bố cục 7 cửa có Sấp Đôi (GV:703, 719-728). (Ảnh 7 cửa nằm trong gói `xdtl_images_packed_md5`.)
- Yêu cầu có vòng xoay chờ PHẢI được trả lời (hoặc cmd 1): 1954, 1963, 303, và 1950 đầu tiên sau khi nối.
- KHÔNG đẩy tự phát 1950-có-`plugins`, 1960, 1954, 1963, 303 (mỗi cái mở một màn/popup).

### 5.1 Khung theo lệnh
| cmd | Trường | Ghi chú |
|---|---|---|
| **1950** danh sách (trả cho `ShakeDiskPlugin`) | `plugins:[{pN, rmC, jA}]` | Phân biệt với ack vào phòng CHỈ bằng `if (dict.plugins)` (GV:530). `jA` chỉ đọc ở Long. Ngay sau nó: **100** (dòng dưới). |
| **100** USER_INFO (sau danh sách bàn, 2026-10-16) | `As{gold,safe}`, `id`, `dn`, `uid`, `ph:""`, `a`, `vba:0` — như USER_INFO sảnh | Màn chọn phòng lấy tên/tiền/avatar CHỈ từ khung này (GV:629-655 → SET_USER_INFO → TableListViewTuLinh.ts:98-107); LogIn Dual không gửi nó. 🔴 KHÔNG BAO GIỜ `lr`/`lg` (đóng game, GV:630-632). DualSocket phát cho mọi game Dual đang mở (DS:107) — Bầu Cua đặt cùng tên/tiền/avatar từ nó (BCC:839-856); 🔴 giữ `uid` = id dạng chuỗi bất biến, `dn` = `session.DisplayName` (Bầu Cua tìm ghế/phỉnh của chính mình theo hai trường này). Tiền đọc lúc trả danh sách có thể tới SAU câu trả lời cược Bầu Cua (BCC:1556) ⇒ đầu trang hiện số cũ tới 900/908 kế — chỉ hiển thị. Đọc số dư lỗi ⇒ chỉ trả danh sách. Ngoại lệ L7 ghi ở HOP-DONG-DUAL §2.6. |
| **1950** ack vào phòng (trả cho `SD_*`) | `{cmd}` — KHÔNG có `plugins` | Thứ DUY NHẤT đưa UI ra khỏi danh sách bàn (GV:538-550). Mỗi lần vào lại cần ack + 202 mới. |
| **1951** | gì cũng được | Handler rỗng (GV:552). Sau đó ngừng đẩy khung phòng. |
| **202** ảnh chụp phòng | `ets:[{eid,v}]` (v = TỔNG cửa), `md5`/`rmd5`+`rs` (bỏ qua ở Long), `gS`, `rmT` (ms), `gr` (mảng rt cũ→mới), `ps:[{uid,dn,m,a,b?}]`, `ruc`, `coins` (≥13), `dice{d1..d4}` | `gS`∈{4,5,6} ⇒ đang chơi: `continue(rmT)` đếm `rmT/1000` s, `IS_START=true`; khác ⇒ `wait()`. Ngoài ván: phần tử cuối `gr` là "kết quả trước". `gr` ≥52 (6 cửa) / ≥84 (7 cửa): client KHÔNG xoá danh sách cũ khi đổi phòng. `ps`: 8 người giàu nhất lên ghế, `dn=="BC_Banker"` bị bỏ. `a` dạng `…/<x>_<N>.<ext>` (ảnh N−1/21). 🔴 Server gửi **14** người khác (8 ghế + 6 đứng = một trang popup, `XocDiaSeating.Listed`): popup người chơi chỉ hiện phần danh sách ngoài 8 ghế (UserOnlinePopup.ts:92-112) — gửi đúng 8 thì popup trống và ghế trống không ai thế. |
| **200** ra/vào | `t` (1 vào, 2 ra), `p{uid,dn,m,a}` | Không chống trùng: vào 2 lần ⇒ 2 người. |
| **900** cược của tôi | `eid`, `b` (phần vừa thêm), `m` (số dư sau), `teb` (tổng cửa, áp khi >0) | (GV:952-966) |
| **901** cược người khác | `ps:[{uid,dn,b:[{eid,v}],m}]` (mỗi `b` = một phỉnh MỚI, ≤30), `ets:[{eid,v}]` (tổng) | Ghế tra theo `dn`; người ẩn bay phỉnh vô danh; chính mình chỉ cập nhật tiền. 🔴 `hasHiddenChip` = mục CUỐI của `ps` có phải người ẩn không (GV:2353) ⇒ đám đông bàn ảo là MỘT mục uid `"0"` đặt CUỐI ⇒ client bay thêm phỉnh ẩn cho mỗi cửa có tổng tăng. Client vẽ MỘT phỉnh mỗi mục `b` (ghế: phỉnh lớn nhất ≤ số tiền, GV:2271-2278; ẩn: phỉnh ngẫu nhiên). |
| **1953** đặt lại/x2 | `m`, `bs:[{eid,b}]` | Chỉ trước cược đơn đầu tiên của ván, khi IS_START. |
| **904** mở ván | `md5?` | Client: xoá phỉnh, lắc 3 s, rồi `startCountDown(20)` ⇒ cược mở T+3..T+23. Đếm về 0 KHÔNG tắt IS_START ⇒ server tự từ chối cược muộn (cmd 1). |
| **907** mở bát | DẠNG A (không `ps`): `rt`, `dice{d1..d4}`, `rmd5`, `rs` | Dạng A là đường DUY NHẤT lộ MD5. `rt` = số xu TRẮNG 0..4 (đĩa thứ 0..rt−1 trắng). Dạng B (có `ps`) không lộ MD5 — không dùng. |
| **908** trả tiền | `ps:[{dn,m,wm}]`, `ew:[{eid,wns:[uid]}]`, `rt` | Tra người theo `dn`; `wns` theo `uid`. Tiền "của tôi" làm mới sau 2,7 s ⇒ 904 kế cách 908 > 2,7 s. |
| **102** chat | `uid`, `mgs` | Bỏ qua nếu người dùng ẩn chat. Bong bóng trên ghế người viết (tra theo `uid`; không ngồi ⇒ bong bóng ở nút người ẩn), không có khung lịch sử. Dòng chứa "Không được chat quá dài!" chỉ hiện nếu `uid` là mình (GV:1526-1544). Client KHÔNG tự hiện dòng mình gửi — chờ server trả về. |
| **1105** | `ruc` | Số người ẩn. 🔴 `showFull()` (sau hiệu ứng mờ 0,2 s từ ack 1950, GV:538-542, 1228-1254) ghi đè nhãn đếm bằng số người popup, BỎ `ruc` (GV:1771) tới khi có 1105/200/904 ⇒ server gửi lại 1105 cho MỌI zone **1 s sau khi một zone vào** và **mỗi 5 s** (`XocDiaNarrator.HiddenAgainAfter`/`HiddenEvery`), đổi hay không. |
| **1106** (trả trang người ẩn) | `ps:[{m,dn,uid,a,id}]` | ≤6 dòng. CHỈ người KHÔNG có trong danh sách của zone: popup lật hết danh sách client đang giữ rồi mới hỏi 1106. 🔴 `S = (trang + 1 − số trang danh sách) × 6` (UserOnlinePopup.ts:71-85) ⇒ trang ẩn ĐẦU là **S = 6** (danh sách có 1 trang) ⇒ server bỏ qua `S − 6` người ẩn. Server: người thật khác trên host (theo id) rồi khách ảo (giàu trước). |
| **1960** xếp hạng | `d:[{r,dN,m}]` (`dN` chữ N HOA, bắt buộc) | Mỗi lần trả mở popup. `m` = tổng cược HÔM NAY trong phòng; bàn ảo bật + `XocDia:Virtual:TopEnabled` ⇒ trộn top ảo (tên đua CrowdNames của ngày, chỉ tăng) theo số tiền, người thật giữ số thật. |
| **1954** lịch sử cược | `items:[{sid, et, bs:[{eid,v}], wm, gS, rs (SỐ 0..4), st}]` | 6 dòng/trang, có vòng xoay chờ. |
| **1963** lịch sử hũ | `items`, `count` | Chỉ phòng Long gửi; bản 1 trả rỗng. |
| **303** | `us` | Có vòng xoay chờ; mời chơi đã tắt ở client ⇒ trả `us:[]`. |
| **1** lỗi | `mgs` | DualSocket chặn, không lọc gid. "Cược không hợp lệ" bị lờ. |

### 5.2 MD5 (Md5Loader.ts:62-83 — server-58 đã tự đối chiếu)
Hiện = phần SAU dấu `|` đầu tiên của chuỗi md5/rmd5. `rs` rỗng ⇒ tiêu đề "MD5"; có `rs` ⇒ tiêu đề = `rs`. Nút chép: tiêu đề "MD5" ⇒
chép băm; khác ⇒ chép `rs + "|" + nhãn`. ⇒ Khớp cam kết `md5(keyR + "|" + key)` (§8): 904/202 trong ván gửi `md5` = băm; 907 gửi
`rmd5 = keyR + "|" + key`, `rs = keyR` ⇒ người chơi chép được đúng chuỗi đã băm để tự đối chiếu.

### 5.3 Dòng thời gian client giả định (từ trễ phía client)
904 (T0) → lắc 3 s → cược tới T0+23 → 907 (hoạt cảnh thu phỉnh ~3 s) → 908 (trả sau 1 s, tiền "tôi" sau 2,7 s, hiệu ứng thắng ~6 s)
→ 904 kế (cách 908 > 2,7 s; nên 5–7 s). Người vào giữa ván nhận `gS`∈{4,5,6} + `rmT` = ms cược còn lại.

### 5.4 Chưa biết (UNKNOWN — không đoán)
Nghĩa từng giá trị `gS` (client chỉ thử 4/5/6); nội dung KEY gốc; `wm` gộp hay ròng; khi nào máy chủ gốc gửi `invitedFromPlugin`/307;
số người gốc đặt trong `ps` so với `ruc`; luật hũ và khoảng trễ gốc.

- **3 cmd mức sảnh cổng xử** (DualSocket.ts:105-109): `JACKPOT_IN_GAME_DUAL=10000` (hũ lobby — bản 1 KHÔNG gửi), `USER_INFO=100`
  (cổng KHÔNG gửi lúc LogIn Dual; Xóc Đĩa gửi MỘT khung sau danh sách bàn, không `lr`/`lg` — xem 100 ở §5.1), `ERROR_MESSAGE=1`.

## 6. Ngữ pháp ô nén

Dual dùng JSON mảng thuần (không nén kiểu cc30 `q52`). Không có ngữ pháp ô nén riêng.

## 7. Vòng đời ván và thời lượng

START_GAME(904) → xóc đĩa ~3s (cờ `IS_START=false`) → đặt cược **20s** (`startCountDown(20)`, `IS_START=true`,
GameView:1916) → khoá → FINISH_GAME(907) mở bát → PAY_MONEY(908) → nghỉ. 🔴 Kết quả **gieo lúc MỞ ván** (MD5 cam kết trước
cược — MD5 commit-reveal). Rejoin giữa ván: dùng `gS`∈{4,5,6}=đang chơi + `rmT` còn lại (GameView:733-752). Thời lượng ngoài 20s: ước tính
(THIET-KE §4.2), tinh chỉnh runtime. Cờ `IS_START` chặn cược ngoài giờ (GameView:1430-1432; NetworkHandler:66-70).

## 8. MD5 — minh bạch kết quả

Commit-reveal (THIET-KE §4.11): cam kết `md5` hiện lúc START_GAME/join; lộ `rmd5`+`rs` lúc FINISH. Server: `md5(keyR + "|" + key)`,
keyR = 4 mặt xu `"c1-c2-c3-c4"` (0=đỏ,1=trắng), key 32 ký tự alnum (`Games.XocDia/Commitment`). **Client KHÔNG tự verify** —
`XocDiaTuLinhMd5Loader` chỉ hiển thị + copy. **Hiển thị per-phòng:** Chu Tước + Huyền Vũ bật; Long + Bạch Hổ tắt (kết quả vẫn
công bằng như nhau). Định dạng chuỗi do server định (client không parse) — xác minh khớp chỗ client hiện khi wiring.

## 9. Bảng cửa, tỷ lệ, trần cược (CHỐT — `Games.XocDia`)

4 đồng xu, `rt` = số xu trắng (0..4). 7 cửa (eid):

| eid | cửa | thắng khi | tỷ lệ trả "1 ăn N" (lãi) | phần vạn (tổng về) |
|---|---|---|---|---|
| 0 | 4 Đỏ | rt=0 | 1 : 14.84 | 158.400 |
| 1 | 3 Đỏ | rt=1 | 1 : 2.96 | 39.600 |
| 2 | Chẵn | rt ∈ {0,2,4} | 1 : 0.98 | 19.800 |
| 3 | 3 Trắng | rt=3 | 1 : 2.96 | 39.600 |
| 4 | 4 Trắng | rt=4 | 1 : 14.84 | 158.400 |
| 5 | Lẻ | rt ∈ {1,3} | 1 : 0.98 | 19.800 |
| 6 | Sấp Đôi | rt=2 | 1 : 1.64 | 26.400 |

Lợi thế nhà cái **1%** mọi cửa (Σ phần vạn = 158.400 trên 16 kết cục ⇒ RTP 0,99). `returned = floor(stake × phần_vạn / 10000)`,
dư về nhà cái (HouseNet). **Không giới hạn** cược (chủ dự án) — trần duy nhất: vị thế một cửa không được trả quá JS-safe
(2^53−1). Mức tối thiểu + chip per-phòng (chip 1K/5K/10K/50K). Nguồn: `Games.XocDia/{Gate,Paytable,RoundRules,BetAdmission}.cs`.

## 10. Đừng nhầm

- 🔴 **`v` là SỐ CỘNG THÊM, KHÔNG phải tổng** (NGƯỢC Sicbo/cc30). Thu `v` trực tiếp; quyết toán gộp (người,cửa)→tổng rồi làm
  tròn MỘT lần. (GameView:1434-1438)
- 🔴 **Khung VÀO không mang gid** — suy gid từ plugin (§3.3, THIET-KE §7.4).
- 🔴 `getNameByEID()` trả nai/bầu/gà/cá/cua/tôm (BetEntry.ts:161-188) = **rác copy Bầu Cua**, KHÔNG dùng.
- 🔴 cmd 902-912 (SET_HOST/bán cửa/cân hết) = enum CHẾT, 0 nơi gửi/xử lý ⇒ **không có nhà cái người chơi**. House cố định
  (`BC_Banker`/`SD_Banker` lọc ẩn).
- 🔴 `ets` trong khung join = **tổng cược mỗi cửa**, KHÔNG phải tỷ lệ (`setRate` là code chết).
- Ping zone là `"Simms"`, login/cược zone là `"ShakeDisk"`.
- Client KHÔNG gửi `idx`/`remains` (DualSocket fire-and-forget) — chống trùng ở mức server (bet id + TCP). (xác minh cơ chế gửi
  lại khi wiring)

## 11. Xóc Đĩa thường (gid 9, bundle `xocdia`) — dây trên zone "Simms" — HIỆN HÀNH (nghiệp vụ 1–4 ĐÃ CHỐT ở §11.8; mục 5 làm sau khi gid 9 mở)

> Nguồn: trinh sát client gid 9 (agent, đối chiếu cả JS gốc `_reference_original_js/xocdia.js` + prefab) và server-58 tự đọc lại
> các đoạn tiền / danh tính / soi cầu. Viết tắt (gốc `C:\SourceCode\Client\assets\`): XV = `xocdia/_restored_scripts/r000/
> XocDiaFullScreenGameView.ts`; SC = `xocdia/_restored_scripts/r000/XocDiaSoiCauPopup.ts`; PF = `xocdia/data/prefab_xocdia.prefab`;
> GPM / TVC / TLV / TIV / CTP như `docs/HOP-DONG-PHONG-NHA.md`; DEF = `base/_restored_scripts/r000/Define.ts`. Đường phòng nhà cái
> (rid, `[3]/[4]/[5]`, một ràng buộc mỗi socket, `sid`) là của `HOP-DONG-PHONG-NHA.md` — ở đây chỉ phần của game.

### 11.1 Mở game

- gid **9** (`GameID.XOCDIA = 9`, DEF:356). Biểu tượng `ico-game-pack/data/prefabs/ico_xocdia.prefab` (`gameID: 9`) →
  `playGame(9)`; bundle `xocdia` (scene `scene_xocdia`, cảnh đầu = danh sách bàn `base-tableview`), game danh sách bàn
  (GameInfo.ts:42-44 ⇒ sảnh phát `LoadRooms(9)`).
- `availableGames` phải có gid 9 `isEnable:true`, `prefabName:"data/prefabs/ico_xocdia"` — 🔴 bản mẫu client ghi
  `gameDisplayName:"Bầu Cua"` cho gid 9 (`_TAI_LIEU/mock/tro_choi_san_co.json:58`): cấu hình thật phải là "Xóc Đĩa".
- Công tắc gid 9 ĐÓNG từ V027. 🔴 Chỉ mở (theo lời chủ dự án) SAU khi người lái bản thường lên production — game-probe coi game
  MỞ mà chưa ai lái là hỏng (lead, 51af09f).

### 11.2 Vận chuyển

- Socket sảnh bài `GameConfigManager.MainWSURL` = `cardGameLobby.binaryWebsocketEndpoint` (`/ws/cardgame`, MessagePack) hoặc
  `jsonWebsocketEndpoint` (`?useCardGameWSJson=true`) (BEConfigLoaderView.ts:327-334; GNH:56-59). LogIn Simms như sảnh
  (`[1,"Simms","","",{info,signature,pid,subi:true}]`, 🔴 ô [3] không đọc — R14). Ping `[7,"Simms",n+1,0]`.
- Bàn = phòng nhà cái: `rid = 2.100.090.000 + chỉ số` (chỉ số 0..5, một bàn một mức — V027 CHECK phòng 0..5). `sid` một dòng bàn /
  một `ri` = mã máy của chính socket đang hỏi (0 trên `/ws/cardgame`, slot trên `cardgame-s<slot>`) ⇒ client gửi `[3]` ngay trên
  socket đó (GPM:94-136 đổi máy chỉ khi `sid` khác máy hiện tại).

### 11.3 Sảnh (zone requests `[6,"Simms","channelPlugin",{…}]`)

| cmd | client gửi | server trả | ghi chú |
|---|---|---|---|
| **300** danh sách | `{gid:9, aid:1}` mỗi 5 s khi danh sách mở + nút tải lại (GPM:513-523; TLV:256-265) | `[5,{cmd:300, rs:[dòng…]}]`, mỗi bàn một dòng: `{gid:9, rid, b, sid, Mu:50, uC, mM, mMBI:0, MMBI:0, inc:0}` | Client bỏ dòng `inc==1` (TLV:301-312), xếp theo `b`, và 🔴 THÊM một dòng "tạo bàn" cho mỗi mức có `Mu ≠ 500` (TLV:353-387) ⇒ 6 bàn + 6 dòng tạo bàn. Dòng hiện `b`, `mM` (ô "tối thiểu"), `uC/Mu` + thanh tiến (TIV:98-135); không `hpwd` ⇒ không khoá. |
| **307** chơi nhanh | `{gid:9, aid:1}` (TLV:235-237) | `[5,{cmd:307, ri:{rid, sid, gid:9, b, Mu:50}}]` hoặc `[5,{cmd:307, mgs}]` | Có `ri` ⇒ client vào `rid` (TVC:418-441). Bàn nào: §11.8 câu 3. |
| **308** tạo bàn | dòng "tạo bàn" `{gid:9, aid:1, b, Mu, pwd:"", iJ:true}` (TIV:168); popup Tạo bàn `{…, b ∈ [100, 1K, 5K, 10K, 50K, 100K], Mu: 9 ∣ 50, pwd:"", iJ:false}` (CTP:87, 177-179) | `[5,{cmd:308, ri:{rid, sid, gid:9, b, Mu:50}}]` của BÀN SẴN CÓ mức `b` (chủ dự án 16/10: không tạo bàn mới) | `b` không thuộc 6 mức ⇒ `mgs`. `Mu` 9 bỏ qua (mọi bàn 50 chỗ). |
| **310** làm mới tiền | `{cmd:310}` sau 900/907/908 và khi màn hiện (XV:837, 848, 862) | của sảnh: `As{gold, safe}` | 🔴 Trong phòng client lấy `As.gold + As.guarranteed_gold` (XV:648-652) ⇒ thiếu trường = NaN — vá client §11.7. |
| **303** mời | `{rid}` (XV:368-372) | của sảnh: `us:[]` | Mời đã tắt ở client (PF 1061 `allow_send:false`). |

313 không bao giờ được gửi cho gid 9 (TIV:73-80, 148-156).

### 11.4 Vào / rời bàn

- `[3,"Simms",rid,""]` (TIV:158-167) → `[3,true,0,rid,""]` rồi **202** (lượt đầu của watch) — client xếp 202 vào hàng và nạp
  `scene_xocdia` (TVC:375-397). Bị từ chối ⇒ `[3,false,0,0,chữ]` ⇒ client báo chữ, nối lại sảnh, tải lại danh sách (TVC:496-507).
- `[4,"Simms",rid]` chỉ gửi khi ván đã xong; đang có ván thì client chỉ đặt cờ "rời khi hết ván" (XV:557-559;
  BetGameOptionsPopup.ts:78-91). Trả `[4,true,0,0,0,""]` ⇒ về danh sách; chữ khác ⇒ báo + về sảnh (XV:520-526). Đang có cược trong
  ván ⇒ `[4,false,0,0,0,"Bạn không thể rời phòng khi đang chơi"]`.
- Nối lại: cmd 100 có `lr`/`lg` ⇒ client vào lại bàn (XV:654-675), không có ⇒ về danh sách bàn. Client TỰ đóng socket và nối lại
  mỗi khi trang hiện lại (XV:412 → `forceCardGameSocketReconnect`) — chuyển ứng dụng là bị đẩy ra. Sửa (chủ dự án 2026-10-17):
  socket đứt ở bàn mà KHÔNG rời ⇒ giữ chỗ **60 s** (`XocDiaSevenGatesAway`); đăng nhập sảnh trong hạn ⇒ cmd 100 mang
  `lr:{rid,sid,gid:9}` (ghế bàn bài đi trước) ⇒ client vào lại, KHÔNG hỏi lại số dư (cược hết vẫn vào lại được); rời bằng
  `[4,…]` ⇒ không giữ. Bộ nhớ: host dừng là quên. Cược đã đặt luôn nằm trong ván.

### 11.5 Lệnh trong bàn (`[5,"Simms",rid,{cmd,…}]`)

| cmd | thân | ghi chú |
|---|---|---|
| **900** cược | `{eid, v}` | `v` = phỉnh đang chọn (SỐ CỘNG THÊM, như Tứ Linh); client chỉ gửi khi `IS_START` (BetGameEntry.ts:122-128; XV:456-458). 🔴 "Đặt lại"/"x2" gửi MỘT 900 cho MỖI cửa của `my_bet`, kể cả `v:0` (XV:417-447) ⇒ server trả `{cmd:1, mgs:"Cược không hợp lệ"}` (client giấu đúng câu này) cho `v ≤ 0`. Đếm về 0 không tắt `IS_START` ⇒ server từ chối cược muộn. |
| **102** chat | `{mgs}` | Client đòi vàng ≥ 20.000 (XV:695-697). |

Không có 1106 (`use_bc_socket` mặc định false — BetGameUserOnlinePopup.ts:47, 68-86), 1960, 1954, 1963, 317 (không handler).

### 11.6 Khung server gửi (`[5,{cmd,…}]`)

| cmd | trường | ghi chú |
|---|---|---|
| **202** ảnh chụp bàn | `ets:[{eid,v}]` (ĐÚNG 6; `v` = tổng cửa), `gS`, `rmT` (ms), `Mu`, `ps:[{uid,dn,m,a,b}]`, `ruc`, `coins` (3–5 phỉnh tăng dần), `tr` (mảng `rt` 0..4 cũ → mới, ≤ 32) | `gS` ∈ {4,5,6} ⇒ đang cược: `continue(rmT/1000)`; khác ⇒ chờ (XV:763-803). `Mu > 9` ⇒ hiện nút người chơi. `ps`: client XẾP THEO TIỀN và đưa **8 người giàu nhất** lên ghế, còn lại vào popup (XV:954-1015); `dn == "SD_Banker"` bị bỏ; khi đang cược MỌI phần tử phải có `b:[{eid,v}]` (mảng, có thể rỗng — thiếu ⇒ TypeError) = TỔNG người đó trên cửa ⇒ `my_bet` của chính mình (XV:903-930) — server LUÔN gửi `b`. `ert` client đọc vào `setRate` (XV:1305-1316) nhưng không cửa nào của prefab có `lbl_rate` (PF:22320-22349; BetGameEntry.ts:130-132) ⇒ KHÔNG gửi. `coins`: 5 ô (PF:1745-1761), mở sẵn ô thứ 3 (ChipPanel.ts:40) ⇒ ≥ 3 phỉnh; hình phỉnh bay = phỉnh lớn nhất không vượt số cược (XV:1341-1344) ⇒ tăng dần; 🔴 panel GIỮ danh sách cũ khi phỉnh đầu trùng (ChipPanel.ts:83) ⇒ phỉnh đầu mỗi bàn phải khác nhau. `tr` + kết quả trực tiếp ⇒ soi cầu 32 ô (XV:894-901, 1489-1500) — 🔴 cần vá client §11.7. |
| **200** vào / ra | `t:1 p:{uid,dn,m,a}` / `t:2 p:{uid}` | (XV:805-827). |
| **900** cược của tôi | `eid`, `b` (phần vừa thêm), `m` (số dư sau), `teb` = **0** | (XV:828-838). Sau đó client tự gửi 310. `b` cộng vào nhãn cược của mình (BetGameEntry.setCurrentBet); `teb` là TỔNG CỬA mọi người (setTotalBet), client chỉ đặt khi > 0 (XV:1337) ⇒ gửi 0 như Tứ Linh: 901 kế (≤ 0,5 s) báo tổng thật — không bao giờ một tổng cũ trước cược của máy khác. |
| **901** cược người khác | `ets:[{eid,v}]` (tổng cửa, đủ 6), `ps:[{uid,dn,m,b:[{eid,v}]}]` | 🔴 `b[].v` = TỔNG người đó trên cửa — client tự trừ phần đã vẽ (XV:839-842, 1403-1430) — KHÁC Tứ Linh (phần thêm). 🔴 `b` CHỈ gồm các cửa người đó cược thêm kể từ lần kể trước: người KHÔNG ngồi ghế ⇒ client bay MỘT phỉnh cho MỖI cửa có `v > 0` (XV:1417) ⇒ liệt kê cửa cũ là bay lại phỉnh cũ. Chính mình ⇒ client chỉ cập nhật tiền. |
| **904** mở ván | `{}` | Client xoá phỉnh, lắc 0,3 + 2,5 + 0,2 = 3 s, rồi "Xin mời đặt cược!" + đếm 20 s (XV:1025-1056). |
| **907** kết quả + trả tiền | `rt`, `ps:[{dn,m,wm}]` (LUÔN có, có thể `[]`), `ew:[{eid,wns:[uid]}]` | MỘT khung: mở bát + trả (XV:847-860, 1188-1245). Xu hiện theo `rt`: `rt` xu đầu TRẮNG, cửa thắng sáng (showResult XV:1466-1487). `ps` tra theo `dn`: `m` tiền sau, `wm` tiền ván trả về GỒM VỐN — hiện KHÔNG dấu trên người có phỉnh bay về (BetGameEntry.ts:458, BetGamePlayerView.ts:281-286; như Bầu Cua thường cùng khung client và PAY_MONEY Lộc Thú của Go88 — số đo duy nhất về bản gốc; 908 Tứ Linh gửi số ròng); `wns` = uid người thắng cửa đó (phỉnh bay về; cửa không ai thì khỏi ghi). 🔴 KHÔNG gửi 908 riêng: 907 không `ps` + 908 ⇒ mỗi khung ghi một ô soi cầu (đôi). `dice`/`rmd5`/`rs`/`kes` đọc mà không dùng khi có `ps` ⇒ không gửi. |
| **102** chat | `uid`, `mgs` | (XV:613-616). |
| **1105** | `ruc` | Nhãn số người = số người client đang giữ + `ruc` (XV:686-689). |
| **205** tiền | `ps:[{uid,m}]` | Cập nhật tiền người đang hiện (XV:620-626). |
| **1** lỗi | `mgs` (LUÔN có), `t` | `t==1` ⇒ kiểu báo khác; "Cược không hợp lệ" bị giấu (XV:873-878). |
| **7** thông báo | `{message, t:3}` | Hộp thoại rồi rời bàn ở 904 kế (XV:655-659, 1055) — dùng khi đóng bàn (công tắc gid 9 đóng). |

Dòng thời gian = lịch RIÊNG của bản thường (`XocDiaSevenGatesOptions.Rounds`, chủ dự án 2026-10-17): 904 (T0) → cược T0+3..T0+23 →
khoá 0,25 s → lật 0,25 s → **907 lúc quyết toán xong, T0+23,5** (mở bát + trả: 0,5 s sau khi thanh đếm hết — chủ dự án chọn; lần
đầu 2 s, lịch của họ 7 s; production đóng + quyết toán mỗi bước ~20 ms) → 7,5 s cho bát + phỉnh bay (2,7 s) → 904 kế ở T0+31.
Tứ Linh giữ 33 s. Ván kết quả gieo lúc MỞ (RNG công bằng, không MD5 hiển thị ở bản này).

### 11.7 Vá client (bắt buộc — server không bù được)

- **Soi cầu** (lỗi Go88, xác nhận trong JS gốc `push(!0)/push(!1)`): kết quả trực tiếp lưu `true/false` (XV:1473) nhưng đếm
  bằng `% 2` (XV:1496-1498) ⇒ Chẵn đếm thành Lẻ; ô tô màu theo đúng/sai (SC:49) ⇒ `rt = 0` (4 Đỏ, Chẵn) tô thành Lẻ, `rt` lẻ tô
  thành Chẵn; `showLastResult` bỏ qua `rt = 0` (XV:1443). Không mã hoá `tr` nào làm cả ba đúng ⇒ sửa: lưu `rt` số; tô theo
  `rt % 2 == 0`; `showLastResult` nhận 0.
- **Số dư trong bàn**: `As.gold + (As.guarranteed_gold || 0)` (XV:648-652).
- Phát hành client = triển khai ⇒ cần chủ dự án nói "phát hành" với phiên chạy lệnh; build từ worktree client SẠCH.

### 11.8 Nghiệp vụ — 1–4 ĐÃ CHỐT (chủ dự án, 2026-10-17, qua lead server-2d); 5 làm sau khi gid 9 mở

1. `mM` — tiền tối thiểu vào bàn / chơi nhanh (dòng bàn hiện) = **1 × mức cược** ("miễn họ có tiền là được … bàn 100 thì có 100
   là thỏa mãn"; đề xuất 20 × bị bỏ). Thiếu ⇒ "Bạn cần tối thiểu 100 để vào bàn mức cược 100."
2. 5 phỉnh mỗi bàn: 1 / 5 / 10 / 50 / 100 × mức cược.
3. Chơi nhanh: bàn mức CAO nhất mà số dư đủ `mM`; không bàn nào ⇒ câu thiếu tiền của bàn thấp nhất (bàn 100).
4. Cược tối thiểu một lần = mức cược bàn; không trần (như Tứ Linh).
5. Bàn ảo — MÃ XONG, phát hành TẮT (2026-10-17); số là ĐỀ XUẤT, chủ dự án chốt trước khi bật (§11.10).

### 11.10 Bàn ảo bản thường (mã 2026-10-17, TẮT)

Chỉ tên kind 3 của gid 9 (`Crowd:Uses:9`), 0 dòng DB, không ví, không lái kết quả; độc lập Tứ Linh: công tắc riêng
`XocDia:Classic:Virtual:{Enabled,ChatEnabled,ChatPerMinute}`, salt riêng, không rơi về 14.

| Khung | Bàn ảo thêm gì |
|---|---|
| **202** | khách trong `ps` như người chơi (`uid` = id tên, `m` = tiền của bàn ảo — KHÔNG đọc số dư —, `b` = phần khách giữ ván này); `ruc` đếm cả khách ngoài danh sách. |
| **200 / 1105** | khách vào/ra danh sách như người chơi; danh sách = 14 người giàu nhất (người chơi + khách), 8 người giàu nhất ngồi ghế (client tự xếp). |
| **901** | khách vừa click: như người chơi (`b` = TỔNG khách giữ trên các cửa vừa click); đám đông: dòng CUỐI `{uid:"0",dn:"",m:0,b:[]}` — client bay một phỉnh ẩn cho mỗi cửa có tổng tăng khi dòng cuối không phải người hiện (XV:1404-1429); `ets` = thật + ảo (chỉ trong bộ nhớ). |
| **907** | khách đã click: `ps` thêm `{dn, m sau trả, wm gộp vốn}` (RoundRules trên chính xu của ván); `ew.wns` thêm uid khách giữ cửa thắng. |
| **300** | `uC` của mỗi bàn = người chơi trên host + khách ảo đang ở bàn (chủ dự án 17/10), tối đa `Mu` 50. Client chỉ hiện "uC/Mu" + thanh (TableItemView.ts:120-127), không chặn/làm mờ bàn theo nó (:156-170; TableViewController.ts:418-432) ⇒ chặn ở `Mu`, không cần `Mu`−1; vào bàn vẫn chỉ xét tiền người thật. |
| **102** | khách NGỒI GHẾ nói câu nhanh của client bản thường (prefab_xocdia.prefab: 9 câu + `emo_1`…`emo_16`) + gọi cửa; không ghi bảng chat. |

Số đề xuất (`XocDiaSevenGatesVirtualShape`): khách lúc cao điểm 40 / 36 / 32 / 28 / 25 / 22 (bàn 100 … 100K), mỗi bàn 20 khách quen
(8 ghế đủ ở giờ vắng: Poisson(20) ≤ 7 ≈ 0,01 %); tiền khách 50–2.000 × mức, trung vị 200 ×, bội 1/10 mức; khách ngồi click ~3 × mức
(tối đa 50 ×); đám đông lúc khoá ~150 × mức mỗi cửa Chẵn/Lẻ, ~12 × mỗi cửa vị; chat 20 dòng/phút/bàn. Bật = một commit compose:
`XocDia__Classic__Virtual__Enabled "true"` + `Crowd__Uses__9__Seats__Size "120"` (5 phút) + `Crowd__Uses__9__Guests__Size "63"` (4
phút) + công tắc chat — 🔴 dòng `Crowd__Uses__9` xáo tên của 12/14/16/407 MỘT lần (~183 tên ≈ 1,2 % của 15.000): báo các luồng trước.

### 11.9 Chưa biết (không đoán)

Nghĩa từng `gS` ngoài 4/5/6; Go88 gửi bao nhiêu người trong `ps` so với `ruc`; khoảng nghỉ gốc giữa 907 và 904 kế. `wm`: tạm
GỘP VỐN (theo Lộc Thú) — bắt gói gid 9 của Go88 thì đối chiếu lại.
