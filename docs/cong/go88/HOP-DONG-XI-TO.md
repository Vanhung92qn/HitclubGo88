# Hợp đồng dây — Xì Tố đời B (Go88, Hitclub; gid client 7 ↔ mã chuẩn đề xuất 2007)

Ngày: 2026-12-14 · Trạng thái: **lead cổng duyệt 2026-12-14; L-X1–L-X6 đã trả lời (§18)** (Giai đoạn 1 của làn Game bài 2). Nội dung: dây trong bàn Xì Tố của client
đời B, và chỗ khác hợp đồng Sunwin [`../../HOP-DONG-XI-TO.md`](../../HOP-DONG-XI-TO.md).

Luật: KHÁC Sunwin ở hai điều, chủ chốt A14 ngày 2026-12-13 ([`../SO-LUAT-NHOM-A.md`](../SO-LUAT-NHOM-A.md) §16): **không trần tố 20 ×**,
và **tố từ lá thứ ba** (ba vòng cược). Bản 2007 của họ `XiTo` do làn So luật A làm, đã vào main (X1 `aaffebc0`, X2 V607); dây đời B
của nó: §18, khối "Trạng thái".
Khung bàn chung (sảnh, đặt phòng, vào / ra, dòng ghế, `200`, `203`, `204`, `5`, `698`, `699`, chat, lỗi, vào lại) viết ở hợp đồng khung
bàn đời B `HOP-DONG-BAN-CHOI` của làn Bàn game bài (nhánh `portal/card-table`). Ở đây chỉ ghi Xì Tố dùng chúng thế nào. Mục mức tố theo
khuôn chung của [`HOP-DONG-POKER.md`](HOP-DONG-POKER.md) §11.

Mục lục: 0 Tóm tắt, nguồn luật · 1 Vận chuyển, gid · 2 Phần của khung bàn chung · 3 Lá bài · 4 `202` · 5 `800` · 6 `801` · 7 `805` / `802`
lật tẩy · 8 `803` · 9 `804` · 10 Lệnh client gửi · 11 Mức tố: không kẹp, vá client · 12 Lá úp · 13 Tiền · 14 Thời gian · 15 Hành vi sẵn
của client · 16 So với Sunwin · 17 Hitclub khác gì · 18 Việc phải làm

**Nguồn.** Mã client dịch ngược, chỉ đọc: Go88 `H:\out\go88_moi_PROJECT` (HEAD `e50fabe2a`), Hitclub `H:\out\hitclub_PROJECT` (HEAD
`a2227eca9`), gốc `assets/`. Ba tệp của bundle `xito` giống hệt nhau sau khi thay `T[0-9]{3}` bằng `T###`, cùng số dòng [ĐO: `diff`
2026-12-14]; `XiToMessage`, `XiToRequestHandler` cũng vậy; hai prefab và ảnh luật trùng từng byte [ĐO: sha256] ⇒ **mọi dòng XTC, XVM, RCP,
XMS, XRH dưới đây đúng cho cả hai cổng**. Phía ta: worktree của làn (main `88fdc610`). Các tệp Xì Tố và tầng bàn dẫn ở đây không đổi trên
main tới `ec3a0802` [ĐO: `git diff --stat`].

Ký hiệu: **[ĐỌC]** người lập mở dòng đó ngày 2026-12-14 · **[ĐO]** đo bằng lệnh · **[SUY]** rút ra, chưa kiểm trên client chạy ·
**[ĐỊNH NGHĨA]** client không ràng buộc, hợp đồng tự đặt (đề xuất, lead duyệt). Mọi dòng dẫn là [ĐỌC] trừ khi ghi khác.

Viết tắt (dòng của Go88; Hitclub ở cột phải):

| Viết tắt | Go88 | Hitclub |
|---|---|---|
| XTC | `subgames/xito/scripts/T771/XiToController.ts` | `…/T772/XiToController.ts`, cùng dòng |
| XVM | `subgames/xito/scripts/T771/MainGameXiToViewModel.ts` | `…/T772/…`, cùng dòng |
| RCP | `subgames/xito/scripts/T770/RevealCardPopupController.ts` | `…/T771/…`, cùng dòng |
| RPF · XPF | `subgames/xito/_frompack/RevealCardPopup_ffe0a90b.prefab` · `…/XiToViewModel_238531d8.prefab` | cùng tệp, trùng từng byte [ĐO] |
| XMS · XRH | `scripts/T771/XiToMessage.ts` · `scripts/T771/XiToRequestHandler.ts` | `scripts/T772/…`, cùng dòng |
| GC | `scripts/T606/GameController.ts` | cùng đường; từ :289 trở đi **trừ 2** |
| GCS | `scripts/T604/GameCardSprite.ts` | cùng đường, cùng dòng |
| GPM | `scripts/T606/GamePlayManager.ts` | cùng đường; :378-386 cùng dòng |
| MCH | `scripts/T642/MessageCardGameHandler.ts` | `scripts/T643/…`; bảng `GAME` cùng dòng |
| BS | `scripts/T070/BaseScene.ts` | :393-416 → :404-427; :440 → :451 |
| TCB · RC | `scripts/T638/TableCellRoomBinhThuong.ts` · `scripts/T638/RoomController.ts` | `scripts/T639/…`: TCB cùng dòng; RC :71-74 → :68-71, :162-163 → :152-153 |
| TBV | `scripts/T631/TaoBanViewController.ts` | `scripts/T632/…`, cùng dòng |
| ẢNH | `resources/Help/luatCHoiXiTo.png` | trùng từng byte [ĐO] |

---

## 0. Tóm tắt: đời B khác Sunwin ở đâu

Mã lệnh `800`–`811` (XMS:1-16), mã `pS` 0–6, `gS` 1 / 4, bộ 32 lá, bàn chỉ 5 ghế, và các ô của `801` / `802` / `803` / `804` như hợp đồng
Sunwin [ĐỌC]. Bộ khung `XiToFrames` (`backend/src/Platform.Protocol/XiTo/XiToFrames.cs`) dùng lại. Chỗ khác:

1. **gid 7 ↔ 2007** trên dây đời B (§1): bản A14, chưa có trên main; mã 2007 lead chung xác nhận 2026-12-14 (L-X5). gid 7 trên dây Sunwin vẫn là bản Sunwin.
2. **Tố từ lá thứ ba (A14)**: `802` không bao giờ có `tP`. Ngay sau nó, trong cùng bước, một `803` mở vòng cược đầu với lá thứ ba
   [ĐỊNH NGHĨA, lead duyệt L-X1; §7, §8]. Client nhận cả hai luồng (XTC:320-326, :302-307).
3. **`pots[].id` đánh từ 1**: client lấy `id − 1` làm chỉ số ô nồi ở cả bốn chỗ đọc nồi (XTC:902, :947, :972, :1032). Sunwin đánh từ 0
   (`XiToFrames.cs:213`, `:433`) ⇒ `listPkPots[-1]` ⇒ `TypeError`, khung bỏ dở. Như Poker đời B §0 mục 1.
4. **`803.fP`, `803.tP`, `804.fP` luôn là object**: client đọc không kiểm (XTC:297-301, :330). Sunwin bỏ `804.fP` khi ván kết ngay sau lật
   tẩy. Đời B gửi chỗ giữ `{uid:""}` như Poker: client kiểm `getPlayer` ở mọi chỗ dùng dòng đó (§8, §9).
5. **`202` lúc đang chơi: dòng nào cũng phải có `cs` là mảng** (XTC:1579, :1637). **Dòng của người nhận đã được chia mà chưa chọn tẩy
   phải có `fc: -1`** (XTC:263-266 → :1661). Sunwin bỏ `cs` khi ghế không có lá ngửa và bỏ `fc` khi chưa chọn (§4).
6. **`804` thêm `iw`** trên dòng kết quả (XTC:1103), `iw = mX > 0` như Poker L1. **`rh` 9 (TPS Thượng) không có nhãn** ở client đời B
   (XTC:1128-1183 chỉ có 0–8) ⇒ gửi 8 (lead chốt L-X2; §9).
7. **Mức tố**: không kẹp (lead 14/12). Danh sách Tố của client tính **đúng** trần luật khi không có trần 20 × (§11.1), và ẩn nút Tố đúng
   lúc trần ≤ 0 (§11.2) ⇒ không vá phần tính. Nhưng **sau một lời từ chối, client khoá mọi nút tới lượt sau** (XTC:375-416, :166-170) ⇒
   vá VXT-1 như VP-1 của Poker, bắt buộc ở gói kế (lead, §11.3).
