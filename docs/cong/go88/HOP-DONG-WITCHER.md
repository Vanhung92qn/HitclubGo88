# Hợp đồng dây: The Witcher (`kts_9985`, mã chuẩn 620)

Ngày: 2026-12-27 · Trạng thái: ĐÃ DỰNG (gói 1 chat 35 đợt 4) — luật, dây, tiền, quản trị, lịch sử, đối soát đã xong và xanh;
công tắc `game.game_switch` 620 còn **ĐÓNG** (V960), mở khi deploy.

Mục lục: 1 Phạm vi và nguồn · 2 Vào bàn · 3 Lệnh lên · 4 Khung xuống · 5 Bản ghi thật của server cũ · 6 REST và cửa ·
7 Hũ trên sảnh · 8 Từ chối · 9 Câu đã chốt

Thiết kế (luật, tỉ lệ trả, bảng DB, quản trị): [`THIET-KE-SLOT-WITCHER.md`](THIET-KE-SLOT-WITCHER.md).
Nền chung của nhóm Ktek: [`KHAO-SAT-KTEK.md`](KHAO-SAT-KTEK.md).

## 1. Phạm vi và nguồn

Một ô sảnh `kts_9985` "The Witcher", bundle `ktek_slot_9985`, **biến thể A** của dây slot Ktek (KHAO-SAT-KTEK.md §3.2:
`USE_SHORT_PARAM` không khai ⇒ tên ô dài, thân lồng, boolean JSON thật).

Nguồn (chỉ đọc, hai cổng trùng từng byte — `cmp` 2026-12-27):

| Viết tắt | Tệp (tính từ `assets/`) |
|---|---|
| W | `subgames/ktek_slot_9985/scripts` — mã của bundle |
| TDATA | `subgames/ktek_slot_9985/_frompack/TutorialDataSpin9985.json` — **bản ghi khung THẬT của server Ktek**, sha256 `e6bb5bf…0160edf` |
| GSS | `scripts/T321/gameStateSlot.js` — máy trạng thái mạng slot đời cũ |
| DIR | `scripts/T310/Director.js` — đạo diễn chung slot đời cũ |
| GN | `scripts/T240/game-network.js` — vận chuyển (socket.io v2, XOR, `q52`) |
| JP | `scripts/T322/Jackpot.js` — đọc khoá hũ trong game |
| LOBBY | `backend/src/Platform.Api/Dialects/SimmsJson/Lobby/{go88,hitclub}.capturedLobby.json` |

Ảnh luật: `W/../Sprites/Info_1.png` … `Info_4.png` (243 cách thắng, bảng trả, vòng miễn phí, hũ "Săn Tiền Thưởng").

## 2. Vào bàn

Cửa **cc30** (`Platform.GameHost/Games/Cc30/**`), đúng như Xì Dách 2422 và Bắn Cá: socket.io v2 ở `/socket.io/`, phong bì
XOR, uplink `q52`. `ICc30Game.ServiceId` của game này là `"9985"`.

- `extendData` của khung vào bàn mang **một ô**: `mBet` = `"1;1000,2;5000,3;10000,4;30000,5;100000"`
  (`Cc30SlotFrame.Ladder`). Client đọc `mBet`, lấy **ký tự đầu** mỗi khoá làm mức cược (DIR:325-331 →
  `MoneyDataStore.createDefaultBet`, `T245/MoneyDataStore.js:11-36`) ⇒ server ghi đè bậc cược của `Config9985.js STEPS`.
  Game này không mang gì từ phiên trước (`TrialCarries.None`) nên không có `eb`.
- Phiên đang mở gửi kèm trong khung vào bàn dưới khoá `<userId>` (`WitcherFrames.Resume`): lưới của vòng tính tiền,
  các cách thắng của nó, `freeGameTotal` / `freeGameRemain`, lưới vòng miễn phí cuối, `extend.fwm` / `fmbl` / `subSym1`.
  Không có `commandId` (chưa có lệnh nào của phiên mới).
  - 🔴 Và `lastEvent` với **đúng một** ô kết quả: `freeGameResult` của vòng miễn phí vừa chơi, chưa chơi vòng nào thì `normalGameResult` của
    vòng tính tiền (không `jpInfo`, không `freeGame`: client đã diễn xong lúc bước đó tới). Trước khi đọc các ô trên, client gọi
    `formatData` (`T310/Writer.js:10-15` → `T550/DataStore9985.js:38-78`), hàm này lấy kết quả từ `t.lastEvent`; thiếu là ném lỗi, nút quay
    xám và ván không đi tiếp được. Thiếu từ lúc mở game tới 28/12.
