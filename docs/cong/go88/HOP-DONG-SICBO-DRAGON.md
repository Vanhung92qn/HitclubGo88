# Hợp đồng — Sicbo Dragon (`ktek_rng_3998`, mã chuẩn **2407**)

Bản Ktek "Sicbo Rồng" của hai cổng Hitclub và Go88. Đây là **game bàn đông người đầu tiên** trên cửa cc30 khoá dài;
phần khung dùng chung đã ở `Platform.Protocol/Cc30/KtekTableWire.cs`. 🔴 Chỉ bundle 3998 và Xì Dách 7994 nói khoá dài:
Baccarat 3997, Sicbo Super 3932 và Rồng Hổ 3919 nói **tên ngắn** (`Cc30Wire`) — bằng chứng ở `KHAO-SAT-KTEK.md` §4.
Nên phiếu 43 và 50 dùng lại *phần bàn đông người* của chat này, không dùng lại các tên cửa ở đây.

Mọi dòng dưới đây đọc từ mã client, dẫn `file:dòng` tính từ `Client/hitclub/assets/`. Chữ viết tắt:

| Tắt | Tệp |
|---|---|
| `GS` | `scripts/T412/gameState3998.js` — máy trạng thái mạng |
| `CFG` | `scripts/T410/Config3998.js` — tên cửa, trần, mã lỗi, chat |
| `DIR` | `subgames/ktek_rng_3998/scripts/T410/Director3998.js` |
| `LAY` | `subgames/ktek_rng_3998/scripts/T410/Layout3998.js` |
| `GL` | `subgames/ktek_rng_3998/scripts/T411/GameLayer3998.js` |
| `PH` | `subgames/ktek_rng_3998/scripts/T409/playerHolder3998.js` |
| `TMR` | `subgames/ktek_rng_3998/scripts/T409/timer3998.js` |
| `RV` | `subgames/ktek_rng_3998/scripts/T413/RoomView3998.js` |
| `RC` | `subgames/ktek_rng_3998/scripts/T413/RoomContainer3998.js` |
| `HP` | `subgames/ktek_rng_3998/scripts/T413/HistoryPopup3998.js` |
| `MD5` | `subgames/ktek_rng_3998/scripts/T201/BTMD5.js` |
| `HPC` | `subgames/ktek_rng_3998/scripts/T414/HelpPopupController3998.js` |
| `BGM` | `scripts/T412/betting-gate-manager-3998.js` |

---

## 1. Game, bundle, cảnh

| | |
|---|---|
| Mã chuẩn (cột `game_id`, sổ cái, admin) | **2407** = 2000 + 407 (`docs/cong/README.md` §5) |
| `serviceId` trên dây | **`"3998"`** (`CFG:8`, `GAME_ID`) — mọi lệnh mang nó, mọi khung của game mang nó ở `sid` |
| Bundle | `subgames/ktek_rng_3998`, cảnh `R3998` |
| `gameId` của REST lịch sử | `"ktrng_3998"` (`DIR:1226`, `RV:180`) |
| Họ game | `Games.Sicbo` — **cùng 52 cửa, cùng thứ tự** với Sicbo Tài Phú 407 (`Gate.cs:68-110` khớp từng dòng với `CFG.MAP_GATE_NAME`) |

Bản Live của họ (`Games.Sicbo/Live`) đang chạy thật và **không liên quan** tới bản này.

---

## 2. Sảnh nhiều bàn

🔴 Sửa `KHAO-SAT-KTEK.md` §4: Dragon **không phải một bàn**. Nó có sảnh, và sảnh có danh sách bàn.

Phòng (khung dưới `data["3998"]`) mang hai chuỗi, mỗi dòng một bàn, các dòng ngăn bằng `,` (`DIR:1054-1091`):

```
tlc = "<tableId>:<mức cược>:<trần>:<số ghế>:<đang ngồi>,…"   bàn công khai  (isPrivate = false)
tl  = "<tableId>:<mức cược>:<trần>:<số ghế>:<đang ngồi>,…"   bàn mật khẩu   (isPrivate = true)
```

