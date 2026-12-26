# Hợp đồng dây — Bầu Cua đời B (gid client 14; Go88, Hitclub)

Ngày: 2026-12-14 · Trạng thái: lead cổng soát **ĐẠT hướng** 2026-12-14; L-B1–L-B6 đã trả lời, kèm ba điều kiện cho migration (§19).
Mã, migration (V640, V641), dây đời B và trang admin: làn #3 đợt 3 xong B1–B7 trên nhánh `game/baucua2012` 2026-12-16, chờ lead gộp (§19 "Đã làm"). Giai đoạn 1 của làn Game bài 2. Nội dung: dây của phòng Bầu Cua trong
client đời B, và chỗ khác bản thường Sunwin gid 12 (hợp đồng Sunwin `../../HOP-DONG-BAU-CUA.md` §9, hũ §10).

Bầu Cua là **phòng nhà cái** (`IHouseRoomGame`, `../../HOP-DONG-PHONG-NHA.md`), như Xóc Đĩa (`HOP-DONG-XOC-DIA.md`). Những khung dùng
y hệt bàn bài thì dẫn sang hợp đồng khung bàn đời B `HOP-DONG-BAN-CHOI` của làn Bàn game bài (nhánh `portal/card-table`, `5f38f499`):
trả lời `[3,…]` §2.8, trả lời `[4,…]` §2.9, phần chung của `202` §3.2, lỗi `1` / chat `102` / `200` / `206` / `205` / `310` / `317`
§3.4, vào lại §4.

Mục lục: 0 Tóm tắt, nguồn luật · 1 Vận chuyển, gid, mã chuẩn · 2 Sảnh và vào phòng · 3 Cửa, `eid` · 4 `202` · 5 `1404` · 6 Lệnh cược
`1400`, `1409` · 7 `1401` · 8 `1407` · 9 Hũ và bốn ô slot · 10 `1415` lịch sử hũ · 11 Đóng phòng · 12 Khung chung · 13 Không lộ ·
14 Tiền, phỉnh · 15 Thời gian · 16 Hành vi sẵn của client · 17 So với Sunwin bản thường (gid 12) · 18 Hitclub khác gì · 19 Việc phải
làm

**Nguồn:** mã client Go88 `H:\out\go88_moi_PROJECT` (HEAD `e50fabe2a`) và Hitclub `H:\out\hitclub_PROJECT` (HEAD `a2227eca9`), gốc
`assets/`; phía ta: main `88fdc610`. Ký hiệu: **[ĐỌC]** người lập mở dòng đó 2026-12-14; **[ĐO]** đo bằng lệnh (diff, sha256, đọc prefab);
**[SUY]** rút ra, chưa kiểm; **[ĐỊNH NGHĨA]** client không quy định, server chọn. Mọi dòng dẫn dưới đây là [ĐỌC] trừ khi ghi khác.

Viết tắt (dòng của Go88; Hitclub ở §18):

| Viết tắt | Tệp |
|---|---|
| BCC | `subgames/baucua/scripts/T008/BauCuaController.ts` |
| BEB · BRH · ILSC | `subgames/baucua/scripts/T008/BauCuaEntryButton.ts` · `…/BauCuaRequestHandler.ts` · `…/ItemLSC.ts` |
| BCVM · LSCB | `subgames/baucua/scripts/T009/MainBauCuaViewModel.ts` · `…/LSCBauCua.ts` |
| BM | `scripts/T008/BauCuaMessage.ts` |
| XSC | `scripts/T773/XocDiaSlotCot.ts` (cột slot; `BauCuaSlotCot` kế thừa nguyên, không thêm gì) |
| PLH · ILH | `scripts/T009/PopupBauCuaLSHu.ts` · `…/ItemLichSuHuBauCua.ts` |
| MGVM · GC · GCM | `scripts/T606/MainGameViewModel.ts` · `…/GameController.ts` · `…/GameConfigManager.ts` |
| CPM · MCH · JCM | `scripts/T641/CommonPrefabsManager.ts` · `scripts/T642/MessageCardGameHandler.ts` · `scripts/T588/JackpotConfigManager.ts` |
| PF | `subgames/baucua/_frompack/BauCuaViewModel_47941052.prefab` (tên theo mã dịch ngược) |
| ẢNH | `resources/Help/luatCHoiBauCua.png` (prefab `Help/PopupHelpBauCua`, CPM:725, :790) |

## 0. Tóm tắt

Luật ván KHỚP họ `Games.BauCua` (SO-LUAT §18): 3 xí ngầu 6 con, trả 2 / 3 / 4 lần gồm vốn, không phế. **Khác bản thường Sunwin (gid 12)
ở luật hũ**: đời B nổ hũ khi **bốn ô mini slot** cùng một con, xí ngầu không liên quan; bản thường nổ khi ba xí ngầu cùng một con, Lộc
Thú khi ba xí ngầu và hai cuộn cùng một con (`../../THIET-KE-HU.md` §13.1). Vì vậy đời B là một **bản** mới của họ (§1, câu L-B1), cần
thêm hai cột cuộn vào bảng ván (§9, câu L-B2).

Chỗ dây khác Sunwin:

1. **Thứ tự `eid` khác họ**: đời B 0 Bầu, 1 Cua, 2 Tôm, 3 Cá, 4 Gà, 5 Nai (§3); họ `Animal` là 0 Nai, 1 Bầu, 2 Gà, 3 Cá, 4 Cua, 5 Tôm
   (`Games.BauCua/Gate.cs:9-29`). Dây đổi ở MỘT bảng, mọi ô mang con (cửa, xí ngầu, ô slot, soi cầu, lịch sử hũ).
2. **Đi socket card**, zone `"Simms"`, chỉ JSON; Sunwin bản thường có socket riêng `/ws/bc` (`../../HOP-DONG-BAU-CUA.md` §9).
3. **Bộ lệnh riêng**: `1404` mở ván, `1400` cược, `1409` đặt lại / x2 (một lệnh nhiều cửa), `1401` cược người khác, `1407` kết quả + trả +
   hũ, `1415` lịch sử hũ (BM:1-17). Sunwin: 1100 / 1101 / 1103 / 1104, hũ 207 / 206.
4. **`1407.ps[]` tra người theo `uid`** (BCC:888-898); `rt` là mảng ba `eid` (BCC:804-827), không phải `{d1,d2,d3,d4}`.
5. **Hũ nằm trong `1407.jpl[0]`** (`jpf`, `jpa`, `jpi`, `jpl`, `jpMS`; BCC:912-943) và `202.jpa`, `202.jSRs`. Đời B không có khung
   cập nhật hũ giữa ván.
6. **Một phòng, tự vào**: client vào thẳng dòng đầu của `300.rs` (BCVM:39-53), không có màn danh sách bàn.
7. **Đóng phòng** là `[4,true,2,0,0,words]` (BCVM:54-69); `1410` / `1412` client bỏ qua (BCC:364-366); `7 {t:3}` của Sunwin trên đời B
   chỉ tải hộp thư (`HOP-DONG-XOC-DIA.md` §10).
8. **Hũ phải trả người thật** (ảnh luật): bản 2 của Mô hình A. Bầu Cua của ta đang chạy bản 1 (chỉ nổ ván không có ví, chỉ chia khách ảo,
   `BauCuaRoundStore.cs:366-371`) ⇒ câu L-B3.

### 0.1 Nguồn của từng luật

Chủ chốt 14/12 (phiếu chung `hitgo-CHUNG.md` §9): "Luật thì theo ảnh client go88 , hitclub , còn nếu trong ảnh luật nó không có thì theo ý
của bạn , còn nó có bất buộc theo nó không tự sửa".

- **Ảnh luật**: có, ẢNH (G = H từng byte [ĐO: sha256 `1c2b18c3…bb8a83` cả hai]); nút trợ giúp mở `Help/PopupHelpBauCua` (CPM:725, :790),
  prefab giống từng byte ở hai client [ĐO: `cmp`]. Chữ trên ảnh [ĐỌC: ảnh]: "Trò chơi sử dụng 3 viên xúc xắc in hình 6 linh vật: Bầu,
  cua, cá, tôm, gà, nai"; "Cược lại: Lặp lại cược của phiên trước. Nhấn giữ nút Cược lại sẽ tự động lặp lại cược cho các phiên sau đến khi
  người chơi nhấn Dừng"; "Lịch sử: Dùng để soi kết quả của những phiên trước đó"; "Trúng 1 linh vật: x1 tiền cược", "Trúng 2 linh vật: x2
  tiền cược", "Trúng 3 linh vật: x3 tiền cược"; "Hũ nổ khi 4 ô mini slot ra cùng 1 linh vật. Người chơi có đặt cược vào ô linh vật đó sẽ
  thắng hũ"; "Tiền thắng nổ hũ: Sẽ được chia theo tỷ lệ cược của người chơi: Tiền cược * Tiền hũ / Tổng tiền đặt trong ô nổ hũ".

