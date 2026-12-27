# Hợp đồng dây — Slot lớn đời B (Go88, Hitclub): Thần Tài (204), Tây Du Ký (218), Bóng Đá (205), Mèo Tài Lộc (224), slot Ktek

Ngày: 2026-12-15, sửa 2026-12-27 (mục 6) · Trạng thái: HIỆN HÀNH — những gì client đời B trao đổi với server ở các slot lớn của sảnh.
- Thần Tài: đọc đủ, mã chuẩn 2204.
- Mèo Tài Lộc: đọc đủ, mã chuẩn 605 (mục 6).
- Tây Du Ký, Bóng Đá: mới khảo sát dây.
- Slot Ktek: chỉ điểm vào và socket.

Mục lục:
- 1 Phạm vi, nguồn, ký hiệu
- 2 Chung cho slot lớn đời B
- 3 Thần Tài (204 → 2204)
- 4 Tây Du Ký (218)
- 5 Bóng Đá (205)
- 6 Mèo Tài Lộc (224)
- 7 Slot Ktek: điểm vào
- 8 Hitclub khác gì
- 9 Câu hỏi mở
- Phụ lục A: lệnh cho khẳng định "không có"

Plan nối Thần Tài 2204 vào host: [`THIET-KE-SLOT-LON.md`](THIET-KE-SLOT-LON.md), cùng thư mục.

## 1. Phạm vi, nguồn, ký hiệu

**Nguồn** (HEAD lúc đọc):
- Go88 `C:\Hitclubgo88\Client\go88-m1`, nhánh `portal/go88-m1`, HEAD `fd806d6ac`. Đường dẫn tính từ `assets/scripts/`, trừ khi ghi khác.
  - Các tệp slot dẫn dưới đây không đổi so với bản gốc `e50fabe2a`.
  - Hai chỗ vá của cổng chạm vùng này: JN:85-91 (mục 3.8), và tệp sảnh đổi tên thành `_frompack/configLobby.json` (bản gốc
    `configLobby_3b7c5b6e.json`).
- Hitclub `C:\Hitclubgo88\Client\hitclub`, nhánh `portal/hitclub-m1`, HEAD `3af144a63`: mục 8.
- Backend main `e08860bc`, đường dẫn tính từ `backend/src/`. Các tệp dẫn đọc ở `7a0793e0`; `git diff 7a0793e0 e08860bc` không chạm tệp nào
  trong số đó.
- Máy 2204: nhánh `portal/thantai-2204` của làn So luật A, HEAD `e007a507`.

Tài liệu cùng họ, tệp này không lặp lại:
- **HDSL** — hợp đồng slot lớn Sunwin, `../../HOP-DONG-SLOT-LON.md`.
- **HDMS** — khung chung slot đời B: phong bì, mã lỗi, cmd 10000, `317`, REST. Ở [`HOP-DONG-MINI-SLOT.md`](HOP-DONG-MINI-SLOT.md).
- **HDDN** — đăng nhập và cấu hình: [`HOP-DONG-DANG-NHAP.md`](HOP-DONG-DANG-NHAP.md).

Tệp này chỉ ghi chỗ slot lớn khác.

Ký hiệu:
- **[ĐỌC]** — người lập mở đúng dòng đó ngày 2026-12-15. Mục 3 toàn bộ là [ĐỌC], trừ chỗ có nhãn khác.
- **[ĐO]** — đo trên tệp: đọc scene/prefab bằng `json`, cắt atlas bằng PIL, `diff` sau khi chuẩn hoá `T###`.
- **[AGENT]** — một lượt trinh sát chỉ-đọc cùng ngày mở dòng đó. Mục 4–7 dùng nhãn này; dòng nào người lập đã tự mở lại thì ghi [ĐỌC].
- **[SUY]** — suy luận, chưa kiểm.

Viết tắt — client Go88, dưới `assets/scripts/`:

| Viết tắt | Tệp | Viết tắt | Tệp |
|---|---|---|---|
| TTC | `T750/ThanTaiController.ts` | SRH | `T075/SlotRequestHandle.ts` |
| X2C | `T750/X2Controller.ts` | SM | `T075/SlotMessage.ts` |
| MGC | `T750/MinigameController.ts` | LBC | `T075/LinesBgController.ts` |
| LSCT | `T750/LSCView_ThanTai.ts` | RC | `T075/RollerController.ts` |
| LSHT | `T750/LSHView_ThanTai.ts` | SLC | `T075/SlotLSCView.ts` |
| PST | `T749/PopUpSettingThanTai.ts` | SLH | `T074/SlotLSHView.ts` |
| CC | `T073/ColumnController.ts` | TCLH | `T074/TableCellLSH.ts` |
| DLC | `T073/DrawLineController.ts` | TCLS | `T073/TableCellLSC_Slot.ts` |
| MGN | `T589/MiniGameNode.ts` | MCH | `T642/MessageCardGameHandler.ts` |
| LGLH | `T589/LobbyGameLaunchHandler.ts` | MGD | `T606/MiniGameData.ts` |
| JN | `T588/JackpotsNode.ts` | JI | `T588/JackpotItem.ts` |
| BS | `T070/BaseScene.ts` | GBC | `_bundle/GameBundleConfig.ts` |
| SU | `T639/StringUtil.ts` | AVG | `T682/AVGController.ts` (Tây Du Ký) |
| SFC | `T679/SFController.ts` (Bóng Đá) | SCC | `T676/SlotCandyController.ts` (Mèo Tài Lộc) |
| CL | `assets/_frompack/configLobby.json` | TTF | `assets/subgames/thantai/ThanTai/ThanTai.fire` |

Mã của ta, dưới `backend/src/`:

| Viết tắt | Tệp |
|---|---|
| SC | `Platform.GameHost/Games/Slots/SlotCommands.cs` |
| SW | `Platform.GameHost/Games/Slots/SlotWires.cs` |
| SB | `Platform.GameHost/Games/Slots/SlotBoard.cs` |
| SD | `Platform.GameHost/Realtime/Dialects/SocketDialects.cs` |
| BSF | `Platform.Protocol/Slots/BigSlotFrames.cs` |
| SSS | `Platform.Infrastructure/Games/Slots/SlotSpinStore.cs` |
| SJH · SJB | `Platform.Api/Dialects/SimmsJson/SimmsJsonRest.History.cs` · `SimmsJsonRest.Boards.cs` |

## 2. Chung cho slot lớn đời B

**Socket**
- Socket mini, zone `"MiniGame"`, plugin `"slotMachinePlugin"`. Cùng lớp gửi với Mini Poker / Kim Cương (HDMS §1; SRH:14-26).
- Chỉ JSON văn bản (HDMS §8 dòng 1).
- `WSMiniGamesHandle.sendData` **bỏ im lặng** khung gửi khi socket chưa mở hoặc chưa đăng nhập (`T642/WSMiniGamesHandle.ts:101-111`) [AGENT].

**Khung lên**: `JSON.stringify([6,"MiniGame","slotMachinePlugin",{cmd,gid,…}])`. `[0]` là số 6; mọi ô thân là số (SRH:20-103).

**Khung xuống**: `[5,{cmd,…}]` → `MGN.onReceiveMessageMiniGame` → `cc.director.emit(WS_RECIEVE_MINIGAME_MESSAGE, cmd, frame, body)`
(MGN:894-911).
- MiniGameNode là nút gốc giữ qua mọi cảnh (MGN:385).
- Phát khung chỉ khi `isActiveMiniGame` bật (MGN:895). Ô này là `@property`, mặc định `true` (MGN:338-339), và không chỗ nào trong mã gán lại
  (Phụ lục A).
- Mini Poker / Kim Cương đang chạy thật trên cổng qua đúng nhánh này ⇒ nhánh có bật.

**Cảnh**
- Slot lớn là **cảnh riêng**, mở từ ô sảnh có `sceneName` (LGLH:100-101).
- LGLH chặn trong các trường hợp sau (LGLH:107-160):
  - `isDenyGame`, `comingSoon`, chưa có token;
  - `isMaintenance`: id của ô nằm trong `listMaintenance` của cấu hình;
  - ô kiểu `"Mini"` mà socket mini chưa mở;
  - ô kiểu `"None"`/`"Ktek"` chỉ kiểm mạng.
- Server hôm nay **không gửi** `listMaintenance` (Phụ lục A). Game đóng được báo bằng lời từ chối lượt quay (mục 2 cuối).

**Lệnh dùng chung**: số ở SM:1-14 — 1300, 1301, 1304, 1303, 1305, 1308, 1302, 1307, 310, 1306, 1309, 1310.

**Rời cảnh khi socket rớt**: socket mini đóng sau khi đã đăng nhập ⇒ BS:960-964 phát `WS_CLOSE` (MGN:1134-1139) ⇒ cảnh slot về sảnh (Thần Tài
TTC:1022-1026; Mèo Tài Lộc SCC:1093-1097 [AGENT]).

**Số dư**: như HDMS §6 — client không hỏi số dư, server đẩy `317` trên socket card sau mỗi thay đổi đã COMMIT. Slot lớn có thêm vài điểm,
ở mục 3.11.

**Phía ta hôm nay** (main `e08860bc`):
- Bảng dây đời B chỉ có Mini Poker 199 và Kim Cương AnyTwo 202→2202 (SD:90-94).
- 1300 hay 1302 mang gid 204 / 205 / 218 / 224 tra `SimmsJsonSlots.Of(gid)` ra null ⇒ **không trả lời**: SC:98-102 cho 1302, SC:284-287 cho
  1300.
- Ô sảnh `vgs_204`, `vgs_218` (kiểu `"Mini"`) và `vgmn_224` (kiểu `"None"`) đang hiện.
  - Bản sảnh server gửi trùng từng ô với CL [ĐO: so JSON đã chuẩn hoá], ở `Platform.Api/Dialects/SimmsJson/Lobby/go88.configLobby.json`.
  - Người chơi mở Thần Tài hay Tây Du Ký: 1300 không được trả lời, và 1302 làm **máy quay mãi** (client không có đồng hồ cho lượt quay:
    TTC:477-528).
  - Lỗi này có từ trước; plan đóng nó ở bước 1.
- **Sau bước 1** (nhánh `portal/slot-lon-2204`, THIET-KE bước 1):
  - 204 được trả lời trên máy 2204, mọi khung mang 204;
  - 1302 / 1307 của 205, 218, 224 được trả `{cmd, gid, mgs:"Game đang tạm dừng để bảo trì. Vui lòng quay lại sau."}`: client của cả ba đọc
    đúng hình từ chối đó (SFC:347-354, AVG:386-392 [ĐỌC], SCC:568-576 [ĐỌC]) ⇒ máy dừng kèm thông báo, không quay mãi
    (`SlotWireTable.IsUnwired`);
  - 1300 của 205 / 218 / 224 vẫn không được trả lời: chưa có dây (mục 4–6).
- **Sau bước 2–4** (cùng nhánh, gói hai):
  - lượt nổ trả **1310 rồi 1302** trong một lần gửi (`IBigSlotWire.SpunFrames`, mục 3.3);
  - 1309 được trả `{cmd:1309, gid:204}` ở **mọi nhánh** của lệnh dừng X2, sau lần thử thu (`IBigSlotWire.Stopped`, mục 3.7 và 9 câu 3);
  - REST `vgs_204` và `204` có dữ liệu (mục 3.12).
- Khi đã có dây, game đóng công tắc vẫn được trả lời đủ:
  - 1300 trả hũ; lượt quay bị từ chối với lời "Game đang tạm dừng để bảo trì. Vui lòng quay lại sau." (SC:20, 249, 275-278);
  - chơi thử cũng bị từ chối như vậy (SC:401).

## 3. Thần Tài (204 → 2204)

Mã chuẩn **2204** = bản `WildPops`:
- luật ở `../SO-LUAT-NHOM-A.md` §22;
- máy ở `Games.Slots/ThanTai/WildPops/ThanTaiWildPopsMachine.cs`, của làn So luật A (nhánh `portal/thantai-2204`).

Client gọi **204**: `GAME.THAN_TAI = 204` (MCH:95), `GAMEID.THAN_TAI = "vgs_204"` (MCH:160). Như Kim Cương (HDMS §1), dây ánh xạ hai chiều:
vào 204 → 2204, ra 2204 → 204.

### 3.1 Vào game

| Bước | Dây / hành vi | Nguồn |
|---|---|---|
| Ô sảnh | `{id:"vgs_204", sceneName:"ThanTai", type:"Mini", cayHu:true, comingSoon:false, checkDownload:true, jackPotType:"Mini", jackPotDefault:["5,000,000","100,000,000","3,000,000,000"]}` | CL:444-469 |
| Bundle | `"ThanTai": "thantai"`, phụ thuộc `game_chung`. Mã của cảnh nằm ở mã chính, bundle không có tệp mã | GBC:84, 206; `../SO-LUAT-NHOM-A.md` §22 [ĐO] |
| Mở cảnh | `GamePlayManager.gameID = 204` (TTC:157). `start()` gửi 1300 (TTC:286); mỗi lần trang lấy lại tiêu điểm cũng gửi 1300 (TTC:345) | |
| Lọc khung | `t.gid == GAME.THAN_TAI \|\| cmd == 310` (TTC:387). So **lỏng** `==` ⇒ `gid` là số 204 (chuỗi `"204"` cũng qua). Khung mang 2204 bị bỏ im lặng | |
| Rời game | Gửi 1301 rồi về sảnh (TTC:793-812). Đang ở vòng thưởng thì không cho rời: "Đang trong game Lì Xì Hái Lộc" (TTC:794-795) | |

### 3.2 Lệnh client gửi

| cmd | Thân (đúng từng ký tự) | Gửi khi nào | Nguồn |
|---|---|---|---|
| 1300 | `{cmd:1300, gid:204}` | Mở cảnh, lấy lại tiêu điểm, vòng nối lại (mục 3.10) | SRH:20-26; TTC:286, 345, 372 |
| 1301 | `{cmd:1301, gid:204}` | Rời game; bước đầu vòng nối lại | SRH:27-33; TTC:377, 800 |
| 1302 | `{cmd:1302, aid:1, b, gid:204, ls:[0,1,…,n−1]}` | Bấm quay, tự quay, lượt miễn phí | SRH:34-46; TTC:525 |
| 1302 gửi lại | như trên, với `currentBet` và `currentLine` | Trả lời 1300 tới khi máy còn quay (mục 3.10) | TTC:409 |
| 1307 | `{cmd:1307, aid:1, b:10000, gid:204, ls:[0..24]}` | Bấm quay khi đang chơi thử | SRH:67-79; TTC:516-520 |
| 1306 | `{cmd:1306, aid:1, gid:204}` | Chọn một bao lì xì X2 | SRH:80-87; X2C:177-186 |
| 1309 | `{cmd:1309, aid:1, gid:204}` | Xem dưới bảng | SRH:96-103 |

1309 được gửi khi:
- bấm "Dừng", kể cả khi vừa mở màn X2 mà chưa chọn lần nào: nút "Dừng" hiện ngay từ đầu (X2C:73, 127-137);
- 2 s sau một lần thua (X2C:104-106);
- ngay sau lần chọn thứ 3 (X2C:122-125);
- khi 1302 bị từ chối kèm `c === 1309` (TTC:419-421).

