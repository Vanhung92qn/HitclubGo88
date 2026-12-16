# Hướng dẫn Deploy — Hệ thống game (backend + client)

> Viết cho đội dev nhận bàn giao. Mục tiêu: **dựng và chạy được hệ thống trên một VPS**, không đi sâu kiến trúc.
> Muốn hiểu sâu từng phần: xem `docs/` (mục 11). Cập nhật lần cuối: **29/11/2026**.
>
> 🔴 **Từ 16/12/2026 (chủ dự án tách repo):** repo này chỉ deploy hai cổng Hitclub và Go88, bằng `tools/vps.sh portal <hitclub|go88> …`.
> Mọi lệnh lái stack Sunwin (`deploy`, `rollback`, `switch`, `client…`, `stage…`) bị từ chối; Sunwin deploy từ repo Sunwin. Repo trần trên
> VPS của repo này là `/srv/git/hitclubgo88.git` (remote `vps`). Cổng 80/443 và chứng chỉ do Caddy cửa trước riêng giữ (`C:\Edge`, `/opt/edge`),
> stack đó tạo mạng `platform-edge` nên chạy trước. Các mục dưới nói về stack Sunwin là lịch sử của repo gốc.

---

## 0. Hệ thống gồm gì

- **Backend** (.NET 10, thư mục `backend/`): các dịch vụ chạy bằng Docker — `api`, `gamehost` (hai màu blue/green), `worker`, `migrator`,
  `admin` — cùng **PostgreSQL 18** và **Caddy** (reverse proxy + TLS tự động). Tất cả gói trong `deploy/compose.yml`.
- **Client** (Cocos Creator 3.6.3, thư mục `Client/`): build ra `web-mobile`, phục vụ như file tĩnh qua Caddy. Đây là repo riêng.
- **Admin** (trang quản trị): SPA nằm trong backend, đóng vào image `admin`, phục vụ ở `admin.<tên-miền>`.
- **Việc nền trong `worker`**: đối soát sổ cái (lượt đầu 2 phút sau khi `worker` lên, rồi nghỉ 5 phút sau mỗi lượt), nén sổ cái P7b lúc 04:30 VN, dọn dữ liệu không tiền lúc 05:15 VN, đọc feed game
  Live, bot Telegram xác minh SĐT, nhặt số đo máy chủ.
- **Việc nền trên máy VPS** (crontab của user `deploy`, mục 8): bảo trì mỗi đêm và đo máy chủ mỗi phút.
- **Điều khiển deploy** từ **máy dev** (Git Bash) bằng `tools/vps.sh`. Lệnh này đẩy commit lên VPS; VPS tự **build image + chạy migration
  + đổi màu gamehost** (blue/green, không rớt kết nối), rồi tự kiểm site chạy đúng phiên bản và mọi game đang chạy.

```
  Máy dev (Git Bash)                         VPS Ubuntu + Docker
  ──────────────────                         ───────────────────
  git push ──────────────► /srv/git/platform.git (repo trần)
  tools/vps.sh deploy ───► ssh ──► /opt/platform (checkout) ──► deploy/scripts/deploy.sh
                                              │  build image (migrator/api/worker/admin/gamehost)
                                              │  migrator chạy migration DB
                                              │  blue/green gamehost
                                              │  game-probe: mọi game có công tắc đang chạy
                                              └► Caddy phục vụ client + /api + /ws + admin.<domain>
```

---

## 1. Cần chuẩn bị gì

### VPS
- **Ubuntu 24.04**, tham chiếu: 8 vCPU / 15 GiB RAM / ~90 GB đĩa (tối thiểu nên 4 vCPU / 8 GiB).
- **Một tên miền** + DNS **wildcard** `*.<tên-miền>` → IP VPS. Cần wildcard vì có `admin.<tên-miền>` và để cấp chứng chỉ TLS tự động.
- Mở cổng **22, 80, 443** (script `firewall.sh` lo — xem mục 2).
- Đĩa: build cache của Docker lớn dần theo số lần deploy (cỡ 30–40 GB sau một tháng dev). Trang **Hệ thống › Bảo trì** báo ổ đĩa (mục 9).

### Máy điều khiển deploy (máy dev)
- **Git Bash** (bash ≥ 5), `git`, `openssl`, **Python 3** (gọi bằng lệnh `python`), `ssh`.
- **Không cần Docker trên máy dev** — mọi image build **trên VPS**.
- Khoá SSH tới VPS. Khai **hai alias** trong `~/.ssh/config`:

  ```
  Host varder4                 # root — chỉ việc hệ thống
      HostName <IP-VPS-của-bạn>
      User root
      IdentityFile ~/.ssh/<khoá-riêng>

  Host varder4-deploy          # user 'deploy' — mọi việc triển khai
      HostName <IP-VPS-của-bạn>
      User deploy
      IdentityFile ~/.ssh/<khoá-riêng>
  ```
  🔴 **Giữ nguyên tên alias `varder4` và `varder4-deploy`** — các script gọi theo đúng tên này. Chỉ đổi `HostName`/`IdentityFile` sang VPS của bạn.

---

## 2. Dựng VPS lần đầu (bootstrap)

Mọi script ở `deploy/scripts/`. Chạy theo thứ tự (chi tiết đã kiểm thực tế: `docs/VAN-HANH.md` mục 1–4):

1. **Cài nền** (chạy bằng `root`): copy khoá công khai của user `deploy` lên VPS rồi:
   ```bash
   ssh root@<IP-VPS> 'bash -s' < deploy/scripts/bootstrap-vps.sh  <đường-dẫn-khoá-công-khai-deploy>
   ```
   Script này **idempotent**: cài Docker Engine + Compose plugin, tạo user `deploy` (thuộc nhóm `docker`, không sudo), swap, repo trần
   `/srv/git/platform.git`, giới hạn log container.

2. **Siết SSH + tường lửa**:
   ```bash
   ssh varder4 'bash -s' < deploy/scripts/harden-ssh.sh    # tắt đăng nhập mật khẩu, tự xác nhận bằng sshd -T
   ssh varder4 'bash -s' < deploy/scripts/firewall.sh      # ufw: chỉ 22/80/443
   ```
   🔴 Cổng do Docker publish **đi xuyên qua ufw** — quy tắc: trong `deploy/compose.yml` **chỉ `caddy`** được có `ports:`.

3. **Khai báo remote `vps`** trên máy dev (trỏ về repo trần):
   ```bash
   cd <thư-mục-repo>
   git remote add vps varder4-deploy:/srv/git/platform.git   # nếu chưa có
   ```

4. **Tạo bí mật** `/opt/platform-env/.env` (xem mục 3).

5. 🔴 **Khởi tạo kho client — BẮT BUỘC** (chạy bằng **root**): `ssh varder4 'bash -s' < deploy/scripts/client-store-init.sh`
   (tạo `/srv/client`). `deploy/compose.yml` từ chối khởi động Caddy khi thiếu thư mục này.

6. 🔴 **VPS mới: phát hành client TRƯỚC lần deploy đầu** (mục 7, `--without-staging`).
   - Cổng deploy (`deploy/scripts/stage-gate.sh`) đòi `/srv/client/current` là một bản phát hành. Kiểm này đứng **trước** chính sách lab, nên
     `--without-staging --without-ci` cũng không bỏ qua được.
   - Ngược lại, `tools/client_release.py` cho phát hành khi production chưa chạy commit nào (`"none needed: production runs no server yet"`).
   - Thứ tự đúng: kho client → build + phát hành client → deploy backend. (Đã gặp thật khi dựng lại VPS 2026-10-25.)