| Luật | Nguồn | Theo |
|---|---|---|
| 3 xí ngầu, 6 con; một cửa thắng khi con của nó ra ở ít nhất một xí ngầu | ảnh | ảnh = họ (`Gate.cs:47-60`): khớp |
| Trả "x1 / x2 / x3 tiền cược" theo số xí ngầu trúng | ảnh; đọc là tiền LỜI (thua mất vốn, trúng giữ vốn cộng lời) | ảnh = họ: trả 2 / 3 / 4 lần gồm vốn (`Paytable.cs:24-30`): khớp |
| Không phế | ảnh không ghi | lead chốt: theo họ (0%, lợi thế nằm trong tỉ lệ, chủ 15/10, `Paytable.cs:8-16`) |
| **Hũ nổ khi 4 ô mini slot cùng một con**; ai cược cửa con đó thì thắng hũ | ảnh | ảnh. Điều kiện nổ theo Mô hình A bản 2: chỉ khi admin đặt lệnh nổ; ván thường không bao giờ ra bốn ô trùng (SO-LUAT §18, điều kiện 3 của lead) |
| Chia hũ = tiền cược × tiền hũ ÷ tổng cược ở cửa nổ | ảnh | ảnh = `../../THIET-KE-HU.md` §5: khớp, gồm cả người thật ⇒ bản 2 (§9, L-B3) |
| Cược lại, giữ nút để tự cược lại | ảnh; BCC:187-236, :347-353 | ảnh; server nhận `1409` (§6.2) |
| Đặt cược 20 s | ảnh không ghi; client đếm `timeForBettingBC` 20 (GCM:341) | Sunwin bản thường: 20 s |
| Mức tối thiểu, phỉnh, trần cửa | ảnh không ghi | lead chốt 14/12 (L-B6): như Sunwin bản thường — tối thiểu 1.000 (`BauCuaClassicOptions.cs:19`, kiểm ở `Games.BauCua/BetAdmission.cs:176-178`), trần 100 tr mỗi cửa (`Games.BauCua/BetAdmission.cs:78`), phỉnh 10 nút 1K → 50 tr (`BauCuaFourReelsWire.cs:43-44`) |
| Mầm hũ, phần góp | ảnh không ghi | mầm 50.000.000 (chủ 26/12, V980; trước đó 5.000.000 như bản thường 12) · 650 phần vạn · không trần (V640); công tắc hũ của 2012 BẬT ở cả hai cổng (chủ 26/12) |

## 1. Vận chuyển, gid, mã chuẩn

- Socket card, zone `"Simms"`, chỉ JSON. BCVM:24-27 chỉ mở socket Xóc Đĩa riêng khi `canUseSocketXD()`; ta không gửi `gC.sXD` /
  `urlSocketXD` (`HOP-DONG-XOC-DIA.md` §1) ⇒ mọi khung đi socket card. Lệnh lên đi `CardGameCommonRequest` (BCC:561-562; BRH:6-27).
- gid client **14** (`GAME.BAU_CUA = 14`, MCH:103; `"vgcg_14"`, MCH:155); màn đặt `gameID = GAME.BAU_CUA` (BCVM:28).
  🔴 **Trùng số khác game**: gid 14 của Sunwin là Xóc Đĩa Tứ Linh (`KE-HOACH-HITCLUB-GO88.md` §2.3). Bầu Cua thường của Sunwin là gid 12.
- **Mã chuẩn 2012, tên bản `FourReels`** — lead cổng chốt 14/12 (L-B1, §19). Theo bảng mã chuẩn (`../README.md` §5): bản chỉ có ở
  cổng, cùng họ, luật khác ⇒ 2000 + gid Sunwin của bản gần nhất. Bản gần nhất là bản thường Sunwin (gid 12: một bàn chung, nhà cái ăn thua,
  nhịp 32 s, tiền như Lộc Thú) ⇒ **2012** "Bầu Cua · bản Hitclub/Go88" [ĐO 14/12: `2012` chưa có trong bảng §5, chưa có trong migration nào; nay ở V640 và bảng §5]. Khác
  bản thường đúng một luật: hũ của bốn ô slot. Tên theo luật khác như `SevenGates`, `PairStraights`; chữ "reel" là chữ đã dùng cho hai
  cuộn Lộc Thú (`BauCuaReels`). Mã của bản ở `Games/BauCua/FourReels`. Bảng gid đời B: client 14 ↔ 2012. Phòng: `HouseRoomId.Of(2012, 0)` = 2.120.120.000 (trong dải, `HouseRoomId.cs:14-26`);
  client không đọc gì trong số phòng.
- Khung trong phòng `[5,"Simms",rid,{cmd,…}]` (BCC:561; BRH:9-14, :18-25) **không mang gid** ⇒ định tuyến theo (zone, phòng → game, cmd)
  (`CLAUDE.md` §8). Khung xuống `[5,{cmd,…}]` → MGVM:75-80 → BCC:322-376 (BCC gọi `super.onReceiveMessage` trước, khung chung đi GC).
- BCC xử: `1400`, `1401`, `1402`/`1403`/`1411`/`1404` (cùng một nhánh mở ván), `1405`/`1406`/`1407` (cùng một nhánh kết ván), `1409`, `317`,
  `1415`, `1416`; **`1412`, `1410` không làm gì** (BCC:322-376). Server chỉ gửi `1404` và `1407` trong mỗi nhóm.

## 2. Sảnh và vào phòng

Khung sảnh `[6,"Simms","channelPlugin",{…}]` và trả lời: hình dạng chung ở `HOP-DONG-BAN-CHOI` §2.2–§2.5. Phần riêng của Bầu Cua:

- **Không có màn danh sách bàn.** Mở cảnh ⇒ MGVM:46 → `getlistRoomData` → `300` (MGVM:49-51; BCVM:93-97 bỏ khi đang nối lại).
  `BCVM.onGetListTableSuccess` (BCVM:39-53) **vào thẳng dòng đầu** `rs[0]`: `joinRoom(rid, 0, "")`; chỉ đọc `rid`. `rs` rỗng ⇒ không
  làm gì, vòng chờ của MGVM:47 quay mãi [SUY: không có đường tắt nó].
- ⇒ `300` của gid 14 trả **đúng một dòng**: phòng nhà cái của 2012, mọi ô như dòng phòng nhà cái (`../../HOP-DONG-PHONG-NHA.md`): `gid` 14,
  `rid`, `b` 1.000, `sid`, `Mu`, `uC` (người thật + khách ảo), `mM` 1.000, `hpwd:false`, `inc:0` [ĐỊNH NGHĨA, client chỉ đọc `rid`].
  Kể cả khi công tắc game đóng: vẫn trả dòng, để `[3]` trả lời bằng lời (dưới).
- `307` chơi nhanh: không có đường nào của client gửi cho gid 14 [ĐO: `grep BAU_CUA` trong `scripts/`, không có ở `RoomController`]. Nếu
  có thì trả như phòng nhà cái.
- Vào: `[3,"Simms",rid,""]`. `BCVM.onWSCardJoinRoom` (BCVM:77-92): `t[1]` đúng ⇒ `roomID = t[3]`, vào bàn; sai ⇒ tắt vòng chờ, popup `t[4]`
  (người chơi ở lại cảnh trống, tự bấm thoát). Công tắc đóng ⇒ `[3,false,0,0,"Bầu Cua đang bảo trì, mời bạn quay lại sau."]` (câu của bản
  thường, `BauCuaClassicGame.NotServed`, `BauCuaClassicGame.cs:29`).
- Rời: còn cược trong ván (và không `misc.canForceLeave`) ⇒ client chỉ hẹn "Bạn sẽ rời phòng khi kết thúc ván." rồi gửi `[4]` lúc ván xong
  (BCC:1479-1504, :1344-1365). Server luôn nhận rời: nhà cái trả từng cửa, cược nằm lại ván (như Sunwin, `../../HOP-DONG-BAU-CUA.md` §9).
- Vào lại: socket nối lại mà cmd 100 không có `lr` ⇒ BCVM tự gửi lại `[3]` vào `roomID` đang xem (BCVM:70-76). Có `lr` ⇒ đường chung
  (`HOP-DONG-BAN-CHOI` §4; `lr.gid` là gid client 14).

## 3. Cửa, `eid`

`eid` = thứ tự nút trong `listBtnEntry` của PF; nút gửi `onBeatting(index)` (BEB:49-51; BCC:548-566). Đo PF [ĐO: đọc mảng qua `__id__`]:
6 nút `BtnBau`, `BtnCua`, `BtnTom`, `btnCa`, `BtnGa`, `BtnNai` (tên nút cuối có ký tự `\b` ở đầu). Bốn cột slot (`listXocDiaSlotCot`, 4)
đều có `listItemSpriteFrame` = `ic_bau`, `ic_cua`, `ic_tom`, `ic_ca`, `ic_ga`, `ic_nai`; `listEffectNoHuTrenCuaDat` (6) = `bauEffect` …
`naiEffect`, cùng thứ tự [ĐO]. Ảnh xí ngầu theo `getSpriteBauCua` (BCC:828-843), ảnh soi cầu (ILSC:21-36), chữ lịch sử hũ (ILH:90-105):
cùng thứ tự.

