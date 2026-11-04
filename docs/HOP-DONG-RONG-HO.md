# Hợp đồng dây — RỒNG HỔ (Dragon Tiger, gid 507)
Ngày: 2026-10-28 · Trạng thái: 🟢 HIỆN HÀNH — hợp đồng giao thức client của Rồng Hổ (bundle `rongho`); bản livestream 320 ngoài phạm vi (§1.2).

Thiết kế server: `docs/THIET-KE-RONG-HO.md`. Cổng: `docs/HOP-DONG-DUAL.md` (Rồng Hổ cắm vào cổng Dual có sẵn, §2). Mọi tính năng
can thiệp kết quả/hũ đều được phép — `docs/TINH-NANG-CHO-PHEP.md`.

**Nguồn:** mã client `C:\SourceCode\Client\assets\` (repo Client, chỉ đọc). Ký hiệu:
- **[TỰ ĐỌC]** — phiên Rồng Hổ đã tự mở dòng đó (2026-10-28);
- **[AGENT]** — lượt trinh sát chỉ-đọc cùng ngày dẫn dòng; **phải tự đọc lại trước khi cài phần dựa vào nó**.

Viết tắt (gốc `Client/assets/`):

| Viết tắt | Tệp |
|---|---|
| DEF | `base/_restored_scripts/r000/Define.ts` |
| GI | `base/_restored_scripts/r000/GameInfo.ts` |
| GCM | `base/_restored_scripts/r000/GameConfigManager.ts` |
| NSB | `base/_restored_scripts/r002/NetworkStandaloneBrigde.ts` |
| CL | `base/_restored_scripts/r003/MauBinh_CardLib.ts` |
| RD | `rongho/_restored_scripts/r000/RongHoDefine.ts` |
| NH | `rongho/_restored_scripts/r000/RongHoNetworkHandler.ts` |
| VC | `rongho/_restored_scripts/r000/RHViewController.ts` |
| AN | `rongho/_restored_scripts/r000/RHAnim.ts` |
| SP | `rongho/_restored_scripts/r000/RHSessionPopup.ts` (soi cầu) |
| BE | `rongho/_restored_scripts/r000/RongHoBetEntry.ts` |
| RF | `rongho/_restored_scripts/r000/RongHoReconnectFlowHandler.ts` |
| SCN | `rongho/ronghoscene.scene` (đọc như JSON) |

Mục lục: 1 Mở game · 2 Kết nối (cổng Dual) · 3 Cửa, lá bài, tỷ lệ · 4 Lệnh lên · 5 Khung xuống · 6 Nhịp ván · 7 Bẫy · 8 Hũ
(giai đoạn 2) · 9 Không gửi · 10 Vá client

---

## 1. Mở game

### 1.1 gid = 507 (không phải 15)
- `GameID.RONGHO = 507` (DEF:427 [TỰ ĐỌC]); `GameInfo.get(507)` ⇒ bundle `rongho`, scene `rongho` (GI:202-203 [TỰ ĐỌC]); bảng bundle
  `rongho` phụ thuộc `base_card_game`, `base_betting_game`, `card` (DEF:896-900 [TỰ ĐỌC]).
- Icon `ico-game-pack/data/prefabs/ico_rongho.prefab:541` ghi `"gameID": 507` [TỰ ĐỌC]. Bấm icon ⇒ `playGame(gameID của prefab)` =
  507 (FullScreenGameItemView.ts:108-112; LobbyViewController.ts:2421-2456 [AGENT]).
- Danh mục `deploy/client/available-games.json:10` ghi `gameID: 15` [TỰ ĐỌC]: số đó chỉ quyết icon bật/tắt + vị trí (BundleManager.ts:
  1145-1147, GameListView.ts:119-167 [AGENT]); tra bảo trì/live tìm `gameID == 507` (FullScreenGameItemView.ts:119-121 [AGENT]) nên
  hôm nay KHÔNG BAO GIỜ khớp. ⇒ **đổi danh mục sang 507** (§10). 15 không có trong enum `GameID` (DEF [AGENT]).
- Dù vậy, client Rồng Hổ **không gửi gid** trong khung nào và **không lọc gid** khung xuống (NH:88-134 [TỰ ĐỌC]); gid 507 là gid của
  công tắc game, sổ cái, bảng ván, hũ, nhật ký.

### 1.2 Ngoài phạm vi
- `C5_RONGHO_LIVE = 320` (DEF:416 [TỰ ĐỌC]), bundle `c5-rongho-livestream`: họ giao thức **C5** khác hẳn (JSON phẳng `{code,…}`, hai
  socket game + chat, REST đăng nhập/số dư/token video) [AGENT] — cùng loại mọi bản livestream đã hoãn (HOP-DONG-BAU-CUA §1 "làm sau").
  Icon 320 hiện `isEnable: true` (`available-games.json:24`) dù không có server — ghi nhận, không sửa trong đợt này.

## 2. Kết nối — cổng Dual có sẵn (`/ws/dual`)

| Việc | Client làm gì | Nguồn |
|---|---|---|
| Địa chỉ | `new WebSocket(__EP.url('rongho.wsURL') + "?token=" + GCM.wsToken)`; khoá rỗng ⇒ `wss://khong-cau-hinh.invalid/rongho/wsURL` | NH:46-56 [TỰ ĐỌC]; `endpoints.json:156` `"rongho.wsURL": ""` [AGENT] |
| LogIn | `[1,"ShakeDisk",GCM.username,GCM.password,{info,signature,pid:4,subi:true,slom:false}]` ngay khi mở | NH:57-60, 75-86 [TỰ ĐỌC] |
| Kết quả LogIn | `n[1]` truthy ⇒ `ON_RH_LOGGED_IN` ⇒ gửi 1950 + 1969 (VC:510-517); sai ⇒ popup `n[5]` rồi đóng game | NH:94-101 [TỰ ĐỌC] |
| LogOut | `n[2]` = lý do: 4 "Bạn đã đăng nhập trên máy khác.", khác "Bạn đã bị đá ra khỏi game"; đóng game sau 1 s | NH:103-106 [TỰ ĐỌC]; RF:89-96 [AGENT] |
| Ping | `[7,"Simms",n+1,0]` (zone **"Simms"**); 5 s một lần, 3 s không có `[6,id]` ⇒ `reconnect()` (LogIn lại, tới 100 lần) | NH:38-40, 117-120 [TỰ ĐỌC]; RF:66-83 [AGENT] |
| Lệnh | `[6,"ShakeDisk","DragonTigerPlugin",{cmd,…}]` — **không mang gid** | NH:145-199; VC:959-968, 1623-1642 [TỰ ĐỌC] |
| Khung xuống | `[5,{cmd,…}]`, JSON văn bản; **không lọc gid** | NH:88-134 [TỰ ĐỌC] |