- 🔴 Hũ trong game: khoá **`TWITCHER_JP_GRAND`** — tiền tố `TWITCHER_JP_` (`Config9985.js JP_PREFIX_EVENT`) + tên bậc,
  **không có ký tự mức cược** (`WitcherFrames.PoolKey`). Bản này **ghi đè** `renderJackpot` của họ: `T553/Jackpot9985.js:20-31`
  đọc `this.jackpotData[this.JP_Names[0]]`, tức chữ "GRAND" trơ sau khi cắt tiền tố — không phải khoá theo mức cược của lớp cha
  (`T322/Jackpot.js:98-112`, JP:108, :159-161, :253-258, vốn là dạng của cả họ). Một khoá ⇒ **một quỹ** dùng chung cho cả 5 mức
  cược (§7, V961). Tự nhiên phải vậy: `jud` đi ra cả kênh `presence-9985-jackpot` mà mọi người chơi cùng mở, nên một khoá trơ
  không thể mang số của riêng một mức cược.

## 3. Lệnh lên

| `cmd` | Nghĩa | Thân |
|---|---|---|
| `ng` | vòng tính tiền | `betId` (khoá mức cược), `commandId` |
| `fg` | một vòng miễn phí | `commandId` |
| `glt` | xin khung mới nhất (bắt kịp sau mất mạng) | `commandId` |
| `…-trial-request` | bảy lệnh chơi thử | như trên, không chạm tiền |

Biến thể A ⇒ tên ô **dài**: `commandId`, `code`, `extendData`, `jackpot`, `groupChannelName`, và khung xuống **lồng**
`data[serviceId].data` (`Cc30SlotDialect.Long`). `maxConcurrentCommand = 1` (GSS:332).

## 4. Khung xuống

Một bước = một khung `state-updated`. Ô của khung (`WitcherFrames.Step`):

| Ô | Khi nào | Nội dung |
|---|---|---|
| `id`, `userId`, `serviceId`, `stateType` | luôn | `id` là `public_id` của phiên; `serviceId` = `stateType` = `"9985"` |
| `commandId`, `version`, `betId`, `isFinished`, `isTrialMode` | luôn | `isTrialMode` **false** trên mọi khung thật |
| `normalGameMatrix`, `normalGameTableFormat` | luôn | lưới vòng tính tiền đi theo **mọi** bước của phiên; format `[3,3,3,3,3]` |
| `normalGamePayLines`, `normalGameWinAmount` | khi vòng tính tiền có cách thắng | tiền của **cách thắng**, không gồm hũ |
| `freeGameTotal` | khi phiên có vòng miễn phí | 8 |
| `freeGameRemain` | khi còn > 0 | bỏ hẳn ô khi hết |
| `freeGameMatrix`, `freeGameTableFormat`, `freeGameWinAmount` | từ bước miễn phí đầu tiên | `freeGameWinAmount` cộng dồn cả vòng miễn phí |
| `freeGamePayLines` | khi vòng miễn phí đó có cách thắng | |
| `extend` | luôn (rỗng `{}` nếu không có gì) | `subSym1` (ô song kiếm) ở vòng tính tiền; `fwm` (nhân **sau**), `fmbl` (vạch **sau**, bỏ khi 0) ở vòng miễn phí |
| `lastEvent` | luôn | `commandId` + đúng một trong `normalGameResult` / `freeGameResult` |
| `winAmount` | khi phiên đã được trả > 0 | **tổng của cả phiên**, gồm hũ |
| `winJackpotAmount` | khi bước đó nổ hũ | tiền hũ + bù |

`lastEvent.normalGameResult`: `matrix`, `payLines` (nếu có), `winAmount` (**cách thắng + hũ**), `subSym1` (nếu có),
`jpInfo` `"0;<tiền>.00"` (nếu nổ hũ; W/T552/SlotGameWriter9985.js:235-241, 296-300), `freeGame` 8 (nếu mở vòng miễn phí).

`lastEvent.freeGameResult`: `matrix`, `payLines` (`"<ô>;<tiền>.00;<số ô>;<số cách>;<trả/cách>;<nhân>.0"`), `winAmount`,
`fwm`, `fmbl` (bỏ khi 0), `flwc` (số lá K1 rơi trong vòng đó, bỏ khi 0).

🔴 Dòng `payLines` mang **nhân trước khi vạch tăng**, và một cách thắng không có K1 trong chuỗi thì luôn `1.0`.

## 5. Bản ghi thật của server cũ

TDATA giữ **5 phiên** server Ktek đã chơi (user167): 4 phiên một bước và 1 phiên 9 bước (vòng miễn phí trọn 8 lượt).
`WitcherFramesTests` chơi lại đúng 5 phiên đó qua `WitcherGame` + `WitcherFrames` và so **từng khoá, từng giá trị**;
chỉ bỏ ra khoá của bản chơi thử (`trialJpl`, `trialJplWin`, `updateTrialBet`) và của hướng dẫn (`isFinishedTutorial`).
Hai khoá cố tình khác và được kiểm riêng: `betId` (bản ghi dùng bậc cược **chơi thử** `STEPS`, server gửi bậc của mình
trong `mBet`: "60" ↔ "40", "50" ↔ "50") và `isTrialMode` (luôn false trên khung thật).

