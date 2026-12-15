# Kế hoạch tái cấu trúc: nền tảng chung, dòng Sunwin, dòng HitclubGo88

Ngày: 2026-12-15 · Trạng thái: LỊCH SỬ — chủ dự án BỎ ngày 16/12. Mỗi dòng giờ là một REPO riêng: repo này chỉ là nguồn Hitclub/Go88;
Sunwin ở repo `Sunwin` (dựng từ tag `sunwin-truoc-cong`). Phần đã làm (bước A, B1–B4: khối cắm `IHostModule`, đối soát cắm được, khối
admin, luồng migration) vẫn là thiết kế của mã trong repo này và được chú thích trong mã dẫn tới; các bước B5, C, D, E không làm.

Mục lục: 1. Vì sao đổi · 2. Đích đến · 3. Bản đồ mã hiện tại → đích · 4. Các bước A–E · 5. Các làn trong lúc chuyển ·
6. Về sau: nền tảng thành gói có phiên bản · 7. Rủi ro và đánh đổi · 8. Chủ dự án duyệt · Phụ lục A: văn bản sửa `CLAUDE.md`

## 1. Vì sao đổi

### 1.1 Số đo

Chuỗi gộp gần nhất (`be7ffac2..bad3e4a5`, 21 commit, phần việc của hai cổng Hitclub/Go88):
- đổi **55 tệp nguồn** ở `backend/src`;
- **36** trong số đó là tệp mà Sunwin cũng chạy, ví dụ `BanCaDesk.cs`, `BanCaSessionStore.cs`, `LedgerReconciler.BanCa.cs`,
  `TableClock.cs`, `SlotMachine.cs`, `VoltaClassicBet.cs`.

Hệ quả: mỗi gói đời B buộc phải soát lại, chạy lại test và deploy lại Sunwin, dù Sunwin không cần gì mới.

### 1.2 Gốc của vấn đề

Phương ngữ dây (`docs/cong/KE-HOACH-HITCLUB-GO88.md` §3.1) tách đúng phần **dây**: phong bì, đăng nhập, tên ô. Phần **game** thì vẫn là
một bản cho cả hai dòng: bàn, ván, kho, đối soát, trang admin. Chỗ nào hai dòng khác nhau thì mã rẽ nhánh ngay trong mã Sunwin.
Đếm ở main `137850cb`:

| Chỗ rẽ nhánh | Số tệp |
|---|---|
| `TableWireKind` (vẽ bàn kiểu Sunwin hay kiểu đời B) | 19 |
| `ITaiXiuWire` | 14 |
| `IC5Dialect` | 10 |
| `IBanCaDialect`, `IVoltaClassicWire` | 7 mỗi loại |

Ngoài ra, mọi host đăng ký mọi game bất kể cổng (`backend/src/Platform.GameHost/Program.cs:45-82`).

### 1.3 Chủ dự án chốt (2026-12-15)

- Sunwin đóng băng.
- Một repo.
- Sổ cái chung, game riêng.
- Game cả hai dòng cùng có thì **chép rồi sửa**.
- Nền tảng thiết kế sao cho về sau đóng được thành gói có phiên bản (mục 6).

## 2. Đích đến

### 2.1 Ba khối

| Khối | Chứa gì |
|---|---|
| `backend/platform/` — dùng chung, đổi ít, chỉ thêm | Sổ cái và đường tiền (`CLAUDE.md` §3): bút toán, outbox, chống trùng, danh sách đóng loại tài khoản và loại tham chiếu · khung đối soát và các phép kiểm chung (sổ cân, outbox, số dư) · tài khoản, đăng nhập, phiên · nạp/rút mô phỏng, giftcode, thư, tin tức, banner · **vỏ admin**: khung trang, đăng nhập và TOTP, người chơi, tiền, nhật ký thao tác, bảo trì, lịch bảo trì, cảnh báo vận hành, máy chủ · vận hành: worker khung, vòng đời dữ liệu P7b, giám sát · **Live**: nguồn live, relay, live-monitor, lớp tiền Live chung (`game.live_bet_*`) · **khung host**: máy chủ socket, phiên, lease, bus, xả `SIGTERM`, khung bàn (`TableClock`, `RegistryWriter`), khung ván nhà cái, khung bot, giao diện `ISocketDialect` · bộ chạy migration · bộ đồ nghề game thuần nhỏ (lá bài, xúc xắc, RNG tiêm vào), chỉ gồm thứ không mang luật của game nào |
| `backend/sunwin/` — dòng Sunwin (cổng Sunwin) | Dây đời A (`SunwinSocketDialect`, REST Sunwin), các host của dòng (GameHost, Api, Worker, Admin, Migrator: chỉ phần dựng), mọi game Sunwin dưới dạng khối cắm, migration của dòng, test, triển khai |
| `backend/hitclubgo88/` — dòng HitclubGo88 (cổng Hitclub, cổng Go88) | Dây Simms JSON đời B, REST đời B, các host của dòng, game khối cắm, migration của dòng, test, triển khai. Hai cổng vẫn chạy riêng (`CLAUDE.md` §9); chỗ Hitclub khác Go88 là công tắc của cổng trong dòng |

Mục 3 có bảng ánh xạ từng project hiện tại về khối nào.

### 2.2 Luật phụ thuộc

Ba luật, bài kiến trúc chặn cả ba (bước A1):
- `platform` **không biết** dòng nào: không tham chiếu project, namespace, tệp SQL hay chuỗi tên của dòng.
- `sunwin` và `hitclubgo88` **không tham chiếu nhau**.
- Dòng dùng `platform` qua bề mặt công khai. Bề mặt đó được chụp lại (mục 2.7).