⇒ Hình dạng **trùng khít** cổng Dual (`HOP-DONG-DUAL.md` §1: LogIn, ping zone "Simms", `[6,"ShakeDisk",plugin,…]`). Rồng Hổ cắm vào
cổng như một `IDualGame` (gid 507, plugin `"DragonTigerPlugin"`) — **không** sửa `Realtime/**`. Hệ quả:
- Khung Dual luôn ghi `gid` (`DualFrames.Extension`); client Rồng Hổ không đọc ô đó — vô hại.
- Socket Rồng Hổ là kết nối RIÊNG (không phải singleton `DualSocket` của Lộc Thú/Tứ Linh) ⇒ chỉ nhận khung từ watch trên plugin của nó.
- L7 của cổng: **không gửi `USER_INFO` (100)** — client đã có `uid`/`dn`/vàng từ sảnh (GCM); `onUserInfo` (VC:926-942) không cần.
- Xác thực: wsToken (URL) + `signature`; ô `[3]` (password) KHÔNG đọc, KHÔNG log (R14, như mọi game Dual).
- Địa chỉ: client cần được trỏ tới `/ws/dual` — §10.

Thoát / ẩn ứng dụng:
- Thoát: `exitRoom` từ chối khi `IS_BETTING` ("Bạn không thể thoát phòng khi ván chơi chưa kết thúc!") — phía client; được thoát ⇒
  `onCloseGame` gửi **1951 hai lần** (VC:460-466 [TỰ ĐỌC]) rồi đóng socket. **Không bao giờ gửi `[4,…]`.** (`IS_BETTING` bật ở 900 của
  mình VC:766, tắt ở 904 VC:1177 [TỰ ĐỌC].)
- Ẩn trang ⇒ 1951 (VC:250-259); hiện lại ⇒ 1950 + 1969 (VC:261-279) [TỰ ĐỌC].

## 3. Cửa, lá bài, tỷ lệ

### 3.1 Bảy cửa (`eid`) — ô cược `rongHoBetEntries[eid − 1]`
| eid | Cửa | Nguồn |
|---|---|---|
| 1 | Rồng | VC:732-751 (`convertIndexResultText`) [TỰ ĐỌC]; SCN: 7 ô cược đúng thứ tự `rong_bet, ho_bet, hoa_bet, rong_den, ho_den, rong_do, ho_do` [AGENT] |
| 2 | Hổ | |
| 3 | Hòa | |
| 4 | Rồng Đen | |
| 5 | Hổ Đen | |
| 6 | Rồng Đỏ | |
| 7 | Hổ Đỏ | |

