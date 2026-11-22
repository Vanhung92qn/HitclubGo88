# Kế hoạch nền tảng — ĐÃ DUYỆT & ĐANG THỰC THI (hồ sơ kiến trúc nền)

Ngày lập: 2026-10-05. **Trạng thái (cập nhật 2026-10-25): kế hoạch ĐÃ DUYỆT và đã thực thi tới P7 (bot / đám đông / nén sổ);
đang làm P8 (trang quản trị).** Đây là hồ sơ KIẾN TRÚC NỀN — tiến độ chi tiết ở `docs/NHAT-KY.md`, vận hành ở
`docs/VAN-HANH.md`, bản đồ docs ở `docs/README.md`. Chính sách sandbox (tính năng can thiệp được phép): `docs/TINH-NANG-CHO-PHEP.md`.
Bằng chứng nền: `docs/KIEM-CHUNG-HE-CU.md` (hệ cũ) · `docs/HOP-DONG-CLIENT-TONG-QUAN.md` (client).

---

## 0. Tóm tắt một trang

**Ba phát hiện làm thay đổi lựa chọn công nghệ ban đầu** (chi tiết + `file:dòng` ở mục 1):

1. **Client không nói SignalR.** Nó mở WebSocket thô và gửi mảng `[type, zone, …]` — chính là phong bì
   "Simms". Và nó **mặc định MessagePack**; JSON chỉ bật khi URL trang có `?useWSJson=true`, còn app
   native thì **luôn** MessagePack. ⇒ Bỏ SignalR, dùng WebSocket của Kestrel + bộ mã phong bì tự viết,
   hỗ trợ **cả MessagePack lẫn JSON ngay từ đầu**.
2. **Đăng nhập bắt buộc vá client.** Khoá công khai RSA dùng để mã hoá mật khẩu nằm **cứng trong thư viện
   đăng nhập đã bị làm rối** của client; backend không cấp khoá qua cấu hình được.
3. **VPS hiện để ngỏ**: root đăng nhập bằng mật khẩu, tường lửa tắt, mật khẩu đã nằm trong lịch sử chat.

**Kiến trúc đề xuất (5 dòng):**
- Một VPS, **modular monolith** chạy 3 tiến trình ứng dụng: `api` (REST, không trạng thái) · `gamehost`
  (WebSocket + bàn/ván) · `worker` (outbox, việc theo ngày, đối soát); cộng `postgres`, `caddy`, `migrator`.
- **Một database PostgreSQL 18**, tách schema. **Sổ kép**: mỗi giao dịch tiền là một tập bút toán tổng = 0,
  kiểm bằng ràng buộc lúc `COMMIT`; `CHECK` số dư; `UNIQUE` khoá chống trùng; outbox cùng giao dịch.
- **Cả một ván quyết toán trong MỘT giao dịch** — trạng thái "tiền đang treo" của hệ cũ biến mất khỏi thiết kế.
- Ván ghi bền (dòng `game.round` + tiền ký quỹ trong sổ); chết giữa ván ⇒ khởi động lại tự huỷ-hoàn đúng một lần.
- Redis **hoãn** tới khi có số đo cần (lý do ở mục 2).

**Lộ trình**: P0 khung triển khai → P1 sổ cái → P2 client khởi động → P3 đăng nhập → P4 cổng real-time + sảnh →
P5 game #1 → P6 khung game + game #2 → P7 bot/quan sát/vận hành → P8 quản trị + đại lý + cấp xu (lab: chỉ xu ảo).
Mỗi pha có tiêu chí "xong" bằng **hiện vật** và **phép đột biến** chứng minh chốt kiểm biết kêu.

**Cần bạn trả lời trước khi bắt đầu P0**: câu Q1–Q4 ở mục 8.

---

## 1. Kết quả đọc — những gì quyết định thiết kế

| # | Sự thật | Bằng chứng | Hệ quả |
|---|---|---|---|
| 1 | Phong bì WebSocket là **mảng** `[type, zone, …]`, zone `"Simms"` / `"MiniGame"` | `GameNetworkHandler.ts:102`, `MiniGameNetworkHandler.ts:82`, `Define.ts:1138-1154` | Không SignalR. Bộ mã phong bì riêng |
| 2 | **MessagePack mặc định**; JSON chỉ qua tham số URL; native luôn MessagePack | `GameConfigManager.ts:326-338`, `GameNetworkHandler.ts:42-45,107-119`; thư viện `@msgpack/msgpack` đóng gói sẵn | MessagePack có từ P4, không phải "sau này" |
| 3 | Khoảng **35 kết nối WebSocket** khác nhau; game của ta chủ yếu ở 2 zone `Simms` + `MiniGame` | `docs/HOP-DONG-CLIENT-TONG-QUAN.md` mục 4 | Cổng real-time thiết kế theo **zone cắm thêm** |
| 4 | Mã lệnh game bài **va nhau** và khung trong phòng không mang mã game | `Define.ts:1297` vs `AloneLiengMessageCode.ts:22` | Định tuyến theo phòng → game → lệnh. Một tiến trình phục vụ mọi game |
| 5 | Mã hoá lá bài của client **trùng** `Card.cs` mang sang | `MauBinh_CardLib.ts:46-52` | Dùng lại được tầng lá bài |
| 6 | Luật mang sang được hiệu chỉnh theo client **Go88**; client Sunwin **không có Ba Cây** | `docs/KIEM-CHUNG-HE-CU.md` mục 4 | Mỗi game phải đối chiếu lại với bundle Sunwin trước khi dùng |
| 7 | Khoá RSA đăng nhập nằm trong thư viện bị làm rối, không qua cấu hình | `AuthenHandler.ts:52-62`, `auth-lib-prod.es.ts:253,353-363` | Vá client #1 (câu Q14) |
| 8 | Client gửi token thô trong `Authorization` (không `Bearer`) | `GameHTTPNetwork.ts:145,246,410` | Bộ xác thực tự viết, không dùng mặc định của JwtBearer |
| 9 | Đã có bằng chứng client chạy với **một origin + đường dẫn** | `mock/doc_lap.py` dòng 1-37 | Một tên miền, một chứng chỉ, không CORS |
| 10 | Mặt REST ~**75 lệnh** | `docs/HOP-DONG-CLIENT-TONG-QUAN.md` mục 2 | Làm theo pha; lệnh chưa làm trả hình dạng lỗi đã định nghĩa |
| 11 | VPS: Ubuntu 24.04.5 · **8 vCPU Ryzen 7 5800X · 15 GiB RAM · không swap · 87 GB đĩa** · chưa có Docker · chỉ mở cổng 22 · `PermitRootLogin yes` + `PasswordAuthentication yes` · ufw tắt | đo bằng SSH chỉ-đọc ngày 2026-10-05 | Một máy ⇒ monolith; làm cứng ngay ở P0 |
| 12 | DNS **wildcard**: `*.varder4.online → 51.79.193.45` | `nslookup` | Tên miền con tuỳ ý khi cần |
| 13 | Hệ cũ dựa vào giao dịch **xuyên database** | `eCardGame.LiengDB/…/dbo.SP_Transaction_Exchange.sql:56-71` | Xác nhận quyết định "một database" |

---

## 2. Phản biện công nghệ — giữ / đổi / thêm

| Hạng mục | Bạn chọn | Đề xuất | Lý do |
|---|---|---|---|
| Real-time | SignalR, JSON | **WebSocket của Kestrel + bộ mã phong bì Simms**, MessagePack **và** JSON | Sự thật #1, #2. SignalR đòi bắt tay và khung riêng mà client không biết; ép JSON thì app native không vào được |
| MessagePack | Chưa dùng | **Dùng ngay ở P4** (`MessagePack-CSharp`) | Không có nó, client thật (không có `?useWSJson`) không vào được sảnh |
| Redis | Cache, backplane, khoá | **Hoãn.** Thêm lại khi có ≥ 2 instance cần chia sẻ trạng thái nóng (presence, fan-out) | Backplane chỉ để phục vụ SignalR (đã bỏ). Khoá đúng-sai nằm ở PostgreSQL (khoá dòng, `UNIQUE`). Một VPS, một `gamehost` ⇒ trạng thái nóng nằm trong tiến trình. Báo thức outbox dùng `LISTEN/NOTIFY`. Hệ cũ: Redis là nguồn sự cố có thật — bật AOF sai thứ tự làm mất 7.046.437 key còn 28; và suýt có lỗi "không ván nào vào sổ" vì bản 3.2 không có Streams (bắt được khi chạy thử, `HopThuRedis.cs:10-17`) |
| EF Core cho ghi | Dùng | Dùng cho **lược đồ + migration + ghi thông thường**. Riêng **đường post sổ cái**: SQL tường minh qua Npgsql, chung giao dịch | Cần `INSERT … ON CONFLICT DO NOTHING RETURNING`, `UPDATE … RETURNING`, `SELECT … ORDER BY id FOR UPDATE` — đọc là thấy đúng-sai; không có change-tracker hay chiến lược tự chạy lại ẩn trên đường tiền. Vẫn là C#, vẫn không có stored procedure |
| Dapper | Đọc nặng | Giữ | — |
| PostgreSQL | Một DB, schema | Giữ — **PostgreSQL 18** | Sự thật #13 |
| Caddy | Giữ | Giữ; **một origin** `https://varder4.online` + đường dẫn | Sự thật #9; CSP `connect-src` khoá client chỉ được nói chuyện với origin của ta (xem rủi ro R12) |
| Orleans / RabbitMQ / YARP | Chưa | Đồng ý chưa | Thiết kế sẵn sàng: không static, mọi trạng thái sau interface |
| Kiểm thử | xUnit + fuzz | **xUnit v3** + PostgreSQL thật trong container test + kiểm thuộc tính (property-based) + kịch bản chết giữa chừng | Quy tắc `CLAUDE.md` mục 4 |
| Quan sát | — | OpenTelemetry + log JSON có cấu trúc; bảng điều khiển nhẹ ở P7 | Rẻ RAM, đủ cho một VPS |
| Sao lưu | — | **WAL liên tục + bản nền** ra kho ngoài VPS (pgBackRest hoặc WAL-G), diễn tập khôi phục định kỳ | Một VPS = một điểm hỏng; đây là dữ liệu tiền |