8. Khác nhỏ, server không phải làm gì: không tự nối lại khi nhận `801` lúc đang chơi; không tự gửi `699` sau `202` (mua chip đi cùng
   JoinRoom, khung chung); **không gửi đôi lệnh tự động** (khác Liêng) ⇒ không cần luật bỏ bản trùng R1, R2 (§10); 4 ô nồi (§15).

### 0.1 Nguồn của từng luật

Chủ chốt 14/12: "Luật thì theo ảnh client go88 , hitclub , còn nếu trong ảnh luật nó không có thì theo ý của bạn , còn nó có bất buộc theo
nó không tự sửa" (phiếu chung `hitgo-CHUNG.md` §9). Ảnh luật Xì Tố (ẢNH) đã xem 2026-12-14. Đối chiếu với luật Sunwin X# ở
[`../../THIET-KE-XI-TO.md`](../../THIET-KE-XI-TO.md) §3 và SO-LUAT §16:

| Luật | Nguồn | Theo | Sunwin |
|---|---|---|---|
| Chia 2 lá, "người chơi phải mở 1 lá (lá còn lại úp)" | ẢNH | ẢNH | X6: khớp |
| Rồi "chia cho mỗi người 1 lá (lá bài này sẽ lật công khai). Người chơi có thể bắt đầu tố" ⇒ tố từ lá thứ ba, ba vòng | ẢNH | ẢNH (A14 b, chủ 2026-12-13) | X8: bốn vòng, vòng 1 ngay sau lật tẩy — **KHÁC** |
| Người tố trước: "người có độ lớn bài lớn nhất"; "vòng tố đi theo chiều kim đồng hồ" | ẢNH | ẢNH | X7: khớp. Chiều: SO-LUAT §16 (bản trên nhánh `portal/rules-a-2`) đo `sit` tăng dần là chiều kim đồng hồ, với điều kiện `sit` gửi client là số ghế của ván (khung chung) |
| Chất ♠ > ♥ > ♦ > ♣ | ẢNH | ẢNH | X2: khớp |
| Thứ hạng: Thùng phá sảnh > Tứ quý > Cù lũ > Thùng > Sảnh > Xám chi > Thú > Đôi > Mậu thầu | ẢNH | ẢNH | X3: khớp. Ảnh không có "TPS Thượng" (§9) |
| Thao tác Tố, Theo, All-in, Úp; client có thêm Xem (XTC:411-417) | ẢNH + client | ẢNH | khớp |
| Trần tố | ẢNH không ghi; client không có trần 20 × (XTC:418-453) | chủ A14 a: bỏ trần 20 × | X9: 20 × — **KHÁC** |
| 32 lá 7…A | ẢNH không ghi | lead chốt 14/12 theo Sunwin (SO-LUAT §16, bản `portal/rules-a-2`) | X1 |
| Tiền sàn = `b` | ẢNH không ghi; client tự trừ đúng `b` lúc chia (XTC:733-736) | client buộc | X8: `b` |
| Phế | ẢNH không ghi | lead chốt 14/12: 2% (SO-LUAT §16, bản `portal/rules-a-2`) | X13: 2% từng nồi |
| Mức bàn, mua chip, số ghế | ẢNH không ghi; client chỉ cho bàn 5 ghế (TBV:73-79; vị trí `POS3` / `POS5`, XTC:1478-1494) | lead chốt 14/12 theo Sunwin (ảnh không ghi; P1, L-X4) | X1, X14 |
| Đồng hồ lượt 20 s, chọn tẩy 10 s | client (XTC:826, :815) | client | X14, X15: khớp |
| Hết giờ: máy lật lá thấp; máy Xem hoặc Úp | ẢNH không ghi | theo Sunwin | X6, X15 |
| Tất tay, chạy bài, nồi phụ, úp hết còn một | ẢNH không ghi (chỉ "All-in") | theo Sunwin | X10–X13 |

## 1. Vận chuyển, gid

- Socket card, zone `"Simms"`, chỉ JSON (`JSON.stringify` của mảng, XRH:28-105). Lệnh trong bàn `[5,"Simms",roomID,{cmd,…}]`, **không
  mang gid**. Khung xuống `[5,{cmd,…}]` đi qua `GameController` (GC:226) rồi tới XTC:171-191, như Poker.
- gid client **7** (`GAME.XITO`, MCH:83; `"vgcg_7"`, MCH:129). Màn bàn đặt `gameID = GAME.XITO` (XVM:15). gid 7 của Sunwin cũng là Xì Tố
  nhưng luật khác ⇒ bảng gid đời B ghi tường minh **7 ↔ 2007** (lead chung xác nhận 2026-12-14, cùng 2005 và 2008; L-X5). gid lạ không có dòng
  thì bị từ chối.
- Định tuyến `805`, `808`–`811` theo (zone, phòng → game, cmd) như mọi game bàn (`CLAUDE.md` §8). `699` là chung của Liêng, Poker, Xì Tố.
- Bộ xử lý của màn bàn (XTC:171-191): `1` lỗi (:173-175); `800`–`805`, `808`–`811`, `806`, `807`, `698` cùng vào `onXiToEventReciveHandle`
  (:176-189), nhưng nhánh chỉ có cho `800`, `801`, `803`, `802`, `804` (:279-343) ⇒ server không gửi các số còn lại cho màn bàn. `699`
  xuống do GC xử (GC:291-295 → :558-572).

## 2. Phần của khung bàn chung

Viết ở `HOP-DONG-BAN-CHOI` (làn Bàn game bài). Xì Tố dùng các khung đó như sau [ĐỌC]; thấy thiếu gì thì báo làn đó:

| Khung | Xì Tố dùng | Nguồn |
|---|---|---|
| Sảnh `300` | `[6,"Simms","channelPlugin",{cmd:300, aid:"1", gid:7}]` — `aid` là **chuỗi** | XRH:28-35 |
| Thẻ sảnh | không thẻ nào bật (`avtiveTab` toàn `false`) | RC:71-74 |
| Bấm dòng bàn | đặt phòng `315` (`bookRoom`), như Liêng, Poker | TCB:44-72 |
| Tạo bàn | **chỉ 5 ghế** (`maxPlayer1` 5, `maxPlayer2` 0); không bắt mật khẩu (TBV:122 loại `XITO`) | TBV:73-79, :122 |
| Chơi nhanh | `requestquickPlayBet(gid, bet)` ⇒ `307` có `b` | RC:162-163 |
| Trả lời `315` | ví < ngưỡng ⇒ "Bạn không đủ tiền vào phòng!"; chơi nhanh ⇒ `joinRoomAndBuyIn`; còn lại ⇒ popup mua chip | BS:393-416 (:403-404) |
| Vào bàn có mua chip | `[3,"Simms",rid,pwd,null,{m}]` (6 phần tử). 🔴 Server phải đọc `{m}` cho gid 7: làn Bàn game bài đã nhận việc cho 5 / 6 / 7 (14/12, `THIET-KE-BAN-CHOI` §9, B2) | GPM:378-386 |
| `202` phần chung | `b`, `gS`, `rmT`, `aid`, `Mu`, `hpwd`, `tfeg`, `mMBI`, `MMBI`, `ps[]` (`uid`, `C`, `m`, `pS`, `sit`, `dn`, `r`, `pi`, `pid`, `As`, `a`, `id`, `rM`, `cb`) | XTC:200-253 |
| `699` | Lên `{cmd:699, m}` (XRH:55-61; gọi ở XTC:1458-1464). Xuống `{uid, m}`: chip ghế, số tuyệt đối (GC:291-295 → :558-572) | như Sunwin |
| `698` BẮT ĐẦU | `getCmdStart()` = `START_GAME_CARD` | XTC:1732-1734 |
| `310` | `gameRutTien = true` (XTC:85) ⇒ `_realMoney = gold` | GC:936-948 |

- 🔴 **`Mu` = 5** ở mọi dòng `300`, mọi `ri`, mọi `202`, như Sunwin: client chỉ dựng vị trí `POS3` / `POS5` (XTC:117-124, :1478-1494) và chỉ
  cho tạo bàn 5 ghế. `showHideInviteBtn` bật nút mời theo `POS5` khi `maxUser` 5 (XTC:1513-1522).
