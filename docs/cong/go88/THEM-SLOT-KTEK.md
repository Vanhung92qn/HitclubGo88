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

Hai chỗ bản ghi mẫu thường **không có ca**, nên bài vàng xanh mà người chơi vẫn đứng hình:

- 🔴 **Bản có nổ dây chuyền: `fg` phải có ở khung KẾT THÚC lượt tính tiền.** Client chỉ mở vòng miễn phí từ khung đó và không giữ gì
  của khung trước. Lượt vừa trúng vòng vừa còn nổ thì gửi `fg` ở bước quay **và** ở bước rơi cuối cùng. 621 và 622 đã dính (28/12).
- 🔴 **Khung nối lại có một hình cho MỖI trạng thái phiên có thể bị bỏ dở**: giữa chuỗi nổ của lượt tính tiền, giữa chuỗi nổ của
  vòng miễn phí, giữa mini game… 633 bỏ dở trong vòng miễn phí từng làm client ném lỗi ở mọi bước sau đó (28/12).
- 🔴 **Bản tên ô dài (`ktek_slot_99xx`): khung nối lại phải mang `lastEvent` với đúng MỘT ô kết quả**, dù bản ghi mẫu không có khung nối lại
  nào. Client gọi `formatData(t)` trước khi đọc các ô khác (`T310/Writer.js:10-15`); thiếu là văng `Cannot read properties of undefined` và ván
  đứng luôn. 624, 625 dính lúc dựng; 620 và 627 dính tới 28/12 khi đang mở cho người chơi, vì kịch bản của hai bản không tải lại trang giữa ván.

## 5. Cắm vào host và sảnh

| Tệp | Thêm gì |
|---|---|
| `Games.Slots/Cc30/Cc30Slot.cs` (`Cc30Slots.All`) | một dòng `new <Bản>Game()`, theo gid. Host, REST của họ, chỗ đọc hũ và trang admin tự nhận bản từ danh sách này |
| `Platform.GameHost/Games/Slots/Cc30/Cc30SlotHosting.cs` (`Version`) | một dòng `<Bản>Game.Gid => (new <Bản>Game(), new <Bản>Frames())` |
| `Platform.GameHost/Games/Slots/Cc30/Cc30LobbyTiles.cs` (`All`) | một dòng cho ô sảnh: mã ô, mức cược mà client có chỗ đọc, cách viết khoá; kèm một `InlineData` ở `Cc30LobbyTilesTests` ghi đúng các khoá client đọc |
| `Platform.Infrastructure/Hosting/WireDialect.cs:67` | gid vào danh sách game của dây `SimmsJson` |
| `Platform.Api/Dialects/SimmsJson/Lobby/jackpotConfig.json` | dòng `jackpotKeys` + `indexKey` của ô |
| `Platform.Api/Dialects/SimmsJson/SimmsJsonRest.AllGamesHistory.cs:75` | ô + tên game trong lịch sử chung |
| `Platform.Infrastructure/Lobby/HistoryRounds.cs:1343, 1380, 1397` | tên game, mã ngắn, cách kể kết quả một phiên |
| `Platform.Infrastructure/Lobby/BannerTaps.cs:124` | ô sảnh, nếu banner bấm vào được |
| `deploy/portal/Caddyfile:254` | chỉ khi bản mở thêm tuyến REST mới; tuyến slot đã có đủ |

Không có chỗ nào phải rẽ nhánh theo tên cổng: khác nhau giữa Hitclub và Go88 là **công tắc cổng** (`PortalGames.Serves`).

## 6. Trang admin — đúng **một** mục

`backend/src/Platform.Admin/web/src/cc30Slots.ts`: thêm một mục `{ name, badge, rtp, rtpSource, orders, art }` theo gid. Từ mục đó tự có:

