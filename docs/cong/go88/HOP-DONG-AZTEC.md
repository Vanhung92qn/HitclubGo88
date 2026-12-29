# Hợp đồng dây: Kho Báu Aztec (`gps_aztec`, mã chuẩn 635)

Ngày: 2026-12-28 · Trạng thái: XONG (chat 53 đợt 4) — cửa C6, khung dây, lịch sử, tuyến Caddy, trang quản trị; công tắc
`game.game_switch` 635 tạo **ĐÓNG**, mở trên cổng thật cùng bản client `*-2812c`, bản đầu mang vá AZ1 (§13).

Mục lục: 1 Phạm vi và nguồn · 2 Cửa C6: REST · 3 Cửa C6: socket · 4 `spin_info` — khung một bước · 5 Nối bàn giữa hai bước ·
6 Vòng quay miễn phí · 7 Mua tính năng · 8 Lịch sử cược · 9 Mở game và phiên dở · 10 🔴 `spin_id` là khoá chống trùng ·
11 Không có hũ · 12 Mã lỗi · 13 Vá client AZ1 · 14 Câu đã chốt

Thiết kế (luật, tỉ lệ trả, trọng số, bảng DB, quản trị): [`THIET-KE-SLOT-AZTEC.md`](THIET-KE-SLOT-AZTEC.md).
Nền chung của họ cc30 (tiền, phiên, lịch sử): [`../../HOP-DONG-SLOT-CC30.md`](../../HOP-DONG-SLOT-CC30.md).

---

## 1. Phạm vi và nguồn

Một ô sảnh `gp-slot-aztec` "Kho Báu Aztec", đã có sẵn trong sảnh đã đo của **cả hai cổng**, không có nhãn hũ. Cảnh
`C6_AZTEC_Loading` → `C6_AZTEC_Game`.

🔴 Game này **không dùng cửa cc30**. Client Aztec và hai anh em còn đang bị sảnh giấu (Bóng Đá Nova, Capybara) nói một
đường dây khác hẳn: **REST JSON thường** cộng **một socket giao thức Centrifuge**. Ta gọi nó là **cửa C6**, dựng ở
`Platform.GameHost/Games/C6/**`, phục vụ dưới `/c6` trên **chính origin của cổng**.

Nguồn (chỉ đọc; đường dẫn tính từ `Client/go88-m1/assets/scripts/`; client Hitclub cùng tên tệp nhưng số `T…` **cộng 1**):

| Viết tắt | Tệp | Là gì |
|---|---|---|
| AD | `T778/C6_AZTEC_FullApiAdapter.ts` | 572 dòng, đọc trọn: **bộ dịch khung → mô hình game**. Nguồn duy nhất của mọi tên ô ở §4 |
| GM | `T776/C6_AZTEC_GameManager.ts` | Ai gọi gì, khi nào; đọc `config`, `last_state` |
| AC | `T835/C6_ApiClient.ts` | Lớp REST: header, bọc `data`, mã lỗi, **gửi lại**, `toWsUrl` |
| SS | `T835/C6_SocketService.ts` | 251 dòng, đọc trọn: bọc Centrifuge |
| CF | `T833/centrifuge.js` | 4.404 dòng: thư viện Centrifuge — bộ mã JSON, bắt tay, ping |
| SR | `T778/C6_AZTEC_SettingsRepository.ts` | `GAME_ID = "gps_aztec"`; `loadBaseUrl()` **ghi cứng** địa chỉ nhà cung cấp |
| SYM | `T776/C6_AZTEC_SymbolDefinitions.ts` | Mã ký hiệu và `payout` |
| HIST | `T778/C6_AZTEC_HistoryApiAdapter.ts` | 45 dòng, đọc trọn: bộ dịch phiếu cược |
| ẢNH | `assets/resources/c6-resources/c6-aztec/textures/i18n/vi/` | 8 ảnh luật tiếng Việt |

Không có **bản ghi** khung của server nhà cung cấp trong bundle (khác nhóm Ktek, vốn có `_frompack/*_Tutorial_VND.json`).
Nên mọi khẳng định dưới đây đến từ **mã client** — tệp và dòng ghi ngay tại chỗ — chứ không từ một phiên đã ghi.

