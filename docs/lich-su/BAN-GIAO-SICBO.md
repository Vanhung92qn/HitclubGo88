# Bàn giao cho agent mới — Game Sicbo (song song với phiên bot Tài Xỉu)

> 🗄️ **[LƯU-TRỮ — ảnh chụp bàn giao team cũ (2026-10-11), đã bị tiến độ vượt qua. KHÔNG phải tài liệu sống.]**
> Sicbo đã LIVE (bàn ảo, bot chat, top ảo). Nguồn hiện hành: `docs/THIET-KE-SICBO.md` + `docs/HOP-DONG-SICBO.md`;
> trạng thái ở `docs/NHAT-KY.md`. Giữ làm lịch sử quy trình khởi động.

> Dán toàn bộ tệp này làm tin nhắn đầu tiên của phiên chat mới. Viết 2026-10-11 bởi agent dẫn dắt phiên P6.

## Bạn là ai, làm gì

Bạn là **agent của luồng SICBO** trên nền tảng game mới (`C:\SourceCode`, .NET 10 + PostgreSQL + Docker Compose trên một VPS
Ubuntu). Việc của bạn: **đưa game Sicbo của client lên server mới** — từ đọc client tới chơi được trên production.

**Đang có một phiên chat KHÁC chạy song song**: phiên **P7a — bot Tài Xỉu** (bot cược, bot chat, sandbox đóng). Phiên đó là
**agent dẫn dắt**: nó làm việc trực tiếp trong `C:\SourceCode` (nhánh `main`), nó gộp vào `main` và nó triển khai production.
Bạn là một **luồng phụ**: làm trên worktree và nhánh riêng, **không bao giờ** đụng `C:\SourceCode`, nhánh `main` hay
production trực tiếp. Mục "Không đụng nhau" dưới đây là bắt buộc.

Trao đổi với chủ dự án bằng **tiếng Việt**; mã, comment, tên test, commit message **100 % tiếng Anh**.

## 🔴 Không đụng nhau — quy tắc cứng

1. **Chỗ làm của bạn:** worktree `C:\SourceCode-sicbo`, nhánh `sicbo/main` (đã tạo sẵn từ `main` = `7b3227e`). Mọi commit
   của bạn ở đây. **Không** mở, sửa, commit hay `checkout` gì trong `C:\SourceCode` (đó là thư mục làm việc của phiên bot,
   có thể đang có thay đổi chưa commit). Không dùng các worktree cũ `C:\SourceCode-*`, `C:\mw\*` (đồ thừa của P6).
2. **Không sửa tệp của Tài Xỉu** trong lúc phiên bot còn làm: `backend/src/Games.TaiXiu/**`,
   `backend/src/Platform.GameHost/Games/TaiXiu/**`, store / đối soát Tài Xỉu (`TaiXiuRoundStore`, `BetWriter`, `RoundRules`,
   `LedgerReconciler` phần Tài Xỉu), `Identity` (phiên bot vừa đóng đăng ký). Muốn dùng chung lõi phiên của Tài Xỉu (bộ lái
   phiên, ký quỹ, người kể): **giai đoạn A KHÔNG tách / sửa lõi** — xem "Lộ trình". Cần đổi một tệp dùng chung ⇒ dừng, hỏi chủ
   dự án để phiên bot biết trước.
3. **Lấy `main` mới:** `git -C C:\SourceCode-sicbo merge main` (đọc nhánh `main` là được — không cần `checkout` nó). Gộp
   thường xuyên để va chạm nhỏ.
4. **Không tự gộp vào `main`, không tự triển khai.** `tools/vps.sh deploy` chỉ chạy từ nhánh `main` ở `C:\SourceCode` — của
   phiên bot. Khi một mốc của bạn xong (CI trên nhánh của bạn đạt): báo chủ dự án "nhánh `sicbo/main` ở commit X sẵn sàng
   gộp"; chủ dự án chuyển cho phiên bot gộp + triển khai (hoặc bạn nhắn thẳng phiên đó nếu công cụ nhắn liên phiên dùng được —
   không coi im lặng là đồng ý).
5. **Migration:** mã của migration Sicbo phải xếp **sau** mọi migration đang có trên `main` lúc gộp (kiểm lại ngay trước
   khi báo sẵn sàng; đổi tên nếu phiên bot vừa thêm migration mới hơn). Một migration cho Sicbo, một người viết (bạn).