Ba điều **chỉ bản ghi mới nói ra**, đã chốt từ nó:

1. **Lá K1 (Phép) đếm thành `fwm` bản sao** của ký hiệu trên guồng đó — không phải "nở ra 3 ô". Dòng
   `'8;600000.00;3;12;10;2.0'` của vòng miễn phí 2 ra 18 nếu "nở ra", ra **12** nếu "đếm fwm"; server nói 12.
2. `fwm` là nhân **sau** bước, `fmbl` là vạch **sau** bước; dòng `payLines` lại mang nhân **trước** (vòng 5: trước 3, sau 4,
   cả ba dòng ghi "…;3.0").
3. `lastEvent.*.winAmount` của vòng tính tiền gồm **cả hũ** (phiên 2: `jpInfo` 50.001.600, không có `payLines`, mà
   `winAmount` vẫn 50.001.600), còn `normalGameWinAmount` ở tầng khung thì chỉ là tiền cách thắng — phiên 2 bỏ hẳn ô đó.

🔴 **Điều thứ tư, tìm ra ngày 2026-12-27** bằng một lượt chạy trình duyệt (`e2e/genb-witcher-flow.mjs`), sau khi gói 1 đã lên main:
bản ghi viết hũ **một khoá duy nhất**, `TWITCHER_JP_GRAND`, **một ô mỗi khung** — không bao giờ có mức cược trong khoá, dù phiên 0
và 1 cược bậc 4 còn ba phiên kia bậc 5. Trước đó đúng hai khoá `trialJpl` / `trialJplWin` bị `WitcherFramesTests` bỏ ra là chỗ giấu
điều này; nay có bài riêng đọc chúng (`The_recorded_trial_pools_name_one_key_with_no_bet_level`).

Hũ trong bản ghi: **một quỹ** mang từ phiên này sang phiên khác, mỗi vòng nuôi 1 % của **chính nó** — 50.000.300 (vòng 30.000) →
50.000.600 → nổ 50.001.600 rồi về hạt giống 50.000.000 → 50.001.000 → 50.002.000. Hạt giống của bản chơi thử là
`DEFAULT_TRIAL_JACKPOT` 5e7; quỹ thật của ta gieo 10.000 xu của **bậc 1** = 500.000 (§7).

## 6. REST và cửa

Bốn tuyến, dưới tiền tố `/cc30/` của cửa (`Cc30SlotRest`):

| Tuyến client gọi | Hằng | Client hỏi ở |
|---|---|---|
| `history/getHistoryUserSpins` | `SpinsPath` | `scripts/T328/BetHistory.js:37` |
| `history/getHistoryUserSpinSummary` | `SummaryPath` | `scripts/T328/BetDetailHistory.js:125` (bản dọc `T325/BetDetailHistoryPortrail.js:132`) |
| `history/getHistoryUserSpinDetails` | `DetailsPath` | `scripts/T328/BetDetailHistory.js:203` (bản dọc `:198`) |
| `jackpothistory/slot` | `JackpotHistoryPath` | `scripts/T244/JackpotHistory.js:32` (tiền tố `kts_`) |

🔴 `deploy/portal/Caddyfile` dòng `@genbKtekRest` đã mở thêm bốn tuyến này; cửa phải nạp lại khi deploy.
`DeployConsistencyTests.PortalCc30` ghim cả danh sách.

**Lúc nào gọi tuyến nào** (đo bằng lượt trình duyệt 2026-12-27): mở popup lịch sử ⇒ `getHistoryUserSpins`; bấm một hàng ⇒
**chỉ** `getHistoryUserSpinSummary`, và trang mở ra là trang **tóm tắt** của chính game (`SlotHistorySummary9985`: `#<8 ký tự
cuối>`, tổng thắng, bốn dòng NORMAL / FREE / JACKPOT / BONUS; `BetDetailHistory.renderTotalPage` xoá tiêu đề và để trống
`labelTotalWin` — hai thứ ấy là của các trang sau). `getHistoryUserSpinDetails` chỉ đi khi bấm **"next"** sang trang một vòng
quay (`BetDetailHistory.onNextButton`).

## 7. Hũ: MỘT quỹ, MỘT khoá

🔴 Trong game và trên sảnh là **cùng một khoá**, `TWITCHER_JP_GRAND`, và sau nó là **một quỹ duy nhất** mà cả 5 mức cược cùng
chơi (`WitcherGame.PoolLevel` = 1; `Games.Slots.Cc30.ICc30Slot.PoolBet`). Họ cc30 giữ một quỹ cho **mỗi** mức cược; bản này
không, vì client chỉ đọc được một khoá.

