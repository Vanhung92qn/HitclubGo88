# Hợp đồng dây — Tài Xỉu Live (gid 305)

Ngày: 2026-11-12 · Trạng thái: 🟢 HIỆN HÀNH — bản G0, chờ chủ dự án duyệt. Hợp đồng dây giữa bundle `tai_xiu_livestream` và backend ta: mọi
lệnh client gửi, mọi khung server gửi, kèm `file:dòng` client. Thiết kế làn: `THIET-KE-TAI-XIU-LIVE.md`.

**Nguồn.**
- Mã client đã dịch ngược. Viết tắt:
  - `TXC` = `Client/assets/tai_xiu_livestream/_restored_scripts/r001/TaiXiuLiveStreamController.ts`;
  - `TXN` = `…/r001/TaiXiuLiveStreamNetwordHandler.ts`;
  - `TXR` = `…/r001/TaiXiuLiveStreamReconnectFlowHandler.ts`;
  - `TXCH` = `…/r001/TXLiveStreamChatController.ts`;
  - `DEF` = `Client/assets/base/_restored_scripts/r000/Define.ts`;
  - `GCM` = `…/base/_restored_scripts/r000/GameConfigManager.ts`.
- Khuôn khung upstream lấy từ bản bắt gói WS Sunwin thật trong backup tool cũ
  (`H:\Backup_SOUCRE\DucLiveSunwin_backup\SunwinGateway\capture\ws-messages.jsonl`). Bộ quét có che token, chữ ký, chữ chat, tên người.
  Ở đây chỉ ghi khuôn và vài giá trị không bí mật; không chép dòng thô (tệp có token). Bắt gói chỉ có khung NHẬN (tài khoản bắt gói
  không cược), nên khung trả lời cược là thiết kế của ta, ghi rõ ở §3.3.

## Mục lục
1. Vận chuyển · 2. Lệnh client gửi · 3. Khung server gửi · 4. Thời gian · 5. Cửa và tỷ lệ · 6. `result_raw` · 7. Lỗi sẵn của client ·
8. Đừng nhầm với

---

## 1. Vận chuyển

| Mục | Giá trị | Nguồn |
|---|---|---|
| Đường socket | `wss://<origin>/ws/tx-live?token=<wsToken>` | `GCM:559-561` (`TxLiveWSURL`; khởi tạo `__EP.url('ws_tx_live')` `GCM:58`) ⇐ get-bid `livestreamConfigs.tx_livestream_ws_url` (`base/…/r002/NetworkStandaloneBrigde.ts:284-286`) + `?token=` (`:81, 220-229`). Backend: `RealtimeEndpoints.cs:25`, `ClientConfigEndpoints.cs:231` (lõi) |
| Mã hoá | JSON văn bản cả hai chiều | gửi `JSON.stringify` `TXN:116-120`; nhận `JSON.parse` `TXN:138-139`. Lõi vẫn phục vụ MessagePack; bài host chạy cả hai |
| Lệnh lên | `[6, "Livestream", "TaiXiuLivestreamPlugin", {cmd, …}]` | `TXN:61-66` (ZonePlugin_Type = 6, `DEF:1152`) |
| Khung xuống | `[5, {cmd, …, gid: 305}]` — `gid` do `DualFrames.Extension` viết; client không đọc | Extension_Response = 5 (`DEF:1143`), `TXN:160-161` |
| Đăng nhập (lõi lo) | lên `[1, "Livestream", username, password, {info, signature, pid: 4, subi: true}]` ⇒ `[1, true]` | `TXN:95-104`, `:144-146` (LogIn_Response = 1, `DEF:1139`) |
| Từ chối / đá (lõi lo) | `[2, true, R]`: R = 4 ⇒ "đăng nhập trên máy khác", khác ⇒ "bị đá"; cả hai dừng ping, hiện hộp thoại, đóng game sau 1 s | `TXN:148-151` → `TXC:524-525` → `TXR:92-100` |
| Ping (lõi lo) | lên `[7, "Livestream", n+1, 0]` ⇒ xuống `[6, x]`, x khác null (`[6]` làm sập `TXN:142` ở `t.cmd`) | `TXN:75-79`, `:156-158` |
| Nhịp kết nối lại | 5 s sau lần đăng nhập hay pong gần nhất thì ping; 3 s không pong ⇒ nối lại (socket mới, đăng nhập lại); sau 100 vòng (~800 s) ⇒ hộp thoại "không kết nối được", đóng game | `TXR:67-86` |
| Vào / ra bàn | 1950 khi đăng nhập xong và khi mở lại game; 1951 khi tắt | `TXC:657-659` → `:1240-1242`; `:1015-1023`; `:477-479` |

## 2. Lệnh client gửi