- Sảnh gộp hai danh sách rồi sắp xếp theo **mức cược / trần / đang ngồi**, ba nút sắp xếp (`RC:80-117`).
- 🔴 Dòng bàn **công khai** hiện khác bàn mật khẩu (`RoomItem3998.js:38-56, 58-72`):
  - `mức cược` **không được hiện** cho bàn công khai (`lblBetAmount.string = isPrivate ? … : ""`); chỉ `trần` hiện,
    nên các bàn công khai phân biệt nhau bằng **trần**, không bằng mức cược.
  - Số người hiện là `đang ngồi` trần trụi (bàn mật khẩu mới hiện `đang ngồi/số ghế`), và thanh đầy tính theo
    `min(đang ngồi / 100, 0,95)` — **không theo số ghế**. Tức bàn công khai là một **phòng đông người đo theo 100**,
    `số ghế` chỉ có nghĩa với bàn mật khẩu.
- **Server này không mở bàn mật khẩu**: `tl` để trống. Lý do ở §11.
- Bấm một dòng ⇒ `client-join-table-with-id-request` với chính `tableId` đó (`RC` dựng `RoomItem3998`, `RoomItem3998.js:54` bắn `JOIN_TABLE_WITH_ID`).
- Nút "Vào nhanh" ⇒ `client-quick-join-table-request` (`RV:150-153`).
- `tableId` do server đặt; khuôn dùng chung của Ktek là `"<serviceId>T<6 chữ số>"` (`KtekTableWire.TableId`), vd. `3998T000001`.
  Khuôn này giữ mã bàn tách khỏi `eui` (toàn chữ số) và khỏi `serviceId` — ba thứ dùng CHUNG một không gian khoá
  trong khung vào game (`GS:350-352`).

**Ghế hiện ra khác số người ở bàn.** `Center.prefab` có `user1`…`user6` cộng `myPlayer` ⇒ bàn **hiện** 6 người khác
cộng mình. Những người còn lại là "đứng": `GL:402-407` hiện `cps − số dòng ps`. Vậy `ps` là danh sách người được hiện
(tối đa 6 người khác), `cps` là cả phòng.

---

## 3. Ba hình dạng khung — sai một cái là hỏng im lặng

Cửa cc30, phong bì `Cc30Envelope` (`{id, da:{ev, ch, svt, sid, eid, da}, v}`). Phần `da.da` có **ba** hình dạng khác nhau:

| Khung | Hình dạng | Bằng chứng |
|---|---|---|
| `state-updated` | **LỒNG**: `data[khoá].data` | `GS:423` (phòng), `GS:546` (người chơi), `GS:766` (bàn) — đọc thẳng, không có đường lui |
| `client-join-game-result` | **PHẲNG**: `data[khoá]` | `GS:348-379` |
| `client-join-table-result` | **PHẲNG** | `GS:1092-1108` |
| `multi-state-pushed` | **PHẲNG** | `GS:832-867` |

`da.ch` (`channelType`) chia khung `state-updated`:

| `ch` | Khoá | Thân | Đọc ở |
|---|---|---|---|
| `presence` (ở sảnh) | `serviceId` | phòng | `GS:422-426` |
| `presence` (ở bàn) | `tableId` | bàn | `GS:762-800` |
| `private` | `serviceId` | người chơi | `GS:545-558` |

🔴 Trong pha **cược** (`cs == 1`), khung `presence` KHÔNG được đọc thân: `GS:541-544` chỉ phát lại `tableState` đã nhớ.
Bàn vẫn phải được đẩy — bộ xử lý ở `GS:762-800` đã nhận nó trước đó — nhưng đừng trông chờ pha cược đọc thân.

🔴 Khung của chính người chơi gọi bàn bằng **`tbId`** trong trả lời `glt` (`GS:837-838`) nhưng bằng
**`extendData.tableId`** trong lúc vào game (`GS:350-352`). Viết cả hai.

### 3.1 Phiên bản — khung cũ bị bỏ