---

## 2. Cửa C6: REST

`AC:511` `doRequest`. JSON, `Content-Type: application/json`. Header (`AC:538-540`):

| Header | Giá trị |
|---|---|
| `x-token` | Token phiên **của sảnh** (`T070/BaseScene.ts:561` đưa vào; `T837/C6_SettingsRepository.ts:28-31` đọc `localStorage.user_token`) |
| `x-game-id` | `gps_aztec` |
| `x-currency` | `VND` |

Trả lời **đúng** bọc trong `{data: …}`. Trả lời **lỗi** là HTTP không-2xx với thân `{error:{code,message}}` (`AC:498`
`createHttpError` lấy `body.error.code`, không có thì lấy mã HTTP).

| Lời gọi | Ai gọi | Trả |
|---|---|---|
| `GET /c6/slots/game-info?game_id=gps_aztec` | `GM:178`, `GM:956` | `user {currency, fullname, main_balance}` · `game {last_state, config {bet_amounts[], base_bet}}` |
| `POST /c6/slots/spin` `{spin_id, bet_type:0, feature_buy:0\|1, bet_amount}` | `GM:245` | một khung bước (§4) |
| `GET /c6/slots/tickets?game_id&page&limit` | `GM:432` | §8 |
| `GET /c6/slots/tickets/<id>?game_id` | `GM:449` | §8 |

`GM.applyConfig` đọc `data.user.{currency,fullname}` và `data.game.{last_state,config}`; `initBetConfigs` đọc
`config.bet_amounts` (tự sắp xếp) và `config.base_bet`, rồi `setBet(stepBet || base_bet || bet_amounts[0])`.

🔴 **Mọi hỏng hóc khác — tạm thời hay lỗi của ta — trả `NETWORK_BUSY` / 503.** Đó là mã **duy nhất** client coi là lỗi kết
nối (`AC.isConnectionError`) và gửi lại, **mười lần, cách nhau hai giây**, với **cùng `spin_id`** (`AC:311`, `AC:430`). Một
hỏng hóc khoác mã khác làm người chơi mất vòng quay đã bị trừ tiền; khoác mã này thì nó được hỏi lại dưới cùng khoá và kho
phiên trả lại đúng bước đã ghi (§10).

---

## 3. Cửa C6: socket

`/c6/connection/ws`, **giao thức Centrifuge v2, mã hoá JSON** (`CF` encodeCommands/decodeReplies). Client mở nó với
`new Centrifuge(url, {websocket, token, data:{game_id, currency}})` (`SS`). 🔴 `game-info` chỉ được gửi **sau khi** socket
lên (`GM.fetchConfig` → `waitForConnection()`).

Game chỉ cần **bốn** thứ, nên cửa này là một lớp nhỏ viết tay — **không** dựng một server Centrifuge thật:

| Việc | Hình dạng |
|---|---|
| Lên | lệnh `connect` mang token ⇒ trả `{"id":N,"connect":{"client":"<guid>","ping":25,"pong":true,"data":{"uid","avatar","main_balance"}}}` (`CF._connectResponse` đọc `client`, `ping`, `pong`, `data`; `GM.handleSocketConnected` đọc `data.{avatar,main_balance,uid}`) |
| Đăng ký kênh | lệnh `subscribe` kênh `uid` (`AC.subscribeSocket(t)` đăng ký **đúng chuỗi uid**); `GM.handleSocketSubscribed` đọc `data.main_balance` |
| Ví đổi | đẩy `{"push":{"channel":"<uid>","pub":{"data":{"main_balance":N}}}}` |
| Ping | server gửi một trả lời **không có `id` và không có `push`** ⇒ client đáp `[{}]` (`CF`) |

Chi tiết của cửa:

- Nhiều lệnh tới trong **một** khung text, nối bằng `"\n"`; trả lời từng lệnh một.
- 🔴 `subscribe` **chỉ** được chấp nhận cho kênh của chính socket đó, mọi kênh khác trả mã **103** (permission denied): tên
  kênh là một id người chơi, và một socket không bao giờ được biết số dư của người khác.