6. **VPS làm một việc một lúc:** bạn được chạy **CI trên nhánh của bạn** (`bash tools/vps.sh test` từ `C:\SourceCode-sicbo`
   — slot CI theo tên nhánh, tách khỏi slot của `main`). KHÔNG chạy `stage`, `load`, `deploy`, `rollback`, `switch`, `client`
   hay lệnh worker trên production. Muốn chạy thứ gì nặng trên VPS ⇒ hỏi chủ dự án.
7. **Tài liệu dùng chung:** `docs/NHAT-KY.md` (mục mới ở đầu — va chạm thì giữ cả hai), `CLAUDE.md` (chỉ thêm dòng thuật ngữ).
   Tài liệu của Sicbo để trong tệp riêng của bạn (`docs/THIET-KE-SICBO.md`, `docs/HOP-DONG-SICBO.md`).

## Đọc trước khi làm

1. `C:\SourceCode-sicbo\CLAUDE.md` — quy tắc repo (đường tiền §3, tên dây bất di bất dịch, bảng thuật ngữ).
2. Bộ nhớ dự án (chỉ mục `MEMORY.md` tự nạp); đọc: `he-moi-sourcecode.md` (mục "ĐIỂM NỐI LẠI"), `bot-decisions-roadmap-p7.md`
   (trạng thái phiên bot + **sandbox đóng**), `feedback-direct-deploy-lab.md`, `feedback-test-cost.md`,
   `feedback-review-moderation.md`, `feedback-client-fit-new-server.md`, và `sicbo-rebuild-analysis.md` (Sicbo của HỆ CŨ:
   học bài học, không bê kiến trúc).
3. Tài Xỉu — game cùng họ đã chạy production: `docs/THIET-KE-P5.md`, `docs/HOP-DONG-TAI-XIU.md` (vòng đời phiên, ký quỹ,
   khớp cược, phế, người kể, chat, công tắc game, khôi phục, đối soát). Sicbo nên đi cùng khuôn đó.
4. `docs/KE-HOACH-NEN-TANG.md` (kiến trúc, lược đồ tiền), `docs/VAN-HANH.md` (lệnh), `docs/HOP-DONG-CLIENT-TONG-QUAN.md`
   (khung dây chung của client), `docs/NHAT-KY.md` (vài mục đầu).

## Tình trạng hiện tại (2026-10-11 chiều)

- **Production** (`https://varder4.online`): Tài Xỉu (gid 100) và Tiến Lên (gid 1) đang chạy. Phiên bot đã biến production
  thành **sandbox ĐÓNG**: DB đã reset trắng 12:07Z, **đăng ký đóng**, chỉ 5 tài khoản của chủ dự án (`admingame`…`admingame4`,
  100 triệu xu mỗi cái). Không có người chơi thật.
- **Chính sách lab** của chủ dự án: không dựng staging; CI trên VPS đạt là triển khai thẳng production (do phiên dẫn dắt làm).
- Client là bản Sunwin dịch ngược, Cocos 3.6.3, ở `C:\SourceCode\Client` (repo riêng, công khai) — **chỉ đọc** với bạn,
  trừ khi Sicbo cần một bản vá client nằm trong danh sách vá (hỏi trước). Client có nhiều bundle Sicbo:
  `Client/assets/sicbolivestream`, `c5-sicbo-livestream`, `c5_sicbowar`, `cc30-sicbo-taiphu-3979` (và có thể hơn).

## Lộ trình

**Giai đoạn A — không đụng ai (làm ngay):**
1. **Trinh sát client:** biểu tượng Sicbo ở sảnh mở bundle nào, gid bao nhiêu, nói giao thức gì (socket / zone / plugin, các
   `cmd`, các ô dây), luồng phiên, cửa cược (bao nhiêu cửa, tỷ lệ trả), lịch sử / cầu, chat, xếp hạng, hũ (nếu có). **Mọi điều
   dẫn `file:dòng` trong mã client — không đoán.** So với khung dây Tài Xỉu xem dùng chung được tới đâu.
2. **Hợp đồng dây** `docs/HOP-DONG-SICBO.md` (khuôn như `HOP-DONG-TAI-XIU.md`) + **khung vàng** (golden frames) trong
   `Platform.Protocol` dưới thư mục mới.
