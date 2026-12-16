# Hợp đồng dây — Xì Dách (họ game) · bản "Hoàng Gia" (gid 422, bundle `cc30-xi-hoang-gia-3966`)

> 🗄️ **[LƯU-TRỮ — Xì Dách Hoàng Gia 422 (dây cc30 của Sunwin) bỏ ở gói 2D, 2026-12-17; mã dây của nó không còn.]** Giữ vì
> luật của họ Xì Dách mà 2422 chạy dẫn về đây: lá bài (§2), thời lượng các pha (§7), ảnh luật (§11), cửa cược (§12).

Ngày: 2026-11-06 · Trạng thái: 🟢 HIỆN HÀNH — **ĐÃ DUYỆT 2026-11-06** (cùng `THIET-KE-XI-HOANG-GIA.md` §13); hợp đồng dây client của Xì Hoàng Gia, đọc từ mã client.

**Nguồn:** mã client `C:\SourceCode\Client\assets\` (repo Client, chỉ đọc). Ký hiệu như `HOP-DONG-BACCARAT.md`:
- **[TỰ ĐỌC]** — người lập tự mở dòng đó ngày 2026-11-06;
- **[AGENT]** — hai lượt trinh sát chỉ-đọc cùng ngày dẫn dòng, chưa tự mở lại (phải tự đọc trước khi cài phần dựa vào nó);
- **[ẢNH]** — đọc từ ảnh luật trong bundle (chữ trắng trên nền trong suốt — ghép nền tối mới đọc được);
- **[TÍNH]** — tính chính xác bằng phân số.

Chưa bắt khung bản live nào ⇒ mọi tham số game (thời lượng, trần, số bàn) là **đề xuất** ở thiết kế, không phải số đo.

**Viết tắt** (gốc `Client/assets/`; `X/` = `cc30-xi-hoang-gia-3966/_restored_scripts/`, `CC/` = `cc-common/_restored_scripts/`):

| Viết tắt | Tệp |
|---|---|
| CFG / GS / GW / DIR | `X/r000/Config3966.ts` / `GameState3966.ts` / `GameWriter3966.ts` / `Director3966.ts` |
| PUB / PRV | `X/r000/GameWriterPublicTable3966.ts` / `GameWriterPrivateTable3966.ts` (bộ dựng khung bàn chung / bàn solo) |
| EVN / DS / GSC / TTC | `X/r000/EventNetwork3966.ts` / `DataStore3966.ts` / `GameStatesConfig3966.ts` / `TableTypeConfig3966.ts` |
| BG / BGM | `X/r000/BettingGate3966.ts` / `BettingGateManager3966.ts` |
| GD / PCS / PD / HP / FIN / BET / DEAL / SR | `X/r009/GameDirector3966.ts` / `PlayingCardState3966.ts` / `PlayerDrawState3966.ts` / `HostPlayState3966.ts` / `FinishState3966.ts` / `BettingState3966.ts` / `DealCardsState3966.ts` / `ShowResultState3966.ts` |
| CM / CI / CSC / CST / SQ | `X/r001/CardManager3966.ts` / `CardItem3966.ts` / `CardScore3966.ts` / `CardStrength3966.ts` / `SqueezeSpineCard3966.ts` |
| RI / LB | `X/r007/RoomItem3966.ts` / `Lobby3966.ts` |
| PH / HI / PTW / CHAT / POPS / SETB | `X/r008/PopupHistory3966.ts` / `HistoryItem3966.ts` / `PopupTopWinner3966.ts` / `ChatPopup3966.ts` / `PopupSetting3966.ts` / `SettingButton3966.ts` |
| BGS / BBS / BKM / BTD / BTC | `CC/r023/BTGameState.ts` / `CC/r023/BTBonusGameState.ts` / `CC/r024/BTKeyMapping.ts` / `CC/r025/BTDirector.ts` / `CC/r025/BTConfig.ts` |
| GN | `_restored_scripts/_chunks_common/game-network.ts` |
| IMG1–4 / IMGS | `cc30-xi-hoang-gia-3966/resources/images/popups/popup_help/content_helpinfo_1..4.png` (tab bàn chung) / `content_banrieng.png` (tab bàn solo) |
| HS / HB | `HOP-DONG-SICBO.md` (vận chuyển cc30) / `HOP-DONG-BACCARAT.md` |

## Mục lục
1. Bản đồ và mở game · 2. Cấu hình, lá bài, 🔴 atlas thiếu · 3. Vận chuyển — khác Baccarat ở lớp gốc · 4. Lệnh client gửi ·
5. Khung server gửi · 6. Ngữ pháp ô · 7. Vòng đời ván · 8. 🔴 Lá úp · 9. Nặn bài, chống non · 10. REST · 11. Luật (ảnh) ·
12. Cửa, tỷ lệ, trần · 13. Giống / khác Baccarat Kim Tài · 14. Đừng nhầm

---

## 1. Bản đồ và mở game

| Hạng mục | Giá trị | Nguồn |
|---|---|---|
| gid → bundle | **422** `XI_DEALER` → `cc30-xi-hoang-gia-3966`, scene `R3966L`, nền tải `xidealer.png` | `base/…/r000/Define.ts:55, 412, 612-615`; `base/…/r000/GameInfo.ts:172-173` [TỰ ĐỌC] |
| Sảnh | bật: `{"gameID": 422, "prefabName": "data/prefabs/ico_node_xi", "position": 4, "type": 2, "isEnable": true, "typeGame": 4}` | `deploy/client/available-games.json:65` [TỰ ĐỌC] |
| Mã dịch vụ trên dây | `"3966"` (khác gid) | CFG:48-51 [TỰ ĐỌC] |
| Tên game client tự gọi | "Xì Dách Hoàng Gia" (`USER_BLOCKED`) | CFG:299 [TỰ ĐỌC] |
| Bản khác cùng luật trong client | **không có**. Blackjack gid 13 (`tlmn_sam_poker`, luật quốc tế, giao thức Simms) là game khác hẳn | GameInfo.ts:82-83 [TỰ ĐỌC] |
| Hũ | **không có**: `isJPMode()` = false, không scene nào có hũ; chuỗi `NO_JP_HISTORY` là đồ thừa | GS:132-134; CFG:289 [TỰ ĐỌC]; grep `R3966*.scene` = 0 |

Một game, **hai kiểu bàn** cùng một luật [ẢNH IMGS]:
- **Bàn chung** (client: `TABLE_TYPE.PUBLIC = 0`): sảnh liệt kê bàn, tối đa 5 người, mỗi người một tay, cược tụ chính + tụ phụ
  (Cái Đôi, Con Đôi) + **đánh biên** (Con Đôi của người cùng bàn); nhà cái do server cầm.
- **Bàn solo** (client: `PRIVATE = 1`, ảnh luật gọi "BÀN SOLO"): một người chơi với nhà cái, **tối đa 3 tay** (Giữa / Trái / Phải),
  tự bấm "Bắt đầu" để chia, "Ván mới" để chơi tiếp ngay; server tự chọn bàn — client không gửi tham số nào (§4).

## 2. Cấu hình, lá bài, 🔴 atlas thiếu

| Hạng mục | Giá trị | Nguồn |
|---|---|---|
| Phỉnh mặc định `rob` | `1000,5000,10000,50000,100000,500000,1000000,2000000,5000000,10000000,50000000`; `maxChip` 3 (bàn chung) / 4 (solo) = số phỉnh hiện trên khay | CFG:310-319 [TỰ ĐỌC] |
| Chat | chỉ ở bàn chung; ngưỡng số dư 20.000 (nền cc-common); 1 dòng / 5 s; ô nhập dài tối đa 40 | CFG:390; BTC:261-263; GD:957-960; `R3966L.scene:20341` [AGENT] |
| Câu chat gợi ý | 8 câu Xì Dách ("Bài này rút tới nái luôn!"…) | CFG:101 [TỰ ĐỌC] |
| Lá bài trên dây | **chuỗi 2 ký tự** `<hạng><chất>`: hạng `A 2 … 9 M J Q K` (`M` = 10), chất `C` ♥ · `R` ♦ · `H` ♣ · `B` ♠. Client đổi sang chỉ số bằng `CARDS_CODE.indexOf` | CFG:393; PUB:1255-1258; PRV:467-470 [TỰ ĐỌC] |
| Chỉ số lá | `CARDS_CODE` = `AC…KC, AR…KR, AH…KH, AB…KB` ⇒ chỉ số = **chất × 13 + (hạng − 1)**, ♥0 ♦1 ♣2 ♠3; `52` = lưng — cùng khuôn chỉ số với Kim Tài (`HB` §6), KHÁC game bài Simms và Blackjack 13 | skin spine `card_00` = `heart_a` … `card_51` = `spade_k`, `card_52` = `cardback` (`resources/spines/anim_cards/anim_nanbai.json`) [TỰ ĐỌC, kịch bản liệt kê đủ 53 skin] |
| Mã lá lạ | không có "lá ẩn" trên dây: mã rỗng hoặc lạ ⇒ `indexOf` = −1 ⇒ skin `"card_0-1"` (hỏng); mảng rỗng mới là "úp" | CI:170-172; PUB:1284 [TỰ ĐỌC]; CM:576-588 [TỰ ĐỌC] |

🔴 **Client thiếu ảnh `cards.png`** của atlas `resources/images/main_ui/PackAtlas/cards/cards.plist` (53 khung `0.png`…`52.png`, 128 × 172,
ảnh 1843 × 1843; `.meta` trỏ `textureUuid` `611efdda-5bee-4a27-b4e8-dc1108b273c8@6c48a`) — `VA-CLIENT.md` mục "Lỗi có sẵn" 2. Lá tĩnh
(`spriteFrame = atlasCard.getSpriteFrame(id)`, CI:85-94) sẽ trống; hoạt cảnh lật/nặn dùng atlas spine riêng (`anim_nanbai.png`, có
đủ 53 mặt lá 128 × 172) nên vẫn chạy. **Đã thử dựng lại** `cards.png` từ `anim_nanbai.png` theo đúng toạ độ `cards.plist` (spine lưu mặt
lá lật gương; vùng `rotate: true` xoay ngược chiều kim đồng hồ) — đủ 53 khung, đúng thứ tự, đúng hướng; chiều `textureRotated` đã đối
chứng bằng atlas chữ số có sẵn ảnh của Kim Tài. ⇒ vá client bắt buộc, làm được bằng kịch bản tái lập (`THIET-KE` §10).

## 3. Vận chuyển — khác Baccarat ở lớp gốc

Phong bì, XOR, `q52`/`"2"`/`"1"`, ack, `eid`/`id` duy nhất, kênh `/p-…`: **y hệt HS §3** (cùng `GN`).

🔴 **Khác Baccarat/Sicbo:** `GameState3966` kế thừa **`BTBonusGameState`** (chế độ sảnh), không phải `BTGameStateTable` (GS:30) [TỰ ĐỌC].
Hệ quả:
- `defineKeyMapping` của 3966 **thay hẳn** (không gọi lớp cha): chỉ `MULTI_STATE_PUSHED→"mst"`, `CLIENT_JOIN_TABLE_RESULT→"jtr"`,
  `CLIENT_LEAVE_TABLE_RESULT→"ltb"`, `CLIENT_LEAVE_GAME_RESULT→"lg"`, `ROOM_UPDATE→"lu"`, `ERROR_PUSHED→"ep"` (GS:63-72) [TỰ ĐỌC]. Khoá
  khác lấy nguyên tên dài của `BKM` (BGS:464-466) [TỰ ĐỌC] ⇒ lệnh lên dùng tên dài (`client-join-game-request`, `client-leave-table-request`,
  `client-join-table-with-id-request`), khung xuống của bàn là **`state-updated`** (không có `tsu`/`tbr`/`cbr`/`pse`/`pfe` như Baccarat).
- Thư viện mạng đổi tên sự kiện xuống: `jgr`→`client-join-game-result`, `sud`→`state-updated`, `spu`→`state-pushed`, `erp`→`error-pushed`
  (GN:388-394, 468) [AGENT]. 3966 chỉ nghe lỗi tên **`ep`** (GS:70) ⇒ server gửi đúng `ep`.
- `isLobbyMode()` = true ⇒ lệnh vào game mang `env: 1` (BGS:588) [TỰ ĐỌC]; ở sảnh client mở kênh `presence-3966-lobby` (BGS:665-666),
  `presence-3966`, `presence-3966-notify` (GS:615-621) [TỰ ĐỌC]; ở bàn mở `presence-<tbId>` (GS:657-661) [TỰ ĐỌC].
- Mọi lệnh mang thêm `version: 1` và `data.fVer: 1` (GS:161-165) [TỰ ĐỌC] — server bỏ qua.
- Tối đa **3** loại lệnh đang chờ cùng lúc (`getMaxCommand` 3, GS:124-126) [TỰ ĐỌC].
- Chiến lược gửi lại (GS:718-732) [TỰ ĐỌC]: bốn lệnh cược — 3 lần, chờ ack, **cho trùng**; rút/dằn bàn chung — **100 lần**, chờ ack, không
  trùng; còn lại — 3 lần. Lần gửi lại mang **cùng `commandId`** (HS §4).
- Không có `idx` / `remains` trên lệnh cược (khác Sicbo/Baccarat) ⇒ khoá chống trùng của server là `commandId` + **tổng** trên cửa (§4).

## 4. Lệnh client gửi

Mọi `data` mang `serviceId:"3966"`, `token`, `commandId`; câu trả lời phải mang lại `cId` / `commandId` (bảng "Khớp"). Hết hạn ⇒
Panic_Mode ⇒ `glt` (§5.6).

| `ev` | `data` (ngoài serviceId/token/commandId) | Server trả — khớp — hạn | Nguồn |
|---|---|---|---|
| `client-join-game-request` | `{env: 1, lang: "vi"}` | `client-join-game-result` (cũng nhận `jtr`/`nlr`/`jgs`); `join-game-denied` ⇒ thoát game — `commandId`/`cId` == lệnh — 10 s | BGS:580-638 [TỰ ĐỌC] |
| `client-join-table-with-id-request` | `{tableId, lang}` — bấm một hàng sảnh; cũng là lệnh đầu tiên khi localStorage có lời mời (`{tableId, bet, matchTime}`) | `jtr` — `data.cId` == lệnh (**phải là `cId`**) — 10 s | RI:108-120; BTD:859-863; BGS:1164-1250 [AGENT] |
| `cqpr` (chơi nhanh) | `{betAmount}` = 100 × A của `qp` (≤ 0 ⇒ 1) | `jtr` như trên | GS:1221-1234; DIR:459-468 [TỰ ĐỌC] |
| `pag` (chơi lại bàn cũ) | `{betAmount}` = 100 × A của `rh` | `jtr` như trên | GS:1206-1219; DIR:435-468 [TỰ ĐỌC] |
| `uwi` | `{}` — ở sảnh, ≥ 2 s một lần khi ví đổi | `qpr` riêng — `data.cId` chứa lệnh — 3 s rồi gửi lại mãi | GS:1236-1259 [TỰ ĐỌC]; `QuickJoinInfo3966.ts:93-104` [AGENT] |
| `join-private-table` | `{}` — **không** tham số bàn, không `lang` | `jtr` **riêng** — `cId`/`commandId` chứa lệnh — 3 s (tối đa 5 khung không khớp) | GS:1261-1272, 1302-1332 [TỰ ĐỌC] |
| `client-leave-table-request` | `{}` | `ltb` (về sảnh) hoặc `lg` (thoát game) — `cId` == lệnh — 10 s; `ep` `0008`/`0016` ⇒ Panic | BBS:144-195 [TỰ ĐỌC] |
| `glt` | `{}` | `mst` — `commandId`/`cId` === lệnh — 5 s rồi gửi lại | GS:1139-1198 [TỰ ĐỌC] |
| `client-betting-request` | `{betAmount: TỔNG tụ chính, channelId: tableId, tableId, gn}` — **không** `bettingDetails` | `state-updated` riêng, `cId` chứa lệnh — 3 s | GS:442-467 [TỰ ĐỌC] |
| `client-sidebetting-request` (tụ phụ) | `{bettingDetails: [{type: 1 Cái Đôi \| 2 Con Đôi, betAmount: TỔNG}], channelId, tableId, gn}` — chỉ khi `ac` có `sbt` | như trên | GS:468-501 [TỰ ĐỌC] |
| `client-sidebetting-request` (đánh biên) | `{bettingDetails: [{type: 2, betAmount: TỔNG, externalId: <eui người bị đánh>}], …}` — chỉ cửa mà `sc` đã cho phép | như trên | GS:502-538, 287-307 [TỰ ĐỌC] |
| `private-betting` | `{bettingDetails: [{betAmount: TỔNG, handId: 0 Giữa \| 1 Trái \| 2 Phải}], channelId, tableId, gn}` — tay Trái/Phải đi chung lô với tay Giữa khi Giữa đã xác nhận, không thì lô riêng | `pbt` | GS:335-415 [TỰ ĐỌC] |
| `private-sidebetting` | `{bettingDetails: [{betAmount, handId, gateId: 1 Cái Đôi (chỉ handId 0) \| 2 Con Đôi}]}` | `psb` | GS:361-414 [TỰ ĐỌC] |
| `confirm-bet` ("BẮT ĐẦU") | `{}` — chỉ khi `ac` có `cb` | `cb` | GS:710-712; DIR:75-83 [TỰ ĐỌC]; BET:321-325 [AGENT] |
| `private-next-game` ("VÁN MỚI") | `{}` — chỉ khi `ac` có `png` | `png` | GS:714-716 [TỰ ĐỌC]; GD:1040 [AGENT] |
| `client-draw-card-request` | `{gn, handId: null}` | `state-updated` riêng có `cId` | GS:689-700 [TỰ ĐỌC] |
| `private-draw-card` | `{gn, handId: tay đang tới lượt (cpl)}` | `pdc` | GS:689-700 [TỰ ĐỌC]; DIR:41-52 [AGENT] |
| `client-stop-draw-card-request` (dằn) | `{channelId: tableId, tableId}` — **cả ở bàn solo**, KHÔNG `gn`, KHÔNG `handId` | `state-updated` riêng có `cId` (**cả bàn solo** — không phải `psd`) | GS:702-708 [TỰ ĐỌC] |
| `client-setting-auto-draw-card-request` | `{enable: bool, maxScore: 16}` (client luôn gửi 16) | `ust` — chỉ khớp `cId`, không ô nào được đọc | GS:679-687 [TỰ ĐỌC]; POPS:88-97; DIR:59-67 [AGENT] |
| `get-chat-history` / `chat-message` | như HS §4 (`serviceId:"chat-service"`, `chatServiceId:"3966"`, `groupId: tableId`); `content` = `"<eui>:::<chữ>"`, emotion `Emotion_1..30` | `chat-history` / `chat-message` | BGS:1428-1454; CHAT:587-590 [AGENT] |
| `client-state-request` | ví (HS §4) | `state-pushed` | HS §4 |

🔴 **`betAmount` là TỔNG trên cửa, không phải phần thêm** — `getListGateChange` trả `getTotalAmountProcessing()` = đang xử lý − hỏng
(BGM:184-200; BG:91-97) [TỰ ĐỌC]; như Sicbo. Server thu phần chênh so với số đã xác nhận; tổng ≤ số đã xác nhận ⇒ không thu gì
(client không bao giờ huỷ cược — IMG1). Cược bị từ chối: client trả phỉnh phần trên số đã xác nhận (`consumeFail`, BG:58-62).

**Client tự kiểm trước khi gửi** (bàn chung GS:287-333, solo GS:253-285) [TỰ ĐỌC] — server vẫn phải tự kiểm hết:
1. đánh biên vào người chưa có trong `sc` bị bỏ khỏi lô; chỉ còn những cái đó ⇒ `DO_NOT_REBET_CROSS_BET`;
2. còn ≤ 0,5 s tới `nt` của pha cược ⇒ `fe0030`;
3. tổng lô > ví ⇒ `0026`;
4. 🔴 **dự trữ chung gấp đôi:** `ví − tụ chính đã xác nhận − (2 × tụ chính mới/đang xử lý + cược khác mới/đang xử lý) < 0` ⇒
   `DO_NOT_ENOUGH_MONEY_TO_LOSE_X2` ("Cần chừa lại đủ tiền để chung gấp đôi khi Cái xì bàng hoặc ngũ linh", CFG:306); ở bàn solo cả
   ba tay đều tính là "tụ chính";
5. vượt trần cửa ⇒ `0003` (BG:64-66).

## 5. Khung server gửi

Mọi khung riêng của người chơi đi qua **cùng một bộ xử lý**: chuẩn hoá về `data["3966"].data` → `data[tableId].data` → `data[tableId]` →
chính `data` (GS:829-839); **bỏ nếu `version` không lớn hơn bản đang giữ** (GS:946, 964, 1000, 1044, 1059, 1082, 1107); `cs` tách
`"pha:st:nt"` (GS:816-823); `svt` của phong bì chép vào trạng thái [TỰ ĐỌC]. ⇒ mỗi socket một chuỗi `version` tăng ngặt.

### 5.1 Vào game → sảnh: `client-join-game-result` (BGS:538-569; DIR:157-183; GS:201-226) [TỰ ĐỌC]
- `data.userInfo.tableId` có ⇒ vào thẳng bàn (người chơi ở `data[userId]`/`data.player`, bàn ở `data[userInfo.tableId]`/`data.table`/
  `data[player.tbId]`); không có ⇒ **vào sảnh** với `roomState = data["3966"] || data.table`.
- `extendData = data.extendData || data.userInfo`; **`extendData.mdu.av` đọc không kiểm** (BTD:783) [AGENT] ⇒ thiếu `mdu` thì sảnh không
  hiện. `mdu.eui` = id của chính mình ở bàn (PUB:543) [TỰ ĐỌC]; `mdu.av` chọn avatar (LB:88-96) [AGENT].
- Phòng (`data["3966"]`): `tl` (danh sách bàn, §6.8), `rh` (chơi lại), `qp` (chơi nhanh), `pt` (khung bàn solo), `adc` (chống non).
- 🔴 `rh`/`qp`/`pt`/`adc` được đọc **hai lần**: từ `data["3966"]` (DIR:157-180) rồi từ **gốc** `data` (GS:201-226) — lần sau thắng ⇒
  phải ghi cả ở gốc, thiếu ở gốc là ẩn ô đó. `rh` có ⇒ ẩn chơi nhanh, ngược lại ẩn chơi lại (GS:205-217).
- Tên + ví ở đầu sảnh lấy từ ví nền tảng, không từ khung này (LB:88-91) [AGENT].

### 5.2 Sảnh: `lu`, `state-updated` kênh "presence", `qpr`
- `lu` trên kênh `presence` (namespace `/p-3966-lobby`): phòng ở **`data["3966"].data`** (BBS:78-83) [TỰ ĐỌC]; chỉ `tl` được đọc lại
  (BTD:206-207, 793-797) [AGENT]. `state-updated` presence ở sảnh cùng dạng, **thiếu `data["3966"]` là ném lỗi** (BGS:667-672) [TỰ ĐỌC].
- 🔴 Hai dạng phòng: `client-join-game-result`, `ltb`, `mst` để phòng ở `data["3966"]` **trực tiếp**; `lu`, `state-updated` ở
  `data["3966"].data`.
- `qpr` riêng: chỉ đọc `cId`, `qp` (GS:1251; DIR:447-457) [TỰ ĐỌC]; mọi `qpr` riêng đều cập nhật nút, kể cả không khớp `cId`.

### 5.3 Vào bàn: `jtr` (GS:625-647, 1334-1374) [TỰ ĐỌC]
- `{groupId: <tableId>, <userId>: <người>, <tableId>: <bàn>, cId, commandId}` — bàn ở **`data[data.groupId]`** (hàm của 3966 không có
  dự phòng `data.table`); thiếu người hoặc bàn ⇒ Panic.
- Bàn: `pt` (**số** 0 chung / 1 solo — so `switch` nghiêm, chuỗi `"1"` không dựng được cửa nào, GS:748-811), `tbi`, `mxa`, `cs`,
  `tableId`/`tId`, `cps`, `rob`, `gr`, `exc`. Người: `pi` (bắt buộc), `cs` ∈ {0, 4–11}, `gn`, `ac`, `pt`, `adc`, `ps` + mọi ô của pha
  (§5.4/§5.5). `pt` của người chọn giao diện chung/solo (GW:52-61) [TỰ ĐỌC]; vắng ⇒ chung.
- Trần cửa dựng **một lần mỗi lần vào** từ `tbi`/`mxa` (GS:742-811, 634) [TỰ ĐỌC] — §12.
- `jtr` không mời mà tới khi đang ở sảnh vẫn được nhận như vào bàn (đăng ký một lần, không kiểm `cId`, GS:625-647).

### 5.4 `state-updated` riêng — bàn chung: **góc nhìn của một ghế** (PUB:1781-1829) [TỰ ĐỌC]
Mỗi khung là **toàn bộ** trạng thái người nhận thấy: `v`, `gn`, `cs`, `pi` (mình), `ps` (người khác **và nhà cái `-1`**), `ac`, các ô cược
(§6.4), ô kết quả (§6.5), `le` (việc vừa xảy ra, §6.7), `pp`, `ic`, `nAMM`, `rob`/`exc`, `adc`, và `cId`/`commandId` khi trả một lệnh.
Client so khung mới với khung trước để tự sinh hoạt cảnh: `numOfCards` tăng ⇒ rút, `isStand` 0→1 ⇒ dằn, `isShowCards` 0→1 ⇒ lật,
`score` đổi ⇒ điểm (PUB:1357-1381) [TỰ ĐỌC]. Theo pha:

| `cs` | Client dựng thêm | Nguồn |
|---|---|---|
| mọi pha | đổi pha (luôn đầu tiên), cập nhật người, `adc`, `le.wnb` ⇒ cảnh báo phải cược, `nAMM` ⇒ cảnh báo ít tiền, cược (§6.4), `ac`, `pp` | PUB:1794-1821 |
| 0, 5 | danh sách chờ (`pi`/`ps` + `ic`) | PUB:820-823, 1831-1867 |
| 6 | **chia bài một lần** từ khung `cs`=6 đầu tiên có cả `pi` lẫn `ps`: mọi tay `numOfCards > 0` (cả nhà cái), `isShowCards` ép 0 | PUB:1310-1336 |
| 7 | lật bài mình **một lần** (`pi`); sự kiện lá của `pi` rồi `ps` (nhà cái xếp cuối); kết quả **người khác**; chip nhà cái thu/trả (`le.dl`/`le.pdl`/`le.potr`); thông báo tự rút (`le.bad`) | PUB:1338-1355, 1383-1403, 1588-1622, 1647-1779 |
| 8 | sự kiện lá; kết quả cả mình; chip | PUB:1821 |
| 9 | `le.iPAPs` ⇒ "XÉT HẾT"; sự kiện lá; kết quả | PUB:1822-1826 |
| 10 | kết quả; **kết thúc ván dựng một lần** (`ws`, `dl`, `pbrs`, `tbrs`, `or`, `otr`) | PUB:1405-1586, 1827 |
| ≠ 6 | kết quả cửa phụ / đánh biên (`pbrs`, `or`, `tbrs`, `otr`) | PUB:960-1025, 1821 |

Lệnh đổi ván: `gn` mới (hoặc `cs` lùi) ⇒ client xoá mọi cờ "đã làm" của ván (PUB:786-796, 653) [TỰ ĐỌC] ⇒ **mỗi ván một `gn` mới**.

### 5.5 Bàn solo: `state-updated`, `pbt`, `psb`, `cb`, `pdc`, `png`, `ptu`, `pdd`, `dph`, `dpa`, `psd`, `ust` (PRV:136-225) [TỰ ĐỌC]
- Chín sự kiện riêng của bàn solo **không có bộ đọc riêng**: một vòng đăng ký xử lý mỗi cái như một khung trạng thái người chơi đầy đủ,
  chỉ giữ tên sự kiện ở `playerState.event` (GS:1075-1114) [TỰ ĐỌC]; tên chỉ được so với `"png"` (GD:1040) và `"pbt"` (BET:324) [AGENT].
  Không tìm thấy ô riêng nào của `ptu`/`pdd`/`dph`/`dpa` [AGENT, grep].
- Ô riêng: `cr` (các tay), `dcr` (tay nhà cái), `pmb`/`psb` (cược), `ppb` (kết quả cửa phụ), `wpi` (thắng), `cpl` (tay đang tới lượt),
  `ph` (tay đã bị xét), `pac` (cửa được cược), `bcs` (đồng hồ cược) — §6.6.
- Theo pha: cược ⇒ `bcs` đếm ngược (`st:nt`; `nt − st ≤ 0` ⇒ đồng hồ đầy, đợi "Bắt đầu"); `cs`=6 ⇒ chia một lần từ khung đầu có cả `cr`
  lẫn `dcr`; `cs`=7 ⇒ lật tay có `isShowCards` 0→1, sự kiện các tay, chip, tự rút (`le.bad` + `cpl`), `cpl`; `cs`=8 ⇒ sự kiện **nhà cái**
  (`dcr`) rồi các tay, kết quả, chip; `cs`=9 ⇒ `le.iPAPs`, tay, nhà cái, kết quả; `cs`=10 ⇒ kết thúc một lần (`cr`, `ppb`, `wpi`).
  Sự kiện nhà cái **không** sinh ở pha 7 (PRV:217, 221).

### 5.6 `mst` (trả `glt`), `ltb`, `lg` [TỰ ĐỌC]
- `mst`: người ở `data[userId]`/`data.player`; có `tbId`/`tId` ⇒ bàn ở `data[tbId]` (không dự phòng `data.table`), vào lại bàn; không ⇒
  phòng ở `data["3966"]` (trực tiếp), về sảnh (GS:1139-1198). `le` của người và bàn bị xoá khi nối lại (GS:1176, 1179).
- `ltb` (`cId` == lệnh rời): `data["3966"]` có ⇒ về sảnh với phòng đó, không có ⇒ gửi lại `client-join-game-request` (BBS:184-195;
  GS:228-246). `ltb` không mời mà tới khi đang ở bàn cũng được xử lý (BBS:131-133).
- `lg` ⇒ thoát game (BTD:376-387) [AGENT].
- **Luật rời bàn:** client rời ngay khi chưa có trạng thái hoặc `ac` có `"ltb"`; không thì **đăng ký rời** ("Bạn sẽ rời phòng khi kết
  thúc ván") và gửi lệnh rời khi một lần vào pha sau thấy `"ltb"` trong `ac` (GS:173-199; CFG:396). Đăng ký rời và đăng ký sang bàn solo
  huỷ lẫn nhau (GS:187-191; DIR:530-544).

### 5.7 `ep` — mã lỗi (DIR:185-256 [AGENT]; GS:974-984, 1008-1019, 1199-1203; BBS:100-104 [TỰ ĐỌC])
Mảng, phần tử **cuối** `{code, commandId|cId, metaData?}`; mọi lỗi trước tiên ẩn lớp chờ.

| Mã | Client làm | Ghi chú |
|---|---|---|
| `0031`, `W2001`, `W2004`, `W2008`, `W2408`, `W2500`, `W29999` | **cược hỏng**: tra lệnh theo `commandId` (pha cược nhận cả `cId`; pha khoá **chỉ `commandId`**) ⇒ trả phỉnh phần trên số đã xác nhận | dùng cho mọi lời từ chối cược của server |
| `0026`, `0001` | "Số dư trong ví không đủ" | |
| `0035`, `0032` | hộp "Không đủ tiền để chơi" | `ERROR_NOT_ENOUGH_MONEY` (CFG:56) |
| `fe0030`, `fe0026` | "đã hết giờ cược" | `ERROR_STOP_BETTING` (CFG:55) |
| `0039` | "Hệ thống đã tự động rút bài khi non." | `ERROR_AUTO_DRAW_CARD` (CFG:57, 307) — rút khi hệ thống đang tự rút |
| `DO_NOT_ENOUGH_MONEY_TO_LOSE_X2` | "Cần chừa lại đủ tiền để chung gấp đôi…" | server dùng được cho cùng lý do |
| `DO_NOT_REBET_CROSS_BET` | "Không thể cược lại do người chơi chưa cược tụ chính" | |
| `0027` | bị mời ra (bàn solo: "…do không đặt cược."; bàn chung: "…không có thao tác…"); OK không làm gì, về sảnh nhờ `ltb` sau đó | KICK_OUT; ở `join-private-table` client hủy kênh rồi **chờ `ltb`** (GS:1361-1367) |
| `0012` | chỉ bật cờ `LAST_GAME_INFO_LOCKED` (không hiện gì) | chữ "Bàn chơi đang tạm khoá…" (CFG:92) không ai đọc |
| `0099` | bảo trì | |
| `0033`, `0100`, `0028`, `0034` | thoát / bị khoá / nối lại (`0034` lúc `glt` ⇒ nạp lại scene) | |
| `0008`, `0016` | (khi rời bàn) Panic | |
| `2021` | hiện `metaData.msg` | |

### 5.8 Chat, ví, token
`chat-message` (kênh bàn) `{senderName, content: "<eui>:::<chữ>"}`, `chat-history` `{listMessageChat: [...]}` (PUB:869-891, 1869-1878)
[TỰ ĐỌC]; chat **chỉ ở bàn chung** (GD:957-960) [AGENT]. `wallet-updated`, `state-pushed`, `update-token`: như HS §5.7 (đường cắm cc30
có sẵn). Nhãn ví trên bàn lấy từ **ví nền tảng** trừ cược đang chờ (GS:670-677) [TỰ ĐỌC], đóng băng khi vào pha 10, mở lại khi hiện tiền
thắng của mình hoặc khi rời pha 10 (FIN:33, 38-40, 268) [AGENT].

## 6. Ngữ pháp ô

**Đơn vị tiền:** trong khung bàn mọi số tiền là **xu nguyên** — `pi[7]` so thẳng với số cược của cửa (GS:546-550), `ps[4]` hiện thẳng
(`PlayerItem3966.ts:92-97`), `ws` không nhân (PUB:1558-1571) [TỰ ĐỌC]; hai bộ đọc ×100 của lớp gốc (`_parseBettingBoxesAmount`,
`_parseWinnerResult`, PUB:238-289) **không ai gọi** [TỰ ĐỌC, grep]. Ngoại lệ ở sảnh: `qp`/`rh` ×100, `pt` ×1.000, `tl` không nhân (§6.8).

### 6.1 `cs`, `gn`, `v`
`cs` = `"<pha>:<st>:<nt>"`, st/nt epoch ms của đồng hồ server (GS:750-755, 816-822) [TỰ ĐỌC]; pha ∈ {0, 4, 5, 6, 7, 8, 9, 10, 11} (GSC).
`gn` chuỗi (như HS: `"#<số>"`). `v` = phiên bản tăng ngặt mỗi socket.

### 6.2 Chuỗi người chơi `pi` / mỗi mục của `ps` (nối `,`) — 16 ô nối `:` (PUB:216-236, 1278-1304) [TỰ ĐỌC]

| # | Ô | Dạng | Ghi chú |
|---|---|---|---|
| 0 | `externalId` | id | nhà cái = **`-1`** (CFG:355); id lạ ⇒ ghế 6 |
| 1–2 | tên, avatar | chuỗi | |
| 3 | (bỏ) `seatIndex_deprecate` | | client tự xếp ghế: mình ghế 1, người khác ghế trống 2..5 (PUB:165-186) |
| 4 | `displayMoney` | xu | không cập nhật ghế 1 (mình) từ đây (`PlayerItem3966.ts:97`) |
| 5 | `isReady` | 0/1 | 0 ⇒ huy hiệu "đang chờ" ngoài pha 0/4/11 [AGENT PM:244-253] |
| 6 | `isHost` | | không dùng |
| 7 | `betAmount` | xu | **tụ chính** đã xác nhận; 🔴 nhà cái phải để trống/0 (PUB:1107-1121 ném lỗi) |
| 8 | `isStand` | 0/1 | đã dằn |
| 9 | `numOfCards` | 0..5 | |
| 10 | `cardList` | mã lá nối **`;`** | rỗng ⇒ `new Array(numOfCards)` = úp; 🔴 hoặc rỗng hoặc đủ `numOfCards` mã |
| 11 | `isShowCards` | 0/1 | đã lật cho mọi người |
| 12 | `score` | chuỗi | `"0"` không hiện; có thể `"<mềm>/<cứng>"` — lúc xét client giữ phần sau `/` (CSC:56-63, 69) |
| 13 | `cardStrength` | `BLACKJACK` (xì dách) · `DOUBLE_ACES` (xì bàng) · `FIVE_CARD` (ngũ linh) · `BUSTED` (quắc) · `OVER_POINT` (quắc nặng) · `LOWER_POINT` (non) · `POINT` (điểm) · `STAND` (dằn) | CFG:217-226 |
| 14 | `winLose` | `"2"` thắng x2 · `"1"` thắng · `"0"` hoà · `"-1"` thua · `"-2"` thua x2 | CFG:227-240 |
| 15 | `wonAmount` | xu | lúc kết thúc: ≥ 0 ⇒ không thua; 🔴 thua chưa thu ở pha 10 phải **âm** (PUB:1431) |

### 6.3 Ô bàn (PUB:541-606; GS:742-811) [TỰ ĐỌC]
- `tbi` = `"tableId:tableNum:capacity:betAmount:minAmount:maxBetAmount"`; 🔴 trần cửa `1` (tụ chính) = **`tbi[4]`** (GS:764-765, 787-791)
  dù bộ dựng gọi ô đó là `minAmount`.
- `mxa` = `"<id>:<trần>,…"`: bàn chung id 1 ⇒ cửa "2" (Cái Đôi), id 2 ⇒ cửa "3" (Con Đôi), mọi cửa đánh biên "4".."7" = trần lớn nhất
  (GS:768-779); bàn solo id 1 ⇒ cửa "4" (Cái Đôi), id 2 ⇒ "5".."7" (Con Đôi từng tay), lấy trần chạy tăng (GS:793-805). 🔴 thiếu id 1 hoặc
  2 ⇒ client ném "Cannot found BettingGate" khi cược cửa đó (BGM:53-67).
- `rob` (phỉnh), `exc` (phỉnh thêm), `gr` (`"<id>|<tỷ lệ>,…"`; vắng ⇒ client tự lấy `1:1`, PUB:382-399), `cps` (tổng người — hiện số).

### 6.4 Ô cược — bàn chung (PUB:1084-1253) [TỰ ĐỌC]

**Tên trên dây:** client nhận tên dài, và đổi một số tên ngắn sang tên dài trước khi đọc (BBS:364-384) [TỰ ĐỌC]: `tb`→`tbds`, `tr`→`tbrs`,
`sc`→`psc`, `br`→`bcrs`, `nm`→`nAMM`, `ti`→`tbi`, `le.lb`→`le.lbds` (và vài tên hũ/Sicbo không dùng ở đây). Server ghi **tên dài** — đúng tên
bộ dựng đọc (ghi cả hai thì tên ngắn đè).

| Ô | Dạng | Nghĩa |
|---|---|---|
| `pi[7]` / `ps[*][7]` | xu | tụ chính của mình / của người khác (đã xác nhận) |
| `pbds` | `"<cửa phụ>\|<tiền>;…"`, cửa phụ 1 Cái Đôi · 2 Con Đôi | tụ phụ của mình (đã xác nhận) |
| `tbds` | `"<eui>:<cửa>\|<tiền>;…,…"` | tụ phụ người khác |
| `psc` | `"<eui>:<cửa>\|<tiền>\|<trạng thái>,…"` | **ai được đánh biên** (người đã có tụ chính); mỗi mục phải có `:` (PUB:941-958) |
| `ob` | như `sc` | đánh biên **của mình** (người bị đánh, cửa, tiền) |
| `otb` | như `sc` | đánh biên của người khác |
| `le.lbds` (dây `le.lb`) | `{<eui>: "<cửa>:<tiền>,…"}` | cược phụ **mới** của người khác (bay phỉnh) |
| `le.lob` | `{<eui người đánh>: "<eui bị đánh>\|<?>:<tiền>,…"}` | đánh biên **mới** của người khác |

Client gửi tiếp các cược còn đợi khi khung mới có `"sbt"` trong `ac` (GS:581). Khi rời pha cược, phỉnh chưa được xác nhận bay về
(`rollbackChipConfirms`, GD:915-930 [AGENT]) ⇒ 🔴 mọi xác nhận phải tới **trước** `cs`=5.

### 6.5 Ô kết quả — bàn chung (PUB:960-1070, 1405-1586, 1647-1779) [TỰ ĐỌC]

| Ô | Dạng | Nghĩa |
|---|---|---|
| `pbrs` | `"<cửa phụ>\|<w\|l>\|<tiền>;…"` | kết quả tụ phụ của mình; `w` ở cửa 2 ⇒ "Con Đôi thắng" |
| `tbrs` | `"<eui>:<cửa>\|<w\|l>\|<tiền>;…,…"` | tụ phụ người khác |
| `or` | `"<eui bị đánh>:<cửa>\|<tiền>\|<w\|l>,…"` | đánh biên của mình |
| `otr` | `"<eui>:<eui bị đánh>\|<cửa>;<w\|l>;<tiền>_…,…"` | đánh biên của người khác |
| `ws` | `"<eui>:<tiền>,…"` | toast thắng lúc kết thúc (tiền − hoà ≤ 0 ⇒ hiện hoà) |
| `le.dl` (+ `le.pdl`) | eui nối `,` | **"nhà cái thu/trả ngay"** cho những người này: tụ chính (khi đã lật + có `winLose` ≠ "0") và mọi cửa phụ/đánh biên đã có kết quả; hoà để tới kết thúc |
| `le.potr` | `"<w\|l>:<?>:<tiền>"` | đánh biên của người khác **vào mình** (cửa hiển thị 20) |
| `dl` (pha 10) | eui nối `,` | client đọc rồi **không dùng** (PUB:1416-1421) |

Tiền cửa phụ thắng hiện `tiền + tiền/15` (FIN:149) [AGENT] ⇒ `tiền` ở `pbrs`/`tbrs`/`or`/`otr` = **tiền thắng ròng** (15 × cược).

### 6.6 Ô bàn solo (PRV) [TỰ ĐỌC]

| Ô | Dạng | Nguồn |
|---|---|---|
| `cr` | `"<handId>\|<tay>;…"`, tay = `"betAmount:isStand:numOfCards:<mã lá nối ,>:isShowCards:score:cardStrength:winLose:wonAmount"` (lá nối **`,`** — khác bàn chung) | PRV:436-470 |
| `dcr` | tay nhà cái — **không** có ô `betAmount` | PRV:249-264, 436-450 |
| `pmb` | `"<handId>:<tiền>,…"` tụ chính từng tay | PRV:493-512 |
| `psb` | `"<handId>\|<cửa>:<tiền>,…;…"` (cửa 1 Cái Đôi, 2 Con Đôi) | PRV:513-533 |
| `ppb` | `"<handId>\|<cửa>:<w\|l>:<tiền>,…;…"` | PRV:710-739, 839-863 |
| `wpi` | `"<eui>:<tiền>,…"` (thắng của mình lúc kết thúc) | PRV:865-882 |
| `cpl` | `"<handId>:<st>:<nt>"` — tay đang tới lượt + đồng hồ của tay; chỉ phát lại khi `handId` đổi | PRV:472-491 |
| `ph` | handId các tay **đã bị xét** (`ph.indexOf(handId)`) | PRV:405-420, 912-914 |
| `pac` | `"<handId>\|<cửa>,<cửa>;…"` — tay/cửa được cược | PRV:983-1000 |
| `bcs` | `"<st>:<nt>"` đồng hồ pha cược (ghi đè giờ khoá cục bộ) | PRV:1002-1022 |
| `ac` | thêm `cb` (Bắt đầu), `png` (Ván mới), `jpt` | GD:1037-1041 [AGENT]; DIR:504 |

### 6.7 Ô khác [TỰ ĐỌC]
- `ac` — lệnh được phép: mảng, chuỗi, hoặc `{cmds: [...]}` (GS:734-740). Giá trị: `bt` (tụ chính), `sbt` (tụ phụ), `dc` (rút), `sdc`/`sc`
  (dằn), `ltb` (rời), `jpt` (sang bàn solo), `cb`, `png` (CFG:394-403; PUB:415-448). Là **chuỗi** thì `includes` so chuỗi con (`"dc"` khớp
  trong `"sdc"`) ⇒ gửi **mảng**. 🔴 Nút rút/dằn chỉ làm mới ở vài thời điểm (lật xong, rút xong 0,5 s, dằn, lật) — khung chỉ đổi `ac` không
  hiện lại nút (PD:32, 55-57 [AGENT]) ⇒ `ac` mới đi **cùng khung** với sự kiện lá/dằn của chính người đó.
- `adc` = `"<1|0>:<điểm>"` (bật/tắt chống non, điểm), `"S"` (tắt, điểm S), `""` (tắt, 16) (PUB:1624-1645).
- `le` (việc vừa xảy ra, bị xoá khi nối lại): `bad` (đang tự rút), `ai` = 1 (mọi lá rút trong khung là tự rút), `wnb` (cảnh báo phải cược),
  `iPAPs` ("xét hết"), `dl`/`pdl`/`potr` (§6.5), `lbds`/`lob` (§6.4), `lps`/`jps` (người rời / vào: `lps` eui nối `,`, `jps` chuỗi người)
  (PUB:893-939).
- `pp` = `"<eui>:<playing>,…"` (PUB:1260-1276) — script `_showPlayerPlayings` không ai nghe [AGENT].
- `ic` = `"<eui>:1,…"` ⇒ `isReady` (PUB:1852-1857). `nAMM` (dây `nm`) ⇒ cảnh báo ít tiền một lần.

### 6.8 Ô sảnh (DIR:114-135, 435-489) [TỰ ĐỌC]
- `tl` = `"<tableId>:<betAmount>:<maxAmount>:<currentSeat>:<capacity>,…"` — hiện theo thứ tự server; cột "Mức cược" = `betAmount`, cột
  "Tiền vào bàn" = `maxAmount`, cột "Số người" = `currentSeat/capacity`; nền hàng theo `maxAmount` ∈ {2.000, 200.000, 2.000.000} (RI:22-24,
  54-92); nhãn ẩn "tối đa" = `100 × maxAmount`. Mọi hàng bị gắn `isPrivate: true` — chỉ đổi kiểu thanh số người (`BTRoomItem.ts:96-108`).
- `qp` / `rh` = `"A:B"` ⇒ `{betAmount: 100·A, joinAmount: 100·B}`; nút hiện `betAmount`; `null`/vắng ⇒ ẩn.
- `pt` (phòng) = `"A:B"` ⇒ `{betAmount: 1.000·A, maxAmount: 1.000·B}`, khung bàn solo hiện `"K(bet)-K(max)"`; **vắng ⇒ ẩn nút vào bàn
  solo** (LB:106-116) [AGENT]. 🔴 `pt` của **bàn** (§5.3) là số 0/1 — cùng tên, nghĩa khác.

## 7. Vòng đời ván

**Trạng thái** (GSC; GS:74-122) [TỰ ĐỌC]: `0` Start → `4` Betting → `5` End_Betting → `6` Deal → `7` Player_Draw → `8` Host_Play →
`9` Show_Result → `10` Finish → `11` End_Game → `0`. Được đi: 0→4; 4→5|0; 5→6|0; 6→7; 7→8; 8→9|0; 9→10|0; 10→11|0; 11→0.
🔴 Không bỏ pha (ván nhà cái Xì Bàng ngay lúc chia vẫn phải qua 7 và 8).

**Hạn chờ:** vào mỗi pha client chờ pha kế trong **`nt − svt + 1.000` ms**, đặt **một lần** lúc vào pha; quá ⇒ Panic ⇒ `glt` (GS:908-935)
[TỰ ĐỌC] ⇒ `nt` của một pha **không kéo dài được** — server phải biết độ dài pha lúc vào pha.

**Hoạt cảnh bị bỏ nếu đổi pha sớm:** đổi pha chỉ chạy phần `onFinish` của các hoạt cảnh còn xếp hàng; phần `onStart` (lật bài, bay phỉnh,
huy hiệu) chưa chạy thì mất luôn và không làm lại (SM:65-69; STATE:82-91 [AGENT]). ⇒ mỗi pha phải đủ dài:

| Pha | Tối thiểu (client) | Nguồn [AGENT] |
|---|---|---|
| 0 | ~2 s (chữ "ván mới") | GD:1019-1027 |
| 4 | không ràng buộc; client tự ngưng 0,5 s trước `nt` | GS:263, 311 [TỰ ĐỌC] |
| 5 | không | EB:24-32 |
| 6 | chung `0,2 × (2N − 1) + 0,7` s (N = số tay kể cả nhà cái; 6 tay ⇒ 2,9 s); solo `0,15 × (2N − 1) + 0,6` s | CFG:255-270; CM:494-527 |
| 7 | lật bài mình (tới **12,2 s** nếu bật nặn) + thời gian nghĩ + mỗi lá rút 2 s (3 s khi nặn) + 0,5 s; một lần "thu/trả ngay" ≥ 3,7 s (+11 s khi nặn) | PCS:159-209; PD:94-122; CM:968-1034 |
| 8 | 2 s mở màn + 0,75 s lật nhà cái + 2 s mỗi lá nhà cái rút (một lá mỗi khung) + mỗi lần xét 3,3 s + thu/trả ~2,2–2,7 s, tuần tự | HP:77-159, 176-234; CFG:327-340 |
| 9 | ~2 s ("xét hết") + ~1,1 s mỗi lần lật | SR:38-54; PCS:253-274 |
| 10 | chung ~3,65–4,5 s; solo ~2–2,2 s; + bước x2 | FIN:63-249 |
| 11 | không (xoá bàn) | END:24-34 |

**Đồng hồ trên màn hình** (GD:782-822 [AGENT]): bàn chung — pha 4, 7, 8 đếm theo `cs`; bàn solo — pha cược theo `bcs`, lượt rút theo
`cpl` từng tay, pha 8 theo `cs`. **Bàn chung không có lượt từng người**: không ô nào chỉ "đến lượt ai", không đồng hồ từng người; nút
rút/dằn chỉ theo `ac` (PUB:438-448) [TỰ ĐỌC; vắng ô lượt: AGENT] ⇒ **mọi người rút cùng lúc** trong pha 7.

**Xét bài** (HP:91-143) [TỰ ĐỌC]: bàn chung — tay người khác có `isShowCards` 0→1 trong pha 8 ⇒ "xét" có đèn rọi 0,75 s, lật 1,25 s,
điểm 1 s, huy hiệu kết quả **từ chính khung đó** 0,15 s (tổng 3,3 s); bàn solo — tay có `isShowCards` = 1 **và** nằm trong `ph`. "XÉT HẾT" =
`le.iPAPs` ở pha 9 (PUB:1822-1824). Nhà cái lật = `isShowCards` 0→1 của `-1` (0,75 s); nhà cái rút = `numOfCards` tăng — **chỉ lá cuối
được vẽ** ⇒ một lá mỗi khung (HP:176-234 [AGENT]). Tối đa 5 lá mỗi tay (CM:197, 660).

## 8. 🔴 Lá úp — client đọc gì, server không được gửi gì

Mọi mã lá nhận được đều nằm trong bộ nhớ client (PUB:726, 1326, 1347, 1379, 1601; PRV:264, 277, 319, 348, 431) [AGENT] — **gửi là lộ**,
dù có vẽ hay không.

| Bài | Client cần mã lúc nào | Vẽ mặt khi nào | Server KHÔNG được |
|---|---|---|---|
| Hai lá đầu **của mình** (bàn chung) | đủ mã trong khung `cs`=7 **đầu tiên** (lật/nặn một lần); mã gửi ở `cs`=6 nằm trong bộ nhớ nhưng không vẽ | lật/nặn ở pha 7 (PUB:1338-1355) | gửi thiếu (mã rỗng ở khung 7 đầu tiên ⇒ không lật, lần rút sau ném lỗi — CM:576-581) |
| Tay của mình (bàn solo) | mã có từ lúc chia | tay lật khi `isShowCards` 0→1 ở pha 7; xong một lần rút thì cả tay lật | gộp `isShowCards` 0→1 với `numOfCards` đổi trong một khung (mất sự kiện rút, PRV:345-349) |
| Bài **người khác** (bàn chung) | **không cần** trước lúc lật: chia và rút chạy với `cardList` rỗng (CM:472-480, 678) | `isShowCards` 0→1 (xét / lật ngay khi Xì Bàng–Xì Dách); **lá rút có mã thì lật ngay lúc rút** (CM:676-688) [TỰ ĐỌC] | gửi mã (kể cả của lá vừa rút), `cardStrength` = `POINT` kèm `score` (lộ điểm lúc dằn — PCS:301-306) [TỰ ĐỌC], `winLose` trước lúc lật (huy hiệu hiện ngay — PCS:312-338) [TỰ ĐỌC] |
| **Nhà cái** | không cần lá thứ hai trước pha 8 — chỉ `numOfCards` = 2 lúc chia | `isShowCards` 0→1 (pha 8, hoặc sớm khi nhà cái Xì Bàng/Xì Dách); lá rút có mã thì ngửa | gửi mã trước khi lật |

- **Khung lật = một khung** có `isShowCards` 1 + **đủ** mã + `score` + `cardStrength` + `winLose`; `winLose` gửi sau trong pha 8 không bao giờ
  hiện (HP:235-237; PUB:1593-1597) [AGENT].
- Kết quả cửa phụ / đánh biên là **một phần thông tin về lá**: Cái Đôi thắng ⇒ hai lá đầu nhà cái cùng hạng; Con Đôi của người khác thắng
  ⇒ hai lá đầu của họ cùng hạng. Client nhận và xếp hàng các ô này ở pha 7–10 (PUB:960-1025) ⇒ thời điểm gửi là quyết định của server
  (`THIET-KE` §8).
- `ps[4]` (tiền của người khác) đổi giữa ván cũng lộ kết quả ⇒ thiết kế không đổi số dư giữa ván (`THIET-KE` §6).

## 9. Nặn bài, chống non (phía client)

- **Nặn bài** hoàn toàn ở client (SQ:63-197; CM:1044-1056 [AGENT]): không gửi gì, không chờ gì. Chọn lúc chia (`updateCurSqueeze`, GD:782;
  DS:85-90 [TỰ ĐỌC]); chỉ hai lá đầu của mình, chỉ khi không phải Xì Bàng/Xì Dách; chỉ bàn chung (nút chỉ khởi tạo ở bàn chung) [AGENT].
  Không chạm tay: ~**12,2 s** mới mở xong và hiện nút rút/dằn (CM:968-1034) [AGENT] ⇒ pha 7 phải chừa thời gian đó. Ảnh luật: "Khi hết thời
  gian nặn bài, nếu người chơi vẫn chưa nặn bài thì hệ thống sẽ tự động mở bài" [ẢNH IMG4].
- **Chống non** (`adc`): người chơi bật trong Cài đặt (chỉ hiện ở bàn chung — POPS:106-116 [AGENT]); ảnh luật: "khi gần hết thời gian rút và
  bài của người chơi dưới 16 điểm, hệ thống sẽ tự động rút bài cho đến khi bằng hoặc lớn hơn 16 điểm. Lưu ý: Khi hệ thống đã bắt đầu tự
  rút, người chơi sẽ không được rút bài nữa" [ẢNH IMG4] (⇒ `ep 0039`). Bàn solo: "tính năng sẽ **luôn được kích hoạt**" [ẢNH IMGS]. Gợi ý bật
  chống non hiện ở pha cược bàn chung, một lần mỗi 24 h (SETB:88-104 [AGENT]).

## 10. REST (gốc `API_URL` = `/cc30/`, không chèn `/`, `Authorization` = token thô) — [AGENT] trừ khi ghi khác

| Lệnh | Tham số | Client đọc | Nguồn |
|---|---|---|---|
| `GET history/getUserHistory` | `gameId=ktrng_3966`, `size=1`, `curPage`, `type=1`; có token | `data.{curPage, totalPage, resultList[]}`; mục: `tableType` (1 chung / 2 solo), `timeMilli`, `gameNum`; chung: `result[0] = {dealer, player, status, betInfos[{gateType 0\|1\|2, betAmount, winAmount}], crossBetInfos[{displayName, betAmount, winAmount}], crossPlayers[{cards}]}`; solo: `hands[{handId 0\|1\|2, cards, score, strength, status, betAmount, winAmount, sideBetInfos[]}]` + `dealer`; `cards` = mã lá; `status` so `"WIN"`/`"LOSE"`; thiếu người/nhà cái ⇒ "Không Cược Tụ Chính." | PH:122-265; HI:93-165 |
| `GET action/3966/getTopWinnersInfo` | `size=100` (mở) / `size=10` (làm mới mỗi pha 0), `c`; có token | `data.winners[{rank, displayName, winAmount, avt}]` — 0–2 bục, 3–9 danh sách; `winAmount` qua `Number` | PTW:81-126; `BTPopupTopWinner.ts:80-100` |
| `getLastResult`, thống kê, `getTablePlayers`, `action/invite`, hũ | — | **không gọi** (không nút nào gắn; mời bạn chỉ phát sự kiện tích hợp cục bộ) | LB; DIR:322-338; CFG:178-180 |

Đọc lại khi cài (bước H3, 2026-11-06) [TỰ ĐỌC]:
- `gateType` 1 = Cái Đôi, 2 = Con Đôi ở cả hai bảng: `PopupHistory3966.prefab` đặt nhãn khác thứ tự (bàn chung TXTSideBet1 = CÁI ĐÔI; solo
  TXTSideBet1 = CON ĐÔI) nhưng mảng `txtBet` của `HistoryItem3966` (Common-HistoryItem / Common-HistoryItem-Main) trỏ hàng CÁI ĐÔI ở chỉ số 1,
  CON ĐÔI ở chỉ số 2 (so toạ độ y của nhãn và ô số).
- `status` lấy từ `CARD_RESULT` (CFG:227-233: `WINx2`, `WIN`, `TIE`, `LOSE`, `LOSEx2`) — chỗ duy nhất đọc nó là HI:117 (tô khung bên thắng khi
  `WIN`/`LOSE`); `cards` là MẢNG mã lá (CardContainerItem3966.ts:62-79 `CARDS_CODE.indexOf(t[e])`); `score` hiện khi không có ảnh sức bài
  (`updateScore`, :102-104); `winAmount` in kèm dấu, đỏ/xanh/trắng theo dấu (HI:156-171); `gameNum` in nguyên văn (`#gn` như khung bàn).

