# Hợp đồng dây — Mini Poker (199) và Kim Cương (202) đời B (Go88, Hitclub)

Ngày: 2026-12-13 · Trạng thái: HIỆN HÀNH — dây Mini Poker và Kim Cương trong client đời B (Go88, Hitclub) và chỗ khác hợp đồng Sunwin;
mục 10 còn câu hỏi chờ lead và chủ.

Mục lục: 1 Phong bì và định tuyến · 2 Lệnh client gửi · 3 Khung server gửi · 4 Nhịp · 5 Kết quả một lần quay · 6 Số dư · 7 REST ·
8 So với Sunwin · 9 Hitclub khác gì · 10 Câu hỏi mở · Phụ lục A: chỗ tài liệu và comment lệch mã · Phụ lục B: các lệnh grep cho khẳng
định "không có"

**Nguồn** (HEAD lúc đọc):
- Go88 `H:\out\go88_moi_PROJECT`, nhánh `cocos-2.4`, HEAD `e50fabe2a`, gốc `assets/scripts/`;
- Hitclub `H:\out\hitclub_PROJECT`, HEAD `a2227eca9`: cùng tệp, chỉ khác số thư mục module (handler socket ở `T643/` thay cho `T642/`),
  chi tiết ở mục 9;
- backend main `a249b448`, gốc `backend/src/`.

Hợp đồng Sunwin cùng họ: `../../HOP-DONG-MINI-SLOT.md` (viết tắt HDMS). Socket mini, đăng nhập, ping/pong và `317` của đời B:
`HOP-DONG-TAI-XIU.md` §1, §5 (viết tắt HDTX) và `HOP-DONG-DANG-NHAP.md` trong thư mục này. Tệp này không lặp lại các phần đó.

Ký hiệu:
- **[AGENT]** — lượt trinh sát chỉ-đọc ngày 2026-12-12/13 mở đúng dòng đó (client đời B hoặc mã của ta);
- **[ĐO]** — phép đo trên tệp (`cmp`, `diff`, đọc toạ độ prefab, đo màu atlas), có nêu cách đo;
- **[TỰ ĐỌC]** — người lập mở lại dòng đó ngày 2026-12-13;
- **[SUY]** — suy luận, chưa kiểm.

Viết tắt — client Go88, dưới `assets/scripts/` (trừ khi ghi khác):

| Viết tắt | Tệp | Viết tắt | Tệp |
|---|---|---|---|
| SRH | `T075/SlotRequestHandle.ts` | MPC | `T093/MinipokerController.ts` |
| SM | `T075/SlotMessage.ts` | MPN | `T092/MiniPokerMinigameNode.ts` |
| MCH | `T642/MessageCardGameHandler.ts` | KCC | `T089/KimCuongController.ts` |
| WMH | `T642/WSMiniGamesHandle.ts` | KCN | `T089/KimCuongMinigameNode.ts` |
| WHB | `T642/WSHandlerBase.ts` | LBK | `T089/LineBgControllerKimCuong.ts` |
| WCH | `T642/WSCardGameHandle.ts` | CDK | `T090/ChonDongKimCuong.ts` |
| CGR | `T642/CardGameCommonRequest.ts` | RC | `T075/RollerController.ts` |
| MGN | `T589/MiniGameNode.ts` | RCM | `T093/RollerControllerMini.ts` |
| MGD | `T606/MiniGameData.ts` | CC | `T073/ColumnController.ts` |
| GPM | `T606/GamePlayManager.ts` | GCS | `T604/GameCardSprite.ts` |
| GCM | `T606/GameConfigManager.ts` | MBC | `T071/MauBinhCheckCard.ts` |
| GHM | `T606/GameHTTPManager.ts` | SLC | `T075/SlotLSCView.ts` |
| BS | `T070/BaseScene.ts` | TLM · TLK · CLK | `T093/TableCellLSCMiniPoker.ts` · `T090/TableCellLSCKimCuong.ts` · `T090/CellLSCKimCuongNew.ts` |
| JC | `T588/JackpotContent.ts` | SLH · TLH | `T074/SlotLSHView.ts` · `T074/TableCellLSH.ts` |
| SU | `T639/StringUtil.ts` | ILK · ILM | `T074/ItemLshKimCuong.ts` · `T074/ItemLshMiniPoker.ts` |
| PXH | `T611/PopupXepHangGame.ts` | CPM | `T641/CommonPrefabsManager.ts` |
| GU | `T024/GameUtils.ts` | | |

Mã của ta, dưới `backend/src/`:

| Viết tắt | Tệp |
|---|---|
| SF | `Platform.Protocol/Slots/SlotFrames.cs` |
| SW | `Platform.GameHost/Games/Slots/SlotWires.cs` |
| SC | `Platform.GameHost/Games/Slots/SlotCommands.cs` |
| SS | `Platform.GameHost/Realtime/SocketSession.cs` |
| ZC | `Platform.GameHost/Realtime/ZoneCommands.cs` |
| SSS | `Platform.Infrastructure/Games/Slots/SlotSpinStore.cs` |
| SHS | `Platform.Infrastructure/Games/Slots/SlotHistoryStore.cs` |
| LBP | `Platform.Infrastructure/Outbox/LedgerBalancePublisher.cs` |
| KAT | `Games.Slots/KimCuong/AnyTwo/KimCuongAnyTwoMachine.cs` |
| KL | `Games.Slots/KimCuong/KimCuongLines.cs` |

## 1. Phong bì và định tuyến

| Hạng mục | Dây | Nguồn |
|---|---|---|
| Socket | Socket mini, zone `"MiniGame"`, chung với Tài Xỉu. URL, đăng nhập, ping (chuỗi `["7","MiniGame","1",N]`), pong: HDTX §1 | SRH:14-16 [AGENT] |
| Khung lên | `[6,"MiniGame","slotMachinePlugin",{cmd, gid, …}]`, gửi bằng `JSON.stringify` (chỉ JSON văn bản) | SRH:20-66, 104-142 [AGENT]; SRH:20-26 [TỰ ĐỌC] |
| Kiểu từng phần tử | `[0]` là **số** 6: `Message.MessageType.ZonePlugin_Type = 6`, enum số (MCH:6-15). Khác Tài Xỉu đời B, nơi type là chuỗi `"6"` (`T096/TaiXiuRequestHandler.ts:20-48`). `[1]` và `[2]` là chuỗi. Mọi ô trong thân (`cmd`, `gid`, `aid`, `b`, phần tử của `ls`) là số JS: hằng số enum (SM:1-14, MCH:98-99), `aid:1` ghi cứng, `b` lấy từ `Js[].b` server gửi hoặc `betArray` số (KCC:50, 53) | [AGENT] |
| Cổng gửi | `WMH.sendData` chỉ gửi khi `isSocketOpen && isSocketLogined`; không thì **bỏ im lặng**, không xếp hàng (WMH:101-110). `isSocketLogined` bật khi trả lời LogIn thành công (WHB:400-401) và khi nhận 10000 hay 1005 (WMH:151) | [AGENT] |
| Khung xuống | `[5,{cmd,…}]` → `onExtensionResponse` → `onReceiveMessage(cmd, frame, body)` (WMH:142-151) → `MGN.onReceiveMessageMiniGame` (MGN:894-911). Hàm này chỉ chạy khi `isActiveMiniGame`; chuyển cmd 1 sang `onErrorMessage`; rồi phát khung cho **mọi** icon (`listIconUIMiniGames`), cho `JackpotsNode`, và qua `cc.director.emit(WS_RECIEVE_MINIGAME_MESSAGE)` (MP/KC không nghe sự kiện này, Phụ lục B) | [AGENT] |
| Icon → controller | MPN:78-82 và KCN:78-82 chuyển nguyên khung cho controller | [AGENT] |
| Lọc game | MP: `n.gid === 199` (MPC:313). KC: `i.gid === 202` (KCC:316). So bằng `===` ⇒ `gid` phải là **số** và là gid **của client**. Khung thiếu `gid` hay sai gid bị bỏ im lặng | [AGENT]; MPC:313 [TỰ ĐỌC] |
| Hai game phân biệt bằng gì | Chỉ bằng `gid`: hai game dùng chung `cmd` 1300, 1302, 1304. MP rẽ theo `n.cmd` (MPC:314); KC rẽ theo tham số `t`, tức cmd (KCC:317) | [AGENT] |

**Phía ta**
- Định tuyến theo (zone, plugin, cmd): `ZoneCommand` (ZC:74-83), `Find` (ZC:325-332). Handler đọc `gid` trong thân rồi tra
  `SlotWires.Of(gid)` (SC:89-93; SW:58-60) [AGENT].
- Type số 6 đi qua bộ đọc hiện tại: `FrameValues.TryInteger` nhận số, chỉ từ chối chuỗi
  (`Platform.GameHost/Realtime/FrameValues.cs:8-29`) [AGENT]. Ping chuỗi vẫn làm đóng socket. Đó là việc của lớp phương ngữ (HDTX §1),
  không riêng slot.
- Lệnh không khai báo (1301, 1303, 10002) chỉ ghi một dòng debug: không trả lời, không đóng socket (SS:340-341, 778-784) [AGENT; SS:778-784 TỰ ĐỌC].
- ⚠ **gid phải ánh xạ hai chiều cho Kim Cương.**
  - Ta coi `gid` trong thân là gid máy (`wire.Machine.GameId == gid`, SW:60 [TỰ ĐỌC]). Khung ra cũng mang gid máy: SF:52, 79, 94, 114, 126,
    và `Js[].gid` của 10000 ở SF:139 [AGENT].
  - `docs/cong/SO-LUAT-NHOM-A.md` §7 (dòng 237-239) chốt: KC đời B chạy máy `KimCuongAnyTwo` dưới một gid **chuẩn** khác 202.
  - Vậy phương ngữ phải ánh xạ cả hai chiều:
    - chiều vào: 202 → gid chuẩn;
    - chiều ra: gid chuẩn → 202, ở 1300, 1302, 1304 và ở `Js[].gid` của 10000. JC:39-46 so `Js[e].gid.toString()` với
      `gameIdJackpot`; MGD:110-135 gom dòng theo `gid`.
  - Thiếu chiều ra ⇒ client bỏ khung ⇒ máy quay mãi.
  - Thiếu chiều vào ⇒ `SlotWires.Of(202)` trả về máy KC **Sunwin** (SW:58; `Platform.GameHost/Games/Slots/KimCuong/Classic/KimCuongClassicWire.cs:12`)
    ⇒ sai luật **im lặng**, vì mã 1–5 khác nghĩa giữa hai bản (mục 5.2).
  - MP 199 không cần ánh xạ vì luật khớp (SO-LUAT §4). [SUY] Lead có thể vẫn muốn cấp gid chuẩn riêng cho đồng bộ.
  - **Đã làm ở bước 1B** (nhánh `portal/mini-genb`, 2026-12-14; mục 10 câu 3 và 5). Các dòng `file:dòng` bên trên vẫn ghim ở
    main `a249b448`; dòng dưới đây ghim ở commit của bước 1B:
    - mỗi phương ngữ đăng ký MỘT bảng dây `SlotWireTable` (SW:61-99): Sunwin giữ nguyên bảy bản dưới mã chuẩn; đời B chỉ có MP 199
      (`MiniPokerSimmsJsonWire`) và KC AnyTwo, client gọi 202, chạy máy 2202 (`KimCuongAnyTwoWire`) — `SocketDialects.cs:35-42`;
    - chiều vào: handler tra `wires.Of(gid)` (SC:98); cổng cấm tra lệnh cấm của mã chuẩn `CanonicalOf` (SC:65, 77) ⇒ admin cấm 2202
      là chặn được 202;
    - chiều ra: `ISlotWire.ClientGameId` (SW:20) ở 1300, 1302, 1304 (`SlotBoard.cs:243`) và ở `Js[].gid` của 10000 (`SlotBoard.cs:27`);
      lỗi của cổng cấm đi bằng `{cmd:1302, gid: ClientOf(…), mgs}` (SC:65);
    - MP giữ 199 (cùng bản, cùng gid); dây đặt tên theo phương ngữ;
    - host Sunwin không phục vụ 2202: không trả lời, không quay, không liệt kê.

