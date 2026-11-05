# Hợp đồng dây — Xèng (họ game) · bản "Xèng Tài Xỉu" (gid 404, bundle `cc30-xeng-3985`)
Ngày: 2026-11-05 · Trạng thái: 🟢 HIỆN HÀNH — **ĐÃ DUYỆT 2026-11-05** (cùng `THIET-KE-XENG.md` §10); hợp đồng dây client của họ Xèng, đọc từ mã client.

**Nguồn:** mã client `C:\SourceCode\Client\assets\` (repo Client, chỉ đọc). Ký hiệu:
- không nhãn = **[TỰ ĐỌC]**: người lập tự mở dòng đó ngày 2026-11-05;
- **[ẢNH]** đọc từ hai ảnh luật trong bundle; **[CẢNH]** đọc từ JSON của cảnh `R3985L.scene` (nút, thành phần, ảnh gắn);
- **[ĐỀ XUẤT]** client không quy định, server chọn (thiết kế chốt).

Chưa bắt khung bản live nào, chưa từng chạy bundle này với server ⇒ thời lượng, xác suất, trần là đề xuất ở thiết kế.

**Viết tắt** (gốc `Client/assets/`; `X/` = `cc30-xeng-3985/_restored_scripts/`, `CC/` = `cc-common/_restored_scripts/`):

| Viết tắt | Tệp | | Viết tắt | Tệp |
|---|---|---|---|---|
| CFG / GS / GW | `X/r000/Config3985.ts` / `GameState3985.ts` / `GameWriter3985.ts` | | BGS / BGT | `CC/r023/BTGameState.ts` / `BTGameStateTable.ts` |
| BW / DR | `X/r000/BetWriter3985.ts` / `Director3985.ts` | | GBM | `CC/r023/bt-betting-gate-manager.ts` |
| GD / SRS / FS / BS | `X/r009/GameDirector3985.ts` / `ShowResultState3985.ts` / `FinishState3985.ts` / `BettingState3985.ts` | | BGW / BBW / BPW | `CC/r025/BTGameWriter.ts` / `BTBetWriter.ts` / `BTPlayerWriter.ts` |
| RS | `X/r008/RollerSymbols3985.ts` | | KM / ST | `CC/r024/BTKeyMapping.ts` / `CC/r023/State.ts` |
| CB / BI | `X/r002/CompoBet3985.ts` / `Betitem3985.ts` | | BD | `CC/r025/BTDirector.ts` |
| TH / PH / PTW | `X/r001/TableHistory3985.ts` / `X/r008/PopupHistory3985.ts` / `PopupTopWiner3985.ts` | | IMG1 / IMG2 | `cc30-xeng-3985/resources/images/popup/help/help_info_Xeng_1.png` / `_2.png` |
| CM / JP / JN | `X/r004/ChipManager3985.ts` / `Jackpot3985.ts` / `JackpotNotify3985.ts` | | HS / HB / HR | `docs/HOP-DONG-SICBO.md` / `HOP-DONG-BACCARAT.md` / `HOP-DONG-ROULETTE.md` |

## Mục lục
1. Bản đồ và mở game · 2. 🔴 Không có lá bài: Xèng là máy hoa quả + Tài Xỉu · 3. Vận chuyển · 4. Lệnh client gửi · 5. Khung server gửi ·
6. Ngữ pháp ô và đơn vị · 7. Vòng đời, thời lượng hoạt cảnh · 8. REST · 9. Luật (ảnh luật) · 10. Vòng 24 ô · 11. Giống và khác
Baccarat, Roulette · 12. Đừng nhầm

---

## 1. Bản đồ và mở game

| Hạng mục | Giá trị | Nguồn |
|---|---|---|
| gid → bundle | 404 `XENG` → `cc30-xeng-3985`, scene `R3985L`, ảnh nạp `xeng.png` | `base/_restored_scripts/r000/Define.ts:54, 404, 606-610`; `r000/GameInfo.ts:180-181` |
| Sảnh | đã bật: `{"gameID": 404, "prefabName": "data/prefabs/ico_xeng", "position": 4, "type": 1, "isEnable": true}` | `deploy/client/available-games.json:64` |
| Mã dịch vụ trên dây | `"3985"` (khác gid) | CFG:38-41 |
| Tên trong client | "Xèng Tài Xỉu" (thông báo khoá tài khoản) | CFG:61 |
| Bàn | 7 ghế: ghế 1 luôn là mình, 6 ghế còn lại theo `ps` của server | CFG:54; BPW:164-174 |
| Cấu hình từ xa | dùng chung mọi bundle cc30 (`/cc30/config.json`) | HB §2, HS §1 |
| Bản build | `Client/build/web-mobile/assets/cc30-xeng-3985/` có sẵn; atlas sạch (`tools/fix-atlas-frame-keys.py assets` báo 0 khoá cần sửa, 2026-11-05) | đã chạy |

⇒ Không thấy cần vá client để kết nối. Bundle **chưa chạy lần nào** với server: bước đầu của thiết kế (A0) chạy thử thật.

## 2. 🔴 Không có lá bài: Xèng là máy hoa quả + Tài Xỉu

Tên bundle gợi ý game bài, mã có `CardItem3985`, `CardManager3985`, `GroupCards3985` — nhưng đó là **đồ thừa của khuôn**:
- `CardItem3985`, `GroupCards3985` là lớp rỗng (`X/r003/CardItem3985.ts:20-22`, `X/r003/GroupCards3985.ts:20-22`).
- `CardManager3985` đọc `getConfig().CARD_MANAGER` (`X/r003/CardManager3985.ts:96, 123`), khoá này **không có** trong `Config3985.defineConfig` (CFG:43-192).
- Không cảnh, không prefab nào gắn ba lớp đó, và không mã nào gọi chúng (grep `CardManager|GroupCards|CardItem|dealCard|showCardsResult` trong bundle: chỉ chính các tệp đó) [CẢNH].
- Cảnh `R3985L` không có nút nào mang tên "Card" [CẢNH].

Game thật là **máy xèng hoa quả** (vòng 24 ô, đèn chạy rồi dừng, ô LUCKY, ô JACKPOT) **cộng cửa Tài/Xỉu** theo một điểm 1–13 (`RANDOM_SCORE_RANGE`, CFG:162-165; IMG1). Các nút xúc xắc trong cảnh (`oneDice`, `TwoTwo`, `AnyThree`…) và `LastResultPanel3985` là đồ thừa Sicbo, không gắn [CẢNH].

`CompoBet3985` **không phải "cược kết hợp"**: nó là khung 10 ô cược (kế thừa `BTCompoBet`, CB:27). Mỗi ô là một cửa đứng một mình; client gửi từng cửa riêng (§4). Không có cửa ghép nào.

Thành phần sống (gắn trong cảnh/prefab) [CẢNH]: `RollerSymbols3985`, `RollerLight3985`, `TableHistory3985`, `CompoBet3985`/`Betitem3985`/`BetBGHighlight3985`, `ChipManager3985`/`ChipHolder3985`/`ChipBox3985`, `Jackpot3985`, `JackpotNotify3985`, `PlayerManager3985` + `PlayerItem3985`/`OtherPlayerItem3985`, `PopupListUser3985`, `PopupHistory3985`, `PopupTopWiner3985`, `PopupHelp3985`, `ChatPopup3985`, `Timer3985`, năm trạng thái. **Không gắn:** `TopUserBet3985`, `SlideBets3985`, `ListGateMaxBetAmount3985`, `GotJPAwardsAnim3985`, `LastResultPanel3985`, `LastResultForAnim3985`, `CoinEffect3985`, ba lớp lá bài.

## 3. Vận chuyển

Y hệt HS §3 (engine.io v3, `socket-info`/`sId`, khoá XOR, `q52` lên, `"2"`/`"1"` xuống, ack, kênh `presence-*`): cùng thư viện `game-network`. Khác: `serviceId`, `chatServiceId`, tiền tố kênh là `"3985"`.
`commandId` client sinh là UUID (`_restored_scripts/_chunks_common/game-network.ts:301-305`); lần gửi lại của CommandManager mang cùng `commandId` (HS §4).

🔴 **`GameState3985` kế thừa thẳng `BTGameState`** (GS:16, 33, 468), **không** qua `BTGameStateTable` như Baccarat và Roulette (HB §2, HR §2). Nó tự viết lại cược, đổi pha, rời bàn, đọc dữ liệu (GS:96-466). Mọi khác biệt ở §4–§6 bắt nguồn từ đây; đừng chép nguyên khuôn Baccarat.

## 4. Lệnh client gửi

Cùng bảng HS §4 (`client-join-game-request`, `glt`, `client-leave-table-request`, `get-chat-history`, `chat-message`, `client-state-request`), thay `serviceId:"3985"`. Chỉ hai lệnh do mã Xèng tự dựng (GS:303, 343).

### 4.1 🔴 `client-betting-request` — GS:291-314 (ghi đè BGS:1316-1366)

`{serviceId:"3985", bettingDetails:[{type:<cửa 1..10>, betAmount:<xu>}], token, gn, commandId}`
- 🔴 **Không có `idx`, không có `remains`** (bản nền có cả hai, BGS:1330-1331, BGT:530-541). Không có `type`/`reqType` cấp lệnh.
- `betAmount` là **TỔNG** của người chơi trên cửa (đã xác nhận + đang chờ): `_sendCacheBetting` lấy `getAllSubmitingGate()` (BGS:1382-1405; GBM:215-224), như HS §4.
- Client gom cược 300 ms, chậm nhất 1 s (`_bettingTimeCached`, BGS:445-452, 1375-1380); một lệnh có thể đang chờ khi lệnh sau đã gửi.
- Gửi lại: lớp mạng gửi lại tối đa 3 lần, cùng `commandId` (`buildCommandStrategy`, BGS:518-528). Sau Panic_Mode/`glt`, vào lại pha cược thì client gửi lại các cửa đổi **bằng commandId mới**, vẫn là tổng (GS:135 `_sendCacheBetting`).
- Client tự dừng cược khi còn **1,5 s** tới `nt` của pha 1 (`fe0030` cục bộ, GS:319-321; Baccarat 3 s, Roulette 5 s, Sicbo 2 s). Server vẫn tự kiểm giờ khoá.
- Trước khi gửi, client tự kiểm trần mỗi cửa từ `mxa` và số dư (GBM:41-63) — server vẫn kiểm lại.
- Gấp đôi / cược lại: chỉ đổi phỉnh ở client (BS:165-171; BBW:184-219), lệnh vẫn là tổng từng cửa.
- Trả lời chờ trong **3 s**: `cbr` ở kênh `private` mà `cId` **chứa** commandId, hoặc bất kỳ `ep` nào; không có ⇒ Panic_Mode ⇒ `glt` (GS:304-313).

⇒ Danh tính một lệnh cược ở server là **`commandId`** (UUID của client), không phải `idx`. Lệnh thiếu `commandId` không có danh tính.

### 4.2 `client-leave-table-request` — GS:331-361

`{serviceId, token}`; client chờ `ltb` hoặc `lg` có `cId` = commandId của lệnh (GS:347, 351-356; khoá đổi tên GS:88-89). Server trả `lg` như Roulette/Sicbo (HS §5.7).

## 5. Khung server gửi

Tên ô trên dây là tên NGẮN; client đổi sang tên dài bằng `_convertProp` chỉ khi ô ngắn có mặt (GS:446-448). Xèng đổi (GS:449-466):
- bảng: `v→version`, `tId→tableId`, `tbd→tbds`, `lbd→lbds`, `cp→cps`, `gwr→gwrs`;
- người: `v→version`, `pbd→pbds`, `gwr→gwrs`, `ttb→ttbam`, `tbr→tbrs`, `pwr→pwrs` (**không** đổi `tId→tbId` — client tự lấy `tId` khi cần, BGS:986).

Khoá sự kiện (GS:80-91; còn lại theo KM): `nlr`, `mst`, `ep`, `pfe` (← `player-finish-event`), `lg`, `ltb`, `jgr`, `jtr`; `tsu` (KM:70), `tbr` (KM:76), `cbr` (KM:74), `psu` (KM:56).

### 5.1 `nlr` (vào bàn) và `mst` (trả `glt`) — GW:101-230, GW:232-280

Phong bì như HS §5.1 (khoá `userId` = dòng người, khoá `userInfo.tableId` = dòng bàn, `cId`/`commandId`; `mst` ghi cả hai ô commandId, HS §5.7).

| Dòng | Ô | Nghĩa | Nguồn |
|---|---|---|---|
| bàn | `gn`, `cs`, `ps`, `cp`, `tbd` | như Baccarat | GW:106-133, 184-190 |
| bàn | `rob` | phỉnh, **xu** | GW:124, 128; GD:418 |
| bàn | `gr` | tỷ lệ in trên 10 ô cược (§6) | GW:125, 129; CB:194-221; BI:106-108 |
| bàn | 🔴 `mxa` | trần mỗi cửa, **xu**. `MAXBET` của client là `undefined` (DR:41 đọc `getConfig().MAXBET`, CFG chỉ có `static MAX_BET`, CFG:209) ⇒ **thiếu `mxa` thì không dựng được cửa, không cược được** | GS:42-43, 374-389; GW:178-180 |
| bàn | 🔴 `s` | bố cục vòng 24 ô `"<ô>:<loại>,…"` (§10). Chỉ đọc ở `nlr` | GW:126, 130; RS:196-210 |
| bàn | 🔴 `j` | hệ số JACKPOT `"<bất kỳ>:<hệ số>"`, client in phần sau (mặc định 10). 🔴 **Bắt buộc**: thiếu thì `U[1]` trên `null` ném lỗi cuối `_setupTable` | GW:181-183; GD:450-454; CFG:180 |
| bàn | `rh` | lịch sử 15 ô trên thanh (§6) | GW:110-112; TH:81-109 |
| bàn, pha 3/4 | `r` | kết quả ván (§6): vào ở pha 3 thì quay đèn tiếp (nếu đủ giờ), pha 4 thì hiện tĩnh | GW:107, 137; GD:448; RS:406-410 |
| bàn, pha 4 | `gwr` | cửa thắng: sáng ô (trừ khi `js` của người) | GW:127, 135; GD:449 |
| người | `pi` (bắt buộc), `pbd`, `ttb` | ví, cược của mình, tổng cược | GW:113-117, 144-153 |
| người, pha 4 | `jpn`, `js` | danh sách trúng JACKPOT; cờ "ván JACKPOT" (không sáng ô) | GW:151-152, 156-158; GD:449, 452 |
| người, `mst` pha 4 | như `pfe` (§5.6) | `makeScriptResume` chạy `makeScriptPlayerState` khi `gn` khớp và pha ≠ 0 | GW:267-270 |

`er` (tỷ lệ phụ) client đọc nhưng cảnh không có nhãn nào cho nó (`extraRate` rỗng [CẢNH]) ⇒ **không gửi**. `lhr` chỉ phát `UPDATE_STATISTIC` mà không ai nghe ⇒ **không gửi**. `dr`, `jpwin` client đọc nhưng không dùng (GW:107, 150-156).

### 5.2 `tsu` — đổi pha (kênh bàn) — GS:209-245; GW:282-347

`{tId, v, gn, cs, cp, tbd, ps, mxa?, rh?, r?, p?}`; `v` tăng ngặt (GS:234). Client chỉ nhận `tsu` ở kênh `presence` (GS:219, 232).
- **Đổi `gn` hoặc pha lùi** ⇒ client xoá ván cũ (GW:285-293), và với pha 0 tự đặt lại vòng đèn (`_resetRoller`, GW:357-359).
- Pha 0: `mxa` có mặt thì client dựng lại cửa (GS:374; BGS:722-738) [ĐỀ XUẤT: gửi như Sicbo]. `gr` ở `tsu` **không ai đọc** (chỉ `tbr` và `mst` đọc `gr`+`er`, BW:56-65) ⇒ không gửi.
- 🔴 **Pha 3: kết quả đi trong khung BÀN**, không có `pse`: `r` (+ `p`) ⇒ `_showGameResults` với `totalTime = (nt − st)/1000`, `leftTime = (nt − svt)/1000`, `pin = p` (GW:318-326; BD:237-238; SRS:45-62). Vì vậy `r` **không bao giờ** có trong khung trước pha 3, và `nt` của pha 3 cũng chỉ lộ ở pha 3 (độ dài pha 3 phụ thuộc kết quả, §7).
- `rh` đổi ⇒ thanh lịch sử chạy hoạt cảnh thêm ô (GW:327-331) [ĐỀ XUẤT: thêm kết quả ván vào `rh` từ `tsu` pha 4].
- `lhr` không gửi (§5.1).

### 5.3 `tbr` — tổng cược cả bàn — BW:23-67; GS:187-199

`{tId, v, gn, tbd, lbd, ps?, psm?}` — như HS §5.3: `gn` phải là ván đang chạy, `v` **không nhảy quá 1** (GS:193-194), `lbd` = cược mới theo người (`"a"` cho người không ngồi), tiền ×100 cố định (BW:43). Không gửi `tw` (thành phần `TopUserBet3985` không gắn), không gửi `gr`/`er`.

### 5.4 🔴 `cbr` — xác nhận cược (riêng) — GS:169-186

Dòng người chơi kèm `cId`. Client: tra **`_bettingDetailsByCmdId[cId]` khớp nguyên** (GS:173-175) — 🔴 KHÁC `BTGameStateTable` (tách `;`, BGT:265-276). Bỏ qua nếu `gn` khác ván đang chạy hay `version` không lớn hơn (GS:177-178); rồi đọc `pbds` để xác nhận cược (BGS:1411-1426), `ttbam`, `pi`.
⇒ **Mỗi lệnh một `cbr`, `cId` là đúng một commandId.** Gộp hai commandId nối `;` thì lệnh chờ không bao giờ được xác nhận (ví đứng "đang chờ" tới hết pha cược).

### 5.5 `ep` — lỗi

Mảng, phần tử cuối `{code, commandId}`. Lỗi cược client trả phỉnh khi mã thuộc **`0031 W2001 W2004 W2008 W2408 W2500 W29999 W2005`** (BGS:857-859, tách `commandId` theo `;`, BGS:861-880) — 🔴 bản nền: có `W2005`, **không có `0101`** (khác BGT:295-297). `0099` bảo trì, `0033`/`0100` thoát, `0027`/`""` huỷ đăng ký kênh (GS:107).

### 5.6 `pfe` — kết thúc ván (riêng, đầu pha 4) — GW:485-591; FS:68-187

`{cs:"4:st:nt", v, gn, tId, gwr, brs, pwr, tbr, prd, wam, tam, ttb?, jpn?, js?}`. Client chỉ nhận khi `gn` khớp và `v` lớn hơn (GS:200-208). Các hành động pha 4 **nối đuôi** nhau trong một hàng (`runStateActions` cùng mã `"show_result"`, ST:57-63):

| Ô | Dạng / dùng | Nguồn |
|---|---|---|
| `gwr` | cửa thắng nối `,`. 🔴 **Bắt buộc khi người nhận còn phỉnh trên bàn**: `fadeLoseChip(gwr)` gọi `.split` (CM:39-41, 98-111). Đủ 10 cửa (ván JACKPOT) ⇒ client không sáng ô (FS:182-187) | GW:534-537, 578; FS:85-90 |
| `tbr` | `"<cửa>:<RÒNG/100>,…"` cả bàn: phỉnh thắng bay về ô (2 s) | FS:92-101 |
| `prd` | `"<id>:<cửa>\|<GỘP/100>;…,a:…"`: phỉnh từ ô về người; `"a"` về ghế 7 | FS:103-123 |
| `pwr` | `"<id>:<GỘP/100>,…"`; dòng của mình chỉ hiện khi `pwr` khác rỗng (BGW:152-181, như HB §12) | GW:579; FS:125-152 |
| `wam` / `tam` | thắng gộp / tiền hoàn của mình, **xu nguyên**; Xèng không có hoàn ⇒ `tam` 0 | GW:493-494, 579 |
| `brs` | `"<cửa>:<tiền/100>:<w\|l>,…"` của mình; `w` ⇒ "+tiền" trên ô (CB:237-253) | GW:538-572; FS:154-163 |
| `jpn` | ván JACKPOT: `"<id>:<tên>:<tiền/100>,…\|<số người>"`. Mình thắng (`wam` > 0) ⇒ hiệu ứng JACKPOT cuộn tới `wam` 6,5 s, bảng tên hiện cùng lúc; không ⇒ chỉ bảng tên, 6,5 s | GW:416-437, 527-533; FS:165-180; JP:65-90; JN:82-94 |

### 5.7 Khác — `psu`, `mst`, `wallet-updated`, `state-pushed`, `chat-message`, `chat-history`, `lg`, `update-token`

Như HS §5.7 và HR §4.7. `sru` (KM:82) client nghe ở pha 2–3 (GS:157-168) nhưng **không cần gửi**. `anim-event` chỉ có hoạt cảnh người chia của Sicbo (GW:474-483) ⇒ không gửi. Chat: không bật lịch sử chat (`isEnableChatHistory` = false, GS:48-50); câu gợi ý riêng (CFG:58); ngưỡng chat **20K** của cc-common (`CC/r025/BTConfig.ts:261`, Xèng không ghi đè — như Sicbo/Kim Tài/Roulette trước vá chat).

## 6. Ngữ pháp ô và đơn vị

Tiền bàn **xu/100** như Baccarat (`tableAmountMultiplier` 100, BGW:25-26; BBW:229-245; BW:43), **không** /1000 như Roulette.

| Ô | Dạng | Đơn vị / nguồn |
|---|---|---|
| `tbd`, `pbd`, `lbd`, `tbr`, `prd`, `pwr`, `brs`, `psm`, `jpn`, `ps`/`pi` (ô tiền) | như HB §6 | xu/100 |
| `mxa`, `rob`, `wam`, `tam`, `ttb` | | xu |
| `cs` | `"<pha>:<st>:<nt>"` | GS:362-373 |
| `gn` | chuỗi; client in nguyên (GD:418, 496). Ảnh luật vẽ `#006604` [ẢNH IMG1] ⇒ [ĐỀ XUẤT] `"#"` + số ván đệm 6 chữ số | |
| `ps` / `pi` | `id:tên:avatar:tiền/100:…`; client đọc ô 0–3 (BPW:83-88). 🔴 Xèng **không** cắt ô 4 như `BTGameStateTable._reFormatUserData` (BGT:682-689): ô 4 của `pi` đọc thẳng làm `uenv` (GS:437-442). Server hôm nay gửi `pi` = `id:tên:avatar:tiền:0:` cho mọi game cc30 ⇒ `uenv` = 0 như ở Sicbo/Baccarat (BD:599-602 `setNoLobbyMode(0 == uenv)`) | |
| `gr` | `"<cửa>\|1:<N>,…"`; ô cược in `"1:N"` thành `"xN"` (BI:106-108) | BGW:140-150 |
| `mxa` | `"<cửa>:<trần xu>,…"` đủ 10 cửa (thiếu một cửa ⇒ "Cannot found BettingGate", GBM:51-52) | GS:374-389 |
| `s` | `"<ô 1..24>:<loại 1..19>,…"` | GW:390-400 |
| `r` | `"<điểm>\|<20\|21\|22>:<ô>[,<ô>…]"` — điểm 1..13; 20 Xỉu, 21 Hoà (7), 22 Tài (CFG:88-92); danh sách ô: ô đèn dừng, rồi các ô LUCKY lần lượt (tối đa 4 ô: lịch sử chỉ có 4 biểu tượng, PH:200-210, 266-268) | GW:373-388; RS:282-293, 411-437 |
| `p` | ô đèn đang đứng lúc bắt đầu quay (1..24; vắng ⇒ ô 1) [ĐỀ XUẤT: ô dừng cuối của ván trước] | GW:303, 324; RS:414 |
| `rh` | `"<20\|21\|22>:<loại 1..19>,…"`, **mới trước** (client đảo, ô cuối sáng), 15 ô [ĐỀ XUẤT: loại của ô đèn dừng — LUCKY hiện cỏ bốn lá, JACKPOT hiện vương miện]; mã 21 ẩn biểu tượng Tài/Xỉu | TH:81-109, 132, 161-174 |
| `j` | `"<x>:<hệ số>"` — [ĐỀ XUẤT] `"1:10"` | GD:450-454 |
| `jpn` | `"<id>:<tên>:<tiền/100>,…\|<tổng người>"` | GW:416-437 |