| `eid` đời B | Con | Nút | Ảnh ô slot | `Animal` của họ (cửa lưu trong DB, `eid` Sunwin) |
|---|---|---|---|---|
| 0 | Bầu | `BtnBau` | `ic_bau` | `Gourd` = 1 |
| 1 | Cua | `BtnCua` | `ic_cua` | `Crab` = 4 |
| 2 | Tôm | `BtnTom` | `ic_tom` | `Shrimp` = 5 |
| 3 | Cá | `btnCa` | `ic_ca` | `Fish` = 3 |
| 4 | Gà | `BtnGa` | `ic_ga` | `Rooster` = 2 |
| 5 | Nai | `BtnNai` | `ic_nai` | `Deer` = 0 |

🔴 **Đổi ở dây, MỘT bảng** (tiền lệ: `BauCuaLiveAnimals`, `Games.BauCua/Live/BauCuaLiveAnimals.cs:3-60`). Mọi ô mang con đều đi qua nó:
`1400.eid` lên / xuống; `1409.b[].eid`, `1409.ets[].eid`; `1401.ets[].eid`, `1401.ps[].b[].eid`; `202.ets`, `202.ps[].b`, `202.tr[][]`,
`202.jSRs[]`; `1407.rt[]`, `1407.ew[].eid`, `1407.jpl[0].jpMS[]`; `1415.jpl[].eid`. Bên trong (DB, sổ, luật, admin, lệnh nổ của
admin) chỉ dùng `Animal`. `eid` ngoài 0…5 ⇒ lệnh sai dạng.

## 4. `202` — ảnh chụp phòng

`onGetInGameTableInfo` (BCC:464-516); phần chung ở `HOP-DONG-BAN-CHOI` §3.2. 🔴 Client đời B không bắt lỗi quanh bộ xử lý khung: ô đọc
không kiểm mà thiếu thì phần sau của khung bị bỏ dở.

| Ô | Đọc ở | Nghĩa | Gửi |
|---|---|---|---|
| `coins` | :467 → :428-463 | phỉnh của bàn, tăng dần; vắng hay rỗng ⇒ mặc định 100 … 5.000.000 (:430) | luôn (§14) |
| `gS` | :470-472 | 4, 5, 6 ⇒ đang cược | 4 khi cược, 1 khi khác (như Sunwin, `BauCuaClassicPhase`) |
| `ps[]` | :473-491 → GC:440-445 → :523-547 | người trong phòng; thiếu dòng của mình ⇒ client tự thêm (:476-489) | mọi người, như Sunwin bản thường (`ruc` 0) |
| `ps[].dn` | :528 `localeCompare` **không kiểm** | tên | luôn (chuỗi) |
| `ps[].uid`, `m`, `a` | :524-527 | người, số dư, ảnh | luôn |
| `ps[].b` | :499 → :1247-1266 (chỉ khi đang cược) | `[{eid, v}]` TỔNG người đó trên cửa ván này; dòng của mình ⇒ nhãn cược của mình (khôi phục cược khi vào giữa ván) | luôn, `[]` giữa hai ván |
| `b` | :492 | mức bàn | 1.000 [ĐỊNH NGHĨA] |
| `tTU` | :492 → :1227-1234 | tổng người trong phòng; hiện `tTU − 8` ở nút "người khác" | người thật + khách ảo |
| `rmT` | :494 | ms còn lại của pha cược; client đếm `rmT / 1000` trên thanh `timeForBetting` | như Sunwin |
| `ets[]` | :499 → :1239-1245, :1272-1283 | `{eid, v}` tổng cửa; chỉ đặt khi `v > 0` | đủ 6 cửa |
| `jSRs` | :500-503 | NGOÀI pha cược: bốn ô của ván đã xong gần nhất, cột đứng yên | §13: chỉ ván đã `1407` |
| `tr` | :509 → :1530-1536 `t.length` **không kiểm** | soi cầu: mỗi phần tử là MẢNG ba `eid` của một ván, cũ → mới | **luôn**, mảng |
| `jpa` | :510-513 | hũ hiện tại | §9 |
| `cH[]` | GC `onGetInGameTableInfo` | lịch sử chat `{uid, tst (ms), mgs, fu}`; 🔴 client XOÁ hộp chat ở mọi `202` rồi nạp `cH` | luôn: 30 câu cuối của phòng (`history_lines` của trang Bot) |

- Đang cược (`gS` 4): client đếm, đặt bốn cột slot về quay (:496-498), vẽ cược của mọi người theo `ps[].b` và `ets` (`otherBet(e, false)`,
  :499). Ngoài pha cược: cột đứng ở `jSRs` (:500-503) hoặc quay khi không có `jSRs` (:504-508).
- `tr`: client vẽ phần tử cuối lên ô soi cầu nhỏ (`itemLSC`, :515 → ILSC:13-20, đọc `t.length` không kiểm); popup soi cầu vẽ phần tử cuối
  + 30 phần tử trước, đếm phần trăm từng con (LSCB:35-86) ⇒ gửi **tối đa 31** ván [ĐỊNH NGHĨA]. `tr` rỗng (cổng mới, chưa ván nào) ⇒
  :515 ném lỗi ở dòng CUỐI của bộ xử lý: mọi ô đã được đọc xong, không mất gì (§16).
- Không đọc: `md5`, `rs`, `iJPG`, `Mu`, `ruc`, `htr`.

**Khách ảo và chat ảo** (chủ yêu cầu 26/12; khoá `BauCua__FourReels__Bots__Enabled` ở `&portal-app-env`, số khách và số câu ở trang Bot, dòng
2012, V981): chỉ hiển thị, không một dòng DB, không sổ cái (`BauCuaVirtualTable`, `BauCuaFourReelsNarrator`).
- Khách đứng trong `ps[]` với vàng của bàn ảo; vào / ra báo bằng `200` (`t:1` kèm `p:{uid,dn,m,a}`, `t:2` kèm `p:{uid}`) ngay trước `1404`.
  Client ngồi 8 người giàu nhất. Cược của khách đi trong `1401`, trả thưởng trong `1407` như người thật; `tTU` và `uC` đếm cả khách.
- Chat của khách là `102` như người chơi. Không câu nào trùng 18 câu nhanh của client, không câu nào lặp trong 50 câu gần nhất, mỗi khách một kiểu
  gõ (`ChatHand`), biểu cảm là mã `:1` … `:12` của client. Khách chỉ nói về thứ bàn đã cho thấy: con mình đặt, kết quả sau `1407`, soi cầu, hũ.
- Phòng giữ câu chat qua `202` và qua lần deploy (`KeptChat`), cả câu của người thật.

## 5. `1404` — mở ván

`startGame` (BCC:740-803): xoá phỉnh, tắt sáng cửa, hoạt cảnh lắc 0,3 + 2,8 + 0,2 = **3,3 s**, rồi đếm cược `timeForBetting`
(= `timeForBettingBC` 20, BCC:290; GCM:341) (:749-766); 1 s sau đặt bốn cột về quay (:768-772). 3,5 s sau `1404`, nếu đang tự cược lại
⇒ `reBet(1)` (:345-353). Đọc `t.B` (:749), không dùng; `t.tps:[{uid,m}]` (tuỳ chọn) đặt lại số dư ghế (:790-797): không gửi.
⇒ `{cmd:1404}`. Không mang gì của kết quả (§13).

## 6. Lệnh cược

### 6.1 `1400` — một cửa

- Lên: `{cmd:1400, eid, v}` — `v` = phỉnh đang chọn (BCC:548-566). Client tự chặn: ngoài pha cược ("Ván chơi chưa bắt đầu!"), 10% cuối
  thanh ("Nhà cái đã ngừng nhận cược!"), `gold < v` ("Bạn không đủ số dư") (:549-555).
- Xuống (người gửi): `{cmd:1400, eid, b, m, teb}` → `betResponse(mình, m, b, eid, teb)` (BCC:324-331, :567-584): `b` cộng vào nhãn cược
  của mình (BEB:45-48), `teb > 0` ⇒ đặt tổng cửa. `m` không dùng cho chính mình. ⇒ như Sunwin 1101: `b` = phần vừa thêm, `m` = số dư sau,
  `teb` = tổng cửa sau lệnh.
- Số dư của mình: qua `317` mà phương ngữ đời B đẩy khi sổ cái đổi số dư (`HOP-DONG-DANG-NHAP.md`, dòng 317); BCC đặt nhãn ghế khi thanh
  không đếm và không đang lắc (BCC:367-369).
- Từ chối: lỗi `1` `{mgs}` (phần chung). Lời như bản thường.

### 6.2 `1409` — ĐẶT LẠI, ĐẶT X2

- Lên: `{cmd:1409, b:[{eid, v}]}`, chỉ cửa có `v > 0`:
  - "Đặt lại" (`reBet(1)`, BCC:1399-1431): cược của ván trước (`_lastBets`, ghi lúc `1407`, :855-865), mỗi cửa `v` = cược cũ. Không có ⇒
    "Ván trước bạn không đặt cược!", không gửi. Giữ nút ⇒ tự đặt lại mỗi ván ở 3,5 s sau `1404` (:187-236, :345-353).
  - "Đặt X2" (BCC:1366-1398): còn cược trong ván ⇒ gửi cược hiện tại từng cửa (thêm bằng chừng đó); chưa cược ⇒ `reBet(2)`.
  - Client chặn như `1400`, cộng "Bạn không đủ tiền đặt cược!" khi tổng > `gold`.