## 2. Lệnh client gửi

| cmd | Thân (đúng từng ký tự) | Gửi khi nào | Nguồn | Server hiện tại |
|---|---|---|---|---|
| 1300 `SUBSCRIBE_JACKPOT` | `{cmd:1300, gid}` | Mở cửa sổ (MPN:67, KCN:67). Trong vòng nối lại: 0,5 s sau 1301 (MPC:291-297, KCC:297-303). **Không** gửi sau LogIn, **không** gửi khi đổi mức cược | SRH:20-26 [AGENT] | Khai báo, `Ordered` (SC:63); trả 1300 |
| 1301 `UNSUBSCRIBE_JACKPOT` | `{cmd:1301, gid}` | Đóng cửa sổ (MPC:166; KCC:352). MiniGameNode đóng game (MPN:86-92, KCN:83-89). Trong vòng nối lại: ngay khi socket mở lại (MPC:298-302, KCC:304-308) | SRH:27-33 [AGENT] | Không khai báo ⇒ bỏ qua (SS:778-784) |
| 1302 `SPIN`, MP | `{cmd:1302, aid:1, b, gid:199, ls:[0]}` | Bấm quay, tự quay (MPC:127-151, 191-193) | SRH:34-46 [AGENT] | Khai báo (SC:59-60) |
| 1302 `SPIN`, KC | `{cmd:1302, aid:1, b, gid:202, ls:<listActive>}` | Bấm quay, tự quay (KCC:151-179) | SRH:57-66 [AGENT] | như trên |
| 1302 gửi lại | MP: như trên, `ls:[0]` (MPC:340). KC: `sendBetting(currentBet, currentLine)` ⇒ `ls:[0..19]`, dù người chơi đã chọn ít dòng hơn (KCC:345; `currentLine = 20` ở KCC:49) | Khi trả lời 1300 tới mà máy còn quay và không ở giữa vòng huỷ đăng ký | [AGENT] | Thành một lượt **mới** (mục 4, câu hỏi 2) |
| 1303 `AUTO_SPIN` | MP: `{cmd:1303, b, aid:1, ls:[0], gid:199}`. KC: `{cmd:1303, b, aid:1, ls:<listActive>, gid:202}` | Chỉ khi đóng cửa sổ lúc nút tự quay đang bật. Client tắt nút, gửi 1301 rồi 1303, rồi hiện toast (mục 3.4) (MPC:166, 173-181; KCC:352, 362-370) | SRH:104-116, 125-134 [AGENT] | Không khai báo ⇒ bỏ qua |
| 1305 `CANCEL_AUTO_SPIN` | `{cmd:1305, gid}` | **Không bao giờ**: hai lời gọi duy nhất (MPC:175, KCC:364) đều truyền `true` (Phụ lục B) | SRH:117-123, 135-140 [AGENT] | — |
| 10001 / 10002 (`lobbyPlugin`) | `{cmd:10001}` / `{cmd:10002}` | 10001: sau mỗi LogIn của socket mini (ép, WMH:118-137) và khi sảnh khởi động (`T589/LobbyViewController.ts:820`). 10002: khi logout (WMH:59-61) và khi sảnh bị huỷ (`LobbyViewController.ts:1034`) | WMH:94-117 [AGENT] | 10001 khai báo (SC:64); 10002 bỏ qua |

**Mức cược lấy từ đâu**
- MP:
  - `b = jackpotInfor[currentChoseBet].b` (MPC:310), tức `Js[i].b` server gửi ở 1300 hay 1304.
  - `currentChoseBet` lấy từ 3 nút, customEventData `"0"`/`"1"`/`"2"` (MPC:278-285; `resources/MiniG/MiniPokerGame.prefab:1612,
    1771, 1930`) [AGENT].
  - `jackpotInfor` mặc định `null` (MPC:52) ⇒ chưa có 1300 thì `btPlay` ném TypeError ở MPC:129: không quay được.
- KC:
  - `b = currentBet`, mặc định 100 (KCC:50).
  - Đổi bằng nút → `jackpotInfor[i].b`, chỉ khi `Js` có đúng 3 dòng (KCC:180-189); hoặc bằng `asb` của 1300 (KCC:201-210).
  - Tiền cược của lượt = `b × số dòng` (KCC:162, 174).

**Dòng của KC**: `listActive` là các chỉ số dòng 0..19, tăng dần, từ 1 tới 20 phần tử, mặc định đủ 20 (KCC:95-99). Người chơi chọn
trong popup `ChonDongKimCuong`, ít nhất một dòng (CDK:50-65) [AGENT].

**Server kiểm gì**
- `TryRead`: `b` từ 1 tới `MaxAbsoluteAmount`; `aid == 1`; `ls` là mảng ≤ 27 phần tử, mỗi phần tử 0..26 (SC:118-141) [AGENT].
- Máy kiểm tiếp:
  - MP: `ls == [0]` và `b ∈ {100, 1000, 10000}` (`Games.Slots/MiniPoker/MiniPokerMachine.cs:46, 53`);
  - AnyTwo: `LineGrid.AreLines`, tức ít nhất 1 dòng, không trùng, mỗi dòng < 20 (KAT:52, 56-57; `Games.Slots/SlotMachine.cs:153-157`) [AGENT].

**MP/KC không gửi**: 310 (mục 6), 1306/1309 (X2), 1307 (quay thử), 1308 (quay miễn phí), 1311. Các hàm này chỉ game khác gọi
(SRH:67-103, 142-150; Phụ lục B) [AGENT].

## 3. Khung server gửi mà client xử lý

### 3.1 Mini Poker (MPC:312-347)

| cmd | Ô client đọc | Bắt buộc hay tuỳ chọn; thiếu thì client làm gì | Nguồn |
|---|---|---|---|
| 1300 | `Js`; `as`, `asb`, `asaid` | `Js` bắt buộc, đủ 3 dòng ứng với 3 nút; thiếu thì TypeError lúc quay (MPC:129, 310). `as`/`asb`/`asaid` tuỳ chọn; `asb` null hay undefined thì bỏ luôn `asaid` (MPC:339). `as` truthy, **hoặc** nút tự quay đang bật (MPC:341), ⇒ `updateJackpot` bật tự quay, chọn mức có `Js[o].b === asb` (so `===` ⇒ `asb` phải là số, cùng kiểu với `b`), rồi gọi `btPlay` (MPC:259-271); và `JackpotsNode.mucCuoc = asb.toString()` (MPC:343). Máy đang quay, không ở giữa vòng huỷ ⇒ **gửi lại 1302** (MPC:340) | MPC:334-344 [AGENT] |
| 1304 | `Js` | Như 1300. Nhãn hũ = `Js[currentChoseBet].J` (`toLocaleString`) và bộ đếm (MPC:272-277) | MPC:315-319 [AGENT] |
| 1302 lỗi | `mgs` | `!StringUtil.isNullOrEmpty(mgs)` ⇒ lỗi. `isNullOrEmpty` coi là rỗng: `undefined`, `"undefined"`, `null`, `"null"`, `""`, độ dài 0 (SU:138-140). Lỗi ⇒ popup `mgs` rồi `roller.stop(true)`: dừng máy, giữ kết quả cũ | MPC:321-325 [AGENT] |
| 1302 kết quả | `sbs`, `mX`, `iJ`, `fss`, `sid` | `sbs` **bắt buộc**, 5 mã lá: `roller.setResult(sbs)` (MPC:247), và đọc `sbs[r]` khi `mX != 0` và không nổ hũ (MPC:202-205). `mX` bắt buộc: `0 != mX` quyết định có nhãn hay không. `iJ` tuỳ chọn, truthy = nổ hũ. `sid`: nhãn `"#" + sid` (MPC:330-331); thiếu thì hiện `#undefined`, không lỗi. `fss` được truyền vào nhưng không dùng (tham số `o` của MPC:201) | MPC:326-332 [AGENT] |

### 3.2 Kim Cương (KCC:315-349)

| cmd | Ô client đọc | Bắt buộc hay tuỳ chọn; thiếu thì client làm gì | Nguồn |
|---|---|---|---|
| 1300 | `Js`, `as`, `asb` (không đọc `asaid`) | `asb` null hay undefined ⇒ 0 (KCC:344). Máy đang quay, không ở giữa vòng huỷ ⇒ gửi lại 1302 với 20 dòng (KCC:345). `updateJackpotInfor(Js, as, asb)`: `as` truthy ⇒ bật tự quay, `currentBet = asb`, quay (KCC:201-210) | KCC:341-346 [AGENT] |
| 1304 | `Js` | Nhãn hũ chỉ vẽ khi `Js.length == 3`, lấy `Js[betArray.indexOf(currentBet)].J` (KCC:211-222) ⇒ `Js` phải đúng thứ tự 100, 1.000, 10.000 | KCC:318-320 [AGENT] |
| 1302 lỗi | `mgs` | **Có khoá** `mgs` là lỗi (`"mgs" in i`), kể cả khi giá trị là `null` hay `""`. `stopWithMsg` chỉ chạy khi máy đang quay: popup rồi dừng máy, giữ kết quả cũ (KCC:195-200). ⇒ Khung thành công **không được có khoá `mgs`** | KCC:322-326 [AGENT] |
| 1302 kết quả | `wls`, `mX`, `sbs`, `sid`, `fss`, `hMG`; `MG` và `lsp` tuỳ chọn (kiểm bằng `in`) | Xem danh sách ngay dưới bảng | KCC:327-337, 241-262 [AGENT] |
| 310 | — | Bỏ qua (`case REFRESH_MONEY: break`) | KCC:339-340 [AGENT] |

Các ô của 1302 kết quả (KC):
- `sid` **bắt buộc**. `"#" + o.toString()` (KCC:255-256 [TỰ ĐỌC]) chạy TRƯỚC `setResult` và trước lệnh dừng (KCC:257-261); thiếu `sid` ⇒
  TypeError ⇒ **máy quay mãi**.