- 🔴 Nâng cấp WebSocket được **chấp nhận TRƯỚC** khi đọc token, vì token nằm trong lệnh `connect` chứ không nằm trong query.
  Socket không gửi `connect` trong 15 giây thì bị đóng bằng một hẹn giờ.
- Lệnh lạ có `id` ⇒ mã **108** (not available). Khung quá 8 KiB ⇒ đóng.
- Ping của server: mỗi 25 giây.

Caddy (`deploy/portal/Caddyfile`): `/c6/connection/ws` (có `stream_close_delay 5m`, `stream_buffer_size 4KiB`) và
`/c6/slots/*` đi thẳng tới `gamehost:8080`, **không viết lại đường dẫn**. CSP sẵn có `connect-src 'self'
wss://{$PLATFORM_SITE_HOST}` nên không phải nới gì.

🔴 Bóng Đá Nova và Capybara dùng chung lớp dây này nhưng sảnh thật **giấu** chúng: **không** nới thêm gì cho chúng.

### 3.1 🔴 Ví đẩy trong lúc một bước đang diễn — giữ phần thắng lại

**Đã kiểm trên mã client** (câu hỏi của lead, 28/12): nhãn ví **chỉ** đi theo con số được đẩy, và **dán ngay** khi nó tới.
Không có chỗ nào che, không có tween, không có chốt chặn trong lúc trục đang quay:

| Mắt xích | Nguồn | Làm gì |
|---|---|---|
| publication | `SS.subscribe` → `n.on("publication")` → `AC:143-150` phát `WS_SUBSCRIBED` | chuyển thẳng `data.main_balance` |
| `handleSocketSubscribed` | `GM:969-978` | gọi `setBalance` không hỏi gì |
| `setBalance` | `GM:503-509` | khác giá trị cũ ⇒ phát `BALANCE_CHANGED` |
| hud | `T782/C6_AZTEC_HudController.ts:30` | `onBalanceChanged = updateBalance.bind(this)` |
| bảng ví | `T782/C6_AZTEC_BalancePanel.ts:83-87` | `balanceCounter.setValue(t.value, counterOptions)` |
| bộ đếm | `T779/C6_AZTEC_CounterController.ts:28-37` | `setValue` ⇒ `_updateLabel` **ngay**; `play()` mới là cái chạy số, và nhãn ví không gọi nó |

Mà COMMIT của một bước xảy ra **trước khi** client bắt đầu quay trục, nên đẩy cả ví lúc ấy là **nói trước kết quả**. Khoảng
diễn thật của client: một vòng quay thường hạ trục trong chưa tới 1 giây (`SS` NORMAL — `durationSpin` 0,05 s, `startStagger`
0,1 s, `stopStagger` 0,05 s), còn **một bước tầng rơi mất 2,25 s** (`SR:8-10` — vanish 1 s, transform 1 s, drop 0,25 s).

Cho nên **`C6Sockets` giữ phần thắng của bước lại** cho tới khi client có đủ khoảng diễn ấy:

- Lúc bước xong: đẩy **ví đã xem** = ví thật − `single_step_amount_won` của **chính bước ấy** ⇒ người chơi thấy **tiền cược
  bị trừ ngay**, không thấy tiền thắng.
- Chốt tan sau `C6Sockets.PlayOut` = **2,5 s** (phủ bước tầng rơi dài nhất) ⇒ đẩy ví **thật**.
- Hoặc tan **sớm hơn**: bước kế tiếp chiếm chỗ chốt, và `watched` của bước ấy đã gồm mọi khoản thắng trước nó — client hỏi
  bước kế là bằng chứng nó đã diễn xong bước trước.
- Ví đổi **vì lý do khác** (nạp, thưởng, game khác) trong lúc chốt đang giữ: cũng bị hạ xuống mức đã xem, **nhưng** chốt
  nhận luôn ví mới ấy làm cái sẽ đẩy lúc tan ⇒ tiền nạp không phải chờ người chơi bấm tiếp mới hiện.