### 2.3 Game là khối cắm

Một game của một dòng là một khối (thư mục và project của nó), đăng ký vào host của dòng qua **một** mục: khối của host đó (`IGameHostModule`,
`IApiModule`, `IWorkerModule`, `IAdminModule`, cùng một hợp đồng `IHostModule`; dựng ở bước B1).
Khối gồm:

1. Luật thuần: không I/O, không đồng hồ, RNG tiêm vào (`CLAUDE.md` §8).
2. Dây: khung, lệnh, tuyến. Định tuyến vẫn theo (zone, phòng → game, cmd) (`CLAUDE.md` §8).
3. Bàn hoặc ván, người kể, bot. Não bot chỉ thấy góc nhìn người chơi (luật 17).
4. Kho: bảng riêng của game, migration ở luồng của dòng (mục 2.5).
5. Tiền: loại tham chiếu và tài khoản ký quỹ khai trong danh sách đóng của platform, cùng **bộ phép kiểm đối soát** của game
   (`IReconciliationCheckSet`, có lời nhắc thì thêm `IReconciliationNoticeSet`; bước B2). Bộ khai những loại tham chiếu và loại tài khoản
   nó nhận (`Claims`).
6. Admin: endpoint, trang web, mục menu. Có auto thua thì thêm gid vào trang Auto thua.
7. Công tắc game, gid ↔ mã chuẩn.
8. Test: luật, PostgreSQL thật, đầu–cuối dây.

Thêm hay bỏ một game = thêm hay bỏ một dòng đăng ký ở host của dòng. Khối game không tham chiếu khối game khác.

### 2.4 Chép rồi sửa

- **Chép**: dòng này cần một game mà dòng kia đã có ⇒ chép nguyên khối sang (đổi namespace và tên theo dòng), rồi sửa tự do. Giữa hai
  dòng **không có phần chung của game**.
- **Đưa lên platform**: chỉ khi ít nhất hai dòng dùng y hệt, phần đó đã ổn, và có ghi lý do cùng cỡ phần tách ra. Đây là cùng tinh
  thần "chỉ tách phần chung buộc làm một lần" đã áp dụng cho game mới.
- **Họ game và bản game** (`CLAUDE.md` §2) giữ nguyên **trong một dòng**. Ví dụ: Bầu Cua `LocThu` / `Classic` / `Live` trong dòng Sunwin.
- **Sửa lỗi**: lỗi sửa ở một bản mà bản kia cũng mắc ⇒ ghi vào danh sách "chờ cập nhật Sunwin" (mục mới ở
  `docs/cong/sunwin/README.md`). Không sửa Sunwin khi chủ chưa bảo. Riêng lỗi làm sai tiền thì báo chủ ngay.
- **Giá phải trả**: mã trùng nhau. Đổi lại hai dòng độc lập: sửa Hitclub/Go88 không bao giờ phải soát, test hay deploy lại Sunwin.

### 2.5 Database và migration

Mỗi cổng vẫn một database (`CLAUDE.md` §9). Dòng HitclubGo88 có hai database, cùng chạy migration của dòng.

**Ba luồng migration**, mỗi luồng một bảng lịch sử riêng (EF Core: một `DbContext` và một bộ migration mỗi luồng, `MigrationsHistoryTable`
riêng). Migrator của dòng chạy luồng nền trước, luồng dòng sau.

| Luồng | Gồm | Chạy trên |
|---|---|---|
| Nền | lịch sử hôm nay (V001–V609) + mọi migration của platform về sau; cả hàng mới của danh sách đóng (loại tài khoản, loại tham chiếu) | mọi database |
| Sunwin | bảng và đổi lược đồ của game Sunwin | database Sunwin |
| HitclubGo88 | bảng và đổi lược đồ của game HitclubGo88 | database Hitclub, database Go88 |

- **Danh sách đóng**: hàng mới luôn chèn ở luồng nền. Nhờ vậy enum `AccountKind` (`backend/src/Platform.Core/Ledger/LedgerPrimitives.cs:13`) khớp
  bảng trên **mọi** database, và bài so enum với database vẫn đúng.
- **Luồng dòng không sửa bảng của platform**: bài kiểm SQL chặn (bước B4).

**Cơ chế đã dựng ở B4** (2026-12-15):

- **Bảng lịch sử**: luồng nền giữ `public."__EFMigrationsHistory"` y như cũ. Luồng dòng là
  `LineMigrations.For<TContext>("<tên>")` (`backend/src/Platform.Infrastructure/Persistence/LineMigrations.cs`), bảng lịch sử
  `public."__EFMigrationsHistory_<tên>"`; tên là chữ thường rồi chữ thường hoặc số, tối đa 41 ký tự (tên thật của hai dòng: bước D chọn).
  `PlatformDbContext` không làm luồng dòng được.
- **Bộ chạy**: `PlatformMigrator.RunAsync(args, lines)` (`backend/src/Platform.Infrastructure/Persistence/PlatformMigrator.cs`). Thứ tự: kiểm dấu
  cổng → luồng nền → đọc lại dấu cổng → từng luồng dòng. Mỗi luồng đi qua `LiveMigration` (khoá chờ 500 ms, nhường, 60 lần thử **riêng mỗi
  luồng**). `Platform.Migrator` hôm nay truyền danh sách rỗng: hành vi và câu lệnh gửi PostgreSQL y hệt trước B4 (so câu lệnh phía máy chủ:
  0 khác). Host migrator của dòng truyền luồng của dòng: bước D.
