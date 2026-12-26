# Hợp đồng dây — Phỏm đời B (Go88, Hitclub; gid client 8 ↔ mã chuẩn 2008)

Ngày: 2026-12-14 · Trạng thái: **lead cổng duyệt 2026-12-14; L-P1–L-P6 đã trả lời (§19); đã nối 16/12 trên nhánh `game/phom2008`, chờ lead gộp (§19 "Đã làm")** (Giai đoạn 1 của làn Game bài 2). Nội dung: dây trong bàn Phỏm của client đời B,
và chỗ khác hợp đồng Sunwin [`../../HOP-DONG-PHOM.md`](../../HOP-DONG-PHOM.md).

Luật: bản mới **`RisingEats`** của họ `Phom`, lead cổng chốt ngày 2026-12-14 theo hai ảnh luật của client (SO-LUAT §17.1, bản trên nhánh
`portal/rules-a-2`, `abda3dc7`): giá ăn tăng dần, Ù gửi, điều kiện đền của ảnh 1, ù tròn 10 / ù khan 5, không xào khan (§0.1). Mã chuẩn
**2008**: lead chung xác nhận ngày 2026-12-14 (`hitgo-CHUNG.md` §5). Bản `RisingEats` do làn So luật A làm: lúc viết
(14/12) chưa có trên main; **từ 15/12 đã trên main** (luật `2791dc8e`, host `9e4a2cde`, 2008 đóng ở V579; §19 "Phụ thuộc"). Khung bàn chung (sảnh, đặt phòng, vào / ra, dòng ghế, `200`, `203`, `204`, `5`, chat, lỗi, vào lại)
viết ở hợp đồng khung bàn đời B `HOP-DONG-BAN-CHOI` của làn Bàn game bài (nhánh `portal/card-table`, `5f38f499`). Ở đây chỉ ghi Phỏm dùng
chúng thế nào.

Mục lục: 0 Tóm tắt, nguồn luật · 1 Vận chuyển, gid · 2 Phần của khung bàn chung · 3 Lá bài · 4 `202` · 5 `850` · 6 `851` · 7 `852` ·
8 `853` · 9 `854`, `856` · 10 `855` · 11 Lệnh client gửi, tự báo ù · 12 Lỗi · 13 Lá úp · 14 Tiền · 15 Thời gian · 16 Hành vi sẵn của
client · 17 So với Sunwin · 18 Hitclub khác gì · 19 Việc phải làm

**Nguồn.** Mã client dịch ngược, chỉ đọc: Go88 `H:\out\go88_moi_PROJECT` (HEAD `e50fabe2a`), Hitclub `H:\out\hitclub_PROJECT` (HEAD
`a2227eca9`), gốc `assets/`. `PhomMessageHandler`, `PhomRank`, `PhomCardPack`, `PhomScene` giống hệt nhau sau khi thay `T[0-9]{3}` bằng
`T###`; hai prefab của bundle và hai ảnh luật trùng từng byte [ĐO: diff, sha256 2026-12-14]. `PhomController` của Hitclub là **một bản dịch
ngược khác** (tên biến khác, vài chỗ khác mã, §18), nên dòng Hitclub ghi ở bảng dưới. Phía ta: worktree của làn (main `88fdc610`); các tệp
Phỏm và tầng bàn dẫn ở đây không đổi trên main tới `4f77834a` [ĐO: `git diff --stat`].

Ký hiệu: **[ĐỌC]** người lập mở dòng đó ngày 2026-12-14 · **[ĐO]** đo bằng lệnh · **[SUY]** rút ra, chưa kiểm trên client chạy ·
**[ĐỊNH NGHĨA]** client không ràng buộc, hợp đồng tự đặt (đề xuất, lead duyệt). Mọi dòng dẫn là [ĐỌC] trừ khi ghi khác.

Viết tắt (dòng của Go88; Hitclub ở cột phải):

| Viết tắt | Go88 | Hitclub |
|---|---|---|
| PC | `subgames/phom/scripts/T646/PhomController.ts` | `…/T647/PhomController.ts`: :20-163 **cộng 1**; `onJoinRoomPlaying` :186-292 → :189-292, mã khác (:216 → :220, :226 → :229, :240 → :243, :275 → :277, :277 → :278, :287 giữ); :293-881 cùng dòng; :889-1172 **cộng 3**; :1173-1323 **cộng 8**; nút :1324-1367 → :1332-1387, mã khác (§18) |
| PMH | `subgames/phom/scripts/T645/PhomMessageHandler.ts` | `…/T646/…`, cùng dòng |
| PR · PRF | `subgames/phom/scripts/T646/PhomRank.ts` · `subgames/phom/_frompack/PhomRank_3903acad.prefab` | `…/T647/PhomRank.ts`, cùng dòng · cùng tệp; cả hai trùng từng byte [ĐO] |
| GD | `scripts/T063/GameDefine.ts` | cùng đường, cùng dòng (:179, :185, :195) |
| GBC | `scripts/T605/GameBaseController.ts` | cùng đường, giống hệt [ĐO] |
| GC · MGVM · GPM | `scripts/T606/{GameController,MainGameViewModel,GamePlayManager}.ts` | cùng đường; MGVM giống hệt [ĐO] |
| CS · GCS | `scripts/T602/CardSet.ts` · `scripts/T604/GameCardSprite.ts` | cùng đường; CS :123-127 cùng dòng, :336-351 → :337-352 |
| PV · MUI | `scripts/T608/PlayerView.ts` · `scripts/T608/MoneyUI.ts` | cùng đường, giống hệt [ĐO] |
| MCH | `scripts/T642/MessageCardGameHandler.ts` | `scripts/T643/…`; bảng `GAME` cùng dòng; `TableCommand` :276-282 → :274-280 |
| BS | `scripts/T070/BaseScene.ts` | :254-255 → :267-268 |
| RC · TLRN · TBV | `scripts/T638/RoomController.ts` · `scripts/T638/TableListRoomChongQuayNew.ts` · `scripts/T631/TaoBanViewController.ts` | `scripts/T639/…`: RC :75-79 → :72-76, :157-176 → :147-166; TLRN cùng dòng · `scripts/T632/…`, cùng dòng |
| ẢNH 1 · ẢNH 2 | `resources/Help/luatCHoiPhom.png` · `resources/Help/luatCHoiPhom_2.png` | trùng từng byte [ĐO] |

---

## 0. Tóm tắt: đời B khác Sunwin ở đâu

Mã lệnh `850`–`858` (PMH:10-20), bộ 52 lá, mã lá, `pS` 0–7, kiểu kết quả `fT` 2–13 (GD:185-209), bàn chỉ 4 ghế, và gần như mọi ô của các
khung như hợp đồng Sunwin [ĐỌC]. Bộ khung `PhomFrames` (`backend/src/Platform.Protocol/Phom/PhomFrames.cs`) dùng lại. Chỗ khác:

1. **gid 8 ↔ 2008**, bản `RisingEats` (§1). gid 8 trên dây Sunwin vẫn là bản Sunwin `FlatEats`.
2. **`851.fP.pS` = 4**: client đời B chỉ vẽ lá đánh ra, chạy đồng hồ lượt và hiện dấu "ăn" khi `fP.pS` là 4 (PC:1073, :1076-1078). Sunwin
   không gửi `pS` ở `851` ⇒ trang đời B không vẽ gì cả (§6).
3. **`853` thêm `fP.m` và `fP.lm`**: client gán thẳng `fP.m` làm số dư của ghế ăn và hiện `fP.lm` trên đầu ghế bị ăn (PC:923, :981). Sunwin
   không gửi hai ô này ⇒ số dưới tên ghế ăn hỏng (§8). `fP.mX` = **giá × cược** theo F1 (§8).
4. **`202` của Phỏm**: thêm `tft` (không có ⇒ thanh đồng hồ `NaN`, PC:277); `sAMC` ở **cấp ngoài** (client không đọc ở dòng, PC:275); `pS` 7
   của dòng mình gửi 5 (không có nhánh 7 ⇒ mất nút ĐÁNH, PC:226-244); mọi `202` không phải ảnh chụp ván của Phỏm: **mọi dòng `pi:false`**
   (vắng `pi` bị coi là được chia ⇒ `TypeError`, PC:216, :267) (§4).
5. **`855` không gửi `ps[].mes`**: client vẽ lại mọi phỏm đó lần nữa (PC:1025, :1231-1238) ⇒ phỏm hiện đôi (§10).
6. **Ù gửi, hạ còn một lá** (F2, luật mới): server tự kết ván. Khung `854` / `856` của nước đó đi trước, rồi `855` với
   `fP:{uid, pS:6, lCs:[]}`; `fT` 10, hoặc 7 khi có người đền (§10).
7. Khác nhỏ, server không phải làm gì: client **tự gửi `858`** khi một khung có `sMs` từ 9 lá, và 2 s sau khi chia nếu có `cfl` (§11.1) —
   không có nút BÁO Ù; nút không khoá sau khi bấm ⇒ lời từ chối không làm treo nút, **không cần vá client** (§11); câu lỗi giữ của Sunwin, không
   thêm `c` (§12).