7. **Sau lần deploy đầu**: cài hai dòng cron (mục 8) và tạo admin (mục 6).

---

## 3. Bí mật & cấu hình

Bí mật nằm ở **`/opt/platform-env/.env`** trên VPS (quyền `600`, chủ `deploy`). Mẫu các biến bắt buộc:
[`deploy/.env.example`](../deploy/.env.example).

🔴 **KHÔNG BAO GIỜ commit `.env`. Sinh giá trị NGAY trên VPS, không để rời máy, không in ra màn hình hay log.**

### Bắt buộc — tự sinh trên VPS (deploy sẽ dừng nếu thiếu)

| Biến | Là gì | Tạo |
|---|---|---|
| `POSTGRES_PASSWORD` | mật khẩu superuser PostgreSQL | `openssl rand -hex 32` |
| `PLATFORM_APP_PASSWORD` | mật khẩu role `platform_app` (api/gamehost/worker dùng) | `openssl rand -hex 32` |
| `PLATFORM_BACKOFFICE_PASSWORD` | mật khẩu role `backoffice_app` (admin dùng) | `openssl rand -hex 32` |
| `ADMIN_TOTP_KEY` | khoá mã hoá TOTP (2FA) của admin | `openssl rand -hex 32` |

Ví dụ tạo `.env` trên VPS:
```bash
ssh varder4-deploy
sudo install -d -o deploy -g deploy -m 700 /opt/platform-env
umask 177
cat > /opt/platform-env/.env <<EOF
POSTGRES_PASSWORD=$(openssl rand -hex 32)
PLATFORM_APP_PASSWORD=$(openssl rand -hex 32)
PLATFORM_BACKOFFICE_PASSWORD=$(openssl rand -hex 32)
ADMIN_TOTP_KEY=$(openssl rand -hex 32)
EOF
```
> Compose khai triển `$…` bên trong giá trị `.env`: nếu giá trị có ký tự `$`, hãy để trong nháy đơn hoặc mã hoá base64. (Giá trị từ
> `openssl rand -hex` chỉ có 0-9a-f nên an toàn.)

### Tuỳ chọn — khoá phụ (thiếu thì tính năng đó đóng, hệ thống vẫn chạy)

| Biến | Là gì | Tạo |
|---|---|---|
| `TELEGRAM_BOT_KEY` | khoá bọc token bot Telegram xác minh SĐT. Token bot **không** nằm trong `.env`: dán ở trang admin (mục 6). Thiếu khoá ⇒ tính năng SĐT đóng | `printf 'TELEGRAM_BOT_KEY=%s\n' "$(openssl rand -hex 32)" >> /opt/platform-env/.env` |
| `LIVE_MONITOR_DB_PASSWORD` | mật khẩu vai DB chỉ-đọc `live_monitor_reader` cho dashboard theo dõi feed Live. Thiếu ⇒ vai không đăng nhập được | `openssl rand -hex 32` |
| `LIVE_RELAY_URL`, `LIVE_RELAY_KEY` | **chỉ server nhận Live** (mục 12): tên miền của server nguồn và khoá nguồn cấp cho server này. Không đặt trên server nguồn | khoá: `live-relay-key add <tên>` trên nguồn (mục 12.1) |

### Tuỳ chọn — cờ tính năng (`true` / `false`, mặc định `false`)

| Biến | Bật cái gì | Production hiện tại |
|---|---|---|
| `LEDGER_COMPACTION_SCHEDULE_ENABLED` | lịch nén sổ cái P7b 04:30 VN (giữ 30 ngày chi tiết, `docs/VAN-HANH.md` §18) | `true` |
| `DATA_RETENTION_SCHEDULE_ENABLED` | lịch dọn dữ liệu không tiền 05:15 VN (chat, gương ván Live, số đo máy chủ…) | `true` |
| `SICBO_BOTS_ENABLED` | bot ở bàn Sicbo | `true` |
| `LIVE_ENABLED` | lớp game Live (feed Dealer trong worker) | `true` |
| `LIVE_SUNWIN_ENABLED` | feed Sunwin (một bên duy nhất giữ socket seed) | `true` |
| `LIVE_VIDEO_ENABLED` | bộ cấp vé video cho game Live | `true` |

Đổi cờ: sửa `.env`, rồi tạo lại đúng dịch vụ đọc nó (thường là `worker`), hoặc deploy lại.

### Tooling tự đặt — ĐỪNG điền tay
Các biến `*_TAG` (`MIGRATOR_TAG`, `API_TAG`, `ADMIN_TAG`, `WORKER_TAG`, `GAMEHOST_BLUE_TAG`, `GAMEHOST_GREEN_TAG`) là nhãn image, **do mỗi
lần deploy tự tính và đặt** (`tools/service_tags.py`). Không thêm vào `.env`.

### Đổi tên miền (bắt buộc nếu không dùng varder4.online)
- `deploy/compose.yml`:
  - `Platform__PublicOrigin: "https://varder4.online"` — trong khối cấu hình chung đầu tệp, mọi dịch vụ đọc;
  - `PLATFORM_SITE_HOST: "varder4.online"` — của Caddy, phải trùng host của `Platform__PublicOrigin`.
- `tools/vps.sh`: bước tự kiểm cuối (`curl https://varder4.online/health/version`) và url mặc định của các lệnh `e2e*`. Không đổi thì bước
  kiểm báo sai.

### Cổng của stack (`Platform__Portal`)
- `deploy/compose.yml` ghi cổng MỘT lần ở đầu tệp: `x-portal: &portal "sunwin"`. Các dịch vụ app (khối cấu hình chung) và migrator cùng
  đọc nó qua `Platform__Portal`. Không đặt thì là `sunwin`. Stack của một cổng khác đặt cổng của nó, bằng tên, trong
  `deploy/compose.portal.yml` (mục 14).
- Database mang dấu cổng (bảng `platform.portal`, V570). Migration V570 đóng dấu ngay trong giao dịch tạo bảng, bằng cổng của migrator.
  Database có từ trước khi có cổng là của `sunwin`. Dấu không sửa, không xoá, không truncate được, kể cả bằng vai chủ.
- Tiến trình mang cổng khác dấu thì dừng trước khi ghi gì. Dòng lỗi bắt đầu bằng `Refusing the database`:
  - migrator: trước khi migrate, mã thoát 78;
  - mỗi host (api, gamehost, worker, admin): không khởi động (log Critical). Docker khởi động lại thì nó lại từ chối. Database chưa lên
    thì host chờ tối đa 30 giây rồi mới dừng;
  - mỗi lệnh worker (`docker exec … Platform.Worker.dll <lệnh>`), lệnh tạo admin đầu tiên, lệnh `seed` của LoadGen: trước khi chạy, mã
    thoát 78. Không đọc được dấu (database không trả lời) cũng là từ chối.
- Database mới mà lần migrate đầu dừng trước V570: chỉ migrator `sunwin` nhận nó. Cổng khác thì xoá database đó (chưa có gì) rồi chạy
  lại.

---

## 4. Deploy

Từ **máy dev**, trong thư mục repo, nhánh **`main`**, **cây làm việc sạch**:

```bash
# Chế độ LAB (chính sách hiện tại của chủ dự án — một mình test trên production):
bash tools/vps.sh deploy --without-staging --without-ci

# Chế độ CHUẨN (có cổng staging + CI — khuyến nghị khi đã có đội dev & người chơi thật):
bash tools/vps.sh deploy
```