- 🔴 **Luật cho bước C — cái gì đi luồng nào:**
  - **Luồng nền**: mọi thay đổi ngoài schema `game`; **compaction của game** (CHECK và hàm trong `ledger`); **hàng mới của danh sách đóng**
    (`ledger.account_kind`, `ledger.transaction_kind`, `identity.player_kind`); hàng của bảng lịch sử nền.
  - **Luồng dòng được**: thêm bảng, hàm, kiểu mới trong `game` (khoá ngoại tới `identity.player`, `GRANT` cho vai trò runtime đều được); thêm
    hàng vào bảng `game` (kể cả bảng nền như `game.game_switch`, `game.lease`); bảng lịch sử của **chính** luồng đó; vai trò mới.
  - **Luồng dòng không được**: thay đổi bất cứ gì ở schema khác `game`, `public` cũng vậy (trừ đúng bảng lịch sử của luồng); sửa hay xoá
    hàng đã có trong `game`; thêm cột, ràng buộc, chỉ mục, trigger, policy vào bảng nền trong `game`; cấp thành viên của vai trò đã có (cả
    hai chiều); schema mới, extension, cấu hình database hay vai trò, default privileges, event trigger. Riêng bảng, hàm hay kiểu của **họ game
    của dòng** đã có trong `game` (`game.baucua_*`…): dòng **khai nhận** chúng bằng tên, lead gốc soát danh sách khai nhận ở bước C, rồi luồng
    dòng mới được sửa chúng.
- **Chốt kiểm**: `PlatformFootprint` (`backend/tests/Platform.Ledger.Tests/Infrastructure/PlatformFootprint.cs`) đọc từ chính PostgreSQL mọi
  đối tượng, mọi hàng, cấu hình database và vai trò, trước và sau luồng dòng, rồi so theo luật trên. Nó thấy cả câu chạy trong `DO`/`EXECUTE`.
  Bài: `PlatformFootprintTests` (28 cách lậu, mỗi cách bị báo; 6 việc hợp lệ, không bị báo), `MigrationStreamTests` (luồng thử
  `ProbeLineDbContext`, chỉ có trong test). Luồng dòng thật (bước D) phải có bài chạy `PlatformFootprint` trên luồng của nó, với danh sách khai nhận.
- **Còn cho bước D**: host migrator của dòng; design-time factory cho context của dòng; `EmbeddedSql` đọc tệp SQL của assembly dòng; các
  script chỉ biết `__EFMigrationsHistory` (`deploy/scripts/backup.sh`, `stage-gate.sh`, `migrator-drill.sh`, `restore-drill.sh`, `tools/vps.sh`).
  Dòng log của luồng dòng ("Pending migrations of the line stream …") cũng khớp mẫu `Pending migrations` mà `deploy/scripts/rollout.sh` và
  các bài `tools/test_rollout.py`, `tools/test_migrator_drill.py` đọc: khi luồng dòng thật chạy, soát lại các chỗ đọc đó.
- **Bảng game đã có** (`game.baucua_*`…) giữ nguyên tên. Mỗi database có bản của nó; luồng của dòng nào thì sửa bản của dòng đó. Không cần
  đổi tên bảng.
- **Mốc nền** = mọi migration có trên main lúc bắt đầu bước B4.
  - Migration đã vào main mà database Sunwin chưa chạy được ghi ở `docs/cong/sunwin/README.md` mục 4.2, mỗi cái một dòng lý do. Lần cập
    nhật Sunwin kế sẽ chạy chúng, và soát theo bảng đó.
  - 🔴 **Tới bước B4**, mọi migration luồng nền phải **an toàn trên database Sunwin**: chỉ thêm (công tắc đóng, CHECK nới
    `NOT VALID` rồi `VALIDATE`, bảng mới), không đổi số dư, không đổi hàng Sunwin đang có. Phiên viết migration ghi từng cái vào mục 4.2 nói
    trên, cùng commit (góp ý của lead cổng, 15/12).
  - Hàng công tắc, lease và cấu hình của các gid đời B đã nằm trong lịch sử nền sẽ **ở lại** trên database Sunwin: đóng, vô hại. Không ai
    "dọn" chúng bằng một migration Sunwin.
- **Cấp số**: luồng nền tiếp tục `V6xx`. Luồng dòng mang tiền tố và dải mốc EF riêng (`S001…`, `H001…`), nên làn của hai dòng hết tranh số.

### 2.6 Build, test, triển khai theo dòng

**Ba solution:**

| Solution | Gồm | Dùng khi |
|---|---|---|
| `Sunwin.slnx` | platform + sunwin | làm việc dòng Sunwin |
| `HitclubGo88.slnx` | platform + hitclubgo88 | làm việc dòng HitclubGo88 |
| `Platform.slnx` | tất cả | đổi platform |

**CI theo đường dẫn:**
- Đổi chỉ trong `hitclubgo88/**` ⇒ build và test HitclubGo88 + bài kiến trúc. Không build, không test Sunwin.
- Đổi `platform/**` ⇒ build cả hai dòng, test platform, test nhanh của mỗi dòng.

**Image và triển khai:**
- Image tách theo dòng.
- Sunwin chỉ deploy từ **mốc chủ chọn** (tag `sunwin-release-N`). Main đi tiếp, Sunwin không tự theo. Hôm nay `tools/vps.sh deploy`
  luôn deploy main (`tools/vps.sh:84`), nên phải sửa ở bước D.
- Hai cổng deploy từ main như nay (`tools/vps.sh portal <cổng> deploy`).

