# Hợp đồng dây — Trên Dưới đời B (Go88, Hitclub; gid 206)

Ngày: 2026-12-13 · Trạng thái: HIỆN HÀNH — dây Trên Dưới (gid 206) trong client đời B (Go88, Hitclub) và chỗ khác hợp đồng Sunwin;
mục 10 còn câu hỏi chờ chủ. Cập nhật 2026-12-14 (Pha 3 đợt 1, C5): host đời B phục vụ 1500–1504 như Sunwin (§8); câu 1 và câu 6 của
mục 10 đã chốt.

Mục lục: 1 Phong bì và định tuyến · 2 Lệnh client gửi · 3 Khung server gửi · 4 Nhịp và khôi phục · 5 Số dư · 6 Hũ ·
7 REST · 8 So với Sunwin · 9 Hitclub khác gì · 10 Câu hỏi mở

**Nguồn** (HEAD lúc đọc):
- Go88 `H:\out\go88_moi_PROJECT`, nhánh `cocos-2.4`, HEAD `e50fabe2a`;
- Hitclub `H:\out\hitclub_PROJECT`, nhánh `cocos-2.4`, HEAD `a2227eca9`;
- client Sunwin `C:\Sunwin\Client`, HEAD `6050c506` (đã có vá #60a `8f19a3da` và vá gửi lại 1500 `c262a413`);
- backend main `a249b448`.

Ký hiệu:
- **[AGENT]** — lượt trinh sát chỉ-đọc ngày 2026-12-13 mở đúng dòng đó;
- **[TỰ ĐỌC]** — người lập mở lại dòng đó cùng ngày;
- **[SUY]** — rút từ hai loại trên, chưa kiểm bằng chạy thật.

Hợp đồng Sunwin của cùng game: `../../HOP-DONG-TREN-DUOI.md`. Socket mini, đăng nhập, `317`: `HOP-DONG-TAI-XIU.md` và
`HOP-DONG-DANG-NHAP.md` trong thư mục này.

Viết tắt. Go88, gốc `assets/scripts/`:

| Viết tắt | Tệp | Viết tắt | Tệp |
|---|---|---|---|
| CTG | `T088/CaoThapGame.ts` | SLC · CLC | `T075/SlotLSCView.ts` · `T090/TableCellLSCKimCuong.ts` |
| CTN | `T088/CaoThapMinigameNode.ts` | SLH · CLH | `T074/SlotLSHView.ts` · `T074/TableCellLSH.ts` |
| UDR · UDM | `T088/UpDownRequestHandle.ts` · `T088/UpDownMessage.ts` | PXH | `T611/PopupXepHangGame.ts` |
| WHB | `T642/WSHandlerBase.ts` | CPM | `T641/CommonPrefabsManager.ts` |
| WMH | `T642/WSMiniGamesHandle.ts` | GCM | `T606/GameConfigManager.ts` |
| MCH | `T642/MessageCardGameHandler.ts` | MGD | `T606/MiniGameData.ts` |
| MGN | `T589/MiniGameNode.ts` | LVC | `T589/LobbyViewController.ts` |
| BUN | `T073/BaseUIMinigameNode.ts` | JCM | `T588/JackpotConfigManager.ts` |
| MSC | `T091/MineSweeperController.ts` | BS | `T070/BaseScene.ts` |

Sunwin. Client, gốc `C:\Sunwin\Client\assets\`: TDMH = `slot_trenduoi/_restored_scripts/r000/TrenDuoiMessageHandler.ts` ·
TDGV = `slot_trenduoi/_restored_scripts/r000/TrenDuoiGameView.ts` · MGNC = `minigame/_restored_scripts/r002/MiniGameNodeController.ts`.
Backend, gốc `backend/src/`: TDF = `Platform.Protocol/TrenDuoi/TrenDuoiFrames.cs` · TDC = `Platform.GameHost/Games/TrenDuoi/TrenDuoiCommands.cs` ·
TDN = `…/TrenDuoiNarrator.cs` · TDW = `…/TrenDuoiWatch.cs` · TDR = `Platform.Infrastructure/Games/TrenDuoi/TrenDuoiRecords.cs` ·
LET = `Platform.Api/Lobby/LobbyEndpoints.TrenDuoi.cs`.

---

## 1. Phong bì và định tuyến

| Hạng mục | Đời B | Nguồn |
|---|---|---|
| Socket | Socket mini chung với Tài Xỉu. URL, subprotocol, đăng nhập và ping giống hợp đồng Tài Xỉu đời B (§1), không riêng game này | [AGENT] UDR:16-18 → WMH |
| Khung lên | `["6","MiniGame","updownPlugin",{cmd,…}]`. Type `"6"` là **chuỗi**; `cmd` là **số** (lấy từ enum) | [AGENT] UDR:19-49; UDM:1-7 |
| Gửi khi nào | Chỉ khi socket mở **và** đã đăng nhập. Không xếp hàng, không gửi lại | [AGENT] WMH:101-110; `T020/WebSocketConnecter.ts:77-87` |
| Khung xuống | `[5,{cmd,…}]`, JSON văn bản, đi vào `onExtensionResponse(i, i[1])` | [AGENT] WHB:417-479 (`JSON.parse`; nhánh `Extension_Response` 463-465); WMH:142-159; MCH:16-23 |
| Phát khung trong client | MGN phát **mọi** khung mini cho **mọi** icon mini, cho `JackpotsNode`, rồi phát sự kiện `WS_RECIEVE_MINIGAME_MESSAGE`. Không chia theo dải cmd | [AGENT] MGN:894-911 |
| Tới Trên Dưới | CTN chỉ chuyển khung tiếp khi cửa sổ đang mở (`caoThapGame` tồn tại) | [AGENT] CTN:71-75 |
| Lọc trong game | Thân khác null **và** (không có `gid` **hoặc** `gid === 206`), rồi `switch (cmd)` so bằng `===` ⇒ `cmd` trên dây phải là **số** | [TỰ ĐỌC] CTG:227-229 |
| Va chạm cmd | Đào Vàng (gid 230) dùng 1501–1504 với nghĩa khác (SPIN, SUBSCRIBLE, UNSUBSCRIBLE, UPDATE_PLAYING). Nó còn có `case 1500` hiện popup `mgs`. Nó `switch (i.cmd)` không lọc `gid` (trừ 1304), và nghe mọi khung mini khi cảnh Đào Vàng mở. Chi tiết: §4.4 | [TỰ ĐỌC] `T091/MineSweeperMessage.ts:1-10`; MSC:145-155 · [AGENT] MSC:156-181; `T046/DaoVangController.ts:64-68, 145-149` |

So với Sunwin:
- Client Sunwin gửi type là **số** [AGENT] TDMH:112. Nó chuyển mọi cmd 1500–1599 thẳng cho Trên Dưới [AGENT] MGNC:904.
- Bộ đọc khung của ta loại một khung có type không phải số [TỰ ĐỌC] `Platform.GameHost/Realtime/SocketConnection.cs:343`;
  `…/FrameValues.cs:8-29`. Vì vậy `"6"` dạng chuỗi bị loại. Phần này **chung với Tài Xỉu đời B**, không riêng Trên Dưới.
  - Đã làm ở phương ngữ đời B (bước 1.3): host đời B đọc type là số hoặc chuỗi chữ số
    (`Platform.GameHost/Realtime/Dialects/SimmsJsonSocketDialect.cs` `TryReadHead`); host Sunwin vẫn loại.
- Thân lệnh đời B gửi toàn số (§2), nên `TrenDuoiBody` đọc được nguyên [AGENT] TDC:273-290.

## 2. Lệnh client gửi

| cmd | Thân | Gửi khi | Nguồn |
|---|---|---|---|
| 1500 | `{cmd:1500}` | Khi cửa sổ nạp xong: `onLoadComplete` gọi `show()` rồi gửi. Chỉ lúc đó | [AGENT] CTN:59-69; UDR:19-24 |
| 1501 | `{cmd:1501, aid:1, b}` | Nút PLAY (`ct_btn_play` → `reqStartGame`) | [AGENT] CTG:550-565; UDR:25-32 |
| 1502 | `{cmd:1502, aid:1, b, sid, udr}` | Nút mũi tên. `udr = 1` là Trên (`ct_up` → `btnUpClick`), `udr = -1` là Dưới (`ct_down`) | [AGENT] CTG:609-627; UDR:33-42 |
| 1503 | `{cmd:1503, sid}` | Nút LƯỢT MỚI (`ct_btn_luotmoi` → `reqStopGame`) | [AGENT] CTG:566-574; UDR:43-49 |

Chi tiết:
- **Kiểu dữ liệu.**
  - `aid:1` là hằng số. `udr` là ±1.
  - `b` = `mCurrentBet`, và `sid` = `mSessionID`. Cả hai chép từ số mà server gửi xuống.
  - Kết quả: mọi ô là số.
  - [AGENT] UDR:26-46; CTG:373, 486, 518.
- **Nguồn mức cược `b`.**
  - Lấy `Js[chỉ số toggle].b` từ 1500/1504 của server, không phải hằng của client [AGENT] CTG:513-522.
  - Năm toggle trong prefab có `customEventData` `'0'..'4'`, là chỉ số vào `jackpotInfor` sau khi sắp theo `b` tăng dần
    [AGENT] prefab `resources/MiniG/CaoThapGame.prefab` và `_portrait.prefab`; CTG:505-509, 523-541.
  - Giá trị mặc định `1e3` [AGENT] CTG:56 không bao giờ được gửi: chưa có `Js` thì PLAY im lặng không gửi [AGENT] CTG:552.
- **Điều kiện của 1501.**
  - `jackpotInfor` khác rỗng.
  - `gold >= mCurrentBet`; nếu không, popup "Bạn không đủ số dư".
  - Mạng tốt và socket mở; nếu không, vòng loading 5 s rồi popup "Mạng không ổn định, xin hãy thử lại sau!".
  - [AGENT] CTG:545-565.
  - Gửi xong: ẩn PLAY, `mIsPlaying = true`, cho cuộn bài [AGENT] CTG:557-561, 575-587.
- **Điều kiện của 1502.**
  - Chỉ cần kiểm mạng.
  - Ngay khi gửi: tắt hai mũi tên và LƯỢT MỚI, rồi cho cuộn bài [AGENT] CTG:619-627.
  - Mũi tên mở lại 0,5 s sau khi khung trả lời tới [AGENT] CTG:359-360, 444-446. Như vậy giả định `Quiet` 300 ms [AGENT] TDR:34-39
    vẫn đúng với Go88.
- **Điều kiện của 1503.**
  - `isCanNewRound`: LƯỢT MỚI chỉ mở khi đã có ít nhất 2 lá [AGENT] CTG:446.
  - Mạng tốt, và `!isLoading`.
  - Gửi xong thì bật loading [AGENT] CTG:566-574; nền loading là node `bg` có `cc.Button` không handler [SUY: để chặn chạm].
- **`sid`.** Lưu từ 1501 [AGENT] CTG:373 hoặc từ `ss.sid` của 1500 [AGENT] CTG:486. Khung 1502 trả về **không** cập nhật `sid` [AGENT] CTG:355-371.
- **Không gửi gì khi:**
  - đóng cửa sổ (`destroyGame`) [AGENT] CTN:96-109;
  - đồng hồ về 0 [AGENT] CTG:649-661;
  - thua hoặc dừng [AGENT] CTG:305-317, 628-648.
- **Không gửi lại 1500 khi socket mini đăng nhập lại.**
  - `SubMiniGame` chỉ đăng ký lại Tài Xỉu, MD5 và sảnh [AGENT] WMH:119-137.
  - CTG và CTN không nghe `WS_MINIGAME_LOGIN_SUCCESS`. Lệnh đã chạy:
    `grep -rln "WS_MINIGAME_LOGIN_SUCCESS" scripts subgames --include=*.ts` cho ra DWController, EightGateController, GameDefine,
    KenoController, MiniGameNode, LodeController, NumberGameController, BauCuaBonusController, LongTuController, RRController.
    Không có tệp nào trong `T088/`.
  - `onSocketMiniReady` có định nghĩa [AGENT] BUN:51 nhưng không ai gọi (grep chỉ ra đúng dòng định nghĩa).
- **Đổi mức khi đang chơi.** Không đổi được: client đặt lại toggle cũ. Popup "Không đổi được mức cược khi đang chơi!" (màn dọc) hoặc
  "Không thể đổi mức cược khi ván chơi chưa kết thúc!" (màn ngang) chỉ hiện khi chỉ số bấm trùng chỉ số hiện tại [AGENT] CTG:528-537.
- **Mở từ bảng hũ sảnh.**
  - Bảng hũ đặt `JackpotsNode.mucCuoc`. Bảng đổi "1000" / "10000" / "50000" / "100000" / "500000" thành toggle 0..4
    [AGENT] CTG:741-767; `T588/JackpotItem.ts:112-116`.
  - Như vậy client ngầm giả định `Js` có đúng 5 mức 1K, 10K, 50K, 100K, 500K theo thứ tự [SUY]. Đây chính là
    `SessionRules.Stakes` [AGENT] `Games.TrenDuoi/SessionRules.cs:38`.

## 3. Khung server gửi

Mọi khung có dạng `[5,{cmd,…}]`. Tên ô chép đúng từng ký tự.

### 3.1 `1500` INFO_GAME

| Ô | Bắt buộc? | Client làm gì · thiếu thì sao | Nguồn |
|---|---|---|---|
| `Js` | **Bắt buộc**, là mảng | Gán thẳng rồi gọi `.sort` ⇒ thiếu hoặc không phải mảng thì **TypeError**. `showLoading(false)` nằm sau lời gọi này nên cửa sổ kẹt loading. Phần tử `{b, J}`; `aid` bị bỏ qua | [AGENT] CTG:231, 236, 242, 475, 505-512 |
| `ss` | Tuỳ chọn | `{items[], sid, crd, b}`. Có `ss` thì **phải** có `items`: client đọc `items.length` không kiểm | [AGENT] CTG:236, 479, 497 |
| `up`, `down` | Đi cùng `ss` | Chỉ đọc khi có `ss`. Hai ô nằm ở **gốc thân**, cạnh `ss`, không nằm trong `ss` | [AGENT] CTG:236 |
| `rmT` | Đi cùng `ss` | Mili giây còn lại. Thiếu thì mặc định −1 ⇒ đồng hồ hiện "0-1:59" | [AGENT] CTG:233, 236, 501, 666-678 |
| `event` | Tuỳ chọn | `event.url` được lưu vào `eventURL` nhưng không ai dùng; `ae` và `evtHs` đọc rồi bỏ | [AGENT] CTG:236-241. Lệnh `grep -rn "eventURL" scripts subgames --include=*.ts`: trong `T088` chỉ có CTG:48 và CTG:240 |

Hành vi:
- 🔴 **`resInfoGame` KHÔNG gọi `resetAll`** [TỰ ĐỌC] CTG:474-504. (Sunwin có gọi: [TỰ ĐỌC] TDGV:384.)
- **Không có `ss`.** Client chỉ thay hũ, đặt nhãn đồng hồ "02:00" và `mTimeStart = 0` [AGENT] CTG:475. Bàn đang cuộn bài vẫn cuộn,
  nút vẫn tắt, PLAY vẫn ẩn. Hậu quả ở §4.2.
- **Có `ss`.**
  - Đặt `mIsPlaying = true` và `mIsGameOver = false`.
  - Chọn toggle có `jackpotInfor[l].b === ss.b`. Phép so `===` đòi `b` cùng kiểu số.
  - 🔴 **Không** đặt `mCurrentBet` [TỰ ĐỌC] CTG:476-485. Hậu quả ở §4.3.
  - Lưu `sid`. Nhãn trên / giữa / dưới = `up` / `ss.crd` / `down`.
  - Phát lại `items` qua `onUpdateResult`: lá hiện, đèn A, dải lịch sử.
  - Ẩn PLAY; đồng hồ = `rmT/1000`.
  - [AGENT] CTG:486-502.
- **Mũi tên sau khi phát lại.** Mở theo lá cuối. LƯỢT MỚI mở khi có ít nhất 2 lá [AGENT] CTG:444-446. `ng` không có trong 1500, nên ở mức
  trần hai mũi tên vẫn mở, giống Sunwin (`docs/HOP-DONG-TREN-DUOI.md` §7).
- **Phiên đã kết thúc.** Server không gửi `ss` [AGENT] TDN:66-70.
- **Server đáp ứng sẵn.** Server luôn gửi `Js`; khi có phiên thì gửi `ss{items,sid,crd,b}` kèm `up`, `down`, `rmT` ở gốc [AGENT] TDF:51-75.
  `rmT` luôn ≥ 0 và là bội của 1000 [AGENT] `Platform.Infrastructure/Games/TrenDuoi/TrenDuoiSessionStore.cs:726`, nên lỗi "0-1:59" không xảy ra.

### 3.2 `1501` START_GAME

- **Bị từ chối.** `mgs` khác null và undefined ⇒ `showPopupMessageUtil(mgs)` rồi `resetAll` **ngay** [AGENT] CTG:245-249.
- **Được nhận.**
  - Ô đọc: `iid` (mã lá), `crd`, `b` (không dùng), `aid` (bỏ), `sid` (lưu), `up`, `down` [AGENT] CTG:250-256, 372-383.
  - 0,5 s sau, client hiện lá và nhãn, rồi chạy lại đồng hồ 120 s [AGENT] CTG:374-376, 413-414.
- **Server.** `Started` có đủ các ô trên [AGENT] TDF:78-89; `StartRefused` = `{cmd:1501, mgs}` [AGENT] TDF:92-96. **Giống.**

### 3.3 `1502` START_ROUND

- **Ô đọc.**
  - `iid`, `crd`, `up`, `down`.
  - `b`, `aid`, `sid`: đọc rồi bỏ.
  - `iF`: thua. `iJ`: nổ hũ. `J`: chỉ đọc khi `iJ` truthy. `ng`: ở trần, tắt hai mũi tên.
  - [AGENT] CTG:258-271, 355-371.
- **Không đọc `mgs`.**
- **`iF` true** ⇒ `onGameOver`:
  - hiện "Bạn đã thua!", 1,5 s sau `resetAll`;
  - **không** gửi 1500, **không** đọc lại số dư.
  - [AGENT] CTG:440-442, 628-648.
- **`iJ` true và `J > 0`** ⇒ bảng nổ hũ hiện 10 s [AGENT] CTG:453-463.
- **Server.** `Step` có đủ các ô; `J` chỉ có khi nổ hũ [AGENT] TDF:99-122. **Giống.**

### 3.4 `1503` STOP_GAME

- **Điều kiện.** Chỉ chạy khi có `crd`. Giá trị 0 cũng tính là có (`null !== 0`). Khi đó client gọi `resStopGame(crd)` và `showLoading(false)`.
  Thiếu `crd` thì client không làm gì, loading còn nguyên [AGENT] CTG:273-279.
- **`resStopGame`.**
  - Hiện "+crd"; nếu 0 thì không hiện gì [AGENT] CTG:286-304.
  - Tắt nút, nhãn trạng thái rỗng.
  - 1,5 s sau: úp lá, hiện PLAY, `resetAll`.
  - **Không** gửi 1500, **không** đọc lại số dư.
  - [AGENT] CTG:305-317.
- **Server.** `Stopped` = `{cmd:1503, crd}` [AGENT] TDF:125. **Giống thân.**

### 3.5 `1504` UPDATE_JAR

- `Js` **thay toàn bộ** danh sách rồi được sắp theo `b` [AGENT] CTG:280-282, 505-512. Vì vậy phải luôn gửi đủ 5 mức.
- Server đang gửi đủ danh sách mỗi lần [AGENT] TDN:156-162; TDF:128-129.
- Nhãn hũ = `J` của mức đang chọn. Khi không chơi, `mCurrentBet = b` của mức đó [AGENT] CTG:513-522.

### 3.6 Khung lỗi `[5,{cmd:1, mgs, c?}]`

- `ERROR_MESSAGE = 1` [AGENT] MCH:208. MGN chuyển khung này cho `onErrorMessage` [AGENT] MGN:897-898.
- `mgs` rỗng hoặc thiếu ⇒ **im lặng** [AGENT] MGN:944-946. Chuỗi "Lỗi khi thực hiện số dư" được đổi thành "Bạn không đủ số dư" [AGENT] MGN:947.
- `c` quyết định chỗ hiện [AGENT] MGN:948-964:
  - mã wire của MD5 `UNSUBSCRIBLE` ⇒ popup MD5;
  - `1005` ⇒ popup Tài Xỉu;
  - `3001`, `3010` ⇒ im lặng;
  - mã khác ⇒ hỏi `checkGameErrorMsg` của từng icon mini:
    - CTN trả `false` [AGENT] CTN:85-87;
    - một game mini khác **đang focus** sẽ nhận lỗi và tự hiện popup [AGENT] BUN:71-73;
    - không ai nhận ⇒ popup chung.
- **Kết luận.** Khung `{cmd:1, mgs}` không có `c`, như server gửi hiện nay [AGENT] TDF:132-136, gần như luôn hiện chữ thành popup [SUY].
  - Client không có bảng mã lỗi riêng cho Trên Dưới.
  - Cấm dùng `c` ∈ {1005, mã MD5, 3001, 3010}.
- **Chữ báo lỗi của server** [AGENT] TDC:12-21: "Không đủ tiền." · "Game đang bảo trì." · "Thao tác quá nhanh." ·
  "Hệ thống đang bận, vui lòng thử lại." · "Đã đạt mức tối đa, hãy nhấn Lượt mới" · "Phiên đăng nhập đã kết thúc." ·
  "Lựa chọn không hợp lệ.". Client Go88 tự kiểm số dư với chữ "Bạn không đủ số dư" [AGENT] CTG:554.
- **Popup lỗi không đưa bàn về trạng thái đúng.** Bàn chỉ về đúng nhờ khung đi sau nó (§4.2).

### 3.7 Mã lá, hệ số, tiền

- **Mã lá.**
  - `iid` và `items` mang mã 0..51.
  - Hạng = `floor(t/4)+1`; hạng 1 đọc thành A (14).
  - Chất = `t%4+1`: 1 bích, 2 chuồn, 3 rô, 4 cơ (hậu tố D/U).
  - Lá được vẽ bằng `decodeCard(t, TIENLEN)`.
  - [AGENT] CTG:384-418; `T604/GameCardSprite.ts:126-155`.
  - Sunwin dùng cùng mã [AGENT] TDGV:334; `Games.TrenDuoi/Card.cs:21-46`. `docs/cong/SO-LUAT-NHOM-A.md` §6 kết luận KHỚP.
- **Mũi tên.** Trên tắt ở A, Dưới tắt ở 2 [AGENT] CTG:444-445. Có 3 đèn A [AGENT] `mVecAAA` của prefab có 3 phần tử; CTG:418.
- **Hệ số.** Client không tính, chỉ hiện `up` và `down` do server gửi [AGENT] CTG:362-365.
- **Tiền.** Định dạng bằng `formatMoneyNumberWithColom`; thiếu giá trị thì hiện "NaN", không vỡ [AGENT] `T639/StringUtil.ts:81-101`.

## 4. Nhịp và khôi phục

### 4.1 Thứ tự mà client chờ

| Việc | Client | Server gửi (hiện nay) | Đời B ổn? |
|---|---|---|---|
| Mở cửa sổ | `show()`: `resetAll` + loading, rồi gửi 1500 [AGENT] CTG:206-223; CTN:59-69 | 1500 [AGENT] TDC:66-85 | Ổn |
| PLAY | Cuộn bài, gửi 1501 | 1501 sau COMMIT [AGENT] TDC:144-148 | Ổn |
| PLAY bị từ chối | — | 1501 `{mgs}` [AGENT] TDC:151-159 | Ổn (popup + về đầu) |
| Đoán | Cuộn bài, gửi 1502 | 1502 [AGENT] TDC:196-201 | Ổn |
| Hết giờ, server đoán thay (Q5) | — | 1502 đẩy tới socket giữ phiên [AGENT] TDW:134-141 | Ổn: xử như đoán thường |
| Trạng thái `ng` hết giờ, hoặc LƯỢT MỚI | Loading, gửi 1503 | 1503 `{crd}` [AGENT] TDW:143-147; TDC:251-255 | Ổn |
| Lệnh lỗi thời, phiên **còn** | — | 1500 có `ss` [AGENT] TDC:112-113 | Ổn: khôi phục; lá phát lại tắt cuộn bài [AGENT] CTG:418 |
| Lệnh lỗi thời, phiên **đã hết** | — | 1500 **không** `ss` [AGENT] TDN:66-70 | 🔴 **KHÔNG ổn** (§4.2) |
| Lệnh sai thật (`udr` lạ, Trên ở lá A) | — | `{cmd:1,mgs}` rồi 1500 [AGENT] TDC:186-189, 208-216 | Ổn khi phiên còn |
| Lệnh trùng (300 ms; `1503` trong 5 s) | — | Không trả lời [AGENT] TDC:153, 203-206, 257-258; TDR:39, 42 | Ổn |

### 4.2 🔴 1500 không `ss` không đưa Go88 về đầu

- **Ở Sunwin.** Hợp đồng ghi: "Lệnh lỗi thời … ⇒ 1500 (không `mgs`): client tự về đúng trạng thái" (`docs/HOP-DONG-TREN-DUOI.md` §6).
  Điều này đúng vì `resInfoGame` gọi `resetAll` [TỰ ĐỌC] TDGV:384.
- **Ở Go88 thì không** [TỰ ĐỌC] CTG:474-475.
- **Server trả "trò chơi như hiện tại" (`AnswerWithTheGameAsync`, TDC:112-113) ở các chỗ sau:**
  - 1501 khi đã có phiên mở (TDC:154; trường hợp này có `ss`);
  - 1502 không đọc được (TDC:188), hoặc `SeenStep` trả null (TDC:191-194);
  - 1502 không phục vụ được vì lý do khác (TDC:216);
  - 1503 không đọc được hoặc `SeenStep` null (TDC:240-248);
  - 1503 không trả tiền được (TDC:257-259);
  - lượt "nợ thông tin" của người kể sau một lệnh không rõ kết quả hoặc vượt ngân sách (TDC:101-109, 120-125; TDN:121-127).
  - [AGENT] tất cả các dòng trên.
  - `SeenStep` trả null khi socket này chưa được báo phiên đó, khi phiên đã kết thúc, hoặc trong 1 s ngay sau một bước máy tự đoán
    [AGENT] TDW:17-18, 86-92.
- **Hậu quả trên Go88** [AGENT] CTG:575-587, 619-627, 566-574, 242, 475:
  - Sau 1502 (đang cuộn): cuộn bài quay mãi, kèm tiếng lặp. Hai mũi tên và LƯỢT MỚI tắt, PLAY ẩn. Chỉ đóng rồi mở lại cửa sổ mới gỡ được.
  - Sau 1503 (đang loading): loading tắt, bàn giữ lá cũ, mũi tên vẫn mở. Bấm tiếp thì rơi vào trường hợp trên.
- **Kịch bản cụ thể.**
  - Socket mini rớt.
  - Hết giờ, máy đoán thay và thua (Q5).
  - Socket nối lại. Client không gửi lại 1500 (§2).
  - Người chơi bấm Trên ⇒ 1502 mang `sid` cũ. Watch của socket mới chưa được báo gì ⇒ `SeenStep` null ⇒ 1500 không `ss` ⇒ kẹt.
  - [AGENT] chuỗi dòng ở trên; [SUY] chưa chạy thật.
- **Chủ chốt 2026-12-13: (c)** (`THIET-KE-SOCKET-MINI.md` §1 câu 1). Server giữ như Sunwin — e2e đời B ở C5 khẳng định lệnh lỗi
  thời sau khi phiên hết được trả 1500 không `ss`. Vá client đã phát hành 17/12 (`T088/CaoThapGame.ts:519`).
- **Ba cách gỡ** (chọn ở câu hỏi 1, §10):
  - **(a) Server đời B gửi `1503 {crd:0}` làm "lời sửa".**
    - Go88 im lặng 1,5 s rồi về đầu, đồng thời tắt loading [AGENT] CTG:273-279, 286-317.
    - Chỉ dùng cho lời sửa. Đừng gửi khi trả lời chính lệnh 1500 của client: lúc đó client vừa `resetAll` rồi, và nếu người chơi bấm
      PLAY trong 1,5 s thì `resetAll` trễ sẽ đè lên ván mới [AGENT] CTG:312-316.
    - Watch hiện chưa phân biệt "lời chào" với "lời sửa" (TDN:52-76 dùng chung) ⇒ cần thêm một cờ [SUY].
  - **(b) Server gửi `1501 {mgs:"…"}`.** Go88 hiện popup rồi về đầu ngay [AGENT] CTG:245-249. Đổi lại người chơi thấy thêm một popup.
  - **(c) Vá client:** `resInfoGame` gọi `resetAll` khi không có `ss`. Go88 khi đó chạy như Sunwin; server không đổi gì, nhưng phải
    build lại client Go88 và Hitclub (`CLAUDE.md` §7: vá lỗi bản dịch ngược, người chơi không thấy khác) [SUY].

### 4.3 Khôi phục khi mở lại cửa sổ, và các lỗi client

- **Mở lại cửa sổ.** `show()` gọi `resetAll`, gửi 1500, rồi khôi phục từ `ss` (§3.1) [AGENT] CTG:206-223, 474-504.
- **Socket nối lại khi cửa sổ đang mở.**
  - Client không gửi 1500 (§2). Lỗi này giống hệt Sunwin trước vá `c262a413` [AGENT] TDGV:166, 216-217.
  - Watch của ta gắn với **socket** đã gửi 1500 [AGENT] TDC:52; TDW:9-14. Vì vậy socket mới không nhận 1502/1503 do máy đoán, cũng không nhận
    1504 (TDN:159-162 chỉ gửi cho các watch đang có), cho tới khi client gửi một lệnh.
  - Đề xuất vá client: CTG/CTN nghe `WS_MINIGAME_LOGIN_SUCCESS` rồi gửi 1500, theo khuôn `T126/KenoController.ts:173, 1072-1076` [SUY].
- 🔴 **Lỗi `mCurrentBet` sau khi khôi phục.**
  - Client đổi toggle sang mức của `ss.b` mà không đổi `mCurrentBet` [TỰ ĐỌC] CTG:479-485.
  - `updateJackpotLabels` chỉ đặt lại `mCurrentBet` khi `!mIsPlaying` [TỰ ĐỌC] CTG:517-519. Vậy giá trị chỉ được sửa ở 1504 **đầu tiên sau
    khi phiên xong**, mà server chỉ gửi 1504 khi hũ đổi [AGENT] TDN:153-162.
  - Trong khoảng đó, PLAY gửi `b` của toggle cũ trong khi toggle đang hiện mức đã khôi phục. Nhãn giữa cũng hiện số cũ (`resetAll`, CTG:339).
  - Không sai tiền: `b` vẫn là một mức hợp lệ, và server lấy tiền theo `b` đó. Nhưng người chơi cược khác mức mình đang thấy [AGENT] + [SUY].
  - Đề xuất vá client (một dòng: đặt `mCurrentBet = c`), hoặc chấp nhận lỗi.
- **Đồng hồ.**
  - Mỗi lá đặt lại 120 s [AGENT] CTG:24, 358, 374. Đồng hồ bắt đầu 0,5 s sau khung tới [AGENT] CTG:359, 375, 414.
  - Khớp `Turn = 120 s` và `SweepMargin = 2 s` của server [AGENT] TDR:26, 32.
  - Đồng hồ chỉ giảm khi `> 0`; về 0 thì client dừng và không gửi gì [AGENT] CTG:649-661.
  - Quay lại tab: `onAppShow` tính `P − (now − mTimeStart)` [AGENT] CTG:148-159. Vì vậy sau khi khôi phục bằng `rmT`, đồng hồ hiển thị nhảy
    về gần 120 s. Lỗi chỉ ở phần hiển thị: hạn thật nằm ở server [SUY].
- **Các khung server tự đẩy vẫn đến sau khi đóng cửa sổ.** Client không báo đóng [AGENT] CTN:96-109. Server vẫn đẩy 1504 cho mọi watch
  [AGENT] TDN:159-162, và đẩy 1502/1503 khi máy đoán cho tới hết phiên [AGENT] TDW:9-14, 124-157. Trên Go88, CTN bỏ qua các khung này
  [AGENT] CTN:71-75, nhưng MGN vẫn phát sự kiện chung [AGENT] MGN:909 ⇒ va chạm ở §4.4.

### 4.4 Va chạm với Đào Vàng (gid 230; nhóm C, chưa thuộc đợt này)

Khi cảnh Đào Vàng mở, mọi khung mini đều tới MSC [AGENT] `T046/DaoVangController.ts:67, 145-149`. Các khung Trên Dưới gây ra:
- **1500** ⇒ `case 1500`: popup với `mgs` không xác định [AGENT] MSC:177-179.
- **1501** ⇒ coi là SPIN ⇒ `onSpinResponse` với thân của Trên Dưới [AGENT] MSC:156-166.
- **1502** ⇒ coi là SUBSCRIBLE. 🔴 Nếu Đào Vàng đang tự chơi, client sẽ gọi `startGameAuto` ⇒ **gửi một lệnh cược Đào Vàng** [TỰ ĐỌC] MSC:148-155.
- **1504** ⇒ coi là UPDATE_PLAYING ⇒ `addItemInfoUserBet(i.d)` với `d` không xác định [AGENT] MSC:167-169. [SUY: có thể ném lỗi.]

Thêm `gid` vào khung Trên Dưới không giúp gì, vì MSC không lọc theo `gid`. Ghi lại cho kế hoạch nhóm C (câu hỏi 7, §10).

## 5. Số dư

- **Client Trên Dưới đời B tự nó không làm gì với số dư.**
  - Không đọc lại số dư sau khi thua hay dừng [AGENT] CTG:305-317, 628-648.
  - Không gửi `310`.
  - Số dư trên client chỉ đổi khi server đẩy `[5,{cmd:317, As:{vip, gold, chip, safe}}]` trên **socket card** [AGENT] MCH:226-227;
    MGN:872-885; BS:287-300.
  - Hitclub không đọc `As.chip` (`T070/BaseScene.ts:301-311` của Hitclub).
- **`gold` được dùng để kiểm trước PLAY** [AGENT] CTG:553. Nếu 317 tới trễ:
  - client có thể chặn nhầm với chữ "Bạn không đủ số dư";
  - hoặc để lọt một lệnh, khi đó server từ chối bằng `1501 {mgs:"Không đủ tiền."}` [AGENT] TDC:155.
- **Sunwin.** Mọi giao dịch chạm ví chính đi qua outbox ra `310` (`docs/HOP-DONG-TREN-DUOI.md` §5.6). Client Sunwin còn tự đọc số dư
  khi thua và khi dừng [AGENT] TDGV:354, 472.
- **Đời B.** Cùng nguồn sự kiện số dư, nhưng đẩy `317` trên socket card. Phần này **chung với Tài Xỉu đời B**
  (`HOP-DONG-TAI-XIU.md` §5), không phải viết riêng cho Trên Dưới.

## 6. Hũ

### 6.1 Trong cửa sổ

- Hũ đi trong `Js` của 1500 và 1504: 5 mức, `{b, J}`, thay toàn bộ danh sách (§3.1, §3.5).
- Nhãn hũ hiện mức đang chọn [AGENT] CTG:513-516. Nhãn mặc định trong prefab là '30,758.569', chỉ hiện trước khi có `Js` [AGENT] prefab.
- Nổ hũ báo bằng `iJ` + `J` trong 1502 (§3.3).

### 6.2 Ở sảnh: khung `10000` (chung lớp hũ sảnh đời B)

- **Đường đi.** Server đẩy `[5,{cmd:10000, Js:[{gid, b, aid, J, ae?, mpt?}]}]` sau lệnh `lobbyPlugin 10001` của client
  (`HOP-DONG-TAI-XIU.md` §3, dòng 80 và 98) [AGENT] WMH:142-159.
- **Lưu trữ.** `MiniGameData.addListJackPot` gom theo `gid`, rồi tìm dòng theo `(b, aid)` và **ghi đè từng dòng**. Dòng không có
  `gid` bị bỏ qua [AGENT] MGD:110-135. Vì thế có thể gửi một phần danh sách, nhưng dòng đã gửi thì không bao giờ bị xoá.
- **Bảng hũ (`JackpotsNode`).**
  - Mỗi dòng của bảng tìm phần tử có `Js[e].gid.toString() == "206"` và `b.toString() == mucCuoc`. Phần tử thiếu `gid` ⇒ **TypeError**
    [AGENT] `T588/JackpotContent.ts:39-50`.
  - Cấu hình có dòng Trên Dưới ở ba mức "1000", "10000", "100000" [AGENT] `_frompack/configJackpotsNode_c1fc081d.json:76-80, 491-495, 676-680`.
  - Bấm một dòng ⇒ mở Trên Dưới ở đúng mức đó (§2).
- **Icon sảnh.**
  - Icon kiểu "Mini" có 3 nhãn [AGENT] `_frompack/configLobby_3b7c5b6e.json:102-125`; LVC:511-528.
  - `UP_DOWN` có `jackpotKeys` rỗng và nằm trong `sorts` [AGENT] JCM:22, 58-61, 163.
  - Client sắp danh sách theo `betting` rồi lấy **3 mức cuối** [AGENT] LVC:1076-1154.
  - ⇒ Nếu gửi cả 5 mức cho gid 206, icon hiện 50K / 100K / 500K, và cứ thế suốt phiên vì không dòng nào bị xoá [SUY].
  - Muốn icon hiện 1K / 10K / 100K như Sunwin thì `10000` chỉ được gửi ba mức đó [SUY]. Sunwin cũng chọn đúng ba mức này
    (`docs/HOP-DONG-TREN-DUOI.md` §9; [AGENT] `Platform.Api/ClientConfig/ClientConfigEndpoints.cs:138`).
  - `jackPotDefault` chỉ dùng khi game đang ở trạng thái "sắp ra mắt" [AGENT] LVC:521-525.
- **Nguồn số liệu.** Mức hũ cho icon đã có sẵn: `TrenDuoiHistoryStore.ReadIconPoolsAsync`, ba mức 1000 / 10000 / 100000
  [AGENT] `ClientConfigEndpoints.cs:138`. Đời B chỉ cần đóng gói lại thành khung `10000`.
- **Đã làm (Pha 3 C6, 2026-12-14).** Khung `10000` của host đời B có ba dòng `{gid:206, b, aid:1, J}` (1K, 10K, 100K) sau các dòng slot,
  khi game 206 mở. Đẩy lại ở nhịp đọc 2 s của bơm hũ sảnh khi số đổi. Không gửi `ae`, `mpt`.

## 7. REST

Mọi địa chỉ đến từ cấu hình khởi động [AGENT] GCM:754: `bet_history_url` → `getSlotsTransactionURL`; `top_user_url` → `getTopUpDownURL`;
`dua_top_tx` → `duatopTxURL`; `jackpot_history_url`. Danh sách khoá cũng có trong `HOP-DONG-DANG-NHAP.md`:220-221.

| Nút | Lời gọi | Client đọc | Nguồn |
|---|---|---|---|
| Lịch sử chơi (LSC) | `GET {bet_history_url}/?from=<(trang−1)·6>&size=6&game_id=vgmn_206`, header `X-TOKEN: <session_id>` | `{data:[{_source:{id, created_time_ts, game_stake, game_winlost, amount_after?, game_ticket_status?, game_name?, created_time}, result}], total}`. `data` null ⇒ "Không thể kết nối đến máy chủ, xin thử lại." `game_winlost` > 0 hiện "Thắng", < 0 hiện "Thua", 0 hiện "Hoà". `game_ticket_status` ∈ Win, Lose, Draw, Opened, Running, BET, Cancel, REFUND | [AGENT] CTG:679-691; SLC:57-129; CLC:29-56; `T606/GameHTTPManager.ts:139-173`; prefab `numItemPerPage = 6` |
| (cùng popup LSC) | Khối "tự xoá lịch sử": `GET deleteLSCConfig.url` khi mở; `POST {clear_bet_history:true}` khi xoá | `code === 200`, `data[0].bet_retention_time` | [AGENT] `T627/AutoDeleteHistory.ts:43-63, 80-92`; `T607/RMCDeleteLSCConfig.ts:12-15`; `LSCView.prefab` có nối `autoDeleteHistory`. **Chung mọi popup LSC**, đã ghi ở `HOP-DONG-DANG-NHAP.md`:258 |
| Lịch sử nổ hũ (LSH) | `GET {jackpot_history_url}?game_id=206&offset=…&limit=6`, **không** X-TOKEN | `{data:[{timestamp, content:{displayName, betting, jackpot \| jackpotCredit, gameId}}], total}`; tiêu đề "LỊCH SỬ NỔ HŨ" | [AGENT] CTG:714-726; SLH:34-50; CLH:37-84 |
| Xếp hạng | `showPopupXepHangGame(206)` đổi gid thành `vgmn_206`. Gid này không thuộc `isEnableChooseType` ⇒ `POST {dua_top_tx}?type=turnover&from=0&size=20&gid=vgmn_206`, thân `{}`. Ở chế độ webcc: `GET {top_user_url}?type=turnover&from=0&size=20&gid=vgmn_206` | `data[].{fullname, game_winlost \| total, uid, username}`. Dòng có `game_winlost < 0` bị bỏ. Có `event` ⇒ giao diện "đua top". Tiêu đề "CAO THỦ TRÊN DƯỚI" | [AGENT] CTG:692-695; PXH:183-184, 318-319, 361-363, 372-409, 410-416, 460-495, 755-811; CPM:862-890 |
| Luật | Màn ngang: ảnh `Help/PopupHelpCaoThap`, không gọi REST. Màn dọc: `showPopupFAQRemote("updown")`, cần khoá `popupFAQRemoteConfig.updown`; thiếu ⇒ "Không thể kết nối đến máy chủ. Xin Thử lại!" | — | [AGENT] CTG:727-735; CPM:721-722, 786-787, 1973-2009; `HOP-DONG-DANG-NHAP.md`:248 |

- **Đã làm — lịch sử chơi (Pha 3 C7a, 2026-12-14).** `GET /api/history/bets/?from=&size=&game_id=vgmn_206` (khoá profile
  `bet_history_url`). Bộ đọc mới `TrenDuoiHistoryStore.ReadPlayerSessionsAsync`.
  - Mỗi dòng một **phiên** của chủ `X-TOKEN`, mới nhất trước; phiên đang mở cũng hiện. `total` = số phiên của người đó.
  - `_source`: `id` = sid phiên; `created_time_ts` = lúc bắt đầu, epoch ms; `game_stake` = mức cược;
    `game_winlost` = (tiền nhận khi dừng, nếu dừng) + hũ − mức; `game_ticket_status` = Win / Lose / Draw. Phiên đang mở gửi `Running` và
    `game_winlost` 0; ô bảng hiện "Chưa Có Kết Quả" và "-".
  - Không gửi `game_your_bet`, `result`, `amount_after`, `game_name`, `created_time`.
- **Đã làm — lịch sử nổ hũ và xếp hạng (Pha 3 C7b, 2026-12-14).** Cùng hai đường với Mini Poker và Kim Cương (`SimmsJsonRest.Boards.cs`;
  `HOP-DONG-MINI-SLOT.md` §7.2–7.3).
  - `GET /api/history/jackpots?game_id=206&offset=&limit=` (khoá `jackpot_history_url`), không token. Bộ đọc mới
    `TrenDuoiHistoryStore.ReadJackpotPopsAsync`: các phiên có `jackpot_won`, mới nhất trước. Mỗi dòng `{timestamp, content:{displayName,
    betting, jackpot, gameId: 206, sessionId}}`. `timestamp` = lúc bước nổ hũ được lật (`trenduoi_step.at`); `displayName` = tên hiển
    thị, không bao giờ tên đăng nhập; không có `symbols`. Phiên P7b đã nén thì mất khỏi danh sách, như bảng xếp hạng Sunwin
    (`ReadBoardAsync`). Từ 26/12 trộn thêm lần nổ của người ảo (`TrenDuoiVirtualPops`; `HOP-DONG-MINI-SLOT.md` §7.2), bật tắt theo
    ô "Top ảo" của game 206 ở trang Bot & bàn ảo.
  - `POST /api/history/top?…&gid=vgmn_206` (khoá `dua_top_tx`), có `X-TOKEN`. Bộ đọc mới `TrenDuoiHistoryStore.ReadDayWinnersAsync`:
    mỗi người một dòng, ròng của các phiên **kết thúc** trong ngày nghiệp vụ hôm nay (`ended_at` qua `ix_trenduoi_session_ended`, V181;
    ròng như lịch sử chơi: tiền nhận khi dừng + hũ − mức). Phiên đang mở chưa có kết cục nên không tính. Chỉ ròng > 0; `uid`, `username`
    = `fullname` = tên hiển thị, `game_winlost`. Từ 26/12 có cả người ảo (`../../THIET-KE-QUAN-LY-BOT.md` §16.4).
- **Luật màn dọc (`popupFAQRemoteConfig.updown`): không phục vụ (lead cổng, C7b 14/12).** Hai lý do:
  - như MP và KC, ảnh 1195×671 bị cắt trong popup màn dọc rộng 614 px (`HOP-DONG-MINI-SLOT.md` §7.4);
  - riêng Trên Dưới, ảnh luật có sẵn `resources/Help/luatCHoiTrenDuoi.png` lệch luật đang chạy ở phần hũ. Ảnh ghi: "Khi người chơi
    thắng liên tiếp trong cùng một phiên chơi và sở hữu bất kỳ 3 trong 4 con Át (A). Thì khi đó người chơi sẽ Nổ Hũ và người chơi sẽ
    nhận 100% quỹ thưởng". Server làm khác ở ba chỗ:
    - mỗi lá rút từ nguyên bộ 52 lá (`backend/src/Games.TrenDuoi/Card.cs:50-51`), nên cùng một con Át có thể ra hai lần và vẫn đếm 2;
      không phải "3 trong 4 con Át";
    - Át của lá đầu được đếm (`backend/src/Games.TrenDuoi/SessionRules.cs:53`), mà lá đầu không do thắng mà có;
    - Át ra ở ván hoà cũng được đếm (`SessionRules.cs:74-77`; Q1 hoà, chủ duyệt 2026-11-01), mà hoà không phải "thắng".
  - Những chỗ khớp: năm mức 1K / 10K / 50K / 100K / 500K (`SessionRules.cs:38`); nổ hũ trả cả quỹ (`TrenDuoiSessionStore.cs:344, 352`);
    mỗi lượt 120 s (`TrenDuoiRecords.cs:26`); hết giờ thì server đoán thay theo hướng ngẫu nhiên (`SessionRules.cs:93`).
  - Không đổi luật (lead cổng). Ảnh không được phục vụ nên người chơi không đọc thấy câu sai. Nút luật màn dọc hiện popup có sẵn "Không
    thể kết nối đến máy chủ. Xin Thử lại!". Đề xuất vá client cho màn dọc chờ chủ (`HOP-DONG-MINI-SLOT.md` §7.4).
- **Sunwin.**
  - Dùng `services.sa ?command=fetchUpdownBettingHistory`, mỗi dòng **một lá** (`sessionId, betting, credit, createdTime, itemId,
    predictId, turn`) [AGENT] LET:18-25, 47-55.
  - Và `?command=fetchSpinBoard`, gồm các dòng "Nổ hũ" và "Thắng lớn" [AGENT] LET:27-34, 57-63; `Platform.Api/Lobby/LobbyEndpoints.cs:104-105`.
  - Đời B không dùng hai lệnh này.
- **Khác Tài Xỉu.** Xếp hạng Tài Xỉu đi qua `urlRanking` (`HOP-DONG-TAI-XIU.md` §6), vì gid 100 nằm trong `isEnableChooseType`
  (PXH:361-362, 416-427). Gid 206 không nằm trong đó, nên xếp hạng Trên Dưới đi qua `dua_top_tx` [AGENT] PXH:460-463.

## 8. So với Sunwin

| # | Mục | Sunwin | Đời B | Kết luận |
|---|---|---|---|---|
| 1 | Codec | MessagePack hoặc JSON (`HOP-DONG-TAI-XIU.md` §7) | Chỉ JSON [AGENT] WHB:419 | KHÁC (chung TX) |
| 2 | Phong bì lên | `[6,…]`, type số [AGENT] TDMH:112 | `["6",…]`, type chuỗi [AGENT] UDR:20 | KHÁC (chung TX; [AGENT] `SocketConnection.cs:343`) |
| 3 | Zone, plugin, cmd | `MiniGame` / `updownPlugin` / 1500–1504 [AGENT] TDF:12-21 | Như Sunwin [AGENT] UDR:20; UDM:1-7 | GIỐNG |
| 4 | Thân 1500–1503 gửi lên | [AGENT] TDC:128, 173, 229, 273-290 | [AGENT] UDR:19-49 | GIỐNG từng ô |
| 5 | Lúc gửi 1500 | Mở cửa sổ; 3 s sau thua hoặc dừng; sau đăng nhập lại [AGENT] TDGV:216-217, 261, 352, 469 | Chỉ khi mở cửa sổ [AGENT] CTN:59-69 | KHÁC |
| 6 | Định tuyến khung xuống | Dải 1500–1599 → Trên Dưới [AGENT] MGNC:904 | Mọi khung → mọi game; lọc theo `gid` [AGENT] MGN:894-911; CTG:228 | KHÁC (va chạm Đào Vàng, §4.4) |
| 7 | Ô của 1500 xuống | `Js`, `ss{items,sid,crd,b}`, `up`, `down`, `rmT` [AGENT] TDF:51-75 | Cùng các ô, thêm `event` tuỳ chọn [AGENT] CTG:231-241 | GIỐNG thân |
| 8 | 1500 không `ss` | Về đầu (`resetAll`) [TỰ ĐỌC] TDGV:384 | Không về đầu [TỰ ĐỌC] CTG:474-475 | 🔴 **KHÁC lớn** (§4.2) |
| 9 | Mức cược khi khôi phục | Đặt `bet = ss.b` rồi tô nút [AGENT] TDGV:399-400 | Đổi toggle, không đổi `mCurrentBet` [AGENT] CTG:479-485 | KHÁC (lỗi client) |
| 10 | 1501 xuống | [AGENT] TDF:78-96 | [AGENT] CTG:244-257 | GIỐNG |
| 11 | 1502 xuống | [AGENT] TDF:99-122 | [AGENT] CTG:258-271 (bỏ `b`, `aid`, `sid`) | GIỐNG thân |
| 12 | 1503 xuống | `{crd}` [AGENT] TDF:125. Client hiện câu thắng, 3 s sau gửi 1500 và đọc số dư [AGENT] TDGV:443-473 | Hiện "+crd", 1,5 s sau `resetAll`, không gửi gì [AGENT] CTG:305-317 | GIỐNG thân, KHÁC nhịp |
| 13 | Thua | 3 s sau gửi 1500 và đọc số dư [AGENT] TDGV:342-355 | 1,5 s sau `resetAll`, không gửi gì [AGENT] CTG:628-648 | KHÁC nhịp |
| 14 | 1504 và `Js` | Khớp theo `aid` + `bet` [AGENT] TDGV:527 | Thay cả danh sách, sắp theo `b`, chỉ số = toggle [AGENT] CTG:505-512 | GIỐNG thân; KHÁC cách đọc. Server đã gửi đủ 5 mức [AGENT] TDN:158 ⇒ dùng được |
| 15 | Nguồn mức cược | Hằng `chip_values` [AGENT] TDGV:52 | `Js[].b` [AGENT] CTG:518 | KHÁC. Phải gửi đúng `SessionRules.Stakes` [AGENT] `SessionRules.cs:38` |
| 16 | Lỗi `cmd 1` | `mgs` rỗng ⇒ "Đã có lỗi xảy ra.!" [AGENT] MGNC:892-897 | Rỗng ⇒ im lặng; `c` quyết định chỗ hiện [AGENT] MGN:943-968 | KHÁC nhỏ. Server luôn gửi `mgs` khác rỗng [AGENT] TDF:132-136 ⇒ dùng nguyên |
| 17 | Đồng hồ | 120 s [AGENT] TDGV:142 | 120 s [AGENT] CTG:24, 649-661 | GIỐNG |
| 18 | Khoá mũi tên 0,5 s | [AGENT] TDR:34-39 (dẫn TDGV) | [AGENT] CTG:359-360 | GIỐNG (`Quiet` dùng được) |
| 19 | Mã lá | TIENLEN [AGENT] TDGV:334 | TIENLEN [AGENT] CTG:418 | GIỐNG |
| 20 | Số dư | `310` qua outbox + client tự đọc | `317` trên socket card; client không tự đọc [AGENT] MGN:872-885 | KHÁC (chung TX) |
| 21 | Gửi lại 1500 sau khi nối lại | Đã vá [AGENT] TDGV:166, 216-217 | Không có (lệnh grep ở §2) | KHÁC. Đề xuất vá cùng kiểu |
| 22 | REST lịch sử | `fetchUpdownBettingHistory`, mỗi dòng một lá [AGENT] LET:18-25 | `bet_history_url`, dạng `_source` [AGENT] SLC:57-129 | MỚI |
| 23 | REST xếp hạng | `fetchSpinBoard` [AGENT] LET:27-34 | `dua_top_tx` / `top_user_url` [AGENT] PXH:381-495 | MỚI (C7b: `dua_top_tx`, ròng trong ngày nghiệp vụ, §7) |
| 24 | Lịch sử nổ hũ | Không có popup riêng | `jackpot_history_url` [AGENT] SLH:34-50 | MỚI (C7b, §7) |
| 25 | Hũ sảnh | REST, 3 mức [AGENT] `ClientConfigEndpoints.cs:138` | Khung `10000` [AGENT] WMH:142-159; MGD:110-135 | KHÁC (chung TX/Slot) |
| 26 | Luật | Ảnh `lc_td.png` | Ảnh màn ngang + FAQ remote màn dọc [AGENT] CTG:727-735 | KHÁC (cấu hình) |

**Ước lượng dùng lại** [SUY: đếm theo thành phần, không đếm dòng]:
- Dùng lại nguyên, khoảng 85–90% mã Trên Dưới hiện có:
  - luật thuần `Games.TrenDuoi`;
  - `TrenDuoiSessionStore`, gồm sổ cái, ký quỹ B, chống trùng và hạn giờ;
  - vòng quét hết giờ; bot giữ hũ; can thiệp admin; đối soát;
  - `TrenDuoiFrames`: thân khung giống từng ô;
  - phần đọc lệnh `TrenDuoiBody` và ngân sách;
  - người kể và watch: đẩy 1502, 1503, 1504.
- **Phải viết cho đời B** (trạng thái 2026-12-14 ở cuối mỗi mục):
  1. Đọc type chuỗi `"6"`, chỉ JSON, ping đời B. **Chung với TX** (phương ngữ socket mini). Xong (1.3).
  2. Đẩy `317` trên socket card khi số dư đổi. **Chung với TX.** Xong (C2); C5 thử bằng e2e Trên Dưới: 317 sau bắt đầu và sau dừng.
  3. Ngữ nghĩa "về đầu" thay cho 1500 không `ss` khi dùng làm lời sửa (§4.2). **Riêng Trên Dưới**: một nhánh nhỏ chọn khung theo cổng,
     cộng một cờ "lời chào / lời sửa" trên watch. Hoặc bỏ hẳn bước này nếu chọn vá client (c). **Bỏ**: chủ chọn (c).
  4. Ba REST:
     - `bet_history_url`: lớp chung cho game mini đời B, cộng một bộ đọc Trên Dưới theo phiên;
     - `jackpot_history_url` với `game_id=206`;
     - `dua_top_tx` / `top_user_url` với `gid=vgmn_206`.
     Ba REST này **mới hẳn**. Bước 7 của thiết kế (C7). Xong: lịch sử chơi (C7a), lịch sử nổ hũ và `dua_top_tx` (C7b). `top_user_url`
     chỉ cho lối webcc, vẫn không gửi.
  5. Mục gid 206 trong khung `10000`, chỉ ba mức. Thuộc lớp hũ sảnh đời B. Bước 6 (C6).
  6. Cấu hình khởi động: các URL ở §7 và `popupFAQRemoteConfig.updown`. Bước 7 (C7). Xong các URL; `updown` không phục vụ (§7).
  7. Vá client, tuỳ chọn: gửi 1500 sau khi đăng nhập lại; đặt `mCurrentBet` khi khôi phục; (c) ở §4.2. Cả ba đã phát hành 17/12
     (`T088/CaoThapGame.ts:136-152`, `:498`, `:519`; `THIET-KE-SOCKET-MINI.md` §3.4).
  - **Đã nối (C5, 2026-12-14):** host đời B nhận lệnh Trên Dưới của Sunwin (`TrenDuoiCommands.Declared` trong
    `ZoneCommands.ForGenerationB`); khung, người kể, watch, sổ cái dùng nguyên. Thử: e2e JSON trên socket thật (bắt đầu, đoán, dừng, hết giờ
    máy đoán thay, lệnh lỗi thời sau khi phiên hết, socket nối lại).

## 9. Hitclub khác gì

- **Lệnh so.** Raw: `diff "$G/$f" "$H/$f"`. Chuẩn hoá: `diff <(sed -E 's|T[0-9]{3}|T###|g' "$G/$f") <(sed -E 's|T[0-9]{3}|T###|g' "$H/$f")`.
  Dấu phân cách của `sed` là `|`, không phải `#`.
- **Bằng chứng chuẩn hoá đã chạy.** Cả hai client đều in ra `import BaseMinigameController from "../T###/BaseMinigameController";`.
  Ví dụ trong lượt này: `UpDownRequestHandle` raw khác ở dòng 1 (`T642` → `T643`), mã thoát 1; sau chuẩn hoá mã thoát 0.
- **Đối chứng dương.** `WSMiniGamesHandle` vẫn KHÁC sau chuẩn hoá: dòng 6, và dòng 151 của Hitclub phát thêm `GetJackpotData`
  ⇒ phép chuẩn hoá không xoá khác biệt thật.
- **Kết quả.**
  - **Giống từng byte:** `UpDownMessage`, `BaseMinigameController`, `JackpotContent`, `WebSocketConnecter`, `MineSweeperMessage`,
    `TrenDuoiScene`. Prefab `CaoThapGame`, `CaoThapGame_portrait`, `contentLsc`, `configJackpotsNode.json`, `TrenDuoi.fire`.
  - **Chỉ khác số `T###`:** `CaoThapGame` (import dòng 6-7, 9, 15), `CaoThapMinigameNode`, `UpDownRequestHandle`, `WSHandlerBase`,
    `BaseUIMinigameNode`, `SlotLSCView`, `SlotLSHView`, `JackpotsNode`, `JackpotItem`, `MiniGameData`, `GameCardSprite`, `GameHTTPManager`,
    `MineSweeperController`, `MiniGameSceneBase`.
  - **Khác thật, nhưng không chạm dây Trên Dưới:**
    - `MessageCardGameHandler`: đổi thứ tự enum. `UP_DOWN = 206` / `"vgmn_206"` giữ nguyên (Hitclub dòng 102 / 152).
    - `MiniGameNode`: chỉ khác vị trí icon. Phần phát khung và `onErrorMessage` giống (Hitclub 424, 867, 889, 938).
    - `PopupXepHangGame`: đổi thứ tự `if`. Nhánh `UP_DOWN` và đường `dua_top_tx` giống (Hitclub 185-186, 320, 363, 412, 463).
    - `TableCellLSCKimCuong`: màn dọc truyền `" "` thay cho `false`.
    - `TableCellLSH`: thêm âm thanh bấm.
    - `JackpotConfigManager.sorts`: thêm `HAC_HONG`.
    - `BaseScene`: không đọc `As.chip`.
    - `CommonPrefabsManager.showPopupMessageUtil`: thêm một dòng warn.
    - `GameUtils.convertTimeToString`: thêm tham số dấu phân cách.
    - Prefab `LSCView`, `LSHView`, `contentLSH`: chỉ khác hình ảnh (spriteFrame, size, opacity). So cấu trúc component và nhãn: không khác.
    - Tập 70 dòng tham chiếu tới Trên Dưới ở mỗi client chỉ khác đúng dòng `sorts`.
- **Kết luận.** Dây Trên Dưới của Hitclub **giống hệt** Go88. Hai cổng dùng chung một hợp đồng.
- **Tài liệu lệch, đã sửa.** `HOP-DONG-TAI-XIU.md` §8 từng xếp `UpDownRequestHandle`, `MiniGameData`, `JackpotsNode` vào nhóm
  "giống hệt Go88". Thực ra ba tệp này khác ở dòng import (`T642` → `T643`; raw mã thoát 1, chuẩn hoá mã thoát 0). Lượt so lại thấy thêm
  4 tệp như vậy. §8 đã sửa cùng ngày.

## 10. Câu hỏi mở

1. **Đã chốt 2026-12-13: (c)** (§4.2). **Cách "về đầu" cho đời B** (§4.2): (a) server gửi `1503 {crd:0}` làm lời sửa, cần cờ "lời chào / lời sửa" trên watch; (b) gửi
   `1501 {mgs}` (thêm popup); (c) vá client để `resInfoGame` gọi `resetAll` khi không có `ss` (server giữ nguyên như Sunwin, nhưng phải
   build lại client Go88 và Hitclub). Đề xuất của người lập: (c), cộng (a) làm lưới an toàn cho tới khi bản client mới phát hành [SUY].
2. **Vá client:** có gửi 1500 khi socket mini đăng nhập lại không (khuôn Keno)? Có sửa `mCurrentBet` khi khôi phục không (§4.3)?
3. **Lịch sử LSC:**
   - mỗi dòng là một phiên hay một lá?
   - `game_stake` = cược? `game_winlost` = tiền trả về trừ cược?
   - phiên đang mở có hiện không (`game_ticket_status: "Running"`)?
   - `created_time_ts` tính bằng ms (`new Date(t)`, `T606/GameUtils.ts:900-905`)?
   - ô `result` có cần không (CLC không đọc ô này)?
4. **Xếp hạng:** `type=turnover` xếp theo tổng cược hay theo `game_winlost`? Có gửi `event` (giao diện "đua top") không? Đề xuất: không.
5. **Lịch sử nổ hũ:** gửi `content.jackpot` hay `jackpotCredit`? `timestamp` theo đơn vị nào? Nguồn đề xuất: các bước có `iJ` trong kho bước.
6. **Đã chốt 2026-12-13: ba mức** như Sunwin (`THIET-KE-SOCKET-MINI.md` §3.4); `ae`, `mpt` theo lớp hũ sảnh đời B ở bước 6.
   **Hũ sảnh:** gid 206 gửi ba mức 1K / 10K / 100K (khớp bảng hũ và Sunwin) hay cả năm mức? Có cần `ae`, `mpt` không?
7. **Đào Vàng (nhóm C):** khi làm game này phải xử va chạm 1500–1504 (§4.4). Cách: vá `MineSweeperController` lọc theo `gid`, hoặc chặn
   bằng cách khác. Server không biết cửa sổ Trên Dưới đã đóng.
8. **`event` của 1500:** không gửi (client không dùng `url`) — xin chốt.
9. **FAQ màn dọc:** nội dung của `popupFAQRemoteConfig.updown` lấy từ đâu? Hay ẩn nút luật ở màn dọc?
   - **Đã chốt (lead cổng, C7b 14/12):** không phục vụ; ảnh có sẵn lệch luật hũ và bị cắt ở màn dọc (§7). Vá client chờ chủ.

Số dòng TDGV trong tệp này theo client Sunwin `main` `6050c506`. `docs/HOP-DONG-TREN-DUOI.md` và `docs/THIET-KE-TREN-DUOI.md` từng dẫn số
của bản trước vá #21 và #60a: lệch +2 từ dòng 165, +8 từ dòng 210, +10 từ dòng 530 của bản đó. Hai tệp đã đưa về cùng bản với tệp này
ngày 2026-12-13.