### 0.1 Nguồn của từng luật

Chủ chốt 14/12: "Luật thì theo ảnh client go88 , hitclub , còn nếu trong ảnh luật nó không có thì theo ý của bạn , còn nó có bất buộc theo
nó không tự sửa" (phiếu chung `hitgo-CHUNG.md` §9). Hai ảnh luật đã xem 2026-12-14. Mọi dòng dưới đây là luật của SO-LUAT §17 và §17.1 (bản
`portal/rules-a-2`); hợp đồng này không thêm luật nào. Luật Sunwin: [`../../HOP-DONG-PHOM.md`](../../HOP-DONG-PHOM.md) §8.

| Luật | Ảnh | Bản `RisingEats` (2008) | Sunwin |
|---|---|---|---|
| Bộ bài, điểm | ẢNH 1: 52 lá; A = 1, J / Q / K = 11 / 12 / 13 | như ảnh | §8.1, §8.5: khớp |
| Lượt | ẢNH 1: "ăn lá bài người đánh trước ra hoặc bắt từ Nọc 1 lá"; gửi bài vào phỏm của người đã hạ | như ảnh | §8.1: khớp |
| Thắng khi chơi hết | ẢNH 1: "tổng điểm các lá bài còn lại sau khi hạ Phỏm thấp nhất"; bằng điểm: ảnh không ghi | lead chốt 14/12: ai hạ trước thì hơn | §8.5: khớp |
| Về nhì / ba / bét, móm | ẢNH 1: thua 1 / 2 / 3, Móm 4. ẢNH 2 thêm "Cháy: X4" | lead chốt 14/12: "Cháy" là Móm | §8.3: khớp |
| **Giá ăn (F1)** | ẢNH 2: "Ăn bài lần 1: X1", "Ăn bài lần 2: X2", "Ăn cây chốt: X4" | đếm theo **người ăn**: cây thứ nhất của ghế đó trong ván ×1, thứ hai ×2, thứ ba không phải chốt ×2; cây chốt luôn ×4. Người bị ăn trả | 1 mỗi lá, chốt 4 — **KHÁC** |
| Ù thường | 5, cả hai ảnh | 5 mỗi ghế | khớp |
| **Ù tròn, ù khan** | ẢNH 1: 10 / 5. ẢNH 2: 5 / 10 (ngược nhau) | lead chốt 14/12: **10 / 5** theo ảnh 1; nghĩa như Sunwin | 5 / 5 — **KHÁC** |
| **Ù gửi (F2)** | ẢNH 2: "Ù Gửi: X5" | ở lượt hạ, hạ và gửi xong mà chỉ còn đúng lá phải đánh thì ù, ván dừng; trả như ù thường. Hạ xong (không gửi) còn đúng 1 lá cũng ù. Lượt thêm sau khi đã hạ thì không ù gửi. Hạ hay gửi để lại 0 lá: từ chối | không có — **KHÁC** |
| **Đền (F3)** | ẢNH 1: "Nếu ván bài kết thúc với ù và ù này xảy ra trong vòng cuối, người cuối cùng ăn bài trong vòng này (nếu có) sẽ đền". ẢNH 2: "Ù đền: Trả toàn bộ tiền cho người Ù" | "vòng cuối" = lượt hạ của người ù; người đền = ghế ăn **cây chốt cuối cùng** của ván; không ai ăn chốt, hoặc chính người ù ăn chốt cuối ⇒ không ai đền; ù ngoài lượt hạ (ù khan) không đền. Người đền trả phần của cả bàn | người ù ăn 3 lá của cùng một ghế ⇒ ghế đó đền — **KHÁC** |
| **Xào khan (F4)** | 4, cả hai ảnh, không ảnh nào định nghĩa | lead chốt 14/12: không làm; không bao giờ gửi `fT` 13 | không gửi: khớp |
| Chuyển bài | ảnh không ghi | lead chốt 14/12: không chuyển bài | §8.2: khớp |
| Báo ù | ảnh không ghi; client tự gửi `858` (§11.1) | quyền của ghế, như Sunwin; ghế đời B luôn dùng nó ngay | khớp |
| Đồng hồ lượt | ảnh không ghi; client 20 s (PC:585, :1082) | lead chốt 14/12: 20 s | §10: khớp |
| Phế | ảnh không ghi | lead chốt 14/12: 2% phần cuối ván, không phế tiền ăn | §8.3: khớp |
| Số ghế | ảnh không ghi; client chỉ cho bàn 4 ghế (TBV:60-66) | 4, như Sunwin | khớp |

Ảnh 2 ghi ù tròn / ù khan ngược ảnh 1. **Chủ chốt 26/12/2026: luật theo ảnh 1**, sửa hai số ở ảnh 2 (client gói Y). Server đã đúng ảnh 1, không đổi gì.

## 1. Vận chuyển, gid

- Socket card, zone `"Simms"`, chỉ JSON (`JSON.stringify` của mảng, PMH:67-101). Lệnh trong bàn `[5,"Simms",roomID,{cmd,…}]` (PMH:37-42),
  **không mang gid**. Khung xuống `[5,{cmd,…}]` đi qua `PhomMessageHandler.receiveMessage` (PMH:43-66) rồi tới `PC.onReceiveMessage`
  (PC:391-417).
- gid client **8** (`GAME.PHOM`, MCH:90; `"vgcg_8"`, MCH:136). gid 8 của Sunwin cũng là Phỏm nhưng luật khác ⇒ bảng gid đời B ghi tường minh
  **8 ↔ 2008** (lead chung xác nhận 14/12). gid lạ không có dòng thì bị từ chối.
- Định tuyến `852`–`858` theo (zone, phòng → game, cmd) như mọi game bàn (`CLAUDE.md` §8).
- Bộ xử lý: `1` lỗi (PC:393-395); `851` (PC:396-398); `850` (PC:399-403); `855` (PC:404-406); `852`, `853`, `854`, `856` cùng vào
  `changeTurn` (PC:410-415); `857` và `858` bị bỏ (PC:407-409) ⇒ server không gửi hai số đó xuống.

## 2. Phần của khung bàn chung

Viết ở `HOP-DONG-BAN-CHOI` (làn Bàn game bài). Phỏm kế thừa `GameBaseController` (GBC) như Tiến Lên, Sâm. Phỏm dùng các khung đó như sau
[ĐỌC]; thấy thiếu gì thì báo làn đó:

| Khung | Phỏm dùng | Nguồn |
|---|---|---|
| Sảnh `300` | như Mậu Binh: chỉ thẻ "BÀN 4 NGƯỜI", là thẻ mặc định; thẻ "TẤT CẢ" đổi nhãn thành "PHỎM (n)". Dòng `rs` mang `Mu: 4` | RC:75-79; TLRN:75-76, :386-387 |
| Chơi nhanh `307` | `{cmd:307, aid:1, gid:8, inc:false}`: không `b`, không `Mu`, như Mậu Binh | RC:157-176 |
| Tạo bàn | chỉ "4 Người" (`maxPlayer1` 4). 🔴 Ô mật khẩu bắt buộc (gid 8 không thuộc danh sách miễn) ⇒ vá V2 của lead (Mậu Binh L-M4) gồm cả gid 8 | TBV:60-66, :122 |
| `202` phần chung | `b`, `gS`, `rmT`, `aid`, `Mu`, `hpwd`, `tfeg`, `MMBI`, `mMBI`, `ps[]`; `gS` 4 ⇒ `VIEWING`; vào lại chỉ khi `true === re` | GBC:21-84 |
| `202` → `onJoinRoomPlaying` | 🔴 GBC **luôn** gọi `onJoinRoomPlaying` sau `202`, vào lại hay không (GBC:75-79) ⇒ phần riêng §4 chạy ở MỌI `202`, cả bàn đang chờ | GBC:75-79; PC:161-164 |
| `5` sẵn sàng / bắt đầu | `getCmdStart()` = `TableCommand.START` = **5** (cùng số với `READY`). Chủ bàn bấm bắt đầu gửi `{cmd:5}` như Sunwin | PC:148-150; MCH:276-282 |
| Tự sẵn sàng | ghế không phải chủ, bật "tự sẵn sàng" ⇒ gửi `5` khi vào bàn chờ (PC:205), sau mỗi ván (PC:658, :1310-1312, GBC:166-172) | §16 mục 3 |
| `310` | PC và GBC không đặt `gameRutTien` (mặc định `false`, GC:61) ⇒ số dưới tên = ví | như Mậu Binh |
| Lỗi `1` | MGVM hiện `mgs` (BS:254-255 → MGVM:165-177); PC chỉ hiện thêm khi có `c` (PC:360-390) | §12 |

- **`Mu` = 4** ở mọi dòng `300`, mọi `ri`, mọi `202`. Bản Sunwin cũng chỉ có bàn 4 ghế (`PhomGame.cs:38`).
- Dòng ghế: `uid` chuỗi, `As` đối tượng, `pi` tường minh — phần chung (`HOP-DONG-BAN-CHOI` §3.3). Phỏm khắt khe hơn về `pi`: §4.
- Mã chuẩn 2008 không thay đổi gì ở sảnh: client gửi gid 8, dây ánh xạ.