**Cửa ngõ 80/443:**
- Hôm nay Caddy của stack Sunwin giữ 80/443 (`deploy/compose.yml:559-561`) và chứng chỉ TLS của tên miền hai cổng
  (`deploy/caddy/Caddyfile:375-388`). Muốn đổi định tuyến cổng là phải chạm stack Sunwin.
- Bước D tách ra một Caddy **cửa ngõ** riêng (dự án compose `edge`), chuyển tiếp tới Caddy Sunwin và tới cửa của từng cổng.
- Lúc chuyển 80/443 sang cửa ngõ mới sẽ gián đoạn vài giây.

### 2.7 Sunwin đứng yên, cập nhật khi chủ muốn

**Giữ yên:**
- Mã Sunwin chỉ đổi khi chủ bảo.
- Lúc gộp, lead chạy `python -B tools/sunwin_frozen.py <từ>..<tới>`. Lệnh liệt kê các tệp của Sunwin mà khoảng commit chạm tới. Có tệp nào
  ⇒ exit 1, dừng, hỏi chủ. Khoảng rỗng hoặc danh sách gác cũ ⇒ exit 2, không bao giờ báo "sạch".
- Tệp "của Sunwin": mọi thứ dưới `backend/sunwin/`. Cho tới khi bước C dời mã về đó, lệnh gác tạm theo danh sách của lead cổng (15/12):
  - 13 họ chỉ Sunwin dùng (mục 3.2), ở bất kỳ đâu (thư mục, `Games.<Họ>`, test, tệp mang tên họ, `Admin<Họ>…`, `LedgerReconciler.<Họ>.…`);
  - `Realtime/Dialects/Sunwin*`;
  - `deploy/compose.yml`, `deploy/caddy/`.

  Họ cả hai dòng dùng thì lead xét tay như trước 15/12.

**Cập nhật Sunwin** (khi chủ nói "cập nhật Sunwin"):
1. Chọn một commit của main.
2. Build `Sunwin.slnx`, chạy test dòng Sunwin và test platform.
3. Đặt tag `sunwin-release-N`.
4. Deploy Sunwin từ tag.
5. Kiểm `/health/version` đúng commit và đối soát sạch.

Tính năng mới của platform (trang admin chung, bảo trì, Live) đến với Sunwin đúng lúc này.

**Platform đổi theo kiểu thêm:**
- Bề mặt công khai của platform được chụp lại, mở rộng cơ chế `FrozenSeams` đang có
  (`backend/tests/Platform.Architecture.Tests/FrozenSeamsTests.cs:14`).
- Xoá hay đổi chữ ký ⇒ đỏ. Muốn đổi thật thì cập nhật bản chụp trong cùng commit, kèm bằng chứng `Sunwin.slnx` build xanh và test xanh.

**Sửa gấp Sunwin trước lần cập nhật đầu tiên** (trước bước D): nhánh từ tag `sunwin-prod-2026-12-15`, chủ duyệt từng lần, lead gốc làm
theo `VAN-HANH.md`.

### 2.8 Bán hay tặng mã Sunwin

- Mã Sunwin = `backend/platform/` + `backend/sunwin/` + tài liệu của nó.
- Bài **xuất Sunwin** (CI, từ bước E): chép riêng hai thư mục ra chỗ trống, build và test ⇒ xanh. Bài này chứng minh Sunwin không ngầm dính
  vào HitclubGo88.
- Khi cần trao mã: `git filter-repo` giữ đúng các đường dẫn đó ⇒ một repo riêng, có lịch sử, không có HitclubGo88.

## 3. Bản đồ mã hiện tại → đích

### 3.1 Theo project

| Hiện tại (`backend/src`) | Đích |
|---|---|
| `Platform.Core` | platform |
| `Platform.Infrastructure`: `Ledger`, `Outbox`, `Identity`, `Persistence` (khung), `Hosting`, `Maintenance`, `Operations`, `Retention`, `Cluster`, `Diagnostics`, `Giftcodes`, `MoneyAdjustments`, `Tables`, `Bots` (khung), `Games/Live`, `Games/Crowd`, `Games/HouseFund`, `Games/Jackpot`, `Games/GameSwitches.cs` | platform |
| `Platform.Infrastructure`: `Games/<Game>`, `Reconciliation/LedgerReconciler.<Game>.cs`, `Backoffice/<Game>Admin*`, phần game của `Reporting` | khối game của dòng |
| `Platform.Infrastructure/Reconciliation` (khung, các phép kiểm chung) | platform |
| `Platform.GameHost/Realtime` (khung) | platform; `Realtime/Dialects/Sunwin*` → sunwin, `SimmsJson*` → hitclubgo88 |
| `Platform.GameHost/Tables`, `CardBots`, `Games/House`, `Games/Bots` (khung) | platform |
| `Platform.GameHost/Games/<Game>`, `Games/Cc30`, `Games/Dual` | khối game của dòng |
| `Platform.Protocol` (phong bì, `WireCodec`) | platform; `Protocol/<Game>` → khối game |
| `Platform.Api` (`Identity`, `Paygate`, khung `Lobby`) | platform; `ClientConfig`, `Dialects` → dòng |
| `Platform.Admin` (vỏ, trang chung: người chơi, tiền, nhật ký thao tác, bảo trì, máy chủ…) | platform; trang và endpoint của game (`BanCa*.tsx`, `Slot*.tsx`, `TaiXiuMd5.tsx`, `Admin<Game>Endpoints.cs`…) → khối game |
| `Platform.Worker` (khung, lệnh chung) | platform; lệnh của game → khối game |
| `Platform.Migrator` | platform (bộ chạy); mỗi dòng một host migrator |
| `Platform.LoadGen`, `tools/live-*`, `deploy/live-monitor` | platform |
| `Games.<Họ>` (28 họ) | khối game của dòng (mục 3.2) |
| `tests/Platform.*` | platform; phần test game trong `Platform.GameHost.Tests`, `Platform.Ledger.Tests` (đối soát game), `Platform.Admin.Tests` → dòng |
| `tests/Games.*` | theo khối game |
| `deploy/compose.yml`, `deploy/caddy` | `sunwin/deploy` + cửa ngõ `edge` riêng |
| `deploy/compose.portal.yml`, `deploy/portal` | `hitclubgo88/deploy` |
| Tài liệu `docs/**` | để nguyên chỗ, vì mã dẫn theo tên tệp (`QUY-UOC-TAI-LIEU.md` A.2); đường dẫn mã trong tài liệu sống được sửa theo bảng ánh xạ |

