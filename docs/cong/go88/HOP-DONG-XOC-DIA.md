# Hợp đồng dây — Xóc Đĩa đời B (gid client 9; Go88, Hitclub)

Ngày: 2026-12-14 · Trạng thái: lead cổng soát **ĐẠT mức nháp** 2026-12-14; L-X1–L-X3 đã trả lời, lead chung xác nhận mã 2009 kèm bốn
điều kiện (§18). **Đã nối**: XA và gói 1 (XB) trên main, gói 2 (XC) 16/12 trên nhánh `game/xocdia2009`, chờ lead gộp; công tắc 2009 vẫn
ĐÓNG (§18 "Đã làm"). Giai đoạn 1 của làn Game bài 2. Nội dung: dây của phòng Xóc Đĩa trong client
đời B, và chỗ khác bản thường Sunwin gid 9 (hợp đồng Sunwin `../../HOP-DONG-XOC-DIA.md` §11).

**Sửa 2026-12-18** (phiếu Xóc Đĩa 18/12 của chủ, lead duyệt plan cùng ngày; gói 1 của làn Xóc Đĩa 2009): bốn phòng nhà cái Long, Hổ, Sư,
Phụng đứng đầu danh sách, sáu bàn thành bàn 9 ghế, tiền vào 10 × mức (§2.1); MD5 ở Hổ, Sư, Phụng (§4.1); ô cầu sảnh đọc phòng Long
(§2.3). Khách ảo ở phòng nhà cái: gói 2 (§4.2). **Hũ Phụng** (gói 3, lead duyệt 18/12): §19.

**Sửa 2026-12-26** (chủ, đợt 4 chat 08): Hũ Phụng **chỉ nổ khi admin đặt**, hết tự nổ (§19.1); mọi `202` mang `cH`, chat cũ còn nguyên khi
vào lại (§4); khách ảo chat như người gõ thật, không nói câu mẫu nào của client (§11); ô sảnh hiện Hũ Phụng và cầu phòng Phụng (§2.3).

Xóc Đĩa là **phòng nhà cái** (trên Sunwin là `IHouseRoomGame`, `../../HOP-DONG-PHONG-NHA.md`), không phải bàn ngồi ghế. Phần riêng của
phòng nhà cái đời B viết ở đây: dòng sảnh, chơi nhanh, các khung trong phòng. Những khung dùng y hệt bàn bài thì dẫn sang hợp đồng khung
bàn đời B `HOP-DONG-BAN-CHOI` của làn Bàn game bài (cùng thư mục; nhánh `portal/card-table`, `5f38f499`): đường vào §2.2–§2.5, trả lời
`[3,…]` §2.8, trả lời `[4,…]` §2.9, phần chung của `202` §3.2, lỗi `1` / chat `102` / `200` / `206` / `205` / `310` / `317` §3.4,
vào lại §4.

Mục lục: 0 Tóm tắt, nguồn luật · 1 Vận chuyển, gid, mã chuẩn · 2 Sảnh và vào phòng · 3 Cửa, kết quả · 4 `202` · 5 `904` · 6 Lệnh cược
`900`, `909` · 7 `901` · 8 `907` · 9 `915` · 10 Đóng bàn `910` · 11 Khung chung · 12 Không lộ · 13 Tiền, phỉnh · 14 Thời gian ·
15 Hành vi sẵn của client · 16 So với Sunwin · 17 Hitclub · 18 Việc phải làm · 19 Hũ Phụng · 20 Ảnh luật

**Nguồn:** mã client Go88 `H:\out\go88_moi_PROJECT` (HEAD `e50fabe2a`) và Hitclub `H:\out\hitclub_PROJECT` (HEAD `a2227eca9`), gốc
`assets/`; phía ta: main `88fdc610`. Ký hiệu: **[ĐỌC]** người lập mở dòng đó 2026-12-14; **[ĐO]** đo bằng lệnh (diff, sha256, đọc prefab);
**[SUY]** rút ra, chưa kiểm; **[ĐỊNH NGHĨA]** client không quy định, server chọn. Mọi dòng dẫn dưới đây là [ĐỌC] trừ khi ghi khác.

Viết tắt (dòng của Go88; Hitclub ở §17):

| Viết tắt | Tệp |
|---|---|
| XDC | `subgames/xocdia/scripts/T773/XocDiaController.ts` |
| XRH · XRQ · XDT | `subgames/xocdia/scripts/T773/XocDiaResponseHandler.ts` · `…/XocDiaRequestHandler.ts` · `…/XocDiaDragonTail.ts` |
| XVM · XEB | `subgames/xocdia/scripts/T772/MainGameXocDiaViewModel.ts` · `…/XocDiaEntryButton.ts` |
| XM | `scripts/T773/XocDiaMessage.ts` |
| PUM | `scripts/T009/PopupUserBauCuaMoreNew.ts` |
| TCX · TLR · RC | `scripts/T638/TableCellRoomXocDia.ts` · `…/TableListRoomChongQuayNew.ts` · `…/RoomController.ts` |
| GC · GPM · GCM | `scripts/T606/GameController.ts` · `…/GamePlayManager.ts` · `…/GameConfigManager.ts` |
| WCH · MCH | `scripts/T642/WSCardGameHandle.ts` · `…/MessageCardGameHandler.ts` |
| CPM · GD | `scripts/T641/CommonPrefabsManager.ts` · `scripts/T063/GameDefine.ts` |
| PF | `subgames/xocdia/_frompack/XocDiaViewModel_d85f81f5.prefab` (tên theo mã dịch ngược) |
| XA | atlas `_atlas/xd.png` + `_atlas/xd.plist` |

## 0. Tóm tắt

Luật ván KHỚP họ `Games.XocDia` (SO-LUAT §20). Chủ chốt 13/12 (A17): **7 cửa**, không MD5, không hũ; chủ đổi 18/12: **MD5 ở Hổ, Sư,
Phụng**, hũ chỉ ở Phụng ("Hũ Phụng", §19) — thay A17 b, c. Bản thường Sunwin (gid 9) chỉ có
6 cửa ⇒ bàn đời B là một **bản** của họ: bàn cố định của bản thường + bố cục 7 cửa của Tứ Linh (§1, câu L-X1). Chỗ dây khác Sunwin:

1. **`907.ps[]` tra người theo `uid`**, không theo `dn` (XDC:610-640). Thiếu `uid` thì không ai được trả trên màn (không lỗi, chỉ im).
2. **Soi cầu `tr` là mảng boolean** (`true` = Chẵn), thêm **`trd`** là mảng `rt` 0…4 cho bảng "đuôi rồng" (XDC:1328-1364, XDT:8-28).
   Sunwin gửi `tr` là số `rt` — trên đời B `rt` 0 thành Lẻ, `rt` 1 và 3 thành Chẵn (ô tô theo truthy, XDC:1352-1358).
3. **Lệnh `909` ĐẶT LẠI / ĐẶT X2**: một lệnh, nhiều cửa (`{b:[{eid,v}]}`, XDC:1236-1306), trả lời `{m, ets:[{eid,b,teb}]}` (XDC:1003-1018).
   Sunwin gid 9 không có. Họ `XocDia` đã có `BetRequest` nhiều cửa nhận/từ chối TRỌN (Tứ Linh `BET_MULTI`).
4. **Lệnh `915` danh sách người chơi** có phân trang (`{pS, pI}` ⇒ `{ps, tC}`; XRQ:31-41, PUM:161-197). Sunwin: popup tự dựng ở client.
5. **Chế độ "bàn chung"** khi `Mu > 1000` (XDC:377, :1531-1546): mình + 7 người giàu nhất ngồi ghế, còn lại gom vào nút "người khác" có
   bộ đếm `tTU`. Đó đúng là cách bàn 50 chỗ của bản thường Sunwin (8 người giàu nhất ngồi ghế, `../../HOP-DONG-XOC-DIA.md` §11.10). Từ
   18/12 (chủ): bốn phòng nhà cái 50 chỗ gửi `Mu` 1001…1004 (bàn chung); sáu bàn gửi `Mu` 9 (bàn thường, 9 ghế) (§2.1). Lựa chọn 14/12
   (sáu bàn 50 chỗ dạng bàn chung + vá client VX-2) bỏ.
6. **`202` bắt buộc `coins` và `tr` là mảng** (XDC:1536, :1330); đang cược thì `ps` cũng bắt buộc (XDC:469). Thêm `b` (mức bàn, cho câu
   đóng bàn §10), `tTU`, `rsB` (§4).
7. **Đóng bàn** là `910` (XRH:43-45). Khung `7 {message, t:3}` của Sunwin trên đời B là `SERVER_MESSAGE` loại 3 = tải hộp thư (§10).
8. Không gửi: `ruc` / `1105`, `ew[].wns` (đời B không đọc). `md5`, `rs`, `rsmd5` chỉ ở Hổ, Sư, Phụng (§4.1). `iJPG`, `iJP`, `jpa`,
   `jSRs`, `jPRId`, `917`, `916` chỉ ở Phụng khi Hũ Phụng chạy (§19); phòng khác, hay công tắc hũ tắt: không ô nào.

### 0.1 Nguồn của từng luật

Chủ chốt 14/12 (phiếu chung `hitgo-CHUNG.md` §9): "Luật thì theo ảnh client go88 , hitclub , còn nếu trong ảnh luật nó không có thì theo ý
của bạn , còn nó có bất buộc theo nó không tự sửa".
- **Ảnh luật**: không có. Nút trợ giúp mở `Help/PopupHelpXocDia` (CPM:713, :778), prefab này không có ở cả hai client [ĐO: `resources/Help/`
  của cả hai chỉ có `PopupHelpXocDiaLive.prefab`] (SO-LUAT §20). Nút MD5 / hũ mở FAQ từ xa (XDC:1698-1710), không dùng.
- **Ảnh cửa** (XA; G = H từng byte [ĐO: `cmp`]): mỗi cửa mang nhãn — Chẵn "1:2", Lẻ "1:2", 3 Đỏ "1:4", 3 Trắng "1:4", 4 Đỏ "1:16",
  4 Trắng "1:16", Sấp Đôi "1:2.65" [ĐỌC: ảnh atlas, khung `khungdatcuoc_xocdia0`…`6` của bảy nút cửa trong PF]. `XEB.labelTyLeAnThua` có
  khai báo (XEB:12-13) nhưng PF không nối nhãn nào [ĐO] ⇒ nhãn chỉ là ảnh, server không đổi được.

| Luật | Nguồn | Theo |
|---|---|---|
| 4 xu; `rt` = số xu trắng 0…4; cửa thắng theo `rt` | hình cửa (số xu đỏ / trắng), cách client sáng cửa (XDC:1192-1229) | ảnh = họ `XocDia` (`Gate.cs`): khớp |
| 7 cửa, có Sấp Đôi | ảnh: 7 nút cửa; chủ chốt A17 a (13/12) | ảnh |
| **Tỉ lệ trả** | nhãn cửa `xd.png` (G = H): "1:2", "1:4", "1:16", "1:2.65"; không có ảnh luật, nhãn không nói gì về phí. Đây ĐÚNG bộ nhãn chủ đã xét ngày 2026-10-16 (`../../THIET-KE-XOC-DIA.md` §0): đọc kiểu gồm vốn; giữ nhãn, và giữ phí 1% mọi cửa: trả 1,98 / 3,96 / 15,84 / 2,64 gồm vốn (`Paytable.cs:40-46`), "đừng mở lại" | phí theo chủ 16/10 + chủ 14/12 "ảnh không ghi ⇒ lead chốt"; lead cổng và lead chung giữ 14/12 (L-X2) |
| MD5 ở Hổ, Sư, Phụng; hũ chỉ ở Phụng (§19) | chủ 18/12 (thay A17 b, c của 13/12: không MD5, không hũ) | chủ |
| Đặt cược 20 s | ảnh không ghi; client đếm `timeForBettingXD` 20 (GCM:342) | Sunwin bản thường: 20 s |
| Mức bàn, phỉnh, cược tối thiểu, không trần | ảnh không ghi | lead chốt 14/12: theo Sunwin bản thường (`XocDiaSevenGatesOptions.For`, mức `XocDiaSevenGatesWire.Stakes`; `../../HOP-DONG-XOC-DIA.md` §11.8) |
| Bốn phòng nhà cái đầu danh sách; bàn 9 ghế, tiền vào 10 × mức | ảnh sảnh thật của chủ 18/12 (`xocdiachuanhitclubgo88.png`: "Tối Thiểu $0" ở bốn dòng, "100/$1K/0/9" ở bàn) | chủ 18/12; mức, phỉnh của phòng nhà cái: làn đề xuất, lead duyệt (§2.1) |