| cmd | Thân | Khi nào (client) | Server trả |
|---|---|---|---|
| 1950 SUBSCRIBE_INFO | `{cmd}` | đăng nhập xong, mở lại game (`TXC:1240-1242`, `:1020-1023`) | 1950 (§3.1) — lớp chờ của client chờ nó (`TXC:664`) |
| 1951 UNSUBSCRIBE_INFO | `{cmd}` | đóng / thu game (`TXC:1015-1019`) | không trả (`TXC:668` rỗng) |
| 1952 BET | `{cmd, b, eid, sid}`: `b` = giá trị phỉnh, `eid` ∈ `BIG` `SMALL` `EVEN` `ODD`, `sid` = số ván Dealer | bấm một cửa (`TXC:1076-1078` → `TXN:210-220`); client tự chặn khi số đếm ≤ `stopBetSecond`, phỉnh > số dư, hay số dư ≤ 0 | 1952 (§3.3) sau COMMIT, hoặc ERROR (§3.13) |
| 1953 BET_MULTI | `{cmd, bs: [{b, eid}], sid}`: các cửa của ván trước × 1 hoặc × 2 | nút đặt lại / x2 (`TXC:1079-1111` → `TXN:234-243`) | **khung 1952** (§3.3): trọn hoặc không. `onBetMulti(){}` rỗng (`TXC:660`), nên chỉ 1952 cập nhật cược của mình và số dư |
| 1954 GET_BET_HISTORY | `{cmd, limit: 4, skip: (trang − 1) × 4}` | mở popup lịch sử, qua trang (`r002/TaiXiuLiveStreamBetHistoryView.ts:68-75`, `:54-59`) | 1954 (§3.8) |
| 1958 CHAT | `{cmd, mgs}` | gửi chat; client tự chặn khi số dư < 20.000 (`TXCH:136-148`) | theo Q-TXL7 (§3.9) |
| 1959 FETCH_CHAT_HISTORY | `{cmd}` | sau mỗi 1950 (`TXC:1246`); khi 1966 có `sC == 1` (`TXC:687-689`) | 1959 (§3.9) |
| 1960 FETCH_TOP | `{cmd, t: "BET"}` hoặc `{cmd, t: "TIP"}` | nút xếp hạng (`TXN:183-199`) — lớp chờ hiện | 1960 (§3.10) — BẮT BUỘC trả, không thì lớp chờ đứng mãi |
| 1961 SEND_TIP | `{cmd, m, sid}`: `m` lấy từ 8 mức ghi cứng trong prefab (1.000…10.000.000) | popup tip (`TXC:1125-1127`, `:741-746` → `TXN:245-254`; mức tip: `r006/TXLiveStream_TipItemView.ts:22-33`) | tip tiền thật về nhà cái (lõi `TipAsync`, `live-core-3`) ⇒ sau COMMIT 1961 `{m, ba, dn}` (§3.15) + dòng TIP cho cả phòng; mức khác ⇒ ERROR im lặng; thiếu tiền / đóng / bận ⇒ ERROR; không rõ ⇒ không gì |
| 1963 FETCH_JP_HISTORY | `{cmd, limit: 5, skip: 5 × (trang − 1)}` | nút lịch sử hũ (`r003/TaiXiuLiveStreamJackpotHistoryView.ts:88-95`) — lớp chờ hiện | 1963 (§3.11) — BẮT BUỘC trả |
| 1965 SESSION_ANALYTIC | `{cmd, sid}` | nút thống kê: `sid` = ván hiện tại − 1 (`TXC:325`), rồi ±1 khi lật trang (`r005/TaiXiuLiveStreamSessionAnalyticsView.ts:127-132`) — lần đầu có lớp chờ | 1965 (§3.12) — BẮT BUỘC trả lần đầu |

**Client này KHÔNG gửi:**
- 1966: `subcribeChatBox` không ai gọi (`TXCH:158-164`).
- 1952 qua `sendRebet`: hàm có (`TXN:222-232`) nhưng không ai gọi.
- 1962.

Lệnh lạ hay khung sai ⇒ ERROR "Cược không hợp lệ" với lệnh cược, câu client tự giấu (`TXC:705`); bỏ qua với lệnh khác.

## 3. Khung server gửi

Cột "Bắt buộc": thiếu ô đó thì client ném lỗi hoặc hỏng hiển thị — dẫn dòng.

### 3.1 `1950` — ảnh chụp bàn (trả lời SUBSCRIBE_INFO)

Client đọc `frame[1]` (`TXC:1172-1173`). Trước đó nó đặt `result = []`, nạp lại video, xin chat (`TXC:1243-1248`).

