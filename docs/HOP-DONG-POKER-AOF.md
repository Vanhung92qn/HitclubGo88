# Hợp đồng dây — Poker (họ game) · bản "AOF" — All-in or Fold (gid 426, bundle `cc30-poker-aof-7985`)
Ngày: 2026-11-07 · Trạng thái: 🟢 HIỆN HÀNH — **BẢN NHÁP chờ chủ dự án duyệt** (cùng `THIET-KE-POKER-AOF.md` §13); hợp đồng dây client của Poker AOF, đọc từ mã client.

**Nguồn:** mã client `C:\SourceCode\Client\assets\` (repo Client, chỉ đọc). Ký hiệu như `HOP-DONG-XI-HOANG-GIA.md`:
- **[TỰ ĐỌC]** — người lập tự mở dòng đó ngày 2026-11-07;
- **[AGENT]** — lượt trinh sát chỉ-đọc cùng ngày dẫn dòng, chưa tự mở lại (phải tự đọc trước khi cài phần dựa vào nó);
- **[ẢNH]** — đọc từ ảnh luật trong bundle (ghép nền tối mới đọc được);
- **[ĐỀ XUẤT]** — client không nói; server chọn, chờ duyệt (`THIET-KE` §13) và kiểm bằng client thật.

Chưa bắt khung bản live nào ⇒ mọi thời lượng, mức cược, số bàn là **đề xuất** ở thiết kế, không phải số đo.

**Viết tắt** (gốc `Client/assets/`; `A/` = `cc30-poker-aof-7985/_restored_scripts/`, `CC/` = `cc-common/_restored_scripts/`):

| Viết tắt | Tệp |
|---|---|
| GD / CFG / GS / DS / AM | `A/r000/GameDefine7985.ts` / `Config7985.ts` / `GameState7985.ts` / `DataStore7985.ts` / `AssetsManager7985.ts` |
| DIR / PMG | `A/r003/Director7985.ts` / `PopupManager7985.ts` |
| LD / LW / TGI | `A/r004/LobbyDirector7985.ts` / `LobbyWriter7985.ts` / `TableGroupItem7985.ts` |
| GW / GDR / PM / PI | `A/r005/GameWriter7985.ts` / `GameDirector7985.ts` / `PlayerManager7985.ts` / `PlayerItem7985.ts` |
| CARD / CSQ / PWR / MSC | `A/r006/Card7985.ts` / `CardSqueezeControl7985.ts` / `PlayerWinRate7985.ts` / `MultiSeatController7985.ts` |
| INIT / DEAL / SQZ / PRE / SD / SR / FIN / CONF | `A/r008/InitState7985.ts` / `DealCardPreFlopState7985.ts` / `SqueezedDealCardPreFlopState7985.ts` / `PreFlopState7985.ts` / `ShowDownState7985.ts` / `ShowResultState7985.ts` / `FinishState7985.ts` / `ConfirmState7985.ts` |
| AO | `A/r009/ActionOrder7985.ts` |
| COC / ACO / PCO / PBI / MO | `A/r010/CashOutController7985.ts` / `AutoCashOutController7985.ts` / `PopupCashOut7985.ts` / `PopupBuyIn7985.ts` / `MenuOptions7985.ts` |
| PGH / PH / GHI | `A/r012/PopupGameHistory7985.ts` / `PopupHistory7985.ts` / `GameHistoryItem7985.ts` |
| BGS / BBGS / BKM / BD / BTC | `CC/r023/BTGameState.ts` / `CC/r023/BTBonusGameState.ts` / `CC/r024/BTKeyMapping.ts` / `CC/r025/BTDirector.ts` / `CC/r025/BTConfig.ts` |
| GN | `_restored_scripts/_chunks_common/game-network.ts` |
| SCN / PCOP / MSG | `cc30-poker-aof-7985/R7985L.scene` / `…/prefabs/popups/PopupCashOut7985.prefab` / `…/assets/jsons/message.json` |
| IMG1–3 | `cc30-poker-aof-7985/assets/popup/helpinfo/content1..3.png` (ảnh luật) |
| HS / HX | `HOP-DONG-SICBO.md` (vận chuyển cc30) / `HOP-DONG-XI-HOANG-GIA.md` (cùng lớp gốc `BTBonusGameState`) |

## Mục lục
1. Bản đồ và mở game · 2. Lá bài, mã, ảnh · 3. Vận chuyển · 4. Lệnh client gửi · 5. Khung server gửi · 6. Ngữ pháp ô ·
7. Vòng đời ván và đồng hồ · 8. 🔴 Lá úp · 9. Tiền ở bàn: ví bàn, rút, tự rút · 10. REST · 11. Luật (ảnh) · 12. Trả lời các câu
của đề bài · 13. Đừng nhầm

---

## 1. Bản đồ và mở game

| Hạng mục | Giá trị | Nguồn |
|---|---|---|
| gid → bundle | **426** `POKER_AOF` → `cc30-poker-aof-7985`, scene `R7985L`, nền tải `pokeraof.png` | `base/…/r000/Define.ts:52, 413, 595`; `base/…/r000/GameInfo.ts:182-183` [TỰ ĐỌC] |
| Sảnh nền tảng | đã bật: `{"gameID": 426, "prefabName": "data/prefabs/ico_poker_aof", "position": 4, "type": 1, "isEnable": true, "gameDisplayName": "Poker AOF", "typeGame": 4}` | `deploy/client/available-games.json:63` [TỰ ĐỌC] |
| Mã dịch vụ trên dây | `"7985"` (khác gid); `gameID` của REST = `"7985"` | CFG:48-51, 457-459; BTC:154 [TỰ ĐỌC] |
| Kênh | `presence-7985-lobby` (sảnh), `presence-7985-notify` (sảnh + bàn), `presence-<tbId>` (bàn); `presence-7985` **không** mở (chỉ khi `isJPMode`, mà = false) | BGS:665-666; GS:241-242; BBGS:291-295; BGS:493, 564-568 [AGENT] |
| Hũ | **không có** (`isJPMode` false, không ô hũ nào được đọc ngoài khoá đổi tên chung) | BGS:493 [AGENT] |
| Lớp gốc | `GameState7985` kế thừa **`BTBonusGameState`** (chế độ sảnh) — như Xì Hoàng Gia, nhưng **ánh xạ khoá khác** (§3) | GS:31, 681 [TỰ ĐỌC] |

**Hai cỡ bàn** (`GROUP_CAPACITY`): **2 ghế** ("BÀN SOLO") và **4 ghế** ("BÀN 4"); tab sảnh "Tất cả / Bàn 2 / BÀN 4" (GD:60-63, 181-184;
CFG:174-178, 306-309; LW bảng `u` {2: GROUP_2, 4: GROUP_4}) [TỰ ĐỌC]. Bố cục ghế lấy theo sức chứa `ts` (PM:71, 74-99; CFG `LIST_SEAT
[2, 4]`) [TỰ ĐỌC]. `MAX_SEAT: 7` (CFG:69) là hằng nền chung, không dùng cho bố cục bàn này.

## 2. Lá bài, mã, ảnh

| Hạng mục | Giá trị | Nguồn |
|---|---|---|
| Lá trên dây | **số nguyên dạng chuỗi** `"0"…"51"`; `"-1"` = lưng (úp) | CARD:46 `CARD_ID_BACK = "-1"`, CARD:283-285 `isOpen` 0..51 [TỰ ĐỌC] |
| Chỉ số → mặt lá | `listCards[i]` = `assets/mainui/table/card/<i>.png` (53 ảnh, `52` = lưng) — **chất × 13 + (hạng − 1)**, ♥ 0 · ♦ 1 · ♣ 2 · ♠ 3, hạng A = 1 … K = 13 | SCN:7837 (53 uuid → `card/0..52.png`); AM:40, 65-67; xem ảnh 0, 1, 2, 3, 4, 12, 13, 14, 25, 26, 27, 38, 39, 40, 51, 52 [TỰ ĐỌC] |
| Nặn bài | skin spine `card_00`…`card_51` theo cùng chỉ số | CSQ:249-258 [TỰ ĐỌC] |
| 🔴 Khác `Games.Poker.Card` | họ Poker dùng `code % 4` = chất, `code / 4 + 1` = mặt ⇒ **phải đổi mã ở tầng dây** (một hàm, test đủ 52 lá) | `backend/src/Games.Poker/Card.cs:23` [AGENT] |
| Sức bài (`cardStrength`) | `NONE −1, NORMAL 0, HIGH_CARD 2, ONE_PAIR 3, TWO_PAIRS 4, THREE_KIND 5, STRAIGHT 6, FLUSH 7, FULL_HOUSE 8, FOUR_KIND 9, STRAIGHT_FLUSH 10, ROYAL_STRAIGHT_FLUSH 11`; chữ "Bài Cao" … "Thùng Phá Sảnh Chúa" | GD:163-175; CFG:277-288 [TỰ ĐỌC] |

## 3. Vận chuyển

Phong bì, XOR, `q52` lên / `"2"` riêng / `"1"` kênh, ack, `eid`/`id`: **y hệt HS §3** — đường cắm cc30 có sẵn (`Games/Cc30/`).

**Ánh xạ khoá thực của 7985** (chuỗi BGS:477 `{}` → BBGS:58-69 → GS:108-122; `getKeyMapping` trả chính khoá nếu chưa ánh xạ, BGS:464-466) [AGENT, đối chiếu GS:108-122 TỰ ĐỌC]:

| Khoá | Tên trên dây |
|---|---|
| vào game / kết quả / kết quả nối lại | `client-join-game-request` / **`jg`** / `client-join-game-result` |
| vào bàn theo id / kết quả vào bàn | `client-join-table-with-id-request` / **`jt`** |
| rời bàn / kết quả / rời game | `client-leave-table-request` / **`lt`** / `lg` |
| nối lại (`glt`) → trả | `glt` → **`msp`** |
| lỗi | **`ep`** |
| danh sách người ở bàn (kênh bàn) | **`tsu`** |
| sảnh đổi (kênh sảnh) | `lu` |

**Khác Xì Hoàng Gia** (HX §3): 3966 thay hẳn ánh xạ (`jtr`/`ltb`/`mst`/`state-updated`); 7985 **gọi lớp cha rồi đè** ⇒ khung pha là **sự kiện
mang tên pha** (§5.4), không phải `state-updated`.

Điều chung [AGENT trừ khi ghi khác]:
- Mọi lệnh: `data.commandId` = UUID, gửi lại 3 lần cùng `messageId`, chờ ack, không trùng; tối đa **3** loại lệnh chờ cùng lúc (GS:178-180
  [TỰ ĐỌC]; GN:272, 299-364; BGS:518-536).
- `version`: client bỏ khung người chơi nếu `playerState.version >= version` mới (GS:227, 436 [TỰ ĐỌC]). 🔴 **Ô tên đúng là `version`** —
  bộ đổi tên `v→version` của 7985 là mã chết (GS:146-155 không ai gọi); thiếu `version` thì phép so luôn sai ⇒ không chặn gì. Server ghi
  `version` tăng ngặt mỗi socket (`Cc30Session.SendVersioned` cho bộ dựng tự đặt tên ô).
- Đổi tên ngắn → dài khi đọc (dây dùng **tên ngắn**): `tb→tbds, tr→tbrs, jw→jpwin, ji→jpi, dc→dcif, br→bcrs, pw→pwrs, wd→prd, gw→gwrs,
  sc→psc, nm→nAMM, jn→jpn, sa→ttbam, ja→jbam, le.lb→le.lbds` (GS:156-174 [TỰ ĐỌC]; BBGS:360-362) — AOF không dùng ô nào trong số này.
- `cs` = `"<pha>:<st>:<nt>"`, `cp` = `"<eid>:<st>:<nt>"` (epoch ms giờ server) (GS:571-590 [TỰ ĐỌC]); `isNewAPIMode()` = true (BGS:1799-1801
  [TỰ ĐỌC]).
- Sự kiện bị bỏ nếu `data` null hoặc `eid` trùng (GN:472-475, 928); định tuyến theo `sid` = `"7985"` (GN:1086-1089).

## 4. Lệnh client gửi

Mọi `data` mang `serviceId:"7985"`, `token`, `commandId` (trừ chat: `serviceId:"chat-service"`).

| `ev` | `data` (ngoài serviceId/token/commandId) | Server trả — khớp — hạn | Nguồn |
|---|---|---|---|
| `client-join-game-request` | `{env: 1, lang}` | `jg` (cũng nhận `jt`/`nlr`/`client-join-game-result`); `join-game-denied` ⇒ thoát — `commandId`/`cId` — 10 s | BGS:580-638 [AGENT]; GS:105-107 [TỰ ĐỌC] |
| `client-join-table-request` (bấm một nhóm bàn ở sảnh) | `{roomId: null, tableGroupId: <groupId>}` — **không** `lang` | **`jt`**, chỉ khớp **`cId`** — 10 s; `ep` bất kỳ cũng kết thúc chờ | TGI (click → `JOIN_TABLE {room:{roomId:null}, table:{tableGroupId}}`) [TỰ ĐỌC]; BD:844-849; BGS:1207-1220; GS:269-296 [TỰ ĐỌC] |
| `client-quick-join-table-request` ("Chơi ngay") | `{}` | **`qjt`** (dạng như `jt`), khớp `cId` — 10 s | GS:257-268 [TỰ ĐỌC]; GD:149, 162 |
| `client-join-table-with-id-request` | `{tableId}` (lời mời / vào lại) | `jt` | BGS:1238-1250, 593-603 [AGENT] |
| `client-leave-table-request` | `{}` | `lt` (về sảnh) hoặc `lg` (thoát game), `cId` — 10 s; `ep 0008/0016/0017` ⇒ Panic | BBGS:144-182; GS:638-645 [TỰ ĐỌC] |
| `glt` | `{}` | **`msp`**, khớp **`commandId`** — 5 s | BGS:1088-1109 [AGENT] |
| `player-sitdown` | `{seat: <1..ts>}` — **không có số tiền** | `psd` | GDR:424-428 (chọn ghế trống); GD:142, 154 [TỰ ĐỌC] |
| `player-standup` | `{}` | `psu` | DIR:64-69 [TỰ ĐỌC] |
| `player-return-seat` | `{}` ("Quay lại") | `prs` | GDR:271-273; DIR:73-78 [TỰ ĐỌC] |
| `player-allin` | `{type: 5}` bấm tay · `{type: 6}` đặt trước | `pai` | GDR:278-299 [TỰ ĐỌC] |
| `player-fold` | `{type: 6}` bấm tay · `{type: 5}` đặt trước | `pf` | như trên — 🔴 **hai bảng mã ngược nhau**: `ACTION_TYPE {ALLIN 5, FOLD 6}` vs `ACTION_ORDER_TYPE {FOLD 5, ALLIN 6}` (GD:73-80) ⇒ server phân loại theo **tên sự kiện**, `type` chỉ để ghi nhận |
| `player-cash-out` | `{amount}` | `co` | GDR:529-534; DIR:97-102 [TỰ ĐỌC] |
| `register-auto-cash-out` | `{amount}` (bội BB, 8–16 BB) | `rco` | GDR:886-891; ACO:113-153 [TỰ ĐỌC] |
| `unregister-auto-cash-out` | `{}` | `uco` | GDR:893-896 [TỰ ĐỌC] |
| `get-player-info` | `{viewPlayerId: <eid>}` | **`pi`**; hết 5 s ⇒ **tự gửi lại mãi** | GS:485-489, 526-563 [TỰ ĐỌC]; PMG:68-73 |
| `chat-message` / `get-chat-history` | `{chatServiceId:"7985", groupId: tbId, content}` / `+{receiver, numberRecord: 100}` | `chat-message` / `chat-history` (không chờ) | GS:317-348 [TỰ ĐỌC] |
| `client-state-request` | ví (thư viện mạng tự gửi lúc nối) | `state-pushed` | GN:557-568 [AGENT] |

Lệnh hành động (`_submitEvent`, GS:490-525) [TỰ ĐỌC]: trả lời phải ở **kênh riêng**, `(commandId || cId).includes(<lệnh>)`; `ep` bất kỳ
cũng kết thúc chờ; hết **5 s** ⇒ Panic. Câu trả lời (`psd`, `pai`…) được xử lý **như một khung người chơi đầy đủ** (version, cập nhật
trạng thái, vẽ lại) (GS:429-444) [TỰ ĐỌC].

**Không có trên dây** [TỰ ĐỌC]: `player-sitout` có tên (GD:143) nhưng **không nút nào gọi** (GS chỉ nghe `pso`); bảng mua chip `PopupBuyIn`
có mã nhưng **không ai mở** (`SHOW_POPUP_BUY_IN` chỉ được bắn ở MO:178-182, không ai nghe; `showPopupBuyIn` PMG:60 không ai gọi) ⇒ **số
tiền vào bàn do server quyết** (§9). "Đặt trước" (AO) là **trạng thái phía client**: tới lượt (`ac` có 5 và 6) client tự gửi lệnh với
`type` đặt trước (GDR:972-975) [TỰ ĐỌC].

## 5. Khung server gửi

Mọi khung riêng của người chơi qua cùng bộ chuẩn hoá: `data["7985"].data` → `data[tableId]`(.data) → chính `data` (GS:564-570) [TỰ ĐỌC].

### 5.1 Vào game: `jg` (BGS:538-569 [AGENT]; DIR:191-228 [TỰ ĐỌC])
- `extendData = data.extendData || data.userInfo`; `extendData.mdu` = `{av, dn, env, eui, mn}` (LW `_parseUserInfo` [TỰ ĐỌC]) — `mdu.eui` =
  id của mình ở bàn (DIR:194, 216); `extendData.cma` = số dư tối thiểu để chat (DIR:201).
- `data.userInfo.tableId` có ⇒ **vào thẳng bàn** (nối lại): người ở `data[userId] || data.player`, bàn ở `data[userInfo.tableId] ||
  data.table || data[player.tbId]` (không bọc `.data`); thiếu một trong hai ⇒ Panic.
- Không có ⇒ **sảnh**: phòng = `data["7985"] || data.table` (**không** `.data`) — LW đọc `roomData.tg` (§6.8).

### 5.2 Sảnh: `lu` trên `/p-7985-lobby`
Hai bộ xử lý cùng chạy [AGENT]: BBGS:78-83 lấy `data["7985"].data`, GS:243-249 [TỰ ĐỌC] đưa **chính `data`** cho LW ⇒ server ghi `tg` **cả ở
gốc lẫn ở `data["7985"].data`**. LW: `gru` không rỗng ⇒ vẽ lại cả danh sách; không thì `tg` cập nhật từng nhóm theo `groupId` (LW
`makeScriptUpdateListRoom`) [TỰ ĐỌC]. `state-updated` kênh sảnh thiếu `data["7985"].data` ⇒ client ném lỗi (BGS:667-672) ⇒ **không gửi**.

### 5.3 Vào bàn: `jt` / `qjt` (GS:297-316 [TỰ ĐỌC])
`{groupId: <tbId>, <userId>: <người>, <tbId>: <bàn>, cId, commandId}` — bàn ở **`data[data.groupId]`** (hoặc `data[userInfo.tableId]`), không
có dự phòng `data.table`; thiếu ⇒ Panic. GW `makeScriptJoinTable` (GW:251-321) [TỰ ĐỌC] đọc:
- bàn: `ts` (sức chứa 2|4), `tbId`, `ti` = `"SB:BB"`, `cs`, `gn`;
- người: `gn`, `cs`, `ac`, `cps`, `acod`, `mp`, `sp`, `si`, `pi` (§6.2), `ps` (mọi người đang ngồi), `mhc`/`ohc`/`cc`/`crr` (§6.4), và ô
  của pha hiện tại (§5.4) — vào giữa ván dựng lại đủ từ một khung.
- Cũng `jt` không mời mà tới trong/sau Panic được nhận một lần (GS:623, 632, 660-667).

### 5.4 🔴 Khung pha — **sự kiện mang tên pha**, kênh riêng (GS:181-237 [TỰ ĐỌC])
| `cs` | Tên sự kiện | Hằng client | TIMELINE kế tiếp hợp lệ |
|---|---|---|---|
| 0 | `wse` | WAITING_GAME | 1 |
| 1 | `ise` | INIT_GAME | 3 |
| 3 | `dpse` | DEAL_CARD_PRE_FLOP | 4 |
| 4 | `pse` | PRE_FLOP | 5 |
| 5 | `sse` | SHOW_DOWN | 6 hoặc 7 |
| 6 | `sre` | SHOW_RESULT | 7 |
| 7 | `fsr` | FINISH | 8 |
| 8 | `cse` | CONFIRM | 0 hoặc 1 |

(GD:119-137; GS:52-95) [TỰ ĐỌC]. `100` = nặn bài, **chỉ phía client** (GDR:498-501) — server không bao giờ gửi `cs` 100.
- Một khung pha mà `cs` **không đổi** vẫn được xử lý như cập nhật (GS:235 phát `PLAYER_UPDATED` ⇒ `makeScriptPlayerState`) ⇒ server dùng
  **chính sự kiện của pha hiện tại** để kể việc giữa pha (ngồi, đứng, hành động…), `version` tăng.
- **Bộ canh** (GS:181-213) [TỰ ĐỌC]: sau mỗi khung, client chờ khung pha kế (hoặc `pnu`) trong **`nt − svt + 1 s`**, không thì Panic; khi có
  `cp`, chờ thêm `ptu` hoặc khung pha trong **`ptnt − svt + 2 s`**. ⇒ server **phải** gửi pha kế trước `nt` + 1 s, lượt kế trước hạn lượt
  + 2 s. `cse` không làm thoả bộ canh (`MAP_KEY_TRANSITION` thiếu `cse`, GS:123-133) nhưng vào pha 8 thì bộ canh được dựng lại (BBGS:336-339
  `onEnterFinish`) — kiểm bằng client thật.
- **`ptu`** (kênh riêng): đổi lượt — xử lý như khung người chơi đầy đủ + dựng lại bộ canh (GS:401-404) [TỰ ĐỌC].
- `makeScriptPlayerState` (GW:609-649) [TỰ ĐỌC] đọc mọi khung pha: `gn` mới hoặc `cs` = 8 ⇒ xoá phiên ván (GW:613); `pcod`, `acod`; vị trí
  (`psi`, `si`, `sd`, `so`, `sr`, GW:694-762); pha 8 ⇒ `paco`; pha 0 ⇒ chờ; pha 1 ⇒ `pid`/`pbb`/`cps`/`gn`; pha 3 ⇒ chia (**một lần mỗi
  ván**, GW:865-893); mọi pha ⇒ `mp`, `pai` (GW:915-963), `cp`, `ac`; pha 5 ⇒ lật (một lần); pha 6 ⇒ kết quả (một lần); pha 7 ⇒ kết thúc
  (một lần).

### 5.5 Câu trả lời lệnh: `psd`, `psu`, `prs`, `pso`, `pai`, `pf`, `co`, `rco`, `uco` (GS:380-444) [TỰ ĐỌC]
Mỗi cái là **khung người chơi đầy đủ** (như §5.4) có `cId`/`commandId` chứa lệnh — `version` cũng tăng. Lỗi ⇒ `ep` có `commandId`.

### 5.6 `msp` (trả `glt`) [AGENT]; `lt`, `lg`
- `msp`: người ở `data[userId] || data.player`; `tbId`/`tId` có ⇒ bàn ở `data[tbId] || data.table` (bàn **phải** có — client đọc `table.rc`,
  BGS:990, 1868); không ⇒ phòng `data["7985"]` (trực tiếp); **bắt buộc** `cId` hoặc `commandId` (tách theo `;`). GW `makeScriptResume`
  (GW:323-377) [TỰ ĐỌC] dựng lại bàn như §5.3 (`cs` lùi hoặc `gn` khác ⇒ xoá phiên).
- `lt` có `data["7985"]` ⇒ về sảnh với phòng đó; không ⇒ vào lại game (BBGS:184-195). `lg` ⇒ thoát game.
- **Rời bàn** (GDR:434-446; GW:1171-1175) [TỰ ĐỌC]: client rời ngay khi `ac` có `0` (LEAVE_TABLE) hoặc chưa có `ac`; không thì **đăng ký rời**
  ("Bạn sẽ rời bàn khi ván đấu kết thúc!") và tự gửi lệnh khi một khung sau có `0` trong `ac` (GW:645-647). `ep 0017` (CANNOT_LEAVE…) ⇒ client
  tự bật đăng ký rời (GDR:967-970).

### 5.7 `tsu` (kênh bàn `presence-<tbId>`) [AGENT; GS:352-379 TỰ ĐỌC]
Dữ liệu trần; client đọc `ps` (làm mới danh sách id) và **`lps`** (id người rời, phẩy) ⇒ gỡ ghế người rời (GW:586-607). `jps`, `cps`, `le`
**không** được đọc. Kênh: không bao giờ chứa gì bí mật (§8).

### 5.8 `ep` — mã lỗi (CFG:79-101; DIR:137-189 [TỰ ĐỌC]; GS:360-365, 620-629 [TỰ ĐỌC])
Mảng, phần tử **cuối** `{code|c, commandId}` (DIR chuẩn hoá `code || c`; vài đường GS chỉ đọc **`c`** ⇒ server ghi **cả hai**).

| Mã | Client làm | Server dùng khi [ĐỀ XUẤT] |
|---|---|---|
| `0001` | toast "Bạn không đủ tiền để vào bàn!" | ví < tiền vào bàn (ngồi / vào bàn) |
| `0017` | toast + tự bật đăng ký rời | rời bàn khi đang trong ván |
| `0019` | hộp "Bạn bị mời ra khỏi bàn, do không có thao tác…" | đứng lên vì ngồi ngoài quá lâu |
| `0043`, `0045` | hộp "Bạn không đủ tiền để chơi, vui lòng nạp thêm!" | nạp thêm (top-up) không đủ ví ⇒ bị đứng lên |
| `0047` | im lặng | hành động sai lượt / đã hành động |
| `3001` | toast "Số dư hiện tại không đủ để rút tiền" | rút quá phần rút được |
| `3002`, `W2000`…`W29999`, `0111` | hộp "Thao tác không thành công…" | rút khi không được rút; lỗi lạ |
| `0072`, `0097` | hộp "Bàn chơi đang tạm khóa…" | công tắc 426 đóng / bàn đóng |
| `0099` | bảo trì (Die) | — |
| `0027`, `""` | ERROR_EVENT | — |
| `0033`, `0100`, `0034`, `0014` | thoát / dọn / nối lại (Panic) | phiên đăng nhập hết (`0033`, đường cắm có sẵn) |

### 5.9 Khác
- `pi` (trả `get-player-info`): `{nn, sdr, tg, th, wr, ca, av, eId}` — tên, tỉ lệ so bài, tổng ván, tổng tay, tỉ lệ thắng, tiền có, ảnh, id
  (GW:1141-1169; LW `makeScriptRenderPopupMyUserInfo`) [TỰ ĐỌC]. Nhãn từng số trên popup: đọc prefab lúc cài (bước E).
- Chat `chat-message` `{senderName, av, content: "<eid>:::<chữ>:::<giờ>"}`; `chat-history` `{listMessageChat: [...]}` (GW:565-584, 764-775,
  1541-1554) [TỰ ĐỌC]; bong bóng chat chỉ khi mình đang ngồi (GDR:517-523). `wallet-updated` / `state-pushed`: đường cắm cc30 có sẵn.

## 6. Ngữ pháp ô

**Đơn vị:** mọi số tiền trong khung là **xu nguyên** (client hiện thẳng, `convertNumberToK` chỉ là định dạng) [TỰ ĐỌC: GW không nhân/chia ở đâu].

### 6.1 Khung bàn (trong `jt`/`jg`/`msp`)
`ts` = 2|4 · `tbId` (chuỗi; cũng là tên kênh `presence-<tbId>`) · `ti` = `"<SB>:<BB>"` (GW:1530-1539) · `cs` · `gn` (chuỗi, hiện ở góc bàn,
BTI) [TỰ ĐỌC].

### 6.2 Người chơi
- **`ps`** (mỗi mục nối `,`), 8 ô nối `:` (GW:1249-1261) [TỰ ĐỌC]: `eid : tên : avatar : stack : seatIndex : status : totalBet : isSeatOut(1/0)`.
  `seatIndex` 1..`ts`; `status` = `PLAYER_STATUS` (GD:109-118: `NONE −1, WAITING 0, PLAYING 1, ALL_IN 2, FOLD 3, OUT_MONEY 4, OUT_STACK 5,
  USER_LOSE 6, USER_WIN 7`); `totalBet` = đã đặt trong ván.
- 🔴 **`pi`** (chính mình) có **9 ô**: ô thứ 5 (chỉ số 4) là `env`, client đọc rồi **cắt bỏ** trước khi phân tích như `ps` (GS:591-608)
  [TỰ ĐỌC]; `env = 0` ⇒ ẩn nút rời/thoát (BD:599-602 [AGENT]) ⇒ server gửi `1`. `pi` chỉ dựng "người ngồi" khi `seatIndex > 0` (GW:289-292).
- `psi` (một người vừa ngồi), 6 ô: `eid : tên : avatar : seatIndex : stack : status` (GW:1215-1227) — 🔴 **thứ tự khác `ps`** (ghế trước
  tiền). `sd` = eid đứng lên (phẩy) · `so` = eid ngồi ngoài (phẩy) · `sr` = **một** eid quay lại (GW:694-762) [TỰ ĐỌC].
- `si` = vị trí đặc biệt `"<seat>,<slot>:<seat>,<slot>…"`, `slot` = `SB 1, BB 2, D 8` (GW:1263-1275; CFG:238-242; PM:243-248) [TỰ ĐỌC].
- `cps` = số người đang chơi; `pid` (pha 1) = mù đã đặt, mỗi mục `eid : status : stack : totalBet` (GW:794-863, 1277-1289) — `pbb` chỉ làm
  cờ (client phân tích lại `pid`, GW:835).

### 6.3 Lượt, hành động, nồi
- `cp` = `"<eid>:<st>:<nt>"` — người tới lượt + thanh đếm (GW:1299-1314) [TỰ ĐỌC].
- `pai` (một hành động vừa xảy ra) = `eid : seatIndex : status : stack : totalBet` (GW:915-963, 1460-1472) [TỰ ĐỌC]; `status` 2 = tất tay,
  3 = bỏ (⇒ hoạt cảnh úp bài, GW:957-960). Mỗi khung **một** `pai` ⇒ hai hành động liền nhau = hai khung.
- `ac` = danh sách số `MAP_AC_BY_INDEX` (GD:97-108) [TỰ ĐỌC]: `0` LEAVE_TABLE · `1` ORDER_ALLIN · `2` ORDER_FOLD · `5` ALL_IN · `6` FOLD ·
  `7` STAND_UP · `8` SIT_DOWN · `9` SIT_OUT · `10` RETURN_SEAT · `11` AUTO_CAST_OUT · `12` CAST_OUT. Nút hành động chỉ hiện khi có **cả** 5 và 6;
  nút đặt trước khi có cả 1 và 2 (GW:965-996; GDR:665-685).
- `mp` = nồi chính (số); `sp` = `"<potId>|<value>,…"` (GW:1410-1420); `ra` (pha 5) = tiền trả lại `eid : returnAmount : stack` (phẩy)
  (GW:1474-1485) [TỰ ĐỌC].

### 6.4 Bài và kết quả
- **`mhc`** (bài mình) = `eid : c|c : strength : hl|hl… : winRate : typeRate` (GW:1346-1375) [TỰ ĐỌC].
- **`ohc`** (bài người khác, phẩy) = `eid : c|c : strength : winRate : typeRate` (GW:1316-1344) — lá `"-1"` ⇒ lưng (GDR:770).
- `sat` (pha 3) = `FLOP_ACTION_TYPE` của mình: `0` không chơi ván này · `1` hành động trước (nặn tối đa 5 s) · `2` hành động sau (7 s) (GD:81-85;
  SQZ `_getActionSqueezeCard`; CFG:261-269) [TỰ ĐỌC].
- `cc` = 5 lá chung nối `:` (pha 6; client tách flop 3 + turn + river, GW:1058-1068) [TỰ ĐỌC].
- `crp` / `crt` / `crr` = kết quả sau flop / turn / river: `eid : strength : winRate : typeRate : lightFocus` (phẩy) `|` lá sáng (phẩy)
  (GW:1377-1408) [TỰ ĐỌC]; `typeRate` `−1` ẩn · `0` thường · `1` cao (CFG:348-352); `lightFocus` 1 = đèn (CFG:353-356); `winRate` là **%**,
  `0 < x < 1` ⇒ "<1%" (PWR `setWinRate`).
- Kết thúc (pha 7, GW:1086-1139) [TỰ ĐỌC]: `mwa` (mình) / `pwa` (người khác, nối **`;`**) = `eid : lastStack : winAmount`, client hiện
  `stack = lastStack + winAmount`; `wpd` = `"<potId>|<eid>:<tiền>;<eid>:<tiền>,…"`; `cw` = `"<eid>:<eid>|<strength>|<lá sáng ':'>|<lá thường
  ','>"` (`"-2"` trong lá sáng bị bỏ) — 🔴 phải có đủ 3 dấu `|` (client đọc `e[2].split` không kiểm); `cl` = người thua có sức bài
  `eid:strength` (phẩy). **Độ dài pha 7** (`nt − svt`) chọn hoạt cảnh: ≥ 7,97 s ⇒ đầy đủ; ≥ 5,21 s ⇒ rút gọn; ≥ 2 s ⇒ tĩnh (FIN `_showFinish`;
  CFG:364-378) [TỰ ĐỌC, tính từ hằng].