- Ngưỡng client tự xét sau mỗi ván (`handlePendingPlayers`, XTC:1197-1252): 3 ván liền không thao tác ⇒ tự rời (:1211-1214);
  `_realMoney < b` ⇒ "Bạn không đủ tiền tham gia bàn chơi!" rồi tự rời (:1218-1221); chip `< b` ⇒ `withdrawMoney` (:1243 → :1495-1509): ví
  < `mMBI` ⇒ "Bạn không đủ tiền để buy-in"; bật tự mua ⇒ gửi `699` ngay; không thì popup mua chip.
- Khác Sunwin: client đời B **không tự gửi `699` sau `202`** [ĐỌC: XTC:200-276 không gọi `buyIn` hay `sendWithdrawMoneyCommom`]. Bẫy L7
  của Sunwin (`../../HOP-DONG-XI-TO.md` §9 mục 3) không áp. Ghế vào bàn đã có chip nhờ `{m}` của JoinRoom.

## 3. Lá bài

Mã `0…51`: chất `S = mã % 4 + 1`, mặt `N = ⌊mã / 4⌋ + 1`, A thành 14 (GCS:126-141). Bộ 32 lá dùng mã 0–3 (A) và 24–51 (7…K)
(`XiToWire.IsCard`, `backend/src/Platform.Protocol/XiTo/XiToWire.cs:70`): trùng Sunwin. Client đổi lá 2 thành 15 với Xì Tố (GCS:139), nhưng
bộ 32 lá không có lá 2.

Client không chấm ai thắng. Nó tự chấm nhãn bài của CHÍNH MÌNH sau mỗi lá mới bằng `MauBinhCheckCard.getMark` (XTC:633-680). Bộ chấm đó
đã đo khớp bản Sunwin trên mọi tay 2–5 lá của bộ 32 lá, 0 tay lệch, ở cả hai cổng (SO-LUAT §16).

## 4. `202` — phần riêng của Xì Tố

`onGetInGameTableInfo` (XTC:200-276) [ĐỌC]. `gS` **4** ⇒ `VIEWING`, khác ⇒ `WAITING` (:212-215).

| Ô | Đọc ở | Nghĩa | So Sunwin |
|---|---|---|---|
| `rmT` | :204-205, :216 | ms; `WAITING`: đếm ngược tới ván (`startBetting`, :273); `VIEWING`: thanh của ghế `pS` 6 (:550-552) | Giống |
| `tfeg` | :217-219 | ms; pha kết quả (`timeToFinish`) | Giống |
| `mMBI`, `MMBI` | :220-222 | ngưỡng mua chip | Giống |
| `ps[i].As` | :240-247 | 🔴 object: client gắn `rM` vào nó không kiểm (`A.rM = M`) | Giống (Sunwin gửi `{}`, `XiToFrames.cs:361`) |
| `ps[i].pi` | :235-239, :248 | `VIEWING`: `true` ⇒ vào `this.players`, `false` ⇒ hàng chờ (GC:461-465); `WAITING`: luôn `true` | Giống |
| `ps[i].cb` | :249-252 | cược của ghế trong vòng đang chạy (chỉ `VIEWING`) | Giống |
| `mb` | :255-256 | mức của vòng | Giống |
| `re` | :256, :269-271 | đưa vào `setCurrentBetStateForPlayers`; có mặt mà falsy ⇒ hiện lời "bàn đang chơi". `re:1` dùng được, **không** phải đổi thành `true` như Liêng | Giống |
| `pots` | :256-259 → `setPots` :899-928 | `[{id, m}]` nồi của các vòng trước. 🔴 **`id` từ 1** (:902); nồi `id − 1 ≥ 4` không vẽ (:904; XPF có 4 ô `listPkPots` [ĐO]) | Sunwin từ 0 |
| `ps[i].cs` | :260-268 → `setCardsForPlayer` :1575-1701 | 🔴 **mảng ở MỌI dòng**: ghế khác `e.length` (:1579), dòng mình `e.length` (:1637), không kiểm | Sunwin bỏ khi ghế không có lá ngửa (`XiToFrames.cs:375-378`) |
| `ps[i].fc` | :263-266 → :1661-1687 | dòng mình: mã lá tẩy; **−1 khi đã chia mà chưa chọn** ⇒ mở lại popup chọn (:1661-1670) | Sunwin bỏ khi chưa chọn (`XiToFrames.cs:370-373`) |

**`fc`**: client tính `D = −1`, rồi `if (!(null === L.fc && void 0 === L.dc)) D = L.fc` (:263-266). `L.dc` là lỗi gõ, luôn `undefined`, nên
`fc` vắng cho `D = undefined`, không phải −1. Khi đó dòng mình đi nhánh "đã chọn" (:1671-1687): không lá nào khớp `fc`, hai lá vào ô 1–2, ô 0
giữ hình cũ, popup chọn không mở ⇒ người chơi không chọn được, server lật lá thấp lúc hết giờ. ⇒ [ĐỊNH NGHĨA] đời B gửi **`fc: -1`** ở
dòng mình khi đã chia mà chưa chọn. Đã chọn: như Sunwin, `cs` = tẩy trước rồi các lá ngửa, `fc` = mã tẩy ⇒ tẩy ở ô 0 tô xám, lá ngửa ở ô
1… (:1671-1687).

**`cs` từng dòng** [ĐỊNH NGHĨA]: luôn là mảng; `[]` khi không có lá nào để vẽ.
- Ghế khác: chỉ lá ngửa, theo thứ tự chia (như Sunwin) ⇒ ô 0 úp (tẩy), lá ngửa từ ô 1 (:1579-1605). `[]` ⇒ hai lá úp nếu ghế đó `isReady`
  (:1606-1634).
- Dòng mình chưa được chia (người xem): `[]` ⇒ không vẽ gì (:1637-1639).
- Chỗ phải đổi: `XiToFrames.SeatRow` (:347-381) và bản snapshot của game khi bàn đang chơi mà không có ván để kể
  (`XiToGame.Snapshot`, `backend/src/Platform.GameHost/Games/XiTo/XiToGame.cs:117-127`: mọi dòng được chia, không lá ngửa ⇒ hôm nay không
  `cs`). Với `cs:[]` client Xì Tố không vỡ, nên **giữ `pi` = được chia** (khác Poker L3 phải gửi `pi:false`) [SUY; lead duyệt L-X6: e2e Giai đoạn 2 phải có ca
  vào lại hoặc ngồi xem giữa ván, không `TypeError`, ghế vẽ đúng].

**Dòng mình `pS` 6** (vào lại đúng lượt mình): client hiện bảng nút (:1688-1693), nhưng `cc.callFunc(this.nextTurn, …)` ở :1689 chỉ TẠO hành
động mà không chạy ⇒ nút Theo / Xem / Tố không được tính lại (§15 mục 4).

## 5. `800` — đếm ngược tới ván

`{cmd:800, T}` (ms) ⇒ `startBetting(T/1000)` (XTC:280-286 → :874-882). Giống Sunwin.

## 6. `801` — chia bài

XTC:287-291 → `startGame` :685-786 [ĐỌC].

| Ô | Kiểu | Nghĩa |
|---|---|---|
| `cs` | mảng | 2 mã của người nhận (`setArrayCard`, :719-722); `[]` cho ghế không được chia |
| `lpi` | mảng uid | ghế được chia: `this.AllPlayers[uid]` (:702-708) ⇒ cùng chuỗi `uid` như dòng ghế |

- Client **tự trừ tiền sàn `b`** khỏi chip mọi ghế trong `lpi` (`setBetStateForPlayer(uid, 0, b, _money − b)`, :733-736) và đặt mức = `b`
  (:697). Giống Sunwin: `m` gửi trước `801` là chip TRƯỚC tiền sàn; tiền sàn phải đúng bằng `b` của bàn.
- `this.players` = ghế trong `lpi`, cộng chính mình nếu mình không được chia; ghế khác vào hàng chờ (:700-717).
- Hết hoạt cảnh lá thứ hai của mình ⇒ `finishPhatBai` (:765, :804-818): popup chọn tẩy (:810) và đồng hồ 10 s dưới mọi ghế (:815). Trang
  không được chia ⇒ `VIEWING`, gọi `finishPhatBai` ngay (:783-785, :807-808).