Ghi chú:
- **`ls` luôn là tiền tố** `0..n−1`, với `n` là số dòng từ 1 tới 25 (SRH:35-37).
  - Nút dòng tăng 1→25 rồi về 1 (TTC:542-547).
  - Nút này bị khoá khi đang quay, chơi thử, còn lượt miễn phí, hay tự quay (TTC:530-556).
  - Số dòng và mức cược được nhớ ở `localStorage` (TTC:551, 579-580, 978-1003). Mặc định 25 dòng, mức 100 (TTC:88-89, 980, 985).
- **`b`** = `jackpotInfor[i].b` (TTC:574), tức `Js[i].b` của 1304.
  - Nút mức chỉ chạy khi `jackpotInfor.length == 3` (TTC:564).
  - Nhãn mức tra theo `betTexts = ["100","1K","10K"]` (TTC:93, 565) ⇒ ba dòng `Js` phải theo thứ tự 100, 1.000, 10.000.
- Client **không gửi** 1303, 1305, 1308, 1311 cho 204 (Phụ lục A).

### 3.3 Khung server gửi mà client xử lý (TTC:385-451)

| cmd | Ô client đọc | Bắt buộc / thiếu thì sao | Nguồn |
|---|---|---|---|
| 1300 | `lss[0].{m, ex2, gs}`; `fss[i].{fs, b, ls}` | Xem ngay dưới bảng. **Không đọc** `ls`, `Js`, `taxes`, `as*` | TTC:389-410 |
| 1304 | `Js[i].{b, J}` | Cần đủ 3 dòng theo thứ tự mức (TTC:611-613; nút mức TTC:564). Không đọc `gid` trên dòng | TTC:411-413, 606-625 |
| 1302 · 1307 lỗi | `mgs`, `c` | Xem ngay dưới bảng | TTC:416-423, 596-601 |
| 1302 · 1307 kết quả | `wls`, `mX`, `sbs`, `sid`, `fss`, `iJ`, `bw`, `hFS`, `hMG`; `MG` và `lsp` kiểm bằng `in` | Xem ngay dưới bảng | TTC:424-436, 648-670 |
| 1306 | `iid`, `crd`, `mgs` | `iid` null hay thiếu ⇒ popup `mgs` nếu có, màn X2 vẫn mở. Có `iid` ⇒ `initDataGameX2`, nhãn thắng = `crd` | TTC:438-440; X2C:85-126 |
| 1309 | — | Đóng màn X2, tắt nút X2, vẽ lại số dư. **Màn X2 chỉ đóng khi nhận khung này** (mục 3.7) | TTC:441-446 |
| 1310 | `J` | `jackpotWonMoney = J`: số in trên màn nổ hũ (TTC:619). Ô này khởi đầu 0 và không được đặt lại giữa các lượt (TTC:135; `resetAllData` TTC:766-784) ⇒ thiếu 1310 thì màn hiện 0 hoặc số của lần nổ trước | TTC:447-448 |
| 310 | — | Lọt qua bộ lọc (TTC:387), nhưng không có `case` nào | TTC:388-449 |

Ô của 1300:
- **`lss`**: chỉ đọc `lss[0]`.
  - `m` → `moneyExchange` và nhãn thắng.
  - `ex2` truthy ⇒ bật nút X2. Có thêm `gs` truthy ⇒ mở lại màn X2 với `m`.
  - Thiếu hay rỗng ⇒ bỏ qua.
- **`Js` không được đọc** ở 1300: nhãn hũ và nút mức chỉ chạy khi đã có 1304 (TTC:564, 606-611).
  - Phía ta chỉ đẩy 1304 khi một hũ **đổi** (`SlotJackpotWatch`), không theo nhịp ⇒ không có gì thì người chơi vừa vào game không đổi được
    mức, tới khi có người quay.
  - ⇒ Trả lời 1300 là **hai khung**: 1300 rồi 1304 với hũ hiện tại, cả cụm hoặc không gì (THIET-KE D3, D4).
- **`fss`**: được đọc dù `lss` có hay không. Client lặp mọi phần tử; phần tử thứ `i` có `fs > 0` ⇒ `freeSpins = fs`, `currentBet = b`,
  `currentLine = ls.length`, nhãn mức = `betTexts[i]` (TTC:391-398).
  - 🔴 Nhãn mức lấy theo **vị trí `i`**, không theo `b`. ⇒ `fss` phải có đủ ba mức theo thứ tự 100, 1.000, 10.000; mức không còn lượt thì
    để `fs: 0`.
  - Server Sunwin chỉ gửi mức còn lượt: `remaining > 0` ở SSS:115, rồi BSF:65-69. Gửi như vậy cho Go88 thì nhãn ghi "100" mà lượt quay đi ở
    mức 10.000.
- Sau đó, nếu máy còn quay và không ở giữa vòng huỷ đăng ký ⇒ gửi lại 1302 (TTC:409).

1302 / 1307 lỗi:
- **Có khoá `mgs`** là lỗi (`"mgs" in t`), kể cả khi giá trị là `null` hay `""`.
- Máy đang quay ⇒ popup `mgs`, rồi dừng máy (TTC:596-601).
- `c === 1309` ⇒ client gửi 1309.
- ⇒ Khung thành công **không được có khoá `mgs`**.

Ô của 1302 / 1307 kết quả (`showResult`, TTC:648-670):
- **`sbs`** bắt buộc: 15 mã, `sbs[hàng × 5 + cuộn]`, hàng 0 = **dưới** (mục 3.4). `RC.setResult` đọc `t.length` (RC:259-270).
- **`wls`** bắt buộc là mảng, rỗng được: `LBC.setResult` đọc `t.length` và `t[e].lid` (LBC:140-145).
  - Chỉ đọc `lid`, phải là **số**: chuỗi `"3"` cộng 1 thành `"31"`.
  - `crd` và `iJ` trên từng dòng không đọc.
- **`mX`** = tổng tiền của lượt (dòng + vòng thưởng + hũ):
  - nhãn thắng (TTC:626-641) và màn thắng lớn (TTC:717);
  - lúc mở vòng thưởng nhãn hiện `mX − MG.m` (MGC:59), lúc vòng thưởng xong hiện `mX` (MGC:223).
- **`fss`** là **số**: lượt miễn phí còn lại sau lượt này, gán thẳng vào `freeSpins` (TTC:649). Khác Sunwin, nơi client tự tính hiệu (HDSL §5).
- **`iJ`** ở **cấp ngoài**, truthy ⇒ màn nổ hũ (TTC:429, 730-745). Sunwin chỉ có `iJ` trong `wls` (BSF:121).
- **`bw`** truthy ⇒ màn thắng lớn, in `mX` (TTC:430, 707-729). Sunwin không có ô này; client Sunwin tự tính `mX ≥ 100 × b` (HDSL §4).
- **`hFS`** truthy ⇒ hoạt cảnh FREE 4 s trước khi hiện số lượt (TTC:431, 684-706).
- **`hMG`** truthy và `MG` khác null ⇒ vòng thưởng (mục 3.6).
- **`lsp.ex2`** truthy và không tự quay ⇒ bật nút X2 khi máy dừng (TTC:677-683). Không đọc `lsp.m` và `lsp.gs`: màn X2 lấy `moneyExchange` =
  `mX` (TTC:757-760).
- **`sid`** được gán vào `sessionID` rồi không dùng (TTC:649; Phụ lục A).

Khi `hasMiniGame`, `hasBigWin` hay `hasJackPot` còn bật, bấm quay **không làm gì** (TTC:500-502). Tự quay chờ các màn đó đóng (TTC:584-595).

### 3.4 Lưới, ký hiệu, dòng

**Lưới**: 5 cuộn × 3 hàng.
- `sbs[i]` vào cuộn `i % 5` (RC:259-270).
- Trong một cuộn, ô con 0 ở **dưới** (CC:93-105: `y` tăng từ `−h/2`) và nhận `sbs[cuộn]`. Sau khi dừng, ba ô con 0..2 hiện ba mã của cuộn
  (CC:166-168).
- ⇒ `sbs[hàng × 5 + cuộn]`, **hàng 0 = dưới**, như Sunwin (HDSL §1).
- Màn chi tiết lịch sử theo cùng thứ tự: ô `p` ở hàng `⌊p/5⌋`; hàng 0 mang id 2, hàng 2 mang id 0 (LSCT:56-64; LSHT:53-61).

**Ký hiệu**: atlas `assets/_atlas/slots_thantai.plist`, khung `thantai_symbol_1_<mã>` (LSCT:54); hình cắt bằng PIL [ĐO].

| Mã | 0 | 1 | 2 | 3 | 4 | 5 | 6 | 7 | 8 | 9 | 10 |
|---|---|---|---|---|---|---|---|---|---|---|---|
| Hình Go88 | Wild (vàng thỏi) | Jackpot (Thần Tài) | chữ "Tài" | Bao lì xì | Đào | A | K | Q | J | Scatter (lân) | Bonus (em bé) |
| Sunwin, cùng mã | Wild | Jackpot | Cóc vàng | Tiền xu | Pháo | A | K | Q | J | Scatter | Bonus |

- Thứ tự mã trùng Sunwin.
- Bảng trả trên ảnh (`slots_thantai_bangthuong`, khung `_2`): "Tài" 20/75/500, lì xì 16/60/375, đào 12/45/275 — đúng giá của mã 2, 3, 4 bên
  Sunwin [ĐO]. `../SO-LUAT-NHOM-A.md` §22 ghi "KHỚP (khác hình)".
- Client coi mã 10 là Bonus (`getBonusCount`, TTC:785-792; MGC:143) và mã 9 là Scatter (LSCT:117-133).

**Dòng** — 🔴 **client giữ bảng 25 dòng của riêng nó**, không đọc `ls` của 1300.
- Bảng là `linesData` ở LBC:10, chép nguyên văn ở LSCT:33 và LSHT:33.
- `wls[].lid` = k được vẽ theo `linesData[k]`: `setResult` đẩy `lid + 1` (LBC:143), và nhãn số `n` gắn `linesData[n − 1]` (LBC:52, 82).
- Trong bảng này **0 = hàng TRÊN**:
  - đường vẽ: `y = h/2 − h/6 − v·h/3` (DLC:33, 38, 47);
  - ô được làm sáng: tìm ô con có `id === v` (RC:272-283; LBC:104-105), mà ô con 0 (dưới) mang id 2 (CC:100).
- ⇒ Đường đi theo hàng của `sbs` (0 = dưới) là `2 − v`.

| lid | `linesData` (0 = trên) | theo hàng `sbs` (0 = dưới) | lid | `linesData` | theo `sbs` |
|---|---|---|---|---|---|
| 0 | 1 1 1 1 1 | 1 1 1 1 1 | 13 | 0 1 0 1 0 | 2 1 2 1 2 |
| 1 | 0 0 0 0 0 | 2 2 2 2 2 | 14 | 2 1 2 1 2 | 0 1 0 1 0 |
| 2 | 2 2 2 2 2 | 0 0 0 0 0 | 15 | 1 1 0 1 1 | 1 1 2 1 1 |
| **3** | 2 1 0 1 2 | **0 1 2 1 0** | 16 | 1 1 2 1 1 | 1 1 0 1 1 |
| **4** | 0 1 2 1 0 | **2 1 0 1 2** | 17 | 0 0 2 0 0 | 2 2 0 2 2 |
| 5 | 1 0 0 0 1 | 1 2 2 2 1 | 18 | 2 2 0 2 2 | 0 0 2 0 0 |
| 6 | 1 2 2 2 1 | 1 0 0 0 1 | 19 | 0 2 2 2 0 | 2 0 0 0 2 |
| 7 | 0 0 1 2 2 | 2 2 1 0 0 | 20 | 2 0 0 0 2 | 0 2 2 2 0 |
| 8 | 2 2 1 0 0 | 0 0 1 2 2 | 21 | 1 0 2 0 1 | 1 2 0 2 1 |
| **9** | 1 2 1 0 1 | **1 0 1 2 1** | 22 | 1 2 0 2 1 | 1 0 2 0 1 |
| **10** | 1 0 1 2 1 | **1 2 1 0 1** | 23 | 0 2 0 2 0 | 2 0 2 0 2 |
| 11 | 0 1 1 1 0 | 2 1 1 1 2 | 24 | 2 0 2 0 2 | 0 2 0 2 0 |
| 12 | 2 1 1 1 2 | 0 1 1 1 0 | | | |

So với dòng của máy Thần Tài Sunwin (HDSL §10.3):
- 21 dòng trùng. Hai cặp **đổi chỗ** (in đậm): lid 3 ↔ 4 và lid 9 ↔ 10 [ĐO: so từng dòng].
- Làn So luật A soát lại và thấy bảng này trùng bảng Hải Tặc Sunwin (`HaiTacMachine`): một nguồn thứ hai xác nhận.
- Giữ dòng Sunwin cho 2204 thì sinh hai lỗi:
  - (a) dòng trúng mang lid 3/4/9/10 bị vẽ qua sai ô;
  - (b) người chơi chọn 4 hay 10 dòng (vì `ls` là tiền tố) được tính trên một đường mà client không vẽ.
- Ảnh luật (`thantai_bangthuong`, khung `_3`) chỉ vẽ các nhóm dòng chồng lên nhau, không ghi số dòng ⇒ không phân xử được [ĐO]. Bảng trong mã
  client là thứ người chơi thấy.

**Đã sửa ở máy** (So luật A, `f5a7b30f`, 15/12; gửi lead cổng cùng gói T0–T4):
- `ThanTaiWildPopsMachine` chép nguyên bảng client vào `ClientLines` và đọc ngược hàng (`2 − v`) (`ThanTaiWildPopsMachine.cs:61, 74`).
- Bảng Sunwin chuyển sang `ThanTaiClassicMachine`; băm vàng của 204 không đổi. RTP 2204 giữ 93,582%, nổ 1/5.769.
- ⇒ **Dây không hoán vị lid.** `lid` trong `ls`, `wls`, `paylines`, `jpWL` và `game.slot_spin.paid_lines` của 2204 chính là lid của client.

### 3.5 Quay miễn phí

- Client không có lệnh quay miễn phí. Khi `freeSpins > 0`, nó gửi 1302 thường với `currentBet` và `currentLine` (TTC:522-525), và không trừ
  tiền trên nhãn. Server quyết lượt nào miễn phí, như Sunwin (HDSL §5).
- Khi còn lượt thì nút mức, nút dòng và nút chơi thử bị khoá (TTC:537-538, 562-563, 873-876).
- Cách đếm: `fss` của 1302 gán thẳng (TTC:649); `hFS` chỉ quyết có hoạt cảnh hay không (TTC:690-704).
- Mở lại game khi còn lượt: 1300 `fss` (mục 3.3).
  - Lượt miễn phí gắn với mức cược và **số** dòng (`ls.length`, TTC:396). Dòng của lượt miễn phí là tiền tố, như lượt đã trao nó.
  - Máy Sunwin lưu dòng của chuỗi miễn phí (`game.slot_free_spin.lines`, SSS:115) ⇒ đủ để dựng `ls`.
- Thoát chơi thử thì `freeSpins = 0` (TTC:901-903). Số lượt thật hiện lại ở 1300 lần sau.

### 3.6 Vòng thưởng "Lì Xì Hái Lộc" rồi "Phú Tài Lộc" (MGC)

`MG = {rate, m, items, stg:[{id, b2}]}`. `showResult` ghép từng `items[h]` với `stg[f].b2` có `id` bằng nó (so lỏng); không có thì dùng 0
(TTC:652-665).