- Bàn: nhận khi `version > tableState.version` (`GS:767`, **lớn hơn hẳn**).
- Người chơi qua `state-updated`: bỏ khi `playerState.version >= version` (`GS:550-552`), tức cũng cần **lớn hơn hẳn**.
- Qua `multi-state-pushed`: nhận khi `version >= playerState.version` (`GS:839`, **lớn hơn hoặc bằng**).

Nên mỗi khung bàn và mỗi khung người chơi đếm `version` riêng, tăng đều.

### 3.2 Đồng hồ

`startClock(nt, svt, …, st, clt)` (`GL:180,183,212,230` → `TMR:74-95`):

- `st` — mốc **bắt đầu** pha, mili giây giờ server.
- `nt` — mốc **kết thúc** pha, mili giây giờ server.
- `svt` — "bây giờ" của server, lấy từ `da.svt` của phong bì.
- `clt` — `Date.now()` của client, client tự đặt.

`TMR:83` lấy độ dài pha là `(nt − st) / 1000`, `TMR:81` lấy phần đã trôi là `svt − st`. Vậy ba mốc phải nhất quán:
`st ≤ svt ≤ nt`.

Client tự hỏi lại khi quá hạn: `GS:562` đặt `localEndBettingAt = nt − svt + Date.now()`, và `_waitForSwitchTableState`
chờ `nt − svt + 1000 ms`, tối thiểu 1000 ms, rồi gửi `glt`.

### 3.3 Tiền trên dây

🔴 **Phần trăm, không phải xu** ở ba chỗ, và **xu nguyên** ở ba chỗ khác. Trong CÙNG một game.

| Ô | Hệ | Bằng chứng |
|---|---|---|
| `bds` (cược của bàn, và của mình) | ×100 | `GS:1291`, `GL:367` (`100 * Number(...)`), `DIR:348` |
| `brs` (thưởng từng cửa của mình) | ÷100 | `GL` hiệu ứng thưởng |
| `pwrs` (thưởng từng người) | ÷100 | `GS:1609-1620` ghép `eui + ":" + wam/100` |
| `wam` (thưởng của mình) | **xu nguyên** | `GL:244-245` đưa thẳng vào `bigWinAmount` |
| `ps` (ví từng người) | **xu nguyên** | `PH`, `Number(n[2])` |
| `mn` (ví của mình) | **xu nguyên** | `GS:365` |

Hệ số 100 là của **bản này**, không phải của tầng cc30 (Bầu Cua Mini 5998 không chia 100 ở đâu cả).

Trần của dây: mọi số ≤ 2^53 − 1 (`CLAUDE.md` §3.2 điều 13).

---

## 4. Lệnh client gửi

| Lệnh | Thân | Trả lời |
|---|---|---|
| `client-join-game-request` | `{serviceId, token, delay:0}` | `client-join-game-result` hoặc `join-game-denied` (`GS:334-396`) |
| `glt` | `{token, serviceId}` | `multi-state-pushed` (`GS:925-954`); chờ 5 s (`GS:325-327`) |
| `client-join-table-with-id-request` | `{serviceId, tableId, token, delay:0}` | `client-join-table-result` hoặc `error-pushed` (`GS:976-990`) |
| `client-quick-join-table-request` | `{serviceId, token, delay:0}` | như trên (`GS:1137-1152`) |
| `client-leave-table-request` | `{serviceId, token, delay:0}` | `client-leave-table-result` |
| `client-betting-request` | §5 | `state-updated` riêng (`private`) hoặc `error-pushed` |
| `chat-message`, `get-chat-history` | §9 | `chat-message`, `chat-history`, `chat-outdate` |

Chờ khung khác `glt` là 10 s (`GS:328`). Một lệnh cùng lúc: `new CommandManager(serviceId, 1)` (`GS:55`) — khác
Bầu Cua Mini 5998 (2). Quá hạn ⇒ client vào Panic Mode rồi gửi `glt`.

---

## 5. Đặt cược

```json
{ "serviceId": "3998", "bettingDetails": [ { "type": <cửa>, "betAmount": <tổng × 100> } ], "token": "…", "skin": …, "gn": <ván> }
```