| Ô | Kiểu | Client | Bắt buộc | Ta gửi |
|---|---|---|---|---|
| `cmd` | 1950 | `TXN:161` | có | 1950 |
| `sessionId` | số | `TXC:1178-1179`, `:1194` | có | số ván Dealer mới nhất |
| `dealerName` | chuỗi | `TXC:1180-1181` (đẩy vào trang video, `:1422-1424`) | — | `dealer_name` của ván Dealer |
| `startTime` | số ms | `TXC:1185-1187` | — (vắng ⇒ "Invalid Date") | giờ bắt đầu ván Dealer (lõi `live-core-2`) |
| `timeBetCountdown` | số giây | `TXC:1188`, `:1193` (`Math.round`, `:1257`) | có | ⌊giờ khoá Dealer − bây giờ⌋, 0 khi đã khoá / có kết quả |
| `stopBetSecond` | số giây | `TXC:1189` (vắng ⇒ giữ 3, `:260`) | — | ⌈giờ khoá Dealer − giờ khoá của ta⌉ |
| `coins` | mảng số | `TXC:1182-1184`: chỉ dùng khi ≥ 13 phần tử | có (`.length`) | 13 phỉnh mặc định 1.000 … 500.000.000 (`TXC:253`). Upstream gửi 9 nên client bỏ |
| `bs` | mảng `{eid, v, uC}` | `TXC:1195-1196` → `:1160-1171` → `TaiXiuBetButton.updateBetInfo(v, uC)` (`r001/TaiXiuBetButton.ts:83-91`: `uC` in nguyên, `v` chỉ hiện khi > 0) | có (`.forEach`) | 4 dòng: tổng tiền + số người mỗi cửa — người chơi ta (Q9 = a của lõi) cộng khách của bàn ảo (THIET-KE §14) |
| `b` | mảng `{eid, v}` | `TXC:1197-1198` → `:1146-1159` (đọc `v`) | có (`.forEach`) | cửa người đó đang giữ trong ván ta đang mở |
| `htr` | mảng `{resultRaw, sessionId, st}`, CŨ → MỚI | `TXC:1199-1208` | có | ≥ 101 dòng (lõi giữ 200), `st` = giờ bắt đầu ván Dealer |
| `jackpotAmount` | số | `TXC:1174-1175` (0 / vắng ⇒ bỏ qua) | — | số hũ Sunwin của ván Dealer mới nhất (`LiveDealerRound.JackpotAmount`, `live-core-4`); vắng khi chưa biết |
| `maintain` | bool | `TXC:1176-1177` | — | `false` (Q-TXL10) |

**Ràng buộc độ dài `htr`** (agent soát prefab 12/11):
- đúng 100 dòng ⇒ chỉ số −1 ⇒ TypeError (`TXC:1199-1202`);
- rỗng ⇒ TypeError (`TXC:1322`, `:1382`);
- < 28 ⇒ TypeError (28 ô cầu `spr_cau`, `TXC:1232-1236`);
- < 21 ⇒ TypeError ở soi cầu (`r005/TaiXiuLiveStreamSessionHistoryView.ts:247`);
- lưới bệt an toàn từ 96 dòng (`:259-270`, `:287-298`).
- ≥ 101 ⇒ client lấy 101 dòng cuối. Upstream gửi 200.

**Upstream có, client không đọc, ta không gửi:** `odds`, `timeBet`, `startBettingTime`, `endBettingTime`, `endTime`, `roundId`, `status`
(`ENDED` · `BETTING` · `RESULTING`), `ended`, `resultRaw`, `betTypeResult`, `isJackpot`, `jackpotAccumulation`, `jackpotResultRaw`,
`totalBetJackpotAmount`, `maintenance` (upstream viết `maintenance`, client đọc `maintain`), `uC` cấp ngoài, `bs[].minBet` / `maxBet`.

### 3.2 `1955` — ván mới (START_GAME, `TXC:539-564`)

| Ô | Kiểu | Client | Bắt buộc | Ta gửi |
|---|---|---|---|---|
| `jackpotAmount` | số | `TXC:546-550` — `updateAmount` KHÔNG chặn: vắng ⇒ "NaN" (`base/…/r001/JackpotItemView.ts:39-67`) | có | số hũ Sunwin lúc ván mở; 0 khi chưa biết (luôn là số) |
| `timeBetCountdown` | số giây | `TXC:553-554` | có | ⌊giờ khoá Dealer − bây giờ⌋ lúc gửi |
| `sessionId` | số | `TXC:555-557` | có | số ván Dealer |
| `dealerName` | chuỗi | `TXC:558-559` | — | `dealer_name` |
| `startTime` | số ms | `TXC:560-562` | — | giờ bắt đầu ván Dealer |

Client lúc nhận:
- xin số dư (`CallRefreshMoney`, `:540`);
- bật nút đặt lại nếu có cược cũ (`:541-542`);
- báo "Bắt đầu phiên mới!" (`:545`);
- xoá cược trên các nút (`resetUI`, `:552`);
- hiện lại kết quả gần nhất (`:563`).

### 3.3 `1952` — cược đã nhận (trả lời 1952 VÀ 1953)

| Ô | Kiểu | Client | Ta gửi |
|---|---|---|---|
| `bs` | mảng `{eid, b}` (tên ô `b`, KHÁC `v` của 1950) | `TXC:1133-1142` → `setCurrentBet(b)` | những cửa người đó đang giữ (> 0), theo thứ tự cửa: `isPlaying` lấy theo dòng CUỐI (`:1141`) |
| `m` | số dư | `TXC:1143-1144` → `setGoldAndReload` | số dư ví chính sau lô (đọc dưới khoá, vắng thì `BalanceReader`) |