`my_bet` của client có 8 ô, chỉ số = eid (ô 0 không dùng) (VC:214, 764, 1627-1635 [TỰ ĐỌC]).

### 3.2 Lá bài trên dây
- Một lá = chuỗi 2 ký tự **hạng + chất**: hạng `a 2 3 4 5 6 7 8 9 t j q k`, chất `s c d h` (VC:1597-1605 [TỰ ĐỌC]). Client đổi thành
  mã `4·hạng + chất` rồi `decodeCard(…, TIENLEN)`: `S = mã % 4 + 1` ⇒ s→Bích "B", c→Tép "T", d→Rô "R", h→Cơ "C"; `N = ⌊mã/4⌋+1`, A→14,
  2→15 chỉ để chọn ảnh `Card_<1|2|…|13><B|T|R|C>` (CL:46-69 [TỰ ĐỌC]) ⇒ **lá vẽ ra đúng lá server gửi**.
- Màu: **đen** = Bích, Tép (`"B" == i || "T" == i`, AN:274, 309 [TỰ ĐỌC]); **đỏ** = Rô, Cơ.
- So bài (luật server, client không so): **A nhỏ nhất (1) … K lớn nhất (13)**, chất không tính; cùng hạng = Hòa.

### 3.3 Kết cục và cửa thắng (client vẽ gì)
- **Bên thắng** (AN:245-353 [TỰ ĐỌC]): mã kết quả 1/4/6 ⇒ Rồng thắng, 2/5/7 ⇒ Hổ thắng, 3 ⇒ Hòa.
- **Cửa màu chỉ thắng khi BÊN ĐÓ THẮNG:** Rồng thắng ⇒ làm mờ `ho_den`, `ho_do` và cửa màu Rồng không trùng màu lá Rồng; hiệu ứng
  `rongden`/`rongdo` theo màu lá Rồng (AN:270-278) — Hổ đối xứng (AN:305-313). Hòa ⇒ làm mờ cả bốn cửa màu, hiện `showHoaAnim`
  (chữ "hoàn tiền") trên **sáu** cửa không phải Hòa (AN:342-351) [TỰ ĐỌC].
- Lịch sử cược `rs` (§4) liệt kê **mọi cửa thắng**: ván không hòa luôn có đúng một mã màu (biểu tượng chọn theo chuỗi con "Rồng Đen"…
  "Hổ Đỏ", "Hòa", không có ⇒ biểu tượng "chờ" — RHBetHistoryItemView.ts:57 [AGENT]).

### 3.4 Tỷ lệ — KHÔNG có trên dây; theo ảnh luật client
- `setRate`/`setRateLabels` (BE:90-92, VC:1414-1422) **không ai gọi** (grep `rongho/` [TỰ ĐỌC]); không nhãn tỷ lệ nào trong SCN [AGENT].
- Ảnh hiện trong popup hướng dẫn `rongho/sprites/BigImages/Ig_hd.png` [TỰ ĐỌC]: **Rồng 1:2, Hổ 1:2, Hòa 1:10** "HOÀN TIỀN CỬA KHÁC THÌ
  HOÀ", **Hổ Đen / Hổ Đỏ / Rồng Đen / Rồng Đỏ 1:4**. Ảnh tutorial cũ `tut_rongho.png` ghi Hòa **1:17** "HOÀN TIỀN RỒNG HỔ KHI HOÀ" —
  không dùng (ảnh hướng dẫn đang hiện là `Ig_hd.png`; 1:17 cho người chơi lời 27 %).
- Quy ước "1:N" của client này = trả **N lần gồm vốn** (như Xóc Đĩa, `THIET-KE-XOC-DIA.md` §0).
- 🔴 **CHỦ DỰ ÁN CHỐT 2026-10-28:** theo ảnh `Ig_hd.png` — Rồng/Hổ trả 2×, Hòa 10×, cửa màu 4× (gồm vốn); **Hòa ⇒ hoàn vốn cả sáu
  cửa khác**. RTP chính xác (8 bộ bài, `THIET-KE-RONG-HO.md` §3): Rồng/Hổ/cửa màu **đúng 100 %**, Hòa **62/83 ≈ 74,70 %**.

## 4. Lệnh lên — `[6,"ShakeDisk","DragonTigerPlugin",{cmd,…}]`

