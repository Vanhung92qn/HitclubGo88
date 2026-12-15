# Kế hoạch bước D: migration, image và triển khai theo dòng, cửa ngõ 80/443

Ngày: 2026-12-16 · Trạng thái: HIỆN HÀNH — kế hoạch chi tiết bước D của tái cấu trúc (`KE-HOACH-TAI-CAU-TRUC.md` mục 4 D): luồng
migration của dòng, image và CI theo dòng, compose cổng đứng riêng, Sunwin deploy từ tag, Caddy cửa ngõ giữ 80/443.

Mục lục: 1. Phạm vi và ranh giới · 2. Hiện trạng · 3. D3 Luồng migration của dòng · 4. D4 Image, build, CI theo dòng ·
5. D5 Compose cổng đứng riêng, kịch bản, công cụ lead · 6. D6 Sunwin deploy từ tag, hai khối aesexy · 7. D7–D8 Cửa ngõ ·
8. D9 Khung cho kế hoạch "cập nhật Sunwin lần đầu" · 9. Thứ tự, verify, đột biến · 10. Số đo VPS · 11. Ước lượng · 12. Rủi ro ·
13. Quyết định và câu hỏi · 14. Tài liệu phải sửa khi làm

Nguồn: `KE-HOACH-TAI-CAU-TRUC.md` mục 2.5–2.7, 4 D, 7, 8; số đo VPS 16/12 (lead gốc chạy, mục 10); mã ở main `b0dffbbb`. Đường dẫn
mã trong kế hoạch là đường **đích** sau B5 và C0 (`backend/platform/…`, `backend/<dòng>/…`). Chỗ dẫn `file:dòng` của mã hôm nay ghi
đường của main `b0dffbbb` (trước B5).

## 1. Phạm vi và ranh giới

### 1.1 Bước D làm gì

| Bước | Việc |
|---|---|
| D0 | Đo lại VPS (mục 10) trước mỗi bước chạm VPS |
| D3 | Luồng migration `sunwin` và `hitclubgo88`: host migrator mỗi dòng, context, kịch bản biết bảng lịch sử |
| D4 | Image theo dòng `sunwin/*`, `hitclubgo88/*`; Dockerfile mỗi dòng; `service_tags.py --line`; CI theo phạm vi; Admin SPA theo dòng |
| D5 | Compose của dòng HitclubGo88 đứng riêng; kịch bản deploy theo dòng; công cụ lead cổng vào repo |
| D6 | `tools/vps.sh sunwin deploy <tag>`; bản phát hành R1: hai khối aesexy vào repo |
| D7 | Cửa ngõ `edge` trong repo; cửa Sunwin (Caddy Sunwin chạy HTTP sau cửa ngõ); diễn tập với Pebble |
| D8 | Cắt 80/443 sang cửa ngõ (bản phát hành R2), khi chủ cho |
| D9 | "Cập nhật Sunwin lần đầu": kế hoạch riêng; mục 8 chỉ ghi khung |

D1 (host mỗi dòng, phương ngữ cố định) và D2 (bài giới hạn tần suất Api đời B) của dàn ý đã sang C0 (mục 1.3). Số bước giữ nguyên để
các tin nhắn và phiếu đã dẫn "D3", "D6" vẫn đúng.

### 1.2 Điều kiện vào

- **C xong**: mọi họ game ở dòng của nó; `Sunwin.slnx` và `HitclubGo88.slnx` build xanh; bài ranh giới dòng xanh.
- C0 đã có hiệu lực: host mỏng mỗi dòng, `<Dòng>.Line`, `Platform.slnx` chỉ còn platform, CI build cả hai solution dòng (bốn điều kiện
  của lead: plan C mục C0, viết đủ ở mục 4.3 của plan C), `tools/vps.sh deploy` bị chặn.
- Phần mã của D6 (`sunwin deploy`, `sunwin rollback` và bài ssh giả) có thể làm sớm nếu lead giao riêng. R1 là một lần deploy Sunwin
  nên chờ chủ (Q4); không nằm trong lộ trình mặc định.

### 1.3 Ranh giới với C0

PD và PC thống nhất, lead gốc duyệt 16/12. Plan C mục C0 chứa cùng bảng này. Chỗ nào bước D dựa vào C0, kế hoạch ghi "theo bảng
ranh giới với PC".