- trang riêng của game dưới **Chỉnh cầu** (`gamePages.tsx` dựng mỗi gid một trang từ `CC30_SLOT_IDS`, không phải sửa);
- hàng của game ở **Auto thua** (`AutoLose.tsx` đọc danh sách từ `/api/admin/cc30-slots`, lọc theo `/api/admin/portal-games`);
- tên và huy hiệu của game trên mọi trang mục Slot (`SlotParts.tsx` nạp họ cc30 từ chính bảng này).

Ngoài mục đó, `gameNames.ts` cần tên game (`GAME_NAMES`) và gid trong nhóm "Slot Ktek" của hộp "Cấm game" / "Khoá chat" (`GAME_FAMILIES`);
quên một trong hai thì `LobbyGameNamesTests` đỏ.

🔴 **Không thêm ô chỉnh auto thua vào trang game**: auto thua chỉ ở mục Auto thua (chủ dự án chốt). Trang game chỉ hiện nó.

Backend của trang đã có sẵn cho cả họ: `Platform.Admin/AdminCc30SlotEndpoints.cs` (danh sách bản, bảng một game, auto thua, lệnh,
lưới), `Cc30SlotAdmin`, hàm SQL `game.admin_cc30_slot_board` (V282), `game.admin_cc30_slot_levers` (V962) và
`game.admin_cc30_slot_steps` (V963). Bản mới **không thêm endpoint nào** ⇒ `Listings/Admin*.frozen.txt` không đổi.

### 6.1 Hai thứ bản mới phải khai

**(a) Luật đọc lại lưới của chính mình** — `ICc30Slot.ReadGrid(string shown)` trong `Games.Slots/<Bản>/<Bản>Game.cs`:

```csharp
public Cc30SlotGrid? ReadGrid(string shown)
{
    var step = ReadShown(shown);
    if (step.Spin is { } spin) { … }        // lượt tính tiền
    return step.Free is { } free ? … : null; // lượt miễn phí; bước không có lưới thì null
}
```

- `Cc30SlotGrid(Reels, Rows, Cells, Lit, Marks, Free)`: `Cells` là **mã ký hiệu của chính bản** (`<Bản>Symbols`), xếp **theo cuộn**,
  ô `(cuộn, hàng)` là `Cells[cuộn * Rows + hàng]`, **hàng 0 ở trên**. `Lit` = ô ăn tiền, `Marks` = ô mang ký hiệu phụ (song kiếm của
  Witcher), cả hai **tăng dần, không trùng**. `Free` = lưới của lượt miễn phí.
- 🔴 **Cuộn cao thấp khác nhau** (Ngũ Long 9987 vòng miễn phí `[3,4,4,4,3]`; 9906 là `[2,3,4,4,3,2]` — **sáu** cuộn): `Rows` là
  **cuộn cao nhất**, lưới vẫn là **hình chữ nhật** `Reels × Rows`, ô không có thật ghi **mã `Cc30SlotGrid.NoCell` (= 0)** — đặt ở
  đầu hay cuối cuộn tuỳ bản. Nhờ vậy **một chỉ số = một ô** ở mọi nơi. `Lit`/`Marks` **không bao giờ** gọi tên ô mã 0. Trang
  **không vẽ gì** ở ô đó và **căn giữa** phần cuộn thật có (`justify-content: center` trên `.cc-reel`, `--cc-tall` cho cuộn vẽ cao).
  🔴 **Số cuộn và số hàng lấy từ lưới server gửi, KHÔNG lấy từ khối `art`**: ván thường và vòng miễn phí của cùng một bản có thể
  khác hình (Ngũ Long thường 5×3, miễn phí 5×4) — vì vậy khối `art` **không có** trường `reels`/`rows`.
  🔴 **Trên dây client có thể đọc lưới dạng DỒN**, không phải hình chữ nhật: Ngũ Long gửi `freeGameMatrix` **18 ô** kèm
  `freeGameTableFormat` `[3,4,4,4,3]`, và `extend.fSubSym` đánh chỉ số **theo lưới dồn** (`TutorialData9987.json` — đọc theo hình
  chữ nhật 4 hàng sẽ ra "cuộn 0 hai ô", vô nghĩa). Dồn/giãn là việc của **lớp khung của bản**, không rò lên tầng họ:
  `Cc30SlotGrid` luôn là hình chữ nhật có mã 0.