## 3. Lá bài

Mã `0…51`: chất `mã % 4 + 1`, mặt `⌊mã / 4⌋ + 1` (GCS:126-141), trùng cách mã hoá của Sunwin (`../../HOP-DONG-PHOM.md` §5.1; Mậu Binh đời B
§3 đã đối chiếu cùng hàm). Client đổi A thành 14 và 2 thành 15 chỉ để vẽ (GCS:133-141).

Client **không tính gì về luật**: không chấm điểm, không tìm phỏm, không xét ù. Mọi gợi ý đến từ server: `ssc` (nút ĂN), `sMs` (lá gợi ý hạ),
`sAMC` (lá gửi được), `sAC` (thứ tự xếp). Nút XẾP chỉ sắp theo `sAC` cuối cùng nhận được (PC:510-514).

## 4. `202` — phần riêng của Phỏm

`onJoinRoomPlaying` (PC:186-292) chạy sau mọi `202` (§2). Sunwin có hai ảnh chụp ván: vào lại (`ResumeSnapshot`, có `re`) và ngồi xem
(`WatchSnapshot`, không `re`, không `cs`) (`PhomFrames.cs:216-318`). Đời B dùng cả hai, qua phần chung (`gS` 3 → 4, `re` 1 → `true`).

| Ô | Client đọc | Nguồn | Sunwin gửi | Đời B |
|---|---|---|---|---|
| `ps[].pi` | 🔴 dòng có `0 != pi` được coi là **được chia** (:216): vắng `pi` cũng vậy. Dòng đó phải có `dCs`, `sCs` là mảng (:267 → CS:127; :271 → :306) | PC:216, :267, :270-272 | mọi dòng của ảnh chụp ván (`PhomFrames.cs:285`) | ảnh chụp ván: như Sunwin. **Mọi `202` khác** (bàn chờ, ảnh chụp trơn lúc chưa kể chia bài, pha kết quả): **mọi dòng `pi:false`** [ĐỊNH NGHĨA, như Poker đời B L3] |
| `ps[].pS` | dòng mình: 1 ⇒ BỐC, hoặc ĐÁNH khi `rmC` 10; 2, 3, 5 ⇒ ĐÁNH; 4 ⇒ không nút. **Không có nhánh 7** ⇒ không nút | PC:226-244 | 0–5, 7 (`PhomWire.cs:60-85`) | dòng mình: **7 gửi 5** [ĐỊNH NGHĨA]; dòng khác client không đọc |
| `ps[].cs` | dòng mình: tay bài, **mảng** (CS:127); `sAC` có thì thay | PC:225-226 | dòng mình, có thể `[]` | như Sunwin |
| `ps[].rmC` | `10 == rmC` ⇒ lượt đầu 10 lá | PC:223, :229 | dòng được chia | như Sunwin |
| `ps[].dCs` · `ps[].sCs` | chiếu của ghế; lá đã ăn chưa hạ (lấp lánh) | PC:220, :226, :260, :267, :271 | dòng được chia | như Sunwin |
| `ps[].ssc` · `sMs` · `sAC` | dòng mình: nút ĂN; gợi ý hạ (≥ 9 lá ⇒ **tự gửi `858`**, :287-289); thứ tự xếp | PC:222, :245-249, :226 | dòng mình khi tới lượt (`PhomFrames.cs:321-336`) | như Sunwin |
| `sAMC` | 🔴 đọc ở **cấp ngoài** (`e.sAMC`) ⇒ nút GỬI | PC:275 | ở **dòng** mình | **chuyển lên cấp ngoài** (chỉ khung của ghế đó) [ĐỊNH NGHĨA] |
| `mes` | mọi phỏm trên bàn `{uid, meid, cs}`; `getPlayer(uid)` không kiểm | PC:275 → :323-355 | có | như Sunwin |
| `ns` | số lá trong nọc | PC:191, :213, :280 | có | như Sunwin |
| `cP` · `rmT` · `tft` | `startCountDown(rmT / 1e3, 1 − rmT / tft)` | PC:275-279 | `cP`, `rmT` ≤ 20.000; **không `tft`** | **thêm `tft: 20000`** khi có `cP` [ĐỊNH NGHĨA] |

- **Vắng `pi` = được chia.** Vòng đếm người chơi đọc `if (pi)` (PC:194), nhưng vòng vẽ đọc `0 != pi` (PC:216): `undefined` qua được. Dòng qua
  vòng vẽ mà không có `dCs` ⇒ `CardSet.setListCards(undefined)` đọc `t.length` (CS:127) ⇒ `TypeError`, bỏ dở cả phần còn lại của `202` (GBC:80-83
  không chạy). Phần chung (`HOP-DONG-BAN-CHOI` §3.3) đã đòi `pi` tường minh; Phỏm đòi thêm: `pi` truthy **chỉ** ở ảnh chụp ván của Phỏm.
- **`tft`.** Thiếu ⇒ tham số thứ hai `NaN` ⇒ `setProgress(1 − NaN)` (PV:253-254): thanh đồng hồ của ghế tới lượt vẽ sai, không vỡ khung.
  Hai ô `rmT` / `tft` cùng đơn vị ms; với `tft` 20.000 và `rmT` ≤ 20.000 thì thanh chạy đúng phần còn lại.
- **`pS` 7 → 5.** Sunwin dùng 7 cho "vừa gửi, còn phải đánh" (`PhomWire.cs:83-84`). Client đời B có `ADD_MELD = 7` (GD:193) nhưng
  `switch` không có nhánh đó ⇒ vào lại sau khi gửi thì không có nút ĐÁNH, phải chờ máy đánh hộ. 5 (`LAYING`) cho đúng nút ĐÁNH (:235-238).
- **Ngồi xem**: dòng mình `pi:false` ⇒ bị bỏ qua; dòng ghế khác vẽ lưng bài, chiếu, phỏm. Bàn "ẩn danh" thì lá vẫn úp với người xem [SUY: PC:199, :267]
  (§16 mục 5) — client Sunwin có vá cho chỗ này (`../../HOP-DONG-PHOM.md` §4), đời B giữ mặc định client như Mậu Binh L-M2.
- **Không cần `850` cho ghế không được chia**: host gửi ảnh chụp ngồi xem cho mọi ghế ngồi mà không được chia, ngay sau khi kể chia bài
  (`TableActor.Round.cs:685-693`). Trang đó qua `onJoinRoomPlaying` ⇒ có bộ lá từng ghế (`mapCardSet`), lá đánh ra về đúng chiếu, và
  `isDealCardEd` = true (PC:196).

## 5. `850` — chia bài

`dealCards` (PC:515-588) [ĐỌC]: đọc `cs` (tay mình), `lpi` (**mảng**, đọc `length` không kiểm, :536), `cfl`, `tP.uid` (tuỳ chọn, :525).
Sunwin `PhomFrames.Deal` (`PhomFrames.cs:49-73`) gửi đúng các ô đó, riêng từng ghế được chia ⇒ **giữ nguyên**.

- `cs` vẽ theo thứ tự mảng (:548-566); `cs` của Sunwin đã là thứ tự xếp gợi ý ⇒ trông như đã xếp.
- `cfl` ⇒ 2 s sau tự gửi `858` (:541-545) — ù khan, hoặc ghế đi đầu đã ù với 10 lá.
- `tP.uid` là mình ⇒ nút ĐÁNH (:577-580). Đồng hồ 20 s của ghế đi đầu chạy **ngay lúc nhận** `850` (:584-586), không chờ hoạt cảnh (§15).
- Nhận `850` khi đang chơi thì vẫn chia lại từ đầu (:399-403) — không tự nối lại như client Sunwin.

## 6. `851` — đánh một lá, lượt mới

Nhánh `default` của `changeTurn` (PC:1068-1106) [ĐỌC]:

- `fP.uid`, `fP.pS`, `fP.dCs` (:1073). 🔴 **Mọi việc vẽ nằm trong `switch (fP.pS)` chỉ có nhánh 4 `DISCARD`** (:1076-1078): dừng đồng hồ mọi
  ghế, chạy 20 s cho `tP` (:1082), đưa lá đánh từ tay (mình) hoặc từ vị trí ghế (ghế khác) về chiếu (:1085-1094), hiện dấu "ăn" (:1095-1103).
  Sunwin gửi `fP:{uid, dCs}` không `pS` (`PhomFrames.cs:81-95`) ⇒ trang đời B không vẽ lá đánh, không đồng hồ.
  ⇒ Đời B: **`fP.pS: 4`** ở mọi `851` [ĐỊNH NGHĨA; 4 cũng là `pS` "đã đánh, không tới lượt" của Sunwin].