🔴 **"Sạch" tính cả tệp chưa theo dõi** (`git status --porcelain` phải rỗng). Có tệp riêng chưa commit thì cất tạm rồi lấy lại:
```bash
git stash push --include-untracked -q -- <các-tệp>
bash tools/vps.sh deploy --without-staging --without-ci
git stash pop
```

Một lần `deploy` sẽ:
1. đẩy commit;
2. VPS build lại **chỉ** image có nội dung thay đổi;
3. `migrator` chạy migration DB (nhường khi vướng khoá, thử lại tối đa ~90 s);
4. `gamehost` đổi màu blue/green (drain êm, không rớt socket);
5. tự kiểm qua TLS rằng site chạy đúng revision vừa deploy;
6. **game-probe**: mọi game có công tắc phải có driver và đang ra ván, hoặc dừng có chủ đích. Bàn Live được chờ theo nhịp thật của bàn
   đó. Ngay sau khi worker khởi động lại, game Live được chờ thêm tới 240 s. Cả bước có trần khoảng 6 phút.

Lưu ý:
- `--without-staging --without-ci` = **chế độ lab**: bỏ cả staging lẫn CI. Khi đụng **lõi tiền/sổ cái/cược/quyết toán/migration/bảo mật**
  thì nên chạy test trước (`bash tools/vps.sh test`).
- Chế độ chuẩn cần dựng **staging stack** và có **CI PASS** — xem `docs/VAN-HANH.md` mục 12.
- Chỉ deploy từ nhánh `main`. Deploy/rollback **không chạy khi backup đang chạy** (tự từ chối, chạy lại sau).
- 🔴 **Tránh deploy 04:00–05:30 giờ VN** (21:00–22:30 UTC): bảo trì 04:00, nén sổ cái 04:30, dọn dữ liệu 05:15. Migration đụng hàm nén
  phải nhường lượt nén đang chạy và có thể hết thời gian chờ.
- **Mã thoát khác 0 sau bước 5** nghĩa là stack đã lên bản mới, chỉ bước kiểm báo vấn đề. Đọc dòng `game-probe: FAIL …`, rồi xem lại game đó:
  `ssh varder4-deploy "docker exec platform-worker-1 dotnet Platform.Worker.dll game-status <gid>"`.

---

## 5. Kiểm tra sau deploy

```bash
bash tools/vps.sh ps          # màu gamehost đang phục vụ + mọi container của stack
```
- Dòng cuối của deploy: `ok: platform-<dịch vụ>-1 runs <commit>` cho từng dịch vụ, và `game-probe: PASS …`.
- **Đối soát sổ cái** (bất biến tiền không được vỡ). Worker tự chạy mỗi 5 phút; chạy tay:
  ```bash
  ssh varder4-deploy "docker exec platform-worker-1 dotnet Platform.Worker.dll reconcile"
  ```
- **Trang admin Hệ thống › Bảo trì**: ổ đĩa, cỡ DB, lượt nén / dọn / đối soát gần nhất. Thẻ đỏ hay vàng là có việc cần xem (mục 9).
- **Trang admin Hệ thống › Máy chủ**: CPU, RAM, swap, tải, mạng, đĩa, từng container, tiến trình tốn nhất — mỗi phút một mẫu.
- **Log**:
  ```bash
  ssh varder4-deploy "docker logs platform-api-1 --tail 100"
  ```

---

## 6. Lần đầu sau deploy: admin, bot Telegram, mở game

1. **Tạo admin đầu tiên** (in ra `otpauth://` một lần để quét vào app Authenticator):
   ```bash
   printf '<mật-khẩu>\n' | ssh varder4-deploy \
     "docker exec -i platform-admin-1 dotnet Platform.Admin.dll --bootstrap-admin <user> '<Tên hiển thị>'" > otpauth.txt
   ```
   (`<user>` theo `^[a-z0-9_]{3,32}$`.) Đăng nhập admin ở `https://admin.<tên-miền>/`.

2. **Bot Telegram xác minh SĐT** (cần `TELEGRAM_BOT_KEY`, mục 3): vào Hệ thống › **Bot Telegram**.
   - Dán token từ @BotFather, bấm Lưu.
   - Đợi trạng thái chuyển sang `@tên_bot`, rồi bật công tắc.
   - Chi tiết: `docs/VAN-HANH.md`, mục "Bot Telegram xác minh SĐT".

3. **Mở game / tạo tài khoản**: qua trang admin, hoặc lệnh `worker` — xem `docs/VAN-HANH.md` mục 15 (công tắc game) và mục 17 (tạo tài
   khoản khi đăng ký đóng, cần cờ `--owner-account`).

---

## 7. Phát hành client

1. **Build** trong Cocos Creator (project `Client/`), hoặc chạy `Client/tools/build-web.ps1` → ra `Client/build/web-mobile/`.
2. **Phát hành**:
   ```bash
   # Chế độ lab (lời chủ dự án thay cho PASS staging — ghi lại trên VPS):
   bash tools/vps.sh client [thư-mục-build] --without-staging --by <tên> --note "<lý do>"

   # Chế độ chuẩn (cần release đã qua staging cùng commit production đang chạy):
   bash tools/vps.sh client [thư-mục-build]
   ```
   Mặc định `thư-mục-build` = `C:/SourceCode/Client/build/web-mobile`.
3. Xem / quay lui: `bash tools/vps.sh client-status`, `bash tools/vps.sh client-rollback`.
4. Phát hành client **không** deploy backend, và ngược lại. Bản vá client nào cần server mới thì deploy server trước, client sau.

> Backend client cắm ở `Client/_TAI_LIEU/lop-client/build-templates/web-mobile/endpoints.json` — client đã bứng sạch URL cứng về một tệp
> cấu hình duy nhất. Mỗi bản vá client ghi ở `docs/VA-CLIENT.md`.

---

## 8. Việc định kỳ trên VPS

### Crontab của user `deploy` (cài một lần, sau lần deploy đầu)

```bash
ssh varder4-deploy 'crontab -e'
```
```
0 21 * * * cd /opt/platform && bash deploy/scripts/maintenance.sh platform >> /home/deploy/deploy-state/maintenance.log 2>&1
* * * * * cd /opt/platform && python3 deploy/scripts/host-sample.py >> /home/deploy/deploy-state/host-sample.log 2>&1
```
- Đồng hồ VPS là UTC: `0 21 * * *` = **04:00 giờ VN**.
- **`maintenance.sh`** (mỗi đêm):
  - đo ổ đĩa, Docker (ảnh, volume, build cache) và cỡ DB, ghi một dòng vào `report.host_check`;
  - chỉ xoá container **có nhãn `platform.scratch=1`**, đã dừng quá 7 ngày, tối đa 10 mỗi đêm;
  - **không** xoá build cache, không xoá ảnh;
  - deploy đang giữ khoá thì bỏ đêm đó.
  - Chạy thử không xoá gì: `bash deploy/scripts/maintenance.sh platform --dry-run`.
- **`host-sample.py`** (mỗi phút):
  - đo CPU / RAM / container / tiến trình (chỉ tên tiến trình, không dòng lệnh), ghi tệp vào `~/deploy-state/host-sample/`;
  - worker đọc thư mục đó (chỉ đọc) rồi ghi vào DB, giữ 7 ngày;
  - dùng khoá riêng, không chặn deploy.
  - Đo tay không ghi gì: `python3 /opt/platform/deploy/scripts/host-sample.py --print`.