## 11. Luật (ảnh luật — bundle KHÔNG có mã luật; client không tự tính điểm)

Nguồn: IMG1–4 (tab "bàn chung"), IMGS (tab "bàn solo") — gán tab theo `PopupHelp3966.prefab` (`listGuideTablePublic` = 4 ảnh,
`listGuideTablePrivate` = `content_banrieng.png`) [TỰ ĐỌC].

### 11.1 Cách chơi [ẢNH IMG1]
- Người chơi cược vào: **Tụ chính**, **Tụ phụ**, các tụ **CON ĐÔI** của người chơi khác. Thời gian đặt cược **15 s**.
- Hết giờ cược, nhà cái chia bài. Người chơi có **Xì Bàng** hoặc **Xì Dách** ⇒ kết thúc lượt và **được trả thưởng ngay**. Tụ nhà cái có
  Xì Bàng hoặc Xì Dách ⇒ **ván kết thúc** và tính thưởng theo kết quả.
- Sau khi chia, dựa trên điểm 2 lá đầu, người chơi chọn **rút** hoặc **dằn**; kết thúc lượt của người chơi.
- Ván kết thúc khi nhà cái đã **xét hết** các tụ nhà con; trả thưởng theo tỷ lệ.
- Tụ chính: không hoàn tác. Tụ phụ: chỉ cược khi đã cược tụ chính; không hoàn tác. **Đánh biên**: sau khi người chơi cùng bàn đặt tụ chính,
  người chơi có thể cược tụ CON ĐÔI của người đó; không hoàn tác. **Cược gấp đôi** / **Cược lại**: nhân đôi / đặt lại số tiền các tụ của
  phiên trước.