- Không tự nối lại khi đang chơi (khác Sunwin `../../HOP-DONG-XI-TO.md` §4.1). Như Poker đời B.

## 7. `805` / `802` — lật tẩy

- **Lên `805`** `{cmd:805, cs:<một mã>}` (XRH:99-105): bấm một trong hai lá của popup gọi `chonLaBaiTay` (GCS:246-248) VÀ `close` của popup
  (hai `ClickEvent` trên mỗi nút lá, RPF [ĐO]) ⇒ một lần một lá. Giống Sunwin.
- **Xuống `802`** `{cmd:802, ps:[{uid, cs:<mã>}], tP?}` (XTC:313-327):
  - `ps` bắt buộc là mảng (:314); mỗi dòng `revealCard(uid, cs)` (:1702-1728), `getPlayer` có kiểm (:1704). Dòng mình: lá `cs` thành lá ngửa
    ở ô 1, lá kia thành tẩy ô 0 tô xám, đóng popup (:1705-1720). Ghế khác: ô 1 lật thành `cs` (:1722-1725). `cs` phải là **số**.
  - `tP` có ⇒ lật lá của nó rồi `nextTurn(tP.uid)` (:320-326).
- **A14 [ĐỊNH NGHĨA, lead duyệt L-X1 14/12]**: vì chỉ tố từ lá thứ ba, `802` **không bao giờ có `tP`**: `ps` = MỌI ghế được chia. Hình này
  `XiToFrames.CardsRevealed(others, first: null)` đã có (`XiToFrames.cs:57-80`). Ngay sau nó, **trong cùng bước**:
  - `803` mở vòng đầu với lá thứ ba (§8), khi ít nhất hai ghế còn cược được;
  - không thì `804` (chia nốt, so bài; X11), như Sunwin hôm nay ở ca "không ai cược được" (`Games.XiTo/Round.cs:473-480`).
- Server gửi **một** `802` khi mọi ghế đã chọn hoặc hết giờ (máy lật lá thấp hơn — X6), như Sunwin.

## 8. `803` — đổi lượt và vòng mới

XTC:292-312 [ĐỌC]: `mb` ⇒ mức vòng (:293-294); `fP.pS`, `fP.cb`, `fP.m`, `fP.uid` đọc không kiểm (:295-300) ⇒ 🔴 **`fP` là object**;
`tP.uid` (:301) ⇒ 🔴 **`tP` là object**; `setBetStateForPlayer(fP…)` (:302); có `ps` ⇒ `newTurnRound(tP.uid, ps)`, không ⇒
`nextTurn(tP.uid)` (:302-307); có `pots` ⇒ `updatePots(pots)` (:308-311).

- **Trong vòng**: `{cmd:803, fP:{uid, pS, cb, m}, tP:{uid}, mb}` — như Sunwin (`XiToFrames.Acted`, `XiToFrames.cs:88-103`).
- **Hết vòng, chia lá kế**: `{cmd:803, fP, ps:[{uid, cs, cb:0, m}], tP, mb:0, pots}` — như Sunwin (`XiToFrames.StreetDealt`, :112-155).
  `newTurnRound` (XTC:555-684):
  - tắt hai ô tự động (:556-561), đặt mức về 0 (:563), mở khoá nút (:572);
  - mỗi dòng: `cb`, `m` (:578-582); vẽ từ ô trống đầu tiên trở đi bằng `cs[ô − 1]` (:597-617) ⇒ `cs` = **mọi lá ngửa tới giờ**, theo thứ tự chia;
  - trao lượt cho `tP` ở cuối hoạt cảnh lá cuối của mỗi dòng (:620, :626);
  - 🔴 `pots[].id` **từ 1** (:947, :972); nồi mới là `id` mới; nồi `id − 1 ≥ 4` không vẽ (:949, :974).
- 🔴 **Mở vòng đầu (A14), ngay sau `802`** [ĐỊNH NGHĨA, lead duyệt L-X1 14/12]. Không có nước nào đóng vòng, nên:
  - `fP:{uid:""}`: `setBetStateForPlayer("")` ⇒ `getPlayer("")` = `undefined` (GC:396-398) ⇒ không làm gì (XTC:455-456);
  - `ps` = mọi ghế được chia `{uid, cs:[lá đã lật, lá thứ ba], cb:0, m}`;
  - `tP` = ghế mở vòng (bài ngửa mạnh nhất trong các ghế còn cược được, X7), luôn là ghế thật;
  - `mb:0`;
  - `pots:[{id:1, m: tổng tiền sàn}]`: phỉnh tiền sàn (dựng lúc chia, XTC:467-482) bay vào nồi, nhãn cược tắt (:1020-1029).
  - `XiToFrames.StreetDealt` hôm nay đòi `closing` khác null (:114) ⇒ dây đời B cần một biến thể nhận "không có nước đóng" (D3). Biến thể
    chỉ dùng cho dây đời B; bài dây Sunwin giữ nguyên byte (lead, L-X1).
- **Chạy bài** (X11: không còn hai ghế cược được): như Sunwin, không `803` nào; `804` đi thẳng với đủ 5 lá các ghế so bài
  (`Games.XiTo/Round.cs:686-692`). Không cần chỗ giữ `tP` như `753` của Poker.

## 9. `804` — kết ván

XTC:328-342 → `finishThisGame` :1070-1196 [ĐỌC]. `{cmd:804, fP, ps, pots}`:

- `fP`: nước cuối **và** dòng kết quả của ghế đó. `fP.uid`, `fP.pS`, `fP.cb`, `fP.m` đọc không kiểm (:330-333) ⇒ 🔴 **`fP` là object**.
  Client xử `ps + [fP]` (:334-338) ⇒ ghế của `fP` không lặp trong `ps`.
- 🔴 Ván kết ngay sau lật tẩy (không ai cược được): Sunwin bỏ `fP` (`XiToFrames.cs:169-176`; `Round.cs:476-480`). [ĐỊNH NGHĨA] Đời B gửi
  **`fP:{uid:""}`**: `setBetStateForPlayer` bỏ qua (:455-456), `finishThisGame` bỏ dòng có `getPlayer("")` = `undefined` (:1093),
  `latHetBai` cũng vậy (:1532). Mọi ghế thật nằm trong `ps`.
- Một dòng kết quả (`ps[i]`, và `fP`):

  | Ô | Đọc ở | Nghĩa | So Sunwin |
  |---|---|---|---|
  | `uid` | :1091-1093 | | Giống |
  | `m` | :1114, :1119 | chip sau quyết toán | Giống |
  | `rM` | :1115 | `_realMoney` (ngưỡng rời bàn :1218) | Giống |
  | `mX` | :1111, :1121-1124 | lãi / lỗ cả ván; > 0 ⇒ hoạt cảnh thắng | Giống |
  | **`iw`** | :1102-1109 | chỉ dòng của chính mình: truthy ⇒ tiếng thắng, khác ⇒ tiếng thua. [ĐỊNH NGHĨA] `iw = (mX > 0)` trên mọi dòng, như Poker L1 | **Mới** |
  | `cs` | :1115-1118 → `latBai` :883-898; `latHetBai` :1527-1574 | 5 lá, tẩy trước rồi lá ngửa theo thứ tự chia; kiểm `null` | Giống |
  | `rh` | :1128-1183 | 0 Mậu thầu … 8 Thùng Phá Sảnh; số khác ⇒ không nhãn, không lỗi | Sunwin có thêm 9 |
  | `pS`, `cb` | :330-333 | chỉ đọc ở `fP` | Giống |

- **`rh` 9** ("TPS Thượng", 10-J-Q-K-A đồng chất: `Games.XiTo/Hand.cs:52`, `:85`): client đời B không có nhãn nào cho 9, và ảnh luật cũng
  không có hạng đó. [ĐỊNH NGHĨA, lead chốt L-X2] Dây đời B gửi **8** thay 9 ⇒ người chơi thấy "Thùng Phá Sảnh". Chỉ là nhãn: server vẫn so bằng hạng 9
  nội bộ, dây đời B chỉ ánh xạ nhãn. 10-J-Q-K-A đã là thùng phá sảnh cao nhất khi so theo lá cao, nên thứ tự so không đổi.