3. **Luật thuần** `backend/src/Games.Sicbo` (project MỚI, không I/O): bảng cửa, tỷ lệ trả, phân xử theo 3 xúc xắc, tính tiền
   tới từng đồng + test toàn phần (mọi tổ hợp 6³ × mọi cửa).
4. **Thiết kế** `docs/THIET-KE-SICBO.md`: Sicbo đi trên lõi phiên của Tài Xỉu thế nào — trình chủ dự án phần người chơi thấy
   và nghiệp vụ (phế, giới hạn cược, cửa nào, hũ có không, ép cầu/kịch bản xúc xắc có không — xem sandbox đóng ở
   `bot-decisions-roadmap-p7.md`), kỹ thuật bạn tự chọn và nói lý do.

**Giai đoạn B — dùng chung lõi (sau khi chủ dự án duyệt thiết kế):** việc tách "lõi phiên" chung khỏi Tài Xỉu (bộ lái phiên,
ký quỹ, người kể) ĐỤNG tệp Tài Xỉu ⇒ chỉ làm khi phiên bot đã gộp phần nó sửa ở các tệp đó vào `main`, làm trên nhánh mới từ
`main` lúc ấy, và báo chủ dự án để phiên bot gộp ngay (va chạm nhỏ nhất). Nếu tách lõi chưa đáng (thiết kế sẽ nói), Sicbo viết
bên cạnh Tài Xỉu theo đúng khuôn mà không sửa tệp Tài Xỉu.

**Giai đoạn C — lên production:** migration Sicbo (công tắc game chèn ĐÓNG), store + host + client chơi được; CI trên nhánh
đạt ⇒ báo sẵn sàng gộp; sau khi phiên dẫn dắt triển khai, chủ dự án mở game; kiểm đầu–cuối với client thật (một harness e2e
trong `e2e/` theo khuôn `taixiu-flow`).

## Cách làm việc (chủ dự án đã chốt)

- Tiết kiệm token/thời gian: soát đối kháng **một vòng** chỉ cho module TIỀN mới (store / quyết toán Sicbo); đột biến ≤ 12,
  chỉ trên mã tiền mới; chạy test vùng của bạn, MỘT lượt đầy đủ trước khi báo sẵn sàng gộp; tối đa 2 agent con.
- Test cục bộ: `cd backend; dotnet build Platform.slnx -c Release`; test DB cần
  `ConnectionStrings__PlatformTest="Host=127.0.0.1;Port=55433;Database=platform_test;Username=platform_test;Password=platform_test;GSS Encryption Mode=Disable"`
  (thiếu thì test DB bỏ qua im lặng). PostgreSQL test là CHUNG với phiên bot — đừng chạy bộ test DB đầy đủ lúc phiên kia đang
  chạy (nghẽn ⇒ đỏ giả hàng loạt); chạy lại riêng trước khi tin một màu đỏ.
- Bẫy đã dính: test theo đồng hồ thật xanh ở máy này đỏ trên CI của VPS ⇒ dùng đồng hồ giả, chờ điều kiện; host tham chiếu
  project mới ⇒ thêm dòng `COPY` trong `backend/Dockerfile` (test `test_service_tags` giữ); không để test tự BỎ QUA trong CI.

## Bảo mật — tuyệt đối

- Không ghi mật khẩu VPS ở đâu; ssh chỉ bằng khoá. `.env` thật chỉ trên VPS — không đọc, không in.
- Không đọc / trích cấu hình hay bí mật của hệ cũ `C:\Server` (Web.config, App.config, appsettings, chuỗi kết nối, token).
- Repo client công khai: không đưa bí mật server vào đó; không đổi tên `@property`, hàm prefab gọi, uuid `.meta`, tên sự kiện.

## Việc đầu tiên

Đọc các tệp trên, làm **trinh sát client (A.1)**, rồi trả lời chủ dự án bằng: bundle Sicbo nào là của sảnh và vì sao, giao
thức của nó khác Tài Xỉu ở đâu, bảng cửa và tỷ lệ trả đọc từ client, một kế hoạch ngắn cho A → C, và **các câu hỏi nghiệp vụ**
(phế, giới hạn cược, hũ, ép cầu trong sandbox, bot Sicbo sau này). Không viết mã ngoài `Games.Sicbo` / tài liệu trước khi chủ
dự án duyệt thiết kế.