## 1. Vận chuyển, gid, mã chuẩn

- Socket card, zone `"Simms"`, chỉ JSON. Client chỉ mở socket Xóc Đĩa riêng khi `canUseSocketXD()` (GCM:1430), tức cmd 100 có `gC.sXD`
  và hồ sơ có `urlSocketXD` (XVM:24-27). Ta không gửi cả hai (`HOP-DONG-DANG-NHAP.md`, bảng `gC`, dòng `gC.sXD`) ⇒ mọi khung đi socket card.
- gid client **9** (`GAME.XOCDIA = 9`, MCH:89; `"vgcg_9"`, MCH:135); màn đặt `gameID = GAME.XOCDIA` (XVM:28). Sunwin gid 9 cũng là Xóc Đĩa
  (bản thường, 6 cửa): **không trùng khác game**, nhưng khác luật (7 cửa).
- **Mã chuẩn — câu L-X1** (§18). Theo bảng mã chuẩn (`../README.md` §5): bản chỉ có ở cổng, cùng họ, luật khác ⇒ 2000 + gid Sunwin của họ.
  Bản thường Sunwin là gid 9 ⇒ **2009** "Xóc Đĩa · bản Hitclub/Go88" (lead cổng đồng ý, lead chung xác nhận 14/12): bàn của bản thường,
  bố cục 7 cửa (`Gates.All`); từ 18/12 thêm bốn phòng nhà cái, MD5 ở ba phòng (§2.1, §4.1). Tên bản **`SevenGates`**, chỗ chọn `XocDiaVariants` (lead duyệt 14/12). Khác `LiveSevenGates` (2306, Xóc Đĩa Live đời B): đó là lớp
  tiền Live, tỉ lệ khác; hai bản không dùng chung luật hay bảng tỉ lệ (`CLAUDE.md` §2, ngoại lệ Live). Bảng gid đời B: client 9 ↔ 2009. Phòng: `HouseRoomId.Of(2009, i)` = 2.120.090.000 + i, i 0…9 (trong dải, `HouseRoomId.cs:14-26`);
  client không đọc gì trong số phòng.
- Khung trong phòng `[5,"Simms",rid,{cmd,…}]` (XDC:1260, :1300, :1323; XRQ:31-41) **không mang gid** ⇒ định tuyến theo (zone, phòng →
  game, cmd) (`CLAUDE.md` §8). Khung xuống `[5,{cmd,…}]` → WCH:340-372 → GC:226 → XDC:199-238.
- XDC chuyển vào XRH các số `900`, `901`, `902`, `903`, `905`, `906`, `907`, `909`, `910`, `911`, `912` (XDC:200-213); XRH xử `900`, `901`,
  `907`, `909`, `910` (XRH:15-48). XDC tự xử `317` (:214-216), `915` (:217-219), `917`, `916`, `904` (:220-237). `202` và các khung chung
  đi đường của GC (`HOP-DONG-BAN-CHOI` §3.4).

## 2. Sảnh và vào phòng

Khung sảnh `[6,"Simms","channelPlugin",{…}]` và trả lời `[5,{cmd:…}]`: hình dạng chung ở `HOP-DONG-BAN-CHOI` §2.2–§2.5. Phần riêng của
Xóc Đĩa:

### 2.1 Dòng `300` của gid 9

Ô dòng `TableCellRoomXocDia.initValue` (TCX:44-113):
- Mọi dòng: nhãn mức `b`, `uC/Mu`, thanh `uC/Mu`, khoá `hpwd`; ô tiền nhỏ nhất = `mM` khi dòng không có `jpa` (TCX:45).
- `Mu ≥ 1000` và gid 9 ⇒ dòng "bàn chung" (TCX:45-100): ẩn nhãn mức `lbMucCuoc` (:46), hiện `uC` không `/Mu` (:47), thanh 0, hình bàn theo
  `uC / 600` (:56-59); ô tiền nhỏ nhất = `jpa` nếu có, không thì **ghi đè bằng số cũ của ô (0)** (:49-55); hình nền theo thứ tự dòng từ
  `listImageXDBanChung` (mặc định `"1,-1,-2,-3"`, GCM:967-976) (:62-93); biểu tượng VIP khi `b > banVipMinBet` (mặc định 4.000, GCM:272)
  (:94-100).
- Bấm dòng: `gold < mM && Mu < 1000` ⇒ "Bạn không đủ tiền vào phòng!" (TCX:131-134); không thì `[3,"Simms",rid,""]` (TCX:139; GPM:369-377).
  `rid = -1` ⇒ `308` tạo bàn với `b`, `Mu` của dòng (TCX:124-126).

Danh sách (TLR): bỏ dòng `Mu == roomMaxUserIgnore` (mặc định 103, GCM:347) (TLR:167-171); thêm dòng "tạo bàn" `rid:-1` (TLR:173-175 →
:299-341) chỉ cho mức mà mọi bàn `Mu ≤ 30` đều có người; dòng `Mu ≥ 1000` xếp trước, theo `b` (TLR:189-193).