### 11.2 Tụ phụ, đánh biên [ẢNH IMG1, IMG2]
- Đặt tụ chính ⇒ 2 tụ CÁI ĐÔI và CON ĐÔI xuất hiện hai bên. Thắng tụ phụ ⇒ **thắng 15 lần tiền cược**. CÁI ĐÔI thắng khi **2 lá đầu của
  nhà cái là đôi**; CON ĐÔI thắng khi 2 lá đầu của nhà con là đôi.
- Đánh biên: nếu người chơi của tụ đó có 2 lá đầu là đôi ⇒ thắng 15 lần tiền cược.

### 11.3 Điểm và quy định [ẢNH IMG2, IMG3]
- Bộ bài tây **52 lá**. 2–10 theo số; J, Q, K = 10; **A linh hoạt 1, 10 hoặc 11 điểm** (ảnh không nói theo số lá — `THIET-KE` Q3).
- Mỗi nhà con phải **≥ 16 điểm** trước khi nhà cái xét, không thì **NON** ⇒ THUA. Nhà cái chỉ cần **15 điểm** là đủ tuổi xét tất cả các tụ.
  **> 21** ⇒ **QUẮC**.
- Nhà cái có XÌ BÀNG hoặc NGŨ LINH ⇒ nhà cái **thắng mỗi nhà con 2 lần tiền cược** ("tất cả người chơi phải chung thêm 1 lần tiền cược").
  Nhà con có XÌ BÀNG hoặc NGŨ LINH ⇒ **thắng nhà cái 2 lần** tiền cược.