### 6.5 Tiền ở bàn
`acod` = `"<1|0>:<amount>"` đăng ký tự rút (GW:1229-1237) · `pcod` = `eid : rút : stack` sau lần rút (GW:1239-1247, 651-661) · `paco` (pha 8)
= danh sách `eid:rút:stack` các lần tự rút (GW:677-692) [TỰ ĐỌC].

### 6.6 Sảnh — `tg` (LW `_parseGroupData`) [TỰ ĐỌC]
Mỗi nhóm (phẩy) = `groupId : capacity : SB : BB : minAmount : totalPlayers : isHot(1/0)`. 🔴 `minAmount` **phải** là một trong 8 giá trị của
`RANK_GROUP` / `HOT_TABLE_SKIN` — `4000, 8000, 16000, 32000, 160000, 320000, 800000, 1600000` (GD:185-194; CFG:327-336) — vì ảnh nền và skin
hoạt cảnh nhóm tra theo đúng số đó (AM:76-87; TGI `setupRoom`); số khác ⇒ ảnh mặc định, skin `undefined`. `capacity` ∈ {2, 4}.
`groupId` không được chứa `:` hay `,`.

## 7. Vòng đời ván và đồng hồ

```
0 wse (chờ ≥ 2 người) → 1 ise (mù) → 3 dpse (chia) → 4 pse (lượt: tất tay / bỏ) ─┬→ 5 sse (lật + trả dư) → 6 sre (5 lá + tỉ lệ) → 7 fsr → 8 cse → 1 | 0
                                                                                  └→ 5 sse (chỉ trả dư, không lật) ───────────────→ 7 fsr → 8 cse → 1 | 0
```
- **Một vòng duy nhất trước flop** (chỉ có `PRE_FLOP`), rồi lật **cả 5 lá trong một khung pha 6** (client tự diễn flop → turn → river với
  tỉ lệ cập nhật từng bước, SR) [TỰ ĐỌC]. Không có vòng cược sau flop.