- Chỉ gửi sau COMMIT (CLAUDE.md quy tắc 19).
- Nếu cả hai nút đặt lại / x2 đang bật, client tắt chúng và xoá bộ nhớ cược cũ (`TXC:684`).
- Bắt gói không có khung trả lời cược nào. Hai điều là thiết kế của ta, thống nhất với làn 306, khuôn Sun Rồng `HOP-DONG-SUN-RONG.md:88`:
  - 1953 trả bằng khung 1952;
  - `bs` chỉ có cửa > 0.

### 3.4 `1957` — tổng cược đổi (UPDATE_BET_INFO, `TXC:527-538`)

| Ô | Kiểu | Client | Ta gửi |
|---|---|---|---|
| `bs` | mảng `{eid, v, uC}` | `TXC:529-537` → `updateBetInfo(v, uC)` | 4 dòng của ván ta đang mở: tổng tiền và số người mỗi cửa, người chơi ta cộng khách của bàn ảo |

- Client không kiểm `sid`, nên chỉ gửi cho ván đang mở.
- Upstream gửi mỗi giây, kèm `uC` cấp ngoài và `sid`, client không đọc. Ta gửi khi tổng đổi, tối đa 1 lần / 500 ms.

### 3.5 `1956` — kết quả (FINISH, `TXC:565-615`; chỉ khi game đang mở, `:567`)

| Ô | Kiểu | Client | Bắt buộc | Ta gửi |
|---|---|---|---|---|
| `dealerName` | chuỗi | `TXC:569-570` | — | `dealer_name` |
| `wns` | mảng `{uid, wm, m}` | `TXC:571-581`: cộng `wm` của dòng có `uid` của mình, lấy `m` lớn nhất ⇒ số dư | có (`.forEach`) | MỘT dòng của chính người nhận khi ván ta trả > 0: `uid` = id người chơi (chuỗi), `wm` = tiền về gồm vốn, `m` = số dư sau quyết toán; không thì `[]` |
| `betTypeResult` | chuỗi `"BIG,EVEN"` | `TXC:582`, `:587-589` (nháy từng cửa) | có (`.split`) | các cửa thắng theo luật (§5), nối bằng `,`; rỗng nếu không cửa nào |
| `totalBetJackpotAmount` | số | `TXC:590-603` (> 0 ⇒ hoạt cảnh nổ hũ) | có | trọn số hũ khi lõi đã chia lần nổ ở bàn ta (hoặc nổ mà không ai ở cửa nổ); 0 khi không nổ hay phanh giữ. Upstream luôn 0 — không dựa vào nó |
| `Jws` | mảng `{uid, wm}` | `TXC:591`, `:595-597` (chỉ đọc khi trên > 0) | — | suất hũ của CHÍNH người nhận nếu ví có (popup nổ hũ); `[]` khác |
| `resultRaw` | chuỗi `"345"` | `TXC:604`, `:610` (`+h[0..2]`) | có | `result_raw` |
| `sessionId` | số | `TXC:606`, `:609` | có | số ván Dealer |
| `startTime` | số ms | `TXC:607-608` | — | giờ bắt đầu ván Dealer |

Client lúc nhận:
- xin số dư (`:567`), báo "Kết thúc phiên!" (`:568`);
- cất cược của ván cho nút đặt lại (`:583-586`);
- đẩy kết quả vào cầu, vẽ xúc xắc (`:604-612`);
- hiện "+Σwm" nếu > 0 (`:613` → `:1303-1314`).

`wm` gồm vốn là quy ước chung với làn 306: bắt gói chỉ có `wns` rỗng.

### 3.6 `1964` — thông báo phiên (UPDATE_SESSION_INFO, `TXC:669-678`)

| Ô | Kiểu | Client | Ta gửi |
|---|---|---|---|
| `msg` | chuỗi | `TXC:670`, `:676` (toast) | "Phiên #<sid> đã bị huỷ do sự cố. Tiền cược đã được hoàn lại." (khuôn câu (i) của họ, `HOP-DONG-TAI-XIU.md` §7) |
| `m` | số dư | `TXC:671`, `:677` | số dư sau hoàn |
| `jackpotAmount` | số | `TXC:672-675` — không chặn, vắng ⇒ "NaN" | số hũ của ván Dealer mới nhất, 0 khi chưa biết |

Ta dùng 1964 cho ván ta bị huỷ-hoàn, chỉ gửi người có cược trong ván đó. Bắt gói không có 1964.

### 3.7 `1967` — số người online, bảo trì (UPDATE_AMOUNT_USER_INGAME, `TXC:707-711`)

| Ô | Kiểu | Client | Ta gửi |
|---|---|---|---|
| `m` | bool | `TXC:708-709` → `maintain_node.active` | `false` (Q-TXL10) |
| `uC` | số | `TXC:710` → `lbl_userOnline` | Q-TXL5: người chơi khác nhau đang ở bàn trên host + khách của bàn ảo; gửi khi đổi, tối đa 1 lần / 5 s |

### 3.8 `1954` — lịch sử cược (trả lời GET_BET_HISTORY, `TXC:622-653`)