- 🔴 Chỉ hạ **XUỐNG**, không bao giờ nâng lên: một lần đẩy không bao giờ báo nhiều hơn số sổ cái đang giữ. Và không quyết
  định nào dựa vào con số được đẩy — mọi vòng quay quyết trong giao dịch sổ cái của nó.
- Không áp cho `game-info`: khung `last_state` là bước client **khôi phục**, và `user.main_balance` cùng phản hồi ấy là ví
  thật. Vào lại giữa tầng rơi thì vốn đã là lộ.

Cùng lý do với mini slot của Sunwin, vốn **không đẩy gì cả** (`LedgerBalancePublisher` + `BalancePushPolicy`). Khác ở chỗ:
mini slot Sunwin **tự hỏi** số dư khi máy dừng, còn client C6 **không bao giờ hỏi** — nên không thể bỏ đẩy, chỉ giữ lại được.

Bài kiểm: `Platform.GameHost.Tests/C6WalletHoldTests.cs` (6 bài, đẩy đọc từ `C6Socket` thật đã `connect` + `subscribe`).

---

## 4. `spin_info` — khung một bước

Một hình dạng duy nhất cho: trả lời của `spin`, `game.last_state`, và từng phần tử của `spins[]` trong một phiếu cược.
`{created_at, spin_info}` (`AD:44-46`). Mọi tên dưới đây đọc từ `AD:47-110` (`fromAbbrev`).

| Ô | Kiểu | Nội dung |
|---|---|---|
| `spin_id` | chuỗi | Id của **chính bước này** (§10) |
| `next_spin_id` | chuỗi | Id client phải gửi cho bước sau. Phiên đã xong ⇒ id mở phiên kế tiếp |
| `spin_type` | số | 1 vòng quay thường · 4 tầng rơi thường · 21 vòng miễn phí · 22 tầng rơi trong vòng miễn phí |
| `next_spin_type` | số | Bước sau sẽ là loại nào |
| `bet_amount` | số | **Tiền phiên đã đặt** — gấp 50 lần với vòng mua |
| `coin_size` | số | Xu đường = cược ÷ 20 |
| `step_bet` | số | **Cược thường**, tức `coin_size × 20`: bảng cược của client đọc ô này nên vòng mua không làm nó nhảy chỗ |
| `global_multiplier` | số | Hệ số nhân **bước này** được trả ở |
| `number_of_ways` | số | Số cách của bàn (2.025–32.400) |
| `number_of_ways_per_reel` | mảng 6 | Số ký hiệu mỗi trục bày ra; tích của chúng là ô trên |
| `reel_layout` | mảng 30 | Bàn chính, `reel × 5 + row`, 🔴 **hàng 0 ở DƯỚI** (`AD:252-256` `bottomYFromBottomIndex`) |
| `top_reel_layout` | mảng 4 | Hàng trên, `Top[reel − 1]` |
| `extra_box` | đối tượng | Hộp cao, **khoá là ô thấp nhất của hộp** (`AD:252-254`); mỗi hộp `{box_type, first_position, last_position, level_state}` (`AD:245-250`; `level_state` được đọc vào khối rồi không ai nhìn — ta gửi lại chính `box_type`) |
| `extra_box_before` | đối tượng? | Hộp **như trước bước này**; vắng khi không có gì để nối (§5) |
| `respin_state` | đối tượng? | `{symbol_state_transition}` — xem §5 |
| `positions_to_be_replaced` | mảng | Ô chính đã nổ, tăng dần |
| `top_positions_to_be_replaced` | mảng | Ô hàng trên đã nổ |
| `line_wins` | đối tượng | mã ký hiệu (chuỗi) → tiền |
| `symbol_win_ways_count` | đối tượng | mã ký hiệu → số cách |
| `winning_positions` | đối tượng | mã ký hiệu → ô chính đã sáng |
| `top_winning_positions` | đối tượng | mã ký hiệu → ô hàng trên đã sáng |
| `total_win` | số | Phiên đã trả bao nhiêu **tới hết bước này** |
| `single_step_amount_won` | số | **Riêng bước này** trả bao nhiêu |
| `current_balance` | số | 🔴 Ví **ngay sau bước này** (§4.1) |
| `free_spin_state` | đối tượng? | §6; vắng khi phiên chưa từng mở vòng miễn phí |
| `game_mode_level`, `next_game_mode_level` | số | 0 — game này không có bậc chế độ |