🔴 **`betAmount` là TỔNG trên cửa cả ván, không phải phần cộng thêm.** `BGM.getTotalAmountProcessing` cộng cả chip đã
xác nhận lẫn chip đang chờ rồi gửi tổng. Ngữ nghĩa này đúng bằng `Games.Sicbo/BetAdmission` đang chạy cho 407 —
dùng lại nguyên, không sửa. (Bầu Cua Mini 5998 thì ngược lại: delta.)

Không có `idx`, không có `remains`.

Khi lệnh hỏng, client **trả chip về tay người chơi** chỉ với các mã ở §8; mã khác thì chip nằm lại trên bàn.

---

## 6. Khung bàn

| Ô | Nghĩa | Bằng chứng |
|---|---|---|
| `tableId` | mã bàn | `LAY:82` |
| `version` | §3.1 | `GS:767` |
| `gn` | số ván | `DIR:391` |
| `cs` | pha: `0` mở bàn → `1` cược → `2` hết cược → `3` kết quả → `4` xong → `0` | `GS` bảng `S`, `DIR:391-410` |
| `st`, `nt`, `svt`, `clt` | đồng hồ, §3.2 | `TMR:74-95` |
| `ps` | người ĐANG NGỒI: `"tên:avatar:ví:eui,…"`, ví là **xu nguyên** | `PH` |
| `cps` | TỔNG người ở bàn; số người đứng hiện ra là `cps − số dòng ps` | `GL:402-407` |
| `bds` | cược của bàn từng cửa: `"cửa:tiền,…"`, tiền **×100** | `GL:356-372` |
| `le` | việc vừa xảy ra, §6.1 | `DIR:393` |
| `tw` | người cược nhiều nhất từng cửa: `"cửa:tên,…"` | `GL:374-390` |
| `dr` | kết quả: `"d1,d2,d3:tổng:loại"` — loại `3` Tài, `4` Xỉu, `11` Bão (`CFG.TYPE_RESULT`) | `GL:218`, `GL:231-236` |
| `rh` | soi cầu: `"<lịch sử>;<kết quả MỚI NHẤT ĐÃ HIỆN>"` — nửa sau là `dr` của ván trước cho tới khi ván này ra kết quả, vì **người vào giữa ván chỉ đọc nửa đó** (`GL:551-559` lấy `split(";")[1]` rồi in "tổng / loại"). Bàn chưa hiện ván nào thì **không gửi `rh`**: chuỗi cụt `"…;"` làm client in "UNDEFINED / UNDEFINED" | `DIR:783`, `DIR:799`, `GL:551-559`, `BottomResultPanel3998.js:27-32` |
| `gwrs` | cửa thắng: `"cửa:…,"` | `GL:237-239` |
| `mxa` | trần mỗi cửa: `"cửa:trần,…"` → sự kiện `UPDATE_MAX_BET` | `DIR:414-419`, `HPC:38` |
| `gr` | tỉ lệ trả mỗi cửa: `"cửa:a:b,…"`, hiện ra "a:b" → `UPDATE_GATE_RATE` | `DIR:420-426`, `HPC:39` |
| `er` | tỉ lệ cược một mặt: ba chuỗi `"số viên:a:b"` | `DIR:427-433` |
| `pov` | phiên bản bảng trả | `DIR:434-437` |
| `rob` | bộ chip: chuỗi mệnh giá ngăn bằng `,` | `GL:75-76` |
| `ek` | `1` ⇒ bật MD5 | `DIR:357`, `GL:149` |
| `md5`, `key`, `keyR` | §7 | `DIR:1195-1221` |

`gmt` có trong khung gốc nhưng **không component nào của 3998 đọc nó** (grep cả bundle): bỏ.

### 6.1 `le` — việc vừa xảy ra

- `le.lbds` — **mảng các đối tượng** `[{"<eui>": "<bds của người đó>"}, …]`: chip mới của người khác, để chạy hiệu ứng
  (`GL:450-473`, `LAY:156-161`). Chỉ cần trong pha cược.