| Ô | Kiểu | Client | Ta gửi |
|---|---|---|---|
| `items` | mảng | `TXC:626-650` | có (`.forEach`) — ván của người đó, mới nhất trước, `limit` / `skip` của lệnh |
| `items[].rs` | chuỗi chữ số | `TXC:630` (`+rs[0..2]`; vắng ⇒ ô xúc xắc trống) | `result_raw` khi có |
| `items[].sid` | số | `TXC:631` → tiêu đề "#sid" | số ván Dealer |
| `items[].gS` | số | `TXC:632`, `:638` → `r002/TaiXiuLiveStreamBetHistoryItemView.ts:59-61`: 2 ⇒ "(Đã Huỷ)", 3 ⇒ "(Đã Đổi)" | 2 ván ta huỷ-hoàn; 1 còn lại |
| `items[].et` | số ms | `TXC:633-636` (nhãn `betTime`) | lần cược đầu của người đó trong ván |
| `items[].wm` | số có dấu | `TXC:637` → ItemView `:74` (`+` / `−` rồi trị tuyệt đối) | ròng = trả − cược (0 với ván hoàn) |
| `items[].bs` | mảng `{eid, b}` | `TXC:639-647` (chỉ dòng `b > 0`) | cược theo cửa |
| `count` | số | `TXC:627`, `:651` → View `:78-87` | tổng số ván của người đó |

- Đọc qua `ILiveBetDesk.ReadPlayerRoundsAsync(305, người chơi, skip, limit, inPlayToo: false)` (lõi `live-core-2`).
- Ánh xạ: `sid` = `SessionId`; `rs` = `ResultRaw`; `gS` = 2 khi `Status` là huỷ-hoàn; `et` = `FirstBetAt`; `wm` = `Net`; `bs` = `Stakes`;
  `count` = `Count`.
- Chỉ ván đã kết: client này không có cách hiện ván đang chơi (ô kết quả trống, "+0").

### 3.9 `1959` / `1958` — chat (`TXCH:70-109`)

- **1959:** `{d: [{t, dn, mgs, dN?, tA?}]}`, CŨ → MỚI.
  - `d` vắng ⇒ TypeError (`TXCH:71`).
  - Phần tử có `mgs === undefined` bị bỏ (`:76`).
  - `t == "TIP"` thì đọc thêm `dN`, `tA` (`:83-89`).
- **1958 (đẩy):** cùng các ô ở cấp ngoài (`:96-109`).
  - `mgs` phải là chuỗi (`r001/TXLiveStreamChatItem.ts:68`).
  - `dn` vắng ⇒ dòng đỏ kiểu hệ thống (`:74`, `:82`).
  - Client không tự in tin của mình: chỉ hiện khi server đẩy lại.
  - Ô nhập: tối đa 150 ký tự (`data/prefabs/prefab_taixiulive.prefab:101111`, ba ô cùng `_maxLength: 150`); client `trim()` rồi gửi
    (`TXCH:137-147`).
  - Khung chat Dealer (`TXLiveStreamChatItem.ts:106-110`, `showOnDealer`) ghép `"<color=…>" + dn + ":</color>" + mgs` vào RichText,
    không thoát ký tự.
  - `loadChatHistory` không xoá dòng cũ: nó viết đè lên các ô chat xoay vòng (`r001/TXLiveStreamChatView.ts:112-124`).
- **Ta gửi (chủ dự án đổi Q-TXL7, 13/11: chat của ta + bot chat ảo; phòng chat chung của lõi `live-core-3`):**
  - 1958 của người chơi đang ở bàn ⇒ phòng của lõi giữ nó (`game.live_chat`) và kể cho cả phòng trên MỌI host ⇒ 1958 `{t: "CHAT", dn:
    <tên người viết>, mgs}` cho mọi vùng ở bàn, cả người viết. Luật phòng: số dư ≥ 20.000, `mgs` đã `trim`, ≤ 150 ký tự, một dòng hiện
    được. Dòng client đúng không gửi được thì bỏ im lặng.
  - Mọi dòng kể (người, tip, bot): `<` `>` đổi thành `‹` `›`, cả ở `dn` (vì RichText ở trên).
  - Quá nhanh (3 dòng, rồi 1 / 2 s mỗi người chơi) ⇒ 1958 `{t: "CHAT", mgs: "Bạn không thể spam chat"}` không `dn`, chỉ cho socket đó —
    dòng hệ thống đỏ, đúng cách client tự báo "Số dư của bạn phải trên 20.000…" (`TXCH:139`). Thiếu số dư ⇒ cùng kiểu, đúng chữ đó.
  - Tip ⇒ 1958 `{t: "TIP", dn: <người tip>, mgs: <chuỗi>, dN: <Dealer>, tA: <tiền>}` cho cả phòng (`TXCH:83-89`).
  - Khách của bàn ảo nói bằng 1958 `{t: "CHAT", dn: <tên đám đông>, mgs}` như người — chỉ cho các vùng của host đó.
  - 1959 ⇒ `{d: [...]}`: 50 dòng mới nhất của phòng, CŨ → MỚI (người chơi + tip từ DB, khách từ RAM host).
  - 1966: không client nào gửi (`subcribeChatBox` chỉ được định nghĩa, `TXCH:158`, không chỗ nào gọi); ta không gửi 1966.