🔴 **Ba ô ta KHÔNG gửi**, dù server nhà cung cấp có:

- `original_reel_layout`, `original_top_reel_layout` — `gridFromRlTrl` (`AD:218-236`) **ưu tiên** bản `original_` hơn bản ta
  gửi, nên gửi nó là vẽ lại cái bàn bước này **bắt đầu** từ đó.
- `positions_to_be_replaced_partial` — chỉ server nào nổ **nửa** một hộp mới cần.

`AD:154-156` `getWins` đi qua **các khoá của `line_wins`** rồi tra ba bảng kia bằng **cùng khoá**, không hề kiểm khoá có
hay không: nên mọi ký hiệu thắng phải có mặt ở **cả bốn**, hai bảng vị trí là mảng **rỗng** chứ không vắng mặt.

### 4.1 🔴 `current_balance` là ví sau ĐÚNG bước ấy

Không phải tổng cả phiên. Một bước mang tổng sẽ nói trước kết quả của tầng rơi cho người chơi trước khi tầng rơi kịp diễn.
Popup lịch sử vẽ ô này thẳng ra (`T786/C6_AZTEC_PopupHistoryDetail.ts:229`, rỗng khi ô vắng). Ta đọc nó từ **sổ cái**
(`Cc30SlotStepBalances`): số dư tài khoản chính sau giao dịch của bước ấy. Bước không chuyển tiền không có giao dịch riêng,
nên lấy bước có tiền **gần nhất trước nó** — đúng con số người chơi đang nhìn.

---

## 5. Nối bàn giữa hai bước

🔴 Bẫy đắt nhất của game này. `reconcileGridWithPreviousSpin` (`AD:337-392`) chỉ chạy cho `spin_type` **4 và 22**, và nó
đọc `positions_to_be_replaced` / `_partial` / `top_positions_to_be_replaced` từ `spin_info` của bước **TRƯỚC**, còn
`respin_state` / `extra_box_before` / `extra_box` từ bước **NÀY**. Lệch một ô là ký hiệu nhảy chỗ và console in một trong
ba dòng:

- `[C6_AZTEC] Skip ordered carry …`
- `[C6_AZTEC] Skip carry …`
- `[C6_AZTEC] N retained block(s) … could not be reconciled`

Bài e2e **bắt buộc không** được thấy dòng nào trong số đó.

Nên:

- Hộp chỉ đặt trên bàn mở màn và **không bao giờ dời chỗ** (thiết kế §2). Một hộp đã là Wild mà thắng thì **nổ** và trục ấy
  hết hộp — client coi là khối biến mất, chuyện nó xử được.
- Chỉ ô **ngoài** hộp mới vào `positions_to_be_replaced`: hộp thắng thì **biến** chứ không nổ, và ta nói ra điều đó.
- `respin_state.symbol_state_transition`: khoá là **một ô bên trong hộp** — client chỉ dùng khoá để tìm hộp phủ ô ấy
  (`AD:400-404`), và ô thấp nhất là ô `extra_box` vốn đã khoá theo. Giá trị `{old_symbol, new_symbol}` (`AD:424-425`;
  `new_symbol` = 0 nghĩa là hộp giữ nguyên ký hiệu).
- `extra_box_before` chỉ gửi khi **có** hộp để nối; `respin_state` chỉ gửi khi **có** hộp biến. 🔴 Và không bao giờ gửi
  chúng trên một bước client **không** nối (loại khác 4 và 22) — nó sẽ âm thầm bỏ qua rồi vẽ lại bàn từ đầu.

---

## 6. Vòng quay miễn phí

`free_spin_state` (`AD:98-104`):