- Ưu tiên **XÌ BÀNG > XÌ DÁCH > NGŨ LINH** (ngũ linh chỉ tính ở lượt rút bài, nên bên có Xì Bàng/Xì Dách mặc định thắng).
- Tổng **< 16** hoặc **≥ 28** ⇒ mặc định THUA, **không cần xét kết quả nhà cái**.
- **Xì Bàng** = A + A. **Xì Dách** = A + một lá 10/J/Q/K. **Ngũ Linh** = 5 lá tổng ≤ 21; cả hai Ngũ Linh ⇒ tổng nhỏ hơn thắng, bằng ⇒ HOÀ.
  **Quắc** = quá 21. **Non** = dưới 16.

### 11.4 Bảng trả [ẢNH IMG3]

| Trường hợp thắng | Tỷ lệ |
|---|---|
| Xì Bàng | 1 ăn 2 |
| Ngũ Linh | 1 ăn 2 |
| Xì Dách | 1 ăn 1 |
| Thắng thường (16 – 21) | 1 ăn 1 |
| Cái Đôi / Con Đôi | 1 ăn 15 |

"1 ăn N" ở đây là **ăn N lần, cộng vốn về** (đối xứng "thua 2 lần" = mất cược + chung thêm 1 lần; "thắng 15 lần tiền cược") — `THIET-KE` Q7.