### 3.10 `1960` — xếp hạng (`TXC:697-701`)

- Ô: `{t, d: [{r, dN, m}]}`.
  - `"BET" == t` ⇒ bảng cược, khác ⇒ bảng tip (`:700`).
  - `d` vắng ⇒ TypeError (`r004/TaiXiuLiveStreamBetRankView.ts:39`).
- Ta gửi:
  - `t: "TIP"` ⇒ 10 người tip nhiều nhất của ngày nghiệp vụ hôm nay (lõi `ReadTopTippersAsync`, tài khoản thử không vào), `r` từ 1,
    `dN` = tên, `m` = tổng tiền tip (`r004/TaiXiuLiveStreamTipRankView.ts:37-47` đọc `r`, `dN`, `m`);
  - `t: "BET"` ⇒ bảng "Xếp Hạng / Tên Tài Khoản / Tiền Thắng" (`prefab_taixiulive.prefab`; 10 item view): người thắng ròng nhiều nhất của
    ngày nghiệp vụ (lõi `ReadTopWinnersAsync`, `live-core-6`) cùng tên ảo của ngày (`THIET-KE` §15), xếp chung theo tiền, 10 dòng, `r` từ 1,
    `m` = tiền thắng ròng (đợt 2; trước đó `d: []`, Q8 của lõi);
  - DB lỗi ⇒ bảng lần đọc trước (hay `d: []`; lớp chờ vẫn tắt).

### 3.11 `1963` — lịch sử hũ (`r003/TaiXiuLiveStreamJackpotHistoryView.ts:98-141`)

- Ô: `{items: [{jackpotValue, T, jackpotResult, sid, wns: [{wm, dn, bA}]}], count}`.
- Lớp chờ CHỈ tắt ở cuối khối `try` (`:141`): khung hỏng ⇒ chờ mãi.
- Ta gửi (đợt 2, chủ chọn (b); `THIET-KE` §11.1) MỌI lần Sunwin nổ thấy trên feed (lõi `ReadSunwinPopsAsync`, `live-core-7`, mới trước theo
  số phiên, tổng cho `count`): `jackpotValue` = số hũ Sunwin (null ⇒ 0), `T` = lúc DB ghi kết quả, `jackpotResult` = 3 xúc xắc bàn + 2 mặt
  minislot (`"3,3,3,3,3"`: khung mục vẽ 4–5 viên từ đó, không kiểm — `r003/TaiXiuLiveStreamJackpotHistoryItemView.ts:86-97`), `sid`, `wns`
  `{wm, dn, bA}` = các suất bàn ta đã chia (người + khách) khi bàn ta có ván trên phiên đó, không thì khách ảo của phiên ở các cửa nổ chia số
  hũ theo tiền cược (chỉ hiển thị); tối đa 25 (ngăn "Chi Tiết Nổ Hũ" có 25 dòng). DB lỗi ⇒ `{items: [], count: 0}`.

### 3.12 `1965` — thống kê phiên (`r005/TaiXiuLiveStreamSessionAnalyticsView.ts:151-228`)

- Ô: `{sid, st, rs, htr}`.
- Chặn đầu: `rs` rỗng / null ⇒ không làm gì, popup không mở (`:152`). Lớp chờ đã tắt trước đó, ở `TXC:680`.
- `htr` = ĐÚNG 4 phần tử `{bs: [{m, dn, st}]}`:
  - cột Tài = `htr[0].bs` + `htr[3].bs`, cột Xỉu = `htr[1].bs` + `htr[2].bs`, 7 dòng mỗi cột (`:174-221`);
  - thiếu phần tử ⇒ TypeError sau khi đã vẽ đầu và xúc xắc.
- Khuôn `htr` này KHÁC `htr` của 1950.
- Mục: `m` → `formatMoneyNumber` (cột "Đặt Cược"), `dn` → tên (Label thường, không RichText), `st` → `formatTimeJustHours(new Date(st))`
  (cột "Thời gian đặt cược"); cột thứ tư client tự đặt 0 (`refund = 0`, `:178-221`). Có lật trang (7 dòng một trang, `:132-147`).
- Ta gửi (đợt 2, `THIET-KE` §4.9): `htr` theo cửa Tài, Xỉu, Chẵn, Lẻ — mọi cược của ván ta trên phiên đó: người thật (lõi
  `ReadRoundBetsAsync`, `live-core-6`) + khách ảo (kế hoạch bàn ảo vẽ lại), mỗi cửa theo giờ đặt; `st` = giờ đặt (ms). Không có ván ta trên
  phiên ⇒ 4 danh sách rỗng; phiên không có trong 200 kết quả ⇒ `rs: null`.

### 3.13 ERROR — `{cmd: 1, mgs}` (ERROR_MESSAGE, `DEF:1156`; `TXN:161` → `TXC:702-706`)