- `pots[{id, m, uid}]` → `updatePots(pots, true)` (:338-341, :929-1068): 🔴 **`id` từ 1** (:1032); `getPlayer(uid)` có kiểm (:1039-1042);
  phỉnh của nồi bay về người lấy (:1043-1062).
- Dựng lại hàng bài: `_soVongDaTo` tăng ở lúc chia (:695) và mỗi `newTurnRound` (:562). Bằng 4 (đủ ba lần chia lá kế) ⇒ không dựng lại,
  chỉ `latBai` từng dòng có `cs` (:1115-1118). Khác 4 (ván dừng sớm, chạy bài) ⇒ `latHetBai` dựng lại cả 5 lá từ `cs` (:1085-1087). Luồng A14
  cũng có đúng ba lần chia lá kế, như Sunwin.
- Pha kết quả `tfeg` (7.000 ms như Sunwin): `handlePendingPlayers` ở `tfeg` (:1193).

## 10. Lệnh client gửi

Mọi lệnh là `[5,"Simms",roomID,{…}]` (XRH) [ĐỌC]:

| cmd | Thân | Gửi khi | Nguồn |
|---|---|---|---|
| `805` | `{cmd, cs}` | bấm một lá trong popup chọn tẩy (§7) | XRH:99-105; GCS:246-248 |
| `808` | `{cmd, b}` | TỐ lần hai (lần một mở danh sách mức); `b` = mức đã chọn, ≠ 0 — phần THÊM trên mức theo, như Sunwin | XRH:68-74; XTC:372-389 |
| `809` | `{cmd}` | THEO; hoặc ô "Theo tất" khi còn thiếu (:828) | XRH:75-80; XTC:390-397 |
| `810` | `{cmd}` | ÚP; hoặc ô "Xem–Úp" khi còn thiếu (:831-833) | XRH:81-86; XTC:398-404 |
| `811` | `{cmd}` | XEM; hoặc ô "Theo tất" / "Xem–Úp" khi đã đủ (:828, :835) | XRH:87-92; XTC:411-417 |
| `699` | `{cmd, m}` | mua chip (popup hay tự mua) — khung chung | XRH:55-61; XTC:1458-1464 |

- Không ai gọi `sendReady`, `sendReadyToDealCard` (`800`), `sendWithdrawMoney` (`806`), `sendStandUp` (`807`), `sendStart` (`698`; BẮT ĐẦU
  đi đường khung chung) [ĐỌC: tìm mọi `XiToRequestHandler.getInstance()` trong `assets/`: 6 chỗ, 5 ở XTC, 1 ở GCS].
- Nút (`nextTurn`, XTC:837-861): XEM thay THEO khi cược mình = mức vòng; TỐ ẩn khi danh sách mức rỗng hay mức cuối ≤ 0, khi không đủ để
  theo, khi `_realMoney` hoặc chip bằng 0.
- 🔴 Mỗi lệnh đặt `isClick = true` (:383, :392, :400, :413). Chỉ `initDefaultData` (:73), `newTurnRound` (:572), chia (:699), `nextTurn`
  (:841, :865) và kết ván (:1074) mở lại. Lời từ chối chỉ hiện popup (:166-170) ⇒ vá VXT-1 (§11.3).
- **Không có bản trùng tự động** (khác Liêng §10.1): ô "Theo tất" gửi một lệnh rồi `return` (:827-829); ô "Xem–Úp" khi còn thiếu gửi ÚP, tắt
  ô rồi `return` (:830-834); khi đủ gửi XEM một lần (:835); hai ô tắt ở mỗi vòng mới (:556-561) và lúc kết ván (:1079-1084). ⇒ Không cần
  R1, R2. Riêng "Xem–Úp" khi đủ: gửi `811` rồi vẫn mở nút (:835-841) ⇒ chỉ bấm TAY nhanh hơn `803` mới ra lệnh thứ hai (§15 mục 5).

## 11. Mức tố: không kẹp — server giữ luật, vá client chỗ treo nút

Theo khuôn `HOP-DONG-POKER.md` §11 (lead cổng, 2026-12-14): server từ chối TỐ ngoài khoảng; dây đời B không có cờ kẹp; client tính sai thì vá
client. SO-LUAT trên nhánh này đã ghi "không kẹp" cho Xì Tố (đầu §14.3, mục Xì Tố 7, "Việc phải làm" của §16). Làn So luật A không
chép các dòng đó sang nhánh của họ: chữ đó vào main qua nhánh này (làn So luật A báo 14/12).

Luật dùng ở dưới: bản A14, tức `RaiseRangeOf` của bản Sunwin (`Games.XiTo/Round.cs:751-764`) **bỏ trần 20 ×**: trần = min(chip mình sau
khi theo, chip-sau-khi-theo lớn nhất của ghế khác chưa úp); thấp nhất = min(`b`, trần); trần ≤ 0 ⇒ không được tố.

### 11.1 (a) Trần danh sách Tố của client = trần luật A14 [ĐỌC, G và H]

`setBetsListView` (XTC:418-453):
- trần `e` = chip mình sau khi theo (`_money − currentMaxBet + _currentBet`, :420); nếu đó là số lớn nhất trong danh sách các ghế
  `this.players` chưa úp (`state != 1`) thì lấy số lớn thứ hai (:420-431);
- các mức: `b`, `2b`, … dưới `e`, rồi chính `e`; `e ≤ b` thì chỉ có `e` (:432-443). Không giới hạn số nấc.

`this.players` trong ván chỉ gồm ghế được chia và chính mình:
- lúc chia, dựng lại từ `lpi` (:700-717);
- người ngồi vào giữa ván, và cả lúc đang chia, vào hàng chờ (GC:419-426, :461-465);
- `202` lúc đang chơi: dòng `pi:false` vào hàng chờ (XTC:235-248).

Mình không được chia thì không có lượt. Vậy trần của client **bằng** trần luật A14 khi hai bên cùng trạng thái: `e` = min(chip mình sau khi
theo, lớn nhất của ghế khác). SO-LUAT §16 từng ghi "cũng tính cả ghế ngồi chờ chưa úp": không đúng với mã, như câu cũ của Poker. Đã sửa
ở SO-LUAT cùng commit với hợp đồng này.

Mức thấp nhất client chào là `b` (`this.bet`, :432), hoặc `e` khi `e ≤ b` ⇒ trùng mức thấp nhất của luật. Các mức `2b`, `3b`… hợp lệ: luật
không đòi bước.

Trên bản Sunwin (trần 20 ×) thì danh sách vượt 20 × `b` khi chip cho phép, và các mức đó bị từ chối. Đó là lý do bàn gid 7 đời B phải chạy
bản A14, không chạy bản Sunwin.

### 11.2 (b) Trần ≤ 0 ⇒ client ẩn nút TỐ [ĐỌC, G và H]

- Tới lượt mình, `nextTurn` gọi `setBetsListView(true)` (XTC:844). `e ≤ 0` ⇒ danh sách chỉ có `[e]` (:434-435) ⇒ mức cuối ≤ 0 ⇒
  `isDisTo = true` (:444-449) ⇒ `toBtn` ẩn (:845-849).
- Nút TỐ cũng ẩn khi không đủ tiền theo (:850-854), và khi `_realMoney` hay chip bằng 0 (:859-861).
- ⇒ Client không chào TỐ khi trần ≤ 0, ở mọi lượt đi qua `nextTurn`: `803` trong vòng (:306) và cuối hoạt cảnh `803` hết vòng (:620, :626).
  Ngoại lệ duy nhất: vào lại đúng lượt mình (`202`), nút không được tính lại (§4, §15 mục 4).

### 11.3 (c) Lời từ chối: server đúng; client cần MỘT vá để nút không treo

- **Server**: `Round.Check` trả `CannotRaise` / `RaiseOutOfRange` (`Games.XiTo/Round.cs:539-549`) ⇒ `XiToWords.BadRaise`
  (`XiToRound.cs:245`). Tầng bàn chỉ gửi `[5,{cmd:1, mgs}]` cho ghế đó rồi dừng: không đổi lượt, không ghi gì (`TableActor.Round.cs:92-95`).