**Về tải**: đỉnh hệ cũ ≈ 10 lượt cược/giây (99% là bot). Mục tiêu đo ở P5 trên chính VPS này: ≥ 500 giao dịch
tiền/giây và ≥ 5.000 socket đồng thời — gấp 50 lần đỉnh cũ, dư cho tăng trưởng. Đường mở rộng khi số đo đòi:
(1) nâng VPS; (2) tách `gamehost` theo họ game (cùng image, khác cấu hình); (3) bản sao đọc PostgreSQL cho báo cáo.

---

## 3. Kiến trúc

### 3.1 Container trên một VPS (15 GiB RAM, không swap)

| Container | Vai trò | Trần RAM đề xuất |
|---|---|---|
| `caddy` | TLS tự động, định tuyến, phục vụ bản web client + bundle | ~~256 MB~~ **3 GB** (đo P4.0: ~110 KiB mỗi WebSocket; 20.000 socket = 2,16 GiB) |
| `postgres` | Database duy nhất | 6 GB (`shared_buffers` ≈ 2 GB) |
| `migrator` | Chạy migration một lần rồi thoát, **trước** khi ứng dụng khởi động | — |
| `api` | REST không trạng thái | 768 MB |
| `gamehost` | WebSocket, phiên, bàn/ván | 2 GB |
| `worker` | Chuyển outbox, việc theo ngày nghiệp vụ, đối soát | 512 MB |

Cộng ≈ 10 GB, chừa ~5 GB cho hệ điều hành và đột biến. Đề xuất thêm **swap 4 GB** (`swappiness` thấp) để lỗi
bộ nhớ không thành OOM-kill giết PostgreSQL. Chỉ `caddy` mở cổng ra ngoài (80/443); mọi thứ khác trong mạng nội bộ Docker.

### 3.2 Định tuyến một origin