- Client toast `mgs`, trừ đúng chuỗi "Cược không hợp lệ" (`TXC:705`).
- `mgs` vắng ⇒ TypeError (`e.length`, `:705`).
- Câu chữ: `THIET-KE-TAI-XIU-LIVE.md` §4.8.

### 3.15 `1961` — tip (trả lời, `TXC:690-696` `onTXLiveSendTip`)

| Ô | Kiểu | Client | Ta gửi |
|---|---|---|---|
| `m` | số | `j.formatMoneyNumber(e)` trong toast "Bạn Đã Tip <dn> <m>" | tiền đã tip |
| `ba` | số | `setGoldAndReload(i)` | số dư ví chính sau tip (của giao dịch, không đọc lại) |
| `dn` | chuỗi | trong toast | tên Dealer của ván Dealer mới nhất; không có ⇒ "Dealer" |

Chỉ gửi khi lõi báo `Taken`, tức sau COMMIT. `Unknown` ⇒ không gửi gì (số dư thật hiện ở khung kế mang `m`).

### 3.14 Ta không gửi

- `USER_INFO` (100):
  - client xử được (`TXN:161-178`: `As.gold`, `As.safe`, `id`, `dn`, `uid`, `a`);
  - số dư đã đi theo `m` của 1952 / 1956 / 1964.
- `JACKPOT_IN_GAME_DUAL` (10000): hũ của sảnh (`TXN:161`); upstream có khung 10000 `{Js: [{gid, ba}]}`.
- `1962` SLOTMACHINE_RESULT:
  - game chính không có nhánh cho nó (`TXN:161`);
  - chỉ cảnh máy xèng (gid 10305 / 11305, `DEF:364-366`, `GameInfo.ts:110-112`) đọc nó;
  - cảnh đó chỉ mở cho tài khoản tên chứa `dealer_g_txlive_slotmachine` / `dealer_sun_tx_jp_slot` (`lobby/…/LobbyViewController.ts:1767-1772`): màn
    hình phòng quay của nhà cái, ngoài phạm vi (lead đồng ý 12/11).
- `1966`: không cần đẩy.

## 4. Thời gian

- **Upstream** (bắt gói 10 ván, 04–05/2026):
  - cược 35 s (`endBettingTime − startBettingTime`, `timeBet` 35);
  - kết quả ~15–16 s sau giờ khoá;
  - ván mới ~7 s sau kết quả;
  - `stopBetSecond` 3; `timeBetCountdown` là số nguyên (35 lúc mở; 0 khi `RESULTING` / `ENDED`).
- **Đo của lõi 12/11:** chu kỳ ~148 s (`THIET-KE-LIVE.md` §4.6).
- **Của ta:**
  - khoá = giờ khoá Dealer − biên (3 s, `Live:Betting:CloseMargin`);
  - ván mở muộn còn dưới cửa sổ tối thiểu (5 s) thì không mở;
  - quá 10 phút không có kết quả ⇒ hoàn (lõi).
- **Client** (`TXC:1252-1268`): đếm mỗi giây; ≤ `stopBetSecond` ⇒ "Ngưng đặt cược"; ≤ 0 ⇒ "Chờ kết quả!".

## 5. Cửa và tỷ lệ

| `eid` | Cửa | Thắng khi | Tỷ lệ upstream (`odds[].rate`, ăn ròng) | Trả gồm vốn |
|---|---|---|---|---|
| `BIG` | Tài | tổng > 10 | 0.98 | 19.800 phần vạn |
| `SMALL` | Xỉu | tổng ≤ 10 | 0.98 | 19.800 |
| `EVEN` | Chẵn | tổng chẵn | 0.98 | 19.800 |
| `ODD` | Lẻ | tổng lẻ | 0.98 | 19.800 |

- Bốn nút đúng bốn tên `entry_name` này (`prefab_taixiulive.prefab`; `TaiXiuBetButton.ts:132-134`).
- Client vẽ Tài / Xỉu và Chẵn / Lẻ theo tổng, không phân biệt bộ ba (`TXC:1236`, `:1389-1390`, `:630`).
- Upstream: 1956 bắt được có `betTypeResult` đúng như vậy với mọi kết quả không phải bộ ba (ví dụ `"114"` ⇒ `"SMALL,EVEN"`).
- Ảnh luật là một ảnh duy nhất (`data/sprites/main/text_tutorials.png`, 736 × 2923, `r003/TXLiveHelpPopup.ts`). Chữ in trong ảnh,
  mã không chứa tỷ lệ. Đã đọc ảnh (đặt lên nền tối) 13/11.
- **Bộ ba KHÔNG phải nhà cái ăn.** Ảnh luật cho bộ ba nổ hũ "ở 2 cửa Xỉu và Lẻ" (1-1-1)…, tức cửa Tài / Xỉu và Chẵn / Lẻ của bộ ba vẫn
  theo tổng như mọi kết quả. Chủ dự án duyệt Q-TXL1 = A.
- **Cửa loại trừ (chủ dự án 13/11):** một người không được cược cả Tài lẫn Xỉu, cũng không được cả Chẵn lẫn Lẻ, trong một ván.