| Bước | Hành vi | Nguồn |
|---|---|---|
| Mở | Sau hoạt cảnh 3,67 s. Nhãn thắng = `mX − m` | MGC:57-68 |
| Hái lộc | 12 bao trên cây (TTF: `lixiBagsOnTree` 12 phần tử [ĐO]). Mỗi lần bấm lấy vật kế tiếp **theo thứ tự `items`**; bao nào hiện vật nào là việc của client | MGC:69-123 |
| Kết thúc | Xem ngay dưới bảng | MGC:82-91 |
| Giá một bao | `b2 × currentBet × currentLine` (tức `b2` × tổng cược). Chơi thử: `250.000 × b2` | MGC:106-109 |
| Hệ số | 3 cửa "Phú / Tài / Lộc" (TTF: `outDoorItemsNode` 3 [ĐO]). Cửa được bấm hiện `rate`. Hai cửa kia hiện hai số còn lại của bộ theo số Bonus trên lưới: đúng 4 ⇒ {2,3,4}; đúng 5 ⇒ {3,4,5}; mọi số khác (3, hay ≥ 6) ⇒ {1,2,3} | MGC:139-190 |
| Đếm giờ | Mỗi lần bấm: chờ 3 s rồi đếm 10 s; hết giờ ⇒ `finishedMinigame` (bỏ phần còn lại, vẫn in tổng) | MGC:191-209 |
| Tổng | In `m / rate` "x" `rate` "=" `m`; nhãn thắng = `mX`; nhãn số dư về `gold` | MGC:215-230 |

Kết thúc hái lộc:
- 🔴 Vật có **`id = −1`** là bao rách: `0 == ++c` (MGC:84-85) ⇒ khoá các bao còn lại, sang bước hệ số. Vật sau nó không bao giờ hiện.
- Không có vật `−1` ⇒ hết `items` thì bấm không làm gì, tới khi hết giờ đếm (MGC:82-83).

Ghi chú:
- Thứ tự giống Sunwin (HDSL §6): kết quả đã chốt trong 1302, client chỉ mở ra xem.
- Dây khác Sunwin đúng một chỗ. Máy giữ đèn vỡ là **item 0** (`LuckyCatTreasure`, `lamp: 0`; giải là item 1–5) ⇒ dây đời B đổi item 0 thành
  `id: −1`, ở cả `items` lẫn `stg`. So luật A đồng ý: luật giữ đèn ở item 0, việc đổi thuộc tầng dây (15/12).
- Với ≥ 6 Bonus, luật giữ bộ {3,4,5} như họ (So luật A, 15/12). Hai cửa không chọn hiện số khác là tật hiển thị của client; cửa được chọn
  vẫn đúng `rate`, tiền không lệch.
- `m` phải chia hết cho `rate`, không thì dòng in bị lẻ. Máy tính `m` = Σ giải × tổng cược × `rate` nên luôn chia hết [SUY].

### 3.7 X2 "Minigame X2" (X2C)

| Bước | Hành vi | Nguồn |
|---|---|---|
| Mở | Nút X2 (bật bởi `lsp.ex2` hay `lss[0].ex2`) ⇒ màn 4 bao (TTF: `btnItems` 4 [ĐO]), in `m` và `2m − 0,02m`. Phí 0,02 ghi cứng, **không đọc `taxes`**. Nút "Dừng" hiện ngay | X2C:64-84; TTC:757-760 |
| Chọn | Bấm một bao ⇒ khoá cả 4 bao, gửi 1306 | X2C:177-186 |
| Thắng | `iid === 0` (so **chặt** ⇒ phải là số 0) ⇒ `crd` là tiền đang giữ; hiện "Tiếp" và "Dừng". "Tiếp" mở lại 4 bao, in `crd` và `round(1,98 × crd)` | X2C:90-97, 163-176 |
| Thua | `iid ≠ 0` ⇒ 2 s sau tự "Dừng" ⇒ gửi 1309 | X2C:98-107 |
| Trần | Sau **3** lần chọn (tính cả lần thua) ⇒ tự "Dừng" | X2C:122-125 |
| Dừng | Gửi 1309 sau 0,2 s; `isClick` khoá nút tới khi **nhận trả lời 1309**. Có lần chọn và `crd ≠ 0` thì hiện popup chúc mừng với `crd` của 1306 cuối | X2C:127-162; TTC:441-446 |
| Đóng bằng X | `hideX2Click` chỉ đóng khi chưa có lần chọn nào được trả lời (`!isMiniGameX2`), và không gửi gì | TTC:761-765; TTC:439 |

- 🔴 **1309 phải được trả lời** `{cmd:1309, gid:204}`, kể cả khi người chơi bấm "Dừng" lúc chưa chọn lần nào.
  - Không có trả lời thì màn X2 nằm im: "Dừng" đã khoá vì `isClick`, nút X không đóng vì `isMiniGameX2`.
  - Cách gỡ duy nhất là nhánh nối lại trên điện thoại (TTC:365 đặt `isClick = false`), hoặc tải lại trang.
- Sunwin khác: client không đọc trả lời 1309, và server hôm nay không trả lời (SC:543-587, mọi nhánh `return null`). Trả lời lúc nào để
  không trái quy tắc 19: mục 9 câu 3.
- Tiền nằm ở đâu (Sunwin Q10/Q11, `../../THIET-KE-SLOT-LON.md` §5.2):
  - tiền thắng của lượt đã vào ví;
  - lần lật đầu mở ký quỹ;
  - 1309 thu ký quỹ về ví; X2 treo thì tự về ví ở lượt quay kế, hoặc sau 2 phút.
  - ⇒ Một 1309 không kèm lần lật nào chỉ là "không có gì để thu".
- Mở lại khi còn X2 dở: 1300 `lss[0].gs` (mục 3.3); màn hiện `m` và chờ chọn.
- **Trần X2 2204: 3** (`ThanTaiWildPopsMachine.X2 = new Gamble(mostPicks: 3)`, So luật A `e007a507`), khớp việc client tự dừng sau 3 lần
  chọn. Lead cổng chốt 15/12; ảnh không ghi trần. Bản Sunwin 204 giữ 5.
  - Chạm trần thì server tự trả vào ví.
  - 1309 mà client gửi ngay sau lần chọn thứ 3 khi đó là "không có gì để thu", vẫn phải được trả lời.

### 3.8 Hũ

**1304** — `{cmd:1304, gid:204, Js:[{b, J}…]}`:
- ba dòng theo thứ tự 100, 1.000, 10.000;
- nhãn hũ tra `Js[betTexts.indexOf(nhãn mức)].J` (TTC:610-625);
- Sunwin ghi thêm `gid` trên từng dòng (BSF:177). Đời B không đọc ô này; nếu gửi thì phải là 204, không phải 2204.

**1310** — `{cmd:1310, gid:204, J}`, với `J` là số in trên màn nổ hũ:
- Màn này hiện sau khi máy dừng, mờ dần vào trong 1 s, rồi chạy số tới `jackpotWonMoney` (TTC:730-741, 619).
- ⇒ 1310 phải tới **trước** 1302 của lượt nổ, hoặc cùng lúc. Đề xuất: hai khung trong một lần trả lời, 1310 đi trước.
- Chơi thử in `Js[mức].J` (TTC:616-617) ⇒ không cần 1310.
- Sunwin không gửi 1310 (HDMS §3.3).

**Sảnh** (cmd 10000) — các dòng `{gid:204, b, aid:1, J}` như HDMS §3.3:
- `MGD.addListJackPot` gom theo `gid` (MGD:110-135).
- Khi đã có dòng 204, JN chạy nhánh hũ mini của sảnh (JN:84-92). Vá cổng ở JN:85-91 chỉ thêm phép kiểm `t[204]`: hết cần khi server gửi dòng
  204, nhưng giữ cũng vô hại.
- Phía ta: dòng 10000 của một game có trong bảng dây tự đi dưới `ClientGameId` (SB:32-34).

Bấm ô hũ ở sảnh với mức `b`:
- JI ghi `currentBet = b` và `betText = formatMoneyNumber(b)` vào `localStorage`, rồi mới mở cảnh (JI:84-87).
- `formatMoneyNumber` ra "100", "1K", "10K" cho ba mức (SU:12-35) ⇒ khớp `betTexts`.

### 3.9 Chơi thử

- Bật nút "Chơi thử" ⇒ số dư giả 79.797.979, 25 dòng, mức 10K (TTC:865-910).
- Bấm quay ⇒ client trừ 250.000 trên nhãn và gửi 1307 với `b:10000`, `ls:[0..24]` (TTC:516-520).
- Không cho tự quay (TTC:235-238), không cho chọn dòng hay mức (TTC:534-535, 560-561).
- Trả lời được đọc như 1302 (TTC:414-415). Vòng thưởng in theo 250.000 (MGC:107-109); màn nổ hũ in `Js[mức].J` (TTC:616-617).
- Server Sunwin đã có 1307 cho slot lớn (`SlotTrialCommand`, SC:371-449): không tiền, không dòng sổ, không X2. Bản 2204 dùng lại, với khung
  theo mục 3.3.

### 3.10 Nhịp, nối lại

- 🔴 **Mỗi 1302 / 1307 phải được trả lời**, bằng kết quả hoặc `{cmd, gid:204, mgs}`: máy không có đồng hồ (TTC:477-528; RC:163-168).
- Socket mini đóng ⇒ về sảnh (mục 2, TTC:1022-1026).
- Trên điện thoại, máy quay quá 20 s ⇒ `isResendBet` (TTC:361-366), rồi:
  1. gửi 1301;
  2. 0,5 s sau, gửi 1300 (TTC:367-380);
  3. trả lời 1300 tới mà máy còn quay ⇒ **gửi lại 1302** (TTC:409).
- `currentDateTime` được gán lại mỗi khung hình (TTC:361) ⇒ nhánh 20 s có chạy thật, khác Mini Poker / Kim Cương (HDMS §4).
- Mỗi 1300 do lấy lại tiêu điểm (TTC:345) mà tới lúc máy còn quay cũng kéo theo 1302 gửi lại.
- Trên điện thoại, lấy lại tiêu điểm sau hơn 5 (đơn vị do `BaseScene` truyền) ⇒ về sảnh (TTC:343-356).
- 🔴 1302 gửi lại là một lượt **mới**: server không phân biệt được, nên trừ tiền lần nữa nếu lượt trước đã được ghi. Đây là câu 2 của
  HDMS §10, áp cho slot lớn.
- Sau lượt thắng, vòng thưởng, X2 hay nổ hũ, tự quay chờ các màn đóng (TTC:584-595, 696-700, 721-724, 746-755).

### 3.11 Số dư

Như HDMS §6, thêm ba chỗ:
- Bấm quay chỉ trừ trên **nhãn** của cảnh: `updateMoneyInfor(userMoney − tổng cược)` (TTC:522-523), không trừ `GamePlayManager.gold`, và tắt
  `isCanGetREFRESH_MONEY` (TTC:503). Phép chặn "Bạn không đủ số dư" đọc `gold` (TTC:268, 495).
- Máy dừng ⇒ `refreshMoneyUI()` (TTC:305).
  - Có vòng thưởng thì nhãn = `gold − MG.m`, tới khi vòng xong (TTC:332-333; MGC:227-229).
  - Vậy `317` đẩy sau lượt phải đã gồm cả tiền vòng thưởng. Máy trả cả lượt trong một giao dịch sổ cái (SSS) nên đúng như vậy.
- `update()` vẽ lại nhãn theo `gold` khi `isCanGetREFRESH_MONEY` bật, không chơi thử, không ở vòng thưởng (TTC:358-360).
  - X2: nhận 1309 ⇒ vẽ theo `gold` (TTC:445).
  - `317` của lần thu X2 tới sau đó thì `update()` tự vẽ lại.

### 3.12 REST

- Mọi tuyến dùng khoá profile của HDMS §7.
- Thần Tài **không** mở bảng xếp hạng: không có lời gọi `showPopupXepHangGame` nào ở T749/T750 (Phụ lục A). Nút "Rank" trong cài đặt mở lịch
  sử nổ hũ (PST:72-87).

**Lịch sử cược (LSC)**
- Gọi: `GET {bet_history_url}/?from=<(trang−1)×6>&size=6&game_id=vgs_204`, header `X-TOKEN` (SLC:57-75; PST:56-71).
  - `bet_history_url` là `getSlotsTransactionURL` của HDMS §7.
  - `numItemPerPage` = 6, ở `assets/resources/Slots/LSCView_ThanTai.prefab:7613` [ĐO].
- Trả về `{data:[{_source, result}], total}`, như HDMS §7.1. `data` null ⇒ popup lỗi (SLC:85-93).
- Ô của `_source` mà SLC:111-123 và TCLS:44-117 đọc:

| Ô | Đọc thế nào | Bắt buộc |
|---|---|---|
| `id` | → `sessionId` (SLC:114), cột phiên | có |
| `created_time_ts` | `convertTimeToString`, epoch mili giây | có |
| `game_stake` | Tổng cược; 0 ⇒ lượt miễn phí (TCLS:99-101) | có |
| `game_winlost` | Thắng **ròng**. Cột tiền = `game_winlost + game_stake`, tức tiền về; có `iFS` thì = `game_winlost` | có |
| `game_your_bet` | **Chuỗi** JSON. Client gọi `indexOf("symbols")` trên mọi dòng ⇒ thiếu hay null là TypeError. Không chứa chữ `symbols` ⇒ dòng "Game X2", không có nút chi tiết | có |
| ↳ `symbols` | 15 mã, thứ tự `sbs` | có |
| ↳ `betlines` | Mảng các dòng đặt. Cột "số dòng" = `betlines.length`; mức dòng = `game_stake / betlines.length` (TCLS:55, 60). Thiếu ⇒ TypeError | **có** |
| ↳ `paylines` | Mảng `lid` trúng. Màn chi tiết đọc `.length` và vẽ `listLines[lid]` (LSCT:68-74) ⇒ thiếu là TypeError khi bấm | **có** |
| ↳ `wls` | Mảng tiền từng dòng trúng, cùng thứ tự `paylines` ⇒ chữ "Dòng N - Thắng X" (LSCT:101-102). Thiếu ⇒ bỏ chữ đó | không |
| ↳ `jpWL` | Mảng `lid` nổ hũ. Có ô (kể cả `[]`) ⇒ cột chi tiết ghi "Nổ Hũ" (TCLS:67-72) ⇒ **chỉ gửi ở lượt nổ** | không |
| ↳ `mnrws` | Tiền vòng thưởng ⇒ "Kích Hoạt Bonus Game" (TCLS:73-78) | không |
| ↳ `hFS` / `iFS` | Lượt trao lượt miễn phí / lượt miễn phí ⇒ chữ ở cột chi tiết (TCLS:79-90) | không |
| `game_ticket_status` | `"Running"` ⇒ "-" và "Chưa có kết quả" (TCLS:110-115) | không |

**Lịch sử nổ hũ (LSH)**
- Gọi: `GET {jackpot_history_url}?game_id=204&offset=<(trang−1)×6>&limit=6`, **không** token (SLH:34-49; TTC:831-849; PST:72-87).
  Trang 6 dòng, ở `LSHView_ThanTai.prefab:7320` [ĐO].
- Như HDMS §7.2, thêm các ô mà TCLH:37-74 đọc:
  - `timestamp`;
  - `content.displayName`, `content.betting`;
  - `content.jackpot`, không có thì `content.jackpotCredit`, không có nữa thì "-";
  - khi `content.gameId === 204` (so **chặt** ⇒ số): `content.sessionId`, `content.symbols` (15 mã), `content.iFS`;
  - `content.jpWL` (mảng `lid`), không có thì `content.paylines`. 🔴 Phải có một trong hai: màn chi tiết đọc `lines.length` (LSHT:66) ⇒
    thiếu cả hai là TypeError khi bấm.

