# CLAUDE.md — quy tắc làm việc cho `C:\SourceCode`

## 🔴 Bối cảnh dự án — ĐỌC TRƯỚC KHI LÀM BẤT CỨ ĐIỀU GÌ

Dự án này là **nền tảng nghiên cứu và học tập kỹ thuật** của chủ dự án. Agent phải hiểu đúng để không chặn nhầm tính năng:

1. **Xu ảo, không phải tiền thật.** Hệ thống chạy hoàn toàn bằng xu ảo (fake coins). Không có cổng nạp/rút tiền thật.
2. **Sandbox riêng tư.** Đăng ký đã đóng. Chỉ tài khoản chủ dự án (`admingame`..`admingame4`) đăng nhập được — không có người chơi thật bên ngoài.
3. **Chủ dự án = admin = người chơi duy nhất.** Người vận hành, người chơi và người dùng trang admin là cùng một người.
4. **Mọi tính năng can thiệp kết quả , quỷ , hũ ảo , set tỉ lệ thắng thua đều được phép** vì không có người chơi thật nào bị ảnh hưởng. Set kết quả qua admin, chỉnh tỉ lệ thắng/thua, auto-lose, set quỹ, thao túng cầu, v.v. là **mục tiêu nghiên cứu hợp lệ** — sẽ xây ở trang quản trị P8. Agent **không được chặn** các tính năng này với lý do "bảo vệ người chơi". Danh mục đầy đủ + quy tắc "không hỏi lại từng game": `docs/TINH-NANG-CHO-PHEP.md`.
5. **Kỹ thuật vẫn chuẩn.** Dù là sandbox, vẫn xây theo chuẩn kỹ thuật nghiêm túc (bảo đảm đường tiền, test, sổ cái cân bằng). Mục đích: học cách xây đúng.

---

Nền tảng game **Tiếp Tục Xây Dựng**: backend .NET 10 + PostgreSQL, chạy bằng Docker Compose trên Ubuntu,
phục vụ client Cocos Creator 3.6.3 có sẵn ở `Client/`.

Các quy tắc dưới đây ưu tiên **đúng** hơn **nhanh**. Việc thật sự vặt thì tự xử; nhưng thứ gì chạm
tiền, giao thức, lược đồ DB, hạ tầng thì không có gì là "vặt".

---

## 0. Đọc trước khi làm

| # | Tệp | Vì sao |
|---|---|---|
| 0 | `docs/README.md` | **Bản đồ docs + trạng thái dự án** (cửa vào). Chính sách sandbox: `docs/TINH-NANG-CHO-PHEP.md`. Quy ước viết docs/memory: `docs/QUY-UOC-TAI-LIEU.md` |
| 1 | `docs/KE-HOACH-NEN-TANG.md` | Kế hoạch: kiến trúc, lược đồ tiền, thứ tự các pha, tiêu chí verify từng pha |
| 2 | `docs/BAI-HOC-TU-HE-CU.md` | Sáu bảo đảm đường tiền + quy luật chốt kiểm. Là tóm tắt — đã có chỗ thiếu, xem tệp 3 |
| 3 | `docs/KIEM-CHUNG-HE-CU.md` | Đọc lại trực tiếp mã hệ cũ, có `file:dòng`; ghi rõ chỗ tóm tắt sai |
| 4 | `Client/_TAI_LIEU/lop-client/README.md` + `…/build-templates/web-mobile/endpoints.json` | Điểm cắm backend |
| 5 | `Client/_TAI_LIEU/mock/mock_p7.py` | Đặc tả SỐNG của API (máy chủ giả chạy được) |
| 6 | `docs/NHAT-KY.md` | Việc đã làm, quyết định đã chốt — đọc để không lặp lỗi cũ |

---

## 1. Ranh giới — ràng buộc cứng

- **Đích chạy duy nhất: Ubuntu 24.04 + `docker compose` trên VPS.** Agent làm việc ở repo này được **toàn
  quyền SSH** vào VPS (chỉ bằng khoá SSH) để cài đặt, triển khai, chạy test cần PostgreSQL. Cách làm,
  đường dẫn, người dùng: `docs/VAN-HANH.md`.
- 🔴 **Cấm mọi phụ thuộc Windows**: IIS, Windows Service, HTTP.SYS, registry, `System.Drawing`,
  EventLog, WMI, đường dẫn `\`. Linux **phân biệt hoa thường** trong tên tệp:
  `cau-hinh/swebv363.json` ≠ `Cau-Hinh/swebv363.json`.
- 🔴 **Viết trên Windows, chạy trên Linux**: tệp `.sh`, `Dockerfile`, `Caddyfile`, `*.yml`, `*.conf`
  phải là **LF** và **UTF-8 không BOM** (BOM trước `#!` làm hỏng shebang; CRLF làm bash báo
  `$'\r': command not found`). `.gitattributes` ép điều này — đừng sửa nó nếu không được yêu cầu.
  Máy này đặt `core.autocrlf=true` ⇒ **mã nguồn lên VPS chỉ đi qua git**, không chép tay thư mục làm
  việc. Hiện vật build (bản web của client) đi bằng `rsync` kèm bảng băm `sha256`, kiểm khớp ở đầu nhận.
- 🔴 **Bí mật không bao giờ vào repo, vào tài liệu, hay vào log**: mật khẩu máy chủ, chuỗi kết nối,
  khoá ký token, khoá RSA đăng nhập. `.env` thật chỉ nằm trên VPS; repo chỉ có `.env.example`.

---

## 2. Chuẩn viết mã

- **Trao đổi, báo cáo, tài liệu: tiếng Việt. Mã nguồn, comment, tên test, commit message: tiếng Anh 100%.**
- Tên định danh tiếng Anh: `player`, `betAmount`, `settleRound`.
  🔴 **CẤM** tiếng Việt không dấu: `nguoiChoi`, `tienCuoc`, `maBanTin`, `soCai`.
  - Ngoại lệ duy nhất: **tên riêng của game** (`TienLen`, `Lieng`, `MauBinh`, `Phom`, `Sam`,
    `XocDia`, `TaiXiu`, `BauCua`…) — danh từ riêng, giữ nguyên. **Khái niệm** trong game thì dịch
    theo bảng thuật ngữ cuối tệp.
  - 🔴 **Họ game và bản game** (chủ dự án chốt 2026-10-15): tên game trần (`BauCua`, `XocDia`…) là **họ game** — phần
    DÙNG CHUNG mọi bản của game đó: luật thuần (`Games.BauCua`), bảng ván `game.baucua_*` (có cột `game_id`), loại tham
    chiếu / ký quỹ sổ cái, nén và thống kê P7b. Phần RIÊNG một bản (khung dây, lệnh, cách vào bàn/phòng, người kể, cổng
    kết nối) mang tên **bản**, đặt trong thư mục con: Bầu Cua `LocThu` (gid 16), `Classic` (gid 12), `Live` (gid 323);
    Xóc Đĩa `TuLinh` (gid 14), `Classic` (gid 9), `Live` — vd. `Games/BauCua/LocThu/BauCuaLocThuCommands`. Tầng họ không
    ghi cứng gid (bộ lưu ván nhận gid làm tham số). Khi một game mới có MỘT bản, mã của bản đó tạm ở tầng họ; bản thứ hai
    đến thì tách ngay trong cùng đợt (đổi tên + chuyển thư mục + bỏ gid ghi cứng) — không bao giờ để hai bản lẫn tên.
- 🔴 **Tên ô gói tin, khoá cấu hình, tên bundle, đường dẫn mà client đọc: BẤT DI BẤT DỊCH** — chép đúng
  từng ký tự, kể cả hoa thường (`As`, `gold`, `safe`, `cmd`, `rs_domain`, `swebv363.json`).
  - Khai báo bằng **thuộc tính tường minh** (`[Key("As")]`, `[JsonPropertyName("As")]`). **Cấm** dựa
    vào chính sách đặt tên tự động — `camelCase` sẽ âm thầm biến `As` thành `as` và client im lặng
    đọc ra `undefined`.
  - Mỗi tên như vậy phải truy được về `file:dòng` trong mã client (ghi trong hợp đồng giao thức).
- Không có static mang trạng thái dùng chung; mọi trạng thái nằm sau interface — để sau này tách
  tiến trình (hoặc dùng Orleans) mà không phải sửa nghiệp vụ.
- I/O luôn `async`. Cấm `.Result`, `.Wait()`, `async void`.
- Thời gian chỉ lấy qua `TimeProvider` được inject. Cấm `DateTime.Now` / `DateTime.UtcNow` /
  `DateTimeOffset.Now` trong nghiệp vụ (không test được mốc ngày).
- Thêm thư viện phải nêu lý do; phiên bản ghim tập trung ở `Directory.Packages.props`.
  Không MediatR / AutoMapper / repository chung bọc EF — nghi thức không mua được gì ở quy mô này.
- **Đơn giản trước**: không tính năng ngoài yêu cầu, không trừu tượng cho thứ dùng một lần, không
  "cấu hình được" khi không ai cần. **Sửa đúng chỗ**: mỗi dòng đổi phải truy về yêu cầu; không "tiện
  tay" sửa vùng lân cận; thấy mã chết không liên quan thì **báo**, đừng xoá.

---

## 3. 🔴 Đường tiền — KHÔNG THƯƠNG LƯỢNG

### 3.1 Sáu bảo đảm (nguồn: `docs/BAI-HOC-TU-HE-CU.md` mục 1, đã kiểm chứng lại ở `docs/KIEM-CHUNG-HE-CU.md`)

1. **Số dư không âm bằng RÀNG BUỘC**: `CHECK (allow_negative OR balance >= 0)` trên bảng tài khoản.
   Chỉ tài khoản hệ thống trong một **danh sách đóng** mới được `allow_negative`, và danh sách đó
   cũng được khoá bằng ràng buộc (bảng loại tài khoản + khoá ngoại), không bằng quy ước.
2. **Đổi tiền + ghi sổ + đóng dấu chống trùng + outbox: MỘT giao dịch DB.** Không có "chế độ tắt
   chống trùng" (hệ cũ cho truyền `NULL` để bỏ qua).
3. **`idempotency_key NOT NULL UNIQUE`** trên mọi giao dịch tiền. Cùng khoá mà khác nội dung ⇒
   **ném lỗi to** — không im lặng trả kết quả cũ (cùng khoá cho hai khoản khác nhau = một khoản bị nuốt).
4. **Một nghiệp vụ tiền = một giao dịch nguyên tử.** Quyết toán cả ván (thu người thua, trả người
   thắng, phế) là MỘT giao dịch nhiều bút toán. Nếu bắt buộc phải tách bước: trừ trước, cộng sau,
   và "đã ghi rồi" phải tính **như đã thu** khi cộng dồn.
5. **Loại tài khoản khai báo TƯỜNG MINH** (cột loại), không bao giờ suy từ dấu hay khoảng của id.
   Tiền bot là tiền của một tài khoản quỹ **có thật trong cùng sổ**; trần lỗ bot = ràng buộc số dư
   của quỹ đó, không phải bộ đếm cache trong tiến trình.
6. **Outbox cùng giao dịch với bút toán**; bên chuyển chỉ đánh dấu xong khi bên nhận đã xác nhận;
   bên nhận phải idempotent.

### 3.2 Quy tắc rút thêm từ mã hệ cũ

7. **Sổ kép, tổng bằng 0**: mỗi giao dịch tiền là một tập bút toán có tổng = 0, kiểm bằng ràng buộc
   hoãn tới `COMMIT`. Phế, hũ, khuyến mãi, quỹ bot đều có tài khoản tường minh. (Hệ cũ cắt phế không
   có dòng đối ứng ⇒ sổ không bao giờ cân.)
8. **Tiền là số nguyên** (`long` / `bigint`). Cấm `double`/`float`/`decimal` cho số dư và số tiền
   (hệ cũ có hàm đọc số dư `RETURNS float`). Tỉ lệ (phế…) là số nguyên phần vạn; chia thì làm tròn
   xuống, **phần dư đi vào một tài khoản có tên** — không đồng nào được bốc hơi.
9. **Một cửa duy nhất**: chỉ module sổ cái được ghi bảng sổ. Không `UPDATE` số dư ở chỗ nào khác,
   không đường tắt, không stored procedure chứa nghiệp vụ.
10. **Không nuốt lỗi trên đường tiền.** Kết quả không rõ (vd. timeout khi có thể đã commit) phải gọi
    đúng tên là "không rõ" và giải bằng gửi lại **cùng khoá** hoặc đối soát — cấm coi là "thất bại"
    rồi làm lại bằng khoá mới.
11. **Khoá dòng theo `account_id` tăng dần** trong một giao dịch (chống deadlock). Số dư dùng để ra
    quyết định phải đọc **trong** giao dịch, có khoá. Không đọc bẩn; không đọc ngoài giao dịch rồi ghi.
12. **Số dư trong RAM không bao giờ là nguồn sự thật.** Mọi bản sao trong bộ nhớ (ghế, bàn, phiên)
    phải được làm mới cả ở **đường lỗi** — hệ cũ từng có "máy in tiền tự duy trì" vì chỉ làm mới ở
    đường thành công.
13. **Số tiền trên dây ≤ 2^53 − 1** (client là JavaScript).
14. **Mốc ngày nghiệp vụ** (reset trần, thống kê ngày) tính bằng múi giờ khai báo tường minh
    `Asia/Ho_Chi_Minh`, qua **một chỗ duy nhất**. Lưu `timestamptz` (UTC). Cấm `now()::date`,
    `CURRENT_DATE`, `DateTime.Today`. Tiến trình phải tra được múi giờ lúc khởi động, không được thì
    **dừng** (không chạy tiếp với múi giờ sai).
15. **Ngẫu nhiên quyết định tiền dùng RNG mật mã** (`RandomNumberGenerator`), không dùng `Random`.
    Admin set kết quả qua trang quản trị P8 (chưa làm) là tính năng hợp lệ — xem mục Bối cảnh dự án.
16. **Phanh / chốt chặn hỏng thì ĐÓNG** (từ chối), không bao giờ mở.
17. **Bot chỉ thấy đúng thứ người chơi thấy**: não bot nhận cùng "góc nhìn người chơi" mà client nhận,
    không bao giờ nhận trạng thái bàn đầy đủ. Server không bao giờ gửi bài úp cho ai chưa có quyền xem.
18. **Chuyển trạng thái bằng cập nhật có điều kiện**: `UPDATE … SET status = <mới> WHERE id = … AND
    status = <cũ>` rồi **kiểm số dòng = 1**, trong cùng giao dịch với tiền. Cấm "đọc trạng thái rồi mới
    ghi". (Hệ cũ: job hoàn tiền đọc `IsFinish` bằng `NOLOCK` rồi đặt `IsFinish = 1` vô điều kiện ⇒ người
    chơi vừa được trả thưởng vừa được hoàn cược.)
19. **Chỉ báo "thành công" ra ngoài SAU KHI tiền đã `COMMIT`** — cho cổng thanh toán, hàng đợi, client.
    Lỗi ⇒ trả mã lỗi để bên kia gửi lại (an toàn vì có khoá chống trùng). Bộ xử lý của outbox cũng không
    được nuốt lỗi một phần rồi trả về bình thường. (Hệ cũ: callback nạp trả `Success` khi cộng tiền thất
    bại ⇒ cổng ngừng gửi lại, người chơi mất tiền nạp; bộ ghi sổ game bài nuốt lỗi từng khoản ⇒ hộp thư
    báo đã nhận, tiền treo không bao giờ được thử lại.)
20. **Đọc lỗi không bao giờ trả giá trị mặc định** (`0`, rỗng) trên đường tiền — ném lỗi. (Hệ cũ: đọc
    quỹ hũ lỗi trả `0` rồi ghi đè quỹ thành `0`.)
21. **Mọi bảng có khoá chính.** (Hệ cũ: bảng quỹ không khoá chính, một dòng trùng đã gây cộng tiền hai lần.)

### 3.3 Khi sửa mã đường tiền

- Soi đối kháng **nhiều vòng**, và soi lại **chính bản vá** (hệ cũ: 3 vòng tìm 36 lỗi, mỗi vòng tìm
  ra lỗi nằm trong bản vá của vòng trước).
- Mỗi thay đổi kèm test tái hiện kịch bản hỏng: giao lại, chết giữa chừng, đua song song.
- Bài học P1 (soi đối kháng sổ cái, 2026-10-05 — chi tiết ở `docs/NHAT-KY.md`):
  - **Trigger `BEFORE` không được có tác dụng phụ.** PostgreSQL chạy trigger `BEFORE ROW` cả cho dòng mà
    `INSERT … ON CONFLICT DO NOTHING` sau đó **vứt đi** ⇒ trigger cộng số dư ở `BEFORE` từng cho phép in
    tiền. `BEFORE` chỉ tính/kiểm `NEW`; mọi ghi chép làm ở `AFTER ROW`.
  - **Không `NOTIFY` trong giao dịch tiền**: nó lấy một khoá toàn cụm lúc `COMMIT`, xếp hàng mọi commit.
    Đánh thức bên nhận **sau** `COMMIT`; bên nhận vẫn quét định kỳ phòng mất báo thức.
  - **Hàm `SECURITY DEFINER` thuộc một vai trò riêng `NOLOGIN`** chỉ có đúng quyền nó cần — không thuộc
    chủ DB hay superuser.
  - **"Cùng giao dịch DB" kiểm bằng `xid8` (`pg_current_xact_id()`) VÀ `xmin`**. `xid8` không ghi được
    nhưng bị bản dump chép nguyên ⇒ khôi phục sang cụm mới thì giao dịch về sau **trùng** lại giá trị cũ
    (vòng 2 bắt được); `xmin` thì bản sao logic nào cũng viết lại. Mốc thời gian: trùng được và tự điền được.
  - Vai trò runtime phải bị **hạ quyền tường minh** (`ALTER ROLE … NOSUPERUSER …`) kể cả khi đã tồn tại,
    và có `lock_timeout` / `statement_timeout` / `idle_in_transaction_session_timeout`. Kiểm tư cách thành
    viên **cả hai chiều**: ai là thành viên của `ledger_definer` thì thừa hưởng quyền sửa số dư.
  - **Sau `COMMIT` không làm gì có thể ném lỗi hay phải chờ** — nhất là xin **kết nối thứ hai** từ bể khi
    vẫn giữ kết nối thứ nhất: đủ nhiều lệnh cùng lúc là cả bể tự khoá chết (bản vá vòng 1 đã gây đúng lỗi này).
  - **Hợp đồng lỗi có BA loại**: "gửi lại cùng khoá" (chỉ vài loại có tên) · "bị từ chối, chưa ghi gì" (có kiểu
    rõ ràng) · còn lại chỉ nghĩa là "lời gọi này dừng" — **không nói gì về khoá**, cấm bù trừ (hoàn/huỷ bằng khoá
    mới) dựa vào nó. Vòng 2 cho lỗi lạ là "gửi lại" ⇒ lặp vô hạn; vòng 3 cho huỷ (`OperationCanceledException`)
    là "chưa ghi" ⇒ có đường tiền đi hai lần.
  - 🔴 **Kiểm tra hoãn tới `COMMIT` phải xếp hàng theo TỪNG thay đổi**, không một lần cho cả nhóm: vai trò nào
    cũng `SET CONSTRAINTS … IMMEDIATE` được để kích kiểm tra **sớm** — kiểm tra xếp một lần cho cả giao dịch sổ cái
    bị "tiêu" lúc còn cân, bút toán chèn sau không ai kiểm. Vòng 3 làm vậy để `COMMIT` nhanh; vòng 4 bắt được:
    vai trò runtime in 1.000.000 xu trên DB nháp. Muốn nhanh thì giữ kiểm từng thay đổi nhưng làm mỗi lần kiểm rẻ.

---

## 4. 🔴 Chốt kiểm — verify bằng hiện vật

- **Mỗi chốt kiểm mới phải được ĐỘT BIẾN THỬ**: cố ý tạo đúng lỗi nó phải bắt (bỏ `CHECK`, bỏ
  `UNIQUE`, đổi `As` → `as`, nuốt exception…), chứng minh nó **ĐỎ**, rồi khôi phục. Ghi phép đột biến
  vào commit hoặc `docs/NHAT-KY.md`. Chốt chưa đột biến thử chỉ là đồ trang trí.
- **Verify bằng hiện vật, không bằng log**: `COUNT(*)` trên DB thật, restore bản sao lưu ra rồi đếm,
  gọi endpoint thật, chạy client thật. Dòng log "đã xong" không chứng minh gì.
