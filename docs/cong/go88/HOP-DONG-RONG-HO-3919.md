# Hợp đồng — Rồng Hổ (`ktek_rng_3919`, mã chuẩn **2507**)

Bản Ktek "Rồng Hổ" của hai cổng Hitclub và Go88. Game bàn đông người thứ hai của nhóm Ktek sau Sicbo Dragon 2407, nhưng
🔴 **nói tên ngắn** (`Platform.Protocol/Cc30/Cc30Wire.cs`), **không** dùng khoá dài `KtekTableWire` của 3998/7994 — bằng chứng
ở §3.1. Phần bàn đông người (ghế, khách, danh sách người, chat) dùng lại `Cc30Table` của phiếu 37.

Bản Live của họ (`Games.RongHo/Live`, gid 320) và bản Dual 507 (host đã gỡ ở gói dọn 2E) **không liên quan** tới bản này:
19 cửa ở đây khác hẳn 7 cửa của 507 (`Games.RongHo/Gate.cs:8-29`).

Mọi dòng dưới đây đọc từ mã client, dẫn `file:dòng` tính từ `Client/hitclub/assets/`. Hai cổng trùng từng byte ở bundle Ktek
(`KHAO-SAT-KTEK.md` §1), nên chỉ dẫn một đường dẫn.

| Tắt | Tệp |
|---|---|
| `GD` | `scripts/T367/GameDefine3919.js` — bảng cửa, mã trạng thái, mã kết quả |
| `CFG` | `subgames/ktek_rng_3919/scripts/T365/Config3919.js` — ghế, chip, REST, chat, lá bài |
| `GST` | `scripts/T366/gameState3919.js` — máy trạng thái riêng của 3919 |
| `KM` | `scripts/T374/BTKeyMapping3919.js` — tên khung thô |
| `BGS` | `scripts/T373/BTGameState3919.js` — tầng BT: vào game, ví, chat |
| `BGT` | `scripts/T373/BTGameStateTable3919.js` — tầng BT: bàn, cược, kết quả |
| `GW` | `subgames/ktek_rng_3919/scripts/T368/GameWriter3919.js` — bóc từng ô của mọi khung |
| `DIR` | `subgames/ktek_rng_3919/scripts/T367/GameDirector3919.js` |
| `SRS` | `subgames/ktek_rng_3919/scripts/T406/ShowResultState3919.js` |
| `SQZ` | `subgames/ktek_rng_3919/scripts/T406/SqueezeResultState3919.js` |
| `PH` | `subgames/ktek_rng_3919/scripts/T405/PopupHistory3919.js` |
| `PA` | `subgames/ktek_rng_3919/scripts/T402/PopupAnalytics3919.js` |
| `STC` | `subgames/ktek_rng_3919/scripts/T402/StatisticsControl3919.js` |
| `TH` | `subgames/ktek_rng_3919/scripts/T398/TableHistory3919.js` |
| `DP` | `subgames/ktek_rng_3919/scripts/T404/DynamicPayout3919.js` |
| `SB` | `scripts/T394/BTSettingButton3919.js` — menu bàn (có sảnh / không sảnh) |
| `BD` | `subgames/ktek_rng_3919/scripts/T379/BTDirector3919.js` |

---

## 1. Game, bundle, cảnh

| | |
|---|---|
| Mã chuẩn (cột `game_id`, sổ cái, admin) | **2507** = 2000 + 507 (`docs/cong/README.md` §5) |
| `serviceId` trên dây | **`"3919"`** (`CFG:22`, `this.gameID = "3919"`) |
| Bundle | `subgames/ktek_rng_3919`, cảnh `R3919`, ô sảnh `ktrng_3919` |
| `gameId` của REST lịch sử | `"ktrng_3919"` (`PH:111`, `PA:96`) |
| Một bàn, không có sảnh bàn | `GD` không có khung `tlc`/`tl`; `BGS:519` vào thẳng bàn qua `extendData.tableId` |
| Ghế | **5** (`CFG:26`, `MAX_SEAT: 5`) |
| Tên bản trong mã | `Ktek` — `Games.RongHo/Ktek`, `RongHoKtek*`. Client không có từ riêng cho 3919 (`scripts/T643/MessageCardGameHandler.ts` không liệt `ktrng_3919`) |

---

## 2. Luật chơi — đọc từ ảnh luật trong bundle

Ảnh: `subgames/ktek_rng_3919/Sprites/content_info1.png`, `content_info2.png` (chữ trắng trên nền trong suốt — ghép lên nền tối
mới đọc được).