- `le.dr` — kết quả, dùng thay `dr` ở pha xong (`GL:231`).
- 🔴 `le.jps` và `le.lps` (ai vào, ai rời) **server không cần gửi**: `GS:769-795` **xoá** hai ô đó rồi tự tính lại bằng
  cách so `ps` với danh sách `eui` nó nhớ. Server chỉ cần gửi `ps` đầy đủ mỗi lần.

---

## 7. MD5 — chỗ soát kỹ nhất

### 7.1 Client chỉ HIỆN, không kiểm

`MD5:133-197` không băm gì cả: nó đặt nhãn `labelMd5` = `md5` trước ván, rồi khi lộ thì `labelResultKey` = `keyR`,
`labelKey` = `key`, và nút Chép cho ra **`keyR + key` nối liền, không dấu nào ở giữa** (`MD5:180`).
Người chơi tự dán vào md5hashgenerator.com mà so.

### 7.2 Khuôn của bản gốc, đọc từ prefab

`_frompack/Center.prefab` còn nguyên chuỗi mẫu của nhà phát hành cũ:

| Nhãn | Chuỗi mẫu | Dài |
|---|---|---|
| `resultInfo` (= `labelResultKey`, nhận `keyR`) | `[5-3-6]` | **7** |
| `matchingInfoKey` (= `labelKey`, nhận `key`) | `:1633Ng_#FSJQsgQ*` | |

Và popup lịch sử xác nhận con số 7: nó nhận **MỘT** ô `key` rồi cắt `key.slice(0, 7)` làm phần kết quả,
`key.slice(7)` làm phần khoá, nút Chép cho cả chuỗi (`HP:551-559`).

Vậy bản gốc băm chuỗi `"[d1-d2-d3]" + "<dấu>" + "<khoá>"`, bảy ký tự đầu là xúc xắc trong ngoặc vuông.

### 7.3 Bản này

Giữ nguyên cam kết của **họ game** — `md5 = md5(key_r || '|' || result_key)`, ràng buộc ở
`V554_sicbo_non_binding_commit.sql:47` trên bảng `game.sicbo_round` dùng chung — và chọn `key_r` sao cho client hiện
đúng:

```
key_r      = "[d1-d2-d3]"                 (7 ký tự, xúc xắc bốc lúc MỞ ván)
dây: keyR  = key_r
dây: key   = "|" + result_key
nút Chép   = keyR + key = "[d1-d2-d3]|<result_key>"   ⟵ đúng chuỗi đã băm
REST:  key = "[d1-d2-d3]|<result_key>"    ⟹ slice(0,7) = "[d1-d2-d3]", slice(7) = "|<result_key>"
```

Không thêm cột, không thêm hàm băm, không đổi ràng buộc của họ. Khác bản gốc đúng một ký tự ngăn (`|` thay `:`),
mà client **không đọc** ký tự đó — nó chỉ hiện và chép.

### 7.4 Cam kết RÀNG BUỘC, và chuyện đó nghĩa là gì

Chủ dự án đã **thu hồi V554 ngày 2026-12-10**: cam kết của Sicbo là **ràng buộc** — `key_r` là xúc xắc bốc lúc mở ván,
nên MD5 **mã hoá kết quả** (`RoundDraw.cs:7-16`). Hệ quả, nguyên văn cho bản này:

- MD5 công bố **trước khi mở cược** và **không bao giờ đổi** cho tới lúc lộ — kể cả khi admin đã đặt kết quả hoặc
  auto thua đang bật. Cột `key_r`, `result_key`, `md5` bị trigger của V554 khoá: một chuyển trạng thái không được
  sửa chúng (`V554…sql:78-80`).
- Một ván bị lái ở lúc chốt (`CloseLevers`) giữ trong `key_r` bộ xúc xắc nó đã cam kết, còn bàn hiện kết quả đã lái
  ⇒ người chơi băm lại sẽ thấy **không khớp**. Lái là **phát hiện được, theo thiết kế** — đánh đổi hợp lệ của sandbox
  xu ảo (`docs/TINH-NANG-CHO-PHEP.md`), đúng như 407 đang chạy.