**Phía ta hôm nay**
- Trước bước 4: LSC chỉ nhận `vgmn_199`, `vgmn_202` và các game không phải slot; LSH chỉ nhận 199 / 202 / 206. Gọi với 204 ⇒ trang rỗng,
  `total` 0, không hỏng.
- **Sau bước 4** (`SimmsJsonRest.BigSlotHistory.cs`):
  - LSC `vgs_204` trả các lượt 2204 của người giữ phiên. `game_your_bet` luôn có `symbols`, `betlines`, `paylines`. `wls` có khi đọc lại
    khớp sổ; dòng nổ trong `wls` mang tiền hũ. `jpWL` chỉ ở lượt nổ; `mnrws` khi `bonus_won > 0`; `hFS`, `iFS` chỉ khi đúng (cell coi mọi
    khoá có mặt là có, TCLS:67-90).
  - LSH `204` trả lần nổ của 2204: `gameId` là **số** 204, `jpWL` là dòng nổ, `iFS` chỉ ở lượt miễn phí. Không gửi `paylines` thay cho
    `jpWL`.
  - Lần nổ mà P7b đã nén (`game.slot_pop_kept`, V509) không còn dòng đã chơi: dòng nổ được đọc trên **cả 25 dòng**, dòng thấp nhất nổ như
    một lượt chơi đủ dòng; không có `iFS`.
  - Đọc lại mà không khớp sổ (dòng, tiền dòng, lượt nổ): dòng đó không có `wls`, `jpWL` của lượt nổ là `[]`. Client chịu được cả hai
    (LSCT:91, 101-105).
  - Từ 26/12 LSH `204` trộn lần nổ của người ảo (`ReadShownBigPopLinesAsync`; `HOP-DONG-MINI-SLOT.md` §7.2). Dòng ảo đủ `symbols` 15 mã,
    `sessionId` và `jpWL` đọc trên cả 25 dòng, nên màn chi tiết mở được.
  - Gọi bằng tên khác (`vgmn_204`, `vgs_2204`, `2204`) ⇒ trang rỗng.
  - Chưa có: dòng "Game X2" (một ván X2 thành một dòng không có `symbols`, TCLS:91-97). Lịch sử chỉ đọc `game.slot_spin`.
- Cột có sẵn để dựng các ô trên (SSS:364-367):
  - `game.slot_spin.lines` → `betlines`; `paid_lines` → `paylines`;
  - `bonus_won` → `mnrws`; `free_spins_won > 0` → `hFS`; `free_spin` → `iFS`.
- Sổ **không** giữ tiền từng dòng và dòng nổ hũ ⇒ `wls` / `jpWL` được tính lại: mục 9 câu 6.

### 3.13 So với Sunwin (HDSL)

| # | Điểm | Sunwin 204 | Đời B 204 → 2204 |
|---|---|---|---|
| 1 | gid trên dây | 204 = mã chuẩn | 204 trên dây, 2204 trong sổ (ánh xạ hai chiều) |
| 2 | Dòng | Server gửi `ls` trong 1300 (HDSL §3) | Client ghi cứng (LBC:10), khác Sunwin hai cặp lid; máy 2204 đánh số theo client (mục 3.4) |
| 3 | 1300 | `ls`, `Js`, `fss` (chỉ mức còn lượt), `lss`, `taxes` | Chỉ đọc `lss[0]` và `fss` — `fss` **đủ 3 mức theo thứ tự** |
| 4 | 1302 | `wls{lid,iJ,crd}`, `mX`, `sbs`, `fss`, `hMG`/`MG`, `lsp` | Thêm `iJ` cấp ngoài, `bw`, `hFS`; không đọc `crd` |
| 5 | Ô kết thúc vòng thưởng | Vật cuối của `items` (đèn, hiện 0) | Vật có `id: −1` |
| 6 | Bộ hệ số khi ≥ 6 Bonus | {3,4,5} (HDSL §6) | Luật vẫn {3,4,5}; client vẽ hai cửa kia từ {1,2,3} (MGC:146-152) |
| 7 | X2 | Không trần phía client; nút X đóng màn mà không gửi 1309 | Trần 3 lần; tự gửi 1309 sau một lần thua; **cần trả lời 1309** |
| 8 | Phí X2 | Đọc `taxes` | Ghi cứng 0,02 |
| 9 | Nổ hũ | Không có 1310 | 1310 `J` đi trước 1302 |
| 10 | Thắng lớn | Client tự tính | Server gửi `bw` |
| 11 | REST | `/gw/sa/?command=fetchSlotMachineHistory…` (HDSL §9) | `bet_history_url` + `jackpot_history_url` của đời B, ô khác hẳn (mục 3.12) |
| 12 | Mã hoá | MessagePack và JSON | Chỉ JSON |

### 3.14 Chỗ server hiện có chưa làm được

- Không có dây đời B cho 204: không trả lời gì (mục 2).
- `BigSlotWires.Spun` / `Subscribed` ghi gid của máy (`spin.GameId`, `machine.GameId`: SW:114-134), và `Js` ghi `jackpot.GameId` (BSF:177).
  Dùng nguyên cho 2204 thì ra 2204, và client bỏ khung.
- 1300 của Sunwin chỉ gửi `fss` cho mức còn lượt (SSS:115; BSF:65-69) ⇒ sai nhãn mức ở đời B.
- Không có `iJ` cấp ngoài, `bw`, `hFS` (BSF:106-158); không có 1310; 1309 không được trả lời (SC:543-587).
- `ZoneRequest.Reply` chỉ gửi một khung. Muốn 1300 + 1304 và 1310 + 1302 trong một lần trả lời thì cần một lối mới (D4, làm ở bước 1).
- REST: mục 3.12.
- **Sau bước 1–4**: các dòng trên đã làm, trên dây riêng của 2204 (`ThanTaiWildPopsWire`), không đổi dây Sunwin. Riêng 1300 của 205 / 218 /
  224 vẫn chưa được trả lời (mục 2).

### 3.15 Tật của client (server sống được, không vá)

- Nhãn hũ và nút mức chỉ chạy khi đã có 1304 (TTC:564, 611); client không đọc `Js` của 1300. Bản trước của tệp này ghi "tới lượt bơm 1304
  kế" là **sai**: phía ta chỉ đẩy 1304 khi hũ đổi. Server gửi 1304 ngay sau 1300 (mục 3.3).
- 1302 gửi lại sau 1300 là lượt mới (mục 3.10).
- Với ≥ 6 Bonus, hai cửa không được chọn hiện bộ số sai (mục 3.6). Cửa được chọn vẫn đúng `rate`.
- `onClickBack` gửi 1301 mà server không trả lời (SC:33-34). Vô hại.

## 4. Tây Du Ký (218)

Nguồn: lượt trinh sát [AGENT] trên `T682/AVGController.ts` (AVG), `AVGChooseRooms`, `AVGMinigameController`,
`subgames/slottayduky/scripts/T682/AVGLinesBgController.ts`, cùng scene và prefab. Các dòng có [ĐỌC] là dòng người lập đã mở lại.

**Không phải Avenger của Sunwin**: cùng gid 218 nhưng là client khác, luật chưa so (mục 9 câu 8). Vai ký hiệu thì trùng Avenger (HDSL §13):
- 0 và 1 là Wild (Wild mở rộng);
- 2 là Jackpot, 13 Bonus, 14 Free;
- mã 0–14 [AGENT].

Cờ trong mã tên là `isInGameAvenger` ⇒ đây là bản vẽ lại [SUY: bảng trả chưa đọc, ảnh trợ giúp `trang1`…`trang5`].

**Vào game**
- Ô sảnh `{id:"vgs_218", sceneName:"SlotTayDuKy", type:"Mini"}` (CL:286 [ĐỌC]). Bản bắt của Hitclub để kiểu `"Ktek"`; **ta gửi `"Mini"` ở
  cả hai cổng** (27/12, lead chốt — `THIET-KE-SANH-DOI-B.md` §2, bảng "Ô sửa cho hợp game của ta"), vì chỉ `"Mini"` mới đợi socket mini mở
  rồi mới vào cảnh (`LobbyGameLaunchHandler.ts:107-160`); `cayHu` giữ `false`.
- Bundle `slottayduky` (GBC:76).
- Bộ lọc `t.gid == GAME.TAYDUKY || cmd == 310` (AVG:374 [ĐỌC]).
- Ba phòng `"100"`, `"1K"`, `"10K"`, và một phòng chơi thử. Vào phòng ⇒ `b = Js[chỉ số].b` (AVG:507-526).

**Lệnh** (giống Thần Tài ngoài các điểm sau):
- 1302 `{cmd:1302, aid:1, b, gid:218, ls:[0..19]}`: **luôn 20 dòng**, không chọn dòng ("Game không hỗ trợ chế độ chọn dòng", AVG:504-506).
- 1307 `b:10000`, `ls:[0..19]`.
- 1309 chỉ được gửi khi 1302 bị từ chối kèm `c === 1309` (AVG:390-392).
- X2 không mở được (dưới), nên client không bao giờ gửi 1306 cho 218. Mã X2 chết của client gửi 1306 / 1309 với **gid 205** (`AVGX2Controller.ts:142,
  190` [ĐỌC]).

**Khung xuống, khác Thần Tài**:

| Ô | Tây Du Ký | Nguồn |
|---|---|---|
| 1300 `Js` | **Đúng 3 dòng**: thiếu ⇒ TypeError ở `AVGChooseRooms.ts:52-59`; thừa ⇒ nút mức chết | AVG:379, 511, 552 |
| 1300 `fss` | Mảng `{b, fs}`, khớp **chặt** `currentBet === fss[e].b`; chỉ áp khi người chơi bấm vào phòng, không áp lúc khung tới | AVG:894-916 |
| 1300 `lss` | 🔴 Có `fss` thì `lss` phải là **mảng**, vì lượt quay kế đọc `dataSubcribe.lss[0]` không kiểm (`[]` thì được) | AVG:407 [ĐỌC] |
| 1300 `lss[0]` | 🔴 **Không bao giờ** gửi `ex2` và `gs` cùng truthy: scene không có thành phần X2 ⇒ `miniGameX2Controller` null ⇒ TypeError, phần sau của trình xử lý (hũ) không chạy | AVG:378 [ĐỌC]; scene [ĐO] |
| 1302 | Cùng ô với Thần Tài (`sbs`, `wls[].lid`, `mX`, `fss` số, `iJ`, `bw`, `hFS`, `hMG`/`MG`, `lsp`, `sid`). **Cộng `b`** (số): client dùng `100 === t.b`, `1e3 === t.b` để ghi số lượt miễn phí vào phòng đúng | AVG:385-409; :407 [ĐỌC] |
| 1302 tới trước 1300 | TypeError (`dataSubcribe` chưa có) ⇒ máy quay mãi | AVG:407 [ĐỌC] |
| `wls[].lid` | Số 0..19; ngoài khoảng ⇒ TypeError | LBC:102-103 |
| `MG` | 6 vật, **dừng sau 3 lần mở**; mỗi vật `b2 ×` cược dòng (chơi thử `10.000 × b2`); không dùng `rate`; tổng in `MG.m`; không có vật kết thúc | `AVGMinigameController.ts:42-137` |
| Nổ hũ | Màn nổ hũ in `Js[phòng].J` **lúc màn hiện**, không in `mX` ⇒ 1304 đặt lại hũ mà tới trước khi máy dừng sẽ làm màn in mầm | AVG:671-686, 551-560 [SUY về nhịp] |
| 1306 / 1309 / 1310 | 1306, 1309 trả lời ⇒ TypeError (không có thành phần X2) ⇒ **không trả lời**; 1310 không có `case` | AVG:410-418 |

**Lưới**: 5×3, `sbs[hàng × 5 + cuộn]`, hàng 0 = dưới (cùng RC, CC).

**Dòng**: 20 dòng ghi cứng ở `AVGLinesBgController.ts:10` (chép ở `LSCView_TayDuKy.ts:33`, `LSHView_TayDuKy.ts:33`), 0 = trên.
- Lật sang `poss` của Sunwin thì trùng bảng Avenger (HDSL §13.4), **trừ lid 0 ↔ 1 đổi chỗ**: lid 0 của Go88 là hàng giữa.
- Cùng bài học với Thần Tài: bản Tây Du Ký sẽ đánh số dòng theo client.
- Bảng: `[[1,1,1,1,1],[0,0,0,0,0],[2,2,2,2,2],[0,1,2,1,0],[2,1,0,1,2],[1,0,1,0,1],[1,2,1,2,1],[0,1,0,1,0],[2,1,2,1,2],[1,0,0,0,1],[1,2,2,2,1],[2,2,1,2,2],[0,0,1,0,0],[2,1,1,1,2],[0,1,1,1,0],[0,2,0,2,0],[2,0,2,0,2],[1,1,0,1,1],[1,1,2,1,1],[2,2,0,2,2]]`.

**REST**: như Thần Tài, với `game_id=vgs_218` (LSC) và `game_id=218` (LSH; `content.gameId === 218`, TCLH:52 [ĐỌC]).

**Tật**: như Thần Tài mục 3.10 (1302 gửi lại sau 1300, cả khi lượt đang bay là lượt chơi thử).

### 4.1 Bản của ta: **606** (27/12)

Không dùng lại 218 của Avenger bên Sunwin: cùng khung và cùng bảng trả cho ký hiệu 3–12, nhưng **ba chỗ khác** ⇒ máy riêng, mã canon 606
(lead chốt 27/12):

1. **FREE trả dòng** (40 / 100 / 200 cho 3 / 4 / 5), Avenger thì không;
2. **số lượt miễn phí 5 / 6 / 7** cho 3 / 4 / ≥5 ký hiệu Free (Avenger 5 / 10 / 20);
3. **dòng 1 là hàng GIỮA** (lid 0 ↔ 1 đổi chỗ so với Avenger), theo đúng bảng `AVGLinesBgController.ts:10`.

Mã: `Games.Slots/TayDuKy/TayDuKyMachine.cs` (luật thuần), `Platform.GameHost/Games/Slots/TayDuKy/TayDuKyWire.cs` (dây).

**Bảng trả** (nhân với cược MỘT dòng; ký hiệu 0 Wild Ngộ Không, 1 Wild Đường Tăng, 2 Jackpot, 3 Vòng Kim Cô, 4 Bát Giới, 5 Sa Tăng,
6 Đào, 7 Sen, 8 A, 9 K, 10 Q, 11 J, 12 10, 13 Bonus, 14 Free) — **lấy y ảnh trợ giúp của client**, chỉ trọng số cuộn là của ta:

| 3 / 4 / 5 | Ký hiệu |
|---|---|
| 2 / 40 / 200 | 3 Vòng Kim Cô |
| 0 / 30 / 100 → 400 | 4 Bát Giới, 5 Sa Tăng (3 không trả) |
| 0 / 20 / 100 → 250 | 6 Đào, 7 Sen |
| 0 / 10 / 35 → 200 | 8 A |
| 0 / 5 / 30 → 150 | 9 K, 10 Q |
| 0 / 5 / 20 → 50 | 11 J, 12 10 |
| 0 / 40 / 100 → 200 | 14 Free |