- `sbs` bắt buộc, 9 mã. Mã 0 được đổi thành 6 ngay trong mảng (KCC:248-252).
- `wls` bắt buộc là mảng, rỗng cũng được: `LBK.setResult` đọc `t.length` và `t[e].lid + 1` (LBK:63-69). `iJ` trong `wls`
  **không được đọc** (Phụ lục B).
- `mX` hiện thành "+mX" sau khi máy dừng (KCC:223-234).
- `fss` gán vào `freeSpins`, không dùng (KCC:244, 267).
- `hMG`/`MG` gán vào cho `isMinigame()` (KCC:238-240); KC không gọi hàm này (Phụ lục B).
- `lsp` → `checkX2Game` → `x2Data`, không dùng (KCC:263-266).

### 3.3 Khung chung

| cmd | Ô client đọc | Ghi chú | Nguồn |
|---|---|---|---|
| 1 `ERROR_MESSAGE` | `c`, `mgs` | Xem danh sách ngay dưới bảng | MCH:208; MGN:943-968 [AGENT] |
| 10000 `FETCH_TOP_JACKPOTS` | `Js[].{gid, b, aid, J, ae, mpt}` | Xem danh sách ngay dưới bảng | MCH:284; WMH:151; MGD:110-135; JC:39-49 [AGENT] |
| 666, 1310 `WON_JACKPOT` | — | Có trong enum; với MP/KC không ai xử lý (Phụ lục B) | MCH:246; SM:13 [AGENT] |

Khung lỗi cmd 1:
- `mgs` rỗng ⇒ im lặng.
- `"Lỗi khi thực hiện số dư"` được đổi thành `"Bạn không đủ số dư"`.
- `c` là mã TX-MD5, 1005 hay mã live ⇒ đi chỗ riêng.
- Còn lại thì hỏi `checkGameErrorMsg` của từng icon:
  - MP luôn trả `false` (MPN:83-85);
  - KC dùng bản gốc: nếu KC đang được focus thì hiện popup và trả `true` (`T073/BaseUIMinigameNode.ts:71-73`;
    `T073/BaseMinigameController.ts:15-17`).
- Không icon nào nhận ⇒ popup.
- **Không dừng máy** ⇒ lỗi của 1302 phải đi bằng `{cmd:1302, gid, mgs}`.

Khung 10000:
- `Js` không rỗng ⇒ `addListJackPot`: gom dòng theo `gid`, tìm dòng có sẵn theo `b` + `aid`.
- `ae` và `mpt` được chép vào `activeEvent` và `multiple`, nhưng không ai đọc (Phụ lục B).
- `JC` gọi `Js[e].gid.toString()` ⇒ **mỗi dòng phải có `gid`**.
- `Js` rỗng hay thiếu ⇒ client gọi `onUpdateSlotJackPot(e.JsKt)` (ô `JsKt` chưa đọc).
- Nhận 10000 cũng bật `isSocketLogined`.
- Server đời B (Pha 3 C6, 2026-12-14): sau các dòng slot là ba dòng Trên Dưới (`HOP-DONG-TREN-DUOI.md` §6.2) và dòng Tài Xỉu khi hũ bật
  (`HOP-DONG-TAI-XIU.md` §1). Khung Sunwin chỉ có dòng slot, giữ nguyên từng byte.

### 3.4 Chữ client tự hiện (không qua server)

| Chữ | Khi nào | Nguồn |
|---|---|---|
| "Bạn không đủ số dư" | `gold` cục bộ nhỏ hơn tiền cược; client tắt tự quay | MPC:129-134; KCC:162-165 |
| "Mạng không ổn định, xin hãy thử lại sau!" | MP: mạng hay socket mini không mở; hiện sau 5 s chờ | MPC:77, 135-140 |
| "Bạn phải chọn ít nhất 1 dòng." | KC: đóng popup chọn dòng mà không chọn dòng nào | CDK:62 |
| "Mini Poker sẽ tiếp tục tự quay!" (màn dọc) · "Mini Poker sẽ tiếp tục tự quay, Chúc Bạn may mắn!" (màn ngang) | Đóng cửa sổ lúc đang tự quay | MPC:176-180 |
| "Kim Cương sẽ tiếp tục tự quay!" · "Kim Cương sẽ tiếp tục tự quay, Chúc Bạn may mắn!" | như trên | KCC:365-369 |
| "Không thể kết nối đến máy chủ, xin thử lại." | REST lịch sử cược trả `data` null | SLC:87-92 |

### 3.5 Bảng mã lỗi

- Đời B **không có mã lỗi số** cho 1302, chỉ có chữ `mgs` (MPC:321-325 và KCC:322-326 không đọc ô mã nào) [AGENT].
- Chữ ta đang gửi (SC:15-23): `InvalidBet` "Bet không hợp lệ!", `InsufficientFunds` "Số dư không đủ.", `SessionEnded`, `TooFast`,
  `Busy`, `Maintenance`, `OutcomeUnknown` "Chưa rõ kết quả lượt quay, vui lòng xem Lịch Sử Cược." [AGENT].
- `SpinRefused` không nhận chữ rỗng (`ThrowIfNullOrEmpty`, SF:125) ⇒ hợp với cách MP kiểm `mgs` [AGENT].
- Chữ "không đủ số dư" của ta khác chữ client tự hiện ("Bạn không đủ số dư"). Chỉ là câu chữ, không phải dây [SUY: có thể đồng bộ].

## 4. Nhịp

**Mở cửa sổ**
- Tải prefab: MP `MiniG/MiniPokerGame` (`_portrait`), KC `MiniG/KimCuongPopup` (`_portrait`) (MPN:42-46, KCN:42-46).
- Gửi 1300 (MPN:67, KCN:67), rồi chờ trả lời để có `Js`. Client không có hạn chờ. MP chưa có `Js` thì không quay được; KC quay được
  ở mức 100.
- Phía ta: 1300 gặp lỗi DB thì **không trả lời** (SC:301-305) [AGENT]. Với MP, cửa sổ kẹt tới lần mở sau [SUY].

**Quay** (MPC:127-151; KCC:151-179)
- Thứ tự: kiểm `gold` cục bộ (MP kiểm thêm mạng) → `isCanGetREFRESH_MONEY = false` → gửi 1302 → máy quay → `gold -= cược` ngay tại chỗ.
- Máy quay mãi tới khi có lệnh dừng (RC:163-168; CC:131-146, vòng `repeatForever` không có đồng hồ) [AGENT].
- ⇒ 🔴 **Mỗi 1302 phải được trả lời**, bằng kết quả hoặc `{cmd:1302, gid, mgs}`, như Sunwin (HDMS:61).
- Nhánh "20 s trên điện thoại" trong `update()` không bao giờ kích: `currentDateTime` chỉ gán một lần khi tạo đối tượng (MPC:79, 287;
  KCC:92, 293) [AGENT], nên hiệu thời gian luôn là 0 [SUY].

**Nhận kết quả**
- Đặt kết quả rồi dừng máy (MPC:247; KCC:257-261).
- Hoạt cảnh dừng xong ⇒ MP gọi `RollingDoneCallback` (MPC:388-400), KC gọi `onRollDone` (KCC:111-130):
  - hiện nhãn thắng;
  - gọi `refreshMoneyUI()` (mục 6);
  - nếu tự quay đang bật thì quay tiếp sau 0,2 s (không thắng) hoặc 0,75 s (có thắng).

**Nổ hũ**
- MP: panel hiện `mX`, tự đóng sau 10 s. Tự quay chờ panel đóng: `checkAutoPlay` bỏ qua khi `wonJackpot` (MPC:160-164, 194-200,
  247-257).
- KC: **không có hoạt cảnh nổ hũ** (không đọc `iJ`), chỉ hiện "+mX".

**Lỗi khi đang tự quay**
- MP gọi `roller.stop(true)`, KC gọi `stopWithMsg`; cả hai không tắt nút tự quay. Vòng tự quay chạy tiếp sau 0,2 s, mỗi vòng một
  popup. Callback dừng vẫn chạy khi dừng vì lỗi [TỰ ĐỌC 14/12]: đường đi ở mục 6, "Tự lành sau lượt bị từ chối".
- Chỉ phép kiểm `gold` cục bộ mới tắt tự quay.
- Server từ chối dai dẳng (bảo trì; sổ báo không đủ tiền trong khi `gold` cục bộ còn đủ) ⇒ client hỏi lại liên tục. Ngân sách 5 lần
  liền rồi 1 lần mỗi 250 ms (SC:49) vẫn trả lời từng lệnh (`Refuse`, SC:112-115) [AGENT].

**Cập nhật hũ**
- Server đẩy 1304; client không hỏi định kỳ.
- Phía ta: `watch.Follow(gid)` sau 1300 (SC:314); đọc lại hũ 2 s một lần (`docs/THIET-KE-MINI-SLOT.md` §7) nhưng chỉ đẩy 1304 khi số
  tiền **đổi** so với lần đã gửi (`SlotJackpotWatch`, `SlotBoard.cs:79-83`). Không có bỏ theo dõi: 1301 bị bỏ qua nên
  1304 vẫn tới sau khi đóng cửa sổ. Client vẫn nhận và ghi vào `jackpotInfor`; vô hại [SUY].
- Hũ ở sảnh: 10000.

**Đóng cửa sổ**
- Gửi 1301 (thêm 1303 nếu tự quay đang bật) và gọi `refreshMoneyUI()`.
- Máy đang quay thì dừng cột luôn, không chờ kết quả (`stopAllColume`: MPC:168-172; KCC:354-361).

**Mất kết nối và nối lại** (MPC:286-308; KCC:292-314)
1. Socket đóng ⇒ `isResendBet = true`.
2. Socket mở lại ⇒ gửi 1301 ngay.
3. Khung hình kế ⇒ hẹn gửi 1300 sau 0,5 s.
4. Trả lời 1300 tới mà máy còn quay ⇒ gửi lại 1302.

[SUY] `isSocketOpen` bật ngay khi socket mở, trước LogIn (WHB:238-249), mà `sendData` bỏ im lặng khi chưa LogIn (WMH:101-110). Vậy
1301 gần như luôn bị bỏ. 1300 cũng bị bỏ nếu LogIn chưa xong trong 0,5 s ⇒ không có trả lời 1300, không gửi lại 1302, máy quay tới khi
đóng cửa sổ. Server chỉ giúp được bằng cách trả LogIn nhanh.

**Ràng buộc thời gian phía server**: không có hạn cứng. Trả lời càng nhanh máy càng sớm dừng. Không giữ kết quả lại để "khớp hoạt
cảnh": client tự lo phần đó.

## 5. Kết quả một lần quay

### 5.1 Mini Poker