| Ô | Nội dung |
|---|---|
| `current_spin` | 🔴 Số spin miễn phí **CÒN LẠI** sau bước này, không phải số đã chơi |
| `total_spins` | Tổng số spin vòng này đã được cho |
| `accumulated_win` | Vòng này đã trả bao nhiêu |
| `additional_spins` | Bước này cho thêm bao nhiêu spin (mở vòng hoặc nổ lại) |
| `extra_spins_from_scatter` | Trong số đó bao nhiêu là của Scatter thừa |

Vì sao `current_spin` là **còn lại**: popup lịch sử đọc `p = totalSpins − currentSpin` rồi vẽ "spin p / total_spins"
(`T786/C6_AZTEC_PopupHistoryDetail.ts:222`), còn popup mở vòng đọc **chính ô ấy** là "bạn được bấy nhiêu lượt" (`GM:329`,
`GM:547`) — đúng con số bước mở vòng để lại. Cùng nghĩa ở
`T782/C6_AZTEC_AutoSpinButtonController.ts:141`, `T781/C6_AZTEC_WinEffectsController.ts:223`,
`T786/C6_AZTEC_PopupHistoryPayout.ts:229`.

---

## 7. Mua tính năng

`POST /c6/slots/spin` với `feature_buy: 1`. Giá **50 × cược** (`T785/C6_AZTEC_PopupFeatureBuy.ts:43`, `:56`) — server phải
thu **đúng** bằng ấy, nên vòng mua là một bậc phụ riêng của thang cược (`AztecGame.BuyExtraLevel`, 1.000 xu đường thay vì
20).

🔴 Vòng mua **luôn mở** vòng miễn phí: Scatter được đặt lên bàn mở màn của nó. Kể cả khi auto thua bắt nó — bài học 633:
vòng vẫn mở, đủ 10 spin, và không spin nào trả gì (`AztecSession.Starved`). Không lệnh quản trị nào hợp với cược đã mua
(thiết kế §7).

🔴 `feature_buy: 1` gửi **giữa** một tầng rơi hay **trong** vòng miễn phí bị **từ chối**: phiên đang dở lấy tiền cược từ
chính phiên chứ không từ `bet_amount` của lời gọi (§10).

---

## 8. Lịch sử cược

`GET /c6/slots/tickets?game_id&page&limit` trả `items[]`, `limit`, `page`, `total`, `ticket_total_bet`,
`ticket_total_profit`. Mỗi `item`: `{ticket_id, has_free_spin, bet_time, total_bet, profit}`.
🔴 `items` **luôn phải có mặt**: `HIST` gọi `.map` mà không kiểm.

`GET /c6/slots/tickets/<id>?game_id` trả đúng một `item` như trên **cộng** `spins[]`, mỗi phần tử là một khung bước đủ (§4).

- `ticket_id`: `HIST` cắt `ticket_id.split("_")[0]` làm `transactionId`, nên id được ghép **8 ký tự + `"_"` + 24 ký tự** từ
  `public_id` dạng `"N"` của phiên, và dịch ngược lại khi tra.
- `bet_time` và `created_at` của từng bước: lấy từ `Cc30SlotStepBalances.OpenedAt` (bước có tiền sớm nhất của phiên).
- `ticket_total_bet` / `ticket_total_profit`: tổng **của trang đang xem** (ghi rõ ở đây vì nó là một lựa chọn: client chỉ vẽ
  nó dưới bảng của trang).
- Tên game trong lịch sử chung của client là `Treasures of Aztec` (`T606/GamePlayManager.ts:157`); trong sảnh và lịch sử
  của **ta** là "Kho Báu Aztec", mã ngắn `AZ`.

---

## 9. Mở game và phiên dở

`game-info` trả `game.last_state` là **một khung bước đủ**, luôn luôn:

- Người chơi có phiên **chưa xong** ⇒ bước mới nhất của phiên ấy; client vẽ lại bàn và đi tiếp từ `next_spin_id`.
- Người chơi có phiên **đã xong** ⇒ bước cuối của nó.
- 🔴 Người chơi **chưa từng chơi** ⇒ vẫn một khung đủ, với một bàn **không trả gì**, rút ra rồi vứt đi: không phiên, không
  tiền, không ghi gì (`AztecFrames.Idle`). Bắt buộc vì `toDomain` của client **ném lỗi** trên payload không có `reel_layout`
  (`AD:7-11`).