- `fP.uid` phải là một ghế trên bàn: `getOtherCardPosition(getPlayer(uid))` đọc `indexPos` không kiểm (:1085 → :589-590).
- `tP.uid` là mình ⇒ nút BỐC, nút ĂN theo `ssc` (:1076). Ghế khác ⇒ tắt nút.
- `ssc` ⇒ dấu "ăn" trên lá vừa đánh, bấm lá đó là gửi `853` (:1095-1103, :1109-1112). Dấu này hiện ở **mọi** trang nhận `ssc` ⇒ như Sunwin,
  `ssc` chỉ ở khung riêng của ghế tới lượt (`TurnToNextFrame`, `PhomFrameTypes.cs:95-114`).
- `ssc` còn đặt `currentTakeCardID = i.cs` (:1076) để làm thân của `853` (§11). Sunwin không gửi `cs` ở cấp ngoài ⇒ thân `853` không có `cs`
  (`JSON.stringify` bỏ `undefined`). Server không đọc thân `853` (`PhomWire.cs`: "asked with no body") ⇒ **không thêm** `cs`.
- `sAC` có thì thay thứ tự xếp (:843-845). Sunwin không gửi ở `851`; giữ.

## 7. `852` — bốc

Nhánh `DRAW_CARD` (PC:854-904) [ĐỌC]: `uid`, `mom`, `cs`, `sMs`, `sAMC`, `mes` ở **cấp ngoài**.

- Ghế bốc (khung riêng): lá `cs` vào tay (:865-873), nút ĐÁNH (:879-880), gợi ý hạ `sMs` (:882 → :1163-1172: nút HẠ chỉ hiện khi chiếu
  mình đã có ≥ 3 lá, tức lượt hạ [SUY]), nút GỬI theo `sAMC` (:883-888).
- Ghế khác: một lưng bài bay về ghế bốc (:889-900). `mom` ⇒ dấu "Móm" (:901-903). Như Sunwin (`PhomFrames.cs:102-118`) ⇒ **giữ nguyên**.
- 🔴 **Tự gửi `858`** khi `mes` có đúng 3 phỏm, hoặc `sMs` (không có thì `mes`) từ 9 lá (:864). Sunwin không bao giờ gửi `mes` ở `852` ⇒ giữ
  vậy (§11.1).

## 8. `853` — ăn; tiền = giá × cược

Nhánh `TAKE_CARD` (PC:905-984) [ĐỌC]: `Q = fP` (không có thì cả khung, :908); `Q.uid` ghế ăn, `Q.puid` ghế bị ăn, `Q.m`, `Q.mX`, `Q.lm`; ở cấp
ngoài `cs`, `cmc`, `sMs`, `ic` (:909-916).

| Ô | Client làm | Nguồn | Sunwin | Đời B |
|---|---|---|---|---|
| `fP.puid` | bộ lá chiếu của ghế bị ăn; không có ⇒ **bỏ cả khung** (`break`) | :918-921 | có | như Sunwin |
| `cs` | lá bị ăn, rút khỏi chiếu đó | :922 | có | như Sunwin |
| `fP.m` | 🔴 `I._realMoney = m; I.setMoney(m)` cho ghế ăn | :923 | **không** | **thêm**: số dư của ghế ăn như bàn đang hiện (`m` của dòng ghế), **không đổi** giữa ván [ĐỊNH NGHĨA, SO-LUAT §7] |
| `fP.mX` | số `+mX` bay ở ghế ăn | :976-977 | giá × cược | **giá × cược theo F1** |
| `fP.lm` | số bay ở ghế bị ăn; `> 0` khung thắng, còn lại khung thua (MUI:21-30) | :981-982 | **không** | **thêm `−mX`** [ĐỊNH NGHĨA, như `lm` âm của Tiến Lên, `HOP-DONG-BAN-CHOI` §9.2] |
| `ic` | `1 == ic` ⇒ dấu "Ăn Chốt" | :923 | có | như Sunwin |
| `cmc` | chuyển bài: dời lá `cmc` sang chiếu ghế bị ăn | :953-966 | không gửi | **không gửi** (không chuyển bài) |
| `sMs` | ghế ăn: ≥ 9 lá ⇒ **tự gửi `858`** (:967); gợi ý hạ | :916, :967 | chỉ khung riêng ghế ăn | như Sunwin |

- **Tiền ăn không đổi số dư giữa ván.** Phỏm giữ tiền theo ván: không bút toán nào giữa ván, tiền ăn trả trong một quyết toán cuối ván
  (`../../HOP-DONG-PHOM.md` §9). `fP.m` vì thế là số dư thật của ghế ăn, giống số đang hiện; số bay `+mX` / `−mX` chỉ là hiệu ứng. Số dưới tên
  đổi ở `855` (`ps[].m`). Muốn số dư đổi ngay lúc ăn như bản gốc thì cần một plan đường tiền riêng, chủ duyệt (lead cổng, 13/12).
- **`mX` = giá × cược** (F1): `PriceInStakes × b`, như Sunwin tính hôm nay (`PhomRound.cs:212`); chỉ bảng giá đổi:

  | Cây của ghế ăn trong ván | Giá (lần cược) |
  |---|---|
  | thứ nhất (không phải chốt) | 1 |
  | thứ hai (không phải chốt) | 2 |
  | thứ ba, không phải chốt | 2 |
  | cây chốt, bất kể thứ mấy | 4 |

  Ví dụ cược 1.000: A ăn của D lá thứ nhất ⇒ `mX` 1.000, `lm` −1.000; A ăn tiếp lá thứ hai ⇒ 2.000; A ăn chốt ⇒ 4.000.
- Thiếu `fP.m` ⇒ `setMoney(undefined)`: nhãn "NaN" dưới tên ghế ăn tới hết ván (MUI:22 qua `formatMoneyNumber`) [SUY: chưa đo chữ hiện].

## 9. `854` hạ, `856` gửi

**`854`** (PC:985-1061) [ĐỌC]: `uid` cấp ngoài (`getPlayer` không kiểm, :987, :996), `mes` (không có thì `lCs`) `[{meid, cs:[mã]}]`, `sAMC`.
- `sAMC` ⇒ nút GỬI ở **mọi trang nhận** (:988-991) ⇒ như Sunwin, chỉ trong khung riêng của ghế hạ (`PhomFrames.cs:157-166`).
- Trang của ghế hạ: dựng phỏm từ lá trên tay (:996-1016), tắt nút HẠ, bật ĐÁNH (:997-1000).
- Trang khác: dựng phỏm từ lá đã ăn (lấp lánh) hoặc từ vị trí ghế (:1017-1059). Phỏm `meid` đã có trên bàn thì bỏ qua, **trừ khi** khung có đúng
  3 phỏm hoặc đang dựng kết ván (:1025) — §10.
- Sunwin gửi `{uid, mes, sAMC?}` ⇒ **giữ nguyên**.

**`856`** (PC:1062-1065 → `guiBai` :1113-1148): `uid`, `aMs` `[{meid, cs: mã}]` — `aMs` là mảng, đọc `length` không kiểm (:1114). Tìm phỏm theo
`meid` (:1119, :1132). Sunwin gửi `{uid, aMs}` công khai (`PhomFrames.cs:169-191`) ⇒ **giữ nguyên**.

## 10. `855` — kết ván

`finishGame` (PC:1192-1253) rồi `runAnimationFinishGame` (PC:1254-1304) [ĐỌC].

**`fP`** — nước kết ván (:1208-1244):
- `fP.lCs` (không có thì `fP.mes`) **khác rỗng** ⇒ theo `fP.pS`: 3 / 2 / 7 thì diễn lại nước bốc / ăn / gửi bằng chính `fP` (:1214-1227); rồi
  dựng phỏm `fP` và **mọi dòng `ps[]` có `mes` / `lCs`** với cờ "kết ván" (:1231-1238); kết quả hiện sau 2 s (:1203, :1246-1249).
- `fP.lCs` rỗng (hoặc không có cả hai) ⇒ `changeTurn(855)`: với `fP.pS` 4 thì vẽ lá đánh cuối `fP.cs` (§6; :1085 dùng `cs` khi kết ván); với 6
  không vẽ gì (:1240-1242). Kết quả hiện ngay (:1250-1251).
- Trang chưa có ván (`isDealCardEd` false) dựng tạm từ `ps` trước (:1208, :528-534) và chờ thêm 1–2 s (§15).

🔴 **Phỏm vẽ đôi.** Cờ "kết ván" làm điều kiện ở :1025 luôn đúng ⇒ trang ghế khác dựng **mọi** phỏm trong khung, kể cả phỏm đã nằm trên bàn từ
`854`. Sunwin gửi `ps[].mes` = các phỏm ghế đó đã hạ (`PhomFrames.cs:366-369`) ⇒ ở ván ù, mọi phỏm đã hạ của ghế khác hiện hai lần. ⇒ Đời B
**không gửi `ps[].mes`** [ĐỊNH NGHĨA]. Phỏm của người ù (`fP.lCs`) chưa từng lên bàn (đã hạ thì không báo ù được nữa) ⇒ dựng đúng một lần.