**Mã lá**: `sbs` gồm 5 mã lá 0..51, mỗi cột một lá. Hình và nhãn dùng chung một hàm giải `decodeCard(code, POKER)` (RCM:27-33;
MPC:204; GCS:126-142) [AGENT]:
- `S = code % 4 + 1`: 1 bích "D", 2 chuồn "C", 3 rô "B", 4 cơ "A" (GCS:153-155);
- `N = floor(code / 4) + 1`; `N = 1` đọc là 14, tức Át (GCS:133-135);
- với `POKER`, lá 2 giữ là 2 (GCS:139).
- **Giống Sunwin**: HDMS:105 dùng `BINH`, cho cùng kết quả.

**Tay bài do client TỰ TÍNH** bằng `MauBinhCheckCard.getMark(5 lá)` (MPC:206; `getMark` ở MBC:231-234, các hàm chấm điểm ở MBC:81-230), rồi so ngưỡng (MPC:207-241):

| Điểm | Nhãn |
|---|---|
| > 544 | Thùng Phá Sảnh |
| > 476 | Tứ Quy |
| > 408 | Cù Lũ |
| > 340 | Thùng |
| > 272 | Sảnh |
| > 204 | Xám Cô |
| > 136 | Thú |
| > 68 | "Đôi J+" |
| = 0 | Mậu Thầu |

- Nhãn chỉ hiện khi `mX != 0` và không nổ hũ, dạng `"TÊN +mX"` viết hoa (MPC:242). Điểm trong khoảng (0, 68] không có tên.
- Server không gửi tên tay bài. Sunwin cũng tính ở client (`Client/assets/slot_mnpk/_restored_scripts/r000/MiniPokerGameView.ts:202-213`,
  hàm `getPokerMiniResult`) [AGENT].

**Nổ hũ**: `iJ` truthy; panel hiện `mX`. Vậy `mX` phải là **tổng** tiền trả, kể cả hũ. Ta đang gửi đúng như vậy:
`mX = Paid = Won + BonusWon + JackpotWon` (SSS:48-51) [AGENT].

**Ảnh luật**
- Màn ngang: popup `Help/PopupHelpMiniPoker` (CPM:719, 784), ảnh `resources/Help/luatCHoiMiniPoker.png`.
- Màn dọc: FAQ từ xa, khoá `"miniPoker"` (MPC:366-374). C7b chưa phục vụ khoá này (mục 7.4).
- So luật đã làm ở SO-LUAT §4: KHỚP máy `MiniPoker`.

### 5.2 Kim Cương

**Lưới**: 3 cuộn × 3 hàng.
- `sbs[i]` vào cuộn `i % 3` (RC:259-271; `columnCount 3` ở `resources/MiniG/KimCuongPopup.prefab:10728-10736`).
- Trong mỗi cột, phần tử đầu nằm ở hàng **dưới** (CC:93-108) ⇒ `sbs[hàng*3 + cuộn]`, hàng 0 là hàng dưới. Giống cách ta đánh chỉ số
  (`LineGrid.Cell`; KL:3-8) [AGENT].

**Mã ký hiệu**
- Nguồn: atlas `_atlas/kimcuong.plist`, các khung `icDiamond0..5` và `icDiamondWild`. Prefab đặt `ItemSpriteFramePrefix "icDiamond"`
  và `isCheatName true`, tức đổi "6" thành "Wild" (RC:142-153). Client đổi mã 0 thành 6 (KCC:248-252) ⇒ **0 = Wild**.
- [ĐO] Màu trung bình từng khung, đo bằng PIL trên `kimcuong.png` theo rect trong `.plist`:

  | Mã | Màu trung bình (RGB) | Ký hiệu |
  |---|---|---|
  | 0 / Wild | (194,108,138); `icDiamond0` và `icDiamondWild` cùng rect `{{2,1959},{80,80}}` | Wild |
  | 1 | (217,179,45) | Xu vàng |
  | 2 | (92,159,242) | Lam |
  | 3 | (46,197,138) | Lục |
  | 4 | (159,53,183) | Tím |
  | 5 | (222,46,55) | Đỏ |

- Khớp SO-LUAT §5 và các hằng số ở KAT:15-20.
- **KHÁC Sunwin**: Sunwin có 1 Xanh dương, 2 Đỏ, 3 Cam, 4 Xanh lá, 5 Tím (HDMS:107-111).

**20 đường**
- `LBK:8` (`linesData`) đếm hàng từ **trên**.
- [ĐO] Lật hàng (2 − r) cả 20 đường của client rồi so với `KimCuongLines.Rows` (KL:11-15) bằng một lệnh Python chạy trong bộ nhớ:
  **20/20 khớp, cùng thứ tự**.
- `wls[].lid` là chỉ số đường 0..19; client vẽ đường số `lid + 1` (LBK:63-69).

**Ảnh luật**
- Màn ngang: `Help/PopupHelpKimCuong` (CPM:734, 799), ảnh `resources/Help/luatCHoiKimCuong.png`.
- Màn dọc: FAQ từ xa, khoá `"kimcuong"` (KCC:401-403). C7b chưa phục vụ khoá này (mục 7.4).
- So luật: SO-LUAT §5, máy `KimCuongAnyTwo`.

**Ô lịch sử 9 ký hiệu**: dựng hình `"icDiamond" + s` (CLK:14-27; ILK:33-38).
- [ĐO] Toạ độ trong `_frompack/contentLscNew_cf38feb9.prefab`: `listKc[0..2]` ở y = −75, `[3..5]` ở y = 0, `[6..8]` ở y = +75, mỗi hàng
  trái sang phải ⇒ **cùng thứ tự với `sbs`** (hàng dưới trước). `contentLshPortrait_f376d4af` cũng vậy.
- Mã 0 dùng hình `icDiamond0`, trùng hình Wild.

**Trả lời câu còn treo ở SO-LUAT §7** (dòng 240-241):
- `HistorySymbols = symbols` (KAT:115) là đúng cho đời B.
- Popup lịch sử đời B **không đọc** chữ "Loại" nào cho MP/KC: các ô ở mục 7 không có ô đó. Nhãn "Nổ hũ" của `TableCellLSH` là chữ
  tĩnh trong `_frompack/contentLSH_f019d992.prefab`, và `lbLoai` chỉ được bật/tắt (TLH:56-57, 79-80) [AGENT + ĐO]. ⇒ `Describe` (KAT:113)
  không lên dây đời B.

## 6. Số dư

**Client không bao giờ hỏi số dư cho MP/KC**
- `refreshMoneyUI()` (GPM:1001-1006 [TỰ ĐỌC]) chỉ đặt `isCanGetREFRESH_MONEY = true` rồi **phát lại khung `317` cuối cùng** đã lưu. Không gửi gì
  lên mạng [AGENT].
- `sendRefreshMoney` (310) chỉ chạy khi quay lại tab trên điện thoại và trong màn nạp/rút (CGR:146-154; HDTX §5).

**Client đọc khung số dư thế nào**
- `310` và `317` đọc cùng một thân `As:{vip, gold, chip, safe}` (BS:287-300). Bộ xử lý của socket card trong MiniGameNode
  (MGN:872-885) chỉ nhận `317`.
- `gold`, con số client dùng để chặn cược, **luôn được ghi** (BS:295). Nhãn số dư chỉ vẽ lại khi cờ đang bật (BS:298-299).
- **Chỉ `317`** được lưu làm `refreshMoneyData` để phát lại (WCH:364). `310` không được lưu.

**Khoá nhãn số dư**
- Bấm quay ⇒ cờ tắt (MPC:141; KCC:166).
- Máy dừng ⇒ `refreshMoneyUI()` bật cờ và phát lại `317` cuối (MPC:399; KCC:129).
- Đóng cửa sổ cũng bật cờ (MPC:185; KCC:351).

**Trừ tại chỗ**: client tự trừ `gold -= cược` mỗi lượt (MPC:149; KCC:174) và không bao giờ tự cộng tiền thắng.

⇒ 🔴 **Server phải ĐẨY `[5,{cmd:317, As:{vip, gold, chip, safe}}]` trên socket card sau mỗi lượt quay đã COMMIT**, và sau mọi thay đổi
số dư khác (như HDTX §5). Không đẩy thì:
- (a) `gold` cục bộ trôi xuống theo từng lượt mà không có tiền thắng ⇒ sớm muộn client báo sai "Bạn không đủ số dư" và tắt tự quay;
- (b) nhãn số dư phát lại một `317` cũ, có thể là `317` lúc đăng nhập ⇒ hiện số cũ.

**Đẩy ngay có lộ kết quả không?** Không: nhãn bị khoá từ lúc bấm quay tới lúc máy dừng [AGENT: BS:298 gác bằng cờ]. Lý do Sunwin không đẩy
(LBP:24-26) không áp cho đời B.
- [SUY] Ngoại lệ hiếm: một game khác gọi `refreshMoneyUI()` giữa lúc máy MP/KC đang quay (vd. Tài Xỉu lộ xúc xắc, `T095/TXController.ts:1189`)
  ⇒ nhãn nhảy sớm. Chỉ ảnh hưởng hình.

**Tự lành sau lượt bị từ chối** [TỰ ĐỌC 14/12, Go88 `e50fabe2a`; RC = `T075/RollerController.ts`]
- MP: `mgs` không rỗng ⇒ popup rồi `roller.stop(true)` (MPC:321-324).
  - `RollerControllerMini` kế thừa `stop` của RC, không viết đè (`T093/RollerControllerMini.ts:9`).
  - RC:169-223: cột cuối dừng thì gọi `onRollDone`; không cột nào đang chạy thì gọi thẳng (RC:218-222).
  - `onRollDone` = `RollingDoneCallback` (MPC:85) ⇒ `refreshMoneyUI()` (MPC:399).
- KC: có khoá `mgs` ⇒ `stopWithMsg` (KCC:322-324).
  - Máy đang quay ⇒ popup rồi `btnRollClick(null)` (KCC:195-200) ⇒ `rollerCtrl.stop(…)` (KCC:151-159) ⇒ RC:169-223.
  - `onRollDone` (KCC:111-130) ⇒ `refreshMoneyUI()` (KCC:129).
- `refreshMoneyUI()` phát lại `317` cuối đã lưu (GPM:1001-1006); bộ xử lý ghi lại `gold` (BS:295). Vậy `gold` cục bộ, đã tự trừ cược
  lúc bấm quay, trở về số của `317` cuối — đúng, vì lượt bị từ chối không ghi gì.
- Điều kiện: phải có ít nhất MỘT `317` kể từ lúc đăng nhập.
  - `refreshMoneyData` về null mỗi lần vào màn tải (`T592/LoadingScene.ts:260`), và chỉ `317` được lưu (WCH:364).
  - ⇒ Đăng nhập socket card đời B kết thúc bằng một `317` mang đúng số dư của `100`. Đây là lựa chọn của ta (lead duyệt 14/12;
    `HOP-DONG-DANG-NHAP.md` §4).
- Server KHÔNG đọc lại số dư rồi phát khi từ chối: bên nhận chỉ hiện số dư có `entry_seq` mới hơn (P4.6), nên số đọc lại bằng số cũ
  không bao giờ tới client (lead, 14/12).

**Phía ta**
- Lúc đọc (main `a249b448`): `LedgerBalancePublisher` bỏ hẳn RefKind `SlotSpin`, cho mọi cổng (LBP:43-46); `LobbyPush` đẩy `310`, mà đời
  B không lưu `310` để phát lại.