| cmd | Thân | Trả lời | Nguồn |
|---|---|---|---|
| 1950 `SUBSCRIBE_INFO` | `{cmd}` | `{cmd:1950}` rồi 202 (+ 901 chỉ `ets` khi đang cược, §7) | NH:145-150; VC:510-517, 277 [TỰ ĐỌC] |
| 1951 `UNSUBSCRIBE_INFO` | `{cmd}` | gỡ watch; idempotent (client gửi hai lần); không trả lời bắt buộc (`onUnSubcribeInfo` rỗng VC:506) | NH:152-157; VC:460-466 [TỰ ĐỌC] |
| 900 `SELF_BET` | `{cmd:900,eid,v}` — `v` = giá chip đang chọn, **CỘNG THÊM** | `{cmd:900,eid,b,m,teb}` — `b` vừa đặt (client `my_bet[eid] += b`), `m` vàng sau, `teb` tổng cửa | VC:959-968, 758-769, 1474-1523 [TỰ ĐỌC] |
| 1953 `BET_MULTI` | `{cmd:1953,bs:[{eid,b}]}` — đặt lại (×1) / x2 (×2) phần cược ván trước, chỉ cửa > 0 | `{cmd:1953,m,bs:[{eid,b}]}` — client `my_bet[eid] = b` | VC:1623-1642, 753-756, 1546-1559 [TỰ ĐỌC] |
| 102 `INGAME_USER_CHAT` | `{cmd:102,mgs}`; client chặn ≥ 75 ký tự và vàng < 20.000 (ô nhập `_maxLength` 65); 16 nút emo gửi `"emo_1".."emo_16"` | phát `{cmd:102,uid,dn,mgs}` cho cả bàn (cả người viết) | NH:159-166; VC:842-846 [TỰ ĐỌC]; RHChatController.ts:110-125, RongHoUserChatTextItem.ts:62-65, SCN [AGENT] |
| 1969 `FETCH_CHAT_HISTORY` | `{cmd:1969}` (lúc vào và lúc hiện lại) | `{cmd:1969,d:[{dn,mgs}]}` ≤ 25, cũ trước; `mgs` PHẢI là chuỗi | VC:516, 278, 801-803 [TỰ ĐỌC]; RHChatController.ts:127-132, RHChatView.ts:48 [AGENT] |
| 1954 `GET_BET_HISTORY` | `{cmd:1954,limit:6,skip:6·(trang−1)}` | `{cmd:1954,items:[{sid,et,bs:[{eid,v}],wm,gS,rs,st}],count}` (§5.8) | NH:185-192; VC:692-730 [TỰ ĐỌC] |
| 1960 `FETCH_TOP` | `{cmd:1960,t:"BET"}` — người bấm Vinh danh, **và client tự gửi** ở mỗi 202, 200, 907 | `{cmd:1960,d:[{r,dN,m}]}` (§5.9) | NH:194-200; VC:541, 638, 645-668, 788 [TỰ ĐỌC] |
| 1963 `FETCH_JP_HISTORY` | `{cmd:1963,limit:4,skip:4·(trang−1)}` | `{cmd:1963,items:[…],count}` — PHẢI trả (§8) | RongHoJackpotHistoryView.ts:138-145 [AGENT] |
| 303 | (hàm có nhưng **không đường nào gọi**; `userInvitePopup` không gắn trong SCN ⇒ trả 303 làm client ném lỗi VC:923) | **không bao giờ gửi** | NH:168-175 [TỰ ĐỌC]; RongHoUserInvitePopup.ts:70, SCN [AGENT] |

Không có lệnh lên nào cho 1106 (popup người online tự phân trang 12/trang cục bộ — RongHoUserOnlinePopup.ts:41 [AGENT]).

## 5. Khung xuống — `[5,{cmd,…}]`

### 5.1 202 `INGAME_JOIN_TABLE_INFOS` — ảnh chụp bàn (VC:537-608 [TỰ ĐỌC])
```
{cmd:202, gS, rmT, sid, ps:[{uid,dn,m,a}], ruc, gr:[…], coins:[11 số], dice:{d1,d2,d3,d4,d5}, dra, tig}
```
- `gS` ∈ {4,5,6} **và** `rmT > 0` ⇒ đang cược: `continue(rmT/1000)` (gS 4: sau 1,5 s); khác ⇒ `wait()` + vẽ kết quả ván vừa rồi.
  🔴 **Server gửi 5, không bao giờ 4** (sửa 2026-10-29 sau khi thấy trên prod): với 4, client vẽ người trong `ps` TRƯỚC, rồi 1,5 s sau
  `continue()` gọi `resetAllPlayerViewAction()` xoá sạch `_playerInfo` (VC:1196-1225). Danh sách rỗng ⇒ ghế bot rơi, số online về 0,
  và mỗi khung 200 làm client gửi lại 1950 (VC:615). Các 202 trả về khởi động đồng hồ thứ hai, chồng lên đồng hồ 17 s của 904, nên
  hai bộ đếm cùng trừ `current_count_down` ⇒ số giây tụt 2/s, xuống âm. Với 5, `continue()` chạy TRƯỚC rồi mới thêm người (VC:548, 584).