**Ba dạng `fP` của bản `RisingEats`** [ĐỊNH NGHĨA; hai dạng đầu như Sunwin `PhomFrames.cs:198-206`]:

| Ván kết bằng | Khung trước `855` | `855.fP` | Client |
|---|---|---|---|
| báo ù `858` (ù thường, ù tròn) | — | `{uid, pS:6, lCs:[phỏm]}` | bày phỏm người ù, 2 s sau hiện kết quả |
| báo ù khan `858` | — | `{uid, pS:6, lCs:[]}` | kết quả ngay |
| **Ù gửi, hạ còn một lá (F2): server tự kết** | `854` của nước hạ, `856` của nước gửi, như mọi lần | `{uid, pS:6, lCs:[]}` | phỏm và lá gửi đã trên bàn; kết quả ngay |
| đánh lá cuối | — | `{uid, pS:4, cs: mã}` | vẽ lá đánh, kết quả ngay |

- Ù gửi **không** dùng `pS` 7: với `lCs` khác rỗng, client diễn lại nước gửi từ `fP.aMs` (:1222-1224) ⇒ lá gửi hiện hai lần. Với `lCs:[]`
  thì `pS` không còn tác dụng (:1240-1242); dùng 6 cho mọi ván ù.
- Không có `858` của ghế trong Ù gửi: server kết ván ngay trong bước của lệnh `854` / `856`, khung kết ván dựng sau quyết toán như mọi `855`.

**`ps[]`** — mọi ghế được chia (:1265-1300): `uid` (`getPlayer` **không kiểm**, :1272-1273), `fT`, `mX`, `m`, `cs` (mảng; ghế khác lật bài bằng nó,
:1275-1277), `pt`. `m` thành số dư và `_realMoney` (:1274). `mX > 0` ⇒ hiệu ứng thắng (:1280-1282). Ghế được chia không rời được giữa ván
(`PhomRound.cs:165`; `TableActor.Seats.cs:162-179`) ⇒ mọi dòng còn trên bàn lúc `855` tới. Sunwin gửi đúng các ô đó (`PhomFrames.cs:338-375`).

**`fT`** — nhãn hiện trên ghế: `PhomRank.setRank(fT)` lấy hiệu ứng thứ `fT − 2` của PRF (PR:13-38; PC:1290-1293). PRF có 12 hiệu ứng [ĐO:
đọc `listEffect` của prefab, tra uuid sang tệp `.meta`]. `EPhomRank` (GD:195-209):

| `fT` | `EPhomRank` | Hiệu ứng (PRF, chỉ số `fT − 2`) | Bản `RisingEats` gửi khi |
|---|---|---|---|
| 0 | — | không (`setRank` ẩn) | ghế thua một ván ù và không đền |
| 2 · 3 · 4 | `NHI` · `BA` · `BET` | 0–2, ngoài bundle | về nhì / ba / bét (ván chơi hết) |
| 5 | `MOM` | 3 `Spines/Mom` | móm |
| 6 | `U_KHAN` | 4 `Spines/UKhan` | ù khan (không bao giờ đền) |
| 7 | `U_DEN` | 5 `Spines/UDen` | ù thường **hoặc Ù gửi** có người đền (F3) |
| 8 | `U_DEN_TRON` | 6 `Spines/UTron_Den` | ù tròn có người đền |
| 9 | `U_TRON` | 7 `Spines/UTron` | ù tròn |
| 10 | `U_THUONG` | 8 `Spines/ToiU` | ù thường, **Ù gửi**, hạ còn một lá |
| 11 | `NHAT` | 9, ngoài bundle | nhất (ván chơi hết) |
| 12 | `DEN_LANG` | 10 `Spines/VoNo` | ghế đền (ghế ăn cây chốt cuối, F3) |
| 13 | `XAO_KHAN` | 11 `Spines/XAOKhan` | **không bao giờ** (F4) |

- Client không có kiểu riêng cho Ù gửi (GD:195-209) ⇒ dùng nhãn ù thường 10, hoặc 7 khi có đền (lead 14/12). Ù gửi không thể là ù tròn: luôn
  còn đúng một lá phải đánh.
- `PhomFrames.Places` đã cho 0, 2–12 và cấm 13 (`PhomFrames.cs:39-40`) ⇒ không đổi.
- Kết quả hiện **5 s cứng** rồi về bàn chờ (:1301-1303), không theo `tfeg` (§15).

## 11. Lệnh client gửi

Mọi lệnh là `[5,"Simms",roomID,{…}]` (PMH:37-42) [ĐỌC]. Thân giống Sunwin (`../../HOP-DONG-PHOM.md` §5.2):

| cmd | Thân | Gửi khi | Nguồn |
|---|---|---|---|
| `852` | `{cmd}` | BỐC | PMH:80-84; PC:1342-1346 |
| `853` | `{cmd, cs}` — `cs` thường vắng (§6); server bỏ qua thân | ĂN, hoặc bấm lá có dấu "ăn" | PMH:74-79; PC:1337-1341, :1109-1112 |
| `854` | `{cmd, cs:[mã]}` — mảng các lá đang chọn, **có thể rỗng** (Go88) | HẠ | PMH:91-96; PC:1347-1352 |
| `856` | `{cmd, cs:[mã]}` — mảng các lá đang chọn | GỬI | PMH:85-90; PC:1358-1362 |
| `857` | `{cmd, cs: mã}` — **một số** (`getCardSelected` trả `serverCode`, CS:336-343) | ĐÁNH, đúng một lá đang chọn | PMH:67-73; PC:1324-1336 |
| `858` | `{cmd}` | **chỉ tự động** (§11.1) | PMH:97-101; PC:1363-1367 |
| `5` | `{cmd:5}` | sẵn sàng / chủ bàn bắt đầu — khung chung | PC:148-150 |

- **Nút không khoá sau khi bấm**: Phỏm không có cờ kiểu `isClick` của Xì Tố [ĐO: `grep isClick` trong PC không ra dòng nào]. Lời từ chối chỉ hiện popup; nút giữ nguyên
  ⇒ bấm lại được ngay. **Không cần vá client** như VXT-1.
- Bấm ĐÁNH khi chọn hai lá ⇒ "Chỉ được đánh một lá bài"; không chọn ⇒ "Phải chọn bài để đánh" — client tự chặn, không gửi (:1325-1331).

### 11.1 Tự báo ù

Không có nút BÁO Ù: `btnBaoU` chỉ bị tắt (PC:420, :1197). Client gọi `onBtnBaoU` (gửi `858`) ở các chỗ sau:

| Chỗ | Điều kiện | Nguồn |
|---|---|---|
| sau `850` | `cfl`, 2 s sau | PC:541-545 |
| `852` | `mes` có đúng 3 phỏm; hoặc `sMs` (không có thì `mes`) ≥ 9 lá | PC:864 |
| `853` | `sMs` (không có thì `mes`) ≥ 9 lá | PC:916, :967 |
| `202` | dòng mình `sMs` ≥ 9 lá | PC:249, :287-289 |

🔴 Vì vậy trên dây đời B: **`sMs` có từ 9 lá ⇔ ghế đó báo ù được ngay lúc ấy**. Thiếu chiều "⇐" thì người chơi đời B không bao giờ ù được
(không có nút); thiếu chiều "⇒" thì client gửi `858` rồi nhận "Ù không hợp lệ!". Sunwin lấy `sMs` từ cùng hàm xét ù (`Round.ViewOf`:
`toLay` = các lá của cách ù khi ù được) — SO-LUAT §7 ghi [SUY]; bản `RisingEats` phải giữ điều đó, chứng minh bằng bài tính chất ở Giai đoạn 2
(§19). Không bao giờ gửi `mes` ở `852` / `853`. Ù gửi không đi qua `858` (§10).

Hệ quả luật, không phải dây: người chơi đời B không giữ ù lại được (vd. chờ ù tròn) — SO-LUAT §17 dòng "Báo ù".

### 11.2 Máy đánh hộ (hết giờ)

Làn So luật A chốt ở bước 3 (trên main là `9e4a2cde`); số dòng dưới đây là của main, người lập đọc lại 15/12 [ĐỌC]:
- Hết giờ lượt, host đánh **phần còn lại của lượt** liền một mạch: mỗi nước là `Round.TimeoutMove`, tới khi ghế đánh lá hoặc ván kết
  (`PhomRound.cs:130-162`). Cả dãy khung của lượt máy trả về trong một bước. Mỗi nước ra đúng khung như nước của người chơi (`852`, `854`,
  `856`, `851`); không ô nào trên dây nói nước do máy đánh.
- Thứ tự nước (`Round.cs:556-601`): ù khan khi có; bốc; **báo ù khi tay ù được** (`:575-578`); ở lượt hạ thì hạ cách xếp để lại ít điểm nhất
  (`:580-583`); đã hạ thì gửi **từng lá một**, mỗi lá một `856`, hết lá gửi được thì đánh lá cao nhất (`:585-597`).
