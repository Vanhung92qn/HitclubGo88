# Hợp đồng dây — Keno (họ game) · bản cc30 (gid 415, bundle `cc30-keno-3995`)

> 🗄️ **[LƯU-TRỮ — Keno 415 (dây cc30 của Sunwin) bỏ ở gói 2D, 2026-12-17; mã của nó không còn.]** Giữ vì hợp đồng Keno 2415
> (`../cong/go88/HOP-DONG-KENO.md` §9) so với dây này.

Ngày: 2026-11-05 · Trạng thái: 🟢 HIỆN HÀNH — **ĐÃ DUYỆT 2026-11-05** (cùng `THIET-KE-KENO.md` §10); hợp đồng dây client của họ Keno, đọc từ mã client.

**Nguồn:** mã client `C:\SourceCode\Client\assets\` (repo Client, chỉ đọc). Ký hiệu:
- không nhãn = **[TỰ ĐỌC]**: người lập tự mở dòng đó ngày 2026-11-05;
- **[AGENT]** — lượt trinh sát chỉ-đọc cùng ngày dẫn dòng, chưa tự mở lại (phải tự đọc trước khi cài phần dựa vào nó);
- **[ẢNH]** — đọc từ ảnh luật trong bundle; **[TÍNH]** — tính chính xác bằng liệt kê (kịch bản ở §8.4);
- **[ĐỀ XUẤT]** — client không quy định, server chọn (số chốt ở thiết kế).

Chưa bắt khung bản live nào ⇒ mọi tham số game (thời lượng, tỷ lệ, trần) là đề xuất ở thiết kế, không phải số đo. Bundle **chưa từng chạy
với server** (bản build có sẵn ở `Client/build/web-mobile/assets/cc30-keno-3995/`).

**Viết tắt** (gốc `Client/assets/`; `K/` = `cc30-keno-3995/_restored_scripts/`, `CC/` = `cc-common/_restored_scripts/`):

| Viết tắt | Tệp | | Viết tắt | Tệp |
|---|---|---|---|---|
| CFG / GS / GW | `K/r000/Config3995.ts` / `GameState3995.ts` / `GameWriter3995.ts` | | BGS / BGT | `CC/r023/BTGameState.ts` / `BTGameStateTable.ts` |
| BW / PW / DR | `K/r000/BetWriter3995.ts` / `PlayerWriter3995.ts` / `Director3995.ts` | | BGW / CBG | `CC/r025/BTGameWriter.ts` / `CC/r023/bt-betting-gate.ts` |
| GD / BS / EBS | `K/r010/GameDirector3995.ts` / `BettingState3995.ts` / `EndBettingState3995.ts` | | CBM / BTC | `CC/r023/bt-betting-gate-manager.ts` / `CC/r025/BTConfig.ts` |
| SR / FS | `K/r010/ShowResultState3995.ts` / `FinishState3995.ts` | | HS / HB / HR | `HOP-DONG-SICBO.md` / `HOP-DONG-BACCARAT.md` / `HOP-DONG-ROULETTE.md` |
| GBM / BG | `K/r003/betting-gate-manager3995.ts` / `betting-gate3995.ts` | | PHE | `K/r009/PopupHelp3995.ts` |
| BSP / GTB / GTI / CB | `K/r003/BallSelectedPanel3995.ts` / `GateTicketBox3995.ts` / `GateTicketItem3995.ts` / `CompoBet3995.ts` | | | |
| RL / TI / TS | `K/r002/ResultLayer3995.ts` / `TicketInfo3995.ts` / `TicketSlot3995.ts` | | | |

## Mục lục
1. Bản đồ và mở game · 2. Vận chuyển · 3. Lệnh client gửi · 4. Khung server gửi · 5. Ngữ pháp ô và đơn vị tiền · 6. Vòng đời, thời lượng ·
7. REST · 8. Luật: bi, cửa, vé · 9. Hũ JP6 / JP8 · 10. Giống và khác Sicbo, Baccarat, Roulette · 11. Đừng nhầm

---

## 1. Bản đồ và mở game

| Hạng mục | Giá trị | Nguồn |
|---|---|---|
| gid → bundle | 415 `KENO` → `cc30-keno-3995`, scene `R3995L`, ảnh nạp `keno.png` | `base/_restored_scripts/r000/Define.ts:51, 408, 588-593`; `r000/GameInfo.ts:170-172` |
| Sảnh | đã bật: `{"gameID": 415, "prefabName": "data/prefabs/ico_keno", "position": 3, "type": 1, "isEnable": true}`; `ico_keno.prefab:522` mang `gameID: 415` [AGENT] | `deploy/client/available-games.json:51` |
| Mã dịch vụ trên dây | `"3995"` (khác gid) | CFG:34-37 |
| Bàn | 7 ghế (`MAX_SEAT` nền, Keno không ghi đè) | BTC:277; GD:279 |
| Khung chung | `GameState3995` kế thừa `BTGameStateTable` — cùng máy lệnh, hàng đợi, Panic_Mode như Sicbo | GS:17, 28-41 |
| Cấu hình từ xa | dùng chung mọi bundle cc30 (`/cc30/config.json`) | HB §2, HS §1 |
| Kênh phụ | `presence-<tableId>` và `presence-3995-notify` | GS:112-124 |
| Chat | ngưỡng số dư nền 20K (`CHAT_CONFIG.LIMIT_CHAT_MONEY`), chữ gợi ý riêng Keno (`CHAT_SUGGEST`) | BTC:260-262; `K/r009/ChatPopup3995.ts:448, 603`; CFG:55 |
| Hai scene | `R3995L.scene` là scene của gid 415 (dòng trên); nối lại nạp `"R" + serviceId + "L"` (BGS:1777-1782) [AGENT]. `R3995.scene` không được mở | |

⇒ Không thấy cần vá client để kết nối. Bundle chưa chạy lần nào: bước A0 của thiết kế phải chạy thử thật (như Roulette).

## 2. Vận chuyển

Y hệt HS §3 (engine.io v3, `socket-info`/`sId`, khoá XOR, `q52` lên, `"2"`/`"1"` xuống, ack, `eid`/`id` duy nhất, kênh `presence-*`): cùng thư viện
`game-network`. Khác duy nhất: `serviceId`, `chatServiceId`, tiền tố kênh là `"3995"`.

Đổi tên ngắn → dài (GS:81-99), **như Baccarat** (Roulette có thêm `pss`/`psm`, Keno không):
- bảng: `v→version`, `tId→tableId`, `tbd→tbds`, `lbd→lbds`, `cp→cps`, `gwr→gwrs`;
- người: `v→version`, `tId→tbId`, `pbd→pbds`, `gwr→gwrs`, `ttb→ttbam`, `tbr→tbrs`, `pwr→pwrs`.

⇒ server ghi tên ngắn như Baccarat; ô ngoài danh sách ghi đúng tên client đọc (`bn`, `bnw`, `br`, `sw`, `nrs`, `hn`, `er`, `ron`…).

## 3. Lệnh client gửi

Cùng bảng HS §4 (`client-join-game-request`, `glt`, `client-leave-table-request`, `get-chat-history`, `chat-message`, `client-state-request`), thay
`serviceId:"3995"`. Rời bàn khi đang có cược hay vé của ván đang chạy ⇒ client chỉ "đăng ký rời" (GS:100-107: đọc `pbds` **hoặc** `bn`). Riêng:

### 3.1 `client-betting-request` — cửa phụ 1..20 (lớp nền, BGT:516-574, không ghi đè)

`{serviceId, bettingDetails:[{type:<cửa>, betAmount:<xu>}], token, gn, idx, remains?, commandId}` — như HS §4:
- 🔴 `betAmount` = **TỔNG** của người chơi trên cửa (processing − fail, CBG:105-107); khoá chống trùng (người, `gn`, `idx`).
- Client tự dừng cược khi còn **1 s** tới `nt` của pha 1 (`getTimeStopBetting`, GS:78-80; Sicbo 2 s, Baccarat 3 s, Roulette 5 s); `fe0030` là lỗi cục bộ.
  Server vẫn tự kiểm giờ khoá.
- 🔴 **`remains` KHÁC Sicbo/Baccarat/Roulette.** Lớp nền xoá idx khỏi `_mapPendingMapNumber` khi có `cbr` (BGT:265-276) hay `ep` (BGT:300-321);
  Keno **ghi đè cả hai bộ xử lý mà không xoá** (GS:218-237, 241-263). Chỉ `_checkRemainCmdBets` (khi `mst` mang `idx` "cur:last") và
  `_clearBettingCache` (ván mới) dọn nó (BGT:424-440, 507-513). ⇒ `remains` của Keno = **mọi idx đã gửi trong ván** (kể cả đã nhận, đã bị từ
  chối) kể từ lần `mst` gần nhất. Quy tắc `BetRefusal.NamesARefusedRequest` của ba game kia áp vào Keno sẽ khoá **mọi** lệnh cửa phụ còn lại
  của ván sau một lần bị từ chối. ⇒ server **không** dùng `remains` để từ chối (chỉ ghi log) — thiết kế §4.5.
- 🔴 Lớp nền dựng lệnh từ `getAllSubmitingGate()` (CBM:215-224), **không lọc** cửa vé `ticket_<n>` mà Keno cất chung bản đồ (GBM:26-30,
  149-153). Vé đang chờ trả lời mà người chơi bấm phỉnh cửa phụ ⇒ lệnh có thể mang `{type:"ticket_<n>", betAmount}`. Server bỏ qua các mục
  `type` bắt đầu `ticket_` [ĐỀ XUẤT], xử phần còn lại.
- `bettingDetails[].type` là **khoá chuỗi của `mxa`** ⇒ `mxa` phải có đủ 1..21, thiếu một cửa thì client ném lỗi khi cược cửa đó (BGS:1814-1823;
  CBM:51-52 qua lớp con GBM).

### 3.2 🔴 `bet-number-request` — mua vé (KHÔNG có ở Sicbo, Baccarat, Roulette)

`{serviceId:"3995", bettingDetails:[{index, betAmount, numbers, save}], token, gn, commandId}` (GS:153-178). **Không có `idx`, `remains`.**

| Ô | Nghĩa | Nguồn |
|---|---|---|
| `index` | số thứ tự vé của người chơi trong ván, từ 1. Vé đầu của ván mới = 1, sau đó tăng một mỗi lần mua thành công **ở client** (kiểm cục bộ qua, chưa cần server) | GW:867-880; BS:570-574 |
| `numbers` | 2..8 số khác nhau trong 1..40 (mảng, phần tử là giá trị `BallItem.getNumber()`) | BSP:499-507, 508-510; CFG:130-141 (`NUMBERS_SLOT` 8, `MIN_BALL_TICKET` 2, `TOTAL_BALL` 40) |
| `betAmount` | **TỔNG** tiền của vé, xu (processing − fail): cộng các nấc `ron` người chơi bấm | GBM:48-59; BG:58-64; BSP:449-461 |
| `save` | ô "Lưu bộ số khi mua"; vé mua lại luôn `true` | BSP:428-437; BS:479-494 |

- Chỉ gửi khi bấm **MUA** (hoặc xác nhận mua lại): các nút tiền chỉ cộng ở client (BS:399-411, 386-392 `forceConfirm`; DR:84-110 → GS:179-201).
  Một lệnh mang **mọi vé đang đổi** (mua lại gửi nhiều vé một lần, GBM:48-59; BS:479-494).
- Client tự kiểm trước khi gửi (GS:137-152; GBM:102-148): đang pha cược, còn > 1 s, ví đủ, và **trần `mxa["21"]` cho tổng các vé CÙNG bộ số**
  (`_getTotalBetOnSameTicketNumbers` cộng vé đã xác nhận + vé trong lệnh có cùng chuỗi số). Thiếu `mxa["21"]` thì trần mặc định 20.000.000 (GBM:149-153).
- 🔴 **Vé không sửa được sau khi mua:** bấm vé hay "MUA VÉ +" luôn mở bảng chọn số cho `index` **kế tiếp** (GTB:309-327 → BS:375-379). Lệnh gửi lại
  của CommandManager mang cùng `commandId` (HS §4).
- **Mua lại** (nút "MUA LẠI n Vé", ×1 hoặc ×2): dùng lại **`index` và bộ số của ván trước**, tiền × hệ số (GW:946-965; BS:479-527, 581-591); chỉ hiện
  khi ván này chưa có vé nào (GW:934-940; BS:436-444).
- Trả lời:
  - `cbr` riêng với `cId` = **đúng commandId đó** (không nối `;`, §4.4) và hàng người có `bn` = mọi vé đã nhận của ván ⇒ client xác nhận vé
    (GS:202-237);
  - `ep` với mã cược thất bại (`0031 W2001 W2004 W2005 W2006 W2007 W2008 W2408 W2500 W29999 0101`, GS:238-240 — thêm W2005..W2007 so với nền) ⇒ mọi vé
    trong lệnh bị đánh dấu thất bại, 2 s sau gỡ khỏi bàn, tiền bay về ví (GS:241-263; BS:603-628);
  - không có gì trong 3 s ⇒ Panic_Mode (GS:167-175).
- Hết pha cược, vé chưa có xác nhận bị client gỡ (EBS onExitState → GD:717-725 `rollBackTickets`).

### 3.3 Lưu bộ số — REST, không phải socket

`POST action/3995/getSaveNumbers` với header `Authorization` = token thô (GS:264-286; CFG:142-145). Thành công ⇒ `DR:129-136` đọc `e.data` rồi
`.data.numbers`: rỗng ⇒ "Chưa có bộ số nào được lưu." (CFG:147); có ⇒ client **đảo** danh sách rồi mở popup. Hình dạng phần tử: §7.

## 4. Khung server gửi

### 4.1 `nlr` (vào bàn) và `mst` (trả `glt`) — GW:179-405, 407-455

Phong bì như HS §5.1 (khoá `userId` = dòng người, khoá `userInfo.tableId` = dòng bàn, `cId`/`commandId`; `mst` ghi cả hai ô commandId, HS §5.7).

| Dòng | Ô | Nghĩa | Nguồn |
|---|---|---|---|
| bàn | `gn`, `cs`, `ps`, `cp`, `tbd` | như Baccarat | GW:184, 194-196, 221-222, 378-390 |
| bàn | `rob` | phỉnh cửa phụ, **nghìn xu** | GW:200, 205, 1064-1068 |
| bàn | 🔴 `ron` | nấc tiền vé ("+10K"…), **nghìn xu** — thiếu ⇒ bảng mua vé không có nút tiền | GW:201, 206; GD:595 (`ballSelectedPanel.setupListBet`) |
| bàn | `gr` | tỷ lệ cửa phụ `"<cửa>\|1:<N>,…"` (§5) | GW:202, 207; BGW:140-150 |
| bàn | 🔴 `er` | bảng trả vé (§5, §8.3) — thiếu ⇒ vé không hiện tỷ lệ, popup luật trống | GW:203, 209, 1070-1090 |
| bàn | `mxa` | trần mỗi cửa 1..20 + **`21` = trần vé**, xu; dựng cửa cược **lần đầu** | GW:204, 211; BGS:1814-1823; GS:125-132 |
| bàn | `ja` | tiền hai hũ `"6:<tiền>,8:<tiền>"` | GW:215-216, 1092-1104; GD:631-636 |
| bàn | `hc` | bi nóng / lạnh trên bảng chọn số | GW:218-219, 1015-1025; BSP:767-779 |
| bàn | `rh` | cầu trên bàn: tối đa **12** mã `1` Tài (bi đỏ) · `2` Xỉu (xanh) · `3` Điểm 205 (vàng), **mới trước** (ô 0 có viền sáng); mục thứ 13 ⇒ lỗi | GW:186-188, 509-512; `K/r001/TableHistory3995.ts:78-133, 203-222`; scene `itemSpriteFrame` = `ball_red, ball_blue, ball_yellow` |
| bàn | `lhr` | ván trước `"<b1,…,b10>:<tổng>:<loại>"`: bi theo **thứ tự hiện** (ảnh luật: tăng dần), tổng in trên bảng kết quả trước; `<loại>` không ai đọc | GW:157-167, 341-348, 523-541; `K/r001/LastResultPanel3995.ts:58-71`; RL:136-145 |
| bàn | `lrb` | cùng 10 bi theo **thứ tự rút**: mỗi bi bay tới ô có **cùng chuỗi** trong `lhr` (`"5"` ≠ `"05"`) | GW:345, 527; `LastResultPanel3995.ts:72-97` |
| bàn **hoặc** người | `hn` | "soi số" hai hũ: số vé + bộ số mua nhiều nhất | GW:349-351 (`s.hn \|\| l.hn`), 1027-1051; GD:756-763 |
| người | `pi`, `pbd`, `ttb`, `idx` | như Sicbo (`idx` "cur:last", HS §5.1) | GW:190-193, 233-255 |
| người | 🔴 `bn` | vé đã nhận của ván: `"<index>\|<n1,n2,…>\|<tiền/100>;…"` | GW:238, 255-260, 882-898; GS:202-217 |
| người, pha 3/4 | `br`, `bnw`, `nwr`, `jpd`, `sw`, `lbr`, `gwr` | kết quả (như `pse`); có `br` ⇒ client hiện kết quả **bất kể pha** | GW:261-281, 391-402 |
| người, pha 4 | `cs`, `brs`, `nrs`, `pwr`, `wam`, `tam`, `tbr`, `prd`, `gt`, `jpw`, `ja` | như `pfe`; chỉ khi `cs` của **dòng người** = 4 | GW:282-325 |

- `rob`, `ron`, `gr`, `er`, `mxa` đọc mỗi lần `nlr`; `GATE_IDS`/trần cửa chỉ dựng lần đầu (BGS:1814).
- Hàng người ở pha 3/4 phải có `cs` (`"<pha>:st:nt"`) để client tính thời lượng (`nt − svt`, GW:321, 394).

### 4.2 `tsu` — đổi pha (kênh bàn) — GW:457-552

`{tId, v, gn, cs, cp, tbd, ps, hc?, ja?, mxa?, gr?, er?, hn?, rh?, lhr?, lrb?}`; `v` tăng ngặt (BGT:209-224).
- `gn` đổi hoặc `cs` lùi ⇒ client xoá ván cũ (GW:462-467).
- `gr`, `er`, `mxa` chỉ áp khi **chuỗi đổi** (GW:493-504).
- `hc` chỉ áp **một lần mỗi ván** (`!this._hotAndColdNumbers`, xoá ở ván mới GW:82, 513-516) ⇒ gửi ở `tsu` pha 0.
- `lhr` (+ `lrb`) ⇒ làm mới popup thống kê, đặt bi ván trước lên khay; khi `gn` đổi còn làm mới bảng kết quả trước (GW:523-541) ⇒ gửi ở `tsu` pha 0.
- `rh` đổi ⇒ cập nhật cầu (GW:509-512). `hn` ⇒ cập nhật ô soi số (GW:516-522). `ja` ⇒ đồng hồ hai hũ (GW:505-508).
- Pha 0, 1, 2 ⇒ lồng cầu chạy bi giả, giấu bi kết quả (GW:542; GD:783-786). Pha 0 xếp lại ghế, làm mới danh sách (GW:490-492).
- ✅ **Có `cs:3`** (khác Roulette): Keno có đủ 5 pha (GS:43-71).

### 4.3 `tbr` — tổng cược cả bàn — BW:23-60

`{tId, v, gn, tbd, lbd, psm?, hn?, ja?}` — như HS §5.3 (`lbd` = cược mới theo người, `"a"` cho người không ngồi; `v` không nhảy quá 1, BGT:226-245).
- `hn` có mặt ⇒ ô soi số cập nhật trong lúc cược (BW:29, 33-35). `ja` có mặt ⇒ đồng hồ hũ (BW:30-32).
- `tbd`, `lbd`, `psm`: xu/100 (BW:51; §5). `tbd` chỉ có cửa 1..20 (cửa 21 không có ô trên bàn).

### 4.4 🔴 `cbr` — xác nhận (riêng) — GS:218-237

Hàng người (§6 HS) + `cId`. Khác lớp nền (BGT:248-283):
- Client so `cId` **khớp nguyên** với một commandId đang chờ (`_bettingDetailsByCmdId[cId]` hoặc `_bettingDetailsNumberByCmdId[cId]`), **không tách `;`**
  (GS:223-224). Ô hẹn giờ 3 s chỉ cần `cId.includes(commandId)` (GS:167-175; BGT:550-557). ⇒ **mỗi lệnh một `cbr`, `cId` = đúng commandId của lệnh
  đó**. Ghép nhiều commandId bằng `;` như Sicbo ⇒ client không xác nhận lệnh nào, hết 3 s vào Panic_Mode.
- Bỏ qua nếu `gn` khác ván hoặc `v` không lớn hơn (GS:226-227). Đọc **chỉ `cId`** (lớp nền đọc `cId || commandId`) ⇒ phải có `cId`.
- Mỗi `cbr` mang cả `pbd` lẫn `bn` (+ `ttb`, `idx`): `playerState` bị **thay trọn** (GS:228) và quyết định "được rời bàn không" đọc cả hai (GS:100-107).

### 4.5 `pse` — kết quả (riêng, đầu pha 3) — GW:670-696; SR:44-131

`{cs:"3:st:nt", v, gn, br, gwr, bnw?, nwr?, jpd?, sw?, lbr}` (+ hàng người như `cbr` nếu muốn). 🔴 **Bi xuống client lần đầu ở đây.**
- Client hiện kết quả chỉ khi có **cả** `br` và `gwr` và chưa hiện (GW:670). Thời lượng = `(nt − svt)/1000` (GW:687).
- `br` = `"<b1,…,b10>:<tổng>:<loại>"` theo **thứ tự rút** (GW:1106-1118): hoạt cảnh rơi từng bi theo thứ tự này, cộng dồn tổng trên lồng (RL:195-226).
- `gwr` = mọi cửa 1..20 thắng (`getLastGameWinResult`, BGW:66-68; SR:48, 118-131; CB `highlightWinBoxes`).
- `bnw` = mỗi vé của mình `"<index>|<số trúng, nối ,>|<ngưỡng>;…"` (GW:1160-1176):
  - danh sách số là **các số của vé đã về** (không phải cả vé): đường hiện ngay (`setResult`) tô mọi số trong danh sách mà không đối chiếu bi (RL:178-185);
    đường hoạt cảnh chỉ tô khi bi vừa rơi có trong danh sách (RL:215-225); popup mua lại dùng làm "số trúng" (GW:985-1013);
  - 🔴 ô thứ ba **không phải số trúng mà là NGƯỠNG**: số trúng ít nhất để vé có tiền. GTI `_checkWinTicket` sáng vé khi số đã tô ≥ ngưỡng (GTI:449-466),
    `_checkPlayAnimNearWin` chạy "suýt trúng" khi số đã tô ≥ ngưỡng − 1 (GTI:506-540) ⇒ gửi cho **mọi** vé của mình, kể cả vé trắng.
- `nwr` = các `index` vé có tiền, nối `,` (GW:1193-1195; GTB:628-634; RL:186-188).
- `jpd` = `"<index>:<6|8>,…"` vé trúng hũ của mình (GW:1178-1191; RL:186-188 `showJackpotByIndex`).
- `sw` = `"<bi>|<cửa>;<cửa>,…"`: khi bi đó rơi, các cửa liệt kê sáng "chắc thắng" (GW:1197-1207; RL:166-171, 209-212; CB:232-260). Bi nào làm cửa nào
  chắc thắng là lựa chọn của server [ĐỀ XUẤT, thiết kế §4.8]. 🔴 Mỗi mục (cách nhau `,`) **phải có `|`**: client `.split("|")[1].split(";")` không kiểm ⇒ mục
  thiếu `|` ném lỗi và bỏ cả khung (bước A0 bắt được bằng một chuỗi viết sai).
- `lbr` = bi của **ván trước** theo đúng thứ tự đang nằm trên khay, tức **thứ tự của `lhr`** (khay dựng lại từ `lhr` ở `tsu` pha 0: GW:537-541, RL:136-145):
  bi thứ t bay về lồng và ô thứ t của khay tắt (RL:337-375; SR:64-68).
- Ngưỡng thời lượng (SR:52; CFG:126-129): `≥ 21 s` chạy trọn (camera 0,5 + bi về lồng 3 + 0,25 + rơi 10 bi 17 + …); `≥ 9,5 s` chạy nửa (5 bi hiện ngay,
  5 bi rơi); `< 9,5 s` hiện ngay.

### 4.6 `pfe` — kết thúc ván (riêng, đầu pha 4) — GW:697-756; FS:49-152

`{cs:"4:st:nt", v, gn, tId, gwr, brs, nrs?, pwr, wam, tam, tbr, prd, gt?, ttb?, jpw?, jpn?, jpp?, ja?}` (+ `br`, `bnw`, `nwr`, `jpd`, `sw`, `lbr` để người
lỡ `pse` vẫn thấy bi: GW:670 chỉ hiện một lần).
- Client chỉ nhận `pfe` có `gn` đúng và `v` lớn hơn (BGT:358-363).
- `brs` = `"<cửa>:<tiền/100>:<w>,…"` các cửa phụ mình thắng ⇒ "+tiền" trên ô (`"w"`; trạng thái khác ⇒ ô "hoàn", Keno không có) (GW:720-744; CB:262-274).
  Tiền: **ròng** như Sicbo (HS §5.6) [ĐỀ XUẤT].
- `nrs` = `"<index>:<tiền/100>,…"` vé của mình có tiền ⇒ "+tiền" trên vé (GW:1146-1158; GTB:667-675; GTI:600-607). Ròng [ĐỀ XUẤT], như `brs`.
- `pwr` = `"<id>:<GỘP/100>[:<hoàn/100>],…"` số thắng cạnh ghế người khác, id của mình bị bỏ; dòng của mình dựng từ `wam` (+ `jpw` + `tam`) chỉ khi
  `pwr` **khác rỗng** (GW:775-807) ⇒ `pwr` phải có cả dòng của mình khi mình thắng (bài học Baccarat, HB §12).
- `wam` = tiền thắng GỘP của mình **không gồm hũ**, xu nguyên; `tam` = hoàn (luôn 0 ở Keno); client tự cộng `jpw` (GW:796-803).
- `tbr` (ô) = `"<cửa>:<RÒNG/100>,…"` phỉnh thắng bay về ô (FS:97-102). `prd` = `"<id>:<cửa>|<GỘP/100>;…,a:…"` phỉnh từ ô về người; client **bỏ qua cửa 21**
  (FS:103-123).
- `gt` = cửa hoàn (tie) để giữ phỉnh (GW:764-773; FS:93-96) — Keno không hoàn cửa nào ⇒ không gửi.
- Hũ (§9): `jpw` + `jpn` ⇒ màn hũ 6 s (GW:697-707; FS:49-61); `jpp` ⇒ bảng tên người trúng (GW:713-719); `ja` ⇒ đồng hồ hũ sau nổ (GW:708-712; FS:63-69).
- 🔴 `tbr` ô ≠ `tbr` sự kiện (§4.3) — như Sicbo.

### 4.7 Khác — `psu`, `ep`, `wallet-updated`, `state-pushed`, `chat-message`, `chat-history`, `lg`, `update-token`

Như HS §5.7 và §4. Chat: `content = "<id>:::<chữ>"`, client tách `:::` (GW:563-584). Ví trả về đầu pha 4 sau `pfe` (FS:37-47 tắt cập nhật ví trong pha 4, bật lại khi rời).

## 5. Ngữ pháp ô và 🔴 đơn vị tiền

Hệ số nền xu/100 cho tiền bàn như Sicbo (BGW:26-27; Keno không ghi đè `Multiplication` như Roulette). Riêng `rob`, `ron` nhân 1.000 trong writer của Keno.

| Ô | Đơn vị trên dây | Nguồn |
|---|---|---|
| `tbd`, `pbd`, `lbd`, `psm`, `ps`/`pi` (tiền), `bn` (tiền vé), `brs`, `nrs`, `pwr`, `tbr` (ô), `prd`, `jpw`, `jpp` (tiền) | **xu / 100** | BW:51; PW:28; GS:206 (`100 * parseInt` ⇒ tiền vé phải chia hết 100); GW:892, 1152, 727, 99, 783; `K/r002/JackpotNotice3995.ts:97-132`, `JackpotNoticeUser3995.ts:64-89` (×100) [AGENT] |
| `rob`, `ron` | **xu / 1.000** | GW:1064-1068 |
| `mxa` | xu (popup trần in nguyên số) | BGS:1814-1823 (`MXA_MULTIPLIER` 1); `K/r009/ListGateMaxBetAmount3995.ts:100-117` [AGENT] |
| `wam`, `tam`, `ttb` | xu nguyên — `wam` phải là **số** JSON (client cộng `jpw` vào nó) | GW:775-807; BS:70-72 |
| `ja` | xu nguyên (đồng hồ hũ `formatMoney`, không nhân) | GD:631-636, 765-772; `CC/r033/BTJackpotControl.ts:52-82` [AGENT] |
| REST (mọi đường) | xu nguyên, client in như nhận | §7 |

Xu/100 được có phần lẻ (client `Number(…)`; Sicbo live `psm: "…:581009.8"`, HS §6): cược 1.000 ở tỷ lệ 1,95 trả 1.950 xu ⇒ `19.5`. Ngoại lệ: `pbd` (BGT:288-291)
và tiền vé trong `bn` (GS:206) đi qua `parseInt` ⇒ phải chia hết 100 (tiền cược luôn bội 1.000 nên luôn đúng).

| Ô | Dạng | Nguồn |
|---|---|---|
| `gr` | `"<cửa>\|1:<N>,…"` (`id`, `rate`); ô cược in nguyên `rate`, popup luật in `rate` và phần sau `:` | BGW:140-150; CB:199-216; PHE:202-210 |
| `er` | `"<số bi mua>\|<số bi trúng>:<hệ số>;…,…"` ⇒ `{mua:{trúng:"x"+hệ số}}` | GW:1070-1090 |
| `mxa` | `"<cửa>:<trần>,…"` đủ 1..21 | GW:809-820; BGS:1814-1823 |
| `bn` | `"<index>\|<n1,…>\|<tiền/100>;…"` | GW:882-898; GS:202-217 |
| `br` | `"<b1,…,b10>:<tổng>:<loại>"` | GW:1106-1118 |
| `bnw` | `"<index>\|<số trúng,…>\|<ngưỡng>;…"` | GW:1160-1176 |
| `nwr` | `"<index>,…"` | GW:1193-1195 |
| `jpd` | `"<index>:<6\|8>,…"` | GW:1178-1191 |
| `sw` | `"<bi>\|<cửa>;<cửa>,…"` | GW:1197-1207 |
| `lbr` | `"<b1,…,b10>"` | GW:242, 272; RL:337-345 |
| `nrs` | `"<index>:<tiền/100>,…"` | GW:1146-1158 |
| `brs` | `"<cửa>:<tiền/100>:<w>,…"` | GW:720-731 |
| `hc` | `"<nóng,…>\|<lạnh,…>"` (số bi) | GW:1015-1025 |
| `hn` | `"<6\|8>:<số vé>:<bậc0 số,…>;<bậc1 …>;<bậc2 …>\|…"` — bậc = chỉ số ảnh màu (3 ảnh), ô 6 bi / 8 bi | GW:1027-1051; TI:141-154; scene `R3995L` (`listSpriteFrame` 3, `listBall` 6 và 8) |
| `ja` | `"<6\|8>:<tiền>,…"` | GW:1092-1104 |
| `jpw` | `"<khoá>:<tiền/100>,…"`; client chỉ dùng **tổng** (màn hũ, cộng vào dòng của mình), khoá không ai đọc ⇒ server ghi loại hũ `6`/`8` [ĐỀ XUẤT]. 🔴 Client lấy `100 × Number(…)` rồi làm tròn **xuống** (`convertNumberToK`): 52.584.007 viết "525840.07" ra 52.584.006 ⇒ server thêm một chữ số rất nhỏ khi cần (`ExactHundredths`) — áp cả `jpp` | GW:93-110, 797; `K/r002/Jackpot3995.ts:78-110`; `CC/r041/BTCommons.ts:23-40` |
| `jpn` | `"<n1,…>"` bộ số của vé trúng hũ (màn hũ in các bi) | GW:697-707 |
| `jpp` | `"<6\|8>\|<tên>:<tiền>:<avatar>;…,…"` | GW:1120-1144 |
| `ps` / `pi` | `id:tên:avatar:tiền/100:uenv?:rank?` | PW:22-31 |
| `cs`, `gn`, `idx`, `tbd`, `lbd` | như HS §6 | |

## 6. Vòng đời, thời lượng

Năm trạng thái: **0 Start_Table → 1 Betting → 2 End_Betting → 3 Show_Result → 4 Finish → 0** (GS:43-71) — như Sicbo/Baccarat, **có pha 3** (Roulette không).
Client chờ khung đổi pha trong `nt − svt + 1000` ms, không thì Panic_Mode (BGT:625-646).

Không có số nào cho pha 0, 1, 2 trong client. Mốc client dùng:

| Việc | Mốc | Nguồn |
|---|---|---|
| Dừng cược ở client | 1 s trước `nt` pha 1 | GS:78-80 |
| Pha 3 chạy trọn | `nt − svt ≥ 21 s` (camera 0,5 · bi cũ về lồng 3 · 0,25 · 10 bi rơi 17 · tô vé 0,2) | CFG:126-129; SR:52-91 |
| Pha 3 chạy nửa / hiện ngay | `≥ 9,5 s` (8 s) / `< 9,5 s` | SR:52, 93-116 |
| Pha 4 | 4,25 s (camera 0,5 · 0,25 · phỉnh thua 1 · dọn 1,2 · trả 0,8 · số thắng 0,5); **+6 s** màn hũ khi mình trúng hũ | CFG:150-158; FS:49-139 |
| Hết pha cược | vé chưa xác nhận bị gỡ, popup chọn số đóng | EBS; BS:102-117 |

Ảnh luật: "Kết thúc đặt cược, hệ thống sẽ bắt đầu quay thưởng và chọn ngẫu nhiên 10 bi trong tổng số 40 bi" [ẢNH `content_huongdan.jpg`]. Đồng hồ
mẫu trong ảnh ở giây 29 — không cho biết độ dài pha.

## 7. REST (gốc `API_URL` = `/cc30/`)

Phần này phần lớn từ lượt trinh sát [AGENT] 2026-11-05; các dòng đánh dấu (✔) người lập đã tự mở lại.

### 7.1 Chung

- GET qua `callApiServiceRest` (BGS:1633-1663 [AGENT]): `API_URL + đường + "?" + tham số`; `includeToken` ⇒ header `Authorization` = token **thô**. Callback nhận
  `JSON.parse(thân)`. POST qua `serviceRest.postWithHeader` (`CC/r003/serviceRest.ts:150-188` [AGENT]): thân JSON, callback nhận `{status, data: thân}`.
- 🔴 **Luôn HTTP 200 + JSON hợp lệ.** Mã khác 200 có thân ⇒ client gọi callback thành công rồi callback lỗi ⇒ popup "Đường truyền không ổn định"; JSON hỏng ⇒
  `JSON.parse` ném, không callback nào chạy, vòng quay đứng mãi (`serviceRest.ts:104-107, 174-179` [AGENT]). (Sicbo trả 401/503 không thân: client vào nhánh
  lỗi, như nhau.)
- Rỗng theo `_.isEmpty`: `[]`, `{}`, `""` **và số** đều rỗng.
- Tiền ở REST: **xu nguyên**, client in như nhận.

### 7.2 `GET history/getUserHistory` — lịch sử cược của mình (✔ `K/r009/PopupHistory3995.ts`, viết tắt PHI)

Tham số `gameId=ktrng_3995`, `size=1`, `curPage`; token (PHI:290-320). Thân rỗng ⇒ lỗi đường truyền; `data` hay `resultList` rỗng ⇒ "Bạn chưa có Lịch Sử Cược nào!".

```
data.curPage, data.totalPage    SỐ JSON ("1" + 1 = "11")                                    PHI:327-328
data.resultList[]               đúng 1 ván (size 1)
  .gameNum, .timeMilli          nhãn, epoch ms                                              PHI:330-334, 374
  .gain                         đọc mà không hiện                                           PHI:338
  .result[0]                    BẮT BUỘC (đọc không kiểm)                                   PHI:347, 376-379
     .facesList                 10 bi, phần tử là CHUỖI (đối chiếu includes với số của vé)  PHI:470-473, 522
     .score                     tổng                                                        PHI:476-479
     .resultTypes               mảng mã cửa 1..20, một mã mỗi ô loại kết quả (5 ô [AGENT])  PHI:481-484
  .items[]                      cược cửa phụ, tối đa 26 dòng [AGENT]
     .code                      TÊN loại ở TYPE_RESULT: big small tie dragon tiger dragon_equal_tiger up down
                                up_equal_down even odd metal wood water fire earth big_odd big_even small_odd small_even
                                                                                            PHI:358-365; CFG:85-107
     .value, .gain              cược; ròng có dấu (xanh/đỏ/trắng)                           [AGENT] PHI:457-467
  .numbers[]                    vé
     .num                       "n1,n2,…" (6 / 8 bi ⇒ khung JP6 / JP8; số có trong facesList sáng) PHI:498-523
     .bet, .gain                cược; ròng có dấu                                           PHI:425-452
     .gainJp                    > 0 ⇒ biểu tượng hũ, số hiện = gain + gainJp                PHI:430-439