- **Wild thay MỌI ký hiệu**, kể cả Jackpot và Free. Hai cuộn Wild là cuộn 1 (Ngộ Không) và cuộn 3 (Đường Tăng): Wild lên là **phủ cả cuộn**.
- **Lượt miễn phí đếm Free THẬT**, sau khi phủ: Wild đứng thay Free để trả dòng nhưng không làm nổ thêm lượt.
- **Nổ hũ**: Jackpot trên cuộn 0, 2 và 4 của một dòng đã chơi (cuộn 1 và 3 do Wild phủ).

**Vòng thưởng ba vật** (`MG`): mở từ **≥ 4 ký hiệu Bonus**; gửi **đúng 3 vật**, `rate: 1` (vòng này không bao giờ nhân đôi), mỗi vật
`b2 ∈ {2, 4, 8, 16, 32}`, trần Σ b2 ≤ 96 lần cược dòng. Client bày 6 giỏ, người chơi chạm ba giỏ và mỗi giỏ in `b2 × cược dòng`
(`AVGMinigameController.ts:52-84`); **tiền đã nằm trong `mX` của 1302** — vòng thưởng chỉ là hình. Không gửi vật kết thúc `-1`.

**Hũ**: mầm 1.000.000 / 10.000.000 / 100.000.000 = 10.000 × cược dòng, đúng `jackPotDefault` của ô sảnh; góp 1 % (`contribution_bp = 100`).
Ba dòng `game.slot_pool` của 606 do `V870_tayduky.sql` chèn, cùng một dòng `game.game_switch` **ĐÓNG**.

**Không có X2**: máy không mở cửa đánh đôi (`Gamble` luôn null) ⇒ client không bao giờ bật nút X2, không gửi 1306/1309. Đo ở e2e.

**1300 phải mang `Js`** ba dòng (`SimmsJsonBigSlotFrames.Subscribed(…, jackpots)`): màn chọn phòng đọc `t[0..2].J` không kiểm
(`AVGChooseRooms.ts:52-58`). `lss` luôn là mảng (`[]` khi không có lượt treo). 1302 **mang thêm `b`** (cược dòng).

**Ra khỏi game là HAI nút** (scene `SlotTayDuKy.fire`): nút back trên thanh đầu gọi `AVGChooseRooms.onclickBack` ⇒ hiện lại màn chọn
phòng; nút back của chính màn chọn phòng gọi `AVGController.onClickBack` ⇒ huỷ đăng ký và nạp sảnh.

**RTP** (tính đúng từ luật, `TayDuKyRtpTests`): **94,567 %** cả phần góp hũ — dòng 91,855 %, vòng thưởng 0,956 % (mở 1 lần / 111,3 lượt),
hũ 1,756 % (nổ 1 lần / 86.300 lượt); mở lượt miễn phí 1 / 50,9, trung bình 0,100739 lượt miễn phí một lượt trả tiền. Mô phỏng 1.000.000
lượt có mầm: 94,157 % (± 0,584 %). Trong dải 94–95 % lead giao.

**Chỗ client làm chưa đúng, không sửa được từ server** (chỉ là hình): màn nổ hũ in `jackpotInfor[mức].J` — con số client **đang giữ** cho
mức đó —, không in `mX` (AVG:671-686); gửi 1304 chữa lại là không làm được từ `SpunFrames` (nó chỉ mang một mức, còn `setJackpotRoom`
đọc ba dòng không kiểm). Tiền thì đúng: `mX` và sổ cái là số thật.

**REST**: `vgs_218` (LSC) và `218` (LSH) ⇒ 606 (`SimmsJsonRest.History.cs`, `.Boards.cs`, hằng ở `.BigSlotHistory.cs`).

**e2e**: `e2e/genb-tayduky-flow.mjs`, pha `tayduky-flow` của `genb-local.mjs` — xem mục 4.2; trang admin: pha `minislot-admin`
(`e2e/minislot-admin.mjs`).

**Trang admin (27/12)**: 606 là game thứ tư của mục Slot → "Chỉnh cầu & cài đặt" (`MiniSlot.tsx`), cùng `SlotParts.tsx` (RTP 94,567 %,
nguồn `TayDuKyRtpTests`), `AutoLose.tsx` (mục Auto thua, nhãn "Slot lớn (cả lượt miễn phí)") và `gameNames.ts`. **Không có X2** ⇒ cờ mới
`Game.gamble` của trang tắt ô X2, ba số X2 và câu ghi chú X2 cho 606 (2204 vẫn đủ). Lưới ép có bộ kiểm riêng theo cuộn
(`REEL_SYMBOLS`/`COVERS`/`painted`/`gridOk`): ô chỉ nhận ký hiệu cuộn đó có, Wild phủ cả cuộn ⇒ lưới trang gửi luôn qua được
`TayDuKyMachine.Accepts`. Bảy lưới mẫu, 15 ký hiệu cắt từ atlas client (`web/public/minislot/tayduky/`, nguồn ở `SOURCES.md` mục 7, dựng lại
bằng `python -B tools/minislot_admin_art.py <repo client Hitclub>`).

**Nổ hũ ảo**: `V871_tayduky_virtual_board.sql` bật `game.slot_virtual_board` cho 606 (như V996 làm cho 2202/2204, chủ chốt 26/12). Không cần
tham số riêng: `SlotVirtualBoard` đọc thẳng `ISlotMachine` và ba dòng `game.slot_pool` — `SlotVirtualBoardTests` chạy cả 606 (418 / 160 / 57
lần nổ trong 600 ngày ở ba mức, 82 lần thắng lớn trong 30 ngày). **Tin sảnh thì KHÔNG**: `LobbyAutoNewsService` chỉ đăng game mà
`SlotGameNames.NameOf` có tên, mà bảng đó chỉ còn 199 từ gói dọn 2C (`SlotGameNames.cs:12`) — 2202 và 2204 cũng không lên tin. 606 giống 2204,
không thêm gì.

### 4.2 e2e trên client thật (27/12)

`E2E_PHASES=tayduky-flow node e2e/genb-local.mjs`, một lượt mỗi cổng, công tắc 606 mở trên DB của chính lượt chạy. Tám bước, bấm bằng
chính nút của trang: đăng nhập ⇒ ô sảnh `vgs_218` ⇒ màn chọn phòng (1300 mang `Js` ba dòng) ⇒ phòng 100 (nhãn hũ = quỹ trong sổ) ⇒ một
lượt thắng năm K đặt bằng admin (1302 `{aid:1,b:100,gid:218,ls:0..19}`, `mX` = `won` của sổ, nhãn ví = sổ, **nút X2 không bật**) ⇒ một
lượt thua (`mX` 0, sổ − 2.000) ⇒ vòng thưởng ba vật (ba giỏ chạm, tổng client in = `bonus_won` của sổ) ⇒ ra bằng hai nút back rồi vào
lại ⇒ lịch sử cược `vgs_218` (dòng thắng: 20 dòng, dòng 1 trả 15.000, không nhãn; dòng vòng thưởng: "Kích Hoạt Bonus Game") + chi tiết.
Mỗi bước đòi: không vi phạm CSP, không lỗi trang, không gọi origin khác, không 5xx, mọi REST 200, mọi socket trên site.

- **Kết quả 27/12**: Go88 (`b29a73f3`) 21/21 PASS, Hitclub (`d92db989`) 21/21 PASS; `reconcile` của worker sạch ở cả hai lượt.
- Hai lỗi của chính client được miễn **hẹp**, cùng khuôn LD1 của `genb-bigslot-flow.mjs` (khoá theo cổng + commit + bảng sha256 của bản
  build, và chỉ khi lỗi tới **đủ bộ**): LD1 (chỉ Go88) và **JP1** — `JackpotsNode.onUpdateJackPotMini` đọc `t[204].length` không kiểm, nên
  khung hũ sảnh **không có dòng Thần Tài** làm nó ném lỗi và vòng cập nhật nhãn hũ sảnh không chạy. Đây là tật **có sẵn**, không thuộc game
  này: **Vá JP** (`7aa7b1547`, Hitclub `6121d0047`) đã nằm trong mã nguồn client nhưng **chưa có trong bản build nào**; bản build nào mang
  nó thì bỏ luôn miễn trừ này.
- **Lead báo 27/12**: Vá JP ĐÃ nằm trong **gói client Y** của cả hai cổng (Hitclub `fa790affa`, Go88 `e0ac4b3df`), chưa có trong gói X đang
  chạy. Trên production JP1 không nổ vì 2204 đang mở nên khung hũ sảnh có dòng 204. Bản Y phát hành ⇒ chạy lại `tayduky-flow` một lượt trên
  `Client/_build/<cổng>-2712` rồi **bỏ khối miễn trừ JP1** (nó khoá theo commit nên tự hết hiệu lực).
- Lead chạy lại `tayduky-flow` Hitclub trên cây đã gộp (27/12): 21/21 PASS, đối soát sạch. 606 LIVE và mở ở hai cổng 27/12 05:13–05:17.

### 4.3 e2e trang admin (27/12)

`E2E_PHASES=minislot-admin node e2e/genb-local.mjs` (cần `npm run build` trong `backend/src/Platform.Admin/web` trước). Tám bước, bấm bằng
chính nút của trang: công tắc 606 mở ⇒ đăng nhập admin (mật khẩu + TOTP) ⇒ "Slot → Chỉnh cầu & cài đặt" ⇒ ô Tây Du Ký (ba hũ = ba dòng
`game.slot_pool`, 15 ký hiệu của atlas, lưới 15 ô, bảy lưới mẫu, cờ "Game đang mở") ⇒ **không có X2** ở 606 còn Thần Tài thì có ⇒ một lưới
mẫu "5 K dòng 1" đặt lệnh (dòng chờ trong `game.slot_force` đúng 15 ký hiệu, đúng người chơi, `created_by = admin:<tên>`) ⇒ một lệnh nổ hũ
rồi huỷ (dòng chờ không ký hiệu, huỷ xong không còn dòng chờ) ⇒ bot quay hũ bật/tắt (`game.slot_bots`) và nổ hũ ảo tắt/bật
(`game.slot_virtual_board`, đang bật từ V871) ⇒ Auto thua 5 % rồi 0 % cho 606 (`game.slot_lever`, nhãn "Slot lớn (cả lượt miễn phí)")
⇒ trang ở 400 px không rộng hơn màn hình. Mỗi bước đòi: không lỗi trang, không 5xx.

- **Kết quả 27/12**: Hitclub 28/28 PASS, Go88 28/28 PASS; `reconcile` của worker sạch cả hai lượt (không bước nào chạm tiền).

### 4.4 Luật theo ảnh ↔ mã (27/12)

Ảnh trợ giúp của client: prefab `assets/resources/Help/PopupHelpTayDuKy.prefab`, năm trang `page1…page5`, mỗi trang một `cc.Sprite` lấy
khung của `assets/_atlas/huongdan.plist` (ảnh `huongdan.png`, 1970×1219). **Thứ tự trang không theo tên khung**: `page1`→`trang2`,
`page2`→`trang1`, `page3`→`' trang3'` (tên khung có **một dấu cách ở đầu**), `page4`→`trang4`, `page5`→`trang5`. `trang1` và `trang2` bị
**xoay** trong atlas (`rotated: true`, dựng lại bằng xoay 90° ngược chiều kim đồng hồ). Cả năm trang đã cắt ra và đọc 27/12; dưới đây là
từng câu của ảnh và chỗ mã làm đúng câu đó.

| Trang (khung) | Ảnh nói | Mã |
|---|---|---|
| 1 (`trang2`) | "Biểu tượng WILD JACKPOT có thể thay thế tất cả các biểu tượng khác để kết hợp thành tổ hợp thắng điểm" | `TayDuKyMachine.Pays` dựng với `wild: WildMonkeyKing`, `wildStandsForJackpot: true`; `ReadLine` đọc Đường Tăng như Ngộ Không ⇒ **Wild** thay mọi ký hiệu, Jackpot và Free trong đó. Riêng **Jackpot KHÔNG thay** ký hiệu khác — xem câu hỏi mở dưới bảng |
| 1 (`trang2`) | Wild (Ngộ Không) "chỉ xuất hiện ở luồng quay 2, khi xuất hiện sẽ bao phủ toàn vị trí của luồng quay 2" | `Reels[1] = ReelOf(WildMonkeyKing, 45)`; `Cover` phủ cả cuộn, `Accepts` đòi `IsWhole(symbols, 1)` |
| 1 (`trang2`) | Wild (Đường Tăng) "chỉ xuất hiện ở luồng quay 4 … bao phủ toàn vị trí của luồng quay 4" | `Reels[3] = ReelOf(WildTangMonk, 45)`; `IsWhole(symbols, 3)` |
| 1 (`trang2`) | JACKPOT "chỉ xuất hiện ở luồng quay 1 , 3 , 5" · "Xuất hiện các biểu tượng này cùng lúc trên một line sẽ trúng JACKPOT" | `Reels[0]`, `Reels[2]`, `Reels[4] = ReelOf(Jackpot, 72)`; `Evaluate` cho dòng đầu theo thứ tự lid có mẫu Jackpot **nổ**, dòng sau mang mẫu đó trả 0 |
| 2 (`trang1`) | Bảng trả: Vòng Kim Cô 2X 2 · 3X 40 · 4X 200 · 5X 1000; FREE 3X 40 · 4X 100 · 5X 200; Bát Giới và Sa Tăng 30 / 100 / 400; Đào và Sen 20 / 100 / 250; A 10 / 35 / 200; K và Q 5 / 30 / 150; J và 10 5 / 20 / 50 | `TayDuKyMachine.Pays` — **khớp từng số**, `TayDuKyMachineTests` ghim cả bảng |
| 2 (`trang1`) | "Tiền thắng sẽ được nhân với giá trị mức cược ( khác với tổng cược )" | `PayRates.Pay(stake, read.RateBp)` với `stake` = cược MỘT dòng, không phải tổng cược |
| 3 (`' trang3'`) | "Khi biểu tượng BONUS xuất hiện nhiều hơn 3 con trên màn hình trong lượt quay đó, không cần theo tổ hợp thắng, sẽ kích hoạt trò chơi bonus" | `Gifts = new StoneBonus(…, leastSymbols: 4, …)`; `Evaluate` đếm `LineGrid.Count(symbols, BonusSymbol)` trên **cả lưới**, không theo dòng |
| 3 (`' trang3'`) | "Với tổng giải thưởng có thể lên gấp 5 lần tổng tiền cược" | 3 vật × tối đa 32 = 96 lần cược dòng = **4,8 lần tổng cược** (20 dòng) ⇒ không bao giờ quá 5 |
| 4 (`trang4`) | "Các biểu tượng FREE xuất hiện từ 3 con trở lên **không tính WILD và JACKPOT** sẽ được tặng lượt quay tương ứng": x3 → 5 lượt, x4 → 6 lượt, x5 → 7 lượt | `FreeSpins = FreeSpinsFor(LineGrid.Count(symbols, Free))` — đếm Free **thật** sau khi phủ, Wild dưới lớp phủ là Wild chứ không phải Free; `FreeSpinsFor`: 3→5, 4→6, ≥5→7 |
| 4 (`trang4`) | "Các lượt chơi miễn phí được tăng sẽ được tính dựa trên mức cược gần nhất trước đó. Tất cả tiền ăn được trong lượt chơi miễn phí sẽ được cộng dồn" | 1302 mang `b` = cược dòng của lượt trả tiền ⇒ lượt miễn phí về đúng phòng; `game.slot_free_spin` giữ mức cược của lượt mở |
| 5 (`trang5`) | 20 ảnh dòng | `TayDuKyMachine.ClientLines` — **đối chiếu từng ô với ảnh 27/12, khớp cả 20 dòng**; nguồn mã là `AVGLinesBgController.ts:10` |