- Từ C2 (2026-12-14):
  - `LedgerBalancePublisher` chỉ bỏ `SlotSpin` khi `BalancePushPolicy.PushesSlotSpins` tắt. Chính sách chọn ở tầng cổng
    (`WireDialects.BalancePushOf`): đời B bật, Sunwin tắt.
  - `LobbyPush` của host đời B đẩy `317` (phương ngữ, bước 2.2).
  - Đẩy qua outbox, sau COMMIT: lượt mà lệnh không biết kết quả nhưng đã ghi vẫn được đẩy (test PG `SocketGatewayTests.SlotBalances`).

## 7. REST

Ba tuyến, đều **MỚI** so với Sunwin. Sunwin dùng `/gw/sa/?command=fetchSlotMachineHistory|fetchTopSlotMachine|fetchSlotJackpotHistory`
(`Platform.Api/Lobby/LobbyEndpoints.cs:100-102`; `Platform.Api/Lobby/LobbyEndpoints.Slots.cs:10-60`).

Địa chỉ lấy từ cấu hình khởi động (GCM:754) [AGENT]:
- `bet_history_url` → `getSlotsTransactionURL`;
- `jackpot_history_url` → `jackpot_history_url`;
- `dua_top_tx` → `duatopTxURL`.

MP/KC không dùng `top_user_url` (→ `getTopUpDownURL`) vì lối webcc luôn tắt (`HOP-DONG-DANG-NHAP.md:36`), và không dùng `ls_dua_top_tx`
(→ `lsDuatopTxURL`), vốn chỉ có trong giao diện đua top. Header `X-FG-ID` chỉ được thêm khi URL khớp `fgIDConfig.pathInternals` của cấu
hình từ xa (`T606/FgIDConfigManager.ts:22-32`).

### 7.1 Lịch sử cược (nút LSC)

**Gọi**: `GET {bet_history_url}/?from=<(trang−1)×N>&size=<N>&game_id=vgmn_199|vgmn_202`, header `X-TOKEN: <session_id>` (SLC:57-76;
GHM:139-173, header ở GHM:169).
- `vgmn_199`/`vgmn_202` lấy từ MCH:143-144. MP gọi ở MPC:353-365, KC ở KCC:379-418.
- `JSON.parse` không bọc `try` (GHM:139-173) ⇒ trả về không phải JSON thì hỏng.

**N** [ĐO, đọc `numItemPerPage` trong prefab]:

| Game | Màn ngang | Màn dọc |
|---|---|---|
| MP | 6 (`_frompack/LSCMiniPoker_eaa31605`) | 6 (`29f3a435`) |
| KC | 4 (`KimCuongLSCView_83ee9fbe`) | 5 (`38a94f1f`) |

**Trả về**: `{data:[{_source:{…}, result?}], total}`.
- `data` null hay undefined ⇒ báo "Không thể kết nối đến máy chủ, xin thử lại." (SLC:85-92).
- `total` dùng để tính số trang (SLC:104-107).
- Client chép mọi ô của `_source`, thêm `sessionId = _source.id`, và tự đặt `symbols: []`, `payoutLines: []` (SLC:111-125).

**Ô của `_source` mà ô bảng đọc**:

| Ô | Kiểu, cách đọc | Nguồn |
|---|---|---|
| `id` | Mã phiên, hiện ở cột phiên | SLC:114; TLM:39; TLK:30 |
| `created_time_ts` | `new Date(x)` ⇒ epoch **mili giây** hoặc chuỗi ISO [SUY: epoch giây sẽ ra năm 1970] | TLM:39; TLK:30; GU:900-905 |
| `game_stake` | Tổng cược của lượt (với KC là mức × số dòng [SUY]) | TLM:39; TLK:30 |
| `game_winlost` | > 0 màu xanh có "+", < 0 màu đỏ, = 0 hiện "Hoà". KC ghi thêm "Thắng"/"Thua"/"Hoà" ở cột dòng | TLM:39; TLK:30 |
| `game_your_bet` | **CHUỖI** JSON có `symbols`: MP đúng 5 mã lá, KC đúng 9 mã. `JSON.parse` không `try` ⇒ không phải JSON thì hỏng ô | TLM:39-52; CLK:14-27 |
| `amount_after` | Tuỳ chọn (kiểm bằng `hasOwnProperty`) | TLM:39; TLK:30 |
| `game_ticket_status` | Tuỳ chọn. KC: `Win`/`Lose`/`Draw` giữ nguyên; `Opened`/`Running`/`BET` ⇒ "Chưa Có Kết Quả"; `Cancel`/`REFUND` ⇒ "Huỷ"; chữ khác hiện nguyên. MP chỉ hiện ô này khi thiếu `game_your_bet` | TLK:30-51; TLM:53-57 |
| `game_name` | KC, tuỳ chọn | TLK:53-55 |

- `created_time` chỉ được chép sang `createdTime` (SLC:119); hai ô bảng MP/KC không đọc.
- `result` không dùng cho MP/KC.
- Lỗi của Go88: màn dọc KC in chữ `false` giữa ngày và giờ (`convertTimeToString(…, false)`, TLK:30). Hitclub đã sửa thành `" "`.

**Dùng lại**: `SlotHistoryStore.ReadHistoryAsync(player, game, limit, skip)` (SHS:29-47) khớp `size`/`from` [SUY]. Chỉ phải viết lớp vỏ
mới. Tuyến này dùng chung URL với lịch sử Tài Xỉu đời B (`game_id=vgmn_100`, HDTX §6) ⇒ có lẽ là một endpoint rẽ theo `game_id` [SUY].

**Đã làm (Pha 3 C7a, 2026-12-14).** `GET /api/history/bets/?from=&size=&game_id=vgmn_199|vgmn_202` (khoá profile `bet_history_url`). Mã:
`SimmsJsonRest.History.cs`, đọc bằng `SlotHistoryStore.ReadHistoryAsync`. Trả lời câu 6 (mục 10):
- `vgmn_202` đọc máy `KimCuongAnyTwo`, 2202 (mục 1). Không có tên nào dẫn tới máy Kim Cương của Sunwin.
- Mỗi dòng một lượt quay của chủ `X-TOKEN`, mới nhất trước. `total` = mọi lượt của người đó ở game đó.
- `_source`:
  - `id` = id lượt (cùng `sid` của 1302);
  - `created_time_ts` = epoch **mili giây**;
  - `game_stake` = tiền rời ví (KC = mức × số dòng; lượt miễn phí = 0);
  - `game_winlost` = **ròng**: mọi khoản lượt trả (dòng, thưởng, hũ) − `game_stake`;
  - `game_ticket_status` = Win / Lose / Draw theo dấu của `game_winlost`;
  - `game_your_bet` = chuỗi JSON `{"symbols":[…]}`, đúng ký hiệu của 1302 (MP 5 mã lá, KC 9 mã đời B).
- Không gửi `amount_after`, `game_name`, `created_time` (ô bảng không đọc), `result`.

### 7.2 Lịch sử nổ hũ (nút LSH)

**Gọi**: `GET {jackpot_history_url}?game_id=199|202&offset=<(trang−1)×N>&limit=<N>` (SLH:34-50).
- `game_id` là gid **số**, khác LSC dùng chuỗi `vgmn_…`.
- **Không** có token: `sendGetHttpRequest` với `n = false` (GHM:15-57).

**N** [ĐO]: màn ngang `resources/Slots/LSHView.prefab`, 6 dòng, dùng chung cho MP và KC; màn dọc `LSHView_KimCuongPortrait` 5,
`LSHView_MiniPokerPortrait` 5.

**Trả về**: `{data:[…], total}` (SLH:56-75). Mỗi dòng (TLH:37-84; ILK:17-40; ILM:25-40):
- `timestamp`, đọc bằng `new Date`;
- `content.displayName`;
- `content.betting`;
- `content.jackpot`; rỗng thì dùng `content.jackpotCredit`; cả hai rỗng thì hiện "-". Phép kiểm là `isNullOrEmpty`, nên số 0 vẫn hiện;
- `content.gameId`: chỉ để bật nút chi tiết cho Thần Tài, Football, Tây Du Ký, Mèo Tài Lộc (không phải MP/KC);
- màn dọc thêm `content.sessionId` và `content.symbols`. `symbols` là **mảng** số (không phải chuỗi): MP 5 mã lá, KC 9 mã.

**Dùng lại**: `ReadPopsAsync` (SHS:92) [SUY].

**Đã làm (Pha 3 C7b, 2026-12-14).** `GET /api/history/jackpots?game_id=199|202&offset=&limit=` (khoá profile `jackpot_history_url`), không
token. Mã: `SimmsJsonRest.Boards.cs`.
- Đọc bằng `SlotHistoryStore.ReadPopLinesAsync`: phần đọc dòng của `ReadPopsAsync` Sunwin, tách ra để hai bên chạy CÙNG một câu SQL
  (`slot_spin` + `slot_pop_kept`, V509). Câu SQL chỉ thêm cột `pop.id`; Sunwin vẫn tự đổi dòng sang chữ mô tả như cũ.
- `game_id` là số client gửi: 199 đọc máy MP, 202 đọc máy `KimCuongAnyTwo` 2202. Số khác (kể cả 2202, `vgmn_199`, rỗng) ⇒ trang rỗng
  `total` 0.
- Mỗi dòng `{timestamp, content:{displayName, betting, jackpot, gameId, sessionId, symbols}}`:
  - `timestamp` = `created_at` của lượt, epoch mili giây;
  - `displayName` = tên hiển thị. 🔴 Tuyến này không có token, ai cũng đọc được, nên không bao giờ có tên đăng nhập. Bài kiểm soát
    từng byte của câu trả lời;
  - `betting` = mức; `jackpot` = tiền hũ của lượt; `gameId` = số client hỏi (199 hay 202, không phải 2202); `sessionId` = id lượt (cùng
    `sid` của 1302);
  - `symbols` = mảng số, qua `HistorySymbols` của máy (MP 5 mã lá, KC 9 mã đời B), như ô lịch sử cược 7.1.
- `limit` kẹp 1..13 (mặc định 6; màn dọc Trên Dưới hỏi 13), `offset` kẹp 0..1.000.000.
- **Từ 26/12 có lần nổ của người ảo** (chat 13; chủ yêu cầu), trộn với lần nổ thật theo giờ, `total` tính cả hai:
  - `SlotHistoryStore.ReadShownPopLinesAsync` trộn `SlotVirtualBoards`. Dòng ảo đủ mọi ô: `symbols` là lưới nổ hũ rút từ luật của máy,
    `sessionId` là một số riêng của lần nổ.
  - Công tắc: ô "Lịch sử nổ hũ ảo" của từng game ở trang admin Mini Slot (`game.slot_virtual_board`; V996 bật 2202 và 2204).
  - Người nổ hôm nay luôn đứng trên bảng xếp hạng cùng ngày, số thắng không dưới tiền hũ đó (`CrowdTopDay.With`).
  - Chỉ hiển thị: không dòng DB, hũ thật không trừ.