**Phòng đời B** (chủ 18/12 theo ảnh sảnh thật `xocdiachuanhitclubgo88.png`, lead duyệt plan cùng ngày; thay lựa chọn 14/12 "sáu bàn 50
chỗ dạng bàn chung"): mười phòng, số `room` của ván, chat và lệnh admin (`XocDiaSevenGatesOptions.For`, `XocDiaSevenGatesWire`):

| `room` | Phòng | `Mu` | `b` | `mM` | Phỉnh (`202.coins`) | Chỗ thật | MD5 (§4.1) |
|---|---|---|---|---|---|---|---|
| 0…5 | bàn 100 / 1K / 5K / 10K / 50K / 100K | **9** | mức | **10 × mức** | 1 / 5 / 10 / 50 / 100 × mức | 9 | không |
| 6 | Long | 1001 | 1.000 | 0 | 13 phỉnh 1K … 500M (của Tứ Linh, `XocDiaSevenGatesWire.HouseChips`) | 50 | không |
| 7 | Hổ | 1002 | 1.000 | 0 | như Long | 50 | có |
| 8 | Sư | 1003 | 1.000 | 0 | như Long | 50 | có |
| 9 | Phụng | 1004 | 1.000 | 0 | như Long | 50 | có (và hũ, §19) |

- Mười phòng luôn chạy ván. Bàn giữ số `room` 0…5 cũ (ván, cầu, chỉnh cầu không dời chỗ); phòng nhà cái là 6…9 (V800, V801).
- [ĐỊNH NGHĨA] Phòng nhà cái gửi `Mu` 1001…1004: ≥ 1000 bật chế độ bàn chung ở cả hai chỗ đọc (`≥ 1e3` TCX:45, `> 1e3` XDC:377), bốn số
  khác nhau để client xếp đúng thứ tự (dưới). Trần chỗ thật 50, server giữ (từ chối vào khi đủ bằng `[3,false,…]`, `HOP-DONG-BAN-CHOI`
  §2.8). Client không dùng `Mu` để chặn vào phòng.
- **Thứ tự** (TLR:177-193): xếp theo `Mu`, theo `b`, theo `hpwd` hai lần, rồi bộ so của Xóc Đĩa: hai dòng `Mu ≥ 1e3` so `b` rồi `Mu`; một
  dòng `Mu ≥ 1e3` đứng trước dòng thường; hai dòng thường trả 1. Bộ so không nhất quán ⇒ thứ tự là của V8 (một đoạn chạy rồi chèn nhị
  phân, mảng < 64 phần tử): dòng thường giữ thứ tự lần xếp trước, tức theo `b`. Kết quả: Long, Hổ, Sư, Phụng (cùng `b`, `Mu` tăng), rồi
  sáu bàn theo mức. Client vẽ bốn dòng bàn chung đầu theo **thứ tự dòng**, không theo dữ liệu: `listImageXDBanChung` mặc định
  `"1,-1,-2,-3"` ⇒ ANIMBANLONG, ANIMBANHO, ANIMBANSU, ANIMBANPHUNG (TCX:62-93) ⇒ thứ tự phải đúng như trên. Kiểm:
  `XocDiaSevenGatesGatewayTests.Rooms` (chép thuật toán xếp của V8), e2e `xocdia-wire`.
- **Dòng nhà cái**: mức ẩn (TCX:46); "Tối thiểu" = `jpa` nếu có, không thì 0 (TCX:49-55) ⇒ khớp ảnh thật "Tối Thiểu $0"; `mM` 0 (TCX:131-134
  chỉ chặn dòng `Mu < 1000`, server cũng không đòi tiền vào); `jpa` chỉ ở dòng Phụng khi Hũ Phụng chạy ⇒ "Tối thiểu" hiện số hũ (§19).
- 🔴 **`b` của dòng nhà cái ≤ `banVipMinBet`** (mặc định 4.000, GCM:272; Hitclub GCM:254; hồ sơ của ta không gửi khoá này — danh sách khoá
  hồ sơ khoá bằng `GenerationBRestTests`). `b` lớn hơn bật nút `iconVip` (TCX:94-100): sp.Skeleton đó trong
  `game_chung/_frompack/IconBanCHoiXocdia_a59c585c.prefab` chỉ có `_animationName: "ANIMVIP"`, không `defaultAnimation` ⇒ vẽ tư thế dựng
  đủ 53 slot, nền BanLong / Ban_Su… chèn lệch dòng (làn Client gói X thấy trên ảnh `roomxocdia.png` 18/12, khi server còn gửi sáu bàn
  5K…100K dạng bàn chung). Trang thật không hiện VIP ở bốn dòng; lead chốt 18/12 sửa phía server, không vá client ⇒ `b` 1.000. Kiểm: bài
  `Rooms` và e2e `xocdia-wire` (mọi dòng `Mu ≥ 1000` có `b ≤ 4000`); đột biến `b` 5.000 ⇒ đỏ.
- **Dòng bàn**: `Mu` 9 (< 1000) ⇒ dòng thường: mức `b`, `uC/9`, thanh `uC/9`, "Tối thiểu" `mM` = 10 × mức (chủ 18/12: ảnh thật
  "100/$1K/0/9"); vào với số dư < `mM` ⇒ client tự báo "Bạn không đủ tiền vào phòng!" (TCX:131-134), server cũng từ chối. Bàn đầy (`uC ≥ Mu`,
  `Mu ≤ 30`) ⇒ client thêm dòng "Tạo bàn" `rid:-1` cho mức đó (TLR:299-341) ⇒ `308 {b}`: server trả bàn sẵn có của mức đó (một bàn mỗi mức,
  chủ 18/12); vào bàn đầy bị từ chối "Bàn đã đủ người.".
- Mọi dòng: `gid` 9, `rid`, `b`, `sid`, `Mu`, `uC` (người thật + khách ảo đang ở phòng), `mM`, `hpwd:false`, `inc:0`. `jpa` chỉ ở dòng
  Phụng (§19).
- Vá client VX-2 (14/12) KHÔNG còn cần: nó hiện mức và `mM` trên dòng bàn chung không `jpa` ⇒ chữ đè lên ảnh phòng nhà cái. Lead chuyển
  việc gỡ VX-2 cho làn Client gói X (18/12).

### 2.2 Chơi nhanh, vào, rời, vào lại

- Chơi nhanh: `gold < 100` ⇒ client vào thẳng dòng đầu danh sách nếu `rid > 0` (từ 18/12: phòng Long, không đòi tiền vào); khác ⇒ `307`
  `{aid:1, gid:9, inc:false}` (RC:157-180; GPM:402-410). Trả lời như Sunwin: bàn mức cao nhất mà số dư đủ `mM` (`../../HOP-DONG-XOC-DIA.md`
  §11.8 mục 3), chỉ trong sáu bàn; không đủ bàn nào ⇒ lời "cần tối thiểu" của bàn 100. `308 {b}` (Tạo bàn): bàn của mức `b`.
- Vào: `[3,"Simms",rid,""]`. Trả `[3,true,…]` rồi `202`; bị từ chối ⇒ client hiện `t[4]`; chữ đúng "Phòng không tồn tại" thì nạp lại cảnh
  (XVM:52-77).
- Rời: đang có cược trong ván (và không `misc.canForceLeave`) ⇒ client chỉ hẹn "Bạn sẽ rời phòng khi kết thúc ván." rồi gửi `[4,…]` lúc ván
  xong (XDC:1466-1482, :1384-1387). Server vẫn từ chối `[4]` khi còn cược trong ván, như Sunwin.
- Vào lại: socket card nối lại mà cmd 100 không có `lr` ⇒ client tự gửi lại `[3]` vào phòng đang xem (XVM:38-44). Có `lr` ⇒ đường chung
  (`HOP-DONG-BAN-CHOI` §4; `lr.gid` là gid client 9). Giữ chỗ 60 s của Sunwin (`XocDiaSevenGatesAway.Grace`, `XocDiaSevenGatesAway.cs:15-16`)
  dùng lại được.

### 2.3 Ô sảnh `vgcg_9`: chấm cầu và Hũ Phụng

- Cả hai lấy của **phòng Phụng** (room 9; chủ 26/12): người bấm ô rồi vào Phụng thấy đúng số hũ và cầu vừa thấy ở sảnh. Trước đó chấm cầu là
  của bàn 100 (17/12), rồi Long (18/12), và ô không có hũ. Đổi phòng là đổi hằng `SimmsJsonLobbyJackpotRows.XocDiaRoadTable`.
- Ô `vgcg_9` của sảnh thật có `soiCauData.jackpotGameID` 9, một nhãn hũ (`jackPotType: "SingleLarge"`) và 4 dòng trong bảng hũ (cả hai client,
  `../THIET-KE-SANH-DOI-B.md` §2.1, §2.3). Tất cả đọc khung `10000` của socket mini: dòng `{J, aid:1, b:0, gid:9, lRs}`, chỉ có khi công tắc
  2009 mở (đọc trong cùng câu truy vấn).
- `lRs` = số xu trắng (`rt`, 0…4) của ≤ 10 ván **đã quyết toán** gần nhất, cũ trước. Ít hơn 10 thì gửi bấy nhiêu. Ván huỷ, ván đang mở không
  vào. Client lấy `t % 2` của mỗi số (chẵn ⇒ đỏ, lẻ ⇒ trắng; `T589/LobbySoiCauManager.ts` `convertXocDiaData`).
- `J` = quỹ Hũ Phụng như phòng đã kể. 🔴 Lần nổ quyết lúc khoá cược, quỹ về mầm ngay lúc đó, còn bát mở sau ⇒ tới khi ván nổ quyết toán xong, `J`
  vẫn là số đã nổ. Hũ tắt (`Jackpot:Games:2009:Enabled`) ⇒ `J` 0.
- Mã: `XocDiaLobbyResults` (`ReadAsync`, `ReadJackpotAsync`), `SimmsJsonLobbyJackpotRows`. Kiểm: `XocDiaLobbyResultsTests` (PG),
  `SocketGatewayTests.GenerationBXocDiaLobby` (JSON đầu–cuối: số hũ, chỉ phòng Phụng, bỏ ván huỷ, đúng thứ tự, đúng 10).

## 3. Cửa, kết quả

`eid` = thứ tự nút trong mảng `listBtnEntry` của PF: `listBtnEntry[i].init(this, i)` (XDC:250-254), nút bấm gửi `onBeatting(index)`
(XEB:61-63). Bảy nút theo thứ tự [ĐO: đọc mảng `listBtnEntry` của PF qua `__id__`]: `Btn4Red`, `Btn3red`, `btnChan`, `Btn3White`,
`Btn4White`, `BtnLe`, `Btn2red`. Cách client sáng cửa ở `showResult` (XDC:1192-1229): `rt` chẵn ⇒ cửa 2, lẻ ⇒ cửa 5; rồi cửa `rt`, riêng
`rt` = 2 ⇒ cửa 6. Vậy:

| eid | Nút (PF) | Cửa | Thắng khi | Trả gồm vốn (`Paytable.cs:40-46`) | Nhãn ảnh |
|---|---|---|---|---|---|
| 0 | `Btn4Red` | 4 Đỏ | `rt` = 0 | 15,84 | 1:16 |
| 1 | `Btn3red` | 3 Đỏ | `rt` = 1 | 3,96 | 1:4 |
| 2 | `btnChan` | Chẵn | `rt` ∈ {0, 2, 4} | 1,98 | 1:2 |
| 3 | `Btn3White` | 3 Trắng | `rt` = 3 | 3,96 | 1:4 |
| 4 | `Btn4White` | 4 Trắng | `rt` = 4 | 15,84 | 1:16 |
| 5 | `BtnLe` | Lẻ | `rt` ∈ {1, 3} | 1,98 | 1:2 |
| 6 | `Btn2red` | Sấp Đôi | `rt` = 2 | 2,64 | 1:2.65 |

Bảng `eid` trùng `Gate` của họ (`Games.XocDia/Gate.cs`, `Gates.All`) và Tứ Linh (`../../HOP-DONG-XOC-DIA.md` §9).
Hoạt cảnh xu theo `rt` 0…4: "4 Red", "3 Red 1 White", "2 Red 2 White", "3 White 1 Red", "4 White" (XDC:1194-1210).

## 4. `202` — ảnh chụp phòng

`onGetInGameTableInfo` (XDC:376-467); phần chung (`cH`, `hpwd`, `aid`…) ở `HOP-DONG-BAN-CHOI` §3.2. 🔴 Client đời B không bắt lỗi quanh bộ
xử lý khung (`HOP-DONG-BAN-CHOI` §1): ô đọc không kiểm mà thiếu thì cả khung bị bỏ dở.

| Ô | Đọc ở | Nghĩa | Gửi |
|---|---|---|---|
| `md5` | :377 `nodeMd5.active` = khác rỗng; :417 (đang cược) | ô MD5 | Hổ, Sư, Phụng: khi phòng có ván (§4.1); Long, bàn: **không** ⇒ ẩn ô MD5 |
| `rs` | :434 (ngoài pha cược) → `updateMD5Result` | chuỗi gốc của MD5 | Hổ, Sư, Phụng: chỉ khi ván cuối ĐÃ mở bát (cùng lúc `rsB`, §4.1, §12) |
| `iJPG`, `jpa`, `jSRs` | :377, :436-446 | hũ | chỉ Phụng khi Hũ Phụng chạy (§19); phòng khác **không** ⇒ ẩn hũ |
| `Mu` | :377 `setIsBanChung(Mu > 1e3, …)` (XDC:1531-1546) | chế độ bàn chung | bàn 9 ⇒ bàn thường, 9 ghế, nút mời thứ 9; phòng nhà cái 1001…1004 ⇒ bàn chung (§2.1) |
| `coins` | :377 → :1536 `e.length` **không kiểm**; :407 → :1114-1149 | phỉnh của bàn, tăng dần | **luôn**, mảng (§13) |
| `gS` | :380-382 | 4, 5, 6 ⇒ đang cược | 4 khi cược, 0 khi khác (như Sunwin) |
| `ps[]` | :383-400 → GC:440-445 → :338-375; :432 → :469 `t.ps.filter` **không kiểm** khi đang cược | người trong phòng | **luôn**, mảng; mỗi dòng `{uid, dn, m, a, b}` |
| `ps[].dn` | :343 `localeCompare` **không kiểm** | tên | luôn (chuỗi) |
| `ps[].b` | :349-372 (mình), :431 → :1036-1060, :468-487 | `[{eid, v}]` TỔNG người đó trên cửa ván này | luôn, `[]` giữa hai ván |
| `b` | :402 | mức bàn; chỉ dùng trong câu đóng bàn (§10) | **gửi** (Sunwin không gửi) |
| `tTU` | :404-406 → :1019-1026 | tổng người trong phòng; bàn chung hiện `tTU − 8` | gửi: người thật + khách ảo |
| `tr` | :409 → :1328-1332 `t.length` **không kiểm** | soi cầu: **boolean**, `true` = Chẵn; cũ → mới; client vẽ 32 ô cuối (:268-277, :1340-1360) | **luôn**, ≤ 32 [ĐỊNH NGHĨA] |
| `trd` | :409 → :1333-1337 → :1363 | đuôi rồng: `rt` 0…4, cùng ván với `tr` (XDT:8-28) | gửi, cùng danh sách |
| `cH` | Hitclub `T606/GameController.ts:352-359`, Go88 `:354-361` → `T097/ChatController.ts:201-307` | lịch sử chat `{uid, tst, mgs, fu}`; client **xoá sạch khung chat ở mỗi `202`** rồi đổ lại từ đây | 50 câu cuối của phòng, cũ trước (khung chat của Xóc Đĩa giữ 50 dòng, `ChatInGamePopupBauCua` `totalChatItem`); ít hơn nếu núm `history_lines` đặt. Phòng chưa có câu nào ⇒ không gửi ô. `fu` là tên (chuỗi); câu không có tên người nói bị bỏ |
| `rmT` | :415-417 | ms còn lại của pha cược; client đếm `rmT / 1000` trên thanh 20 s | như Sunwin |
| `ets[]` | :424-430 | `{eid, v}` tổng cửa; chỉ đặt khi `v > 0` | đủ 7 cửa |
| `rsB` | :434-436 | ngoài pha cược: `rt` của ván vừa mở bát ⇒ client vẽ bát mở, không ghi soi cầu (`showResult(…, true)`, :1216) | chỉ khi ván cuối ĐÃ mở bát (§12) |

- Không có dòng của mình trong `ps` ⇒ client tự thêm `{uid, a, dn, m: gold}` (:392-399). Server vẫn gửi dòng của người nhận.
- 202 `ps` có thể giữ như Sunwin (14 người giàu nhất, `../../HOP-DONG-XOC-DIA.md` §11.10): client tự ẩn từ người thứ 15 (:349), danh sách
  đủ đi bằng `915` (§9).
- Đang cược, phần cược của mình đi qua `betResponse` hai lần (:357 lúc dựng người, :482); lần đầu bị `hideLabels` xoá khỏi nhãn (:411-414;
  XEB:22-27) nên nhãn đúng, chỉ `shakeDiskBets` của mình gấp đôi — nó chỉ dùng để trừ trong `901` dòng của chính mình, mà dòng đó không
  vẽ gì (§7). Ghi lại, không sửa (§15).

### 4.1 MD5 ở Hổ, Sư, Phụng (chủ 18/12)

- Ô MD5 hiện khi `202.md5` khác rỗng (XDC:377). Đang cược: client gõ `md5` (XDC:417, `updateMD5New` :1626-1644); ngoài pha cược: `rs` khác
  rỗng ⇒ client in chuỗi gốc (`updateMD5Result`, :434, :1646-1690), rỗng ⇒ xoá ô. `904.md5` (XDC:568) và `907.rsmd5` (XDC:1231-1233) cập
  nhật ô giữa ván. Bấm ô: chép `md5` hoặc chuỗi gốc (:1614-1624). Trang trí MD5 của phòng (`listTrangTriBanMd5`) bật theo ảnh dòng mà sảnh
  đã gán cho `roomID` (ANIMBANHO / ANIMBANSU / ANIMBANPHUNG, :447-463) ⇒ đúng ba phòng khi thứ tự dòng đúng (§2.1).
- Cam kết: của họ `XocDia` (`Games.XocDia/RoundDraw.cs`): gieo lúc MỞ ván, `md5` = md5 hex thường của chuỗi gốc **`"c1-c2-c3-c4|key"`**
  (bốn xu 0 đỏ / 1 trắng, khoá 32 ký tự chữ-số) [ĐỊNH NGHĨA, chủ 18/12 Q6: giữ chuỗi của họ, không nhãn "[2D - 2T]"]. Client tìm nhãn
  "[4T]", "[2D - 2T]"… để cắt gọn chuỗi dài (:1648-1670); không có nhãn ⇒ in nguyên 40 ký tự. Cột `game.xocdia_round.result_key`, `md5`
  (V023, `CHECK md5 = md5(coins || key)`) đã có cho mọi ván 2009 từ trước; gói 1 chỉ gửi ra dây. Không migration.
- Gửi: `904.md5` (mọi ván, phòng 7…9); `202.md5` khi phòng có ván; `202.rs` + `rsB` khi ván cuối đã mở bát; `907.rsmd5` = chuỗi gốc. Long và
  sáu bàn không gửi ô nào trong ba (`XocDiaSevenGatesTableOptions.Md5Shown`). `rs` thiếu `rsB` hay thiếu `md5` ⇒ khung ném lỗi
  (`XocDiaSevenGatesFrames.JoinTableInfo`).
- 🔴 **Chỉnh cầu làm lệch MD5** (chủ 18/12 Q5, chấp nhận như Tài Xỉu MD5): set cầu / auto thua áp lúc KHOÁ ván (V090) ⇒ bộ lưu ván đặt xu
  mới, giữ khoá, tính lại `md5` trong DB (`XocDiaRoundStore.cs:469-471`). `md5` đã gửi lúc `904` là của bát cũ ⇒ ở ván bị chỉnh, `md5(rsmd5)` ≠ `md5` người chơi thấy lúc cược.
  `202` vào sau lúc khoá mang `md5` mới. Ván không chỉnh: luôn khớp.
- Kiểm: `XocDiaSevenGatesGatewayTests.Rooms` (PG, JSON đầu–cuối): `904.md5` ở Hổ = `md5` của ván trong DB; Long không `md5`; vào lúc cược có
  `md5`, không `rs`; `907.rsmd5` = xu + khoá của ván trong DB, `md5(rsmd5)` (PostgreSQL) = `md5` đã gửi, tổng xu = `rt`; Long không `rsmd5`;
  vào lúc bát mở: `md5`, `rs`, `rsB` ở Hổ, không ở Long. `XocDiaSevenGatesFramesTests`: `rs` chỉ khi bát mở. e2e `xocdia-wire` bước 7: một ván
  ở Hổ qua host thật. Đột biến: `Md5Shown` ở Long ⇒ đỏ; `rs` lúc cược (người kể) ⇒ đỏ ở chốt khung; bỏ cả chốt khung ⇒ đỏ ở bài dây.

### 4.2 Khách ảo ở bốn phòng nhà cái (gói 2, chủ 18/12; lead duyệt, cách A)

- **Chỉ bốn phòng nhà cái** có khách ảo; sáu bàn 9 ghế chỉ có người thật (như Hitclub: bàn 0/9, 1/9). Khách là tên kind 3 của dòng 2009
  trong bản cài đặt bot (trang "Bot & bàn ảo", `../../THIET-KE-QUAN-LY-BOT.md` §11, §16; V802), **chỉ hiển thị**: tiền ảo trong RAM, cược
  ảo vào `ets` / `901` / `ps[].b`, trả ảo trong `907`; **0 dòng DB, 0 bút toán** (`XocDiaSevenGatesGatewayTests.Virtual`: sau một ván
  có khách cược, `game.xocdia_round_player` và sổ cái không có dòng nào của khách).
- Người lúc đông (đỉnh của ngày chung), số chủ đếm trên danh sách Hitclub: **Long 18, Hổ 10, Sư 12, Phụng 567**
  (`XocDiaSevenGatesVirtualShape.GuestsAtPeakByTable`). Mỗi phòng có **8 khách quen** (chỗ "Ghế" của dòng: 32 tên, ở 10 phút), có mặt
  mọi giờ; còn lại là khách đứng (chỗ "Khách": 575 lúc đông, ở 15 phút, co theo ngày chung). Tổng 607 lúc đông. `tTU`, `uC` của dòng
  sảnh và `915` đếm cả khách.
- Tiền [ĐỀ XUẤT, như Tứ Linh]: Long, Hổ, Sư là phòng nhỏ của Tứ Linh: khách 1–20 tr, trung vị 4 tr, ghế ≥ 1 tr; Phụng là phòng Hoàng
  Kim Long: khách 5–200 tr, trung vị 50 tr, ghế ≥ 100 tr. Khách đứng không bao giờ giàu hơn khách ngồi ghế (sàn cược ghế,
  `../../THIET-KE-BOT-CHUNG.md` §3.1). Tiền khách là bội 100; mỗi lần bấm và tiền đám đông là bội 1.000 (phỉnh phòng nhà cái, §13).
- **Ghế trống**: phòng của một tên rút theo tỉ lệ (`XocDiaGuests.At`) ⇒ số khách quen của một phòng dao động quanh 8. Ở Hổ: lúc đông
  (10 người) khoảng **22%** số ván có ít nhất một ghế trống; lúc vắng nhất (8 khách quen, dưới 1 người đứng) khoảng **37%**. Muốn ít ghế
  trống hơn: tăng "Ghế" của dòng 2009 trên trang "Bot & bàn ảo" (vd. 32 → 48 ⇒ ~12 khách quen mỗi phòng), mọi phòng cùng tăng; bản
  mới qua luật Σ ≤ 0,5 như mọi lần lưu. Chủ giữ số đỉnh của mình (lead 18/12).
- Công tắc chính: `XocDia__SevenGates__Bots__Enabled` trong compose (`XocDiaSevenGatesHosting.BotsEnabledKey`), mặc định tắt; mọi núm
  khác (cỡ, chat, % khách cược) ở bản cài đặt bot. Ba khoá cũ `XocDia:SevenGates:Virtual:*` bỏ.

## 5. `904` — mở ván

`startGame` (XDC:522-574): xoá phỉnh, hoạt cảnh lắc 0,3 + 2,8 + 0,2 = **3,3 s** (:532-536), rồi đếm cược `timeForBetting`
(= `timeForBettingXD` 20, XDC:316) (:537). Tự "Đặt lại" chỉ khi bật tự cược, mà nút tự cược chỉ hiện khi có hũ
(`nodeAutoCuoc.active = nodeHu.active`, :543-556). Đọc `t.md5` (:568): chỉ Hổ, Sư, Phụng (§4.1). Đọc `t.B` (:529), không dùng. ⇒
`{cmd:904}` như Sunwin; `{cmd:904, md5}` ở ba phòng MD5.

## 6. Lệnh cược

### 6.1 `900` — một cửa

- Lên: `{cmd:900, eid, v}` — `v` = phỉnh đang chọn (XDC:1310-1326). Client tự chặn: ngoài pha cược / đang lắc ("Ván chơi chưa bắt đầu!"),
  10% cuối thanh ("Nhà cái đã ngừng nhận cược!"), `gold < v` ("Bạn không đủ số dư") (:1311-1317). Không bao giờ gửi `v` 0.
- Xuống (người gửi): `{cmd:900, eid, b, m, teb}` → `betResponse` (XRH:22-29; XDC:866-884): `b` cộng vào nhãn cược của mình (XEB:56-59),
  `teb > 0` ⇒ đặt tổng cửa. `m` không dùng cho chính mình. ⇒ như Sunwin: `b` = phần vừa thêm, `m` = số dư sau, `teb` = 0 (`901` kế báo tổng).
- Số dư của mình: client không tự trừ, cũng không tự xin `310` như client Sunwin. Nó nhận `317` mà phương ngữ đời B đẩy khi sổ cái đổi số dư
  (`HOP-DONG-DANG-NHAP.md`, dòng 317 REFRESH_MONEY_SYN) ⇒ `gold`; trong pha đếm, XDC còn đặt nhãn ghế mình (XDC:214-216).
- Từ chối: lỗi `1` `{mgs}` (phần chung). Lời như Sunwin (`XocDiaMessages`).

### 6.2 `909` — ĐẶT LẠI, ĐẶT X2 (mới so với Sunwin gid 9)

- Lên: `{cmd:909, b:[{eid, v}]}`, mỗi cửa một lần, chỉ cửa có `v > 0`:
  - "Đặt lại" (`reBet(1)`, XDC:1278-1309): cược của ván trước (`_lastBets`, ghi lúc `907`, :585-596), mỗi cửa `v` = cược cũ;
  - "Đặt X2" (XDC:1236-1267): còn cược trong ván ⇒ gửi cược hiện tại từng cửa (thêm bằng chừng đó, tức gấp đôi); chưa cược ⇒ `reBet(2)` =
    cược ván trước × 2.
  - Client chặn như `900`, cộng "Bạn không đủ tiền đặt cược!" khi tổng > `gold` (:1256-1258, :1296-1299).
- Xuống: `{cmd:909, m, ets:[{eid, b, teb}]}` → `rebetRespone` (XDC:1003-1018): mỗi phần tử gọi `betResponse(mình, m, b, eid, teb)` ⇒ như
  một `900` mỗi cửa. `b` = phần vừa thêm trên cửa đó; `teb` = 0 (như `900`).
- Tiền: **một `BetRequest` nhiều `BetIncrement`**, nhận hoặc từ chối TRỌN (`Games.XocDia/BetAdmission.cs:5-14`). Một giao dịch sổ cái như
  mọi lô của `XocDiaBetWriter`. Cửa lặp hay `v ≤ 0` ⇒ lệnh sai dạng (client không gửi).
- Từ chối: một lỗi `1` cho cả lệnh; thiếu tiền cho cả lệnh ⇒ lời thiếu số dư như `900`.
- Ngân sách lệnh: `909` tính một lệnh trong ngân sách cược `XocDiaClassicGame.Bets` (`XocDiaClassicGame.cs:29`).

## 7. `901` — cược của người khác

`otherBet` (XDC:1030-1076):
- 🔴 XRH bỏ mọi `901` đến cách cái trước dưới **200 ms** (XRH:30-37). Sunwin kể mỗi 500 ms trong pha cược
  (`XocDiaClassicNarrator.BettingEvery`, `XocDiaClassicNarrator.cs:48`) ⇒ giữ nhịp đó, không gửi dày hơn.
- Bỏ qua cả khung khi thanh còn < 5% hoặc không đếm (`isEndCountdown`, :1035, :1803-1805; `getPercenntPlay` trả 0 khi thanh tắt, :1027-1029).
- `tTU` (tuỳ chọn) ⇒ bộ đếm.
- `ps[]` (tuỳ chọn): `{uid, m, b:[{eid, v}]}` — `v` = TỔNG người đó trên cửa; client bay phần chênh với cái đã vẽ (:1048), đặt tiền `m`
  cho người khác (:877-878). Không đọc `dn`. `uid` không có trong danh sách client ⇒ bỏ dòng (:1040-1041).
- `ets[]` (tuỳ chọn): tổng cửa; phần chênh với số đã có phỉnh ⇒ phỉnh vô danh bay từ góc "người khác" khi thanh còn > 10% (:1061-1073).
  Vì vậy đời B **không cần** dòng đám đông `{uid:"0"}` của Sunwin (gửi thì bị bỏ vì không có người `"0"`).

## 8. `907` — mở bát và trả

`finishThisGame` (XDC:575-667):

| Ô | Đọc ở | Nghĩa | Gửi |
|---|---|---|---|
| `rt` | :578, :581 | số xu trắng 0…4 ⇒ hoạt cảnh, sáng cửa, ghi soi cầu (`true`/`false` theo chẵn lẻ, `rt` vào đuôi rồng, :1216-1223) | luôn |
| `ps[]` | :576, :610 `i.length` **không kiểm** | người được trả | **luôn**, mảng (có thể rỗng) |
| `ps[].uid` | :612, :627 `getPlayer(uid)` | 🔴 tra người theo **uid** | luôn (Sunwin tra `dn`) |
| `ps[].m` | :629-630 | số dư sau quyết toán; dòng của mình ⇒ `gold` (:804-807) | luôn, số đọc sổ cái sau quyết toán |
| `ps[].wm` | :635 | tiền ván trả về; hiện trên người thắng khi `> 0` (:691-699, :763-768; GC:1105-1118) | như Sunwin: GỒM VỐN [SUY, như `../../HOP-DONG-XOC-DIA.md` §11.9] |
| `ew[]` | :577, :826-833 `t.length` **không kiểm** | cửa thắng `{eid}`; phỉnh ở cửa không có trong `ew` bay về nhà cái (:837-845) | **luôn**: mọi cửa thắng của `rt`, có người cược hay không |
| `wm` (gốc khung) | :601-603, :617-624 | chỉ dùng khi dòng của mình vắng | không gửi: dòng của người đặt cược luôn có trong `ps` |
| `rsmd5` | :1231-1233 | chuỗi gốc của MD5 ván này | Hổ, Sư, Phụng (§4.1); không ở Long, bàn |
| `iJP`, `ps[].jpa`, `jSRs`, `jPRId` | :605, :631-637, :641-662 | hũ | chỉ Phụng khi Hũ Phụng chạy (§19); không gửi gốc `jpa` |

- Đời B không đọc `ew[].wns` (Sunwin có): phỉnh bay về người nào là theo phỉnh mà client đã vẽ cho người đó (`shakeDiskCoins`, :685-690).
- `ps` gồm mọi người có cược trong ván. Người xem không cược, vắng dòng ⇒ client lấy `gold` của chính nó (:617-624): đúng.
- Một khung, như Sunwin; không gửi `908`.

## 9. `915` — danh sách người chơi (mới so với Sunwin gid 9)

- Lên: `{cmd:915, pS:50, pI:0}` khi bấm "xem thêm" và client giữ ≥ 9 người (XDC:1547-1555, `requestSize` 50 :145; XRQ:31-41).
  `useCmdGetListPlayerXD` mặc định `true` (GCM:370); hồ sơ không đặt `false`. Trang sau: `pI + 1` (PUM:82-90).
- Xuống: `{cmd:915, ps:[{uid, dn, m, a}], tC}`. Lần đầu (popup chưa mở): `ps.length ≤ 8` ⇒ "Không có người chơi trong danh sách này.";
  không thì mở popup với `ps`, `tC` (XDC:217-219). Popup mở rồi: **cần cả `ps` và `tC`**, thiếu một ⇒ bỏ khung (PUM:161-167). Popup xếp mình
  đầu rồi theo `m` giảm dần (PUM:171-173), bỏ 8 dòng đầu (người đang ngồi ghế, `numIngroUser`, PUM:61, :114), mỗi trang số ô của popup
  (PUM:54); `ps` rỗng ⇒ hết trang (PUM:185-195).
- [ĐỊNH NGHĨA] Server trả trang `pI` cỡ `pS` của danh sách người trong phòng (người thật + khách ảo) xếp như client (người hỏi đầu, rồi `m`
  giảm dần); `tC` = tổng số người. Trang ngoài cuối ⇒ `ps:[]`. Không tiền: chỉ đọc danh sách trong bộ nhớ của phòng.

## 10. Đóng bàn — `910`

`{cmd:910}` ⇒ popup "Bàn Chơi Với Mức Cược {b} Đang Bảo Trì, Hãy Thử Mức Cược Thấp Hơn", OK ⇒ `onUserClickExit` (rời ngay, hoặc hẹn rời
khi còn cược) (XRH:43-45, :51-53). `{b}` là `202.b` (XDC:402).

Khung đóng bàn của Sunwin là `7 {message, t:3}` (`XocDiaClassicFrames.Closing`, `XocDiaClassicFrames.cs:273-276`). Trên đời B, `cmd` 7 là
`SERVER_MESSAGE` (MCH:209), WCH xử trước mọi màn (WCH:346-349) và `t` 3 là `MAIL_NOTIFICATION` (GD:260-262) ⇒ client chỉ tải hộp thư
(WCH:416-435), không popup, không rời bàn ⇒ **không gửi `7`**; gửi `910` ở lúc lẽ ra là `904` kế khi công tắc game đóng [ĐỊNH NGHĨA]. Ván
đang chạy vẫn quyết toán bình thường.

## 11. Khung chung dùng trong phòng

**Xếp hạng (menu trong bàn).** `GET {urlRanking}top/vgcg_9/{daily|weekly}/win`, tab hũ `top-jp/vgcg_9/{daily|weekly}` (T611/PopupXepHangGame.ts:237-238, 416-425), có `X-TOKEN`: dòng như
`HOP-DONG-TAI-XIU.md` §6. Người thật: ròng các ván đã quyết toán trong kỳ (`NetWinnersStore.ReadXocDiaAsync`); cùng người ảo của game
(`../../THIET-KE-QUAN-LY-BOT.md` §16.4). Làm 26/12.

Theo `HOP-DONG-BAN-CHOI` §3.4: lỗi `1` (`mgs` luôn có), chat `102` / `107`, `200` vào/ra (`p:{uid,dn,m,a}` ⇒ XDC:239-247 vào, :1077-1113
ra), `206` gộp vào/ra (+ `tTU`, GC:239-254), `205` tiền, `310` / `317` số dư. Riêng Xóc Đĩa:
- `317` ⇒ `gold` (đường chung); thêm nhãn ghế mình khi thanh đếm đang chạy (XDC:214-216).
- Chat: client nâng ngưỡng chặn số trong chat lên 99 chữ số cho Xóc Đĩa (XDC:193-198); bàn chung chặn chat khi `gold < minGoldToChat`
  (mặc định 20.000, GCM:261) (XDC:1567-1569). Câu nhanh có sẵn ở client (XDC:1463-1465).
- Đời B không có nhánh `1105` (XDC:199-238) ⇒ không gửi `ruc` / `1105`.
- **Lịch sử chat**: phòng giữ 50 câu cuối, của người thật lẫn khách, cả mười phòng, qua cả lần deploy (`game.bot_chat_tail`,
  `BotChatTails`); mọi `202` gửi lại trong `cH` (§4). Mỗi câu tới một socket đúng một lần: trong `cH`, hoặc bằng `102` nếu nói sau ảnh chụp
  (`XocDiaSnapshot.Said`). Hàm dựng `cH` dùng chung cho mọi phòng đời B: `TableFrames.ChatHistory`.
- Chat của khách ảo (chỉ ở bốn phòng nhà cái, §4.2; `XocDiaBotChatter`, lời ở `XocDiaSevenGatesChatComposer`): người nói là khách đang
  ngồi ghế; nhịp và công tắc theo dòng 2009 của bản cài đặt bot (600 câu/giờ mỗi phòng, 20 ‰ biểu cảm, nói cả khi không ai xem).
  Lời ghép như người gõ thật (chủ 26/12): ngắn (≤ 45 ký tự), có dấu hay không dấu, viết tắt, thỉnh thoảng gõ sai hay kéo dài chữ; mỗi khách
  một kiểu gõ cố định theo id. Câu theo đúng việc vừa xảy ra: cửa khách vừa cược (theo cầu hay bẻ cầu), cửa vừa ăn, cửa vừa thua, cầu bệt
  / gãy / 1-1 / vừa ra bốn đỏ, bốn trắng trên soi cầu phòng đang hiện, hũ (chỉ ở Phụng, khi Hũ Phụng chạy). Không câu nào lặp trong 50 câu
  gần nhất của phòng. **Không bao giờ** là một trong 20 câu nhanh của client (XDC:1463-1465, gồm hai câu hũ), kể cả khi khác dấu, khác hoa
  thường (`IsClientLine`). Biểu cảm là `":1"` … `":12"` — đúng chuỗi nút biểu cảm trong phòng gửi (prefab `ChatInGamePopup` →
  `ChatEmoItem.onClickThis`; `checkAndShowEmo` chạy hoạt cảnh N của spine `Emotion`): thắng 6, 8, 9, 11, 12 (cười, kính râm); thua 1, 5, 10
  (năn nỉ, kéo khoá miệng, khóc); đang nghĩ 3, 4, 7; vu vơ 2, 6, 7, 12.

## 12. Không lộ

Kết quả gieo lúc MỞ ván, như Sunwin (`../../HOP-DONG-XOC-DIA.md` §7): server biết `rt` từ `904`. Quy tắc:
- `rt` chỉ đi trong `907`.
- `rsB` chỉ đi trong `202` khi ván cuối ĐÃ mở bát (sau `907`, trước `904` kế). Pha cược, pha khoá, pha lật: không `rsB`.
- `202`, `901`, `904`, `909`, `915` không mang gì của kết quả. `md5` (cam kết, §4.1) được đi trước `907` ở Hổ, Sư, Phụng: nó không lộ xu
  (khoá 32 ký tự ngẫu nhiên mật mã); `rs` / `rsmd5` (chuỗi gốc) chỉ sau khi bát mở: `rsmd5` trong `907`, `rs` trong `202` cùng lúc `rsB`.
- `tr` / `trd` chỉ gồm ván đã mở bát.

Chốt kiểm (§18): bài dây đọc mọi khung từ `904` tới `907` của một ván, không ô nào mang `rt` của ván đó; đột biến gửi `rsB` trong `202` lúc
cược ⇒ đỏ; đột biến thêm ván đang chạy vào `tr` ⇒ đỏ. Từ 18/12: e2e `xocdia-wire` đọc mọi khung từ `904` tới `907` của một ván ở Hổ, không
`rt` / `rs` / `rsmd5` / `rsB`; đột biến gửi `rs` lúc cược ⇒ đỏ (§4.1).

## 13. Tiền, phỉnh

- Mọi số tiền là số nguyên ≤ 2^53 − 1 (`XocDiaClassicFrames` đã kiểm). `v` của `900` / `909` là số CỘNG THÊM, không phải tổng.
- Phỉnh: `coins` của `202`, tăng dần; mảng rỗng ⇒ client dùng mặc định 100 … 5.000.000 (XDC:1116), nhưng `coins` VẮNG thì `202` vỡ ở
  :1536 (§4). Nút phỉnh: PF có 16 [ĐO], nhiều hơn thì client nhân thêm nút (:1120-1130), hình `chip_{i+1}` lấy từ atlas (:1135-1136); phỉnh
  bay trên bàn tìm hình theo giá trị trong `listIconChipNode` (18 hình [ĐO], :885-926). Thanh hiện 4 phỉnh; nút trước/sau hiện khi
  bàn chung hoặc > 4 phỉnh (:1543-1545).
- Đời B, bàn: 5 phỉnh 1 / 5 / 10 / 50 / 100 × mức, như Sunwin (`../../HOP-DONG-XOC-DIA.md` §11.8 mục 2). Phòng nhà cái (18/12): 13 phỉnh
  1K, 5K, 10K, 50K, 100K, 500K, 1M, 5M, 10M, 20M, 50M, 100M, 500M — bộ của Tứ Linh (`XocDiaSevenGatesWire.HouseChips`) [ĐỊNH NGHĨA, làn đề
  xuất, lead duyệt]; ≤ 16 nút của PF, ≤ 18 hình. Phỉnh chọn sẵn: số lưu ở `localStorage`, không có thì 500; không khớp phỉnh nào thì phỉnh
  đầu (:1150-1180).
- Cược tối thiểu = mức (bàn: mức bàn; phòng nhà cái: 1.000), không trần, như Sunwin.

## 14. Thời gian

| | Sunwin bản thường (`XocDiaSevenGatesOptions.Rounds`; `../../HOP-DONG-XOC-DIA.md` §11.6) | Client đời B |
|---|---|---|
| Lắc | 3 s | hoạt cảnh 3,3 s rồi mới đếm (XDC:532-537) |
| Cược | 20 s, T0+3 … T0+23 | `timeForBettingXD` 20 (GCM:342; cấu hình đổi được, GCM:1161-1162) ⇒ thanh T0+3,3 … T0+23,3 |
| Khoá + lật | 0,25 + 0,25 s ⇒ `907` ở T0+23,5 | client tự ngừng gửi ở 10% cuối thanh (2 s, từ T0+21,3) ⇒ không cược nào bị từ chối vì muộn |
| Sau `907` | 7,5 s tới `904` kế (T0+31) | chuỗi phỉnh 0,01 + 2,2 + 0,3 + 1,4 s rồi hoạt cảnh (XDC:664); `handlePendingPlayers` sau `timeToFinish` 7 s (:157, :665) |

Giữ lịch của bản thường. `907` tới khi thanh client còn ~0,2 s: `finishThisGame` dừng thanh (:582). Cấu hình khởi động của cổng không gửi
`timeForBettingXD`, `listImageXDBanChung2`, `banVipMinBet` (danh sách khoá ở `HOP-DONG-DANG-NHAP.md`: chỉ thêm khi game có) ⇒ client giữ
mặc định.

## 15. Hành vi sẵn của client — ghi lại, không sửa

- Từ người thứ 15 trong danh sách client: ẩn ở góc "người khác" (XDC:349). Bàn chung: mình + 7 người giàu nhất ngồi ghế (XDC:1398-1453).
- Rời phòng khi còn cược ⇒ hẹn rời cuối ván; bấm lại ⇒ "Bạn sẽ ở lại chơi tiếp." (XDC:1466-1482).
- Hết ván: `checkBaoTriGame()` của hồ sơ ⇒ tự rời (XDC:1388-1391).
- Phần cược của mình đi `betResponse` hai lần khi vào giữa pha cược (§4): không thấy trên màn.

## 16. So với Sunwin bản thường (gid 9)

| | Sunwin | Đời B | Kết luận |
|---|---|---|---|
| Cửa | 6 (bỏ Sấp Đôi) | 7 | Bản mới (L-X1) |
| `202` | `ets`(6), `gS`, `rmT`, `Mu` 50, `ps{uid,dn,m,a,b}`, `ruc`, `coins`(3–5), `tr` số | `ets`(7), `gS`, `rmT`, `Mu` 9 / 1001…1004, `ps{uid,dn,m,a,b}`, `b`, `tTU`, `coins`, `tr` boolean, `trd` số, `rsB`; `md5`, `rs` ở Hổ, Sư, Phụng | Khác theo dây |
| Phòng | sáu bàn 50 chỗ | sáu bàn 9 ghế + bốn phòng nhà cái 50 chỗ (18/12) | Khác theo chủ |
| `900` | `{eid,b,m,teb:0}`; client tự xin `310` | `{eid,b,m,teb:0}`; số dư mình qua `317` đẩy | Giống khung; số dư qua đường đẩy |
| `909` | không | `{m, ets:[{eid,b,teb}]}` | Mới (dây + một `BetRequest` nhiều cửa) |
| `901` | `ets`, `ps{uid,dn,m,b}` + dòng đám đông | `ets`, `ps{uid,m,b}`, `tTU`; không cần dòng đám đông | Gần giống |
| `907` | `rt`, `ps{dn,m,wm}`, `ew{eid,wns}` | `rt`, `ps{uid,m,wm}`, `ew{eid}` mọi cửa thắng | Khác theo dây |
| `915` | không (popup ở client) | phân trang | Mới |
| `1105` / `ruc` | có | không đọc | Bỏ |
| Đóng bàn | `7 {message, t:3}` | `910` | Khác theo dây |
| Soi cầu | cần vá client Sunwin (`../../HOP-DONG-XOC-DIA.md` §11.7) | client đời B vẽ đúng với `tr` boolean | Không vá |

## 17. Hitclub khác gì

- Mười tệp XDC, XRH, XRQ, XDT, XVM, XEB, XM, PUM, TCX, TLR giống hệt Go88 sau khi bỏ số thư mục [ĐO: `diff`, 0 dòng khác]; prefab bundle
  giống từng byte, atlas `xd.png` / `xd.plist` giống từng byte [ĐO].
- Số thư mục Hitclub: XDC, XRH, XRQ, XDT, XM ở `T774`; XVM, XEB ở `T773`; PUM ở `T008`; TCX, TLR, RC ở `T639`; CPM ở `T642`
  (`Help/PopupHelpXocDia` :733, :798). Dòng không đổi trong các tệp giống hệt.
- GCM Hitclub: `minGoldToChat` :242, `timeForBettingXD` :349, `roomMaxUserIgnore` :354, `useCmdGetListPlayerXD` :394, `canUseSocketXD`
  :1461; cùng giá trị. RC Hitclub: chơi nhanh Xóc Đĩa :154 (Go88 :164), cùng mã.

⇒ Một bảng dây đời B cho cả hai cổng.

## 18. Việc phải làm

**Host**:
- H0. **Bài vàng TRƯỚC khi tách** (điều kiện 3 của lead chung), như Mậu Binh M1 (`FlatScoopsGoldenTests`): ghi ván, quyết toán và khung
  gid 9 ở cả MessagePack lẫn JSON, commit riêng, trước commit tái cấu trúc. Sau tách: bài vàng xanh nguyên, không sửa dòng nào. "Test cũ
  vẫn xanh" không đủ.
- H1. Bản Xóc Đĩa đời B (mã chuẩn 2009, tên `SevenGates`, lead duyệt 14/12): host bản thường (`Games/XocDia/Classic/`) nhận bố cục cửa làm tham
  số — 6 (`SixGateLayout`) cho gid 9, 7 (`Gates.All`) cho 2009. Một chỗ duy nhất mã chuẩn chọn luật + bố cục cửa, theo khuôn
  `SamLocVariants` / `MauBinhVariants` (mã lạ ném lỗi). Hằng `XocDiaClassicWire.Gates` (6) đang ghi cứng ở lệnh cược (`XocDiaClassicGame.cs:292`), người
  kể (`XocDiaClassicNarrator.cs:563`, `:776`, `:814`, `:1148`), bàn ảo (`XocDiaSevenGatesVirtualTable.cs:82`) và khung
  (`XocDiaClassicFrames.cs:284`, `:335`) ⇒ đổi thành bố cục của bản. Luật thuần không đổi (bảng trả, gieo, quyết toán của họ). Bàn, mức,
  lịch như bản thường.
- H2. Migration V585, mốc EF 20261215110000–110959, và V609, mốc EF 20261215111000–111959 (lead cổng cấp lại 15/12; dải 102000–102959
  bỏ): công tắc game của 2009 (ĐÓNG tới khi chủ duyệt mở) và dòng `game.lease`; hai `CHECK` phòng (`ck_xocdia_round_room`,
  `ck_xocdia_chat_room`) nhận 2009 → 0..5 như gid 9, thêm lại `NOT VALID`, V609 `VALIDATE` trong giao dịch riêng. Không dòng
  `bot_game_settings` (bàn ảo của 2009 tắt, khoá riêng, bước XB), không backfill. Cập
  nhật `GameSwitchTests` (đếm tổng dòng công tắc ở hai chỗ). Dòng 2009 của bảng mã chuẩn (`../README.md` §5) đi **cùng commit migration**
  (điều kiện 1). Dòng THUAT-NGU của tên bản đi cùng commit mã (`CLAUDE.md` §2), ghi rõ "bàn cố định, không phải Live; khác
  `LiveSevenGates` (2306)".
- H3. `909`: lệnh cược nhiều cửa = một `BetRequest` nhiều `BetIncrement` qua `XocDiaBetWriter`, như Tứ Linh `BET_MULTI`.
- H4. `915`: đọc danh sách người của phòng (bộ nhớ, không tiền).
- H5. Cần gạt admin: thêm mã mới vào trang Xóc Đĩa (`XocDia.tsx`) và mục Auto thua (`AutoLose.tsx`).

**Dây** (đời B, chọn một lần trong `SocketDialects` như mọi game của làn — điểm chọn chung theo plan `THIET-KE-BAN-CHOI` §3.1 của làn
Bàn game bài):
- D1. Bộ khung đời B của phòng: `202`, `901`, `907`, `909`, `915`, `910` theo §4–§10; `900`, `904` như Sunwin.
- D2. Dòng `300` / `307` / `308` của gid 9 theo §2; `Mu` 1001 (thay 18/12: bàn 9, phòng nhà cái 1001…1004, §2.1).
- D3. Bảng gid đời B: 9 ↔ mã chuẩn L-X1.
- D4. Không gửi các ô ở §0 mục 8.

**Client** (gửi làn Client; ghi "người chơi thấy gì khác" trong gói soát):
- VX-1. Nút trợ giúp: `Help/PopupHelpXocDia` không có (CPM:713, :778). THÊM prefab có ảnh luật mới (không sửa ảnh có sẵn). Nội dung
  khớp ĐÚNG luật server (lời chủ 14/12, lead nhắc): 4 xu, 7 cửa; Chẵn = 4 Đỏ, 4 Trắng, 2 Đỏ 2 Trắng; Lẻ = 3 Đỏ 1 Trắng, 3 Trắng 1 Đỏ;
  tỉ lệ GỒM VỐN 1,98 / 3,96 / 15,84 / 2,64; phí 1% mọi cửa; cược tối thiểu = mức bàn, không trần. Người chơi thấy: nút trợ giúp mở được,
  có trang luật.
- VX-2. Dòng danh sách bàn chung của Xóc Đĩa (TCX:45-58): khi dòng không có `jpa`, vẫn hiện `lbMucCuoc` = `b` và giữ ô tiền nhỏ nhất = `mM`
  (bỏ ghi đè ở :53-55). Người chơi thấy: mỗi dòng ghi mức cược và tiền vào. Kiểm: Preview của editor, danh sách 6 dòng `Mu` 1001.
  **Bỏ 18/12**: với bốn phòng nhà cái (§2.1) vá này làm chữ đè ảnh phòng; lead chuyển việc gỡ cho làn Client gói X.
- VX-3 (18/12, lead duyệt, làn Client gói X): hai sp.Skeleton của `game_chung/_frompack/IconBanCHoiXocdia_a59c585c.prefab` (`bgSpine`,
  `iconVip`) `_preCacheMode` 0 (REALTIME) → 1 (SHARED_CACHE). Lý do: màn danh sách chậm — đo trên stack cục bộ (Chrome headless, e2e
  `xocdia-measure`): Hitclub 37,3 fps, Go88 38,6 fps (sảnh ~120, trong phòng ~140); ~75% thời gian là cắt lưới spine (`clip`,
  `fillVertices`, `clipTriangles`) của spine `BANCHOIXOCDIAMD5` (một clipping "MASK 1"). Đổi sang SHARED_CACHE ngay trong trình duyệt:
  133,8 / 128,4 fps. Người chơi không thấy khác, chỉ mượt hơn. Kiểm lúc phát hành: `E2E_PHASES=xocdia-measure`, danh sách ≥ 100 fps cả hai
  cổng.

**Câu hỏi đã trả lời** (lead cổng, 2026-12-14; lead chung xác nhận 2009):
- L-X1. Mã chuẩn **2009**: bản mới (7 cửa ≠ 6 cửa của gid 9). Tên bản không dùng `Classic` (đã là gid 9). THUAT-NGU dòng 107 có
  `TuLinh` / `Classic` / `Live`; tên theo điều luật khác như các bản cổng khác (`PairStraights`, `StakeMultiples`, `ScaledScoops`) ⇒
  **`SevenGates`**, chỗ chọn `XocDiaVariants` — lead duyệt 14/12.
- L-X2. GIỮ quyết định chủ 16/10 (phí 1%, trả 1,98 / 3,96 / 15,84 / 2,64 gồm vốn); không chuyển chủ. Lý do: không có ảnh luật, nhãn cửa
  không nói về phí ⇒ "ảnh không ghi thì lead chốt" (chủ 14/12), mặc định theo backend đã có.
- L-X3. Đúng: `Mu` 1001 bật bàn chung; trần 50 chỗ thật do server giữ. (18/12: chỉ còn ở phòng nhà cái, `Mu` 1001…1004.)

**Chốt kiểm khi nối** (ngoài mục 7 của phiếu chung):
- Một ván đầu–cuối trên PostgreSQL thật qua dây đời B: cược `900` vài cửa, `909` (đặt lại, x2), mở bát, trả; sổ cân; tiền từng người bằng
  bảng trả của họ.
- `909` thiếu tiền cho cả lệnh ⇒ từ chối TRỌN, không cửa nào được ghi (đếm dòng cược và sổ trước / sau); đột biến nhận từng cửa ⇒ đỏ.
- `907.ps` có `uid`; đột biến chỉ gửi `dn` ⇒ đỏ.
- `tr` chỉ chứa boolean, không bao giờ số (`rt` nằm riêng ở `trd`); đột biến gửi số `rt` ⇒ đỏ (bài: `rt` 0 phải là Chẵn).
- `202` luôn có `coins`, `tr`, `ps` là mảng; đột biến bỏ một ô ⇒ đỏ.
- Đóng bàn: `910`, không `7`; đột biến gửi `7` ⇒ đỏ.
- Bố cục: bản đời B nhận `eid` 6 (Sấp Đôi); gid 9 Sunwin vẫn từ chối `eid` 6. Đột biến bố cục 7 lọt sang gid 9 ⇒ đỏ.
- Quyết toán cửa thứ 7 (Sấp Đôi, 2,64) trên PostgreSQL thật, đối soát sạch; đột biến đổi 2,64 ⇒ đỏ (điều kiện 4 của lead chung).
- Bài vàng gid 9 (H0) xanh nguyên sau khi tách, không sửa dòng nào.
- Gid: gid client 9 trên dây đời B ⇒ đúng bàn của mã chuẩn mới; đột biến bỏ dòng ánh xạ ⇒ đỏ.
- Không lộ: §12, có đột biến.
- Sunwin gid 9: bài dây hiện có giữ nguyên byte, cả MessagePack lẫn JSON.
- e2e client thật hai cổng (Hitclub qua giao diện; Go88 qua dây tới khi có bản build mới): một ván có cược, đặt lại, x2, có người thắng
  và thua; đối soát sổ cái sạch.

**Đã làm** (cập nhật 16/12, chat #2 đợt 3; công tắc 2009 vẫn **ĐÓNG**, V585 — lead mở sau deploy):
- H0 bài vàng gid 9 `cdf79973` (XA). Sửa 16/12 `9f57c241`: bài từng chập chờn (ảnh `202` của người vào sau có hay không người vừa vào
  trước là do nhịp xếp chỗ 250 ms của người kể); nay chờ `200` t 1 rồi mới cho người kế vào, mã băm ghi lại một lần trên main. Sau khi có
  2009: xanh, mã băm không đổi.
- H1 `b1d22cf4`, H2 `39adbec6` (XA: `XocDiaVariants`, bộ phận bản thường theo khoá gid; V585 + V609).
- H3, H4, H5 và D1–D4 (gói 1, trên main): khung `87fdee88`; host `17030c91` — người kể, game, xếp chỗ, người xem CHÉP từ bản thường vào
  `Games/XocDia/SevenGates/` (bản thường giữ nguyên), khối `XocDiaSevenGatesModule` trong danh sách khối của host; dây đời B tới phòng
  nhà cái `0ed3ec94` (`HouseRooms.ForWire`, bảng `SocketDialects.SimmsJsonHouses` 9 ↔ 2009, sảnh `300`/`307`/`308` qua
  `HouseWireLobbyDispatch`; phòng nhà cái chỉ có trên host có socket bàn); admin `5c54d854`.
- Chat `102` của 2009 mang `dn` (gói 2): tên lấy từ người xem của người kể, người viết chưa biết thì đọc MỘT câu có giới hạn (≤ 100 id,
  2 s; `XocDiaSevenGatesNameStore`). Đọc lỗi thì dòng vẫn gửi, `dn` rỗng, ghi Warning.
- Chốt kiểm khi nối, đã có bài: ván đầu–cuối trên PostgreSQL thật qua dây đời B (`XocDiaSevenGatesGatewayTests`: `900` Sấp Đôi + Chẵn,
  `909` hai cửa, set-cầu, `907` theo `uid` trả đúng xu, sổ cân, đối soát sạch); `909` thiếu tiền ⇒ từ chối trọn, 0 cửa ghi (đột biến
  nhận từng cửa đỏ); `907` theo `uid`, `tr` boolean, `202` đủ ô, `910`, bỏ dòng ánh xạ 9 ↔ 2009, lộ `rsB` lúc cược, Sấp Đôi 2,65: mỗi
  đột biến đỏ (nhật ký 2026-12-15 của nhánh `archive/portal/cards2-xocdia-xb` và commit gói 2).
- e2e qua dây (`e2e/genb-xocdia-wire.mjs`, pha `xocdia-wire` của `genb-local.mjs`, 22 bước): 16/12 PASS 22/22 trên bản đang phục vụ
  (Go88 `41bdc9a86`, Hitclub `a4589828e`) và trên bản ứng viên (Go88 `b29a73f3`, Hitclub `1412-du-phong`); đối soát của worker sạch;
  công tắc đóng lại như lúc vào.
- VX-1, VX-2: làn Client đã vá 14/12 (`VA-CLIENT.md` của hai cổng).
- Gói 2 phiếu 18/12 (bước D): khách ảo và chat khách ở bốn phòng nhà cái (§4.2, §11); V802 thêm dòng 2009 vào bản cài đặt bot, dòng
  9 và 14 về 0 ghế 0 khách (cách A của lead: Σ 0,4818 → 0,4528; giữ 9 và 14 thì 0,5153 > 0,5 ⇒ mọi host từ chối cả bản). Kiểm trước
  deploy trên từng cổng: `deploy/scripts/xocdia2009-bots-before.sql`.
- Gói 3 (18/12): Hũ Phụng, §19.
- **Chưa làm**: e2e qua giao diện client thật (XC4) — chủ tự thử sau deploy.

## 19. Hũ Phụng (gói 3; lead duyệt 18/12)

Hũ của phòng Phụng (room 9) — LAB ONLY, bản 2 của khung hũ (`../../THIET-KE-HU.md` §13.9). Mã: `Games.XocDia/SevenGates/XocDiaSevenGatesSlot.cs`
(luật bát hũ), `XocDiaRoundStore.CloseWithJackpotAsync` (đóng ván), `XocDiaSevenGatesJackpot` (host), V803 / V804.

### 19.1 Luật

- **Bát hũ**: 4 ô dưới bát — đúng 4 cột của mini slot client (`listXocDiaSlotCot`, mỗi cột 5 hình 0…4 = số xu trắng). Ô không thuộc MD5
  (chuỗi gốc chỉ gồm xu và khoá, §4.1).
- **Nổ**: **chỉ khi admin đặt lệnh** cho ván đó (chủ 26/12; tới gói đó bát hũ còn tự nổ ≈ 1 ván trong 927). Bát của ván nổ hiện ≥ 3 ô bằng
  hình của bát (`rt`), hũ nổ trên **cửa của hình**: 0 trắng → 4 Đỏ (`eid` 0), 1 → 3 Đỏ (1), 2 → Sấp Đôi (6), 3 → 3 Trắng (3),
  4 → 4 Trắng (4). Không bao giờ Chẵn, Lẻ (`XocDiaSevenGatesSlot.GateOf`). Bát của ván không nổ không bao giờ hiện ≥ 3 ô như thế.
- **Rút** lúc đóng ván (khoá cược, 1 → 2), trong CÙNG giao dịch, SAU set cầu / auto thua, bằng RNG mật mã (`IRandomSource` →
  `RandomNumberGenerator`). Mỗi ô: rút 0…39.999; < 2.628 ⇒ hình của bát (p = 2.628 / 40.000 = 0,0657), còn lại chia đều 9.343 số cho
  mỗi hình khác. p là hằng của luật, không phải núm (lead 18/12, mô hình C).
- Hai cách rút (`SlotDraw`):
  - `Popping`: có lệnh nổ của admin **và** có người (ví hay khách ảo) trên cửa của hình ⇒ 4 ô cùng hình với xác suất 2.628 / 152.116 (tỉ lệ
    4-trong-4 giữa các lần rút riêng ra ≥ 3 ô), còn lại 3 ô cùng hình, một ô (vị trí đều) là một hình khác (đều).
  - `NotPopping`: mọi ván khác ⇒ mỗi ô rút riêng như trên, rút lại cả bốn tới khi < 3 ô cùng hình (tối đa 32 lần; quá thì từ chối, không bao
    giờ đặt một bát nổ mà hũ không nổ). Lệnh nổ mà **không ai** trên cửa của hình ⇒ lệnh bị huỷ, lý do `NobodyOnTheGate`.
- **Lệnh nổ của admin** ghi ở **cửa 7 "cửa bát"** (`XocDiaSevenGatesJackpotRoom.BowlGate`): người vận hành không chọn cửa; câu `UPDATE`
  có điều kiện 1 → 2 quyết lệnh đổi 7 thành cửa của bát lúc đóng (rule 18). Set cầu đi trước: bát theo set cầu, ô rút theo bát đó.
- **Lần tự nổ cũ** (`origin` 2, trước 26/12: 29 lần ở Hitclub, 17 ở Go88) còn trong DB: ràng buộc và trigger của V803, hai phép đối soát
  (§19.4) và chữ "Tự nổ (luật)" ở lịch sử trang admin giữ nguyên vì chúng.
- **Quỹ**: mầm 50.000.000 (V803 tạo dòng `game.jackpot_pool` 2009); mỗi ván Phụng nạp ⌊(cược ví + cược khách ảo) × 50 / 10.000⌋
  (0,5 %), không trần; nổ thì về mầm. Hết tự nổ thì quỹ chỉ tăng tới lần admin đặt (đo 26/12: 5–6 tỷ mỗi ngày). Quỹ là **số**, không phải tài khoản sổ cái.
- **Chia**: cho mọi người trên cửa nổ theo tiền cược (`JackpotShares.Split`) — ví thật và tên khách ảo (khách ngồi ghế theo click; tiền
  đám đông trên cửa chia cho ≤ 20 khách đứng, bội 1.000; `XocDiaSevenGatesJackpotNames`). Phần ví: một giao dịch sổ cái `HouseCapital` →
  ví, tham chiếu `JackpotPop` (24), khoá `jackpot:pop:<id>`, TRƯỚC giao dịch quyết toán `xd:settle:<id>` — host chết giữa chừng, host
  sau trả bằng cùng khoá (một lần). Phần khách ảo: chỉ cộng vào tiền hiển thị.

### 19.2 Dây (Go88; Hitclub giống, §17)

| Khung | Ô | Đọc ở | Gửi |
|---|---|---|---|
| `300` dòng Phụng | `jpa` | TCX:45-55 ("Tối thiểu" hiện số hũ) | đồng hồ hũ như đã kể ở phòng |
| `202` | `iJPG` `true`, `jpa` | XDC:377 (`nodeHu` bật, nhãn hũ) | mọi `202` ở Phụng |
| `202` | `jSRs` | XDC:436-446 (`ForcesetKetQua`) | chỉ khi bát đang mở (cùng `rsB`): ô của ván vừa trả |
| `907` | `jSRs` | XDC:641-652 | **luôn** ở Phụng; thiếu thì client tự rút 3 số, số thứ hai 4…6 vượt 5 hình |
| `907` | `jPRId` | XDC:653-660 | cửa nổ; `-1` khi không nổ (client chờ 3 s cho slot dừng) |
| `907` | `iJP` | XDC:605 | `true` khi nổ |
| `907` | `ps[].jpa` | XDC:631-637 | phần hũ của người đó (ví hay khách), client cộng vào tiền thắng; khách đứng chỉ được nêu tên cho tiền đám đông: một dòng `wm` 0 chỉ có phần hũ |
| `917` | `jpa` | XDC:220-230 | quỹ sau ván, NGAY SAU `907` của mỗi ván Phụng; client giữ số tới khi diễn xong (:222-223) |
| `916` | `{cmd}` ⇒ `{jpl}` | XRQ:22-27 (`getHu`); XDC:232-233; `TableCellLSHXocDia.ts:33-75` | ≤ 50 lần nổ của ván đã trả, mới trước: `jpName` "#gn", `eid` cửa nổ, `jpa`, `tfeg` giờ `dd/MM/yyyy HH:mm:ss` Asia/Ho_Chi_Minh, `ps[{dn, jpa}]` |

- Không gửi gốc `907.jpa` (XDC:605 chỉ dùng khi dòng của mình vắng; người cược luôn có dòng).
- **Đồng hồ hũ đã kể**: người kể giữ số đã báo; `202` và `300` đọc số đó, không đọc quỹ; chỉ `917` đổi nó. Lần đầu (host mới) đọc quỹ, hoặc
  số của lần nổ khi ván nổ chưa kể `907`.
- Ván sau ván nổ mở **chậm thêm 9,5 s** (`XocDiaSevenGatesJackpot.PopPause`; cờ `PoppedJackpot` đọc từ DB): client diễn nổ ~17 s sau `907`
  (`showRandomONoHu`, XDC:1720; `checkAndShowJackPot`, :1729), lịch thường chỉ chừa 7,5 s.
- Người chơi thấy ở Phụng khi hũ chạy (hành vi sẵn của client, §15): nhãn hũ và mini slot; nút "Đặt lại" / "x2" thay bằng nút tự cược
  (`nodeAutoCuoc.active = nodeHu.active`, XDC:543-556), bật thì client tự gửi `909` mỗi ván (§6.2); popup lịch sử hũ
  (`resources/TX/popupXocDiaLichSuHu`, có ở cả hai client); hai câu chat nhanh "Hũ ơi em ở đâu ?", "Mày chạy đâu cho thoát Hũ ơi"
  (XDC:1463-1464) — khách ảo không nói hai câu này, chúng nói về hũ bằng lời khác (§11).
- Long, Hổ, Sư, sáu bàn, hay công tắc hũ tắt: không ô nào ở trên.

### 19.3 Không lộ (thêm vào §12)

- Ô hũ không đi trước `907`: `202` lúc cược không `jSRs`; `jSRs`, `jPRId`, `iJP` chỉ trong `907`.
- Quỹ về mầm ngay lúc đóng ván, ~0,5 s trước `907` ⇒ đồng hồ chỉ đổi bằng `917` SAU `907`.
- REST: danh sách hũ của sảnh (`/api100/gameapi/public/jackpot/all`) và route lịch sử hũ không có 2009 (`PublicJackpots.ToldAtTheTableAlone`,
  lead Q4). Client đời B không đọc hai đường đó (hồ sơ không gửi `jackpot_url`). Ô sảnh `vgcg_9` có hũ từ 26/12, giữ số cũ tới khi
  ván nổ quyết toán xong (§2.3).
- Tin sảnh tự động và thư báo phần hũ (`JackpotCodes[2009]` = "Xóc Đĩa") đọc theo lúc quyết ⇒ có thể ra trước `907` dưới 0,5 s: lead chấp
  nhận 18/12 (cược đã khoá).
- Kiểm: `XocDiaSevenGatesGatewayTests.Phoenix` đọc mọi khung từ `904` tới `907` của một ván thường và một ván nổ: không `jSRs` / `jPRId` /
  `iJP` / `917` trước `907`; đột biến M12 (`jSRs` lúc cược; `917` trước `907`) ⇒ đỏ.

### 19.4 DB (V803, V804; EF `20261225100300`, `20261225100400`)

- `game.xocdia_round.slot1…slot4` (smallint); `ck_xocdia_round_slot`: chỉ 2009 phòng 9, cả bốn 0…4 hay không cái nào (`NOT VALID` ở V803,
  `VALIDATE` ở V804 — giao dịch riêng). Ô chỉ đổi lúc 1 → 2, như xu (trigger chuyển trạng thái của V090, mở rộng).
- `ck_jackpot_pop_rule_game` (V774) nới: lần nổ theo luật (`origin` 2) là của 100 hoặc 2009. `ck_jackpot_pop_xocdia_seven_gates_gate`:
  2009 đang chờ / huỷ ⇒ cửa 7; đã nổ ⇒ 0, 1, 3, 4, 6. `trg_jackpot_pop_gate`: ngoài chủ DB, chỉ đổi được cửa 7 → cửa thật của 2009
  cùng lúc 1 → 2.
- `trg_xocdia_seven_gates_assert_pop`: lần nổ 2009 chỉ nằm trên ván phòng 9 đã đóng, có ô, ô ≥ 3 bằng hình bát, cửa = cửa của hình,
  `results` = ô. `trg_xocdia_seven_gates_assert_jackpot_close` (hoãn tới `COMMIT`, mỗi ván Phụng đóng): có ô ⇔ quỹ đã nạp ván đó; ô nổ ⇔
  có lần nổ. Trigger chỉ khẳng định, không ghi gì.
- Hàm admin `game.admin_ask_xocdia_seven_gates_jackpot` (chủ `jackpot_asker`; từ chối: `closed`, `standing`, `room`, `gate`, `no_pool`);
  `game.xocdia_admin_table` thêm ô của ván đã khoá, ô trong lịch sử, 10 lệnh/nổ gần nhất của Phụng (lead Q5).
- Đối soát: `XocDiaPopSharedEveryWalletOnItsGate` (sổ: mọi ví trên cửa nổ có đúng một suất bằng tiền cược, hai chiều),
  `XocDiaSlotShowsItsPop` (vận hành: ô ⇔ lần nổ, cửa, kết quả); `TaiXiuRulePopMatchesItsRound` bỏ qua 2009. Phần tiền chung (trả đúng,
  trả kịp, chia theo cược) do các phép hũ dùng chung lo.
- Kiểm trước deploy, chỉ đọc, trên từng cổng: `deploy/scripts/xocdia2009-jackpot-before.sql` (`../../VAN-HANH.md` §20).

### 19.5 Chọn p: bảng và cách tính (lab của làn 18/12, khi hũ còn tự nổ)

🔴 **Từ 26/12 hũ không tự nổ** (§19.1): nhịp nổ, hũ lúc nổ và EV dưới đây không còn áp dụng. p chỉ còn quyết bát hũ của ván không nổ trông thế
nào (2 ô cùng hình ≈ 2,3 % số ván) và tỉ lệ 4 ô giống nhau khi admin cho nổ. Người cược: mọi cửa EV 0,99, trừ ván admin cho nổ. Giữ bảng để tra
lại các lần tự nổ cũ.

Cách tính: Phụng lúc đông 567 người (§4.2), độ đầy trung bình trong ngày 0,64 ⇒ ~116 ván/giờ, **2.787 ván/ngày**. Cược của khách một ván
lúc đông ~583 tr (Chẵn/Lẻ 153 tr mỗi cửa, cửa khác ~55 tr) ⇒ quỹ tăng ~2,91 tr/ván lúc đông, **trung bình ngày 1,86 tr/ván**
(583 tr × 0,64 × 0,5 %). Hũ lúc nổ ≈ mầm + 1,86 tr / q.

| Nhịp nổ | p | 1/q | Khoảng cách TB | Hũ lúc nổ | 2 ô cùng (không nổ) | Không nổ trong 24 h | 4/4 khi nổ |
|---|---|---|---|---|---|---|---|
| 19 phút | 0,2000 | 37 | 19 phút | 0,12 tỷ | 15,4 % | 0 % | 5,9 % |
| 1 / giờ | 0,1338 | 116 | 60 phút | 0,27 tỷ | 8,1 % | 0 % | 3,7 % |
| 1 / 3 giờ | 0,0917 | 348 | 3 giờ | 0,70 tỷ | 4,2 % | 0 % | 2,5 % |
| **3 / ngày** (chọn) | **0,0657** | **929** | **8 giờ** | **1,78 tỷ** | 2,3 % | 5,0 % | 1,7 % |
| 1 / ngày | 0,0453 | 2.787 | 24 giờ | 5,25 tỷ | 1,1 % | 36,8 % | 1,2 % |
| 1 / tuần | 0,0235 | 19.510 | 7 ngày | 36 tỷ | 0,3 % | 86,7 % | 0,6 % |
| như số trang thật (84 tỷ) | 0,0178 | 45.237 | 16 ngày | 84 tỷ | 0,2 % | 94,0 % | 0,4 % |

- Bảng lab giải p từ nhịp; mã dùng đúng 2.628 / 40.000 = 0,0657 ⇒ 1/q = 927 (≈ 3,01 lần/ngày).
- Hai cách khác đã bỏ: ô theo phân phối của bát (nhị thức 1-4-6-4-1) ⇒ q = 0,082 (nổ gần mỗi 12 ván); ô đều 5 hình ⇒ q = 1/36,8.
- **EV của người cược** (lab, ví nhỏ so với khách trên cửa; xấp xỉ bậc một, không phụ thuộc q): mọi cửa 0,99 (phí 1 %) + phần hũ =
  P(`rt`) × quỹ tăng / tiền khách trên cửa: 4 Đỏ / 4 Trắng 0,9933 · 3 Đỏ / 3 Trắng 1,0032 · Sấp Đôi 1,0097; Chẵn / Lẻ giữ 0,99 (không nổ).
  Hai cửa có EV > 1 là chấp nhận (lead 18/12): lab, xu ảo, người chơi duy nhất là chủ.

### 19.6 Vận hành, kiểm

- Công tắc `Jackpot__Games__2009__Enabled: "true"` ở `&portal-env` của `deploy/compose.portal.yml` (mọi tiến trình: host, api, worker, admin);
  đăng ký đóng là điều kiện thứ hai (`JackpotSwitch`). Tắt: Phụng không đồng hồ, không slot, ván đóng như phòng khác.
- Nổ tay: trang admin Xóc Đĩa, phòng Phụng, nút "Nổ hũ ván này"; hoặc `jackpot-pop 2009 --gate 7` (`../../VAN-HANH.md` §20). Cửa khác 7:
  từ chối kèm lời.
- Mã Tứ Linh 14 cũ (`XocDiaJackpotRoom`, V091 `game.admin_ask_xocdia_jackpot`) đã chết từ dọn 2F: gói này không đụng.
- Bài: `XocDiaSevenGatesSlotTests` (thuần, mọi số của một ô), `XocDiaSevenGatesJackpotTests` (PG: không lệnh thì không bao giờ nổ, lệnh admin +
  set cầu, không ai trên cửa, host chết, lệnh đua với đóng ván, DB từ chối, đối soát, bảng admin), `XocDiaSevenGatesJackpotMigrationTests` (V803/V804 trên
  DB có ván mọi trạng thái, kịch bản trước deploy), `XocDiaSevenGatesGatewayTests.Phoenix` (JSON đầu–cuối), `XocDiaSevenGatesFramesTests`,
  `XocDiaSevenGatesBotChatterTests`, `JackpotPopAdminSwitchTests`, `JackpotEndpointContractTests`, `WorkerJackpotPopTests`,
  `DeployConsistencyTests`. Đột biến M1–M13: `../../NHAT-KY.md` 2026-12-18; bỏ điều kiện "có lệnh" ⇒ đỏ: 2026-12-26.

## 20. Ảnh luật (26/12, phiếu 08 gói 3; để TẮT tới khi phát hành gói X)

Client hỏi khoá `xocDia` của `popupFAQRemoteConfig`, mỗi nút một **trang** (chỉ số từ 0, `PopupFAQRemote.setGameID`; Hitclub, Go88 cùng số trang):

| Trang | Mở từ | Ảnh | Nội dung |
|---|---|---|---|
| 0 | nút "?" của phòng (`gameIdFAQRemote`, `T606/GameConfigManager.ts:318`) | `xocdia-rules-landscape` | bảy cửa, tiền nhận về, luật tính tiền; thay ảnh có sẵn `resources/Help/luatCHoiXocDia.png`, cùng bố cục |
| 1 | `onClickHelpMd5` (XDC:1700) | `xocdia-md5-landscape` | cách kiểm chuỗi MD5 (§4.1), ví dụ minh hoạ |
| 2 | `onClickHelpHu` (XDC:1709), nút luật của lịch sử hũ (`T008/PopupBauCuaLSHu.ts:136`) | `xocdia-hu-landscape` | hũ góp thế nào, khi nào nổ, chia thế nào (§19.1) |

- Mục có 3 ảnh ⇒ popup hiện hai mũi tên lật trang và số trang (`isShowPage: true`; số trang nằm dưới vùng ảnh). Không ảnh dọc: game chỉ chơi
  ngang, và `fetchImg` lấy `URLs` khi `URLsPortrait` rỗng.
- Chữ và số ở `tools/faq-images/xocdia.json`, là **luật của server**; `XocDiaRulesImageTests` so từng số, từng thẻ cửa với mã, ví dụ với `Commitment`.
  Đổi tỉ lệ trả, mức góp hũ hay số ô hũ ⇒ bài đỏ tới khi sửa manifest và chạy lại `render.mjs`.
- Trang 2 không nói hũ chỉ nổ khi admin đặt. Điều nó nói (từ 3 ô giống bát trở lên thì nổ) đúng với mọi ván: ván không nổ không bao giờ ra ≥ 3 ô.
- `render.mjs` có thêm kiểu dòng `cards` (thẻ: hàng đồng xu, tên, ghi chú, tiền nhận), và vẽ bỏ một trang trước khi vẽ thật: trang đầu tiên của trình
  duyệt thu nhỏ xúc xắc khác mọi trang sau, làm phép so "vẽ hai lần phải giống nhau" đỏ.
- Chưa đo trên bản build có vá FAQ-1: cỡ 1200×520 là cỡ ảnh kiểm MD5 đã đo hiện trọn trong cùng popup.

## 21. Trang quản trị Xóc Đĩa (26/12, phiếu 08 gói 4)

Mã: `backend/src/Platform.Admin/web/src/XocDia.tsx`, `xocdia.css` (mọi lớp nằm dưới `.xd`); ảnh cắt từ client, nguồn từng ảnh ở
`backend/src/Platform.Admin/web/public/xocdia/SOURCES.md`. Một lệnh đọc `xocdia-table` mỗi 2 giây cho cả trang, dừng khi tab ẩn. Auto thua chỉ ở trang Auto thua.

- **Phòng**: bốn thẻ linh vật (6 Long, 7 Hổ, 8 Sư, 9 Phụng), sáu nút bàn (0…5). Mở trang là phòng Phụng.
- **Sân khấu**: `round` quyết định pha. Trước `bettingAt` là đang xóc; tới `closesAt` là đang cược, vòng đếm chạy theo giờ của server (`now`); 5 giây cuối
  đổi đỏ; `status` 2 thì nhấc bát, bốn quân lăn ra đúng `coin1…coin4`. Hết ván thì đĩa còn giữ kết quả ván trước. Phụng nổ hũ khi `jackpot.asks` có dòng của
  ván này ở trạng thái 2.
- **Đặt kết quả**: lật từng quân, bấm một trong bảy cửa (bấm lại đổi sang bộ khác cũng ăn cửa đó), hoặc bấm một trong năm bộ. Lãi lỗ nhà cái = tổng tiền thật
  trừ `stake × tỉ lệ` của các cửa ăn, làm tròn xuống từng cửa; server làm tròn theo từng người ở từng cửa (`RoundRules.Settle`) nên có thể lệch vài xu. Tỉ lệ và cửa ăn ghi ở `GATES` của trang,
  chép từ `Games.XocDia`: đổi luật thì đổi cả hai chỗ.
- **Tiền ảo, khách ảo**: khoá `virtual` (V975, `../../THIET-KE-QUAN-LY-BOT.md` §17); sáu bàn không có bàn ảo nên hiện "Không có bàn ảo".
- **Đường cầu**: 100 ván, chẵn trắng, lẻ đỏ, số trong chấm là số quân trắng; ô tính theo số ván nên ván mới không làm dời ô cũ.
