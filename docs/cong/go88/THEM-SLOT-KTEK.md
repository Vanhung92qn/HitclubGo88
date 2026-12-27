# Thêm một slot Ktek vào cổng

Ngày: 2026-12-27 · Trạng thái: HIỆN HÀNH — danh sách đầy đủ những chỗ một bản slot cc30 mới phải chạm, theo đúng thứ tự, rút từ
lần dựng The Witcher 620 (gói 1 và 1b của chat 35). Đọc cùng [`KHAO-SAT-KTEK.md`](KHAO-SAT-KTEK.md) (game nào, biến thể nào) và
[`THIET-KE-SLOT-WITCHER.md`](THIET-KE-SLOT-WITCHER.md) (một bản đã làm trọn trông thế nào).

Mục lục: 1 Dùng khi nào · 2 Đọc client trước khi viết dòng mã nào · 3 Luật · 4 Khung · 5 Cắm vào host và sảnh · 6 Trang admin ·
7 Migration và đối soát · 8 Test · 9 e2e: năm bẫy phép đo · 10 Docs, số cấp phát, báo lead

## 1. Dùng khi nào

Khi dựng **bản thứ hai trở đi** của họ slot cc30 trên dòng Hitclub + Go88 (`kts_*`, `ktek_slot_*`). Ngăn xếp dùng chung đã có và
**không phải làm lại**: vận chuyển cc30 (socket.io v2, XOR, `q52`), phiên chơi và sổ cái (`game.cc30_slot_*`, AK 67, RK 25), kho
hũ, bơm `jud`, REST lịch sử, nén 30 ngày, đối soát, trang admin. Việc của một bản mới là **luật + khung + một nhúm dòng khai báo**.

🔴 Một bản mới **không xin AK hay RK mới**: ký quỹ hũ là `AccountKind.Cc30SlotJackpot = 67`, tham chiếu là
`LedgerReferenceKind.Cc30SlotSession = 25` — của cả họ, có cột `game_id` (`CLAUDE.md` §2). Xin số mới là dấu hiệu đã đi lệch họ.

## 2. Đọc client trước khi viết dòng mã nào

Ba thứ phải đọc xong **trước** khi chốt bảng cược và số quỹ hũ. Đọc nhầm thứ tự là phải làm lại cả migration (The Witcher mất
một gói — V961 — vì chốt bốn quỹ rồi mới đọc ra client chỉ đọc một khoá).

1. **Biến thể dây** (A / B / C — [`KHAO-SAT-KTEK.md`](KHAO-SAT-KTEK.md) §3): `USE_SHORT_PARAM` trong `Config<svc>.js` của bundle.
   Có ⇒ khoá ngắn, thân phẳng (`Cc30SlotDialect.Short`); không ⇒ khoá dài, thân lồng dưới `data[serviceId].data`
   (`Cc30SlotDialect.Long`, `Platform.GameHost/Games/Slots/Cc30/ICc30SlotFrames.cs:109-115`). Chỉ cần đặt `Dialect` trong lớp
   khung, không rẽ nhánh trong mã game.
2. 🔴 **`JP_NAMES` của lớp Jackpot riêng của bundle** và **khoá hũ của sảnh**. Hai chỗ này quyết định **có bao nhiêu quỹ**:
   - `JP_NAMES` (lớp `Jackpot` trong bundle của game) nói client đọc được mấy khoá, tên gì.
   - `Platform.Api/Dialects/SimmsJson/Lobby/jackpotConfig.json` — dòng của ô sảnh (`"kts_9985": {"jackpotKeys":
     ["TWITCHER_JP_GRAND"], "indexKey": "0"}`, :66) — và các hàng `mucCuocJackpots` của ô ấy trong
     `*.capturedLobby.json`: chúng nói **mỗi mức cược có hàng hũ riêng hay cả game chung một hàng**.
   - Client đọc **một khoá** cho mọi mức cược ⇒ cả game **một quỹ chung**: `ICc30Slot.PoolBet` trả về một mức cố định
     (`Games.Slots/Witcher/WitcherGame.cs` `PoolLevel`/`PoolOwner`), và `PoolKeyOf` chỉ nhận đúng tầng đó
     (`Platform.GameHost/Games/Slots/Witcher/WitcherFrames.cs:29`). Client đọc khoá **theo mức cược** (`…_<mức>_GRAND`) ⇒ giữ mặc
     định của họ: một quỹ mỗi mức cược mỗi tầng.
   - Chọn sai thì người chơi thấy một con số, sổ cái giữ một con số khác.