- Máy **không bao giờ ù bằng nước hạ**: tay ù được (`Wins`: cách xếp chặt nhất còn ≤ 1 lá lẻ, `:654-655`) thì máy báo ù trước ⇒ nước hạ của máy
  để lại ít nhất 2 lá. Máy báo ù là ván ù thường: `855` `pS` 6, `lCs` = phỏm của cách ù, `fT` 10, hoặc 7 khi có đền (§10).
- Máy **có thể Ù gửi**: lá gửi để lại đúng 1 lá ở lượt hạ thì ván kết như Ù gửi của người chơi, dây y hệt §10: `854` / `856` trước, rồi `855`
  `fP:{uid, pS:6, lCs:[]}`, `fT` 10 hoặc 7, ghế đền 12; không đồng hồ, không `851` sau đó (H3).

## 12. Lỗi

Lời từ chối đi đường chung: `RoundStep.Refused(Words)` ⇒ `{cmd:1, mgs}` chỉ tới người gửi, **không `c`**. Hai bộ xử lý nhận nó:
- MGVM hiện `mgs` (BS:254-255 → MGVM:165-177);
- PC chỉ hiện khi có `c` (400–406 ⇒ câu của client, PC:360-390).

⇒ Giữ `{cmd:1, mgs}` không `c`: **một** popup. Thêm `c` sẽ ra hai popup. Câu giữ của `PhomWords` (như Sunwin `../../HOP-DONG-PHOM.md` §7). Một
câu lệch một chữ với câu của client đời B: server "Phải hạ trước khi đánh bài!" (`PhomWords.cs:26`), client đời B "Phải hạ phỏm trước khi đánh
bài!" (PC:381; Hitclub tự hiện câu đó khi nút HẠ đang bật, §18) — câu hỏi L-P5.

## 13. Lá úp — ai thấy gì

Như Sunwin (`../../HOP-DONG-PHOM.md` §11). Ô mới của đời B (`fP.pS`, `fP.m`, `fP.lm`, `tft`, `sAMC` cấp ngoài, `pi:false`) không mang lá nào.
`sAMC` chuyển lên cấp ngoài vẫn chỉ trong ảnh chụp của chính ghế đó (ảnh chụp vào lại đi riêng từng ghế; ảnh chụp ngồi xem không có gợi ý).

| Khung | Mang lá của | Ai nhận |
|---|---|---|
| `850.cs` | người nhận | chỉ người nhận |
| `852.cs`, `sMs`, `sAMC`, `sAC` | người bốc | chỉ người bốc |
| `853.sMs`, `sAC` | người ăn | chỉ người ăn |
| `202.ps[mình].cs`, gợi ý, `sAMC` cấp ngoài | người nhận | chỉ người nhận (vào lại) |
| `851`, `853.cs`, `854`, `856`, `dCs`, `sCs`, `mes` | lá công khai | cả bàn |
| `855.ps[].cs` | lá còn trên tay mọi ghế | cả bàn, sau quyết toán |

Chốt (Giai đoạn 2): bộ soi bất-can-thiệp của Sunwin chạy trên dây đời B — đổi tay bài của ghế khác hoặc nọc ⇒ mọi khung tới người khác giống
từng byte. Đột biến: chép `sMs` vào khung `AllExcept` ⇒ đỏ.

## 14. Tiền trên dây

Như Sunwin (`../../HOP-DONG-PHOM.md` §9): giữ theo ván; `m` ở dòng ghế = số dư như khung chung định nghĩa; `855.ps[].m` số dư sau quyết toán,
`ps[].mX` số ròng sau phế. Mọi số nguyên ≤ 2^53 − 1. Khác:
- `853.fP.mX` theo bảng giá F1 (§8); `853.fP.m` (số dư không đổi), `853.fP.lm` = −`mX`.
- Ù tròn 10, ù khan 5, Ù gửi 5, đền theo F3; người đền trả phần của cả bàn (§0.1).
- Mức giữ lúc chia của bản mới: **17 × (n − 1)** cược (SO-LUAT §17.2; Sunwin 11 × (n − 1)) — việc của làn So luật A, dây không thấy.

## 15. Thời gian

| Mốc | Đời B | Server (`PhomClock.cs`) |
|---|---|---|
| Lượt | 20 s cứng, chạy lúc nhận `851` (PC:1082) | `Turn` 21 s (:14-20) |
| Lượt đầu ván | 20 s, chạy **lúc nhận `850`** (PC:584-586), không chờ hoạt cảnh chia | `FirstTurn` 2,5 + 21 = 23,5 s (:26-29) |
| Vào lại | `rmT` / `tft` (PC:277) | `rmT` ≤ 20.000 (`BarLeft`, :50) |
| Tự báo ù sau chia | 2 s (PC:541-545) | — |
| Ván chơi hết, ù khan, Ù gửi | kết quả ngay, 5 s cứng rồi về chờ (PC:1250-1251, :1301-1303) | `ResultPhase` 6,5 s (:44); ván ù: `WinResultPhase` 7,8 s (:47) |
| Ván ù có phỏm | bày phỏm, kết quả sau 2 s, về chờ sau **7 s** (PC:1203, :1246-1249, :1301) | `WinResultPhase` 7,8 s |
| Trang chưa có ván lúc `855` | kết quả sau 3 s, về chờ sau **8 s** (PC:1203-1204, :1208) | như trên |

- Server luôn đi sau client ở trang đã có ván: lượt 21 s ≥ 20 s; lượt đầu 23,5 s (client hết thanh sớm 3,5 s, không sao); pha kết quả 6,5 s ≥ 5 s
  và 7,8 s ≥ 7 s. Ù khan, Ù gửi dùng `WinResultPhase` như mọi ván ù (H2).
- Trang chưa có ván lúc `855` (8 s > 7,8 s): chỉ là trang chưa từng nhận ảnh chụp ván. Host gửi ảnh chụp ngồi xem cho mọi ghế không được
  chia ngay sau khi kể chia bài (§4) ⇒ thực tế không gặp [SUY]. Lệch 0,2 s chỉ hỏng khi chủ bàn bắt đầu ván mới trong đúng 0,2 s đó.
- Về chờ sớm hơn server (5 s / 7 s so với 6,5 s / 7,8 s): ghế thường tự sẵn sàng ⇒ server giữ dấu, trả lời ngay (`TableActor.Round.cs:242-253`);
  chủ bàn bấm bắt đầu trong khoảng đó ⇒ "bận" (`:212-216`), như Sunwin.

## 16. Hành vi sẵn của client — ghi lại, không sửa

1. Không `try … catch` quanh bộ xử lý khung: một ô thiếu làm khung bỏ dở mà không báo gì.
2. `pi` đọc hai kiểu khác nhau trong cùng một hàm (PC:194 `if (pi)`, :216 `0 != pi`) — §4.
3. Hết ván gửi `{cmd:5}` tới ba lần khi bật tự sẵn sàng (GBC:166-172, PC:658 → :126-138, PC:1310-1312). Hitclub còn gửi thêm một lần lúc
   vào bàn chờ (§18). Server trả lời mỗi lần, không đổi trạng thái (`TableActor.Round.cs:226-253`).
4. Ba ván liền không bấm nút nào (khi đã ngồi) ⇒ tự rời bàn (PC:636-639, :660).
5. Chế độ ẩn danh (`GameConfigManager.isAnDanh`, PC:80-83): lá đánh, lá bốc, phỏm của ghế khác úp mặt, không vẽ đồng hồ (vd. PC:866-868,
   :1085, :584). Giữ mặc định client, như Mậu Binh L-M2.
6. Nút XẾP không làm gì tới khi có `sAC` đầu tiên (PC:510-514, :519); bài đã vẽ theo thứ tự `cs`.
7. Kết quả hiện 5 s cứng (PC:1301), không đọc `tfeg`.

## 17. So với Sunwin

| Mục | Sunwin (`../../HOP-DONG-PHOM.md`) | Đời B | Kết luận |
|---|---|---|---|
| Mã hoá | MessagePack, JSON | JSON | Khác (khung chung) |
| Giá ăn | 1, chốt 4 | 1 / 2 / 2, chốt 4 theo người ăn (F1) | **Khác luật**: bản 2008 |
| Ù tròn / ù khan | 5 / 5 | 10 / 5 | **Khác luật** |
| Ù gửi, hạ còn một lá | từ chối làm trống tay; không ù | ù, server tự kết (F2) | **Khác luật** |
| Đền | ăn 3 lá của một ghế | ghế ăn chốt cuối, ù trong lượt hạ (F3) | **Khác luật** |
| `851.fP.pS` | không | 4 | Đời B thêm ô |
| `853.fP.m`, `fP.lm` | không | số dư ghế ăn; −`mX` | Đời B thêm ô |
| `202` `tft` | không | 20.000 | Đời B thêm ô |
| `202` `sAMC` | ở dòng | cấp ngoài | Khác chỗ |
| `202` `pS` 7 dòng mình | 7 | 5 | Khác giá trị |
| `202` không phải ảnh chụp ván | không `pi` | mọi dòng `pi:false` | Khác |
| `855.ps[].mes` | có khi ghế đã hạ | không | Khác |
| `855.fP` khi Ù gửi | — | `{uid, pS:6, lCs:[]}` | Mới |
| `fT` | 0, 2–12 | 0, 2–12 (thêm nghĩa Ù gửi = 10 / 7) | Giống tập giá trị |
| Lỗi `1` | `{mgs}` | `{mgs}`, không `c` | Giống |
| Báo ù | nút | tự gửi; `sMs` ≥ 9 ⇔ ù được | Khác hành vi client |
| `850` khi đang chơi | tự nối lại | chia lại | Khác hành vi client |