- Những phép kiểm **đã từng nói dối** — đừng lặp lại: `SET IDENTITY_INSERT … OFF` đặt `@@ROWCOUNT`
  về 0 · `sys.partitions.rows` giữ số của DB gốc trong bản sao rỗng · .NET đổi `/` thành `\` trong
  tên mục zip · kết luận "không có dữ liệu" vì nhìn **tên tệp** · bảng đếm cắt ở **top-20** bỏ sót
  dòng quan trọng · **`grep -c $'\r'` trong Git Bash của máy này đếm ra MỌI dòng của tệp LF** (kiểm
  CR/BOM bằng đọc nhị phân hoặc `git ls-files --eol`) · kịch bản làm cứng SSH **in ra**
  `passwordauthentication yes` rồi vẫn đi tiếp (giờ nó tự khẳng định và thoát lỗi) ·
  **`docker compose up -d --build --wait` exit 0 trong khi container cũ vẫn chạy** (triển khai chỉ xong
  khi `/health/version` trả đúng commit) · **`dotnet test` không biên dịch các host** (CI phải build cả
  solution trước) · **mã thoát của `lệnh | tail` là của `tail`** (luôn 0 — CI bị giết vẫn "exit 0"; ghi ra
  tệp rồi lấy `$?`, hoặc `${PIPESTATUS[0]}`) · **Npgsql `WaitAsync(0)` nghĩa là CHỜ MÃI** (thời gian còn lại
  dưới 1 ms làm tròn về 0 đã treo CI 10 phút) · **`docker exec` thiếu `-i` chạy 0 phép kiểm mà vẫn báo
  PASS** (stdin rỗng) · **đồng hồ ảo của test nhanh hơn đồng hồ thật ~50 lần: não tốn 100 ms thật là 5 s ảo, che mất khoảng chờ cần đo** (đột biến bỏ chờ vẫn xanh; đo bằng bot não tức thì) · **`| head` dưới `pipefail` giết kịch bản bằng SIGPIPE** · **Python chạy `.pyc` cũ** sau
  một lần sửa cùng cỡ, cùng giây (chạy kiểm bằng `python -B`) · **`dotnet test` ngoài `backend/`** (không thấy
  `global.json`) chạy 0 bài · **Compose nội suy `$…` trong `.env`**: mã băm `$2a$14$…` bị cắt còn `$2a$14`
  (lưu base64) · **yêu cầu bị CSP chặn không hiện trong nhật ký mạng**, Playwright bỏ qua `data:`/`blob:` (bắt
  qua sự kiện `securitypolicyviolation` và phiên CDP riêng) · **`Timeout.InfiniteTimeSpan` là −1 ms**: dùng nó cho "không có
  hạn" rồi hỏi "đã quá hạn chưa?" (`<= 0`) ⇒ mọi socket bị đóng ngay sau đăng nhập (P3; dùng `TimeSpan?`) · **khung đóng ghi
  thẳng lên socket VƯỢT các khung trả lời còn trong hàng gửi** (đóng = xả hàng trước) · **hai bộ test có DB chạy song song cùng
  migrate ⇒ `ALTER ROLE` cùng một vai trò toàn cụm ⇒ `XX000 tuple concurrently updated`**: cả một bộ test đỏ — hoặc xanh nhờ
  may (fixture giữ khoá tư vấn trong DB gốc).
- Một chốt kiểm "không thấy lỗi" phải chứng minh nó **đã nhìn thấy dữ liệu**: đếm số mục đã kiểm và đòi
  có mặt một mục biết trước — nếu không, quét nhầm chỗ cũng ra "sạch".
- 🔴 **Test đường tiền chạy trên PostgreSQL THẬT** (container dựng riêng cho test, cùng phiên bản với
  production). Cấm EF Core InMemory hay SQLite thay PostgreSQL — chúng không thực thi giao dịch và
  ràng buộc như PostgreSQL; test xanh mà không chứng minh gì.
- **Bộ kiểm xanh chỉ chứng minh thứ được kiểm.** Mỗi tuyến client dùng (từng lệnh REST, từng loại
  khung WebSocket — ở **cả hai** mã hoá MessagePack và JSON) phải có ít nhất một bài đi thật đầu–cuối.
  Hệ cũ có 281 bài xanh trong khi cả tuyến Simms chưa có bài nào đi thật.
- Vá một chỗ ⇒ quét mọi chỗ **cùng hình dạng** trước khi báo xong.

---

## 5. Kết luận, nguồn sự thật, và hỏi

- **Trước khi nói "không có / không được / không tồn tại"**: `grep` / đọc, rồi nêu bằng chứng
  `file:dòng`. Kết luận theo ấn tượng là lỗi nghiêm trọng.
- **Giao thức lấy từ nguồn, không đoán**: mã client (`Client/assets/**/_restored_scripts/**`, dẫn
  `file:dòng`), `mock_p7.py`, hoặc bắt gói. Không có nguồn thì hỏi hoặc đề xuất cách lấy — không bịa
  rồi "chỉnh dần".
- Tài liệu trong `docs/` (kể cả tệp này) là tóm tắt. Mâu thuẫn với mã nguồn thì **mã nguồn thắng** —
  và sửa tài liệu ngay.
- **Không rõ thì DỪNG và HỎI**: nghiệp vụ, mức cược, luật, tên bảng, hình dạng gói tin. Có nhiều cách
  hiểu thì liệt kê ra, không tự chọn im lặng.
- **Không tự vẽ việc**: backend làm cho client chạy **đúng hành vi gốc**. Muốn cải tiến thì đề xuất
  riêng, sau khi bản nguyên xi đã chạy.
- Thấy việc làm tay dễ sai hoặc lâu ⇒ chủ động đề xuất công cụ (ưu tiên mã nguồn mở có sẵn).
  Cài đặt hay đổi hệ thống vẫn phải xin duyệt.

---

## 6. Quy trình

1. **Plan trước, code sau.** Việc nhiều bước: viết plan ngắn, mỗi bước có tiêu chí verify kiểm được,
   **chờ duyệt** rồi mới làm.
   ```
   1. [Bước] → verify: [hiện vật kiểm được] + [phép đột biến chứng minh chốt kiểm kêu]
   ```
2. Có nhiều cách ⇒ trình bày A/B kèm đánh đổi. Thay đổi chạm nhiều module ⇒ nói rõ trước khi sửa.
3. **Xong mỗi hạng mục**: ghi `docs/NHAT-KY.md` (việc gì, tệp chính, nghiệp vụ đổi gì, cạm bẫy và
   đánh đổi), rồi commit (tiếng Anh, không bí mật).
4. Không bao giờ bỏ qua hook hay kiểm thử để "cho qua".

---

## 7. Sửa client

**Chỉ thị chủ dự án (2026-10-05):** backend xây lại bằng công nghệ mới; client được **sửa để hợp với server
mới**, không giữ lỗi hay cơ chế cũ chỉ vì bản gốc có. Cái gì nâng cấp được thì làm **dứt điểm một lần**,
không chắp vá. Cụ thể:
- **Được sửa thẳng** (kỹ thuật, người chơi không thấy khác): hạ tầng tải/khởi động, cơ chế cũ của nhà vận
  hành cũ (dự phòng tên miền, thử lại ngầm, theo dõi bên thứ ba), khoá/tên miền/bí mật của chủ cũ, lỗi
  của bản dịch ngược, chỗ gây tải hoặc làm khó CSP — kèm phép kiểm đầu–cuối chứng minh vẫn chạy.
- **Đề xuất trước khi làm**: thay đổi người chơi **thấy** (giao diện, luật, luồng màn hình, thương hiệu)
  hay đổi hành vi nghiệp vụ.
- Mọi thay đổi sửa ở **nguồn** (repo `Client`: `build-templates/`, `assets/**`, `Client/_TAI_LIEU/lop-client/`),
  rồi **build lại** bằng quy trình tái lập được — không bao giờ sửa tay trong bản build. Mỗi thay đổi ghi
  vào `docs/VA-CLIENT.md`: tệp, dòng, lý do, cách kiểm.

🔴 **Cấm đổi** (giới hạn kỹ thuật, không phải chính sách): tên thuộc tính trong prefab, tên hàm mà prefab
gọi, uuid trong `.meta`, tên sự kiện, tên lớp bị tra bằng chuỗi — đổi là hỏng **IM LẶNG**.

---

## 8. Ranh giới kiến trúc (chi tiết và lý do ở `docs/KE-HOACH-NEN-TANG.md`)

- **Một database PostgreSQL**, tách module bằng **schema**. Không bao giờ dựa vào giao dịch xuyên
  database (PostgreSQL không làm được — hệ cũ thì dựa vào đúng điều đó).
- **Nghiệp vụ trong C#.** SQL chỉ gồm: định nghĩa bảng, ràng buộc (kể cả trigger **chỉ để khẳng định
  bất biến**), truy vấn. Không stored procedure chứa nghiệp vụ.
- **Tầng luật game thuần**: không I/O, không đồng hồ, không RNG tự tạo — mọi thứ tiêm vào. Test được
  hàng vạn ván ngoài tuyến.
- **Real-time nói đúng giao thức của client**: WebSocket thô, phong bì mảng `[type, zone, …]`,
  mã hoá **MessagePack (mặc định của client)** và JSON. Không dùng SignalR cho lưu lượng client —
  client không biết bắt tay SignalR.
- 🔴 **Định tuyến lệnh theo (zone, phòng → game, cmd) — không bao giờ theo `cmd` đơn thuần.** Mã lệnh
  game bài của client va nhau (704 là BÁO SÂM ở Sâm nhưng là TỐ ở Liêng) và khung trong phòng
  `[5,"Simms",roomId,{cmd}]` không mang mã game. Hệ cũ "giải" bằng một tiến trình cho mỗi game — không
  lặp lại.
- Vòng đời tiến trình do **Docker** quản, không do web server. Tiến trình giữ bàn phải xử `SIGTERM`
  êm: ngừng mở ván mới, kết thúc hoặc huỷ-hoàn ván dở, rồi mới thoát.
- Hạ tầng thêm vào = nợ vận hành trả hằng ngày. Chưa dùng Orleans, RabbitMQ, YARP; muốn thêm phải có
  **số đo** chứng minh cần.

---

## Bảng thuật ngữ (khái niệm game → tên trong mã)

| Tiếng Việt | Trong mã | | Tiếng Việt | Trong mã |
|---|---|---|---|---|
| ván | `Round` | | sổ cái / bút toán | `Ledger` / `Entry` |
| bàn | `Table` | | khoá chống trùng | `IdempotencyKey` |
| ghế | `Seat` | | hộp thư đi | `Outbox` |
| cược / mức cược | `Bet` / `Stake` | | quỹ bot | `BotTreasury` |
| nồi / nồi phụ | `Pot` / `SidePot` | | nhà cái | `House` |
| phế | `Rake` | | hũ | `Jackpot` |
| két | `Safe` | | ví bàn (chip) | `TableStack` |
| tố / theo / úp bỏ | `Raise` / `Call` / `Fold` | | mua chip vào bàn | `BuyIn` |
| chặt (TLMN) | `Chop` | | ngày nghiệp vụ | `BusinessDay` |
| đối soát | `Reconcile` | | huỷ ván và hoàn tiền | `VoidAndRefund` |
| cửa (Tài / Xỉu) | `Side` (`Tai` / `Xiu`) | | xúc xắc | `Dice` |
| cân cửa / phần khớp | `Balancing` / `Matched` | | hoàn cân cửa (một lượt) | `BetRefund` |
| số phiên (client) | `Sid` | | xét nhận cược | `BetAdmission` |
| quyền lái ván | `Lease` | | lô cược | `BetBatch` |
| người lái ván | `RoundDriver` | | người kể / người nhận khung kể | `Narrator` / `Watcher` |
| chat kể trực tiếp / dòng chờ quá lâu, không kể nữa | `LiveChat` / `Held` | | bộ nhịp đánh thức zone (khung kể chờ được) | `WakePump` |
| ngân sách lệnh theo người chơi (mọi socket của người đó) | `PlayerBudgets` | | kể lại (ảnh chụp thay khung kể) | `Retell` |
| lá bài / chất | `Card` / `Suit` | | heo (lá 2) | `Two` |
| tổ hợp bài | `Combination` | | đôi / xám / tứ quý | `Pair` / `Triple` / `FourOfAKind` |
| sảnh | `Straight` | | ba / tứ đôi thông | `ThreePairStraight` / `FourPairStraight` |
| hàng (bộ chặt được heo) | `Bomb` | | vòng đánh | `Trick` |
| bỏ lượt | `Pass` | | chia bài | `Deal` |
| ăn trắng | `InstantWin` | | thối (heo / hàng còn trên tay) | `Held…` |
| cóng | `NeverPlayed` | | đút 3 bích | `ThreeOfSpadesFinish` |
| ván khởi đầu (của một bàn) | `OpeningRound` | | số tiền thua tối đa một ván | `MaximumLoss` |
| chủ bàn | `TableOwner` (không dùng `Host`: đó là tiến trình) | | sẵn sàng | `Ready` |
| máy chủ bàn / số máy chủ bàn | `TableServer` / `Slot` | | quyền giữ slot (một lần khởi động) | `SlotClaim` |
| rào (theo lần khởi động) | `Fence` / `Epoch` | | nghỉ dần | `Retire` |
| quét (bàn, ván của epoch cũ) | `Sweep` | | cửa bàn | `TableDoor` |
| tiền giữ (lúc chia) | `Hold` | | số ròng của một ghế | `Net` |
| cách ly (ván) | `Quarantine` | | khoản kẹt ở ví bàn | `StrandedStack` |
| công tắc game (không chia ván mới) | `GameSwitch` | | thông báo cho người chơi | `PlayerNotice` |
| sổ ghế | `SeatRegistry` | | bộ ghi sổ ghế | `RegistryWriter` |
| chỗ giữ trước | `Reservation` | | bể ghép bàn / số bể | `Pool` / `PoolNumber` |
| gắn socket–ghế | `RoomBinding` | | hàng khung của một lần gắn | `SeatWatch` |
| lời kể | `Narration` | | khung cả bàn / khung riêng một ghế | `TableFrame` / `SeatFrame` |
| góc nhìn một ghế | `RoundView` | | biên bản ván | `RoundRecord` |
| ảnh chụp bàn | `TableSnapshot` | | nối lại (vào lại ván) | `Resume` |
| ngồi xem | `Viewer` | | vắng mặt | `Absent` |
| nước máy đánh hộ | `MachineMove` | | đi đầu vòng | `Lead` |
| phiếu vào bàn (`ri`) | `TableTicket` | | phòng đang có ghế (`lr`) | `TableLastRoom` |
| tiền chặt | `ChopAmount` | | người hết bài (dòng `fP` của `252`) | `Finisher` |
| tài khoản thử | `TestAccount` (`is_test_account`) | | đánh dấu tài khoản thử | `TestAccountMark` |
| làn thư của bàn (nội bộ / người chơi) | `Lane` (`TableMailbox`) | | câu hỏi gửi bàn, chờ có hạn | `TableAsk` |
| người nghe của bàn (ai nhận lời kể nào) | `TableAudience` | | cái nhìn nhanh về bàn | `TableGlance` |
| quãng im lặng sau ảnh chụp | `SnapshotQuiet` | | pha kết quả | `Showing` / `ResultPhase` |
| ván còn ngờ (giữ / quyết toán chưa rõ kết cục) | `InDoubt` | | thư mục bàn | `TableDirectory` |
| còn sống (có ping gần đây) | `AliveWithin` | | còn người đứng sau (ghế) | `IsAlive` / `SinceLastPing` |
| bộ gỡ ván còn ngờ | `DoubtSweep` / `SweepRoundsInDoubt` | | huỷ trước khi chia | `NotDealt` |
| gốc tính phế | `Collected` | | mã dòng ghế (một lần ngồi) | `SeatRowId` |
| giữ LogIn chờ | `HoldLogIn` | | điều đã xảy ra với ván lúc bàn đóng | `RoundFate` |
| số dư quyết toán ghi cho ghế | `Settled` | | bắt đầu bị từ chối | `RefuseStart` |
| bản chép ván (bài chia + từng nước, phát lại được) | `RoundTranscript` | | một nước đã ghi | `RecordedMove` |
| ghế khác trong góc nhìn (số lá, đã bỏ lượt) | `OtherSeat` | | khung chia bài / khung nối lại | `DealFrame` / `ResumeFrame` |
| khung đánh / bỏ lượt / kết quả | `PlayedFrame` / `PassedFrame` / `ResultFrame` | | phần dư của hạn lượt (sau thanh đếm) | `TurnMargin` |
| quãng hoạt cảnh chia bài | `DealAnimation` | | phần còn lại của thanh đếm | `BarLeft` |
| dấu "bàn này đã chia ván" (trí nhớ của bàn) | `DealtHere` | | đường dẫn game không được chạm | `ProtectedPaths` |
| bộ nhớ giữ gì của một dòng ghế | `RowHeld` / `HeldAs` | | phép tìm dòng ghế "có thể đã có" | `SeatMayExist` (the look) |
| thu lại dấu sẵn sàng | `TakeReadyBack` | | điều bàn đếm và ghi (sau khi trạng thái đã đổi) | `Say` |
| ghế im (gắn mà hết ping) | `Silent` seat | | ngân sách của một lần đọc (khác ngân sách của lời hỏi) | `CoalescedRead.Budget` |
| lệnh đọc bị bỏ lại (chưa về trong ngân sách) | `LeftBehind` | | cổng đường cấm của một bước game (người gộp chạy) | `tools/protected_paths.py BASE TIP` |
| đường tới các bàn ở cổng | `RoomServices` | | ghế tụt lại (hàng khung đầy) | `SeatBehind` |
| khung lạc người nhận | `Misdirected` | | lượt của watch trên vòng VIỆC | `SeatTurn` |
| vị thế người chơi với bàn (ghế đang mở, thông báo) | `Standing` / `PlayerStanding` | | giữ LogIn trên đường của slot | `SlotHold` |
| các lần đóng của phòng | `JoinUnserved` / `LeaveUnserved` / `SlotElsewhere` / `SlotNotReady` | | kết cục của một lệnh phòng | `Early` / `Shed` / `Unbound` / `Unlisted` / `AnotherRoom` |
| chính sách ghế ở bàn đang chờ / nhịp xét | `IdlePolicy` / `PolicyTick` | | hạn giữ chỗ: vắng / im / chưa sẵn sàng | `AbsentSeatKept` / `SilentSeatKept` / `NotReadyKept` |
| chủ bàn không bắt đầu / bàn một người | `OwnerIdle` / `AloneKept` | | game còn mở (khung hỏi host) | `GameIsOpen` |
| rời vì không hoạt động (câu aa) | `Inactive` | | nhịp ghi nhận báo cáo | `ReportEvery` |
| việc đã vào hàng của bộ ghi sổ ghế / đã ghi xong | `Queued` / `WhenWritten` | | hạn một lần INSERT ghế còn có thể commit | `SeatInsertMayCommitFor` |
| dòng ghế không phải của host này | `NotOurs` | | luật một dòng chat (host trao cho khung) | `ChatLine` |
| tụ cược / cửa Sicbo (id 1..52 của client) | `Gate` (`GateKind`) | | tỷ lệ trả "1 ăn N" (trả N × cược, gồm vốn) | `ReturnMultiple` / `Paytable` |
| Đôi / Bão bất kỳ / Bộ ba / Cặp số / Cược 1 mặt / Tổng (Sicbo) | `SpecificDouble` / `AnyTriple` / `SpecificTriple` / `TwoDiceCombination` / `SingleFace` / `Total` | | thưởng Thiềm Thừ (cửa thưởng × hệ số 2/5/10/88) | `RoundBonus` / `BonusMultipliers` / `BonusOdds` |
| phần nhà cái giữ của một ván (âm khi ván trả nhiều hơn thu) | `HouseNet` | | nguồn ngẫu nhiên tiêm vào luật | `IRandomSource` |
| phong bì cc30 (`q52` lên, `"1"`/`"2"` xuống) / phụ kiện nhị phân / giữ chỗ | `Cc30Envelope` / `Attachment` / `Placeholder` | | khoá XOR của một kết nối cc30 (lấy từ `sId`) | `Cc30Key` |
| lịch sử kết quả / lịch sử cược của mình / top thắng ngày (popup cc30) | `LastResults` / `PlayerHistory` / `TopWinners` | | cấu hình từ xa cc30 / số ván kể từ thưởng gần nhất | `RemoteConfig` / `LastBonusCount` |
| kể một dòng chat cho bàn Sicbo (người và bot) / chat của bot Sicbo (mỗi host nói với người chơi của nó) | `SicboRoom.Tell` / `SicboBotChatter` | | bot gọi cửa vừa cược / phản ứng kết quả / câu vu vơ / tâm trạng biểu cảm | `Call` / `Reaction` (`Finished`) / `Idle` / `WinEmotions`·`LossEmotions`·`ThinkingEmotions`·`IdleEmotions` |
| tên bot giống người thật (bộ sinh tên) | `BotNames` | | đổi tên bot (chỉ bot, hàm DB `identity.rename_bot`) | `BotRenamer` |
| danh sách bot + khán giả của bàn Sicbo (chỉ tên và con số, không tiền — KHÁC đám đông tiền thật của Tài Xỉu) / bàn ảo Sicbo (khách ngồi ghế + đám đông "a", chỉ hiển thị: không cược, không dòng DB, không sổ cái) | `SicboCrowd` (`Roster`, `Audience`) / `SicboVirtualTable` (`SicboVirtualPlan`, số đo live `SicboLiveShape`) | | khách của bàn ảo (bot ở bàn, tiền ảo) / dải tiền bot ngồi ghế 20 tr–200 tr (mọi game có ghế) | guest (`SicboGuest`) / `BotSeats` |
| đám đông Tài Xỉu (người chơi `kind = 3`) / quỹ đám đông (mỗi cửa một quỹ, cược tiền thật) | `Crowd` / `CrowdPool` | | danh tính đám đông (chỉ là một cái tên: không ví, không đăng nhập) | crowd identity (`ProvisionCrowdIdentityAsync`) |
| cục cược của quỹ (cách chia thành phần cược hiện ra, lưu trước khi cược) | `CrowdChunk` | | cài đặt đám đông (bảng `game.crowd_settings`, đọc lại mỗi ván) | `CrowdSettings` / `CrowdSettingsStore` |
| trần thua một ván (hai quỹ không chênh quá) / cân kèo (quỹ nghiêng ngược người chơi) | `CounterCap` / counter (`Counter*`) | | tên giống người thật cho máy (bot, danh tính, quỹ) | `LifelikeNames` |
| kế hoạch ván của đám đông (nhịp, tiền nền, tên mới) / một nhịp dự kiến | `CrowdPlan` / `CrowdSlot` | | bản chia (tên theo ca, một cửa/ván, tiền lệnh con giữ số chữ số như người thật) / lệnh con | `CrowdSplit` / `CrowdShare` (`CrowdShares`) |
| một cửa của ván theo đám đông (tên chưa hiện, tên đã hiện) | `CrowdCast` | | thế đứng của ván lúc ghi nhịp (chắc chắn / tối đa) / phòng còn lại dưới trần thua | `CrowdStanding` (`Sure` / `Most`) / `Headroom` |
| hiển thị đám đông (nở nhịp thành lệnh con, chia hoàn từ cuối) / phần đám đông cộng vào số người một cửa | `CrowdDisplay` / `TaiCrowd`·`XiuCrowd` (`CrowdPlayers`) | | kiểm đối soát "đám đông hiện đúng như đã cược" | `CrowdShownAsItBet` |
| chia tên đám đông giữa các game (một tên một nơi một lúc; mỗi chỗ rút riêng, gid nhỏ trước) / số rút của một tên cho một chỗ / công dụng của tên: ứng viên ghế, khách đứng, người đua Vinh danh | `CrowdNames` (`InUse`, `Free`, `HeldBy`, `Stay`) / `CrowdNames.Draw` / `CrowdUseKind` (`Seats`, `Guests`, `Racers`) | | cấu hình chia tên (`Crowd:Reserve`, `Crowd:Uses`) / phần tên không đua top nào hôm nay (D) / một chỗ dùng tên (cỡ, thời gian ở lại) | `CrowdUses` (`CrowdUse`) / `CrowdUses.Placeable` / `CrowdPlace` |
| độ đầy phòng (đường cong ngày mượt, không nhiễu) | `BotAudience.Fullness` | | giữ đăng nhập cả kho bot (worker, 30 phút một lần) | `BotLoginKeeper` |
| tên đại gia ảo (1% tên đám đông, cố định theo id, chỉ hiện ở Tài Xỉu) / các tên đại gia của một ván | big name (`CrowdSplit.IsBigName`, `CrowdSplit.BigNames`) / `CrowdBigCast` | | lượt vào của đại gia (một nhịp quỹ, một lệnh con, 50–500 tr) / kế hoạch lượt vào của ván | `CrowdBigEntry` (`CrowdShares.Big`, cột `crowd_chunk.big`) / `CrowdBigPlan` |
| lãi/lỗ của một lệnh con như 1007 hiện (dùng chung cho top) | `CrowdDisplay.ShareNet` | | tên đám đông chat thay bot mặt (phòng của ván, câu vu vơ, đại gia gọi cửa) | `TaiXiuCrowdChatter` (`SetRoom`, `Idle`, `OnBigEntry`) |
| người chơi thử đo phần khớp lệnh trễ của Tài Xỉu (LoadGen) | `probe-taixiu` (`TaiXiuProbe`) | | | |
| ván cho người xem (ghế không được chia, vào giữa ván) / ảnh chụp của ván cho người xem | `IWatchedRound` (`WatchOf`) / `WatchFrame` (`…Frames.WatchSnapshot`) | | góc nhìn chung của ván (thứ cả bàn thấy, không chỗ cho tay bài) / trang đang xem một ván (client, vá #22) | `PublicView` (`Round.PublicOf`) / `isWatchingRound` |
| Bầu Cua (6 con: nai, bầu, gà, cá, cua, tôm) | `BauCua` (`Animal`: Deer, Gourd, Rooster, Fish, Crab, Shrimp — eid 0..5) | | số mặt trùng của một cửa | `CountOf` (0..3) |
| họ game (phần chung mọi bản) / bản game (phần riêng một bản) | tên game trần (`BauCua`) / tên bản (`LocThu`, `TuLinh`, `Classic`, `Live`) | | Bầu Cua Lộc Thú / Bầu Cua thường / Bầu Cua live | `LocThu` (gid 16) / `Classic` (gid 12) / `Live` (gid 323) |
| Xóc Đĩa Tứ Linh / Xóc Đĩa thường / Xóc Đĩa live | `TuLinh` (gid 14) / `Classic` (gid 9) / `Live` | | | |
| gửi két / rút két (một lần chuyển của người chơi) | `SafeMove.Deposit` / `SafeMove.Withdrawal` (`PlayerSafe`) | | chuyển két trên sổ cái (tham chiếu của giao dịch) | `LedgerReferenceKind.SafeTransfer` (8) |
| hộp thư của người chơi / một thư (xoá = ẩn) | `LobbyMailbox` / `MailItem` (`lobby.mail`) | | tin tức sảnh / một tin / thu hồi tin | `LobbyNews` / `NewsItem` / `RetractAsync` (`lobby.news`) |
| chuông thư + chấm tin mới của một sảnh (cmd 104 `ur`, `na`) / đọc chúng sau LogIn (hàng có trần, làn nền) | `InboxBadge` (`UnreadMail`, `NewNews`) / `BadgeQueue` (`LobbyBadges`) | | sự kiện bus: chuông của một người / có tin mới / NOTIFY trong giao dịch ghi | `player.inbox` (`PlayerInboxChanged`) / `lobby.news` (`LobbyNewsPublished`) / `TransactionalNotify` |
| lịch sử chơi (popup hồ sơ: mọi ván mọi game — KHÁC popup lịch sử cược trong từng game) / một dòng (một ván) | `GameHistory` / `HistoryLine` | | thời gian lưu lịch sử (0/2/15/60 phút) / xoá lịch sử | keep time (`KeepMinutes`, `history_keep_minutes`) / `HideAll` (`history_hidden_before`) |
| cách bắt đầu ván: chủ bàn bắt đầu / sẵn sàng rồi đếm ngược (họ `BaseBettingGame`) | `StartPolicy.OwnerStarts` / `StartPolicy.ReadyThenCountdown` | | mời sẵn sàng (204) / đếm ngược tới ván (`START_BETTING {T}`: 607, 708) / chủ bàn chia ngay (698) | `ReadyInvite` / `Countdown` / `StartNow` |
| danh sách bàn `300`: dòng theo bể có người / một dòng mỗi mức cược | `TableListing.PoolsWithPlayers` / `TableListing.EveryStake` | | lời kể cho các ghế KHÔNG được chia (người xem) | `Narration.Undealt` |
| mô hình tiền của bàn bài: giữ theo ván / ví bàn (mua chip) | `CardMoneyModel.HoldPerRound` / `CardMoneyModel.TableStack` (`money_model` 1 / 2) | | luật mua chip (số mức cược ít nhất / nhiều nhất / ít nhất để được chia) | `BuyInRules` (`LeastStakes` / `MostStakes` / `DealtFromStakes`; số tiền `LeastBuyIn` / `MostBuyIn` / `LeastDealt`) |
| lần mua chip (T1) / câu trả lời của một lần mua (nhớ theo dòng ghế + số thứ tự) | `BuyInAsync` (`BuyInRequest`, `BoughtIn`) / `game.card_buy_in` | | trả chip về ví chính (T4) / bộ trả chip mắc kẹt | cash-out (`tx:card-cashout:`) / `CashOutStrandedAsync` (`StackSweep`) |
| chip lúc chia / chip sau ván (của một ghế) | `DealRequest.Chips` / `chips_after` (`SeatPayout.Chips`) | | ghế thiếu chip ở bàn chờ (giữ chỗ chờ nạp) | short seat (`ShortSince`, `ShortSeatKept`) |
| điều kiện vào bàn (số dư tối thiểu, phiếu vào bàn có mMBI/MMBI) | `TableEntry` (`ToSit`, `Ticket`) | | danh sách bàn `300` từng bàn một (game mua chip) / một bàn mở trong danh sách | `TableListing.EveryTable` / `TableCount` (`ReadTablesAsync`) |
| đặt phòng (`315`) / trả chỗ đặt (`316`) / chỗ đã đặt | `BookAsync` (`RoomBookRequest`, `RoomBooking`) / `Unbook` / `Booking` (`TablePolicy.Booking`, `BookingGrace`) | | đối soát ví bàn: ví bàn được giải thích (R1) / lần ngồi trả đủ chip (R3) / chỉ bàn bài động vào ví bàn / giao dịch lần ngồi là tiền của chính người ngồi | `CardStackIsExplained` / `CardSittingPaysBackItsChips` (`CardStackStrandedAfter`) / `CardStackMovesOnlyAtTheTables` / `CardSittingMovesItsPlayersOwnChips` |
| Sâm Lốc (gid 2; họ game, một bản) | `SamLoc` (`Games.SamLoc`) | | hỏi "Báo Sâm?" sau chia / báo sâm / không sâm (`704 {ib}`) | `Declaring` / `Declare` (`SamDeclared`) / `Decline` (`SamDeclined`) |
| người báo sâm / mở ván đánh (hết hỏi, `703` không `fP`) | `DeclarerSeat` / `OpenPlay` (`PlayOpened`) | | ăn sâm / chặn sâm / bị bắt sâm | `SamWon` / `SamBlocked` / `SamCaught` |
| người giữ cửa (ghế liền trước người báo 1) / đền (trả thay) | `Gatekeeper` (`GatekeeperAtFault`) / `Compensates` | | về bằng 2 (về nhất mà nước cuối có lá 2) | `WentOutOnTwo` |
| hai tứ quý đánh một lần (chặt đôi 2) | `TwoFoursOfAKind` | | nhãn kết quả dưới ghế (`lt` của `701`) | `ResultMark` |
| tới trắng Sâm: đồng hoa / tứ quý 2 / 3 xám / 5 đôi / sảnh rồng / sảnh rồng đồng hoa (`wcr` 1–6) | `SameColor` / `FourTwos` / `ThreeTriples` / `FivePairs` / `DragonStraight` / `SameColorDragonStraight` | | | |
| hai đồng hồ của việc hỏi "Báo Sâm?": hoạt cảnh chia / phần còn lại của thanh | `Asking` (`Animation` / `Rest`; `SamLocClock.DealAnimation` / `AskingRest` / `AskingCeiling`) | | một nhịp thanh báo Sâm (0,8 s) / phần còn lại của thanh khi nối lại (`rmT`, `gS 3`) | `DeclareBarStep` / `DeclareBarLeft` |
| người thắng ván trước (bộ nhớ bàn Sâm: ghế + người) | `Winner` (`SamLocGame.Remember` / `PreviousWinner`) | | nhãn một ghế trong `701` (ghế + `lt`) | `SeatMark` |
| Mậu Binh (gid 4) / chi (một hàng bài) / vị trí chi: "Chi 1" (5 lá mạnh nhất, `cs[0..4]`) · "Chi 2" · "Chi 3" (3 lá) | `MauBinh` / `Row` / `RowPosition` (`Back` · `Middle` · `Front`) | | điểm chi của client (`getMark`) / loại chi | `RowMark` / `RowKind` |
| mậu thầu / thú / thùng / cù lũ / thùng phá sảnh | `HighCard` / `TwoPair` / `Flush` / `FullHouse` / `StraightFlush` | | thưởng chi (số chi một chi thắng) / so chi giữa hai người | `RowMark.Multiplier` / `RowContest` |
| cách xếp 13 lá (thứ tự dây) / tự xếp lúc hết giờ | `Arrangement` / `AutoArrange` | | xếp xong (`603`) / xếp lại (`604`) / báo binh (`605`) | `Submit` / `Rearrange` / `Declare` |
| Mậu Binh (ăn trắng, mã `rr`) / binh lủng | `Natural` (`NaturalKind`) / `Fouled` | | sập hầm / sập làng / so binh (`rp`) | `Scoop` / `ScoopAll` / `Showdown` |
| bản chép nguyên văn luật của client (kể cả lỗi gốc) | `ClientRules` | | | |
| Liêng (bộ ba lá liên tiếp) / Sáp (bộ ba) / Ảnh, "Bộ Đội" (ba lá J/Q/K có đôi) / điểm (Liêng) | `HandKind.Straight` / `Triple` / `Pictures` / `Points` | | lá có chất cao nhất (so khi bằng bộ) / nhãn bài client (`rh` 0–12) | `Hand.BestCard` / `Hand.Label` |
| tiền sàn (Liêng) / nặn bài (pha xem bài trước vòng cược) | `Ante` / `Squeeze` (`RoundPhase.Squeeze`, `Round.OpenBetting`) | | xem / tất tay (Liêng) | `Check` / `AllIn` (`SeatAction`) |
| lật bài cho cả bàn xem (709, tối đa 2 lá) | `Show` / `CardsShown` (`SeatState.Shown`) | | khoảng tố được phép (tối thiểu / tối đa trên mức theo) | `RaiseRange` (`Least`, `Most`) |
| chip trên bàn của một ghế lúc chia (Liêng) | `Chips` (`RoundSetup.Chips`) | | người tranh một nồi / phần thắng từ người khác (gốc phế của nồi) | `Pot.Contenders` / `Pot.Take` |
| trí nhớ bàn Liêng (ghế thắng nồi chính ván trước) / pha nặn bài tính từ lúc chia (đồng hồ cả bàn) | `LiengMemory` (`PreviousWinnerSeat`) / `LiengClock.SqueezePhase` | | khung chia cho ghế không được chia (`700 cs []`) / khung mở cược (`701` không `fP`) / khung một nước cược (`701` có `fP`) | `UndealtFrame` / `BettingOpenedFrame` / `ActedFrame` |
| ván như `202` vẽ (mức bàn + mọi ghế được chia) / một ghế trong ván ở `202` / phần thêm của `202 re 1` | `LiengRoundOnTable` / `LiengSeatInRound` / `LiengResume` | | lời từ chối lệnh trong ván Liêng | `LiengWords` |
| Phỏm / Tá Lả (gid 8) / phỏm (bộ bài hạ được) | `Phom` / `Meld` (`MeldKind`) | | bộ ba–bốn cùng mặt / sảnh cùng chất (Phỏm — KHÁC `Straight` của TLMN) | `MeldKind.Set` / `MeldKind.Run` |
| bài rác (lá ngoài phỏm) / cách xếp bài (ít điểm nhất / ít lá dư nhất) | `Deadwood` / `Arrangement` (`Melds.Best` / `Melds.Tightest`) | | nọc (bài để bốc) / chiếu (lá đã đánh còn trên bàn) | `Stock` (`Deal.StockSize`) / `Discards` |
| bốc / ăn / hạ / gửi / đánh / báo ù (Phỏm) | `Draw` / `Eat` / `Lay` / `Send` / `Discard` / `Declare` (`MoveKind`) | | lượt hạ (lượt bắt đầu với 3 lá trên chiếu) / cây chốt (ăn trong lượt hạ) | `LayingTurn` (`IsLayingTurn`) / final eat (`Eat.IsFinal`) |
| phỏm trên bàn (số `meid`) / một lá gửi | `LaidMeld` / `SentCard` | | cạ (đôi, hoặc hai lá cùng chất cách 1–2) / ù khan | partial meld (`Melds.HasPartialMeld`) / `DryWin` |
| ù / ù tròn / ù đền / đền làng (một ghế trả thay cả bàn) | `Win` / `FullWin` / `CoveredWin` / `CoversTable` (`CoveringSeat`) | | móm / Nhất · Nhì · Ba · Bét / Xào Khan (chưa định nghĩa, không gửi) | `NoMeld` / `First` · `Second` · `Third` · `Last` / `ResultPlace.Undecided` |
| người thắng ván trước (bộ nhớ bàn Phỏm: đi đầu ván sau) / ghế đánh lá cuối (`855`) | `LastWinner` / `FinishingSeat` | | lá vừa bốc / nước ăn vừa rồi (chỉ trong góc nhìn của chính ghế đó) | `RoundView.Drawn` / `RoundView.LastEat` |
| chơi ngay (`307`: mức cược do số dư chọn — mức cao nhất có tiền tối thiểu để ngồi nằm trong ví) | `TableWire.QuickPlay` (`TableTileCommand.HighestCovered`) | | | |
| cần gạt can thiệp chia bài (cấp host, đọc mỗi 2 s) / người chia của bàn | `DealLevers` (`IDealLevers`) / `TableDealer` (`DealChoice`) | | game chia bài lái được / bộ chia ứng viên / sức bài / bài đích danh | `ISteerableDeal` / `Draw` / `Strength` / `NamedHands` (`Holds`) |
| bias chia bài theo nhãn / set bài một ván (mạnh nhất, yếu nhất, đích danh) | `DealLever.Bias` (`card_deal_bias`) / `SetHand` (`SetHandKind.Strongest`·`Weakest`·`Named`, `card_deal_override`) | | hạng nhãn (TEST 3 · BOT 2 · còn lại 0 — VIP là user) / ván đã bị can thiệp (nhật ký) | `Rank` (`DealLevers.RankOf`) / `DealSteered` (`card_deal_rigging`) |
| não Cao thủ (chấm từng nước ứng viên trên nhiều cách chia lá chưa thấy, đánh tiếp bằng Mốc, trả bằng quyết toán thật) / sàn đấu cùng bộ bài, ghế xoay vòng | `ExpertBrain` / `BrainArena` (`duplicate`) | | | |
| gỡ lỗ bot: vào/ra theo net ngày (vào ≤ −trần, ra ≥ ngưỡng ra) / các bot đang gỡ của một ván (lỗ sâu nhất trước) | `BotRecovery` (`IsRecovering`) / `DealRecovery` | | cần gạt gỡ lỗ (nhật ký `lever` 3) / chế độ gỡ nhẹ · mạnh / net các ván đã quyết toán từ một mốc | `DealLever.Recovery` / `RecoveryMode` (`Light` · `Strong`) / `NetsSinceAsync` |
| Poker Texas Hold'em (gid 6; họ game, một bản) / hai lá úp của một ghế | `Poker` (`Games.Poker`) / `Hole` (`SeatHole`) | | người chia (nút) / mù nhỏ / mù lớn | `Button` / `SmallBlind` / `BigBlind` (`SmallBlindSeat`, `BigBlindSeat`) |
| lá chung / vòng cược: trước flop · flop · turn · river | `Board` / `Street` (`Preflop` · `Flop` · `Turn` · `River`) | | đã hành động trong vòng (vòng đóng khi mọi ghế còn cược được đã hành động, ở mức bàn) | `SeatState.HasActed` |
| chạy bài (lật nốt lá chung khi không ai cược được) / cược trong vòng hiện tại (`cb`) | `RunOut` (`RoundPhase.RunOut`, `Round.RunOut`) / `StreetBet` | | tổng đã đặt cả ván / sang vòng (khung `753`) | `Committed` / `StreetDealt` |
| giá trị bài so được / loại bài Poker (`rh` 0–9) | `HandValue` / `HandCategory` (`HighCard` · `Pair` · `TwoPair` · `Triple` · `Straight` · `Flush` · `FullHouse` · `FourOfAKind` · `StraightFlush` · `RoyalFlush`) | | 5 lá tạo bài (`ph`) / bộ chấm bài | `BestFive` / `HandEvaluator` |
| chia nồi (hoà) / phần một người thắng được của một nồi / chip lẻ (cho người hoà đầu tiên sau nút) | split (`Pot.Shares`) / `PotShare` (`Share`, `Take`, `Rake`) / odd chip | | tiền các nồi đang hiện (đã gom) | `Settlement.PotAmounts` / `Round.Pots` |
| số ghế công khai của một ván chia Poker (nút, mù nhỏ, mù lớn, người đi đầu — không lá nào) / khung sang vòng (`753`) | `DealMarks` / `StreetFrame` | | trí nhớ bàn Poker (nút của ván trước) / đồng hồ của Poker (hoạt cảnh chia, lật lá, chạy bài) | `PokerMemory` (`PreviousButton`) / `PokerClock` (`DealAnimation`, `StreetAnimation`, `RunOutStreet`) |
| cài đặt bot game bài (một dòng mỗi game) / sức chơi của bot (mới tập · mốc · cao thủ) | `CardBotSettings` (`game.card_bot_settings`) / `Skill` (1 · 2 · 3) | | trần lỗ ngày của một bot (ngưỡng kích hoạt gỡ) / chế độ gỡ lỗ (tắt · nhẹ = bias · mạnh = set bài) / ngưỡng ra gỡ | `LossCap` / `RecoveryMode` (0 · 1 · 2) / `RecoveryExit` |
| vốn khởi đầu của một bot game bài (rải đều theo log, tròn nghìn) | `BotGrants.Spread` (`create-bots <total> <least> <most>`) | | | |
| phân tích tay bài (mọi tổ hợp đánh được + ít lượt nhất để hết bài) / trí nhớ một ghế (bài mình, lá đã lộ, số lá + bỏ lượt của đối thủ) | `HandAnalysis` (`Turns`, `TurnsAfter`) / `SeatMemory` (`Opponent`) | | não bot của một game / não Mốc (viết tay) / não Mới tập (ngẫu nhiên hợp lệ) | `ISeatBrain` / `BaselineBrain` / `NoviceBrain` |
| người điều phối bot game bài (mỗi host) / ghế của một bot (chính nó là watch của ghế) | `CardBotDirector` / `CardBotSeat` | | bot của một game / một bot ở một bàn (đọc khung, muốn gửi gì) | `ICardBotGame` / `ICardBotPlayer` (`TienLenBotPlayer`) |
| điều bot muốn gửi / nhịp nghĩ (lời ở bàn · nước đi · xếp bài) | `CardBotIntent` / `CardBotPace` (`Word` · `Move` · `Arrange`) | | kho bot (bot có phiên sống + số dư ví chính) / cái nhìn một bàn (game, mức cược, số ghế, glance — không lá nào) | `CardBotReserve` (`CardBotRow`) / `TableLook` (`TableHost.Look`) |
| số bot ngồi thật ở một bể (danh sách bàn hiện đúng số ghế đang ngồi) / đỉnh số đó lúc cao điểm (ô admin "Bot ngồi chờ") | `CardBotPresence` (`Wanted`, `AtPeak`) / `ListPeak` (`list_peak`) | | hình dạng ngày (0,28 lúc rạng sáng → 1 lúc 21–22 h) | `BotAudience.OfDay` |
| phần nồi của một tay (bài chưa thấy chia ngẫu nhiên; biết lá úp thì chỉ chia bảng) / hạng một tay trên mọi tay (Chen trước flop, tay đang có sau flop) | `PokerOdds.Share` · `ShareKnown` / `HoleStrength` (`Preflop`, `ReadBoard`, `OnBoard`) | | cách cược chung của Mốc và Cao thủ Poker / bot Poker ở một bàn (đọc 202/699/204/750/751/753/752) / bot của game Poker / ghế khác như Siêu cao thủ Poker thấy | `BettingFrame` / `PokerBotPlayer` / `PokerBotGame` / `SeenHole` |
| Rồng Hổ (gid 507; họ game, một bản) / lá Rồng / lá Hổ / một ván chia (hai lá) | `RongHo` (`Games.RongHo`) / `DragonCard` / `TigerCard` / `Coup` | | cửa Rồng / Hổ / Hòa / Rồng Đen / Hổ Đen / Rồng Đỏ / Hổ Đỏ (eid 1..7) | `Gate.Dragon` / `Tiger` / `Tie` / `DragonBlack` / `TigerBlack` / `DragonRed` / `TigerRed` |
| bên thắng (Rồng / Hổ / Hòa) / mã kết quả trên dây (`gr` 1/2/3) | `Winner` (`Winner.Dragon` / `Tiger` / `Tie`) / `ResultCode` | | hoàn vốn khi Hòa (sáu cửa không phải Hòa) / 8 bộ bài (416 lá, xáo mới mỗi ván) | `TieRefund` / `Shoe` |
| viên ngọc máy xèng Rồng Hổ (5 cuộn, mã 1..5: đen, đỏ, tím, vàng, xanh) | `RongHoSlotGems` (dây `dice.d1..d5`) | | | |
| lệnh set kết quả một ván Rồng Hổ (một lớp kết cục, hoặc hai lá đích danh) / áp lệnh lúc khoá ván | `rongho_result_override` (`RongHoResultAdmin`) / `ApplyPendingResultAsync` | | bảng ván của trang admin (chỉ đọc) | `rongho_admin_table` (`RongHoTable` ở SPA) |
| mẫu nổ hũ Rồng Hổ (cặp lá bên thắng + 5 viên cùng màu: vàng Rồng, tím Hổ, xanh Hòa) / hũ của Rồng Hổ ở host | `JackpotPattern` (`DealFor`, `GemsOf`, `ColourOf`) / `RongHoJackpot` | | lệnh nổ của worker cho Rồng Hổ / lý do huỷ khi ván đã bị đặt kết quả | `RongHoJackpotAsker` / `JackpotStore.Reasons.ForcedAtClose` |
| ai báo Sâm (như một ghế biết: không ai / mình / nhà khác) | `Declaration` (`None` / `Mine` / `Another`) | | xác suất Báo Sâm qua (chia ngẫu nhiên bài chưa thấy) / cách chia tay của người báo + tỉ lệ qua | `SamOdds` (`CanBeat`, `Best`) / `SamPlan` (`Plays`, `Odds`) |
| bot Sâm ở một bàn (đọc khung 700–703) / bot của game Sâm | `SamLocBotPlayer` / `SamLocBotGame` | | | |
| cách bot xếp 13 lá Mậu Binh (+ Mậu Binh báo) / bộ xếp của bot | `ArrangedHand` / `IArranger` (`NoviceArranger`, `BaselineArranger`, `ExpertArranger`) | | tìm Mậu Binh và cách xếp làm nó thành Mậu Binh | `NaturalSearch` |
| bot Mậu Binh ở một bàn (đọc khung 204/600/603/602) / bot của game Mậu Binh | `MauBinhBotPlayer` / `MauBinhBotGame` | | | |
| sức bài Liêng (tỉ lệ trong 22.100 tay mà tay đó thắng) / số lần một ghế đẩy mức bàn lên (tố, tất tay vượt mức) | `HandStrength` / `Opponent.Raises` | | | |
| xác suất thắng một tay Liêng (chia ngẫu nhiên bài chưa thấy cho các ghế còn trong; có trọng số = đọc bàn) | `LiengOdds.WinChance` | | bot Liêng ở một bàn (mua chip 699, đọc 700/701/709/702) / bot của game Liêng | `LiengBotPlayer` / `LiengBotGame` |
| bot Phỏm ở một bàn (đọc 850–856) / bot của game Phỏm | `PhomBotPlayer` / `PhomBotGame` | | | |
| cả bàn Phỏm như mọi ghế thấy (đánh số từ ghế mình) / một ghế trong đó / bộ đọc theo dõi cả bàn từ lúc chia (mất dấu ⇒ không có bàn) | `SeenTable` / `SeenSeat` / `PhomBotPlayer.TableSight` | | ngưỡng Cao thủ Phỏm bỏ nước của Mốc (mức cược mỗi cách chia) | `ExpertBrain.DefaultMargin` |
| bàn chỉ còn bot (theo khung 202/200 của chính ghế bot ⇒ không "sẵn sàng", không bắt đầu, ngồi chờ người) / tập bot director công bố cho các ghế | `CardBotSeat.Alone` (`Follow`) / `CardBotDirector.IsSeatedBot` | | | |
| ghế máy (ghế ngồi bằng watch của bot: bàn chỉ có máy thì không ai chờ ai, không ván nào được chia) / có người ngồi / có người sẵn sàng | `IMachineWatch` (`Seat.Machine`) / `PersonSeated` / `PersonReady` | | giữ đủ bot ngồi chờ ở mỗi bể / một bot vào một bể / lúc bot ngồi chờ nhường chỗ | `CardBotDirector.KeepThePools` / `SeatInPool` / `SitUntil` (`SitLeast`, `SitMost`) |
| bot chủ bàn đợi đủ người (bàn đủ thì ngay, còn chỗ thì 4–9 s) / bot đang chờ người (trang admin) | `CardBotOwnerPatience` / `CardBotSitting.Waiting` | | | |
| ván dàn sẵn chờ người (ván chỉ-máy director cho phép, phần E) / giấy phép dàn ván (một ván, 1 phút) / hỏi bàn ngoài đường của trang | staged round (`_staged`, `StageRoundsAsync`) / `StageRound` (`TablePolicy.StagePermit`) / `ITableStaging` | | giữ đồng hồ cho người (kéo dài, tối đa 30 phút) / bàn đang giữ / bot tự thả sau | `HoldRound` (`TablePolicy.StagedHold`) / `TableGlance.Held` / `CardBotSeat.HoldMost` |
| gần cuối ván (theo khung bot nhận) / người ngồi xuống (giấy phép mất, đồng hồ đủ thanh) | `ICardBotPlayer.NearTheEnd` / `PersonSat` | | phần lần vào bể gửi tới bàn đang giữ (30%) / ván dàn sẵn hôm nay (số ván, phế bot trả — admin chỉ đọc) | `TablePolicy.HeldJoinPercent` / `CardBotStagedDay` (`StagedDayAsync`) |
| bot nhìn bài đầy đủ (sự thật cả ván, chỉ ghế-máy, trong tiến trình — phần F, vượt rule 17 có chủ đích) / bàn đẩy sự thật / ghế-máy nhận sự thật / não nhận sự thật / sự thật như bot nhận | `ShowTruthToMachines` / `TableAudience.SeeTruth` / `IMachineWatch.SeeTruth` / `ICardBotPlayer.See` / `CardBotSight` | | não Siêu cao thủ (một loại duy nhất, mỗi game một lớp) / ý định của ván: thắng · nhả / cả bàn như não thấy, một ghế trong đó / tìm kiếm trên bài thật (Tiến Lên, Sâm) | `SuperExpertBrain` (Mậu Binh: `SuperExpertArranger`) / `RoundIntent` (`Win` · `Give`) / `TableSight`, `SeenSeat`, `SeenHand` / `SightSearch` |
| phần ván được nhả theo ngày của người / điều cần gạt nhả biết về một ván chia / ván nhả · ván bot đánh để thắng (nhật ký `lever` 4 · 5, `goal` `give` · `win`) / mức nhả, tự động, bài mạnh nhất về bot / ván đầu tiên có tay mạnh nhất không ở ghế người | `GiveShare` / `DealGive` / `DealLever.Give` · `DealLever.Win` / `give_percent`, `give_auto`, `win_deals` (V098) / `DealChoice.TopNotAmong` | | bot cuối của ván Mậu Binh (đợi người xếp xong rồi đáp lại đúng các chi đó) / hạn đợi | `MauBinhBotPlayer.LastBot` (`WaitsForPeople`) / `LastBotWaits` |
| số bot của một bể (theo thời gian và bể, có vào có ra) / tối đa ở một bể / tối đa ở một bàn / số bàn của số bot đó / bàn thừa nhường chỗ / số mức cược rẻ / bàn vừa có người (bot còn lại chơi tiếp) | `CardBotPresence.InPool` / `MostInPool` / `MostAt` / `TablesFor` / `SpareTablesGiveWay` / `CheapStakes` / `_peopled` | | quãng nghỉ giữa hai ván dàn của một bể / bàn còn giữ đồng hồ không (bot hỏi, không chờ) | `StagePauseLeast` · `StagePauseMost` / `ITableStaging.IsHeld` |
| thứ tự nhãn của bias một game (hạng 0–4 cho TEST / BOT / VIP / còn lại): TEST trước · BOT trước · tuỳ chỉnh | `CardLabelRanks` (`TestFirst` · `BotFirst`; cột `rank_*` V097) | | bot đang ngồi (một lần ngồi) / bot một game trong ngày / dải tiền của kho bot / gọi bot rời hết | `CardBotSitting` / `CardBotDay` / `CardBotBand` / `StopAllAsync` (`card.bots.stop`) |
| nhịp nghĩ của một bot (tempo riêng, nhìn bài lúc chia, thời gian theo độ khó) / độ khó của nước / hạn cuối của điều bot muốn gửi (đồng hồ ngắn hơn một lượt, hoặc chung cho cả lượt) | `CardBotThinking` (`Tempo`, `LookAtTheDeal`, `Over`) / `CardBotEffort` (`Nothing` · `Easy` · `Usual` · `Hard`) / `CardBotIntent.Latest` (`SamLocClock.LatestAnswer`, `MostOfATurn`, `ClockRenewed`) | | nước đề xuất như người (chỉ thứ người thấy, tối đa 3, tự nhiên nhất trước) / cá tính chơi của một bot theo id / bàn như người thấy ở Sâm | `HumanPlay.Propose` / `PlayStyle` (`Whim`, `LikesRuns`, `Holds`) / `OpenTable` (`Guarding`) |
| chọn nước đề xuất còn giữ được điều bot muốn của ván / nước tự nhiên đủ tốt / ván nhả mà bot về trước người / chi phí thêm tối đa của nước tự nhiên khi nhả | `SightSearch.Chosen` / `GoodEnough` / `RunsAhead` / `GiveSlack` | | bàn còn giấy phép dàn ván không (bot hỏi, không chờ) | `TableGlance.StagePermit` / `ITableStaging.IsPermitted` |
| vai trò NOLOGIN chủ các hàm đọc của trang admin (bảng game, cổng set-result) / chủ các hàm hỏi nổ hũ | `admin_board_reader` / `jackpot_asker` (V140) | | | |
| lời mời sẵn sàng chờ chip của ghế (trang đang tự mua, mời sớm thì nó mua lần nữa) | `InviteOwed` / `InviteOnceBought` | | | |
| Lô Đề (họ game) / Lô Đề thường (gid 302, xổ số thật) / Lô Đề Nhanh – Siêu Tốc (gid 303, server tự quay) | `LoDe` (`Games.LoDe`) / `Classic` / `SieuToc` | | miền (BAC 1, TRUNG 2, NAM 3) / khuôn bảng giải (Bắc 27 số; Trung–Nam 18 số) | `Region` (`North`, `Central`, `South`) / `SheetLayout` (`North`, `CentralAndSouth`, `PrizeTier`) |
| bảng giải của một kỳ / giải (ĐB, G1…G8) / một số trên bảng giải | `PrizeSheet` / `Prize` (`Special`, `First`…`Eighth`) / `SheetPosition` | | giải đầu ("đề đầu": G1 ở Bắc, G8 ở Trung–Nam) | `SheetLayout.HeadPrize` |
| vé / loại cược (nghĩa của sub mode client) / cách thắng (từng nháy, đủ cả, không con nào) | `Ticket` / `BetKind` (`BetKinds`) / `TicketMatch` (`PerMatch`, `AllAppear`, `NoneAppear`) | | lô 2 số · lô 3 số · xiên/đá · trượt · đầu · đuôi · đề ĐB · đề đầu · đầu-đuôi · 3 càng/xỉu chủ (đuôi · đầu · đầu-đuôi) | `AnyPrize2` · `AnyPrize3` · `AllOfN` · `NoneOfN` · `SpecialTens` · `SpecialUnits` · `Special2` · `Head2` · `HeadAndSpecial2` · `Special3` · `Head3` · `HeadAndSpecial3` |
| giá vé (số lô thanh toán `pay_number` + tỷ lệ "1 ăn N" theo phần vạn) / bảng giá chủ dự án duyệt | `Price` (`PayCount`, `RateBp`, `RateScale`) / `Paytable.Approved` | | nháy (số lần khớp) / số về của vé / số con bảng giải một loại nhìn tới | `Hits` / `NumbersOut` / `BetKinds.Coverage` |
| xét nhận vé / lý do từ chối vé | `TicketAdmission` (`TicketVerdict`) / `TicketRefusal` | | quyết toán một kỳ / kết quả một vé, một người, cả kỳ | `Settlement` / `TicketResult`, `PlayerOutcome`, `DrawOutcome` |
| dòng kỳ Lô Đề Nhanh (id = số giây: 60/180/300) / một kỳ của dòng / mã kỳ ("yyyyMMdd-NNNN") | `DrawStreamSchedule` / `StreamDraw` / `StreamDraw.Key` | | | |
| kho kỳ Lô Đề (bán vé, đóng + rút, ghi bảng giải, quyết toán, huỷ-hoàn) / kế hoạch mở một kỳ / quyền lái một game Lô Đề / trạng thái kỳ | `LoDeDrawStore` / `LoDeDrawPlan` / `LoDeLease` / `LoDeDrawStatus` | | lệnh mua một vé (một POST, mã yêu cầu do server sinh) / kết quả bán / lý do từ chối bán | `LoDeTicketOrder` (`RequestId`) / `LoDeSale` / `LoDeSaleRefusal` |
| người chọn bảng giải lúc đóng kỳ / bảng giải rút mật mã / bảng giải từ đâu (rút · admin đặt · auto thua · nguồn · xác nhận tay) | `ILoDeSheetChooser` / `DrawnSheets` / `LoDeSheetSource` (`Drawn` · `Set` · `AutoLose` · `Sources` · `Confirmed`) | | ký quỹ của một kỳ / phanh ký quỹ (không khớp thì không trả) | `AccountKind.LoDeDrawEscrow` (26), `LedgerReferenceKind.LoDeDraw` (13) / `LoDeEscrowMismatchException` |
| người lái Lô Đề Nhanh (ba dòng kỳ, một lease) / một dòng kỳ như client gọi (id = số giây, tên) / các kỳ còn sống + đồng hồ DB | `LoDeSieuTocDriver` / `LoDeSieuTocStream` (`LoDeSieuTocOptions`) / `LoDeLiveDraws` (`ReadLiveDrawsAsync`) | | kỳ đã rút (đóng hoặc quyết toán) / kỳ đã hiện (qua cửa sổ quay) | drawn (`status IN (2, 3)`) / revealed (`settles_at <= clock`) |
| REST Lô Đề Nhanh / kỳ đang diễn ra (khung `/time-left`) / quy ước trả lời REST của họ Lô Đề (thân `{msg}`) | `LoDeSieuTocRest` / `TimeLeftOf` (`TimeLeft`) / `LoDeAnswers` (`LoDeAnswer`, `LoDeMessage`) | | bán lại cùng đơn, cùng mã khi kết quả không rõ / tỷ lệ phần vạn ghi thành số thập phân | `LoDeSieuTocRest.SellAsync` / `LoDeRateConverter` |
| kho đọc REST Lô Đề (dòng kỳ, kết quả, vé của một người, top ngày) / một vé trong lịch sử | `LoDeHistoryStore` (`LoDeStreamView`, `LoDeDrawPage`, `LoDeTicketPage`, `LoDeWinner`) / `LoDeTicketLine` (`HistoryRowOf`) | | thống kê số (Chưa Về · Xuất hiện nhiều · Xuất hiện ít) / số kỳ từ lần về gần nhất / số lần về + chênh | `LoDeSieuTocAnalytics` (`LongestOut`, `Most`, `Least`) / `NumberGap` / `NumberCount` |
| phòng chat Lô Đề (trong bộ nhớ host) / socket chat / một dòng chat như client đọc | `LoDeChatRoom` / `LoDeChatSocket` / `LoDeChatLine` | | | |
| Baccarat (họ game) / Baccarat Kim Tài (gid 420, cc30 dịch vụ `"3971"`) | `Baccarat` (`Games.Baccarat`) / `KimTai` | | cửa Con / Cái / Hoà / Con đôi / Cái đôi (Baccarat, `type` 1..5) | `Gate.Player` / `Banker` / `Tie` / `PlayerPair` / `BankerPair` |
| bên thắng một ván Baccarat / bộ lá một ván (bài Con + bài Cái, thứ tự chia) | `Winner` / `Coup` | | luật rút lá thứ 3 / thắng tự nhiên (8–9 trên hai lá) | `ThirdCardRule` / `Natural` (`IsNatural`) |
| điểm (Baccarat: tổng bỏ hàng chục) / điểm hai lá đầu | `Points` / `TwoCardPoints` | | shoe (8 bộ bài, xáo mới mỗi ván) | `Shoe` |
| ván bị lái (lúc khoá cần gạt admin đặt bộ lá khác, MD5 không còn khớp) / cần gạt đã chạy ở một lần khoá | `steered` (`BaccaratRoundRecord.Steered`) / `BaccaratSteer` (`BaccaratLever.SetResult` · `AutoLose`) | | điều pha 3 lộ ra (hai tay bài, cửa thắng, khoá) / một ván như cầu vẽ (`rh2`, thống kê) | `BaccaratReveal` / `BaccaratRoadResult` |
| lớp kết quả (bên thắng × có đôi Con × có đôi Cái — 12 lớp) / tìm ván theo lớp (cho can thiệp) | `OutcomeClass` / `CoupSearch` | | chỗ chèn kết quả vào khoá MD5 (`keyI`) / đơn vị cược nhỏ nhất (phỉnh 1.000) | `KeyIndex` / `StakeUnit` |
| bàn ảo Baccarat (khách ngồi ghế + đám đông "a", chỉ hiển thị — khuôn Sicbo) / hình dạng cược đề xuất (chưa đo live) / họ cửa (Con-Cái · Hoà-Đôi) | `BaccaratVirtualTable` (`BaccaratVirtualPlan`) / `BaccaratVirtualShape` / `BaccaratGateFamily` (`Side` · `LongShot`) | | tên đám đông + khán giả của bàn Baccarat / người cược "đám đông" khi tính thắng ảo cho `pfe` (id 0) / phỉnh Kim Tài (tối đa 5 một lượt) | `BaccaratCrowd` / `BaccaratNarration.CrowdBettor` / `BaccaratChips` |
| bot chat Baccarat (khách nói ở bàn của host mình) / lời của khách / Vinh danh ảo Baccarat | `BaccaratBotChatter` / `BaccaratChatComposer` / `BaccaratVirtualTop` (`BaccaratRacer`) | | | |
| cần gạt của phiên đang chạy (Rồng Hổ: chỉnh cầu gắn phiên, lệnh nổ của phiên) / vai trò NOLOGIN chủ hàm đặt cầu | `lever` (bảng admin: `lever.result`, `lever.pop`) / `result_setter` (`game.admin_set_rongho_result`, V104) | | điều hũ thấy lúc khoá ván (tiền ví, các cửa ví cược, lệnh có nổ không) / ví cược đúng cửa nổ | `JackpotSight` (`SeeJackpotAsync`, `WillPop`) / wallet on the gate (`Reasons.WalletOnGateAtAsk` · `WalletOnGateAtClose`) |
| trần chat của bàn ảo theo phút (Rồng Hổ, như Sicbo) | `ChatPerMinute` (`RongHo:Bots:ChatPerMinute`) | | | |
| game trên cổng cc30 / phần của game đó trên một socket (tạo ở lệnh đầu tiên của game) | `ICc30Game` / `ICc30Seat` | | phần chung của một socket cc30 (token, ví, định tuyến `serviceId`) / sổ socket cc30 + xả / bus của cổng cc30 | `Cc30Session` / `Cc30Sockets` / `Cc30Bus` |
| Xì Tố (gid 7; bộ 32 lá 7…A, 5 lá/người) / vòng cược (một trong bốn, lá thứ 2…5) | `XiTo` (`Games.XiTo`) / `Street` (`StreetDealt`, `StreetBet` = `cb`) | | lá tẩy (lá úp tới so bài) / lá ngửa / bài ngửa (chọn người tố trước) | `Hole` (`SeatState.Hole`) / `UpCards` / `Showing` |
| lật bài tẩy: chọn lá lật (`805`) / lật đồng loạt (`802`) / hết giờ chọn (máy lật lá thấp) | `Reveal` (`RevealChosen`) / `CardsRevealed` / `RevealTimeout` (`MachineReveal`) | | người tố trước của vòng / trần tố thêm 20 × mức cược / tố tất (đúng bằng trần trả lời được) | `Opener` (`FirstSeat`) / `MostRaiseStakes` / `RaiseRange.AllIn` |
| nồi tích luỹ giữa ván (`803.pots`, đánh số như lúc quyết toán) / lá bài của 5 lá theo thứ tự so bài (tẩy trước) | `PotSoFar` (`Pots.SoFar`) / `ShowdownCards` (`ShownHand`) | | "TPS Thượng" (Sảnh Rồng 10-J-Q-K-A đồng chất, `rh 9`) | `Hand.RoyalLabel` |
| bot Xì Tố ở một bàn (mua chip 699, chọn lá 805, đọc 801–804) / bot của game Xì Tố | `XiToBotPlayer` / `XiToBotGame` | | khả năng thắng từng ghế (chia thử lá chưa thấy) / bảng khoá 201.376 tay / hạn chọn lá của bot | `XiToOdds.Chances` / `HandKeys` / `XiToClock.LatestReveal` |
| Vinh danh ảo Lô Đề (tầng họ, gid là tham số) / một người đua / một tên đám đông Lô Đề đọc từ DB | `LoDeVirtualTop` / `LoDeRacer` / `LoDeCrowdName` | | lời gọi số của một tên đám đông (loại cược + số) / nó ra sao trên bảng giải (luật của chính game) | `LoDeCall` / `LoDeCallOutcome` (`LoDeChatComposer.OutcomeOf`) |
| bot chat Lô Đề Nhanh (mọi host, cả khi phòng chưa ai) / vòng lặp đưa tên + bảng giải vào nó / tuỳ chọn (chat, nhịp, top ảo) | `LoDeSieuTocBotChatter` / `LoDeSieuTocBotChatterLoop` / `LoDeSieuTocBotOptions` | | lời của tên đám đông Lô Đề (gọi số, phản ứng, đọc bảng giải, câu vu vơ) | `LoDeChatComposer` (`Call`, `Reaction`, `Result`, `Idle`) |
| Vinh danh ảo Lô Đề 302 (mỗi người đua thắng trên một đài của ngày, hiện khi bảng đài đó đã giữ) / tuỳ chọn bot 302 (chat, nhịp, top ảo) | `LoDeClassicVirtualTop` / `LoDeClassicBotOptions` | | bot chat Lô Đề 302 (gọi số đài đang bán, phản ứng khi bảng đài được giữ) / vòng lặp của nó / một đài đang bán (kỳ, giờ chốt) | `LoDeClassicBotChatter` / `LoDeClassicBotChatterLoop` / `SaleStation` |
| lịch đài Lô Đề (các thứ xổ, tên theo từng nguồn) / bảng giải đã giữ của một đài-ngày (giữ mãi, chỉ chèn) / xác nhận tay | `LoDeStation` (`game.lode_station`, `DrawsOn`) / `LoDeKeptSheet` (`game.lode_sheet`, `KeepSheetAsync`) / `LoDeSheetSource.Confirmed` | | hai nguồn kết quả / bộ đọc / một lần đọc trang miền (nhật ký) / tên đài theo nguồn | `LoDeResultSource` (`Xskt`, `MinhNgoc`) / `XsktSheetReader` · `MinhNgocSheetReader` (`SourceReading`, `PublishedSheet`) / `LoDeSheetFetch` (`game.lode_sheet_fetch`) / `SheetAgreement.NameOf` |
| hai nguồn nói gì về một đài-ngày: chờ / khớp / lệch | `SheetAgreement` (`AgreementKind`: `Waiting` · `Agreed` · `Differ`) | | người lái / REST / bảng live / nguồn qua HTTP của Lô Đề (302) | `LoDeClassicDriver` / `LoDeClassicRest` / `LoDeClassicLiveSocket` / `LoDeSheetSources` (`ILoDeSheetSources`) |
| trang admin Lô Đề (thống kê 302 + 303, set kết quả 303) / lệnh set kết quả một kỳ 303 (ĐB hoặc cả bảng; chờ · đã áp · đã huỷ) / hàm ghi lệnh (`result_setter`) / hàm đọc thống kê (`admin_board_reader`) | `LoDeResultAdmin` (`LoDeResultSetResult`, `LoDeResultSetOutcome`) / `game.lode_result_override` / `game.admin_set_lode_result` / `game.lode_admin_board` (V133) | | cần gạt của một kỳ lúc đóng (lệnh set + % auto thua) / người chọn bảng giải có cần gạt / bảng giải theo cần gạt (set > auto thua > RNG) / lệnh set đọc lúc đóng | `LoDeLevers` / `ILoDeLeveredChooser` (`LeversOn`) / `LeveredSheets` (`Candidates`) / `LoDeSetResult` |
| auto thua Lô Đề: trúng theo % / bảng nhà cái giữ nhiều nhất trong các ứng viên / bảng có ĐB đặt sẵn, số khác rút | `AutoLose.Strikes` / `AutoLose.Worst` / `AutoLose.WithSpecial` | | | |
| tiền cược theo số của kỳ đang bán (lưới 00–99) / một số 2 chữ số (đề cược, trả nếu ĐB về, lô cược, lô mỗi nháy) / một số 3 càng / một loại cược của kỳ | `Exposure.Of` (`DrawExposure`) / `NumberExposure` (`Staked`, `PaysIfSpecial`, `LoStaked`, `LoPaysPerMatch`) / `TripleExposure` / `KindExposure` | | loại cược chỉ ĐB quyết (đầu, đuôi, đề đặc biệt, 3 càng) / hàm đọc vé các kỳ 303 đang bán (`admin_board_reader`) / hai trang admin Lô Đề (302 · 303) | `Exposure.OnlyTheSpecial` / `game.lode_admin_exposure` (V134, `LoDeResultAdmin.ExposureAsync`) / `LoDeClassic.tsx` · `LoDeSieuToc.tsx` (họ: `LoDeParts.tsx`, `lode.css`) |
| hiện dần số của đài đang quay (hộp live 302, chỉ để xem) / một người xem | `LoDeLiveDrawing` / `Watch` | | một nguồn thấy gì của đài đang quay / điều cả hai nguồn cùng thấy (liền từ trái) / mã đài của hai đường trực tiếp | `LiveSheet` / `LiveBoard` / `LiveStations` |
| hai đường trực tiếp của nguồn kết quả / bộ đọc từng đường | `ILoDeLiveFeeds` (`LoDeLiveFeeds`) / `XsktLiveReader` · `MinhNgocLiveReader` | | | |
| Mini Slot (họ game) / Mini Poker (gid 199) / Kim Cương (gid 202, `TRUNGPS`) / Dragon Ball (gid 219) | `Slots` (`Games.Slots`) / `MiniPoker` / `KimCuong` / `DragonBall` | | một bản trong họ / một lượt quay / bảng trọng số một cuộn | `ISlotMachine` / spin (`SpinOutcome`, `LineWin`) / `WeightedSymbols` (`Reel`) |
| lưới cuộn–hàng và dòng của bản có lưới / tiền của một hệ số phần vạn | `LineGrid` / `PayRates.Pay` | | loại tay Mini Poker (thùng phá sảnh chứa J = nổ hũ) / đôi J trở lên / đôi dưới J | `HandRank` (`JackStraightFlush`) / `JacksOrBetter` / `LowPair` |
| cuộn trả / cuộn hệ số nhân, Frieza (Dragon Ball) / hệ số của hàng giữa | `PayReel` / `MultiplierReel`, `Frieza` / `DragonBallMachine.Factor` | | nguồn kết quả một lượt: rút · ép · auto-thua / lệnh ép một lượt / cần gạt lượt quay | `OutcomeSource` (`Drawn` · `Forced` · `AutoLose`) / `SpinForce` / `SpinLevers` (`SpinChooser`) |
| hũ của một game và mức cược (tiền thật trong sổ) / dòng cấu hình hũ / giao dịch một lượt / tham chiếu của lượt | `AccountKind.SlotJackpot` (28) / `game.slot_pool` (`SlotPool`, `SlotPoolReader`) / `SlotSpinStore` (`SlotSpinOrder`, `SlotSpinTaken`) / `LedgerReferenceKind.SlotSpin` (15) | | mầm hũ · phần trích · nhà bù hũ / lượt nổ hũ / lệnh ép một lượt (bảng) / auto-thua của game | `seed` · `contribution` · `top_up` / pop (`jackpot_won`) / `game.slot_force` / `game.slot_lever` |
| hũ như host đọc gần nhất / zone đang theo hũ / bộ đọc hũ định kỳ / khung dây một bản | `SlotBoard` (`SlotBoardState`) / `SlotJackpotWatch` / `SlotJackpotPump` / `ISlotWire` (`MiniPokerWire`, `KimCuongWire`, `DragonBallWire`) | | lệnh socket họ slot / lịch sử và xếp hạng REST / trang admin | `SlotCommands` (`SlotSpinCommand`, `SlotSubscribeCommand`, `SlotLobbySubscribeCommand`) / `SlotHistoryStore` / `SlotAdmin` (`MiniSlot.tsx`) |
| bot quay hũ mini slot (một host giữ khoá lái) / kế hoạch bot của một hũ (nhịp giờ đông, phần góp, khả năng nổ) / tăng hũ mỗi ngày (phần vạn của mầm) | `SlotBotDriver` / `SlotBotPlan` (`SlotBotPool`) / `SlotBotPlan.GrowthBpPerDay` | | điều khoản của lượt bot (phần góp hũ, có nổ) / công tắc bot của một game / lượt mang điều khoản bot mà không được nhận / thứ tự ký hiệu của chi tiết lịch sử | `SlotBotTerms` (`Contribution`; bot không bao giờ nổ: `SpinLevers.NeverPops`) / `game.slot_bots` (`SlotAdmin.SetBotsAsync`) / `SlotSpinRefusal.NotAllowed` / `ISlotMachine.HistorySymbols` |
| trang Mini Slot: theo dõi · chỉnh cầu / thẻ người đang chơi / bảng người chơi trong kỳ / người đang chơi (quay trong 5 phút qua) / lãi lỗ của nhà cái theo kỳ (theo ngày, theo game, từng người) | `WatchView` · `ControlView` (`MiniSlot.tsx`) / `LivePlayers` / `PeriodPlayers` / `game.admin_slot_live` (`SlotAdmin.PlayingWithin`) / `game.admin_slot_period` (`players`; `SlotAdmin.WatchAsync`, `GET /api/admin/slots/watch`) | | ô game của trang (mở, bot, auto thua, các hũ) / bot đang quay theo game | `game.admin_slot_games` / `botsByGame` |
| Trên Dưới / Cao Thấp (gid 206; họ game, một bản) / một phiên (cược → lật nhiều lá → dừng hoặc thua) | `TrenDuoi` (`Games.TrenDuoi`) / `Session` (`SessionRules`, `SessionState`) | | Trên / Dưới (`udr` 1 / −1) / kết quả một lần đoán: đúng · hoà · thua | `Direction.Up` / `Down` / `GuessResult` (`Won` · `Tied` · `Lost`) |
| tiền đang giữ (`crd`) / hệ số một lần đoán (phần vạn) / số hạng thắng theo một hướng | `Credit` / `Paytable.Factor` / `WinningValues` | | cộng dồn lá A (3 lá ⇒ hũ) / trần tiền (`ng`) / hướng máy đoán khi hết giờ (rút cùng lá kế, lưu sẵn) | `Aces` (`AcesForJackpot`) / `AtCeiling` / `AutoDirection` |
| ký quỹ của một phiên Trên Dưới (luôn bằng `crd`) / tham chiếu của phiên / hũ theo mức cược | `AccountKind.TrenDuoiSessionEscrow` (29) / `LedgerReferenceKind.TrenDuoiSession` (16) / `JackpotReal` chủ `206000000000 + stake` (`TrenDuoiPool`, `game.trenduoi_jackpot`) | | socket đang giữ phiên (chỉ nó được lật) / quãng im (khung lặp) | `watch_token` (`TrenDuoiWatch.Token`, `ClaimAsync`) / `TrenDuoiOptions.Quiet` |
| kho phiên / lần đoán, dừng, máy đoán lúc hết giờ / lý do không phục vụ (lỗi thời · lặp · không cho phép · trần) | `TrenDuoiSessionStore` / `GuessAsync`, `StopAsync`, `TimeOutAsync` / `TrenDuoiUnserved` (`Stale` · `Repeated` · `NotAllowed` · `AtCeiling`) | | người kể và vòng quét của Trên Dưới (mọi host, đọc DB mỗi giây) / nhịp của chúng | `TrenDuoiNarrator` / `TrenDuoiSweeper` / `TrenDuoiTimings` |
| lá hiện ở một bước so với lá đã lưu / cần gạt lá / lệnh đặt lá một lần / lệnh đặt tiền hũ (đi qua sổ cái) | `ShownCard` (`steered`, `drawn_card`) / `ITrenDuoiCardLever` (`TrenDuoiCardLever`) / `game.trenduoi_result_override` / `game.trenduoi_jackpot_order` (`ApplyJackpotOrdersAsync`) | | game phục vụ bằng phiên của từng người (không người lái, không ván) | `game.session_game` |
| bot giữ hũ Trên Dưới (người lái, kế hoạch nhịp, mục tiêu một phiên) / công tắc bot | `TrenDuoiBotDriver` / `TrenDuoiBotPlan` (`TrenDuoiBotPool`, `TrenDuoiBotGoal`) / `game.trenduoi_bots` | | lệnh bot nổ hũ (admin ra, một phiên bot nhận) / lần đoán gom được lá A | `game.trenduoi_pop_order` (`trenduoi_session.pop_order`, `PopOrderGone`) / `BotPop` (`Collecting`, `Collects`) |
| Roulette (gid 427, bản đầu "3D", dịch vụ cc30 `"3959"`) / bánh xe · số ô bi về (0..36) · màu ô | `Roulette` (`Games.Roulette`) / `Wheel` (`Spin`) · `Number` (`RouletteRoundRecord.Result`) · `PocketColor` | | nhóm cửa (10 nhóm của `gg`): đơn · đôi · hàng · góc · 2 hàng · cột · tá · đỏ đen · chẵn lẻ · nửa bàn | `GateGroup`: `Straight` · `Split` · `Street` · `Corner` · `Line` · `Column` · `Dozen` · `RedBlack` · `OddEven` · `LowHigh` |
| huỷ cược (toàn bộ cược sống của một người trong ván) / lời từ chối / phần đã huỷ của một vị thế | `CancelBetsAsync` (`RouletteCancelRequest`, `game.roulette_cancel`, `bet.cancelled_by`) / `RouletteCancelRefusal` / `cancelled` | | thống kê số (một khối 50/100/150 ván) / số nóng · số lạnh | `RoundStatistics` (`StatisticsBlock`) / `Hot` · `Cold` |
| huỷ khi không còn gì để huỷ (trả `0039`, client xoá lệnh chờ, không toast) | `RouletteWire.NothingToCancel` | | câu trả lời huỷ (cbs / `0049` / không rõ) | `RouletteCancelPlacement` (`Answer`, `MayBeDone`) |
| họ cửa Roulette của bàn ảo: cửa chẵn · cột, tá · số đơn · cửa trong | `RouletteGateFamily` (`EvenMoney` · `TwoToOne` · `Straight` · `Inside`) | | Thần Tài (vàng rải trên số, `nw`; trang trí hoặc khi hũ nổ) / số có vàng của ván | `WealthGod` / `LuckyNumbers` (`lucky_numbers`) |
| một ô cầu Roulette (số, khung hũ, có nổ) | `RouletteRoadRow` / `RouletteRoadCell` | | phần hũ ở pha 4 / người hỏi nổ / một lần nổ trong lịch sử hũ | `RouletteJackpotShown` / `RouletteJackpotAsker` / `RouletteJackpotPop` |
| Aviator / Sun Phụng (gid 506; zone `XGame`) / ô cược (`eid` 1, 2) / lệnh cược | `Aviator` (`Games.Aviator`) / panel (`eid`) / `AviatorBet` | | chốt lời / tự chốt / hệ số tự chốt (phần trăm nguyên) | `CashOut` / `AutoCashOut` / `auto_rate` |
| hệ số (phần trăm nguyên: 1,05 = 105) / đường cong hệ số / điểm nổ / mốc nổ theo đồng hồ DB | `Rate` / `RateCurve` (`AtMs`, `MsOf`) / `CrashPoint` (`crash_rate`) / `crash_at` | | kịch bản sự kiện bay (chỉ từ hạt giống, không biết điểm nổ) / lông vũ (5 là nổ hũ) / làn bay | `FlightScript` (`script_seed`) / feather / `cL` · `aL` |
| bàn ảo Aviator (không ghế, tiền ảo, chỉ hiển thị) / lệnh ảo của khách (kế hoạch thuần theo số ván) / tên ở bàn | `AviatorVirtualTable` / `AviatorVirtualBet` (`AviatorVirtualPlan`) / `AviatorCrowd` | | mục tiêu rút của khách (độc lập điểm nổ) / quãng trễ kể khách rút / khách quen (công dụng `Seats` khi không có ghế) | `TargetRate` / `TellGrace` / regulars |
| chat của khách Aviator / lời của khách / Vinh danh ảo Aviator | `AviatorBotChatter` / `AviatorChatComposer` / `AviatorVirtualTop` (`AviatorRacer`) | | điều bảng ảo vừa làm (dòng đổi, lệnh đặt, khách rút) | `AviatorGuestNews` | |
| lệnh can thiệp điểm nổ (đặt trước khi bay · đổi giữa chuyến · auto thua) / luật của cần gạt | `game.aviator_crash_order` / `CrashLevers` (`CanMoveTo`, `LeastLeadMs`, `AutoLose`, `Strikes`) | | điều người lái rút cho một lần cất cánh / trang admin của cần gạt / hàm ghi lệnh · hàm đọc bảng | `AviatorFlightDraw` / `AviatorCrashAdmin` / `game.admin_set_aviator_crash` · `game.aviator_admin_table` (V202) |
| trạng thái ván Blackjack / một việc ván kể cho bàn (dòng `blackjack_event`) | `BlackjackRoundStatus` (`Betting` · `Dealing` · `Checking` · `Playing` · `DealerTurn` · `Settled` · `Voiding` · `Voided`) / `BlackjackTold` (`BlackjackNarration.FramesOf`) | | phòng Blackjack luôn chạy ván kể cả không người (cho `game-probe`) | `BlackjackRoundStore.AlwaysPlaying` |
| quãng im lặng sau `202` của một lần vào bàn Blackjack / điều cho người vừa vào cược ngay (Q10), gửi sau quãng đó | `BlackjackWatcher.SnapshotQuiet` / `BlackjackNarration.BettingAfter` | | Gấp đôi nói rõ tay nào (số tay đọc một lần trước mọi lần gửi) | `DoubleDownAsync` / `ReadTurnHandAsync` |
| Blackjack (gid 13; họ game, một bản) / nhà cái Xì Dách (hai lá đầu) | `Blackjack` (`Games.Blackjack`) / `DealerHasBlackjack` (`Hand.IsBlackjack`) | | rút / ngưng / gấp đôi / tách / bảo hiểm / chịu thua / lấy tiền hoà | `MoveKind` (`Hit` · `Stand` · `DoubleDown` · `Split` · `Insurance` · `Surrender` · `EvenMoney`) |
| pha kiểm tra (bảo hiểm, chịu thua, 7 s) / lượt nhà cái / một tay đã chơi / lượt đang ở đâu | `RoundPhase.Checking` / `RoundPhase.DealerTurn` / `PlayedHand` / `TurnAt` | | cược đôi (vào hai lá đầu của một ghế) / ghế rời ván sớm, tiền đã xong | `PairBet` (`PairResult`, `Hand.IsPair`) / `SeatExit` (`Surrendered` · `EvenMoney`) |
| phần cược còn mở (đúng số dư ký quỹ ván) / tiền vào ký quỹ · rời ký quỹ · về ví của một nước | `OpenStake` / `MoveResult` (`Charged` · `Released` · `Paid`) | | giới hạn một bàn (tiền ngồi, cược tối đa) | `TableLimits` (`MinimumMoney`, `MaximumBet`) |
| mục admin "Game bài" (chỉ đọc, V210) / một game nhìn nhanh (bây giờ + từ 00:00) | `CardTablesAdmin` / `CardGameGlance` | | một bàn đang mở / ván đang chơi của nó / một ghế đang ngồi | `CardOpenTable` / `CardLiveRound` / `CardTableSeat` |
| lịch sử ván (admin) / một ván trong danh sách / một ván đầy đủ / bộ lọc | `CardRoundsAdmin` / `CardRoundLine` (`CardRoundSeatLine`) / `CardRoundDetail` / `CardRoundQuery` | | phát lại một ván từ bản chép (admin) / một bước / cách xếp Mậu Binh / ngoại lệ bài úp của admin | `CardReplays` (`CardReplay`, `Replayed`) / `ReplayStep` / `ReplayLayout` / `BackofficeReplayTests.File` |
| thống kê game bài (admin) / một game một ngày / một game một mức cược / một ngày nghiệp vụ và mốc của nó | `CardStatsAdmin` / `CardDayStat` / `CardStakeStat` / `CardStatsDay` | | người chơi game bài (admin) / một người một game / bộ chọn khoảng ngày | `CardPlayerStat` / `CardPlayerGame` / `CardRangePicker` |
| ván ghi bản chép tới lúc này (admin xem trực tiếp) / câu hỏi bàn + câu trả lời / bộ ghi ở host / kho của nó | `IRecordedRound` (`RecordSoFar`) / `ReadRecord` (`TableLiveRecord`) / `TableLiveWriter` / `CardTableLiveStore` (`card_table_watch`, `card_table_live`) | | lệnh huỷ ván của admin (worker thực hiện) / thao tác admin trên bàn bài / vai trò chủ các hàm thao tác | `CardVoidOrderService` (`card_void_order`) / `CardTableActionsAdmin` / `card_table_actor` |
| trang vận hành game bài (admin) / ván cần xem / ví bàn đang giữ chip | `CardOperationsAdmin` (`CardOperations`) / `CardStuckRound` / `CardStackLine` | | lượt đối soát được lưu (một tuần) / kho ghi của nó | `ReconcileRunLine` (`report.reconcile_run`) / `ReconcileRunStore` |
| suất hũ của người thật (tiền vào ví — Mô hình A bản 2) / cược ví của một người ở cửa nổ (đưa vào phần chia) | `JackpotShare.Wallet` (`game.jackpot_share.wallet`) / `JackpotStake.Wallet` | | trả phần hũ của người thật (một giao dịch sổ cái mỗi lần nổ, trước quyết toán ván) / tham chiếu sổ cái của lần nổ | `JackpotStore.PayWalletSharesAsync` (khoá `jackpot:pop:<id>`) / `LedgerReferenceKind.JackpotPop` (24) |
| số hũ như game đã kể (sảnh: ván nổ còn bay hiện số nó đã nổ) / game quyết nổ trước khi kết quả lộ (sảnh không liệt kê lịch sử) | `AviatorHistoryStore.ReadShownPoolAsync` / `PublicJackpots.PoppedBeforeTheResult` (`HistoryGames`) | | ngày nghiệp vụ của trang admin Aviator (tổng, từng người, đường cộng dồn) / một ván mở từ lịch sử | `game.aviator_admin_day` (`AviatorDay`) / `game.aviator_admin_round` (`AviatorRoundDetail`) |
| hũ Aviator ở host (bật/tắt, số hũ, suất của ván nổ, lịch sử) / lệnh nổ của worker cho Aviator / cửa duy nhất của Aviator (mọi cược của phiên) | `AviatorJackpot` / `AviatorJackpotAsker` / `AviatorRoundStore.JackpotGate` (0) | | ván nổ hũ Aviator (ghi lúc cất cánh) / lệnh thắng ở điểm nổ nhờ hũ | `aviator_round.jackpot` (`AviatorRoundRecord.Jackpot`) / `aviator_bet.jackpot` (`SettledBet.Jackpot`) |
| bầu trời ván nổ (5 lông trong 7 khoảnh khắc đầu) / lúc lông thứ 5 tới / sàn điểm nổ của ván nổ (lông thứ 5 + 3 s) | `FlightScript.Of(seed, jackpot)` (`JackpotFeathers`, `JackpotMoments`) / `FifthFeatherMs` / `JackpotFlight` (`CrashFloor`, `LeadMs`) | | nghỉ thêm sau ván nổ (`tfjp`) / dấu hũ trong dải hệ số (+100,00) | `RoundSchedule.JackpotRest` (`AviatorPace.JackpotRestMilliseconds`) / `AviatorHistoryStore.JackpotMark` |
| khung số hũ (`207`) / khung nổ hũ (`908`: suất + số dư của mình) / một lần nổ trong lịch sử hũ (`1963`) | `AviatorFrames.JackpotMeter` / `AviatorFrames.JackpotPopped` (`AviatorJackpotWin`, `AviatorOwnGold`) / `AviatorJackpotPopShown` (`AviatorJackpotPopLine`) | | đối soát: ván nổ đúng là ván của lần nổ, không lệnh thua / mọi người thật cược ván nổ có đúng một suất | `AviatorPopRoundIsItsPopAndLosesNoBet` / `AviatorPopSharedEveryWallet` |
| Sun Rồng (gid 501, bánh xe Long Nguyên; họ game, một bản) / bánh xe 38 ô / một ô (0..37, `resultIndex` của client) | `SunRong` (`Games.SunRong`) / `Wheel` (`Segments`, `GemAt`, `SegmentsOf`) / segment | | màu ngọc (cửa: Vàng, Hồng, Đỏ, Tím, Lam, Lục, Trắng; mã 1..7) | `Gem` (`Yellow`, `Pink`, `Red`, `Purple`, `Blue`, `Green`, `White`) |
| kiểu dừng của bánh xe (dây `anim`, chỉ là hình) / thời gian quay của client theo kiểu dừng | `StopStyle` (`StopStyles`) / `StopStyles.SpinOf` (`StraightSpin`, `SettledSpin`) | | một lần quay (ô, kiểu dừng, 3 viên) / quay ép vào một màu / quay của ván nổ hũ | `Spin` (`Draw`, `At`) / `Spin.Forced` / `Spin.Jackpot` |
| 3 viên slot hũ / số bộ 3 viên không giống nhau (7³ − 7) | `JackpotGems` / `JackpotGems.Unalike` (`UnalikeAt`) | | trả trên cả bánh xe (mỗi màu 36 xu / 38) / chờ trước khi client quay / phần dư trước kết quả | `Paytable.ReturnOverTheWheel` / `RoundSchedule.SpinDelay` / `RoundSchedule.SettleMargin` |
| kết quả đã ghi của ván Sun Rồng (lượt quay + nguồn: bánh xe · set kết quả · auto thua · nổ hũ) / một lệnh cược (chip `1952` hoặc đặt lại `1953`: một giao dịch, nhận trọn hoặc từ chối trọn) | `SunRongTurn` (`SunRongTurnSource`: `Wheel` · `SetResult` · `AutoLose` · `Jackpot`) / `SunRongBetRequest` (`RequestId`) | | tiền một người đang giữ mỗi màu trong ván / tổng tiền thật mỗi màu của ván (`game.sunrong_round_gate`) / đăng nhập đã hết (từ chối cược) | `SunRongBetOutcome.Holding` / `SunRongGateTotal` (`SunRongTableMoney`) / `BetRefusal.SessionEnded` |
| bàn ảo Sun Rồng (khách không ghế, tiền ảo trong RAM, 0 dòng DB) / kế hoạch cược ảo (thuần, không nhận kết quả, mọi cược trước 90 % thời gian cược) / tên ở bàn (khách quen + khách theo độ đầy) | `SunRongVirtualTable` (`MoneyOf`, `ShownToTheClose`, `Finish`) / `SunRongVirtualPlan` (`SunRongVirtualBet`) / `SunRongCrowd` (`SunRongBot`, `SunRongCrowdName`) | | chat của khách Sun Rồng / lời của khách (gọi màu vừa cược, phản ứng sau `1956`, câu vu vơ) / Vinh danh ảo Sun Rồng / công tắc | `SunRongBotChatter` / `SunRongChatComposer` / `SunRongVirtualTop` (`SunRongRacer`) / `SunRongBotOptions` (`SunRong:Bots:*`) |
| hũ Sun Rồng ở host (công tắc, điều đưa vào lúc đóng, suất ví của dòng `1956`, lịch sử `1963`) / phần lệnh nổ của Sun Rồng (worker, giữ ván `FOR SHARE`) / hàm hẹn nổ (`jackpot_asker`) | `SunRongJackpot` (`ShownToTheClose`, `WalletSharesAsync`, `HistoryAsync`) / `SunRongJackpotAsker` / `game.admin_ask_sunrong_jackpot` | | lần nổ của ván đã kết (lịch sử hũ) / một suất trong đó / chốt DB lần nổ 501 / đối soát suất ví theo màu | `SunRongJackpotPopLine` (`ReadJackpotPopsAsync`) / `SunRongJackpotWinnerLine` / `game.sunrong_jackpot_assert_pop` / `SunRongPopSharedEveryWalletOnItsColour` |
| lệnh can thiệp Sun Rồng (admin đặt màu · auto thua lúc đóng; màu bánh xe đã rút bị thay) / cần gạt lúc đóng / dịch vụ admin | `game.sunrong_result_override` (`kind` 1 · 2, `from_gem`) / `LeversAtCloseAsync` (`ApplyPendingResultAsync`) / `SunRongResultAdmin` | | hàm đặt màu (`result_setter`) / bảng admin (`admin_board_reader`) / trang admin | `game.admin_set_sunrong_result` / `game.sunrong_admin_table` / `SunRong.tsx` |
| cổng XGame của Sun Rồng / người lái · người kể · watch của Sun Rồng / kể nốt ván trước (khi ván kế đã mở) | `SunRongXGame` / `SunRongDriver` · `SunRongNarrator` · `SunRongWatcher` / `EndThePreviousAsync` | | thời gian quay cố định của lịch (chỉ test) / quãng từ đóng tới quyết toán dự tính lúc mở | `RoundSchedule.Spin` / `RoundSchedule.PlannedSpin` |
| Xèng (gid 404; họ game, một bản — máy xèng hoa quả + Tài Xỉu, không lá bài) / vòng 24 ô (bố cục ô, ô LUCKY, ô JACKPOT) | `Xeng` (`Games.Xeng`) / `Ring` (`Ring.Kinds`, `LuckyCell`, `JackpotCell`, `OrdinaryCells`) | | hình trên vòng (19 loại, mã `MAP_RESULT_BOX`) / hình nhỏ "x3" của một quả (trả 3) | `SymbolKind` / `…X3` (`SymbolKind.AppleX3`…) |
| điểm Tài Xỉu (1–13) / mặt điểm: Xỉu 1–6 · Hoà 7 (cả hai thua) · Tài 8–13 | `Score` / `ScoreSide` (`Small` · `Tie` · `Big`) | | ô cược Xèng (10 cửa, mã `MAP_BET_BOX`) | `Gate` (`Gates`) |
| kết quả một ván Xèng (điểm + các ô đèn dừng) / ô dừng · ô may mắn của LUCKY · ô sáng trả tiền · ô đèn đứng lúc hết ván (`p`) | `RoundResult` (`Cells`) / `Stop` · `Picks` · `LitCells` · `Rest` | | trọng số dừng của từng ô / rút một ván công bằng | `RingWeights` / `RoundDraw` |
| hệ số trả một cửa theo kết quả / trả tối đa một cược (chặn trần) / tỷ lệ in trên ô cược (`gr`) | `Paytable.ReturnOf` / `MostReturnOf` / `BoxReturnOf` | | lớp kết quả (hình dừng + bộ hình may mắn + mặt điểm, cho auto thua) / lệnh set kết quả của admin (điểm, hình, hình may mắn) | `OutcomeClass` / `ResultOrder` |
| pha Xèng (Start · Betting · EndBetting · ShowResult · Finish) / mốc lộ kết quả (đầu pha 3; pha 3, 4 dài theo kết quả, ghi lúc khoá) | `XengPhase` / `RoundTimes.Reveals` (`RoundSchedule.For`) | | | |
| mã lệnh của client (khoá một lệnh cược Xèng trong ván: gửi lại cùng mã thì đã có, mã đã có mà đòi thêm thì từ chối) / số phận một lệnh (thu · đã có · từ chối) | `CommandId` (`BetRequest.CommandId`, cột `xeng_bet.command_id`) / `XengBetFate` (`Taken` · `AlreadyTaken` · `Refused`) | | ký quỹ một ván Xèng / tham chiếu của ván | `AccountKind.XengRoundEscrow` (65) / `LedgerReferenceKind.XengRound` (22) |
| kho ván Xèng (mọi bản, gid là tham số) / cần gạt đã chạy lúc khoá (set kết quả · auto thua) / lần khoá ván | `XengRoundStore` / `XengLever` (`SetResult` · `AutoLose`) / `XengClose` | | lệnh set kết quả một ván Xèng (điểm, hình dừng, hình LUCKY) / phanh ký quỹ Xèng | `game.xeng_result_override` (`ResultOrder`) / `XengEscrowMismatchException` |
| kết quả như khung pha 3–4 kể (`r`, `gwr`, ván JACKPOT) / ô đèn đứng lúc bắt đầu quay (`p`) / số dư của ghế trên dây (thập phân) · tiền cược, trả (phần trăm nguyên) | `XengShown` / `XengShown.RestCell` / `XengFrames.Balance` · `XengFrames.Hundredths` | | khung dây · thân REST của Xèng | `XengFrames` (`XengWire`) · `XengRestBodies` |
| người lái ván Xèng / bộ ghi lô cược (danh tính lệnh = người chơi + mã lệnh) / điều xảy ra với một lệnh (bận · không rõ · lệnh khác dưới mã đã có) | `XengDriver` / `XengBetWriter` / `XengBetPlacement` (`Busy` · `Unknown` · `AnotherUnderItsCommandId`) | | người kể Xèng / luật thuần của việc kể (pha được kể, kết quả, tiền thắng, cược mới) / bàn như host đang kể | `XengNarrator` / `XengNarration` / `XengView` |
| phòng Xèng / phần Xèng của một socket cc30 / game Xèng trên cổng cc30 | `XengRoom` / `XengSession` / `XengGame` (`XengServices`) | | REST Xèng / popup lịch sử của Xèng / kho đọc lịch sử, top ngày, tên người cược của ván | `XengRest` / `XengHistory` / `XengHistoryStore` (`ReadRoundNamesAsync`) |
| bản Xèng Tài Xỉu như host chơi (gid, lịch, tối thiểu, trần, phỉnh) | `XengOptions.TaiXiu` | | phần muộn thêm của hạn pha 3, 4 báo cho client / hạn tối thiểu (từ lúc báo) của pha đang chờ server | `XengNarration.Tail` / `XengNarration.Hold` |
| trang admin Xèng (bảng ván, đặt / huỷ kết quả) / lệnh đặt kết quả đang chờ / đơn đặt được (luật lúc khoá, có điểm hoặc hình) | `XengResultAdmin` (`Xeng.tsx`) / `XengResultOverrideRow` / `XengResultAdmin.IsOrder` | | hàm đọc bảng admin Xèng (`admin_board_reader`) / nhà cái giữ được theo hình × mặt điểm (dòng LUCKY: hình tốt nhất) / mức giữ cao nhất mọi lớp | `game.xeng_admin_table` (V252) / `pictures` (`XengResultAdmin.Decorate`) / `bestNet` |
| bàn ảo Xèng (khách ngồi ghế + đám đông "a", chỉ hiển thị: không cược, không dòng DB, không sổ cái) / một ván của bàn ảo / dáng bàn (số của agent, chưa đo live) | `XengVirtualTable` (`XengShownBets`) / `XengVirtualPlan` (`XengVirtualRound`, `XengVirtualFrame`) / `XengVirtualShape` | | họ cửa của bàn ảo: Tài-Xỉu · hình (hoa quả, chuông, sao) · cửa xa (BAR, 777) / phỉnh Xèng như người bấm / người cược "đám đông" khi tính thắng ảo cho `pfe` (id 0, không bao giờ lên bảng JACKPOT) | `XengGateFamily` (`Side` · `Fruit` · `LongShot`) / `XengChips` / `XengWire.CrowdBettor` |
| tên đám đông + khán giả của bàn Xèng / chat của khách Xèng / lời của khách / Vinh danh ảo Xèng (một người đua) / công tắc bàn ảo Xèng | `XengCrowd` (`XengGuests`, `XengCrowdName`) / `XengBotChatter` / `XengChatComposer` / `XengVirtualTop` (`XengRacer`) / `XengBotOptions` (`Xeng:Bots:*`) | | | |
| Keno (gid 415; họ game, một bản, cc30 `"3995"`) / bi (1..40) / bảng rút một ván (10 bi theo thứ tự rút) | `Keno` (`Games.Keno`) / `Balls` / `Draw` (`Order`, `Rising`) | | vé tự chọn (2–8 số) đã mua / một vé của lệnh / số thứ tự vé trong ván (`index`) / số bi trúng | `PlacedTicket` / `TicketLine` / `Index` / `Hits` (`TicketNumbers.Matched`) |
| lệnh mua vé (`bet-number-request`, một giao dịch mỗi lệnh) / xét nhận vé (mua · phát lại · từ chối) / vé đã có khác nội dung | `TicketOrder` (`BuyTicketsAsync`) / `TicketAdmission` (`TicketVerdict`: `Buy` · `Replay` · `Refuse`) / `TicketTaken` | | bảng trả vé (18 mức) / ngưỡng trúng của vé (mức trúng thấp nhất có tiền, ô 3 của `bnw`) / bi làm cửa "chắc thắng" (`sw`) | `TicketPaytable` (`TicketTier`) / `TicketPaytable.Threshold` / `SureWins` (`SureMark`) |
| cửa phụ Keno: Tài/Xỉu/Điểm 205 · Rồng/Hổ/Hòa (hàng chục so hàng đơn vị của tổng) · Trên/Dưới/Giữa · Chẵn/Lẻ · Kim/Mộc/Thủy/Hỏa/Thổ · Lẻ Tài/Chẵn Tài/Lẻ Xỉu/Chẵn Xỉu | `GateKind`: `Tai`·`Xiu`·`Exact205` · `Dragon`·`Tiger`·`DragonTigerTie` · `Up`·`Down`·`Middle` · `Even`·`Odd` · `Metal`·`Wood`·`Water`·`Fire`·`Earth` · `TaiOdd`·`TaiEven`·`XiuOdd`·`XiuEven` | | hũ JACKPOT 6 / JACKPOT 8 (vé 6 trúng 6 / vé 8 trúng 8) / ô soi số hũ (`hn`) | `JackpotTier` (`Six` / `Eight`) / `TicketBoard` |
| bộ số đã lưu (`getSaveNumbers`) / mua lại vé ván trước (×1, ×2) | `SavedSet` (`game.keno_saved_set`) / rebuy | | ký quỹ ván Keno / tham chiếu ván Keno | `AccountKind.KenoRoundEscrow` (64) / `LedgerReferenceKind.KenoRound` (21) |
| kho ván Keno (lease, mở, khoá rút bi, quyết toán, hoàn, lô cược, mua vé) / lệnh mua vé (một `bet-number-request`) / kết cục lệnh mua | `KenoRoundStore` / `KenoTicketRequest` / `KenoTicketOutcome` | | cần gạt chọn bi lúc khoá (set kết quả · auto thua) / ván đóng băng để hoàn vì không rút được bi né vé hũ / lý do huỷ lệnh set làm trúng trọn vé hũ | `KenoLever` (`SetResult` · `AutoLose`) / `KenoClose.Frozen` / `KenoRoundStore.HitsAJackpot` |
| đối soát: vé mua trước giờ khoá / tiền trả đúng như bi của ván nói | `KenoTicketsBoughtWhileOpen` / `KenoRoundGotWhatItsBallsSay` | | điều pha 3 lộ ra (bi theo thứ tự rơi, cửa thắng, dấu chắc thắng, bi khay ván trước) / một vé như khung kể (số trúng + ngưỡng) / ván trước như bàn hiện | `KenoReveal` (`KenoSureWin`) / `KenoTicketWin` / `KenoPastRound` |
| người lái / bộ ghi cược và vé (một lô một lúc, vé chung hàng đợi) / người kể (pha 3 gửi `pse` riêng lúc lộ bi) / phần Keno của một socket | `KenoDriver` / `KenoBetWriter` (`KenoBetPlacement`, `KenoTicketPlacement`) / `KenoNarrator` (`KenoView`, `KenoNarration`) / `KenoSession` (`KenoGame`) | | hai đường REST nhiều game cc30 cùng gọi (thống kê theo `gameId`, lịch sử hũ theo `serviceId`) / lịch sử, top thắng, thống kê của Keno | `Cc30SharedRoutes` / `KenoHistoryStore` (`KenoRest`, `KenoHistory`) |
| bảng chỉnh cầu Keno (chỉ đọc, chủ `admin_board_reader`; bi chỉ khi đã khoá) / xem trước 10 bi · nhà lời nhất (luật game trên tiền thật của ván) | `game.keno_admin_table` (V242) / `KenoResultAdmin.PreviewAsync` · `BestForTheHouseAsync` (`KenoPreview`) | | lệnh set bị lần chốt huỷ (trên bảng) / trang admin Keno | `refused` (`HitsAJackpot`) / `Keno.tsx` (`keno-table`, `keno-preview`, `keno-best`, `keno-result`) |
| bàn ảo Keno (khách ngồi ghế + đám đông "a" + vé của đám đông, chỉ hiển thị) / kế hoạch một ván / họ cửa: Tài-Xỉu-Chẵn-Lẻ · cửa giữa · cửa xa (205, Hòa, Kim, Thổ) | `KenoVirtualTable` (`KenoShownBets`) / `KenoVirtualPlan` (`KenoVirtualRound`, `KenoVirtualFrame`) / `KenoGateFamily` (`Side` · `Middle` · `LongShot`, `KenoVirtualShape`) | | vé của đám đông (chỉ vào ô soi số `hn`, không quyết toán) / chat khách Keno / Vinh danh ảo Keno | crowd tickets (`KenoVirtualFrame.Tickets`, `KenoNarration.CrowdBettor`) / `KenoBotChatter` (`KenoChatComposer`) / `KenoVirtualTop` (`KenoRacer`) |
| hũ Keno theo bậc (mã hũ = 10 × gid + bậc: 4156 JP6, 4158 JP8 — KHÔNG phải gid) / kế hoạch bộ bi của ván nổ (vé đích + bi rút) / vé đích | `KenoJackpots` (`PoolOf`, `TierOf`, `Reasons`) / `JackpotPopPlan` (`JackpotPops.Plan`, `Winners`) / target (`JackpotPopPlan.Target`) | | điều bàn ảo đưa lần khoá cho hũ (vé đám đông kèm tên) / một vé đã hiện | `KenoJackpotClose` / `KenoShownTicket` |
| cần gạt nổ hũ của lần khoá Keno / hũ Keno ở host (chốt LAB, đồng hồ, lần nổ của ván, lịch sử) / asker worker `jackpot-pop 415 --gate 6\|8` | `KenoLever.Jackpot` (`KenoClose.Popped`) / `KenoJackpot` / `KenoJackpotAsker` | | 10 bi của ván nổ / số vé của mỗi người trúng (cho lịch sử hũ) / hàm hỏi nổ của admin | `game.keno_jackpot_round` / `game.keno_jackpot_ticket` / `game.admin_ask_keno_jackpot` (V243) |
| đồng hồ hai hũ (`ja`) / lần nổ như `pfe` kể (`jpw` `jpn` `jpp`) / người trúng / phần hũ ở pha 4 | `KenoJackpotMeters` / `KenoJackpotPop` / `KenoJackpotWinner` / `KenoJackpotShown` | | tiền /100 client nhân lại đúng xu (thêm chữ số rất nhỏ khi cần) / đối soát: lần nổ chia đúng mọi vé trúng trọn | `KenoFrames.ExactHundredths` / `KenoPopSharedEveryWinningTicket` |
| họ Slot lớn (bản mới của họ Mini Slot) / Thần Tài (gid 204) · Thủy Cung (205) · Hải Tặc (217) · Avenger (218) | `Games.Slots` (bản: `ThanTai` · `ThuyCung` · `HaiTac` · `Avenger`) | | ký hiệu của Thần Tài: Wild · Jackpot · cóc vàng · tiền xu · pháo · A · K · Q · J · Scatter · mèo (Bonus) | `ThanTaiMachine.Wild` · `Jackpot` · `Toad` · `Coins` · `Firecracker` · `Ace` · `King` · `Queen` · `Jack` · `Scatter` · `LuckyCat` |
| đọc dòng của slot lớn (trái → phải, Wild thay nếu bản có, một giải mỗi dòng) / cách một dòng đọc ra | `LinePays` (`Read`, `RateOf`) / `LineRead` (`RateBp`, `Pops`) | | đếm ký hiệu ở mọi ô (Scatter, Bonus) | `LineGrid.Count` |
| lượt quay miễn phí trúng được (Scatter) / số Bonus mở vòng thưởng / lượt không có gì (auto thua rút tới khi) | `SpinOutcome.FreeSpins` / `SpinOutcome.BonusSymbols` (`OpensBonus`) / `SpinOutcome.IsBlank` | | vòng thưởng nhặt vật (Lucky Cat Treasure) / một vòng (hệ số + vật theo thứ tự, đèn vỡ cuối) / gốc nhân của giải | `PickBonus` (`ThanTaiMachine.LuckyCatTreasure`) / `PickBonusRound` (`Multiplier`, `Items`, `Lamp`) / `PickBonusBasis` (`TotalBet` · `LineStake`) |
| X2 gấp đôi (lật 1 trong 4 lá) / tiền đang giữ sau một lần thắng (⌊× 198 / 100⌋) / trần số lần thắng | `Gamble` (`ThanTaiMachine.X2`) / credit (`Gamble.Next`, `KeptPerHundred`) / `Gamble.MostPicks` | | | |
| quyền quay miễn phí của một (người, game, mức cược) và dòng chơi của nó | `game.slot_free_spin` (`remaining`, `lines`, `last_spin_id`) | | lượt quay đã tiêu một lượt miễn phí / số lượt trúng, số còn lại sau lượt | `slot_spin.free_spin` / `free_spins_won`, `free_spins_left` |
| vòng thưởng của một lượt (hệ số, vật theo thứ tự, tiền) | `slot_spin.bonus_multiplier`, `bonus_items`, `bonus_won` | | một phiên X2 (lật lần đầu sinh ra) / một lần lật | `game.slot_gamble` (`base`, `credit`, `step`, `status`, `collected_by`) / `game.slot_gamble_step` |
| ký quỹ X2 (luôn bằng tiền đang giữ) / tham chiếu sổ cái của phiên X2 | `AccountKind.SlotGambleEscrow` (62) / `LedgerReferenceKind.SlotGamble` (19) | | X2 thua % của một game (cần gạt) | `slot_lever.gamble_lose_bp` |
| bản có quay miễn phí / bản bot quay hũ được quay (slot lớn: chưa, Q14) | `ISlotMachine.HasFreeSpins` / `ISlotMachine.JackpotBots` | | lượt đã quay như dây kể: lượt miễn phí, tiền rời ví, dòng đã chơi, số lượt còn, vòng thưởng | `SlotSpinTaken.Free` / `Charged` / `PlayedLines` / `FreeSpinsLeft` / `Bonus`, `BonusWon` |
| kho X2 (lật, thu, đọc phiên dở, thu phiên rảnh) / một lệnh lật (id phiên lấy trước) / một lần lật như 1306 kể | `SlotGambleStore` (`PickAsync`, `CollectAsync`, `ReadPlayingAsync`, `CollectIdleAsync`) / `SlotGambleOrder` (`NewGambleId`) / `SlotGamblePicked` (`Won`, `Credit`, `Collected`) | | ai thu X2: người chơi (1309) · lượt quay kế · bỏ rảnh · chạm trần / vòng quét X2 rảnh (mọi host) / cửa sổ một lần bấm | `SlotGambleCollector` (`Player` · `NextSpin` · `Idle` · `Ceiling`) / `SlotGambleSweeper` (`Idle`, `Turn`) / click window (`clickWindow`) |
| lý do không lật: không có gì để gấp đôi · game đóng · hết phiên · ví thiếu · bấm trùng | `SlotGambleRefusal` (`NothingToGamble` · `GameClosed` · `SessionEnded` · `InsufficientFunds` · `TooSoon`) | | phiên X2 đang chơi (cho `lss` của 1300) | `SlotGamblePlaying` |
| điều một cú bấm X2 nhắm tới, đọc một lần lúc tới (lượt thắng để bắt đầu · phiên đang chơi ở bước n · lời từ chối); mọi lần thử lại hành động trên nó, cùng khoá | `SlotGambleAim` (`SlotGambleStore.AimAsync`, `PickAsync(aim)`) | | | |
| hạn để gấp đôi một lượt thắng (một ngày; nén giữ 30 ngày) | `SlotGambleStore.OfferLife` | | mắt xích chuỗi quyền miễn phí: lượt đã đổi quyền trước lượt này, đọc dưới khoá | `slot_spin.free_spins_from` |
| khung dây của một bản slot lớn (đăng ký kèm quay miễn phí + X2, quay thử, lật X2) / phần dây chung của họ slot lớn | `IBigSlotWire` (`ThanTaiWire`, `ThuyCungWire`, `AvengerWire`) / `BigSlotWires` | | khung slot lớn đúng như client đọc (1300 có `fss`, `lss`, `taxes`; 1302/1307 có `crd` mỗi dòng, `MG`, `lsp`; 1304 có `gid` mỗi dòng) / mã lệnh riêng của họ | `BigSlotFrames` / `BigSlotWire` (`Gamble` 1306 · `Trial` 1307 · `GambleStop` 1309) |
| quay thử (mức thử: không tiền, không dòng DB, nổ thì hiện mầm hũ) / lệnh của nó | `SlotTrialSpin` / `SlotTrialCommand` (1307, `SlotPool.Seed`) | | lật X2 / dừng X2 (không trả lời; dừng không được thì lượt quay kế hoặc vòng quét trả) | `SlotGambleCommand` (1306) / `SlotGambleStopCommand` (1309) |
| quay miễn phí còn lại của một người ở từng mức (cho `fss` của 1300) | `SlotFreeSpinsLeft` (`SlotSpinStore.ReadFreeSpinsAsync`) | | thuế X2 client hiện (chỉ để hiện; tiền tính bằng 198/100) | `BigSlotWire.Tax` |
| lịch sử nổ hũ của một bản slot (`fetchSlotJackpotHistory`, mới nhất trước) | `SlotHistoryStore.ReadPopsAsync` (`ix_slot_spin_pop`) | | | |
| đối soát quyền miễn phí: chuỗi từ lượt sang lượt (theo thứ tự giao dịch sổ cái) / dòng quyền bằng số lượt cuối để lại | `ReconciliationCheck.SlotFreeSpinsFollowTheirSpins` / `SlotFreeSpinsAreWhatTheLastSpinLeft` | | đối soát X2: ký quỹ phiên đang chơi = tiền đang giữ · phiên xong ký quỹ 0 · ví chính chuyển như phiên nói · lần lật nối nhau · tiền chỉ đi giữa ví, ký quỹ của chính phiên và nhà cái · phiên bị bỏ (vận hành) | `SlotGambleOpenEscrowHoldsTheCredit` · `SlotGambleEndedEscrowIsEmpty` · `SlotGambleMainMovedAsTheGambleSays` · `SlotGamblePicksLeadToTheGamble` · `SlotGambleMovesOnlyItsOwn` · `SlotGambleNotLeftBehind` |
| nén P7b phiên X2 (tham chiếu 19, ký quỹ 62, lần lật đi trước) | `LedgerCompactor` loại `x2` (V221 `BigSlotCompaction`) | | dòng lịch sử hồ sơ của một phiên X2 / chữ thêm của lượt slot lớn (vòng thưởng, lượt miễn phí trúng) | `HistoryRounds.GamblesAsync` / `HistoryWords.SlotExtras` |
| cần gạt X2 thua % của một game (trang admin) / hàm ghi | `SlotAdmin.SetGambleLoseAsync` (`POST /api/admin/slots/{id}/gamble-lose`) / `game.admin_set_slot_gamble_lose` (V222, `result_setter`) | | số X2 trên bảng admin (bắt đầu · nhận · thua · cược vào · trả ra · lần lật bị ép thua) / phiên X2 của một lượt trên trang | `SlotGambles` (`admin_slot_board.gambles`) / `SlotGambleLine` |
| điều ô game slot lớn cho thấy: X2 thua %, lượt miễn phí người chơi giữ, phiên X2 đang chơi và tiền chúng giữ | `SlotGameTile.gambleLoseBp` · `freeSpinsHeld` · `gamblesPlaying` · `gambleHeld` | | ký hiệu Thần Tài trên trang (chữ trên nền màu) / khung riêng của slot lớn trên trang | `THAN_TAI` · `Glyph` (`.ms-tt`) / `BigSlotPanel` |
| ký hiệu của Thủy Cung: chai (Bonus) · đinh ba (Jackpot) · linh vật theo mức · cá răng nhọn đỏ · cá cam · sò hồng · sò ngậm ngọc (Free) | `ThuyCungMachine.Bottle` · `Jackpot` · `Mascot` · `Anglerfish` · `OrangeFish` · `Shell` · `Clam` | | vòng thưởng của một bản slot (nhặt vật của Thần Tài, "Kho báu" của Thủy Cung) | `ISlotBonus` (`Draw`, `Pays`, `TableOf`, `Holds`) |
| vòng thưởng "Kho báu" (Thủy Cung) / cỡ vòng (theo dòng chai dài nhất: dải số vật, giá ngọc, % có hũ) / la bàn (hệ số +1) · ngọc · hũ trong vòng | `TreasureBonus` (`ThuyCungMachine.Treasure`) / `TreasureBonus.Size` (`Run`, `Items`, `Pearl`, `PotPercent`) / `TreasureBonus.Compass` (−1) · `Pearl` (0) · pot (1..6, `Pots`) | | số lượt miễn phí theo dòng sò ngậm ngọc dài nhất (1 / 5 / 15, không cộng các dòng) | `ThuyCungMachine.FreeSpinsFor` |
| xếp hạng cả lượt của bản có vòng thưởng (dòng + vòng + hũ) / "Loại" của lượt có vòng thưởng (Thủy Cung: "Nổ Hũ" · "Kho Báu" · "Thắng") | `SlotHistoryStore.ReadTopAsync` (`ix_slot_spin_top_whole`, V223) / `ISlotMachine.Describe(symbols, jackpot, bonus)` | | | |
| ký hiệu của Avenger: Captain Marvel (Wild cuộn 2) · mũ Iron Man (Wild cuộn 4) · chữ A (Jackpot) · Spider-Man · Black Widow · Rocket · Groot · Ant-Man · búa · khiên · con mắt · viên pha lê · Hulk · găng vô cực (Bonus) · Iron Man (Free) | `AvengerMachine.WildMarvel` · `WildIronMan` · `Jackpot` · `SpiderMan` · `BlackWidow` · `Rocket` · `Groot` · `AntMan` · `Hammer` · `Shield` · `Eye` · `Crystal` · `Hulk` · `Gauntlet` · `Free` | | phủ cột Wild (Wild hiện ở một ô cuộn 2 / 4 thì cả cuộn thành Wild đó) / cột Wild nguyên vẹn (phủ đủ hoặc không có Wild) | cover (`AvengerMachine.Draw`, `WildReels`) / whole (`AvengerMachine.Accepts`, `IsWhole`) |
| đọc một dòng Avenger (Iron Man đọc như Captain Marvel) / mẫu nổ hũ J · W · J · W · J (một lần mỗi lượt) / số lượt miễn phí theo số Iron Man mọi ô (3 / 4 / ≥ 5 ⇒ 5 / 10 / 20) | `AvengerMachine.ReadLine` / `AvengerMachine.IsPopLine` / `AvengerMachine.FreeSpinsFor` | | vòng thưởng sáu viên đá vô cực ("Bonus Game") / giá một vật (mức dòng, cũng là id của vật) / hệ số theo số găng (4 ⇒ ×1, ≥ 5 ⇒ ×2) | `StoneBonus` (`AvengerMachine.Stones`, `StoneBonus.Stones` = 6) / price (`StoneBonus.Prices`) / `StoneBonus.RateFor` (`LeastSymbols`, `DoubleFrom`) |
| ký hiệu Thủy Cung trên trang admin (ảnh thật của client) / slot lớn có X2 trên trang · tên vòng thưởng trên trang | `THUY_CUNG` (`MiniSlot.tsx`) / `Game.x2` · `Game.bonusName` | | | |
| Kỳ Lân / Sun Lân (gid 508; họ game, một bản) / cửa Chẵn · Lẻ · Vàng · Hồng · Đỏ · Tím · Lam (`eid` 0..6) | `Qilin` (`Games.Qilin`) / `Gate` (`Even` · `Odd` · `Yellow` · `Pink` · `Red` · `Purple` · `Blue`) | | bàn cờ 32 ô / ô / bước đi của kỳ lân (ô xuất phát → ô dừng) / số ô đi (3–18) | `Board` / tile / `Walk` (`Start`, `End`) / `Steps` |
| ba xúc xắc (một lần gieo, `resultDice`) / bộ ba (tỷ lệ ×1,5) / ba viên ngọc minislot (`dice`) | `Dice` / `IsTriple` / `SlotGems` (`Ordinary`, `Jackpot`) | | lái kết quả Kỳ Lân (ô đích + bộ ba; cửa nổ hũ) | `Steering` (`To`, `Winning`) |
| lần gieo của ván Kỳ Lân (xúc xắc + ô dừng + ngọc + nguồn) / nguồn: xúc xắc · chỉnh cầu · auto thua · nổ hũ | `QilinThrow` / `QilinThrowSource` (`Dice` · `SetResult` · `AutoLose` · `Jackpot`) | | lệnh cược đọc trước lúc ván mở (không dành cho ván đó) | `QilinBetCommand.OpenedAfter` |
| bàn ảo Kỳ Lân (khách, cược ảo vào tổng cửa và `uC`, 0 dòng DB) / kế hoạch cược của khách / tên đám đông của bàn / tuỳ chọn (bàn, chat, top ảo) | `QilinVirtualTable` (`QilinGuest`, `QilinGuestBet`, `QilinGuestResult`) / `QilinVirtualPlan` (`QilinVirtualBet`) / `QilinCrowd` (`QilinBot`, `QilinCrowdName`) / `QilinBotOptions` | | chat của khách Kỳ Lân / lời của khách / Vinh danh ảo Kỳ Lân | `QilinBotChatter` (`QilinGuestLine`) / `QilinChatComposer` / `QilinVirtualTop` (`QilinRacer`) |
| hũ Kỳ Lân ở host (công tắc, điều bàn ảo cho lần đóng, suất ví, lịch sử nổ) / lệnh nổ của worker / hàm hỏi nổ (`jackpot_asker`) / phép đối soát suất ví | `QilinJackpot` / `QilinJackpotAsker` / `game.admin_ask_qilin_jackpot` (V293) / `QilinPopSharedEveryWalletOnItsGate` | | lần nổ trong lịch sử hũ (1963) / số hũ như game đã kể (sảnh) | `QilinJackpotPopLine` / `QilinHistoryStore.ReadShownPoolAsync` |
| lệnh chỉnh cầu Kỳ Lân (ô đích + bộ ba; chờ · đã áp · đã huỷ) / hàm ghi lệnh (`result_setter`) / bảng admin (`admin_board_reader`) / dịch vụ admin | `game.qilin_result_override` / `game.admin_set_qilin_result` / `game.qilin_admin_table` (V292) / `QilinResultAdmin` (`Qilin.tsx`) | | ô kỳ lân không tới được từ ô xuất phát (lệnh bị từ chối) | `QilinResultSetResult.Unreachable` |
| Xì Dách (luật Việt có nhà cái; họ game) / bản Hoàng Gia (gid 422, cc30 dịch vụ `"3966"`) | `XiDach` (`Games.XiDach`) / `HoangGia` | | một tụ (người chơi + số tay: 0 ở bàn chung; 0 Giữa · 1 Trái · 2 Phải ở bàn solo) | `HandKey` (`HandNo`, `SoloHands`) |
| xì bàng / xì dách / ngũ linh / quắc / quắc nặng (≥ 28) / điểm (dưới tuổi = non) | `HandKind.DoubleAces` / `Blackjack` / `FiveCards` / `Busted` / `OverPoint` / `Point` (`Hand.IsUnderage`) | | tuổi của nhà con (16) / của nhà cái (15) / thua bất kể nhà cái (non, ≥ 28) | `Hand.PlayerAge` / `Hand.DealerAge` / `Showdown.LosesWhateverTheDealer` |
| kết quả một tụ (thắng x2 · thắng · hoà · thua · thua x2) / so một tụ với bài nhà cái lúc xét | `HandResult` (`WinDouble` · `Win` · `Tie` · `Lose` · `LoseDouble`) / `Showdown.Of` | | tụ chính / Cái Đôi / Con Đôi / đánh biên | `BetGate.Main` / `DealerPair` / `PlayerPair` / `Cross` (`DealerPairBet`, `CrossBet`) |
| chung thêm khi thua x2 (phải thu / đã thu) | `Paytable.MainExtra` · `PlayerSettlement.ExtraDue` / `ExtraPaid` | | rút / dằn / chống non (tự rút tới điểm đặt) | `Draw` / `Stand` / `AutoDraw` (`LeastTarget`, `MostTarget`) |
| kế hoạch nhà cái: lật · rút · xét một tụ · xét hết / số lá nhà cái lúc xét một tụ / tụ chờ xét (chỉ số lá) | `DealerPlan` (`DealerStepKind.Reveal` · `Draw` · `Check` · `CheckAll`) / `DealerCount` (`DealerPlan.CheckedAt`) / `OpenHand` | | giới hạn bàn / xét nhận cược / phải chừa đủ để chung gấp đôi | `TableLimits` / `BetRules.Admit` (`BetAsk`, `BetVerdict`, `PlayerStakes`) / `BetRefusal.KeepForDoubleLoss` |
| bộ bài một ván (rút lúc cần) / độ dài các pha | `Deck` (`Deck.Draw`, `Deck.Drawer`) / `XiDachClock` | | | |
| kho ván Xì Dách / trạng thái ván: cược · rút · nhà cái · đã quyết toán · trống · huỷ-hoàn | `XiDachRoundStore` / `XiDachRoundStatus` (`Betting` · `Drawing` · `Dealer` · `Settled` · `Empty` · `Voided`) | | bàn chung / bàn solo (một người, ba tay) / mức của bàn solo | `XiDachTableKind.Public` / `Solo` / `XiDachRoundStore.SoloLimits` (`SoloEntry`) |
| lệnh cược theo lô (tổng từng cửa, khoá = commandId UUID của client, được cả hoặc không) / câu trả lời một lệnh: xong · không có gì mới · từ chối | `XiDachBetOrder` / `XiDachAnswer` (`Done` · `NothingNew` · `Refused` · `RefusedBy`) | | lý do từ chối lệnh Xì Dách / kết cục lần chia | `XiDachRefusal` / `XiDachDealOutcome` (`NotDue` · `Dealt` · `Empty` · `SwitchClosed`) |
| Bắt đầu (solo kết thúc cược) / Ván mới (solo mở ván ngay) / hết lượt một tay solo (chống non rồi dằn) / chống non bàn chung / lập kế hoạch nhà cái | `ConfirmBetsAsync` / `OpenNextSoloAsync` / `EndSoloTurnAsync` / `AutoDrawAsync` / `PlanAsync` | | ký quỹ ván Xì Dách / tham chiếu ván Xì Dách / ký quỹ lệch cược | `AccountKind.XiDachRoundEscrow` (66) / `LedgerReferenceKind.XiDachRound` (23) / `XiDachEscrowMismatchException` |
| ván như kho đọc (mọi lá, cả lá úp nhà cái) / kế hoạch nhà cái phát lại từ lá đã lưu / các tay nhà cái xét (trừ bài xì) | `XiDachRoundRow` / `XiDachRoundRow.Plan()` / `XiDachRoundRow.PlannedHands` | | ảnh chụp bàn cho người kể / cái nhìn của người lái về mọi bàn | `XiDachTableRead` / `XiDachTablesLook` (`XiDachTableLook`) |
| tay đã xong (dằn, hoặc không rút được nữa) / tổng đã xác nhận trên một cửa / vị thế (Σ cược, tiền về, chung thêm phải thu, đã thu) | `XiDachHandRow.IsDone` / `XiDachBetTotal` / `XiDachPosition` (`ExtraDue`, `ExtraPaid`) | | số ván ngồi không cược tối đa / từ số này thì cảnh báo / pha 7 bàn solo dài nhất | `XiDachRoundStore.IdleRoundsKept` / `IdleWarningFrom` / `XiDachClock.SoloDrawMost` |
| lệnh rút/dằn đã áp (theo commandId, gửi lại không rút thêm) | `game.xidach_move` (`XiDachRoundStore.MoveAsync`) | | | |
| khung dây Xì Dách / tên trên dây (sự kiện, lệnh `ac`, pha, sức bài, kết quả, mã lỗi) | `XiDachFrames` / `XiDachWire` | | dòng người chơi 16 ô / tay trên dây (không mã lá khi chưa được thấy) | `XiDachLine` / `XiDachWireHand` |
| sảnh (danh sách bàn, chơi lại, chơi nhanh, khung solo, chống non) / một mức (cược : vào bàn) | `XiDachRoom` (`XiDachListedTable`) / `XiDachLevel` | | trạng thái bàn solo của người chơi / tay solo / cửa phụ solo + kết quả | `XiDachSoloState` / `XiDachSoloHand` / `XiDachSoloSide` · `XiDachSoloSideResult` |
| dòng thời gian của ván (pha, mốc lật nhà cái, lá rút, kết quả từng tay) / pha ở một thời điểm | `XiDachTimeline` / `XiDachPhase` | | góc nhìn bàn solo / người xem | `XiDachSoloView` / `XiDachViewer` |
| người lái Xì Dách (một lease cho mọi bàn) / người kể (góc nhìn riêng từng socket) / một socket ở một bàn (khung đã gửi, `le` = hiệu) | `XiDachDriver` / `XiDachNarrator` / `XiDachWatch` | | phần Xì Dách của một socket cc30 / game trên cổng cc30 / thứ các ghế dùng chung | `XiDachSession` / `XiDachGame` / `XiDachServices` (`XiDachHosting.AddXiDach`) |
| việc vừa xảy ra ở bàn solo (`le`: dl, bad/ai, iPAPs, wnb) | `XiDachSoloEvents.Between` | | | |
| nén P7b ván Xì Dách (tham chiếu 23, ký quỹ 66; ván trống kết theo `ends_at`) | `LedgerCompactor` loại `xidach` (V261 `XiHoangGiaCompaction`) | | | |
| lịch sử popup Xì Dách (một ván đã quyết toán mỗi trang) / một ván, một tay, một cửa, một lần đánh biên trên dây | `XiDachHistory` (`RoundOf`, `ReadPlayerHistoryAsync`) / `XiDachHistoryRound`, `XiDachHistoryHand`, `XiDachHistoryGate`, `XiDachHistoryCross` (`XiDachRestBodies`) | | top thắng ngày Xì Dách (ròng ví) / chữ cửa + bài nhà cái ở lịch sử sảnh | `ReadTopWinnersAsync` (`XiDachDayWinner`) / `HistoryWords.XiDachGate`, `XiDachHand` |
| thua x2 thu thiếu thì ví về 0 (đối soát) / bộ chạy client thật Xì Hoàng Gia | `XiDachShortDoubleLossLeftTheWalletEmpty` / `e2e/xihoanggia-local.mjs`, `e2e/xihoanggia-flow.mjs` | | atlas mặt lá dựng lại (vá client) | `tools/build-xidach-cards.py` (repo client) |
| kết cục nhà cái admin đặt (tay cuối + Cái Đôi) / các cách lượt nhà cái có thể đi (cây theo hạng, trọng số rút công bằng) | `DealerTarget` / `DealerTurns` (`DealerTurn`) | | thế bàn khi tới lượt nhà cái (mọi tụ ≥ 3 lá · còn tụ 2 lá) / xác suất tới kết cục từ hai lá đầu (mô hình theo hạng) | `DealerFacing` (`LongHands` · `ShortHands`) / `DealerOdds` |
| chọn lá nhà cái cho lệnh set (hai lá đầu lúc chia · lá rút lúc lập kế hoạch) / auto thua Xì Dách (lá rút để nhà cái giữ nhiều nhất) | `DealerLevers` (`FirstTwo` · `DrawsFor`) / `AutoLose` (`Draws`, `HouseNetOf`) | | | |
| lệnh set kết quả của một bàn Xì Dách (áp ở lần chia kế tiếp có tụ chính) / hàm ghi lệnh (`result_setter`) / lệnh đã đạt kết cục chưa | `game.xidach_result_override` / `game.admin_set_xidach_result` (V262) / `reached` | | điều cần gạt làm lúc chia · lúc lập kế hoạch (kho ván) / cổng lab của kho ván | `DealLever` · `PlanLever` / `LeversOn` |
| bảng admin Xì Hoàng Gia (mọi bàn đang dùng, lệnh, lịch sử) / dịch vụ admin set kết quả / endpoint / trang | `game.xidach_admin_table` (V263) / `XiDachResultAdmin` / `AdminXiDachEndpoints` / `XiDach.tsx` (`xidach.css`) | | | |
| luồng client thật có lái (admin đặt kết quả trên trang thật, người chơi chơi ván đó) / còn tụ để chơi sau lúc chia (không phải mọi tụ đều xì) / ghi lệnh "không đạt" khi cần gạt không chơi được | `e2e/xihoanggia-steer.mjs` / `handsOpen` / `MarkMissedAsync` | | | |
| ván chia sẵn trong bài gateway Xì Hoàng Gia (các lá chia đầu theo kịch bản, sau đó RNG mật mã) / xì lúc chia của nhà cái và của tay, đọc từ DB và xét bằng luật | `DealtFirst` / `NaturalsAsync` | | | |
| tay khách ảo Xì Dách (bài thật của ván, không tiền; đánh biên vào được, trả theo đôi của khách) / não khách (rút dưới 15, ở 15 một nửa, từ 16 dằn; 2–7 s mỗi quyết định) | `GuestHand` / `GuestBrain` (`Draws`, `Pause`) | | | |
| khách ngồi ở bàn chung Xì Dách (tên đám đông, ví hiển thị) / cược hiển thị của khách (không vị thế, không sổ cái) | `game.xidach_guest` (`XiDachGuestRow`) / `game.xidach_guest_bet` (`XiDachGuestBet`, `XiDachRoundRow.GuestBets`, `IsGuest`) | | kế hoạch khách của một lần mở ván / điều lần mở ván thấy (dưới khoá bàn) / bộ lập kế hoạch thuần / dịch vụ khách ở host lái | `XiDachGuestPlan` / `XiDachGuestSight` / `XiDachGuestPlanner` / `XiDachGuests` (`XiDachBotOptions`, `XiDach:Bots:*`) |
| nước của khách (mã lệnh g + d/s + số lá) / dọn khách bàn không người / khách nhường ghế cho người / ví hiển thị theo kết quả / ván chỉ khách (quyết toán không tiền) | `GuestMoveAsync` (`XiDachGuestAct`) / `EndIdleGuestsAsync` / `MakeRoomForAPlayerAsync` / `ShowGuestResultsAsync` (`ShownNet`) / `SettleWithoutMoneyAsync` | | đối soát khách không có tiền / tên đám đông cho khách và top ảo | `XiDachGuestsStakeNothing` / `XiDachCrowdName` (`ReadCrowdNamesAsync`) |
| góc nhìn một ghế bàn chung / trạng thái bàn chung trên dây | `XiDachPublicView` (`Events`) / `XiDachPublicState` | | cược phụ / kết quả cược phụ / đánh biên (theo người bị đánh) / kết quả đánh biên (bàn chung) | `XiDachSide` / `XiDachSideResult` / `XiDachCross` / `XiDachCrossResult` |
| lệnh set kết quả Sicbo (3 xúc xắc + thưởng, gắn ván đang nhận cược) / cần gạt ở lần khoá Sicbo (set > auto thua > RNG) / điều lần khoá quyết | `ResultOrder` (`game.sicbo_result_override`, `game.admin_set_sicbo_result`) / `CloseLevers.Decide` / `CloseDecision` (`Lever.SetResult` · `Lever.AutoLose`) | | ván bị chỉnh / kết quả rút lúc mở của ván bị chỉnh / MD5 đã công bố (cột, không tính lại) | `steered` / `drawn_*` (`ck_sicbo_round_commitment` mở bằng chúng) / `SicboRoundRecord.Md5` |
| nhà cái giữ nhiều nhất (Sicbo, không thưởng, 216 bộ có thứ tự) / nhà cái lời lỗ của một kết quả trên tiền mỗi cửa | `AutoLose.MostKept` · `AutoLose.Worst` / `Preview.Of` (`Preview.HouseNetOf`, `StakesByGate`) | | lần khoá Sicbo trả gì / vì sao cần gạt không chạy (lùi về savepoint) | `SicboClose` (`Lever`, `LeverFault`) / `LeverSavepoint` |
| trang admin Sicbo (chỉnh cầu, xem trước, lãi lỗ theo kỳ) / hàm đọc bàn · lãi lỗ theo kỳ (`admin_board_reader`, V301) / lệnh gần nhất của game | `SicboResultAdmin` (`AdminSicboEndpoints`, `Sicbo.tsx`) / `game.sicbo_admin_table` · `game.sicbo_admin_period` / `lastOrder` | | lượt người-ván (một người trong một ván) / bộ chạy e2e Sicbo cục bộ · ván bị chỉnh trên client thật · trang admin thật | `plays` / `e2e/sicbo-local.mjs` · `e2e/sicbo-steer-flow.mjs` · `e2e/sicbo-admin.mjs` |
| họ slot trên cổng cc30 ("mitek", chín bản) / một bản như kho phiên thấy | `Games.Slots.Cc30` / `ICc30Slot` (`ServiceId`, `GameId`, `Fits`, `Spin`, `Advance`) | | phiên chơi (lượt trả tiền và mọi bước nó mở; `id`, `v`) / một bước của phiên | play session / `Cc30SlotStep` (`Won`, `Pop`, `Next`, `State`, `Shown`) |
| lệnh của phiên: quay thường · chọn kiểu miễn phí · quay miễn phí · mở ô | `PlayCommand` (`NormalSpin` ng · `FreeSpinOption` fo · `FreeSpin` fg · `MiniGame` mg) | | mức hệ số (giá một xu) / mức nâng cấp (số xu một lượt) / thang cược của một bản | `BetLevel` (`Coin`) / `ExtraLevel` (`Coins`) / `CoinBet`, `BetLadder` |
| đọc theo cách (243 cách) / một tổ hợp thắng (`pl`) / dải phải có ký hiệu thật (Wild đứng riêng không trả) | `WaysTable` / `WayWin` / own rule (`WaysTable.Read`) | | bốn tầng hũ của họ / mầm tính bằng xu của mức / phần góp mỗi lượt trả tiền | `JackpotTier` (`Mini` · `Minor` · `Major` · `Grand`) / `JackpotLadder.SeedCoins` / `ContributionBp` |
| hũ một bước nổ / Thưởng Thêm (nhà cái trả thêm trên hũ) | `JackpotPop` / `JackpotPop.Boost` | | lệnh admin cho lượt trả tiền kế của họ / cần gạt của một lượt | `Cc30SlotOrder` / `Cc30SlotLevers` |
| Na Tra (gid 421, dịch vụ `"9929"`) / dữ liệu một mức nâng cấp (bảng cuộn, Scatter, tỉ lệ tính năng) | `NaTra` (`NaTraGame`) / `NaTraLevel` | | Sơn Hà Xã Tắc Đồ (Scatter, `"A"`) / Nguyên Thần Na Tra (`"A1"` ở Đại Chiến) / Hồng Lăng (`"2"`) | `NaTraSymbols.Scatter` / `Spirit` / `Ribbon` |
| Thiên Kiếp (chọn ô tìm hũ) / bàn rút sẵn lúc mở (hũ trúng, thứ tự lật) / bàn đang chọn | `JackpotPick` / `PickBoard` (`Winner`, `Reveals`) / `PickState` (`Cells`, `BonusPercent`) | | Đại Chiến / "bí kíp" (`tsc`) / số xu một Nguyên Thần trả | `FreeGame` (`FreeGameState`, `FreeSpin`) / `Credit` / `Value` |
| Luyện Công / lửa tím · xanh lá · xanh lam / ô +1 SPIN | `TopUp` (`TopUpState`, `TopUpSpin`) / `Purples` · `Greens` · `Blues` / `TopUpLanding.PlusSpin` | | hũ cao của một mức (15 Scatter, kín bàn, Nguyên Thần nổ) / lệnh admin của Na Tra | `NaTraLevel.TopTier` / `NaTraOrders` (`JackpotPick` · `FreeOption` · `FifteenScatters` · `Nothing`) |
| phiên Na Tra giữa hai bước / điều một bước cho thấy (khung dựng từ đây) | `NaTraSession` (`NaTraPhase`) / `NaTraShown` | | | |
| kho phiên của họ slot cc30 (một giao dịch mỗi bước) / lệnh quay trả tiền / lệnh bước sau | `Cc30SlotSessionStore` / `Cc30SpinOrder` / `Cc30StepOrder` | | bước đã ghi (đọc lại khi gửi lại, `glt`) / lý do từ chối / phiên đang mở (vào lại game) | `Cc30SlotPlayed` / `Cc30SlotRefusal` / `Cc30OpenSession` |
| các bản của họ slot cc30 (sổ đăng ký) | `Cc30Slots` | | | |
| một bản slot cc30 trên cổng (game của cổng) / phần của bản đó trên một socket / thứ mọi bản dùng chung trên host | `Cc30SlotGame` / `Cc30SlotSeat` / `Cc30SlotServices` (`AddCc30Slots`) | | đẩy hũ lên kênh `gCN` cho mọi socket đang mở nó (đủ 28 hũ cho socket mới mở kênh, rồi phần đổi; `jud`, mỗi 3 s) / đọc hũ để hiện (không dưới mầm) | `Cc30SlotJackpotPump` / `Cc30SlotPoolReader` (`Cc30SlotPoolAmount`) |
| những socket đang mở một kênh cc30 (namespace; client nối lại tự mở lại, không cần vào game lại) | `Cc30Sockets.Listening` (`Cc30Session.HasOpened`) | | | |
| tên ô, lệnh, mã lỗi của họ slot cc30 / dựng khung của một bản (bước, vào lại) / khung Na Tra | `Cc30SlotWire` / `ICc30SlotFrames` (`Extend`, `Step`, `Resume`) / `NaTraFrames` | | giữ token client slot chụp lúc `jg` (suốt đời socket) | `Cc30Session.PinToken` (`Cc30Tokens.Pin`) |
| chơi thử slot cc30 của một socket (phiên + 28 hũ ảo trong bộ nhớ, không ví, không dòng DB) / lời đáp một lệnh chơi thử / nguồn rút của chơi thử | `Cc30SlotTrial` / `Cc30SlotTrialAnswer` / `Cc30SlotTrialRandom` | | lệnh chơi thử (`ngt` · `fot` · `fgt` · `mgt`) / rời chơi thử (`lgt` ⇒ `lgtr`) / hũ ảo · hũ ảo lúc nổ | `Cc30SlotWire.TrialSpin` · `TrialFreeSpinOption` · `TrialFreeSpin` · `TrialMiniGame` / `TrialLeave` (`TrialLeft`) / `TrialPoolsKey` (`trialJpl`) · `TrialPoolWonKey` (`trialJplWin`) |
| kiểm đối soát họ slot cc30: bước khớp giao dịch · giao dịch không của bước nào · chuỗi bước · hũ chỉ theo bước · hũ không dưới mầm · mỗi hũ đi đúng tầng của nó; thông báo phiên chờ quá tuần (không phải vi phạm) | `Cc30SlotStepMovedAsItSays` · `Cc30SlotSessionHasOnlyItsSteps` · `Cc30SlotStepsLeadToTheSession` · `Cc30SlotPoolMovesOnlyWithItsSessions` · `Cc30SlotPoolHoldsItsSeed` · `Cc30SlotPoolMovedByItsTier`; `Cc30SlotWaitingNoticeSql` | | mã dòng lịch sử của một bản (`NT`…) / lời kết quả một phiên (Thiên Kiếp, Đại Chiến, Luyện Công, lửa nổ) | `HistoryWords.Cc30CodeOf` / `HistoryWords.Cc30Result` (`HistoryRounds.Cc30SlotsAsync`) |
| REST lịch sử slot cc30 trong game: danh sách phiên · tóm tắt · bước · lịch sử hũ của game / kho đọc của chúng (phiên đã xong, một phiên kèm bước, lần nổ) | `Cc30SlotRest` (`SpinsPath` · `SummaryPath` · `DetailsPath` · `JackpotHistoryPath`) / `Cc30SlotHistoryStore` (`Cc30SessionLine`, `Cc30SessionRecord`, `Cc30PopLine`) | | danh sách bước của chi tiết (`data.scroll`) / mục tóm tắt / mục bước — dựng từ khung trực tiếp / hũ ở icon sảnh (GRAND từng mức, game mở) | `ICc30SlotFrames.HistoryScroll` / `HistorySummary` / `HistoryStep` / `Cc30SlotPoolReader.ReadIconPoolsAsync` (`Cc30SlotIconPool`) |
| trang admin họ slot cc30: lớp admin (bảng, auto thua, lệnh lượt kế) / các đường `/api/admin/cc30-slots…` / khối trên trang Mini Slot | `Cc30SlotAdmin` / `AdminCc30SlotEndpoints` / `Cc30SlotPanel.tsx` | | hàm đặt lệnh · hủy lệnh · đặt auto thua (`result_setter`) / hàm bảng của một game (`admin_board_reader`) | `game.admin_order_cc30_slot_spin` · `admin_cancel_cc30_slot_orders` · `admin_set_cc30_slot_auto_lose` / `game.admin_cc30_slot_board` (V282) |
| điều người chơi mang sang giữa các phiên theo mức cược (dải của Ông Đồ) / điều một bước để lại cho mức của phiên | `Cc30SlotCarries` (`game.cc30_slot_carry`) / `Cc30SlotStep.Carry` | | mức phụ khoá từ 0 (Ông Đồ) / mọi cược của một bản | `BetLadder.FirstExtraKey` (`ExtraKeys`) / `BetLadder.All` |
| Ông Đồ (gid 418, dịch vụ `"9932"`) / dải thưởng 7 ô (client: bonus roll, `bro`) / một ô của dải / dải của mức chưa chơi | `OngDo` (`OngDoGame`) / `BonusRoll` / `BonusCell` / `BonusRoll.Starting` | | chữ Cung · Hỷ · Phát · Tài · Tấn · Lộc / ô vàng Phúc · An · Khang | `Glyph.Greeting` · `Joy` · `Prosperity` · `Wealth` · `Advance` · `Fortune` / `Glyph.Blessing` · `Peace` · `Health` |
| chữ của Hũ Tài (GRAND) · Hũ Lộc (MAJOR), gom trong MỘT lượt / ô dải một Scatter ăn | `Glyphs.GrandWords` · `Glyphs.MajorWords` (`Glyphs.JackpotOf`) / `TakenCell` (`OngDoSpin.Taken`) | | ký hiệu Ông Đồ: ấn rồng · nghiên bút · lì xì · quạt · mai · cúc · A K Q J | `OngDoSymbols.Seal` · `Inkstone` · `RedEnvelope` · `Fan` · `Apricot` · `Chrysanthemum` · `Ace` · `King` · `Queen` · `Jack` |
| ô vào dải mỗi lượt / dải mới (vòng miễn phí, sau vòng) / ô khoá cột 2 và 4 ở lượt thường | `OngDoSpin.DrawEntering` (`OngDoOdds.EnteringGlyphs`) / `OngDoSpin.DrawRoll` / `OngDoSpin.IsOpen` | | vòng miễn phí Ông Đồ / bước thuần của một lượt miễn phí | `FreeGame` (`OngDoFreeGame`) / `FreeGame.Play` (`FreeSpinPlayed`) |
| điều một mức của Ông Đồ mang sang (dải của mức) / lệnh chưa xong, vẫn chờ (lượt chỉ gửi ô vàng vào ô 6 ẩn) | `OngDoCarry` / `Cc30SlotStep.OrderWaits` | | kế hoạch hũ của lệnh trong vòng miễn phí / ô gieo vào dải đúng lượt | `JackpotPlan` (`FreeGame.OpenWith`) / `PlannedCell` |
| lệnh can thiệp họ cc30 rời "chờ" đúng một lần, nội dung giữ nguyên (OD9) | `trg_cc30_slot_force_moves_once` (V283) | | | |
| đọc dải mọi mức của người chơi (trong giao dịch lượt trả tiền; lúc vào game) / ghi dải của bước trong giao dịch của bước | `ReadCarriesAsync` (`Cc30SlotSessionStore.CarriesOfAsync`) / `WriteCarryAsync` | | | |
| khung Ông Đồ / dải mọi mức gửi kèm khi vào lại (khoá dài, client không có trong bảng khoá) / bản ghi khung thật Ông Đồ của test | `OngDoFrames` / `OngDoFrames.NormalBonusRolls` (`normalBonusRolls`) / `OngDoRecording` (`TutorialData9932.json`) | | ô của lượt cuối (cho khung vào lại) | `OngDoSession.Matrix` |
| điều người chơi mang sang khi vào chơi thử (đúng thứ client hiện) / dải chơi thử của client Ông Đồ | `ICc30Slot.TrialCarries` (`Cc30SlotTrial._carries`) / `OngDoGame.TrialRibbons` (`DEFAULT_TRIAL_BONUSROLL`) | | | |
| lời lịch sử sảnh của phiên Ông Đồ (Vòng miễn phí, nổ Hũ Tài / Hũ Lộc) / mã dòng `OD` | `HistoryWords.Cc30Result` (418, `OngDoResult`) / `HistoryWords.Cc30CodeOf` | | | |
| mô tả một bản slot cc30 trên trang admin (tên, mức cược, tầng hũ, lựa chọn lệnh, ghi chú) / một lựa chọn lệnh (kind + tầng cố định hoặc chọn) | `VERSIONS` (`Version`, `Cc30SlotPanel.tsx`) / `Option` | | | |
| gửi lại số dư cho socket khi phiên slot cc30 xong (kể cả cùng version: lượt trúng đúng tiền cược không có bút toán nào trên ví) / ghế gọi nó sau khung `isF` | `Cc30Session.TellWalletAsync` / `Cc30SlotSeat.WalletIfOverAsync` | | | |
| Poker AOF — All-in or Fold (gid 426, cc30 `"7985"`; bản AOF của họ Poker) / luật riêng của bản | `Aof` (`PokerAofGame`) / `Games.Poker.Aof` | | tất tay / bỏ bài (AOF) / máy bỏ khi hết giờ / việc một ghế đã làm | `AofMove.AllIn` / `AofMove.Fold` / `AofAction.TimedOut` / `AofAction` |
| một ván AOF (bàn, mù, lượt) / cách chia (ghế + chip, mù, nút, thứ tự lượt) / một ghế trong ván / lời từ chối nước đi | `AofHand` / `AofSetup` (`Order`, `NextButton`) / `AofSeat` / `AofRefusal` | | quyết toán AOF (không phế ván thắng vì mọi người bỏ) / phần không ai theo trả về / nồi client vẽ | `AofSettlement` (`AofOutcome`) / `AofOutcome.Returned` / `AofOutcome.ShownPots` |
| tỉ lệ thắng hiển thị (lúc chia · lúc lật · trên bảng) / độ dài các pha AOF | `AofOdds` (`AtDeal` · `AtShowdown` · `OnBoard`, `Percent`) / `AofClock` (`AofEnding`) | | ván / ghế trong ván / lần ngồi / ví bàn của lần ngồi (AOF) | `PokerHand` (RefKind 27) / `PokerHandSeat` / `PokerSeat` (RefKind 31) / `PokerSeatStack` (AccountKind 69) |
| mức (mù + tiền vào bàn) / nhóm bàn (mức × cỡ 2/4) | `PokerLevel` / `TableGroup` (`groupId`) | | nạp thêm lên 8 BB / rút tay / tự rút / trả hết ví bàn / ngồi ngoài | `TopUp` / `CashOut` / `AutoCashOut` / `CashOutAll` / `SittingOut` |
| não bot AOF (bảng tất tay theo sức bài trước flop) / sức chơi (mới tập · mốc · cao thủ) / góc nhìn ghế bot (2 lá của mình + việc công khai) / một ghế như ghế khác thấy | `AofBrain` (`Chart`, `Share`) / `AofSkill` (`Novice` · `Baseline` · `Expert`) / `AofBotView` / `AofSeenSeat` | | bộ điều phối bot AOF (trên host giữ lease) / cài đặt bot AOF (V312) / bot ngồi chờ mỗi nhóm / số bot một bàn có người muốn | `PokerAofBots` / `PokerBotSettings` (`game.poker_bot_settings`) / `WaitingPerGroup` / `PokerAofBots.Wanted` |
| chọn lá tay có cần gạt (set bài một người: mạnh nhất · yếu nhất · đích danh; bias theo nhãn) / chọn bảng có cần gạt (set thắng; auto thua) | `AofDealSteering` (`AofHoleOrder`, `AofHoleWish`: `Strongest` · `Weakest` · `Named`) / `AofBoardSteering` (`WonBy`, `BestFor`) | | cần gạt AOF đã chạy trên một ván (1 set bài · 2 bias · 3 set thắng · 4 auto thua) / cổng lab của kho AOF | `PokerLever` / `PokerSteer` (`game.poker_steer`) / `PokerTableStore.LeversOn` |
| bias AOF / lệnh set bài một người (ván kế) / lệnh set thắng một ván (lúc đóng) | `game.poker_deal_bias` / `game.poker_hole_order` / `game.poker_winner_order` (`game.admin_order_poker_winner`, `result_setter`) | | trang admin Poker AOF / bảng của nó (mọi lá, `admin_board_reader`) / endpoint | `PokerAofAdmin` (`PokerAof.tsx`, `pokeraof.css`) / `game.poker_admin_table` (V313) / `AdminPokerAofEndpoints` |
| Chắn (gid 408; họ game, một bản, cc30 `"7992"`) / chất Vạn · Văn · Sách / lá Chi Chi | `Chan` (`Games.Chan`) / `Suit` (`Myriads` · `Coins` · `Strings`) / `Face.ChiChi` | | chắn (hai lá cùng mặt) / cạ (cùng hàng khác chất) / ba đầu / quân què | `SamePair` / `RankPair` / `ThreeOfRank` / `Loose` |
| tròn bài (10 cặp, ≥ 6 chắn) / một cách xếp / chờ ù (thiếu đúng một lá) | `HandShape` (`IsWin`, `Arrangements`) / `Arrangement` (`FacePair`) / `HandShape.WaitingFor` | | nọc / cửa trì (lá ghế đã đánh, dưới, được trả) / lá dưới (bốc rồi nhường) | `Stock` / `Spot` (`SeatState.Spot`) / `SeatState.Passed` |
| bốc cái (chọn nhóm nọc, lật nhóm cái) / người cầm cái / lá lật cái | `DealerDraw` (`Move.ChooseStock`, `Move.ChooseFlip`) / `Dealer` / `Flipped` | | ăn / bốc / dưới / đánh / chíu / bỏ chíu / trả cửa (Chắn) | `Eat` / `Draw` / `Pass` / `Discard` / `Claim` / `SkipClaim` / `ReturnCard` (`Move`) |
| báo ù / bỏ ù / chíu ù / bỏ chíu ù / ù đè | `DeclareWin` / `SkipWin` / `ClaimWin` / `SkipClaimWin` / `Stage.OverWin` | | lá đang được hỏi (vừa bốc · đánh · trả) / cửa sổ giành lá | `Exposure` (`ExposureKind`) / `Stage.Window` (`Awaited`) |
| cước / xướng / điểm · dịch / bảng cước | `Pattern` / `Call` (`Move.CallOut`, `CallVerdict`) / `Points` · `ExtraPoints` / `PatternTally` (`Patterns.Rules`) | | 23 cước: Suông · Thông · Trì · Thiên Ù · Địa Ù · Chíu · Chíu Ù · Bòn · Ù Bòn · Thiên Khai · Phá Thiên · Bạch Thủ · Bạch Thủ Chi · Thập Thành · Bạch Định · Tám Đỏ · Cá Lội Sân Đình · Kính Tứ Chi · Lèo · Tôm · Hoa Rơi Cửa Phật · Ngư Ông Bắt Cá · Nhà Lầu Xe Hơi HRCP | `Plain` · `Streak` · `OwnSpot` · `HeavenWin` · `EarthWin` · `Claim` · `ClaimWin` · `DoublePair` · `DoublePairWin` · `HeavenFour` · `NoPairStart` · `LoneWait` · `LoneWaitChiChi` · `TenPairs` · `AllBlack` · `EightRed` · `FishInCourtyard` · `FourChiChi` · `RedTrio` · `Shrimp` · `FlowerAtTemple` · `Fisherman` · `MansionFlower` |
| lỗi bắt báo / bị báo / treo tranh / phạt 12 nếu ù / bỏ ù rồi ù | `Fault` (`Faults`) / `Flagged` / `Hanging` (`FaultWeight.Hanging`) / `FaultWeight.PenaltyIfWin` / `Fault.SkippedWinThenWon` | | luật ù (Tự do · 4-11 · Suông · 4-7) / đền làng / trần ván C / tiền vào bàn | `WinRule` (`Free` · `FourEleven` · `Plain` · `FourSeven`) / `CoversTable` / `RoundCap` (`Settlement.Cap`) / `EntryRange` (`EntryLeast`, `EntryMost`) |
| sảnh (mục sảnh = loại sảnh × đền làng) / nhóm bàn (ô `grn`) / mã bàn riêng (4 số) | `Hall` (`ChanHall`) / `TableGroup` (`ChanGroup`) / `TableCode` | | ký quỹ ván Chắn / tham chiếu ván Chắn | `AccountKind.ChanRoundEscrow` (70) / `LedgerReferenceKind.ChanRound` (28) |
| kho ván Chắn (ghế, ván, nước, giữ · quyết toán · huỷ) / nhật ký nước (của ghế · của đồng hồ) / ván đọc lại (phát lại từ nước) | `ChanRoundStore` / `chan_move` (`ChanMoveRow.ByPlayer` · `ByClock`) / `ChanRoundRead` (`Opening`, `Changes`) | | khoảnh khắc của một nước (một hành động và ván ngay sau nó) | `RoundMoment` (`RoundChange.Moments`) |
| pha client của Chắn / đường pha client chấp nhận / pha kết quả (10–13) / pha mở ván (3) | `ChanTimeline` (`ChanPhaseAt`) / `ChanTimeline.Path` / `ChanClock.Results` (`Verify` · `Show` · `Finish` · `EndGame`) / `ChanClock.Init` | | khung một ghế dựng từ ván (lá úp chỉ xuống đúng ghế) / cảnh dựng khung / người xem | `ChanView` / `ChanScene` / `ChanViewer` |
| lời kể Chắn (khung từ lần đã kể tới hiện tại) / điều đã kể cho một socket / một khung | `ChanNarration` (`Between`, `Answer`) / `ChanTold` / `ChanFrame` | | người kể · người lái · watch · phiên · sảnh của Chắn | `ChanNarrator` · `ChanDriver` · `ChanWatch` · `ChanSession` · `ChanLobby` (`ChanGame`, `ChanHosting.AddChan`) |
| đuổi ở bàn chờ (không sẵn sàng 0051 · chủ bàn không bắt đầu 0052 · ngồi một mình 0053 · ngồi xem 2 ván 0056) / lúc sẵn sàng | `ChanTimeline.KickOf` (`EndSeatAsync`, `left_reason`) / `ready_at` (`ChanSeatRow.ReadyAt`) | | nén P7b ván Chắn (tham chiếu 28, ký quỹ 70) / popup lịch sử Chắn / dòng lịch sử hồ sơ (mã `CN`) | `LedgerCompactor` loại `chan` (V321 `ChanCompaction`) / `ChanRest` (`history/getUserHistoryChan`, `ReadPlayerHistoryAsync`) / `HistoryRounds.ChanAsync` |
| đối soát Chắn: ký quỹ ván đã kết rỗng · ván đang chơi giữ đủ ΣH · mỗi ghế được trả đúng · giao dịch ván chỉ chạm tiền của nó · phế khớp · ván đứng quá giờ · quyết toán lại từ bài | `ChanEndedRoundEscrowIsEmpty` · `ChanLiveRoundEscrowHoldsItsHolds` · `ChanRoundPaidEachSeatItsNet` · `ChanRoundMovesOnlyItsOwn` · `ChanRoundRakeIsTheHouses` · `ChanGameKeepsItsSchedule` · `ChanRoundGotWhatItsCardsSay` | | | |
| thứ một ghế Chắn được thấy (tay mình, hồ sơ mình, bài ngửa mọi ghế, số lá người khác, lá đang hỏi) / não Mốc của Chắn / bot Chắn ở host giữ lease | `SeatSight` (`SeatSight.Of`) / `ChanBrain` (`Decide`) / `ChanBots` (`Chan:Bots:Enabled`) | | chạy client thật Chắn cục bộ / luồng hai trình duyệt | `e2e/chan-local.mjs` / `e2e/chan-flow.mjs` |
| chọn bộ bài tại nước lật cái (Thiên Ù dựng · bài mạnh / yếu nhất · bias) / sức bài Chắn (số cặp nhiều nhất, rồi số chắn) | `DealSteering` (`HeavenWin`, `Strongest`, `Weakest`, `Bias`) / `DealSteering.Strength` | | chính sách nọc (ghế được nuôi · bị chặn; lá bỏ qua xuống đáy nọc) / lá một lần bốc lấy | `StockPolicy` (`Fed`, `Starved`) / `StockPolicy.Pick` |
| huỷ-hoàn một ván Chắn kẹt (đọc dòng ván, không phát lại; lệnh của người vận hành) | `ChanRoundStore.VoidAsync` (`ReadHeldAsync`) / `chan-void` (`ChanVoidCommand`) | | | |
| cần gạt đã chạy trên một ván Chắn (bộ bài đã chia + chính sách nọc) / lệnh một người cho ván kế (Thiên Ù · Ù sớm · Không ù) / cài đặt Chắn (bias, công tắc bot) | `ChanSteer` (`ChanLever`, `game.chan_steer`) / `ChanOrderKind` (`game.chan_hand_order`) / `game.chan_settings` (`ReadBotsOnAsync`) | | trang admin Chắn / hàm đọc bảng · một ván (V323) / ăn được (còn lá để đánh) | `ChanAdmin` (`Chan.tsx`, `AdminChanEndpoints`) / `game.chan_admin_table` · `game.chan_admin_round` / `CanEat` |
| Cờ Úp (gid 402, cc30 `"7993"`; họ game, một bản) / quân úp (mã 8 trên dây) / lật | `CoUp` (`Games.CoUp`) / `Piece.Hidden` (`Pieces.HiddenCode`) / `PlayedMove.Flipped` | | thế xếp quân úp (bí mật của ván, chỉ store đọc) / loại quân gốc của ô / thế công khai | `Arrangement` / `Squares.OriginKind` / `Board` |
| Đỏ (đội 1, đi trước, hàng 0–4) / Đen (đội 2) / Tốt · Sĩ · Tượng · Mã · Pháo · Xe · Tướng | `Side.Red` / `Side.Black` / `PieceKind.Pawn` · `Advisor` · `Elephant` · `Horse` · `Cannon` · `Chariot` · `General` | | chiếu / chiếu bí / ép bí (không còn nước — cũng thua) / lộ mặt tướng | `MoveStatus.Check` / `Checkmate` / `Stalemate` / `Moves.FacesGeneral` |
| chiếu nháy (`drs` 0043) / dọa bắt quá 6 lượt (`drs` 0044) / hoà 60 nước không ăn quân | `Refusal.PerpetualCheck` / `Refusal.PerpetualChase` / `EndReason.NoCaptureDraw` | | cầu hoà / xin thua / hết giờ / bỏ đấu / hoà thoả thuận | draw offer (`Round.MayOfferDraw`) / `EndReason.Resign` / `Timeout` / `Abandon` / `AgreedDraw` |
| quỹ giờ / hạn một nước / hệ số phạt khi quá hạn (×2, ×3) / luật đồng hồ của bàn | `Bank` / `Turn` / `SpeedRate` / `ClockRules` (`CoUpClock`) | | tiền bàn / tiền ăn quân / tiền chiếu / luật bảo vệ người thắng | `Stake` / `CaptureMoney` / `CheckMoney` / `Payout.Protected` (`CoUpPayout`) |
| quân chiếu / quân chặn ô thoát (quân tham gia chiếu) / Pháo lồng / Xe-Pháo-Mã | `CheckAnalysis.Checkers` / `CheckAnalysis.Guards` / `Formation.DoubleCannon` / `Formation.ChariotCannonHorse` | | ký hiệu nước (lịch sử, xem lại) / trọng tài so khác biệt (bộ sinh nước của client) | `Notation` / `tools/coup_diff/coup_diff.mjs` |
| kho ván Cờ Úp / pha bàn: chờ · đang chơi · chuẩn bị · xác nhận · kết quả · xong / lý do rời bàn | `CoUpStore` / `CoUpPhase` (`Waiting` · `Playing` · `Preparing` · `Confirming` · `Result` · `Finished`) / `CoUpLeave` | | nhóm bàn (mức cược × phút) / bàn riêng (mã 4 số) / chơi lại / tự sẵn sàng | `CoUpGroup` / `CoUpTableKind.Private` (`code`) / rematch (`RematchAsync`) / `auto_ready` (`game.coup_setting`) |
| ký quỹ ván Cờ Úp (10 lần mức cược của mỗi người) / tham chiếu ván | `AccountKind.CoUpRoundEscrow` (71) / `LedgerReferenceKind.CoUpRound` (29) | | góc nhìn một người ở bàn (quân úp bị ăn hiện mã 8 với người mất) / người kể / phần Cờ Úp của một socket | `CoUpView` / `CoUpNarrator` (`CoUpWatch`) / `CoUpSession` (`CoUpGame`) |
| ván quyết toán lại từ nước đi + thế xếp (đối soát) | `CoUpStore.ResettleAsync` (`CoUpResettled`, `CoUpRoundGotWhatItsMovesSay`) | | | |
| góc nhìn của ghế bot Cờ Úp (thế công khai + quân bị ăn như màn hình ghế đó thấy; không có thế xếp) / quân bị ăn như ghế thấy | `SeatSight` (`Games.CoUp.Bots`) / `SeenCapture` | | loại còn chưa biết của một bên (túi) / quân của mình bị ăn úp (không biết loại) | `SeatSight.Bag` / `SeatSight.UnknownTaken` |
| não bot Cờ Úp (xếp hạng mọi nước hợp lệ) / Mới tập · Mốc · Cao thủ | `ICoUpBrain` (`Rank`) / `NoviceBrain` · `BaselineBrain` · `ExpertBrain` (`BrainSkill`) | | tìm kiếm alpha-beta theo ngân sách nút (luật thuần không có đồng hồ) / một lần rút loại cho quân úp (Cao thủ) | `Search` (`DefaultNodes`) / `ExpertBrain.Draw` |
| người điều phối bot Cờ Úp (host giữ lease 402) / cài đặt bot (V332, mặc định tắt) / bàn có một người ngồi chờ / ghế của một bot | `CoUpBotDirector` / `game.coup_bot_settings` (`CoUpBotSettings`) / `CoUpLoneTable` / `CoUpBotSeat` (`ReadBotWorkAsync`) | | thời gian nghĩ như người / không nghĩ vào giây cuối của lượt | `CoUpBotDirector.ThinkTime` / `TurnMargin` |
| Bắn Cá (gid 400; họ game, một bản) / cổng "gf" của game (socket riêng `/ws/banca`, MessagePack `{requestId, content}`) / vé bàn (subprotocol của socket bàn) | `BanCa` (`Games.BanCa`) / gf gateway (`BanCaHosting`, `BanCaConnection`) / table ticket (`bc1…`) | | bàn (4 ghế) / thế giới cá của bàn (hàm thuần của hạt giống và thời gian) / lịch thả cá / đàn diễu hành (`ParadeKind` 0–4) / nền (`SceneKind`) | `BanCaDesk` / fish world (`FishSchedule`) / spawn / `Parade` / `SceneKind` |
| loại cá · hệ số · đường bơi (2–4 điểm) · thời lượng đường · đời cá | `FishKind` (`FishKinds`) · multiplier · `FishPath` · `Duration` · lifetime | | xác suất bắt (RTP ÷ hệ số, số nguyên) / viên đạn: bắn · trượt · bắt · hoàn | `CatchOdds` / `BulletBook` (`Fired` · `Missed` · `Caught` · `Refunded`) |
| phiên Bắn Cá (một lần ngồi bàn) / ký quỹ phiên / mua vào · nạp thêm · trả về | `BanCaSession` / `AccountKind.BanCaSessionEscrow` (72), `LedgerReferenceKind.BanCaSession` (30) / buy-in · top-up · cash-out | | lô (ghi tiền theo lô) / số lô / cá chết (trọng tài là DB) | `BanCaBatch` / `batch_seq` / `game.banca_kill` |
| Mực Laser · Cá Bom · Vua Cá (+ lính) · Cá Đầu Đàn · Rồng · Thiềm Thừ (cóc vàng) | `LaserSquid` (27) · `BombFish` (43) · `KingFish` (911, lính 11) · `SchoolLeader` (90…910) · `Dragon` (32) · `GoldenFrog` (64) | | súng laser · súng cóc · ngọc rồng | `LaserGun` (SkillID 1) · `FrogGun` (SkillID 64) · dragon ball (`Balls`) |
| kho phiên Bắn Cá / phát bắn · phát trúng (đã quyết) · đạn hoàn của một lô / điều một lô đã ghi | `BanCaSessionStore` / `BanCaShot` · `BanCaHit` · refund / `BanCaWritten` (`Charged`, `Refused`, `Caught`, `Missed`, `Void`, `Refunded`, `Escrow`) | | dấu nội dung lô (nhận ra lô gửi lại, kể cả lô không tiền) / lô đã ghi đọc lại / trần hệ số một con · mức đạn lớn nhất | `banca_batch.intent_hash` / `AppliedBefore` (`ReadWrittenAsync`) / `CatchOdds.MostMultiplier` · `CatchOdds.MostBet` |
| giấy tờ của một socket gf (token sảnh · vé bàn) / một khung lên `{requestId, content}` / số nguyên msgpack-lite gửi dạng float64 | `BanCaCredential` (`Lobby` · `Desk`, `NewTicket`, `HashOf`) / `BanCaRequest` (`Text`, `Whole`) / `BanCaNumbers.TryInteger` | | truyền tải một socket Bắn Cá / sảnh · socket bàn · lời từ chối (3000) · đóng không lời (1013) | `BanCaConnection` (`Send`, `Kick`, `CloseAsync`) / `BanCaLobby` · `BanCaDeskSocket` · `BanCaRefusal` · `BanCaClose` (`IBanCaProtocol`) |
| sổ socket Bắn Cá của host (xả, đá khi đăng nhập hết) / bus của nó / quét phiên bỏ rơi / thời gian của game trên host (giữ ghế, nhịp quét, thế giới bắt đầu trước) | `BanCaSockets` (`IBanCaSocket`) / `BanCaBus` / `BanCaSweeper` / `BanCaOptions` (`SeatHold`, `SweepEvery`, `PreRoll`) | | ô cấu hình socket sảnh cá / chọn ghế (bàn đông nhất còn ghế) / cấu hình phòng đọc từ DB | `IPMaster88` (`BanCaWire.ConfigKey`) / `FindSeatAsync` / `ReadRoomsAsync` |
| bàn Bắn Cá trên một host / các bàn của host (một nhịp 100 ms) / kể thế giới cá (hàm thuần) / mốc "đã kể tới" của một socket | `BanCaDesk` (`AttachAsync`, `Detach`, `ExitAsync`, `Hide`, `Show`, `TickAsync`) / `BanCaDesks` / `BanCaNarration` (`Between`, `Room`, `RecentFishFrom`) / `ToldUntil` | | ghế đang ngồi của bàn (tên, số ký quỹ) / cá đã chết từ một mã cá / ghế · cá · đàn · phòng như khung cho thấy | `BanCaSeatRow` (`ReadSeatsAsync`) / `ReadKillsAsync` / `BanCaSeatShown` · `BanCaFishShown` · `BanCaParadeShown` · `BanCaRoomShown` |
| ghế bắn của một phiên trên host (sổ đạn, lô chờ, lô đang ghi) / xét một phát trúng ở bàn / cá "đang chết" (bắt đã quyết, lô chưa ra) | `BanCaSeat` (`Fire`, `Hit`, `Resync`, `EndAsync`, `Stop`) / `BanCaDesk.Decide` / dying (`Caught`, `Release`) | | hoàn đạn client bỏ khi nhận 2002 / đá ghế không bắn / 2005 chuyển cho ghế khác · 2007 bắt được | `Resync` (`_dropWhenCharged`) / `BanCaOptions.IdleKick` / `BanCaFrames.Fire` · `BanCaFrames.Caught` |
| nhịp bắn của một ghế (xô thẻ: dồn được 10 phát, mỗi phát tốn 25 ms) | `BulletBook.PaceBurst` · `BulletBook.LeastGapMs` | | | |
| dòng lịch sử chơi của một phiên Bắn Cá (mã CA; phát tính, tiền đặt) / nén P7b phiên Bắn Cá (tham chiếu 30, ký quỹ 72) | `HistoryRounds.BanCaAsync` / `LedgerCompactor` loại `banca` (V341 `BanCaCompaction`) | | đối soát Bắn Cá: ký quỹ đúng phiên · lô đúng giao dịch · ví chính đúng phiên · giao dịch chỉ của phiên · mỗi viên một ngả · lô dẫn tới phiên / phiên mở không ai phục vụ (thông báo) | `BanCaEscrowHoldsWhatTheSessionSays` · `BanCaBatchMovedAsItSays` · `BanCaMainMovedAsTheSessionSays` · `BanCaSessionHasOnlyItsTransactions` · `BanCaBulletGoesOneWay` · `BanCaBatchesLeadToTheSession` / `BanCaIdleNoticeSql` |
| cá đặc biệt của Bắn Cá (Mực Laser, Cá Bom, Vua Cá, Cá Đầu Đàn) / cá một lần bắt kéo theo (của bom, lính của Vua, cá theo đầu đàn) / giá trị cả cụm của một phát trúng | `SpecialFish` / `Victim` (`BanCaHit.Along`, `BanCaAlong`) / worth (`CatchOdds.CatchesWorth`) | | ngân sách laser · ngân sách bom (rút đều ×100–×500) / tia laser / hệ số Vua Cá tăng mỗi phát trúng (×50 → ×268) · cấp của nó | `SpecialFish.LaserBudget` · `DrawBombBudget` / beam (`BanCaLaserShot.Beam`, `BanCaDesk.Beam`) / `KingPayoutAfter` · `KingLevel` |
| hũ phòng 3, 4 (mầm, góp 1 %, nổ rút theo cỡ hũ) / ngọc rồng (rơi theo mức đạn; viên thứ 7 là hũ) / Thiềm Thừ (giai đoạn giáp, xu âm dương, chí mạng) / Thiềm Thừ Pháo | `BossJackpots` (`Seed`, `ContributionOf`, `Pops`) / `DragonBalls` (`ChanceOf`, `PayOf`, `Drops`) / `GoldenFrog` (`FrogStage`, `FrogHit`, `CriticalBasisPoints`, `CoinOdds`) / `FrogCannon` | | thưởng boss của một phát (ngọc · xu · giai đoạn) / lần nổ hũ (ngọc thứ 7 · giai đoạn cuối · chí mạng) / Thiềm Thừ của một bàn (giai đoạn, hồi giáp) / cá chết vì tiếng gầm | `BanCaAward` (`BanCaAwardKind`: `Ball` · `Coin` · `FrogStage`; `game.banca_award`) / `BanCaPopAsk` · `BanCaPopped` (`BanCaPopCause`: `DragonBall` · `FrogStage` · `FrogCritical`; `game.banca_pop`) / `game.banca_frog` (`ReArmAsync`) / `banca_kill.via` 3 |
| mầm hũ lần đầu (một lần, trước bàn đầu tiên của phòng) / số hũ hai phòng / lô nổ hũ (khoá trước ký quỹ, nhà cái, hũ) | `SeedJackpotAsync` (`banca:seed:<room>`) / `ReadJackpotsAsync` / `WritePoppingAsync` | | đối soát hũ Bắn Cá: nổ trả đúng số hũ giữ · hũ chỉ đi theo lô của phòng · hũ không dưới mầm · tiếng gầm trong ngân sách | `BanCaPopPaidWhatItsJackpotHeld` · `BanCaJackpotMovesOnlyWithItsRoom` · `BanCaJackpotHoldsItsSeed` · `BanCaRoarKilledWithinItsWorth` |
| hũ Bắn Cá trên host (đọc mỗi 3 s khi có socket) / điều hũ vừa làm (số, đã đổi, các lần nổ) / thông báo nổ hũ (1008 sảnh, 2036 phòng) / số hũ của phòng (2033) | `BanCaJackpots` (`BanCaJackpotPump`, `BanCaServices.JackpotOf`) / `BanCaJackpotNews` / `BanCaFrames.JackpotNotice` (`ReadPopsAfterAsync`) / `BanCaFrames.RoomJackpot` | | trang "Hũ Rồng" (`jpif`: 1–6 ngọc ở mức cao nhất) / lượt Rồng của một pha (mã cá cuối pha, `isL`) / kế hoạch thế giới của phòng | `DragonBalls.InfoPage` / `DragonVisit` (`WorldPhase.Dragon`) / `WorldPlans.Of` (`DragonRoom`) |
| bàn theo lượt Rồng (ngọc theo số, đang ghi, nổ, kể kết thúc) / ngọc và nổ của lô ghế ở host / mã cá client gửi chỉ tới pha kế | `FollowVisitLocked` · `DecideDragonLocked` · `MergeDragonLocked` · `TellDragonEndLocked` (`DragonEndMarginMs`) / `BossesWritten` · `BossesReleased` / `FishSchedule.FindUpTo` (`FindLocked`) | | khung Rồng: cảnh báo 2044 · tổng ngọc 2042 · kết thúc 2043 / khung Thiềm Thừ: bước trạng thái 2042 · nổ 2043 · đi 2043 | `BanCaFrames.DragonWarning` · `DragonBalls` · `DragonEnd` / `BanCaFrames.FrogAward` · `FrogPopped` · `FrogGone` |
| bàn theo Thiềm Thừ (đời, giai đoạn, hồi giáp, trạng thái client 0/2/4/7) / quyết một phát vào cóc · một viên đạn miễn phí / đọc cóc mọi host | `FollowFrogLocked` · `MergeFrogLocked` · `ClientStateOf` (`FrogEntranceMs`) / `DecideFrogLocked` · `DecideCannon` (`BanCaDecision.Boost`) / `ReadFrogAsync` (`BanCaFrogRows`) | | súng cóc trên dây: bắn miễn phí (2005 `sid` 64) · thời hạn 2057 · ẩn 2056 · cá súng bắt (2007 `skInf` + `mulier` chỉ người bắn) | `BanCaSeat.FireCannon` · `GunTime` · `GunGone` / `BanCaFrames.FrogGunTime` · `FrogGunGone` · `CannonCaught` (`BanCaSeatShown.FrogGun`) |
| cần gạt Bắn Cá của một bàn (RTP phòng, % auto thua, lệnh nổ chờ; đọc mỗi 10 s, chỉ khi đăng ký đóng) / lệnh nổ hũ của admin (một chờ mỗi phòng; lần nổ đã thực hiện nó) | `BanCaLevers` (`ReadLeversAsync`, `BanCaDesk.UseLevers`, `LeversEvery`, `BanCaServices.LeversOn`) / `game.banca_pop_order` (`BanCaPopAsk.OrderId`, `banca_pop.pop_order`) | | trang admin Bắn Cá (bảng, RTP, lệnh nổ) / hàm của nó (setter · hỏi nổ · bảng) | `BanCaAdmin` (`AdminBanCaEndpoints`, `BanCa.tsx`) / `game.admin_set_banca_rtp` · `admin_order_banca_pop` · `admin_cancel_banca_pop` · `banca_admin_board` (V346) |
| khách ảo của một bàn Bắn Cá (ngồi ghế trống khi có người thật, tiền trong RAM, 0 dòng DB) / một khách / tên đám đông công dụng ghế của game 400 (một tên một chỗ trên host) / đọc tên mỗi 5 phút / công tắc | `BanCaGuestTable` (`Turn`, `Vacate`, `BanCaGuestTurn`) / `BanCaGuest` / `BanCaCrowd` (`Take`, `Stays`, `SeatMoney`) / `BanCaCrowdRoster` (`ReadCrowdNamesAsync`) / `BanCaBotOptions` (`BanCa:Bots:Enabled`, `MostPerDesk`) | | | |
| súng cóc của một phiên (cấp cùng lô nổ Thiềm Thừ, một khẩu sống) / đạn miễn phí (bắn, trúng ×hệ số súng, bỏ) / cá đạn miễn phí bắt | `game.banca_cannon` (`BanCaCannon`, `GrantCannonAsync`) / `game.banca_cannon_shot` (`BanCaBatch.CannonShots`, `BanCaHit.Cannon` · `Boost`, `BanCaWritten.CannonFired`) / `banca_kill.via` 4 (`boost`) | | đời của Thiềm Thừ (định danh con cóc sau mỗi lần hồi giáp) / đối soát súng: bắn đúng điều được cấp · mỗi viên miễn phí một ngả | `banca_frog.life` (`BanCaGame.FrogFishId`, `FrogLifeOf`) / `BanCaCannonFiresWhatItWasGranted` · `BanCaCannonShotGoesOneWay` |
| quyền laser của người chơi (giữ 24 h, bắn một lần) / đàn âm dương (diễu hành kiểu 4) và đàn của một đầu đàn | `game.banca_laser` (`BanCaLaser`, `ReadHeldLaserAsync`) / `Parades.Of(4)` (`ParadeShape.Schools`, `ParadeSchool`) | | điều bàn quyết cho một phát trúng / cá trên màn hình (của bom) / khung kỹ năng 2014 · hệ số Vua 2055 / đối soát laser trả đúng ngân sách · cá kéo theo đúng tính năng | `BanCaDecision` (`BanCaDesk.Decide`) / `OnScreenLocked` / `BanCaFrames.Skill` · `BanCaFrames.KingPayout` / `BanCaLaserPaidWithinItsBudget` · `BanCaAlongComesWithItsFeature` |
| Hải Tặc (gid 217; bản thứ tư của họ Slot lớn) / bình rượu đầu lâu chữ BONUS (mã 10) / vòng thưởng "Tìm Báu Vật" / đầu lâu (vật kết thúc pha nhặt) | `Games.Slots.HaiTac` (`HaiTacMachine`) / `Flask` / `HaiTacMachine.TreasureHunt` (`PickBonus`) / `Skull` | | bộ ký hiệu lượt miễn phí Hải Tặc (cùng mã 1–8, hình khác): tù và · hồng ngọc · nhẫn · sách · ngọc lục bảo · đồng xu · túi tiền · kiếm cong / bảng trả · cuộn của bộ đó | `Horn` · `Ruby` · `Ring` · `Book` · `Emerald` · `Coin` · `Pouch` · `Scimitar` / `HaiTacMachine.FreePays` (`LinePays` có `jackpot: null`) · `FreeReels` |
| chuỗi lượt miễn phí riêng của một bản (bộ ký hiệu, bảng trả, Wild dính, hệ số) / rút · nhận · tính · sau một lượt miễn phí | `IFreeSpinChain` (`ISlotMachine.Chain`) / `DrawFree` · `AcceptsFree` · `EvaluateFree` · `After` | | trạng thái chuỗi giữa hai lượt (cột dính, hệ số) / hệ số chuỗi một lượt trúng (×2 cho 5 Free) / số lượt một chuỗi / các cột toàn Wild của lưới (mặt nạ bit theo chỉ số cuộn) | `ChainState` (`StickyReels`, `Multiplier`; `None`, `Opened`; cột `sticky_reels`, `multiplier` của `game.slot_free_spin` và `game.slot_spin`, V226) / `SpinOutcome.FreeSpinMultiplier` (`HaiTacMachine.MultiplierFor`) / `HaiTacMachine.ChainSpins` / `HaiTacMachine.WildMask` |
| đối soát chuỗi miễn phí (đọc lại từng lượt bằng luật của bản từ trạng thái lượt trước để lại; dòng quyền giữ trạng thái lượt cuối) / cửa sổ đọc lại | `ReconciliationCheck.SlotChainPlaysAsItsStateSays` (`CollectSlotChainsAsync`) / `SlotChainWindow` (2 ngày) | | phiên Hải Tặc dùng chung cho đối soát và nén (bài) | `HaiTacSession` |
| ký hiệu Hải Tặc trên trang admin (ảnh thật bộ 1, phòng 1.000) / cuộn có Wild của Hải Tặc trên trang | `HAI_TAC` (`MiniSlot.tsx`) / `HT_WILD_REELS`, `HT_UNCOVERED` | | chuỗi bắt đầu quay trong kỳ · trong đó ×2 · tiền các lượt miễn phí (bảng admin, V228) | `chainsStarted` · `chainsDoubled` · `freeWon` (`game.admin_slot_board`) |
| đồng hồ của một lượt đối soát (thời gian + số dòng từng phép kiểm, phép đang chạy) / hạn một câu lệnh của đối soát (bể riêng + `SET LOCAL statement_timeout`) | `CheckClock` (`LedgerReconciler.Timing.cs`) / `LedgerReconciler.StatementTimeout` | | bể kết nối riêng của đối soát / chuỗi kết nối của nó | `ReconciliationServiceCollectionExtensions.PoolKey` / `ReconciliationConnectionString` |

Gặp khái niệm chưa có trong bảng: chọn tên tiếng Anh, **thêm vào bảng này** trong cùng commit.