3. **Bảng cược**: `BET_IDS` / `STEPS` / `TOTAL_BET_CREDIT` trong `Config<svc>.js` ⇒ `BetLadder` (`Games.Slots/Cc30/CoinBet.cs:31`).
   Mức cược của DB chạy 1..10 (`ck_cc30_slot_session_bet_level`, V390); `firstExtraKey` là chữ đầu của khoá `mb` mà client gửi.

## 3. Luật — `backend/src/Games.Slots/<Bản>/`

Một lớp `ICc30Slot` (`Games.Slots/Cc30/Cc30Slot.cs:87`) thuần: không đồng hồ, không I/O, không RNG tự tạo (`CLAUDE.md` §8). Phải có:

| Thành viên | Ghi chú |
|---|---|
| `ServiceId`, `GameId` | `"9985"`, `620`. Service là `GAME_ID` của client, gid là mã chuẩn do lead cấp |
| `Bets`, `Jackpots` | `BetLadder`, `JackpotLadder` (mầm + phần vạn góp mỗi lượt) |
| `TrialCarries` | Trạng thái lúc vào chơi thử, để lượt thử đầu khớp cái client đang vẽ |
| `PoolBet` | §2.2. Mặc định `bet => bet`; bản một quỹ trả mức cố định |
| `Orders` | Danh sách lệnh admin, đúng thứ tự trang sẽ hiện. Mọi lệnh phải `Fits` ít nhất một mức cược |
| `Fits` | Lệnh nào áp được lên mức cược nào |
| `Spin`, `Advance` | Lượt tính tiền mở phiên; mọi bước sau |

`Orders` và `Fits` phải khớp **cả hai chiều** — bài `Cc30SlotOrdersTests` quét mọi (kind, tier) và bắt cả hai lỗi: lệnh hiện mà
không áp được, lệnh áp được mà trang không hiện.

Đăng ký bản vào `Cc30Slots.All` (`Games.Slots/Cc30/Cc30Slot.cs:137`) — chỗ duy nhất của họ biết có những bản nào.

## 4. Khung — `backend/src/Platform.GameHost/Games/Slots/<Bản>/<Bản>Frames.cs`

Một lớp `ICc30SlotFrames` (`.../Cc30/ICc30SlotFrames.cs:13`): `Dialect`, `PoolPrefix`, `PoolKeyOf`, khung của lượt quay, của phiên
đang dở, của lịch sử (`getHistoryUserSpins`, `…Summary`, `…Details`), `BettingLines`. Phần vận chuyển, ví, chat, chống trùng: của
họ, không chạm.

## 5. Cắm vào host và sảnh