### 7.3 Xếp hạng (nút Rank)

**Gọi**: `POST {dua_top_tx}?type=turnover&from=0&size=20&gid=vgmn_199|vgmn_202`. Thân là chuỗi `"{}"`; header `X-TOKEN` và
`Content-Type: application/json` (PXH:409-494; GHM:174-240, token gửi khi `h = true`, giá trị mặc định).
- MP/KC không nằm trong `isEnableChooseType` (PXH:361-363), và `isEnableChooseDate` trả false (PXH:358-360) ⇒ luôn đi nhánh này. Không có
  tab hũ, không chọn ngày.

**Trả về**
- Có `event` ⇒ giao diện "đua top" (PXH:475-485; đọc `event.content`).
- Không có `event` ⇒ `showRank` (PXH:755-835):
  - `data[]`, mỗi dòng: `fullname` (rỗng thì dùng `username`); `game_winlost` (có `total` thì `total` đè vào); `uid` (so với `userID`
    để tô dòng của chính mình, `T611/ItemPoint.ts:27-28`); `username`;
  - dòng có `game_winlost` < 0 hay thiếu bị bỏ;
  - `date`/`next`/`prev` tuỳ chọn, chỉ dùng khi có đủ cả ba;
  - danh sách rỗng ⇒ "Chưa có lịch sử thắng" hoặc "Chưa có lịch sử nổ hũ".

**Khác Sunwin**: Sunwin xếp hạng **theo từng lượt** (`ReadTopAsync`, SHS:75); đời B hiện bảng **theo người** (`fullname`, `uid`) [SUY]
⇒ cần chốt (câu hỏi 7).

**Đã làm (Pha 3 C7b, 2026-12-14).** `POST /api/history/top?type=turnover&from=0&size=20&gid=vgmn_199|vgmn_202` (khoá profile `dua_top_tx`),
có `X-TOKEN`. Mã: `SimmsJsonRest.Boards.cs`; Trên Dưới dùng cùng đường (`HOP-DONG-TREN-DUOI.md` §7).
- Mỗi người một dòng: thắng **ròng** trong **ngày nghiệp vụ** hôm nay (mọi khoản lượt trả, trừ tiền rời ví; lượt miễn phí không rời ví
  đồng nào). Chỉ ròng > 0; nhiều nhất trước, hoà thì id người chơi nhỏ trước; tối đa `size` dòng (kẹp 1..20).
- Ngày nghiệp vụ: `BusinessCalendar.StartOf(ngày)` tới `StartOf(ngày + 1)`, múi `Asia/Ho_Chi_Minh` (`CLAUDE.md` quy tắc 14). Hai mốc tính
  trong C#, truyền vào SQL; SQL không dùng đồng hồ của DB. Lọc `created_at` qua `ix_slot_spin_created` (V171), kèm `game_id`.
- Mỗi dòng `{uid, username, fullname, game_winlost}`:
  - `uid` = id người chơi dạng chữ, như `uid` lúc đăng nhập, để client tô dòng của chính mình (`T611/ItemPoint.ts:28`);
  - `username` = `fullname` = **tên hiển thị**. 🔴 Không bao giờ là tên đăng nhập; bài kiểm soát từng byte;
  - `game_winlost` = ròng.
- Không gửi `event` (giao diện đua top), `date`/`next`/`prev` (chọn ngày). `from` không đọc: client luôn gửi 0 (PXH:461).
- Không có phiên ⇒ 401, không có `data`. Client đi `showRank` với `data` rỗng: hiện "Chưa có lịch sử thắng" (PXH:813-829); mọi nút ngày
  nằm trong nút `DateTimeInfo` đang ẩn ở cả hai prefab, nên không vỡ.
- Từ 26/12 bảng có cả người ảo của game (`../../THIET-KE-QUAN-LY-BOT.md` §16.4), và cùng tuyến phục vụ thêm mười game bài
  (`vgcg_1, 2, 4, 5, 6, 7, 8, 11, 15, 18`): ròng của người thật trên các ván kết thúc trong ngày (`NetWinnersStore`), không có bot.
- `gid` khác ⇒ `data` rỗng.

### 7.4 Luật chơi màn dọc (FAQ từ xa)

Màn dọc MP và KC mở `showPopupFAQRemote("miniPoker" | "kimcuong")` (MPC:366-374; KCC:401-403). Cấu hình nằm ở
`popupFAQRemoteConfig[khoá]` (`T641/CommonPrefabsManager.ts:1973-2009`); popup `T616/PopupFAQRemote.ts` tải ảnh `url + URLs[i]` (màn dọc
dùng `URLsPortrait` nếu mảng đó không rỗng).

**Đối chiếu ảnh luật có sẵn trong client với luật thuần** (điều kiện của lead cổng: lệch một chỗ là bỏ khoá):
- MP (`resources/Help/luatCHoiMiniPoker.png`): mọi con số khớp `MiniPokerMachine`. Hệ số 2,5 / 5 / 8 / 13 / 20 / 50 / 150 / 1000 lần mức;
  thùng phá sảnh J ⇒ nổ hũ; mức 100 / 1.000 / 10.000. Một câu chữ không khớp hẳn: "Bảng xếp hạng: Liệt kê thành tích nổ hũ và thắng
  lớn của người chơi", trong khi bảng của ta (7.3) xếp theo thắng ròng trong ngày của từng người. Câu này không phải con số, nên không
  tính là lệch (lead cổng, 14/12).
- KC (`resources/Help/luatCHoiKimCuong.png`): khớp máy `KimCuongAnyTwo` (lead cổng đã duyệt).

**Không phục vụ ảnh (lead cổng chọn, 14/12).** Profile giữ `popupFAQRemoteConfig: {}`; nút luật màn dọc hiện popup có sẵn "Không thể kết
nối đến máy chủ. Xin Thử lại!" (vá client 13). Lý do [ĐO trên prefab, chưa chạy Preview]:
- `resources/PopupFAQ/PopupFAQRemote_portrait.prefab`, giống hệt nhau ở hai client: vùng xem 614×1161, `contentImage` để sizeMode RAW,
  ScrollView `horizontal: false`;
- hai ảnh luật rộng 1195×671 ⇒ chỉ hiện khúc giữa rộng 614 px, hai bên mất mỗi bên khoảng 290 px, không cuộn ngang được;
- cắt ảnh thành hai nửa rồi xếp dọc (`isStackImages`) là tự chế byte; KC lại không có đường cắt sạch (chữ "tạo thành" chạy tới
  x ≈ 603, hàng xu WILD bắt đầu ở x ≈ 578).

**Đã làm** (phát hành 17/12; đoạn này là đề xuất lúc đó): vá client để màn dọc của MP, KC và Trên Dưới mở popup ảnh có sẵn
(`showPopupHelpImage`) như màn ngang. Lead cổng sẽ nhờ làn Client đo xem prefab ảnh ngang hiện ở màn dọc ra sao rồi mới đưa chủ.

**Đo sau (TX MD5 M6, 15/12):** dù có phục vụ ảnh, hai bản client đời B đang chạy cũng không vẽ được ảnh FAQ từ xa nào:
`PopupFAQRemote.fetchImg` đọc `getContent`, mà Cocos 2.4.15 không có ⇒ TypeError, khung rỗng. Vá FAQ-1 đã phát hành 26/12 ở hai cổng
(`HOP-DONG-TAI-XIU-MD5.md` §11 mục 3).

## 8. So với Sunwin