- `rmT` = **mili giây** còn lại tới lúc **đồng hồ của client hết** (`RoundTimes.CountdownEnds` = mở cược + 17 s, không quá giờ khoá),
  không phải tới giờ khoá: client vào giữa ván hiện cùng số giây với client đếm từ 904 (`o /= 1e3`, VC:548). Hết đồng hồ client mà
  chưa khoá (0,5 s dư) ⇒ 202 nhánh chờ.
- **207 (số hũ) gửi TRƯỚC 202**: client chỉ cập nhật nhãn hũ ngay khi `firstTimeInGame` còn bật; cờ tắt ở cuối 202 đầu tiên
  (VC:603), sau đó mọi số hũ chờ 5 s (VC:886-891).
- `sid` = mã ván (so với `cacheID` để bật nút "Đặt lại"; VC:548, 606-607).
- 🔴 Nhánh không cược đọc **bắt buộc** `dice.d1..d5`, `dra`, `tig` (không kiểm null — thiếu là vỡ, VC:556-582) và `gr[gr.length−1]`.
- `ps` (chỉ xử lý khi KHÔNG cược hoặc lần đầu vào game, VC:584): `dn == "BC_Banker"` bị bỏ; `a` PHẢI là chuỗi ảnh đại diện (client lấy
  số sau `_` trong tên tệp − 1 làm khung, ví dụ `"avatar_5.png"` → khung 4; thiếu `a` ⇒ vỡ — RongHoPlayerView.ts:208-210 [AGENT]);
  `As`, `pid`, `id`, `r` đọc nhưng không dùng (VC:586-595, 670-680). Client tự xếp **6 người giàu nhất** vào ghế (SCN `playerViews` =
  6 + ô của mình [AGENT]; VC:676-679, 1122-1149), còn lại vào danh sách người online; tìm "chính mình" theo **`dn`** (VC:1094, 1129).
  `b:[{eid,v}]` của từng người vẽ thành chip (VC:1042-1076, §7).
- `ruc` = số người ẩn cộng vào nhãn số người (VC:599-600, 1025-1029) — gửi 0 khi liệt kê hết.
- `coins` = giá 11 nút chip (VC:548, 1424-1431); nhiều hơn 11 bị bỏ, thiếu thì nút ẩn, < 3 phần tử ⇒ giá cược = 0 (RongHoChipPanel.ts:
  36, 82, 93-102 [AGENT]).
- `gr` = danh sách kết quả cho soi cầu (§5.5) — client **cộng dồn** ở nhánh cược, **xoá rồi đặt** ở nhánh không cược (`wait()` VC:1208-1216, `setBangSoiCau` VC:1037-1040).

### 5.2 200 vào / ra (VC:614-639 [TỰ ĐỌC])
`{cmd:200,t:1,p:{uid,dn,m,a}}` / `{cmd:200,t:2,p:{uid}}`. Client xếp lại ghế khi có 202 hoặc 904 (VC:1165-1194).

### 5.3 904 `START_GAME` (VC:781-785, 1165-1194 [TỰ ĐỌC])
`{cmd:904,sid}` — hoạt cảnh "versus"; **2,5 s** sau: đếm **17 s** cứng, "Xin mời đặt cược!", máy xèng quay. Người có `forceQuit` (sau khung 7 `t:3`) rời ở đây.

### 5.4 901 `OTHERS_BET` (VC:771-775, 1561-1585 [TỰ ĐỌC])
```
{cmd:901, ets:[{eid:1,v},…,{eid:7,v}], ps:[{uid,dn,m,b:[{eid,v}]}]}
```
- 🔴 `ets` lặp theo **số ô cược (7)**, đọc `ets[i].eid` — thiếu phần tử là vỡ. `v` = **tổng cửa** (client đặt nhãn tổng khi `v > 0`).
- `ps[].b[].v` = chip **MỚI** từ lần kể trước (client vẽ một chip giá `v` cho người đang hiện; người không hiện ⇒ chỉ cập nhật vàng).
- Người cược không ở ghế: chip bay từ nút "người online" khi tổng cửa tăng (VC:1583, 1525-1544).

### 5.5 907 `FINISH_GAME` (VC:787-799, 1262-1293 [TỰ ĐỌC])
```
{cmd:907, rs:{dra,tig}, gr, wS, dice:{d1,d2,d3,d4,d5}}
```
- `rs.dra` / `rs.tig` = lá Rồng / lá Hổ (§3.2). Client: dừng đếm, dừng máy xèng; **2 s** sau lật lá Hổ, 0,87 s lật lá Rồng, 0,87 s hiện
  bên thắng (AN:222-353).