- Xuống: `{cmd:1409, m, ets:[{eid, b, teb}]}` → `rebetRespone` (BCC:1211-1226): mỗi phần tử ⇒ một `betResponse(mình, m, b, eid, teb)`.
- Tiền: **một `BetRequest` nhiều `BetStake`**, nhận hoặc từ chối TRỌN — họ đã có (`Games.BauCua/BetAdmission.cs:8-11`, Lộc Thú
  `BET_MULTI`). Cửa lặp hay `v ≤ 0` ⇒ lệnh sai dạng (client không gửi). Thiếu tiền cho cả lệnh ⇒ một lỗi `1`.
- Khác Sunwin bản thường: client Sunwin gửi một 1101 cho mỗi cửa, kể cả `v:0` (`../../HOP-DONG-BAU-CUA.md` §9).

## 7. `1401` — cược của người khác

`otherBet` (BCC:1235-1287):
- 🔴 BCC bỏ mọi `1401` đến cách cái trước dưới **200 ms** (BCC:332-341). Sunwin kể mỗi 400 ms (`BauCuaClassicNarrator.BetsTold`,
  `BauCuaClassicNarrator.cs:73`) ⇒ giữ nhịp đó.
- `ets[]`: tổng cửa (:1239-1244); `tTU` ⇒ bộ đếm (:1246).
- Bỏ phần người và phỉnh khi thanh còn < 5% (:1246).
- `ps[]`: `{uid, m, b:[{eid, v}]}` — `v` = TỔNG người đó trên cửa; client bay phần chênh với cái đã vẽ (:1259-1261), đặt tiền `m` cho người
  khác (BCC:580-583). Không đọc `dn`. `uid` không có trong danh sách client ⇒ bỏ dòng (:1250-1252).
- Phần chênh của `ets` với phỉnh đã vẽ ⇒ phỉnh vô danh (:1272-1283) ⇒ không cần dòng đám đông.
- ⇒ như Sunwin 1103, bỏ `dn`, thêm `tTU`.

## 8. `1407` — kết quả, trả, hũ

`finishThisGame` (BCC:844-946). Một khung, như Sunwin 1104; không có khung trả riêng.

| Ô | Đọc ở | Nghĩa | Gửi |
|---|---|---|---|
| `rt` | :847, :850 → :804-827 `t.length` **không kiểm** | ba xí ngầu, mỗi phần tử một `eid`; vẽ xí ngầu, sáng cửa `listBtnEntry[eid]`, đẩy vào soi cầu | luôn, mảng 3 |
| `ps[]` | :845, :888 `i.forEach` **không kiểm** | người được trả | **luôn**, mảng (có thể rỗng) |
| `ps[].uid` | :889 `getPlayer(uid)` | 🔴 tra người theo **uid** (Sunwin tra `dn`) | luôn |
| `ps[].m` | :891-896 | số dư sau quyết toán | luôn, đọc sổ cái sau quyết toán |
| `ps[].wm` | :893 | tiền ván trả về | như Sunwin: GỒM VỐN [SUY, `../../HOP-DONG-BAU-CUA.md` §9] |
| `ew[]` | :846, :899-906 `n.length` **không kiểm** | cửa thắng `{eid}` (client tự bỏ trùng); phỉnh ở cửa không có trong `ew` bay về nhà cái | **luôn**: mỗi con có trong `rt` một lần |
| `wm` (gốc khung) | :867-887 | chỉ dùng khi dòng của mình vắng | không: người có cược luôn có dòng |
| `kes` | :847 | đọc, không dùng | không |
| `jpl` | :912-920 | hũ và bốn ô (§9) | **luôn**, một phần tử |

- `ps` gồm mọi người có cược trong ván (người thật và khách ảo). Người xem không cược, vắng dòng: client giữ `gold` của chính nó.
- Đời B không đọc `ew[].wns` (Sunwin có).

## 9. Hũ và bốn ô slot

### 9.1 Trên dây

`1407.jpl[0]` (BCC:912-943):

| Ô | Đọc ở | Nghĩa | Gửi |
|---|---|---|---|
| `jpMS` | :919 → :930-932 → XSC:86-90, :33-43 | bốn ô slot, mỗi ô một `eid`; cột `i` dừng sau 0,2 × `i` s. Vắng ⇒ bốn cột quay mãi tới ván sau | **luôn**, 4 số |
| `jpf` | :914 | cờ nổ ⇒ sáng cửa `jpMS[0]` (:933-935 → :1672-1679), hoạt cảnh nổ (:936 → :1086-1090) | `true` chỉ ở ván nổ |
| `jpa` | :917 → :921-924; :937-943 | không nổ: client chạy số hũ tới `jpa`; nổ: đặt nhãn = `jpa` sau 7 s | không nổ: hũ sau phần góp của ván; nổ: mầm |
| `jpi` | :916 → :1098-1107 | nổ: nhãn hũ khi hoạt cảnh nổ xong (7 s sau) | = `jpa` |
| `jpl[]` | :918 → :1121-1135 | người trúng `{un, jpr}`; `jpr > 0` ⇒ phỉnh bay tới người đó; của mình ⇒ số "bạn trúng" | nổ: mọi suất (người thật và khách ảo); không nổ: `[]` |
| `jpm` | :915 | đọc, không dùng | không |

- `un`: client so `un` với `displayName` của mình (:1124-1127), rồi tra `getPlayer(un)` theo uid (:1128-1135) ⇒ gửi **uid**
  [ĐỊNH NGHĨA]: suất của mình vẫn hiện nhờ `isMine()` (:1132), suất người khác có phỉnh bay. `jpr` = tiền suất.
- `202.jpa` (BCC:510-513): hũ hiện tại. Đời B không có khung đẩy hũ giữa ván ⇒ số hũ chỉ đổi ở `202` và `1407`.
- Hũ của 2012 BẬT ở cả hai cổng từ 26/12 (`Jackpot__Games__2012__Enabled` ở `&portal-env`). Khi khoá đó TẮT: `202` không gửi `jpa` (nhãn hiện 0, BCC:76); `1407` vẫn gửi
  `jpl[0]` với `jpMS`, `jpf:false`, `jpa:0`, `jpi:0`, `jpl:[]` [ĐỊNH NGHĨA; lead đồng ý 14/12, L-B5 — như Tài Xỉu 100 gửi `tJpV` 0]. 🔴 Đã gửi `jpl[0]` thì `jpa` phải là số: thiếu ⇒
  `addMoreJackpot(undefined − …)` (:921-924) ⇒ nhãn hiện NaN.
- Biểu tượng hũ của Bầu Cua ở sảnh: khoá `BAU_CUA`, `indexKey "0"` (JCM:24, :78-81), qua `vg_jackpots` / `10000 Js` (`HOP-DONG-DANG-NHAP.md`
  §4.4) — đường chung của hũ sảnh đời B. Dòng của ta: `{gid:14, b:0, aid:1, J}` trong `10000` của socket mini, chỉ khi hũ bật và game mở
  (`BauCuaHistoryStore.ReadLobbyPoolAsync`). 🔴 `J` là số bàn đã nói: ván nổ mà chưa trả thì là số vừa nổ, không phải mầm (§13). Bảng hũ ngoài
  sảnh ẩn dòng Bầu Cua khi `J` < 50.000.000 (`min` của `configJackpotsNode`; Hitclub `T588/JackpotContent.ts:78-80`) ⇒ mầm 50.000.000 (V980).
  Cửa hũ công khai của api không có 2012 (`PublicJackpots.ToldAtTheTableAlone`).

### 9.2 Trong ván (bốn điều kiện lead duyệt 13/12, SO-LUAT §18)

1. Bốn ô là một phần kết quả ván, như hai cuộn Lộc Thú: rút bằng RNG mật mã lúc MỞ ván, trong cùng câu `INSERT` với xí ngầu
   (`BauCuaDriver.cs:660`), chỉ đổi được ở bước khoá ván 1 → 2 (trigger GAM02, `V046_baucua_result_override.sql:34-41`). Ván admin nổ: bước
   khoá đặt bốn ô = con của cửa nổ; **xí ngầu giữ nguyên** (khác bản thường và Lộc Thú, `BauCuaRoundStore.cs:376-378`).
2. Không bao giờ gửi ô trước khi khoá ván (§13).
3. Ván thường không bao giờ ra bốn ô trùng nhau: rút lại khi bốn ô trùng. Lead 14/12 (L-B2): hũ chỉ nổ theo lệnh admin; bốn ô trùng mà
   không trả là client chiếu một lần nổ hũ giả ⇒ chốt ở luật thuần + test của 2012. Test RNG tiêm vào cho bốn ô trùng ở lần đầu ⇒ phải rút
   lại; test nhiều ván; đột biến bỏ bước rút lại ⇒ đỏ.