- Hằng `TIME_STATE` (GD:52-59: INIT 2, DEAL 1,1, PRE_FLOP 14, SHOW_DOWN 2, SHOW_RESULT 7, FINISH 5, CONFIRM 3 — giây) **không được client
  dùng ở đâu** (grep) — đồng hồ do server quyết qua `cs` / `cp`.
- Pha 8 **CONFIRM**: cửa sổ giữa hai ván — client làm mới popup rút tiền (CONF `onLoad`), nhận `paco` (tự rút), rời pha thì dọn bàn
  (CONF `onExitState` ⇒ `clearUI`) [TỰ ĐỌC].
- Hoạt cảnh tối thiểu (từ hằng CFG): chia ≈ 0,05 × số lá × 2 + 0,4 s; mù 0,5 s; lật (pha 5) ≈ 1,5 s; pha 6 ≈ 5,7 s (flop 1,5 + 3 × cập
  nhật + turn/river 0,4 mỗi lá); pha 7 xem §6.4.

## 8. 🔴 Lá úp — client đọc gì, server không được gửi gì

| Ô | Ai được nhận lá thật | Khi nào |
|---|---|---|
| `mhc` | **chỉ chính ghế đó** (socket của người ngồi ghế) | từ pha 3 |
| `ohc` lá của người khác | mọi người ở bàn | **chỉ** người còn bài (tất tay) từ pha 5; trước đó `"-1|-1"`; người bỏ bài **không bao giờ** lật; thắng vì mọi người bỏ ⇒ **không lật** |
| `cc` (5 lá chung) | mọi người | **chỉ** từ pha 6 (đúng khi ≥ 2 người tất tay) |
| `winRate` trong `mhc` lúc chia | chính ghế đó | tính **chỉ từ 2 lá của mình** (so với bài ngẫu nhiên) |
| `winRate` trong `ohc` pha 5, `crp/crt/crr` | mọi người | tính từ bài **đã lật**; `crp/crt/crr` đi cùng `cc` trong khung pha 6 |
| `cw`, `cl`, `wpd` | mọi người | pha 7 |