| # | Mục | Sunwin | Đời B | Kết luận |
|---|---|---|---|---|
| 1 | Mã hoá | MessagePack và JSON (HDMS:16) | Chỉ JSON (WHB:419; HDTX §1) | KHÁC (lớp socket; thân khung không đổi) |
| 2 | Khung lên | `[6,"MiniGame","slotMachinePlugin",{…}]` (SF:8-9) | Như vậy, type là số 6 (SRH:21; MCH:12) | GIỐNG |
| 3 | Lọc khung ở client | Theo `gid` ở mọi khung 1300–1399 (HDMS:15) | `gid ===` trong từng controller (MPC:313; KCC:316) | GIỐNG |
| 4 | gid | 199, 202 là gid máy (`MiniPokerMachine.cs:9`; SW:58) | 199 cùng máy; 202 phải chạy `KimCuongAnyTwo` dưới gid chuẩn khác (SO-LUAT:237-239) | MP GIỐNG · KC KHÁC (ánh xạ hai chiều, mục 1) |
| 5 | Khi nào gửi 1300 | Mở game, đổi mức, sau LogIn (HDMS:24) | Mở cửa sổ và trong vòng nối lại (MPN:67; KCN:67; MPC:291-297) | KHÁC (server không phải làm thêm gì) |
| 6 | Thân 1300 | `{cmd, gid, Js:[{J, aid, b}]}` (SF:46-73) | Đọc `Js[].b`, `Js[].J`; MP đọc thêm `as`/`asb`/`asaid`, KC `as`/`asb` (MPC:334-344; KCC:341-346) | GIỐNG cho thân hiện có; `as…` MỚI, chỉ cần khi làm 1303 |
| 7 | `Js` | Đủ 3 mức (HDMS:40) | MP đánh chỉ số 0..2; KC đòi đúng 3 dòng theo thứ tự `betArray` (KCC:183, 212, 221) | GIỐNG (`SlotPoolReader.cs:28` `ORDER BY p.game_id, p.stake`) |
| 8 | 1301 | Không ai gửi (HDMS:25; SC:34) | Gửi khi đóng cửa sổ và khi nối lại (MPC:166; KCC:352) | MỚI (đang bị bỏ qua, vô hại: SS:778-784) |
| 9 | 1302 lên | `{cmd, b, aid, ls, gid}` (HDMS:48) | Giống; MP `ls:[0]`, KC `ls` = các dòng đã chọn (SRH:34-66) | GIỐNG |
| 10 | 1302 MP trả về | `{cmd, gid, aid, mX, sbs, iJ}` (SF:90-99); client Sunwin không đọc `sid` (`MiniPokerGameView.ts:259-268`) | Đọc `sbs, mX, iJ, fss, sid` (MPC:326-332) | KHÁC: thiếu `sid` ⇒ hiện "#undefined" |
| 11 | 1302 KC trả về | `{cmd, gid, aid, mX, sbs, wls:[{lid, iJ}]}` (SF:102-120) | Đọc `wls, mX, sbs, sid, fss, hMG` (thêm `MG`, `lsp`); `sid` bắt buộc (KCC:255) | KHÁC: **thiếu `sid` ⇒ máy quay mãi** |
| 12 | `iJ` của KC | `iJ == 1` ⇒ hiện nổ hũ (HDMS:58) | Không đọc (Phụ lục B) | KHÁC (chỉ hình; vẫn gửi được) |
| 13 | 1302 lỗi | `{cmd:1302, gid, mgs}` (SF:123-127) | MP: `!isNullOrEmpty(mgs)` (MPC:321). KC: `"mgs" in` (KCC:322) | GIỐNG (`SpinRefused` không cho chữ rỗng; khung thành công không có khoá `mgs`) |
| 14 | Lỗi cmd 1 | `{mgs}` (HDTX:268) | `{c, mgs}`, không dừng máy (MGN:943-968) | KHÁC (không dùng cho 1302) |
| 15 | Tự quay | Vòng 1302 ở client; không có 1303/1305 (HDMS:27) | Vòng 1302 ở client, **thêm** 1303 khi đóng cửa sổ (MPC:173-181; KCC:362-370); 1305 không bao giờ gửi | MỚI (cần quyết) |
| 16 | 1304 | `{cmd, gid, Js}` (SF:76-80) | Đọc `Js` (MPC:315-319; KCC:318-320) | GIỐNG |
| 17 | 10001 / 10000 | SC:64; SF:83-87 | 10001 sau LogIn (WMH:118-137); 10000 đọc `gid, b, aid, J`, bỏ `ae`, `mpt` (MGD:110-135; JC:39-49) | GIỐNG (cần ánh xạ gid KC) |
| 18 | 10002 | Không ai gửi (HDMS:31) | Gửi khi logout và khi sảnh bị huỷ (WMH:59-61; `LobbyViewController.ts:1034`) | MỚI (bỏ qua được) |
| 19 | Số dư sau lượt | Client gửi 310 khi máy dừng; server không đẩy (HDMS:62; LBP:24-26, 43-46) | Client không gửi; nhãn khoá tới khi máy dừng rồi phát lại `317` cuối (GPM:1001-1006; BS:287-300; WCH:364) | **KHÁC LỚN**: server phải đẩy `317` trên socket card sau mỗi lượt |
| 20 | Mã lá MP | `S = code%4+1`, `N = floor(code/4)+1`, Át = 14 (HDMS:105) | Giống (GCS:126-142; RCM:27-33) | GIỐNG |
| 21 | Tên tay bài MP | Client tự tính (`MiniPokerGameView.ts:202-213`) | Client tự tính (MPC:206-242) | GIỐNG (server không gửi) |
| 22 | Lưới KC | `sbs[hàng*3 + cuộn]` (HDMS:107) | Như vậy, hàng 0 là hàng dưới (RC:259-271; CC:93-108) | GIỐNG |
| 23 | Mã ký hiệu KC | 1 Xanh dương … 5 Tím (HDMS:111) | 1 Xu, 2 Lam, 3 Lục, 4 Tím, 5 Đỏ [ĐO] | KHÁC (máy AnyTwo đã có, KAT:15-20) |
| 24 | 20 đường KC | `KimCuong_SlotMachineCmp.ts:162` (dẫn ở KL:5) | `LBK:8`, lật hàng 2 − r [ĐO 20/20] | GIỐNG (cùng `KimCuongLines`) |
| 25 | Lịch sử cược | `/gw/sa?command=fetchSlotMachineHistory` (`LobbyEndpoints.cs:100`) | `GET {bet_history_url}`, dạng `_source` (SLC:57-129) | MỚI (vỏ mới, kho cũ) |
| 26 | Xếp hạng | `fetchTopSlotMachine`, theo lượt (`LobbyEndpoints.cs:101`) | `POST {dua_top_tx}`, theo người [SUY] (PXH:409-494, 755-835) | MỚI (C7b: ròng trong ngày nghiệp vụ, mục 7.3) |
| 27 | Lịch sử nổ hũ | `fetchSlotJackpotHistory` (`LobbyEndpoints.cs:102`) | `GET {jackpot_history_url}?game_id=<số>`, không token (SLH:34-50) | MỚI (C7b, cùng câu SQL với Sunwin, mục 7.2) |

**Ước lượng** [SUY: theo số chỗ phải chạm, chưa đếm dòng]

**Dùng lại nguyên** — ước chừng ≥ 80 % mã chạy một lượt quay:
- máy `MiniPokerMachine` và `KimCuongAnyTwoMachine` (đã viết; AnyTwo chỉ cần đăng ký);
- toàn bộ đường tiền của lượt quay: `SlotSpinStore`, khoá chống trùng do server sinh và thử lại cùng khoá (SC:184, 193-236), quỹ hũ,
  `SlotBoard` và bơm 1304, ngân sách lệnh;
- định tuyến và bộ đọc `TryRead`;
- thân khung 1300, 1304, 10000, 1302 (chỉ thêm `sid`) và 1302 lỗi;
- các truy vấn của `SlotHistoryStore`.

**Phải viết riêng cho đời B**, xếp theo rủi ro:
1. Ánh xạ gid hai chiều cho KC, và bảng wire theo cổng thay cho `SlotWires.All` tĩnh (SW:58). Nhỏ đến vừa; đụng seam chung
   (CLAUDE.md §9).
2. Thêm `sid` vào 1302 thành công, lấy từ `SlotSpinTaken.SpinId` (SSS:48). Nhỏ. Thêm cho mọi cổng hay chỉ ở wire đời B: câu hỏi 3.
3. Chính sách đẩy `317` theo cổng, gỡ luật "bỏ `SlotSpin`" khỏi LBP cho đời B. Vừa; làm chung với Tài Xỉu đời B.
4. Ba tuyến REST mới (7.1–7.3), là lớp vỏ trên `SlotHistoryStore`. Vừa; 7.1 chung URL với Tài Xỉu.
5. 1301: tuỳ chọn, để bỏ theo dõi 1304.
6. 1303 cùng `as`/`asb`/`asaid`, nếu chủ chọn làm tự quay phía server. **Lớn**: một vòng quay chạy ở server, có đường tiền, điều kiện
   dừng, khoá theo người chơi.
7. Gieo quỹ hũ cho gid của AnyTwo, đủ 3 mức, trong DB của từng cổng. Nhỏ.

## 9. Hitclub khác gì

**Cách so**
- Mỗi cặp tệp chạy `cmp` trước. Khác thì chuẩn hoá số thư mục module bằng `sed -E 's|T[0-9]{3}|T###|g'` ở cả hai bên, rồi `diff` qua
  process substitution (không tạo tệp).
- Đã tránh bẫy `sed -E 's#/T[0-9]+/#/T#/#g'`, vốn hỏng im lặng.

**Dòng chứng minh chuẩn hoá đã chạy** — đầu `KimCuongController.ts` sau `sed`, Go88 rồi Hitclub:
```
import BaseMinigameController from "../T###/BaseMinigameController";
import CommonPrefabsManager from "../T###/CommonPrefabsManager";
import BaseMinigameController from "../T###/BaseMinigameController";
import CommonPrefabsManager from "../T###/CommonPrefabsManager";
```
Bản gốc mang số thư mục thật: vd. dòng 1 của `SlotRequestHandle.ts` là `../T642/WSMiniGamesHandle` ở Go88, `../T643/WSMiniGamesHandle` ở
Hitclub.

**Đối chứng dương** (chứng minh phép so vẫn bắt được khác thật sau chuẩn hoá): `WSMiniGamesHandle` (Go88 `T642/`, Hitclub `T643/`) còn 4
dòng khác:
```
< import { GameConfigs, ENetworkState, ServerMessageCommand } from "../T###/GameDefine";
> import { GameConfigs, ENetworkState, GameEventMessage, ServerMessageCommand } from "../T###/GameDefine";
< if (i == COMMAND.TAIXIU.SUBSCRIBE_INFO && …   (dòng 151, Go88)
> if (i == COMMAND.TAIXIU.SUBSCRIBE_INFO && …   (dòng 151, Hitclub: phát thêm GameEventMessage.GetJackpotData khi 10000 có Js)
```

**Kết quả** [ĐO, chạy 2026-12-13; các tệp ghi "lượt trước" đo ngày 2026-12-12]:

| Nhóm | Tệp |
|---|---|
| GIỐNG TỪNG BYTE | `SlotMessage`, `LineBgControllerKimCuong`, `RollerController`, `ColumnController`, `CellLSCKimCuongNew`, `MauBinhCheckCard`, `JackpotContent`, `CardGameCommonRequest`; lượt trước: `CountDownJackpot`, `BaseMinigameController` |
| CHỈ KHÁC SỐ `T###` | `SlotRequestHandle`, `KimCuongController`, `KimCuongMinigameNode`, `MinipokerController`, `MiniPokerMinigameNode`, `RollerControllerMini`, `SlotLSCView`, `SlotLSHView`, `ItemLshKimCuong`, `ItemLshMiniPoker`, `TableCellLSCMiniPoker`, `ChonDongKimCuong`, `GameCardSprite`, `MiniGameData`, `GameHTTPManager`, `WSHandlerBase`, `JackpotsNode`; lượt trước: `BaseUIMinigameNode` |

**KHÁC THẬT nhưng không đổi dây**
- `WSMiniGamesHandle` (4 dòng): như trên.
- `TableCellLSCKimCuong` (2 dòng): Hitclub sửa `false` thành `" "` ở màn dọc.
- `TableCellLSH` (3 dòng): thêm tiếng click.
- `JackpotConfigManager` (2 dòng): thêm một game vào danh sách sắp xếp.
- `ItemPoint` (4 dòng): tỉ lệ hoạt cảnh.
- `PopupXepHangGame` (54 dòng): đổi thứ tự; tập `isEnableChooseType` không đổi ⇒ MP/KC vẫn đi `dua_top_tx`.
- `MiniGameNode` (25 dòng): vị trí icon.
- `MessageCardGameHandler` (28 dòng): đổi thứ tự enum; các giá trị 199, 202, 6, 5, 1, 310, 317 giữ nguyên.
- `BaseScene` (39 dòng): Hitclub không đọc `As.chip` (`T070/BaseScene.ts:300-311` bản Hitclub).
- `GamePlayManager` (315 dòng): không dòng nào chạm `gold` hay `refreshMoney`; `refreshMoneyUI` giống hệt (`T606/GamePlayManager.ts:920-925`
  bản Hitclub).
- `WSCardGameHandle` (13 dòng): thứ tự import, một dòng log, thêm `NICEPAY`. Dòng lưu `317` giống (`T643/WSCardGameHandle.ts:363` bản
  Hitclub).

**Prefab và tài nguyên**
- GIỐNG TỪNG BYTE: `MiniG/MiniPokerGame` (và `_portrait`), `MiniG/KimCuongPopup` (và `_portrait`), `MiniG/ChonDongKimCuong`,
  `_atlas/kimcuong.plist`, `Help/luatCHoiMiniPoker.png`, `Help/luatCHoiKimCuong.png`. Lượt trước thêm: `kimcuong.png`,
  `contentLsc_854caa74`, `contentLscNew`, `contentLscPortrait`, `contentLscNewPortrait`, `contentLshPortrait`.
- `resources/Slots/LSHView.prefab` khác nhưng chỉ về hình: kích thước 512×228 thành 460×412, `_opacity` 30, một uuid sprite.
  `numItemPerPage` là 6 ở cả hai. Lượt trước đã đo `numItemPerPage` và `itemPrefab` của cả 7 view LSC/LSH: giống nhau.

