# Hợp đồng dây — Chắn (họ game, gid 408, bundle `cc30-chan-7992`, dịch vụ cc30 `"7992"`)
Ngày: 2026-11-07 · Trạng thái: 🟢 HIỆN HÀNH — **DỰ THẢO, CHỜ CHỦ DỰ ÁN DUYỆT** (cùng `THIET-KE-CHAN.md`); hợp đồng dây client của Chắn, đọc từ mã client.

**Nguồn:** mã client `C:\SourceCode\Client\assets\` (repo Client, chỉ đọc). Ký hiệu như `HOP-DONG-XI-HOANG-GIA.md`:
- **[TỰ ĐỌC]** — người lập tự mở dòng đó ngày 2026-11-07;
- **[AGENT]** — lượt trinh sát chỉ-đọc cùng ngày dẫn dòng, chưa tự mở lại (phải tự đọc trước khi cài phần dựa vào nó);
- **[ẢNH]** — đọc từ ảnh luật trong bundle (chữ trên nền trong suốt, ghép nền tối mới đọc được);
- **[SUY]** — suy từ cách client dùng ô, chưa có bằng chứng trực tiếp — server được chọn, ghi rõ lựa chọn ở `THIET-KE-CHAN.md`.

Chưa bắt khung bản live nào ⇒ mọi thời lượng, trần, mức cược là **đề xuất** ở thiết kế, không phải số đo.

**Viết tắt** (gốc `Client/assets/`; `C/` = `cc30-chan-7992/_restored_scripts/`, `CC/` = `cc-common/_restored_scripts/`):

| Viết tắt | Tệp |
|---|---|
| CFG / GSC / GS / GW / DIR / DS / UT | `C/r001/Config7992.ts` / `C/r001/GameStatesConfig7992.ts` / `C/r000/GameState7992.ts` / `C/r000/GameWriter7992.ts` / `C/r000/Director7992.ts` / `C/r000/DataStore7992.ts` / `C/r001/Utils7992.ts` |
| CPH / CI / DC / CM | `C/r002/CommandPlayingHolder7992.ts` / `C/r003/CardItem7992.ts` / `C/r003/DealCard7992.ts` / `C/r003/CardManager7992.ts` |
| GD / DEAL / PLAY / SRS / FIN | `C/r006/GameDirector7992.ts` / `DealState7992.ts` / `PlayingState7992.ts` / `ShowResultState7992.ts` / `FinishState7992.ts` |
| PR / RI / SN / PF / PH | `C/r005/PopupResult7992.ts` / `ResultItem7992.ts` / `SelectNumber7992.ts` / `PopupFinish7992.ts` / `PopupHelp7992.ts` |
| BGS / BBS / BKM / BTD | `CC/r023/BTGameState.ts` / `CC/r023/BTBonusGameState.ts` / `CC/r024/BTKeyMapping.ts` / `CC/r025/BTDirector.ts` |
| IMG-HD1…4 / IMG-LC1…6 / IMG-CU1…7 / IMG-TT | `cc30-chan-7992/resources/Images/popup/popup_help/content_huongdan_N.png` / `content_luatchoi_N.png` / `content_cuocu_N.png` / `content_tinhtien.png` |
| HX / HS | `HOP-DONG-XI-HOANG-GIA.md` (khung "sảnh" BT trên cc30) / `HOP-DONG-SICBO.md` (vận chuyển cc30) |

## Mục lục
1. Bản đồ và mở game · 2. Lá bài · 3. Vận chuyển · 4. Lệnh client gửi (trong bàn) · 5. Khung server gửi ·
6. Ngữ pháp trạng thái người chơi · 7. Vòng đời ván · 8. 🔴 Lá úp · 9. Xướng và kết quả · 10. Mã lỗi, lỗi "bắt báo" ·
11. Sảnh, tạo bàn, mời, chơi lại, lịch sử · 12. Luật (ảnh) · 13. Đừng nhầm

---

## 1. Bản đồ và mở game

| Hạng mục | Giá trị | Nguồn |
|---|---|---|
| gid → bundle | **408** `CHAN` → `cc30-chan-7992`, scene `R7992L`, nền tải `chan.png`, nhà cung cấp `mitek_chan` | `base/_restored_scripts/r000/GameInfo.ts:168-169`; `Define.ts:403` [TỰ ĐỌC] |
| Sảnh | `{"gameID": 408, "prefabName": "data/prefabs/ico_chan", "position": 4, "type": 2, "isEnable": true, "gameDisplayName": "Chắn"}` | `deploy/client/available-games.json:68` [TỰ ĐỌC] |
| Mã dịch vụ trên dây | `"7992"` (khác gid) | CFG:85 [TỰ ĐỌC] |
| Kiểu game | **người đấu người**, tối đa 4 ghế (`MAX_SEAT: 4`), bàn 2 hoặc 4 người (`LOBBY_ROOM_FILTER {FOUR:4, TWO:2}`) | CFG:398, 407-410 [TỰ ĐỌC] |
| Hũ | không: `isJPMode()` = false | GS:223-225 [TỰ ĐỌC] |
| Bản khác cùng luật trong client | không có | grep `chan` trong `GameInfo.ts` [TỰ ĐỌC] |

Mọi game cc30 hiện có (Sicbo, Kim Tài, Roulette, Keno, Xèng, Xì Hoàng Gia, họ slot) đều **đấu nhà cái**; Chắn là game người-đấu-người đầu tiên trên cc30.

## 2. Lá bài

| Hạng mục | Giá trị | Nguồn |
|---|---|---|
| Bộ bài | 25 mặt × 4 con = **100 lá**; id lá trên dây **0…99** | UT:14-57; CI:84; IMG-HD2 [TỰ ĐỌC, ẢNH] |
| Mặt lá | `mặt = floor(id / 4)` (0…24); sprite `listCardCode[mặt]` | CI:84 [TỰ ĐỌC] |
| Hàng (số) | mặt < 24: `hàng = mặt % 8 + 2` (Nhị 2 … Cửu 9); mặt 24 = **Chi Chi** | UT:16-45 [TỰ ĐỌC] |
| Chất | id 0–31 **Vạn** (mặt 0–7), 32–63 **Văn** (mặt 8–15), 64–95 **Sách** (mặt 16–23), 96–99 Chi Chi | UT:20, 46-55 [TỰ ĐỌC] |
| Lá đỏ | mặt `[6, 7, 22, 23, 24]` = Bát Vạn, Cửu Vạn, Bát Sách, Cửu Sách, Chi Chi — khớp bảng lá trong ảnh | CFG:434; IMG-HD3 [TỰ ĐỌC, ẢNH] |
| Chắn / cạ / ba đầu | chắn = hai lá **cùng mặt**; cạ = hai lá cùng hàng **khác chất**; ba đầu = ba lá cùng hàng khác chất (Chi Chi chỉ thành chắn) | IMG-HD3, IMG-HD4 [ẢNH] |
| Mặt lá trong lời kể | `getCardNameByID` (vd. "Thất Văn", "Chi Chi") — server không gửi chữ | UT:14-57 [TỰ ĐỌC] |
| Lá úp | không có mã "lá ẩn": người khác chỉ được gửi **số lá** (§8) | GW:1327-1341 [TỰ ĐỌC] |

## 3. Vận chuyển

Phong bì, XOR, `q52`/`"2"`/`"1"`, ack, kênh `/p-…`: **y hệt HS §3 / HX §3** (cùng thư viện mạng). Khác Xì Hoàng Gia ở **bảng khoá**:

- `GameState7992` kế thừa `BTBonusGameState` (chế độ sảnh, `isLobbyMode()` = true, GS:220-222) và **thay hẳn** `defineKeyMapping` (GS:69-81)
  [TỰ ĐỌC]: `CLIENT_JOIN_GAME_REQUEST→"cjg"`, `MULTI_STATE_PUSHED→"mst"`, `CLIENT_JOIN_TABLE_WITH_ID_REQUEST→"cjti"`,
  `CLIENT_LEAVE_TABLE_REQUEST→"clt"`, `CLIENT_JOIN_TABLE_RESULT→"jtr"`, `CLIENT_LEAVE_TABLE_RESULT→"ltb"`, `CLIENT_LEAVE_GAME_RESULT→"lg"`,
  `ERROR_PUSHED→"ep"`, `CLIENT_QUICK_JOIN_TABLE_REQUEST→"cqjt"`. Khoá khác giữ **tên dài** của BKM (vd. tạo bàn `cct`, vào bằng mã
  `cjtc`, hỏi bàn theo mã `gtc` → `tbci`, `psu`, `pnu`, `glt`, `chat-message`) — BKM:6-90 [TỰ ĐỌC].
- `cs` trên dây là chuỗi **`"<pha>:<st>:<nt>"`** (st/nt = epoch ms của đồng hồ server); client tách ở `_parseUserData` / `_parseTableData`
  (GS:156-201; BGS:1799-1835, `isNewAPIMode()` = true) [TỰ ĐỌC].
- Mọi lệnh mang `serviceId:"7992"`, `token`, `commandId`, `version: 1` (GS:722-764) [TỰ ĐỌC]. Lời đáp phải mang lại `cId` hoặc
  `commandId` **chứa** mã lệnh (`r.commandId.includes(h)`, GS:743-747) — hết 5 s không có ⇒ Panic ⇒ `glt` (GS:754-756).
- 🔴 **Chiến lược gửi lại** (GS:765-789) [TỰ ĐỌC]: `cbc cpc cst cdc cec cc cuc ctc cbu cx kcr kcur kur` — **gửi lại tới 100 lần**,
  chờ ack, `canBeDuplicated: true` ⇒ server phải **chống trùng theo `commandId`** (một lệnh đã áp thì lần gửi lại chỉ trả lời lại).
- Tối đa **3** loại lệnh đang chờ cùng lúc (`getMaxCommand`, GS:226-228) [TỰ ĐỌC].
- Ở sảnh client mở kênh `presence-7992-notify` (GS:626-631) và nghe `lue` trên kênh presence (GS:682-692); hỏi thông tin bàn theo mã
  thì mở `presence-<tId>-tbcu` (GS:246-287) [TỰ ĐỌC].

## 4. Lệnh client gửi (trong bàn)

`data` luôn có `serviceId`, `token`, `commandId` (+ `version`). Mọi lệnh dưới đây đi qua `_submitEventBy(lệnh, đáp, data)` (GS:722-760):
câu trả lời là khung **riêng** tên "đáp", `cId`/`commandId` chứa mã lệnh, hoặc `ep` (cũng khớp). Hạn 5 s.

| Lệnh | `data` thêm | Đáp | Khi nào client gửi | Nguồn |
|---|---|---|---|---|
| `pr` | — | `pr` | Sẵn sàng (nút, hoặc tự động nếu bật "tự sẵn sàng") khi `ac` có **9** | GS:790-792; DIR:98-102; WaitingState7992:161, 194 [TỰ ĐỌC] |
| `hr` | — | `hr` | Chủ bàn bấm bắt đầu khi `ac` có **10** | GS:793-795; DIR:103-110 [TỰ ĐỌC] |
| `cbc` | lần 1 `{nocIndex}` · lần 2 `{index, nocIndex}` | `pbc` | Bốc cái (§7.2): kéo 5 lá dư vào một nhóm = **nọc** (`nocIndex` 1-based), rồi bấm một nhóm khác = **nhóm lật cái** (`index` 1-based) | GS:796-805; DC:291-310 [TỰ ĐỌC] |
| `cdc` | — | `pdc` | Bốc nọc (`ac` có **6**) | GS:814-816; CPH:182-187 [TỰ ĐỌC] |
| `cec` | `{selectCard: <id lá trên tay>}` | `pec` | Ăn: chọn **lá của mình** để ghép với lá đang nằm (`ac` có **2**) | GS:817-821; CPH:188-196 [TỰ ĐỌC] |
| `cpc` | `{cardId}` | `ppc` | Đánh một lá (`ac` có **1**) | GS:806-810; CPH:162-170 [TỰ ĐỌC] |
| `cst` | — | `pst` | **Dưới** (bỏ quyền ăn lá vừa bốc; `ac` có **3**) | GS:811-813; CPH:171-181; CFG:432 [TỰ ĐỌC] |
| `cc` | — | `pc` | Chíu (`ac` có **5**) — không gửi lá: server biết ba lá cùng mặt | GS:822-824; CPH:197-205 [TỰ ĐỌC] |
| `kcr` | — | `pcs` | Bỏ chíu (`ac` có **13**) | GS:838-840; CPH:215-220 [TỰ ĐỌC] |
| `ctc` | `{cardId}` | `ptc` | Trả cửa sau khi chíu (`ac` có **7**) | GS:825-829; CPH:206-214 [TỰ ĐỌC] |
| `cbu` | — | `pu` | Báo ù (`ac` có **4**) | GS:830-832; CPH:150-157, 360-363 [TỰ ĐỌC] |
| `kur` | — | `pku` | Bỏ ù (`ac` có **16**) | GS:847-849; CPH:227-232 [TỰ ĐỌC] |
| `cuc` | — | `pu` | Chíu ù (`ac` có **14**) | GS:841-843; CPH:221-226 [TỰ ĐỌC] |
| `kcur` | — | `pcs` | Bỏ chíu ù (`ac` có **15**) | GS:844-846; CPH:233-238 [TỰ ĐỌC] |
| `cx` | `{type: [mã cước, …]}` — **mảng**, mỗi cước lặp đúng số lần (vd. 2 Lèo = `[21, 21]`) | `px` | Người ù bấm "Xướng" ở pha 9 | GS:833-837; PR:355-420 [TỰ ĐỌC] |
| `player-active` | — | (không chờ) | Mỗi `ACTIVE_TIME_BY_STATES[pha]` giây (30 s; pha 0: 2 s) khi app đang mở | GS:850-862; GD:739-745; CFG:72-84 [TỰ ĐỌC] |
| `clt` | — | `ltb` / `lg` | Rời bàn: ngay nếu `ac` có **8**, không thì "đăng ký rời" và gửi khi `ac` có 8 | GS:312-322 [TỰ ĐỌC] |
| `glt` | — | `mst` | Panic / mở lại app | GS:898-924 [TỰ ĐỌC] |

**`ac` — lệnh được phép** (chuỗi số nối `,`, client tách `split(",")` và so **bằng chuỗi**, GW:650-657) [TỰ ĐỌC]; bảng mã CFG:257-273:
`1` đánh · `2` ăn · `3` dưới · `4` báo ù · `5` chíu · `6` bốc · `7` trả cửa · `8` rời bàn · `9` sẵn sàng · `10` chủ bàn bắt đầu ·
`11` bốc cái · `13` bỏ chíu · `14` chíu ù · `15` bỏ chíu ù · `16` bỏ ù. Nút nào hiện là theo `ac` (GD:625-633). Có `6` hoặc `5` ⇒ tiếng
"tới lượt". `ac` đổi mà có `9` ⇒ client bỏ cờ "đã sẵn sàng" (GW:801-807).

## 5. Khung server gửi

### 5.1 Tên sự kiện và hai cái hẹn giờ của client
Mọi khung riêng của người chơi trong bàn đi qua **một bộ xử lý**: `this.playerState = _parseUserData(data)` rồi `renderPlayerState`
(GS:554-560; BTD:247-248) [TỰ ĐỌC]. Client đăng ký 28 tên (GS:392-504): tên nào cũng được, **chỉ khác ở hai cái hẹn**:

| Nhóm | Tên | Hẹn giờ client bật sau khi nhận | Nguồn |
|---|---|---|---|
| Đáp hành động | `ppc pdc pec pst ptc px pc pcs peu pku` | **phải có `ptu` riêng trong 1,5 s**, không thì Panic | GS:404-443, 561-572 [TỰ ĐỌC] |
| Đổi pha | `ws prs hrs ise bce dse pse pu xse sse fse ese` và cả **`ptu`** | **phải có khung riêng mang pha kế tiếp** (bảng §7) trước `nt − svt + 1 s`, không thì Panic (pha 6 chấp nhận chính nó ⇒ mỗi khung pha 6 đều "trả" cái hẹn này) | GS:450-500, 573-621 [TỰ ĐỌC] |
| Khác | `pr hr pbc ntc` | không hẹn | GS:395-403, 447-449 [TỰ ĐỌC] |

⇒ Server: mỗi lệnh đã áp gửi khung đáp đúng tên (bảng §4) cho **mọi** ghế đang xem (người gửi nhận kèm `cId`), rồi `ptu` cho mọi ghế;
mỗi lần đổi pha gửi một khung đổi pha. [SUY] cho tên khung đổi pha từng pha: `ise`(3) `bce`(4) `dse`(5) `pse`(6) `pu`(7) `xse`(9)
`sse`(10/11) `fse`(12) `ese`(13) `ws`(0) — client không phân biệt.

### 5.2 Khung khác trong bàn
- `jtr` (vào bàn, GS:693-721) [TỰ ĐỌC]: `{groupId: <tId>, <userId>: <người>, <tId>: <bàn>, cId}` — người ở `data[userId]` hoặc
  `data.player`, bàn ở **`data[data.groupId]`**; thiếu một trong hai ⇒ Panic. Phát `JOIN_TABLE_SUCCESS` ⇒ `makeScriptJoinTable` (GW:280-381).
- `mst` (đáp `glt`, GS:925-958): người ở `data[userId]`/`data.player`; có `tbId`/`tId` ⇒ bàn ở `data[tbId]`, vào lại bàn (`makeScriptResume`,
  GW:383-453); không ⇒ phòng ở `data["7992"]`, về sảnh. `le` của người và bàn bị xoá khi nối lại.
- `psu` / `pnu` (riêng): danh sách người `ps` — client **tự tính** ai vào/ai ra bằng cách so `ps` với lần trước (BGS:1608-1630); `ac` đi kèm
  được đọc (GW:629-631).
- `ltb` / `lg`, `ep` (§10), `chat-message`, `chat-history`: như HX §5.6-5.8.

### 5.3 Khung riêng là "toàn bộ trạng thái người nhận thấy", nhưng có ô **một-lần**
Client so nhiều ô với giá trị lần trước (`_lastAp`, `_lastAc`, `_lastPsp`, `_lastPbc`, `_lastEcc`, `_lastRc`, `_lastNi`, `_lastBc`,
`_lastUps`, `_lastPspe`, `_currState`, GW:29-111) — gửi lại không sao. **Các ô một-lần thì mỗi lần có mặt là một hoạt cảnh**: `dc`, `ec`,
`pc`, `cc`, `tc`, `apc`/`ic`, `skc`, `np`, `epc`, `ub` (GW:873-1015, 1065-1075, 1286-1302, 1343-1357) ⇒ chỉ được có mặt trong **đúng khung kể
việc đó**. `gn` đổi (hoặc `cs` = 13) ⇒ client xoá mọi thứ của ván (GW:1561-1563).

## 6. Ngữ pháp trạng thái người chơi

Hàm `makeScriptPlayerState(người, bàn)` (GW:1526-1675) [TỰ ĐỌC]. Ô "người" (P) trừ khi ghi "bàn" (T).

| Ô | Ngữ pháp | Ý nghĩa / client làm gì | Nguồn |
|---|---|---|---|
| `cs` | `"pha:st:nt"` | đổi pha (bảng §7) | GW:229-255; GS:185-191 |
| `gn` | chuỗi | số ván ("#…"); đổi ⇒ xoá ván | GW:1561-1567 |
| `svt`, `clt` | số | đồng hồ server / client (svt lấy từ phong bì) | GS:554-560 |
| `ram` (T, rồi P) | số | "Bàn chơi thắng tối đa" — nhãn `maxWin` | GW:1553-1554; GD:419, 694-696 |
| `pi` | `eui:tên:avatar:tiền/100:env:ghếBE:chủBàn:sẵnSàng:đangChờ` | chính mình (ghế client 1); **tiền × 100** khi đọc | GW:178-187, 506-521 |
| `ps` (T) / `psu` (P) | các mục `eui:tên:avatar:tiền/100:ghếBE:chủBàn:sẵnSàng:đangChờ` nối `,` | người khác; `đangChờ` = 1 ⇒ ngồi xem | GW:178-187, 218-227, 257-271 |
| `rp` | `eui,eui` | ai đã sẵn sàng | GW:754-767 |
| `wt` | `"st:nt"` | đồng hồ chờ ở pha 0 | GW:687-730 |
| `ac` | `n,n` | lệnh được phép (§4) | GW:801-807 |
| `ap` | `"eui:st:nt"` | người đang tới lượt + đồng hồ (bỏ qua nếu bằng lần trước) | GW:667-685; GD:521-542 |
| `pbc` | `eui` | người bốc cái + đồng hồ | GW:809-834; DEAL:186-240 |
| `bc` | `"euiBốc:index:idLáLật:eui|nhóm,eui|nhóm,…"` | kết quả bốc cái: lật lá `idLáLật` ở nhóm `index`; mỗi người nhận nhóm nào; ai nhận nhóm `index` là **người cầm cái** | GW:1359-1406; DEAL:78-169 |
| `ni` | số | nhóm thành nọc (1-based) | GW:1359-1371 |
| `rc` | số | số lá nọc còn; `1` ⇒ client hiểu "bốc lá nọc cuối" (`isDrawLastCard`) | GW:836-847, 1461 |
| `hc` | `lá;lá|a:b;a:b|t;t` | **bài mình**: trên tay `|` cặp đã ăn (`lá mình:lá ăn`, chíu là 4 lá `a:b:c:d`) `|` lá ở cửa trì của mình | GW:1327-1341 |
| `ohc` | pha 5: `eui:sốLá,…` · pha ≥ 6 và lúc vào/nối lại: `eui|sốLá|cặp ăn|cửa trì,…` | **người khác: chỉ số lá** | GW:849-871, 1227-1238 |
| `dc` + `ct` | `"eui:idLá"` + `"idLá:st:nt"` | một-lần: ai bốc lá gì + đồng hồ của lá | GW:912-932; PLAY:289-328 |
| `ec` | `"eui:lá mình:euiBị:lá bị ăn"` | một-lần: ăn | GW:934-950; PLAY:197-236 |
| `pc` + `ct` | `"eui:idLá"` | một-lần: đánh | GW:952-973; PLAY:238-287 |
| `cc` | `"eui:l1:l2:l3:euiBị:lá"` | một-lần: chíu | GW:975-991; PLAY:330-383 |
| `tc` + `ct` | `"eui:euiNhận:idLá"` | một-lần: trả cửa | GW:993-1015; PLAY:385-429 |
| `apc` | `"eui:st:nt"` | một-lần: có người đang được quyền chíu (đồng hồ chíu ở ghế đó) | GW:873-899; PLAY:92-118 |
| `ic` | số | một-lần, chỉ gửi **người bị chíu**: "Có người đang chíu." | GW:889-893 |
| `skc` | khác rỗng | một-lần: tắt đồng hồ chíu của mình ("Người khác đã bỏ chíu!") | GW:901-910; PLAY:120-128 |
| `epc` | `idLá,…` | một-lần: tắt đồng hồ trên các lá | GW:1065-1075 |
| `ups` | `"eui:idLáÙ:làChíu,…"` | người báo ù theo thứ tự; **người cuối là người được ù** | GW:1017-1041; SRS:43-83 |
| `psp` | `eui,…` | người **bị báo** (mặt "báo") | GW:789-799; GD:642-649 |
| `pspe` | `"eui|mãLỗi|lá:lá|kiểuViệc"` | báo cho cả bàn: ai vừa phạm lỗi gì khi làm gì (`kiểuViệc` CFG:424-433) | GW:1304-1325; PLAY:167-195 |
| `ecc` | `mã,mã` | lỗi của **mình** (chỉ hiện nếu mình đang chơi) | GW:1271-1284; PLAY:139-150 |
| `ub` | `"cóBỏÙ|mã,mã"` | một-lần: cảnh báo "nếu Ù bạn sẽ phạm lỗi…" / "Bạn đã bỏ Ù lần trước" | GW:1286-1302; PLAY:152-165 |
| `np` | `eui,…` | một-lần: người mới vào | GW:1343-1357 |
| `nas` | `eui:ghếBE,…` | đổi chỗ ngồi (bàn 2 người) | GW:732-752 |
| `lc`, `ncs`, `oncs` | `idLá` · `lá;lá` · `eui|lá;lá,…` | chỉ lúc vào/nối lại: lá đang nằm cuối, các "lá bốc" đang trên bàn | GW:1208-1269 |
| ô kết quả | `ch xc nc psc txc xt xr wam pwa bam sr pspb` | §9 | GW:1095-1206, 1408-1524 |

**Ghế** (GW:51-56, 189-211): ghế BE 1–4; client tự xoay để mình ở ghế 1 (`MAP_CLIENT_SEAT_BY_BE_SEAT`); bàn 2 người ⇒ đối thủ luôn ở ghế
client 3. [SUY] thứ tự đi = thứ tự ghế BE tăng dần, vòng tròn (ảnh luật: "ngược kim đồng hồ").

## 7. Vòng đời ván

### 7.1 Pha và pha kế tiếp mà client chờ (GSC:11-24; GS:82-155; CFG:73-84, 123-136) [TỰ ĐỌC]

| `cs` | Tên | Pha kế client chấp nhận | Client làm | Ghi chú |
|---|---|---|---|---|
| 0 | WAITING | 1 | chờ, mời, sẵn sàng; hiện mã bàn | đồng hồ `wt` |
| 1, 2 | PLAYER_READY / HOST_START | 1, 2 / 3 | | [SUY] server có thể không dùng |
| 3 | INIT_GAME | 4 | xoá ván cũ, ẩn hộp mời | |
| 4 | BOC_CAI | 5 | chia 5 nhóm, người bốc cái kéo/lật (§7.2) | |
| 5 | DEAL_CARD | 6 | xoè bài (`hc` + `ohc` dạng `eui:n`) | |
| 6 | PLAYING | 6, 7, 10 | lượt chơi (§4, §6) | |
| 7 | CHO_U | 8 | hiện người báo ù (`ups`), chờ ù đè | |
| 8 | END_CHO_U | 9 | | |
| 9 | XUONG | 10, 11 | người ù mở bảng xướng; mọi người được xem nọc + bài người khác (§9) | |
| 10 | VERIFY_RESULTS | 11 | | |
| 11 | SHOW_RESULTS | 12 | hiệu ứng cước đã xướng; "Hoà cả làng" | |
| 12 | FINISH | 13 | bảng kết quả, tiền thắng thua | đồng hồ đóng bảng |
| 13 | END_GAME | 0 | xoá ván | |

### 7.2 Bốc cái [TỰ ĐỌC DEAL, DC; ẢNH IMG-HD4]
Pha 4: client dựng **5 nhóm** + **lá dư** (DC:143-148). Người bốc cái (`pbc`) kéo lá dư thả vào một nhóm ⇒ `cbc {nocIndex}`; rồi chạm một
nhóm khác ⇒ `cbc {index, nocIndex}` (DC:291-310). Server trả `ni` (nhóm thành nọc) và `bc` (lật lá trên cùng của nhóm `index`, nhóm nào
về ai). Ảnh luật: "chia thành 5 phần mỗi phần 19 quân, … riêng người cầm cái là 20 quân và là người đi đầu tiên. Phần bài dư còn lại gọi là
nọc." Tiếng lật cái theo vị trí người cầm cái so với người bốc: cùng ghế khi lá lật là Chi Chi / 5 / 9; đối diện 3 / 7; bên phải 2 / 6;
bên trái 4 / 8 (DEAL:290-357) ⇒ luật đếm cái theo hàng lá lật.

## 8. 🔴 Lá úp — client đọc gì, server không được gửi gì

- **Bài trên tay chỉ xuống chính ghế đó** (`hc`). Người khác chỉ có **số lá** (`ohc` — `_parseCardGroup(…, true)` vứt danh sách và lấy số,
  GW:1327-1341). Cặp đã ăn và lá ở cửa trì là bài **ngửa** — gửi cho mọi người.
- **Nọc không bao giờ xuống client** trước pha 9; client chỉ biết số lá `rc`.
- **Xem nọc / xem bài người khác** chỉ ở pha 9 (XUONG): `nc` (nọc còn lại) và `psc` (bài của **mọi ghế không ù**) được gửi; client chỉ
  bật nút xem khi `nc` và `psc` đều có và mình không phải người ngồi xem (SRS:84-98; CPH:241-299) [TỰ ĐỌC]. Bài người ù (`xc`) gửi mọi
  người từ pha 9.
- Pha 4: lá lật cái (`bc`) là bài ngửa cho cả bàn. Lá bốc từ nọc (`dc`) là ngửa cho cả bàn.
- Người ngồi xem (`đangChờ` = 1): không có `hc` [SUY — client đếm người chơi theo `isReady` và coi mình là "viewer" khi chưa sẵn sàng,
  GW:769-787].

## 9. Xướng và kết quả

### 9.1 Bảng cước (CFG:305-335; số điểm / dịch từ IMG-CU1…7) [TỰ ĐỌC, ẢNH]

| Mã | Cước | Điểm | Dịch | Chọn số lần (RI `w`) | Bắt buộc xướng |
|---|---|---|---|---|---|
| 1 | Suông | 2 | 0 | | — (xướng Suông thì không xướng gì khác) |
| 2 | Thông | 3 | 1 | | |
| 3 | Trì | 3 | 1 | | |
| 4 | Thiên Ù | 4 | 1 | | ✔ |
| 5 | Địa Ù | 4 | 1 | | |
| 6 | Chíu | 3 | 1 | ✔ (tối đa 5) | |
| 7 | Chíu Ù | 4 | 1 | | ✔ |
| 8 | Bòn | 3 | 1 | ✔ (tối đa 5) | |
| 9 | Ù Bòn | 4 | 1 | | ✔ |
| 10 | Thiên Khai | 3 | 1 | ✔ (tối đa 5) | |
| 11 | Phá Thiên | 12 | 9 | | |
| 12 | Bạch Thủ | 4 | 1 | | ✔ |
| 13 | Bạch Thủ Chi | 6 | 3 | | ✔ |
| 14 | Thập Thành | 12 | 9 | | |
| 15 | Bạch Định | 7 | 4 | | |
| 16 | Tám Đỏ | 8 | 5 | | |
| 18 | Cá Lội Sân Đình | 20 | 17 | | |
| 20 | Kính Tứ Chi | 12 | 9 | | |
| 21 | Lèo | 5 | 2 | ✔ (tối đa 4) | |
| 22 | Tôm | 4 | 1 | ✔ (tối đa 4) | |
| 23 | Hoa Rơi Cửa Phật | 20 | 17 | | |
| 24 | Ngư Ông Bắt Cá | 30 | (ảnh không ghi) | | |
| 25 | Nhà Lầu Xe Hơi Hoa Rơi Cửa Phật | 30 | (ảnh không ghi) | | |

Không có mã 17, 19. Client gộp **Địa Ù + Chíu Ù** thành "Địa Chíu Ù" khi hiện (CFG:443-445; UT:58-141). Bảng số lần (SN) có 5 nút, nút 5 chỉ
bật cho mã 10 (PR:319-325; SN:96-99) ⇒ client chỉ cho xướng **tối đa 4** Chíu / Bòn (ảnh luật nói tối đa 5) — server vẫn tự kiểm số lần.

**Điểm tổng** [ẢNH IMG-TT]: một cước ⇒ điểm của cước đó; nhiều cước ⇒ **điểm cước lớn nhất + tổng dịch các cước còn lại** (mỗi lần lặp
tính một lần dịch: "2 Lèo (4 dịch)").

### 9.2 Ô kết quả (GW:1095-1206, 1408-1524) [TỰ ĐỌC]

| Ô | Pha có | Ngữ pháp |
|---|---|---|
| `xc` | 9, 11, 12 | `"euiÙ|chắn;chắn|cạ;cạ|lẻ;lẻ"` — bài người ù chia nhóm; mỗi nhóm `a:b` |
| `ch` | 9, 11, 12 | `"chắnSángLên|lẻSángLên"` — lá tô sáng |
| `nc` | 9 | `lá;lá` — nọc còn lại |
| `psc` | 9 | `"eui|lá;lá,…"` — bài ghế khác |
| `txc` | 9 | `"trạngTháiThông|tênNgườiMới,…"` — vì sao không được xướng Thông (CFG:359) |
| `xt` | 11, 12 | `"cướcĐúng:…|cướcSai:…|điểmGốcĐặtLại|điểmĐược|điểmCuối|điểmQuá|điểmBáo|điểmÙTốiThiểu|điểmPhạt"` (9 phần nối `|`) |
| `xr` | 11, 12 | `mã:mã` — cước đã xướng |
| `wam` | 11, 12 | tiền thắng/thua **của mình** (số, xu) |
| `pwa` | 12 | `"eui:tiền,…"` — tiền của người khác |
| `bam` | 12 (cũng T) | tiền bàn (mức cược) |
| `sr` | 11, 12 | `"kếtQuả|euiPhạmLỗi|…|lỗiHoà"`; `kếtQuả` = 0 và không `lỗiHoà` ⇒ "Hoà Cả Làng" |
| `ecc` | 12 | mã lỗi phạm trong ván (PF "Phạm lỗi: […]") |
| `pspb` | 12 | `eui,…` — người **đền làng** ván này ("Ván này [%s] đền làng") |

PF hiện (PF:236-421): cước đúng ("Ù BÁO RỒI!" nếu không có), "Xướng Sai: …", "Phạm lỗi: […]", "(Treo tranh)" khi `lỗiHoà` ≠ 0,
"(Xướng dưới N điểm)" khi `điểmĐược < điểmÙTốiThiểu`, "N ĐIỂM" phạt, tổng điểm, đền làng, tiền +/−.

## 10. Mã lỗi, lỗi "bắt báo"

**`ep`** — mảng, phần tử cuối `{code, commandId|cId, metaData?}` (như HX §5.7). Mã riêng của Chắn (CFG:35-71) [TỰ ĐỌC]:
`0021` bàn không tồn tại · `0032` không đủ tiền chơi tiếp · `0046` phòng đầy · `0047` sai lượt · `0048` lỗi bắt đầu · `0049` sai số tiền ·
`0051` đuổi vì không sẵn sàng · `0052` đuổi chủ bàn không bắt đầu · `0053`/`0054` đuổi vì ngồi chờ lâu · `0055` không lấy được ví ·
`0056` "ngồi xem 2 ván liên tiếp" · `0020` bàn đầy · `0057` không đủ tiền tạo bàn · `0070` ván đã bắt đầu, đợi ván sau · `0097` bàn tạm ẩn ·
`0012` bàn tạm khoá. Lỗi lệnh trong ván (CFG:274-288, DIR:309-314 hiện chữ): `199`/`0121` quân bài không hợp lệ · `0118` không đủ điều kiện
chíu · `0119` không đủ điều kiện ù · `0120` đang bị bắt báo · `0123` không được rút nọc tiếp · `0127` đã báo ù rồi · `0128` không được
xướng · `0129` đã xướng rồi · `0122 0124 0125 0130` "Đã có lỗi xảy ra".

**Lỗi bắt báo** (`CODE_0101…0132`, CFG:372-391; nội dung và hậu quả ở §12.6) — gửi qua `ecc`, `ub`, `pspe`, `sr`:
`0101` ăn rồi đánh đúng quân đó · `0102` ăn cạ đánh quân cùng hàng · `0103` đánh cạ khi đã ăn cạ · `0104` đánh cả đôi chắn ·
`0105` bỏ chắn đánh chắn · `0106` ăn cạ chuyển chờ · `0107` ăn chọn cạ · `0108` ăn một quân rồi lại ăn/chíu quân cùng hàng ·
`0109` ăn treo tranh · `0110` bỏ cạ ăn cạ · `0111` bỏ chắn ăn cạ · `0112` bỏ chắn ăn chắn · `0113` chíu được nhưng ăn thường ·
`0114` có chắn cấu cạ · `0115` đánh cạ ăn cạ · `0116` đánh rồi ăn cạ cùng hàng · `0117` đánh rồi ăn đúng quân đó · `0130` bỏ chíu ·
`0131` bỏ ù · `0132` bỏ chíu ù.

## 11. Sảnh, tạo bàn, mời, chơi lại, lịch sử

Phần lớn mục này là **[AGENT]** (trinh sát chỉ-đọc 2026-11-07; viết tắt thêm: RL/RIT/LB = `C/r003/RoomList7992.ts` /
`RoomItem7992.ts` / `Lobby7992.ts`, PCT/PQJ/PCJ/PSM/PRM/PI/PHI/HI = `C/r005/PopupCreateTable/QuickJoin/ConfirmJoinTable/StartMatch/Rematch/
Invite/History/HistoryItem7992.ts`, WS = `C/r006/WaitingState7992.ts`, LGI = `C/r002/LastGameInfo7992.ts`, SR = `CC/r003/serviceRest.ts`).
Dòng nào đánh [TỰ ĐỌC] là người lập đã tự mở. Phải tự đọc lại phần [AGENT] trước khi cài.

### 11.1 Khớp câu trả lời
Trả **`cId`** ở mọi câu trả lời là cách duy nhất thoả mọi bộ khớp: `jtr`, `ltb`, `lg` khớp **chỉ** `data.cId == id` (BGS:1170, 1178;
BBS:160-176); `_submitEventBy` đọc `commandId || cId` và `includes` (GS:743-746) [TỰ ĐỌC]; `mst` so `===` (GS:914-915) [TỰ ĐỌC].
`ep` kết thúc mọi lần chờ. Trong lúc một lệnh vào bàn còn chờ, client **bỏ im** mọi lệnh vào bàn khác (BGS:1162-1163).

### 11.2 Lệnh
| Lệnh | `data` thêm | Gửi khi | Đáp |
|---|---|---|---|
| `cjg` | `env: 1, lang` | mở game (BGS:584-591) | `client-join-game-result` (hoặc `jtr`/`nlr`/`jgs`/`jrr`/`jtrm`, GS:235-245) — phòng ở `data["7992"]`; **`extendData` (hoặc `userInfo`) phải có `mdu.av`**, thiếu thì client ném lỗi (BTD:783); có `userInfo.tableId` ⇒ vào thẳng bàn (BGS:538-562) |
| `cjti` | `env, lang, tableId, bet, matchTime` | thay `cjg` khi localStorage có lời mời `INTEGRATION_ACCEPT_INVITATION` (BTD:285-300; BGS:593-603) | như `cjg` |
| `cct` | `betAmount, capacity, type, groupId, lang` | nút "Tạo" (PCT:284-302; GS:292-311 [TỰ ĐỌC]) | `jtr` |
| `cqjt` | `type, groupId, lang` | nút "Đồng ý" ở hộp "Tìm bàn" (PQJ:188-210; GS:323-339 [TỰ ĐỌC]) | `jtr` |
| `cjt` | `groupId, lang` | bấm một ô nhóm bàn ở sảnh (RIT:133-139; GS:340-352 [TỰ ĐỌC]) | `jtr` |
| `gtc` | `code` | gõ đủ 4 số mã bàn (LB:130-144) — **bị gửi 2 lần** (sự kiện bàn phím bắn đôi) | `tbci` (GS:379-391, 634-672 [TỰ ĐỌC]) rồi client mở kênh `presence-<tId>-tbcu` |
| `cjtc` | `code, lang` | "Bắt đầu" ở hộp xác nhận vào bàn theo mã (PCJ:93-101; GS:353-366 [TỰ ĐỌC]) | `jtr` |
| `pag` | `luatUType, denLangType, betAmount, lang` | nút "chơi lại ván trước" (LGI:122-125; GS:871-888 [TỰ ĐỌC]) | `jtr` |
| `glr` | — | mở hộp hướng dẫn (PH:68-81 [TỰ ĐỌC]) | `glr` → `data["7992"].hiln` (DIR:88-97, 408-424 [TỰ ĐỌC]) |
| `cjr` / `clr` | `roomId` / — | có mã (DIR:71-87) nhưng **không giao diện nào gửi** | `jrr` / `lrr` |
| `player-active` | — | sảnh 30 s; bàn theo pha (2 s ở pha 0, 30 s pha khác) | không |

**Giá trị trong `cct` / `cqjt`:** `type` = luật ù 1–4 (`GAME_RULES ["Tự do","4-11","Suông","4-7"]`, CFG:401); `groupId` = id của **một mục sảnh**
trong `rl`/`rln`/`lr` — mục đầu tiên có `denlang` bằng nút đền làng đang chọn và có luật `type` (PCT:354-365; không có ⇒ −1, hiện "Bàn chơi tạm
ẩn"); `betAmount` = `matchBets[type][denlang][i]` = **100 × số trong `bln`** (DS:106-122); `capacity` **người chơi không chọn** = số lớn nhất
trong cỡ bàn của mục sảnh cho luật đó (PCT:377-381). Tên sảnh "Nhà tranh / Mái ngói / Biệt phủ" lấy từ `ti[5]` (CFG:406; GD:422 [TỰ ĐỌC]).

**Mời** (REST, GD:425-435 → DIR:358-380 [TỰ ĐỌC] → BGS:1784-1797): `POST action/invite` (đường **tương đối với trang**, SR:166), header
`Authorization: <token>`, thân `{serviceId:"7992", tableId, moneyMin: 10*bet, bet, matchTime: 0, version: 1, env: 1}` (`tableType` undefined
⇒ rơi khỏi JSON); client bỏ qua câu trả lời. Bàn có `cd` (bàn riêng có mã) ⇒ ẩn nút mời (GD:446 [TỰ ĐỌC]; WS:83).

### 11.3 Dữ liệu phòng (DIR:387-596 [TỰ ĐỌC])
- **Sảnh** `rl` / `rln` / `lr`: mục nối `,`: `idSảnh:bật:R;R;…:đềnLàng:sốNgười`, mỗi `R` = `luật|cỡBàn|điểmTốiĐa|hệSốCược|điểmTốiThiểu`
  (DIR:493-522). `bật` truthy = bật. `rln` còn dựng danh sách luật động (mục `bật` = 1, DIR:534-542). `rl` chỉ dùng khi không có `rn`/`rln`.
- **`bln`** (mức cược): `luật|đềnLàng:b;b|đềnLàng:b;b,…`, mỗi `b` × 100 (DS:109-120).
- **`grn`** (hoặc `lu` trong dữ liệu phòng) — nhóm bàn, mục nối `,`, ô `:` (DIR:544-565): `0` groupId · `1` luật · `2` maxSeat · `3` tiền bàn
  **×1000** · `4` maxAmount ×1000 · `5` tổng người · `6` cỡ bàn · `7` số người · `8` **0 = bật** (ngược với cờ của sảnh; CFG:400) · `9` minAmount
  ×1000 · `10` đền làng · `11` countPlayerFrom. `grr`: groupId bị tắt.
- **`ts`** (và `lue` = `data["7992"].data.ts`): `groupId|tableId:sốNgười;…,…` — bàn đang chơi của mỗi nhóm; nhóm > 4 bàn bị bỏ cả (RIT:321-323;
  CFG:435).
- **`hiln`**: `idSảnh:luật|cỡBàn|MinReserve|MaxReserve|đềnLàng;…,…` — hiện "xMin – xMax" ở bảng tiền vào bàn (PH:83-98).
- **`cp`**: lưu nhưng không dùng. `rn`: lưu, không hiện.
- Lồng khác nhau: `lu`, `state-updated`, `lue` để phòng ở `data["7992"].data`; `ltb`, `mst`, `jrr`, `lrr`, `glr`, đáp `cjg` để ở `data["7992"]`.

### 11.4 Bàn: `jtr`, `ti`, `tbci`/`tbcu`, `rh`, `ltb`
- `jtr` (§5.2): bàn có `bam` (tiền bàn), `cd` (mã mời, chỉ bàn riêng), `tp` (luật), `mp` (số ghế), `ti`, `tableId`/`tId` (**bắt buộc**), `ram`,
  `dtp` (đền làng 1/2), `ps`, `cs`; người có `pi` (**bắt buộc**), `cs`, `gn`, `tId`/`tbId` (**bắt buộc** — tên kênh bàn), `wt`, `rp`, `ac`, `ram`, bài.
- **`ti`** = `tiềnBàn(/100):luật:sốGhế:sốNgười:sốSẵnSàng:loạiSảnh` (GS:263-282, 643-670 [TỰ ĐỌC]; GW:308-312).
- **`tbci`** / **`tbcu`**: `{cs: "pha:đồngHồ", ti, tId, dtp (tbci)}` — thiếu `cs` hoặc `ti` thì bỏ (GS:263-282, 643-670 [TỰ ĐỌC]).
- **`rh`** (chơi lại): `luật:tiềnBàn:maxBet:đềnLàng` trong đáp `cjg` và trong `ltb` (GS:863-870; DIR:655-666 [TỰ ĐỌC]); rỗng ⇒ ẩn nút.
- **`ltb`**: `{cId?, "7992": phòng?, rh}` — có phòng ⇒ về danh sách bàn; không ⇒ client gửi lại `cjg` (BBS:184-195). `ltb` không mời mà tới
  cũng được xử lý ⇒ dùng để **đưa người ra khỏi bàn**. `lg` ⇒ đóng game.

### 11.5 Sẵn sàng, chủ bàn, đuổi
- Pha 0 → 1 → 2 → 3 (GS:84-98 [TỰ ĐỌC]); các khung `ws prs hrs ise` bật hẹn `nt − svt + 1 s` ⇒ `nt` phải là số.
- Ai có `9` trong `ac` thấy nút Sẵn sàng; tự sẵn sàng gửi `pr` một lần khi `ac` có 9 (WS:191-196). Nút Bắt đầu (hộp PSM) chỉ hiện cho
  **chủ bàn khi số người > 1**, bật khi `ac` có 10 (PSM:213, 244-251); hộp mời ở bàn riêng theo `ac` có 10 (PI:179-182, 301-305).
- **Mã đuổi** `0051 0052 0053 0054 0056` client chỉ hiện chữ (PM:94-121) ⇒ server gửi tiếp `ltb` để đưa ra. **Không** dùng `0027 0033 0034`
  (thoát cả game, DIR:290-293 [TỰ ĐỌC]).
- Người thứ 5 phải bị từ chối (`0020`/`0046`) — sơ đồ ghế chỉ có ghế BE 1–4 (GW:51-56, 189-198 [TỰ ĐỌC]).
- Người ngồi xem: từ pha 3 tới 13, người **chưa sẵn sàng** hiện "đang chờ" (GW:634-648, 769-787 [TỰ ĐỌC]).
- **PopupRematch** không gửi gì: hiện ở pha 12 khi `sr` kết quả = 0 (hoà) và mình đang chơi (FinishState7992:56-66; PRM:116-135).

### 11.6 Lịch sử (REST)
`GET <API_URL>history/getUserHistoryChan?gameId=ktc_7992&size=5&curPage=N`, header `Authorization: <token>` (PHI:230-246; CFG:417-423).
Đáp `{data: {curPage, totalPage, resultList: […]}}`; danh sách rỗng ⇒ "Bạn chưa có Lịch Sử Chơi nào." Mỗi dòng (HI:102-167; PHI:353-502):
`gameNum, time, tableBet, tableType, totalPlayer, winLoss, bustedType (1/2), playerWinCards ("x|chắn|cạ|lẻ"), cardsHighlight, mainCuoc
{id, point}, subCuocs[], xuongInvalids[] (bắt buộc), allXuongPoint, allErrorPoint, uPhatPoint, uMinPoint, point, playerWinErrors[],
punishedInfo {errorCode, cardIds[]}, otherPunishes[], allBao, isPlayerU, ram, limitBustedTimes`. `ram` = 0 ⇒ client hiện "Bàn chơi thắng
tối đa x N tiền bàn" theo `limitBustedTimes` (PHI:457-465).

### 11.7 Đơn vị tiền (bẫy)
`grn` ×1000 · `bln`, `ti[0]`, tiền trong `pi`/`ps` ×100 · `bam`, `ram`, `wam`, `pwa`, `rh`, lịch sử: số thẳng. Server phải giữ các số hiện ra
khớp nhau. `minAmount`/`maxAmount` của ô nhóm, `maxScore`/`multBet`/`minScore` của luật: client đọc nhưng **không hiện** — nghĩa chưa rõ.

## 12. Luật (ảnh luật — bundle không có mã luật; client không tự tính ù, cước, tiền)

### 12.1 Chia bài và lượt [ẢNH IMG-HD4]
Tối đa 4 người. 100 lá chia 5 phần × 19; mỗi người một phần; người cầm cái 20 lá và đi đầu; phần dư là nọc. Hành động:
**Ăn** (10 s) lá mình bốc hoặc lá cửa trên vừa đánh/dưới, ghép với một lá trên tay thành chắn/cạ · **Bốc** nọc nếu không ăn · **Đánh**
(10 s) một lá xuống cửa trì sau khi ăn · **Dưới**: bốc mà không ăn thì nhường quyền ăn cho cửa dưới · **Chíu** (5 s, cả khi chưa tới
lượt): có 3 lá giống hệt trên tay, người khác đánh/bốc ra lá thứ 4 · **Trả cửa** (10 s): đánh một lá thế vào chỗ vừa chíu · **Bỏ chíu**.

### 12.2 Ù [ẢNH IMG-HD4]
12 s để ù khi **19 lá của mình (kể cả lá đã ăn) + 1 lá vừa bốc từ nọc (bất kỳ ai bốc)** thành **10 cặp chắn/cạ, có từ 6 chắn**.
**Ù đè**: nhiều người cùng báo ù — ưu tiên lá bốc trước; cùng lá: người ở cửa trì → người chíu ù → theo ngược kim đồng hồ. **Chíu ù**:
như chíu nhưng lá chíu chính là lá ù. **Bỏ ù**: ù được mà không ù; bỏ rồi về sau ù ⇒ phạt 12 điểm (luật 4-11, 4-7, tự do có đền làng).
Chíu / chíu ù ở bất cứ cửa nào. **Hoà**: nọc còn 1 lá mà chưa ai ù; mọi người bị báo; người ù xướng bị âm điểm và mọi người còn lại bị báo.

### 12.3 Bốn luật ù, đền làng [ẢNH IMG-HD1]
**Ù Suông**: hệ thống tự xướng Suông · **Ù Tự do**: xướng tự do đúng luật · **Ù 4-7**: ù phải ≥ 4 điểm, không thì phạt 7 điểm ·
**Ù 4-11**: như trên, phạt 11 điểm. **Đền làng**: người bị báo trả thay cả làng · **Không đền làng**: người bị báo chỉ trả cho người ù.
Bảng ảnh: Suông — không đền làng; Tự do — có / không; 4-7 — không; 4-11 — có. "Tiền vào bàn" = "… tiền bàn" (hệ số do server gửi qua
`hiln`, PH:83-98); "Thắng tối đa" = **Tiền vào bàn × số người cùng chơi**. Client: `GAME_RULES ["Tự do","4-11","Suông","4-7"]` theo
`type` 1–4 (CFG:401; PH:21-26), `DEN_LANG {1: có, 2: không}` (CFG:402-405).

### 12.4 Cước [ẢNH IMG-CU1…7] — điểm/dịch ở §9.1
Suông: tròn bài toàn chắn/cạ, ≥ 6 chắn, không cước đặc biệt · Thông: ván trước ù và xướng đúng (kể cả treo tranh xướng đúng) thì ván này
ù được xướng Thông; ván trước hoà, xướng sai, bỏ ù, ù báo, treo tranh + xướng sai ⇒ không; người mới vào bàn không được Thông · Trì: ù lá
ở cửa trì do mình bốc, hoặc người khác chíu rồi trả cửa mà mình chíu ù · Thiên Khai: 4 lá giống nhau trên tay khi mới lên bài (tối đa 5) ·
Chíu: có ăn quân do chíu (mỗi lần chíu một Chíu, tối đa 5) · Bòn: có sẵn một chắn, hạ xuống ăn thành 2 chắn giống nhau (tối đa 5) ·
Thiên Ù: người cầm cái (20 lá) tròn bài ngay sau chia · Bạch Thủ: 5 chắn + 4 cạ + 1 què, ù quân què thành chắn thứ 6 (Thiên Ù Bạch Thủ: 6
chắn + 4 cạ) · Địa Ù: ù khi chưa qua cửa trì — ù lá bốc nọc đầu tiên, hoặc chíu ù khi nọc chưa bốc lá nào ("Địa Chíu Ù") · Ù Bòn: bốc
được lá ăn Bòn và tròn bài ù luôn (không đếm vào số Bòn) · Tôm: có Tam Vạn, Tam Sách, Thất Văn (tối đa 4) · Lèo: có Cửu Vạn, Bát Sách,
Chi Chi (tối đa 4) · Chíu Ù: có 3 lá giống nhau, ù lá thứ 4 (Chíu Ù thì không xướng Chíu) · Bạch Thủ Chi: Bạch Thủ bằng Chi Chi (xướng
Bạch Thủ là sai) · Bạch Định: toàn quân đen · Tám Đỏ: đúng 8 quân đỏ · Thập Thành: 10 chắn · Phá Thiên: lên bài không có chắn nào mà vẫn
ù · Kính Tứ Chi: 4 Chi Chi là đỏ, còn lại đen · Cá Lội Sân Đình: dưới chiếu ăn Ngũ Vạn – Chùa (chắn hoặc cạ), ù Trì Bạch Thủ Bát Vạn ·
Hoa Rơi Cửa Phật: dưới chiếu ăn Ngũ Vạn – Chùa, ù Trì Bạch Thủ Nhị Vạn · Nhà Lầu Xe Hơi HRCP: trên tay có sẵn chắn Tứ Vạn, chắn Ngũ Vạn,
ù Trì Bạch Thủ Nhị Vạn · Ngư Ông Bắt Cá: trên tay có sẵn chắn Chi Chi, chắn Ngũ Sách, ù Trì Bạch Thủ Bát Vạn.

### 12.5 Tính tiền [ẢNH IMG-TT]
Tiền thắng = tổng tiền thua của những người còn lại · tiền thua một người = **tổng điểm xướng × tiền bàn** · tiền thắng tối đa = tiền vào
bàn × số người chơi · tiền vào bàn ở Tự do, 4-7, 4-11 có mức thấp và cao: **khi bắt đầu ván, lấy số tiền của người ít tiền nhất (trong
khoảng mức tiền bàn) làm tiền thắng tối đa** · **phế 2 %**. Ví dụ (tiền bàn 5K): (1) Bạch Thủ + Thông + Trì = 6 điểm ⇒ B, C mỗi người 30K
⇒ 60K. (2) đền làng, Suông, B bị báo ⇒ B trả (2 × 5K) × 2 = 20K, C hoà. (3) không đền làng, Tám Đỏ + Thông + 2 Lèo = 13 điểm, ví A 250K,
B 50K, C 200K ⇒ trần theo B = 50K ⇒ (10 × 5K) × 2 = 100K. (4) đền làng, Suông, B và C bị báo, D hoà ⇒ (2 × 5K) × 3 mỗi người = 60K.
(5) Tự do không đền làng, Hoa Rơi Cửa Phật + Kính Tứ Chi ⇒ "tiền thắng tối đa của người Ù với mỗi người khác là 20 lần" ⇒ 3 × (20 × 5K)
= 300K. Tất cả "chưa tính phế".

### 12.6 Lỗi phạt [ẢNH IMG-LC1…6]
Ba nhóm hậu quả:
1. **Treo tranh** (`0109` ăn treo tranh — có chắn và quân què cùng hàng, lấy quân què ăn cạ với quân của chắn đó; `0113` chíu được nhưng
   ăn thường): vẫn được xướng nhưng **không được cộng tiền khi xướng đúng**; xướng sai thì đền cho người không bị báo, hoà với người bị báo.
2. **Phạt 12 điểm nếu hạ ù** (chỉ sảnh có đền làng) và **ván sau ù không được xướng Thông**: `0107` ăn chọn cạ (lấy một quân trong cạ sẵn
   có hoặc trong ba đầu để ăn thành cạ) · `0114` có chắn cấu cạ (lấy một quân trong chắn để ăn cạ) · `0106` ăn cạ chuyển chờ (đang chờ ù
   mà ăn cạ, xé chắn/cạ khác đánh đi để chờ quân khác).
3. **Phạt dừng chơi** (bị báo) và **ở sảnh có đền làng thì thay làng trả tiền cho người ù**: `0112` bỏ chắn trước ăn chắn sau · `0110` bỏ
   cạ ăn cạ · `0111` bỏ chắn ăn cạ · `0105` bỏ chắn đánh chắn · `0115` ăn cạ đánh cạ / đánh cạ ăn cạ · `0101` ăn rồi đánh đúng quân đó ·
   `0102` ăn cạ rồi đánh quân cùng hàng · `0116` đánh rồi ăn cạ cùng hàng · `0117` đánh rồi ăn đúng quân đó · `0104` đánh cả chắn đi ·
   `0108` ăn cạ rồi ăn/chíu quân cùng hàng. (`0103` "đánh cạ khi đã ăn cạ" có chữ trong CFG nhưng không có trang ảnh riêng.)

**Xướng sai / xướng thiếu cước bắt buộc** [ẢNH IMG-LC6]: phải **đền cho làng: trả cho mỗi người bằng số điểm tương ứng với cước mình
xướng**; tuỳ sảnh mà số điểm tối đa phải đền khác nhau. Xướng thiếu ⇒ không được ăn tiền các cước thiếu. Một cước sai ⇒ sai toàn bộ. Cước
bắt buộc: Thiên Ù, Chíu Ù, Ù Bòn, Bạch Thủ, Bạch Thủ Chi. Ngoại lệ: Thiên Ù Bạch Thủ được thiếu Bạch Thủ; Hoa, Nhà, Cá được không xướng
nhưng khi đó phải xướng Bạch Thủ (chỉ tính tiền Bạch Thủ); xướng cả Hoa/Nhà/Cá lẫn Bạch Thủ và/hoặc Trì cũng được nhưng chỉ tính tiền
Hoa/Nhà/Cá.

## 13. Đừng nhầm
- **`cec` gửi lá CỦA MÌNH** (`selectCard`), không phải lá bị ăn — lá bị ăn là lá đang nằm (server biết).
- **`cx.type` là mảng có lặp**, không phải mã đơn hay chuỗi.
- **`pi[3]` / `ps[3]` là tiền chia 100** (client nhân lại); `wam`, `pwa`, `ram`, `bam` hiện thẳng.
- **`ohc` có hai ngữ pháp** theo pha (§6).
- **Ô một-lần** (`dc ec pc cc tc apc ic skc np epc ub`) mà gửi lại ⇒ hoạt cảnh chạy lại.
- **Sau mỗi khung đáp hành động phải có `ptu`** trong 1,5 s, nếu không client vào Panic và gửi `glt`.
- Chắn **không** dùng khung `state-updated` của Xì Hoàng Gia, cũng không có `version` để client bỏ khung cũ.