- **Client**: khung `1` → `handleErrorMessage` → popup `mgs` (XTC:166-175). `isClick` vẫn là `true`. Mọi nút đều đọc cờ này: TỐ (:375,
  :380), THEO (:391), ÚP (:399), XEM (:412). Vậy sau một lời từ chối, người chơi không bấm được gì tới hết 20 s, rồi máy của server xem hoặc
  úp hộ (X15). Mọi lời từ chối khác cùng đường đều bị vậy (`MustCallOrFold`, `NotYourTurn`…).
- ⇒ **Vá client VXT-1** (lead duyệt 14/12, **bắt buộc** ở gói kế; gửi làn Client): trong `handleErrorMessage` (XTC:166-170) thêm `this.isClick = false`. Sửa ở G `T771` và H `T772`,
  cùng dòng. Bảng nút còn hiện (lời từ chối không ẩn `btnToTheoUp`), nên chỉ cần mở cờ. Giống hệt VP-1 của Poker.
  - **Người chơi thấy gì khác**: sau popup lỗi, bấm lại được ngay. Trước đây phải đứng tới hết giờ.
  - **Cách kiểm**: Preview của editor, bàn thật. Tới lượt mình, gửi tay một `808` có `b` vượt trần ⇒ popup "Mức tố không hợp lệ.". Rồi bấm
    THEO ⇒ `809` đi, `803` về.
  - Trước khi có bản build vá: người chơi thấy popup rồi đứng tới hết giờ. Lead chấp nhận (L-X3), vì theo (a) lời từ chối hiếm: chỉ khi
    lệch trạng thái, hoặc vào lại đúng lượt mình mà bấm nút sai (§15 mục 4). Nhưng hết giờ khi còn thiếu cược là Úp, tức mất ván ⇒ VXT-1
    không tuỳ chọn.
  - **Tình trạng 14/12** (làn Client báo): VXT-1 và VXT-2 đã làm, mỗi vá một commit: Go88 `a3aaae20a`, `8451d7e16` (`portal/go88-m1`, `T771`);
    Hitclub `9bbc41e47`, `01a2352b6` (`portal/hitclub-m1`, `T772`). Preview đạt cả hai client:
    - VXT-1: sau lời từ chối, `isClick` về `false` (bản build chưa vá: `true`).
    - VXT-2: bốn ca (phải theo, được xem, không tố được, thiếu tiền); nút sau `202` trùng từng ô với `nextTurn`, đồng hồ `202` không đổi.

    **Chưa build**: vào lần build gộp kế. Còn phải kiểm khi có server đời B (Giai đoạn 2): `808` vượt trần rồi bấm THEO ⇒ `809` đi, `803` về.

### 11.4 Chốt kiểm (Giai đoạn 2; PostgreSQL thật)

- Bài dây đầu–cuối, JSON, dây đời B: tới lượt, gửi `808` với `b` = trần + 1.
  - Nhận đúng một khung `[5,{cmd:1, mgs:"Mức tố không hợp lệ."}]`, chỉ ở socket đó.
  - Không có `803` / `804`; lượt vẫn của ghế đó.
  - Số dòng cược và sổ cái của bàn không đổi: đếm trước và sau, trên DB.
- Cùng bài với `b` = trần ⇒ nhận. Với `b` = 21 × `b` bàn khi trần cho phép ⇒ **nhận** (không trần 20 ×); đột biến giữ `MostRaiseStakes` 20
  trong bản A14 ⇒ đỏ.
- Dây Sunwin: cùng lệnh, cùng lời từ chối, khung giữ nguyên byte, cả MessagePack lẫn JSON.

## 12. Lá úp — ai thấy gì

Như Sunwin (`../../HOP-DONG-XI-TO.md` §5). Ô mới (`fc:-1`, `cs:[]`, `iw`, chỗ giữ `{uid:""}`) không mang lá nào.

| Khung | Mang lá của | Ai nhận |
|---|---|---|
| `801.cs` | người nhận | chỉ người nhận; ghế không được chia `[]` |
| `202.ps[mình].cs` / `fc` (`re` 1) | người nhận | chỉ người nhận |
| `802.ps[].cs` | lá mỗi ghế đã chọn lật | cả bàn, cùng một lúc |
| `803.ps[].cs`, `202.ps[khác].cs` | lá ngửa | cả bàn |
| `804.*.cs`, `*.rh` | ghế còn lại lúc so bài | cả bàn |

A14: lá thứ ba đi trong `803` cùng bước với `802`, tức là sau khi mọi ghế đã chọn; không lá nào lộ sớm hơn Sunwin. Chốt (Giai đoạn 2): bộ
soi bất-can-thiệp của Sunwin chạy trên dây đời B — đổi lá tẩy của ghế khác hoặc lá chưa tới vòng ⇒ mọi khung tới X giống từng byte tới lúc
lá đó thành công khai. Đột biến: `803` gửi trước lá của vòng sau ⇒ đỏ.

## 13. Tiền trên dây

Như Sunwin (`../../HOP-DONG-XI-TO.md` §6): `m` chip ghế, `cb` cược trong vòng, `mb` mức của vòng, `pots[].m` tích luỹ, `mX` lãi / lỗ sau
phế, `rM` ví + chip, `mMBI` / `MMBI`; mọi số nguyên ≤ 2^53 − 1. Client không tính tiền ngoài trừ tiền sàn lúc chia (§6). Khác: `pots[].id`
từ 1; `iw`.

A14 [ĐỊNH NGHĨA, gửi làn So luật A]: trong pha chọn tẩy, tiền sàn là `cb` của mọi ghế và `mb` = `b`, đúng như client tự vẽ sau `801`. `803`
mở vòng đầu gom nó vào nồi 1 (`cb:0`, `mb:0`). Một `202` trong pha chọn tẩy gửi đúng như vậy, với `pots:[]`.

## 14. Thời gian

| Mốc | Đời B | So Sunwin |
|---|---|---|
| Hoạt cảnh chia tới popup chọn | 1,28 s: trễ 0,6 + 0,08, tween 0,6 (XTC:765) | Giống |
| Chọn tẩy | 10 s (XTC:815); server chờ `RevealPhase` 12,5 s (`XiToClock.cs:37`) | Giống |
| Lá mới tới lúc trao lượt | ≤ 0,84 s: trễ 0,08 × chỉ số, tween 0,6 (XTC:620, :626) | Giống |
| Lượt | 20 s cứng (XTC:826) | Giống |
| Lượt đầu vòng A14 | `802` + `803` cùng bước ⇒ chờ `TurnAfterStreet` (`XiToClock.cs:28`) như mọi vòng | Mới (luồng) |
| Pha kết quả | `tfeg` (7.000 ms); nồi bay về người lấy sau 3 + 0,07 × số phỉnh s, tween 2,5 s (XTC:1045-1047) | Giống |
| Đếm ngược tới ván | `800.T` (15.000 ms) | Giống |

## 15. Hành vi sẵn của client — ghi lại, không sửa

1. Không `try … catch` quanh bộ xử lý khung: một ô thiếu làm khung bỏ dở mà không báo gì (như Poker đời B §15 mục 1).
2. 4 ô nồi (XPF, `listPkPots` 4 phần tử [ĐO]). Bàn 5 ghế có thể có tới 5 nồi (`XiToFrames.cs:197`); nồi thứ 5 không vẽ, phỉnh của nó không
   bay (XTC:904, :949, :974, :1034). Tiền vẫn đúng ở `m` từng ghế.
3. `startGame` gán mã lá của mình vào `h.cards` (XTC:723-726), với `h` là ghế cuối của vòng `for … in` trước đó (:709) chứ không phải mình.
   Chỉ đổi hình trên trang của chính mình, không lộ lá của ai [SUY]. Có từ trước, mọi server đều vậy.
4. **Vào lại đúng lượt mình**: `cc.callFunc(this.nextTurn, …)` ở XTC:1689 không chạy ⇒ nút Theo / Xem / Tố giữ trạng thái mặc định, không
   tính lại. Bấm Xem khi phải theo ⇒ "Bạn phải Theo hoặc Úp."; với VXT-1 thì chọn lại được. Vá thêm VXT-2 (lead duyệt L-X3, cùng gói với
   VXT-1): tính nút như `nextTurn` mà không đặt lại đồng hồ.
5. Ô "Xem–Úp" khi đủ mức: gửi `811` rồi vẫn mở bảng nút (XTC:835-841). Ai bấm tay trước khi `803` về ⇒ "Chưa tới lượt của bạn." (với VXT-1
   bấm lại được). Không phải gửi đôi tự động.