**Kết luận**: dây MP và KC của Hitclub **giống hệt** Go88 ⇒ một hợp đồng, một wire đời B cho cả hai cổng. Khác biệt thật chỉ gồm hình,
âm thanh, bố cục, một sửa lỗi hiển thị, và một sự kiện nội bộ khi nhận 10000.

## 10. Câu hỏi mở

1. **1303, tự quay phía server.** Đóng cửa sổ lúc đang tự quay thì client hứa "… sẽ tiếp tục tự quay!", rồi chờ 1300 kế tiếp mang
   `as`/`asb` (MP thêm `asaid`) để nối tiếp. Chọn một:
   - (A) không làm: lời hứa sai, không ảnh hưởng tiền;
   - (B) làm: phải chốt dừng khi nào (mở lại cửa sổ, tức 1300? hết tiền? nổ hũ? sau N lượt? mất socket?), nhịp quay, và xử lý khi
     socket đóng.
2. **Quay đôi khi nối lại.** Client gửi lại 1302 mà không mang mã yêu cầu; server sinh khoá mới cho mỗi lệnh (SC:184). Nếu lượt đầu đã
   COMMIT mà mất trả lời thì người chơi bị trừ hai lượt, chỉ thấy lượt sau (cả hai vẫn có trong lịch sử). KC còn gửi lại với 20 dòng
   dù người chơi chọn ít hơn. Chọn một:
   - chấp nhận, vì đây là hành vi gốc;
   - hoặc gộp phía server, vd. trả lại lượt chưa báo trong N giây cho cùng người chơi và cùng gid. Chạm đường tiền ⇒ cần quyết.
3. **Đã chốt** (lead duyệt plan Pha 3 đợt 1, 2026-12-14; làm ở bước 1B): `sid` = id dòng `game.slot_spin`, chỉ ở dây đời B
   (`SlotFrames.HandSpun`/`LinesSpun` nhận `spinId`; dây Sunwin truyền `null`, khung Sunwin không đổi). Câu hỏi gốc:
   **`sid` mang giá trị gì?** Đề xuất `SpinId` (SSS:48), cũng là mã phiên trong lịch sử 7.1 (`_source.id`). Thêm vào khung chung cho mọi
   cổng (client Sunwin bỏ qua ô lạ [SUY], nhưng trái nguyên tắc "chỉ thứ client đọc" của `ISlotWire`, SW:16), hay chỉ thêm ở wire đời B?
4. **Đã làm** (C2, 2026-12-14; mục 6): `BalancePushPolicy` chọn ở tầng cổng theo dây; đời B đẩy cả lượt slot, Sunwin không. Câu hỏi gốc:
   **Đẩy `317` cho slot.** Đặt chính sách ở interface nào: theo cổng hay theo họ client? Có dùng đúng một cơ chế với Tài Xỉu đời B
   không? (Làn nào làm trước thì làm cho cả hai.) Ngày 2026-12-13, làn Phương ngữ đang dựng seam `ISocketDialect.RefreshMoney`
   (chưa commit) [TỰ ĐỌC]; còn phải gỡ luật bỏ `SlotSpin` ở LBP:43-46 cho đời B.
5. **Đã chốt** (như câu 3): 2202 (V571); ánh xạ ở bảng dây của từng phương ngữ (`SlotWireTable`); MP 199 không cần gid chuẩn
   riêng. Câu hỏi gốc: **gid chuẩn của `KimCuongAnyTwo`** (lead cổng cấp, SO-LUAT §7). Ánh xạ hai chiều đặt ở phương ngữ hay ở wire đời B? MP 199 có cần gid
   chuẩn riêng không?
6. **REST lịch sử cược**:
   - `game_winlost` là **ròng** (trả − cược) hay tổng trả? [SUY: ròng, vì client tô đỏ khi < 0 và hiện "Hoà" khi = 0.]
   - Có gửi `amount_after`, `game_ticket_status`, `game_name` không?
   - `created_time_ts` có phải epoch mili giây không?
   - **Đã chốt (lead cổng, C7a 14/12):** ròng; gửi `game_ticket_status`, không gửi `amount_after`, `game_name`; epoch mili giây (§7.1).
7. **Xếp hạng `dua_top_tx`**:
   - Một dòng mỗi người (tổng thắng trong kỳ nào: ngày? tuần?) hay mỗi lượt như Sunwin?
   - `type=turnover` nghĩa là gì với ta?
   - Có bao giờ gửi `event` (giao diện đua top) không?
   - **Đã chốt (lead cổng, C7b 14/12):** mỗi người một dòng, thắng ròng trong ngày nghiệp vụ hôm nay, chỉ > 0; `type` không đọc;
     không gửi `event` (§7.3).
8. **Tên tay bài MP**: `MauBinhCheckCard.getMark` cùng các ngưỡng của client (5.1) có cho cùng kết quả với cách máy `MiniPoker` xếp hạng
   tay không? Lệch thì nhãn "TÊN +mX" không khớp số tiền. Chưa đối chiếu (ngoài phạm vi lượt này).
9. **Nổ hũ KC đời B** chỉ hiện "+mX", không có màn nổ hũ. Giữ nguyên xi (CLAUDE.md §5), hay đề xuất vá client riêng?
10. **FAQ màn dọc**: khoá từ xa `"miniPoker"` và `"kimcuong"` (MPC:369; KCC:401) lấy từ cấu hình nào của cổng? Chưa đọc
    `showPopupFAQRemote`.
    - **Đã đọc, đã chốt (lead cổng, C7b 14/12):** `popupFAQRemoteConfig` của profile. Chưa phục vụ khoá nào vì ảnh bị cắt ở màn dọc;
      vá client cho màn dọc đã phát hành 17/12 (§7.4).
11. **1300 lỗi DB thì không trả lời** (SC:301-305). Comment ở SC:303 ("the client asks again at its next LogIn, window or chip") chỉ đúng
    với Sunwin: đời B chỉ hỏi lại khi mở cửa sổ. Với MP đời B, cửa sổ không quay được tới lần mở sau (mục 4). Giữ nguyên, hay trả `Js`
    từ lần đọc gần nhất?
12. **`JsKt`** của 10000 khi `Js` rỗng (WMH:151): ô chưa đọc. Ta không gửi 10000 rỗng (`state.Open.Count == 0 ? null`, SC:349), nên có
    lẽ không cần [SUY].

## Phụ lục A: chỗ tài liệu và comment lệch mã (mã thắng)

1. **Đã sửa 2026-12-13** (commit `bfcee5c0`): `HOP-DONG-TAI-XIU.md` §8 từng xếp `SlotRequestHandle`, `MiniGameData`, `JackpotsNode`
   vào nhóm "giống hệt Go88". Thật ra cả ba khác đường import, `../T642/` thành `../T643/`, 1–2 dòng mỗi tệp [ĐO: `diff` thô, mục 9].
   `SlotMessage` thì đúng là giống từng byte.
2. Cùng tệp, dòng 9-10, ghi HEAD Go88 `8b2a3558f` và Hitclub `5cde3ad30`. Hiện là `e50fabe2a` và `a2227eca9` (cả hai cây sạch). Đây
   không phải lỗi, nhưng các dẫn `file:dòng` trong tệp đó cần kiểm lại theo HEAD mới trước khi dùng.
3. Comment trong mã `LedgerBalancePublisher.cs:24-26` ("The client asks for its balance when the machine stops") chỉ đúng với client
   Sunwin; với đời B thì sai, vì GPM:1001-1006 không gửi gì. Luật đi kèm (LBP:43-46) phải thành luật theo cổng khi nối đời B.
4. Comment `SlotCommands.cs:303` ("asks again at its next LogIn, window or chip") cũng chỉ đúng với Sunwin (câu hỏi 11).
5. `docs/cong/SO-LUAT-NHOM-A.md` §7 còn treo câu "`Describe`/`HistorySymbols` … Làn Phương ngữ kiểm trên popup lịch sử của client
   đời B". Nay đã có trả lời (mục 5.2): thứ tự 9 ô trùng `sbs` [ĐO], và đời B không đọc chữ "Loại". Cần cập nhật, không phải sai; đã chuyển cho làn So luật A, chủ của tệp đó.

## Phụ lục B: các lệnh grep cho khẳng định "không có"

Chạy trong `H:\out\go88_moi_PROJECT\assets` (Git Bash), luôn quét cả `scripts` lẫn `subgames`:

| # | Lệnh | Kết quả |
|---|---|---|
| 1 | `grep -rn "\.iJ\b" --include=*.ts scripts subgames` | 8 dòng. Thuộc MP/KC chỉ có MPC:328; KC không đọc `iJ`. Còn lại là CaoThap, Plinko, SlotCandy, SF, AVG, ThanTai |
| 2 | `grep -rn "\.activeEvent\|\.multiple\b" --include=*.ts scripts subgames` (bỏ hai dòng gán ở MGD) | Chỉ còn MGD:15-16 (giá trị mặc định) ⇒ `ae`, `mpt` không ai đọc |
| 3 | `grep -rln "WS_RECIEVE_MINIGAME_MESSAGE" --include=*.ts scripts subgames` | 19 tệp, không có T089, T090, T092, T093 ⇒ MP/KC không nghe sự kiện này |
| 4 | Vòng lặp: mỗi hàm của SRH → `grep -rln "SlotRequestHandle.getInstance().<hàm>(" --include=*.ts scripts subgames` | `sendAutoPin` chỉ có MPC, `sendAutoPinKimCuong` chỉ có KCC, cả hai truyền `true` (MPC:175; KCC:364) ⇒ 1305 không bao giờ gửi. `sendBettingTrial`, `sendBettingSF`, `sendGetPriceEvent` chỉ game khác gọi; `sendFreeSpin` không ai gọi. Các lời gọi `unsubcribeGame` ngoài MP/KC đều mang gid khác (HAC_HONG, RUSSIAN_ROULETTE) |
| 5 | `grep -rn "WON_JACKPOT" --include=*.ts scripts subgames` | Chỉ `T750/ThanTaiController.ts:447` xử lý 1310; 666 không ai xử lý |
| 6 | `grep -rn "isMinigame()" --include=*.ts scripts subgames` | Lời gọi chỉ ở `T679/SFController.ts` và `T679/ChooseRooms.ts` ⇒ KC không gọi |
| 7 | (lượt trước) `grep -rl "slotMachinePlugin"` trên `scripts`, `subgames`, `resources` | Chỉ SRH |
| 8 | Trong `C:\SourceCode\backend\src`: `grep -rn '"sid"' --include=*.cs Platform.Protocol Platform.GameHost/Games/Slots` | Chỉ Aviator và BanCa ⇒ chưa khung slot nào gửi `sid` |
| 9 | Trong `C:\SourceCode\backend\src`: `grep -rln "_source\|game_winlost\|bet_history_url\|jackpot_history_url\|dua_top_tx\|game_your_bet\|created_time_ts" --include=*.cs .` | Chỉ `LoDeClassicDriver.cs`, và đó là chuỗi con của `_sources` ⇒ `main` chưa có REST đời B nào |