## 18. Hitclub khác gì

- `PhomMessageHandler`, `PhomRank`, `PhomCardPack`, `PhomScene`: giống hệt sau chuẩn hoá `T###` [ĐO]. Hai prefab, hai ảnh luật trùng từng byte
  [ĐO]. `GameDefine`, `GameBaseController`, `PlayerView`, `MoneyUI`, `MainGameViewModel` cùng dòng ở các chỗ dẫn.
- `PhomController` (`T647`) là bản dịch ngược khác. Các chỗ chạm dây cùng hình: `pi` (:220), `sAMC` cấp ngoài (:277), `tft` (:278), tự báo ù
  (:287-289, :864, :970), `fP.m` / `fP.lm` (:926, :984), `fP.pS` 4 (:1076, :1081), phỏm vẽ đôi (:1028), `855` (:1200-1261), 5 s cứng (:1309).
  Khác:
  1. `onJoinRoomPlaying` gọi `super.onJoinRoomPlaying` trước (:190) ⇒ khi bật tự sẵn sàng, vào bàn chờ gửi `{cmd:5}` hai lần; vô hại (§16 mục 3).
  2. Đếm người chơi đòi `1 == pi` (:200): `true == 1` đúng ⇒ không khác với `pi:true`.
  3. `852` của mình: có gợi ý hạ thì không bật nút GỬI theo `sAMC` (:882-891).
  4. ĐÁNH bị chặn ngay trên client khi nút HẠ đang bật: "Phải hạ phỏm trước khi đánh bài!" (:1333, :1345-1347). GỬI cũng vậy: "Bạn phải Hạ
     Phỏm trước khi Gửi Bài" (:1376, :1379-1381).
  5. HẠ đòi ít nhất 3 lá chọn, không thì "Hạ phỏm không hợp lệ!" (:1361-1367) ⇒ Hitclub không bao giờ gửi `854` rỗng. Server vẫn nhận cả hai.

⇒ Một bảng dây đời B cho cả hai cổng.

## 19. Việc phải làm

**Phụ thuộc** (trước Giai đoạn 2):
- Bản `RisingEats` của làn So luật A (SO-LUAT §17.2: bước 1 bản ghi vàng `83c51e03` trên `portal/rules-a-2`, bước 2 luật, bước 3 host); mã 2008
  (lead chung xác nhận 14/12). Yêu cầu dây cho bản mới [ĐỊNH NGHĨA; đã gửi thẳng làn So luật A 14/12]:
  1. Giá mỗi lần ăn (F1) có trong sự kiện ăn, để host dựng `mX` = giá × cược (như `PriceInStakes` hôm nay).
  2. Ù gửi / hạ còn một lá: sự kiện hạ hoặc gửi đi trước, rồi sự kiện kết ván với kiểu kết thúc riêng; người ù, người đền (F3) trong kết cục.
  3. Gợi ý `toLay` (`sMs`) có từ 9 lá **khi và chỉ khi** ghế báo ù được lúc ấy (§11.1).
  4. `ResultPlace` theo bảng §10: Ù gửi = `Win` (10) hoặc `CoveredWin` (7); ghế đền `CoversTable` (12); ghế khác của ván ù `None` (0).
  5. (lead thêm, L-P4) Giá F1 do **luật thuần** tính và mang trong sự kiện ăn; host không tự đếm lần ăn.
  6. (lead thêm, L-P4) Kết cục Ù gửi nói rõ ghế ù kết bằng nước hạ (F2) hay nước gửi; ghế đền (F3) là ghế ăn cây chốt cuối của ván, không
     phải ghế bị ù. Bảng `fT` và tiền đọc cùng một nguồn.
- Khung chung (làn Bàn game bài): `gS` 3 → 4, `re` 1 → `true`, `As`, `pi` tường minh, `Mu` 4.
- Tình trạng 15/12: luật và host của bản 2008 **đã trên main**. Bước 2 (luật thuần) là `2791dc8e`, bước 3 (host) là `9e4a2cde`; người lập
  đọc lại trên main.
  - Luật: giá F1 ở `CardEaten.Eat.PriceInStakes`. Ù gửi / hạ còn một lá: sự kiện `MeldsLaid` hoặc `CardsSent` rồi `RoundFinished`, kiểu
    kết `RoundEnding.LaidWin` (4) / `SentWin` (5) (`Round.cs:162-172`), `WinningMelds` rỗng. `sMs` = `toLay` của `Round.ViewOf`
    (`:620-627`).
  - Host: `PhomVariants` là chỗ duy nhất chọn luật theo gid (8 → `FlatEats`, 2008 → `RisingEats`, gid lạ ⇒ ném lỗi); `PhomGame` /
    `PhomBotGame` hỏi ở đó; 2008 vào mọi host, **ĐÓNG** (V579). `855` gọi tên `LaidWin` / `SentWin` và dựng chúng dạng báo ù
    (`PhomFrameTypes.cs:261-275`) ⇒ Ù gửi tự ra `fP:{uid, pS:6, lCs:[]}`; D5 chỉ còn bỏ `ps[].mes`. Pha kết quả: `PhomRound.cs:281-286`.
    Máy đánh hộ: §11.2.
  - Host chỉ phát dây Sunwin, client Sunwin không bao giờ nghe 2008; dây đời B vẫn là việc của làn này.

**Host:**
- H1. Bàn gid client 8 dùng bản 2008 (`RisingEats`): `PhomGame` / `PhomRound` như nay, với luật bản mới. Phần host đã trên main (bước 3,
  `9e4a2cde`); còn bảng gid đời B 8 ↔ 2008 (D6).
- H2. Mọi ván ù (kể cả ù khan, Ù gửi) dùng `WinResultPhase` 7,8 s; ván chơi hết `ResultPhase` 6,5 s (§15). Đã trên main (bước 3).
- H3. (lead, L-P3) Server tự kết Ù gửi / hạ còn một lá: đồng hồ lượt của ghế đó bị huỷ; sau `855` không còn `851` / `852` nào, không có nước
  máy đánh hộ. Giữ cả khi nước gửi ù là của máy đánh hộ (§11.2).

**Dây** (đời B; cách gắn theo khung bàn chung):
- D1. Dây Phỏm chọn một lần trong `SocketDialects`: Sunwin (`PhomFrames` như nay) và đời B. Các kiểu khung (`PhomFrameTypes.cs`) dựng qua dây;
  `ToWire()` của seam đông cứng giữ chữ ký. Bài dây Sunwin giữ nguyên byte.
- D2. `851`: `fP.pS: 4` ở mọi khung (§6).
- D3. `853`: `fP.m` = `m` của dòng ghế ăn, lấy từ đúng nguồn mà dòng ghế dùng ở `202` / `855` lúc đó, không đọc sổ giữa ván (lead, L-P1);
  `fP.lm` = −`mX` (§8).
- D4. `202` ảnh chụp ván: `tft: 20000`; `sAMC` của dòng mình chuyển lên cấp ngoài; `pS` 7 của dòng mình gửi 5. Mọi `202` khác của bàn Phỏm: mọi
  dòng `pi:false` (§4).
- D5. `855`: không `ps[].mes`; Ù gửi / hạ còn một lá: `fP:{uid, pS:6, lCs:[]}` (§10).
- D6. Bảng gid đời B 8 ↔ 2008; lệnh `852`–`858` đăng ký theo bàn → game.
- D7. Giữ như Sunwin, ghi để không ai "sửa": không `mes` ở `852` / `853`; không `cmc`; không `cs` cấp ngoài ở `851`; lỗi `{cmd:1, mgs}` không `c`.

**Client**: không có vá bắt buộc (nút không treo, §11). Ảnh 2 sai ù tròn / ù khan: lead hỏi chủ (SO-LUAT A15), ngoài hợp đồng này.

**Thiết lập bàn:**
- P1. Bàn Phỏm đời B theo Sunwin: mức cược và ngưỡng vào bàn như bản Sunwin gid 8, chỉ bàn 4 ghế, phế 2% phần cuối ván. Phế 2%: lead đã chốt
  14/12 (SO-LUAT §17). Mức cược: **lead chốt 14/12 (ảnh không ghi)**: theo Sunwin gid 8 (L-P6).

**Câu hỏi cho lead cổng** (đã trả lời, khối sau):
- L-P1. `851.fP.pS: 4` và `853.fP.m` (số dư không đổi) / `fP.lm` = −`mX` (§6, §8)?
- L-P2. `202` của Phỏm (§4): `tft: 20000`; `sAMC` lên cấp ngoài; `pS` 7 → 5 ở dòng mình; mọi `202` không phải ảnh chụp ván thì mọi dòng `pi:false`
  (như Poker L3)? e2e đo vào lại sau khi gửi (nút ĐÁNH), vào giữa pha kết quả, và ghế ngồi không được chia lúc chia bài.