Client tự ẩn lá `"-1"` (GDR:770) và **mọi** lá có mã thật đều được vẽ ⇒ lá úp chỉ an toàn nếu **mã thật không bao giờ lên dây** trước mốc.
Kênh `presence-*` không bao giờ mang lá hay tỉ lệ.

## 9. Tiền ở bàn: ví bàn, rút, tự rút

- **Ví bàn (`stack`)** tách khỏi ví chính: `ps[3]`, `pai[3]`, `ra`, `mwa/pwa`, `pcod` đều là `stack` (GW) [TỰ ĐỌC]; tiền vào bàn không do client
  gửi (§4) ⇒ server quyết số tiền khi ngồi.
- **Rút tay** (GDR:938-956) [TỰ ĐỌC]: `cashAmount = stack − 8 × BB` (phần rút được tối đa); thanh trượt tối thiểu 1 % (COC:61, 118-131);
  chỉ khi `ac` có `12` (`CAST_OUT`) **và** `cashAmount > 0`; không có `12` ⇒ toast "Không thể rút tiền khi đang chơi!".
- **Tự rút** (ACO:113-153; PCOP nhãn `8 … 16`) [TỰ ĐỌC]: ngưỡng = **BB × 8 … BB × 16** ("Tự động rút khi tiền lớn hơn"); `acod` lưu trạng thái.
- Ví dụ trong ảnh (IMG3) [ẢNH]: Blinds 250/500, tiền trong bàn 7.801 ⇒ tối đa 3.8K (= 7.801 − 8 × 500), tối thiểu 38 (1 %) — **khớp mã**.
  (Thang tự rút trong ảnh 16K–32K không khớp mã 8–16 BB — ảnh cũ; mã thắng.)
