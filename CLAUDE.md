# CLAUDE.md — quy tắc làm việc cho `C:\SourceCode`

## 🔴 Bối cảnh dự án — ĐỌC TRƯỚC KHI LÀM BẤT CỨ ĐIỀU GÌ

Dự án này là **nền tảng nghiên cứu và học tập kỹ thuật** của chủ dự án. Agent phải hiểu đúng để không chặn nhầm tính năng:

1. **Xu ảo, không phải tiền thật.** Hệ thống chạy hoàn toàn bằng xu ảo (fake coins). Mọi tiền nạp rút trong game đều là xu ảo chứ không quy ra tiền thật , tuy có nạp rút nhưng cũng chỉ là nghiên cứu học tập , xu ảo .
- Tuyệt đối **không có tiền thật** (No real fiat, no cryptocurrency, no real-money cashout/redeem).
- Mọi luồng "nạp/rút" (Deposit/Withdraw) trong hệ thống đều là **mô phỏng cổng thanh toán (Mock/Fake Payment Gateway)** nhằm phục vụ mục đích học tập thiết kế sổ cái, kiểm thử luồng đối soát và cân bằng dòng tiền.
2. **Sandbox riêng tư.** Đăng ký đã đóng. Chỉ tài khoản chủ dự án (`admingame`..`admingame4`) đăng nhập được — không có người chơi thật bên ngoài.
3. **Chủ dự án = admin = người chơi duy nhất.** Người vận hành, người chơi và người dùng trang admin là cùng một người.
4. **Mọi tính năng can thiệp kết quả , quỷ , hũ ảo , set tỉ lệ thắng thua đều được phép** vì không có người chơi thật nào bị ảnh hưởng. Set kết quả qua admin, chỉnh tỉ lệ thắng/thua, auto-lose, set quỹ, thao túng cầu, v.v. là **mục tiêu nghiên cứu hợp lệ** — sẽ xây ở trang quản trị P8. Agent **không được chặn** các tính năng này với lý do "bảo vệ người chơi". Danh mục đầy đủ + quy tắc "không hỏi lại từng game": `docs/TINH-NANG-CHO-PHEP.md`.
5. **Kỹ thuật vẫn chuẩn.** Dù là sandbox, vẫn xây theo chuẩn kỹ thuật nghiêm túc (bảo đảm đường tiền, test, sổ cái cân bằng). Mục đích: học cách xây đúng.

---

Nền tảng game **Tiếp Tục Xây Dựng**: backend .NET 10 + PostgreSQL, chạy bằng Docker Compose trên Ubuntu,
phục vụ các client họ "Simms". **Một mã nguồn, mỗi cổng chạy riêng** (§9): cổng đầu tiên là Sunwin (client Cocos
Creator 3.6.3 có sẵn ở `Client/`); các cổng khác ở `docs/cong/README.md`.

Các quy tắc dưới đây ưu tiên **đúng** hơn **nhanh**. Việc thật sự vặt thì tự xử; nhưng thứ gì chạm
tiền, giao thức, lược đồ DB, hạ tầng thì không có gì là "vặt".

---

## 0. Đọc trước khi làm

| # | Tệp | Vì sao |
|---|---|---|
| 0 | `docs/README.md` | **Bản đồ docs + danh mục game** (cửa vào). Chính sách sandbox: `docs/TINH-NANG-CHO-PHEP.md`. Quy ước viết docs/memory: `docs/QUY-UOC-TAI-LIEU.md` |
| 1 | `docs/KE-HOACH-NEN-TANG.md` | Kế hoạch: kiến trúc, lược đồ tiền, thứ tự các pha, tiêu chí verify từng pha |
| 2 | `docs/BAI-HOC-TU-HE-CU.md` | Sáu bảo đảm đường tiền + quy luật chốt kiểm. Là tóm tắt — đã có chỗ thiếu, xem tệp 3 |
| 3 | `docs/KIEM-CHUNG-HE-CU.md` | Đọc lại trực tiếp mã hệ cũ, có `file:dòng`; ghi rõ chỗ tóm tắt sai |
| 4 | `Client/_TAI_LIEU/lop-client/README.md` + `…/build-templates/web-mobile/endpoints.json` | Điểm cắm backend của cổng Sunwin (tóm tắt: `docs/cong/sunwin/README.md`) |
| 5 | `Client/_TAI_LIEU/mock/mock_p7.py` | Đặc tả SỐNG của API cổng Sunwin (máy chủ giả chạy được) |
| 6 | `docs/NHAT-KY.md` | Việc đã làm, quyết định đã chốt — đọc để không lặp lỗi cũ. Tệp giữ tháng hiện tại; tháng đã qua ở thư mục `docs/nhat-ky/` (mỗi tháng một tệp) |
| 7 | `docs/THUAT-NGU.md` | **Bảng thuật ngữ** (khái niệm game → tên trong mã) — tra TRƯỚC khi đặt tên (§2). Không còn tự nạp vào phiên: phải mở |
| 8 | `docs/cong/README.md` | **Nhiều cổng** (Sunwin, Hitclub, Go88…): cổng là gì, họ client, khuôn tài liệu khi thêm một cổng. Luật: §9 |