- L-P3. `855` (§10): bỏ `ps[].mes`; Ù gửi / hạ còn một lá là `854` / `856` rồi `855` `fP:{uid, pS:6, lCs:[]}`; bảng `fT` (Ù gửi 10, có đền 7; ù tròn
  đền 8; ghế đền 12; ghế khác 0)?
- L-P4. Yêu cầu dây 1–4 (khối "Phụ thuộc") làn này đã gửi thẳng làn So luật A 14/12; làn đó viết `RisingEats` và gửi hợp đồng tiền
  8 ↔ 2008 sau bước 2. Lead có thêm gì không?
- L-P5. Câu `LayFirst`: giữ câu Sunwin "Phải hạ trước khi đánh bài!" (đơn giản: một bộ câu cho mọi dây) hay dùng đúng câu client đời B "Phải hạ phỏm
  trước khi đánh bài!" (trùng câu Hitclub tự hiện)? Đề xuất: giữ câu Sunwin.
- L-P6. P1 theo Sunwin (ảnh không ghi)?

**Câu trả lời của lead cổng (14/12)**:
- L-P1: duyệt `851.fP.pS: 4` ở mọi khung, `853.fP.m` = `m` của dòng ghế ăn, `fP.lm` = −`mX`. Điều kiện: `fP.m` lấy từ đúng nguồn mà dòng ghế
  dùng ở `202` / `855` lúc đó, không đọc sổ giữa ván; bài dây so hai số này trong cùng một ván.
- L-P2: duyệt bốn ô của `202` và ba ca e2e (vào lại sau khi gửi, vào giữa pha kết quả, ghế ngồi mà không được chia).
- L-P3: duyệt bỏ `ps[].mes`, dạng Ù gửi, bảng `fT` (không bao giờ 13). Thêm chốt cho đường "server tự kết": đồng hồ lượt của ghế đó huỷ, sau
  `855` không còn `851` / `852`, không nước máy đánh hộ (H3).
- L-P4: bốn yêu cầu dây đủ; lead thêm (5) và (6) ở khối "Phụ thuộc", làn này chuyển làn So luật A 14/12.
- L-P5: giữ câu Sunwin "Phải hạ trước khi đánh bài!": một bộ câu cho mọi dây; chỉ là chữ của lời từ chối, không phải luật.
- L-P6: P1 theo Sunwin gid 8, "lead chốt 14/12, ảnh không ghi".

**Chốt kiểm khi nối** (ngoài mục 7 của phiếu chung):
- Một ván đầu–cuối trên PostgreSQL thật qua dây đời B, mỗi kiểu kết: chơi hết; ù thường có phỏm; ù tròn; ù khan; Ù gửi; hạ còn một lá; ù có
  đền (F3) và ù tròn đền. Trong ván có ăn lần 1, lần 2, lần 3 không chốt, chốt (`853.fP.mX` đúng bảng F1). Sổ cân; tiền từng ghế đúng bản 2008.
- `851.fP.pS` 4: bài dây; đột biến bỏ ⇒ đỏ.
- `853.fP.m`, `fP.lm`: bài dây so `fP.m` với `m` của dòng ghế ăn ở `202` / `855` trong cùng một ván (L-P1); đột biến bỏ `m` ⇒ đỏ; `m` khác
  `m` của dòng ghế ⇒ đỏ.
- `202`: `tft`, `sAMC` cấp ngoài, `pS` 7 → 5, `pi:false` ở `202` không phải ảnh chụp ván: bài dây từng ô; đột biến bỏ từng ô ⇒ đỏ.
- `855`: không `ps[].mes` (đột biến thêm ⇒ đỏ); Ù gửi `lCs:[]` (đột biến gửi phỏm ⇒ đỏ); không bao giờ `fT` 13.
- Server tự kết (H3, L-P3): Ù gửi và hạ còn một lá ⇒ dãy khung kết thúc đúng ở `855`, không `851` / `852`, không nước máy đánh hộ. Đột biến
  không huỷ đồng hồ lượt ⇒ đỏ.
- Lượt máy ở lượt hạ qua dây đời B (§11.2), hai ca: tay ù được ⇒ không `854`, `855` ù thường có `lCs`; máy gửi xuống một lá ⇒ `856` rồi `855`
  `lCs:[]`, dãy kết ở `855`.
- Tính chất `sMs` (§11.1): ván ngẫu nhiên bản 2008, ở mọi khung mang `sMs` — `sMs` ≥ 9 lá ⇔ `858` của ghế đó được nhận ngay lúc ấy. Đột biến:
  gợi ý cách hạ tốt nhất ≥ 9 lá khi không ù được ⇒ đỏ.
- Không lộ: §13, có đột biến.
- Sunwin: `PhomFramesTests`, bài dây Phỏm Sunwin, cả hai mã hoá, giữ nguyên byte.
- e2e client thật hai cổng (Hitclub qua giao diện; Go88 qua dây tới khi có bản build mới, phiếu chung mục 7.5): lá đánh về đúng chiếu, đồng hồ lượt
  chạy (`pS` 4); ăn hiện +`mX` / −`mX`, số dưới tên không đổi tới `855`; ù có phỏm: phỏm mọi ghế hiện **một lần**; Ù gửi: nhãn Ù (hoặc Ù Đền), ghế
  đền "Vỡ nợ"; vào lại giữa lượt, sau khi gửi, và ngồi xem: không `TypeError`, thanh đồng hồ đúng, nút đúng; đối soát sổ cái sạch.

**Đã làm** (16/12, chat #4 đợt 3, nhánh `game/phom2008` từ main `d8280613`; công tắc 2008 vẫn **ĐÓNG**, V579):
- D1–D7, H1–H3: `e6672665`, lấy nguyên việc đã gác `8b79d220` (`archive/portal/phom-genb`). Việc đó dừng vì chạm `TableActor`, dùng chung
  với Sunwin; từ 16/12 Sunwin là repo riêng. Dây đời B ở `PhomFrames.cs` (các bản nhận `TableWireKind`). `PhomGame(gameId, wire)` đăng ký
  theo dây của host (`CardTableModules.cs`, `PhomModule`). Bảng gid 8 ↔ 2008 ở `SocketDialects.cs`.
- Số `853.fP.m` (L-P1, đường C của lead): bàn đưa ván số dư hiển thị của mỗi ghế được chia **một lần, trước `Begin`** (`IShownBalancesRound`,
  `Tables/Abstractions/ShownBalancesRound.cs`; `TableActor.ShownBalances` = `m` của dòng ghế, gồm phần ván giữ). Chỉ để hiển thị, không
  đọc sổ, không ghi sổ. Ván đời B không có số đó thì từ chối kể nước ăn (`PhomGenerationBTests`).
- Bot đọc ván đang chạy trên dây đời B (`gS` 4, `re` true): `f89c214d`, `PhomBotPlayer.Snapshot`.
- Bài PostgreSQL thật qua host Hitclub đời B (`GenerationBTablesOnPostgresTests.Phom.cs`; lần chia theo kế hoạch: `PlannedPhomDeals`):
  1. Ván vào bằng chơi nhanh gid 8: ăn 1, 2, 2 cược; vào lại giữa hai lần ăn; ù thường có phỏm (`sMs` ≥ 9 ⇒ `858`); sổ cân.
  2. Ăn chốt 4 cược; vào lại; một người ngồi xem giữa ván; Ù gửi (`fP:{uid, pS:6, lCs:[]}`, `fT` 0 / 12 / 7); ghế ăn chốt cuối đền;
     H3: sau `856` chỉ có `855`, kể cả qua 25 s đồng hồ. Ngồi xem: `202` của ván (`pi` true ở dòng được chia), rồi `202` thường lúc hết
     pha kết quả, mọi dòng `pi:false`.
- e2e qua dây: `e2e/genb-phom-wire.mjs` (pha `cardswire`, `E2E_CARD_GID=8`, ba ghế, tối đa 3 ván tới khi có lần ăn). 16/12, client ứng
  viên: Go88 `b29a73f3` 17/17 PASS, Hitclub `d92db989` 17/17 PASS; đối soát của worker sạch; công tắc 2008 đóng lại như lúc vào.
- Chốt kiểm khi nối **chưa** có ván đời B trên PostgreSQL thật cho từng kiểu kết: ù tròn, ù khan, ù đền (F3), ù tròn đền. Hai kiểu
  "chơi hết" và "ù", cùng hạ / gửi còn một lá, đã chạy qua `TableActor` thật trên dây đời B (`PhomTableRunTests`, kho giả, tiền so
  với luật). Tiền của từng kiểu kết do luật 2008 kiểm (`RisingEatsTests`). e2e qua giao diện (Hitclub; Go88 chờ bản build mới) chưa làm.