- Tắt: xoá dòng tương ứng trong crontab. Chi tiết: `docs/VAN-HANH.md`, mục "Bảo trì định kỳ của VPS" và "Theo dõi máy chủ".

### Lịch trong `worker` (không cần cài gì)

| Việc | Khi nào | Cờ | Xem kết quả |
|---|---|---|---|
| Đối soát sổ cái | 2 phút sau khi `worker` lên; rồi nghỉ 5 phút sau mỗi lượt | luôn bật | `report.reconcile_run`, trang Bảo trì |
| Nén sổ cái P7b (giữ 30 ngày chi tiết, tổng hợp giữ mãi) | 04:30 VN | `LEDGER_COMPACTION_SCHEDULE_ENABLED` | `report.compaction_attempt`, trang Bảo trì |
| Dọn dữ liệu không tiền | 05:15 VN | `DATA_RETENTION_SCHEDULE_ENABLED` | `report.retention_run`, trang Bảo trì |

### Sao lưu (chạy tay)

```bash
ssh varder4-deploy 'bash /opt/platform/deploy/scripts/backup.sh'
ssh varder4-deploy 'cd ~/backups && ls -t | head -4 && sha256sum -c "$(ls -t *.dump.sha256 | head -1)"'   # kiểm bản mới nhất
```
Nên sao lưu trước mọi việc có thể xoá dữ liệu trên prod. Diễn tập khôi phục: `docs/VAN-HANH.md` mục 8.

---

## 9. Đọc trang Bảo trì

Trang **Hệ thống › Bảo trì** gom các tín hiệu vận hành. Ngưỡng chính:

| Thẻ | Vàng | Đỏ |
|---|---|---|
| Ổ đĩa (trừ build cache lấy lại được) | > 70 % | > 85 %, hoặc ổ thật > 90 % |
| Báo cáo máy (`maintenance.sh`) | — | không có báo cáo nào trong 26 giờ |
| Nén sổ cái | chỉ nén được một phần | nén một phần hai lần thật liền nhau, không có lần nén thật trong 26 giờ, lượt chết giữa chừng, sổ không sạch |
| Đối soát | — | sổ không khớp, hoặc không có lượt nào trong 25 phút |
| Dọn dữ liệu | có lỗi, hoặc không có lượt trong 26 giờ | — |
| CSDL | tăng > 500 MB/ngày | — |

Ổ đầy vì build cache: dọn bằng `docker builder prune` trên VPS (cần chủ dự án đồng ý — cache giúp build nhanh trong lúc còn dev).

---

## 10. Quay lui (rollback)