| Đường dẫn | Tới | Ghi chú |
|---|---|---|
| `/` | tệp tĩnh: `index.html`, `endpoints.json`, `cau-hinh/swebv363.json`… (bản phát hành client, công khai) | bản web client — **không còn `sw.js`** (bỏ ở P2) |
| `/rs/` | tệp tĩnh: `bundles/bundle_config.json`, `bundles/<tên>-<md5>/…` → `assets/<tên>/…` | `rs_domain = "./rs/"` (tương đối) |
| `/gw/` | `api` | **mọi REST**: `distributor`, `acs`, `services.{sa, paygate, mission, ca}` = `/gw/sa/`, `/gw/paygate/`, `/gw/mission`, `/gw/ca/` (P3: không còn `gw/auth/*` — vá client #1 bỏ OAuth/iframe, đăng nhập là lệnh của `/id`) |
| `/id`, `/api100/` | `api` | `endpoints.json` đặt `api100 = "/api100"` (tương đối) để client không tự suy tên miền con |
| `/ws/…` | `gamehost` | URL tuyệt đối do `get-bid` sinh (`/ws/cardgame`, `/ws/cardgame-json`, `/ws/minigame`…) |

Đã dựng ở P2 (2026-10-05): cấu hình tĩnh dùng đường dẫn **tương đối** — một bản phát hành chạy trên mọi tên miền; chỉ
`get-bid` sinh URL tuyệt đối (WebSocket bắt buộc) từ `Platform:PublicOrigin`. Nguồn sự thật: `deploy/caddy/Caddyfile`,
`deploy/client/swebv363.template.json`, `backend/src/Platform.Api/ClientConfig/`.

Đổi sang tên miền con về sau chỉ là đổi cấu hình (DNS wildcard đã có).

### 3.3 Module và luật phụ thuộc

`Core` (thuần) ← `Infrastructure` ← các host (`Api`, `GameHost`, `Worker`, `Migrator`). Module nghiệp vụ là
**namespace** trong cùng project (không đẻ project cho từng module): `Ledger`, `Identity`, `ClientConfig`,
`Lobby`, `Games.*`. Luật phụ thuộc được **kiểm tự động** (test kiến trúc), ví dụ: `Core` không tham chiếu
`Infrastructure`; module game chỉ thấy cổng `ILedger`, không thấy bảng sổ.

### 3.4 Cổng real-time (`gamehost`)

- Nhận WebSocket ở `/ws/<tên>`, bắt buộc `?token=` (client tự gắn, `GameNetworkHandler.ts:28-30`). **Đã dựng ở P3:**
  `?token=` là `wsToken` = **mã nhận diện phiên** (không phải khoá bí mật, vì tab mở lại không làm mới nó —
  `LobbyViewController.ts:865-901`): trước khi nâng cấp chỉ kiểm phiên còn sống; danh tính lấy từ `signature` trong khung
  `LogIn`. Chi tiết: `docs/HOP-DONG-DANG-NHAP.md` §4.
- **Bộ mã**: khung nhị phân ⇒ MessagePack; khung văn bản ⇒ JSON; trả lời cùng loại khung với chiều đến (theo **từng khung** —
  client đổi bộ mã giữa chừng được).
  Chiều vào đọc thành cây giá trị rồi ánh xạ sang lệnh có kiểu theo (zone, phòng → game, `cmd`). Chiều ra là DTO
  có **tên ô khai báo tường minh**; không bao giờ đọc ngược DTO chiều ra.
- Mỗi kết nối một **hàng gửi có giới hạn**; client chậm làm đầy hàng ⇒ ngắt client đó, không bao giờ làm nghẽn bàn.
- Mỗi người chơi **một phiên đăng nhập sống** (một thiết bị/trình duyệt); các tab cùng trình duyệt dùng chung phiên đó và chơi
  song song; đăng nhập nơi khác ⇒ phiên cũ bị thu hồi, socket của nó nhận `LogOut` lý do `4` (chốt D1 2026-10-06 — bản cũ "mỗi
  tài khoản một phiên trên mỗi zone" bị bỏ vì client ghi cờ đăng nhập vào localStorage chung mọi tab: `docs/THIET-KE-P4.md` §4.5).
- Mỗi bàn/phiên ván là một **actor**: một vòng đọc `Channel<T>` duy nhất, xử lần lượt; đồng hồ ván là thông điệp
  tự gửi. Actor gọi sổ cái và **chờ** kết quả ngay trong lượt (đơn giản, đúng; độ trễ ~ mili-giây).

### 3.5 Vòng đời ván và độ bền

> **Tài Xỉu (P5) làm khác ở bốn chỗ, đã duyệt 2026-10-09** (`docs/THIET-KE-P5.md` §10.2):
> - cược gom lô, một giao dịch mỗi lô;
> - thêm bước đóng cược không có tiền (đóng băng cược + xúc xắc + kết quả lưu) trước quyết toán;
> - quyết toán chạy lúc client lộ kết quả;
> - khôi phục và `SIGTERM` theo bảng §4.8 của bản đó: chạy tiếp hoặc trao quyền giữa ván; chỉ huỷ-hoàn khi lỡ giờ đóng cược
>   hoặc không bản nào nhận quyền.
>
> Các gạch dưới đây vẫn là nguyên tắc chung.

- Mở ván ⇒ chèn `game.round` (trạng thái `open`).
- Cược (game cân cửa như Tài Xỉu) ⇒ **một giao dịch**: trừ ví người chơi, cộng tài khoản ký quỹ của ván, chèn
  `game.bet`. Khoá chống trùng theo (ván, người chơi, số thứ tự lệnh).
- Quyết toán ⇒ **một giao dịch**: ký quỹ → người thắng / nhà cái (phế); `game.round` sang `settled` **trong
  cùng giao dịch** ⇒ "ván đã chốt" và "tiền đã đi" không bao giờ lệch nhau.
- Game bài chốt-cuối-ván (không ký quỹ): tiền chỉ đi một lần lúc quyết toán, số thu tính **trong** giao dịch
  với dòng đã khoá; thiếu thì thu tối đa có, người thắng nhận theo tỉ lệ (giữ đúng tinh thần đã được kiểm của hệ cũ).
- Khởi động `gamehost` ⇒ quét ván `open`: áp chính sách (đề xuất **huỷ ván + hoàn ký quỹ**, khoá `void:<ván>`).
- 🔴 **Quyết toán và huỷ-hoàn loại trừ nhau bằng cấu trúc**: cả hai đều đổi trạng thái bằng
  `UPDATE game.round SET status = … WHERE id = … AND status = 1` trong **cùng** giao dịch với tiền; bên về sau nhận 0 dòng
  ⇒ huỷ toàn bộ giao dịch của mình. (Hệ cũ: job hoàn tiền đọc trạng thái bằng `NOLOCK` rồi đặt lại vô điều kiện ⇒ vừa trả
  thưởng vừa hoàn cược — `docs/KIEM-CHUNG-HE-CU.md` mục 6.2.)
- `SIGTERM` (deploy) ⇒ ngừng mở ván mới, cho ván dở chạy hết trong hạn (vd. 90 giây), quá hạn thì huỷ-hoàn rồi mới thoát.

### 3.6 Sổ cái — hợp đồng C#

```csharp
// Core — pure contract
public interface ILedger
{
    // Postings are fixed by the caller (deposit, bet, transfer...).
    Task<PostingResult> PostAsync(LedgerCommand command, CancellationToken ct);

    // Amounts depend on balances read under lock (settle-at-end games).
    // `compute` must be pure and deterministic; it is not called when the key already exists.
    Task<PostingResult> PostComputedAsync(
        IdempotencyKey key, TransactionKind kind, IReadOnlyCollection<AccountId> accountsToLock,
        Func<IReadOnlyDictionary<AccountId, long>, IReadOnlyList<Posting>> compute,
        CancellationToken ct);
}
// PostingResult.Status: Applied | AlreadyApplied (same key, same intent).
// Retry with the SAME key ONLY on: OutcomeUnknown (may have been applied) | Unavailable (transient, nothing applied).
// Everything else is final and applied nothing: InsufficientFunds, IdempotencyConflict, InvariantViolation (a bug)...
```

> Hợp đồng lỗi đã **đảo lại** sau vòng soát 2 (2026-10-05): trước đó "mọi lỗi không có tên đều là gửi lại", nên một
> lỗi không bao giờ qua được (tài khoản không tồn tại, vượt 2^53, sai loại giao dịch phát xu) sẽ bị gửi lại mãi mãi.
> Giờ lỗi lạ là **lỗi cuối** — dừng và hiện ra. Nguồn sự thật: phần `remarks` của `ILedger` trong
> `backend/src/Platform.Core/Ledger/ILedger.cs`.

Trình tự trong **một** giao dịch: `INSERT ledger.transaction … ON CONFLICT (idempotency_key) DO NOTHING RETURNING id`
→ nếu xung đột: đọc kết quả cũ, so `intent_hash` (khác ⇒ ném `IdempotencyConflict`) → nếu mới: khoá các
tài khoản theo `id` tăng dần bằng `FOR NO KEY UPDATE` (`ledger.lock_accounts`) → `INSERT ledger.entry` (trigger
`BEFORE` chỉ tính `balance_after`/`account_seq`; trigger `AFTER ROW` là chỗ **duy nhất** đổi số dư) → `INSERT
outbox.message` → `COMMIT` (ràng buộc tổng-bằng-0 chạy ở đây) → **sau** `COMMIT` mới `NOTIFY` đánh thức outbox.
Vai trò runtime **không** có quyền `UPDATE` số dư. Bản đã dựng (nguồn sự thật, thay cho phác thảo ở mục 5):
`backend/src/Platform.Infrastructure/Persistence/Sql/V002_ledger_foundation.sql` và
`backend/src/Platform.Infrastructure/Ledger/PostgresLedger.cs`.

### 3.7 Outbox

Bảng trong cùng DB, chèn cùng giao dịch. `worker` lấy theo lô bằng `FOR UPDATE SKIP LOCKED`, được đánh thức tức
thì bằng `LISTEN/NOTIFY` (gửi **sau** `COMMIT`, trong giao dịch riêng: `NOTIFY` trong giao dịch tiền lấy một khoá toàn
cụm lúc `COMMIT` và xếp hàng mọi commit), có quét định kỳ phòng mất báo thức. Bản tin chỉ mang `transactionId`
và số liệu để tiện; bên nhận cần sự thật thì **đọc lại sổ cái** theo `transactionId`.
Bên nhận idempotent theo mã bản tin. Dùng cho: lịch sử/đọc nhanh, thông báo hũ, xuất kiểm toán, và (P4) đẩy số dư: bộ nhận
đọc lại sổ rồi phát lên bus. Outbox giao mỗi bản tin cho **một** bên nhận nên không phát tán được tới nhiều `gamehost`: đá phiên
và mọi thứ cần tới mọi `gamehost` đi qua **bus `LISTEN/NOTIFY` + lượt quét định kỳ** (`docs/THIET-KE-P4.md` §4.4–4.5).

### 3.8 Định danh

- Mật khẩu băm bằng `PasswordHasher` có sẵn của .NET (PBKDF2-SHA512) — không thêm thư viện.
- **Đã dựng ở P3 (khác phác thảo):** cả bốn thông tin xác thực là chuỗi **ngẫu nhiên**, DB chỉ giữ băm SHA-256 — không có
  khoá ký nào phải giữ, thu hồi có hiệu lực ngay (đăng xuất, khoá tài khoản). Access token 15 phút; refresh token xoay ở
  `loginToken`, dùng lại sau 60 s ⇒ thu hồi cả phiên, KHÔNG xoay ở `refreshToken` (client giữ cái cũ); `signature` là khoá
  xác thực socket (client gửi lại `info` đã tự serialize — không ký được). Phiên: 30 ngày tuyệt đối, 7 ngày không dùng.
  Hợp đồng: `docs/HOP-DONG-DANG-NHAP.md`.
- Tạo tài khoản người chơi, các tài khoản sổ cái của họ (`main`, `safe`) **và xu tặng** trong **một** giao dịch
  (`PostgresLedger.PostWithinAsync`: module khác ghi bảng của mình bên trong giao dịch của sổ cái; P5 dùng lại cho trạng thái
  ván + quyết toán).
- Loại tài khoản người/bot là **cột tường minh** ở cả `identity` lẫn `ledger`.
- Chặn đăng ký tên có tiền tố mà client xử riêng (vd. `dealer_` — `MiniGameNetworkHandler.ts:24-34` đổi hành vi theo tên).
- Giới hạn tần suất đăng nhập bằng bộ giới hạn có sẵn của ASP.NET Core.

### 3.9 Thời gian

`TimeProvider` tiêm vào mọi nơi; lưu `timestamptz`; một lớp `BusinessCalendar` duy nhất đổi thời điểm sang ngày
nghiệp vụ theo `Asia/Ho_Chi_Minh`. Tiến trình tra múi giờ ngay lúc khởi động, không được thì thoát với mã lỗi.

### 3.10 Triển khai và vận hành

- Mã nguồn lên VPS qua git; `deploy.sh`: kéo mã → build image trên VPS → chạy `migrator` → `api`/`worker` → `gamehost` (xả êm) → kiểm khói.
- Bí mật: `.env` (quyền 600) + thư mục khoá gắn chỉ-đọc vào container. Không bao giờ trong repo.
- Bản web client: `rsync` + bảng băm `sha256` vào thư mục phiên bản; đổi liên kết `current` để chuyển phiên bản tức thì, quay lui tức thì.
- Sao lưu: WAL liên tục + bản nền ra kho ngoài; diễn tập khôi phục **bằng hiện vật** (khôi phục ra DB nháp, đếm, chạy đối soát).

---

## 4. Cấu trúc solution

```
backend/
  Platform.slnx                     (tên tạm — đổi trước P0 nếu bạn có tên sản phẩm)
  global.json                       ghim SDK .NET 10
  Directory.Build.props             net10.0 · Nullable · TreatWarningsAsErrors · analyzers
  Directory.Packages.props          ghim phiên bản tập trung
  src/
    Platform.Core/                  THUẦN: tiền, khoá chống trùng, loại tài khoản, lịch nghiệp vụ, cổng ILedger…
    Platform.Infrastructure/        EF Core (DbContext + migration) · Npgsql (post sổ) · Dapper (đọc) · outbox · khoá ký
    Platform.Protocol/              phong bì Simms · bộ mã MessagePack/JSON · DTO dây có tên ô tường minh
    Platform.Api/                   host REST
    Platform.GameHost/              host WebSocket: phiên, zone, actor bàn/ván
    Platform.Worker/                outbox · việc theo ngày · đối soát
    Platform.Migrator/              chạy migration rồi thoát
    Games/
      Games.Abstractions/           vòng đời ván · "ý định quyết toán" → lệnh sổ cái
      Games.Cards/                  lá bài, bộ bài (RNG mật mã) — từ `_ke-thua`, dịch tên
      Games.<Game1>/                luật thuần + actor ván
  tests/
    Platform.Core.Tests/            unit thuần — chạy được ngay trên máy Windows này
    Platform.Architecture.Tests/    luật phụ thuộc
    Platform.Protocol.Tests/        khung vàng ở cả hai bộ mã
    Platform.Ledger.Tests/          PostgreSQL thật: ràng buộc, chống trùng, đua, chết giữa chừng, fuzz
    Platform.Api.Tests/             endpoint + PostgreSQL thật
    Platform.E2E/                   client thật (Playwright) với cả stack
    Games.<Game1>.Tests/
deploy/
  compose.yml                       caddy · postgres · migrator · api · gamehost · worker
  compose.test.yml                  postgres-test (tmpfs) · tests
  .env.example · caddy/Caddyfile · postgres/postgresql.conf
  scripts/                          bootstrap-vps · deploy · backup · restore-drill
```

---

## 5. Lược đồ tầng tiền (phác thảo — chốt chi tiết ở P1)

> 🔴 **Đã chốt ở P1 — phác thảo dưới đây chỉ còn giá trị lịch sử.** Bản thật khác ở chỗ quan trọng: vai trò runtime
> **không** có quyền `UPDATE` số dư (số dư chỉ đổi trong trigger `AFTER ROW` của `ledger.entry`, hàm `SECURITY DEFINER`
> thuộc vai trò `NOLOGIN` `ledger_definer`); có `account_seq` (chuỗi liền mạch từng tài khoản), `created_xid xid8`
> (bút toán phải cùng giao dịch DB với dòng `transaction`), cờ `singleton` cho tài khoản hệ thống (id cao nhất ⇒ khoá
> sau cùng). Nguồn sự thật: `backend/src/Platform.Infrastructure/Persistence/Sql/V002_ledger_foundation.sql`.

```sql
-- Schemas: ledger · outbox · identity · game · config · audit
-- Roles: platform_owner (DDL, migrator) · platform_app (runtime) · platform_read (reports)

CREATE TABLE ledger.account_kind (           -- CLOSED list
  code           smallint PRIMARY KEY,
  name           text     NOT NULL UNIQUE,
  allow_negative boolean  NOT NULL,
  UNIQUE (code, allow_negative)
);
-- player_main · player_safe · player_table_stack · bot_main · bot_treasury · round_escrow
-- house_rake · house_capital(allow_negative) · jackpot_real · jackpot_promo · promo_budget
-- coin_issuance(allow_negative): the ONLY source of virtual coins in the lab phase
--   (faucet grants + approved manual credits); its balance = minus the total coins in circulation

CREATE TABLE ledger.account (
  id             bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
  kind           smallint NOT NULL,
  allow_negative boolean  NOT NULL,
  owner_id       bigint,                     -- user / bot / table / round, depending on kind
  asset          smallint NOT NULL DEFAULT 1,
  balance        bigint   NOT NULL DEFAULT 0,
  created_at     timestamptz NOT NULL DEFAULT now(),
  FOREIGN KEY (kind, allow_negative) REFERENCES ledger.account_kind (code, allow_negative),
  CONSTRAINT ck_account_non_negative CHECK (allow_negative OR balance >= 0),
  CONSTRAINT ck_account_js_safe CHECK (balance BETWEEN -9007199254740991 AND 9007199254740991),
  CONSTRAINT uq_account_owner UNIQUE NULLS NOT DISTINCT (kind, owner_id, asset)
);

CREATE TABLE ledger.transaction (
  id              bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
  idempotency_key text     NOT NULL,
  kind            smallint NOT NULL,          -- bet · settle · void_refund · deposit · withdraw_* · transfer · safe_* · bot_fund · adjustment
  intent_hash     bytea    NOT NULL,          -- sha256 of the canonical intent
  reference_kind  smallint,
  reference_id    bigint,
  created_at      timestamptz NOT NULL DEFAULT now(),
  CONSTRAINT uq_transaction_key UNIQUE (idempotency_key),
  CONSTRAINT ck_transaction_key CHECK (length(idempotency_key) BETWEEN 8 AND 200)
);

CREATE TABLE ledger.entry (
  id             bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
  transaction_id bigint NOT NULL REFERENCES ledger.transaction (id),
  account_id     bigint NOT NULL REFERENCES ledger.account (id),
  amount         bigint NOT NULL CHECK (amount <> 0),
  balance_after  bigint NOT NULL,
  created_at     timestamptz NOT NULL DEFAULT now()
);
CREATE INDEX ix_entry_account     ON ledger.entry (account_id, id);
CREATE INDEX ix_entry_transaction ON ledger.entry (transaction_id);

-- Invariant only (no business logic): entries of a transaction sum to zero, checked at COMMIT.
CREATE CONSTRAINT TRIGGER trg_entry_balanced AFTER INSERT ON ledger.entry
  DEFERRABLE INITIALLY DEFERRED FOR EACH ROW EXECUTE FUNCTION ledger.assert_transaction_balanced();
-- Companion: every ledger.transaction must own at least two entries (deferred, same mechanism).

-- Append-only by permission: platform_app has no UPDATE/DELETE/TRUNCATE on ledger.transaction / ledger.entry;
-- on ledger.account it may UPDATE only the balance column.

CREATE TABLE outbox.message (
  id           bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
  topic        text  NOT NULL,
  payload      jsonb NOT NULL,
  created_at   timestamptz NOT NULL DEFAULT now(),
  available_at timestamptz NOT NULL DEFAULT now(),
  attempts     int   NOT NULL DEFAULT 0,
  processed_at timestamptz,
  last_error   text
);
CREATE INDEX ix_outbox_pending ON outbox.message (available_at, id) WHERE processed_at IS NULL;

CREATE TABLE game.round (
  id                bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
  game_id           smallint NOT NULL,        -- client gid (100 Tai Xiu, 1 Tien Len…)
  table_id          bigint,
  status            smallint NOT NULL,        -- 1 open · 2 settled · 3 voided
  opened_at         timestamptz NOT NULL DEFAULT now(),
  closed_at         timestamptz,
  settlement_tx_id  bigint REFERENCES ledger.transaction (id),
  outcome           jsonb,
  CONSTRAINT ck_round_settled_has_tx CHECK (status <> 2 OR settlement_tx_id IS NOT NULL)
);
CREATE INDEX ix_round_open ON game.round (game_id) WHERE status = 1;
-- game.bet (round_id, account_id, selection, amount > 0, ledger_tx_id) — written in the bet's ledger transaction.
```

**Bất biến đối soát** (job ở `worker`, có cảnh báo): `Σ balance` mọi tài khoản = 0 · mỗi tài khoản
`balance = Σ entry.amount` · mỗi giao dịch tổng = 0 · ván `settled` có ký quỹ = 0 · không có ván `open` quá hạn.

---

## 6. Lộ trình — mỗi pha có tiêu chí xong bằng hiện vật

> "Xong" của mọi pha = test xanh + **phép đột biến đã chạy và được ghi lại** + `docs/NHAT-KY.md` cập nhật +
> chạy trên VPS + kiểm bằng hiện vật. Không sang pha sau khi pha trước chưa đạt.

### P0 — Khung repo và triển khai (chưa có nghiệp vụ)
Việc: repo git; `.gitattributes` / `.editorconfig` / `global.json` / `Directory.*.props`; khung solution rỗng +
test kiến trúc; Dockerfile nhiều tầng; `compose.yml` có healthcheck, trần RAM, mạng nội bộ; `Caddyfile`;
mỗi dịch vụ có `/health/live` + `/health/ready` (ready = tới được DB **và** tra được múi giờ);
làm cứng VPS (nếu Q1 = có).

| Verify (hiện vật) | Đột biến |
|---|---|
| Trên VPS sạch: `docker compose up -d` → `docker compose ps` toàn `healthy` | — |
| `curl -I https://varder4.online/health` → 200, chứng chỉ hợp lệ | — |
| Quét cổng từ ngoài: chỉ 22/80/443 mở | Tạm mở 5432 trong compose → phép quét phải thấy → hoàn lại |
| Ứng dụng thoát với mã lỗi khi múi giờ sai | Đặt id múi giờ sai qua biến môi trường → container phải chết |
| Test kiến trúc | Thêm tham chiếu cấm (`Core` → `Infrastructure`) trên nhánh nháp → đỏ |
| Tệp `.sh`/`Dockerfile`/`*.yml` là LF | Commit một `.sh` CRLF trên nhánh nháp → phép kiểm đỏ |

### P1 — Sổ cái và sáu bảo đảm (trái tim)
Việc: schema `ledger` + `outbox`; vai trò DB; `ILedger`; ràng buộc tổng-bằng-0; khoá chống trùng + băm ý định;
outbox cùng giao dịch + bộ chuyển; `BusinessCalendar`; job đối soát; kịch bản sao lưu + diễn tập khôi phục.

| Verify (hiện vật) | Đột biến |
|---|---|
| 1.000 lệnh **cùng khoá** song song → đúng 1 dòng `ledger.transaction` (`COUNT(*)`), tiền đi một lần, 999 lệnh trả `AlreadyApplied` cùng kết quả | Bỏ `UNIQUE` → đỏ |
| Cùng khoá, khác số tiền → `IdempotencyConflict`, không đổi gì | Bỏ so băm ý định → đỏ |
| Rút quá số dư → `InsufficientFunds`, **0 dòng** mới ở `transaction`/`entry` (lỗi của SP thế hệ cũ: ghi sổ cả khi thất bại) | Bỏ `CHECK` → đỏ |
| Bút toán lệch tổng → `COMMIT` bị từ chối | Bỏ trigger → đỏ |
| Ngắt kết nối / giết tiến trình ở từng điểm (sau chèn giao dịch, sau từng `UPDATE`, trong `COMMIT`) → bất biến vẫn đúng; gửi lại cùng khoá → đúng một lần | Đặt outbox ngoài giao dịch → đỏ; nuốt exception → đỏ |
| Fuzz 10 phút: 1.000 tài khoản, 64 luồng, chết ngẫu nhiên → mọi bất biến đối soát đúng | Đảo thứ tự khoá dòng → phát hiện deadlock |
| `platform_app` chạy `DELETE FROM ledger.entry` → bị từ chối | Cấp nhầm quyền `DELETE` → đỏ |
| Mốc ngày: 16:59:59.999Z thuộc ngày cũ, 17:00:00Z thuộc ngày mới (00:00 giờ Việt Nam) | Thay múi giờ bằng UTC → đỏ |
| Diễn tập khôi phục: khôi phục ra DB nháp → `COUNT(*)` từng bảng khớp, đối soát xanh | Xoá một dòng trong bản nháp → đối soát phải kêu |
| Số đo nền trên VPS: độ trễ một giao dịch, thông lượng giao dịch/giây (ghi lại số) | — |

### P2 — Client khởi động với backend thật (chưa đăng nhập) — ✅ XONG 2026-10-05 (bằng chứng: `docs/NHAT-KY.md`)
Việc: phục vụ bản web + `endpoints.json` + `cau-hinh/swebv363.json` + `bundle_config.json` + bundle; `acs?command=get-bid`,
`distributor?command=regdis`, `sa` (banner / tin / hộp thư — danh sách rỗng), `api100` công khai, `jackpot/all`, `tracking`;
CSP `connect-src` chỉ origin của ta; khung kiểm đầu–cuối bằng Playwright.

> **Điều chỉnh theo bằng chứng khi làm** (mã client): trước đăng nhập client chỉ gọi `regdis`, `get-bid`, `jackpot/all`
> (+ tracking — đã tắt); `sa` (banner/tin/hộp thư) và các lệnh `api100` khác chỉ chạy **sau** đăng nhập ⇒ chuyển sang P3.
> Không có URL `.invalid` nào chạy trước đăng nhập ⇒ đột biến dùng `api100` rỗng (client tự gọi tên miền con) và dừng API
> trên hệ thật. Client được **sửa** cho hợp server mới (bỏ service worker, script nội tuyến, khoá AES cũ…): `docs/VA-CLIENT.md`.

| Verify | Đột biến |
|---|---|
| Client thật (Chromium không giao diện) tải xong tới màn đăng nhập; nhật ký mạng: **0** yêu cầu tới `.invalid` hay máy lạ, **0** vi phạm CSP | Đổi một khoá cấu hình về rỗng → phép kiểm phải thấy yêu cầu tới `.invalid` |
| Từng endpoint: hợp đồng vàng (tên ô đúng từng ký tự) | Đổi hoa-thường một ô → đỏ |

### P3 — Đăng nhập / định danh
Việc: lập `docs/HOP-DONG-DANG-NHAP.md` từ mã client (`file:dòng`); cặp khoá của ta + **vá client #1**; `gw/auth/authorize`,
`gw/auth/token`, `services.id`: `getTime`, `loginToken`, `loginAccessToken`, `refreshToken`, đăng ký, đăng xuất;
tài khoản sổ cái tạo cùng giao dịch với người dùng. Chuyển từ P2 (chỉ chạy sau đăng nhập): `sa` — banner
(`data.items[].{image,url}`), tin, hộp thư — và các lệnh `api100` sau đăng nhập (`server-time`, `user/vip`, `event/tasks`…).

> **Điều chỉnh theo bằng chứng khi làm (duyệt 2026-10-05):** sảnh đã đăng nhập do WebSocket điều khiển ⇒ kéo **lát cắt WS** của
> P4 vào P3 (`LogIn`/`LogOut`/`Ping`, `cmd 100/104/310`, hai bộ mã). Phương án (b) của Q14 ⇒ **không có cặp khoá RSA**, không
> `gw/auth/*`: vá client #1 gửi thẳng `POST /id {command: login|register}`. Q17 đặt trên tiền đề sai (tự đăng nhập dùng refresh
> token) ⇒ **bỏ lưu mật khẩu**. F1 = 10.000.000 xu khi đăng ký (cùng giao dịch với người chơi); F2 (bù theo ngày) ⇒ P5. Sau
> đăng nhập client chỉ tự gọi `fetchBanner`; `history/config`, `getTopNews`, `fetchInbox` khi mở popup — `server-time`,
> `user/vip`, `event/tasks` KHÔNG chạy (đã đối chiếu). `loginAccessToken` ⇒ P5 (chỉ bundle game gọi).

| Verify | Đột biến |
|---|---|
| Client thật: đăng ký → đăng xuất → đăng nhập → tải lại trang tự đăng nhập | — |
| Sai mật khẩu → popup báo ngay (không im lặng 10 giây) | Trả lỗi ở lớp ngoài → phép kiểm thấy treo 10 giây |
| Token bị sửa → từ chối; refresh token dùng lại → thu hồi cả họ | Tắt phát hiện dùng lại → đỏ |
| Giết tiến trình giữa lúc tạo tài khoản → không có người dùng nào thiếu tài khoản sổ cái (`COUNT`) | Tách hai việc ra hai giao dịch → đỏ |

### P4 — Cổng real-time + sảnh
Việc: zone `Simms` + `MiniGame`; `LogIn` / `Ping` / `LogOut`; `100 USER_INFO` (số dư lấy từ sổ cái), `104`, `300` (danh sách rỗng),
`310 REFRESH_MONEY`, `309`; đá phiên khi đăng nhập nơi khác; xả êm khi `SIGTERM`.

> **Thiết kế chi tiết: `docs/THIET-KE-P4.md` — duyệt 2026-10-06** (D1 một thiết bị/trình duyệt, các tab dùng chung phiên; D2
> **20.000 socket** + điểm gãy; D3 câu chữ theo đề xuất). Điều chỉnh theo bằng chứng: `309` bỏ (mã chết — không đường nào phát
> sự kiện `CallChangeUserName`); thêm `307`/`308`/`313` trả lỗi có thông điệp (màn che của client không có hạn chờ); `310` cả
> **đẩy**; staging + e2e chặn triển khai; `gamehost` thay phiên xanh/lục; lộ trình con P4.0–P4.6 và bảng kiểm V1–V18 ở đó thay
> cho bảng dưới.

> **Điều kiện vào P4 (soát đối kháng P3 vòng 1–2):** trước lệnh socket đầu tiên làm di chuyển tiền — (1) thu hồi / khoá phải tới
> được socket đang mở (`[2,true,1]`): thu hồi xảy ra ở `api`, socket ở `gamehost` ⇒ cần đường báo xuyên tiến trình (LISTEN/NOTIFY
> hoặc tương đương) và xoá cả phiên minigame "nhớ" của socket; sổ phiên theo đăng nhập đã xác thực (`SocketRegistry`, trần 16,
> đóng cái cũ nhất) đã có từ P3; (1b) một cửa (semaphore) cho việc DB của socket, nhỏ hơn bể kết nối, và thêm độ lệch ngẫu nhiên
> cho nhịp thử lại — 5.000 socket cùng thử lại khi DB sập là một cơn bão; (2) ngân sách khung của lệnh
> game (cược) đặt riêng — ngân sách `LogIn`/`310` của P3 không dành cho chúng; (3) quyết toán ván dùng `PostComputedAsync` (khoá
> tài khoản rồi mới tính) — `PostWithinAsync` không khoá gì, chỉ dành cho bút toán không phụ thuộc số dư.
> **Thêm từ vòng 4:** (4) P3 cho khung zone tối đa 8 chỗ trong hàng chờ rồi **bỏ** cái thừa — đúng vì không khung zone nào của P3
> mang trạng thái; lệnh game thì không được bỏ im lặng: cần hàng riêng (hoặc trả lỗi rõ) mà vẫn giữ thứ tự với `LogIn`;
> (5) đường "đá ra" của server (`[2,true,1|2|4]`, `MESSAGE_INGAME t=3` ⇒ `GamePlayManager.logout()` không gọi REST logout) phải
> quyết: đá ra có kết thúc phiên không, token trong `localStorage` xử lý sao; (6) dòng log từ chối mở socket (503) là một dòng
> mỗi lần — bão nối lại khi DB sập sinh nhiều dòng: cân nhắc lấy mẫu khi đã có số đo thật; (7) **chạy bộ e2e TRƯỚC triển
> khai**: các vòng soát P3 liên tục tìm lỗi trong chính bộ kiểm vì nó chỉ chạy được sau triển khai, tới khi vòng 6 dựng một server
> giả theo hợp đồng và chạy bản build thật với nó (NHAT-KY P3) — đưa cách đó vào repo, hoặc dựng staging với server thật.

| Verify | Đột biến |
|---|---|
| Client thật **không** có `?useWSJson` (đường MessagePack) **và** có (đường JSON): vào sảnh, hiện đúng số dư sổ cái | Tắt bộ mã MessagePack → client không vào được sảnh (chứng minh bài kiểm đi đúng đường) |
| Khung vàng ở cả hai bộ mã cho mọi khung đã làm, gồm cặp ô `MMBI`/`mMBI` | Đổi `As` → `as`; đổi DTO cặp ô sang kiểu dễ dính bẫy → đỏ |
| Server đóng socket → client tự nối lại và đăng nhập lại (≤ 10 giây) | — |
| Đăng nhập máy thứ hai → máy thứ nhất nhận `LogOut` lý do 4 | — |
| ~~5.000~~ **20.000** socket đồng thời có ping trên VPS (D2) — ghi lại CPU/RAM, rồi tìm điểm gãy | — |

### P5 — Game #1, đi hết đường tiền (đề xuất: Tài Xỉu, gid 100)
Việc: hợp đồng chi tiết từ mã client; luật thuần; actor ván; cược → sổ cái (ký quỹ); quyết toán một giao dịch;
khôi phục khi khởi động; lịch sử (đọc nhanh); xả êm.

> **Thiết kế chi tiết và bảng kiểm thay thế:** `docs/THIET-KE-P5.md` (duyệt 2026-10-09), V1–V16 ở §7. Hai dòng dưới đây đổi
> theo E7:
> - "`kill -9` ⇒ huỷ-hoàn đúng một lần" thành V5: kết thúc đúng một lần theo bảng khôi phục.
> - "restart ⇒ không còn ván `open`" thành V6 + V7.

| Verify | Đột biến |
|---|---|
| Chơi thật nhiều ván trên client (MessagePack): đối soát `Σ cược − Σ trả − phế = biến động nhà cái` **đến từng đồng**; ký quỹ mọi ván đã chốt = 0 | — |
| `kill -9` `gamehost` giữa ván → khởi động lại: ván bị huỷ-hoàn **đúng một lần**, bất biến đúng, client thấy đúng số dư sau khi nối lại | Bỏ bước hoàn khi khôi phục → đỏ; tách quyết toán làm hai giao dịch → đỏ |
| `docker compose restart gamehost` giữa ván → ván kết thúc êm hoặc huỷ-hoàn trước khi thoát; không còn ván `open` | — |
| Bắn **song song** quyết toán và huỷ-hoàn cho cùng một ván, 1.000 ván → mỗi ván đúng **một** trong hai, không ai vừa được trả vừa được hoàn | Bỏ điều kiện `AND status = 1` → đỏ |
| Tải: client giả lập ở 10× đỉnh cũ (100 cược/giây) trong 30 phút: p99 xác nhận cược < 50 ms, 0 vi phạm bất biến; rồi tăng dần tới điểm gãy và ghi lại | — |

**Đầu vào thiết kế từ số đo P1** (2026-10-05, PostgreSQL 18 trên đĩa của VPS này, cấu hình production, máy yên — chi tiết và
điều kiện đo ở `docs/NHAT-KY.md`):
- Chuyển 2 bút toán: 398 tx/s (1 luồng, p50 2,45 ms) → 2.488 tx/s (64 luồng, p99 73 ms). Quyết toán 10 bút toán: 1.109 tx/s
  (32 luồng).
- 🔴 **Dòng nóng là trần cứng**: nếu MỌI quyết toán đều cộng vào **một** tài khoản `house_rake`, thông lượng dừng ở **~190–213
  tx/s bất kể số luồng** — 59–75% thời gian là chờ khoá dòng đó (giữ tới khi `COMMIT` ghi xong đĩa). Thấp hơn mục tiêu ≥ 500.
  Hướng xử (chọn khi thiết kế P5, có số đo): (a) một ván = một giao dịch quyết toán, phế cộng **một lần mỗi ván** chứ không mỗi
  cược; (b) chia `house_rake` thành nhiều tài khoản con (theo bàn/ván, gom định kỳ) để các ván không xếp hàng trên một dòng.
- Một ván quyết toán trong **một** giao dịch nhiều bút toán: `COMMIT` 4.000 bút toán = 61 ms (đã đo sau vòng soát 4).
- Gợi ý (chưa làm): gửi lệnh ghi outbox chung lô với các bút toán — bớt một lượt đi-về trong lúc đang giữ khoá dòng.

### P6 — Khung game + game #2 (đề xuất: TLMN, gid 1 — khác hình dạng hẳn game #1)
Việc: rút phần chung ra khung; đối chiếu luật `_ke-thua` với bundle `tlmn` của Sunwin bằng **máy đối chứng**
(chạy chính hàm chấm bài JS của client trong Node, so với C# trên hàng trăm nghìn ca — cách hệ cũ đã đo 764.324 ca);
dịch tên sang tiếng Anh với bộ test luật làm lưới.

| Verify | Đột biến |
|---|---|
| Game #2 lắp vào mà **không chạm** tệp nào của sổ cái / định danh / cổng (test kiến trúc + `git diff --stat`) | — |
| Máy đối chứng: 0 lệch giữa C# và hàm chấm của client | Sửa một nhánh luật → máy đối chứng phải báo lệch |
| Không bao giờ gửi lá úp cho người chưa có quyền xem: mọi khung gửi người khác chỉ chứa `-1` ở vị trí đó | Gửi nhầm trạng thái đầy đủ → đỏ |
| Toàn bộ test P1–P5 vẫn xanh | — |

### P7 — Bot (nếu giữ) + quan sát + vận hành
Việc: quỹ bot (`bot_treasury`, `CHECK ≥ 0` ⇒ trần lỗ là ràng buộc DB); não bot chỉ nhận góc nhìn người chơi; sàn đấu
(không chiến thuật nào lên bàn nếu sàn đấu chưa chứng minh); log/số đo/truy vết; cảnh báo (outbox kẹt, đối soát lệch);
sao lưu ra ngoài tự động + diễn tập định kỳ.

| Verify | Đột biến |
|---|---|
| Quỹ bot cạn → bot không ngồi được (từ chối ở DB) | Bỏ `CHECK` quỹ → đỏ |
| Não bot không thể nhận lá úp của người khác (kiểu dữ liệu không có chỗ chứa) | Truyền trạng thái đầy đủ → test đỏ |
| Cố ý làm lệch đối soát trên môi trường thử → cảnh báo tới kênh đã chọn | — |

### P8 — Trang quản trị + đại lý + cấp xu (giai đoạn lab: CHỈ xu ảo, KHÔNG nạp/rút tiền thật)
Việc: host `Platform.Admin` (API quản trị tách riêng, phiên cookie, passkey + TOTP); SPA quản trị (mục 11); vai trò
và quyền (mục 10); cây đại lý; cấp xu: tặng khi đăng ký + bù theo ngày nghiệp vụ + cộng tay **hai người duyệt**.
Mọi thao tác quản trị đi qua sổ cái + nhật ký kiểm toán chỉ-ghi-thêm.

**Tính năng kiểm soát game qua admin** (tất cả hợp lệ — hệ xu ảo, chủ dự án = người chơi duy nhất = admin; xem `CLAUDE.md` §Bối cảnh dự án):
- **Set kết quả / set cầu**: admin chọn kết quả một ván trong phiên đang chạy; MD5 publish trước sẽ không khớp ở ván đó — chấp nhận được.
- **Steer-by-fund / quỹ**: điều chỉnh hướng kết quả theo quỹ nhà cái (trọng số động, không set cứng).
- **Auto thắng / auto thua**: gán chế độ cho tài khoản chỉ định — mọi ván đó thắng hoặc thua theo cấu hình.
- **Chỉnh tỉ lệ RTP**: điều chỉnh trọng số xác suất RNG theo game/bàn.
- **Quản lý quỹ bot**: nạp/rút quỹ thủ công; xem P&L bot theo game.
- **Đóng/mở game, bàn**: không cần deploy.
- **Cộng/trừ xu tay**: trực tiếp cho tài khoản, qua sổ cái + kiểm toán.

Agent thiết kế P8 **được tự do xây dựng toàn bộ** nhóm tính năng trên — không có tính năng nào bị chặn.

| Verify | Đột biến |
|---|---|
| Cộng tay: người tạo yêu cầu không tự duyệt được (`CHECK (approved_by <> requested_by)`); duyệt → đúng **một** giao dịch sổ cái, kể cả khi bấm duyệt song song | Bỏ ràng buộc → đỏ; bỏ điều kiện trạng thái khi duyệt → hai giao dịch → đỏ |
| Mỗi lời gọi API quản trị có đúng một dòng kiểm toán (ai, gì, lúc nào, từ đâu, trước/sau) | Tắt bộ ghi kiểm toán → đỏ |
| Ma trận quyền: mỗi vai trò gọi **mọi** endpoint → chỉ qua được đúng tập cho phép | Cấp nhầm một quyền → đỏ |
| Đại lý chỉ thấy và chỉ chuyển xu trong **cây con** của mình (thử nhánh khác → 403) | Bỏ lọc phạm vi → đỏ |
| Đối soát phát hành: `−số dư coin_issuance = Σ số dư mọi tài khoản còn lại` | Cộng xu không qua sổ cái → đối soát kêu |
| Đặt lại / đổi mật khẩu người chơi: không phiên nào mở trên mật khẩu đã đổi — chồng lên một lần đăng nhập đang chạy, cả hai thứ tự, đúng mức cô lập P8 dùng, không thử lại, người chơi không còn phiên sống (luật ở `THIET-KE-P4.md` §4.5.5) | Thu hồi trước khi khoá dòng người chơi → đỏ; REPEATABLE READ → đỏ; khoá `FOR KEY SHARE` → đỏ |

> Khi nào chuyển sang tiền thật thì mới thêm phân hệ nạp/rút. Bài học đã ghi sẵn cho lúc đó: callback chỉ trả
> "thành công" sau `COMMIT` (`CLAUDE.md` quy tắc 19; hệ cũ `MopayBankController.cs` ~282 làm ngược lại).

---

## 7. Rủi ro và cách chặn

| # | Rủi ro | Cách chặn |
|---|---|---|
| R1 | Đoán sai giao thức ⇒ client **hỏng im lặng** (không popup, không lỗi) | Hợp đồng từng tuyến có `file:dòng`; khung vàng hai bộ mã; đầu–cuối bằng client thật đọc khung qua DevTools; danh sách bẫy đã biết (`sid`, `mgs`, mảng `bcm`/`Js`, `MMBI`/`mMBI`) |
| R2 | Vá đăng nhập làm hỏng đăng nhập | Phương án (b) ở Q14 + test đầu–cuối; ghi `docs/VA-CLIENT.md` |
| R3 | Dòng ký quỹ của một ván thành điểm nóng khi cược dồn | Đo ở P5; đường nâng cấp sẵn: actor ván gom cược theo lô 20–50 ms trong một giao dịch |
| R4 | Một VPS hỏng đĩa ⇒ mất dữ liệu tiền | WAL liên tục ra kho ngoài + diễn tập khôi phục bằng hiện vật (Q18) |
| R5 | VPS đang để ngỏ (root + mật khẩu, tường lửa tắt, mật khẩu trong lịch sử chat) | Làm cứng ở P0 (Q1) rồi đổi mật khẩu |
| R6 | Chết giữa ván ⇒ tiền kẹt | Quyết toán một giao dịch + ký quỹ + khôi phục lúc khởi động + xả êm; kiểm bằng `kill -9` |
| R7 | Deploy giết bàn đang chơi | `gamehost` tách khỏi `api`; xả êm; deploy `api` không đụng bàn |
| R8 | Lỗi mốc ngày / múi giờ | `TimeProvider` + `BusinessCalendar` + test biên + tự kiểm lúc khởi động |
| R9 | Mất chính xác số tiền trên dây (JavaScript) | `bigint` mọi nơi + `CHECK` khoảng ≤ 2^53 − 1 |
| R10 | Lộ lá úp ⇒ bất cân xứng thông tin | Phép chiếu theo người xem ở tầng server; bot dùng chung phép chiếu; test khẳng định |
| R11 | Tính toàn vẹn nội bộ (ép kết quả, điều chỉnh tay) | Cộng/trừ tay qua sổ cái + kiểm toán. Set kết quả qua admin: chưa làm, đợi P8 (hệ xu ảo). |
| R12 | Mã client làm rối / bên thứ ba gửi dữ liệu ra ngoài (FingerprintJS, Sentry, tracking…) | Lớp client đã bứng URL cứng; thêm **CSP `connect-src` chỉ origin của ta** — mọi đường gọi ngầm ra ngoài bị trình duyệt chặn và báo |
| R13 | Thương hiệu / tài sản của bên khác trong client | Thay logo, tên hiển thị trước khi mở công khai (Q16) |
| R14 | Mật khẩu trong `localStorage`; socket Bầu Cua gửi mật khẩu trong khung LogIn | Q17; TLS mọi nơi; CSP giảm rủi ro bị đọc trộm qua XSS |
| R15 | Phạm vi phình (75 lệnh REST, 35 socket, 73 game) | Làm theo pha; game chưa làm thì đặt `isEnable: false` trong `availableGames` — client lọc biểu tượng sảnh theo đúng cờ này (`BundleManager.ts:1145-1147`). Cờ `isMaintain` có trong cấu hình gốc nhưng **không thấy mã client nào đọc** (`grep "Maintain"` chỉ ra lớp `AviatorMaintain` không liên quan) — đừng trông vào nó. Lệnh chưa làm trả hình dạng lỗi đã định nghĩa, có test |
| R16 | Luật hiệu chỉnh theo Go88 lệch với client Sunwin | Máy đối chứng chạy hàm chấm JS của client (P6) |
| R17 | Tiền bot thua là tiền thật của nhà cái | Quỹ bot tường minh, trần bằng `CHECK`; bot không có lợi thế thông tin |
| R18 | Lẫn xu ảo với tiền thật khi chuyển giai đoạn | Giai đoạn lab **chỉ xu ảo** (Q5 đã chốt). `coin_issuance` là nguồn xu duy nhất ⇒ luôn biết chính xác bao nhiêu xu đang lưu hành. Trước khi có tiền thật phải quyết lại pháp lý, KYC, và tách tài sản bằng cột `asset` có sẵn trong sổ |

---

## 8. Câu hỏi cho bạn

### Chặn P0 — cần trả lời trước khi bắt đầu

| # | Câu hỏi | Đề xuất của tôi |
|---|---|---|
| Q1 | Bản bàn giao ghi "agent khác lo VPS, bạn không đụng tới", nhưng bạn đưa tôi mật khẩu root và bảo dùng. Tôi được SSH vào VPS để cài đặt, triển khai, chạy kiểm không? | **Được**, và làm cứng ngay ở P0: Docker từ kho chính thức, ufw chỉ mở 22/80/443, user `deploy` + khoá SSH, tắt đăng nhập root bằng mật khẩu, swap 4 GB. Sau đó **bạn đổi mật khẩu root** vì nó đã nằm trong lịch sử chat |
| Q2 | `C:\SourceCode` chưa phải repo git. Đặt repo (private) ở đâu? `Client/` (4,5 GB, 186 nghìn tệp, gồm bản build 1,6 GB) quản lý thế nào? | `backend/ deploy/ docs/` một repo private trên GitHub; `Client/` repo riêng như hệ cũ (giữ quy tắc `* -text` cho tài sản nhị phân), **không** đưa thư mục `build/` vào git |
| Q3 | Test cần PostgreSQL thật (cần Docker) chạy ở đâu? Máy này không có Docker | GitHub Actions cho mỗi lần đẩy mã + VPS cho đầu–cuối và tải |
| Q4 | Đồng ý phản biện công nghệ ở mục 2: bỏ SignalR, MessagePack ngay từ P4, **hoãn Redis**, đường post sổ cái viết SQL tường minh trong C#? | Đồng ý cả bốn |

### Nghiệp vụ — chặn từ P5 (có mặc định, bạn có thể trả lời "theo đề xuất")

| # | Câu hỏi | Đề xuất |
|---|---|---|
| Q5 | Tiền thật hay xu ảo? Nếu tiền thật: kênh nạp/rút bản đầu (phiếu chuyển khoản duyệt tay, cổng nào, USDT, thẻ)? Nơi vận hành và yêu cầu KYC? | Cần bạn quyết |
| Q6 | Game #1 và #2? | Tài Xỉu (P5) — thử đủ vòng đời ván, ký quỹ, phát sóng, khôi phục mà không cần bot; rồi TLMN (P6) — hình dạng khác hẳn (theo lượt, đối kháng, quản lý bàn) nên thật sự thử được "khung" |
| Q7 | Tham số game #1: thời lượng phiên, cược tối thiểu/tối đa, tỉ lệ trả, phế, có hũ không? Và luật **tiền** của game bài (TLMN: thối heo, cháy bài, ăn trắng, chặt chồng; mức bàn; phế) theo bảng nào? | Phần chấm bài **bắt buộc** theo client (không bàn); phần tiền: bạn đưa bảng, hoặc giữ bảng đã chốt ở hệ cũ rồi đối chiếu lại |
| Q8 | Giữ bot không? Ở game nào? | Không bot tới P7; bot bài chỉ khi có quỹ trần bằng `CHECK` + sàn đấu chứng minh |
| Q9 | Server chết giữa ván thì sao? Người chơi rớt mạng giữa ván bài thì sao? | Server chết: huỷ ván + hoàn toàn bộ cược của ván đó. Rớt mạng: làm đúng hành vi client gốc (tự bỏ lượt / tự đánh) — xác minh khi lập hợp đồng game |
| Q10 | Ngày nghiệp vụ bắt đầu 00:00 giờ Việt Nam? | Có |
| Q11 | Tính năng tài khoản bản đầu: két, chuyển tiền giữa người chơi, đổi tên/ảnh, hộp thư/tin tức, nhiệm vụ, VIP, giftcode, đại lý? | Bản đầu: đăng ký/đăng nhập/đổi mật khẩu, két; hoãn chuyển tiền giữa người chơi và đại lý (hai đường rủi ro cao) |
| Q12 | OTP gửi qua đâu? | Ứng dụng OTP (TOTP — miễn phí; client có sẵn luồng `REGISTER_OTP_APP`) |
| Q13 | Quản trị/CSKH: phạm vi tối thiểu? Cộng/trừ tay có cần hai người duyệt? | Tra cứu người chơi + lịch sử sổ + cộng/trừ tay **hai người duyệt** |

### Client

| # | Câu hỏi | Đề xuất |
|---|---|---|
| Q14 | Vá đăng nhập: (a) chỉ thay khoá trong thư viện bị làm rối, hay (b) thay cả thư viện bằng bản ta viết, **giữ nguyên giao diện gọi** mà `AuthenHandler` dùng? | **(b)**: đường đi của mật khẩu phải đọc được và kiểm được; (a) ít sửa hơn nhưng giữ một khối mã không ai đọc nổi ngay trên đường mật khẩu |
| Q15 | Ai build lại client 3.6.3, ở đâu? Máy này chỉ có Cocos Creator **2.4.10** | Cài Cocos Creator 3.6.3 lên máy này (xin duyệt) để build có kịch bản, hoặc bạn build trên máy riêng như trước |
| Q16 | Client vẫn mang logo/tên Sunwin. Thay trước khi mở công khai? | Có — đưa vào lộ trình trước ngày mở |
| Q17 | Client gốc lưu mật khẩu (base64) trong `localStorage` để tự đăng nhập. Giữ nguyên hay vá sang dùng refresh token? | Giữ nguyên ở P3 (đúng nguyên tắc "không tự vẽ việc"), đề xuất vá riêng sau khi bản nguyên xi chạy |

### Vận hành

| # | Câu hỏi | Đề xuất |
|---|---|---|
| Q18 | Sao lưu ngoài VPS để ở đâu? Chấp nhận mất tối đa bao nhiêu dữ liệu khi VPS chết hẳn? | Kho S3 tương thích (Cloudflare R2 / Backblaze B2 / OVH Object Storage); mất tối đa ~1 phút nhờ WAL liên tục |
| Q19 | Cảnh báo sự cố (outbox kẹt, đối soát lệch) gửi về đâu? | Telegram bot |
| Q20 | Tên sản phẩm cho solution? | Tạm `Platform` |

---

## 9. Quyết định đã chốt (chủ dự án trả lời ngày 2026-10-05)

| # | Chốt |
|---|---|
| Q1 | Agent lập kế hoạch **được toàn quyền SSH vào VPS**: cài đặt, làm cứng, triển khai, chạy kiểm. Bản bàn giao ghi "agent khác lo" là bản viết để duyệt, không còn hiệu lực |
| Q2 | Quản lý mã bằng **git cục bộ**; chưa đưa lên GitHub. Mã lên VPS bằng `git push` tới một repo trần trên VPS (qua SSH) |
| Q3 | Thiếu gì cài nấy, miễn làm nhanh. ⇒ Test thuần chạy trên máy này; test cần PostgreSQL/Docker chạy **trên VPS** (đẩy git rồi chạy qua SSH). Windows Server 2019 không chạy được container Linux, nên không cài Docker ở đây |
| Q4 | **Duyệt toàn bộ phản biện công nghệ**: bỏ SignalR (WebSocket thô + MessagePack/JSON), hoãn Redis, sổ cái viết SQL tường minh trong C#. Chủ dự án muốn "dùng cái xịn nhất" |
| Q5 | **Xu ảo** cho toàn bộ giai đoạn nghiên cứu/lab. **Không** tích hợp cổng nạp/rút tiền thật. Xu chỉ vào hệ thống qua **cấp xu (faucet)** hoặc **cộng tay ở trang quản trị** |
| Q8 | Không bot cho tới P7, khi lõi đã vững. Bot đánh bằng **quỹ riêng, trần lỗ là ràng buộc DB** |
| Q10 | Mốc cắt ngày nghiệp vụ **00:00 giờ Việt Nam** |
| Q14 | Phương án **(b)**: viết lại toàn bộ lớp bọc đăng nhập để làm chủ luồng mã hoá mật khẩu |
| Q15 | Chủ dự án đã cài **Cocos Creator 3.6.3** |
| Thêm | **8 vai trò**: Người chơi · Bot · Đại lý tổng · Đại lý cấp dưới (nhiều cấp) · Super Admin · Tài chính · CSKH · Marketing (thiết kế ở mục 10) |
| P4-D1 | (2026-10-06) **Một thiết bị/trình duyệt** tại một thời điểm; các tab cùng trình duyệt chơi song song; đăng nhập nơi mới ⇒ nơi cũ bị đá (`[2,true,4]`) và phải đăng nhập lại |
| P4-D2 | (2026-10-06) Mức tải P4: **20.000 socket** (10.000 người chơi), giữ 30 phút, pong p99 < 50 ms; đo **điểm gãy** trước khi đưa tải game P5 vào |
| P4-D3 | (2026-10-06) Câu chữ khi bị đá / bị từ chối: sáu câu đề xuất ở `docs/THIET-KE-P4.md` §11 |
| Q6 | (2026-10-09) Game #1 = **Tài Xỉu cổ điển, gid 100** (minigame). Game #2 hỏi lại trước P6 |
| Q7 | (2026-10-09) **Phần Tài Xỉu** (`docs/THIET-KE-P5.md` §11, E2–E6): phế **2% tiền thắng**, **giữ nguyên ảnh luật** của client ("Tiền thắng = Tiền cược x 2"); cược 50 s, trả 15 s; tối thiểu 1.000, không trần ngoài số dư; cân cửa hoàn từ lượt đặt sau cùng, một cửa mỗi người mỗi phiên; không hũ. Phần tiền game bài hỏi lại trước P6 |
| Q9 | (2026-10-09) **Server chết giữa ván Tài Xỉu** (E7): sống lại trước giờ đóng cược ⇒ ván chạy tiếp; lỡ giờ đóng ⇒ huỷ ván, hoàn đủ vốn; ván đã có kết quả ⇒ luôn trả. Đổi màu khi triển khai không huỷ ván. Rớt mạng giữa ván bài hỏi lại trước P6 |
| Q11 | (2026-10-18) **Tài khoản ở sảnh** (`docs/HOP-DONG-TAI-KHOAN-SANH.md`): **két** — tối thiểu 1 xu, không trần ngoài số dư, không hạn mức ngày, không PIN/OTP khi rút, câu lỗi nguyên văn client. **Lịch sử chơi** — mọi game, đọc từ sổ cái, thêm dòng két và dòng cộng xu, hiển thị đúng popup client (mỗi ván một dòng; giờ ẩn 0/2/15/60 phút, mặc định 15). **Hộp thư** — soạn bằng lệnh worker (sau này trang admin P8 dùng cùng service), gửi từng người, "Từ: Hệ thống", không thư tự động. **Chữ chạy** — tự động từ dữ liệu hệ thống, ảo lẫn thật (thiết kế riêng, duyệt trước khi code) |
| Q12 | (2026-10-18) **OTP số điện thoại**: bot Telegram riêng cho người chơi (chia sẻ số ⇒ mã 6 số), chỉ số Việt Nam, một số ↔ một tài khoản. **Email: hoãn** (chủ dự án chưa thấy dùng vào việc gì; trong client email phục vụ "Quên mật khẩu") |
| Q19 | (2026-10-18) **Cảnh báo về Telegram** (bot riêng cho admin, tách bot người chơi): đối soát lệch / hết lệch, đối soát không chạy được 3 lượt liền, outbox kẹt quá 2 phút, game đứng, nén sổ cái lỗi, triển khai xong / quay lui; và **mọi cược của người thật** (kind 1, trừ tài khoản thử). Gộp: tối đa 1 tin mỗi 3 s, báo khi đổi trạng thái, nhắc lại sau 30 phút. Biến `.env`: `TELEGRAM_ADMIN_BOT_TOKEN`, `TELEGRAM_ADMIN_CHAT_ID` |

**Chưa trả lời** — tạm dùng đề xuất ở mục 8, sẽ hỏi lại ngay trước pha cần tới: Q7 phần game bài, Q9 phần rớt mạng (trước
P6) · Q13 (trước P8) · Q16, Q17 (trước P3) · Q18 (trước P7) · Q20 (đang dùng tên tạm `Platform`).

---

## 10. Vai trò, phân quyền và đại lý (thiết kế đề xuất)

### 10.1 Ba loại chủ thể — tách bạch từ gốc

| Loại | Vai trò | Đăng nhập ở đâu | Bảng |
|---|---|---|---|
| **Người chơi** | Người chơi thường · Bot | client game (`varder4.online`) | `identity.player` — cột `kind` (player / bot) **tường minh** |
| **Đại lý** | Đại lý tổng · Đại lý cấp dưới | cổng quản trị, chỉ thấy cây con của mình | `agency.agency` (nút cây) + người vận hành ở `backoffice.user` |
| **Nhân sự** | Super Admin · Tài chính · CSKH · Marketing | cổng quản trị (`admin.varder4.online`) | `backoffice.user` + vai trò/quyền |

Người chơi và người quản trị **không bao giờ** dùng chung bảng tài khoản, chung cookie hay chung tên miền: lộ một phía không
kéo theo phía kia. Đại lý là **tổ chức** trong cây; người đăng nhập thay mặt đại lý là `backoffice.user` gắn phạm vi đại lý đó.

### 10.2 Cây giới thiệu và hoa hồng nhiều tầng (chốt 2026-10-05 theo ảnh chủ dự án gửi)

**Mô hình:** "đại lý" chủ yếu là **người chơi mời người chơi**. Mỗi người chơi có thể có một người giới thiệu ⇒ cây nhiều tầng
(A mời B, C; B mời B1, B2; … tới cấp N). Hoa hồng tính trên **thuế thắng cược** (phần nhà cái khấu trừ khi hội viên thắng):

```
tổ tiên cách k cấp nhận  0,30^k × thuế thắng cược của hội viên      (k = 1 … N)
ví dụ của chủ dự án:  B (cấp 1) thuế 10.000 · B1 (cấp 2) thuế 20.000
  ⇒ hoa hồng của bạn = 10.000 × 30% + 20.000 × 30% × 30% = 4.800 ;  hoa hồng của B = 20.000 × 30% = 6.000
tổng chi tối đa trên 1 đồng thuế (cây sâu vô hạn) = 0,3 / (1 − 0,3) ≈ 42,86%  < 100%
```

**Phần móng làm sẵn (chưa làm động cơ hoa hồng — chủ dự án chưa cần tập trung vào đại lý):**
- **Sổ cái (P1):** loại tài khoản là bảng dữ liệu ⇒ thêm loại "ví hoa hồng" sau này là một dòng dữ liệu, **không sửa móng**.
  Hoa hồng chi từ `house_rake`, mà `house_rake` không được âm ⇒ ràng buộc DB tự đảm bảo không bao giờ chi hoa hồng vượt số thuế đã thu.
- **Định danh (P3):** `identity.player.referrer_id` + `referral_path ltree` (hỏi "toàn bộ tuyến dưới của X" là một phép so đường dẫn
  có chỉ mục); mã mời; cấm vòng lặp và tự giới thiệu (ràng buộc + test).
- **Game (P5):** giao dịch quyết toán ghi **thuế thắng cược theo từng người chơi** (`game.player_round_result`) **trong cùng giao dịch**
  với bút toán ⇒ số liệu hoa hồng không bao giờ lệch với tiền thật đã thu; đối soát: `Σ thuế theo người = Σ bút toán vào house_rake`.
- **Động cơ hoa hồng (pha sau):** chạy theo **ngày nghiệp vụ**, gộp thuế theo hội viên → cộng lên tổ tiên theo `0,30^k` → mỗi người
  thụ hưởng một giao dịch sổ cái, khoá `commission:<ngày>:<người nhận>`; làm tròn xuống, phần lẻ ở lại `house_rake`.
- Bot không nằm trong cây giới thiệu và không sinh hoa hồng.
- "Đại lý tổng / cấp dưới" trong danh sách vai trò = người chơi có tuyến dưới, được thêm quyền xem báo cáo tuyến dưới ở cổng quản trị.
  Phạm vi dữ liệu lọc theo `referral_path <@ <đường dẫn của họ>` ở **server**, có test đột biến (mục P8).

### 10.3 Quyền theo **quyền nhỏ**, vai trò chỉ là gói quyền
Quyền viết trong mã (vd. `ledger.adjust.request`, `ledger.adjust.approve`, `player.view`, `player.lock`, `promo.giftcode.create`,
`content.banner.edit`, `agency.create`, `role.manage`); vai trò là dữ liệu (Super Admin sửa được) gom các quyền đó.
Bảng quyền mặc định đề xuất:

| Quyền | Super Admin | Tài chính | CSKH | Marketing | Đại lý |
|---|:-:|:-:|:-:|:-:|:-:|
| Xem người chơi, lịch sử ván, lịch sử sổ | ✔ | ✔ | ✔ | — | cây con |
| Khoá / mở khoá, đặt lại mật khẩu người chơi | ✔ | — | ✔ | — | — |
| **Tạo** yêu cầu cộng/trừ xu | ✔ | ✔ | — | — | — |
| **Duyệt** yêu cầu cộng/trừ xu (không tự duyệt yêu cầu của mình) | ✔ | ✔ | — | — | — |
| Giftcode, banner, tin tức, hộp thư, quỹ khuyến mãi | ✔ | — | — | ✔ | — |
| Tạo đại lý cấp dưới, chuyển xu trong cây con | ✔ | — | — | — | ✔ |
| Báo cáo, đối soát | ✔ | ✔ | — | — | cây con |
| Cấu hình game, vai trò, người quản trị | ✔ | — | — | — | — |

### 10.4 An toàn cho cổng quản trị
- API quản trị là **host riêng** (`Platform.Admin`), không chung tiến trình với API người chơi.
- Phiên bằng **cookie** `HttpOnly` + `Secure` + `SameSite=Strict` (không để token trong `localStorage`), chống CSRF.
- Đăng nhập **passkey (WebAuthn)**, dự phòng **TOTP**; bắt buộc cho mọi vai trò nhân sự và đại lý. ASP.NET Core Identity của
  .NET 10 có hỗ trợ passkey — sẽ kiểm lại bằng chạy thử khi cài.
- Cộng/trừ xu theo kiểu **người tạo – người duyệt** (ràng buộc DB `approved_by <> requested_by`), thực thi bằng giao dịch sổ cái
  có khoá `adjust:<mã yêu cầu>`, chuyển trạng thái yêu cầu bằng cập nhật có điều kiện (quy tắc 18).
  **Chủ dự án chốt lại 2026-11-22** (`THIET-KE-NAP-RUT.md` §1): yêu cầu nạp/rút **của người chơi** thì người chơi tạo, admin duyệt —
  tự thoả "người tạo ≠ người duyệt". Admin **tự** cộng/trừ xu cho người chơi là ngoại lệ **một bước** (chủ dự án là admin duy nhất),
  bù lại bằng lý do bắt buộc + một dòng `audit.event` + đối soát; khoá thực tế là `admin-adjust:<id lệnh>`.
- Mọi lời gọi ghi vào `audit.event` — chỉ ghi thêm, vai trò ứng dụng không có quyền sửa/xoá.

### 10.5 Cấp xu trong giai đoạn lab
- Nguồn duy nhất: tài khoản `coin_issuance` (được âm; số dư = −tổng xu đang lưu hành).
- Ba đường vào: **tặng khi đăng ký** · **bù theo ngày nghiệp vụ** (vd. tài khoản dưới mức sàn thì bù lên mức sàn, mỗi ngày một
  lần, khoá `faucet:<người chơi>:<ngày>`) · **cộng tay** (admin một bước, hoặc người chơi xin rồi admin duyệt — xem §10.4 và
  `THIET-KE-NAP-RUT.md`). Con số cụ thể chờ câu F1, F2.

---

## 11. Công nghệ trang quản trị (đề xuất, chờ chốt — câu T1)

**Đề xuất: SPA React 19 + TypeScript + Vite · TanStack Router / Query / Table · shadcn/ui (Radix UI + Tailwind CSS v4)**,
phục vụ tĩnh bởi Caddy ở `admin.varder4.online`, gọi API quản trị `Platform.Admin` (ASP.NET Core .NET 10).

| | Lý do |
|---|---|
| Giao diện | shadcn/ui cho đúng phong cách "Clean SaaS" (Inter + indigo) mà bạn đã chọn cho CSKH cũ; bảng dữ liệu của TanStack Table (lọc, sắp, phân trang phía server, ảo hoá hàng vạn dòng) mạnh nhất hiện nay |
| Kiểu dữ liệu xuyên suốt | ASP.NET Core 10 tự sinh tài liệu OpenAPI; sinh client TypeScript có kiểu từ đó (`openapi-typescript` + `openapi-fetch`) ⇒ đổi một ô ở C# là TypeScript báo lỗi ngay lúc build, không đợi chạy mới vỡ |
| Thời gian thực | Số người online, dòng ván đang chạy, đối soát: đẩy bằng Server-Sent Events của ASP.NET Core 10 — một chiều, nhẹ, không cần SignalR |
| Vận hành | Bản build là tệp tĩnh: không thêm tiến trình, không giữ trạng thái; build trong Docker trên VPS |
| An toàn | Ranh giới an toàn nằm hết ở `Platform.Admin` (quyền, phạm vi đại lý, kiểm toán); SPA không giữ bí mật nào |

**Phương án thay thế: Blazor Web App (.NET 10) + MudBlazor.** Ưu: một ngôn ngữ C#, dùng chung kiểu trực tiếp, làm CRUD nhanh.
Nhược: mỗi phiên quản trị giữ một kết nối có trạng thái trên server, bộ thành phần và bảng dữ liệu kém hơn, khó ra đúng phong
cách Clean SaaS. Chọn nếu bạn muốn **cả hệ thống chỉ một ngôn ngữ**.

---

## 12. Câu hỏi mới (phát sinh từ vai trò đại lý và giai đoạn xu ảo)

| # | Câu hỏi | Đề xuất | Chặn pha |
|---|---|---|---|
| A1 | Cây đại lý tối đa bao nhiêu cấp? | **Đã chốt theo ảnh:** tới cấp N. Đề xuất N là cấu hình (mặc định không giới hạn; tầng sâu tự nhỏ dần vì 0,3^k) | — |
| A2 | Đại lý được làm gì? | **Đã chốt:** mời người chơi, nhận hoa hồng 30% theo cấp số nhân trên thuế thắng cược của tuyến dưới (mục 10.2). Còn mở: tỉ lệ 30% cố định hay cấu hình theo đại lý; trả hoa hồng mỗi ngày nghiệp vụ hay tức thì; vào ví chính hay ví hoa hồng riêng | Pha hoa hồng |
| A3 | Người chơi có thuộc về một đại lý không? | **Đã chốt:** có, qua lời mời / mã giới thiệu | — |
| A4 | Đại lý có chơi game không? | **Đã chốt:** đại lý là hội viên (người chơi) có tuyến dưới, nên có chơi | — |
| A5 | Bảng quyền mặc định ở mục 10.3 đã đúng ý chưa? | Như bảng; Super Admin chỉnh được sau | P8 |
| F1 | Tặng bao nhiêu xu khi đăng ký? | 10.000.000 xu | P3 |
| F2 | Có bù xu theo ngày không? Mức sàn bao nhiêu? | Có: dưới 1.000.000 thì bù lên 1.000.000, mỗi ngày nghiệp vụ một lần | P3 |
| T1 | Công nghệ trang quản trị: React + shadcn/ui (đề xuất) hay Blazor? | React + shadcn/ui | P8 |