- Ô ăn tiền tính bằng `WaysTable.Lit(cells, rows, win, wilds)` — cùng bộ wild mà `Read` đã dùng, không tự viết lại. Nó lấy số cuộn
  từ chính `cells.Length / rows` (không ghi cứng 5) và bỏ qua ô mã 0.
- 🔴 `ReadGrid` phải đọc được cả `shown` **đã bị cắt** `After` / `Winner` / `Reveals`: phiên còn mở đi qua `game.slot_admin_seen`
  (V470) để trang không nhìn trước người chơi. Chỉ đụng `Spin` / `Free`, đừng đụng `After`.
- JSON riêng của bản **không bao giờ ra trình duyệt**: endpoint `GET /api/admin/cc30-slots/{gid}/grids` đổi `shown` thành số rồi mới
  gửi đi.

**(b) Khối `art` trong `cc30Slots.ts`** — không có khối này trang vẫn đủ số liệu, chỉ là không có hình:

| Trường | Là gì |
|---|---|
| `dir` | `'/cc30/<gid>'` — thư mục ảnh, không có dấu `/` cuối |
| `title` | ảnh chữ tựa game, vẽ ở đầu trang (bỏ trống nếu bản không có) |
| `accent` | **một** màu của bản, viết `'r, g, b'`; chỉ dùng để pha khung lưới và dòng đang mở, **không** đụng nền hệ thống |
| `symbols` | `{ <mã>: 'tên tiếng Việt' }` — tooltip và alt của ô |
| `tall` | mã phủ **cả cuộn** (Geralt): cuộn nào hàng nào cũng mã đó thì vẽ **một ảnh cao**, như game vẽ |
| `swapped` | mã mà game vẽ **ảnh khác ở một cuộn** (Witcher: Triss cuộn 1, Yennefer cuộn 5 — `SlotTableHistory9985.js:50-52`) |
| `mark` | ký hiệu phụ mà `Marks` đánh dấu, kèm tên |

**Ảnh**: chép **nguyên byte** từ bundle client vào `backend/src/Platform.Admin/web/public/cc30/<gid>/`, đặt tên theo **mã server**:
`symbol-<mã>.png`, thêm `title.png`, `mark.png` và ảnh của `swapped` nếu có. Tên frame trong prefab là nguồn sự thật — đọc
`_frompack/SlotSymbol<service>.prefab` (mảng `symbols`) rồi tra uuid sang tệp qua `.meta`, đừng đoán theo tên tệp (bản dịch ngược
tách tệp trùng tên vào `Sprites/_2/`, `Sprites/_9/`… nên `Sprites/K1.png` và `Sprites/_9/K.png` là hai thứ khác nhau).
🔴 Có bản **không để ảnh ký hiệu trong `Sprites/` chút nào**: Kho Báu Tứ Linh 9991 để cả 17 ảnh trong `_autoatlas/trang_17f87744c/`,
và ở đó tên tệp lệch tên ô nặng hơn nữa — `3.png` ở gốc đúng là ô `3` (rồng) nhưng `2.png` ở gốc là **một khung sáng**, còn cá chép
(ô `2`) nằm ở `4/2.png`. Chép theo tên tệp ra **8 trên 17 ảnh sai**. Đi qua prefab là bắt buộc, không phải lời khuyên.

Lệnh chép (Git Bash, chạy từ `backend/src/Platform.Admin/web/public`; nguồn chỉ đọc, hai cổng giống hệt nhau — đã băm đối chiếu):

