# Hướng dẫn Deploy — Hệ thống game (backend + client)

> Viết cho đội dev nhận bàn giao. Mục tiêu: **dựng và chạy được hệ thống trên một VPS**, không đi sâu kiến trúc.
> Muốn hiểu sâu từng phần: xem `docs/` (mục 9).

---

## 0. Hệ thống gồm gì

- **Backend** (.NET 10, thư mục `backend/`): 5 dịch vụ chạy bằng Docker — `api`, `gamehost`, `worker`, `migrator`, `admin` — cùng **PostgreSQL 18** và **Caddy** (reverse proxy + TLS tự động). Tất cả gói trong `deploy/compose.yml`.
- **Client** (Cocos Creator 3.6.3, thư mục `Client/`): build ra `web-mobile`, phục vụ như file tĩnh qua Caddy. Đây là repo riêng.
- **Admin** (trang quản trị): SPA nằm trong backend, đóng vào image `admin`, phục vụ ở `admin.<tên-miền>`.
- **Điều khiển deploy** từ **máy dev** (Git Bash) bằng `tools/vps.sh`: đẩy commit lên VPS → VPS tự **build image + chạy migration + đổi màu gamehost** (blue/green, không rớt kết nối) → tự kiểm site chạy đúng phiên bản.

```
  Máy dev (Git Bash)                         VPS Ubuntu + Docker
  ──────────────────                         ───────────────────
  git push ──────────────► /srv/git/platform.git (repo trần)
  tools/vps.sh deploy ───► ssh ──► /opt/platform (checkout) ──► deploy/scripts/deploy.sh
                                              │  build image (migrator/api/worker/admin/gamehost)
                                              │  migrator chạy migration DB
                                              │  blue/green gamehost
                                              └► Caddy phục vụ client + /api + /ws + admin.<domain>
```

---

## 1. Cần chuẩn bị gì

### VPS
- **Ubuntu 24.04**, tham chiếu: 8 vCPU / 15 GiB RAM / ~90 GB đĩa (tối thiểu nên 4 vCPU / 8 GiB).
- **Một tên miền** + DNS **wildcard** `*.<tên-miền>` → IP VPS. Cần wildcard vì có `admin.<tên-miền>` và cấp chứng chỉ TLS tự động.
- Mở cổng **22, 80, 443** (script `firewall.sh` lo — xem mục 2).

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
   Script này **idempotent**: cài Docker Engine + Compose plugin, tạo user `deploy` (thuộc nhóm `docker`, không sudo), swap, repo trần `/srv/git/platform.git`, giới hạn log container.

2. **Siết SSH + tường lửa**:
   ```bash
   ssh varder4 'bash -s' < deploy/scripts/harden-ssh.sh    # tắt đăng nhập mật khẩu, tự xác nhận bằng sshd -T
   ssh varder4 'bash -s' < deploy/scripts/firewall.sh      # ufw: chỉ 22/80/443
   ```
   🔴 Cổng do Docker publish **đi xuyên qua ufw** — quy tắc: trong `deploy/compose.yml` **chỉ `caddy`** được có `ports:`.

3. **Khai báo remote `vps`** trên máy dev (trỏ về repo trần):
   ```bash
   cd <thư-mục-backend>
   git remote add vps varder4-deploy:/srv/git/platform.git   # nếu chưa có
   ```

4. **Tạo bí mật** `/opt/platform-env/.env` (xem mục 3).

5. 🔴 **Khởi tạo kho client — BẮT BUỘC** (chạy bằng **root**): `ssh varder4 'bash -s' < deploy/scripts/client-store-init.sh`
   (tạo `/srv/client`). `deploy/compose.yml` từ chối khởi động Caddy khi thiếu thư mục này.

6. 🔴 **VPS mới: phát hành client TRƯỚC lần deploy đầu** (mục 6, `--without-staging`). Cổng deploy
   (`deploy/scripts/stage-gate.sh`, dòng 61–69) đòi `/srv/client/current` là một bản phát hành — kiểm này đứng **trước**
   chính sách lab nên `--without-staging --without-ci` cũng không bỏ qua được. Ngược lại `tools/client_release.py` cho phát
   hành khi production chưa chạy commit nào (`"none needed: production runs no server yet"`). Thứ tự đúng: kho client →
   build + phát hành client → deploy backend. (Đã gặp thật khi dựng lại VPS 2026-10-25.)

---

## 3. Bí mật & cấu hình

Bí mật nằm ở **`/opt/platform-env/.env`** trên VPS (quyền `600`, chủ `deploy`). **Mẫu đầy đủ: [`deploy/.env.example`](../deploy/.env.example).**

🔴 **KHÔNG BAO GIỜ commit `.env`. Sinh giá trị NGAY trên VPS, không để rời máy.**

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
> Compose khai triển `$…` bên trong giá trị `.env`: nếu giá trị có ký tự `$`, hãy để trong nháy đơn hoặc mã hoá base64. (Giá trị từ `openssl rand -hex` chỉ có 0-9a-f nên an toàn.)

### Tooling tự đặt — ĐỪNG điền tay
Các biến `*_TAG` (`MIGRATOR_TAG`, `API_TAG`, `ADMIN_TAG`, `WORKER_TAG`, `GAMEHOST_BLUE_TAG`, `GAMEHOST_GREEN_TAG`) là nhãn image, **do mỗi lần deploy tự tính và đặt** (`tools/service_tags.py`). Không thêm vào `.env`.