4. Ván nổ: bốn ô = con của cửa nổ, tiền chia theo `../../THIET-KE-HU.md` §5, khung khớp sổ. Đột biến ô lệch cửa nổ ⇒ đỏ.
   Trên DB, điều 3 và 4 có phép đối soát vận hành `BauCuaFourCellsAlikeExactlyWhenPopped` (16/12): bốn ô trùng ⇔ ván có lần nổ đã nổ, trùng
   đúng con của cửa nổ (`../../THIET-KE-BAU-CUA.md` §4.9).
5. Xí ngầu bị ép (admin đặt kết quả, auto thua) và lệnh nổ cùng ván: **không huỷ** lệnh nổ (lead 14/12, L-B4). Ở bản này lệnh nổ chỉ đặt bốn
   ô, không đụng xí ngầu ⇒ hai cần gạt độc lập. Test: xí ngầu đúng như ép, bốn ô trùng con của cửa nổ, hũ trả đúng một lần. Ghi vào
   `../../THIET-KE-HU.md`, phần bản 2012.

### 9.3 Bản 2 — lead chốt 14/12 (L-B3)

Ảnh luật: "Người chơi có đặt cược vào ô linh vật đó sẽ thắng hũ" ⇒ người thật cược cửa nổ phải được chia ⇒ **bản 2** (THIET-KE-HU §4–§6,
chủ duyệt 05/11). Bầu Cua của ta hôm nay chạy **bản 1** [ĐỌC]: lệnh nổ bị huỷ khi có ví cược trong ván, chỉ chia khách ảo
(`BauCuaRoundStore.cs:366-371` gọi `JackpotStore.CloseRoundWithinAsync` bản có `anyWallet`; THIET-KE-HU §1: "chuyển bản 2 sau Rồng Hổ").
Đường bản 2 đã có ở họ hũ chung và đã chạy cho Aviator, Keno, Tài Xỉu 100 đời B: `CloseRoundWithinAsync` nhận ví theo cửa
(`JackpotStore.cs:331-345`), trả suất người thật lúc quyết toán (`JackpotStore.PayWalletSharesAsync`, `JackpotStore.cs:625`; cách gọi:
`AviatorRoundStore.cs:622-643`). Lead chốt 14/12: 2012 chạy bản 2; công tắc hũ mở 26/12 theo lời chủ (§9.1).

## 10. `1415` — lịch sử hũ

- Lên: `{cmd:1415}` (BRH:9-14), khi bấm nút lịch sử hũ, cách lần trước ≥ 1 s; `listMaintenance` chứa `"lshbaucua"` ⇒ chỉ hiện lời bảo trì
  (BCC:1551-1561).
- Xuống: `{cmd:1415, jpl:[…]}` → `showPopupLichSuHuBauCua(n)` (BCC:370-372 → CPM:1141-1157 → PLH:48-50 → `onLoadOk(t.jpl)`, PLH:74-87:
  `t.length` **không kiểm** ⇒ `jpl` luôn là mảng; rỗng ⇒ nhãn phần trăm hiện NaN%, không vỡ).
- Mỗi phần tử (ILH:36-74): `id` (chuỗi, số phiên), `eid` (cửa nổ, đếm phần trăm từng con ở PLH:75-84), `jpa` (tiền hũ nổ), `tfeg` (chuỗi
  thời gian; `" "` đầu tiên thành xuống dòng, :73 — **không kiểm**), `ps:[{dn, jpa}]` (người trúng và suất; client tự xếp giảm dần, hiện 4,
  nút "xem thêm").
- [ĐỊNH NGHĨA] Nguồn: `JackpotStore.ReadHistoryAsync` (`JackpotStore.cs:166-176`), mới trước, 50 lần nổ gần nhất; `id` = số ván `gn`;
  `tfeg` = `"dd/MM/yyyy HH:mm:ss"` giờ `Asia/Ho_Chi_Minh` qua `BusinessCalendar`; `ps` = các suất (`JackpotShare.DisplayName`, `Won`). Không
  tiền: chỉ đọc. Hũ chưa từng nổ ⇒ `jpl:[]`.
- `1416` (danh sách người, phân trang): client chỉ gửi khi hồ sơ đặt `useCmdGetListPlayerBC` (mặc định `false`, GCM:369; BCC:1538-1550) ⇒
  popup dựng từ người client đang giữ. Hồ sơ của ta không đặt ⇒ **không làm** `1416`.

## 11. Đóng phòng

- `1410` (BANK_CANT_START_GAME) và `1412` (CAN_HET): client bỏ qua (BCC:364-366) ⇒ không dùng.
- `7 {message, t:3}` của Sunwin (`BauCuaClassicFrames.Closing`, `BauCuaClassicFrames.cs:235-238`): trên đời B `cmd` 7 là `SERVER_MESSAGE`
  `t` 3 = tải hộp thư (`HOP-DONG-XOC-DIA.md` §10) ⇒ **không gửi**.
- ⇒ Công tắc game đóng giữa lúc chơi: ván đang chạy quyết toán bình thường; lúc lẽ ra là `1404` kế, gửi **`[4,true,2,0,0,"Bầu Cua đang bảo
  trì, mời bạn quay lại sau."]`** cho mọi socket trong phòng. `BCVM.showGameList` (BCVM:54-69, gọi từ GC:836-840): `t[2] === 2` ⇒ popup
  `t[5]`, rồi nạp cảnh sảnh (`HOP-DONG-BAN-CHOI` §2.9). Rời vì drain (`SIGTERM`): cùng khung sau khi ván cuối xong hay được huỷ-hoàn.

## 12. Khung chung dùng trong phòng

**Xếp hạng (menu trong bàn).** `GET {urlRanking}top/vgcg_14/{daily|weekly}/win`, tab hũ `top-jp/vgcg_14/{daily|weekly}` (T611/PopupXepHangGame.ts:237-238, 416-425), có `X-TOKEN`: dòng như
`HOP-DONG-TAI-XIU.md` §6. Người thật: ròng các ván đã quyết toán trong kỳ (`BauCuaHistoryStore.ReadTopWinnersAsync`); cùng người ảo của game
(`../../THIET-KE-QUAN-LY-BOT.md` §16.4). Làm 26/12.

Theo `HOP-DONG-BAN-CHOI` §3.4: lỗi `1` (`mgs` luôn có), chat `102` / `107`, `200` vào/ra (`p:{uid,dn,m,a}` ⇒ BCC:307-315 vào), `206`, `205`
tiền, `310` / `317` số dư. Riêng Bầu Cua:
- Chat: client nâng ngưỡng chặn số trong chat lên 99 chữ số (BCC:316-321); chặn chat khi `gold < minGoldToChat` (mặc định 20.000, GCM:261)
  (BCC:1591-1593). Câu nhanh có sẵn ở client (BCC:1513-1515).
- Ghế: 8 (`maxPositionPlayer`, BCC:126); từ người thứ 15 của danh sách thì ẩn ở góc "người khác" (BCC:537-541).
- Đời B không đọc `1105` / `ruc` / `1106` / `205` riêng của Sunwin (BCC:322-376) ⇒ không gửi.

## 13. Không lộ

Kết quả (ba xí ngầu VÀ bốn ô) gieo lúc MỞ ván, như Sunwin (`../../HOP-DONG-BAU-CUA.md` §9): server biết từ `1404`. Lệnh nổ của admin
nằm trong DB từ lúc đặt tới lúc khoá ván. Quy tắc (SO-LUAT §18, điều kiện 2 của lead):
- `rt`, `jpMS`, `jpf`, `jpl` chỉ đi trong `1407`, sau khoá ván.
- `jSRs` chỉ đi trong `202` NGOÀI pha cược, và chỉ mang ván đã gửi `1407`. Trong pha khoá / lật của ván N, `jSRs` là của ván N − 1.
- `tr` chỉ gồm ván đã gửi `1407`.
- `202`, `1401`, `1404`, `1400`, `1409`, `1415` không mang gì của kết quả ván đang chạy. Hũ (`jpa`) chỉ đổi ở `1407` (phần góp tính lúc khoá).
- Khách ảo và bot chat chỉ thấy những gì người chơi thấy (`CLAUDE.md` quy tắc 17): không ai đọc lệnh nổ trước `1407`.

Chốt kiểm (§19): bài dây đọc mọi khung từ `1404` tới `1407` của một ván, không ô nào mang xí ngầu hay ô của ván đó; `202` gửi trong pha khoá
mang `jSRs` của ván trước; đột biến gửi `jSRs` của ván đang chạy ⇒ đỏ; đột biến thêm ván đang chạy vào `tr` ⇒ đỏ. Lead 14/12 thêm (quy
tắc 17): một socket ngồi xem bàn suốt pha cược (vào phòng, nhận `202`, `1404`, `1401` của người khác) không thấy ô nào trong bốn ô của ván
đang cược. Ô có giá trị 0…5 nên so theo số là vô nghĩa: bài so theo **tên ô** — mọi khung nhận trước `1407` của ván chỉ mang các ô liệt kê
ở §4–§7, không `jpMS` / `jpf` / `jpl` / `rt` / ô lạ nào. Để chứng minh đã nhìn thấy dữ liệu, bài đếm số khung đã đọc và đòi có `202`, `1404`
và ít nhất một `1401`. Đột biến gửi `jpMS` trong `1404` ⇒ đỏ.