## 7. Vòng đời, thời lượng hoạt cảnh

Năm trạng thái: **0 Start_Table → 1 Betting → 2 End_Betting → 3 Show_Result → 4 Finish → 0** (GS:51-79; `GameStatesConfig3985`). Client chờ khung đổi pha trong `nt − svt + 1000` ms, không thì Panic_Mode (GS:209-227). Không số nào cho pha 0, 1, 2 trong client; pha 1 hiện đồng hồ, pha 3 ẩn số (GD:490-495).

**Pha 3 — đèn chạy** (`RollerSymbols3985`, tham số trong cảnh [CẢNH]: `timeFinishRound` 0,5 s/vòng, `timeShowResult` rút 0,8–1,3 s, `timeShowLucky` 2 s, `timeDelayResult` 1,4 s; RS:576-617):
- client tự tính thời gian chạy thường `u = leftTime − (timeShowResult + 2·số lần LUCKY + 1,4)` (RS:421-425) rồi dừng ở ô đầu của `r`, chạy thêm từng ô LUCKY (RS:427-430, 488-521);
- vào giữa pha 3 mà còn ≤ 3,7 s ⇒ hiện tĩnh (`checkTimeCanResume`, RS:406-410). Ghi chú: client so `indexOf(jackpotIndex) > 0` (JACKPOT ở vị trí **sau** ô đầu) — lỗi gốc vô hại, chỉ đổi 1,4 s chờ;
- một lần LUCKY thật sự mất 1 s chờ + tới ~34 bước × 1/24 s ≈ **tới 2,4 s**, nhiều hơn 2 s client dành ⇒ thiết kế cho mỗi lần LUCKY **3 s** để đèn không bị cắt (pha 4 vào sẽ dừng đèn và hiện tĩnh, FS:45-56).