- 🔴 `gr` = **1 / 2 / 3** (Rồng / Hổ / Hòa). Client làm sáng ô `[0]` khi 1, ô `[1]` khi 2, **còn lại ô Hòa** (VC:1284-1290) ⇒ gửi 4–7 sẽ
  sáng nhầm ô Hòa. (Bảng soi cầu nhận được 1–7, SP:373, 378 — server chỉ dùng 1–3 ở cả 907 lẫn 202.)
- `wS` → `showWinStreak` (rỗng, AN:400-402) ⇒ gửi `0`.
- `dice` tuỳ chọn ở 907 (VC:797), bắt buộc ở 202; giá trị **1..5** (0 không hiện) = 5 cuộn máy xèng (§8).

### 5.6 908 `PAY_MONEY` (VC:805-830, 1295-1324 [TỰ ĐỌC])
```
{cmd:908, ps:[{dn,m,wm}], ew:[{eid,wns:[uid]}]}
```
- `ps` tra người theo **TÊN** (`getPlayer(dn)`); `m` = vàng mới, `wm` = tiền ván trả về (gồm vốn, ≥ 0, hiện "+wm").
- `ew[].eid` < 8, `wns` = uid người được trả cửa đó (chip bay về người đang hiện, BE:224-307). Cửa hoàn khi Hòa cũng là "được trả" (vốn về).

### 5.7 Khác
| cmd | Hình dạng | Nguồn |
|---|---|---|
| 1105 | `{ruc}` | VC:848-851 [TỰ ĐỌC] |
| 1106 | `{ps:[{m,dn,uid,a,id}]}` (đẩy, bỏ `"BC_Banker"`, chỉ hiện 12) | VC:853-871 [TỰ ĐỌC]; RongHoUserOnlinePopup.ts:111-123 [AGENT] |
| 1 `ERROR_MESSAGE` | `{mgs}` — 🔴 LUÔN có `mgs` (`e.length` trên `undefined` là vỡ); "Cược không hợp lệ" client CỐ Ý giấu | VC:832-836 [TỰ ĐỌC] |
| 7 `MESSAGE_INGAME` | `{message,t:3}` ⇒ hộp thoại + rời ở 904 kế | VC:944-949, 1189 [TỰ ĐỌC] |
| 369 `MAINTAIN` | `{}` ⇒ màn bảo trì, client `reconnect()` mỗi 6 s tới khi có 904 | NH:129 [TỰ ĐỌC]; RHMaintain.ts:30-63 [AGENT] |
| 310 `REFRESH_MONEY` | `{As:{gold,safe}}` | VC:412-425, 448-458 [TỰ ĐỌC] |
| 205 | không được NH định tuyến — không gửi | NH:115, 129 [TỰ ĐỌC] |

### 5.8 1954 — lịch sử cược (VC:692-751 [TỰ ĐỌC]; RHBetHistoryView/ItemView [AGENT])
`{items:[{sid,et,bs:[{eid,v}],wm,gS,rs,st}],count}`, 6 dòng/trang, `ceil(count/6)` trang.
- `sid` hiện "#sid"; `et` = mốc giờ **ms** (`new Date(et)`); `bs` PHẢI là mảng, chỉ `v > 0` hiện "Tên:số".
- `wm` = **RÒNG** (âm khi thua; client in dấu `+`/`-` — ItemView:70 [AGENT]); `gS` không hiện.
- `st == 0` ⇒ "Chờ kết quả"; khác ⇒ `rs` là **CHUỖI** mã cửa thắng ngăn bởi dấu phẩy, ví dụ `"1,4"` (Rồng thắng, lá Rồng đen), `"3"` (Hòa).

### 5.9 1960 — Vinh danh (VC:645-668 [TỰ ĐỌC]; RongHoBetRankView.ts:46-56 [AGENT])
`{d:[{r,dN,m}]}` — `dN` chữ **N HOA** (thiếu ⇒ `toString` vỡ); 10 dòng (SCN); cột "Tiền Thắng". Trả lời cho yêu cầu tự gửi (cờ
`isUpdatingRank`) chỉ gắn huy hiệu hạng 1–3 cho người đang ngồi ghế khớp `dN` (VC:649-663); hai loại trả lời phân theo THỨ TỰ ⇒ mỗi
1960 một trả lời, đúng thứ tự.

## 6. Nhịp ván (đề xuất server — chưa có số đo live)