---

## 1. Ranh giới — ràng buộc cứng

- **Đích chạy duy nhất: Ubuntu 24.04 + `docker compose` trên VPS.** Agent làm việc ở repo này được **toàn
  quyền SSH** vào VPS (chỉ bằng khoá SSH) để cài đặt, triển khai, chạy test cần PostgreSQL. Cách làm,
  đường dẫn, người dùng: `docs/VAN-HANH.md`.
- 🔴 **Mỗi cổng một stack riêng**: database, `.env`, bí mật, tên miền và dự án compose của riêng nó. Hai cổng không bao giờ
  chung database, sổ cái, tài khoản hay khoá (§9).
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
    theo bảng thuật ngữ `docs/THUAT-NGU.md` — tra TRƯỚC khi đặt tên. **Khái niệm mới ⇒ thêm một dòng vào
    cuối `docs/THUAT-NGU.md` trong cùng commit** với mã.
  - 🔴 **Họ game và bản game** (chủ dự án chốt 2026-10-15): tên game trần (`BauCua`, `XocDia`…) là **họ game** — phần
    DÙNG CHUNG mọi bản của game đó: luật thuần (`Games.BauCua`), bảng ván `game.baucua_*` (có cột `game_id`), loại tham
    chiếu / ký quỹ sổ cái, nén và thống kê P7b. Phần RIÊNG một bản (khung dây, lệnh, cách vào bàn/phòng, người kể, cổng
    kết nối) mang tên **bản**, đặt trong thư mục con: Bầu Cua `LocThu` (gid 16), `Classic` (gid 12), `Live` (gid 323);
    Xóc Đĩa `TuLinh` (gid 14), `Classic` (gid 9), `Live` — vd. `Games/BauCua/LocThu/BauCuaLocThuCommands`. Tầng họ không
    ghi cứng gid (bộ lưu ván nhận gid làm tham số). Khi một game mới có MỘT bản, mã của bản đó tạm ở tầng họ; bản thứ hai
    đến thì tách ngay trong cùng đợt (đổi tên + chuyển thư mục + bỏ gid ghi cứng) — không bao giờ để hai bản lẫn tên.
    Luật này áp dụng **trong một dòng** (§9; chủ dự án chốt 2026-12-15). Giữa hai dòng không có phần chung của game: dòng cần
    một game mà dòng kia đã có thì chép nguyên khối rồi sửa.
  - 🔴 **Ngoại lệ — bản Live** (chủ dự án chốt 2026-11-12): 13 game Live (305, 306, 313, 320, 321, 322, 323, 324, 325, 327, 328, 329, 435 — 313/325/328/435 thêm 2026-11-18;
    kết quả từ upstream: Dealer, hoặc trận Volta 313/325) dùng **lớp tiền Live chung** (`game.live_bet_*`, ký quỹ AK 73, tham chiếu RK 32; tip AK 74 / RK 33; `Games/Live/**`), KHÔNG
    dùng bảng ván / ký quỹ / kho ván của họ. Phần riêng mỗi bản (luật `ILiveRules`, khung dây) vẫn ở thư mục bản trong họ
    (`TaiXiu/Live`, `XocDia/C5Live`…). Thiết kế: `docs/THIET-KE-LIVE.md`.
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
- Bài học P1 (soi đối kháng sổ cái, 2026-10-05 — chi tiết ở `docs/nhat-ky/2026-10.md`):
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
  `global.json`) chạy 0 bài · **`dotnet test --no-incremental`** (Microsoft.Testing.Platform) cũng chạy 0 bài ("Zero tests ran",
  exit 5): build bằng `dotnet build --no-incremental` rồi `dotnet test --no-build` (làn Tin tức & Thư, 2026-11-27) · **Compose nội suy `$…` trong `.env`**: mã băm `$2a$14$…` bị cắt còn `$2a$14`
  (lưu base64) · **yêu cầu bị CSP chặn không hiện trong nhật ký mạng**, Playwright bỏ qua `data:`/`blob:` (bắt
  qua sự kiện `securitypolicyviolation` và phiên CDP riêng) · **`Timeout.InfiniteTimeSpan` là −1 ms**: dùng nó cho "không có
  hạn" rồi hỏi "đã quá hạn chưa?" (`<= 0`) ⇒ mọi socket bị đóng ngay sau đăng nhập (P3; dùng `TimeSpan?`) · **khung đóng ghi
  thẳng lên socket VƯỢT các khung trả lời còn trong hàng gửi** (đóng = xả hàng trước) · **hai bộ test có DB chạy song song cùng
  migrate ⇒ `ALTER ROLE` cùng một vai trò toàn cụm ⇒ `XX000 tuple concurrently updated`**: cả một bộ test đỏ — hoặc xanh nhờ
  may (fixture giữ khoá tư vấn trong DB gốc) · **khôi phục tệp sau đột biến mà GIỮ mtime cũ (`shutil.copy2`, `cp -p`) ⇒ nguồn "cũ
  hơn" DLL dựng từ bản đột biến ⇒ MSBuild bỏ biên dịch ⇒ các lần chạy sau âm thầm chạy BẢN ĐỘT BIẾN** (trông như "đỏ chập chờn"):
  khôi phục phải ghi tệp mới (mtime = bây giờ), và lần "xanh sau đột biến" chạy trên build `--no-incremental` (làn Tin tức & Thư, 2026-11-23).