**Pha 4 — trả thưởng** (hàng nối đuôi, ST:57-63): JACKPOT 6,5 s (CFG:167; FS:165-180) → sáng ô 0,01 s → "+tiền" trên ô 1,5 s → thu phỉnh thua 0 s + phỉnh thắng về ô 2 s + về người 1 s + số thắng 0,5 s (FS:68-163) ⇒ **~5 s thường, ~11,5 s ván JACKPOT**.

Đề xuất thời lượng ở `THIET-KE-XENG.md` §4.2.

## 8. REST (gốc `API_URL` = `/cc30/`)

| Lệnh | Tham số | Client đọc | Nguồn |
|---|---|---|---|
| `POST auth/token/login`, `GET config.json` | như HS §2.1 | | dùng chung |
| `GET history/getUserHistory` | `gameId=ktrng_3985`, `size=1`, `curPage`, token | `{data:{curPage,totalPage,resultList:[{gameNum,timeMilli,gain,items:[{code,value,gain}],result:[{commonSIds,scoreSId,score}]}]}}` — §8.1 | `CC/r038/BTPopupHistory.ts:192-211`; PH:110-244 |
| `GET history/getLastResult` | — | client này **không gọi** (`_updateLastResult` chỉ phát sự kiện, GD:470-472; không ai phát `CALL_API_GET_LAST_RESULT`) ⇒ trả rỗng | grep bundle |
| `GET action/3985/getTopWinnersInfo` | `size=100`, token | `{data:{winners:[{rank, displayName, winAmount:<số>, avt}]}}`; hạng ≤ 3 có huy chương; không ảnh đại diện (`_loadAvatar` rỗng) | PTW:44-126; `CC/r025/BTConfig.ts:248` |
| `POST action/3985/getTablePlayers` | JSON `{currPage, pageSize:15}`, token | 🔴 **dạng Sicbo/Roulette, KHÁC Kim Tài**: `{data:{currPage,totalPage,players:"id:tên:avatar:tiền/100:,…"}}`. `GameState3985.callApiGetPlayerListFrom` (GS:393-414, dạng Kim Tài) không ai gọi | `CC/r038/BTPopupListUser.ts:151-168`; `BTGameState.callApiGetPlayerList`; BPW:140-162 |
| `history/getStatistic*`, `jackpothistory/rng` | — | **không có** popup thống kê, không có lịch sử hũ trong bundle | grep bundle |