## 14. Tiền, phỉnh

- Mọi số tiền là số nguyên ≤ 2^53 − 1. `v` của `1400` / `1409` là số CỘNG THÊM.
- Phỉnh: `coins` của `202`. PF có 18 nút phỉnh và 18 hình phỉnh bay [ĐO]; ít hơn thì client ẩn nút thừa, nhiều hơn thì nhân thêm nút
  (BCC:428-463); atlas có `chip_1g` … `chip_18g` [ĐO: `bc.plist`]. Đời B: 10 phỉnh 1K → 50 tr như bản thường (`BauCuaFourReelsWire.Chips`).
- Cược tối thiểu 1.000, trần 100 tr mỗi cửa (`GateLimits.Default`, `Games.BauCua/BetAdmission.cs:78`), như bản thường (L-B6).
- Hũ: chia `../../THIET-KE-HU.md` §5; suất người thật trả qua sổ cái lúc quyết toán (bản 2, §9.3).

## 15. Thời gian

| | Sunwin bản thường (`RoundSchedule.Default`, `Games.BauCua/RoundSchedule.cs:40-50`; `../../HOP-DONG-BAU-CUA.md` §9) | Client đời B |
|---|---|---|
| Mở | `1404` ở T0; cược mở T0+3 | hoạt cảnh 3,3 s rồi mới đếm (BCC:749-766) |
| Cược | 20 s, T0+3 … T0+23 | `timeForBettingBC` 20 (GCM:341; hồ sơ đổi được, GCM:1158-1159) ⇒ thanh T0+3,3 … T0+23,3; client tự ngừng gửi ở 10% cuối (từ T0+21,3) |
| Tự cược lại | — | `1409` ở T0+3,5 (BCC:345-353) ⇒ 🔴 pha mở không được dài quá 3,5 s, không thì tự cược lại bị từ chối mỗi ván |
| Khoá + lật | 0,5 + 2 s ⇒ `1407` ở T0+25,5 | xí ngầu sau 0,5 s; cột slot dừng dần; chuỗi phỉnh `C` + 2,2 + 0,3 + 1 s (`C` = 2, nổ 3; BCC:925-936) |
| Sau `1407` | 6,5 s tới `1404` kế (T0+32) | `handlePendingPlayers` sau `timeToFinish` 7 s (BCC:137, :937-943); `1404` tới sớm hơn thì `startGame` tự gọi (:749) |

Giữ lịch của bản thường. Ván nổ: hoạt cảnh nổ chạy 7 s từ giây thứ 3 (:1098-1107), lấn sang ván sau ~3,5 s — chỉ là hình (§16). Cấu hình khởi
động của cổng không gửi `timeForBettingBC`, `useCmdGetListPlayerBC` ⇒ client giữ mặc định.

## 16. Hành vi sẵn của client — ghi lại, không sửa

- `202` với `tr` rỗng ném lỗi ở dòng cuối (BCC:515 → ILSC:14): mọi ô đã đọc xong, không thấy gì khác trên màn.
- Số "Nổ hũ" lớn trên màn là số hũ client biết trước ván (`currentJackPotValue`, :1116), chưa gồm phần góp của chính ván nổ; số "bạn trúng"
  (`jpr`) thì đúng. Đời B không có khung đẩy hũ giữa ván để sửa số này.
- Bàn ảo trên 14 người: người từ thứ 15 ẩn, "xem thêm" là popup dựng từ danh sách client giữ.
- Rời phòng khi còn cược ⇒ hẹn rời cuối ván; bấm lại ⇒ "Bạn sẽ ở lại chơi tiếp." (BCC:1479-1504). Hết ván mà hồ sơ báo bảo trì ⇒ tự rời
  (BCC:1354-1357).

⇒ **Không cần vá client** cho Bầu Cua: ảnh luật có, đúng luật server (trừ phần ảnh không ghi, §0.1).

## 17. So với Sunwin bản thường (gid 12)

| | Sunwin | Đời B | Kết luận |
|---|---|---|---|
| Socket | riêng `/ws/bc`, JSON | socket card, JSON | Dây |
| gid | 12 | 14 (Sunwin 14 = Xóc Đĩa Tứ Linh) | Bảng gid đời B: 14 ↔ 2012 |
| Thứ tự `eid` | họ: Nai, Bầu, Gà, Cá, Cua, Tôm | Bầu, Cua, Tôm, Cá, Gà, Nai | Một bảng ở dây (§3) |
| Vào phòng | `307` sau mỗi LogIn, rồi `[3]` | `300` → tự vào dòng đầu, `[3]` | Dây |
| `202` | `gS`, `rmT`, `ps{uid,dn,m,a,b}`, `ruc`, `coins`(10), `htr:[{d1,d2,d3}]` | `gS`, `rmT`, `ps{uid,dn,m,a,b}`, `b`, `tTU`, `coins`, `ets`, `tr:[[e,e,e]]`, `jSRs`, `jpa` | Khác theo dây |
| Mở ván | 1100 `{}` | `1404` `{}` | Đổi số |
| Cược | 1101 `{eid,v}` ⇒ `{eid,b,m,teb}` | `1400`, cùng hình | Đổi số |
| Đặt lại / x2 | một 1101 mỗi cửa (cả `v:0`) | `1409` một lệnh nhiều cửa | Mới ở dây; họ đã có `BetRequest` nhiều cửa |
| Người khác | 1103 `ets`, `ps{uid,dn,m,b}` | `1401` `ets`, `ps{uid,m,b}`, `tTU` | Gần giống |
| Kết quả + trả | 1104 `rt{d1..d4}`, `ps{dn,m,wm}`, `ew{eid,wns}` | `1407` `rt[3]`, `ps{uid,m,wm}`, `ew{eid}`, `jpl[0]` | Khác theo dây |
| Hũ | 207 đồng hồ, 206 nổ; nổ = 3 xí ngầu cùng con | `202.jpa`, `1407.jpl[0]`; nổ = 4 ô slot cùng con, xí ngầu tự do | **Bản mới** (L-B1, L-B2) |
| Lịch sử hũ | HTTP `fetchCardGameJackpot` | `1415` trên socket | Mới |
| Đóng phòng | `7 {message, t:3}` | `[4,true,2,0,0,words]` | Khác theo dây |
| `1105` / `1106` / `205` | có | không đọc | Bỏ |

## 18. Hitclub khác gì

- Mười hai tệp BCC, BEB, BRH, `BauCuaSlotCot`, ILSC, LSCB, BCVM, BM, PLH, ILH, XSC, `UserWinJpBauCua` giống hệt Go88 sau khi bỏ số thư mục
  [ĐO: `diff`, 0 dòng khác]; 15 tệp không phải mã của bundle `baucua` (prefab, atlas, spine) giống từng byte; `Help/PopupHelpBauCua.prefab`,
  `TX/popupBauCuaLichSuHu.prefab`, `TX/contentLshuBauCua.prefab`, `TX/popupUserBauCuaMoreNew.prefab` giống từng byte; ẢNH giống từng byte
  [ĐO]. MGVM giống hệt [ĐO].
- Số thư mục Hitclub: BCC, BEB, BRH, ILSC, `BauCuaSlotCot` ở `subgames/baucua/scripts/T007`; BCVM, LSCB ở `…/T008`; BM ở `scripts/T007`; PLH,
  ILH ở `scripts/T008`; XSC ở `scripts/T774`; MCH ở `scripts/T643` (`BAU_CUA` :103, :153). Dòng không đổi trong các tệp giống hệt.
- CPM Hitclub (`scripts/T642`): `Help/PopupHelpBauCua` :745, :810. GCM Hitclub: `minGoldToChat` :242, `timeForBettingBC` :348,
  `useCmdGetListPlayerBC` :393; cùng giá trị. JCM Hitclub: `BAU_CUA` :78.

⇒ Một bảng dây đời B cho cả hai cổng.

## 19. Việc phải làm