```

### 7.3 🔴 `GET history/getStatisticHistoryFull` — thống kê (✔ `K/r007/PopupAnalytic3995.ts`, viết tắt PA)

Tham số `gameId=ktrng_3995`, `sizes=50-100-150` (cứng), `tableId`, `latestSize=100`; **có token** (PA:332-354; Roulette gọi cùng đường **không** token). Hỏi lại khi
mở và khi ván mới bắt đầu lúc popup đang mở (`UPDATE_LAST_RESULT`); nút 50/100/150 chỉ đổi chỉ số mảng, không hỏi lại [AGENT].
`data` hay `latestRsList` rỗng ⇒ "Chưa có dữ liệu Thống Kê nào!" (PA:356-360).

```
data.latestGn            dấu đổi ván                                                         [AGENT] PA:550, 580
data.latestRsList[]      "<1|2|3>,<10|11>" mới trước, ≤ 100: Tài/Xỉu/205 (coin đỏ/xanh/vàng), Chẵn/Lẻ (chữ C/L)  PA:415-438, 547-559; prefab resultSpriteFrame
data.statistic           [khối 50, khối 100, khối 150] theo chỉ số (không kiểm)               PA:373, 496
  .latestGn, .latestFaceList (≤ 10 bi)                                                        PA:392-394, 474-479
  .hot, .cold            mỗi mảng ≥ 8 số (client sắp tăng dần rồi in 8 số đầu)                PA:373-389
  .numbers               đủ 40 phần tử {type: <bi 1..40>, rank: 1..5} (5 màu color_5..color_1)  PA:382-387; prefab colorContainer
  .bigSmall .evenOdd .bigSmallEvenOdd .tigerDragon .topBot .elements
                         mảng {type: <SỐ, so ===>, per, cWin?}; ô xếp theo thứ tự
                         [1,2] [11,10] [17,19,3,18,20] [4,6,5] [7,9,8] [12,13,14,15,16]; thiếu một
                         type ⇒ các ô sau dồn trái; "per" in nguyên + "%"; cWin chỉ cho
                         bigSmall và evenOdd (4 nhãn)                                         PA:481-506