### 8.1 `getUserHistory` — một ván mỗi trang (PH:82-244)
- `items[]`: `code` = **id cửa 1..10** (ảnh ô qua `MAP_BET_SPRITE_INDEX`, PH:143-146), `value` = cược, `gain` = ròng có dấu (xanh nếu > 0, PH:82-95).
- `result[0].commonSIds`: mảng **loại ô 1..19** (ô dừng rồi các ô LUCKY), tối đa 4 biểu tượng (PH:200-210, 266-268); `scoreSId` 20/21/22 (PH:224-242); `score` số 1..13 (in 2 chữ số).
- `gameNum` + `" (dd/MM/yyyy - hh:mm)"` in ở đầu (PH:115-117, 163-165). Trang: `curPage`, `totalPage`; nút trước/sau theo hai số đó (PH:195-198).

## 9. Luật (từ ảnh luật — bundle KHÔNG có mã luật)

**Cách chơi** [ẢNH IMG1]: "Người chơi đặt vào cửa bất kỳ. Hết thời gian đặt cược, hệ thống sẽ bắt đầu quay thưởng kết quả ngẫu nhiên để xác định thắng thua." "Đối với cửa TÀI/XỈU, hệ thống sẽ chạy ngẫu nhiên các điểm từ 1 đến 13. Số điểm dừng lại cuối cùng sẽ được dùng để tính kết quả." "Lưu ý: Nếu kết quả là điểm 7, cửa TÀI/XỈU sẽ được tính là thua." Lưu ý ở hình: "Đã bấm thì không thể hoàn tác" (không huỷ cược); "Số tiền cược thất bại … sẽ được hoàn lại vào ví".