Rời game giữa một tầng rơi rồi vào lại: `last_state` mang đúng bước dở, `next_spin_id` là id bước sau, và lời gọi `spin`
tiếp theo **không** mang tiền cược mới (§10).

---

## 10. 🔴 `spin_id` là khoá chống trùng

Client gửi lại một lời gọi mất tích **tới 10 lần, cách nhau 2 giây, với cùng `spin_id`** (`AC:311`, `AC:430`). Nên:

1. `spin_id` **là** khoá chống trùng của vòng quay. `SpinAsync` **tra nó trước tiên**: có bước đã ghi dưới id ấy thì trả lại
   đúng khung ấy — không rút lại, không trừ tiền lần hai.
2. 🔴 Cùng khoá mà khác `bet_amount` hay khác `feature_buy` thì **TỪ CHỐI** (555), không bao giờ trả bước cũ dưới giá mới
   (CLAUDE.md §3.1 quy tắc 3).
3. Id được **tính ra**, không rút ngẫu nhiên, nên một bước dựng lại từ dòng đã lưu — việc mà cả lịch sử lẫn một lần gửi lại
   đều làm — phát ra đúng hai id cũ:
   - bước trong phiên: `s{sessionId}v{version}`
   - vòng quay mở phiên kế tiếp: `p{playerId}o{sessionId phiên trước}` (0 nếu chưa có phiên nào)
4. Phiên đang **giữa tầng rơi hoặc trong vòng miễn phí**: tiền cược lấy từ **phiên**, không từ `bet_amount` của lời gọi; và
   `feature_buy` khác 0 ở đó bị **từ chối**.

---

## 11. Không có hũ

Game không có hũ nào: `JackpotLadder.None`, `game.cc30_slot_pool` **không có dòng nào** của 635, ô sảnh không có nhãn hũ, và
khung không có ô hũ nào. Một dòng quỹ không ai bơm sẽ giữ tiền không bao giờ ra.

---

## 12. Mã lỗi

Sáu mã client hiểu (`AC:498` và các chỗ bắt nó):

| Mã | Nghĩa | Khi nào ta trả |
|---|---|---|
| `401` | Chưa đăng nhập | `x-token` sai hoặc hết hạn |
| `403` | Cấm | Lời gọi không nêu game nào của cửa này. Không dùng cho lệnh cấm của admin: client hiện popup "lỗi kết nối" có nút thử lại |
| `555` | Bảo trì hệ thống | Lời gọi sai giao thức, cùng khoá khác nội dung (§10.2), phiên không còn ở chỗ ấy |
| `82555` | Bảo trì game | Công tắc 635 đóng (503), hoặc người chơi bị admin cấm game này (403): popup bảo trì đưa về sảnh. Phiên đang mở vẫn quay tiếp tới hết |
| `4501` | Đã đăng nhập nơi khác | Phiên đăng nhập bị kết thúc |
| `1002` | Không đủ tiền | Ví không đủ cho cược (hay cho giá mua) |
| `NETWORK_BUSY` / 503 | — | **Mọi thứ còn lại** (§2) |

---

## 13. Vá client AZ1

Ở các bản client trước `*-2812c`, game không chạy được **chỉ** vì hai đoạn trong client (chat 04 vá; nhật ký ở [`VA-CLIENT.md`](VA-CLIENT.md)):

1. `T778/C6_AZTEC_SettingsRepository.ts:21-32` — `loadBaseUrl()` trả **địa chỉ ghi cứng của nhà cung cấp** ⇒ phải trả
   `location.origin + "/c6"`.
2. `T835/C6_ApiClient.ts:634` — `toWsUrl` chỉ biết **hai** dạng địa chỉ của nhà cung cấp (`https://c6-api…` → `wss://c6-ws…`
   và `https://api…` → `wss://ws…`); địa chỉ nào khác thì nó trả một đường dẫn trần kèm
   `console.warn("Using unformatted WS connection")` ⇒ với địa chỉ của ta phải trả `wss://<host>/c6/connection/ws`.

