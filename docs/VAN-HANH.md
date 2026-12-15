# Vận hành — VPS, triển khai, chạy test

Cập nhật: 2026-10-05 (sau P0) · **máy chủ dựng lại từ đầu 2026-10-25** (VPS bị reset/xoá dữ liệu; cùng IP, cùng tên miền).
Mọi thông tin dưới đây đã kiểm bằng lệnh thật. **Không có mật khẩu nào trong tệp này.**

## 1. Máy chủ

| | |
|---|---|
| VPS | `51.79.193.45` · Ubuntu 24.04.5 · 8 vCPU (Ryzen 7 5800X) · 15 GiB RAM · swap 4 GB (`vm.swappiness=10`) · 87 GB đĩa |
| Mạng | Ping từ máy viết code ≈ 0 ms (cùng hạ tầng) |
| Tên miền | `varder4.online` — DNS **wildcard** `*.varder4.online` → VPS |
| Giờ hệ thống | UTC, đồng bộ NTP |
| Docker | Engine 29.9.2 · Compose v5.6.1 (cài lại 2026-10-25) · log container giới hạn 5 × 50 MB · `live-restore` |

## 2. Truy cập

- **Chỉ bằng khoá SSH.** Đăng nhập mật khẩu đã tắt (kiểm: đăng nhập mật khẩu trả `Permission denied (publickey)`).
- Khoá riêng của máy viết code: `C:\Users\AdminPC\.ssh\varder4` (ed25519, tạo 2026-10-25 trên máy mới; khoá cũ
  `C:\Users\Administrator\.ssh\varder4_ed25519` ở máy cũ đã hết tác dụng sau khi VPS reset). Không bao giờ vào repo.
- Bí danh trong `~/.ssh/config`: `varder4` (root — chỉ cho việc hệ thống) · `varder4-deploy` (user `deploy`, thuộc nhóm
  `docker`, không sudo — cho mọi việc triển khai).
- Mật khẩu root cũ chỉ còn tác dụng ở bảng điều khiển của nhà cung cấp; nên đổi ở đó vì nó từng nằm trong lịch sử chat.
- 🔴 Cạm bẫy đã gặp: `sshd_config` của nhà cung cấp **không có dòng `Include`** nên mọi tệp `sshd_config.d/*.conf` bị
  bỏ qua. `deploy/scripts/harden-ssh.sh` đã xử và **tự khẳng định** cấu hình thực tế bằng `sshd -T`.

## 3. Tường lửa

`ufw`: chỉ mở 22/tcp, 80/tcp, 443/tcp, 443/udp (HTTP/3).
🔴 **Cổng do Docker publish đi xuyên qua ufw** — đã đột biến thử: ufw không có luật cho 5432, vẫn mở được 5432 ra
Internet bằng một container `-p 5432:…`. Quy tắc: trong `deploy/compose.yml` chỉ `caddy` được có `ports:`.

## 4. Bố cục trên VPS

| Đường dẫn | Là gì |
|---|---|
| `/srv/git/platform.git` | Repo trần mà máy viết code `git push` tới (remote tên `vps`) |
| `/opt/platform` | Bản checkout để **triển khai** (luôn checkout đúng commit được đẩy, `--force`) |
| `/opt/platform-ci` | **Không còn dùng** (`bootstrap-vps.sh` vẫn tạo): CI chạy ở `/home/deploy/ci/<khe>` (mục 5) |
| `/opt/platform-env/.env` | Bí mật (quyền 600, chủ `deploy`) — mật khẩu PostgreSQL sinh ngẫu nhiên **trên VPS**, chưa từng rời máy |

## 5. Lệnh hằng ngày (từ máy viết code, Git Bash, trong `C:\SourceCode`)

```bash
bash tools/vps.sh test [khe]   # đẩy commit hiện tại → chạy TOÀN BỘ test (kể cả test cần PostgreSQL) trên VPS; GHI kết quả CI của commit — cổng production đòi PASS (mục 12)
bash tools/vps.sh stage [--keep] [--client <id>] [--upgrade-from <commit>|production] [--suites <a,b,…>] [--continue] [--tables]   # staging của đúng commit này + e2e cả hai bộ mã; đạt ⇒ ghi PASS cho cặp (commit, client) (mục 12)
bash tools/vps.sh stage-down   # dỡ staging để lại bởi `stage --keep`
bash tools/vps.sh load --steps 2500,5000 --ramp-per-second 200 --step-hold 3m   # đo tải trên staging (mục 12)
bash tools/vps.sh deploy       # chỉ từ nhánh main, chỉ commit có PASS staging CÙNG client đang sống VÀ có CI PASS: fast-forward main → rollout (chỉ dịch vụ đổi nhãn)
bash tools/vps.sh rollback <commit>   # production về một commit cũ của main: cùng cổng, cùng rollout; main giữ nguyên
bash tools/vps.sh ps           # màu gamehost đang phục vụ + mọi container của stack
bash tools/vps.sh e2e [url]    # kiểm đầu–cuối P2: Chromium thật tải client tới màn đăng nhập (mục 10)
bash tools/vps.sh e2e-self-test   # chứng minh từng chốt của bộ kiểm đầu–cuối biết kêu (mục 10)
bash tools/vps.sh e2e-login [url] [msgpack|json]   # kiểm đầu–cuối P3: đăng ký → đăng xuất → sai mật khẩu → đăng nhập → tải lại (mục 11)
bash tools/vps.sh e2e-login-self-test [url]        # hai bộ mã phải PASS, mỗi đột biến phải FAIL đúng bước nó nhắm (mục 11)
bash tools/vps.sh deploy --without-staging         # CHÍNH SÁCH LAB của chủ dự án (2026-10-11, khi CHƯA có người chơi thật):
                                                    # CI đạt là triển khai thẳng, không cần staging; dữ liệu thử nằm trong DB
                                                    # thật, dọn trước Grand Opening. Rollback vẫn đòi staging như cũ.
bash tools/vps.sh deploy --without-staging --without-ci   # CHÍNH SÁCH LAB cho THAY ĐỔI NHỎ (chủ dự án 2026-10-13, server dev):
                                                    # bỏ cả CI; cổng ghi "CI NOT asked" vào kết quả. Đụng LÕI (tiền, sổ cái,
                                                    # cược/quyết toán, migration, bảo mật) thì vẫn chạy CI trước. Không cho rollback.
bash tools/vps.sh e2e-tienlen [url] [msgpack|json] # kiểm đầu–cuối Tiến Lên (P6) trên PRODUCTION: hai người chơi, hai ván
                                                    # bàn 2 người ở ô 1K, đường người chơi đi; chỉ dây và màn hình, không đọc sổ
bash tools/vps.sh e2e-taixiu [url] [msgpack|json]  # kiểm đầu–cuối P5 trên PRODUCTION sau triển khai: hai người chơi, hai ván Tài Xỉu, chế độ "dùng chung" (mục 13)
bash tools/vps.sh taixiu-server-self-test [tên…]   # trên staging (`stage --keep`): mỗi đột biến tiền của SERVER Tài Xỉu phải làm bộ kiểm ĐỎ đúng bước (mục 13)
node e2e/taixiu-self-test.mjs [ca…]                # NGAY TRÊN MÁY NÀY, không cần VPS: bộ kiểm Tài Xỉu chạy với mô hình client + server (mục 13)
```

**CI nhiều khe** (để nhiều agent chạy test cùng lúc): mỗi khe có bản checkout riêng `/home/deploy/ci/<khe>`, một ref RIÊNG
CHO MỖI LƯỢT `ci/<khe>/<commit>-<giờ UTC>-<pid>` trên repo trần (xoá khi lượt xong), một khoá `~/ci/.lock-<khe>` giữ từ trước
khi checkout dời tới hết lượt (lượt thứ hai của khe chờ, và nói nó chờ), và project Docker riêng `platform-test-<khe>`
(PostgreSQL riêng trên tmpfs). Khe = tên nhánh hiện tại, hoặc `tools/vps.sh test <khe>`; e2e: `SLOT=<khe> tools/vps.sh e2e…`.
**HEAD rời không có khe mặc định — bị từ chối**: P4.6 vòng 5, mọi worktree rời thành khe `head`, các lượt chạy cùng lúc chung
một checkout (dời dưới chân nhau) và một DB (bị dọn dưới lượt còn đang test). Chạy xong thì container và volume của khe bị dọn.
Ref của lượt bị giết hẳn (SIGKILL không chạy trap) và ref dạng cũ (`staged/<commit>`, `ci-<khe>`, `e2e-<khe>`, `stage`): mỗi
lượt stage, load, CI và e2e chạy bản quét của PRODUCTION (`/opt/platform/deploy/scripts/prune-run-refs.sh` — code đã qua soát,
staging và triển khai; production chưa có thì bỏ qua) xoá chúng một ngày sau lượt của chúng (đọc giờ trong tên; không có giờ
thì theo commit). Không bao giờ bản của chính lượt: đó là commit đang kiểm, có khi đang sửa dở chính lượt quét, từng chạy lên
repo chung trước cả test của nó — xoá được ref của lượt khác, cả `main` (P4.6 vòng 7). Quét là việc dọn dẹp, các lượt quét chạy
cùng lúc: ref lượt khác đã xoá, hay vừa bị đẩy sang commit khác, không phải lỗi; ref còn nguyên mà không xoá được, hay dấu giờ
không đọc được, thì in ra (`cannot delete …`, `cannot read the stamp of …`) kèm cảnh báo, quét tiếp, lượt vẫn chạy (P4.6 vòng
6: lượt thua cuộc đua chết trước khi chạy test, trông như lỗi của thứ đang kiểm; vòng 7: một dấu giờ hỏng dừng hẳn việc quét).

**Test cần PostgreSQL** (`backend/tests/Platform.Ledger.Tests`): tại chỗ (không có DB) chúng được **bỏ qua có chủ đích**;
trên CI biến `PLATFORM_REQUIRE_DATABASE=1` biến việc thiếu DB thành **lỗi đỏ** — bộ test tiền tự bỏ qua mà vẫn báo xanh
là thứ không được phép xảy ra. Mỗi test chạy trên một database riêng sao chép từ template đã migrate, và thao tác bằng
vai trò `platform_app` y như các host.

**Test của bộ công cụ (`tools/test_*.py`) ở máy viết code** (2026-10-10): `python -m unittest discover -s tools -p
"test_*.py"` trong Git Bash chạy **mọi test mà máy này chạy nổi**. Trước đó 159 test bị bỏ qua chỉ vì `os.name !=
"posix"`, và "xanh ở máy trạm" từng che một mốc đột biến đã lệch mà CI trên VPS mới thấy. Nay một test chỉ bị bỏ qua vì
**một công cụ hay một luật của hệ điều hành mà máy thật sự thiếu**, và thông điệp bỏ qua nêu đúng thứ đó. Git Bash của máy
này có `bash` 5.3, `git`, GNU `sed` 4.9 / `grep` 3.0 / `awk` 5.4, `openssl`; **không có** `flock`, `python3` (Python là
`python`). Còn 35 test bị bỏ qua:

| Số | Test | Máy thiếu gì |
|---|---|---|
| 30 | `test_client_release.StoreTests` | Nửa server của kho client là mã của riêng VPS: khoá bằng `fcntl.flock`, đổi `current` bằng cách `rename` một symlink đè lên symlink khác, mode tệp POSIX — Windows không có cả ba. |
| 2 | `test_vps_slots`: hai test về khoá của khe | Cần `flock(1)` thật (util-linux): hai lượt tranh một khoá. |
| 1 | `test_switch`: chờ khoá production | Như trên. |
| 2 | `test_production_record`, `test_vps_production`: "thư mục không ghi được" | `chmod 555` không lấy được quyền ghi thư mục trên Windows (Git Bash chạy quyền cao còn ghi xuyên cả ACL cấm — đã thử `icacls /deny`). Trên Linux chỉ bị bỏ qua khi chạy bằng root, như trước. |

Quy tắc khi viết hay sửa test của script (`tools/hermetic.py`):
- **Bỏ qua theo thứ thật sự thiếu, không theo tên hệ điều hành**: `@needs("bash", "git")`, `@needs("flock")`,
  `@needs_gnu_sed()`, `@needs_read_only_directories()`; symlink của bộ dựng cảnh tạo qua `symlink(self, …)` (tài khoản
  Windows không được tạo symlink ⇒ test bị bỏ qua và nói vậy).
- **Bài nâng cấp của `test_stage`** (`--upgrade-from`, bảy test) checkout commit cũ — commit không có `stage.sh` — ngay
  dưới `stage.sh` đang chạy: git phải xoá rồi ghi lại một tệp đang mở. POSIX cho; Windows không xoá tệp đang mở (lần
  checkout sau hỏng: `unable to create file … File exists`; chạy thẳng thì 5 test đỏ và **2 test xanh vì lý do sai** —
  chúng chờ lượt hỏng sẵn, trong khi cây làm việc đã không còn nguyên). Trên hệ như vậy (`removes_open_files()` trả
  `False`), và chỉ cho lượt nâng cấp, test đưa cho bash **nội dung** của `stage.sh` qua stdin (`bash -c 'eval "$(cat)"'
  deploy/scripts/stage.sh …`: cùng `$0`, cùng tham số) thay vì chính tệp; mọi phép kiểm giữ nguyên, nhánh Linux giữ
  nguyên. Thứ lượt đó không cho thấy được — bash chạy tiếp một script bị thay ngay dưới chân — thì không lượt nào trên
  Windows cho thấy được; CI trên VPS thấy.
- `workstation_tools(thư_mục)` đặt bản thế **chỉ khi máy không có**: `python3` (chạy `python` của máy ở chế độ UTF-8, như
  `python3` trên VPS) và `flock` (cho qua ngay — chỉ dành cho script lấy khoá khi không ai tranh; test về chính cái khoá
  thì đòi `flock` thật). CI trên VPS có cả hai nên không bao giờ nhận bản thế.
- **Tham số tới script đi qua `argv(...)`**: `subprocess.run(argv("bash", script, *tham_số), …)`. Trên Windows một tiến
  trình được khởi động bằng MỘT dòng lệnh; Python chỉ bọc nháy những từ có khoảng trắng, rồi Git Bash (MSYS) đọc lại dòng
  đó theo luật riêng: từ để trần mà có dấu nháy thì mất nháy và nuốt luôn từ đứng sau (`a'b next` thành `ab next`, `a"b`
  thành `a\b`), còn `*`, `~`, `{a,b}` bị khai triển. Test đưa cho script một từ "phải bị từ chối" khi đó thấy một từ
  KHÁC bị từ chối — và xanh. `argv` viết mọi từ trong nháy kép; trên Linux nó trả đúng danh sách như cũ.
- Đường dẫn: script chạy dưới Git Bash thấy `HOME` ở dạng của MSYS (`/tmp/…`); test so với `seen_by_bash(path)` (hỏi
  `cygpath`, không đoán) — trên Linux đó là chính đường dẫn ấy. `docker` giả (`staging_stand_in.py`) ghi LF trên mọi máy:
  bản cũ ghi CR LF trên Windows, script mang cả CR trong từng từ đọc được (id của `docker ps -q` đưa cho `docker stats`).
- **Mọi tệp test ghi ra cho script đọc đều `write_text(…, newline="\n")`**: lớp văn bản của Python ghi CR LF trên
  Windows. `bash` của Git for Windows tự bỏ CR ở cuối dòng script và cuối phép thế lệnh nên kết quả chưa từng khác —
  nhưng đó là sự dễ dãi của một bản `bash`, không phải hành vi của script; byte đưa cho script phải là byte CI đưa.
- **Không test nào được yếu hơn ở máy trạm so với trên Linux.** Chỗ buộc phải rẽ theo máy thì nhánh Linux giữ nguyên;
  thứ không chạy trung thực được thì bỏ qua và nói rõ lý do, không sửa phép kiểm cho qua.
- Vẫn đúng như trước: **cổng gộp là CI trên VPS** — máy trạm nay thấy gần hết, không phải tất cả.

`tools/vps.sh` từ chối chạy khi thư mục làm việc còn thay đổi chưa commit — VPS luôn chạy đúng thứ git đã ghi.

**Container nháp** (thử nghiệm tay, đo đạc): luôn `--network none`, nhãn `platform.scratch=1`, dữ liệu trên `--tmpfs`, và
xoá bằng **`docker rm -f -v`**. Image `postgres` khai báo `VOLUME`; xoá thiếu `-v` thì để lại một volume vô danh (đã dính
2026-10-05: 39 MB sót lại sau một lần thử). Kiểm sau mỗi đợt: `docker ps -a --filter label=platform.scratch=1` và
`docker volume ls` chỉ còn `platform_*`.

**Triển khai (P4.3, THIET-KE-P4 §4.7)** — `deploy.sh` (production) và `stage.sh` (staging) cùng đi qua
`deploy/scripts/rollout.sh`:
- **Nhãn image theo nội dung** (`tools/service_tags.py`): `platform/<dịch vụ>:<commit cuối cùng chạm vào đầu vào của dịch vụ đó>`
  — project, các project nó tham chiếu, `global.json`, `Directory.*.props`, `.editorconfig`, `Dockerfile`, `.dockerignore`.
  Commit chỉ sửa docs/e2e/deploy thì **không** dịch vụ nào đổi nhãn; chỉ sửa `api` thì chỉ `api` (và `migrator`, `worker`
  nếu chung project) đổi. Xem nhãn: `python tools/service_tags.py`; đầu vào của một dịch vụ: `--inputs gamehost`.
- `rollout.sh`: build image **còn thiếu** (mỗi nhãn một lần; staging và production dùng chung kho image trên VPS) →
  `compose up --no-build --wait postgres` → **`migrator` chạy MỘT MÌNH, tới khi xong** (`up -d --no-build --no-deps
  migrator`; log của nó được in ra với tiền tố `migrator: `; mã thoát lấy bằng `docker wait`) — hỏng thì **dừng ngay ở
  đó, chưa đụng tới thứ gì đang phục vụ** → `compose up --no-build --no-deps --wait api worker admin caddy` (Compose chỉ tạo lại
  dịch vụ đổi nhãn/cấu hình; **không bao giờ** `--remove-orphans`) → `caddy reload` (không đổi gì thì không làm gì) →
  `gamehost.sh deploy` → `verify-revision.sh` → **`game-probe.sh`** (game có CHẠY không — mục ngay dưới).
  **Vì sao đúng thứ tự đó** (soát P5.6 vòng 3, M3-1; sửa 2026-10-10). Trước đó cả năm dịch vụ đi trong MỘT lệnh `up`.
  Compose v2 làm một lệnh `up` thành hai pha: TẠO rồi KHỞI ĐỘNG. Ở pha tạo, dịch vụ nào đổi nhãn thì container mới được
  tạo và container CŨ bị **dừng rồi xoá ngay**; điều kiện `depends_on: service_completed_successfully` chỉ được chờ ở pha
  khởi động. Migration nằm trong `Platform.Infrastructure` — đầu vào của `api`, `worker` lẫn `migrator` — nên hễ có
  migration chờ áp là nhãn cả ba cùng đổi: `api` và `worker` cũ đã bị dừng-xoá **trước khi `migrator` kịp chạy**. Hệ quả:
  REST trả 502 và bộ chuyển outbox đứng suốt lúc `migrator` chạy (tới ~90 s khi nó nhường một bản sao lưu); `migrator`
  thoát lỗi thì `api`/`worker` mới nằm lại ở trạng thái `Created` (`restart: unless-stopped` không khởi động container
  chưa từng chạy) cho tới lần triển khai thành công kế tiếp. Không có migration chờ thì cũng mất thêm: mọi lệnh `up` đều
  **khởi động lại** container `migrator` đã thoát, và `api` mới phải chờ nó chạy xong (số đo V10 của chính repo: triển khai
  chỉ-`api`, `api` vắng 41 s). *Nguồn:* phần về Compose là đọc từ cách Compose v2 làm (tạo mới → dừng cũ → xoá cũ → đổi
  tên; chờ phụ thuộc ở pha start; `--no-deps` thì không khởi động cũng không chờ phụ thuộc) — **chưa chạy lại được trên
  máy viết code**; bài `tools/vps.sh migrator-drill` trên staging cho thấy tận mắt. Phần về thứ tự lệnh của `rollout.sh`
  có test (`tools/test_rollout.py`).
  Ba điều phải giữ khi sửa script này: (1) `migrator` không bao giờ đứng chung một lệnh `up` với dịch vụ đang phục vụ;
  (2) lệnh `up` của `api worker admin caddy` phải có `--no-deps` — thiếu nó, Compose chạy lại `migrator` lúc `api`/`worker` cũ
  đã bị dừng, và `migrator` hỏng lúc đó lại bỏ chúng ở `Created` (`depends_on` trong `compose.yml` vẫn để nguyên, cho
  những lệnh `up` không phải của script); (3) `migrator` chạy bằng `up`, không bằng `run --rm`: container
  `…-migrator-1` (đã thoát, đúng nhãn) phải còn lại — `stage.sh` ghi image của nó vào bản ghi PASS (đủ sáu image), và
  `docker logs …-migrator-1` còn đọc được lần chạy cuối.
- **Bước cuối của rollout: game có CHẠY không** — `deploy/scripts/game-probe.sh <project>` (soát P5.6 vòng 4; production lẫn
  staging, vì cả hai đi qua `rollout.sh`). "Stack chạy đúng commit" (`verify-revision.sh`) **không** phải "game chạy": một
  game host không bao giờ lấy được quyền lái vẫn là container healthy, đúng revision. Bước này **chỉ đọc**: một câu `SELECT
  game_id FROM game.game_switch` (hỏi DB **game nào có công tắc** — không game nào được ghi tên trong script) rồi với từng
  game, lệnh `game-status <id>` của `worker`, **mỗi giây một lần nhìn**, cho tới khi có lời cuối. Luật (ở
  `deploy/scripts/game-probe.py`; JSON đọc **theo tên trường** bằng `python3` — không dùng `jq`; mã thoát của worker lấy từ
  `game_status.py`):
  - `game-status` trả lời (mã 0); **có người lái**: `lease` khác null, `held`, **không** `offered`, `epoch ≥ 1`;
  - game **mở** thì phải **đang chạy**: ván mới nhất đang nhận cược, hoặc vừa đổi trạng thái chưa quá **30 s**
    (Tài Xỉu: quyết toán 9 s sau khi đóng, ván kế mở sau 15 s);
    - **game Live** (ván ở `game.live_bet_round`: `game-status` trả trường `cadence` — từ 2026-11-26, chỉ game Live có) giữ theo nhịp
      của chính bàn: chưa quá **max(30 s, 2 × p95** thời gian ván ở đúng trạng thái đó, trong 200 ván gần nhất**)** — "đóng" là chờ kết
      quả Dealer, "có kết quả"/"huỷ" là chờ ván kế. Dưới **20** ván đã quyết toán, hoặc worker cũ không có `cadence` ⇒ 30 s. Ví dụ đo
      26/11: Roulette C5 (435) "đóng" p95 58,4 s ⇒ ngưỡng 116,8 s (30 s cũ đã báo nhầm lúc deploy bước 10); "có kết quả" p95 10 s ⇒ 30 s.
    - **Worker vừa khởi động** (feed Live chạy trong worker; sau khi khởi động, một socket được tới 180 s mới bị bỏ —
      `GameSilence.FirstLimit`): ván **Live** đứng quá ngưỡng khi worker chưa đủ **240 s** tuổi (đồng hồ của câu trả lời trừ
      `StartedAt`) thì **CHỜ**, không tính là lần hỏng; hết 240 s mà vẫn đứng ⇒ nhìn lại 10 lần như thường rồi **HỎNG**. Chỉ game
      Live; worker đã từng **tự** khởi động lại (`RestartCount` > 0) thì không được chờ;
  - **worker** (`docker inspect`, một lần mỗi lượt nhìn và một lần sau lần nhìn cuối, mỗi lần tối đa 30 s:
    `{{.State.Status}} {{.RestartCount}} {{.State.StartedAt}}`) **không chạy**, **không còn** (docker: "No such object"), hoặc
    **khởi động lại trong lúc probe nhìn** (`RestartCount` hay `StartedAt` khác lần đầu biết được) ⇒ **HỎNG NGAY** mọi game còn
    chờ — lần xem sau cùng thấy khởi động lại thì hỏng cả lượt probe dù mọi game đã đạt. Không cửa sổ nào che được một worker
    khởi động lại liên tục. `inspect` lỗi vì lý do khác (daemon không trả lời kịp…) = "unknown": không nói gì về worker — không
    hỏng ngay, không so, **không mở cửa sổ**;
  - **trần**: không game nào được nhìn từ **300 s** sau câu trả lời đầu tiên của lượt probe (đồng hồ DB trong câu trả lời) trở đi,
    hay quá **330 lần nhìn** (khi đồng hồ không nói gì mới); và cả bước tối đa **360 s** thời gian thật của chính script (kể cả lần
    nhìn hết giờ không có câu trả lời). Tới trần: game đóng còn "chưa nói được" (dưới đây) ⇒ **ĐẠT** kèm `CANNOT TELL YET`, như khi
    hết thời gian chờ nó xin; mọi game khác chưa có lời cuối ⇒ **HỎNG** ("the probe's wait ran out" / "the probe's 360 s ran
    out"). Bước probe vì vậy không bao giờ quá ~6 phút;
  - game **đóng** là **tạm dừng có chủ đích** ⇒ **ĐẠT**, trừ đúng một trường hợp: `switch_unknown_to_driver` = **`true`**
    (có ván mở SAU khi công tắc đóng — host đang lái không biết công tắc) ⇒ **HỎNG**. `false` ⇒ đạt. **`null`, hoặc không có
    trường đó** (worker cũ) = "chưa nói được", **không bao giờ coi là `false`**: bước này **chờ**, tối đa bằng đúng con số
    `game-status` tự nói (`tell_after_seconds`, đọc từ câu trả lời — không phải hằng số của script) **+ 3 lần nhìn**, rồi
    **đạt** và in **`CANNOT TELL YET`** — đó là trường hợp duy nhất một host cũ còn có thể đang lái: xem lại bằng tay trước
    khi tin là game đã dừng. Câu trả lời **không có** `tell_after_seconds` thì không có gì để chờ theo: đạt ngay, và nói rõ.
  - Thứ gì hỏng thì được **nhìn lại 10 lần nữa (≈ 10 s)** rồi mới hỏng hẳn: quyền lái vừa được trao tay giữa hai màu, một
    ván nằm giữa hai ván.

  **ĐẠT trông thế nào** (stdout): mỗi game một dòng — `game-probe: game 100 moves: open, driven by <host> (epoch N, for
  … s), round #… open for … s`, hoặc `… is paused on purpose: closed by <ai> at <lúc nào>; driven by …, which honours the
  switch`, hoặc `… is paused: … — CANNOT TELL YET …` — rồi `game-probe: PASS <project>: N game(s) with a switch, …`.
  **HỎNG trông thế nào** (stderr; `rollout.sh` thoát 1 ⇒ `deploy.sh`/`stage.sh` hỏng): `game-probe: FAIL game <id> does not
  move — <điều nó thấy> — at the last of 11 looks, a second apart`, với <điều nó thấy> là một trong:
  `nobody drives it: it has no lease` · `… the lease of <host> is not held` · `… its lease was never taken (epoch 0)` ·
  `its lease is on offer by <host> and nobody has taken it: a hand-over that has not finished` · `open and driven by …, and
  it has no round` · `open and driven by …, and its newest round #… settled for 45.0 s: no round has followed in 30 s` ·
  `open and driven by …, and its newest round #… closed for 200.0 s: no round has followed in 116.8 s (a live game: twice its
  198 settled rounds' 95th percentile closed, 58.4 s)` · `the worker restarted while the probe looked (RestartCount 0 then 1,
  started at … then …) — at look N, which saw: …` · `the worker's container is not running (docker inspect says exited) — at look
  N …` · `the worker's container is not there (docker inspect: no such container) — at look N …` (ba lời này hỏng ngay, không đợi
  11 lần) · `… — the probe's wait ran out 300 s after its first answer, by the database's clock, its word not final` · `… — the
  probe's 360 s ran out, its word not final` · và một dòng cho cả lượt: `game-probe: FAIL <project>: the worker restarted while the
  probe looked (…) — at the probe's last look at it, after its games` ·
  `closed by … at …, and round #… open for … s: a round opened AFTER the switch was closed — the host that drives it (…)
  does not know the switch` · `game-status exited 4 (the worker could not run the command: …); it said: <dòng đầu stderr
  của lệnh>` (cũng vậy cho mã 1 — `docker exec` không vào được container; 2 — worker không có lệnh; 3 — game không có công
  tắc; 124 — một lần nhìn quá 30 s). Hoặc, khi không hỏi được gì: `game-probe: FAIL <project>: the database did not say
  which games have a switch (11 asks …)` · `… no game has a switch row (game.game_switch is empty) …`.

  **Khi nó hỏng thì stack đang ở trạng thái nào, và làm gì** (script in đúng những điều này, bằng tên container của stack
  đó): **mọi thứ ĐÃ được triển khai** — migration đã áp, `api`/`worker`/Caddy/game host chạy commit mới, `verify-revision`
  vừa đạt — và **không có gì được hoàn tác, script không tự làm gì thêm**. Qua `tools/vps.sh deploy`, `production.commit`
  vẫn ghi `unknown <commit>` (không phát hành được client mới) cho tới khi một lần deploy hoặc rollback đi trọn. Người vận
  hành: (1) nhìn lại — `docker exec platform-worker-1 dotnet Platform.Worker.dll game-status 100` — và đọc log game host;
  (2) cần game đứng yên trong lúc xem: **công tắc** (`… game-switch 100 close --by <tên> --note <lý do>`; game bị thấy
  đang đóng mà lẽ ra phải chạy: `… open --by <tên>`); (3) lùi: `tools/vps.sh rollback <commit production chạy trước đó>`
  — image cũ **chưa bị dọn** (bước dọn image của `deploy.sh` nằm SAU rollout nên chưa chạy). Khi game đã chạy lại, gõ lại
  đúng `tools/vps.sh deploy`: không container nào bị tạo lại, bước này hỏi lại, và commit được ghi nhận. Hỏi lại bằng tay,
  không triển khai gì: trên VPS `cd /opt/platform && bash deploy/scripts/game-probe.sh platform` (staging:
  `cd ~/stage && bash deploy/scripts/game-probe.sh platform-staging`).

  **Giới hạn phải biết:** (a) luật này là hình dạng của **Tài Xỉu** — game có quyền lái (`game.lease`) và ván (`game.round`).
  Game P6 nào được thêm dòng công tắc mà **không** có lease sẽ bị bước này báo `nobody drives it` cho tới khi `game-status`
  biết nói về loại game đó: phải sửa luật **cùng lúc** với migration thêm game. (b) Phần **chờ** cần `tell_after_seconds`
  nằm trong câu trả lời của **`game-status`**: worker của nhánh sửa vòng 5 (`p5/review-fixes-r5`) có — cả hai lệnh kết thúc
  bằng `"switch_unknown_to_driver":true|false|null,"tell_after_seconds":<số>|null` rồi `"warning"` / `"pending"`; test của
  bước này chạy trên **ba dòng thật** của worker đó (`true`, `false`, `null` kèm 67 s). Worker **trước** vòng 5 (`main` lúc
  viết) chỉ có con số đó ở `game-switch` và trường còn là boolean ⇒ với worker ấy bước này không bao giờ phải chờ.
  (c) Mọi lần rollout trên staging của các bài tự kiểm (`load-self-test`, `taixiu-server-self-test`, `switch-drill
  --self-test`, `migrator-drill`) giờ cũng kết thúc bằng bước này: một host đột biến mà **không lấy được quyền lái trong
  ~10 s** sẽ làm chính lần rollout đó hỏng (bài tự kiểm báo "không rollout được"), không phải đỏ ở phép nó nhắm tới — chưa
  đột biến nào hiện có làm thế. (d) Test: `tools/test_game_probe.py` (luật từng lần nhìn + script thật với `docker` đóng
  thế), `tools/test_rollout.py` (thứ tự; hỏng thì không hoàn tác gì), `tools/test_stage.py` (một lần `stage` của commit mà
  game không chạy hỏng ngay ở rollout, không ghi PASS). Bản đóng thế trả lời theo kịch bản của test — nó **không** cho biết
  worker thật trả lời gì ngay sau một lần đổi màu; lần `stage` đầu tiên trên VPS mới cho thấy.
- **Bài tập `tools/vps.sh migrator-drill [--old-order]`** (`deploy/scripts/migrator-drill.sh`, ~5 phút, trên staging do
  `stage --keep` để lại; giữ khoá staging suốt lượt): dựng đúng tình huống M3-1 — một lần rollout mà `migrator` nhường đủ 60
  lần rồi bỏ cuộc — và xét xem mọi thứ đang phục vụ có còn phục vụ không.
  - **Làm `migrator` bỏ cuộc, chỉ trên staging và không để lại gì:** (1) một commit thử trong checkout staging (không bao
    giờ đẩy lên) thêm một tệp vào project của `api` và của `worker` ⇒ nhãn hai dịch vụ đổi, như mỗi khi có migration;
    (2) dòng mới nhất của `"__EFMigrationsHistory"` trên DB staging được lấy ra ⇒ migration đó "chờ áp" trở lại; (3) một
    phiên của bài tập giữ bảng đó ở chế độ ACCESS SHARE, như `pg_dump` ⇒ `migrator` xin ACCESS EXCLUSIVE trước khi áp gì
    (EF Core), nhường 60 lần (~90 s) rồi thoát lỗi — không câu lệnh nào của migration được chạy.
  - **Nhìn mỗi giây một lần** trong suốt lượt và ba lần sau đó: container của `api` và `worker` (id + trạng thái), và `api`
    có trả lời không (`wget http://api:8080/health/version` từ container Caddy, đúng tên mà Caddy gọi).
  - **Phán quyết** (7 phép, `verdict.txt`): rollout hỏng ở `migrator` sau 60 lần nhường · rollout tự nói "the migrator did
    not complete … STOPPED before anything else was touched" · bài tập có nhìn trong lúc `migrator` nhường (ít nhất một lần
    cho mỗi hai lần nhường) · `api` và `worker` **vẫn là đúng container cũ, đang chạy, ở mọi lần nhìn** · `api` trả lời ở
    mọi lần nhìn · màu `gamehost` và Caddy không bị đụng · staging đã về đúng checkout, dòng migration đã có lại.
  - **Dọn dẹp dù kết quả thế nào** (kể cả script thoát giữa chừng): kết thúc phiên giữ bảng (`pg_terminate_backend`; nếu
    script bị giết hẳn thì phiên đó tự hết sau 30 phút), đặt lại dòng migration, checkout về commit gốc và rollout lại,
    xoá hai image dựng cho commit thử. Còn nghi ngờ thì `tools/vps.sh stage --keep` lại: DB staging luôn dựng mới.
  - **`--old-order`** — bài tự kiểm của chính bài tập, đồng thời là bằng chứng M3-1 trên staging: commit thử mang thêm
    `rollout.sh` với MỘT lệnh `up` như trước 2026-10-10. Phán quyết khi đó **phải đỏ đúng ba phép** — "the rollout said
    that the migrator did not complete", "the api and the worker stayed the containers they were", "the api answered at
    every look" — và không phép nào khác; mã thoát 0 khi đỏ đúng như vậy. Nếu nó không đỏ như vậy thì Compose trên VPS
    **không** làm như đã đọc ở trên: xem lại "Vì sao đúng thứ tự đó" trước khi tin bất cứ điều gì trong mục này.
  - **Chạy lại khi:** sửa `rollout.sh`, sửa `depends_on`/`restart` trong `compose.yml`, sửa `Platform.Migrator` hay
    `LiveMigration`, hoặc **nâng cấp Docker/Compose trên VPS** (thứ tự của một lệnh `up` là của Compose, không của repo).
  - Tệp: `~/load-reports/migrator-drill-<giờ UTC>/` — `rollout.log` (có các dòng `migrator: …`), `migrator.log`,
    `samples.txt`, `back.log`, `verdict.txt`. Test của script: `tools/test_migrator_drill.py` — script thật cùng
    `rollout.sh`, `gamehost.sh` thật, `docker` giả; điều Compose làm với `api`/`worker` ở mỗi thứ tự là **kịch bản của
    test**, không phải thứ được chạy thật (đó là việc của bài tập trên staging).
- **`gamehost` chạy theo màu** (`gamehost-blue` / `gamehost-green`, chung bí danh mạng `gamehost`). Trạng thái màu nằm ngoài
  checkout: production `/home/deploy/deploy-state/platform-gamehost.env`, staging `~/staging/gamehost.env`. Nhãn gamehost
  không đổi (và màu đang phục vụ đang chạy) ⇒ **không đụng** tới nó: không socket nào rơi. Đổi ⇒ màu nghỉ chạy nhãn mới, healthy,
  đúng revision ⇒ rồi mới SIGTERM màu cũ: xả êm, mọi socket nhận 1012 rải trong 10 s, client nối lại sang màu mới. Màu cũ được
  **dừng, không xoá**: `docker logs <project>-gamehost-<màu>-1` còn đọc được tới lần màu đó chạy lại. Hỏng trước bước SIGTERM ⇒ màu
  mới bị gỡ, màu cũ không bị đụng.
- **Đổi màu bằng tay** (khởi động lại gamehost không rơi socket, cùng nhãn): `tools/vps.sh switch`
  (`deploy/scripts/switch.sh`, chạy dưới khoá production và chỉ khi checkout triển khai đứng đúng commit trong
  `~/deploy-state/production.commit`; màu mới dựng từ tệp của checkout). Dòng lệnh ssh gõ tay trước đây không giữ khoá:
  chạy giữa lúc đang triển khai, nó dựng màu từ checkout đang bị dời (soát P4.6 vòng 2).
  **Không bao giờ** gọi `docker compose up` trần lên `gamehost-*`: nó có thể tạo lại màu đang phục vụ ngay dưới các socket (rủi ro R7).
- **Quay lui** = `tools/vps.sh rollback <commit của main>`: cùng cổng (PASS staging của commit đó **cùng client đang sống**),
  cùng rollout; nhánh `main` giữ nguyên. Image của nó phải CÒN, đúng ID trong bản ghi PASS: dọn image sau mỗi lần deploy
  (`deploy/scripts/prune-images.sh`) giữ 5 image mới nhất mỗi kho, mọi image container đang dùng, image production chạy
  TRƯỚC lần deploy đó, và image mà bản ghi PASS của 10 commit production gần nhất nêu (`~/deploy-state/production.history`,
  do `tools/vps.sh` ghi qua `deploy/scripts/production-record.sh`: mười dòng là mười commit KHÁC NHAU — một commit triển khai lại
  thì dời xuống cuối, không thêm dòng; P4.6 vòng 5: mỗi lần triển khai lại hay đảo qua lại lúc sự cố chiếm một dòng, và commit
  cũ nhất mất bảo vệ). Trước P4.6 vòng 3 lượt tải và tự kiểm build image thải vào cùng kho, image của commit trước bị dọn
  ngay cuối lần deploy thay nó ⇒ quay lui bị từ chối tới khi stage lại. Bản ghi trước P4.6 không nêu image: thiếu thì build
  lại từ commit đó. Bản ghi PASS cũng vậy: `stage.sh` giữ 100 bản mới nhất CỘNG mọi bản của các commit đó
  (`deploy/scripts/prune-records.sh`, cùng quy tắc 10 commit) — đếm riêng số lượng, một hai tuần stage dày đã xoá chúng, cổng
  quay lui từ chối (P4.6 vòng 4). Và production giữ BẢN SAO của bản ghi các commit của nó ở `~/deploy-state/records/` (chép mỗi
  lần deploy/rollback, bỏ khi commit rời mười commit gần nhất) — cổng, `client_release.py` và việc dọn image đọc cả đó: `stage.sh`
  của một commit CŨ (chạy để có PASS cho một lần quay lui, dưới đây) chỉ giữ 50 hay 100 bản mới nhất, không biết luật trên
  (P4.6 vòng 5). Dưới khoá production, sau cổng và TRƯỚC khi checkout deploy dời, `deploy`/`rollback` chép MỌI bản sao về
  `~/stage-results/` chỗ nào thiếu hoặc không nêu đúng cặp của nó (bản ghi của staging nêu đúng cặp thì giữ — có thể mới hơn);
  mỗi bản chép ghi trọn rồi mới đổi tên: `deploy.sh` chạy cổng và việc dọn image của CHÍNH commit đích, mà ở commit cũ hơn bản
  sao, cả hai chỉ đọc `~/stage-results/` (P4.6 vòng 6: cổng của công cụ cho qua nhờ bản sao, cổng của đích từ chối khi checkout
  đã dời — production đứng ở `unknown`, file Caddy của đích dưới container cũ; vòng 7: chỉ chép cho đích thì việc dọn image
  của đích bỏ bảo vệ image của các commit khác trong mười commit, và một bản ghi hỏng không bao giờ được sửa).
  Còn hở: cặp chỉ đổi client (`tools/vps.sh client`) không được chép — nó chỉ được giữ trong `~/stage-results/` theo luật
  của `stage.sh` hiện tại; mất thì cổng từ chối, stage lại cặp đó. Giai đoạn chuyển tiếp: quay lui về một commit CŨ HƠN `a327136` chạy `deploy.sh` của chính
  nó, với cách dọn cũ (5 mới nhất + đang dùng) — image của các commit P4.6 trở về sau có thể mất, tiến lại phải `stage` lại. Bị từ chối vì
  thiếu PASS ⇒ `git checkout <commit>` + `tools/vps.sh stage` (phục vụ client đang sống) rồi về `main` chạy lại `rollback`.
  (Trước P4.6 tài liệu ghi "`git checkout` rồi `deploy`" — không chạy được: `deploy` từ chối HEAD rời và đẩy `main` không ép.)
  Cũng bị từ chối khi: commit đó cũ hơn bản triển khai hai màu (thiếu `deploy/scripts/gamehost.sh` — `deploy.sh` của nó chạy
  gamehost như một dịch vụ đơn bên cạnh hai màu đang chạy); hoặc DB production đã chạy migration mà commit đó không biết
  (`stage-gate.sh --knows`, kiểm cả trước lẫn dưới khoá: nó qua staging trên schema của chính nó, bộ migrate không bao giờ
  lùi). Phép kiểm từ ngoài (nhãn của api) tính bằng `service_tags.py` của chính commit đó (P4.6 vòng 2).
  Cổng còn từ chối khi DB production có volume mà mất container (đã xoá tay, tạo lại hỏng giữa chừng): không đọc được
  migration của nó thì không coi là VPS mới (P4.6 vòng 3).
- **Production = một CẶP** (commit server ở `/opt/platform`, bản client ở `/srv/client/current`). Mỗi thay đổi một nửa —
  `deploy`, `rollback`, `client`, `client-rollback` — chỉ được tới cặp **đã qua staging cùng nhau**
  (`deploy/scripts/stage-gate.sh`; `client_release.py` kiểm y vậy): bản ghi `~/stage-results/<commit>.<client>.json` hay bản
  sao production giữ của nó (dưới đây) (bản ghi cũ
  `<commit>.json` trước P4.6 vẫn được đọc, đúng client nó ghi). Bản ghi còn ghi **ID các image** mà container staging thật sự
  chạy (`"images":{"platform/api:<nhãn>":"sha256:…", "caddy:2": …}`); cổng của server từ chối khi một tên:nhãn trên VPS không
  còn trỏ đúng ID đó — bị dọn rồi build lại từ image nền đã trôi (`sdk:10.0`, `aspnet:10.0-…` nổi theo bản vá) thì không còn
  là thứ staging đã thử ⇒ `stage` lại commit đó (P4.6 vòng 2). Bản ghi cũ không có `images` thì như trước. Image `platform/*`
  đặt `pull_policy: never`: thiếu thì hỏng ngay, không bao giờ kéo tên trùng từ Docker Hub. Thứ tự phát hành có cả server lẫn client: **server trước**
  (`stage` → `deploy` → `client-stage` → `stage --client <id>` → `client`) nếu client cũ chạy được với server mới; **client
  trước** (`client-stage` → checkout commit production → `stage --client <id>` → `client` → về commit mới → `stage` → `deploy`)
  nếu client mới chạy được với server cũ. Bốn lệnh đó xếp hàng qua **khoá production** (`~/deploy-state/production.lock`), lấy
  TRƯỚC khi checkout deploy dời; staging có khoá riêng (`~/staging/.lock`), cũng lấy trước khi checkout staging dời (P4.6
  vòng 1: một lượt chờ khoá từng dời checkout dưới chân lượt đang chạy, lượt đó ghi PASS cho commit nó không hề build). VPS
  mới tinh (chưa có `/opt/platform`): client đầu tiên lên không cần bản ghi; lần `deploy` đầu cần PASS với client đó.
- **Commit production đang chạy** = `~/deploy-state/production.commit`: `tools/vps.sh deploy|rollback` ghi `unknown <commit>`
  TRƯỚC khi dời checkout, và ghi commit chỉ khi `deploy.sh` (rollout + `verify-revision.sh`) xong; cổng của `client` /
  `client-rollback` đọc bản ghi này, không đọc HEAD checkout (P4.6 vòng 2: deploy hỏng nửa chừng — api/worker mới, gamehost
  cũ — đã dời checkout, cổng cũ ghép client với commit production không chạy). `unknown …` ⇒ mọi thay đổi client bị từ chối
  tới khi `deploy` hoặc `rollback <commit cũ>` đi trọn. Chưa có bản ghi mà đã có `/opt/platform` (production dựng trước P4.6)
  ⇒ `tools/vps.sh rollback <commit đang chạy>` một lần: triển khai lại y nguyên (rollout không đổi gì) và ghi bản ghi.
- `client`, `client-rollback`, `rollback` luôn chạy **từ main** (công cụ mới: cổng cặp, khoá production, bản ghi commit). Cần
  PASS cho một commit trước P4.6 thì `stage` của chính nó (công cụ cũ) ghi bản ghi kiểu cũ `<commit>.json`, đè lên bản trước;
  mỗi lượt `stage` của công cụ mới sao bản ghi kiểu cũ sang bản ghi cặp trước, nên cặp cũ không mất bằng chứng — CHỈ khi có
  một lượt công cụ mới chạy xen giữa: hai lượt `stage` bằng công cụ cũ của cùng một commit liền nhau (khác client) thì bằng
  chứng của cặp trước mất (chỉ thành từ chối, không bao giờ thành cho qua) ⇒ trước mỗi lượt công cụ cũ, chạy một lượt `stage`
  bằng công cụ mới (P4.6 vòng 3). Công cụ cũ lấy khoá staging SAU khi dời checkout: đừng chạy song song với lượt khác.
- **Khẳng định** — exit 0 của `docker compose` **không** đủ (đã từng exit 0 mà container cũ vẫn chạy): `verify-revision.sh
  <project> <tệp trạng thái màu>` đòi `api`, `worker` đúng nhãn của chúng, màu đang phục vụ đúng nhãn `gamehost`, không gamehost
  nào khác chạy, Caddy chạy **đúng** Caddyfile của checkout (so cấu hình đang nạp với bản Caddy adapt từ tệp); `tools/vps.sh
  deploy` gọi `https://varder4.online/health/version` từ máy viết code và đòi đúng **nhãn của api**.
- **Caddyfile** được gắn cả **thư mục** `deploy/caddy` (không phải một tệp: git thay tệp bằng inode mới, mount một tệp thì
  container đọc mãi bản cũ — production đã chạy Caddyfile cũ như vậy tới P4.3). Mỗi rollout `caddy reload`; socket đang mở giữ
  cấu hình cũ 5 phút (`stream_close_delay`) rồi bị đóng (1001) và client nối lại ⇒ đổi Caddyfile thật thì làm lúc vắng.

**Migration chạy bên cạnh game đang sống** (soát P5.6 vòng 2: M2-2, D2-S3). Mỗi lần triển khai, `migrator` chạy **trong lúc
màu cũ của `gamehost` vẫn phục vụ**: người chơi vẫn đặt cược, người lái vẫn đóng cược và quyết toán. Một câu lệnh đang **chờ**
khoá thì mọi câu lệnh tới sau cần khoá xung đột với nó cũng phải chờ theo — kể cả của game. Vì vậy `migrator`
(`LiveMigration`) không bao giờ chờ lâu:
- Mọi migration chạy dưới **`lock_timeout` = 500 ms**. Mức này thấp xa mức game cảm thấy (gia hạn quyền lái được 2 s, người
  lái tự rào ở 6 s, vai trò runtime tự bỏ khoá sau 5 s) và thấp hơn `deadlock_timeout` của máy chủ (1 s mặc định; không chỗ
  nào trong `deploy/` đổi). Nhờ vế sau, khi migration đụng một giao dịch của game lấy hai bảng theo thứ tự ngược với nó
  (đóng cược ghi `game.bet` rồi `game.round_player`; V009 gắn trigger theo thứ tự ngược lại), migration **nhường** trước
  khi PostgreSQL kịp xét deadlock: bước đóng cược đi tiếp, không ai bị chọn làm nạn nhân.
- Migration không lấy được khoá (`55P03`) hoặc thua deadlock (`40P01`) thì rollback trọn rồi **thử lại** sau 1 s, tối đa
  **60 lần** (khoảng 1,5 phút). EF Core 10 áp **mỗi migration một giao dịch riêng** (đã đọc mã nguồn 10.0.12, có test trên
  PostgreSQL), nên migration đứng trước cái phải nhường vẫn là đã áp, và lần thử sau đi tiếp từ đúng cái dở.
- Không có migration nào chờ áp — đa số lần triển khai — thì `migrator` **không xin khoá nào**, kể cả khoá bảng lịch sử
  của EF: một bản sao lưu đang chạy không chặn được lần triển khai như thế.
- **Luồng nền rồi luồng dòng** (B4, 2026-12-15; `docs/KE-HOACH-TAI-CAU-TRUC.md` §2.5): bộ chạy kiểm dấu cổng, chạy luồng nền (bảng lịch sử
  `__EFMigrationsHistory`), đọc lại dấu cổng, rồi mới chạy luồng của dòng (`__EFMigrationsHistory_<tên>`). Mỗi luồng đi qua đúng cơ chế trên,
  với 60 lần thử của riêng nó. Hôm nay `migrator` của cả ba cổng chỉ có luồng nền: log và câu lệnh y như trước. Khi dòng có luồng (bước D),
  log thêm `Pending migrations of the line stream <tên>: …` và `The line stream <tên> is current: …`; dấu cổng sai thì không luồng dòng nào chạy.

Người vận hành thấy gì:
- **Mỗi lần nhường** là một dòng Warning trong log `migrator`: `The migration gave way to a session that holds what it must
  lock (attempt N of 60): 55P03 …; it is rolled back, and tried again in 00:00:01`. Vài dòng rồi tới `Schema is current` là
  bình thường: nó vừa nhường một giao dịch của game.
- **Hết 60 lần**, `migrator` thoát với mã khác 0 và thông báo `The migration gave way 60 times …`, kèm câu SQL tìm phiên
  đang giữ khoá. `rollout.sh` in các dòng đó (tiền tố `migrator: `), rồi `rollout: the migrator did not complete (exit N):
  STOPPED before anything else was touched …`, và thoát khác 0 — **trước** khi `api`, `worker`, `caddy` hay `gamehost` bị
  đụng tới: `migrator` chạy một mình, trước mọi thứ khác (mục Triển khai, "Vì sao đúng thứ tự đó"). Mọi thứ đang phục vụ
  chạy tiếp trên schema nó biết — REST, bộ chuyển outbox, đối soát, và game. Migration dở không được áp; những cái đứng
  trước nó thì đã áp (vì vậy mọi migration phải tương thích ngược với bản đang chạy — quy tắc bên dưới).
  Sau lần hỏng đó, như sau mọi lần triển khai hỏng: `production.commit` ghi `unknown <commit>` và checkout triển khai đã ở
  commit mới, còn container vẫn là của commit cũ — đừng khởi động lại `caddy` bằng tay lúc này (nó đọc Caddyfile từ
  checkout). Trước 2026-10-10 câu "các dịch vụ đang chạy vẫn chạy tiếp" **không đúng**: `api` và `worker` cũ đã bị Compose
  dừng-xoá trước khi `migrator` chạy (M3-1).
- **Việc cần làm:** tìm phiên giữ khoá lâu — `SELECT pid, usename, state, xact_start, left(query, 80) FROM pg_stat_activity
  WHERE xact_start < now() - interval '1 minute';` — chờ nó xong (sao lưu) hoặc đóng nó (một phiên `psql` bỏ quên trong
  giao dịch), rồi `tools/vps.sh deploy` lại.
- **Sao lưu đang chạy làm migration bỏ cuộc.** `pg_dump` giữ ACCESS SHARE trên **mọi** bảng tới khi xong, kể cả bảng lịch
  sử của EF; `migrator` nhường ngay ở bảng đó (chưa đụng bảng nào của game) cho tới hết 60 lần. **Từ 2026-10-10 (T-7) hai
  việc không chồng lên nhau được nữa** — không bên nào chờ bên nào:
  - `tools/vps.sh deploy` và `rollback` lấy **chính khoá của sao lưu** (`~/backups/.lock`, `flock -n` trên fd 6) ngay sau
    khi có khoá production, **trước** cổng dưới khoá và trước khi bất cứ thứ gì dời chỗ, và giữ nó tới hết lệnh (script
    `deploy.sh` của commit được triển khai — kể cả commit cũ không biết gì về khoá này — thừa kế fd đó). Sao lưu đang
    chạy ⇒ `refused: a backup is running (deploy/scripts/backup.sh holds /home/deploy/backups/.lock): …`, thoát khác 0;
    `production.commit`, checkout triển khai, container: **không gì đổi**. Chờ sao lưu xong rồi chạy lại đúng lệnh đó.
    (Với `deploy`, lệnh `git push` lên VPS đã chạy trước đó — như mọi lần bị từ chối dưới khoá; không hại gì: checkout
    triển khai chưa dời.)
  - `backup.sh` gặp một lần triển khai / quay lui đang chạy thì thấy khoá của chính nó đã bị giữ và thoát y như khi gặp
    một lần sao lưu khác: exit 1, stdout rỗng, không gọi `docker`, `FAIL: another backup.sh, or a deploy or rollback
    (tools/vps.sh), holds …/.lock`. Chạy lại sau (khi có lịch: lần chạy kế tiếp của lịch).
  - Phạm vi: chỉ `deploy` / `rollback` qua `tools/vps.sh`. `deploy.sh` chạy tay trên VPS **không** lấy khoá này (đường đó
    không có trong tài liệu vận hành; script đó cũng không chạy thử được trong hộp cát vì đường dẫn `.env` cố định).
    `switch`, `client`, staging và CI không chạy migration trên production nên không đụng khoá sao lưu.
  - Test: `tools/test_vps_production.py` chạy lệnh thật trong hộp cát với `backup.sh` thật (tới khoá, `docker` bị chặn):
    triển khai / quay lui bị từ chối khi sao lưu giữ khoá và không dời gì; sao lưu bắt đầu giữa lần triển khai thì thoát ở
    khoá, bắt đầu sau thì qua khoá. Máy không có `flock` (máy phát triển) dùng bản đóng thế trong chính tệp test — khoá
    theo tệp, giữ chừng nào tiến trình xin khoá còn sống; trên VPS cùng các test đó gặp `flock` thật.
- Autovacuum đang chạy trên đúng bảng cần khoá cũng làm migration nhường (nó chỉ tự rút sau `deadlock_timeout`, lâu hơn
  `lock_timeout` của `migrator`): bảng nhỏ thì mất vài lần thử.
  - Bảng lớn (`ledger.entry` 1,1 GB, `game.crowd_chunk` 1,7 GB, `ledger.transaction` 0,8 GB) có thể vacuum lâu hơn cả 60 lần thử
    (~90 s) ⇒ `migrator` bỏ cuộc, rollout dừng trước khi đụng thứ khác (hỏng an toàn; chờ vacuum xong rồi deploy lại).
  - Từ V511 (2026-11-26), 9 bảng lớn P7b xoá mỗi đêm được vacuum khoảng mỗi ngày, ngay sau lượt nén 04:30 VN. Migration nào khoá
    một trong chúng (V511 khoá cả 9) thì trước khi deploy xem có vacuum đang chạy không:
    `SELECT relid::regclass, phase, heap_blks_scanned, heap_blks_total FROM pg_stat_progress_vacuum;` — có dòng của bảng đó thì chờ.
    Thời gian mỗi lần vacuum ≥ 1 s nằm trong log Postgres (`log_autovacuum_min_duration`).
- **60 lần thử là của CẢ lượt một luồng, không của từng migration** (`LiveMigration`): ba migration của một lần triển khai (vd.
  V506 + V507 + V508) dùng chung 60 lần; luồng của dòng (khi có) có 60 lần của nó.
- **Migration KHÔNG chạy trong giao dịch — V507, V508 (2026-11-25) là hai cái đầu tiên.** Mỗi cái dựng một chỉ mục bằng `CREATE INDEX
  CONCURRENTLY` (`game.ix_card_seat_table`, `game.ix_card_round_table`, cột `table_id`; nén bàn bài đã đóng cần chúng — mục 18). Lệnh đó
  không chạy được trong khối giao dịch: EF Core commit phần trước, gửi từng câu (`suppressTransaction`, mỗi câu một lệnh), rồi mới ghi
  dòng lịch sử. Đọc và ghi `card_seat` / `card_round` vẫn chạy suốt lúc dựng (cỡ prod trên pg-test: ~0,3 s và ~0,1 s).
  - Khác migration thường: nó **chờ mọi giao dịch cũ hơn nó** — snapshot của lượt đối soát (REPEATABLE READ, ~65 s trên prod, nghỉ 5 phút
    giữa hai lượt), một phiên `psql` bỏ quên. Chờ quá `lock_timeout` ⇒ nhường như mọi migration (`55P03`, Warning ở trên), và **để lại chỉ mục
    INVALID** (không dùng để đọc, vẫn được ghi). Lần thử sau xoá nó trước (`DROP INDEX CONCURRENTLY IF EXISTS`) rồi dựng lại; dòng lịch sử
    chỉ ghi khi dựng xong. Một lượt đối soát đang chạy lúc triển khai tiêu tối đa ~45 trong 60 lần thử của lượt.
  - **Hết 60 lần ở V507/V508:** như mọi lần nhường hết (ở trên) — không gì bị đụng; triển khai lại lúc không có giao dịch dài. Trong lúc
    chờ, chỉ mục INVALID vô hại cho game, và lượt nén **không nén bàn bài nào** (phanh của mục 18: `done, card tables FAILED`, `not ready`,
    thoát 2 — mọi loại ván vẫn nén). Không dựng tay bằng `CREATE INDEX` thường (khoá ghi cả bảng: game đứng).
  - Kiểm (chỉ đọc): `SELECT c.relname, i.indisvalid, i.indisready FROM pg_index AS i JOIN pg_class AS c ON c.oid = i.indexrelid WHERE
    c.relname IN ('ix_card_seat_table', 'ix_card_round_table');` — đúng hai dòng, cả hai `t t`.
- **V551 (relay, 2026-11-28) là migration thứ ba không chạy trong giao dịch.** Nó dựng `game.ix_live_round_written_xid` bằng `CREATE INDEX
  CONCURRENTLY`, cùng cách và cùng hành vi nhường như V507/V508 ở trên. Trong lúc chờ, chỉ mục INVALID vô hại: feed vẫn ghi, game vẫn
  chạy; chỉ cổng relay (bước 3) đọc chậm hơn. Kiểm như trên với tên `ix_live_round_written_xid`.
- **Từ V550, mọi câu ghi vào `game.live_round`, `game.live_video_token`, `game.volta_match`, `game.volta_feed` tự mang dấu `written_xid`**
  (số giao dịch của câu ghi, do trigger `BEFORE` của bảng đặt — kể cả câu ghi tay bằng `psql`). Relay giao dòng đó cho server nhận ở lần
  đọc kế (`docs/THIET-KE-NGUON-LIVE-CHUNG.md` §9). **Đừng ghi tay các bảng này với `session_replication_role = replica`:** trigger không
  chạy, dòng không có dấu mới, và relay không bao giờ giao thay đổi đó. Xoá không cần dấu: mỗi server tự dọn.
- **Khoá relay cho một server nhận (V552)**, chạy trong container worker của server nguồn:
  - `docker exec <worker> dotnet Platform.Worker.dll live-relay-key add <tên>` in đúng một lần một dòng JSON có `key`. Khoá đó đi thẳng vào
    `.env` của server nhận (`LIVE_RELAY_KEY`): không vào repo, không vào log, không dán vào chat.
  - `live-relay-key revoke <tên>` thu hồi: lần gọi kế của server đó bị trả 401. Mỗi tên chỉ một khoá sống; muốn đổi khoá thì thu hồi rồi cấp lại.
  - Mã thoát: 0 xong · 3 không có gì để làm (tên đã có khoá sống · không có khoá để thu hồi) · 4 đối số sai hoặc không vào được DB.
  - Xem các server nhận (chỉ đọc): `SELECT name, created_at, revoked_at, last_seen_at FROM game.live_relay_consumer ORDER BY name, created_at;`
    `last_seen_at` ghi tối đa một lần mỗi phút.
- **Server nhận của relay (bước 4, V553):** worker ở `Live:Mode=Relay` (`deploy/compose.relay.yml`; cách dựng ở `docs/HUONG-DAN-DEPLOY.md` mục 12).
  - Chỉ một worker áp dòng mỗi DB: nó giữ khoá tư vấn phiên `0x4C495645_52454C59`. Worker thứ hai log Warning mỗi phút và không làm gì.
  - Con trỏ: `SELECT system_identifier, cursor, saved_at FROM game.live_relay_cursor;`. Đừng sửa tay. Xoá dòng này ⇒ lần đọc kế là lần đọc đầy
    đủ; dấu `relay_xid` của từng dòng cho qua những gì đã có, nên xoá không làm hại gì.
  - Dòng ghi tay ở server nhận (`psql`) sẽ bị bản mới hơn của nguồn ghi đè ở lần giao kế. Kết quả ván vẫn chỉ ghi một lần (V353): kết quả
    khác của nguồn vào `game.live_round_conflict`, không bao giờ được áp.
  - Stack nào: `deploy/scripts/relay-role.sh` (do `deploy.sh` và `switch.sh` gọi trước khi đổi gì). `.env` có `LIVE_RELAY_URL` ⇒ thêm
    `-f deploy/compose.relay.yml`. `.env` có `LIVE_RELAY_URL` trên máy chạy live monitor ⇒ dừng, `relay-role: refused: …`: gỡ dòng đó khỏi `.env`.
  - Hai thông báo đối soát mới chạy ở mọi server (prod gần như luôn 0): `…took N bets at or after its Dealer's result …, and was voided for
    that result` (ván huỷ-hoàn vì kết quả có trước giờ đóng, tiền đã hoàn đủ) và `…took N bets at or after its Dealer's lock …` (cược lọt sau
    lúc Dealer khoá, đo độ trễ relay). Thông báo, không phải vi phạm.

`lock_timeout` chỉ chặn thời gian **chờ** khoá, không chặn thời gian **giữ** khoá. Hai quy tắc khi viết migration:
- **Tương thích ngược với bản đang chạy.** Bản cũ phục vụ suốt lúc migration chạy và cả sau đó: tới khi đổi màu xong —
  hoặc mãi mãi, nếu lần triển khai dừng giữa chừng.
- **Không câu lệnh nào giữ khoá một bảng của game lâu.** `ADD CONSTRAINT … CHECK` giữ ACCESS EXCLUSIVE suốt lúc quét
  toàn bảng (đọc lẫn ghi đều chờ). Bảng lớn ⇒ tách hai migration: `ADD CONSTRAINT … NOT VALID` (khoá ngắn, không quét) rồi
  `VALIDATE CONSTRAINT` ở migration riêng (SHARE UPDATE EXCLUSIVE: đọc/ghi vẫn chạy). Bảng nhỏ (như `identity.player` ở
  V004) ⇒ một bước. Một câu lệnh làm việc lâu trên bảng lớn **giữa hai lần lấy khoá** còn mở lại khả năng một giao dịch
  của game bị chọn làm nạn nhân deadlock (nó được làm lại sau 1 s; không mất ván, không mất xu) — thêm một lý do để tách.

Test thuần chạy được ngay trên máy này — **build toàn solution trước**, vì `dotnet test` một mình không biên dịch các host:
`cd backend && dotnet build Platform.slnx -c Release && dotnet test --solution Platform.slnx -c Release --no-build`.

**Test cần PostgreSQL ngay trên máy viết code** (vòng sửa–chạy nhanh, thay cho chờ CI): một PostgreSQL nháp trên VPS, **chỉ nghe
loopback của VPS**, tới bằng tunnel SSH — không mở cổng nào ra Internet, không cài PostgreSQL lên Windows.

```bash
# trên VPS (user deploy): container nháp, dữ liệu trên tmpfs, chỉ 127.0.0.1
ssh varder4-deploy "docker run -d --name p3-debug-pg --label platform.scratch=1 --tmpfs /var/lib/postgresql   -p 127.0.0.1:55432:5432 -e POSTGRES_USER=platform_test -e POSTGRES_PASSWORD=platform_test -e POSTGRES_DB=platform_test postgres:18"
# máy viết code: tunnel (để chạy nền), rồi test như CI
ssh -o ExitOnForwardFailure=yes -N -L 55432:127.0.0.1:55432 varder4-deploy
export ConnectionStrings__PlatformTest="Host=127.0.0.1;Port=55432;Database=platform_test;Username=platform_test;Password=platform_test;GSS Encryption Mode=Disable"
cd backend && dotnet test tests/Platform.Identity.Tests/Platform.Identity.Tests.csproj
# xong việc: dọn cả hai
ssh varder4-deploy "docker rm -f -v p3-debug-pg"   # và dừng tiến trình ssh -L
```

Khác container nháp thường (`--network none`): cái này cần mạng bridge để có cổng — chỉ trên `127.0.0.1` của VPS. Mật khẩu
`platform_test` chỉ của container nháp này, không phải bí mật của hệ thật. Tunnel cũ còn sống (phiên làm việc trước
chết mà tiến trình `ssh` ở lại) giữ cổng 55432 ⇒ tunnel mới báo `Address already in use` — tìm bằng `netstat -ano | findstr 55432`
rồi dừng PID đó. Kết quả cuối vẫn phải xanh trên CI (`tools/vps.sh test`).

**Cụm PostgreSQL cục bộ trên máy viết code** (từ 2026-10-09, chủ dự án duyệt — nhiều agent chạy test cùng lúc mà không đè lên
VPS production, không làm bẩn số đo tải): PostgreSQL **18.6** bản nhị phân của EDB giải nén ở `C:\pg-test\pgsql` (không cài dịch
vụ Windows), dữ liệu `C:\pg-test\data` (`initdb -U platform_test -E UTF8 --locale=en-US`, mật khẩu `platform_test` như container
nháp), cổng **55433**, chỉ `127.0.0.1`.

```bash
# bật (sau khi máy khởi động lại) / tắt — chuyển đầu ra vào tệp: nối ống đầu ra của pg_ctl là lệnh treo mãi
/c/pg-test/pgsql/bin/pg_ctl.exe -D C:/pg-test/data -l C:/pg-test/pg.log -o "-p 55433 -c listen_addresses=127.0.0.1 -c max_connections=400" -w start > /c/pg-test/ctl.log 2>&1
/c/pg-test/pgsql/bin/pg_ctl.exe -D C:/pg-test/data -m fast -w stop > /c/pg-test/ctl.log 2>&1
export ConnectionStrings__PlatformTest="Host=127.0.0.1;Port=55433;Database=platform_test;Username=platform_test;Password=platform_test;GSS Encryption Mode=Disable"
```

- **Giữ `fsync=on`** (mặc định): tắt đi thì PostgreSQL bỏ qua `commit_delay`, bài "giết phiên giữa lúc COMMIT ghi đĩa" không bao
  giờ trúng. Cả bộ vẫn ~2 phút 45 giây.
- Máy chủ PostgreSQL trên **Windows** cắt kết nối của phiên bị `pg_terminate_backend` mà **không gửi `FATAL 57P01`** (Linux thì
  gửi): `CrashInjectionTests` đòi `57P01` chỉ khi máy chủ là Linux (`version()`), trên Windows đòi "kết nối đứt" — sổ cái phân loại
  hai trường hợp như nhau (`LedgerUnavailable`). Production và CI là Linux: **CI vẫn là phán quyết cuối**.

## 6. Stack (`deploy/compose.yml`)

| Dịch vụ | Ghi chú |
|---|---|
| `postgres` | PostgreSQL **18.6**, checksum dữ liệu **bật**, `TimeZone=UTC`, `shared_buffers=1536MB`, volume ở `/var/lib/postgresql` (image 18 đặt dữ liệu ở `/var/lib/postgresql/18/docker`) |
| `migrator` | Chạy migration EF Core một lần rồi thoát; `rollout.sh` chạy nó một mình, trước mọi thứ khác: thoát lỗi ⇒ rollout dừng, chưa dịch vụ nào bị tạo lại |
| `api`, `worker` | Image chiseled (không shell, chạy bằng user 1654), `/health/live` + `/health/ready`; healthcheck gọi chính binary với `--healthcheck` |
| `gamehost-blue`, `gamehost-green` | Như trên; hai màu (profile `blue`/`green`), chung bí danh `gamehost`, bình thường chỉ một màu chạy; SIGTERM ⇒ xả êm (1012 trong 10 s, thoát trong 75 s, Docker giết sau 90 s); chỉ khởi động qua `gamehost.sh` (mục 5). Từ P4.5: Server GC **tắt DATAS, 4 heap** (ghim trong csproj), trần **25.000 socket** mỗi màu (`Realtime__MaxSockets`; quá trần ⇒ 503 trước mọi truy vấn, `realtime.admissions\|full`), RAM 3g |
| `caddy` | TLS Let's Encrypt tự động; `varder4.online` một origin; `www` → apex (301); `http` → `https` (308); `/ws/*` tới mọi màu đang chạy (upstream động theo DNS của Docker, làm mới mỗi giây). Từ P4.5: bộ đệm chép mỗi WebSocket 4 KiB (`stream_buffer_size`), RAM 4g — Caddy **tự đặt `GOMEMLIMIT` = 90% trần** (log "GOMEMLIMIT is updated"); chạm mức đó thì bộ gom của nó chạy không ngừng (THIET-KE-P4 §12.2) |

### 6.1 Thống kê câu lệnh (`pg_stat_statements`) và cờ chẩn đoán (V503, làn vòng đời dữ liệu 2026-11-25)

Thiết kế và lý do: `docs/THIET-KE-VONG-DOI-DU-LIEU.md` §8 #10–#11. Chủ duyệt bật, gộp vào lần deploy sửa câu nhìn phòng Blackjack (V500–V502).

- **Gồm gì:**
  - cờ trong `command:` của `postgres` (`deploy/compose.yml`): `shared_preload_libraries=pg_stat_statements`,
    `pg_stat_statements.track_utility=off` (không giữ câu DDL / vai trò — migrator đặt mật khẩu `platform_app` bằng `ALTER ROLE` mỗi lần
    chạy), `track_io_timing=on`, `log_temp_files=64MB`, `log_autovacuum_min_duration=1s`, `log_lock_waits=on`;
  - V503 `CREATE EXTENSION pg_stat_statements` (không cấp gì cho vai trò runtime). `DeployConsistencyTests` và `StatementStatisticsTests`
    giữ hai phần này.
  - V516 (29/11) thu quyền PUBLIC trên mọi view và hàm của extension. `CREATE EXTENSION` để nguyên quyền mặc định của nó: PUBLIC được
    `SELECT` hai view, `EXECUTE` hàm `pg_stat_statements(boolean)`. Vì thế từ V503 tới V516, **mọi vai** (runtime, `live_monitor_reader`)
    đọc được số câu lệnh của cả cụm (chữ câu của vai khác bị ẩn, con số thì không). Không cấp lại cho ai.
  - 🔴 Sau một `ALTER EXTENSION pg_stat_statements UPDATE` (ảnh Postgres mới, bản extension mới), script của extension cấp lại PUBLIC cho
    thứ nó tạo lại. Phải chạy lại hai khối `DO` của `V516_statement_statistics_private.sql` bằng `psql -U platform_owner`. Khối thứ hai
    từ chối nếu PUBLIC còn giữ gì.
- 🔴 **Deploy đầu tiên có các cờ này TẠO LẠI container `postgres`** (`rollout.sh` chạy `up -d --no-build --wait postgres` trước migrator; cờ
  đổi ⇒ Compose tạo lại). DB đứt vài giây, mọi host nối lại; một câu tiền đang bay ra "không rõ" và được gửi lại cùng khoá như thiết kế.
  - Chạy lúc thấp điểm (04:00–06:00 giờ VN, tránh 04:30 lúc P7b nén). Lead xin chủ duyệt riêng cho lần deploy này.
  - Các deploy sau không đổi cờ thì không tạo lại `postgres`.
- **Kiểm sau deploy** (owner):
  ```bash
  ssh varder4-deploy 'docker exec platform-postgres-1 psql -X -U platform_owner -d platform -Atc "SHOW shared_preload_libraries; SHOW track_io_timing; SELECT count(*) FROM pg_stat_statements"' </dev/null
  ```
  Đúng là `pg_stat_statements`, `on`, và số dòng > 0 sau vài phút.
- **Đọc** (chỉ owner — từ V516 không vai nào khác đọc được, `StatementStatisticsTests` giữ):
  ```sql
  SELECT calls, round(total_exec_time) AS total_ms, round(mean_exec_time::numeric, 1) AS mean_ms, rows,
         shared_blks_hit + shared_blks_read AS buffers, temp_blks_written, left(query, 120)
    FROM pg_stat_statements ORDER BY total_exec_time DESC LIMIT 20;
  ```
  Đặt lại số đếm (vd. trước một phép đo): `SELECT pg_stat_statements_reset();`.
- **Lùi:** bỏ các cờ khỏi `compose.yml` và deploy (Postgres tạo lại lần nữa). Extension ở lại vô hại: đọc view của nó khi thư viện không
  nạp chỉ báo lỗi "must be loaded via shared_preload_libraries".
- **Đối soát: bộ nhớ, JIT, tệp tạm mỗi lượt** (bước 7 của làn vòng đời dữ liệu). Giao dịch đối soát đặt `work_mem` 256 MB và tắt JIT cho
  riêng nó (`SET LOCAL`); máy chủ vẫn 16 MB, JIT bật.
  - Dòng cuối mỗi lượt trong log worker nói lượt chạy dưới gì:
    `docker logs --since 30m platform-worker-1 2>&1 | grep "the run took"` ⇒ "… with 256MB to sort or hash and JIT off", và thời gian lượt.
  - Tệp tạm của các câu đối soát (cùng dạng `count(*) OVER ()`), tính từ lần đặt lại số đếm — chia cho số lượt (nghỉ 5 phút giữa hai lượt):
    ```sql
    SELECT sum(calls) AS calls, pg_size_pretty(sum(temp_blks_written) * 8192) AS temp,
           round(sum(jit_generation_time + jit_inlining_time + jit_optimization_time + jit_emission_time)) AS jit_ms
      FROM pg_stat_statements WHERE query LIKE '%count(*) OVER ()%';
    ```
    Trước bước 7 (2026-11-25): ~970 MB tệp tạm và ~4,5 s JIT mỗi lượt. Tệp ≥ 64 MB còn được ghi vào log Postgres (`log_temp_files`).
- **Đối soát: một kiểm tra "đã trả" lật kế hoạch** (làn vòng đời dữ liệu 26/11; thiết kế và số đo: `docs/THIET-KE-VONG-DOI-DU-LIEU.md` §13).
  18 câu có cùng vế "đã trả" (`… JOIN ledger.account AS a … GROUP BY t.reference_id, a.owner_id`). Khi một game lớn lên, planner có thể chuyển
  sang bắt đầu từ các tài khoản: đọc mọi bút toán của chúng, mọi game, rồi mới lọc — như Tài Xỉu (8,5 s mỗi lượt) và bàn bài.
  - **Dấu hiệu:** BẤT KỲ kiểm tra nào vượt **1.000 ms** (nghỉ 5 phút giữa hai lượt). Dòng cuối mỗi lượt nêu 5 kiểm tra chậm nhất; dòng của từng
    kiểm tra cho số của nó:
    ```bash
    ssh varder4-deploy 'docker logs --since 6m platform-worker-1 2>&1 | grep -oE "Reconciliation timing: (the run took [^,]+, the slowest [^;]+|[A-Za-z0-9]+ took [0-9]+ ms)"' </dev/null
    ```
    hoặc `pg_stat_statements` của câu đó trung bình > 1 s. Các câu nêu dưới đây là những câu đã biết có cùng vế "đã trả"; kiểm tra khác vượt
    1 s thì xác nhận như dưới.
  - **Đã sửa:** `RoundPaidEachPlayerItsOutcome` (Tài Xỉu; rào `t.reference_kind + 0 = 2`) · `CardSittingPaysBackItsChips` (vế transfers:
    bút toán qua `LATERAL … OFFSET 0`; vế rounds: `sitting AS NOT MATERIALIZED`). Sau deploy cả kiểm tra này ~3 s, vẫn trên mốc 1 s: vế
    transfers ~1,8 s là giá đã chọn — đã biết, không phải lật mới.
    Rào còn chạy ⇔ `EXPLAIN` của câu: Tài Xỉu và vế transfers của R3 không còn `transaction_pkey` dò từng bút toán; vế rounds của R3 không
    có `CTE Scan on sitting` và không dò `card_round` theo từng lần ngồi.
  - **Theo dõi** (26/11: 0–45 ms): `LivestreamRoundPaidEachPlayerItsReturn` · `QilinRoundPaidEachPlayerItsReturn` ·
    `AviatorRoundPaidEachPlayerItsBets` · `SicboRoundPaidEachPlayerItsReturn` · `BaccaratRoundPaidEachPlayerItsReturn` ·
    `BauCuaRoundPaidEachPlayerItsReturn` · `ChanRoundPaidEachSeatItsNet` · `KenoRoundPaidEachPlayerItsReturn` ·
    `LoDeDrawPaidEachBuyerItsReturn` · `RongHoRoundPaidEachPlayerItsReturn` · `RouletteRoundPaidEachPlayerItsReturn` ·
    `SunRongRoundPaidEachPlayerItsReturn` · `XengRoundPaidEachPlayerItsReturn` · `XiDachRoundPaidEachPlayerItsNet` ·
    `XocDiaRoundPaidEachPlayerItsReturn` · `BlackjackRoundMoneyIsWhatItsRowsSay`.
  - **Xác nhận** (chỉ đọc): `EXPLAIN` của câu đó, không ANALYZE, có một `Index Scan using transaction_pkey on transaction … Filter: (…
    reference_kind = …)` chạy cho TỪNG bút toán (số lần lớn hơn hẳn số giao dịch của game) — dù bút toán đọc qua `uq_account_owner` →
    `uq_entry_account_seq` (như prod) hay bằng seq scan `entry`.
  - **Sửa:** một rào cho planner — `+ 0` khi dưới reference kind còn giao dịch khác (như cược), `LATERAL … OFFSET 0` cho bút toán khi chỉ có
    đúng những giao dịch câu đọc (THIET-KE §13.2) — chú thích ngay cạnh, bài tương đương (câu cũ nguyên văn, vi phạm thật) và bài kế hoạch
    (câu cũ đi đường của prod; bỏ rào ⇒ đỏ) — `RoundPaidCheckTests` là mẫu. Một việc riêng, lead duyệt.
- **Đối soát: năm câu viết lại + nhịp nghỉ** (làn vòng đời dữ liệu 14/12; số đo: `docs/NHAT-KY.md` cùng ngày). Lượt đối soát đã vượt
  300 s (250–450 s), lượt sau chạy ngay, không nghỉ. Năm câu đổi cách đọc, cùng phán quyết, không bớt phép kiểm nào:
  `CardRoundRowsAddUp` (bút toán ví bàn tìm trong bút toán của chính giao dịch kết ván) · `SafeMovesOnlyWithItsOwnMain` (LATERAL trên bút
  toán của chính giao dịch) · `CardSittingMovesItsPlayersOwnChips` (một JOIN + GROUP BY thay ba câu con) ·
  `TransactionHasAtLeastTwoEntries` (đếm theo giao dịch trước rồi JOIN) · `CardStackMovesOnlyAtTheTables` (rào `t.id + 0`).
  - **Rào còn chạy ⇔ `EXPLAIN`** (không ANALYZE) của câu: `CardRoundRowsAddUp` không còn `Index Scan using uq_account_owner` với
    `Index Cond: ((kind = 3) AND (asset = 1))` lặp cho từng ván · `SafeMoves…` và `CardSittingMoves…` không còn `hashed SubPlan` đọc bút
    toán của mọi ví chính / ví bàn · `CardStackMoves…` không còn `Index Scan using transaction_pkey` cho từng bút toán.
  - **Nhịp:** khoảng nghỉ `Reconciliation:Interval` (5 phút) tính từ lúc một lượt XONG; lượt đầu chờ `Reconciliation:FirstRunDelay`
    (2 phút) sau khi `worker` lên — lượt dò `game-status` của deploy chạy trước nó.
  - **Ngưỡng "đối soát im" = 25 phút** (`MaintenanceVerdict.ReconcileStale`), tính từ mặc định của job: nghỉ 5 + hoãn lượt đầu 2 +
    2 × một lượt (9 phút — lượt dài nhất đo được 449 s, kể cả lúc deploy dừng máy). Khoảng trống dài nhất khi job vẫn chạy là lúc deploy
    rơi vào cuối một lượt dài: lượt giữ cuối · nghỉ 5 · lượt bị cắt · dừng máy · hoãn 2 · cả một lượt — ~23 phút với lượt 449 s. Ngưỡng
    cũ 15 phút sẽ báo đỏ giả đúng lúc đó. Đổi `Interval`/`FirstRunDelay` bằng cấu hình thì ngưỡng KHÔNG đổi theo (nó đọc mặc định).
- **Đối soát kẹt vì cửa sổ quá rộng: `reconcile-catch-up`** (TX MD5 bước M5c, 15/12; hợp đồng `docs/cong/go88/HOP-DONG-TAI-XIU-MD5.md` §11
  mục 6). Từ M5b, cửa sổ của các phép kiểm theo ván mở từ lượt chạy xong cuối (`failed IS NULL`) − 2 giờ. Khi worker dừng, hoặc các lượt
  hỏng nhiều giờ, cửa sổ rộng ra. Có câu không đọc kịp trong 2 phút thì lượt hỏng, lượt hỏng không dời cửa sổ, và mọi lượt sau hỏng theo.
  - **Dấu hiệu:**
    - trang Vận hành / Bảo trì: các lượt "Không chạy được" nối nhau;
    - log `worker`: `Reconciliation could not run …` mỗi ~7 phút, dòng `Reconciliation timing: the run stopped in <câu> …` thường chỉ
      `CrowdShownAsItBet` hoặc một câu quỹ nhà cái;
    - lượt chạy xong cuối cũ hơn 2 giờ: nó mang ghi chú `the windows of the round checks open 2 hours before run <id> …`, hoặc 7 ngày qua
      không còn lượt chạy xong nào.
  - **Lệnh:** một lượt cùng các phép kiểm và cùng cửa sổ, cho cả lượt và mỗi câu **100 phút** (`LedgerReconciler.CatchUpLimit`). Chạy xong
    thì ghi `report.reconcile_run` như lượt định kỳ, nên lượt định kỳ kế đó về lại 2 giờ. Chạy tách khỏi phiên SSH (`nohup`, hoặc trong
    `tmux`). Container `worker` của stack: Sunwin là `platform-worker-1`, cổng khác là `<project>-worker-1`.
    ```bash
    nohup sh -c 'docker exec platform-worker-1 dotnet Platform.Worker.dll reconcile-catch-up > ~/catch-up.out 2>&1; echo "exit $?" >> ~/catch-up.out' > /dev/null 2>&1 &
    cat ~/catch-up.out    # sau đó: một dòng kết luận (+ một dòng nữa khi mã 3), "exit <mã>" ở cuối; vi phạm và ghi chú cũng ở đây
    ```
    Rớt phiên SSH, hay lượt bị giết giữa chừng: lượt chết, không ghi hàng nào, cửa sổ không dời. An toàn, chạy lại được.
  - **Đọc kết quả:** hàng mới nhất của `report.reconcile_run` (trang Vận hành) mang ghi chú `run by the worker's reconcile-catch-up, an
    operator's one run: it, and each of its statements, allowed 01:40:00 …`. Ghi chú này hiện ở trang Vận hành (một dòng "Ghi chú") và
    trong số "thông báo" của ô Đối soát trang Bảo trì; nó không đổi màu ô, không có cảnh báo nào đọc ghi chú, và trang slot không hiện nó.
    Mã thoát:
    - **0** sạch, **1** có vi phạm (hai mã này: hàng đã ghi, cửa sổ đã dời);
    - **2** không chạy được, hay hết 100 phút: ghi một hàng "Không chạy được", cửa sổ KHÔNG dời;
    - **3** — nguyên văn: "lượt đã chạy xong, nhưng KHÔNG BIẾT `report.reconcile_run` đã giữ hàng của nó hay chưa: ghi hàng gặp lỗi, mà lỗi
      lúc ghi có thể đến sau khi máy chủ đã commit. Cửa sổ có thể đã dời, có thể chưa: tìm hàng của nó (mới nhất, mang ghi chú trên) hoặc
      chạy lại; thêm một hàng là vô hại." Dòng in ra: `Reconciliation catch-up: whether report.reconcile_run kept this run is NOT known
      (…): the round checks' windows may not have moved — look for its row, or run it again`. Mã 3 đứng trước mã 1: việc đầu tiên là
      biết hàng đã được ghi chưa; lượt sạch hay có vi phạm thì dòng kết luận ngay trước đã nói.
  - **Không chạy:**
    - trong lúc deploy: khoá đọc của lượt giữ tới hết lượt, migration phải chờ;
    - trong lịch bảo trì B10;
    - trong khung nén P7b (~21:30Z).
    Trong lúc chạy, lượt giữ một snapshot (tối đa 100 phút), autovacuum không dọn được dòng chết mới hơn nó.
  - **Đua với lượt định kỳ:** không sao. Lượt định kỳ vẫn chạy, câu chậm bị cắt ở 2 phút, nó ghi "Không chạy được" và không dời gì. Lượt
    nào bắt đầu sau khi hàng của lượt chạy tay đã ghi thì đọc 2 giờ. Một lượt không thấy hàng commit sau snapshot của nó, nên cửa sổ chỉ
    có thể rộng hơn, không bao giờ hẹp hơn. Hai người cùng chạy lượt tay: vẫn đúng, chỉ gấp đôi tải. Lệnh `reconcile` cũ (công cụ đo tải,
    diễn tập nén) KHÔNG ghi hàng, nên không dời cửa sổ.

## 7. Sinh mã trên Windows

`dotnet ef migrations add …` và `dotnet new …` ghi tệp có **BOM + CRLF**. Sau khi sinh mã, chạy:

```bash
python tools/normalize_text.py
```

Test `RepositoryHygieneTests` sẽ đỏ nếu quên.

🔴 Đừng truyền **chuỗi thoát có dấu `\`** (`\r`, `\n`, `\t`…) qua dòng lệnh hay heredoc trên máy này — đã **ba lần** cho
kết quả sai (`grep -c $'\r'` đếm mọi dòng; một lần thay thế chuỗi ghi ra một byte CR thật; một lần `\n` trong heredoc
Python thành dấu xuống dòng thật giữa mã C# và làm hỏng tệp). Sửa mã nguồn bằng công cụ Edit; kiểm hoặc sửa CR/BOM thì
viết kịch bản Python ra tệp và dùng mã byte tường minh (`bytes([13])`), như `tools/normalize_text.py`.

## 8. Sao lưu và diễn tập khôi phục

> **Tình trạng (2026-12-12):** không làm sao lưu và khôi phục — chủ dự án chốt 2026-11-25 (`nhat-ky/2026-11.md`, mục Pha 0 của
> làn vòng đời dữ liệu) và nói lại 2026-12-11: một VPS, chấp nhận rủi ro. Kịch bản dưới đây còn trong repo nhưng không chạy theo lịch;
> đừng đề xuất lại. Dòng nào P7b hay việc dọn đã xoá là mất hẳn: các chốt chặn TRƯỚC khi xoá là lớp bảo vệ duy nhất.

Kịch bản `deploy/scripts/backup.sh` và `deploy/scripts/restore-drill.sh`, chạy **trên VPS bằng user `deploy`**, hiện **chạy tay**:

```bash
ssh varder4-deploy
bash /opt/platform/deploy/scripts/backup.sh                    # stdout chỉ có MỘT dòng: đường dẫn bản dump
bash /opt/platform/deploy/scripts/restore-drill.sh /home/deploy/backups/platform-<yyyymmddTHHMMSSZ>.dump
bash /opt/platform/deploy/scripts/restore-drill.sh "$(bash /opt/platform/deploy/scripts/backup.sh)"   # sao lưu rồi diễn tập ngay
```

Từ P7b: các bất biến sổ cái của bước 5 hiểu **nén sổ** (bút toán đã nén được cộng từ `ledger.compaction_account`, vị trí
`account_seq` bị nén được đếm chứ không bắt liền mạch); `DRILL_TMPFS_SIZE` / `DRILL_MEMORY_LIMIT` (mặc định `2g` / `3g`) nới chỗ
cho bản sao khi DB lớn lên; `DRILL_THEN=<kịch bản>` chạy thêm một kịch bản trên bản sao **đã qua** diễn tập (mục 18:
`compaction-drill.sh`).

Mỗi lần sao lưu ghi **một bộ** bốn tệp cùng mốc giờ UTC:

| Đường dẫn | Là gì |
|---|---|
| `/home/deploy/backups/` (quyền 700) | Thư mục sao lưu. Giữ **14 bộ mới nhất** (theo tên = theo giờ UTC); dọn một bộ là xoá **cả bốn** tệp của nó; chỉ xoá tệp đúng mẫu tên do kịch bản tự đặt |
| `platform-<stamp>.dump` (600) | `pg_dump --format=custom --snapshot=<id>` của DB `platform` |
| `platform-<stamp>.roles.sql` (600) | `pg_dumpall --roles-only --no-role-passwords`: vai trò cùng thuộc tính, `CONNECTION LIMIT`, `ALTER ROLE … SET`, thành viên. **Không có mật khẩu** |
| `platform-<stamp>.manifest.tsv` (600) | Dòng `mục<TAB>khoá<TAB>giá trị`, đọc **trong cùng snapshot** với bản dump: `table` (`COUNT(*)` chính xác từng bảng), `object` (số đối tượng và quyền), `role` (9 thuộc tính + `rolconfig` đã sắp xếp, mã JSON; trừ vai trò `pg_*`), `membership` (`pg_auth_members` kèm tuỳ chọn; như `pg_dumpall`, chỉ bỏ quan hệ giữa hai vai trò `pg_*`) |
| `platform-<stamp>.dump.sha256` (600) | Ba dòng `sha256sum` (dump, roles.sql, manifest.tsv), ghi **sau cùng**: bộ chỉ đủ khi có tệp này. Kiểm tay: `cd ~/backups && sha256sum -c platform-<stamp>.dump.sha256` |
| `.lock` | Khoá `flock`: hai lần sao lưu không chạy chồng lên nhau — và `tools/vps.sh deploy` / `rollback` cũng giữ nó suốt lúc chạy (T-7, mục 6): sao lưu và triển khai không chồng nhau, không bên nào chờ |

**`backup.sh`** (`docker exec platform-postgres-1 …`, vai trò `platform_owner` qua unix socket):

1. Mở **một** phiên `psql` (coprocess của bash) và giữ **một** giao dịch `REPEATABLE READ READ ONLY` suốt lần sao lưu; tắt các
   timeout của phiên như chính `pg_dump` làm (phiên ngồi chờ trong giao dịch khi `pg_dump` chạy); `pg_export_snapshot()`.
   `REPEATABLE READ` chốt snapshot ở câu lệnh đầu tiên — chính câu xuất snapshot.
2. `pg_dumpall --roles-only --no-role-passwords` → `.roles.sql`, **ngay sau** khi xuất snapshot: `pg_dumpall` không có
   `--snapshot`; một vai trò bị đổi đúng trong khe ngắn này làm diễn tập báo `MISMATCH` (đỏ nhầm, không bao giờ xanh nhầm).
3. `pg_dump --format=custom --snapshot=<id>` → `.dump`.
4. Manifest đọc **trong chính giao dịch đang giữ**, rồi `COMMIT` và thoát; phiên phải thoát mã 0 (`ON_ERROR_STOP`: một truy vấn
   lỗi làm phiên dừng sớm, manifest cụt ⇒ kịch bản đỏ).
5. Mỗi tệp phải chứa đúng thứ của nó: archive đọc được (`pg_restore --list`) và có dữ liệu `public.__EFMigrationsHistory`;
   `.roles.sql` có dòng `CREATE ROLE platform_owner;`; manifest đếm ≥ 1 dòng `public."__EFMigrationsHistory"`.
6. `fsync` → đổi tên ba tệp `.partial` → `.dump.sha256` (cũng qua `.partial`) → dọn bộ cũ → in đường dẫn. Hỏng ở bất kỳ bước
   nào: mọi `.partial` bị xoá, không để lại tệp nào.

Không dùng `docker exec -t`: TTY đổi byte LF thành CRLF, hỏng archive nhị phân im lặng. Socket nội bộ của container dùng `trust`
(đã kiểm lại 2026-10-05: `pg_hba.conf` có `local all all trust`; container không có `PGPASSWORD`/`.pgpass`) ⇒ kịch bản không đọc
`.env`, không cần mật khẩu; `--no-password` biến một thay đổi về sau thành lỗi thay vì treo chờ nhập.

`BACKUP_TEST_PAUSE_SECONDS=<giây>` **chỉ để test**: ngủ giữa lúc xuất snapshot và `pg_dump`, để test ghi dòng vào đúng khe đó
một cách tất định. Kịch bản **từ chối** biến này khi đích là container production — so **ID** container, nên gọi bằng tên hay
bằng ID đều bị chặn, và bị chặn trước khi chạm vào bất cứ thứ gì (không tạo thư mục, không lấy khoá).

**Diễn tập chứng minh gì** (`restore-drill.sh <dump>`; `.roles.sql`, `.manifest.tsv`, `.dump.sha256` được tìm cạnh bản dump):

1. Băm của **cả ba** tệp khớp `.dump.sha256` — tệp băm phải có đúng 3 dòng, mỗi tệp đúng một dòng — kiểm **trước** mọi bước khác.
2. Dựng PostgreSQL nháp **cùng image với `PG_CONTAINER`** (PostgreSQL 18 ghi ràng buộc `NOT NULL` vào `pg_constraint` — khác phiên
   bản là đếm khác), dữ liệu trên tmpfs (trần 2 GB, RAM container 3 GB), `--network none`, tên ngẫu nhiên `restore-drill-<hex>`, nhãn
   `platform.restore-drill=1`; `trap` luôn xoá nó, kể cả khi bị ngắt. Chờ máy chủ **thật** qua TCP `127.0.0.1` (entrypoint chạy một
   máy chủ tạm chỉ trên unix socket rồi tắt — đã đo trên VPS).
3. Áp `.roles.sql`: bỏ **đúng một** dòng `CREATE ROLE platform_owner;` (siêu người dùng khởi tạo của cụm nháp đã có sẵn nên dòng đó
   chắc chắn lỗi); dòng ấy phải xuất hiện **đúng một lần**, và **mọi lỗi khác** làm diễn tập đỏ. Rồi `pg_restore --exit-on-error`.
4. So bản khôi phục với **manifest** — không phải với live: mọi dòng của manifest đều được so, bất kể mục gì; khoá chỉ có ở một bên
   hiện thành `manifest=missing` / `restored=missing`.
5. Chốt "đã nhìn thấy dữ liệu": **đỏ** nếu manifest có 0 bảng, nếu `public."__EFMigrationsHistory"` không có mặt / không có dòng,
   hoặc nếu không có vai trò `platform_owner` (vai trò đã chạy sao lưu).
6. Bản khôi phục có schema `ledger` ⇒ **8 bất biến**: tổng số dư mỗi `asset` = 0 · số dư mỗi tài khoản = Σ `entry.amount` · bút toán
   mỗi giao dịch cộng = 0 (theo asset) · (lược đồ v2) bút toán của mỗi tài khoản theo `account_seq` đánh số liền 1..n · mỗi
   `balance_after` = `balance_after` trước đó (0 trước bút toán đầu) + `amount` · `account.balance` = `balance_after` của bút toán cuối
   (0 nếu không có) · `account.entry_seq` = `account_seq` cuối (0 nếu không có) · mỗi `ledger.transaction` có ≥ 2 bút toán. Không có
   `ledger` ⇒ in `skipped: no ledger schema` — không bao giờ bỏ qua im lặng.
7. In tóm tắt (số bảng, số dòng, số vai trò đã so). Mã thoát: `0` đạt · `1` hỏng (lệch, vi phạm, lỗi bất kỳ) · `2` sai cách gọi
   (không đúng 1 tham số, hoặc tham số không kết thúc bằng `.dump`) · `4` đột biến không bị bắt.

Diễn tập **không còn đọc DB nguồn** (chỉ đọc *image* của `PG_CONTAINER`): ghi vào live sau lúc sao lưu không còn làm diễn tập đỏ
nhầm. Đổi lại, diễn tập chứng minh bộ sao lưu **đúng với chính thời điểm của nó**, không nói gì về DB live hiện giờ.

**Khôi phục thật** (cụm mới, máy mới) — đúng các bước diễn tập làm trên bản nháp:

1. `cd <thư mục bộ sao lưu> && sha256sum -c platform-<stamp>.dump.sha256` (ba dòng `OK`).
2. PostgreSQL **rỗng**, cùng phiên bản lớn (18), `POSTGRES_USER=platform_owner`, `POSTGRES_DB=platform`.
3. Vai trò trước: `grep -vxF 'CREATE ROLE platform_owner;' platform-<stamp>.roles.sql | docker exec -i <pg> psql -X -v ON_ERROR_STOP=1 -U platform_owner -d platform`
   — dòng bị bỏ là siêu người dùng khởi tạo, cụm mới đã có; mọi lỗi khác phải dừng lại xem.
4. `docker exec -i <pg> pg_restore --exit-on-error -U platform_owner -d platform < platform-<stamp>.dump` vào DB **rỗng**.
5. Chạy migrator: không còn migration nào chờ, và nó đặt lại mật khẩu `platform_app` (bộ sao lưu **cố ý** không mang mật khẩu;
   theo `backend/src/Platform.Migrator/Program.cs`, migrator đặt mật khẩu ở **mọi** lần chạy — bước này diễn tập **chưa** chạy
   thật). Migrator **không** tạo lại vai trò hay thuộc tính của nó (V002 đã ghi là đã chạy) — vì thế bước 3 là bắt buộc.
6. Quyền trên chính database (`datacl`) **không** đi theo bộ sao lưu (`pg_dump` không `--create`, `pg_dumpall --roles-only`): DB mới có
   ACL mặc định — PUBLIC có CONNECT. Hôm nay đủ; nếu đã gỡ CONNECT của PUBLIC thì cấp lại cho các vai cần nó, trong đó
   `GRANT CONNECT ON DATABASE platform TO host_reporter` (V512: hàm ghi báo cáo máy đo `pg_database_size()`).

🔴 **Chỉ hỗ trợ khôi phục ĐẦY ĐỦ vào một DB RỖNG.** `pg_restore --data-only` (trigger bật — mặc định) vào một DB **đã có lược
đồ** không bao giờ cho ra sổ cái đúng, và tệ nhất là nó "được một nửa". Đã thử thật (2026-10-05) với bộ sao lưu của nguồn nháp
dưới đây (V002 `main@9cddcc8`, 46 giao dịch, 97 bút toán, 46 tin outbox), mỗi ca một PostgreSQL nháp:

| Đích có sẵn | Lệnh | Kết quả thật |
|---|---|---|
| Lược đồ dựng như migrator (lịch sử EF + V002, kèm các dòng mồi của V002) | `--data-only` | exit 1, `errors ignored on restore: 6`: trùng khoá chính ở `account` (`Key (id)=(8000000000000011) already exists` — tài khoản đơn lẻ V002 đã tạo), `account_kind`, `transaction_kind`, `__EFMigrationsHistory`; `entry`: `entries can only be added to a ledger transaction created by the same database transaction` (`LDG03`); `transaction`: `ledger transaction 1 has fewer than two entries` (`LDG02`). **`outbox.message` vào đủ 46 dòng** — 46 tin trỏ tới giao dịch sổ cái không tồn tại |
| như trên | `--data-only --single-transaction` | dừng ở lỗi đầu tiên (trùng khoá `account`), không đổi gì |
| Lược đồ lấy từ chính bản dump (`--schema-only`, mọi bảng rỗng) | `--data-only` (thứ tự của archive: `account` trước `account_kind`, `entry` trước `transaction`) | exit 1, 3 lỗi: khoá ngoại `fk_account_kind`, `LDG03`, khoá ngoại `transaction_kind_fkey`; vào được `account_kind`, `__EFMigrationsHistory` và 46 tin outbox mồ côi |
| như trên | `--data-only -L <danh sách theo thứ tự khoá ngoại>` | exit 1, 2 lỗi (`LDG02` ở `transaction`, `LDG03` ở `entry`). **11 tài khoản vào kèm số dư cuối mà không có bút toán nào**: 6 tài khoản có số dư ≠ Σ bút toán (vd. tài khoản 1: `balance 4600 entries 0`, `coin_issuance`: `-11000 entries 0`), + 46 tin outbox mồ côi. Trông như có sổ — thật ra là tiền không có lịch sử |
| như trên | `--single-transaction`, thứ tự archive · thứ tự khoá ngoại | dừng ở lỗi đầu tiên (khoá ngoại · `LDG03` ở bút toán đầu), không đổi gì |
| như trên | `--disable-triggers -L …` (**không** còn "trigger bật": tắt mọi trigger, kể cả khoá ngoại; cần superuser) | exit 0, đủ dòng, số dư = Σ bút toán — nhưng không chốt nào chạy lúc nạp: dữ liệu hỏng cũng sẽ vào im lặng. Không phải đường được hỗ trợ |

Không ca nào cộng số dư lần hai: `LDG03` chặn mọi bút toán. Vế nào của `LDG03` chặn — ca chẩn đoán trên đích lấy từ dump, nạp
tài khoản rồi giao dịch rồi bút toán **trong một giao dịch**: các dòng `ledger.transaction` vừa nạp có
`created_xid 759, xmin 848; this database transaction: pg_current_xact_id() 848, xid() 848` ⇒ vế `xmin` qua, vế `created_xid`
(chép nguyên từ dump) từ chối. Không `--single-transaction` thì lúc nạp bút toán **không còn** dòng giao dịch nào (bị `LDG02` hoặc
khoá ngoại lăn lại), nên cả hai vế cùng hỏng. Lưu ý thêm: archive do `pg_dump` ghi ra ống (như `backup.sh`) không có vị trí khối dữ
liệu, nên `-L` đổi thứ tự **chỉ** chạy được khi `pg_restore` đọc **tệp**; đọc từ stdin thì
`could not find block ID … non-seekable input file`.

**Đột biến thử.** `DRILL_MUTATION_SQL='<sql>'` chạy SQL đó **chỉ trên bản khôi phục** (sau restore, trước khi so) và in cảnh báo
`!!! MUTATION TEST`; lần chạy đó **phải** đỏ. Nếu mọi chốt vẫn xanh thì kịch bản thoát `4` (`MUTATION NOT DETECTED`) — một lần chạy có
đột biến không bao giờ in `PASS`. Biến không có giá trị mặc định, chỉ đặt có chủ ý. `PG_CONTAINER` / `BACKUP_DIR` /
`BACKUP_TEST_PAUSE_SECONDS` chỉ dùng khi tự kiểm kịch bản với một nguồn nháp; vận hành thật dùng mặc định.

```bash
DRILL_MUTATION_SQL='ALTER ROLE platform_app CONNECTION LIMIT -1' bash /opt/platform/deploy/scripts/restore-drill.sh <dump>
```

**Hiện vật trên DB live** (2026-10-04T23:42Z UTC = 2026-10-05 giờ Việt Nam; kịch bản đúng commit `4fb3eac`, băm khớp từng byte;
chạy từ thư mục nháp `~/drill-dev/final` với mặc định production: không `PG_CONTAINER`, không `BACKUP_DIR`; live đang chạy bản cũ
**chưa có** schema `ledger`, nên phần vai trò chạy thật còn bất biến sổ cái thì `skipped`):

| Bước | Kết quả thật |
|---|---|
| `backup.sh` | exit 0 · stdout đúng một dòng `/home/deploy/backups/platform-20261004T234217Z.dump` · stderr `backup: snapshot 0000000A-0000003D-1; dump 1962 bytes; roles.sql 1 role(s); manifest.tsv 23 line(s)` · bốn tệp quyền 600 |
| `sha256sum -c platform-20261004T234217Z.dump.sha256` | ba dòng `OK` |
| `.roles.sql` (bỏ chú thích) | `CREATE ROLE platform_owner;` + `ALTER ROLE platform_owner WITH SUPERUSER INHERIT CREATEROLE CREATEDB LOGIN REPLICATION BYPASSRLS;` — cụm live chỉ có vai trò này ngoài `pg_*` |
| `restore-drill.sh` | `ok: applied …roles.sql: platform_owner` · 23 dòng manifest `ok` (1 bảng, 13 số đối tượng/quyền, 9 thuộc tính vai trò) · `skipped: no ledger schema` · `PASS: 1 table(s) compared, 1 row(s) compared, 1 role(s) compared, ledger invariants skipped (no ledger schema), 2 s` · exit 0 · 0 container sót lại |
| Diễn tập v2 trên bộ v1 `platform-20261004T224010Z.dump` | `FAIL: malformed checksum file: … has 1 line(s), expected 3 (dump, roles.sql, manifest.tsv)` · exit 1 · không dựng container nào |

**Hiện vật với lược đồ sổ cái v2 thật** (2026-10-05; nguồn nháp: container riêng, tmpfs, `--network none`, nhãn
`platform.drill-dev=1`, dựng từ `V002_ledger_foundation.sql` **sau vòng soát 2** (`main@9cddcc8`, sha256 `a6076887…`) + bảng lịch sử
EF như migrator làm + dữ liệu tổng hợp ghi **bằng vai trò chủ, trong giao dịch sổ cái hợp lệ** như runtime ghi: `coin_issue` đầu
tiên, chuyển khoản, cược/quyết toán qua ký quỹ ván có phế, 40 chuyển khoản qua lại, một tài khoản không có bút toán; `platform_app`
được đặt một mật khẩu nháp để chứng minh `roles.sql` không mang mật khẩu: `grep -ci password` = 0). Kịch bản đúng như commit
`4fb3eac`. Mỗi lần chạy: 0 container sót lại.

Đường xanh: `backup.sh` → 4 tệp, `sha256sum -c` ba dòng `OK`, `roles.sql` có `CONNECTION LIMIT 180` và ba dòng
`ALTER ROLE platform_app SET …`; diễn tập: `ok: applied …roles.sql: ledger_definer platform_app platform_owner`, 47 dòng manifest
`ok`, 8 bất biến `ok`, `PASS: 7 table(s) compared, 219 row(s) compared, 3 role(s) compared, ledger invariants checked, 2 s`.

**Tính chất snapshot** (tất định): trên nguồn nháp, một phiên ghi commit một chuyển khoản sổ cái hợp lệ (kèm tin outbox) mỗi ~20 ms
suốt 20 s; `backup.sh` chạy giữa chừng với `BACKUP_TEST_PAUSE_SECONDS=5` — khe 5 s giữa lúc xuất snapshot và `pg_dump` chắc chắn
có hàng trăm commit. Cùng kịch bản chạy hai lần; bản sao thứ hai khác đúng một dòng (`--snapshot="$snapshot"` bị bỏ):

| Kịch bản | Kết quả thật |
|---|---|
| `backup.sh` (có `--snapshot`) | phiên ghi đã commit 92 giao dịch lúc bắt đầu, 356 lúc `backup.sh` trả về (cuối cùng 943). Manifest: `ledger.transaction 145`, `ledger.entry 295`, `outbox.message 145`; diễn tập: mọi dòng `ok`, 8 bất biến `ok`, `PASS: 7 table(s) compared, 615 row(s) compared, 3 role(s) compared, ledger invariants checked` · exit 0 |
| Bản sao **không** `--snapshot` | `MISMATCH table ledger.entry: manifest=2185 restored=2677` · `MISMATCH table ledger.transaction: manifest=1090 restored=1336` · `MISMATCH table outbox.message: manifest=1090 restored=1336` (246 giao dịch ghi trong khe 5 s nằm trong dump mà không có trong manifest) — trong khi **cả 8 bất biến sổ cái vẫn `ok`**: một bản dump tự nhất quán, chỉ phép so với manifest mới bắt được · exit 1 |

Mọi đột biến dưới đây thoát `1`, trừ dòng ghi khác; mỗi ca chạy trên **bản sao riêng** của bộ sao lưu.

| Đột biến | Kết quả thật |
|---|---|
| Sửa `roles.sql` (`CONNECTION LIMIT 180` → `18`), giữ `.sha256` | `FAIL: sha256 mismatch for …roles.sql: expected 6aef7f02…, actual 3b4d7ee7…` — chưa dựng container nào |
| Lật 1 byte của **bản dump** (offset 34778, `1e` → `e1`), giữ `.sha256` | `FAIL: sha256 mismatch for ….dump: expected 7806d087…, actual e75cb721…` |
| Xoá `.manifest.tsv` · xoá `.dump.sha256` · tệp băm kiểu cũ (chỉ dòng dump) | `FAIL: no such file: ….manifest.tsv` · `FAIL: missing checksum file: ….dump.sha256` · `FAIL: malformed checksum file: … has 1 line(s), expected 3 (dump, roles.sql, manifest.tsv)` |
| Cắt 100 byte cuối bản dump rồi **tính lại** băm (hỏng trước khi băm) | `pg_restore: error: could not read from input file: end of file` |
| Lật byte đó rồi tính lại băm (khối dữ liệu nén) | `pg_restore: error: could not uncompress data: incorrect data check` |
| Bỏ `CONNECTION LIMIT 180` khỏi `roles.sql`, **tính lại** băm | **chỉ** `MISMATCH role platform_app rolconnlimit: manifest=180 restored=-1` |
| Bỏ dòng `ALTER ROLE platform_app SET lock_timeout TO '5s';`, tính lại băm | **chỉ** `MISMATCH role platform_app rolconfig: manifest=[…,"lock_timeout=5s",…] restored=["idle_in_transaction_session_timeout=30s","statement_timeout=30s"]` |
| `DRILL_MUTATION_SQL='ALTER ROLE platform_app CONNECTION LIMIT -1'` | **chỉ** `MISMATCH role platform_app rolconnlimit: manifest=180 restored=-1` |
| `ALTER ROLE platform_app RESET lock_timeout` · `ALTER ROLE ledger_definer LOGIN` | `MISMATCH … rolconfig …` · `MISMATCH role ledger_definer rolcanlogin: manifest=false restored=true` |
| `GRANT pg_read_all_data TO platform_app` | `MISMATCH membership pg_read_all_data to platform_app granted by platform_owner: manifest=missing restored=admin_option=f inherit_option=f set_option=t` |
| Nguồn nháp thứ hai có `GRANT pg_read_all_stats TO platform_app WITH INHERIT FALSE` (cấp **sau** V002 — V002 từ chối thành viên lúc migrate): đường xanh | `roles.sql`: `GRANT pg_read_all_stats TO platform_app WITH INHERIT FALSE GRANTED BY platform_owner;` · `ok membership pg_read_all_stats to platform_app granted by platform_owner: admin_option=f inherit_option=f set_option=t` · `PASS`, exit 0 |
| … bỏ dòng `GRANT` khỏi `roles.sql`, tính lại băm · `REVOKE` trên bản khôi phục | `MISMATCH membership …: manifest=admin_option=f inherit_option=f set_option=t restored=missing` (cả hai ca) |
| … `GRANT … WITH INHERIT TRUE` trên bản khôi phục (đổi tuỳ chọn) | `MISMATCH membership …: manifest=… inherit_option=f … restored=… inherit_option=t …` |
| Xoá dòng `CREATE ROLE platform_owner;` khỏi `roles.sql`, tính lại băm | `FAIL: …roles.sql holds the line 'CREATE ROLE platform_owner;' 0 time(s), expected exactly once` |
| Nhân đôi dòng `CREATE ROLE platform_app;`, tính lại băm (một lỗi **khác**) | `ERROR:  role "platform_app" already exists` + `FAIL: …roles.sql did not apply cleanly to the throwaway` |
| Xoá dòng `table ledger.entry` khỏi manifest, tính lại băm | **chỉ** `MISMATCH table ledger.entry: manifest=missing restored=97` |
| Thêm dòng mục lạ `tabel …` vào manifest, tính lại băm | `MISMATCH tabel ledger.entry: manifest=1 restored=missing` (không mục nào bị bỏ qua) |
| Xoá dòng `__EFMigrationsHistory` · mọi dòng `role platform_owner …` · mọi dòng `table` khỏi manifest | `missing` + `FAIL: public."__EFMigrationsHistory" is not among the compared tables` · `missing` ×9 + `FAIL: role platform_owner (it took the backup) is not among the compared roles` · `missing` ×7 + `FAIL: compared zero tables` |
| Một `balance_after` ở **giữa** chuỗi +1 (tài khoản 1, `account_seq` 10) | **chỉ** `VIOLATION every balance_after equals the previous one …: 2 violation(s) among 97 entry(ies); first ones: account 1 account_seq 10: balance_after 4601, expected 4593 + 7; account 1 account_seq 11: …` |
| `balance_after` của bút toán **cuối** +1 (tài khoản 3) | `VIOLATION every balance_after …` + `VIOLATION every account balance equals the balance_after of its last entry …: account 3 balance 300, last balance_after 301` |
| `account.entry_seq` +1 (tài khoản 4) | **chỉ** `VIOLATION every account entry_seq equals the account_seq of its last entry …: account 4 entry_seq 3, last account_seq 2` |
| `account_seq` của bút toán cuối +1 **và** `entry_seq` +1 (khe hở trong chuỗi) | **chỉ** `VIOLATION entries of every account are numbered 1..n by account_seq …: account 4 entry 9 has account_seq 3 at position 2` |
| Tắt hai trigger hoãn trên bản khôi phục, ghi một giao dịch **một bút toán** (+50 vào tài khoản 6) | `VIOLATION every transaction has at least 2 entries …: transaction 47 has 1 entry(ies)` + `entries of every transaction sum to 0` + `account balances of each asset sum to 0` + `MISMATCH` số dòng `ledger.transaction`/`ledger.entry` |
| Một giao dịch **có sẵn** (`seed:0002:to-safe`) bị xoá một trong hai bút toán — trigger hoãn chỉ chạy khi `INSERT`, nên không cần tắt gì | `VIOLATION every transaction has at least 2 entries …: transaction 2 has 1 entry(ies)` + tổng giao dịch `-500` + số dư ≠ Σ + khe `account_seq` (`account 3 entry 15 has account_seq 2 at position 1`) + chuỗi `balance_after` + `MISMATCH ledger.entry: manifest=97 restored=96` |
| Tắt `trg_transaction_has_entries`, ghi một giao dịch **không** bút toán | **chỉ** `VIOLATION every transaction has at least 2 entries …: transaction 47 has 0 entry(ies)` + `MISMATCH` số dòng `ledger.transaction` |
| Cộng 1 vào một số dư | `VIOLATION` tổng theo asset + số dư = Σ bút toán + số dư = `balance_after` cuối |
| `ALTER TABLE ledger.entry DROP CONSTRAINT uq_entry_account_seq` | `MISMATCH object indexes: manifest=18 restored=17` + `constraints: 66 → 65` |
| `CREATE TABLE public.extra_table (id int PRIMARY KEY)` | `MISMATCH table public.extra_table: manifest=missing restored=0` + `tables: 7 → 8`, `indexes: 18 → 19`, `constraints: 66 → 68` |
| `DROP TRIGGER trg_entry_apply` · `REVOKE INSERT (asset) ON ledger.account FROM platform_app` | `MISMATCH object triggers: manifest=4 restored=3` · `MISMATCH object privileges on columns: manifest=21 restored=20` |
| Xoá 1 dòng `outbox.message` · 1 dòng `__EFMigrationsHistory` | `MISMATCH table outbox.message: manifest=46 restored=45` · `MISMATCH table public."__EFMigrationsHistory": manifest=2 restored=1` |
| `SELECT 1` (đột biến không chốt nào thấy) | `FAIL: MUTATION NOT DETECTED` · exit **4** |
| Sửa mã (bản sao tạm): bỏ truy vấn bất biến thứ tám · chỉ chờ 1 lần thăm dò · tắt `docker rm` trong `trap` | `FAIL: expected 8 ledger invariant results, got 7` · `FAIL: … did not become ready` (kèm log container) · in `PASS` rồi `FAIL: could not remove the throwaway container …` (container đó xoá tay sau) |
| `SIGTERM` giữa lúc diễn tập | `restore drill FAILED (exit 143)`; container nháp vẫn bị xoá (0 sót lại) |

`backup.sh`, đường hỏng (mọi ca: exit `1`, stdout rỗng, **không để lại tệp nào** trong thư mục sao lưu):

| Tình huống | Kết quả thật |
|---|---|
| `BACKUP_TEST_PAUSE_SECONDS=5` với `PG_CONTAINER` bỏ trống · `=platform-postgres-1` · `=<ID của container production>` | `FAIL: BACKUP_TEST_PAUSE_SECONDS is a test hook; refusing it against the production container platform-postgres-1` — cả ba ca, thư mục sao lưu **không được tạo** |
| `BACKUP_TEST_PAUSE_SECONDS=five` | `FAIL: BACKUP_TEST_PAUSE_SECONDS must be a whole number of seconds` |
| Container không tồn tại | `Error response from daemon: No such container: …` + `FAIL: the source session exported no snapshot` |
| Sửa mã (bản sao tạm): một truy vấn manifest hỏng | `ERROR:  relation "pg_catalog.no_such_catalog" does not exist` + `FAIL: the source session failed (see above); the manifest is incomplete` |
| Sửa mã: `pg_dumpall --tablespaces-only` thay `--roles-only` | `FAIL: the roles file has no line 'CREATE ROLE platform_owner;': pg_dumpall wrote no roles` |
| Sửa mã: `;` thay `\gexec` (manifest không còn số dòng) | `FAIL: the manifest counts no row in public.__EFMigrationsHistory` |
| `pg_terminate_backend` phiên đang giữ snapshot, giữa khe dừng 4 s | `pg_dump: error: query failed: ERROR:  snapshot "00000013-00000006-1" does not exist` (`SET TRANSACTION SNAPSHOT …`) |
| Khoá đang bị giữ (lần đo 2026-10-04; từ T-7 câu báo là `FAIL: another backup.sh, or a deploy or rollback (tools/vps.sh), holds …/.lock`) | `FAIL: another backup.sh holds …/.lock` |
| `SIGTERM` tới `backup.sh` giữa khe dừng (lúc đó: 1 phiên giữ snapshot trên nguồn, 1 tệp `.roles.sql.partial`) | exit 143, stdout rỗng, **0 tệp** còn lại; 2 s sau nguồn còn **0** phiên — giao dịch giữ snapshot không bị bỏ treo |
| 15 bộ cũ (4 tệp mỗi bộ) + 3 tệp lạ, rồi một lần sao lưu thật | exit 0; `pruned platform-20260101T000000Z.dump with its .dump.sha256, .roles.sql and .manifest.tsv` (và bộ 02); còn đúng 14 bộ; bộ 03 còn đủ 4 tệp; 3 tệp lạ (kể cả `platform-20260101T000000Z.dump.bak`) giữ nguyên |

**Chưa làm — ghi rõ để không ai tưởng là đã có:**

- **Bản sao ngoài VPS (offsite):** bộ sao lưu nằm cùng đĩa với DB — mất VPS là mất luôn bản sao lưu. Để pha sau.
- **Lập lịch** (cron / systemd timer) cho sao lưu và diễn tập: chưa có, đang chạy tay. Để pha sau. Khi có: lịch phải coi
  exit 1 với `… holds …/.lock` là "chạy lại lần sau", không phải sự cố — đó là lúc một lần triển khai đang chạy (T-7).
- **WAL liên tục / khôi phục theo thời điểm** (kế hoạch mục 3.10): chưa có; hiện mất tối đa mọi thứ ghi sau bộ sao lưu gần nhất.
- **Mật khẩu không nằm trong bộ sao lưu** (cố ý, `--no-role-passwords`): khôi phục thật phải chạy migrator để đặt lại mật khẩu
  `platform_app` (bước 5 ở trên).
- **Thuộc tính cấp database** (`ALTER DATABASE … SET`, `GRANT … ON DATABASE`) và **cài đặt vai trò theo từng DB**
  (`ALTER ROLE … IN DATABASE … SET`) không đi theo: `pg_dump` chạy không `--create`, `pg_dumpall --roles-only` chỉ mang cài đặt chung
  của vai trò (manifest cũng chỉ so `rolconfig` chung). Hiện chưa dùng; dùng thì phải mở rộng cả sao lưu lẫn manifest.
- **Đếm, không so nội dung:** một giá trị bị sửa tại chỗ mà số dòng không đổi chỉ bị bắt khi nó phạm bất biến sổ cái.
- **Hai bản sao của SQL manifest** (trong `backup.sh` và `restore-drill.sh`) phải giống hệt từng ký tự. Lệch ⇒ diễn tập đỏ
  (`MISMATCH` / `missing`), không bao giờ xanh nhầm — nhưng sửa một bên là mọi bộ sao lưu cũ cũng đỏ khi diễn tập bằng bên mới.
- **Bộ sao lưu trước v2** (chỉ `.dump` + `.sha256` một dòng) không diễn tập được bằng kịch bản v2: `malformed checksum file … has 1
  line(s), expected 3`. Hai bộ như thế còn trong `~/backups` (2026-10-04T22:30/22:40Z), sẽ bị dọn theo hạn 14 bộ.
- **Trần tmpfs 2 GB:** DB lớn cỡ đó thì diễn tập đỏ vì hết chỗ ⇒ chuyển bản nháp sang volume đĩa.

## 9. Bản web client (P2): phát hành, quay lui

**Một origin, công khai** `https://varder4.online` (`deploy/caddy/Caddyfile`). Cổng mật khẩu thời lab đã **gỡ** ngày
2026-10-05 theo quyết định của chủ dự án (trình duyệt của chủ dự án còn rơi vào vòng `401` → `ERR_TOO_MANY_RETRIES`).

| Đường dẫn | Tới |
|---|---|
| `/gw/*`, `/api100/*`, `/id`, `/id/*` | `api` (`/id`, `/gw/gw/auth/*`: dành cho P3) |
| `/ws/*` | `gamehost` (dành cho P4) |
| `/health/live`, `/health/version` | `api` (`/health/ready` hỏi DB: chỉ trong máy — healthcheck của Docker; P4.6 vòng 6) |
| còn lại | tệp tĩnh `/srv/client/current/` (`/rs/bundles/<tên>-<md5>/…` → `assets/<tên>/…`, cả dạng `/rs//bundles/…`) |

- Mọi phản hồi (cả 404, 502) mang CSP; `connect-src 'self' wss://varder4.online`. Header `Authorization: Basic …` (trình duyệt
  có thể còn cache từ thời có cổng) bị gỡ trước khi tới `api`/`gamehost` — nền tảng không dùng Basic; `Authorization` của API
  chở token thô của client.
- Cache: `no-cache` cho mọi thứ, trừ tên đã băm của Cocos (md5Cache): `assets/`, `cocos-js/`, `src/`, `index.<5 hex>.js` và bí
  danh `/rs/bundles/` ⇒ `public, max-age=31536000, immutable`, **chỉ** cho 2xx/304 (404 không bao giờ thành immutable).
  🔴 **Không** cache vĩnh viễn `application.<hex>.js` / `style.<hex>.css`: extension build `vo-trang-goc` ghi đè hai tệp này
  SAU khi Cocos đặt tên ⇒ tên không theo nội dung. Công cụ phát hành giữ `immutable-paths.json` (không bao giờ dọn) và **từ
  chối** bản phát hành đổi nội dung dưới một đường dẫn bất biến đã từng phát hành.
- Tự kiểm: `bash deploy/scripts/caddy-selftest.sh` (CI chạy) — đúng 95 phép kiểm trên một Caddy thật trong container nháp
  (`expected_checks`: thêm hay bớt một phép kiểm mà không sửa số là đỏ — P4.6 vòng 8).

**Kho phát hành** `/srv/client` (chủ `deploy`; Caddy gắn chỉ-đọc): `objects/<sha256>` (mỗi nội dung một tệp, chỉ-đọc) ·
`releases/<id>/` (cây trang, hard link vào `objects/`) · `manifests/<id>.json` · `current -> releases/<id>` (đổi bằng `rename`, nguyên
tử) · `history.log` · `incoming/`. Bản phát hành = bản build + 3 tệp do server sinh: `cau-hinh/swebv363.json` (URL **tương đối**,
khuôn `deploy/client/`), `rs/bundles/bundle_config.json`, ảnh banner giữ chỗ. Id = 16 hex đầu của sha256 manifest.

**Lần đầu** (theo thứ tự — `compose.yml` từ chối khởi động khi thiếu `/srv/client`):

1. Root: `ssh varder4 'bash -s' < deploy/scripts/client-store-init.sh`.
2. Client trước (chưa có server thì chưa có cặp nào để phá): `tools/vps.sh client-stage` → `tools/vps.sh stage --client <id>` →
   `tools/vps.sh client`; rồi `tools/vps.sh deploy` (cổng cần PASS của commit đó với client vừa lên — chính lượt `stage` trên).

🔴 Giá trị nào trong `.env` chứa `$` phải mã hoá base64 hoặc đặt trong nháy đơn: Compose diễn giải `$…` và **cắt cụt im lặng**
(đã thử: một băm bcrypt `$2a$14$KnAp…` thành `$2a$14`).

**Build client** (máy viết code, repo `C:\SourceCode\Client`, cây sạch đã commit — `build-info.json` ghi commit và cờ bẩn):
`powershell -NoProfile -File C:\SourceCode\Client\tools\build-web.ps1` (≈ 18 phút; script gỡ `ELECTRON_RUN_AS_NODE`, chờ
nhật ký builder báo `build success`, thoát 0; số "exit code 36" in ra là mã riêng của Cocos khi thành công). Sau **clone mới**
(`library/` rỗng): build **hai lần** — lần đầu đua với việc nhập asset. Mỗi lần build, editor ghi lại vài `.plist.meta`:
`git checkout --` trả lại, không commit. Rồi `bash tools/vps.sh client` và `bash tools/vps.sh e2e`.

**Lệnh** (máy viết code, Git Bash, cây làm việc sạch — nửa server của công cụ là đúng tệp đã commit, gửi qua ssh):

```bash
bash tools/vps.sh client [thư-mục-build]   # mặc định C:/SourceCode/Client/build/web-mobile
bash tools/vps.sh client-rollback          # về bản đang chạy ngay trước lần kích hoạt hiện tại
bash tools/vps.sh client-status
python tools/client_release.py publish --dry-run [--build …]   # kiểm và tính id, không gửi gì
```

Client của một cổng (Hitclub, Go88…): cùng công cụ, chế độ `--portal`, kho riêng của cổng, không cửa staging —
`HUONG-DAN-DEPLOY.md` §14.4.

Số đo thật (2026-10-05, kho nháp trên VPS, build client `1922f10d` 21.510 tệp, chỉ vá `api100` cho phép thử): lần đầu 21.514 tệp /
1.564 MB ⇒ 18.595 object, gửi 1.434 MB trong 59 s (24 MB/s), xong trong 83 s; phát hành lại y hệt: gửi 0 byte, 23 s (chủ yếu băm 1,6 GB
ở máy viết code); bản khác một tệp: gửi 1 object, 24 s; quay lui: tức thì.

`publish` từ chối (không gửi gì) khi: `endpoints.json` của build không khớp bố cục (`web_config_1` = `cau-hinh/swebv363.json`,
`api100` = `/api100`, `theo_doi` = `""`); thiếu `build-info.json` (công cụ build client ghi nó **sau cùng** — build dở dang bị từ chối);
một tệp trên đường immutable không mang băm nội dung (md5Cache tắt); build chứa `rs/` hay `cau-hinh/`; một script của build mang dấu
khối mã lạ mà editor bị chỉnh chèn vào (`RB_INIT`, `rbInitialization`, `RB1003`; từ 12/12, `FOREIGN_MARKERS`). Chỉ gửi các object kho chưa
có (một luồng tar qua ssh), kiểm sha256 từng object ở đầu nhận, kiểm cây (inode, kích thước, không thừa tệp), đổi `current`, giữ thư
mục của 5 lần phát hành gần nhất và 5 đích quay lui gần nhất, xoá object không còn ai trỏ tới. Một khoá `flock` cho publish/rollback.

**Nếu có lúc cần dựng lại cổng mật khẩu** (đã đo khi còn cổng, Caddy 2.11.6, 1 CPU, bcrypt cost 14): `basic_auth` trong
Caddyfile luôn bật bộ nhớ đệm so khớp (`hash_cache`): yêu cầu đầu 0,78 s, sau đó 0,5 ms; mỗi mật khẩu **sai khác nhau** vẫn tốn
trọn một lần bcrypt (~0,8 s CPU) — phải kèm chặn tần suất.

**Giới hạn đã biết:** đổi bản phát hành khi người chơi đang mở trang ⇒ tệp băm của bản cũ (bundle chưa tải) trả 404; tải lại trang là hết.

## 10. Kiểm đầu–cuối P2: client thật khởi động tới màn đăng nhập (Playwright)

**Chứng minh gì.** Một Chromium thật mở client web từ `https://varder4.online/` tới màn đăng nhập và **chỉ nói chuyện với
đúng origin đó**. Client nuốt mọi lỗi và vẫn hiện màn đăng nhập sau 10 s (`LobbyViewController.ts:718-727`) ⇒ bộ kiểm **không
bao giờ** xét "trông đúng": chỉ xét nhật ký mạng và console. Image chính thức `mcr.microsoft.com/playwright:v1.63.0-noble`;
Playwright ghim `1.63.0` trong `e2e/package.json` + `package-lock.json` — `e2e/run.sh` và chính bộ kiểm từ chối chạy khi tag
image lệch phiên bản.

```bash
bash tools/vps.sh e2e [base-url]        # mặc định https://varder4.online/ · mã thoát của bộ kiểm: 0 PASS · 1 FAIL · 2 cấu hình sai
bash tools/vps.sh e2e-self-test [ca…]   # bộ kiểm (không sửa) chạy với máy chủ giả trong container: ca sạch phải PASS,
                                        # mỗi ca đột biến phải FAIL đúng tập chốt kỳ vọng — không chạm production
```

Như `test`: cây làm việc phải sạch; đẩy HEAD lên ref riêng của lượt `e2e/<khe>/<commit>-<giờ UTC>-<pid>` (xoá khi lượt xong),
giữ khoá `~/e2e/.lock-<khe>` từ trước khi checkout `/home/deploy/e2e/<khe>` dời tới hết lượt (HEAD rời phải đặt `SLOT=<khe>`),
rồi `e2e/run.sh` chạy
container bằng user `deploy` (`--cpus 4 --memory 4g`, checkout gắn chỉ-đọc, `npm ci` bên trong — không cài gì lên VPS).
`LAB_GATE_USER` / `LAB_GATE_PASSWORD` đọc từ `/opt/platform-env/.env` **trên VPS, lúc chạy**, đưa vào container **bằng tên
biến**: giá trị không lên dòng lệnh, không vào log, không vào hiện vật; trình duyệt chỉ gửi cho origin gốc, khi bị thách thức 401.

**Một lượt:** ghi mọi request (sự kiện context của Playwright: trang, iframe, worker riêng, service worker · một phiên CDP riêng
cho thứ Playwright bỏ: `data:`, `blob:` · mọi target thấy từ phía trình duyệt), console, lỗi trang, sự kiện
`securitypolicyviolation` → điều hướng → chờ `jackpot/all` được trả lời (≤ 60 s) → chụp → đứng yên 70 s → đọc
`getRegistrations()` → chụp → xét 21 chốt.

| Chốt | Đỏ khi |
|---|---|
| `origin` · `data-blob` · `blind-spot` | URL ngoài origin (request, WebSocket, target, điều hướng, **cả lần thử bị CSP chặn**) · request/target `data:`/`blob:` (danh sách miễn trừ rỗng) · có shared worker (request của nó không ai thấy) |
| `regdis` · `get-bid` · `jackpot` | không phải 200 + JSON + `status` 0 (`code` 0 cho `jackpot/all`); `get-bid` thiếu `data.config.livestreamConfigs` (`BEConfigLoaderView.ts:359`) |
| `order` · `config-chain` | không đúng thứ tự regdis → get-bid → jackpot/all · get-bid không mang `distId`/`applicationId` của regdis (`:289-295`) |
| `jackpot-wait` · `jackpot-timing` | không có câu trả lời trong 60 s · request `jackpot/all` ≥ 10 s sau lúc điều hướng (số thật ghi ở `summary.json`) |
| `csp` · `csp-present` | có sự kiện vi phạm / dòng console CSP / request bị CSP chặn · không có CSP **thi hành** (header hoặc `<meta>`) giới hạn `connect-src` và script về origin, không `'unsafe-inline'` — thiếu nó thì "0 vi phạm" chẳng chứng minh gì |
| `page-errors` · `http-errors` · `failed-requests` | lỗi JS không bắt / trang sập · status ≥ 400 · request không có câu trả lời HTTP (kể cả bắt tay WebSocket); `net::ERR_ABORTED` — trang tự huỷ, vd. `VideoPlayer` intro bị huỷ trên trình duyệt (`BEConfigLoaderView.ts:163-165`) — chỉ liệt kê |
| `service-worker` · `tracking` | có đăng ký / worker chạy / request qua SW · có POST tới URL chứa `track` |
| `idle-bundle-config` · `idle-rest` | trong 70 s sau câu trả lời `jackpot/all`: `bundle_config` > 2 lần · bất kỳ REST nào khác (`/gw/ /id /api100/ /pay/ /mission/ /ca/ /health/`, method khác GET/HEAD, hay có `command=`) |
| `saw-data` · `boot-files` | < 51 request · thiếu một trong: `index.html` (200 `text/html`), `src/settings.<băm>.json`, `bundles/bundle_config.json`, một `config.<băm>.json` của bundle |

**Hiện vật** — `/home/deploy/e2e-artifacts/<UTC yyyymmddTHHMMSSZ>/` (bộ kiểm in đường dẫn): `requests.jsonl` (mỗi request một
dòng, URL đã che token), `console.jsonl`, `summary.json` (verdict, số đếm, mốc ms sau lúc điều hướng, thân 3 câu trả lời cấu hình,
CSP đã phục vụ, target, kết quả dò cổng không mật khẩu), `after-jackpot.png`, `end.png`. Self-test: `<stamp>-self-test/<ca>/` +
`self-test-summary.json`. `run.sh` giữ 30 lượt gần nhất. Kết quả đột biến và lượt đỏ trên production: `docs/NHAT-KY.md`.

**Giới hạn đã biết:** không thấy vi phạm CSP xảy ra **bên trong** worker, lưu lượng do chính trình duyệt tạo (preconnect, DNS
prefetch), WebRTC. `jackpot-timing` đo từ lúc điều hướng — chặt hơn bộ đếm 10 s của client (bắt đầu ở
`LobbyViewController.start()`); container 4 CPU, WebGL bằng SwiftShader. `e2e/` nằm ngoài `tools/normalize_text.py` và
`RepositoryHygieneTests` (chỉ quét `backend deploy docs tools`): tệp mới trong `e2e/` phải tự kiểm LF, không BOM.

## 11. Kiểm đầu–cuối P3: đăng ký, đăng xuất, đăng nhập, tự đăng nhập (Playwright)

**Chứng minh gì.** Client thật (Chromium, cùng image và Playwright ghim như mục 10) đi hết vòng đăng nhập trên production bằng
**đúng bộ mã** được chọn, và người chơi vừa tạo có trong sổ cái đúng như hợp đồng. Các bước bấm đúng nút của prefab
(`btn_register`, `btn_profiles`, `btn_login` — tìm component theo **đúng tên lớp**, vì tìm theo lớp trả cả lớp con của
`CommonPopup`); tên/mật khẩu do bộ kiểm sinh ngẫu nhiên, **không bao giờ in ra** (token trong hiện vật đã che).

```bash
bash tools/vps.sh e2e-login [base-url] [msgpack|json]   # một lượt; mặc định https://varder4.online/ và msgpack
bash tools/vps.sh e2e-login-self-test [base-url]        # msgpack + json phải PASS; 41 đột biến (danh sách trong
                                                        # e2e/run.sh và MUTATIONS của login-flow.mjs) phải FAIL, và
                                                        # bước đỏ ĐẦU TIÊN phải là bước chúng nhắm
```

| Bước | Đỏ khi |
|---|---|
| boot | sảnh chưa sẵn sàng ở trạng thái chưa đăng nhập |
| sign-up | popup đăng ký không mở; sảnh không vào trạng thái đăng nhập với tên hiển thị và số dư = xu tặng **lấy từ sổ cái**; không có token, hoặc **có** khoá mật khẩu `TE9HR0VEX1BBU1NXT1JE` trong `localStorage` |
| logout | không có hộp xác nhận; trong 20 s hộp không mở hẳn (`IsOpened` — hết 0,35 s phóng to) hay không điểm nào của màn hình trúng nút OK (chính phép thử chạm `UITransform.hitTest` của nút); **cú chạm thật** (`page.mouse.click` — lần bấm duy nhất của lượt đi qua bộ điều phối input của engine như ngón tay; P4.6 vòng 6) không làm chính nút OK phát `click` trong 5 s (vòng 7: điểm lấy lúc hộp còn đang phóng to có thể trượt nút mà bước vẫn PASS, rồi bước đăng xuất đỏ đổ cho client) — ghi nhận ngay lúc nút phát, TRƯỚC mọi listener `node.on('click')` của client (các `clickEvents` gắn trong prefab thì chạy TRƯỚC lần phát — một cái ném lỗi vẫn đọc thành "chạm trượt"; nút OK này không có cái nào, việc của nó là `node.on('click')` của `CommonPopup`; vòng 10): listener của client ném lỗi không làm bước này đỏ — các bước sau và phép kiểm "lỗi listener bị nuốt" gọi tên nó: ném TRƯỚC lần đăng xuất REST thì bước "lobby logged out" đỏ; ném SAU đó thì server đá phiên (`[2,true,0]`) làm thay phần việc của client, chỉ phép kiểm lỗi bị nuốt thấy (vòng 8: ghi nhận bằng listener của bộ kiểm, xếp sau listener của client, thì lỗi của client thành "chạm trượt" và lượt dừng ở bước 3; vòng 9); sảnh không về trạng thái chưa đăng nhập; còn token; `logout` không trả `status 0` |
| wrong password | câu "Tên đăng nhập hoặc mật khẩu không đúng" không hiện trong 2 s (không còn im lặng 10 s) |
| sign-in · reload | không vào lại sảnh với số dư sổ cái; tải lại trang không tự đăng nhập qua `loginToken` (`status 0`) |
| tab return | socket sảnh **chết** (tab ngủ sau NAT: khung hai chiều đều mất — cả khung đá của server), rồi phiên bị kết thúc từ nơi khác (bộ kiểm gọi thẳng `POST /id logout` bằng refresh token, không đụng `localStorage`), rồi tab "quay lại" (`time` lùi 5 s + `EVENT_SHOW` của chính sảnh): sảnh không về trạng thái chưa đăng nhập, còn token, cờ không `"false"`, không có toast "Phiên đăng nhập đã hết hạn…", hoặc `loginToken` không trả `401` |
| dead socket | đăng nhập lại, socket sảnh chết, bấm Đăng xuất: không về trạng thái chưa đăng nhập trong **2 s**, còn màn chờ, hộp xác nhận chưa đóng, còn token, hoặc `logout` không trả `status 0` |
| pending re-login | đăng nhập lại, mở sẵn hộp xác nhận Đăng xuất, socket sảnh chết, tab "quay lại" khi phiên còn sống: client đăng nhập lại trên socket chết (LogOut không ai trả ⇒ `logoutCb` còn đặt — **tiền đề, kiểm trước**, ≤ 4 s, trước khi ping hết hạn 5 s); bấm OK: không về trạng thái chưa đăng nhập trong **2 s** (`logoutCb` cũ cướp đường đăng xuất thành đăng nhập lại) |
| reconnect | đăng nhập lại, socket sảnh chết, tab "quay lại", 2,5 s sau quay lại lần nữa: không có **socket mới** nào trả `[1,true]` trong 30 s (đọc khung nhận theo từng socket — socket chết không bao giờ được trả lời), sảnh không hiện người chơi; socket chết nhận **hơn một** `LogOut` (lần quay lại thứ hai gửi LogOut riêng); `logoutCb` còn sau khi nối lại |
| table list (V1, P4.4) | trang A — **trang duy nhất** lúc đó: một trang Cocos khởi động cạnh hai trang khác làm container trình duyệt cạn CPU (tab thứ ba không vào nổi sảnh trong 90 s trên staging) — mở Poker (`lobby.playGame(6)` ⇒ danh sách bàn **dạng dòng**, có nút chơi nhanh; dạng ô của Tiến Lên / Sâm / Binh / Phỏm không có: nút `btn_vaoban` của nó mở ô vào bàn theo số): không hỏi `300`; không đúng **một** câu trả lời `300` và **một** lần hỏi trong 12 s (chưa được trả lời thì client hỏi lại mỗi 5 s); nút chơi nhanh (`TableListView.btn_choinhanh`, client chỉ bật nó khi danh sách đã được trả lời) không có, bấm mà không đúng một khung `307`, không hiện "Chưa có bàn chơi cho game này." (NotiView), hoặc còn màn che; nút trở về (`btn_trove`) không có, hoặc không về sảnh đã đăng nhập với số dư xu tặng |
| ledger push (V15, P4.4) | trang B tự đăng nhập cùng phiên với A; móc phía host chuyển 1 xu của người chơi sang két **qua sổ cái thật** (lệnh `e2e-transfer` của `worker`), rồi chuyển về: một trong hai tab không hiện số mới (`lb_tien`), không có khung `310` **server đẩy** tới cả hai tab trong **1 s** kể từ lúc giao dịch **commit** (đồng hồ của host và của bộ kiểm là đồng hồ của VPS; không tính từ lúc lệnh khởi động — tiến trình chạy một lần mất ~300 ms tự khởi động trước khi kịp ghi sổ), hoặc có tab **hỏi** `310` trong lúc đó. Đo tới lúc Playwright ghi nhận khung: là cận trên, gồm cả độ trễ của container trình duyệt (cùng một lần đẩy tới hai tab cách nhau 130–270 ms trong bản ghi) |
| live tabs (V4) | trang B (cùng context ⇒ chung `localStorage`) tự đăng nhập cùng phiên rồi Đăng xuất: A không nhận `[2,true,0]` trong **1 s** sau câu trả lời `logout` của B, không về trạng thái chưa đăng nhập; 1 s sau có popup hay câu "Bạn đã đăng nhập trên thiết bị khác!"; A còn socket **đã đăng nhập** nào mở (socket mồ côi của lỗi khởi tạo kép — chưa từng đăng nhập — không tính, nhưng có trong chi tiết); B không về trạng thái chưa đăng nhập |
| two tabs | A đăng nhập lại, B tải lại (tự đăng nhập cùng phiên); socket A **chết trước** và A **ngủ** (ẩn như trình duyệt ẩn tab: `Game._onHide` của engine — `EVENT_HIDE` rồi `pause()`, vòng ping dừng theo; từ P4.4 — trước đó A chạy tiếp, vòng ping tự nối lại trong 10 s và có lúc thắng cuộc đua), rồi B Đăng xuất và đăng nhập lại (phiên MỚI — khung đá cho A mất); A thức (`Game._onShow`): không có socket mới của A trả `[1,true]` trong 30 s, hoặc socket sảnh còn mở của A mang `wsToken` khác của phiên mới (so trong trang, không ghi ra) |
| ended re-login (5.3) | socket của A mở ra là **chết** (tới khi B đăng nhập xong) và socket hiện tại chết; B Đăng xuất rồi đăng nhập lại; vòng ping của A (không quay lại tab) nối lại và đăng nhập lại phiên đã chết: trong 30 s không có popup "Bạn đã đăng xuất. Vui lòng đăng nhập lại." trên sảnh đã đăng xuất, cờ không còn `"true"` (phiên đang lưu là của B), hoặc B bị đăng xuất |
| quiet tab | A Đăng xuất; cờ `IS_LAST_LOGIN_SUCCEED = "true"` (như tab khác vừa đăng nhập); quay lại tab: A mở **bất kỳ** socket nào trong 12 s |
| interrupted sign-in | socket sảnh và minigame "chết từ lúc mở" (`sessionStorage.__e2eDeadOnOpen`: LogIn không ra được), đăng nhập, bộ kiểm đóng socket sảnh (như gamehost khởi động lại): trong 2 s không có "Có lỗi xảy ra trong quá trình đăng nhập…", còn màn chờ, hoặc sảnh không ở trạng thái chưa đăng nhập; sau đó đăng nhập thường lại |
| interrupted page load | như trên nhưng ở lần tải trang tự đăng nhập: trong 5 s còn màn intro, minigame hay hũ, màn chờ, hoặc không có câu báo lỗi |
| empty 502 | bộ kiểm trả `getTime` bằng 502 **thân rỗng** (như Caddy khi API sập): popup đăng nhập không báo "Có lỗi xảy ra trong quá trình đăng nhập…" trong 2 s, hoặc còn màn chờ; rồi bấm OK và hiện lại chính popup đó **cùng lúc** (người chơi thử lại ngay): 1 s sau popup không còn (bị hiệu ứng mờ dần 0,3 s nuốt — vá #18). Lỗi do bộ kiểm tự tiêm không tính vào "no HTTP 5xx" |
| locked page load | đăng nhập lại, rồi tải trang với `loginToken` bị bộ kiểm trả `{status:404, message: <câu khoá của server>}`: không hiện hộp thoại câu đó, còn màn intro / minigame / hũ / màn chờ, hoặc sảnh không ở trạng thái chưa đăng nhập |
| two devices (V3) | A đăng nhập; **máy 2** (context riêng ⇒ `localStorage` riêng) đăng nhập cùng tài khoản: A không nhận `[2,true,4]` trong **1 s** sau câu trả lời `login` của máy 2; A không về trạng thái chưa đăng nhập với câu "Bạn đã đăng nhập trên thiết bị khác!", hoặc còn socket đã đăng nhập mở; `loginToken` bằng refresh token A đang lưu không trả `401`; máy 2 bị đăng xuất hay nhận `LogOut`; A tải lại mà vào sảnh hay thử `loginToken` |
| offline device (V6) | A đăng nhập; socket A mở ra là chết và socket hiện tại chết; máy 2 đăng nhập lại; A "có mạng lại": trong 30 s không hiện "Tài khoản đã đăng nhập trên thiết bị khác." trên sảnh đã đăng xuất, còn màn chờ, hoặc A mở **khác 1** socket sảnh trong 30 s (đếm theo đường client yêu cầu, kể cả lần bị từ chối) |
| bus outage (V7) | A đăng nhập; móc phía host giết kết nối LISTEN của bus (theo `application_name`) rồi giết lại mỗi lần nó trở lại, trong 3 s; 0,5 s sau máy 2 đăng nhập qua `/id` (sự kiện mất); móc báo lúc LISTEN trở lại và số lần đã giết: listener không bị giết ≥ 2 lần (đợt mất bus không thật), hoặc A không nhận `[2,true,4]` trong **2 s** sau lúc trở lại, hoặc trang A không về trạng thái chưa đăng nhập (bước có ghi từ
P4.6 vòng 4 — trước đó là một lần chờ trả về lặng lẽ, bỏ cả bước 19 mà lượt vẫn PASS). Mỗi lần nối lại chớp nhoáng đều quét bù, nên A thường bị đá ngay TRONG đợt mất bus — đúng thiết kế; đường quét bù được ghim chính xác ở test server (`A_resync_of_the_bus_sweeps_at_once`, đột biến d22) |
| admin lock (V5) | A đăng nhập; móc phía host khoá tài khoản bằng SQL (không sự kiện): A không nhận `[2,true,1]` trong **31 s** (một lượt quét), không về trạng thái chưa đăng nhập với "Bạn bị mời ra khỏi hệ thống!", còn socket đã đăng nhập mở; chữ ký A vừa giữ, đưa lại trên một socket minigame JSON của bộ kiểm (WebSocket của Node, không ghi ra), không bị trả `[1,false,0,"","","Tài khoản đã bị khoá."]`. Bước cuối: tài khoản **giữ nguyên trạng thái khoá** |
| cuối lượt | lượt không tới bước cuối (`run()` trả về sớm, kể cả khi không bước nào đỏ trước — P4.6 vòng 4); socket sảnh không đúng bộ mã / không mang khung; `/id` từng trả thân `status 500`; request hay WebSocket ngoài origin (Playwright không phát `request` cho bắt tay WebSocket: socket được ghi kèm host — P4.6 vòng 6); HTTP 5xx; vi phạm CSP; lỗi trang; **console của trang không tới bộ kiểm** (tiếng "hoàng yến": MỖI trang bộ kiểm canh phải hát sau khi script game chạy — trước vòng 6 một trang hát là đủ cho mọi trang); **bộ canh không báo về** (nó báo lúc cài; mỗi trang đã hát phải có bộ canh đã báo — trang hát chỉ sau khi bộ canh của nó thử báo, nên hát mà không báo là binding chết; vòng 7); **lỗi listener bị engine nuốt** (console `Error occurs in an event listener` — `cc` bắt lỗi của listener input rồi chỉ ghi log, "lỗi trang" không thấy nó; nguồn duy nhất là input THẬT: cú chạm của bước 3 — vòng 6, trước đó không bước nào chạm thật, phép kiểm chưa từng đỏ được); **lỗi component bị engine bắt** (`onLoad`/`start`/`update`… ném lỗi: engine bắt rồi chỉ in qua `cc._throw` — bộ canh bọc nó; vòng 6); **code nào đó xoá MỌI listener ẩn/hiện của trang** (bọc `cc.game.removeAll` — nơi `off` không callback và `targetOff` đi qua — và `cc.game.clear`). Hai kênh: chính sách console của client (`app_core/plugins/chinh-sach-console.js`) làm rỗng `console.warn`/`console.error` trước mọi script game; bộ kiểm bật công tắc của chính client (`localStorage.debug = '1'`) và báo xoá sạch, lỗi component qua binding `__e2eWatch`, không qua console — P4.6 vòng 5: hai phép kiểm cuối từng mù ở mọi lượt. Module `debug` của socket.io cũng đọc khoá đó, nhưng `'1'` chỉ bật namespace "1" — không namespace nào tên thế, không đổi gì (giá trị như `'*'` thì bật log của socket.io) |

Sau lượt PASS, `run.sh` hỏi **DB production** (`docker exec platform-postgres-1 psql -U platform_owner`, chỉ đọc): người chơi vừa
tạo phải có đúng `10000000/2/1` — số dư tài khoản chính / số tài khoản / số giao dịch xu tặng.

**Móc phía host (P4.2):** thứ trình duyệt trong container không với tới — DB — bộ kiểm xin `run.sh` làm qua tệp trong thư mục
hiện vật: yêu cầu `hooks/<id>.request` (JSON), câu trả lời `hooks/<id>.done`, ghi trọn. Chỉ bốn việc, và chỉ trên thứ lượt chạy
tự tạo hay đang kiểm: `ledger-transfer` (P4.4) chuyển xu giữa tài khoản chính và két của **đúng người chơi của lượt đó** qua
lệnh `docker exec <worker> dotnet Platform.Worker.dll e2e-transfer <tên> to-safe|to-main <số xu> <khoá>` — một giao dịch sổ cái
như mọi giao dịch (`HarnessTransfer`: `PostgresLedger`, bản tin outbox, rồi tự đánh thức relay vì tiến trình chạy một lần không
có vòng `OutboxWakeUp`); chỉ tên `e2e` + 9 chữ số, 1–999 xu, khoá 8–64 ký tự `[A-Za-z0-9_-]` (kiểm ở `run.sh` và lần nữa
trong C#, tối đa 1.000), cùng khoá thì chỉ chuyển một lần; in một dòng JSON gồm lúc lệnh bắt đầu, lúc giao dịch commit và lúc
xong (ms epoch);
`lock-player` khoá **đúng người chơi của lượt đó** (tên phải là `e2e` + 9 chữ số); `bus-outage` giết kết
nối LISTEN của bus (`application_name = 'platform-bus-listener'`) rồi giữ nó chết bằng một phiên DB lặp mỗi 10 ms trong số
giây yêu cầu (≤ 30); `bus-back` chờ hết đợt đó rồi báo lúc listener `LISTEN` trở lại (`pg_stat_activity.query_start`) và số lần đã
giết nó. Hệ quả trên **production** của một lượt `e2e-login`: một người chơi e2e bị khoá ở lại trong DB, và bus chập chờn 3 s
(mỗi lần listener nối lại đều quét bù, nên người chơi thật bị đá muộn tối đa một lần nối lại — đúng điều V7 kiểm).

Socket "chết" = công tắc trong trang theo **từng socket** (bọc hàm dựng `WebSocket` để biết mọi socket; `__e2eKillSockets(path,
nhãn)` giết các socket của đường đó đang mở lúc gọi — socket client mở SAU đó, khi nối lại, vẫn sống — và trả **số socket bị
giết**, bước nào cũng kiểm bằng 1): khung gửi đi mất (ghi lại loại khung, `__e2eDroppedTypes(nhãn)`), và từ P4.2 khung tới cũng
mất (handler `onmessage` của client không được gọi) — sau NAT, khung đá của server không tới. `__e2eLiveSockets(path)` đếm
socket còn mở/đang mở, `__e2eOpenedOn(path)` đếm số lần client xin mở một đường (kể cả lần bị đột biến đổi hướng).
Mọi bước dựng tình huống đều kiểm **tiền đề** trước khi kiểm kết quả — soát vòng 4: bước "nối lại" cũ chờ một trạng thái đã
đúng sẵn trước khi giết socket, nên bản gốc chắc chắn trượt mà không ai biết vì chưa chạy lần nào.

Đột biến (`MUTATIONS` trong `login-flow.mjs`; danh sách + bước phải đỏ trong `run.sh`): cái nào bật từ đầu sẽ phá một bước sớm
hơn thì chỉ **kích hoạt từ bước của nó** (`sessionStorage.__e2eArm`, sống qua tải lại trang): `logout-throws` (từ bước 7),
`no-reconnect` (9b), `kick-reason-4` và `kicked-tab-keeps-sockets` (10a: đọc khung `[2,true,0]` của server thành lý do 4; bỏ
qua lệnh đóng socket trong lúc xử lý một `LogOut` của server), `stale-ws-token` (10b, chỉ trang A), `shared-flag-overwritten`
(10c: `ownsStoredLogin` luôn đúng), `logged-out-tab-reconnects` (11), `ignore-lost-socket` (12), `interrupted-load-left` (13),
`popup-refade-lost` (14), `locked-load-left` (15), `refused-login-stays` và `refused-reopening` (17: bỏ `logoutLocally` của vá
5.2; socket sảnh mở ra bị đổi sang đường không phục vụ — 404, như 401 thời P3), `drop-pushed-310` (10', chỉ trang A: khung `310`
server gửi không tới client — như server không đẩy số dư) và `drop-table-list` (9c, trang A: khung `300` không tới — như P3 không
trả lời danh sách bàn). P4.6: `lobby-removes-every-show-listener` (9d: rời sảnh thì xoá sạch listener ẩn/hiện), `off-lobby-no-quick-reconnect`,
`refused-login-stays-off-lobby`, `no-minigame-quick-reconnect`, `minigame-reconnect-storm`, `ping-loop-counts-from-pong`,
`hidden-tab-reconnects` (vá #4, vòng 1); `kick-unheard` (18: khung `LogOut` của server không tới trang), `sweep-via-targetoff`,
`sweep-via-removeall` (19: xoá sạch bằng `targetOff`/`removeAll`; vòng 4); `console-silenced`, `sweep-watch-unwired` (từ đầu:
hai kênh của phép kiểm cuối bị bịt; vòng 5); `touch-listener-throws` (3: nút ném lỗi ngay sau khi chạy thật lần chạm — engine
nuốt), `update-throws` (từ đầu: `LobbyViewController.update` ném một lần — engine bắt; vòng 6); `click-listener-throws` (3:
callback OK của hộp xác nhận ném lỗi trước khi làm gì — không đăng xuất REST, server không đá, sảnh vẫn đăng nhập; bước chạm vẫn
xanh, bước "lobby logged out" đỏ trước tiên; vòng 8–9: ném trong `logoutLocally` thì đã SAU lần đăng xuất REST — server đá
phiên làm thay, bước đích xanh, self-test đỏ sai chỗ — dựng lại trên stub cục bộ đá phiên như gamehost, `STUB_KICK=1`; bản vá
vòng 9 chạy trên staging thật ở self-test `36b7b47`: đỏ trước tiên ở đúng bước đích). `sweep-watch-unwired` cắt binding chỉ ở tab B (vòng 8): tab B vẫn hát mà bộ canh không báo — chỉ nửa "mỗi trang đã
hát phải có bộ canh đã báo" của phép kiểm nhận ra. `keep-stale-logoutcb` mô phỏng đúng lỗi vòng 1 — bỏ qua các lệnh xoá
`logoutCb` **trong** `logoutLocally` (kể cả cái ở `close()` nó gọi) nhưng vẫn để câu trả lời `LogOut` dùng hết callback như
thật; `keep-logoutcb-on-close` bỏ qua lệnh xoá ở mọi nơi khác. Phép kiểm "lỗi listener bị engine nuốt" chỉ bắt được lỗi
trong input THẬT: OK của hộp đăng xuất ở bước 3 (`CallLogout` ⇒ `logoutLocally()` chạy ngay trong listener chạm); các cú bấm
khác của bộ kiểm (`node.emit('click')`) không qua bộ điều phối input — lỗi của chúng làm `page.evaluate` thất bại ⇒ "harness
ran to the end" đỏ.

**Ngân sách đăng ký:** mỗi lượt `e2e-login` đăng ký một người chơi; `e2e-login-self-test` đăng ký **43** (2 lượt gốc + 41 đột
biến), tất cả từ một địa chỉ (VPS), khoảng 11 lượt mỗi giờ (đo ở `36b7b47`: 3 giờ 56 phút). Server cho **30 lượt đăng ký mỗi giờ mỗi địa chỉ** (cửa sổ cố định, `IdentityEndpoints`):
chạy self-test tối đa một lần mỗi giờ — quá ngân sách thì các đột biến cuối đỏ ở bước đăng ký chứ không ở bước chúng nhắm
(self-test báo sai). Thứ tự khi xác minh một bản triển khai: `e2e-login` (msgpack, json) trước, self-test sau cùng, một lần.
Cuối mỗi lượt bộ kiểm tự đăng xuất phiên cuối (`cleanup: the last login ended`), và trước mỗi lần đăng nhập đè lên một phiên
còn sống (bước 12, 15) thì đăng xuất phiên đó: token chết theo trình duyệt, nhưng phiên trên server thì không (soát vòng 6: mỗi
lượt từng để lại 2 phiên sống 7 ngày). `dismiss()` chờ popup đóng HẲN (hiệu ứng mờ 0,3 s) như lần chạm kế tiếp của người chơi. Chữ ký socket trong khung JSON ghi ra `frames.jsonl` được che như token.

**Giới hạn đã biết:** mỗi lượt chạy trên production để lại một người chơi thật trong DB production (lab, xu ảo) — từ P4.0
bộ kiểm chạy trên **staging** trước khi triển khai (mục 12); chưa có bước riêng cho: nhánh `404` khi quay lại tab (cần khoá
tài khoản thật), hai tab đua nhau với token trong cùng một khoảnh khắc (`sentRefreshToken`, `loginEpoch`), việc `signOut` xoá
chữ ký trong bộ nhớ (bước 3 kiểm thẳng giá trị, không kiểm hệ quả); bước 15 tiêm câu trả lời 404 chứ không khoá tài khoản thật.

## 12. Staging, e2e trước triển khai, đo tải (P4.0)

> **Tình trạng (2026-12-12):** triển khai đi thẳng production theo chính sách lab của chủ dự án (`deploy --without-staging`, mục 5;
> chủ dự án là người thử). Staging còn dùng cho quay lui (`rollback` vẫn đòi staging), đo tải và diễn tập; phần dưới là cách nó chạy.

**Vì sao:** các vòng soát P3 liên tục tìm lỗi trong chính bộ kiểm vì nó chỉ chạy được SAU triển khai (điều kiện vào P4 số 7).
Từ P4.0 mọi commit phải đi qua staging trước khi lên production.

**`tools/vps.sh stage [--keep] [--client <release id>] [--upgrade-from <commit>|production] [--self-test] [--taixiu-self-test] [--tables]`**
(`deploy/scripts/stage.sh`, checkout riêng `/home/deploy/stage`,
một ref riêng cho mỗi lượt `staged/<commit>-<giờ UTC>-<pid>`, xoá khi lượt xong — nhánh `stage` chung trước P4.6 vòng 2 là ref
cũ, `prune-run-refs.sh` dọn):
- Dựng project Compose **`platform-staging`** = `deploy/compose.yml` + lớp phủ `deploy/compose.staging.yml`: **cùng image, cùng
  nhãn** production sẽ chạy; mạng riêng `platform-staging_backend`; DB trên **volume đĩa riêng của stack**
  (`platform-staging_pgdata`, xoá khi dỡ và xoá theo tên trước mỗi lần dựng; từ P4.5 — tmpfs mất khi container dừng, V8 khởi
  động lại DB; commit trả fsync như production); **không publish cổng**;
  mật khẩu DB sinh ngẫu nhiên cho riêng stack đó (`/home/deploy/staging/.env`, 600, không bao giờ in ra). Lớp phủ chỉ đổi thứ
  bắt buộc khác: tên `staging.platform.internal` (`PublicOrigin` + Caddy, test kiến trúc kiểm cả hai stack), chứng chỉ từ CA
  riêng của Caddy (`PLATFORM_CADDY_GLOBAL=local_certs`), `Realtime__OpeningsBurst` và `Realtime__OpeningsPerMinute` nâng cho bộ
  sinh tải (production: xô 1.000 lần mở mỗi IP, nạp 120/phút — THIET-KE-P4 §4.7.1, sóng nối lại), trần RAM
  `gamehost`/`caddy` 4 GB để **đo** (trần production đặt theo số đo), bộ sinh tải 6 GB.
- Dựng bằng chính đường triển khai của production (`rollout.sh`, mục 5: nhãn theo nội dung, `gamehost` bắt đầu ở màu xanh,
  trạng thái màu `~/staging/gamehost.env`), kiểm phiên bản đang chạy (`verify-revision.sh platform-staging …`, gồm Caddyfile), rồi
  chạy **bảy bộ kiểm**, theo thứ tự: **boot-to-login** · **taixiu-flow msgpack** · **taixiu-flow json** ·
  **taixiu-scenarios msgpack** · **taixiu-scenarios json** (mục 13) · **login-flow msgpack** · **login-flow json** —
  bằng client thật: bản phát hành hiện hành của production (`/srv/client/current`, chỉ đọc), hoặc — với
  `--client <id>` — một bản **chỉ dành cho staging** do `tools/vps.sh client-stage [dir]` đưa lên kho (`client_release.py
  stage`: dựng release như `publish` nhưng không đổi `current`, ghi "stage" vào `history.log`, giữ 5 bản mới nhất; kiểm luật
  đường bất biến nhưng không ghi vào đó). Client được chọn **một lần, dưới khoá**, và phục vụ từ **thư mục bản phát hành**
  (`/srv/client/releases/<id>`, không qua `current`): một lần `client` giữa lượt không đổi được thứ staging phục vụ lẫn thứ
  bản ghi nói. Thứ tự phát hành theo cặp: xem mục 5 ("Production = một CẶP").
- `--upgrade-from <commit>|production` — **bộ kiểm nâng cấp**, chạy trước bảy bộ trên (soát P5.6, C-4: staging luôn dựng từ
  DB rỗng và một màu; đường thật của production — DB đang có dữ liệu được migrate dưới một `gamehost` cũ đang phục vụ, rồi
  đổi màu — chạy lần đầu ở chính production). Stack được dựng ở `<commit>` (chữ `production` = commit trong
  `~/deploy-state/production.commit`) trên DB rỗng bằng **script của chính commit đó** (checkout staging dời sang nó, như
  checkout triển khai của production từng đứng ở đó: `tags.sh`, `rollout.sh`, tệp compose của nó); một người chơi đăng ký và
  **ở lại trong sảnh** (`e2e/run.sh taixiu-upgrade`, bộ kiểm của commit ĐANG kiểm, chạy từ bản sao `~/staging/upgrade/e2e`);
  rồi commit đang kiểm được rollout **dưới chân người chơi đó** bằng đúng `rollout.sh` (migrator trên DB commit cũ để lại →
  api, worker → Caddy reload → `gamehost` qua hai màu); người chơi — trang không tải lại — phải còn đăng nhập, đúng số dư
  sổ cái, và chơi trọn một ván Tài Xỉu với một người đăng ký SAU nâng cấp. Bảy bộ còn lại chạy trên stack đã nâng cấp. Bản ghi
  PASS có thêm `"upgradedFrom":"<commit>"` và bộ `taixiu-upgrade` — cổng chưa đòi, để sau này đòi được. Commit nguồn phải có
  `rollout.sh` và lớp phủ staging (từ P4.6); rollout hỏng hay bộ kiểm chết trước khi người chơi vào sảnh ⇒ không ghi gì, và
  checkout luôn trở về commit đang kiểm. Thêm 2 lượt đăng ký; thời gian = build image của commit cũ nếu thiếu + một lượt rollout.
- `--taixiu-self-test`: sau các bộ kiểm, self-test của bộ kiểm Tài Xỉu (`e2e/run.sh taixiu-self-test`, mục 13): 26 đột biến,
  54 lượt đăng ký — tự giãn nhịp dưới giới hạn 30/giờ mỗi địa chỉ (staging cũng 30/giờ), ~2 giờ.
- **Vòng lặp nhanh khi một bộ kiểm đỏ** — `--suites <a,b,…>` và `--continue` (2026-10-10: trước đó một bộ đỏ là dừng, gỡ
  stack, và mỗi lần thử lại tốn ~20 phút build + khởi động):
  ```bash
  bash tools/vps.sh stage --keep --continue                       # lượt đầu: chạy HẾT các bộ dù có bộ đỏ, để stack lại
  bash tools/vps.sh stage --keep --suites taixiu-flow-msgpack,taixiu-scenarios-json --continue   # chỉ các bộ nêu tên, trên stack đang chạy
  bash tools/vps.sh stage                                         # khi đã xanh: lượt đầy đủ, stack mới — CHỈ lượt này ghi PASS
  ```
  - `--suites` chạy **đúng các bộ nêu tên, theo thứ tự nêu** (`boot-to-login`, `taixiu-flow-msgpack`, `taixiu-flow-json`,
    `taixiu-scenarios-msgpack`, `taixiu-scenarios-json`, `login-flow-msgpack`, `login-flow-json`, `taixiu-self-test`,
    `login-self-test`). Stack do `--keep` để lại được **dùng nguyên trạng — không build, không khởi động, DB giữ nguyên thứ
    các lượt trước để lại** — khi `verify-revision.sh` nói nó là của checkout này (dịch vụ đúng nhãn nội dung, khoẻ, một màu
    `gamehost`, đúng Caddyfile: commit **chỉ sửa bộ kiểm** dùng lại được stack của commit trước), phục vụ đúng client được hỏi
    (không hỏi client nào ⇒ dùng client stack đang phục vụ, và in ra), và không mang cấu hình runtime của một lượt đo tải
    (`runtime-*.env`). Không thoả ⇒ dựng stack mới như thường. Dòng đầu nói rõ: `stage: using the stack left up for this
    checkout as it is …` hay `stage: building and starting …`.
  - `--suites` **không bao giờ ghi PASS**, kể cả khi mọi bộ nêu tên đều xanh — một phần của cổng không phải là cổng; dòng cuối
    nói thế (`… NO PASS recorded: --suites runs a part of the gate`). Bản ghi PASS cũ của cặp **vẫn bị xoá** lúc lượt bắt đầu
    (luật "PASS không sống lâu hơn lượt đến sau" áp cho mọi lượt): sau khi sửa xong phải chạy một lượt `stage` đầy đủ.
  - `--continue`: bộ đỏ không kết thúc lượt; các bộ còn lại vẫn chạy, cuối lượt liệt kê bộ đỏ (`stage: FAIL at e2e a b — 2 of
    7 suite(s) failed (passed: …)`) và thoát 1. Lượt đầy đủ có `--continue` mà **không** bộ nào đỏ thì ghi PASS như thường.
    Với `--upgrade-from`: bộ kiểm nâng cấp đỏ SAU khi rollout xong ⇒ đi tiếp (stack đã là của commit này); rollout hỏng hay
    người chơi chưa kịp vào sảnh ⇒ vẫn dừng ngay.
  - Không ghép `--suites` với `--upgrade-from` (bộ đó tự dựng stack của nó) hay hai cờ self-test (nêu tên chúng trong danh
    sách). **Lưu ý khi dùng lại stack:** giới hạn 30 lượt đăng ký/giờ/địa chỉ vẫn đếm các lượt trước (mỗi bộ Tài Xỉu 2, mỗi
    bộ đăng nhập 1) — lặp nhiều vòng trong một giờ thì bước đăng ký đỏ; DB không rỗng (bảng xếp hạng đầy dần).
- **`--tables` — lát mỏng bàn bài trên staging (P6.L):** `bash tools/vps.sh stage --tables [--keep]` (bộ đỏ thì lặp: `stage
  --tables --keep --suites tienlen-flow-json --continue`). Stack dựng với công tắc duy nhất của bàn bài `Tables__Slot=1` cho
  `api` (get-bid trả `servers[]`) **và cả hai màu** `gamehost` — qua `~/staging/tables.env`, tệp `compose.staging.yml` đọc khi
  có (`required: false`; không có ⇒ stack y như hôm nay). Stack lên xong, trước bộ kiểm đầu tiên, game 1 (Tiến Lên — V013 thêm
  vào ở trạng thái **đóng**) được mở bằng chính lệnh vận hành `docker exec platform-staging-worker-1 dotnet Platform.Worker.dll
  game-switch 1 open --by stage --note "thin slice"` (mục 15); mở không được ⇒ lượt đỏ ngay, không bộ nào chạy. Sau bảy bộ
  thường chạy thêm `tienlen-flow-msgpack`, `tienlen-flow-json` (`e2e/run.sh tienlen-flow … books`: hai người chơi, 2 lượt đăng
  ký mỗi bộ; sổ của host đọc qua hai móc `tienlen-rounds`, `tienlen-wallets`, cùng đường `docker exec
  platform-staging-postgres-1 psql` như móc Tài Xỉu); hai bộ này chỉ chạy được với `--tables`, và client phục vụ phải có Tiến
  Lên (bản đang sống, hoặc `--client <id>`). **Chứng minh:** commit này cùng client đó chơi trọn hai ván Tiến Lên bằng nút thật
  qua socket bàn `/ws/cardgame-s1` ở cả hai bộ mã, tiền khớp tới từng xu với sổ cái (giữ chỗ, quyết toán, phế), và bật bàn bài
  không làm đỏ bảy bộ cũ. **Không chứng minh** thứ production chạy — production không đặt `Tables:Slot` tới P6.6 — nên lượt
  **không bao giờ ghi PASS** (dòng cuối: `NO PASS recorded: production does not run the tables`) và, như mọi lượt của cặp, **xoá
  PASS cũ**: chạy `--tables` TRƯỚC lượt `stage` thường ghi PASS cho cổng. Cũng không chứng minh đổi màu khi có bàn: **mỗi lần
  đổi màu `gamehost` trên stack có bàn huỷ và hoàn tiền mọi ván bài đang chơi** (màu mới nhận slot, quét epoch cũ rồi mới phục
  vụ; đánh nốt ván trên màu cũ là việc *retiring* của P6.6) — vì vậy `--tables` không đi với `--upgrade-from`, hai bộ Tiến Lên
  chạy trên stack không đổi màu (khoá staging giữ đo tải và diễn tập ở ngoài), và trên stack `--keep` có bàn chỉ chạy `load
  --switch-after`, `--kill-after`, `--stop-after` khi không có ván bài nào đang chơi. Stack `--keep` để lại chỉ được `--suites`
  dùng nguyên trạng khi lượt hỏi đúng thứ nó được dựng cùng — có bàn hay không.
- `--self-test`: sau các bộ kiểm, chạy thêm self-test của bộ kiểm đăng nhập (`e2e/run.sh login-self-test`: mọi đột biến phải
  đỏ, và đỏ TRƯỚC TIÊN ở đúng bước nó nhắm) **trên staging** — không trên production: 43 lượt đăng ký (giới hạn 30/giờ mỗi
  IP ở production), tối đa 43 người chơi bị khoá và 43 lần bus mất 3 s (lượt đỏ sớm dừng trước hai bước đó). Dài: đo ở
  `36b7b47` 4 giờ 12 phút cả lượt, 3 giờ 56 phút riêng self-test; bản ghi PASS có thêm `login-self-test`.
  Mọi lượt còn phải chạy tới bước cuối: bước "the run reached its last step" đỏ khi `run()` trả về sớm, dù không bước nào đỏ
  trước đó (P4.6 vòng 4: bước 18 từng trả về lặng lẽ và lượt vẫn PASS, thiếu bước 19).
- Trình duyệt e2e tin **đúng** CA staging, kiểm chứng chỉ vẫn bật: Chromium nhận băm khoá (SPKI) của gốc + trung gian Caddy
  (`--ignore-certificate-errors-spki-list`), Node nhận gốc qua `NODE_EXTRA_CA_CERTS`. Chứng chỉ từ CA khác hay sai tên vẫn hỏng.
- Đạt mọi bộ (và checkout vẫn đúng commit đã build — không gì dời nó trong lượt) ⇒ ghi
  `/home/deploy/stage-results/<commit>.<client>.json` (giữ 100 bản ghi mới nhất cộng mọi bản của mười commit production gần
  nhất — `prune-records.sh`; production còn giữ bản sao của nó, mục 5). **Cổng production (`stage-gate.sh`) từ chối cặp không có
  bản ghi đó.**
- **PASS không sống lâu hơn một lượt đỏ đến sau** (soát P5.6, C-4): bản ghi của cặp bị **xoá ngay khi một lượt stage của cặp
  đó BẮT ĐẦU** (dưới khoá, sau khi chọn client) và chỉ được ghi lại khi lượt đó PASS. Lượt đỏ — kể cả đỏ chập chờn — hay bị
  giết giữa chừng ⇒ không còn bản ghi ⇒ cổng từ chối tới khi stage lại xanh. Trước đó bản ghi cũ ở lại, cổng chỉ hỏi "cặp này
  đã TỪNG qua chưa". (Bản sao production giữ ở `~/deploy-state/records/` không bị đụng: đó là đường quay lui của cặp
  production đã chạy.) `--down` không xoá bản ghi nào.
- Mặc định dỡ stack khi xong; `--keep` để lại (cho `load` hoặc để xem). `stage-down` dỡ. Một khoá (`flock`) cho cả `stage`,
  `load`, `load-self-test` lẫn `taixiu-server-self-test`, do `tools/vps.sh` lấy **trước** khi dời checkout `/home/deploy/stage`
  và chuyển cho kịch bản qua fd 9: hai lượt không bao giờ chồng nhau, và lượt đang chờ không dời checkout của lượt đang chạy.

**Cổng production đòi cả CI** (soát P5.6, C-4 — trước đó chỉ đòi bản ghi stage: commit làm hỏng khôi phục hay một bài đua, hoặc
chưa từng chạy CI, vẫn lên được vì stage chỉ chơi vài ván sạch):
- `tools/vps.sh test` (`deploy/scripts/ci.sh`) ghi kết quả theo commit vào `/home/deploy/ci-results/<commit>.json`
  (`deploy/scripts/ci-record.py`; giữ 200 bản mới nhất): `{"commit":"…","ci":"PASS"|"FAIL","finishedAt":…,"python":{ran,
  failed, skipped},"caddy":{status},"backend":{total, failed, succeeded, skipped},"floors":{…},"why":[…]}`.
- **PASS** = cả ba bước (test Python của `tools/`, tự kiểm Caddyfile, `dotnet test` toàn solution trên PostgreSQL) đã chạy,
  thoát 0, **và** dòng tổng kết của chính nó nói thế, **và** số bài QUA không dưới sàn: Python ≥ 200, .NET ≥ 1.000
  (`MIN_PYTHON_PASSED`, `MIN_BACKEND_PASSED` trong `ci-record.py`; đo ở `ce31b0c`: 212 và 1.104). Mã thoát 0 một mình không
  đủ (từng nói dối: `| tail`, chạy sai thư mục ra 0 bài, bộ test tự bỏ qua DB); lượt rỗng hay bị bỏ qua không thể PASS. Sàn chỉ
  nâng lên, không phải mục tiêu; xoá bài hợp lệ làm tụt dưới sàn thì hạ sàn trong cùng commit, có lý do.
- **Bước Python còn bị giữ theo chính checkout của nó** (2026-10-10) — cái sàn tự đi theo từng bài mới viết, không ai phải
  nâng, và một lần "bỏ qua" không núp dưới nó được. Bộ test `tools/` **cố ý bỏ qua** ở máy thiếu công cụ (máy phát triển:
  không `flock`, không symlink… — `tools/hermetic.py`); chính bộ phận quyết định bỏ qua đó mà quyết sai **trên VPS** thì
  giấu luôn các bài nó canh, mà 200 bài QUA vẫn đủ. Nên `ci-record.py` đòi thêm:
  - **đã chạy không ít hơn số bài checkout định nghĩa**: đếm từ mã nguồn (`ast`, không import) các hàm `test*` của lớp ở
    tầng trên cùng trong `tools/test_*.py` — đúng thứ `unittest` thu thập. Ít hơn ⇒ `only N Python tests ran: fewer than
    the M this checkout defines`. (Bài bị bỏ qua vẫn tính là "đã chạy" theo cách đếm của `unittest`; lớp được hai lớp khác
    kế thừa chạy bài của nó hai lần nên chạy **nhiều hơn** là bình thường.) Tệp test không đọc được thành Python ⇒ FAIL,
    nêu tên tệp.
  - **bỏ qua không quá `MAX_PYTHON_SKIPPED` = 3**: VPS chỉ thiếu **một** thứ — bản build client thật — và đúng ba bài cần nó
    (`tools/test_client_release.py`: `test_the_real_build_yields_twenty_png_avatars` và hai bài của `RealBuildTests`). Thêm
    một bài bị bỏ qua ⇒ `N Python tests were skipped: more than the 3 this machine may skip`. **Đừng nâng số này cho CI
    xanh**: tìm xem VPS bỏ qua bài nào và vì sao; chỉ nâng khi thêm một bài thật sự không chạy được ở đó, trong chính commit
    thêm nó. `tools/test_ci.py` đếm ba bài đó từ decorator (`REAL_BUILD`) và đòi hằng số **bằng** số đếm được — thêm bài thứ
    tư dưới decorator ấy mà quên hằng số là đỏ ngay ở máy phát triển.
  Kết quả: số bài QUA ≥ (số bài định nghĩa − 3) — 498/501 ở cuối đợt này (2026-10-10; con số tự đổi theo từng bài mới). Bản ghi nêu cả hai trong `floors`: `pythonDefined`,
  `pythonSkipped`. `MIN_PYTHON_PASSED` = 200 giữ nguyên làm chốt cuối (checkout không đếm được bài nào). Test
  `test_this_checkout_defines_no_more_tests_than_unittest_finds_in_it` chạy ở mọi máy: lớp có hàm `test*` mà không ai thu
  thập (mixin không lớp nào dùng) sẽ làm MỌI lượt CI đỏ — nó bắt ở máy phát triển trước.
- **Bước backend cũng bị giữ theo chính checkout của nó** (G-3, 2026-10-10) — thay cho con số "được bỏ qua mấy bài" phải sửa
  tay mỗi lần thêm một bài đo. Test của backend tự bỏ qua theo **hai** kiểu: bài **đo, chỉ chạy khi được yêu cầu** (câu lệnh
  đầu của một `[Fact]` — hoặc của một `[Theory]` mà mọi dòng là `[InlineData]`: `if (Environment.GetEnvironmentVariable("X")
  != "1") { Assert.Skip("… not a CI check …"); }`, `"1"` hoặc một từ riêng như `"keeper"` —
  `LEDGER_BENCH`, `NARRATOR_BENCH`, `BALANCE_BENCH`, `BALANCE_BENCH_HERD`, `DEAD_CONNECTION`), và — ở máy **không có DB** —
  mọi bài cần DB (`PostgresFixture`). Máy CI có DB, nên `ci-record.py` đọc **mã nguồn** `backend/tests/**/*.cs` (không build,
  bỏ `bin/`, `obj/`) rồi đòi:
  - **đã chạy không ít hơn số bài mã nguồn định nghĩa tối thiểu**: mỗi `[Fact]` một bài, mỗi dòng `[InlineData]` một bài,
    mỗi `[MemberData]` / `[ClassData]` ít nhất một (`[Theory]` không tính — các dòng của nó được tính). Là **cận dưới**:
    `[MemberData]` thường cho nhiều dòng (hôm nay: tối thiểu 2.039, chạy thật 2.184). Ít hơn ⇒ `only N backend tests ran:
    fewer than the M this checkout's sources define at the least`.
  - **bỏ qua không quá số bài đo mà checkout định nghĩa** (hôm nay 10: bảy `[Fact]` và một `[Theory]` ba dòng) ⇒ `N backend
    tests were skipped: more than the M this checkout defines as opt-in measurements`. Thêm một bài đo ⇒ con số tự tăng,
    không ai sửa gì. Một `[Theory]` có cổng được đếm **mỗi dòng `[InlineData]` một bài** (`dotnet test` bỏ qua từng dòng,
    cùng tên hàm); `[Theory]` có cổng mà lấy dòng từ `[MemberData]` / `[ClassData]` thì **không đếm được từ mã nguồn** ⇒ CI
    đỏ với `the backend tests of … (the opt-in measurement … is a theory fed by MemberData …) cannot be counted` — viết các
    dòng ra bằng `[InlineData]`.
  - **mỗi bài `dotnet test` nêu tên là bị bỏ qua phải là một bài đo của checkout** (dòng `skipped <Namespace.Lớp.Hàm>` nó in
    phía trên phần tổng kết; tên suy từ `namespace` / `class` / hàm chứa cổng): một bài thường bị bỏ qua trong khi một bài
    đo lại chạy thì **số** vẫn khớp — tên thì không ⇒ `a backend test was skipped that is no opt-in measurement of this
    checkout: …`. Log không nêu tên bài nào (một bộ in khác) ⇒ chỉ giữ được theo **số**; bản ghi nói rõ:
    `backendSkips.named` = số bài được nêu tên (0 = không giữ được theo tên).
  Bản ghi thêm `floors.backendDefined`, `floors.backendOptIn`. `MIN_BACKEND_PASSED` = 1.000 giữ làm chốt cuối. Test
  `test_this_checkouts_opt_in_measurements_are_each_a_fact_or_a_theory_of_inline_rows_behind_its_own_gate` chạy ở mọi máy và
  đếm cổng theo **cách thứ hai, độc lập**: cổng đặt trong hàm dùng chung, hay viết theo một dạng `ci-record.py` không nhận
  ra, sẽ bỏ qua **nhiều bài hơn** số được đếm và làm CI đỏ oan — nó bắt ở máy phát triển trước. (Nó đã bắt đúng hai thứ đó
  lúc gộp `main` 2026-10-10: bài đo của người kể là một `[Theory]` ba dòng, và `DEAD_CONNECTION` có cổng `!= "keeper"`.)
  **Đã đối chiếu** với log thật của `dotnet test` trên cây **trước** lần gộp đó (máy phát triển, PostgreSQL cục bộ): 2.184
  bài, 6 bị bỏ qua, cả 6 được nêu tên và khớp tên suy từ mã nguồn; cây hiện tại (10 bài đo) và log của CI trên VPS chưa
  được đối chiếu ở đây.
- Bản ghi bị **xoá khi một lượt CI của commit đó bắt đầu**, chỉ ghi lại cùng kết quả của lượt đó: PASS rồi đỏ ⇒ bản ghi nói
  FAIL; lượt bị giết ⇒ không có bản ghi. Bước đầu tiên đỏ là dừng (như trước); bản ghi FAIL nêu bước nào chưa chạy.
- **Chạy lại bài đỏ, một mình, một lần** (từ 2026-10-11, chính sách lab: CI xanh là triển khai; năm lượt liền đỏ vì năm bài
  khác nhau phụ thuộc giờ thật, bài nào chạy riêng cũng xanh): bước backend đỏ mà tóm tắt của chính nó có mặt, đỏ **không quá
  5 bài** (`MAX_RETRIED` — nhiều hơn là cây đỏ, không phải bài chập chờn) và nêu tên đủ từng bài cùng assembly của nó ⇒
  `ci-record.py --retry` viết lệnh chạy lại TỪNG bài một mình (`dotnet <assembly> -method <bài>`, mọi dòng của một theory
  dưới tên phương thức) trong cùng container test. Bài qua khi tóm tắt xUnit của riêng nó cho thấy nó CÓ chạy (≥ 1 — runner
  thoát 0 cả khi bộ lọc không khớp bài nào) và không bài nào đỏ / lỗi / bỏ qua / không chạy. Tất cả qua ⇒ PASS, bản ghi có
  `"retried": [tên…]`, dòng tóm tắt nói `RETRIED alone and passed: …`, số của lượt đầu giữ nguyên (vẫn thấy `failed: 1`).
  Một bài đỏ lần hai, hay không chạy ⇒ FAIL kèm lý do từng bài. Không đủ điều kiện (sập, build hỏng, quá 5, nêu tên ít hơn
  số đếm) ⇒ không chạy lại, FAIL của lượt đầu. Lưới an toàn, không phải chỗ trốn: bài có tên trong `"retried"` là việc phải
  sửa.
- `stage-gate.sh` (cả ba lần cổng được hỏi: từ ngoài, dưới khoá production, trong `deploy.sh`) từ chối commit không có bản
  ghi bắt đầu bằng `{"commit":"<commit>","ci":"PASS",` — `refused: commit … did not pass CI (it has no CI result | its last CI
  run did not pass): tools/vps.sh test on that commit first`. Hai trường hợp không hỏi CI: commit **production đã chạy trong
  mười commit gần nhất** (`production.history` — nó đã qua cổng của ngày nó lên; đường quay lui lúc sự cố không phải chờ một
  lượt test), và commit **có trước khi CI biết ghi kết quả** (cây của nó không có `deploy/scripts/ci-record.py` — `tools/vps.sh
  rollback` tự nhận ra và báo cổng bằng `--before-ci-records`; `deploy` không bao giờ rơi vào đây). `rollback <commit chưa
  từng triển khai>` vẫn bị hỏi CI: không phải lối vòng.
- Thứ tự phát hành server giờ là: `tools/vps.sh test` (xanh, có bản ghi) → `stage` (nên kèm `--upgrade-from production`) →
  `deploy`. Chạy lại CI trên cùng commit giữa `stage` và `deploy` thì bản ghi biến mất trong lúc nó chạy — `deploy` bị từ chối
  tới khi lượt đó xanh.
- Bộ test: `tools/test_stage_gate.py`, `tools/test_ci.py`, `tools/test_stage.py`, `tools/test_vps_production.py` — mỗi luật có
  bài "bị từ chối khi luật bị phá"; mọi script chạy trong sandbox, `docker` là stand-in (CI chạy ngay trên VPS production).

**`tools/vps.sh load --steps P1,P2,… --ramp-per-second R --step-hold D [--final-hold D] [--codec msgpack|json]`**
(`deploy/scripts/load.sh`): chỉ chạy trên staging do `stage --keep` dựng **cho đúng checkout** — mọi nhãn image và Caddyfile
khớp (`verify-revision.sh`; commit chỉ sửa docs/e2e thì vẫn khớp), khác ⇒ từ chối.
- Người chơi thử tạo **một lần mỗi stack** bằng `Platform.LoadGen seed` — gọi thẳng `IIdentityService.SignUpAsync` trong tiến trình
  (đúng đường đăng ký thật, có xu tặng, không qua giới hạn IP của HTTP), mật khẩu ngẫu nhiên rồi vứt; chữ ký socket nằm ở
  `/home/deploy/staging/loadgen/credentials.jsonl` (mất khi dỡ), không bao giờ in ra.
- Mỗi người chơi giả: socket sảnh rồi socket minigame, `LogIn`, đăng ký `1005`/`10001` như client, ping 5 s sau mỗi pong.
  Tăng tới từng mốc, giữ, đo theo **pha**: độ trễ ping→pong / đăng nhập / mở socket (sai số ≤ 2 % phía trên, max chính xác),
  mọi lỗi theo loại; có lỗi ⇒ thoát 1. **Pha giữ chỉ bắt đầu khi mọi người chơi của mốc đã vào xong** (đăng nhập đủ socket,
  hoặc hỏng; chờ tối đa bằng thời gian cho một lần đăng nhập, 30 s) — từ P5.6: trước đó pha giữ bắt đầu ngay khi người cuối
  *khởi động*, nên vài giây đầu của nó là đăng nhập (và ảnh chụp `1005` mỗi lần đăng nhập minigame đọc ở server): chi phí của
  pha tăng nằm trong độ trễ của pha giữ. Sự cố hẹn `D` giây vẫn tính từ lúc bộ sinh tải bắt đầu.
- Mỗi ~5 s lấy mẫu `docker stats` mọi container staging + số kết nối DB của vai trò runtime + bộ đếm CPU của máy chủ
  (`/proc/stat`). Báo cáo:
  `/home/deploy/load-reports/<UTC>/` — `report.json`, `stats.jsonl`, `metrics.log`, `box.json`, `summary.txt` (gồm **KiB mỗi socket** của
  Caddy và `gamehost` so với lúc rảnh). Giữ 20 lượt mới nhất CỘNG mọi lượt mà `docs/*.md` nêu tên (dấu giờ của nó) — bằng chứng
  của THIET-KE-P4 §12.2 không bị lượt mới đẩy mất (`deploy/scripts/prune-load-reports.sh`, P4.6 vòng 5). Chỉ lượt tải của
  commit CÓ script đó làm vậy (nó đọc `docs` của chính checkout): `load.sh` của commit cũ hơn chỉ giữ 20 mới nhất — đo tải từ
  một commit cũ khi đã có 20 lượt mới hơn là mất bằng chứng (P4.6 vòng 6).
- **Số phía server (từ P4.1):** staging cho `gamehost` ghi một dòng số đo mỗi 5 s (`Realtime__MetricsLogSeconds`); `load.sh`
  giữ các dòng đó trong lúc chạy vào `metrics.log`, và `summary.txt` in cạnh mỗi pha: pong p99/max đo ở server, khung và byte mỗi
  giây, độ sâu hàng gửi, `LogIn`, thời gian chờ cửa DB + giấy phép đang dùng, GC, heap, CPU, luồng, các lần đóng và các lần
  mở bị từ chối. p99 phía server là **p99 xấu nhất trong các khoảng 5 s** của pha (không gộp được phân vị).
- Bộ sinh tải chạy chung máy: CPU của chính nó có trong báo cáo; số đo dùng để **so giữa các lần**, chạy khi production yên.
  Từ P4.5 mỗi pha ghi cả **GC của chính bộ sinh tải** (`generatorGc`, dòng `generator gc pause …` trong `summary.txt`: dừng,
  số lần gom, cấp phát, Server/workstation, số heap) — dừng của nó nằm thẳng trong độ trễ nó đo. Dòng số đo của `gamehost` có
  thêm `gc.allocatedMb` (cấp phát trong khoảng), `gc.promotedLastMb`, `gc.heaps`.
- **Chặn nguy cho production (P4-R4, từ P4.5):** trong lúc bộ sinh tải chạy, `load.sh` xem RAM khả dụng của VPS mỗi 2 s; dưới
  `LOAD_MIN_AVAILABLE_MB` (mặc định 1500) ⇒ giết bộ sinh tải, ghi `memory-abort.json`, in "ABORTED". Bộ sinh tải có trần 6 GB.
- **`--runtime S:NAME=VALUE`** (lặp lại được, từ P4.5): cài đặt runtime **chỉ cho lượt này** để so cấu hình — `gamehost` /
  `loadgen`: biến `DOTNET_*` (ví dụ `gamehost:DOTNET_GCDynamicAdaptationMode=0`, `gamehost:DOTNET_GCHeapHardLimit=0x90000000`
  để giả lập trần heap của production); `caddy`: `GOMEMLIMIT` / `GOGC` (ví dụ `caddy:GOMEMLIMIT=2899102924` = mức Caddy production
  cũ tự đặt). Mỗi lượt nêu đủ cài đặt của nó; không nêu ⇒ cấu hình của image, như production. Trước lượt, `gamehost` được đưa
  tới cài đặt đó bằng đổi màu, Caddy được tạo lại — chỉ khi cài đặt đổi; `runtime.txt` (và đầu `summary.txt`) ghi biến runtime
  thật của tiến trình. Tệp nằm ở `/home/deploy/staging/runtime-*.env`; `stage.sh` xoá chúng — commit được stage luôn chạy như
  production. Cài đặt mà compose production đã đặt thì thắng.
- **Cái MÁY trong lúc chạy — `box.json`, MỌI lượt (từ 2026-10-10; `deploy/scripts/load-box.py`).** VPS là một máy ảo: hypervisor
  **lấy bớt chu kỳ CPU** của nó (*steal*), và trước đây không lượt nào ghi lại bị lấy bao nhiêu. Ba lượt V16 3–4–5 giữ
  **cùng** số khung (27,5xx/s) mà Caddy — không đổi một dòng — dùng 106 % rồi 128 % rồi 179 % CPU, bộ sinh tải 101 / 116 /
  153 %, và độ trễ đi theo (cược p99 104 → 167 → 361 ms). **Kết luận phải nhớ: trên máy này, độ trễ của hai lượt không so
  được với nhau, và không lượt nào đem đối chiếu với mục tiêu được, nếu không nhìn steal của chính lượt đó.**
  - *Ghi gì:* cùng mỗi lần lấy mẫu container (~5–6 s), `load.sh` chép **nguyên bộ đếm** của `/proc/stat` của máy chủ (dòng `cpu`
    và từng `cpuN`: user, nice, system, idle, iowait, irq, softirq, **steal**) vào `stats.jsonl` (`"proc_stat"`). Không cài gì
    thêm. Một **cửa sổ** = hai lần đọc liên tiếp; tỉ lệ = hiệu bộ đếm ÷ tổng hiệu, nên bộ lấy mẫu có dừng rồi chạy lại thì chỉ
    là một cửa sổ dài hơn, không sai. Cửa sổ nào có bộ đếm **đi lùi** (máy khởi động lại, bộ đếm tràn) thì **bỏ và đếm**
    (`dropped`), không đoán.
  - *Đọc ở đâu:* `summary.txt` — mỗi pha một dòng `box cpu user … system … iowait … idle …  steal avg … p99 … max …`, và cuối
    phần tóm tắt mục **`the box (…box.json):`**; `verdict.txt` — đúng các câu đó ở dạng `note …` (cùng một nguồn chữ:
    `box.json` → `"notes"`). Trong pha giữ: user/system/iowait/idle/**steal avg · p99 · max** của cả máy; **từng CPU** (steal
    trung bình, cửa sổ tệ nhất, % bận); và **con số tham chiếu không phụ thuộc mã của ta**: *CPU của Caddy và của bộ sinh tải
    trên 1.000 khung* trong pha giữ (`ms CPU / 1.000 khung` = `cpu % × 10.000 ÷ khung/s`; khung = nhận + gửi của `gamehost`).
    Hai lượt cùng commit mà con số này lệch nhau ⇒ **cái máy** khác đi, không phải mã.
  - *Ngưỡng:* steal **trung bình > 1 %** hoặc **một cửa sổ > 5 %** trong pha giữ ⇒ câu `THE BOX WAS STOLEN FROM during this
    run (…): its latency numbers are not comparable with another run's`. Đây là **ghi chú, không phải phép kiểm**: lượt chạy
    trên máy bị lấy CPU vẫn là một lượt; tiền, số ván, đối soát vẫn được chấm như thường. Nhưng hai phép **độ trễ** của V16
    (`the hold's bets were answered within …`, `the hold's balance refreshes (cmd 310) …`) khi **đỏ** thì tự ghi ngay trong
    dòng của mình `; THE BOX WAS STOLEN FROM during the hold (steal avg …, worst window …): this number is not comparable
    with another run's` — người đọc một dòng FAIL thấy ngay, không phải mở phần ghi chú.
  - *Cách đọc một lượt trên máy bị lấy CPU:* (1) nhìn câu STOLEN và steal p99/max — steal cao trong vài cửa sổ làm hỏng **p99**
    trước khi làm hỏng trung bình; (2) so `ms CPU / 1.000 khung` của Caddy với lượt tham chiếu (lượt 3: ≈ 38,5 ms): cao hơn
    hẳn ⇒ máy chậm đi, **đừng** kết luận hồi quy từ lượt này; (3) số **bên trong host** (`taixiu.bet.confirm`, batch) cũng
    chịu steal — steal không chừa ai; (4) muốn có con số để đối chiếu mục tiêu: chạy lại khi steal < 1 %, hoặc dùng lượt
    ghim (dưới) để ít nhất tách hai phía. Máy không đọc được `/proc/stat` ⇒ ghi chú nói rõ **"NOT recorded"** — không bao
    giờ được hiểu là "không bị lấy".
- **`--pin [--pin-slow-ms N]` — LƯỢT GHIM (P-7; chỉ staging, chỉ khi không có sự cố nào).** Bộ sinh tải + Caddy ("phía
  lái") chạy trên **CPU 0–2**, game host + PostgreSQL ("phía được phục vụ") trên **CPU 3–7**, để hai phía không giành chu kỳ
  của nhau; kèm **log câu lệnh chậm** của PostgreSQL cho riêng lượt đó. Lệnh:
  `tools/vps.sh load --steps 10000 --ramp-per-second 200 --step-hold 30m --taixiu-bets-per-second 100 --taixiu-bunch-last 15s
  --taixiu-chat-per-second 2 --pin` (ngưỡng mặc định 20 ms; đổi bằng `--pin-slow-ms 35`).
  - *Ghim bằng gì, và vì sao:* **`docker update --cpuset-cpus` tại chỗ**, không phải một tệp compose phủ lên. Tại chỗ thì
    không container nào bị tạo lại để ghim, stack vẫn là stack `stage --keep` để lại, và đường về là **một lệnh mỗi
    container**. Một tệp compose phủ sẽ phải tạo lại PostgreSQL, Caddy và game host **hai lần** (ghim, rồi trả), và lượt bị
    giết giữa chừng để lại một stack không còn là stack đã stage (`verify-revision.sh` từ chối). Docker **không xoá** được
    cpuset bằng `update` (chuỗi rỗng = "không đổi") ⇒ "trả lại" nghĩa là đặt về **mọi CPU** (`0-7`).
  - *Runtime phải biết số CPU của mình:* .NET và Go định cỡ theo số CPU **lúc khởi động** (heap của GC, luồng, bộ lập lịch).
    Một tiến trình khởi động với 8 CPU rồi bị bó vào 5 thì có 8 luồng GC giành 5 lõi — sai đúng cái đang đo. Nên lượt ghim
    thêm vào cài đặt runtime **của riêng lượt** (cơ chế `--runtime`): `DOTNET_PROCESSOR_COUNT=5` cho `gamehost`, `=3` cho bộ
    sinh tải, `GOMAXPROCS=3` cho Caddy — trừ khi lượt tự nêu các biến đó. Hệ quả: game host của lượt là **một màu mới**
    (đổi màu như mọi lượt có `--runtime`), mọi phiên DB của nó được mở **sau** khi log chậm đã bật.
  - *Log câu lệnh chậm:* `log_min_duration_statement = N` và `log_parameter_max_length = 0` (không giá trị tham số nào — id
    người chơi, số tiền — được ghi) đặt cho **các phiên MỚI của vai trò runtime** `platform_app` bằng `ALTER ROLE … SET`,
    trên DB staging. **Không dùng `ALTER SYSTEM`:** `compose.yml` đặt hai tham số đó trên **dòng lệnh** của `postgres`
    (500 ms; 0), mà giá trị dòng lệnh thắng `ALTER SYSTEM` — đặt kiểu đó sẽ không có tác dụng gì; cài đặt theo vai trò thì
    thắng dòng lệnh, và chỉ đụng các phiên của `platform_app` (các câu `psql` của chính bộ công cụ chạy bằng
    `platform_owner`, không bị ghi). Script **đọc lại từ một phiên mới của vai trò đó** trước khi chạy (`pin.json` →
    `"proof"`); không đúng như đã xin ⇒ **không chạy**. Phạm vi: mọi phiên của game host (màu mới), và những phiên mà `api` /
    `worker` mở thêm trong lúc chạy; phiên cũ của `api`/`worker` giữ ngưỡng 500 ms.
  - *Báo cáo có thêm:* `pin.json` (cpuset, container nào, trước/sau, đã trả chưa), `pin.log`, `slow.json` và trong
    `box.json`: **`"pinned": true`**, `"cpusets"`, từng phía bận bao nhiêu trên lõi của nó, và **câu lệnh chậm đếm theo
    LOẠI** — hai từ đầu của câu (`COMMIT`, `INSERT INTO`, `SELECT …`), **không bao giờ hơn** — với p50/p99/max thời lượng,
    bao nhiêu câu rơi vào pha giữ và bao nhiêu rơi vào **"bet line"** (các dòng số đo 5 s của game host có xác nhận cược).
    Log của PostgreSQL được đọc **một lần qua ống** (`docker logs … | load-box.py slow`): không dòng log nào, không chữ nào
    của câu lệnh ngoài hai từ đầu, được ghi ra tệp. Phán quyết: **các phép kiểm KHÔNG đổi**; ghi chú có `PINNED run: … its
    numbers are never to be compared with an unpinned run's` — **không bao giờ đặt số của lượt ghim cạnh số của lượt
    thường**.
  - *Đọc kết quả (câu hỏi của P-7):* batch/`bet.confirm` p99 của **host** tụt rõ so với lượt thường ⇒ cái máy (tranh CPU) là
    giới hạn; không đổi và **không câu nào bị log** ⇒ các bước của chính host; không đổi và có **`COMMIT`** bị log ⇒ đĩa.
    Nhìn `CAVEAT the driving side had no headroom` trước khi tin số của bộ sinh tải: ở lượt 5, Caddy + bộ sinh tải dùng
    **332 %** — nhiều hơn 3 lõi; bị bó vào 0–2 thì chính phía lái nghẽn, và độ trễ bộ sinh tải đo mang cả hàng chờ của nó
    (khi đó chỉ số của host mới đáng tin).
  - *Production chạy CÙNG máy, không ghim:* tiến trình của production, nhân, Docker, chính bộ lấy mẫu vẫn chạy trên **mọi**
    lõi, kể cả 3–7. Ghim chỉ giữ hai phía của **staging** khỏi nhau — nó **không dành riêng** lõi nào; và steal của
    hypervisor rơi vào lõi nào cũng được. Vì vậy phải đọc số **từng lõi** trong `box.json`: lõi 3–7 bận/bị lấy bất thường
    trong lúc host chỉ dùng ~1,6 lõi nghĩa là có thứ khác chạy trên đó.
  - *Trả lại — luôn luôn:* khi lượt kết thúc, và trong `trap` khi lượt bị giết (HUP/INT/TERM): cpuset về `0-7`; `ALTER ROLE
    … RESET` hai tham số rồi **đọc lại từ phiên mới** phải bằng giá trị trước lượt; cài đặt runtime về đúng những gì lượt tự
    nêu, game host **đổi màu thêm một lần** (không phiên nào mở cho lượt còn sống sau lượt), Caddy được tạo lại. Không trả
    đủ ⇒ `load: WARNING: the pinned run was NOT put back whole …` kèm đúng lệnh phải gõ, và ghi chú `WARNING the pin was NOT
    put back whole`. Lượt bị **`kill -9`** thì không trap nào chạy: lượt `load` kế tiếp (ghim hay không) tự đổi màu game host
    về cài đặt của nó, lượt ghim kế tiếp thấy vai trò còn mang cài đặt cũ thì `RESET` trước và nói ra; riêng **cpuset của
    PostgreSQL** thì phải tự gõ `docker update --cpuset-cpus 0-7 platform-staging-postgres-1` (hoặc `stage` lại).
    Tín hiệu chỉ được xử lý **khi bộ sinh tải đã dừng** (bash chờ lệnh đang chạy): giết `load.sh` giữa lượt thì đường về
    chạy sau khi bộ sinh tải kết thúc.
  - *Đóng thế và thật:* `tools/test_load_box.py` (số học của `/proc/stat`: có steal, không steal, bộ đếm đi lùi; phân loại câu
    lệnh; không giá trị nào lọt ra), `tools/test_load_chaos.py` (`load.sh` thật trong hộp cát: thứ tự "đặt vai trò → màu mới →
    ghim → chạy → trả", lượt bị giết vẫn trả, các lần từ chối), `tools/test_load_verdict.py` (ghi chú, dòng FAIL trên máy bị
    lấy CPU). **Bản đóng thế KHÔNG cho biết:** Docker trên VPS có nhận `update --cpuset-cpus` lúc container đang chạy không
    (cgroup v2); `psql -U platform_app` qua socket của container có được tin không (nếu không, script lấy bằng chứng từ
    catalog và nói rõ); .NET 10 và Caddy có định cỡ đúng theo `DOTNET_PROCESSOR_COUNT` / `GOMAXPROCS` không (dòng `generator
    gc … N heaps` trong `summary.txt` phải là 3); định dạng dòng log thật của PostgreSQL 18 (`log_line_prefix`). Lần chạy đầu
    trên VPS trả lời bốn câu đó — xem `pin.json`, `pin.log`, `slow.json`.
- **`--reconnect true`**: socket rơi được nối lại như client có vá 5.1 (0,5–2,5 s; pong trễ ⇒ ngay; lần thử hỏng ⇒ theo nhịp
  vòng ping 10 s), đếm theo mã đóng (`recovered`), thời gian từ lúc rơi tới `[1,true]` mới (`reconnect`, có p95); socket chưa
  về khi hết pha cuối là lỗi (`reconnecting.at.end`). Mỗi lần sảnh đăng nhập phải hiện đúng số vàng lần đầu của nó
  (`balancesKept`; khác ⇒ `balance.changed`, thiếu `cmd 100` ⇒ `balance.missing`). Một socket là của lượt **từ lúc đăng nhập
  xong**, không phải từ lúc mở (`socketsAtEnd` = socket đã đăng nhập; từ 2026-10-10): lần nối lại đang giữa chừng đăng nhập
  khi pha kết thúc vừa là `reconnecting.at.end` vừa là `sockets.missing.at.end` — trước đó nó được đếm là có mặt ("đang nối
  lại 6, thiếu 5"). Lượt bị dừng từ ngoài (`docker stop`, Ctrl+C) **chốt pha đo cuối rồi mới bảo các socket dừng**: vấn đề
  duy nhất nó tự thêm là `run.cut.short` (trước 2026-10-10 các socket được bảo dừng cùng lúc, và những cái đã đóng kịp bị đếm
  là thiếu ở cuối pha giữ).
- **`--taixiu-bets-per-second R [--taixiu-bettor-every N] [--taixiu-window D]`** (P5.5b, V16 của THIET-KE-P5): mọi socket
  minigame theo dõi Tài Xỉu từ lúc đăng ký `1005`; mỗi người thứ N (mặc định 10) cược một cửa cố định, R cược/giây theo lịch
  tuyệt đối và **mở** (mỗi cược gửi riêng), chỉ trong D đầu tiên sau `1002` của ván (mặc định 45 s; staging chạy ván dài như
  production). Đo theo pha (`taiXiu` trong `report.json`, các dòng `taixiu …` trong `summary.txt`): độ trễ từ lúc gửi tới câu trả
  lời (`1000` nhận / `cmd 1` từ chối), độ trải `1002`/`1003` giữa các socket, tổng tiền được nhận (`staked`, đối chiếu được với
  `game.bet`). Vấn đề (thoát 1): từ chối khác "hết giờ" (`taixiu.bet.refused:<lý do>`), cược còn chờ quá 5 s lúc kết thúc
  (`taixiu.bet.unanswered`), lỗi gửi lạ (`taixiu.bet.failed:<kiểu>`). Số dư lần đầu chỉ kiểm cho người **không** cược.
  **Mỗi socket cược nhiều nhất một lần mỗi giây** (`TaiXiuLoadOptions.BetInterval`, từ 2026-10-10): tay người chơi cần ít nhất
  hai lần bấm cho một cược (client xoá số tiền sau mỗi cược), và đó là nửa tốc độ ngân sách cược của một socket ở host (10
  cái, rồi mỗi 500 ms một cái). Lượt được chọn mà người cược vừa cược xong thì chuyển cho người kế còn rảnh; không ai rảnh thì
  **bỏ lượt, không dồn** (đếm vào `skipped`, không vào `skippedPending`). Hệ quả: khi mới có ít người cược — vài giây đầu
  của pha tăng — lượt chạy cược ÍT hơn R thay vì bắt vài socket cược như không client nào cược (V16 lượt 2: 300 cược/s dồn
  lên 20 người cược của giây đầu ⇒ 391 cược bị "thao tác quá nhanh"). Ở pha giữ, phép kiểm 5 của phán quyết vẫn đòi đủ số
  cược: thiếu người cược cho tốc độ đã xin là ĐỎ.
  Từ P5.6 (soát C-5: bộ sinh tải phải làm đúng những gì client làm quanh một ván):
  - **`cmd 310` trên socket SẢNH**, bật sẵn (`--taixiu-refresh-money false` để tắt): mỗi người chơi hỏi số dư đúng chỗ client
    hỏi — mỗi `1002`, mỗi `1004` (mọi client, có cược hay không), 6 s sau mỗi `1003` (lúc lật xúc xắc), và sau mỗi cược được
    nhận: ba lần đọc DB mỗi ván cho MỖI người online, dồn thành ba đợt. Đếm theo pha `refresh.sent/answered/unanswered` +
    độ trễ; câu trả lời gộp (server gộp các lần hỏi đang chờ) tính đủ số lần hỏi. Không có `cmd 310` nào về trong 5 s ⇒ vấn đề
    `lobby.refresh.unanswered`. Sảnh đã đóng thì không hỏi nữa, và những lần hỏi đi theo socket đó không tính là "không trả lời".
  - **`--taixiu-bunch-last D`**: dồn toàn bộ cược của một ván vào D cuối của cửa sổ (THIET-KE-P5 §4.12: người chơi cược muộn —
    300 cược/s trong 15 s cuối), tổng mỗi ván vẫn là R × cửa sổ; mặc định rải đều.
  - **Ảnh chụp `1005` được đọc** (trước đó bộ giải mã giới hạn 64 giá trị của khung CLIENT làm rơi im lặng mọi `1005` có lịch sử):
    ván đang nhận cược trong ảnh chụp được cược ngay phần thời gian còn lại, không chờ `1002` kế. `snapshots` / `resnapshots`
    (ảnh chụp gửi LẠI cho socket bị tụt) theo pha. Khung nào không giải mã được ⇒ vấn đề `frame.undecoded` (đếm ngay lúc gặp).
  - **Trả lời trễ là vấn đề ngay khi nó tới** (`taixiu.bet.late`, quá 5 s), không chỉ khi còn treo lúc hết lượt. **Lượt cược bị
    bỏ vì người cược đang chờ đủ 3 cược** (`skippedPending`) vượt 1 % tổng lượt chọn ⇒ `taixiu.bet.skipped`: server trả lời chậm
    hơn nhịp cược, và "đã gửi" không còn là tải được yêu cầu. Cược chưa có câu trả lời lúc đóng socket: `pendingAtEnd`.
  - **`--taixiu-chat-per-second R`**: socket của người cược gửi dòng chat (`cmd 1011`), mỗi socket tối đa một dòng / 3 s (đúng
    ngân sách server; dòng đầu 3 s sau khi socket đăng nhập); đếm `chat.sent/skipped/refused` và số khung `1011` MỌI socket nhận
    (`chat.received`; phán quyết in ra "mỗi socket mỗi giây"). Chat bị từ chối ⇒ `taixiu.chat.refused`.
  - **Bộ sinh tải không còn dựng cây JSON cho mỗi khung nhận** (`Platform.LoadGen/ServerFrame.cs`): 10.000 socket × `1008` mỗi
    giây, mỗi khung một cây ⇒ lượt V16 đầu (2026-10-09) cấp phát 33 GB và GC của chính bộ sinh tải dừng 11,6 s — nằm thẳng trong
    độ trễ nó đo. Nay đọc thẳng từ byte đúng mấy giá trị cần (`cmd`, `sid`, pha/thời gian của `1005`, `mgs` của `cmd 1`), cả
    hai codec; khung nào lối tắt không nhận thì giải mã đầy đủ như cũ. Lối tắt chỉ nhận khung mà bộ giải mã nghiêm ngặt cũng
    nhận và nói đúng điều cây nói (test đối chiếu 60.000 khung ngẫu nhiên mỗi codec, `ServerFrameTests`).
- **Lượt nào có cược Tài Xỉu cũng kết thúc bằng một lần đối soát** (P5.5c): sau khi bộ sinh tải thoát, `load.sh` chạy
  `docker exec platform-staging-worker-1 dotnet Platform.Worker.dll reconcile` — lệnh chạy-một-lần của `worker`
  (`ReconcileCommand`, cùng vai trò và cấu hình với job định kỳ): in **một dòng** ("Reconciliation clean: …" / "Reconciliation
  NOT clean: N violations …"), từng vi phạm ra stderr, mã thoát **0** sạch · **1** không sạch · **2** không chạy được (không
  bao giờ tính là sạch). Kèm ảnh chụp game lúc đó (`deploy/scripts/load-taixiu.sh after`): số ván đã quyết toán / bị huỷ từ
  đầu lượt, số ván **kẹt** (ván sống quá lịch 15 s: `open` quá `closes_at`, `closed` quá `closed_at + pay_ms`, `voiding` quá
  `closed_at`), **độ dài một ván** (`roundMs` = `bet_ms + pay_ms` của ván mới nhất) và **số cược + tổng tiền trong `game.bet`
  của người chơi do bộ sinh tải tạo** kể từ đầu lượt (`bets.count`, `bets.staked`; nhận ra bằng tên `lg` + 3 ký tự + 7 chữ số
  của `Seeder`). Ghi vào `disruption.json` (`reconciliationClean`, `reconciliation`, `taiXiuAfter`) khi lượt có sự cố; lượt
  **không** sự cố ghi `taixiu.json` (`{"kind":"v16","startedMs":…}` + các trường trên) và được **phán quyết V16** chấm (dưới
  đây). In một dòng `taixiu after the run: …` cuối `summary.txt`. Tệp thêm: `reconcile.log` (dòng kết quả + từng vi phạm),
  `taixiu.log` (lỗi khi đọc DB). Mọi SQL về game của lượt tải nằm ở `load-taixiu.sh`, chỉ đọc, đi đường `docker exec
  <postgres> psql` như các số đo khác; chạy tay được: `bash deploy/scripts/load-taixiu.sh now platform-staging`.
- **Phán quyết V16** (P5.6, soát C-1: trước đó lượt V16 không thể đỏ — nó chỉ in số): lượt có `--taixiu-bets-per-second` và
  **không** sự cố được `load-verdict.py` chấm, **mã thoát của `load.sh` = phán quyết**; `verdict.txt`, và nguyên văn phán quyết
  ở cuối `summary.txt`. Độ trễ chấm trên **pha giữ cuối, và chỉ nó** (quy tắc: pha giữ bắt đầu khi mọi người chơi đã vào xong;
  phán quyết kiểm không có lần đăng nhập / mở socket nào rơi vào pha giữ); pha tăng in riêng, không chấm. Các phép kiểm:
  1. bộ sinh tải không có vấn đề nào của riêng nó (`problems` rỗng);
  2. pha đo cuối là pha giữ của mốc cuối; 3. không lần đăng nhập nào trong pha giữ;
  4. **số ván thấy** (`1002`) trong pha giữ ≥ ⌊thời gian giữ ÷ độ dài ván⌋ − 1 — độ dài ván đọc từ DB (`roundMs`), không viết
     cứng; pha giữ phải dài ít nhất 2 ván;
  5. **cược đã gửi** trong pha giữ nằm trong [R × cửa sổ × (số ván thấy − 1) × 98 %, R × cửa sổ × (số ván thấy + 1)] — ván
     đầu và ván cuối có thể bị pha cắt; 2 % cho nhịp cuối của bộ lập lịch và lượt bị bỏ;
  6. **cược được nhận** trong pha giữ ≥ 98 % × R × cửa sổ × (số ván trọn − 1);
  7. **từ chối "hết giờ"** cả lượt ≤ 3 mỗi ván (`CLOSED_PER_ROUND`): cửa sổ kết thúc 5 s trước giờ đóng, nên một cược bị "hết
     giờ" đã mất mấy giây trên đường — vài cái là nhiễu, tất cả là server nhìn sai ván;
  8. **p99 xác nhận cược của pha giữ ≤ 50 ms** (THIET-KE-P5 §7), trên ít nhất một nửa số câu trả lời mà các ván trọn của pha
     phải có (và không dưới 100) — p99 trên vài mẫu không nói gì;
  9. **`cmd 310` của pha giữ: không lần nào không được trả lời, và p99 ≤ 250 ms** (`REFRESH_P99_MS` — MỘT hằng số, người dẫn
     chốt; từ 2026-10-10), trên ít nhất một nửa số câu trả lời các ván trọn phải có: mỗi người 3 lần mỗi ván (`1002`, `1004`,
     lúc lật). Vì sao 250: client chỉ làm hai việc với câu trả lời — viết số lên nhãn sảnh và giữ làm số vàng để cược (ALL-IN
     gửi đúng số đó) — nên sau một cược được nhận, số vàng của client cũ cho tới khi câu trả lời về; cược kế cần ít nhất hai
     lần bấm (số tiền, rồi ĐẶT CƯỢC), một phần tư giây là dưới mức đó. Phần của DB trong 250 ms: đọc gộp trả lời lần hỏi cuối
     của 10.000 trong vài chục mili-giây (đo dưới); phần của host ĐO ĐƯỢC là `realtime.refresh.duration` (từ lúc khung `310`
     được vòng đọc của socket giải mã xong tới lúc câu trả lời vào hàng gửi — giữa lúc host phát `1002`/`1004` cho 10.000
     zone) — không phải trọn phần của host: hai lượt qua thread pool ở hai mép socket nằm ngoài nó (soát B2-5; THIET-KE-P4
     §4.3); còn lại là hai lượt ấy, đường socket và bộ sinh tải. **Và ĐÚNG, trong chừng mực một lượt tải biết được** (soát
     B-3, 2026-10-10): sảnh của người KHÔNG
     cược giữ nguyên số vàng, nên mỗi `cmd 310` nó nhận phải hiện đúng số vàng lúc đăng nhập đầu — `refresh.kept` của báo cáo
     đếm số lần đúng, và phép kiểm đòi `kept` ≥ một nửa số lần các ván trọn nợ những sảnh ấy (để "không lần nào sai" không
     phải là câu của một lượt chẳng so lần nào, hay của báo cáo từ bộ sinh tải cũ); hiện số khác là vấn đề `refresh.balance.changed`
     của bộ sinh tải, câu trả lời không mang số vàng nào là `refresh.balance.missing`. Giới hạn của phép so: người chơi thử đều
     được cấp cùng một số vàng lúc đăng ký, nên số của một người KHÔNG cược khác lẫn vào thì không thấy; số của người có cược
     (một phần mười số người, mỗi người một số riêng sau cược đầu), số đọc trước lượt, hay bất cứ số nào khác mức cấp thì
     thấy. **Chính dòng của phép kiểm nói giới hạn ấy, đạt hay trượt** (soát B2-2): "… N were compared and right (at least
     F) - compared is a lobby that does not bet, with the gold of its first login: a balance read before its ask is that
     same number and passes, and a bettor's is compared with nothing" — "18/19 phép, ĐẠT" KHÔNG có nghĩa là độ tươi của số
     dư đã được kiểm: một số dư đọc TRƯỚC lần hỏi của sảnh không cược vẫn là đúng con số ấy; độ tươi do test của host giữ
     (`BalanceReaderTests`), không do phán quyết. Sàn F của phép so = **max(100, một nửa số lần các ván trọn nợ các sảnh
     không cược)**: lượt mà MỌI người đều cược không so được lần nào và **trượt** (trước đây sàn là 0 và nó qua). Lượt không
     hỏi (`--taixiu-refresh-money false`) trượt phép này: nó không phải tải của client;
  10. **DB khớp báo cáo**: số dòng và tổng `amount` của `game.bet` của người chơi thử từ đầu lượt = `taken` và `staked` cả lượt;
     chỉ được dư đúng bằng số cược mất theo socket (`lost`) + chưa có câu trả lời lúc đóng (`pendingAtEnd`), mỗi cược dư từ
     1.000 tới 20.000 (`minStake`/`maxStake` trong `settings`);
  11. không ván nào bị huỷ, có ít nhất một ván quyết toán; 12. không ván kẹt; 13. đối soát sạch;
  14–15. **người kể** kể mỗi lần đóng và mỗi ván mới trong **500 ms** kể từ COMMIT (`taixiu.narrator.lag|close`, `|open` trong
     dòng số đo của `gamehost`: p99 xấu nhất của các dòng trong pha giữ; số lần kể ≥ số ván trọn − 1) — nửa giây §4.3/§4.9 của
     THIET-KE-P5 dành cho một lần hỏi DB 250 ms cộng một lần đọc;
  16. **zone nhận ảnh chụp vì khung đóng cược / mở ván tới muộn** (`taixiu.watch.behind|late` trong dòng số đo của
     `gamehost`, cộng các dòng của pha giữ) ≤ **1 %** số socket minigame × số ván pha giữ chạm tới (số ván trọn + 1) —
     `LATE_ZONES_SHARE`, **mức hiện hành** (soát P5.6 vòng 2, NC-2; người dẫn nhận 2026-10-10 và sẽ siết khi hai lượt
     V16 cho cùng kết quả — lượt 3 đo được 0). Người kể tự kể lại từ 0,7 s nên khung nó kể còn ít nhất 0,3 s để tới lượt
     của từng zone: host theo kịp thì số này là 0; cả phòng muộn một lần là 100 % của một ván;
  17. **chính host trả lời mọi lần hỏi số dư trong pha giữ** (soát B-3, 2026-10-10): số đếm của host
     (`realtime.balance.asks|answered`, `|failed`, `|late`, cộng trên các dòng số đo **phủ pha giữ tới HẾT**: mỗi dòng đếm
     5 giây trước dấu giờ của nó, nên dòng đóng dấu SAU lúc pha giữ kết thúc mà quãng nó đếm bắt đầu trước lúc ấy cũng được
     tính — một lần hỏng trong mấy giây cuối nằm ở đúng dòng đó, trước đây không phép nào xét (soát B2-2); mấy giây sau pha
     giữ mà dòng ấy cũng đếm là lúc đóng lượt, khi bộ sinh tải không hỏi gì; dòng đầu của pha giữ vẫn đếm lẫn tối đa 5 giây
     trước nó — một dòng không cắt đôi được) — không lần nào `failed`,
     không lần nào `late` (bỏ vì hết ngân sách DB), và số `answered` ≥ sàn của phép 9. "Mọi lần được trả lời" của bộ sinh
     tải đứng trên lòng kiên nhẫn của nó (5 s) so với 6 s giữa một `1004` và lúc lật, và nhận một lần ĐẨY làm câu trả lời;
     số đếm của host không đứng trên cả hai. Dòng không có số đếm này không phải là "không lần nào hỏng". Lần hỏng trong pha
     tăng không bị xét, như mọi thứ của pha tăng;
  18–19. bus của `gamehost` như mọi phán quyết.
  Dòng `note` (in, không chấm): từng pha — ván, cược gửi/nhận/tiền, từ chối, bỏ lượt, mất; p50/p99/max xác nhận; độ trải
  `1002`/`1003`; ảnh chụp và ảnh chụp gửi lại; `cmd 310` gửi/trả lời/không trả lời + p50/p99/max + số lần hiện đúng số vàng (pha tăng: chỉ in); chat gửi/nhận và **khung
  `1011` mỗi socket mỗi giây**; **GC của bộ sinh tải** (ms dừng, % của pha, gen0/1/2, MB cấp phát) — và dòng **`note CAVEAT`**
  khi GC dừng bộ sinh tải quá 0,5 % của pha (độ trễ nó đo khi đó mang cả phần dừng của chính nó; không làm đỏ); số của chính
  `gamehost` trong pha giữ (`taixiu.bet.confirm` p99/max xấu nhất, số zone bị tụt phải nhận ảnh chụp); JSON `taiXiuAfter`.
  Lượt V16 chuẩn (10.000 người = 20.000 socket, 100 cược/s, 30 phút, cược dồn 15 s cuối, có chat):
  `tools/vps.sh load --steps 10000 --ramp-per-second 200 --step-hold 30m --taixiu-bets-per-second 100
  --taixiu-bunch-last 15s --taixiu-chat-per-second 2`.
- **Bàn bài dưới tải** (P6.8, THIET-KE-P6 §5.18; chỉ trên stack dựng bằng `stage --keep --tables`): `--tienlen-players N`
  cho N người chơi ĐẦU của lượt ngồi bàn Tiến Lên như client — `313` trên socket sảnh, mở đường của slot mà câu trả lời chỉ
  (`/ws/cardgame-s<sid>`), LogIn, JoinRoom, "sẵn sàng" (chủ bàn bấm bắt đầu khi mọi ghế khác đã sẵn sàng) — rồi chơi trọn ván,
  hết ván này tới ván khác, mỗi nước HỢP LỆ theo luật thật (`Games.TienLen`): dẫn bằng lá nhỏ nhất, chặn lá lẻ bằng lá lẻ nhỏ
  nhất thắng được, còn lại bỏ lượt; mỗi người thứ `--tienlen-four-every` (mặc định 5) xin bàn 4 ghế; nghĩ
  `--tienlen-think A-B` (mặc định 300ms-1500ms, **ít nhất 250 ms**: host chỉ nhận 2 nước/giây của một người — nước quá ngân
  sách bị bỏ không lời, và đồng hồ 21 s của lượt đánh thay). Cuối lượt mọi ghế rời bàn; ván đang chơi được chơi nốt trước.
  **Ô đầu tiên của các ghế được giãn**: tối đa `--tienlen-seats-per-second R` (mặc định 20 — nhịp đổi ghế lúc tải đầy của
  §5.18) mỗi giây — ghế thứ N bấm ô đầu tiên N ÷ R giây sau ghế đầu. Pha tăng đăng nhập nhanh hơn mọi dòng người ngồi xuống,
  và một ĐÀN JoinRoom cùng một pool chỉ được host xếp theo nhịp nó mở bàn: mỗi lần vào hỏi tối đa 3 bàn
  (`TableRooms.MostTablesAsked`), mỗi bàn nhận đủ số ghế của nó, phần còn lại của đàn đọc "Hệ thống đang bận" (staging
  2026-10-11: 100 / 200 ghế ở pha tăng 100/s; tại máy: 62 / 80 không giãn, 2 / 200 có giãn). Ghế bị "bận" quay lại danh
  sách và bấm lại như người chơi. Hai cạm bẫy khác đã gặp (bàn đứng im, không lỗi nào): nhiều ghế vào cùng lúc từng mở
  mỗi ghế một bàn riêng (đã sửa ở host, `623c662`; ghế ngồi một mình 4–8 s vẫn rời và bấm ô lại — đếm là `alone`, cho pool
  có số người lẻ); nghĩ dưới 250 ms ⇒ nước bị bỏ (xem trên). ("Sẵn sàng" trước lần ping đầu KHÔNG bị bỏ: socket mới được
  tính là có người từ lúc mở — `4052faf`; ghế vẫn ping ngay và nói lại "sẵn sàng" tới khi thấy dội về, vô hại.)
  **Mọi lượt chờ tiền của lượt trước xong** trước socket đầu tiên (tối đa 150 s, rồi dừng, không chạy gì): không cược nào
  của người chơi thử còn trong ván chưa quyết toán (`load-taixiu.sh settled` — ván cuối của lượt trước, trả hay hoàn vài
  chục giây sau khi lượt ấy xong) và không ván bài nào còn đang chơi, không ví bàn nào khác 0 (`load-tables.sh settled`).
  Vì người chơi thử là CÙNG một nhóm từ lượt này sang lượt khác, và sảnh không cược / không ngồi bàn bị so với số vàng lần
  đăng nhập đầu (`refresh.balance.changed`, `balance.changed`): staging 2026-10-11, hai lượt chạy liền nhau đỏ vì tiền trả
  của ván cuối lượt trước rơi vào giữa lượt sau (64 sảnh; 75 khi có bàn).
  Chỉ đi với `--taixiu-bets-per-second` (V16 + V25; người ngồi bàn mà thuộc nhóm cược thì cược bằng CHÍNH tài khoản đó — M4)
  hoặc `--switch-after` (V9 + V21 + GW-M2); sự cố khác bị từ chối (M3 — `kill -9` dưới tải bài — chưa làm).
  `--baseline STAMP`: lượt `load-reports/STAMP` để SO — cùng mốc, cùng sự cố (cùng tốc độ cược), trên stack KHÔNG có bàn; M4
  và GW-M2 chấm theo tỉ lệ với nó, thiếu nó là ĐỎ. Trên stack có bàn, mọi lượt có phán quyết còn ghi thêm vào bản ghi
  (`taixiu.json` / `disruption.json`) mục `tables`: điều DB giữ sau lượt (`deploy/scripts/load-tables.sh after`, chờ tới khi
  không còn bàn mở và dòng ghế mở, tối đa 30 s — ván của người chơi thử theo trạng thái, lý do huỷ, số lượt máy đánh thay, bàn
  mở, dòng ghế mở, ví bàn khác 0, lần đổi slot của lượt cùng ván / ghế hai bên nó), số kết nối DB của TỪNG màu `gamehost`
  (lấy mẫu mỗi 4 s theo địa chỉ của nó trong `pg_stat_activity`) và một lần đối soát (lượt không cược thì đối soát ở đây).
  Phán quyết thêm:
  - **M5** (mọi lượt trên stack có bàn): đỉnh kết nối DB của mỗi màu ≤ 40 + 2 (mẫu 4 s một lần: đỉnh giữa hai mẫu không thấy);
  - **GW-M2** (đổi màu — CỬA trước khi mở game 1 trên production): màu mới đếm ≥ một lần đọc vị thế (`realtime.standing.reads|read`)
    cho mỗi sảnh trong quãng đổi màu, và CẢ LƯỢT không lần nào `unread` (host đếm chung: LogIn sảnh trả lời không `lr`, lần đọc
    của ô `313`, LogIn đường slot phải hỏi lại); LogIn sảnh của đàn được đo trong pha giữ (`lobbyLogIn`, kèm `lobbyWithRoom`:
    số sảnh về với một phòng) và p99 ≤ **2 ×** p99 của cùng đàn không có bàn (`GW_M2_FACTOR` — số của người dẫn: đọc vị thế
    là thêm một lượt qua cửa DB mỗi LogIn, ~2 lượt so với ~1,15);
  - **M4** (V16 có người ngồi bàn): có người vừa ngồi bàn vừa cược, và p99 xác nhận cược của pha giữ ≤ **1,2 ×** lượt không có
    bàn — ở cỡ nhỏ p99 chỉ vài ms, 20 % là cỡ nhiễu: đọc dòng đó cùng số tuyệt đối;
  - **V25** (có người ngồi bàn): pha giữ chơi ≥ một ván mỗi bàn mỗi 120 s (gấp bốn lần độ dài một ván ở nhịp nghĩ mặc định);
    nước đi → `251` p99 ≤ 50 ms trên ≥ 100 mẫu; không vấn đề bàn nào của bộ sinh tải ở BẤT KỲ pha nào, kể cả lúc rời bàn cuối
    lượt (`table.move.refused`, `table.lost:<mã>`, `table.tile.unanswered`, `table.ping.timeout`); mọi ván đang chơi lúc cuối
    được chơi nốt; V16: không ghế nào hụt TRONG PHA GIỮ (hụt ở pha tăng — đàn JoinRoom "bận" — chỉ in, như mọi số của pha
    tăng),
    không ai bị mời đứng dậy; DB: mọi ván người chơi thử được chia đều `settled` (0 huỷ / đang chơi / cách ly), số ván bằng
    đúng số ván bộ sinh tải thấy kết thúc, máy không đánh thay lượt nào, cuối lượt 0 bàn mở, 0 dòng ghế mở, mọi ví bàn = 0;
    đối soát sạch;
  - **V21** (đổi màu có người ngồi bàn): các ván đang chơi lúc đổi trên slot cũ chơi hết và `settled` (≥ 1), không ván nào bị
    huỷ; từ 5 s sau lần đổi mọi ghế mới và ván mới ở slot mới (≥ 1 mỗi thứ) — 5 s: sảnh đọc slot nhận ghế mỗi giây, host cũ
    biết mình nghỉ qua lần nhìn slot mỗi giây.
  Chưa chấm được (cần đổi production một dòng): thời gian giữ / quyết toán của bàn (`tables.hold.duration`,
  `tables.settle.duration`) và lần chờ cửa DB của bàn — meter `Platform.Tables` không nằm trong dòng số đo của `gamehost`.
  Các lượt (mỗi lượt cần đúng commit đang ở staging; lượt so dựng KHÔNG `--tables`, lượt chính dựng CÓ `--tables`):
  `tools/vps.sh load --steps 2000 --ramp-per-second 100 --step-hold 10m --taixiu-bets-per-second 20` (so, ghi STAMP A) rồi
  `… --taixiu-bets-per-second 20 --tienlen-players 200 --baseline A`; `tools/vps.sh load --steps 2000 --ramp-per-second 100
  --step-hold 10s --final-hold 6m --switch-after 2m` (so, STAMP B) rồi `… --switch-after 2m --tienlen-players 200 --baseline B`.
- **Một sự cố giữa lúc giữ tải, có phán quyết** (P4.3, THIET-KE-P4 §7; `deploy/scripts/load-verdict.py`, mã thoát = phán quyết):
  - `--switch-after D` — **V9**: `gamehost.sh switch` (xanh ↔ lục); bộ sinh tải nối lại. Ví dụ: `--steps 2500 --ramp-per-second 100
    --step-hold 10s --final-hold 150s --switch-after 60s`.
  - `--deploy-api-after D` — **V10**: một commit chỉ thêm tệp vào project `api`, tạo ngay trong checkout staging (không đẩy lên),
    rollout rồi quay về commit này; không socket nào được rơi.
  - `--caddy-reload-after D` — **V11**: `caddy reload --force`; không socket nào được rơi.
  - `--kill-after D` — **V13**: `kill -9` tiến trình `gamehost` đang phục vụ từ không gian PID của máy chủ (container nháp
    `--pid=host`; `docker kill` thì Docker coi là dừng tay, không khởi động lại); kiểm Docker tự dựng lại, socket về đủ, số dư,
    kết nối DB treo.
  - `--db-restart-after D` — **V8** (P4.5): DB dừng (tắt nhanh, như khởi động lại), 5 s sau giết `gamehost` đang phục vụ (như
    V13) — mọi socket phải mở và đăng nhập lại qua một DB đang sập, như sau khi VPS khởi động lại — rồi DB bật lại 30 s sau lúc
    dừng; từ lúc bật, đếm kết nối DB của `gamehost` mỗi giây trong 90 s. Phán quyết: đỉnh kết nối ≤ 24 + 2 giấy phép + bộ nghe
    bus, bộ gửi, kiểm sức khoẻ (29; bể là 40); lần thử mở lại rải đều (không giây nào quá 60% số socket — `reconnectAttempts`
    của `report.json`, theo giây UTC); mọi socket đăng nhập lại, sảnh đúng số vàng; 0 lần đóng 1008. Ví dụ: `--steps 2500
    --ramp-per-second 200 --step-hold 10s --final-hold 240s --db-restart-after 40s`.
  - `--bus-loss-after D` (P4.5): cắt kết nối nghe bus của `gamehost` đang phục vụ ba lần, cách 20 s (`pg_terminate_backend` ở
    danh sách SELECT trên dòng của chính bộ nghe, **không bao giờ** trong WHERE); không socket nào được rơi; sau MỖI lần cắt bộ
    nghe phải trở lại, đang `LISTEN`, trong 15 s — nhìn từ DB (`pg_stat_activity`, phiên bắt đầu sau lúc cắt;
    `listenersBack` theo từng lần); trong dòng số đo, số lần nối lại (`cluster.bus.connections`) ≥ số lần cắt và số lần đọc
    lại sảnh (`realtime.lobby.resync.duration`) ≥ số lần nối lại. Không đếm bằng `realtime.bus.resyncs`: số đó còn gồm lần
    quét bù sau một tải không đọc được hay bị bỏ (soát P4.6 vòng 2); và không chỉ cộng cả cửa sổ: hai lần nối lại sau lần cắt
    đầu từng bù cho lần cắt cuối mà bộ nghe không trở lại (vòng 3).
  - `--stop-after D` — **V7 của THIET-KE-P5** (P5.5c; bắt buộc kèm `--taixiu-bets-per-second`): **dừng hẳn** `gamehost` đang
    phục vụ (`docker stop -t 90`, không dựng màu kia ⇒ không ai nhận quyền lái), chờ container thoát, đọc game **ngay lúc
    đó**, rồi `docker start` lại đúng container ấy và chờ healthy; bộ sinh tải nối lại. Phán quyết: container tự thoát trong
    hạn (mã thoát 0, không phải 137) và healthy lại; ván gặp lúc dừng **đã kết thúc trước khi container thoát** (đang nhận
    cược ⇒ `voided`, đã đóng ⇒ `settled`) nên **không còn ván sống** lúc thoát. Từ 2026-10-10 (soát P5.6 vòng 2): ván đã
    đóng được quyết toán **đúng `settle_at`** (lượt xả chờ, tối đa 9 s — không quyết toán sớm khi socket của host còn mở),
    và ván gặp trong **8 s cuối** giờ cược (trước là 5 s) được đóng cược rồi quyết toán chứ không huỷ; lượt xả của người lái
    vì thế có thể tới ~17 s khi DB trả lời tức thì (DB chậm thì cộng thêm thời gian của chính các câu lệnh: THIET-KE-P5
    §4.8 "Thời gian"), vẫn trong 60 s của nó. Có ván mới mở sau khi dựng lại; socket về
    đủ, sảnh của người không cược đúng số vàng; lỗi được phép: như lúc sập (mở bị từ chối, đăng nhập bị cắt) cộng
    `login.closed:1012` (socket lọt vào host đang xả bị đóng ngay) — không lỗi cược nào.
  - **`--taixiu-phase betting|paying|closing`** (P5.5c; đi với `--kill-after`, `--switch-after`, `--stop-after` và
    `--taixiu-bets-per-second`): sau `D`, sự cố **chờ** tới khi DB staging cho thấy ván đang sống ở đúng pha rồi mới ra tay
    (hỏi DB mỗi ~0,2 s; quá **2 ván** không thấy ⇒ không làm gì, bản ghi `ok: false` kèm lý do):
    - `betting` — đang nhận cược, sớm nhất 5 s sau `opens_at`, muộn nhất 15 s trước `closes_at` ⇒ host bị giết kịp sống lại
      trước giờ đóng: ván **chạy tiếp** rồi quyết toán (E7).
    - `paying` — đã đóng, chưa quyết toán (cửa sổ 9 s; ra tay ngay) ⇒ ván **luôn được quyết toán**.
    - `closing` — những giây cuối của giờ cược; "cuối" tới đâu là tuỳ sự cố:
      - với `--kill-after`: 0,3–0,8 s trước `closes_at` ⇒ host không kịp sống lại lúc phải đóng: ván **bị huỷ-hoàn** (E7).
        Để kịp, container giết (`platform-staging-load-killer`, nhãn `platform.scratch=1`) được dựng **trước** khi chờ và
        lệnh giết chỉ là một `docker exec`. Là pha "ngắm rồi kiểm": phán quyết tự xét host có thật sự lỡ giờ đóng không
        (xem dưới); trượt thì ĐỎ ở phép "the kill made the driver miss the round's close" — chạy lại.
      - với `--switch-after` / `--stop-after` (2026-10-10): **4–2 s trước `closes_at`** — nằm trong 5 s cuối
        (`RoundDriver.HandOverGuard`) mà người lái đang xả **không mời nhận** ván còn mở nữa: nó **tự đóng ván đúng giờ**;
        màu mới nhận quyền lái sau đó chỉ còn việc quyết toán (đổi màu), hoặc — không ai nhận — chính nó quyết toán rồi
        mới thoát (dừng hẳn). `load-taixiu.sh` gọi cửa sổ chờ này là `guard` (`wait <project> guard`); `load.sh` tự đổi
        `closing` thành `guard` cho hai sự cố này. Cũng là "ngắm rồi kiểm": bản ghi có `taiXiu.stopSentMs` — lúc gọi
        `docker stop`, theo đồng hồ máy chủ (container DB dùng chung đồng hồ đó) — và `taiXiu.sentBeforeCloseMs`
        (= `closesAtMs − stopSentMs`). Phán quyết đòi lệnh dừng được gửi **4.000–1.500 ms trước giờ đóng**
        (`GUARD_SENT_AT_MOST_MS`, `GUARD_SENT_AT_LEAST_MS` trong `load-verdict.py`):
        - **≤ 4 s**: dư 1 s bên trong 5 s của người lái — bước xả đọc ván **sau** khi tín hiệu tới nơi, nên lúc nó đọc
          thời gian còn lại chỉ ít hơn lúc gửi, không bao giờ nhiều hơn.
        - **≥ 1,5 s**: SIGTERM phải tới tiến trình, rồi bước xả phải dừng vòng lái và đọc ván **khi ván còn mở**. Gửi muộn
          hơn thì vòng lái có thể đã tự đóng ván trước, bước xả gặp ván đã đóng — đó là bài `paying`. Sau lượt, DB không
          giữ dấu vết nào phân biệt hai đường đó, nên chỉ có thời điểm gửi để xét.
        - Cửa sổ chờ (4–2 s) hẹp hơn cửa sổ xét 0,5 s ở đầu muộn: phần dành cho đường về của lần nhìn DB và lệnh
          `docker stop`. Ba cửa sổ (5 s của người lái, 4–1,5 s của phán quyết, 4–2 s của lần chờ) được
          `tools/test_load_verdict.py` ghim vào nhau.
        Gửi ngoài cửa sổ ⇒ ĐỎ ở "… inside the driver's guard …: it missed its moment" — lượt đó **không phải** một lượt
        của bài này; chạy lại.
    - Đổi màu chờ **giữa hai nửa**: màu mới đã phục vụ rồi mới chờ pha, thấy pha là bảo màu cũ dừng (`gamehost.sh`:
      `GAMEHOST_BEFORE_DRAIN`, chỉ `load.sh` đặt, chỉ có tác dụng với `switch` — triển khai không bao giờ chạy nó).
  - **Kill / đổi màu / dừng hẳn khi lượt có cược** ghi thêm vào `disruption.json` (đọc từ DB, `load-taixiu.sh`): `taiXiu.phase`,
    `taiXiu.wait` (chờ pha: `ok`, `waitedSeconds`, `reason` nếu không thấy), `taiXiu.then`
    — ván đang sống lúc sự cố gặp game (`id`, `sid`, `status`, `opensAtMs`, `closesAtMs`) và `leaseEpoch`; với kill: `lease`
    — theo dõi `game.lease` từ trước lúc giết (`before`/`after`, `firstChangedMs`: lần đầu thấy epoch đổi,
    `lastUnchangedOpenMs` / `lastUnchangedClosedMs`: lần cuối thấy epoch cũ với ván còn mở / đã đóng) và `killedMs`; với dừng
    hẳn: `atExit` — game lúc container vừa thoát; với đổi màu và dừng hẳn: `stopSentMs`, `sentBeforeCloseMs` (lúc bảo host
    cũ dừng, và cách giờ đóng của ván gặp phải bao lâu — âm: sau giờ đóng; `null`: không có ván sống); sau lượt:
    `taiXiuAfter` (ván đó kết thúc ra sao — `status`, `closedAtMs`, `settledAtMs`, `voidedAtMs` —, `settled`, `voided`,
    `openedAfter`, `stuck`, `leaseEpoch`, `leaseAcquiredAtMs` = `game.lease.acquired_at` của epoch đó, `null` nếu quyền
    lái có từ trước V010). Phán quyết thêm:
    - **V5 (kill, tên phán quyết `V13+V5`)** — ván gặp phải kết thúc đúng E7: `closed` ⇒ `settled`; `open` mà người lái về
      **trước** `closes_at` (`firstChangedMs ≤ closesAtMs`, hoặc tiến trình cũ đã kịp đóng) ⇒ `settled`; `open` mà **không ai
      có mặt** lúc phải đóng (sau khi lệnh giết đã xong và đã quá `closes_at` vẫn thấy ván mở, epoch chưa đổi) ⇒ `voided`;
      không lần nhìn nào đủ để kết luận ⇒ ĐỎ (không đoán). `betting` đòi thấy đúng trường hợp thứ hai, `closing` trường hợp
      thứ ba. Lỗi được phép vẫn chỉ là lỗi lúc sập của V13 — **không** lỗi cược nào (`taixiu.bet.refused:busy`,
      `taixiu.bet.unanswered`… đều ĐỎ: cược của socket chết tính `lost`, cược tới host chưa kịp đọc ván bị từ chối "hết giờ").
    - **V6 (đổi màu, `V9+V6`)** — **0 ván bị huỷ** từ đầu lượt (và có ≥ 1 ván đã quyết toán: đếm trên không ván nào thì không
      chứng minh gì), ván gặp lúc bảo màu cũ dừng được **quyết toán**, epoch của quyền lái tăng; các phép V9 giữ nguyên
      (kể cả "không vấn đề nào" — một cược bị từ chối cũng ĐỎ).
    - **V6 / V7 ở pha `closing`** (đổi màu / dừng hẳn trong những giây cuối của giờ cược) — trước hết là phép "ngắm" ở trên
      (gửi lệnh dừng 4.000–1.500 ms trước giờ đóng, ngoài ra là "missed its moment"), rồi từ DB sau lượt:
      - ván gặp phải **được đóng** — không bị đóng băng để hoàn — **đúng hoặc sau `closes_at`** ("the round it met was
        closed at its time, never frozen to be refunded");
      - ván được **quyết toán không sớm hơn 9 s sau lúc đóng** (`SETTLE_AFTER_CLOSE_MS` = `RoundDriver.SettleDelay`, test
        ghim hai số vào nhau): "the round it met was settled no earlier than 9000 ms after it closed";
      - đổi màu: màu mới nhận quyền lái **sau** lúc ván được đóng (`leaseAcquiredAtMs > closedAtMs`) ⇒ màu cũ đóng ván,
        màu mới chỉ quyết toán ("the old colour had closed the round when the new one took the lease"). Phép này xét
        **dấu thời gian** (`acquired_at`) so với lúc đóng ván, **không** xét số học của epoch: từ D4-1 (vòng soát 4) một
        host hỏi lại quyền lái nó **đang giữ** — câu trả lời đầu bị mất — làm epoch tăng thêm mà **giữ nguyên dấu**, nên
        một lần trao quyền lành mạnh có thể cho epoch + 2 (trước 2026-10-10 "tăng hơn 1" bị coi là ĐỎ — sai với luật mới).
        Dấu = "từ lúc nào chủ hiện tại giữ quyền lái **không gián đoạn**"; epoch chỉ cần **đã tăng** (không tăng ⇒ không ai
        nhận ⇒ ĐỎ). Chỗ dấu không phân biệt được, ghi lại cho rõ: một chủ đã giữ quyền **trước** lúc đóng, để quyền hết hạn
        cả một vòng đời (10 s) rồi nhận lại **sau** lúc đóng — một sự cố kép mà các phép khác của lượt cũng phải qua được.
        Vẫn **0 ván bị huỷ**;
      - dừng hẳn: lúc container thoát ván phải **đã quyết toán** (`atExit.watched = 3`) — hoàn tiền ở pha này là ĐỎ
        (không ngắm pha thì đóng-rồi-quyết-toán hay hoàn đều được; `betting` thì phải hoàn).
      - Từ vòng soát 2 (quyết định B, đã vào `main`: "bước xả không bao giờ quyết toán sớm" — `RoundDriver.EndRoundAsync`
        chờ tới hạn rồi mới quyết toán, và câu lệnh quyết toán tự giữ đúng độ trễ đó theo đồng hồ của DB) phép "settled no
        earlier than 9000 ms after it closed" của `--stop-after … --taixiu-phase closing` được chờ là **XANH**. Trước đó
        bước xả quyết toán khoảng 3 s sau lúc đóng — đúng hiện tượng mà đột biến `v7-early` dựng lại. **Không nới phép
        kiểm** nếu nó đỏ: đó là client nhận số dư trước khi mở bát.
    - **V7 ngoài pha `closing` — mọi ván mà người lái đang dừng tự quyết toán** cũng bị đòi **không sớm hơn 9 s sau lúc
      đóng**, cùng dòng "the round it met was settled no earlier than 9000 ms after it closed":
      - gặp ván **đã đóng** (`--stop-after … --taixiu-phase paying`, hoặc không ngắm pha mà gặp ván `closed`);
      - không ngắm pha, gặp ván **còn mở** trong những giây cuối: người lái tự đóng rồi quyết toán (`atExit.watched = 3`).
      Ván còn mở mà được **hoàn** (`betting`, hoặc không ngắm pha) thì không có quyết toán nào để hỏi: dòng này không xuất
      hiện. Bản ghi không cho biết lúc đóng / lúc quyết toán ⇒ ĐỎ ("it was not closed and settled"), không đoán.
    - Mọi loại sự cố khi lượt có cược: **không ván kẹt**, **đối soát sạch**.
    - Kill / đổi màu gặp ván đang sống thì phần giữ sau sự cố phải dài bằng **cả một ván + 10 s** (75 s) thay cho 60 / 30 s:
      đọc sớm hơn thì ván còn đang chạy bị đọc thành "chưa kết thúc". Cộng thời gian chờ pha (tối đa 2 ván = 130 s) vào
      `--final-hold`: với `D = 30s` dùng `--final-hold 300s`.
    - Ví dụ (5.000 socket, 50 cược/s): `tools/vps.sh load --steps 2500 --ramp-per-second 200 --step-hold 10s --final-hold 300s
      --taixiu-bets-per-second 50 --kill-after 30s --taixiu-phase betting` (V5a; `paying` = V5b, `closing` = lỡ giờ đóng);
      thay `--kill-after` bằng `--switch-after` (V6) hay `--stop-after` (V7), pha `betting`, `paying` hoặc `closing`
      (những giây cuối: người lái tự đóng ván).
  - V9, V13, V8, V7: `gamehost` được khởi động lại (màu chuyển sang, tiến trình bị giết rồi dựng lại, tiến trình dựng lại cạnh
    DB, container dừng rồi dựng lại) phải có ít nhất một lần nối bus (`cluster.bus.connections`) trong cửa sổ — bus không nối
    thì không đá ai, không đẩy số dư, mà không phép kiểm nào khác thấy (P4.6 vòng 3).
  - Mọi phán quyết có sự cố, khi có dòng số đo: dòng của mọi container `gamehost` có số của bus (in cả khi bằng 0, từ P4.6
    vòng 3 — trước đó số 0 bị bỏ khỏi dòng, nên "không có số" đọc thành "0 tải hỏng"); bus của các `gamehost` đọc được mọi
    tải đã nhận và không phải bỏ tải nào (`cluster.bus.unreadable`, `cluster.bus.overflowed` = 0). Cả hai đều kéo theo một lần quét bù, mà việc đá và đẩy số dư
    của nó qua mọi phép kiểm khác kịp giờ: "mọi tải đều hỏng" (đổi codec dưới một `gamehost` còn đang phục vụ) không lộ ra ở
    đâu khác.
  - `D` tính từ lúc bộ sinh tải bắt đầu; phán quyết đòi sự cố rơi vào pha giữ cuối và còn thời gian sau đó (V9 30 s, V10 20 s,
    V11 60 s, V13 60 s, V8 30 s, mất bus 30 s, V7 60 s; kill / đổi màu gặp ván Tài Xỉu đang sống: 75 s). Thêm vào thư mục báo
    cáo: `disruption.json`, `disruption.log`, `verdict.txt` (và `lease.json` của kill có cược).
    Bộ test của phán quyết: `tools/test_load_verdict.py` (CI) — mỗi phép kiểm phải đỏ khi điều kiện bị phá. Bộ test của chính
    các script (P5.5c, CI): `tools/test_load_chaos.py` chạy **`load.sh` thật** (cùng `load-taixiu.sh`, `gamehost.sh`, phán
    quyết) trong hộp cát với `docker` giả theo kịch bản (`tools/staging_stand_in.py`, tự nó có test:
    `tools/test_staging_stand_in.py`) — thứ tự "chờ pha rồi mới ra tay", bản ghi, mã thoát. Nhật ký gọi `docker` của bản
    giả do **mọi tiến trình của lượt cùng ghi** (sự cố, vòng lấy mẫu, lần theo dõi quyền lái): test chỉ được so thứ tự
    của những lệnh mà chính script chạy tuần tự, không bao giờ so "đứng cách nhau mấy dòng"; điều cần giữ về thời điểm
    (theo dõi quyền lái **trong lúc** tiến trình khởi động lại) thì viết thành kịch bản nhân-quả trong bản giả (sự kiện
    `look KIND`). `tools/test_load_taixiu.py`, `tools/test_gamehost.py`; `tools/test_load_self_test.py` (P5.6) chạy
    `load-self-test.sh --check`: mỗi đột biến còn **đổi được** tệp nó nhắm (dòng bị sửa mất thì CI đỏ ngay ở commit sửa nó,
    không đợi tới cuối một lần build trên staging). Test chạy trên một **bản sao** (script + các tệp nó đột biến, trong thư
    mục tạm), không bao giờ trong checkout: phép kiểm mà hỏng thành "chạy sed thật" thì chỉ sửa được bản sao.
- **`tools/vps.sh load-self-test [v9] [v10] [v11] [v8-gate] [v8-spread] [bus] [v6-void] [v6-guard] [v7-open] [v7-early]
  [v5-recover] [v16-closed] [v16-no-1002] [v16-slow-bets] [v16-slow-310] [v16-no-310] [v16-lag]`**
  (`deploy/scripts/load-self-test.sh`, ~45 phút cho sáu cái đầu): mỗi đột biến của thiết kế — bỏ bước xả, HEAD làm nhãn, bỏ
  `stream_close_delay`, cửa DB 1.000 giấy phép, bộ sinh tải không rải lần nối lại, bus không đọc lại sau khi nối — thành một
  commit trong checkout staging (không đẩy lên), được rollout; lượt tải tương ứng phải ĐỎ đúng phép kiểm của nó; rồi rollout
  lại commit gốc và kiểm staging chạy đúng nó.
  Giữ khoá staging suốt lượt (`load.sh` chạy bên trong khoá đó). Chạy lại mỗi khi đổi bước xả, script triển khai hay Caddyfile.
  Năm đột biến của người lái Tài Xỉu (P5.5c; `v6-guard` và `v7-early` thêm 2026-10-10, mới được build thử — biên dịch được —,
  hiện tượng của chúng là suy ra từ mã; `RoundDriver.cs`; mỗi cái thêm một lần build `gamehost`, một lượt ~5 phút và một
  lần rollout về; chạy lại khi đổi người lái, bước xả hay `load-taixiu.sh`):
  - `v6-void` — người lái đang xả **không mời nhận** quyền lái mà tự kết thúc ván ⇒ đổi màu giữa giờ cược làm ván bị huỷ ⇒ ĐỎ ở
    "not one round was voided during the run" (và "the round live at the switch was settled").
  - `v6-guard` (chạy với `--switch-after 30s --taixiu-phase closing`) — "vùng cấm" của bước xả chỉ còn tính từ **sau** giờ
    đóng (`round.ClosesAt - now < TimeSpan.Zero` thay cho `< HandOverGuard`) ⇒ còn ~3 s cược người lái vẫn mời nhận ván
    đang **mở**; màu mới (hỏi quyền lái mỗi giây) nhận trước giờ đóng, tự đóng ván đúng giờ rồi quyết toán 9 s sau ⇒ không
    ván nào bị huỷ, không gì trễ, ĐỎ ở **đúng một** phép: "the old colour had closed the round when the new one took the
    lease". Luật mới của kho (`NoCloseOverdue`: quyền lái đang mời **không** trao được khi còn ván mở đã quá giờ đóng)
    chỉ chặn việc trao **sau** giờ đóng — vì thế chỉ một phép đỏ chứ không còn ván bị huỷ. Nếu lượt hỏi của màu mới rơi
    sau giờ đóng thì kho từ chối, màu cũ đóng ván như thường và lượt XANH ⇒ self-test báo FAIL: chạy lại.
  - `v7-open` — bỏ bước "không ai nhận ⇒ kết thúc ván" ⇒ dừng hẳn để lại ván `open` ⇒ ĐỎ ở "the round the stop met was ended
    before the container had exited" (và "no round was live once the container had exited").
  - `v7-early` (chạy với `--stop-after 30s --taixiu-phase closing`) — hằng số `RoundDriver.SettleDelay` thành 3 s (chính
    dòng mà `settle-early` của `taixiu-server-self-test` sửa) ⇒ người lái đang dừng quyết toán ván nó vừa đóng sau 3 s,
    trước khi client mở bát ⇒ ĐỎ ở **đúng một** phép: "the round it met was settled no earlier than 9000 ms after it
    closed". Không có **một** dòng nào của bước xả làm nó quyết toán sớm: `EndRoundAsync` chờ tới hạn theo đồng hồ của host
    **và** trao cùng độ trễ cho câu lệnh, câu lệnh giữ nó theo đồng hồ của DB — bỏ riêng cái nào cũng không đổi gì (hai
    lớp chắn); chỉ hằng số chung mới làm cả hai cùng sớm.
  - `v5-recover` — khôi phục không bao giờ hoàn ván đã đóng băng ⇒ giết ở pha `closing`, ván kẹt ở `voiding`, game đứng ⇒ ĐỎ ở
    "the round the kill met ended as the owner's E7 decides", "no round is stuck past its schedule" và "the ledger and the
    rounds reconciled clean after the run" (`GameKeepsItsSchedule`, 75 s sau giờ đóng — phần giữ 75 s của phán quyết bảo đảm
    đã quá mốc đó). Cần cú giết trúng pha `closing`; trượt thì chạy lại.
  Sáu đột biến của V16 (P5.6; đột biến `gamehost` dưới lượt cược KHÔNG sự cố: 250 người, 10 cược/s, giữ 300 s = 4 ván trọn;
  mỗi cái một lần build, một lượt ~5,5 phút, một lần rollout về). Năm cái đầu của P5.6 đã được áp thử trên máy phát triển —
  biên dịch được, và chạy bộ sinh tải với `gamehost` thật cho đúng hiện tượng ghi dưới đây; `v16-slow-310` (2026-10-10) mới
  được build thử (biên dịch được), hiện tượng của nó là suy ra từ mã; phần "đỏ đúng phép kiểm" là của staging:
  - `v16-closed` — `TaiXiuRoundView.BettingRound` không bao giờ thấy ván đang nhận cược ⇒ mọi cược bị "hết giờ" ⇒ ĐỎ ở "betting
    closed refused no more than" và "the host took the bets of the rounds the hold lasted".
  - `v16-no-1002` — người kể không gửi `1002` (chỉ còn `1008`) ⇒ bộ sinh tải chỉ cược ván mà ảnh chụp lúc đăng nhập cho thấy ⇒
    ĐỎ ở "the hold saw the game's rounds", "the host took the bets of the rounds the hold lasted" và "the hold's bets were
    answered within" (p99 trên quá ít câu trả lời).
  - `v16-slow-bets` — mỗi câu trả lời cược chờ thêm 100 ms ⇒ ĐỎ ở "the hold's bets were answered within".
  - `v16-slow-310` — bộ đọc gộp số dư (`CoalescingReader.cs`, đường của `cmd 310` và của lần đọc số dư lúc đăng nhập) chờ
    400 ms trước MỖI lần đọc ⇒ mọi `cmd 310` vẫn được trả lời (hạn của một lần hỏi là 5 s; hai lần đọc nối nhau ≈ 0,8–0,9 s)
    nhưng muộn hơn 250 ms ở p99 ⇒ ĐỎ đúng MỘT phép: "the hold's balance refreshes (cmd 310) were all answered, within". Cược
    không đi qua bộ đọc này; đăng nhập chậm đi nằm ở pha tăng tải, không bị xét.
  - `v16-no-310` — `cmd 310` không bao giờ được trả lời ⇒ `lobby.refresh.unanswered` ⇒ ĐỎ ở HAI phép (từ khi V16 xét cả
    `cmd 310`, 2026-10-10): "the hold's balance refreshes (cmd 310) were all answered, within" và "the generator ended with no
    problem of its own".
  - `v16-lag` — người kể chỉ kể một lần đóng cược hay mở ván khi nó đã **0,55 s tuổi** theo đồng hồ DB (quá nửa giây cho
    phép; chưa tới 0,7 s, mốc mà người kể thôi kể và gửi ảnh chụp thay — `TaiXiuNarrator.RetoldAfter`) ⇒ ĐỎ ở "the narrator
    told every close within" và "the narrator told every new round within". Chỉ bước **có thay đổi** mới chờ; `1008` và
    chat kể như thường. Lượt chạy còn **phải** cho thấy `taixiu.narrations{retell}` = 0 trong các dòng metrics của nó: có
    một lần kể lại là một ván tới bằng ảnh chụp (không `1002`) và phép kiểm "the bettors bet in every round the hold saw"
    đỏ theo — phép kiểm mà đột biến này không nêu. (Bản trước chờ 0,6 s ở **mọi** bước: bước chuyển đọc được trong lúc một
    bước đang ngủ bị kể trễ hơn 0,95 s ⇒ khoảng một phần ba bị kể lại; soát P5.6 vòng 2, NC-3. Chưa từng chạy trên staging.)
    Trên máy phát triển (2026-10-10, đồng hồ thật, bảy pha đọc khác nhau): đóng cược kể lúc 550–607 ms, mở ván lúc
    549–582 ms, không lần kể lại nào.
  Chưa có đột biến SERVER cho phép kiểm 10 (DB khớp báo cáo): không có chỗ nào sửa một dòng mà "trả lời đã nhận nhưng không ghi"
  — phép kiểm đó chỉ có test của phán quyết và test hộp cát.
  **`bash deploy/scripts/load-self-test.sh --check [tên…]`** không đụng staging, không commit: chỉ nói từng đột biến còn đổi
  được tệp nó nhắm hay không (thoát = số đột biến "không đổi gì").
  **`bash deploy/scripts/load-self-test.sh --list [tên…]`** cũng không đụng gì: mỗi đột biến một dòng, năm cột cách nhau bằng
  tab — tên, tệp nó sửa, **các phép kiểm lượt của nó phải đỏ** (cách nhau bằng `|`), chương trình `sed` và các tham số của
  lượt tải (test giữ: mỗi đột biến của người lái chạy dưới đúng **một** bài — sự cố nào, pha nào —, vì dưới bài khác lượt
  của nó xanh). Bảng "phải đỏ ở
  đâu" được giữ ở MỘT chỗ thứ hai: `SELF_TEST` trong `tools/test_load_verdict.py`, nơi test của phán quyết dựng lại lượt của
  từng đột biến và đòi nó đỏ đúng các phép đó; `tools/test_load_self_test.py` đòi bảng ấy **bằng** `--list` của script, và
  mỗi phép kiểm được nêu phải là phần đầu của đúng một phép kiểm trong một phán quyết. Thêm một phép kiểm vào phán quyết mà
  lượt của một đột biến cũng làm đỏ ⇒ test dựng lại lượt đó đỏ ⇒ sửa bảng ⇒ script phải sửa theo (trước đây chỉ staging
  mới thấy: `v16-no-310` lệch từ lúc V16 xét `cmd 310`).

**Đo một đợt hỏi số dư (2026-10-10):** `BalanceReadBenchmarkTests` (bỏ qua nếu không có `BALANCE_BENCH=1`, như
`LEDGER_BENCH`): N phiên (`BALANCE_BENCH_ASKS`, mặc định 10.000) cùng hỏi số dư qua đúng cửa DB của host (24 giấy phép) trên
bể 40 kết nối của vai trò runtime, `BALANCE_BENCH_HERDS` đợt (mặc định 5) sau một đợt làm nóng; ba đường xen kẽ từng đợt
để cùng chịu một điều kiện máy — "one read an ask" (mỗi lần hỏi một câu lệnh, như trước 2026-10-10), "read together"
(`BalanceReader`) và "no read at all" (mỗi lần hỏi nhường một nhịp rồi tự trả lời: **sàn của chính tiến trình đo**, không
DB, không bộ đọc — sàn lệch xa các lượt khác nghĩa là lượt đó đo trên máy đang bận). Tiến trình đo là một phần của phép đo
(thread pool của nó phải hỏi và chạy tiếp N tác vụ, không xong trong một khoảnh khắc), nên in **bốn đồng hồ**: từ đầu đợt
tới từng câu trả lời (đầu / p50 / p99 / cuối); "asks made by" = lúc lần hỏi CUỐI được hỏi (phần của đồng hồ thứ nhất thuộc
về chính tiến trình đo); từ mỗi lần hỏi tới câu trả lời của nó (p50 / p99 / max); và — riêng đường gộp — thời gian chờ
trong bộ đọc như host tự đo (`realtime.balance.ask.duration`). Kèm số câu lệnh, số người mỗi câu lệnh, thời gian chờ cửa;
một dòng "a read of the reader's, N of them: p50 … p99 … p99.9 … the longest …; over 100 ms …, over 250 ms …; … left behind
at it …" (cả hai chế độ, từ đợt 3) — MỘT lần đọc của bộ đọc lâu bao nhiêu (`realtime.balance.read.duration`) và bao nhiêu
lần bị bỏ lại ở ngân sách đọc: ngân sách 1 s của một lần đọc (`CoalescedRead.Budget`) được đặt theo đúng dòng này, đổi con
số ấy thì phải đo lại và chép dòng này vào THIET-KE-P4 §4.3; cuối cùng là thời gian MỘT câu lệnh cho 1 / 100 / 1.000
người. Chạy (từ `backend`, sau khi build):
`BALANCE_BENCH=1 dotnet tests/Platform.GameHost.Tests/bin/Release/net10.0/Platform.GameHost.Tests.dll -class
Platform.GameHost.Tests.BalanceReadBenchmarkTests -showLiveOutput -noColor`. Số chỉ có nghĩa trên máy đang rảnh — ghi kèm tải
CPU lúc đo.

**Chế độ thứ hai của bài đo — "đợt trên host" (`BALANCE_BENCH_HERD=1`, từ 2026-10-10 đợt 2).** Chế độ thứ nhất ở trên đo một
đợt rơi vào một thread pool đang NGỦ; một host giữa đợt thì không ngủ: pool của nó đang đầy các khung của chính đợt ấy. Chế
độ thứ hai dựng lại điều đó — pool tối đa `BALANCE_BENCH_POOL_THREADS` luồng (14), lúc nào cũng có ≥ `BALANCE_BENCH_BACKLOG`
việc xếp sẵn (2.000), mỗi việc và mỗi người hỏi làm `BALANCE_BENCH_STEP_US` micro-giây (50) với câu trả lời của mình — và đo
`BALANCE_BENCH_ASKS` lần hỏi (10.000) hai kiểu: cùng một khoảnh khắc, và rải trong `BALANCE_BENCH_OVER_MS` (500 ms: quãng
người kể rải một `1002`); `BALANCE_BENCH_HERDS` đợt mỗi kiểu (10). In: lúc câu trả lời cuối **tới tay** (tiếp diễn của người
hỏi CHẠY, không phải lúc câu trả lời được đặt), từ lúc hỏi tới lúc tới tay p50/p99, chờ trong bộ đọc p50/p99, số câu lệnh.
Chạy với số CPU của host: `DOTNET_PROCESSOR_COUNT=8 BALANCE_BENCH_HERD=1 dotnet tests/…/Platform.GameHost.Tests.dll -method
"*A_herd_as_a_host_meets_it_time_to_the_last_answer_delivered" -showLiveOutput -noColor`. **Quyết định nào về bộ đọc (số làn,
cách báo câu trả lời) cũng phải đo ở chế độ này và nói số của chế độ nào** — "báo theo phần" của đợt 1 thắng ở chế độ thứ
nhất và thua ở đây (THIET-KE-P4 §4.3).

**Đo một bão `1005` — vị thế của chính người chơi (`PositionReadBenchmarkTests`, `POSITION_BENCH=1`, từ 2026-10-10 đợt 3).**
Một lần đổi màu: mọi client minigame đăng nhập lại và gửi `1005` trong cùng một khoảnh khắc, mỗi ảnh chụp đọc vị thế của
người chơi mình. Hai đường xen kẽ từng đợt — "one read a snapshot" (mỗi lần hỏi một câu lệnh qua cửa DB: cách người kể
ĐANG đọc) và "read together" (`TaiXiuPositionReader`: cách của việc nối đang nằm ở backlog — THIET-KE-P5 §4.12, dòng "Bão
`1005`"; bài đo cho biết việc nối mua được gì) — trong chế độ "đợt trên host" ở
trên (cùng các núm `BALANCE_BENCH_STEP_US` / `_BACKLOG` / `_POOL_THREADS`), trên PostgreSQL thật với 200.000 vị thế trong
bảng (20.000 trong ván được hỏi; cứ hai người hỏi thì một người có cược). `POSITION_BENCH_ASKS` (10.000) lần hỏi cùng lúc,
`POSITION_BENCH_HERDS` (10) đợt mỗi đường, **hai lần**: "asked on the pool" — mỗi lần hỏi do một luồng của pool hỏi khi tới
lượt, như vòng VIỆC của socket hỏi một `1005`: **đây là số để đọc** — và "asked by one thread" — một luồng ngoài pool hỏi
hết, như bài đo số dư: ở đó đường cũ bị chính luồng ấy kìm lại (nó tự gửi từng câu lệnh; cột "asks made by" cho thấy), hai
đường không gặp cùng một đợt. In mỗi đợt: số câu lệnh, số cặp mỗi câu lệnh, lúc lần hỏi CUỐI được hỏi, lúc câu trả lời
cuối tới tay, từ lúc hỏi tới lúc tới tay p50/p99/max; mọi câu trả lời được so với người hỏi. Chạy:
`DOTNET_PROCESSOR_COUNT=8 POSITION_BENCH=1 dotnet tests/…/Platform.GameHost.Tests.dll -class
Platform.GameHost.Tests.PositionReadBenchmarkTests -showLiveOutput -noColor`. Số của 2026-10-10: THIET-KE-P4 §4.3, "Đo — đợt 3".

**Đọc số đo trên host đang chạy:** trong dòng `Realtime metrics`,
- `sizes["realtime.balance.read.players"]` là số người mỗi lần đọc (`count` = số lần đọc; `p50`/`max` toàn 1 dưới một đợt
  hỏi = lại đang mỗi lần hỏi một lần đọc);
- `counts["realtime.balance.asks|answered"|"|failed"|"|late"]` là kết cục từng lần hỏi (`late`: bỏ vì hết 5 s ngân sách).
  Phán quyết V16 đòi `failed` và `late` = 0 trong pha giữ (phép 17);
- `timings["realtime.balance.read.duration"]` là MỘT lần đọc của bộ đọc lâu bao nhiêu — câu lệnh, từ lúc lần đọc bắt đầu tới
  lúc trình điều khiển quay về, tính cả lúc chờ cửa (`max` gần 1.000 ms = sắp chạm ngân sách đọc); và
  `counts["realtime.balance.reads.left"]` là số lần đọc **bị bỏ lại** ở ngân sách ấy (1 s): trên host khoẻ là 0; khác 0 là
  có câu lệnh treo hơn 1 s — kết nối chết không báo, hay DB chậm tới mức mỗi lô bị hỏi tới ba lần (THIET-KE-P4 §4.3);
  `taixiu.position.read.duration` / `taixiu.position.reads.left` là cùng hai số của bộ đọc vị thế, bên cạnh
  `taixiu.position.asks|…`, `.ask.duration`, `.read.pairs` — tất cả đứng yên chừng nào người kể chưa hỏi bộ đọc ấy (việc
  nối ở backlog: ảnh chụp `1005` vẫn đọc từng zone một qua cửa);
- `timings["realtime.balance.ask.duration"]` là thời gian **bên trong bộ đọc** (từ lúc hỏi tới lúc câu trả lời được đặt) —
  KHÔNG phải phần của host trong độ trễ `310`;
- `timings["realtime.refresh.duration"]` là từ lúc khung `310` được vòng đọc của socket giải mã xong tới lúc câu trả lời vào
  hàng gửi của socket đó — **không phải trọn phần của host** (soát B2-5): lượt của vòng đọc trước khi khung được giải mã và
  lượt của vòng gửi sau khi câu trả lời vào hàng, cả hai qua thread pool, nằm ngoài nó (con số đi từ lúc đọc tới lúc gửi
  là `realtime.pong.duration` của pong). Bộ sinh tải thấy lâu hơn số này bao nhiêu thì bấy nhiêu là hai lượt ấy, đường
  socket (hàng gửi, Caddy, mạng) và chính nó.

Dòng log của bộ đọc (không bao giờ một dòng cho mỗi lần hỏi; `Balances` là bộ đọc số dư, `Tài Xỉu positions` là bộ đọc vị
thế — cùng các dòng):
- `Balances of N key(s) not read: the database is unavailable (…)` (Warning) — một lần ĐỌC hỏng vì DB vắng, các lần hỏi của
  nó hỏng theo; `… for a reason other than the database being unavailable` (Error) — hỏng vì lý do khác;
- `… not read in one statement: what the database holds for one of them is broken (…); they are read again by halves`
  (Error — một người có nửa bộ tài khoản: tìm người đó bằng `LogIn` hỏng của chính họ);
- `Balances: N read(s) of K key(s) did not come back within 1000 ms since the last line like this one: each is left behind
  with its place at the database door, and its asks go in the next read` (Warning, nhiều nhất 10 s một dòng, từ đợt 3) — câu
  lệnh treo quá ngân sách đọc: KHÔNG lần hỏi nào hỏng vì dòng này (chúng đi tiếp trong câu lệnh kế), nhưng mỗi câu lệnh bị
  bỏ lại giữ một giấy phép cửa tới khi trình điều khiển quay về (8 s). Thấy dòng này lặp lại: kết nối chết không báo (xem
  bể kết nối, mạng tới DB) hoặc DB đang trả lời chậm hơn 1 s mỗi câu lệnh;
- `Balances: N read(s) left behind at a read's budget came back failed, for a reason other than the database being
  unavailable, since the last line like this one: nobody waited for them — their asks went in the next read` (Error, nhiều
  nhất 10 s một dòng, kèm lỗi của lần cuối) — một lần đọc vừa CHẬM hơn 1 s vừa HỎNG vì lý do thật (dữ liệu hỏng, thiếu
  bảng): không ai chờ nó nữa nên không lần hỏi nào hỏng, nhưng lỗi vẫn phải được thấy — việc của người trực;
- `Balances: N ask(s) went unanswered since the last line like this one: each waited out the database budget before a read
  answered it` (Warning, nhiều nhất 10 s một dòng) — lần hỏi hết 5 s mà không lần đọc hỏng nào nói thay: chờ trong hàng,
  hoặc hết giờ bên trong một câu lệnh rồi câu lệnh ấy mới quay về. Xem `realtime.balance.read.players`,
  `realtime.balance.read.duration` và cửa DB.

Một DB **ngừng trả lời** hẳn thì thấy hai dòng Warning sau cùng lặp lại mỗi 10 s — "did not come back within 1000 ms" rồi
"went unanswered" — chứ không còn dòng "not read: the database is unavailable" cho mỗi lần đọc: không câu lệnh nào kịp
HỎNG trước khi bị bỏ lại.

**Đo sổ cái có / không NOTIFY (P4-R2, từ P4.5):** trên VPS, từ checkout của commit cần đo (ví dụ khe CI `/home/deploy/ci/main`),
khi không có stack staging: `LEDGER_BENCH_SCENARIOS="Transfer SettlementWithRake" LEDGER_BENCH_WORKERS="1 8 32 64"
LEDGER_BENCH_NOTIFY="on off" bash deploy/scripts/bench-ledger.sh disk` (~20 phút; mỗi phép đo chỉ chạy trong cửa sổ máy yên,
in kèm điều kiện; cột `NOTIFYs` là số NOTIFY một bộ nghe nhận trong cửa sổ đo — "off" phải bằng 0).

**Dòng số đo trên production:** `gamehost` ghi một dòng `Realtime metrics {…}` mỗi 60 s (category
`Platform.GameHost.Realtime.RealtimeMetricsLog`; JSON nằm ở `State.Snapshot`). Đọc:
`ssh varder4-deploy "docker logs --since 10m platform-gamehost-blue-1 2>&1 | grep -F RealtimeMetricsLog | tail -3"` — màu đang
phục vụ (`blue` hay `green`) xem bằng `tools/vps.sh ps`.
Bộ đếm (`counts`) tính trong khoảng của dòng, riêng `realtime.sockets|…` / `realtime.sessions|…` là số **đang có**;
`timings` là ms (p50/p99/max), `sizes` là số khung; `seconds` là thời gian thực dòng đó phủ.

**Đẩy của sảnh (P4.4):** `realtime.pushes|<loại> <kết cục>` — loại `balance` (`310`) hay `ticker` (`104`); kết cục `sent` đã gửi,
`stale` không mới hơn số sảnh đang hiện (sự kiện muộn / trùng — bình thường), `gone` sảnh đã đăng xuất hay đăng nhập lại trước
lượt của nó, `dropped` không xếp được vì hàng việc của socket đầy hoặc socket đang đóng. `realtime.bus.events|player.balance`,
`…|lobby.ticker` đếm sự kiện nhận từ bus; `realtime.lobby.resync.duration` là thời gian đọc lại số dư mọi sảnh sau mỗi lần bus
nối lại (1.000 người một truy vấn, làn nền của cửa DB).

**Số dư ở sảnh không tự cập nhật sau một giao dịch** (người chơi phải quay lại sảnh mới thấy): lần lượt xem (1) `worker` có xử lý
bản tin `ledger.transaction.applied` — bảng `outbox.message`: `processed_at` có, `attempts` / `last_error` (bus từ chối ⇒ bản tin
được thử lại, quy tắc 19); (2) `realtime.bus.events|player.balance` ở dòng số đo của `gamehost` có tăng; (3)
`realtime.pushes|balance …`: chỉ có `stale` là số đã hiện từ trước (`310` hỏi tới trước), `dropped` là socket ngập việc. Trong
mọi trường hợp, `310` client hỏi (mỗi lần quay về sảnh) vẫn đọc thẳng sổ cái: đường đẩy chỉ làm cho **nhanh**, không làm cho đúng.

**Bẫy đã gặp khi dựng (2026-10-06):** heredoc của Git Bash trên máy viết mã làm hỏng `\n` trong script Python dán vào lệnh —
một giá trị YAML đã bị chèn dòng xuống thật. Script Python viết bằng công cụ ghi tệp, không dán qua heredoc; giá trị nhiều dòng
trong YAML dùng khối `|-`.

## 13. Kiểm đầu–cuối P5: Tài Xỉu (Playwright)

**Chứng minh gì.** Client thật chơi Tài Xỉu với server thật, và **tiền đúng — không chỉ cân**: thứ mỗi người phải nhận được
bộ kiểm **tự tính** từ lượt cược, xúc xắc và phế của ván (`e2e/taixiu-rules.mjs`, viết lại luật chủ dự án đã chốt — THIET-KE-P5
§4.1, §11; dẫn từng dòng `RoundRules.cs` / `Dice.cs`), rồi so với **DB** (móc `taixiu-round`) **và** với **thứ client hiện**
(hoàn cân cửa lúc đóng cược; ba viên xúc xắc, cửa thắng và chữ "+N" lúc lộ kết quả). Trước soát P5.6 (C-3) bộ kiểm chỉ đòi
"cược = hoàn + trả + phế": trả nhầm cửa thua hay phế sai tỉ lệ vẫn xanh.

```bash
bash tools/vps.sh stage                          # staging: taixiu-flow ×2 bộ mã + taixiu-scenarios ×2 bộ mã, trong bảy bộ (mục 12)
bash tools/vps.sh stage --taixiu-self-test       # + 26 đột biến phía trang / phía móc, mỗi cái phải đỏ TRƯỚC TIÊN đúng bước (~2 giờ)
bash tools/vps.sh taixiu-server-self-test [tên…] # trên stack `stage --keep`: 4 đột biến tiền của SERVER (~50 phút)
bash tools/vps.sh e2e-taixiu [url] [msgpack|json]   # production, sau triển khai: chế độ "dùng chung"
node e2e/taixiu-self-test.mjs [ca…]              # máy viết code, không VPS: bộ kiểm chạy với MÔ HÌNH client + server (~13 phút)
node --test e2e/taixiu-rules.test.mjs e2e/taixiu-frames.test.mjs   # luật và công cụ khung, thuần
```

**Ba kịch bản** (`e2e/run.sh`, biến `SCENARIO` của `taixiu-flow.mjs`):

| Kịch bản | Lệnh `run.sh` | Làm gì |
|---|---|---|
| `rounds` | `taixiu-flow [url] [codec] [alone\|shared]` | hai người, hai thiết bị, hai ván lệch tiền (60k–50k, 20k–30k), rồi 1007, 1009, chat, xếp hạng |
| `flows` | `taixiu-scenarios [url] [codec]` | luồng kịch bản một không đi (dưới đây); 7 ván + 1 ván chờ, ~13 phút; chỉ staging |
| `upgrade` | `taixiu-upgrade [url] [codec]` | chỉ từ `stage --upgrade-from` (mục 12) |

**Một ván được kiểm thế nào** (`playRound`, mọi kịch bản):

| Lúc | Bước | Đỏ khi |
|---|---|---|
| đang cược | luật đã duyệt | `rake_bp` của ván ≠ 200 (E2) |
| | ký quỹ giữ tiền cược | **không có** tài khoản ký quỹ của ván (đếm = 1 — thiếu tài khoản từng đọc thành "đã về 0"), hoặc số dư ≠ Σ cược, hoặc tổng hai cửa ≠ Σ cược theo cửa (một câu SQL, một ảnh chụp) |
| đóng cược | 1004 rồi 1003 trên dây mọi thiết bị | sai thứ tự / thiếu |
| sau lộ | DB lưu đúng thứ luật cho | `matched`, hoàn của TỪNG lượt cược, `payout`/`rake`/`refund` của TỪNG người ≠ kết quả bộ kiểm tự tính (kể cả người chơi thật ở production — không cần tên họ) |
| | "watched" — trang được NGHE | móc của bộ kiểm chưa gắn (nhãn số dư sảnh, lớp cửa sổ), nhãn số dư chưa từng được ghi từ lúc gắn, lệnh lộ kết quả không chạy **đúng một lần** trong ván, hay "nặn" đang bật |
| | hoàn cân cửa lúc đóng cược | client không được báo đúng số hoàn, hay chữ "+hoàn" không đọc được sau lệnh đó. Người không được hoàn: client được báo ≠ 0, lệnh đó **đổi** nút/chữ, hay có chữ đọc được |
| | **V12** | có một lần **đổi số** trên nhãn số dư sảnh được đánh số **trước** lệnh lộ kết quả của chính trang đó, tính từ lúc cược của nó đã vào |
| | lúc lộ | xúc xắc hiện ≠ xúc xắc của ván, cửa sáng ≠ cửa thắng, client được báo thắng ≠ `payout` hay chữ "+payout" không đọc được (người thua: được báo ≠ 0, hay lệnh lộ có đổi nút/chữ) |
| | sau đóng cược | tổng hai cửa ≠ `matched`, "cược của tôi" ≠ cược − hoàn |
| quyết toán | tới từng đồng | cược ≠ hoàn + trả + phế; ký quỹ không còn tài khoản hoặc ≠ 0; phế ghi cho nhà cái ≠ Σ phế ≠ phế theo luật |
| | số dư sảnh | ≠ trước đóng cược + hoàn + trả |

**Nghe, không lấy mẫu** (2026-10-10, lượt đầu trên client thật). Bản đầu canh trang bằng một bộ đếm 50 ms và đòi ≥ 40 mẫu
giữa đóng cược và lộ kết quả; trên Chromium của staging (SwiftShader) bộ đếm chỉ chạy **18–24 lượt trong 6 giây** — bằng
chứng không dùng được. Giờ bộ kiểm **bọc từ bên ngoài** (không sửa tệp nào của client; lớp được lấy qua
`cc.js.getClassByName`) đúng chỗ client tự làm việc đó, và mỗi lần chạy qua được **đánh số ngay trong trang**:
- **lộ kết quả / hoàn lúc đóng cược** — `TaiXiuGameView.showResultText` (TXGV:559-570): gọi từ `updateResultMoney` là lệnh
  của `1004` (số hoàn), gọi từ nơi khác là lệnh lộ (số thắng; xúc xắc và cửa sáng vừa được đặt ngay trước nó, TXGV:575-606).
  Ghi cả trạng thái chữ kết quả **trước và sau** lệnh: nút bật/tắt, độ mờ, chữ.
- **số dư sảnh** — setter `string` của nhãn `LobbyViewController.lb_tien`: mọi số dư người chơi thấy đều ghi vào đó (trả lời
  `310` — được đẩy hay được hỏi — qua `handleRefreshMoney`, LVC:321; đăng nhập qua `loadUserInfo`, LVC:2272).
- V12 = "không lần đổi số dư nào mang số thứ tự nhỏ hơn lệnh lộ của chính trang đó" — một phép so hai số nguyên, không phụ
  thuộc tốc độ khung hình. Bước đầu mỗi thiết bị nói móc đã gắn chưa (`… the harness hears its balance and its reveal …`);
  sai tên hàm/nhãn ở một bản client khác thì bước đó nói đúng cái gì thiếu.
- **"Không có gì hiện" ≠ "nút tắt"**: trong prefab, nút chữ kết quả **đang bật**, độ mờ 0, chữ rỗng; được báo 0 thì client
  không đụng tới nó (TXGV:561). Bước "nothing refunded, nothing shown" giờ đòi đúng thế: được báo 0, lệnh **không đổi** nút/độ
  mờ/chữ, và không có chữ nào đọc được (bật + độ mờ > 1 + chữ khác rỗng). Mô hình client đã sửa theo prefab thật.
- **Bước đỏ kèm trạng thái mọi trang**: ngay khi một bước đỏ, bộ kiểm đọc cả hai trang (cửa sổ, sảnh, toast, màn che, các
  popup, thứ móc đã nghe, khung đang bị giữ) — dòng `STATE at "<bước>" — {…}` trong log và `steps[].pages` trong
  `summary.json` — để chẩn đoán không cần chạy lại.
- **Kết quả thật đã bắt được**: ván 1 của lượt đầu, số dư người chơi B đổi **0,7 s TRƯỚC** khi trang của B lộ kết quả (đẩy
  ở +6,2 s, trang thiếu CPU lộ ở +6,9 s; server quyết toán ở +6,5 s). Server đã sửa (main `6780275`): quyết toán ở đóng
  cược + 9 s (`RoundDriver.SettleDelay` = 6 s lắc + `RevealMargin` 3 s, giữ trên đồng hồ DB). Mỗi ván bộ kiểm ghi lại biên
  thật (`summary.json: margins`, dòng `NOTE … reveal and balance`): trang lộ sau đóng cược bao lâu, số dư đổi sau lộ bao lâu.

**Kịch bản `flows`** (soát P5.6, C-9; tối đa hai trang Cocos cùng sống):
- **Ván 1** — A cược Tài hai lần (nhãn cộng dồn), cược cửa kia ⇒ từ chối **E8-c** hiện toast; không ai đối cửa ⇒ hoàn trọn.
  B (cửa sổ chưa từng mở) **mở giữa lúc lắc**: hiện ngay kết quả, không lắc, trong khi A còn lắc (bảng phủ A5 — client làm
  thế; cược đã đóng băng cùng xúc xắc nên không khai thác được).
- **Ván 2** — đường truyền của B **chậm** đúng lúc đóng cược (1004/1003 tới dây nhưng bị giữ trước bộ xử lý của client): cửa sổ
  còn nhận cược ở "00"; B cược ⇒ từ chối **E8-a**. V12 không kiểm trên B ở ván này (lộ muộn do chính kịch bản).
- **Ván 3** — tab của B **ẩn 5 s** giữa giờ cược rồi hiện (`cc.game._onHide/_onShow` của engine, như bộ kiểm đăng nhập — giết
  socket thì KHÔNG tương đương: client nối lại ngay, không có "quay lại tab", sảnh không đăng nhập lại): sảnh đăng nhập lại,
  minigame hỏi lại `1005`, cửa sổ phải khớp trang đang sống (phiên, pha, tổng, số người, cược của mình, đồng hồ lệch ≤ 2 s).
- **Ván 4** — "Thống kê": phiên trước và bốn lần bấm `<` `<` `>` `>`, mỗi phiên so với DB (xúc xắc, tổng, cửa sáng, tên – tiền
  – hoàn từng lượt). Rồi **V14** bằng hai bước không phụ thuộc trang nhanh hay chậm: (1) **một** lần bấm `>` sang phiên ĐANG
  chơi — yêu cầu server không phục vụ: phải có trả lời "chưa kết thúc" trên dây, và **chỉ riêng trả lời đó** gỡ màn che, bật lại
  nút, hiện "Phiên chưa kết thúc"; (2) **12 lần bấm `<` trong MỘT lượt chạy của trang** (ngân sách: 5 lần liền, 1 lần/giây):
  cả 12 yêu cầu có trả lời trên dây, ít nhất một "chưa kết thúc" (đếm trên dây, cả hai bộ mã), màn che gỡ, nút bật lại. Bản
  đầu bấm từng lần rồi chờ: trên Chromium của staging mỗi lần bấm + đọc mất cả giây ⇒ không bao giờ vượt ngân sách. Sau lộ
  kết quả, tab B ẩn **4,5 s** giữa hai ván (ẩn lúc lộ ≈ +6,5 s, về ≈ +11 s: sau quyết toán +9 s, trước phiên mới +15 s); hai
  trang được đọc **trong cùng một pha** (đọc lại nếu phiên mới mở giữa hai lần đọc).
- **Ván 5** — một ván thường, một bên được hoàn một phần.
- **Trang mới nhận "đang chờ"** (A6) — chờ một phiên **không ai cược** mở ra (tổng hai cửa = 0 suốt phiên, so lúc nào cũng
  được), rồi trang B tải lại, mọi `1005` bị đổi `gS` thành 1 và khung kể bị giữ: thứ một trang mới
  hiện khi ván đứng (đóng cược treo, ván bị huỷ, chưa có người lái). Kiểm phần mã client nói chắc (không nhận cược, tổng đúng,
  nhãn phiên KHÔNG phải số phiên); phần còn lại ghi vào `facts.freshPageToldWaiting` và **chụp ảnh**
  `a6-fresh-page-told-waiting.png` để chủ dự án xem.
- **Ván 6** — `1002` kế tiếp đưa trang đó về đúng; cả hai cược. **Ván 7** — ván thứ bảy của A.
- **Lịch sử cược** — 7 phiên, từng phiên so DB; nút trang sau sang **trang 2**. Rồi sổ cái = sảnh = luật.
- Bước cuối "không toast lỗi" đếm **đúng** số lần từ chối kịch bản đã xin (A 1, B 1), từng thiết bị.

**Chế độ `shared` — production** (soát P5.6, C-10; `tools/vps.sh e2e-taixiu` luôn dùng): người chơi thật chung ván ⇒ chỉ kiểm
vị thế của chính lượt chạy và **mức tăng** nó gây ra ở tổng cửa (≥ tiền cược), không kiểm tổng tuyệt đối hay số người; mọi phép
kiểm theo luật và DB vẫn chạy trên **cả ván** (lượt cược của người khác được đọc theo `player_id`, không đọc tên). Quyết định
của chủ dự án (2026-10-09): tài khoản của lượt chạy được **đánh dấu là tài khoản thử** ngay sau khi đăng ký (móc
`mark-test-account`), **không gửi dòng chat nào**, và bước xếp hạng đòi chúng **vắng mặt** trên bảng (đọc sau 65 s — bảng được
giữ 60 s mỗi tiến trình `api`). Máy chủ chưa biết đánh dấu ⇒ móc trả `{"ok":false,"error":"not supported"}` ⇒ bước
"marked as a test account by the host (mark-test-account)" ĐỎ và lượt dừng trước mọi lượt cược — không bỏ qua im lặng. Bước
đó đòi máy chủ **nói rõ đã đánh dấu** (`"ok":true` **và** `"marked":true`), không chỉ "không lỗi". **Giới hạn phải biết:** trên
production bảng xếp hạng là của người thắng thật — khi mười người thật thắng nhiều hơn tài khoản của lượt chạy thì một tài
khoản CHƯA đánh dấu cũng vắng mặt; bước "vắng mặt" chỉ bắt được trường hợp tài khoản lọt vào mười dòng đầu. Bằng chứng tài
khoản là tài khoản thử là câu trả lời của máy chủ lúc đánh dấu, cộng bài test phía server "tài khoản đã đánh dấu không bao
giờ lên bảng". Staging (`alone`) giữ chat và đòi người thắng **có mặt** với đúng lãi ròng (hoặc bị vượt trên bảng đủ 10
dòng), người thua vắng mặt.

**Móc phía host của Tài Xỉu** (`e2e/run.sh`, cùng cơ chế tệp như mục 11):
- `taixiu-round {sid}` — một câu SQL: trạng thái, xúc xắc, `matched`, `rake_bp`, ngày nghiệp vụ; mọi lượt cược theo thứ tự đặt
  và mọi vị thế (tên chỉ của người chơi `e2e` + 9 chữ số); tổng từng cửa; ký quỹ = **số tài khoản** + số dư (`null` khi không
  có — không bao giờ `0`); phế đã ghi. Truy vấn lỗi ⇒ `{"ok":false,"error":"the query failed"}`.
- `taixiu-balances {usernames}` — số dư tài khoản chính của người chơi của lượt.
- `mark-test-account {username}` — `docker exec <worker> dotnet Platform.Worker.dll e2e-mark-test-account <username>`, **chỉ
  khi** image của worker khai lệnh đó trong nhãn `platform.worker.commands`: worker của **trước C-10** coi mọi tham số lạ là
  "chạy cả worker" — gọi lệnh chưa có sẽ dựng một worker thứ hai ngay trong container production. Dòng cuối lệnh in ra phải là
  `{"ok":true,"marked":true,…}`; khác thế ⇒ `{"ok":false,"error":"the mark failed"}`.

**Phía server của C-10 (2026-10-10) — tài khoản thử:**
- **Dấu** = cột `identity.player.is_test_account` (migration **V011**, `20261010120000_PlayerTestAccount`; chỉ tiến, `Down`
  ném lỗi). DB tự giữ: chỉ tên đúng kiểu của bộ thử (`e2e` + 9 chữ số) mới mang được dấu (`ck_player_test_account_is_harness`
  — ai ghi cũng vậy, kể cả owner); vai trò chạy (`platform_app`) chỉ được `UPDATE (is_test_account)` trên người chơi đã có,
  không chèn được người chơi đã đánh dấu, không mở thêm cột nào khác. Chỉ **bảng xếp hạng** đọc dấu này — sổ cái và đối soát
  **không biết** nó: tiền của tài khoản thử vẫn là tiền.
- **Lệnh** `dotnet Platform.Worker.dll e2e-mark-test-account <username>` (trong container worker, vai trò của worker). Một dòng
  JSON trên stdout, mã thoát:
  | Trường hợp | stdout | Thoát |
  |---|---|---|
  | đánh dấu được | `{"ok":true,"marked":true,"already":false,"playerId":N}` | 0 |
  | đã đánh dấu từ trước (gọi lại bao nhiêu lần cũng thế) | `{"ok":true,"marked":true,"already":true,"playerId":N}` | 0 |
  | không có người chơi đó | `{"ok":false,"marked":false,"error":"no such player"}` | 1 |
  | người chơi **đã từng cược** mà chưa đánh dấu | `{"ok":false,"marked":false,"error":"the player has already bet: …","playerId":N}` | 1 |
  | tên không phải của bộ thử | `{"ok":false,"marked":false,"error":"… is not a player of the end-to-end harness …"}` | 2 |
  | thiếu / thừa tham số | (stderr) `usage: e2e-mark-test-account <username>` | 2 |
  **Vì sao từ chối người đã cược:** tên `e2e…` không được giữ riêng (luật đăng ký cho phép), nên một người thật có thể mang
  tên như thế; và bảng xếp hạng **cộng mỗi ván đúng một lần** rồi không đọc lại (`MiniGameRanking`): đánh dấu **sau** khi ván
  của người đó đã được cộng thì tiến trình `api` nào đã cộng vẫn hiện họ tới hết ngày nghiệp vụ (hoặc tới khi nó khởi động
  lại), tiến trình khác thì không — bảng lệch nhau. Người chưa có vị thế ở ván nào thì không nằm trong tổng của tiến trình
  nào: đánh dấu lúc đó là chính xác. Bộ thử đánh dấu **trước lượt cược đầu** nên không bao giờ gặp lời từ chối này.
- **Bảng xếp hạng** (`TaiXiuRankingStore`): vị thế của tài khoản thử bị bỏ ngay ở chỗ cộng (`WHERE NOT EXISTS (… is_test_account)`),
  nên ván **chỉ** tài khoản thử chơi vẫn được tính là "đã đọc" (`rounds`, `last_sid`) — nếu không, 100 ván như thế liền nhau
  sẽ bị đọc lại mãi và không ván nào sau chúng được đọc. `MiniGameRanking.cs` không đổi.
- **Chat:** ở chế độ `shared` bộ thử **không gửi dòng chat nào** (bước của chính nó), nên server không phải làm gì thêm; server
  hiện **không** chặn chat của tài khoản thử. Muốn chắc cả phía server (một phiên bản bộ thử sau này lỡ gửi) thì chỗ sửa là
  lệnh chat của Tài Xỉu (`TaiXiuCommands.cs` — tệp của nhánh người kể): từ chối hoặc không phát dòng của người chơi có dấu.
- **Worker từ chối tham số đầu không biết** (`HostArguments`): từ bản này `dotnet Platform.Worker.dll <từ lạ>` in
  `unknown command '…': this host has e2e-mark-test-account, e2e-transfer, game-status, game-switch, reconcile. Nothing was started.` ra stderr và thoát
  **2** trong vài chục ms — không dựng host. Tham số bắt đầu bằng `--` (cấu hình của host) vẫn như cũ. **`--healthcheck`**
  chỉ là lệnh thăm dò khi nó là tham số **đầu tiên** (mọi healthcheck trong `deploy/compose.yml` gọi nó **một mình**; soát
  vòng 4, M4-10): nằm trong tham số của một **lệnh** thì nó là của lệnh đó — trước đây `game-switch 100 close --by hung
  --note --healthcheck` chạy thành lệnh thăm dò, thoát 0 mà không ghi gì; nằm lẫn giữa các tham số `--…` của host thì bị
  **từ chối** (mã 2, "Nothing was started"), không dựng host.
- **Nhãn image** `platform.worker.commands="e2e-transfer reconcile e2e-mark-test-account game-switch game-status tables-switch tables-list tables-void tables-collect-rake"` (`backend/Dockerfile`, tầng
  `worker`): `e2e/run.sh` chỉ gọi lệnh mà nhãn có. `tools/test_worker_commands.py` giữ bốn chỗ khớp nhau: bảng lệnh trong
  `Program.cs`, tên trong từng lớp lệnh, nhãn, và những gì các script thật sự gọi.
- **Triển khai:** bản này có migration (V011: `ALTER TABLE identity.player` — thêm một cột có mặc định hằng, không ghi lại
  bảng; một lần đọc cả bảng để kiểm ràng buộc, vài ms) và đổi `Dockerfile` ⇒ mọi image đổi nhãn nội dung, `gamehost` đổi màu.
  **Chưa chạy `tools/vps.sh e2e-taixiu` trên production trước khi bản này lên**: worker cũ chưa có lệnh ⇒ bước đánh dấu ĐỎ
  (đúng thiết kế: `not supported`).
- `upgrade-rollout {}` — chỉ trong `stage --upgrade-from`: báo cho `stage.sh` "người chơi đã vào sảnh", chờ nó rollout xong.

**Tự kiểm — ba tầng:**
1. **Máy viết code, không VPS** — `node e2e/taixiu-self-test.mjs`: `taixiu-flow.mjs` nguyên xi chạy với một **mô hình** của
   client (`e2e/stub/taixiu-client.mjs`, chép hành vi từ mã client, dẫn dòng) và một server trong cùng tiến trình
   (`e2e/stub/taixiu-world.mjs`). 41 ca: mọi kịch bản phải PASS; 26 đột biến của `run.sh` và 4 đột biến server phải đỏ
   **trước tiên** đúng bước ghi trong chính hai script đó (danh sách được ĐỌC từ script). Chứng minh **bộ kiểm** — thứ tự
   bước, hàm chạy trong trang tự đủ, đột biến trúng đích — **không** chứng minh client hay server: mô hình sai chỗ nào thì
   tầng này sai theo chỗ đó. Chạy lại mỗi khi sửa `e2e/taixiu-*.mjs`.
2. **Staging, trang và móc** — `stage --taixiu-self-test` (`e2e/run.sh taixiu-self-test [url] [baseline] [đột biến…]`): một
   lượt gốc phải PASS, rồi mỗi đột biến một lượt, **dừng ở bước đỏ đầu tiên**. Phía trang: khung bị bỏ / đổi / trễ trước bộ xử
   lý của client (`drop-*`, `bump-1004-gx`, `bump-1004-gbb`, `wrong-1003-dice`, `late-1003`, `bump-1007-rf`, `bump-1009-po`,
   `wrong-rank-total`, `double-bet`), và hai đột biến của chính móc nghe — `reveal-hook-silent`, `gold-hook-silent`: móc không ghi
   gì ⇒ bước "watched" phải đỏ (`late-1003`: trang nghe xúc xắc trễ 5 s ⇒ lộ sau quyết toán ⇒ V12 đỏ, mọi lần). Phía móc host — đổi điều móc NÓI về DB, không đổi DB (`hook-rake-bp`,
   `hook-escrow-missing`, `hook-escrow-missing-settled`, `hook-payout-off`). Chế độ `shared`: `hook-mark-noop` (móc trả
   `"marked":false` ⇒ đỏ ngay bước đánh dấu) và `rank-lists-own` (bảng trang nghe được có tên người chơi A ⇒ đỏ ở bước "vắng
   mặt"; móc đóng thế việc đánh dấu để lượt chạy tới được bảng trên staging chưa có lệnh). Hai đột biến xếp hạng **không phụ
   thuộc bảng đã đầy hay chưa**: `wrong-rank-total` đổi MỌI lãi ròng thành 1 (người thắng có tên thì sai số; người bị vượt thì
   không còn ai vượt) — bản "+1" trước đó lọt khi mười người thắng của các lượt trước đã lấp kín bảng staging.
   Kịch bản hai: `drop-1000-second`, `drop-cmd1`, `snapshot-result-as-waiting`, `drop-1005-rejoin` (hai cái này chỉ trên trang
   B), `drop-1007-refused`, `history-next-dead`. Mỗi lượt đăng ký 2 người: bộ tự giãn nhịp để không giờ nào quá 30 lượt
   (`E2E_SIGNUPS_BEFORE` = số lượt các bộ kiểm trước đó đã dùng; `stage.sh` tự điền).
3. **Staging, server sai thật** — `tools/vps.sh taixiu-server-self-test` trên stack `stage --keep` của đúng commit
   (`deploy/scripts/taixiu-server-self-test.sh`, cùng cách `load-self-test`: commit đột biến trong checkout staging, không đẩy
   lên; rollout; một lượt `taixiu-flow`; rollout lại commit gốc; cuối cùng `verify-revision`):

   | Đột biến | Một dòng của server | Bước phải đỏ trước tiên |
   |---|---|---|
   | `pay-the-loser` | `RoundRules.cs`: `side == winner` → `side != winner` | "the database stored what the rules give" |
   | `rake-doubled` | `RoundRules.cs`: `RakeOf(playerMatched, rakeBasisPoints * 2)` | như trên |
   | `rake-rate` | `TaiXiuOptions.cs`: `DefaultRakeBasisPoints = 400` | "played under the approved rules" |
   | `settle-early` | `RoundDriver.cs`: hằng số `SettleDelay` = 3 s thay cho 6 s lắc + `RevealMargin` (quyết toán giữa lúc lắc). Sửa chính HẰNG SỐ: driver vừa lên lịch bằng nó vừa trao nó cho câu lệnh quyết toán, và DB giữ điều kiện `closed_at + độ trễ ≤ now` trên đồng hồ của nó — chỉ sửa chỗ lên lịch thì DB trả "chưa tới giờ" và không gì quyết toán sớm cả | "no balance moved before its own reveal" (V12) |

   Cả bốn đã biên dịch được (2026-10-09, bản sao nháp); `tools/test_taixiu_server_mutations.py` áp từng lệnh `sed` lên tệp của
   checkout ở CI — dòng bị đổi chữ thì đỏ ở CI chứ không phải sau một lượt rollout. `settle-early` giờ đỏ **mọi lần**: số dư
   đổi 3 s trước lúc lộ sớm nhất có thể (6 s sau khi trang nghe xúc xắc), và thứ tự hai việc được đọc từ móc chứ không từ mẫu.

**Hiện vật** — `/home/deploy/e2e-artifacts/<UTC>/<tên lượt>/`: `summary.json` (verdict, `scenario`, `alone`, từng bước kèm chi
tiết, `facts`), `frames.jsonl` (chữ ký trong khung JSON đã che; khung MessagePack không lưu nội dung), `hooks/`, và ảnh A6 ở
kịch bản `flows`. Không có mật khẩu, token hay chữ ký nào trong hiện vật.

**Giới hạn đã biết:** bật "nặn", ALL-IN, nút HỦY, soi cầu, popup luật, biểu tượng sảnh, mất socket khi cược đang bay (B10),
thông báo huỷ ván (C-6) chưa có bước nào; bước xếp hạng tính lãi ròng theo **ngày nghiệp vụ của từng ván** (một ván trước
00:00 giờ Việt Nam, một ván sau: vẫn đúng) — nhưng lượt chạy mà **cả hai ván** quyết toán trước 00:00 còn bảng được đọc sau
00:00 thì không ai của lượt "thắng hôm nay" ⇒ bước xếp hạng (`alone`) ĐỎ: chạy lại, đừng đọc thành lỗi server; trên production
bước "vắng mặt" yếu như đã nói ở trên; `taixiu-scenarios` phụ thuộc vào việc không ai khác cược trên stack (chỉ staging).

## 14. Phép thử client P6.0a: client thật với server giả (máy viết code)

**Chứng minh gì.** Không chứng minh gì về server — chưa có server bàn bài nào. Chín phép thử (S1–S5, S7–S10 của
`docs/THIET-KE-P6.md` §9) hỏi **client thật** nó làm gì ở những tình huống thiết kế bàn bài dựa vào: bản build
`Client/build/web-mobile` chạy trong Chromium của Playwright, nói chuyện với một server giả viết theo hợp đồng
(`e2e/stub/client-front.mjs` — một origin phát bản build với CSP và luật cache của Caddy, `/id`, WebSocket hai bộ mã;
`e2e/stub/tienlen-world.mjs` — sảnh, phòng, bàn Tiến Lên, do phép thử ra lệnh từng khung). Kết quả, số đo và các câu của bản
thiết kế phải đổi: `docs/soat/p6/phep-thu-client.md`. Từ nay chúng là **phép kiểm hồi quy của hành vi client**: một bản client
mới không được lặng lẽ đổi các hành vi đã ghi nhận.

```bash
(cd e2e && npm ci)                                 # một lần: Playwright 1.63.0 (trình duyệt: npx playwright install chromium)
node e2e/probes/run.mjs                            # chín phép thử × hai bộ mã, lần lượt — khoảng 30 phút
node e2e/probes/run.mjs S7 S8 --codec msgpack      # vài phép thử, một bộ mã
node e2e/probes/run.mjs S1 --verbose               # in từng bước
node e2e/probes/run.mjs --mutation toast-1s        # tự kiểm: client bị đổi một hành vi từ bên ngoài ⇒ phải ra CHANGED, mã thoát 1
```

- Chạy trên **máy viết code**, không cần VPS, không cần backend, không chạm production. Cần bản build client
  (`CLIENT_BUILD`, mặc định `C:/SourceCode/Client/build/web-mobile`) — chỉ đọc.
- Mỗi (phép thử, bộ mã) một dòng: `AS RECORDED` · `CHANGED` (kèm hành vi đầu tiên không còn đúng) · `COULD NOT RUN`. Mã thoát 0
  chỉ khi mọi dòng `AS RECORDED`; 1 khi có thay đổi; 2 khi gọi sai.
- Hiện vật mỗi lượt (`E2E_ARTIFACTS_DIR`, mặc định trong thư mục tạm): `wire.jsonl` (mọi khung, có thời gian), `http.jsonl`,
  `calls.json` (các hàm của client được nghe từ bên ngoài), `samples.json` (mọi thay đổi trên màn hình), `sockets.json` (mã đóng
  trang đọc được), `console.txt`, ảnh chụp, `summary.json`.
- Ba đột biến tự kiểm (`e2e/probes/page-probe.mjs` `MUTATIONS`): `ready-button-lost` ⇒ S1, `ping-every-8s` ⇒ S2, `toast-1s` ⇒ S4.
- **Giới hạn:** S6 (Caddy) không nằm ở đây; tab "ẩn" là sự kiện `visibilitychange` do phép thử bắn (Chromium của Playwright
  không bao giờ ẩn trang); server giả và trình duyệt cùng máy nên số đo là sàn; chỉ Chromium.

## 15. Tạm dừng một game (công tắc vận hành)

Mỗi game có một **công tắc** trong DB (`game.game_switch`, THIET-KE-P5 §4.14). Đóng công tắc ⇒ game **không mở ván mới**;
ván đang chơi vẫn chơi tới cùng (nhận cược, đóng cược, trả thưởng) — **không ván nào bị huỷ, không đồng nào bị đụng tới**.
Host không phải dừng, người chơi không bị ngắt kết nối. Tài Xỉu là game **100**.

Lệnh chạy trên VPS, trong container `worker` của stack (production: `platform-worker-1`; staging: `<project>-worker-1`):

**Xem** — một dòng JSON: công tắc, ai đang giữ quyền lái và từ bao lâu, ván mới nhất:
```bash
docker exec platform-worker-1 dotnet Platform.Worker.dll game-status 100
```

**Tạm dừng** (`--by` bắt buộc: tên người ra lệnh; `--note`: lý do — cả hai được ghi vào dòng công tắc và vào log của người lái):
```bash
docker exec platform-worker-1 dotnet Platform.Worker.dll game-switch 100 close --by hung --note "bảo trì 15 phút"
```
- In ra **một dòng JSON**: dòng công tắc `before` và `after`, và `"changed":true`. Chạy lại lần nữa không đổi gì
  (`"changed":false`, `before` = `after`): lệnh lặp lại được.
- Cuối dòng đó — và cuối dòng của `game-status` — là **`switch_unknown_to_driver`** và **`tell_after_seconds`**: host đang
  lái có **theo** công tắc không. Ba câu trả lời (soát vòng 5, D5-1):
  - **`null`** + `tell_after_seconds: N` + `"pending":"cannot tell yet … look again after N s"` — **chưa nói được**. Lệnh
    vừa đóng công tắc luôn trả lời thế này: phải tới lúc một host *không biết công tắc* lẽ ra mở ván kế tiếp (lịch của
    ván đang chơi, cộng 2 s) mới biết. **`null` không có nghĩa là "ổn"**: chờ N giây rồi `game-status`.
  - **`false`** — game đang **theo** công tắc: tới lịch rồi mà không ván nào mở. Đây là câu trả lời đứng yên suốt thời
    gian tạm dừng.
  - **`true`** + `"warning":"round #N opened after the switch was closed: …"` — **có ván mở sau khi công tắc đóng**, và
    ván đó còn đang chơi (hoặc vừa xong, ván kế còn trong lịch): xem "Đóng rồi mà game vẫn mở ván" bên dưới.
- Game **không dừng ngay**: ván đang mở chạy hết — tới **50 s** cược + **15 s** trả thưởng. Chờ tới khi `game-status` cho
  `"round":{"status":"settled" …}` (hoặc `voided`) với `age_seconds` lớn hơn 15 rồi mới làm việc cần game đứng yên.
- **Một ván vẫn có thể mở ngay sau khi `close` đã trả lời** (`"changed":true`): ván mà lệnh mở của nó **đã bắt đầu trước
  khi `close` ghi xong** — lệnh mở ván đọc công tắc trong ảnh chụp của chính nó và không khoá dòng công tắc, nên khoảng
  hở là vài mili-giây (soát vòng 4, D4-4: biết và chấp nhận). Ván đó chơi bình thường; **cứ chờ nó kết thúc** — quy tắc
  "`settled`/`voided` với `age_seconds` > 15" ở trên đã tính cả nó — và không có ván nào mở sau nó.
- Log của game host đang lái ghi một dòng: `Tài Xỉu: paused — the game's switch was closed by hung at … (bảo trì 15 phút)`.

**Người chơi thấy gì:** ván cuối kết thúc bình thường; sau đó **không có ván mới**.
- Người **đang mở** cửa sổ Tài Xỉu lúc đóng: màn hình giữ kết quả ván cuối, đồng hồ đứng `00`; bấm cược thì nhận "Đã hết thời
  gian đặt cược.". Họ **không** được báo gì lúc công tắc đóng.
- Người mở cửa sổ Tài Xỉu **sau** khi đóng (hoặc vừa đăng nhập lại): nhận "Tài Xỉu đang tạm dừng để bảo trì. Vui lòng quay lại
  sau." (lệnh 1005 khi công tắc đóng: `TaiXiuCommands.cs`, chữ ở `TaiXiuMessages.Maintenance`).
- Chat, lịch sử, thống kê, xếp hạng vẫn chạy. Tạm dừng lâu thì báo thêm qua chữ chạy sảnh hoặc tin tức (trang Tin tức & Thư),
  vì người đang ở trong game không được báo.

**Đóng rồi mà game vẫn mở ván — host đang lái chưa biết công tắc.** Công tắc là một điều kiện trong câu lệnh mở ván của
game host **từ bản có V012**. Có một trạng thái mà DB đã có bảng công tắc, `worker` đã có hai lệnh, nhưng game host **đang
lái** vẫn là bản cũ: lần triển khai **đầu tiên** mang V012 lên, ở **giữa** bước migrator và bước đổi màu game host — hoặc
một lần triển khai **dừng lại ở đó** (màu mới không lên được: `gamehost.sh` gỡ nó, màu cũ chạy tiếp, `production.commit`
ghi `unknown <commit>`). Ở trạng thái đó `game-switch 100 close` vẫn trả `"changed":true`, mã thoát 0 — và **ván vẫn mở
tiếp**: bản cũ không đọc công tắc.
- **Nhận ra bằng dữ liệu:** `game-status 100` cho `"switch":{"open":false,…}` **cùng** `"switch_unknown_to_driver":true` và
  `"warning":"round #N opened after the switch was closed: the host that drives game 100 does not know the switch — …"`
  (công tắc đang đóng mà ván mới nhất mở **sau** `changed_at`). Gõ lại `game-switch 100 close` cũng in đúng cảnh báo đó
  trong dòng JSON của nó. **Vừa đóng xong** thì câu trả lời là `null` (chưa ván nào kịp mở): chờ `tell_after_seconds`
  giây — tối đa một ván, 50 s cược + 15 s trả thưởng + 2 s — rồi mới `game-status`. Bản cũ còn lái thì từ đó **lần nhìn
  nào cũng là `true`**, với số ván `N` tăng dần.
- **Phải làm gì:** **hoàn tất lần triển khai** (`tools/vps.sh deploy <commit>` lại cho tới khi game host màu mới phục vụ).
  Màu mới biết công tắc, và vì dòng công tắc **đã đóng sẵn**, game tự dừng ở ranh giới ván kế tiếp — không phải gõ lại
  lệnh nào. Không có cách nào bắt một game host bản cũ theo công tắc.
- **Sau khi triển khai xong, cảnh báo TỰ HẾT.** Màu mới chơi nốt ván cuối mà màu cũ đã mở; trong lúc ván đó còn sống, và
  thêm 17 s sau khi nó đóng (15 s trả thưởng + 2 s), `game-status` vẫn nói `true`. Hết lịch đó mà không ván nào mở ⇒
  `false`, không còn `warning`, và đứng yên như vậy cho tới khi mở lại game. (Trước vòng 5 cờ đứng ở `true` kèm "the
  game goes on" suốt thời gian tạm dừng, dù game đã dừng đúng.)
- Một trường hợp hẹp cho cùng dấu hiệu, trên một stack hoàn toàn khoẻ: ván mà lệnh mở đã chạy đúng trong vài mili-giây
  `close` đang ghi (D4-4). Cờ là `true` **trong lúc ván đó còn chơi** — câu cảnh báo nói rõ điều này trong ngoặc — rồi
  về `false` y như trên: **không có ván thứ hai**.

**Mở lại:**
```bash
docker exec platform-worker-1 dotnet Platform.Worker.dll game-switch 100 open --by hung
```
Ván mới mở trong vòng **1 s**. Log của game host: `Tài Xỉu: the game's switch is open again; the game goes on with round #N`.

**Kiểm tra sau khi mở lại** — `game-status` phải cho `switch.open = true`, `lease.held = true`, và `round.status = "open"`
(hoặc một ván vừa chuyển trạng thái, `age_seconds` nhỏ). Đối soát không báo "game đứng" trong lúc game đóng; mở lại rồi mà
60 s sau vẫn không có ván thì nó báo.

**Quên mở lại thì sao.** Game đóng **quá 1 giờ**: mỗi lượt đối soát (nghỉ 5 phút giữa hai lượt, log của `worker`) ghi **một dòng
Warning** — `Reconciliation notice (subject 100): game 100 has been closed by its switch for … — by hung, at … (bảo trì 15
phút); it opens no round until it is opened again (game-switch 100 open)`. Đó là lời nhắc, không phải lỗi: lượt đối soát
vẫn "clean". Tạm dừng dài có chủ ý thì cứ để nó nhắc. Game **chưa từng có ván nào** (game mới, migration thêm vào ở
trạng thái đóng, chờ lần mở đầu tiên) thì **không** được nhắc: không ai quên nó. Còn dòng **Error** `Reconciliation violation of GameHasItsSwitch
(subject N): game N has a lease (game.lease) and no switch (game.game_switch) …` nghĩa là game đó **không có dòng công tắc**:
nó không mở được ván nào, `game-switch` không tạo được dòng, và phải có một migration thêm dòng đó.

**Mã thoát của hai lệnh:** **0** = xong; **3** = game không có trong DB (không có dòng công tắc — lệnh không tạo dòng: thêm
một game là việc của migration); **4** = không chạy được (sai cú pháp, không tới được DB) — khi đó **đừng coi như game đã
đóng**. Ba mã đó là của **chính lệnh**. Mọi mã **khác** là của thứ đứng trước nó trên đường đi, và cũng **không** phải "xong":
- **1** — `docker exec` không vào được container: `worker` không chạy hoặc không tồn tại (đang được dựng lại giữa một lần
  triển khai — dòng lỗi của Docker nằm trên stderr); hoặc tiến trình chết bất thường;
- **2** — `worker` trong container đó **không có lệnh này** (`unknown command 'game-switch': this host has … Nothing was
  started.`): image cũ hơn bản có công tắc;
- **125–127** — Docker không gọi được chương trình; **từ 128 trở lên** — tiến trình bị tín hiệu giết (137 = `SIGKILL`).

(Từ soát vòng 4, M4-10. Trước đó "game không có trong DB" là mã **1** — trùng với mã `docker exec` trả khi container không
chạy: một `worker` đang được dựng lại đọc ra như "DB không biết game này".)

**Giới hạn:**
- Công tắc chỉ có tác dụng khi game host **đang lái** là bản có V012 (mục "Đóng rồi mà game vẫn mở ván" ở trên).
- **Không lùi được về bản trước V012:** `tools/vps.sh rollback <commit>` hỏi cổng triển khai với danh sách migration mà
  commit đó biết (`--knows`), và `deploy/scripts/stage-gate.sh` **từ chối** — "refused: production's database has applied
  migration(s) commit … does not know" — vì DB đã có V012. Từ lần triển khai đó, thứ dùng khi game có vấn đề là **công tắc
  này**, không phải lùi phiên bản.
- Game mới (P6) được migration thêm vào ở trạng thái **đóng**: phải `game-switch <id> open --by …` thì nó mới mở ván đầu.
- Chưa có lệnh tắt trong `tools/vps.sh` (ví dụ `tools/vps.sh game-switch …`): hiện phải vào VPS và gõ `docker exec` như trên.

### Diễn tập công tắc trên staging — `tools/vps.sh switch-drill [--self-test]`

`deploy/scripts/switch-drill.sh` (chỉ staging — tên project ghi cứng trong script; giữ khoá staging; cần stack do
`stage --keep` để lại, đúng commit đang checkout; ~4 phút; `--self-test` ~12 phút vì thêm một lần build `gamehost` và hai
lần đổi màu). Nó làm đúng chuỗi một người vận hành làm, rồi **phán quyết** — mỗi phép một dòng `ok` / `FAIL`, cuối cùng
`PASS C2 (switch-drill): 14 checks` hoặc `FAIL …`; thoát 0 / 1; **2** = không bắt đầu được (không có stack staging, checkout
bẩn, staging không chạy commit này). Tệp ở `~/load-reports/switch-drill-<UTC>/`: `looks.tsv` (mọi lần hỏi `game-status`:
pha, mã thoát, câu trả lời), `rounds.tsv` (dòng `game.round` đọc thẳng từ DB), `<lệnh>.out/.err/.exit`, `verdict.txt`.

**Mọi mốc thời gian phán quyết so là của DB** (`at`, `changed_at` trong câu trả lời của worker; `clock_timestamp()` của
câu đọc ván) — một `docker exec` chậm hay nhanh hôm đó không quyết định gì; cả thời gian chờ của script cũng đếm theo đồng
hồ DB. Câu trả lời của worker được đọc **theo tên trường**, trường lạ bị bỏ qua.

Chuỗi và 14 phép:
1. `before the drill the game ran` — công tắc mở, quyền lái đang được giữ, ván mới nhất đang sống hoặc "trẻ" (kết thúc chưa
   quá **độ dài của chính nó**, `bet_ms + pay_ms` đọc từ dòng ván). Không đạt ⇒ script **dừng, không đổi gì** (game đang
   đóng do người khác thì **không** phải của nó để mở).
2. Chờ một ván còn **≥ 2/5 thời gian cược** rồi `game-switch 100 close --by switch-drill` — `the switch was closed while a
   round took bets` (`changed:true`, `changed_at` nằm trong giờ cược của ván đó).
3. `the round it met was played to its end` — ván đó **đóng đúng/sau giờ đóng, rồi quyết toán, không bị huỷ**, và các lần
   nhìn thấy nó theo đúng thứ tự `open → closed → settled`.
4. `no round opens while closed` — nhìn tiếp **một ván rưỡi** (độ dài của chính ván đó) kể từ lúc nó hết giờ trả thưởng:
   ván mới nhất vẫn là nó.
5–7. **Điều `game-status` tự nói về host đang lái** (`switch_unknown_to_driver`, ba giá trị — soát vòng 5), ở mọi lần nhìn
   trong lúc đóng:
   - `game-status never said the driver ignores the switch` — không lần nào `true` (kể cả câu trả lời của chính `close`);
   - `game-status said it could not tell until a round was due` — **trước** khi ván gặp phải hết giờ trả thưởng (chưa ván nào
     "đến hạn" được) thì phải là `null` ("chưa nói được") — `false` lúc đó là **nói sai** với người vận hành; trường không có
     (worker cũ) được coi là `null`;
   - `game-status came to say the driver honours the switch` — **từ** mốc `close` tự hứa (`tell_after_seconds` sau
     `changed_at`) trở đi phải là `false`.
8. `the lease was kept all along` — một host, **giữ quyền từ cùng một mốc** (`at − held_seconds`, sai số làm tròn 0,2 s),
   được giữ và chưa hết hạn ở **mọi** lần nhìn. **Không** đòi "cùng epoch": host hỏi lại quyền nó đang giữ thì epoch tăng mà
   mốc giữ nguyên (D4-1); nơi không có `held_seconds` thì mới so epoch.
9. `a second close, by another name, changed nothing` — `close --by switch-drill-again`: `changed:false`, dòng công tắc y
   nguyên (ai đóng, lúc nào, ghi chú).
10–11. `the switch was opened` (`changed:true`) và `once open, the next round opened as soon as it could` — ván kế tiếp có
   `sid + 1` và mở trong vòng **2 × `RoundDriver.PausedPoll`** (= 2.000 ms; test ghim số này vào mã nguồn người lái) kể từ
   mốc muộn hơn giữa "công tắc mở" và "ván trước hết giờ trả thưởng".
12. `a game that does not exist` — `game-status 32767`: thoát **3**, stdout rỗng, không dòng nào được tạo.
13. `a word that is no command` — `dotnet Platform.Worker.dll no-such-command`: thoát **2**, không tiến trình nào thêm trong
    container worker (`docker top` trước/sau).
14. `afterwards the switch is open` — **dù chuyện gì xảy ra** (trap): công tắc do drill đóng được mở lại trên đường ra (hỏi
    trước rồi mới mở; mở không được ⇒ `WARNING` kèm đúng lệnh phải gõ tay), và phép này nói công tắc đang ở trạng thái nào,
    do ai. Một lần diễn tập để game staging **đóng** làm mọi lượt tải sau đó đỏ vì một lý do không ai nghĩ tới.

Mã thoát của worker (0 / 3 / 4, và 2 cho từ không phải lệnh) được đặt tên ở **một chỗ**: bốn hằng của
`deploy/scripts/game_status.py` (module dùng chung của phán quyết này và của phép thử sau rollout — `game-probe.py`; cũng là
nơi duy nhất định nghĩa cách đọc một trường JSON theo tên); `tools/test_switch_drill_verdict.py` ghim chúng vào
`GameCommands.cs` / `HostArguments.cs` — đổi mã là sửa bốn dòng đó.

**`--self-test`** — tự kiểm của chính drill: commit trong checkout staging (không đẩy lên) một `gamehost` mà câu lệnh mở ván
**mất điều kiện công tắc** (xoá đúng một dòng `AND {GameSwitchStore.IsOpen("$4")}` trong `TaiXiuRoundStore.cs` — đã build
thử: biên dịch được), rollout, chạy drill; phán quyết phải ĐỎ ở **đúng ba phép**: `no round opens while closed`,
`game-status never said the driver ignores the switch`, `game-status came to say the driver honours the switch` — **và**
`game-status` phải nói `true` ở **mọi** lần nhìn đã thấy một ván mở sau lúc đóng. Đúng thế thì thoát 0; rồi rollout lại
commit gốc và xoá image thử. `--check` (không đụng staging) chỉ nói đột biến còn tìm thấy dòng của nó không —
`tools/test_switch_drill.py` chạy nó trong CI. Chạy lại `--self-test` mỗi khi đổi câu lệnh mở ván, người lái, hay hai lệnh
của worker.

**Cái gì là thật, cái gì là đóng thế:** các test (`tools/test_switch_drill_verdict.py`: 28; `tools/test_switch_drill.py`:
16, chạy script thật trong hộp cát) dùng `tools/game_stand_in.py` — một `docker` **mô phỏng** một game theo đồng hồ riêng
(ván mở/đóng/quyết toán theo lịch, công tắc, quyền lái, và các "lỗi" test bật lên). Mọi điều nó trả lời về worker, người lái
và DB là **giả định theo thiết kế**, kể cả ba giá trị của `switch_unknown_to_driver` (viết theo luật của vòng soát 5, khi
nhánh sửa chưa vào `main`). Chỉ lượt chạy trên staging mới nói được hệ thật làm gì.

### Lô Đề Nhanh (gid 303) — công tắc, người lái, tuyến (2026-10-29, `THIET-KE-LO-DE.md` §5.1, §8)

- **V130 chèn công tắc 303 ĐÓNG** (production từ 2026-10-29, main `519aa6d`: người lái lấy lease, game-probe "paused on purpose").
  **Đã MỞ trên production 2026-10-29 04:10:58 UTC** (`--by owner`, chủ dự án thử tay). Mở/đóng: trang admin, hoặc
  `docker exec platform-worker-1 dotnet Platform.Worker.dll game-switch 303 open --by <tên> --note "<lý do>"` — auto mode của
  agent chặn lệnh này ("Feature Flag Writes") khi agent tự làm; chạy được khi chủ dự án yêu cầu trong phiên.
  Nén P7b cho Lô Đề (V131) đã ở production cùng lượt: ~2.200 kỳ/ngày. `ledger-compact` nén kỳ đã kết thúc quá 30 ngày (dòng `"lode"`
  trong kết quả), giữ kỳ mới nhất của từng dòng kỳ.
- **Đóng công tắc:** không mở kỳ mới; kỳ đang mở của mỗi dòng kỳ (1/3/5 phút) vẫn bán tới giờ đóng, được rút và quyết toán như
  thường — không vé nào bị huỷ. Người chơi: đồng hồ vẫn đếm theo lịch, máy quay mở lúc đóng kỳ rồi tự tắt (không có kỳ để hiện),
  đặt vé nhận "Trò chơi đang bảo trì". `game-status 303` đọc kỳ mở sau cùng (`sid` = id của kỳ), kỳ kế tới hạn lúc kỳ đó đóng.
- **Người lái** (gamehost, một lease cho cả ba dòng kỳ): log `Lô Đề Nhanh: this host (…) drives the draws now (lease epoch N)`;
  mở/đóng/quyết toán từng kỳ ở mức Debug (~6.600 dòng/ngày nếu bật); bất thường ở Warning/Error, có chặn log dồn (mỗi 10 s):
  `stream S could not settle draw K` (vd. phanh ký quỹ — kỳ đứng ở "đã đóng", đối soát `LoDeGameKeepsItsSchedule` báo sau 60 s).
  Server chết thì không có huỷ-hoàn: lên lại là đóng muộn + rút + quyết toán bù (DB không nhận vé sau giờ đóng, nên đóng muộn vẫn
  công bằng); kỳ của những phút host vắng mặt không có (không có dòng).
- **Tuyến Caddy:** `/lodesieutoc/*` → gamehost (REST `/lodesieutoc/user`, `/order/60`…, cấu hình `/lodesieutoc/config`, socket chat
  `/lodesieutoc/ws`). get-bid trả `lodeConfigs` (`lodesieutocEndpoint` = `https://<host>/lodesieutoc`). Client: vá #14
  (`VA-CLIENT.md` — endpoints.json `lodesieutoc.RemoteConfigURL` = `/lodesieutoc/config` tương đối, gia hạn token khi 401, V2).
  `caddy-selftest.sh` có 11 phép kiểm `/lodesieutoc/` (tổng 133).
- **Chat:** phòng trong bộ nhớ của từng gamehost (như Sicbo): lúc chuyển màu, người ở hai màu không thấy chat của nhau; khởi động lại
  là phòng trống.
- **Bot chat + Vinh danh ảo** (2026-10-29, `THIET-KE-LO-DE.md` §18; chỉ hiển thị, 0 dòng DB): hai công tắc trong `deploy/compose.yml`,
  bật mặc định — tắt riêng từng cái bằng `.env` rồi tạo lại gamehost: `LODE_SIEUTOC_BOTS_CHAT_ENABLED=false` (không tên nào nói),
  `LODE_SIEUTOC_VIRTUAL_TOP_ENABLED=false` (bảng xếp hạng chỉ còn người thật). Nhịp chat `LoDe__SieuToc__Bots__ChatPerMinute` (mặc
  định 10). Tên trong phòng / người đua: `Crowd__Uses__303__Guests__*` / `__Racers__Size` — đổi cùng công tắc trong một commit.
  Chat bật mà thiếu dòng Guests ⇒ log Error lúc khởi động `… names no guests: nobody talks`; bước hỏng ⇒ Warning có chặn log dồn
  (30 s) `Lô Đề Nhanh bot chat failed a step`, phòng vẫn chạy.
- **Đặt vé không rõ kết quả** (log Error `the sale of request <uuid> … is still unknown after its budget`): tra
  `SELECT * FROM game.lode_ticket WHERE request_id = '<uuid>'` — có dòng là vé đã bán (tiền đã ở ký quỹ), không có là không có gì.

### Lô Đề (gid 302) — công tắc, nguồn kết quả, bảng giải giữ mãi (2026-10-29, `THIET-KE-LO-DE.md` §5.2, §8)

- **Vinh danh ảo 302** (`THIET-KE-LO-DE.md` §19): `LoDe__Classic__Bots__VirtualTopEnabled` (compose: BẬT trừ khi
  `LODE_CLASSIC_VIRTUAL_TOP_ENABLED=false`) và `Crowd__Uses__302__Racers__Size` (20). Chỉ hiển thị — tắt riêng trước khi có tiền thật.
- **Bot chat 302** (§19): `LoDe__Classic__Bots__ChatEnabled` (BẬT trừ khi `LODE_CLASSIC_BOTS_CHAT_ENABLED=false`), `Crowd__Uses__302__Guests__*`
  (40 tên lúc đông, 15 phút mỗi tên), 10 dòng/phút mỗi host. Log cần xem: `Lô Đề bot chat is on and Crowd:Uses:302 names no guests` (Error).
- **Công tắc 302 MỞ** từ 2026-10-29 10:26 UTC (chủ dự án duyệt; V130 đưa game vào ĐÓNG). V132 (`20261029163000_LoDeClassic`) thêm lịch 36 đài (`game.lode_station`), bảng giải giữ mãi
  (`game.lode_sheet`), nhật ký đọc nguồn (`game.lode_sheet_fetch`) và danh mục ba miền. Mở/đóng như 303: `game-switch 302 open --by
  <tên> --note "<lý do>"`. Đóng: không mở kỳ mới; kỳ đang bán vẫn bán tới chốt sổ, vẫn được đọc kết quả và quyết toán.
- **Người lái** (gamehost, một lease): giữ sẵn kỳ của mọi đài từ hôm nay tới +7 ngày (~50 kỳ); chốt sổ 15 phút trước giờ xổ (Nam 16:00,
  Trung 17:00, Bắc 18:00); từ giờ xổ đọc hai nguồn của miền 30 s một lần trong 45 phút, rồi 10 phút một lần nếu còn kỳ chờ, hay (game
  mở) còn đài của ngày chưa có bảng — mỗi lần đọc
  trọn trong 20 s, và sau mọi bước tiền của lượt (nguồn chậm không làm trễ chốt, quyết toán, huỷ). Một đài
  chỉ được giữ bảng khi hai nguồn cùng có bảng **đủ** và **giống từng số**; lượt đó ghi vào kỳ, lượt sau quyết toán. 24 giờ sau giờ xổ
  chưa có bảng ⇒ huỷ-hoàn.
- **Log cần xem:** `the two sources agree on station X's sheet of D; kept` (Information) · `the two sources DIFFER on station …`
  (Warning: không giữ, không quyết toán, đọc lại) · `… shows a sheet of "…" … no station of game.lode_station draws then under that
  name` (Warning: lịch đài sai, hoặc nguồn đổi tên ⇒ sửa lịch bằng migration) · `the two sources now agree on a sheet … that is NOT
  the one kept` (Error: nguồn đính chính sau khi đã giữ; bảng đã giữ đứng nguyên — xem vé đã quyết toán theo nó) · `… voided and
  refunded: no sheet the two sources agree on 1.00:00:00 after its time` (Warning).
- **Nhật ký đọc:** `SELECT source, region, fetched_at, http_status, sheets, problems, failure FROM game.lode_sheet_fetch ORDER BY id DESC
  LIMIT 20;` (source 1 xskt · 2 Minh Ngọc; `problems` = đài chưa đọc trọn, vd. đang xổ). Trang đổi khuôn ⇒ `failure` có `FormatException`,
  không bảng nào được lấy từ trang đó. Bảng đã giữ: `SELECT station, day, sheet_from, recorded_at FROM game.lode_sheet WHERE day = '<ngày>';`
  — không sửa, không xoá (vai trò runtime không có quyền; DB khẳng định kỳ 302 chỉ nhận đúng bảng đã giữ, và không huỷ kỳ đã có bảng).
- **Một nguồn chết lâu:** chưa có lệnh vận hành. Xác nhận tay = chèn một dòng `game.lode_sheet` với `sheet_from = 5` bằng psql (vai trò
  chủ, các số theo thứ tự khuôn của miền), ghi `NHAT-KY.md` lý do và trang đã xem; lượt sau người lái ghi vào kỳ và quyết toán. Chỉ làm
  khi đã tự xem kết quả trên trang chính thức.
- **Tuyến Caddy:** `/lode/*` → gamehost, gộp `//` (client ghép `"/lode/" + "/cities"`); `caddy-selftest.sh` thêm 16 phép kiểm `/lode/`
  (tổng 149). get-bid: `lodeEndpoint` = `https://<host>/lode/`, `lodeWsEndpoint` = `wss://<host>/lode/live`.
- **Chat và live:** phòng `lode` trong bộ nhớ từng gamehost như 303; phòng vé `lode_ticket` (client gửi sau mỗi lần đặt) server bỏ
  qua. Bảng live hiện đài đã giữ bảng, và đài đang quay thì hiện dần những số hai đường trực tiếp cùng có (`THIET-KE-LO-DE.md` §5.2).
- **Hiện dần số (chỉ để xem, không chạm tiền):** host chỉ đọc hai đường trực tiếp trong cửa sổ xổ của miền và khi có người mở socket live.
  Log cần xem: `Lô Đề live box: {nguồn}'s live feed of the {miền} did not read: …` (Warning, một lần mỗi đợt): nguồn đó đổi hình dạng hay
  không đọc được, hộp live về hiện cả bảng lúc đủ, tiền không ảnh hưởng. Nguồn đổi hình dạng hẳn thì sửa `XsktLiveReader` / `MinhNgocLiveReader`
  theo mẫu mới. Không có công tắc riêng: muốn ngừng đọc phải sửa mã rồi deploy.

### Lô Đề trên trang admin — thống kê 302 + 303, set kết quả và auto thua của 303 (2026-10-29, `THIET-KE-LO-DE.md` §20)
- **Hai trang** (nhóm Chỉnh cầu, từ 2026-10-30, `THIET-KE-LO-DE.md` §20.6): **`Lô Đề`** (302, chỉ xem: lịch xổ ba miền, bảng giải, thống
  kê) và **`Lô Đề Nhanh`** (303: ba máy, chỉnh kết quả, lưới tiền 00–99, auto thua, thống kê). Khoảng ngày tối đa 62 ngày, tự làm mới 3 s.
  Đọc `GET /api/admin/games/{302|303}/lode-board?from=&to=` (hàm `game.lode_admin_board`, V133, V134) và, riêng 303,
  `GET /api/admin/games/303/lode-exposure` (vé các kỳ đang bán qua `game.lode_admin_exposure`, V134; tính bằng `Games.LoDe.Exposure`).
- **Lưới tiền 00–99 (303)**: ô đỏ đậm = đầu, đuôi, đề đặc biệt phải trả nhiều nếu 2 số cuối ĐB là số đó (chính xác theo luật quyết toán);
  tab "Tiền lô" tô theo tiền lô 2 số. Bấm một ô ⇒ lấy số đó làm 2 số cuối ĐB đang nhập. Xem tay bằng psql (vai trò chủ):
  `SELECT stream, draw_key, count(ticket_id), coalesce(sum(cost), 0) FROM game.lode_admin_exposure() GROUP BY 1, 2;`
- **Set kết quả 303** (chỉ superadmin, khi đăng ký công khai ĐÓNG): chọn dòng kỳ 1p / 3p / 5p, nhập ĐB (26 số còn lại rút lúc đóng) hoặc
  cả 27 số ⇒ áp cho **kỳ đang bán** của dòng đó, lúc kỳ đóng. Đặt lại thay lệnh cũ; nút huỷ huỷ lệnh chờ. Còn ≤ 1 s tới giờ đóng ⇒ từ chối
  ("closed"), đặt lại cho kỳ sau.
- **Auto thua 303**: trang Auto thua (đã có 303). Kỳ không vé không bị auto thua.
- **Xem lệnh** bằng psql (vai trò chủ):
  `SELECT id, stream, draw_id, special, numbers IS NOT NULL AS whole, status, created_by, applied_at, reason FROM game.lode_result_override ORDER BY id DESC LIMIT 20;`
  — `status` 1 chờ · 2 đã áp · 3 đã huỷ (có lý do). Kỳ đã áp: `SELECT draw_key, sheet[1], sheet_from FROM game.lode_draw WHERE id = <draw_id>;`
  (`sheet_from` 2 = admin đặt, 3 = auto thua, 1 = rút). Audit: `SELECT * FROM audit.event WHERE action LIKE 'lode.%' ORDER BY id DESC;`
- **Lệnh chờ không áp:** kỳ của nó đóng lúc cần gạt đọc lỗi ⇒ kỳ rút RNG, lệnh còn chờ tới lần đóng sau của dòng (huỷ, lý do "Kỳ … đã đóng
  khi lệnh chưa áp"). Đó là thiết kế (phanh hỏng thì không ép gì). Log gamehost có dòng **Error**
  `Lô Đề draw <kỳ> (stream <dòng>): its levers could not be read (<SQLSTATE>)` — lặp lại mỗi kỳ ⇒ cần gạt đã tắt lặng (vd. mất quyền
  `SELECT` trên `game.lode_result_override`): sửa quyền, đừng bỏ qua.

## 16. Slot của máy chủ bàn bài: xem, đổi slot phục vụ (P6.2b)

Mỗi màu giữ một slot bàn bài (xanh lam slot 1, xanh lá slot 2; `game.card_host`). Một slot **phục vụ** (state 1) nhận bàn và
ghế mới; slot **nghỉ dần** (state 2) chơi nốt các ván đang chạy tới `retire_by`, rồi tự về **dừng** (state 0). Hai lệnh của
`worker`, mỗi lệnh in **một dòng JSON**, mã thoát như `game-switch` / `game-status` (0 xong · 3 bị từ chối, dòng nói vì sao,
không đổi gì · 4 tham số sai / không hỏi được DB / câu trả lời bị mất):

```bash
# Mọi slot, cùng một lúc theo đồng hồ DB: state, epoch, có tiến trình giữ không, tuổi nhịp tim, "ready", ready_at,
# retire_by, số bàn mở, số ván đang chơi, số ván bị cách ly.
docker exec platform-worker-1 dotnet Platform.Worker.dll tables-list

# Bước 2 của triển khai: slot đích phục vụ, slot đang phục vụ sang nghỉ dần với trần <giây> (0 = huỷ-hoàn ngay mọi ván của
# nó). MỘT giao dịch. Bị từ chối (mã 3) khi slot đích chưa "ready" (không ai giữ, nhịp tim cũ hơn 6 s, hay chưa quét xong) hoặc
# một slot KHÁC đang nghỉ dần. Chạy lại an toàn: slot đích đã phục vụ ⇒ "already serving", không ghi gì.
docker exec platform-worker-1 dotnet Platform.Worker.dll tables-switch --to 2 --limit 600 --by hung
```

`--by` được **ghi lại**: mỗi lần đổi slot thật sự là một dòng của `game.card_host_switch` (từ slot nào, sang slot nào, trần,
`retire_by`, ai, lúc nào) — vai trò runtime chỉ thêm được, không sửa không xoá. Đổi
**ngược** về slot đang nghỉ dần (màu mới chết giữa chừng) là hợp lệ: slot đó phục vụ lại, `retire_by` của nó được xoá, màu kia
sang nghỉ dần.

**Tiền của bàn bài, bằng tay** — hai lệnh nữa, cùng kiểu một dòng JSON và mã thoát:

```bash
# Huỷ-hoàn MỘT ván mà không ai khác kết thúc: ván bị CÁCH LY (đối soát báo NoQuarantinedCardRound mỗi lượt), ván "CÒN NGỜ"
# (đang chơi dưới một dòng bàn đã đóng — NoCardRoundLeftInDoubt), hoặc ván của một slot đã bị chiếm lại. Đúng giao dịch
# huỷ của ván (khoá tx:card-void:<id>), lý do 5, mỗi ghế nhận câu "đã hoàn". Từ chối (mã 3): ván đã quyết toán, ván đang
# chơi ở bàn còn mở của host đang giữ slot, phanh của lần huỷ (ví bàn thiếu tiền giữ), khoá huỷ bị dùng cho việc khác.
docker exec platform-worker-1 dotnet Platform.Worker.dll tables-void --round 4097 --by hung --note "đã xem sổ cái: lỗi ví bàn"

# Gom phế của ván bài đang "chờ gom" (16 tài khoản house_rake_pending) về house_rake: MỘT giao dịch, an toàn khi bàn đang
# quyết toán, chạy bao nhiêu lần cũng được ("nothing pending" khi không còn gì).
docker exec platform-worker-1 dotnet Platform.Worker.dll tables-collect-rake
```

**Chắn (408) — huỷ-hoàn một ván kẹt** (một dòng JSON, mã 0 / 3 / 4 như trên): ván đang chơi mà không gì kết thúc được — nước đã ghi
không còn phát lại được (luật đổi giữa hai bản), hoặc phanh ký quỹ dừng quyết toán (phanh này cũng dừng lần huỷ: mã 3, xem sổ cái
trước). Đọc **dòng ván**, không phát lại nước; mọi tiền giữ về ví, khoá `chan:void:<id>` — chạy lại không trả hai lần; mã 4 = không
rõ kết cục, chạy lại đúng lệnh đó. `--by` / `--note` chỉ in ra stdout (dòng ván không có cột cho chúng).

```bash
docker exec platform-worker-1 dotnet Platform.Worker.dll chan-void --round 812 --by hung --note "nước 37 không phát lại sau bản mới"
```

**Game Live — huỷ-hoàn một ván kẹt** (`live-void`; một dòng JSON): ván của ta (`game.live_bet_round`, lớp tiền Live chung) đang mở, đã
khoá hay đóng băng chờ hoàn mà không gì kết thúc được — quyết toán hay hoàn của chính nó hỏng mọi lần. `--round` là số ván của ta
(`live_bet_round.id`), không phải số ván Dealer. Mọi cược về ví từ ký quỹ ván trong MỘT giao dịch, khoá `live:operator-void:<ván>`, lý do
huỷ 4 (`Operator`): chạy lại không trả hai lần. `--by` ghi vào giao dịch; `--note` chỉ in ra stdout. Mã 0 đã huỷ · 3 ván không còn trong
cuộc (đã quyết toán, đã hoàn, không có), hoặc ký quỹ không giữ đủ cược của nó (phanh: xem sổ cái trước) · 4 đối số sai, không tới được
DB, người chơi của ván đổi trong lúc đọc, hoặc chưa rõ kết cục — chạy lại đúng lệnh đó (cùng khoá).

```bash
docker exec platform-worker-1 dotnet Platform.Worker.dll live-void --round 294098 --by hung --note "kết quả Dealer không đọc được"
```

**Game Live — một ván Dealer giả** (`live-fake-round`; CHỈ nơi không có feed thật, vd. stack cục bộ của e2e): ghi một ván Dealer giả vào
bảng gương như feed — mở ngay, nhận cược `--bet-seconds` giây (1–600, mặc định 30), lộ `--result` sau `--reveal-after` giây kể từ lúc
khoá (0–600, mặc định 5); bàn có hệ số thêm `--lightning k=v,…`. Số ván ≥ 9·10¹⁵ nên không bao giờ trùng ván thật. **Bị từ chối (mã 3)
trừ khi `Live:Fake:Allowed` được đặt VÀ feed không chạy (`Live:Enabled` tắt)**: không tệp compose nào đặt cái đầu, và worker production
chạy feed — trên production lệnh này luôn bị từ chối. Chỉ đặt `Live:Fake:Allowed` cho đúng tiến trình đó, như các bộ chạy
`e2e/*live*-local.mjs`, với chuỗi kết nối của worker cục bộ. Mã 0 đã lộ kết quả · 4 đối số sai, không tới được DB.

```bash
Live__Fake__Allowed=true dotnet Platform.Worker.dll live-fake-round 323 --result chicken-chicken-crab --bet-seconds 30 --reveal-after 5
```

`--by` / `--note` của `tables-void` được ghi trên chính dòng ván (`voided_by`, `void_note`; lý do 5) — chỉ lần huỷ bằng tay
ghi được, và không gì sửa được sau đó. `worker` còn tự chạy **bộ gỡ ván còn ngờ** mỗi 15 s (bên cạnh lượt của từng host; hai
lượt cùng lúc là an toàn: mỗi ván huỷ dưới khoá của chính nó, trạng thái đổi trên dòng ván đúng một lần). **Đối soát** (`reconcile`) kiểm tiền
bàn bài ở mỗi lượt: ví bàn = đúng tiền giữ của các ván đang chơi / cách ly; mỗi giao dịch của ván ghi đúng từng ghế như dòng
ván nói; dòng ván cộng lại đúng; mỗi ván đúng các giao dịch của nó; phế đã lấy = phế đang chờ gom + phế đã gom; không ván cách
ly; không ván còn ngờ quá 90 s. Mỗi vi phạm là một dòng Error mang mã ván (hoặc mã người chơi / mã giao dịch).

## 17. Tạo tài khoản (provision — khi đăng ký công khai đang đóng)

Sandbox riêng của chủ dự án đóng đăng ký công khai (`Identity__RegistrationOpen=false`, `deploy/compose.yml`). Muốn tạo tài
khoản mới thì dùng lệnh `create-account` của `worker`: nó đi **đúng đường đăng ký** (`IIdentityService.SignUpAsync`) — tạo
người chơi + hai ví + **grant xu qua sổ cái** trong một giao dịch, với grant tuỳ chọn. KHÔNG nhét số dư bằng tay. Lệnh không
đi qua endpoint đăng ký nên chạy được cả khi đăng ký đang đóng.

```bash
docker exec platform-worker-1 dotnet Platform.Worker.dll create-account <username> <password> <displayName> <grant>
```

- `<username>`: 6–20 chữ thường + số (tự viết thường, không dấu). `<displayName>`: 6–15 chữ thường + số, **khác** username.
- `<password>`: 6–30 ký tự ASCII in được, có ít nhất một chữ và một số, không khoảng trắng.
- `<grant>`: số xu cấp ban đầu, từ 1 tới 1.000.000.000, mint từ `coin_issuance` qua sổ cái (một giao dịch `coin_issue`).
- In **một dòng JSON** ra stdout (không mật khẩu, không token): `{"ok":true,"playerId":…,"username":…,"displayName":…,"grant":…}`.
  Mã thoát **0** = xong, **1** = không tạo được (tên hoặc nick đã tồn tại…), **2** = sai tham số.
- Tài khoản tạo xong đăng nhập được từ **mọi thiết bị** (không khoá IP).
- 🔴 **Khi đăng ký công khai đang ĐÓNG:** lệnh **luôn** từ chối (mã **2**) trừ khi thêm `--owner-account` ở cuối. Lúc đăng ký
  đóng thì **chỉnh cầu (set-result)** bật — và **hũ** cũng bật nếu có game bật hũ (mục 20) — cả hai dựa trên tiền đề "đăng ký
  đóng ⇒ mọi tài khoản kind 1 là của chủ dự án" (chỉnh cầu lái kết quả, một con đường chỉ chủ mới được thấy). Chỉ thêm cờ khi
  tài khoản đúng là của chính chủ dự án. (Đăng ký mở: không cần cờ.)

**Tạo bot Tài Xỉu** — bot là người chơi `kind = 2` (nhãn bot tường minh; trang admin badge theo `kind`), ví + vốn qua sổ cái,
có phiên đăng nhập nội bộ, **ngoài cây giới thiệu**. Lệnh **bảo đảm có ít nhất `<total>` bot** (đếm bot đang có, chỉ tạo phần
thiếu) nên chạy lại an toàn:

```bash
docker exec platform-worker-1 dotnet Platform.Worker.dll create-bots <total> <starting-balance>
docker exec platform-worker-1 dotnet Platform.Worker.dll create-bots <total> <least> <most>
```

- `<total>`: số bot muốn có (1..10000). `<starting-balance>`: vốn mỗi bot (1..1.000.000.000, mint từ `coin_issuance`).
- **Dạng ba số (kho bot game bài, 2026-10-28):** vốn MỖI bot rút riêng trong `[<least>; <most>]`, đều theo log, tròn nghìn, bằng RNG
  mật mã (`BotGrants.Spread`) — để không bàn nào hiện ba bot cùng một số tròn (`docs/THIET-KE-BOT-GAME-BAI.md` §4.4). Kho đã chốt:
  `create-bots 300 20000000 500000000`. Vẫn một giao dịch sổ cái mỗi bot (khoá `signup:<id>`, mức cấp nằm trong intent).
- Tên bot sinh tự động **giống người thật** (`BotNames`, hiệu chỉnh theo thống kê 722 người chơi thật của hệ cũ — chỉ số tổng hợp,
  không chép tên nào): độ dài 6–15, ~57% không có số đuôi, số đuôi theo thói quen thật (năm sinh, số đẹp, lặp, dãy…), trộn tên
  riêng / họ tên / biệt danh / từ lóng / chất cờ bạc. Trùng tên thì đổi như người thật đổi (thêm số, nhân chữ, thêm `vn`…).
- In **một dòng JSON**: `{"target":…,"existingBefore":…,"created":…,"failed":…,"totalNow":…,"least":…,"most":…,"minted":…}`
  (`minted` = tổng vốn của các bot vừa tạo). Mã thoát 0 = đạt đích, 1 = có bot tạo hụt, 2 = sai tham số.

### Đổi tên bot (một lần, trước khai trương — chủ dự án duyệt 2026-10-13)

Bot tạo trước 2026-10-13 mang tên một khuôn (2 âm tiết + 2–3 số ngẫu nhiên). Đổi tên TOÀN BỘ bot sang tên kiểu người thật:

```bash
docker exec platform-worker-1 dotnet Platform.Worker.dll rename-bots all
```

- Chỉ đổi bot (`kind = 2`): DB chỉ cho đổi tên qua hàm `identity.rename_bot` (V017), hàm này bỏ qua mọi người chơi không
  phải bot — tên người thật không bao giờ bị đổi. Chạy lại = đổi tên lần nữa (vì thế phải gõ rõ `all`).
- In **một dòng JSON**: `{"bots":…,"renamed":…,"failed":…,"sample":[10 tên mới]}`. Mã thoát 0 = đổi hết, 1 = có bot giữ tên cũ,
  2 = sai tham số / không chạy được. Không chuyển tiền.
- Tên mới hiện ở chat/chi tiết phiên Tài Xỉu ngay (tên đọc lúc truy vấn, không lưu kèm); ghế Sicbo trong ≤ 5 phút
  (Sicbo đọc lại danh sách bot mỗi 5 phút); bảng xếp hạng ngày trong ≤ 60 giây.

### Bật/tắt bot cược Tài Xỉu (P7a)

> Từ P7c (2026-10-13): cờ dưới đây chỉ là **quyền chạy bot trên host**; bot có cược hay không, bao nhiêu người, bao
> nhiêu tiền là của bảng `game.crowd_settings` (mục "Đám đông Tài Xỉu").
>
> Từ bước 4 Tài Xỉu toàn ảo (chủ dự án 2026-10-16: bot có ví chỉ dùng cho game bài): bot mặt Tài Xỉu **TẮT**, ghi thẳng trong
> `deploy/compose.yml` — `TaiXiu__Bots__Enabled: "false"`, `TaiXiu__Bots__ChatEnabled: "true"`. Dòng `TAIXIU_BOTS_*` trong `.env`
> không còn tác dụng. Đám đông nhận hết số tên của phòng, tên đám đông chat thay bot mặt (`TaiXiuCrowdChatter`).

Bot mặt (`kind = 2`) chạy khi `TaiXiu__Bots__Enabled` = `"true"` trong `deploy/compose.yml` (ghi thẳng, không qua `.env`) và
`Bots__ActiveGames` có `100`. Trình tự bật lại (sau khi đã `create-bots` để có sẵn đàn bot):

1. Một commit đổi `TaiXiu__Bots__Enabled` thành `"true"`, CI đạt, deploy. Bot mặt chat theo `TaiXiu__Bots__ChatEnabled`; bot mặt
   bật thì tên đám đông thôi chat, đám đông nhường bot mặt 5% số tên.
2. Chỉ host đang GIỮ lease mới cược; xem log gamehost "Tài Xỉu bots: round #… drew … bettor(s)" và `… topped up … bot(s)` (tự bù ví).
3. Đối soát sổ cái `Σ=0` sau vài phiên (xu bot thắng/thua là xu ảo, phế 2% về nhà, mọi đồng truy được).

Tắt: đặt lại `"false"` + deploy. Bot = `identity.player.kind=2`, có trên bảng xếp hạng như người thật.

### Đám đông Tài Xỉu (P7c — chủ dự án duyệt 2026-10-13)

Thiết kế: `docs/THIET-KE-P7C.md`. Hai **quỹ đám đông** của một game (mỗi cửa một quỹ, người chơi `kind = 3`) cược **tiền thật**
từng cục qua bộ ghi cược như mọi người chơi; mỗi cục hiện ra thành nhiều phần cược nhỏ mang tên các **danh tính đám đông**
(`kind = 3`, chỉ là một cái tên: không ví, không tiền, không đăng nhập). Mọi đồng hiện trên bàn là tiền thật trong ký quỹ của
ván; sổ cái khớp từng đồng. `kind = 3` không bao giờ là bot của director, không bị `rename-bots` đổi tên, không lên bảng xếp
hạng. Đám đông **TẮT mặc định** (`enabled = false`). Trình tự:

1. Tạo danh tính — chỉ tạo phần thiếu, chạy lại an toàn, không chuyển tiền:

```bash
docker exec platform-worker-1 dotnet Platform.Worker.dll create-crowd <total>
```

- `<total>`: 1..50000, nên ≥ 2 × `peak_bettors` (đủ tên để một ván không lặp tên). Tên sinh như tên bot (`BotNames`), trùng thì đổi
  như người thật đổi.
- In **một dòng JSON**: `{"target":…,"existingBefore":…,"created":…,"failed":…,"totalNow":…}`. Mã thoát 0 = đạt đích, 1 = có
  danh tính tạo hụt, 2 = sai tham số.

2. Tạo hai quỹ của game (Tài Xỉu = `100`) — cửa đã có quỹ thì giữ nguyên:

```bash
docker exec platform-worker-1 dotnet Platform.Worker.dll create-crowd-pools <game-id> <starting-balance>
```

- Mỗi cửa (1 Tài, 2 Xỉu) một quỹ, vốn đầu `<starting-balance>` (1..1.000.000.000, mint từ `coin_issuance` như vốn bot); quỹ được
  bù tự động khi cần, như bù ví bot.
- In **một dòng JSON**: `{"game":…,"startingBalance":…,"pools":[{"side":1,"playerId":…,"created":true},…],"failed":0}`. Mã
  thoát 0 = đủ hai quỹ, 1 = có cửa chưa có quỹ (stderr nói vì sao), 2 = sai tham số, 3 = game không có đám đông.

3. Xem và chỉnh cài đặt. **Mọi nút vặn của MỌI bot Tài Xỉu — đám đông lẫn bot mặt (`kind = 2`) — nằm trong bảng
`game.crowd_settings`** (một dòng mỗi game; chủ dự án 2026-10-13: "chỉnh gì thì áp dụng hết"); cả hai bộ điều khiển đọc lại bảng
**mỗi ván** — đổi xong có hiệu lực từ ván sau, không deploy, không khởi động lại. `peak_bettors` là tổng người của phòng (bot mặt 5%,
đám đông phần còn lại), `peak_stake` là mức tiền chung (bot thường cược bằng trung bình một tên đám đông, khá ×3, cá mập ×10),
`enabled = false` tắt cả hai. Trang admin sau này đọc/ghi đúng bảng này, cùng giới hạn.

```bash
docker exec platform-worker-1 dotnet Platform.Worker.dll crowd-settings show <game-id>
docker exec platform-worker-1 dotnet Platform.Worker.dll crowd-settings set <game-id> <setting> <value> --by <tên>
```

| Cài đặt | Nghĩa | Tài Xỉu lúc đầu | DB cho phép |
|---|---|---|---|
| `enabled` | bật / tắt đám đông của game | `false` | `true` / `false` |
| `peak_bettors` | số tên đám đông một ván hiện ra ở giờ cao điểm, hai cửa cộng lại | `2500` | 0..20.000 |
| `peak_stake` | tiền cược nền của MỖI quỹ một ván, giờ cao điểm | `1000000000` | 0..100 tỷ |
| `hourly_percent` | 24 số theo giờ VN 0..23: phần trăm của cao điểm | `62,52,42,33,29,28,30,37,45,53,60,65,68,68,70,73,77,82,88,94,98,100,100,82` | đúng 24 số, mỗi số 0..100 |
| `jitter_percent` | dao động ± của mỗi ván quanh mức của giờ đó | `8` | 0..50 |
| `chunk_ms` | mỗi quỹ cược một cục mỗi chừng này mili giây | `2500` | 500..10.000 |
| `share_max` | phần cược lớn nhất một tên đám đông được hiện (cược to hơn là việc của bot mặt) | `10000000` | 10.000..1 tỷ |
| `counter_cap` | **trần thua một ván**: tiền quỹ Tài và quỹ Xỉu không bao giờ chênh nhau quá số này | `5000000000` | 0..100 tỷ |
| `counter_step_max` | một cục "cân kèo" thêm tối đa chừng này | `500000000` | 0..100 tỷ |
| `counter_percent` | một cục cân kèo bù tối đa chừng này phần trăm độ lệch của người chơi | `40` | 0..100 |
| `counter_quiet_ms` | thôi cân kèo trong chừng này mili giây cuối giờ cược (khách đổ tiền phút chót thì cân cửa hoàn lại, máy không đỡ ngay) | `3000` | 0..60.000 |

- `show` và `set` in giá trị **đúng dạng `set` nhận** (chép → sửa → `set`). Dòng JSON của `set`:
  `{"game":…,"changed":…,"before":…,"after":…,"settings":{…}}` — `changed_by`/`changed_at` ghi ai đổi, lúc nào.
- Mã thoát 0 = xong, 3 = game không có đám đông, 4 = sai tham số / tên cài đặt lạ / sai kiểu / **vượt giới hạn** (không đổi gì)
  / không tới được DB.
- Bật lần đầu ở mức thấp rồi tăng dần, ví dụ: `set 100 peak_bettors 200 --by <tên>`, `set 100 peak_stake 100000000 --by <tên>`,
  `set 100 enabled true --by <tên>`; sau giờ đầu xem `reconcile` + `bot-report` rồi mới nâng.

Khi bật, bộ điều khiển đám đông (`TaiXiuCrowdDirector`) chạy trên host **đang giữ quyền lái** Tài Xỉu; host kia không làm gì.
Mỗi ván: đọc cài đặt; mỗi cửa ~`chunk_ms` một nhịp, dồn về cuối, nhịp cuối 1–2 s trước giờ đóng; mỗi nhịp ghi bản chia vào
`game.crowd_chunk` TRƯỚC rồi mới đặt lệnh thật qua bộ ghi cược. Cửa nhẹ được "cân kèo" từ từ (`counter_percent`, tối đa
`counter_step_max` mỗi nhịp, im trong `counter_quiet_ms` cuối). **Trần thua** (`counter_cap`) chốt trong DB: nhịp nào làm hai quỹ
chênh quá trần — tính cả nhịp đang bay — bị từ chối, không ghi. Quỹ được bù mỗi phút khi đám đông bật: sàn = `peak_stake` × (100 +
`jitter_percent`)% + `counter_cap`, bù tới 2 × sàn (mặc định ~12,16 tỷ mỗi quỹ). Log gamehost: `Tài Xỉu crowd: …` (cảnh báo khi
có nhịp bị từ chối / không rõ; `topped up` khi bù quỹ). `counter_cap = 0` nghĩa là hai quỹ không bao giờ được chênh — gần như tắt
đám đông.

Người chơi thấy: `tU` (số người mỗi cửa) = vị thế thật, quỹ được **thay** bằng số tên đám đông khác nhau của các nhịp đã vào; bảng
"Thống kê" (`1007`) nở mỗi nhịp đã vào thành các lệnh con đứng tên danh tính (tiền hoàn chia từ lệnh con cuối ngược lên) — tên quỹ
không bao giờ hiện; số tên khác nhau mỗi cửa trong `1007` = `tU` cuối ván. Nhịp không khớp lệnh của nó (hay lệnh quỹ không có nhịp)
⇒ `1007` của ván đó trả "phiên chưa kết thúc", log Critical `the crowd cannot be shown as stored`, và `reconcile` báo
`CrowdShownAsItBet` (kiểm vận hành: không chặn nén sổ cái; tiền của ván vẫn do các kiểm Tài Xỉu soát như mọi lệnh) — cần người xem.

### Tài Xỉu toàn ảo — đại gia ảo, top từ lệnh thật, đám đông chat (P7d, chủ dự án duyệt 2026-10-16)

Thiết kế: `docs/THIET-KE-BOT-CHUNG.md` §3.2. Tóm tắt cho người vận hành:

- **Tên đại gia:** 1% tên đám đông (`CrowdSplit.IsBigName`, cố định theo id, ~150/15.000). Chỉ hiện trong lượt vào của Tài Xỉu —
  không bao giờ trong lệnh con thường, không ở game nào khác (`CrowdNames` loại họ).
- **Lượt vào đại gia:** một nhịp quỹ riêng, MỘT lệnh con đứng tên một tên đại gia đang có mặt, tiền quỹ thật, đi đúng đường
  `WriteChunkAsync` (khoá + trần `counter_cap`; vượt trần thì BỎ lượt, không thu nhỏ). Dòng `game.crowd_chunk` có `big = true`.
- **Top ngày:** người thật + tên đại gia, xếp chung theo tiền. Lãi của đại gia đọc từ lượt vào của các ván ĐÃ quyết toán, tính bằng
  `CrowdDisplay.ShareNet` — đúng con số 1007 hiện (test: top(tên) = Σ dòng 1007 của tên đó, khớp từng xu).
- **Chat:** khi bot mặt tắt (`TaiXiu__Bots__Enabled` "false") mà chat bật (`TaiXiu__Bots__ChatEnabled` "true"), tên đám đông có mặt
  nói thay bot mặt (cùng ngân sách 20 dòng/phút), đại gia gọi cửa ~30% lượt vào. Bot mặt bật thì như cũ.

**Thông số** (`crowd-settings`, đọc lại mỗi ván, có CHECK trong DB — V026):

| Khoá | Mặc định | Giới hạn | Nghĩa |
|---|---|---|---|
| `big_entries_peak` | 0 = TẮT | 0–20 | số lượt vào mỗi ván lúc đỉnh, hai cửa cộng lại (Poisson × phần trăm của giờ) |
| `big_stake_mean` | 100.000.000 | 50 tr–500 tr | tiền trung bình một lượt |
| `big_stake_max` | 500.000.000 | ≥ mean, ≤ 500 tr | tiền tối đa một lượt |

- 🔴 KHÔNG đổi `counter_cap`, `counter_step_max` hay `big_stake_max` cùng lần với thông số khác (lead).
- 🔴 Bật lượt vào CHỈ khi Sicbo đã lấy người đua Vinh danh qua `CrowdNames` (server-a2 báo), và ngay sau 00:00 VN (đầu ngày nghiệp
  vụ: nhịp thường cũ có thể chứa tên đại gia).

```bash
docker exec platform-worker-1 dotnet Platform.Worker.dll crowd-settings set 100 big_entries_peak 3 --by "<tên>: <quyết định>"
docker exec platform-worker-1 dotnet Platform.Worker.dll crowd-settings show 100
# Lượt vào của các ván gần nhất:
docker exec -i platform-postgres-1 psql -U platform_owner -d platform -c "SELECT round_id, count(*) FROM game.crowd_chunk WHERE big GROUP BY 1 ORDER BY 1 DESC LIMIT 10"
```

**Đo quỹ có đỡ đủ cửa không (`probe-taixiu`, lead đòi ở bước 3 và 4):**
- Là một người chơi thử, đặt bộ lệnh cố định lúc 15/5/2 s trước khi đóng cược.
- Mặc định 1/10/70 tr, 3 vòng mỗi mốc ⇒ 27 lệnh, ~30 phút.
- Mỗi lệnh vào cửa đang NẶNG hơn; ghi phần khớp = (tiền − hoàn) ÷ tiền.
- Mốc 2 s theo đồng hồ client có thể rơi 1–2 s trước đóng thật, sát vùng im 1,5 s.

```bash
# Trên VPS, trong checkout của commit đang chạy:
sha=$(git rev-parse HEAD)
docker build --target loadgen --build-arg GIT_SHA=$sha -t platform/loadgen:$sha backend
docker run --rm platform/loadgen:$sha probe-taixiu --dry-run true            # chỉ in lịch

# Tài khoản thử: tên e2e + 9 chữ số, ĐÁNH DẤU trước lệnh đầu tiên; khoản tặng 1 tỷ đủ cho cả khi thua trọn 729 tr.
docker exec platform-worker-1 dotnet Platform.Worker.dll create-account e2e<9 số> '<mật khẩu>' <tên hiển thị> 1000000000
docker exec platform-worker-1 dotnet Platform.Worker.dll e2e-mark-test-account e2e<9 số>

mkdir -p ~/probe && chmod 700 ~/probe
read -rs -p 'password: ' pw; printf '%s\n' "$pw" > ~/probe/password; unset pw; chmod 600 ~/probe/password
docker run --rm --init --user "$(id -u):$(id -g)" -v "$HOME/probe:/data" platform/loadgen:$sha probe-taixiu --origin https://varder4.online --username e2e<9 số> --password-file /data/password --report /data/probe-bots-on.json
```

- Báo cáo JSON: từng lệnh (`matched`, `refund`, tổng hai cửa lúc đặt…) và từng mốc (`meanMatched`, `minMatched`, …).
- Đạt bước 4 = phần khớp khi bot mặt TẮT không tệ hơn khi bật, trong nhiễu.
- Probe không tự kết nối lại: đổi màu hay deploy giữa chừng thì thoát mã 1.
- Lỗi TLS ⇒ đưa chứng chỉ gốc bằng `--ca`.
- Đăng nhập probe đá phiên khác của chính tài khoản đó.

**Xem bàn ảo như một người xem (`deploy/scripts/virtual-seats.mjs`, server-17 2026-10-16):** chạy sau mỗi lần ship đụng tên đám
đông (`CrowdNames`, dòng `Crowd__Uses__*`, bàn ảo một game).
- Cùng tài khoản thử của probe. Vào từng bàn — Bầu Cua và bốn phòng Xóc Đĩa qua socket Dual (vào 1950, đọc khung 202), Sicbo qua
  REST `getTablePlayers` — rồi thoát, KHÔNG cược.
- In mỗi bàn một dòng `game ⇥ số người ⇥ uid,…` (cả chính tài khoản thử). Bàn không đọc được thì `ERROR` thay số người.
- Chạy trong ảnh Playwright có sẵn trên VPS (Node có WebSocket).

```bash
docker run --rm --user "$(id -u):$(id -g)" -v "$HOME/probe:/data:ro" \
  -v /opt/platform/deploy/scripts/virtual-seats.mjs:/virtual-seats.mjs:ro \
  mcr.microsoft.com/playwright:v1.63.0-noble node /virtual-seats.mjs > /tmp/seats.txt
# Tra loại từng người. Đạt = toàn kind 3; 0 quỹ, 0 tài khoản thử (trừ chính tài khoản probe), 0 kind 2.
while IFS=$(printf '\t') read -r game count ids; do
  case "$count" in ""|*[!0-9]*) echo "$game $count $ids"; continue;; esac
  echo "--- $game ($count)"
  docker exec platform-postgres-1 psql -U platform_owner -d platform -A -t -c "SELECT p.kind, p.is_test_account, (cp.player_id IS NOT NULL) AS pool, count(*) FROM identity.player p LEFT JOIN game.crowd_pool cp ON cp.player_id = p.id WHERE p.id IN ($ids) GROUP BY 1, 2, 3" </dev/null
done < /tmp/seats.txt; rm -f /tmp/seats.txt
```

- 🔴 `docker exec` trong vòng `while read` KHÔNG kèm `-i`, và nhận `</dev/null`. Có `-i` thì nó nuốt stdin: chỉ bàn đầu được tra.
- Mật khẩu chỉ ở VPS (`~/probe/password`, 600). Đăng nhập đá phiên khác của tài khoản này ⇒ đừng chạy khi probe đang chạy.
- Đo 16/10 sau `6ebce2c`:
  - Bầu Cua 92–110 người, toàn kind 3;
  - Xóc Đĩa mỗi phòng 14 kind 3 (danh sách tối đa 15, tính cả người xem);
  - Sicbo 82 kind 3.

**Top Tài Xỉu khớp 1007 (`deploy/scripts/sum1007.mjs`, server-17 2026-10-17):** mỗi con số trên top phải có lệnh thật đứng sau
(điều kiện của Tài Xỉu toàn ảo).
- Cùng tài khoản thử. Đọc top ngày như client, rồi với mỗi tên đại gia trên top: gửi 1007 ("Thống kê") cho từng ván tên đó có lượt
  vào đã quyết toán hôm nay, cộng các dòng của tên như client — thắng: khớp − ⌊khớp × rake_bp ÷ 10.000⌋; thua: −khớp.
- In mỗi tên một dòng (số trên top, tổng 1007, `EQUAL`/`DIFFERENT`), rồi số tên khớp. Đạt = mọi tên `EQUAL`.

```bash
docker exec -i platform-postgres-1 psql -U platform_owner -d platform -A -t -q \
  < /opt/platform/deploy/scripts/sum1007-rounds.sql > ~/probe/rounds.json
docker run --rm --user "$(id -u):$(id -g)" -v "$HOME/probe:/data:ro" \
  -v /opt/platform/deploy/scripts/sum1007.mjs:/sum1007.mjs:ro \
  mcr.microsoft.com/playwright:v1.63.0-noble node /sum1007.mjs
```

- 🔴 1007 có ngân sách truy vấn (5 lần, rồi mỗi 250 ms một lần); hỏi vượt ngân sách thì bị trả `{ended:false}`, y như ván chưa
  kết thúc. Script hỏi cách nhau 300 ms, gặp `{ended:false}` thì hỏi lại sau 1 giây, tối đa 3 lần.
- Không đặt cược, không in thông tin đăng nhập (cùng hàm `redact` với `virtual-seats.mjs`). Đừng chạy khi probe hay virtual-seats
  đang chạy (đăng nhập đá phiên khác).
- Đo 17/10 12:00 VN (prod `18f3faf`): top ngày toàn tên đại gia, 10/10 `EQUAL`, 79 ván, mỗi tên một dòng mỗi ván; 0 tên đại gia
  trong phần chia thường.

**Trình tự (THIET-KE-BOT-CHUNG §3.2):** (2) ship với lượt vào TẮT → (3) bật lượt vào khi bot mặt vẫn chạy: snapshot `bot-report`
NGAY TRƯỚC + 1 giờ sau, chạy probe, `reconcile` → (4) tắt bot mặt bằng literal compose `TaiXiu__Bots__Enabled: "false"` và
`TaiXiu__Bots__ChatEnabled: "true"` (đám đông nhận 100% tên, tên đám đông chat), chạy lại ĐÚNG probe, snapshot, `reconcile`.

### Giữ đăng nhập bot (worker) và chia tên đám đông giữa các game (2026-10-16)

**Giữ đăng nhập cả kho bot — `BotLoginKeeper`, chạy trong WORKER** (một container, không chia màu):
- Chạy ngay khi worker khởi động, rồi 30 phút một lần.
- Lấy mọi bot `kind = 2` có login chưa thu hồi, gọi `identity.keep_bot_logins` (V018). Kho ví đang ngủ cũng được giữ, chờ game bài.
- Log mỗi lượt: `Bot logins: kept {Count} login(s)`.
- Gamehost KHÔNG còn làm việc này; trước đây bot Tài Xỉu tắt thì đăng nhập bot hết hạn sau ≤ 30 ngày. Worker phải lên cùng lần với
  gamehost.
- Đăng nhập của hai quỹ đám đông vẫn do bộ điều khiển đám đông Tài Xỉu giữ.

**Chia tên đám đông (`kind = 3`) giữa các game — `CrowdNames`** (`docs/THIET-KE-BOT-CHUNG.md` §2.2; chủ dự án chốt câu 3):
- TẮT khi không có dòng `Crowd__Uses__*`: mọi game dùng tên như trước.
- Mỗi game có ghế thêm dòng của mình vào `deploy/compose.yml` trong CÙNG lần ship của game đó, ví dụ Bầu Cua:

```yaml
Crowd__Reserve: "15000"                      # PHẢI bằng số tên kind 3 thật (đích của create-crowd); prod 15.000
Crowd__Uses__16__Seats__Size: "14"           # ứng viên ghế: trung bình 14 tên mọi giờ
Crowd__Uses__16__Seats__StayMinutes: "14"    # mỗi tên ngồi 14 phút trong lượt 20 phút của nó
Crowd__Uses__16__Guests__Size: "90"          # khách đứng lúc ĐỈNH; thực tế = Size × độ đầy phòng (BotAudience.Fullness)
Crowd__Uses__16__Guests__StayMinutes: "6.4"
Crowd__Uses__16__Racers__Size: "20"          # người đua Vinh danh trong một ngày nghiệp vụ
```

- Luật:
  - Tại mọi thời điểm, một tên chỉ ở MỘT chỗ: ghế, khách hoặc tự do.
  - Người đua của ngày không ngồi ghế, không làm khách, không tự do. Người đua của các game khác nhau được trùng.
  - Đám đông Tài Xỉu chỉ lấy tên tự do lúc ván mở.
  - Mỗi chỗ rút tên riêng (THIET-KE-BOT-CHUNG §2.1); trùng thì chỗ đứng trước thắng (gid nhỏ, ghế trước khách). Đổi một chỗ không đụng
    tên của chỗ đứng trước nó; chỗ đứng sau chỉ đổi cỡ phần đã đổi. Game gid nhỏ hơn ra sau thì lúc ship mọi chỗ sau nó đổi ≈ phần
    của nó, một lần.
- Kiểm lúc khởi động — sai thì host KHÔNG khởi động:
  - mỗi Size trong khoảng 0..Reserve; StayMinutes 1..20;
  - khoá lạ bị từ chối;
  - game khai khách phải có đường cong khán giả;
  - tổng tỉ lệ ghế + khách ≤ D, với tỉ lệ = Size × 20 ÷ Stay ÷ (Reserve × 0,99) và D = phần tên không đua top nào hôm nay
    (Π(1 − người đua ÷ (Reserve × 0,99)) qua các game; prod ≈ 0,989). 0,99 vì 1% tên đại gia (P7d) chỉ thuộc Tài Xỉu; chia cho D
    vì người đua không ngồi ghế, không làm khách — nhờ hai phép chia đó mỗi chỗ hiện đúng Size.
- Số tên thật khác Reserve thì mọi cỡ co giãn theo tỉ lệ: đặt Reserve 15.000 mà chỉ có 6.000 tên thì khách chỉ còn 40% Size.

### Top Tài Xỉu (bảng xếp hạng — chủ dự án chốt 2026-10-13)

- **Top NGÀY:** lãi ròng của mỗi người chơi trong ngày nghiệp vụ (từ 00:00 giờ VN, tự về 0 lúc 0h), chỉ người có lãi, 10 người.
  Client chỉ có một bảng 10 dòng (`fetch-mini-game-ranking`).
- **Cập nhật:** server đọc lại tối đa **mỗi 10 giây** (`MiniGameRanking.Freshness`; trước 2026-10-13 là 60 giây); client tải khi
  người chơi mở bảng — mở lại là thấy số mới.
- **Ai lên top:** người thật và bot mặt (`kind = 2`); đám đông (`kind = 3`) KHÔNG bao giờ lên (không có ví, chỉ là tên).
- **Đại gia đua top:** bot mặt Tài Xỉu cược theo hạng × trung bình một tên đám đông (`CrowdPlan.MeanShare`): thường ×1, khá ×10,
  **cá mập ×100** (~50 triệu/lệnh, trần ~200 triệu, ở `peak_stake` 750 triệu) ⇒ top 1 cỡ 1–3 tỷ/ngày, đổi chỗ theo từng ván. Ví
  theo hạng: bù khi dưới 2× trần lên 10× trần (cá mập ~2 tỷ, khá ~200 triệu; thường giữ `TaiXiu:Bots:RefillFloor/RefillTo`).
  Muốn top lớn/nhỏ hơn: đổi `peak_stake` (kéo cả đám đông theo).

### Báo cáo P&L bot (P7a.4)

Xem lãi/lỗ của bot (chỉ đọc, không chuyển tiền) để đối soát và liếc nhanh:

```bash
docker exec platform-worker-1 dotnet Platform.Worker.dll bot-report
```

In **một JSON** (thụt dòng): `bots` (tổng / đang có phiên), `coins.issuedToBots` (xu đã cấp cho bot = grant + bù ví),
`coins.heldByBots` (số dư bot đang giữ), `coins.netBotLoss` (= issued − held: xu bot đã bỏ vào nhà/phế + người thắng khác;
dương là bot đang nuôi hệ, có thể âm ngắn hạn), `turnover` (tổng cược bot ở MỌI game, trọn đời — thống kê đã kết + ván từ mốc,
P7b — trừ phần ván huỷ và phần cân cửa hoàn lại), `booksBalanced` (cả sổ Σ=0 — chốt
chính thức vẫn là lệnh `reconcile`), và `topByTurnover` (5 bot cược nhiều nhất, kèm giữ/net — thấy "cá mập"). Mã thoát 0;
2 nếu không chạy được (không phải container worker).

### Doanh thu thật: chỉ phế của người chơi thật (lead 2026-10-16)

🔴 Số dư `house_rake`, hay tổng `report.player_day.rake` của MỌI người, **không phải doanh thu**:
- Quỹ đám đông (kind 3) trả phế trên phần tiền tự khớp với nhau — sau bước 4 Tài Xỉu toàn ảo ≈ 1,2 tỷ/giờ lúc chiều (≈ 1% tiền
  cược của quỹ). Bot ví (kind 2) cũng trả phế.
- Cả hai là tiền nhà đi một vòng: `coin_issuance` → quỹ/bot → `house_rake`. Ngày 15/10: phế kind 3 = 16,56 tỷ, kind 2 = 5,01 tỷ,
  người thật = 0.

**Doanh thu thật = phế của người chơi `kind = 1` không mang dấu tài khoản thử (`identity.player.is_test_account`).** Mọi bảng hay báo
cáo doanh thu (P8, trang quản trị) loại kind 2, kind 3 và tài khoản thử; chủ dự án hỏi doanh thu thì đưa số này (THIET-KE-P7C §8.5,
Q1; THIET-KE-BOT-CHUNG §1.3).

```bash
docker exec -i platform-postgres-1 psql -U platform_owner -d platform -c "
SELECT d.business_day, sum(d.rake) AS rake_nguoi_that
  FROM report.player_day d JOIN identity.player p ON p.id = d.player_id
 WHERE p.kind = 1 AND NOT p.is_test_account
 GROUP BY 1 ORDER BY 1 DESC LIMIT 7"
```

- `report.player_day` chỉ có các ngày đã khép.
- Lãi/lỗ của quỹ trong một khoảng: KHÔNG lấy hiệu `heldByPools` giữa hai lần `bot-report`. Nó lẫn tiền quỹ đang ký quỹ ở ván mở lúc
  chụp (giờ đầu bước 4: −1,41 tỷ, trong đó ≥ 675 tr là ký quỹ). Tính từ các ván ĐÃ quyết toán trong khoảng: Σ lãi ròng mọi người = −phế.

### Ngân sách cược bot của cả hệ (P7, 2026-10-13)

Mọi game (Tài Xỉu, Sicbo, …) cược bot chung **một** ngân sách mỗi gamehost: `Bots:BetsPerSecond` (mặc định **25**/giây,
số của chủ dự án; env `Bots__BetsPerSecond`; sai giá trị ⇒ host không khởi động). Trước mỗi cược bot, director hỏi
`BotBetBudget.TryTake(gameId)`; bị từ chối thì **bỏ** cược đó (không xếp hàng — cược bot là trang trí, trễ là vô nghĩa).
Chia giữa các game theo **max-min trên số hỏi 10 giây gần nhất**: game hỏi ít hơn phần bằng nhau được đủ (×1,5 dư), phần còn
lại chia tiếp như thế; phần được cấp mà không dùng thì game khác dùng — game bận không bao giờ bóp chết game nhẹ. Đếm:
`bots.bets|<game> granted` / `skipped` trong dòng số đo của gamehost. Lúc đổi màu, hai host mỗi bên một ngân sách ⇒ tối đa
gấp đôi trong vài phút đổi màu — chấp nhận (ngân sách là cho dung lượng DB theo giờ).

### Dọn outbox (P7, 2026-10-13)

`outbox.message` là bảng lớn nhất (151 MB, 329.000 dòng sau 29 giờ bot). Tin **đã giao** (`processed_at` có giá trị) cũ hơn
`OutboxPrune:Retention` (mặc định **24 giờ**) bị `worker` xoá **mỗi giờ** (`OutboxPrune:Every`), theo lô
`OutboxPrune:BatchSize` (5.000) — mỗi lô một giao dịch ngắn. Không bao giờ xoá tin chưa giao: vai trò runtime KHÔNG có quyền
DELETE; nó chỉ gọi được hàm `outbox.prune_delivered` (V015, SECURITY DEFINER của vai trò `outbox_pruner`, chỉ xoá tin đã giao
quá hạn, hạn tối thiểu 1 giờ, lô ≤ 10.000). Không gì đọc tin đã giao (relay, monitor, đối soát chỉ đếm tin chờ). Dọn một lần
ngay (in số dòng đã xoá; mã thoát 0, 1 nếu DB lỗi, 2 nếu sai tham số):

```bash
docker exec platform-worker-1 dotnet Platform.Worker.dll outbox-prune
```

Kèm số giờ (`outbox-prune 48`) để giữ lâu hơn lần đó. Dung lượng đĩa chỉ trả lại hệ điều hành sau `VACUUM FULL` (khoá bảng) —
không cần: chỗ trống được bảng dùng lại cho tin mới.

### Dọn dữ liệu không tiền (V504, làn vòng đời dữ liệu 2026-11-25)

Thiết kế: `docs/THIET-KE-VONG-DOI-DU-LIEU.md` §5.3, §6.1. Hạn do chủ chốt 25/11.

- **Xoá gì:**
  - chat Tài Xỉu (`game.chat_message`) quá **7 ngày**. Chỉ `TaiXiuChatStore` ghi bảng này (`game_id` là tham số), nên hạn áp cho mọi game
    ghi vào nó; prod 25/11 chỉ có game 100. Chat Xóc Đĩa (`game.xocdia_chat`) và chat Lô Đề (bộ nhớ host) KHÔNG nằm trong bảng này;
  - gương ván Dealer (`game.live_round`) quá **30 ngày**, TRỪ:
    - ván còn được nhắc tới: ván ta chưa bị P7b nén (`live_bet_round`), lần nổ (`live_jackpot_pop`), lời Sunwin (`live_sunwin_pop`),
      kết quả lệch (`live_round_conflict`), khách chờ quyết nổ (`live_guest_close`);
    - 200 ván có kết quả mới nhất của mỗi game: cầu bàn đọc đúng chúng (`LiveTables.ResultsKept`);
  - nhật ký đọc trang kết quả Lô Đề (`game.lode_sheet_fetch`) quá **30 ngày**.
- **Cách:**
  - Vai trò runtime không DELETE được ba bảng này. Nó chỉ gọi hàm SECURITY DEFINER của vai trò `retention_pruner`:
    `game.prune_chat_message`, `game.prune_live_round`, `game.prune_lode_sheet_fetch`.
  - Hàm từ chối mốc nằm trong hạn và lô ngoài 1–5.000. Hỏi đếm (`--dry-run`) thì đếm bằng đúng vị từ của lần xoá.
  - Lô 5.000 dòng, mỗi lô một giao dịch (`lock_timeout` 2 s, `statement_timeout` 30 s), nghỉ 150 ms giữa hai lô.
  - Một lượt một lúc (khoá tư vấn `RETAIN01`). Một bảng lỗi chỉ dừng bảng đó; lượt vẫn dọn các bảng sau và báo `failed` (B3, 12/12).
    Lệnh huỷ hay worker dừng thì cả lượt dừng.
- **Lịch:** 05:15 giờ VN, cách lượt nén P7b (04:30). **TẮT mặc định** (`DATA_RETENTION_SCHEDULE_ENABLED`).
- **Lần đầu (lead), rồi mới bật lịch:**
  ```bash
  docker exec platform-worker-1 dotnet Platform.Worker.dll data-retention --by <tên> --dry-run
  docker exec platform-worker-1 dotnet Platform.Worker.dll data-retention --by <tên>
  ```
  - Mỗi lệnh in một dòng JSON: `outcome` (`done` · `busy` · `failed`) và từng bảng `rows`, `batches`, `failed`.
  - Mã thoát: 0 xong (hoặc đã đếm), 1 có bảng lỗi (stderr một dòng mỗi bảng; các bảng khác đã dọn), 3 lượt khác đang chạy (không làm
    gì), 4 không chạy được.
  - Số của dry-run = số lần chạy thật xoá, nếu giữa hai lần dữ liệu không đổi. Mỗi lần đọc giờ DB riêng nên dòng vừa qua hạn trong
    khoảng đó cũng đi; P7b nén ván ta thì có thêm ván Dealer được xoá.
  - Bật lịch: `DATA_RETENTION_SCHEDULE_ENABLED=true` trong `/opt/platform-env/.env`, rồi tạo lại riêng worker.
- **Đọc lại:** mỗi lượt một dòng mỗi bảng trong `report.retention_run` (dry-run hay không, mốc, số dòng, số lô, ai chạy, lỗi gì):
  `SELECT * FROM report.retention_run ORDER BY id DESC LIMIT 6;`
- **Tắt:** đặt lại `false` (hoặc bỏ dòng) và tạo lại worker. Lệnh tay vẫn chạy được.
- **Từ trang admin (B7, V560):** Hệ thống › **Tác vụ nền** › Dọn dữ liệu — chạy thử, chạy ngay (hỏi mã), tạm dừng lịch (hỏi mã), chạy
  tiếp lịch. Tạm dừng chỉ dừng lịch, không đổi `DATA_RETENTION_SCHEDULE_ENABLED`. Mục "Trang tác vụ nền" (sau mục Log qua deploy).
- **Chỗ trống:** `DELETE` không trả chỗ cho hệ điều hành; autovacuum đánh dấu để bảng dùng lại.

### Bảo trì định kỳ của VPS (`maintenance.sh`, V512, làn vòng đời dữ liệu 2026-11-26)

Thiết kế: `docs/THIET-KE-VONG-DOI-DU-LIEU.md` §7.7, §12 bước 14. Lead duyệt 26/11 (cách A).

- **Mỗi đêm, trên máy, từ checkout `/opt/platform`** (`deploy/scripts/maintenance.sh <project> [--dry-run]`):
  1. lấy khoá của stack, không chờ (`~/deploy-state/production.lock`; staging `~/staging/.lock`). Deploy, rollback, switch hay đổi client
     đang giữ ⇒ bỏ đêm đó, in `maintenance: skipped: …`, mã 1;
  2. đo thứ chỉ máy thấy: ổ chứa dữ liệu Docker (`df -B1` trên `DockerRootDir`) và `docker system df` (ảnh, lớp ghi của container,
     volume, build cache, và phần build cache BuildKit lấy lại được — số tròn 4 chữ số của chính Docker). Mỗi lệnh có hạn (`timeout`
     10–120 s). Đo không được ⇒ ghi "không đo được", không bao giờ ghi 0;
  3. xoá container **đã thoát, có nhãn `platform.scratch=1`, kết thúc quá 7 ngày** — **tối đa 10 mỗi đêm** (phần còn lại đêm sau: mỗi lần
     xoá có hạn 60 s, và khoá deploy chờ đang bị giữ), kèm volume vô danh của nó (`docker rm -v`, không bao giờ `-f`). Nhãn và trạng thái
     được đọc lại từ `docker inspect` của từng container, không chỉ tin bộ lọc của `docker ps`. **Không** đụng container không nhãn (màu
     blue/green đã dừng, giữ để đọc log; `hit-keeper`, `hit-vnc`, `b52-vnc` đang Created). **Không** xoá ảnh, **không** prune build cache
     (chủ chốt 25/11). Không liệt kê hay đọc được container có nhãn ⇒ báo cáo ghi nhóm `containers` "không đo được" (không bao giờ một
     danh sách rỗng đọc như "không có gì quá hạn");
  4. đưa MỘT JSON qua stdin cho lệnh worker `host-report`. Worker ghi `report.host_check` bằng vai runtime, qua hàm
     `report.record_host_check` (chủ hàm là vai NOLOGIN `host_reporter`, chỉ được INSERT vào bảng đó). **Script không nối DB, không đọc
     mật khẩu nào**; giờ và cỡ DB của dòng do chính DB lấy.
- **Lịch** — lead cài lúc deploy, sau khi xin chủ; crontab của user `deploy`. Đồng hồ VPS là UTC: 21:00 UTC = 04:00 VN, trước P7b 04:30.
  ```
  0 21 * * * cd /opt/platform && bash deploy/scripts/maintenance.sh platform >> /home/deploy/deploy-state/maintenance.log 2>&1
  ```
  Vài dòng mỗi đêm: không cần xoay log. **Tắt:** xoá dòng cron.
  **Từ lúc deploy V512–V513 tới lượt chạy THẬT đầu tiên**, trang "Bảo trì" đỏ "không có báo cáo máy" (`no_report`) — lượt `--dry-run`
  được liệt kê nhưng không tính. Đỏ đó là đúng; muốn hết sớm thì sau lượt thử chạy tay một lượt thật, không thì chờ cron đêm đó.
- **Chạy tay, thử trước:** `cd /opt/platform && bash deploy/scripts/maintenance.sh platform --dry-run` — không xoá gì, in `would remove
  <tên>`, vẫn ghi một dòng (`dry_run`).
- **Đọc:**
  - stdout: `maintenance: written #<id> at <giờ DB>: the database <byte> bytes; removed N container(s)[; not measured: disk, docker, containers]`;
  - mỗi cảnh báo một dòng stderr: `maintenance: ALERT <urgent|warning> <disk|disk_raw|unmeasured>: …`. Ngưỡng ổ, đã trừ phần build cache
    BuildKit lấy lại được: > 70 % cảnh báo, > 85 % gấp; **và ổ thật (tính cả cache) > 90 % gấp** — BuildKit chỉ dọn cache quanh lần build,
    nên một tuần không deploy thì ổ đầy trong khi con số đã trừ cache vẫn yên (soát đối kháng bước 14). Cùng chỗ với trang admin
    (`MaintenanceVerdict`). Prod 26/11: 79,8 % (`df` in 80 %), trừ cache 44,5 %. Cache là của containerd (`/var/lib/containerd`), cùng
    filesystem với `DockerRootDir` trên VPS này — tách ra ổ khác thì phép trừ phải đổi;
  - trong DB: `SELECT * FROM report.host_check ORDER BY id DESC LIMIT 7;` — trang admin "Bảo trì" (bước 15) đọc bảng này.
- **Mã thoát:** 0 đã ghi, có cảnh báo hay không; 1 bỏ đêm vì khoá, hoặc không ghi được (worker không chạy, DB lỗi, câu trả lời lạ).
  Không có báo cáo thì trang "Bảo trì" đỏ sau 26 h.
- **Quy ước nhãn:** container chụp hay thử một lần (`docker run`) thêm `--label platform.scratch=1`; nó tự đi sau 7 ngày kể từ lúc thoát.
  Container không nhãn thì dọn bằng tay.
- **Lệnh worker** (script gọi; gọi tay khi cần): `docker exec -i platform-worker-1 dotnet Platform.Worker.dll host-report < report.json`.
  Mã 0 đã ghi (một dòng JSON: `id`, `checked_at`, `db_bytes`, `alerts`); 4 — không ghi gì (stdin rỗng: thiếu `-i`; JSON có trường lạ hay
  thiếu trường: `refused, nothing written`; DB từ chối câu lệnh: `refused by the database, nothing written`), hoặc không có câu trả lời
  (`could not tell whether the report was written`: có thể đã ghi — đêm sau ghi dòng của nó dù thế nào).
- **Trang admin "Hệ thống › Bảo trì"** (bước 15, V513; kênh cảnh báo chủ chọn): `GET /api/admin/maintenance`, chỉ đọc bằng
  `backoffice_app`, tự làm mới mỗi phút; đọc hỏng thì huy hiệu đầu trang đỏ "Không đọc được", số của lần đọc trước còn đó nhưng **xám
  hẳn** (không bao giờ giữ màu xanh của lần đọc trước). Bản 2 (chủ 27/11: to rõ, gọn, ít chữ): 5 ô lớn — Ổ đĩa (vòng dày: ổ trừ cache;
  vòng mỏng: ổ thật), Cơ sở dữ liệu (cỡ, mức tăng mỗi ngày), Nén sổ cái (lần thật gần nhất), Đối soát, Dọn dữ liệu; ổ đĩa thành một
  thanh (ảnh, volume, build cache, cache dọn được, container, khác, còn trống) của đêm mới nhất **không phải chạy thử**; nén P7b: lần thật
  và lượt gần nhất, mốc nén, khoá nén có ai giữ không, 14 **lần nén** mới nhất (V514, mọi loại) thành cột theo thời gian chạy, màu theo
  kết cục, 6 lần mới nhất thành dòng; các đêm: đường ổ % và cỡ DB qua 14 báo cáo mới nhất (kể cả chạy thử); lượt dọn **thật** gần nhất
  của mỗi bảng; ngưỡng gập ở cuối trang. Lượt chạy thử (của `maintenance.sh`, `data-retention` hay `ledger-compact`) được liệt kê,
  **không được xét**: không làm mới đồng hồ "cũ", không che một lượt hỏng. Mọi "cũ bao lâu" tính theo đồng hồ của DB; giờ hiện theo giờ VN.
  Ngưỡng do server gửi kèm (`MaintenanceVerdict.Thresholds`): trang không giữ số riêng. Cảnh báo (`MaintenanceVerdict.OfPage`, đỏ = cần
  xử lý ngay, vàng = cần xem):
  - đỏ: không có báo cáo máy, hay báo cáo mới nhất cũ hơn **26 giờ** (cron, worker) · ổ trừ cache > 85 % · ổ thật > 90 % · nén P7b (xem
    dưới) · đối soát không chạy được, không sạch, hay không có lượt nào trong **25 phút** (`MaintenanceVerdict.ReconcileStale`, §6);
  - vàng: ổ trừ cache > 70 % · một nhóm không đo được · lần nén thật gần nhất **xong một phần** vì họ bàn bài dừng · lượt dọn một bảng hỏng,
    hay không có lượt thật nào trong 26 giờ · DB tăng > 500 MB/ngày (báo cáo mới nhất so với báo cáo **gần nhất** cách nó ít nhất 20 giờ —
    khoảng một ngày, để một đêm tăng vọt không bị chia đều cho hai tuần).
  - vàng, từ B7 (V560): lệnh ở trang Tác vụ nền chờ quá 15 phút · lệnh mất worker giữa chừng (24 giờ) · lịch tác vụ đang tạm dừng — cảnh
    báo này thay "lâu không chạy" (nén im 26 h, dọn không có lượt thật trong 26 h) của đúng tác vụ đó.
  - **Nén P7b** (V514, `docs/THIET-KE-VONG-DOI-DU-LIEU.md` §14): mỗi lần nén — lịch hay tay, kể cả đêm không có gì để nén, lần bị từ chối,
    lần hỏng — ghi một dòng `report.compaction_attempt`. Trang xét lần **thật** không bị từ chối vì khoá (lần chạy thử và lần bị từ chối vì
    một lượt khác đang giữ khoá chỉ được liệt kê). Đỏ:
    - lần đó hỏng (`failed`: loại lỗi + SQLSTATE; chi tiết ở log worker);
    - bị từ chối vì sổ không khớp;
    - xong mà sổ không sạch sau nén;
    - xong một phần vì **một loại ván dừng** (V557): đỏ ngay từ lần đầu, như trước B3 khi loại hỏng làm cả lượt ném lỗi — nhất là
      `LDG08` (chốt của lô thấy tiền không khớp dòng, sự cố tiền);
    - hai lần liền nhau xong một phần;
    - không có lần nào trong 26 giờ;
    - lượt mới nhất chưa xong mà **không phiên nào giữ khoá nén** quá 2 phút (đã chết giữa chừng; lượt sau mở lượt mới thì hết đỏ);
    - lượt chưa xong mà vẫn có phiên giữ khoá quá 1 giờ (treo).
  - Trước lần nén đầu tiên sau deploy V514, tuổi nén vẫn tính theo lượt `compaction_run` như bước 15. Kiểm sau lượt 04:30 đầu tiên (chỉ
    đọc): `SELECT ended_at, asked_by, dry_run, verdict, refusal, why, run_id FROM report.compaction_attempt ORDER BY id DESC LIMIT 5;`.
  - Thử trên máy viết code: `dotnet build` (bộ chạy dùng DLL ở `bin/Debug/net10.0`), `npm run build` trong
    `backend/src/Platform.Admin/web`, `npm ci` trong `e2e/`, rồi `node e2e/maintenance-admin-local.mjs` (DB riêng trên cụm test, migrator
    thật — mật khẩu vai phải là của fixture test vì vai là của cả cụm —, hai đêm ghi bằng `host-report` thật, Chrome mở trang thật; biến môi
    trường ở đầu tệp; mọi đường thoát tắt host và xoá DB).

### Theo dõi máy chủ (`host-sample.py`, V515, làn vòng đời dữ liệu 2026-11-27)

Thiết kế: `docs/THIET-KE-VONG-DOI-DU-LIEU.md` §15. Chủ duyệt 27/11; điều kiện của lead: khoá riêng, có hạn, không `docker stats`, chỉ tên
tiến trình, thư mục có trần.

- **Mỗi phút, trên máy, từ checkout `/opt/platform`** (`python3 deploy/scripts/host-sample.py`, user `deploy`):
  - khoá riêng `~/deploy-state/host-sample.lock`, không chờ: lượt trước chưa xong ⇒ bỏ lượt, `host-sample: skipped: …`, mã 1. Không bao
    giờ lấy `production.lock`: deploy không chờ nó;
  - đo CPU, RAM, swap, tải, mạng (card của default route), đĩa I/O, từng container (cgroup v2, đọc không cần root) và tiến trình ăn nhiều
    nhất (chỉ **tên**: không dòng lệnh, không biến môi trường, không đường dẫn); `docker ps` có hạn 10 s; cả lượt có hạn 40 s;
  - ghi `~/deploy-state/host-sample/sample-<ms>.json` (đổi tên nguyên tử), xoá tệp quá 1 giờ, tối đa 120 tệp. Ghi không được ⇒ bỏ mẫu,
    một dòng, mã 2. Thành công thì im lặng (log chỉ có chuyện bất thường);
  - script **không nối DB, không đọc mật khẩu**. Worker đọc thư mục (bind mount read-only `/host-sample`) và ghi `report.host_sample`
    qua hàm `report.record_host_sample` (vai NOLOGIN `host_sampler`). Giữ 7 ngày: lượt dọn 05:15 (họ `host_sample`).
- **Chi phí đo thật (27/11):** ~0,06 s CPU mỗi phút (~0,01 % máy 8 nhân), 30 MB RAM trong lúc chạy; một mẫu ~2,9 KB.
- **Lúc deploy V515 (lead, xin chủ trước):**
  1. `deploy.sh` (và `stage.sh`) tự `mkdir -p ~/deploy-state/host-sample` (user `deploy`) trước khi dựng stack — thư mục phải của
     `deploy`, không để Docker tạo thành của root (script sẽ không ghi được). Thư mục không phải của `deploy` hay không ghi được ⇒
     `deploy.sh` in `WARNING: … not deploy's own …` kèm lệnh sửa (`sudo chown deploy: /home/deploy/deploy-state/host-sample`) — không chặn
     deploy (trang Máy chủ đỏ vì không có mẫu);
  2. `deploy/compose.yml` đã có bind mount read-only cho worker: chỉ worker được dựng lại;
  3. cài cron (crontab của `deploy`):
     ```
     * * * * * cd /opt/platform && python3 deploy/scripts/host-sample.py >> /home/deploy/deploy-state/host-sample.log 2>&1
     ```
  4. kiểm: sau 2–3 phút, `ls ~/deploy-state/host-sample | tail -3` có tệp mới; trang **Hệ thống › Máy chủ** xanh, "Số đo lúc …" dưới
     1 phút; (chỉ đọc) `SELECT count(*), max(taken_at) FROM report.host_sample;`;
  5. trang **Bảo trì** sẽ vàng `Không có lượt dọn "Số đo máy chủ" thật nào trong 26 giờ qua` tới lượt dọn 05:15 đầu tiên (bảng mới chưa
     có gì quá 7 ngày, lượt dọn không xoá gì). Muốn hết vàng ngay: một lượt dọn thật bằng tay — `docker exec platform-worker-1 dotnet Platform.Worker.dll
     data-retention --by <tên>` (các bảng khác chỉ mất đúng phần đã quá hạn, như lượt 05:15).
- **Đo tay** (không ghi gì, không khoá): `python3 /opt/platform/deploy/scripts/host-sample.py --print`. Chạy tay không `--print` ngay
  sau lượt cron (dưới 10 giây) đo trong 1 giây, không phá lượt sau.
- **Log worker** (`Host samples: …`): tệp không phải mẫu bị bỏ (một dòng mỗi tệp); thư mục không đọc được, DB không trả lời, tệp không
  đọc được — mỗi chuyện một dòng tới khi hết; cấu hình `HostSample:*` sai ⇒ một dòng Error, chỉ việc đọc mẫu đứng yên.
- **Log script** `host-sample.log` không xoay vòng: chỉ có dòng khi bất thường (~100 byte mỗi phút nếu lỗi kéo dài) — xem khi trang đỏ.
- **Tắt:** xoá dòng cron. Trang đỏ "số đo đã cũ" sau 5 phút — đúng ý: không có số thì không được xanh. Tệp còn lại tự hết sau 1 giờ
  (lượt sau không chạy thì để đó, worker đã ghi rồi không ghi lại).
- **Trang admin "Hệ thống › Máy chủ"**: 6 ô (CPU, RAM — có vòng —, swap, tải, mạng, đĩa), diễn biến 1 giờ / 24 giờ / 7 ngày, từng dịch
  vụ (container) theo việc nó làm, tiến trình ăn nhiều nhất (theo CPU hoặc RAM). Cảnh báo đỏ/vàng và ngưỡng: §15.2 của thiết kế; ngưỡng do
  server gửi kèm (`ServerVerdict.Thresholds`). Đọc hỏng hay mẫu cũ ⇒ đỏ, số xám hẳn. Tự đọc lại mỗi nửa phút.
- **Thử trên máy viết code:** như trang Bảo trì (`node e2e/maintenance-admin-local.mjs`): chạy xong luồng Bảo trì thì bộ chạy bật worker
  thật đọc một thư mục trong artifacts, và `e2e/server-admin.mjs` thả mẫu vào đó.

### Bàn ảo Bầu Cua (gid 16, chủ dự án duyệt 2026-10-15/16)

Thiết kế: `docs/THIET-KE-BAU-CUA.md` §4.11 (hình dạng theo số đo live §11) và mẫu chung `docs/THIET-KE-BOT-CHUNG.md` §3.1 (loại 1,
nguồn ghế (b)). **Mọi khách là TÊN ẢO kind 3** (chủ dự án 16/10: bot ví chỉ cho game bài), lớp bot chia tên giữa các game
(`CrowdNames`, mỗi tên một nơi một lúc): **tên ghế** (14, mỗi tên ở ~14 phút, tiền rải đều theo log 20–200 tr) và **khách đứng**
(90 × độ đầy giờ đó theo `BotAudience` 16, mỗi tên ở ~6,4 phút, tiền theo phân vị bàn live, luôn dưới tên ghế nghèo nhất); 20 **người
đua** Vinh danh ảo mỗi ngày, không bao giờ ngồi bàn hôm đó. Đo mô phỏng (16/10, 15.000 tên): 21h ~100 người, 4h ~42, ghế đổi 0,56/ván
(Sunwin 0,62). **Tiền và cược của khách là ẢO, chỉ trong bộ nhớ gamehost**: không dòng `baucua_bet`/`baucua_round_player`, không bút
toán sổ cái. Bàn liệt kê hết người (`ruc` 0); client tự xếp 8 người GIÀU NHẤT vào ghế ở mỗi START_GAME (người thật như khách); khách
ngồi ghế không cược xuống dưới người đứng giàu nhất trong lúc cược (sau 908 người đứng thắng lớn có thể vượt ghế tới ván sau, như live).

| Khoá cấu hình (gamehost) | Đặt ở đâu (`deploy/compose.yml`) | Việc |
|---|---|---|
| `BauCua__Bots__Enabled` | viết thẳng, cạnh các dòng `Crowd__Uses__16__*` (lead) | bàn ảo |
| `Crowd__Uses__16__Seats__Size` / `__StayMinutes` | `"14"` / `"14"` | tên ghế: số tên, phút ở bàn (⇒ ~0,6 ghế đổi/ván) |
| `Crowd__Uses__16__Guests__Size` / `__StayMinutes` | `"90"` / `"6.4"` | khách đứng lúc đỉnh, phút ở bàn (~12 ván như live) |
| `Crowd__Uses__16__Racers__Size` | `"20"` | người đua Vinh danh ảo mỗi ngày |
| `Crowd__Reserve` | `"15000"` — dòng CHUNG của lớp bot (server-17), không phải của Bầu Cua | số tên kind 3 trên production |
| `BauCua__Bots__ChatEnabled` | `${BAUCUA_BOTS_CHAT_ENABLED:-true}` | bot chat thưa: trần 15 dòng/giờ cả bàn (`BauCua:Bots:ChatPerHour`, mặc định trong mã) |
| `BauCua__Bots__VirtualTopEnabled` | `${BAUCUA_VIRTUAL_TOP_ENABLED:-true}` | Vinh danh ảo |

Bầu Cua thường (gid 12, `baucua`; chủ dự án 16/10: "như Lộc Thú") dùng CHUNG mã bàn ảo + bot chat của họ Bầu Cua, khoá RIÊNG, số
của Lộc Thú, KHÔNG Vinh danh (bản thường không có); khách nói bằng "giọng" bản thường (câu ≤ 150 ký tự — ô chat của nó —, không câu
nào nhắc "Lộc Thú"). Bàn ảo 12 chỉ hiện khi công tắc 12 MỞ (có ván):

| Khoá cấu hình (gamehost) | Đặt ở đâu (`deploy/compose.yml`) | Việc |
|---|---|---|
| `BauCua__Classic__Bots__Enabled` | viết thẳng, cạnh các dòng `Crowd__Uses__12__*` | bàn ảo của 12 |
| `Crowd__Uses__12__Seats__Size` / `__StayMinutes` | `"14"` / `"14"` | tên ghế |
| `Crowd__Uses__12__Guests__Size` / `__StayMinutes` | `"90"` / `"6.4"` | khách đứng lúc đỉnh (`BotAudience` 12) |
| `BauCua__Classic__Bots__ChatEnabled` | `${BAUCUA_CLASSIC_BOTS_CHAT_ENABLED:-true}` | bot chat thưa: trần 15 dòng/giờ cả bàn |

Chat và Vinh danh chỉ chạy khi bàn ảo bật. Giá trị sai (không phải `true`/`false`, khoá lạ dưới `Crowd:Uses`, tổng phần tên vượt
`Crowd:Reserve`) ⇒ gamehost không khởi động. Bàn 12 bật mà thiếu `Crowd:Uses:12` ⇒ log Error `Bau Cua Classic's virtual table is
on and the crowd gives game 12 no name`.

- **Bật / tắt:** MỘT commit đổi `BauCua__Bots__Enabled` cùng các dòng `Crowd__Uses__16__*` (bật: `"true"` + có các dòng; tắt:
  `"false"` + bỏ các dòng — tên trả về cho đám đông Tài Xỉu), rồi deploy (thay đổi nhỏ: đường nhanh của lead). Bàn bật mà thiếu
  `Crowd:Uses:16` ⇒ log Error `Bau Cua's virtual table is on and the crowd gives game 16 no name` — bàn không có ai.
- **Kiểm sau deploy:** log gamehost KHÔNG có dòng `no name` ở trên; cờ trên container đúng (`docker exec <gamehost> printenv | grep -E
  'BauCua__|Crowd__'`); bàn có khách (202 liệt kê tên ảo); câu "không dòng nào của khách" dưới ra 0.
- 🔴 **Vinh danh ảo** (quyết định của chủ dự án, như Sicbo `d2e0c04`): số tiền bịa CHỈ có trong câu trả lời Vinh danh (1960) của Bầu
  Cua — không ở chat, thông báo, bảng khác, lịch sử, bot-report, VIP hay thứ gì được lưu; người thật giữ số thật. Trước tiền thật /
  ngày khai trương: `BAUCUA_VIRTUAL_TOP_ENABLED=false` trong `/opt/platform-env/.env` + `tools/vps.sh switch` — tắt riêng nó, bàn ảo
  vẫn chạy.
- **Kiểm "không dòng nào của khách"** — phải luôn ra 0 (một dòng của tên kind 3 ở đây là khách lọt vào DB — sự cố, tắt bàn ảo và báo;
  quỹ đám đông của Tài Xỉu không bao giờ cược Bầu Cua):
  `SELECT count(*) FROM game.baucua_bet b JOIN identity.player p ON p.id = b.player_id WHERE p.kind = 3;`
- Tên đọc lại mỗi 5 phút (kind 3, trừ quỹ đám đông và tài khoản test): tên mới tạo bằng `create-crowd` vào bàn trong ≤ 5 phút.

### Tạo tài khoản admin (P8 — panel quản trị)

Admin panel (`Platform.Admin`, origin `admin.varder4.online`) có đăng nhập RIÊNG (mật khẩu + TOTP), nối DB bằng vai `backoffice_app`. Tạo admin đầu (hoặc thêm admin) chạy TRONG container admin đang chạy — **KHÔNG** dùng `docker compose run` (nó render cả stack nên đòi mọi `${*_TAG:?}`):

```bash
printf '<password>\n' | ssh varder4-deploy "docker exec -i platform-admin-1 dotnet Platform.Admin.dll --bootstrap-admin <user> '<Tên hiển thị>'" > otpauth.txt
```

- `<user>`: 3–32 chữ thường / số / gạch dưới. Mật khẩu gõ qua **stdin** (không nằm trên dòng lệnh, không vào process list).
- stdout = dòng `otpauth://…` kèm một dòng log JSON mức Information (đo 12/12 khi tạo admin cổng). Lưu ra `otpauth.txt` rồi lấy dòng bắt
  đầu bằng `otpauth://`. Prompt và xác nhận ở stderr. Quét dòng đó vào authenticator — hiện **một lần duy nhất**.
- Admin được gán vai `superadmin` (bỏ qua mọi kiểm quyền). Đăng nhập `admin.varder4.online` bằng user + mật khẩu + mã 6 số.
- Thao tác nguy hiểm hỏi lại mã 6 số (B6): đóng/mở game, token bot, cài đặt cảnh báo vận hành, cài đặt nạp/rút và ngân hàng,
  cộng/trừ hay duyệt từ 100 tr, lịch bảo trì (đặt, huỷ, danh sách được vào — B10). Một mã mở 5 phút cho phiên đó. Mã đã dùng, kể cả lúc đăng nhập, không dùng lại được: chờ mã mới.
  Chi tiết: `THIET-KE-VONG-DOI-DU-LIEU.md` §19.
- Mọi thao tác qua admin ghi `audit.event` với người lấy từ phiên. Xem ở Hệ thống › **Nhật ký kiểm toán** (B8, chỉ superadmin): lọc
  theo người, hành động (một mã hay cả nhóm, vd. `login.`), đối tượng (vd. `player:12`), khoảng ngày giờ VN; bấm vào người, hành động
  hay đối tượng trong bảng để lọc theo nó. Chi tiết: `THIET-KE-VONG-DOI-DU-LIEU.md` §21.
- Ai làm được gì trên trang admin (B9): mỗi endpoint khai mức của nó (mọi admin hay chỉ superadmin, đọc hay ghi, có hỏi mã TOTP
  không). Bảng hiện tại và các lệnh ghi chưa hỏi mã: `THIET-KE-VONG-DOI-DU-LIEU.md` §22.3–22.4.

### Thư và tin tức (sảnh — `docs/HOP-DONG-TAI-KHOAN-SANH.md` §3)

Chủ dự án chốt (2026-10-18): thư do NGƯỜI soạn, gửi **từng người** theo tên đăng nhập, "Từ:" luôn là "Hệ thống"; không có thư
tự động. Tin tức: mọi người chơi thấy **20 tin mới nhất** chưa thu hồi (popup chỉ có 20 ô). Sau này trang admin (P8) gọi cùng
service. Chữ có dấu cách hay dấu tiếng Việt thì đặt trong nháy đơn.

```bash
docker exec platform-worker-1 dotnet Platform.Worker.dll lobby-mail <username> --by <tên người gửi> --title '<tiêu đề>' --content '<nội dung>'
docker exec platform-worker-1 dotnet Platform.Worker.dll lobby-news publish --by <tên> --title '<tiêu đề>' --content '<nội dung>' [--url <link>]
docker exec platform-worker-1 dotnet Platform.Worker.dll lobby-news list
docker exec platform-worker-1 dotnet Platform.Worker.dll lobby-news retract <id> --by <tên>
```

- Giới hạn (cột của V035, tính sau khi bỏ dấu cách hai đầu): tiêu đề 1–200 ký tự, nội dung 1–4.000, `--by` 1–100, link ≤ 500.
- Mỗi lệnh in **một dòng JSON**: `{"mail":…,"player":…,"username":…}` · `{"news":…}` · `{"news":[{"id":…,"title":…,"published_at":…}…]}`
  · `{"news":…,"retracted":true}`. Mã thoát **0** = xong, **3** = không có người chơi tên đó / không có tin đó đang hiện (không ghi
  gì), **4** = sai tham số hoặc không tới được DB.
- Không xoá được thư hay tin: người chơi xoá thư thì thư chỉ ẩn với họ; thu hồi tin thì tin ẩn với mọi người — DB giữ cả hai.
- Sảnh đang mở sáng ngay (Bước 3 phần 2): gửi thư ⇒ chấm chuông ở mọi tab của người đó; đăng tin ⇒ chấm tab Tin tức ở mọi sảnh;
  người chơi mở tab Tin tức ⇒ tab đó tắt chấm (client tự tắt) và từ đó mọi sảnh của họ nhận `na = 0`, không sáng lại (tab khác
  đang sáng giữ tới khi mở ở đó: client không tắt chấm bằng 104). Vào sảnh: chuông/chấm tới ngay sau trả lời đăng nhập (một khung
  nữa, chỉ khi có thư chưa đọc hoặc tin mới). Theo dõi: `realtime.badge.asks|dropped` > 0 ⇒ hàng đọc chuông sau đăng nhập đầy
  (chuông của sảnh đó tới với thư/tin sau); dòng "The badges of N lobby(ies) after their LogIn were not read…" ⇒ DB không đọc được
  (tối đa một dòng/phút). Thu hồi tin không tắt chấm của ai (client không tắt chấm bằng 104).

**Trang admin "Tin tức & Thư" (P8, V480, LIVE Pha 1 2026-11-23)** là cách chính để soạn/gửi — hai lệnh worker trên vẫn dùng được cho
vận hành khẩn. Trang (nhóm "Quản lý" trên admin SPA): đăng tin **ngay / hẹn giờ / lặp** (một lần, hằng ngày, hằng tuần — giờ VN), thu
hồi, xem 20 tin đang hiển thị; gửi thư **một người / danh sách tên / tất cả người chơi thật** (user + tài khoản thử; KHÔNG bot, KHÔNG
tên đám đông). Khác lệnh worker: admin **không ghi `lobby` trực tiếp** — ghi một đơn (`game.lobby_post_order`) / lịch
(`game.lobby_news_schedule`), **worker** (poll 1 s / 30 s) thực thi bằng cùng service trong một giao dịch, đúng một lần (dấu
`game.lobby_mail_delivery` cho thư tất cả; dấu `game.lobby_news_schedule_fire` cho lịch). Lịch lặp giữ MỘT bản đang hiển thị (thu hồi
bản trước khi đăng bản sau). Lỡ giờ quá ân hạn (mặc định 30 phút) ⇒ ghi "bỏ qua", không đăng dồn. Theo dõi worker: log
`Lobby post order … published/retracted/mail send done`, `News schedule … published/… skipped`. Thư/tin **tự động** (nổ hũ, bảng vàng,
chữ chạy, chào mừng, thắng lớn, kết quả nạp/rút) là Pha 2–3 của làn, **chưa làm**.

### Banner sảnh và link CSKH (V530, V531, 2026-11-27 — `docs/HOP-DONG-TAI-KHOAN-SANH.md` §5)

Trang admin **"Banner & CSKH"** (nhóm "Quản lý"). Không build client, không deploy, không lệnh worker.

**Banner.**
- Tải ảnh PNG/JPEG lên: tối đa 2 MB, nên 516 × 846, trên 500 KB thì trang cảnh báo. Banner mới vào cuối danh sách và đang **tắt**.
- Chọn lệnh bấm, Lưu, rồi bật. Tối đa 10 banner.
- Sảnh đọc danh sách ở mỗi lần đăng nhập.

**Ảnh mặc định ở màn đăng nhập.**
- Là banner **đầu tiên đang hiện**; không có thì là ô xám giữ chỗ.
- Caddy chuyển `/rs/static/sun_default_banner/*` tới **api**: đây là route của V530.
- Tệp `banner0.png` của bản phát hành client không còn được phục vụ.

**Ảnh.**
- Nằm trong DB (`game.lobby_banner`), được bản sao lưu mang theo.
- Api phục vụ dưới `/api100/gameapi/public/banner/<id>-<băm>.png|jpg`, cache trình duyệt một năm; ảnh mới thì URL mới.

**Link CSKH (thường + VIP).**
- get-bid đọc link: người chơi thấy link mới khi mở lại trang.
- Chưa đặt link thì nút chat ở sảnh tải lại trang. Đây là hành vi gốc của client, chủ đã chấp nhận.
- "VIP" là nhãn VIP (mã 7) của tài khoản, đặt ở trang Người chơi.
- get-bid không đọc được link ⇒ vẫn trả get-bid, link `""`. Dòng log: `get-bid could not read the customer-care links (…)`, tối đa một dòng/phút.

**Kiểm nhanh trên VPS.**
- `curl -sI https://<host>/rs/static/sun_default_banner/banner0.png`:
  - kỳ vọng `200`, `cache-control: no-cache`, `etag: "<sha256>"`;
  - không còn banner nào hiện ⇒ ETag `"placeholder-…"`.

### Bot Telegram xác minh SĐT (làn `account/phone-telegram`, 2026-11-24 — `docs/THIET-KE-XAC-MINH-SDT.md`)

Bot riêng của người chơi gửi mã 6 số để kích hoạt / hủy SĐT. Worker long-poll Telegram (không mở route công khai); Api tự gửi mã hủy.
Token bot **không** nằm trong `.env`: chủ dán ở trang admin, lưu bọc AES-GCM trong `identity.telegram_bot`. `.env` chỉ giữ khoá bọc.

1. **Khoá `TELEGRAM_BOT_KEY`** — lead tạo **một lần** trên VPS, ghi thẳng vào `.env`, không in ra:
   ```bash
   ssh varder4-deploy
   cd /opt/platform-env && printf 'TELEGRAM_BOT_KEY=%s\n' "$(openssl rand -hex 32)" >> .env
   ```
   - Compose đưa khoá vào **admin, api, worker** (`Telegram__BotKey`), không bao giờ vào game host (`DeployConsistencyTests` canh).
   - Thiếu khoá: tính năng đóng, host vẫn chạy; trang admin báo "chưa có khoá".
   - Deploy lại admin + api + worker để chúng nhận khoá.
2. **Bật**: chủ vào Hệ thống › **Bot Telegram** ⇒ dán token từ @BotFather ⇒ Lưu token ⇒ đợi trạng thái chuyển từ "Đang kiểm" sang
   `@tên_bot` (worker gọi `getMe`, vài giây) ⇒ bật công tắc ⇒ "Đang chạy". Api mở lệnh `getOTPCode` / `activePhone` / `deactivePhone`
   trong ≤ 10 s.
3. **Tắt nhanh**: công tắc trên trang. Không cần deploy; Api đóng trong ≤ 10 s, worker ngừng poll ở lượt kế.
4. **Xoay token** (nghi lộ, đổi bot): @BotFather `/revoke` (hoặc `/newbot` cho bot khác) ⇒ dán token mới vào trang.
   - Token cũ hết hiệu lực ngay ở Telegram; trang báo "Đang kiểm" rồi tên bot mới.
   - Đổi sang bot khác: liên kết cũ vẫn giữ, nhưng người chơi phải bấm Start ở bot mới mới nhận được mã hủy.
5. **Mất hoặc đổi khoá**: token đã lưu không mở được ⇒ worker ghi `check_error = key` ⇒ trang báo "Khoá không mở được token" ⇒ chủ dán
   lại token là xong. Không mất dữ liệu nào khác: liên kết SĐT và nhật ký không dùng khoá.
6. **Gỡ SĐT hộ người chơi** (mất Telegram; Pha 2, V491): Quản lý › **Người chơi** ⇒ bấm chip SĐT của người đó ⇒ nhập lý do ⇒ "Gỡ SĐT…" ⇒
   xác nhận.
   - Chỉ superadmin thấy số đầy đủ và nút gỡ.
   - Lý do và người gỡ nằm trong nhật ký của ngăn chi tiết; `audit.event` `player.phone.unlink` chỉ ghi số đã che.
   - Worker báo vào Telegram của chủ số ở lượt poll kế (≤ ~1 phút), không kèm lý do. Trạng thái báo hiện ngay trong nhật ký.
   - Bot đang tắt quá 1 ngày thì tin báo bỏ ("quá hạn").
7. **Số liệu hôm nay**: thẻ "Hôm nay" ở trang Bot Telegram (ngày nghiệp vụ giờ Việt Nam): mã phát / dùng / chết vì sai / không gửi được,
   số lần gắn / tự hủy / admin gỡ.

Theo dõi:
- Log worker: `Bot token version N checked: @…`, `The players' bot polls with token version N`, `Telegram update N passed over` (một update
  hỏng 3 lượt liên tiếp bị bỏ qua), `The unlink notice of phone event N waits for a later turn` (Telegram lỗi tạm thời khi báo admin gỡ).
- Log Api (get-bid): `get-bid could not read the players' Telegram bot (…, SQLSTATE …)` — tối đa 1 dòng/phút; trang vẫn khởi động,
  chỉ tính năng đóng.
- Log Api: `Telegram sendMessage failed: Forbidden` (người chơi đã chặn bot).
- Không log nào in token, mã hay số đầy đủ. Mạng: VPS tới `api.telegram.org` trực tiếp qua IPv4 (kiểm 24/11, THIET-KE §5).

### Cảnh báo vận hành: bot Telegram riêng + healthchecks.io (B1, V556, 2026-12-11 — `docs/THIET-KE-VONG-DOI-DU-LIEU.md` §17)

Worker xét lại hai trang **Bảo trì** và **Máy chủ** mỗi phút, đẩy cảnh báo về một chat Telegram qua một bot **riêng** (không phải bot
người chơi), và ping healthchecks.io mỗi lượt xét xong. Token bot và URL ping **không** nằm trong `.env`: chủ dán ở trang admin, lưu
niêm AES-GCM bằng khoá `TELEGRAM_BOT_KEY` đã có (mục trên). Không cần deploy thêm gì ngoài bản có V556.

1. **Cài một lần** — chủ vào Hệ thống › **Cảnh báo vận hành**, làm 6 bước trên trang:
   1. Dán token bot vận hành (@BotFather `/newbot`, rồi `/setjoingroups` → Disable) ⇒ đợi trang hiện `@tên_bot` (vài giây).
   2. **Tạo link gắn** ⇒ mở link trên điện thoại sẽ nhận cảnh báo ⇒ bấm **Bắt đầu**. Link sống 15 phút, dùng một lần; trang tự chuyển
      sang "Đã gắn".
   3. **Gửi tin thử** ⇒ thấy tin trên điện thoại.
   4. Bật công tắc. Các cảnh báo đang mở được gửi ở lượt kế tiếp, gộp trong một tin.
   5. healthchecks.io: tạo check `platform-worker`, Period **1 phút**, Grace **5 phút**; Integrations thêm Telegram (@HealthchecksBot)
      hoặc email; dán Ping URL (`https://hc-ping.com/…`) vào trang.
   6. Giờ yên lặng (mặc định 23:00–07:00 giờ VN): tin vẫn gửi nhưng không chuông, trừ cảnh báo khẩn.
2. **Đọc một tin:** dòng đầu `🔴|🟡|✅ Cảnh báo vận hành · N khẩn · N chú ý · N đã hết`; mỗi dòng sau là một cảnh báo, chữ đúng như
   trang: `🔴 KHẨN` / `🟡 CHÚ Ý` (mới), `🔴 NÂNG LÊN KHẨN`, `VẪN CÒN từ …` (nhắc: khẩn 2 giờ, chú ý 12 giờ), `✅ ĐÃ HẾT` (3 lượt liền
   không thấy). Xử lý theo trang đã nêu: mục **Bảo trì định kỳ** và **Theo dõi máy chủ** ở trên, mục 18 (nén sổ cái).
3. **healthchecks.io báo "down"**: worker không ping trong 6 phút ⇒ worker chết, khởi động lại liên tục, hay không đọc được DB.
   - Kiểm: `docker ps` (container worker), log worker (`A turn of the operations bot failed: …`), trang Bảo trì.
   - Lần ping cuối là **fail** (healthchecks.io hiện thân `fail: …`): worker còn sống nhưng bot đang bật không giao được tin — chưa gắn
     chat, bot bị chặn, token bị thu hồi, hay 3 lần gửi liền hỏng. Xem dòng đỏ trên trang.
4. **Tắt nhanh**: công tắc trên trang (worker ngừng gửi ở lượt kế; heartbeat vẫn ping). Gỡ hẳn chat: nút "Gỡ chat" ở bước 2.
5. **Xoay token / URL** (nghi lộ, hay đã từng gửi qua chat): @BotFather `/revoke` ⇒ dán token mới (công tắc tắt, chat bị bỏ ⇒ gắn lại,
   gửi thử, bật). URL ping: tạo URL mới ở healthchecks.io (hoặc xoá check, tạo lại) ⇒ dán vào bước 5.
6. **Mất hoặc đổi khoá**: trang báo "Khoá không mở được token" ⇒ dán lại token và URL ping. Không mất gì khác.

Theo dõi:
- Log worker: `Operations bot token version N checked: @…`, `The operations bot took its lock: this host judges and tells`, `The
  operations bot bound a chat (token version N)`, `The operations alerts could not be sent (…): N lines wait for the next round`, `The
  operations alerts reached their cap of 20 messages an hour: the rest wait`, `The heartbeat to healthchecks.io failed: …`, `A turn of
  the operations bot failed: …`.
- Không log nào in token, URL ping, mã gắn hay id chat. Mạng: VPS tới `api.telegram.org` và `hc-ping.com` qua HTTPS.

### Log qua deploy (`platform-logs.py`, B4, 2026-12-12 — `docs/THIET-KE-VONG-DOI-DU-LIEU.md` §18)

Docker chỉ giữ log của một container khi container đó còn. Mỗi deploy tạo lại api, worker, admin, migrator và một màu gamehost, nên log
cũ mất theo. `deploy/scripts/platform-logs.py` giữ lại các log đó:
- lưu ở `~/deploy-state/logs/platform/` (thư mục mode 0700), nén gzip, giữ 14 ngày;
- không thêm container nào, không đụng `daemon.json`;
- chỉ dùng thư viện chuẩn của Python, chỉ chạy trên Linux.

1. **Tự động:**
   - `deploy.sh` chạy rollout dưới `platform-logs.py keep platform -- …`, và `switch.sh` chạy lần đổi màu cũng như vậy. Container nào đi
     theo lệnh (bị tạo lại hay bị xoá) đều được giữ log tới dòng cuối.
   - Đầu ra của deploy có thêm hai loại dòng:
     - `platform-logs: following N containers of platform while the command runs`;
     - với mỗi container được giữ: `platform-logs: kept <tên>, gone with the command: N lines, X MB`.
   - Dòng `platform-logs: the logs are not kept around this command: …` chỉ có nghĩa là log của lần này không được giữ. Deploy vẫn đi
     tiếp, và mã thoát vẫn là của rollout.
   - Lượt lưu mỗi đêm lúc 21:15 UTC (04:15 VN). Lead cài cron này lúc deploy B4, sau khi xin chủ (crontab của `deploy`):
     ```
     15 21 * * * cd /opt/platform && python3 -B deploy/scripts/platform-logs.py save platform >> /home/deploy/deploy-state/platform-logs.log 2>&1
     ```
     - Mỗi đêm ghi vài dòng: `platform-logs: <giờ>Z platform: N containers`, rồi `removed N archives ended more than 14 days ago; N
       archives kept, X MB`.
     - Mã thoát 1 khi một container không lưu được, hoặc không liệt kê được container nào. Lỗi được in ra, và đêm sau lưu tiếp từ chỗ
       cũ.
     - Lượt lưu đêm và `keep` dùng chung một khoá. Deploy chờ lượt lưu tối đa 120 s; quá hạn thì deploy vẫn chạy, chỉ không giữ log.
2. **Tìm** (trên VPS, user `deploy`, từ `/opt/platform`):
   ```
   python3 deploy/scripts/platform-logs.py search --since 6h --level warning
   python3 deploy/scripts/platform-logs.py search --service worker --since 2026-12-12T10:00:00+07:00 --until 2026-12-12T11:00:00+07:00
   python3 deploy/scripts/platform-logs.py search --service postgres --level error --since 2d
   python3 deploy/scripts/platform-logs.py search --grep 'OpsAlert|healthchecks' -i --since 1d
   ```
   - Mỗi dòng in ra dạng `<dịch vụ> <thời điểm UTC> <dòng>`, xếp theo thời điểm. Kết quả gộp các tệp lưu trữ với phần log container hiện
     còn trong Docker; `--archive-only` để chỉ đọc tệp lưu trữ.
   - `--level` nhận `trace`, `debug`, `info`, `warning`, `error`, `critical` (cũng nhận `information`, `warn`, `fatal`). Dòng không đọc
     được mức thì luôn hiện.
   - Thời điểm phải có múi giờ (`+07:00` hoặc `Z`), hoặc là khoảng lùi từ bây giờ: `90m`, `6h`, `2d`.
   - `--service` dùng được nhiều lần. `--project` mặc định là `platform`.
   - Xem trực tiếp: `ls -la ~/deploy-state/logs/platform/*/` và `du -sh ~/deploy-state/logs`. Một tệp đọc bằng `zcat`.
3. **Đĩa và RAM:**
   - ≈ 15 MB nén mỗi ngày, tức ≈ 210 MB cho 14 ngày (đo 11/12).
   - Ổ còn dưới 5 GiB trống thì không ghi gì.
   - Trong lúc deploy tốn thêm ≈ 150–190 MB RAM trong vài phút (6–8 tiến trình `docker logs --follow`). Deploy dài thêm tối đa
     khoảng 10 s.
4. **Tắt:** xoá dòng cron. Muốn deploy cũng thôi giữ log thì phải bỏ dòng `keep` trong `deploy.sh` và `switch.sh` (một commit).
5. **Quay lui về commit trước B4:**
   - `deploy.sh` cũ không có `keep`.
   - Cron báo không thấy tệp script cho tới lần deploy sau.
   - Tệp lưu trữ còn nguyên, đọc được bằng `zcat`.

### Trang tác vụ nền (B7, V560, 2026-12-12 — `docs/THIET-KE-VONG-DOI-DU-LIEU.md` §20)

Hệ thống › **Tác vụ nền**: nén sổ cái (P7b) và dọn dữ liệu không tiền, mỗi tác vụ một thẻ với bốn nút. Thay cho việc SSH vào gõ lệnh
worker; lệnh tay (`ledger-compact`, `data-retention`) vẫn chạy được như cũ.

1. **Chạy thử** (không hỏi mã) / **Chạy ngay** (hỏi mã 6 số — B6): lệnh vào hàng, worker nhận trong vòng 5 giây.
   - Lượt chạy mang tên `admin:<tên đăng nhập>`, ghi ở bản ghi của tác vụ (`report.compaction_attempt`, `report.retention_run`) như lượt
     của lịch. Thẻ hiện kết quả khi xong: `done` · `refused` · `planned` (chạy thử) · `busy` · `failed`…
   - Đang có lượt khác giữ khoá (lịch, lệnh tay) ⇒ lệnh ghi đúng lời từ chối của tác vụ (`refused` + `lock_held`, `busy`). Bấm lại sau.
   - Bấm nhiều lần khi lệnh còn chờ ⇒ gộp vào lệnh đang chờ, không chạy hai lần.
   - Không worker nào nhận trong 10 phút ⇒ lệnh **hết hạn**. Worker chết giữa lượt ⇒ lệnh **mất** sau 2 phút (lô đã commit ở lại, trọn vẹn).
     Worker tắt giữa lượt (deploy) ⇒ lệnh **hỏng** `Stopped: the worker shut down mid-run`. Cả ba trường hợp: bấm lại khi worker đã lên.
2. **Tạm dừng lịch** (hỏi mã) / **Chạy tiếp lịch** (không hỏi mã): áp ngay.
   - Lịch dừng thì lượt theo lịch tới giờ bị bỏ qua (log Warning `… the schedule is PAUSED on the page Tác vụ nền: this turn is skipped`).
     Lượt đang chạy không bị dừng. Chạy ngay vẫn chạy khi lịch đang dừng.
   - Trang Bảo trì và bot cảnh báo báo vàng `task_paused` ("Lịch … đang tạm dừng") **thay** cho cảnh báo "lâu không chạy" của tác vụ đó.
     Chạy tiếp sau nhiều ngày ⇒ "lâu không chạy" quay lại tới lượt kế — hoặc bấm Chạy ngay.
   - Worker không đọc được trạng thái dừng ⇒ bỏ qua lượt (đóng), log Error `… whether the schedule is paused could not be read`.
3. **Ra lệnh:** chỉ superadmin. Mọi admin xem được trang. Mỗi lệnh một dòng audit `background.order` (người, hành động, ghi chú).
4. **Cảnh báo mới** (trang Bảo trì + bot B1, đều vàng):
   - `order_waiting` — lệnh chờ quá 15 phút: không worker nào nhận lệnh. Kiểm `docker ps` (worker) và log worker
     (`Background orders: the pass failed …`);
   - `order_lost` — lệnh mất worker giữa chừng (báo trong 24 giờ): xem log worker quanh giờ đó và lần chạy của tác vụ trên trang Bảo trì;
   - `task_paused` — lịch đang tạm dừng (mục 2).
   Lượt theo lệnh mà hỏng (nén từ chối, xong một phần, dọn hỏng một bảng…) báo bằng các cảnh báo sẵn có của tác vụ, như lượt của lịch.
5. **Lịch sử:** lệnh giữ 30 ngày; trang hiện 200 lệnh mới nhất. Đọc tay (chỉ đọc):
   `SELECT id, task, action, status, ordered_by, ordered_at, finished_at, outcome->>'outcome', error FROM report.background_order ORDER BY id DESC LIMIT 20;`

Theo dõi (log worker): `Background order N: <tác vụ> <hành động> claimed, run as admin:<tên>`, `Background order N: done, its task says
…`, `Background order N: the … run failed; the order ends failed`, `Background orders: N expired, waiting longer than …`, `Background
order N: lost — its worker went away mid-run`, `Background order N: could not be ended in 3 tries …`.

### Lịch bảo trì (B10, V561, 2026-12-12 — `docs/THIET-KE-VONG-DOI-DU-LIEU.md` §23)

Hệ thống › **Lịch bảo trì**: đặt trước giờ đóng một game hay cả hệ thống, thay cho việc canh giờ bấm công tắc.

1. **Lịch một game:** tới giờ bắt đầu, worker đóng game qua công tắc như admin bấm đóng. Không mở ván mới; ván đang chơi chơi tiếp.
   Tới giờ kết thúc, worker mở lại, **chỉ khi** chính lịch đã đóng game và chưa ai đổi tay. Game đã đóng sẵn thì lịch không đụng, hết lịch
   cũng không mở. Ghi chú công tắc: "Lịch bảo trì (#id)", "Hết lịch bảo trì (#id)".
2. **Lịch toàn hệ thống:**
   - Người ngoài **danh sách được vào** đăng nhập thì gặp hộp thoại "Hệ thống đang bảo trì đến HH:mm ngày dd/MM. Vui lòng quay lại sau."
   - Người đang chơi bị cắt đăng nhập (lý do 9), socket về màn đăng nhập.
   - Bot và tên đám đông không bị đụng. Game không tự đóng; muốn đóng thì đặt thêm lịch game cùng giờ.
   - Danh sách có sẵn đúng 4 tài khoản `admingame`…`admingame4`. Tài khoản test (`leadqa…`, `e2e…`) **không** có sẵn: muốn chơi thử
     trong giờ bảo trì thì thêm vào danh sách trên trang.
3. **Chữ chạy sảnh** báo lịch đang chạy, hoặc sắp bắt đầu trong 2 giờ, đặt trước các dòng admin soạn.
4. **Huỷ lịch:** trước giờ bắt đầu thì lịch không chạy. Đang chạy thì worker kết thúc ở lượt kế (≤ 15 giây). Huỷ lịch toàn hệ thống thì
   đăng nhập mở lại ngay.
5. **Ra lệnh:** chỉ superadmin, mỗi lệnh hỏi mã 6 số. Mọi admin xem được trang. Audit: `maintenance.window.create` / `.cancel`,
   `maintenance.pass.add` / `.remove`.
6. **Hai lịch cùng đích không chồng giờ** (ràng buộc DB; trang báo lịch bị chồng). Lịch nối đuôi được phép.
7. Worker chạy mỗi 15 giây, nên đóng game và cắt đăng nhập trễ tới 15 giây. Chặn đăng nhập thì đúng giờ, kể cả khi worker không chạy.
   Worker không chạy thì game đóng lâu hơn, không bao giờ mở sớm.

Theo dõi (log worker): `Maintenance schedule: N game(s) closed, N found closed, N reopened, N left as they are; site windows N begun,
N ended; N missed; N login(s) revoked` (chỉ khi lượt có làm gì) · `Maintenance schedule: the pass failed; the next in 00:00:15` (Error).
Đọc tay (chỉ đọc): `SELECT id, game_id, starts_at, ends_at, cancelled_at, began_at, closed_switch, ended_at FROM game.maintenance_window
ORDER BY id DESC LIMIT 20;`

## 18. Nén sổ cái (P7b) — giữ 30 ngày chi tiết

Thiết kế: `docs/THIET-KE-P7B.md`. Mỗi lần chạy: (1) đối soát — sai một kiểm tra **về sổ** là **từ chối, không ghi gì** (kiểm tra về
*vận hành* như game đứng yên, outbox trễ, ván bài bị cách ly không chặn); (2) **kết thống kê** mọi ngày nghiệp vụ đã qua (+15
phút) vào `report.player_day` (người chơi × game × ngày); (3) **nén** mọi ván đã kết thúc trước 00:00 (giờ VN) của ngày cách đây
30 ngày — trọn ván, cùng mọi giao dịch sổ của nó, ký quỹ của nó — trừ ván mới nhất của mỗi game; (4) đối soát lại. Số dư
không đổi một đồng; phần đã nén ghi ở `ledger.compaction_account`. Giao dịch không gắn ván (cấp xu, chuyển, gom phế) **không
bao giờ** bị nén.

Bằng tay (một dòng JSON ra stdout; `--dry-run` chỉ nói sẽ làm gì):

```bash
docker exec platform-worker-1 dotnet Platform.Worker.dll ledger-compact --by <tên> --dry-run
docker exec platform-worker-1 dotnet Platform.Worker.dll ledger-compact --by <tên>
```

Từ trang admin (B7, V560): Hệ thống › **Tác vụ nền** › Nén sổ cái — Chạy thử, Chạy ngay (hỏi mã), Tạm dừng lịch (hỏi mã), Chạy tiếp lịch.
Lượt mang tên `admin:<tên>`, đi đúng cửa của lệnh tay; mục "Trang tác vụ nền" ở trên.

- Dòng JSON: `outcome` (`done` · `done, NOT clean` · `done PARTLY` · `done, card tables FAILED` · `refused` · `planned`), `orphan_escrows_swept`,
  `abandoned` (lượt mở sót từ lần chạy đã chết, lượt này đánh dấu bỏ dở trước mọi việc — V557), `supplemented` (ngày đã kết
  thiếu ván ví bàn được bổ sung trước, V505), `rolled_up` (ngày + số dòng thống kê + `table_stack_rows`), `cutoff`, `run`,
  `compacted_until` (`null` khi lượt đóng một phần), `compacted` (mỗi game: `batches`, `rounds`, `transactions`, `entries`,
  `rows_deleted`, `slowest_batch_seconds`, `failed` = `null` hoặc SQLSTATE + lời của DB khi loại đó dừng — V557), `card_tables` (bàn bài đã đóng, V506: `batches`, `tables`, `rounds`, `transactions`,
  `entries`, `rows_deleted`, `slowest_batch_seconds`, `failed` = `null` hoặc `{kind, why, tables}` — `kind` ở bảng "Họ bàn dừng" bên
  dưới; `null` cả khối khi lượt không nén gì),
  `reconciliation_before` / `reconciliation_after` (`violations`, `books_violations`, `seconds`, vài vi phạm đầu), `seconds`.
- Mỗi lần chạy (lịch hay tay, `--dry-run` cũng vậy) ghi **một dòng** `report.compaction_attempt` (V514) trên kết nối giữ khoá, sau mọi
  lô — trang "Bảo trì" đọc nó. Không ghi được thì: ở lịch, log Error `Compaction: the attempt (…) could not be written …`; ở lệnh tay, một
  dòng stderr `ledger-compact: its row of report.compaction_attempt could not be written …`. Kết quả và mã thoát không đổi.
- Mã thoát: **0** xong (sổ khớp sau đó) · **1** xong nhưng đối soát SAU KHI nén thấy vi phạm về sổ — xem ngay (stderr liệt kê)
  · **2** xong một phần, sổ khớp: một loại ván dừng (mục "Một loại ván dừng" bên dưới), hoặc họ bàn bài đã đóng dừng (lô bị từ
  chối, COMMIT không rõ, chỉ mục chưa sẵn sàng, không đọc được ứng viên — bảng "Họ bàn dừng"); stderr nêu loại hay các bàn và lý do
  · **3** từ chối, không nén gì (đang có lần nén khác; hoặc sổ không khớp từ trước — trước đó nó có thể đã bổ sung ván ví bàn cho
  ngày còn thiếu, V505) · **4** không chạy được tới cùng (lô đã commit thì giữ nguyên, trọn vẹn — chạy lại để đi tiếp).
- Chạy lại lúc nào cũng an toàn: ngày đã kết thì bỏ qua, ván đã nén thì không còn để nén.
- **Một loại ván dừng (V557, `docs/THIET-KE-VONG-DOI-DU-LIEU.md` §16.5).** Một lô bị DB từ chối, không hỏi được DB, COMMIT không có câu
  trả lời sạch (có thể đã commit), hay không đọc lại được bản ghi lô — chỉ dừng loại của nó. Lô trước nó ở lại; lượt chạy tiếp các loại
  khác và họ bàn bài.
  - Lượt **không finish**: `ledger.end_compaction` đóng nó một phần (`ledger.compaction_run.ended_as = 1`, `failed_kinds` nêu loại,
    `compacted_until` để trống). Thoát 2, `outcome` `done PARTLY`; stderr một dòng mỗi loại: `ledger-compact: done PARTLY — the <game>
    rounds stopped after N batches, and no more of them: <SQLSTATE> <lời của DB>`; log Error `Compaction: the <game> rounds stopped …`.
  - Lượt sau hỏi lại loại đó. Lỗi lặp lại mỗi đêm (trang Bảo trì đỏ sau hai lần liền) ⇒ đọc lời DB, báo lead như sự cố §16 (V555).
  - Lệnh huỷ hay worker dừng giữa lượt thì cả lượt dừng như trước (thoát 4). Lượt mở sót lại được lượt thật kế tiếp đánh dấu bỏ dở
    (`ended_as = 2`, log Warning `Compaction: run N was left open by an attempt that died; marked abandoned`); lô của nó ở lại.
- **Ván ví bàn (Liêng 5, Poker 6, Xì Tố 7) trong thống kê (V505).** `report.roll_up_day` (không đổi) chỉ kết ván mô hình giữ và các game
  khác; ván ví bàn vào `report.player_day` qua `report.supplement_day`, đánh dấu ngày ở `report.rollup_supplement`. Worker kết ngày mới và
  bổ sung nó trong MỘT giao dịch; ngày thiếu dấu (do bản trước V505 kết, kể cả trong cửa sổ deploy) được bổ sung lúc worker khởi động
  (trước lượt đối soát đầu) và đầu mỗi lượt nén. Log: `Statistics: day … table-stack rounds added …`. Còn ngày thiếu ⇒ đối soát báo
  `RolledUpDayHasItsTableStacks` (sổ sách: lượt nén bị từ chối) — xem log lỗi `Statistics: the table-stack rounds could not be added …`.
  Bước bổ sung lúc khởi động chạy trong việc đối soát định kỳ, trước lượt đầu (không chặn worker lên, không chặn health). Dry run
  không bổ sung: nó liệt kê ngày sẽ bổ sung (`supplemented`, `rows` null) và không coi chúng là lỗi sổ.
  Kiểm sau deploy V505 (chỉ đọc): `SELECT count(*), sum(positions) FROM report.rollup_supplement` = số ngày trong `report.rollup_day` và
  tổng dòng ví bàn đã thêm (25/11 đo trước: 31 ngày, 28.127 dòng cho tới 24/11).
  **Một ngày bổ sung không được** (log lỗi; `ledger-compact` thoát 4, lịch nén báo lỗi mỗi ngày — mọi game ngừng nén, đóng chặt có chủ ý):
  - `LDG07 … table-stack rounds ended before it, the first day rolled up`: có ván ví bàn kết trước ngày kết thống kê đầu tiên — dữ liệu sai
    hình (prod 25/11: không có). Báo lead; không sửa tay.
  - lỗi khoá chính `player_day_pkey`: đã có dòng của (người, game 5/6/7, ngày) — một game đổi mô hình tiền hoặc ai đó ghi tay. Báo lead.
  - Trong lúc chờ: tắt lịch nén (`LEDGER_COMPACTION_SCHEDULE_ENABLED`) như khi một lô bị từ chối.
  **Quay lại mã trước V505 sau khi bổ sung đã chạy:** đối soát của mã cũ không biết dòng ví bàn — `StatisticsMatchRoundRows` (ngày có
  nhiều dòng hơn `positions`) và `StatisticsMatchCompactedLedger` (game 5/6/7) báo đỏ, lượt nén của mã cũ bị từ chối. Dữ liệu tiền không
  sao. Đi tiếp bằng bản mới (khuyến nghị); nếu buộc phải chạy mã cũ lâu, người vận hành (chủ sở hữu DB) xoá dòng game mô hình 2 của
  `report.player_day` cùng `report.rollup_supplement` trong MỘT giao dịch — bản mới bổ sung lại khi lên. **Chỉ an toàn trước khi phần (b)
  nén bàn đầu tiên**: ván đã nén không dựng lại được dòng thống kê.
- **Bàn bài đã đóng (V506, `docs/THIET-KE-P7B-BAN-BAI.md` phần (b)).** Họ nén CUỐI mỗi lượt, sau mọi loại ván (bàn mô hình giữ
  đi được ngay khi ván cuối của nó vừa được nén ở trên). Một bàn đóng trước mốc của lượt (≤ 30 ngày, và ≤ mốc thống kê) đi **trọn**:
  ván + ghế ván, lần ngồi + lần mua chip, bàn, và mọi giao dịch tham chiếu 9 (kết ván ví bàn) / 10 (mua, trả chip) của chúng — ghi
  `ledger.compaction_account` trước khi xoá. Bàn **ở lại** (không lỗi, lượt sau xét lại) khi: còn lần ngồi CUỐI của một người (R1,
  R4, lần trả chip của ghế đã kết đọc nó); lần ngồi SAU của một người ở bàn đó bắt đầu chưa đủ 15 phút (`ledger.runtime_transaction_bound()`:
  lần trả chip đang bay, nếu có, phải xong trước); một giao dịch của lần ngồi trẻ hơn mốc (lần trả chip muộn của lượt quét ví mắc kẹt:
  bàn ở lại trọn 30 ngày như mọi giao dịch); bàn giữ ván mới nhất của một game ví bàn (P7b giữ ván mới nhất của mỗi game); có báo quây
  (`game.card_report`); một ván của nó kết ở ngày thống kê chưa kết hoặc chưa bổ sung ván ví bàn (V505); còn ván đang chơi / cách ly, hay
  lần ngồi đang mở. Giữ lại: tài khoản, câu trả lời giữ tiền của ván (`game.card_hold_answer`, bia mộ), gom phế.
  - Cần hai chỉ mục V507/V508 (mục "Migration không chạy trong giao dịch" ở trên): khoá ngoại của lần ngồi và ván kiểm từng bàn bị xoá
    qua chúng. Thiếu, hay INVALID ⇒ **phanh**: lượt không hỏi lô bàn nào. Lô 1.000 bàn cỡ prod (pg-test): ~0,4 s; tìm ứng viên ~1,5 s.
  - Bản ghi: `ledger.compaction_batch` loại **10**, cột riêng `tables`, `first_table_id`, `last_table_id`, `closed_from`, `closed_until`;
    `rounds`, `first_round_id`, `last_round_id`, `ended_from`, `ended_until` vẫn là **ván** của lô (0 / NULL khi chỉ có bàn mô hình giữ).
  - Log: `Compaction: batch … removed N closed card tables, with … rounds, … ledger transactions and … entries`.
  - **Họ bàn dừng** — thoát 2, `outcome` `done, card tables FAILED` (`done PARTLY` nếu một loại ván cũng dừng); log Error `Compaction:
    a batch of N closed card tables …, and no more of them this run — tables …: …` (hoặc `no closed card table is compacted this run —
    …`). Họ bàn dừng ở lượt đó; lượt vẫn kết thúc — finish, trừ khi một loại ván cũng dừng (họ bàn chạy cuối; ứng viên của nó không đọc
    được cũng không chặn lượt bắt đầu). Lượt sau hỏi lại.

    | `failed.kind` | Nghĩa | Làm gì |
    |---|---|---|
    | `refused` + mã bàn | lô lùi hết, không bàn nào đi: lỗi trước COMMIT, hoặc ERROR ở COMMIT | `LDG08 …` ⇒ **sự cố tiền** (bên dưới). Lỗi khác (hết `statement_timeout` 30 s, mất kết nối trước COMMIT…) ⇒ đọc `why`, chạy lại |
    | `refused`, `tables` rỗng | không đọc được ứng viên (stderr `the closed card tables could not be read`) | đọc `why` (vd. hết thời gian); chạy lại |
    | `unknown` | COMMIT không có câu trả lời sạch (mất kết nối, phiên bị ngắt — FATAL `57P0x`, `08xxx`): **có thể đã commit** | không làm gì thêm: lô đã đi thì các bàn đó hết là ứng viên; chưa đi thì lượt sau hỏi lại. Muốn biết: các bàn được nêu còn trong `game.card_table` không, và `ledger.compaction_batch` loại 10 mới nhất |
    | `compacted, not read back` | lô đã commit, bản ghi đọc lại lỗi: số trong JSON thiếu lô đó | đọc `ledger.compaction_batch` loại 10 mới nhất |
    | `not ready` | chỉ mục V507/V508 thiếu hoặc INVALID (`why` nêu tên): không lô nào được hỏi | triển khai lại (migration dựng lại chỉ mục) — mục "Migration không chạy trong giao dịch" |

    **Câu LDG08** nêu bàn và lý do: giao dịch loại lạ gắn vào lần ngồi / ván của bàn; giao dịch mua / trả chip không đúng ví chính + ví
    bàn của chính người ngồi (M1); kết ván không đúng như dòng (R2); ván chia ngoài mọi lần ngồi của người đó; lần ngồi không trả đủ chip
    (R3, không ân hạn); hoặc `may not be compacted — table(s) …` (bàn không còn là ứng viên lúc lô chạy — đua bình thường, lượt sau tự
    đúng). Lô bị từ chối trọn. Trừ câu cuối, làm như lô ván bị từ chối (bên dưới): **sự cố tiền**, giữ nguyên, đọc giao dịch tham chiếu 10
    của các lần ngồi và 9 của các ván ở bàn đó, báo lead; lượt sau sẽ dừng ở đúng lô đó.
  - Gửi lại SAU khi bàn đã nén (không thể trong thực tế: lệnh gửi lại sống vài phút, bàn nén sau 30 ngày) — không ghi gì: mua chip
    ⇒ `Invalid` (khoá ngoại 23503 của câu trả lời lần mua); kết thúc ghế ⇒ không có lần ngồi mở; kết ván ⇒ `NoSuchRound`; chia lại mã
    ván đã có ⇒ store ném `InvalidOperationException` ("answered applied … has no seat").
  - Dry run đếm bàn là ứng viên lúc đó; KHÔNG đếm bàn mô hình giữ mà ván cuối của nó chính lượt đó sẽ nén trước. Chỉ mục chưa sẵn sàng,
    hay ứng viên không đọc được ⇒ dry run vẫn liệt kê ván các loại, và nói điều đó ở `card_tables.failed` (mã thoát vẫn 0).
  - **Lần chạy đầu trên prod (chủ duyệt Q4):** sao lưu → `ledger-compact --by <tên> --dry-run` (đọc `card_tables`) → chạy thật →
    `outcome` `done`, `books_violations` 0 trước và sau. Kiểm chỉ đọc: `SELECT count(*), sum(tables), sum(rounds), sum(transactions),
    sum(entries) FROM ledger.compaction_batch WHERE reference_kind = 10` khớp dòng JSON.
  - Quay lại mã trước V506 sau khi đã nén bàn: an toàn — mã cũ không nén bàn, và đối soát của nó (V505) đã hiểu phần ví bàn đã nén
    (N3 so ròng, `CompactedTableStacksNetToZero`); dòng loại 10 có `ended_until` NULL thì "reach" của N2 bỏ qua.
  - Diễn tập `compaction-drill.sh` chỉ lùi mốc của VÁN: bàn trên bản sao không đủ 30 ngày tuổi, họ bàn không có việc ở đó.
- Trước đối soát, mỗi lần chạy **dọn** ký quỹ rỗng (chưa từng có bút toán) của ván đã nén mà một lô cược gửi lại muộn đã mở lại
  (`orphan_escrows_swept`). Ký quỹ mồ côi có tiền hoặc có bút toán thì KHÔNG dọn — đối soát báo lỗi
  `NoRoundTransactionOutlivesItsRound`, lần nén bị từ chối tới khi có người xem.

**Khi một lô bị từ chối — thoát 4, stderr `LDG08 batch of run …`.** Lô từ chối khi tiền của ván không đi đúng như dòng của ván
nói — thứ đối soát trước lần chạy không thấy với ván ĐÃ KẾT THÚC của Tài Xỉu / Sicbo (nó chỉ soát quyết toán và huỷ), và nén
xong thì không ai kiểm được nữa. Ba câu (ván, giao dịch, người chơi và hai số đều có tên trong câu):
`round … has ledger transaction … with an entry on coin_issuance` (xu phát ra gắn vào ván) · `round … has ledger transaction …
of kind …, which a round of reference kind … never posts` (giao dịch loại lạ gắn vào ván) · `player …, game …, round(s) …: the
rounds' ledger transactions debited its main account … and credited it …, its positions say … staked and … returned` (ví
chính của người chơi không bị trừ / cộng đúng như vị thế). Làm gì:
1. Đây là **sự cố tiền**, không phải lỗi của lệnh: không chạy lại cho "qua" — mọi lần sau đều dừng ở đúng lô đó (lô trước nó đã
   commit, trọn vẹn; game sau trong lần chạy — thứ tự Tài Xỉu, Sicbo, bài, Bầu Cua, Xóc Đĩa — không được nén tới).
2. Giữ nguyên hiện trạng; đọc các giao dịch của ván (`SELECT … FROM ledger.transaction WHERE reference_kind = … AND
   reference_id = …` và bút toán của chúng) đối chiếu `game.round_player` / `game.sicbo_round_player` / `game.card_round_seat`.
3. Báo trưởng nhóm. **Chưa có** cách nào để riêng một ván ra ngoài nén (không có cách ly cho ván Tài Xỉu / Sicbo đã kết thúc);
   sửa dữ liệu tiền là quyết định của chủ dự án. Trong lúc đó tắt lịch nén (`LEDGER_COMPACTION_SCHEDULE_ENABLED`) để log không
   báo cùng một lỗi mỗi ngày.

**Lịch hằng ngày 04:30 (giờ VN), TẮT mặc định.** Chỉ bật sau khi diễn tập dưới đây đã PASS và đã chạy tay một lần:

1. Thêm `LEDGER_COMPACTION_SCHEDULE_ENABLED=true` vào `/opt/platform-env/.env` trên VPS (không phải secret).
2. Tạo lại `worker` để nó đọc env mới (như một lần triển khai: `compose up --no-build --no-deps --wait … worker` — Compose
   thấy cấu hình đổi nên tạo lại nó). Log worker: `Compaction: next scheduled run at …`; tắt thì `Compaction: the daily
   schedule is OFF …`.

**Diễn tập trên bản sao production** (`deploy/scripts/compaction-drill.sh`, chạy **trên VPS bằng `deploy`**, sau khi P7b đã
triển khai — bản sao lưu phải có V016 — và **trước** lần nén đầu tiên):

```bash
ssh varder4-deploy
docker exec platform-postgres-1 psql -U platform_owner -d platform -Atc "SELECT pg_size_pretty(pg_database_size('platform'))"
# tmpfs ≥ 2 × cỡ DB ở trên; RAM container ≥ tmpfs + 1g
DRILL_TMPFS_SIZE=4g DRILL_MEMORY_LIMIT=5g DRILL_THEN=/opt/platform/deploy/scripts/compaction-drill.sh \
  bash /opt/platform/deploy/scripts/restore-drill.sh "$(bash /opt/platform/deploy/scripts/backup.sh)"
```

- Bản sao là container tạm của `restore-drill.sh` (`--network none`, xoá khi xong). `compaction-drill.sh` **từ chối** mọi container
  không mang nhãn `platform.restore-drill=1`, không có V016, hoặc đã có ngày kết thống kê.
- Nó lùi mọi mốc thời gian của **các ván** trên bản sao (`game.round`, `game.sicbo_round`, `game.card_round`) `DRILL_SHIFT_DAYS`
  (mặc định 32) ngày — lúc ván kết thúc là thứ duy nhất quyết định ván nào được nén và nó thuộc ngày nào — rồi chụp
  số dư mọi tài khoản + trọn đời mọi người chơi, chạy `reconcile` (bấm giờ) → `ledger-compact --by compaction-drill` → `reconcile`
  (bấm giờ) bằng **image worker đang chạy** (`WORKER_IMAGE` để đổi) trong một container nhập vào mạng của bản sao, rồi so: số dư
  và trọn đời **giống hệt**, ván + giao dịch + bút toán **giảm**, chỉ còn ván mới nhất của mỗi game; cuối cùng gửi lại khoá của
  cược cũ nhất mỗi game: sổ cái **nhận lại khoá** (đã quên), dòng cược **bị khoá ngoại từ chối** (ván không còn) — chốt thứ hai.
- `reconcile` trên bản sao luôn báo vài vi phạm **vận hành** (không host nào lái bản sao: lịch, lease, outbox); kịch bản in số
  đếm theo kiểm tra và thời gian — đó là số đo Q8 (đối soát chạy bao lâu trên dữ liệu thật trước/sau nén) — cùng các dòng
  `timing:` (hai lần đối soát của chính lệnh nén, lô chậm nhất của mỗi game: một lô là MỘT câu lệnh dưới `statement_timeout`
  30 s của vai trò runtime). Phán quyết về sổ là
  `books_violations` trong dòng JSON của `ledger-compact` (trước và sau phải bằng 0).
- PASS: `PASS: compaction drill — balances and lifetimes unchanged, books reconcile before and after, forgotten keys move nothing`.

**Lần nổ hũ giữ lại khi nén (V509, 2026-11-26):**
- Lô nén loại 15 (slot), 25 (slot cc30), 30 (Bắn Cá) chép lần nổ của nó vào `game.slot_pop_kept`, `game.cc30_slot_pop_kept`,
  `game.banca_pop_kept` trong chính giao dịch của lô, rồi mới xoá. Popup lịch sử hũ đọc dòng thô và hàng giữ trong một câu.
- Kiểm sau một lượt nén: `SELECT count(*) FROM game.slot_pop_kept` (tương tự hai bảng kia), và popup giống hôm trước. Lượt đầu chạm lần
  nổ: slot 06/12, Bắn Cá 09/12, slot cc30 13/12.
- **Triển khai V509 ngoài cửa sổ nén** (V555, V557 cũng vậy). V509 lấy trước khoá tư vấn của bộ nén (`COMPACT1`, `LedgerCompactor.LockKey`). Đang có lượt
  nén (lịch 04:30 giờ VN; một lượt nén tay; cả `--dry-run`) thì V509 nhường dưới `lock_timeout` của migrator — 60 lần × 0,5 s + nghỉ
  1 s, khoảng 90 s — mà một lượt nén giữ khoá lâu hơn (hai lượt đối soát ~60 s mỗi lượt, cộng các lô) ⇒ `migrator` thoát khác 0.
  - Triển khai ngoài 04:30–05:00 giờ VN và khi không có `ledger-compact` nào đang chạy.
  - Đã nhường đủ 60 lần: câu `pg_stat_activity … xact_start` ở mục Triển khai **không** thấy phiên giữ khoá này. Phiên đó là kết nối
    khoá riêng của bộ nén, đang `idle`, không có giao dịch; còn giao dịch REPEATABLE READ ~60 s mà câu đó hiện ra là của đối soát —
    **đừng đóng nó**. Tìm đúng phiên giữ khoá:
    `SELECT l.pid, a.state, a.backend_start FROM pg_locks AS l JOIN pg_stat_activity AS a ON a.pid = l.pid
     WHERE l.locktype = 'advisory' AND l.classid = 1129270608 AND l.objid = 1094931505 AND l.objsubid = 1;`
    (hai nửa của khoá). Chờ lượt nén xong (dòng JSON của `ledger-compact` hoặc log worker), rồi `tools/vps.sh deploy` lại.

## 19. Trước Grand Opening (danh sách — mỗi luồng thêm việc của mình)

- **Hũ (Mô hình A, mục 20):** không người thật nào trúng được hũ mô hình A — trước khi mở đăng ký: TẮT
  (`Jackpot__Games__<gid>__Enabled`) hoặc làm commit trả tiền thật (THIET-KE-HU §8). Máy đã chặn sẵn: đăng ký mở ⇒ hũ tắt.

Việc đã hứa làm "trước khai trương / trước tiền thật" ở các tài liệu khác, gom về một chỗ để không bị quên. Thêm dòng khi
hứa; gạch đi (kèm commit) khi xong.

- **Chung (chính sách lab, mục 5):** dọn dữ liệu thử trong DB thật; quay lại cổng staging đầy đủ (bỏ `--without-staging` /
  `--without-ci`) — hỏi chủ dự án trước khi bỏ quy tắc lab.
- **Chung (lead 2026-10-16):** icon của game chưa có máy chủ — `deploy/client/available-games.json` là bản sao nguyên văn cấu
  hình Sunwin (68 icon bật, đa số chưa có máy chủ; vd. Bầu Cua thường gid 12 tới khi xong, bấm vào là quay mãi): tắt hay báo bảo
  trì — chủ dự án quyết.
- **Xóc Đĩa (gid 14):** viết e2e trình duyệt `e2e/xocdia-flow` theo khuôn `sicbo-flow` (hai người chơi trên client thật, tiền
  đối chiếu luật/DB/số dư, MD5 cam kết–tiết lộ, đột biến tự kiểm) và nối `stage.sh` mở game 14 — chủ dự án + lead (2026-10-16) cho
  hoãn theo chính sách lab: lên production với CI + e2e socket `/ws/dual` (`XocDiaGatewayTests`) + bước dò + chủ dự án test tay.
- **Xóc Đĩa (gid 14):** xem lại "không giới hạn" cược/trần thua (THIET-KE-XOC-DIA §0, §8 — chỉ là cấu hình).
- **Xóc Đĩa (gid 14):** quyết top ảo trước tiền thật — `XocDia__Virtual__TopEnabled` trong `deploy/compose.yml` (số tiền bịa CHỈ ở
  1960 của 4 phòng; tắt riêng được, như Sicbo/Bầu Cua).

## 20. Hũ Bầu Cua + Xóc Đĩa Tứ Linh + Rồng Hổ + Roulette — Mô hình A (LAB ONLY; `docs/THIET-KE-HU.md`)

Hũ chỉ chạy khi **cả hai**: `Jackpot__Games__<gid>__Enabled=true` (khối `&app-env` của `deploy/compose.yml`) VÀ đăng ký đóng
(`Identity__RegistrationOpen=false`, cùng khối). Thiếu một ⇒ hũ TẮT: không đồng hồ, không nổ, lịch sử rỗng; game host log
Error nếu công tắc bật mà đăng ký chưa đóng. Hũ **không bao giờ tự nổ**: chỉ nổ khi người vận hành đặt lệnh.

Hai bản đang cùng chạy (chuyển dần từng game, `THIET-KE-HU.md` §1):
- **Bản 1** (Bầu Cua, Xóc Đĩa, Roulette — tới khi chuyển): chỉ nổ ở ván không có cược tiền thật nào (cổng Chặt; Roulette: theo
  cửa); suất chia cho tên đám đông (kind 3), chỉ hiển thị — không sổ cái.
- **Bản 2** (Rồng Hổ, từ V270): người thật cược cửa nổ được chia như tên ảo, phần của họ là xu thật nhà cái trả qua sổ cái.

Xem hũ (đang chạy không, tiền hũ, mầm/tỉ lệ góp/trần, 10 lệnh gần nhất):

```bash
docker exec platform-worker-1 dotnet Platform.Worker.dll jackpot-status 16
```

Đặt lệnh nổ cho ván đang nhận cược (gid 16 Lộc Thú hoặc 12 thường; cửa 0 Nai, 1 Bầu, 2 Gà, 3 Cá, 4 Cua, 5 Tôm):

```bash
docker exec platform-worker-1 dotnet Platform.Worker.dll jackpot-pop 16 --gate 4 --by hung --note "thử nổ"
```

- Lệnh áp vào ván **đang nhận cược**; lúc khoá ván: có cược tiền thật ⇒ huỷ (lý do in ra); không ai của bàn ảo cược cửa đó ⇒ huỷ;
  còn lại ⇒ NỔ: kết quả ván đặt theo mẫu (Lộc Thú: 3 xí ngầu + 2 cuộn cùng con; thường: 3 xí ngầu cùng con), hũ chia cho tên
  đã hiện cược cửa đó, về mầm. Lộc Thú chỉ nhận lệnh ở ván có cuộn lưu sẵn.
- Lệnh chờ ván quyết (tối đa 90 s), in **một dòng JSON**. Mã thoát: **0** đã nổ, **3** game không có hũ (hoặc hũ tắt — lý do
  trong dòng), **4** không chạy được (sai tham số, không vào được DB), **5** bị từ chối hoặc bị huỷ (lý do trong dòng), **6**
  chờ hết hạn mà ván chưa quyết (xem lại bằng `jackpot-status`).
- Mỗi ván một lệnh. Lệnh không quyết được (ván hoàn tiền, lỗi phần hũ lúc khoá) bị huỷ ở lần khoá ván sau.

**Xóc Đĩa Tứ Linh (gid 14):** chỉ phòng Hoàng Kim Long; mầm 50 tr, không trần, góp 0,5% tổng cược bàn.
Cửa: 0 4 Đỏ, 1 3 Đỏ, 2 Chẵn, 3 3 Trắng, 4 4 Trắng, 5 Lẻ (không có Sấp Đôi). Nổ ⇒ minislot dừng 4 mặt của cửa (4 Đỏ 2, 3 Đỏ 5,
Chẵn 6, 3 Trắng 3, 4 Trắng 4, Lẻ 1); bát (xu) KHÔNG đổi. Lệnh áp vào ván HKL đang mở (cả lúc lắc bát), cổng như trên:

```bash
docker exec platform-worker-1 dotnet Platform.Worker.dll jackpot-pop 14 --gate 2 --by hung --note "thử nổ Chẵn"
docker exec platform-worker-1 dotnet Platform.Worker.dll jackpot-status 14
```

**Rồng Hổ (gid 507):** mầm 50 tr, không trần, góp 6,5% tổng cược ván (người thật + bàn ảo) — chủ dự án chốt 2026-10-29 (Q7).
- Chỉ nổ ở ba cửa: **1 Rồng** (5 viên vàng), **2 Hổ** (5 viên tím), **3 Hòa** (5 viên xanh). Cửa màu và cửa 0 bị từ chối.
- Ván nổ: một cặp lá bên đó thắng (rút đều trên mọi cặp của bên đó), 5 viên cùng màu. Hũ chia cho **mọi người cược đúng cửa nổ**
  theo tiền cược (Q8, hũ bản 2 2026-11-05): tên bàn ảo chỉ hiển thị, người thật nhận xu thật vào ví.
- **Hũ bản 2 (2026-11-05, V270) — Rồng Hổ không còn cổng chặn người thật.**
  - Có người thật cược cửa nổ vẫn đặt lệnh được, và lệnh vẫn nổ. Người thật ở cửa nổ được chia hũ.
  - Phần của họ được trả lúc quyết toán ván, TRƯỚC tiền ván: một giao dịch sổ cái `Transfer` từ `HouseCapital`, tham chiếu
    `JackpotPop` (24), khoá `jackpot:pop:<id>`.
  - Lá của ván nổ quyết toán mọi cược thật như mọi ván, nên người thật cược đúng cửa nổ thắng luôn tiền ván.
  - DB chỉ còn chặn lần nổ ngoài cửa 1/2/3 (trigger `GAM02`).
  - Xem tiền đã trả cho người thật: các giao dịch `reference_kind = 24` của sổ cái; đối soát có `JackpotPopPaidItsRealPlayers`,
    `JackpotRealPlayersPaidInTime`.
- Ván đã được **đặt kết quả** (chỉnh cầu) thì không nhận lệnh nổ, và lệnh nổ đã có bị huỷ với lý do riêng. Thứ tự lúc khoá ván:
  chỉnh cầu > nổ hũ > auto-lose (auto-lose không chạy đè lệnh nổ sẽ nổ).
- Nút trên trang admin "Rồng Hổ" gọi cùng chỗ (hàm `game.admin_ask_rongho_jackpot`, trả lý do từ chối: `closed` · `forced` ·
  `standing`; `wallet` bỏ từ V270). Chỉnh cầu trên trang đó cũng chỉ cho **phiên đang nhận cược** (hàm `game.admin_set_rongho_result`):
  giữa hai ván hoặc trong giây cuối thì bị từ chối, và lệnh không áp sang phiên sau.

```bash
docker exec platform-worker-1 dotnet Platform.Worker.dll jackpot-pop 507 --gate 2 --by hung --note "thử nổ Hổ"
docker exec platform-worker-1 dotnet Platform.Worker.dll jackpot-status 507
```

- **Sun Rồng (501)** nổ theo **màu**: `--gate` 1 Vàng · 2 Hồng · 3 Đỏ · 4 Tím · 5 Lam · 6 Lục · 7 Trắng, cho phiên đang nhận cược;
  quyết lúc đóng cược (màu đã đặt bằng chỉnh cầu thì lệnh nổ bị huỷ; không ai cược màu đó thì huỷ). Nút trên trang admin "Sun Rồng"
  gọi hàm `game.admin_ask_sunrong_jackpot` (lý do từ chối: `closed` · `forced` · `standing` · `gate`).

```bash
docker exec platform-worker-1 dotnet Platform.Worker.dll jackpot-pop 501 --gate 3 --by hung --note "thử nổ Đỏ"
docker exec platform-worker-1 dotnet Platform.Worker.dll jackpot-status 501
```

- **Kỳ Lân (508)** nổ theo **cửa**: `--gate` 0 Chẵn · 1 Lẻ · 2 Vàng · 3 Hồng · 4 Đỏ · 5 Tím · 6 Lam, cho phiên đang nhận cược; quyết lúc
  đóng cược (ô đã đặt bằng chỉnh cầu thì lệnh nổ bị huỷ; không ai cược cửa đó thì huỷ). Nút trên trang admin "Kỳ Lân" gọi hàm
  `game.admin_ask_qilin_jackpot` (lý do từ chối: `closed` · `forced` · `standing` · `gate`).

```bash
docker exec platform-worker-1 dotnet Platform.Worker.dll jackpot-pop 508 --gate 6 --by hung --note "thử nổ Lam"
docker exec platform-worker-1 dotnet Platform.Worker.dll jackpot-status 508
```

## 21. Keno (gid 415) — chủ dự án thử như người chơi (`docs/THIET-KE-KENO.md`)

**Trạng thái (2026-11-06):** Keno (bước B–H) đã lên production ở `31986e6`; công tắc 415 **đã MỞ** (chủ dự án nhờ lead mở sau deploy, ván đếm từ
#1). Hũ JP6/JP8 (bước I, dưới) lên production ở `8b9a36f`, **BẬT** từ 2026-11-08 (chủ dự án: "hãy mở hũ luôn đi"). Đóng lại: trang admin → Game → Keno, hoặc
`game-switch 415 close`.

**Một ván (73 s):** Chuẩn bị 5 s → Đặt cược 35 s → Khoá 3 s → Quay 10 bi 22 s → Trả thưởng 8 s.

Thử theo thứ tự (Chrome, tài khoản `admingame…`):
1. **Vào bàn:** sảnh → Keno. Thấy 20 cửa kèm tỉ lệ (Tài/Xỉu/Chẵn/Lẻ 1:1.95, Điểm 205 1:78, Thủy 1:2.35…), dải vé "MUA VÉ +", cầu 12 ô, 10 bi ván trước.
2. **Cửa phụ:** chọn phỉnh 1K, bấm vài cửa. Phỉnh nằm trên ô, ví giảm ngay.
3. **Mua vé:** "MUA VÉ +" → chọn 2–8 số (nút "Ngẫu nhiên" thêm một số bất kỳ) → bấm nút tiền (+10K, +50K…; bấm nhiều lần thì cộng dồn) →
   (tuỳ) tích "Lưu bộ số khi mua" → **MUA**. Bảng mở sẵn cho vé kế tiếp. Vé 5 số hiện "x400"; vé 6 hoặc 8 số hiện chữ JACKPOT.
4. **Quay bi:** sau khoá, 10 bi rơi lần lượt; số trúng trên vé sáng lên; cửa đã chắc thắng sáng sớm.
5. **Trả thưởng:** phỉnh bay về cửa thắng, "+…" trên vé trúng. Ví đổi ở cuối pha quay (10 bi đã rơi hết) hoặc đầu pha trả thưởng.
6. **Ván sau:** "MUA LẠI n Vé" → (tuỳ ×2) → MUA: mua lại đúng bộ số, đúng tiền (×2 nếu chọn). Nút "bộ số đã lưu" trong bảng chọn số → chọn
   một bộ → bấm tiền → MUA.
7. **Popup:** Lịch sử, Xếp hạng, Lịch sử hũ (trống tới lần nổ đầu: "Chưa có dữ liệu Lịch Sử Hũ"), Thống kê, Người chơi.
8. **Mất mạng:** tắt Wi-Fi vài giây giữa pha cược → client tự vào lại, còn đủ phỉnh và vé.

**Kiểm tiền:** "Lịch sử chơi" ở hồ sơ (sảnh) có một dòng mỗi ván: `#KN… - Đặt Tài(…), Lẻ(…), n vé(…), Kết quả : Tổng …` kèm lãi/lỗ; số dư =
trước − cửa − vé + thắng.

**Trang admin "Chỉnh cầu → Keno"** (Super Admin; chỉ đặt được khi đăng ký công khai đóng):
- Bàn đang chạy: pha + đếm ngược, tiền thật từng cửa, vé theo loại 2…8 số, người cược thật; bi chỉ hiện khi ván đã khoá.
- **Đặt 10 bi:** bấm 10 số trên lưới 40 → thấy "Nhà cái ±…" của bộ đó trên tiền thật của ván đang chạy (tính bằng chính luật game); "Nhà lời
  nhất" chọn sẵn bộ có lợi nhất trong 2.000 lần quay. **Đặt bộ 10 bi** ⇒ áp ở lần chốt cược tới, thứ tự rơi ngẫu nhiên; "Huỷ" để bỏ.
- Bộ làm một vé 6 hoặc 8 số trúng đủ (hũ) bị lần chốt huỷ và ván quay ngẫu nhiên; trang hiện lý do.
- **Auto thua:** kéo % rồi Lưu (mỗi ván có tiền thật, theo % đó lấy bộ nhà cái giữ nhiều nhất trong 2.000 lần quay; bộ đã đặt được ưu tiên).

**Bàn ảo (chỉ hiển thị):** tên đám đông ngồi ghế và cược (phỉnh bay từ ghế), phỉnh của đám đông bay vào các cửa ("a"), ô soi số đếm cả vé của đám đông,
khách chat vài câu và hiện mặt cười, "Xếp hạng" có thêm tên ảo cạnh người thật. Không có dòng DB hay bút toán nào cho khách; tắt riêng chat / top ảo bằng
`KENO_BOTS_CHAT_ENABLED=false`, `KENO_VIRTUAL_TOP_ENABLED=false` trong `.env`. Số lượng là đề xuất: chủ dự án xem rồi chỉnh.

**Hũ JP6 / JP8 (bước I — LAB, Mô hình A bản 2; `THIET-KE-KENO.md` §4.15):** hai hũ, mã 4156 (JP6) và 4158 (JP8); mầm 50 tr / 500 tr, mỗi ván góp 1 %
tiền vé 6 số / 8 số (vé người thật và vé bàn ảo), không trần. **Không bao giờ tự nổ**: ván thường vẫn né mọi vé hũ.
- **Bật:** `deploy/compose.yml` dòng `Jackpot__Games__415__Enabled: "false"` → `"true"` rồi deploy (cần đăng ký công khai đóng — production đang đóng). Trang
  admin Keno, khối "Hũ JP6 · JP8", hiện "đang bật". Tắt: về `"false"`. Bật xong, bài `BauCuaLocThuComposeTests` (danh sách game có hũ) phải thêm 415.
- **Nổ thử trên vé của mình:** mua một vé **6 số** trong pha cược → trang admin Keno → "Nổ JP6 ván này" (hoặc
  `docker exec platform-worker-1 dotnet Platform.Worker.dll jackpot-pop 415 --gate 6 --by <tên>`; JP8: `--gate 8` và vé 8 số). Lúc chốt cược, bộ bi
  chứa trọn 6 số của vé (vé người thật trước; không có thì vé của bàn ảo). Thấy: khi bi rơi vé hiện hoạt cảnh JACKPOT; đầu pha trả thưởng **màn hũ** với
  số tiền và 6 bi, **bảng tin hũ** ghi tên người trúng; ví cộng phần hũ (nhà cái trả qua sổ cái, trước quyết toán ván); đồng hồ JP6 về mầm; "Lịch sử hũ"
  có dòng MAJOR (JP8 là GRAND) với dòng của mình tô sáng.
- **Chia:** mọi vé cùng bậc trúng trọn chia hũ theo tiền vé (làm tròn xuống, phần lẻ cho dư lớn nhất) — vé của mình và vé khách ảo trúng cùng lúc thì chia nhau.
- **Lệnh nổ bị huỷ (trang admin hiện lý do):** đã đặt 10 bi cho ván (đặt bi đi trước); ván không có vé bậc đó; mọi vé bậc đó chứa trọn một vé bậc kia của
  người chơi (vd. vé 8 số chứa vé 6 số của chính mình — nổ JP8 thì vé 6 số trúng trọn mà JP6 không nổ); ván đã nổ hũ kia (mỗi ván một lần nổ). Lệnh nổ sẽ
  nổ thì auto thua nhường ván đó.
- `jackpot-status 4156` / `4158` (mã hũ, không phải gid) cho thấy hũ và 10 lệnh gần nhất; dòng "on/off" của lệnh này đọc công tắc của mã hũ (không đặt) —
  xem bật/tắt ở trang admin.

**Lưu ý:**
- Hai tab cùng tài khoản đánh số vé riêng: tab sau mua trùng số thứ tự vé thì bị từ chối (không mất tiền).
- Pha khoá chỉ 3 s: nếu máy chủ bận đúng lúc đó (vd. vừa khởi động lại), client có thể hiện "đang kết nối" một lần cuối pha khoá rồi tự trở
  lại — tiền không ảnh hưởng.