6. Tự rời bàn sau 3 ván liền không thao tác khi đã ngồi (XTC:1211-1214) và khi `_realMoney < b` (:1218-1221).
7. `310` đặt `_realMoney = gold` (ví, không cộng chip; GC:936-948) trong khi `202` / `804` đặt `rM` = ví + chip — như Poker đời B §15 mục 4.
8. Nhãn bài tự chấm chỉ hiện trên trang mình (XTC:633-680); khớp server (SO-LUAT §16).

## 16. So với Sunwin

| Mục | Sunwin (`../../HOP-DONG-XI-TO.md`) | Đời B | Kết luận |
|---|---|---|---|
| Mã hoá | MessagePack, JSON | JSON | Khác (khung chung) |
| Vòng cược | bốn; vòng 1 ngay sau lật tẩy | ba, từ lá thứ ba (A14) | **Khác luật**: bản 2007 |
| Trần tố | 20 × `b`, hoặc đúng trần | không trần 20 × (A14) | **Khác luật** |
| `802.tP` | có khi có người cược được | không bao giờ | Khác (§7) |
| `803` mở vòng đầu | — | `fP:{uid:""}`, cùng bước với `802` | Mới (§8) |
| `pots[].id` | từ 0 | từ 1 | Khác |
| `804.fP` | vắng khi kết ngay sau lật tẩy | luôn object; `{uid:""}` | Khác (§9) |
| `804` dòng | `uid, pS?, cb?, m, mX, rM, rh?, cs?` | thêm `iw`; `rh` 9 → 8 (L-X2) | Đời B thêm ô |
| `202` `cs` | vắng khi không có lá ngửa | mảng ở mọi dòng | Khác (§4) |
| `202` `fc` | vắng khi chưa chọn | `-1` khi chưa chọn | Khác (§4) |
| `202.re` | `1` | `1` | Giống |
| `801` khi đang chơi | tự nối lại | không | Khác hành vi client |
| `699` sau `202` | tự gửi khi chip 0 | không; mua chip cùng JoinRoom | Khung chung |
| Danh sách Tố | khớp trần (client Sunwin vá cho 20 ×) | khớp trần A14 | Giống trần |
| `808.b` vượt trần | từ chối | từ chối | Giống |
| Lời từ chối | popup | popup, nút khoá tới lượt sau ⇒ VXT-1 | Khác hành vi client |
| Lệnh trùng tự động | — | không có | Giống |
| Ô nồi | dựng theo `id` | 4 ô cố định | Khác hình |

## 17. Hitclub khác gì

- Bundle `xito`: ba tệp giống hệt sau khi chuẩn hoá `T###`, cùng số dòng (`XiToController`, `MainGameXiToViewModel` ở `T772`,
  `RevealCardPopupController` ở `T771`) [ĐO]. Hai prefab trùng từng byte.
- `XiToMessage`, `XiToRequestHandler` (`scripts/T772/`): giống hệt [ĐO]. `GameCardSprite.chonLaBaiTay` cùng dòng (:246-248).
- Ảnh luật trùng từng byte [ĐO].
- `GameController`: Hitclub không đọc `As.chip` ở `310` ⇒ lệch dòng (bảng viết tắt); không chạm khung Xì Tố.
- `BaseScene`, `RoomController`: lệch dòng (bảng viết tắt), cùng mã ở các chỗ dẫn.

⇒ Một bảng dây đời B cho cả hai cổng.

## 18. Việc phải làm

**Phụ thuộc** (trước Giai đoạn 2):
- Bản A14 của làn So luật A; mã chuẩn **2007** (lead chung xác nhận 2026-12-14; L-X5). Bản ghi ván Xì Tố chọn luật theo gid. Yêu cầu dây cho máy mới
  [ĐỊNH NGHĨA, lead duyệt L-X1; đã gửi làn So luật A 14/12]:
  1. Bước mọi ghế đã chọn (hoặc hết giờ chọn) ra: lật tẩy không người mở cược, rồi **cùng bước** chia lá thứ ba và mở vòng đầu, không có
     nước đóng vòng. Không còn hai ghế cược được ⇒ lật tẩy rồi kết ván (chia nốt), như Sunwin.
  2. Tiền sàn: trong pha chọn, là cược của ghế và mức = `b` (§13); vòng đầu gom vào nồi.
  3. `RaiseRangeOf` không trần 20 ×.
  4. Chạy bài (X11): kết ván thẳng, như Sunwin.
- Khung chung (làn Bàn game bài): đọc `{m}` của JoinRoom cho gid 7 (đã nhận cho 5 / 6 / 7, 14/12); `sit` = số ghế của ván; `Mu` 5.

**Host:**
- H1. Bàn gid client 7 dùng bản 2007: `XiToGame` / `XiToRound` như nay, với máy A14.
- H2. Không có luật bỏ bản trùng (§10). Không kẹp (§11).

**Dây** (đời B; cách gắn theo khung bàn chung):
- D1. Dây Xì Tố chọn một lần trong `SocketDialects`: Sunwin (`XiToFrames` như nay) và đời B. Các kiểu khung (`XiToFrameTypes.cs`) dựng qua dây;
  `ToWire()` của seam đông cứng giữ chữ ký.
- D2. `pots[].id` = chỉ số + 1 ở `202`, `803`, `804`.
- D3. `803` mở vòng đầu: `fP:{uid:""}` (biến thể của `StreetDealt` không có nước đóng). `804` kết ngay sau lật tẩy: `fP:{uid:""}`. Bài dây Sunwin giữ nguyên byte.
- D4. `202` lúc đang chơi: `cs` mảng ở mọi dòng (`[]` khi không có lá), cả trong snapshot không có ván để kể; dòng mình đã chia: `fc` = mã
  tẩy, hoặc `-1` khi chưa chọn.
- D5. `804`: `iw = mX > 0` mọi dòng; `rh` 9 → 8 (L-X2: chỉ ánh xạ nhãn, so bài vẫn hạng 9).
- D6. Bảng gid đời B 7 ↔ 2007; lệnh `699`, `805`, `808`–`811` đăng ký theo bàn → game.

**Client** (gửi làn Client; ghi "người chơi thấy gì khác" trong gói soát):
- VXT-1. Mở `isClick` khi nhận lỗi `1` (§11.3). **Bắt buộc** ở gói kế (lead, L-X3).
- VXT-2 (lead duyệt L-X3, cùng gói). Vào lại đúng lượt mình: tính lại nút Theo / Xem / Tố (§15 mục 4). Kiểm bằng Preview: vào lại
  đúng lượt mình ⇒ nút đúng.
- VXT-1, VXT-2 **đã làm 14/12** (Go88 `a3aaae20a`, `8451d7e16`; Hitclub `9bbc41e47`, `01a2352b6`), Preview đạt, chờ lần build gộp kế (§11.3).
- Tuỳ chọn: vẽ đủ nồi khi quá 4 (§15 mục 2).

**Thiết lập bàn:**
- P1. Bàn Xì Tố đời B theo Sunwin: 15 mức cược (100 … 10 tr), mua chip `mMBI` 10 ×, `MMBI` 100 × mức cược, chỉ bàn 5 ghế, phế 2% từng nồi
  (X1, X13, X14). **Lead chốt 14/12 (ảnh không ghi)** (L-X4). Phế 2% và 32 lá: lead đã chốt 14/12 (SO-LUAT §16, bản
  `portal/rules-a-2`).

**Câu hỏi cho lead cổng** (đã trả lời, khối sau):
- L-X1. Luồng A14 (§7, §8): `802` không bao giờ có `tP`; cùng bước, `803` mở vòng đầu với `fP:{uid:""}`, `ps` hai lá ngửa, `mb:0`,
  `pots:[{id:1, m: tổng tiền sàn}]`. Không ai cược được ⇒ `802` rồi `804`. Đồng ý? (Không có khoảng nghỉ giữa `802` và lá thứ ba: lá
  thứ ba có hoạt cảnh riêng ≤ 0,84 s.)