**Cửa cược & trả thưởng** [ẢNH IMG1] — "1 ăn N" là **trả N lần cược, gồm vốn** (ví dụ JACKPOT bên dưới cộng `200K×10 + 100K×10 + 100K×2 = 3,2M`):

| Cửa (`type`) | Tên ô (prefab) | Ô thường | Ô "x3" |
|---|---|---|---|
| 9 | `Star` (Ngôi sao) | 1 ăn 5 | 1 ăn 3 |
| 5 | `Apple` (Táo) | 1 ăn 10 | 1 ăn 3 |
| 3 | `Mango` (Xoài) | 1 ăn 15 | 1 ăn 3 |
| 4 | `WaterMelon` (Dưa hấu) | 1 ăn 20 | 1 ăn 3 |
| 6 | `Orange` (Cam) | 1 ăn 20 | 1 ăn 3 |
| 7 | `Bell` (Chuông) | 1 ăn 30 | 1 ăn 3 |
| 10 | `TripleSeven` (777) | 1 ăn 40 | 1 ăn 3 |
| 8 | `Bar` (BAR) | ô BAR x25: 1 ăn 25 · x50: 1 ăn 50 · x100: 1 ăn 100 | — |
| 2 | `Small` (Xỉu, 1–6 điểm) | 1 ăn 2 | — |
| 1 | `Big` (Tài, 8–13 điểm) | 1 ăn 2 | — |