Client: nhận 904 → 2,5 s hoạt cảnh → đếm 17 s ⇒ **client đóng cược ở 19,5 s** (VC:1180-1193). 907 → 2 s → lật hai lá (~1,7 s) → bên
thắng hiện ~3,7 s sau 907; lá biến mất 7 s sau đó (AN:354-376). 908 → chip trả bay sau 2,7 s (BE:183-186).

| Mốc | Server |
|---|---|
| 0 s | mở ván (bài đã rút), 904 |
| 2,5 s → 20 s | nhận cược (client đếm 2,5 → 19,5 s; 0,5 s dư cho lệnh gửi lúc hết giờ) |
| 20,5 s | lộ bài, 907 |
| 24,5 s | quyết toán (COMMIT) → 908 — client đã lật xong hai lá (~3,7 s sau 907) |
| 32 s | ván kế (`Games.RongHo.RoundSchedule.Default`) |

## 7. Bẫy (đọc trước khi dựng)

- **Tổng cửa trong 202 = tổng `b` của người được liệt kê** (`setCurrentBetState` đặt 0 rồi cộng, VC:1042-1076) ⇒ đang cược thì gửi
  thêm **901 chỉ có `ets`** ngay sau 202 (như Lộc Thú). `b` trong 202 được vẽ thành chip ⇒ chỉ gửi khi ván còn trong cuộc.
- **Soi cầu cộng dồn** ở nhánh cược (VC:1037-1040) và client gửi 1950 mỗi lần hiện lại ⇒ người kể nhớ **theo socket** kết quả mới nhất
  đã giao; 202 nhánh cược chỉ mang kết quả socket CHƯA có (khuôn Lộc Thú). Nhánh không cược xoá rồi đặt lại ⇒ gửi đủ danh sách.
- **202 nhánh không cược luôn cần `dice`/`dra`/`tig`** — kể cả lúc game vừa mở chưa có ván nào (khi đó server gửi nhánh cược hoặc
  một ván đã quyết toán gần nhất; không bao giờ thiếu ô).
- **`gr` của 907 chỉ 1/2/3** (§5.5).
- **Không lộ kết quả sớm:** bài rút lúc MỞ ván, lưu DB; `dra`/`tig`/`gr`/`rs` chỉ mang kết quả đã tới giờ lộ (907).
- **Tìm mình theo `dn`** (202/908 `ps`) ⇒ `dn` = `session.DisplayName`, giống 100 của sảnh; `uid` = id người chơi dạng chuỗi.
- **`ets` đủ 7**, **`mgs` luôn có**, **`a` luôn là chuỗi**, **`dN` hoa**, **`rs` là chuỗi**.
- **1960 tới dồn dập** (mỗi 202/200/907 của MỌI socket) ⇒ ngân sách theo người chơi, xếp hạng đọc từ bộ nhớ đệm.
- **Không gửi 303** (client vỡ, §4).
- Đặt lại / x2 gửi `bs` chỉ gồm cửa > 0 (VC:1627-1633) — `b` = cược ván trước × hệ số; server xét như một lô (từ chối cả lô hay
  nhận từng cửa: §THIET-KE 4.5).

## 8. Hũ — GIAI ĐOẠN 2 (chủ dự án chốt 2026-10-28: làm sau lõi, Mô hình A `docs/THIET-KE-HU.md`)

| Khung | Hình dạng | Nguồn |
|---|---|---|
| 207 tiền hũ | `{cmd:207,ba}` — `gid` đọc rồi bỏ; nhãn chạy số khi `ba` khác số đang hiện | VC:880-891 [TỰ ĐỌC] |
| 206 nổ | `{cmd:206,ba,wns:[{uid,mX}]}` — `wns` PHẢI là mảng; người trong `wns` hiện "+mX"; `uid` = mình ⇒ popup nổ hũ (đếm 0→mX, đóng sau 18 s); không phải mình vẫn chạy hoạt cảnh `show(0)` + nhạc | VC:873-919 [TỰ ĐỌC]; RHNoHuView.ts:78-103 [AGENT] |
| 1963 lịch sử | `{items:[{timestamp(ms),jackpotAmount,results:[n],blacks,winners:[{displayName,jackpotWin,betAmount}]}],count}`; `results[0]` (1..5) tô cả 5 viên; `blacks` = **mã cửa thắng 1..7** (nhãn); 4 dòng/trang (client tính trang theo /5 — lỗi gốc, giữ); chi tiết ≤ 25 người, `jackpotWin == 0` bỏ | RongHoJackpotHistoryView.ts:138-183, ItemView:94-105, JackpotRankItemView.ts:38 [AGENT] |

- Máy xèng 5 cuộn, viên `item_slot_1..5` = đen, đỏ, tím, vàng, xanh (RHJackpot_SlotMachineItemView.ts:25-30, 84-87 [AGENT]). Chữ
  luật trong SCN: **"5 màu giống nhau và trùng với cửa thắng sẽ nổ hũ"** [AGENT] — cách ghép màu ↔ cửa client không nói ⇒ chốt ở
  THIET-KE §8 (giai đoạn 2).