```

🔴 **Cùng đường với Roulette, khác hẳn thân** (HR §7.2: `statistic[].hot/cold/numberDetails/blackRed…`). Hôm nay Roulette ánh xạ cứng đường này và **không đọc
`gameId`** (`backend/src/Platform.GameHost/Games/Roulette/RouletteRest.cs:67, 78-85`) ⇒ server phải định tuyến theo `gameId` (thiết kế §3.1).

### 7.4 🔴 `GET jackpothistory/rng` — lịch sử hũ (`K/r007/PopupHistoryJP3995.ts`, viết tắt PJ) [AGENT]

Tham số **`serviceId`**`=ktrng_3995` (không phải `gameId`), `from=(trang−1)×4`, `size=4`, `type=GRAND-MAJOR`; token (PJ:164-196; CFG:119-122). Thân rỗng ⇒ lỗi;
`data` rỗng ⇒ "Chưa có dữ liệu Lịch Sử Hũ.". Server (bước I) **đòi token** như Roulette — thiếu/sai ⇒ 401 không thân (popup báo lỗi dữ liệu) — vì `isCU` là của
người gọi; `gn` viết `"#<số ván>"` như mọi REST của Keno. 🔴 Chỉ liệt kê lần nổ của ván **đã quyết toán**: lần nổ ghi lúc khoá, dòng mang 10 bi của ván — liệt kê
sớm hơn là lộ bi trước khi rơi.

```
total                    SỐ ở GỐC thân (không trong data); trang = ceil(total/4)              PJ:233, 318
data[]                   ≤ 4 bản ghi (4 dòng; bản ghi thứ 5 ⇒ lỗi)                            PJ:198-206, 242-244
  .time, .gn, .jpAmt     epoch ms; số ván; tiền hũ                                           PJ:252-260
  .jpType                "GRAND" ⇒ huy hiệu hũ 8 · "MAJOR" ⇒ hũ 6 (theo tên node)              PJ:255-259
  .extDt.result          "n1,…,n10" kết quả ván (extDt rỗng ⇒ bỏ dòng)                        PJ:242, 261-263
  .pl[]                  người trúng: dn, winAmt, isCU (tô mình), extDt.betNumbers[0] = "n1,…" (≤ 8 bi, BẮT BUỘC) PJ:254, 274-282