### 11.5 Bàn solo [ẢNH IMGS]
"Luật chơi và tỷ lệ trả thưởng tương tự bàn chung. Người chơi sẽ đặt cược, rút bài và so bài với Nhà cái." Tính năng: cược lại (bấm) /
giữ để tự cược lại / bấm để dừng tự cược; **BẮT ĐẦU** — "Bấm để tiến hành chia bài ngay sau khi đã đặt cược"; **VÁN MỚI** — "Bấm để chơi
ván mới ngay. Tất cả các diễn hoạt sẽ được bỏ qua"; chống non **luôn kích hoạt**. Ảnh mẫu: "Tối đa 200M".

### 11.6 Tính [TÍNH]
Đôi = cùng hạng: P = 3/51 = **1/17** ⇒ "1 ăn 15" hoàn **16/17 ≈ 94,12 %**. Nếu "đôi" là cùng điểm (10/J/Q/K coi như nhau) ⇒ P ≈ 13,12 %,
hoàn ≈ **210 %** — vô lý ⇒ đôi là **cùng hạng**. Xì Bàng 2 lá: 1/221 ≈ 0,45 %; Xì Dách: 32/663 ≈ 4,83 %.

## 12. Cửa, tỷ lệ, trần

| Bàn | Mã cửa client (`betId`) | Lệnh lên | Trần |
|---|---|---|---|
| chung | `1` tụ chính | `client-betting-request` | `tbi[4]` |
| chung | `2` Cái Đôi · `3` Con Đôi | `client-sidebetting-request` `type` 1 · 2 | `mxa` id 1 · 2 |
| chung | `4`..`7` đánh biên vào ghế 2..5 | `client-sidebetting-request` `{type 2, externalId}` | max(`mxa`) |
| solo | `1` `2` `3` tụ chính tay Giữa · Trái · Phải | `private-betting` `handId` 0 · 1 · 2 | `tbi[4]` mỗi tay |
| solo | `4` Cái Đôi (gắn tay Giữa) · `5` `6` `7` Con Đôi tay Giữa · Trái · Phải | `private-sidebetting` `gateId` 1 · 2 | `mxa` id 1 · 2 |