### 3.2 Theo họ game (đo ở main `137850cb`)

- **Chỉ Sunwin dùng** — chưa có dây đời B. Trong các họ game, tệp mang tên đời B chỉ có ở `TaiXiu`, `Live`, `Volta`, `Slots`, `BanCa`,
  `TienLen`; các họ còn lại chạy đời B qua bảng dây chung (`backend/src/Platform.GameHost/Realtime/Dialects/SocketDialects.cs:115-122`). Các họ dưới đây **dời nguyên** sang `sunwin/`: Aviator, Baccarat, Blackjack, Chan, CoUp, Keno, LoDe, Qilin, RongHo, Roulette,
  Sicbo, SunRong, Xeng.
- **Cả hai dòng dùng** — đã chạy hoặc đang làm cho đời B. Các họ này **chép**:
  - TaiXiu: cổ điển đời B, MD5 2100, Live Lớn Nhỏ;
  - TienLen: 2001, 3001;
  - SamLoc: 2002;
  - Poker: 6;
  - Slots: Mini Poker, Kim Cương, Thần Tài 2204;
  - BanCa: 2400;
  - TrenDuoi;
  - Volta: 313;
  - XocDia: Live 7 cửa, đang làm XB;
  - BauCua;
  - Lieng, XiTo, Phom, MauBinh (so luật nhóm A);
  - XiDach.

## 4. Các bước A–E

Mỗi bước có tiêu chí kiểm bằng hiện vật và một phép đột biến (`CLAUDE.md` §4, §6). Trong suốt các bước, **không deploy Sunwin**.

### A. Khung và luật — không dời tệp

1. Tạo `backend/platform/`, `backend/sunwin/`, `backend/hitclubgo88/` (mỗi thư mục một README ngắn). Thêm bài kiến trúc
   `LineBoundaryTests` cho các luật ở mục 2.2:
   - R0: mọi tệp C# và project dưới `backend/` thuộc một khối; ba thư mục khối có README;
   - R1: tệp project không trỏ sang khối khác (tham chiếu project, tệp liên kết, tệp nhúng), trừ dòng trỏ về platform;
   - R2: tệp chỉ khai namespace của khối mình và không `using` namespace của dòng khác;
   - R3: không tệp nào ghi thư mục của khối khác (trừ chính các bài kiến trúc).

   Tới bước B5, `backend/src`, `backend/tests`, `backend/tools` được tính là platform. Ba solution để tới B5 mới tạo: trước đó hai dòng
   chưa có project nào, ba solution sẽ giống hệt nhau và làn nào thêm project cũng phải sửa cả ba.
   → verify: bài xanh trên cây hiện tại; bài đòi thấy `Platform.Core.csproj`, `LedgerPrimitives.cs`, ≥ 50 project, ≥ 1000 tệp C#.
   Đột biến (mỗi phép ⇒ đỏ):
   - project ở `sunwin/` tham chiếu `hitclubgo88/`;
   - tệp ở `sunwin/` `using HitclubGo88…`;
   - tệp platform khai `namespace Sunwin…`;
   - tệp platform ghi `"backend/hitclubgo88/…"`;
   - mất README của một khối;
   - tệp C# nằm ngoài mọi khối.
2. Sửa `CLAUDE.md` §2 và §9 theo phụ lục A (chủ duyệt văn bản).
   → verify: `python -B tools/doc_refs.py` sạch.
3. Lệnh gác "Sunwin đứng yên" cho bước gộp: `tools/sunwin_frozen.py` (mục 2.7).
   → verify:
   - commit chạm Sicbo, chạm `deploy/compose.yml`, chạm `Chan.tsx` ⇒ exit 1 và in tệp;
   - commit chỉ tài liệu, và chuỗi 21 commit `be7ffac2..bad3e4a5` ⇒ exit 0;
   - khoảng rỗng hoặc sai ⇒ exit 2.
   Đột biến: thêm vào danh sách một họ không có ⇒ exit 2 ("danh sách cũ"). `Channel.cs` không bị nhận nhầm là Chan.

### B. Đường nối trong mã hiện có, rồi dời platform

Bốn đường nối B1–B4 làm **tại chỗ**, chưa dời tệp, để mỗi thay đổi kiểm được riêng. B5 mới dời.

1. **B1 — khối của host** (`IHostModule`: `IGameHostModule`, `IApiModule`, `IWorkerModule`, `IAdminModule`): mỗi game đăng ký qua
   một mục. `Program.cs` của GameHost, Api, Worker, Admin gọi danh sách mục thay cho từng lệnh `Add…`/`Map…`.
   → verify: in bảng tuyến (zone/cmd, REST, endpoint admin, dịch vụ nền) từ host dựng sẵn trước và sau ⇒ khác 0 dòng.
   Đột biến: bỏ một mục ⇒ bài so bảng tuyến đỏ.