```bash
bash tools/vps.sh rollback <commit cũ của main>   # production về commit cũ; nhánh main giữ nguyên
bash tools/vps.sh switch                           # khởi động lại gamehost sang màu nhàn rỗi, cùng tag, không rớt socket
bash tools/vps.sh client-rollback                  # client về bản phát hành trước
```
Giới hạn của `rollback`:
- Nó đi qua cùng cổng như deploy, kể cả đòi PASS staging của commit đích; không có `--without-staging` cho rollback.
- Nó **bị từ chối** nếu DB production đã áp migration mà commit đích không biết ("refused: production's database has applied
  migration(s) commit … does not know"). Migration không bao giờ được lùi.
- Vì vậy, khi một game có vấn đề, dùng **công tắc game** (`docs/VAN-HANH.md` mục 15: `game-switch <id> close --by …`), không lùi
  phiên bản. Lỗi code thì sửa tiến: vá trên `main` rồi deploy.

---

## 11. Đọc thêm (trong `docs/`)

| Tệp | Nội dung |
|---|---|
| `README.md` | **Bản đồ tài liệu + trạng thái dự án** (cửa vào). |
| `VAN-HANH.md` | **Vận hành chi tiết**: VPS, truy cập, tường lửa, bố cục, lệnh hằng ngày, staging, đo tải, công tắc game, slot bàn bài, backup & diễn tập khôi phục, bot, Telegram, nén P7b, dọn dữ liệu, bảo trì, theo dõi máy chủ. |
| `THIET-KE-VONG-DOI-DU-LIEU.md` | Vòng đời dữ liệu: giữ 30 ngày chi tiết, dọn, autovacuum, bảo trì VPS, trang Bảo trì / Máy chủ. |
| `THIET-KE-P7B.md` | Nén sổ cái P7b. |
| `THIET-KE-LIVE.md` | Lớp tiền chung của 13 game Live. |
| `THIET-KE-XAC-MINH-SDT.md` | Xác minh SĐT qua bot Telegram. |
| `THIET-KE-GIFTCODE.md` | Giftcode (tab Giftcode trong popup Nạp, trang admin Giftcode). |
| `KE-HOACH-NEN-TANG.md` | Kế hoạch nền tảng P0–P8. |
| `NHAT-KY.md` | Nhật ký thay đổi theo mốc (mới nhất ở trên). |
| `VA-CLIENT.md` | Các bản vá client + hợp đồng backend của client. |
| `HOP-DONG-*.md` | Hợp đồng giao thức từng game (đăng nhập, Tài Xỉu, Tiến Lên, Sicbo, Xóc Đĩa, Bầu Cua…). |
| `THIET-KE-*.md` | Thiết kế từng phần còn lại (P4–P7, hũ, bot, từng game). |
| `lich-su/BAN-GIAO-*.md` | Ghi chú bàn giao team cũ (đã lưu trữ). |

---

## 12. Server nhận Live (relay: một nguồn Live cho nhiều server)

Thiết kế: `docs/THIET-KE-NGUON-LIVE-CHUNG.md` (§11 là phần server nhận).

- Chỉ **một server nguồn** nối nhà cái: tài khoản, bộ đăng nhập lại, proxy, feed 13 game Live. Hôm nay đó là prod.
- **Server nhận** không nối nhà cái. Worker của nó đọc ván Dealer từ nguồn qua cổng HTTPS có khoá (`/gw/live-relay/v1/changes`), rồi ghi vào DB
  của chính nó.
- Tiền của server nhận do chính nó lo: ván của ta, cược, quyết toán, hũ, đối soát.
- Video: vé video của nguồn cũng được relay sang, và Api của server nhận trao chúng cho người chơi của nó. Vé khoá theo tên miền trang player
  của nhà cái, không theo tên miền của ta, nên phát được ở tên miền khác. Đã đo phát thật ngày 29/11 trên server nhận thử (Tài Xỉu Live
  305, Bầu Cua Live 323; thiết kế §12.1).

### 12.1 Trên server NGUỒN: cấp khoá (một lần cho mỗi server nhận)

```bash
ssh varder4-deploy "docker exec platform-worker-1 dotnet Platform.Worker.dll live-relay-key add <tên-server-nhận>"
```

- Lệnh in **đúng một lần** một dòng JSON có `key`. Chép khoá thẳng vào `.env` của server nhận: không vào repo, không vào log, không dán vào chat.
- Thu hồi: `live-relay-key revoke <tên>`. Lần gọi kế của server đó bị trả 401. Muốn đổi khoá thì thu hồi rồi cấp lại.

### 12.2 Trên server NHẬN

1. Dựng VPS như mục 2.
2. Thêm vào `/opt/platform-env/.env`:
   ```
   LIVE_RELAY_URL=https://<tên miền của server nguồn>
   LIVE_RELAY_KEY=<khoá vừa cấp>
   ```
   - **Không** đặt `LIVE_ENABLED`, `LIVE_SUNWIN_ENABLED`, `LIVE_VIDEO_ENABLED`. Override bên dưới ép cả ba thành `false`.
   - **Không** chép seed của bộ đăng nhập lại sang. Thấy `seed.json` trong thư mục seed thì worker không khởi động.
3. Deploy như mục 4. Vì `.env` có `LIVE_RELAY_URL`, `deploy.sh` (và `switch.sh`) tự thêm `-f deploy/compose.relay.yml` sau tệp gốc
   (`deploy/scripts/relay-role.sh`).
   - Override đặt worker ở `Live:Mode=Relay` và tắt từng công tắc nhà cái theo tên.
   - Nó cũng cho ván 329 và 435 đóng sớm thêm 1 giây (4 s thay vì 3 s).
   - 🔴 **Chốt chặn:** `.env` có `LIVE_RELAY_URL` mà máy đang chạy live monitor (`/opt/live-monitor` có gì ngoài thư mục `seed/` rỗng) ⇒
     deploy dừng ngay, không đổi gì. Một dòng `.env` gõ nhầm không biến được server nguồn (prod) thành server nhận.
4. **Đồng hồ: bắt buộc chạy chrony** (hoặc một dịch vụ NTP khác). Lý do:
   - Server nhận không nhận ván Dealer mới khi đồng hồ của nó lệch quá 1 s so với nguồn.
   - Nhưng ván đã mở vẫn nhận cược tới giờ đóng **theo đồng hồ của chính nó**. Đồng hồ chậm X giây thì cược còn lọt X giây sau lúc Dealer khoá,
     và đối soát không thấy, vì giờ ghi của cược cũng chậm đúng X.
   - Biên đóng 3–4 s chỉ đủ cho lệch dưới 1 s. Nó không đủ cho một cú nhảy đồng hồ, ví dụ VM bị di chuyển sang máy khác.

   Cài và kiểm:
   ```bash
   sudo apt install -y chrony          # Ubuntu 24.04: thay systemd-timesyncd
   chronyc tracking
   ```
   - Đạt: `Leap status : Normal`, và dòng `System time` dưới vài mili giây (ví dụ `0.000412 seconds fast of NTP time`).
   - Không đạt (`Not synchronised`, hoặc lệch từ 0,1 s trở lên): sửa trước khi mở game Live trên server này.

### 12.3 Kiểm sau khi lên

- Log worker: không có dòng `Live relay: … refused this server's key (401)` và không có dòng `… clock is … ms off`.
- Con trỏ được lưu và đang đi: `SELECT system_identifier, saved_at FROM game.live_relay_cursor;`. `saved_at` phải mới trong vài giây.
- Ván Dealer có mặt: `SELECT game_id, max(session_id), max(first_seen_at) FROM game.live_round GROUP BY game_id ORDER BY game_id;`. Số phải khớp
  với nguồn.
- Trên nguồn: `SELECT name, last_seen_at FROM game.live_relay_consumer WHERE revoked_at IS NULL;`. `last_seen_at` ghi tối đa một lần mỗi phút.

### 12.4 Khi có chuyện

| Thấy gì | Nghĩa là gì | Làm gì |
|---|---|---|
| log Error `… clock is … ms off …` mỗi phút | đồng hồ lệch quá 1 s, hoặc chưa đo được: không ván mới | `chronyc tracking`, sửa NTP |
| log Error `… refused this server's key (401)` | khoá bị thu hồi hoặc sai | cấp khoá mới trên nguồn (12.1), sửa `.env`, tạo lại worker |
| log Warning `… another applier holds the relay's lock` | có worker thứ hai trên cùng DB | để nguyên: chỉ một worker áp; nếu kéo dài thì tìm worker thừa |
| ván đang mở bị huỷ-hoàn `NoResultInTime` | mất nguồn lâu hơn hạn của ván | xem nguồn và đường mạng; tiền đã được hoàn đủ |

---

## 13. Dựng server phụ (server nhận Live) từ một bản sao của repo

Server phụ là một hệ thống đầy đủ thứ hai, trên VPS và tên miền riêng. DB, tiền, tài khoản, admin và đối soát đều là của riêng nó. Chỉ
game Live là lấy từ prod qua relay (mục 12). Mục này xếp mục 2–8 và 12 thành một thứ tự, và nêu những chỗ phải sửa trong bản sao.

### 13.1 Server phụ khác prod ở đâu

| Phần | Server phụ |
|---|---|
| DB, ví, sổ cái, tài khoản, admin | Riêng, bắt đầu rỗng. **Không** chép DB hay `.env` của prod. |
| 13 game Live | Nhận ván Dealer và vé video từ prod (mục 12). Không tài khoản nhà cái, không seed, không live monitor, không proxy VN. |
| Tên miền, DNS wildcard, TLS | Riêng. |
| Client | Cùng bản build với prod (client chỉ dùng URL tương đối). Phát hành lên server phụ như mục 7. |
| Bot Telegram xác minh SĐT | **Bot khác**, token khác. Một token chỉ một nơi đọc update được; hai server cùng token thì giành update của nhau. |
| Khoá relay | Một khoá riêng cho server này, do prod cấp (mục 12.1). |

### 13.2 Chuẩn bị bản sao điều khiển

Vì sao phải sửa bản sao:
- `tools/vps.sh`, `tools/client_release.py` và `e2e/cockpit/verify.sh` gọi cứng alias `varder4-deploy`. `deploy/compose.yml` và
  `tools/vps.sh` ghi cứng tên miền `varder4.online`.
- `~/.ssh/config` dùng chung cho mọi thư mục trên một máy. Trỏ `varder4-deploy` sang server phụ thì mất đường tới prod; giữ nguyên thì mọi
  lệnh chạy từ bản sao đi vào prod.
- Vì vậy bản sao dùng alias riêng. Câu "giữ nguyên tên alias" ở mục 1 chỉ đúng cho máy quản lý đúng một server.

Bản sao là một **bản chụp không lịch sử**: repo git mới, gồm một commit chép nguyên cây `main` và một commit đổi công cụ sang server phụ.
- Vẫn phải là repo git: mã chỉ lên VPS qua git, và `tools/vps.sh` chỉ deploy `main` với cây làm việc sạch.
- Bản sao không có remote `origin`, nên không đẩy nhầm lên GitHub được.
- `Client/` chỉ có mã nguồn và bản build, không có git. Không công cụ nào ở mục này cần git của client.

Lead làm một lần, bằng Git Bash, trên máy giữ `C:\SourceCode` (cây `main` sạch, đã pull):

1. Thêm alias của server phụ vào `~/.ssh/config`. Máy của lead cũng cần alias này cho bước 13.3.4, kể cả khi dev làm ở máy khác.
   ```
   Host serverphu                # root — chỉ việc hệ thống
       HostName <IP-server-phụ>
       User root
       IdentityFile ~/.ssh/<khoá-riêng>

   Host serverphu-deploy         # user 'deploy' — mọi việc triển khai
       HostName <IP-server-phụ>
       User deploy
       IdentityFile ~/.ssh/<khoá-riêng>
   ```
2. Chụp `main` và mã client (thư mục đích chưa tồn tại):
   ```bash
   src=/c/SourceCode; dst=/h/SourceCode-ServerPhu
   git clone --quiet --depth 1 --branch main --single-branch file:///C:/SourceCode "$dst"
   cd "$dst"
   from=$(git rev-parse --short HEAD)
   git checkout --quiet --orphan snapshot && git commit --quiet -m "snapshot of platform main $from"
   git branch -D main && git branch -m main
   git remote remove origin && rm -f .git/shallow
   git reflog expire --expire=now --all && git gc --quiet --prune=now
   git remote add vps serverphu-deploy:/srv/git/platform.git
   GIT_INDEX_FILE="$dst/.git/client.idx" git -C "$src/Client" read-tree HEAD
   GIT_INDEX_FILE="$dst/.git/client.idx" git -C "$src/Client" checkout-index -a --prefix="$dst/Client/"
   rm "$dst/.git/client.idx"
   cp -r "$src/Client/build" "$dst/Client/build"
   ```
   Chỉ mục tạm (`GIT_INDEX_FILE`) chép mã client mà không đụng chỉ mục của `C:\SourceCode\Client`.
3. Đổi alias, tên miền và thư mục build, thêm tệp riêng của bản sao, rồi commit lên `main` của bản sao:
   ```bash
   git grep -l 'varder4-deploy' -- tools e2e | xargs sed -i 's/varder4-deploy/serverphu-deploy/g'
   sed -i 's/varder4\.online/<tên-miền-server-phụ>/g' deploy/compose.yml tools/vps.sh
   sed -i 's#C:/SourceCode/Client/build/web-mobile#H:/SourceCode-ServerPhu/Client/build/web-mobile#' tools/vps.sh tools/client_release.py
   ```
   - Chưa có tên miền thì dùng `ten-mien-server-phu.invalid`. Dev đổi sang tên thật trước lần deploy đầu.
   - `tools/test_*.py` và các bài test .NET còn `varder4.online`: đó là dữ liệu test, để nguyên.
   - Thêm `SERVER-PHU.md`: bản sao này là gì, những điều cấm, và lời giao việc cho dev.
   - Thêm một dòng ở đầu `CLAUDE.md` trỏ tới `SERVER-PHU.md`.
   - Ghi `.claude/settings.local.json` chặn `ssh`, `scp` và `rsync` tới `varder4*`. Tệp này bị git bỏ qua.
4. Kiểm:
   - `git rev-parse HEAD~1^{tree}` phải bằng `git -C /c/SourceCode rev-parse main^{tree}`. Tức commit đầu là đúng `main`, đúng từng byte và
     từng quyền thực thi.
   - `git rev-list --count HEAD` ra `2`. `git status --porcelain` rỗng. `git remote -v` chỉ có `vps`, trỏ `serverphu-deploy`.
   - `git grep -n 'varder4-deploy' -- tools e2e` không còn dòng nào. `git grep -n 'varder4.online' -- deploy/compose.yml tools/vps.sh`
     cũng không còn dòng nào.

**Lấy mã mới của prod vào bản sao.** Hai repo không chung lịch sử, nên không merge được. Thay cả cây bằng `main` mới trong một commit mới; lịch sử
của bản sao vẫn thẳng, `tools/vps.sh deploy` đẩy được:
```bash
cd /h/SourceCode-ServerPhu
git show HEAD:SERVER-PHU.md > .git/SERVER-PHU.md
git fetch --quiet --depth 1 file:///C:/SourceCode main
git read-tree -u --reset FETCH_HEAD     # cây = main mới; mọi thay đổi của bản sao mất
# làm lại bước 3 với tên miền server phụ đang dùng; SERVER-PHU.md lấy lại từ .git/SERVER-PHU.md
git add -A && git diff --cached --stat FETCH_HEAD   # chỉ được có các tệp của bước 3
git commit -qm "snapshot of platform main $(git rev-parse --short FETCH_HEAD), tooling still pointed at the secondary server"
rm -f .git/shallow .git/FETCH_HEAD .git/SERVER-PHU.md && git gc --quiet --prune=now
```
Rồi deploy lại server phụ.

### 13.3 Thứ tự dựng

Mọi bước chạy từ bản sao, trừ bước 4.

1. **VPS**: làm mục 2 với alias mới (`serverphu`, `serverphu-deploy`). Gồm bootstrap, `harden-ssh.sh`, `firewall.sh`, `client-store-init.sh`.
   Trỏ DNS wildcard của tên miền mới về IP server phụ.
2. **Đồng hồ**: cài chrony như mục 12.2 bước 4. Chỉ đi tiếp khi `chronyc tracking` đạt.
3. **`.env`** (mục 3), sinh ngay trên server phụ (`ssh serverphu-deploy`):
   - Bốn bí mật bắt buộc. `TELEGRAM_BOT_KEY` nếu cần, với giá trị mới, không lấy của prod.
   - **Không** đặt `LIVE_ENABLED`, `LIVE_SUNWIN_ENABLED`, `LIVE_VIDEO_ENABLED`, `LIVE_MONITOR_DB_PASSWORD`.
4. **Khoá relay**: làm từ bản điều khiển prod (`C:\SourceCode`), vì lệnh ghi lên prod. Khoá đi thẳng từ prod vào `.env` của server phụ, không
   hiện ra màn hình:
   ```bash
   set -o pipefail
   ssh varder4-deploy "docker exec platform-worker-1 dotnet Platform.Worker.dll live-relay-key add <tên-server-phụ>" \
     | python -c 'import json, sys
   a = json.loads(sys.stdin.read().strip().splitlines()[-1])
   if a.get("added") is not True or not a.get("key"):
       sys.exit("no key issued: %s" % a.get("note"))
   sys.stdout.buffer.write(("LIVE_RELAY_URL=https://varder4.online\nLIVE_RELAY_KEY=" + a["key"] + "\n").encode("ascii"))' \
     | ssh serverphu-deploy 't=$(tr -d "\r"); [ -n "$t" ] && printf "%s\n" "$t" >> /opt/platform-env/.env && echo "two lines written"'
   echo "${PIPESTATUS[*]}"
   ```
   - Python trên Windows ghi `print()` thành `\r\n`, nên lệnh ghi byte thẳng, và đầu nhận còn bỏ `\r` thêm một lần. Ba số cuối phải là `0 0 0`.
     Nếu khoá đã cấp mà bước ghi hỏng thì khoá mất (nó chỉ in một lần): thu hồi rồi cấp lại.
   - Kiểm mà không lộ khoá: `ssh serverphu-deploy "grep -c '^LIVE_RELAY_' /opt/platform-env/.env"` phải ra `2`, và
     `ssh serverphu-deploy "awk '/\r/{n++} END{print n+0}' /opt/platform-env/.env"` phải ra `0`.
   - Tên đã có khoá sống thì lệnh không cấp, và không ghi gì. Muốn đổi khoá: `live-relay-key revoke <tên>` rồi cấp lại.
5. **Client, trước lần deploy đầu** (mục 2 bước 6, mục 7). Dùng đúng bản prod đang chạy:
   - Ở bản điều khiển prod, `bash tools/vps.sh client-status` cho id bản đang chạy.
   - Ở bản sao, `python tools/client_release.py publish --dry-run --build <thư-mục-build>` phải in `release <cùng id>`.
   - Rồi phát hành: `bash tools/vps.sh client <thư-mục-build> --without-staging --by <tên> --note "server phu: ban dau"`.
6. **Deploy** như mục 4: `bash tools/vps.sh deploy --without-staging --without-ci`.
   - `.env` có `LIVE_RELAY_URL`, nên `deploy.sh` tự thêm `deploy/compose.relay.yml` (mục 12.2 bước 3).
   - Kiểm: `ssh serverphu-deploy "docker exec platform-worker-1 printenv Live__Mode"` phải ra `Relay`.
7. **Sau lần deploy đầu**:
   - Cài cron (mục 8).
   - Tạo admin đầu tiên (mục 6.1, thay `varder4-deploy` bằng `serverphu-deploy`).
   - Gắn bot Telegram riêng (mục 6.2).
   - Tạo tài khoản và mở game (mục 6.3).
8. **Relay**: kiểm theo mục 12.3, rồi mới mở game Live.

### 13.4 Những điều cấm

- Không chạy `ssh varder4 …` hay `ssh varder4-deploy …` từ bản sao. Riêng bước 13.3.4 thì làm từ bản điều khiển prod.
- Không chép từ prod sang: DB, `/opt/platform-env/.env`, `/opt/live-monitor`, seed, tài khoản nhà cái. Không cài live monitor trên server phụ.
  Lý do: mỗi tài khoản nhà cái chỉ một nơi được nối; nơi nối sau đá nơi trước, nên server phụ nối là prod mất Live.
- Không dùng chung token bot Telegram với prod.
- Bản sao không có remote `origin`. Đừng thêm lại, đừng đẩy nó lên GitHub.
- Bỏ server phụ: trên prod chạy `live-relay-key revoke <tên-server-phụ>`. Lần gọi kế của server đó bị trả 401.

---

## 14. Stack cổng (Hitclub, Go88… chạy cạnh Sunwin trên cùng VPS)

Một cổng (`CLAUDE.md` §9) là một stack riêng: dự án compose `<cổng>`, database, `.env`, bí mật, tên miền riêng. Thiết kế và ngân sách:
`docs/cong/KE-HOACH-HITCLUB-GO88.md` mục 3.4, 3.5, bước 1.2.

### 14.1 Gồm gì
- `deploy/compose.portal.yml` phủ lên `deploy/compose.yml`:
  - tên dự án = tên cổng;
  - `Platform__Portal`, `Platform__PublicOrigin` của cổng ở mọi tiến trình;
  - `mem_limit` theo ngân sách, PostgreSQL nhỏ;
  - mọi công tắc nhà cung cấp Live tắt bằng tên; worker không gắn thư mục seed của live monitor.
- Cửa trước:
  - Caddy Sunwin giữ 80/443 và cấp TLS cho hai tên miền của mỗi cổng (`<cổng>.<host>`, `admin<cổng>.<host>`);
  - nó proxy qua mạng `platform-edge` tới **cửa** của cổng: service `caddy` của stack cổng, alias `<cổng>-door`, HTTP thường —
    `:8080` trang game, `:8081` admin (`deploy/portal/Caddyfile`);
  - cửa đặt mọi header của trang cổng (CSP, HSTS) và đưa host đúng IP của trình duyệt.
- 🔴 Trên `platform-edge` chỉ có caddy Sunwin và cửa các cổng.
  - Lý do: container compose nằm trên hai mạng phân giải tên trùng từ mạng có tên xếp trước — `platform-edge` trước `platform_backend`
    (đo 12/12). `api` của một cổng mà lên edge thì caddy Sunwin gửi API Sunwin sang cổng. Chiều ngược lại cũng vậy: cửa cũng nằm trên
    hai mạng, nên `api` hay `admin` của Sunwin mà lên edge thì cửa có thể gửi API của cổng sang Sunwin.
  - Khối site cổng trong Caddyfile Sunwin trỏ tới `<cổng>-door`, tên không thể trùng — không bao giờ tới tên trần như `api`.
  - Chốt: `deploy/scripts/portal-guard.py` trước mỗi lần deploy cổng, xét cả hai phía. Compose cổng: chỉ cửa trên edge, tên của nó ở đó
    không trùng tên service hay alias nào của Sunwin. Compose Sunwin của cùng checkout (không nội suy, không đọc `.env` Sunwin): chỉ
    caddy trên edge, không alias. `Platform.Architecture.Tests` giữ phía Sunwin trong repo.
- Thư mục trên VPS: `/home/deploy/portals/<cổng>/`. User `deploy` không có sudo không mật khẩu nên không dùng `/opt`.
  - `.env` (600): `PLATFORM_PORTAL`, `PORTAL_SITE_HOST`, `PORTAL_CLIENT_DIR` và bốn bí mật sinh trên VPS;
  - `client/`: kho bản phát hành của cổng, cùng bố cục kho Sunwin (`objects/`, `releases/<id>/`, `manifests/`, `incoming/`, symlink
    `current`). `init` tạo kho; chạy lại `init` thì tạo bù thư mục còn thiếu. Phát hành vào kho: 14.4;
  - `repo/`: checkout riêng của cổng (cửa đọc `Caddyfile` từ đây).
- Container: `<cổng>-postgres-1`, `-api-1`, `-worker-1`, `-admin-1`, `-gamehost-blue-1` (hoặc `green`), `-caddy-1` (cửa),
  `-migrator-1` (đã thoát). Trạng thái màu gamehost: `~/deploy-state/<cổng>-gamehost.env`. Log qua deploy: `~/deploy-state/logs/<cổng>/`.

### 14.2 Lên lần đầu, theo thứ tự
1. Sunwin deploy bản có mạng `platform-edge` và bốn site cổng: lead + chủ duyệt. Lần đó tạo lại `platform-caddy-1`, Sunwin gián đoạn vài
   giây. Trước lần đó `portal.sh deploy` từ chối: mạng chưa có.
2. Từ máy dev, trên commit muốn chạy (nhánh nào cũng được, không qua staging):
   ```bash
   bash tools/vps.sh portal hitclub init     # thư mục, .env (bí mật sinh trên VPS, không in ra), kho client với trang tạm
   bash tools/vps.sh portal hitclub deploy   # portal-guard, build image còn thiếu, migrator, dịch vụ, màu gamehost, game-probe
   bash tools/vps.sh portal hitclub ps
   ```
3. Admin đầu tiên của cổng (TOTP riêng của cổng):
   ```bash
   printf '<mật khẩu>\n' | ssh varder4-deploy "docker exec -i hitclub-admin-1 dotnet Platform.Admin.dll --bootstrap-admin <user> '<Tên>'" > otpauth-hitclub.txt
   ```
   - Tên admin khác nhau giữa các cổng (vd `adminhitclub`, `admingo88`). Nhãn TOTP là `Platform Admin:<user>`; nếu trùng tên thì app xác
     thực có hai mục giống hệt nhau.
   - stdout có dòng `otpauth://…` và một dòng log JSON. Lấy dòng bắt đầu bằng `otpauth://`.
   - Mật khẩu và dòng otpauth không bao giờ in ra màn hình, log, chat hay memory. Tệp để trên máy dev, ngoài mọi cây git; chủ quét xong thì xoá.
4. Kiểm:
   - `https://hitclub.<host>/health/version` trả revision của commit vừa deploy;
   - `https://hitclub.<host>/` trả trang tạm (tới khi client của cổng được phát hành: 14.4);
   - `https://adminhitclub.<host>/` trả trang admin.

### 14.3 Những điều cấm
- Không chạy compose của cổng bằng tay; luôn qua `portal.sh`. Nó gắn `-p <cổng>`, `.env` của cổng, lớp phủ và chốt.
- `portal.sh` từ chối: tên `sunwin` hay `platform`, `.env` không phải của cổng, checkout `/opt/platform`, máy chưa có `platform-edge`.
- Không đưa service nào khác ngoài cửa của cổng lên `platform-edge`. Phía Sunwin cũng chỉ `caddy`.
- Không `docker system prune` / `docker builder prune`: cache build dùng chung với casino. Image của cổng mang tên `platform/<service>:<tag>`
  như Sunwin; `prune-images.sh` của Sunwin giữ mọi image còn container dùng.
- Live của cổng chỉ qua relay từ Sunwin (bước 1.4: khoá do lead cấp, ghi thẳng vào `.env` của cổng). Cổng không bao giờ mở socket nhà cung cấp.

### 14.4 Phát hành client của cổng
Cùng công cụ với client Sunwin (`tools/client_release.py`; mục 7, `VAN-HANH.md` §9), chế độ `--portal`, gọi qua
`tools/vps.sh portal <cổng> client…`. Đích là kho riêng của cổng (14.1); cửa phục vụ `current/` với `Cache-Control: no-cache`.

1. **Làn client giao** ba thứ đặt cạnh nhau. Bảng băm và `build-info.json` không nằm trong thư mục build:
   - `build/web-mobile/`: bản build Cocos Creator 2.x web-mobile, md5Cache bật;
   - `build/sha256.txt`: bảng băm, làm trong thư mục build bằng
     `find . -type f -print0 | LC_ALL=C sort -z | xargs -0 sha256sum -b > ../sha256.txt`. Mỗi dòng `<băm> *./<đường-dẫn>`, UTF-8, LF;
   - `build/build-info.json`:
     - `portal`: đúng tên cổng;
     - `commit`: 40 hex, commit của repo client;
     - `dirty`: `false`;
     - `sha256Table`: sha256 của tệp bảng;
     - ô khác của làn (`platformCommit`, `editor`, `enginePatchSha256`…) đi nguyên vào manifest.
2. **Thử trước**: kiểm hết và tính id bản phát hành. Không cần VPS, không gửi gì.
   ```bash
   B=<thư-mục>/build
   bash tools/vps.sh portal go88 client --build $B/web-mobile --build-info $B/build-info.json --sha256-table $B/sha256.txt --dry-run
   ```
3. **Phát hành**: cùng lệnh, bỏ `--dry-run`.
   - Chạy từ máy dev, Git Bash, cây sạch. Nửa server là `client_release.py` của commit đang đứng, gửi qua ssh.
   - Không có cửa staging, không lấy khoá production. Cổng là sandbox của chủ; chủ thử trên tên miền của nó (12/12).
4. **Xem, quay lui**: `bash tools/vps.sh portal go88 client-status`, `bash tools/vps.sh portal go88 client-rollback`.

Công cụ từ chối, không gửi gì, khi:
- tên cổng là `sunwin` hay `platform`; có cả `--portal` lẫn `--store`; có `--without-staging`; thiếu một trong ba đường dẫn;
- bảng băm hay `build-info.json` nằm trong thư mục build;
- `build-info.json` không khớp: `portal` khác tên cổng, `commit` không phải 40 hex, `dirty` khác `false`, `sha256Table` khác sha256 của
  tệp bảng;
- bảng hỏng: không phải UTF-8, có CR, dòng sai khuôn, đường dẫn trùng hay không an toàn, bảng rỗng;
- bản build thiếu một tệp vỏ của Cocos 2.x: `index.html`, `main.<md5>.js`, `src/settings.<md5>.js`, `cocos2d-js-min.<md5>.js`,
  `assets/main/config.<md5>.json`, `assets/internal/config.<md5>.json`;
- tập tệp của bản build khác tập tệp bảng liệt kê, hay một tệp có sha256 khác bảng (đổi sau khi build và thử);
- một script của bản build (`.js`, `.mjs`, `.html`, `.htm`) mang dấu của khối mã lạ: `RB_INIT`, `rbInitialization`, `RB1003`
  (`cong/KE-HOACH-HITCLUB-GO88.md` mục 4). 🔴 Chốt này áp cho cả bản phát hành Sunwin (mục 7).

Ràng kho với cổng, ở nửa server:
- bản của cổng chỉ vào đúng `~/portals/<cổng>/client`;
- kho dưới `~/portals` không nhận bản nào thiếu `--portal`;
- kho cổng không có `gate`, `stage`.

Vì vậy chế độ cổng không dùng được để bỏ qua cửa staging của Sunwin.

Bản phát hành của cổng là bản build y nguyên từng tệp; công cụ không sinh tệp nào:
- hồ sơ (`/8go88`, `/ahit`) do server cổng phát ở REST 2.1;
- `app-config.json` là tệp tĩnh trong vỏ trang, đi cùng bản build (`cong/go88/HOP-DONG-DANG-NHAP.md`).

Không giữ danh sách đường dẫn bất biến (`immutable-paths.json` của Sunwin), vì cửa không cache tệp nào vĩnh viễn. Cửa mà bật cache
vĩnh viễn thì phải trả chốt đó lại; `tools/test_client_release.py` đỏ khi `Cache-Control` trong Caddyfile của cửa đổi.

Số đo (12/12, trên các bản Go88 thật):
- `--dry-run` trên `web-mobile_b24d`: 12.303 tệp, 1.174,8 MB, 11.720 object khác nhau. Lần phát hành đầu gửi trọn chừng ấy vào kho của
  cổng. Mỗi cổng một kho, không chung object với Sunwin hay cổng kia.
- Chốt dấu: `b24a`, `b24b`, `b24c` bị từ chối (dấu ở `main.<md5>.js`); `b24d` qua, 92 script đã đọc. Bản Sunwin `c274475d`: 120 script,
  không dấu.

🔴 Không phát hành bản build chưa vá lên tên miền của cổng: bốn việc ở mục 4 của kế hoạch làm trước khi chạy dưới tên miền của ta.

### 14.5 Bàn game bài của cổng khi đổi màu gamehost

Client đời B có MỘT socket card (`/ws/card`) và không bao giờ đổi socket theo `sid` của phòng. Vì vậy socket card là đường slot của
chính host nhận nó: màu xanh dương là slot 1, màu lục là slot 2 (`cong/go88/THIET-KE-BAN-CHOI.md` §2, quyết định D1).
- Ngoài lúc đổi màu, chỉ một màu chạy. Không ai bị đóng.
- Trong cửa sổ đổi màu (màu cũ nghỉ dần tới **600 s**), cửa chia `/ws/card` ngẫu nhiên cho hai màu. Socket rơi nhầm màu thì bị đóng
  **1012** "seat elsewhere" khi:
  - người chơi có ghế ở slot kia (lúc đăng nhập);
  - người chơi xin ghế mới (300 bấm dòng, 307, 308, vào bể) trên màu đang nghỉ dần.
- Client tự nối lại: lần đầu ngay, sau đó chờ thêm 2 s mỗi lần, trần 15 s. ⇒ Trong cửa sổ đó người chơi bàn có thể phải chờ nối lại
  vài lần. Ván dở không mất: màu cũ chơi hết ván, quyết toán rồi mới thôi.
- Log của gamehost: dòng `Socket closed: its player's seat is at slot …` và `… which takes none now …` (mức Information). Ngoài cửa sổ
  đổi màu mà vẫn có những dòng đó là lỗi.
- Nợ: Caddy giữ một người ở một màu bằng cookie lúc bắt tay WebSocket thì bỏ được bước đóng này (`cong/go88/THIET-KE-BAN-CHOI.md` §9).