**Một câu của ảnh đọc được hai cách — LEAD CHỐT 27/12: giữ như đang chạy, Wild thay mọi ký hiệu, Jackpot không thay.** Trang 1 gộp
"WILD JACKPOT" trong một câu "có thể thay thế tất cả các biểu tượng khác". Ta đọc là "**Wild** thay mọi ký hiệu" và Jackpot thì không
(`Pays[Jackpot] = [0,…]`, không nằm trong vai wild). Lý do: Jackpot chỉ có trên cuộn 1/3/5, nếu nó cũng thay mọi ký hiệu thì mỗi lần ba
Jackpot nằm trên một dòng vừa nổ hũ vừa trả thêm một tổ hợp, và RTP vọt khỏi dải 94–95 % lead giao; Avenger của Sunwin — cùng khung, cùng
ảnh — cũng đọc như vậy. **Không có mã client nào quyết được** (client chỉ vẽ; mọi tính toán ở server).

## 5. Bóng Đá (205)

Nguồn: [AGENT] trên `T679/SFController.ts` (SFC), `SFMinigameController`, `T677/PopupChonDongSF.ts`, cùng scene.

🔴 **Không vào được từ sảnh**:
- `vgs_205` không có trong CL của Go88, cũng không có trong CL của Hitclub [ĐỌC: Phụ lục A].
- Bản sảnh server gửi trùng CL (mục 2) ⇒ cũng không có.
- Lối khác duy nhất là ô hũ sảnh (`JI` nhánh `FOOT_BALL`, JI:88-90 [ĐỌC]), mà `configJackpotsNode.json` không có dòng 205 [AGENT].
- ⇒ Ưu tiên thấp nhất.

**Không phải Thủy Cung của Sunwin** (Sunwin 205, HDSL §11): khác hẳn — mã 0–10, 25 dòng.

**Bản sinh đôi của Thần Tài**:
- Cùng bảng 25 dòng: dùng thẳng lớp `T075/LinesBgController.ts`, nên có cùng đánh số với 2204.
- Vai ký hiệu như Thần Tài: 0 Wild, 1 Jackpot [SUY], 9 Scatter, 10 Bonus.
- Vòng thưởng giống MGC: 12 ô, vật `id −1` là ô thua, ba cửa theo số Bonus, giá ô = `b2 ×` tổng cược (`SFMinigameController.ts:61-161`).

Khác Thần Tài:
- **Chọn dòng tuỳ ý**: popup 25 ô bật/tắt, ít nhất 1 dòng (`PopupChonDongSF.ts:27-80`).
  - 1302 gửi `ls` là **danh sách các dòng đã chọn**, không phải tiền tố (`sendBettingSF`, SRH:47-56 [ĐỌC]).
  - Dòng chọn được nhớ ở `localStorage` (`line<i><userID>`).
- 1300 `fss[k].ls` bắt buộc là mảng khi `fs > 0`: client gán `listActive = fss[e].ls` (SFC:890-892).
- X2 chết như Tây Du Ký (không có thành phần X2; `SFX2Controller.ts:143, 191` gửi gid 205). Ràng buộc `lss` / `fss` như mục 4.
- Không có 1310.

## 6. Mèo Tài Lộc (224)

Trạng thái: **HỢP ĐỒNG ĐẦY ĐỦ** (chat 31 đợt 4, 2026-12-27). Trước đó mục này chỉ là lượt khảo sát 15/12.

Nguồn [ĐỌC] 27/12, HEAD `Client/hitclub` `portal/hitclub-m1`, `Client/go88-m1` `portal/go88-m1`:

| Viết tắt | Hitclub | Go88 |
|---|---|---|
| SCC `SlotCandyController.ts` | `T677` | `T676` |
| RC2 `RollerCandy.ts`, PHC `PopupHelpCandy.ts`, PST2 `PopupStory.ts` | `T677` | `T676` |
| CC2 `ColumnCandy.ts`, IC `ItemCandy.ts`, IB `ItemBubble.ts`, LSCC `LSCView_SlotCandy.ts`, LSHC `LSHView_SlotCandy.ts` | `T676` | `T675` |
| MCH `MessageCardGameHandler.ts` | `T643` | `T642` |
| SRH `SlotRequestHandle.ts`, SM `SlotMessage.ts` | `T075` | `T075` |
| TCLS `TableCellLSC_Slot.ts` `T073`, TCLH `TableCellLSH.ts` `T074`, MGD `MiniGameData.ts` `T606` | chung | chung |

**Một dây cho cả hai cổng** [ĐO 27/12]: 11 tệp của game (SCC, RC2, PHC, `PopupSettingCandy`, PST2, `ThrowEffectCandy`, CC2, IC, IB,
LSCC, LSHC) **trùng từng dòng** sau khi chuẩn hoá tiền tố `../T6##/` — `diff` ra 0 dòng cho cả 11. Atlas luật `_atlas/popupFAQ.png`,
`.plist`, `.plist.meta` trùng **từng byte** (`cmp`). Số dòng SCC dẫn dưới đây đúng cho **cả hai** cổng.

**Một họ máy mới**: lưới 6×5 (30 ô) rơi tầng (tumble / cascade), trả theo **số lượng** ký hiệu giống nhau ở bất kỳ ô nào, **không có
dòng**. Không máy nào của ta giống.

### 6.1 Vào game

- Ô sảnh `{id:"vgmn_224", name:"MeoTaiLoc", sceneName:"MeoTaiLoc", type:"None", jackPotType:"Mini"}` — Go88 CL:908 (`new:true`),
  Hitclub CL:941 (`new:false`, thêm `posY:-253`). Kiểu `"None"` ⇒ chỉ kiểm mạng, không kiểm socket mini (LGLH:124-132).
- `lsc: false` ⇒ sảnh không mở lịch sử cược của ô này; LSC vào từ nút trong cảnh.
- `jackPotDefault` (nhãn chờ, không phải dữ liệu): `500,000` / `5,000,000` / `50,000,000`.
- Bundle `slotcandy` (GBC:45), scene `subgames/slotcandy/SlotCandy/MeoTaiLoc.fire`.
- `GAME.MEOTAILOC = 224` (MCH:110 cả hai cổng), `GAMEID.MEOTAILOC = "vgmn_224"` (Hitclub MCH:174, Go88 MCH:176).
- Bộ lọc khung: `n.gid == GAME.MEOTAILOC || cmd == 310` (SCC:408). Rớt socket mini ⇒ về sảnh (SCC:1093-1097).

### 6.2 Lệnh client gửi

Phong bì chung của slot lớn (mục 2). Thân:

| cmd | Thân | Khi nào | Nguồn |
|---|---|---|---|
| 1300 | `{cmd:1300, gid:224}` | Mở cảnh (SCC:222); nối lại (SCC:1014) | SRH:20-26 |
| 1301 | `{cmd:1301, gid:224}` | `onDestroy` (SCC:1107); nối lại (SCC:1019) | SRH:27-33 |
| 1302 | `{cmd:1302, aid:1, b, gid:224, ls:[0]}` | Quay và lượt miễn phí (SCC:915); gửi lại khi 1300 tới lúc máy còn quay (SCC:559) | SRH:34-46 |
| 1307 | `{cmd:1307, aid:1, b:<mức CAO NHẤT của Js>, gid:224, ls:[0]}` | Chơi thử (SCC:910) | SRH:67-79 |
| 1311 | `{cmd:1311, b, gid:224}` | Quà sự kiện Giáng Sinh — `allowShowEventGiangSinh` là `@property` tắt ⇒ **coi như không gửi** | SRH:143-150 |

Không gửi 1303 / 1305 / 1306 / 1308 / 1309: **không có X2** ở game này.

### 6.3 Khung server gửi

**1300** (SCC:409-563). Client đọc:
- `Js` **bắt buộc, không rỗng** — `loadLastInfo(n.Js)` (SCC:558) → `updateJackpot` gán `jackpotInfor = Js` và đọc ngay
  `jackpotInfor[indexBet].J` (SCC:666-671). Mỗi phần tử `{b, J, aid}`; **thứ tự `Js` là thứ tự nút mức cược** (SCC:960-981, 1114-1130).
- `fss`: mảng `{fs, b}` — lượt miễn phí còn lại từng mức (SCC:503-522). Mức nào `fs > 0` thì bật nền free và chọn `indexBet` theo `b` đó.
- `nfs`: chỉ chế độ webcc (SCC:523).
- `eSC`: cờ sự kiện — client bỏ qua vì `allowShowEventGiangSinh` tắt (SCC:410).

**1304**: `updateJackpot(n.Js)` (SCC:565) — thay cả danh sách. Khung của mini slot (`SlotFrames.Jackpots`), client đọc `b`, `J`.

**1302 / 1307** (SCC:567-590). Hai cmd đi **cùng một nhánh**:
- `mgs` khác rỗng ⇒ lỗi: hiện popup, tắt tự quay, `onRollDone()` (SCC:569-577). **Khác Thần Tài**: ở Mèo `""` KHÔNG phải lỗi
  (`StringUtil.isNullOrEmpty`).
- Ô kết quả, tất cả **bắt buộc**:

| Ô | Kiểu | Nghĩa | Dòng |
|---|---|---|---|
| `rssbs` | `int[][]` | Lưới ban đầu và các đợt rơi (6.4) | SCC:588 |
| `rwls` | `[[{sbId, crd, sbC}]]` | Ô thắng từng tầng (6.4) | SCC:588 |
| `mX` | số | **Tổng tiền thắng của cả lượt**, đã gồm hệ số `MG.rate` và tiền hũ | SCC:584 |
| `fss` | **số** | Lượt miễn phí **còn lại** sau lượt này (ở 1302 là số, ở 1300 là mảng) | SCC:585 |
| `hFS` | bool | Lượt này **trúng thêm** lượt miễn phí ⇒ màn "Free Spin" | SCC:581, 786 |
| `iJ` | bool | Lượt này nổ hũ ⇒ màn nổ hũ, in `mX` | SCC:582, 824-838 |
| `bw` | bool | Thắng lớn ⇒ màn big win, in `mX`; client bỏ qua khi `hFS` | SCC:583, 808-823 |
| `hMG` | bool | Tiền lượt này **đã nhân** `MG.rate` ⇒ hiện huy hiệu hệ số | SCC:586 |
| `MG` | `{rate}` | Hệ số của lượt miễn phí. `rate = 0` mà `hMG` bật ⇒ **client chia cho 0** | SCC:587 |

- `hMG` bật thì bong bóng từng ký hiệu in `crd / MG.rate` (SCC:395) và nhãn thắng chạy từ `mX / rate` lên `mX` (SCC:701-709, 727-733)
  ⇒ **`crd` và `mX` trên dây đã nhân `rate`**.
- Không có 1306 / 1309 / 1310 ở game này: màn nổ hũ in `mX`, không chờ khung riêng.

**Từ chối** (game đóng, hết tiền, lệnh sai): `{cmd, gid:224, mgs:"…"}` — hình đã dùng ở mục 2.

### 6.4 Lưới, đợt rơi, ô thắng

- `rssbs[k][6 × hàng + cột]`, **hàng 0 = dưới**: ô mới sinh ra được xếp vào các chỉ số CAO của cột, ô sống sót dồn về chỉ số thấp
  (CC2:136-166). 6 cột, 5 hàng, 30 ô.
- `rssbs[0]` = **lưới đầy đủ ban đầu** (CC2:71).
- `rssbs[k]` với `k ≥ 1` = **chỉ các ô MỚI** của đợt rơi thứ `k`, xếp liên tiếp từ chỉ số 0 của mỗi cột: cột `c` đọc
  `rssbs[k][6 × i + c]` với `i = 0, 1, …` đúng bằng số ô vừa bị xoá ở cột đó (CC2:144-152). Phần còn lại không ai đọc; `−1` là ô trống
  (CC2:146-150). Chi tiết lịch sử đọc y hệt (CC2:168-188).
- Vòng lặp: xoá tầng `k` rồi rơi từ `rssbs[k+1]` (CC2:95-114, `s++` trước `dropWinItems(s)`) ⇒ **`rssbs.length = rwls.length + 1`**.
- **Ô thắng bị xoá theo MÃ KÝ HIỆU, không theo vị trí**: `t.indexOf(o.serverID) >= 0` (CC2:120-133). Mọi ô mang mã đó trên cả lưới
  biến mất cùng lúc; ô không trúng chạy hoạt ảnh mờ.
- **Mã 0 (JACKPOT) và 1 (SCATTER) không bao giờ bị xoá**: `removeItem` chỉ chạy hoạt ảnh sáng rồi thôi, `isRemove` vẫn `false`
  (IC:20-23). Mã 2–10 là chín ký hiệu thường.
- `rwls[k]` là danh sách `{sbId: mã ký hiệu, crd: tiền, sbC: số lượng}`.
  🔴 **Mỗi tầng của `rwls` phải có tổng `crd` khác 0**: `moneyItemWin` chỉ nhận tầng có tiền còn `idsItemWin` nhận mọi tầng
  (RC2:53-66, LSCC:65-75), tầng 0 đồng sẽ làm lệch chỉ số và bong bóng tiền hiện sai tầng.
  - Bong bóng bỏ qua `sbId` 0 và 1 (SCC:390-397): thắng SCATTER / JACKPOT chỉ sáng, không in bong bóng.
- `rssbs[0]` client không kiểm độ dài; chỉ đọc đúng 30 ô.

### 6.5 Luật và bảng trả — từ ảnh trợ giúp

Nguồn: `_atlas/popupFAQ.png` khung `Page_1`…`Page_4` (4 trang, PHC). 🔴 `Page_2` và `Page_4` nằm **xoay 90°** trong atlas
(`rotated: true`); lượt khảo sát 15/12 đọc nhầm vì chưa xoay lại. Cách cắt lại: đọc `trimX/trimY/width/height/rotated` trong
`popupFAQ.plist.meta`, cắt vùng `(x, y, x+h, y+w)` khi `rotated`, rồi xoay **ngược chiều kim đồng hồ 90°**.

**Tumble** (trang 1): ký hiệu nào có **số lượng ≥ 8** trên 30 ô thì thắng. Ký hiệu thắng bị huỷ, phần còn lại rơi xuống, ký hiệu mới
rơi từ trên lấp đủ 30 ô. Còn đủ 8 thì lại thắng — **tumble có thể diễn ra vô tận**. Kết thúc khi không ký hiệu nào đạt 8.

**Bảng trả** (trang 2) — 🔴 hệ số nhân với **TỔNG CƯỢC** (`30 × b`), không phải mức cược:

| Ký hiệu | 8 | 9 | 10 | 11 | 12+ |
|---|---|---|---|---|---|
| Ngọc lục bảo (xanh) | ×20 | ×20 | ×50 | ×50 | ×100 |
| Hoa đào (hồng) | ×5 | ×5 | ×20 | ×20 | ×50 |
| Quạt (đỏ) | ×4 | ×4 | ×10 | ×10 | ×30 |
| Đèn lồng (tím) | ×3 | ×3 | ×4 | ×4 | ×24 |
| Pháo (đỏ) | ×2 | ×2 | ×3 | ×3 | ×20 |
| A | ×1.6 | ×1.6 | ×2.4 | ×2.4 | ×16 |
| K | ×1 | ×1 | ×2 | ×2 | ×10 |
| Q | ×0.8 | ×0.8 | ×1.8 | ×1.8 | ×8 |
| J | ×0.5 | ×0.5 | ×1.5 | ×1.5 | ×4 |