Thứ tự id cửa: CFG:76-87 (`MAP_BET_BOX`) = thứ tự ô trong cảnh [CẢNH: `listBetBoxes` = Big, Small, Mango, WaterMelon, Apple, Orange, Bell, Bar, Star, TripleSeven].

**Kết quả đặc biệt** [ẢNH IMG2]:
- **JACKPOT:** "Khi quay ra [JACKPOT], toàn bộ cửa cược sẽ được trả thưởng x10 tiền cược. Ngoài ra, người chơi vẫn được tính thắng thua theo kết quả của TÀI/XỈU." Ví dụ: Cam 200K + Tài 100K, kết quả 8 (Tài) và JACKPOT ⇒ `200K×10 + 100K×10 + 100K×2 = 3,2M`.
- **LUCKY:** "Khi quay ra [LUCKY], vòng quay sẽ chạy lại ngẫu nhiên 2 hoặc 3 kết quả trừ biểu tượng JACKPOT và LUCKY, các kết quả này sẽ không bị trùng lặp." "Kết quả của những lần quay này sẽ được dùng để tính kết quả thắng thua." "TÀI/XỈU sẽ không được chạy lại ở vòng quay Lucky." Ví dụ 2 lần: Cam rồi Táo ⇒ cửa Cam và Táo thắng theo tỷ lệ. 🔴 "Không trùng lặp" **mơ hồ**: khác ô hay khác biểu tượng — câu hỏi Q3 của thiết kế.
- **Bảng mức cược tối đa:** 8 cửa hoa quả + BAR: **50M**; Tài, Xỉu: **200M** — khớp `Config3985.MAX_BET` (CFG:209). Đơn vị: mỗi người, mỗi cửa, mỗi ván (bộ kiểm trần của client cộng dồn tổng của người chơi trên cửa, GBM:41-63).
- Không có xác suất nào trong ảnh hay trong mã: **xác suất (RTP) là quyết định của server** (thiết kế §4.1).