2. **B2 — đối soát cắm được.** Đây là **đường tiền** (chỉ đọc).
   - Hôm nay đối soát là một lớp `LedgerReconciler` chia 37 tệp `partial`. Phần `partial` không trải qua nhiều assembly được, nên phép
     kiểm của từng game phải thành lớp `IReconciliationCheckSet` (lời nhắc: `IReconciliationNoticeSet`) do khối game nộp vào. Khung giữ
     nguyên thứ tự và giao dịch đọc.
   - Tới bước C các bộ đăng ký ở một danh sách trung tâm (`ReconciliationCatalog`); `ReconciliationCheck` thành danh tính (tên + cờ vận
     hành) thay cho enum.
   - Soát đối kháng 1–2 vòng.
   → verify:
   - danh sách tên phép kiểm và mọi câu SQL trước/sau giống hệt (`ReconciliationTimingTests` đang liệt kê mọi câu);
   - chạy đối soát trên database test có dữ liệu của mọi game ⇒ báo cáo giống từng dòng;
   - **phép kiểm chạy thật** (góp ý của lead cổng): loại tham chiếu hay loại tài khoản ký quỹ nào có dòng trong database này mà không phép
     kiểm nào của host này nhận ⇒ "NOT clean". Phép này bắt trường hợp host một dòng thiếu khối trong khi database của nó còn dữ liệu của
     khối đó (vd. database cổng còn dữ liệu của một họ đã dời về Sunwin). Hai phép kiểm sổ: `ReferenceKindHasItsChecks` (quét lướt chỉ mục
     `ix_transaction_reference`, một lần dò mỗi loại) và `AccountKindHasItsChecks` (loại có tài khoản giữ tiền hoặc từng có bút toán —
     tài khoản migration mở sẵn mà chưa tiền nào tới thì không tính; đọc `uq_account_owner`, chỉ các loại không ai nhận); tập được nhận =
     `Claims` của các bộ host chạy + phần của chính sổ cái (`LedgerReconciler.OwnClaims`). Nợ cho bước C: bộ không nhận loại nào (nén, công
     tắc, lịch Tài Xỉu…) thiếu thì hai phép kiểm này không thấy; một loại hai khối cùng nhận (`JackpotReal`: Bắn Cá và Trên Dưới) cũng
     vậy khi thiếu một trong hai — cần danh sách bộ bắt buộc của platform.
   Đột biến: một khối không nộp phép kiểm ⇒ bài trên cây đỏ; bỏ đăng ký một khối trên host chạy với database có dữ liệu ⇒ đối soát
   "NOT clean" (không được "sạch giả").
3. **B3 — admin cắm được**: vỏ nhận endpoint, mục menu và trang web của game từ danh sách khối.
   → verify: build web; danh sách route trước/sau giống nhau; mở admin cổng thử ở máy local thấy đủ mục.
   Đột biến: bỏ một trang khỏi danh sách ⇒ bài so route đỏ.
4. **B4 — ba luồng migration** (mục 2.5).
   → verify:
   - database tạo mới cho từng dòng có đúng số migration ở mỗi bảng lịch sử (`COUNT(*)`);
   - bản sao **đầy dòng mọi trạng thái** (không dùng template rỗng, `CLAUDE.md` §4) nâng lên mà không migration nào chạy lại;
   - `LiveMigrationTests` xanh trên cả ba luồng;
   - `GameSwitchTests` và `LiveMigrationTests` đang đếm toàn cục (75 công tắc) ⇒ chuyển sang đếm theo luồng và theo dòng.
   Đột biến: một migration của dòng sửa bảng `ledger` ⇒ bài SQL đỏ; đảo thứ tự nền/dòng ⇒ đỏ.
5. **B5 — dời platform**: `git mv` các project và thư mục chung vào `backend/platform/`. **Chỉ dời, không sửa.** Tạo ba solution (mục 2.6).
   → verify:
   - `git diff -M --name-status` chỉ có dòng `R` (dời), trừ `csproj`, `slnx`, `Dockerfile` và kịch bản;
   - `tools/service_tags.py` tính tag image theo đường dẫn đầu vào: `service_tags.py --inputs <dịch vụ>` của từng dịch vụ phải phủ
     `backend/platform/**`. Quên sửa thì mã đổi mà image không dựng lại (góp ý của lead cổng). Đột biến: bỏ đường đó ⇒ đỏ;
   - build và chạy trọn bộ test một lần;
   - image dựng được, deploy thử lên **một** cổng;
   - `doc_refs.py` sạch (đường dẫn trong tài liệu sống sửa theo bảng ánh xạ cũ → mới).

### C. Chia từng họ game về dòng

- **Họ chỉ Sunwin dùng**: dời nguyên sang `sunwin/`, mỗi họ một commit, chỉ dời.
- **Họ hai dòng dùng**:
  - dời bản hiện tại sang `sunwin/`, chép sang `hitclubgo88/` (đổi namespace);
  - host mỗi dòng chỉ đăng ký bản của mình;
  - bản Sunwin lúc này còn mã đời B, bỏ ở bước E.
- **Thứ tự**: họ ít đụng tiền và không có làn đang sửa thì làm trước. Họ đang có làn làm thì giao chính làn đó, sau khi gói dở đã gộp.
- **Để lại từ bước B1** (gói `2bf38f37`): `LiveGameCatalog` (13 game Live) còn gọi ở cuối `AddLiveMoney`; phần game trong REST của dòng
  (`/gw/sa/` slot, Trên Dưới; bảng xếp hạng, lịch sử đời B) chưa tách theo game; `ZoneCommands.ForHost` / `ForGenerationB` nằm ở khung
  Realtime mà tham chiếu lệnh game (Tài Xỉu, slot, Trên Dưới, Live đời B, MD5, Volta) — dời vào dòng, hoặc thành đường nối "khối nộp
  tuyến zone"; 7 khối họ bàn bài nằm chung `Games/CardTableModules.cs` (bài `*PlugInTests` cấm thư mục họ nhắc `Platform.Infrastructure`).