```

🔴 **Cùng đường với Roulette** (`RouletteRest.cs:70, 109-115`, không đọc `serviceId`; thân Roulette `extDt:{gate}`) ⇒ định tuyến theo `serviceId` (thiết kế §3.1).
Mở từ nút lịch sử hũ của `BTSettingButton` (`SHOW_JP_HISTORY_POPUP`).

**Nhãn hũ ở ô Keno của sảnh** (`/api100/gameapi/public/jackpot/all`, đọc một lần mỗi lần khởi động: `BEConfigLoaderView.ts:462-471` gom theo `gameId` rồi phát
`update-jackpot-<gid>`; `FullScreenGameItemView.ts:179-185` đặt `balance[i]` vào nhãn thứ i). Ô Keno có MỘT nhãn, tra theo gid **415** — hai hũ lại nằm dưới mã
hũ 4156/4158 ⇒ không có dòng 415 thì nhãn đứng ở 0. Server đưa dòng `{"gameId":415,"gameName":"415","betting":0,"balance":<JP8>}` (chủ dự án 2026-11-08:
"Hũ Phát JP8"; `PublicJackpots.KenoGameId`). 🔴 Số là hũ **như game đã kể** (`KenoHistoryStore.ReadShownPoolAsync`): ván đã khoá mà chưa quyết toán vừa nổ JP8
thì hiện số nó nổ, không phải mầm (mầm sẽ báo nổ trước khi bi rơi).

### 7.5 `GET action/3995/getTopWinnersInfo` — top thắng (`K/r009/PopupTopWiner3995.ts`, `K/r007/RankItem3995.ts`) [AGENT]

`size=100`, `c`, token. `{data:{winners:[{rank, displayName, winAmount:<SỐ>, avt}]}}`: 10 dòng đầu; hạng ≤ 3 huy chương; `winAmount < 0` ẩn dòng; `avt` không dùng.
Hỏi lại mỗi lần bàn vào pha 0 (GD:680). Như Baccarat/Roulette.

### 7.6 `POST action/3995/getTablePlayers` — người trong bàn (`K/r007/PopupListUser3995.ts`) [AGENT]

Thân JSON `{currPage, pageSize:15}`, token, **không** tableId. **Dạng Sicbo/Roulette** (khác Kim Tài): `{data:{currPage ≥ 1, totalPage, players:"id:tên:avatar:tiền/100[:x][:rank],…"}}`
— `players` là **một chuỗi**; client bỏ mình và người đã ngồi ghế (`CC/r025/BTPlayerWriter.ts:140-162`).

### 7.7 `POST action/3995/getSaveNumbers` — bộ số đã lưu (✔ GS:264-286; DR:129-133; `K/r002/SaveTicket3995.ts:100-125`; `K/r007/PopupSaveTicket3995.ts`)

Thân `{}`, token thô, không tham số. `{data:{numbers:[{num:"n1,…,nK", matchNum:"m1,…"}]}}`:
- tối đa **20** bộ (20 nút, nhãn "N/20"; bộ thứ 21 ⇒ lỗi) [AGENT PopupSaveTicket3995.ts:96-102, 199-218];
- client **đảo tại chỗ** ⇒ phần tử **cuối** hiện đầu tiên;
- `num`: 2..8 số (6 / 8 ⇒ khung JP6 / JP8); `matchNum`: chuỗi (được rỗng), số nào của bộ có trong đó hiện sáng, còn lại hiện mờ (SaveTicket3995.ts:118-123);
- chọn một bộ ⇒ mở bảng chọn số với bộ đó (`showWithNumbers`, BS:381-384). Bộ được lưu qua `save` của `bet-number-request` (§3.2).

### 7.8 Không dùng

`history/getLastResult` (Keno không gọi; `ICc30History` vẫn phải trả danh sách rỗng). `ConnectAnalytic39772`, `TopUserBet3995`, `TopUserItem3995`,
`LastResultForAnim3995` không có trong prefab/scene nào [AGENT].

## 8. Luật: bi, cửa, vé

Nguồn: `resources/popups/Help_Info/content_huongdan.jpg` (tab "Hướng dẫn") và `content_muaso.jpg` (tab "Mua số") [ẢNH]; bảng trong ảnh **để
trống** cột tỷ lệ và cược tối đa — client điền từ `gr`, `er`, `mxa` (PHE:144-210).

### 8.1 Bi

40 bi đánh số 1..40, mỗi ván rút **10 bi khác nhau** (CFG:126-141 `MAX_BALL` 10 = số bi rơi, `ResultAnimation3995.ts:180`; `TOTAL_BALL` 40; skin `ball_01..ball_40`).
Tổng 10 bi trong 55..355, trung bình 205 [TÍNH].

### 8.2 Hai mươi cửa phụ

Id cửa = khoá `MAP_BET_BOX` (CFG:62-84); vị trí ô trong scene `R3995L` khớp bàn trong ảnh luật (node `BetBox/<tên>`: `small` x −400 · `odd` −177 ·
`tie` 0 · `even` 177 · `big` 400; hàng 2 `small_odd` −238 · `big_odd` −116 · `small_even` 116 · `big_even` 238; hàng 3 `metal` −398 … `earth` 398; hàng 4
`most_down` −415 · `up_equal_down` −250 · `most_up` −82 · `dragon` 82 · `dragon_equal_tiger` 248 · `tiger` 414).

| Id | Tên ô | Luật [ẢNH] | P(thắng) [TÍNH] | Dòng bảng tỷ lệ (prefab) |
|---|---|---|---|---|
| 1 / 2 | `big` Tài / `small` Xỉu | tổng > 205 / < 205 | 0,493872 mỗi cửa | `big` (chung) |
| 3 | `tie` Điểm 205 | tổng = 205 | 0,012256 | `tie` |
| 4 / 5 | `dragon` Rồng / `tiger` Hổ | chữ số hàng chục **>** / **<** hàng đơn vị của tổng (164 ⇒ 6 > 4) | 0,437173 / 0,460768 | `dragon` (chung) |
| 6 | `dragon_equal_tiger` Hòa | hàng chục = hàng đơn vị (355) | 0,102059 | `dragon_equal_tiger` |
| 7 / 8 | `most_up` Trên / `most_down` Dưới | hơn 5 bi trong 21..40 / trong 1..20 | 0,358213 mỗi cửa | `most_up` (chung) |
| 9 | `up_equal_down` Giữa | 5 bi 1..20 và 5 bi 21..40 | 0,283573 | `up_equal_down` |
| 10 / 11 | `even` Chẵn / `odd` Lẻ | tổng chẵn / lẻ | 0,499991 / 0,500009 | `even` (chung) |
| 12 / 16 | `metal` Kim / `earth` Thổ | tổng 55..163 / 247..355 | 0,099129 mỗi cửa | `metal` (chung) |
| 13 / 15 | `wood` Mộc / `fire` Hỏa | tổng 164..187 / 223..246 | 0,195996 mỗi cửa | `fire` (chung) |
| 14 | `water` Thủy | tổng 188..222 | 0,409749 | `water` |
| 17 / 19 | `big_odd` Lẻ Tài / `small_odd` Lẻ Xỉu | > 205 và lẻ / < 205 và lẻ | 0,243877 mỗi cửa | `big_odd` (chung) |
| 18 / 20 | `big_even` Chẵn Tài / `small_even` Chẵn Xỉu | > 205 và chẵn / < 205 và chẵn | 0,249995 mỗi cửa | `big_even` (chung) |

- "Khi kết quả là ĐIỂM 205: Tài/Xỉu và cược xiên trong Chẵn Xỉu, Chẵn Tài, Lẻ Xỉu, Lẻ Tài tính là thua" [ẢNH] — Chẵn/Lẻ, ngũ hành, Rồng Hổ vẫn tính theo tổng.
- 🔴 Bảng tỷ lệ và bảng trần trong popup luật có **12 dòng cho 20 cửa**: mỗi dòng đọc **một** cửa (cột "Dòng bảng" — tên node trong
  `PopupHelp3995.prefab` `ListGateRate`, `ListMaxBetLayers`). Cửa cùng dòng phải có cùng tỷ lệ và cùng trần, không thì popup chỉ hiện một nửa sự thật.
  `AnotherListGateRate` (15 node, chữ "1 ăn N" trong phần luật) in phần sau `:` của `rate` (PHE:202-210).
- Ô "1 ĂN" của ảnh luật = cách viết của Sicbo: **"1:N" = trả N lần, gồm vốn** (`backend/src/Games.Sicbo/Paytable.cs:3-7`). Khác Roulette (lãi N).

### 8.3 Vé

- Chọn **2..8 bi** trong 40 cho mỗi vé, "không giới hạn số vé" [ẢNH]; tiền vé cộng từ các nấc `ron` [ẢNH "+10K +50K +100K +500K +1M"].
- Trả theo **số bi trúng** của vé. Bảng [ẢNH], cột tỷ lệ trống — client đọc `er` (PHE:154-161; BSP:550-570, 802-812):

| Mua | Mức trúng có tiền | Mức hũ |
|---|---|---|
| 8 bi | 7, 6, 5 | **8 bi ⇒ JACKPOT 8** |
| 7 bi | 7, 6, 5, 4 | — |
| 6 bi | 5, 4 | **6 bi ⇒ JACKPOT 6** |
| 5 bi | 5, 4, 3 | — |
| 4 bi | 4, 3, 2 | — |
| 3 bi | 3, 2 | — |
| 2 bi | 2 | — |

- 🔴 **`er` phải có ĐÚNG 18 mục trên, không thừa không thiếu.** Popup luật gán từng giá trị của `er` (khoá số tăng dần ⇒ mua 2, 3, … 8; trong mỗi loại trúng
  tăng dần) vào 18 nhãn `ListNumberRate` **từ nhãn cuối ngược lên** (PHE:154-161); 18 nhãn trong prefab theo thứ tự
  `8win7` `8win6` `8win5` `7win7` `7win6` `7win5` `7win4` `6win5` `6win4` `5win5` `5win4` `5win3` `4win4` `4win3` `4win2` `3win3` `3win2` `2win2`.
  Thêm một mục (vd. 6 trúng 3) là lệch toàn bảng.
- Bảng chọn số hiện tỷ lệ "trúng đủ" `er[k][k]` của vé k bi; **không có** ⇒ biểu tượng JACKPOT (BSP:550-570) ⇒ `er` **không** được có mục 6-trúng-6, 8-trúng-8.
- Ảnh luật minh hoạ vé 5 bi (1,2,3,4,5) với nhãn **"x400"** [ẢNH `content_muaso.jpg`] ⇒ bản gốc trả 5 trúng 5 = ×400 (mẫu duy nhất có trong client).
- `x` + hệ số là số lần **gồm vốn** [ĐỀ XUẤT, khớp cách viết "x400" và quy ước "1 ăn" của khung].
- Trần vé: **một số** `mxa["21"]` cho mọi loại vé (7 nhãn `maxbet2..maxbet8` cùng nhận một giá trị, PHE:163-186), áp cho **tổng các vé cùng bộ số** (§3.2).
- P(trúng h | mua k) = C(10,h)·C(30,k−h)/C(40,k) [TÍNH]; hũ: 6/6 = 5,47·10⁻⁵ (1 trên 18.278 vé), 8/8 = 5,85·10⁻⁷ (1 trên 1,71 triệu vé).

### 8.4 Kịch bản tính

Liệt kê chính xác (quy hoạch động trên 40 bi, đếm theo số bi 1..20 và tổng; `C(40,10)` = 847.660.528 bộ) — sẽ thành test ghim phân số trong
`Games.Keno` (thiết kế §6).

## 9. Hũ JP6 / JP8

### 9.1 Luật [ẢNH `content_muaso.jpg`]

"Trò chơi có 2 loại JACKPOT: JACKPOT 6 — người chơi mua loại vé cược 6 bi và may mắn có 6 bi trùng với kết quả xổ số của phiên; JACKPOT 8 — vé 8 bi,
8 bi trùng. Nếu trong 1 phiên có nhiều người cùng trúng JACKPOT sẽ chia thưởng theo % tiền cược của người chơi (chỉ tính tiền cược các vé trúng của loại hũ
đó). Ví dụ: 2 người trúng JACKPOT 6, tổng cược 3M, hũ 10M: A cược 1M được (1M/3M)×10M = 3.333.333; B cược 2M được 6.666.666. Lưu ý: tiền hũ được chia
sẽ làm tròn tới phần số nguyên." — tức là hai hũ riêng, chia theo tiền vé trúng, làm tròn xuống (ví dụ trong ảnh để rơi 1 xu).

Ảnh minh hoạ: JACKPOT 6 ~52.584.000, JACKPOT 8 ~500.000.000; màn "JACKPOT — THẮNG 52,584,000" in 6 bi của vé trúng.

"SOI SỐ JACKPOT" [ẢNH]: nhấn giữ đồng hồ hũ ⇒ bảng **"6 bi / 8 bi được mua nhiều nhất"** + **"Tổng vé đã mua của bàn chơi"** (ô `hn`).

### 9.2 Dây

| Ô | Ở đâu | Nghĩa | Nguồn |
|---|---|---|---|
| `ja` | `nlr`, `mst`, `tsu`, `tbr`, `pfe` | tiền hai hũ | GW:215, 505-508, 708-712; BW:30-32; GD:631-636, 765-772 |
| `hn` | bàn/người `nlr`, `tsu`, `tbr`, người `mst`/`pse`/`pfe` | soi số: số vé 6 bi / 8 bi của bàn + tối đa 6 / 8 số mua nhiều nhất chia 3 bậc màu | GW:349-351, 516-522, 647-650; BW:29; TI:141-154; TS:105-120 |
| `jpd` | `pse`, người pha 3/4 | vé của mình trúng hũ nào ⇒ hoạt cảnh hũ trên vé | GW:267, 680; RL:186-188 |
| `jpw` + `jpn` | `pfe` | tiền hũ của mình (tổng) + bộ số ⇒ màn hũ 6 s, chỉ khi FinishState đang chạy, một lần mỗi ván; cần **cả hai** | GW:697-707; FS:49-61; `K/r002/Jackpot3995.ts:78-110` |
| `jpp` | `pfe` (không đọc ở `nlr`) | người trúng hũ theo loại `"6"`/`"8"` (so ===) ⇒ bảng tin hũ (1–2 người thẻ lớn, ≥ 3 thẻ nhỏ + chữ chạy), tiền ×100; ô soi số loại đó tắt; hiện lại mỗi khung có nó | GW:713-719, 1120-1144; GD:774-781; `K/r002/JackpotNotice3995.ts:97-132` [AGENT] |
| lịch sử hũ | REST | §7.4 — `GRAND` = hũ 8, `MAJOR` = hũ 6 | |

Hai loại hũ khoá bằng chuỗi `"6"` / `"8"` (`JACKPOT_TYPE`, CFG:358-361). Không gửi `isJPMode` ⇒ `jackpot-updated`/`jackpot-win` không dùng (như Roulette, HR §9.3).

## 10. Giống và khác Sicbo, Baccarat, Roulette

| Mục | Sicbo 3979 | Baccarat 3971 | Roulette 3959 | **Keno 3995** | Hệ quả server |
|---|---|---|---|---|---|
| Vận chuyển, phong bì, ack, vào bàn, `glt`, chat, ví | cc30 | giống | giống | **giống** | không đổi `Games/Cc30` cho socket |
| Số ghế | 7 | 7 | 7 | **7** | |
| Pha | 0 1 2 3 4 | 0 1 2 3 4 | 0 1 2 4 | **0 1 2 3 4** | `pse` đầu pha 3, `pfe` đầu pha 4 |
| Đơn vị tiền bàn | xu/100 | xu/100 | xu/1.000 | **xu/100**; `rob`, `ron` xu/1.000 | bộ dựng khung riêng |
| Cấu hình cửa | `mxa` + `gr` | `mxa` + `gr` | `gg` | **`mxa` (1..21) + `gr` + `er` + `ron`** | `er` đúng 18 mục |
| Nghĩa "1:N" | gồm vốn | gồm vốn | lãi N | **gồm vốn** | trả = cược × N |
| Dừng cược ở client | 2 s | 3 s | 5 s | **1 s** | |
| Cửa | 52 | 5 | 157 | **20 + vé** | |
| Lệnh riêng | — | — | `cancel-bet` | **`bet-number-request`** | đường tiền mới: mua vé |
| `remains` | chỉ lệnh còn chờ | như Sicbo | như Sicbo | 🔴 **mọi idx của ván** | không từ chối theo `remains` |
| `cbr.cId` | nối `;` được | được | được | 🔴 **đúng một commandId** | một `cbr` mỗi lệnh |
| Kết quả | `dr`, `gwr`, `gb` | `cr`, `gwr`, `sr` | `dr` (ở `pfe`) | **`br`, `gwr`, `bnw`, `nwr`, `jpd`, `sw`, `lbr`** | bi chỉ ra ở `pse` |
| Thưởng cửa | Thiềm Thừ x2…x88 | — | — | **không** (đồ thừa, §11) | |
| MD5 | có | có | không | **không** | rút lúc khoá |
| Hũ | không | không | Thần Tài | **2 hũ JP6/JP8, trúng tự nhiên theo vé** | §9, thiết kế Q4 |
| Bi nóng/lạnh | — | — | `hc` | **`hc`** | |
| REST riêng | — | `getStatisticBaccarat` | `getStatisticHistoryFull`, `jackpothistory/rng` | **`getStatisticHistoryFull`, `jackpothistory/rng`, `action/3995/getSaveNumbers`** | 🔴 hai đường đầu **trùng Roulette** |

## 11. Đừng nhầm

- **Đồ thừa chép từ Sicbo, không dùng:** `_parseDiceResult`, `_parseGateBonus`, `_parseGateBonusResult`, `_parseLastBonus` (GW:112-177, không ai gọi);
  `GateBonusResult3995` (`showWinGateBonus` chỉ được gắn, không ai gọi); skin `BIG_WIN` x2/x5/x10/x88 (CFG:362-378); chữ gợi ý chat kiểu Tài Xỉu (CFG:55).
  Keno **không có cửa thưởng**.
- Cửa **21** (`numbers`) không phải ô cược: chỉ là khoá trần vé trong `mxa` và mã cửa của vé trong `prd` (client bỏ qua, FS:114).
- `MAX_BALL` 10 = số bi rơi mỗi ván; `NUMBERS_SLOT` 8 = số bi tối đa của một vé; 🔴 `TICKET_PARAM.SLOT.MAX_TICKET` 5 **không** phải trần số vé: chỉ là số vé
  chồng tối đa trong hoạt cảnh ô soi số (TS:58-111). Ảnh luật: "không giới hạn số vé".
- `ballWins` trong `bnw` là **ngưỡng**, không phải số bi trúng (§4.5).
- `tbr` sự kiện (tổng cược) ≠ ô `tbr` trong `pfe` (ròng theo cửa) — như Sicbo.
- `TYPE_RESULT` (CFG:85-107) là tên loại kết quả cho popup lịch sử, cùng mã với `MAP_BET_BOX` (7 = `up`, 8 = `down`).
- Bi là **số 1..40**, không phải chỉ số 0..39: ảnh lấy `mainBallSprites[score − 1]` (RL:136-145).