### 5.1 Hũ Jackpot và minislot (ảnh luật, phần "Hũ Jackpot và vòng quay Slot")

- "Hũ Jackpot sẽ được tích lũy dựa trên tổng tiền đặt cược của toàn bộ người chơi sau mỗi vòng chơi."
- "Vòng quay Slot bao gồm 2 biểu tượng xí ngầu xác định cửa thưởng sẽ chạy khi bắt đầu đặt cược và trả kết quả lúc máy lắc đang lắc xí
  ngầu." Kết quả minislot là `jackpotResultRaw` (`"a,b"`) của 1956 và 1962 upstream; feed đã ghi vào `game.live_round.jackpot_raw`
  (`SunwinFeedClient.cs:405-410`).
- **6 trường hợp nổ hũ:** minislot ra X-X VÀ 3 xí ngầu trên bàn ra X-X-X (cùng X):

  | Minislot + bàn | Nổ hũ ở 2 cửa |
  |---|---|
  | 1-1 + 1-1-1 | Xỉu và Lẻ |
  | 2-2 + 2-2-2 | Xỉu và Chẵn |
  | 3-3 + 3-3-3 | Xỉu và Lẻ |
  | 4-4 + 4-4-4 | Tài và Chẵn |
  | 5-5 + 5-5-5 | Tài và Lẻ |
  | 6-6 + 6-6-6 | Tài và Chẵn |

  Hai cửa nổ luôn là cửa Tài / Xỉu và cửa Chẵn / Lẻ thắng theo tổng.
- **Ở client:**
  - minislot không có trong prefab game chính, nó chỉ ở trên video;
  - khi `totalBetJackpotAmount > 0`, client chạy hoạt cảnh nổ hũ và lấy phần của mình từ `Jws` (`TXC:590-603`);
  - lịch sử nổ hũ ở 1963 (§3.11).
- Ảnh không nói hũ chia thế nào. Chủ dự án chốt 13/11: trọn số hũ Sunwin chia cho người cược 2 cửa nổ ở bàn ta, cả người thật lẫn bot
  (`THIET-KE-TAI-XIU-LIVE.md` §11).

## 6. `result_raw`

- Đúng 3 chữ số `1`–`6`: `"345"` ⇒ [3, 4, 5], tổng 12.
- Hai đường ghi như nhau: 1956 `resultRaw` và `htr[].resultRaw` của 1950 (`THIET-KE-LIVE.md` §4.3, `SunwinFeedClient.cs:368-399`,
  `SunwinResultParser.cs:33-48`).
- Đã thấy ở bắt gói (cả 200 dòng `htr`) và dashboard sống 12/11.
- Dạng khác ⇒ luật trả `null` ⇒ lõi hoàn.

## 7. Lỗi sẵn của client — ghi lại, không sửa

- `htr` đúng 100 dòng ⇒ TypeError (`TXC:1199`). Lõi giữ 200.
- Cờ bảo trì: upstream viết `maintenance`, client đọc `maintain` (`TXC:1176`), nên khung upstream không bao giờ bật được cờ đó.
- `coins` < 13 phần tử bị bỏ (`TXC:1183`): danh sách 9 phỉnh của upstream không bao giờ được dùng.
- `onBetMulti(){}` rỗng (`TXC:660`).
- `isPlaying` lấy theo dòng cuối của `bs` (`TXC:1141`).
- Soi cầu: bộ đếm Chẵn / Lẻ in nhãn "Tài:" / "Xỉu:" (`TaiXiuLiveStreamSessionHistoryView.ts:310-311`, `:321-322`).
- Phân trang:
  - lịch sử cược: `max_pages = count / 4`, không làm tròn (`TaiXiuLiveStreamBetHistoryView.ts:81`);
  - lịch sử hũ: `count / 6` trong khi mỗi trang 5 (`TaiXiuLiveStreamJackpotHistoryView.ts`).
- `updateAmount(undefined)` ⇒ "NaN" (`JackpotItemView.ts:39-67`).
- `1966` không bao giờ được gửi (`TXCH:158-164`).

## 8. Đừng nhầm với

- **Tài Xỉu minigame (gid 100):** zone `MiniGame`, plugin `taixiuPlugin`, cmd 1000–1011 (`HOP-DONG-TAI-XIU.md`).
- **Tài Xỉu Jackpot C5 (gid 327):** bundle `c5_taixiujackpot`, socket C5.
- **Bầu Cua Lộc Thú (16), Xóc Đĩa Tứ Linh (14):** dùng CÙNG số lệnh 1950 / 1951 / 1953 / 1954 / 1960 / 1963 trên zone `ShakeDisk`. Định
  tuyến theo (zone, plugin → gid, cmd), CLAUDE.md §8.
- **Xóc Đĩa Live (306):** cùng khuôn 1950–1967, plugin `ShakeDiskLivestreamPlugin`; 1967 của nó không mang số người (làn 306).
- **Cảnh máy xèng TX Live (10305 / 11305):** §3.14.