1. **Một bộ 52 lá, xào lại ở đầu MỖI ván.** Dealer chia 1 lá cho Rồng và 1 lá cho Hổ.
2. Điểm: A = 1 … 10 = 10, **J = 11, Q = 12, K = 13**. Lá cao hơn thắng; bằng điểm là Hoà (chất không quyết định ai thắng).
3. **Tụ chính**: Rồng, Hổ, Hoà. Rồng/Hổ khi ra Hoà thì **hoàn 50% tiền cược** ("Hòa: Hoàn 50% tiền cược").
4. **Tụ phụ** quyết bằng **lá của chính tụ đó**, không cần tụ đó thắng ("Tụ phụ được tính thắng khi điểm hoặc chất của tụ chính
   mà người chơi đã cược"; ví dụ của ảnh: cược Tài bên Hổ, bài Hổ là Tài thì thắng):
   - **Tài** = 8, 9, 10, J, Q, K · **Xỉu** = A, 2, 3, 4, 5, 6 · 🔴 **7 điểm là THUA cả Tài lẫn Xỉu**.
   - **Đỏ** = ♥ hoặc ♦ · **Đen** = ♣ hoặc ♠ · và bốn cửa từng chất riêng (♥, ♦, ♣, ♠).
   - Ván Hoà **không** đổi gì cho tụ phụ: ảnh chỉ ghi hoàn 50% dưới Rồng và Hổ.
5. **Tự động cược**: đặt cược rồi bật công tắc, mỗi ván sau lặp lại đúng mức cược đó tới khi tắt. Đổi mức cược giữa chừng thì áp
   từ ván kế. **Hoàn toàn ở client** (`GW:476-480` `canAutoRebet`), server không biết — nó chỉ thấy các lệnh cược bình thường.
6. **Hé bài (squeeze)** cũng **hoàn toàn ở client**: `DIR:434-436` `isSqueezeMode()` đọc một công tắc lưu cục bộ
   (`DataStore3919.js:25-30`, khoá `CFG:72-75` `squeeze`), chỉ đổi hoạt cảnh lúc mở kết quả. Server chỉ gửi thêm ô `sc`
   (§5.6) nói **lá bên nào được hé**.

### 2.1 Mười chín cửa (`GD:18-38`, `MAP_GATE_ID`)

| id | khoá client | nghĩa |
|---|---|---|
| 1 | `dragon` | Rồng thắng |
| 2 | `tiger` | Hổ thắng |
| 3 | `tie` | Hoà |
| 4 | `dragon_black` | lá Rồng đen (♣ ♠) |
| 5 | `dragon_red` | lá Rồng đỏ (♥ ♦) |
| 6 | `tiger_black` | lá Hổ đen |
| 7 | `tiger_red` | lá Hổ đỏ |
| 8 | `dragon_hi` | lá Rồng Tài (8..13) |
| 9 | `dragon_lo` | lá Rồng Xỉu (1..6) |
| 10 | `tiger_hi` | lá Hổ Tài |
| 11 | `tiger_lo` | lá Hổ Xỉu |
| 12 | `dragon_heart` | lá Rồng ♥ |
| 13 | `tiger_heart` | lá Hổ ♥ |
| 14 | `dragon_diamond` | lá Rồng ♦ |
| 15 | `tiger_diamond` | lá Hổ ♦ |
| 16 | `dragon_club` | lá Rồng ♣ |
| 17 | `tiger_club` | lá Hổ ♣ |
| 18 | `dragon_spade` | lá Rồng ♠ |
| 19 | `tiger_spade` | lá Hổ ♠ |

🔴 Thứ tự này **khác** `Games.RongHo/Gate.cs:8-29` của bản Dual 507 (ở đó 4 `DragonBlack`, 5 `TigerBlack`, 6 `DragonRed`,
7 `TigerRed`). Không chép bảng cửa của 507.

### 2.2 Bảng trả — ảnh để trống, server đẩy xuống

Ảnh luật in "+ Tỷ lệ trả thưởng" và "+ Cược tối đa" **không kèm số**: client nhận chúng từ `gr` và `mxa` (`DP:21-39`,
`GW:388-402`, `GW:957-967`). Nên tỉ lệ là **quyết định của dự án**, như Baccarat Kim Tài và Sicbo Dragon.

Tỉ lệ **lead đã duyệt 2026-12-27** (cửa Hoà lead nâng 12 → 16 cho ngang mốc ~95 % của cả dòng; các cửa khác giữ nguyên đề
xuất của làn). "1 ăn N" = lấy lại N lần tiền cược, **đã gồm cả tiền cược**; mọi số tính bằng phần vạn (`Unit = 10 000`), vì có
0,5 và 1,95:

| Cửa | Xác suất (1 bộ 52 lá) | 1 ăn | Trả về |
|---|---|---|---|
| 1 Rồng, 2 Hổ | thắng 24/51 ≈ 47,06 %; hoà 3/51 ≈ 5,88 % → hoàn **0,5** | **2** | 47,06 % × 2 + 5,88 % × 0,5 = **97,06 %** |
| 3 Hoà | 3/51 ≈ 5,88 % | **16** | **94,12 %** |
| 4–7 Đen / Đỏ mỗi bên | 1/2 | **1,95** | **97,50 %** |
| 8–11 Tài / Xỉu mỗi bên | 6/13 ≈ 46,15 % (7 điểm thua) | **2,1** | **96,92 %** |
| 12–19 Bốn chất mỗi bên | 1/4 | **3,9** | **97,50 %** |

Nhà cái không cắt phế: phần giữ lại của một ván là `Σ cược − Σ trả` (CLAUDE.md §3.2 điều 8).

🔴 Vì sao Đỏ/Đen không thể là 1 ăn 2: cửa này quyết bằng **chất lá của chính tụ đó**, xác suất đúng 1/2 ⇒ 1 ăn 2 là trả 100 %,
nhà cái không có mép nào.

### 2.3 Trần cược và mức cược

| | |
|---|---|
| Chip | `1 000, 5 000, 10 000, 50 000, 100 000, 500 000, 1 000 000, 5 000 000, 10 000 000, 50 000 000` (`CFG:28`, `rob`) |
| Mức cược nhỏ nhất | **1 000** (chip đầu của `rob`) |
| Trần một cửa một người | 100 000 000 mỗi cửa (như Bầu Cua và bản 507) — đi trong `mxa` |
| Chat | từ 20 000 xu (`CFG:357` `MIN_CHAT`), 3 giây một câu, giữ 40 câu, 14 biểu tượng (`CFG:356-361`) |
| Lịch sử bàn | 12 ván (`GD:40` `MAX_RESULT_HISTORY`) |

---

## 3. Dây: tên khung

### 3.1 🔴 3919 nói tên NGẮN

`KM:5-48` liệt tên dài, nhưng `BGT:131-139` `defineKeyMapping` **đè lại bốn tên** về đúng bộ ngắn của Sunwin:

```
ERROR_PUSHED -> "ep"   MULTI_STATE_PUSHED -> "mst"
CLIENT_LEAVE_GAME_RESULT -> "lg"   PLAYER_FINISH_EVENT -> "pfe"
```

Cộng với các tên vốn đã ngắn trong `KM` (`nlr`, `jgs`, `cbr`, `tsu`, `tbr`, `psu`, `pse`, `glt`, `lu`, `pnu`), toàn bộ bộ tên
của 3919 **khớp từng chữ** với `Platform.Protocol/Cc30/Cc30Wire.cs:33-69`. Không cần tên mới.

### 3.2 Kênh

| Kênh | Khi nào | Nguồn |
|---|---|---|
| `presence-3919` | mở nếu game có hũ (3919 **không có**: ô sảnh `jackPotType: ""`) | `BGS:546-549` |
| `presence-<tableId>` | kênh bàn | `BGT:156-157` |
| `presence-<tableId>-vi` | 🔴 **kênh chat**, có hậu tố ngôn ngữ | `BGT:160-162` + `BGS:1886-1892` (`vi` → `vi`, `en`/`th` → `enth`) |
| `presence-3919-notify` | kênh thông báo của game | `BGT:164-165` |

🔴 Khác Sicbo Tài Phú / Baccarat Kim Tài: `GST:145-148` `isSupportFilterChatByLanguage()` trả **true**, nên `chat-message` và
`get-chat-history` mang `groupId = "<tableId>-vi"` (`BGS:1903-1912`) và câu chat đi trên kênh `presence-<tableId>-vi`.

🔴 **Lớp nào thật sự chạy** (đo lại 2026-12-28, vì `BGS:379-382` của lớp cha trả **false** và dễ đọc nhầm): cảnh R3919 dựng
`GST`, không phải `BGS`. Dây chuyền: `BD:106-114` `createGameState` gọi `globalNetwork.registerGame({gameId})` →
`scripts/T241/globalNetworkV3.js:48-58` làm `require("gameState" + gameId)` ⇒ `scripts/T366/gameState3919.js`; `GST:81` lại
`require("../T373/BTGameStateTable3919")` và kế thừa nó, nên `GST` là lớp dẫn xuất CUỐI và phủ quyết `BGS`. Cả hai cổng
giống nhau từng dòng ở `GST:145-148` (**true**) và ở `BGS:379-382` (false) — khác biệt giữa hai cổng: **không có**.

### 3.3 🔴 Mọi số tiền trên dây là **xu nguyên**, không phải phần trăm xu

`GST:155-159` gọi `_setForeignCurrency(t, i, n)` với `n` mặc định **1**, trong khi tầng BT mặc định 100 (`BGS:467`). Nên với
VND: `_tableAmountMultiplier = 1` và `_playerAmountMultiplier = 1` — client **không nhân 100** cho bất kỳ ô nào
(`GW:135`, `GW:146`, `GW:641`). Đây là khác biệt lớn nhất so với Sicbo 3979 / Baccarat 3971, nơi `ps`, `tbd`, `pbd` đi bằng
phần trăm xu.

---

## 4. Khung bàn và khung người chơi

Hai hàm đổi tên ô (`GST:120-143`): bàn `v←version, tId←tableId, tbd←tbds, lbd←lbds, cp←cps, gwr←gwrs, tbr←tbrs, pwr←pwrs`;
người chơi `v←version, tId←tbId, pbd←pbds, gwr←gwrs, ttb←ttbam, tbr←tbrs, pwr←pwrs`. Tên **ngắn** là tên trên dây.

### 4.1 Ô của khung bàn

| Ô | Nghĩa | Nguồn |
|---|---|---|
| `tId` | mã bàn | `GW:736` |
| `v` | số phiên bản, tăng ngặt cho mọi client | `BGT:355-363` |
| `gn` | 🔴 **chuỗi** `"#1333"` | `GW:112` `getCurrentSession` cắt `split("#")[1]` |
| `cs` | `"pha:bắt_đầu_ms:kết_thúc_ms"` | `BGS:2380-2387` tách ra `cs`, `st`, `nt` |
| `svt` | giờ máy chủ, ms — 🔴 **ở phong bì** (`da.svt`), không phải trong khung: client tự chép sang (`BGS:506-525`, `BGT:355-358`, `BGT:517-524`) | `GW:283` |
| `cp` | tổng số người ở bàn | `GW:685` |
| `ps` | ghế: `"id:tên:avatar:xu,…"` | `GW:128-137` |
| `tbd` | tiền từng cửa của bàn: `"cửa:xu,…"` | `GW:139-156` |
| `rh` | 12 kết quả gần nhất, **mới nhất trước**, `"1,2,3,…"` (1 Rồng, 2 Hổ, 3 Hoà) | `GW:703-714`, `TH:46-59` |
| `lhr` | kết quả vừa xong, một mã — chỉ ở khung mở ván mới | `GW:716-731`, `GW:1443-1452` |
| `rob` | chip: `"1000,5000,…"` | `GW:783` |
| `gr` | tỉ lệ: `"cửa|tỉ_lệ,…"` — 🔴 **không** có tiền tố `1:` như Baccarat | `GW:388-402`, `DP:21-29` |
| `mxa` | trần: `"cửa:trần,…"` — 🔴 client lấy **danh sách cửa cược được** từ đây | `GW:956-966`, `BGS:2388-2402` |
| `md5` | ràng buộc của ván, công bố từ pha 0 | `GW:811-817`, `GW:1051-1058` |
| `lMd5` | `{key, keyR, keyI}` của ván **trước**, để hiện lại chìa | `GW:828-842` |
| `gv` | số hiệu bản máy chủ, chỉ để hiện | `GW:688`, `DIR:240-242` |
| `clt` | client tự điền (`Date.now()`), **server không gửi** | `BGS:2386` |
| `mxumc` | trần theo ngoại tệ — không gửi (chỉ VND) | `GST:168-170` |

### 4.2 Ô của khung người chơi

| Ô | Nghĩa |
|---|---|
| `pi` | 🔴 hàng của chính mình, **BẢY ô** — xem 4.3 |
| `pbd` | tiền từng cửa của mình `"cửa:xu,…"` |
| `ttb` | tổng cược của mình trong ván |
| `mn` | số dư ví |
| `idx` | `"curIdx:lastIdx"` — số thứ tự lệnh cược đã trả lời (`BGT:800`, `BGT:652-676`) |
| `tId` | mã bàn |

### 4.3 🔴 `pi` có BẢY ô, không phải bốn

Khác `ps`. Riêng bundle này (và 3932) có một bước cắt ô ở tầng bàn, nên chỉ số client đọc **lệch** so với ô trên dây:

1. `BGT:1006-1008` đọc `pi.split(":")[6]` → `currentWalletType` (0 = ví chính, `BGS:1952` so bằng `==`).
2. `BGT:1014-1020` `_reFormatUserData` làm `e.splice(4, 1)` — **bỏ hẳn ô số 4**.
3. `BGS:2419-2422` đọc `[4]` của chuỗi **đã cắt** → `_uenv`, rồi phát `NO_LOBBY_MODE`.
4. `GW:128-137` `_parsePlayerByStr` đọc bốn ô đầu của chuỗi đã cắt.

⇒ ô trên dây: `id : tên : avatar : xu : <BỊ BỎ> : uenv : loại_ví`.

🔴 **`uenv` phải là `0`.** `BGS:2419-2422` đọc nó rồi phát `NO_LOBBY_MODE`; `BD:763-765` đặt
`isNoLobbyMode = (uenv == 0)`. Gửi hàng bốn ô ⇒ client đọc `Number(undefined)` ⇒ `NaN == 0` sai, và `loại_ví` ở ô 6 cũng
mất (`BGS:1952` so `== 0`) — game này **không có sảnh bàn** (`BGS:419-421` `isLobbyMode()` = false).

Server ghi: `"<id>:<tên>:<avatar>:<xu>:0:0:0"` (`RongHoKtekFrames.PlayerInfo`).

🔴 **Sửa 2026-12-28 — menu bàn của cảnh R3919 là `MenuOptions3919`, không phải `BTSettingButton3919`.** Bản đầu của mục
này chép nhóm nút của bundle anh em; bài chơi thử (`e2e/genb-rongho3919-flow.mjs`, chạy thật trên cả hai cổng) cho thấy
cảnh dựng `subgames/ktek_rng_3919/scripts/T401/MenuOptions3919.js`:

- mở bằng `ButtonManager3919.btnMenuOpen` → `GameDirector3919.js:638-644` → `menuOptionsComp.show()`;
- nút (`MenuOptions3919.js:36-71`, mỗi nút `node.on("click", …)`): `btnExit` (ra sảnh cổng, phát `BACK_TO_ROOM_LIST` →
  `BTDirector3919.backToRoomList` → `checkRegisLeaveTable`), `btnStayInTable`, `btnHistory` (`SHOW_HISTORY`),
  `btnLeaderBoard` (`SHOW_TOP_WINNERS`), `btnRules`, `btnSettings`;
- `btnExit` chỉ hiện khi `checkConditionCloseGameIframe()` đúng (`MenuOptions3919.js:172-177`), tức khi cấu hình chạy
  **không** có `LOGIN_IFRAME`; hai cổng không đặt khoá đó (`scripts/T583/appConfig.js`, `/app-config.json`) nên nút luôn hiện.

Bấm `btnExit` giữa ván mà người chơi **đang có cược trong ván đang chạy** thì client chỉ **ghi danh rời** và đi ở cuối ván
(`BTGameState3919.js:1446-1470`); không có cược thì rời ngay. Hai đường đều kết thúc bằng một `lg` (§5.10).

---

## 5. Từng khung

### 5.1 `client-join-game-request` → `nlr`

Lên: `{serviceId, token, env, lang}` (`BGS:583-590`). Xuống `nlr` **phẳng** (`BGS:503-536`):

```
{ userInfo|extendData: { tableId, mdu: {dn, mn, av, eui, env} },
  "<playerId>": <khung người chơi>,   "<tableId>": <khung bàn>,
  groupId, serviceId, gc, cId }
```

`BGS:510-513` đọc hàng người chơi ở `data[userId]` hoặc `data["player"]`, hàng bàn ở `data[extendData.tableId]`.

🔴 **Vào bàn lúc đang hiện kết quả thì KHUNG BÀN phải mang kết quả** (đo 2026-12-28, lượt go88 chết vì thiếu):
`GW:1036-1040` — `if (s == c.SHOW_RESULT) _makeScriptFinishTable(t)` — client dựng kịch bản kết quả từ **khung bàn**
cho MỌI client; chỉ người **có cược** mới dựng thêm từ khung của mình (`GW:853` `s === c.SHOW_RESULT && this.haveABet()`).
`_makeScriptFinishTable` đọc `rg`, `gwrs`, `prd`, `pwrs` ngay trên khung bàn ấy, không kiểm (`GW:1472-1527`); thiếu thì
`gateLose` là `null` và `hideFrameBetLose` duyệt `t.length` (`CompoBet3919.js:173-178`) ⇒ **ném lỗi ngay trong hành động
đầu tiên của chuỗi**: ô cược không bao giờ bật lại, client xin lại trạng thái mãi mãi. Pha 3 dài 16 giây trên 37,5 giây
⇒ **43 % số lần vào bàn**. Server: `RongHoKtekFrames.TableShown` (= `Table` + kết quả + chìa), và `JoinResult` / `MultiState`
**từ chối** khung bàn hay khung người chơi không khớp pha (`RequireResultWhereShown`, lấy mẫu của Baccarat 3997).

### 5.2 `glt` → `mst`

`{ "<playerId>": hàng, "<tableId>": bàn, cId, commandId }` — `BGT:556-620`.

### 5.3 `tsu` — bàn đổi pha

Khung bàn §4.1. Mở ván mới (pha 0) phải mang `md5`, `rh`, `gr`, `mxa` và `lhr` của ván vừa xong
(`GW:985-1063`). `BGT:353-368`: `v` phải lớn hơn `v` client đang giữ, nếu không client vào chế độ hoảng.

### 5.4 `tbr` — bàn nhận cược

`{tId, v, gn, tbd, lbd, psm}` (`GW:1189-1238`). `lbd` là **mảng** các object `{ "<playerId|a>": "cửa:xu,…" }`; `psm` là
`"id:xu,…"` số dư các ghế. 🔴 `BGT:373-392`: `v` không được nhảy quá 1 so với `tbr` trước của **chính client đó**.

### 5.5 `cbr` — lệnh cược đã vào

Hàng người chơi + `cId` = `"a;b;…"` các commandId đã nhận (`BGT:400-424`).

### 5.6 `pse` / `pfe` — kết quả

| Ô | Dạng | Nguồn |
|---|---|---|
| `rg` | `"láRồng:điểmRồng,láHổ:điểmHổ,loạiKếtQuả"` | `GW:412-430` |
| `gwr` | các cửa thắng, `"1,5,8"` | `GW:177-180`; cửa thua = mọi cửa còn lại (`GW:182-192`) |
| `tbr` | `"cửa:tiền,…"` tiền dealer trả vào từng ô cược của bàn | `GW:158-175`, `SRS:110-112` |
| `prd` | `"id:cửa|tiền;cửa|tiền,…"` chip bay về từng người | `GW:432-456` |
| `pwr` | `"id:tiền:loại,…"` — loại 2 là hoàn | `GW:226-247` |
| `wam` | tiền thắng của chính mình | `GW:208-224` |
| `tam` | tiền **hoàn** của chính mình (hoà) | `GW:208-224` |
| `pbr` | `"cửa:tiền:loại,…"` của chính mình | `GW:194-207` |
| `sc` | bên nào được hé bài: `1` Rồng, `2` Hổ | `GW:1534`, `SQZ:81, 118-126` |
| `key`, `keyR`, `keyI` | chìa mở MD5 | `GW:1605-1612` |

🔴 Số lá bài là **chất × 13 + điểm − 1**, chất theo thứ tự **0 Cơ, 1 Rô, 2 Chuồn, 3 Bích** (`CFG:127-180`, `MAP_SKIN_CARD`:
`0 → Co_A`, `13 → Ro_A`, `26 → Ch_A`, `39 → Bi_A`). Không phải thứ tự của `Games.RongHo/Card.cs` (Bích 0 … Cơ 3).

`loạiKếtQuả` (`GD:13-17`): **1** Rồng, **2** Hổ, **3** Hoà.

🔴 **Ai vẽ kết quả — và vẽ mấy lần.** `GW:1394-1408` `makeScriptFinishTableState`: người **đã cược** chỉ lấy `ps` của khung
bàn, còn người **chưa cược** mới vẽ kết quả từ khung bàn (`tsu` pha 3, phần công khai). Người đã cược vẽ từ khung riêng.
Mà `GW:1437-1442` chốt "đã vẽ rồi" bằng **`pwr`** (`this._lastPwrs`), không phải bằng `cs`:

```js
if (!(s !== c.SHOW_RESULT || this._lastPwrs)) { this._lastPwrs = o; if (this.haveABet()) …FinishStatePlayer… }
```

⇒ **`pse` phải luôn mang `pwr`** (kể cả chuỗi rỗng — chuỗi rỗng vẫn falsy nên phải có người thắng ngồi ghế, hoặc ta chỉ gửi
`pfe`). Thiếu nó thì `pfe` sau đó vẽ lại cả màn kết quả lần hai. `_lastPwrs` chỉ được xoá khi `gn` đổi (`GW:76`).

🔴 **`mn` của `pfe` là số dư SAU khi trả thưởng.** `GST:263-279` lấy `mn − wam − tam` làm mốc bắt đầu đếm ví lên
(`displayWallet`). Gửi số dư trước khi trả ⇒ ví nhảy ngược.
`pfe` còn bị bỏ nếu `gn` khác khung bàn hoặc `v` không lớn hơn hàng người chơi client đang giữ (`GST:263`).

🔴 **`pwr` chỉ dành cho người NGỒI GHẾ**: `GW:226-247` tra `mapPlayerById[id]` và **bỏ** id nào bàn không vẽ. Ngược lại
`prd` nhận mọi id — id lạ thành `player: null` và chip bay từ mép bàn (`GW:1206-1213`), nên gom người không ghế + khách ảo
vào một mục `"a"`.

### 5.7 `psu` — danh sách người

`{v, ps, cp}` (`BGT:319-323`), và `le: {lps, jps, cps}` cho người rời / mới vào (`GW:1316-1363`): `lps` chỉ là `"id,…"`,
`jps` là hàng ghế đầy đủ.

### 5.8 Chat

`chat-message` lên: `{serviceId: "chat-service", token, chatServiceId: "3919", groupId: "<tableId>-vi", content}`
(`BGS:1903-1918`). Xuống: `{senderName, content: "<id>:::<text>", groupId, av}` (`GW:1240-1265`).
`get-chat-history` → `chat-history` `{listMessageChat: [...]}` (`GW:1267-1286`), tối đa 40 câu.

### 5.9 Cược lên

`client-betting-request` `{serviceId, token, gn, idx, bettingDetails, remains?}` (`BGT:805-836`). 🔴 `GST` để
`isSupportTraceXnFactor()` = false nên **không** có ô `type` (`BGT:116-119`). `gn` là chuỗi `"#…"` như khung bàn.

🔴 **`betAmount` của mỗi ô là TỔNG của cửa trong ván, KHÔNG phải phần cộng thêm.** `BGT:872-878` `_sendCacheBetting` lấy
`bettingGateManager.getAllSubmitingGate()`; `scripts/T375/bt-betting-gate-manager3919.js:274-283` đọc
`getTotalAmountSubmiting()` của từng cửa đang đổi, và `scripts/T375/bt-betting-gate3919.js:151-154` định nghĩa nó là
`_betAmountProcessing − _betAmountFail` — số chip client đang vẽ ở cửa đó trừ số chip nó đã lấy lại khi nghe từ chối
(`bt-betting-gate3919.js:131` `getAmountFail`). Đọc nhầm thành "cộng thêm" thì bốn lần bấm chip 1 triệu sẽ bị thu 10 triệu
cho 4 triệu tiền chip. Nhánh `xnBettingDetailsMap` (`:254-271`) cũng là tổng, nhưng 3919 không chạm tới nó vì
`isSupportTraceXnFactor()` = false. Server: `Games.RongHo/BetAdmission.cs`.

`remains` là danh sách số `idx` của client còn chưa có trả lời lúc nó dựng lệnh này (`BGT:834`,
`Object.keys(_mapPendingMapNumber)`): một lệnh trong đó bị từ chối ⇒ lệnh này cũng bị từ chối, vì tổng của nó còn giữ chip
của lệnh kia mà client đã lấy lại (`BetRefusal.NamesARefusedRequest`).

### 5.10 Rời bàn → `lg`, không phải `client-leave-table-result`

Nút thoát gửi `client-leave-table-request` `{serviceId, token}` (`BGT:901-920`). Vì `isLobbyMode()` = false nên
`isLeaveGame = true` và client chờ **một trong ba**: `client-leave-table-result` (cùng `cId`), **`lg`** (cùng `cId`), hoặc
`ep` (`BGT:923-940`). Chỉ `lg` dẫn tới `LEAVE_GAME_SUCCESS` → `BD:810` `leaveGameSuccess` ⇒ thoát hẳn về sảnh cổng. Trả
`client-leave-table-result` sẽ đưa client về **sảnh bàn không tồn tại**. ⇒ server trả `lg` `{serviceId, gc, cId}`.
Hết thời gian chờ mà không có khung nào ⇒ client vào chế độ hoảng.

---

## 6. Lịch phiên

`GD:5-11` `STATES`: `START 0`, `BETTING 1`, `END_BETTING 2`, `SHOW_RESULT 3` (và `SQUEEZE_SHOW_RESULT 100` chỉ ở client).
`GST:96-117` nối vòng `0 → 1 → 2 → 3 → 0`, nên **pha 3 là pha cuối**: không có pha 4 như Baccarat.

Thời lượng lấy từ `CFG:93-121`: chia bài 1,5 s, lật bài 2 s, hiện điểm, rồi `TIME_FINISH.CLEAR_TABLE` 3 s; vào lại giữa chừng
thì `TIME_RESUME.FULL_TIME` 16 s / `FINISH` 8 s. Lịch của ván (chốt theo đó, ghi trong `RongHoKtekPhases`):

| Pha | `cs` | Dài | Việc |
|---|---|---|---|
| Bắt đầu | 0 | 3,5 s | mở ván, công bố `md5`, `lhr` của ván trước (`CFG:90-92` `START_TIME.FULL` 3,5) |
| Cược | 1 | 17 s | nhận cược |
| Khoá | 2 | 1 s | chốt sổ, hạ levers của admin |
| Kết quả | 3 | 16 s | `rg`, chìa, trả tiền; đủ cho cả đường hé bài (`CFG:100` `FLIP_CARD_SQUEEZE` 7 s + `DELAY_SQUEEZE_CARD` 10 s) |

Tổng **37,5 s** một ván.

---

## 7. MD5 — minh bạch

Ảnh `content_info2.png`: "Mã MD5 sẽ xuất hiện chứa kết quả đã được mã hoá… Sau khi công bố kết quả, mã KEY sẽ xuất hiện. Người
chơi có thể copy mã KEY và truy cập vào link https://www.md5hashgenerator.com/ để so sánh với đoạn mã MD5".

⇒ `md5 = MD5(chuỗi client cho copy)`, không có dấu phân cách nào thêm. Client tự ghép chuỗi đó từ ba ô server gửi —
`key`, `keyR`, `keyI` (`GW:1606-1612` `_parseKeyMd5Data`) — theo đúng một phép:

```
MD53919.js:188   _splitStringByIndex(key, keyI)
MD53919.js:252   [t.slice(0, e), t.slice(e)]
MD53919.js:191   contentValue = first + keyR + second
```

🔴 **Cắt ĐÚNG tại `keyI`**, tức `key[0..keyI] + keyR + key[keyI..]`: kết quả chèn **trước** ký tự thứ `keyI`. Trên cùng một
socket cc30 đang có **ba** phép khác nhau — Baccarat Kim Tài cắt tại `keyI + 1` (`BTMD5v2.ts:238-258`
`_splitStringByIndex(key, keyI + 1)`), Sicbo băm `keyR + "|" + key` (`V554`, `V1007`), 3919 cắt tại `keyI`. Chép nhầm một
trong hai cái kia thì **mọi** mã người chơi tự băm đều lệch, mà server vẫn chạy bình thường.

`key` dài 37 ký tự lấy trong bảng 85 ký tự của khoá cc30 thật (`RongHoKtekCommitment.KeyAlphabet`, giống Sicbo và Baccarat).
`keyI` nằm trong `[0, 37)`.

`keyR` không có ván thật để đo, nên là **chốt của dự án**: hai số lá của §5.6, lá Rồng rồi lá Hổ, nối bằng dấu nối —
`"<láRồng>-<láHổ>"`, 3–5 ký tự (`"0-40"`, `"12-47"`). Nguồn duy nhất: `RongHoKtekCommitment.KeyROf`; lưu ở cột `key_r`.

**Không ràng buộc** (non-binding): bốc lúc MỞ ván, và một ván bị auto-thua hay admin set kết quả thì giữ nguyên `key`/`keyI`
mà đổi lá ⇒ mã MD5 cũ không còn khớp. Đây là lựa chọn đã được chấp nhận cho các bàn không ràng buộc
(`docs/THIET-KE-ADMIN-CAN-THIEP.md` §2.1), **khác** Sicbo Dragon (ràng buộc, chủ chốt 2026-12-10). Chỗ cần lead xác nhận:
§10.

---

## 8. REST

Đường của bundle (`CFG:65-70`), cửa cc30 (`Platform.GameHost/Games/Cc30/Cc30Rest.cs`) rewrite `/cc30<uri>`:

| Đường | Dùng ở | Token |
|---|---|---|
| `history/getUserHistory` | `PH:105-120` (gameId `ktrng_3919`, size 1, curPage) | có |
| `history/getStatisticHistoryFull` | `PA:93-105` (gameId, tableId, sizes, latestSize) | 🔴 **không** (`T256/serviceRest.js` hàm `get`) |
| `history/getLastResult` | khung cc30 dùng chung | không |
| `action/3919/getTopWinnersInfo` | `PopupTopWinner3919.js` | có |
| `action/3919/getTablePlayers` | `PopupListUser3919.js` | có |
| `history/update-settings` | popup giữ lịch sử — cửa cc30 đã trả lời chung | có |

🔴 **Thân của `getStatisticHistoryFull` là PHẲNG** (sửa 2026-12-28, đọc lại mã bundle; bản đầu của mục này chép khuôn
`statistics` + `cIdx` của bundle anh em): `data: {latestList: [{rs}], totalItems, dts: [{type, cWin, per}]}` — không có
khối bọc nào. `PA:80` đưa thẳng `data` cho bộ đếm, bộ đếm đọc `totalItems` và `dts` ngay trên đó (`PA:68-90, 114-118`,
`STC:28-44`); `AnalyticsMini3919.js:225-237` và `GameDirector3919.js:620-635` cũng chỉ đọc `t.data.latestList`.

🔴 `latestList` đi **MỚI NHẤT TRƯỚC**: cả ba chỗ vẽ đều `reverse()` nó trước (`PA:117`, `AM:231`, `GD:631`). `rs` là 1/2/3,
`type` của `dts` cũng 1/2/3 (`CFG:296-304` `ANALYTICS.GATE_BY_INDEX_SPRITE`).

Đường của lớp BT nền (`BTBaseConfig3919.js:186` `history/getStatisticHistory`, thân `{resultList}`, đọc ở
`BTDirector3919.js:850-866` qua `t.data.results`) **không bao giờ chạy**: `Config3919.js:69` đè khoá `STATISTIC`, và cả ba
callback của bundle đều là của bundle. Cửa cc30 giữ cả hai đường cho các bundle khác (`Cc30Rest.StatisticHistoryPath` cho
3932, `StatisticHistoryFullPath` cho 3919).

Thân ba đường còn lại (`RongHoKtekRest`, bài `RongHoKtekFramesTests` / lượt chơi thử đã đi qua cả bốn):

| Đường | Thân `data` |
|---|---|
| `history/getUserHistory` | `{resultList: [{gn, dt, coup, gates: [{gate, stake, net}]}], totalItems, curPage}` |
| `action/3919/getTopWinnersInfo` | `{winners: [{rank, displayName, winAmount, isCU}]}`, giỏi nhất trước, 10 hàng (`CFG:226-228`) |
| `action/3919/getTablePlayers` | `{currPage, totalPage, players: "id:tên:avatar:xu,…"}` (`GW:1292-1309`) — `players` là **chuỗi**, không phải mảng |

Đường mới phải thêm vào `@genbKtekRest` của `deploy/portal/Caddyfile`: `/action/3919/*` và `/history/getStatisticHistoryFull`.

---

## 9. Mã lỗi

`CFG:78-81`: `0027` → "bị mời khỏi bàn", `0028` → "không còn ở bàn". Các mã của khung cc30 (`Cc30Wire:73-81`) giữ nguyên.

---

## 10. Những chỗ còn để ngỏ

1. ~~**Tỉ lệ trả** (§2.2)~~ — lead chốt 2026-12-27: duyệt, riêng cửa Hoà nâng 12 → 16.
2. ~~**`sc`** (§5.6)~~ — lead duyệt 2026-12-27: **bên người chơi đặt nhiều tiền hơn** (Rồng + các cửa phụ bên Rồng so với
   Hổ), bằng nhau thì Rồng.
3. **`er`** ở khung vào bàn (`GW:789`): không component nào đọc tới — không gửi.
4. ~~**MD5 ràng buộc hay không** (§7)~~ — lead duyệt 2026-12-27: **không ràng buộc**, như Baccarat Kim Tài; ván bị ép đặt
   cờ `steered` và mã cũ không còn khớp.

---

## 11. Ghi nhớ khi dựng host (lead nhắn 2026-12-27 23:15, rút từ Sicbo Dragon)

1. 🔴 **Vào game là NGỒI BÀN, không có sảnh bàn.** Bundle này cũng `isLobbyMode() = false`: trả danh sách bàn thì người chơi
   chỉ thấy nền trống. Câu trả lời của `client-join-game-request` (`nlr`) và của `glt` trên socket mới phải mang **luôn** khung
   bàn và khung người chơi; rời thì trả kết quả RỜI GAME (`lg`). Mẫu: `SicboDragonSession.SitAsync`,
   `KtekTableFrames.JoinGameResult` / `LeaveGameResult`.
2. 🔴 **Bài chơi thử phải khẳng định người chơi THẤY trên màn hình** — đi từng node cha, `opacity` và `scale` khác 0 — và bấm
   đúng nút trong menu bàn. Mẫu: `isOnScreen`, `fromMenu` trong `e2e/genb-sicbodragon-flow.mjs`.
3. **Ảnh đại diện là tên khung atlas** `Avatar0`…`Avatar59`: lấy `Cc30Session.Avatar` / `Cc30Table.AvatarOf`, đừng tự dựng
   `avatar_NN`.

---

## 12. Khách ảo, trang admin, bài chơi thử (làm xong 2026-12-28)

### 12.1 Khách ảo — `V1076`

Bàn 2507 chỉ có người **ảo để nhìn**: không hàng cược, không xu, không bút toán (`RongHoKtekVirtualTable`). Hàng của
`game.bot_game_settings` (V1076, một **bản mới** chép bản đang đứng rồi thêm 2507): 12 tên ghế trong 12 phút — cc30 cho
ngồi **năm người giàu nhất** (`MAX_SEAT` của `Config3919.js`) —, 120 khách đứng trong 10 phút, 92 % người ngồi có cược mỗi
ván, đỉnh khán giả 100, chat bật 600 dòng/giờ với 20 ‰ biểu tượng, giữ 40 dòng cho trang quay lại, 20 tay đua bảng ngày
kết ở 50–200 triệu. Tổng chỗ: `12 × 20 ÷ 12 + 120 × 20 ÷ 10 = 260` tên trên 24 750 = **0,0105** — đúng phần của Bầu Cua
2012 (V981). Công tắc chạy: `RongHo:Ktek:Bots:Enabled` (+ `ChatEnabled`, `ChatPerMinute`, `VirtualTopEnabled`).

### 12.2 Trang admin — "Rồng Hổ (Hitclub/Go88)"

`Platform.Admin/web/src/RongHoKtek.tsx` + `ronghoktek.css`, ảnh ở `web/public/ronghoktek/` (3 ô cửa + 52 lá bài, lấy lại
từ client Dual đã gỡ). Bốn tuyến: `GET/POST/DELETE /api/admin/games/{id}/rongho-result` và
`GET /api/admin/games/{id}/rongho-table` (`RongHoKtekResultAdmin`, hàm SQL dùng chung của họ:
`game.rongho_admin_table`, `game.admin_set_rongho_result`). Auto thua **không** nằm trong trang này — nó ở `AutoLose.tsx`
(2507 đã có trong `GAMES` và `PORTAL_SUPPORTED`), theo lệ của chủ dự án.

🔴 Bảng của họ dựng `gems` bằng `jsonb_build_array(gem1…gem5)` cho mọi ván đã đóng, nên ván 2507 đã đóng trả **năm ô
rỗng**; `jackpot` và `lever.pop` luôn rỗng. Trang không vẽ hũ và không có cần nổ hũ.

### 12.3 Bài chơi thử — `e2e/genb-rongho3919-flow.mjs`

Pha `rongho3919-flow` của `e2e/genb-local.mjs`, chạy 2026-12-28 trên bản client phát hành `*-2712z`: Hitclub xanh; Go88 đạt mọi
bước chơi, riêng phép đo `glt` và khung dựng trễ chấm lại bằng luật cuối trên chính bản ghi của lượt cuối. Nó đi:
ô sảnh → cảnh R3919 → bàn đông khách → một ván admin ép K♠/4♥ (10 000 cửa Rồng về 20 000) → một ván ép 2♠/Q♥ (về 0) →
chat → bốn popup → ra sảnh bằng `btnExit` → vào lại giữa ván → một ván **không ai ép**, mở mã MD5 bằng chính hai lá của
nó → **ra sảnh rồi vào lại GIỮA MÀN KẾT QUẢ** (chờ 2,5–9 giây sau lúc quyết toán, đọc `settled_at` bằng đồng hồ DB) rồi
cược ván sau → sổ cân. Nó cũng đòi: không vi phạm CSP, không lỗi chưa bắt (kể cả `cc._throw`), mọi REST 200, mọi socket
trên site.

Về `glt` (client xin lại cả trạng thái — chỉ chế độ hoảng mới gửi): bài **đo** thay vì cấm. Client lên đồng hồ chờ
`nt − svt + 1000` ms lúc **vào một pha** (`BTGameStateTable3919.js:196-241`, `:948-971`); `nt` của pha này chính là mốc bắt
đầu của pha sau, nên client đòi khung báo pha sau tới tay trong vòng 1 giây kể từ mốc ấy. Mỗi khung mang `v` (đồng hồ server
lúc dựng) nên tách được hai phần: **server dựng chậm bao nhiêu so với mốc pha** và **trang nhận trễ bao nhiêu** (so với khung
nhanh nhất của lượt). Bài đòi:

- khung báo pha được dựng trong **2 giây** kể từ mốc pha (trung vị 130 ms, cao nhất 1.375 ms ở lượt máy tải nặng; mốc pha đọc
  theo đồng hồ của container PostgreSQL, thứ trôi gần 1 giây trên máy này);
- mỗi `glt` phải có lý do đo được: khung nó đợi **tới tay trang muộn hơn 1 giây** kể từ mốc pha ấy, **hoặc** pha đó không
  thấy trên dây lần nào. `glt` mà khung vẫn tới đúng hạn thì **FAIL** — đó mới là lỗi server.

🔴 **"Không thấy trên dây" KHÔNG phải server bỏ sót**: vào chế độ hoảng, client rời trạng thái bàn
(`onEnterPanicMode` → `positionFSM.goToResumeGame()`, `BTGameStateTable3919.js:545-549`) và `onLeaveTable` huỷ đăng ký cả ba
kênh bàn / notify / chat (`BTGameState3919.js:814-823`); khung dựng trong khoảng ấy không được chuyển tới, và `mst` ngay sau
đó mang đủ trạng thái nên không mất gì. Kênh mở lại ở `onEnterTable` khi `mst` về (`BTGameStateTable3919.js:181`).

🔴 **Thứ đẩy một ván mở muộn trên máy dev là ĐỒNG HỒ CONTAINER PostgreSQL** — host đọc pha theo đồng hồ DB. Trên máy này nó
trôi −0,8 … +0,88 giây so với Windows và có thể **nhảy giữa ván** (+0,55 giây trong một lượt đo), ăn thẳng vào hạn 1 giây của
client. Production không dính: khoảng giữa `opens_at` của ván và `ends_at` của ván trước đo được 1–42 ms (Hitclub, 20 ván) và
1–19 ms (Go88, 14 ván).

Lượt Go88 (máy dev khi ấy chạy ba trình duyệt, một lượt build, một lượt deploy): 3 `glt` — hai lần khung tới muộn 1.285 và
1.486 ms (server dựng chậm 192 / 236 ms, trang trễ 1.093 / 1.250 ms), một lần không thấy pha 0 trên dây (khung dựng lúc
`v = …250633`, rơi đúng 55 ms client đang đóng kênh vì hoảng; `mst` thay nó — ván ấy mở muộn 555 ms vì đồng hồ DB nhảy). Lượt Hitclub cùng bản: 0 `glt`. Nhánh FAIL có cắn: thử lại chính tệp JSON ấy với ngưỡng 5 giây
và bỏ vế "không thấy trên dây" ⇒ FAIL.

Hai điều bài này đo được mà mã nguồn không nói:

1. 🔴 **Vào bàn giữa lúc hiện kết quả = bàn chết** (lượt go88 đầu tiên, 2026-12-28). `nlr` của ta mang khung bàn nói
   `cs` pha 3 mà **không** mang `rg`/`gwr`/`prd`/`pwr` (chỉ khung người chơi mang), nên client ném
   `TypeError: Cannot read properties of null (reading 'length')` ở `hideFrameBetLose` **1,8 giây sau khi vào bàn**, rồi
   không bật lại ô cược: cược không bao giờ gửi đi (`pbd: null`, sổ không có dòng nào) và client `glt` 5 lần.
   **Nguyên nhân là server** — xem luật ở §5.1; đã sửa (`TableShown` + `RequireResultWhereShown`) và bài có bước riêng
   (ra sảnh → chờ 2,5–9 giây sau lúc quyết toán → vào lại → cược được ván sau). Phần của client vẫn nên vá cho chắc:
   `CompoBet3919.js:173` duyệt `t.length` không kiểm, còn `ShowResultState3919.js:101`/`:135` đẩy nó vào hàng **vô điều
   kiện** trong khi mọi chỗ khác dùng cùng biến đều bọc `if`.

2. **Chế độ hoảng là đồng hồ, không phải khung.** `BTGameStateTable3919.js:948-960` chờ pha sau trong
   `nt − svt + 1000` ms; trang bị nghẽn hơn một giây là quá hạn. `RongHoKtekNarration.Hold` (3 giây) chính là cái đỡ
   việc đó: một pha đã quá hạn được báo kết thúc muộn thêm 3 giây, nên `nt` của pha 2 có khi là ~3,1 giây chứ không phải
   1 giây — **đúng như thiết kế**, đừng "sửa" cho tròn.