→ verify mỗi họ:
- build hai solution;
- test của họ chạy xanh ở cả hai dòng;
- đối soát chạy đủ phép kiểm của cả hai bản;
- bài ranh giới xanh;
- game-probe chơi được game trên cổng thử.

Sunwin chỉ cần build xanh; không deploy.

### D. Host, image, triển khai theo dòng

1. Mỗi dòng có host riêng (GameHost, Api, Worker, Admin, Migrator) và image riêng. Compose cổng dùng image HitclubGo88; compose Sunwin dùng
   image Sunwin.
2. Mỗi dòng một phương ngữ. Bỏ việc chọn phương ngữ theo cấu hình. `PortalNeutralityTests` thành bài ranh giới dòng.
   - Giới hạn tần suất của Api (`ApiFrameModule`, `UseRateLimiter`) hôm nay chỉ có `IdEndpointGuardTests` giữ, trên dây Sunwin; dây đời B
     được phủ nhờ khối này đứng ở phần chung của danh sách. Khi host Api tách theo dòng, host đời B cần bài giữ riêng.
3. `tools/vps.sh`: Sunwin deploy từ tag chủ chọn; hai cổng deploy từ main.
4. Caddy cửa ngõ riêng (mục 2.6). Trước khi đổi: đo lại ai đang giữ 80/443 trên VPS chung.
   - Chứng chỉ của `hitclub.`, `adminhitclub.`, `go88.`, `admingo88.` hiện nằm trong `caddy_data` của stack Sunwin: chép sang cửa ngõ,
     hoặc chấp nhận cấp lại.
   - Chạy thử bằng ACME staging để khỏi chạm hạn mức của Let's Encrypt.
   - Công cụ kiểm sau deploy của lead cổng đọc `deploy/portal/Caddyfile` và `compose.portal.yml`: phiên bước D sửa theo.

→ verify:
- hai cổng chạy image mới, `/health/version` đúng commit, đối soát sạch, game-probe đạt;
- Caddy Sunwin không còn khối tên miền cổng nào, mà tên miền cổng vẫn trả TLS đúng;
- danh sách tên miền được phục vụ trước và sau trùng khít, kể cả các khối không phải cổng (relay, trang phát Live);
- stack casino không bị chạm.

Sunwin chỉ chạy layout mới khi chủ bảo "cập nhật Sunwin". Lần đầu đó mang theo cả việc dời mã, nên chạy trọn bộ test và đối soát.

### E. Dọn

- **Bản Sunwin**: bỏ mã đời B — `SimmsJson*`, nhánh `TableWireKind.GenerationB`, phòng thần Bắn Cá, các phần tương tự.
- **Bản HitclubGo88**: bỏ mã Sunwin.
- Bật bài **xuất Sunwin** (mục 2.8).

→ verify:
- bài kiến trúc giữ một danh sách tên của mỗi dòng: đếm tên đời B trong `sunwin/` = 0 và ngược lại, và chứng minh đã thấy dữ liệu bằng
  cách đòi có mặt một tệp biết trước;
- bài xuất Sunwin xanh.

Đột biến: thêm một tệp `SimmsJson…` vào `sunwin/` ⇒ đỏ.

### Ước lượng thô

Đo lại sau bước A.

| Bước | Ước lượng | Ghi chú |
|---|---|---|
| A | ~1 ngày | |
| B | 1–1,5 tuần | B2 (đối soát) và B4 (migration) khó nhất |
| C | 2–3 tuần | chạy song song theo làn |
| D | ~1 tuần | |
| E | rải rác | làm dần theo từng game |

## 5. Các làn trong lúc chuyển

**Mọi làn xây game dừng từ bước B tới hết bước D** (chủ dự án chốt 2026-12-15). Lý do:
- các làn đang xây vẫn trộn mã đời B vào mã chung, đúng thứ bước C phải gỡ;
- dời tệp hàng loạt (B5, C) khi không ai đang sửa thì không có xung đột rebase;
- sau bước D, game mới xây thẳng vào khối của dòng mình.

**Cách dừng** (lead cổng thu xếp):
- gói đã xong và đã soát thì gộp một lượt cuối, deploy hai cổng một lần (main chốt `8372e1f0`);
- gói dở thì làn commit WIP lên nhánh của mình và ghi memory làn (nhánh, commit, bước kế); không gộp cho kịp;
- phiên laptop: gói đưa về PC bằng git bundle, nhập thành nhánh tham khảo, không gộp.

**Các chat cũ đóng hết** (chủ dự án chốt 2026-12-15): mọi phiên làn, phiên lead cổng (sau khi viết bàn giao) và phiên laptop. Việc đã vào
main thì giữ; việc dở nằm trên nhánh, chỉ làm tham khảo. Từ đây, việc gì cũng do **chat mới** làm, trên cấu trúc mới.

Các bài test đời B chập chờn vì đồng hồ ảo: giao một phiên mới (chỉ mã test), vì tái cấu trúc phải chạy bộ test nhiều lần. Plan và WIP của
làn cũ nằm trong memory làn Bàn game bài.

**Bước B**: bốn phiên song song, mỗi phiên một vùng tệp riêng (phiếu giao việc của lead gốc):