- Chưa có hũ (giai đoạn 1): KHÔNG gửi 206/207; 1963 trả `{items:[],count:0}`; `dice` = 5 viên ngẫu nhiên **không** cùng màu.
- **Có hũ (giai đoạn 2b, chủ dự án chốt Q5 2026-10-29; chỉ khi `Jackpot:Games:507:Enabled` bật VÀ đăng ký đóng):**
  - Ghép màu ↔ cửa: **4 vàng ↔ 1 Rồng, 3 tím ↔ 2 Hổ, 5 xanh ↔ 3 Hòa**. Đen / đỏ không bao giờ nổ.
  - `207 {ba}` đi kèm ảnh chụp bàn (sau 202, và sau 901 khi đang cược) và kèm mỗi START_GAME (904).
  - Ván nổ: `907` mang cặp lá bên thắng và `dice` 5 viên cùng màu cửa nổ. `206 {ba, wns:[{uid, mX}]}` đi ngay sau `PAY_MONEY`;
    `ba` là hũ sau lần nổ (về mầm).
  - 1963 trả trang thật: `items[]` = `{timestamp, jackpotAmount, results:[màu ×5], blacks: cửa nổ 1..3, winners}`. Tối đa 10 lần nổ
    một trang (client hỏi 4).
  - Không gửi 10000 (§9).
  - Kiểm: `SocketGatewayTests.RongHoJackpot.cs` (JSON + MessagePack), `RongHoFramesTests`.
- **Khi nào ván nổ (2c, chủ dự án chốt 2026-10-29 — Q9, Q10):** lệnh nổ của phiên đang chạy chỉ bị chặn bởi cược tiền thật
  **đúng cửa nổ** (1/2/3). Ván nổ vẫn có thể có cược thật ở cửa khác: khung 907 / 908 của ván đó như mọi ván (cặp lá bên nổ thắng,
  cược thật quyết toán theo cặp lá đó); 206 chỉ liệt kê tên ảo. Không đổi hình dạng khung nào.
- **Hũ bản 2 (2026-11-05, `THIET-KE-HU.md` bản 2; thay đoạn trên):** cược thật không còn chặn lệnh nổ.
  - Người thật cược đúng cửa nổ được chia như tên ảo, theo tiền cược.
  - `206 {ba, wns}` liệt kê cả họ, `uid` là id người chơi dạng chuỗi. `uid` là mình thì client hiện popup nổ hũ (VC:873-919).
  - Khung 206 không đổi số dư, nên tiền hũ của người thật nằm sẵn trong `m` của 908: server trả nó vào ví trước giao dịch quyết
    toán ván, và 908 đọc số dư sau quyết toán. `wm` của 908 vẫn chỉ là tiền ván trả về.
  - Lịch sử 1963 có tên người thật như mọi người. Không đổi hình dạng khung nào.
  - Kiểm: `SocketGatewayTests.A_real_player_on_the_popped_side_has_its_share_in_the_payments_gold_and_its_own_line_in_the_pop`
    (JSON + MessagePack).

## 9. Không gửi
`USER_INFO` 100 (L7 cổng Dual), 303 (§4), 205, 10000 (`JACKPOT_IN_GAME_DUAL` — chỉ có nghĩa với `DualSocket`), 900-series nhà cái bán cửa
(902/903/905/906/909-912 trong RD:226-242 — client Rồng Hổ không xử lý).

## 10. Vá client + danh mục (CHỜ ghi `docs/VA-CLIENT.md` lúc làm)

1. **Địa chỉ socket** — `RongHoNetworkHandler.ts:49`: khoá `rongho.wsURL` là khoá Tier-2 của bundle, **không có khoá backend**
   (endpoints-quy-tac [AGENT]); get-bid không có ô cho nó. Vá: khi `__EP.url('rongho.wsURL')` rỗng ⇒ dùng URL Dual get-bid đã cấp
   (`GCM.DualWSURL`, ghi từ `shakedisk_ws_url` NSB:283 [AGENT]) **bỏ phần `?token=…` cũ** (`setToken` đã gắn, NSB:78 [TỰ ĐỌC]) rồi nối
   `?token=` như cũ. Không ghi cứng tên miền (một bản phát hành phục vụ mọi tên miền). Kiểm: client thật nối `/ws/dual`, LogIn `[1,true]`.
2. **Danh mục** — `deploy/client/available-games.json:10` `gameID: 15 → 507` (tệp server phục vụ; không phải bản build client).