- Không có gì được bốc **sau** lúc mở ván, nên không ai chọn được gì sau khi đã nhìn thấy tiền cược.

Bản Super 3407 có khuôn MD5 **thứ ba** (`subgames/ktek_rng_3932/scripts/T445/MD53932.js:125-158`: `keyR` được **chèn
vào giữa** `key` ở vị trí `keyI`, chuỗi lộ ra là `key[0..keyI) + keyR + key[keyI..)`). Chốt khuôn đó ở gói 2, không
đoán trước ở đây.

---

## 8. Mã lỗi

`error-pushed` là mảng, client đọc **phần tử CUỐI** (`GS:742-761`); `commandId` tách bằng `";"` nên một lỗi trả lời
được nhiều lệnh.

| Mã | Nghĩa | Client làm gì |
|---|---|---|
| `0031` | lệnh cược hỏng | trả chip về tay |
| `W2001`, `W2004`, `W2008`, `W2408`, `W2500`, `W29999` | các lỗi cược | trả chip về tay |
| `0027`, `""` (rỗng) | rời bàn | bỏ hai kênh, báo lỗi ra ngoài (`GS:746-750`) |
| `0099` | bảo trì | vào Die Mode |
| `0033`, `0100` | đăng nhập đi chỗ khác | báo rồi thoát game |

🔴 Mã **rỗng** là một mã thật ở bản này (`GS:746`), không phải thiếu dữ liệu.

---

## 9. Chat

| | |
|---|---|
| `serviceId` của lệnh chat | `"chat-service"` (`Cc30Wire.ChatServiceId`) |
| `chatServiceId` | `"3998"` |
| `groupId` | `tableId` |
| Giữ lại | 40 dòng (`CFG.LIMIT_CHAT_HISTORY`) |
| Giãn cách | 5 s một dòng (`CFG.CHAT_DELAY_IN_SECONDS`) |
| Ví tối thiểu để chat | 50.000 xu (`CFG.LIMIT_CHAT_MONEY`) |
| Biểu cảm | 12 (`CFG.TOTAL_SMILEY`) — **khác** 30 của cc30 Sunwin |
| Dòng của nhà | sự kiện `"1"` (`GS:1472-1486`) |

---

## 10. REST

Năm đường, tìm bằng `grep -rn "url:"` cả bundle:

| Đường | Dùng ở | Tham số |
|---|---|---|
| `history/getUserHistory` | lịch sử của chính người chơi | `{gameId:"ktrng_3998", size, curPage}` (`DIR:1223-1230`, `RV:177-189`, `HP:296`) |
| `history/getLastResult` | soi cầu lúc mở cảnh và ở bảng thống kê | `GL:499`, `StatisticPanel3998.js:310` |
| `action/3998/getTopWinnersInfo` | bảng xếp hạng | `RV:207`, `TopWinners3998.js:146` |
| `action/3998/getTablePlayers` | popup "danh sách người chơi" ở bàn | `ListUserPopupController3998.js:61, 95` |
| `history/update-settings` | tắt/bật lưu lịch sử của chính người chơi | `HistorySetting3998.js:120` |

Lịch sử trả `key` là **một chuỗi** (§7.3), không tách `keyR`/`key`.

🔴 **`history/getLastResult` KHÔNG mang token.** Client gọi nó bằng `serviceRest.get`, hàm này không đặt header
`Authorization` (`T256/serviceRest.js:50-67`), và cả hai chỗ gọi của bundle đều đi qua đó (`GL:497-508`,
`StatisticPanel3998.js:304-319`). Bốn đường kia có token thật (`getWithHeader` / `postWithHeader`). Cửa cc30 vì vậy phải
trả lời đường này **không cần phiên** (`Cc30Rest.PublicAsync`: không header thì không phiên, có header thì vẫn xác thực và
token chết vẫn `401`) — dữ liệu là kết quả công khai của bàn, đúng thứ mọi client ở bàn được bắn qua socket. Bọc nó bằng
`AuthenticatedAsync` ⇒ `401` ⇒ client chạy `callbackErr` ⇒ **popup thống kê không bao giờ mở**, chỉ hiện toast lỗi. Đường
này dùng chung cho mọi bundle Ktek (`ICc30History`), nên Bầu Cua Mini 5998 cũng vậy.