**SCATTER** (trang 2, bảng riêng): 4 vật phẩm ×6 · 5 vật phẩm ×10 · 6+ vật phẩm ×200 — cũng nhân **tổng cược**.

**Quay miễn phí** (trang 3): từ **4 SCATTER** trở lên ở bất kỳ vị trí nào ⇒ **10 lượt**. Trong lượt miễn phí **vẫn có tumble**. Trúng
thêm 4/5/6 SCATTER ⇒ **thêm 10 lượt** (retrigger). **Mỗi lượt miễn phí có cơ hội nhân tổng thắng lên ×2 – ×3 – ×4**. Hệ số trả thưởng
của lượt miễn phí nhân với **tổng cược của lượt đã kích hoạt nó**.

**Nổ hũ** (trang 4): từ **4 JACKPOT** trở lên ở bất kỳ vị trí nào ⇒ nổ hũ. **Nổ hũ xảy ra ở cả vòng quay thường lẫn vòng quay miễn phí.**

**Mức cược và hũ khởi điểm** (trang 4) — hũ khởi điểm = `5.000 × b`:

| Mức cược `b` | 100 | 500 | 1.000 | 5.000 | 10.000 |
|---|---|---|---|---|---|
| Tổng cược `30 × b` | 3.000 | 15.000 | 30.000 | 150.000 | 300.000 |
| Hũ khởi điểm | 500.000 | 2.500.000 | 5.000.000 | 25.000.000 | 50.000.000 |

### 6.6 Tiền

- **Tổng cược = `30 × b`**, ghi cứng ở client (SCC:275, 879, 906, 913, 933, 945, 974, 1128). `ls` luôn `[0]`: không phải số dòng.
- Chơi thử dùng **mức cao nhất** `Js[Js.length-1].b` (SCC:906, 910, 933); hũ chơi thử là `5e7` cứng, mỗi lượt cộng `0.02 × b`
  (SCC:907-909) — chỉ hoạt ảnh, không phải dây.
- Dòng hũ sảnh (cmd 10000) của 224: client **chỉ giữ `b ∈ {1000, 5000, 10000}`** (MGD:119), ba nhãn trên ô sảnh. Năm mức vẫn đi đủ
  trong `Js` của 1300 / 1304 — đó mới là nguồn của nút mức cược trong cảnh.

### 6.7 REST

**LSC** `game_id=vgmn_224` (TCLS:53-107). `game_your_bet` là chuỗi JSON, phải chứa chữ `respinSymbols`:

| Ô | Bắt buộc | Dùng làm gì | Dòng |
|---|---|---|---|
| `betlines` | 🔴 có — `.length` đọc **trước** nhánh riêng, và là mẫu số của `game_stake / betlines.length` | không hiện ở Mèo | TCLS:55, 60 |
| `paylines` | có (đọc rồi bị ghi đè) | — | TCLS:59 |
| `respinSymbols` | có | = `rssbs`, lưới từng tầng | TCLS:64 |
| `rwls` | có | ô thắng từng tầng; `isNullOrEmpty` ⇒ `[]` | TCLS:63 |
| `wls` | có | — | TCLS:61 |
| `MG.rate` | khi là lượt miễn phí | huy hiệu hệ số; chỉ đọc khi `game_stake === 0` | TCLS:102-107 |
| `jpWL` | chỉ lượt nổ | nhãn "Nổ Hũ" | TCLS:67-72 |
| `mnrws` | tuỳ | nhãn "Kích Hoạt Bonus Game" | TCLS:73-78 |
| `hFS` / `iFS` | tuỳ | nhãn "Kích Hoạt Free Spin" / "Free Spin" | TCLS:79-90 |

- Cột "Số dòng" của Mèo in `game_stake / 30` = mức cược `b` (TCLS:65).
- **Lượt miễn phí có `game_stake = 0`** (TCLS:99-101) ⇒ cột thắng in `game_winlost` thay vì `game_winlost + game_stake`.
- Chi tiết mở `LSCView_SlotCandy.showDetailRoller(respinSymbols, rwls, phienId, MG.rate)` (TCLS:132-133).

**LSH** `game_id=224` (TCLH:52-75, 113-114). `content` đọc: `gameId` (số 224), `respinSymbols`, `rwls`, `sessionId`, `betting`,
`displayName`, `jackpot`, `iFS`. Không đọc `symbols` / `paylines` / `jpWL` ở nhánh Mèo.

### 6.8 Chỗ client không nói — phía ta chốt

Ba chỗ ảnh luật bỏ trống; lead duyệt cả ba ngày 2026-12-27.

1. **Bảng trọng số các ký hiệu**: ảnh luật chỉ có bảng trả, không có xác suất. Ta tự đặt, đo RTP bằng test (§6.9).
2. **Hệ số ×2/×3/×4 của lượt miễn phí chọn thế nào**: ảnh chỉ nói "có cơ hội". Ta tự đặt phân phối (§6.9).
3. **SCATTER và JACKPOT đếm trên lưới nào**: chúng không bao giờ bị xoá nên số lượng chỉ tăng dần qua các tầng; trang 1 dùng chữ
   "**thu thập**". Chốt: đếm **một lần, trên lưới cuối** sau khi tumble dừng.

### 6.9 Số của ta: trọng số, trần tumble, RTP đo được

Nguồn: `Games.Slots/MeoTaiLoc/MeoTaiLocMachine.cs`, đo bằng `MeoTaiLocRtpTests`.

**Trọng số một ô** (`Cells`, tổng 1.216): JACKPOT 7 · SCATTER 21 · Ngọc 55 · Hoa đào 66 · Quạt 80 · Đèn lồng 96 · Pháo 116 ·
A 142 · K 173 · Q 209 · J 251. Mọi ô của lưới đầu lẫn ô rơi xuống đều rút từ bảng này, độc lập nhau.

**Hệ số lượt miễn phí** (`FreeMultipliers`): ×2 50 % · ×3 35 % · ×4 15 %. Rút **một lần cho cả lượt**, nằm ở **ô cuối** của mảng
`symbols` nên đọc lại ván cũ không cần RNG. Lượt trả tiền thì `crd` và `mX` trên dây **đã nhân sẵn** (SCC:390-397, SCC:434-440).

**Trần tumble `MaxTiers = 16`** (điều kiện lead đặt: chọn trần theo số đo, ghi vào hợp đồng). Ảnh luật nói tumble "vô tận", nhưng
một lượt phải nằm gọn trong một dòng DB và một khung, nên luật thuần dừng ở 16 tầng và **rút lại cả lượt** nếu chạm trần. Đo
5.000.000 lượt trả tiền: tầng sâu nhất chạm **12**, đúng **một** lượt duy nhất; số lượt theo độ sâu
`2864186 · 1407068 · 610862 · 218554 · 62156 · 17084 · 4624 · 1196 · 332 · 85 · 27 · 5 · 1`. Trần 16 do đó chưa bao giờ được chạm
và không bẻ cong RTP.

**RTP đo được** — 5.000.000 lượt trả tiền, hạt giống 20261227 (`MeoTaiLocRtpTests`, `SLOTS_RTP_SPINS` đổi được số lượt):

| Số đo | Giá trị |
|---|---|
| Tổng trả về | **94,904 %** (± 0,187 %, khoảng tin 95 %) |
| Trong đó phần hũ | 2,046 % — 303 lần nổ, 1 trên 17.116 lượt |
| Quay miễn phí | 0,0372 lượt miễn phí / lượt trả tiền — 18.618 lần kích hoạt, 1 trên 279 lượt |

Lead chốt đích 95 %, nhận 94–96 % tính cả quay miễn phí và phần hũ. Bài test ghim khoảng `[94 %, 96 %]` trên 400.000 lượt mặc định
(± 0,655 %) để chạy nhanh; con số 5.000.000 lượt ở trên là lần đo dài, chạy tay.

### 6.10 Cảnh 224 không có người chơi khác, không có khung chat

[ĐO 27/12] Scene `assets/subgames/slotcandy/SlotCandy/MeoTaiLoc.fire` có **179 `cc.Node`**, **không node nào** tên chứa
`chat`/`player`/`user`/`avatar`/`rank`, và cả tệp **0 lần** xuất hiện chuỗi `chat` (không phân biệt hoa thường); `SlotCandyController.ts`
(Hitclub `T677`, Go88 `T676`) cũng không nhắc `chat` dòng nào — mọi kết quả khớp `Player` chỉ là `MusicPlayer` (SCC:9). Một người chơi
một máy: **không làm khách ảo, không làm chat ảo** cho 605 (phiếu 31 bước 4). Chỗ duy nhất hiện tên người khác là bảng nổ hũ /
top thắng của LSH, và đó là "nổ hũ ảo" chung của họ slot — bật cho 605 bằng V862 (mục 6.11).

### 6.11 Trang quản trị (27/12)

"Slot → Chỉnh cầu & cài đặt" (`Platform.Admin/web/src/MiniSlot.tsx`, `docs/THIET-KE-ADMIN-SLOT.md`) nay có **năm** game; 605 là game
thứ năm, sau Mini Poker, Kim Cương, Thần Tài, Tây Du Ký.

| Thứ | Ở 605 |
|---|---|
| Hũ | **năm** hũ (`game.slot_pool`), nhãn mức `100 · 500 · 1K · 5K · 10K` |
| Lưới ép | **6×5 = 30 ô**; `Game.rows` mới (3 ở mọi game, 5 ở 605), `screenOrder` đọc `rows`, CSS `.ms-grid.r6` |
| Ký hiệu | 11 ảnh cắt từ **Spine** `Cat_Symbol` của client (`minislot/SOURCES.md` mục 8) |
| Lưới mẫu | 6 lưới: không trúng · 8 J · 8 Ngọc · 12 Ngọc · 4 Scatter · 4 Jackpot |
| Nổ hũ (ép) | như mọi slot: lệnh không ký hiệu ⇒ `DrawJackpot` rải 4 JACKPOT lên lưới đầu |
| X2 | **không có** (`Game.gamble = false`, khung X2 không dựng) |
| Vòng thưởng | **không có** (`Game.bonus = false` — cờ mới; hai số "Vòng thưởng" không dựng, tiêu đề còn "🎁 Lượt miễn phí") |
| Bot quay hũ | `game.slot_bots`, như mọi slot |
| Nổ hũ ảo | `game.slot_virtual_board`, **bật sẵn bằng V862** (2202/2204 từ V996, 606 từ V871) |
| Auto thua | dòng `605 · Slot lớn (cả lượt miễn phí)` ở **trang Auto thua**, không ở trang này |
| RTP thiết kế | 94,904 % (`SlotParts.tsx`, nguồn `MeoTaiLocRtpTests`) |

🔴 **Lưới ép của 605 là lưới MỞ ĐẦU.** Một lượt là `[lưới | lưới lấp từng tầng | hệ số]`, mà lưới lấp phải khớp **đúng** số ô tầng đó
xoá (mục 6.4) — người vận hành không viết được, và để trang tự rải thì ngẫu nhiên quyết định tiền lại nằm ở trình duyệt. Nên:

- `ISlotMachine` thêm hai thành viên **mặc định**: `AcceptsOrder(laid)` (mặc định `Accepts`) và `Complete(random, laid, free)`
  (mặc định trả nguyên). Mọi game khác không đổi một dòng hành vi.
- `SlotAdmin.OrderAsync` nhận lệnh bằng `AcceptsOrder`; `game.slot_force.symbols` của 605 giữ **30 số**.
- `SpinChooser.Choose` gọi `Complete` **trong giao dịch của lượt quay**, rồi vẫn kiểm `Accepts` trên kết quả như trước.
- `MeoTaiLocMachine.AcceptsOrder`: đúng 30 ô, mỗi ô là ký hiệu của họ (vẫn nhận cả một lượt đầy đủ).
  `MeoTaiLocMachine.Complete`: tumble từ lưới đó bằng RNG của lượt quay; lượt miễn phí rút luôn hệ số ⇒ lượt ép đọc lại y như lượt rút.
- Hệ quả người vận hành thấy: đặt 8 J thì tầng đầu chắc chắn là 8 J, **còn rơi tiếp bao nhiêu tầng nữa là của máy** — đúng luật game.

### 6.12 Ảnh luật ↔ mã (27/12)

Bốn trang `_atlas/popupFAQ.png` (`Page_1`…`Page_4`, `Page_2`/`Page_4` xoay — mục 6.5) đã cắt và đọc lại 27/12. Dưới đây là từng câu
của ảnh và chỗ mã giữ câu đó.

| Trang | Ảnh nói | Mã |
|---|---|---|
| 1 | "Thu thập từ **4** vật phẩm [JACKPOT] trở lên ở bất kì vị trí nào trên **30 ô** sẽ thắng NỔ HŨ" | `MeoTaiLocGrid.SpecialCount = 4`, `Cells = 30`; `MeoTaiLocRead.Pops => JackpotCount >= SpecialCount`, đếm trên **lưới cuối** (mã 0 không bao giờ bị xoá nên bằng mọi ô từng hiện) |
| 1 | "Có từ **4** vật phẩm SCATTER trở lên ở bất kì vị trí nào sẽ nhận được **10** lượt quay miễn phí" | `AwardsFreeSpins => ScatterCount >= SpecialCount`; `FreeSpinsAwarded = 10` |
| 1 | "Bất kì vật phẩm nào có số lượng từ **8** trở lên thì thắng" | `WinningCount = 8`; `TryRead` gom `counts[symbol] >= WinningCount` |
| 1 | "Các vật phẩm thắng sẽ bị hủy, phần còn lại rơi xuống, và sinh ra các vật phẩm khác từ trên rơi xuống lấp đầy 30 ô" | `MeoTaiLocTumble.Fall`: xoá **theo mã**, ô sống sót giữ thứ tự ở đáy cột, lưới lấp đổ từ trên |
| 1 | "Tumble có khả năng diễn ra **vô tận**" · "kết thúc khi không còn vật phẩm nào thỏa điều kiện đạt 8" | Vòng lặp dừng đúng khi không ký hiệu nào đạt 8. "Vô tận" thì **ta đặt trần `MaxTiers = 16`** và rút lại cả lượt nếu chạm — lý do và số đo ở mục 6.9 |
| 2 | Bảng trả 9 ký hiệu × 5 cột (8/9/10/11/12+): Ngọc 20·20·50·50·100 · Hoa đào 5·5·20·20·50 · Quạt 4·4·10·10·30 · Đèn lồng 3·3·4·4·24 · Pháo 2·2·3·3·20 · A 1,6·1,6·2,4·2,4·16 · K 1·1·2·2·10 · Q 0,8·0,8·1,8·1,8·8 · J 0,5·0,5·1,5·1,5·4 | `MeoTaiLocMachine.Rates` — **khớp từng số** (phần vạn: ×20 = 200 000); `MeoTaiLocMachineTests` ghim cả bảng |
| 2 | SCATTER 4 vật ×6 · 5 vật ×10 · 6+ ×200 | `ScatterRates = [60 000, 100 000, 2 000 000]`, `Pays.PayScatter` |
| 2 | "Kết quả tính theo nguyên tắc **đếm số vật phẩm giống nhau trên 30 ô**, từ 8 trở lên là thắng" | Không có dòng: `Lines => TheLine` là **một** dòng rỗng, `Evaluate` đếm trên cả lưới |
| 2 | "Hệ số trên bảng được nhân với **TỔNG CƯỢC** đã chọn" | `Pays.Pay(totalBet, …)` với `totalBet = MeoTaiLocGrid.TotalBet(stake, lines) = 30 × stake` — **khác** Thần Tài và Tây Du Ký, vốn nhân mức cược một dòng |
| 3 | "Trong vòng quay miễn phí vẫn xảy ra Tumble" | Lượt miễn phí dùng chung `Draw`/`Read`: `Draw(random, free: true)` chỉ khác ở hệ số |
| 3 | "Trúng thêm 4, 5, 6 vật phẩm SCATTER sẽ nhận **thêm 10** lượt quay miễn phí" | `Evaluate` trả `FreeSpins = 10` cả khi lượt đó là lượt miễn phí; `SlotSpinStore` cộng dồn: `left = còn lại − 1 + outcome.FreeSpins` |
| 3 | "Mỗi vòng quay miễn phí có cơ hội nhân tổng thắng lên **X2 – X3 – X4**" | `FreeMultipliers` (×2 50 % · ×3 35 % · ×4 15 %, **số của ta** — ảnh không in tỉ lệ, mục 6.9); hệ số nằm ở ô cuối `symbols` |
| 3 | "Hệ số trả thưởng của vòng quay miễn phí sẽ nhân với **tổng cược của vòng quay đã kích hoạt nó**" | `game.slot_free_spin` khoá theo `(player, game, stake)`; lượt miễn phí lấy `lines` của lượt mở và tính `TotalBet` ở **mức cược ấy** |
| 4 | "Là phần thưởng lớn nhất trò chơi" · "Có từ 4 vật phẩm JACKPOT trở lên ở bất kì vị trí nào sẽ thắng NỔ HŨ" | như trang 1 |
| 4 | "NỔ HŨ xảy ra ở **cả vòng quay thường lẫn trong vòng quay miễn phí**" | `Evaluate` không hỏi lượt đó có miễn phí hay không; `SlotSpinStore` quyết toán hũ như nhau cho cả hai |
| 4 | Bảng mức cược / tổng cược / hũ khởi điểm (100→500.000 … 10.000→50.000.000) | `MeoTaiLocGrid.Stakes`, `TotalBet = 30 × stake`, V860 gieo `seed = 5000 × stake` — **khớp cả năm dòng** |