| # | Việc | Ở đâu |
|---|---|---|
| 1 | Host mỏng mỗi dòng: backend/<dòng>/src/{Sunwin,HitclubGo88}.{GameHost,Api,Worker,Admin}. AssemblyName giữ Platform.* (Q2), RootNamespace theo dòng | C0 |
| 2 | Thư viện khung ở platform đổi project/thư mục + AssemblyName thành Platform.{GameHost,Api,Worker,Admin}.Frame. Namespace Platform.GameHost.* GIỮ, không sửa dòng mã nào | C0 |
| 3 | Platform.slnx = CHỈ platform, vì một slnx không chứa được hai host trùng AssemblyName. Đổi platform ⇒ build Sunwin.slnx + HitclubGo88.slnx. Lead duyệt 16/12 kèm bốn điều kiện (plan C mục C0); C0 sửa KE-HOACH-TAI-CAU-TRUC §2.6 | C0 |
| 4 | Bài: không hai project trùng AssemblyName trong một .slnx | C0 |
| 5 | Thư viện dòng backend/<dòng>/src/<Dòng>.Line: phương ngữ socket + REST (Dialects), Portals/ (danh sách cổng của dòng; cổng lạ ⇒ từ chối khởi động), PortalGames và BalancePush thành hằng. WireDialect/WireDialects bỏ hẳn | C0 |
| 6 | PortalNeutralityTests → bài ranh giới dòng. Tên cổng chỉ được ở: (a) tầng cổng còn ở platform (Portal, PortalGuard, PortalStamp, PlatformMigrator, Platform.Migrator/Program.cs tới D3); (b) <Dòng>.Line/Portals/** của đúng dòng đó; (c) danh sách nguồn live như nay | C0 |
| 7 | Bài giới hạn tần suất Api đời B | C0 |
| 8 | Golden thành phần host + golden admin tách theo dòng (đổi tên kiểu ở commit riêng); project test mỗi dòng (Sunwin.GameHost.Tests…), đồ nghề test chung của platform link sang | C0 |
| 9 | backend/Dockerfile dựng image cổng từ host HitclubGo88, tên image VẪN platform/* | C0 |
| 10 | service_tags.py sửa tối thiểu: gamehost/api/worker/admin trỏ host HitclubGo88, đầu vào phủ backend/hitclubgo88/** + backend/platform/**; migrator giữ Platform.Migrator. Đột biến: bỏ đường hitclubgo88 ⇒ đỏ | C0 (D4 thay bằng --line) |
| 11 | CHẶN `tools/vps.sh deploy` (Sunwin từ main), có lời nhắn: sau C0 image dựng từ host HitclubGo88, host đó từ chối cổng sunwin ⇒ lỡ deploy Sunwin từ main là Sunwin chết | C0 (D6 thay bằng `sunwin deploy <tag>`) |
| 12 | Danh sách khai nhận game.* của dòng: lớp C# trong <Dòng>.Line, mỗi họ một khối, trả danh sách phẳng `game.<tên>` cho PlatformFootprint.ChangesOfALine (PlatformFootprint.cs:103-119). Mỗi bước họ của C thêm khối của họ | C nộp → D3 dùng |
| 13 | C không có migration luồng dòng; migration buộc phải có thì đi luồng nền | C |
| 14 | Host migrator dòng + SunwinDbContext/HitclubGo88DbContext + design-time factory + EmbeddedSql theo assembly dòng + luồng sunwin/hitclubgo88 + kịch bản bảng lịch sử. Platform.Migrator ở platform tới đó | D3 |
| 15 | Tên image theo dòng sunwin/* + hitclubgo88/* (platform/* giữ làm đích quay lui), Dockerfile Sunwin, dockerignore theo dòng, service_tags --line, CI theo phạm vi | D4 |
| 16 | Admin SPA dựng theo dòng (GAME_BLOCKS, admin_web_snapshot một bản tới đây) | D4 |
| 17 | Compose cổng đứng riêng, kịch bản deploy, DeployConsistencyTests, công cụ lead cổng vào repo | D5 |
| 18 | vps.sh Sunwin từ tag; hai khối aesexy vào repo; cửa ngõ edge; cắt; "cập nhật Sunwin lần đầu" | D6–D9 |

### 1.4 Không làm

- **Không đổi tên dll host** (Q2): host mỗi dòng giữ AssemblyName `Platform.*`. 67 tệp đang gọi `Platform.Worker.dll` (kịch bản deploy,
  game-probe, e2e, bài công cụ, tài liệu) giữ nguyên. Image thuộc dòng nào thì đọc ở tên image.
- **Không xoá image, không dọn build cache, không đề xuất dọn** (luật chủ). D không thêm bước xoá nào. Image `platform/*` của Sunwin
  `f7abb04e` là đích quay lui: không kịch bản nào được xoá chúng. Đĩa vượt 90% thì báo chủ.
- **Không mở rộng sao lưu** (chủ chốt 11/12). `backup.sh` và `restore-drill.sh` chỉ được soát để khỏi gãy.
- **Không đổi Sunwin production** ngoài các bản phát hành chỉ-đổi-deploy R1, R2 (mục 6.3, 7.5; chủ duyệt, Q4) và lần D9 khi chủ bảo
  "cập nhật Sunwin".
- **Không đụng container chạy tay** (`ae-sexy`, `live-monitor`, `live-gost`, `hit-keeper`, `sxx-collector`, `b52-vnc`, `hit-vnc`). Tuyến
  tới chúng ở lại cửa Sunwin, trên mạng `platform_backend`.
- Không làm việc của bước E (bỏ mã đời B khỏi bản Sunwin, bài xuất Sunwin).

## 2. Hiện trạng

### 2.1 Trên VPS (đo 16/12, lệnh ở mục 10)

- **80/443**: chỉ `platform-caddy-1` (Caddy Sunwin) nghe và publish 80/tcp, 443/tcp, 443/udp (M1, M2).
- **31 container**: ba stack `platform` (Sunwin), `hitclub`, `go88`, mỗi stack 8; cộng 7 container chạy tay (M3). Trên Docker daemon này
  **không có** container casino nào.
- **Mạng `platform-edge`**: bridge, mang nhãn compose `project=platform`, `network=edge` (M4). Nó do stack Sunwin tạo
  (`deploy/compose.yml:592-601` khai không `external`); hai stack cổng khai `external`. Thành viên: đúng ba Caddy.
- **Tên trên `platform-edge`** (M5): cả ba Caddy cùng trả lời tên `caddy`; cửa cổng có thêm `hitclub-door`, `go88-door`. Ai gọi `caddy`
  qua mạng này sẽ rơi ngẫu nhiên vào một trong ba.
- **Mạng `platform_backend`**: các dịch vụ Sunwin và 5 container chạy tay (`sxx-collector`, `ae-sexy`, `live-gost`, `hit-keeper`,
  `live-monitor`).
- **Caddy**: Caddy Sunwin có một server `:443` cho 10 tên (M6). Cửa cổng nghe `:8080` (game) và `:8081` (admin), tuyến theo đường dẫn,
  không khớp host. Chứng chỉ chỉ nằm ở Caddy Sunwin (M7): 10 tên đang phục vụ, cộng `b52vnc.` và `hitvnc.` đã cũ, không còn phục vụ.
- **Chứng chỉ** (M8): đều Let's Encrypt (YE1/YE2). Tên Sunwin hết hạn 23/01/2027, `livestream.` 05/02/2027, bốn tên cổng 12/03/2027.
  Caddy gia hạn khi còn một phần ba đời chứng chỉ (~30 ngày): tên Sunwin vào cửa sổ gia hạn khoảng 24/12/2026.
- **RAM** (M9): 16 GB, còn 7,8 GB; swap dùng 1,9/4 GB. Caddy Sunwin giới hạn 4 GiB, dùng 29 MiB. Cửa cổng giới hạn 128 MiB, dùng 13–41 MiB.
- **Đĩa** (M10): 77%, còn 33 GB. 53 image (11,4 GB); mỗi commit cổng thêm 4 image cỡ 275–320 MB; build cache 67,8 GB.
- **Phiên bản** (M12): Docker 29.9.2, Compose 5.6.1.
- **Mã đang chạy** (M11): `/opt/platform` HEAD = `production.commit` = `f7abb04e`, không tag nào ở HEAD vì checkout không fetch tag
  (`tools/vps.sh:221-225` chỉ fetch `refs/heads/*`). Origin có hai tag có chú thích: `sunwin-prod-2026-12-15` → `f7abb04e`,
  `sunwin-truoc-cong` → `6a3d41fa`; cả hai nằm trên main (kiểm bằng `git merge-base --is-ancestor <commit> main`). Hai checkout cổng ở
  `2366fc95`, image `b9a7b0e1`.
- **Cây `/opt/platform` bẩn đúng một tệp**: `deploy/caddy/Caddyfile` sửa tại chỗ (+20/−1 so với `f7abb04e`), thêm khối `aesexy.` và
  `aesexy-vnc.`. Khối `aesexy-vnc.` có `basic_auth`, mã băm là bí mật. Lần deploy Sunwin nào cũng xoá hai khối này, vì checkout chạy
  `git checkout --force` (`tools/vps.sh:224`). Đã xảy ra ngày 10/11.

### 2.2 Mười tên miền

| Tên | Tới | Khối ở đâu |
|---|---|---|
| `varder4.online` | api, gamehost hai màu, bản client (`/srv/client`) | repo |
| `www.` | chuyển hướng 301 về tên gốc | repo |
| `admin.` | `admin:8080` | repo |
| `livestream.` | `live-monitor:8899`, chạy tay trên `platform_backend` | repo |
| `aesexy.` | `ae-sexy`, chạy tay | chỉ trên VPS (sửa tại chỗ) |
| `aesexy-vnc.` | `ae-sexy`, có `basic_auth` | chỉ trên VPS (sửa tại chỗ) |
| `hitclub.` · `adminhitclub.` | `hitclub-door:8080` · `:8081` | repo |
| `go88.` · `admingo88.` | `go88-door:8080` · `:8081` | repo |

Relay Live đi qua `https://varder4.online/gw/live-relay/v1/changes` (`HUONG-DAN-DEPLOY.md` mục 12). Bên nhận: hai cổng và sunwindreamer.

### 2.3 Trong mã (main `b0dffbbb`)

- **Stack cổng không đứng riêng**: `deploy/scripts/portal.sh:140` dựng `-f deploy/compose.yml -f deploy/compose.portal.yml`, tức compose
  Sunwin làm nền. `portal.sh:48` đọc tên miền gốc từ compose Sunwin. `portal.sh:150` và `portal-guard.py` dựng cả compose Sunwin để kiểm
  phía Sunwin của `platform-edge`.
- **Tên image chung**: `platform/<dịch vụ>:<commit cuối chạm đầu vào>` cho Sunwin, cổng và staging (`deploy/scripts/rollout.sh:35-38`,
  `deploy/scripts/prune-images.sh:36`, `tools/service_tags.py`). Tách image theo dòng mà giữ tên thì một commit chỉ đổi platform làm
  nhãn cho cả hai dòng: hai image khác nội dung cùng tên:nhãn, đè nhau.
- **Sunwin deploy từ main**: `tools/vps.sh:271-276`. Lệnh `switch` đưa `switch.sh` của main vào `/opt/platform` (`tools/vps.sh:346`);
  gate chạy `stage-gate.sh` của main (`tools/vps.sh:311`).
- **`deploy.sh` của Sunwin tự dọn image** sau mỗi lần deploy (`deploy/scripts/deploy.sh:67` gọi `prune-images.sh`): mỗi repo `platform/*`
  giữ 5 image mới nhất, image container đang dùng, image chạy trước lần deploy và image mà bản ghi staging của 10 commit gần nhất nêu.
  Deploy cổng không dọn. Lần deploy Sunwin cuối (15/12) đã chạy nó; từ đó Sunwin đứng yên.
- **Chỉ các chỗ sau biết bảng lịch sử nền**: `deploy/scripts/stage-gate.sh:97`, `tools/vps.sh:303` (`--knows` đọc thư mục Migrations
  nền), `deploy/scripts/migrator-drill.sh:101-149`, `deploy/scripts/backup.sh:199-204`, `deploy/scripts/restore-drill.sh:291-293`.
  Mẫu "Pending migrations" chỉ có trong dữ liệu bài công cụ (`tools/test_rollout.py:31,79,96`;
  `tools/test_migrator_drill.py:30,82,195,202`). Không kịch bản deploy nào đọc nó.
- **Host đọc địa chỉ phải nhất của X-Forwarded-For**: `UsePlatformForwardedHeaders`, `ForwardLimit = 1`, tin mọi peer
  (`backend/src/Platform.Infrastructure/Hosting/PlatformHostingExtensions.cs:47-59`). Mỗi chặng proxy mới phải trao cho host **chỉ địa chỉ
  của trình duyệt**, như cửa cổng đang làm: `trusted_proxies static private_ranges` cộng `header_up X-Forwarded-For {client_ip}`
  (`deploy/portal/Caddyfile`, đầu tệp).
- **Bài Caddy**: `deploy/scripts/caddy-selftest.sh:88-96` chạy Caddyfile Sunwin trong container, gọi TLS tới `127.0.0.1:443` cho 6 tên.
  `deploy/scripts/verify-revision.sh:57-65` so cấu hình Caddy đang nạp với `caddy adapt` của Caddyfile gắn vào.
- **Staging dùng TLS** với CA riêng của Caddy (`deploy/compose.staging.yml:68`, `local_certs`); `deploy/scripts/stage.sh:362-368` chép CA
  gốc ra cho e2e. Cửa Sunwin chạy HTTP sau cửa ngõ thì staging vẫn phải TLS (mục 7.2).
- **Đồng bộ tên trong mã**: `deploy/compose.yml:592-601` (mạng), `deploy/compose.portal.yml:129-158` (cửa cổng, bí danh `<cổng>-door`),
  `deploy/caddy/Caddyfile:362-389` (bốn khối cổng), các bài `DeployConsistencyTests*.cs` đọc các tệp đó.

## 3. D3 — Luồng migration của dòng

Theo bảng ranh giới với PC, dòng 12–14. Cơ chế dựng ở B4 (`KE-HOACH-TAI-CAU-TRUC.md` mục 2.5); D3 nối nó vào hai dòng.

**Project:**
- `backend/<dòng>/src/<Dòng>.Migrations/`: context của dòng (`SunwinDbContext`, `HitclubGo88DbContext`), design-time factory theo mẫu
  `PlatformDbContextFactory` (`UseNpgsql("Host=design-time-only")`, bảng lịch sử của luồng), thư mục `Migrations/` và `Sql/` (tài nguyên
  nhúng). Project test của dòng tham chiếu nó.
- `backend/<dòng>/src/<Dòng>.Migrator/`: host mỏng, AssemblyName `Platform.Migrator` (Q2). `Program.cs` gọi
  `PlatformMigrator.RunAsync(args, [LineMigrations.For<SunwinDbContext>("sunwin")])`; HitclubGo88 tương tự với `"hitclubgo88"` (Q6).
  Host kiểm `Platform:Portal` thuộc danh sách cổng của dòng (`<Dòng>.Line/Portals`) trước khi mở kết nối; cổng lạ ⇒ từ chối khởi động.
- Xoá host `Platform.Migrator` ở platform. Thư viện `PlatformMigrator` ở lại. Bỏ ngoại lệ `Platform.Migrator/Program.cs` khỏi bài ranh
  giới dòng. Cùng commit: tầng migrator của `backend/Dockerfile` (C0) và mục `migrator` của `service_tags.py` trỏ
  `HitclubGo88.Migrator`, để image migrator của cổng dựng từ host mới.
- `EmbeddedSql` hôm nay chỉ đọc tài nguyên `Platform.Infrastructure.Persistence.Sql.<tệp>` của chính assembly nó
  (`backend/src/Platform.Infrastructure/Persistence/EmbeddedSql.cs:14-15`). Thêm một hàm đọc theo assembly và tiền tố của dòng. Chỉ thêm:
  chữ ký cũ giữ, bản chụp `FrozenSeams` cập nhật trong cùng commit.

**Migration mở luồng**: mỗi luồng bắt đầu bằng một migration không đổi gì (`StreamOpened`), mốc EF trong dải riêng của luồng. Nhờ nó:
bảng lịch sử của luồng có mặt và có đúng một hàng biết trước trên mọi database của dòng. Phép đếm sau deploy có dữ liệu để thấy; danh
sách `--knows` của luồng không bao giờ rỗng. Phương án khác: không migration mở, đo xem EF có tạo bảng lịch sử rỗng hay không. Phương án
này để kịch bản phải hiểu "không có bảng" là "luồng rỗng", nên không chọn.

**Luật đi luồng nào**: như `KE-HOACH-TAI-CAU-TRUC.md` mục 2.5. Từ D3, migration mới của họ game một dòng đi luồng của dòng đó; luồng nền
giữ mọi thứ ngoài schema `game`, compaction và hàng mới của danh sách đóng.

**Danh sách khai nhận**: `PlatformFootprint.ChangesOfALine(before, after, historyTable, claimed)` nhận danh sách phẳng `game.<tên>` mà C
nộp (`LineClaims.All` của mỗi `<Dòng>.Line`). Bài chạy luồng thật của từng dòng đọc danh sách đó.

**Kịch bản:**
- `stage-gate.sh`: đọc bảng lịch sử nền và bảng của luồng dòng nếu có (`to_regclass`). Mỗi luồng so với danh sách đích biết của luồng
  đó. Database đi trước đích ở **bất kỳ** luồng nào ⇒ từ chối.
- `tools/vps.sh`: danh sách `--knows` của mỗi luồng lấy từ **cây của đích**, ở bố cục mà đích có (thư mục Migrations nền trước hay sau B5;
  thư mục luồng dòng nếu có).
- `migrator-drill.sh`: giữ luồng nền. Thêm: đếm bảng lịch sử luồng dòng trước và sau lần chạy lại, phải không đổi. Cơ chế khoá chờ và
  nhường dùng chung `LiveMigration`, đã có `LiveMigrationTests` phủ cả ba luồng (dưới).
- `backup.sh`, `restore-drill.sh`: chỉ soát cho khỏi gãy khi có thêm bảng lịch sử. Không mở rộng.
- Thêm dòng log của luồng dòng ("Pending migrations of the line stream …", "The line stream … is current";
  `backend/src/Platform.Infrastructure/Persistence/PlatformMigrator.cs:166-188`) vào dữ liệu của `tools/test_rollout.py` và
  `tools/test_migrator_drill.py`.

→ verify:
- database rỗng mỗi dòng: host migrator của dòng chạy luồng nền rồi luồng dòng. `COUNT(*)` từng bảng lịch sử: nền = số migration nền,
  luồng dòng = 1;
- database đã chạy migrator cũ (chỉ luồng nền, giống production): chỉ áp migration mở luồng, luồng nền 0 việc;
- chạy lại lần hai: 0 việc ở cả hai luồng, số hàng không đổi;
- bản sao **đầy dòng mọi trạng thái** (`PostgresFixture.MigrateThroughAsync` + seed; bẫy template rỗng ở CLAUDE.md §4) nâng lên được;
- `PlatformFootprint` trên luồng thật của mỗi dòng, với `LineClaims.All`: không báo gì;
- `LiveMigrationTests` trên ba luồng: khoá chờ 500 ms, nhường, 60 lần thử riêng mỗi luồng;
- vì là migration EF, khi gộp chạy thêm các bài đếm toàn cụm: `LiveMigrationTests`, và `GameSwitchTests` nếu migration chèn công tắc.

Đột biến:
- migration của luồng dòng sửa một bảng `ledger` ⇒ `PlatformFootprint` đỏ;
- host migrator HitclubGo88 với `Platform:Portal=sunwin` ⇒ từ chối trước khi kết nối;
- database mang dấu cổng `sunwin`, migrator HitclubGo88 cấu hình `hitclub` ⇒ dấu cổng từ chối (hành vi có sẵn, giữ làm bài hồi quy);
- `stage-gate.sh` với database đi trước ở luồng `sunwin` mà danh sách đích thiếu ⇒ từ chối.

## 4. D4 — Image, build, CI theo dòng

Theo bảng ranh giới với PC, dòng 9, 10, 15, 16. Sau C0, `backend/Dockerfile` đã dựng image cổng từ host HitclubGo88 nhưng tên vẫn
`platform/*`.

**Dockerfile mỗi dòng:**
- `backend/sunwin/Dockerfile` và `backend/hitclubgo88/Dockerfile`, ngữ cảnh build là `backend/` (vì `global.json`,
  `Directory.*.props` đứng đó).
- Mỗi tệp kèm `Dockerfile.dockerignore` cạnh nó (BuildKit ưu tiên tệp này hơn `.dockerignore` gốc). Bản Sunwin loại `hitclubgo88/**`,
  bản HitclubGo88 loại `sunwin/**`: image Sunwin không thể chứa mã HitclubGo88, kể cả khi ai đó lỡ thêm tham chiếu.
- `backend/Dockerfile` (của C0) bỏ đi khi hai tệp trên dựng xanh.
- Nhãn `platform.worker.commands` của worker theo dòng; `tools/test_worker_commands.py` kiểm cả hai.

**Tên image** (Q5): `sunwin/<dịch vụ>` và `hitclubgo88/<dịch vụ>`; `platform/loadgen` giữ tên (công cụ đo tải, không thuộc dòng).
Nhãn vẫn là commit cuối chạm đầu vào. Compose của mỗi dòng ghi thẳng repo image của mình. `rollout.sh`, `tags.sh`,
`migrator-drill.sh`, `switch-drill.sh`, `stage.sh` nhận repo image từ `tags.sh`, không ghi cứng `platform/`.

**`prune-images.sh`**: hôm nay nó xoá image cũ (mục 2.3). Theo luật chủ, D không thêm bước xoá nào: phiên bản theo dòng **không xoá**,
chỉ in số image, dung lượng và cảnh báo khi đĩa > 90% (lead đồng ý 16/12). Commit R1 đã làm đúng việc này trên nhánh phát hành Sunwin
(mục 6.3); D4 làm tương tự trên main.

**`service_tags.py --line <dòng>`:**
- Đầu vào: các project mà host của dòng tham chiếu bắc cầu (phủ `backend/platform/**` và `backend/<dòng>/**`), cộng tệp chung
  (`backend/Directory.*.props`, `global.json`, `.editorconfig`), cộng Dockerfile và `Dockerfile.dockerignore` của dòng.
- In thêm `IMAGE_REPO=<dòng>`. Không có `--line` ⇒ từ chối (hết đường "mặc định là một dòng").

**Admin SPA theo dòng:**
- Vỏ SPA (menu chung, trang platform) ở platform. `gamePages.tsx` (`GAME_BLOCKS`) của mỗi dòng ở dòng.
- Dockerfile của dòng chép vỏ rồi chép `gamePages.tsx` của dòng vào trước `npm run build`.
- `tools/admin_web_snapshot.py` chạy theo dòng.

**CI theo phạm vi:**
- Phạm vi tính từ `git diff --name-only` giữa merge-base với main và đầu nhánh:
  - chỉ `backend/hitclubgo88/**` ⇒ build `HitclubGo88.slnx`, test dòng HitclubGo88, bài kiến trúc;
  - có `backend/sunwin/**` ⇒ thêm `Sunwin.slnx` và test dòng Sunwin;
  - có `backend/platform/**` hoặc tệp chung ở `backend/` ⇒ build cả hai solution, test platform, test của cả hai dòng;
  - `deploy/**`, `tools/**` ⇒ bài công cụ Python và bài kiến trúc.
- `ci-record.py` ghi phạm vi vào bản ghi. Số bài tối thiểu của C0 tính theo phạm vi.
- Gate của `sunwin deploy` đòi bản ghi CI có phạm vi phủ Sunwin. Cổng vẫn không có gate (`deploy/scripts/portal.sh:14`, chủ chốt 12/12).

→ verify:
- dựng image hai dòng trên máy viết code. Trong image Sunwin: không có `HitclubGo88.*.dll`, và có mặt `Sunwin.Line.dll` (chứng minh đã
  nhìn thấy dữ liệu). Image HitclubGo88 ngược lại;
- `docker image inspect` ra đúng repo và nhãn của `service_tags.py --line`;
- golden thành phần host của C0 vẫn xanh;
- `admin_web_snapshot.py` của mỗi dòng so với bản trước D4: chỉ khác đúng các khối `GAME_BLOCKS` của dòng kia, danh sách khác biệt ghi
  trong bài;
- `tools/test_service_tags.py`, `tools/test_ci.py`, `tools/test_rollout.py`, `tools/test_prune_images.py` xanh.

Đột biến:
- đổi một tệp chỉ thuộc `hitclubgo88` ⇒ nhãn Sunwin không đổi (bài đỏ nếu đổi);
- đổi một tệp platform ⇒ nhãn cả hai dòng đổi; bỏ `backend/platform/**` khỏi đầu vào ⇒ bài đỏ;
- host Sunwin tham chiếu một project HitclubGo88 ⇒ build image Sunwin hỏng (mã đã bị dockerignore loại);
- phạm vi CI tính sai (coi thay đổi platform là "chỉ hitclubgo88") ⇒ `tools/test_ci.py` đỏ;
- `sunwin deploy` một commit chỉ có bản ghi CI phạm vi HitclubGo88 ⇒ gate từ chối;
- `prune-images.sh` theo dòng gọi `docker image rm` ⇒ `tools/test_prune_images.py` đỏ (bài khẳng định không lệnh xoá nào chạy).

## 5. D5 — Compose cổng đứng riêng, kịch bản, công cụ lead

Theo bảng ranh giới với PC, dòng 17.

**Bố cục:**

| Đường | Gồm |
|---|---|
| `backend/sunwin/deploy/` | `compose.yml`, `compose.staging.yml`, `compose.relay.yml`, `caddy/` (Caddyfile, `rules/`) |
| `backend/hitclubgo88/deploy/` | `compose.yml` đứng riêng, `compose.relay.yml`, `portal/Caddyfile` |
| `deploy/edge/` | compose và Caddyfile của cửa ngõ (D7) |
| `deploy/scripts/` | ở lại gốc: công cụ vận hành chung, nhận tham số dòng |

Sunwin production chạy bố cục cũ (`deploy/compose.yml`) cho tới D9, vì nó chạy kịch bản và compose **của tag** (mục 6). Bản trên main
của `backend/sunwin/deploy/` là bản D9 sẽ dùng.

**Compose HitclubGo88 đứng riêng** (`backend/hitclubgo88/deploy/compose.yml`):
- Viết lại cho dễ đọc từ phép gộp hôm nay (`deploy/compose.yml` + `deploy/compose.portal.yml`), không dán đầu ra của `compose config`.
- 🔴 **Giữ nguyên**: `name: ${PLATFORM_PORTAL}`, tên dịch vụ, khoá volume (`pgdata`, `caddy_data`, `caddy_config`), khoá mạng
  `backend`, bí danh `<cổng>-door` trên `platform-edge` (`external`). Lệch tên volume là ra database mới rỗng, hoặc container cũ treo
  bên cạnh container mới.
- Image `hitclubgo88/<dịch vụ>`.
- Tên miền gốc (`varder4.online`) do compose của dòng khai. Bài nhất quán đòi nó trùng với compose Sunwin và Caddyfile cửa ngõ.

**Kịch bản:**
- `portal.sh` dựng `-f backend/hitclubgo88/deploy/compose.yml [-f …/compose.relay.yml]`; đọc tên miền gốc từ compose của dòng
  (`portal.sh:48` hôm nay đọc compose Sunwin).
- `portal-guard.py` hôm nay dựng compose Sunwin **của checkout cổng** (main) để kiểm phía Sunwin của `platform-edge`. Sunwin production
  lại chạy compose của tag, nên bản dựng đó có thể lệch bản đang chạy. Thay bằng phép kiểm **trạng thái sống**, chỉ đọc: liệt kê container
  trên `platform-edge` và bí danh của chúng (như M4, M5). Đòi: chỉ có cửa ngõ (`edge`), cửa Sunwin (`sunwin-door`) và các cửa cổng; không
  tên nào của cổng trùng tên của stack khác; không container nào trả lời `caddy` ngoài cửa (bài tên trần, mục 7.2). Trước khi cắt
  (D8), cửa ngõ chưa có và Caddy Sunwin chưa có bí danh: kịch bản nhận cả trạng thái trước cắt, ghi rõ trạng thái nào nó thấy.
- `verify-revision.sh`: tham số đường Caddyfile, áp cho cửa cổng (hôm nay chỉ Sunwin dùng).
- `DeployConsistencyTests*.cs`: tách theo dòng và thêm cửa ngõ (mục 7.2).
- `tools/sunwin_frozen.py`: danh sách gác đổi từ `deploy/compose.yml`, `deploy/caddy/` sang `backend/sunwin/deploy/**`. Lần gộp D5 chạm
  tệp gác ⇒ lead hỏi chủ (chủ đã duyệt hướng ở `KE-HOACH-TAI-CAU-TRUC.md` mục 8 #4, #5).

**Công cụ lead cổng vào repo** (Q8):
- Phần còn dùng của `H:\lead-cong-tools\deploy-portals.sh`, `portal-check.sh`, `caddy-portal-check.sh` vào `tools/`, vì chúng chạy từ
  máy viết code như `tools/vps.sh`. Tên: `tools/portal_deploy.sh` (một commit cho hai cổng, Hitclub trước, Go88 sau, dừng ở lỗi đầu),
  `tools/portal_check.sh` (kiểm chỉ đọc sau deploy), `tools/edge_check.sh` (thay `caddy-portal-check.sh`: sha Caddyfile đang nạp của cửa
  ngõ và các cửa, danh sách tên, hạn chứng chỉ).
- Lead soát không có bí mật trước khi chép. `H:\lead-cong-tools` chỉ còn con trỏ về repo.
- Mỗi tệp có bài trong `tools/test_*.py` với lệnh `ssh` giả, như `tools/test_portal.py`.

**Deploy đầu tiên của cổng sau D5**: đường gắn Caddyfile của cửa đổi (`/home/deploy/portals/<cổng>/repo/backend/hitclubgo88/deploy/portal`)
⇒ container cửa tạo lại, tên miền của cổng đó trả 502 vài giây. Deploy Hitclub trước, kiểm, rồi Go88.

→ verify:
- `docker compose config` của phép gộp cũ và của tệp đứng riêng, cùng `.env` giả, chuẩn hoá rồi so. Chỉ được khác ở danh sách chờ sẵn
  trong bài: repo image, đường gắn Caddyfile cửa, nhãn tệp cấu hình của compose;
- deploy Hitclub rồi Go88: `/health/version` = `API_TAG` của dòng; đối soát sạch; game-probe PASS (75 hôm nay); sha Caddyfile cửa đang
  nạp = của commit; M13 giữ nguyên với mọi container không phải của cổng đang deploy;
- `COUNT(*)` bảng lịch sử luồng `hitclubgo88` = 1 trên cả hai database cổng (migration mở luồng của D3).

Đột biến:
- đổi khoá `pgdata` thành `pg` ⇒ bài so `compose config` đỏ;
- thêm một dịch vụ cổng thứ hai vào `platform-edge` ⇒ `portal-guard.py` đỏ;
- bỏ bí danh `<cổng>-door` ⇒ `DeployConsistencyTests` đỏ.

## 6. D6 — Sunwin deploy từ tag, hai khối aesexy

Theo bảng ranh giới với PC, dòng 11 và 18. C0 đã chặn `tools/vps.sh deploy`; D6 thay nó bằng lệnh deploy từ tag.

### 6.1 Lệnh

- `tools/vps.sh sunwin deploy <tag> [--without-staging [--without-ci]]` (cờ lab như nay) và `tools/vps.sh sunwin rollback <tag>`.
- **Kiểm tag**, trên máy viết code rồi lại trên VPS:
  - tên `sunwin-release-N` (deploy) hoặc `sunwin-*` (rollback); tag có chú thích (`git cat-file -t` = `tag`);
  - commit của tag hợp lệ khi (i) nằm trên main, **hoặc** (ii) `git merge-base <commit> origin/main` bằng **đúng** commit của một tag
    `sunwin-*` có chú thích (trên VPS: `main` của kho `/srv/git/platform.git`). Vế (ii) là nhánh cắt **từ tag**, không từ main sau đó:
    nhánh phát hành chỉ-đổi-deploy và nhánh sửa gấp (`KE-HOACH-TAI-CAU-TRUC.md` mục 2.7). "Hậu duệ của một tag" thì không được: mọi
    commit main sau `sunwin-truoc-cong` đều là hậu duệ, luật đó không chặn gì (lead chốt 16/12).
- **Đưa tag lên VPS**: `git push vps refs/tags/<tag>` (đẩy cả commit của nó). Checkout trên VPS fetch thêm
  `+refs/tags/sunwin-*:refs/tags/sunwin-*`.
- 🔴 **Cây bẩn ⇒ từ chối**: `/opt/platform` có tệp sửa hay tệp lạ (`git status --porcelain` không rỗng) thì dừng trước mọi thay đổi,
  in tên tệp (không in nội dung), kèm lời chỉ. Không `checkout --force` đè lên sửa tại chỗ.
- **Chạy kịch bản của tag**, không của main:
  - gate: `git show <tag>:deploy/scripts/stage-gate.sh` đưa vào `bash -s`;
  - `deploy.sh` của cây tag (như nay);
  - `--knows` từ cây tag (mục 3);
  - nhãn kiểm cuối bằng `service_tags.py` của cây tag (như `rollback` đang làm);
  - đường của các tệp đó tuỳ bố cục của tag (trước hay sau D5): lệnh dò theo cây tag, không ghi cứng.
- `sunwin switch` và các lệnh khác đang đưa kịch bản của main vào `/opt/platform` (`tools/vps.sh:346`) chạy bản của checkout đang deploy.
- Quay lui về một tag **còn publish 80/443** trong lúc cửa ngõ đang giữ cổng (sau D8) ⇒ từ chối, kèm lời chỉ thứ tự ở mục 7.7.

→ verify: `tools/test_vps_production.py` mở rộng với ssh giả.

Đột biến:
- deploy từ tag không chú thích, hay từ tên nhánh ⇒ từ chối;
- nhánh cắt từ main HEAD (không phải từ tag), có tag `sunwin-release-N` đặt trên ⇒ từ chối (merge-base là main HEAD, không là commit
  của tag nào);
- cây `/opt/platform` (giả) có một tệp sửa ⇒ từ chối, không lệnh checkout nào chạy;
- lệnh đưa gate của main thay vì của tag ⇒ bài đỏ.

### 6.2 Staging của Sunwin

Sau C0, `tools/vps.sh stage` từ main dựng host HitclubGo88 với compose Sunwin, nên host từ chối cổng `sunwin` và staging hỏng (đóng, an
toàn). Chủ đang bỏ staging (chính sách lab). D6 làm mức tối thiểu: `stage` từ main từ chối kèm lời chỉ, như `deploy`. Chủ muốn staging
lại thì thêm `sunwin stage <tag>` chạy kịch bản của tag.

### 6.3 Bản phát hành R1: hai khối aesexy vào repo

Nhánh `sunwin/release` cắt từ `sunwin-prod-2026-12-15`, thêm một commit:
- hai khối `aesexy.` và `aesexy-vnc.` vào `deploy/caddy/Caddyfile`. Lead chép **cấu trúc** khối từ VPS, không chép mã băm;
- mã băm `basic_auth` lấy từ biến môi trường. Biến nằm trong `/opt/platform-env/.env`, lưu dạng base64: Compose nội suy `$` trong `.env`
  sẽ cắt mã băm bcrypt (bẫy CLAUDE.md §4). `deploy/compose.yml` chuyển biến đó vào container Caddy;
- `caddy-selftest.sh` thêm hai tên, với một mã băm thử (không phải mã thật): không thông tin ⇒ 401, đúng thông tin thử ⇒ qua;
- `DeployConsistencyTests` thêm hai tên;
- bước dọn image của `deploy.sh` (`prune-images.sh`) thành **chỉ báo**: số image, dung lượng, cảnh báo khi đĩa > 90% (luật chủ; lead đồng ý
  16/12). R1 chạy `deploy.sh` của chính cây tag, nên ngay lần R1 đã không xoá gì; `tools/test_prune_images.py` của cây R1 khẳng định không
  lệnh `docker image rm` nào chạy.

Tag `sunwin-release-1`. Không image nào đổi nhãn (các tệp trên không thuộc đầu vào của `service_tags.py`), nên rollout chỉ tạo lại
container Caddy: 10 tên gián đoạn vài giây.

Trên VPS, trước khi deploy, lead làm tay, không in gì:
0. Lưu danh sách `docker image ls --format '{{.Repository}}:{{.Tag}}'` ra `~/deploy-state/images-before-r1.txt`.
1. Thêm biến mã băm vào `/opt/platform-env/.env`.
2. Lưu Caddyfile sửa tại chỗ ra `~/deploy-state/` (quyền 600) để còn đường lui.
3. `git -C /opt/platform checkout -- deploy/caddy/Caddyfile`. Caddy đang chạy giữ cấu hình đã nạp, chưa reload nên chưa đổi gì; cây sạch.
4. `tools/vps.sh sunwin deploy sunwin-release-1`.

→ verify:
- `/health/version` = `API_TAG` của `f7abb04e`;
- M6 vẫn đủ 10 tên; `aesexy-vnc.` không thông tin ⇒ 401;
- cây `/opt/platform` sạch, HEAD = commit của tag;
- M13: chỉ `platform-caddy-1` (và migrator chạy lại, 0 việc) có StartedAt mới;
- danh sách `docker image ls` (repo:tag) sau R1 chứa đủ mọi dòng của `images-before-r1.txt`: không mất image nào.

R1 chờ chủ duyệt (Q4): Sunwin đóng băng, mọi lần deploy Sunwin do chủ cho.

Trên main, hai khối này vào `backend/sunwin/deploy/caddy/Caddyfile` ở D5 hoặc D7, để D9 không làm mất chúng.

## 7. D7–D8 — Cửa ngõ

### 7.1 Chọn phương án (Q3: E1)

| | E1 (chọn) | E2 | E3 |
|---|---|---|---|
| Cửa ngõ làm gì | giữ 80/443 + 443/udp và TLS của **mọi** tên; chuyển HTTP tới các cửa | giữ TLS tên cổng; tên Sunwin thì mở TLS rồi mã hoá lại tới Caddy Sunwin | chuyển theo SNI ở tầng 4, không mở TLS |
| Caddy Sunwin | thành cửa HTTP như cửa cổng | gần như không đổi | giữ TLS, phải nhận PROXY protocol |
| Gia hạn ACME | cửa ngõ tự làm, thử thách tới đúng nó | thử thách HTTP-01/TLS-ALPN tới cửa ngõ chứ không tới Caddy Sunwin ⇒ Caddy Sunwin không gia hạn được nếu không chuyển thử thách qua | thử thách TLS-ALPN đi qua được, HTTP-01 phải chuyển tay |
| Giá | một lần sửa Caddyfile Sunwin | hai lớp TLS, hai bộ chứng chỉ mỗi tên Sunwin | Caddy build kèm plugin (phụ thuộc mới) |

Lý do chọn E1: một chỗ giữ TLS; mẫu đã chạy ở production — Caddy Sunwin hôm nay mở TLS rồi chuyển tên cổng qua `platform-edge` bằng
HTTP tới hai cửa có `trusted_proxies`.

### 7.2 Hình dạng

**Cửa ngõ** (`deploy/edge/`):
- Dự án compose `edge`, dịch vụ `edge`, image `caddy:2` (cùng image cục bộ các Caddy kia đang dùng), `restart: unless-stopped`.
- Publish `80`, `443`, `443/udp`. Chỉ ở trên `platform-edge` (`external`); không vào mạng nào khác. Tên trên mạng đó: `edge`.
- Volume `edge_caddy_data`, `edge_caddy_config`; Caddyfile gắn bằng thư mục (bài học `deploy/compose.yml`: gắn một tệp thì giữ inode cũ).
- `mem_limit: 4g`, như Caddy Sunwin: mọi socket của máy đi qua cửa ngõ, ~100–110 KiB mỗi socket với bộ đệm 4 KiB (`THIET-KE-P4.md`
  mục 12). Đây là trần, không phải phần giữ chỗ: hôm nay Caddy Sunwin dùng 29 MiB; máy còn 7,8 GB.
- Caddyfile chỉ là bảng tên → cửa. Mỗi khối: `header -Server`; `reverse_proxy <cửa>` với `stream_close_delay 5m`,
  `stream_buffer_size 4KiB`. Cửa ngõ không tin ai (không `trusted_proxies`): Caddy bỏ X-Forwarded-* trình duyệt gửi và đặt mới
  X-Forwarded-For là địa chỉ trình duyệt, X-Forwarded-Proto là `https`.

| Tên | Cửa |
|---|---|
| `{$PLATFORM_SITE_HOST}`, `www.`, `admin.`, `livestream.`, `aesexy.`, `aesexy-vnc.` | `sunwin-door:80` |
| `hitclub.` · `adminhitclub.` | `hitclub-door:8080` · `hitclub-door:8081` |
| `go88.` · `admingo88.` | `go88-door:8080` · `go88-door:8081` |

**Cửa Sunwin** (Caddyfile và compose Sunwin; bản phát hành R2 trên nhánh `sunwin/release` và bản trên main ở `backend/sunwin/deploy/`):
- Bỏ `ports:` của dịch vụ `caddy` (`deploy/compose.yml:558-561`).
- `platform-edge` khai `external: true`, bí danh rõ `sunwin-door`.
- Địa chỉ site thành `{$PLATFORM_SITE_SCHEME}{$PLATFORM_SITE_HOST}` (tương tự cho `admin.`…). Production đặt `PLATFORM_SITE_SCHEME`
  là `http://`; staging để rỗng, nên vẫn TLS với CA riêng (`stage.sh:362-368`). Bài nhất quán đòi mỗi stack đặt biến này tường minh.
- Khối toàn cục: `servers { trusted_proxies static private_ranges; client_ip_headers X-Forwarded-For }`. Tin cửa ngõ thì cửa Sunwin giữ
  nguyên X-Forwarded-Proto = `https` mà cửa ngõ gửi. Không tin thì Caddy đặt lại Proto theo chặng của nó (`http`), và chuyển hướng hay URL
  tuyệt đối dựng từ scheme thành `http://`. Hôm nay host không dựng URL từ scheme (gốc công khai lấy từ cấu hình, `PublicOrigin`; cookie
  admin đặt `Secure` cố định, `backend/src/Platform.Admin/AdminHttp.cs:52`), nên phép Proto đo ở diễn tập (mục 7.4).
- **Mọi** `reverse_proxy` thêm `header_up X-Forwarded-For {client_ip}`, qua một snippet như `(upstream)` của cửa cổng. Host chỉ đọc
  địa chỉ phải nhất (mục 2.3); thiếu dòng này thì host thấy địa chỉ của cửa ngõ, và giới hạn tần suất theo địa chỉ dồn mọi người chơi
  vào một ô.
- Bỏ bốn khối cổng và snippet `(portal_door)` (`deploy/caddy/Caddyfile:362-389`).
- Giữ nguyên tuyến, header (HSTS, CSP), chuyển hướng `www.`, khối `livestream.`, `aesexy.`, `aesexy-vnc.`. Hai khối aesexy có từ R1.

**Mạng `platform-edge`:**
- Mọi stack khai `external` (Sunwin từ R2, cổng như nay, cửa ngõ). Không stack nào sở hữu mạng.
- Trên VPS này **giữ nguyên** mạng hiện có, kể cả nhãn `project=platform`. Nhờ vậy tag cũ (khai mạng không external) vẫn deploy lại được
  khi quay lui: Compose khớp nhãn với project `platform`.
- Máy mới: tạo một lần `docker network create platform-edge`, ghi vào `HUONG-DAN-DEPLOY.md` mục 2.

**Bài trong repo** (`DeployConsistencyTests`, phần cửa ngõ):
- tập tên của cửa ngõ = tập tên site của cửa Sunwin ∪ tên của mỗi cổng; đúng 10 tên hôm nay;
- mỗi cửa mà cửa ngõ gọi tới là bí danh khai trên `platform-edge` của đúng một stack;
- không Caddyfile nào gọi `caddy` trần (`reverse_proxy caddy…`); trên `platform-edge`, mỗi stack chỉ có một dịch vụ, gọi bằng bí danh riêng;
- chỉ cửa ngõ publish cổng; mọi stack khai `platform-edge` là `external`;
- tên upstream của cửa Sunwin (`api`, `admin`, `gamehost-blue`, `gamehost-green`, `live-monitor`, `ae-sexy`) không trùng tên nào trên
  `platform-edge`.

`caddy-selftest.sh` chạy Caddyfile cửa Sunwin ở chế độ cửa (HTTP, có X-Forwarded-For/Proto giả như cửa ngõ gửi) và Caddyfile cửa ngõ
(TLS với CA riêng), với upstream giả như nay.

### 7.3 Chứng chỉ (Q7, chủ quyết; khuyên chép)

- **Chép**: một container tạm `caddy:2`, `--network none`, `--memory 64m`, `--rm`, có nhãn. Nó gắn `platform_caddy_data` chỉ đọc và
  `edge_caddy_data`, chép đúng 10 thư mục `caddy/certificates/acme-v02.api.letsencrypt.org-directory/<tên>/`. Không in nội dung, không
  đưa khoá ra khỏi VPS. Chỉ in tên, số thư mục (phải = 10) và vân tay SHA-256 của từng `.crt` (công khai) để so.
- **Chép ngay trước khi cắt**, cùng phiên. Tên Sunwin vào cửa sổ gia hạn khoảng 24/12/2026; bản chép cũ hơn bản Caddy Sunwin vừa gia hạn
  thì cửa ngõ sẽ cấp lại ngay lúc cắt.
- Không chép thư mục cũ `b52vnc.`, `hitvnc.`, và không chép tài khoản ACME: cửa ngõ tự tạo tài khoản khi cần gia hạn (cấu hình ACME như
  Caddy Sunwin, không email).
- **Cấp lại** (phương án khác): bỏ bước chép. Mười tên xin chứng chỉ ngay lúc cắt; trong vài giây tới vài chục giây đầu, tên nào chưa có
  chứng chỉ sẽ lỗi TLS. Hạn mức Let's Encrypt đủ cho 10 tên, nhưng một lần cắt hỏng rồi làm lại vài lần thì có thể chạm hạn mức chứng
  chỉ trùng (5 mỗi tuần cho cùng một tập tên).

### 7.4 Diễn tập (D7)

**Pebble**: máy chủ ACME để thử, mã nguồn mở của Let's Encrypt. Image `ghcr.io/letsencrypt/pebble` và `pebble-challtestsrv`, chỉ dùng
trên máy viết code, không vào production. Lý do thêm: ACME staging chưa chạy được trên VPS trước khi cắt, vì 80/443 do Caddy Sunwin giữ.
Lead duyệt việc kéo hai image này.

Dựng một bản thu nhỏ trên máy viết code (`deploy/edge/rehearsal/`):
- Pebble và máy DNS thử trỏ các tên thử về cửa ngõ;
- "Caddy Sunwin cũ": Caddyfile của R1, có cổng, xin chứng chỉ từ Pebble;
- hai cửa cổng thật (`deploy/portal/Caddyfile`) và upstream giả in lại header nhận được;
- cửa ngõ chờ sẵn.

Chạy đúng các bước của mục 7.5 bằng chính các kịch bản sẽ chạy trên VPS (chép chứng chỉ, chờ cổng trống, deploy R2), với một vòng `curl`
mỗi 100 ms đo thời gian gián đoạn. Rồi chạy quay lui (mục 7.7), đo lần nữa.

→ verify khi diễn tập:
- đủ tên, mỗi tên trả đúng upstream;
- số serial chứng chỉ sau cắt = trước cắt (chép, không cấp lại);
- upstream giả nhận X-Forwarded-For = **chỉ** địa chỉ của máy `curl`, và X-Forwarded-Proto = `https`;
- thời gian gián đoạn cắt và quay lui, ghi vào nhật ký diễn tập.

Đột biến:
- bỏ một tên khỏi Caddyfile cửa ngõ ⇒ bài tập tên đỏ;
- bỏ `header_up X-Forwarded-For {client_ip}` ở một `reverse_proxy` của cửa Sunwin ⇒ phép kiểm địa chỉ đỏ (thấy địa chỉ cửa ngõ);
- bỏ `trusted_proxies` ở cửa Sunwin ⇒ phép Proto đỏ (upstream nhận `http`);
- chép 9 trên 10 thư mục chứng chỉ ⇒ phép so serial đỏ (Pebble cấp serial mới);
- cửa ngõ gọi `caddy:80` ⇒ bài tên trần đỏ.

**ACME staging sau cắt**: thêm tạm một site `edge-test.varder4.online` với issuer ACME staging của Let's Encrypt, `respond` một chữ. Thử
chứng tỏ cửa ngõ xin được chứng chỉ qua HTTP-01/TLS-ALPN mà không tốn hạn mức thật; xong thì gỡ site. Chỉ làm khi tên đó phân giải về VPS
(M15 ở mục 10).

### 7.5 Cắt (D8)

Chủ chọn lúc (Q4). Khuyên (b): một bản phát hành Sunwin chỉ-đổi-deploy **R2** = R1 + cửa Sunwin (mục 7.2), tag `sunwin-release-2`.
Không image nào đổi nhãn, nên rollout chỉ tạo lại container Caddy Sunwin. R2 chạy CI đủ ở commit của nó (bài kiến trúc và
`caddy-selftest.sh` của cây R2 phải đúng với cửa), không dùng `--without-ci`.

Chuẩn bị (trước ngày cắt):
1. D7 đã gộp main; diễn tập đạt.
2. `tools/vps.sh edge prepare`: checkout riêng `/home/deploy/edge/repo` ở main, khoá riêng `~/deploy-state/edge.lock`, rồi
   `docker compose -p edge create`. Lệnh này tạo volume và container nhưng không chạy. Docker chỉ bind cổng lúc container start, nên
   container tạo sẵn chưa giữ 80/443. `mem_limit` 4g có ngay từ lúc tạo (kiểm bằng `docker inspect --format '{{.HostConfig.Memory}}'`).
3. Biến `PLATFORM_SITE_SCHEME` (và biến mã băm của R1) có trong `.env` của Sunwin.

Ngày cắt:
1. D0: đo lại M1–M15, lưu làm mốc (`~/deploy-state/edge-cut-before.txt`).
2. `tools/vps.sh edge copy-certs` (mục 7.3) ⇒ in 10 tên và vân tay.
3. `tools/vps.sh edge start-when-free`: một vòng chạy nền trên VPS, `docker start edge-edge-1` mỗi 0,5 s cho tới khi được hoặc quá
   180 s; ghi `~/deploy-state/edge-start.log`.
4. `tools/vps.sh sunwin deploy sunwin-release-2`. Rollout tạo lại Caddy Sunwin không cổng ⇒ 80/443 trống ⇒ vòng ở bước 3 bật cửa ngõ.
   Rollout đi tiếp: reload Caddy, gamehost không đổi, `verify-revision.sh`, game-probe. Kiểm cuối của `vps.sh` gọi
   `https://varder4.online/health/version`, lúc này đã qua cửa ngõ.
5. Kiểm sau cắt (mục 7.6). Một phép đỏ ⇒ quay lui (mục 7.7).

Phương án (a): cắt cùng lần "cập nhật Sunwin" đầu tiên (D9). Tới lúc đó TLS của cổng vẫn ở Caddy Sunwin, và lần D9 gánh thêm rủi ro
cửa ngõ.

### 7.6 Kiểm sau cắt

- M1, M2: chỉ `edge-edge-1` publish 80/tcp, 443/tcp, 443/udp; `platform-caddy-1` không publish gì.
- M6: cửa ngõ phục vụ **đúng 10 tên**, trùng danh sách trước cắt. Cửa Sunwin phục vụ 6 tên Sunwin qua HTTP. Hai cửa cổng không đổi.
- M8 cho 10 tên: subject, issuer, notAfter **trùng mốc đo ở bước 1** (chép, không cấp lại).
- Từ ngoài VPS, 10 tên trả mã như mốc đo trước cắt: `/health/version` 200 ở tên gốc và hai tên cổng; `www.` 301 với `Location` bắt đầu
  bằng `https://` (khối `redir` ghi thẳng `https://`, nên phép này giữ cho khỏi lệch, không thay phép Proto ở diễn tập); `aesexy-vnc.`
  401 khi không có thông tin. `/health/version` của Sunwin = `API_TAG` của `f7abb04e`; của cổng = `API_TAG` đang chạy.
- **Địa chỉ người chơi tới host đúng**, hai phép:
  - không cần chủ: lead đăng nhập game Sunwin bằng `leadqa01` (có sẵn trên production) từ máy viết code, rồi đọc
    `SELECT l.ip FROM identity.login l JOIN identity.player p ON p.id = l.player_id WHERE p.username = 'leadqa01'
    ORDER BY l.created_at DESC LIMIT 1` trên database Sunwin. Cột `identity.login.ip` (`V003_identity.sql:125`) được ghi lúc đăng nhập
    (`backend/src/Platform.Infrastructure/Identity/PostgresIdentityService.cs:1023-1045`), từ `http.Connection.RemoteIpAddress` sau
    `UsePlatformForwardedHeaders` (`backend/src/Platform.Api/Identity/IdentityEndpoints.cs:264-265`; cổng đời B:
    `backend/src/Platform.Api/Dialects/SimmsJson/SimmsJsonRest.cs:347-348`). Phải là địa chỉ công khai của máy lead, không thuộc 10/8,
    172.16/12, 192.168/16. Ở cổng: cùng phép với một tài khoản của lead trên cổng đó nếu có;
  - phép thứ hai, khi chủ rảnh: chủ đăng nhập `admin.varder4.online` (TOTP), lead đọc
    `SELECT client_ip FROM backoffice.session ORDER BY created_at DESC LIMIT 1`; cùng điều kiện. Lặp ở `adminhitclub.` với database Hitclub.
- **Relay Live đi tiếp**: trên hai cổng, `game.live_relay_cursor.saved_at` mới trong vài giây; trên nguồn,
  `game.live_relay_consumer.last_seen_at` của sunwindreamer mới trong vòng 1 phút (`HUONG-DAN-DEPLOY.md` mục 12).
- Đối soát Sunwin và hai cổng sạch ở lượt kế.
- M13: mọi container không phải đích của lần cắt (tất cả trừ `platform-caddy-1`, `platform-migrator-1` và `edge-edge-1` mới) giữ nguyên
  StartedAt và RestartCount. Đây là phép "không chạm thứ ngoài phạm vi", thay cho phép so casino: daemon này không có container casino.

### 7.7 Quay lui

- **Ngay lúc cắt** (một phép mục 7.6 đỏ): dừng vòng chờ; `docker stop edge-edge-1`; `tools/vps.sh sunwin rollback sunwin-release-1`.
  Caddy Sunwin tạo lại với cổng và bốn khối cổng; chứng chỉ trong `platform_caddy_data` còn nguyên (đã chép, không chuyển).
- **Về sau**, quay lui Sunwin về một tag còn publish 80/443 (`sunwin-release-1`, `sunwin-prod-2026-12-15`): dừng cửa ngõ trước, vì tag đó
  giữ TLS của cả bốn tên cổng. `sunwin rollback` từ chối nếu cửa ngõ còn chạy (mục 6.1). Quay lui giữa các tag đã ở dạng cửa (R2 trở đi)
  không đụng cửa ngõ.
- Thời gian mỗi đường quay lui ghi từ lần diễn tập (mục 7.4).

## 8. D9 — Khung cho kế hoạch "cập nhật Sunwin lần đầu"

Kế hoạch riêng, viết khi chủ bảo "cập nhật Sunwin". Nó phải có ít nhất:
- commit của main được chọn; build `Sunwin.slnx`; chạy trọn bộ test dòng Sunwin và test platform;
- image `sunwin/*` dựng lần đầu (Dockerfile của dòng). `platform/*:f7abb04e` giữ làm đích quay lui;
- Sunwin chuyển sang bố cục `backend/sunwin/deploy/`: project compose vẫn `platform`, khoá volume giữ nguyên (cùng phép so
  `compose config` như mục 5);
- migration nền đang chờ trên database Sunwin (V585, V605, V606, V608, V609; `docs/cong/sunwin/README.md` mục 4.2), soát theo bảng
  đó; rồi migration mở luồng `sunwin`;
- đối soát đủ phép kiểm, sạch;
- quay lui về tag Sunwin cuối cùng (R2 nếu đã cắt, không thì `sunwin-prod-2026-12-15`), với ràng buộc cửa ngõ ở mục 7.7;
- nếu chủ chọn Q4(a): cắt cửa ngõ trong cùng lần.

## 9. Thứ tự, verify, đột biến

| Bước | Cần trước | Verify (hiện vật) | Đột biến |
|---|---|---|---|
| D0 | — | tệp đo đủ M1–M15, dòng cuối `=== END step D measurements` | — |
| D3 | C xong | `COUNT(*)` từng bảng lịch sử trên DB rỗng, DB kiểu production, bản sao đầy dòng; `PlatformFootprint` luồng thật; `LiveMigrationTests` ba luồng | luồng dòng sửa `ledger`; migrator sai dòng; DB đi trước ở luồng dòng |
| D4 | D3 | image hai dòng không lẫn mã dòng kia; nhãn đúng `--line`; golden xanh; snapshot SPA theo dòng | nhãn chéo dòng; bỏ platform khỏi đầu vào; tham chiếu chéo dòng; phạm vi CI sai; prune xoá image |
| D5 | D4 | so `compose config` cũ/mới; deploy Hitclub rồi Go88: `/health/version`, đối soát, game-probe, sha Caddyfile cửa, bảng lịch sử `hitclubgo88` = 1 | đổi khoá volume; dịch vụ thứ hai trên `platform-edge`; bỏ bí danh |
| D6 | C0 (mã có thể sớm nếu lead giao; R1 chờ chủ) | bài ssh giả của `tools/vps.sh`; R1 deploy: 10 tên, 401 ở `aesexy-vnc.`, cây sạch, M13, không mất image | tag không chú thích; nhánh cắt từ main HEAD có tag; cây bẩn; gate của main |
| D7 | D5, D6 (R1 đã chạy) | bài cửa ngõ trong repo; diễn tập Pebble đạt; thời gian gián đoạn đo được | thiếu tên; thiếu `header_up`; chép thiếu chứng chỉ; gọi `caddy` trần |
| D8 | D7, chủ trả lời Q4, Q7 | mục 7.6 đủ | đột biến đã làm ở D7 (không đột biến trên production) |
| D9 | chủ bảo | kế hoạch riêng | kế hoạch riêng |

Mỗi bước có chạm VPS (D5, D6/R1, D8) mở đầu bằng D0 và kết thúc bằng so M13.

## 10. Số đo VPS

Lead chạy, chỉ đọc, bằng người dùng deploy:

```
ssh varder4-deploy 'bash -s' < do-vps-buoc-d.sh > do-vps-buoc-d.out 2>&1
```

Không in biến môi trường, khoá hay `docker inspect` đầy đủ: chỉ các trường ghi trong `--format`. Mọi lệnh `docker` đọc `/dev/null`,
để `bash -s` không mất phần sau của kịch bản. Dòng cuối phải là `=== END step D measurements`.

| # | Đo gì | Lệnh (rút gọn) |
|---|---|---|
| M1 | ai nghe 80/443 tcp+udp | `ss -Hltnu '( sport = :80 or sport = :443 )'` |
| M2 | cổng publish theo container | `docker ps --format '{{.Names}}\t{{.Ports}}'` |
| M3 | container theo project (rỗng = chạy tay) | `docker ps -a --format '{{.Label "com.docker.compose.project"}}\t{{.Names}}\t{{.Image}}\t{{.Status}}'` |
| M4 | mạng, nhãn project; thành viên `platform-edge`, `platform_backend` | `docker network ls --format …`; `docker network inspect <mạng> --format '{{range .Containers}}{{.Name}} {{end}}'` |
| M5 | bí danh trên `platform-edge` | `docker inspect <c> --format` lấy `Aliases`, `DNSNames` của đúng mạng đó |
| M6 | cấu hình Caddy đang nạp: server, listen, host | `docker exec <caddy> wget -qO- http://127.0.0.1:2019/config/apps/http/servers` rồi lọc bằng `python3` |
| M7 | thư mục chứng chỉ và ACME (chỉ tên) | `docker exec <caddy> sh -c 'ls -1 /data/caddy/certificates/*/; ls -1 /data/caddy/acme/'` |
| M8 | chứng chỉ phục vụ cho **10 tên** | `openssl s_client -connect 127.0.0.1:443 -servername <tên> \| openssl x509 -noout -subject -issuer -enddate` |
| M9 | RAM máy và từng container | `free -m`; `docker stats --no-stream --format '{{.Name}}\t{{.MemUsage}}'` |
| M10 | đĩa, image theo repo, tổng của Docker | `df -h /`; `docker image ls --format …`; `docker system df` |
| M11 | commit, tag, mount của từng Caddy | `production.commit`; `git -C /opt/platform rev-parse HEAD`, `describe --tags --exact-match`; `docker inspect --format` lấy image, StartedAt, Memory, Mounts |
| M12 | bản Docker và Compose | `docker version --format '{{.Server.Version}}'`; `docker compose version --short` |
| M13 | mốc mọi container | `docker inspect <c> --format '{{.Name}} {{.State.StartedAt}} {{.RestartCount}}'` |
| M14 | cây `/opt/platform` (chỉ tên tệp) | `git -C /opt/platform status --porcelain` |
| M15 | tên thử ACME phân giải về VPS | `getent hosts edge-test.varder4.online` |