🔴 **Việc triển khai**: `deploy/portal/Caddyfile:254` (`@genbKtekRest`) hôm nay cho qua `/auth/token/login`,
`/history/getUserHistory`, `/action/7994/*` và bốn đường của slot. Dragon cần thêm **`/action/3998/*`**,
**`/history/getLastResult`** và **`/history/update-settings`**. Thiếu ⇒ bốn popup kia im lặng không có dữ liệu,
và yêu cầu bị chặn **không hiện trong nhật ký mạng** (`CLAUDE.md` §4).

---

## 11. Thứ KHÔNG phải làm — nút chết trong cảnh này

| Thứ | Vì sao chết | Bằng chứng |
|---|---|---|
| `client-create-table-request` | nút "Tạo bàn" chỉ `cc.log`, không bắn sự kiện nào | `RV:147-149` |
| `client-join-table-with-password-request` | sự kiện `JOIN_TABLE_WITH_PASSWORD` chỉ được **đăng ký**, không component nào **bắn** | `DIR:64`; grep cả bundle |
| `CREATE_TABLE_WITH_PASSWORD` | như trên | `DIR:65` |
| `client-join-table-request` (phòng + nhóm bàn) | `JOIN_TABLE` chỉ được đăng ký; dòng bàn bắn `JOIN_TABLE_WITH_ID` | `DIR:61`, `RoomItem3998.js:54` |
| `tl` (bàn mật khẩu) | không có đường nào tạo bàn mật khẩu | §2 |
| `gmt` trên khung bàn | không component nào đọc | grep cả bundle |
| Hũ / cược thưởng cửa | bundle 3998 **không có** `lbn`/`bonus` nào (grep ra 0); Super 3932 thì có (`T442/GateBonus3932.js`) | ⇒ `BonusOdds.Never` |

Tên lệnh của những thứ chết vẫn giữ trong `KtekTableWire` cho game nào dùng tới (`docs/cong/go88/KHAO-SAT-KTEK.md` §4).

---

## 12. Lead đã chốt (2026-12-27)

| Mã | Câu | Chốt |
|---|---|---|
| L-D1 | Bao nhiêu bàn công khai, và trần nào? Bàn công khai phân biệt nhau bằng **trần** (§2), không bằng mức cược. `CFG.BETTING_VALUE` là `{min: 1.000, max: 1.000.000.000}`, `CFG.CHIPS.rob` có 10 mệnh giá 1.000 → 50.000.000. | **Một bàn công khai**, mức cược tối thiểu 1.000, trần `GateLimits.Dragon` — của riêng bản này, đọc từ popup luật của chính bundle (`HelpPopup.prefab`): bằng **một phần năm**
trần Tài Phú ở mọi dòng (Tài/Xỉu/Chẵn/Lẻ 200.000.000…). `tl` (bàn mật khẩu) để trống. Số người ngồi và số người đứng đi theo khách ảo của game. |
| L-D2 | Khuôn MD5 của Super 3407 (§7.4) — `keyR` chèn giữa `key` ở vị trí `keyI`. | Chốt ở gói 2, không đoán trước ở đây. |
| L-D3 | Cam kết ràng buộc ⇒ ván bị lái không khớp khi băm lại (§7.4). | Giữ nguyên, giống 407 và Tài Xỉu MD5 đang chạy; không hỏi chủ. Trang admin phải ghi rõ câu đó **cạnh nút đặt kết quả**, như `apps/admin/src/pages/TaiXiuMd5.tsx:31`. |
| L-D4 | Ba đường REST thiếu ở `@genbKtekRest` (§10). | Chat này tự thêm vào `deploy/portal/Caddyfile` trong gói của mình, **kèm bài test canh tệp đó**. Lead không sửa tay lúc deploy. |