**Không câu nào của ảnh trái với mã.** Hai chỗ ảnh **không nói** và ta tự chốt (trọng số ô, tỉ lệ ×2/×3/×4, trần tumble) đã ghi ở
mục 6.8 và 6.9.

## 7. Slot Ktek: điểm vào

> **Đã khảo sát đủ cả nhóm 2026-12-27:** [`KHAO-SAT-KTEK.md`](KHAO-SAT-KTEK.md) — 14 slot (không phải sáu: mục này đọc trước khi tính
> bốn bản slot v3 và 9831, 9848, 9906), 4 game bàn, ba biến thể của dây, trùng Sunwin, thứ tự dựng. Mục này giữ nguyên làm điểm vào từ
> phía sảnh; chi tiết dây ở tệp kia.

Sáu game Ktek không dùng socket nào của họ Simms (card, mini, TechPlay). Mỗi game có máy chủ riêng theo giao thức Ktek:
- REST đăng nhập;
- socket.io v2;
- thân khung mã hoá XOR.

Đây là một giao thức thứ tư. Nguồn [AGENT]; dòng có [ĐỌC] đã mở lại.

| Bước | Dây | Nguồn |
|---|---|---|
| Sảnh | Ô kiểu `"Ktek"` ⇒ chỉ kiểm mạng (LGLH:126-131). BS ghi token cổng vào `localStorage` `"user_token"`, `"token"` và đặt `iskteckgame` | BS:561-565, 735-737 |
| Cảnh | Bundle `g####` có `LoadingScreen` (`T250/LoadingScreen.js`), tải cảnh bản **L** (bản H chỉ khi URL có `?history`). Mã của game ở thư viện KTek trong mã chính (`T240`, `T241`, `T310`, `T321`); `ktek_slot_core` chỉ có tài nguyên | |
| Cấu hình | `window.dataConfigM`, không có thì `GET origin + "/app-config.json"` ⇒ `API_URL`, `SOCKET_URL` (`T256/loadConfigAsync.js:36-57`; `T583/appConfig.js`) | |
| Đăng nhập | `POST API_URL + "auth/token/login?v=4"`, thân form `token`, `device` (JSON) | `T241/globalNetworkV3.js:37`; `T240/game-network.js:1116-1131` [ĐỌC] |
| Socket | socket.io v2 riêng, chỉ WebSocket, `{url}/?token=&stkn=&sv=v5&env=portal&games=all&ssid=`. Khoá XOR = `socket-info.sId.substring(9,13)`. Khung lên qua sự kiện `"q52"` | `T240/game-network.js:1628-1648, 1885-1893, 2083` [ĐỌC :1885, :2083] |
| Vào bàn, quay | `"client-join-game-request"` `{code, env, token, serviceId:"<gid>", commandId}`; `"client-normal-spin-request"` `{betId, l, betLines?, token, serviceId, commandId}`; `"client-free-spin-request"` | `T321/gameStateSlot.js:48, 62` [ĐỌC], 426-537, 1003-1009 |

| Game | Id sảnh | CL Go88 | Cảnh (GBC) | Mã | `serviceId` |
|---|---|---|---|---|---|
| Cung Hỷ Phát Tài | `kts_9968` | :571 | g9968 | `T531/Director9968.js` | "9968" |
| Ăn Khế Trả Vàng | `kts_9998` | :471 | g9998b | `T523/Director9998b.js` | "9998" |
| Sơn Tinh Thuỷ Tinh | `kts_9999` | :521 | g9999b | `T537/Director9999b.js` | "9999" |
| Tứ Linh | `kts_9991` | :4 | g9991 | `T557/Director9991.js` | "9991" |
| 5 Dragon | `kts_9987` | :546 | g9987 | `T503/Director9987.js` | "9987" |
| The Witcher | `kts_9985` | :56 | g9985 | `T552/Director9985.js` | "9985" |

Phía ta hôm nay:
- Cổng phục vụ `/app-config.json` với `API_URL` `""` và `SOCKET_URL` `[]` (vá client 2, `VA-CLIENT.md` dòng 2).
- ⇒ Cảnh Ktek sẽ POST tới đường dẫn tương đối `auth/token/login?v=4`, mà không ai phục vụ [SUY: chưa đo trên trang].
- Nối Ktek là một máy chủ giao thức mới (socket.io v2 + XOR + REST). Nằm ngoài plan này. 🔴 Câu "mỗi game có máy chủ riêng" ở đầu mục
  **sai**: cả nhóm đi chung MỘT cửa, đúng cửa cc30 mà Xì Dách 7994 đang chạy ([`KHAO-SAT-KTEK.md`](KHAO-SAT-KTEK.md) §2, đo 27/12).

## 8. Hitclub khác gì

Các tệp Thần Tài được so từng dòng sau khi chuẩn hoá `../T###/` [ĐO]:
- trùng hẳn: TTC, X2C, MGC, LSCT, LSHT, PST, SRH, LBC, RC, CC, TCLS, SLC, SLH, JI, MGD, LGLH;
- MCH: 204 ở :95 và :158.

| Điểm | Go88 | Hitclub | Ảnh hưởng dây |
|---|---|---|---|
| Thư mục | TTC, X2C, MGC, LSCT, LSHT ở `T750`; PST ở `T749`; MCH, `WSMiniGamesHandle` ở `T642`; SU ở `T639` | `T751`; `T750`; `T643`; `T640` | không |
| `TableCellLSH.ts` | — | Thêm tiếng bấm nút ở `clickButtonDetail` (khác 3 dòng) | không |
| JN:87 | comment trỏ `docs/cong/go88/VA-CLIENT.md` | trỏ `docs/cong/hitclub/VA-CLIENT.md` | không |
| Ô sảnh `vgs_204` | CL:444-469, `cayHu: true` | CL:464, `cayHu: false` | không (hình ô sảnh) |
| Ô sảnh `vgs_218` | kiểu `"Mini"` | bản bắt để `"Ktek"` (CL:291-294 [ĐỌC]) ⇒ vào cảnh không kiểm socket mini, nên 1300 đầu có thể bị bỏ tới vòng nối lại. **Ta gửi `"Mini"`** từ 27/12 (mục 4) | không còn (một kiểu cho cả hai cổng) |
| `vgmn_224` | CL:908, `new: true` | CL:941, `new: false`, thêm `posY` | không |
| `REFRESH_MONEY` 310 | `As.{vip,gold,chip,safe}` | `As.{vip,gold,safe}` (BS:300-311) [AGENT] | không (đời B dùng 317) |
| cmd 10000 | — | Phát thêm `GetJackpotData` (`T643/WSMiniGamesHandle.ts:151`) [AGENT] | không |
| Ktek | 6 bundle + `ktek_slot_core` | trùng từng byte (`diff -rq`, bỏ `.meta`) [AGENT] | không |

⇒ **Một dây cho cả hai cổng**, như Mini Slot (HDMS §9).

## 9. Câu hỏi mở

1. **Đã sửa** (So luật A, `f5a7b30f`, 15/12; gửi lead cổng cùng gói T0–T4): **bảng dòng của 2204** là bảng client (mục 3.4). Dây không hoán vị
   lid. Câu hỏi gốc: bảng riêng cho 2204, hay hoán lid trên dây?
2. **Đã chốt** (lead cổng 15/12; So luật A `e007a507`): **trần X2 2204 = 3**, khớp client (mục 3.7). Câu hỏi gốc: server để 5 theo
   lưới họ, client dừng ở 3 — giữ 5 hay đổi 3?
   - Bộ hệ số khi ≥ 6 Bonus: **đã chốt** giữ {3,4,5} (So luật A, 15/12; mục 3.6).
3. **Đã chốt** (lead cổng 15/12; THIET-KE mục 5 câu 1): trả lời ở mọi nhánh. **Trả lời 1309 và quy tắc 19.** Trả lời đóng màn X2, nhưng không mang tiền; số dư đi bằng `317` sau COMMIT.
   - Đề xuất: trả `{cmd:1309, gid:204}` sau lần thử thu, ở mọi nhánh: đã thu, không có gì để thu, không rõ / lỗi sau 3 lần thử.
   - Nhánh không rõ / lỗi: tiền vẫn nằm trong ký quỹ của người chơi; lượt quay kế hoặc máy quét 2 phút trả về ví (Q11).
   - Ở nhánh này, popup "chúc mừng" in `crd` đang giữ: là tiền của người chơi, nhưng chưa vào ví. Cần lead chốt.
4. **Nhiều khung trong một trả lời** (1310 rồi 1302).
   - Lối: `ZoneRequest.Reply(IReadOnlyList<JsonArray>)` dùng `SocketConnection.Encode(codec, params JsonArray[])` + `Enqueue`, cả cụm hay
     không gì.
   - Làn Phương ngữ đồng ý seam (15/12), kèm điều kiện: một bài kiểm 1310 tới trước 1302 trên socket thật (plan bước 2).
5. **Đã chốt** (lead cổng 15/12; THIET-KE mục 5 câu 4): luật của Sunwin. **Ngưỡng `bw`.** Như client Sunwin (TT:536 ở client hiện tại;
   HDSL §4 ghi :531, lệch vì vá client #34 và #60a): `mX ≥ 100 ×` cược dòng và không nổ hũ.
6. **Đã chốt** (lead cổng 15/12; THIET-KE mục 5 câu 3): tính lại. **`wls` / `jpWL` của REST.** Tính lại từ `symbols` + `paid_lines` bằng hàm đọc dòng thuần của máy, không thêm cột, không cần V609.
   - `jpWL` = dòng nổ của lượt có `jackpot_won > 0`; mỗi lượt nổ tối đa một lần (Q3).
   - Test kiểm: Σ `wls` = `won + jackpot_won` trên mọi lượt mẫu, tức `mX − bonus_won`. **Sửa 15/12 (bước 4)**: bản trước ghi
     "`won − bonus_won`", sai với cột sổ. Cột `game.slot_spin.won` chỉ là tiền các dòng, không gồm hũ (SSS:345-353). Còn `wls` của dòng nổ
     mang tiền hũ, như dây Sunwin (`BigSlotWires.Lines`, SW:176-177).
7. **Đã chốt** (lead cổng 15/12). **1302 gửi lại** (mục 3.10): như HDMS §10 câu 2. Slot lớn theo đúng quyết định của Mini Slot, không tách riêng.
8. **Tây Du Ký, Bóng Đá, Mèo Tài Lộc**: cần So luật A so luật (bảng trả trong ảnh trợ giúp) trước khi có plan dây.
   - Thứ tự đề xuất: Tây Du Ký (vào được từ sảnh, gần Avenger) → Mèo Tài Lộc (họ máy mới) → Bóng Đá (không vào được từ sảnh).
9. **Ktek**: giao thức thứ tư. Có làm không, và khi nào? Việc của chủ và lead.

## Phụ lục A: lệnh cho khẳng định "không có"

Chạy trong `C:\Hitclubgo88\Client\go88-m1\assets\scripts` (Git Bash), trừ khi ghi khác. Mỗi lệnh kèm một mẫu biết trước có mặt, để chứng minh lệnh nhìn
thấy dữ liệu.

| Khẳng định | Lệnh | Kết quả 15/12 |
|---|---|---|
| `isActiveMiniGame` không bị gán lại | `grep -rn "isActiveMiniGame" --include=*.ts .` | 4 dòng, đều ở MGN (:339 khai báo; :895, :922, :932 đọc) |
| Thần Tài không gửi 1303/1305/1308/1311 | `grep -n "sendAutoPin\|sendFreeSpin\|sendGetPriceEvent" T750/*.ts T749/*.ts` | 0 dòng. Mẫu có mặt: `grep -c "sendBetting(" T750/ThanTaiController.ts` = 2 |
| `sid` không được dùng | `grep -n "sessionID" T750/ThanTaiController.ts` | 3 dòng: :95 khởi tạo, :649 gán, :768 đặt lại |
| Thần Tài không mở bảng xếp hạng | `grep -rn "showPopupXepHangGame" T750 T749` | 0 dòng |
| Server không gửi `listMaintenance` | `grep -rln "listMaintenance" backend/src` (chạy trong worktree backend) | 0 tệp. Mẫu có mặt: `grep -c "comingSoon" backend/src/Platform.Api/Dialects/SimmsJson/Lobby/go88.configLobby.json` > 0 |
| `vgs_205` không có trong sảnh | `grep -n '"vgs_205"' ../_frompack/configLobby.json /h/clients/hitclub/assets/_frompack/configLobby.json` | 0 dòng. Mẫu có mặt: `grep -n '"vgs_218"' …` = Go88 :286, Hitclub :291 |
| Scene Tây Du Ký / Bóng Đá không có thành phần X2 | Python: tìm tiền tố 5 ký tự của uuid `AVGX2Controller.ts.meta` (`a2bd3`) và `SFX2Controller.ts.meta` (`5c155`) trong hai tệp `.fire`; in `_active` của nút `btn_x2` | không thấy uuid; `btn_x2` `_active` = false ở cả hai |