```bash
S="C:/Hitclubgo88/Client/hitclub/assets/subgames/ktek_slot_<service>/Sprites"
mkdir -p cc30/<gid> && cp "$S/_6/2.png" cc30/<gid>/symbol-1.png   # … một dòng một mã
python -I -c "
import hashlib,glob,os,struct
for p in sorted(glob.glob('cc30/<gid>/*.png')):
    b=open(p,'rb').read(); w,h=struct.unpack('>II',b[16:24])
    print(p, f'{w}x{h}', len(b), hashlib.sha256(b).hexdigest())
print('TOTAL', sum(os.path.getsize(p) for p in glob.glob('cc30/<gid>/*.png')))"
```

**Cỡ**: ký hiệu của Ktek là **170×170 px quanh đó**, 10–30 KB một tệp — chép thẳng, **không cần thu nhỏ**. Trần của cả trang là
**~1,5 MB**; The Witcher 17 tệp hết **346 KB**. Quá trần thì giảm bằng `ffmpeg -i a.png -vf scale=120:-1 b.png` và ghi cỡ mới vào
`SOURCES.md` (lúc đó sha256 trong `SOURCES.md` là của **tệp nguồn**, ghi rõ "đã thu nhỏ").

Mỗi thư mục kèm **`SOURCES.md`** (mẫu: `public/cc30/620/SOURCES.md`): mỗi tệp một dòng — mã, hình gì, đường dẫn nguồn trong client,
px, byte, sha256 — và dòng chứng minh mã nào là ảnh nào (`_frompack/SlotSymbol<service>.prefab`, mảng `symbols`).

🔴 **Không chép ảnh in thương hiệu nhà vận hành cũ.** CSP của trang admin: không ảnh `data:`, không thuộc tính `style` trong HTML
(React `style={{…}}` thì được — `vars()` trong `Cc30SlotPage.tsx`).

## 7. Migration và đối soát

Một tệp SQL trong dải V của chat (xem §10), nội dung tối thiểu như `V960_witcher.sql`: các hàng `game.cc30_slot_pool` (mầm +
`contribution_bp`) và `game.game_switch` **đóng**. Kèm một migration EF cùng mốc trong dải của chat, bọc `EmbeddedSql.Read(...)`,
`Down` ném `NotSupportedException`.

🔴 **Ba dòng bắt buộc, kể cả bản không có hũ** (V1071, 28/12): `game.game_switch` (đóng) · `game.session_game` (phiên của
chính người chơi dẫn ván, không có lệnh chạy nền) · **`game.cc30_slot_version`** — danh sách bản của họ cc30 mà trang admin đọc
để liệt kê game. Trước V1071 trang admin tìm game của họ bằng bảng quỹ hũ, nên bản KHÔNG có hũ (Khủng Long 633) không có ô
tổng quan, không có dòng công tắc và thống kê ngày về 0 sau khi nén. Quên dòng này thì `Cc30SlotVersionTests` đỏ.

**Bản có hũ thêm một dòng nữa** (V1129, 29/12): `game.slot_virtual_board` (bật) — lịch sử nổ hũ của game có lần nổ của người ảo
(`docs/HOP-DONG-SLOT-CC30.md` §13). Thiếu dòng này thì popup trống tới lần nổ thật đầu tiên, và `BigSlotAdminTests` đỏ.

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

🔴 **Xong kịch bản của bản thì cho máy chơi dài**: phase `slot-soak` (`e2e/genb-slot-soak.mjs`), bản mới thêm một dòng vào `GAMES` của
tệp đó. Kịch bản của bản chơi mỗi phần một lần, khoảng ba mươi lượt; trạng thái một trên tám mươi lượt mới gặp thì nó không bao giờ
thấy. `E2E_SOAK=<gid> E2E_SOAK_SPINS=60 E2E_SOAK_RELOAD=6` mất 5–8 phút một slot (đồng hồ engine chạy nhanh 8 lần): đặt đủ mọi lệnh
của bản, tải lại trang giữa ván, và đỏ khi client đứng yên trong lúc máy chủ còn chờ. Ba lỗi đứng hình của ngày 28/12 đều tìm ra
bằng cách này hoặc bằng cách đọc client theo dấu nó để lại. `E2E_SOAK_RELOAD` không được bỏ: 620 và 627 chơi 60 lượt không tải lại trang thì
xanh, có tải lại thì đỏ ngay ván bỏ dở đầu tiên trong vòng miễn phí.

