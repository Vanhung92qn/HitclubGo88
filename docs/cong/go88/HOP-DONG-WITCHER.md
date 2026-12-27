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
- Hũ trong game: khoá `TWITCHER_JP_<khoá mức cược>_GRAND` (`Cc30SlotFrame.PoolKey` với tiền tố `TWITCHER_JP_` =
  `Config9985.js JP_PREFIX_EVENT`). Client cắt tiền tố rồi đọc ký tự mức cược và tên bậc: JP:108, :159-161, :253-258.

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

Hũ trong bản ghi: quỹ lên 300 ở vòng 30.000 và 1.000 ở vòng 100.000 (1 %), về 50.000.000 sau khi nổ = 10.000 xu × 5.000.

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

## 7. Hũ trên sảnh

Hai chỗ, **hai khoá khác nhau** — đừng lẫn:

- **Trong game**: `TWITCHER_JP_<khoá mức cược>_GRAND`, một quỹ cho mỗi mức cược (§2).
- **Trên sảnh**: ô `kts_9985` của cả bốn tab cược (1K, 5K, 10K, 100K) đọc **một** khoá `TWITCHER_JP_GRAND`
  (LOBBY:104-108, cùng `gameIdJackpot` và `mucCuoc` ở mọi tab; client đọc `t[gameIdJackpot][jackpotMucCuoc]`,
  `T588/JackpotContent.ts:66-71`). Host gửi số của **mức cược lớn nhất** trong khung 10000 keyed
  (`SimmsJsonLobbyJackpotRows.ReadKeyedAsync` → `SlotFrames.LobbyKeyedJackpots`) — đúng con số nhãn mặc định của chính
  client (`jackPotDefault "55,000,000"`, `DEFAULT_TRIAL_JACKPOT` GRAND 5e7). Game đóng thì **không có dòng nào**, không bao
  giờ gửi 0 bịa.
- Danh sách công khai `GET /api100/gameapi/public/jackpot/all` (dây Sunwin, client đời B không gọi) vẫn kê GRAND của từng
  mức cược khi game mở: `Cc30SlotPoolReader.ReadIconPoolsAsync`.

## 8. Từ chối

Bảng mã lỗi của họ slot ở SL:319-382 (`0001` hết tiền, `0007` không có phiên, `0014` không có cửa miễn phí, `0029` bảo trì).
`Cc30SlotGame` đổi `Cc30SlotRefusal` sang các mã đó; phiên đã bị nén trả `Cc30SlotRefusal.Compacted`.

## 9. Câu đã chốt

- **Mức cược**: 5 bậc, 1.000 / 5.000 / 10.000 / 30.000 / 100.000; xu = tổng cược ÷ 20 (`Config9985.js TOTAL_BET_CREDIT: 20`).
  Sảnh xác nhận (`configJackpotsNode.mucCuocKt` 1000/5000/10000/100000 cho `kts_9985`) — bậc 30.000 không có tab sảnh riêng.
- **Một hũ** ("Săn Tiền Thưởng", `JP_NAMES ["GRAND"]`), nổ bằng song kiếm trên cả 5 guồng, **ngay ở vòng tính tiền**:
  phiên kết thúc ở đó.
- **Vòng miễn phí** 8 lượt, mở bằng 3 Scatter (chỉ guồng 2-3-4).