**Đã làm** (làn #3 đợt 3, nhánh `game/baucua2012`, 2026-12-16; plan B1–B7 lead duyệt 16/12):
- Số migration thật là **V640** (bốn ô, CHECK `NOT VALID`, trigger, công tắc 2012 ĐÓNG, dòng `game.jackpot_pool`, `game.baucua_admin_table`
  trả `reels`; mốc EF 20261220030000) và **V641** (`VALIDATE`, mốc EF 20261220031000) — thay V586 / V589 của plan bên dưới (phiếu đợt 3 cấp
  V640–V649). `ck_baucua_round_reels` của V032 giữ nguyên, CHECK mới đứng cạnh (lead 16/12).
- B1 luật thuần bốn ô (`Games.BauCua`, `BauCuaFourReels`); B2 migration; B3 kho ván, lịch sử, hũ bản 2 (H3), bộ hỏi nổ của worker; B4 phòng
  (`Games/BauCua/FourReels`: trò chơi phòng nhà cái, người kể, lệnh, khung; D1, D2, D5, H4, H5); B5 bảng gid đời B 14 ↔ 2012
  (`SocketDialects.SimmsJsonHouses`, D3, D4) trên khung dây đời B của phòng nhà cái mà gói 1 Xóc Đĩa 2009 đưa vào main; B6 trang admin
  (H6: tab 2012, bốn ô của ván đã khoá và của lịch sử, chữ của hũ bản 2, dòng Auto thua, tên công tắc); B7 tài liệu.
- Lệch plan, lead đã chốt: bàn ảo của 2012 tắt lúc đó, BẬT từ 26/12 (§4: khách ảo, chat ảo, tên ảo chia hũ); không bài vàng mới (bài cũ của
  12 / 16 là phép hồi quy). Lệnh nổ 2012 chỉ huỷ khi không ai cược cửa nổ (`../../THIET-KE-HU.md` §13.1).
- H8: hàm nén không đổi (như lead chấp nhận 14/12).
- Trang chỉnh cầu làm lại 26/12 (**V982**): `game.baucua_admin_table` trả thêm sáu cửa (tiền và người thật, tiền và người ảo), người cược, lần nổ,
  mười lệnh nổ gần nhất; hai hàm mới `game.baucua_admin_day` (hôm nay) và `game.baucua_admin_round` (tra một ván). Kết quả của ván đang nhận
  cược không ra khỏi DB ở cả ba. Tiền ảo đọc từ `game.virtual_table_shown` (`../../THIET-KE-QUAN-LY-BOT.md` §17). Ảnh: `SOURCES.md` ở `web/public/baucua/`.

**Host / DB** (thứ tự theo phiếu: sau Poker và Xóc Đĩa):
- H0. **Bài vàng TRƯỚC khi đổi** (như điều kiện 3 của lead chung cho Xóc Đĩa): ván, khoá ván có nổ, quyết toán của gid 12 và gid 16 (khung
  ở mã hoá mà mỗi bản dùng; hàng `game.baucua_round` sau khoá), commit riêng, trước commit đổi kho ván. Sau đổi: bài vàng xanh nguyên.
- H1. Bản Bầu Cua đời B — mã chuẩn 2012, tên `FourReels`, thư mục `Games/BauCua/FourReels` (L-B1): host của bản thường (`Games/BauCua/Classic/`) chạy dưới mã mới với lựa chọn của bản —
  bốn cuộn, hũ bản 2. `BauCuaOptions.Reels` (`BauCuaOptions.cs:12`, đang là `bool` cho Lộc Thú) thành bố cục cuộn của bản (không cuộn / hai
  cuộn Lộc Thú / bốn cuộn); một chỗ chọn theo mã chuẩn, mã lạ ném lỗi, như `XocDiaVariants`. Luật thuần của bốn cuộn ở họ (`Games.BauCua`,
  không I/O): rút bốn ô kèm rút lại khi trùng cả bốn (§9.2 điều 3), mẫu nổ = con của cửa nổ × 4. Luật ván, bảng trả, quyết toán không đổi.
- H2. Migration **V586** (Xóc Đĩa lấy V585), VALIDATE ở **V589** (lead cấp 14/12 từ dải dự phòng của lead); mốc EF của V586:
  20261215103000–103959, của V589: 20261215104000–104959 (lead cổng cấp lại 15/12, dải cũ nằm trước mốc mới nhất của main). V589 phải chạy
  sau V586, vì nó VALIDATE các CHECK mà V586 thêm. Ba điều kiện của lead (14/12):
  1. `game.baucua_round` là bảng lớn, chạy 24/7 trên Sunwin: thêm cột nullable được; mọi CHECK mới thêm `NOT VALID` ở V586 và
     `VALIDATE` ở V589 (migration riêng). Trước deploy, lead cổng xin lead chung đếm dòng.
  2. Sửa trigger V046: thử migration trên DB đã có ván mọi trạng thái (`PostgresFixture.MigrateThroughAsync` + seed), không trên template
     rỗng (`CLAUDE.md` §4, bài V554).
  3. Nén P7b phải giữ được bốn ô (H8).

  Nội dung:
  - `game.baucua_round`: thêm `reel3`, `reel4` (`smallint`), tiền lệ V032; CHECK mới thay `ck_baucua_round_reels`
    (`V032_baucua_jackpot.sql:30`): `reel1`/`reel2` cùng có hay cùng vắng; `reel3`/`reel4` cùng có hay cùng vắng, và có thì `reel1` cũng có;
    mỗi ô 0…5; `NOT VALID` ở V586, `VALIDATE` ở V589 (điều kiện 1).
  - Trigger `game.baucua_round_assert_transition` (`V046_baucua_result_override.sql:37`): thêm `reel3`, `reel4` vào bộ kết quả chỉ đổi được
    ở bước 1 → 2. `GRANT INSERT (reel3, reel4)`, `GRANT UPDATE (reel3, reel4)` cho `platform_app` (như `V032_baucua_jackpot.sql:85-86`).
  - CHECK của bản 2012 (L-B2: chỉ phần viết được trên chính dòng ván, chỉ áp `game_id` 2012):
    `CHECK (game_id <> 2012 OR (reel4 IS NOT NULL AND (status <> 1 OR NOT (reel1 = reel2 AND reel2 = reel3 AND reel3 = reel4))))`.
    Nghĩa: ván 2012 luôn có đủ bốn ô, và ván đang mở không bao giờ có bốn ô trùng. Ván nổ đặt bốn ô ở bước 1 → 2 nên không vướng.
    Phần "bốn ô trùng ⇒ ván đã nổ" **không viết được trên dòng** [ĐỌC]: dòng ván không có cờ nổ (lệnh nổ nằm ở `game.jackpot_pop`,
    `V031_jackpot.sql:39`), và từ V046 trigger cho bước khoá 1 → 2 đổi kết quả tự do (`V046_baucua_result_override.sql:34-41`) ⇒ không có
    CHECK cho phần đó; giữ test luật thuần + test PG, có đột biến (§9.2 điều 3).
  - Công tắc game của mã mới, ĐÓNG tới khi chủ duyệt mở; các dòng đăng ký mà bản thường có cho gid 12. Cập nhật `GameSwitchTests` (đếm tổng
    dòng công tắc ở hai chỗ). Dòng mã chuẩn của bảng `../README.md` §5 đi **cùng commit migration**.
  - 🔴 (điều kiện 2) Thử backfill / CHECK / trigger trên DB có sẵn ván mọi trạng thái (`PostgresFixture.MigrateThroughAsync` + ván 12, 16 đã quyết toán, ván Lộc Thú
    có cuộn), không chỉ template rỗng (`CLAUDE.md` §4, bài học V554).
- H3. Hũ bản 2 cho 2012 (L-B3); chủ bật hũ 26/12, mầm nâng lên 50.000.000 (V980, §9.1); góp 650 phần vạn, không trần (dòng
  `game.jackpot_pool` của 2012 trong V640). Lệnh nổ cùng ván với xí ngầu ép: không huỷ (L-B4). Chỗ huỷ là tham số `forced` của
  `JackpotStore.CloseRoundWithinAsync` (`JackpotStore.cs:328`, :339) do kho ván truyền vào: bản bốn cuộn truyền "ô cuộn bị ép" — không bao
  giờ, vì đặt kết quả chỉ đặt xí ngầu — nên họ hũ chung không đổi, bản 12 / 16 giữ nguyên. Khoá ván gọi `JackpotStore.CloseRoundWithinAsync` bản nhận ví theo cửa (`JackpotStore.cs:331-345`), mẫu
  nổ bốn cuộn; quyết toán trả suất người thật bằng `PayWalletSharesAsync` trước khi đóng ván (khuôn `AviatorRoundStore.cs:622-643`). Gid 12
  và 16 giữ bản 1 (bài vàng H0 chứng minh). Kho ván đọc / ghi bốn cuộn: mở ván (`BauCuaRoundStore.cs:170-220`), khoá ván (:285-306, :376-378:
  ván nổ của bản bốn cuộn chỉ đặt `reel1`…`reel4`), đọc ván (:1154, :1173), lịch sử (`BauCuaHistoryStore.cs:87-103`). Bộ hỏi nổ: thêm mã mới
  vào `BauCuaJackpotAsker` (`Platform.Worker/JackpotPopCommand.cs:39`) với điều kiện ván có đủ bốn cuộn (khuôn `reelGames`,
  `BauCuaJackpot.cs:87`). Thêm mục bản đời B vào `../../THIET-KE-HU.md` §1 và §13.1 (checklist §12).
- H4. `1409`: một `BetRequest` nhiều `BetStake` qua `BauCuaBetWriter`, như Lộc Thú `BET_MULTI`.
- H5. `1415`: đọc `JackpotStore.ReadHistoryAsync` (§10). Không tiền.
- H6. Cần gạt admin: thêm mã mới vào trang Bầu Cua (`BauCua.tsx:16-21`: `GAMES`, `GIDS`, ảnh con) — bảng theo dõi hiện bốn ô; đặt kết quả
  chỉ đặt xí ngầu; lệnh nổ chọn cửa theo `Animal` — và mục Auto thua (`AutoLose.tsx:10-11`, `:30`).
- H7. Dòng THUAT-NGU của tên bản và của bố cục cuộn đi cùng commit mã (`CLAUDE.md` §2).
- H8. Nén P7b (điều kiện 3 của lead). Đã đọc: P7b **không chép ô kết quả nào** của Bầu Cua: nó xoá NGUYÊN ván. Chọn ván: đã kết (3 / 4),
  quá hạn, trừ ván mới nhất của mỗi `game_id` (`V357_live_compaction.sql:520-523`, định nghĩa cuối của `ledger.compactable_rounds`). Xoá:
  `V555_compaction_lode_set_results.sql:558`. Ván còn giữ thì giữ đủ cột, kể cả `reel3`, `reel4`. Thống kê ngày chỉ đọc tiền: không
  migration V5xx nào đọc `die1` của Bầu Cua [ĐỌC: grep]. Thứ sống lâu hơn ván là bản ghi nổ `game.jackpot_pop.results`: không bị nén,
  không có khoá ngoại tới ván, CHECK nhận 1…8 số (`V031_jackpot.sql:63`). Ván 2012 ghi đủ 7 số (3 xí ngầu + 4 ô), và `1415` đọc từ đó
  (§10). Khoản trả suất ví mang tham chiếu `JackpotPop`, không phải tham chiếu ván (`JackpotStore.cs:671`) ⇒ không đi theo lô nén ván.
  ⇒ Hàm nén **không phải đổi**. Nếu lúc viết mã thấy phải đổi: commit riêng, lead cổng chuyển lead chung (như điều kiện M1 của làn Tài Xỉu
  MD5). Bài PG:
  - một ván 2012 nổ có suất ví, thêm một ván mới hơn, rồi chạy nén;
  - lô nén xong, không vướng khoá; `jackpot_pop.results` còn 7 số; `1415` vẫn hiện lần nổ; ván mới nhất còn đủ bốn ô; đối soát sạch;
  - đột biến: ghi `results` thiếu bốn ô ⇒ đỏ.

  Lead 14/12 chấp nhận: không đổi hàm nén, không commit riêng. Lúc viết mã mà thấy phải chạm hàm nén thì dừng, tách commit, báo lead.

**Dây** (đời B, chọn một lần trong `SocketDialects` như mọi game của làn — điểm chọn chung theo plan `THIET-KE-BAN-CHOI` §3.1 của làn Bàn game
bài):
- D1. Bộ khung đời B của phòng: `202`, `1404`, `1400`, `1409`, `1401`, `1407`, `1415` theo §4–§10; đóng phòng `[4,true,2,0,0,words]` (§11).
- D2. Bảng `eid` đời B ↔ `Animal` (§3), một chỗ, dùng cho mọi ô mang con.
- D3. `300` của gid 14: đúng một dòng (§2); `[3,false,…,words]` khi công tắc đóng.
- D4. Bảng gid đời B: 14 ↔ mã chuẩn L-B1.
- D5. Không gửi: `7`, `1410`, `1412`, `1416`, `1105`, `1106`, `ruc`, `htr`, `207`, `206`, `ew[].wns`.

**Client**: không có vá (§16).

**Câu hỏi đã trả lời** (lead cổng, 2026-12-14 — ảnh có thì theo ảnh, ảnh không ghi thì lead chốt, chủ 14/12):
- L-B1. Mã chuẩn **2012** (2000 + gid bản thường, như Xóc Đĩa 2009); tên bản **`FourReels`**, thư mục `Games/BauCua/FourReels`. Dòng
  README §5 đi cùng commit migration.
- L-B2. Hai cột `reel3`, `reel4` trong `game.baucua_round`: đồng ý. Ván không nổ thì bốn ô không bao giờ trùng một con — chốt ở luật thuần +
  test 2012. CHECK trên DB chỉ phần viết được trên chính dòng ván, chỉ áp `game_id` 2012 (H2); phần "trùng ⇒ đã nổ" không viết được trên
  một dòng ⇒ không CHECK, giữ test.
- L-B3. Hũ 2012 chạy bản 2 (trả người thật, theo đường Aviator / `CloseRoundWithinAsync` nhận ví); công tắc hũ ĐÓNG tới khi chủ bật, như
  Tài Xỉu 100. Mầm và phần góp ảnh không ghi ⇒ lead chốt như bản thường 12: 5.000.000 · 650 phần vạn · không trần. H0 bắt buộc.
- L-B4. Không huỷ: lệnh nổ chỉ đặt bốn ô, không đụng xí ngầu ⇒ hai cần gạt độc lập. Test và ghi THIET-KE-HU như §9.2 điều 5.
- L-B5. Hũ tắt: nhãn 0, bốn ô quay rồi dừng, không bao giờ trùng cả bốn — đồng ý, giống Tài Xỉu 100 gửi `tJpV` 0.
- L-B6. Mức tiền như bản thường — đồng ý. Phỉnh client khớp đúng danh sách server nhận: client dựng nút phỉnh từ `202.coins` (BCC:428-463),
  server gửi `BauCuaFourReelsWire.cs:43-44` và nhận mọi số ≥ 1.000 (`Games.BauCua/BetAdmission.cs:176-178`) tới trần cửa ⇒ khớp theo cách dựng.

**Phép đột biến định làm** (mã tiền hũ bản 2; lead cổng chạy PG + đột biến khi xong — mỗi phép phải làm bài tương ứng ĐỎ rồi khôi phục):
1. Bỏ bước rút lại khi bốn ô trùng ⇒ test RNG tiêm và test nhiều ván đỏ.
2. Ván nổ đặt bốn ô khác con của cửa nổ ⇒ test ván nổ đỏ.
3. Bỏ CHECK 2012 trong V586 ⇒ bài PG chèn ván mở có bốn ô trùng (bằng vai trò runtime) đỏ.
4. Bỏ `reel3` / `reel4` khỏi trigger ⇒ bài đổi ô sau bước 1 → 2 đỏ (`GAM02`).
5. Bỏ trả suất ví (`PayWalletSharesAsync`) ở quyết toán của 2012 ⇒ bài hũ bản 2 đỏ (sổ người thật, đối soát).
6. Trả suất ví hai lần (gọi lại với khoá mới) ⇒ bài "hũ trả đúng một lần" đỏ.
7. Kho ván 2012 truyền `forced` = xí ngầu bị ép ⇒ bài L-B4 đỏ.
8. Ghi `jackpot_pop.results` thiếu bốn ô ⇒ bài nén H8 đỏ.
9. Chọn bản 1 cho 2012 ⇒ bài hũ bản 2 đỏ; chọn bản 2 cho 12 / 16 ⇒ bài vàng H0 đỏ.

**Chốt kiểm khi nối** (ngoài mục 7 của phiếu chung):
- Một ván đầu–cuối trên PostgreSQL thật qua dây đời B: cược `1400` vài cửa, `1409` (đặt lại, x2), khoá, trả; sổ cân; tiền từng người bằng bảng
  trả của họ.
- `1409` thiếu tiền cho cả lệnh ⇒ từ chối TRỌN, không cửa nào được ghi (đếm dòng cược và sổ trước / sau); đột biến nhận từng cửa ⇒ đỏ.
- Bảng `eid`: cược `eid` đời B 0 (Bầu) ghi cửa `Gourd`; xí ngầu `Deer` ra `rt` 5; chạy đủ 6 con hai chiều; đột biến đảo hai dòng của bảng ⇒ đỏ.
- `1407.ps` có `uid`; đột biến chỉ gửi `dn` ⇒ đỏ. `ew` đủ mọi con của `rt`, mỗi con một lần.
- `202` luôn có `tr` là mảng các mảng ba số; `1407` luôn có `rt`, `ps`, `ew` là mảng và `jpl[0].jpa` là số; đột biến bỏ một ô ⇒ đỏ.
- Bốn ô (điều kiện 3, 4 của lead): RNG tiêm cho bốn ô trùng ở lần rút đầu ⇒ rút lại; nhiều ván không ván thường nào bốn ô trùng; ván nổ bốn ô
  = cửa nổ, xí ngầu là xí ngầu đã rút (hay đã ép); đột biến bỏ rút lại ⇒ đỏ; đột biến ô lệch cửa nổ ⇒ đỏ.
- Hũ bản 2 trên PostgreSQL thật: người thật cược cửa nổ được trả suất qua sổ cái, đúng `../../THIET-KE-HU.md` §5, `1407.jpl[0].jpl` khớp sổ; đối
  soát sạch; đột biến bỏ trả suất ví ⇒ đỏ.
- Trigger: đổi `reel3` / `reel4` ngoài bước 1 → 2 ⇒ `GAM02`; đột biến bỏ hai cột khỏi trigger ⇒ đỏ.
- Không lộ: §13, có đột biến.
- Gid: gid client 14 trên dây đời B ⇒ phòng của mã mới; gid 14 trên dây Sunwin vẫn là Xóc Đĩa Tứ Linh; đột biến bỏ dòng ánh xạ ⇒ đỏ.
- Gid 12 và 16: bài vàng H0 xanh nguyên; bài dây hiện có giữ nguyên byte.
- e2e client thật hai cổng (Hitclub qua giao diện; Go88 qua dây tới khi có bản build mới): một ván có cược, đặt lại, x2, có người thắng và
  thua; một ván admin nổ có người thật cược cửa nổ; đối soát sổ cái sạch.