Thêm một phát hiện nhỏ của gói 1, chat 04 quyết định có vá hay không: avatar của C6 là một sprite-frame `Avatar0`…`AvatarNN`
trong atlas **thương hiệu** (`avatars/102/avatar`, `avatars/103/avatar`), và thương hiệu chỉ lấy từ **một** chỗ:
`cc.sys.localStorage.getItem("enviroment")` chứa "hit" thì `"103"`, ngược lại `"102"` — Go88 `T832/C6_BrandAvatarService.ts:12-18`,
Hitclub `T833/C6_BrandAvatarService.ts:12-18`, hai bản giống hệt nhau; bảng avatar vào panel phía dưới qua
`T782/C6_AZTEC_BalancePanel.ts:5,51`. Không bản nào đọc `GameConfigManager.enviromentName` hay `brandCode`.
🔴 **Khoá `enviroment` chỉ được ghi ở hai chỗ, cả hai đều không chạy ở cổng của ta**: `versionInfo.brand` khi hồ sơ **có**
`versionInfo` (Go88 `T592/LoadingScene.ts:825` và `T592/LoadingSceneWebcc.ts:467`; Hitclub `:849` và `:483`) — hồ sơ của cả hai
cổng không có `versionInfo`; và `"test"` khi `enviromentName` chứa "test" (Go88 `LoadingSceneWebcc.ts:442`, Hitclub `:451`) —
tên môi trường của ta không chứa "test". Nên trước AZ1, atlas avatar của C6 rơi về **102 ở CẢ HAI cổng** — chat 04 đo trên bản sao, trình duyệt sạch:
`localStorage.enviroment` là `null` ở cả hai cổng. **AZ1 đã vá**: ngay sau khi dựng dịch vụ, panel đặt lại brand theo tên
cổng của chính client — `this.avatars.brand = GameConfigManager.getInstance().enviromentName.includes("hit") ? "103" : "102"`
(Hitclub `T783/C6_AZTEC_BalancePanel.ts:59`, Go88 `T782/C6_AZTEC_BalancePanel.ts:59`) ⇒ sau AZ1: Hitclub 103, Go88 102, đo trên
bản sao. Khoá `enviroment` vẫn không ai ghi; AZ1 không đụng `C6_BrandAvatarService`.

Bài e2e `aztec-flow` chạy thẳng trên `*-2812c` (28/12, hai cổng 46/46, máy chủ không còn để ô ở diện bảo trì). Bản client cũ hơn
mở ô này là gọi địa chỉ của nhà cung cấp: quay lui client thì đóng công tắc 635 và đưa ô về lại `TilesUnderMaintenance`.

---

## 14. Câu đã chốt

- Lead chốt: tỉ lệ trả **95 %** (±0,5 điểm) cho cả vòng thường lẫn vòng mua; thang cược mười bậc 1.000…1.000.000, mặc định
  10.000; trọng số ký hiệu, cỡ hộp, tần suất Scatter tự chọn và ghi ở [`THIET-KE-SLOT-AZTEC.md`](THIET-KE-SLOT-AZTEC.md) §4.
- Lead chốt: dùng **nguyên họ slot đã có** — luật là một `ICc30Slot`, tiền đi qua `Cc30SlotSessionStore`; chỉ **đường dây**
  là mới. Chỗ nào họ ấy ghi cứng cc30 thì sửa ở **tầng họ**, trong một commit `feat(slots):` riêng.
- Lead chốt: đường dẫn server `/c6/slots/*` và `/c6/connection/ws`, **cùng origin**, thêm vào `deploy/portal/Caddyfile`.
- Lead chốt: **không** nới gì cho Bóng Đá Nova và Capybara.
- Khoản trả **đúng bằng 1,0× tiền cược** (thiết kế §6): đã giải quyết ở tầng họ trên main, `5ed551b98`, deploy lượt 38.