Nguồn: CFG:408-420; GS:287-415, 742-811; BET:64-77 [TỰ ĐỌC/AGENT]. Cửa hiển thị bàn chung (chip, nhãn): tụ chính = ghế 1..5, tụ phụ của ghế s
= `4 + 2(s−1) + g + 1`, đánh biên của mình vào ghế s = `14 + s`, người khác đánh biên vào mình = 20 (PUB:1072-1078) [TỰ ĐỌC].
Tỷ lệ: client **không** có số — chỉ ảnh luật (§11.4) và `gr` (vắng ⇒ `1:1`). Trần, tối thiểu: không có trong client — `THIET-KE` §4.

## 13. Giống / khác Baccarat Kim Tài (3971)

| Hạng mục | Kim Tài 3971 | Xì Hoàng Gia 3966 |
|---|---|---|
| Vận chuyển cc30, XOR, ack, kênh `/p-…`, `exTkn`/`update-token`, ví `wallet-updated`/`state-pushed`, chat | như nhau | như nhau |
| Lớp gốc client | `BTGameStateTable` (một bàn) | **`BTBonusGameState`** (sảnh nhiều bàn, `env: 1`) |
| Vào game | `client-join-game-request` → `nlr` (vào thẳng bàn) | → `client-join-game-result` (sảnh) rồi `client-join-table-with-id-request`/`cqpr`/`pag`/`join-private-table` → `jtr` |
| Khung bàn | `tsu` (kênh bàn), `tbr`, `cbr`, `pse`, `pfe`, `psu`, `mst` | **`state-updated` riêng** mỗi người (cả bàn từ ghế mình) + 9 sự kiện solo cùng dạng; `mst`; `ltb`/`lg` |
| Cược | `client-betting-request` `bettingDetails`, `idx`, `remains`; trả `cbr` | tụ chính `betAmount` trần (không `bettingDetails`), tụ phụ + đánh biên qua `client-sidebetting-request`; solo `private-betting`/`private-sidebetting`; trả `state-updated`/`pbt`/`psb`; **không** `idx` |
| `betAmount` | TỔNG trên cửa | TỔNG trên cửa (giống) |
| Hành động trong ván | không | rút, dằn, Bắt đầu, Ván mới, chống non |
| Lá bài | số `0..51` (chất × 13 + hạng − 1) | **chuỗi** `"AC"`…`"KB"` — cùng chỉ số sau `indexOf` |
| Bài người khác | không có (một bài chung) | úp tới lúc xét — góc nhìn **riêng từng người** |
| Đơn vị tiền trên dây | xu/100 (`tbd`, `ps`…) | **xu nguyên** trong khung bàn; ×100/×1.000 ở sảnh |
| MD5 / cầu / thống kê | có (`feav` 1, `rh2`, `getStatisticBaccarat`) | **không** |
| REST | `getUserHistory` (`ktrng_3971`), thống kê, top, danh sách người | `getUserHistory` (`ktrng_3966`, dạng khác), top |
| Hũ | client có khung, ảnh không nhắc | **không** khung |
| Nặn bài | tuỳ chọn hiển thị cục bộ | cục bộ (giống), ảnh hưởng thời lượng pha 7 |
| Đánh số pha | 0–4 | 0, 4–11 (chín pha) |

## 14. Đừng nhầm
- **Không** phải Blackjack 13: luật khác (A 1/10/11, Xì Bàng, Ngũ Linh, non, quắc ≥ 28, nhà cái xét, x2), giao thức khác (cc30), mã lá khác.
- `pt` của phòng (`"A:B"`, ×1.000) ≠ `pt` của bàn/người (số 0/1) ≠ `tableType` của lịch sử (1/2).
- `tbi[4]` là **trần** tụ chính dù bộ dựng gọi là `minAmount`.
- Bàn chung: lá nối `;`; bàn solo (`cr`/`dcr`): lá nối `,`.
- Dằn ở bàn solo vẫn là `client-stop-draw-card-request` không `handId`, trả `state-updated` — không phải `psd`.
- Chuỗi `XÉT BÀI %s !`, `XÉT`, `XÉT HẾT`, `CHECK_CARD_*`, `TURN.CAI`, `UPDATE_BTN_STATUS`, `CARD_HOLDER.*`: khai báo nhưng không ai dùng [AGENT, grep].
- Lịch sử chơi popup này (`getUserHistory`) khác "lịch sử chơi" hồ sơ ở sảnh nền tảng (`GameHistory`).