| Tệp | Thêm gì |
|---|---|
| `Platform.GameHost/Games/Slots/Cc30/Cc30SlotHosting.cs:47-51` | một `ICc30Game` nữa: `new <Bản>Game()` + `new <Bản>Frames()` |
| `Platform.GameHost/Games/Slots/Cc30/Cc30SlotsModule.cs:20` | gid vào điều kiện mở REST của họ |
| `Platform.GameHost/Realtime/Dialects/SocketDialects.cs:136` | `<Bản>Game.Gid => services.AddCc30Slots()` |
| `.../SocketDialects.cs:347` | hàng hũ sảnh, nếu ô của game có hàng hũ |
| `Platform.GameHost/Games/Slots/LobbyJackpotRows.cs` | cách đọc hàng hũ của ô (một khoá hay theo mức cược) |
| `Platform.Infrastructure/Hosting/WireDialect.cs:67` | gid vào danh sách game của dây `SimmsJson` |
| `Platform.Api/Dialects/SimmsJson/Lobby/jackpotConfig.json` | dòng `jackpotKeys` + `indexKey` của ô |
| `Platform.Api/Dialects/SimmsJson/SimmsJsonRest.AllGamesHistory.cs:75` | ô + tên game trong lịch sử chung |
| `Platform.Infrastructure/Lobby/HistoryRounds.cs:1343, 1380, 1397` | tên game, mã ngắn, cách kể kết quả một phiên |
| `Platform.Infrastructure/Lobby/BannerTaps.cs:124` | ô sảnh, nếu banner bấm vào được |
| `deploy/portal/Caddyfile:254` | chỉ khi bản mở thêm tuyến REST mới; tuyến slot đã có đủ |

Không có chỗ nào phải rẽ nhánh theo tên cổng: khác nhau giữa Hitclub và Go88 là **công tắc cổng** (`PortalGames.Serves`).

## 6. Trang admin — đúng **một** mục

`backend/src/Platform.Admin/web/src/cc30Slots.ts`: thêm một mục `{ name, rtp, rtpSource, orders }` theo gid. Từ mục đó tự có:

- trang riêng của game dưới **Chỉnh cầu** (`gamePages.tsx` dựng mỗi gid một trang từ `CC30_SLOT_IDS`, không phải sửa);
- hàng của game ở **Auto thua** (`AutoLose.tsx` đọc danh sách từ `/api/admin/cc30-slots`, lọc theo `/api/admin/portal-games`);
- tên và huy hiệu của game trên mọi trang mục Slot (`SlotParts.tsx` nạp họ cc30 từ chính bảng này).

🔴 **Không thêm ô chỉnh auto thua vào trang game**: auto thua chỉ ở mục Auto thua (chủ dự án chốt). Trang game chỉ hiện nó.

Backend của trang đã có sẵn cho cả họ: `Platform.Admin/AdminCc30SlotEndpoints.cs` (danh sách bản, bảng một game, auto thua, lệnh),
`Cc30SlotAdmin`, hàm SQL `game.admin_cc30_slot_board` (V282) và `game.admin_cc30_slot_levers` (V962). Bản mới **không thêm endpoint
nào** ⇒ `Listings/Admin*.frozen.txt` không đổi.

## 7. Migration và đối soát

Một tệp SQL trong dải V của chat (xem §10), nội dung tối thiểu như `V960_witcher.sql`: các hàng `game.cc30_slot_pool` (mầm +
`contribution_bp`) và `game.game_switch` **đóng**. Kèm một migration EF cùng mốc trong dải của chat, bọc `EmbeddedSql.Read(...)`,
`Down` ném `NotSupportedException`.

Đối soát: họ đã đăng ký sẵn (`Cc30SlotReconciliation` trong `ReconciliationCatalog.cs:28,61`) và đọc theo `game_id`, nên bản mới
**không phải thêm câu nào**. Chạm vào `LedgerReconciler.Cc30Slot.cs` thì phải chạy trọn `*Reconcil*` và ghi lại
`ReconciliationSnapshot`.

🔴 Migration có backfill phải thử trên DB **có dòng** (`PostgresFixture.MigrateThroughAsync` + seed mọi trạng thái), không phải
template rỗng (`CLAUDE.md` §4).

## 8. Test