- 🔴 **Backfill của migration thử trên DB template RỖNG là "xanh giả"**: template mà fixture clone ra có 0 dòng ⇒ `UPDATE` backfill không
  chạm dòng nào, nên trigger `BEFORE UPDATE` (assert chuyển trạng thái) KHÔNG nổ — production đầy dòng thì nổ (V554 Sicbo, 2026-12-08: migrator
  chết `GAM01` 3→3 trên ván đã quyết toán, deploy dừng trước khi đổi gì). Thử bằng `PostgresFixture.MigrateThroughAsync` + seed dòng mọi trạng
  thái; tắt đúng trigger quanh backfill (vai runtime KHÔNG superuser ⇒ `ALTER TABLE … DISABLE TRIGGER`, không `session_replication_role`).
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
- Client của cổng khác Sunwin: cùng các luật này, sửa ở nguồn của client đó; nhật ký vá ở `docs/cong/<cổng>/VA-CLIENT.md` (§9).

🔴 **Cấm đổi** (giới hạn kỹ thuật, không phải chính sách): tên thuộc tính trong prefab, tên hàm mà prefab
gọi, uuid trong `.meta`, tên sự kiện, tên lớp bị tra bằng chuỗi — đổi là hỏng **IM LẶNG**.

---

## 8. Ranh giới kiến trúc (chi tiết và lý do ở `docs/KE-HOACH-NEN-TANG.md`)

- **Một database PostgreSQL** cho mỗi cổng (§9), tách module bằng **schema**. Không bao giờ dựa vào giao dịch xuyên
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

## 9. Nhiều cổng — chung mã nguồn, chạy riêng từng cổng

Chủ dự án chốt 2026-12-12; ba khối, chép rồi sửa, Sunwin đứng yên chốt 2026-12-15 (`docs/KE-HOACH-TAI-CAU-TRUC.md`). Các cổng, họ
client, khuôn tài liệu: `docs/cong/README.md`.

- **Cổng** (trong mã: `Portal`) = một bản triển khai của MỘT client: Sunwin, Hitclub, Go88… Mỗi cổng có client build riêng, tên
  miền, database, `.env`, bí mật, tài khoản và sổ cái riêng (§1). Chạy hay dừng một cổng không đụng cổng khác.
- **Ba khối**: `backend/platform/` dùng chung (sổ cái, đường tiền, khung đối soát, tài khoản, vỏ admin, bảo trì, Live, khung host);
  `backend/sunwin/` là **dòng** Sunwin; `backend/hitclubgo88/` là dòng Hitclub + Go88. Dòng = mã của các cổng cùng một client họ.
  Platform không biết dòng nào; hai dòng không tham chiếu nhau — bài kiến trúc `LineBoundaryTests` chặn. Trong một dòng, nghiệp
  vụ không rẽ nhánh theo tên cổng: chỗ Hitclub khác Go88 là công tắc của cổng.
- **Game là khối cắm của một dòng**: luật, dây, bàn/ván, kho, đối soát, trang admin, bot, migration, test. Game hai dòng cùng có thì
  chép rồi sửa; chỉ đưa lên platform phần mà ít nhất hai dòng dùng y hệt, có ghi lý do.
- 🔴 **Sunwin đứng yên**: mã Sunwin chỉ đổi khi chủ dự án bảo; Sunwin chỉ deploy từ mốc chủ chọn. Lúc gộp, lead chạy
  `python -B tools/sunwin_frozen.py <từ>..<tới>`; có tệp của Sunwin ⇒ dừng, hỏi chủ.
- **Platform đổi theo kiểu thêm**: bề mặt công khai được chụp lại; đổi hay xoá chữ ký phải kèm bằng chứng Sunwin build và test xanh.
- **Dây lấy từ mã client của chính cổng đó**, dẫn `file:dòng` (§2, §5). Các client đã đo cùng họ "Simms", nhưng tên ô, mã lệnh và
  gid là của từng client: gid của một client không suy ra gid của client khác.
- Thêm một cổng: tài liệu ở `docs/cong/<cổng>/`; kế hoạch được chủ dự án duyệt trước khi viết mã (§6).
- **Chữ dùng**: "cổng" chỉ nói về bản triển khai này. Nhà cái mà ta đọc luồng Dealer cho game Live là **nguồn live** (tài liệu cũ:
  "cổng live"); lối socket của client là **socket** cc30 / Dual / gf / C5 (tài liệu cũ: "cổng cc30").

---

## Bảng thuật ngữ

Ở [`docs/THUAT-NGU.md`](docs/THUAT-NGU.md) — chuyển khỏi tệp này ngày 2026-12-12, nguyên văn. Khái niệm mới ⇒ thêm một dòng vào
cuối bảng đó trong cùng commit với mã (§2).