| Phiên | Việc | Vùng tệp |
|---|---|---|
| B1 | khối cắm cho GameHost, Api, Worker | ba host đó + chỗ đăng ký từng game |
| B2 | đối soát cắm được | `Reconciliation/**` |
| B3 | admin cắm được | `Platform.Admin/**` |
| B4 | ba luồng migration | `Persistence/**`, `Platform.Migrator` |

- B1 và B3 dùng chung một kiểu khối cắm: B1 phác trước, B3 theo.
- Lead gốc soát và gộp từng phiên.
- B5 (dời platform) làm sau khi B1–B4 đã gộp, một commit.

**Bước C**: chia từng họ game về dòng, nhiều phiên mới song song, mỗi phiên một nhóm họ; lead gốc giao việc và gộp. **Bước D**: một phiên
mới, đọc bàn giao của lead cổng cũ. Sau D, chat mới xây tiếp trên cấu trúc mới.

**Cấp số migration:**
- luồng nền: lead gốc cấp (bước B4 dùng V700–V709 nếu cần);
- luồng HitclubGo88: lead gốc cấp dải `H…` (hoặc người lead gốc giao);
- luồng Sunwin: chỉ khi chủ bảo.

## 6. Về sau: nền tảng thành gói có phiên bản

**Là gì**: platform thành các gói NuGet (`Platform.Core`, `Platform.Ledger`…) có số phiên bản ngữ nghĩa, đẩy lên một nguồn gói riêng (thư
mục trên VPS hoặc GitHub Packages). Hai repo `sunwin` và `hitclubgo88` ghim phiên bản trong `Directory.Packages.props`. Nâng phiên bản =
đổi một con số + chạy test của repo đó.

**Khi nào nên chuyển:**
- cần trao mã Sunwin kèm lịch sử riêng; hoặc
- platform đổi mà Sunwin không muốn nhận, kể cả chỉ phải build và test.

**Giá:**
- nuôi một nguồn gói;
- phát hành platform thành một bước riêng;
- sửa lỗi platform thì phải phát hành rồi nâng ở từng repo;
- dò lỗi xuyên repo khó hơn.

**Kế hoạch này giữ đường đó mở**: platform không tham chiếu dòng (A1), bề mặt công khai được chụp lại (mục 2.7), Sunwin build riêng được
(bài xuất ở E).

## 7. Rủi ro và đánh đổi

| Rủi ro | Chặn bằng |
|---|---|
| Đối soát cắm được (B2) làm rơi một phép kiểm ⇒ đối soát "sạch giả" | chụp danh sách tên phép kiểm và câu SQL; đột biến |
| Ba luồng migration (B4) sai thứ tự hay sai bảng lịch sử ⇒ chạy lại hoặc bỏ sót | thử trên bản sao đầy dòng; đếm từng bảng lịch sử |
| Dời tệp làm vỡ chỗ dẫn `file:dòng` trong tài liệu sống | `doc_refs.py` + bảng ánh xạ |
| Mã trùng: một dòng sửa lỗi, dòng kia vẫn mắc | danh sách "chờ cập nhật Sunwin" (mục 2.4) |
| Platform phình vì đưa mọi thứ lên "cho chung" | luật đưa lên ở mục 2.4, có lý do ghi rõ |
| Làn phải dừng lúc dời | dời ngắn, báo trước, mỗi lần một commit |
| Lần cập nhật Sunwin đầu tiên sau tái cấu trúc là thay đổi lớn | chủ chọn lúc; chạy trọn bộ test và đối soát |

Kế hoạch này thay mục 3.1–3.3 của `cong/KE-HOACH-HITCLUB-GO88.md` (một host cho mọi phương ngữ, chốt 13/12); mục đó trỏ về đây.

## 8. Chủ dự án duyệt

Chủ dự án duyệt cả sáu điểm theo đề xuất ngày 2026-12-15.

| # | Quyết định | Chốt |
|---|---|---|
| 1 | Đích ở mục 2 và thứ tự A → E | Duyệt |
| 2 | Chỗ đặt ba khối | `backend/platform`, `backend/sunwin`, `backend/hitclubgo88`. Giữ `backend/` làm gốc vì `global.json`, `Directory.Packages.props`, `Dockerfile` và CI đều đứng đó. Phương án khác: đặt ngay gốc repo (`C:\SourceCode\platform`…) — nhiều đường phải sửa hơn, không được thêm gì |
| 3 | Luật thuần (`Games.*`) | Cũng chép theo dòng, để game riêng trọn vẹn. Phương án khác: giữ luật thuần chung — ít trùng hơn, nhưng sửa luật cho Go88 lại chạm Sunwin |
| 4 | Nguồn deploy Sunwin | Chỉ từ tag chủ chọn |
| 5 | Caddy cửa ngõ riêng | Làm ở bước D, chấp nhận gián đoạn vài giây ở 80/443 |
| 6 | Văn bản sửa `CLAUDE.md` §2, §9 | Phụ lục A |

## Phụ lục A: văn bản sửa `CLAUDE.md`

Đã sửa vào `CLAUDE.md` ngày 2026-12-15, sau khi chủ dự án duyệt. `CLAUDE.md` là bản chính:
- §2, gạch "Họ game và bản game": câu cuối — luật áp dụng trong một dòng; giữa hai dòng thì chép nguyên khối rồi sửa;
- §9: các gạch "Ba khối", "Game là khối cắm của một dòng", "Sunwin đứng yên" (kèm lệnh gác `tools/sunwin_frozen.py`), "Platform đổi
  theo kiểu thêm" — thay gạch "Một mã nguồn" cũ.