## 10. Vòng 24 ô

**Loại ô** (`MAP_RESULT_BOX`, CFG:117-140): 1 Xoài · 2 Xoài x3 · 3 Dưa hấu · 4 Dưa hấu x3 · 5 Táo · 6 Táo x3 · 7 Cam · 8 Cam x3 · 9 Chuông · 10 Chuông x3 · 11 BAR x100 · 12 BAR x50 · 13 BAR x25 · 14 Ngôi sao · 15 Ngôi sao x3 · 16 777 · 17 777 x3 · 18 JACKPOT · 19 LUCKY (20/21/22 là mã điểm Tài/Xỉu). Ảnh theo loại: `resultMap[loại − 1]` (`getResultFrameById`, CFG:141-161, 205-207), đã đối chiếu tên ảnh từng loại trong cảnh [CẢNH] (vd. loại 11 = `Symbol_Bar_Red`, 13 = `Symbol_Bar_Blue`, khớp màu BAR x100 / x25 ở IMG1).

**Bố cục do server gửi** (`s`, RS:196-210): client đặt ảnh, hiệu ứng, âm thanh theo loại từng ô; ghi nhớ ô LUCKY và ô JACKPOT (RS:207-208). Không gửi `s` thì mọi hiệu ứng theo loại mất. Cảnh có sẵn bố cục mặc định 24 ô `symbol1..symbol24` (xoay chiều kim đồng hồ từ góc trên trái) [CẢNH] — [ĐỀ XUẤT] server dùng **đúng bố cục này**:

| Ô | 1 | 2 | 3 | 4 | 5 | 6 | 7 | 8 | 9 | 10 | 11 | 12 |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| Loại | 3 Dưa hấu | 8 Cam x3 | 9 Chuông | 13 BAR x25 | 12 BAR x50 | 11 BAR x100 | 1 Xoài | 14 Ngôi sao | 7 Cam | 6 Táo x3 | 19 LUCKY | 3 Dưa hấu |

| Ô | 13 | 14 | 15 | 16 | 17 | 18 | 19 | 20 | 21 | 22 | 23 | 24 |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| Loại | 5 Táo | 4 Dưa hấu x3 | 14 Ngôi sao | 17 777 x3 | 16 777 | 1 Xoài | 10 Chuông x3 | 7 Cam | 15 Ngôi sao x3 | 5 Táo | 18 JACKPOT | 2 Xoài x3 |