### 9.1 Trang admin của bản: dùng lại `e2e/cc30slot-admin.mjs`

Kịch bản trang admin của họ nhận `E2E_CC30_GAME` (mặc định 620), nên bản mới chạy lại được nguyên si. Từ 27/12 (chat 40, chat 42)
nó **không còn chỗ nào ghi cứng của riêng Witcher**: thêm bản mình là thêm **một mục vào bảng `VERSIONS`** theo gid, gồm

- `name` — đúng tên ở `cc30Slots.ts`,
- `orders` — danh sách lệnh **đúng thứ tự** `ICc30Slot.Orders` của bản (trình chọn vẽ theo đúng thứ tự ấy),
- `pop` — lệnh kịch bản sẽ đặt rồi huỷ (`{ kind, tier, label }`, thường là nổ hũ bậc đắt nhất),
- `poolsSay` — một câu tả số quỹ, chỉ để in ra trong tên bước.

Gid không có trong bảng thì kịch bản **dừng** chứ không đo nhầm chữ của bản khác. Hai phép so còn lại tự theo sổ: hàng bảng quỹ
dựng từ `game.cc30_slot_pool` (bao nhiêu quỹ, mầm bao nhiêu, góp bao nhiêu là của từng bản — Witcher 1, Ngũ Long 10, Ăn Khế 20) và
KPI "Hũ đang giữ" so với **tổng** mọi quỹ (`Cc30SlotPage.tsx:170`).

**Hình lưới thì không phải sửa gì**: bước 8 so lưới trang vẽ với lưới server gửi theo `Reels × Rows` của **chính lưới đó** và bỏ ô
mã 0 ở cả hai bên, nên bản 6 cuộn hay bản cuộn cao thấp khác nhau chạy nguyên si (§6.1).

Lưới chỉ vẽ khi **đã có người chơi**: chạy chung một ngăn xếp với phase chơi của bản —
`E2E_PHASES=<bản>-flow,cc30slot-admin` — nếu không, bước lưới chỉ nói "chưa ai chơi".

🔴 **Bẫy thứ sáu — số hũ ở KPI *chạy* tới giá trị mới, không nhảy** (`Running` trong `Cc30SlotPage.tsx`, 700 ms): đọc một phát ra
số **giữa đường** mà sổ chưa bao giờ giữ (một vòng đã FAIL với `384.746` trong khi quỹ là `500.000`). Chờ tới khi KPI **bằng** số ở
hàng quỹ rồi mới so — đừng viết cứng con số.

## 10. Docs, số cấp phát, báo lead

- Hai tệp cho mỗi bản: `HOP-DONG-<GAME>.md` (dây, dẫn `file:dòng` của **cả hai** client) và `THIET-KE-SLOT-<GAME>.md` (luật, chọn
  tỉ lệ, RTP). Một dòng trong [`README.md`](README.md); `docs/NHAT-KY.md` và `docs/THUAT-NGU.md` ở **commit docs riêng cuối**.
  Chạy `python -B tools/doc_refs.py` trước khi commit docs.
- Số (V, mốc EF, cổng PG, và gid) do lead cấp cho từng chat — đề xuất dải cho 12 bản còn lại ở
  [`KHAO-SAT-KTEK.md`](KHAO-SAT-KTEK.md) §8.4. **Không** xin AK/RK mới (§1).
- Vá client thì không tự sửa: viết mục "Chờ gói" trong báo cáo, lead chuyển chat của client.