| Bộ | Vì sao |
|---|---|
| `Games.Slots.Tests` lọc `*<Bản>*` | luật, bảng trả ghim theo **ảnh luật của bundle**, RTP, bản ghi thật |
| `Games.Slots.Tests` lọc `*Cc30SlotOrders*` | `Orders` ⇔ `Fits` |
| `Platform.GameHost.Tests` lọc `*<Bản>*` | khung, cổng vào, 🔴 bài golden so với bản ghi thật phải so **cả `trialJpl`** (khoá hũ chơi thử, `Platform.Protocol/Slots/Cc30SlotWire.cs:48`): nó là chỗ duy nhất bắt được khoá hũ sai hoa thường hay sai số mức |
| `Platform.GameHost.Tests` lọc `*Composition*` | host dựng được; ghi lại golden nếu đổi |
| `Platform.Ledger.Tests` lọc `*Cc30Slot*` | lược đồ, mầm hũ, phiên, nén |
| `Platform.Identity.Tests` lọc `*Cc30Slot*` | lệnh admin, bảng, vai trò hàm SQL |
| `Platform.Identity.Tests` lọc `*SlotSectionAdminTests*` | 🔴 mỗi slot Ktek mới **làm tăng số ô** của bài này |
| `Platform.Api.Tests` lọc `*GenerationBLobby*` | ô sảnh, hàng hũ, cảnh có thật ở **cả hai** client |

Test có DB cần **cả hai** biến: `ConnectionStrings__PlatformTest` và `PLATFORM_REQUIRE_DATABASE=1` — thiếu biến thứ hai thì bài bị
bỏ qua mà vẫn in "Passed!". Luôn đọc dòng `skipped:`.

## 9. e2e: năm bẫy phép đo

Kịch bản mẫu: `e2e/genb-witcher-flow.mjs`, đăng ký trong `e2e/genb-local.mjs`.

🔴 **Build host trước**: kịch bản chạy `bin/Debug/net10.0/<P>.dll` của `Platform.Migrator`, `Platform.Api`, `Platform.GameHost`,
`Platform.Worker`. Build mỗi project test rồi chạy e2e = đo **bản cũ** (đã mất một vòng vì chuyện này).

Năm bẫy đã dính, đừng dính lại:

1. **Nhãn ví viết tắt**: client vẽ `5M`, không vẽ `5.000.000` (`utils.formatWalletMoney`). So nhãn với nhãn client *sẽ* viết, đừng
   bóc chữ số.
2. **Cutscene nổ hũ bật node trước khi điền số rồi tự đóng**: phải chờ vòng lặp giữ con số cuối cùng nó hiện, không đọc một phát.
3. **Trang "chi tiết lịch sử" mở ra là trang tóm tắt của riêng game** (`SlotHistorySummary<svc>`); `getHistoryUserSpinDetails` chỉ
   đi khi bấm **next**. Đọc nhầm nhãn của trang tổng là đọc nhãn đã bị xoá.
4. **Đếm lượt miễn phí**: sổ ghi xong trước khi khung cuối tới bộ ghi ⇒ chờ đủ số khung rồi mới đếm.
5. **`won` của phiên gồm cả tiền dòng lẫn hũ**: số nổ hũ phải tính `quỹ trước + ⌊cược × contribution_bp / 10000⌋`, đừng so `won`
   với riêng phần hũ mà `jpInfo` hay lịch sử kể.

## 10. Docs, số cấp phát, báo lead

- Hai tệp cho mỗi bản: `HOP-DONG-<GAME>.md` (dây, dẫn `file:dòng` của **cả hai** client) và `THIET-KE-SLOT-<GAME>.md` (luật, chọn
  tỉ lệ, RTP). Một dòng trong [`README.md`](README.md); `docs/NHAT-KY.md` và `docs/THUAT-NGU.md` ở **commit docs riêng cuối**.
  Chạy `python -B tools/doc_refs.py` trước khi commit docs.
- Số (V, mốc EF, cổng PG, và gid) do lead cấp cho từng chat — đề xuất dải cho 12 bản còn lại ở
  [`KHAO-SAT-KTEK.md`](KHAO-SAT-KTEK.md) §8.4. **Không** xin AK/RK mới (§1).
- Vá client thì không tự sửa: viết mục "Chờ gói" trong báo cáo, lead chuyển chat của client.