- L-X2. `rh` 9 ⇒ gửi 8 trên dây đời B (§9)?
- L-X3. VXT-1 (§11.3). Trước khi có bản build vá: chấp nhận "đứng tới hết giờ sau một lời từ chối" như Poker? Có làm VXT-2 không?
- L-X4. P1 theo Sunwin?
- L-X5. Mã chuẩn 2007 cho bản A14? (Lead xin lead chung cùng 2005 của Liêng và 2008 của Phỏm?)
- L-X6. Snapshot khi bàn đang chơi mà không có ván để kể: giữ `pi` = được chia, thêm `cs:[]` mọi dòng (§4)? Client Xì Tố không vỡ với
  hình này, khác Poker L3. e2e đo hai thời điểm như Poker: vào trước khi chia, và vào giữa pha kết quả.

**Câu trả lời của lead cổng (14/12)**:
- L-X1: duyệt luồng A14. Biến thể `StreetDealt` không nước đóng chỉ cho dây đời B; bài dây Sunwin giữ nguyên byte. e2e phải thấy
  phỉnh tiền sàn bay vào nồi đúng một lần, không vẽ đôi.
- L-X2: gửi 8 thay 9, chỉ là nhãn; server vẫn so bằng hạng 9 nội bộ.
- L-X3: duyệt VXT-1 và VXT-2, gửi làn Client cùng gói, mỗi vá một dòng "người chơi thấy gì khác" kèm cách kiểm bằng Preview. Trước
  bản build vá: chấp nhận đứng tới hết giờ (lời từ chối hiếm), nhưng VXT-1 là vá bắt buộc của gói kế vì hết giờ khi thiếu cược là Úp.
- L-X4: P1 theo Sunwin; "lead chốt 14/12 (ảnh không ghi)".
- L-X5: lead cổng xin lead chung 2007 cùng 2005 và 2008. Lead chung xác nhận cả ba cùng ngày (`hitgo-CHUNG.md` §5).
- L-X6: duyệt giữ `pi` = được chia, `cs:[]` mọi dòng; vì là [SUY], e2e Giai đoạn 2 phải có ca vào lại hoặc ngồi xem giữa ván.

**Chốt kiểm khi nối** (ngoài mục 7 của phiếu chung):
- Một ván đầu–cuối trên PostgreSQL thật qua dây đời B: chia, chọn tẩy (có ghế hết giờ), `802` không `tP` + `803` mở vòng lá thứ ba, đủ ba
  vòng, tố trên 20 × `b`, tất tay + chạy bài, nồi phụ ≥ 2, `804`. Sổ cân; tiền từng ghế đúng luật bản 2007.
- `pots[].id` từ 1: bài dây; đột biến đánh từ 0 ⇒ đỏ.
- `803.fP` chỗ giữ ở vòng đầu, `804.fP` chỗ giữ khi kết ngay sau lật tẩy: bài dây; đột biến bỏ ⇒ đỏ.
- `202` lúc đang chơi: `cs` mảng mọi dòng, `fc:-1` khi chưa chọn (vào lại trong pha chọn ⇒ popup chọn mở): bài dây; đột biến bỏ ⇒ đỏ.
- Tố vượt trần bị từ chối, không ghi gì: §11.4. Không lộ: §12. Mỗi chốt có đột biến.
- Sunwin: `XiToFramesTests`, bài dây Xì Tố Sunwin, cả hai mã hoá, giữ nguyên byte.
- e2e client thật hai cổng (Hitclub qua giao diện; Go88 qua dây tới khi có bản build mới, phiếu chung mục 7.5): một ván đủ ba vòng, một ván
  chạy bài; tẩy của ghế khác lật đúng ở `804` cả hai đường dựng hàng bài (§9) [SUY cần đo]; vào lại trong pha chọn và giữa vòng; một lần tố
  vượt trần (sau bản build có VXT-1: bấm lại được ngay); phỉnh tiền sàn bay vào nồi đúng một lần ở `803` mở vòng đầu, không vẽ
  đôi (L-X1); vào lại và ngồi xem giữa ván: không `TypeError`, ghế vẽ đúng (L-X6); đối soát sổ cái sạch.

**Trạng thái (15/12, nhánh `portal/xito-genb` trên `d40cebc7`; gói gửi lead cổng)**:
- H1, H2, D1–D6 đã làm. Không đổi luật, tiền, lược đồ; không seam, không V/EF.
  - Dây chọn bằng `TableWireKind`, như Liêng và Poker: `XiToGame(gameId, wire)` (`CardTableHosting.cs:154`) → `XiToRound` → hai kiểu khung
    `StreetFrame`, `ResultFrame` mang dây (`XiToFrameTypes.cs`). Snapshot `202` đọc dây ở `TableSnapshot.Wire`.
  - Khung: `XiToFrames` có bản có tham số dây của `StreetDealt` và `Finished`; bản không tham số là Sunwin, giữ nguyên byte (hash vàng
    `XiToTableRunTests` không đổi).
  - Bảng gid đời B: `SocketDialects.cs:127` (7 ↔ 2007). Host Sunwin không tới được 2007.
  - Bot không đổi: `XiToBotPlayer` chỉ đọc `pots[].m`; `fc` −1 không phải lá; `fP.uid` "" không khớp ghế nào. Bài bot đọc ảnh chụp
    vào lại ở cả hai dây.
- Khung `200` (có người ngồi) mang dòng của `202` ⇒ lúc đang chơi cũng có `cs:[]`, như Liêng.
- Sảnh đời B không có `313` (`HOP-DONG-BAN-CHOI` §2.3). Muốn mức 100.000, client chọn dòng của danh sách `300`: mỗi mức chưa có bàn
  là một dòng pool `uC` 0. Bài PG và e2e đi đúng đường đó.
- Chốt kiểm đã có:
  - Không PG:
    - `XiToGenerationBFramesTests` (10 bài): khung từng ký tự cạnh khung Sunwin.
    - `XiTo/XiToGenerationBTests` (5 bài): `802` không `tP` → `803` `fP:{uid:""}`; ván chỉ đủ tiền sàn: `804` `fP:{uid:""}`; thùng
      phá sảnh 10→A gửi `rh` 8 mà vẫn thắng 9→K; `fc` −1 rồi mã tẩy; `cs:[]` mọi dòng.
    - `XiToTableRunTests`: ván ngẫu nhiên thêm `(2007, đời B)`, bài phải thấy đủ các ca. Bài không lộ lá đời B: hai trang chỉ khác lá
      chúng chưa được thấy nhận từng byte như nhau tới khi lá thành công khai, cả hai mã hoá.
  - PG (`GenerationBTablesOnPostgresTests.XiTo.cs`), host Hitclub thật, 4 ghế mua 100 / 20 / 40 / 60 mức:
    - Ván 1: ghế thứ tư hết giờ chọn, máy lật lá thấp hơn; `802` không `tP`; `803` lá thứ ba `fP:{uid:""}`, `pots` id 1; ba vòng; tố 21
      mức được nhận; tố trần + 1 bị từ chối chỉ tới ghế đó, không ghi gì, lượt giữ; tố đúng trần được nhận. Tất tay ra ba nồi id 1–3,
      về ba ghế khác nhau, một ghế ăn nồi 3 mà vẫn lỗ nên `iw` false.
    - Ván 2: tất tay, một ghế theo, ghế cuối úp ⇒ chạy bài.
    - Mọi dòng `804` khớp DB; không tẩy của ghế khác nào lộ trước `804` của ván; sổ cân, đối soát sạch.
  - e2e không trình duyệt (`e2e/genb-xito-wire.mjs`, `E2E_CARD_GID=7`), hai cổng: hai ván, vào lại trong pha chọn và giữa vòng, tố trần + 1
    bị từ chối, chạy bài, đối soát sạch.
  - Đột biến: xem nhật ký 15/12.
- Còn mở:
  - Bài PG chập chờn: khung `1` "bảo trì" lúc đếm ngược hết (`TableActor.Countdown.cs:77-80`), thường ở ván 2, khi máy tải nặng cả ván 1.
    Cùng gốc với các bài PG hai ván của Liêng và Poker sau `9515288c`: `GameSwitchCache` coi game là đóng khi đồng hồ ảo của test chạy quá 10 s mà lượt đọc công tắc
    chưa trả lời. Chờ lead cổng chọn cách sửa.
  - e2e qua giao diện chưa làm: phỉnh tiền sàn vào nồi một lần (L-X1), ngồi xem / vào lại không `TypeError` (L-X6), VXT-1 / VXT-2 sau
    bản build.