Đếm: mỗi hoa quả 2 ô thường + 1 ô x3 (Chuông, 777: 1 + 1); BAR 3 ô (x25, x50, x100); JACKPOT 1; LUCKY 1. Ô 10, 12 trong cảnh dùng ảnh "spin" (`symbol_spin_apple_x3`, `symbol_spin_watermelon`) — cùng loại Táo x3, Dưa hấu. Ảnh chụp bàn ở IMG1 cho cùng thứ tự hàng trên (Dưa hấu, x3, Chuông, BAR x25, x50, x100…).

## 11. Giống và khác Baccarat Kim Tài, Roulette 3D

| Mục | Baccarat 3971 | Roulette 3959 | Xèng 3985 | Hệ quả server |
|---|---|---|---|---|
| Vận chuyển, phong bì, ack, ví, chat, `glt`/`mst`, rời bàn | cc30 | giống | **giống** | không đổi `Games/Cc30` |
| Lớp trạng thái client | `BTGameStateTable` | `BTGameStateTable` | 🔴 `BTGameState` + tự viết lại | mọi dòng dưới |
| Lệnh cược | `idx` + `remains` | `idx` + `remains` (+`reqType`) | 🔴 **không `idx`, không `remains`** | danh tính lệnh = `commandId` |
| `betAmount` | tổng trên cửa | tổng | **giống** (tổng) | thu phần chênh, gửi lại không thu hai lần |
| `cbr.cId` | tách `;` | tách `;` | 🔴 khớp nguyên | một `cbr` một lệnh (server vốn làm vậy) |
| Mã lỗi cược client nhận | …`W29999 0101` | như Baccarat | 🔴 …`W29999 W2005`, không `0101` | server chỉ dùng `0031`: không đổi |
| Dừng cược ở client | 3 s | 5 s | 🔴 1,5 s | |
| Pha | 0 1 2 3 4 | 0 1 2 4 | 0 1 2 3 4 | |
| Kết quả lên dây | `pse` riêng, pha 3 | `pfe`, pha 4 | 🔴 `tsu` của **bàn**, pha 3 (`r`, `p`) | kết quả là của bàn |
| Đơn vị tiền bàn | xu/100 | xu/1.000 | xu/100 | như Baccarat |
| Cấu hình cửa | `mxa` + `gr` | `gg` | `mxa` + `gr` + 🔴 `s` (vòng) + 🔴 `j` (bắt buộc) | |
| `pi` ô 4 | bị cắt | bị cắt | đọc thẳng (`uenv`) | gửi `0` như hôm nay: giống |
| Nghĩa `1:N` | gồm vốn | lãi N | **gồm vốn** | trả = cược × N |
| Số cửa | 5 | 157 | 10 | |
| Kết quả | lá 0..51 | số 0..36 | 🔴 điểm 1..13 + 1–4 ô của vòng 24 | |
| Huỷ cược | không | có | không ("không thể hoàn tác") | |
| MD5 | có | không | không | rút kết quả lúc KHOÁ |
| Hũ | không | Thần Tài (Mô hình A, `nw`/`ja`…) | 🔴 ô JACKPOT ×10 trong bảng trả; **không** đồng hồ hũ, không `ja` | không cần khung hũ |
| Lịch sử bàn | `rh`/`rh2` | `rh` | `rh` 15 ô `"<mã điểm>:<loại ô>"` | |
| Thống kê / cầu | có | có | 🔴 không có | |
| Danh sách người chơi | `{totalHits, players}` | `{currPage,totalPage,players}` | `{currPage,totalPage,players}` | như Roulette |
| Ghế | 7 | 7 | 7 | |
| Phỉnh `rob` | xu, có 2M | /1.000 | xu, có 2M (mặc định client, CFG:46-52) | |
| Chat | ≥ 20K → vá #15 | ≥ 20K → vá #19 | ≥ 20K, chưa vá | câu hỏi Q8 |

## 12. Đừng nhầm

- Không lá bài, không MD5, không xúc xắc — `_parseDiceResult`, `_parseLastHistoryResult`, `_makeScriptShowDiceResult`, `diceShaker`, `squeezeHolder`, `LastResultPanel3985` là đồ thừa Sicbo/Baccarat (GW:67-99, 402-414; GD:43-46, 109-124).
- Id **cửa** (1..10, ô cược) ≠ **loại ô** của vòng (1..19) ≠ **vị trí ô** (1..24). `gwr`, `tbd`, `pbd`, `brs`, `items[].code` là id cửa; `s` (phần sau), `rh` (phần sau), `commonSIds` là loại ô; `r` (phần sau), `p`, `s` (phần trước) là vị trí ô.
- Mã điểm 20/21/22 (Xỉu/Hoà/Tài) ≠ id cửa 1/2 (Tài/Xỉu).
- `tbr` sự kiện (tổng cược) ≠ ô `tbr` trong `pfe` (ròng theo cửa) — như Sicbo.
- `cc30-xi-hoang-gia-3966` (gid 422) mới là game bài cc30 — không liên quan.