### Tuỳ chọn — cờ tính năng (có mặc định, chỉ đặt khi muốn đổi)
`SICBO_BOTS_ENABLED` (mặc định false), `SICBO_BOTS_CHAT_ENABLED` (true), `SICBO_VIRTUAL_TOP_ENABLED` (true), `BAUCUA_BOTS_CHAT_ENABLED` (true), `BAUCUA_CLASSIC_BOTS_CHAT_ENABLED` (true), `BAUCUA_VIRTUAL_TOP_ENABLED` (true), `LEDGER_COMPACTION_SCHEDULE_ENABLED` (false).

### Đổi tên miền (bắt buộc nếu không dùng varder4.online)
- `deploy/compose.yml` → `PLATFORM_SITE_HOST` (hiện `"varder4.online"`) → đổi thành tên miền của bạn.
- `tools/vps.sh` → bước tự kiểm cuối (`curl https://varder4.online/health/version`) và url mặc định các lệnh `e2e*` → đổi theo tên miền của bạn (nếu không bước verify sẽ báo sai).

---

## 4. Deploy

Từ **máy dev**, trong thư mục backend, nhánh **`main`**, **cây làm việc đã commit sạch**:

```bash
# Chế độ LAB (chính sách hiện tại của chủ dự án — một mình test trên production):
bash tools/vps.sh deploy --without-staging --without-ci

# Chế độ CHUẨN (có cổng staging + CI — khuyến nghị khi đã có đội dev & người chơi thật):
bash tools/vps.sh deploy
```

Một lần `deploy` sẽ: đẩy commit → VPS build lại **chỉ** image có nội dung thay đổi → `migrator` chạy migration DB → `gamehost` đổi màu blue/green (drain êm, không rớt socket) → tự kiểm qua TLS rằng site chạy đúng revision vừa deploy.

- `--without-staging --without-ci` = **chế độ lab** (chủ dự án, 2026-10-11/13): bỏ cả staging lẫn CI. Khi đụng **lõi tiền/sổ cái/cược/quyết toán/migration/bảo mật** thì nên chạy CI trước (`bash tools/vps.sh test`).
- Chế độ chuẩn cần dựng **staging stack** và có **CI PASS** — xem `docs/VAN-HANH.md` mục 12.
- Chỉ deploy từ nhánh `main`. Deploy/rollback **không chạy khi backup đang chạy** (tự từ chối, chạy lại sau).

---

## 5. Lần đầu sau deploy: admin + mở game

1. **Tạo admin đầu tiên** (in ra `otpauth://` một lần để quét vào app Authenticator):
   ```bash
   printf '<mật-khẩu>\n' | ssh varder4-deploy \
     "docker exec -i platform-admin-1 dotnet Platform.Admin.dll --bootstrap-admin <user> '<Tên hiển thị>'" > otpauth.txt
   ```
   (`<user>` theo `^[a-z0-9_]{3,32}$`.) Đăng nhập admin ở `https://admin.<tên-miền>/`.

2. **Mở game / tạo tài khoản**: qua trang admin, hoặc lệnh `worker` — xem `docs/VAN-HANH.md` mục 15 (công tắc game) và mục 17 (tạo tài khoản khi đăng ký đóng, cần cờ `--owner-account`).

---

## 6. Phát hành client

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

> Backend client cắm ở `Client/_TAI_LIEU/lop-client/build-templates/web-mobile/endpoints.json` — client đã bứng sạch URL cứng về một tệp cấu hình duy nhất. Chi tiết: `README.md` (gốc repo) và `docs/VA-CLIENT.md`.

---

## 7. Kiểm tra sau deploy

```bash
bash tools/vps.sh ps          # màu gamehost đang phục vụ + mọi container của stack
```
- **game-probe** chạy tự động trong deploy phải **PASS**: mỗi game có công tắc, có driver, đang chạy (hoặc dừng có chủ đích).
- **Đối soát sổ cái** (bất biến tiền không được vỡ):
  ```bash
  ssh varder4-deploy "docker exec platform-worker-1 dotnet Platform.Worker.dll reconcile"
  ```
- **Log**:
  ```bash
  ssh varder4-deploy "docker logs platform-api-1 --tail 100"
  ```

---

## 8. Quay lui (rollback)

```bash
bash tools/vps.sh rollback <commit cũ của main>   # production về commit cũ; nhánh main giữ nguyên
bash tools/vps.sh switch                           # khởi động lại gamehost sang màu nhàn rỗi, cùng tag, không rớt socket
bash tools/vps.sh client-rollback                  # client về bản phát hành trước
```

---

## 9. Đọc thêm (trong `docs/`)

| Tệp | Nội dung |
|---|---|
| `VAN-HANH.md` | **Vận hành chi tiết**: VPS, truy cập, tường lửa, bố cục, lệnh hằng ngày, staging, đo tải, công tắc game, slot bàn bài, backup & diễn tập khôi phục, bot. |
| `KE-HOACH-NEN-TANG.md` | Kế hoạch nền tảng P0–P8. |
| `NHAT-KY.md` | Nhật ký thay đổi theo mốc. |
| `VA-CLIENT.md` | Các bản vá client + hợp đồng backend của client. |
| `HOP-DONG-*.md` | Hợp đồng giao thức từng game (đăng nhập, Tài Xỉu, Tiến Lên, Sicbo, Xóc Đĩa, Bầu Cua…). |
| `THIET-KE-*.md` | Thiết kế từng phần (P4–P7, hũ, bot, game). |
| `lich-su/BAN-GIAO-*.md` | Ghi chú bàn giao team cũ (đã lưu-trữ). |