M14 và M15 là phần thêm so với lần đo 16/12. Sau D8, M6 và M7 đọc thêm `edge-edge-1`. Kịch bản đầy đủ của lần 16/12 nằm ở tin nhắn gửi
lead gốc; ai viết lại thì giữ đúng các trường trên.

## 11. Ước lượng

| Bước | Ngày làm việc |
|---|---|
| D3 | 2 |
| D4 | 2,5 (CI theo phạm vi và SPA theo dòng chiếm phần lớn) |
| D5 | 2–2,5 (compose đứng riêng, `portal-guard.py` kiểm trạng thái sống, công cụ lead) |
| D6 + R1 | 1,5 |
| D7 | 2 (cửa ngõ, cửa Sunwin, diễn tập Pebble) |
| D8 | 0,5 (cắt, kiểm), theo lịch chủ |
| Tổng | ~10–11 ngày, khoảng 1,5–2 tuần, không tính D9 |

`KE-HOACH-TAI-CAU-TRUC.md` ghi D ~1 tuần. Phần cộng thêm: compose cổng đứng riêng, CI theo phạm vi, cửa ngõ và diễn tập. Phần đã sang
C0 (host dòng, phương ngữ, bài giới hạn tần suất) không tính ở đây.

## 12. Rủi ro

| Rủi ro | Chặn bằng |
|---|---|
| Lúc cắt, cửa ngõ không giữ được cổng ⇒ mọi tên chết | vòng chờ có hạn 180 s; quay lui đã diễn tập và đo giờ (mục 7.7) |
| Địa chỉ người chơi tới host là địa chỉ cửa ngõ ⇒ giới hạn tần suất dồn một ô, nhật ký đăng nhập sai | `header_up` ở mọi `reverse_proxy`; phép kiểm `identity.login.ip` (leadqa01) và `backoffice.session.client_ip`; đột biến ở diễn tập |
| Cửa Sunwin không tin cửa ngõ ⇒ X-Forwarded-Proto thành `http` | `trusted_proxies` ở cửa Sunwin; phép Proto và đột biến ở diễn tập |
| Chứng chỉ bị cấp lại lúc cắt | chép ngay trước khi cắt; so notAfter và vân tay; hạn mức đủ cho một lần cấp lại |
| Cửa ngõ là điểm hỏng duy nhất mới | như Caddy Sunwin hôm nay; `restart: unless-stopped`, `mem_limit` 4g |
| Mỗi socket tốn bộ nhớ Caddy hai lần (cửa ngõ + cửa Sunwin). Tổng trần hai Caddy 8g vượt RAM còn trống (7,8 GB) | chỉ chạm khi có ~25.000 socket (số đo P4); sandbox không có tải đó; hôm nay Caddy Sunwin dùng 29 MiB |
| Quay lui Sunwin về tag còn publish 80/443 khi cửa ngõ chạy ⇒ Caddy Sunwin không lên | `sunwin rollback` từ chối; thứ tự ở mục 7.7 |
| Tên `caddy` trên `platform-edge` trả lời ba container | bí danh rõ; bài tên trần |
| Lệch khoá volume khi viết compose cổng đứng riêng ⇒ database mới rỗng | phép so `compose config`; đột biến |
| Image theo dòng làm số image tăng; đĩa 77% | không xoá image nào; báo chủ khi > 90%; D9 thêm một bộ `sunwin/*` (~1,4 GB) |
| `deploy.sh` của `f7abb04e` tự xoá image `platform/*` cũ (mục 2.3), lệch luật chủ; image cũ của cổng (đích quay lui của cổng) sẽ mất | commit R1 đổi bước đó thành chỉ báo, nên R1 và R2 không xoá gì; R1 so danh sách image trước/sau |
| Cây `/opt/platform` bẩn lại do sửa tay | `sunwin deploy` từ chối cây bẩn; mọi khối Caddy ở repo |
| `tools/sunwin_frozen.py` báo ở D5, D7 vì chạm tệp gác | lead hỏi chủ khi gộp; chủ đã duyệt hướng (mục 8 #4, #5 của kế hoạch tái cấu trúc) |
| Chạy thử dùng image mới (Pebble) | chỉ trên máy viết code; lead duyệt |

## 13. Quyết định và câu hỏi

### 13.1 Lead gốc đã chốt (16/12)

| # | Câu | Chốt |
|---|---|---|
| Q1 | Host dòng tạo ở đâu | C0, bước đầu của C; bảng ranh giới mục 1.3. Điều kiện vào D: C xong |
| Q2 | Tên dll host dòng | (a) giữ AssemblyName `Platform.*`; 67 tệp giữ nguyên; kèm bài không trùng AssemblyName (C0) |
| Q3 | Phương án cửa ngõ | E1. `livestream.`, `aesexy.`, `aesexy-vnc.` ở lại cửa Sunwin, chạy HTTP như các tên khác |
| Q5 | Tên image | `sunwin/*` + `hitclubgo88/*`; `platform/*` là đích quay lui |
| Q6 | Tên luồng | `sunwin`, `hitclubgo88` (bảng `__EFMigrationsHistory_sunwin`, `__EFMigrationsHistory_hitclubgo88`) |
| Q8 | Công cụ lead cổng | đưa vào repo ở D5; lead soát bí mật; `H:\lead-cong-tools` chỉ còn con trỏ |
| P1 | Tag Sunwin ngoài main | hợp lệ khi commit nằm trên main, hoặc `git merge-base <commit> origin/main` bằng đúng commit của một tag `sunwin-*` có chú thích (mục 6.1). "Hậu duệ của một tag" bị bác: quá lỏng |
| P2 | Bước dọn image trong `deploy.sh` Sunwin | commit R1 đổi thành chỉ báo; D4 làm tương tự trên main; R1 kiểm danh sách image trước/sau (mục 6.3) |
| P3 | Làm D6, R1 sớm | không mặc định. Mã D6 làm sớm nếu lead giao riêng; R1 chờ chủ |
| P4 | `mem_limit` cửa ngõ | 4g, như Caddy Sunwin hôm nay (số đo P4); là trần, không phải phần giữ chỗ |

### 13.2 Chờ chủ dự án (lead hỏi)

- **Q4 — hai lần deploy Sunwin chỉ-đổi-deploy, và cắt cửa ngõ khi nào.** Chủ duyệt **cả R1** (hai khối aesexy vào repo, bước dọn image
  thành chỉ báo; mục 6.3) **lẫn R2** (cửa Sunwin, cắt 80/443; mục 7.5). (b, khuyên) cắt bằng R2, tách rủi ro khỏi lần cập nhật mã;
  (a) cắt cùng lần "cập nhật Sunwin" đầu tiên (D9).
- **Q7 — chứng chỉ.** (khuyên) chép sang cửa ngõ (mục 7.3); hoặc cấp lại lúc cắt.

## 14. Tài liệu phải sửa khi làm

Mỗi bước sửa tài liệu của nó trong cùng commit, rồi ghi `docs/NHAT-KY.md`.

| Bước | Tài liệu |
|---|---|
| D3 | `KE-HOACH-TAI-CAU-TRUC.md` mục 2.5 (tên luồng, migration mở luồng); `VAN-HANH.md` §5 (dòng log luồng dòng); `THUAT-NGU.md` nếu có khái niệm mới |
| D4 | `VAN-HANH.md` §6 (tên image); `KE-HOACH-TAI-CAU-TRUC.md` mục 2.6 (CI theo phạm vi) |
| D5 | `VAN-HANH.md` §4, §6; `HUONG-DAN-DEPLOY.md` mục 14; `cong/KE-HOACH-HITCLUB-GO88.md` mục 3.5; con trỏ trong `H:\lead-cong-tools` |
| D6 | `VAN-HANH.md` §5 (`sunwin deploy`, `sunwin rollback`); `HUONG-DAN-DEPLOY.md` mục 4, 10; `docs/cong/sunwin/README.md` mục 4 |
| D7–D8 | `VAN-HANH.md` §4, §6 (cửa ngõ, checkout `/home/deploy/edge/repo`); `HUONG-DAN-DEPLOY.md` mục 2 (tạo `platform-edge`), 14; `deploy/live-monitor/README.md` (khối ở cửa Sunwin, HTTP); `KE-HOACH-TAI-CAU-TRUC.md` mục 2.6; `THUAT-NGU.md`: cửa ngõ, cửa Sunwin |