Ba nguồn nói cùng một điều:

1. `T553/Jackpot9985.js:20-31` đọc `jackpotData[JP_Names[0]]` — khoá có mức cược để nhãn hũ trong game đứng ở 0 (§2);
2. bản ghi thật của server cũ: `trialJpl` / `trialJplWin` chỉ có `TWITCHER_JP_GRAND`, một ô mỗi khung (§5);
3. sảnh: ô `kts_9985` của cả bốn tab cược (1K, 5K, 10K, 100K) mang cùng `gameIdJackpot` và cùng `mucCuoc`
   `TWITCHER_JP_GRAND` (LOBBY:104-108; client đọc `t[gameIdJackpot][jackpotMucCuoc]`, `T588/JackpotContent.ts:66-71`).

Cách ta làm:

- **Quỹ**: một dòng `game.cc30_slot_pool` của `(620, bậc 1, GRAND)`, gieo 10.000 xu của bậc 1 = **500.000**, nuôi **1 % của
  chính số tiền mỗi vòng cược** (bậc 5 nuôi 1.000, bậc 1 nuôi 10). V960 từng gieo cả 5 bậc; **V961** xoá bốn bậc 2-5 (chúng
  chưa từng được ghi: 620 chưa bao giờ mở) và khẳng định bằng `RAISE EXCEPTION` nếu bất kỳ cái nào có số dư.
- **Ván nói ra quỹ nó chơi**: cột `game.cc30_slot_session.pool_level` (V961), viết lúc mở ván từ `ICc30Slot.PoolBet`; nằm
  trong bộ "mở ván là bất biến" của trigger `trg_cc30_slot_session_guard`. Đối soát và trang quản trị đọc quỹ theo cột đó,
  **không** theo `bet_level` (`LedgerReconciler.Cc30Slot`, `game.slot_admin_jackpots`) — đọc theo `bet_level` thì ván bậc 5
  hoá ra "đụng quỹ không phải của mình".
- **Sảnh**: host gửi số của chính quỹ đó trong khung 10000 keyed (`SimmsJsonLobbyJackpotRows.ReadKeyedAsync` →
  `SlotFrames.LobbyKeyedJackpots`; ô và khoá ở `Cc30LobbyTiles`). Game đóng thì **không có dòng nào**, không bao
  giờ gửi 0 bịa.
- **Danh sách công khai** `GET /api100/gameapi/public/jackpot/all` (dây Sunwin, client đời B không gọi) kê đúng một dòng khi
  game mở: `Cc30SlotPoolReader.ReadIconPoolsAsync`.

**Tỉ lệ trả**: hạt giống là một số xu cố định của bậc 1, nên phần hũ trong RTP **giảm khi cược lên** — 1,18 % ở bậc 1 và
1,00 % ở bậc 5; tổng 95,12 % và 94,94 %, cả hai trong dải 94-96 % lead giao (`WitcherRtpTests`). Nếu gieo thẳng 50.000.000
như bản chơi thử thì bậc 1 lên ~112 % — nên không lấy (lead chốt 2026-12-27).

## 8. Từ chối

Bảng mã lỗi của họ slot ở SL:319-382 (`0001` hết tiền, `0007` không có phiên, `0014` không có cửa miễn phí, `0029` bảo trì).
`Cc30SlotGame` đổi `Cc30SlotRefusal` sang các mã đó; phiên đã bị nén trả `Cc30SlotRefusal.Compacted`.

## 9. Câu đã chốt

- **Mức cược**: 5 bậc, 1.000 / 5.000 / 10.000 / 30.000 / 100.000; xu = tổng cược ÷ 20 (`Config9985.js TOTAL_BET_CREDIT: 20`).
  Sảnh xác nhận (`configJackpotsNode.mucCuocKt` 1000/5000/10000/100000 cho `kts_9985`) — bậc 30.000 không có tab sảnh riêng.
- **Một hũ** ("Săn Tiền Thưởng", `JP_NAMES ["GRAND"]`), nổ bằng song kiếm trên cả 5 guồng, **ngay ở vòng tính tiền**:
  phiên kết thúc ở đó.
- **Một quỹ cho cả 5 mức cược**, khoá `TWITCHER_JP_GRAND`, gieo 500.000 (10.000 xu của bậc 1), nuôi 1 % tiền cược của chính
  vòng đó; ván ghi `pool_level` để nói nó chơi cho quỹ nào (§7; chủ/lead chốt 2026-12-27, V961).
- **Vòng miễn phí** 8 lượt, mở bằng 3 Scatter (chỉ guồng 2-3-4).