- Mã lỗi gợi ý server cũ **tự nạp thêm** (`ERROR_RESERVE_TOP_UP_FAILED 0045`, `ERROR_WONG_MIN_TOP_UP_AMOUNT 0043` ⇒ hộp "không đủ tiền để
  chơi", DIR:156-160) và sự kiện `PLAYER_AUTO_TOP_UP` (bộ xử lý rỗng, GDR:430-432) [TỰ ĐỌC] ⇒ cách nạp thêm là [ĐỀ XUẤT] (`THIET-KE` §4, Q4).

## 10. REST (gốc `API_URL` = `/cc30/`, kèm token — như HX §10)

| Đường | Tham số | Trả | Nguồn |
|---|---|---|---|
| `history/getPokerHandSummary` (bàn: nút lịch sử trong bàn) | `gameId: "7985", tableId, size: 1, curPage` | `{data: {curPage, totalPage, resultList: [{blind: "SB/BB", capacity, gameNum, endTime, communityCards: [..], detailLogs: [{name, avatar, slotType: "SB"/"BB"/"D"/"BTN"/0, lastAction, totalWinloss, handCards: [..], highlightCards: [..], strength, joinShowdown, isCu}]}]}}` — một ván mỗi trang | CFG:104-114; PGH:197-367; GHI:99-181 [TỰ ĐỌC] |
| `history/getPokerHandSummary` (sảnh: lịch sử của mình) | `gameId: "7985", size: 1, curPage` (lần đầu `0`) | như trên + `count`; `totalPage ≤ 100` | PH:128-164 [TỰ ĐỌC; dạng `resultList[0]` đọc qua `HistoryItem7985`] |

Lá trong `handCards` / `communityCards` / `highlightCards` là **số** cùng mã §2; `strength` theo §2 khi `joinShowdown`, không thì client ghi
"Thắng" (`totalWinloss > 0` hoặc `lastAction` `"NONE"`) hay "Bỏ Bài" (PGH:363-367) [TỰ ĐỌC].

## 11. Luật (ảnh luật IMG1–3) [ẢNH]

- Mỗi ván chia 2 lá mỗi người; người chơi **chỉ có hai lựa chọn: Tất tay hoặc Bỏ bài**; khi có người tất tay, người sau phải tất tay hoặc bỏ.
- Bỏ bài: mất số chip đã đặt (mù) và không còn cơ hội thắng.
- ≥ 2 người tất tay ⇒ chia tiếp 5 lá chung theo luật Poker; so 5 lá tốt nhất trong 7; mạnh nhất thắng **tất cả**.
- Thứ hạng: Thùng phá sảnh chúa > Thùng phá sảnh > Tứ quý > Cù lũ > Thùng > Sảnh > Sám cô > Thú > Đôi > Bài cao; A-2-3-4-5 là sảnh thấp
  nhất; cùng hạng thì so tiếp như Hold'em; **không phân được ⇒ Hoà** (chất không xếp hạng). Trùng R14 của họ Poker (`THIET-KE-POKER.md` §3).
- Rút tiền: "Số tiền tối thiểu / tối đa có thể rút", "Tự động rút khi tiền lớn hơn" (§9).

## 12. Trả lời các câu của đề bài

| Câu | Trả lời từ mã |
|---|---|
| AOF chỉ một vòng trước flop rồi lật 5 lá? | **Đúng.** Chỉ có pha `PRE_FLOP` (4); hành động duy nhất `ALL_IN` / `FOLD` (GD:73-108); 5 lá đến cùng một khung pha 6 (GW:1049-1084) |
| Mức mù, tiền vào bàn (BlindTableInfo)? | BTI chỉ **hiện** `"Blinds: SB/BB"` và số ván từ `ti` / `gn`; mức thật do server gửi trong `tg` (sảnh) và `ti` (bàn). Giá trị `minAmount` bị khoá vào 8 số (§6.6); ảnh luật cho ví dụ 250/500 với "giữ lại 8 BB" ⇒ đề xuất mù = `minAmount / 16 : minAmount / 8` (`THIET-KE` §4) |
| MultiSeatController: một người nhiều ghế hay nhiều bàn? | **Không phải cả hai** — chỉ đặt vị trí chip cược và nút người chia theo vị trí ghế trên bàn (MSC:20-125) |
| PlayerWinRate do server gửi hay client tự tính? | **Server gửi** (`winRate`, `typeRate`, `lightFocus` trong `mhc`/`ohc`/`crp`/`crt`/`crr`); client chỉ hiện (PWR) |
| Nặn bài (SqueezedDealCardPreFlopState)? | **Chỉ phía client**: nút bật/tắt (áp ván sau); khi bật, pha 3/4 đi qua trạng thái 100; thời gian nặn 5 s (hành động trước) / 7 s (sau) theo `sat` (GDR:353-371, 498-501; SQZ) |
| Confirm là gì? | Pha 8 `cse`: cửa sổ giữa hai ván để rút tiền / áp tự rút (`paco`), rồi dọn bàn (CONF) |
| Danh sách bàn, "chơi ngay"? | Sảnh liệt kê **nhóm bàn** (`tg`: mức × cỡ 2/4), không liệt kê từng bàn; bấm nhóm ⇒ `client-join-table-request {tableGroupId}`; "Chơi ngay" ⇒ `client-quick-join-table-request {}` ⇒ `qjt`. Server chọn bàn cụ thể |

## 13. Đừng nhầm
- `ACTION_TYPE` và `ACTION_ORDER_TYPE` **ngược số** (5/6) — phân loại theo tên sự kiện (§4).
- `pi` có ô `env` ở chỉ số 4, `ps` thì không (§6.2); `psi` đặt ghế **trước** tiền (§6.2).
- Khung pha là sự kiện **`wse`/`ise`/`dpse`/`pse`/`sse`/`sre`/`fsr`/`cse`**, không phải `state-updated` (§5.4); ô phiên bản là **`version`**.
- `pwa` nối bằng `;`, mọi danh sách khác bằng `,` (§6.4).
- Bảng mua chip có mã nhưng không bao giờ mở (§4) — không cài lệnh mua chip.
- `minAmount` sai một số là sảnh mất ảnh nền (§6.6).
- Mã lá **khác** `Games.Poker.Card` (§2).
